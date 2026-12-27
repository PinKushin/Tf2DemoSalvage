using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`render_rope` and `render_screen_velocity_rotate`, against `builtin_particle_render_ops.obj` and `splinecard_vsxx.fxc` (B984).</summary>
[TestFixture]
public sealed class ParticleRopesConformanceTests
{
    private static readonly Vector3 Above = new(5f, 0f, 100f);

    /// <summary>
    /// A sprite card's: two pairs to the one segment and one at its end, a radius ACROSS and not either side, V by length · texel over
    /// the count, u from 1 on the shader's side 0, and the first particle's color all along.
    /// </summary>
    [Test]
    public void Build_ASpriteCardRope_StandsAPairAtEachStep()
    {
        List<DetailSpriteVertex> corners = Built(spriteCard: true);

        corners.Count.ShouldBe(12);
        (corners[0].X, MathF.Abs(corners[0].Y), corners[0].U, corners[0].V).ShouldBe((0f, 1f, 1f, 8f), "scrolled by 2 s at 4");
        (corners[1].Y + corners[0].Y, corners[1].U).ShouldBe((0f, 0f));
        (corners[2].X, corners[2].V).ShouldBe((5f, 18f), "half of 10 units at 2 a unit");
        (corners[^1].X, corners[^1].V).ShouldBe((10f, 28f));
        (corners[^1].Red, corners[^1].Green, corners[^1].Alpha).ShouldBe((1f, 0f, 0.5f), "the first particle's tint and the last but one's alpha");
    }

    /// <summary>Any other shader's is a beam: V over the height, each particle's own color, the ends drawn at their own places.</summary>
    [Test]
    public void Build_AnotherShadersRope_IsABeam()
    {
        List<DetailSpriteVertex> corners = Built(spriteCard: false);

        corners.Count.ShouldBe(12);
        corners[0].V.ShouldBe(8f / 32f, 1e-5f);
        corners[^1].V.ShouldBe(18f / 32f, 1e-5f);
        (corners[^1].X, corners[^1].Red, corners[^1].Green, corners[^1].Alpha).ShouldBe((10f, 0f, 1f, 1f));
    }

    /// <summary>`C_OP_RenderRope::GetReadAttributes` is 0xc9, which has no `ALPHA2` (B1040): a rope is drawn at the first alone.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_ParticlesWithASecondAlpha_TakesNothingOfIt(bool spriteCard) =>
        Built(spriteCard, secondAlpha: 0.25f).ShouldBe(Built(spriteCard));

    /// <summary>`splinecard_vsxx.fxc:62` gives a rope no place on the screen (B1081); a beam's cards are `spritecard`'s, or another shader's.</summary>
    [TestCase(true, DetailSpriteVertex.Spline)]
    [TestCase(false, 0f)]
    public void Build_ASpriteCardsRope_SaysItIsASpline(bool spriteCard, float blend) =>
        Built(spriteCard).ConvertAll(static corner => corner.Blend).Distinct().ShouldBe([blend]);

    /// <summary>One particle is no rope.</summary>
    [Test]
    public void Build_OneParticle_DrawsNothing()
    {
        ParticleStore store = new();
        List<DetailSpriteVertex> corners = [];

        store.Add(Vector3.Zero, 1f);
        ParticleRopes.Build(store, Rope(), spriteCard: true, 16, Above, corners);

        corners.ShouldBeEmpty();
    }

    /// <summary>`atan2( up, right )` of the step across the screen, plus the forward angle.</summary>
    [Test]
    public void TurnAcrossTheScreen_FlyingUp_IsAQuarterTurnAndTheAngle()
    {
        ParticleStore store = new();

        store.Add(new Vector3(0f, 0f, 3f), 1f);
        store.Move(0, new Vector3(0f, 0f, 3f), Vector3.Zero);
        store.TurnAcrossTheScreen(Vector3.UnitY, Vector3.UnitZ, 1f);

        store.RotationOf(0).ShouldBe((MathF.PI / 2f) + 1f, 1e-5f);
    }

    private static List<DetailSpriteVertex> Built(bool spriteCard, float secondAlpha = 1f)
    {
        ParticleStore store = new();
        List<DetailSpriteVertex> corners = [];

        store.Tick(2f);
        store.Add(Vector3.Zero, 9f);
        store.Add(new Vector3(10f, 0f, 0f), 9f);
        store.Resize(0, 2f);
        store.Resize(1, 2f);
        store.Colour(0, new Vector3(255f, 0f, 0f));
        store.Colour(1, new Vector3(0f, 255f, 0f));
        store.Fade(0, 0.5f);
        store.SecondAlpha[0] = store.SecondAlpha[1] = secondAlpha;
        ParticleRopes.Build(store, Rope(), spriteCard, 16, Above, corners);

        return corners;
    }

    private static ParticleFunction Rope()
    {
        Dictionary<string, DmxValue> stated = new(StringComparer.Ordinal)
        {
            ["subdivision_count"] = new DmxValue(DmxAttributeType.Whole, 2d),
            ["texel_size"] = new DmxValue(DmxAttributeType.Real, 2d),
            ["texture_scroll_rate"] = new DmxValue(DmxAttributeType.Real, 4d),
        };

        return new ParticleFunction("render_rope", "rope", stated);
    }
}
