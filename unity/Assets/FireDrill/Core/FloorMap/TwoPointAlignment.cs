using System;
using System.Collections.Generic;

namespace FireDrill.Core
{
    /// <summary>
    /// Building → AR world: translation plus yaw, scale 1 (SPEC_MOBILE 4.1). Same convention as Unity's
    /// Quaternion.Euler(0, yawDeg, 0): building +Z maps to (sin yaw, 0, cos yaw), +X to (cos yaw, 0, -sin yaw).
    /// Building Y is height above the A floor plane, so Origin.Y is A's world height.
    /// </summary>
    public readonly struct YawTransform
    {
        public readonly Vec3 Origin;
        public readonly double Yaw; // radians

        public YawTransform(Vec3 origin, double yaw) { Origin = origin; Yaw = yaw; }

        public double YawDegrees => Yaw * 180 / Math.PI;

        public Vec3 ToWorld(Vec3 b)
        {
            double c = Math.Cos(Yaw), s = Math.Sin(Yaw);
            return new Vec3((float)(Origin.X + b.X * c + b.Z * s), Origin.Y + b.Y, (float)(Origin.Z - b.X * s + b.Z * c));
        }

        public Vec3 ToBuilding(Vec3 w)
        {
            double c = Math.Cos(Yaw), s = Math.Sin(Yaw);
            double dx = w.X - Origin.X, dz = w.Z - Origin.Z;
            return new Vec3((float)(dx * c - dz * s), w.Y - Origin.Y, (float)(dx * s + dz * c));
        }
    }

    /// <summary>Limits from Config/mobile_probe.json (minBaseline, distanceTolerance). Never hard-coded.</summary>
    public readonly struct AlignmentLimits
    {
        public readonly float MinBaselineM, DistanceToleranceM;
        public AlignmentLimits(float minBaselineM, float distanceToleranceM) { MinBaselineM = minBaselineM; DistanceToleranceM = distanceToleranceM; }
    }

    public enum AlignmentStatus
    {
        Ok,
        /// <summary>A–B shorter than minBaseline: direction error grows too fast with distance.</summary>
        BaselineTooShort,
        /// <summary>A and B differ in height by more than the tolerance: not on the same floor plane.</summary>
        HeightMismatch,
        /// <summary>A–B differs from the saved baseline by more than the tolerance (wrong points).</summary>
        BaselineMismatch,
    }

    public readonly struct AlignmentResult
    {
        public readonly AlignmentStatus Status;
        public readonly YawTransform Transform;
        public readonly float BaselineM, HeightDiffM;
        /// <summary>Measured minus saved baseline; NaN at registration.</summary>
        public readonly float BaselineErrorM;

        public AlignmentResult(AlignmentStatus status, YawTransform transform, float baselineM, float heightDiffM, float baselineErrorM)
        {
            Status = status; Transform = transform; BaselineM = baselineM; HeightDiffM = heightDiffM; BaselineErrorM = baselineErrorM;
        }

        public bool Ok => Status == AlignmentStatus.Ok;
    }

    public enum OrderVerdict
    {
        /// <summary>Independent structures fit the alignment as tapped.</summary>
        Consistent,
        /// <summary>They fit only with A and B exchanged: the map is turned half way round.</summary>
        Swapped,
        /// <summary>Neither order fits: wrong points, drifted tracking or a moved structure.</summary>
        Mismatch,
    }

    public readonly struct OrderCheck
    {
        public readonly OrderVerdict Verdict;
        public readonly float ErrorAsTappedM, ErrorIfSwappedM;
        public OrderCheck(OrderVerdict verdict, float asTapped, float ifSwapped) { Verdict = verdict; ErrorAsTappedM = asTapped; ErrorIfSwappedM = ifSwapped; }
    }

    /// <summary>A known building point and where it was actually observed in the AR world (an independent door corner).</summary>
    public readonly struct StructureObservation
    {
        public readonly Vec3 Building, World;
        public StructureObservation(Vec3 building, Vec3 world) { Building = building; World = world; }
    }

    /// <summary>Two-point alignment (SPEC_MOBILE 4.4): A is the origin, +Z points from A to B horizontally.</summary>
    public static class TwoPointAlignment
    {
        /// <summary>Transform from two tapped world points without any checks.</summary>
        public static YawTransform FromPoints(Vec3 worldA, Vec3 worldB) =>
            new YawTransform(worldA, Math.Atan2(worldB.X - worldA.X, worldB.Z - worldA.Z));

        /// <summary>
        /// Align with tapped A and B. savedBaselineM is the registered A–B distance, or null while registering.
        /// The distance check cannot see A and B tapped in the wrong order; use CheckOrder for that.
        /// </summary>
        public static AlignmentResult Solve(Vec3 worldA, Vec3 worldB, float? savedBaselineM, AlignmentLimits limits)
        {
            float baseline = Vec2.Distance(worldA.Xz, worldB.Xz);
            float height = worldB.Y - worldA.Y;
            float error = savedBaselineM.HasValue ? baseline - savedBaselineM.Value : float.NaN;
            var status = baseline < limits.MinBaselineM ? AlignmentStatus.BaselineTooShort
                : Math.Abs(height) > limits.DistanceToleranceM ? AlignmentStatus.HeightMismatch
                : savedBaselineM.HasValue && Math.Abs(error) > limits.DistanceToleranceM ? AlignmentStatus.BaselineMismatch
                : AlignmentStatus.Ok;
            var transform = baseline > 0 ? FromPoints(worldA, worldB) : new YawTransform(worldA, 0);
            return new AlignmentResult(status, transform, baseline, height, error);
        }

        /// <summary>
        /// Compare independent structures against both A/B orders (SPEC_MOBILE 4.4 step 5). Errors are the mean 3D
        /// distance between each observed point and its building point mapped to the world.
        /// </summary>
        public static OrderCheck CheckOrder(Vec3 worldA, Vec3 worldB, IReadOnlyList<StructureObservation> structures, float toleranceM)
        {
            if (structures == null || structures.Count == 0) throw new ArgumentException("needs at least one independent structure", nameof(structures));
            float asTapped = MeanError(FromPoints(worldA, worldB), structures);
            // Exchanged order: the real A was tapped second.
            float swapped = MeanError(FromPoints(worldB, worldA), structures);
            var verdict = asTapped <= toleranceM ? OrderVerdict.Consistent
                : swapped <= toleranceM && swapped < asTapped ? OrderVerdict.Swapped
                : OrderVerdict.Mismatch;
            return new OrderCheck(verdict, asTapped, swapped);
        }

        static float MeanError(YawTransform t, IReadOnlyList<StructureObservation> structures)
        {
            double sum = 0;
            foreach (var s in structures) sum += Vec3.Distance(t.ToWorld(s.Building), s.World);
            return (float)(sum / structures.Count);
        }
    }
}
