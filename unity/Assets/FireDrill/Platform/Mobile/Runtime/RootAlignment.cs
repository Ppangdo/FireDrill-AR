using FireDrill.Core;
using UnityEngine;

namespace FireDrill.Platform.Mobile
{
    /// <summary>Two-point floor alignment (모바일 명세 4.4): the real floor corners A and B (world, tracked) and the
    /// same corners in building coordinates give the BuildingRoot pose. Yaw only, scale 1, floor at A's height.</summary>
    public static class RootAlignment
    {
        public enum Check { Ok, BaselineTooShort, HeightMismatch, AnchorsCoincide }

        public static Check Validate(Vector3 worldA, Vector3 worldB, float minBaselineM, float heightToleranceM)
        {
            var axis = Vector3.ProjectOnPlane(worldB - worldA, Vector3.up);
            if (axis.magnitude < minBaselineM) return Check.BaselineTooShort;
            if (Mathf.Abs(worldB.y - worldA.y) > heightToleranceM) return Check.HeightMismatch;
            return Check.Ok;
        }

        /// <summary>Root pose that maps building <paramref name="a"/>, <paramref name="b"/> onto the world taps.</summary>
        public static Pose Solve(Vector3 worldA, Vector3 worldB, Vec2 a, Vec2 b)
        {
            var worldDir = Vector3.ProjectOnPlane(worldB - worldA, Vector3.up);
            var buildingDir = new Vector3(b.X - a.X, 0f, b.Z - a.Z);
            if (worldDir.sqrMagnitude < 1e-8f || buildingDir.sqrMagnitude < 1e-8f)
                throw new System.ArgumentException("anchor points coincide");
            var rotation = Quaternion.LookRotation(worldDir, Vector3.up) *
                           Quaternion.Inverse(Quaternion.LookRotation(buildingDir, Vector3.up));
            var position = worldA - rotation * new Vector3(a.X, 0f, a.Z);
            position.y = worldA.y;
            return new Pose(position, rotation);
        }
    }

    /// <summary>Standing height (모바일 명세 6.2): mean head height over a fixed time of tracked, aligned samples.</summary>
    public sealed class StandingHeightMeter
    {
        private readonly float _windowS;
        private double _sum, _time;

        public StandingHeightMeter(float windowS, float defaultHeight)
        {
            _windowS = windowS;
            Height = defaultHeight;
        }

        public float Height { get; private set; }
        public bool Done { get; private set; }
        /// <summary>Share of the window measured so far (0..1).</summary>
        public float Progress => Done ? 1f : (float)System.Math.Min(1.0, _time / _windowS);

        /// <summary>One sample of head height above the floor, weighted by frame time.</summary>
        public void Add(float headHeight, float dt)
        {
            if (Done || dt <= 0f) return;
            _sum += headHeight * dt;
            _time += dt;
            if (_time + 1e-6 < _windowS) return;
            Height = (float)(_sum / _time);
            Done = true;
        }
    }
}
