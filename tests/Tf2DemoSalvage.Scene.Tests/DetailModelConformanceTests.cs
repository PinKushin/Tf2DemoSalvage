using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The detail props a map scatters that are MODELS rather than sprites (B363).
/// </summary>
/// <remarks>
/// **Predicted from the engine, not from the code under test.** A `DETAIL_PROP_TYPE_MODEL` is an
/// ordinary studio model that reaches the render list through
/// `CClientLeafSystem::CollateRenderablesInLeaf` (`clientleafsystem.cpp:1718`) rather than through
/// the sprite path — `CDetailModel::DrawSprite` has no case for the type at all and would
/// `Assert(0)` on one.
///
/// **`cp_granary` places 324 of them** (`models/props_foliage/grass_02_detailmodel.mdl`), all at
/// orientation 0, against 19,189 sprites; `koth_harvest_final`, `cp_process_f12` and both badlands
/// place none. So the map that stresses this is not the map that stresses the sprites, which is why
/// the fixtures here use granary's shape.
/// </remarks>
public sealed class DetailModelConformanceTests
{
    /// <remarks>
    /// **A sprite's `m_DetailModel` indexes the SPRITE dictionary and a model's indexes the MODEL
    /// dictionary**, so the type is the only thing that separates the two populations. Reading them
    /// together would place a model at every sprite's index — 19,189 of them on granary, where the
    /// map has 324.
    /// </remarks>
    [Test]
    public void Build_WithSpritesAndModelsTogether_PlacesOnlyTheModels()
    {
        List<DetailModelInstance> placed = [];

        DetailModels.Frame frame = DetailModels.Build(
            [
                Prop(DetailPropType.Model, model: 0),
                Prop(DetailPropType.Sprite, model: 7),
                Prop(DetailPropType.Model, model: 1),
            ],
            Eye,
            DetailFade.For(1200f, 400f),
            placed);

        frame.Built.ShouldBe(2);
        placed.Count.ShouldBe(2);
        placed[0].Model.ShouldBe(0);
        placed[1].Model.ShouldBe(1, "the sprite between them must not shift the indices");
    }

    /// <remarks>
    /// **A detail model is collated in its lump leaf** (B711): `CollateRenderablesInLeaf` adds the leaf's own detail props,
    /// `m_Leaf[leaf].m_FirstDetailProp` for `m_DetailPropCount` (`clientleafsystem.cpp:1718-1751`), and the lump assigns each
    /// prop its leaf. So every view places it by that leaf, and the build carries it.
    /// </remarks>
    [Test]
    public void Build_AModel_CarriesItsLumpLeaf()
    {
        List<DetailModelInstance> placed = [];

        DetailModels.Build(
            [Prop(DetailPropType.Sprite), Prop(DetailPropType.Model, leaf: 42)], Eye, DetailFade.For(1200f, 400f), placed);

        placed.ShouldHaveSingleItem().Leaf.ShouldBe(42);
        placed[0].Prop.ShouldBe(1, "its index among the props, sprites counted, so another view can turn it");
    }

    /// <remarks>
    /// **Each view's build turns a screen-aligned model to its own eye** (B711): `EnumerateLeaf` calls `ComputeAngles()` in
    /// `BuildDetailObjectRenderLists( origin )` (`detailobjectsystem.cpp:2742-2775`), which every view runs from its own
    /// origin. Orientation 1 faces the eye fully; the control, orientation 0, keeps the lump's angles from any eye.
    /// </remarks>
    [TestCase(1, 180f)]
    [TestCase(0, 30f)]
    public void ForView_AModelSeenFromAnotherEye_FadesAndTurnsFromThatEye(int orientation, float yaw)
    {
        BspDetailProp prop = Prop(DetailPropType.Model, x: 100f, orientation: orientation, angles: (0f, 30f, 0f));
        DetailFade fade = DetailFade.For(1200f, 400f);

        (byte alpha, (float Pitch, float Yaw, float Roll) angles) = DetailModels.ForView(prop, (0f, 0f, 0f), fade);

        alpha.ShouldBe(fade.Alpha(100f * 100f));
        angles.Yaw.ShouldBe(yaw, 0.001f);
    }

    /// <remarks>
    /// **`EnumerateLeaf` sets the alpha for every `CDetailModel` in the leaf without asking its
    /// type** (`detailobjectsystem.cpp:2765`), so a model fades on exactly the same curve as a
    /// sprite. Sampled between the knots rather than at them.
    /// </remarks>
    [Test]
    public void Build_ForAModelMidFade_CarriesTheSameAlphaASpriteWould()
    {
        List<DetailModelInstance> placed = [];
        DetailFade fade = DetailFade.For(1200f, 400f);

        DetailModels.Build([Prop(DetailPropType.Model, x: 1000f)], Eye, fade, placed);

        placed[0].Alpha.ShouldBe(fade.Alpha(1000f * 1000f));
        placed[0].Alpha.ShouldBeGreaterThan((byte)0);
        placed[0].Alpha.ShouldBeLessThan((byte)255);
    }

    /// <remarks>
    /// **Zero alpha is not drawn, and the engine enforces it twice**: `DrawModel` returns 0 for it
    /// (`detailobjectsystem.cpp:696`) and `CollateRenderablesInLeaf` only adds a transparent
    /// renderable `if( pRenderable->GetFxBlend() > 0 )` (`clientleafsystem.cpp:1734`). So a
    /// faded-out model must not reach the list at all — emitting it at alpha 0 would be a draw call
    /// the engine never issues.
    /// </remarks>
    [Test]
    public void Build_ForAModelBeyondTheFadeDistance_PlacesNothing()
    {
        List<DetailModelInstance> placed = [];

        DetailModels.Frame frame = DetailModels.Build(
            [Prop(DetailPropType.Model, x: 5000f)], Eye, DetailFade.For(1200f, 400f), placed);

        placed.ShouldBeEmpty();
        frame.Built.ShouldBe(0);
        frame.Faded.ShouldBe(1, "it was dropped by the fade rather than by the type filter");
    }

    /// <remarks>
    /// **The control for the test above.** The same model inside the fade start is placed at full
    /// alpha — otherwise "drops the far one" and "drops everything" read the same.
    /// </remarks>
    [Test]
    public void Build_ForAModelInsideTheFadeStart_PlacesItFullyOpaque()
    {
        List<DetailModelInstance> placed = [];

        DetailModels.Frame frame = DetailModels.Build(
            [Prop(DetailPropType.Model, x: 100f)], Eye, DetailFade.For(1200f, 400f), placed);

        placed.Count.ShouldBe(1);
        placed[0].Alpha.ShouldBe((byte)255);
        frame.Translucent.ShouldBe(0, "at 255 it is an opaque renderable, not a translucent one");
    }

    /// <remarks>
    /// **`ComputeAngles` is called for MODELS too.** `EnumerateLeaf` invokes it inside the same
    /// in-range branch that sets the alpha, with no type test (`detailobjectsystem.cpp:2775`), so a
    /// screen-aligned detail model turns to face the eye exactly as a sprite does. The fixture puts
    /// the eye off to one side so a yaw that ignored it would be visibly wrong.
    /// </remarks>
    [Test]
    public void Build_ForAScreenAlignedModel_TurnsItTowardTheEye()
    {
        List<DetailModelInstance> placed = [];

        DetailModels.Frame frame = DetailModels.Build(
            [Prop(DetailPropType.Model, x: 100f, orientation: 2, angles: (0f, 123f, 0f))],
            Eye,
            DetailFade.For(1200f, 400f),
            placed);

        // The eye is at the origin and the model at +100 X, so the direction to the eye is −X:
        // yaw 180, and the model's own 123 is discarded.
        placed[0].Angles.Yaw.ShouldBe(180f, 0.01);
        placed[0].Angles.Pitch.ShouldBe(0f, 0.01);
        frame.Aligned.ShouldBe(1);
    }

    /// <remarks>
    /// **Orientation 0 keeps the map's own angles**, which is what every one of granary's 324 uses.
    /// Without this the screen-aligned case above would pass against code that turned everything.
    /// </remarks>
    [Test]
    public void Build_ForAFixedOrientationModel_KeepsTheMapsAngles()
    {
        List<DetailModelInstance> placed = [];

        DetailModels.Frame frame = DetailModels.Build(
            [Prop(DetailPropType.Model, x: 100f, orientation: 0, angles: (10f, 123f, 4f))],
            Eye,
            DetailFade.For(1200f, 400f),
            placed);

        placed[0].Angles.ShouldBe((10f, 123f, 4f));
        frame.Aligned.ShouldBe(0);
    }

    /// <remarks>
    /// **`cl_detail_multiplier` multiplies SPRITES and not models.** The sprite branches of
    /// `UnserializeModels` loop `SPRITE_MULTIPLIER` times and jitter each copy by
    /// `RandomVector( -50, 50 )`; the `DETAIL_PROP_TYPE_MODEL` branch
    /// (`detailobjectsystem.cpp:1829`) adds exactly one object and never reads the macro. One lump
    /// entry is therefore one model, always — asserted here because the setting is `FCVAR_CHEAT`
    /// and defaults to 1, so a viewer that multiplied both would look correct until somebody
    /// changed it.
    /// </remarks>
    [Test]
    public void Build_ForOneModelLump_PlacesExactlyOne()
    {
        List<DetailModelInstance> placed = [];

        DetailModels.Build([Prop(DetailPropType.Model)], Eye, DetailFade.For(1200f, 400f), placed);

        placed.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **Every other fixture here puts the eye at the origin, and that made the Z term untestable.**
    /// Found by sabotage: changing `prop.Origin.Z - eye.Z` to `+ eye.Z` reddened NOTHING, because
    /// `eye.Z` was always zero and the two expressions are then identical. That is the "wrong
    /// condition" case — an input for which correct and broken predict the same observation — so the
    /// fix is the input rather than a stronger assertion
    /// (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md`).
    ///
    /// **A model directly below an eye 1,000 units up is 1,000 away, not 2,000.** Under the sign
    /// error it would be 2,000 — past the 1,200 maximum — and drawn as nothing at all, which is what
    /// this measures: the same prop, placed from a raised eye, must still be visible.
    /// </remarks>
    [Test]
    public void Build_WithTheEyeAboveTheModel_MeasuresTheDifferenceRatherThanTheSum()
    {
        List<DetailModelInstance> placed = [];
        DetailFade fade = DetailFade.For(1200f, 400f);

        DetailModels.Frame frame = DetailModels.Build(
            [Prop(DetailPropType.Model, x: 0f)], (0f, 0f, 1000f), fade, placed);

        frame.Built.ShouldBe(1, "a thousand units below the eye is inside a maximum of 1,200");
        placed[0].Alpha.ShouldBe(fade.Alpha(1000f * 1000f));

        // The control that gives the assertion its teeth: summing instead would be 2,000, which the
        // fade drops entirely.
        fade.Alpha(2000f * 2000f).ShouldBe((byte)0);
    }

    /// <summary>`LinearToGamma` of the lump's light (`detailobjectsystem.cpp:928`): a tenth of a whole one is 0.351 in gamma; past a whole one it is white.</summary>
    [TestCase(25.5f, 90)]
    [TestCase(255f, 255)]
    [TestCase(400f, 255)]
    [TestCase(0f, 0)]
    public void Modulation_TheLumpsLight_IsInGamma(float light, int modulation) =>
        DetailModels.Modulation((light, light, light)).ShouldBe(((byte)modulation, (byte)modulation, (byte)modulation));

    /// <summary>The eye, at the world origin, so a distance is the model's own X.</summary>
    private static readonly (float X, float Y, float Z) Eye = (0f, 0f, 0f);

    private static BspDetailProp Prop(
        DetailPropType type,
        int model = 0,
        float x = 100f,
        int orientation = 0,
        (float Pitch, float Yaw, float Roll) angles = default,
        int leaf = 0) =>
        new(
            (x, 0f, 0f),
            angles,
            model,
            Leaf: leaf,
            type,
            orientation,
            SwayAmount: 0,
            ShapeAngle: 0,
            ShapeSize: 0,
            Scale: 1f);
}
