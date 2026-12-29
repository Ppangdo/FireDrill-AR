using FireDrill.Platform.Mobile.App;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace FireDrill.Platform.Mobile
{
    /// <summary>What the phone app shell (App/PhoneShell.cs) needs from the platform. PlatformArgs["phone_shell"] = "on"
    /// (a downloaded map, MobileLauncher) turns it on; without it the platform starts one run by itself as before
    /// (demo building, floors registered on the phone, PC-side tests).</summary>
    public sealed partial class MobilePlatform
    {
        private bool _doorChecked;       // this wearer saw the door outline match
        private float? _caseSeparationMm; // the case's lens separation, before the wearer's fit
        private Label _corner;
        private bool _doorErrors;        // door position check: the real frames must be seen
        private bool _pressOnButton;

        /// <summary>The app shell, or null.</summary>
        public PhoneShell Shell { get; private set; }

        private void InitShell(PlatformContext ctx)
        {
            if (ctx.Args == null || !ctx.Args.TryGetValue("phone_shell", out var on) || on != "on") return;
            if (!_wearable) throw new System.InvalidOperationException("the phone app needs mobile_runtime.wearable.enabled");
            Shell = gameObject.AddComponent<PhoneShell>();
            Shell.Init(this, _cfg);
        }

        /// <summary>Touch objects and buttons of the handheld demo; the phone app trains only in the case.</summary>
        private bool TouchControls => _cfg.Handheld.TouchControls && Shell == null;
        private bool AlignmentTouch => Shell == null || Shell.State == PhoneState.Align;

        /// <summary>Without volume keys there is no way to stop (L4 7.1).</summary>
        internal bool VolumeKeysAvailable => _hub != null && _hub.Source != null && _hub.Source.Available;

        /// <summary>Another person puts the case on: every wearing check again (lens separation from the case value,
        /// standing height, door outline, briefing). The A/B alignment stays.</summary>
        internal void NewWearer()
        {
            _fitted = _doorChecked = _briefed = false;
            _standing = new StandingHeightMeter(_cfg.Rig.StandingAverageS, _cfg.Rig.DefaultStandingM);
            if (_caseSeparationMm.HasValue)
            {
                var lens = _lens.Config.Clone();
                lens.LensSeparationMm = _caseSeparationMm.Value;
                _lens.Apply(lens);
                _caseSeparationMm = null;
            }
        }

        /// <summary>A/B must be tapped again.</summary>
        internal void DropAlignment()
        {
            if (_align.State != AlignmentState.None || _align.WaitingForB) AlignmentLost("");
        }

        /// <summary>The touch now on the screen belongs to a button, not to the floor.</summary>
        internal void SwallowTouch() => _swallowTouch = true;

        internal void BeginWalkCheck()
        {
            _walkCheck = true;
            _briefed = true; // no training follows
            _marks = 0;
        }

        internal void EndWalkCheck()
        {
            if (!_walkCheck) return;
            _walkCheck = false;
            _outlines.SetActive(false);
        }

        /// <summary>Door position check, in the hand: no virtual door leaves; the outlines only while a door is chosen,
        /// not while its real corners are aimed at.</summary>
        internal void ShowDoorErrors(bool on, bool outlines)
        {
            _doorErrors = on;
            if (_outlines.activeSelf != (on && outlines)) _outlines.SetActive(on && outlines);
        }

        /// <summary>A touch that began and ended beside the buttons, released in this frame.</summary>
        internal bool TappedBesideButtons()
        {
            var touch = UnityEngine.InputSystem.Touchscreen.current?.primaryTouch;
            if (touch == null) return false;
            if (touch.press.wasPressedThisFrame) _pressOnButton = _swallowTouch || OnButton(touch.position.ReadValue());
            return touch.press.wasReleasedThisFrame && !_pressOnButton && !_swallowTouch && !OnButton(touch.position.ReadValue());
        }

        /// <summary>What the crosshair in the middle of the screen points at.</summary>
        internal Ray Aim => _camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));

        internal Transform BuildingRoot => _building.transform;

        private void BuildCorner(VisualElement root)
        {
            _corner = new Label { name = "wear-corner", pickingMode = PickingMode.Ignore };
            _corner.AddToClassList("wear-corner");
            root.Add(_corner);
            UiPanel.Show(_corner, false);
        }

        private void UpdateCorner()
        {
            string text = Wearing && Shell != null ? Shell.Corner : "";
            UiPanel.Show(_corner, text.Length > 0);
            if (_corner.text != text) _corner.text = text;
        }

        /// <summary>L4 4.5: every run ends with the same words, whatever its result.</summary>
        private string ShellEndPrompt()
        {
            if (_walkCheck || Shell.CheckOn) return EndUnlocked ? "확인을 마쳤습니다.\n케이스를 벗고 화면을 누르면 메뉴로 갑니다." : "확인을 마쳤습니다. 제자리에 서세요.";
            string text = "훈련이 끝났습니다. 제자리에 서세요.";
            if (!Shell.HasResult || Shell.Result == null || Shell.Result.Outcome != Core.Outcome.Escaped && Shell.Result.Outcome != Core.Outcome.Rescued)
                text += "\n선생님이 케이스를 벗겨 줍니다.";
            return EndUnlocked ? text + "\n케이스를 벗고 화면을 누르거나 볼륨 + 를 누르세요." : text;
        }
    }
}
