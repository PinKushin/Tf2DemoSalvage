using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>What particles are told of the game, against `CParticleSystemQuery` (`particlesystemquery.cpp:97-120`, B984).</summary>
public sealed class ParticleWorldConformanceTests
{
    /// <summary>`MASK_SOLID` and `MASK_SOLID_BRUSHONLY`.</summary>
    private const int Solid = 0x200400b, BrushOnly = 0x400b;

    /// <summary>A player's box is 24 either side, and is met by its face, unless only brushes are asked for or they are dead.</summary>
    [Test]
    public void Trace_AcrossAPlayer_StopsAtTheirBox()
    {
        BspTrace met = Asked(new ScenePlayer(1, 0f, 0f, 0f, 2, 125, 1), Solid);

        met.Fraction.ShouldBe(0.38f, 1e-5f);
        met.Normal.ShouldBe((-1f, 0f, 0f));
        Asked(new ScenePlayer(1, 0f, 0f, 0f, 2, 125, 1), BrushOnly).Fraction.ShouldBe(1f);
        Asked(new ScenePlayer(1, 0f, 0f, 0f, 2, 0, 1, LifeState: 2), Solid).Fraction.ShouldBe(1f);
    }

    /// <summary>One that starts inside a player ends where it starts, with no face: nothing is ignored, so a hat's own wearer counts.</summary>
    [Test]
    public void Trace_FromInsideAPlayer_StartsSolid()
    {
        BspTrace met = Asked(new ScenePlayer(1, -100f, 0f, 0f, 2, 125, 1), Solid);

        (met.Fraction, met.StartSolid, met.Normal).ShouldBe((0f, true, (0f, 0f, 0f)));
    }

    /// <summary>
    /// `CGameRules::ShouldCollide` (`gamerules.cpp:676-717`, B1076): a trace of `COLLISION_GROUP_DEBRIS` passes a player, whom the same trace of
    /// `COLLISION_GROUP_NONE` meets. So a rocket jump's chips fly past the jumper.
    /// </summary>
    [Test]
    public void DebrisTrace_ThroughAPlayer_MeetsNothing()
    {
        ScenePlayer player = new(1, 0f, 0f, 0f, 2, 125, 1);

        Asked(player, Solid).Fraction.ShouldBeLessThan(1f, "the control");
        Asked(player, Solid, debris: true).Fraction.ShouldBe(1f);
    }

    /// <summary>With no map nothing is met and there is no light, and with no client there is no local player.</summary>
    [Test]
    public void Take_WithNothingLoaded_AnswersNothing()
    {
        ParticleQuery query = new() { Trace = static (_, _, _) => default, Light = static _ => default, LocalPlayer = default(ParticleControlPoint) };

        ParticleWorld.Take(query, null, null, null, []);

        (query.Trace, query.Light, query.LocalPlayer).ShouldBe((null, null, null));
    }

    private static BspTrace Asked(ScenePlayer player, int mask, bool debris = false)
    {
        ParticleQuery query = new();
        MapLevel level = new(null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, default);

        ParticleWorld.Take(query, level, null, null, [player]);

        return (debris ? query.DebrisTrace : query.Trace).ShouldNotBeNull()(new Vector3(-100f, 0f, 40f), new Vector3(100f, 0f, 40f), mask);
    }
}
