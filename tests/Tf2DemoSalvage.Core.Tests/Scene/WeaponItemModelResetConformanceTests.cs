using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

using Recording = Tf2DemoSalvage.Core.Tests.Scene.RecordingWeaponFacts;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A TF weapon's client sets its own model — the world model, or in first person the viewmodel — BEFORE anything else
/// its update does, and `OnNewModel` runs for it then (B873).
/// </summary>
/// <remarks>
/// **The engine's path, read**: `CTFWeaponBase::PostDataUpdate` calls `UpdateModelIndex()` and only then
/// `BaseClass::PostDataUpdate` (`tf_weaponbase.cpp:3455-3460`). `UpdateModelIndex` takes `m_iViewModelIndex` when
/// `!pOwner->ShouldDrawThisPlayer()`, else `GetWorldModelIndex()` with `SetSequence( 0 )`, and `SetModelIndex`es it when
/// `m_nModelIndex` differs (`:3462-3484`); `SetModelIndex` writes `m_nModelIndex` and `SetModelPointer` runs `OnNewModel`
/// on a different pointer (`c_baseentity.cpp:1775-1792`). So `ValidateModelIndex` → `SetModelByIndex( m_nModelIndex )`
/// (`:2530`) sets the same model again, and the latch, the created block and the parity block all read it: the wire's
/// model never becomes the pointer. `GetWorldModelIndex` caches `modelinfo->GetModelIndex( GetWorldModel() )` in
/// `m_iCachedModelIndex` the first time it runs (`:3597-3601`) — the creating update — and `GetWorldModel` is the valid
/// item's `model_world`, else its `model_player` for the owner's class (`:681-701`); a name the client cannot index is -1,
/// no model. The Caber replaces all of it with two hard-coded models by `m_iDetonated` (`tf_weapon_bottle.cpp:322-339`).
///
/// Synthetic, in `Core.Tests` (D38): one weapon entity, its item's facts handed to the build as the install hands them.
///
/// **A TF weapon is client-side animated** (`basecombatweapon_shared.cpp:99-100`, B873 review 16, Sonnet): it sends
/// `m_bClientSideAnimation` 1 and neither a cycle nor an animation time, and the client latches its animation every
/// frame. **These tests read the HISTORIES** — where `m_iv_flCycle`'s and `m_iv_flPoseParameter`'s live generation starts,
/// and the pose width — as the parity block's `Reset()` and `OnNewModel`'s `SetMaxCount()` leave them: re-seeded at the
/// restart or model set (20), or kept from the creation (0).
/// </remarks>
public sealed class WeaponItemModelResetConformanceTests
{
    private const int Medigun = 211;

    private const string WireModel = "models/weapons/c_models/c_medigun/c_medigun_viewmodel.mdl";

    private const string OtherWireModel = "models/weapons/c_models/c_medigun/c_medigun_other.mdl";

    private const string ItemModel = "models/weapons/c_models/c_medigun/c_medigun.mdl";

    private const string CaberNormal = "models/workshop/weapons/c_models/c_caber/c_caber.mdl";

    private const string CaberBroken = "models/workshop/weapons/c_models/c_caber/c_caber_exploded.mdl";

    /// <summary>
    /// **The item's model resizes the pose history**: `OnNewModel`'s `SetMaxCount( hdr->GetNumPoseParameters() )`
    /// (`c_baseanimating.cpp:1124`) with a one-parameter item model, so the second parameter is past the width and draws
    /// the arrival's stated 0.8 uninterpolated.
    /// </summary>
    [Test]
    public void At_AWeaponWhoseWireNamesNoModel_ResizesThePoseHistoryToItsItemsModel()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(Models, Medigun, (0, 0, [0.2f, 0.4f], null, null), (10, 0, [0.6f, 0.8f], null, null)),
            models: Facts(itemModelStatic: false, itemParameters: 1));

        Track(timeline).PoseParameterWidth.ShouldBe(1, "the item model's one parameter");
        Track(timeline).At(13d)!.Value.PoseParameters[1].ShouldBe(0.8f, "past the item model's one parameter, the stated value stands");
    }

    /// <summary>
    /// **The control: the same weapon whose item the install cannot name sets no model**, so the history keeps the
    /// constructor's `MAXSTUDIOPOSEPARAM` width, 24 (`studio.h`).
    /// </summary>
    [Test]
    public void At_AWeaponWhoseItemTheInstallCannotName_KeepsTheFullPoseHistoryWidth()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(Models, Medigun, (0, 0, [0.2f, 0.4f], null, null), (10, 0, [0.6f, 0.8f], null, null)),
            models: Facts(itemModelStatic: false, itemParameters: 1).Naming(null));

        Track(timeline).PoseParameterWidth.ShouldBe(24);
    }

    /// <summary>
    /// **The parity block reads the item's model**: a static-prop item model is exempt from the cycle reset
    /// (`c_baseanimating.cpp:4744-4748`), so a sequence restart at 20 keeps the history running from the creation; a model
    /// that is no static prop resets it there.
    /// </summary>
    /// <param name="itemModelStatic">Whether the item's model is a static prop.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void At_ARestartUnderAnItemModel_ReadsTheItemModelsStaticPropFlag(bool itemModelStatic)
    {
        CycleAfterARestart(Facts(itemModelStatic, itemParameters: 2), Models, wireModelAt20: 0)
            .ShouldBe(itemModelStatic ? 0 : 20, itemModelStatic
                ? "the item's static-prop model keeps the cycle history from the creation"
                : "the control: an item model that is no static prop resets the cycle history at the restart");
    }

    /// <summary>
    /// **A new wire model is never read by the parity block** (B873 review 1, which inverts the test this replaces): the
    /// item's model was set before the latch and the wire's never becomes the pointer, so a restart at 20 under a newly
    /// sent non-static wire model still reads the held static-prop item model and keeps the creation's cycle, exactly as with the wire
    /// unchanged. The control — the same restart under an item model that is no static prop — resets.
    /// </summary>
    /// <param name="wireModelAt20">The wire's model index at 20: 1 as before, or 2, a new one.</param>
    [TestCase(1)]
    [TestCase(2)]
    public void At_ARestartWithANewWireModel_ReadsTheItemModelNotTheWire(int wireModelAt20)
    {
        CycleAfterARestart(Facts(itemModelStatic: true, itemParameters: 2), Models, wireModelAt20)
            .ShouldBe(0, "the held static-prop item model keeps the cycle history from the creation");

        CycleAfterARestart(Facts(itemModelStatic: false, itemParameters: 2), Models, wireModelAt20)
            .ShouldBe(20, "the control: a non-static item model resets it at the restart");
    }

    /// <summary>
    /// **An item naming "", or a model the precache cannot index, is no model** (`GetModelIndex` → -1, which
    /// `UpdateModelIndex` sets unguarded): `OnNewModel` with no header resizes nothing and the parity block's
    /// `if ( hdr &amp;&amp; … )` resets nothing, so a restart keeps the creation's cycle. The control is the same item model, precached.
    /// </summary>
    /// <param name="itemModel">The item's answer.</param>
    /// <param name="precached">Whether the demo's precache holds it.</param>
    /// <param name="resets">Whether the restart resets the cycle.</param>
    [TestCase("", true, false)]
    [TestCase(ItemModel, false, false)]
    [TestCase(ItemModel, true, true)]
    public void At_ARestartUnderAnUnindexableItemModel_ResetsNothing(string itemModel, bool precached, bool resets)
    {
        CycleAfterARestart(
                Facts(itemModelStatic: false, itemParameters: 2).Naming(itemModel),
                precached ? Models : [string.Empty, WireModel, OtherWireModel],
                wireModelAt20: 0)
            .ShouldBe(resets ? 20 : 0, resets
                ? "the control: an indexable non-static item model resets the cycle history at the restart"
                : "no model has no header, and nothing resets: the history runs from the creation");
    }

    /// <summary>
    /// **A creating update whose wire names a viewmodel other than the item's model never runs `OnNewModel` for the
    /// wire's**: only the item's model is ever set. The control is a plain prop, whose wire model is set.
    /// </summary>
    [Test]
    public void Build_ACreatingUpdateWithAWireViewmodel_SetsOnlyTheItemsModel()
    {
        Recording weapon = Facts(itemModelStatic: false, itemParameters: 1);
        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(Models, Medigun, (0, 1, [0.5f, 0.5f], null, null), (10, 1, [0.5f, 0.5f], null, null)),
            models: weapon);

        Recording prop = Facts(itemModelStatic: false, itemParameters: 1);
        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Demo(Models, (0, 1, [0.5f, 0.5f], null, null), (10, 1, [0.5f, 0.5f], null, null)),
            models: prop);

        weapon.FactsAsked.ShouldBe([ItemModel]);
        prop.FactsAsked.ShouldBe([WireModel], "the control: a prop's wire model is set");
    }

    /// <summary>
    /// **A wire model equal to the item's sets it once**: `UpdateModelIndex` finds `m_nModelIndex` already its own and
    /// `SetModelPointer` a pointer already held, so `OnNewModel` runs at creation and never again.
    /// </summary>
    [Test]
    public void Build_AWireModelEqualToTheItems_SetsItOnce()
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 1);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(
                Models, Medigun, (0, 3, [0.5f, 0.5f], null, null), (10, 3, [0.5f, 0.5f], null, null), (20, 1, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.FactsAsked.ShouldBe([ItemModel]);
    }

    /// <summary>
    /// **A TF weapon created stating neither model nor item is tracked from that creating update** — its client sets the
    /// weapon script's world model then (`tf_weaponbase.cpp:681-701`, `BaseClass::GetWorldModel`) — so it is asked with no
    /// item there, resized then, and listed among the props once its item arrives. The control is a plain prop with no
    /// model, which has nothing to track.
    /// </summary>
    [Test]
    public void Build_ATfWeaponCreatedWithNoModelAndNoItem_IsSetAtItsCreation()
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 1);

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec { Item = Medigun, ItemFromFrame = 1 },
                (0, 0, [0.2f, 0.4f], null, null),
                (10, 0, [0.6f, 0.8f], null, null)),
            models: facts);

        facts.Asked.ShouldBe([(null, "CWeaponMedigun", (int?)null)]);
        Track(timeline).At(13d)!.Value.PoseParameters[1].ShouldBe(0.8f, "resized at creation to the named model's one parameter");

        DemoTimeline control = DemoTimeline.Build(
            SyntheticAnimatingProp.Demo(Models, (0, 0, [0.2f, 0.4f], null, null), (10, 0, [0.6f, 0.8f], null, null)),
            models: Facts(itemModelStatic: false, itemParameters: 1));

        control.Props.ShouldNotContain(track => track.EntityIndex == SyntheticAnimatingProp.EntityIndex);
    }

    /// <summary>
    /// **Asked once per entity, at its creating update**: `m_iCachedModelIndex` is computed on the first call and kept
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
    /// **An item stated only after creation is not asked about**: the cache was computed at the creating update with no
    /// item — the script's model — and kept. The control states it from creation.
    /// </summary>
    /// <param name="itemFromFrame">The first frame stating the item.</param>
    [TestCase(0)]
    [TestCase(1)]
    public void Build_AnItemStatedLate_KeepsTheCreatingUpdatesAnswer(int itemFromFrame)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 2);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec { Item = Medigun, ItemFromFrame = itemFromFrame },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.Asked.ShouldBe([(itemFromFrame == 0 ? Medigun : null, "CWeaponMedigun", (int?)null)]);
    }

    /// <summary>
    /// **The owner's class is the one asked**: `GetWorldModel` passes `ToTFPlayer( GetOwner() )`'s class to
    /// `GetPlayerDisplayModel` (`tf_weaponbase.cpp:689-698`) — 5, the medic — read from `m_hOwner` with its serial, as the
    /// `EHANDLE` resolves. An owner named only after creation, or by a handle whose serial is stale, is class 0 then, and
    /// the cache keeps that answer.
    /// </summary>
    /// <param name="ownerFromFrame">The first frame whose `m_hOwner` names the owner.</param>
    /// <param name="handleSerial">The serial the handle carries; the owner's is 1.</param>
    /// <param name="expected">The class asked.</param>
    [TestCase(0, 1, 5)]
    [TestCase(1, 1, null)]
    [TestCase(0, 2, null)]
    public void Build_AWeaponsOwner_IsResolvedWithItsSerialAtCreation(int ownerFromFrame, int handleSerial, int? expected)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 2);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Medigun, OwnerClass = 5, OwnerFromFrame = ownerFromFrame, OwnerHandleSerial = handleSerial,
                },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.Asked.ShouldBe([(Medigun, "CWeaponMedigun", expected)]);
    }

    /// <summary>
    /// **The recorder's own weapon, seen in first person, takes its VIEWMODEL** (`tf_weaponbase.cpp:3468-3471`): the owner
    /// is the POV demo's local player in `OBS_MODE_NONE`, so `ShouldDrawThisPlayer()` is false (`c_baseplayer.cpp:1919-2011`)
    /// and `m_iViewModelIndex` — the two-parameter wire model here — is set, never the item's one-parameter model: the pose
    /// history is two wide. The control is the same weapon recorded from another slot, which takes the item's model, one
    /// wide.
    /// </summary>
    /// <param name="recordedByOwner">Whether the demo's local player owns the weapon.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void At_TheRecordersOwnWeapon_TakesItsViewmodel(bool recordedByOwner)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 1);

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Medigun,
                    OwnerClass = 5,
                    OwnerObserverMode = ObserverModes.None,

                    // The other slot is a player too: with no local player at all the engine's answer is 0 (review 3).
                    RecorderSlot = recordedByOwner ? SyntheticAnimatingProp.OwnerSlot - 1 : SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = _ => null,
                    ViewModelIndex = 1,
                },
                (0, 0, [0.2f, 0.4f], null, null),
                (10, 0, [0.6f, 0.8f], null, null)),
            models: facts);

        (facts.FactsAsked.Single(), Track(timeline).PoseParameterWidth)
            .ShouldBe(recordedByOwner ? (WireModel, 2) : (ItemModel, 1), "the viewmodel's two parameters, or the item model's one");
    }

    /// <summary>
    /// **A world-model weapon plays sequence 0** — `SetSequence( 0 )`, "our world models never animate"
    /// (`tf_weaponbase.cpp:3474-3477`) — whatever `m_nSequence` the wire sends; the recorder's own weapon in first person
    /// is not reset and keeps the wire's 5.
    /// </summary>
    /// <param name="recordedByOwner">Whether the demo's local player owns the weapon.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void At_AWorldModelWeapon_PlaysSequenceZero(bool recordedByOwner)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Medigun,
                    OwnerClass = 5,
                    RecorderSlot = recordedByOwner ? SyntheticAnimatingProp.OwnerSlot - 1 : 20,
                    ViewModelIndex = 1,
                    Sequence = 5,
                },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null)),
            models: Facts(itemModelStatic: false, itemParameters: 2));

        Track(timeline).At(13d)!.Value.Sequence.ShouldBe(recordedByOwner ? 5 : 0);
    }

    /// <summary>
    /// **A cold seek advances each earlier interval at the sequence the CLIENT held** (B876, the grid step; item 5(d)):
    /// `FrameAdvance` reads `GetSequence()` (`c_baseanimating.cpp:5492`), the client's `m_nSequence`, which a world-model
    /// weapon's `SetSequence( 0 )` holds at 0 (`tf_weaponbase.cpp:3474-3477`) whatever the wire sends. The wire says 5, 6
    /// from 150, 7 from 250, an update a tick to 300; the grid's frames near 96, 195 and 294, so the interval read on 6 is
    /// before the cold seek's last change. Held at 0 throughout, the whole clock is one sequence's and the seed stays 0; on
    /// the wire's numbers the interval on 6 moved into the seed at 6's rate. The control: the recorder's own weapon in first
    /// person keeps the wire's numbers, so that interval does move.
    /// </summary>
    /// <param name="recordedByOwner">Whether the demo's local player owns the weapon.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void At_AWorldModelWeaponAfterWireSequenceChanges_AdvancesOnTheClientsSequence(bool recordedByOwner)
    {
        Recording facts = new(
            ItemModel,
            new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
            {
                [WireModel] = new([false, false], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (sequence, _) => sequence + 1f },
                [ItemModel] = new([false, false], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (sequence, _) => sequence + 1f },
            });
        int[] ticks = [.. Enumerable.Range(0, 301)];

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Medigun,
                    OwnerClass = 5,
                    OwnerObserverMode = ObserverModes.None,
                    RecorderSlot = recordedByOwner ? SyntheticAnimatingProp.OwnerSlot - 1 : SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = _ => null,
                    ViewModelIndex = 1,
                    SequenceFrames = [.. ticks.Select(tick => (int?)(tick switch { >= 250 => 7, >= 150 => 6, _ => 5 }))],
                },
                [.. ticks.Select(tick => (tick, 0, new[] { 0.5f, 0.5f }, (float?)null, (int?)null))]),
            models: facts);

        ScenePose pose = Track(timeline).At(280d)!.Value;

        pose.Sequence.ShouldBe(recordedByOwner ? 7 : 0, "the instrument: the sequence the client holds");
        pose.PlayedSeconds.ShouldNotBeNull("the instrument: the client's clock runs");

        if (recordedByOwner)
        {
            pose.Cycle.ShouldBeGreaterThan(0f, "the control: the interval on 6 moved into the seed");
        }
        else
        {
            pose.Cycle.ShouldBe(0f);
        }
    }

    /// <summary>
    /// **The Caber's two hard-coded models, by `m_iDetonated`, uncached** (`tf_weapon_bottle.cpp:97-98`, `:322-339`): the
    /// intact model at creation, the exploded one the update it detonates, and the item schema never asked.
    /// </summary>
    [Test]
    public void Build_TheCaber_SetsItsHardCodedModelsByDetonation()
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 2);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                [.. Models, CaberNormal, CaberBroken],
                new TfWeaponSpec { ClassName = SyntheticAnimatingProp.StickBombClass, Item = 307, DetonatedFromFrame = 1 },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null),
                (20, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.Asked.ShouldBeEmpty();
        facts.FactsAsked.ShouldBe([CaberNormal, CaberBroken]);
    }

    /// <summary>
    /// **A prop that is no weapon is never asked**: the override is `CTFWeaponBase`'s alone.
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

    /// <summary>
    /// **A weapon whose owner the recorder watches `OBS_MODE_IN_EYE` takes its viewmodel and then its world model, every
    /// update** (review 2, item 1): `UpdateModelIndex` sets `m_iViewModelIndex` before the latch (`tf_weaponbase.cpp:3466-3471`),
    /// then `C_BaseCombatWeapon::OnDataChanged`'s else branch — the owner is not the local player — sets
    /// `CalcOverrideModelIndex()`, `GetWorldModelIndex()` (`c_basecombatweapon.cpp:134-164`, `:505-518`): two `OnNewModel`
    /// an update, ending on the item's one-parameter model. The control is the same spectator whose `m_hObserverTarget`
    /// carries a stale serial (item 7): it watches nobody, and only the world model is ever set.
    /// </summary>
    /// <param name="liveSerial">Whether the spectator's handle carries the owner's own serial.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_AWeaponWatchedInEye_SetsItsViewmodelThenItsWorldModelEachUpdate(bool liveSerial)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 1);

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(Models, InEye(liveSerial), (0, 0, [0.5f, 0.5f], null, null), (10, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        if (liveSerial)
        {
            facts.FactsAsked.ShouldBe([WireModel, ItemModel, WireModel, ItemModel]);
        }
        else
        {
            facts.FactsAsked.ShouldBe([ItemModel], "the control: a stale target is no in-eye target");
        }

        Track(timeline).PoseParameterWidth.ShouldBe(1, "both end the update on the item's one-parameter world model");
    }

    /// <summary>
    /// **Between the two sets, the parity block reads the VIEWMODEL** (review 2, item 1): a restart at 20 under a static-prop
    /// item model resets the cycle when watched in-eye, because the two-parameter viewmodel set before the latch is no
    /// static prop; the control, watching nobody, holds the static-prop item model and keeps the creation's cycle.
    /// </summary>
    /// <param name="liveSerial">Whether the spectator's handle carries the owner's own serial.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void At_ARestartWatchedInEye_ReadsTheViewmodelsStaticPropFlag(bool liveSerial)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                InEye(liveSerial),
                (0, 0, [0.5f, 0.5f], null, 0),
                (10, 0, [0.5f, 0.5f], null, 0),
                (20, 0, [0.5f, 0.5f], null, 1)),
            models: Facts(itemModelStatic: true, itemParameters: 2));

        CycleHistoryStart(Track(timeline)).ShouldBe(liveSerial ? 20 : 0, liveSerial
            ? "the viewmodel the parity block reads is no static prop, so the history resets at the restart"
            : "the control: the static-prop item model keeps the history from the creation");
    }

    /// <summary>
    /// **A weapon created in first person still caches its world model at the creating update** (review 2, item 3):
    /// `CTFWeaponBase::OnDataChanged` asks `GetWorldModelIndex()` every update (`tf_weaponbase.cpp:3515`), so the item —
    /// stated only from frame 1 — is not in the question, and the owner's switch to `OBS_MODE_CHASE` at frame 2 draws the
    /// creating update's answer. The control is the same weapon created in third person, asked the same at creation.
    /// </summary>
    /// <param name="createdInFirstPerson">Whether the recorder owns the weapon.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_AWeaponCreatedInFirstPerson_CachesItsWorldModelAtCreation(bool createdInFirstPerson)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 2);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Medigun,
                    ItemFromFrame = 1,
                    OwnerClass = 5,
                    OwnerObserverMode = ObserverModes.None,
                    OwnerObserverModeChange = (2, ObserverChase),
                    RecorderSlot = createdInFirstPerson ? SyntheticAnimatingProp.OwnerSlot - 1 : 20,
                    ViewModelIndex = 1,
                },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null),
                (20, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.Asked.ShouldBe([(null, "CWeaponMedigun", (int?)5)]);
    }

    /// <summary>
    /// **The owner's TEAM is asked** (review 2, item 4): `GetWorldModel` passes `GetTeamNumber()` beside the class to
    /// `GetPlayerDisplayModel( iClass, iTeam )` (`tf_weaponbase.cpp:689-698`). The control is an owner that never states
    /// one, team 0.
    /// </summary>
    /// <param name="team">The owner's `m_iTeamNum`, or null for unsent.</param>
    /// <param name="expected">The team asked.</param>
    [TestCase(3, 3)]
    [TestCase(null, 0)]
    public void Build_AWeaponsOwnersTeam_IsAsked(int? team, int expected)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 2);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec { Item = Medigun, OwnerClass = 5, OwnerTeam = team },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.Questions.Single().OwnerTeam.ShouldBe(expected);
    }

    /// <summary>
    /// **An empty name is index 0, which is not cached** (review 2, item 5): `if ( m_iCachedModelIndex == 0 )` asks again
    /// (`tf_weaponbase.cpp:3597-3601`), so a bare weapon whose script names "" takes the item stated at frame 1. The control
    /// is a NULL answer, -1, which is kept: the item is never set.
    /// </summary>
    /// <param name="scriptModel">The script's answer for no item.</param>
    /// <param name="takesTheItem">Whether the later item's model is set.</param>
    [TestCase("", true)]
    [TestCase(null, false)]
    public void Build_ABareWeaponWhoseScriptNamesNothing_TakesALaterItemOnlyForAnEmptyName(string? scriptModel, bool takesTheItem)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 1).Answering(question =>
            new WeaponModelAnswer(question.Item is null ? scriptModel : ItemModel, FromScript: question.Item is null));

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec { Item = Medigun, ItemFromFrame = 1 },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.FactsAsked.ShouldBe(takesTheItem ? [ItemModel] : []);
    }

    /// <summary>
    /// **When nothing names the weapon's own model, the wire's is set** (review 2, item 2): with no install answer and no
    /// world model on the wire, the build does what it did before B873 rather than leave the weapon with none. The control
    /// is the same weapon whose item the install names.
    /// </summary>
    /// <param name="installNames">Whether the install names the item's model.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Build_AWireModelAndNoAnswer_SetsTheWiresModel(bool installNames)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 1).Naming(installNames ? ItemModel : null);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(Models, Medigun, (0, 1, [0.5f, 0.5f], null, null), (10, 1, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.FactsAsked.ShouldBe([installNames ? ItemModel : WireModel]);
    }

    /// <summary>
    /// **The script's model is the wire's `m_iWorldModelIndex`** (review 2, item 2): the server's `Precache` indexed the
    /// same `szWorldModel` (`basecombatweapon_shared.cpp:248-318`), so for an invalid item the demo's own index wins over the
    /// install's script. The control is a valid item's answer, which the wire does not replace.
    /// </summary>
    /// <param name="fromScript">Whether the install's answer is the script's.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_AScriptAnswerBesideAWireWorldModel_SetsTheWires(bool fromScript)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 1)
            .Answering(_ => new WeaponModelAnswer(ItemModel, fromScript));

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec { Item = Medigun, WorldModelIndex = 2 },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.FactsAsked.ShouldBe([fromScript ? OtherWireModel : ItemModel]);
    }

    /// <summary>
    /// **A builder's creation sets its own viewmodel** (review 2, item 6): `C_TFWeaponBuilder::PostDataUpdate` replaces
    /// `m_iViewModelIndex` at `DATA_UPDATE_CREATED` before its base (`c_tf_weapon_builder.cpp:175-190`), so the recorder's
    /// own builder in first person sets the object's viewmodel. The control has no override, the wire's index.
    /// </summary>
    /// <param name="built">The override, or null for none.</param>
    [TestCase(OtherWireModel)]
    [TestCase(null)]
    public void Build_TheRecordersOwnBuilder_SetsTheViewmodelItsCreationChose(string? built)
    {
        Recording facts = Facts(itemModelStatic: false, itemParameters: 1).Building(built);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.BuilderClass,
                    Item = Medigun,
                    OwnerClass = 9,
                    OwnerObserverMode = ObserverModes.None,
                    RecorderSlot = SyntheticAnimatingProp.OwnerSlot - 1,

                    // Stated at creation only: a later delta carrying it would write the wire's over the override (review 3).
                    ViewModelIndexFrames = [1, null],
                },
                (0, 0, [0.5f, 0.5f], null, null),
                (10, 0, [0.5f, 0.5f], null, null)),
            models: facts);

        facts.FactsAsked.ShouldBe([built ?? WireModel]);
    }

    /// <summary>
    /// **A model set before the latch seeds the pose history with the values just unpacked** (B873 review 1's `arriving`,
    /// review 2 item 13): `SetMaxCount`'s `Reset` reads `m_flPoseParameter`, already this update's. The Caber, a TF weapon, is
    /// client-side animated (review 16, Sonnet): detonating at 20 sets its broken model, whose `SetMaxCount` re-seeds the
    /// pose history there with the update's 0.7, not the 0.3 held before it. The control does not detonate and sets no
    /// model, so its live history still starts with the creation's 0.1 — and its newest entry is 0.1 too: a client-side
    /// weapon's update carries no `m_flAnimTime`, so `animTimeChanged` is false and the update latches nothing
    /// (`c_baseentity.cpp:2570`); its per-frame `UpdateClientSideAnimation` latch (`c_baseanimating.cpp:5134-5146`) is the
    /// scene's `FrameLatchedArray` (B876 session 5h). Review 17 (Fable) had pinned B880's per-update stand-in for it, which
    /// the B876 merge replaced.
    /// </summary>
    /// <param name="detonates">Whether the Caber detonates at 20.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void At_ACaberDetonation_ReseedsThePoseHistoryWithTheUpdatesPose(bool detonates)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                [.. Models, CaberNormal, CaberBroken],
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.StickBombClass,
                    Item = 307,
                    DetonatedFromFrame = detonates ? 2 : 3,
                },
                (0, 0, [0.1f, 0.1f], null, null),
                (10, 0, [0.3f, 0.3f], null, null),
                (20, 0, [0.7f, 0.7f], null, null)),
            models: Facts(itemModelStatic: false, itemParameters: 2));

        InterpolatedHistory poses = Track(timeline).PoseParameterHistory;

        (GenerationStart(poses), poses.ValuesAt(poses.GenerationStartAt(poses.Count - 1))[0], poses.ValuesAt(poses.Count - 1)[0])
            .ShouldBe(detonates ? (20, 0.7f, 0.7f) : (0, 0.1f, 0.1f));
    }

    /// <summary>A recorder spectating the owner in-eye, its target handle live or stale.</summary>
    private static TfWeaponSpec InEye(bool liveSerial) => new()
    {
        Item = Medigun,
        OwnerClass = 5,
        RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
        WatcherTargetSerial = liveSerial ? SyntheticAnimatingProp.OwnerSerialNumber : SyntheticAnimatingProp.OwnerSerialNumber + 1,
        ViewModelIndex = 1,
    };

    /// <summary>`OBS_MODE_CHASE` (`shareddefs.h`).</summary>
    private const int ObserverChase = 5;

    /// <summary>The model precache table: none, the wire's model, another wire model, the item's model.</summary>
    private static readonly string[] Models = [string.Empty, WireModel, OtherWireModel, ItemModel];

    /// <summary>Where the cycle history starts after a weapon restarted at 20, its wire model 1 until then.</summary>
    private static int CycleAfterARestart(Recording facts, IReadOnlyList<string> models, int wireModelAt20)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.WeaponDemo(
                models,
                Medigun,
                (0, 1, [0.5f, 0.5f], null, 0),
                (10, 1, [0.5f, 0.5f], null, 0),
                (20, wireModelAt20, [0.5f, 0.5f], null, 1)),
            models: facts);

        return CycleHistoryStart(Track(timeline));
    }

    /// <summary>
    /// Where `m_iv_flCycle`'s live history starts. A parity block that RESET it re-seeded it at the restart (`Reset()`,
    /// `interpolatedvar.h:740-751`); one that KEPT it still runs from the creation's reset, since a client-side animated
    /// weapon latches at every update (B873 review 16, Sonnet).
    /// </summary>
    internal static int CycleHistoryStart(ScenePropTrack track) => GenerationStart(track.Animation);

    /// <summary>
    /// The tick the newest entry's generation began: a `Reset()` or `SetMaxCount()` opens one, which a lookup does not walk
    /// back across (`InterpolatedHistory.Reset`, where nothing is deleted so a viewer can scrub back).
    /// </summary>
    internal static int GenerationStart(InterpolatedHistory history) => (int)history.ChangeTimeAt(history.GenerationStartAt(history.Count - 1));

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
            [CaberNormal] = new([false], StaticProp: false, SequenceLoops: null),
            [CaberBroken] = new([false, false], StaticProp: false, SequenceLoops: null),
        });

}
