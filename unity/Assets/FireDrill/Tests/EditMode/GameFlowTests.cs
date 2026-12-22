using System;
using System.Collections.Generic;
using System.Linq;
using FireDrill.Core;
using FireDrill.Runtime;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FireDrill.Tests
{
    /// <summary>11장 완료 기준 — GameFlow: an abort ends a run at once from every state of it and logs who and why; a retry is a new run_id; tracking and server losses (v2 L5 4.6, 4.7).</summary>
    public class GameFlowTests
    {
        private sealed class FakeRecorder : IRunRecorder
        {
            public readonly List<(string type, JObject data)> Events = new List<(string, JObject)>();
            public string RunId;
            public bool Open;
            public void BeginRun(string runId) { RunId = runId; Open = true; }
            public void Record(string type, object data = null)
            {
                Assert.IsTrue(Open, "record outside a run: " + type);
                Events.Add((type, data == null ? new JObject() : JObject.FromObject(data)));
            }
            public void EndRun() => Open = false;
            public IEnumerable<string> Types => Events.Select(e => e.type);
        }

        /// <summary>Answers only when told to (server round trip).</summary>
        private sealed class ManualRunIds : IRunIdSource
        {
            public readonly Queue<Action<string>> Pending = new Queue<Action<string>>();
            public void CreateRun(int attempt, Action<string> done) => Pending.Enqueue(done);
            public void Answer(string id) => Pending.Dequeue()(id);
        }

        private Scenario _scenario;
        private RuntimeConfig _rt;
        private FakeRecorder _rec;

        [SetUp]
        public void SetUp()
        {
            _scenario = CoreTestData.Scenario();
            _rt = CoreTestData.Config<RuntimeConfig>("runtime.json");
            _rec = new FakeRecorder();
        }

        private GameFlow Flow(IRunIdSource ids = null) => new GameFlow(_scenario, _rt.Flow, _rec, ids ?? new LocalRunIds());

        private static void Run(GameFlow f, float seconds, float dt = 0.1f)
        {
            for (float t = 0; t < seconds - 1e-4f; t += dt) f.Tick(dt);
        }

        private GameFlow ToState(FlowState target)
        {
            var f = Flow();
            if (target == FlowState.Boot) return f;
            f.BootDone();
            if (target == FlowState.Calibration) return f;
            f.CalibrationDone();
            if (target == FlowState.Tutorial) return f;
            f.TutorialDone();
            if (target == FlowState.PreFire) return f;
            Run(f, _scenario.Fire.FireAtS + 0.05f);
            if (target == FlowState.Fire) return f;
            f.ReachedExit();
            if (target == FlowState.Ending) return f;
            Run(f, _rt.Flow.EndingS + 0.05f);
            Assert.AreEqual(FlowState.Report, f.State);
            return f;
        }

        [Test]
        public void HappyPath_LogsStatesAndRun()
        {
            var f = ToState(FlowState.Fire);
            Assert.AreEqual(FlowState.Fire, f.State);
            Assert.AreEqual(_scenario.Fire.FireAtS, f.FireT.Value, 0.11f);
            f.ReachedExit();
            Assert.AreEqual(FlowState.Ending, f.State);
            Assert.AreEqual(Outcome.Escaped, f.LastOutcome);
            Assert.IsFalse(_rec.Open);
            CollectionAssert.AreEqual(new[] { "RUN_START", "STATE_CHANGE", "STATE_CHANGE", "STATE_CHANGE", "STATE_CHANGE", "RUN_END" }, _rec.Types.ToArray());
            var changes = _rec.Events.Where(e => e.type == "STATE_CHANGE").Select(e => (string)e.data["from"] + ">" + (string)e.data["to"]).ToArray();
            CollectionAssert.AreEqual(new[] { "Calibration>Tutorial", "Tutorial>PreFire", "PreFire>Fire", "Fire>Ending" }, changes);
            Assert.AreEqual(1, (int)_rec.Events[0].data["attempt"]);
            Assert.AreEqual("escaped", (string)_rec.Events.Last().data["outcome"]);
        }

        [Test]
        public void Retry_IsNewRunAtPreFire_WithRetryFireTime()
        {
            var f = ToState(FlowState.Report);
            var first = f.RunId;
            _rec.Events.Clear();
            f.Retry();
            Assert.AreNotEqual(first, f.RunId);
            Assert.AreEqual(2, f.Attempt);
            Assert.AreEqual(FlowState.PreFire, f.State);
            Assert.AreEqual(0f, f.T);
            Assert.AreEqual("Report>PreFire", (string)_rec.Events[1].data["from"] + ">" + (string)_rec.Events[1].data["to"]);
            Run(f, _scenario.Fire.RetryFireAtS.Value - 0.5f);
            Assert.AreEqual(FlowState.PreFire, f.State);
            Run(f, 0.6f);
            Assert.AreEqual(FlowState.Fire, f.State);
        }

        [TestCase(FlowState.Tutorial)]
        [TestCase(FlowState.PreFire)]
        [TestCase(FlowState.Fire)]
        public void Abort_DuringARun_IsImmediate(FlowState state)
        {
            var f = ToState(state);
            Assert.AreEqual(state, f.State);
            int before = _rec.Events.Count;
            Assert.IsTrue(f.Abort(AbortBy.Trainee, AbortReason.TraineeRequest));
            Assert.AreEqual(FlowState.Aborted, f.State, "no tick needed");
            Assert.IsFalse(f.RunActive);
            var added = _rec.Events.Skip(before).ToList();
            CollectionAssert.AreEqual(new[] { "ABORT", "STATE_CHANGE", "RUN_END" }, added.Select(e => e.type).ToArray());
            Assert.AreEqual("trainee", (string)added[0].data["by"]);
            Assert.AreEqual("trainee_request", (string)added[0].data["reason"]);
            Assert.AreEqual("Aborted", (string)added[1].data["to"]);
            Assert.AreEqual("aborted", (string)added[2].data["outcome"]);
            Assert.AreEqual(Outcome.Aborted, f.LastOutcome);
            Assert.IsFalse(f.Abort(AbortBy.Staff, AbortReason.StaffRequest), "idempotent");
            Assert.AreEqual(before + 3, _rec.Events.Count);
            Run(f, 300f, 1f);
            Assert.AreEqual(FlowState.Aborted, f.State);
        }

        [TestCase(FlowState.Boot)]
        [TestCase(FlowState.Calibration)]
        [TestCase(FlowState.Ending)]
        [TestCase(FlowState.Report)]
        public void Abort_OutsideARun_LogsNothingAndStays(FlowState state)
        {
            var f = ToState(state);
            int before = _rec.Events.Count;
            Assert.IsFalse(f.Abort(AbortBy.Staff, AbortReason.StaffRequest));
            Assert.AreEqual(state, f.State);
            Assert.AreEqual(before, _rec.Events.Count);
        }

        [Test]
        public void Timeout_AfterScenarioLimit()
        {
            var f = ToState(FlowState.Fire);
            Run(f, _scenario.TimeoutS - 1f, 0.5f);
            Assert.AreEqual(FlowState.Fire, f.State);
            Run(f, 1.5f, 0.5f);
            Assert.AreEqual(FlowState.Ending, f.State);
            Assert.AreEqual(Outcome.Timeout, f.LastOutcome);
        }

        [Test]
        public void FedOne_Fails_AndExitBeforeFireIsIgnored()
        {
            var f = ToState(FlowState.PreFire);
            f.ReachedExit();
            f.FedReachedOne();
            Assert.AreEqual(FlowState.PreFire, f.State);
            Run(f, _scenario.Fire.FireAtS + 0.05f);
            f.FedReachedOne();
            Assert.AreEqual(Outcome.Failed, f.LastOutcome);
        }

        [TestCase(PauseReason.TrackingHold, PauseReason.AbortConfirm)]
        [TestCase(PauseReason.AbortConfirm, PauseReason.TrackingHold)]
        public void Pause_OnlyLastReleaseResumes(PauseReason first, PauseReason second)
        {
            var flow = ToState(FlowState.PreFire);
            var changes = new System.Collections.Generic.List<bool>();
            flow.PausedChanged += changes.Add;
            flow.SetPaused(first, true);
            flow.SetPaused(second, true);
            flow.SetPaused(first, false);
            flow.SetPaused(first, false);
            float before = flow.T;
            flow.Tick(1);
            Assert.AreEqual(before, flow.T);
            Assert.AreEqual(second, flow.PauseReasons);
            flow.SetPaused(second, false);
            flow.Tick(1);
            Assert.Greater(flow.T, before);
            CollectionAssert.AreEqual(new[] { true, false }, changes);
        }

        [Test]
        public void Abort_ClearsAllPauseReasonsAndIgnoresLateWatchdog()
        {
            var flow = ToState(FlowState.PreFire);
            flow.SetPaused(PauseReason.AbortConfirm, true);
            flow.SetPaused(PauseReason.TrackingHold, true);
            flow.Abort(AbortBy.Staff, AbortReason.StaffRequest);
            flow.SetPaused(PauseReason.ServerDisconnected, true);
            Assert.AreEqual(FlowState.Aborted, flow.State);
            Assert.AreEqual(PauseReason.None, flow.PauseReasons);
        }

        [Test]
        public void Pause_FreezesRunClock()
        {
            var f = ToState(FlowState.PreFire);
            float t = f.T;
            f.SetPaused(PauseReason.AbortConfirm, true);
            Run(f, 100f, 1f);
            Assert.AreEqual(t, f.T);
            Assert.AreEqual(FlowState.PreFire, f.State);
            f.SetPaused(PauseReason.AbortConfirm, false);
            Run(f, 1f);
            Assert.Greater(f.T, t);
        }

        [Test]
        public void ServerRunId_IsAwaited_AndLateAnswerAfterAbortIsIgnored()
        {
            var ids = new ManualRunIds();
            var f = Flow(ids);
            f.BootDone();
            f.CalibrationDone();
            Assert.AreEqual(FlowState.Calibration, f.State);
            Assert.IsTrue(f.StartingRun);
            ids.Answer("server-run-1");
            Assert.AreEqual("server-run-1", f.RunId);
            Assert.AreEqual(FlowState.Tutorial, f.State);

            var g = Flow(ids);
            g.BootDone();
            g.CalibrationDone();
            g.Abort(AbortBy.Staff, AbortReason.StaffRequest);
            ids.Answer("late");
            Assert.AreEqual(FlowState.Calibration, g.State, "outside a run: nothing to abort, the start is cancelled");
            Assert.IsFalse(g.StartingRun);
            Assert.IsNull(g.RunId);
        }

        [Test]
        public void RunStarting_FiresBeforeRunStart()
        {
            var f = Flow();
            var order = new List<string>();
            f.RunStarting += a => order.Add("starting " + a + " " + _rec.Events.Count);
            f.RunStarted += id => order.Add("started " + _rec.Events.Count);
            f.BootDone();
            f.StartAtPreFire();
            CollectionAssert.AreEqual(new[] { "starting 1 0", "started 1" }, order);
            Assert.AreEqual(FlowState.PreFire, f.State);
        }

        // ---- v2: a run from L4 (I14), reset, tracking and server losses (L5 4.5–4.7) ---------------------------

        private sealed class FakeSpace : ISpaceProvider
        {
            public bool Ready { get; set; } = true;
            public UnityEngine.Matrix4x4 BuildingToWorld => UnityEngine.Matrix4x4.identity;
        }

        private static RunContext Context(string runId = "run-1", int attempt = 1) =>
            new RunContext(runId, attempt, "fm_demo_3f", 2, "s_demo_fire", new[] { "e_stair_b" });

        private GameFlow Begun(RunContext ctx = null)
        {
            var f = Flow();
            f.BootDone();
            f.Begin(ctx ?? Context());
            return f;
        }

        [Test]
        public void Begin_GoesStraightToPreFire_AndLogsTheMap()
        {
            var f = Begun(Context("run-7", 2));
            Assert.AreEqual(FlowState.PreFire, f.State);
            Assert.AreEqual("run-7", f.RunId);
            Assert.AreEqual("run-7", _rec.RunId);
            var data = _rec.Events[0].data;
            Assert.AreEqual("RUN_START", _rec.Events[0].type);
            CollectionAssert.AreEquivalent(new[] { "scenario_id", "attempt", "floor_map_id", "floor_map_version", "checkable_edges" },
                                           data.Properties().Select(p => p.Name).ToArray(), "no participant code");
            Assert.AreEqual(2, (int)data["attempt"]);
            Assert.AreEqual("fm_demo_3f", (string)data["floor_map_id"]);
            Assert.AreEqual(2, (int)data["floor_map_version"]);
            CollectionAssert.AreEqual(new[] { "e_stair_b" }, data["checkable_edges"].Select(x => (string)x).ToArray());
            Assert.AreEqual("Calibration>PreFire", (string)_rec.Events[1].data["from"] + ">" + (string)_rec.Events[1].data["to"]);
            // A second attempt burns at fire_at_s like the first: retry_fire_at_s is the PC's.
            Run(f, _scenario.Fire.FireAtS - 0.5f);
            Assert.AreEqual(FlowState.PreFire, f.State);
            Run(f, 0.6f);
            Assert.AreEqual(FlowState.Fire, f.State);
        }

        [Test]
        public void Reset_EndsARunningRunAsStaff_ThenANewRunStarts()
        {
            var f = Begun();
            int resets = 0;
            f.Resetting += () => resets++;
            f.Reset();
            Assert.AreEqual(FlowState.Calibration, f.State);
            Assert.AreEqual(1, resets);
            var abort = _rec.Events.Single(e => e.type == "ABORT").data;
            Assert.AreEqual("staff", (string)abort["by"]);
            Assert.AreEqual("staff_request", (string)abort["reason"]);
            Assert.AreEqual(0f, f.T);
            Assert.IsNull(f.FireT);
            f.Begin(Context("run-2"));
            Assert.AreEqual("run-2", f.RunId);
            Assert.AreEqual(FlowState.PreFire, f.State);
        }

        [Test]
        public void Reset_InsideRunEnded_IsNotOverwrittenByAborted()
        {
            var f = Begun();
            var last = FlowState.Boot;
            f.StateChanged += (from, to) => last = to;
            f.RunEnded += _ => f.Reset();
            f.Abort(AbortBy.Staff, AbortReason.StaffRequest);
            Assert.AreEqual(FlowState.Calibration, f.State);
            Assert.AreEqual(FlowState.Calibration, last);
        }

        private void Watch(GameFlow f, RunWatchdogs w, float seconds, float dt = 0.1f)
        {
            for (float t = 0; t < seconds - 1e-4f; t += dt) { f.Tick(dt); w.Tick(dt); }
        }

        [Test]
        public void TrackingLoss_WithinGrace_HoldsAndGoesOn()
        {
            var f = Begun();
            var space = new FakeSpace();
            var w = new RunWatchdogs(f, space, _rt, true);
            Watch(f, w, 1f);
            space.Ready = false;
            Watch(f, w, 0.1f);
            Assert.AreEqual(PauseReason.TrackingHold, f.PauseReasons);
            float t = f.T;
            Watch(f, w, _rt.Tracking.LostGraceS - 0.3f);
            Assert.AreEqual(t, f.T, "the run clock stands still");
            Assert.AreEqual(FlowState.PreFire, f.State);
            space.Ready = true;
            Watch(f, w, 1f);
            Assert.AreEqual(PauseReason.None, f.PauseReasons);
            Assert.Greater(f.T, t);
            Assert.AreEqual(0f, w.TrackingLostS, "the next loss gets the whole grace again");
        }

        [Test]
        public void TrackingLoss_OverGrace_AbortsAsSystem()
        {
            var f = Begun();
            var space = new FakeSpace { Ready = false };
            var w = new RunWatchdogs(f, space, _rt, true);
            Watch(f, w, _rt.Tracking.LostGraceS + 0.3f);
            Assert.AreEqual(FlowState.Aborted, f.State);
            var abort = _rec.Events.Single(e => e.type == "ABORT").data;
            Assert.AreEqual("system", (string)abort["by"]);
            Assert.AreEqual("tracking_lost", (string)abort["reason"]);
        }

        [Test]
        public void TrackingLoss_OutsideARun_IsNotWatched()
        {
            var f = Flow();
            f.BootDone();
            var w = new RunWatchdogs(f, new FakeSpace { Ready = false }, _rt, true);
            Watch(f, w, _rt.Tracking.LostGraceS * 3f);
            Assert.AreEqual(FlowState.Calibration, f.State);
            Assert.IsFalse(f.Paused);
        }

        [Test]
        public void ServerLoss_DoesNotPause_AndAbortsOnlyAfterTheLimit()
        {
            var f = Begun();
            var w = new RunWatchdogs(f, new FakeSpace(), _rt, true) { NetworkConnected = false };
            float limit = _rt.Network.LostAbortS;
            Watch(f, w, limit - 1f);
            Assert.IsFalse(f.Paused);
            Assert.AreEqual(limit - 1f, f.T, 0.15f, "the run goes on without the server");
            w.NetworkConnected = true;
            Watch(f, w, 0.1f);
            w.NetworkConnected = false;
            Watch(f, w, limit - 1f);
            Assert.IsTrue(f.RunActive, "counted from the latest loss");
            Watch(f, w, 1.5f);
            Assert.AreEqual(FlowState.Aborted, f.State);
            var abort = _rec.Events.Single(e => e.type == "ABORT").data;
            Assert.AreEqual("system", (string)abort["by"]);
            Assert.AreEqual("network", (string)abort["reason"]);
        }

        [Test]
        public void ServerLoss_Offline_IsNotWatched()
        {
            var f = Begun();
            var w = new RunWatchdogs(f, new FakeSpace(), _rt, false) { NetworkConnected = false };
            Watch(f, w, _rt.Network.LostAbortS * 2f, 0.5f);
            Assert.IsTrue(f.RunActive);
        }
    }
}
