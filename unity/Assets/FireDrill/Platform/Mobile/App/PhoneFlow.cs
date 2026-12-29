using System;
using System.Collections.Generic;
using System.Linq;

namespace FireDrill.Platform.Mobile.App
{
    /// <summary>Screens of the phone app after a map was chosen (L4 4.1, 4.2). MapSelect and Download are the start menu
    /// scene (MobileLauncher): another map means another alignment anyway.</summary>
    public enum PhoneState
    {
        // in the instructor's hand
        Menu, Align, Student, Reserve,
        // in the case
        PutOn, LensFit, Standing, DoorCheck, Briefing, Training, End, AlignLost,
        // in the instructor's hand
        Result,
        // walk check and lens tuning (in the case), door positions (in the hand)
        FieldCheck,
    }

    /// <summary>Which screen may follow which (L4 4.2). No Unity, no screens: PhoneShell decides when.</summary>
    public sealed class PhoneFlow
    {
        static readonly Dictionary<PhoneState, PhoneState[]> Allowed = new Dictionary<PhoneState, PhoneState[]>
        {
            [PhoneState.Menu] = new[] { PhoneState.Align, PhoneState.Student, PhoneState.FieldCheck },
            [PhoneState.Align] = new[] { PhoneState.Student, PhoneState.FieldCheck, PhoneState.Menu },
            [PhoneState.Student] = new[] { PhoneState.Reserve, PhoneState.Align, PhoneState.Menu },
            [PhoneState.Reserve] = new[] { PhoneState.PutOn, PhoneState.Student },
            [PhoneState.PutOn] = new[] { PhoneState.LensFit, PhoneState.Standing, PhoneState.End, PhoneState.AlignLost },
            [PhoneState.LensFit] = new[] { PhoneState.Standing, PhoneState.End, PhoneState.AlignLost },
            [PhoneState.Standing] = new[] { PhoneState.DoorCheck, PhoneState.Briefing, PhoneState.End, PhoneState.AlignLost },
            [PhoneState.DoorCheck] = new[] { PhoneState.Briefing, PhoneState.End, PhoneState.AlignLost },
            [PhoneState.Briefing] = new[] { PhoneState.Training, PhoneState.End, PhoneState.AlignLost },
            [PhoneState.Training] = new[] { PhoneState.End },
            [PhoneState.End] = new[] { PhoneState.Result, PhoneState.Student, PhoneState.Align, PhoneState.Menu },
            [PhoneState.AlignLost] = new[] { PhoneState.Align, PhoneState.End },
            [PhoneState.Result] = new[] { PhoneState.Student, PhoneState.Align, PhoneState.Menu },
            [PhoneState.FieldCheck] = new[] { PhoneState.End, PhoneState.AlignLost, PhoneState.Align, PhoneState.Menu },
        };

        public PhoneState State { get; private set; } = PhoneState.Menu;
        public event Action<PhoneState, PhoneState> Changed;

        public static bool CanGo(PhoneState from, PhoneState to) => Allowed[from].Contains(to);

        /// <summary>False, and nothing changes, when that screen cannot follow the present one.</summary>
        public bool Go(PhoneState to)
        {
            if (!CanGo(State, to)) return false;
            var from = State;
            State = to;
            Changed?.Invoke(from, to);
            return true;
        }

        /// <summary>The case is on and RUN_START has not come yet: stopping here gives the reservation back.</summary>
        public bool WornBeforeRun => State >= PhoneState.PutOn && State <= PhoneState.Briefing;

        /// <summary>I12 status.phase; null on screens the instructor's page has no name for.</summary>
        public static string Phase(PhoneState state, bool abortConfirm, bool trackingHold)
        {
            bool worn = state >= PhoneState.PutOn && state <= PhoneState.Training;
            if (worn && abortConfirm) return "abort_confirm";
            if (worn && trackingHold) return "tracking_hold";
            switch (state)
            {
                case PhoneState.Align:
                case PhoneState.AlignLost: return "align";
                case PhoneState.Student:
                case PhoneState.Reserve: return "student";
                case PhoneState.PutOn: return "put_on";
                case PhoneState.LensFit: return "lens_fit";
                case PhoneState.Standing: return "standing";
                case PhoneState.DoorCheck: return "door_check";
                case PhoneState.Briefing: return "briefing";
                case PhoneState.Training: return "training";
                case PhoneState.End: return "end";
                default: return null;
            }
        }
    }
}
