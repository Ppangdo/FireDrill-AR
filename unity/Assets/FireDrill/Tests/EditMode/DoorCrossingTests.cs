using System.Collections.Generic;
using FireDrill.Core;
using NUnit.Framework;

namespace FireDrill.Tests
{
    /// <summary>모바일 명세 6.3 — 문 통과: registered door width, no double toggles, no jumps after realignment.</summary>
    public class DoorCrossingTests
    {
        private const double Dt = 1.0 / 30.0;
        private DoorCrossingDetector _d;
        private double _t;

        [SetUp]
        public void SetUp()
        {
            _d = new DoorCrossingDetector(CoreTestData.Graph(), new DoorCrossingSettings
            {
                WidthMarginM = 0.15f, RearmDistanceM = 1.0f, MaxStepM = 0.5f, MaxSpeedMps = 3.0f,
            });
            _t = 0;
        }

        /// <summary>Walk in 5 cm steps at 30 Hz (1.5 m/s) and collect crossings.</summary>
        private List<DoorCrossing> Walk(float x0, float z0, float x1, float z1, int alignment = 1)
        {
            var result = new List<DoorCrossing>();
            float len = Vec2.Distance(new Vec2(x0, z0), new Vec2(x1, z1));
            int steps = System.Math.Max(1, (int)System.Math.Ceiling(len / 0.05f));
            for (int i = 0; i <= steps; i++)
            {
                float k = (float)i / steps;
                _t += Dt;
                var c = _d.Observe(new Vec3(x0 + (x1 - x0) * k, 1.6f, z0 + (z1 - z0) * k), _t, alignment);
                if (c.HasValue) result.Add(c.Value);
            }
            return result;
        }

        [Test]
        public void ThroughDoorWidth_CountsOnce()
        {
            var c = Walk(0.5f, 13f, 4f, 13f);
            Assert.AreEqual(1, c.Count);
            Assert.AreEqual("e_302_door", c[0].EdgeId);
            Assert.AreEqual("z_corr_m", c[0].From);
            Assert.AreEqual("z_lab_302", c[0].To);
        }

        [Test]
        public void NearJambWithinMargin_Counts()
        {
            // Door 302 spans z 12.55..13.45; 0.1 m past the jamb is tracking error, not a wall.
            Assert.AreEqual(1, Walk(0.5f, 13.55f, 4f, 13.55f).Count);
        }

        [Test]
        public void ThroughWall_DoesNotCount()
        {
            Assert.IsEmpty(Walk(0.5f, 11f, 4f, 11f));
            Assert.AreEqual("z_lab_302", _d.Zone);
        }

        [Test]
        public void Opening_IsNotADoor()
        {
            Assert.IsEmpty(Walk(1f, 6f, 1f, 10f));
            Assert.AreEqual("z_corr_m", _d.Zone);
        }

        [Test]
        public void JitterInDoorway_DoesNotToggleAgain()
        {
            Assert.AreEqual(1, Walk(0.5f, 13f, 2.2f, 13f).Count);
            for (int i = 0; i < 5; i++)
            {
                Assert.IsEmpty(Walk(2.2f, 13f, 1.8f, 13f));
                Assert.IsEmpty(Walk(1.8f, 13f, 2.2f, 13f));
            }
        }

        [Test]
        public void WalkingAwayRearms_SecondPassCounts()
        {
            Assert.AreEqual(1, Walk(0.5f, 13f, 4f, 13f).Count);
            var back = Walk(4f, 13f, 0.5f, 13f);
            Assert.AreEqual(1, back.Count);
            Assert.AreEqual("z_lab_302", back[0].From);
            Assert.AreEqual("z_corr_m", back[0].To);
        }

        [Test]
        public void JumpAcrossDoor_IsNotACrossing()
        {
            Walk(0.5f, 13f, 1.5f, 13f);
            _t += Dt;
            Assert.IsNull(_d.Observe(new Vec3(3.5f, 1.6f, 13f), _t, 1)); // 2 m in one frame
            Assert.IsEmpty(Walk(3.5f, 13f, 5f, 13f));
            Assert.AreEqual("z_lab_302", _d.Zone);
        }

        [Test]
        public void NewAlignment_ReseedsWithoutCrossing()
        {
            Walk(0.5f, 13f, 1.8f, 13f, alignment: 1);
            // Realigned: the map moved under the trainee, who now appears just inside the lab.
            Assert.IsEmpty(Walk(2.3f, 13f, 4f, 13f, alignment: 2));
            Assert.AreEqual("z_lab_302", _d.Zone);
        }

        [Test]
        public void SeedInDoorway_StepOutDoesNotCount()
        {
            Assert.IsEmpty(Walk(1.9f, 13f, 4f, 13f));
        }

        [Test]
        public void Reset_ReseedsOnNextSample()
        {
            Walk(0.5f, 13f, 1.8f, 13f);
            _d.Reset();
            Assert.IsNull(_d.Zone);
            Assert.IsEmpty(Walk(2.3f, 13f, 4f, 13f));
        }

        [Test]
        public void ExitDoor_Counts()
        {
            var c = Walk(1f, 22.5f, 1f, 25.5f);
            Assert.AreEqual(1, c.Count);
            Assert.AreEqual("e_stair_a", c[0].EdgeId);
            Assert.AreEqual("z_exit_stair_a", c[0].To);
        }
    }
}
