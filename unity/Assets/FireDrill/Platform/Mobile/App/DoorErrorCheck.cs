using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;

namespace FireDrill.Platform.Mobile.App
{
    /// <summary>
    /// Field check "door position" (L4 4.10): the instructor aims at five real points of a door and sees how far the map
    /// is off there. One object per alignment, because the error belongs to the alignment. No Unity here: PhoneShell turns
    /// the aim into a point in building coordinates. Nothing goes into the map: a stored version never changes. Results
    /// are written after every point to field_checks/{floor_map_id}_v{version}_{time}.json.
    /// </summary>
    public sealed class DoorErrorCheck
    {
        /// <summary>One measured point as the file keeps it.</summary>
        public sealed class Mark
        {
            public string Target { get; set; }
            public FloorCheckPoint Point { get; set; }
            public float ErrorCm { get; set; }
            /// <summary>Closer to A or B than alignment.min_anchor_to_door_m: says little about the rest of the floor.</summary>
            public bool NearAnchor { get; set; }
            public string MeasuredAt { get; set; }
            public string Method { get; set; } = "screen_tap";
        }

        static readonly FloorCheckPoint[] AllPoints =
            { FloorCheckPoint.JambLeft, FloorCheckPoint.JambRight, FloorCheckPoint.TopLeft, FloorCheckPoint.TopRight, FloorCheckPoint.Handle };

        readonly FloorMap _map;
        readonly float _minAnchorToDoorM;
        readonly int _alignment;
        readonly string _device, _path;
        readonly List<Mark> _marks = new List<Mark>();
        int _step;

        public IReadOnlyList<FloorEdge> Doors { get; }
        public FloorEdge Door { get; private set; }
        public IReadOnlyList<Mark> Marks => _marks;
        public string Path => _path;
        /// <summary>The file could not be written ("" = fine).</summary>
        public string SaveProblem { get; private set; } = "";

        public DoorErrorCheck(FloorMap map, float minAnchorToDoorM, int alignment, string device, string dir, DateTime now)
        {
            _map = map;
            _minAnchorToDoorM = minAnchorToDoorM;
            _alignment = alignment;
            _device = device;
            _path = System.IO.Path.Combine(dir, $"{map.FloorMapId}_v{map.Version}_{now:yyyyMMdd-HHmmss}.json");
            Doors = map.Edges.Where(e => e.Type == EdgeType.Door).ToList();
        }

        /// <summary>The point to aim at now; null = this door is done, or no door is chosen.</summary>
        public FloorCheckPoint? Next => Door != null && _step < Points(Door).Count ? Points(Door)[_step] : (FloorCheckPoint?)null;

        /// <summary>Upper points and the handle are taken on the door's vertical plane, the others on the floor.</summary>
        public static bool OnDoorPlane(FloorCheckPoint p) => p != FloorCheckPoint.JambLeft && p != FloorCheckPoint.JambRight;

        static List<FloorCheckPoint> Points(FloorEdge e) =>
            AllPoints.Where(p => p == FloorCheckPoint.Handle ? e.Handle != null : OnDoorPlane(p) ? e.TopY != null : true).ToList();

        public static Vec3 MapPoint(FloorEdge e, FloorCheckPoint p)
        {
            switch (p)
            {
                case FloorCheckPoint.JambLeft: return e.JambLeft;
                case FloorCheckPoint.JambRight: return e.JambRight;
                case FloorCheckPoint.TopLeft: return new Vec3(e.JambLeft.X, e.TopY.Value, e.JambLeft.Z);
                case FloorCheckPoint.TopRight: return new Vec3(e.JambRight.X, e.TopY.Value, e.JambRight.Z);
                case FloorCheckPoint.Handle: return e.Handle.Value;
                default: throw new ArgumentOutOfRangeException(nameof(p), p, null);
            }
        }

        /// <summary>"교실 A - 복도": doors have no name of their own.</summary>
        public string Name(FloorEdge e)
        {
            string Zone(string id) => _map.Zones.FirstOrDefault(z => z.Id == id)?.Name ?? id;
            return $"{Zone(e.From)} - {Zone(e.To)}";
        }

        public bool NearAnchor(FloorEdge e) =>
            Math.Min(FloorMapGeometry.DistanceToAnchors(e.JambLeft, _map.Anchors.BaselineM),
                     FloorMapGeometry.DistanceToAnchors(e.JambRight, _map.Anchors.BaselineM)) < _minAnchorToDoorM;

        public void Choose(FloorEdge door)
        {
            Door = door;
            _step = 0;
        }

        /// <summary>The door the instructor stands at.</summary>
        public void ChooseNearest(Vec3 from)
        {
            double Distance(FloorEdge e) => Math.Pow((e.JambLeft.X + e.JambRight.X) / 2 - from.X, 2) + Math.Pow((e.JambLeft.Z + e.JambRight.Z) / 2 - from.Z, 2);
            Choose(Doors.OrderBy(Distance).FirstOrDefault());
        }

        public void ChooseNext()
        {
            if (Doors.Count == 0) return;
            int i = Doors.ToList().IndexOf(Door);
            Choose(Doors[(i + 1) % Doors.Count]);
        }

        /// <summary>The point cannot be seen, or the door stands open and its handle is not where the map has it.</summary>
        public void Skip()
        {
            if (Next.HasValue) _step++;
        }

        /// <summary>The real point, in building coordinates. Measuring a point again replaces the older value.</summary>
        public Mark Measure(Vec3 real, DateTime now)
        {
            var point = Next ?? throw new InvalidOperationException("no point to measure");
            var saved = MapPoint(Door, point);
            double dx = real.X - saved.X, dy = real.Y - saved.Y, dz = real.Z - saved.Z;
            var mark = new Mark
            {
                Target = Door.Id, Point = point, NearAnchor = NearAnchor(Door), MeasuredAt = now.ToString("o"),
                ErrorCm = (float)Math.Round(Math.Sqrt(dx * dx + dy * dy + dz * dz) * 100, 1),
            };
            _marks.RemoveAll(m => m.Target == mark.Target && m.Point == mark.Point);
            _marks.Add(mark);
            _step++;
            Save();
            return mark;
        }

        /// <summary>Mean error (cm) of one door, or of every door away from A and B; null = nothing measured.</summary>
        public float? MeanCm(string target = null)
        {
            var some = _marks.Where(m => target == null ? !m.NearAnchor : m.Target == target).ToList();
            return some.Count == 0 ? (float?)null : some.Average(m => m.ErrorCm);
        }

        void Save()
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path));
                File.WriteAllText(_path, FireDrillJson.Serialize(new
                {
                    SchemaVersion = 1, _map.FloorMapId, FloorMapVersion = _map.Version, Device = _device, Alignment = _alignment,
                    MeanCm = MeanCm(), Marks = _marks,
                }, indented: true));
                SaveProblem = "";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { SaveProblem = "저장하지 못했습니다: " + e.Message; }
        }
    }
}
