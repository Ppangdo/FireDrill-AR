using System.Text;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>Copy of the full-scale room of Steckler, Quintiere, Rinkinen, NBSIR 82-2520 (1982): 2.8 x 2.8 x 2.18 m,
    /// burner in the middle, one door 1.83 m high. Gives the flow through the door to compare with the measured one.</summary>
    public static class StecklerRoom
    {
        public static RoomLayout Layout(float cell, float doorWidth, out int doorZ, out int doorX0, out int doorW)
        {
            int side = Mathf.RoundToInt(2.8f / cell), height = Mathf.RoundToInt(2.18f / cell), dw = Mathf.RoundToInt(doorWidth / cell);
            int dh = Mathf.RoundToInt(1.83f / cell), nx = 64, ny = 48, nz = 96;
            int x0 = (nx - side) / 2, wallZ = side + 1, d0 = x0 + (side - dw) / 2;
            doorZ = wallZ; doorX0 = d0; doorW = dw;
            var l = new RoomLayout(nx, ny, nz, cell, (x, y, z) =>
            {
                if (x == 0 || y == 0 || z == 0 || x == nx - 1 || y == ny - 1 || z == nz - 1) return RoomLayout.Wall;
                if (z > wallZ) return RoomLayout.Corridor;                   // the hall outside
                bool inX = x >= x0 && x < x0 + side, inY = y <= height;
                if (z == wallZ) return x >= d0 && x < d0 + dw && y <= dh ? RoomLayout.DoorA : RoomLayout.Wall;
                return inX && inY ? RoomLayout.RoomA : RoomLayout.Wall;
            });
            int b = Mathf.Max(2, Mathf.RoundToInt(0.27f / cell)), bx = x0 + (side - b) / 2, bz = 1 + (side - b) / 2;
            l.FireLo = new Vector3Int(bx, 1, bz); l.FireHi = new Vector3Int(bx + b - 1, 1, bz + b - 1);
            return l;
        }

        public static string Run(SimShaders s, string name, float cell, float doorWidth, float kW, float share, float cs, float shake,
            float ambientK, float measuredFlow, float[] measuredHeight, float[] measuredSpeed, float[] measuredTemp)
        {
            var l = Layout(cell, doorWidth, out int dz, out int dx, out int dw);
            using var sim = new RoomSmokeSim(s, l) { AmbientK = ambientK, HeatTotalW = kW * 1000, ConvectiveShare = share, Cs = cs, Shake = shake, HeatLossS = 1e9f };
            sim.SetDoors(true, true);
            const float dt = 0.05f;
            int dh = Mathf.RoundToInt(1.83f / cell);
            float rho = 353f / ambientK, flow = 0, early = 0; int n = 0, ne = 0;
            var v = new float[dh]; var t = new float[dh];
            for (int i = 1; i <= 2400; i++)
            {
                sim.Step(dt);
                sim.Ventilate(new Vector3Int(1, 1, dz + Mathf.RoundToInt(1.5f / cell)), new Vector3Int(l.Nx - 2, l.Ny - 2, l.Nz - 2));
                if (i < 1200 || i % 20 != 0) continue;
                var vel = sim.ReadVelocity(); var temp = sim.ReadTemperature();
                float m = 0;
                // The solver keeps one density, so its flow is mass flow / fresh-air density: hot gas really moves T/T0 faster.
                for (int y = 0; y < dh; y++) for (int x = dx; x < dx + dw; x++)
                {
                    int c = x + (y + 1) * l.Nx + dz * l.Nx * l.Ny;
                    float w = vel[c].z * cell, T = temp[c];
                    if (w > 0) m += rho * w * cell * cell;
                    if (i > 1800 && (x == dx + dw / 2 || x == dx + (dw - 1) / 2)) { float k = dw % 2 == 1 ? 1f : 0.5f; v[y] += w * k * (w > 0 ? (ambientK + T) / ambientK : 1f); t[y] += T * k; }
                }
                if (i > 1800) { flow += m; n++; } else { early += m; ne++; }
            }
            flow /= n; early /= ne;
            float sv = 0, st = 0, top = 0, topM = 0; int nt = 0;
            var rows = new StringBuilder();
            for (int k = 0; k < measuredHeight.Length; k++)
            {
                float p = Mathf.Clamp(measuredHeight[k] / cell - 0.5f, 0, dh - 1.001f); int a = (int)p; float f = p - a;
                float mv = Mathf.Lerp(v[a], v[a + 1], f) / n, mt = Mathf.Lerp(t[a], t[a + 1], f) / n + ambientK - 273.15f;
                sv += (mv - measuredSpeed[k]) * (mv - measuredSpeed[k]); st += (mt - measuredTemp[k]) * (mt - measuredTemp[k]);
                if (measuredHeight[k] > 1.4f) { top += mt; topM += measuredTemp[k]; nt++; }
                if (k % 3 == 0) rows.Append($"\n      {measuredHeight[k]:0.00} m  speed {mv,5:0.00} (measured {measuredSpeed[k],5:0.00})  temp {mt,4:0} C (measured {measuredTemp[k],4:0})");
            }
            return $"\n[real room {name}] heat into air {share:0.00}, Cs {cs:0.00}, shake {shake:0.0}, {cell} m cells, door {dw * cell:0.00} m" +
                $"\n   outflow {flow:0.000} kg/s, measured {measuredFlow:0.000} ({100 * (flow / measuredFlow - 1):+0;-0}%); 60-90 s it was {early:0.000}" +
                $"\n   door speed error {Mathf.Sqrt(sv / measuredHeight.Length):0.00} m/s rms; hot gas at the door {top / nt:0} C, measured {topM / nt:0} C" + rows;
        }
    }
}
