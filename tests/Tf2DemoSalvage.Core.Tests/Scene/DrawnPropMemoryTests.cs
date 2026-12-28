using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The host hands an entity that stands as it stood back as the same prop: what a scene remembers of a prop is keyed by the
/// object (`DrawTally`), so a new one each frame throws all of that away.
/// </summary>
public sealed class DrawnPropMemoryTests
{
    /// <summary>
    /// The same object while nothing changes; a new one with the new place on the update that moves it (the control); and
    /// the same again after. No interpolation window, so an origin lands with its packet.
    /// </summary>
    [Test]
    public void PropsInto_AcrossFramesOfAStandingThenMovedEntity_IsANewObjectOnlyWhenItMoves()
    {
        PlayedDemo played = PlayedDemo.Recorded(
            SyntheticBeam.Demo([(10, 0f, 0f, 500f), (20, 100f, 0f, 500f), (30, 100f, 0f, 500f)]),
            new ClientInterp(0f, 0f, 66f),
            static () => new ClientEntityList(_ => false));
        DemoHost host = played.At(12);
        SceneProp first = Only(host);

        host.RunFrame(host.IntervalPerTick);
        SceneProp again = Only(host);
        while (host.PlaybackTick < 24)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        SceneProp moved = Only(host);
        host.RunFrame(host.IntervalPerTick);

        ReferenceEquals(again, first).ShouldBeTrue("nothing was sent between");
        (first.Pose.X, moved.Pose.X).ShouldBe((0f, 100f), "the control: the update at 20 moved it");
        ReferenceEquals(Only(host), moved).ShouldBeTrue();
    }

    /// <summary>One list however many ask within a frame, and one rebuilt by the next.</summary>
    [Test]
    public void PlayersNow_AskedTwiceInAFrameAndOnceInTheNext_IsBuiltOncePerFrame()
    {
        PlayedDemo played = PlayedDemo.Recorded(
            SyntheticPlayer.DemoOfConditionsOverTicks(0.015f, (100, 0), (110, 1 << PlayerConditions.Burning), (120, 1 << PlayerConditions.Burning)),
            new ClientInterp(0f, 0f, 66f),
            static () => new ClientEntityList(_ => false));
        DemoHost host = played.At(112);

        float? asked = host.PlayersNow().Single().BurningFor;
        float? askedAgain = host.PlayersNow().Single().BurningFor;
        host.RunFrame(host.IntervalPerTick);
        float? next = host.PlayersNow().Single().BurningFor;

        askedAgain.ShouldBe(asked);
        (next - asked).ShouldNotBeNull().ShouldBe(host.IntervalPerTick, 0.0001f, "the burn clock moved on by the frame");
    }

    /// <summary>
    /// A pause moves everything interpolated to where it was last received (`c_baseentity.cpp:2843-2849`), after the frame's
    /// players were read; and playing on puts them back. The player runs between two origins at the default window.
    /// </summary>
    [Test]
    public void PlayersNow_PausedAndGivenBackAfterARead_FollowsTheEntities()
    {
        PlayedDemo played = PlayedDemo.Recorded(
            SyntheticPlayer.DemoOfGestures(
                0.015f, SceneTeams.Red, 3, rules: null, alwaysLoser: false,
                [.. Enumerable.Range(0, 20).Select(static at =>
                    new SyntheticPlayer.GestureSnapshot(100 + at, 0f, PlayerActivityState.OnGround) { X = 4f * at })]),
            new ClientInterp(),
            static () => new ClientEntityList(static entity => entity.IsPlayer));
        DemoHost host = played.At(115);
        ClientEntityList list = host.Entities.ShouldNotBeNull();

        float drawn = host.PlayersNow().Single().X;
        list.HoldPaused(host.WholeTickTime);
        float paused = host.PlayersNow().Single().X;
        list.ReleasePaused().ShouldBeTrue();
        float resumed = host.PlayersNow().Single().X;

        paused.ShouldBeGreaterThan(drawn + 4f, "the last received origin is a window ahead of the drawn one");
        resumed.ShouldBe(drawn);
    }

    private static SceneProp Only(DemoHost host)
    {
        List<SceneProp> props = [];
        host.PropsInto(props);
        return props.Single();
    }
}
