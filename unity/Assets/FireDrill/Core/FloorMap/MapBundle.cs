using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FireDrill.Core
{
    /// <summary>I4 button pair: which IoT button stands on which object (o_) or door handle (e_).</summary>
    public sealed class MapButton
    {
        [JsonProperty(Required = Required.Always)] public string ButtonId { get; set; }
        [JsonProperty(Required = Required.Always)] public string TargetId { get; set; }
        [JsonProperty(Required = Required.Always)] public string Label { get; set; }
    }

    /// <summary>
    /// One downloaded map version (docs/v2 I4, contracts/schemas/map_bundle.schema.json) after the phone's own check
    /// (L4 4.9): the requested map and version, A/B present, and the zone graph this Core converts from the floor map
    /// equal to the one the server made. Run on download and again on every read from the cache.
    /// </summary>
    public sealed class MapBundle
    {
        public const int SchemaVersion = 1;
        /// <summary>The server keeps the uploaded decimals, this side rounds to 0.1 mm and stores floats.</summary>
        public const double GraphToleranceM = 1e-3;
        const int MaxDifferences = 5;

        static readonly Regex MapId = new Regex(@"\Afm_[a-z0-9_]+\z");
        static readonly Regex Photo = new Regex(@"\A[A-Za-z0-9_.-]+\.(jpg|png)\z");

        public string Name { get; private set; }
        public FloorMap Map { get; private set; }
        public Scenario Scenario { get; private set; }
        public ZoneGraph Graph { get; private set; }
        /// <summary>Guide photo names; also safe as local file names.</summary>
        public IReadOnlyList<string> Files { get; private set; }
        /// <summary>Pairs whose target is in this version.</summary>
        public IReadOnlyList<MapButton> Buttons { get; private set; }
        /// <summary>What was left out (one Korean line each).</summary>
        public IReadOnlyList<string> Notes { get; private set; }

        /// <summary>Doors the trainee can check by waiting in front of them: every door (I14 RunContext.checkable_edges, I8 RUN_START).</summary>
        public IReadOnlyList<string> CheckableEdges => Map.Edges.Where(e => e.Type == EdgeType.Door).Select(e => e.Id).ToList();

        /// <summary>A map id is a folder name in the cache and part of the request path.</summary>
        public static bool IsMapId(string id) => id != null && MapId.IsMatch(id);

        /// <summary>Reads and checks the I4 answer. Throws <see cref="FloorMapException"/> listing what is wrong.</summary>
        public static MapBundle Parse(string json, string floorMapId, int version)
        {
            JObject root;
            try { root = ReadObject(json); }
            catch (JsonException e) { throw new FloorMapException("$", e.Message); }

            if (!(root["schema_version"] is JValue sv) || sv.Type != JTokenType.Integer || (int)sv != SchemaVersion)
                throw new FloorMapException("$.schema_version", $"이 앱은 schema_version {SchemaVersion}만 읽습니다");
            var bundle = new MapBundle
            {
                Name = Read<string>(root, "name"),
                Map = Read<FloorMap>(root, "floor_map"),
                Files = Read<List<string>>(root, "files"),
            };
            var scenarios = Read<List<Scenario>>(root, "scenarios");
            var pairs = Read<List<MapButton>>(root, "buttons");
            if (!(root["zone_graph"] is JObject serverGraph)) throw new FloorMapException("$.zone_graph", "없습니다");

            var map = bundle.Map;
            var issues = new List<FloorMapIssue>();
            if (map.FloorMapId != floorMapId || map.Version != version)
                issues.Add(new FloorMapIssue("$.floor_map", $"요청한 {floorMapId} v{version}이 아니라 {map.FloorMapId} v{map.Version}입니다"));
            if (scenarios.Count != 1) issues.Add(new FloorMapIssue("$.scenarios", $"시나리오가 {scenarios.Count}개입니다 (1개여야 합니다)"));
            foreach (var file in bundle.Files)
                if (file == null || !Photo.IsMatch(file)) issues.Add(new FloorMapIssue("$.files", $"사진 이름이 잘못됐습니다: \"{file}\""));
            foreach (var (name, photo) in new[] { ("A", map.Anchors.A.Photo), ("B", map.Anchors.B.Photo) })
                if (photo != null && !bundle.Files.Contains(photo))
                    issues.Add(new FloorMapIssue($"$.floor_map.anchors.{name}.photo", $"사진 \"{photo}\"가 묶음에 없습니다", "file_missing"));
            if (issues.Count > 0) throw new FloorMapException(issues);
            bundle.Scenario = scenarios[0];

            string own = FloorMapConverter.ToZoneGraphJson(map, bundle.Scenario); // throws with every reference problem
            var differences = Differences(serverGraph, ReadObject(own));
            if (differences.Count > 0)
                throw new FloorMapException(differences.Select(d => new FloorMapIssue("zone_graph" + d.path, "맵 변환 불일치: " + d.what)).ToList());
            try { bundle.Graph = ZoneGraph.Load(own); }
            catch (ZoneGraphException e) { throw new FloorMapException("zone_graph", e.Message); }

            var notes = new List<string>();
            var targets = new HashSet<string>(map.Objects.Select(o => o.Id)
                .Concat(map.Edges.Where(e => e.Type == EdgeType.Door && e.Handle != null).Select(e => e.Id)));
            foreach (var b in pairs.Where(b => !targets.Contains(b.TargetId)))
                notes.Add($"버튼 {b.Label}({b.ButtonId})의 대상 {b.TargetId}이(가) 이 맵에 없어 뺐습니다");
            bundle.Buttons = pairs.Where(b => targets.Contains(b.TargetId)).ToList();
            bundle.Notes = notes;
            return bundle;
        }

        /// <summary>Same floor map, scenario and photos: only the button pairs (not versioned) may differ. False means
        /// the server gives other content under the same version, e.g. after its database was replaced.</summary>
        public static bool SameContent(string jsonA, string jsonB)
        {
            JObject a, b;
            try { a = ReadObject(jsonA); b = ReadObject(jsonB); }
            catch (JsonException) { return false; }
            return new[] { "floor_map", "scenarios", "files" }.All(k => JToken.DeepEquals(a[k], b[k]));
        }

        static T Read<T>(JObject root, string key)
        {
            var token = root[key];
            if (token == null || token.Type == JTokenType.Null) throw new FloorMapException("$." + key, "없습니다");
            try { return token.ToObject<T>(JsonSerializer.Create(FireDrillJson.Settings)); }
            catch (JsonException e) { throw new FloorMapException("$." + key, e.Message); }
        }

        /// <summary>Timestamps stay text (JObject.Parse would turn created_at into a date).</summary>
        static JObject ReadObject(string json)
        {
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None })
                return JObject.Load(reader);
        }

        // ── zone graph comparison ──────────────────────────────────────────────

        static List<(string path, string what)> Differences(JToken server, JToken own)
        {
            var found = new List<(string, string)>();
            Compare("", server, own, found);
            return found;
        }

        static void Compare(string path, JToken server, JToken own, List<(string, string)> found)
        {
            if (found.Count >= MaxDifferences) return;
            bool noServer = server == null || server.Type == JTokenType.Null, noOwn = own == null || own.Type == JTokenType.Null;
            if (noServer && noOwn) return; // an optional field: absent on one side, null on the other
            if (noServer || noOwn) { found.Add((path, noServer ? "서버 쪽에 없음" : "폰 쪽에 없음")); return; }
            if (server is JObject so && own is JObject oo)
            {
                foreach (var key in so.Properties().Concat(oo.Properties()).Select(p => p.Name).Distinct())
                    Compare($"{path}.{key}", so[key], oo[key], found);
                return;
            }
            if (server is JArray sa && own is JArray oa)
            {
                if (sa.Count != oa.Count) { found.Add((path, $"서버 {sa.Count}개, 폰 {oa.Count}개")); return; }
                for (int i = 0; i < sa.Count; i++) Compare($"{path}[{i}]", sa[i], oa[i], found);
                return;
            }
            bool equal = Number(server) && Number(own)
                ? Math.Abs((double)server - (double)own) <= GraphToleranceM
                : JToken.DeepEquals(server, own);
            if (!equal) found.Add((path, $"서버 {server}, 폰 {own}"));
        }

        static bool Number(JToken t) => t.Type == JTokenType.Integer || t.Type == JTokenType.Float;
    }
}
