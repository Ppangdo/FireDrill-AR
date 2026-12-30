using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>Turns a map (zone_graph) into walls, rooms and doors on the smoke grid. The map editor turns every building
    /// so that A-B is the z axis, so the walls may stand at any angle: the building is turned back until most of its walls
    /// follow the grid. Walls that are still slanted become stairs of cells. Wall lines lie on cell centres, so with 0.1 m
    /// cells a wall is 0.1 m thick like in the team app. Neighbouring rooms may touch or leave a gap for the real wall.
    /// Outer walls are closed: no windows, and a stairwell is only as high as this floor.</summary>
    public static class FloorMap
    {
        const float DoorTop = 2.1f; // door_top_m in the team's runtime.json
        const float Margin = 0.75f; // cells a drawn wall may lie beside the true line
        const float CrossingDeg = 30f, JogM = 0.3f; // a wall at a larger angle ends a door, unless it is only a small step

        sealed class Room { public string Id, Name, Type; public float H; public Vector2[] Poly; }

        /// <param name="firePos">where the fire is, map x and z; null = middle of the zone</param>
        /// <param name="straighten">false only in tests, to see what slanted walls do</param>
        public static RoomLayout Load(string json, float cell, string fireZone, Vector2? firePos = null, bool straighten = true)
        {
            var root = JObject.Parse(json);
            var zones = root["zones"].Select(z => new Room { Id = (string)z["id"], Name = (string)z["name"], Type = (string)z["type"], H = (float)z["ceiling_h"],
                Poly = z["polygon"].Select(p => new Vector2((float)p[0], (float)p[1])).ToArray() }).ToList();
            float turn = straighten ? -WallAngle(zones) : 0;
            foreach (var z in zones) z.Poly = Array.ConvertAll(z.Poly, p => Turn(p, turn));
            var all = zones.SelectMany(z => z.Poly).ToList();
            var origin = new Vector2(all.Min(p => p.x), all.Min(p => p.y));
            foreach (var z in zones) z.Poly = Array.ConvertAll(z.Poly, p => p - origin);
            Vector2 Here(Vector2 p) => Turn(p, turn) - origin;
            float top = zones.Max(z => z.H);
            int nx = Up8((all.Max(p => p.x) - origin.x) / cell + 1), ny = Up8(top / cell + 2), nz = Up8((all.Max(p => p.y) - origin.y) / cell + 1);
            const float eps = 1e-3f;

            // plan: which zone a cell column is in (0 = none), and whether a wall line runs through it
            var plan = new int[nx * nz]; var wall = new bool[nx * nz];
            for (int k = 0; k < zones.Count; k++)
            {
                var poly = zones[k].Poly;
                for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++)
                    if (Inside(poly, new Vector2(i * cell, j * cell))) plan[i + j * nx] = k + 1;
                for (int a = 0; a < poly.Length; a++)
                    foreach (int c in Line(poly[a], poly[(a + 1) % poly.Length], cell, nx)) wall[c] = true;
            }

            var opening = new int[nx * nz]; // region of a door or an opening cut into a wall column
            var doors = new List<RoomLayout.Door>();
            foreach (var e in root["edges"])
            {
                string id = (string)e["id"]; float w = (float)e["width"]; bool isDoor = (string)e["type"] == "door";
                Vector2 mid = Here(new Vector2((float)e["center"][0], (float)e["center"][1]));
                Vector2 axis = Turn((string)e["wall_axis"] == "x" ? Vector2.right : Vector2.up, turn);
                int from = zones.FindIndex(z => z.Id == (string)e["from"]), to = zones.FindIndex(z => z.Id == (string)e["to"]);
                // the map gives only the nearer axis, so the direction comes from the wall the door is in
                var (near, along) = Nearest(zones[from].Poly, mid, axis); var (far, along2) = Nearest(zones[to].Poly, mid, axis);
                if ((far - mid).sqrMagnitude < (near - mid).sqrMagnitude - eps * eps) along = along2;
                if (Mathf.Abs(along.x) >= Mathf.Abs(along.y) ? along.x < 0 : along.y < 0) along = -along;
                var across = new Vector2(-along.y, along.x);
                float v0 = Vector2.Dot(near - mid, across), v1 = Vector2.Dot(far - mid, across);
                float lo = Mathf.Min(v0, v1) - Margin * cell, hi = Mathf.Max(v0, v1) + Margin * cell;
                var crossing = new HashSet<int>();
                foreach (var z in zones) for (int a = 0; a < z.Poly.Length; a++)
                {
                    Vector2 p = z.Poly[a], q = z.Poly[(a + 1) % z.Poly.Length];
                    if ((q - p).magnitude >= JogM && Mathf.Abs(Vector2.Dot((q - p).normalized, along)) < Mathf.Cos(CrossingDeg * Mathf.Deg2Rad)) crossing.UnionWith(Line(p, q, cell, nx));
                }
                int region = isDoor ? zones.Count + 1 + doors.Count : to + 1;
                for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++)
                {
                    int c = i + j * nx; var d = new Vector2(i * cell, j * cell) - mid; float u = Vector2.Dot(d, along), v = Vector2.Dot(d, across);
                    if (u < -w / 2 - eps || u >= w / 2 - eps || v < lo || v > hi || plan[c] > 0 && !wall[c] || crossing.Contains(c)) continue;
                    opening[c] = region;
                }
                if (!Joins(opening, region, plan, wall, from + 1, to + 1, nx)) throw new InvalidOperationException(id + " does not join its two zones");
                if (!isDoor) continue;
                var room = zones[from].Type == "corridor" ? zones[to] : zones[from];
                doors.Add(new RoomLayout.Door { Id = id, Name = room.Name, Region = region, Zone = room.Id, StartsOpen = (bool?)e["door_open"] ?? false, Middle = mid, Along = along, Width = w });
            }

            int doorTop = Mathf.RoundToInt(Mathf.Floor(DoorTop / cell + 0.5f - eps));
            var l = new RoomLayout(nx, ny, nz, cell, (x, y, z) =>
            {
                int c = x + z * nx, r = opening[c];
                if (y == 0) return RoomLayout.Wall;
                if (r > zones.Count) return y <= doorTop ? r : RoomLayout.Wall;
                if (r == 0) r = wall[c] ? 0 : plan[c];
                return r > 0 && y <= Mathf.RoundToInt(zones[r - 1].H / cell) ? r : RoomLayout.Wall;
            });
            l.FloorTop = cell; l.Doors = doors.ToArray(); l.Turned = turn;
            l.Zones = zones.Select((z, k) => new RoomLayout.Zone { Id = z.Id, Name = z.Name, Region = k + 1,
                Area = Mathf.Abs(Area(z.Poly)), Height = z.H, Middle = new Vector2(z.Poly.Average(p => p.x), z.Poly.Average(p => p.y)) }).ToArray();
            foreach (var z in l.Zones) if (Array.IndexOf(l.Region, z.Region) < 0) throw new InvalidOperationException(z.Id + " is too small for the cells");
            l.WallPlan = new bool[nx * nz];
            for (int c = 0; c < l.WallPlan.Length; c++) l.WallPlan[c] = wall[c] || opening[c] > zones.Count;
            var burning = Array.Find(l.Zones, z => z.Id == fireZone) ?? throw new InvalidOperationException("no zone " + fireZone);
            l.PlaceFire(burning, firePos is Vector2 f ? Here(f) : burning.Middle);
            return l;
        }

        /// <summary>The direction most of the wall length follows, -45..45 degrees from the axes.</summary>
        static float WallAngle(List<Room> zones)
        {
            double x = 0, y = 0;
            foreach (var z in zones) for (int a = 0; a < z.Poly.Length; a++)
            {
                var d = z.Poly[(a + 1) % z.Poly.Length] - z.Poly[a]; double t = 4 * Math.Atan2(d.y, d.x);
                x += d.magnitude * Math.Cos(t); y += d.magnitude * Math.Sin(t);
            }
            float deg = (float)(Math.Atan2(y, x) / 4 * 180 / Math.PI);
            return Mathf.Abs(deg) < 0.01f ? 0 : deg;
        }

        static Vector2 Turn(Vector2 p, float deg)
        {
            if (deg == 0) return p;
            float c = Mathf.Cos(deg * Mathf.Deg2Rad), s = Mathf.Sin(deg * Mathf.Deg2Rad);
            return new Vector2(c * p.x - s * p.y, s * p.x + c * p.y);
        }

        /// <summary>Cell columns under a wall. Neighbours touch at least at a corner, which is enough to stop the flow:
        /// air moves only through cell faces.</summary>
        static IEnumerable<int> Line(Vector2 p, Vector2 q, float cell, int nx)
        {
            p /= cell; q /= cell;
            bool flat = Mathf.Abs(q.x - p.x) >= Mathf.Abs(q.y - p.y);
            float a = flat ? p.x : p.y, b = flat ? q.x : q.y, a2 = flat ? p.y : p.x, b2 = flat ? q.y : q.x;
            int At(int k, int m) => flat ? k + m * nx : m + k * nx;
            yield return Mathf.RoundToInt(p.x) + Mathf.RoundToInt(p.y) * nx;
            yield return Mathf.RoundToInt(q.x) + Mathf.RoundToInt(q.y) * nx;
            for (int k = Mathf.RoundToInt(Mathf.Min(a, b)); k <= Mathf.RoundToInt(Mathf.Max(a, b)); k++)
                yield return At(k, Mathf.RoundToInt(Mathf.Lerp(a2, b2, a == b ? 0 : (k - a) / (b - a))));
        }

        /// <summary>The nearest point on the walls of a room and the direction of that wall. At a corner the wall closer to axis wins.</summary>
        static (Vector2 point, Vector2 along) Nearest(Vector2[] poly, Vector2 to, Vector2 axis)
        {
            float best = float.MaxValue; Vector2 point = to, along = axis;
            for (int a = 0; a < poly.Length; a++)
            {
                Vector2 p = poly[a], d = poly[(a + 1) % poly.Length] - p; if (d.sqrMagnitude < 1e-8f) continue;
                var c = p + d * Mathf.Clamp01(Vector2.Dot(to - p, d) / d.sqrMagnitude); var dir = d.normalized;
                float far = (c - to).magnitude + 1e-3f * (1 - Mathf.Abs(Vector2.Dot(dir, axis)));
                if (far < best) { best = far; point = c; along = dir; }
            }
            return (point, along);
        }

        /// <summary>Can air go from one zone to the other through this door or opening alone?</summary>
        static bool Joins(int[] opening, int region, int[] plan, bool[] wall, int a, int b, int nx)
        {
            var seen = new HashSet<int>(); var todo = new Stack<int>(); int[] step = { 1, -1, nx, -nx };
            bool Free(int c, int zone) => c >= 0 && c < plan.Length && !wall[c] && opening[c] == 0 && plan[c] == zone;
            for (int c = 0; c < opening.Length; c++) if (opening[c] == region && step.Any(s => Free(c + s, a)) && seen.Add(c)) todo.Push(c);
            while (todo.Count > 0)
            {
                int c = todo.Pop(); if (step.Any(s => Free(c + s, b))) return true;
                foreach (int s in step) if (c + s >= 0 && c + s < opening.Length && opening[c + s] == region && seen.Add(c + s)) todo.Push(c + s);
            }
            return false;
        }

        static int Up8(float cells) => (Mathf.RoundToInt(cells) + 7) / 8 * 8;

        static bool Inside(Vector2[] poly, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if (poly[i].y > p.y != poly[j].y > p.y && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x) inside = !inside;
            return inside;
        }

        static float Area(Vector2[] p)
        {
            float a = 0;
            for (int i = 0; i < p.Length; i++) { var q = p[(i + 1) % p.Length]; a += p[i].x * q.y - q.x * p[i].y; }
            return a / 2;
        }
    }
}
