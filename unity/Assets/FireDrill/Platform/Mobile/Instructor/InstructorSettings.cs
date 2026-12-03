using System;
using FireDrill.Core;

namespace FireDrill.Platform.Mobile.Instructor
{
    /// <summary>
    /// Numbers the editor uses, baked into the scene by the build script from Config/mobile_probe.json
    /// (shared with the alignment probe) and Config/mobile_instructor.json (editor only).
    /// </summary>
    [Serializable]
    public sealed class InstructorSettings
    {
        // mobile_probe.json
        public float minBaseline, distanceTolerance, minimumDoorHeight, minAnchorToDoor, handleMinHeight, handleMaxHeight;
        // mobile_instructor.json
        public string defaultBuildingId;
        /// <summary>Ceiling height given to a new zone; changed with +/- per zone.</summary>
        public float defaultCeilingH, ceilingStep;
        /// <summary>Distance either side of a doorway centre used to find the two zones it joins.</summary>
        public float zoneProbeOffset;
        /// <summary>Plausible camera height above the A plane when the phone is held in the hand. Outside → retake A
        /// (11/24–11/28: A was sometimes caught on a raised plane, shrinking every distance).</summary>
        public float handHeightMin, handHeightMax;
        /// <summary>Error above which a registration check point is shown as failed (screen only, not a pass criterion).</summary>
        public float checkTolerance;

        public AlignmentLimits Limits => new AlignmentLimits(minBaseline, distanceTolerance);

        /// <summary>Both config files' text (build script: Assets/FireDrill/Config, phone: the unpacked config folder).
        /// Call <see cref="Problem"/> afterwards: no number is guessed when a file lacks one.</summary>
        public static InstructorSettings FromJson(string probeJson, string editorJson)
        {
            var settings = new InstructorSettings();
            UnityEngine.JsonUtility.FromJsonOverwrite(probeJson, settings);
            UnityEngine.JsonUtility.FromJsonOverwrite(editorJson, settings);
            return settings;
        }

        /// <summary>Returns an error message for a missing or inconsistent value, or null.</summary>
        public string Problem()
        {
            if (minBaseline <= 0 || distanceTolerance <= 0 || minimumDoorHeight <= 0 || minAnchorToDoor <= 0) return "mobile_probe.json: a distance is missing";
            if (handleMaxHeight <= handleMinHeight) return "mobile_probe.json: handle height range is missing";
            if (string.IsNullOrEmpty(defaultBuildingId) || defaultCeilingH <= 0 || ceilingStep <= 0 || zoneProbeOffset <= 0 || checkTolerance <= 0)
                return "mobile_instructor.json: a value is missing";
            if (handHeightMax <= handHeightMin) return "mobile_instructor.json: hand height range is missing";
            return null;
        }
    }
}
