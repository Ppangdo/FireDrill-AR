using System;
using System.IO;
using FireDrill.Core;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FireDrill.Tests
{
    /// <summary>Walked distance and the diagnostic log line format (SPEC_MOBILE 4.6, 8).</summary>
    public class WalkMeterTests
    {
        static WalkMeter New() => new WalkMeter(0.05f, 0.5f, 3f);

        [Test]
        public void StraightWalk_IsCountedOnTheFloorOnly()
        {
            var m = New();
            for (int i = 0; i <= 50; i++) // 3 m at 1.8 m/s (30 Hz), head bobbing up and down
                Assert.IsNull(m.Observe(new Vec3(0f, 1.6f + 0.03f * (i % 2), i * 0.06f), i / 30.0));
            Assert.AreEqual(3.0, m.TotalM, 1e-4);
            Assert.AreEqual(0, m.Jumps);
        }

        [Test]
        public void SwayBelowMinStep_IsNotWalking()
        {
            var m = New();
            for (int i = 0; i < 300; i++)
                m.Observe(new Vec3(0.02f * (float)Math.Sin(i * 0.3), 1.6f, 0.02f * (float)Math.Cos(i * 0.5)), i / 30.0);
            Assert.AreEqual(0.0, m.TotalM);
        }

        [Test]
        public void Jump_IsReportedNotCounted_AndBreakReseeds()
        {
            var m = New();
            m.Observe(new Vec3(0, 0, 0), 0.0);
            m.Observe(new Vec3(0, 0, 0.1f), 0.033);
            var jump = m.Observe(new Vec3(1.5f, 0, 0.1f), 0.066);
            Assert.AreEqual(1.5f, jump.Value, 1e-4f, "relocalisation: 1.5 m in one frame");
            Assert.AreEqual(1, m.Jumps);
            m.Observe(new Vec3(1.5f, 0, 0.2f), 0.1);
            Assert.AreEqual(0.2, m.TotalM, 1e-4);

            m.Break(); // tracking lost: the gap is not walked
            Assert.IsNull(m.Observe(new Vec3(5f, 0, 5f), 3.0));
            m.Observe(new Vec3(5f, 0, 5.3f), 3.2);
            Assert.AreEqual(0.5, m.TotalM, 1e-4);
            Assert.AreEqual(1, m.Jumps);
        }

        [Test]
        public void LongFrameGap_AllowsTheDistanceWalkedMeanwhile()
        {
            var m = New();
            m.Observe(new Vec3(0, 0, 0), 0.0);
            Assert.IsNull(m.Observe(new Vec3(0, 0, 1.2f), 0.5), "1.2 m in 0.5 s is under 3 m/s");
            Assert.AreEqual(1.2, m.TotalM, 1e-4);
        }

        [Test]
        public void DiagLog_WritesOneObjectPerLine_InTheContractShape()
        {
            var text = new StringWriter();
            double now = 12.34567;
            var log = new DiagLog(text, "20261206-120000", () => now);
            log.Write("mark", new { Index = 2, Head = new Vec3(1f, 1.6f, 2f), WalkedM = 12.5 });
            now = 13.0;
            log.Write("track");
            var lines = text.ToString().Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            Assert.AreEqual(2, lines.Length);
            var first = JObject.Parse(lines[0]);
            Assert.AreEqual(1, (int)first["schema_version"]);
            Assert.AreEqual("20261206-120000", (string)first["session"]);
            Assert.AreEqual(1, (int)first["seq"]);
            Assert.AreEqual(12.346, (double)first["t_s"], 1e-9);
            Assert.AreEqual("mark", (string)first["type"]);
            Assert.AreEqual(2, (int)first["data"]["index"], "snake_case like the run log");
            Assert.AreEqual(3, ((JArray)first["data"]["head"]).Count, "vectors as arrays");
            var second = JObject.Parse(lines[1]);
            Assert.AreEqual(2, (int)second["seq"]);
            Assert.AreEqual(0, ((JObject)second["data"]).Count);
            Assert.AreEqual(2, log.Count);
        }

        [Test]
        public void DiagLog_StopsOnAWriteFailure_WithoutThrowing()
        {
            var broken = new StringWriter();
            var log = new DiagLog(broken, "s", () => 0);
            broken.Dispose();
            log.Write("sample", new { A = 1 });
            Assert.IsFalse(log.Open);
            Assert.IsNotNull(log.Error);
            Assert.AreEqual(0, log.Count);
            log.Write("sample"); // ignored
            Assert.Throws<ArgumentException>(() => new DiagLog(new StringWriter(), "s", () => 0).Write("x", "not an object"));
        }
    }
}
