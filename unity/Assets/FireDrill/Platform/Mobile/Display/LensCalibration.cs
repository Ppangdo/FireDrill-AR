using System;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Input;
using UnityEngine;

namespace FireDrill.Platform.Mobile.Display
{
    /// <summary>Field tuning of mobile_lens.json while the case model is unknown (SPEC_MOBILE 5.1). Volume keys (worn):
    /// short up/down = +/- one step of the current value, hold up = next value, and after the last value hold up = save
    /// and leave (L4 4.3). Hold down is the abort confirmation (MobilePlatform), which leaves without saving. No touch:
    /// the lens view is on, so the phone may be in the case. Saving writes persistentDataPath/mobile_lens.json, which
    /// MobileConfigFiles.LoadLens prefers next time.</summary>
    public sealed class LensCalibration : MonoBehaviour
    {
        public static readonly string[] Names =
            { "scale", "lens_separation_mm", "horizontal_offset_mm", "vertical_offset_mm", "k1", "k2" };
        /// <summary>What the wearer reads for <see cref="Names"/> (same order).</summary>
        public static readonly string[] Labels =
            { "배율 (scale)", "렌즈 간격 mm", "가로 위치 mm", "세로 위치 mm", "왜곡 k1", "왜곡 k2" };

        private LensCompositor _lens;
        private VolumeKeyHub _hub;
        private LongPressDetector _up, _down;
        private MobileLensConfig _work;
        private GUIStyle _style;

        public bool Active { get; private set; }
        public int Index { get; private set; }
        public string Status { get; private set; } = "";
        public event Action<string> Saved;

        /// <summary>The abort confirmation is up: keys belong to it.</summary>
        public Func<bool> KeysBlocked { get; set; }

        public void Init(LensCompositor lens, VolumeKeyHub hub)
        {
            _lens = lens;
            _hub = hub;
            float hold = lens.Config.Calibration.LongPressS;
            _up = new LongPressDetector(hold);
            _down = new LongPressDetector(hold);
            if (_hub != null)
            {
                _hub.KeyChanged += OnKey;
                _hub.Tick += OnTick;
            }
            if (lens.Config.Calibration.OnStart) Begin();
        }

        public void Begin()
        {
            _work = _lens.Config.Clone();
            Active = true;
            Index = 0;
            _up.Cancel();
            _down.Cancel();
            _lens.Grid = true;
            Status = "";
            Debug.Log("[Mobile] lens calibration begin");
        }

        public void End(bool save)
        {
            if (!Active) return;
            Active = false;
            _lens.Grid = false;
            if (!save) { Debug.Log("[Mobile] lens calibration left without saving"); return; }
            var path = MobileConfigFiles.SaveOverride(MobileConfigFiles.LensFile, _work);
            Status = "saved " + path;
            Debug.Log("[Mobile] lens calibration " + Status + "\n" + FireDrillJson.Serialize(_work));
            Saved?.Invoke(path);
        }

        /// <summary>Forget the saved tuning and go back to the packaged mobile_lens.json.</summary>
        public void ResetToPackaged()
        {
            MobileConfigFiles.DeleteOverride(MobileConfigFiles.LensFile);
            var packaged = MobileConfigFiles.LoadLens(allowOverride: false);
            _lens.Apply(packaged);
            if (Active) _work = packaged.Clone();
        }

        public void Next() => Index = (Index + 1) % Names.Length;

        public void Nudge(int sign)
        {
            var s = _work.Calibration.Steps;
            switch (Index)
            {
                case 0: _work.Scale = Mathf.Max(s.Scale, _work.Scale + sign * s.Scale); break;
                case 1: _work.LensSeparationMm = Mathf.Max(s.LensSeparationMm, _work.LensSeparationMm + sign * s.LensSeparationMm); break;
                case 2: _work.HorizontalOffsetMm += sign * s.HorizontalOffsetMm; break;
                case 3: _work.VerticalOffsetMm += sign * s.VerticalOffsetMm; break;
                case 4: _work.K1 += sign * s.K1; break;
                case 5: _work.K2 += sign * s.K2; break;
            }
            _lens.Apply(_work.Clone());
        }

        public float Value(int i)
        {
            var c = Active ? _work : _lens.Config;
            switch (i)
            {
                case 0: return c.Scale;
                case 1: return c.LensSeparationMm;
                case 2: return c.HorizontalOffsetMm;
                case 3: return c.VerticalOffsetMm;
                case 4: return c.K1;
                default: return c.K2;
            }
        }

        private void OnKey(VolumeKeyEvent e)
        {
            if (!Active) return;
            if (KeysBlocked != null && KeysBlocked()) { _up.Cancel(); _down.Cancel(); return; }
            bool up = e.Key == VolumeKey.Up;
            var d = up ? _up : _down;
            if (e.Pressed) { d.Press(e.TimeMs); return; }
            var r = d.Release(e.TimeMs);
            Debug.Log($"[Mobile] calibration key {e.Key} released at {e.TimeMs} ms: {r} ({Names[Index]})");
            if (r == PressResult.Short) Nudge(up ? 1 : -1);
            else if (r == PressResult.Long) Long(up);
        }

        private void OnTick(long nowMs)
        {
            if (!Active) return;
            if (_up.Update(nowMs)) Long(true);
        }

        /// <summary>Hold up: next value; after the last value, save and leave. Hold down: nothing here (the abort
        /// confirmation answers it).</summary>
        private void Long(bool up)
        {
            if (!up) return;
            if (Index == Names.Length - 1) End(true);
            else Next();
        }

        private void OnGUI()
        {
            if (!Active) return;
            _style ??= new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
            _style.fontSize = Mathf.Max(12, Screen.height / 30);
            _style.normal.textColor = Color.yellow;
            string text = $"{Labels[Index]} = {Value(Index):0.###}\n볼륨 +/− 조정 · 볼륨 + 길게: " + (Index == Names.Length - 1 ? "저장" : "다음 값") + " · 볼륨 − 길게: 멈춤(저장 안 함)";
            var l = _lens.Layout;
            float boxW = Mathf.Max(1, l.SplitX * 0.9f), boxH = Screen.height / 4f;
            foreach (float cx in new[] { l.LeftX, l.RightX }) // GUI y grows downwards
                GUI.Label(new Rect(cx - boxW / 2, Screen.height - l.CenterY - boxH / 2, boxW, boxH), text, _style);
        }

        private void OnDestroy()
        {
            if (_hub == null) return;
            _hub.KeyChanged -= OnKey;
            _hub.Tick -= OnTick;
        }
    }
}
