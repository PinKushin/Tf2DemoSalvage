using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The skin an item is drawn with, by each class's own `GetSkin()` (B1002): `CTFWeaponBase` (`tf_weaponbase.cpp:4882-4958`),
/// `CTFKatana` (`tf_weapon_sword.cpp:605`), `CTFWearable` (`tf_item_wearable.cpp:627`), `CTFPowerupBottle`
/// (`tf_item_powerup_bottle.cpp:677`, B523), `CTFWearableCampaignItem` (`tf_wearable_campaign_item.cpp:103`) and `CTFViewModel`
/// (`tf_viewmodel.cpp:362`).
/// </summary>
/// <remarks>
/// Read from published source. Every prop here states 7 on the wire and every view model 9, so an answer read off the wire
/// shows as one of those.
/// </remarks>
public sealed class ItemSkinConformanceTests
{
    private const int Wire = 7;
    private const int HeldWire = 9;

    /// <summary>An Australium: style 1 is `skin_red 8, skin_blu 9, v_skin_red 10`, and names no view model skin for blue.</summary>
    internal const int Golden = 300;

    /// <summary>An item whose view of itself says nothing: `GetSkin` is -1.</summary>
    internal const int Plain = 301;

    private const int BaseCanteen = 302;
    private const int Red = SceneTeams.Red;
    private const int Blu = SceneTeams.Blu;
    private const int Owner = 3;
    private const int Item = 9;
    private const int StyleIndex = 542;
    private const int WeaponModeIndex = 144;

    [TestCase(Golden, Red, ExpectedResult = 8)]
    [TestCase(Golden, Blu, ExpectedResult = 9)]
    [TestCase(Plain, Red, ExpectedResult = 0)]
    [TestCase(Plain, Blu, ExpectedResult = 1)]
    [TestCase(999, Blu, ExpectedResult = 1)]
    [TestCase(Plain, 0, ExpectedResult = 0)]
    public int Of_AWeapon_IsItsItemsSkinElseItsOwnersTeam(int item, int team) =>
        Skins().Of(Weapon(item), [Player(team)]);

    [Test]
    public void Of_AWeaponOfADisguisedEnemySpy_IsHisDisguiseTeams()
    {
        ScenePlayer spy = Player(Red) with
        {
            PlayerClass = Disguise.SpyClass,
            Conditions = new PlayerConditions(1 << PlayerConditions.Disguised, 0, 0, 0, 0),
            DisguiseTeam = Blu,
            IsEnemy = true,
        };

        Skins().Of(Weapon(Golden), [spy]).ShouldBe(9);
        Skins().Of(Weapon(Golden), [spy with { IsEnemy = false }]).ShouldBe(8, "his own team sees his own");
    }

    [TestCase(Red, true, ExpectedResult = 2)]
    [TestCase(Blu, true, ExpectedResult = 3)]
    [TestCase(Blu, false, ExpectedResult = 9)]
    public int Of_AKatana_IsBloodyBeforeItsItem(int team, bool bloody) =>
        Skins().Of(
            Weapon(Golden) with { ClassName = ItemSkin.KatanaClass },
            [Player(team, Record(ItemSkin.KatanaClass, Golden) with { IsBloody = bloody, IsWeapon = true })]);

    [Test]
    public void Of_AnItemNobodyOwns_IsTheFirstAndOneWhoseOwnerIsNotHereItsOwn()
    {
        ItemSkin skins = Skins();

        (skins.Of(Weapon(Golden) with { OwnedBy = null }, [Player(Blu)]), skins.Of(Weapon(Golden), [])).ShouldBe((0, Wire));
    }

    [Test]
    public void Of_WhatIsNoItem_KeepsItsOwn()
    {
        ItemSkin skins = Skins();

        skins.Of(Weapon(Golden) with { WeaponState = null }, [Player(Blu)]).ShouldBe(Wire, "no weapon and no wearable");
        skins.Of(Weapon(Golden) with { FirstPerson = true }, [Player(Blu)]).ShouldBe(Wire, "asked as a view model");
    }

    [Test]
    public void Of_AWearable_AsksItsWeaponThenItselfThenItsOwnTeam()
    {
        ItemSkin skins = Skins();
        List<ScenePlayer> players = [Player(Blu)];

        skins.Of(Wearable(Plain) with { AssociatedItem = (Golden, Styled(1)), TeamNumber = Red }, players)
            .ShouldBe(9, "the weapon's item, for the owner's team");
        skins.Of(Wearable(Golden) with { AssociatedItem = (Plain, Styled(1)), TeamNumber = Blu }, players)
            .ShouldBe(9, "a weapon that says -1: its own item");
        skins.Of(Wearable(Golden) with { TeamNumber = Red }, players).ShouldBe(8, "for its own team, not its owner's");
        skins.Of(Wearable(Plain) with { TeamNumber = Red }, players).ShouldBe(0, "no item skin, red");
        skins.Of(Wearable(Plain) with { TeamNumber = Blu }, [Player(Red)]).ShouldBe(1, "no item skin, blue");
        skins.Of(Wearable(Plain) with { TeamNumber = null }, [Player(Red)]).ShouldBe(1, "a team never sent is 0, which is not red");
    }

    /// <summary>A cosmetic canteen's skins are empty and filled; the base one, `set_weapon_mode` 1, is any wearable (B523).</summary>
    [TestCase(Plain, 0, Blu, ExpectedResult = 0)]
    [TestCase(Plain, 3, Red, ExpectedResult = 1)]
    [TestCase(BaseCanteen, 0, Blu, ExpectedResult = 1)]
    [TestCase(BaseCanteen, 3, Red, ExpectedResult = 0)]
    public int Of_ACanteen_IsEmptyOrFilledUnlessTheBaseOne(int item, int charges, int team) =>
        Skins().Of(
            Wearable(item) with { ClassName = ItemSkin.PowerupBottleClass, TeamNumber = team },
            [Player(team, Record(ItemSkin.PowerupBottleClass, item) with { NumCharges = charges })]);

    /// <summary>`s_WearableStateInfos[ m_nState ].m_nSkinOffset` into its style's four families, whatever the team.</summary>
    [TestCase(0, 1, ExpectedResult = 4)]
    [TestCase(1, 1, ExpectedResult = 5)]
    [TestCase(2, 1, ExpectedResult = 6)]
    [TestCase(3, 1, ExpectedResult = 7)]
    [TestCase(11, 1, ExpectedResult = 7)]
    [TestCase(1, null, ExpectedResult = 1021)]
    public int Of_ACampaignBadge_IsItsStateWithinItsStyle(int state, int? style) =>
        Skins().Of(
            Wearable(Plain) with { ClassName = ItemSkin.CampaignItemClass },
            [Player(Blu, Record(ItemSkin.CampaignItemClass, Plain, style) with { CampaignState = state })]);

    /// <summary>The hands and the weapon alike; blue's style names no view model skin, so its world one stands.</summary>
    [TestCase(Golden, Red, "CTFShovel", ExpectedResult = 10)]
    [TestCase(Golden, Blu, "CTFShovel", ExpectedResult = 9)]
    [TestCase(Plain, Blu, "CTFShovel", ExpectedResult = HeldWire)]
    [TestCase(Plain, Red, "CTFWrench", ExpectedResult = 0)]
    [TestCase(Plain, Blu, "CTFWrench", ExpectedResult = 1)]
    [TestCase(Plain, 1, "CTFWrench", ExpectedResult = HeldWire)]
    [TestCase(Golden, Red, null, ExpectedResult = HeldWire)]
    public int ViewModel_ByItemThenScriptThenWire_IsGetSkins(int item, int team, string? weapon) =>
        Skins().ViewModel(Held(item, weapon), Player(team));

    [Test]
    public void ViewModel_WithNoOwnerHere_IsTheWires() => Skins().ViewModel(Held(Golden, "CTFShovel"), null).ShouldBe(HeldWire);

    [Test]
    public void Attachment_ABloodyKatana_IsBloodyWhereItsHandsAreNot()
    {
        ItemSkin skins = Skins();
        SceneViewmodel katana = Held(Golden, ItemSkin.KatanaClass) with { WeaponIsBloody = true };

        (skins.Attachment(katana, Player(Blu)), skins.ViewModel(katana, Player(Blu)), skins.Attachment(katana with { WeaponIsBloody = false }, Player(Blu)))
            .ShouldBe((3, 9, 9));
    }

    /// <summary>`pAttachment->m_nSkin = pItem->GetSkin()` (`c_tf_player.cpp:10239`), through the corpse's draw list.</summary>
    [Test]
    public void Corpse_WornItems_KeepTheirOwnSkins()
    {
        SceneItem golden = Record("CTFWearable", Golden);
        SceneRagdoll corpse = new(
            20, Serial: 1, PlayerClass: 1, Team: Blu, 0f, 0f, 0f, Gib: false, Burning: false, FeignDeath: false, WasDisguised: false,
            FirstTick: 100, LastTick: 200, PlayerIndex: Owner)
        {
            Worn =
            [
                new SceneWornItem("models/golden.mdl", Golden, Item: golden) { OwnTeam = Blu },
                new SceneWornItem("models/shell.mdl", Plain, Item: Record("CTFWearable", Plain), AssociatedWeapon: golden),
                new SceneWornItem("models/canteen.mdl", Plain, Item: Record(ItemSkin.PowerupBottleClass, Plain)),

                // The canteen a set makes a base one through its wearer's own list.
                new SceneWornItem("models/set.mdl", Plain, Item: Record(ItemSkin.PowerupBottleClass, Plain))
                {
                    WearerAttributes = [new EconAttributeValue(WeaponModeIndex, BitConverter.SingleToInt32Bits(1f))],
                },

                // A disguise's gear: its weapon's skin for the disguise's team, its own for its own.
                new SceneWornItem("models/disguise-shell.mdl", Plain, Item: Record("CTFWearable", Plain), AssociatedWeapon: golden) { WearerTeam = Red, OwnTeam = Blu },
                new SceneWornItem("models/disguise-hat.mdl", Golden, Item: golden) { WearerTeam = Blu, OwnTeam = Red },

                // A red wearer's: a team never sent is 0, which is not red, and one not held is his.
                new SceneWornItem("models/unsent.mdl", Plain, Item: Record("CTFWearable", Plain)) { WearerTeam = Red },
                new SceneWornItem("models/unheld.mdl", Plain) { WearerTeam = Red },
            ],
        };
        List<SceneProp> scene = [];

        RagdollProps.Fill([corpse], tick: 150d, _ => "models/player/scout.mdl", scene, skins: Skins());

        scene.ConvertAll(static prop => (prop.ModelPath, prop.Pose.Skin)).ShouldBe(
            [
                ("models/player/scout.mdl", 1), ("models/golden.mdl", 9), ("models/shell.mdl", 9), ("models/canteen.mdl", 0),
                ("models/set.mdl", 1), ("models/disguise-shell.mdl", 8), ("models/disguise-hat.mdl", 8),
                ("models/unsent.mdl", 1), ("models/unheld.mdl", 0),
            ]);
    }

    /// <summary>The last hop: `MomentScene` hands the rule to the draw list, and an instance carries its answer.</summary>
    [Test]
    public void Build_AStyledWeapon_ReachesTheDrawnInstanceWithItsItemsSkin()
    {
        // Ten families, each swapping the model's one material for its own number.
        PropModels.ModelFrames frames = WeaponModelsPaintKitsConformanceTests.Frames() with
        {
            SkinSwaps = [.. Enumerable.Range(0, 10).Select(static family => new Dictionary<int, int> { [0] = family })],
        };
        EntityModelSet models = new() { Geometry = _ => frames };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger()) { Weapons = Weapons() };
        SceneProp golden = Weapon(Golden);
        List<ModelInstance> instances = [];

        scene.Build([Player(Blu)], [golden], default);
        models.Add([golden], _ => frames);
        models.Instances([golden], instances);

        instances.ShouldHaveSingleItem().SkinSwap.ShouldNotBeNull()[0].ShouldBe(9);
    }

    [Test]
    public void Skins_WithNoItemSchema_IsNull() => new WeaponModels(static _ => null, new RecordingLogger()).Skins.ShouldBeNull();

    private static ItemSkin Skins() => Weapons().Skins.ShouldNotBeNull();

    internal static WeaponModels Weapons() => new(Files, new RecordingLogger());

    private static ScenePlayer Player(int team, params SceneItem[] items) =>
        new(Owner, 0f, 0f, 0f, Team: team, Health: 125, PlayerClass: 1) { Items = items };

    internal static SceneProp Weapon(int item) =>
        new(Item, "models/x.mdl", SceneModelKind.Studio, new ScenePose { Skin = Wire, Scale = 1f })
        {
            ClassName = "CTFScatterGun",
            OwnedBy = Owner,
            WeaponState = 2,
            ItemDefinitionIndex = item,
            Econ = Styled(1),
        };

    internal static SceneProp Wearable(int item) => Weapon(item) with { ClassName = "CTFWearable", WeaponState = null, TfWearable = true };

    private static SceneItem Record(string className, int item, int? style = 1) =>
        new(Item, className, item, Styled(style), IsWeapon: false);

    internal static SceneViewmodel Held(int item, string? weapon) =>
        new("models/v.mdl", 0, 1f, Owner, 0, WeaponItem: item, WeaponClassName: weapon, WeaponEcon: Styled(1)) { Skin = HeldWire };

    private static EconAttributeWire Styled(int? style) => new(
        style is { } value ? [new EconAttributeValue(StyleIndex, BitConverter.SingleToInt32Bits(value))] : [], [], HasValidItemId: true);

    private static byte[]? Files(string path) => path switch
    {
        "scripts/items/items_game.txt" => Encoding.UTF8.GetBytes(Schema),
        "scripts/tf_weapon_wrench.txt" => Encoding.UTF8.GetBytes("""WeaponData { "HasTeamSkins_Viewmodel" "1" }"""),
        "scripts/tf_weapon_shovel.txt" => Encoding.UTF8.GetBytes("""WeaponData { "printname" "x" }"""),
        _ => null,
    };

    private const string Schema = """
        "items_game"
        {
            "attributes"
            {
                "542" { "name" "item style override" "attribute_class" "item_style_override" }
                "144" { "name" "lunchbox adds minicrits" "attribute_class" "set_weapon_mode" "description_format" "value_is_additive" }
            }
            "items"
            {
                "300"
                {
                    "name" "Golden"
                    "model_player" "models/weapons/c_models/c_golden.mdl"
                    "visuals"
                    {
                        "styles"
                        {
                            "0" { "skin" "0" }
                            "1" { "skin_red" "8" "skin_blu" "9" "v_skin_red" "10" }
                        }
                    }
                }
                "301" { "name" "Plain" }
                "302" { "name" "Base canteen" "static_attrs" { "lunchbox adds minicrits" "1" } }
            }
        }
        """;
}
