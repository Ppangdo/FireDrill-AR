using UnityEngine;

namespace FireDrill.Platform.Mobile.Input
{
    /// <summary>Hand pointing for dialogue choices (SPEC_MOBILE 6, decided 11/24). Implemented by the hand-tracking
    /// adapter (Platform/Mobile/Hands); <see cref="FakeHandPointer"/> stands in for tests.</summary>
    public interface IHandPointer
    {
        /// <summary>Latest hand observation. <paramref name="ray"/> is the index finger pointing ray in world space
        /// (same space as the scene camera), <paramref name="pressed"/> the press gesture, <paramref name="timestampNs"/>
        /// the camera frame capture time the hand was detected in (monotonic ns, same clock as the gaze clock).
        /// false = no hand this frame.</summary>
        bool TryGetPointer(out Ray ray, out bool pressed, out long timestampNs);
    }

    public sealed class FakeHandPointer : IHandPointer
    {
        public bool Visible;
        public Ray Ray;
        public bool Pressed;
        public long TimestampNs;

        public bool TryGetPointer(out Ray ray, out bool pressed, out long timestampNs)
        {
            ray = Ray;
            pressed = Pressed;
            timestampNs = TimestampNs;
            return Visible;
        }
    }
}
