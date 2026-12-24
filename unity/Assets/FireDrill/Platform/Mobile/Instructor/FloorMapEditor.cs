using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace FireDrill.Platform.Mobile.Instructor
{
    /// <summary>
    /// Instructor floor registration (SPEC_MOBILE 3 ①②, 4.2–4.3): handheld phone, touch only.
    /// A on a detected upward plane, B and every floor point on the A-height plane, upper points on a vertical
    /// plane. Zones, doorways, objects, NPC starts and the fire zone go into a draft that is saved after every
    /// edit; Save runs the reference checks and replaces the current map only when they pass.
    ///
    /// Lessons from the 11/28 FloorProbe field run, built in here:
    ///  - the handle is registered with the door CLOSED (an open leaf projected onto the jamb plane gave 30 cm):
    ///    the handle capture is refused until "Door is closed" is pressed for that doorway;
    ///  - upper points show their height live at the crosshair, and a finished doorway shows its width x height
    ///    so it can be compared with a tape at once (11/28: top registered 2.01 m, real 1.90 m);
    ///  - every capture is taken at the screen-centre crosshair, wherever the finger lands (a finger hides the
    ///    point and lands elsewhere; 11/29 main app A-B 2.73 m vs 2.00 m);
    ///  - buttons sit in two narrow side columns, never over the crosshair or the bottom of the view;
    ///  - the readout shows the camera height above the A plane and above the lowest detected plane.
    /// The FloorProbe app and its build script are left as they are.
    /// In the phone app it runs from the start menu (MobileLauncher), in the same app as training, so training
    /// reads the map it saves under persistentDataPath/floormap.
    /// </summary>
    public sealed class FloorMapEditor : MonoBehaviour
    {
        public ARRaycastManager rays;
        public ARPlaneManager planes;
        public Camera view;
        public InstructorSettings settings = new InstructorSettings();
        /// <summary>Optional scenario.json the map must satisfy (SPEC_MOBILE 4.3). Null = map checks only.</summary>
        public TextAsset scenarioJson;
        /// <summary>NPC ids to register when no scenario is checked (the template scenario's NPCs, so a scenario
        /// made from this map keeps their names). Empty = npc_1, npc_2, ...</summary>
        public string[] npcIdHints = Array.Empty<string>();
        /// <summary>Template NPCs that head for the elevator: training then needs an elevator_button object.</summary>
        public string[] elevatorNpcHints = Array.Empty<string>();
        /// <summary>Back to the app's start menu; null hides the button (stand-alone instructor build).</summary>
        public Action onMenu;

        enum Stage { Start, AnchorA, AnchorB, Edit }
        enum Tool { None, Zone, Edge, Object, Npc, Fire, Start, Check }
        enum Surface { DetectedPlane, Floor, DoorPlane, UprightPlane }

        static readonly ZoneType[] ZoneTypes = (ZoneType[])Enum.GetValues(typeof(ZoneType));
        static readonly EdgeType[] EdgeTypes = (EdgeType[])Enum.GetValues(typeof(EdgeType));
        static readonly ObjectKind[] Kinds = (ObjectKind[])Enum.GetValues(typeof(ObjectKind));
        static readonly FloorCheckPoint[] CheckPoints = { FloorCheckPoint.JambLeft, FloorCheckPoint.JambRight, FloorCheckPoint.TopLeft, FloorCheckPoint.TopRight, FloorCheckPoint.Handle };

        FloorMapStore store;
        Scenario scenario;
        FloorMap current, draft, savedDraft;
        string startError;
        Stage stage = Stage.Start;
        Tool tool = Tool.None;
        bool newMap;
        string feedback = "";

        // alignment
        Vector3 worldA, worldB;
        YawTransform align;
        bool aligned;

        // tool state
        readonly List<Vec2> zonePoints = new List<Vec2>();
        int zoneType, edgeType, kind, edgeStep, objectStep, checkEdge, checkStep;
        float ceiling;
        bool movable = true, doorOpen;
        bool doorClosed; // the instructor confirmed the door of the doorway being registered is closed (handle step)
        FloorEdge edge;
        int sideFromHandle; // 0 = both sides (null), 1 = from, 2 = to
        Vec3 objectFloor;
        readonly List<float> checkErrors = new List<float>();
        int npcIndex;

        // input and drawing
        readonly List<(Rect rect, Action action)> buttons = new List<(Rect, Action)>();
        readonly List<(Rect rect, Action action)> drawnButtons = new List<(Rect, Action)>();
        readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();
        bool pressOnButton; // the current touch began on a drawn button: its release never captures
        TouchScreenKeyboard keyboard;
        Action<string> keyboardDone;
        bool hideGui;

        bool Tracking => ARSession.state == ARSessionState.SessionTracking;

        static string SessionLabel => ARSession.state switch
        {
            ARSessionState.SessionTracking => "추적 중",
            ARSessionState.SessionInitializing => "위치 잡는 중",
            ARSessionState.Ready => "준비됨",
            ARSessionState.CheckingAvailability => "AR 확인 중",
            ARSessionState.Installing => "AR 설치 중",
            ARSessionState.NeedsInstall => "AR 설치 필요",
            ARSessionState.Unsupported => "AR 미지원",
            _ => "AR 꺼짐",
        };
        float UiScale => Mathf.Min(Screen.width / 800f, Screen.height / 400f);
        static Vector2 Crosshair => new Vector2(Screen.width, Screen.height) / 2;

        // ── lifecycle ──────────────────────────────────────────────────────────

        void Start()
        {
            store = new FloorMapStore(Path.Combine(Application.persistentDataPath, "floormap"));
            current = store.LoadCurrent(out startError);
            savedDraft = store.LoadDraft(out _);
            if (scenarioJson != null)
            {
                try { scenario = FireDrillJson.Deserialize<Scenario>(scenarioJson.text); }
                catch (Exception e) { startError = "scenario: " + e.Message; }
            }
            var problem = settings.Problem();
            if (problem != null) startError = problem;
            ceiling = settings.defaultCeilingH;
        }

        void OnApplicationPause(bool paused)
        {
            if (paused) LoseAlignment("앱이 잠시 멈췄습니다.");
        }

        void LoseAlignment(string why)
        {
            if (!aligned && stage != Stage.AnchorB) return;
            aligned = false;
            if (draft != null)
            {
                store.SaveDraft(draft);
                stage = Stage.AnchorA;
                feedback = why + " 임시 저장해 두었습니다. A와 B를 다시 짚으면 이어서 할 수 있습니다.";
            }
        }

        void Update()
        {
            if (keyboard != null && keyboard.status != TouchScreenKeyboard.Status.Visible)
            {
                if (keyboard.status == TouchScreenKeyboard.Status.Done) keyboardDone?.Invoke(keyboard.text);
                keyboard = null;
            }
            if (!Tracking && (aligned || stage == Stage.AnchorB)) LoseAlignment("위치 추적을 잃었습니다.");
            HandleTouch();
        }

        // ── starting points ────────────────────────────────────────────────────

        void BeginNew()
        {
            string building = settings.defaultBuildingId;
            draft = new FloorMap
            {
                FloorMapId = "fm_" + building, BuildingId = building, CreatedAt = DateTime.Now.ToString("o"),
                Device = SystemInfo.deviceModel, Fire = new FloorFire { OriginZone = "" },
            };
            newMap = true;
            stage = Stage.AnchorA;
            feedback = "새 지도입니다. '저장'이 모든 검사를 통과하기 전까지 기존 저장본은 그대로 남습니다.";
        }

        void BeginEdit(FloorMap from, string what)
        {
            draft = from.Clone();
            newMap = false;
            stage = Stage.AnchorA;
            feedback = $"{what}: 등록 때와 같은 A와 B를 짚으세요 (메모와 사진 참고).";
        }

        // ── input ──────────────────────────────────────────────────────────────

        void HandleTouch()
        {
            var touch = Touchscreen.current?.primaryTouch;
            if (touch == null) return;
            var pixel = touch.position.ReadValue();
            var gui = new Vector2(pixel.x, Screen.height - pixel.y) / UiScale;
            bool onButton = drawnButtons.Any(b => b.rect.Contains(gui));
            if (touch.press.wasPressedThisFrame) pressOnButton = onButton;
            if (!touch.press.wasReleasedThisFrame || keyboard != null) return;
            foreach (var (rect, action) in drawnButtons)
                if (rect.Contains(gui)) { action(); return; }
            if (pressOnButton) return; // a finger that slid off a button is not a capture
            // Everything outside a drawn button captures at the crosshair, never under the finger.
            if (Tracking && CaptureAllowed) Capture(Crosshair);
        }

        bool CaptureAllowed => draft != null && stage != Stage.Start && keyboard == null && (stage == Stage.AnchorA || stage == Stage.AnchorB ||
                               (stage == Stage.Edit && aligned && tool != Tool.None && !(tool == Tool.Check && checkEdge < 0)));

        Surface CurrentSurface => stage switch
        {
            Stage.AnchorA => Surface.DetectedPlane,
            Stage.Edit when tool == Tool.Edge && (edgeStep == 2 || edgeStep == 3) => Surface.DoorPlane,
            Stage.Edit when tool == Tool.Object && objectStep == 1 => Surface.UprightPlane,
            Stage.Edit when tool == Tool.Check && checkStep >= 2 => Surface.DoorPlane,
            _ => Surface.Floor,
        };

        /// <summary>The edge whose vertical plane receives upper points: the one being registered or checked.</summary>
        FloorEdge PlaneEdge => tool == Tool.Check ? CheckTarget : edge;

        bool Resolve(Vector2 pixel, out Vector3 world, out string why)
        {
            world = default;
            why = null;
            var sight = view.ScreenPointToRay(pixel);
            switch (CurrentSurface)
            {
                case Surface.DetectedPlane:
                    if (rays.Raycast(pixel, hits, TrackableType.PlaneWithinPolygon))
                        foreach (var h in hits)
                            if (h.trackable is ARPlane p && p.alignment == PlaneAlignment.HorizontalUp) { world = h.pose.position; return true; }
                    why = "그곳에서 바닥면을 찾지 못했습니다. 폰을 천천히 움직이며 다시 누르세요.";
                    return false;
                case Surface.Floor:
                    return Intersect(new Plane(Vector3.up, worldA), sight, out world, out why, "화면에 보이는 바닥에 + 를 맞추세요.");
                case Surface.DoorPlane:
                {
                    var e = PlaneEdge;
                    var l = ToWorld(e.JambLeft);
                    var r = ToWorld(e.JambRight);
                    return Intersect(new Plane(Vector3.Cross(r - l, Vector3.up).normalized, l), sight, out world, out why, "출입구를 정면으로 보고 문틀 안쪽을 겨누세요.");
                }
                default:
                {
                    var foot = ToWorld(objectFloor);
                    var normal = Vector3.ProjectOnPlane(view.transform.position - foot, Vector3.up);
                    if (normal.sqrMagnitude < 1e-4f) { why = "물건에서 조금 물러나세요."; return false; }
                    return Intersect(new Plane(normal.normalized, foot), sight, out world, out why, "바닥 점 위의 물건을 겨누세요.");
                }
            }
        }

        bool Intersect(Plane plane, Ray sight, out Vector3 world, out string why, string fail)
        {
            world = default;
            why = null;
            if (plane.Raycast(sight, out var range) && range <= view.farClipPlane) { world = sight.GetPoint(range); return true; }
            why = fail;
            return false;
        }

        Vec3 ToBuilding(Vector3 w) => align.ToBuilding(new Vec3(w.x, w.y, w.z));
        Vector3 ToWorld(Vec3 b) { var w = align.ToWorld(b); return new Vector3(w.X, w.Y, w.Z); }
        static Vec3 R(Vec3 v) => new Vec3(Mathf.Round(v.X * 1000) / 1000, Mathf.Round(v.Y * 1000) / 1000, Mathf.Round(v.Z * 1000) / 1000);

        void Capture(Vector2 pixel)
        {
            if (!Tracking || !CaptureAllowed) return;
            if (!Resolve(pixel, out var world, out var why)) { feedback = why; return; }
            feedback = "";
            switch (stage)
            {
                case Stage.AnchorA: CaptureA(world); return;
                case Stage.AnchorB: CaptureB(world); return;
            }
            var b = R(ToBuilding(world));
            switch (tool)
            {
                case Tool.Zone: zonePoints.Add(b.Xz); break;
                case Tool.Edge: CaptureEdge(b); break;
                case Tool.Object: CaptureObject(b); break;
                case Tool.Npc: CaptureNpc(b); break;
                case Tool.Fire: CaptureFire(b); break;
                case Tool.Start: CaptureStart(b); break;
                case Tool.Check: CaptureCheck(b); break;
            }
        }

        void CaptureA(Vector3 world)
        {
            float above = view.transform.position.y - world.y;
            if (above < settings.handHeightMin || above > settings.handHeightMax)
            {
                feedback = $"카메라가 그 면에서 {above:F2} m 위에 있습니다 (손 높이는 {settings.handHeightMin:F1}-{settings.handHeightMax:F1} m). " +
                           "바닥이 아닌 것 같습니다. 폰을 평소처럼 들고 A를 다시 누르세요.";
                return;
            }
            worldA = world;
            stage = Stage.AnchorB;
        }

        void CaptureB(Vector3 world)
        {
            // No baseline yet (new map, or a draft interrupted before B): this B sets it. Zones cannot exist without one.
            float? saved = draft.Anchors.BaselineM > 0 ? draft.Anchors.BaselineM : (float?)null;
            var r = TwoPointAlignment.Solve(new Vec3(worldA.x, worldA.y, worldA.z), new Vec3(world.x, world.y, world.z), saved, settings.Limits);
            switch (r.Status)
            {
                case AlignmentStatus.BaselineTooShort: feedback = $"A-B가 {r.BaselineM:F2} m입니다. {settings.minBaseline:F1} m 이상이어야 합니다 (3 m 권장)."; return;
                case AlignmentStatus.HeightMismatch: feedback = $"B가 A 바닥 높이와 {r.HeightDiffM:F2} m 다릅니다. 바닥 모서리를 누르세요."; return;
                case AlignmentStatus.BaselineMismatch:
                    feedback = $"A-B가 {r.BaselineM:F2} m, 등록값은 {saved:F2} m입니다. A·B 위치와 순서를 확인하고 A부터 다시 누르세요.";
                    stage = Stage.AnchorA;
                    return;
            }
            worldB = world;
            align = r.Transform;
            aligned = true;
            if (saved == null)
            {
                draft.Anchors.BaselineM = Mathf.Round(r.BaselineM * 1000) / 1000;
                draft.Anchors.A.Pos = new Vec3(0, 0, 0);
                draft.Anchors.B.Pos = new Vec3(0, 0, draft.Anchors.BaselineM);
                store.SaveDraft(draft);
                feedback = $"A-B 거리 {draft.Anchors.BaselineM:F2} m. A·B 안내 사진을 찍은 뒤 구역을 등록하세요.";
            }
            else feedback = $"정렬됨: A-B {r.BaselineM:F2} m (등록 {saved:F2}, 차이 {r.BaselineErrorM * 100:F1} cm). " +
                            "A·B 순서는 문틀 윤곽이 맞아야 확인됩니다.";
            stage = Stage.Edit;
        }

        // ── tools ──────────────────────────────────────────────────────────────

        void SetTool(Tool t)
        {
            tool = t;
            zonePoints.Clear();
            edge = null;
            doorClosed = false;
            edgeStep = objectStep = checkStep = 0;
            checkEdge = -1;
            checkErrors.Clear();
            feedback = "";
        }

        void Changed()
        {
            store.SaveDraft(draft);
        }

        static string NextId(string prefix, IEnumerable<string> taken)
        {
            var set = new HashSet<string>(taken);
            for (int n = 1; ; n++)
                if (!set.Contains(prefix + n)) return prefix + n;
        }

        static string Snake<T>(T value) where T : struct => FireDrillJson.Serialize(value).Trim('"');

        void FinishZone()
        {
            if (zonePoints.Count < 3) { feedback = "구역은 모서리가 3개 이상 필요합니다."; return; }
            var poly = new List<Vec2>(zonePoints);
            if (FloorMapGeometry.SignedArea(poly) < 0) poly.Reverse(); // store counter-clockwise whatever the tap order
            if (FloorMapGeometry.SignedArea(poly) <= 0) { feedback = "모서리가 한 줄로 놓였습니다. 구역을 둘러싸는 모서리를 누르세요."; return; }
            var type = ZoneTypes[zoneType];
            string id = NextId($"z_{Snake(type)}_", draft.Zones.Select(z => z.Id));
            draft.Zones.Add(new FloorZone { Id = id, Type = type, Name = FloorMapScenario.DefaultZoneName(type, id), Polygon = poly, CeilingH = ceiling });
            zonePoints.Clear();
            Changed();
            feedback = $"{id} 저장 ({FloorMapGeometry.SignedArea(poly):F1} m²). 이름을 바꾸거나 다음 구역을 누르세요.";
        }

        void CaptureEdge(Vec3 p)
        {
            if (edgeStep == 4) { edge = null; edgeStep = 0; } // a floor tap after review starts the next doorway
            var type = EdgeTypes[edgeType];
            switch (edgeStep)
            {
                case 0:
                    edge = new FloorEdge { Type = type, JambLeft = p };
                    doorClosed = false;
                    edgeStep = 1;
                    WarnNearAnchors(p);
                    return;
                case 1:
                    if (Vec2.Distance(p.Xz, edge.JambLeft.Xz) < settings.distanceTolerance) { feedback = "두 번째 문틀이 첫 번째와 너무 가깝습니다."; return; }
                    edge.JambRight = p;
                    WarnNearAnchors(p);
                    if (type == EdgeType.Door) { edgeStep = 2; return; }
                    FinishEdge();
                    return;
                case 2:
                {
                    float h = p.Y - Math.Max(edge.JambLeft.Y, edge.JambRight.Y);
                    if (h < settings.minimumDoorHeight) { feedback = $"윗부분이 바닥에서 {h:F2} m밖에 안 됩니다. 문틀 윗부분을 겨누세요."; return; }
                    edge.TopY = p.Y;
                    edgeStep = 3;
                    feedback = $"출입구 {DoorSize(edge)}. 줄자로 재 보고 다르면 '마지막 취소'.";
                    return;
                }
                case 3:
                {
                    if (!doorClosed) { feedback = "먼저 문을 닫고 '문 닫았음'을 누르세요."; return; }
                    var dir = new Vector2(edge.JambRight.X - edge.JambLeft.X, edge.JambRight.Z - edge.JambLeft.Z);
                    float along = Vector2.Dot(new Vector2(p.X - edge.JambLeft.X, p.Z - edge.JambLeft.Z), dir.normalized);
                    if (p.Y < settings.handleMinHeight || p.Y > settings.handleMaxHeight ||
                        along < -settings.distanceTolerance || along > dir.magnitude + settings.distanceTolerance)
                    {
                        feedback = $"손잡이는 이 출입구 안쪽, 높이 {settings.handleMinHeight:F1}-{settings.handleMaxHeight:F1} m여야 합니다 (잰 값 {p.Y:F2} m).";
                        return;
                    }
                    edge.Handle = p;
                    edge.DoorOpen = doorOpen;
                    FinishEdge();
                    return;
                }
            }
        }

        void WarnNearAnchors(Vec3 p)
        {
            float d = FloorMapGeometry.DistanceToAnchors(p, draft.Anchors.BaselineM);
            if (d < settings.minAnchorToDoor)
                feedback = $"이 문틀은 A·B에서 {d:F2} m (< {settings.minAnchorToDoor:F1} m): 저장은 되지만 독립 확인용 문으로는 못 씁니다.";
        }

        void FinishEdge()
        {
            // The two zones either side of the doorway, probed across the jamb line.
            var c = edge.Center;
            var along = new Vector2(edge.JambRight.X - edge.JambLeft.X, edge.JambRight.Z - edge.JambLeft.Z).normalized;
            var n = new Vector2(-along.y, along.x) * settings.zoneProbeOffset;
            edge.From = FloorMapGeometry.ZoneAt(draft, c.X + n.x, c.Z + n.y) ?? "";
            edge.To = FloorMapGeometry.ZoneAt(draft, c.X - n.x, c.Z - n.y) ?? "";
            edge.Id = NextId($"e_{Snake(edge.Type)}_", draft.Edges.Select(e => e.Id));
            edge.SideFromHandle = null;
            draft.Edges.Add(edge);
            Changed();
            edgeStep = 4; // review: from/to/handle side buttons
            doorClosed = false;
            feedback = (edge.From == "" || edge.To == "" || edge.From == edge.To
                ? $"{edge.Id} 저장. 양쪽 구역을 찾지 못했습니다. '앞 구역'·'뒤 구역' 버튼으로 고르세요."
                : $"{edge.Id}: {edge.From} ↔ {edge.To}.") + $" {DoorSize(edge)}.";
        }

        /// <summary>Registered width (jamb to jamb on the floor) and height (floor to lintel) for a tape check.</summary>
        static string DoorSize(FloorEdge e) =>
            e.TopY == null ? $"폭 {e.Width:F2} m"
                           : $"폭 {e.Width:F2} m × 높이 {e.TopY.Value - Math.Max(e.JambLeft.Y, e.JambRight.Y):F2} m";

        void CycleEdgeZone(bool from)
        {
            if (draft.Zones.Count == 0) return;
            var ids = draft.Zones.Select(z => z.Id).ToList();
            string cur = from ? edge.From : edge.To;
            string next = ids[(ids.IndexOf(cur) + 1) % ids.Count];
            if (from) edge.From = next; else edge.To = next;
            sideFromHandle = 0;
            edge.SideFromHandle = null;
            Changed();
        }

        void CycleHandleSide()
        {
            sideFromHandle = (sideFromHandle + 1) % 3;
            edge.SideFromHandle = sideFromHandle == 0 ? null : sideFromHandle == 1 ? edge.From : edge.To;
            Changed();
        }

        void CaptureObject(Vec3 p)
        {
            if (objectStep == 0)
            {
                if (FloorMapGeometry.ZoneAt(draft, p.X, p.Z) == null) { feedback = "그 바닥 점은 어느 구역에도 없습니다. 구역부터 등록하세요."; return; }
                objectFloor = new Vec3(p.X, 0, p.Z);
                objectStep = 1;
                return;
            }
            AddObject(new Vec3(objectFloor.X, Mathf.Max(0, p.Y), objectFloor.Z));
        }

        void AddObject(Vec3 pos)
        {
            var k = Kinds[kind];
            string id = NextId($"o_{Snake(k)}_", draft.Objects.Select(o => o.Id));
            draft.Objects.Add(new FloorObject { Id = id, Kind = k, Pos = pos, Movable = movable, Zone = FloorMapGeometry.ZoneAt(draft, pos.X, pos.Z) });
            objectStep = 0;
            Changed();
            feedback = $"{id} 저장: {draft.Objects[draft.Objects.Count - 1].Zone}, 높이 {pos.Y:F2} m.";
        }

        IReadOnlyList<string> NpcIds => scenario?.Npcs?.Select(n => n.Id).ToList() ?? (IReadOnlyList<string>)npcIdHints ?? Array.Empty<string>();

        string NextNpcId => NpcIds.Count > 0 ? NpcIds[npcIndex % NpcIds.Count] : NextId("npc_", draft.Npcs.Select(n => n.Id));

        void CaptureNpc(Vec3 p)
        {
            string zone = FloorMapGeometry.ZoneAt(draft, p.X, p.Z);
            if (zone == null) { feedback = "그 점은 어느 구역에도 없습니다."; return; }
            string id = NextNpcId;
            draft.Npcs.RemoveAll(n => n.Id == id);
            draft.Npcs.Add(new FloorNpc { Id = id, Zone = zone, Pos = new Vec3(p.X, 0, p.Z) });
            Changed();
            feedback = $"{id} 시작 위치: {zone}.";
        }

        void CaptureFire(Vec3 p)
        {
            string zone = FloorMapGeometry.ZoneAt(draft, p.X, p.Z);
            if (zone == null) { feedback = "그 점은 어느 구역에도 없습니다."; return; }
            draft.Fire = new FloorFire { OriginZone = zone, Pos = new Vec3(p.X, 0, p.Z) };
            Changed();
            feedback = $"불이 시작되는 곳: {zone}.";
        }

        /// <summary>Where the trainee starts: the spawn of the zone that contains it, the only spawn in the map.</summary>
        void CaptureStart(Vec3 p)
        {
            string zone = FloorMapGeometry.ZoneAt(draft, p.X, p.Z);
            if (zone == null) { feedback = "그 점은 어느 구역에도 없습니다."; return; }
            foreach (var z in draft.Zones) z.Spawn = z.Id == zone ? new Vec3(p.X, 0, p.Z) : (Vec3?)null;
            Changed();
            feedback = $"훈련생 출발 위치: {zone}.";
        }

        FloorZone StartZone => draft.Zones.FirstOrDefault(z => z.Spawn != null);

        /// <summary>What training from this map will still need (SPEC_MOBILE 3 ③); shown, not enforced by Save.</summary>
        string MissingForTraining()
        {
            var missing = new List<string>();
            if (!draft.Zones.Any(z => z.Type == ZoneType.Exit)) missing.Add("출구 구역");
            if (string.IsNullOrEmpty(draft.Fire.OriginZone)) missing.Add("불 나는 곳");
            if (StartZone == null) missing.Add("출발점");
            if (!draft.Objects.Any(o => o.Kind == ObjectKind.Document)) missing.Add("심부름 서류");
            if (elevatorNpcHints.Length > 0 && !draft.Objects.Any(o => o.Kind == ObjectKind.ElevatorButton))
                missing.Add($"엘리베이터 버튼 ({string.Join(", ", elevatorNpcHints)}이 그리로 감)");
            foreach (var id in NpcIds)
                if (draft.Npcs.All(n => n.Id != id)) missing.Add(id);
            if (!draft.Edges.Any(e => e.Type == EdgeType.Door)) missing.Add("문 1개 이상");
            return missing.Count == 0 ? "훈련 준비 완료" : "아직 필요: " + string.Join(", ", missing);
        }

        // Registration check (SPEC_MOBILE 3 ②, 4.6): after the app was closed and realigned, tap where each
        // saved point really is. Jamb feet resolve on the floor, the rest on the saved doorway plane.
        List<FloorEdge> Doors => draft.Edges.Where(e => e.Type == EdgeType.Door).ToList();
        FloorEdge CheckTarget => checkEdge >= 0 && checkEdge < Doors.Count ? Doors[checkEdge] : null;

        static Vec3 SavedPoint(FloorEdge e, FloorCheckPoint p) => p switch
        {
            FloorCheckPoint.JambLeft => e.JambLeft,
            FloorCheckPoint.JambRight => e.JambRight,
            FloorCheckPoint.TopLeft => new Vec3(e.JambLeft.X, e.TopY ?? 0, e.JambLeft.Z),
            FloorCheckPoint.TopRight => new Vec3(e.JambRight.X, e.TopY ?? 0, e.JambRight.Z),
            _ => e.Handle ?? e.JambLeft,
        };

        void CaptureCheck(Vec3 p)
        {
            var e = CheckTarget;
            var point = CheckPoints[checkStep];
            float error = Vec3.Distance(p, SavedPoint(e, point));
            checkErrors.Add(error);
            draft.Checks.Add(new FloorCheck { Target = e.Id, Point = point, MeasuredAt = DateTime.Now.ToString("o"), ErrorCm = Mathf.Round(error * 1000) / 10, Method = "screen_tap" });
            Changed();
            checkStep++;
            int count = e.Handle == null ? CheckPoints.Length - 1 : CheckPoints.Length;
            if (checkStep >= count)
            {
                feedback = $"{e.Id} 평균 {checkErrors.Average() * 100:F1} cm ({string.Join(", ", checkErrors.Select(x => (x * 100).ToString("F1")))}). 검사 기록에 넣었습니다. 남기려면 '저장'.";
                checkStep = 0;
                checkErrors.Clear();
            }
        }

        void Undo()
        {
            switch (tool)
            {
                case Tool.Zone when zonePoints.Count > 0: zonePoints.RemoveAt(zonePoints.Count - 1); return;
                case Tool.Zone when draft.Zones.Count > 0: draft.Zones.RemoveAt(draft.Zones.Count - 1); break;
                // One registration step back: waiting for the top → retake the second jamb, waiting for the handle → retake the top.
                case Tool.Edge when edgeStep == 1: edgeStep = 0; edge = null; return;
                case Tool.Edge when edgeStep is 2 or 3: edgeStep--; if (edgeStep == 2) edge.TopY = null; doorClosed = false; feedback = "한 단계 되돌렸습니다."; return;
                case Tool.Start when StartZone != null: StartZone.Spawn = null; break;
                case Tool.Edge when draft.Edges.Count > 0: draft.Edges.RemoveAt(draft.Edges.Count - 1); edge = null; edgeStep = 0; break;
                case Tool.Object when objectStep == 1: objectStep = 0; return;
                case Tool.Object when draft.Objects.Count > 0: draft.Objects.RemoveAt(draft.Objects.Count - 1); break;
                case Tool.Npc when draft.Npcs.Count > 0: draft.Npcs.RemoveAt(draft.Npcs.Count - 1); break;
                case Tool.Check when draft.Checks.Count > 0: draft.Checks.RemoveAt(draft.Checks.Count - 1); break;
                default: return;
            }
            Changed();
            feedback = "마지막 것을 지웠습니다.";
        }

        void Save()
        {
            if (store.Commit(draft, scenario, settings.minAnchorToDoor, SystemInfo.deviceModel, out var saved, out var issues))
            {
                current = saved;
                draft = saved.Clone();
                newMap = false;
                feedback = $"버전 {saved.Version} 저장 완료 (구역 그래프도 저장). 확인하려면: 메뉴 → 앱 종료 → 층 등록 → 저장본 고치기 → 문 위치 검사.";
            }
            else feedback = "저장하지 않았습니다 (이전 지도는 그대로). 고칠 것:\n" + FloorMapStore.IssueSummary(issues, 4);
        }

        /// <summary>Back to the app menu. Unsaved edits stay in the draft (Continue draft); the saved map is untouched.</summary>
        void ToMenu()
        {
            if (draft != null && draft.Anchors.BaselineM > 0) store.SaveDraft(draft);
            onMenu?.Invoke();
        }

        void Ask(string title, string text, Action<string> done)
        {
            if (!TouchScreenKeyboard.isSupported) { feedback = "화면 키보드를 쓸 수 없습니다."; return; }
            keyboard = TouchScreenKeyboard.Open(text ?? "", TouchScreenKeyboardType.Default, false, false, false, false, title);
            keyboardDone = done;
        }

        void RenameZone()
        {
            if (draft.Zones.Count == 0) return;
            var z = draft.Zones[draft.Zones.Count - 1];
            Ask($"{z.Id} 이름", z.Name, t => { if (!string.IsNullOrWhiteSpace(t)) { z.Name = t.Trim(); Changed(); } });
        }

        void RenameBuilding()
        {
            Ask("건물 id (영문 소문자 a-z, 숫자, _)", draft.BuildingId, t =>
            {
                t = (t ?? "").Trim().ToLowerInvariant();
                if (!System.Text.RegularExpressions.Regex.IsMatch(t, "^[a-z0-9_]+$")) { feedback = "영문 소문자 a-z, 숫자 0-9, _ 만 쓸 수 있습니다."; return; }
                draft.BuildingId = t;
                draft.FloorMapId = "fm_" + t;
                Changed();
            });
        }

        void NoteAnchor(bool a)
        {
            var anchor = a ? draft.Anchors.A : draft.Anchors.B;
            Ask($"{(a ? "A" : "B")}는 어디인가요? (한 줄)", anchor.Note, t => { anchor.Note = (t ?? "").Trim(); Changed(); });
        }

        IEnumerator Photo(bool a)
        {
            hideGui = true;
            yield return null;
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            hideGui = false;
            string file = $"{draft.FloorMapId}_{(a ? "A" : "B")}.jpg";
            try
            {
                File.WriteAllBytes(Path.Combine(store.PhotoDir, file), shot.EncodeToJPG(85));
                (a ? draft.Anchors.A : draft.Anchors.B).Photo = file;
                Changed();
                feedback = $"사진 저장: {file}";
            }
            catch (Exception e) { feedback = "사진 저장 실패: " + e.Message; }
            finally { Destroy(shot); }
        }

        // ── readouts ───────────────────────────────────────────────────────────

        float LowestUpPlaneY(out int count)
        {
            float y = float.NaN;
            count = 0;
            if (planes == null) return y;
            foreach (var p in planes.trackables)
            {
                if (p.alignment != PlaneAlignment.HorizontalUp || p.trackingState != TrackingState.Tracking || p.subsumedBy != null) continue;
                count++;
                if (!(p.center.y >= y)) y = p.center.y;
            }
            return y;
        }

        float AimedPlaneY()
        {
            if (rays.Raycast(new Vector2(Screen.width, Screen.height) / 2, hits, TrackableType.PlaneWithinPolygon))
                foreach (var h in hits)
                    if (h.trackable is ARPlane p && p.alignment == PlaneAlignment.HorizontalUp) return h.pose.position.y;
            return float.NaN;
        }

        string HeightReadout()
        {
            string F(float v) => float.IsNaN(v) ? "-" : v.ToString("F2");
            float cam = view.transform.position.y;
            float lowest = LowestUpPlaneY(out int count);
            string reference = stage == Stage.AnchorA
                ? $"카메라 높이: 겨눈 면에서 {F(cam - AimedPlaneY())} m"
                : $"카메라 높이: A 바닥에서 {F(cam - worldA.y)} m";
            return $"{reference} | 가장 낮은 면에서 {F(cam - lowest)} m | 바닥면 {count}개";
        }

        /// <summary>Live height of the crosshair point for upper points, before it is captured.</summary>
        string LiveHeight()
        {
            var s = CurrentSurface;
            if (!aligned || (s != Surface.DoorPlane && s != Surface.UprightPlane)) return null;
            if (!Resolve(Crosshair, out var world, out _)) return "높이: 면 안쪽을 겨누세요";
            float y = ToBuilding(world).Y;
            if (tool == Tool.Edge && edgeStep == 2 && edge != null)
                return $"십자선: A 바닥에서 {y:F2} m = 문 높이 {y - Math.Max(edge.JambLeft.Y, edge.JambRight.Y):F2} m";
            return $"십자선: A 바닥에서 {y:F2} m";
        }

        string Prompt()
        {
            switch (stage)
            {
                case Stage.Start: return "층 등록";
                case Stage.AnchorA: return newMap ? "A: 고정된 바닥 모서리(가구 말고 건물 구조)에 + 를 맞추고 누르기" : "A: 등록한 A 모서리에 + 를 맞추고 누르기";
                case Stage.AnchorB: return newMap ? $"B: 다른 고정 바닥 모서리에 + (A에서 {settings.minBaseline:F0} m 이상, 3 m 권장, 문에서 떨어진 곳)" : "B: 등록한 B 모서리에 + 를 맞추고 누르기";
            }
            // Every capture is at the + (crosshair); a tap anywhere outside the buttons takes it.
            switch (tool)
            {
                case Tool.Zone: return $"구역 ({FloorMapLabels.Of(ZoneTypes[zoneType])}): 바닥 모서리마다 차례로 + 맞추고 누르기 · 지금 {zonePoints.Count}개 · 다 찍으면 '구역 완성'";
                case Tool.Edge:
                    return edgeStep switch
                    {
                        0 => $"출입구 ({FloorMapLabels.Of(EdgeTypes[edgeType])}): 한쪽 문틀 바닥에 + 맞추고 누르기",
                        1 => "다른 쪽 문틀 바닥에 + 맞추고 누르기",
                        2 => "문틀 윗부분에 + 맞추고 누르기 (아래 문 높이를 보세요)",
                        3 => doorClosed ? "손잡이 가운데에 + 맞추고 누르기 (문 닫은 채)" : "문을 닫으세요. 닫은 뒤 '문 닫았음'을 누르기",
                        _ => $"{edge.Id}: 앞·뒤 구역을 확인하거나, 다음 출입구의 첫 문틀을 누르기",
                    };
                case Tool.Object: return objectStep == 0 ? $"물건 ({FloorMapLabels.Of(Kinds[kind])}): 물건 바로 아래 바닥에 + 맞추고 누르기" : "물건 자체에 + 맞추고 누르기 (높이 표시됨), 또는 '바닥 높이로'";
                case Tool.Npc: return $"NPC {NextNpcId}: 처음 서 있을 바닥에 + 맞추고 누르기";
                case Tool.Fire: return $"불: 불이 시작될 바닥에 + 맞추고 누르기 (지금 {(string.IsNullOrEmpty(draft.Fire.OriginZone) ? "없음" : draft.Fire.OriginZone)})";
                case Tool.Start: return $"출발점: 훈련생이 출발할 바닥에 + 맞추고 누르기 (지금 {StartZone?.Id ?? "없음"})";
                case Tool.Check:
                    return CheckTarget == null ? "문 위치 검사: 정렬에 쓰지 않은 문을 고르세요"
                        : $"검사 {CheckTarget.Id}: 실제 {FloorMapLabels.Of(CheckPoints[checkStep])}에 + 맞추고 누르기";
                default: return $"지도 {draft.FloorMapId}: 구역 {draft.Zones.Count}개, 출입구 {draft.Edges.Count}개, 물건 {draft.Objects.Count}개, NPC {draft.Npcs.Count}명 · {MissingForTraining()}";
            }
        }

        // ── drawing ────────────────────────────────────────────────────────────

        void Button(Rect rect, string label, Action action)
        {
            GUI.Box(rect, label);
            if (Event.current.type == EventType.Repaint) buttons.Add((rect, action));
        }

        void OnGUI()
        {
            if (hideGui) return;
            float scale = UiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float w = Screen.width / scale, h = Screen.height / scale;
            if (Event.current.type == EventType.Repaint) buttons.Clear();
            GUI.skin.box.wordWrap = true;

            if (Tracking && aligned) DrawMap(scale);
            if (Tracking && stage == Stage.AnchorB) ScreenDraw.Label(view, worldA, "A", scale);

            // The header grows with multi-line feedback (Save issues) but stops left of the button column; multi-line
            // feedback replaces the prompt so the issues to fix stay visible.
            bool longFeedback = feedback.Contains("\n");
            var header = longFeedback ? $"{SessionLabel}\n{feedback}" : $"{SessionLabel} | {Prompt()}\n{feedback}";
            float headerH = Mathf.Clamp(GUI.skin.box.CalcHeight(new GUIContent(header), w - 178), 58, 144);
            GUI.Box(new Rect(0, 0, w - 178, headerH), header);
            float y = headerH + 2;
            if (!string.IsNullOrEmpty(startError)) { GUI.Label(new Rect(8, y, w - 200, 40), startError); y += 40; }
            if (Tracking && stage != Stage.Start) { GUI.Label(new Rect(140, y, w - 320, 22), HeightReadout()); y += 22; }
            var live = LiveHeight();
            if (live != null) { GUI.Label(new Rect(140, y, w - 320, 22), live); y += 22; }
            if (Tracking && CaptureAllowed) DrawCrosshair(w, h);

            // Buttons sit in two narrow side columns; the crosshair and the bottom of the view stay clear.
            var right = new Column(w - 172, 64, 166, 38); // up to 8 buttons (Edit menu) within 400 GUI units
            var left = new Column(4, Mathf.Max(150, headerH + 4), 130, 34);
            switch (stage)
            {
                case Stage.Start:
                    Button(right.Next(), "새 지도", BeginNew);
                    if (current != null) Button(right.Next(), $"저장본 v{current.Version} 고치기", () => BeginEdit(current, $"저장본 v{current.Version}"));
                    if (savedDraft != null) Button(right.Next(), "임시 저장 이어 하기", () => BeginEdit(savedDraft, "임시 저장본"));
                    if (onMenu != null) Button(right.Next(), "메뉴", onMenu);
                    break;
                case Stage.AnchorA:
                case Stage.AnchorB:
                    if (Tracking) Button(right.Next(), "십자선 위치 찍기", () => Capture(new Vector2(Screen.width, Screen.height) / 2));
                    Button(right.Next(), "A부터 다시", () => { stage = Stage.AnchorA; feedback = ""; });
                    if (!newMap) ShowAnchorNotes(left);
                    Button(right.Next(), "처음 화면으로", () =>
                    {
                        stage = Stage.Start;
                        draft = null;
                        aligned = false;
                        savedDraft = store.LoadDraft(out _);
                        feedback = "";
                    });
                    break;
                case Stage.Edit:
                    EditButtons(right, left);
                    break;
            }
            drawnButtons.Clear();
            drawnButtons.AddRange(buttons);
        }

        void ShowAnchorNotes(Column left)
        {
            GUI.Label(new Rect(4, 150, 300, 60), $"A: {draft.Anchors.A.Note}\nB: {draft.Anchors.B.Note}\n사진: {store.PhotoDir}");
        }

        void EditButtons(Column right, Column left)
        {
            if (tool == Tool.None)
            {
                Button(right.Next(), "구역", () => SetTool(Tool.Zone));
                Button(right.Next(), "출입구", () => SetTool(Tool.Edge));
                Button(right.Next(), "물건", () => SetTool(Tool.Object));
                Button(right.Next(), "NPC 위치", () => SetTool(Tool.Npc));
                Button(right.Next(), "불 나는 곳", () => SetTool(Tool.Fire));
                Button(right.Next(), "출발점", () => SetTool(Tool.Start));
                Button(right.Next(), "저장 (검사 후 교체)", Save);
                Button(left.Next(), "문 위치 검사", () => SetTool(Tool.Check));
                Button(left.Next(), "A 사진", () => StartCoroutine(Photo(true)));
                Button(left.Next(), "B 사진", () => StartCoroutine(Photo(false)));
                Button(left.Next(), "A 메모", () => NoteAnchor(true));
                Button(left.Next(), "B 메모", () => NoteAnchor(false));
                Button(left.Next(), $"건물 id {draft.BuildingId}", RenameBuilding);
                if (onMenu != null) Button(right.Next(), "메뉴 (임시 저장 유지)", ToMenu);
                return;
            }
            Button(right.Next(), "십자선 위치 찍기", () => Capture(new Vector2(Screen.width, Screen.height) / 2));
            switch (tool)
            {
                case Tool.Zone:
                    Button(right.Next(), "구역 완성", FinishZone);
                    Button(left.Next(), $"종류: {FloorMapLabels.Of(ZoneTypes[zoneType])}", () => zoneType = (zoneType + 1) % ZoneTypes.Length);
                    Button(left.Next(), $"천장 + ({ceiling:F2} m)", () => ceiling += settings.ceilingStep);
                    Button(left.Next(), "천장 −", () => ceiling = Mathf.Max(settings.ceilingStep, ceiling - settings.ceilingStep));
                    Button(left.Next(), "마지막 이름 바꾸기", RenameZone);
                    break;
                case Tool.Edge:
                    if (edgeStep == 0 || edgeStep == 4) Button(left.Next(), $"종류: {FloorMapLabels.Of(EdgeTypes[edgeType])}", () => edgeType = (edgeType + 1) % EdgeTypes.Length);
                    if (edgeStep == 0 || edgeStep == 4) Button(left.Next(), doorOpen ? "처음에 열림" : "처음에 닫힘", () => doorOpen = !doorOpen);
                    if (edgeStep == 3)
                        Button(right.Next(), doorClosed ? "문 닫았음: 확인됨" : "문 닫았음", () =>
                        {
                            doorClosed = true;
                            feedback = "";
                        });
                    if (edgeStep == 4)
                    {
                        Button(right.Next(), $"앞 구역: {(edge.From == "" ? "?" : edge.From)}", () => CycleEdgeZone(true));
                        Button(right.Next(), $"뒤 구역: {(edge.To == "" ? "?" : edge.To)}", () => CycleEdgeZone(false));
                        if (edge.Type == EdgeType.Door)
                            Button(right.Next(), $"손잡이 쪽: {edge.SideFromHandle ?? "양쪽"}", CycleHandleSide);
                        Button(left.Next(), "다음 출입구", () => { edge = null; edgeStep = 0; feedback = ""; });
                    }
                    break;
                case Tool.Object:
                    Button(left.Next(), $"종류: {FloorMapLabels.Of(Kinds[kind])}", () => kind = (kind + 1) % Kinds.Length);
                    Button(left.Next(), movable ? "옮길 수 있음" : "고정", () => movable = !movable);
                    if (objectStep == 1) Button(right.Next(), "바닥 높이로", () => AddObject(objectFloor));
                    break;
                case Tool.Npc:
                    if (NpcIds.Count > 1) Button(left.Next(), "다음 NPC", () => npcIndex++);
                    break;
                case Tool.Check:
                    var doors = Doors;
                    if (doors.Count > 0)
                        Button(left.Next(), CheckTarget == null ? "문 고르기" : $"문 {CheckTarget.Id}", () =>
                        {
                            checkEdge = (checkEdge + 1) % doors.Count;
                            checkStep = 0;
                            checkErrors.Clear();
                            float d = Mathf.Min(FloorMapGeometry.DistanceToAnchors(doors[checkEdge].JambLeft, draft.Anchors.BaselineM),
                                                FloorMapGeometry.DistanceToAnchors(doors[checkEdge].JambRight, draft.Anchors.BaselineM));
                            feedback = d < settings.minAnchorToDoor ? $"{doors[checkEdge].Id}는 A·B에서 {d:F2} m: 독립 확인이 되지 않습니다." : "";
                        });
                    break;
            }
            Button(right.Next(), "마지막 취소", Undo);
            Button(right.Next(), "완료", () => SetTool(Tool.None));
        }

        void DrawMap(float scale)
        {
            ScreenDraw.Label(view, ToWorld(new Vec3(0, 0, 0)), "A", scale);
            ScreenDraw.Label(view, ToWorld(new Vec3(0, 0, draft.Anchors.BaselineM)), "B", scale);
            foreach (var z in draft.Zones)
                for (int i = 0; i < z.Polygon.Count; i++)
                {
                    var a = z.Polygon[i];
                    var b = z.Polygon[(i + 1) % z.Polygon.Count];
                    ScreenDraw.Line(view, ToWorld(new Vec3(a.X, 0, a.Z)), ToWorld(new Vec3(b.X, 0, b.Z)), Color.cyan, scale);
                }
            for (int i = 0; i < zonePoints.Count; i++)
            {
                var p = ToWorld(new Vec3(zonePoints[i].X, 0, zonePoints[i].Z));
                ScreenDraw.Label(view, p, (i + 1).ToString(), scale);
                if (i > 0) ScreenDraw.Line(view, ToWorld(new Vec3(zonePoints[i - 1].X, 0, zonePoints[i - 1].Z)), p, Color.yellow, scale);
            }
            foreach (var e in draft.Edges.Concat(edge != null && !draft.Edges.Contains(edge) ? new[] { edge } : Array.Empty<FloorEdge>()))
            {
                var color = e == CheckTarget ? Color.magenta : Color.green;
                var l = ToWorld(e.JambLeft);
                ScreenDraw.Label(view, l, "L", scale);
                if (e == edge && edgeStep == 1) continue;
                var r = ToWorld(e.JambRight);
                ScreenDraw.Line(view, l, r, color, scale);
                if (e.TopY != null)
                {
                    var up = Vector3.up * (e.TopY.Value - e.JambLeft.Y);
                    ScreenDraw.Line(view, l, l + up, color, scale);
                    ScreenDraw.Line(view, r, r + up, color, scale);
                    ScreenDraw.Line(view, l + up, r + up, color, scale);
                }
                if (e.Handle != null) ScreenDraw.Label(view, ToWorld(e.Handle.Value), "H", scale);
            }
            foreach (var o in draft.Objects) ScreenDraw.Label(view, ToWorld(o.Pos), o.Movable ? "o" : "O", scale);
            foreach (var n in draft.Npcs) ScreenDraw.Label(view, ToWorld(n.Pos), "N", scale);
            if (StartZone != null) ScreenDraw.Label(view, ToWorld(StartZone.Spawn.Value), "S", scale);
            if (draft.Fire.Pos != null) ScreenDraw.Label(view, ToWorld(draft.Fire.Pos.Value), "F", scale);
            if (tool == Tool.Object && objectStep == 1) ScreenDraw.Label(view, ToWorld(objectFloor), "v", scale);
            if (tool == Tool.Check && CheckTarget != null) ScreenDraw.Label(view, ToWorld(SavedPoint(CheckTarget, CheckPoints[checkStep])), "?", scale);
        }

        /// <summary>Yellow cross at the screen centre (GUI units): every capture is taken here.</summary>
        static void DrawCrosshair(float w, float h)
        {
            const float arm = 18f, thick = 2f;
            var old = GUI.color;
            GUI.color = Color.black;
            GUI.DrawTexture(new Rect(w / 2 - arm - 1, h / 2 - thick / 2 - 1, arm * 2 + 2, thick + 2), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(w / 2 - thick / 2 - 1, h / 2 - arm - 1, thick + 2, arm * 2 + 2), Texture2D.whiteTexture);
            GUI.color = Color.yellow;
            GUI.DrawTexture(new Rect(w / 2 - arm, h / 2 - thick / 2, arm * 2, thick), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(w / 2 - thick / 2, h / 2 - arm, thick, arm * 2), Texture2D.whiteTexture);
            GUI.color = old;
        }

        struct Column
        {
            readonly float x, width, height;
            float y;
            public Column(float x, float y, float width, float height) { this.x = x; this.y = y; this.width = width; this.height = height; }
            public Rect Next() { var r = new Rect(x, y, width, height); y += height + 3; return r; }
        }
    }
}
