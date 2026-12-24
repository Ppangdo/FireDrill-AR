using System.Collections;
using System.Collections.Generic;
using System.Linq;
using FireDrill.Core;
using FireDrill.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FireDrill.Tests.PlayMode
{
    /// <summary>Stage 4 gate (명세서 15장): the model and fail play scripts end with the expected outcome and per-item
    /// grades, with the real fire engine, exposure, items and doors. npc_results need NPC agents (stage 6).</summary>
    public class FireDemoTests
    {
        [TearDown]
        public void TearDown() => Harness.Cleanup();

        private static Bootstrap Launch(string script, out ScriptedPlayer player)
        {
            BootstrapOptions.Reset();
            BootstrapOptions.Platform = "scripted";
            BootstrapOptions.Offline = true;
            BootstrapOptions.LogDir = Paths.Out;
            BootstrapOptions.ParticipantCode = "T01";
            BootstrapOptions.PlatformArgs = new Dictionary<string, string> { ["playscript"] = Paths.Playscript(script), ["start"] = "prefire" };
            var boot = Harness.Launch();
            player = (ScriptedPlayer)boot.Platform;
            return boot;
        }

        private static IEnumerator PlayAndCheck(string script)
        {
            var boot = Launch(script, out var player);
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Report || player.Error != null, 240f,
                () => $"stuck in {boot.Flow.State} t={boot.Flow.T:0.0} step {player.CurrentStep} head {player.Head} fed {boot.Exposure.Fed:0.00}");
            Assert.IsNull(player.Error, player.Error);
            var expect = player.Script.Expect;
            var ev = boot.LastEvaluation;
            Assert.IsNotNull(ev);
            Assert.IsFalse(boot.Audio.AlarmOn, "alarm stops when the run ends");
            Assert.IsFalse(boot.Audio.CrackleOn, "fire audio stops when the run ends");

            var report = string.Join("\n", ev.Items.Select(i => $"  {i.Id}: {i.Grade.ToString().ToLowerInvariant()} {Newtonsoft.Json.JsonConvert.SerializeObject(i.Evidence)}"));
            Debug.Log($"[{script}] outcome {ev.Outcome} total {ev.TotalPct}% elapsed {ev.ElapsedS:0.0}\n{report}\nlog {boot.LastRunFile}");

            Assert.AreEqual(expect.Outcome, ev.Outcome.ToString().ToLowerInvariant(), $"outcome\n{report}");
            foreach (var kv in expect.Grades)
            {
                var item = ev.Items.Single(i => i.Id == kv.Key);
                Assert.AreEqual(kv.Value, item.Grade.ToString().ToLowerInvariant(), $"{kv.Key}\n{report}");
            }
            var results = boot.Npcs.Results;
            Debug.Log($"[{script}] npc results: {string.Join(", ", results.Select(r => r.Key + "=" + r.Value))}");
            foreach (var kv in expect.NpcResults ?? new Dictionary<string, string>())
                Assert.AreEqual(kv.Value, results[kv.Key].ToString().ToLowerInvariant(), $"npc_results {kv.Key}");
            Assert.AreEqual(boot.Npcs.Results.Count, boot.Report.Current?.NpcResults.Count ?? boot.Npcs.Results.Count, "report lists every NPC");
            Assert.AreEqual(boot.Recorder.Events.Count, Harness.FileLines(boot.LastRunFile).Length);
        }

        private sealed class TestHand : IAimSource
        {
            public bool Tracked;
            public bool TryGetAimRay(out Ray ray)
            {
                ray = new Ray(Vector3.right, Vector3.up);
                return Tracked;
            }
        }

        [Test]
        public void LostHand_DoesNotSwitchToCameraAim()
        {
            var go = new GameObject("AimCamera");
            try
            {
                var camera = go.AddComponent<Camera>();
                var hand = new TestHand { Tracked = true };
                Assert.IsTrue(SprayAim.TryResolve(hand, camera, out var ray));
                Assert.AreEqual(Vector3.right, ray.origin);
                hand.Tracked = false;
                Assert.IsFalse(SprayAim.TryResolve(hand, camera, out _));
                Assert.IsTrue(SprayAim.TryResolve(null, camera, out ray));
                Assert.Less(Vector3.Angle(camera.transform.forward, ray.direction), 0.01f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void TrackedCameraPose_IsRelativeToAlignedBuilding()
        {
            var go = new GameObject("Building");
            try
            {
                var building = go.AddComponent<BuildingView>();
                go.transform.SetPositionAndRotation(Vector3.right * 10, Quaternion.Euler(0, 75, 0));
                var position = new Vector3(1, 1.6f, 3);
                var rotation = Quaternion.Euler(-20, 35, 0);
                var pose = building.ToBuildingPose(new Pose(go.transform.TransformPoint(position),
                    go.transform.rotation * rotation));
                Assert.Less(Vector3.Distance(position, pose.position), 0.001f);
                Assert.Less(Quaternion.Angle(rotation, pose.rotation), 0.1f);
            }
            finally { Object.DestroyImmediate(go); }
        }
        [UnityTest]
        public IEnumerator Realignment_PreservesNpcZoneAndMovesFireAndCrackleTogether()
        {
            var boot = Launch("walk_play", out _);
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Fire, 20f, () => "no fire");
            var root = boot.Building.transform;
            var agent = boot.Npcs.Agents["npc_junho"];
            var zone = agent.Zone;
            var before = root.InverseTransformPoint(agent.transform.position);
            var flame = root.InverseTransformPoint(boot.FireView.transform.position);
            var sound = boot.Audio.transform.Find("Crackle");
            var audioPoint = root.InverseTransformPoint(sound.position);
            root.SetPositionAndRotation(new Vector3(11, 1, -4), Quaternion.Euler(0, 67, 0));
            Assert.AreEqual(zone, agent.Zone);
            Assert.Less(Vector3.Distance(root.TransformPoint(before), agent.transform.position), 0.001f);
            Assert.Less(Vector3.Distance(root.TransformPoint(flame), boot.FireView.transform.position), 0.001f);
            Assert.Less(Vector3.Distance(root.TransformPoint(audioPoint), sound.position), 0.001f);
            foreach (var ps in boot.FireView.GetComponentsInChildren<ParticleSystem>())
                Assert.AreEqual(ParticleSystemSimulationSpace.Local, ps.main.simulationSpace);
        }

        /// <summary>The drop sweep and the knob check work on world transforms; the trainee is in building coordinates.</summary>
        [UnityTest]
        public IEnumerator MovedBuilding_DropAndHandleCheckStayInBuildingCoordinates()
        {
            var boot = Launch("walk_play", out var player);
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Fire, 20f, () => "no fire");
            player.enabled = false;
            var root = boot.Building.transform;
            root.SetPositionAndRotation(new Vector3(110, 1, -40), Quaternion.Euler(0, 67, 0));
            const string id = "o_ext_corr_s";
            var item = boot.Building.Objects[id].Go;
            var size = boot.Config.Runtime.Scene.Objects["extinguisher"].SizeM;
            float full = boot.Config.Runtime.Pc.BodyRadiusM + Mathf.Max(size[0], size[2]) / 2f;

            Vector3 DropAt(Vec3 feet, float yaw)
            {
                item.SetActive(false);
                Assert.IsNull(boot.Items.Inventory.Pickup(id));
                player.Teleport(feet, yaw);
                Physics.SyncTransforms();
                player.Raise(new Intent(IntentKind.Drop));
                Assert.IsTrue(item.activeSelf);
                return root.InverseTransformPoint(item.transform.position);
            }

            // Corridor, nothing ahead: the whole clearance in front, standing on the floor.
            var open = DropAt(new Vec3(1f, 0f, 4f), 0f);
            Assert.Less(Vector3.Distance(new Vector3(1f, size[1] / 2f, 4f + full), open), 0.01f, open.ToString("F3"));
            // Facing the corridor's west wall (x = 0) from closer than that: this side of the wall.
            var near = DropAt(new Vec3(full - 0.05f, 0f, 4f), 270f);
            Assert.Greater(near.x, 0f, near.ToString("F3"));

            var door = boot.Building.Doors["e_302_door"];
            door.SetOpen(true, instant: true);
            var knob = root.InverseTransformPoint(door.Handle.position);
            player.Teleport(new Vec3(knob.x + 0.3f, 0f, knob.z), 270f);
            player.Raise(new Intent(IntentKind.HandleCheck, door.EdgeId, 1f));
            Assert.IsTrue(boot.Recorder.Events.Any(e => e.Type == EventTypes.HandleCheck && (string)e.Data["edge"] == door.EdgeId),
                          boot.Doors.LastRefusal);
        }

        [UnityTest]
        public IEnumerator ContinuousSpray_RequiresAimAndExtinguishesBeforeRelease()
        {
            var boot = Launch("walk_play", out var player);
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Fire, 20f, () => "no fire");
            var items = boot.Items;
            var fire = items.FireCenter();
            player.Teleport(new Vec3(fire.x, 0f, fire.z), 0f);
            items.Inventory.Pickup("o_ext_corr_s");
            float duration = boot.Config.Fire.ExtinguishNeededS;
            items.UpdateSpray(true, false, duration);
            Assert.AreEqual(0f, items.ExtinguishProgress, "spraying away from the fire only spends charge");
            Assert.AreEqual(FirePhase.Initial, boot.Fire.Engine.Phase);

            items.UpdateSpray(true, true, duration);
            Assert.AreEqual(FirePhase.Extinguished, boot.Fire.Engine.Phase);
            Assert.IsTrue(items.IsSpraying);
            Assert.IsTrue(boot.Recorder.Events.Any(e => e.Type == EventTypes.Extinguish && (bool)e.Data["success"]));

            items.UpdateSpray(false, false, 0f);
            Assert.IsFalse(items.IsSpraying);
        }

        [UnityTest]
        public IEnumerator ModelPlay_MatchesExpectedGrades() => PlayAndCheck("model_play");

        [UnityTest]
        public IEnumerator FailPlay_MatchesExpectedGrades() => PlayAndCheck("fail_play");

        /// <summary>Stage 6 gate (명세서 15장), second half: Junho, whom the trainee does not warn, stays in the elevator
        /// lobby (waiting at the button, or collapsed there). The first half — Minji follows out — is model_play's
        /// npc_results, checked in ModelPlay_MatchesExpectedGrades.</summary>
        [UnityTest]
        public IEnumerator Npcs_JunhoNotWarned_StaysAtElevator()
        {
            var boot = Launch("fail_play", out var player);
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Report || player.Error != null, 240f,
                () => $"stuck in {boot.Flow.State} t={boot.Flow.T:0.0} step {player.CurrentStep}");
            var junho = boot.Npcs.Agents["npc_junho"];
            Assert.AreEqual("z_elev_lobby", junho.Zone);
            Assert.AreNotEqual(NpcResult.Rescued, boot.Npcs.Results["npc_junho"]);
            Assert.AreEqual(NpcAction.GoElevator, junho.Action);
            Assert.AreNotEqual(NpcResult.Rescued, boot.Npcs.Results["npc_minji"], "left frozen in the lab");
        }

        [UnityTest]
        public IEnumerator Abort_TurnsEffectsOff()
        {
            var boot = Launch("fail_play", out var player);
            yield return Harness.WaitFor(() => boot.Flow.State == FlowState.Fire && boot.Flow.T - boot.Flow.FireT > 50f, 120f,
                () => $"state {boot.Flow.State} t {boot.Flow.T:0.0}");
            Assert.IsTrue(boot.Smoke.SmokeMaterials.Any(), "smoke built");
            boot.Flow.Abort("staff");
            yield return null;
            Assert.AreEqual(FlowState.Aborted, boot.Flow.State);
            Assert.IsFalse(RenderSettings.fog);
            Assert.IsFalse(boot.Audio.AlarmOn);
            Assert.IsFalse(boot.Audio.CrackleOn);
            Assert.IsFalse(boot.Smoke.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled && r.name.StartsWith("Smoke_")));
        }
    }
}
