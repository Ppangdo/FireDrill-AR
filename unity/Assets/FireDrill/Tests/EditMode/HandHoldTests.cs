using NUnit.Framework;
using FireDrill.Core.Hands;

public class HandHoldTests
{
    HandHold hold;
    [SetUp] public void SetUp() { hold = new HandHold(); }
    bool Sample(long ms, int epoch = 1, float distance = .15f, float dot = -1, long age = 0) =>
        hold.Observe("door", epoch, ms * 1000000, (ms + age) * 1000000, 250000000, distance, dot, .15f, .5f);
    [Test] public void InclusiveBoundaryAndSingleIntent()
    {
        Assert.False(Sample(1)); Assert.False(Sample(251)); Assert.True(Sample(501)); Assert.False(Sample(502));
    }
    [TestCase(.151f,-1,0)] [TestCase(.15f,0,0)] [TestCase(.15f,-1,251)]
    public void InvalidObservationBreaksHold(float distance, float dot, int age)
    {
        Sample(1); Sample(251); Assert.False(Sample(501,1,distance,dot,age)); Assert.False(Sample(601));
    }
    [Test] public void GenerationAndGapRestartHold()
    {
        Sample(1); Sample(251); Assert.False(Sample(501,2)); Assert.False(Sample(900,2)); Assert.AreEqual(0,hold.Seconds);
    }
    [Test] public void RegisteredSensorCoordinates()
    {
        Assert.True(HandHold.Pixel(.75f,.25f,160,120,out int x,out int y));
        Assert.AreEqual(120,x); Assert.AreEqual(30,y);
        Assert.False(HandHold.Pixel(1,.5f,160,120,out _,out _));
    }
}
