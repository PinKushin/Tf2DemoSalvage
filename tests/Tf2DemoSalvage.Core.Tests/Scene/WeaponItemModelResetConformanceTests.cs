using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A TF weapon's client sets its ITEM's world model over the wire's, and `OnNewModel` runs for it then (B873 part 1).
/// </summary>
/// <remarks>
/// **The engine's path, read**: `C_BaseCombatWeapon::OnDataChanged` — for any weapon but the local player's own drawn in
/// first person — takes `CalcOverrideModelIndex()`, which is `GetWorldModelIndex()`, and calls `SetModelIndex` with it
/// when it is not -1 and differs (`c_basecombatweapon.cpp:157-164`, `:505-518`). `SetModelIndex` is `SetModelPointer`
/// (`c_baseentity.cpp:1775-1780`), which runs `OnNewModel` when the pointer differs (`:1782-1792`). For a TF weapon,
/// `GetWorldModelIndex` is the index of `GetWorldModel()`, cached once in `m_iCachedModelIndex`
/// (`tf_weaponbase.cpp:3597-3607`), and `GetWorldModel` is the valid item's `model_world`, else its `model_player` for the
/// owner's class (`:681-701`). `OnDataChanged` runs after `PostDataUpdate`, so after the parity block — which therefore
/// reads the model held from the update before, or the wire's if this update's `ValidateModelIndex` set one.
///
/// **What the build did instead**: it asked the facts only for the wire's `m_nModelIndex`, so a weapon whose wire names no
/// model — every `CWeaponMedigun` on `cp_fulgur` — never had a model set, and its pose history was never resized.
///
/// Synthetic, in `Core.Tests` (D38): one weapon entity, its item's facts handed to the build as the install hands them.
/// </remarks>
public sealed class WeaponItemModelResetConformanceTests
{
    private const int Medigun = 211;

    private const string WireModel = "models/weapons/c_models/c_medigun/c_medigun_viewmodel.mdl";

    private const string OtherWireModel = "models/weapons/c_models/c_medigun/c_medigun_other.mdl";

    private const string ItemModel = "models/weapons/c_models/c_medigun/c_medigun.mdl";

    /// <summary>
    /// **The item's model resizes the pose history**: with a one-parameter item model the second parameter is past the
    /// width and keeps the arrival's stated 0.8, where an unresized history blends it 0.4 toward 0.8 beside the first.
    /// </summary>
    [Test]
    public void At_AWeaponWhoseWireNamesNoModel_ResizesThePoseHistoryToItsItemsModel()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(Models, Medigun, (0, 0, [0.2f, 0.4f], null, null), (10, 0, [0.6f, 0.8f], null, null)),
            models: Facts(itemModelStatic: false, itemParameters: 1));

        IReadOnlyList<float> drawn = Track(timeline).At(13d)!.Value.PoseParameters;

        drawn[0].ShouldBeInRange(0.21f, 0.59f, "the first parameter is inside the width and blends");
        drawn[1].ShouldBe(0.8f, "past the item model's one parameter, the stated value stands");
    }

    /// <summary>
    /// **The control: the same weapon whose item the install cannot name sets no model**, so the history keeps the
    /// constructor's `MAXSTUDIOPOSEPARAM` width and the second parameter blends beside the first.
    /// </summary>
    [Test]
    public void At_AWeaponWhoseItemTheInstallCannotName_BlendsEveryParameter()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(Models, Medigun, (0, 0, [0.2f, 0.4f], null, null), (10, 0, [0.6f, 0.8f], null, null)),
            models: Facts(itemModelStatic: false, itemParameters: 1).Naming(null));

        IReadOnlyList<float> drawn = Track(timeline).At(13d)!.Value.PoseParameters;

        drawn[1].ShouldBe(drawn[0] + 0.2f, 1e-5f);
    }

    /// <summary>
    /// **The parity block reads the item's model**, set by the update before: a static-prop item model is exempt from the
    /// cycle reset (`c_baseanimating.cpp:4744-4748`), so a sequence restart at 20 keeps the history and the cycle blends
    /// 0.6 toward 0.9; a model that is no static prop resets it to the update's 0.9.
    /// </summary>
    /// <param name="itemModelStatic">Whether the item's model is a static prop.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void At_ARestartUnderAnItemModel_ReadsTheItemModelsStaticPropFlag(bool itemModelStatic)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(
                Models,
                Medigun,
                (0, 0, [0.5f, 0.5f], 0.2f, 0),
                (10, 0, [0.5f, 0.5f], 0.6f, 0),
                (20, 0, [0.5f, 0.5f], 0.9f, 1)),
            models: Facts(itemModelStatic, itemParameters: 2));

        float cycle = Track(timeline).At(25d)!.Value.Cycle;

        if (itemModelStatic)
        {
            cycle.ShouldBeInRange(0.61f, 0.89f, "the item's static-prop model keeps the cycle history");
        }
        else
        {
            cycle.ShouldBe(0.9f, "the control: an item model that is no static prop resets the cycle");
        }
    }

    /// <summary>
    /// **The item's model is set AFTER the parity block**: a wire model set at 20 is what that update's parity block reads
    /// (`PostDataUpdate`, `c_baseentity.cpp:2609`, then `c_baseanimating.cpp:4738-4748`), and only `OnDataChanged` puts the
    /// item's back. So a restart at 20 under a newly sent non-static wire model resets the cycle (0.9) though the item's
    /// model is a static prop; the control, the same restart with the wire unchanged, reads the held item model and blends.
    /// </summary>
    /// <param name="wireModelAt20">The wire's model index at 20: 1 as before, or 2, a new one.</param>
    [TestCase(1)]
    [TestCase(2)]
    public void At_ARestartWithANewWireModel_ReadsTheWireModelBeforeTheItemReturns(int wireModelAt20)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(
                Models,
                Medigun,
                (0, 1, [0.5f, 0.5f], 0.2f, 0),
                (10, 1, [0.5f, 0.5f], 0.6f, 0),
                (20, wireModelAt20, [0.5f, 0.5f], 0.9f, 1)),
            models: Facts(itemModelStatic: true, itemParameters: 2));

        float cycle = Track(timeline).At(25d)!.Value.Cycle;

        if (wireModelAt20 == 2)
        {
            cycle.ShouldBe(0.9f, "the parity block read the new wire model, which is no static prop");
        }
        else
        {
            cycle.ShouldBeInRange(0.61f, 0.89f, "the control: the held item model is a static prop");
        }
    }

    /// <summary>
    /// **Asked once per entity, with its item and class**: `m_iCachedModelIndex` is computed on the first call and kept
    /// (`tf_weaponbase.cpp:3597-3601`). No owner here, so the class is null — the engine's class 0.
    /// </summary>
    [Test]
    public void Build_AWeaponOverThreeUpdates_AsksItsWorldModelOnceWithItsItemAndClass()
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 2);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(
                Models, Medigun, (0, 0, [0.5f, 0.5f], null, null), (10, 0, [0.5f, 0.5f], null, null), (20, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.Asked.ShouldBe([(Medigun, "CWeaponMedigun", (int?)null)]);
    }

    /// <summary>
    /// **The owner's class is the one asked**: `GetWorldModel` passes `ToTFPlayer( GetOwner() )`'s class to
    /// `GetPlayerDisplayModel` (`tf_weaponbase.cpp:689-698`) — 5, the medic, here.
    /// </summary>
    [Test]
    public void Build_AWeaponOwnedByAMedic_AsksItsWorldModelForTheMedic()
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 2);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.OwnedWeaponDemo(
                Models, Medigun, ownerClass: 5, (0, 0, [0.5f, 0.5f], null, null), (10, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.Asked.ShouldBe([(Medigun, "CWeaponMedigun", (int?)5)]);
    }

    /// <summary>
    /// **A prop that is no weapon is never asked**: the override is `C_BaseCombatWeapon`'s alone.
    /// </summary>
    [Test]
    public void Build_APropThatIsNoWeapon_NeverAsksAWeaponWorldModel()
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 2);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Demo(Models, (0, 1, [0.5f, 0.5f], null, null), (10, 1, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.Asked.ShouldBeEmpty();
    }

    /// <summary>The model precache table: none, the wire's model, another wire model.</summary>
    private static readonly string[] Models = [string.Empty, WireModel, OtherWireModel];

    private static ScenePropTrack Track(DemoTimeline timeline) =>
        timeline.Props.Single(track => track.EntityIndex == SyntheticAnimatingProp.EntityIndex);

    /// <summary>Two-parameter wire models, neither a static prop, and the item's model as asked.</summary>
    private static Recording Facts(bool itemModelStatic, int itemParameters) => new(
        ItemModel,
        new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
        {
            [WireModel] = new([false, false], StaticProp: false, SequenceLoops: null),
            [OtherWireModel] = new([false, false], StaticProp: false, SequenceLoops: null),
            [ItemModel] = new([.. Enumerable.Repeat(false, itemParameters)], itemModelStatic, SequenceLoops: null),
        });

    /// <summary>Fixed facts that name one item model for every weapon, and record what they were asked.</summary>
    private sealed class Recording(string? itemModel, IReadOnlyDictionary<string, ModelFacts> facts) : IModelFacts
    {
        public List<(int? Item, string? WeaponClass, int? PlayerClass)> Asked { get; } = [];

        /// <summary>The same facts, naming another item model.</summary>
        public Recording Naming(string? other) => new(other, facts);

        public ModelFacts? FactsOf(string modelPath) => facts.GetValueOrDefault(modelPath);

        public string? WeaponWorldModel(int? item, string? weaponClass, int? playerClass)
        {
            Asked.Add((item, weaponClass, playerClass));
            return itemModel;
        }
    }
}
