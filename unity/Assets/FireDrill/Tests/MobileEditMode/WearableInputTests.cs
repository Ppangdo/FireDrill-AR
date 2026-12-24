using FireDrill.Core;
using FireDrill.Platform.Mobile.Input;
using NUnit.Framework;

namespace FireDrill.Tests.Mobile
{
    /// <summary>Observation-time hold, volume long press and gaze/hand choice selection (SPEC_MOBILE 5.3, 6, 6.1).</summary>
    public sealed class WearableInputTests
    {
        private const long Ms = 1_000_000; // ns

        // ---- ObservedHoldTimer (gaze dwell 1.5 s) -------------------------------

        [Test]
        public void Dwell_fires_once_after_hold_on_observation_time()
        {
            var t = new ObservedHoldTimer(1.5, 0.25);
            string fired = null;
            int count = 0;
            for (long ms = 0; ms <= 3000; ms += 100)
            {
                var r = t.Observe("a", ms * Ms);
                if (r != null) { fired ??= r; count++; Assert.AreEqual(1500, ms, "fires exactly when 1.5 s have been observed"); }
            }
            Assert.AreEqual("a", fired);
            Assert.AreEqual(1, count, "fires once while the target stays");
            Assert.AreEqual(1.0, t.Progress);
        }

        [Test]
        public void Dwell_uses_timestamps_not_frames()
        {
            var t = new ObservedHoldTimer(1.5, 1.0);
            Assert.IsNull(t.Observe("a", 0));
            Assert.IsNull(t.Observe("a", 700 * Ms));
            Assert.AreEqual("a", t.Observe("a", 1500 * Ms), "three observations are enough when 1.5 s passed");

            var u = new ObservedHoldTimer(1.5, 1.0);
            for (int i = 1; i <= 200; i++) Assert.IsNull(u.Observe("a", i * Ms), "200 frames in 0.2 s do not fire");
        }

        [Test]
        public void Dwell_restarts_on_target_change_gap_and_ignores_stale_times()
        {
            var t = new ObservedHoldTimer(1.5, 0.25);
            for (long ms = 0; ms <= 1000; ms += 100) Assert.IsNull(t.Observe("a", ms * Ms));
            for (long ms = 1100; ms < 2600; ms += 100) Assert.IsNull(t.Observe("b", ms * Ms), "looked at another choice at 1100 ms");
            Assert.AreEqual("b", t.Observe("b", 2600 * Ms));

            var g = new ObservedHoldTimer(1.5, 0.25);
            g.Observe("a", 0);
            g.Observe("a", 1000 * Ms);
            Assert.IsNull(g.Observe("a", 1400 * Ms), "0.4 s without observations cancels the hold");
            Assert.AreEqual(0.0, g.HeldS, 1e-9);
            for (long ms = 1500; ms < 2900; ms += 100) Assert.IsNull(g.Observe("a", ms * Ms));
            Assert.AreEqual("a", g.Observe("a", 2900 * Ms), "1.5 s counted again from 1400 ms");

            var s = new ObservedHoldTimer(1.5, 0.25);
            s.Observe("a", 1000 * Ms);
            Assert.IsNull(s.Observe("a", 900 * Ms), "older timestamp ignored");
            Assert.AreEqual(0.0, s.HeldS, 1e-9);
        }

        [Test]
        public void Dwell_rearms_after_looking_away()
        {
            var t = new ObservedHoldTimer(1.5, 0.25);
            long ms = 0;
            for (; ms <= 1500; ms += 100) t.Observe("a", ms * Ms);
            Assert.IsTrue(t.Fired);
            t.Observe(null, (ms += 100) * Ms);
            Assert.IsFalse(t.Fired);
            long start = ms + 100;
            string again = null;
            for (ms = start; ms <= start + 1500; ms += 100) again ??= t.Observe("a", ms * Ms);
            Assert.AreEqual("a", again);
        }

        // ---- LongPressDetector (volume abort) ---------------------------------

        [Test]
        public void Volume_long_press_fires_while_held()
        {
            var d = new LongPressDetector(2.0);
            d.Press(10_000);
            Assert.IsFalse(d.Update(11_999));
            Assert.IsTrue(d.Update(12_000));
            Assert.IsFalse(d.Update(12_500), "only once per press");
            Assert.AreEqual(PressResult.None, d.Release(13_000));
        }

        [Test]
        public void Volume_short_press_and_repeats_do_not_abort()
        {
            var d = new LongPressDetector(2.0);
            d.Press(0);
            d.Press(500); // key repeat must not restart the hold
            Assert.IsFalse(d.Update(1900));
            Assert.AreEqual(PressResult.Short, d.Release(1900));
            Assert.IsFalse(d.Update(5000), "released: no long press later");
            d.Press(6000);
            Assert.IsTrue(d.Update(8000), "repeat at 500 ms did not move the start");
        }

        [Test]
        public void Volume_release_completing_the_hold_counts_as_long()
        {
            var d = new LongPressDetector(2.0);
            d.Press(0);
            Assert.AreEqual(PressResult.Long, d.Release(2100), "frame missed the threshold but the release time shows the hold");
        }

        [Test]
        public void Volume_abort_component_logic_with_fake_keys()
        {
            var keys = new FakeVolumeKeys();
            var up = new LongPressDetector(2.0);
            int fired = 0;
            keys.Push(VolumeKey.Up, true, 100);
            while (keys.TryDequeue(out var e)) { if (e.Pressed) up.Press(e.TimeMs); }
            foreach (long now in new long[] { 1000, 2000, 2099, 2100, 3000 })
                if (up.Update(now)) fired++;
            Assert.AreEqual(1, fired);
        }

        [Test]
        public void Android_event_packing_round_trips()
        {
            long packed = (123456789L << 2) | 2 | 1;
            var e = AndroidVolumeKeys.Decode(packed);
            Assert.AreEqual(VolumeKey.Up, e.Key);
            Assert.IsTrue(e.Pressed);
            Assert.AreEqual(123456789L, e.TimeMs);
            e = AndroidVolumeKeys.Decode(42L << 2);
            Assert.AreEqual(VolumeKey.Down, e.Key);
            Assert.IsFalse(e.Pressed);
        }

        // ---- ChoiceSelector (gaze dwell + short volume +) ----------------------------

        [Test]
        public void Gaze_selects_after_dwell()
        {
            var s = new ChoiceSelector(1.5, 0.25);
            int pick = -1;
            long at = 0;
            for (long ms = 0; ms <= 1500 && pick < 0; ms += 50) { pick = s.Update(1, ms * Ms); at = ms; }
            Assert.AreEqual(1, pick);
            Assert.AreEqual(1500, at);
            Assert.AreEqual(ChoiceSource.Gaze, s.LastSource);
        }

        [Test]
        public void Volume_up_picks_the_gazed_choice_at_once()
        {
            var s = new ChoiceSelector(1.5, 0.25);
            Assert.AreEqual(-1, s.Update(2, 0));
            s.KeyPressed();
            Assert.AreEqual(2, s.Update(2, 50 * Ms));
            Assert.AreEqual(ChoiceSource.Key, s.LastSource);
            Assert.AreEqual(-1, s.Update(2, 100 * Ms), "one press, one pick");
            Assert.AreEqual(0, s.GazeProgress, 1e-9, "the dwell restarts after a pick");
        }

        [Test]
        public void Volume_up_without_a_gazed_choice_does_nothing_and_is_not_kept()
        {
            var s = new ChoiceSelector(1.5, 0.25);
            s.KeyPressed();
            Assert.AreEqual(-1, s.Update(-1, 0), "screen centre on no choice");
            Assert.AreEqual(-1, s.Update(1, 50 * Ms), "the press is not remembered for a later look");
        }

        [Test]
        public void New_choices_reset_the_dwell()
        {
            var s = new ChoiceSelector(1.5, 0.25);
            for (long ms = 0; ms <= 1000; ms += 100) s.Update(0, ms * Ms);
            s.ChoicesChanged();
            for (long ms = 1100; ms < 2600; ms += 100)
                Assert.AreEqual(-1, s.Update(0, ms * Ms), "dwell restarted with the new node at 1100 ms");
            Assert.AreEqual(0, s.Update(0, 2600 * Ms));
        }
    }
}
