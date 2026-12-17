using System;
using System.Linq;
using FireDrill.Runtime;
using NUnit.Framework;

namespace FireDrill.Tests
{
    /// <summary>v2 stage 0 (docs/v2/INTERFACES.md I7, I14): the contract shapes exist and the v1 defaults are kept.</summary>
    public class ContractsV2Tests
    {
        [Test]
        public void IntentDefaultsKeepV1Meaning()
        {
            var i = new Intent(IntentKind.Use, "o_faucet");
            Assert.AreEqual(InputSource.Local, i.Source);
            Assert.AreEqual(0f, i.HoldSeconds);
            Assert.IsNull(i.PressId);
            Assert.IsNull(i.ServerTime);
            Assert.IsNull(i.By);
            Assert.IsNull(i.Reason);
            Assert.AreEqual(2f, new Intent(IntentKind.Use, "o_faucet", 2f).HoldSeconds);
        }

        [Test]
        public void IntentCarriesButtonStaffAndAbortFields()
        {
            var b = new Intent(IntentKind.HandleCheck, "e_lab_corr", 0.6f, InputSource.Button, "p_1", "2026-12-13T10:00:00Z");
            Assert.AreEqual(InputSource.Button, b.Source);
            Assert.AreEqual("p_1", b.PressId);
            var s = new Intent(IntentKind.Use, "o_faucet", null, InputSource.Staff, "p_2", "2026-12-13T10:00:00Z");
            Assert.IsNull(s.HoldSeconds); // staff: hold already met
            var a = new Intent(IntentKind.Abort, by: AbortBy.System, reason: AbortReason.TrackingLost);
            Assert.AreEqual(AbortBy.System, a.By);
            Assert.AreEqual(AbortReason.TrackingLost, a.Reason);
        }

        [Test]
        public void PauseReasonFlagsAreDistinct()
        {
            var values = Enum.GetValues(typeof(PauseReason)).Cast<int>().Where(v => v != 0).ToList();
            Assert.AreEqual(values.Count, values.Distinct().Count());
            Assert.IsTrue(values.All(v => (v & (v - 1)) == 0), "each reason is one bit");
            var both = PauseReason.AbortConfirm | PauseReason.TrackingHold;
            Assert.IsTrue(both.HasFlag(PauseReason.TrackingHold));
        }

        [Test]
        public void LifecycleValueTypes()
        {
            var ctx = new RunContext("r1", 1, "fm_demo_3f", 2, "s_demo_fire", null);
            Assert.IsNotNull(ctx.CheckableEdges);
            Assert.AreEqual(0, ctx.CheckableEdges.Count);
            Assert.IsFalse(new LifecycleResult(false, "not_prepared").Ok);
            var r = new IntentResult(false, "no_towel", 12.5f);
            Assert.IsFalse(r.Applied);
            Assert.AreEqual("no_towel", r.Reason);
            Assert.IsNull(new IntentResult(true).T);
        }
    }
}
