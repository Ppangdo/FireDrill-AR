using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using FireDrill.Platform.Mobile.App;
using FireDrill.Platform.Mobile.Net;
using FireDrill.Runtime;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FireDrill.Tests.Mobile
{
    /// <summary>L4 4.2 (screens), 4.8 (student number), 4.11 (unsent runs, smoke values) without a scene or a server.</summary>
    public class PhoneFlowTests
    {
        static PhoneFlow At(params PhoneState[] path)
        {
            var flow = new PhoneFlow();
            foreach (var s in path) Assert.IsTrue(flow.Go(s), $"{flow.State} -> {s}");
            return flow;
        }

        static readonly PhoneState[] Worn =
            { PhoneState.PutOn, PhoneState.LensFit, PhoneState.Standing, PhoneState.DoorCheck, PhoneState.Briefing };

        [Test]
        public void OneTraining_ThenTheNextStudent_WithoutAligningAgain()
        {
            var flow = At(PhoneState.Align, PhoneState.Student, PhoneState.Reserve);
            foreach (var s in Worn) Assert.IsTrue(flow.Go(s));
            Assert.IsTrue(flow.WornBeforeRun);
            Assert.IsTrue(flow.Go(PhoneState.Training));
            Assert.IsFalse(flow.WornBeforeRun);
            foreach (var s in new[] { PhoneState.End, PhoneState.Result, PhoneState.Student }) Assert.IsTrue(flow.Go(s));
        }

        [Test]
        public void DoorErrors_AreMeasuredAgainstTheMap_AndKeptInOneFilePerAlignment()
        {
            var map = FireDrillJson.Deserialize<FloorMap>(File.ReadAllText(Path.Combine(ConfigSet.DefaultDirectory, "../../../../contracts/examples/floor_map.demo_3f.json")));
            string dir = Path.Combine(Path.GetTempPath(), "field_checks_" + Guid.NewGuid().ToString("N"));
            try
            {
                var now = new DateTime(2026, 12, 29, 23, 30, 0);
                var check = new DoorErrorCheck(map, 1f, 2, "SM-S948N", dir, now);
                Assert.IsNull(check.Next);
                var far = check.Doors.First(e => e.Handle != null && !check.NearAnchor(e));
                check.ChooseNearest(DoorErrorCheck.MapPoint(far, FloorCheckPoint.JambLeft));
                check.Choose(far);
                var asked = new List<FloorCheckPoint>();
                while (check.Next is FloorCheckPoint p)
                {
                    asked.Add(p);
                    if (p == FloorCheckPoint.Handle) { check.Skip(); continue; } // the real door stands open
                    var on = DoorErrorCheck.MapPoint(far, p);
                    Assert.AreEqual(5f, check.Measure(new Vec3(on.X + 0.03f, on.Y, on.Z + 0.04f), now).ErrorCm, 0.05f);
                }
                Assert.AreEqual(5, asked.Count);
                Assert.AreEqual(5f, check.MeanCm(far.Id).Value, 0.05f);
                Assert.Throws<InvalidOperationException>(() => check.Measure(default, now));

                check.Choose(far); // again: replaces the first value
                check.Measure(DoorErrorCheck.MapPoint(far, FloorCheckPoint.JambLeft), now);
                Assert.AreEqual(4, check.Marks.Count);
                Assert.AreEqual(3.75f, check.MeanCm().Value, 0.05f);

                Assert.AreEqual($"{map.FloorMapId}_v{map.Version}_20261229-233000.json", Path.GetFileName(check.Path));
                var file = JObject.Parse(File.ReadAllText(check.Path));
                Assert.AreEqual((map.FloorMapId, map.Version, 2), ((string)file["floor_map_id"], (int)file["floor_map_version"], (int)file["alignment"]));
                Assert.AreEqual(4, file["marks"].Count());
                Assert.AreEqual("jamb_left", (string)file["marks"].Last["point"]);

                var near = new DoorErrorCheck(map, 1000f, 2, "x", dir, now.AddSeconds(1)); // every door is near A or B
                near.Choose(far);
                Assert.IsTrue(near.Measure(DoorErrorCheck.MapPoint(far, FloorCheckPoint.JambLeft), now).NearAnchor);
                Assert.IsNull(near.MeanCm(), "not an independent check");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        [Test]
        public void EveryWornScreen_CanStop_AndLoseTheAlignment_ButNeverSkipToTraining()
        {
            foreach (var s in Worn)
            {
                Assert.IsTrue(PhoneFlow.CanGo(s, PhoneState.End), s.ToString());
                Assert.IsTrue(PhoneFlow.CanGo(s, PhoneState.AlignLost), s.ToString());
                Assert.AreEqual(s == PhoneState.Briefing, PhoneFlow.CanGo(s, PhoneState.Training), s.ToString());
            }
            CollectionAssert.AreEqual(new[] { PhoneState.End },
                Enum.GetValues(typeof(PhoneState)).Cast<PhoneState>().Where(s => PhoneFlow.CanGo(PhoneState.Training, s)));
        }

        [Test]
        public void WrongStep_ChangesNothing()
        {
            var flow = new PhoneFlow();
            int changes = 0;
            flow.Changed += (_, __) => changes++;
            Assert.IsFalse(flow.Go(PhoneState.Reserve), "no training without a student");
            Assert.AreEqual((PhoneState.Menu, 0), (flow.State, changes));
        }

        [Test]
        public void Phase_UsesOnlyTheNamesOfI12()
        {
            var allowed = new[] { null, "align", "student", "put_on", "lens_fit", "standing", "door_check", "briefing", "training", "abort_confirm", "tracking_hold", "end" };
            foreach (PhoneState s in Enum.GetValues(typeof(PhoneState))) CollectionAssert.Contains(allowed, PhoneFlow.Phase(s, false, false));
            Assert.AreEqual("abort_confirm", PhoneFlow.Phase(PhoneState.Training, true, true));
            Assert.AreEqual("tracking_hold", PhoneFlow.Phase(PhoneState.Standing, false, true));
            Assert.AreEqual("end", PhoneFlow.Phase(PhoneState.End, false, true));
            Assert.AreEqual("student", PhoneFlow.Phase(PhoneState.Student, false, true), "in the hand the tracking does not matter");
        }

        // ---- student number ------------------------------------------------------------------------

        static readonly MobileRuntimeConfig.ParticipantSettings Max =
            new MobileRuntimeConfig.ParticipantSettings { MaxGrade = 3, MaxClass = 20, MaxNumber = 60 };

        [TestCase("2-3-15", "2-3-15")]
        [TestCase(" 02 - 3 - 07 ", "2-3-7")]
        [TestCase("2-3", null)]
        [TestCase("2-3-115", null)]
        [TestCase("홍길동", null)]
        [TestCase("0-3-1", null)]
        [TestCase("２-3-1", null)]
        public void StudentNumber_TakesTheFormOfI12(string text, string code)
        {
            Assert.AreEqual(code != null, StudentNumber.TryParse(text, out var s));
            if (code != null) Assert.AreEqual(code, s.Code);
        }

        [Test]
        public void NextStudent_IsTheNextNumber_UpToTheLast()
        {
            Assert.AreEqual("2-3-16", new StudentNumber(2, 3, 15).Next(Max).Code);
            Assert.IsFalse(new StudentNumber(2, 3, 60).Next(Max).Complete, "after the last one the instructor chooses");
            Assert.IsTrue(new StudentNumber(3, 20, 60).InRange(Max));
            Assert.IsFalse(new StudentNumber(4, 1, 1).InRange(Max));
            Assert.IsFalse(default(StudentNumber).InRange(Max));
        }

        // ---- unsent runs ---------------------------------------------------------------------------

        string _dir;

        [SetUp]
        public void SetUp() => _dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "out", "editmode", "runs_" + Guid.NewGuid().ToString("N")));

        [TearDown]
        public void TearDown() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        static LogEvent Event(string run, int seq) => new LogEvent { RunId = run, Seq = seq, Type = EventTypes.Pickup, Data = new JObject() };

        /// <summary>What RunRecorder does: the file first, then the subscribers.</summary>
        void Record(RunOutbox box, string run, int seq)
        {
            Directory.CreateDirectory(_dir);
            var e = Event(run, seq);
            File.AppendAllText(Path.Combine(_dir, run + ".jsonl"), FireDrillJson.Serialize(e) + "\n");
            box.Append(e);
        }

        static FinishRunRequest Finish(string run, Outcome outcome) =>
            new FinishRunRequest { Outcome = outcome, Evaluation = new EvaluationResult { RunId = run, Outcome = outcome } };

        [Test]
        public void UnsentRun_GoesOnWhereItStopped_AfterARestart()
        {
            var box = new RunOutbox(_dir);
            box.Begin("r1", "s1", "fm_a", 3);
            for (int i = 1; i <= 5; i++) Record(box, "r1", i);
            var item = box.Next(3).Value;
            Assert.AreEqual((RunOutbox.Kind.Events, 3), (item.Kind, item.Batch.Count));
            box.Sent(item, 3);
            File.AppendAllText(Path.Combine(_dir, "r1.jsonl"), "{\"run_id\":\"r1\",\"se"); // the app died while writing

            box = new RunOutbox(_dir);
            var left = box.Entries.Single();
            Assert.AreEqual(("s1", "fm_a", 3, 3, false), (left.SessionId, left.FloorMapId, left.FloorMapVersion, left.LastSeq, left.Open));
            item = box.Next(500).Value;
            CollectionAssert.AreEqual(new[] { 4, 5 }, item.Batch.Select(e => e.Seq));
            box.Sent(item, 5);
            Assert.IsNull(box.Next(500), "it never ended: there is no result to send");
            Assert.IsFalse(RunOutbox.AnyIn(_dir), "everything sent: the entry is gone");
        }

        [Test]
        public void EventsThenFinishThenReport_AlsoAfterARestart()
        {
            var box = new RunOutbox(_dir);
            box.Begin("r1", "s1", "fm_a", 1);
            Record(box, "r1", 1);
            box.Close("r1", Finish("r1", Outcome.Escaped));
            box.Sent(box.Next(500).Value, 1);
            Assert.AreEqual(RunOutbox.Kind.Finish, box.Next(500).Value.Kind);
            box = new RunOutbox(_dir);
            var finish = box.Next(500).Value;
            Assert.AreEqual((RunOutbox.Kind.Finish, Outcome.Escaped), (finish.Kind, finish.Entry.Finish.Outcome));
            box.Sent(finish);
            box = new RunOutbox(_dir);
            Assert.AreEqual(RunOutbox.Kind.Report, box.Next(500).Value.Kind);
            box.Sent(box.Next(500).Value);
            Assert.AreEqual(0, box.Entries.Count);
        }

        [Test]
        public void AbortedRun_AsksForNoReport_RefusedRun_StaysAndLetsOthersPass()
        {
            var box = new RunOutbox(_dir);
            box.Begin("r1", "s1", "fm_a", 1);
            Record(box, "r1", 1);
            box.Close("r1", Finish("r1", Outcome.Aborted));
            box.Begin("r2", "s2", "fm_a", 1);
            Record(box, "r2", 1);
            Assert.AreEqual("r2", box.Next(500).Value.Entry.RunId, "the run on goes first");
            box.Sent(box.Next(500).Value, 1);
            Assert.IsTrue(box.Backlog);
            box.Reject(box.Next(500).Value, "422");
            Assert.IsNull(box.Next(500));
            Assert.IsFalse(box.Backlog);

            box = new RunOutbox(_dir);
            Assert.AreEqual(1, box.Find("r1").Unsent, "nothing is dropped: tried again after a restart");
            box.Sent(box.Next(500).Value, 1);
            box.Sent(box.Next(500).Value);
            Assert.IsNull(box.Find("r1"), "aborted: no report sentences");
        }

        [Test]
        public void DamagedPendingFile_IsKeptForAPerson()
        {
            Directory.CreateDirectory(_dir);
            File.WriteAllText(Path.Combine(_dir, RunOutbox.FileName), "{oops");
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("cannot be read"));
            Assert.AreEqual(0, new RunOutbox(_dir).Entries.Count);
            Assert.AreEqual("{oops", File.ReadAllText(Path.Combine(_dir, RunOutbox.FileName + ".bad")));
        }

        // ---- smoke values (I15) --------------------------------------------------------------------

        [Test]
        public void SmokeSource_SendsTheWholeState_KeepsTheLastValues()
        {
            var sent = new List<string>();
            bool up = false;
            var smoke = new ServerSmokeSource("r1", json => { if (up) sent.Add(json); return up; });
            smoke.Send(new FireInput(null, false, new Dictionary<string, bool> { ["E1_Big"] = true }, false));
            smoke.Send(new FireInput(1.5f, true, new Dictionary<string, bool> { ["E1_Big"] = false }, false));
            Assert.AreEqual(0, sent.Count);
            up = true;
            smoke.Resend();
            var msg = JObject.Parse(sent.Single());
            Assert.IsTrue(JToken.DeepEquals(JObject.Parse(
                "{\"type\":\"fire_input\",\"run_id\":\"r1\",\"fire_t\":1.5,\"running\":true,\"doors\":{\"E1_Big\":false},\"extinguished\":false}"), msg),
                "only the newest state goes out after a break: " + msg);
            smoke.Send(new FireInput(null, false, new Dictionary<string, bool>(), false));
            Assert.AreEqual(JTokenType.Null, JObject.Parse(sent.Last())["fire_t"].Type, "null is written, not left out");

            int received = 0;
            smoke.Received += () => received++;
            Assert.IsFalse(smoke.TryGet("z1", out _));
            smoke.OnReady(JObject.Parse("{\"ready\":false,\"reason\":\"no_calculator\"}"));
            Assert.AreEqual((false, "no_calculator"), (smoke.Ready, smoke.NotReadyReason));
            smoke.OnReady(JObject.Parse("{\"ready\":true,\"reason\":null}"));
            smoke.OnState(JObject.Parse("{\"fire_t\":2.0,\"zones\":{\"z1\":{\"d\":0.4,\"layer_y\":1.2,\"temp_c\":60}}}"));
            smoke.OnState(JObject.Parse("{\"fire_t\":2.5,\"zones\":{\"z2\":{\"d\":0.1,\"layer_y\":2.0,\"temp_c\":25}}}"));
            Assert.AreEqual((true, 2, 2.5f), (smoke.Ready, received, smoke.FireT.Value));
            Assert.IsTrue(smoke.TryGet("z1", out var z1));
            Assert.AreEqual((0.4f, 1.2f, 60f), (z1.D, z1.SmokeLayerY, z1.TempC));
        }

        [Test]
        public void MapBusy_SaysWho_AndSince()
        {
            var f = ApiFailure.From(409, "{\"schema_version\":1,\"error\":{\"code\":\"map_busy\",\"message\":\"x\"},\"busy\":{\"run_id\":\"r\",\"device_id\":\"phone2\",\"participant_code\":\"1-1-1\",\"started_at\":\"2026-12-29T13:05:00Z\"}}");
            Assert.AreEqual("map_busy", f.Code);
            StringAssert.Contains("phone2", f.Message);
            StringAssert.Contains(new DateTimeOffset(2026, 12, 29, 13, 5, 0, TimeSpan.Zero).ToLocalTime().ToString("HH:mm"), f.Message);
            Assert.AreEqual("서버 오류 502", ApiFailure.From(502, "<html>").Message);
            StringAssert.Contains("닿지", ApiFailure.From(0, null).Message);
        }
    }
}
