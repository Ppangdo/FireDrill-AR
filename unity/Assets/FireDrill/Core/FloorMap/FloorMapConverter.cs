using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FireDrill.Core
{
    /// <summary>
    /// floor_map → zone_graph conversion and the reference checks that gate a replace-save (SPEC_MOBILE 4.3).
    /// Reference implementation: contracts/tools/ref_floor_map.py (same paths, same zone graph).
    /// Check() also covers what the JSON schema enforces (id patterns, door fields), because the editor
    /// validates a draft on the phone without a schema validator.
    /// </summary>
    public static class FloorMapConverter
    {
        /// <summary>A must be the origin and B must lie on +Z at baseline_m within this distance.</summary>
        public const float AnchorToleranceM = 1e-3f;
        private const int Decimals = 4; // 0.1 mm, matches ref_floor_map.DECIMALS

        static readonly Regex MapId = new Regex("^fm_[a-z0-9_]+$");
        static readonly Regex BuildingId = new Regex("^[a-z0-9_]+$");
        static readonly Regex ZoneId = new Regex("^z_[a-z0-9_]+$");
        static readonly Regex EdgeId = new Regex("^e_[a-z0-9_]+$");
        static readonly Regex ObjectId = new Regex("^o_[a-z0-9_]+$");
        static readonly Regex NpcId = new Regex("^npc_[a-z0-9_]+$");
        static readonly Regex Photo = new Regex(@"^[A-Za-z0-9_.-]+\.(jpg|png)$");

        // ── checks ─────────────────────────────────────────────────────────────

        /// <summary>Everything inside one map. Empty = convertible.</summary>
        public static List<FloorMapIssue> Check(FloorMap m)
        {
            var issues = new List<FloorMapIssue>();
            void Fail(string path, string msg, string code = "schema_invalid") => issues.Add(new FloorMapIssue(path, msg, code));
            void Id(string path, string v, Regex re)
            {
                if (string.IsNullOrEmpty(v) || !re.IsMatch(v)) Fail(path, $"\"{v}\" does not match {re}");
            }

            if (m.SchemaVersion != FireDrillJson.SchemaVersion) Fail("$.schema_version", $"must be {FireDrillJson.SchemaVersion}");
            Id("$.floor_map_id", m.FloorMapId, MapId);
            if (m.Version < 1) Fail("$.version", "must be an integer >= 1");
            Id("$.building_id", m.BuildingId, BuildingId);
            if (string.IsNullOrEmpty(m.CreatedAt)) Fail("$.created_at", "must not be empty");
            if (string.IsNullOrEmpty(m.Device)) Fail("$.device", "must not be empty");

            var anchors = m.Anchors;
            if (anchors.BaselineM <= 0) Fail("$.anchors.baseline_m", "must be > 0");
            var a = anchors.A.Pos;
            var b = anchors.B.Pos;
            if (Math.Abs(a.X) > AnchorToleranceM || Math.Abs(a.Y) > AnchorToleranceM || Math.Abs(a.Z) > AnchorToleranceM)
                Fail("$.anchors.A.pos", "A is the origin and must be [0, 0, 0]");
            if (Math.Abs(b.X) > AnchorToleranceM || Math.Abs(b.Y) > AnchorToleranceM || Math.Abs(b.Z - anchors.BaselineM) > AnchorToleranceM)
                Fail("$.anchors.B.pos", $"B must be [0, 0, baseline_m={anchors.BaselineM}]");
            foreach (var (name, anchor) in new[] { ("A", anchors.A), ("B", anchors.B) })
                if (anchor.Photo != null && !Photo.IsMatch(anchor.Photo)) Fail($"$.anchors.{name}.photo", $"\"{anchor.Photo}\" is not a .jpg/.png file name");

            Dupes(m.Zones.Select(z => z.Id), "$.zones", issues);
            Dupes(m.Edges.Select(e => e.Id), "$.edges", issues);
            Dupes(m.Objects.Select(o => o.Id), "$.objects", issues);
            Dupes(m.Npcs.Select(n => n.Id), "$.npcs", issues);
            var zones = new HashSet<string>(m.Zones.Select(z => z.Id));

            if (m.Zones.Count == 0) Fail("$.zones", "needs at least 1 item(s)");
            for (int i = 0; i < m.Zones.Count; i++)
            {
                var z = m.Zones[i];
                string p = $"$.zones[{i}]";
                Id($"{p}.id", z.Id, ZoneId);
                if (string.IsNullOrEmpty(z.Name)) Fail($"{p}.name", "must not be empty");
                if (z.Polygon.Count < 3) Fail($"{p}.polygon", "needs at least 3 item(s)");
                else if (FloorMapGeometry.SignedArea(z.Polygon) <= 0) Fail($"{p}.polygon", "must be counter-clockwise seen from above (positive area)");
                if (z.CeilingH <= 0) Fail($"{p}.ceiling_h", "must be > 0");
            }
            if (!m.Zones.Any(z => z.Type == ZoneType.Exit)) Fail("$.zones", "needs at least one zone of type exit", "no_exit");

            for (int i = 0; i < m.Edges.Count; i++)
            {
                var e = m.Edges[i];
                string p = $"$.edges[{i}]";
                Id($"{p}.id", e.Id, EdgeId);
                if (!zones.Contains(e.From)) Fail($"{p}.from", $"unknown zone \"{e.From}\"", "edge_side_missing");
                if (!zones.Contains(e.To)) Fail($"{p}.to", $"unknown zone \"{e.To}\"", "edge_side_missing");
                if (e.From == e.To) Fail($"{p}.to", "an edge must join two different zones", "edge_same_zone");
                if (e.SideFromHandle != null && e.SideFromHandle != e.From && e.SideFromHandle != e.To)
                    Fail($"{p}.side_from_handle", $"\"{e.SideFromHandle}\" is not one of the edge's zones", "edge_side_missing");
                if (e.Width <= 0) Fail($"{p}.jamb_right", "must differ from jamb_left on the floor");
                if (e.TopY != null && e.TopY <= Math.Max(e.JambLeft.Y, e.JambRight.Y)) Fail($"{p}.top_y", "must be above both jamb points");
                if (e.Type == EdgeType.Door)
                {
                    if (e.TopY == null) Fail($"{p}.top_y", "a door needs top_y");
                    if (e.Handle == null) Fail($"{p}.handle", "a door needs a handle (registered with the door closed)", "door_handle_missing");
                    if (e.DoorOpen == null) Fail($"{p}.door_open", "a door needs door_open");
                }
            }

            for (int i = 0; i < m.Objects.Count; i++)
            {
                Id($"$.objects[{i}].id", m.Objects[i].Id, ObjectId);
                if (!zones.Contains(m.Objects[i].Zone)) Fail($"$.objects[{i}].zone", $"unknown zone \"{m.Objects[i].Zone}\"");
            }
            for (int i = 0; i < m.Npcs.Count; i++)
            {
                Id($"$.npcs[{i}].id", m.Npcs[i].Id, NpcId);
                if (!zones.Contains(m.Npcs[i].Zone)) Fail($"$.npcs[{i}].zone", $"unknown zone \"{m.Npcs[i].Zone}\"");
            }
            if (!zones.Contains(m.Fire.OriginZone)) Fail("$.fire.origin_zone", $"unknown zone \"{m.Fire.OriginZone}\"");

            var known = new HashSet<string>(zones.Concat(m.Edges.Select(e => e.Id)).Concat(m.Objects.Select(o => o.Id)));
            for (int i = 0; i < m.Checks.Count; i++)
            {
                if (!known.Contains(m.Checks[i].Target)) Fail($"$.checks[{i}].target", $"unknown id \"{m.Checks[i].Target}\"");
                if (m.Checks[i].ErrorCm < 0) Fail($"$.checks[{i}].error_cm", "must be >= 0");
            }
            return issues;
        }

        static void Dupes(IEnumerable<string> ids, string path, List<FloorMapIssue> issues)
        {
            var seen = new HashSet<string>();
            int i = 0;
            foreach (var id in ids)
            {
                if (!seen.Add(id)) issues.Add(new FloorMapIssue($"{path}[{i}].id", $"duplicate id \"{id}\""));
                i++;
            }
        }

        /// <summary>Everything the scenario needs must exist in the map, and the map's fire/NPC registrations must cover it.</summary>
        public static List<FloorMapIssue> CheckScenario(FloorMap m, Scenario s)
        {
            var issues = new List<FloorMapIssue>();
            void Fail(string path, string msg, string code = "schema_invalid") => issues.Add(new FloorMapIssue(path, msg, code));
            var zones = new HashSet<string>(m.Zones.Select(z => z.Id));
            var edges = new HashSet<string>(m.Edges.Select(e => e.Id));
            var objects = new HashSet<string>(m.Objects.Select(o => o.Id));
            var npcs = new HashSet<string>(m.Npcs.Select(n => n.Id));
            void Zone(string path, string id) { if (!zones.Contains(id)) Fail(path, $"unknown zone \"{id}\""); }
            void Edge(string path, string id) { if (!edges.Contains(id)) Fail(path, $"unknown edge \"{id}\""); }
            void Door(string path, string id)
            {
                Edge(path, id);
                if (m.Edges.Any(e => e.Id == id && e.Type != EdgeType.Door)) Fail(path, $"\"{id}\" is an opening, not a door");
            }

            if (s.BuildingId != m.BuildingId) Fail("scenario.building_id", $"\"{s.BuildingId}\" is not the map building \"{m.BuildingId}\"", "bundle_floor_mismatch");
            if (s.PlayerSpawn != null && FloorMapGeometry.ZoneAt(m, s.PlayerSpawn.Pos.X, s.PlayerSpawn.Pos.Z) == null)
                Fail("scenario.player_spawn.pos", "is not inside any zone", "spawn_outside");
            if (s.RetrySpawn != null && FloorMapGeometry.ZoneAt(m, s.RetrySpawn.Pos.X, s.RetrySpawn.Pos.Z) == null)
                Fail("scenario.retry_spawn.pos", "is not inside any zone", "spawn_outside");
            string origin = s.Fire?.OriginZone;
            Zone("scenario.fire.origin_zone", origin);
            if (m.Fire.OriginZone != origin) Fail("$.fire.origin_zone", $"\"{m.Fire.OriginZone}\" differs from scenario.fire.origin_zone \"{origin}\"");
            foreach (var id in s.InitialDoors?.Keys ?? Enumerable.Empty<string>()) Door($"scenario.initial_doors.{id}", id);
            for (int i = 0; i < (s.BlockedEdges?.Count ?? 0); i++) Edge($"scenario.blocked_edges[{i}]", s.BlockedEdges[i]);
            for (int i = 0; i < (s.DoorEvents?.Count ?? 0); i++) Door($"scenario.door_events[{i}].edge", s.DoorEvents[i].Edge);
            for (int i = 0; i < (s.Npcs?.Count ?? 0); i++)
            {
                var n = s.Npcs[i];
                if (n.HomeZone != null) Zone($"scenario.npcs[{i}].home_zone", n.HomeZone);
                if (FloorMapGeometry.ZoneAt(m, n.Spawn.X, n.Spawn.Z) == null) Fail($"scenario.npcs[{i}].spawn", "is not inside any zone", "spawn_outside");
                if (!npcs.Contains(n.Id)) Fail("$.npcs", $"missing \"{n.Id}\" required by scenario.npcs[{i}]");
            }
            for (int i = 0; i < (s.TuningTargets?.Count ?? 0); i++) Zone($"scenario.tuning_targets[{i}].zone", s.TuningTargets[i].Zone);
            if (s.Tutorial != null)
            {
                if (!objects.Contains(s.Tutorial.ErrandObject)) Fail("scenario.tutorial.errand_object", $"unknown object \"{s.Tutorial.ErrandObject}\"");
                Zone("scenario.tutorial.return_zone", s.Tutorial.ReturnZone);
            }
            return issues;
        }

        // ── conversion ─────────────────────────────────────────────────────────

        /// <summary>zone_graph.json text. Throws FloorMapException listing every issue (and the scenario's, if given).</summary>
        public static string ToZoneGraphJson(FloorMap m, Scenario scenario = null)
        {
            var issues = Check(m);
            if (scenario != null) issues.AddRange(CheckScenario(m, scenario));
            if (issues.Count > 0) throw new FloorMapException(issues);

            var zones = new JArray();
            foreach (var z in m.Zones)
            {
                var zo = new JObject
                {
                    ["id"] = z.Id,
                    ["type"] = Enum(z.Type),
                    ["name"] = z.Name,
                    ["polygon"] = new JArray(z.Polygon.Select(V2)),
                    ["ceiling_h"] = R(z.CeilingH),
                };
                if (z.Spawn != null) zo["spawn"] = V3(z.Spawn.Value);
                zo["objects"] = new JArray(m.Objects.Where(o => o.Zone == z.Id).Select(o => new JObject
                {
                    ["id"] = o.Id, ["kind"] = Enum(o.Kind), ["pos"] = V3(o.Pos),
                }));
                zones.Add(zo);
            }
            var edges = new JArray();
            foreach (var e in m.Edges)
            {
                var eo = new JObject
                {
                    ["id"] = e.Id, ["from"] = e.From, ["to"] = e.To, ["type"] = Enum(e.Type),
                    ["width"] = R(e.Width), ["center"] = V2(e.Center), ["wall_axis"] = Enum(e.WallAxis),
                };
                if (e.DoorOpen != null) eo["door_open"] = e.DoorOpen.Value;
                eo["handle"] = e.Handle == null ? JValue.CreateNull() : V3(e.Handle.Value);
                if (e.SideFromHandle != null || e.Type == EdgeType.Door) eo["side_from_handle"] = e.SideFromHandle;
                edges.Add(eo);
            }
            var root = new JObject
            {
                ["schema_version"] = FireDrillJson.SchemaVersion,
                ["building_id"] = m.BuildingId,
                ["version"] = m.Version,
                ["anchors"] = new JObject { ["A"] = V3(m.Anchors.A.Pos), ["B"] = V3(m.Anchors.B.Pos) },
                ["zones"] = zones,
                ["edges"] = edges,
            };
            return root.ToString(Formatting.Indented);
        }

        /// <summary>
        /// Gate for a replace-save: map references, scenario references (if given), at least one door whose jambs are
        /// minAnchorToDoor or more from A and B (the independent outline check, SPEC_MOBILE 4.4), and a zone graph that
        /// ZoneGraph.Load accepts. Empty list = save; zoneGraphJson then holds the converted graph.
        /// </summary>
        public static List<FloorMapIssue> CheckForSave(FloorMap m, Scenario scenario, float minAnchorToDoor, out string zoneGraphJson)
        {
            zoneGraphJson = null;
            var issues = Check(m);
            if (scenario != null) issues.AddRange(CheckScenario(m, scenario));
            if (FloorMapGeometry.IndependentDoors(m, minAnchorToDoor).Count == 0)
                issues.Add(new FloorMapIssue("$.edges", $"needs a door whose jambs are at least {minAnchorToDoor:F1} m from A and B (independent check)"));
            if (issues.Count > 0) return issues;
            try
            {
                zoneGraphJson = ToZoneGraphJson(m, scenario);
                ZoneGraph.Load(zoneGraphJson);
            }
            catch (FloorMapException e) { issues.AddRange(e.Issues); }
            catch (ZoneGraphException e) { issues.Add(new FloorMapIssue("zone_graph", e.Message)); zoneGraphJson = null; }
            return issues;
        }

        /// <summary>Convert and load through the same validator the fire engine, evaluator and NPCs use.</summary>
        public static ZoneGraph ToZoneGraph(FloorMap m, Scenario scenario = null) => ZoneGraph.Load(ToZoneGraphJson(m, scenario));

        static double R(float v)
        {
            double r = Math.Round((double)v, Decimals);
            return r == 0 ? 0 : r; // no "-0"
        }

        static JArray V2(Vec2 v) => new JArray(R(v.X), R(v.Z));
        static JArray V3(Vec3 v) => new JArray(R(v.X), R(v.Y), R(v.Z));
        static string Enum<T>(T value) where T : struct => JsonConvert.SerializeObject(value, FireDrillJson.Settings).Trim('"');
    }

    /// <summary>Floor geometry shared by the converter, the alignment checks and the instructor editor.</summary>
    public static class FloorMapGeometry
    {
        /// <summary>Shoelace area on [x, z]; positive = counter-clockwise seen from above.</summary>
        public static double SignedArea(IReadOnlyList<Vec2> poly)
        {
            double s = 0;
            for (int i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                var q = poly[(i + 1) % poly.Count];
                s += (double)p.X * q.Z - (double)q.X * p.Z;
            }
            return s / 2;
        }

        /// <summary>Even-odd containment; points on the boundary count as inside.</summary>
        public static bool Contains(IReadOnlyList<Vec2> poly, double x, double z)
        {
            bool inside = false;
            for (int i = 0; i < poly.Count; i++)
            {
                double x1 = poly[i].X, z1 = poly[i].Z;
                double x2 = poly[(i + 1) % poly.Count].X, z2 = poly[(i + 1) % poly.Count].Z;
                double cross = (x2 - x1) * (z - z1) - (z2 - z1) * (x - x1);
                if (Math.Abs(cross) < 1e-9 && x >= Math.Min(x1, x2) - 1e-9 && x <= Math.Max(x1, x2) + 1e-9 &&
                    z >= Math.Min(z1, z2) - 1e-9 && z <= Math.Max(z1, z2) + 1e-9) return true;
                if ((z1 > z) != (z2 > z) && x < x1 + (z - z1) * (x2 - x1) / (z2 - z1)) inside = !inside;
            }
            return inside;
        }

        /// <summary>First zone (map order) whose polygon contains [x, z], or null.</summary>
        public static string ZoneAt(FloorMap m, double x, double z) =>
            m.Zones.FirstOrDefault(zone => zone.Polygon.Count >= 3 && Contains(zone.Polygon, x, z))?.Id;

        /// <summary>Horizontal distance from a building point to the nearer of A (origin) and B ([0, 0, baseline]).</summary>
        public static float DistanceToAnchors(Vec3 p, float baselineM) =>
            Math.Min(Vec2.Distance(p.Xz, new Vec2(0, 0)), Vec2.Distance(p.Xz, new Vec2(0, baselineM)));

        /// <summary>Jamb points within minAnchorToDoor of A or B. Such an edge repeats the alignment and is not an independent check.</summary>
        public static List<FloorMapIssue> AnchorClearance(FloorMap m, float minAnchorToDoor)
        {
            var near = new List<FloorMapIssue>();
            for (int i = 0; i < m.Edges.Count; i++)
                foreach (var (side, p) in new[] { ("jamb_left", m.Edges[i].JambLeft), ("jamb_right", m.Edges[i].JambRight) })
                {
                    float d = DistanceToAnchors(p, m.Anchors.BaselineM);
                    if (d < minAnchorToDoor) near.Add(new FloorMapIssue($"$.edges[{i}].{side}", $"{d:F2} m from an anchor (< {minAnchorToDoor} m)", "anchor_near_door", "warn"));
                }
            return near;
        }

        /// <summary>Door edges whose both jambs are at least minAnchorToDoor from A and B: usable for the
        /// independent outline check at alignment (SPEC_MOBILE 4.4 step 4, 4.6).</summary>
        public static List<FloorEdge> IndependentDoors(FloorMap m, float minAnchorToDoor) =>
            m.Edges.Where(e => e.Type == EdgeType.Door &&
                               DistanceToAnchors(e.JambLeft, m.Anchors.BaselineM) >= minAnchorToDoor &&
                               DistanceToAnchors(e.JambRight, m.Anchors.BaselineM) >= minAnchorToDoor).ToList();
    }
}
