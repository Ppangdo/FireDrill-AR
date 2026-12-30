using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SmokeLab
{
    /// <summary>A measured fire: total heat (kW) and soot (g/s) for every second after ignition.</summary>
    public sealed class FireCurve
    {
        readonly List<Vector2> _rows = new List<Vector2>();
        public float Skip; // start this many seconds into the test
        public int Seconds => _rows.Count - 1;

        public FireCurve(string text)
        {
            foreach (var line in text.Split('\n'))
            {
                if (line.Length < 3 || line[0] == '#') continue;
                var p = line.Split(' ');
                _rows.Add(new Vector2(float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture)));
            }
        }

        /// <summary>x = total heat in kW, y = soot in g/s.</summary>
        public Vector2 At(float t)
        {
            t += Skip;
            if (t < 0 || t >= Seconds) return Vector2.zero;
            int i = (int)t;
            return Vector2.Lerp(_rows[i], _rows[i + 1], t - i);
        }
    }
}
