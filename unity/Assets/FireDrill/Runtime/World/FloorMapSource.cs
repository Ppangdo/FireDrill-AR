using System.Collections.Generic;
using System.IO;
using System.Linq;
using FireDrill.Core;

namespace FireDrill.Runtime
{
    /// <summary>Where the building map comes from: zone_graph.json (PC, demo building) or the instructor's registered
    /// floor map converted to a zone graph (SPEC_MOBILE 4.3). Bootstrap and the mobile adapter only see this interface.</summary>
    public interface IFloorMapSource
    {
        ZoneGraph Graph { get; }
        /// <summary>Scenario for <see cref="Graph"/>; null = the config set's scenario.json.</summary>
        Scenario Scenario { get; }
        /// <summary>Real floor corners A and B in building coordinates [x, z]; false when the map has none (PC).</summary>
        bool TryGetAnchors(out Vec2 a, out Vec2 b);
        /// <summary>Phrase replacements [from, to] that put this floor's place names into on-screen texts (empty on PC).</summary>
        IReadOnlyList<List<string>> TextReplace { get; }
        /// <summary>Doorway centres within this distance of a wall line cut a gap in it (registered maps: the jamb
        /// midpoint lies inside the real wall, not on either zone's outline). 0 = exact (PC).</summary>
        float DoorGapSnapM { get; }
        /// <summary>Where the instructor put the fire (building coordinates), or null: the fire zone's centre.</summary>
        Vec3? FirePos { get; }
        /// <summary>A door as registered (jamb floor points and lintel height, building coordinates), for the outline the
        /// instructor compares with the real door after A/B. False: draw it from the zone graph.</summary>
        bool TryGetDoorFrame(string edgeId, out Vec3 jambLeft, out Vec3 jambRight, out float topY);
    }

    /// <summary>The config set's zone_graph.json. Anchors come from mobile_runtime.json when there is one.</summary>
    public sealed class ConfigFloorMapSource : IFloorMapSource
    {
        private readonly MobileRuntimeConfig.AlignmentSettings _alignment;

        public ConfigFloorMapSource(ConfigSet config, MobileRuntimeConfig.AlignmentSettings alignment = null)
        {
            Graph = config.Graph;
            _alignment = alignment;
        }

        public ZoneGraph Graph { get; }
        public Scenario Scenario => null;
        public IReadOnlyList<List<string>> TextReplace => System.Array.Empty<List<string>>();
        public float DoorGapSnapM => 0f;
        public Vec3? FirePos => null;

        public bool TryGetDoorFrame(string edgeId, out Vec3 jambLeft, out Vec3 jambRight, out float topY)
        {
            jambLeft = jambRight = default;
            topY = 0f;
            return false;
        }

        public bool TryGetAnchors(out Vec2 a, out Vec2 b)
        {
            a = _alignment?.AnchorA ?? default;
            b = _alignment?.AnchorB ?? default;
            return _alignment != null;
        }
    }

    /// <summary>A source backed by a floor map: the old phone registration, or a version downloaded from the server.</summary>
    public abstract class FloorMapSourceBase : IFloorMapSource
    {
        public FloorMap Map { get; }
        public ZoneGraph Graph { get; }
        public Scenario Scenario { get; }
        public IReadOnlyList<List<string>> TextReplace { get; }
        public float DoorGapSnapM { get; }
        public Vec3? FirePos => Map.Fire.Pos;

        protected FloorMapSourceBase(FloorMap map, ZoneGraph graph, Scenario scenario, MobileRuntimeConfig.FloorMapSettings settings,
                                     string startZone, string errandZone)
        {
            Map = map;
            Graph = graph;
            Scenario = scenario;
            TextReplace = Places(settings?.TextReplace, graph, startZone, errandZone, scenario.Fire?.OriginZone);
            DoorGapSnapM = settings?.DoorGapSnapM ?? 0f;
        }

        public bool TryGetAnchors(out Vec2 a, out Vec2 b)
        {
            a = Map.Anchors.A.Pos.Xz;
            b = Map.Anchors.B.Pos.Xz;
            return true;
        }

        public bool TryGetDoorFrame(string edgeId, out Vec3 jambLeft, out Vec3 jambRight, out float topY)
        {
            var e = Map.Edges.FirstOrDefault(x => x.Id == edgeId);
            jambLeft = e?.JambLeft ?? default;
            jambRight = e?.JambRight ?? default;
            topY = e?.TopY ?? 0f;
            return e?.TopY != null;
        }

        /// <summary>mobile_runtime.json floor_map.text_replace with {return_zone}, {errand_zone} and {fire_zone}
        /// filled in by this floor's zone names.</summary>
        private static IReadOnlyList<List<string>> Places(List<List<string>> template, ZoneGraph graph,
                                                          string startZone, string errandZone, string fireZone)
        {
            if (template == null) return System.Array.Empty<List<string>>();
            string Name(string zoneId) => zoneId == null ? "" : graph.Zone(zoneId).Name;
            var names = new Dictionary<string, string>
            {
                ["{return_zone}"] = Name(startZone),
                ["{errand_zone}"] = Name(errandZone),
                ["{fire_zone}"] = Name(fireZone),
            };
            var result = new List<List<string>>();
            foreach (var pair in template)
            {
                if (pair == null || pair.Count != 2 || string.IsNullOrEmpty(pair[0])) continue;
                string to = names.Aggregate(pair[1], (s, kv) => s.Replace(kv.Key, kv.Value));
                result.Add(new List<string> { pair[0], to });
            }
            return result;
        }
    }

    /// <summary>
    /// The instructor's saved floor_map.json (persistentDataPath/floormap on the phone). The zone graph comes from
    /// FloorMapConverter, the scenario from <see cref="FloorMapScenario"/> with scenario.json as the template, and
    /// A/B from the map (A is the origin, B lies on +Z). <see cref="Open"/> never throws for a bad map: it reports
    /// what is missing so the menu can show it before training.
    /// </summary>
    public sealed class RegisteredFloorMapSource : FloorMapSourceBase
    {
        public FloorMapScenario Plan { get; }

        private RegisteredFloorMapSource(FloorMap map, FloorMapScenario plan, ZoneGraph graph, MobileRuntimeConfig.FloorMapSettings settings)
            : base(map, graph, plan.Scenario, settings, plan.StartZone, plan.ErrandZone) => Plan = plan;

        /// <summary>Reads and converts the map. Returns null with <paramref name="problems"/> when the file is missing,
        /// unreadable or not ready for training; problems are one line each, for the instructor.</summary>
        public static RegisteredFloorMapSource Open(string floorMapPath, ConfigSet config, MobileRuntimeConfig mobile,
                                                    out List<string> problems, out List<string> notes)
        {
            problems = new List<string>();
            notes = new List<string>();
            if (!File.Exists(floorMapPath)) { problems.Add("저장된 층 지도가 없습니다"); return null; }
            FloorMap map;
            try { map = FloorMap.Parse(File.ReadAllText(floorMapPath)); }
            catch (FloorMapException e) { problems.Add($"{Path.GetFileName(floorMapPath)}: {e.Message}"); return null; }
            catch (IOException e) { problems.Add($"{Path.GetFileName(floorMapPath)}: {e.Message}"); return null; }

            var plan = FloorMapScenario.Build(map, config.Scenario, config.Graph);
            notes.AddRange(plan.Notes);
            problems.AddRange(plan.Issues.Select(i => i.ToString()));
            if (!plan.Ready) return null;

            ZoneGraph graph;
            try { graph = FloorMapConverter.ToZoneGraph(map, plan.Scenario); }
            catch (FloorMapException e) { problems.AddRange(e.Issues.Select(i => i.ToString())); return null; }
            catch (ZoneGraphException e) { problems.Add("zone_graph: " + e.Message); return null; }

            // The tutorial names the start and errand zones: an editor default ("방 3") would be said aloud.
            foreach (var zone in map.Zones.Where(z => z.Id == plan.StartZone || z.Id == plan.ErrandZone))
                if (zone.Name == FloorMapScenario.DefaultZoneName(zone.Type, zone.Id))
                    notes.Add($"{zone.Id} 이름이 기본값 \"{zone.Name}\" 그대로라 튜토리얼에서 그대로 읽힙니다 (구역 버튼 > 마지막 이름 바꾸기)");
            return new RegisteredFloorMapSource(map, plan, graph, mobile?.FloorMap);
        }
    }
}
