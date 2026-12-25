using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A rocket's drawn position end to end, through the full decode-and-interpolate pipeline,
/// checked against Valve's own arithmetic (B397).
/// </summary>
/// <remarks>
/// **Written because three specific hypotheses for B397 were each checked and ruled out with real
/// evidence** — the reused-index track lookup (already fixed for both the trail and model
/// resolution, B375/B389), the interpolation formula itself (confirmed bit-for-bit against Valve's
/// own compiled `Lerp_Hermite`/`TimeFixup2_Hermite`), and an accidental attachment transform (the
/// real demo's own `props` probe reports the rocket as attached to nothing). None of those explain
/// the owner's measured 185-unit gap between a rocket's spawn and its real, decoded owner.
///
/// **This is the fourth check, and it uses a rocket-shaped schema rather than a player's** —
/// `SyntheticRocket.Schema` declares `m_vecOrigin` on `DT_TFBaseRocket`, exactly as
/// `EntityStateTableTests` established for B372, run through `PlayedDemo.Build` rather than
/// `EntityStateTable` in isolation. `SyntheticInterpolationTests` already proves this arithmetic
/// correct for a PLAYER; if a rocket's own class shape diverges anywhere between the wire and the
/// drawn pose, this is where it would show.
/// </remarks>
public sealed class SyntheticRocketPositionTests
{
    private const float Interval = 1f / 66.67f;

    /// <summary>The track's render delay, taken from it rather than restated (B267).</summary>
    private static readonly int Delay =
        SceneMath.DelayTicksFor(SceneMath.Tf2TickInterval);

    [Test]
    public void PropsAt_ARocketBetweenTwoKeyframes_IsTheBlendTheDelayLandsOn()
    {
        // The client's clock has run on alone since 110's packet, so the frame at 120 stands at client tick 121 and draws
        // eight behind it: 113, three ticks into the ten-tick span from 110 to 120. The rocket covers 200 units of X in
        // that span, so it is 60 past the 110 keyframe.
        PlayedDemo played = PlayedDemo.Build(SyntheticRocket.DemoOverTicks(
            Interval,
            (100, -2478f, -2452f, 699f),
            (110, -2278f, -2452f, 699f),
            (120, -2078f, -2452f, 699f)), new ClientInterp());

        List<SceneProp> shown = [];
        played.PropsAt(120.0, shown);

        SceneProp rocket = shown.ShouldHaveSingleItem();

        rocket.Pose.X.ShouldBe(-2278f + (200f * ((11 - Delay) / 10f)), 1f);
        rocket.Pose.Y.ShouldBe(-2452f, 1f);
    }

    [Test]
    public void PropsAt_ARocket_ReportsItsRealDecodedOwner()
    {
        // **The check B397 actually needs.** Ownership is resolved through the same
        // EntityState.Owner() path B372 fixed for origin and angle, not asserted here as a value
        // that merely happens to appear — a wrong table would answer null just as it did for
        // origin before that fix, and a track with no owner is indistinguishable from one whose
        // owner property was never read at all.
        PlayedDemo played = PlayedDemo.Build(SyntheticRocket.DemoOverTicks(
            Interval, (100, -2478f, -2452f, 699f), (110, -2278f, -2452f, 699f)));

        List<SceneProp> shown = [];
        // Past the 0.2 s it is hidden for.
        played.PropsAt(120.0, shown);

        shown.ShouldHaveSingleItem().OwnedBy.ShouldBe(SyntheticRocket.OwnerEntityIndex);
    }

    [Test]
    public void PropsAt_ARocketsFirstFifthOfASecond_IsInTheSceneWithNoModel()
    {
        // `CTFBaseRocket::DrawModel` returns 0 until 0.2 s after its spawn (`tf_weaponbase_rocket.cpp:237-244`), 13.3 ticks. It is
        // in the render list all the same, and its trail starts at its creation (`:222-229`, B1024).
        PlayedDemo played = PlayedDemo.Build(SyntheticRocket.DemoOverTicks(
            Interval,
            (100, -2478f, -2452f, 699f),
            (110, -2278f, -2452f, 699f),
            (120, -2078f, -2452f, 699f)));

        played.PropsAt(112).ShouldHaveSingleItem().DrawsNoModel.ShouldBeTrue();
        played.PropsAt(115).ShouldHaveSingleItem().DrawsNoModel.ShouldBeFalse();
    }
}
