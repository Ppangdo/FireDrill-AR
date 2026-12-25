using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>Turns the team's zone_graph.json into walls, rooms and doors on the smoke grid. Wall lines lie on cell
    /// centres, so with 0.1 m cells a wall is 0.1 m thick like in the team app. Outer walls are closed: no windows,
    /// and a stairwell is only as high as this floor.</summary>
    public static class FloorMap
    {
        const float DoorTop = 2.1f; // door_top_m in the team's runtime.json

        public static RoomLayout Load(string json, float cell, string fireZone)
        {
            var root = JObject.Parse(json);
            var zones = root["zones"].Select(z => (id: (string)z["id"], name: (string)z["name"], type: (string)z["type"], h: (float)z["ceiling_h"],
                poly: z["polygon"].Select(p => new Vector2((float)p[0], (float)p[1])).ToArray())).ToList();
            var all = zones.SelectMany(z => z.poly).ToList();
            float x0 = all.Min(p => p.x), z0 = all.Min(p => p.y), top = zones.Max(z => z.h);
            int nx = Up8((all.Max(p => p.x) - x0) / cell + 1), ny = Up8(top / cell + 2), nz = Up8((all.Max(p => p.y) - z0) / cell + 1);
            const float eps = 1e-3f;

            // plan: which zone a cell column is in, and how many wall lines run through it along x and along z
            var plan = new int[nx * nz]; var alongX = new bool[nx * nz]; var alongZ = new bool[nx * nz];
            for (int k = 0; k < zones.Count; k++)
            {
                var poly = zones[k].poly;
                for (int j = 0; j < nz; j++) for (int i = 0; i < nx; i++)
                {
                    var p = new Vector2(x0 + i * cell, z0 + j * cell);
                    if (Inside(poly, p)) plan[i + j * nx] = k + 1;
                }
                for (int a = 0; a < poly.Length; a++)
                {
                    Vector2 p = poly[a], q = poly[(a + 1) % poly.Length], lo = Vector2.Min(p, q), hi = Vector2.Max(p, q);
                    bool isX = Mathf.Abs(p.y - q.y) < eps;
                    if (!isX && Mathf.Abs(p.x - q.x) > eps) throw new NotSupportedException("slanted wall in " + zones[k].id);
                    int i0 = Cell(lo.x, x0), i1 = Cell(hi.x, x0), j0 = Cell(lo.y, z0), j1 = Cell(hi.y, z0);
                    for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) (isX ? alongX : alongZ)[i + j * nx] = true;
                }
            }
            int Cell(float v, float from) => Mathf.RoundToInt((v - from) / cell);

            var opening = new int[nx * nz]; // region of a door or an opening cut into a wall column
            var doors = new List<RoomLayout.Door>();
            foreach (var e in root["edges"])
            {
                float cx = (float)e["center"][0], cz = (float)e["center"][1], w = (float)e["width"];
                bool isX = (string)e["wall_axis"] == "x", isDoor = (string)e["type"] == "door";
                int from = zones.FindIndex(z => z.id == (string)e["from"]), to = zones.FindIndex(z => z.id == (string)e["to"]);
                int region = isDoor ? zones.Count + 1 + doors.Count : to + 1, cut = 0;
                int line = isX ? Cell(cz, z0) : Cell(cx, x0), count = isX ? nx : nz;
                float mid = isX ? cx - x0 : cz - z0;
                for (int k = 0; k < count; k++)
                {
                    float d = k * cell - mid;
                    int c = isX ? k + line * nx : line + k * nx;
                    // a crossing wall ends the gap
                    if (d < -w / 2 - eps || d >= w / 2 - eps || !(isX ? alongX : alongZ)[c] || (isX ? alongZ : alongX)[c]) continue;
                    opening[c] = region; cut++;
                }
                if (cut == 0) throw new InvalidOperationException("no wall under " + (string)e["id"]);
                if (!isDoor) continue;
                var room = zones[from].type == "corridor" ? zones[to] : zones[from];
                doors.Add(new RoomLayout.Door { Id = (string)e["id"], Name = room.name, Region = region, Zone = room.id, StartsOpen = (bool?)e["door_open"] ?? false });
            }

            int doorTop = Mathf.RoundToInt(Mathf.Floor(DoorTop / cell + 0.5f - eps));
            var l = new RoomLayout(nx, ny, nz, cell, (x, y, z) =>
            {
                int c = x + z * nx, r = opening[c];
                if (y == 0) return RoomLayout.Wall;
                if (alongX[c] || alongZ[c])
                {
                    if (r == 0 || r > zones.Count && y > doorTop) return RoomLayout.Wall;
                    return r > zones.Count || y <= Mathf.RoundToInt(zones[r - 1].h / cell) ? r : RoomLayout.Wall;
                }
                return plan[c] > 0 && y <= Mathf.RoundToInt(zones[plan[c] - 1].h / cell) ? plan[c] : RoomLayout.Wall;
            });
            l.FloorTop = cell; l.Doors = doors.ToArray();
            l.Zones = zones.Select((z, k) => new RoomLayout.Zone { Id = z.id, Name = z.name, Region = k + 1,
                Area = Mathf.Abs(Area(z.poly)), Height = z.h, Middle = new Vector2(z.poly.Average(p => p.x) - x0, z.poly.Average(p => p.y) - z0) }).ToArray();
            l.WallPlan = new bool[nx * nz];
            for (int c = 0; c < l.WallPlan.Length; c++) l.WallPlan[c] = alongX[c] || alongZ[c];
            l.PlaceFire(Array.Find(l.Zones, z => z.Id == fireZone));
            return l;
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
