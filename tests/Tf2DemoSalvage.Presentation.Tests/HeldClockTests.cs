namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>A clock the viewer's pause holds (D279, above Valve): the HUD's animation clock (B913) and the shader API's (B916).</summary>
public sealed class HeldClockTests
{
    [Test]
    public void At_NeverHeld_IsTheClock()
    {
        HeldClock clock = new();

        clock.At(5d, held: false).ShouldBe(5d);
        clock.At(7.5d, held: false).ShouldBe(7.5d);
    }

    /// <remarks>Held, it keeps the value it had when the hold began; let go, it goes on from there, less the time held.</remarks>
    [Test]
    public void At_HeldWhileTheClockRuns_KeepsItsValueAndGoesOnFromIt()
    {
        HeldClock clock = new();

        clock.At(5d, held: false).ShouldBe(5d, "the control: running");
        clock.At(6d, held: true).ShouldBe(6d, "the hold's first frame is the clock then");
        clock.At(9d, held: true).ShouldBe(6d, "held three seconds");
        clock.At(10d, held: false).ShouldBe(7d, "played on, one second after the hold, no jump");
    }
}
