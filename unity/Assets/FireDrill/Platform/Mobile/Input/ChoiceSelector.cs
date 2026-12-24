using FireDrill.Core;

namespace FireDrill.Platform.Mobile.Input
{
    public enum ChoiceSource { Gaze, Key }

    /// <summary>Decides a dialogue choice while worn (v2 L4 4.3): the screen centre held on a choice for gaze_dwell_s,
    /// or a short volume + press while the screen centre is on a choice (picks it at once). Times are observation
    /// timestamps (ns). Engine-free so it is tested in EditMode.</summary>
    public sealed class ChoiceSelector
    {
        private readonly ObservedHoldTimer _gaze;
        private int _version;
        private bool _key;

        public ChoiceSelector(double gazeDwellS, double maxGapS)
        {
            _gaze = new ObservedHoldTimer(gazeDwellS, maxGapS);
        }

        public int GazeIndex => _gaze.Target == null ? -1 : int.Parse(_gaze.Target.Substring(_gaze.Target.IndexOf(':') + 1));
        public double GazeProgress => _gaze.Progress;
        public ChoiceSource LastSource { get; private set; }

        /// <summary>The choices on screen changed (new dialogue node): drop any running dwell.</summary>
        public void ChoicesChanged()
        {
            _version++;
            _gaze.Reset();
        }

        /// <summary>Short volume + : the next <see cref="Update"/> picks the choice under the screen centre, if any.</summary>
        public void KeyPressed() => _key = true;

        /// <summary>One frame. <paramref name="gazeIndex"/>: choice under the screen centre (-1 none) at
        /// <paramref name="gazeNs"/>. Returns the selected index or -1.</summary>
        public int Update(int gazeIndex, long gazeNs)
        {
            bool key = _key;
            _key = false;
            if (key && gazeIndex >= 0)
            {
                LastSource = ChoiceSource.Key;
                ChoicesChanged();
                return gazeIndex;
            }
            string done = _gaze.Observe(gazeIndex < 0 ? null : _version + ":" + gazeIndex, gazeNs);
            if (done == null) return -1;
            LastSource = ChoiceSource.Gaze;
            ChoicesChanged();
            return gazeIndex;
        }
    }
}
