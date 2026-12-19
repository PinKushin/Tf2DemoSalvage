using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.TestSupport;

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

    private const int GunslingerItem = 142;

    /// <summary>"No taunt item" as the wire states it: -1 (measured on z1800 and a 2026 gullywash, review 4 item 12).</summary>
    private const int NoTauntItem = -1;

    private const string Lollichop = "models/weapons/c_models/c_lollichop/c_lollichop.mdl";

    private const string FireAxe = "models/weapons/w_models/w_fireaxe.mdl";

    private const string DemoBombs = "models/player/items/demo/demo_bombs.mdl";

    private const string DemoBottle = "models/player/items/all_class/mtp_bottle_demo.mdl";

    private const string PyroBells = "models/player/items/pyro/xms_pyro_bells.mdl";

    private const string PyroBottle = "models/player/items/all_class/mtp_bottle_pyro.mdl";

    private const string SoldierGrenades = "models/player/items/soldier/ds_can_grenades.mdl";

    private const string SoldierBottle = "models/player/items/all_class/mtp_bottle_soldier.mdl";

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
    /// flamethrower in another mode, taunting the same, which keeps its item's model. **`CTFWeaponFlameBall` inherits it**
    /// (clangd's type hierarchy: `CTFFlameThrower`'s one subclass, no override of its own; review 4, item 10).
    /// </summary>
    /// <param name="className">The weapon's class.</param>
    /// <param name="rainbow">Whether the item hooks the rainbow mode.</param>
    [TestCase(SyntheticAnimatingProp.FlameThrowerClass, true)]
    [TestCase(SyntheticAnimatingProp.FlameThrowerClass, false)]
    [TestCase(SyntheticAnimatingProp.FlameBallClass, true)]
    [TestCase(SyntheticAnimatingProp.FlameBallClass, false)]
    public void Build_ARainbowFlamethrowerWhoseOwnerTaunts_SetsTheBubbleWand(string className, bool rainbow)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel()) { Rainbow = rainbow ? new HashSet<int> { Item } : new HashSet<int>() };

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = className,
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

        _lastBuilt = DemoTimeline.Build(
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
    /// a new definition: the prop is set. `TAUNT_LONG` (3) is the same branch (`:3567`). The controls: the same definition
    /// stated from the owner's creation, which the view never takes; and a `TAUNT_BASE_WEAPON` taunt, which has no prop.
    /// "No taunt item" is -1, as the wire states it (measured, review 4 item 12).
    /// </summary>
    /// <param name="definitionFromCreation">Whether the taunt item is stated from the owner's creation.</param>
    /// <param name="tauntIndex">`m_iTauntIndex`.</param>
    /// <param name="setsTheProp">Whether the prop is set.</param>
    [TestCase(false, 1, true)]
    [TestCase(false, 3, true)]
    [TestCase(true, 1, false)]
    [TestCase(false, 0, false)]
    public void Build_AnOwnerTauntingAMiscItem_SetsItsPropOnlyOnceTheViewHasIt(
        bool definitionFromCreation, int tauntIndex, bool setsTheProp)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel()) { Props = new Dictionary<int, string> { [TauntItem] = TauntProp } };

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 6,
                    OwnerFrames = frame => frame switch
                    {
                        0 => Taunt(definitionFromCreation ? TauntItem : NoTauntItem, taunting: definitionFromCreation, tauntIndex),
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
    /// where the taunt item first appears, the parity block reads the item's non-static model and resets the cycle history
    /// there; only then does `OnDataChanged` set the static-prop prop. The control states the taunt item a frame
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
                (0, 0, [0.5f, 0.5f], null, 0),
                (10, 0, [0.5f, 0.5f], null, 0),
                (20, 0, [0.5f, 0.5f], null, 1)),
            models: facts);

        // Where `m_iv_flCycle` starts, as the parity block left it (B873 review 16).
        WeaponItemModelResetConformanceTests.CycleHistoryStart(Track(timeline)).ShouldBe(resets ? 20 : 0, resets
            ? "the item's model, held before the latch, is no static prop: reset at the restart"
            : "the control: the static-prop prop held since 10 keeps the history from the creation");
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
    /// `GameRules()` null, no translation. **The intermediate packets too** (review 4, item 10): the creating update reads
    /// the flags no frame has yet computed — 0, the plain model — and only the next update reads Pyrovision.
    /// </summary>
    /// <param name="pyrovision">Whether the recorder carries an item granting Pyrovision.</param>
    /// <param name="gameRules">Whether the game rules exist.</param>
    /// <param name="expected">The models set, in order.</param>
    [TestCase(false, true, new[] { Flamethrower })]
    [TestCase(true, true, new[] { Flamethrower, Rainblower })]
    [TestCase(false, false, new[] { Rainblower })]
    public void Build_ARainblower_IsTranslatedByTheRecordersVision(bool pyrovision, bool gameRules, string[] expected)
    {
        ArgumentNullException.ThrowIfNull(expected);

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

        facts.FactsAsked.ShouldBe(expected);
        Track(timeline).HeldModel.ShouldBe(expected[^1]);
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

        _lastBuilt = DemoTimeline.Build(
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

        _lastBuilt = DemoTimeline.Build(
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
    /// **A sapper's creation is the same `PostDataUpdate`** (`C_TFWeaponSapper` inherits it, `c_tf_weapon_builder.cpp:447-460`;
    /// review 4, item 10).
    /// </summary>
    /// <param name="className">The weapon's class.</param>
    /// <param name="built">What the creation names.</param>
    /// <param name="restatedAt2">Whether frame 2 carries `m_iViewModelIndex` again.</param>
    /// <param name="expected">The models set, in order.</param>
    [TestCase(SyntheticAnimatingProp.BuilderClass, DisguiseModel, false, new[] { DisguiseModel })]
    [TestCase(SyntheticAnimatingProp.BuilderClass, DisguiseModel, true, new[] { DisguiseModel, WireModel })]
    [TestCase(SyntheticAnimatingProp.BuilderClass, Unprecached, false, new string[0])]
    [TestCase(SyntheticAnimatingProp.SapperClass, DisguiseModel, false, new[] { DisguiseModel })]
    [TestCase(SyntheticAnimatingProp.SapperClass, DisguiseModel, true, new[] { DisguiseModel, WireModel })]
    public void Build_TheRecordersOwnBuildersCreatedViewModel_IsIndexedAndYieldsToARestatement(
        string className, string built, bool restatedAt2, string[] expected)
    {
        RecordingWeaponFacts facts = Facts().Building(built);

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = className,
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

        _lastBuilt = DemoTimeline.Build(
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

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(Models, new TfWeaponSpec { Item = Item, ItemInitialized = initialized }, Frames(1)),
            models: facts);

        facts.Questions.Single().ItemInitialized.ShouldBe(initialized);
    }

    /// <summary>
    /// **A disguise weapon later in the packet is decoded before the weapon's update reads it** (review 4, item 1):
    /// `CL_ProcessPacketEntities` decodes every entity before the first `PostDataUpdate`. One packet only — the creating
    /// one — with the disguise weapon BELOW the weapon (5) and ABOVE it (9).
    /// </summary>
    /// <param name="disguiseAt">The disguise weapon's slot.</param>
    [TestCase(5)]
    [TestCase(9)]
    public void Build_ADisguiseWeaponAnywhereInTheCreatingPacket_IsReadDecoded(int disguiseAt)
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
                        ["m_hDisguiseWeapon"] = (1 << 11) | disguiseAt,
                    },
                    DisguiseWeapon = ("CWeaponMedigun", DisguiseItem),
                    DisguiseWeaponAt = disguiseAt,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                },
                Frames(1)),
            models: facts);

        // The models SET, in order: read before decoding the disguise weapon, `UpdateModelIndex` would set the item's and
        // `OnDataChanged` the disguise's after it — the same final model, one `OnNewModel` too many.
        facts.FactsAsked.ShouldBe([DisguiseModel]);
        Track(timeline).HeldModel.ShouldBe(DisguiseModel);
    }

    /// <summary>
    /// **`m_hDisguiseWeapon` naming the weapon itself, or nothing, is the base's answer** (`tf_weaponbase.cpp:3625-3631`:
    /// `if ( !pDisguiseWeapon )` and `if ( pDisguiseWeapon == this )` both return `BaseClass::GetWorldModelIndex()`; review 4,
    /// item 10). The control names the real disguise weapon.
    /// </summary>
    /// <param name="handle">The handle the spy states.</param>
    /// <param name="expected">The model held.</param>
    [TestCase((3 << 11) | SyntheticAnimatingProp.EntityIndex, ItemModel)]
    [TestCase((1 << 11) | 30, ItemModel)]
    [TestCase((1 << 11) | SyntheticAnimatingProp.DisguiseWeaponIndex, DisguiseModel)]
    public void Build_ADisguiseWeaponThatIsTheWeaponOrAbsent_IsTheBasesAnswer(int handle, string expected)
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
                    OwnerFrames = _ => new Dictionary<string, int> { ["m_nPlayerCond"] = Disguised, ["m_hDisguiseWeapon"] = handle },
                    DisguiseWeapon = ("CWeaponMedigun", DisguiseItem),
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                },
                Frames(2)),
            models: facts);

        Track(timeline).HeldModel.ShouldBe(expected);
    }

    /// <summary>
    /// **A Gunslinger created in the builder's own packet does not provide to its owner yet** (review 4, item 1):
    /// `CAttributeManager::OnDataChanged` registers the provision (`attribute_manager.cpp:146-160`), after every
    /// `PostDataUpdate` of the packet — so the builder's creation hooks `wrench_builds_minisentry` on a list without it, in
    /// either index order. The control creates the Gunslinger a packet earlier.
    /// </summary>
    /// <param name="gunslingerAt">The Gunslinger's slot: 6 below the builder, 8 above.</param>
    /// <param name="builderFrom">The frame the builder enters at; the Gunslinger enters at 0.</param>
    /// <param name="provides">Whether the creation's question lists the Gunslinger.</param>
    [TestCase(6, 0, false)]
    [TestCase(8, 0, false)]
    [TestCase(6, 1, true)]
    [TestCase(8, 1, true)]
    public void Build_AGunslingerCreatedBesideTheBuilder_IsNotYetAProviderOfItsOwner(int gunslingerAt, int builderFrom, bool provides)
    {
        RecordingWeaponFacts facts = Facts().Building(DisguiseModel);

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.BuilderClass,
                    Item = Item,
                    OwnerClass = 9,
                    OwnerObserverMode = ObserverModes.None,
                    RecorderSlot = SyntheticAnimatingProp.OwnerSlot - 1,
                    OwnedItem = (GunslingerItem, SyntheticAnimatingProp.OwnerSlot),
                    OwnedItemAt = gunslingerAt,
                    WeaponFromFrame = builderFrom,
                },
                Frames(2)),
            models: facts);

        facts.ViewModelQuestions.Single().OwnerSources!.Any(source => source.Item == GunslingerItem).ShouldBe(provides);
    }

    /// <summary>
    /// **A PVS re-entry restates every field** (review 4, item 2): an `Enter` decodes the baseline and the delta, so
    /// `m_iViewModelIndex` is written over the builder's creation override even when the delta omits it — as `m_fEffects`
    /// is read. The control stays in the PVS.
    /// </summary>
    /// <param name="reenters">Whether the builder leaves at frame 1 and re-enters at frame 2.</param>
    /// <param name="expected">The models set, in order.</param>
    [TestCase(true, new[] { DisguiseModel, WireModel })]
    [TestCase(false, new[] { DisguiseModel })]
    public void Build_ABuilderReenteringThePvs_RestatesItsViewModel(bool reenters, string[] expected)
    {
        RecordingWeaponFacts facts = Facts().Building(DisguiseModel);

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.BuilderClass,
                    Item = Item,
                    OwnerClass = 9,
                    OwnerObserverMode = ObserverModes.None,
                    RecorderSlot = SyntheticAnimatingProp.OwnerSlot - 1,

                    // Never on the wire: the value is the class baseline's alone.
                    ViewModelIndexFrames = [null, null, null],
                    Baseline = new Dictionary<string, int> { ["m_iViewModelIndex"] = 1 },
                    Kinds = reenters ? [EntityUpdateType.Enter, EntityUpdateType.Leave, EntityUpdateType.Enter] : null,
                },
                Frames(3)),
            models: facts);

        facts.FactsAsked.ShouldBe(expected);
    }

    /// <summary>
    /// **A PVS re-entry restates `m_nSequence` over `SetSequence( 0 )`** (review 4, item 2), the baseline-and-delta rule of
    /// the restated viewmodel above. The weapon is drawn third person at 0 — 0 written — then watched in-eye; re-entering
    /// at 2 receives its sequence, 5, though the delta omits it. The control stays in the PVS and keeps 0.
    /// </summary>
    /// <param name="reenters">Whether the weapon leaves at 1 and re-enters at 2.</param>
    /// <param name="expected">The sequence drawn at 23.</param>
    [TestCase(true, 5)]
    [TestCase(false, 0)]
    public void At_AWeaponReenteringThePvs_TakesItsSequenceFromTheBaseline(bool reenters, int expected)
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
                    SequenceFrames = [null, null, null],
                    Baseline = new Dictionary<string, int> { ["m_nSequence"] = 5 },
                    Kinds = reenters ? [EntityUpdateType.Enter, EntityUpdateType.Leave, EntityUpdateType.Enter] : null,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int> { ["m_iObserverMode"] = 5, ["m_hObserverTarget"] = OwnerHandle },
                        1 => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.InEye },
                        _ => null,
                    },
                },
                Frames(3)),
            models: Facts());

        Track(timeline).At(23d)!.Value.Sequence.ShouldBe(expected);
    }

    /// <summary>
    /// **An active taunt slot leaves the view as it was, for every player** (review 5, item 4): `UpdateTauntItem` reads the
    /// player's `Inventory()` for an active slot (`c_tf_player.cpp:4914-4920`), an inventory the client asks the game
    /// coordinator for by SteamID (`:4133-4153`) — none here, and a recorder rewatching would get today's loadout, not the
    /// recording's — so the lookup is null and the view stays invalid: no prop, the recorder included. Review 4 named the
    /// stated item for the recorder; reverted. The control: the same definition with no active slot, which `Init`s the view.
    /// </summary>
    /// <param name="ownerIsRecorder">Whether the taunting owner is the recording's local player.</param>
    /// <param name="sourceTv">Whether the recording is SourceTV's.</param>
    /// <param name="slot">`m_nActiveTauntSlot`: 11 a taunt slot, -1 none.</param>
    /// <param name="setsTheProp">Whether the prop is set.</param>
    [TestCase(true, false, 11, false)]
    [TestCase(false, false, 11, false)]
    [TestCase(true, true, 11, false)]
    [TestCase(true, false, -1, true)]
    public void Build_AnActiveTauntSlot_LeavesTheViewForEveryPlayer(bool ownerIsRecorder, bool sourceTv, int slot, bool setsTheProp)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel()) { Props = new Dictionary<int, string> { [TauntItem] = TauntProp } };

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 6,

                    // Not in first person: the recorder's own weapon then takes its world model.
                    OwnerObserverMode = 5,
                    RecorderSlot = (ownerIsRecorder ? SyntheticAnimatingProp.OwnerSlot : SyntheticAnimatingProp.WatcherSlot) - 1,
                    SourceTv = sourceTv,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnerFrames = frame => frame switch
                    {
                        0 => Taunt(NoTauntItem, taunting: false, tauntIndex: 0),
                        1 => new Dictionary<string, int>
                        {
                            ["m_nPlayerCond"] = Taunting,
                            ["m_iTauntIndex"] = 1,
                            ["m_nActiveTauntSlot"] = slot,
                            ["m_iTauntItemDefIndex"] = TauntItem,
                        },
                        _ => null,
                    },
                },
                Frames(3)),
            models: facts);

        facts.FactsAsked.ShouldBe(setsTheProp ? [ItemModel, TauntProp] : [ItemModel]);
    }

    /// <summary>
    /// **A taunt slot after a VALID view invalidates it** (review 6, item 6): `GetCacheServerItemInLoadout` is not a null
    /// lookup — with no game coordinator it answers a taunt slot with `GetBaseItemForClass`'s `m_pDefaultItem`, made
    /// `Invalidate()`d (`tf_item_inventory.cpp:1473-1492`, `:705-706`, `:241-242`), and `UpdateTauntItem` copies it
    /// (`c_tf_player.cpp:4914-4920`). So a taunt by definition (slot -1, `Init`: the prop) followed by one by slot leaves no
    /// prop, and the weapon goes back to its item's model. Controls: the slot left at -1 keeps the valid view, and a slot
    /// out of `[0, CLASS_LOADOUT_POSITION_COUNT)` is a NULL answer that keeps it too.
    /// </summary>
    /// <param name="secondSlot">`m_nActiveTauntSlot` in the second taunt: 11 `LOADOUT_POSITION_TAUNT`, -1 none, 30 out of range.</param>
    /// <param name="expected">The weapon's model after it.</param>
    [TestCase(11, ItemModel)]
    [TestCase(-1, TauntProp)]
    [TestCase(30, TauntProp)]
    public void Build_ATauntSlotAfterAValidTauntView_InvalidatesTheViewUnlessTheAnswerIsNull(int secondSlot, string expected)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel()) { Props = new Dictionary<int, string> { [TauntItem] = TauntProp } };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 6,
                    OwnerObserverMode = 5,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnerFrames = frame => frame switch
                    {
                        0 => Taunt(NoTauntItem, taunting: false, tauntIndex: 0),
                        1 => new Dictionary<string, int>
                        {
                            ["m_nPlayerCond"] = Taunting,
                            ["m_iTauntIndex"] = 1,
                            ["m_nActiveTauntSlot"] = -1,
                            ["m_iTauntItemDefIndex"] = TauntItem,
                        },
                        2 => new Dictionary<string, int> { ["m_nActiveTauntSlot"] = secondSlot },
                        _ => null,
                    },
                },
                Frames(4)),
            models: facts);

        facts.FactsAsked.ShouldContain(TauntProp, "the control: the taunt by definition set the prop");
        Track(timeline).HeldModel.ShouldBe(expected);
    }

    /// <summary>
    /// **The flags are computed every frame, whatever the precache holds** (review 4, item 6): the recorder's Pyrovision
    /// is known by the frame after packet 0, so a Rainblower whose model enters the precache with packet 1 — where it is
    /// created — keeps its own model. Gated on the precache naming a translatable model, the flags were 0 then and the
    /// plain flamethrower was set. The control grants no Pyrovision.
    /// </summary>
    /// <param name="pyrovision">Whether the recorder carries an item granting Pyrovision.</param>
    /// <param name="expected">The model held.</param>
    [TestCase(true, Rainblower)]
    [TestCase(false, Flamethrower)]
    public void Build_ATranslatableModelPrecachedBetweenPackets_IsTranslatedByTheFlagsBefore(bool pyrovision, string expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel())
        {
            Pyrovision = pyrovision ? new HashSet<int> { VisionItem } : new HashSet<int>(),
        };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                [.. Models.Where(model => model != Rainblower)],
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                    WeaponFromFrame = 1,
                    PrecachedAt = (1, Rainblower),
                },
                Frames(2)),
            models: facts);

        Track(timeline).HeldModel.ShouldBe(expected);
    }

    /// <summary>
    /// **`tf_spectate_pyrovision` is the watcher's, read for a local player on `TEAM_SPECTATOR`** (`c_tf_player.cpp:8080-8087`;
    /// review 4, item 7): SourceTV's local player is its own spectator, and so is a spectating recorder. The controls: the
    /// cvar unset, and a recorder on a playing team.
    /// </summary>
    /// <param name="sourceTv">Whether the recording is SourceTV's.</param>
    /// <param name="team">The local player's team.</param>
    /// <param name="cvar">The watcher's `tf_spectate_pyrovision`, or null for unset.</param>
    /// <param name="expected">The model held.</param>
    [TestCase(true, 1, "1", Rainblower)]
    [TestCase(true, 1, null, Flamethrower)]
    [TestCase(false, 1, "1", Rainblower)]
    [TestCase(false, 2, "1", Flamethrower)]
    [TestCase(true, 1, "0.5", Flamethrower)]
    [TestCase(true, 1, "2.5", Rainblower)]
    [TestCase(true, 1, "1abc", Rainblower)]
    [TestCase(true, 1, "abc", Flamethrower)]
    public void Build_TheWatchersSpectatePyrovision_TranslatesForASpectatorLocalPlayer(
        bool sourceTv, int team, string? cvar, string expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel());

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    SourceTv = sourceTv,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = team } : null,
                },
                Frames(3)),
            models: facts);

        // The build never reads the cvar (review 6, item 3): the view adds it, `atof`-truncated as `GetBool` reads it.
        Drawn(timeline, Track(timeline), timeline.LastTick, LocalVisionHistory.IsTrue(cvar)).ShouldBe(expected);
    }

    /// <summary>
    /// **The freeze cam forces the KILLER's flags on the local player's weapons, from the packet it starts in**
    /// (`c_baseplayer.cpp:885-934`, `c_tf_player.cpp:8048-8051`; review 5, item 1): entering, the local player's
    /// `PostDataUpdate` sets `m_nForceVisionFilterFlags` to the observer target's `GetVisionFilterFlags()`; the frame's
    /// `UpdateLocalPlayerVisionFlags()` (`cdll_client_int.cpp:2151`) then runs BEFORE `ProcessOnDataChangedEvents()`
    /// (`:2194`), so the killer's flamethrower, updating in that same packet, is translated by the forced flags in its
    /// `OnDataChanged` — at that packet's tick, not the next. Any nonzero forced value replaces the recorder's own (2, the
    /// Halloween bit alone, SUPPRESSES his Pyrovision); leaving resets it, again from the packet that leaves. Asserted at
    /// every packet's tick: review 4's order computed the flags after the `OnDataChanged`s and set the same models one packet
    /// late, which a final-model assertion cannot see.
    /// </summary>
    /// <param name="killerFlags">The killer's `vision_opt_in_flags`: 1 Pyrovision, 2 the Halloween bit.</param>
    /// <param name="freezes">Whether the recorder enters the freeze cam at packet 1 and leaves at packet 2.</param>
    /// <param name="expected">The model held after each packet, at ticks 0, 10, 20, 30.</param>
    [TestCase(1, true, new[] { Flamethrower, Rainblower, Flamethrower, Flamethrower })]
    [TestCase(1, false, new[] { Flamethrower, Flamethrower, Flamethrower, Flamethrower })]
    [TestCase(2, true, new[] { Rainblower, Flamethrower, Rainblower, Rainblower })]
    [TestCase(2, false, new[] { Rainblower, Rainblower, Rainblower, Rainblower })]
    public void Build_TheFreezeCam_ForcesTheKillersFlagsFromThePacketItStartsIn(int killerFlags, bool freezes, string[] expected)
    {
        // With the killer's 2, the recorder is a spectator with `tf_spectate_pyrovision`: Pyrovision of his own to suppress.
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel())
        {
            Pyrovision = killerFlags == 1 ? new HashSet<int> { VisionItem } : new HashSet<int>(),
            HalloweenBit = killerFlags == 2 ? new HashSet<int> { VisionItem } : new HashSet<int>(),
        };

        ModelsByTick(FreezeDemo(killerFlags == 2 ? 1 : 2, freezes, ownsVisionItem: true), facts, spectatePyrovision: true)
            .ShouldBe(expected);
    }

    /// <summary>
    /// **A full packet recreates the local player, so the freeze cam starts again** (B873 review 7, item 7;
    /// `c_baseplayer.cpp:455`, `:504`, `:885-903`): the new object's `m_bWasFreezeFraming` is false, so its `PostDataUpdate`
    /// takes the killer's flags again — and the full packet released the killer's goggles, which his `OnDataChanged`
    /// registers only after, so the forced flags are 0 and the weapon updated in that packet is the plain flamethrower.
    /// Kept across the packet, the old forced 1 stood and drew the Rainblower. The control: packet 2 a delta.
    /// </summary>
    /// <param name="full">Whether packet 2, still in the freeze cam, is a full packet.</param>
    /// <param name="expected">The model after each packet.</param>
    [TestCase(true, new[] { Flamethrower, Rainblower, Flamethrower })]
    [TestCase(false, new[] { Flamethrower, Rainblower, Rainblower })]
    public void Build_AFullPacketInTheFreezeCam_StartsItAgain(bool full, string[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                Item = Item,
                OwnerClass = 7,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                OwnedItem = (VisionItem, SyntheticAnimatingProp.OwnerSlot),
                FullPackets = full ? new HashSet<int> { 2 } : null,
                WatcherFrames = frame => frame switch
                {
                    0 => new Dictionary<string, int> { ["m_iTeamNum"] = 2, ["m_iObserverMode"] = ObserverModes.None },
                    // Restated at 2: a full packet's `Enter` decodes the baseline and the wire, nothing else.
                    1 or 2 => new Dictionary<string, int>
                    {
                        ["m_iObserverMode"] = ObserverModes.FreezeCam,
                        ["m_hObserverTarget"] = OwnerHandle,
                    },
                    _ => null,
                },
            },
            Frames(3));

        ModelsByTick(demo, facts).ShouldBe(expected);
    }

    /// <summary>
    /// **The killer's holiday bit is in the forced flags** (`c_tf_player.cpp:8092-8095`; review 5, item 2): his
    /// `GetVisionFilterFlags()` ORs `TF_VISION_FILTER_HALLOWEEN` while `IsHolidayActive( kHoliday_HalloweenOrFullMoon )`,
    /// for any player, so a killer holding nothing forces 2 — nonzero, so it replaces the recorder's Pyrovision — and the
    /// plain flamethrower is drawn through the freeze cam. Review 4 deleted the bit ("no reader tests it") and drew the
    /// Rainblower. **Rome**: an MvM game with the watcher's `tf_romevision_opt_in` forces nothing, because
    /// `IsSharedVisionAvailable( TF_VISION_FILTER_ROME )` is false with no game coordinator — `OfferSharedVision` is called
    /// only from `CTFPlayerInventory::SOCreated` for a Hardy Laurel (`tf_item_inventory.cpp:1271-1290`), a coordinator
    /// inventory event a demo viewer never receives (review 6, item 5; review 5 said "no caller", wrongly) — the Rainblower
    /// stays. Rome by the Hardy Laurel's own `vision opt in flags` 4 is `Resolve_ANonzeroRomeOverride_*`. The control: no
    /// holiday, no MvM.
    /// </summary>
    /// <param name="holiday">Whether the holiday is active.</param>
    /// <param name="romeOptIn">Whether the game is MvM and the watcher opted into Romevision.</param>
    /// <param name="expected">The model held after each packet.</param>
    [TestCase(true, false, new[] { Rainblower, Flamethrower, Rainblower, Rainblower })]
    [TestCase(false, true, new[] { Rainblower, Rainblower, Rainblower, Rainblower })]
    [TestCase(false, false, new[] { Rainblower, Rainblower, Rainblower, Rainblower })]
    public void Build_TheKillersHolidayAndRomeBits_AreTheEnginesInTheForcedFlags(bool holiday, bool romeOptIn, string[] expected)
    {
        // `tf_romevision_opt_in` is never read: the `IsSharedVisionAvailable` before it is false with no game coordinator.
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Holiday = holiday };

        ModelsByTick(FreezeDemo(1, freezes: true, ownsVisionItem: false, mannVsMachine: romeOptIn), facts, spectatePyrovision: true)
            .ShouldBe(expected);
    }

    /// <summary>
    /// **The host computes the flags once per render, before its `OnDataChanged`s** (`cdll_client_int.cpp:2151`, `:2194`;
    /// D295 addendum): goggles entering in the first packet register with the recorder in that frame's `OnDataChanged`, after
    /// the frame's flags were computed, so that render reads 0 and the next reads Pyro. The control: goggles with parity 0
    /// never provide, and every render reads 0.
    /// </summary>
    /// <param name="parity">The goggles' parity as they enter.</param>
    /// <param name="expected">The distinct Pyro bits of the host's renders, in order.</param>
    [TestCase(1, new[] { 0, 1 })]
    [TestCase(0, new[] { 0 })]
    public void RunFrame_GogglesRegisteredThisFrame_ReachTheNextRendersFlags(int parity, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                Item = Item,
                OwnerClass = 7,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                OwnedItemParity = parity,
            },
            Frames(3));
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false, facts.FactsOf) { Install = () => facts });
        List<int> seen = [];

        for (int frame = 0; frame < 12; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            if (host.VisionFlags is { } flags && (seen.Count == 0 || seen[^1] != (flags.Vision & VisionModels.PyroFlag)))
            {
                seen.Add(flags.Vision & VisionModels.PyroFlag);
            }
        }

        seen.ShouldBe(expected);
    }

    /// <summary>
    /// **The host's weapon sets its own model in each update's `PostDataUpdate`** (`tf_weaponbase.cpp:3455-3484`; D295):
    /// `GetWorldModelIndex` translates with the flags the last render computed, so goggles registered in the first frame's
    /// `OnDataChanged` reach the flags at the second render and the weapon's model at the third packet — the plain
    /// flamethrower until then, the Rainblower after. The control: goggles that never provide leave the flamethrower.
    /// </summary>
    /// <param name="parity">The goggles' parity as they enter.</param>
    /// <param name="expected">The weapon's distinct models on the host, in order.</param>
    [TestCase(1, new[] { Flamethrower, Rainblower })]
    [TestCase(0, new[] { Flamethrower })]
    public void RunFrame_AWeaponUnderGogglesRegisteredLater_TakesTheRainblowerAtItsNextUpdate(int parity, string[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                Item = Item,
                OwnerClass = 7,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                OwnedItemParity = parity,
            },
            Frames(3));

        HostWeapon(demo, facts, weapon => weapon.ModelPath).ShouldBe(expected);
    }

    /// <summary>
    /// **`SetSequence( 0 )` persists on the host** (`tf_weaponbase.cpp:3480`; review 3, item 10): a weapon drawn by its
    /// world model writes 0 into the client's `m_nSequence`, which only a received sequence overwrites (`RecvProxy_Sequence`
    /// runs for a carried field alone), so a weapon turning first person keeps 0. The control restates 7 at frame 2.
    /// </summary>
    /// <param name="restatedAt2">Whether frame 2 restates `m_nSequence`.</param>
    /// <param name="expected">The weapon's distinct sequences on the host, in order.</param>
    [TestCase(false, new[] { 0 })]
    [TestCase(true, new[] { 0, 7 })]
    public void RunFrame_AWeaponTurningFirstPerson_KeepsSequenceZeroUntilRestated(bool restatedAt2, int[] expected)
    {
        byte[] demo = SyntheticAnimatingProp.Weapon(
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
            Frames(3));

        HostWeapon(demo, Facts(), weapon => weapon.Sequence).ShouldBe(expected);
    }

    /// <summary>
    /// **A weapon watched in-eye takes its world model back in its `OnDataChanged`** (`c_basecombatweapon.cpp:134-164`):
    /// its `PostDataUpdate` sets the viewmodel (`tf_weaponbase.cpp:3468-3471`), and since it is not the local player's own,
    /// `CalcOverrideModelIndex` sets the world model again in the same frame — so no render of the host sees the viewmodel
    /// (`m_iViewModelIndex` 1, the wire model). The control is the recorder's own weapon in first person, whose
    /// `OnDataChanged` skips the branch (`:138-139`) and keeps it.
    /// </summary>
    /// <param name="recorderOwns">Whether the recorder owns the weapon, rather than watching its owner in-eye.</param>
    /// <param name="expected">The weapon's distinct models on the host, in order.</param>
    [TestCase(false, new[] { ItemModel })]
    [TestCase(true, new[] { WireModel })]
    public void RunFrame_AWeaponWatchedInEye_TakesItsWorldModelBackInItsOnDataChanged(bool recorderOwns, string[] expected)
    {
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                Item = Item,
                OwnerClass = 5,
                OwnerObserverMode = ObserverModes.None,
                RecorderSlot = (recorderOwns ? SyntheticAnimatingProp.OwnerSlot : SyntheticAnimatingProp.WatcherSlot) - 1,
                ViewModelIndex = 1,
                WatcherFrames = frame => frame == 0
                    ? new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.InEye, ["m_hObserverTarget"] = OwnerHandle }
                    : null,
            },
            Frames(3));

        HostWeapon(demo, Facts(), weapon => weapon.ModelPath).ShouldBe(expected);
    }

    /// <summary>
    /// **The recorder's own builder in first person takes its viewmodel on the host** (`tf_weaponbase.cpp:3468-3471`,
    /// `c_tf_weapon_builder.cpp:175-190`): the creation's override, until an update that receives `m_iViewModelIndex`
    /// writes the wire's over it. The control states the field only at creation.
    /// </summary>
    /// <param name="restatedAt2">Whether frame 2 carries `m_iViewModelIndex` again.</param>
    /// <param name="expected">The builder's distinct models on the host, in order.</param>
    [TestCase(false, new[] { DisguiseModel })]
    [TestCase(true, new[] { DisguiseModel, WireModel })]
    public void RunFrame_TheRecordersOwnBuilder_TakesItsCreatedViewModelUntilRestated(bool restatedAt2, string[] expected)
    {
        byte[] demo = SyntheticAnimatingProp.Weapon(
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
            Frames(3));

        HostWeapon(demo, Facts().Building(DisguiseModel), weapon => weapon.ModelPath).ShouldBe(expected);
    }

    /// <summary>
    /// **The host's update validates with the flags the last render computed** (`c_baseentity.cpp:2494-2532`, `:2609`):
    /// the cases of <see cref="Build_AnEntitysModelIndexOverrides_AreTheModelByTheLocalVisionFlags"/>, on the host's entity.
    /// </summary>
    /// <param name="overrides">`m_nModelIndexOverrides` by mode, as precache indices into the fixture's table.</param>
    /// <param name="pyrovision">Whether the recorder carries Pyrovision goggles.</param>
    /// <param name="holiday">Whether the holiday is active.</param>
    /// <param name="expected">The prop's model at the end.</param>
    [TestCase(new[] { 0, 0, 0, 0 }, false, false, WireModel)]
    [TestCase(new[] { 2, 0, 0, 0 }, false, false, ItemModel)]
    [TestCase(new[] { 0, 3, 0, 0 }, true, false, BubbleWand)]
    [TestCase(new[] { 0, 3, 0, 0 }, false, false, WireModel)]
    [TestCase(new[] { 2, 3, 4, 0 }, true, true, Guitar)]
    [TestCase(new[] { 2, 3, 4, 0 }, false, false, ItemModel)]
    public void RunFrame_AnEntitysModelIndexOverrides_AreTheModelByTheLastRendersFlags(
        int[] overrides, bool pyrovision, bool holiday, string expected)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel())
        {
            Pyrovision = pyrovision ? new HashSet<int> { VisionItem } : new HashSet<int>(),
            Holiday = holiday,
        };
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.DynamicPropClass,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                Overrides = _ => overrides,
            },
            [.. Enumerable.Range(0, 3).Select(frame => (frame * 10, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null))]);

        HostWeapon(demo, facts, prop => prop.ModelPath)[^1].ShouldBe(expected);
    }

    /// <summary>
    /// **The host validates again at every draw, with that render's flags** (`c_baseanimating.cpp:3194-3196`): the cases of
    /// <see cref="Draw_APickupCreatedAndNeverUpdated_TakesTheFramesPyroOverride"/>, drawn from the host's entity once a
    /// render after the packet has computed the goggles. The update's own validation read the render before and holds the
    /// wire's model.
    /// </summary>
    /// <param name="goggles">Whether the recorder carries Pyrovision goggles, registered in packet 0.</param>
    /// <param name="team">The recorder's team: 1 a spectator, 2 a player.</param>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision` at the draw.</param>
    /// <param name="drawn">The model drawn.</param>
    [TestCase(true, 2, false, BubbleWand)]
    [TestCase(false, 2, false, WireModel)]
    [TestCase(false, 1, true, BubbleWand)]
    [TestCase(false, 1, false, WireModel)]
    [TestCase(false, 2, true, WireModel)]
    public void DrawnModel_APickupCreatedAndNeverUpdated_TakesTheRendersPyroOverride(
        bool goggles, int team, bool spectatePyrovision, string drawn)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel())
        {
            Pyrovision = goggles ? new HashSet<int> { VisionItem } : new HashSet<int>(),
        };
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.DynamicPropClass,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = team } : null,
                OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                Overrides = _ => [0, 3, 0, 0],
            },
            (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null));

        (string? held, string? shown) = HostDraw(demo, facts, spectatePyrovision);

        held.ShouldSatisfyAllConditions(
            () => held.ShouldBe(WireModel, "the update validated with the render before it"),
            () => shown.ShouldBe(drawn));
    }

    /// <summary>
    /// **A wearable and an ammo pack draw their creation model translated by the render's weapon flags**
    /// (`tf_item_wearable.cpp:510-516`, `c_tf_ammo_pack.cpp:112-118`): the cases of
    /// <see cref="Draw_AWearableOrAmmoPack_IsItsCreationModelTranslatedByTheFrame"/>, on the host. The creating update's own
    /// validation is untranslated.
    /// </summary>
    /// <param name="className">The entity's class.</param>
    /// <param name="model">The model it is created with.</param>
    /// <param name="goggles">Whether the recorder carries Pyrovision goggles.</param>
    /// <param name="drawn">The model drawn.</param>
    [TestCase(SyntheticAnimatingProp.AmmoPackClass, Rainblower, false, Flamethrower)]
    [TestCase(SyntheticAnimatingProp.AmmoPackClass, Rainblower, true, Rainblower)]
    [TestCase(SyntheticAnimatingProp.WearableClass, DemoBombs, true, DemoBottle)]
    [TestCase(SyntheticAnimatingProp.WearableClass, DemoBombs, false, DemoBombs)]
    [TestCase(SyntheticAnimatingProp.DynamicPropClass, Rainblower, false, Rainblower)]
    public void DrawnModel_AWearableOrAmmoPack_IsItsCreationModelTranslatedByTheRender(
        string className, string model, bool goggles, string drawn)
    {
        string[] models = [.. Models, DemoBombs, DemoBottle];
        RecordingWeaponFacts facts = new(ItemModel, models.Where(name => name.Length > 0).ToDictionary(
            name => name, _ => new ModelFacts([false, false], StaticProp: false, SequenceLoops: null), StringComparer.Ordinal))
        {
            Pyrovision = goggles ? new HashSet<int> { VisionItem } : new HashSet<int>(),
        };
        byte[] demo = SyntheticAnimatingProp.Weapon(
            models,
            new TfWeaponSpec
            {
                ClassName = className,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
            },
            (0, Array.IndexOf(models, model), new[] { 0.5f, 0.5f }, (float?)null, (int?)null));

        (string? held, string? shown) = HostDraw(demo, facts, spectatePyrovision: false);

        held.ShouldSatisfyAllConditions(
            () => held.ShouldBe(model, "the creating update validates untranslated"),
            () => shown.ShouldBe(drawn));
    }

    /// <summary>The prop's held model and its draw on the host, a few renders after its one packet.</summary>
    private static (string? Held, string? Drawn) HostDraw(byte[] demo, RecordingWeaponFacts facts, bool spectatePyrovision)
    {
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false, facts.FactsOf)
            {
                Install = () => facts,
                ClientConVars = name => name == LocalVisionFlags.SpectatePyrovision && spectatePyrovision ? "1" : null,
            });

        for (int frame = 0; frame < 5; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        ClientEntity prop = host.Entities!.Get(SyntheticAnimatingProp.EntityIndex).ShouldNotBeNull();
        return (prop.ModelPath, host.DrawnModel(prop));
    }

    /// <summary>The weapon's value on the host after each frame, each change once, in order.</summary>
    private static List<T> HostWeapon<T>(byte[] demo, RecordingWeaponFacts facts, Func<ClientEntity, T> read)
    {
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false, facts.FactsOf) { Install = () => facts });
        List<T> seen = [];

        // Past the last of `Frames(3)`'s packets, at tick 23.
        for (int frame = 0; frame < 40; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            if (host.Entities?.Get(SyntheticAnimatingProp.EntityIndex) is { } weapon
                && (seen.Count == 0 || !EqualityComparer<T>.Default.Equals(seen[^1], read(weapon))))
            {
                seen.Add(read(weapon));
            }
        }

        return seen;
    }

    /// <summary>
    /// **A provision is registered only when `m_iReapplyProvisionParity` changes** (`attribute_manager.cpp:146-160`; review
    /// 5, item 3): the client's old value is a new object's zeroed 0, so goggles created with parity 0 provide nothing —
    /// the Rainblower is translated to the plain flamethrower — and with the server's first `ProvideTo`'s 1 they provide.
    /// </summary>
    /// <param name="parity">The goggles' parity as they enter.</param>
    /// <param name="expected">The model held.</param>
    [TestCase(1, Rainblower)]
    [TestCase(0, Flamethrower)]
    public void Build_AnItemCreatedWithParityZero_ProvidesNothing(int parity, string expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                    OwnedItemParity = parity,
                },
                Frames(3)),
            models: facts);

        Track(timeline).HeldModel.ShouldBe(expected);
    }

    /// <summary>
    /// **A player's providers are walked in his `m_Providers` order, which a remove reorders** (review 5, item 3):
    /// `AddProvider` appends (`attribute_manager.cpp:223`) and `RemoveProvider` is `FindAndFastRemove` (`:245`), the last
    /// moved into the removed one's place. Three items provide to the recorder; the first stops (owner gone, parity bumped)
    /// and then provides again: [A, B, C], then [C, B], then [C, B, A]. **And a checkpoint resumed anywhere hands the hook
    /// the same order** as the straight walk — the stepped walk equals the cold one. The instrument is the list each
    /// `vision_opt_in_flags` hook was handed; its control, the straight walk's first frame, is [A, B, C].
    /// </summary>
    [Test]
    public void Build_AProviderRemovedThenAdded_IsWalkedInTheEnginesOrderWhetherSteppedOrCold()
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel());
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                Item = Item,
                OwnerClass = 7,
                GameRules = true,
                RecorderSlot = recorder - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                ExtraItems =
                [
                    new ExtraItem(8, 7001, 0, frame => frame switch
                    {
                        0 => new ExtraItemFrame(recorder, 1),
                        1 => new ExtraItemFrame(null, 2),
                        2 => new ExtraItemFrame(recorder, 3),
                        _ => null,
                    }),
                    new ExtraItem(9, 7002, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null),
                    new ExtraItem(10, 7003, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null),
                ],
            },
            Frames(4));

        RecordingWeaponFacts straight = facts.Copy();
        _lastBuilt = DemoTimeline.Build(demo, models: straight);

        // Each packet's frame sees the providers its PREDECESSOR's `OnDataChanged`s registered (review 5, item 1); the frames
        // after it, the packet's own (review 6, item 2). **The hook runs only when the local player's cache is empty**
        // (review 9, item 6; `attribute_manager.cpp:358-385`): every provider change clears it, so the frames after a
        // registering packet hook again and the next packet's frame reads the cache.
        straight.VisionSources.ShouldBe(
            [[], [7001, 7002, 7003], [7003, 7002], [7003, 7002, 7001]],
            "packet 0's frame (nothing registered, the control), then the frames after packets 0, 1 (A fast-removed), 2 (A appended)");

        int commands = DemoTimeline.CommandCount(demo);

        for (int at = 0; at <= commands; at++)
        {
            RecordingWeaponFacts resumed = facts.Copy();
            _ = DemoTimeline.BuildThroughSnapshot(demo, at, commands, models: resumed);

            resumed.VisionSources[^1].ShouldBe([7003, 7002, 7001], $"resumed after {at}");
        }
    }

    /// <summary>
    /// **The host keeps each player's `m_Providers` on his own client entity** (D295), as the engine keeps it on his
    /// `CAttributeManager` (`attribute_manager.cpp:223`, `:245`): the same three items as above, played by the host, leave
    /// the recorder's list [A, B, C], then [C, B] (A fast-removed), then [C, B, A]. A, B and C are entities 8, 9 and 10.
    /// The control is the install: without its facts nothing provides, and the list stays empty.
    /// </summary>
    /// <param name="installed">Whether the list is handed the install's facts.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void RunFrame_AProviderRemovedThenAdded_KeepsTheEnginesOrderOnThePlayer(bool installed)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel());
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                Item = Item,
                OwnerClass = 7,
                GameRules = true,
                RecorderSlot = recorder - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                ExtraItems =
                [
                    new ExtraItem(8, 7001, 0, frame => frame switch
                    {
                        0 => new ExtraItemFrame(recorder, 1),
                        1 => new ExtraItemFrame(null, 2),
                        2 => new ExtraItemFrame(recorder, 3),
                        _ => null,
                    }),
                    new ExtraItem(9, 7002, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null),
                    new ExtraItem(10, 7003, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null),
                ],
            },
            Frames(4));
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false, facts.FactsOf) { Install = () => installed ? facts : null });
        List<int[]> seen = [];

        for (int frame = 0; frame < 20; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            if (host.Entities?.Get(recorder)?.Providers is { } providers && (seen.Count == 0 || !seen[^1].SequenceEqual(providers)))
            {
                seen.Add([.. providers]);
            }
        }

        // The player and his items enter in one packet, whose frame's `OnDataChanged`s register all three before it ends.
        // Each provider's own entity carries its item, a wearable as much as a weapon, as prediction's hooks read them.
        host.Entities!.Get(8).ShouldNotBeNull().Item.ShouldNotBeNull().DefinitionIndex.ShouldBe(7001);
        seen.ShouldBe(installed ? [[8, 9, 10], [10, 9], [10, 9, 8]] : [[]]);
    }

    /// <summary>
    /// **A full packet releases what it omits** (review 6, item 8): the engine destroys every client entity on a non-delta
    /// packet and recreates only what it lists (`iclientnetworkable.h:99-101`), and the decoder emits no `Delete` for the rest.
    /// An item providing to the recorder from packet 0 that a full packet 2 does not list is destroyed with its old parity
    /// and providee; re-entering at packet 3 with the same parity it is a NEW object — old parity 0 — so it reapplies and
    /// provides again. Kept instead, its held parity equals the wire's and it never re-registers with the recorder, whom the
    /// full packet recreated with an empty list. The control: packet 2 a delta, the item never destroyed, still providing.
    /// </summary>
    /// <param name="full">Whether packet 2 is a full packet.</param>
    /// <param name="expected">The recorder's providers at the end.</param>
    [TestCase(true, new[] { 7001 })]
    [TestCase(false, new[] { 7001 })]
    public void Build_AFullPacketOmittingAProvider_ReleasesItsProvision(bool full, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel());
        int recorder = SyntheticAnimatingProp.WatcherSlot;

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    FullPackets = full ? new HashSet<int> { 2 } : null,
                    ExtraItems =
                    [
                        new ExtraItem(8, 7001, 0, frame => frame switch
                        {
                            0 => new ExtraItemFrame(recorder, 1),
                            3 => new ExtraItemFrame(recorder, 1, Enters: true),
                            _ => null,
                        }),
                    ],
                },
                Frames(4)),
            models: facts);

        Settled(facts)[^1].Select(item => item ?? -1).ToArray().ShouldBe(expected);
    }

    /// <summary>
    /// **Definition 0 provides like any other** (review 6, item 10): the stock Bat's `m_iItemDefinitionIndex` is 0, which a
    /// delta from a zeroed baseline never states, and every `CEconEntity` registers its provision on a parity change
    /// whatever its definition. It joins the recorder's list as definition 0. The control: definition 7001, stated.
    /// </summary>
    /// <param name="item">The item's definition.</param>
    [TestCase(0)]
    [TestCase(7001)]
    public void Build_AnItemWhoseDefinitionIsUnstatedZero_StillProvides(int item)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel());
        int recorder = SyntheticAnimatingProp.WatcherSlot;

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    ExtraItems = [new ExtraItem(8, item, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null)],
                },
                Frames(2)),
            models: facts);

        Settled(facts)[^1].ShouldBe([item]);
    }

    /// <summary>
    /// **Two packets at one tick are one frame, and each entity gets ONE `OnDataChanged`** (B873 review 11, item 3):
    /// `ProcessOnDataChangedEvents` walks the frame's queue once a render (`cdll_client_int.cpp:2194`, `:2051-2067`), and an
    /// entity's stored event index keeps it to one event, so `CAttributeManager::OnDataChanged` compares the parity its one
    /// `OnPreDataChanged` saved (`attribute_manager.cpp:140-160`) with the last packet's. An item providing to the recorder
    /// goes to parity 2 with no owner in the first packet at 10 and back to parity 1 and the recorder in the second: the
    /// engine sees parity 1 against 1 and reapplies nothing, so `AddProvider` ran once. The control: the two packets at 10
    /// and 20, two frames, which take the provision away and add it again.
    /// </summary>
    /// <param name="secondTick">The second update's tick.</param>
    /// <param name="added">How many times `AddProvider` ran.</param>
    [TestCase(10, 1)]
    [TestCase(20, 2)]
    public void Build_TwoPacketsAtOneTick_RunOneOnDataChangedPerEntity(int secondTick, int added)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel());
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        int[] ticks = [0, 10, secondTick];

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    ExtraItems =
                    [
                        new ExtraItem(8, VisionItem, 0, frame => frame switch
                        {
                            0 => new ExtraItemFrame(recorder, 1),
                            1 => new ExtraItemFrame(null, 2),
                            2 => new ExtraItemFrame(recorder, 1),
                            _ => null,
                        }),
                    ],
                },
                [.. Frames(3).Select((frame, at) => frame with { Tick = ticks[at] })]),
            models: facts);

        timeline.ProvisionsRegistered.ShouldBe(added);
    }

    /// <summary>
    /// **A jump draws what the playthrough draws** (D270, above Valve; B876): a respawn's item enters with parity 1 at 20,
    /// registering Pyrovision in its `OnDataChanged`, and the recorder goes to spectator at 40. A jump to 40 renders every
    /// tick before it once, as a playing frame that had read through 30 does: Pyrovision. TF2's skip read the whole loop in
    /// one render, over the providers before it — no Pyrovision (B873 review 11, item 3; superseded, its case with it).
    /// </summary>
    /// <param name="frameRead">The tick the frame drawing 40 had read through; negative infinity for a jump.</param>
    /// <param name="vision">The vision flags drawn.</param>
    [TestCase(double.NegativeInfinity, VisionModels.PyroFlag)]
    [TestCase(30d, VisionModels.PyroFlag)]
    public void Build_AJumpOverARespawnsProvider_DrawsWhatPlayingDraws(double frameRead, int vision)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int> { ["m_iTeamNum"] = 2 },
                        4 => new Dictionary<string, int> { ["m_iTeamNum"] = 1 },
                        _ => null,
                    },
                    ExtraItems = [new ExtraItem(8, VisionItem, 2, frame => frame == 2 ? new ExtraItemFrame(recorder, 1) : null)],
                },
                Frames(5)),
            models: facts);

        LocalVisionFlags drawn = Rendered(timeline, frameRead, 40d);

        (drawn.Vision, drawn.Spectator).ShouldBe((vision, true));
    }

    /// <summary>
    /// **A frame start stays reachable until the NEXT one is out of a host frame's reach** (B873 review 12, items 2-3): an
    /// item registers Pyrovision for the recorder at packet 1, takes it away (parity 2, no owner) at packet 705, and the
    /// recorder turns spectator at 707. A frame that had read through packet 700 and draws 707 read 705 and 707 in one
    /// computation (`cdll_client_int.cpp:2151`, `:2194`): 707's state over the providers before 705 — Pyrovision. Keyed on
    /// the start's own command (1, further back than a host frame's 693), the start was pruned and the frame drew 0. The
    /// control: a frame that had read through 705 draws 0. **And a host frame reads up to seven loops** (`Host_FilterTime`'s 0.1 s at 0.015 s a
    /// tick, `_Host_RunFrame`'s remainder): the item taken away at 5 and the recorder spectator at 300, a frame that had
    /// read through 20 and draws 3000 read 298 packets at once — Pyrovision; a 99-command window pruned the start before
    /// 5 and drew 0.
    /// </summary>
    /// <param name="offFrame">The packet whose update takes the provision away.</param>
    /// <param name="spectatorFrame">The packet that makes the recorder a spectator, the one drawn.</param>
    /// <param name="frameRead">The tick the frame drawing it had read through.</param>
    /// <param name="vision">The vision flags drawn.</param>
    [TestCase(705, 707, 7000d, VisionModels.PyroFlag)]
    [TestCase(705, 707, 7050d, 0)]
    [TestCase(5, 300, 20d, VisionModels.PyroFlag)]
    public void Build_AFrameStartFarBehindTheNextOne_IsKeptWhileTheNextIsInReach(int offFrame, int spectatorFrame, double frameRead, int vision)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int> { ["m_iTeamNum"] = 2 },
                        _ when frame == spectatorFrame => new Dictionary<string, int> { ["m_iTeamNum"] = 1 },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, VisionItem, 1, frame => frame switch
                        {
                            1 => new ExtraItemFrame(recorder, 1),
                            _ when frame == offFrame => new ExtraItemFrame(null, 2),
                            _ => null,
                        }),
                    ],
                },
                Frames(spectatorFrame + 3)),
            models: facts);

        LocalVisionFlags drawn = Rendered(timeline, frameRead, spectatorFrame * 10d);

        (drawn.Vision, drawn.Spectator).ShouldBe((vision, true));
    }

    /// <summary>
    /// **A frame renders before the next command is read** (B873 review 12, item 4, Gemini): `CDemoPlayer::ReadPacket`
    /// (engine.dll `0x1800741e0`) is called once per command, and the render that runs a tick's `OnDataChanged`s
    /// (`cdll_client_int.cpp:2194`) comes before the call that reads a later tick. So a frame start's command and the read
    /// count a frame computes at are both those of the frame's own last command. The provision goes at packet 10 and the
    /// recorder turns spectator at 703, 693 commands later — the most a host frame reads at 0.015 s, so a frame that had
    /// read through 95 still reaches the start before 10: Pyrovision. Counting the read after the next command (an
    /// entity-less packet one tick after 703) put 703's computation 694 behind and pruned that start: 0. Controls: the same
    /// without the empty packet; a frame that had read through 105, after the provision went: 0.
    /// </summary>
    /// <param name="emptyPacket">Whether an entity-less packet follows packet 703.</param>
    /// <param name="frameRead">The tick the frame drawing 703 had read through.</param>
    /// <param name="vision">The vision flags drawn.</param>
    [TestCase(true, 95d, VisionModels.PyroFlag)]
    [TestCase(false, 95d, VisionModels.PyroFlag)]
    [TestCase(true, 105d, 0)]
    public void Build_AnEntitylessPacketAfterTheFrame_DoesNotCountIntoItsFrameStartWindow(bool emptyPacket, double frameRead, int vision)
    {
        const int OffFrame = 10;
        const int SpectatorFrame = 703;
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    EmptyPacketAfter = emptyPacket ? new HashSet<int> { SpectatorFrame } : null,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int> { ["m_iTeamNum"] = 2 },
                        SpectatorFrame => new Dictionary<string, int> { ["m_iTeamNum"] = 1 },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, VisionItem, 1, frame => frame switch
                        {
                            1 => new ExtraItemFrame(recorder, 1),
                            OffFrame => new ExtraItemFrame(null, 2),
                            _ => null,
                        }),
                    ],
                },
                Frames(SpectatorFrame + 3)),
            models: facts);

        LocalVisionFlags drawn = Rendered(timeline, frameRead, SpectatorFrame * 10d);

        (drawn.Vision, drawn.Spectator).ShouldBe((vision, true));
    }

    /// <summary>
    /// **A `provide_on_active` weapon reapplies on the client's own state change, whatever its parity** (review 6, item 9):
    /// `C_TFPlayer::OnDataChanged` runs `UpdateClientData()` when `m_hActiveWeapon` changes (`c_tf_player.cpp:4842-4866`),
    /// which gives each of `m_hMyWeapons` its client state and calls `OnActiveStateChanged` on a change
    /// (`basecombatweapon_shared.cpp:1064-1094`) — and that calls `ReapplyProvision()` for `provide_on_active` 1
    /// (`tf_weaponbase.cpp:1368-1378`). The recorder switches to the weapon at packet 1 with no parity bump and no `m_iState`
    /// on the wire: it provides from then. Controls: no switch, where it stays holstered and provides nothing; and the
    /// switch to a weapon without the attribute, which never stopped providing.
    /// </summary>
    /// <param name="switches">Whether the recorder makes item 8 active at packet 1.</param>
    /// <param name="providesOnActive">Whether item 8's `provide_on_active` is 1.</param>
    /// <param name="expected">The recorder's providers at the end.</param>
    [TestCase(true, true, new[] { 7002, 7001 })]
    [TestCase(false, true, new[] { 7002 })]
    [TestCase(true, false, new[] { 7001, 7002 })]
    public void Build_AnActiveWeaponSwitch_ReappliesAProvideOnActiveWeapon(bool switches, bool providesOnActive, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel())
        {
            ProvidesOnActive = providesOnActive ? new HashSet<int> { 7001 } : new HashSet<int>(),
        };
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        const int Holstered = 1;

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int>
                        {
                            ["m_iTeamNum"] = 2,
                            ["m_hMyWeapons.000"] = (1 << 11) | 8,
                            ["m_hMyWeapons.001"] = (1 << 11) | 9,
                            ["m_hActiveWeapon"] = (1 << 11) | 9,
                        },
                        1 when switches => new Dictionary<string, int> { ["m_hActiveWeapon"] = (1 << 11) | 8 },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, 7001, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1, State: Holstered) : null),
                        new ExtraItem(9, 7002, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null),
                    ],
                },
                Frames(3)),
            models: facts);

        Settled(facts)[^1].Select(item => item ?? -1).ToArray().ShouldBe(expected);
    }

    /// <summary>
    /// **A PVS re-entry that omits `m_iState` keeps the client's own state** (B873 review 7, S1; B895): `RecvTable_Decode`
    /// writes only what the buffer names, so the `WEAPON_IS_ACTIVE` that `UpdateClientData` set at the switch stands, and a
    /// parity bump in the re-entry reapplies with the weapon still active — it keeps providing. Review 6 dropped the
    /// client's state on every `Enter`, read the wire's holstered state, and stopped. The control: the re-entry states
    /// `m_iState` holstered, which replaces it.
    /// </summary>
    /// <param name="statesHolstered">Whether the re-entry carries `m_iState` holstered.</param>
    /// <param name="expected">The recorder's providers at the end.</param>
    [TestCase(false, new[] { 7002, 7001 })]
    [TestCase(true, new[] { 7002 })]
    public void Build_AReentryOmittingTheWeaponState_KeepsTheClientsState(bool statesHolstered, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { ProvidesOnActive = new HashSet<int> { 7001 } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        const int Holstered = 1;

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int>
                        {
                            ["m_iTeamNum"] = 2,
                            ["m_hMyWeapons.000"] = (1 << 11) | 8,
                            ["m_hMyWeapons.001"] = (1 << 11) | 9,
                            ["m_hActiveWeapon"] = (1 << 11) | 9,
                        },
                        1 => new Dictionary<string, int> { ["m_hActiveWeapon"] = (1 << 11) | 8 },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, 7001, 0, frame => frame switch
                        {
                            0 => new ExtraItemFrame(recorder, 1, State: Holstered, WeaponOwner: true),
                            2 => new ExtraItemFrame(recorder, 2, State: statesHolstered ? Holstered : null, Enters: true, WeaponOwner: true),
                            _ => null,
                        }),
                        new ExtraItem(9, 7002, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null),
                    ],
                },
                Frames(3)),
            models: facts);

        Settled(facts)[^1].Select(item => item ?? -1).ToArray().ShouldBe(expected);
    }

    /// <summary>
    /// **`m_hOldActiveWeapon` is a handle** (B873 review 7, S2; `c_tf_player.cpp:4842-4866`): a weapon deleted and a new
    /// object made in its slot and made active is a different handle, so `UpdateClientData` runs and the new
    /// `provide_on_active` weapon, holstered on the wire, takes `WEAPON_IS_ACTIVE` and provides. Review 6 compared slots and
    /// saw no change. The control: the remade object with the same serial — the same handle — which the engine does not
    /// see change either, so it stays holstered and provides nothing.
    /// </summary>
    /// <param name="serial">The remade weapon's serial; the first was 1.</param>
    /// <param name="expected">The recorder's providers at the end.</param>
    [TestCase(2, new[] { 7001 })]
    [TestCase(1, new int[0])]
    public void Build_ANewWeaponInTheOldActivesSlot_IsAnActiveWeaponChange(int serial, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { ProvidesOnActive = new HashSet<int> { 7001 } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        const int Holstered = 1;

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int>
                        {
                            ["m_iTeamNum"] = 2,
                            ["m_hMyWeapons.000"] = (1 << 11) | 8,
                            ["m_hActiveWeapon"] = (1 << 11) | 8,
                        },
                        2 => new Dictionary<string, int>
                        {
                            ["m_hMyWeapons.000"] = (serial << 11) | 8,
                            ["m_hActiveWeapon"] = (serial << 11) | 8,
                        },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, 7001, 0, frame => frame switch
                        {
                            0 => new ExtraItemFrame(recorder, 1, State: Holstered),
                            1 => new ExtraItemFrame(null, 1, Deleted: true),
                            2 => new ExtraItemFrame(recorder, 1, State: Holstered, Enters: true, Serial: serial),
                            _ => null,
                        }),
                    ],
                },
                Frames(3)),
            models: facts);

        Settled(facts)[^1].Select(item => item ?? -1).ToArray().ShouldBe(expected);
    }

    /// <summary>
    /// **A gone old active weapon reads NULL** (B873 review 8, item 6; `c_tf_player.cpp:4843-4846`): the engine compares
    /// `m_hOldActiveWeapon.Get()` with `m_hActiveWeapon.Get()`, so once the old weapon is deleted and the player holds
    /// nothing, both are NULL and `UpdateClientData` does not run — the new `provide_on_active` weapon, active on the wire,
    /// keeps providing. Review 7 compared the stored handle and saw a change, holstered it, and stopped. The control: the
    /// old weapon (7002, a plain provider) still exists, so its pointer is not NULL — a change, and the new weapon is
    /// holstered and stops; the old one still provides.
    /// </summary>
    /// <param name="oldDeleted">Whether the old active weapon is deleted before the player's update.</param>
    /// <param name="expected">The recorder's providers at the end.</param>
    [TestCase(true, new[] { 7001 })]
    [TestCase(false, new[] { 7002 })]
    public void Build_TheOldActiveGoneThenNoActive_RunsNoUpdateClientData(bool oldDeleted, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { ProvidesOnActive = new HashSet<int> { 7001 } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        const int Active = 2;

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int>
                        {
                            ["m_iTeamNum"] = 2,
                            ["m_hMyWeapons.000"] = (1 << 11) | 8,
                            ["m_hActiveWeapon"] = (1 << 11) | 8,
                        },
                        2 => new Dictionary<string, int>
                        {
                            ["m_hMyWeapons.000"] = (1 << 11) | 9,
                            ["m_hActiveWeapon"] = InvalidHandle,
                        },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, 7002, 0, frame => frame switch
                        {
                            0 => new ExtraItemFrame(recorder, 1, WeaponOwner: true),
                            1 when oldDeleted => new ExtraItemFrame(null, 1, Deleted: true),
                            _ => null,
                        }),
                        new ExtraItem(9, 7001, 1, frame => frame == 1 ? new ExtraItemFrame(recorder, 1, State: Active, WeaponOwner: true) : null),
                    ],
                },
                Frames(3)),
            models: facts);

        Settled(facts)[^1].Select(item => item ?? -1).ToArray().ShouldBe(expected);
    }

    /// <summary>
    /// **The old active weapon's release and the new one's arrival in one packet** (B873 review 14, item 7; review 13b, item 3;
    /// `c_tf_player.cpp:4843-4866`): the player's `OnDataChanged` runs after the whole packet is read, when the deleted old
    /// weapon's handle reads NULL and the arrived one resolves — a change, so `UpdateClientData` makes the new
    /// `provide_on_active` weapon (holstered on the wire) active and it provides. The control: `m_hActiveWeapon` still names
    /// the deleted weapon, NULL against NULL, no `UpdateClientData`, and the new one stays holstered.
    /// </summary>
    /// <param name="switched">Whether the packet makes the arriving weapon active.</param>
    /// <param name="expected">The recorder's providers at the end.</param>
    [TestCase(true, new[] { 7001 })]
    [TestCase(false, new int[0])]
    public void Build_TheOldActiveReleasedAndTheNewArrivingInOnePacket_RunsUpdateClientData(bool switched, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { ProvidesOnActive = new HashSet<int> { 7001 } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        const int Holstered = 1;

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int>
                        {
                            ["m_iTeamNum"] = 2,
                            ["m_hMyWeapons.000"] = (1 << 11) | 8,
                            ["m_hActiveWeapon"] = (1 << 11) | 8,
                        },
                        1 => new Dictionary<string, int>
                        {
                            ["m_hMyWeapons.000"] = (1 << 11) | 9,
                            ["m_hActiveWeapon"] = (1 << 11) | (switched ? 9 : 8),
                        },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, 7002, 0, frame => frame switch
                        {
                            0 => new ExtraItemFrame(recorder, 1, WeaponOwner: true),
                            1 => new ExtraItemFrame(null, 1, Deleted: true),
                            _ => null,
                        }),
                        new ExtraItem(9, 7001, 1, frame => frame == 1 ? new ExtraItemFrame(recorder, 1, State: Holstered, WeaponOwner: true) : null),
                    ],
                },
                Frames(3)),
            models: facts);

        Settled(facts)[^1].Select(item => item ?? -1).ToArray().ShouldBe(expected);
    }

    /// <summary>
    /// **A player in the packet runs `OnDataChanged` whatever changed** (B873 review 13b, item 3; `c_tf_player.cpp:4843-4866`):
    /// the recorder's `m_hActiveWeapon` names item 8 at packet 0, before item 8 exists, so the block compares NULL with
    /// NULL. Item 8 (`provide_on_active`, Pyrovision, holstered on the wire) arrives at packet 1, where the recorder is sent
    /// with nothing the vision facts hold (`m_iClass` restated): his `OnDataChanged` now resolves the handle, runs
    /// `UpdateClientData()`, item 8 goes active and provides, and the playback's next render draws Pyro. Sent at packet 2
    /// instead, the same at that packet. The control: the recorder never sent again — no `OnDataChanged`, no
    /// `UpdateClientData`, 0.
    /// </summary>
    /// <param name="restatedAt">The packet the recorder is sent in again, or null for none.</param>
    /// <param name="expected">The vision flags the playback draws at the end.</param>
    [TestCase(1, VisionModels.PyroFlag)]
    [TestCase(2, VisionModels.PyroFlag)]
    [TestCase(null, 0)]
    public void Frame_AnUnchangedPlayerInTheActiveWeaponsArrivingPacket_RunsUpdateClientData(int? restatedAt, int expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel())
        {
            ProvidesOnActive = new HashSet<int> { 7001 },
            Pyrovision = new HashSet<int> { 7001 },
        };
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        const int Holstered = 1;

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int>
                        {
                            ["m_iTeamNum"] = 2,
                            ["m_hMyWeapons.000"] = (1 << 11) | 8,
                            ["m_hActiveWeapon"] = (1 << 11) | 8,
                        },
                        _ when frame == restatedAt => new Dictionary<string, int> { ["m_iClass"] = 7 },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, 7001, 1, frame => frame == 1 ? new ExtraItemFrame(recorder, 1, State: Holstered, WeaponOwner: true) : null),
                    ],
                },
                Frames(3)),
            models: facts);

        LocalVisionHistory history = timeline.LocalVision;
        ConVarPlayback playback = new();
        double read = double.NegativeInfinity;

        // One frame per command, then one more: a render's `OnDataChanged`s run when the next frame begins.
        for (int reads = 1; reads <= history.Reads + 1; reads++)
        {
            double tick = history.TickOfRead(reads) + (reads > history.Reads ? 0.5d : 0d);
            playback.Renders.Frame(history, read, tick);
            read = tick;
        }

        playback.Renders.Frame(history, read, read).Vision.ShouldBe(expected);
    }

    /// <summary>`INVALID_NETWORKED_EHANDLE_VALUE`: every bit of the 21 networked (`NUM_NETWORKED_EHANDLE_BITS`).</summary>
    private const int InvalidHandle = (1 << 21) - 1;

    /// <summary>
    /// **What `ReapplyProvision` and a release do** (review 5, item 3), the recorder's `vision_opt_in_flags` hook handed
    /// the list: a disguise weapon never provides (`tf_weaponbase.cpp:5710-5717`); a `provide_on_active` weapon provides only
    /// while `WEAPON_IS_ACTIVE` (`:5719-5734`); a deleted item's provision goes with it (`CEconEntity::UpdateOnRemove`,
    /// `econ_entity.cpp:274-280`), so the new object later made in its slot — owning nothing, with the old one's parity —
    /// is not walked as though it provided. Each has its control.
    /// </summary>
    /// <param name="scenario">Which case.</param>
    /// <param name="listed">Whether the item is in the recorder's last hook.</param>
    [TestCase("plain", true)]
    [TestCase("disguise weapon", false)]
    [TestCase("provide on active, active", true)]
    [TestCase("provide on active, holstered", false)]
    [TestCase("deleted and remade in its slot", false)]
    public void Build_AnItemsProvision_IsReappliedAndReleasedAsTheEngineDoes(string scenario, bool listed)
    {
        ArgumentNullException.ThrowIfNull(scenario);

        const int Goggles = 7001;
        int recorder = SyntheticAnimatingProp.WatcherSlot;
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel())
        {
            ProvidesOnActive = scenario.StartsWith("provide on active", StringComparison.Ordinal) ? new HashSet<int> { Goggles } : new HashSet<int>(),
        };

        Func<int, ExtraItemFrame?> frames = scenario switch
        {
            "disguise weapon" => frame => frame == 0 ? new ExtraItemFrame(recorder, 1, DisguiseWeapon: true) : null,
            "provide on active, active" => frame => frame == 0 ? new ExtraItemFrame(recorder, 1, State: 2) : null,
            "provide on active, holstered" => frame => frame == 0 ? new ExtraItemFrame(recorder, 1, State: 1) : null,
            "deleted and remade in its slot" => frame => frame switch
            {
                0 => new ExtraItemFrame(recorder, 1),
                1 => new ExtraItemFrame(null, 0, Deleted: true),

                // Parity 1 again: the NEW object's old value is 0, so it reapplies — to no owner — and nothing stale of the
                // old object's can survive by the parities happening to match.
                2 => new ExtraItemFrame(null, 1, Enters: true),
                _ => null,
            },
            _ => frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null,
        };

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    ExtraItems = [new ExtraItem(8, Goggles, 0, frames)],
                },
                Frames(4)),
            models: facts);

        Settled(facts)[^1].Contains(Goggles).ShouldBe(listed);
    }

    /// <summary>
    /// **A same-object PVS re-entry keeps the client's fields its baseline and wire do not name** (review 5, item 7; B880:
    /// `CL_CopyNewEntity` keeps the object and `RecvTable_Decode` writes only what its buffer names). A weapon watched in
    /// eye states sequence 7, leaves and re-enters naming no sequence: with no class baseline for it, the client keeps 7;
    /// with a baseline of 5, the re-entry receives 5. Review 4 took ANY `Enter` as receiving every field and read 0.
    /// </summary>
    /// <param name="baseline">The class baseline's `m_nSequence`, or null for none.</param>
    /// <param name="expected">The sequence drawn at 23.</param>
    [TestCase(null, 7)]
    [TestCase(5, 5)]
    public void At_AReentryNamingNoSequence_KeepsTheClientsSequence(int? baseline, int expected)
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
                    SequenceFrames = [7, null, null],
                    Baseline = baseline is { } stated ? new Dictionary<string, int> { ["m_nSequence"] = stated } : null,
                    Kinds = [EntityUpdateType.Enter, EntityUpdateType.Leave, EntityUpdateType.Enter],
                    WatcherFrames = frame => frame == 0
                        ? new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.InEye, ["m_hObserverTarget"] = OwnerHandle }
                        : null,
                },
                Frames(3)),
            models: Facts());

        Track(timeline).At(23d)!.Value.Sequence.ShouldBe(expected);
    }

    /// <summary>
    /// **A builder's re-entry naming no `m_iViewModelIndex` keeps its creation override** (review 5, item 7): neither its
    /// baseline nor its wire names the field, so the client's value — `C_TFWeaponBuilder::PostDataUpdate`'s — stands. The
    /// control is a baseline naming it, which the re-entry receives.
    /// </summary>
    /// <param name="baselineNamesIt">Whether the class baseline states `m_iViewModelIndex` 1.</param>
    /// <param name="expected">The model held after the re-entry.</param>
    [TestCase(false, DisguiseModel)]
    [TestCase(true, WireModel)]
    public void Build_ABuilderReenteringWithNoViewModelNamed_KeepsItsOverride(bool baselineNamesIt, string expected)
    {
        RecordingWeaponFacts facts = Facts().Building(DisguiseModel);

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.BuilderClass,
                    Item = Item,
                    OwnerClass = 9,
                    OwnerObserverMode = ObserverModes.None,
                    RecorderSlot = SyntheticAnimatingProp.OwnerSlot - 1,
                    ViewModelIndexFrames = [null, null, null],
                    Baseline = baselineNamesIt ? new Dictionary<string, int> { ["m_iViewModelIndex"] = 1 } : null,
                    Kinds = [EntityUpdateType.Enter, EntityUpdateType.Leave, EntityUpdateType.Enter],
                },
                Frames(3)),
            models: facts);

        Track(timeline).HeldModel.ShouldBe(expected);
    }

    /// <summary>
    /// **`ValidateModelIndex` applies `m_nModelIndexOverrides` to every entity** (`c_baseentity.cpp:2494-2532`; review 5,
    /// item 5): a prop's `VISION_MODE_NONE` override replaces its `m_nModelIndex` whatever the flags; its `PYRO` one while the
    /// local player's flags hold Pyrovision; its `HALLOWEEN` one while they hold the holiday's bit — read with the flags the
    /// frame before computed, so from packet 1. The controls: no override, and a Pyro override with no Pyrovision.
    /// </summary>
    /// <param name="overrides">`m_nModelIndexOverrides` by mode, as precache indices into the fixture's table.</param>
    /// <param name="pyrovision">Whether the recorder carries Pyrovision goggles.</param>
    /// <param name="holiday">Whether the holiday is active.</param>
    /// <param name="expected">The prop's model at the end.</param>
    [TestCase(new[] { 0, 0, 0, 0 }, false, false, WireModel)]
    [TestCase(new[] { 2, 0, 0, 0 }, false, false, ItemModel)]
    [TestCase(new[] { 0, 3, 0, 0 }, true, false, BubbleWand)]
    [TestCase(new[] { 0, 3, 0, 0 }, false, false, WireModel)]
    [TestCase(new[] { 2, 3, 4, 0 }, true, true, Guitar)]
    [TestCase(new[] { 2, 3, 4, 0 }, false, false, ItemModel)]
    public void Build_AnEntitysModelIndexOverrides_AreTheModelByTheLocalVisionFlags(
        int[] overrides, bool pyrovision, bool holiday, string expected)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel())
        {
            Pyrovision = pyrovision ? new HashSet<int> { VisionItem } : new HashSet<int>(),
            Holiday = holiday,
        };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.DynamicPropClass,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                    Overrides = _ => overrides,
                },
                [.. Enumerable.Range(0, 3).Select(frame => (frame * 10, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null))]),
            models: facts);

        Track(timeline).ModelPath.ShouldBe(expected);
    }

    /// <summary>
    /// **`ValidateModelIndex` runs at every DRAW, with that frame's flags** (review 6, item 2): `C_BaseAnimating::DrawModel`
    /// validates before drawing (`c_baseanimating.cpp:3194-3196`). A pickup created in packet 0 and never updated takes its
    /// Pyro override from the first frame after the packet, whose flags hold the goggles this packet's `OnDataChanged`
    /// registered — though the update's own validation, in its `PostDataUpdate`, read the flags before them and set the
    /// wire's model. And the watcher turning `tf_spectate_pyrovision` on swaps it with no update at all. Controls: no
    /// goggles and the cvar off; a recorder on a playing team, whom the cvar does not reach.
    /// </summary>
    /// <param name="goggles">Whether the recorder carries Pyrovision goggles, registered in packet 0.</param>
    /// <param name="team">The recorder's team: 1 a spectator, 2 a player.</param>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision` at the draw.</param>
    /// <param name="drawn">The model drawn at packet 0's tick.</param>
    [TestCase(true, 2, false, BubbleWand)]
    [TestCase(false, 2, false, WireModel)]
    [TestCase(false, 1, true, BubbleWand)]
    [TestCase(false, 1, false, WireModel)]
    [TestCase(false, 2, true, WireModel)]
    public void Draw_APickupCreatedAndNeverUpdated_TakesTheFramesPyroOverride(
        bool goggles, int team, bool spectatePyrovision, string drawn)
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel())
        {
            Pyrovision = goggles ? new HashSet<int> { VisionItem } : new HashSet<int>(),
        };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.DynamicPropClass,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = team } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                    Overrides = _ => [0, 3, 0, 0],
                },
                (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: facts);

        ScenePropTrack track = Track(timeline);

        track.ShouldSatisfyAllConditions(
            () => track.HeldModel.ShouldBe(WireModel, "the update validated with the flags of the frame before it"),
            () => Drawn(timeline, track, 0d, spectatePyrovision).ShouldBe(drawn));
    }

    /// <summary>
    /// **A wearable and an ammo pack draw their CREATION model translated by the frame's weapon flags** (review 6, item 4):
    /// `CTFWearable::ValidateModelIndex` and `C_TFAmmoPack::ValidateModelIndex` set `m_nModelIndex = GetWorldModelIndex()`
    /// before the base (`tf_item_wearable.cpp:510-516`, `c_tf_ammo_pack.cpp:112-118`), and that is
    /// `TranslateEffectForVisionFilter( "weapons", … )` of `m_nWorldModelIndex` — the model the creating `OnDataChanged` left
    /// (`tf_item_wearable.cpp:796-806`, `c_tf_ammo_pack.cpp:59-91`). So a dropped Rainblower's pack is the plain flamethrower
    /// to a watcher without Pyrovision, from its first draw, and the Demoman's bombs are the Pyroland bottle to one with it.
    /// The creating update's own validation is untranslated (`m_nWorldModelIndex` is 0 in its `PostDataUpdate`). Controls:
    /// the other vision for each, and a `CDynamicProp` of the same model, which has no such override.
    /// </summary>
    /// <param name="className">The entity's class.</param>
    /// <param name="model">The model it is created with.</param>
    /// <param name="goggles">Whether the recorder carries Pyrovision goggles.</param>
    /// <param name="drawn">The model drawn at its creation's tick.</param>
    [TestCase(SyntheticAnimatingProp.AmmoPackClass, Rainblower, false, Flamethrower)]
    [TestCase(SyntheticAnimatingProp.AmmoPackClass, Rainblower, true, Rainblower)]
    [TestCase(SyntheticAnimatingProp.WearableClass, DemoBombs, true, DemoBottle)]
    [TestCase(SyntheticAnimatingProp.WearableClass, DemoBombs, false, DemoBombs)]
    [TestCase(SyntheticAnimatingProp.DynamicPropClass, Rainblower, false, Rainblower)]
    public void Draw_AWearableOrAmmoPack_IsItsCreationModelTranslatedByTheFrame(
        string className, string model, bool goggles, string drawn)
    {
        string[] models = [.. Models, DemoBombs, DemoBottle];
        RecordingWeaponFacts facts = new(ItemModel, models.Where(name => name.Length > 0).ToDictionary(
            name => name, _ => new ModelFacts([false, false], StaticProp: false, SequenceLoops: null), StringComparer.Ordinal))
        {
            Pyrovision = goggles ? new HashSet<int> { VisionItem } : new HashSet<int>(),
        };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                models,
                new TfWeaponSpec
                {
                    ClassName = className,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                },
                (0, Array.IndexOf(models, model), new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: facts);

        ScenePropTrack track = Track(timeline);

        track.ShouldSatisfyAllConditions(
            () => track.HeldModel.ShouldBe(model, "the creating update validates untranslated"),
            () => Drawn(timeline, track, 0d, spectatePyrovision: false).ShouldBe(drawn));
    }

    /// <summary>
    /// **A weapon translated in the packet that registers its provider keeps the receiving frame's flags until its next
    /// update** (B873 review 7, item 1; `cdll_client_int.cpp:2151`, `:2194`): goggles and the owner's Rainblower enter in one
    /// packet, so the Rainblower's `OnDataChanged` translates with flags computed before the goggles' `OnDataChanged`
    /// registered them — the plain flamethrower — and keeps it until its next update. A full packet at 1 recreates both,
    /// so the same again. Review 6 read the history's record at the update's tick, which the frames after had overwritten
    /// with the goggles', and drew the Rainblower from the first packet.
    /// </summary>
    /// <param name="fullAt1">Whether packet 1 is a full packet.</param>
    /// <param name="expected">The model drawn after each packet.</param>
    [TestCase(false, new[] { Flamethrower, Rainblower, Rainblower })]
    [TestCase(true, new[] { Flamethrower, Flamethrower, Rainblower })]
    public void Build_GogglesAndARainblowerEnteringInOnePacket_DrawThePlainModelUntilTheNextUpdate(bool fullAt1, string[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                Item = Item,
                OwnerClass = 7,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                FullPackets = fullAt1 ? new HashSet<int> { 1 } : null,
            },
            Frames(3));

        ModelsByTick(demo, facts).ShouldBe(expected);
    }

    /// <summary>
    /// **The fallback is the wire's `m_nModelIndex`, not the validated pointer** (B873 review 7, item 9b;
    /// `c_baseentity.cpp:2494-2532`): an override sets the pointer only, so a pickup validated under Pyro at its update
    /// draws its wire model once the flags lose Pyro. Review 6 fell back to the stamp's model, the Pyro one. The stamp's
    /// own model is the precondition: the update did validate under Pyro.
    /// </summary>
    [Test]
    public void Resolve_APickupValidatedUnderPyro_FallsBackToTheWireWhenTheFlagGoes()
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.DynamicPropClass,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                    Overrides = _ => [0, 3, 0, 0],
                },
                (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
                (10, 1, new[] { 0.6f, 0.5f }, (float?)null, (int?)null)),
            models: facts);

        ScenePropFacts stamp = Track(timeline).FactsAt(10d);

        stamp.ShouldSatisfyAllConditions(
            () => stamp.ModelPath.ShouldBe(BubbleWand, "the update at 10 validated under Pyro"),
            () => stamp.Vision.ShouldNotBeNull().Resolve(stamp.ModelPath, 0, 0).ShouldBe(WireModel));
    }

    /// <summary>
    /// **A non-weapon whose wire `m_nModelIndex` names no precached model falls back to the NULL model** (B873 review 8,
    /// item 3; `SetModelByIndex( m_nModelIndex )`, `c_baseentity.cpp:2494-2532`): the wire is carried as "" — distinct from
    /// a TF weapon's null, whose `m_nModelIndex` is the model the scene holds — so the draw without Pyro is nothing, not the
    /// update's validated Pyro pointer. The precondition: the update did validate under Pyro.
    /// </summary>
    [Test]
    public void Resolve_APickupWithAnUnprecachedWireValidatedUnderPyro_FallsBackToTheNullModel()
    {
        RecordingWeaponFacts facts = new(ItemModel, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.DynamicPropClass,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                    Overrides = _ => [0, 3, 0, 0],
                },
                (0, UnprecachedModelIndex, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
                (10, UnprecachedModelIndex, new[] { 0.6f, 0.5f }, (float?)null, (int?)null)),
            models: facts);

        ScenePropFacts stamp = Track(timeline).FactsAt(10d);

        stamp.ShouldSatisfyAllConditions(
            () => stamp.ModelPath.ShouldBe(BubbleWand, "the update at 10 validated under Pyro"),
            () => stamp.Vision.ShouldNotBeNull().Wire.ShouldBe(string.Empty),
            () => stamp.Vision.ShouldNotBeNull().Resolve(stamp.ModelPath, 0, 0).ShouldBe(string.Empty));
    }

    /// <summary>A model index past the fixture's precache: `modelinfo` has no model for it.</summary>
    private const int UnprecachedModelIndex = 40;

    /// <summary>
    /// **A wearable draws its creation model even when the wire's `m_nModelIndex` changes later with no translation row**
    /// (B873 review 7, item 9d; `tf_item_wearable.cpp:453-516`): `ValidateModelIndex` sets `m_nModelIndex =
    /// GetWorldModelIndex()`, which returns `m_nWorldModelIndex` itself — the creation model. The control: a `CDynamicProp`,
    /// whose base validation draws the wire's new model.
    /// </summary>
    /// <param name="className">The entity's class.</param>
    /// <param name="drawn">The model drawn after the wire changes.</param>
    [TestCase(SyntheticAnimatingProp.WearableClass, WireModel)]
    [TestCase(SyntheticAnimatingProp.DynamicPropClass, ItemModel)]
    public void Draw_ARowlessWearableWhoseWireChanges_IsItsCreationModel(string className, string drawn)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec { ClassName = className, GameRules = true },
                (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
                (10, 2, new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: Facts());

        Drawn(timeline, Track(timeline), 10d, spectatePyrovision: false).ShouldBe(drawn);
    }

    /// <summary>
    /// **`m_nWorldModelIndex` belongs to the client object, from its creating update** (B873 review 7, item 7): kept by
    /// slot and serial in the weapons' client state, not on a track a creating update with no parent or origin never
    /// reaches. The control: a new serial in the slot is a new object with nothing kept.
    /// </summary>
    /// <param name="serial">The later update's serial.</param>
    /// <param name="expected">The creation model it reads.</param>
    [TestCase(7, WireModel)]
    [TestCase(8, null)]
    public void CreationModel_TheCreatingUpdatesModel_IsKeptForTheObject(int serial, string? expected)
    {
        TfWeaponModels models = new();
        _ = models.CreationModel(new EntityState(5, 1, 7, "CTFWearable") { JustCreated = true }, WireModel);

        models.CreationModel(new EntityState(5, 1, serial, "CTFWearable"), ItemModel).ShouldBe(expected);
    }

    /// <summary>
    /// **Only a wearable has the parachute branch** (B873 review 7, item 7): `CTFWearable::GetWorldModelIndex` checks the
    /// pack's two models against its owner's condition (`tf_item_wearable.cpp:476-495`); `C_TFAmmoPack::GetWorldModelIndex`
    /// has no such branch (`c_tf_ammo_pack.cpp:94-111`). An ammo pack created with the closed pack's model, owned by a
    /// player, has no parachute owner; the wearable control does.
    /// </summary>
    /// <param name="className">The entity's class.</param>
    /// <param name="parachute">Whether its choices carry a parachute owner.</param>
    [TestCase(SyntheticAnimatingProp.WearableClass, true)]
    [TestCase(SyntheticAnimatingProp.AmmoPackClass, false)]
    public void VisionOf_AClosedPackModel_IsAParachuteOnlyOnAWearable(string className, bool parachute)
    {
        const string Closed = "models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack.mdl";
        string[] models = [.. Models, Closed];
        RecordingWeaponFacts facts = new(ItemModel, models.Where(name => name.Length > 0).ToDictionary(
            name => name, _ => new ModelFacts([false, false], StaticProp: false, SequenceLoops: null), StringComparer.Ordinal));

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                models,
                new TfWeaponSpec { ClassName = className, OwnerClass = 3, GameRules = true },
                (0, Array.IndexOf(models, Closed), new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: facts);

        (Track(timeline).FactsAt(0d).Vision?.ParachuteOwner is not null).ShouldBe(parachute);
    }

    /// <summary>
    /// **A `CTFWearable` class is marked on its track** (D283 group D): `CTFWearable::GetWorldModelIndex` draws the networked
    /// model rather than the item's (`tf_item_wearable.cpp:453-509`), so the scene asks the class, not whether `m_iState` was
    /// sent. The ammo pack, which has no `DT_TFWearable`, is the control.
    /// </summary>
    /// <param name="className">The entity's class.</param>
    /// <param name="wearable">Whether its prop is a `CTFWearable`.</param>
    [TestCase(SyntheticAnimatingProp.WearableClass, true)]
    [TestCase(SyntheticAnimatingProp.AmmoPackClass, false)]
    public void PropsAt_AWearableClass_IsMarkedTfWearable(string className, bool wearable)
    {
        RecordingWeaponFacts facts = new(ItemModel, Models.Where(name => name.Length > 0).ToDictionary(
            name => name, _ => new ModelFacts([false, false], StaticProp: false, SequenceLoops: null), StringComparer.Ordinal));

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec { ClassName = className, OwnerClass = 3, GameRules = true },
                (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: facts);

        List<SceneProp> props = [];
        timeline.PropsAt(timeline.FirstTick, props);

        (Track(timeline).TfWearable, props.Single(prop => prop.EntityIndex == Track(timeline).EntityIndex).TfWearable)
            .ShouldBe((wearable, wearable));
    }

    /// <summary>
    /// **A B.A.S.E. Jumper's pack is its owner's `TF_COND_PARACHUTE_ACTIVE`, at every draw** (`tf_item_wearable.cpp:473-494`;
    /// review 6, item 4): checked before the translation, and only once `m_nWorldModelIndex` is set. Control: the owner's
    /// condition off.
    /// </summary>
    /// <param name="active">Whether the owner's parachute is active at the draw.</param>
    /// <param name="drawn">The model drawn.</param>
    [TestCase(true, "open")]
    [TestCase(false, "closed")]
    public void Resolve_AParachutePack_IsTheOwnersConditionsModel(bool active, string drawn) =>
        new VisionModels(null, null, null, null, null, null, ParachuteOwner: 3, ParachuteOpen: "open", ParachuteClosed: "closed")
            .Resolve("closed", 0, 0, active)
            .ShouldBe(drawn);

    /// <summary>
    /// **`VISION_MODE_ROME` is the third override, chosen by `TF_VISION_FILTER_ROME`** (`c_baseentity.cpp:2515-2522`,
    /// `shareddefs.h:979`, `:987`; review 6, item 5): the Hardy Laurel's `vision opt in flags` is 4 in the shipped
    /// `items_game.txt`, so a recorder wearing it holds the bit with no shared vision at all. Halloween and Pyro come first;
    /// the none-mode override after. Controls: Rome's override with no Rome flag, and with both Pyro and Rome flags.
    /// </summary>
    /// <param name="vision">The frame's `g_nLocalPlayerVisionFlags`.</param>
    /// <param name="expected">The model drawn.</param>
    [TestCase(VisionModels.RomeFlag, Guitar)]
    [TestCase(0, ItemModel)]
    [TestCase(VisionModels.RomeFlag | VisionModels.PyroFlag, BubbleWand)]
    public void Resolve_ANonzeroRomeOverride_IsDrawnUnderTheRomeFlag(int vision, string expected) =>
        new VisionModels(null, BubbleWand, Guitar, ItemModel, null, null).Resolve(WireModel, vision, 0).ShouldBe(expected);

    /// <summary>
    /// **A TF weapon's override sets the pointer and leaves `m_nModelIndex`** (review 5, item 5): `ValidateModelIndex` runs
    /// after `UpdateModelIndex`, `SetModelByIndex`es the override, and the next `UpdateModelIndex` compares its model with
    /// `m_nModelIndex` — still the item's — so it sets nothing, and `OnNewModel` runs once for each pointer: the item's, then
    /// the override's. With the override gone at packet 2 the pointer returns to the item's model. Review 4 skipped the
    /// override for every entity.
    /// </summary>
    /// <param name="withdrawn">Whether the override is 0 again from packet 2.</param>
    /// <param name="expected">The models whose facts were asked, in order.</param>
    [TestCase(false, new[] { ItemModel, Guitar })]
    [TestCase(true, new[] { ItemModel, Guitar, ItemModel })]
    public void Build_ATfWeaponsOverride_SetsThePointerAndLeavesItsModelIndex(bool withdrawn, string[] expected)
    {
        RecordingWeaponFacts facts = Facts();

        _lastBuilt = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 5,
                    Overrides = frame => [withdrawn && frame >= 2 ? 0 : 4, 0, 0, 0],
                },
                Frames(4)),
            models: facts);

        facts.FactsAsked.ShouldBe(expected);
    }

    /// <summary>
    /// A flamethrower owned by the killer (the owner), the recorder a player of <paramref name="team"/> who enters the freeze
    /// cam on him at packet 1 and leaves at packet 2 when <paramref name="freezes"/>; four packets ten ticks apart.
    /// </summary>
    private static byte[] FreezeDemo(int team, bool freezes, bool ownsVisionItem, bool mannVsMachine = false) =>
        SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                Item = Item,
                OwnerClass = 7,
                GameRules = true,
                MannVsMachine = mannVsMachine,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                OwnedItem = ownsVisionItem ? (VisionItem, SyntheticAnimatingProp.OwnerSlot) : null,
                WatcherFrames = frame => (frame, freezes) switch
                {
                    (0, _) => new Dictionary<string, int> { ["m_iTeamNum"] = team, ["m_iObserverMode"] = ObserverModes.None },
                    (1, true) => new Dictionary<string, int>
                    {
                        ["m_iObserverMode"] = ObserverModes.FreezeCam,
                        ["m_hObserverTarget"] = OwnerHandle,
                    },
                    (2, true) => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.None },
                    _ => null,
                },
            },
            Frames(4));

    /// <summary>
    /// The model the weapon holds after each packet, in tick order: the recording built through every command, each build
    /// on a fresh copy of <paramref name="facts"/>, the last stop at a tick taken as that packet's.
    /// </summary>
    private static string?[] ModelsByTick(byte[] demo, RecordingWeaponFacts facts, bool spectatePyrovision = false)
    {
        SortedDictionary<int, string?> byTick = [];

        for (int stop = 0; stop <= DemoTimeline.CommandCount(demo); stop++)
        {
            DemoTimeline timeline = DemoTimeline.BuildThrough(demo, stop, facts.Copy());

            if (timeline.Props.SingleOrDefault(track => track.EntityIndex == SyntheticAnimatingProp.EntityIndex) is { } track)
            {
                byTick[timeline.LastTick] = Drawn(timeline, track, timeline.LastTick, spectatePyrovision);
            }
        }

        return [.. byTick.Values];
    }

    /// <summary>
    /// The model a track DRAWS at a tick (B873 review 6, items 2-3): its held model through `ValidateModelIndex` with the
    /// frame's flags — the watcher's `tf_spectate_pyrovision` as given, read now and for every update played since. The
    /// frame is one AFTER the packet's (it has read through <paramref name="tick"/>) unless <paramref name="frameRead"/>
    /// says it read the packet itself.
    /// </summary>
    private static string? Drawn(
        DemoTimeline timeline, ScenePropTrack track, double tick, bool spectatePyrovision, double? frameRead = null)
    {
        // Played a frame a tick through the read tick, then this frame (B873 review 12d). Production's own pick (review 8,
        // item 5): the moment source makes the frame with this one call.
        double read = frameRead ?? tick;
        VisionFrame frame = timeline.LocalVision.FrameAt(read, tick, spectatePyrovision, PlayedThrough(timeline, read, spectatePyrovision));

        return track.FactsAt(tick).Vision is { } choices
            ? frame.Resolve(track.HeldModel ?? string.Empty, choices, false)
            : track.HeldModel;
    }

    /// <summary>
    /// **The `"weapons"` block's other rows** (`tf_gamerules.cpp:17405-17424`; review 4, item 10): the Lollichop is the fire
    /// axe without Pyrovision and itself with it; the three Pyroland bottles have no `"0"` translation — `Plain` is null — so
    /// they keep their own model without Pyrovision and take the bottle with it.
    /// </summary>
    /// <param name="model">The item's world model.</param>
    /// <param name="pyrovision">Whether the recorder has Pyrovision.</param>
    /// <param name="expected">The model held.</param>
    [TestCase(Lollichop, false, FireAxe)]
    [TestCase(Lollichop, true, Lollichop)]
    [TestCase(DemoBombs, false, DemoBombs)]
    [TestCase(DemoBombs, true, DemoBottle)]
    [TestCase(PyroBells, false, PyroBells)]
    [TestCase(PyroBells, true, PyroBottle)]
    [TestCase(SoldierGrenades, false, SoldierGrenades)]
    [TestCase(SoldierGrenades, true, SoldierBottle)]
    public void Build_ThePyroOnlyRowsAndTheLollichop_AreTranslatedByVision(string model, bool pyrovision, string expected)
    {
        string[] models = [.. Models, Lollichop, FireAxe, DemoBombs, DemoBottle, PyroBells, PyroBottle, SoldierGrenades, SoldierBottle];
        RecordingWeaponFacts facts = new(model, models.Where(name => name.Length > 0).ToDictionary(
            name => name, _ => new ModelFacts([false, false], StaticProp: false, SequenceLoops: null), StringComparer.Ordinal))
        {
            Pyrovision = pyrovision ? new HashSet<int> { VisionItem } : new HashSet<int>(),
        };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                models,
                new TfWeaponSpec
                {
                    Item = Item,
                    OwnerClass = 3,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.WatcherSlot),
                },
                Frames(3)),
            models: facts);

        Track(timeline).HeldModel.ShouldBe(expected);
    }

    /// <summary>
    /// **The receiving frame reads the local player's CACHED opt-in hook; the frames after, the new value** (B873 review 9,
    /// item 6): `CALL_ATTRIB_HOOK_INT` answers from `m_CachedResults` (`attribute_manager.cpp:358-385`), and only the item's
    /// `CAttributeManager::OnDataChanged` clears it on a parity change (`:148-157`, to its receivers `:263-270`) — even when
    /// `ReapplyProvision` changes nothing, the owner being the same (`econ_entity.cpp:291-292`). Item 8 provides to the
    /// recorder from packet 0; at packet 2 (tick 20) its definition becomes the Pyrovision one. With a parity bump the
    /// receiving frame still draws 0 and the frames after Pyro; without one the cache is never cleared and neither does.
    /// </summary>
    /// <param name="bumps">Whether packet 2 bumps the item's parity.</param>
    /// <param name="playerBumps">
    /// Whether packet 2 bumps the RECORDER's own `DT_AttributeManager` parity instead: `C_TFPlayer::OnDataChanged` runs his
    /// manager's `OnDataChanged` too (`c_tf_player.cpp:4471`), which clears his cache (B873 review 10, item 6).
    /// </param>
    /// <param name="expected">The Pyro bit drawn by the frame reading packet 2, then by the frames after.</param>
    [TestCase(true, false, new[] { 0, 1 })]
    [TestCase(false, false, new[] { 0, 0 })]
    [TestCase(false, true, new[] { 0, 1 })]
    public void Build_AnOptInAttributeChangedOnAProvidingItem_IsCachedUntilItsParityClears(bool bumps, bool playerBumps, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int> { ["m_iTeamNum"] = 2 },
                        2 when playerBumps => new Dictionary<string, int> { ["m_iReapplyProvisionParity"] = 1 },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, 7001, 0, frame => frame switch
                        {
                            0 => new ExtraItemFrame(recorder, 1),
                            2 => new ExtraItemFrame(recorder, bumps ? 2 : 1, Definition: VisionItem),
                            _ => null,
                        }),
                    ],
                },
                Frames(4)),
            models: facts);

        int[] drawn = [Rendered(timeline, 10d, 20d).Vision & VisionModels.PyroFlag, Rendered(timeline, 20d, 20d).Vision & VisionModels.PyroFlag];

        drawn.ShouldBe(expected);
    }

    /// <summary>
    /// **A full packet recreates the recorder with a new attribute manager and an empty cache** (B873 review 10, item 6;
    /// `IClientNetworkable::SetDestroyedOnRecreateEntities`, `iclientnetworkable.h:99-101`): item 8 provides Pyrovision from
    /// packet 0 and the recorder's cache holds it; packet 2 is a full packet that omits the item, so nothing provides and the
    /// receiving frame hooks 0. The control is the delta packet: the cache stands and both frames draw Pyro. Red with the
    /// cache kept through <c>ReleasedAll</c>.
    /// </summary>
    /// <param name="full">Whether packet 2 is a full packet.</param>
    /// <param name="expected">The Pyro bit drawn by the frame reading packet 2, then by the frames after.</param>
    [TestCase(true, new[] { 0, 0 })]
    [TestCase(false, new[] { 1, 1 })]
    public void Build_AFullPacketOmittingTheProvidingItem_StartsTheRecordersCacheEmpty(bool full, int[] expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        int recorder = SyntheticAnimatingProp.WatcherSlot;

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = recorder - 1,
                    FullPackets = full ? new HashSet<int> { 2 } : null,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 2 } : null,
                    ExtraItems = [new ExtraItem(8, VisionItem, 0, frame => frame == 0 ? new ExtraItemFrame(recorder, 1) : null)],
                },
                Frames(4)),
            models: facts);

        int[] drawn = [Rendered(timeline, 10d, 20d).Vision & VisionModels.PyroFlag, Rendered(timeline, 20d, 20d).Vision & VisionModels.PyroFlag];

        drawn.ShouldBe(expected);
    }

    /// <summary>
    /// **The freeze cam reads its killer through the KILLER's own attribute cache** (B873 review 10, item 4, Sonnet):
    /// `m_nForceVisionFilterFlags = player->GetVisionFilterFlags()` runs in the local player's `PostDataUpdate`
    /// (`c_baseplayer.cpp:885-905`), and `CALL_ATTRIB_HOOK_INT` answers from the killer's `m_CachedResults`
    /// (`attribute_manager.cpp:358-385`), which only a `ClearCache` reaching HIS manager empties — and those run in
    /// `OnDataChanged` (`c_tf_player.cpp:4471`, `econ_entity.cpp:1032`), after every `PostDataUpdate` of the frame
    /// (`cdll_client_int.cpp:2194`). Item 8 gives the killer Pyrovision at packet 0; the freeze cam starts at packet 1 (his
    /// cache fills: Pyro), ends at 2, and starts again at 3. At packet 2 the item's definition becomes a plain one.
    /// Hand-computed forced flags at packet 3:
    /// none — no parity bump, his cache stands: Pyro (a fresh hook answers 0);
    /// bump at 3 — the clear runs after this packet's read: Pyro;
    /// bump at 2 — the item's `ClearCache` reaches its receiver, the killer, before 3: a fresh hook, 0;
    /// remade at 2 — a new killer object with a new manager (`Released`): a fresh hook over no providers, 0.
    /// </summary>
    /// <param name="change">What happens to the killer's cache.</param>
    /// <param name="expected">The Pyro bit of the forced flags at packet 3.</param>
    [TestCase("none", VisionModels.PyroFlag)]
    [TestCase("bump at 3", VisionModels.PyroFlag)]
    [TestCase("bump at 2", 0)]
    [TestCase("remade at 2", 0)]
    public void Build_ASecondFreezeCamOnOneKiller_ReadsHisCachedOptIn(string change, int expected)
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };
        int owner = SyntheticAnimatingProp.OwnerSlot;
        bool remade = change == "remade at 2";
        int killerAt3 = remade ? ((SyntheticAnimatingProp.OwnerSerialNumber + 1) << 11) | owner : OwnerHandle;

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    OwnerRemadeAt = remade ? 2 : null,
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int> { ["m_iTeamNum"] = 2, ["m_iObserverMode"] = ObserverModes.None },
                        1 => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.FreezeCam, ["m_hObserverTarget"] = OwnerHandle },
                        2 => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.None },
                        3 => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.FreezeCam, ["m_hObserverTarget"] = killerAt3 },
                        _ => null,
                    },
                    ExtraItems =
                    [
                        new ExtraItem(8, VisionItem, 0, frame => frame switch
                        {
                            0 => new ExtraItemFrame(owner, 1),
                            2 => new ExtraItemFrame(owner, change == "bump at 2" ? 2 : 1, Definition: Item),
                            3 when change == "bump at 3" => new ExtraItemFrame(owner, 2, Definition: Item),
                            _ => null,
                        }),
                    ],
                },
                Frames(5)),
            models: facts);

        (Rendered(timeline, 10d, 10d).Forced & VisionModels.PyroFlag, Rendered(timeline, 30d, 30d).Forced & VisionModels.PyroFlag)
            .ShouldBe((VisionModels.PyroFlag, expected));
    }

    /// <summary>
    /// **A flag change at a packet that registers nothing reaches the receiving frame and the frames after** (B873 review 9,
    /// item 8): the freeze cam's forced flags start in the local player's `PostDataUpdate` (`c_baseplayer.cpp:885-934`), and a
    /// move to spectator is his state — both before `UpdateLocalPlayerVisionFlags` (`cdll_client_int.cpp:2151`), so the
    /// after record the skip reuses equals what every later frame computes. Packet 1 (tick 10) starts the freeze cam on the
    /// Pyro owner; packet 2 (tick 20) moves the recorder to spectator. Replaces the corpus comparison, where z1800 had no
    /// record whose flags changed.
    /// </summary>
    [Test]
    public void Build_AFreezeCamThenSpectatorAtPacketsThatRegisterNothing_DrawOnBothFrames()
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel()) { Pyrovision = new HashSet<int> { VisionItem } };

        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                Models,
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = Item,
                    OwnerClass = 7,
                    GameRules = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    OwnedItem = (VisionItem, SyntheticAnimatingProp.OwnerSlot),
                    WatcherFrames = frame => frame switch
                    {
                        0 => new Dictionary<string, int> { ["m_iTeamNum"] = 2, ["m_iObserverMode"] = ObserverModes.None },
                        1 => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.FreezeCam, ["m_hObserverTarget"] = OwnerHandle },
                        2 => new Dictionary<string, int> { ["m_iTeamNum"] = 1, ["m_iObserverMode"] = ObserverModes.None },
                        _ => null,
                    },
                },
                Frames(4)),
            models: facts);
        (Rendered(timeline, 0d, 10d).Forced & VisionModels.PyroFlag, Rendered(timeline, 10d, 10d).Forced & VisionModels.PyroFlag, Rendered(timeline, 10d, 20d).Spectator, Rendered(timeline, 20d, 20d).Spectator)
            .ShouldBe((VisionModels.PyroFlag, VisionModels.PyroFlag, true, true));
    }

    /// <summary>
    /// **A checkpoint resumed equals a straight walk** (B438; review 4, item 10): the weapons' client state —
    /// <c>_taunts</c>, <c>_forcedVision</c>, <c>_wasFreezeFraming</c>, <c>_weaponVision</c>, the provisions — is the
    /// builder's and copied with it. Cut at every command, mid-taunt and mid-freeze among them, each stop's held model and
    /// pose width equal the straight walk's. The control is that the straight walks themselves move through more than one
    /// model, so a resume that lost the state would differ.
    /// </summary>
    [Test]
    public void BuildThroughSnapshot_MidTauntAndMidFreeze_EqualsAStraightWalk()
    {
        RecordingWeaponFacts facts = new(Rainblower, FactsByModel(propStatic: true))
        {
            Props = new Dictionary<int, string> { [TauntItem] = TauntProp },
            Pyrovision = new HashSet<int> { VisionItem },
        };

        byte[] demo = SyntheticAnimatingProp.Weapon(
            Models,
            new TfWeaponSpec
            {
                ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                Item = Item,
                OwnerClass = 7,
                GameRules = true,
                RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                OwnedItem = (VisionItem, SyntheticAnimatingProp.OwnerSlot),

                // The taunt item's view is set at 1, not taunting; the taunt reads it only at 3, after a cut at 2.
                OwnerFrames = frame => frame switch
                {
                    0 => Taunt(NoTauntItem, taunting: false, tauntIndex: 1),
                    1 => Taunt(TauntItem, taunting: false, tauntIndex: 1),
                    3 => Taunt(TauntItem, taunting: true, tauntIndex: 1),
                    _ => null,
                },
                WatcherFrames = frame => frame switch
                {
                    0 => new Dictionary<string, int> { ["m_iTeamNum"] = 2, ["m_iObserverMode"] = ObserverModes.None },
                    1 => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.FreezeCam, ["m_hObserverTarget"] = OwnerHandle },
                    4 => new Dictionary<string, int> { ["m_iObserverMode"] = ObserverModes.None },
                    _ => null,
                },
            },
            Frames(6));

        int commands = DemoTimeline.CommandCount(demo);
        HashSet<string?> seen = [];

        for (int stop = 0; stop <= commands; stop++)
        {
            DemoTimeline straightTimeline = DemoTimeline.BuildThrough(demo, stop, facts);
            (string? Model, int Width)? straight = Held(straightTimeline);
            TimelineFingerprint straightPrint = TimelineFingerprint.Of(straightTimeline);
            seen.Add(straight?.Model);

            for (int at = 0; at <= stop; at++)
            {
                DemoTimeline resumed = DemoTimeline.BuildThroughSnapshot(demo, at, stop, models: facts);

                // And the whole output, the vision choices and the local flags per packet included (review 7, S4).
                (Held(resumed), TimelineFingerprint.Of(resumed))
                    .ShouldBe((straight, straightPrint), $"snapshot after {at}, stopped after {stop} of {commands}");
            }
        }

        DemoTimeline whole = DemoTimeline.BuildThrough(demo, commands, facts);
        whole.LocalVision.Inputs.Select(input => input.Entity.FreezeCam).ShouldContain(true, "the control: the fingerprint has vision inputs to lose");

        seen.ShouldSatisfyAllConditions(
            () => seen.ShouldContain(Flamethrower),
            () => seen.ShouldContain(Rainblower),
            () => seen.ShouldContain(TauntProp));
    }

    private static (string? Model, int Width)? Held(DemoTimeline timeline) =>
        timeline.Props.SingleOrDefault(track => track.EntityIndex == SyntheticAnimatingProp.EntityIndex) is { } track
            ? (track.HeldModel, track.PoseParameterWidth)
            : null;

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

    /// <summary>
    /// The flags a frame draws with (B873 review 12d): played a frame a tick through the tick it had read — a jump, the skip
    /// from the file's start — then the frame reading the rest through the tick it draws.
    /// </summary>
    private static LocalVisionFlags Rendered(DemoTimeline timeline, double frameRead, double tick) =>
        PlayedThrough(timeline, frameRead, false).Renders.Frame(timeline.LocalVision, frameRead, tick);

    /// <summary>A playback that drew one frame at every tick a command carries, through <paramref name="read"/>.</summary>
    private static ConVarPlayback PlayedThrough(DemoTimeline timeline, double read, bool spectatePyrovision)
    {
        ConVarPlayback playback = new();
        LocalVisionHistory history = timeline.LocalVision;
        double last = -1d;

        for (int reads = 1; reads <= history.Reads && history.TickOfRead(reads) <= read; reads++)
        {
            if (history.TickOfRead(reads) > last)
            {
                history.FrameAt(last, history.TickOfRead(reads), spectatePyrovision, playback);
                last = history.TickOfRead(reads);
            }
        }

        return playback;
    }

    /// <summary>The recording the test built last.</summary>
    private DemoTimeline? _lastBuilt;

    /// <summary>
    /// Every `vision_opt_in_flags` hook asked, once the recording built last was played a frame a tick and one frame more:
    /// the last is what every frame after the last packet asks (B873 review 12d — the build's own frames no longer compute
    /// a frame after a packet's `OnDataChanged`s; the playback does).
    /// </summary>
    private List<int?[]> Settled(RecordingWeaponFacts facts)
    {
        DemoTimeline timeline = _lastBuilt!;
        ConVarPlayback playback = PlayedThrough(timeline, timeline.LastTick, false);
        timeline.LocalVision.FrameAt(timeline.LastTick, timeline.LastTick, false, playback);

        return facts.VisionSources;
    }
}
