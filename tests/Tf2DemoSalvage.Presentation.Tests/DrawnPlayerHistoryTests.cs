using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// Where each played frame drew the players, kept for the effects a landing steps again: a followed point reads its entity
/// one frame at a time (`CParticleProperty::UpdateControlPoint`, particle_property.cpp:560-640).
/// </summary>
public sealed class DrawnPlayerHistoryTests
{
    private const int Span = SceneCheckpoints.PreRollTicks + 1;

    private static ScenePlayer At(float x) => new(5, x, 0f, 0f, 2, 100, 1);

    [Test]
    public void Keep_ATickAgain_ReplacesWhatItHeld()
    {
        DrawnPlayerHistory history = new();

        history.Keep(100, [At(1f), new ScenePlayer(6, 9f, 0f, 0f, 2, 100, 1)], [new SceneDormantPlayer(7, 3f, 0f, 0f, true)]);
        history.Keep(100, [At(2f)], []);

        history.PlayersAt(100).Count.ShouldBe(1);
        history.PlayersAt(100)[5].X.ShouldBe(2f);
        history.DormantAt(100).ShouldBeEmpty();
    }

    /// <summary>A seek's whole window and its landing are held at once; the tick before the window has given up its place.</summary>
    [TestCase(1000)]
    [TestCase(20)]
    public void Keep_AWindowAndItsLanding_HoldsEachAndNoEarlierTick(int landing)
    {
        DrawnPlayerHistory history = new();

        // From below zero in the second case: a demo's first tick can be negative.
        for (int tick = landing - Span; tick <= landing; tick++)
        {
            history.Keep(tick, [At(tick)], [new SceneDormantPlayer(7, tick, 0f, 0f, true)]);
        }

        for (int tick = landing - Span + 1; tick <= landing; tick++)
        {
            history.PlayersAt(tick)[5].X.ShouldBe(tick);
            history.DormantAt(tick)[0].X.ShouldBe(tick);
        }

        history.Holds(landing - Span).ShouldBeFalse();
        history.PlayersAt(landing - Span).ShouldBeEmpty();
        history.DormantAt(landing - Span).ShouldBeEmpty();
    }

    [Test]
    public void Forget_AKeptTick_IsHeldNoLonger()
    {
        DrawnPlayerHistory history = new();
        history.Keep(0, [At(1f)], []);
        history.Holds(0).ShouldBeTrue("the control");

        history.Forget();

        history.Holds(0).ShouldBeFalse();
    }

    /// <summary>
    /// A paused frame draws players at their last received place (B399), so it takes no played tick's place; one nothing
    /// played keeps the paused frame's. Another demo's ticks are not this one's.
    /// </summary>
    [Test]
    public void KeepDrawn_APausedFrameOverAPlayedOne_KeepsThePlayedOne()
    {
        BurstEffects bursts = new(new ParticleEffects(), new FakePosedEntities(), new BulletStrikes(new FakePosedEntities(), new RecordingLogger()), new RecordingLogger());
        DemoTimeline demo = DemoTimeline.Build(SyntheticDemo.Containing());

        bursts.KeepDrawn(demo, 10, [At(1f)], [], playing: true);
        bursts.KeepDrawn(demo, 10, [At(2f)], [], playing: false);
        bursts.KeepDrawn(demo, 11, [At(3f)], [], playing: false);

        bursts.Drawn.PlayersAt(10)[5].X.ShouldBe(1f);
        bursts.Drawn.PlayersAt(11)[5].X.ShouldBe(3f);

        bursts.KeepDrawn(DemoTimeline.Build(SyntheticDemo.Containing()), 11, [At(4f)], [], playing: true);

        bursts.Drawn.Holds(10).ShouldBeFalse();
        bursts.Drawn.PlayersAt(11)[5].X.ShouldBe(4f);
    }
}
