using System;
using System.Collections.Generic;

namespace FireDrill.Core
{
    /// <summary>Door crossing thresholds (모바일 명세 6.3). Loaded from Config/mobile_runtime.json.</summary>
    public sealed class DoorCrossingSettings
    {
        /// <summary>Extra margin on each side of the registered door width (m): tracking error at the jamb.</summary>
        public float WidthMarginM { get; set; }
        /// <summary>After a crossing, the same door counts again only once the head was this far from its centre (m).</summary>
        public float RearmDistanceM { get; set; }
        /// <summary>A sample further than max(max_step_m, max_speed_mps × dt) from the previous one is a jump, not a walk.</summary>
        public float MaxStepM { get; set; }
        public float MaxSpeedMps { get; set; }
    }

    public readonly struct DoorCrossing
    {
        public readonly string EdgeId, From, To;
        public DoorCrossing(string edgeId, string from, string to) { EdgeId = edgeId; From = from; To = to; }
        public override string ToString() => $"{EdgeId}: {From} -> {To}";
    }

    /// <summary>Real doors are not sensed. The trainee walking from one zone into the other through a registered door
    /// width counts as that door being passed (모바일 명세 6.3). Position jumps (realignment, tracking recovery) and
    /// jitter in the doorway never count. Plain C#: the mobile adapter feeds head samples in building coordinates.</summary>
    public sealed class DoorCrossingDetector
    {
        private readonly ZoneGraph _graph;
        private readonly DoorCrossingSettings _cfg;
        private readonly HashSet<string> _disarmed = new HashSet<string>();

        private bool _seeded;
        private int _alignment;
        private Vec2 _last;          // previous sample
        private double _lastT;
        private string _zone;        // last non-null zone
        private Vec2 _zonePos;       // last sample inside _zone

        public DoorCrossingDetector(ZoneGraph graph, DoorCrossingSettings settings)
        {
            _graph = graph ?? throw new ArgumentNullException(nameof(graph));
            _cfg = settings ?? throw new ArgumentNullException(nameof(settings));
        }

        /// <summary>Zone of the last accepted sample (null before the first one or after <see cref="Reset"/>).</summary>
        public string Zone => _seeded ? _zone : null;

        /// <summary>Tracking lost or the map moved: the next sample only re-seeds.</summary>
        public void Reset()
        {
            _seeded = false;
            _zone = null;
            _disarmed.Clear();
        }

        /// <summary>One head sample. <paramref name="alignment"/> is the alignment generation: a new value re-seeds.
        /// <paramref name="seconds"/> is monotonic sample time.</summary>
        public DoorCrossing? Observe(Vec3 head, double seconds, int alignment)
        {
            var p = head.Xz;
            if (!_seeded || alignment != _alignment || IsJump(p, seconds))
            {
                Seed(p, seconds, alignment);
                return null;
            }
            _last = p;
            _lastT = seconds;
            Rearm(p);

            var zone = _graph.ZoneAt(head);
            if (zone == null) return null; // inside a wall or the door gap: keep the last zone
            if (_zone == null || zone == _zone)
            {
                _zone = zone;
                _zonePos = p;
                return null;
            }

            var from = _zone;
            var fromPos = _zonePos;
            _zone = zone;
            _zonePos = p;
            var door = DoorBetween(from, zone, fromPos, p);
            if (door == null || _disarmed.Contains(door.Id)) return null;
            _disarmed.Add(door.Id);
            return new DoorCrossing(door.Id, from, zone);
        }

        private void Seed(Vec2 p, double seconds, int alignment)
        {
            _seeded = true;
            _alignment = alignment;
            _last = p;
            _lastT = seconds;
            _zone = _graph.ZoneAt(new Vec3(p.X, 0f, p.Z));
            _zonePos = p;
            _disarmed.Clear();
            // Standing in a doorway right after a jump must not count when stepping out of it.
            foreach (var e in _graph.Edges)
                if (e.Type == EdgeType.Door && Vec2.Distance(p, e.Center) < _cfg.RearmDistanceM) _disarmed.Add(e.Id);
        }

        private bool IsJump(Vec2 p, double seconds)
        {
            double dt = Math.Max(0.0, seconds - _lastT);
            double limit = Math.Max(_cfg.MaxStepM, _cfg.MaxSpeedMps * dt);
            return Vec2.Distance(p, _last) > limit;
        }

        private void Rearm(Vec2 p)
        {
            if (_disarmed.Count == 0) return;
            _disarmed.RemoveWhere(id =>
            {
                var e = Find(id);
                return e == null || Vec2.Distance(p, e.Center) > _cfg.RearmDistanceM;
            });
        }

        private Edge Find(string id)
        {
            foreach (var e in _graph.Edges) if (e.Id == id) return e;
            return null;
        }

        /// <summary>The door joining both zones whose width (plus margin) the walk a→b passed through, or null.</summary>
        private Edge DoorBetween(string za, string zb, Vec2 a, Vec2 b)
        {
            Edge best = null;
            float bestOff = float.MaxValue;
            foreach (var e in _graph.Edges)
            {
                if (e.Type != EdgeType.Door) continue;
                if (!((e.From == za && e.To == zb) || (e.From == zb && e.To == za))) continue;
                float off = Math.Abs(AlongAtWall(e, a, b) - Along(e, e.Center));
                if (off <= e.Width / 2f + _cfg.WidthMarginM && off < bestOff)
                {
                    best = e;
                    bestOff = off;
                }
            }
            return best;
        }

        // wall_axis x: the wall runs along x (z = centre z), the door width is measured along x.
        private static float Along(Edge e, Vec2 p) => e.WallAxis == WallAxis.X ? p.X : p.Z;
        private static float Across(Edge e, Vec2 p) => e.WallAxis == WallAxis.X ? p.Z : p.X;

        /// <summary>Along-wall coordinate where the walk crosses the wall line; the endpoint nearer the wall otherwise.</summary>
        private static float AlongAtWall(Edge e, Vec2 a, Vec2 b)
        {
            float wall = Across(e, e.Center);
            float da = Across(e, a) - wall, db = Across(e, b) - wall;
            if (da * db < 0f)
            {
                float t = da / (da - db);
                return Along(e, a) + (Along(e, b) - Along(e, a)) * t;
            }
            return Math.Abs(da) <= Math.Abs(db) ? Along(e, a) : Along(e, b);
        }
    }
}
