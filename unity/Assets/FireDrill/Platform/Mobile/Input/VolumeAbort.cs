using System;
using FireDrill.Core;
using FireDrill.Runtime;
using UnityEngine;

namespace FireDrill.Platform.Mobile.Input
{
    /// <summary>Emergency stop on the phone (SPEC_MOBILE 5.3): either volume key held for abort_hold_s calls
    /// GameFlow.Abort(abort_by). Works in every state. Lens calibration sets <see cref="Suspended"/> while it uses the
    /// keys (calibration happens before a run).</summary>
    public sealed class VolumeAbort : MonoBehaviour
    {
        private VolumeKeyHub _hub;
        private LongPressDetector _up, _down;
        private Func<GameFlow> _flow;
        private string _by;

        public bool Suspended { get; set; }
        public event Action LongPressed;
        public int Fired { get; private set; }

        public void Init(VolumeKeyHub hub, MobileInputConfig cfg)
        {
            _hub = hub;
            _by = cfg.AbortBy;
            _up = new LongPressDetector(cfg.AbortHoldS);
            _down = new LongPressDetector(cfg.AbortHoldS);
            _hub.KeyChanged += OnKey;
            _hub.Tick += OnTick;
        }

        /// <summary>Connect to the run (e.g. () => bootstrap.Flow). Can be called before the flow exists.</summary>
        public void Bind(Func<GameFlow> flow) => _flow = flow;

        private void OnKey(VolumeKeyEvent e)
        {
            var d = e.Key == VolumeKey.Up ? _up : _down;
            if (e.Pressed) d.Press(e.TimeMs);
            else if (d.Release(e.TimeMs) == PressResult.Long) Fire();
        }

        private void OnTick(long nowMs)
        {
            bool up = _up.Update(nowMs), down = _down.Update(nowMs);
            if (up || down) Fire();
        }

        private void Fire()
        {
            if (Suspended || !enabled) return;
            Fired++;
            Debug.Log("[Mobile] volume key long press: abort by " + _by);
            LongPressed?.Invoke();
            _flow?.Invoke()?.Abort(_by);
        }

        private void OnDestroy()
        {
            if (_hub == null) return;
            _hub.KeyChanged -= OnKey;
            _hub.Tick -= OnTick;
        }
    }
}
