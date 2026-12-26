using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A weapon whose model the wire never carried is named from its item.
/// </summary>
/// <remarks>
/// **<c>CEconEntity::SetModel</c> resolves through <c>items_game.txt</c>, not through the wire** —
/// <c>pItem-&gt;GetPlayerDisplayModel( iClass, team )</c>, <c>econ_entity.cpp:1167</c>. Measured on
/// `cp_fulgur`, every <c>CWeaponMedigun</c> networks neither <c>m_nModelIndex</c> nor
/// <c>m_iWorldModelIndex</c> and every one states item 211, the stock Medi Gun; a minigun does the
/// same. Owner's report: *"mediguns still are not drawing on other players too"*.
///
/// The resolver itself is <see cref="WeaponModels"/>, which needs an installed game. What is tested
/// here is the STEP: which props it is asked about, what it is asked, and what is done with the
/// answer — so the resolution is passed in and the test needs no `items_game.txt`.
/// </remarks>
public sealed class WeaponPropModelsTests
{
    /// <summary>The stock Medi Gun.</summary>
    private const int MediGun = 211;

    private const string MedigunModel = "models/weapons/c_models/c_medigun/c_medigun.mdl";

    [Test]
    public void Resolve_APropWithNoModelButAnItem_TakesTheItemsModel()
    {
        // The reported case.
        List<SceneProp> drawn = [Weapon(model: "", item: MediGun, owner: 3)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => MedigunModel, NoModelWorld);

        drawn[0].ModelPath.ShouldBe(MedigunModel);
    }

    [Test]
    public void Resolve_APropWhoseItemNamesADifferentModel_TakesTheItems()
    {
        // **Valve's rule, and this shipped the narrower one first.**
        // `CEconEntity::UpdateModelToClass` (`econ_entity.cpp:411`) replaces the model whenever the
        // ITEM names something different — it does not merely fill in a blank:
        //
        //     if ( pszModel && pszModel[0] )
        //         if ( V_stricmp( STRING( GetModelName() ), pszModel ) != 0 )
        //             SetModel( pszModel );
        //
        // The first version resolved only when the wire carried nothing, which agreed with Valve on
        // every weapon measured and diverges when an owner's CLASS changes — the engine re-resolves
        // per class and the narrow rule keeps the stale value.
        List<SceneProp> drawn = [Weapon(model: "models/weapons/w_rocket.mdl", item: 513, owner: 3, state: EntityState.WeaponActive)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => MedigunModel, NoModelWorld);

        drawn[0].ModelPath.ShouldBe(MedigunModel, "the item is what the engine draws from");
    }

    [Test]
    public void Resolve_AnItemThatNamesNothing_KeepsTheWiresModel()
    {
        // **The other half of Valve's own condition**, and it is what makes the rule above safe:
        // `if ( pszModel && pszModel[0] )` — an item that names nothing leaves the entity drawing
        // what it already had. The lookup answers null on a machine with no game installed, which
        // is every CI run, so without this the wider rule would blank every weapon there.
        List<SceneProp> drawn = [Weapon(model: "models/weapons/w_rocket.mdl", item: 513, owner: 3)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => null, NoModelWorld);

        drawn[0].ModelPath.ShouldBe("models/weapons/w_rocket.mdl", "nothing named it, so nothing changed");
    }

    [Test]
    public void Resolve_APropWithNoModelAndNoItem_IsLeftAlone()
    {
        // A player's track has a pose and no model on purpose, and nothing could name it. Without
        // this, "resolves weapons" and "assigns a model to anything blank" are the same observation.
        List<SceneProp> drawn = [Weapon(model: "", item: null, owner: 3)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => MedigunModel, NoModelWorld);

        drawn[0].ModelPath.ShouldBe(string.Empty);
    }

    [Test]
    public void Resolve_AnItemThatNamesNothing_LeavesThePropBlank()
    {
        // A resolver that cannot answer must not be allowed to blank or corrupt the prop — the
        // viewer runs without an installed game in CI, where every lookup returns null.
        List<SceneProp> drawn = [Weapon(model: "", item: MediGun, owner: 3)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => null, NoModelWorld);

        drawn[0].ModelPath.ShouldBe(string.Empty);
    }

    [Test]
    public void Resolve_AWeaponHeldByAPlayer_AsksWithThatPlayersClass()
    {
        // **`GetPlayerDisplayModel( iClass, team )` takes a class, and it changes the answer.** The
        // shotgun is the case: soldier, pyro, heavy and engineer share one item and not one model.
        // Passing the owner's class is what makes the lookup the engine's rather than a guess.
        List<SceneProp> drawn = [Weapon(model: "", item: MediGun, owner: 7)];

        int? asked = null;

        new WeaponPropModels().Resolve(
            drawn,
            [Player(entityIndex: 7, playerClass: 5)],
            (_, _, forClass) =>
            {
                asked = forClass;
                return MedigunModel;
            },
            NoModelWorld);

        asked.ShouldBe(5, "the medic holding it decides which model_player is right");
    }

    [Test]
    public void Resolve_AWeaponWhoseOwnerIsNotAPlayerHere_AsksWithNoClass()
    {
        // The control on the same lookup: an owner this moment does not know about must produce a
        // null class rather than somebody else's. Reading a missing player as class zero HERE would
        // be indistinguishable from a scout holding it.
        List<SceneProp> drawn = [Weapon(model: "", item: MediGun, owner: 7)];

        int? asked = 99;

        new WeaponPropModels().Resolve(
            drawn,
            [Player(entityIndex: 8, playerClass: 5)],
            (_, _, forClass) =>
            {
                asked = forClass;
                return MedigunModel;
            },
            NoModelWorld);

        asked.ShouldBeNull();
    }

    [Test]
    public void Resolve_TheSameWeaponOnASecondFrame_IsNotLookedUpAgain()
    {
        // **A performance regression this shipped, measured on the owner's machine.** The drawlist
        // phase went from a 2.9 ms mean to 46.6 ms and slow moments from one to 1,201, because 122
        // of `cp_fulgur`'s 1,158 prop tracks await an item lookup and every one was re-resolved on
        // every frame it was alive.
        //
        // **The key is Valve's own invalidation rule, not a guess.** `UpdateModelToClass` is called
        // from `OnOwnerClassChange` and `ReapplyProvision` — the model is re-derived when the item
        // or the owner's class changes, and at no other time.
        WeaponPropModels models = new();

        int lookups = 0;

        for (int frame = 0; frame < 5; frame++)
        {
            List<SceneProp> drawn = [Weapon(model: "", item: MediGun, owner: 7)];

            models.Resolve(
                drawn,
                [Player(entityIndex: 7, playerClass: 5)],
                (_, _, _) =>
                {
                    lookups++;
                    return MedigunModel;
                },
                NoModelWorld);

            drawn[0].ModelPath.ShouldBe(MedigunModel, "every frame still gets its answer");
        }

        lookups.ShouldBe(1, "the answer cannot change while item and owner class do not");
    }

    [Test]
    public void Resolve_ADifferentPlayerClassHoldingTheSameItem_IsLookedUpSeparately()
    {
        // **The control, and it is what makes the cache key correct rather than merely small.** A
        // shotgun is one item and four models — soldier, pyro, heavy and engineer — so a cache keyed
        // on the item alone would hand the engineer the soldier's model. Caching by the whole tuple
        // is the difference between an optimisation and a bug.
        WeaponPropModels models = new();

        List<int?> asked = [];

        foreach (int playerClass in (int[])[3, 9])
        {
            List<SceneProp> drawn = [Weapon(model: "", item: MediGun, owner: 7)];

            models.Resolve(
                drawn,
                [Player(entityIndex: 7, playerClass: playerClass)],
                (_, _, forClass) =>
                {
                    asked.Add(forClass);
                    return MedigunModel;
                },
                NoModelWorld);
        }

        asked.ShouldBe([3, 9], "a different class is a different question");
    }

    /// <remarks>
    /// **A TF weapon whose item names an empty model draws no world model, whatever the wire says** (B105's open item).
    /// The client rebuilds a TF weapon's world index from its item and writes it over the networked one —
    /// `m_iCachedModelIndex = modelinfo->GetModelIndex( GetWorldModel() )`, then `m_iWorldModelIndex = m_iCachedModelIndex`
    /// (tf_weaponbase.cpp:3597-3607) — and `GetWorldModel` hands back the item's `GetPlayerDisplayModel` as it is, ""
    /// included (:681-701). An empty name indexes no model: 0 fails `C_BaseCombatWeapon::ShouldDraw`
    /// (c_basecombatweapon.cpp:401) and -1 is the invalid index (c_baseentity.cpp:1775-1779). Measured with the
    /// `item-props` probe: a Basic Spellbook on an engineer in `20150119_2240_cp_process_final_(ovo)_blu` carries
    /// `c_engineer_arms.mdl` — `m_nModelIndex`, his hands, with no world index sent — and resolved to it. That one is
    /// holstered throughout, so `WeaponVisibility` hid it either way; held, it would have drawn a second pair of arms.
    /// </remarks>
    [Test]
    public void Resolve_AWeaponWhoseItemNamesAnEmptyModel_DrawsNothing()
    {
        List<SceneProp> drawn = [Weapon(model: EngineerArms, item: BasicSpellbook, owner: 3, state: EntityState.WeaponActive)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => string.Empty, NoModelWorld);

        drawn[0].ModelPath.ShouldBe(string.Empty, "the item's empty model, not the hands the wire named");
    }

    /// <remarks>
    /// **The control: a WEARABLE keeps the wire's model.** `C_TFWearable::GetWorldModelIndex` returns the networked
    /// `m_nWorldModelIndex`, or `m_nModelIndex` when that is zero (tf_item_wearable.cpp:453-509), and never asks the item —
    /// so an item naming "" leaves a wearable drawing what the server set. The Duel MiniGame is the shipped case.
    /// </remarks>
    [Test]
    public void Resolve_AWearableWhoseItemNamesAnEmptyModel_KeepsTheWiresModel()
    {
        List<SceneProp> drawn = [Weapon(model: AWearable, item: DuelMiniGame, owner: 3, state: null, className: "CTFWearable")];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => string.Empty, NoModelWorld);

        drawn[0].ModelPath.ShouldBe(AWearable);
    }

    /// <remarks>
    /// **The other control: a weapon whose item goes unanswered keeps the wire's model**, as before. Null is "nothing
    /// named", not "named nothing" — an item the schema lacks, or no game installed at all — and blanking on it would
    /// empty every weapon on a machine without TF2.
    /// </remarks>
    [Test]
    public void Resolve_AWeaponWhoseItemIsUnanswered_KeepsTheWiresModel()
    {
        List<SceneProp> drawn = [Weapon(model: EngineerArms, item: BasicSpellbook, owner: 3, state: EntityState.WeaponActive)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => null, NoModelWorld);

        drawn[0].ModelPath.ShouldBe(EngineerArms);
    }

    /// <remarks>
    /// **A TF weapon's world model is the item's `model_world` when it names one, before `model_player`** (RISKS B105).
    /// `CTFWeaponBase::GetWorldModel` returns `pItem->GetWorldDisplayModel()` whenever that is non-NULL and only then asks
    /// `GetPlayerDisplayModel` (tf_weaponbase.cpp:686-698), and the client caches that over the networked index
    /// (:3597-3607). The Hot Hand is the shipped case that differs: `c_slapping_glove.mdl` is its `model_player`, the
    /// first-person glove, and `w_slapping_glove.mdl` its `model_world`. The wire here is the carrier's arms, the model an
    /// attach-to-hands weapon's `m_nModelIndex` holds (econ_entity.cpp:398-402), so each of the three candidates is a
    /// different answer.
    /// </remarks>
    [Test]
    public void Resolve_AWeaponWhoseItemNamesAModelWorld_DrawsTheModelWorld()
    {
        List<SceneProp> drawn = [Weapon(model: PyroArms, item: HotHand, owner: 3, state: EntityState.WeaponActive, className: Slap)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => GlovePlayer, _ => GloveWorld);

        drawn[0].ModelPath.ShouldBe(GloveWorld, "model_world is asked before model_player");
    }

    /// <remarks>
    /// **The control without it: an item that names no `model_world` draws its `model_player`**, as every weapon did before.
    /// `GetWorldDisplayModel` is NULL for all but four shipped items, and NULL falls through to `GetPlayerDisplayModel`
    /// (tf_weaponbase.cpp:686, :698).
    /// </remarks>
    [Test]
    public void Resolve_AWeaponWhoseItemNamesNoModelWorld_DrawsTheModelPlayer()
    {
        List<SceneProp> drawn = [Weapon(model: PyroArms, item: HotHand, owner: 3, state: EntityState.WeaponActive, className: Slap)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => GlovePlayer, NoModelWorld);

        drawn[0].ModelPath.ShouldBe(GlovePlayer);
    }

    /// <remarks>
    /// **The control where it is empty: an item's own `"model_world" ""` still wins, and names no model.** `GetWorldModel`
    /// tests the pointer, not the text (tf_weaponbase.cpp:686), and `GetString( "model_world", NULL )` returns an empty value
    /// as "" (KeyValues.cpp:1451-1457, econ_item_schema.cpp:3160) — so the weapon's world model is "" and it draws nothing,
    /// exactly as an empty `model_player` does. No shipped item declares one; this pins the reading rather than a case.
    /// </remarks>
    [Test]
    public void Resolve_AWeaponWhoseItemsModelWorldIsEmpty_DrawsNothing()
    {
        List<SceneProp> drawn = [Weapon(model: PyroArms, item: HotHand, owner: 3, state: EntityState.WeaponActive, className: Slap)];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => GlovePlayer, _ => string.Empty);

        drawn[0].ModelPath.ShouldBe(string.Empty, "\"\" is the item's answer, not a gap model_player fills");
    }

    /// <remarks>
    /// **A WEARABLE draws the model the server networked, not the client's item resolve** (D283 group D). The client's
    /// `CTFWearable::GetWorldModelIndex` returns `m_nWorldModelIndex`, or `m_nModelIndex` when that is zero
    /// (tf_item_wearable.cpp:453-509), and `ValidateModelIndex` sets the drawn index from it (:511-513). The server chose
    /// that model: `CEconWearable::InternalSetPlayerDisplayModel` (econ_wearable.cpp:66-99) and `UpdateModelToClass`
    /// (econ_entity.cpp:382-420, `#ifdef TF_DLL`, the server only) ask `GetPlayerDisplayModel` with the wearer's backpack
    /// style, which no client in a demo can see. So a styled hat's wire model is its style, and the client draws it. Neither
    /// the item's `model_player` nor its `model_world` is asked.
    /// </remarks>
    [Test]
    public void Resolve_AWearableWhoseItemNamesAnotherModel_KeepsTheWiresModel()
    {
        List<SceneProp> drawn = [Weapon(model: AWearable, item: HotHand, owner: 3, state: null, className: "CTFWearable")];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => GlovePlayer, _ => GloveWorld);

        drawn[0].ModelPath.ShouldBe(AWearable, "the server's networked model, its style included");
    }

    /// <remarks>
    /// **A wearable whose wire names nothing draws nothing**: `GetWorldModelIndex` returns `m_nModelIndex` when
    /// `m_nWorldModelIndex` is 0 (tf_item_wearable.cpp:454-455), and the item is never asked. **The classifier is the
    /// class, not the missing weapon state**: the control, a non-wearable entity with no `m_iState` carrying the same item,
    /// still takes the item's model.
    /// </remarks>
    [Test]
    public void Resolve_AWearableWithNoWireModel_DrawsNothing()
    {
        List<SceneProp> drawn =
        [
            Weapon(model: string.Empty, item: HotHand, owner: 3, state: null, className: "CTFWearable"),
            Weapon(model: string.Empty, item: HotHand, owner: 3, state: null, className: "CDynamicProp"),
        ];

        new WeaponPropModels().Resolve(drawn, [], (_, _, _) => GlovePlayer, _ => GloveWorld);

        (drawn[0].ModelPath, drawn[1].ModelPath).ShouldBe((string.Empty, GlovePlayer));
    }

    /// <summary>An item that names no `model_world`, which is every shipped item but four.</summary>
    private static readonly Func<int, string?> NoModelWorld = _ => null;

    /// <summary>The Hot Hand, the one shipped item whose `model_world` differs from its `model_player`.</summary>
    private const int HotHand = 1181;

    /// <summary>`tf_weapon_slap`'s server class.</summary>
    private const string Slap = "CTFSlap";

    private const string GlovePlayer = "models/weapons/c_models/c_slapping_glove/c_slapping_glove.mdl";

    private const string GloveWorld = "models/weapons/c_models/c_slapping_glove/w_slapping_glove.mdl";

    private const string PyroArms = "models/weapons/c_models/c_pyro_arms.mdl";

    /// <summary>The Basic Spellbook, whose `model_player` is `halloween2013_spellbook`'s "".</summary>
    private const int BasicSpellbook = 1070;

    /// <summary>The Duel MiniGame, whose own `model_player` is "".</summary>
    private const int DuelMiniGame = 241;

    private const string EngineerArms = "models/weapons/c_models/c_engineer_arms.mdl";

    private const string AWearable = "models/player/items/all_class/a_wearable.mdl";

    /// <remarks>
    /// B1041: a name of a file Valve has moved since. Asked with the wearer's class, which a corpse's copy carries itself: its wearer is on no list
    /// by his corpse.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Resolve_AWornItemWhoseFileIsGone_DrawsWhatIsShippedForItsClass(bool corpse)
    {
        SceneProp hat = Weapon(model: AWearable, item: HotHand, owner: 3, state: null, className: "CTFWearable");
        List<SceneProp> drawn = [corpse ? hat with { TfWearable = false, ItemDefinitionIndex = null, OwnedBy = 900, AttachedTo = 900, GibItem = (HotHand, null), WearerClass = 1 } : hat];
        (string, int?, int?)? asked = null;

        new WeaponPropModels().Resolve(drawn, [Player(3, playerClass: 1)], (_, _, _) => GlovePlayer, _ => GloveWorld, (wire, item, playerClass) =>
        {
            asked = (wire, item, playerClass);
            return "models/today.mdl";
        });

        asked.ShouldBe((AWearable, HotHand, 1));
        drawn[0].ModelPath.ShouldBe("models/today.mdl");
    }

    /// <remarks>A spy's disguise wears the hats of the class he is disguised as; his own he wears as a spy.</remarks>
    [TestCase(true, 6)]
    [TestCase(false, 8)]
    public void Resolve_ASpysHatWhoseFileIsGone_IsAskedForTheClassThatWearsIt(bool ofDisguise, int expected)
    {
        List<SceneProp> drawn = [Weapon(model: AWearable, item: HotHand, owner: 3, state: null, className: "CTFWearable") with { OfDisguise = ofDisguise }];
        int? asked = null;

        new WeaponPropModels().Resolve(drawn, [Player(3, playerClass: 8) with { DisguiseClass = 6 }], (_, _, _) => GlovePlayer, _ => GloveWorld, (wire, _, playerClass) =>
        {
            asked = playerClass;
            return wire;
        });

        asked.ShouldBe(expected);
    }

    private static SceneProp Weapon(string model, int? item, int owner, int? state = null, string className = "CWeaponMedigun") =>
        new(
            EntityIndex: 40,
            ModelPath: model,
            Kind: SceneModelKind.Studio,
            Pose: default,
            AttachedTo: owner,
            AttachmentPoint: null,
            OwnedBy: owner,
            WeaponState: state,
            BoneMerged: true,
            ItemDefinitionIndex: item,
            ClassName: className,
            TfWearable: className == "CTFWearable");

    private static ScenePlayer Player(int entityIndex, int playerClass) =>
        new(entityIndex, 0f, 0f, 0f, Team: 3, Health: 150, PlayerClass: playerClass);
}
