using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Maps;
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
    ///  - The map list (v2 L4 4.9) shows the server's maps and the versions kept on this phone. Choosing one downloads it
    ///    when needed and checks it (MapBundle); the last choice is opened again without the server.
    ///  - "Open" loads Bootstrap.unity (scene <see cref="TrainingScene"/>) on the chosen map, with the phone app shell
    ///    (App/PhoneShell.cs) that does everything from the alignment to the next student in that one scene.
    ///    Until the web editor can
    ///    make maps, the floor registered on this phone stays in the list as well (RegisteredFloorMapSource).
    ///    "Demo building" trains in zone_graph.json with the A/B of mobile_runtime.json (test only).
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

        ConfigSet config;
        MapCache cache;
        MapCatalog catalog;
        /// <summary>The downloaded map chosen for training; null = the floor registered on this phone, if any.</summary>
        BundleFloorMapSource downloaded;
        string chooseError;
        /// <summary>Sends what earlier runs left on the phone while the menu is open; null = nothing left or no server.</summary>
        ServerClient unsent;
        PhoneServer server;
        bool useRegistered, editServer;
        string serverUrl = "http://", deviceId = "", deviceToken = "", serverError;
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
                config = ConfigSet.Load(configDir);
                cache = new MapCache(Path.Combine(Application.persistentDataPath, "maps"), mobile.Maps?.KeepVersions ?? 1);
                Connect();
            }
            catch (Exception e) { error = "설정 파일 오류: " + e.Message; }
            var store = new FloorMapStore(Path.Combine(Application.persistentDataPath, "floormap"));
            floorMapPath = store.CurrentPath;
            saved = store.LoadCurrent(out mapError);
            hasDraft = File.Exists(store.DraftPath);
            if (mobile != null && saved != null) CheckTrainingMap();
            if (cache?.Last != null) Open(cache.Last.FloorMapId, cache.Last.Version);
            useRegistered = downloaded == null && saved != null;
        }

        void OnDestroy()
        {
            catalog?.Dispose();
            unsent?.Dispose();
        }

        void Update()
        {
            catalog?.Update();
            unsent?.Update(Time.unscaledDeltaTime);
        }

        static string RunsDir => Path.Combine(Application.persistentDataPath, "runs"); // RunRecorder's folder

        // ---- downloaded maps ---------------------------------------------------------------------

        /// <summary>Server address from server.json (or app_config.json), then a first look at its map list.</summary>
        void Connect()
        {
            catalog?.Dispose();
            server = PhoneServer.Load(config.App, out serverError);
            if (server != null) (serverUrl, deviceId, deviceToken) = (server.ServerUrl, server.DeviceId, server.DeviceToken);
            catalog = new MapCatalog(server == null ? null : new MapServer(server, config.Runtime.Network.RequestTimeoutS), cache);
            var left = RunOutbox.AnyIn(RunsDir) ? new RunOutbox(RunsDir) : null;
            catalog.InUse = id => left?.Entries.Where(e => e.FloorMapId == id).Select(e => e.FloorMapVersion).ToList();
            unsent?.Dispose();
            unsent = null;
            if (left != null && server != null)
            {
                var app = new AppConfig { ServerUrl = server.ServerUrl, DeviceId = server.DeviceId, DeviceToken = server.DeviceToken };
                unsent = new ServerClient(app, config.Runtime.Network, config.Runtime.Flow.RunCreateWaitS);
                unsent.UseOutbox(left);
                unsent.CheckHealth(_ => { });
            }
            catalog.Refresh();
        }

        void Choose(MapRow row, int version)
        {
            chooseError = null;
            catalog.Prepare(row.FloorMapId, version, ok => { if (ok) Open(row.FloorMapId, version); });
        }

        /// <summary>Read the cached version again, with the same check as on download.</summary>
        void Open(string floorMapId, int version)
        {
            try
            {
                downloaded = BundleFloorMapSource.Open(cache, floorMapId, version, mobile);
                useRegistered = false;
                chooseError = null;
                cache.Choose(floorMapId, version, downloaded.Scenario.Id);
                Debug.Log($"[FireDrill] map chosen: {floorMapId} v{version}");
            }
            catch (FloorMapException e)
            {
                downloaded = null;
                chooseError = $"{floorMapId} v{version}은 이 폰에서 쓸 수 없습니다:\n" +
                              FloorMapStore.IssueSummary(e.Issues, 4);
                Debug.LogWarning("[FireDrill] " + chooseError);
            }
        }

        /// <summary>Same conversion Bootstrap will run, done here so the instructor sees what is missing before training.</summary>
        void CheckTrainingMap()
        {
            try
            {
                trainingMap = RegisteredFloorMapSource.Open(floorMapPath, config, mobile,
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

        /// <summary>Training on the chosen map (onFloor = true) or in the demo building (test). With
        /// <paramref name="walkCheck"/> the same scene runs the walk accuracy check instead of a run (SPEC_MOBILE 4.6).</summary>
        void StartTraining(bool onFloor, bool walkCheck = false)
        {
            string path = floorMapPath;
            // PlatformArgs is static and outlives the scene: set the mode every time.
            BootstrapOptions.PlatformArgs["walk_check"] = walkCheck ? "on" : "off";
            bool shell = onFloor && !useRegistered; // only a map of the server has sessions and runs there (I12)
            BootstrapOptions.PlatformArgs["phone_shell"] = shell ? "on" : "off";
            BootstrapOptions.ServerUrl = shell ? server?.ServerUrl : null;
            BootstrapOptions.DeviceId = shell ? server?.DeviceId : null;
            BootstrapOptions.DeviceToken = shell ? server?.DeviceToken : null;
            BootstrapOptions.Offline = shell ? server == null : (bool?)null; // no server: aligning works, training is refused
            var (maps, map) = (cache, downloaded?.Map);
            if (!onFloor) BootstrapOptions.MapSource = null;
            else if (useRegistered)
                BootstrapOptions.MapSource = (cfg, mob) =>
                {
                    var source = RegisteredFloorMapSource.Open(path, cfg, mob, out var problems, out _);
                    return source ?? throw new ConfigException("floor map", string.Join("; ", problems));
                };
            else BootstrapOptions.MapSource = (cfg, mob) => BundleFloorMapSource.Open(maps, map.FloorMapId, map.Version, mob);
            Debug.Log("[FireDrill] " + (walkCheck ? "walk accuracy check" : "training") + " " +
                      (!onFloor ? "in the demo building" : useRegistered ? $"on the registered floor ({saved?.BuildingId} v{saved?.Version})"
                                 : $"on {map.FloorMapId} v{map.Version}"));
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

            if (editServer) { DrawServer(w, h); GUI.matrix = matrix; return; }

            string text = "FireDrill 화재 대피 훈련\n\n" + ChosenLine();
            if (error != null) text += "\n\n" + error;
            float listW = w * 0.42f;
            GUI.Box(new Rect(listW + 40, 20, w - listW - 60, h - 190), text);
            if (catalog != null) DrawMaps(new Rect(20, 20, listW, h - 190));
            if (config != null)
            {
                float bw = (w - 100) / 4;
                GUI.enabled = useRegistered ? trainingMap != null : downloaded != null;
                if (GUI.Button(new Rect(20, h - 150, bw, 120), useRegistered ? "훈련 시작\n(등록한 층)" : "이 맵 열기\n(정렬·훈련·현장 확인)")) StartTraining(onFloor: true);
                GUI.enabled = useRegistered && trainingMap != null; // a downloaded map has it under field check
                // Same map and wearing checks as training, then marks instead of a run (SPEC_MOBILE 4.6, PLAN M2).
                if (GUI.Button(new Rect(40 + bw, h - 150, bw, 120), "보행 정확도\n(등록한 층)")) StartTraining(onFloor: true, walkCheck: true);
                GUI.enabled = true;
                if (GUI.Button(new Rect(60 + 2 * bw, h - 150, bw, 120), "데모 건물\n(시험용)")) StartTraining(onFloor: false);
                if (GUI.Button(new Rect(80 + 3 * bw, h - 150, bw, 120), "층 등록\n(예전 방식)")) StartRegistration();
            }
            GUI.matrix = matrix;
        }

        /// <summary>One row per map; the phone never changes to a newer version by itself.</summary>
        void DrawMaps(Rect area)
        {
            const float rowH = 56, gap = 6;
            GUI.Box(area, "맵 목록");
            float x = area.x + 10, y = area.y + 30, w = area.width - 20;
            GUI.enabled = !catalog.Busy;
            if (GUI.Button(new Rect(x, y, w / 2 - 3, 44), "새로고침")) catalog.Refresh();
            if (GUI.Button(new Rect(x + w / 2 + 3, y, w / 2 - 3, 44), "서버 설정")) editServer = true;
            y += 44 + gap;
            string message = serverError ?? catalog.Message;
            if (message.Length > 0)
            {
                GUI.Label(new Rect(x, y, w, 60), message);
                y += 60 + gap;
            }
            int hidden = 0;
            foreach (var row in catalog.Rows)
            {
                if (y + rowH > area.yMax - 24) { hidden++; continue; }
                bool chosen = !useRegistered && downloaded?.Map.FloorMapId == row.FloorMapId;
                bool offer = row.CachedVersion > 0 && row.HasNewer;
                string label = (chosen ? "● " : "") + row.Name + "\n" +
                               (row.CachedVersion > 0 ? $"이 폰에 v{row.CachedVersion}" : $"서버 v{row.ServerVersion} · 눌러서 받기");
                if (GUI.Button(new Rect(x, y, offer ? w * 0.62f : w, rowH), label))
                    Choose(row, row.CachedVersion > 0 ? row.CachedVersion : row.ServerVersion);
                if (offer && GUI.Button(new Rect(x + w * 0.62f + gap, y, w * 0.38f - gap, rowH), $"새 버전 v{row.ServerVersion}\n받기"))
                    Choose(row, row.ServerVersion);
                y += rowH + gap;
            }
            if (saved != null && y + rowH <= area.yMax - 24)
            {
                if (GUI.Button(new Rect(x, y, w, rowH), (useRegistered ? "● " : "") + $"이 폰에 등록한 층 v{saved.Version}\n(예전 방식)")) useRegistered = true;
            }
            GUI.enabled = true;
            if (hidden > 0) GUI.Label(new Rect(x, area.yMax - 24, w, 24), $"외 {hidden}개");
        }

        void DrawServer(float w, float h)
        {
            GUI.Box(new Rect(20, 20, w - 40, h - 40), "서버 설정\n노트북에서 켠 서버의 주소, 이 폰의 이름과 토큰 (서버의 DEVICE_TOKENS와 같게)");
            string Field(float y, string label, string value)
            {
                GUI.Label(new Rect(40, y, 160, 44), label);
                return GUI.TextField(new Rect(200, y, w - 260, 44), value, 200);
            }
            serverUrl = Field(90, "주소", serverUrl);
            deviceId = Field(144, "기기 이름", deviceId);
            deviceToken = Field(198, "기기 토큰", deviceToken);
            if (serverError != null) GUI.Label(new Rect(40, 252, w - 100, 50), serverError);
            if (GUI.Button(new Rect(40, 310, 200, 60), "저장"))
            {
                var server = new PhoneServer { ServerUrl = serverUrl.Trim(), DeviceId = deviceId.Trim(), DeviceToken = deviceToken.Trim() };
                serverError = server.Problem();
                if (serverError == null)
                {
                    try
                    {
                        server.Save();
                        editServer = false;
                        Connect();
                    }
                    catch (IOException e) { serverError = "저장하지 못했습니다: " + e.Message; }
                }
            }
            if (GUI.Button(new Rect(260, 310, 200, 60), "닫기")) { editServer = false; serverError = null; }
        }

        string ChosenLine()
        {
            if (chooseError != null) return chooseError;
            if (useRegistered) return MapLine() + TrainingLine();
            if (downloaded == null) return "훈련할 맵을 왼쪽에서 고르세요.";
            var (map, bundle) = (downloaded.Map, downloaded.Bundle);
            string notes = bundle.Notes.Count > 0 ? "\n\n참고:\n- " + string.Join("\n- ", bundle.Notes) : "";
            return $"{bundle.Name} v{map.Version} ({map.FloorMapId})\n" +
                   $"구역 {map.Zones.Count}개, 문 {map.Edges.Count(e => e.Type == EdgeType.Door)}개, 물건 {map.Objects.Count}개, A-B {map.Anchors.BaselineM:F2} m\n" +
                   $"버튼 {bundle.Buttons.Count}개\n" +
                   $"시나리오: {downloaded.Scenario.Title ?? downloaded.Scenario.Id}, 불 {downloaded.Graph.Zone(downloaded.Scenario.Fire.OriginZone).Name}\n" +
                   $"\n정렬할 바닥 모서리\nA: {map.Anchors.A.Note}\nB: {map.Anchors.B.Note}" + notes;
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
