using FireDrill.Core;
using FireDrill.Runtime;
using UnityEngine;

namespace FireDrill.Platform.Mobile
{
    /// <summary>L4 4.2 alignment state.</summary>
    public enum AlignmentState
    {
        /// <summary>Never aligned, or the alignment was lost.</summary>
        None,
        /// <summary>A–B distance passed and BuildingRoot placed; the door check is still to come.</summary>
        Placed,
        /// <summary>The door outline matched. <see cref="ISpaceProvider.Ready"/> while tracking.</summary>
        Confirmed,
    }

    /// <summary>
    /// Two-point alignment of BuildingRoot on the real floor: tap A, tap B, check the distance against the map, place the
    /// root, wait for the door check. No input and no screens (MobilePlatform has those), so it runs without ARCore.
    /// Losing tracking does not change the state; <see cref="TrackedBuildingSpace"/> drops it when the camera comes back
    /// too far from where it was lost.
    /// </summary>
    public sealed class AbAlignment
    {
        readonly Transform _root;
        readonly TrackedBuildingSpace _space;
        readonly Vec2 _a, _b;
        readonly AlignmentLimits _limits;
        bool _placed;

        public AbAlignment(Transform root, TrackedBuildingSpace space, Vec2 a, Vec2 b, AlignmentLimits limits)
        {
            _root = root;
            _space = space;
            _a = a;
            _b = b;
            _limits = limits;
        }

        public AlignmentState State => _space.Aligned ? AlignmentState.Confirmed : _placed ? AlignmentState.Placed : AlignmentState.None;
        /// <summary>Counts accepted A/B pairs (0 = never aligned).</summary>
        public int Generation { get; private set; }
        /// <summary>A is tapped, B comes next.</summary>
        public bool WaitingForB { get; private set; }
        public Vector3 WorldA { get; private set; }
        /// <summary>A–B distance in the map (m).</summary>
        public float BaselineM => Vec2.Distance(_a, _b);

        public void TapA(Vector3 world)
        {
            WorldA = world;
            WaitingForB = true;
        }

        /// <summary>Place BuildingRoot from the real floor corners. False (nothing moved, A comes next again) when the pair
        /// does not match the map or the session is not tracking; <paramref name="check"/> says which.</summary>
        public bool TryPlace(Vector3 worldA, Vector3 worldB, out AlignmentResult check)
        {
            WaitingForB = false;
            check = TwoPointAlignment.Solve(new Vec3(worldA.x, worldA.y, worldA.z), new Vec3(worldB.x, worldB.y, worldB.z), BaselineM, _limits);
            if (!check.Ok || !_space.Tracking) return false;
            _space.InvalidateAlignment(); // a new placement needs its own door check
            var root = RootAlignment.Solve(worldA, worldB, _a, _b);
            _root.SetPositionAndRotation(root.position, root.rotation);
            _placed = true;
            Generation++;
            return true;
        }

        /// <summary>The door check passed. Only while tracking: false leaves the state as it was.</summary>
        public bool Confirm()
        {
            if (!_space.Tracking || State == AlignmentState.None) return false;
            _placed = false;
            _space.ConfirmAlignment();
            return true;
        }

        /// <summary>The map no longer sits on the floor (door mismatch, tracking jump, realign): start from A.</summary>
        public void Invalidate()
        {
            _placed = false;
            WaitingForB = false;
            _space.InvalidateAlignment();
        }
    }
}
