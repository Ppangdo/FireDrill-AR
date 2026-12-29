using System.Collections.Generic;
using FireDrill.Core;
using FireDrill.Platform.Mobile.Display;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Wearing checks after the A/B alignment (모바일 명세 3장 ④⑤, 7장), in order. Each one is skipped when it
    /// is already done: after a realign only the put-on and the door check come back, after a retry only the put-on.</summary>
    public enum WearStep
    {
        /// <summary>Handheld view, or tracking lost while worn (stop, take the phone out, realign).</summary>
        Off,
        /// <summary>Lens view on, the phone goes into the case. Short VOL+ once it sits on the head.</summary>
        PutOn,
        /// <summary>The wearer fits the lens separation (L4 4.2 step 8): short VOL+/VOL− = wider/narrower, VOL+ held
        /// lens_fit.done_hold_s = looks single.</summary>
        LensFit,
        /// <summary>Stand still: standing_average_s of camera height − the case mount offset (6.2).</summary>
        Standing,
        /// <summary>Door outlines on; a door not used for A/B must match. Short VOL+ = matches (alignment confirmed),
        /// short VOL− = take the phone out and tap A/B again (4.4 step 4, 4.5).</summary>
        DoorCheck,
        /// <summary>Failure scenes, walking rules and how to stop (5.2 item 6). Short VOL+ = the instructor confirms.</summary>
        Briefing,
        Done,
    }

    /// <summary>Head-case mode (mobile_runtime.wearable): the lens composite (5.1), the wearing checks driven by short
    /// volume-key presses because the screen cannot be touched in the case, gaze dialogue choices (dwell or short
    /// volume +), volume + held = spray, worn text hints, and the case mount offset from mobile_lens.json (6.2).
    /// Touches while worn are dropped (v2 L4 4.3).</summary>
    public sealed partial class MobilePlatform : IPlatformTextHints
    {
        /// <summary>Above UiRoot (5) and the report (10).</summary>
        private const int WearPromptSortingOrder = 20;

        private bool _wearable;
        private MobileLensConfig _lensCfg;
        private LensCompositor _lens;
        private LensCalibration _calibration;
        private VolumeKeyHub _hub;
        private VolumeAbort _abort;
        private LongPressDetector _keyUp, _keyDown;
        private bool _briefed;
        private bool _swallowTouch;    // the tap that took the phone out of the case is not a floor or object tap
        private Bootstrap _boot;
        private VisualElement _promptBox;
        private Label _promptText;
        private ChoiceGazeInput _gaze;
        private LensFit _fit;
        private bool _fitted;          // this wearer's lens separation is set (kept until the app restarts, stage 3: per run)
        private double _fitStartT;

        public bool WearableMode => _wearable;
        /// <summary>The lens composite is on: the phone is (about to be) in the case.</summary>
        public bool Wearing => _lens != null && _lens.enabled;
        public WearStep WearStep
        {
            get => _wearStep;
            private set
            {
                if (_wearStep == value) return;
                _wearStep = value;
                DiagWear(value);
                Shell?.OnWearStep(value);
            }
        }
        private WearStep _wearStep;
        /// <summary>A/B accepted, the wearing checks (door check) still to come.</summary>
        public bool AwaitingWearChecks => _wearable && _align.State == AlignmentState.Placed;
        public LensCompositor Lens => _lens;
        public LensCalibration LensTuning => _calibration;
        /// <summary>This wearer's lens separation (null when lens_fit is off).</summary>
        public LensFit LensFitting => _fit;
        /// <summary>Gaze choice input on UiRoot's dialogue choices (null until UiRoot exists, or wearable off).</summary>
        public ChoiceGazeInput Gaze => _gaze;
        /// <summary>Text of the worn prompt box ("" when hidden).</summary>
        public string WearPrompt => _promptText != null && UiPanel.Shown(_promptBox) ? _promptText.text : "";
        public float MountOffsetM => _wearable ? _lensCfg.MountOffsetM : _cfg.Rig.MountOffsetM;

        /// <summary>Worn: button, volume-key and gaze hints. In the hand: touch hints.</summary>
        public IReadOnlyList<List<string>> TextReplace => Wearing ? _cfg.Wearable?.TextReplace : _cfg.Handheld?.TextReplace;

        private void InitWearable(PlatformContext ctx)
        {
            _wearable = _cfg.Wearable != null && _cfg.Wearable.Enabled;
            // PlatformArgs["wearable"] = "on" / "off" overrides the config (tests, a handheld-only demo).
            if (ctx.Args != null && ctx.Args.TryGetValue("wearable", out var arg)) _wearable = arg == "on";
            if (!_wearable) return;
            if (_cfg.Wearable == null) throw new System.InvalidOperationException("wearable mode needs mobile_runtime.wearable");
            _lensCfg = MobileConfigFiles.LoadLens(ctx.Config.Directory);
            _keyUp = new LongPressDetector(_cfg.Wearable.ConfirmPressMaxS);
            _keyDown = new LongPressDetector(_cfg.Wearable.ConfirmPressMaxS);
            _hub.KeyChanged += OnWearKey;
            _hub.Tick += OnWearTick;
            var lf = _cfg.LensFit;
            if (lf != null) _fit = new LensFit(lf.StepMm, lf.MinMm, lf.MaxMm);

            var host = new GameObject("WearPrompt");
            host.transform.SetParent(transform, false);
            var doc = UiPanel.Create(host, _rt.Ui, null, WearPromptSortingOrder, out _);
            var root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            var sheet = Resources.Load<StyleSheet>(UiPanel.ResourceDir + "WearPrompt");
            if (sheet != null) root.styleSheets.Add(sheet);
            _promptBox = new VisualElement { name = "wear-prompt", pickingMode = PickingMode.Ignore };
            _promptBox.AddToClassList("wear-prompt");
            _promptText = new Label { name = "wear-prompt-text", pickingMode = PickingMode.Ignore };
            _promptText.AddToClassList("wear-prompt-text");
            _promptBox.Add(_promptText);
            root.Add(_promptBox);
            UiPanel.Show(_promptBox, false);
            BuildCorner(root);
        }

        // ---- steps ---------------------------------------------------------------------------------------------

        /// <summary>A/B accepted (TryAlign): the instructor puts the phone into the case next.</summary>
        private void Placed()
        {
            if (Wearing) WearStep = WearStep.PutOn;
            Debug.Log($"[FireDrill] mobile alignment #{Alignment} placed: wearing checks next");
            Shell?.OnPlaced();
        }

        /// <summary>Lens view on (instructor's button, before the phone goes into the case). With
        /// <paramref name="tuneLens"/> the lens calibration runs first (volume keys, hold VOL− to save).</summary>
        public void BeginWearing(bool tuneLens = false)
        {
            if (!_wearable || Wearing || _align.State == AlignmentState.None) return;
            if (_lens == null)
            {
                _lens = LensCompositor.Create(_camera, _lensCfg);
                _lens.transform.SetParent(transform, false);
                _calibration = _lens.gameObject.AddComponent<LensCalibration>();
                _calibration.Init(_lens, _hub);
                _calibration.KeysBlocked = () => _confirming || EndShown;
            }
            else _lens.enabled = true;
            _keyUp.Cancel();
            _keyDown.Cancel();
            ResetTouch();
            WearStep = WearStep.PutOn;
            if (tuneLens) _calibration.Begin();
            Debug.Log("[FireDrill] mobile wearing: lens view on" + (tuneLens ? ", lens tuning" : ""));
        }

        /// <summary>Back to the handheld view (the phone is out of the case).</summary>
        public void StopWearing(string why)
        {
            if (!Wearing) return;
            if (_calibration.Active) _calibration.End(false);
            _lens.Grid = false;
            _lens.enabled = false;
            WearStep = WearStep.Off;
            if (_outlines != null && !AwaitingDoorConfirm) _outlines.SetActive(false);
            Debug.Log("[FireDrill] mobile wearing off: " + why);
        }

        /// <summary>Short VOL+ while worn: the current step is confirmed.</summary>
        public void WearConfirm()
        {
            if (_confirming) { ContinueFromConfirm(); return; }
            if (EndKey()) return;
            if (!Wearing || _calibration.Active || !SessionTracking) return;
            switch (WearStep)
            {
                case WearStep.PutOn:
                    NextWearStep();
                    break;
                case WearStep.LensFit:
                    NudgeLensFit(1);
                    break;
                case WearStep.DoorCheck:
                    ConfirmPlacement("door outline matches (worn)");
                    NextWearStep();
                    break;
                case WearStep.Briefing:
                    if (Shell != null && !Shell.BeginTraining()) break; // the run starts here (I14 Begin)
                    _briefed = true;
                    NextWearStep();
                    break;
                case WearStep.Done:
                    if (_gaze != null && _gaze.KeyPressed()) break; // a dialogue choice under the screen centre
                    Mark(); // walk check only (MobilePlatform.Diag.cs)
                    break;
            }
        }

        /// <summary>Short VOL− while worn: narrower lens, or the outline did not match (realign). No step goes back to
        /// the instructor's view: the only way out is volume − held (abort confirmation, L4 4.4).</summary>
        public void WearReject()
        {
            if (_confirming) { StopFromConfirm(); return; }
            if (!Wearing || _calibration.Active || EndShown) return;
            if (WearStep == WearStep.LensFit) { NudgeLensFit(-1); return; }
            if (WearStep == WearStep.DoorCheck)
            {
                if (Shell != null)
                {
                    DiagReject("door outline did not match (worn)");
                    AlignmentLost("문틀 윤곽이 맞지 않았습니다. A와 B를 다시 짚으세요."); // stays worn: "stop, the teacher takes it off"
                    return;
                }
                _align.Invalidate();
                _feedback = "문틀 윤곽이 맞지 않았습니다. A와 B를 다시 짚으세요.";
                DiagReject("door outline did not match (worn)");
                Debug.Log($"[FireDrill] mobile alignment #{Alignment} rejected at the worn door check");
                StopWearing("door outline did not match");
            }
        }

        private void ConfirmPlacement(string why)
        {
            if (!_align.Confirm()) return; // tracking just stopped: the check stays open
            _doorChecked = true;
            if (_outlines != null) _outlines.SetActive(false);
            DiagConfirm(why);
            Debug.Log($"[FireDrill] mobile alignment #{Alignment} confirmed: {why}");
        }

        private void NextWearStep()
        {
            if (_fit != null && !_fitted && WearStep != WearStep.LensFit) BeginLensFit();
            else if (!_standing.Done) WearStep = WearStep.Standing;
            else if (!_space.Aligned || (Shell != null && !_doorChecked)) // every wearer checks: it also catches a slipped map
            {
                if (!_cfg.Alignment.RequireDoorConfirm)
                {
                    ConfirmPlacement("no door check (alignment.require_door_confirm = false)");
                    if (_space.Aligned && (Shell == null || _doorChecked)) { NextWearStep(); return; }
                    _align.Invalidate();
                    WearStep = WearStep.Off;
                }
                else
                {
                    WearStep = WearStep.DoorCheck;
                    _outlines.SetActive(true);
                }
            }
            else if (!_briefed) WearStep = WearStep.Briefing;
            else WearStep = WearStep.Done;
            Debug.Log("[FireDrill] mobile wearing step " + WearStep);
        }

        // ---- lens fit (L4 4.2 step 8) ------------------------------------------------------------------------------

        private void BeginLensFit()
        {
            _caseSeparationMm ??= _lens.Config.LensSeparationMm;
            _fit.Begin(_lens.Config.LensSeparationMm);
            _fitStartT = Now;
            _lens.Apply(_fit.ApplyTo(_lens.Config));
            _lens.Grid = true; // the fitting pattern: one grid per eye, fused when the separation is right
            WearStep = WearStep.LensFit;
        }

        private void NudgeLensFit(int sign)
        {
            if (!_fit.Nudge(sign)) return;
            _lens.Apply(_fit.ApplyTo(_lens.Config));
        }

        /// <summary>Volume + held lens_fit.done_hold_s in LensFit: the pattern looks single (tests call it directly).</summary>
        public void LensFitDone()
        {
            if (!Wearing || WearStep != WearStep.LensFit) return;
            _fitted = true;
            _lens.Grid = false;
            DiagLensFit(_fit.StartMm, _fit.ValueMm, Now - _fitStartT);
            Debug.Log($"[FireDrill] mobile lens fit {_fit.StartMm:0.0} → {_fit.ValueMm:0.0} mm in {Now - _fitStartT:0.0} s");
            NextWearStep();
        }

        private void OnWearTick(long nowMs)
        {
            if (!Wearing || WearStep != WearStep.LensFit || _calibration.Active || !_keyUp.Down) return;
            if (_keyUp.HeldS(nowMs) >= _cfg.LensFit.DoneHoldS) LensFitDone();
        }

        /// <summary>Every tracked frame while worn. Standing: camera height above the placed floor − mount offset.</summary>
        private void UpdateWearing(Pose world)
        {
            if (WearStep != WearStep.Standing || _calibration.Active || _align.State == AlignmentState.None) return;
            var floor = _building.ToBuildingPose(world).position;
            _standing.Add(floor.y - MountOffsetM, Time.unscaledDeltaTime);
            if (!_standing.Done) return;
            Debug.Log($"[FireDrill] mobile standing height {_standing.Height:0.000} m (camera − {MountOffsetM:0.00} m)");
            NextWearStep();
        }

        private void OnWearKey(VolumeKeyEvent e)
        {
            // The confirmation and the end screen take keys in every state, worn or not, lens tuning included.
            bool keysOwned = _confirming || EndShown;
            if (!keysOwned && (!Wearing || _calibration.Active)) { _keyUp.Cancel(); _keyDown.Cancel(); return; }
            var d = e.Key == VolumeKey.Up ? _keyUp : _keyDown;
            if (e.Pressed) { d.Press(e.TimeMs); return; }
            if (d.Release(e.TimeMs) != PressResult.Short) return; // long holds belong to the abort
            if (!keysOwned && e.Key == VolumeKey.Up && ExtinguisherInHand && WearStep == WearStep.Done) return; // sprayed
            if (e.Key == VolumeKey.Up) WearConfirm();
            else WearReject();
        }

        /// <summary>The trainee holds the extinguisher (then volume + is the spray key only, L4 4.3).</summary>
        private bool ExtinguisherInHand => _boot != null && _boot.Items != null && _boot.Items.Inventory.HandKind == "extinguisher";

        /// <summary>Worn, in training: volume + is held down (I13 SprayHeld; Bootstrap sprays only with an
        /// extinguisher in hand).</summary>
        private bool KeySprayHeld => _wearable && Wearing && WearStep == WearStep.Done && InputEnabled && !_confirming &&
                                     !EndShown && _keyUp != null && _keyUp.Down;

        // ---- touch, gaze and the worn prompt ---------------------------------------------------------------------

        /// <summary>Worn, every touch is dropped (L4 4.3): it neither takes the lens view off nor reaches a UI panel
        /// (LensCompositor routes no touch into the UI texture). 12/08: pushing the phone into the case pressed the
        /// screen, which used to mean "out of the case" and switched the lens view off after 1.6–2 s. A touch that
        /// began while worn stays swallowed until it is released, so its release is no floor or object tap either.
        /// The way out of the case is the abort path (volume − held), the end screen, or the alignment-lost screen
        /// (a touch after end.touch_unlock_s, MobilePlatform.Abort.cs).</summary>
        private void UpdateCaseTouch()
        {
            var touch = Touchscreen.current?.primaryTouch;
            if (touch == null) { _swallowTouch = false; return; }
            if (_swallowTouch && !touch.press.isPressed && !touch.press.wasReleasedThisFrame) _swallowTouch = false;
            if (!Wearing || !(touch.press.wasPressedThisFrame || touch.press.isPressed)) return;
            if (touch.press.wasPressedThisFrame && TouchLeaves()) { _swallowTouch = true; return; } // end / align-lost
            if (touch.press.wasPressedThisFrame)
            {
                IgnoredTouches++;
                Debug.Log($"[FireDrill] mobile touch ignored while worn ({IgnoredTouches})");
            }
            _swallowTouch = true;
        }

        /// <summary>Touches dropped while worn (diagnostics, tests).</summary>
        public int IgnoredTouches { get; private set; }

        private void UpdateWearUi()
        {
            if (!_wearable) return;
            if (_boot == null) _boot = GetComponentInParent<Bootstrap>();
            if (_gaze == null && _boot != null && _boot.Ui != null)
            {
                var doc = _boot.Ui.GetComponent<UIDocument>();
                if (doc != null)
                {
                    _gaze = gameObject.AddComponent<ChoiceGazeInput>();
                    _gaze.Init(doc, _camera, _input);
                    _gaze.GazeClock = () => _frameNs ?? (long)(Time.realtimeSinceStartupAsDouble * 1e9);
                    _gaze.Selected += (index, source) => Debug.Log($"[FireDrill] mobile choice {index + 1} by {source}");
                }
            }
            if (_gaze != null) _gaze.InputEnabled = Wearing && InputEnabled && WearStep == WearStep.Done && !_confirming && !EndShown;

            // The confirmation and the end screen show handheld too (the instructor may hold the phone).
            string text = _confirming ? AbortPrompt()
                        : EndShown ? EndPrompt()
                        : !Wearing || _calibration.Active ? ""
                        : !_space.Tracking && _align.State != AlignmentState.None ? HoldStillPrompt
                        : PromptFor(WearStep);
            _promptBox.EnableInClassList("wear-prompt--low", !_confirming && (EndShown || _walkCheck && WearStep == WearStep.Done));
            UiPanel.Show(_promptBox, text.Length > 0);
            if (_promptText.text != text) _promptText.text = text;
            UpdateCorner();
        }

        /// <summary>Tracking lost while worn, alignment kept (L4 4.6): stand still until it comes back.</summary>
        private const string HoldStillPrompt = "멈추세요.\n제자리에 서서 기다리세요. 위치를 다시 찾는 중입니다.";

        private string PromptFor(WearStep step)
        {
            switch (step)
            {
                case WearStep.PutOn:
                    return "케이스를 머리에 쓰고 편하게 서세요.\n다 쓰면 교관이 볼륨 + 를 짧게 누릅니다.";
                case WearStep.LensFit:
                    return "렌즈 간격 맞추기\n격자가 하나로 겹쳐 보이게 맞추세요.\n" +
                           $"볼륨 + 짧게: 넓게 · 볼륨 − 짧게: 좁게 (지금 {_fit.ValueMm:0.0} mm)\n" +
                           $"하나로 보이면 볼륨 + 를 {_cfg.LensFit.DoneHoldS:0.#}초 누르세요.";
                case WearStep.Standing:
                    return $"똑바로 서서 정면을 보세요.\n선 키를 재는 중입니다… {_standing.Progress * 100f:0}%";
                case WearStep.DoorCheck:
                    return "정렬에 쓰지 않은 문 하나를 보세요.\n초록 윤곽이 실제 문틀과 겹치면 교관이 볼륨 + ,\n어긋나면 볼륨 − (케이스를 벗고 A·B 다시 짚기)";
                case WearStep.Briefing:
                    return "훈련 안내\n곧 화재가 나고 화면에 연기가 찹니다. 대응이 늦으면 실패 장면이 나오고 훈련이 끝납니다.\n" +
                           "천천히 걸으세요. 교관이 옆에서 함께 걷습니다.\n" +
                           $"어지럽거나 불편하면 볼륨 − 를 {_input.AbortHoldS:0.#}초 누르세요. 멈출지 묻습니다.\n" +
                           "교관이 확인하면 볼륨 + 를 짧게 누릅니다." +
                           (string.IsNullOrEmpty(Shell?.BriefingNote) ? "" : "\n" + Shell.BriefingNote);
                case WearStep.Done:
                    return _walkCheck ? WalkCheckPrompt() : "";
                case WearStep.Off:
                    return _align.State != AlignmentState.None ? ""
                        : AlignLostUnlocked ? "위치가 어긋났습니다. 제자리에 멈추세요.\n교관이 케이스를 벗기고 화면을 누른 뒤 A·B를 다시 짚습니다."
                        : "위치가 어긋났습니다. 제자리에 멈추세요.\n교관이 케이스를 벗기고 A·B를 다시 짚습니다.";
                default:
                    return "";
            }
        }

        // ---- instructor (handheld) buttons ------------------------------------------------------------------------

        private Rect WearRect => new Rect(10, 110, 230, 64);
        private Rect TuneRect => new Rect(250, 110, 230, 64);
        private Rect RealignRect => new Rect(490, 110, 200, 64);
        private Rect WearAgainRect => new Rect(Screen.width / GuiScale - 250, 170, 240, 60);

        private bool OnWearButton(Vector2 gui)
        {
            if (!_wearable || Wearing) return false;
            if (AwaitingWearChecks) return WearRect.Contains(gui) || TuneRect.Contains(gui) || RealignRect.Contains(gui);
            return _space.Ready && WearAgainRect.Contains(gui);
        }

        /// <summary>After A/B (handheld): wear, tune the lenses and wear, or tap A/B again.</summary>
        private void DrawWearPanel(float w)
        {
            GUI.Box(new Rect(10, 10, w - 20, 90),
                "A·B 정렬 완료. '착용'을 누른 뒤 폰을 천천히 머리 케이스에 넣으세요 (화면은 그대로 두고).\n" +
                "착용 중: 볼륨 + 짧게 = 다음 단계, 볼륨 − 길게 = 멈출지 묻기 (멈추면 메뉴로)");
            if (GUI.Button(WearRect, "착용")) BeginWearing();
            if (GUI.Button(TuneRect, "렌즈 조정 후 착용")) BeginWearing(tuneLens: true);
            if (GUI.Button(RealignRect, "A·B 다시 짚기"))
            {
                _align.Invalidate();
                _feedback = "";
            }
        }

        /// <summary>Aligned but out of the case (after a retry, or the instructor took it off): wear again.</summary>
        private void DrawWearAgainButton()
        {
            if (GUI.Button(WearAgainRect, "다시 착용")) BeginWearing();
        }
    }
}
