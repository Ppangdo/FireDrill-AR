using System;

namespace FireDrill.Runtime
{
    /// <summary>A platform that runs its own Calibration (mobile: two-point alignment, then the standing height).
    /// Bootstrap starts the first run when <see cref="CalibrationDone"/> turns true instead of waiting for the start button.</summary>
    public interface IPlatformCalibration
    {
        bool CalibrationDone { get; }
        /// <summary>Participant code for the session the platform starts.</summary>
        string ParticipantCode { get; }
    }

    /// <summary>A platform whose controls are not the PC keys (phone: touch in the hand, hands and gaze in the case).
    /// UiRoot rewrites the on-screen texts with <see cref="TextReplace"/> ([pc phrase, platform phrase] pairs) after
    /// the place-name replacements. Null or empty: PC texts.</summary>
    public interface IPlatformTextHints
    {
        System.Collections.Generic.IReadOnlyList<System.Collections.Generic.List<string>> TextReplace { get; }
    }

    /// <summary>A platform that turns walking through a door into ToggleDoor intents needs the simulated door
    /// state, so that passing an already open door never closes it.</summary>
    public interface IDoorStateConsumer
    {
        Func<string, bool> IsDoorOpen { set; }
    }
}
