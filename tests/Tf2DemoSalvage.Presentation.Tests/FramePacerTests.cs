namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>When the next frame is due, and what to do until it is.</summary>
/// <remarks>
/// **This was `MainForm.FrameIsDue` and `MainForm.WaitForTheNextFrame`** (B208), which between them
/// computed `1d / FrameRateLimit` twice — the same quantity, derived independently in two methods
/// that had to agree.
///
/// **The pacing POLICY is here; the threading primitive stays in the window.** `Thread.Sleep` and
/// `Thread.Yield` belong with the message pump, and keeping them out of this type is what lets the
/// decision be tested without any test ever sleeping.
/// </remarks>
public sealed class FramePacerTests
{
    [Test]
    public void AwaitsTraffic_AfterACrossThreadCall_Waits() =>
        // WM_USER (0x0400): how COM delivers a call into this STA, which is what UI Automation sends,
        // one call after each reply. Rendering a slow frame between them timed CI's FindFirst out.
        FramePacer.AwaitsTraffic(0x0400, automation: true).ShouldBeTrue();

    /// <summary>A seek waiting on the walk draws at 2 a second, but answers a key or the mouse at once (B1000).</summary>
    [TestCase(false, 0u, 300)]
    [TestCase(true, 0u, 2)]
    [TestCase(true, 0x000Fu, 2, Description = "WM_PAINT: the transport bar's own, after every frame")]
    [TestCase(true, 0x0100u, 300, Description = "WM_KEYDOWN")]
    [TestCase(true, 0x0200u, 300, Description = "WM_MOUSEMOVE")]
    public void Limit_WhileASeekWaits_IsTwoASecondUnlessInputCame(bool seekWaits, uint endedBy, int limit) =>
        FramePacer.Limit(300, seekWaits, endedBy).ShouldBe(limit);

    [Test]
    public void AwaitsTraffic_AfterInputOrNothing_DoesNotWait()
    {
        FramePacer.AwaitsTraffic(0, automation: true).ShouldBeFalse();       // the queue emptied; nothing is in flight
        FramePacer.AwaitsTraffic(0x0200, automation: true).ShouldBeFalse();  // WM_MOUSEMOVE
        FramePacer.AwaitsTraffic(0x0100, automation: true).ShouldBeFalse();  // WM_KEYDOWN
        FramePacer.AwaitsTraffic(0x020E, automation: true).ShouldBeFalse();  // WM_MOUSEHWHEEL, the last mouse message
    }

    [Test]
    public void AwaitsTraffic_AfterAPaintWithAnAutomationClient_Waits() =>
        // WM_PAINT (0x000F) with a UIA client attached: the original rule, a frame's own paint included, because a
        // call served without a frame also ends in a paint, and the next call follows the reply. Narrowing this to
        // "paints that drew no frame" timed ExportCompileUiTests out on CI's 68 ms software frames (finding 88).
        FramePacer.AwaitsTraffic(0x000F, automation: true).ShouldBeTrue();

    [Test]
    public void AwaitsTraffic_WithNoAutomationClient_NeverWaits()
    {
        // No UIA client, no cross-thread traffic to wait for: the transport bar's paint after every frame cost the
        // 1 ms wait on every frame (finding 88, the 'between' bucket).
        FramePacer.AwaitsTraffic(0x000F, automation: false).ShouldBeFalse();
        FramePacer.AwaitsTraffic(0x0400, automation: false).ShouldBeFalse();
    }

    [Test]
    public void IsDue_WithNoLimitSet_IsAlwaysDue()
    {
        // Zero and below mean "as fast as the machine will go", which is the default and the case
        // that must not accidentally acquire a budget of infinity or a division by zero.
        FramePacer.IsDue(sinceLastFrame: 0d, framesPerSecond: 0).ShouldBeTrue();
        FramePacer.IsDue(sinceLastFrame: 0d, framesPerSecond: -1).ShouldBeTrue();
    }

    [Test]
    public void IsDue_BeforeTheBudgetIsSpent_IsNotDue()
    {
        // At 60 fps the budget is 16.7 ms, so 8 ms in is early.
        FramePacer.IsDue(sinceLastFrame: 0.008d, framesPerSecond: 60).ShouldBeFalse();
    }

    [Test]
    public void IsDue_OnceTheBudgetIsSpent_IsDue()
    {
        // **The control for the case above.** Without a due case, "not due" would be satisfied by a
        // pacer that never let a frame through at all — which is a black window, not a slow one.
        FramePacer.IsDue(sinceLastFrame: 0.020d, framesPerSecond: 60).ShouldBeTrue();
    }

    [Test]
    public void Budget_ForACommonRate_IsItsReciprocal()
    {
        // Stated once so the two callers cannot derive it differently, which is what they did.
        FramePacer.Budget(60).ShouldBe(1d / 60d, 1e-9);
        FramePacer.Budget(144).ShouldBe(1d / 144d, 1e-9);
    }

    [Test]
    public void WaitFor_WithPlentyOfTimeLeft_Sleeps()
    {
        // **A whole scheduler quantum or more remaining means sleeping is safe**, and sleeping is
        // what gives the CPU back. At 30 fps the budget is 33 ms, so 1 ms in leaves 32 — far more
        // than the granularity a sleep can resolve.
        FramePacer.WaitFor(sinceLastFrame: 0.001d, framesPerSecond: 30)
            .ShouldBe(FrameWait.Sleep);
    }

    [Test]
    public void WaitFor_WithLessThanASchedulerQuantumLeft_YieldsInstead()
    {
        // **The reason a threshold exists at all.** `Thread.Sleep(1)` does not return in 1 ms — it
        // returns on the next scheduler tick, about 16 ms away. Sleeping with less than that left
        // overshoots the frame and turns a limiter into a stutter, so the last stretch is spun.
        FramePacer.WaitFor(sinceLastFrame: 0.030d, framesPerSecond: 30)
            .ShouldBe(FrameWait.Yield);
    }

    [Test]
    public void WaitFor_WithNoLimitSet_DoesNotWaitAtAll()
    {
        // Uncapped means uncapped: neither sleeping nor yielding, or the "no limit" setting would
        // quietly cost a scheduler round trip per frame.
        FramePacer.WaitFor(sinceLastFrame: 0d, framesPerSecond: 0).ShouldBe(FrameWait.None);
    }
}
