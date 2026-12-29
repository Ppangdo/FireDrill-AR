using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using NUnit.Framework;
using UnityEngine;

namespace FireDrill.Tests
{
    /// <summary>SPEC_MOBILE 4.3–4.4: floor_map contract, conversion to zone_graph, two-point alignment and A/B order check.</summary>
    public class FloorMapTests
    {
        static string ExamplePath => Path.Combine(CoreTestData.RepoDir, "contracts", "examples", "floor_map.demo_3f.json");
        static FloorMap Example() => FloorMap.Parse(File.ReadAllText(ExamplePath));
        static readonly AlignmentLimits Limits = new AlignmentLimits(1.0f, 0.15f);

        static IEnumerable<string> Paths(IEnumerable<FloorMapIssue> issues) => issues.Select(i => i.Path);

        // ── contract and conversion ────────────────────────────────────────────

        [Test]
        public void Example_PassesMapAndScenarioChecks()
        {
            var m = Example();
            CollectionAssert.IsEmpty(FloorMapConverter.Check(m).Select(i => i.ToString()));
            CollectionAssert.IsEmpty(FloorMapConverter.CheckScenario(m, CoreTestData.Scenario()).Select(i => i.ToString()));
        }

        [Test]
        public void Example_RoundTripsThroughJson()
        {
            var m = Example();
            string once = m.ToJson();
            Assert.AreEqual(once, FloorMap.Parse(once).ToJson());
            StringAssert.DoesNotContain("\"width\"", once, "derived fields must not be written");
        }

        [Test]
        public void Anchors_WriteSchemaKeys_AndOldLowerCaseFilesStillLoad()
        {
            var schema = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(
                Path.Combine(CoreTestData.RepoDir, "contracts", "schemas", "floor_map.schema.json")));
            var allowed = ((Newtonsoft.Json.Linq.JObject)schema["properties"]["anchors"]["properties"]).Properties()
                .Select(p => p.Name).ToList();
            var required = schema["properties"]["anchors"]["required"].Select(t => (string)t).ToList();

            var m = Example();
            var written = (Newtonsoft.Json.Linq.JObject)Newtonsoft.Json.Linq.JObject.Parse(m.ToJson())["anchors"];
            var keys = written.Properties().Select(p => p.Name).ToList();
            CollectionAssert.AreEquivalent(allowed, keys, "anchors keys must be exactly the schema's (additionalProperties false)");
            CollectionAssert.IsSubsetOf(required, keys);
            CollectionAssert.Contains(keys, "A");
            CollectionAssert.Contains(keys, "B");

            // A file written before the fix (keys "a"/"b") still reads, with the same points.
            written.Add("a", written["A"]); written.Remove("A");
            written.Add("b", written["B"]); written.Remove("B");
            var root = Newtonsoft.Json.Linq.JObject.Parse(m.ToJson());
            root["anchors"] = written;
            var old = FloorMap.Parse(root.ToString());
            Assert.AreEqual(m.Anchors.A.Pos, old.Anchors.A.Pos);
            Assert.AreEqual(m.Anchors.B.Pos, old.Anchors.B.Pos);
            StringAssert.Contains("\"A\":", old.ToJson(), "re-saving an old file writes the schema keys");
        }

        [Test]
        public void Conversion_PassesZoneGraphLoad_AndReproducesDemoGraph()
        {
            var g = FloorMapConverter.ToZoneGraph(Example(), CoreTestData.Scenario());
            var demo = CoreTestData.Graph();
            Assert.AreEqual(demo.Data.BuildingId, g.Data.BuildingId);
            Assert.AreEqual(demo.Data.Anchors["B"], g.Data.Anchors["B"]);
            CollectionAssert.AreEqual(demo.Zones.Select(z => z.Id), g.Zones.Select(z => z.Id));
            foreach (var (a, b) in demo.Zones.Zip(g.Zones, (a, b) => (a, b)))
            {
                Assert.AreEqual(a.Type, b.Type, a.Id);
                CollectionAssert.AreEqual(a.Polygon, b.Polygon, a.Id);
                Assert.AreEqual(a.Spawn, b.Spawn, a.Id);
                CollectionAssert.AreEqual(a.Objects.Select(o => (o.Id, o.Kind)), b.Objects.Select(o => (o.Id, o.Kind)), a.Id);
                for (int i = 0; i < a.Objects.Count; i++) AssertNear(a.Objects[i].Pos, b.Objects[i].Pos, a.Objects[i].Id);
            }
            CollectionAssert.AreEqual(demo.Edges.Select(e => e.Id), g.Edges.Select(e => e.Id));
            foreach (var (a, b) in demo.Edges.Zip(g.Edges, (a, b) => (a, b)))
            {
                Assert.AreEqual(a.Width, b.Width, 1e-4, a.Id);
                Assert.AreEqual(a.Center.X, b.Center.X, 1e-4, a.Id);
                Assert.AreEqual(a.Center.Z, b.Center.Z, 1e-4, a.Id);
                Assert.AreEqual(a.WallAxis, b.WallAxis, a.Id);
                Assert.AreEqual(a.Type, b.Type, a.Id);
                Assert.AreEqual((a.From, a.To), (b.From, b.To), a.Id);
                Assert.AreEqual(a.DoorOpen, b.DoorOpen, a.Id);
                Assert.AreEqual(a.SideFromHandle, b.SideFromHandle, a.Id);
                Assert.AreEqual(a.Handle.HasValue, b.Handle.HasValue, a.Id);
                if (a.Handle.HasValue) AssertNear(a.Handle.Value, b.Handle.Value, a.Id);
            }
        }

        [Test]
        public void Conversion_CentreIsJambMidpoint_WidthIsDistance_AxisIsNearer()
        {
            var m = Example();
            var door = m.Edges[0];
            door.JambLeft = new Vec3(1.0f, 0.01f, 1.0f);
            door.JambRight = new Vec3(1.6f, -0.01f, 1.8f); // slanted wall, mostly along z
            door.Handle = new Vec3(1.5f, 1f, 1.7f);
            m.Edges = new List<FloorEdge> { door };
            var e = FloorMapConverter.ToZoneGraph(m).Edges[0];
            Assert.AreEqual(1.3f, e.Center.X, 1e-4);
            Assert.AreEqual(1.4f, e.Center.Z, 1e-4);
            Assert.AreEqual(1.0f, e.Width, 1e-4);
            Assert.AreEqual(WallAxis.Z, e.WallAxis);
        }

        [TestCase("from", "$.edges[0].from")]
        [TestCase("side", "$.edges[0].side_from_handle")]
        [TestCase("handle", "$.edges[0].handle")]
        [TestCase("object_zone", "$.objects[2].zone")]
        [TestCase("npc_zone", "$.npcs[1].zone")]
        [TestCase("fire", "$.fire.origin_zone")]
        [TestCase("check", "$.checks[0].target")]
        [TestCase("clockwise", "$.zones[1].polygon")]
        [TestCase("duplicate", "$.zones[2].id")]
        [TestCase("anchor_b", "$.anchors.B.pos")]
        [TestCase("no_exit", "$.zones")]
        public void BrokenReference_ThrowsWithFieldPath(string breakWhat, string path)
        {
            var m = Example();
            switch (breakWhat)
            {
                case "from": m.Edges[0].From = "z_nope"; break;
                case "side": m.Edges[0].SideFromHandle = "z_lab_302"; break;
                case "handle": m.Edges[0].Handle = null; break;
                case "object_zone": m.Objects[2].Zone = "z_nope"; break;
                case "npc_zone": m.Npcs[1].Zone = "z_nope"; break;
                case "fire": m.Fire.OriginZone = "z_nope"; break;
                case "check": m.Checks[0].Target = "e_nope"; break;
                case "clockwise": m.Zones[1].Polygon.Reverse(); break;
                case "duplicate": m.Zones[2].Id = "z_corr_s"; break;
                case "anchor_b": m.Anchors.B.Pos = new Vec3(0, 0, 19); break;
                case "no_exit": foreach (var z in m.Zones.Where(z => z.Type == ZoneType.Exit)) z.Type = ZoneType.Stair; break;
            }
            CollectionAssert.Contains(Paths(FloorMapConverter.Check(m)), path);
            var ex = Assert.Throws<FloorMapException>(() => FloorMapConverter.ToZoneGraphJson(m));
            StringAssert.Contains(path, ex.Message);
        }

        [Test]
        public void ScenarioReferences_ListEveryMissingItem()
        {
            var m = Example();
            m.Objects.RemoveAll(o => o.Id == "o_document");
            m.Edges.RemoveAll(e => e.Id == "e_303_door");
            m.Npcs.RemoveAll(n => n.Id == "npc_junho");
            var paths = Paths(FloorMapConverter.CheckScenario(m, CoreTestData.Scenario())).ToList();
            CollectionAssert.Contains(paths, "scenario.tutorial.errand_object");
            CollectionAssert.Contains(paths, "scenario.initial_doors.e_303_door");
            CollectionAssert.Contains(paths, "scenario.door_events[0].edge");
            CollectionAssert.Contains(paths, "$.npcs");
            var ex = Assert.Throws<FloorMapException>(() => FloorMapConverter.ToZoneGraphJson(m, CoreTestData.Scenario()));
            Assert.GreaterOrEqual(ex.Issues.Count, 4);
            Assert.DoesNotThrow(() => FloorMapConverter.ToZoneGraphJson(m), "without a scenario the map itself is still valid");
        }

        /// <summary>Same rules as TrainingLifecycle.Check: found with the map, not when a student is about to start.</summary>
        [Test]
        public void ScenarioDoorsAndNpcs_MustBeWhatTheEngineCanRun()
        {
            var m = Example();
            var s = CoreTestData.Scenario();
            string opening = m.Edges.First(e => e.Type == EdgeType.Opening).Id;
            s.DoorEvents[0].Edge = opening;
            s.Npcs[0].Spawn = new Vec3(500, 0, 500);
            s.BlockedEdges.Clear();
            s.BlockedEdges.Add(opening); // an opening can be blocked
            CollectionAssert.AreEquivalent(new[] { "scenario.door_events[0].edge", "scenario.npcs[0].spawn" },
                                           Paths(FloorMapConverter.CheckScenario(m, s)));
        }

        [Test]
        public void ScenarioFireZone_MustMatchRegisteredFire()
        {
            var m = Example();
            m.Fire.OriginZone = "z_room_301";
            CollectionAssert.Contains(Paths(FloorMapConverter.CheckScenario(m, CoreTestData.Scenario())), "$.fire.origin_zone");
        }

        [Test]
        public void Parse_UnknownOrMissingField_NamesThePath()
        {
            string json = File.ReadAllText(ExamplePath);
            var ex = Assert.Throws<FloorMapException>(() => FloorMap.Parse(json.Replace("\"movable\": true, \"zone\": \"z_corr_s\"", "\"movable\": true, \"colour\": 1, \"zone\": \"z_corr_s\"")));
            StringAssert.Contains("objects[0]", ex.Message);
            ex = Assert.Throws<FloorMapException>(() => FloorMap.Parse(json.Replace("\"device\":", "\"devise\":")));
            StringAssert.Contains("dev", ex.Message);
        }

        [Test]
        public void AnchorClearance_FlagsDoorsNextToAnchors()
        {
            var m = Example();
            var near = Paths(FloorMapGeometry.AnchorClearance(m, 1.0f)).ToList();
            CollectionAssert.Contains(near, "$.edges[6].jamb_left", "e_stair_b is 0.4 m from A");
            Assert.IsFalse(near.Any(p => p.StartsWith("$.edges[0]")));
            var independent = FloorMapGeometry.IndependentDoors(m, 1.0f).Select(e => e.Id).ToList();
            CollectionAssert.Contains(independent, "e_301_door");
            CollectionAssert.DoesNotContain(independent, "e_stair_b");
        }

        [Test]
        public void SaveGate_NeedsAnIndependentDoor_AndReturnsTheZoneGraph()
        {
            var m = Example();
            CollectionAssert.IsEmpty(FloorMapConverter.CheckForSave(m, CoreTestData.Scenario(), 1.0f, out var json).Select(i => i.ToString()));
            Assert.DoesNotThrow(() => ZoneGraph.Load(json));

            // Move A next to every door: the alignment would only repeat itself, nothing independent is left to check.
            var issues = FloorMapConverter.CheckForSave(m, null, 30f, out json);
            CollectionAssert.Contains(Paths(issues), "$.edges");
            Assert.IsNull(json);
        }

        // ── two-point alignment ────────────────────────────────────────────────

        static readonly (Vec3 origin, float yawDeg)[] Poses =
        {
            (new Vec3(0, 0, 0), 0), (new Vec3(1.2f, -1.35f, 3.4f), 37), (new Vec3(-5, 0.2f, 2), 180), (new Vec3(3, -1.5f, -7), -123.5f),
        };

        [Test]
        public void YawTransform_MatchesUnityRotation_AndInverts()
        {
            var points = new[] { new Vec3(0, 0, 3.138f), new Vec3(2, 1.9f, 4.55f), new Vec3(-1.4f, 0.4f, -2) };
            foreach (var (origin, yawDeg) in Poses)
            {
                var t = new YawTransform(origin, yawDeg * System.Math.PI / 180);
                var rot = Quaternion.Euler(0, yawDeg, 0);
                foreach (var p in points)
                {
                    var w = t.ToWorld(p);
                    var unity = rot * new Vector3(p.X, p.Y, p.Z) + new Vector3(origin.X, origin.Y, origin.Z);
                    AssertNear(new Vec3(unity.x, unity.y, unity.z), w, $"yaw {yawDeg}");
                    AssertNear(p, t.ToBuilding(w), $"inverse yaw {yawDeg}");
                }
            }
        }

        [Test]
        public void Solve_RecoversPose_FromTappedAnchors()
        {
            const float baseline = 3.138f;
            foreach (var (origin, yawDeg) in Poses)
            {
                var truth = new YawTransform(origin, yawDeg * System.Math.PI / 180);
                var a = truth.ToWorld(new Vec3(0, 0, 0));
                var b = truth.ToWorld(new Vec3(0, 0, baseline));
                var r = TwoPointAlignment.Solve(a, b, baseline, Limits);
                Assert.AreEqual(AlignmentStatus.Ok, r.Status);
                Assert.AreEqual(0, r.BaselineErrorM, 1e-4);
                var door = new Vec3(2, 1.9f, 4.55f);
                AssertNear(truth.ToWorld(door), r.Transform.ToWorld(door), $"yaw {yawDeg}");
                AssertNear(door, r.Transform.ToBuilding(truth.ToWorld(door)), $"inverse yaw {yawDeg}");
            }
        }

        [Test]
        public void Solve_RejectsShortBaseline_HeightStep_AndDistanceMismatch()
        {
            var a = new Vec3(1, -1.4f, 2);
            Assert.AreEqual(AlignmentStatus.BaselineTooShort, TwoPointAlignment.Solve(a, a + new Vec3(0.6f, 0, 0.6f), null, Limits).Status);
            Assert.AreEqual(AlignmentStatus.HeightMismatch, TwoPointAlignment.Solve(a, a + new Vec3(0, 0.3f, 3), null, Limits).Status);
            Assert.AreEqual(AlignmentStatus.Ok, TwoPointAlignment.Solve(a, a + new Vec3(0, 0.1f, 3), null, Limits).Status, "registration has no saved baseline");
            Assert.AreEqual(AlignmentStatus.Ok, TwoPointAlignment.Solve(a, a + new Vec3(0, 0, 3.268f), 3.138f, Limits).Status, "11/28: 13 cm off is within 15 cm");
            var r = TwoPointAlignment.Solve(a, a + new Vec3(0, 0, 3.4f), 3.138f, Limits);
            Assert.AreEqual(AlignmentStatus.BaselineMismatch, r.Status);
            Assert.AreEqual(0.262f, r.BaselineErrorM, 1e-4);
        }

        [Test]
        public void SwappedAnchors_PassDistance_ButIndependentDoorCatchesIt()
        {
            const float baseline = 3.138f;
            var truth = new YawTransform(new Vec3(0.5f, -1.4f, 1), 25 * System.Math.PI / 180);
            var realA = truth.ToWorld(new Vec3(0, 0, 0));
            var realB = truth.ToWorld(new Vec3(0, 0, baseline));
            var door = new[]
            {
                new StructureObservation(new Vec3(1.6f, 0, 1.3f), truth.ToWorld(new Vec3(1.6f, 0, 1.3f))),
                new StructureObservation(new Vec3(1.6f, 0, 2.05f), truth.ToWorld(new Vec3(1.6f, 0, 2.05f))),
            };

            var swapped = TwoPointAlignment.Solve(realB, realA, baseline, Limits);
            Assert.AreEqual(AlignmentStatus.Ok, swapped.Status, "distance alone cannot see the swap");

            var check = TwoPointAlignment.CheckOrder(realB, realA, door, 0.3f);
            Assert.AreEqual(OrderVerdict.Swapped, check.Verdict);
            Assert.Less(check.ErrorIfSwappedM, 1e-3f);
            Assert.Greater(check.ErrorAsTappedM, 1f);

            Assert.AreEqual(OrderVerdict.Consistent, TwoPointAlignment.CheckOrder(realA, realB, door, 0.3f).Verdict);
            var moved = door.Select(d => new StructureObservation(d.Building, d.World + new Vec3(0.8f, 0, 0))).ToArray();
            Assert.AreEqual(OrderVerdict.Mismatch, TwoPointAlignment.CheckOrder(realA, realB, moved, 0.3f).Verdict);
        }

        static void AssertNear(Vec3 expected, Vec3 actual, string what, float tol = 1e-4f)
        {
            Assert.That(Vec3.Distance(expected, actual), Is.LessThan(tol), $"{what}: expected {expected}, got {actual}");
        }
    }
}
