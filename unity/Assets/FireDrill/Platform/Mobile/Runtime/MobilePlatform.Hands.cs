using UnityEngine;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Hand aim for the extinguisher (SPEC_MOBILE 6: "손이 가리키는 방향(IAimSource). 손을 잃으면 분사 중단").
    /// The hand module (MobileHands, Assembly-CSharp) reports each hand observation with <see cref="SetHandAim"/>; the
    /// spray runs only while that report is fresh, so a lost hand stops it. Without a hand the aim is the screen centre
    /// (handheld touch spray).</summary>
    public sealed partial class MobilePlatform : FireDrill.Runtime.IAimSource
    {
        private bool _handSpray;
        private Ray _handAim;
        private double _handAimAt = double.NegativeInfinity;

        /// <summary>Latest hand observation: squeezing with the extinguisher (<paramref name="spray"/>) and where the hand
        /// points (world space).</summary>
        public void SetHandAim(bool spray, Ray aim)
        {
            _handSpray = spray;
            _handAim = aim;
            _handAimAt = Time.realtimeSinceStartupAsDouble;
        }

        /// <summary>No usable hand (lost, input off, not aligned).</summary>
        public void ClearHandAim()
        {
            _handSpray = false;
            _handAimAt = double.NegativeInfinity;
        }

        /// <summary>The last hand report is younger than observation_max_gap_s.</summary>
        public bool HandAimFresh => Time.realtimeSinceStartupAsDouble - _handAimAt <= _input.ObservationMaxGapS;
        public bool HandSprayHeld => _handSpray && HandAimFresh && InputEnabled;

        public bool TryGetAimRay(out Ray ray)
        {
            if (HandAimFresh)
            {
                ray = _handAim;
                return true;
            }
            ray = _camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            return true;
        }
    }
}
