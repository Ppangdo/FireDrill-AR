using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FireDrill.Core;
using FireDrill.Runtime;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FireDrill.Tests.PlayMode
{
    /// <summary>I14 on the real engine (v2 L5 4.1, 4.8): refusals, a run from Prepare to the result, the next run without
    /// reloading the scene, and another map on the same building root.</summary>
    public class TrainingLifecycleTests
    {
        private const string Alarm = "o_alarm_corr_m", Door = "e_302_door";

        [TearDown]
        public void TearDown() => Harness.Cleanup();

        private sealed class TestMap : IFloorMapSource
        {
            public ZoneGraph Graph { get; set; }
            public Scenario Scenario { get; set; }
            public bool Broken;
            public bool TryGetAnchors(out Vec2 a, out Vec2 b) { a = b = default; return false; }
            public IReadOnlyList<List<string>> TextReplace => Array.Empty<List<string>>();
            public float DoorGapSnapM => Broken ? throw new InvalidOperationException("broken map") : 0f;
            public Vec3? FirePos => null;
            public bool TryGetDoorFrame(string edgeId, out Vec3 l, out Vec3 r, out float topY) { l = r = default; topY = 0; return false; }
        }

        /// <summary>The demo floor under another name and with its own scenario id.</summary>
        private static TestMap OtherMap()
        {
            string dir = ConfigSet.DefaultDirectory;
            var graph = JObject.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "zone_graph.json")));
            graph["building_id"] = "other_3f";
            var scenario = JObject.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(dir, "scenario.json")));
            scenario["building_id"] = "other_3f";
            scenario["id"] = "s_other_fire";
            return new TestMap
            {
                Graph = ZoneGraph.Load(graph.ToString()),
                Scenario = FireDrillJson.Deserialize<Scenario>(scenario.ToString()),
            };
        }

        private static IEnumerator Launch(Action<Bootstrap, ScriptedPlayer> ready)
        {
            BootstrapOptions.Reset();
            BootstrapOptions.Platform = "scripted";
            BootstrapOptions.Offline = true;
            BootstrapOptions.LogDir = Paths.Out;
            BootstrapOptions.PlatformArgs = new Dictionary<string, string> { ["playscript"] = Paths.Playscript("walk_play") };
            var boot = Harness.Launch();
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Calibration, 10f, () => "no calibration");
            var player = (ScriptedPlayer)boot.Platform;
            player.enabled = false; // these tests act themselves; the play script stays unused
            ready(boot, player);
        }

        private static RunContext Context(Bootstrap boot, string runId, int attempt = 1, string scenario = null, params string[] checkable) =>
            new RunContext(runId, attempt, "fm_demo_3f", 3, scenario ?? boot.Config.Scenario.Id, checkable);

        private static void Refused(LifecycleResult r, string reason)
        {
            Assert.IsFalse(r.Ok);
            Assert.AreEqual(reason, r.Reason);
        }

        private static void Ok(LifecycleResult r) => Assert.IsTrue(r.Ok, r.Reason);

        private static void StandAt(Bootstrap boot, ScriptedPlayer player, string objectId)
        {
            var p = boot.Building.Objects[objectId].Go.transform.position;
            var zone = boot.Config.Graph.Zones.First(z => z.Objects.Any(o => o.Id == objectId));
            var c = new Vector3(zone.Polygon.Average(v => v.X), 0, zone.Polygon.Average(v => v.Z));
            var toward = Vector3.ClampMagnitude(new Vector3(c.x - p.x, 0, c.z - p.z), 0.5f);
            player.Teleport(new Vec3(p.x + toward.x, 0, p.z + toward.z), 0);
        }

        [UnityTest]
        public IEnumerator PrepareAndBegin_SayWhyNot_AndNeverThrow()
        {
            Bootstrap boot = null; ScriptedPlayer player = null;
            yield return Launch((b, p) => { boot = b; player = p; });
            var life = boot.Lifecycle;
            Refused(life.Begin(), "not_prepared");
            Refused(life.Prepare(boot.Map, Context(boot, "r", scenario: "s_none")), "scenario_missing");
            Refused(life.Prepare(boot.Map, Context(boot, "r", checkable: "e_none")), "map_invalid");
            var opening = boot.Config.Graph.Edges.First(e => e.Type != EdgeType.Door).Id;
            Refused(life.Prepare(boot.Map, Context(boot, "r", checkable: opening)), "map_invalid");
            Refused(life.Prepare(null, Context(boot, "r")), "map_invalid");
            var lost = OtherMap();
            lost.Scenario.Fire.OriginZone = "z_none";
            Refused(life.Prepare(lost, Context(boot, "r", scenario: "s_other_fire")), "map_invalid");
            Assert.IsNotNull(boot.Building.Zones["z_lab_302"].Floor, "a refused map changes nothing");
            Refused(life.Begin(), "not_prepared");

            Ok(life.Prepare(boot.Map, Context(boot, "r-refuse", checkable: Door)));
            Assert.AreEqual(FlowState.Calibration, life.State);
            Assert.IsFalse(life.InputEnabled);
            player.Tracking = false;
            Refused(life.Begin(), "not_ready");
            player.Tracking = true;
            Ok(life.Begin());
            Assert.AreEqual(FlowState.PreFire, life.State);
            Refused(life.Begin(), "wrong_state");
            Refused(life.Prepare(boot.Map, Context(boot, "r2")), "wrong_state");
        }

        [UnityTest]
        public IEnumerator Run_Ends_WithResult_AndTheNextRunStartsClean()
        {
            Bootstrap boot = null; ScriptedPlayer player = null;
            yield return Launch((b, p) => { boot = b; player = p; });
            var life = boot.Lifecycle;
            var ended = new List<(Outcome outcome, EvaluationResult result, FlowState state)>();
            var handled = new List<(Intent intent, IntentResult result)>();
            life.RunEnded += (o, r) => ended.Add((o, r, life.State));
            life.IntentHandled += (i, r) => handled.Add((i, r));
            var building = boot.Building;

            Ok(life.Prepare(boot.Map, Context(boot, "life-1", checkable: Door)));
            Ok(life.Begin());
            yield return null;
            Assert.IsTrue(life.InputEnabled);
            Assert.IsFalse(boot.Items.Inventory.Has("o_document"), "no errand object in a v2 run");
            var start = boot.Recorder.Events.First();
            Assert.AreEqual("fm_demo_3f", (string)start.Data["floor_map_id"]);

            // Leave marks: a towel taken and put on, a door opened, the pause of the stop question.
            StandAt(boot, player, "o_towel_302");
            player.Raise(new Intent(IntentKind.Grab, "o_towel_302"));
            Assert.IsTrue(boot.Items.Inventory.HasTowel);
            boot.Doors.SetBySystem(Door, true);
            life.RequestPause(PauseReason.AbortConfirm);
            Assert.AreEqual(PauseReason.AbortConfirm, life.Pause);
            Assert.IsFalse(life.InputEnabled);
            life.ReleasePause(PauseReason.AbortConfirm);
            Assert.IsNull(life.Pause);
            CollectionAssert.AreEqual(new[] { "towel" }, life.HeldKinds.ToArray());

            // Tracking lost: held, no sample meanwhile, then on.
            player.Tracking = false;
            yield return null;
            Assert.AreEqual(PauseReason.TrackingHold, life.Pause);
            int events = boot.Recorder.Events.Count;
            yield return new WaitForSeconds(1.2f);
            Assert.AreEqual(events, boot.Recorder.Events.Count, "nothing is logged while held");
            player.Tracking = true;
            yield return null;
            yield return null;
            Assert.IsNull(life.Pause);

            player.Raise(new Intent(IntentKind.Abort, by: AbortBy.Trainee, reason: AbortReason.TraineeRequest));
            Assert.AreEqual(1, ended.Count);
            Assert.AreEqual(Outcome.Aborted, ended[0].outcome);
            Assert.AreEqual(FlowState.Aborted, ended[0].state);
            Assert.IsNotNull(ended[0].result);
            Assert.AreEqual(Outcome.Aborted, ended[0].result.Outcome);
            var stop = handled.Single(h => h.intent.Kind == IntentKind.Abort);
            Assert.IsTrue(stop.result.Applied);
            Assert.IsNotNull(stop.result.T);
            Assert.AreEqual("trainee", (string)boot.Recorder.Events.Single(e => e.Type == EventTypes.Abort).Data["by"]);

            life.ResetForNextRun();
            Assert.AreEqual(FlowState.Calibration, life.State);
            Assert.AreEqual(0, life.HeldKinds.Count);
            Assert.IsFalse(life.TowelEquipped);
            Assert.IsTrue(building.Objects["o_towel_302"].Go.activeSelf, "the towel is back");
            Assert.IsFalse(boot.Doors.IsOpen(Door), "the door is as in the scenario");
            Assert.AreEqual(FirePhase.None, boot.Fire.Engine.Phase);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(FlowState.Calibration, life.State, "nothing starts by itself");
            Assert.IsFalse(boot.WaitingForStart);

            player.Raise(new Intent(IntentKind.Abort));
            Assert.AreEqual("not_training", handled.Last().result.Reason);
            Assert.IsNull(handled.Last().result.T);

            Ok(life.Prepare(boot.Map, Context(boot, "life-2", 2)));
            Ok(life.Begin());
            Assert.AreSame(building, boot.Building);
            Assert.AreEqual("life-2", boot.Recorder.RunId);
            Time.timeScale = 10f;
            yield return Harness.WaitFor(() => life.State == FlowState.Fire, 20f, () => "no fire in the second run");
            // Reset in the middle of a run ends it as staff.
            life.ResetForNextRun();
            Assert.AreEqual(2, ended.Count);
            var abort = boot.Recorder.Events.Single(e => e.Type == EventTypes.Abort);
            Assert.AreEqual("staff", (string)abort.Data["by"]);
            Assert.AreEqual("staff_request", (string)abort.Data["reason"]);
            Assert.AreEqual(FlowState.Calibration, life.State);
            Assert.AreEqual(FirePhase.None, boot.Fire.Engine.Phase);
        }

        [UnityTest]
        public IEnumerator TrackingLostTooLong_EndsTheRunAsSystem()
        {
            Bootstrap boot = null; ScriptedPlayer player = null;
            yield return Launch((b, p) => { boot = b; player = p; });
            Ok(boot.Lifecycle.Prepare(boot.Map, Context(boot, "life-lost")));
            Ok(boot.Lifecycle.Begin());
            player.Tracking = false;
            yield return Harness.WaitFor(() => boot.Lifecycle.State == FlowState.Aborted, boot.Config.Runtime.Tracking.LostGraceS + 3f,
                                         () => "still " + boot.Lifecycle.State);
            var abort = boot.Recorder.Events.Single(e => e.Type == EventTypes.Abort);
            Assert.AreEqual("system", (string)abort.Data["by"]);
            Assert.AreEqual("tracking_lost", (string)abort.Data["reason"]);
        }

        [UnityTest]
        public IEnumerator AnotherMap_ReplacesTheBuildingOnTheSameRoot()
        {
            Bootstrap boot = null; ScriptedPlayer player = null;
            yield return Launch((b, p) => { boot = b; player = p; });
            var life = boot.Lifecycle;
            var root = boot.Building;
            var pose = (new Vector3(3, 0.5f, -2), Quaternion.Euler(0, 40, 0));
            root.transform.SetPositionAndRotation(pose.Item1, pose.Item2);
            var kept = new GameObject("PlatformOutline"); // what a platform hangs under the root is not L5's to remove
            kept.transform.SetParent(root.transform, false);
            var oldFloor = root.Zones["z_lab_302"].Floor;
            var oldNpc = boot.Npcs.Agents["npc_junho"];
            var oldSmoke = boot.Smoke;

            var other = OtherMap();
            Ok(life.Prepare(other, Context(boot, "life-other", scenario: "s_other_fire")));
            yield return null;
            Assert.AreSame(root, boot.Building);
            Assert.Less(Vector3.Distance(pose.Item1, root.transform.position), 1e-4f, "the alignment stays");
            Assert.Less(Quaternion.Angle(pose.Item2, root.transform.rotation), 0.05f);
            Assert.IsTrue(kept != null);
            Assert.IsTrue(oldFloor == null && oldNpc == null && oldSmoke == null, "the old building, NPCs and effects are gone");
            Assert.AreEqual(1, root.GetComponentsInChildren<SmokeRenderer>().Length);
            Assert.AreSame(other, boot.Map);
            Assert.AreSame(other.Graph, boot.Config.Graph);
            Assert.AreEqual(FlowState.Calibration, life.State);

            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); // the scripted body walks in world space
            Physics.SyncTransforms();
            Ok(life.Begin());
            StandAt(boot, player, Alarm);
            player.Raise(new Intent(IntentKind.Use, Alarm));
            Assert.AreEqual(1, boot.Recorder.Events.Count(e => e.Type == EventTypes.AlarmPressed), "only the new engine hears the intent");
            Assert.AreEqual("s_other_fire", (string)boot.Recorder.Events.First().Data["scenario_id"]);
            yield return null;
            Assert.AreEqual(boot.Recorder.Events.Count, Harness.FileLines(boot.Recorder.FilePath).Length);

            // Same map again: the building stays as it is.
            life.ResetForNextRun();
            var floor = root.Zones["z_lab_302"].Floor;
            Ok(life.Prepare(other, Context(boot, "life-other-2", scenario: "s_other_fire")));
            yield return null;
            Assert.IsTrue(floor != null);

            // A map that cannot be built: the last one comes back and still runs.
            var broken = OtherMap();
            broken.Broken = true;
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("map change failed"));
            Refused(life.Prepare(broken, Context(boot, "life-broken", scenario: "s_other_fire")), "map_invalid");
            Assert.AreSame(other, boot.Map);
            Refused(life.Begin(), "not_prepared"); // life-other-2 must not start instead
            Ok(life.Prepare(other, Context(boot, "life-other-3", scenario: "s_other_fire")));
            Ok(life.Begin());
            yield return null;
            Assert.AreEqual(FlowState.PreFire, life.State);
        }
    }
}
