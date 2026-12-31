using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The HUD's reach (D275, `WindowSettings.HudSeconds`) against the Scene's own constants it cites.</summary>
public sealed class HudReachTests
{
    /// <summary>
    /// **The freeze cam's life is the observer camera's travel and hold plus the snapshot prompt's delay**: Core cannot read
    /// `ObserverCamera`, so the number is restated there and held equal here.
    /// </summary>
    [Test]
    public void FreezeCamSeconds_AgainstTheObserverCamera_IsItsTravelHoldAndSnapshotDelay() =>
        WindowSettings.FreezeCamSeconds.ShouldBe(ObserverCamera.FreezeTravelTime + ObserverCamera.FreezeTime + 1.25d, 1e-6d);

    /// <summary>
    /// **At TF2's defaults the reach is the chat's 12 s** — the death notice's 6 × 2 ties it; the freeze cam's 5.65, a Pass
    /// Time notice's 3.45, a streak banner's 3 and robot destruction's blink of 2 fall inside — 800 ticks at 0.015; a streak
    /// banner held for 20 s reaches 20.
    /// </summary>
    [Test]
    public void HudSeconds_AtTheDefaultsAndALongStreakBanner_IsTheLongestEffect()
    {
        (new WindowSettings().HudSeconds, WindowReach.HudTicks(new WindowSettings(), 0.015f)).ShouldBe((12d, 800));
        new WindowSettings { KillStreakSeconds = 20d }.HudSeconds.ShouldBe(20d);
        new WindowSettings(DeathNoticeSeconds: 1d, SayTextSeconds: 1d).HudSeconds.ShouldBe(WindowSettings.ArenaVsSeconds, "the longest of those no setting has a say in");
    }
}
