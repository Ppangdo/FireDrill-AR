using System;
using System.IO;
using System.Linq;
using FireDrill.Core;
using FireDrill.Runtime;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;

namespace FireDrill.Platform.Mobile.Instructor
{
    /// <summary>
    /// Start menu of the phone app (SPEC_MOBILE 3 ①–③). Scene 0 of the mobile build holds only this object; the
    /// build script makes that scene (no hand-made scenes, 명세서 16.2).
    ///  - Training loads Bootstrap.unity (scene <see cref="TrainingScene"/>).
    ///  - Floor registration builds an AR session and the instructor editor here at run time. It is the same app as
    ///    training (decision 11/29), so training can read the map it saves under persistentDataPath/floormap.
    /// The editor's Menu button reloads this scene, which drops its AR session before training makes its own.
    /// </summary>
    public sealed class MobileLauncher : MonoBehaviour
    {
        public const int MenuScene = 0;
        public const int TrainingScene = 1;

        Camera menuCamera;
        MobileRuntimeConfig mobile;
        string configDir, error, mapError;
        FloorMap saved;
        bool hasDraft;

        void Start()
        {
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            menuCamera = new GameObject("Menu camera").AddComponent<Camera>();
            menuCamera.clearFlags = CameraClearFlags.SolidColor;
            menuCamera.backgroundColor = Color.black;
            menuCamera.cullingMask = 0;
            try
            {
                configDir = PackedConfig.NeedsUnpack ? PackedConfig.Unpack() : ConfigSet.DefaultDirectory;
                mobile = MobileRuntimeConfig.Load(configDir);
            }
            catch (Exception e) { error = "config: " + e.Message; }
            var store = new FloorMapStore(Path.Combine(Application.persistentDataPath, "floormap"));
            saved = store.LoadCurrent(out mapError);
            hasDraft = File.Exists(store.DraftPath);
        }

        void StartTraining() => SceneManager.LoadScene(TrainingScene);

        void StartRegistration()
        {
            try
            {
                string Text(string name) => File.ReadAllText(Path.Combine(configDir, name));
                var settings = InstructorSettings.FromJson(Text("mobile_probe.json"), Text("mobile_instructor.json"));
                var problem = settings.Problem();
                if (problem != null) { error = problem; return; }
                // The template scenario's NPC ids, so a scenario made from this map keeps their names and personas.
                var npcIds = FireDrillJson.Deserialize<Scenario>(Text("scenario.json")).Npcs.Select(n => n.Id).ToArray();
                BuildEditor(settings, npcIds);
            }
            catch (Exception e)
            {
                error = "floor registration: " + e.Message;
                Debug.LogError("[FireDrill] " + error);
            }
        }

        /// <summary>AR Session, XR Origin (plane and raycast managers) and the editor, like MobilePlatform.BuildArRig.</summary>
        void BuildEditor(InstructorSettings settings, string[] npcIds)
        {
            var sessionGo = new GameObject("AR Session");
            sessionGo.AddComponent<ARSession>();
            sessionGo.AddComponent<ARInputManager>();

            var originGo = new GameObject("XR Origin");
            var offset = new GameObject("Camera Offset");
            offset.transform.SetParent(originGo.transform, false);
            var camGo = new GameObject("AR Camera");
            camGo.SetActive(false); // configure before OnEnable
            camGo.transform.SetParent(offset.transform, false);
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.nearClipPlane = mobile.Camera.NearClipM;
            cam.farClipPlane = mobile.Camera.FarClipM;
            camGo.AddComponent<ARCameraManager>();
            camGo.AddComponent<ARCameraBackground>();
            var driver = camGo.AddComponent<TrackedPoseDriver>();
            var position = new InputAction("Position", binding: "<XRHMD>/centerEyePosition", expectedControlType: "Vector3");
            position.AddBinding("<HandheldARInputDevice>/devicePosition");
            var rotation = new InputAction("Rotation", binding: "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion");
            rotation.AddBinding("<HandheldARInputDevice>/deviceRotation");
            driver.positionInput = new InputActionProperty(position);
            driver.rotationInput = new InputActionProperty(rotation);

            var origin = originGo.AddComponent<XROrigin>();
            origin.Camera = cam;
            origin.CameraFloorOffsetObject = offset;
            var planes = originGo.AddComponent<ARPlaneManager>();
            var rays = originGo.AddComponent<ARRaycastManager>();
            camGo.SetActive(true);
            Destroy(menuCamera.gameObject);

            var editor = new GameObject("Floor map editor").AddComponent<FloorMapEditor>();
            editor.planes = planes;
            editor.rays = rays;
            editor.view = cam;
            editor.settings = settings;
            editor.npcIdHints = npcIds;
            editor.onMenu = () => SceneManager.LoadScene(MenuScene);
            Debug.Log("[FireDrill] floor registration started from the menu");
            enabled = false; // the editor draws from here on
        }

        void OnGUI()
        {
            float scale = Mathf.Max(1f, Screen.height / (mobile?.Handheld?.GuiReferenceHeight ?? 540f));
            var matrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
            float w = Screen.width / scale, h = Screen.height / scale;
            GUI.skin.box.wordWrap = true;
            GUI.skin.label.wordWrap = true;

            GUI.Box(new Rect(20, 20, w - 40, 150), "FireDrill phone\n\n" + MapLine() +
                    "\nTraining still runs in the demo building; the registered map is not used by training yet.");
            if (error != null) GUI.Label(new Rect(24, 175, w - 48, 60), error);
            if (mobile != null)
            {
                float bw = (w - 60) / 2;
                if (GUI.Button(new Rect(20, h - 140, bw, 110), "Training")) StartTraining();
                if (GUI.Button(new Rect(40 + bw, h - 140, bw, 110), "Floor registration\n(instructor)")) StartRegistration();
            }
            GUI.matrix = matrix;
        }

        string MapLine()
        {
            if (mapError != null) return "Saved floor map cannot be read: " + mapError;
            string draft = hasDraft ? "\nA registration draft is in progress (Floor registration > Continue draft)." : "";
            if (saved == null) return "No floor map saved yet." + draft;
            int doors = saved.Edges.Count(e => e.Type == EdgeType.Door);
            return $"Floor map v{saved.Version} ({saved.BuildingId}): {saved.Zones.Count} zones, {saved.Edges.Count} doorways " +
                   $"({doors} doors), {saved.Objects.Count} objects, A-B {saved.Anchors.BaselineM:F2} m, saved {saved.CreatedAt}" + draft;
        }
    }
}
