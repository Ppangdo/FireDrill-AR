using System;
using System.Collections;
using System.IO;
using System.Linq;
using FireDrill.Core;
using FireDrill.Platform.Mobile;
using FireDrill.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace FireDrill.Tests.Mobile
{
    /// <summary>Mobile platform adapter (모바일 명세 4~6장) without ARCore: tracking and the camera pose come from
    /// test seams; everything after them (alignment, pause reasons, standing height, door crossing → DOOR_OPEN,
    /// depth occluder scene) is the real code.</summary>
    public class MobilePlatformTests
    {
        private static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "out", "playmode", "mobile"));

        [TearDown]
        public void TearDown()
        {
            foreach (var b in Object.FindObjectsByType<Bootstrap>()) Object.DestroyImmediate(b.gameObject);
            Time.timeScale = 1f;
            BootstrapOptions.Reset();
        }

        // ---- alignment math and standing height ---------------------------

        [Test]
        public void TwoPointAlignment_MapsAnchorsOntoTaps()
        {
            var a = new Vec2(6, 13);
            var b = new Vec2(4, 13);
            var worldA = new Vector3(1.5f, -1.2f, 0.5f);
            var worldB = worldA + Quaternion.Euler(0, 33, 0) * Vector3.forward * 2.7f + Vector3.up * 0.03f;
            var root = RootAlignment.Solve(worldA, worldB, a, b);
            var m = Matrix4x4.TRS(root.position, root.rotation, Vector3.one);
            Assert.Less(Vector3.Distance(m.MultiplyPoint3x4(new Vector3(6, 0, 13)), worldA), 1e-4f);
            var towardB = Vector3.ProjectOnPlane(worldB - worldA, Vector3.up).normalized;
            var mappedB = m.MultiplyPoint3x4(new Vector3(4, 0, 13)) - worldA;
            Assert.Less(Vector3.Angle(towardB, mappedB), 0.01f);
            Assert.AreEqual(worldA.y, root.position.y, 1e-5f);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0, root.rotation.eulerAngles.y, 0), root.rotation), 0.01f, "yaw only");
        }

        [Test]
        public void TwoPointAlignment_RejectsShortBaselineAndHeightMismatch()
        {
            Assert.AreEqual(RootAlignment.Check.BaselineTooShort,
                RootAlignment.Validate(Vector3.zero, new Vector3(0.5f, 0, 0), 1f, 0.15f));
            Assert.AreEqual(RootAlignment.Check.HeightMismatch,
                RootAlignment.Validate(Vector3.zero, new Vector3(2f, 0.3f, 0), 1f, 0.15f));
            Assert.AreEqual(RootAlignment.Check.Ok,
                RootAlignment.Validate(Vector3.zero, new Vector3(2f, 0.1f, 0), 1f, 0.15f));
        }

        [Test]
        public void StandingHeight_IsTimeWeightedMeanOverWindow()
        {
            var m = new StandingHeightMeter(3f, 1.65f);
            Assert.AreEqual(1.65f, m.Height);
            for (int i = 0; i < 89; i++) m.Add(i % 2 == 0 ? 1.70f : 1.80f, 1f / 30f);
            Assert.IsFalse(m.Done);
            m.Add(1.80f, 1f / 30f);
            Assert.IsTrue(m.Done);
            Assert.AreEqual(1.75f, m.Height, 1e-3f);
            m.Add(0.5f, 10f);
            Assert.AreEqual(1.75f, m.Height, 1e-3f, "fixed after the window");
        }

        // ---- presentation --------------------------------------------------

        [Test]
        public void DepthOccluder_StructureWritesDepthOnly_DoorwaysStayOpen()
        {
            var cfg = ConfigSet.Load();
            var visible = SceneBuilder.Build(cfg.Graph, cfg.Runtime.Scene);
            var occluding = SceneBuilder.Build(cfg.Graph, cfg.Runtime.Scene, null, null, ScenePresentation.DepthOccluder);
            try
            {
                Assert.AreEqual(ScenePresentation.Visible, visible.Presentation);
                Assert.AreEqual(ScenePresentation.DepthOccluder, occluding.Presentation);
                Assert.AreEqual(visible.Walls.Count, occluding.Walls.Count, "same wall pieces and gaps");

                foreach (var w in visible.Walls) Assert.AreNotEqual("FireDrill/DepthOccluder", Shader(w));
                foreach (var w in occluding.Walls)
                {
                    Assert.AreEqual("FireDrill/DepthOccluder", Shader(w));
                    Assert.AreEqual(UnityEngine.Rendering.ShadowCastingMode.Off, w.GetComponent<Renderer>().shadowCastingMode);
                }
                foreach (var z in occluding.Zones.Values)
                {
                    Assert.AreEqual("FireDrill/DepthOccluder", Shader(z.Floor));
                    Assert.AreEqual("FireDrill/DepthOccluder", Shader(z.Ceiling));
                    Assert.IsNotNull(z.Floor.GetComponent<MeshCollider>(), "floor still answers raycasts");
                }
                foreach (var d in occluding.Doors.Values)
                {
                    var leaf = d.transform.Find("Leaf");
                    Assert.IsFalse(leaf.GetComponent<Renderer>().enabled, "the real door is in the camera image");
                    Assert.IsTrue(leaf.GetComponent<Collider>().enabled, "closed leaf still blocks raycasts");
                    Assert.IsFalse(d.transform.Find("Handle").GetComponent<Renderer>().enabled);
                }
                foreach (var d in visible.Doors.Values) Assert.IsTrue(d.transform.Find("Leaf").GetComponent<Renderer>().enabled);
                foreach (var o in occluding.Objects.Values)
                    Assert.AreNotEqual("FireDrill/DepthOccluder", Shader(o.Go), "virtual items stay visible");
            }
            finally
            {
                Object.DestroyImmediate(visible.gameObject);
                Object.DestroyImmediate(occluding.gameObject);
            }
        }

        private static string Shader(GameObject go) => go.GetComponent<Renderer>().sharedMaterial.shader.name;

        // ---- adapter + Bootstrap -------------------------------------------

        private sealed class FakeTracking
        {
            public bool Tracking;
            public Pose Camera = new Pose(new Vector3(0, 1.6f, 0), Quaternion.identity);
        }

        private static IEnumerator LaunchMobile(FakeTracking fake, Action<Bootstrap, MobilePlatform> ready)
        {
            BootstrapOptions.Reset();
            BootstrapOptions.Platform = "mobile";
            BootstrapOptions.Offline = true;
            BootstrapOptions.LogDir = OutDir;
            var boot = new GameObject("Bootstrap").AddComponent<Bootstrap>();
            Assert.IsNull(boot.ConfigError, boot.ConfigError);
            var mobile = boot.Platform as MobilePlatform;
            Assert.IsNotNull(mobile, "platform 'mobile' registered");
            mobile.TrackingProbe = () => fake.Tracking;
            mobile.PoseProbe = () => fake.Camera;
            yield return Wait(() => boot.Flow.State == FlowState.Calibration, 10, () => "never reached Calibration");
            ready(boot, mobile);
        }

        private static IEnumerator Wait(Func<bool> condition, float timeoutS, Func<string> describe)
        {
            float start = Time.realtimeSinceStartup;
            while (!condition())
            {
                if (Time.realtimeSinceStartup - start > timeoutS) throw new TimeoutException(describe());
                yield return null;
            }
        }

        /// <summary>Camera world pose at building point (x, z), standing.</summary>
        private static Pose At(Bootstrap boot, float x, float z, float yawDeg = 270f)
        {
            var root = boot.Building.transform;
            return new Pose(root.TransformPoint(new Vector3(x, 1.7f, z)), root.rotation * Quaternion.Euler(0, yawDeg, 0));
        }

        [UnityTest]
        public IEnumerator Mobile_AlignThenStandingHeight_StartsTutorial_WithDepthOccluders()
        {
            var fake = new FakeTracking();
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; });

            Assert.AreEqual(ScenePresentation.DepthOccluder, boot.Building.Presentation);
            Assert.AreSame(mobile.TrackedSpace, boot.Platform.Space);
            yield return null;
            Assert.IsTrue((boot.Flow.PauseReasons & PauseReason.TrackingLost) != 0, "not tracking yet");

            fake.Tracking = true;
            yield return null;
            yield return null;
            Assert.AreEqual(PauseReason.Realigning, boot.Flow.PauseReasons & (PauseReason.Realigning | PauseReason.TrackingLost));
            Assert.IsFalse(mobile.TryAlign(Vector3.zero, new Vector3(0.4f, 0, 0)), "baseline too short");

            var worldA = new Vector3(2f, -1.4f, 3f);
            var worldB = worldA + new Vector3(1.2f, 0.02f, 1.6f);
            Assert.IsFalse(mobile.TryAlign(worldA, worldA + new Vector3(2.5f, 0f, 0f)), "A-B 2.5 m does not match the 2.0 m anchors");
            Assert.IsTrue(mobile.TryAlign(worldA, worldB));
            Assert.IsTrue(mobile.AwaitingDoorConfirm, "A/B accepted: waits for the instructor door check");
            Assert.IsFalse(mobile.TrackedSpace.Ready);
            mobile.ConfirmDoorCheck();
            Assert.IsTrue(mobile.TrackedSpace.Ready);
            // A lands on anchor A (6, 13) of the demo graph.
            Assert.Less(Vector3.Distance(boot.Building.transform.TransformPoint(new Vector3(6, 0, 13)), worldA), 1e-3f);

            fake.Camera = At(boot, 6f, 13f);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}, paused {boot.Flow.PauseReasons}");
            Assert.AreEqual(PauseReason.None, boot.Flow.PauseReasons);
            Assert.AreEqual(1.7f, mobile.StandingHeight, 0.01f, "3 s mean of camera height − mount offset (0)");
            Assert.AreEqual("z_lab_302", boot.Config.Graph.ZoneAt(mobile.Head));
            Assert.AreEqual(6f, mobile.Head.X, 0.01f);
            Assert.AreEqual(13f, mobile.Head.Z, 0.01f);
        }

        [UnityTest]
        public IEnumerator Mobile_WalkThroughDoor_LogsDoorOpenOnce_PausesOnTrackingLoss()
        {
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; });
            yield return null;
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            mobile.ConfirmDoorCheck();
            fake.Camera = At(boot, 6f, 13f);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}");
            yield return null;

            // Lab (6, 13) → corridor (1, 13) through e_302_door (centre (2, 13), 0.9 m wide), 4 cm per frame.
            for (float x = 6f; x >= 1f; x -= 0.04f)
            {
                fake.Camera = At(boot, x, 13.1f);
                yield return null;
            }
            for (float x = 1f; x <= 2.3f; x += 0.04f) // back into the doorway and out again: no second toggle
            {
                fake.Camera = At(boot, x, 13.1f);
                yield return null;
            }
            for (float x = 2.3f; x >= 1f; x -= 0.04f)
            {
                fake.Camera = At(boot, x, 13.1f);
                yield return null;
            }
            var doorEvents = boot.Recorder.Events.Where(e => e.Type == EventTypes.DoorOpen || e.Type == EventTypes.DoorClose).ToList();
            Assert.AreEqual(1, doorEvents.Count, string.Join("\n", doorEvents.Select(e => e.ToString())));
            Assert.AreEqual(EventTypes.DoorOpen, doorEvents[0].Type);
            Assert.IsTrue(boot.Doors.IsOpen("e_302_door"));
            Assert.AreEqual("z_corr_m", boot.Recorder.CurrentZone);

            // Tracking lost: TrackingLost + Realigning; tracking back: still Realigning until A/B again.
            float t = boot.Flow.T;
            fake.Tracking = false;
            yield return null;
            yield return null;
            Assert.IsTrue((boot.Flow.PauseReasons & PauseReason.TrackingLost) != 0);
            Assert.IsFalse(boot.Platform.InputEnabled);
            fake.Tracking = true;
            yield return null;
            yield return null;
            Assert.AreEqual(PauseReason.Realigning, boot.Flow.PauseReasons);
            yield return new WaitForSeconds(0.3f);
            Assert.AreEqual(t, boot.Flow.T, 0.1f, "run time frozen while realigning");

            // Realign with the map 1.3 m off: the trainee jumps from the corridor (1, 13.1) into the lab (2.3, 13.1)
            // across the (again closed) door. A jump is not a crossing: no DOOR_OPEN.
            boot.Doors.SetBySystem("e_302_door", false);
            int before = boot.Recorder.Events.Count(e => e.Type == EventTypes.DoorOpen || e.Type == EventTypes.DoorClose);
            var camera = fake.Camera.position;
            Assert.IsTrue(mobile.TryAlign(new Vector3(0, 0, 1.3f), new Vector3(0, 0, 3.3f)));
            mobile.ConfirmDoorCheck();
            fake.Camera = new Pose(camera, fake.Camera.rotation);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.AreEqual(PauseReason.None, boot.Flow.PauseReasons, "Bootstrap clears Realigning on its next update");
            Assert.AreEqual("z_lab_302", boot.Config.Graph.ZoneAt(mobile.Head));
            Assert.AreEqual(before, boot.Recorder.Events.Count(e => e.Type == EventTypes.DoorOpen || e.Type == EventTypes.DoorClose));
            Assert.IsFalse(boot.Doors.IsOpen("e_302_door"));
        }
    }
}
