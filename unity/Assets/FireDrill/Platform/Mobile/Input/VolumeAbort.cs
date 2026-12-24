using System;
using UnityEngine;

namespace FireDrill.Platform.Mobile.Input
{
    /// <summary>The one way out on the phone (L4 4.3, 4.4): volume − held abort_hold_s raises <see cref="LongPressed"/>
    /// in every state, lens tuning included. Volume + is not an abort key: held, it is the spray key and the lens fit's
    /// "looks single". The listener opens the abort confirmation; nothing here stops the run.</summary>
    public sealed class VolumeAbort : MonoBehaviour
    {
        private VolumeKeyHub _hub;
        private LongPressDetector _down;

        public event Action LongPressed;
        public int Fired { get; private set; }

        public void Init(VolumeKeyHub hub, FireDrill.Core.MobileInputConfig cfg)
        {
            _hub = hub;
            _down = new LongPressDetector(cfg.AbortHoldS);
            _hub.KeyChanged += OnKey;
            _hub.Tick += OnTick;
        }

        private void OnKey(VolumeKeyEvent e)
        {
            if (e.Key != VolumeKey.Down) return;
            if (e.Pressed) _down.Press(e.TimeMs);
            else if (_down.Release(e.TimeMs) == PressResult.Long) Fire();
        }

        private void OnTick(long nowMs)
        {
            if (_down.Update(nowMs)) Fire();
        }

        private void Fire()
        {
            if (!enabled) return;
            Fired++;
            Debug.Log("[Mobile] volume − long press: abort confirmation");
            LongPressed?.Invoke();
        }

        private void OnDestroy()
        {
            if (_hub == null) return;
            _hub.KeyChanged -= OnKey;
            _hub.Tick -= OnTick;
        }
    }
}
