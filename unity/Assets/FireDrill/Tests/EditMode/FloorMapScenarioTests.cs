using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;
using FireDrill.Runtime;
using NUnit.Framework;

namespace FireDrill.Tests
{
    /// <summary>Training on the instructor's registered floor (SPEC_MOBILE 4.3): scenario.json as the template, every
    /// place from the map, and the map source Bootstrap trains on.</summary>
    public class FloorMapScenarioTests
    {
        static string Example(string name) => Path.Combine(CoreTestData.RepoDir, "contracts", "examples", name);
        /// <summary>The PC demo building registered by hand: the derived scenario must give back the template's places.</summary>
        static FloorMap Demo() => FloorMap.Parse(File.ReadAllText(Example("floor_map.demo_3f.json")));
        /// <summary>A floor as the phone registers it: rooms a wall apart, door centres inside the walls.</summary>
        static FloorMap Sample() => FloorMap.Parse(File.ReadAllText(Example("floor_map.sample_floor.json")));

        static FloorMapScenario Build(FloorMap map, Scenario template = null) =>
            FloorMapScenario.Build(map, template ?? CoreTestData.Scenario(), CoreTestData.Graph());

        static string Issues(FloorMapScenario plan) => string.Join("\n", plan.Issues.Select(i => i.ToString()));

        [Test]
        public void DemoFloor_GivesBackTheTemplatePlaces()
        {
            var template = CoreTestData.Scenario();
            var plan = Build(Demo(), template);
            Assert.IsTrue(plan.Ready, Issues(plan));
            CollectionAssert.IsEmpty(plan.Notes);
            var s = plan.Scenario;
            Assert.AreEqual(template.Id, s.Id);
            Assert.AreEqual(template.BuildingId, s.BuildingId);
            Assert.AreEqual(template.PlayerSpawn.Pos, s.PlayerSpawn.Pos);
            Assert.AreEqual(template.PlayerSpawn.Yaw, s.PlayerSpawn.Yaw);
            Assert.AreEqual(template.RetrySpawn.Pos, s.RetrySpawn.Pos);
            Assert.AreEqual(template.Fire.OriginZone, s.Fire.OriginZone);
            Assert.AreEqual(template.Fire.FireAtS, s.Fire.FireAtS);
            Assert.AreEqual(template.Fire.RetryFireAtS, s.Fire.RetryFireAtS);
            CollectionAssert.AreEqual(template.DoorEvents.Select(e => (e.Edge, e.AtS, e.Action)), s.DoorEvents.Select(e => (e.Edge, e.AtS, e.Action)));
            Assert.AreEqual(template.Tutorial.ErrandObject, s.Tutorial.ErrandObject);
            Assert.AreEqual(template.Tutorial.ReturnZone, s.Tutorial.ReturnZone);
            Assert.AreEqual(template.Tutorial.StartNode, s.Tutorial.StartNode);
            CollectionAssert.AreEqual(template.Npcs.Select(n => (n.Id, n.Name, n.Persona, n.InitialAction, n.Spawn, n.HomeZone)),
                                      s.Npcs.Select(n => (n.Id, n.Name, n.Persona, n.InitialAction, n.Spawn, n.HomeZone)));
            CollectionAssert.AreEqual(template.Cues.Select(c => (c.Cue, c.AtS)), s.Cues.Select(c => (c.Cue, c.AtS)));
            Assert.AreEqual(template.TimeoutS, s.TimeoutS);
            CollectionAssert.IsEmpty(FloorMapConverter.CheckScenario(Demo(), s).Select(i => i.ToString()));
        }

        [Test]
        public void SampleFloor_TakesEveryPlaceFromTheMap()
        {
            var plan = Build(Sample());
            Assert.IsTrue(plan.Ready, Issues(plan));
            var s = plan.Scenario;
            Assert.AreEqual("s_demo_fire", s.Id, "app_config.scenario_id still matches");
            Assert.AreEqual("sample_floor", s.BuildingId);
            Assert.AreEqual(new Vec3(5, 0, 2.5f), s.PlayerSpawn.Pos);
            Assert.AreEqual(new Vec3(5, 0, 2.5f), s.RetrySpawn.Pos);
            Assert.AreEqual(270f, s.PlayerSpawn.Yaw);
            Assert.AreEqual("z_room_3", s.Fire.OriginZone);
            Assert.AreEqual(20f, s.Fire.FireAtS);
            CollectionAssert.IsEmpty(s.InitialDoors, "each door keeps its registered door_open");
            // The template's fire-room door bursting open at 38 s is the registered fire room's door here.
            CollectionAssert.AreEqual(new[] { ("e_door_3", 38f, Scenario.DoorAction.BurstOpen) },
                                      s.DoorEvents.Select(e => (e.Edge, e.AtS, e.Action)));
            CollectionAssert.IsEmpty(s.BlockedEdges);
            CollectionAssert.IsEmpty(s.TuningTargets, "tuning targets name demo corridors");
            Assert.AreEqual("o_document_1", s.Tutorial.ErrandObject);
            Assert.AreEqual("z_room_1", s.Tutorial.ReturnZone);
            Assert.AreEqual("z_room_1", plan.StartZone);
            Assert.AreEqual("z_room_2", plan.ErrandZone);
            var minji = s.Npcs.Single(n => n.Id == "npc_minji");
            Assert.AreEqual(("민지", NpcAction.Freeze, "z_room_1", new Vec3(6.5f, 0, 4)), (minji.Name, minji.InitialAction, minji.HomeZone, minji.Spawn));
            var junho = s.Npcs.Single(n => n.Id == "npc_junho");
            Assert.AreEqual(("준호", NpcAction.GoElevator, "z_elevator_lobby_1"), (junho.Name, junho.InitialAction, junho.HomeZone));
            CollectionAssert.AreEqual(new[] { "데모 건물에는 있고 이 층에는 없는 물건: 화재경보기, 수건, 수도꼭지, 가방, 휴대폰" }, plan.Notes);

            var graph = FloorMapConverter.ToZoneGraph(Sample(), s);
            Assert.AreEqual("z_room_1", graph.ZoneAt(s.PlayerSpawn.Pos));
            Assert.IsNull(graph.ZoneAt(new Vec3(2.1f, 0, 2.45f)), "door centre lies inside the wall, between the outlines");
        }

        [Test]
        public void MissingRegistrations_AreIssues_InPlainWords()
        {
            var map = Sample();
            map.Zones.Single(z => z.Id == "z_room_1").Spawn = null;
            map.Objects.RemoveAll(o => o.Kind == ObjectKind.Document);
            map.Fire = new FloorFire { OriginZone = "" };
            map.Npcs.RemoveAll(n => n.Id == "npc_minji");
            var plan = Build(map);
            Assert.IsFalse(plan.Ready);
            var text = Issues(plan);
            StringAssert.Contains("$.zones: 출발점이 없습니다", text);
            StringAssert.Contains("$.objects: 심부름 서류가 없습니다", text);
            StringAssert.Contains("$.fire.origin_zone: 불 나는 곳이 없습니다", text);
            StringAssert.Contains("$.npcs: npc_minji(민지) 위치가 없습니다", text);
            Assert.AreEqual(1, plan.Issues.Count(i => i.Path == "$.fire.origin_zone"), "no second, cryptic \"unknown zone\" line\n" + text);
            Assert.AreEqual("$.zones", plan.Issues[0].Path, "registration steps first");
        }

        [Test]
        public void ElevatorNpc_NeedsAnElevatorButton()
        {
            var map = Sample();
            map.Objects.RemoveAll(o => o.Kind == ObjectKind.ElevatorButton);
            var plan = Build(map);
            Assert.IsFalse(plan.Ready);
            StringAssert.Contains("npc_junho(준호)는 엘리베이터로 갑니다: 물건 버튼에서 엘리베이터 버튼을 등록하세요", Issues(plan));

            var template = CoreTestData.Scenario();
            template.Npcs.Single(n => n.Id == "npc_junho").InitialAction = NpcAction.Evacuate;
            Assert.IsTrue(Build(map, template).Ready, "no elevator NPC, no button needed");
        }

        [Test]
        public void DoorEvents_FollowTheRegisteredFireZone()
        {
            var map = Sample();
            map.Fire = new FloorFire { OriginZone = "z_room_2" };
            Assert.AreEqual(new[] { "e_door_2" }, Build(map).Scenario.DoorEvents.Select(e => e.Edge).ToArray());

            // A fire zone without a door (the lobby has an opening only): the event is left out and said so.
            map.Fire = new FloorFire { OriginZone = "z_elevator_lobby_1" };
            var plan = Build(map);
            Assert.IsTrue(plan.Ready, Issues(plan));
            CollectionAssert.IsEmpty(plan.Scenario.DoorEvents);
            Assert.IsTrue(plan.Notes.Any(n => n.Contains("e_303_door") && n.Contains("불 나는 곳에 문이 없음")), string.Join("\n", plan.Notes));

            // A template event on a door that is not the fire room's has no counterpart on another floor.
            var template = CoreTestData.Scenario();
            template.DoorEvents.Add(new Scenario.DoorEvent { Edge = "e_302_door", AtS = 50, Action = Scenario.DoorAction.Close });
            plan = Build(Sample(), template);
            Assert.IsTrue(plan.Ready, Issues(plan));
            CollectionAssert.AreEqual(new[] { "e_door_3" }, plan.Scenario.DoorEvents.Select(e => e.Edge));
            Assert.IsTrue(plan.Notes.Any(n => n.StartsWith("문 이벤트 close(50초, e_302_door)")), string.Join("\n", plan.Notes));
        }

        // ── the map source Bootstrap trains on ─────────────────────────────────

        static string WriteSample(FloorMap map)
        {
            var dir = Path.Combine(CoreTestData.RepoDir, "out", "editmode");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "floor_map.json");
            File.WriteAllText(path, map.ToJson());
            return path;
        }

        [Test]
        public void RegisteredSource_ConvertsAndFillsPlaceNames()
        {
            var config = ConfigSet.Load();
            var mobile = MobileRuntimeConfig.Load(config.Directory);
            var source = RegisteredFloorMapSource.Open(WriteSample(Sample()), config, mobile, out var problems, out var notes);
            Assert.IsNotNull(source, string.Join("\n", problems));
            CollectionAssert.IsEmpty(problems);
            Assert.AreEqual(1, notes.Count, string.Join("\n", notes));

            Assert.IsTrue(source.TryGetAnchors(out var a, out var b));
            Assert.AreEqual(new Vec2(0, 0), a);
            Assert.AreEqual(new Vec2(0, 3), b);
            Assert.AreEqual(new Vec3(6, 0, 11), source.FirePos);
            Assert.AreEqual(mobile.FloorMap.DoorGapSnapM, source.DoorGapSnapM);
            Assert.IsTrue(source.TryGetDoorFrame("e_door_1", out var left, out var right, out var top));
            Assert.AreEqual((new Vec3(2.1f, 0, 2.0f), new Vec3(2.1f, 0, 2.9f), 2.05f), (left, right, top));
            Assert.IsFalse(source.TryGetDoorFrame("e_opening_1", out _, out _, out _), "openings have no frame");

            // Demo place names in the tutorial become this floor's zone names.
            string Say(string text) => source.TextReplace.Aggregate(text, (t, p) => t.Replace(p[0], p[1]));
            Assert.AreEqual("아, 마침 실습실 A에 있구나. 강의실 B에 서류가 있는데 좀 가져다줄래?",
                            Say(config.Dialogue.Nodes["intro_1"].Text));
            StringAssert.EndsWith("서류는 강의실 B에 있습니다.", Say(config.Dialogue.Nodes["intro_2"].Text));
            Assert.AreEqual("선배, 교수님 서류 찾으세요? 강의실 B에 있어요. 가져오면 처음 있던 곳(실습실 A)으로 돌아오세요.",
                            Say(config.Dialogue.Nodes["npc_minji_idle"].Text));
            Assert.AreEqual("서류를 들고 처음 있던 곳(실습실 A)으로 돌아가세요.", Say("서류를 들고 302호 실습실로 돌아가세요."));
            foreach (var pair in source.TextReplace) StringAssert.DoesNotContain("{", pair[1], "every placeholder is filled");

            config.UseFloorMap(source.Graph, source.Scenario);
            Assert.AreSame(source.Graph, config.Graph);
            Assert.AreSame(source.Scenario, config.Scenario);
            Assert.AreEqual("sample_floor", config.App.BuildingId, "the session names the map's building");
        }

        [Test]
        public void RegisteredSource_NotReady_ListsWhatIsMissing_AndDefaultNames()
        {
            var config = ConfigSet.Load();
            var mobile = MobileRuntimeConfig.Load(config.Directory);
            Assert.IsNull(RegisteredFloorMapSource.Open(Path.Combine(CoreTestData.RepoDir, "out", "editmode", "none.json"),
                                                        config, mobile, out var problems, out _));
            CollectionAssert.AreEqual(new[] { "저장된 층 지도가 없습니다" }, problems);

            var map = Sample();
            map.Objects.RemoveAll(o => o.Kind == ObjectKind.Document);
            Assert.IsNull(RegisteredFloorMapSource.Open(WriteSample(map), config, mobile, out problems, out _));
            StringAssert.Contains("심부름 서류가 없습니다", string.Join("\n", problems));

            map = Sample();
            var start = map.Zones.Single(z => z.Id == "z_room_1");
            start.Name = FloorMapScenario.DefaultZoneName(start.Type, start.Id);
            Assert.AreEqual("방 1", start.Name);
            Assert.IsNotNull(RegisteredFloorMapSource.Open(WriteSample(map), config, mobile, out problems, out var notes));
            Assert.IsTrue(notes.Any(n => n.StartsWith("z_room_1 이름이 기본값 \"방 1\"")), string.Join("\n", notes));
        }

        [Test]
        public void UseFloorMap_RejectsAnotherScenarioId()
        {
            var config = ConfigSet.Load();
            var plan = Build(Sample());
            var graph = FloorMapConverter.ToZoneGraph(Sample(), plan.Scenario);
            plan.Scenario.Id = "s_other";
            Assert.Throws<ConfigException>(() => config.UseFloorMap(graph, plan.Scenario));
            Assert.Throws<ConfigException>(() => config.UseFloorMap(graph, null), "scenario.json names demo_3f");
            Assert.AreEqual("demo_3f", config.Graph.Data.BuildingId, "a rejected map changes nothing");
        }
    }
}
