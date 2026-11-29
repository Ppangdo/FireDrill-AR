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
        public CameraSettings Camera { get; set; }
        public HandheldSettings Handheld { get; set; }

        public sealed class CameraSettings
        {
            public float NearClipM { get; set; }
            public float FarClipM { get; set; }
        }

        /// <summary>Handheld demo (PLAN 1-1, 11/28): touch buttons drawn over the camera view.</summary>
        public sealed class HandheldSettings
        {
            /// <summary>On-screen buttons (towel, drop, abort) and the touch layer are shown.</summary>
            public bool TouchControls { get; set; }
            /// <summary>IMGUI reference screen height: GUI units scale by Screen.height / this.</summary>
            public float GuiReferenceHeight { get; set; }
            /// <summary>Door outline drawn for the instructor's alignment check (m).</summary>
            public float OutlineWidthM { get; set; }
            /// <summary>Phrase replacements [pc, phone] applied to on-screen texts (prompts, objective, subtitles,
            /// dialogue lines, item help) so key hints read as touch hints. Longer phrases first.</summary>
            public System.Collections.Generic.List<System.Collections.Generic.List<string>> TextReplace { get; set; }
        }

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
            /// <summary>A and B must lie this close in height, and the tapped A–B length this close to the registered
            /// anchor distance (m). Same tolerance as Core.TwoPointAlignment (SPEC_MOBILE 4.4).</summary>
            public float HeightToleranceM { get; set; }
            /// <summary>After A/B the instructor confirms an independent door outline before training resumes (4.4 step 4).</summary>
            public bool RequireDoorConfirm { get; set; }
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
