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
            if (paused) LoseAlignment("App paused.");
        }

        void LoseAlignment(string why)
        {
            if (!aligned && stage != Stage.AnchorB) return;
            aligned = false;
            if (draft != null)
            {
                store.SaveDraft(draft);
                stage = Stage.AnchorA;
                feedback = why + " Draft kept. Tap A and B again to continue.";
            }
        }

        void Update()
        {
            if (keyboard != null && keyboard.status != TouchScreenKeyboard.Status.Visible)
            {
                if (keyboard.status == TouchScreenKeyboard.Status.Done) keyboardDone?.Invoke(keyboard.text);
                keyboard = null;
            }
            if (!Tracking && (aligned || stage == Stage.AnchorB)) LoseAlignment("Tracking lost.");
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
            feedback = "New map. The saved map stays until Save passes all checks.";
        }

        void BeginEdit(FloorMap from, string what)
        {
            draft = from.Clone();
            newMap = false;
            stage = Stage.AnchorA;
            feedback = $"{what}: tap the same A and B as registered (see notes and photos).";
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
                    why = "No tracked floor there. Pan slowly and try again.";
                    return false;
                case Surface.Floor:
                    return Intersect(new Plane(Vector3.up, worldA), sight, out world, out why, "Tap a visible point on the floor.");
                case Surface.DoorPlane:
                {
                    var e = PlaneEdge;
                    var l = ToWorld(e.JambLeft);
                    var r = ToWorld(e.JambRight);
                    return Intersect(new Plane(Vector3.Cross(r - l, Vector3.up).normalized, l), sight, out world, out why, "Face the doorway and aim inside its frame.");
                }
                default:
                {
                    var foot = ToWorld(objectFloor);
                    var normal = Vector3.ProjectOnPlane(view.transform.position - foot, Vector3.up);
                    if (normal.sqrMagnitude < 1e-4f) { why = "Step back from the object."; return false; }
                    return Intersect(new Plane(normal.normalized, foot), sight, out world, out why, "Aim at the object above its floor point.");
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
                feedback = $"Camera is {above:F2} m above that plane; hand height is {settings.handHeightMin:F1}-{settings.handHeightMax:F1} m. " +
                           "It is probably not the floor. Hold the phone normally and tap A again.";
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
                case AlignmentStatus.BaselineTooShort: feedback = $"A-B is {r.BaselineM:F2} m; needs {settings.minBaseline:F1} m or more (3 m recommended)."; return;
                case AlignmentStatus.HeightMismatch: feedback = $"B is {r.HeightDiffM:F2} m off the A floor height. Tap a floor corner."; return;
                case AlignmentStatus.BaselineMismatch:
                    feedback = $"A-B is {r.BaselineM:F2} m, registered {saved:F2} m. Check A/B points and order, then tap A again.";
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
                feedback = $"Baseline {draft.Anchors.BaselineM:F2} m. Take guide photos of A and B, then register zones.";
            }
            else feedback = $"Aligned: A-B {r.BaselineM:F2} m (registered {saved:F2}, diff {r.BaselineErrorM * 100:F1} cm). " +
                            "A/B order is not proven until a door outline matches.";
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
            if (zonePoints.Count < 3) { feedback = "A zone needs at least 3 corners."; return; }
            var poly = new List<Vec2>(zonePoints);
            if (FloorMapGeometry.SignedArea(poly) < 0) poly.Reverse(); // store counter-clockwise whatever the tap order
            if (FloorMapGeometry.SignedArea(poly) <= 0) { feedback = "Corners are in a line. Tap the corners around the zone."; return; }
            var type = ZoneTypes[zoneType];
            string id = NextId($"z_{Snake(type)}_", draft.Zones.Select(z => z.Id));
            draft.Zones.Add(new FloorZone { Id = id, Type = type, Name = $"{type} {id.Substring(id.LastIndexOf('_') + 1)}", Polygon = poly, CeilingH = ceiling });
            zonePoints.Clear();
            Changed();
            feedback = $"Saved {id} ({FloorMapGeometry.SignedArea(poly):F1} m2). Rename it or tap the next zone.";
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
                    if (Vec2.Distance(p.Xz, edge.JambLeft.Xz) < settings.distanceTolerance) { feedback = "Second jamb is too close to the first."; return; }
                    edge.JambRight = p;
                    WarnNearAnchors(p);
                    if (type == EdgeType.Door) { edgeStep = 2; return; }
                    FinishEdge();
                    return;
                case 2:
                {
                    float h = p.Y - Math.Max(edge.JambLeft.Y, edge.JambRight.Y);
                    if (h < settings.minimumDoorHeight) { feedback = $"Top is only {h:F2} m above the floor. Aim at the lintel."; return; }
                    edge.TopY = p.Y;
                    edgeStep = 3;
                    feedback = $"Doorway {DoorSize(edge)}. Compare with a tape; Undo last if it is off.";
                    return;
                }
                case 3:
                {
                    if (!doorClosed) { feedback = "Close the door first, then press \"Door is closed\"."; return; }
                    var dir = new Vector2(edge.JambRight.X - edge.JambLeft.X, edge.JambRight.Z - edge.JambLeft.Z);
                    float along = Vector2.Dot(new Vector2(p.X - edge.JambLeft.X, p.Z - edge.JambLeft.Z), dir.normalized);
                    if (p.Y < settings.handleMinHeight || p.Y > settings.handleMaxHeight ||
                        along < -settings.distanceTolerance || along > dir.magnitude + settings.distanceTolerance)
                    {
                        feedback = $"Handle must be {settings.handleMinHeight:F1}-{settings.handleMaxHeight:F1} m high, inside this doorway (got {p.Y:F2} m).";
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
                feedback = $"This jamb is {d:F2} m from A/B (< {settings.minAnchorToDoor:F1} m): saved, but this doorway cannot be the independent check.";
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
                ? $"{edge.Id} saved, but the zones either side were not found. Pick them with the From/To buttons."
                : $"{edge.Id}: {edge.From} <-> {edge.To}.") + $" {DoorSize(edge)}.";
        }

        /// <summary>Registered width (jamb to jamb on the floor) and height (floor to lintel) for a tape check.</summary>
        static string DoorSize(FloorEdge e) =>
            e.TopY == null ? $"{e.Width:F2} m wide"
                           : $"{e.Width:F2} m wide x {e.TopY.Value - Math.Max(e.JambLeft.Y, e.JambRight.Y):F2} m high";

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
                if (FloorMapGeometry.ZoneAt(draft, p.X, p.Z) == null) { feedback = "That floor point is outside every zone. Register the zone first."; return; }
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
            feedback = $"Saved {id} at {pos.Y:F2} m in {draft.Objects[draft.Objects.Count - 1].Zone}.";
        }

        IReadOnlyList<string> NpcIds => scenario?.Npcs?.Select(n => n.Id).ToList() ?? (IReadOnlyList<string>)npcIdHints ?? Array.Empty<string>();

        string NextNpcId => NpcIds.Count > 0 ? NpcIds[npcIndex % NpcIds.Count] : NextId("npc_", draft.Npcs.Select(n => n.Id));

        void CaptureNpc(Vec3 p)
        {
            string zone = FloorMapGeometry.ZoneAt(draft, p.X, p.Z);
            if (zone == null) { feedback = "That point is outside every zone."; return; }
            string id = NextNpcId;
            draft.Npcs.RemoveAll(n => n.Id == id);
            draft.Npcs.Add(new FloorNpc { Id = id, Zone = zone, Pos = new Vec3(p.X, 0, p.Z) });
            Changed();
            feedback = $"{id} starts in {zone}.";
        }

        void CaptureFire(Vec3 p)
        {
            string zone = FloorMapGeometry.ZoneAt(draft, p.X, p.Z);
            if (zone == null) { feedback = "That point is outside every zone."; return; }
            draft.Fire = new FloorFire { OriginZone = zone, Pos = new Vec3(p.X, 0, p.Z) };
            Changed();
            feedback = $"Fire starts in {zone}.";
        }

        /// <summary>Where the trainee starts: the spawn of the zone that contains it, the only spawn in the map.</summary>
        void CaptureStart(Vec3 p)
        {
            string zone = FloorMapGeometry.ZoneAt(draft, p.X, p.Z);
            if (zone == null) { feedback = "That point is outside every zone."; return; }
            foreach (var z in draft.Zones) z.Spawn = z.Id == zone ? new Vec3(p.X, 0, p.Z) : (Vec3?)null;
            Changed();
            feedback = $"The trainee starts in {zone}.";
        }

        FloorZone StartZone => draft.Zones.FirstOrDefault(z => z.Spawn != null);

        /// <summary>What training from this map will still need (SPEC_MOBILE 3 ③); shown, not enforced by Save.</summary>
        string MissingForTraining()
        {
            var missing = new List<string>();
            if (!draft.Zones.Any(z => z.Type == ZoneType.Exit)) missing.Add("exit zone");
            if (string.IsNullOrEmpty(draft.Fire.OriginZone)) missing.Add("fire zone");
            if (StartZone == null) missing.Add("start point");
            if (!draft.Objects.Any(o => o.Kind == ObjectKind.Document)) missing.Add("document (errand)");
            foreach (var id in NpcIds)
                if (draft.Npcs.All(n => n.Id != id)) missing.Add(id);
            if (!draft.Edges.Any(e => e.Type == EdgeType.Door)) missing.Add("a door");
            return missing.Count == 0 ? "ready for training" : "still needed: " + string.Join(", ", missing);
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
                feedback = $"{e.Id} mean {checkErrors.Average() * 100:F1} cm ({string.Join(", ", checkErrors.Select(x => (x * 100).ToString("F1")))}). Recorded in checks; Save to keep.";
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
                case Tool.Edge when edgeStep is 2 or 3: edgeStep--; if (edgeStep == 2) edge.TopY = null; doorClosed = false; feedback = "Step undone."; return;
                case Tool.Start when StartZone != null: StartZone.Spawn = null; break;
                case Tool.Edge when draft.Edges.Count > 0: draft.Edges.RemoveAt(draft.Edges.Count - 1); edge = null; edgeStep = 0; break;
                case Tool.Object when objectStep == 1: objectStep = 0; return;
                case Tool.Object when draft.Objects.Count > 0: draft.Objects.RemoveAt(draft.Objects.Count - 1); break;
                case Tool.Npc when draft.Npcs.Count > 0: draft.Npcs.RemoveAt(draft.Npcs.Count - 1); break;
                case Tool.Check when draft.Checks.Count > 0: draft.Checks.RemoveAt(draft.Checks.Count - 1); break;
                default: return;
            }
            Changed();
            feedback = "Removed the last one.";
        }

        void Save()
        {
            if (store.Commit(draft, scenario, settings.minAnchorToDoor, SystemInfo.deviceModel, out var saved, out var issues))
            {
                current = saved;
                draft = saved.Clone();
                newMap = false;
                feedback = $"Saved version {saved.Version}. Zone graph written. To check it: Menu, close the app, then Floor registration > Edit saved > Check doors.";
            }
            else feedback = "Not saved; the previous map is kept. Fix:\n" + FloorMapStore.IssueSummary(issues, 4);
        }

        /// <summary>Back to the app menu. Unsaved edits stay in the draft (Continue draft); the saved map is untouched.</summary>
        void ToMenu()
        {
            if (draft != null && draft.Anchors.BaselineM > 0) store.SaveDraft(draft);
            onMenu?.Invoke();
        }

        void Ask(string title, string text, Action<string> done)
        {
            if (!TouchScreenKeyboard.isSupported) { feedback = "No on-screen keyboard here."; return; }
            keyboard = TouchScreenKeyboard.Open(text ?? "", TouchScreenKeyboardType.Default, false, false, false, false, title);
            keyboardDone = done;
        }

        void RenameZone()
        {
            if (draft.Zones.Count == 0) return;
            var z = draft.Zones[draft.Zones.Count - 1];
            Ask($"Name of {z.Id}", z.Name, t => { if (!string.IsNullOrWhiteSpace(t)) { z.Name = t.Trim(); Changed(); } });
        }

        void RenameBuilding()
        {
            Ask("Building id (a-z, 0-9, _)", draft.BuildingId, t =>
            {
                t = (t ?? "").Trim().ToLowerInvariant();
                if (!System.Text.RegularExpressions.Regex.IsMatch(t, "^[a-z0-9_]+$")) { feedback = "Use a-z, 0-9 and _ only."; return; }
                draft.BuildingId = t;
                draft.FloorMapId = "fm_" + t;
                Changed();
            });
        }

        void NoteAnchor(bool a)
        {
            var anchor = a ? draft.Anchors.A : draft.Anchors.B;
            Ask($"Where is {(a ? "A" : "B")}? (one line)", anchor.Note, t => { anchor.Note = (t ?? "").Trim(); Changed(); });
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
                feedback = $"Photo saved: {file}";
            }
            catch (Exception e) { feedback = "Photo failed: " + e.Message; }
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
                ? $"Camera {F(cam - AimedPlaneY())} m above the aimed plane"
                : $"Camera {F(cam - worldA.y)} m above the A plane";
            return $"{reference} | {F(cam - lowest)} m above the lowest plane | up planes {count}";
        }

        /// <summary>Live height of the crosshair point for upper points, before it is captured.</summary>
        string LiveHeight()
        {
            var s = CurrentSurface;
            if (!aligned || (s != Surface.DoorPlane && s != Surface.UprightPlane)) return null;
            if (!Resolve(Crosshair, out var world, out _)) return "Height: aim inside the plane";
            float y = ToBuilding(world).Y;
            if (tool == Tool.Edge && edgeStep == 2 && edge != null)
                return $"Crosshair {y:F2} m above the A floor = door height {y - Math.Max(edge.JambLeft.Y, edge.JambRight.Y):F2} m";
            return $"Crosshair {y:F2} m above the A floor";
        }

        string Prompt()
        {
            switch (stage)
            {
                case Stage.Start: return "Floor registration";
                case Stage.AnchorA: return newMap ? "A: put + on a fixed floor corner (building structure, never furniture), tap" : "A: put + on the registered A corner, tap";
                case Stage.AnchorB: return newMap ? $"B: + on another fixed floor corner, {settings.minBaseline:F0} m+ away (3 m recommended), away from doors" : "B: put + on the registered B corner, tap";
            }
            // Every capture is at the + (crosshair); a tap anywhere outside the buttons takes it.
            switch (tool)
            {
                case Tool.Zone: return $"Zone ({ZoneTypes[zoneType]}): + on each floor corner in order, tap; {zonePoints.Count} so far, then Finish";
                case Tool.Edge:
                    return edgeStep switch
                    {
                        0 => $"Doorway ({EdgeTypes[edgeType]}): + on the floor at one jamb, tap",
                        1 => "+ on the floor at the other jamb, tap",
                        2 => "+ on the top of the frame (lintel), tap. Watch the door height below",
                        3 => doorClosed ? "+ on the handle centre (door closed), tap" : "CLOSE THE DOOR, then press \"Door is closed\"",
                        _ => $"{edge.Id}: check From/To, or tap the next doorway's first jamb",
                    };
                case Tool.Object: return objectStep == 0 ? $"Object ({Kinds[kind]}): + on the floor right below it, tap" : "+ on the object itself (height shown), tap; or Floor level";
                case Tool.Npc: return $"NPC {NextNpcId}: + on the floor where it starts, tap";
                case Tool.Fire: return $"Fire: + on the floor where it starts, tap (now {(string.IsNullOrEmpty(draft.Fire.OriginZone) ? "none" : draft.Fire.OriginZone)})";
                case Tool.Start: return $"Start: + on the floor where the trainee starts, tap (now {StartZone?.Id ?? "none"})";
                case Tool.Check:
                    return CheckTarget == null ? "Check: pick a door that was not used for alignment"
                        : $"Check {CheckTarget.Id}: + on the REAL {CheckPoints[checkStep]}, tap";
                default: return $"Map {draft.FloorMapId}: {draft.Zones.Count} zones, {draft.Edges.Count} doorways, {draft.Objects.Count} objects, {draft.Npcs.Count} NPCs; {MissingForTraining()}";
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
            var header = longFeedback ? $"{ARSession.state}\n{feedback}" : $"{ARSession.state} | {Prompt()}\n{feedback}";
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
                    Button(right.Next(), "New map", BeginNew);
                    if (current != null) Button(right.Next(), $"Edit saved v{current.Version}", () => BeginEdit(current, $"Saved v{current.Version}"));
                    if (savedDraft != null) Button(right.Next(), "Continue draft", () => BeginEdit(savedDraft, "Draft"));
                    if (onMenu != null) Button(right.Next(), "Menu", onMenu);
                    break;
                case Stage.AnchorA:
                case Stage.AnchorB:
                    if (Tracking) Button(right.Next(), "Capture at crosshair", () => Capture(new Vector2(Screen.width, Screen.height) / 2));
                    Button(right.Next(), "Restart A", () => { stage = Stage.AnchorA; feedback = ""; });
                    if (!newMap) ShowAnchorNotes(left);
                    Button(right.Next(), "Back to start", () =>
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
            GUI.Label(new Rect(4, 150, 300, 60), $"A: {draft.Anchors.A.Note}\nB: {draft.Anchors.B.Note}\nPhotos: {store.PhotoDir}");
        }

        void EditButtons(Column right, Column left)
        {
            if (tool == Tool.None)
            {
                Button(right.Next(), "Zones", () => SetTool(Tool.Zone));
                Button(right.Next(), "Doorways", () => SetTool(Tool.Edge));
                Button(right.Next(), "Objects", () => SetTool(Tool.Object));
                Button(right.Next(), "NPC starts", () => SetTool(Tool.Npc));
                Button(right.Next(), "Fire zone", () => SetTool(Tool.Fire));
                Button(right.Next(), "Start point", () => SetTool(Tool.Start));
                Button(right.Next(), "Save (check + replace)", Save);
                Button(left.Next(), "Check doors", () => SetTool(Tool.Check));
                Button(left.Next(), "Photo A", () => StartCoroutine(Photo(true)));
                Button(left.Next(), "Photo B", () => StartCoroutine(Photo(false)));
                Button(left.Next(), "Note A", () => NoteAnchor(true));
                Button(left.Next(), "Note B", () => NoteAnchor(false));
                Button(left.Next(), $"Id {draft.BuildingId}", RenameBuilding);
                if (onMenu != null) Button(right.Next(), "Menu (draft kept)", ToMenu);
                return;
            }
            Button(right.Next(), "Capture at crosshair", () => Capture(new Vector2(Screen.width, Screen.height) / 2));
            switch (tool)
            {
                case Tool.Zone:
                    Button(right.Next(), "Finish zone", FinishZone);
                    Button(left.Next(), $"Type {ZoneTypes[zoneType]}", () => zoneType = (zoneType + 1) % ZoneTypes.Length);
                    Button(left.Next(), $"Ceiling +  ({ceiling:F2})", () => ceiling += settings.ceilingStep);
                    Button(left.Next(), "Ceiling -", () => ceiling = Mathf.Max(settings.ceilingStep, ceiling - settings.ceilingStep));
                    Button(left.Next(), "Rename last", RenameZone);
                    break;
                case Tool.Edge:
                    if (edgeStep == 0 || edgeStep == 4) Button(left.Next(), $"Type {EdgeTypes[edgeType]}", () => edgeType = (edgeType + 1) % EdgeTypes.Length);
                    if (edgeStep == 0 || edgeStep == 4) Button(left.Next(), doorOpen ? "Starts open" : "Starts closed", () => doorOpen = !doorOpen);
                    if (edgeStep == 3)
                        Button(right.Next(), doorClosed ? "Door is closed: OK" : "Door is closed", () =>
                        {
                            doorClosed = true;
                            feedback = "";
                        });
                    if (edgeStep == 4)
                    {
                        Button(right.Next(), $"From {(edge.From == "" ? "?" : edge.From)}", () => CycleEdgeZone(true));
                        Button(right.Next(), $"To {(edge.To == "" ? "?" : edge.To)}", () => CycleEdgeZone(false));
                        if (edge.Type == EdgeType.Door)
                            Button(right.Next(), $"Handle side {edge.SideFromHandle ?? "both"}", CycleHandleSide);
                        Button(left.Next(), "Next doorway", () => { edge = null; edgeStep = 0; feedback = ""; });
                    }
                    break;
                case Tool.Object:
                    Button(left.Next(), $"Kind {Kinds[kind]}", () => kind = (kind + 1) % Kinds.Length);
                    Button(left.Next(), movable ? "Movable" : "Fixed", () => movable = !movable);
                    if (objectStep == 1) Button(right.Next(), "Floor level", () => AddObject(objectFloor));
                    break;
                case Tool.Npc:
                    if (NpcIds.Count > 1) Button(left.Next(), "Next NPC id", () => npcIndex++);
                    break;
                case Tool.Check:
                    var doors = Doors;
                    if (doors.Count > 0)
                        Button(left.Next(), CheckTarget == null ? "Pick door" : $"Door {CheckTarget.Id}", () =>
                        {
                            checkEdge = (checkEdge + 1) % doors.Count;
                            checkStep = 0;
                            checkErrors.Clear();
                            float d = Mathf.Min(FloorMapGeometry.DistanceToAnchors(doors[checkEdge].JambLeft, draft.Anchors.BaselineM),
                                                FloorMapGeometry.DistanceToAnchors(doors[checkEdge].JambRight, draft.Anchors.BaselineM));
                            feedback = d < settings.minAnchorToDoor ? $"{doors[checkEdge].Id} is {d:F2} m from A/B: not an independent check." : "";
                        });
                    break;
            }
            Button(right.Next(), "Undo last", Undo);
            Button(right.Next(), "Done", () => SetTool(Tool.None));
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
