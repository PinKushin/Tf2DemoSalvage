using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudMenuEngyBuild`, `CHudMenuEngyDestroy` and `CHudMenuSpyDisguise` (tf_hud_menu_engy_build.cpp, tf_hud_menu_engy_destroy.cpp, tf_hud_menu_spy_disguise.cpp), B1309.</summary>
public sealed class TfHudBuilderMenusConformanceTests
{
    private const string Objects =
        "objects { OBJ_SENTRYGUN { Cost 130 } OBJ_DISPENSER { Cost 100 } OBJ_TELEPORTER { Cost 50 } }";

    private readonly List<string> _read = [];

    [SetUp]
    public void Forget() => _read.Clear();

    /// <summary>Each place by what he has and can pay (:523-579): what stands, what 60 metal does not buy, what it does; and what each costs.</summary>
    [Test]
    public void Build_HisSentryStands_SaysWhichHeCanHave()
    {
        HudViewport viewport = Viewport();
        TfHudMenuEngyBuild menu = Shown(new TfHudMenuEngyBuild(viewport), viewport);
        menu.ShouldDraw(State()).ShouldBeFalse();
        menu.ShouldDraw(Holding(BuilderMenus.Build, metal: 60, Sentry())).ShouldBeTrue();
        Ways(menu).ShouldBe(["already_built_item_1", "cant_afford_item_2", "active_item_3", "active_item_4"]);
        Costs(menu).ShouldBe(["130", "100", "50", "50"]);
        menu.DialogVariable("lastinv").ShouldBe("Q");

        // A blueprint is not built, and one he carries can be again (tf_player_shared.cpp:11350).
        menu.ShouldDraw(Holding(BuilderMenus.Build, metal: 200, Sentry() with { Placing = true })).ShouldBeTrue();
        Ways(menu)[0].ShouldBe("active_item_1");
        menu.ShouldDraw(Holding(BuilderMenus.Build, metal: 200, Sentry() with { Carried = true }));
        Ways(menu)[0].ShouldBe("active_item_1");
        menu.ShouldDraw(Holding(BuilderMenus.Destroy)).ShouldBeFalse();
    }

    /// <summary>`CalculateObjectCost` (tf_player_shared.cpp:11519): 30 less for a mini-sentry, a share for a teleporter, and nothing before a wave.</summary>
    [TestCase("wrench_builds_minisentry", 1f, "100 100 50 50")]
    [TestCase("mod_teleporter_cost", 0.5f, "130 100 25 25")]
    [TestCase("building_cost_reduction", 60f, "60 60 60 60")]
    [TestCase("setup", 0f, "0 0 0 0")]
    [TestCase("waves", 0f, "0 0 0 0")]
    [TestCase("cheap", 0f, "0 0 0 0")]
    public void Build_WhatChangesTheCost_IsInIt(string what, float value, string costs)
    {
        HudViewport viewport = Viewport();
        viewport.PlayerAttribute = (_, name, plain) => name == what ? value : plain;
        TfHudMenuEngyBuild menu = Shown(new TfHudMenuEngyBuild(viewport), viewport);
        HudState state = Holding(BuilderMenus.Build);
        menu.ShouldDraw(what switch
        {
            "setup" => state with { Rules = new SceneGameRules(true, 0, false) { Setup = true } },
            "waves" => state with { Rules = new SceneGameRules(true, 0, false), Wave = new SceneWave([], 1, 7, 0, true, 0) },
            "cheap" => With(state, "tf_cheapobjects", "1"),
            _ => state,
        }).ShouldBeTrue();
        string.Join(' ', Costs(menu)).ShouldBe(costs);
    }

    /// <summary>A cheat's free buildings are free before what an item takes off (tf_shareddefs.cpp:1561, tf_player_shared.cpp:11533).</summary>
    [Test]
    public void Build_FreeWithAMiniSentry_CostsLessThanNothing()
    {
        HudViewport viewport = Viewport();
        viewport.PlayerAttribute = static (_, name, plain) => name == "wrench_builds_minisentry" ? 1f : plain;
        TfHudMenuEngyBuild menu = Shown(new TfHudMenuEngyBuild(viewport), viewport);
        menu.ShouldDraw(With(Holding(BuilderMenus.Build), "tf_cheapobjects", "1"));
        string.Join(' ', Costs(menu)).ShouldBe("-30 0 0 0");
    }

    /// <summary>Where upgrades let him have a second sentry the first's place stays open until he has it (tf_player_shared.cpp:11356-11396).</summary>
    [TestCase(1f, false, "active_item_1")]
    [TestCase(1f, true, "already_built_item_1")]
    [TestCase(0f, false, "already_built_item_1")]
    public void Build_ASecondSentryBought_LeavesItsPlaceOpen(float bought, bool second, string way)
    {
        HudViewport viewport = Viewport();
        viewport.PlayerAttribute = (_, name, plain) => name == "engy_disposable_sentries" ? bought : plain;
        TfHudMenuEngyBuild menu = Shown(new TfHudMenuEngyBuild(viewport), viewport);
        SceneBuilding[] his = second ? [Sentry(), Sentry() with { EntityIndex = 51, ObjectMode = 1, DisposableBuilding = true }] : [Sentry()];
        menu.ShouldDraw(Holding(BuilderMenus.Build, metal: 200, his) with { Rules = new SceneGameRules(true, 0, false) });
        Ways(menu)[0].ShouldBe(way);
    }

    /// <summary>What a training map does not let him build or blow up (tf_hud_menu_engy_build.cpp:821, tf_hud_menu_engy_destroy.cpp:288).</summary>
    [Test]
    public void Menus_InTraining_AskWhatItLetsHim()
    {
        HudViewport viewport = Viewport();
        TfHudMenuEngyBuild build = Shown(new TfHudMenuEngyBuild(viewport), viewport);
        TfHudMenuEngyDestroy destroy = Shown(new TfHudMenuEngyDestroy(viewport), viewport);
        HudState state = Holding(BuilderMenus.Build | BuilderMenus.Destroy, metal: 200, Sentry() with { ObjectType = SceneBuilding.Dispenser }) with
        {
            Rules = default(SceneGameRules) with { InTraining = true },
        };
        build.ShouldDraw(With(state, "training_can_build_tele_exit", "0"));
        Ways(build).ShouldBe(["active_item_1", "already_built_item_2", "active_item_3", "unavailable_item_4"]);
        destroy.ShouldDraw(state);
        Ways(destroy).ShouldBe(["inactive_item_1", "active_item_2", "inactive_item_3", "inactive_item_4"]);
        destroy.ShouldDraw(With(state, "training_can_destroy_buildings", "0"));
        Ways(destroy).ShouldAllBe(static way => way.StartsWith("unavailable", StringComparison.Ordinal));
        VguiEditablePanel item = (VguiEditablePanel)destroy.FindChildByName("unavailable_item_1")!;
        (item.FindChildByName("NotBuiltLabel")!.Visible, item.FindChildByName("UnavailableLabel")!.Visible).ShouldBe((false, true));
    }

    /// <summary>An item that asks for another look has the files of that (:736), read as the menu opens, and nothing of the first look's (BuildGroup.cpp:998).</summary>
    [Test]
    public void Build_WithThePipBoy_ReadsItsFiles()
    {
        HudViewport viewport = Viewport();
        bool worn = false;
        viewport.PlayerAttribute = (_, name, plain) => name == "set_custom_buildmenu" && worn ? 1f : plain;
        TfHudMenuEngyBuild menu = Shown(new TfHudMenuEngyBuild(viewport), viewport);
        menu.ShouldDraw(Holding(BuilderMenus.Build));
        _read.ShouldContain("resource/UI/build_menu/tele_exit_cant_afford.res");
        _read.ShouldNotContain(static name => name.Contains("pipboy", StringComparison.Ordinal));
        menu.FindChildByName("Divider").ShouldNotBeNull();

        // `BUILDMENU_PIPBOY` is 1, and any other number the plain one (:172).
        viewport.PlayerAttribute = (_, name, plain) => name == "set_custom_buildmenu" ? (worn ? 1f : 2f) : plain;
        menu.ShouldDraw(State());
        menu.ShouldDraw(Holding(BuilderMenus.Build));
        _read.ShouldNotContain(static name => name.Contains("pipboy", StringComparison.Ordinal));
        worn = true;
        menu.ShouldDraw(State());
        menu.ShouldDraw(Holding(BuilderMenus.Build));
        _read.ShouldContain("resource/UI/build_menu/pipboy/HudMenuEngyBuild.res");
        _read.ShouldContain("resource/UI/build_menu/pipboy/sentry_active.res");
        menu.FindChildByName("Divider").ShouldBeNull();
        ((VguiLabel)((VguiEditablePanel)menu.FindChildByName("active_item_3")!).FindChildByName("NumberLabel")!).Text.ShouldBe("3");
    }

    /// <summary>While one is up what is of less account in "mid" is not (:641), and what is of more stays.</summary>
    [Test]
    public void ShouldDraw_WhileItIsUp_HidesTheLesser()
    {
        HudViewport viewport = Viewport();
        TfHudMenuEngyDestroy menu = Shown(new TfHudMenuEngyDestroy(viewport), viewport);
        TfHudChat lesser = new(viewport);
        TfWinPanel greater = new(viewport);
        menu.ShouldDraw(Holding(BuilderMenus.Destroy)).ShouldBeTrue();
        (viewport.IsRenderGroupLockedFor(lesser, "mid"), viewport.IsRenderGroupLockedFor(greater, "mid")).ShouldBe((true, false));
        menu.ShouldDraw(State());
        viewport.IsRenderGroupLockedFor(lesser, "mid").ShouldBeFalse();
    }

    /// <summary>After `spy_pda_reset` it shows the nine of the team it named (:607-625), and a seek has it open again.</summary>
    [TestCase(SceneTeams.Blu, "blue")]
    [TestCase(SceneTeams.Red, "red")]
    public void Disguise_AfterItsReset_ShowsThatTeamsNine(int team, string side)
    {
        HudViewport viewport = Viewport();
        TfHudMenuSpyDisguise menu = Shown(new TfHudMenuSpyDisguise(viewport), viewport);
        HudState state = Holding(BuilderMenus.Disguise) with { DisguiseMenuTeam = team };
        menu.ShouldDraw(state).ShouldBeTrue();
        menu.Children.Where(static panel => panel.Visible && panel.Name.StartsWith("class_item", StringComparison.Ordinal)).Select(static panel => panel.Name)
            .ShouldBe(Enumerable.Range(1, 9).Select(at => $"class_item_{side}_{at}"));

        // A seek to before it has RED's again.
        menu.ShouldDraw(state with { DisguiseMenuTeam = null }).ShouldBeTrue();
        (menu.FindChildByName("class_item_red_1")!.Visible, menu.FindChildByName("class_item_blue_1")!.Visible).ShouldBe((true, false));
        menu.SeekReset();
        viewport.IsRenderGroupLocked("mid").ShouldBeFalse();
        menu.ShouldDraw(state).ShouldBeTrue();
        viewport.IsRenderGroupLocked("mid").ShouldBeTrue();
    }

    /// <summary>
    /// Before any reset the Spy's nine are as the layout has them, RED's in TF2's whatever his team; each has its key, or
    /// with `tf_simple_disguise_menu` each three (:481); and none while he taunts (:169).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Disguise_InHisHand_ShowsRedsNine(bool simple)
    {
        HudViewport viewport = Viewport();
        TfHudMenuSpyDisguise menu = Shown(new TfHudMenuSpyDisguise(viewport), viewport);
        HudState state = With(Holding(BuilderMenus.Disguise), "tf_simple_disguise_menu", simple ? "1" : "0");
        viewport.SetState(state);
        menu.ShouldDraw(state).ShouldBeTrue();
        menu.Children.Where(static panel => panel.Visible && panel.Name.StartsWith("class_item", StringComparison.Ordinal)).Select(static panel => panel.Name)
            .ShouldBe(Enumerable.Range(1, 9).Select(static at => $"class_item_red_{at}"));
        VguiEditablePanel scout = (VguiEditablePanel)menu.FindChildByName("class_item_red_1")!;
        (scout.FindChildByName("NumberBg")!.Visible, scout.FindChildByName("NumberLabel")!.Visible, scout.FindChildByName("NewNumberLabel")!.Visible)
            .ShouldBe((!simple, !simple, false));
        (menu.FindChildByName("NumberBg2")!.Visible, menu.FindChildByName("NumberLabel3")!.Visible).ShouldBe((simple, simple));
        (menu.DialogVariable("lastinv"), menu.DialogVariable("disguiseteam"), menu.DialogVariable("reload")).ShouldBe(("Q", "< not bound >", "< Reload >"));
        menu.ShouldDraw(state with { Players = [Player() with { Conditions = new PlayerConditions(1 << PlayerConditions.Taunting, 0, 0, 0, 0) }] }).ShouldBeFalse();
    }

    private static SceneBuilding Sentry() => new(50) { ObjectType = SceneBuilding.Sentrygun, BuilderEntityIndex = 1, Health = 100, MaxHealth = 100, UpgradeLevel = 1 };

    private static ScenePlayer Player(int metal = 200) => new(1, 0f, 0f, 0f, 2, 125, 9, LifeState: 0) { Ammo = [0, 0, 0, metal] };

    private static HudState State() => new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1, Players: [Player()])
    {
        KeyLookupBinding = static command => command == "lastinv" ? "Q" : null,
    };

    private static HudState Holding(BuilderMenus menus, int metal = 200, params SceneBuilding[] buildings) =>
        State() with { BuilderMenus = menus, Players = [Player(metal)], Buildings = buildings };

    private static HudState With(HudState state, string name, string value) =>
        state with { ConVars = new HudConVars(asked => asked == name ? value : null, asked => asked == name ? value : null) };

    /// <summary>The panels that show, place by place.</summary>
    private static List<string> Ways(TfHudEngineerMenu menu) =>
        [.. menu.Children.Where(static panel => panel.Visible && panel.Name.Contains("_item_", StringComparison.Ordinal)).Select(static panel => panel.Name).OrderBy(static name => name[^1])];

    private static IEnumerable<string?> Costs(TfHudEngineerMenu menu) =>
        Enumerable.Range(1, 4).Select(at => ((VguiEditablePanel)menu.FindChildByName($"active_item_{at}")!).DialogVariable("metal"));

    private static T Shown<T>(T menu, HudViewport viewport)
        where T : VguiPanel
    {
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        return menu;
    }

    private HudViewport Viewport()
    {
        const string Item = "R { NumberLabel { ControlName CExLabel } NotBuiltLabel { ControlName CExLabel visible 1 } UnavailableLabel { ControlName CExLabel visible 0 } }";
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480,
            Scripts = new TfWeaponData(static name => name == "scripts/objects.txt" ? Encoding.UTF8.GetBytes(Objects) : null),
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(),
                Read = name =>
                {
                    _read.Add(name);
                    return name.EndsWith("HudMenuSpyDisguise.res", StringComparison.Ordinal)
                        ? Encoding.UTF8.GetBytes("R { " + string.Concat(Enumerable.Range(1, 9).Select(static at => $"class_item_red_{at} {{ visible 1 }} class_item_blue_{at} {{ visible 0 }} ")) + "}")
                        : Encoding.UTF8.GetBytes(name switch
                        {
                            "resource/UI/build_menu/HudMenuEngyBuild.res" => "R { Divider { ControlName ImagePanel } }",
                            _ when name.Contains("/HudMenu", StringComparison.Ordinal) => "R { }",
                            _ => Item,
                        });
                },
            },
        };
    }
}
