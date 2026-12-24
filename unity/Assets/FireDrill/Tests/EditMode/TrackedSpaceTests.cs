using FireDrill.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FireDrill.Tests
{
    /// <summary>L4 4.6 / I13: tracking and alignment are separate. Short losses keep the alignment; a regain far from
    /// where tracking was lost drops it; InvalidateAlignment keeps Ready false until the next confirmation.</summary>
    public class TrackedSpaceTests
    {
        private GameObject _root;

        [SetUp] public void SetUp() => _root = new GameObject("Floor");
        [TearDown] public void TearDown() => Object.DestroyImmediate(_root);

        private TrackedBuildingSpace Aligned(float maxJumpM)
        {
            var space = new TrackedBuildingSpace(_root.AddComponent<BuildingView>(), maxJumpM);
            space.Observe(1, new Pose(Vector3.zero, Quaternion.identity));
            space.ConfirmAlignment();
            Assert.IsTrue(space.Ready);
            return space;
        }

        [Test]
        public void ShortLoss_SamePlace_KeepsAlignment()
        {
            var space = Aligned(0.5f);
            space.LoseTracking();
            Assert.IsFalse(space.Tracking);
            Assert.IsFalse(space.Ready, "not ready while not tracking");
            Assert.IsTrue(space.Aligned);
            Assert.IsFalse(space.TryReadHead(out _, out _));

            space.Observe(2, new Pose(new Vector3(0.3f, 0.4f, 0.3f), Quaternion.identity)); // 0.42 m sideways, 0.4 m up
            Assert.IsTrue(space.Ready, "within max_regain_jump_m (height ignored)");
            Assert.AreEqual(0.4243f, space.LastRegainJumpM, 1e-3f);
            Assert.IsTrue(space.TryReadHead(out _, out long t));
            Assert.AreEqual(2, t);
        }

        [Test]
        public void RegainFarAway_DropsAlignment_UntilConfirmedAgain()
        {
            var space = Aligned(0.5f);
            space.LoseTracking();
            space.Observe(2, new Pose(new Vector3(0.6f, 0, 0), Quaternion.identity));
            Assert.IsTrue(space.Tracking);
            Assert.IsFalse(space.Aligned, "0.6 m > 0.5 m: the map is off the floor");
            Assert.IsFalse(space.Ready);
            space.Observe(3, new Pose(Vector3.zero, Quaternion.identity));
            Assert.IsFalse(space.Ready, "walking back does not restore it");
            space.ConfirmAlignment();
            Assert.IsTrue(space.Ready);
        }

        [Test]
        public void InvalidateAlignment_KeepsReadyFalse_ThroughLossAndRegain()
        {
            var space = Aligned(0.5f);
            space.InvalidateAlignment();
            Assert.IsFalse(space.Ready);
            space.LoseTracking();
            space.Observe(2, new Pose(Vector3.zero, Quaternion.identity));
            Assert.IsTrue(space.Tracking);
            Assert.IsFalse(space.Ready);
        }

        [Test]
        public void Confirm_OnlyWhileTracking()
        {
            var space = new TrackedBuildingSpace(_root.AddComponent<BuildingView>(), 0.5f);
            space.ConfirmAlignment();
            Assert.IsFalse(space.Aligned, "never tracked");
            space.Observe(1, Pose.identity);
            space.LoseTracking();
            space.ConfirmAlignment();
            Assert.IsFalse(space.Aligned, "not tracking now");
            Assert.IsTrue(float.IsNaN(space.LastRegainJumpM));
        }
    }
}
