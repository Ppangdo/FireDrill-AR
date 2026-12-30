using System;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>Temperature per zone: made-up heat with a known answer, then the 303 fire with three ways of averaging.</summary>
    public static class HeatSelfTest
    {
        const string Fire = "z_storage_303";

        public static IEnumerator Run(LabApp app, Action<string> say)
        {
            var l = FloorMap.Load(app.map.text, 0.1f, Fire); var zs = new ZoneSmoke(l);
            int hot = Array.FindIndex(l.Zones, z => z.Id == "z_corr_n");
            void Made(string name, Func<float, float> rise, float want, float from = 0, float to = float.PositiveInfinity)
            {
                var t = new float[l.Count];
                for (int i = 0; i < t.Length; i++) if (l.Region[i] == l.Zones[hot].Region) t[i] = rise((i / l.Nx % l.Ny - 0.5f) * l.Cell);
                zs.TempFromM = from; zs.TempToM = to; zs.ComputeHeat(t, 293f);
                bool others = Enumerable.Range(0, l.Zones.Length).All(k => k == hot || zs.TempC[k] == 20f);
                say($"{(Mathf.Abs(zs.TempC[hot] - want) < 0.1f && others ? "ok  " : "FAIL")} {name}: {zs.TempC[hot]:0.0} C (want {want:0.0}), other zones {(others ? "20 C" : "changed")}");
            }
            Made("no heat", h => 0, 20);
            Made("all air +40", h => 40, 60);
            Made("+130 above 1.3 m (half of 2.6 m)", h => h > 1.3f ? 130 : 0, 85);
            Made("the same, measured 0.8-1.2 m", h => h > 1.3f ? 130 : 0, 20, 0.8f, 1.2f);
            Made("the same, measured 1.5-2.5 m", h => h > 1.3f ? 130 : 0, 150, 1.5f, 2.5f);
            yield return null;
            foreach (var (cell, skip, open) in new[] { (0.2f, 120f, true), (0.1f, 120f, true), (0.2f, 0f, true), (0.2f, 120f, false) }) { Burn(app, cell, skip, open, say); yield return null; }
        }

        static void Burn(LabApp app, float cell, float skip, bool opens, Action<string> say)
        {
            var l = FloorMap.Load(app.map.text, cell, Fire); var zs = new ZoneSmoke(l);
            using var sim = new RoomSmokeSim(app.shaders, l) { Fire = new FireCurve(app.fireData.text) { Skip = skip } };
            sim.SetDoors(new bool[l.Doors.Length]);
            say($"\n[heat, {cell} m] fire from second {skip:0}, 303 {(opens ? "opens at 38 s" : "stays shut")}. C: whole room / smoke side above 1.5 m / handle height 0.8-1.2 m");
            int n = l.Zones.Length, f = Array.FindIndex(l.Zones, z => z.Id == Fire); var first = new int[n, 3]; bool ok = true, hottest = true; float worst = 0, max = 0;
            for (int s = 1; s <= (skip > 0 ? 180 : 240); s++)
            {
                for (int k = 0; k < 20; k++) sim.Step(LabApp.Dt);
                if (s == 38 && opens) sim.SetDoors(Array.ConvertAll(l.Doors, d => d.Id == "e_303_door"));
                if (s % 2 != 0) continue;
                var t = sim.ReadTemperature(); zs.ComputeHeat(t, sim.AmbientK);
                float At(int k, int way) => 20 + (way == 0 ? zs.MeanRise(k, 0, 99) : way == 1 ? zs.MeanRise(k, 1.5f, 99) : zs.MeanRise(k, 0.8f, 1.2f));
                for (int k = 0; k < n; k++)
                {
                    for (int w = 0; w < 3; w++) if (first[k, w] == 0 && At(k, w) >= 60) first[k, w] = s;
                    if (float.IsNaN(zs.TempC[k]) || float.IsInfinity(zs.TempC[k]) || zs.TempC[k] < 19.99f) ok = false;
                    if (k != f && zs.TempC[k] > zs.TempC[f] + 0.01f) hottest = false;
                    max = Mathf.Max(max, zs.TempC[k]);
                }
                // the zones together must hold all the heat : compare with a plain sum over cells
                if (s % 20 == 0)
                {
                    double all = 0, byZone = 0;
                    for (int i = 0; i < t.Length; i++) if (l.Zones.Any(z => z.Region == l.Region[i])) all += t[i];
                    for (int k = 0; k < n; k++) byZone += (double)zs.MeanRise(k, 0, 99) * l.Region.Count(r => r == l.Zones[k].Region);
                    worst = Mathf.Max(worst, (float)Math.Abs(byZone / all - 1));
                }
                if (s == 20 || s == 38 || s == 60 || s == 100 || s == 140 || s == 180 || s == 240)
                    say($"  {s,3} s | " + string.Join(" | ", Enumerable.Range(0, n).Where(k => At(k, 1) > 20.5f).Select(k => $"{l.Zones[k].Id.Substring(2)} {At(k, 0):0}/{At(k, 1):0}/{At(k, 2):0}")));
            }
            say("   first at 60 C (whole / upper / handle): " + string.Join(", ", Enumerable.Range(0, n).Where(k => first[k, 0] + first[k, 1] + first[k, 2] > 0).Select(k => $"{l.Zones[k].Id.Substring(2)} {first[k, 0]}/{first[k, 1]}/{first[k, 2]} s")));
            say($"{(ok ? "ok  " : "FAIL")} every value is a number and not below 20 C   {(hottest ? "ok  " : "FAIL")} the fire room is always the hottest (up to {max:0} C)   {(worst < 1e-3f ? "ok  " : "FAIL")} zones add up to all cells, off by {worst:0.00000}");
        }
    }
}
