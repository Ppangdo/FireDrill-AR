using System;
using System.Collections.Generic;
using System.IO;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace FireDrill.Platform.Mobile
{
    // Handheld field check. A and B are real floor corners at the same elevation.
    // Door points are independent observations taken only during registration.
    public sealed class FloorProbe : MonoBehaviour
    {
        [Serializable]
        private sealed class Floor
        {
            public float baseline;
            public Vector3 left, right, top;
            public Vector3 handle;
            public bool hasHandle; // false for maps saved before handle registration existed
        }

        // Diagnostic record, one JSON line per capture or state change. Kept apart from the map and
        // from training logs. NaN marks a value that was not observed.
        [Serializable]
        private sealed class Diag
        {
            public string at, evt, session, hitPlane, result, target;
            public Vector3 saved;
            public float error = float.NaN, errorH = float.NaN, errorV = float.NaN;
            public double t;
            public int step, alignment, upPlanes;
            public bool registering;
            public Vector2 pixel;
            public Vector3 camPos, camEuler, world, local;
            public float hitPlaneY = float.NaN, lowestUpY = float.NaN, aY = float.NaN;
            public float camAboveHit = float.NaN, camAboveA = float.NaN, camAboveLowest = float.NaN;
        }

        public ARRaycastManager rays;
        public ARPlaneManager planes;
        public Camera view;
        public BuildingView building;
        public float minBaseline;
        public float distanceTolerance;
        public float minimumDoorHeight;
        public float minAnchorToDoor;
        public float handleMinHeight;
        public float handleMaxHeight;
        private TrackedBuildingSpace space;
        // Error measurement after alignment: the user taps the real point for each saved target.
        private static readonly string[] Targets = { "BL", "BR", "TL", "TR", "H" };
        private static readonly string[] TargetNames = { "bottom left", "bottom right", "top left", "top right", "handle" };
        private int measure = -1;
        private readonly float[] errors = new float[5];
        private readonly List<ARRaycastHit> hits = new();
        private Floor floor, savedFloor;
        private Vector3 first, second;
        private int step;
        private bool registering;
        private readonly Vector3[] corners = new Vector3[4];
        private string feedback;
        private bool doorVisible;
        private string MapPath => Path.Combine(Application.persistentDataPath, "probe-floor.json");
        private string DiagPath => Path.Combine(Application.persistentDataPath, "probe-diag.jsonl");
        private readonly List<ARRaycastHit> aimHits = new();
        private int alignment;
        private float aimPlaneY = float.NaN;
        private bool Tracking => ARSession.state == ARSessionState.SessionTracking;
        private static readonly string[] Prompts = { "A: floor corner", "B: second floor corner",
            "Door: bottom left", "Door: bottom right", "Door: top left", "Door: handle (center)" };

        private void Start()
        {
            space = new TrackedBuildingSpace(building);
            if (File.Exists(MapPath)) savedFloor = JsonUtility.FromJson<Floor>(File.ReadAllText(MapPath));
            var d = NewDiag("app_start", default);
            d.result = savedFloor == null ? "no map" : JsonUtility.ToJson(savedFloor);
            WriteDiag(d);
            ResetCheck();
        }

        private void ResetCheck()
        {
            floor = savedFloor;
            registering = savedFloor == null;
            step = 0;
            measure = -1;
            feedback = "";

            space.InvalidateAlignment();
            WriteDiag(NewDiag("reset", default));
        }

        private Diag NewDiag(string evt, Vector2 pixel)
        {
            var d = new Diag
            {
                at = DateTime.Now.ToString("o"), evt = evt, session = ARSession.state.ToString(),
                t = Time.realtimeSinceStartupAsDouble, step = step, registering = registering, alignment = alignment,
                pixel = pixel, camPos = view.transform.position, camEuler = view.transform.eulerAngles,
                lowestUpY = LowestUpPlaneY(out int count), upPlanes = count,
            };
            if (step >= 1) { d.aY = first.y; d.camAboveA = d.camPos.y - first.y; }
            d.camAboveLowest = d.camPos.y - d.lowestUpY;
            return d;
        }

        private void WriteDiag(Diag d)
        {
            try { File.AppendAllText(DiagPath, JsonUtility.ToJson(d) + "\n"); }
            catch (Exception e) { Debug.LogWarning("[FloorProbe] diagnostic write failed: " + e.Message); }
        }

        // Lowest tracked upward plane that has not been merged into another one.
        private float LowestUpPlaneY(out int count)
        {
            float y = float.NaN;
            count = 0;
            if (planes == null) return y;
            foreach (var p in planes.trackables)
            {
                if (p.alignment != PlaneAlignment.HorizontalUp || p.trackingState != TrackingState.Tracking ||
                    p.subsumedBy != null) continue;
                count++;
                if (!(p.center.y >= y)) y = p.center.y;
            }
            return y;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused && space != null) ResetAfterLoss();
        }

        private void ResetAfterLoss()
        {

            ResetCheck();
            feedback = "Tracking interrupted. Align A and B again.";
        }

        private void Update()
        {
            if (!Tracking)
            {
                if (space.Tracking) ResetAfterLoss();
                return;
            }
            // This probe samples the display pose. Never use this timestamp for hand scoring.
            space.Observe((long)(Time.realtimeSinceStartupAsDouble * 1e9),
                new Pose(view.transform.position, view.transform.rotation));
            aimPlaneY = float.NaN;
            var center = new Vector2(Screen.width, Screen.height) / 2;
            if (rays.Raycast(center, aimHits, TrackableType.PlaneWithinPolygon))
                foreach (var hit in aimHits)
                    if (hit.trackable is ARPlane plane && plane.alignment == PlaneAlignment.HorizontalUp)
                    {
                        aimPlaneY = hit.pose.position.y;
                        break;
                    }
            HandleTouch();
        }

        private void Capture(Vector2 pixel)
        {
            var d = NewDiag("capture", pixel);
            try { CaptureCore(pixel, d); }
            finally
            {
                d.result = string.IsNullOrEmpty(feedback) ? "ok" : feedback;
                WriteDiag(d);
            }
        }

        private void CaptureCore(Vector2 pixel, Diag d)
        {
            var sight = view.ScreenPointToRay(pixel);
            Vector3 point;
            if (registering && step >= 4)
            {
                // Top corner and handle lie in the vertical plane through both jamb feet.
                if (!RaycastDoorPlane(sight, out point))
                {
                    feedback = step == 4 ? "Face the door and aim at the top left corner." : "Face the door and aim at the handle.";
                    return;
                }
            }
            else if (step > 0)
            {
                // B and both jamb feet lie on the floor established at A.
                var ground = new Plane(Vector3.up, first);
                if (!ground.Raycast(sight, out var range) || range > view.farClipPlane)
                {
                    feedback = "Tap a visible point on the floor.";
                    return;
                }
                point = sight.GetPoint(range);
            }
            else if (rays.Raycast(pixel, hits, TrackableType.PlaneWithinPolygon) &&
                     hits.Exists(hit => hit.trackable is ARPlane plane && plane.alignment == PlaneAlignment.HorizontalUp))
            {
                var hit = hits.Find(h => h.trackable is ARPlane plane && plane.alignment == PlaneAlignment.HorizontalUp);
                point = hit.pose.position;
                d.hitPlane = hit.trackableId.ToString();
                d.hitPlaneY = point.y;
                d.camAboveHit = d.camPos.y - point.y;
            }
            else
            {
                feedback = "No tracked surface. Pan slowly and try again.";
                return;
            }
            d.world = point;
            if (step == 0) first = point;
            if (step == 1)
            {
                Vector3 axis = Vector3.ProjectOnPlane(point - first, Vector3.up);
                if (axis.magnitude < minBaseline || Mathf.Abs(point.y - first.y) > distanceTolerance ||
                    (!registering && Mathf.Abs(axis.magnitude - floor.baseline) > distanceTolerance))
                {
                    feedback = "Check A/B order, separation and floor height. Restart if needed.";
                    return;
                }
                second = point;
                building.transform.SetPositionAndRotation(first, Quaternion.LookRotation(axis, Vector3.up));
                alignment++;
                if (registering) floor = new Floor { baseline = axis.magnitude };
            }
            var local = building.transform.InverseTransformPoint(point);
            d.local = local;
            if (registering && (step == 2 || step == 3) && !FarFromAnchors(local))
            {
                // A door corner next to A or B would only repeat the alignment, not check it.
                feedback = $"Door corner is closer than {minAnchorToDoor:F1} m to A or B. Pick A/B away from the door.";
                return;
            }
            if (registering && step == 2) floor.left = local;
            if (registering && step == 3)
            {
                if (Vector3.ProjectOnPlane(local - floor.left, Vector3.up).magnitude < distanceTolerance ||
                    Mathf.Abs(local.y - floor.left.y) > distanceTolerance)
                {
                    feedback = "Aim at bottom right, level with bottom left.";
                    return;
                }
                floor.right = local;
            }
            if (registering && step == 4)
            {
                if (local.y - floor.left.y < minimumDoorHeight ||
                    Vector3.ProjectOnPlane(local - floor.left, Vector3.up).magnitude > distanceTolerance)
                {
                    feedback = "Aim at top directly above bottom left. Height or sideways offset is invalid.";
                    return;
                }
                floor.top = floor.left + Vector3.up * (local.y - floor.left.y);
            }
            if (registering && step == 5)
            {
                float along = Vector3.Dot(local - floor.left, (floor.right - floor.left).normalized);
                float width = Vector3.Distance(floor.left, floor.right);
                float height = local.y - floor.left.y;
                if (height < handleMinHeight || height > handleMaxHeight ||
                    along < -distanceTolerance || along > width + distanceTolerance)
                {
                    feedback = "Aim at the handle on this door. Height or position is invalid.";
                    return;
                }
                floor.handle = local;
                floor.hasHandle = true;
                File.WriteAllText(MapPath, JsonUtility.ToJson(floor));
                savedFloor = floor;
                registering = false;
                step = 1; // Show the saved outline immediately in this alignment.
                var saved = NewDiag("saved", default);
                saved.result = JsonUtility.ToJson(floor);
                WriteDiag(saved);
            }
            step++;
            Debug.Log($"[FloorProbe] captured; registering={registering} nextStep={step}");
            feedback = "";
            if (!registering && step == 2)
            {
                corners[0] = floor.left;
                corners[1] = floor.right;
                corners[2] = floor.right + floor.top - floor.left;
                corners[3] = floor.top;

            }
        }

        private bool RaycastDoorPlane(Ray sight, out Vector3 point)
        {
            var left = building.transform.TransformPoint(floor.left);
            var right = building.transform.TransformPoint(floor.right);
            var plane = new Plane(Vector3.Cross(right - left, Vector3.up).normalized, left);
            point = default;
            if (!plane.Raycast(sight, out var distance)) return false;
            point = sight.GetPoint(distance);
            return true;
        }

        // Horizontal distance from both anchors (A at the origin, B on +Z).
        private bool FarFromAnchors(Vector3 local)
        {
            var flat = new Vector2(local.x, local.z);
            return flat.magnitude >= minAnchorToDoor &&
                   Vector2.Distance(flat, new Vector2(0, floor.baseline)) >= minAnchorToDoor;
        }

        private Vector3 TargetLocal(int i) => i switch
        {
            0 => floor.left,
            1 => floor.right,
            2 => floor.top,
            3 => floor.right + floor.top - floor.left,
            _ => floor.handle,
        };

        private int TargetCount => floor != null && floor.hasHandle ? Targets.Length : Targets.Length - 1;

        // The user taps where the real target is. Bottom corners resolve on the floor plane at A,
        // the rest on the saved door plane, so the error is measured in the same surface as the target.
        private void MeasureTap(Vector2 pixel)
        {
            var d = NewDiag("check", pixel);
            d.target = Targets[measure];
            var sight = view.ScreenPointToRay(pixel);
            Vector3 tapped;
            bool ok;
            if (measure < 2)
            {
                var ground = new Plane(Vector3.up, first);
                ok = ground.Raycast(sight, out var range) && range <= view.farClipPlane;
                tapped = ok ? sight.GetPoint(range) : default;
            }
            else ok = RaycastDoorPlane(sight, out tapped);
            if (!ok)
            {
                feedback = "Tap the real " + TargetNames[measure] + " again.";
                d.result = feedback;
                WriteDiag(d);
                return;
            }
            var saved = building.transform.TransformPoint(TargetLocal(measure));
            var delta = tapped - saved;
            d.world = tapped;
            d.local = building.transform.InverseTransformPoint(tapped);
            d.saved = saved;
            d.error = delta.magnitude;
            d.errorV = delta.y;
            d.errorH = new Vector2(delta.x, delta.z).magnitude;
            d.result = "ok";
            WriteDiag(d);
            errors[measure] = d.error;
            feedback = "";
            measure++;
            if (measure < TargetCount) return;
            float sum = 0;
            for (int i = 0; i < TargetCount; i++) sum += errors[i];
            var summary = NewDiag("check_summary", default);
            summary.error = sum / TargetCount;
            summary.result = string.Join(",", ErrorList());
            WriteDiag(summary);
            measure = -2; // finished; results stay on screen
        }

        private IEnumerable<string> ErrorList()
        {
            int n = measure == -2 ? TargetCount : Mathf.Max(measure, 0);
            for (int i = 0; i < n; i++) yield return $"{Targets[i]} {errors[i] * 100:F1}";
        }

        // Camera height above the reference surfaces. Held in the hand this should read about the
        // height of the phone above the real floor; a much smaller value means A sits on a raised surface.
        private string HeightReadout()
        {
            float cam = view.transform.position.y;
            float lowest = LowestUpPlaneY(out int count);
            string Fmt(float v) => float.IsNaN(v) ? "-" : v.ToString("F2");
            string reference = step >= 1 ? $"Cam above A: {Fmt(cam - first.y)} m" : $"Cam above aimed plane: {Fmt(cam - aimPlaneY)} m";
            return $"{reference} | above lowest plane: {Fmt(cam - lowest)} m | up planes: {count}";
        }

        private float UiScale => Mathf.Min(Screen.width / 800f, Screen.height / 400f);

        private void HandleTouch()
        {
            var touch = Touchscreen.current?.primaryTouch;
            if (touch == null || !touch.press.wasReleasedThisFrame) return;
            var pos = touch.position.ReadValue();
            pos = new Vector2(pos.x, Screen.height - pos.y) / UiScale;
            float w = Screen.width / UiScale, h = Screen.height / UiScale;
            if (new Rect(10, h-62, 150, 52).Contains(pos)) ResetCheck();
            else if (!registering && step == 0 && new Rect(170,h-62,150,52).Contains(pos))
            {
                registering = true;
                floor = null;
                feedback = "Register a new floor. Your old map is kept until the door is saved.";
                WriteDiag(NewDiag("new_registration", default));
            }
            else if (!registering && step == 2 && new Rect(330,h-62,150,52).Contains(pos))
            {
                measure = 0;
                feedback = "";
                WriteDiag(NewDiag("check_start", default));
            }
            else if (measure >= 0 && new Rect(w-215, h-62, 205, 52).Contains(pos))
                MeasureTap(new Vector2(Screen.width, Screen.height) / 2);
            else if (measure >= 0 && pos.y > 60 && pos.y < h - 62)
                MeasureTap(touch.position.ReadValue());
            else if (!registering && step == 2 && new Rect(170,h-62,150,52).Contains(pos))
            {
                measure = -1;
                floor = new Floor { baseline = savedFloor.baseline };
                registering = true;
                space.InvalidateAlignment();
                feedback = "Recapture door corners and handle. Saved door kept until all four are valid.";
                WriteDiag(NewDiag("redo_door", default));
            }
            else if (new Rect(w-215, h-62, 205, 52).Contains(pos))
            {
                if (registering || step < 2) Capture(new Vector2(Screen.width, Screen.height) / 2);
                else if (doorVisible)
                {
                    space.ConfirmAlignment();
                    WriteDiag(NewDiag("confirm", default));
                }
            }
            else if (pos.y > 60 && pos.y < h - 62 && (registering || step < 2))
                Capture(touch.position.ReadValue());
        }

        // Project the saved world geometry into the same display camera as the live feed.
        // Clip each edge first so an endpoint behind the user cannot mirror the outline.
        private bool DrawDoor(float scale)
        {
            var planes = GeometryUtility.CalculateFrustumPlanes(view);
            bool visible = false;
            for (int i = 0; i < corners.Length; i++)
            {
                var a = building.transform.TransformPoint(corners[i]);
                var b = building.transform.TransformPoint(corners[(i + 1) % corners.Length]);
                if (!ClipEdge(planes, ref a, ref b)) continue;
                Vector2 start = ToGuiPoint(a, scale), end = ToGuiPoint(b, scale);
                var delta = end - start;
                if (delta.sqrMagnitude < 1) continue;
                var matrix = GUI.matrix;
                var color = GUI.color;
                GUI.matrix = EdgeToScreen(matrix, start, end);
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(0, -3, 1, 6), Texture2D.whiteTexture);
                GUI.color = Color.green;
                GUI.DrawTexture(new Rect(0, -1.5f, 1, 3), Texture2D.whiteTexture);
                GUI.color = color;
                GUI.matrix = matrix;
                visible = true;
            }
            return visible;
        }

        // The unit segment (0,0)..(1,0) maps directly onto the projected corners.
        // Local Y stays in GUI units, so edge thickness does not depend on its length.
        public static Matrix4x4 EdgeToScreen(Matrix4x4 guiToScreen, Vector2 start, Vector2 end)
        {
            Vector2 edge = end - start;
            Vector2 normal = Vector2.Perpendicular(edge).normalized;
            var local = Matrix4x4.identity;
            local.SetColumn(0, new Vector4(edge.x, edge.y, 0, 0));
            local.SetColumn(1, new Vector4(normal.x, normal.y, 0, 0));
            local.SetColumn(3, new Vector4(start.x, start.y, 0, 1));
            return guiToScreen * local;
        }

        private Vector2 ToGuiPoint(Vector3 world, float scale)
        {
            var p = view.WorldToScreenPoint(world);
            return new Vector2(p.x, Screen.height - p.y) / scale;
        }

        private static bool ClipEdge(Plane[] planes, ref Vector3 a, ref Vector3 b)
        {
            foreach (var plane in planes)
            {
                float da = plane.GetDistanceToPoint(a), db = plane.GetDistanceToPoint(b);
                if (da < 0 && db < 0) return false;
                if ((da < 0) == (db < 0)) continue;
                var clipped = Vector3.Lerp(a, b, da / (da - db));
                if (da < 0) a = clipped;
                else b = clipped;
            }
            return true;
        }

        private void DrawPoint(Vector3 point, string label, float scale)
        {
            if (view.WorldToViewportPoint(point).z <= 0) return;
            var p = ToGuiPoint(point, scale);
            GUI.Box(new Rect(p.x - 12, p.y - 12, 24, 24), label);
        }

        private void OnGUI()
        {
            float scale = UiScale;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
            float w = Screen.width / scale, h = Screen.height / scale;
            bool invalidDoor = !registering && step == 2 && floor.top.y - floor.left.y < minimumDoorHeight;
            bool visible = !registering && step == 2 && !invalidDoor && Tracking && DrawDoor(scale);
            doorVisible = visible;
            if (step >= 1 && Tracking) DrawPoint(first, "A", scale);
            if (step >= 2 && Tracking) DrawPoint(second, "B", scale);
            if (registering && step >= 3) DrawPoint(building.transform.TransformPoint(floor.left), "L", scale);
            if (registering && step >= 4) DrawPoint(building.transform.TransformPoint(floor.right), "R", scale);
            if (registering && step >= 5) DrawPoint(building.transform.TransformPoint(floor.top), "T", scale);
            if (!registering && step == 2 && Tracking && floor.hasHandle)
                DrawPoint(building.transform.TransformPoint(floor.handle), "H", scale);
            if (measure >= 0 && Tracking)
                DrawPoint(building.transform.TransformPoint(TargetLocal(measure)), Targets[measure], scale);
            string status = step < 2 || registering ? Prompts[step]
                : measure >= 0 ? $"Measure {measure + 1}/{TargetCount}: tap the REAL {TargetNames[measure]}"
                : invalidDoor ? "Saved door too flat. Tap Redo door."
                : space.Ready ? "Door confirmed"
                : visible ? "Check green outline on real door" : "Door outside view. Turn toward the registered door.";
            GUI.Box(new Rect(0, 0, w, 60), (registering ? "Register | " : "Align | ") +
                ARSession.state + " | " + status + "\n" + feedback);
            string instruction = !registering && step == 2
                ? $"Saved door: {Vector3.Distance(floor.left, floor.right):F2} m wide x {floor.top.y - floor.left.y:F2} m high"
                : "Tap the actual point in the camera view.";
            GUI.Label(new Rect(10,62,440,25), instruction);
            if (Tracking) GUI.Label(new Rect(10,86,560,25), HeightReadout());
            if (measure >= 1 || measure == -2)
            {
                string mean = "";
                if (measure == -2)
                {
                    float sum = 0;
                    for (int i = 0; i < TargetCount; i++) sum += errors[i];
                    mean = $" | mean {sum / TargetCount * 100:F1} cm";
                }
                GUI.Label(new Rect(10,110,620,25), "Error cm: " + string.Join(" | ", ErrorList()) + mean);
            }
            GUI.Label(new Rect(w/2 - 6, h/2 - 10, 20, 24), "+");
            if (Tracking && (registering || step < 2))
            {
                GUI.Box(new Rect(w-215, h-62, 205, 52), "Capture at crosshair");
            }
            else if (Tracking && measure >= 0)
                GUI.Box(new Rect(w-215, h-62, 205, 52), "Measure at crosshair");
            else if (Tracking && visible && !space.Ready)
                GUI.Box(new Rect(w-215,h-62,205,52), "Door matches: confirm");
            if (!registering && step == 0) GUI.Box(new Rect(170,h-62,150,52), "New registration");
            if (!registering && step == 2) GUI.Box(new Rect(170,h-62,150,52), "Redo door");
            if (!registering && step == 2) GUI.Box(new Rect(330,h-62,150,52), measure == -2 ? "Measure again" : "Measure error");
            GUI.Box(new Rect(10,h-62,150,52), registering ? "Restart registration" : "Recheck saved door");
        }
    }
}
