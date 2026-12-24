using System;
using System.Collections.Generic;

namespace FireDrill.Core.Hands
{
    /// <summary>One hand detection (SPEC_MOBILE 6.1: stamped with the camera frame it was seen in).</summary>
    public struct HandFrame
    {
        /// <summary>Capture time of the camera frame (monotonic ns).</summary>
        public long Ns;
        public bool Found;
        /// <summary>21 MediaPipe landmarks: X = share of the image width, Y = share of the image height (top-left).</summary>
        public Vec3[] Landmarks;
        /// <summary>Image height / width, to measure image lengths in width units.</summary>
        public float Aspect;
        /// <summary>Palm centre in building coordinates (wrist, index and pinky knuckles), when depth was valid.</summary>
        public Vec3? Palm;
    }

    /// <summary>An object the hand can act on: visible in the scene, not carried.</summary>
    public struct HandTarget
    {
        public string Id;
        public ObjectKind Kind;
        public Vec3 Pos;
        public HandTarget(string id, ObjectKind kind, Vec3 pos) { Id = id; Kind = kind; Pos = pos; }
    }

    public enum HandActionKind { Grab, Use, TowelOn, TowelOff }

    /// <summary>What the hand did. The platform turns it into an Intent (Grab, Use, TowelToggle).</summary>
    public struct HandAction
    {
        public HandActionKind Kind;
        public string Target;
        public float HoldS;
        public override string ToString() => $"{Kind} {Target} {HoldS:0.00}s";
    }

    /// <summary>What the hand is holding and touching, read from the game each observation.</summary>
    public struct HandContext
    {
        /// <summary>Kind of the item in the hand, or null.</summary>
        public ObjectKind? HandKind;
        public bool TowelOn;
        public IReadOnlyList<HandTarget> Targets;
        /// <summary>A faucet is used after the grab is held this long (runtime.json pc.faucet_hold_s).</summary>
        public float FaucetHoldS;
    }

    /// <summary>Worn hand gestures from SPEC_MOBILE 6 (6.4): grab near an object picks it up or uses it (faucet: keep the
    /// grab for faucet_hold_s), the hand holding the towel at the face puts it on and away from the face takes it off,
    /// and a grab with the extinguisher in hand sprays where the hand points. Times are observation times; a gap longer
    /// than maxGapS or a frame without a hand ends the grab (6.1). Engine-free, tested in EditMode.</summary>
    public sealed class HandInteraction
    {
        // Finger landmarks: (knuckle, tip) for index, middle, ring, pinky. 0 = wrist, 9 = middle knuckle.
        private static readonly int[,] Fingers = { { 5, 8 }, { 9, 12 }, { 13, 16 }, { 17, 20 } };

        private readonly HandInteractionSettings _cfg;
        private readonly long _maxGapNs;
        private long _lastNs = -1;
        private string _holdTarget;
        private long _holdStart;
        private bool _holdFired;
        private bool _grabHadTarget;
        private long _faceSince = -1;   // towel: since when the hand is at the face (or away from it)
        private bool _faceState;

        public HandInteraction(HandInteractionSettings cfg, float maxGapS)
        {
            _cfg = cfg;
            _maxGapNs = (long)(maxGapS * 1e9);
        }

        /// <summary>The hand is closed (with hysteresis).</summary>
        public bool Grabbing { get; private set; }
        /// <summary>Closed with the extinguisher in hand and no object in reach at the start of the grab.</summary>
        public bool Spraying { get; private set; }
        /// <summary>The hand fills the camera close up (at the face).</summary>
        public bool AtFace { get; private set; }
        /// <summary>Faucet being held, and for how long.</summary>
        public string HoldTarget => _holdTarget;
        public float HoldSeconds { get; private set; }

        /// <summary>Forget everything (input disabled, realigned, tracking lost).</summary>
        public void Reset()
        {
            Grabbing = Spraying = AtFace = false;
            _lastNs = -1;
            EndHold();
            _faceSince = -1;
        }

        /// <summary>One observation. Returns the action it completes, if any.</summary>
        public HandAction? Observe(HandFrame f, HandContext ctx)
        {
            bool gap = _lastNs >= 0 && f.Ns - _lastNs > _maxGapNs;
            if (f.Ns <= _lastNs) return null; // stale or repeated frame
            _lastNs = f.Ns;
            if (!f.Found || f.Landmarks == null || f.Landmarks.Length < 21)
            {
                Grabbing = Spraying = AtFace = false;
                EndHold();
                _faceSince = -1;
                return null;
            }
            if (gap) { Grabbing = Spraying = false; EndHold(); _faceSince = -1; }

            bool wasGrabbing = Grabbing;
            Grabbing = wasGrabbing
                ? CurledFingers(f.Landmarks, _cfg.ReleaseCurlRatio) >= _cfg.MinCurledFingers
                : CurledFingers(f.Landmarks, _cfg.GrabCurlRatio) >= _cfg.MinCurledFingers;
            AtFace = Span(f.Landmarks, f.Aspect) >= _cfg.NearFaceSpan;

            var towel = Towel(f, ctx);
            if (towel != null) return towel;

            if (!Grabbing)
            {
                Spraying = false;
                EndHold();
                return null;
            }
            if (!wasGrabbing) return GrabStarted(f, ctx);
            Spraying = !_grabHadTarget && ctx.HandKind == ObjectKind.Extinguisher;
            return HoldFaucet(f, ctx);
        }

        private HandAction? GrabStarted(HandFrame f, HandContext ctx)
        {
            var target = f.Palm.HasValue && !AtFace ? Nearest(f.Palm.Value, ctx.Targets) : null;
            _grabHadTarget = target != null;
            Spraying = target == null && ctx.HandKind == ObjectKind.Extinguisher;
            if (target == null) return null;
            var t = target.Value;
            switch (t.Kind)
            {
                case ObjectKind.Faucet:
                    _holdTarget = t.Id;
                    _holdStart = f.Ns;
                    _holdFired = false;
                    HoldSeconds = 0f;
                    return null;
                case ObjectKind.Alarm:
                case ObjectKind.ElevatorButton:
                    return new HandAction { Kind = HandActionKind.Use, Target = t.Id };
                case ObjectKind.Window:
                    return null;
                default:
                    return new HandAction { Kind = HandActionKind.Grab, Target = t.Id };
            }
        }

        private HandAction? HoldFaucet(HandFrame f, HandContext ctx)
        {
            if (_holdTarget == null || _holdFired) return null;
            if (f.Palm.HasValue)
            {
                bool still = false;
                foreach (var t in ctx.Targets ?? Array.Empty<HandTarget>())
                    if (t.Id == _holdTarget && Vec3.Distance(t.Pos, f.Palm.Value) <= _cfg.GrabRadiusM) still = true;
                if (!still) { EndHold(); return null; }
            }
            HoldSeconds = (f.Ns - _holdStart) / 1e9f;
            if (HoldSeconds + 1e-4f < ctx.FaucetHoldS) return null;
            _holdFired = true;
            return new HandAction { Kind = HandActionKind.Use, Target = _holdTarget, HoldS = HoldSeconds };
        }

        /// <summary>Towel in hand: at the face for towel_hold_s puts it on, visibly away for towel_hold_s takes it off.</summary>
        private HandAction? Towel(HandFrame f, HandContext ctx)
        {
            if (ctx.HandKind != ObjectKind.Towel) { _faceSince = -1; return null; }
            bool want = !ctx.TowelOn; // looking for "at the face" when off, "away" when on
            bool now = want ? AtFace : !AtFace;
            if (!now) { _faceSince = -1; return null; }
            if (_faceSince < 0 || _faceState != want) { _faceSince = f.Ns; _faceState = want; }
            if ((f.Ns - _faceSince) / 1e9f + 1e-4f < _cfg.TowelHoldS) return null;
            _faceSince = -1;
            return new HandAction { Kind = want ? HandActionKind.TowelOn : HandActionKind.TowelOff };
        }

        private void EndHold()
        {
            _holdTarget = null;
            _holdFired = false;
            HoldSeconds = 0f;
            _grabHadTarget = false;
        }

        private HandTarget? Nearest(Vec3 palm, IReadOnlyList<HandTarget> targets)
        {
            HandTarget? best = null;
            float bestD = _cfg.GrabRadiusM;
            if (targets == null) return null;
            foreach (var t in targets)
            {
                float d = Vec3.Distance(t.Pos, palm);
                if (d <= bestD) { bestD = d; best = t; }
            }
            return best;
        }

        /// <summary>Fingers whose (tip to wrist) / (knuckle to wrist) image length ratio is below <paramref name="ratio"/>.</summary>
        public static int CurledFingers(Vec3[] lm, float ratio)
        {
            int n = 0;
            for (int i = 0; i < 4; i++)
            {
                float r = FingerRatio(lm, i);
                if (r >= 0f && r < ratio) n++;
            }
            return n;
        }

        /// <summary>(tip to wrist) / (knuckle to wrist) image length for index, middle, ring and pinky, rounded to 0.001;
        /// −1 when the knuckle sits on the wrist. The diagnostic log keeps these to tune grab_curl_ratio on the phone.</summary>
        public static float[] FingerRatios(Vec3[] lm)
        {
            var r = new float[4];
            for (int i = 0; i < 4; i++) r[i] = (float)Math.Round(FingerRatio(lm, i), 3);
            return r;
        }

        private static float FingerRatio(Vec3[] lm, int finger)
        {
            float knuckle = Len(lm[0], lm[Fingers[finger, 0]]);
            return knuckle <= 1e-6f ? -1f : Len(lm[0], lm[Fingers[finger, 1]]) / knuckle;
        }

        /// <summary>Wrist to middle knuckle in the image, as a share of the image width.</summary>
        public static float Span(Vec3[] lm, float aspect)
        {
            float dx = lm[9].X - lm[0].X, dy = (lm[9].Y - lm[0].Y) * aspect;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }

        private static float Len(Vec3 a, Vec3 b)
        {
            float dx = a.X - b.X, dy = a.Y - b.Y;
            return (float)Math.Sqrt(dx * dx + dy * dy);
        }
    }
}
