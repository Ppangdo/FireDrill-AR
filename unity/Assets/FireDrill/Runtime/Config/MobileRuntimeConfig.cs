using System.IO;
using FireDrill.Core;

namespace FireDrill.Runtime
{
    /// <summary>Config/mobile_runtime.json: values the phone build needs beyond the PC config set
    /// (모바일 명세 4.4, 6.2, 6.3, 7장). Read only when the platform is "mobile".</summary>
    public sealed class MobileRuntimeConfig
    {
        public const string FileName = "mobile_runtime.json";

        public int SchemaVersion { get; set; }
        /// <summary>visible (PC look) or depth_occluder (walls write depth only, real doorways stay empty).</summary>
        public ScenePresentation Presentation { get; set; }
        /// <summary>Participant code used when the phone starts a run without the start screen.</summary>
        public string ParticipantCode { get; set; }
        public RigSettings Rig { get; set; }
        public AlignmentSettings Alignment { get; set; }
        public DoorCrossingSettings DoorCrossing { get; set; }

        public sealed class RigSettings
        {
            /// <summary>Camera height above the eyes in the head case (m). Head = camera height − this. Per case.</summary>
            public float MountOffsetM { get; set; }
            /// <summary>Standing height = mean head height over this long after the first alignment (s).</summary>
            public float StandingAverageS { get; set; }
            /// <summary>Used until the standing height has been measured (m).</summary>
            public float DefaultStandingM { get; set; }
        }

        public sealed class AlignmentSettings
        {
            /// <summary>Building coordinates [x, z] of the real floor corners A and B (temporary, until the floor map).</summary>
            public Vec2 AnchorA { get; set; }
            public Vec2 AnchorB { get; set; }
            public float MinBaselineM { get; set; }
            /// <summary>A and B must lie this close in height (m).</summary>
            public float HeightToleranceM { get; set; }
        }

        public static MobileRuntimeConfig Load(string configDir)
        {
            var path = Path.Combine(configDir, FileName);
            if (!File.Exists(path)) throw new ConfigException(FileName, "file not found: " + path);
            try { return FireDrillJson.Deserialize<MobileRuntimeConfig>(File.ReadAllText(path)); }
            catch (System.Exception e) { throw new ConfigException(FileName, e.Message); }
        }
    }
}
