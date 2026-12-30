using System;
using UnityEngine;

namespace SmokeLab
{
    [Serializable]
    public sealed class SimShaders
    {
        public ComputeShader transport, source;
    }

    /// <summary>Smoke in a building; walls and doors come from RoomLayout. Order of the steps after Scrawk's solver (MIT);
    /// flow, smoke and heat move through cell faces (FluxTransport.compute). Units: metres and seconds outside, cells/s
    /// inside. Temperature is K above ambient, smoke is mg/m3. Constants marked "assumed" are not measured values.</summary>
    public sealed class RoomSmokeSim : IDisposable
    {
        public float AmbientK = 293f;         // 20 C, like temp.base_c in the team's fire.json
        public FireCurve Fire;               // measured fire; when null the two steady values below are used
        public float HeatTotalW = 143000f, SmokeMgPerS = 250f;
        public float ConvectiveShare = 0.7f; // the rest leaves as radiation; usual value, not from the chair test
        public float HeatNowKW { get; private set; }
        public double ReleasedMJ { get; private set; }
        public float HeatLossS = 90f;        // assumed: walls take the heat away
        public int Iterations = 40;
        public float Omega = 1.8f;
        public float Cs = 0.2f, Shake = 0.2f; // turbulent mixing (Smagorinsky constant) and the push that starts swirls
        const float HeatMix = 2f;             // heat and smoke mix twice as fast as the flow (turbulent Prandtl 0.5)
        int _stepNo;
        public bool SourceOn = true;
        public const float ExtinctionPerMg = 0.0087f; // 8.7 m2/g, the usual value for flaming soot

        public readonly RoomLayout Layout;
        public float Time { get; private set; }
        public double InjectedMg { get; private set; }
        public readonly bool[] DoorOpen;
        public ComputeBuffer Smoke => _smoke[0];
        public ComputeBuffer Heat => _temp[0]; // K above ambient

        readonly SimShaders _s;
        readonly ComputeBuffer[] _face;
        readonly ComputeBuffer[] _smoke, _temp;
        readonly ComputeBuffer _tmp3, _solid, _eddy, _press;
        readonly Vector4 _size;

        public RoomSmokeSim(SimShaders s, RoomLayout layout)
        {
            _s = s; Layout = layout;
            _size = new Vector4(layout.Nx, layout.Ny, layout.Nz, 0);
            _smoke = Pair(1); _temp = Pair(1); _press = Make(1); _face = Pair(3);
            _tmp3 = Make(3); _eddy = Make(1); _solid = Make(1);
            DoorOpen = System.Array.ConvertAll(layout.Doors, d => d.StartsOpen);
            _solid.SetData(layout.Obstacles(DoorOpen));
        }

        ComputeBuffer Make(int floats)
        {
            var b = new ComputeBuffer(Layout.Count, sizeof(float) * floats);
            b.SetData(new float[Layout.Count * floats]);
            return b;
        }
        ComputeBuffer[] Pair(int floats) => new[] { Make(floats), Make(floats) };
        static void Swap(ComputeBuffer[] b) { var t = b[0]; b[0] = b[1]; b[1] = t; }
        void Run(ComputeShader c, int kernel) => c.Dispatch(kernel, Layout.Nx / 8, Layout.Ny / 8, Layout.Nz / 8);

        public void SetDoors(params bool[] open)
        {
            open.CopyTo(DoorOpen, 0);
            _solid.SetData(Layout.Obstacles(DoorOpen));
        }

        /// <summary>Largest leftover pile-up of air in any cell, per second. 0 is perfect. For tests only.</summary>
        public float WorstPileUp()
        {
            Kernel(Divergence, _tmp3);
            var d = new Vector3[Layout.Count]; _tmp3.GetData(d);
            float m = 0; foreach (var v in d) m = Mathf.Max(m, Mathf.Abs(v.x));
            return m;
        }

        public void Step(float dt)
        {
            Transport(_temp, dt, Mathf.Exp(-dt / HeatLossS)); Transport(_smoke, dt, 1f);
            StepFaces(dt);
            Time += dt;
        }

        void Burn(float dt)
        {
            if (SourceOn)
            {
                Vector2 now = Fire?.At(Time) ?? new Vector2(HeatTotalW / 1000f, SmokeMgPerS / 1000f);
                HeatNowKW = now.x;
                Vector3Int lo = Layout.FireLo, hi = Layout.FireHi, size = hi - lo + Vector3Int.one;
                // Heskestad flame height: the heat goes into the whole flame, not only into the object
                float width = Mathf.Sqrt(size.x * size.z * 4 / Mathf.PI) * Layout.Cell;
                float flame = 0.235f * Mathf.Pow(now.x, 0.4f) - 1.02f * width;
                hi.y = Mathf.Max(hi.y, lo.y + Mathf.RoundToInt(flame / Layout.Cell) - 1);
                while (Layout.Region[lo.x + hi.y * Layout.Nx + lo.z * Layout.Nx * Layout.Ny] == RoomLayout.Wall) hi.y--;
                float volume = size.x * (hi.y - lo.y + 1) * size.z * Mathf.Pow(Layout.Cell, 3);
                AddSource(_temp[0], lo, hi, now.x * 1000f * ConvectiveShare / (353f / AmbientK * 1005f * volume) * dt);
                AddSource(_smoke[0], lo, hi, now.y * 1000f / volume * dt);
                InjectedMg += now.y * 1000f * dt; ReleasedMJ += now.x * dt / 1000f;
            }
        }

        /// <summary>Move the flow with itself, lift hot gas, then make it neither pile up nor thin out.</summary>
        void StepFaces(float dt)
        {
            var t = _s.transport;
            t.SetFloat("_DeltaTime", dt); t.SetFloat("_Keep", 1f);
            t.SetFloat("_Lift", 9.81f / Layout.Cell * dt); t.SetFloat("_AmbientK", AmbientK);
            Kernel(AdvectFaces, _face[1]); Swap(_face);
            t.SetFloat("_Cs", Cs); t.SetFloat("_Noise", Shake); t.SetInt("_Step", _stepNo++);
            t.SetBuffer(Eddy, "_Write1f", _eddy); t.SetBuffer(Eddy, "_Face", _face[0]); t.SetBuffer(Eddy, "_Obstacles", _solid);
            Run(t, Eddy);
            t.SetFloat("_DeltaTime", dt / 2); t.SetFloat("_MixMax", 0.15f);
            t.SetBuffer(MixFaces, "_EddyIn", _eddy);
            for (int i = 0; i < 2; i++) { Kernel(MixFaces, _face[1]); Swap(_face); }
            Burn(dt);
            t.SetBuffer(LiftFaces, "_Read1f", _temp[0]);
            Kernel(LiftFaces, _face[1]); Swap(_face);
            Kernel(Divergence, _tmp3);
            t.SetFloat("_Omega", Omega);
            t.SetBuffer(Relax, "_Obstacles", _solid);
            t.SetBuffer(Relax, "_Leftover", _tmp3);
            t.SetBuffer(Relax, "_PressureRW", _press);
            for (int i = 0; i < Iterations * 2; i++) { t.SetInt("_Parity", i & 1); Run(t, Relax); }
            Kernel(ProjectFaces, _face[1]); Swap(_face);
        }

        // order of the #pragma kernel lines in FluxTransport.compute
        const int Divergence = 0, ProjectFaces = 1, Move = 2, AdvectFaces = 3, LiftFaces = 4, Relax = 5, Eddy = 6, MixFaces = 7;

        void Kernel(int k, ComputeBuffer write)
        {
            var t = _s.transport;
            t.SetVector("_Size", _size);
            t.SetBuffer(k, "_Obstacles", _solid);
            t.SetBuffer(k, "_Write3f", write);
            t.SetBuffer(k, "_Face", _face[0]);
            if (k == ProjectFaces) t.SetBuffer(k, "_Pressure", _press);
            Run(t, k);
        }

        /// <summary>Several small steps, because smoke may cross only part of a cell at a time.</summary>
        void Transport(ComputeBuffer[] b, float dt, float keep)
        {
            var t = _s.transport;
            int n = Mathf.Max(2, Mathf.RoundToInt(0.4f / Layout.Cell));
            t.SetVector("_Size", _size);
            t.SetFloat("_DeltaTime", dt / n);
            t.SetFloat("_Keep", Mathf.Pow(keep, 1f / n));
            t.SetBuffer(Move, "_Obstacles", _solid);
            t.SetBuffer(Move, "_Face", _face[0]); t.SetBuffer(Move, "_EddyIn", _eddy);
            t.SetFloat("_Mix", HeatMix); t.SetFloat("_MixMax", 0.06f);
            for (int i = 0; i < n; i++)
            {
                t.SetBuffer(Move, "_Read1f", b[0]);
                t.SetBuffer(Move, "_Write1f", b[1]);
                Run(t, Move); Swap(b);
            }
        }

        /// <summary>Replace the air in a box with fresh air.</summary>
        public void Ventilate(Vector3Int a, Vector3Int b)
        {
            _s.source.SetVector("_Size", _size);
            _s.source.SetInts("_Min", a.x, a.y, a.z, 0); _s.source.SetInts("_Max", b.x, b.y, b.z, 0);
            foreach (var f in new[] { _temp[0], _smoke[0] }) { _s.source.SetBuffer(1, "_Field", f); Run(_s.source, 1); }
        }

        void AddSource(ComputeBuffer field, Vector3Int a, Vector3Int b, float amount)
        {
            _s.source.SetVector("_Size", _size);
            _s.source.SetInts("_Min", a.x, a.y, a.z, 0);
            _s.source.SetInts("_Max", b.x, b.y, b.z, 0);
            _s.source.SetFloat("_Amount", amount);
            _s.source.SetBuffer(0, "_Field", field);
            Run(_s.source, 0);
        }

        /// <summary>Slow: waits for the GPU. For tests only.</summary>
        public float[] ReadSmoke() { var a = new float[Layout.Count]; _smoke[0].GetData(a); return a; }
        public Vector3[] ReadVelocity()
        {
            var a = new Vector3[Layout.Count];
            var f = new Vector3[Layout.Count]; _face[0].GetData(f);
            int sx = 1, sy = Layout.Nx, sz = Layout.Nx * Layout.Ny;
            for (int i = sz; i < a.Length; i++) a[i] = 0.5f * new Vector3(f[i].x + f[i - sx].x, f[i].y + f[i - sy].y, f[i].z + f[i - sz].z);
            return a;
        }
        public float[] ReadTemperature() { var a = new float[Layout.Count]; _temp[0].GetData(a); return a; }

        public void Dispose()
        {
            foreach (var p in new[] { _smoke, _temp, _face }) { p[0].Release(); p[1].Release(); }
            _tmp3.Release(); _eddy.Release(); _press.Release(); _solid.Release();
        }
    }
}
