using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// That a model loaded the way the viewer loads one knows whether it is two-pass.
/// </summary>
/// <remarks>
/// **The component tests cannot catch what this catches**, which is the same argument
/// <see cref="ModelBoundsWiringTests"/> makes for the render bounds.
/// `StudioHeaderFlagsConformanceTests` reads the flag out of a real `.mdl` and passes whether or not
/// the loader ever calls it; `TwoPassConformanceTests` decides from a boolean and passes whether or
/// not that boolean ever came from a file. Between them is the loader, and a loader that dropped the
/// flag would be silent: every model would draw in one pass, which is the right answer for 99.4% of
/// them.
///
/// **That number is why the control matters more than the subject here.** Measured over TF2's own
/// archives by `StudioModelFlagCensus`: **88 of 14,109 shipped models carry
/// `STUDIOHDR_FLAGS_TRANSLUCENT_TWOPASS`, 0.62%.** So a test that only checked a two-pass model
/// would be checking the rare case, and an implementation that returned `false` for everything would
/// be right about the other 14,021.
///
/// **Sniper and Scout are the pair, and they are as alike as two subjects get**: both TF2 player
/// models, same directory, same compiler, same era. `models/player/sniper.mdl` declares
/// `$mostlyopaque` and `models/player/scout.mdl` does not — a difference in the file rather than in
/// how the test treats them.
/// </remarks>
public sealed class TwoPassWiringTests
{
    private const string Sniper = "models/player/sniper.mdl";
    private const string Scout = "models/player/scout.mdl";

    /// <summary>That the loader carries the header's flag onto the model it builds.</summary>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void Geometry_TheSniperAsTheViewerLoadsIt_KnowsItIsTwoPass()
    {
        MapAssets assets = MapCache.Load(entityModels: [Sniper, Scout]);

        PropModels.ModelFrames sniper =
            assets.Geometry(Sniper).ShouldNotBeNull("the sniper should have loaded");

        PropModels.ModelFrames scout =
            assets.Geometry(Scout).ShouldNotBeNull("the scout should have loaded");

        sniper.TwoPass.ShouldBeTrue(
            "models/player/sniper.mdl declares $mostlyopaque — see StudioModelFlagCensus");

        // **The control, and the one that would catch the likelier mistake.** `TwoPass` defaults to
        // false, so a loader that never set it would pass the assertion above only by accident and
        // this one always. A loader that set it unconditionally fails here.
        scout.TwoPass.ShouldBeFalse("models/player/scout.mdl declares no such flag");
    }

    /// <summary>The device draws a two-pass model in halves, and one merged onto another whole in each pass it is in (B1206).</summary>
    [Test]
    public void Classify_ATwoPassModelMergedOntoAnother_IsInBothPassesAndNotInHalves() => Device3DOccluderTests.WithDevice(static device =>
    {
        // Half cloaked, so translucent whatever it is made of.
        ModelInstance own = new("models/kart.mdl", [], null, null, TwoPass: true, Cloak: new CloakBind(0f, 0.5f));

        device.Classify(own).ShouldBe((true, true, true));
        device.Classify(own with { Follows = true }).ShouldBe((true, true, false));
    });

    /// <summary>One that fades follows nobody and is still whole, in the translucent pass alone: `bTwoPass` asks for alpha 255 (`clientleafsystem.cpp:1696-1714`).</summary>
    [Test]
    public void Classify_ATwoPassModelThatFades_IsWholeInTheTranslucentPassAlone() => Device3DOccluderTests.WithDevice(static device =>
        device.Classify(new("models/kart.mdl", [], null, null, TwoPass: true, Alpha: 254)).ShouldBe((false, true, false)));

    /// <summary>
    /// A model attached to an item is in the item's passes, whatever its own is made of: `DrawEconEntityAttachedModels` runs inside the item's draw
    /// (`econ_entity.cpp:103-147`).
    /// </summary>
    [Test]
    public void Classify_AModelAttachedToAnItem_IsInTheItemsPasses() => Device3DOccluderTests.WithDevice(static device =>
    {
        const string Glass = "models/glass.mdl", Wood = "models/wood.mdl";
        MapTexture solid = ModulateToneMapConformanceTests.Grey(120);
        MapAssets assets = MapAssets.ForMaterials([solid, solid with { IsTranslucent = true }], ["VertexLitGeneric", "VertexLitGeneric"]);
        device.UploadWorld(new MapWorld(SceneDepthInAlphaConformanceTests.Wall(100f), [new WorldBatch(0, 0, 6)], [], []), assets);
        device.UploadWorldTextures(assets);

        EntityModelSet models = new();
        models.Add(
            [new(1, Glass, SceneModelKind.Studio, default), new(2, Wood, SceneModelKind.Studio, default)],
            static path => Triangle(path == Glass ? 1 : 0));
        device.UploadModels(models);

        ModelInstance lamp = new(Glass, [], null, null), hat = new(Wood, [], null, null);

        device.Classify(lamp).ShouldBe((false, true, false), "the control: glass by itself");
        device.Classify(hat).ShouldBe((true, false, false), "the control: wood by itself");
        device.Classify(lamp with { DrawnInside = new(Wood, null) }).ShouldBe((true, false, false));
        device.Classify(hat with { DrawnInside = new(Glass, null) }).ShouldBe((false, true, false));
        device.Classify(hat with { DrawnInside = new(Glass, null), TwoPass = true }).ShouldBe((true, true, true));
    });

    private static PropModels.ModelFrames Triangle(int material) =>
        new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, material), new(0f, 1f, 0f, 1f, 0f, material), new(0f, 0f, 1f, 0f, 1f, material) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true]);
}
