using UnityEngine;

namespace FireDrill.Runtime
{
    /// <summary>A camera session owns one instance (I13 <see cref="ISpaceProvider"/>). Tracking and alignment are
    /// separate (L4 4.6, D7): a tracking loss only stops tracking, and when tracking comes back the alignment still
    /// holds, unless the camera came back more than <see cref="MaxRegainJumpM"/> (horizontal) away from where it was
    /// lost: then the map no longer sits on the real floor and the alignment is dropped until A/B are tapped again.
    /// <see cref="Ready"/> = aligned and tracking.</summary>
    public sealed class TrackedBuildingSpace : ISpaceProvider
    {
        private readonly BuildingView _building;
        private Pose _worldPose;
        private long _timestampNs = -1;
        private bool _seen;

        public TrackedBuildingSpace(BuildingView building, float maxRegainJumpM = float.PositiveInfinity)
        {
            _building = building;
            MaxRegainJumpM = maxRegainJumpM;
        }

        /// <summary>mobile_runtime.tracking.max_regain_jump_m.</summary>
        public float MaxRegainJumpM { get; }
        /// <summary>The camera pose is being tracked now.</summary>
        public bool Tracking { get; private set; }
        /// <summary>BuildingRoot sits on the real floor (A/B placed and the door check passed). Survives short tracking
        /// losses; cleared by <see cref="InvalidateAlignment"/> or a jump on regain.</summary>
        public bool Aligned { get; private set; }
        public bool Ready => Aligned && Tracking;
        public Matrix4x4 BuildingToWorld => _building.BuildingToWorld;
        /// <summary>Horizontal distance between the last pose before the latest loss and the first pose after it (m);
        /// NaN until tracking has come back once.</summary>
        public float LastRegainJumpM { get; private set; } = float.NaN;
        /// <summary>Last tracked camera pose (world), kept through a loss.</summary>
        public Pose LastWorldPose => _worldPose;

        public void Observe(long timestampNs, Pose cameraWorldPose)
        {
            if (timestampNs <= _timestampNs) return;
            _timestampNs = timestampNs;
            if (!Tracking && _seen)
            {
                var d = cameraWorldPose.position - _worldPose.position;
                LastRegainJumpM = new Vector2(d.x, d.z).magnitude;
                if (Aligned && LastRegainJumpM > MaxRegainJumpM) Aligned = false;
            }
            _worldPose = cameraWorldPose;
            _seen = true;
            Tracking = true;
        }

        /// <summary>Tracking stopped (ARCore not tracking, app paused). The alignment is kept.</summary>
        public void LoseTracking() => Tracking = false;

        /// <summary>Call after placing BuildingRoot and checking the independent door frame. Only while tracking.</summary>
        public void ConfirmAlignment() => Aligned = Tracking;

        /// <summary>The map no longer matches the floor (door check failed, realign, AR session reset).</summary>
        public void InvalidateAlignment() => Aligned = false;

        public bool TryReadHead(out Pose buildingPose, out long timestampNs)
        {
            timestampNs = _timestampNs;
            buildingPose = Ready ? _building.ToBuildingPose(_worldPose) : default;
            return Ready;
        }
    }
}
