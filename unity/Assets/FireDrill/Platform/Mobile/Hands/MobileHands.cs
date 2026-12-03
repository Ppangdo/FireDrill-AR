using System.IO;
using FireDrill.Core;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Connects the hand probe (MediaPipe + ARCore depth) to the phone training app: the nearest registered
    /// door handle within handle_range_m is the target, a 15 cm / 0.5 s back-of-hand hold raises HandleCheck through
    /// <see cref="MobilePlatform.Raise"/> (모바일 명세 9.2). Lives in Assembly-CSharp next to HandProbe; the platform
    /// assembly cannot reference it, so it attaches itself after the Bootstrap scene loads.</summary>
    public sealed class MobileHands : MonoBehaviour
    {
        public const string ConfigFile = "hand_probe.json";

        private MobilePlatform _platform;
        private HandProbe _probe;
        private string _edge;
        private int _alignment = -1;

        /// <summary>The phone app starts in the menu scene and loads Bootstrap later (MobileLauncher), so attach on every
        /// scene load, not once after the first one (AfterSceneLoad runs only for scene 0).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Subscribe()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Attach();

        private static void Attach()
        {
            if (Application.platform != RuntimePlatform.Android) return; // MediaPipe bridge is Android only
            var platform = FindFirstObjectByType<MobilePlatform>();
            if (platform == null || platform.Camera == null) return;
            if (platform.GetComponent<MobileHands>() != null) return; // already attached to this platform
            var settings = Path.Combine(platform.ConfigDirectory, ConfigFile);
            if (!File.Exists(settings)) { Debug.LogWarning("[FireDrill] hands off: " + settings + " missing"); return; }
            var input = Path.Combine(platform.ConfigDirectory, "mobile_input.json");
            var go = platform.Camera.gameObject;
            if (go.GetComponent<AROcclusionManager>() == null) go.AddComponent<AROcclusionManager>();
            bool was = go.activeSelf;
            go.SetActive(false); // HandProbe reads its settings in OnEnable
            var probe = go.AddComponent<HandProbe>();
            probe.configJson = File.ReadAllText(settings);
            probe.mobileInputJson = File.Exists(input) ? File.ReadAllText(input) : null;
            probe.building = platform.Building.transform;
            probe.probeMode = false;
            go.SetActive(was);
            var hands = platform.gameObject.AddComponent<MobileHands>();
            hands._platform = platform;
            hands._probe = probe;
            probe.IntentRaised += platform.Raise;
            Debug.Log("[FireDrill] hands attached to the phone camera");
        }

        private void Update()
        {
            if (_probe == null || _platform == null) return;
            bool live = _platform.InputEnabled && _platform.TrackedSpace.Ready;
            _probe.SetInputEnabled(live);
            if (!live) { _edge = null; return; }
            var head = _platform.Head;
            string best = null;
            Vec3 bestHandle = default;
            float bestDist = _platform.Runtime.Pc.HandleRangeM;
            foreach (var e in _platform.Graph.Edges)
            {
                if (e.Handle == null) continue;
                float d = Vec3.Distance(head, e.Handle.Value);
                if (d <= bestDist) { bestDist = d; best = e.Id; bestHandle = e.Handle.Value; }
            }
            if (best == _edge && _platform.Alignment == _alignment) return;
            _edge = best;
            _alignment = _platform.Alignment;
            _probe.SetHandle(best, new Vector3(bestHandle.X, bestHandle.Y, bestHandle.Z), _platform.Alignment);
        }
    }
}
