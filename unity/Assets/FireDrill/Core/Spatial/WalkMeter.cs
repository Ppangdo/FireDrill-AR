using System;

namespace FireDrill.Core
{
    /// <summary>Distance walked on the floor (SPEC_MOBILE 4.6, 8: the diagnostic log keeps it with every sample and every
    /// measurement point). Horizontal only. Movement less than min_step_m away from the last counted point is head sway
    /// and is not counted until it adds up. A sample further from the previous one than max(max_step_m, max_speed_mps × dt)
    /// is a tracking jump (relocalisation), not a walk: it is not counted, only reported. <see cref="Break"/> after a
    /// tracking loss: the next sample starts over without counting the gap. Plain C#, tested in EditMode.</summary>
    public sealed class WalkMeter
    {
        private readonly float _minStep, _maxStep, _maxSpeed;
        private bool _seeded;
        private Vec2 _anchor;   // last counted point
        private Vec2 _last;     // previous sample
        private double _lastT;

        public WalkMeter(float minStepM, float maxStepM, float maxSpeedMps)
        {
            _minStep = minStepM;
            _maxStep = maxStepM;
            _maxSpeed = maxSpeedMps;
        }

        /// <summary>Metres walked since the meter was made.</summary>
        public double TotalM { get; private set; }
        /// <summary>Samples skipped as tracking jumps.</summary>
        public int Jumps { get; private set; }

        /// <summary>One head (or camera) position at <paramref name="tS"/> seconds. Returns the length of the step when it
        /// was a jump (not counted), else null.</summary>
        public float? Observe(Vec3 pos, double tS)
        {
            var p = new Vec2(pos.X, pos.Z);
            if (!_seeded)
            {
                _seeded = true;
                _anchor = _last = p;
                _lastT = tS;
                return null;
            }
            double dt = Math.Max(0.0, tS - _lastT);
            float step = Vec2.Distance(_last, p);
            _last = p;
            _lastT = tS;
            if (step > Math.Max(_maxStep, _maxSpeed * dt))
            {
                Jumps++;
                _anchor = p;
                return step;
            }
            float d = Vec2.Distance(_anchor, p);
            if (d >= _minStep)
            {
                TotalM += d;
                _anchor = p;
            }
            return null;
        }

        /// <summary>Tracking lost: the next sample re-seeds instead of counting the distance to it.</summary>
        public void Break() => _seeded = false;
    }
}
