using System.Collections.Generic;
using FireDrill.Core;
using FireDrill.Core.Hands;
using NUnit.Framework;

namespace FireDrill.Tests
{
    /// <summary>Worn hand gestures (SPEC_MOBILE 6, 6.4) on synthetic MediaPipe landmarks: grab near an object, faucet hold,
    /// extinguisher squeeze, towel at the face, and the observation-time rules (6.1).</summary>
    public class HandInteractionTests
    {
        static readonly HandInteractionSettings Cfg = new HandInteractionSettings
        {
            GrabCurlRatio = 1.1f, ReleaseCurlRatio = 1.3f, MinCurledFingers = 3, GrabRadiusM = 0.4f,
            NearFaceSpan = 0.35f, TowelHoldS = 0.5f,
        };
        const float Aspect = 0.75f;
        const long Ms = 1_000_000;

        /// <summary>A right hand in the image: wrist below, fingers up. Closed = tips folded back towards the palm.
        /// <paramref name="scale"/> grows it about the wrist (3 ≈ at the face).</summary>
        static Vec3[] Hand(bool closed, float scale = 1f)
        {
            var wrist = new Vec3(0.5f, 0.8f, 0f);
            var lm = new Vec3[21];
            for (int i = 0; i < 21; i++) lm[i] = wrist;
            void Set(int i, float x, float y) => lm[i] = new Vec3(wrist.X + (x - wrist.X) * scale, wrist.Y + (y - wrist.Y) * scale, 0f);
            Set(5, 0.45f, 0.60f); Set(9, 0.50f, 0.58f); Set(13, 0.55f, 0.60f); Set(17, 0.60f, 0.62f);
            if (closed) { Set(8, 0.46f, 0.68f); Set(12, 0.50f, 0.67f); Set(16, 0.54f, 0.68f); Set(20, 0.58f, 0.70f); }
            else { Set(8, 0.43f, 0.40f); Set(12, 0.50f, 0.38f); Set(16, 0.57f, 0.40f); Set(20, 0.63f, 0.45f); }
            return lm;
        }

        static HandFrame Frame(long ns, bool closed, Vec3? palm, float scale = 1f) =>
            new HandFrame { Ns = ns, Found = true, Landmarks = Hand(closed, scale), Aspect = Aspect, Palm = palm };

        static HandContext Ctx(ObjectKind? held = null, bool towelOn = false, params HandTarget[] targets) =>
            new HandContext { HandKind = held, TowelOn = towelOn, Targets = new List<HandTarget>(targets), FaucetHoldS = 2f };

        static readonly Vec3 Palm = new Vec3(1f, 1f, 1f);
        static HandInteraction New() => new HandInteraction(Cfg, 0.25f);

        [Test]
        public void CurlRatio_TellsOpenFromClosed()
        {
            Assert.AreEqual(0, HandInteraction.CurledFingers(Hand(false), Cfg.GrabCurlRatio));
            Assert.AreEqual(4, HandInteraction.CurledFingers(Hand(true), Cfg.GrabCurlRatio));
            Assert.Less(HandInteraction.Span(Hand(false), Aspect), Cfg.NearFaceSpan, "arm's length");
            Assert.GreaterOrEqual(HandInteraction.Span(Hand(false, 3f), Aspect), Cfg.NearFaceSpan, "close up");

            var open = HandInteraction.FingerRatios(Hand(false));
            var closed = HandInteraction.FingerRatios(Hand(true));
            Assert.AreEqual(4, open.Length);
            for (int i = 0; i < 4; i++)
            {
                Assert.GreaterOrEqual(open[i], Cfg.ReleaseCurlRatio, "open finger " + i);
                Assert.Less(closed[i], Cfg.GrabCurlRatio, "closed finger " + i);
            }
        }

        [Test]
        public void GrabNearAnObject_PicksTheNearestOnce_PerGrab()
        {
            var h = New();
            var ctx = Ctx(null, false, new HandTarget("o_towel_1", ObjectKind.Towel, new Vec3(1.3f, 1f, 1f)),
                          new HandTarget("o_document_1", ObjectKind.Document, new Vec3(1.1f, 1f, 1f)),
                          new HandTarget("o_far", ObjectKind.Phone, new Vec3(1f, 1f, 1.6f)));
            Assert.IsNull(h.Observe(Frame(100 * Ms, false, Palm), ctx));
            var a = h.Observe(Frame(166 * Ms, true, Palm), ctx);
            Assert.AreEqual(HandActionKind.Grab, a.Value.Kind);
            Assert.AreEqual("o_document_1", a.Value.Target, "nearest within grab_radius_m");
            Assert.IsNull(h.Observe(Frame(233 * Ms, true, Palm), ctx), "holding the fist does not grab again");
            Assert.IsNull(h.Observe(Frame(300 * Ms, false, Palm), ctx));
            Assert.AreEqual(HandActionKind.Grab, h.Observe(Frame(366 * Ms, true, Palm), ctx).Value.Kind, "a new grab");
        }

        [Test]
        public void Grab_NeedsAPalmPositionAndAnObjectInReach()
        {
            var h = New();
            var ctx = Ctx(null, false, new HandTarget("o_phone_1", ObjectKind.Phone, new Vec3(1f, 1f, 1.5f)));
            h.Observe(Frame(100 * Ms, false, Palm), ctx);
            Assert.IsNull(h.Observe(Frame(166 * Ms, true, Palm), ctx), "0.5 m away");
            h.Observe(Frame(233 * Ms, false, null), ctx);
            Assert.IsNull(h.Observe(Frame(300 * Ms, true, null), Ctx(null, false, new HandTarget("o_phone_1", ObjectKind.Phone, Palm))),
                          "no depth on the hand: no position, no grab");
        }

        [Test]
        public void AlarmAndElevatorButton_AreUsed()
        {
            var h = New();
            var ctx = Ctx(null, false, new HandTarget("o_alarm_1", ObjectKind.Alarm, Palm));
            h.Observe(Frame(100 * Ms, false, Palm), ctx);
            var a = h.Observe(Frame(166 * Ms, true, Palm), ctx).Value;
            Assert.AreEqual(HandActionKind.Use, a.Kind);
            Assert.AreEqual("o_alarm_1", a.Target);
        }

        [Test]
        public void Faucet_IsUsedAfterTheGrabIsHeldForFaucetHold_AndMovingAwayCancels()
        {
            var h = New();
            var faucet = new HandTarget("o_faucet_1", ObjectKind.Faucet, new Vec3(1.2f, 1f, 1f));
            var ctx = Ctx(ObjectKind.Towel, false, faucet);
            long t = 1000 * Ms;
            h.Observe(Frame(t, false, Palm), ctx);
            HandAction? done = null;
            int i = 0;
            while (done == null && i < 40) // 15 Hz
            {
                i++;
                done = h.Observe(Frame(t + i * 66 * Ms, true, Palm), ctx);
                if (done == null) Assert.AreEqual("o_faucet_1", h.HoldTarget);
            }
            Assert.AreEqual(HandActionKind.Use, done.Value.Kind);
            Assert.GreaterOrEqual(done.Value.HoldS, 2f - 1e-3f);
            Assert.Less(done.Value.HoldS, 2.1f, "fires on the first frame past faucet_hold_s");
            Assert.IsNull(h.Observe(Frame(t + (i + 1) * 66 * Ms, true, Palm), ctx), "once per grab");

            var h2 = New();
            h2.Observe(Frame(t, false, Palm), ctx);
            h2.Observe(Frame(t + 66 * Ms, true, Palm), ctx);
            Assert.IsNull(h2.Observe(Frame(t + 132 * Ms, true, new Vec3(2f, 1f, 1f)), ctx));
            Assert.IsNull(h2.HoldTarget, "hand left the faucet");
        }

        [Test]
        public void LostHandOrObservationGap_EndsTheGrab()
        {
            var h = New();
            var ctx = Ctx(ObjectKind.Extinguisher);
            h.Observe(Frame(100 * Ms, false, Palm), ctx);
            h.Observe(Frame(166 * Ms, true, Palm), ctx);
            Assert.IsTrue(h.Spraying, "squeeze with the extinguisher and nothing in reach");
            h.Observe(new HandFrame { Ns = 233 * Ms, Found = false }, ctx);
            Assert.IsFalse(h.Grabbing);
            Assert.IsFalse(h.Spraying, "hand lost: spray stops");
            Assert.IsNull(h.Observe(Frame(200 * Ms, true, Palm), ctx), "older frame ignored");
            h.Observe(Frame(300 * Ms, true, Palm), ctx);
            Assert.IsTrue(h.Spraying);
            h.Observe(Frame(900 * Ms, false, Palm), ctx);
            Assert.IsFalse(h.Spraying);
        }

        [Test]
        public void Extinguisher_GrabStartedOnAnObjectIsAGrabNotASpray()
        {
            var h = New();
            var ctx = Ctx(ObjectKind.Extinguisher, false, new HandTarget("o_towel_1", ObjectKind.Towel, Palm));
            h.Observe(Frame(100 * Ms, false, Palm), ctx);
            Assert.AreEqual(HandActionKind.Grab, h.Observe(Frame(166 * Ms, true, Palm), ctx).Value.Kind);
            h.Observe(Frame(233 * Ms, true, Palm), ctx);
            Assert.IsFalse(h.Spraying);
        }

        [Test]
        public void Towel_AtTheFaceForTowelHold_PutsItOn_AwayTakesItOff()
        {
            var h = New();
            var off = Ctx(ObjectKind.Towel, false);
            Assert.IsNull(h.Observe(Frame(100 * Ms, true, null, 3f), off));
            Assert.IsTrue(h.AtFace);
            Assert.IsNull(h.Observe(Frame(300 * Ms, true, null, 3f), off));
            Assert.IsNull(h.Observe(Frame(400 * Ms, true, null, 3f), off), "0.3 s: not yet");
            Assert.AreEqual(HandActionKind.TowelOn, h.Observe(Frame(600 * Ms, true, null, 3f), off).Value.Kind);

            var on = Ctx(ObjectKind.Towel, true);
            Assert.IsNull(h.Observe(Frame(700 * Ms, true, null, 3f), on), "still at the face");
            Assert.IsNull(h.Observe(Frame(800 * Ms, true, null), on));
            Assert.IsNull(h.Observe(Frame(1000 * Ms, true, null), on));
            Assert.IsNull(h.Observe(Frame(1200 * Ms, true, null), on));
            Assert.AreEqual(HandActionKind.TowelOff, h.Observe(Frame(1300 * Ms, true, null), on).Value.Kind);

            var h2 = New();
            h2.Observe(Frame(100 * Ms, true, null, 3f), off);
            h2.Observe(Frame(300 * Ms, true, null), off); // away again before towel_hold_s
            h2.Observe(Frame(500 * Ms, true, null, 3f), off);
            Assert.IsNull(h2.Observe(Frame(700 * Ms, true, null, 3f), off), "the hold starts over at 0.5 s");
            Assert.IsNull(Ctx().HandKind);
            Assert.IsNull(New().Observe(Frame(100 * Ms, true, null, 3f), Ctx(ObjectKind.Document)), "no towel in hand");
        }
    }
}
