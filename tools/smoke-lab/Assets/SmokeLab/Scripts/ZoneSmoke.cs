using System.Collections.Generic;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>The three numbers per zone of I15: density 0..1 (d), the height of the bottom of the smoke layer in metres
    /// (layer_y) and the air temperature in C (temp_c). The first two rest on one assumption, seeing 10 m.</summary>
    public sealed class ZoneSmoke
    {
        // Assumed: smoke in which you see 10 m (extinction 3/10 per m) counts as density 0.3, the evaluator's smoke_d_min.
        // Density then follows how much light 1.19 m of that smoke stops, so it runs from 0 to 1 without a cut-off.
        public const float SeeM = 10f, DensityThere = 0.3f;
        public const float MinLayerY = 0.3f; // fire.json min_layer_y; the app reads 0 as "no smoke", so never go lower
        // temp_c = mean air temperature between these heights above the floor; the whole room unless set otherwise
        public float TempFromM = 0, TempToM = float.PositiveInfinity;
        public readonly float[] Density, LayerY, SeeAcross, TempC;
        readonly RoomLayout _l;
        readonly int[] _slot, _n, _rows; // cell -> zone * Ny + y
        readonly double[] _sum, _heat;

        public ZoneSmoke(RoomLayout l)
        {
            _l = l; int z = l.Zones.Length;
            Density = new float[z]; LayerY = new float[z]; SeeAcross = new float[z]; TempC = new float[z]; _rows = new int[z];
            _slot = new int[l.Count]; _n = new int[z * l.Ny]; _sum = new double[z * l.Ny]; _heat = new double[z * l.Ny];
            var zoneOf = new int[256]; for (int r = 0; r < 256; r++) zoneOf[r] = -1;
            for (int k = 0; k < z; k++) zoneOf[l.Zones[k].Region] = k;
            for (int i = 0; i < l.Count; i++)
            {
                int k = zoneOf[l.Region[i]], y = i / l.Nx % l.Ny;
                _slot[i] = k < 0 ? -1 : k * l.Ny + y;
                if (k >= 0) { _n[_slot[i]]++; _rows[k] = Mathf.Max(_rows[k], y); }
            }
            var none = new float[l.Count]; Compute(none); ComputeHeat(none, 293f);
        }

        /// <param name="rise">K above ambient, one value per cell</param>
        public void ComputeHeat(float[] rise, float ambientK)
        {
            System.Array.Clear(_heat, 0, _heat.Length);
            for (int i = 0; i < rise.Length; i++) { int s = _slot[i]; if (s >= 0) _heat[s] += rise[i]; }
            for (int k = 0; k < TempC.Length; k++) TempC[k] = ambientK - 273f + MeanRise(k, TempFromM, TempToM);
        }

        /// <summary>Mean rise of the air between two heights in a zone, K.</summary>
        public float MeanRise(int k, float from, float to)
        {
            double sum = 0; int n = 0;
            for (int y = 0; y <= _rows[k]; y++)
            {
                float middle = (y + 0.5f) * _l.Cell - _l.FloorTop; if (middle < from || middle > to) continue;
                sum += _heat[k * _l.Ny + y]; n += _n[k * _l.Ny + y];
            }
            return n == 0 ? 0 : (float)(sum / n);
        }

        public void Compute(IReadOnlyList<float> smoke)
        {
            System.Array.Clear(_sum, 0, _sum.Length);
            if (smoke is float[] a) { for (int i = 0; i < a.Length; i++) { int s = _slot[i]; if (s >= 0) _sum[s] += a[i]; } }
            else for (int i = 0; i < _slot.Length; i++) if (_slot[i] >= 0) _sum[_slot[i]] += smoke[i];
            float limit = 3f / SeeM;
            for (int k = 0; k < Density.Length; k++)
            {
                double all = 0; int n = 0, top = _rows[k], peak = top;
                for (int y = 0; y <= top; y++) { all += _sum[k * _l.Ny + y]; n += _n[k * _l.Ny + y]; if (At(k, y) > At(k, peak)) peak = y; }
                float mean = (float)(all / n) * RoomSmokeSim.ExtinctionPerMg;
                Density[k] = 1 - Mathf.Pow(1 - DensityThere, mean / limit);
                SeeAcross[k] = 3f / Mathf.Max(mean, 1e-4f);
                // from the thickest height go down until you can see 10 m again
                float ceiling = top * _l.Cell + _l.Cell - _l.FloorTop;
                if (At(k, peak) < limit) { LayerY[k] = ceiling; continue; }
                int b = peak; while (b > 0 && _n[k * _l.Ny + b - 1] > 0 && At(k, b - 1) >= limit) b--;
                float height = (b + 0.5f) * _l.Cell - _l.FloorTop;
                if (b > 0 && _n[k * _l.Ny + b - 1] > 0) height -= _l.Cell * (At(k, b) - limit) / (At(k, b) - At(k, b - 1));
                else height = 0;
                LayerY[k] = Mathf.Clamp(height, MinLayerY, ceiling);
            }
        }

        float At(int k, int y) { int s = k * _l.Ny + y; return _n[s] == 0 ? 0 : (float)(_sum[s] / _n[s]) * RoomSmokeSim.ExtinctionPerMg; }
    }
}
