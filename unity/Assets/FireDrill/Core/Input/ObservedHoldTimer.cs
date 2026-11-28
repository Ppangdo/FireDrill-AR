namespace FireDrill.Core
{
    /// <summary>Hold timer on observation timestamps (SPEC_MOBILE 6.1): a target must be observed continuously for
    /// <see cref="HoldS"/> seconds of observation time, not frames. Out-of-order or repeated timestamps are ignored;
    /// a gap longer than <see cref="MaxGapS"/> (lost observations) restarts the hold. Fires once per target: the target
    /// has to change (or disappear) before it can fire again. Used for gaze dwell and the hand handle check.</summary>
    public sealed class ObservedHoldTimer
    {
        public double HoldS { get; }
        public double MaxGapS { get; }

        /// <summary>Target being held, null when nothing is observed.</summary>
        public string Target { get; private set; }
        public bool Fired { get; private set; }
        public double HeldS => Target == null ? 0 : (_lastNs - _startNs) / 1e9;
        public double Progress => Target == null || Fired ? (Fired ? 1 : 0) : System.Math.Min(1, HeldS / HoldS);

        private long _startNs, _lastNs;
        private bool _any;

        public ObservedHoldTimer(double holdS, double maxGapS)
        {
            HoldS = holdS;
            MaxGapS = maxGapS;
        }

        /// <summary>One observation at <paramref name="timestampNs"/> (monotonic, ns). Returns the target id when its
        /// hold completes with this observation, else null.</summary>
        public string Observe(string target, long timestampNs)
        {
            if (_any && timestampNs <= _lastNs) return null; // stale or reordered
            bool gap = _any && (timestampNs - _lastNs) / 1e9 > MaxGapS;
            _any = true;
            if (target == null) { Clear(timestampNs); return null; }
            if (target != Target || gap)
            {
                if (target != Target) Fired = false;
                Target = target;
                _startNs = timestampNs;
            }
            _lastNs = timestampNs;
            if (Fired || HeldS < HoldS) return null;
            Fired = true;
            return target;
        }

        /// <summary>Forget the current target (e.g. the choices changed). The next observation starts a new hold.</summary>
        public void Reset()
        {
            Target = null;
            Fired = false;
        }

        private void Clear(long timestampNs)
        {
            Target = null;
            Fired = false;
            _lastNs = timestampNs;
        }
    }
}
