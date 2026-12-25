using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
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
    private const int Span = FramePresenter.ShotTicks + 1;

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

    /// <summary>
    /// B1025: where a projectile gone was last, asked each frame of its trail's fade and found once; a clock gone back asks again, and one gone
    /// before every tick kept is nowhere, found once too.
    /// </summary>
    [Test]
    public void LastShot_AskedAgain_AnswersTheSameUntilTheClockGoesBack()
    {
        (float CurTime, float X, float Y, float Z) born = (1f, 0f, 0f, 0f), other = (2f, 0f, 0f, 0f);
        DrawnPlayerHistory history = new();
        for (int tick = 100; tick <= 110; tick++)
        {
            history.Keep(tick, [], []);
            history.KeepShot(tick, 60, new DrawnShot(born, ParticleControlPoint.Unoriented(new Vector3(tick, 0f, 0f)), null));
        }

        float? X(int tick, (float CurTime, float X, float Y, float Z) of) => history.LastShot(tick, 60, of)?.Stands.At.X;

        X(120, born).ShouldBe(110f);
        X(121, born).ShouldBe(110f);
        X(110 + Span, born).ShouldBe(110f, "kept from when it was found, its tick no longer in reach");
        X(105, born).ShouldBe(105f, "the clock went back");
        X(120, other).ShouldBeNull("another projectile");
        X(121, other).ShouldBeNull();
        X(121, born).ShouldBe(110f);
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
        BurstEffects bursts = new(new ParticleEffects(), new FakePosedEntities(), new RecordingLogger());
        DemoMoments demo = Hosted.Build(SyntheticDemo.Containing());

        bursts.KeepDrawn(demo, 10, [At(1f)], [], playing: true);
        bursts.KeepDrawn(demo, 10, [At(2f)], [], playing: false);
        bursts.KeepDrawn(demo, 11, [At(3f)], [], playing: false);

        bursts.Drawn.PlayersAt(10)[5].X.ShouldBe(1f);
        bursts.Drawn.PlayersAt(11)[5].X.ShouldBe(3f);

        bursts.KeepDrawn(Hosted.Build(SyntheticDemo.Containing()), 11, [At(4f)], [], playing: true);

        bursts.Drawn.Holds(10).ShouldBeFalse();
        bursts.Drawn.PlayersAt(11)[5].X.ShouldBe(4f);
    }

    /// <summary>
    /// B1025: each tick keeps where the client has every projectile, a rocket's with its `trail` attachment, for the trail a seek replays;
    /// a player is none. The rocket flies 15 units a tick.
    /// </summary>
    [Test]
    public void KeepDrawn_ARocketInFlight_KeepsItsPlaceAndItsTailEachTick()
    {
        FakePosedEntities models = new();
        BurstEffects bursts = new(new ParticleEffects(), models, new RecordingLogger());
        DemoMoments demo = Hosted.Build(SyntheticRocket.DemoOverTicks(
            0.015f, (100, 0f, 0f, 64f), (110, 150f, 0f, 64f), (120, 300f, 0f, 64f)));
        ParticleControlPoint tail = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));

        models.Named[(SyntheticRocket.RocketEntityIndex, "trail")] = tail;

        for (int tick = 100; tick <= 118; tick++)
        {
            demo.Run(tick, playing: true);
            demo.Playback.Render(ViewGates.Drawn);
            bursts.KeepDrawn(demo, tick, [], [], playing: true);
        }

        ClientEntityList entities = demo.Host.ShouldNotBeNull().Entities.ShouldNotBeNull();
        ClientEntity rocket = entities.Get(SyntheticRocket.RocketEntityIndex).ShouldNotBeNull();
        DrawnShot now = bursts.Drawn.ShotAt(118, rocket.Index, rocket.Created.ShouldNotBeNull()).ShouldNotBeNull();
        DrawnShot before = bursts.Drawn.ShotAt(112, rocket.Index, rocket.Created.Value).ShouldNotBeNull();

        now.Stands.At.ShouldBe(new Vector3(rocket.AbsOrigin.X, rocket.AbsOrigin.Y, rocket.AbsOrigin.Z));
        (now.Stands.At.X - before.Stands.At.X).ShouldBeGreaterThan(0f, "the tick's own place");
        now.Tail.ShouldBe(tail);
        entities.Get(SyntheticRocket.OwnerEntityIndex).ShouldNotBeNull().Created.ShouldNotBeNull();
        bursts.Drawn.ShotAt(118, SyntheticRocket.OwnerEntityIndex, entities.Get(SyntheticRocket.OwnerEntityIndex)!.Created!.Value).ShouldBeNull();
        bursts.Drawn.LastShot(125, rocket.Index, rocket.Created.Value).ShouldBe(now, "gone since, it is where it was last");
    }
}
