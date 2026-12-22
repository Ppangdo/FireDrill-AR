using System;

namespace FireDrill.Runtime
{
    /// <summary>The one door between the platform's intents and the engine modules (v2 L5 4.3). One per engine, so a map
    /// change drops every module by dropping its gate. Every abort takes this way: By and Reason come from the intent
    /// (missing = staff, staff_request).
    /// Package 05 answers aborts only; the source rules and the results of the other intents come with package 07.</summary>
    public sealed class IntentGate : IInteractionSource, IDisposable
    {
        private readonly IInteractionSource _platform;
        private readonly GameFlow _flow;

        /// <summary>Intents for the engine modules (never Abort).</summary>
        public event Action<Intent> IntentRaised;
        /// <summary>I14 IntentHandled.</summary>
        public event Action<Intent, IntentResult> Handled;
        public string FocusedTargetId => _platform.FocusedTargetId;

        public IntentGate(IInteractionSource platform, GameFlow flow)
        {
            _platform = platform;
            _flow = flow;
            _platform.IntentRaised += Raise;
        }

        /// <summary>An intent from the platform, or one the app shell makes (server abort).</summary>
        public void Raise(Intent intent)
        {
            if (intent.Kind != IntentKind.Abort) { IntentRaised?.Invoke(intent); return; }
            float t = _flow.T;
            bool ended = _flow.Abort(intent.By ?? AbortBy.Staff, intent.Reason ?? AbortReason.StaffRequest);
            Handled?.Invoke(intent, ended ? new IntentResult(true, null, t) : new IntentResult(false, "not_training"));
        }

        public void Dispose()
        {
            _platform.IntentRaised -= Raise;
            IntentRaised = null;
        }
    }
}
