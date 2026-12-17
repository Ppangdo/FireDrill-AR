namespace FireDrill.Platform.Mobile.Input
{
    public enum PressResult { None, Short, Long }

    /// <summary>One key's long-press decision on event timestamps (ms, monotonic). Long fires once while the key is
    /// still held, as soon as the hold reaches <see cref="HoldS"/>; releasing before that is a short press. Engine-free
    /// so it is tested in EditMode.</summary>
    public sealed class LongPressDetector
    {
        public double HoldS { get; }
        public bool Down { get; private set; }
        public bool LongFired { get; private set; }
        private long _downMs;

        public LongPressDetector(double holdS) { HoldS = holdS; }

        public double HeldS(long nowMs) => Down ? (nowMs - _downMs) / 1000.0 : 0;

        public void Press(long tMs)
        {
            if (Down) return; // key repeat
            Down = true;
            LongFired = false;
            _downMs = tMs;
        }

        /// <summary>Release at <paramref name="tMs"/>. Returns Short when it was released before the long press
        /// fired, Long when the release itself completes a hold that Update() had not seen yet, else None.</summary>
        public PressResult Release(long tMs)
        {
            if (!Down) return PressResult.None;
            Down = false;
            if (LongFired) return PressResult.None;
            if ((tMs - _downMs) / 1000.0 >= HoldS) { LongFired = true; return PressResult.Long; }
            return PressResult.Short;
        }

        /// <summary>True once when the key has been held for HoldS at <paramref name="nowMs"/>.</summary>
        public bool Update(long nowMs)
        {
            if (!Down || LongFired || HeldS(nowMs) < HoldS) return false;
            LongFired = true;
            return true;
        }

        public void Cancel()
        {
            Down = false;
            LongFired = false;
        }
    }
}
