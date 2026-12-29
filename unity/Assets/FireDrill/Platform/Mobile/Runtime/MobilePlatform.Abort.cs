using System;
using FireDrill.Core;
using FireDrill.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace FireDrill.Platform.Mobile
{
    /// <summary>The one way out (L4 4.4): volume − held abort_hold_s in any state opens the abort confirmation (the run
    /// pauses, I14 AbortConfirm); volume − = stop, volume + = go on. Stopping raises the Abort intent (trainee,
    /// trainee_request, I7) and shows the end screen, as does any run end (Report) or an abort from elsewhere (staff,
    /// tracking or server lost too long). After end.touch_unlock_s a touch or a short volume + leaves for the start menu
    /// (no result or student screens yet).</summary>
    public sealed partial class MobilePlatform
    {
        /// <summary>Start menu scene of the phone build (MobileLauncher.MenuScene).</summary>
        public const int MenuScene = 0;

        private bool _confirming;
        private bool _pausedForConfirm;
        private double _endAt = double.NaN, _alignLostAt = double.NaN;

        /// <summary>The abort confirmation is up.</summary>
        public bool AbortConfirmOpen => _confirming;
        /// <summary>The end screen is up (run ended, aborted, or stopped by the wearer).</summary>
        public bool EndShown => !double.IsNaN(_endAt);
        /// <summary>The end or alignment-lost screen takes a touch (and the end screen a volume +) after
        /// end.touch_unlock_s, so pushing the phone into or out of the case does not leave by accident.</summary>
        public bool EndUnlocked => EndShown && Now - _endAt >= UnlockS;
        private bool AlignLostUnlocked => !double.IsNaN(_alignLostAt) && Now - _alignLostAt >= UnlockS;
        private float UnlockS => _cfg.End?.TouchUnlockS ?? 3f;
        /// <summary>Leaves for the start menu (tests replace it: build scene 0 is not the menu in the editor).</summary>
        public Action GoToMenu { get; set; } = () => SceneManager.LoadScene(MenuScene);
        public int MenuRequests { get; private set; }

        private TrainingLifecycle Lifecycle => Boot != null ? Boot.Lifecycle : null;

        /// <summary>The trainee stops the training (I7). A run on ends; outside a run a start on its way is cancelled.</summary>
        private void RaiseAbort() =>
            Raise(new Intent(IntentKind.Abort, by: AbortBy.Trainee, reason: AbortReason.TraineeRequest));

        /// <summary>Volume − held abort_hold_s (VolumeAbort).</summary>
        private void OnAbortHold()
        {
            if (!_wearable) { RaiseAbort(); return; } // handheld-only build: stop at once
            if (_confirming) { StopFromConfirm(); return; }
            if (EndShown) return;
            _confirming = true;
            _keyUp.Cancel();
            _keyDown.Cancel();
            _pausedForConfirm = Lifecycle != null && Lifecycle.State != FlowState.Aborted;
            if (_pausedForConfirm) Lifecycle.RequestPause(PauseReason.AbortConfirm);
            DiagAbort("open");
            Debug.Log($"[FireDrill] mobile abort confirm open (wear step {WearStep})");
        }

        private void ContinueFromConfirm()
        {
            if (!_confirming) return;
            _confirming = false;
            ReleaseConfirmPause();
            DiagAbort("continue");
            Debug.Log("[FireDrill] mobile abort confirm: go on");
        }

        private void StopFromConfirm()
        {
            if (!_confirming) return;
            _confirming = false;
            ReleaseConfirmPause();
            if (_calibration != null && _calibration.Active) _calibration.End(false); // case lens tuning: not saved
            DiagAbort("stop");
            Debug.Log("[FireDrill] mobile abort confirm: stop");
            RaiseAbort();
            ShowEnd(); // also when there is no run to abort (before a run, walk check, lens tuning)
        }

        private void ReleaseConfirmPause()
        {
            if (!_pausedForConfirm) return;
            _pausedForConfirm = false;
            Lifecycle?.ReleasePause(PauseReason.AbortConfirm);
        }

        internal void ShowEnd()
        {
            if (EndShown) return;
            _endAt = Now;
            if (_confirming) { _confirming = false; ReleaseConfirmPause(); }
            if (_calibration != null && _calibration.Active) _calibration.End(false);
            Debug.Log("[FireDrill] mobile end screen");
            Shell?.OnEnd();
        }

        /// <summary>Every frame: a run end (report) or an abort from elsewhere shows the end screen too; the time a
        /// worn alignment was lost starts the alignment-lost unlock.</summary>
        private void UpdateEnd()
        {
            if (!_wearable) return;
            if (_boot == null) _boot = GetComponentInParent<Bootstrap>();
            var state = _boot?.Flow?.State;
            if (!EndShown && (state == FlowState.Report || state == FlowState.Aborted)) ShowEnd();
            bool alignLost = Wearing && WearStep == WearStep.Off && _align.State == AlignmentState.None;
            if (!alignLost) _alignLostAt = double.NaN;
            else if (double.IsNaN(_alignLostAt)) _alignLostAt = Now;
        }

        /// <summary>A touch while worn (UpdateCaseTouch) on the end or alignment-lost screen.</summary>
        private bool TouchLeaves()
        {
            if (EndUnlocked) { LeaveToMenu("touch"); return true; }
            if (AlignLostUnlocked && (Shell == null || Shell.AlignLostOpen))
            {
                StopWearing("alignment lost: out of the case for A/B");
                Shell?.OnAlignLostLeft();
                return true;
            }
            return false;
        }

        /// <summary>Short volume + : the end screen leaves once unlocked. False when the key is not the end screen's.</summary>
        private bool EndKey()
        {
            if (!EndShown) return false;
            if (EndUnlocked) LeaveToMenu("volume +");
            return true;
        }

        private void LeaveToMenu(string how)
        {
            if (Shell != null)
            {
                Debug.Log("[FireDrill] mobile end screen left (" + how + ")");
                StopWearing("end");
                Shell.OnEndLeft();
                _endAt = double.NaN;
                return;
            }
            MenuRequests++;
            Debug.Log("[FireDrill] mobile end screen → menu (" + how + ")");
            StopWearing("end: back to the menu");
            GoToMenu?.Invoke();
        }

        private string AbortPrompt() =>
            "훈련을 멈출까요?\n볼륨 − : 멈춤 · 볼륨 + : 계속";

        private string EndPrompt()
        {
            if (Shell != null) return ShellEndPrompt();
            string head = _boot?.Flow?.State == FlowState.Report ? "훈련이 끝났습니다." : "훈련을 멈췄습니다.";
            return EndUnlocked
                ? head + "\n케이스를 벗고 화면을 누르거나 볼륨 + 를 누르면 메뉴로 갑니다."
                : head + "\n제자리에 서 있으세요. 교관이 케이스를 벗깁니다.";
        }

        private void DiagAbort(string result) =>
            Diag?.Write("abort", new { Source = "key", Result = result, Step = FireDrillJson.EnumName(WearStep), Flow = _boot?.Flow?.State.ToString() });
    }
}
