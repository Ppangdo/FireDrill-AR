using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using FireDrill.Platform.Mobile;
using FireDrill.Platform.Mobile.Input;
using FireDrill.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace FireDrill.Tests.Mobile
{
    /// <summary>Mobile platform adapter (모바일 명세 4~6장) without ARCore: tracking and the camera pose come from
    /// test seams; everything after them (alignment, pause reasons, standing height, door crossing → DOOR_OPEN,
    /// depth occluder scene) is the real code.</summary>
    public class MobilePlatformTests
    {
        private static string OutDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "out", "playmode", "mobile"));
        /// <summary>A floor as the phone registers it (contracts/examples): rooms a wall apart, door centres inside the walls.</summary>
        private static string SampleFloorPath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "contracts", "examples", "floor_map.sample_floor.json"));

        private static IFloorMapSource SampleFloor(ConfigSet config, MobileRuntimeConfig mobile) =>
            RegisteredFloorMapSource.Open(SampleFloorPath, config, mobile, out var problems, out _)
            ?? throw new AssertionException(string.Join("\n", problems));

        [TearDown]
        public void TearDown()
        {
            foreach (var b in Object.FindObjectsByType<Bootstrap>()) Object.DestroyImmediate(b.gameObject);
            foreach (var h in Object.FindObjectsByType<VolumeKeyHub>()) Object.DestroyImmediate(h.gameObject);
            UiPanel.RouteTo(null);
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
                    Assert.IsFalse(leaf.GetComponent<Renderer>().enabled, "hidden until the map is aligned (ArDoors)");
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

        /// <summary>Starts the phone app up to Calibration. <paramref name="wearable"/> false = handheld flow (door check
        /// by touch), whatever mobile_runtime.wearable.enabled says. Diagnostic logs go to out/playmode/mobile/diag.</summary>
        private static IEnumerator LaunchMobile(FakeTracking fake, Action<Bootstrap, MobilePlatform> ready,
                                                Func<ConfigSet, MobileRuntimeConfig, IFloorMapSource> map = null,
                                                bool wearable = false, bool walkCheck = false)
        {
            BootstrapOptions.Reset();
            BootstrapOptions.MapSource = map;
            BootstrapOptions.PlatformArgs = new Dictionary<string, string>
            {
                ["wearable"] = wearable ? "on" : "off",
                ["walk_check"] = walkCheck ? "on" : "off",
                ["diag_dir"] = Path.Combine(OutDir, "diag"),
            };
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
            Assert.IsFalse(boot.Platform.Space.Ready, "not tracking yet");
            Assert.IsNull(boot.Lifecycle.Pause, "tracking is watched only during a run");

            fake.Tracking = true;
            yield return null;
            yield return null;
            Assert.IsTrue(mobile.TrackedSpace.Tracking);
            Assert.IsFalse(mobile.TrackedSpace.Ready, "tracked, not aligned");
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
        public IEnumerator Mobile_ArDoor_ClosedAfterTheCheck_SwingsAwayWhenNear_OpensOnlyByWalkingThrough()
        {
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; });
            yield return null;
            var door = boot.Building.Doors["e_302_door"]; // room 302 (x > 2) to the corridor (x < 2), centre (2, 13)
            var leaf = door.transform.Find("Leaf");
            var closed = door.transform.localRotation;
            float swing = boot.Config.Runtime.Scene.DoorSwingS;
            Assert.IsFalse(door.Visible, "not aligned");
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            yield return null;
            Assert.IsFalse(door.Visible, "outlines are being compared with the real frames");
            fake.Camera = At(boot, 6f, 13f);
            mobile.ConfirmDoorCheck();
            yield return null;
            yield return null;
            Assert.IsTrue(door.Visible);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}, paused {boot.Flow.PauseReasons}");
            Shoot(boot, 3.6f, 13f, "ar_door_closed");

            IEnumerator Walk(float from, float to)
            {
                for (float x = from; Mathf.Abs(x - to) > 0.02f; x = Mathf.MoveTowards(x, to, 0.04f))
                {
                    fake.Camera = At(boot, x, 13f);
                    yield return null;
                }
                fake.Camera = At(boot, to, 13f);
                yield return Settle();
            }
            IEnumerator Settle()
            {
                yield return null;
                yield return null;
                yield return Wait(() => !door.Moving, swing + 5f, () => "door never stops");
            }
            int Opened() => boot.Recorder.Events.Count(e => e.Type == EventTypes.DoorOpen);
            // Where the leaf's middle is, across the wall: + = in the room.
            float Side() => boot.Building.transform.InverseTransformPoint(leaf.position).x - 2f;

            // Waiting in front (0.8 m): stays closed.
            yield return Walk(6f, 2.8f);
            Assert.IsFalse(door.Pushed);
            Assert.Less(Quaternion.Angle(closed, door.transform.localRotation), 0.5f);

            // Right at the leaf: it swings into the corridor, away from the trainee. Nothing is logged yet.
            yield return Walk(2.8f, 2.35f);
            Assert.IsTrue(door.Pushed);
            Assert.AreEqual(90f, Quaternion.Angle(closed, door.transform.localRotation), 0.5f);
            Assert.Less(Side(), -0.4f, "away from the trainee");
            Assert.IsFalse(door.IsOpen, "the engine's door is still closed");
            Assert.AreEqual(0, Opened());
            Shoot(boot, 3.6f, 13f, "ar_door_pushed");

            // Stepping back closes it.
            yield return Walk(2.35f, 3f);
            Assert.IsFalse(door.Pushed);
            Assert.Less(Quaternion.Angle(closed, door.transform.localRotation), 0.5f);
            Assert.AreEqual(0, Opened());

            // Walking through opens it for good.
            yield return Walk(3f, 1f);
            Assert.IsTrue(door.IsOpen);
            Assert.AreEqual(1, Opened());
            Assert.AreEqual(90f, Quaternion.Angle(closed, door.transform.localRotation), 0.5f);
            Assert.Less(Side(), -0.4f, "stays where it was pushed");

            // From the corridor side the next door (room 303, x > 2) swings into the room.
            door = boot.Building.Doors["e_303_door"];
            leaf = door.transform.Find("Leaf");
            fake.Camera = At(boot, 1.7f, 20f, 90f);
            yield return Settle();
            Assert.IsTrue(door.Pushed);
            Assert.Greater(Side(), 0.4f, "away from the trainee");
            Assert.AreEqual(1, Opened());
        }

        /// <summary>What the phone draws (grey instead of the camera image) from building point (x, z) → out/playmode/mobile.</summary>
        private static void Shoot(Bootstrap boot, float x, float z, string name)
        {
            var pose = At(boot, x, z);
            var go = new GameObject("Shot");
            var rt = new RenderTexture(960, 540, 24);
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            var before = RenderTexture.active;
            try
            {
                go.transform.SetPositionAndRotation(pose.position, pose.rotation);
                var cam = go.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.gray;
                cam.nearClipPlane = 0.05f;
                cam.fieldOfView = 70f;
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                Directory.CreateDirectory(OutDir);
                File.WriteAllBytes(Path.Combine(OutDir, name + ".png"), tex.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = before;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
        }

        [UnityTest]
        public IEnumerator Mobile_WalkThroughDoor_LogsDoorOpenOnce_ShortLossGoesOn_JumpRealigns()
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

            // Tracking lost: the run is held, the alignment stays (L4 4.6, I13); back at the same place: goes on.
            float t = boot.Flow.T;
            fake.Tracking = false;
            yield return null;
            yield return null;
            Assert.AreEqual(PauseReason.TrackingHold, boot.Flow.PauseReasons);
            Assert.IsFalse(boot.Platform.InputEnabled);
            Assert.IsTrue(mobile.TrackedSpace.Aligned);
            yield return new WaitForSeconds(0.3f);
            Assert.AreEqual(t, boot.Flow.T, 0.1f, "run time frozen while tracking is lost");
            fake.Tracking = true;
            yield return null;
            yield return null;
            Assert.AreEqual(PauseReason.None, boot.Flow.PauseReasons, "short loss at the same place: no realign");
            Assert.IsTrue(mobile.TrackedSpace.Ready);

            // Lost again and back 1 m away (> tracking.max_regain_jump_m 0.5): the map is off the floor, A/B again.
            var stood = fake.Camera;
            fake.Tracking = false;
            yield return null;
            fake.Camera = At(boot, 1f, 14.1f);
            fake.Tracking = true;
            yield return null;
            yield return null;
            Assert.AreEqual(PauseReason.TrackingHold, boot.Flow.PauseReasons);
            Assert.IsFalse(mobile.TrackedSpace.Aligned);
            StringAssert.Contains("A부터 다시", mobile.Feedback);
            fake.Camera = stood;
            yield return null;

            // Realign with the map 1.3 m off: the trainee jumps from the corridor (1, 13.1) into the lab (2.3, 13.1)
            // across the (again closed) door. A jump is not a crossing: no DOOR_OPEN.
            boot.Doors.SetBySystem("e_302_door", false);
            int before = boot.Recorder.Events.Count(e => e.Type == EventTypes.DoorOpen || e.Type == EventTypes.DoorClose);
            var camera = fake.Camera.position;
            Assert.IsTrue(mobile.TryAlign(new Vector3(0, 0, 1.3f), new Vector3(0, 0, 3.3f)));
            mobile.ConfirmDoorCheck();
            fake.Camera = new Pose(camera, fake.Camera.rotation);
            for (int i = 0; i < 10; i++) yield return null;
            Assert.AreEqual(PauseReason.None, boot.Flow.PauseReasons, "aligned again within tracking.lost_grace_s");
            Assert.AreEqual("z_lab_302", boot.Config.Graph.ZoneAt(mobile.Head));
            Assert.AreEqual(before, boot.Recorder.Events.Count(e => e.Type == EventTypes.DoorOpen || e.Type == EventTypes.DoorClose));
            Assert.IsFalse(boot.Doors.IsOpen("e_302_door"));
        }

        // ---- training on a registered floor (SPEC_MOBILE 4.3) -------------

        [Test]
        public void RegisteredFloor_DoorGapsOpenBothRoomWalls()
        {
            var cfg = ConfigSet.Load();
            var mobileCfg = MobileRuntimeConfig.Load(cfg.Directory);
            var source = SampleFloor(cfg, mobileCfg);
            var snapped = SceneBuilder.Build(source.Graph, cfg.Runtime.Scene, null, null, ScenePresentation.DepthOccluder, source.DoorGapSnapM);
            var exact = SceneBuilder.Build(source.Graph, cfg.Runtime.Scene, null, null, ScenePresentation.DepthOccluder);
            try
            {
                bool Walled(BuildingView v, float x, float z) =>
                    v.Walls.Any(w => w.GetComponent<Renderer>().bounds.Contains(v.transform.TransformPoint(new Vector3(x, 1f, z))));
                // e_door_1: jambs at x = 2.1 (inside the wall between the corridor outline x = 2.0 and the room's x = 2.2).
                Assert.IsTrue(Walled(exact, 2.0f, 2.45f), "exact matching leaves the corridor wall closed");
                Assert.IsFalse(Walled(snapped, 2.0f, 2.45f), "corridor wall opens at the door");
                Assert.IsFalse(Walled(snapped, 2.2f, 2.45f), "room wall opens at the door");
                Assert.IsTrue(Walled(snapped, 2.0f, 4.0f), "the wall stays beside the door");
                Assert.IsTrue(Walled(snapped, 2.0f, 1.6f), "and on the other side");
                // e_opening_1 (lobby, 3 m wide) and e_door_4 (exit, wall along x) open their walls too.
                Assert.IsFalse(Walled(snapped, 0f, 6f));
                Assert.IsFalse(Walled(snapped, -0.2f, 6f));
                Assert.IsFalse(Walled(snapped, 1f, 12f));
                Assert.IsFalse(Walled(snapped, 1f, 12.2f));
                // Walls with no doorway on them stay whole (room 1's north wall).
                Assert.IsTrue(Walled(snapped, 2.5f, 5f));
            }
            finally
            {
                Object.DestroyImmediate(snapped.gameObject);
                Object.DestroyImmediate(exact.gameObject);
            }
        }

        [UnityTest]
        public IEnumerator Mobile_RegisteredFloor_TrainsOnItsZonesAnchorsAndDoors()
        {
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, SampleFloor);

            Assert.AreEqual("sample_floor", boot.Config.Graph.Data.BuildingId);
            Assert.AreEqual("sample_floor", boot.Config.Scenario.BuildingId);
            Assert.AreEqual("sample_floor", boot.Config.App.BuildingId, "the session names the registered building");
            Assert.AreEqual("z_room_3", boot.Config.Scenario.Fire.OriginZone);
            Assert.AreEqual(new Vector3(6f, 0f, 11f), boot.FireView.transform.localPosition, "fire where the instructor tapped");
            Assert.IsTrue(boot.Building.Doors.ContainsKey("e_door_1"));
            Assert.IsFalse(boot.Building.Doors.ContainsKey("e_302_door"), "no demo building left");
            yield return null;

            // A/B are the map's: A = (0, 0), B = (0, 3).
            Assert.IsFalse(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)), "2 m is the demo anchors' distance");
            var worldA = new Vector3(1f, -1.3f, 2f);
            Assert.IsTrue(mobile.TryAlign(worldA, worldA + new Vector3(3f, 0f, 0f)));
            Assert.Less(Vector3.Distance(boot.Building.transform.TransformPoint(Vector3.zero), worldA), 1e-3f, "A is the map origin");
            Assert.Less(Vector3.Distance(boot.Building.transform.TransformPoint(new Vector3(0, 0, 3)), worldA + new Vector3(3f, 0f, 0f)), 1e-3f);
            // The check outline is the door as registered: jamb points and lintel height.
            var outline = boot.Building.transform.Find("DoorOutlines/Outline_e_door_1").GetComponent<LineRenderer>();
            Assert.Less(Vector3.Distance(new Vector3(2.1f, 0f, 2.0f), outline.GetPosition(0)), 1e-4f);
            Assert.Less(Vector3.Distance(new Vector3(2.1f, 2.05f, 2.9f), outline.GetPosition(2)), 1e-4f);
            mobile.ConfirmDoorCheck();

            fake.Camera = At(boot, 5f, 2.5f);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}, paused {boot.Flow.PauseReasons}");
            Assert.AreEqual("z_room_1", boot.Config.Graph.ZoneAt(mobile.Head));

            // The tutorial names this floor's rooms, not 301호/302호.
            var line = boot.Ui.GetComponent<UIDocument>().rootVisualElement.Q<Label>("line");
            yield return Wait(() => !string.IsNullOrEmpty(line.text), 5, () => "no tutorial line");
            yield return null;
            Assert.AreEqual("아, 마침 실습실 A에 있구나. 강의실 B에 서류가 있는데 좀 가져다줄래?", line.text);

            // Room (5, 2.45) → corridor (1, 2.45) through e_door_1, whose centre (2.1, 2.45) is inside the wall.
            for (float x = 5f; x >= 1f; x -= 0.04f)
            {
                fake.Camera = At(boot, x, 2.45f);
                yield return null;
            }
            var doorEvents = boot.Recorder.Events.Where(e => e.Type == EventTypes.DoorOpen || e.Type == EventTypes.DoorClose).ToList();
            Assert.AreEqual(1, doorEvents.Count, string.Join("\n", doorEvents.Select(e => e.ToString())));
            Assert.AreEqual(EventTypes.DoorOpen, doorEvents[0].Type);
            Assert.IsTrue(boot.Doors.IsOpen("e_door_1"));
            Assert.AreEqual("z_corridor_1", boot.Recorder.CurrentZone);
        }

        [UnityTest]
        public IEnumerator Mobile_Worn_VolumeUpHeld_Sprays_AimAtScreenCentre_NoHandAim()
        {
            var keys = new FakeVolumeKeys();
            new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>().Init(keys);
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, wearable: true);
            yield return null;
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            mobile.BeginWearing();
            fake.Camera = At(boot, 6f, 13f);
            mobile.WearConfirm();
            mobile.LensFitDone();
            yield return Wait(() => mobile.WearStep == WearStep.DoorCheck, 10, () => $"step {mobile.WearStep}");
            mobile.WearConfirm();
            mobile.WearConfirm();
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}");
            yield return null;

            Assert.IsFalse(mobile.SprayHeld);
            keys.Push(VolumeKey.Up, true, _keyMs);
            keys.NowMs = _keyMs + 100;
            yield return null;
            yield return null;
            Assert.IsTrue(mobile.SprayHeld, "volume + held = spray key (Bootstrap sprays only with an extinguisher)");
            keys.Push(VolumeKey.Up, false, _keyMs + 1500);
            _keyMs += 2000;
            keys.NowMs = _keyMs;
            yield return null;
            yield return null;
            Assert.IsFalse(mobile.SprayHeld, "released: the spray stops");
            Assert.AreEqual(WearStep.Done, mobile.WearStep);
        }

        // ---- head case (SPEC_MOBILE 3 ④⑤, 5, 6, 7) ------------------------

        private static GameObject Outlines(Bootstrap boot) => boot.Building.transform.Find("DoorOutlines").gameObject;

        [UnityTest]
        public IEnumerator Mobile_Worn_ChecksRunInTheCase_ThenTutorial_WithLensViewAndKeyChoice()
        {
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, wearable: true);
            yield return null;
            Assert.IsTrue(mobile.WearableMode);
            Assert.IsFalse(mobile.Wearing);
            Assert.AreSame(boot.Mobile.Handheld.TextReplace, mobile.TextReplace, "touch hints while the phone is in the hand");

            // ③ A/B by touch: the door check is not done in the hand any more.
            var worldA = new Vector3(2f, -1.4f, 3f);
            Assert.IsTrue(mobile.TryAlign(worldA, worldA + new Vector3(1.2f, 0.02f, 1.6f)));
            Assert.IsTrue(mobile.AwaitingWearChecks);
            Assert.IsFalse(mobile.AwaitingDoorConfirm, "the door check happens in the case");
            Assert.IsFalse(Outlines(boot).activeSelf);
            Assert.IsFalse(mobile.TrackedSpace.Ready);
            mobile.WearConfirm();
            Assert.AreEqual(WearStep.Off, mobile.WearStep, "VOL+ means nothing before the lens view is on");

            // ④ wear: lens composite on, every panel drawn into its UI texture, no developer overlay.
            mobile.BeginWearing();
            Assert.IsTrue(mobile.Wearing);
            Assert.AreEqual(WearStep.PutOn, mobile.WearStep);
            Assert.AreSame(mobile.Lens.UiTexture, UiPanel.RoutedTexture);
            Assert.AreSame(mobile.Lens.SceneTexture, mobile.Camera.targetTexture);
            Assert.IsTrue(DebugOverlay.HiddenWhileWearing);
            Assert.AreSame(boot.Mobile.Wearable.TextReplace, mobile.TextReplace, "hand and gaze hints while worn");
            yield return null;
            StringAssert.Contains("볼륨 +", mobile.WearPrompt);

            // Lens fit (L4 4.2 step 8): this wearer's separation, from the case value, grid on, never saved.
            fake.Camera = At(boot, 6f, 13f);
            mobile.WearConfirm();
            Assert.AreEqual(WearStep.LensFit, mobile.WearStep);
            var caseLens = MobileConfigFiles.LoadLens(boot.Config.Directory);
            float caseMm = caseLens.LensSeparationMm;
            Assert.AreEqual(caseMm, mobile.LensFitting.ValueMm, 1e-4f);
            Assert.IsTrue(mobile.Lens.Grid, "the fitting pattern");
            yield return null;
            StringAssert.Contains("렌즈 간격", mobile.WearPrompt);
            float step = boot.Mobile.LensFit.StepMm;
            mobile.WearReject();  // short VOL−: narrower, stays worn
            mobile.WearConfirm(); // short VOL+: wider
            mobile.WearConfirm();
            Assert.IsTrue(mobile.Wearing);
            Assert.AreEqual(WearStep.LensFit, mobile.WearStep);
            Assert.AreEqual(caseMm + step, mobile.Lens.Config.LensSeparationMm, 1e-4f, "the lens layout follows at once");
            Assert.AreEqual(caseMm + step, mobile.LensFitting.ValueMm, 1e-4f);
            float pxPerMm = mobile.Lens.Layout.PxPerMm;
            Assert.AreEqual((caseMm + step) * pxPerMm, mobile.Lens.Layout.RightX - mobile.Lens.Layout.LeftX, 0.01f);
            mobile.LensFitDone(); // VOL+ held lens_fit.done_hold_s
            Assert.IsFalse(mobile.Lens.Grid);
            Assert.AreEqual(caseMm, MobileConfigFiles.LoadLens(boot.Config.Directory).LensSeparationMm, 1e-4f,
                            "the per-wearer value is not saved");

            // ⑤ standing height: camera 1.7 m above the placed floor − the case offset from mobile_lens.json (6.2).
            Assert.AreEqual(WearStep.Standing, mobile.WearStep);
            yield return Wait(() => mobile.WearStep != WearStep.Standing, 10, () => $"step {mobile.WearStep}");
            float offset = MobileConfigFiles.LoadLens(boot.Config.Directory).MountOffsetM;
            Assert.AreEqual(offset, mobile.MountOffsetM);
            Assert.AreEqual(1.7f - offset, mobile.StandingHeight, 0.01f);

            // Independent door check, worn.
            Assert.AreEqual(WearStep.DoorCheck, mobile.WearStep);
            Assert.IsTrue(Outlines(boot).activeSelf);
            Assert.IsFalse(mobile.TrackedSpace.Ready);
            mobile.WearConfirm();
            Assert.IsTrue(mobile.TrackedSpace.Ready);
            Assert.IsFalse(Outlines(boot).activeSelf);

            // Briefing (5.2 item 6): the run waits for the instructor.
            Assert.AreEqual(WearStep.Briefing, mobile.WearStep);
            yield return null;
            yield return null;
            StringAssert.Contains("볼륨 − 를 2초", mobile.WearPrompt);
            Assert.AreEqual(FlowState.Calibration, boot.Flow.State);
            mobile.WearConfirm();
            Assert.AreEqual(WearStep.Done, mobile.WearStep);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}, paused {boot.Flow.PauseReasons}");
            Assert.AreEqual(1.7f - offset, mobile.Head.Y, 0.01f);
            yield return null;
            Assert.AreEqual("", mobile.WearPrompt);

            // Dialogue choice. Worn, the gaze point is the panel centre and the choices sit in the bottom third, so gaze
            // and the volume key cannot reach them in this layout (open question, see HANDOFF); the gaze/key logic is
            // tested on a centred layout in WearableDisplayTests. Here the platform's choice call stands in.
            var root = boot.Ui.GetComponent<UIDocument>().rootVisualElement;
            yield return Wait(() => mobile.Gaze != null && mobile.Gaze.InputEnabled && mobile.Gaze.ChoiceCount == 1, 5,
                              () => $"gaze {mobile.Gaze?.InputEnabled}, choices {mobile.Gaze?.ChoiceCount}");
            Assert.AreEqual(-1, mobile.Gaze.GazeIndex, "the bottom-third choices are not under the screen centre");
            mobile.Choose(0);
            var line = root.Q<Label>("line");
            yield return Wait(() => line.text.StartsWith("직접 걸어서 이동하고"), 5, () => "line: " + line.text);
            StringAssert.Contains("버튼을 눌러", line.text, "worn hint, not WASD or touch");

            // Out of the case (the instructor touched the screen): handheld view; wearing again skips the done checks.
            mobile.StopWearing("test: out of the case");
            Assert.IsFalse(mobile.Wearing);
            Assert.IsNull(UiPanel.RoutedTexture);
            Assert.IsNull(mobile.Camera.targetTexture);
            Assert.IsFalse(DebugOverlay.HiddenWhileWearing);
            Assert.IsFalse(mobile.CalibrationDone);
            Assert.AreSame(boot.Mobile.Handheld.TextReplace, mobile.TextReplace);
            mobile.BeginWearing();
            mobile.WearConfirm();
            Assert.AreEqual(WearStep.Done, mobile.WearStep, "lens fit, standing height, door check and briefing are kept");
            Assert.AreEqual(caseMm + step, mobile.Lens.Config.LensSeparationMm, 1e-4f, "this wearer's separation is kept");
            Assert.IsTrue(mobile.CalibrationDone);
        }

        private long _keyMs = 1000;

        /// <summary>One volume key press held <paramref name="holdMs"/>, then two frames for the hub to deliver it.</summary>
        /// <summary>The diagnostic log as written so far (the platform still holds the file open).</summary>
        private static List<Newtonsoft.Json.Linq.JObject> DiagLines(MobilePlatform mobile)
        {
            using (var stream = new FileStream(mobile.DiagPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd().Split('\n').Where(l => l.Trim().Length > 0)
                             .Select(Newtonsoft.Json.Linq.JObject.Parse).ToList();
        }

        [UnityTest]
        public IEnumerator Mobile_WalkCheck_WornMarksWithWalkedDistance_NeverStartsARun_LogsEveryStep()
        {
            var keys = new FakeVolumeKeys();
            new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>().Init(keys);
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, wearable: true, walkCheck: true);
            yield return null;
            Assert.IsTrue(mobile.WalkCheck);
            Assert.IsNotNull(mobile.DiagPath, "mobile_runtime.diag.enabled");
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            mobile.BeginWearing();
            fake.Camera = At(boot, 6f, 13f);
            yield return Press(keys, VolumeKey.Up, 200);
            yield return HoldUp(keys, 1200);
            yield return Wait(() => mobile.WearStep == WearStep.DoorCheck, 10, () => $"step {mobile.WearStep}");
            Assert.IsFalse(mobile.Mark(), "no marks before the door check");
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.Done, mobile.WearStep, "no safety briefing: no run follows");
            yield return null;
            var outlines = Outlines(boot);
            Assert.IsTrue(outlines.activeSelf, "outlines stay on to compare with the real doors");
            var dot = outlines.transform.Find("Handle_e_302_door");
            Assert.IsNotNull(dot, "a dot on each registered handle");
            Assert.IsNull(dot.GetComponent<Collider>(), "never in the way of aim rays");
            Assert.Less(Vector3.Distance(dot.position, boot.Building.transform.TransformPoint(new Vector3(2f, 1f, 13.35f))), 1e-3f);
            StringAssert.Contains("보행 정확도", mobile.WearPrompt);

            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(1, mobile.Marks, "short VOL+ = mark 1 (right after the alignment)");
            for (int i = 1; i <= 30; i++) // 3 m down the corridor, 0.1 m a frame
            {
                fake.Camera = At(boot, 6f - i * 0.1f, 13f);
                yield return null;
            }
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(2, mobile.Marks);
            Assert.AreEqual(3.0, mobile.WalkedM, 0.06);
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(FlowState.Calibration, boot.Flow.State, "the walk check never starts a run");
            Assert.IsFalse(mobile.CalibrationDone);

            fake.Tracking = false;
            yield return null;
            yield return null;
            Assert.IsFalse(mobile.Mark(), "no marks while tracking is lost");

            var lines = DiagLines(mobile);
            for (int i = 0; i < lines.Count; i++)
            {
                Assert.AreEqual(i + 1, (int)lines[i]["seq"]);
                Assert.AreEqual(1, (int)lines[i]["schema_version"]);
            }
            var types = lines.Select(l => (string)l["type"]).ToList();
            Assert.AreEqual("session", types[0]);
            Assert.IsTrue((bool)lines[0]["data"]["walk_check"]);
            Assert.AreEqual("demo_3f", (string)lines[0]["data"]["building_id"], "packaged building: id from the zone graph");
            Assert.IsTrue((bool)lines[0]["data"]["wearable"]);
            var align = lines.First(l => (string)l["type"] == "align");
            Assert.IsTrue((bool)align["data"]["ok"]);
            Assert.AreEqual(2.0, (double)align["data"]["baseline_m"], 1e-3);
            Assert.Contains("confirm", types);
            Assert.Contains("flow", types);
            var samples = lines.Where(l => (string)l["type"] == "sample").ToList();
            Assert.IsNull(samples[0]["data"]["fps"], "no frame rate before a whole interval");
            Assert.IsTrue(samples.Skip(1).All(l => (double)l["data"]["fps"] > 0 && (double)l["data"]["max_frame_ms"] > 0),
                          "every later sample has the frame rate (SPEC_MOBILE 11)");
            CollectionAssert.IsSubsetOf(new[] { "put_on", "standing", "door_check", "done" },
                lines.Where(l => (string)l["type"] == "wear").Select(l => (string)l["data"]["step"]).ToList());
            Assert.Greater(types.Count(t => t == "sample"), 2, "a walking sample every sample_interval_s");
            var sample = lines.Last(l => (string)l["type"] == "sample" && (bool)l["data"]["tracking"]);
            Assert.AreEqual(3, ((Newtonsoft.Json.Linq.JArray)sample["data"]["cam"]).Count, "building pose once aligned");
            var marks = lines.Where(l => (string)l["type"] == "mark").ToList();
            Assert.AreEqual(2, marks.Count);
            Assert.AreEqual(1, (int)marks[0]["data"]["index"]);
            Assert.AreEqual(0.0, (double)marks[0]["data"]["since_confirm_m"], 0.06);
            Assert.AreEqual(3.0, (double)marks[1]["data"]["since_confirm_m"], 0.06);
            Assert.AreEqual(3.0, (float)marks[1]["data"]["cam"][0], 0.01, "building x after walking from 6 to 3");
            var lost = lines.Last(l => (string)l["type"] == "track");
            Assert.IsFalse((bool)lost["data"]["tracking"]);
            StringAssert.Contains("tracking lost", (string)lost["data"]["reason"]);
        }

        // ---- touch while worn (L4 4.3, 12/08 causes: touch took the lens view off, NullReference on UI touch) -----

        private static void Touch(UnityEngine.InputSystem.Touchscreen ts, UnityEngine.InputSystem.TouchPhase phase, Vector2 pos) =>
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(ts,
                new UnityEngine.InputSystem.LowLevel.TouchState { touchId = 1, phase = phase, position = pos });

        private static IEnumerator Tap(UnityEngine.InputSystem.Touchscreen ts, Vector2 pos, int heldFrames = 2)
        {
            Touch(ts, UnityEngine.InputSystem.TouchPhase.Began, pos);
            yield return null;
            for (int i = 0; i < heldFrames; i++)
            {
                Touch(ts, UnityEngine.InputSystem.TouchPhase.Moved, pos + new Vector2(3, 2));
                yield return null;
            }
            Touch(ts, UnityEngine.InputSystem.TouchPhase.Ended, pos);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Mobile_Worn_TwentyTouches_KeepTheLensView_NoException()
        {
            var keys = new FakeVolumeKeys();
            new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>().Init(keys);
            // Batch runs have no focused Game view: let the fake touchscreen through anyway (a copy of the settings,
            // so nothing is written to the project).
            // Replacing the settings may destroy the old instance: restore from a copy.
            var restore = Object.Instantiate(UnityEngine.InputSystem.InputSystem.settings);
            var focusFree = Object.Instantiate(restore);
            focusFree.editorInputBehaviorInPlayMode =
                UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            focusFree.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
            UnityEngine.InputSystem.InputSystem.settings = focusFree;
            var ts = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Touchscreen>();
            try
            {
                ts.MakeCurrent();
                var fake = new FakeTracking { Tracking = true };
                Bootstrap boot = null;
                MobilePlatform mobile = null;
                yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, wearable: true);
                yield return null;
                Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
                mobile.BeginWearing();
                fake.Camera = At(boot, 6f, 13f);
                yield return null;
                Assert.AreEqual(WearStep.PutOn, mobile.WearStep);

                // Pushing the phone into the case: 20 presses all over the screen (both lenses, the middle, the corners).
                var spots = new[]
                {
                    new Vector2(Screen.width * 0.25f, Screen.height * 0.5f), new Vector2(Screen.width * 0.75f, Screen.height * 0.5f),
                    new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), new Vector2(5, 5),
                    new Vector2(Screen.width - 5, Screen.height - 5),
                };
                for (int i = 0; i < 20; i++) yield return Tap(ts, spots[i % spots.Length], i % 3);
                Assert.IsTrue(mobile.Wearing, "a touch never takes the lens view off");
                Assert.AreEqual(WearStep.PutOn, mobile.WearStep, "nor moves the wearing step");
                Assert.AreSame(mobile.Lens.UiTexture, UiPanel.RoutedTexture);
                Assert.AreEqual(20, mobile.IgnoredTouches);
                // The 12/08 stack went through BaseRuntimePanel.ScreenToPanel; batch runs have no Game view to deliver
                // pointer events to panels, so ask the panel directly: worn, no screen point lands on the UI.
                var panel = boot.Ui.GetComponent<UIDocument>().rootVisualElement.panel;
                Assert.IsTrue(float.IsNaN(RuntimePanelUtils.ScreenToPanel(panel, spots[2]).x), "worn: touches reach no panel");
                Assert.IsFalse(mobile.AwaitingDoorConfirm);
                Assert.AreEqual(0, boot.Recorder.Events.Count(e => e.Type == EventTypes.Pickup || e.Type == EventTypes.Use));

                // The volume keys still drive the steps.
                yield return Press(keys, VolumeKey.Up, 200);
                Assert.AreEqual(WearStep.LensFit, mobile.WearStep);

                // Lens view off while a finger is on the screen (UI touch routing removed mid-press), then handheld
                // taps: the 12/08 NullReferenceException came from here. The test fails on any logged exception.
                Touch(ts, UnityEngine.InputSystem.TouchPhase.Began, spots[2]);
                yield return null;
                mobile.StopWearing("test: out of the case");
                Touch(ts, UnityEngine.InputSystem.TouchPhase.Moved, spots[2]);
                yield return null;
                Touch(ts, UnityEngine.InputSystem.TouchPhase.Ended, spots[2]);
                yield return null;
                Assert.IsNull(UiPanel.RoutedTexture);
                Assert.IsFalse(float.IsNaN(RuntimePanelUtils.ScreenToPanel(panel, spots[2]).x),
                               "handheld: screen points map to the panel again (no null function)");
                for (int i = 0; i < 3; i++) yield return Tap(ts, spots[i]);
                Assert.AreEqual(21, mobile.IgnoredTouches, "the press that began worn counts; handheld taps do not");
            }
            finally
            {
                UnityEngine.InputSystem.InputSystem.RemoveDevice(ts);
                UnityEngine.InputSystem.InputSystem.settings = restore;
                if (focusFree != null) Object.Destroy(focusFree);
            }
        }

        /// <summary>Volume + held <paramref name="holdMs"/> with the clock running while it is down (long-press steps).</summary>
        private IEnumerator HoldUp(FakeVolumeKeys keys, long holdMs) => Hold(keys, VolumeKey.Up, holdMs);

        private IEnumerator Hold(FakeVolumeKeys keys, VolumeKey key, long holdMs)
        {
            keys.Push(key, true, _keyMs);
            keys.NowMs = _keyMs + holdMs;
            yield return null;
            yield return null;
            keys.Push(key, false, _keyMs + holdMs);
            _keyMs += holdMs + 500;
            keys.NowMs = _keyMs;
            yield return null;
            yield return null;
        }

        private IEnumerator Press(FakeVolumeKeys keys, VolumeKey key, long holdMs)
        {
            keys.Push(key, true, _keyMs);
            keys.Push(key, false, _keyMs + holdMs);
            _keyMs += holdMs + 500;
            keys.NowMs = _keyMs;
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator Mobile_Worn_VolumeKeysDriveChecks_DoorMismatch_ShortLossGoesOn_JumpRealigns()
        {
            var keys = new FakeVolumeKeys();
            new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>().Init(keys);
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, wearable: true);
            yield return null;
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            mobile.BeginWearing();
            fake.Camera = At(boot, 6f, 13f);

            yield return Press(keys, VolumeKey.Up, 1000);
            Assert.AreEqual(WearStep.PutOn, mobile.WearStep, "a 1 s hold is not a short press (and not yet an abort)");
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.LensFit, mobile.WearStep);
            float start = mobile.LensFitting.ValueMm;
            yield return Press(keys, VolumeKey.Down, 200);
            Assert.AreEqual(start - mobile.LensFitting.StepMm, mobile.LensFitting.ValueMm, 1e-4f, "short VOL−: narrower");
            yield return Press(keys, VolumeKey.Up, 900);
            Assert.AreEqual(WearStep.LensFit, mobile.WearStep, "0.9 s: neither short nor done");
            Assert.AreEqual(start - mobile.LensFitting.StepMm, mobile.LensFitting.ValueMm, 1e-4f);
            yield return HoldUp(keys, 1200);
            Assert.AreEqual(WearStep.Standing, mobile.WearStep, "VOL+ held lens_fit.done_hold_s: looks single");
            if (mobile.DiagPath != null)
            {
                var fitLine = DiagLines(mobile).LastOrDefault(l => (string)l["type"] == "lens_fit");
                Assert.IsNotNull(fitLine);
                Assert.AreEqual(start - mobile.LensFitting.StepMm, (float)fitLine["data"]["end_mm"], 1e-3f);
            }
            yield return Wait(() => mobile.WearStep == WearStep.DoorCheck, 10, () => $"step {mobile.WearStep}");

            // The outline sits off the real door: short VOL− → out of the case, tap A/B again.
            yield return Press(keys, VolumeKey.Down, 200);
            Assert.IsFalse(mobile.Wearing);
            Assert.IsFalse(mobile.AwaitingWearChecks);
            Assert.AreEqual(0, mobile.AlignmentStep);
            Assert.IsFalse(mobile.TrackedSpace.Ready);
            Assert.IsFalse(Outlines(boot).activeSelf);

            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            mobile.BeginWearing();
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.DoorCheck, mobile.WearStep, "lens fit and standing height already done");
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.Briefing, mobile.WearStep);
            yield return Press(keys, VolumeKey.Up, 200);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}");

            // Tracking lost while worn: stop where you are; the wearing state and the alignment stay (L4 4.6).
            fake.Tracking = false;
            yield return null;
            yield return null;
            Assert.IsTrue(mobile.Wearing, "still in the case");
            Assert.AreEqual(WearStep.Done, mobile.WearStep);
            StringAssert.Contains("멈추세요", mobile.WearPrompt);
            Assert.AreEqual(PauseReason.TrackingHold, boot.Flow.PauseReasons);
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.Done, mobile.WearStep);
            fake.Tracking = true;
            yield return null;
            yield return null;
            Assert.AreEqual(PauseReason.None, boot.Flow.PauseReasons, "back at the same place: the run goes on");
            Assert.AreEqual("", mobile.WearPrompt);

            // Lost again and back 1 m away: the map is off the floor, out of the case and A/B again.
            var stood = fake.Camera;
            fake.Tracking = false;
            yield return null;
            fake.Camera = At(boot, 7f, 13f);
            fake.Tracking = true;
            yield return null;
            yield return null;
            Assert.IsTrue(mobile.Wearing, "still in the case");
            Assert.AreEqual(WearStep.Off, mobile.WearStep);
            StringAssert.Contains("제자리에 멈추세요", mobile.WearPrompt);
            Assert.AreEqual(PauseReason.TrackingHold, boot.Flow.PauseReasons);
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.Off, mobile.WearStep, "keys do nothing until the phone is out and realigned");
            fake.Camera = stood;
            yield return null;
            mobile.StopWearing("test: out of the case");
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            Assert.IsTrue(mobile.AwaitingWearChecks);
            mobile.BeginWearing();
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.DoorCheck, mobile.WearStep, "after a realign the door check comes back");
            Assert.AreEqual(PauseReason.TrackingHold, boot.Flow.PauseReasons);
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.Done, mobile.WearStep, "briefing was given before this run");
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(PauseReason.None, boot.Flow.PauseReasons);
            Assert.AreEqual(FlowState.Tutorial, boot.Flow.State);
        }

        // ---- one way out (L4 4.4): volume − held → confirm → end screen → menu ------------------------------------

        /// <summary>A fake touchscreen that reaches the platform in batch runs (no focused Game view).</summary>
        private static IEnumerator WithTouchscreen(Func<UnityEngine.InputSystem.Touchscreen, IEnumerator> body)
        {
            var restore = Object.Instantiate(UnityEngine.InputSystem.InputSystem.settings);
            var focusFree = Object.Instantiate(restore);
            focusFree.editorInputBehaviorInPlayMode =
                UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            focusFree.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
            UnityEngine.InputSystem.InputSystem.settings = focusFree;
            var ts = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Touchscreen>();
            ts.MakeCurrent();
            try { yield return body(ts); }
            finally
            {
                UnityEngine.InputSystem.InputSystem.RemoveDevice(ts);
                UnityEngine.InputSystem.InputSystem.settings = restore;
                if (focusFree != null) Object.Destroy(focusFree);
            }
        }

        [UnityTest]
        public IEnumerator Mobile_Abort_VolumeDownHeld_ConfirmGoesOnOrStops_EndScreenThenMenu()
        {
            var keys = new FakeVolumeKeys();
            new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>().Init(keys);
            yield return WithTouchscreen(ts => AbortFlow(keys, ts));
        }

        private IEnumerator AbortFlow(FakeVolumeKeys keys, UnityEngine.InputSystem.Touchscreen ts)
        {
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, wearable: true);
            int menus = 0;
            mobile.GoToMenu = () => menus++;
            boot.Mobile.End.TouchUnlockS = 0.5f;
            long hold = (long)(mobile.InputConfig.AbortHoldS * 1000) + 300;
            yield return null;
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            mobile.BeginWearing();
            fake.Camera = At(boot, 6f, 13f);

            // PutOn: volume − held opens the confirmation and pauses; volume + goes on where it was.
            yield return Hold(keys, VolumeKey.Down, hold);
            Assert.IsTrue(mobile.AbortConfirmOpen);
            Assert.AreEqual(PauseReason.AbortConfirm, boot.Lifecycle.Pause, "paused while asking (I14)");
            StringAssert.Contains("멈출까요", mobile.WearPrompt);
            Assert.AreEqual(WearStep.PutOn, mobile.WearStep);
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.IsFalse(mobile.AbortConfirmOpen);
            Assert.IsNull(boot.Lifecycle.Pause, "the confirmation's pause is released");
            Assert.AreEqual(WearStep.PutOn, mobile.WearStep, "volume + answered the question, not the step");
            Assert.IsTrue(mobile.Wearing);

            // Volume + held is never an abort (it is the lens fit's "looks single" and the spray key).
            yield return Hold(keys, VolumeKey.Up, hold);
            Assert.IsFalse(mobile.AbortConfirmOpen);

            // LensFit: same, the separation is untouched by the answer.
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.LensFit, mobile.WearStep);
            float mm = mobile.LensFitting.ValueMm;
            yield return Hold(keys, VolumeKey.Down, hold);
            Assert.IsTrue(mobile.AbortConfirmOpen);
            Assert.AreEqual(mm, mobile.LensFitting.ValueMm, 1e-4f, "the hold did not narrow the lenses");
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(mm, mobile.LensFitting.ValueMm, 1e-4f);
            Assert.AreEqual(WearStep.LensFit, mobile.WearStep);
            yield return HoldUp(keys, 1200);
            yield return Wait(() => mobile.WearStep == WearStep.DoorCheck, 10, () => $"step {mobile.WearStep}");
            yield return Press(keys, VolumeKey.Up, 200);
            yield return Press(keys, VolumeKey.Up, 200);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}");

            // Training: stop. The run ends as the trainee's own stop, the end screen stays worn until it unlocks.
            yield return Hold(keys, VolumeKey.Down, hold);
            Assert.IsTrue(mobile.AbortConfirmOpen);
            Assert.IsFalse(mobile.InputEnabled, "paused while asking");
            yield return Press(keys, VolumeKey.Down, 200);
            Assert.IsFalse(mobile.AbortConfirmOpen);
            Assert.AreEqual(FlowState.Aborted, boot.Flow.State);
            var abort = boot.Recorder.Events.Single(e => e.Type == EventTypes.Abort);
            Assert.AreEqual("trainee", (string)abort.Data["by"]);
            Assert.AreEqual("trainee_request", (string)abort.Data["reason"]);
            Assert.IsTrue(mobile.EndShown);
            Assert.IsTrue(mobile.Wearing, "the end screen shows in the case");
            yield return null;
            StringAssert.Contains("멈췄습니다", mobile.WearPrompt);
            yield return Tap(ts, new Vector2(Screen.width / 2f, Screen.height / 2f));
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(0, menus, "nothing leaves before end.touch_unlock_s");
            Assert.IsTrue(mobile.Wearing);
            yield return new WaitForSecondsRealtime(0.6f);
            yield return null;
            StringAssert.Contains("메뉴로", mobile.WearPrompt);
            yield return Tap(ts, new Vector2(Screen.width / 2f, Screen.height / 2f));
            Assert.AreEqual(1, menus, "a touch after the unlock leaves for the menu");
            Assert.IsFalse(mobile.Wearing);
            if (mobile.DiagPath != null)
            {
                var results = DiagLines(mobile).Where(l => (string)l["type"] == "abort").Select(l => (string)l["data"]["result"]).ToList();
                CollectionAssert.AreEqual(new[] { "open", "continue", "open", "continue", "open", "stop" }, results);
            }
        }

        [UnityTest]
        public IEnumerator Mobile_Abort_DuringLensTuning_LeavesWithoutSaving()
        {
            var keys = new FakeVolumeKeys();
            new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>().Init(keys);
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, wearable: true);
            int menus = 0;
            mobile.GoToMenu = () => menus++;
            boot.Mobile.End.TouchUnlockS = 0.2f;
            long hold = (long)(mobile.InputConfig.AbortHoldS * 1000) + 300;
            yield return null;
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            mobile.BeginWearing(tuneLens: true);
            var tuning = mobile.LensTuning;
            Assert.IsTrue(tuning.Active);
            int saved = 0;
            tuning.Saved += _ => saved++;
            float scale = tuning.Value(0);

            yield return Hold(keys, VolumeKey.Down, hold);
            Assert.IsTrue(mobile.AbortConfirmOpen, "volume − held asks, it does not save (it used to)");
            Assert.IsTrue(tuning.Active);
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.IsFalse(mobile.AbortConfirmOpen);
            Assert.AreEqual(scale, tuning.Value(0), 1e-6f, "the answer was not a +");
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(scale + mobile.Lens.Config.Calibration.Steps.Scale, tuning.Value(0), 1e-5f, "keys tune again");
            yield return HoldUp(keys, 1200);
            Assert.AreEqual(1, tuning.Index, "volume + held: next value");

            yield return Hold(keys, VolumeKey.Down, hold);
            yield return Hold(keys, VolumeKey.Down, hold); // held again: stop
            Assert.IsFalse(tuning.Active);
            Assert.AreEqual(0, saved);
            Assert.IsTrue(mobile.EndShown);
            yield return new WaitForSecondsRealtime(0.3f);
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(1, menus, "volume + on the unlocked end screen leaves for the menu");
        }

        [UnityTest]
        public IEnumerator Mobile_AlignmentLostWorn_TouchAfterUnlock_TakesTheLensViewOff()
        {
            var keys = new FakeVolumeKeys();
            new GameObject("VolumeKeys").AddComponent<VolumeKeyHub>().Init(keys);
            yield return WithTouchscreen(ts => AlignLostFlow(ts));
        }

        private IEnumerator AlignLostFlow(UnityEngine.InputSystem.Touchscreen ts)
        {
            var fake = new FakeTracking { Tracking = true };
            Bootstrap boot = null;
            MobilePlatform mobile = null;
            yield return LaunchMobile(fake, (b, m) => { boot = b; mobile = m; }, wearable: true);
            boot.Mobile.End.TouchUnlockS = 0.5f;
            yield return null;
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            mobile.BeginWearing();
            fake.Camera = At(boot, 6f, 13f);
            mobile.WearConfirm();
            mobile.LensFitDone();
            yield return Wait(() => mobile.WearStep == WearStep.DoorCheck, 10, () => $"step {mobile.WearStep}");
            mobile.WearConfirm();
            Assert.IsTrue(mobile.TrackedSpace.Aligned);

            fake.Tracking = false;
            yield return null;
            yield return null;
            fake.Camera = At(boot, 7f, 13f); // 1 m during the loss: the map no longer sits on the floor
            fake.Tracking = true;
            yield return null;
            yield return null;
            Assert.AreEqual(WearStep.Off, mobile.WearStep);
            Assert.IsTrue(mobile.Wearing);
            yield return Tap(ts, new Vector2(Screen.width / 2f, Screen.height / 2f));
            Assert.IsTrue(mobile.Wearing, "pushing the phone out of the case does not count yet");
            yield return new WaitForSecondsRealtime(0.6f);
            yield return null;
            StringAssert.Contains("화면을 누른 뒤", mobile.WearPrompt);
            yield return Tap(ts, new Vector2(Screen.width / 2f, Screen.height / 2f));
            Assert.IsFalse(mobile.Wearing, "after the unlock a touch is the instructor taking the phone out");
            Assert.IsFalse(mobile.EndShown, "no run ended: back to A/B, not the menu");
        }
    }
}
