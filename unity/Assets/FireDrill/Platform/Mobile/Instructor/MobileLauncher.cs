using System;
using System.Collections.Generic;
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
    ///  - Training loads Bootstrap.unity (scene <see cref="TrainingScene"/>) on the saved floor map: the menu converts
    ///    it first (RegisteredFloorMapSource) and lists what is still missing, so training never starts on a map it
    ///    cannot use. "Demo building" trains in zone_graph.json with the A/B of mobile_runtime.json (test only).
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
        string configDir, error, mapError, floorMapPath;
        FloorMap saved;
        bool hasDraft;
        /// <summary>The saved map converted for training, or null; problems say why not, notes what it leaves out.</summary>
        RegisteredFloorMapSource trainingMap;
        List<string> trainingProblems = new List<string>(), trainingNotes = new List<string>();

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
            catch (Exception e) { error = "설정 파일 오류: " + e.Message; }
            var store = new FloorMapStore(Path.Combine(Application.persistentDataPath, "floormap"));
            floorMapPath = store.CurrentPath;
            saved = store.LoadCurrent(out mapError);
            hasDraft = File.Exists(store.DraftPath);
            if (mobile != null && saved != null) CheckTrainingMap();
        }

        /// <summary>Same conversion Bootstrap will run, done here so the instructor sees what is missing before training.</summary>
        void CheckTrainingMap()
        {
            try
            {
                trainingMap = RegisteredFloorMapSource.Open(floorMapPath, ConfigSet.Load(configDir), mobile,
                                                            out trainingProblems, out trainingNotes);
            }
            catch (Exception e)
            {
                trainingMap = null;
                trainingProblems = new List<string> { "설정 파일 오류: " + e.Message };
            }
            foreach (var p in trainingProblems) Debug.Log("[FireDrill] floor map not ready: " + p);
            foreach (var n in trainingNotes) Debug.Log("[FireDrill] floor map note: " + n);
        }

        /// <summary>Training on the saved floor map (registered = true) or in the demo building (test). With
        /// <paramref name="walkCheck"/> the same scene runs the walk accuracy check instead of a run (SPEC_MOBILE 4.6).</summary>
        void StartTraining(bool registered, bool walkCheck = false)
        {
            string path = floorMapPath;
            // PlatformArgs is static and outlives the scene: set the mode every time.
            BootstrapOptions.PlatformArgs["walk_check"] = walkCheck ? "on" : "off";
            BootstrapOptions.MapSource = registered
                ? (config, mob) =>
                {
                    var source = RegisteredFloorMapSource.Open(path, config, mob, out var problems, out _);
                    return source ?? throw new ConfigException("floor map", string.Join("; ", problems));
                }
                : (Func<ConfigSet, MobileRuntimeConfig, IFloorMapSource>)null;
            Debug.Log("[FireDrill] " + (walkCheck ? "walk accuracy check" : "training") + " " +
                      (registered ? $"on the saved floor map ({saved?.BuildingId} v{saved?.Version})" : "in the demo building"));
            SceneManager.LoadScene(TrainingScene);
        }

        void StartRegistration()
        {
            try
            {
                string Text(string name) => File.ReadAllText(Path.Combine(configDir, name));
                var settings = InstructorSettings.FromJson(Text("mobile_probe.json"), Text("mobile_instructor.json"));
                var problem = settings.Problem();
                if (problem != null) { error = problem; return; }
                // The template scenario's NPC ids, so a scenario made from this map keeps their names and personas.
                var template = FireDrillJson.Deserialize<Scenario>(Text("scenario.json"));
                var npcIds = template.Npcs.Select(n => n.Id).ToArray();
                var elevatorNpcs = template.Npcs.Where(n => n.InitialAction == NpcAction.GoElevator).Select(n => n.Id).ToArray();
                BuildEditor(settings, npcIds, elevatorNpcs);
            }
            catch (Exception e)
            {
                error = "층 등록을 열 수 없습니다: " + e.Message;
                Debug.LogError("[FireDrill] " + error);
            }
        }

        /// <summary>AR Session, XR Origin (plane and raycast managers) and the editor, like MobilePlatform.BuildArRig.</summary>
        void BuildEditor(InstructorSettings settings, string[] npcIds, string[] elevatorNpcs)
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
            editor.elevatorNpcHints = elevatorNpcs;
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

            string text = "FireDrill 화재 대피 훈련\n\n" + MapLine() + TrainingLine();
            if (error != null) text += "\n\n" + error;
            GUI.Box(new Rect(20, 20, w - 40, h - 190), text);
            if (mobile != null)
            {
                float bw = (w - 100) / 4;
                GUI.enabled = trainingMap != null;
                if (GUI.Button(new Rect(20, h - 150, bw, 120), "훈련 시작\n(이 층)")) StartTraining(registered: true);
                // Same map and wearing checks as training, then marks instead of a run (SPEC_MOBILE 4.6, PLAN M2).
                if (GUI.Button(new Rect(40 + bw, h - 150, bw, 120), "보행 정확도\n(M2 측정)")) StartTraining(registered: true, walkCheck: true);
                GUI.enabled = true;
                if (GUI.Button(new Rect(60 + 2 * bw, h - 150, bw, 120), "데모 건물\n(시험용)")) StartTraining(registered: false);
                if (GUI.Button(new Rect(80 + 3 * bw, h - 150, bw, 120), "층 등록\n(교관)")) StartRegistration();
            }
            GUI.matrix = matrix;
        }

        string TrainingLine()
        {
            if (saved == null) return "";
            const int max = 4;
            string Lines(List<string> list) => string.Join("\n", list.Take(max).Select(x => "- " + x)) +
                                               (list.Count > max ? $"\n- … 외 {list.Count - max}개" : "");
            string notes = trainingNotes.Count > 0 ? "\n참고 (이 층에서 빠지는 것):\n" + Lines(trainingNotes) : "";
            if (trainingMap == null) return "\n\n아직 훈련할 수 없습니다. 층 등록에서 고칠 것:\n" + Lines(trainingProblems) + notes;
            var plan = trainingMap.Plan;
            var graph = trainingMap.Graph;
            return $"\n\n훈련 준비 완료: 출발 {graph.Zone(plan.StartZone).Name}, 서류 {graph.Zone(plan.ErrandZone).Name}, " +
                   $"불 {graph.Zone(plan.Scenario.Fire.OriginZone).Name}" + notes;
        }

        string MapLine()
        {
            if (mapError != null) return "저장된 층 지도를 읽을 수 없습니다: " + mapError;
            string draft = hasDraft ? "\n등록하던 임시 저장본이 있습니다 (층 등록 > 임시 저장 이어 하기)." : "";
            if (saved == null) return "저장된 층 지도가 아직 없습니다. 먼저 '층 등록'을 하세요." + draft;
            int doors = saved.Edges.Count(e => e.Type == EdgeType.Door);
            return $"층 지도 v{saved.Version} ({saved.BuildingId}): 구역 {saved.Zones.Count}개, 출입구 {saved.Edges.Count}개 " +
                   $"(문 {doors}개), 물건 {saved.Objects.Count}개, A-B {saved.Anchors.BaselineM:F2} m, 저장 {saved.CreatedAt}" + draft;
        }
    }
}
