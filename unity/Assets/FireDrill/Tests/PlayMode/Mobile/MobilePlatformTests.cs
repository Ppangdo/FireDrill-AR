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
        public IEnumerator Mobile_HandAim_SpraysOnlyWhileTheHandIsSeen()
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

            Assert.AreSame(mobile, boot.Platform.Input as IAimSource);
            Assert.IsFalse(mobile.SprayHeld);
            Assert.IsTrue(mobile.TryGetAimRay(out var centre));
            Assert.Less(Vector3.Angle(mobile.Camera.transform.forward, centre.direction), 0.1f, "no hand: screen centre");

            var aim = new Ray(new Vector3(1f, 1f, 1f), Vector3.right);
            mobile.SetHandAim(true, aim);
            Assert.IsTrue(mobile.SprayHeld, "squeezing with the extinguisher");
            Assert.IsTrue(mobile.TryGetAimRay(out var r));
            Assert.AreEqual(aim.origin, r.origin);
            Assert.AreEqual(aim.direction, r.direction);
            yield return new WaitForSecondsRealtime(mobile.InputConfig.ObservationMaxGapS + 0.15f);
            Assert.IsFalse(mobile.SprayHeld, "no hand report for observation_max_gap_s: the spray stops");
            Assert.IsTrue(mobile.TryGetAimRay(out var back));
            Assert.Less(Vector3.Angle(mobile.Camera.transform.forward, back.direction), 0.1f);
            mobile.SetHandAim(false, aim);
            Assert.IsFalse(mobile.SprayHeld, "an open hand only aims");
            mobile.ClearHandAim();
            Assert.IsFalse(mobile.HandAimFresh);
        }

        // ---- head case (SPEC_MOBILE 3 ④⑤, 5, 6, 7) ------------------------

        private static GameObject Outlines(Bootstrap boot) => boot.Building.transform.Find("DoorOutlines").gameObject;

        [UnityTest]
        public IEnumerator Mobile_Worn_ChecksRunInTheCase_ThenTutorial_WithLensViewAndHandChoice()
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

            // ⑤ standing height: camera 1.7 m above the placed floor − the case offset from mobile_lens.json (6.2).
            fake.Camera = At(boot, 6f, 13f);
            mobile.WearConfirm();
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
            StringAssert.Contains("볼륨 버튼을 2초", mobile.WearPrompt);
            Assert.AreEqual(FlowState.Calibration, boot.Flow.State);
            mobile.WearConfirm();
            Assert.AreEqual(WearStep.Done, mobile.WearStep);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}, paused {boot.Flow.PauseReasons}");
            Assert.AreEqual(1.7f - offset, mobile.Head.Y, 0.01f);
            yield return null;
            Assert.AreEqual("", mobile.WearPrompt);

            // Dialogue choice by a hand press on the choice (gaze dwell is the other way: WearableDisplayTests).
            var root = boot.Ui.GetComponent<UIDocument>().rootVisualElement;
            yield return Wait(() => mobile.Gaze != null && mobile.Gaze.InputEnabled && mobile.Gaze.ChoiceCount == 1, 5,
                              () => $"gaze {mobile.Gaze?.InputEnabled}, choices {mobile.Gaze?.ChoiceCount}");
            var button = root.Q("choices").Q<Button>();
            var hand = new FakeHandPointer { Visible = true };
            mobile.Gaze.Hand = hand;
            int picked = -1;
            var how = ChoiceSource.Gaze;
            mobile.Gaze.Selected += (i, source) => { picked = i; how = source; };
            yield return Wait(() =>
            {
                var size = root.panel.visualTree.layout.size;
                var c = button.worldBound.center;
                hand.Ray = mobile.Camera.ViewportPointToRay(new Vector3(c.x / size.x, 1f - c.y / size.y, 0f));
                hand.TimestampNs = (long)(Time.realtimeSinceStartupAsDouble * 1e9);
                bool done = picked >= 0;
                hand.Pressed = true; // first frame unpressed, then the press edge
                return done;
            }, 5, () => "no hand choice");
            Assert.AreEqual(0, picked);
            Assert.AreEqual(ChoiceSource.Hand, how);
            var line = root.Q<Label>("line");
            yield return Wait(() => line.text.StartsWith("직접 걸어서 이동하고"), 5, () => "line: " + line.text);
            StringAssert.Contains("손으로 쥐어", line.text, "worn hint, not WASD or touch");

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
            Assert.AreEqual(WearStep.Done, mobile.WearStep, "standing height, door check and briefing are kept");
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
        public IEnumerator Mobile_Worn_VolumeKeysDriveChecks_DoorMismatchAndTrackingLossRealign()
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
            Assert.AreEqual(WearStep.Standing, mobile.WearStep);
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
            Assert.AreEqual(WearStep.DoorCheck, mobile.WearStep, "standing height already measured");
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.Briefing, mobile.WearStep);
            yield return Press(keys, VolumeKey.Up, 200);
            yield return Wait(() => boot.Flow.State == FlowState.Tutorial, 10, () => $"state {boot.Flow.State}");

            // Tracking lost while worn: stop where you are; keys do nothing until the phone is out and realigned.
            fake.Tracking = false;
            yield return null;
            yield return null;
            Assert.IsTrue(mobile.Wearing, "still in the case");
            Assert.AreEqual(WearStep.Off, mobile.WearStep);
            StringAssert.Contains("제자리에 멈추세요", mobile.WearPrompt);
            Assert.IsTrue((boot.Flow.PauseReasons & PauseReason.TrackingLost) != 0);
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.Off, mobile.WearStep);

            fake.Tracking = true;
            yield return null;
            mobile.StopWearing("test: out of the case");
            Assert.IsTrue(mobile.TryAlign(Vector3.zero, new Vector3(0, 0, 2f)));
            Assert.IsTrue(mobile.AwaitingWearChecks);
            mobile.BeginWearing();
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.DoorCheck, mobile.WearStep, "after a realign the door check comes back");
            Assert.AreEqual(PauseReason.Realigning, boot.Flow.PauseReasons);
            yield return Press(keys, VolumeKey.Up, 200);
            Assert.AreEqual(WearStep.Done, mobile.WearStep, "briefing was given before this run");
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual(PauseReason.None, boot.Flow.PauseReasons);
            Assert.AreEqual(FlowState.Tutorial, boot.Flow.State);
        }
    }
}
