using FireDrill.Core;
using FireDrill.Platform.Mobile;
using FireDrill.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FireDrill.Tests.Mobile
{
    /// <summary>L4 4.2 alignment states without ARCore: None → Placed → Confirmed, and what drops them.</summary>
    public class AbAlignmentTests
    {
        GameObject _root;
        TrackedBuildingSpace _space;
        AbAlignment _align;
        long _t;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Floor");
            _space = new TrackedBuildingSpace(_root.AddComponent<BuildingView>(), 0.5f);
            _align = new AbAlignment(_root.transform, _space, new Vec2(0, 0), new Vec2(0, 3), new AlignmentLimits(1f, 0.15f));
            _t = 0;
        }

        [TearDown] public void TearDown() => Object.DestroyImmediate(_root);

        void Track(float x = 0f) => _space.Observe(++_t, new Pose(new Vector3(x, 1.6f, 0), Quaternion.identity));
        bool Place(float length = 3f) => _align.TryPlace(new Vector3(1, -1, 2), new Vector3(1 + length, -1, 2), out _);

        [Test]
        public void TapsPlaceTheRoot_ThenTheDoorCheckMakesItReady()
        {
            Track();
            _align.TapA(new Vector3(1, -1, 2));
            Assert.IsTrue(_align.WaitingForB);
            Assert.IsTrue(Place());
            Assert.IsFalse(_align.WaitingForB);
            Assert.AreEqual((AlignmentState.Placed, 1, false), (_align.State, _align.Generation, _space.Ready));
            Assert.Less(Vector3.Distance(_root.transform.TransformPoint(new Vector3(0, 0, 3)), new Vector3(4, -1, 2)), 1e-3f);
            Assert.IsTrue(_align.Confirm());
            Assert.AreEqual((AlignmentState.Confirmed, true), (_align.State, _space.Ready));
        }

        [Test]
        public void WrongLengthOrNoTracking_MovesNothing()
        {
            Assert.IsFalse(Place(), "not tracking");
            Track();
            Assert.IsFalse(_align.TryPlace(Vector3.zero, new Vector3(2, 0, 0), out var check));
            Assert.AreEqual(AlignmentStatus.BaselineMismatch, check.Status);
            Assert.AreEqual((AlignmentState.None, 0, Vector3.zero), (_align.State, _align.Generation, _root.transform.position));
            Assert.IsFalse(_align.Confirm(), "nothing to confirm");
        }

        [Test]
        public void ConfirmWhileTrackingIsLost_KeepsPlaced()
        {
            Track();
            Place();
            _space.LoseTracking();
            Assert.IsFalse(_align.Confirm());
            Assert.AreEqual(AlignmentState.Placed, _align.State);
            Track();
            Assert.IsTrue(_align.Confirm());
        }

        [Test]
        public void NearRegainKeeps_FarRegainDrops_InvalidateDrops()
        {
            Track();
            Place();
            _align.Confirm();
            _space.LoseTracking();
            Assert.AreEqual(AlignmentState.Confirmed, _align.State);
            Track(0.3f);
            Assert.AreEqual(AlignmentState.Confirmed, _align.State);
            _space.LoseTracking();
            Track(2f);
            Assert.AreEqual(AlignmentState.None, _align.State);

            Place();
            _align.Confirm();
            Place();
            Assert.AreEqual(AlignmentState.Placed, _align.State, "a new placement needs its own door check");
            _align.Invalidate();
            Assert.AreEqual(AlignmentState.None, _align.State);
        }
    }
}
