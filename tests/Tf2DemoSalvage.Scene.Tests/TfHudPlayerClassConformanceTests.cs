using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFHudPlayerClass` and `CTFClassImage` (game/client/tf/tf_hud_playerstatus.cpp:89-562, :1121).</summary>
/// <remarks>
/// A synthetic `HudPlayerClass.res` in the shipped file's shape, at 640×480 so a proportional value is itself. Every
/// glyph is 10 wide and 12 tall (<see cref="TextRecorder"/>). The local player is entity 1.
/// </remarks>
public sealed class TfHudPlayerClassConformanceTests
{
    private const int Red = 2;
    private const int Blu = 3;
    private const int Soldier = 3;
    private const int Scout = 1;
    private const int Medic = 5;
    private const int Spy = 8;
    private const int Disguised = 1 << 3;
    private const int Stealthed = 1 << 4;

    private const string Res = """
        "Resource/UI/HudPlayerClass.res"
        {
            "HudPlayerClass" { "ControlName" "EditablePanel" "xpos" "0" "ypos" "0" "wide" "f0" "tall" "480" }
            "PlayerStatusClassImage" { "ControlName" "CTFClassImage" "xpos" "25" "ypos" "r88" "zpos" "2" "wide" "75" "tall" "75" "image" "../hud/class_scoutred" "scaleImage" "1" }
            "PlayerStatusSpyImage" { "ControlName" "CTFImagePanel" "xpos" "3" "ypos" "r67" "zpos" "2" "wide" "55" "tall" "55" "image" "../hud/class_spyred" "scaleImage" "1" }
            "PlayerStatusSpyOutlineImage" { "ControlName" "CTFImagePanel" "xpos" "3" "ypos" "r67" "zpos" "7" "wide" "55" "tall" "55" "visible" "0" "image" "../hud/class_spy_outline" "scaleImage" "1" }
            "PlayerStatusClassImageBG" { "ControlName" "CTFImagePanel" "xpos" "9" "ypos" "r60" "zpos" "1" "wide" "100" "tall" "50" "image" "../hud/character_red_bg" "scaleImage" "1" }
            "classmodelpanel" { "ControlName" "CTFPlayerModelPanel" "xpos" "-1" "ypos" "r230" "zpos" "2" "wide" "110" "tall" "230" "fov" "23" "model" { "force_pos" "1" "angles_y" "180" "origin_x" "340" } }
            "classmodelpanelBG" { "ControlName" "CTFImagePanel" "xpos" "-1" "ypos" "r60" "zpos" "1" "wide" "109" "tall" "50" "visible" "1" "image" "../hud/character_red_bg_clipped" "scaleImage" "1" }
            "CarryingWeapon"
            {
                "ControlName" "EditablePanel" "xpos" "20" "ypos" "r27" "zpos" "100" "wide" "500" "tall" "28"
                "CarryingBackground" { "ControlName" "CTFImagePanel" "xpos" "0" "ypos" "0" "wide" "500" "tall" "28" "image" "../hud/color_panel_brown" "scaleImage" "1" }
                "CarryingLabel" { "ControlName" "CExLabel" "xpos" "5" "ypos" "3" "zpos" "1" "wide" "200" "tall" "12" "textAlignment" "North-West" "labelText" "%carrying%" }
                "CarryingLabelDropShadow" { "ControlName" "CExLabel" "xpos" "6" "ypos" "4" "wide" "200" "tall" "12" "fgcolor_override" "1 2 3 255" "labelText" "%carrying%" }
                "OwnerLabel" { "ControlName" "Label" "xpos" "5" "ypos" "12" "wide" "200" "tall" "12" "textAlignment" "North-West" }
            }
        }
        """;

    [TestCase(Blu, 2, 0, "../hud/class_sniperblue")]
    [TestCase(Red, Spy, 1, "../hud/class_spyred_halfcloak")]
    [TestCase(Red, Spy, 2, "../hud/class_spyred_cloak")]
    [TestCase(0, 4, 0, "../hud/class_demored")]
    [TestCase(1, 9, 0, "../hud/class_engired")]
    [TestCase(Blu, 10, 0, "../hud/class_scoutblue")]
    public void SetClass_TeamClassAndCloak_NameTheImage(int team, int playerClass, int cloak, string image)
    {
        TfClassImage classImage = new(null, "Image");

        classImage.SetClass(team, playerClass, cloak);

        classImage.ImageName.ShouldBe(image);
    }

    [Test]
    public void SetClass_NoClass_SetsNothing()
    {
        TfClassImage classImage = new(null, "Image");
        classImage.SetImage("before");

        classImage.SetClass(Blu, 0, 0);

        classImage.ImageName.ShouldBe("before", "an empty name is not set (:1147)");
    }

    [Test]
    public void Think_WithinHalfASecond_DoesNotReadAgain()
    {
        (_, TfHudPlayerClass panel, _) = Built();

        panel.Think(State(Local(Red, Soldier), curTime: 10f));
        panel.ClassImage.ImageName.ShouldBe("../hud/class_soldierred");

        panel.Think(State(Local(Red, Scout), curTime: 10.49f));
        panel.ClassImage.ImageName.ShouldBe("../hud/class_soldierred", "m_flNextThink is 10.5");

        panel.Think(State(Local(Red, Scout), curTime: 10.5f));
        panel.ClassImage.ImageName.ShouldBe("../hud/class_scoutred", "10.5 is not > 10.5");
    }

    [Test]
    public void Think_UsePlayerModelOff_TakesTheTwoDimensionalPath()
    {
        (_, TfHudPlayerClass panel, _) = Built();

        default(HudConVars).GetBool("cl_hud_playerclass_use_playermodel").ShouldBeTrue("defaults to 1 (:39)");
        panel.Think(State(Local(Blu, Medic), curTime: 1f));

        panel.PlayerModelPanel.Visible.ShouldBeFalse("the 2D branch hides the model panel (:278)");
        panel.ClassImage.Visible.ShouldBeTrue();
        panel.ClassImageBackground.Visible.ShouldBeTrue();
        panel.PlayerModelPanelBackground.Visible.ShouldBeFalse("the 2D branch hides the model panel's background (:280)");
        panel.SpyImage.Visible.ShouldBeFalse();
    }

    [Test]
    public void Think_SpyHalfwayDecloaked_ShowsTheHalfCloakImage()
    {
        (_, TfHudPlayerClass panel, _) = Built();

        // Stealthed with 0.5 s left on the SERVER's clock: invisibility 0.5 — above 0.1, not above 0.9 — cloak level 1.
        ScenePlayer spy = Local(Red, Spy, Stealthed) with { InvisChangeCompleteTime = 20.5f };

        panel.Think(State(spy, curTime: 3f) with { ServerTime = 20f });

        panel.ClassImage.ImageName.ShouldBe("../hud/class_spyred_halfcloak");
    }

    [Test]
    public void Think_SpyDisguised_ShowsTheDisguiseAndTheSpyImage()
    {
        (_, TfHudPlayerClass panel, _) = Built();

        ScenePlayer spy = Local(Red, Spy, Disguised) with { DisguiseClass = Medic, DisguiseTeam = Blu };

        // The first think records the class; `m_nClass == TF_CLASS_SPY` is then what lets a disguise alone refresh it.
        panel.Think(State(spy, curTime: 1f));

        panel.SpyImage.Visible.ShouldBeTrue();
        panel.ClassImage.ImageName.ShouldBe("../hud/class_medicblue");
        panel.CarryingWeaponPanel!.Visible.ShouldBeFalse("hidden while disguised — the panels overlap (:308)");
    }

    /// <remarks>
    /// `CEconItemLocalizedFullNameGenerator( provider, def, GetItemQuality() )` (tf_hud_playerstatus.cpp:323): the quality lands
    /// in `bUseProperName` and the name is the definition's at `AE_UNIQUE` (econ_item_description.h:354, .cpp:3814-3820), so
    /// quality 6 takes the article and quality 0 does not. Either is shorter than the owner line, so the width is the owner's.
    /// </remarks>
    [TestCase(6, "The Gun")]
    [TestCase(0, "Gun")]
    public void Think_HoldingAnotherPlayersWeapon_SizesTheBackgroundToTheLongerLabel(int quality, string carrying)
    {
        (HudViewport viewport, TfHudPlayerClass panel, _) = Built();
        viewport.Items = ItemSchema.Read(Encoding.UTF8.GetBytes("""
            "items_game" { "items" { "13" { "name" "The Gun" "item_name" "#Gun" "propername" "1" } } }
            """));

        ScenePlayer local = Local(Red, Soldier) with { ActiveWeapon = 30, WeaponItem = 13, WeaponAccountId = 200u, WeaponQuality = quality };
        ScenePlayer owner = new(2, 0f, 0f, 0f, Team: Red, Health: 100, PlayerClass: Scout);
        HudState state = State(local, curTime: 1f) with
        {
            Players = [local, owner],
            AccountIds = new Dictionary<int, uint> { [1] = 100u, [2] = 200u },
            Names = new Dictionary<int, string> { [2] = "Bob" },
        };

        panel.Think(state);

        panel.CarryingWeaponPanel!.Visible.ShouldBeTrue();
        panel.CarryingWeaponPanel.DialogVariable("carrying").ShouldBe(carrying);
        panel.CarryingOwnerLabel!.Text.ShouldBe("Dropped by Bob");

        // "Dropped by Bob" is 14 glyphs, 140 wide, against the name's 70 or 30: 140 + 5 × 2.
        panel.CarryingBackground!.Wide.ShouldBe(150);

        // The owner label's y 12 and its tall, 12, plus YRES( 2 ), 2 at 480.
        panel.CarryingBackground.Tall.ShouldBe(26);
        panel.CarryingLabel!.FgColor.ShouldBe(((byte)201, (byte)188, (byte)162, (byte)255), "no rarity: TanLight (:328)");
    }

    /// <summary>
    /// The name's shadow is the black its `fgcolor_override` asks for, after a second load too: the file's controls are made anew at each (:151, :170),
    /// so their scheme and its override come after their settings (B1387).
    /// </summary>
    [Test]
    public void ApplySchemeSettings_TheCarriedNamesShadow_IsBlackAtEveryLoad()
    {
        (HudViewport viewport, TfHudPlayerClass panel, _) = Built();

        for (int load = 0; load < 2; load++)
        {
            VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
            VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);

            panel.CarryingWeaponPanel!.FindChildByName("CarryingLabelDropShadow").ShouldNotBeNull().FgColor
                .ShouldBe(((byte)1, (byte)2, (byte)3, (byte)255), $"load {load}");
            panel.InvalidateLayout(reloadScheme: true);
        }
    }

    [Test]
    public void Think_HoldingAnotherPlayersWeaponWithNoDefinition_NamesNothing()
    {
        // An unsent `m_iItemDefinitionIndex` is no definition, and no definition names "" (econ_item_description.cpp:628-632);
        // reading it as 0 would name item 0.
        (HudViewport viewport, TfHudPlayerClass panel, _) = Built();
        viewport.Items = ItemSchema.Read(Encoding.UTF8.GetBytes("""
            "items_game" { "items" { "0" { "name" "The Bat" "item_name" "#Gun" } } }
            """));

        ScenePlayer local = Local(Red, Soldier) with { ActiveWeapon = 30, WeaponItem = null, WeaponAccountId = 200u, WeaponQuality = 6 };
        ScenePlayer owner = new(2, 0f, 0f, 0f, Team: Red, Health: 100, PlayerClass: Scout);

        panel.Think(State(local, curTime: 1f) with { Players = [local, owner], AccountIds = new Dictionary<int, uint> { [1] = 100u, [2] = 200u } });

        panel.CarryingWeaponPanel!.DialogVariable("carrying").ShouldBe(string.Empty);
    }

    /// <summary>A layout without the name's label hides the panel, which its `.res` shows (:318, :371, :388).</summary>
    [Test]
    public void Think_HoldingAnotherPlayersWeaponInALayoutWithoutTheNamesLabel_HidesTheCarryingPanel()
    {
        (_, TfHudPlayerClass panel, _) = Built(res: Res.Replace("\"CarryingLabel\" {", "\"Renamed\" {", System.StringComparison.Ordinal));
        panel.CarryingLabel.ShouldBeNull();
        panel.CarryingWeaponPanel!.Visible = true;

        panel.Think(State(Local(Red, Soldier) with { ActiveWeapon = 30, WeaponItem = 13, WeaponAccountId = 200u }, curTime: 1f) with
        {
            AccountIds = new Dictionary<int, uint> { [1] = 100u },
        });

        panel.CarryingWeaponPanel.Visible.ShouldBeFalse();
    }

    [Test]
    public void Think_HoldingOwnWeapon_HidesTheCarryingPanel()
    {
        (_, TfHudPlayerClass panel, _) = Built();

        ScenePlayer local = Local(Red, Soldier) with { ActiveWeapon = 30, WeaponItem = 13, WeaponAccountId = 100u };
        panel.Think(State(local, curTime: 1f) with { AccountIds = new Dictionary<int, uint> { [1] = 100u } });

        panel.CarryingWeaponPanel!.Visible.ShouldBeFalse();
    }

    [Test]
    public void HandleGameEvent_LocalPostInventoryApplication_HidesTheTwoDimensionalImages()
    {
        (_, TfHudPlayerClass panel, _) = Built();
        HudState state = State(Local(Red, Soldier), curTime: 1f, usePlayerModel: true);
        Dictionary<int, PlayerInfo> roster = new() { [1] = new PlayerInfo("Me", 7, "[U:1:1]", 1, false, false) };

        panel.Think(state);
        panel.PlayerModelPanel.Visible.ShouldBeTrue("the 3D branch (:269)");
        panel.ClassImage.Visible = true;
        panel.HandleGameEvent(new SceneGameEvent(0, "post_inventory_application", new Dictionary<string, object?> { ["userid"] = 8 }, roster) { Read = 0 }, state);
        panel.ClassImage.Visible.ShouldBeTrue("another player's inventory is not a refresh");

        // `UpdateModelPanel` with `m_bUsePlayerModel` on hides the old UI (:436-442) whether or not a model panel exists.
        panel.HandleGameEvent(new SceneGameEvent(0, "post_inventory_application", new Dictionary<string, object?> { ["userid"] = 7 }, roster) { Read = 0 }, state);
        (panel.ClassImage.Visible, panel.ClassImageBackground.Visible, panel.SpyImage.Visible).ShouldBe((false, false, false));
    }

    [Test]
    public void HandleGameEvent_LocalPlayerPickupWeapon_RefreshesTheModelPanel()
    {
        (_, TfHudPlayerClass panel, _) = Built();
        HudState state = State(Local(Red, Soldier), curTime: 1f, usePlayerModel: true);

        panel.Think(state);
        panel.ClassImage.Visible = true;

        // `else if ( FStrEq( "localplayer_pickup_weapon", pszEventName ) ) UpdateModelPanel();` (tf_hud_playerstatus.cpp:558-560).
        panel.HandleGameEvent(new SceneGameEvent(0, "localplayer_pickup_weapon", new Dictionary<string, object?>(), new Dictionary<int, PlayerInfo>()) { Read = 0 }, state);
        panel.ClassImage.Visible.ShouldBeFalse("UpdateModelPanel hides the 2D image (:436-442)");
    }

    [Test]
    public void LocalPlayerChangeDisguise_ASpyPuttingOnADisguise_FiresDisguised()
    {
        ScenePlayer plain = Local(Red, Spy);
        ScenePlayer disguised = Local(Red, Spy, Disguised) with { DisguiseClass = Medic };

        TfHudPlayerClass.LocalPlayerChangeDisguise(plain, disguised).ShouldBe(true);
        TfHudPlayerClass.LocalPlayerChangeDisguise(disguised, plain).ShouldBe(false);
        TfHudPlayerClass.LocalPlayerChangeDisguise(disguised, disguised).ShouldBeNull("nothing changed");
        TfHudPlayerClass.LocalPlayerChangeDisguise(plain with { PlayerClass = Soldier }, disguised).ShouldBeNull("only a spy's old class fires it");
    }

    [Test]
    public void PaintTraverse_TheHudTree_DrawsTheClassImageQuad()
    {
        (HudViewport viewport, TfHudPlayerClass _, VguiContext context) = Built();
        HudState state = State(Local(Red, Soldier), curTime: 1f);
        TextRecorder surface = new();

        viewport.Think(state);
        VguiLayout.SolveTraverse(viewport, context);
        VguiLayout.SolveTraverse(viewport, context);
        viewport.PaintTraverse(surface, context);

        // At (25, 480 − 88) 75 square, scaled to the panel: the texture then its rectangle in panel space.
        int texture = surface.Calls.IndexOf("texture vgui/../hud/class_soldierred");
        texture.ShouldBeGreaterThanOrEqualTo(0, string.Join(" | ", surface.Calls.Where(call => call.StartsWith("texture", System.StringComparison.Ordinal))));
        surface.Calls[texture + 1].ShouldBe("textured 0 0 75 75");
    }

    private static ScenePlayer Local(int team, int playerClass, int conditions = 0) =>
        new(1, 0f, 0f, 0f, Team: team, Health: 100, PlayerClass: playerClass, Conditions: new PlayerConditions(conditions, 0, 0, 0, 0));

    /// <summary>The state, with `cl_hud_playerclass_use_playermodel` as the watcher set it — 0 takes the 2D class image.</summary>
    private static HudState State(ScenePlayer local, float curTime, bool usePlayerModel = false)
    {
        string setting = usePlayerModel ? "1" : "0";

        return new(true, true, 0, 100, true, 100, 150, curTime, local.Team ?? 0, LocalIndex: 1, Players: [local], ServerTime: curTime,
            ConVars: new HudConVars(null, name => name == "cl_hud_playerclass_use_playermodel" ? setting : null));
    }

    [Test]
    public void PaintTraverse_UsePlayerModelOn_PaintsTheClassModelInItsTeamSkin()
    {
        // tf_hud_playerstatus.cpp:269-273, :479-512: the 3D branch dresses `classmodelpanel`, and CPotteryWheelPanel::Paint
        // draws it in the vgui paint order; SetTeam( BLU ) picks skin row 1 (tf_playermodelpanel.cpp:1244).
        IReadOnlyDictionary<int, int> red = new Dictionary<int, int> { [0] = 10 };
        IReadOnlyDictionary<int, int> blue = new Dictionary<int, int> { [0] = 11 };
        ClassModelCache cache = new(new PropModels.ModelFrames(
            [], new Dictionary<int, (int, int, float)>(), [], [],
            Skinned: SyntheticSkinnedModel.WithActivities(("stand_primary", "ACT_MP_STAND_PRIMARY")),
            SkinSwaps: [red, blue]));
        (HudViewport viewport, _, VguiContext context) = Built(cache);

        viewport.Items = ItemSchema.Read(Encoding.UTF8.GetBytes("""
            "items_game" { "items" { "18" { "item_slot" "primary" "baseitem" "1" "used_by_classes" { "soldier" "1" } "model_player" "models/weapons/w_rocketlauncher.mdl" } } }
            """));
        viewport.ClassModels = PlayerClassModels.Read(path => path == "scripts/playerclasses/soldier.txt"
            ? Encoding.UTF8.GetBytes("\"PlayerClass\" { \"model\" \"models/player/soldier.mdl\" }")
            : null);

        HudState state = State(Local(Blu, Soldier), curTime: 1f, usePlayerModel: true);
        VguiModelPanelConformanceTests.RecordingModelSurface surface = new();

        viewport.Think(state);
        VguiLayout.SolveTraverse(viewport, context);
        VguiLayout.SolveTraverse(viewport, context);
        viewport.PaintTraverse(surface, context);

        IReadOnlyList<ModelInstance> models = surface.Draws.ShouldHaveSingleItem().Models;
        models[0].ModelPath.ShouldBe("models/player/soldier.mdl");
        models[0].SkinSwap.ShouldBe(blue);
        models[1].ModelPath.ShouldBe("models/weapons/w_rocketlauncher.mdl", "the base primary (tf_playermodelpanel.cpp:291)");
    }

    /// <summary>One model answered for every path, with no bodygroups.</summary>
    private sealed class ClassModelCache(PropModels.ModelFrames frames) : IMdlCache
    {
        public PropModels.ModelFrames? FindMdl(string path) => frames;

        public int FindBodygroup(string modelPath, string group) => -1;

        public int SetBodygroup(string modelPath, int group, int value, int body) => body;
    }

    private static (HudViewport Viewport, TfHudPlayerClass Panel, VguiContext Context) Built(IMdlCache? mdlCache = null, string res = Res)
    {
        VguiContext context = Context(res);
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context };
        // `HudLayout.res` gives `HudPlayerStatus` the whole screen.
        TfHudPlayerStatus status = new(viewport, mdlCache ?? new EntityModelSet()) { Wide = 640, Tall = 480 };

        VguiLayout.SolveTraverse(viewport, context);
        VguiLayout.SolveTraverse(viewport, context);

        return (viewport, status.PlayerClass, context);
    }

    private static VguiContext Context(string res)
    {
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes("""
                Scheme
                {
                    Colors { "TanLight" "201 188 162 255" }
                    BaseSettings { "Label.TextColor" "10 20 30 255" }
                    Borders { }
                    Fonts { "Default" { "1" { "name" "Arial" "tall" "12" } } }
                }
                """),
            "scheme.res",
            _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);
        VguiSchemeFonts fonts = VguiSchemeFonts.Load(scheme, new VguiFontManager(new FakeGdi()), _ => null, "english", 480);
        Dictionary<string, byte[]> files = new() { ["resource/UI/HudPlayerClass.res"] = Encoding.UTF8.GetBytes(res) };
        Dictionary<string, string> strings = new()
        {
            ["TF_WhoDropped"] = "Dropped by %s1",
            ["ItemNameFormat"] = "%s1%s2",
            ["ItemNameNormalOrUniqueQualityFormat"] = "%s1",
            ["TF_Unique_Prepend_Proper"] = "The ",
            ["Gun"] = "Gun",
        };

        return new VguiContext(colours, VguiBorders.Load(scheme, colours, 480), scheme.Find("Fonts")!, 640, 480, "english", fonts)
        {
            Surface = new TextRecorder(),
            Read = files.GetValueOrDefault,
            Localize = strings.GetValueOrDefault,
        };
    }
}
