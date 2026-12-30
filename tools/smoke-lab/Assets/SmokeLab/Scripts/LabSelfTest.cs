using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>SmokeLab.exe -selftest folder : numbers to report.txt, pictures, then quit.</summary>
    public sealed class LabSelfTest : MonoBehaviour
    {
        string _dir, _file = "report.txt"; bool _quick, _map, _zones, _turned, _heat; readonly StringBuilder _log = new StringBuilder();
        FireCurve _fire;
        // NBSIR 82-2520 (1982): test, cell m, door width m, fire kW, outside K, measured outflow kg/s; then on the door
        // centre line height m, speed m/s (out +), temperature C (tables from github.com/firemodels/exp).
        static readonly (float[] c, float[] h, float[] v, float[] t)[] Measured =
        {
            (new[] { 14f, 0.0925f, 0.74f, 62.9f, 302.7f, 0.571f }, new[] { 1.77f, 1.66f, 1.54f, 1.43f, 1.31f, 1.20f, 1.09f, 0.97f, 0.86f, 0.74f, 0.63f, 0.52f, 0.40f, 0.29f, 0.17f, 0.06f }, new[] { 2.15f, 1.62f, 1.37f, 1.15f, 0.91f, 0.76f, 0.39f, -0.2f, -0.47f, -0.6f, -0.64f, -0.73f, -0.74f, -0.77f, -0.79f, -0.82f }, new[] { 128.58f, 124.36f, 122.18f, 120.48f, 117.03f, 108.55f, 75.98f, 43.44f, 31.61f, 30.88f, 31.9f, 31.75f, 30.57f, 30.66f, 32.84f, 33.4f }),
            (new[] { 10f, 0.08f, 0.24f, 62.9f, 299.2f, 0.247f }, new[] { 1.77f, 1.66f, 1.54f, 1.43f, 1.31f, 1.20f, 1.09f, 0.97f, 0.86f, 0.74f, 0.63f, 0.52f, 0.40f, 0.29f, 0.17f, 0.06f }, new[] { 3.12f, 2.62f, 2.38f, 2.17f, 1.85f, 1.54f, 1.18f, 0.59f, -0.58f, -0.91f, -1.18f, -1.33f, -1.45f, -1.53f, -1.64f, -1.71f }, new[] { 192.72f, 187.63f, 182.6f, 182.03f, 180.88f, 179.12f, 172.49f, 129.2f, 32.71f, 26.68f, 27.6f, 26.68f, 26.41f, 25.95f, 28.08f, 27.54f }),
            (new[] { 11f, 0.09f, 0.36f, 62.9f, 301.3f, 0.357f }, new[] { 1.77f, 1.66f, 1.54f, 1.43f, 1.31f, 1.20f, 1.09f, 0.97f, 0.86f, 0.74f, 0.63f, 0.52f, 0.40f, 0.29f, 0.17f, 0.06f }, new[] { 2.69f, 2.17f, 1.93f, 1.72f, 1.42f, 1.15f, 0.87f, 0.36f, -0.61f, -0.81f, -0.98f, -1.07f, -1.16f, -1.21f, -1.3f, -1.32f }, new[] { 163.61f, 159.84f, 156f, 156.42f, 153.83f, 152.66f, 140.63f, 95.96f, 30.86f, 29.83f, 30.14f, 30.25f, 28.99f, 29.51f, 30.76f, 31.15f }),
            (new[] { 19f, 0.0925f, 0.74f, 31.6f, 302.9f, 0.461f }, new[] { 1.77f, 1.66f, 1.54f, 1.43f, 1.31f, 1.2f, 1.09f, 0.97f, 0.86f, 0.74f, 0.63f, 0.52f, 0.4f, 0.29f, 0.17f, 0.06f }, new[] { 1.65f, 1.19f, 1.04f, 0.85f, 0.62f, 0.51f, 0.26f, -0.23f, -0.37f, -0.42f, -0.5f, -0.55f, -0.56f, -0.6f, -0.63f, -0.65f }, new[] { 86.01f, 83.66f, 82.38f, 81.03f, 77.88f, 72.77f, 50.76f, 35.27f, 31.23f, 30.76f, 31.45f, 31.06f, 30.5f, 30.14f, 31.35f, 31.5f }),
            (new[] { 20f, 0.0925f, 0.74f, 105.3f, 308.8f, 0.63f }, new[] { 1.77f, 1.66f, 1.54f, 1.43f, 1.31f, 1.2f, 1.09f, 0.97f, 0.86f, 0.74f, 0.63f, 0.52f, 0.4f, 0.29f, 0.17f, 0.06f }, new[] { 2.67f, 1.96f, 1.66f, 1.42f, 1.12f, 0.94f, 0.57f, -0.11f, -0.52f, -0.64f, -0.75f, -0.83f, -0.84f, -0.9f, -0.92f, -0.93f }, new[] { 181.47f, 176.06f, 171.46f, 170.96f, 164.62f, 155f, 108.62f, 64.04f, 39.8f, 37.81f, 38.68f, 38.63f, 37.06f, 37.17f, 39.98f, 39.92f }),
        };
        static readonly int[] Rooms = { RoomLayout.RoomA, RoomLayout.Corridor, RoomLayout.RoomB };

        [RuntimeInitializeOnLoadMethod]
        static void Boot()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-selftest");
            if (i < 0 || i + 1 >= args.Length) return;
            var g = new GameObject("self test"); DontDestroyOnLoad(g);
            var t = g.AddComponent<LabSelfTest>(); t._dir = args[i + 1]; t._quick = Array.IndexOf(args, "-quick") > 0;
            t._map = Array.IndexOf(args, "-map") > 0;
            if (t._quick) t._file = "quick.txt"; if (t._map) t._file = "map.txt";
            t._zones = Array.IndexOf(args, "-zones") > 0; if (t._zones) t._file = "zones.txt";
            t._turned = Array.IndexOf(args, "-turned") > 0; if (t._turned) t._file = "turned.txt";
            t._heat = Array.IndexOf(args, "-heat") > 0; if (t._heat) t._file = "heat.txt";
        }

        void Say(string s) { _log.AppendLine(s); File.WriteAllText(Path.Combine(_dir, _file), _log.ToString()); }

        IEnumerator Start()
        {
            Directory.CreateDirectory(_dir);
            yield return null;
            var app = FindAnyObjectByType<LabApp>();
            var s = app.shaders;
            app.paused = true; app.bigFire = false; // the older tests use the slow chair fire
            Say($"GPU {SystemInfo.graphicsDeviceName}, {SystemInfo.graphicsDeviceType}, Unity {Application.unityVersion}");
            _fire = new FireCurve(app.fireData.text);
            if (_quick)
            {
                foreach (var m in Measured)
                    foreach (float share in m.c[0] == 14 ? new[] { 0.7f, 0.8f, 1f } : new[] { 0.8f })
                    {
                        Say(StecklerRoom.Run(s, $"test {m.c[0]}, {m.c[3]} kW, door {m.c[2]} m", m.c[1], m.c[2], m.c[3], share, 0.2f, 0.2f, m.c[4], m.c[5], m.h, m.v, m.t));
                        yield return null;
                    }
                Say("done"); Application.Quit(); yield break;
            }
            if (_heat) { yield return HeatSelfTest.Run(app, Say); Say("done"); Application.Quit(); yield break; }
            if (_turned) { yield return MapSelfTest.Run(app, Say); Say("done"); Application.Quit(); yield break; }
            if (_zones) { yield return ZoneTests(app); Say("done"); Application.Quit(); yield break; }
            if (_map) { yield return MapTests(app); Say("done"); Application.Quit(); yield break; }
            app.ShowMap(false);
            foreach (int scale in new[] { 1, 2 })
            {
                Case(s, scale, "chair fire, doors open", 240, sim => sim.SetDoors(true, true));
                Case(s, scale, "chair fire, A closed", 240, sim => sim.SetDoors(false, true));
                yield return null;
            }
            Case(s, 2, "chair fire, B closed", 240, sim => sim.SetDoors(true, false));
            Case(s, 2, "chair fire, A closed 120 s, then open", 240, sim => sim.SetDoors(false, true), 120, sim => sim.SetDoors(true, true));
            yield return null;
            foreach (int scale in new[] { 1, 2, 4 }) { Speed(s, scale); yield return null; }

            foreach (var (name, a) in new[] { ("open", true), ("closed", false) })
            {
                app.Restart(); app.SetDoors(a, true);
                for (int t = 1; t <= 180; t++)
                {
                    for (int k = 0; k < 20; k++) app.Sim.Step(LabApp.Dt);
                    if (t == 120 || t == 150 || t == 180) { yield return new WaitForSeconds(0.6f); yield return Shot($"rooms_{name}_{t:000}s.png"); }
                }
            }
            app.paused = false; app.speed = 1; app.Restart();
            int frames = 0; float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 5f) { frames++; yield return null; }
            Say($"window: {frames / 5f:0} frames/s with smoke at real speed, simulated {app.Sim.Time:0.0} s in 5 s (screen sync on)");

            Say("done");
            Application.Quit();
        }

        IEnumerator MapTests(LabApp app)
        {
            const string from = "z_storage_303";
            foreach (float cell in new[] { 0.2f, 0.1f })
            {
                var l = FloorMap.Load(app.map.text, cell, from);
                Say($"\n[map, {cell:0.0} m] {l.Nx} x {l.Ny} x {l.Nz} = {l.Count} cells");
                foreach (var z in l.Zones)
                {
                    double v = 0; foreach (int r in l.Region) if (r == z.Region) v++;
                    Say($"   {z.Id}: {v * Math.Pow(cell, 3):0.0} m3, plan says {z.Area * z.Height:0.0} (walls take some)");
                }
                Say("   all doors shut, connected groups: " + Groups(l, new bool[l.Doors.Length]));
                for (int k = 0; k < l.Doors.Length; k++) { var o = new bool[l.Doors.Length]; o[k] = true; Say($"   only {l.Doors[k].Id} open: " + Groups(l, o)); }
            }
            yield return null;
            bool[] Open(RoomLayout l, params string[] ids) => Array.ConvertAll(l.Doors, d => ids.Length == 0 || Array.IndexOf(ids, d.Id) >= 0);
            var s = app.shaders;
            MapCase(s, app, 0.2f, 40, "all doors shut", l => Open(l, "none"));
            yield return null;
            MapCase(s, app, 0.2f, 40, "only 303 open", l => Open(l, "e_303_door"));
            yield return null;
            MapCase(s, app, 0.2f, 160, "only 303 open", l => Open(l, "e_303_door"));
            yield return null;
            MapCase(s, app, 0.2f, 40, "all doors open", l => Open(l));
            yield return null;
            app.ShowMap(true); // 0.1 m, 303 open as at the start of the program
            var w = Stopwatch.StartNew();
            Say("\n[map, 0.1 m, 40 rounds] only 303 open");
            for (int t = 1; t <= 240; t++)
            {
                for (int k = 0; k < 20; k++) app.Sim.Step(LabApp.Dt);
                if (t % 10 == 0) MapReport(app.Sim, t % 60 == 0);
                if (t % 60 == 0 && t > 60) { yield return new WaitForSeconds(0.6f); yield return Shot($"map_{t:000}s.png"); }
            }
            Say(Arrivals(app.Sim)); 
            app.Restart(); app.Sim.ReadSmoke();
            w.Restart(); for (int i = 0; i < 200; i++) app.Sim.Step(LabApp.Dt); app.Sim.ReadSmoke();
            double ms = w.Elapsed.TotalMilliseconds / 200;
            var coarse = new CoarseSmoke(app.Sim.Layout);
            Say($"speed 0.1 m: {ms:0.0} ms per step, {50 / ms:0.0}x real time; table for phones {coarse.Packed.Length} bytes");
            foreach (int sp in new[] { 1, 2, 4 })
            {
                app.Restart(); app.paused = false; app.speed = sp;
                int frames = 0; float start = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - start < 4f) { frames++; yield return null; }
                app.paused = true;
                Say($"window at {sp}x: {frames / 4f:0} frames/s, simulated {app.Sim.Time:0.0} s in 4 s");
            }
        }

        /// <summary>Rooms joined by open cells, e.g. "a+b | c".</summary>
        public static string Groups(RoomLayout l, bool[] open)
        {
            var o = l.Obstacles(open); var seen = new bool[l.Count]; var stack = new System.Collections.Generic.Stack<int>();
            var parts = new System.Collections.Generic.List<string>();
            int[] step = { 1, -1, l.Nx, -l.Nx, l.Nx * l.Ny, -l.Nx * l.Ny };
            for (int i = 0; i < l.Count; i++)
            {
                if (o[i] > 0 || seen[i]) continue;
                var names = new System.Collections.Generic.SortedSet<string>(); seen[i] = true; stack.Push(i);
                while (stack.Count > 0)
                {
                    int c = stack.Pop(); var z = Array.Find(l.Zones, q => q.Region == l.Region[c]); if (z != null) names.Add(z.Id.Substring(2));
                    foreach (int d in step) { int n = c + d; if (n >= 0 && n < l.Count && o[n] == 0 && !seen[n]) { seen[n] = true; stack.Push(n); } }
                }
                parts.Add(string.Join("+", names));
            }
            parts.Sort(StringComparer.Ordinal);
            return parts.Count + ": " + string.Join(" | ", parts);
        }

        readonly System.Collections.Generic.Dictionary<string, float> _arrive = new System.Collections.Generic.Dictionary<string, float>();

        void MapCase(SimShaders s, LabApp app, float cell, int rounds, string name, Func<RoomLayout, bool[]> doors)
        {
            var l = FloorMap.Load(app.map.text, cell, "z_storage_303");
            using var sim = new RoomSmokeSim(s, l) { Fire = _fire, Iterations = rounds };
            sim.SetDoors(doors(l)); _arrive.Clear();
            Say($"\n[map, {cell:0.0} m, {rounds} rounds] {name}");
            for (int i = 1; i <= 4800; i++) { sim.Step(LabApp.Dt); if (i % 200 == 0) MapReport(sim, i % 1200 == 0); }
            Say(Arrivals(sim)); _arrive.Clear();
        }

        string Arrivals(RoomSmokeSim sim) => "   smoke at head height (1.65 m, seeing under 10 m) from: " +
            string.Join(", ", Array.ConvertAll(sim.Layout.Zones, z => z.Id.Substring(2) + " " + (_arrive.TryGetValue(z.Id, out float t) ? $"{t:0} s" : "never")));

        void MapReport(RoomSmokeSim sim, bool print)
        {
            var l = sim.Layout; var c = sim.ReadSmoke();
            var sum = new double[256]; var n = new int[256]; var head = new double[256]; var hn = new int[256]; var max = new float[256];
            double mass = 0; int bad = 0, level = Mathf.RoundToInt(1.65f / l.Cell + 0.5f);
            for (int z = 0, i = 0; z < l.Nz; z++) for (int y = 0; y < l.Ny; y++) for (int x = 0; x < l.Nx; x++, i++)
            {
                int r = l.Region[i]; if (float.IsNaN(c[i]) || float.IsInfinity(c[i])) { bad++; continue; }
                mass += c[i]; if (r == 0) { if (c[i] != 0) bad++; continue; }
                sum[r] += c[i]; n[r]++; max[r] = Mathf.Max(max[r], c[i]); if (y == level) { head[r] += c[i]; hn[r]++; }
            }
            foreach (var z in l.Zones) if (3 / (head[z.Region] / hn[z.Region] * RoomSmokeSim.ExtinctionPerMg) < 10 && !_arrive.ContainsKey(z.Id)) _arrive[z.Id] = sim.Time;
            if (!print) return;
            mass *= Math.Pow(l.Cell, 3);
            Say($"  {sim.Time,4:0}s | " + string.Join(" | ", Array.ConvertAll(l.Zones, z => $"{z.Id.Substring(2)} {sum[z.Region] / n[z.Region]:0.#} max {max[z.Region]:0.##}")) +
                $" | kept {100 * mass / sim.InjectedMg:0.0}% | bad {bad} | worst pile-up {sim.WorstPileUp():0.000}/s");
        }

        IEnumerator ZoneTests(LabApp app)
        {
            // made-up smoke with a known answer
            var l = FloorMap.Load(app.map.text, 0.1f, "z_storage_303"); var zs = new ZoneSmoke(l);
            float at10 = 0.3f / RoomSmokeSim.ExtinctionPerMg; int north = Array.FindIndex(l.Zones, z => z.Id == "z_corr_n");
            void Made(string name, Func<float, float> mg, float wantD, float wantY)
            {
                var c = new float[l.Count];
                for (int i = 0; i < c.Length; i++) if (l.Region[i] == l.Zones[north].Region) c[i] = mg((i / l.Nx % l.Ny - 0.5f) * l.Cell);
                zs.Compute(c); float d = zs.Density[north], y = zs.LayerY[north]; bool others = true;
                for (int k = 0; k < l.Zones.Length; k++) if (k != north && zs.Density[k] != 0) others = false;
                bool ok = Mathf.Abs(d - wantD) < 0.02f && Mathf.Abs(y - wantY) < 0.06f && others;
                Say($"{(ok ? "ok  " : "FAIL")} {name}: density {d:0.00} (want {wantD:0.00}), layer {y:0.00} m (want {wantY:0.00})");
            }
            Made("no smoke", h => 0, 0, 2.6f);
            Made("even smoke, see 10.1 m", h => at10 * 0.99f, 0.30f, 2.6f);
            Made("even smoke, see 9.9 m", h => at10 * 1.01f, 0.30f, 0.3f);
            Made("even smoke, see 1 m", h => at10 * 10, 0.97f, 0.3f);
            Made("thick layer above 1.5 m", h => h > 1.5f ? at10 * 10 : 0, 1 - Mathf.Pow(0.7f, 10 * 1.1f / 2.6f), 1.5f);
            Made("thick layer above 2.4 m", h => h > 2.4f ? at10 * 10 : 0, 1 - Mathf.Pow(0.7f, 10 * 0.2f / 2.6f), 2.4f);
            yield return null;
            foreach (var (cell, skip) in new[] { (0.2f, 120f), (0.1f, 120f), (0.2f, 0f) }) { ZoneRun(app, cell, skip); yield return null; }
            app.bigFire = true; app.ShowMap(true); app.SetDoors(new bool[5]);
            for (int t = 1; t <= 100; t++)
            {
                for (int k = 0; k < 20; k++) app.Sim.Step(LabApp.Dt);
                if (t == 38) app.SetDoors(Array.ConvertAll(app.Sim.Layout.Doors, d => d.Id == "e_303_door"));
                if (t == 70 || t == 100) { yield return new WaitForSeconds(0.7f); yield return Shot($"zones_{t:000}s.png"); }
            }
        }

        /// <summary>Team timetable: 303 opens 38 s after ignition, all other doors shut.</summary>
        void ZoneRun(LabApp app, float cell, float skip)
        {
            var l = FloorMap.Load(app.map.text, cell, "z_storage_303"); var zs = new ZoneSmoke(l);
            using var sim = new RoomSmokeSim(app.shaders, l) { Fire = new FireCurve(app.fireData.text) { Skip = skip } };
            sim.SetDoors(new bool[l.Doors.Length]);
            Say($"\n[zones, {cell:0.0} m] fire from second {skip:0}. density / layer m");
            int n = l.Zones.Length; var last = new float[n]; var jump = new float[n]; var flips = new int[n]; var smoky = new int[n]; var low = new int[n]; double ms = 0;
            var lastD = new float[n]; var jumpD = new float[n];
            for (int k = 0; k < n; k++) last[k] = 2.6f;
            for (int s = 1; s <= 200; s++)
            {
                for (int k = 0; k < 20; k++) sim.Step(LabApp.Dt);
                if (s == 38) sim.SetDoors(Array.ConvertAll(l.Doors, d => d.Id == "e_303_door"));
                var c = sim.ReadSmoke(); var w = Stopwatch.StartNew(); zs.Compute(c); ms += w.Elapsed.TotalMilliseconds;
                for (int k = 0; k < n; k++)
                {
                    float y = zs.LayerY[k], d = zs.Density[k];
                    jump[k] = Mathf.Max(jump[k], Mathf.Abs(y - last[k])); if (y < 1.65f != last[k] < 1.65f) flips[k]++;
                    jumpD[k] = Mathf.Max(jumpD[k], Mathf.Abs(d - lastD[k]));
                    if (d >= 0.3f && smoky[k] == 0) smoky[k] = s; if (y < 1.65f && low[k] == 0) low[k] = s;
                    last[k] = y; lastD[k] = d;
                }
                if (s == 20 || s == 40 || s == 60 || s == 70 || s == 80 || s == 100 || s == 150 || s == 200)
                    Say($"  {s,3} s | " + string.Join(" | ", Array.ConvertAll(new[] { 8, 2, 1, 5, 0 }, k => $"{l.Zones[k].Id.Substring(2)} {zs.Density[k]:0.00}/{zs.LayerY[k]:0.00}")));
            }
            foreach (int k in new[] { 8, 2, 1, 5, 0, 6 })
                Say($"   {l.Zones[k].Id}: density 0.3 at {smoky[k]} s, layer under 1.65 m at {low[k]} s, crossed 1.65 m {flips[k]} times; largest change in 1 s: density {jumpD[k]:0.00}, layer {jump[k]:0.00} m");
            Say($"   two numbers for {n} zones made in {ms / 200:0.0} ms");
        }

        IEnumerator Shot(string file)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_dir, file));
            yield return null; yield return null;
        }

        void Case(SimShaders s, int scale, string name, float seconds, Action<RoomSmokeSim> setup, float at = -1, Action<RoomSmokeSim> then = null)
        {
            var layout = new RoomLayout(scale);
            using var sim = new RoomSmokeSim(s, layout) { Fire = _fire };
            setup(sim);
            Say($"\n[{layout.Cell:0.0} m] {name}");
            int steps = Mathf.RoundToInt(seconds / LabApp.Dt), mid = at < 0 ? -1 : Mathf.RoundToInt(at / LabApp.Dt);
            for (int i = 1; i <= steps; i++)
            {
                sim.Step(LabApp.Dt);
                if (i % 1200 == 0) Report(sim);
                if (i == mid) then(sim);
            }
        }

        void Report(RoomSmokeSim sim)
        {
            var l = sim.Layout; var c = sim.ReadSmoke(); var temp = sim.ReadTemperature(); var vel = sim.ReadVelocity(); float vmax = 0; foreach (var v in vel) vmax = Mathf.Max(vmax, v.magnitude * l.Cell);
            var sum = new double[6]; var n = new int[6]; var max = new float[6];
            var hi = new double[6]; var hn = new int[6]; var lo = new double[6]; var ln = new int[6];
            double mass = 0; int bad = 0; float tmax = 0;
            for (int z = 0, i = 0; z < l.Nz; z++) for (int y = 0; y < l.Ny; y++) for (int x = 0; x < l.Nx; x++, i++)
            {
                if (float.IsNaN(c[i]) || float.IsInfinity(c[i])) { bad++; continue; }
                int r = l.Region[i]; if (r == RoomLayout.Wall) continue;
                mass += c[i]; sum[r] += c[i]; n[r]++; max[r] = Mathf.Max(max[r], c[i]); tmax = Mathf.Max(tmax, temp[i]);
                float height = (y + 0.5f) * l.Cell - RoomLayout.PlanCell;
                if (height > 1.8f) { hi[r] += c[i]; hn[r]++; } else if (height < 1f) { lo[r] += c[i]; ln[r]++; }
            }
            mass *= Math.Pow(l.Cell, 3);
            var line = new StringBuilder($"  {sim.Time,4:0}s | fire {sim.HeatNowKW:0} kW, {sim.ReleasedMJ:0.0} MJ, smoke {sim.InjectedMg / 1000:0.0} g");
            string[] names = { "A", "corr", "B" };
            for (int k = 0; k < 3; k++) { int r = Rooms[k]; line.Append($" | {names[k]} mean {sum[r] / n[r]:0.###} max {max[r]:0.###} top {hi[r] / hn[r]:0.#} low {lo[r] / ln[r]:0.#}"); }
            line.Append($" | smoke kept {100 * mass / sim.InjectedMg:0}% | hottest +{tmax:0} K | fastest {vmax:0.0} m/s | bad cells {bad}");
            Say(line.ToString());
        }

        void Speed(SimShaders s, int scale)
        {
            var layout = new RoomLayout(scale);
            using var sim = new RoomSmokeSim(s, layout);
            for (int i = 0; i < 20; i++) sim.Step(LabApp.Dt);
            var data = sim.ReadSmoke();
            const int steps = 200;
            var w = Stopwatch.StartNew();
            for (int i = 0; i < steps; i++) sim.Step(LabApp.Dt);
            data = sim.ReadSmoke();
            double ms = w.Elapsed.TotalMilliseconds / steps;
            var coarse = new CoarseSmoke(layout);
            w.Restart(); coarse.Compute(data);
            Say($"\nspeed {layout.Cell:0.00} m, {layout.Count} cells: {ms:0.00} ms per step, {LabApp.Dt * 1000 / ms:0.0}x real time; table for phones {coarse.Packed.Length} bytes, made in {w.Elapsed.TotalMilliseconds:0.0} ms");
        }
    }
}
