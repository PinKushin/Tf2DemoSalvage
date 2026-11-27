using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The branches of a TF weapon's `GetWorldModelIndex()` beyond its cache, and the client state they read (B873 review 3).
/// </summary>
/// <remarks>
/// **The engine's path, read**: `CTFFlameThrower::GetWorldModelIndex` (`tf_weapon_flamethrower.cpp:2312-2326`),
/// `CTFShotgun_Revenge::GetWorldModelIndex` (`tf_weapon_shotgun.cpp:263-275`), `CTFWeaponBase::GetWorldModelIndex`
/// (`tf_weaponbase.cpp:3559-3635`: the taunt prop, the cache, the disguise weapon) and the base
/// `C_BaseCombatWeapon::GetWorldModelIndex`'s vision-filter translation (`c_basecombatweapon.cpp:104-118`,
/// `tf_gamerules.cpp:17405-17513`). Synthetic, in `Core.Tests` (D38): one weapon, its owner, the recorder.
/// </remarks>
public sealed class WeaponWorldModelBranchConformanceTests
{
    private const string WireModel = "models/weapons/wire.mdl";

    private const string ItemModel = "models/weapons/item.mdl";

    private const string BubbleWand = "models/player/items/pyro/mtp_bubble_wand.mdl";

    private const string Guitar = "models/player/items/engineer/guitar.mdl";

    private const string TauntProp = "models/taunt_prop.mdl";

    private const string DisguiseModel = "models/weapons/disguise.mdl";

    private const string Rainblower = "models/weapons/c_models/c_rainblower/c_rainblower.mdl";

    private const string Flamethrower = "models/weapons/c_models/c_flamethrower/c_flamethrower.mdl";

    private const string Unprecached = "models/weapons/not_precached.mdl";

    private const int Item = 208;

    private const int TauntItem = 30000;

    private const int DisguiseItem = 999;

    private const int VisionItem = 7777;

    /// <summary>`TF_COND_TAUNTING` and `TF_COND_DISGUISED`, as `m_nPlayerCond` bits.</summary>
    private const int Taunting = 1 << 7;

    private const int Disguised = 1 << 3;

    /// <summary>The owner's handle, as a property carries it.</summary>
    private const int OwnerHandle = (SyntheticAnimatingProp.OwnerSerialNumber << 11) | SyntheticAnimatingProp.OwnerSlot;

    private static readonly string[] Models =
        [string.Empty, WireModel, ItemModel, BubbleWand, Guitar, TauntProp, DisguiseModel, Rainblower, Flamethrower];

    /// <summary>
    /// **The bubble wand replaces a rainbow flamethrower while its owner taunts `TAUNT_BASE_WEAPON`**
    /// (`tf_weapon_flamethrower.cpp:2315-2323`): `set_weapon_mode` is `TF_FLAMETHROWER_MODE_RAINBOW`. The control is a
    /// flamethrower in another mode, taunting the same, which keeps its item's model.
    /// </summary>
    /// <param name="rainbow">Whether the item hooks the rainbow mode.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_ARainbowFlamethrowerWhoseOwnerTaunts_SetsTheBubbleWand(bool rainbow)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel()) { Rainbow = rainbow ? new HashSet<int> { Item } : new HashSet<int>() };

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    OwnerFrames = frame => frame == 1 ? Owner(Taunting, tauntIndex: 0) : null,
                },
                Frames(2)),
            models: facts);

        facts.FactsAsked.ShouldBe(rainbow ? [ItemModel, BubbleWand] : [ItemModel]);
    }

    /// <summary>
    /// **The Frontier Justice guitar replaces the shotgun while an ENGINEER owner taunts `TAUNT_BASE_WEAPON`**
    /// (`tf_weapon_shotgun.cpp:266-272`). The control is a soldier taunting the same.
    /// </summary>
    /// <param name="ownerClass">The owner's class: 9 the engineer, 3 the soldier.</param>
    /// <param name="setsTheGuitar">Whether the guitar is set.</param>
    [TestCase(9, true)]
    [TestCase(3, false)]
    public void Build_ARevengeShotgunWhoseOwnerTaunts_SetsTheGuitarOnlyForAnEngineer(int ownerClass, bool setsTheGuitar)
    {
        RecordingWeaponFacts facts = Facts();

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.RevengeShotgunClass,
                    Item = Item,
                    OwnerClass = ownerClass,
                    OwnerFrames = frame => frame == 1 ? Owner(Taunting, tauntIndex: 0) : null,
                },
                Frames(2)),
            models: facts);

        facts.FactsAsked.ShouldBe(setsTheGuitar ? [ItemModel, Guitar] : [ItemModel]);
    }

    /// <summary>
    /// **A taunt item's prop replaces the weapon while its owner taunts `TAUNT_MISC_ITEM`** (`tf_weaponbase.cpp:3565-3595`),
    /// the item being the owner's `m_TauntEconItemView` — which `UpdateTauntItem` fills only on an update whose slot or
    /// definition CHANGED, never at the player's creation (`c_tf_player.cpp:4419-4458`). The taunt begins at frame 1 with
    /// a new definition: the prop is set. The controls: the same definition stated from the owner's creation, which the
    /// view never takes; and a `TAUNT_BASE_WEAPON` taunt, which has no prop.
    /// </summary>
    /// <param name="definitionFromCreation">Whether the taunt item is stated from the owner's creation.</param>
    /// <param name="tauntIndex">`m_iTauntIndex`.</param>
    /// <param name="setsTheProp">Whether the prop is set.</param>
    [TestCase(false, 1, true)]
    [TestCase(true, 1, false)]
    [TestCase(false, 0, false)]
    public void Build_AnOwnerTauntingAMiscItem_SetsItsPropOnlyOnceTheViewHasIt(
        bool definitionFromCreation, int tauntIndex, bool setsTheProp)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel()) { Props = new Dictionary<int, string> { [TauntItem] = TauntProp } };

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 6,
                    OwnerFrames = frame => frame switch
                    {
                        0 => Taunt(definitionFromCreation ? TauntItem : 65535, taunting: definitionFromCreation, tauntIndex),
                        1 => Taunt(TauntItem, taunting: true, tauntIndex),
                        _ => null,
                    },
                },
                Frames(3)),
            models: facts);

        facts.FactsAsked.ShouldBe(setsTheProp ? [ItemModel, TauntProp] : [ItemModel]);
    }

    /// <summary>
    /// **Before its latch, the weapon sees the owner's taunt item as the LAST packet left it** (review 3, item 1): a packet's
    /// `PostDataUpdate`s all run before any `OnDataChanged`, and `UpdateTauntItem` is the owner's `OnDataChanged`. So at 20,
    /// where the taunt item first appears, the parity block reads the item's non-static model and resets the cycle to the
    /// update's 0.9; only then does `OnDataChanged` set the static-prop prop. The control states the taunt item a frame
    /// earlier, so the prop is held at 20 and the restart keeps the history.
    /// </summary>
    /// <param name="tauntFrame">The frame the taunt item and the taunt begin.</param>
    /// <param name="resets">Whether the restart at 20 resets the cycle.</param>
    [TestCase(2, true)]
    [TestCase(1, false)]
    public void At_ARestartTheUpdateATauntItemArrives_ReadsTheModelHeldBeforeIt(int tauntFrame, bool resets)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel(propStatic: true)) { Props = new Dictionary<int, string> { [TauntItem] = TauntProp } };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 6,
                    OwnerFrames = frame => frame == tauntFrame ? Taunt(TauntItem, taunting: true, tauntIndex: 1) : null,
                },
                (0, 0, [0.5f, 0.5f], 0.2f, 0),
                (10, 0, [0.5f, 0.5f], 0.6f, 0),
                (20, 0, [0.5f, 0.5f], 0.9f, 1)),
            models: facts);

        float cycle = Track(timeline).At(25d)!.Value.Cycle;

        if (resets)
        {
            cycle.ShouldBe(0.9f, "the item's model, held before the latch, is no static prop");
        }
        else
        {
            cycle.ShouldBeInRange(0.61f, 0.89f, "the control: the static-prop prop held since 10 keeps the history");
        }
    }

    /// <summary>
    /// **A disguised spy's weapon is his disguise weapon's to a local player of the other playing team**
    /// (`tf_weaponbase.cpp:3609-3632`): `pDisguiseWeapon->GetWorldModelIndex()`. The controls: a local player on the
    /// spy's own team, a SourceTV recording — whose local player is a spectator, team 1, failing
    /// `iLocalTeam > LAST_SHARED_TEAM` — and no local player at all, the engine's 0: no model.
    /// </summary>
    /// <param name="localTeam">The recorder's team.</param>
    /// <param name="sourceTv">Whether the recording is SourceTV's.</param>
    /// <param name="recorderExists">Whether the recorder's entity exists.</param>
    /// <param name="expected">The model the weapon holds.</param>
    [TestCase(2, false, true, DisguiseModel)]
    [TestCase(3, false, true, ItemModel)]
    [TestCase(2, true, true, ItemModel)]
    [TestCase(2, false, false, "")]
    public void Build_ADisguisedSpysWeapon_IsTheDisguiseWeaponsForTheOtherTeam(
        int localTeam, bool sourceTv, bool recorderExists, string expected)
    {
        RecordingWeaponFacts facts = Facts().Answering(question =>
            new WeaponModelAnswer(question.Item == DisguiseItem ? DisguiseModel : ItemModel, FromScript: false));

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 8,
                    OwnerTeam = 3,
                    OwnerFrames = _ => new Dictionary<string, int>
                    {
                        ["m_nPlayerCond"] = Disguised,
                        ["m_hDisguiseWeapon"] = (1 << 11) | SyntheticAnimatingProp.DisguiseWeaponIndex,
                    },
                    DisguiseWeapon = ("CWeaponMedigun", DisguiseItem),
                    RecorderSlot = recorderExists ? SyntheticAnimatingProp.WatcherSlot - 1 : 20,
                    SourceTv = sourceTv,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = localTeam } : null,
                },
                Frames(2)),
            models: facts);

        Track(timeline).HeldModel.ShouldBe(expected);
    }

    /// <summary>
    /// **The base's world model is translated for the local player's vision** (`c_basecombatweapon.cpp:104-118`): the
    /// Rainblower's model is the plain flamethrower's in the `"0"` block, and itself in Pyrovision's `"1"`
    /// (`tf_gamerules.cpp:17411-17419`), the flags being `vision_opt_in_flags` hooked on the recorder over what he
    /// carries, as the frame after the last packet computed them (`cdll_util.cpp:94-106`). The control: no game rules,
    /// `GameRules()` null, no translation.
    /// </summary>
    /// <param name="pyrovision">Whether the recorder carries an item granting Pyrovision.</param>
    /// <param name="gameRules">Whether the game rules exist.</param>
    /// <param name="expected">The model held at the end.</param>
    [TestCase(false, true, Flamethrower)]
    [TestCase(true, true, Rainblower)]
    [TestCase(false, false, Rainblower)]
    public void Build_ARainblower_IsTranslatedByTheRecordersVision(bool pyrovision, bool gameRules, string expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel())
        {
            Pyrovision = pyrovision ? new HashSet<int> { VisionItem } : new HashSet<int>(),
        };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = gameRules,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                },
                Frames(3)),
            models: facts);

        Track(timeline).HeldModel.ShouldBe(expected);
    }

    /// <summary>
    /// **A full packet recreates the weapon, which holds NULL, so even an unchanged model runs `OnNewModel` again**
    /// (review 3, item 2; B877): the new `C_TFWeaponBase` is `Clear()`ed (`c_baseentity.cpp:1010`) and its cache 0
    /// (`tf_weaponbase.cpp:335`). The control is the same update in a delta packet.
    /// </summary>
    /// <param name="fullPacket">Whether frame 1 is a full packet.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_AFullPacketRestatingTheWeapon_RunsOnNewModelForTheSameModel(bool fullPacket)
    {
        RecordingWeaponFacts facts = Facts();

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec { Item = Item, FullPackets = fullPacket ? new HashSet<int> { 1 } : null },
                Frames(2)),
            models: facts);

        facts.FactsAsked.ShouldBe(fullPacket ? [ItemModel, ItemModel] : [ItemModel]);
        facts.Questions.Count.ShouldBe(fullPacket ? 2 : 1, "the recreated weapon's cache is asked again");
    }

    /// <summary>
    /// **A name the precache gains only later stays -1 in the cache** (review 3, items 6-7): `GetModelIndex` is a lookup
    /// (`engine.dll`, read 2026-11-27), -1 for a name no table holds, and `m_iCachedModelIndex` is recomputed only while it
    /// is 0 (`tf_weaponbase.cpp:3597-3601`). So the item model precached at frame 1 is never set. The control precaches it
    /// from the start.
    /// </summary>
    /// <param name="precachedLate">Whether the model enters the precache only at frame 1.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_AnItemModelPrecachedOnlyLater_IsNeverSet(bool precachedLate)
    {
        RecordingWeaponFacts facts = Facts().Naming(Unprecached);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                precachedLate ? Models : [.. Models, Unprecached],
                new TfWeaponSpec { Item = Item, PrecachedAt = precachedLate ? (1, Unprecached) : null },
                Frames(3)),
            models: facts);

        facts.FactsAsked.ShouldBe(precachedLate ? [] : [Unprecached]);
    }

    /// <summary>
    /// **A builder's creation indexes its viewmodel as the client does** — `CBaseEntity::PrecacheModel` is
    /// `modelinfo->GetModelIndex` on the client (`c_baseentity.cpp:4730-4733`; review 3, item 8) — so a name the precache
    /// lacks is -1, the NULL model; and **a later update carrying `m_iViewModelIndex`** — the same value, as a PVS
    /// re-entry restates it — writes the wire's over it (review 3, item 3). The control states the field only at creation.
    /// </summary>
    /// <param name="built">What the creation names.</param>
    /// <param name="restatedAt2">Whether frame 2 carries `m_iViewModelIndex` again.</param>
    /// <param name="expected">The models set, in order.</param>
    [TestCase(DisguiseModel, false, new[] { DisguiseModel })]
    [TestCase(DisguiseModel, true, new[] { DisguiseModel, WireModel })]
    [TestCase(Unprecached, false, new string[0])]
    public void Build_TheRecordersOwnBuildersCreatedViewModel_IsIndexedAndYieldsToARestatement(
        string built, bool restatedAt2, string[] expected)
    {
        RecordingWeaponFacts facts = Facts().Building(built);

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.BuilderClass,
                    Item = Item,
                    OwnerClass = 9,
                    OwnerObserverMode = ObserverModes.None,
                    RecorderSlot = SyntheticAnimatingProp.OwnerSlot - 1,
                    ViewModelIndexFrames = [1, null, restatedAt2 ? 1 : null],
                },
                Frames(3)),
            models: facts);

        facts.FactsAsked.ShouldBe(expected);
    }

    /// <summary>
    /// **`SetSequence( 0 )` persists** (review 3, item 10): a weapon drawn by its world model writes 0 into the client's
    /// `m_nSequence`, and when the recorder then watches its owner in-eye the weapon keeps 0 until a delta restates the
    /// sequence. The control restates 7 at frame 2.
    /// </summary>
    /// <param name="restatedAt2">Whether frame 2 restates `m_nSequence`.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void At_AWeaponTurningFirstPerson_KeepsSequenceZeroUntilRestated(bool restatedAt2)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 5,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    ViewModelIndex = 1,
                    SequenceFrames = [5, null, restatedAt2 ? 7 : null],
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int> { ["m_iObserverMode"] = 5, ["m_hObserverTarget"] = OwnerHandle },
                        1 => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.InEye },
                        _ => null,
                    },
                },
                Frames(3)),
            models: Facts());

        ScenePropTrack track = Track(timeline);

        track.At(13d)!.Value.Sequence.ShouldBe(0, "in-eye now, but the 0 written while third person stands");
        track.At(23d)!.Value.Sequence.ShouldBe(restatedAt2 ? 7 : 0);
    }

    /// <summary>
    /// **An uncached weapon asks `GetWorldModel()` once per update, not once per call** (review 3, item 11): an empty name
    /// is index 0 and never cached, so both `UpdateModelIndex` and `OnDataChanged` would ask again — the build asks once
    /// and reuses the answer within the update. Three updates, three questions.
    /// </summary>
    [Test]
    public void Build_AnUncachedWeapon_AsksItsWorldModelOncePerUpdate()
    {
        RecordingWeaponFacts facts = Facts().Answering(_ => new WeaponModelAnswer(string.Empty, FromScript: false));

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(Models, new TfWeaponSpec { Item = Item }, Frames(3)),
            models: facts);

        facts.Questions.Count.ShouldBe(3);
    }

    /// <summary>
    /// **The item view's `m_bInitialized` travels in the question** (review 3, item 4): `IsValid()` is the networked flag
    /// (`econ_item_view.h:217`, `econ_item_view.cpp:189`, `:202`). Unsent, the question says so (null).
    /// </summary>
    /// <param name="initialized">The flag sent, or null for none.</param>
    [TestCase(true)]
    [TestCase(false)]
    [TestCase(null)]
    public void Build_TheItemViewsInitializedFlag_IsAsked(bool? initialized)
    {
        RecordingWeaponFacts facts = Facts();

        _ = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(Models, new TfWeaponSpec { Item = Item, ItemInitialized = initialized }, Frames(1)),
            models: facts);

        facts.Questions.Single().ItemInitialized.ShouldBe(initialized);
    }

    private static Dictionary<string, int> Owner(int conditions, int tauntIndex) => new()
    {
        ["m_nPlayerCond"] = conditions,
        ["m_iTauntIndex"] = tauntIndex,
    };

    private static Dictionary<string, int> Taunt(int definition, bool taunting, int tauntIndex) => new()
    {
        ["m_nPlayerCond"] = taunting ? Taunting : 0,
        ["m_iTauntIndex"] = tauntIndex,
        ["m_nActiveTauntSlot"] = -1,
        ["m_iTauntItemDefIndex"] = definition,
    };

    /// <summary><paramref name="count"/> updates ten ticks apart, no wire model.</summary>
    private static (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] Frames(int count) =>
        [.. Enumerable.Range(0, count).Select(frame => (frame * 10, 0, new[] { 0.5f, 0.5f }, (float?)null, (int?)null))];

    private static ScenePropTrack Track(DemoTimeline timeline) =>
        timeline.Props.Single(track => track.EntityIndex == SyntheticAnimatingProp.EntityIndex);

    private static RecordingWeaponFacts Facts() => new(ItemModel, FactsByModel());

    private static Dictionary<string, ModelFacts> FactsByModel(bool propStatic = false) =>
        Models.Where(model => model.Length > 0).Append(Unprecached).ToDictionary(
            model => model,
            model => new ModelFacts([false, false], StaticProp: propStatic && model == TauntProp, SequenceLoops: null),
            StringComparer.Ordinal);
}
