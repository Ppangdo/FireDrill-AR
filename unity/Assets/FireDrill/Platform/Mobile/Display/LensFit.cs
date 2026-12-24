using System;
using FireDrill.Core;

namespace FireDrill.Platform.Mobile.Display
{
    /// <summary>Per-student lens separation (L4 4.2 step 8, LensFit). The wearer nudges lens_separation_mm with short
    /// volume presses until the pattern looks single; the value holds for this wearer only and is never saved (U3).
    /// Engine-free so it is tested in EditMode.</summary>
    public sealed class LensFit
    {
        public float StepMm { get; }
        public float MinMm { get; }
        public float MaxMm { get; }
        public float StartMm { get; private set; }
        public float ValueMm { get; private set; }

        public LensFit(float stepMm, float minMm, float maxMm)
        {
            if (stepMm <= 0 || minMm <= 0 || maxMm < minMm) throw new ArgumentException("lens_fit: step > 0, 0 < min <= max");
            StepMm = stepMm;
            MinMm = minMm;
            MaxMm = maxMm;
        }

        /// <summary>Start from the case value (mobile_lens.lens_separation_mm), clamped into the range.</summary>
        public void Begin(float caseMm)
        {
            StartMm = Clamp(caseMm);
            ValueMm = StartMm;
        }

        /// <summary>One short press: +1 wider, -1 narrower. False when already at the limit.</summary>
        public bool Nudge(int sign)
        {
            float next = Clamp((float)Math.Round((ValueMm + sign * StepMm) * 1000f) / 1000f);
            if (next == ValueMm) return false;
            ValueMm = next;
            return true;
        }

        /// <summary>A copy of <paramref name="lens"/> with this wearer's separation.</summary>
        public MobileLensConfig ApplyTo(MobileLensConfig lens)
        {
            var c = lens.Clone();
            c.LensSeparationMm = ValueMm;
            return c;
        }

        private float Clamp(float mm) => Math.Min(MaxMm, Math.Max(MinMm, mm));
    }
}
