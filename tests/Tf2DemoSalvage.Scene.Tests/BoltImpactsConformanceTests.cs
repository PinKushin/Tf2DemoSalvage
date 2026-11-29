using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`StickRagdollNowTF`'s trace and `UTIL_ImpactTrace` for a `"TFBoltImpact"` dispatch (`c_tf_stickybolt.cpp:106`) (B415).</summary>
public sealed class BoltImpactsConformanceTests
{
    /// <summary>A wall at x = 100 facing −X, texinfo 7.</summary>
    private static readonly Func<(float X, float Y, float Z), (float X, float Y, float Z), BspTrace> Wall =
        static (from, to) => from.X < 100f && to.X >= 100f
            ? new BspTrace((100f - from.X) / (to.X - from.X), 7, (-1f, 0f, 0f), false, -100f)
            : new BspTrace(1f, -1, default, false);

    [Test]
    public void From_ABoltAtAWall_IsAClientImpactFromSixteenBehindIt()
    {
        // `UTIL_TraceLine( origin − dir · 16, origin + dir · 64, MASK_SOLID_BRUSHONLY )`, then `UTIL_ImpactTrace`.
        List<ShotImpact> impacts = [];

        BoltImpacts.From([Bolt((98f, 0f, 0f))], Names, Wall, impacts);

        ShotImpact impact = impacts.ShouldHaveSingleItem();

        impact.Start.ShouldBe((82f, 0f, 0f));
        impact.End.X.ShouldBe(100f, 1e-4f);
        impact.Texinfo.ShouldBe(7);
        impact.BrushOnly.ShouldBeTrue();
        impact.FromServer.ShouldBeFalse("its surface is the trace's, not a dispatched surfaceprop");
    }

    [Test]
    public void From_ABoltWithNothingAhead_IsNoImpact()
    {
        // `UTIL_ImpactTrace` returns on a fraction of 1.
        List<ShotImpact> impacts = [];

        BoltImpacts.From([Bolt((0f, 0f, 0f))], Names, Wall, impacts);

        impacts.ShouldBeEmpty();
    }

    [Test]
    public void From_AnotherEffect_IsNotABolt()
    {
        List<ShotImpact> impacts = [];

        BoltImpacts.From([Bolt((98f, 0f, 0f)) with { Name = 1 }], Names, Wall, impacts);

        impacts.ShouldBeEmpty();
    }

    [Test]
    public void Stuck_AnArrow_StandsFiveBackAlongItsFlightWithTheTeamSkin()
    {
        // `SpawnTempModel( w_arrow, origin − dir · 5, VectorAngles( dir ), … , 30, FTENT_NONE )`, `m_nSkin = m_nColor`.
        StuckArrow arrow = BoltImpacts.Stuck(
            [Bolt((98f, 0f, 0f)) with { Flags = 8, Colour = 1, Normal = (0f, 0.6f, -0.8f) }], Names, static (_, _) => false)
            .ShouldHaveSingleItem();

        arrow.Model.ShouldBe("models/weapons/w_models/w_arrow.mdl");
        arrow.At.X.ShouldBe(98f);
        arrow.At.Y.ShouldBe(-3f, 1e-4f);
        arrow.At.Z.ShouldBe(4f, 1e-4f);
        arrow.Yaw.ShouldBe(90f, 1e-3f);
        arrow.Pitch.ShouldBe(53.1301f, 1e-3f, "pointing down is a positive pitch in Source");
        arrow.Skin.ShouldBe(1);
        arrow.Life.ShouldBe(30f);
    }

    [Test]
    public void Stuck_ABoltIntoSky_LeavesNoArrow()
    {
        // `if ( tr.surface.flags & SURF_SKY ) return;` before anything is made.
        BoltImpacts.Stuck([Bolt((98f, 0f, 0f)) with { Flags = 8 }], Names, static (_, _) => true).ShouldBeEmpty();
    }

    [Test]
    public void Fill_AnArrowPastItsLife_IsGone()
    {
        // `FTENT_NONE`: no fade — the model stands until `die` and is removed there.
        StuckArrow arrow = new(0, 10, "a.mdl", (0f, 0f, 0f), 0f, 0f, 0, 1f, 30f);
        List<SceneProp> standing = [];
        List<SceneProp> gone = [];

        BoltImpacts.Fill([arrow], 10 + 1999, 0.015f, standing);
        // 2,000 ticks of the float 0.015 is 29.9999993 s, still standing; the next tick is past thirty.
        BoltImpacts.Fill([arrow], 10 + 2001, 0.015f, gone);

        standing.ShouldHaveSingleItem().ModelPath.ShouldBe("a.mdl");
        gone.ShouldBeEmpty();
    }

    /// <remarks>
    /// `die = curtime + life` against `gpGlobals->curtime` (c_tf_projectile_arrow.cpp:91-119), which a server pause holds
    /// (B880 review 14, item 1): a pause of 100 ticks keeps the arrow 100 demo ticks longer; the control has none.
    /// </remarks>
    [TestCase(true, 2109, true)]
    [TestCase(true, 2111, false)]
    [TestCase(false, 2009, true)]
    [TestCase(false, 2011, false)]
    public void Fill_AnArrowAcrossAServerPause_LivesOnTheClientsClock(bool paused, int tick, bool standing)
    {
        StuckArrow arrow = new(0, 10, "a.mdl", (0f, 0f, 0f), 0f, 0f, 0, 1f, 30f);
        List<SceneProp> into = [];

        BoltImpacts.Fill([arrow], tick, 0.015f, into, paused ? PausedClock.From(500, 600) : null);

        into.Count.ShouldBe(standing ? 1 : 0);
    }

    /// <remarks>
    /// **Freed the first frame curtime reaches `die`, never back** (B880 review 14, item 5): curtime is the client tick,
    /// which a slam moves (offset −1000, then −975: 25 ticks back). A back-step at 1000, before the arrow's 2,000 ticks
    /// are up, keeps it 25 demo ticks longer (2034 standing, 2036 gone); one at 2020, after it went, does not bring it
    /// back. The control has no slam: gone by 2034.
    /// </remarks>
    [TestCase(1000, 2034, true)]
    [TestCase(1000, 2036, false)]
    [TestCase(2020, 2020, false)]
    [TestCase(null, 2034, false)]
    public void Fill_AnArrowAcrossASlam_DiesWhenCurtimeFirstReachesItsTime(int? slam, int tick, bool standing)
    {
        StuckArrow arrow = new(0, 10, "a.mdl", (0f, 0f, 0f), 0f, 0f, 0, 1f, 30f);
        List<SceneProp> into = [];
        ClientClock clock = new();
        clock.Note(10, 1010);

        if (slam is { } at)
        {
            clock.Note(at, at + 975);
        }

        BoltImpacts.Fill([arrow], tick, 0.015f, into, clock);

        into.Count.ShouldBe(standing ? 1 : 0);
    }

    private static string? Names(int index) => index switch
    {
        0 => "TFBoltImpact",
        1 => "Impact",
        _ => null,
    };

    /// <summary>A bolt at <paramref name="at"/> flying +X — `m_vNormal` is its direction.</summary>
    private static SceneEffectDispatch Bolt((float X, float Y, float Z) at) =>
        new(10, 0, at, default, (1f, 0f, 0f), default, 0, 0f, 0, -1, 0, 0, 0, 0, 0);
}
