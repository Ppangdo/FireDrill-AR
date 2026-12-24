using System.Collections.Generic;
using System.IO;
using FireDrill.Core;
using FireDrill.Core.Hands;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Connects the hand probe (MediaPipe + ARCore depth) to the phone training app (모바일 명세 6장, 6.4, 9.2):
    /// the nearest registered door handle within handle_range_m is the target, a 15 cm / 0.5 s back-of-hand hold raises
    /// HandleCheck; the pointing ray and pinch choose dialogue choices; a grab near an object picks it up or uses it, the
    /// towel hand at the face puts the towel on, a squeeze with the extinguisher sprays where the hand points
    /// (Core.Hands.HandInteraction). Everything goes through <see cref="MobilePlatform.Raise"/>. Lives in Assembly-CSharp
    /// next to HandProbe; the platform assembly cannot reference it, so it attaches itself after the Bootstrap scene loads.</summary>
    public sealed class MobileHands : MonoBehaviour
    {
        public const string ConfigFile = "hand_probe.json";

        private MobilePlatform _platform;
        private HandProbe _probe;
        private string _edge;
        private int _alignment = -1;
        private HandInteraction _gestures;
        private Bootstrap _boot;
        private readonly List<HandTarget> _targets = new List<HandTarget>();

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
            hands._boot = platform.GetComponentInParent<Bootstrap>();
            hands._gestures = new HandInteraction(platform.InputConfig.HandInteraction, platform.InputConfig.ObservationMaxGapS);
            probe.IntentRaised += platform.Raise;
            probe.Observed += hands.OnObserved;
            Debug.Log("[FireDrill] hands attached to the phone camera");
        }

        private void Update()
        {
            if (_probe == null || _platform == null) return;
            bool live = _platform.InputEnabled && _platform.TrackedSpace.Ready;
            _probe.SetInputEnabled(live);
            if (_platform.Gaze != null && !ReferenceEquals(_platform.Gaze.Hand, _probe)) _platform.Gaze.Hand = _probe;
            if (!live)
            {
                _edge = null;
                _gestures.Reset();
                _platform.ClearHandAim();
                return;
            }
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

        /// <summary>One hand detection → grab / use / towel intents and the extinguisher aim.</summary>
        private void OnObserved(HandObservation o)
        {
            if (!o.Fresh || !_platform.InputEnabled || !_platform.TrackedSpace.Ready || _boot == null)
            {
                _gestures.Reset();
                _platform.ClearHandAim();
                return;
            }
            var items = _boot.Items;
            var inventory = items.Inventory;
            _targets.Clear();
            var root = _platform.Building.transform;
            foreach (var v in _platform.Building.Objects.Values)
            {
                if (!v.Go.activeSelf || inventory.Has(v.Id)) continue;
                var p = root.InverseTransformPoint(v.Go.transform.position);
                _targets.Add(new HandTarget(v.Id, v.Kind, new Vec3(p.x, p.y, p.z)));
            }
            ObjectKind? held = null;
            if (inventory.Hand != null && _platform.Building.Objects.TryGetValue(inventory.Hand, out var inHand)) held = inHand.Kind;
            var ctx = new HandContext
            {
                HandKind = held, TowelOn = inventory.TowelEquipped, Targets = _targets,
                FaucetHoldS = _platform.Runtime.Pc.FaucetHoldS,
            };
            var action = _gestures.Observe(o.Frame, ctx);
            _platform.DiagHand(o.Frame, _gestures, ctx, action); // values to tune hand_interaction on the phone
            if (o.HasAim) _platform.SetHandAim(_gestures.Spraying, o.Aim);
            else _platform.ClearHandAim(); // no depth on the hand: no aim, no spray
            if (action == null) return;
            var a = action.Value;
            Debug.Log("[FireDrill] hand " + a);
            switch (a.Kind)
            {
                case HandActionKind.Grab: _platform.Raise(new Intent(IntentKind.Grab, a.Target)); break;
                case HandActionKind.Use: _platform.Raise(new Intent(IntentKind.Use, a.Target, a.HoldS)); break;
                default: _platform.Raise(new Intent(IntentKind.TowelToggle)); break;
            }
        }
    }
}
