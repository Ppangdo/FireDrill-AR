using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using FireDrill.Core;
using FireDrill.Platform.Mobile;
using FireDrill.Platform.Mobile.App;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Platform.Mobile.Maps;
using FireDrill.Runtime;
using FireDrill.Tests.PlayMode;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace FireDrill.Tests.Mobile
{
    /// <summary>v2 package 11: the phone app from the menu to the next student against the real server and
    /// scripts/fake_smoke.py (I12, I14, I15, I8, I9; L4 4.1, 4.2, 4.5, 4.11, 7.1).</summary>
    public class PhoneShellTests
    {
        const string Id = "fm_demo_3f";
        TestServer _server;
        string _root;
        FakeVolumeKeys _keys;
        long _keyMs = 1000;
        Bootstrap _boot;
        MobilePlatform _mobile;
        bool _tracking;
        Pose _camera;

        PhoneShell Shell => _mobile.Shell;

        [TearDown]
        public void TearDown()
        {
            Close();
            _server?.Dispose();
            Time.timeScale = 1f;
            if (_root != null && Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        void Close()
        {
            foreach (var b in Object.FindObjectsByType<Bootstrap>()) Object.DestroyImmediate(b.gameObject);
            foreach (var h in Object.FindObjectsByType<VolumeKeyHub>()) Object.DestroyImmediate(h.gameObject);
            UiPanel.RouteTo(null);
            BootstrapOptions.Reset();
        }

        static IEnumerator Done(Task task)
        {
            while (!task.IsCompleted) yield return null;
            if (task.IsFaulted) throw task.Exception.GetBaseException();
        }

        /// <summary>The server with the demo floor on it, and the floor in the phone's cache.</summary>
        IEnumerator StartServer()
        {
            _root = Path.Combine(Paths.Out, "shell_" + Guid.NewGuid().ToString("N"));
            _server = new TestServer();
            yield return _server.Start();
            yield return Done(MapDownloadTests.Upload(_server.Url, "본관 3층", MapDownloadTests.Photo()));
            using (var catalog = new MapCatalog(new MapServer(new PhoneServer { ServerUrl = _server.Url, DeviceId = TestServer.Device, DeviceToken = TestServer.Token }, 5f),
                                                new MapCache(Path.Combine(_root, "maps"), 2)))
            {
                bool? ok = null;
                catalog.Prepare(Id, 1, r => ok = r);
                yield return Harness.WaitFor(() => { catalog.Update(); return !catalog.Busy; }, 20, () => "map: " + catalog.Message);
                Assert.IsTrue(ok, catalog.Message);
            }
        }

        /// <summary>Scene 1 as MobileLauncher opens it on a downloaded map, up to the menu with the server connected.</summary>
        IEnumerator Launch()
        {
            _keys = new FakeVolumeKeys();
            new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>().Init(_keys);
            BootstrapOptions.Reset();
            BootstrapOptions.MapSource = (config, mob) => BundleFloorMapSource.Open(new MapCache(Path.Combine(_root, "maps"), 2), Id, 1, mob);
            BootstrapOptions.PlatformArgs = new Dictionary<string, string>
                { ["wearable"] = "on", ["phone_shell"] = "on", ["diag_dir"] = Path.Combine(Paths.Out, "mobile", "diag") };
            BootstrapOptions.Platform = "mobile";
            BootstrapOptions.ServerUrl = _server.Url;
            BootstrapOptions.DeviceId = TestServer.Device;
            BootstrapOptions.DeviceToken = TestServer.Token;
            BootstrapOptions.Offline = false;
            BootstrapOptions.LogDir = _root;
            _boot = Harness.Launch();
            Assert.IsNull(_boot.ConfigError, _boot.ConfigError);
            _mobile = (MobilePlatform)_boot.Platform;
            _tracking = true;
            _camera = new Pose(new Vector3(0, 0.3f, 0), Quaternion.identity);
            _mobile.TrackingProbe = () => _tracking;
            _mobile.PoseProbe = () => _camera;
            _boot.Mobile.End.TouchUnlockS = 0.2f;
            _boot.Mobile.Rig.StandingAverageS = 0.2f;
            _mobile.NewWearer(); // takes the shorter standing time
            yield return Harness.WaitFor(() => _boot.Flow.State == FlowState.Calibration && _boot.Server.Online && _boot.Server.WsConnected, 20,
                                         () => $"flow {_boot.Flow.State}, server {_boot.Server.Mode}, {_boot.Server.LastError}");
            Assert.AreEqual(PhoneState.Menu, Shell.State);
        }

        IEnumerator Align()
        {
            Assert.AreEqual(PhoneState.Align, Shell.State);
            float baseline = Shell.Map.Map.Anchors.BaselineM;
            var a = new Vector3(1f, -1.3f, 2f);
            Assert.IsTrue(_mobile.TryAlign(a, a + new Vector3(baseline, 0, 0)), _mobile.Feedback);
            Stand();
            yield return null;
        }

        /// <summary>The camera at the start point of the scenario, eyes at 1.7 m.</summary>
        void Stand()
        {
            var spawn = _boot.Config.Scenario.PlayerSpawn.Pos;
            var root = _boot.Building.transform;
            _camera = new Pose(root.TransformPoint(new Vector3(spawn.X, 1.7f, spawn.Z)), root.rotation);
        }

        IEnumerator Key(VolumeKey key, float holdS = 0.2f)
        {
            long ms = (long)(holdS * 1000);
            _keys.Push(key, true, _keyMs);
            _keys.NowMs = _keyMs + ms;
            yield return null;
            yield return null;
            _keys.Push(key, false, _keyMs + ms);
            _keyMs += ms + 500;
            _keys.NowMs = _keyMs;
            yield return null;
            yield return null;
        }

        IEnumerator To(PhoneState state, float timeoutS = 15) =>
            Harness.WaitFor(() => Shell.State == state, timeoutS, () => $"{Shell.State} instead of {state}: {Shell.Message} {Shell.BriefingNote}");

        /// <summary>Reserves with the calculator there (it may still be connecting) up to the case.</summary>
        IEnumerator Reserve()
        {
            float start = Time.realtimeSinceStartup;
            while (Shell.State != PhoneState.PutOn)
            {
                Assert.Less(Time.realtimeSinceStartup - start, 20f, Shell.Message);
                if (Shell.State == PhoneState.Student) Shell.Reserve();
                yield return null;
            }
        }

        /// <summary>From "put on" to the running training, by the volume keys only.</summary>
        IEnumerator Wear()
        {
            Assert.IsTrue(_mobile.Wearing);
            yield return Key(VolumeKey.Up);
            Assert.AreEqual(PhoneState.LensFit, Shell.State);
            yield return Key(VolumeKey.Up, _boot.Mobile.LensFit.DoneHoldS + 0.2f);
            yield return To(PhoneState.DoorCheck);
            yield return Key(VolumeKey.Up);
            Assert.AreEqual(PhoneState.Briefing, Shell.State);
            yield return Key(VolumeKey.Up);
            Assert.AreEqual(PhoneState.Training, Shell.State, Shell.BriefingNote);
            Assert.AreEqual(FlowState.PreFire, _boot.Flow.State);
        }

        IEnumerator LeaveEnd()
        {
            yield return To(PhoneState.End);
            Assert.IsTrue(_mobile.Wearing, "the end is shown in the case");
            yield return new WaitForSecondsRealtime(0.3f);
            yield return Key(VolumeKey.Up);
            Assert.IsFalse(_mobile.Wearing);
        }

        IEnumerator Stop()
        {
            yield return Key(VolumeKey.Down, _mobile.InputConfig.AbortHoldS + 0.3f);
            Assert.IsTrue(_mobile.AbortConfirmOpen);
            yield return Key(VolumeKey.Down);
        }

        IEnumerator Sent(string runId) =>
            Harness.WaitFor(() => _boot.Server.Outbox.Find(runId) == null, 20, () => $"not sent: {_boot.Server.LastError} {Shell.UploadLine}");

        IEnumerator EventsOnServer(string runId, Action<int> count)
        {
            var get = _server.Get($"runs/{runId}/export");
            yield return Done(get);
            var body = get.Result.Content.ReadAsStringAsync();
            yield return Done(body);
            Assert.IsTrue(get.Result.IsSuccessStatusCode, body.Result);
            count(body.Result.Split('\n').Count(l => l.Trim().Length > 0) - 1);
        }

        async Task<(int status, JObject body)> Post(string path, object body, string token = "staff-token")
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) })
            {
                http.DefaultRequestHeaders.Add("X-Device-Token", token);
                var res = await http.PostAsync(_server.Url + "/" + path, new StringContent(FireDrillJson.Serialize(body), Encoding.UTF8, "application/json"));
                return ((int)res.StatusCode, JObject.Parse(await res.Content.ReadAsStringAsync()));
            }
        }

        [UnityTest]
        public IEnumerator TwoStudents_OneAfterTheOther_NoNewAlignment_SmokeValuesReachTheEngineSide()
        {
            yield return StartServer();
            yield return Launch();
            Shell.StartTraining();
            yield return Align();
            Assert.AreEqual(PhoneState.Student, Shell.State);
            Shell.Reserve();
            Assert.AreEqual(PhoneState.Student, Shell.State, "no number chosen");
            Shell.Student = new StudentNumber(2, 3, 15);

            // No calculator: refused before anyone puts the case on, and the map is free again.
            Shell.Reserve();
            yield return Harness.WaitFor(() => Shell.State == PhoneState.Student, 10, () => Shell.State.ToString());
            StringAssert.Contains("연기 계산기를 켜", Shell.Message);
            Assert.IsFalse(_mobile.Wearing);

            _server.StartSmoke();
            var boot = _boot;
            int alignment = _mobile.Alignment;
            yield return Reserve();
            string first = Shell.RunId;
            yield return Wear();
            Assert.AreEqual(first, _boot.Flow.RunId, "the run id is the server's");
            Assert.AreSame(Shell.Smoke, _boot.Flow.Context.Smoke, "I14: the engine has the source of this run");
            Assert.AreEqual(1, _boot.Server.Outbox.Entries.Count);

            // I15: fire_input goes to the calculator, its values come back.
            var doors = _boot.Config.Graph.Edges.Where(e => e.Type == EdgeType.Door).ToDictionary(e => e.Id, _ => false);
            int received = 0;
            Shell.Smoke.Received += () => received++;
            Shell.Smoke.Send(new FireInput(3f, true, doors, false));
            yield return Harness.WaitFor(() => received > 0, 10, () => "no smoke_state");
            foreach (var zone in _boot.Config.Graph.Zones)
            {
                Assert.IsTrue(Shell.Smoke.TryGet(zone.Id, out var z), zone.Id);
                Assert.AreEqual(0.2f, z.D, 1e-4f);
            }
            Assert.GreaterOrEqual(Shell.Smoke.FireT, 3f);

            // Out of the building: result with points, all events and the evaluation on the server.
            Time.timeScale = 20f;
            yield return Harness.WaitFor(() => _boot.Flow.State == FlowState.Fire, 30, () => _boot.Flow.State.ToString());
            Time.timeScale = 1f;
            Assert.AreEqual("training", PhoneFlow.Phase(Shell.State, false, false));
            _boot.Flow.ReachedExit();
            yield return To(PhoneState.End);
            int events = _boot.Recorder.Events.Count;
            Assert.IsFalse(_boot.Recorder.Events.Any(e => FireDrillJson.Serialize(e).Contains("2-3-15")), "no student number in the log (D6)");
            yield return LeaveEnd();
            Assert.AreEqual(PhoneState.Result, Shell.State);
            Assert.AreEqual(Outcome.Escaped, Shell.Result.Outcome);
            Assert.IsNotNull(Shell.Result.Evaluation);
            Assert.IsNotNull(Shell.Result.Text);
            yield return Sent(first);
            int stored = 0;
            yield return EventsOnServer(first, n => stored = n);
            Assert.AreEqual(events, stored);
            Assert.IsFalse(RunOutbox.AnyIn(Path.Combine(_root, "runs")));

            // The next student: same scene, same alignment, every wearing check again.
            Shell.NextStudent();
            Assert.AreEqual(PhoneState.Student, Shell.State);
            Assert.AreEqual("2-3-16", Shell.Student.Code);
            Stand();
            yield return Reserve();
            string second = Shell.RunId;
            Assert.AreNotEqual(first, second);
            Assert.AreNotSame(null, Shell.Smoke);
            Assert.IsFalse(Shell.Smoke.TryGet(_boot.Config.Graph.Zones[0].Id, out _), "nothing of the first run's smoke");
            yield return Wear();
            Assert.AreSame(boot, Object.FindObjectsByType<Bootstrap>().Single());
            Assert.AreEqual(alignment, _mobile.Alignment, "not aligned again");
            yield return Stop();
            yield return LeaveEnd();
            Assert.AreEqual(PhoneState.Result, Shell.State);
            Assert.AreEqual(Outcome.Aborted, Shell.Result.Outcome);
            Assert.IsNull(Shell.Result.Text);
            yield return Sent(second);
            Shell.ToMenu();
            Assert.AreEqual(PhoneState.Menu, Shell.State);
        }

        [UnityTest]
        public IEnumerator BeforeTheRun_StopOrStaffAbortOrBadOutline_GiveTheMapBack_AndBlocksAreExplained()
        {
            yield return StartServer();
            _server.StartSmoke();
            yield return Launch();
            Shell.Battery = () => 0.05f;
            StringAssert.Contains("배터리", Shell.Blocked());
            Shell.Battery = () => -1f;
            Assert.IsNull(Shell.Blocked());
            Shell.Student = new StudentNumber(1, 2, 3);
            Shell.StartTraining();
            yield return Align();

            // Stopped by the trainee while fitting the lenses: same student again, nothing sent as a run.
            yield return Reserve();
            string run = Shell.RunId;
            yield return Key(VolumeKey.Up);
            yield return Stop();
            Assert.IsNull(Shell.RunId);
            yield return LeaveEnd();
            Assert.AreEqual((PhoneState.Student, "1-2-3"), (Shell.State, Shell.Student.Code));
            Assert.AreEqual(FlowState.Calibration, _boot.Flow.State);
            Assert.AreEqual(0, _boot.Server.Outbox.Entries.Count);

            // The instructor's page stops it: no question, the end screen at once.
            yield return Reserve();
            Assert.AreNotEqual(run, Shell.RunId, "the map was free");
            var abort = Post($"staff/abort/{TestServer.Device}", new { });
            yield return Done(abort);
            Assert.AreEqual(200, abort.Result.status, abort.Result.body.ToString());
            yield return To(PhoneState.End);
            Assert.IsFalse(_mobile.AbortConfirmOpen);
            yield return LeaveEnd();
            Assert.AreEqual(PhoneState.Student, Shell.State);

            // The door outline does not match: reservation back, out of the case, A and B again.
            yield return Reserve();
            yield return Key(VolumeKey.Up);
            yield return Key(VolumeKey.Up, _boot.Mobile.LensFit.DoneHoldS + 0.2f);
            yield return To(PhoneState.DoorCheck);
            yield return Key(VolumeKey.Down);
            Assert.AreEqual(PhoneState.AlignLost, Shell.State);
            Assert.IsNull(Shell.RunId);
            Assert.AreEqual(AlignmentState.None, _mobile.AlignmentState);
            Assert.IsTrue(_mobile.Wearing);
            _mobile.StopWearing("test: the touch");
            Shell.OnAlignLostLeft();
            yield return Align();
            Assert.AreEqual(PhoneState.Student, Shell.State);

            // Another phone trains on this floor.
            var session = Post("sessions", new { SchemaVersion = 2, FloorMapId = Id, FloorMapVersion = 1, ParticipantCode = "3-1-1", DeviceId = "staff" });
            yield return Done(session);
            Assert.AreEqual(200, session.Result.status, session.Result.body.ToString());
            var other = Post($"sessions/{session.Result.body["session_id"]}/runs", new { ScenarioId = Shell.Map.Scenario.Id, Attempt = 1 });
            yield return Done(other);
            Assert.AreEqual(200, other.Result.status, other.Result.body.ToString());
            Shell.Reserve();
            yield return To(PhoneState.Student);
            StringAssert.Contains("다른 훈련이 진행 중", Shell.Message);
            StringAssert.Contains("staff", Shell.Message);
        }

        [UnityTest]
        public IEnumerator TrackingLostBeforeTheRun_AndFieldChecks_ShareTheAlignment()
        {
            yield return StartServer();
            _server.StartSmoke();
            yield return Launch();

            // Walk check: aligns first, no run, marks by volume +, out by the one abort path, back to the menu.
            Shell.StartCheck(PhoneShell.Check.Walk);
            yield return Align();
            Assert.AreEqual(PhoneState.FieldCheck, Shell.State);
            yield return Key(VolumeKey.Up);
            yield return Key(VolumeKey.Up, _boot.Mobile.LensFit.DoneHoldS + 0.2f);
            yield return Harness.WaitFor(() => _mobile.WearStep == WearStep.DoorCheck, 10, () => _mobile.WearStep.ToString());
            yield return Key(VolumeKey.Up);
            Assert.AreEqual(WearStep.Done, _mobile.WearStep, "no briefing: nothing starts");
            yield return Key(VolumeKey.Up);
            Assert.AreEqual(1, _mobile.Marks);
            yield return Stop();
            yield return LeaveEnd();
            Assert.AreEqual(PhoneState.Menu, Shell.State);
            Assert.AreEqual(FlowState.Calibration, _boot.Flow.State);

            // Door positions: in the hand, on the same alignment. The ray stands for the crosshair.
            Shell.StartCheck(PhoneShell.Check.Doors);
            Assert.AreEqual(PhoneState.FieldCheck, Shell.State);
            Assert.IsFalse(_mobile.Wearing);
            yield return null;
            var root = _boot.Building.transform;
            Ray At(Vector3 local)
            {
                var from = root.TransformPoint(new Vector3(local.x + 0.7f, 1.4f, local.z + 0.9f));
                return new Ray(from, root.TransformPoint(local) - from);
            }
            var door = Shell.Doors.Door;
            Assert.IsNotNull(door, "the nearest door is chosen");
            var jamb = new Vector3(door.JambLeft.X + 0.1f, 0, door.JambLeft.Z);
            Shell.MeasureDoor(new Ray(root.TransformPoint(jamb) + Vector3.up, Vector3.up)); // looks at the ceiling
            Assert.AreEqual(0, Shell.Doors.Marks.Count);
            StringAssert.Contains("바닥", Shell.Message);
            Shell.MeasureDoor(At(jamb));
            Assert.AreEqual(10f, Shell.Doors.Marks.Single().ErrorCm, 0.2f);
            Shell.MeasureDoor(At(new Vector3(door.JambRight.X, 0, door.JambRight.Z)));
            Shell.MeasureDoor(At(new Vector3(door.JambLeft.X, door.TopY.Value, door.JambLeft.Z)));
            Assert.AreEqual(3, Shell.Doors.Marks.Count);
            Assert.AreEqual(0f, Shell.Doors.Marks[2].ErrorCm, 0.2f, "on the door's plane");
            Assert.IsTrue(File.Exists(Shell.Doors.Path));
            Shell.EndDoors();
            Assert.AreEqual(PhoneState.Menu, Shell.State);

            // A lost alignment brings A and B, then the check again with a new file.
            string firstFile = Shell.Doors.Path;
            Shell.StartCheck(PhoneShell.Check.Doors);
            Assert.AreEqual(3, Shell.Doors.Marks.Count, "same alignment, same file");
            _mobile.DropAlignment();
            yield return null;
            yield return Align();
            Assert.AreEqual(PhoneState.FieldCheck, Shell.State);
            Assert.AreEqual(0, Shell.Doors.Marks.Count);
            Shell.EndDoors();
            Assert.AreNotEqual("", firstFile);

            Shell.StartCheck(PhoneShell.Check.Lens);
            Assert.IsTrue(_mobile.LensTuning.Active);
            _mobile.LensTuning.End(false);
            yield return LeaveEnd();
            Assert.AreEqual(PhoneState.Menu, Shell.State);

            // Same alignment for the training; a short loss is waited out, a long one gives the reservation back.
            _boot.Config.Runtime.Tracking.LostGraceS = 1f;
            Shell.Student = new StudentNumber(1, 2, 3);
            Shell.StartTraining();
            Assert.AreEqual(PhoneState.Student, Shell.State);
            yield return Reserve();
            yield return Key(VolumeKey.Up);
            _tracking = false;
            yield return new WaitForSecondsRealtime(0.3f);
            _tracking = true;
            yield return null;
            Assert.AreEqual(PhoneState.LensFit, Shell.State);
            Assert.IsNotNull(Shell.RunId);
            _tracking = false;
            yield return To(PhoneState.AlignLost, 5);
            Assert.IsNull(Shell.RunId);
            Assert.IsTrue(_mobile.Wearing);
            _tracking = true;
            // The student may also be stopped here; then A and B come first.
            yield return Stop();
            yield return LeaveEnd();
            Assert.AreEqual(PhoneState.Align, Shell.State);
        }

        [UnityTest]
        public IEnumerator ServerLostInTheRun_NothingIsLost_AlsoAcrossAnAppRestart()
        {
            yield return StartServer();
            _server.StartSmoke();
            yield return Launch();
            Shell.Student = new StudentNumber(1, 2, 3);
            Shell.StartTraining();
            yield return Align();
            yield return Reserve();
            string run = Shell.RunId;
            yield return Wear();
            _server.Stop();
            yield return Harness.WaitFor(() => Shell.Corner == "서버 연결 끊김", 15, () => $"corner '{Shell.Corner}'");
            Assert.AreEqual(PhoneState.Training, Shell.State, "the run goes on");
            Assert.IsFalse(_boot.Flow.Paused);
            yield return Stop();
            yield return LeaveEnd();
            Assert.AreEqual(PhoneState.Result, Shell.State);
            StringAssert.DoesNotContain("저장했습니다", Shell.UploadLine);
            int events = _boot.Recorder.Events.Count;

            Close();
            yield return null;
            Assert.IsTrue(RunOutbox.AnyIn(Path.Combine(_root, "runs")));
            yield return _server.Start();
            yield return Launch();
            yield return Sent(run);
            int stored = 0;
            yield return EventsOnServer(run, n => stored = n);
            Assert.AreEqual(events, stored);
            Assert.IsFalse(RunOutbox.AnyIn(Path.Combine(_root, "runs")));
        }
    }
}
