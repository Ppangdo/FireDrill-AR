using System;
using System.IO;
using System.Linq;
using FireDrill.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FireDrill.Tests
{
    /// <summary>L4 4.9: the phone's own check of a downloaded map (I4). The server's real answer is checked in
    /// PlayMode (MapDownloadTests); here the bundle is built from the contract examples and then damaged.</summary>
    public class MapBundleTests
    {
        const string Id = "fm_demo_3f";

        static JObject Bundle()
        {
            var text = File.ReadAllText(Path.Combine(CoreTestData.RepoDir, "contracts", "examples", "floor_map.demo_3f.json"));
            var map = FloorMap.Parse(text);
            return new JObject
            {
                ["schema_version"] = 1,
                ["name"] = "본관 3층",
                ["floor_map"] = JObject.Parse(text),
                ["scenarios"] = new JArray(JObject.Parse(CoreTestData.ConfigText("scenario.json"))),
                ["files"] = new JArray(),
                ["zone_graph"] = JObject.Parse(FloorMapConverter.ToZoneGraphJson(map)),
                ["buttons"] = new JArray(Button("btn_door", "e_301_door"), Button("btn_door2", "e_301_door"),
                                         Button("btn_obj", map.Objects[0].Id)),
                ["editor_state"] = new JObject { ["draft"] = new JObject { ["anything"] = 1 } },
            };
        }

        static JObject Button(string id, string target) => new JObject { ["button_id"] = id, ["target_id"] = target, ["label"] = "라벨" };

        static int Version => (int)Bundle()["floor_map"]["version"];

        static string Error(JObject bundle, string id = Id, int? version = null) =>
            Assert.Throws<FloorMapException>(() => MapBundle.Parse(bundle.ToString(), id, version ?? Version)).Message;

        [Test]
        public void Good_GivesMapScenarioGraphAndCheckableDoors()
        {
            var b = MapBundle.Parse(Bundle().ToString(), Id, Version);
            Assert.AreEqual("본관 3층", b.Name);
            Assert.AreEqual("s_demo_fire", b.Scenario.Id);
            Assert.AreEqual(b.Map.BuildingId, b.Graph.Data.BuildingId);
            Assert.AreEqual(3, b.Buttons.Count);
            CollectionAssert.AreEqual(new[] { "e_301_door", "e_302_door", "e_303_door", "e_stair_b", "e_stair_a" }, b.CheckableEdges,
                                      "every door, no openings, whatever the buttons are");
            CollectionAssert.IsEmpty(b.Notes);
        }

        /// <summary>What the web editor uploads (L1): A and B are not along an axis, there is no tutorial, editor_state is full.</summary>
        [Test]
        public void WebEditorUpload_IsReadAndTrainedOn()
        {
            var bundle = JObject.Parse(File.ReadAllText(Path.Combine(CoreTestData.RepoDir, "contracts", "examples", "floor_map_draft.min.bundle.json")));
            string id = (string)bundle["floor_map"]["floor_map_id"];
            var map = FloorMap.Parse(bundle["floor_map"].ToString());
            var scenario = FireDrillJson.Deserialize<Scenario>(bundle["scenarios"][0].ToString());
            bundle["zone_graph"] = JObject.Parse(FloorMapConverter.ToZoneGraphJson(map, scenario));
            bundle["buttons"] = new JArray();
            var b = MapBundle.Parse(bundle.ToString(), id, (int)bundle["floor_map"]["version"]);
            CollectionAssert.IsEmpty(b.Notes);
            CollectionAssert.IsEmpty(FloorMapConverter.CheckScenario(b.Map, b.Scenario).Select(i => i.ToString()));
            Assert.AreEqual(b.Map.Edges.Count(e => e.Type == EdgeType.Door), b.CheckableEdges.Count);
            var spawn = b.Scenario.PlayerSpawn.Pos;
            Assert.AreEqual(b.Map.Zones.Single(z => z.Spawn != null).Id, b.Graph.ZoneAt(spawn), "starts inside the drawn room");
        }

        [Test]
        public void ZoneGraph_RoundingPasses_OneChangedValueBlocks()
        {
            var bundle = Bundle();
            var point = bundle["zone_graph"]["zones"][0]["polygon"][0];
            double x = (double)point[0];
            point[0] = x + 0.0004;
            Assert.DoesNotThrow(() => MapBundle.Parse(bundle.ToString(), Id, Version));
            point[0] = x + 0.01;
            StringAssert.Contains("맵 변환 불일치", Error(bundle));

            bundle = Bundle();
            bundle["zone_graph"]["edges"][0]["type"] = "opening";
            StringAssert.Contains("zone_graph.edges[0].type", Error(bundle));

            bundle = Bundle();
            ((JArray)bundle["zone_graph"]["zones"][0]["objects"]).Add(new JObject { ["id"] = "o_x" });
            StringAssert.Contains("zone_graph.zones[0].objects", Error(bundle));

            bundle = Bundle();
            bundle["zone_graph"]["edges"][0]["new_field"] = 1;
            StringAssert.Contains("폰 쪽에 없음", Error(bundle));
        }

        [Test]
        public void ZoneGraph_AbsentAndNullOptionalFieldsAreTheSame()
        {
            var bundle = Bundle();
            foreach (JObject e in bundle["zone_graph"]["edges"])
                foreach (var key in e.Properties().Where(p => p.Value.Type == JTokenType.Null).Select(p => p.Name).ToList()) e.Remove(key);
            Assert.DoesNotThrow(() => MapBundle.Parse(bundle.ToString(), Id, Version));
        }

        [Test]
        public void WrongMapVersionSchemaOrScenarioCount_Block()
        {
            StringAssert.Contains("요청한", Error(Bundle(), "fm_other"));
            StringAssert.Contains("요청한", Error(Bundle(), Id, Version + 1));
            var bundle = Bundle();
            bundle["schema_version"] = 2;
            StringAssert.Contains("schema_version", Error(bundle));
            bundle = Bundle();
            bundle["scenarios"] = new JArray();
            StringAssert.Contains("0개", Error(bundle));
            foreach (var key in new[] { "floor_map", "zone_graph", "buttons", "files", "name" })
            {
                bundle = Bundle();
                bundle.Remove(key);
                StringAssert.Contains(key, Error(bundle));
            }
            bundle = Bundle();
            ((JObject)bundle["floor_map"]["anchors"]).Remove("B");
            StringAssert.Contains("floor_map", Error(bundle));
            Assert.Throws<FloorMapException>(() => MapBundle.Parse("not json", Id, 1));
        }

        [Test]
        public void PhotoMissingFromFiles_OrUnsafeName_Blocks()
        {
            var bundle = Bundle();
            bundle["floor_map"]["anchors"]["A"]["photo"] = "a.jpg";
            StringAssert.Contains("a.jpg", Error(bundle));
            bundle["files"] = new JArray("a.jpg");
            Assert.DoesNotThrow(() => MapBundle.Parse(bundle.ToString(), Id, Version));
            foreach (var bad in new[] { "../a.jpg", "x/a.jpg", "a.jpg\n", "a.exe" })
            {
                bundle["files"] = new JArray("a.jpg", bad);
                StringAssert.Contains("사진 이름", Error(bundle));
            }
        }

        [Test]
        public void ButtonsWithoutTarget_AreLeftOutAndTold()
        {
            var bundle = Bundle();
            var opening = bundle["floor_map"]["edges"].FirstOrDefault(e => (string)e["type"] != "door");
            var buttons = (JArray)bundle["buttons"];
            buttons.Add(Button("btn_gone", "o_gone"));
            if (opening != null) buttons.Add(Button("btn_open", (string)opening["id"]));
            var b = MapBundle.Parse(bundle.ToString(), Id, Version);
            Assert.AreEqual(3, b.Buttons.Count);
            Assert.AreEqual(opening != null ? 2 : 1, b.Notes.Count, string.Join("\n", b.Notes));
            StringAssert.Contains("o_gone", b.Notes[0]);
        }

        [Test]
        public void SameContent_IgnoresButtonsOnly()
        {
            var a = Bundle();
            var b = Bundle();
            b["buttons"] = new JArray();
            Assert.IsTrue(MapBundle.SameContent(a.ToString(), b.ToString()));
            b["floor_map"]["created_at"] = "2027-01-01T00:00:00Z";
            Assert.IsFalse(MapBundle.SameContent(a.ToString(), b.ToString()));
            Assert.IsFalse(MapBundle.SameContent("damaged", b.ToString()));
        }

        [Test]
        public void Issues_CarryTheSameCodesAsThePythonCheck()
        {
            var map = FloorMap.Parse(Bundle()["floor_map"].ToString());
            string Code(Action<FloorMap> change, string path)
            {
                var m = map.Clone();
                change(m);
                return FloorMapConverter.Check(m).First(i => i.Path == path).Code;
            }
            Assert.AreEqual("edge_same_zone", Code(m => m.Edges[0].To = m.Edges[0].From, "$.edges[0].to"));
            Assert.AreEqual("edge_side_missing", Code(m => m.Edges[0].To = "z_none", "$.edges[0].to"));
            Assert.AreEqual("no_exit", Code(m => m.Zones.ForEach(z => z.Type = ZoneType.Room), "$.zones"));
            Assert.AreEqual("door_handle_missing", Code(m => m.Edges[0].Handle = null, "$.edges[0].handle"));
            var near = FloorMapGeometry.AnchorClearance(map, 1000f)[0];
            Assert.AreEqual(("anchor_near_door", "warn"), (near.Code, near.Level));
        }
    }
}
