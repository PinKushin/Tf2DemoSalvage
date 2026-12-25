namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>`host_framerate`'s fixed step (`Host_FilterTime`, engine.dll x64 build 1007 `0x1801a1920`).</summary>
[TestFixture]
public sealed class FrameTimeConformanceTests
{
    [TestCase(60f, 1d / 60d)]
    [TestCase(1f, 1d)]
    [TestCase(0.25f, 0.25d)]
    public void StepOf_AboveZero_IsTheValueOrItsInverseAboveOne(float value, double seconds) =>
        FrameTime.StepOf(value).ShouldNotBeNull().ShouldBe(seconds, 0.0000001);

    [TestCase(0f)]
    [TestCase(-30f)]
    public void StepOf_ZeroOrBelow_IsRealTime(float value) => FrameTime.StepOf(value).ShouldBeNull();

    [Test]
    public void Now_AcrossAFixedStepAndBack_CountsTheStepsAndNotTheWall()
    {
        double wall = 10d;
        FrameTime time = new(() => wall);

        time.BeginFrame(null);
        time.Now.ShouldBe(10d);

        for (int frame = 0; frame < 4; frame++)
        {
            wall += 5d;
            time.BeginFrame(0.25);
            wall += 1d;
        }

        time.Now.ShouldBe(16d, 0.0000001, "15 when the first step began, then four steps of a quarter");

        time.BeginFrame(null);
        time.Now.ShouldBe(16d, 0.0000001, "no jump back or ahead");
        wall += 2d;
        time.Now.ShouldBe(18d, 0.0000001);
    }

    [Test]
    public void Over_WithAStepFixed_IsTheStepOnlyWhileRunning()
    {
        FrameTime time = new(static () => 0d);
        IElapsedTime clock = time.Over(new FixedTime(0.5));

        clock.Restart();
        clock.Seconds.ShouldBe(0.5);

        time.BeginFrame(0.02);
        clock.Seconds.ShouldBe(0.02);
        clock.Reset();
        clock.Seconds.ShouldBe(0d, "a paused demo is not moved by a fixed step");
    }
}
