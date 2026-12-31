using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>Which way a particle's card is turned, against `spritecard_vsxx.fxc:230-287` and `C_OP_RenderSprites` (B984).</summary>
/// <remarks>The eye is 10 back along −x looking along +x, so the view's right is −y and its up z. Each value is worked from the shader.</remarks>
[TestFixture]
public sealed class SpriteFacingConformanceTests
{
    private const float Half = MathF.PI / 2f;

    private static readonly Vector3 Eye = new(-10f, 5f, 0f);

    private static readonly Vector3 At = new(0f, 5f, 0f);

    private static readonly ParticleControlPoint Point = new(new Vector3(1f, 2f, 3f), Vector3.UnitZ, Vector3.UnitX, Vector3.UnitY);

    /// <summary>The card's right and up for each type, with and without a quarter turn of yaw.</summary>
    /// <param name="type">`orientation_type`.</param>
    /// <param name="card">Whether the material is a sprite card.</param>
    /// <param name="yaw">The particle's yaw.</param>
    /// <param name="across">The card's right.</param>
    /// <param name="above">Its up.</param>
    [TestCase(0, true, 0f, "0 -1 0", "0 0 1", TestName = "Axes_AFacingCard_IsTheViews")]
    [TestCase(0, true, Half, "1 0 0", "0 0 1", TestName = "Axes_AFacingCardYawed_TurnsIntoTheView")]
    [TestCase(0, true, MathF.PI, "0 1 0", "0 0 1", TestName = "Axes_AFacingCardYawedHalfATurn_IsMirrored")]
    [TestCase(0, false, Half, "0 -1 0", "0 0 1", TestName = "Axes_AFacingSpriteYawed_IsTheViews")]
    [TestCase(1, true, 0f, "0 -1 0", "0 0 1", TestName = "Axes_AnUprightCard_IsSquareToTheEye")]
    [TestCase(1, true, Half, "-1 0 0", "0 0 1", TestName = "Axes_AnUprightCardYawed_TurnsAboutZ")]
    [TestCase(1, false, 0f, "-0.4472136 -0.8944272 0", "0 0 1", TestName = "Axes_AnUprightSprite_IsSquareToTheEyesOwnCoordinates")]
    [TestCase(2, true, Half, "0 -1 0", "1 0 0", TestName = "Axes_AFlatCard_IsInTheWorldsPlane")]
    [TestCase(3, true, Half, "0 -1 0", "1 0 0", TestName = "Axes_ATypeThreeCard_IsAFlatOne")]
    [TestCase(2, false, Half, "0 0 1", "1 0 0", TestName = "Axes_AFlatSprite_IsInThePointsForwardAndRight")]
    [TestCase(3, false, Half, "0 -1 0", "1 0 0", TestName = "Axes_ATypeThreeSpriteYawed_TurnsAboutThePointsRight")]
    public void Axes_OfAType_AreTheEngines(int type, bool card, float yaw, string across, string above)
    {
        ArgumentNullException.ThrowIfNull(across);
        ArgumentNullException.ThrowIfNull(above);

        (Vector3 Across, Vector3 Above, float Fade) axes = Facing(type, card, point: 1).Axes(At, yaw, 1f, -Vector3.UnitY, Vector3.UnitZ, Eye).ShouldNotBeNull();

        Near(axes.Across, across);
        Near(axes.Above, above);
        axes.Fade.ShouldBe(1f);
    }

    /// <summary>With no control point a flat sprite lies in the world's x and −y; a type past the last draws nothing.</summary>
    [Test]
    public void Axes_ASpriteWithNoControlPointOrNoType_IsTheWorldsOrNothing()
    {
        Vector3 across = Facing(2, card: false, point: -1).Axes(At, 0f, 1f, -Vector3.UnitY, Vector3.UnitZ, Eye).ShouldNotBeNull().Across;

        across.ShouldBe(Vector3.UnitX);
        Facing(-1, card: false, point: -1).Axes(At, 0f, 1f, -Vector3.UnitY, Vector3.UnitZ, Eye).ShouldBeNull();
        Facing(-1, card: true, point: -1).Type.ShouldBe(0, "a sprite card's is clamped to 0..2");
    }

    /// <summary>
    /// An upright card fades out within its diameter, `smoothstep( rad / 2, rad, l )`, and is gone within half its radius, where a flat one
    /// of any other material is gone too. The eye is 10 away.
    /// </summary>
    /// <param name="card">Whether the material is a sprite card.</param>
    /// <param name="radius">The card's radius.</param>
    /// <param name="fade">Its fade, or null for none drawn.</param>
    [TestCase(true, 4f, 1f)]
    [TestCase(true, 8f, 1f)]
    [TestCase(true, 12.5f, 0.648f)]
    [TestCase(true, 21f, null)]
    [TestCase(false, 12.5f, 1f)]
    [TestCase(false, 21f, null)]
    public void Axes_AnUprightCardNearTheEye_FadesOut(bool card, float radius, float? fade)
    {
        float? drawn = Facing(1, card, point: -1).Axes(At, 0f, radius, -Vector3.UnitY, Vector3.UnitZ, Eye)?.Fade;

        if (fade is { } stated)
        {
            drawn.ShouldNotBeNull().ShouldBe(stated, 1e-4f);
        }
        else
        {
            drawn.ShouldBeNull();
        }
    }

    /// <summary>A flat card has no such test in the shader and is drawn round the eye; a flat sprite of another material has it (`comiss`, +0x29a).</summary>
    [Test]
    public void Axes_AFlatCardAroundTheEye_IsStillDrawn()
    {
        Facing(2, card: true, point: -1).Axes(At, 0f, 21f, -Vector3.UnitY, Vector3.UnitZ, Eye).ShouldNotBeNull();
        Facing(2, card: false, point: -1).Axes(At, 0f, 21f, -Vector3.UnitY, Vector3.UnitZ, Eye).ShouldBeNull();
    }

    /// <summary>The corners themselves: a flat card of radius 2 spans the world's plane at its own height, whatever the view.</summary>
    [Test]
    public void Build_AFlatCard_LiesOnTheGround()
    {
        ParticleStore particles = new();
        particles.Add(new Vector3(10f, 20f, 30f), 1f);
        particles.Resize(0, 2f);
        List<DetailSpriteVertex> corners = [];

        ParticleSprites.Build(
            particles, -Vector3.UnitY, Vector3.UnitZ, corners, [], 0f, asFramesPerSecond: false, fitLifetime: false, Eye,
            facing: Facing(2, card: true, point: -1));

        corners.Select(static one => (one.X, one.Y, one.Z)).Distinct().Order()
            .ShouldBe([(8f, 18f, 30f), (8f, 22f, 30f), (12f, 18f, 30f), (12f, 22f, 30f)]);

        // Its top edge, v 0, is toward +x.
        corners.Where(static one => one.V < 0.5f).ShouldAllBe(static one => one.X > 11f);
    }

    /// <summary>A card in the view's plane has its middle's depth at every corner (`ORIENTATION == 0`, `spritecard_vsxx.fxc:231-244`, B1346), and no other has.</summary>
    [TestCase(0, true, 0f, true)]
    [TestCase(0, false, Half, true)]
    [TestCase(0, true, Half, false)]
    [TestCase(1, true, 0f, false)]
    [TestCase(2, true, 0f, false)]
    public void Build_ACard_HasItsMiddleOnlyInTheViewsPlane(int type, bool card, float yaw, bool flat)
    {
        ParticleStore particles = new();
        particles.Add(new Vector3(10f, 20f, 30f), 1f);
        particles.Resize(0, 2f);
        particles.Yaw[0] = yaw;
        List<DetailSpriteVertex> corners = [];

        ParticleSprites.Build(
            particles, -Vector3.UnitY, Vector3.UnitZ, corners, [], 0f, asFramesPerSecond: false, fitLifetime: false, Eye,
            facing: Facing(type, card, point: -1));

        corners.Count.ShouldBe(ParticleSprites.CornersPerParticle);
        corners.ShouldAllBe(one => one.Middle == (flat ? new Vector3(10f, 20f, 30f) : Vector3.Zero));
    }

    private static SpriteFacing Facing(int type, bool card, int point) => SpriteFacing.Of(
        new ParticleFunction("render_animated_sprites", "render", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["orientation_type"] = new DmxValue(DmxAttributeType.Whole, type),
            ["orientation control point"] = new DmxValue(DmxAttributeType.Whole, point),
        }),
        card,
        static number => number == 1 ? Point : ParticleControlPoint.Unset);

    private static void Near(Vector3 value, string expected)
    {
        ArgumentNullException.ThrowIfNull(expected);

        float[] parts = [.. expected.Split(' ').Select(static one => float.Parse(one, System.Globalization.CultureInfo.InvariantCulture))];

        Vector3.Distance(value, new Vector3(parts[0], parts[1], parts[2])).ShouldBeLessThan(1e-4f, $"{value} against {expected}");
    }
}
