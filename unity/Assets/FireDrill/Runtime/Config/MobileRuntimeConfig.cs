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
        /// <summary>v2 (INTERFACES I12, D6): student number range. The server reads the same values from this file.</summary>
        public ParticipantSettings Participant { get; set; }
        public RigSettings Rig { get; set; }
        public AlignmentSettings Alignment { get; set; }
        public DoorCrossingSettings DoorCrossing { get; set; }
        public CameraSettings Camera { get; set; }
        public HandheldSettings Handheld { get; set; }
        /// <summary>Training on the instructor's registered floor map (SPEC_MOBILE 4.3).</summary>
        public FloorMapSettings FloorMap { get; set; }
        /// <summary>Head-case mode (SPEC_MOBILE 3, 5, 7): after A/B the phone goes into the case and the trainee sees the
        /// lens composite; the wearing checks run without touch.</summary>
        public WearableSettings Wearable { get; set; }
        /// <summary>Diagnostic log (SPEC_MOBILE 8) and the walk accuracy check (4.6). Null or disabled: no log file.</summary>
        public DiagSettings Diag { get; set; }
        /// <summary>Tracking loss (L4 4.6, D7). Null: alignment survives any regain.</summary>
        public TrackingSettings Tracking { get; set; }

        /// <summary>Per-wearer lens separation after putting on the case (L4 4.2 step 8). Null: no LensFit step.</summary>
        public LensFitSettings LensFit { get; set; }

        /// <summary>End and alignment-lost screens (L4 4.4). Null: 3 s.</summary>
        public EndSettings End { get; set; }

        /// <summary>Downloaded maps (L4 4.9).</summary>
        public MapsSettings Maps { get; set; }

        /// <summary>Door leaves drawn in AR (INTERFACES v1.3). Null: closed doors are not drawn.</summary>
        public ArDoorSettings ArDoor { get; set; }

        /// <summary>Smoke values from the server PC (I15).</summary>
        public SmokeSettings Smoke { get; set; }

        /// <summary>What the phone itself needs before a run (L4 7.1).</summary>
        public DeviceSettings Device { get; set; }

        public sealed class SmokeSettings
        {
            /// <summary>After reserving a run, wait this long for the calculator's smoke_ready (s).</summary>
            public float ReadyTimeoutS { get; set; }
        }

        public sealed class DeviceSettings
        {
            /// <summary>Below this battery level no training starts (%).</summary>
            public int MinBatteryPct { get; set; }
        }

        public sealed class ArDoorSettings
        {
            /// <summary>Head this close to the closed leaf (m, across the wall): it swings away, so nobody walks blind.
            /// Must stay well under doors.wait.radius_m, or the check has no closed door to wait at.</summary>
            public float OpenNearM { get; set; }
            /// <summary>Farther than this again without passing: it closes.</summary>
            public float CloseBeyondM { get; set; }
            /// <summary>Extra margin on each side of the door width.</summary>
            public float WidthMarginM { get; set; }
        }

        public sealed class MapsSettings
        {
            /// <summary>Newest versions of one map kept on the phone. Versions of runs not sent yet stay as well.</summary>
            public int KeepVersions { get; set; }
        }

        public sealed class EndSettings
        {
            /// <summary>A touch (or, on the end screen, a short volume +) leaves only after this long, so pushing the
            /// phone into or out of the case does not leave by accident.</summary>
            public float TouchUnlockS { get; set; }
        }

        public sealed class LensFitSettings
        {
            /// <summary>One short volume press changes lens_separation_mm by this much.</summary>
            public float StepMm { get; set; }
            public float MinMm { get; set; }
            public float MaxMm { get; set; }
            /// <summary>Volume + held this long = "looks single", next step. Longer than wearable.confirm_press_max_s.</summary>
            public float DoneHoldS { get; set; }
        }

        public sealed class TrackingSettings
        {
            /// <summary>When tracking comes back and the camera is this far (horizontal, m) from where it was lost, the
            /// map no longer sits on the floor: the alignment is dropped and A/B are tapped again.</summary>
            public float MaxRegainJumpM { get; set; }
        }

        public sealed class DiagSettings
        {
            /// <summary>Write persistentDataPath/diag/{session}.jsonl.</summary>
            public bool Enabled { get; set; }
            /// <summary>One walking sample (pose, tracking, alignment, walked distance) this often (s).</summary>
            public float SampleIntervalS { get; set; }
            /// <summary>Head sway smaller than this is not walked distance (m). Jumps use door_crossing max_step_m /
            /// max_speed_mps.</summary>
            public float WalkMinStepM { get; set; }
        }

        public sealed class WearableSettings
        {
            /// <summary>Wearing checks and the lens composite (true) or the handheld demo flow (false: door check by touch,
            /// touch buttons throughout).</summary>
            public bool Enabled { get; set; }
            /// <summary>A volume key released before this is a short press: up = confirm the wearing step, down = take
            /// the phone out and realign (s). Longer holds are left to the abort (abort_hold_s).</summary>
            public float ConfirmPressMaxS { get; set; }
            /// <summary>Phrase replacements [pc, worn] while the trainee wears the phone (hand, gaze and walking hints),
            /// used instead of handheld.text_replace.</summary>
            public System.Collections.Generic.List<System.Collections.Generic.List<string>> TextReplace { get; set; }
        }

        public sealed class FloorMapSettings
        {
            /// <summary>A doorway centre this close to a wall line cuts its gap there (m). Registered jamb points lie
            /// inside the real wall, between the outlines of the two rooms.</summary>
            public float DoorGapSnapM { get; set; }
            /// <summary>Phrase replacements [template text, this floor] applied before the handheld ones.
            /// {return_zone} = start zone, {errand_zone} = zone of the document, {fire_zone} = fire zone (registered names).</summary>
            public System.Collections.Generic.List<System.Collections.Generic.List<string>> TextReplace { get; set; }
        }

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
            /// <summary>Diameter of the dot drawn on each registered door handle with the outlines (m).</summary>
            public float HandleMarkerM { get; set; }
            /// <summary>Phrase replacements [pc, phone] applied to on-screen texts (prompts, objective, subtitles,
            /// dialogue lines, item help) so key hints read as touch hints. Longer phrases first.</summary>
            public System.Collections.Generic.List<System.Collections.Generic.List<string>> TextReplace { get; set; }
        }

        public sealed class ParticipantSettings
        {
            public int MaxGrade { get; set; }
            public int MaxClass { get; set; }
            public int MaxNumber { get; set; }
        }

        public sealed class RigSettings
        {
            /// <summary>Handheld demo only: head = camera height − this (m). Worn, the case's mount_offset_m in
            /// mobile_lens.json applies (SPEC_MOBILE 6.2).</summary>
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
            /// <summary>Doors nearer to A or B than this only repeat the alignment (warn, I3). The server reads it too.</summary>
            public float MinAnchorToDoorM { get; set; }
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
