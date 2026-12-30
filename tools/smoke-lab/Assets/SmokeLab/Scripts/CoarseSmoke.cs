using System.Collections.Generic;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>The small table a server could send to a phone: average smoke per 0.8 m block, one byte each.
    /// A block that touches two rooms becomes two entries, so smoke is never averaged through a wall.</summary>
    public sealed class CoarseSmoke
    {
        public struct Entry { public int Region, X, Y, Z; }
        public const int PlanCellsPerBlock = 4;
        public const float FullScaleMg = 1000f; // byte 255; stored as a square root for more detail in thin smoke
        public readonly List<Entry> Entries = new List<Entry>();
        public readonly float[] Mean;
        public readonly byte[] Packed;
        readonly int[] _entryOfCell, _cells;

        public CoarseSmoke(RoomLayout l)
        {
            int n = Mathf.RoundToInt(PlanCellsPerBlock * RoomLayout.PlanCell / l.Cell);
            var index = new Dictionary<(int, int, int, int), int>();
            _entryOfCell = new int[l.Count];
            for (int z = 0, i = 0; z < l.Nz; z++) for (int y = 0; y < l.Ny; y++) for (int x = 0; x < l.Nx; x++, i++)
            {
                int r = l.Region[i];
                if (r == RoomLayout.Wall) { _entryOfCell[i] = -1; continue; }
                var key = (r, x / n, y / n, z / n);
                if (!index.TryGetValue(key, out int e))
                {
                    index[key] = e = Entries.Count;
                    Entries.Add(new Entry { Region = r, X = key.Item2, Y = key.Item3, Z = key.Item4 });
                }
                _entryOfCell[i] = e;
            }
            Mean = new float[Entries.Count]; Packed = new byte[Entries.Count]; _cells = new int[Entries.Count];
            foreach (int e in _entryOfCell) if (e >= 0) _cells[e]++;
        }

        public void Compute(IReadOnlyList<float> smoke)
        {
            System.Array.Clear(Mean, 0, Mean.Length);
            for (int i = 0; i < _entryOfCell.Length; i++) if (_entryOfCell[i] >= 0) Mean[_entryOfCell[i]] += smoke[i];
            for (int e = 0; e < Mean.Length; e++)
            {
                Mean[e] /= _cells[e];
                Packed[e] = (byte)Mathf.RoundToInt(255f * Mathf.Sqrt(Mathf.Clamp01(Mean[e] / FullScaleMg)));
            }
        }

        /// <summary>Average smoke (mg/m3) of one room.</summary>
        public float RegionMean(int region)
        {
            double sum = 0; int n = 0;
            for (int e = 0; e < Mean.Length; e++) if (Entries[e].Region == region) { sum += (double)Mean[e] * _cells[e]; n += _cells[e]; }
            return n == 0 ? 0 : (float)(sum / n);
        }
    }
}
