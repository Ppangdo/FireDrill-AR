using UnityEngine;

namespace FireDrill.Runtime
{
    // A camera session owns one instance. Tracking loss invalidates the floor alignment
    // even if the camera starts delivering poses again before the next gameplay tick.
    public sealed class TrackedBuildingSpace : ISpaceProvider
    {
        private readonly BuildingView _building;
        private Pose _worldPose;
        private long _timestampNs = -1;

        public TrackedBuildingSpace(BuildingView building) => _building = building;

        public bool Tracking { get; private set; }
        public bool Ready { get; private set; }
        public Matrix4x4 BuildingToWorld => _building.BuildingToWorld;

        public void Observe(long timestampNs, Pose cameraWorldPose)
        {
            if (timestampNs <= _timestampNs) return;
            _timestampNs = timestampNs;
            _worldPose = cameraWorldPose;
            Tracking = true;
        }

        public void LoseTracking()
        {
            Tracking = false;
            Ready = false;
        }

        // Call after placing BuildingRoot and checking the independent door frame.
        public void ConfirmAlignment() => Ready = Tracking;

        public bool TryReadHead(out Pose buildingPose, out long timestampNs)
        {
            timestampNs = _timestampNs;
            buildingPose = Ready ? _building.ToBuildingPose(_worldPose) : default;
            return Ready;
        }
    }
}
