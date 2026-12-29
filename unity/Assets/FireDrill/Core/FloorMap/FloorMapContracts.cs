using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace FireDrill.Core
{
    // ── floor_map.json DTOs (contracts/schemas/floor_map.schema.json, SPEC_MOBILE 4.3) ──────────
    // The instructor's registration result. Fire engine, evaluator and NPCs never read it directly:
    // FloorMapConverter turns it into zone_graph.json. Enum names reuse the zone graph ones.

    public enum FloorCheckPoint { JambLeft, JambRight, TopLeft, TopRight, Handle, Pos }

    public sealed class FloorMap
    {
        [JsonProperty(Required = Required.Always)] public int SchemaVersion { get; set; } = FireDrillJson.SchemaVersion;
        [JsonProperty(Required = Required.Always)] public string FloorMapId { get; set; }
        [JsonProperty(Required = Required.Always)] public int Version { get; set; } = 1;
        [JsonProperty(Required = Required.Always)] public string BuildingId { get; set; }
        [JsonProperty(Required = Required.Always)] public string CreatedAt { get; set; }
        [JsonProperty(Required = Required.Always)] public string Device { get; set; }
        [JsonProperty(Required = Required.Always)] public FloorAnchors Anchors { get; set; } = new FloorAnchors();
        [JsonProperty(Required = Required.Always)] public List<FloorZone> Zones { get; set; } = new List<FloorZone>();
        [JsonProperty(Required = Required.Always)] public List<FloorEdge> Edges { get; set; } = new List<FloorEdge>();
        [JsonProperty(Required = Required.Always)] public List<FloorObject> Objects { get; set; } = new List<FloorObject>();
        [JsonProperty(Required = Required.Always)] public List<FloorNpc> Npcs { get; set; } = new List<FloorNpc>();
        [JsonProperty(Required = Required.Always)] public FloorFire Fire { get; set; } = new FloorFire();
        [JsonProperty(Required = Required.Always)] public List<FloorCheck> Checks { get; set; } = new List<FloorCheck>();

        public static FloorMap Parse(string json)
        {
            try { return FireDrillJson.Deserialize<FloorMap>(json) ?? throw new FloorMapException("$", "expected an object"); }
            catch (JsonException ex)
            {
                string path = ex is JsonSerializationException s && !string.IsNullOrEmpty(s.Path) ? "$." + s.Path
                    : ex is JsonReaderException r && !string.IsNullOrEmpty(r.Path) ? "$." + r.Path : "$";
                throw new FloorMapException(path, ex.Message);
            }
        }

        public string ToJson() => FireDrillJson.Serialize(this, indented: true);

        /// <summary>Deep copy through JSON, so a draft never shares lists with the saved map.</summary>
        public FloorMap Clone() => Parse(ToJson());
    }

    public sealed class FloorAnchors
    {
        [JsonProperty(Required = Required.Always)] public float BaselineM { get; set; }
        // Upper-case keys as in floor_map.schema.json; the snake_case naming would write "a"/"b" (12/08 mismatch).
        // Reading stays case-insensitive (Newtonsoft falls back to an ignore-case match), so old "a"/"b" files load.
        [JsonProperty("A", Required = Required.Always)] public FloorAnchor A { get; set; } = new FloorAnchor();
        [JsonProperty("B", Required = Required.Always)] public FloorAnchor B { get; set; } = new FloorAnchor();
    }

    public sealed class FloorAnchor
    {
        [JsonProperty(Required = Required.Always)] public Vec3 Pos { get; set; }
        /// <summary>Guide photo file name stored next to the map, or null.</summary>
        [JsonProperty(Required = Required.AllowNull)] public string Photo { get; set; }
        [JsonProperty(Required = Required.Always)] public string Note { get; set; } = "";
    }

    public sealed class FloorZone
    {
        [JsonProperty(Required = Required.Always)] public string Id { get; set; }
        [JsonProperty(Required = Required.Always)] public ZoneType Type { get; set; }
        [JsonProperty(Required = Required.Always)] public string Name { get; set; }
        [JsonProperty(Required = Required.Always)] public List<Vec2> Polygon { get; set; } = new List<Vec2>();
        [JsonProperty(Required = Required.Always)] public float CeilingH { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public Vec3? Spawn { get; set; }
    }

    public sealed class FloorEdge
    {
        [JsonProperty(Required = Required.Always)] public string Id { get; set; }
        [JsonProperty(Required = Required.Always)] public string From { get; set; }
        [JsonProperty(Required = Required.Always)] public string To { get; set; }
        [JsonProperty(Required = Required.Always)] public EdgeType Type { get; set; }
        /// <summary>Observed floor point of one jamb, building coordinates.</summary>
        [JsonProperty(Required = Required.Always)] public Vec3 JambLeft { get; set; }
        [JsonProperty(Required = Required.Always)] public Vec3 JambRight { get; set; }
        /// <summary>Lintel height (building Y). Required for doors.</summary>
        public float? TopY { get; set; }
        /// <summary>Registered with the door closed (11/28 field lesson). Required for doors.</summary>
        public Vec3? Handle { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string SideFromHandle { get; set; }
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? DoorOpen { get; set; }

        /// <summary>Horizontal jamb distance = zone graph width.</summary>
        [JsonIgnore] public float Width => Vec2.Distance(JambLeft.Xz, JambRight.Xz);
        [JsonIgnore] public Vec2 Center => new Vec2((JambLeft.X + JambRight.X) / 2, (JambLeft.Z + JambRight.Z) / 2);
        /// <summary>Axis the wall runs along: the one nearer to the jamb-to-jamb direction (ties go to x).</summary>
        [JsonIgnore] public WallAxis WallAxis => Math.Abs(JambRight.X - JambLeft.X) >= Math.Abs(JambRight.Z - JambLeft.Z) ? WallAxis.X : WallAxis.Z;
    }

    public sealed class FloorObject
    {
        [JsonProperty(Required = Required.Always)] public string Id { get; set; }
        [JsonProperty(Required = Required.Always)] public ObjectKind Kind { get; set; }
        [JsonProperty(Required = Required.Always)] public Vec3 Pos { get; set; }
        /// <summary>May move between trainings. Never an alignment or check reference.</summary>
        [JsonProperty(Required = Required.Always)] public bool Movable { get; set; }
        [JsonProperty(Required = Required.Always)] public string Zone { get; set; }
    }

    public sealed class FloorNpc
    {
        [JsonProperty(Required = Required.Always)] public string Id { get; set; }
        [JsonProperty(Required = Required.Always)] public string Zone { get; set; }
        [JsonProperty(Required = Required.Always)] public Vec3 Pos { get; set; }
    }

    public sealed class FloorFire
    {
        [JsonProperty(Required = Required.Always)] public string OriginZone { get; set; }
        public Vec3? Pos { get; set; }
    }

    public sealed class FloorCheck
    {
        [JsonProperty(Required = Required.Always)] public string Target { get; set; }
        [JsonProperty(Required = Required.Always)] public FloorCheckPoint Point { get; set; }
        [JsonProperty(Required = Required.Always)] public string MeasuredAt { get; set; }
        [JsonProperty(Required = Required.Always)] public float ErrorCm { get; set; }
        [JsonProperty(Required = Required.Always)] public string Method { get; set; }
    }

    /// <summary>One problem found in a floor map. Map paths start with "$", scenario paths with "scenario".</summary>
    public readonly struct FloorMapIssue
    {
        public readonly string Path, Message;
        /// <summary>I3 issue code (contracts/README.md), the same one ref_floor_map.py gives.</summary>
        public readonly string Code;
        /// <summary>"error" blocks, "warn" only tells.</summary>
        public readonly string Level;
        public FloorMapIssue(string path, string message, string code = "schema_invalid", string level = "error")
        {
            Path = path; Message = message; Code = code; Level = level;
        }
        public override string ToString() => $"{Path}: {Message}";
    }

    public sealed class FloorMapException : Exception
    {
        public IReadOnlyList<FloorMapIssue> Issues { get; }
        public FloorMapException(string path, string message) : this(new[] { new FloorMapIssue(path, message) }) { }
        public FloorMapException(IReadOnlyList<FloorMapIssue> issues) : base(string.Join("; ", issues.Select(i => i.ToString()))) { Issues = issues; }
    }
}
