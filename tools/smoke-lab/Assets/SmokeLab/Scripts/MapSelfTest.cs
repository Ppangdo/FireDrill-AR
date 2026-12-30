using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>Maps that do not stand straight on the grid: turned buildings, slanted walls, gaps between rooms.
    /// The expected answer never comes from the map reader: it is the edge list of the map, or the straight map.</summary>
    public static class MapSelfTest
    {
        const string Fire = "z_storage_303";
        // two rooms and an L corridor; the wall between a and lab stands at 45 degrees, and all rooms leave gaps of about 0.2 m
        const string Slanted = @"{'zones':[
 {'id':'z_a','name':'a','type':'room','ceiling_h':2.6,'polygon':[[0,0],[4,0],[4,8],[0,4]]},
 {'id':'z_hall','name':'hall','type':'corridor','ceiling_h':2.6,'polygon':[[4.2,0],[6.2,0],[6.2,6],[9,6],[9,8],[4.2,8]]},
 {'id':'z_lab','name':'lab','type':'room','ceiling_h':3.0,'polygon':[[0,4.25],[4,8.25],[4,12],[0,12]]},
 {'id':'z_exit','name':'exit','type':'exit','ceiling_h':2.6,'polygon':[[4.2,8.2],[9,8.2],[9,11],[4.2,11]]}],
 'edges':[
 {'id':'e_a','from':'z_a','to':'z_hall','type':'door','width':0.9,'center':[4.1,2],'wall_axis':'z'},
 {'id':'e_lab','from':'z_a','to':'z_lab','type':'door','width':0.9,'center':[2,6.12],'wall_axis':'x'},
 {'id':'e_exit','from':'z_hall','to':'z_exit','type':'opening','width':1.6,'center':[7,8.1],'wall_axis':'x'}]}";

        public static IEnumerator Run(LabApp app, Action<string> say)
        {
            string demo = app.map.text;
            foreach (float cell in new[] { 0.1f, 0.2f })
            {
                var straight = FloorMap.Load(demo, cell, Fire);
                foreach (float deg in new[] { 0f, 7.3f, 24.7751f, 45f, 61f, 90f, 133f, 200f })
                    Check($"3F map turned {deg} deg, {cell} m", Turned(demo, deg), cell, Fire, straight, true, say);
                yield return null;
                foreach (float deg in new[] { 7.3f, 24.7751f, 45f }) // walls left slanted on purpose
                    Check($"3F map, walls slanted {deg} deg, {cell} m", Turned(demo, deg), cell, Fire, straight, false, say);
                Check($"map from the web editor, {cell} m", app.editorMap.text, cell, "z_scan_1", null, true, say);
                yield return null;
            }
            string mixed = Slanted.Replace('\'', '"');
            foreach (float deg in new[] { 0f, 33f }) Check($"slanted wall and gaps, turned {deg} deg, 0.1 m", Turned(mixed, deg), 0.1f, "z_a", null, true, say);

            // the fire goes where the map puts it, turned with the building
            var demoFire = FloorMap.Load(demo, 0.1f, Fire); var c = demoFire.Zones.First(z => z.Id == Fire).Middle;
            var zone = JObject.Parse(demo)["zones"].First(z => (string)z["id"] == Fire)["polygon"].Select(p => new Vector2((float)p[0], (float)p[1])).ToArray();
            var spot = new Vector2(zone.Average(p => p.x), zone.Average(p => p.y)) + new Vector2(0.5f, -0.7f);
            var moved = FloorMap.Load(Turned(demo, 24.7751f), 0.1f, Fire, Rotate(spot, 24.7751f));
            var plain = FloorMap.Load(demo, 0.1f, Fire, spot);
            say($"{Ok((moved.FireLo - plain.FireLo).magnitude <= 1.5f && plain.FireLo != demoFire.FireLo)} fire position: straight {plain.FireLo}, turned {moved.FireLo}, zone middle {demoFire.FireLo}");
            var corner = FloorMap.Load(demo, 0.1f, Fire, zone[0]);
            say($"{Ok(FireInside(corner, Fire))} fire asked for in a corner of the room stays inside: {corner.FireLo}");

            foreach (float cell in new[] { 0.2f, 0.1f })
            {
                var a = Smoke(app, FloorMap.Load(demo, cell, Fire)); yield return null;
                var b = Smoke(app, FloorMap.Load(Turned(demo, 24.7751f), cell, Fire)); yield return null;
                var s = Smoke(app, FloorMap.Load(Turned(demo, 24.7751f), cell, Fire, null, false)); yield return null;
                say($"\n[smoke, {cell} m] burning chair, 303 opens at 38 s. seconds until density 0.3; density at 100 s");
                Row("straight map", a); Row("turned map, set straight", b); Row("turned map, slanted walls kept", s);
                void Row(string name, (string text, float kept, int bad) r) => say($"   {name,-32} {r.text} | smoke kept {r.kept:0.0}% | bad cells {r.bad}");
            }
        }

        static string Ok(bool b) => b ? "ok  " : "FAIL";
        static bool FireInside(RoomLayout l, string id)
        {
            int want = l.Zones.First(z => z.Id == id).Region;
            for (int z = l.FireLo.z; z <= l.FireHi.z; z++) for (int y = l.FireLo.y; y <= l.FireHi.y; y++) for (int x = l.FireLo.x; x <= l.FireHi.x; x++)
                if (l.Region[x + y * l.Nx + z * l.Nx * l.Ny] != want) return false;
            return true;
        }

        /// <summary>Doors shut: only zones with an opening between them may be joined. One door open: exactly its two groups join.</summary>
        static void Check(string name, string json, float cell, string fire, RoomLayout like, bool straighten, Action<string> say)
        {
            RoomLayout l;
            try { l = FloorMap.Load(json, cell, fire, null, straighten); }
            catch (Exception e) { say($"FAIL {name}: {e.Message}"); return; }
            var edges = JObject.Parse(json)["edges"].Select(e => (id: (string)e["id"], a: (string)e["from"], b: (string)e["to"], door: (string)e["type"] == "door")).ToArray();
            var wrong = new List<string>();
            for (int k = -1; k < l.Doors.Length; k++)
            {
                var open = new bool[l.Doors.Length]; if (k >= 0) open[k] = true;
                string got = LabSelfTest.Groups(l, open), want = Expected(l, edges.Where(e => !e.door || k >= 0 && e.id == l.Doors[k].Id).Select(e => (e.a, e.b)));
                if (got != want) wrong.Add($"{(k < 0 ? "all shut" : l.Doors[k].Id)}: {got} instead of {want}");
            }
            double worst = 0; string where = "";
            foreach (var z in l.Zones)
            {
                double v = l.Region.Count(r => r == z.Region) * Math.Pow(cell, 3), plan = z.Area * z.Height;
                if (like != null) { var o = like.Zones.First(q => q.Id == z.Id); plan = like.Region.Count(r => r == o.Region) * Math.Pow(cell, 3); }
                if (Math.Abs(v / plan - 1) > Math.Abs(worst)) { worst = v / plan - 1; where = z.Id; }
            }
            // against the straight map 12% (one row of cells in a small room); against the plan the walls themselves take some
            if (Math.Abs(worst) > (like != null ? straighten ? 0.12 : 0.25 : 0.3)) wrong.Add("room size");
            if (!FireInside(l, fire)) wrong.Add("fire in a wall");
            say($"{Ok(wrong.Count == 0)} {name}: {l.Nx} x {l.Ny} x {l.Nz}, turned back {-l.Turned:0.0} deg, {l.Doors.Length} doors, largest size difference {100 * worst:0}% {where}" + (wrong.Count > 0 ? "\n       " + string.Join("\n       ", wrong) : ""));
        }

        static string Expected(RoomLayout l, IEnumerable<(string a, string b)> joined)
        {
            var g = l.Zones.Select(z => new SortedSet<string> { z.Id.Substring(2) }).ToList();
            foreach (var (a, b) in joined)
            {
                var x = g.First(s => s.Contains(a.Substring(2))); var y = g.First(s => s.Contains(b.Substring(2)));
                if (x != y) { x.UnionWith(y); g.Remove(y); }
            }
            return g.Count + ": " + string.Join(" | ", g.Select(s => string.Join("+", s)).OrderBy(s => s, StringComparer.Ordinal));
        }

        static (string, float, int) Smoke(LabApp app, RoomLayout l)
        {
            using var sim = new RoomSmokeSim(app.shaders, l) { Fire = new FireCurve(app.fireData.text) { Skip = 120 } };
            var zs = new ZoneSmoke(l); sim.SetDoors(new bool[l.Doors.Length]);
            var at = new int[l.Zones.Length]; string late = ""; float kept = 0; int bad = 0;
            for (int s = 1; s <= 120; s++)
            {
                for (int k = 0; k < 20; k++) sim.Step(LabApp.Dt);
                if (s == 38) sim.SetDoors(Array.ConvertAll(l.Doors, d => d.Id == "e_303_door"));
                if (s % 2 != 0) continue;
                var c = sim.ReadSmoke(); zs.Compute(c);
                for (int k = 0; k < at.Length; k++) if (at[k] == 0 && zs.Density[k] >= 0.3f) at[k] = s;
                if (s == 100) late = string.Join(" ", l.Zones.Select((z, k) => (z, k)).Where(p => at[p.k] > 0).Select(p => $"{p.z.Id.Substring(2)} {zs.Density[p.k]:0.00}/{zs.LayerY[p.k]:0.0}m"));
                if (s == 120) { double m = 0; foreach (float v in c) if (float.IsNaN(v) || float.IsInfinity(v)) bad++; else m += v; kept = (float)(100 * m * Math.Pow(l.Cell, 3) / sim.InjectedMg); }
            }
            return (string.Join(" ", l.Zones.Select((z, k) => (z, k)).Where(p => at[p.k] > 0).Select(p => $"{p.z.Id.Substring(2)} {at[p.k]}s")) + " ; " + late, kept, bad);
        }

        static Vector2 Rotate(Vector2 p, float deg)
        {
            double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return new Vector2((float)Math.Round(c * p.x - s * p.y, 4), (float)Math.Round(s * p.x + c * p.y, 4));
        }

        /// <summary>The map as the editor would store it for another A-B line: 4 decimals, wall_axis = nearer axis.</summary>
        static string Turned(string json, float deg)
        {
            var root = JObject.Parse(json);
            JArray New(JToken p) { var v = Rotate(new Vector2((float)p[0], (float)p[1]), deg); return new JArray(Math.Round(v.x, 4), Math.Round(v.y, 4)); }
            foreach (var z in root["zones"]) z["polygon"] = new JArray(z["polygon"].Select(New));
            foreach (var e in root["edges"])
            {
                e["center"] = New(e["center"]);
                var d = Rotate((string)e["wall_axis"] == "x" ? Vector2.right : Vector2.up, deg);
                e["wall_axis"] = Mathf.Abs(d.x) >= Mathf.Abs(d.y) ? "x" : "z";
            }
            return root.ToString();
        }
    }
}
