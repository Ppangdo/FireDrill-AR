using FireDrill.Core;

namespace FireDrill.Platform.Mobile.Input
{
    public enum ChoiceSource { Gaze, Hand }

    /// <summary>Decides a dialogue choice from gaze dwell and hand pointing (SPEC_MOBILE 6, decided 11/24): the screen
    /// centre held on a choice for gaze_dwell_s, or a hand press while pointing at a choice. Whichever completes first
    /// (earlier observation time) wins; gaze keeps working when the hand is lost. All times are observation timestamps
    /// (ns). Engine-free so it is tested in EditMode.</summary>
    public sealed class ChoiceSelector
    {
        private readonly ObservedHoldTimer _gaze;
        private readonly double _handMaxAgeS;
        private bool _handWasPressed;
        private long _lastHandNs = long.MinValue;
        private int _version;

        public ChoiceSelector(double gazeDwellS, double maxGapS, double handMaxAgeS)
        {
            _gaze = new ObservedHoldTimer(gazeDwellS, maxGapS);
            _handMaxAgeS = handMaxAgeS;
        }

        public int GazeIndex => _gaze.Target == null ? -1 : int.Parse(_gaze.Target.Substring(_gaze.Target.IndexOf(':') + 1));
        public double GazeProgress => _gaze.Progress;
        public ChoiceSource LastSource { get; private set; }

        /// <summary>The choices on screen changed (new dialogue node): drop any running dwell and wait for the hand to
        /// release before a new press counts.</summary>
        public void ChoicesChanged()
        {
            _version++;
            _gaze.Reset();
        }

        /// <summary>One frame. <paramref name="gazeIndex"/>: choice under the screen centre (-1 none) at
        /// <paramref name="gazeNs"/>. Hand: <paramref name="handValid"/> false when there is no hand result. Returns the
        /// selected index or -1.</summary>
        public int Update(int gazeIndex, long gazeNs, bool handValid, int handIndex, bool handPressed, long handNs)
        {
            string done = _gaze.Observe(gazeIndex < 0 ? null : _version + ":" + gazeIndex, gazeNs);
            int gazePick = done != null ? gazeIndex : -1;

            int handPick = -1;
            bool fresh = handValid && handNs > _lastHandNs && (gazeNs - handNs) / 1e9 <= _handMaxAgeS;
            if (fresh)
            {
                _lastHandNs = handNs;
                if (handPressed && !_handWasPressed && handIndex >= 0) handPick = handIndex;
                _handWasPressed = handPressed;
            }
            else if (!handValid) _handWasPressed = false;

            if (gazePick < 0 && handPick < 0) return -1;
            bool handFirst = handPick >= 0 && (gazePick < 0 || handNs <= gazeNs);
            LastSource = handFirst ? ChoiceSource.Hand : ChoiceSource.Gaze;
            int pick = handFirst ? handPick : gazePick;
            ChoicesChanged();
            if (handPressed) _handWasPressed = true; // a held press must be released before it counts again
            return pick;
        }
    }
}
