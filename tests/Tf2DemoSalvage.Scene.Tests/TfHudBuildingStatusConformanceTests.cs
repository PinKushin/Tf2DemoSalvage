using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudBuildingStatusContainer_Engineer`, `_Spy` and their items (tf_hud_building_status.cpp), B1309.</summary>
public sealed class TfHudBuildingStatusConformanceTests
{
    private const int Engineer = 9, Spy = 8;

    /// <summary>One under the other, 9 from the corner (:1465): the sentry, the dispenser, the teleporter's two ends, the second sentry (scripts/objects.txt).</summary>
    [Test]
    public void PerformLayout_HisBuildings_StandUnderOneAnother()
    {
        (TfHudEngineerBuildings hud, _) = Built();
        hud.Items.Select(static item => $"{item.ClassName} {item.X} {item.Y}").ShouldBe(
        [
            "CBuildingStatusItem_SentryGun 9 9", "CBuildingStatusItem_Dispenser 9 69", "CBuildingStatusItem_TeleporterEntrance 9 100",
            "CBuildingStatusItem_TeleporterExit 9 131", "CBuildingStatusItem_SentryGun_Disposable 9 162",
        ]);
    }

    /// <summary>A place for one he has not built, on the gray ground; with one, its own panel on his team's (:175-234).</summary>
    [Test]
    public void OnTick_ASentryOrNone_ShowsWhichItIs()
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        Tick(hud, viewport, State());
        TfBuildingStatusItem item = hud.Items[0];
        (Shown(item, "NotBuiltPanel"), Shown(item, "BuiltPanel"), Icon(item, "Background")).ShouldBe((true, false, "obj_status_background_tall_disabled"));

        Tick(hud, viewport, State(Sentry() with { Building = true, PercentageConstructed = 0.25f }));
        (Shown(item, "NotBuiltPanel"), Shown(item, "BuiltPanel"), Icon(item, "Background")).ShouldBe((false, true, "obj_status_background_tall_red"));
        (Shown(item, "BuildingPanel"), Shown(item, "RunningPanel"), Bar(item, "BuildingProgress"), Shown(item, "Icon_Upgrade_1")).ShouldBe((true, false, 0.25f, false));

        Tick(hud, viewport, State(Sentry()) with { Team = SceneTeams.Blu });
        (Shown(item, "BuildingPanel"), Shown(item, "RunningPanel"), Icon(item, "Background")).ShouldBe((false, true, "obj_status_background_tall_blue"));

        Tick(hud, viewport, State(Sentry() with { BuilderEntityIndex = 2 }));
        Shown(item, "BuiltPanel").ShouldBeFalse("another's");
    }

    /// <summary>A sentry's health, kills, ammunition (red below a quarter), and up to the second level the metal toward the next, at the third its rockets (:675-742).</summary>
    [TestCase(1, 75, "health 0.8 shells 0.5 255 upgrade 0.25 level 1")]
    [TestCase(1, 36, "health 0.8 shells 0.24 0 upgrade 0.25 level 1")]
    [TestCase(2, 100, "health 0.8 shells 0.5 255 upgrade 0.25 level 2")]
    [TestCase(3, 200, "health 0.8 shells 1 255 rockets 0.5 level 3")]
    public void OnTick_ASentry_ShowsWhatItHas(int level, int shells, string shown)
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        Tick(hud, viewport, State(Sentry() with { UpgradeLevel = level, SentryAmmoShells = shells, SentryAmmoRockets = 10, Kills = 5, Assists = 2 }));
        TfBuildingStatusItem item = hud.Items[0];
        VguiProgressBar bar = (VguiProgressBar)item.FindChildByName("Shells", recurseDown: true)!;
        List<string> parts = [Text($"health {Bar(item, "Health"):0.##}"), Text($"shells {bar.Progress:0.##} {bar.FgColor.Green}")];

        if (Shown(item, "Rockets") && Shown(item, "RocketIcon"))
        {
            parts.Add(Text($"rockets {Bar(item, "Rockets"):0.##}"));
        }

        if (Shown(item, "Upgrade") && Shown(item, "UpgradeIcon"))
        {
            parts.Add(Text($"upgrade {Bar(item, "Upgrade"):0.##}"));
        }

        parts.AddRange(Enumerable.Range(1, 3).Where(at => Shown(item, $"Icon_Sentry_{at}") && Shown(item, $"Icon_Upgrade_{at}")).Select(static at => $"level {at}"));
        string.Join(' ', parts).ShouldBe(shown);
        VguiEditablePanel running = (VguiEditablePanel)item.FindChildByName("RunningPanel", recurseDown: true)!;
        (running.DialogVariable("numkills"), running.DialogVariable("numassists")).ShouldBe(("5", "2"));
    }

    /// <summary>Fewer than a quarter of its rockets are red (:710-717).</summary>
    [TestCase(5, 255)]
    [TestCase(4, 0)]
    public void OnTick_FewRockets_AreRed(int rockets, int green)
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        Tick(hud, viewport, State(Sentry() with { UpgradeLevel = 3, SentryAmmoRockets = rockets }));
        ((VguiProgressBar)hud.Items[0].FindChildByName("Rockets", recurseDown: true)!).FgColor.Green.ShouldBe((byte)green);
    }

    /// <summary>
    /// One he carries is still his (tf_obj.cpp:883 has it "placing"; c_tf_player.cpp:7674 does not ask), and he has no other's; a blueprint is none of his yet,
    /// for it is not in his list. Where a demo has no list it is whose he built.
    /// </summary>
    [TestCase(true, true, 1, true)]
    [TestCase(true, false, 2, true)]
    [TestCase(false, true, 1, true)]
    [TestCase(false, false, 1, false)]
    [TestCase(false, true, 2, false)]
    public void OnTick_OneHeCarries_IsStillHis(bool listed, bool carried, int builder, bool shown)
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        HudState state = State(Sentry() with { Placing = true, Carried = carried, BuilderEntityIndex = builder });
        Tick(hud, viewport, state with { OwnObjects = listed ? [55] : null });
        Shown(hud.Items[0], "BuiltPanel").ShouldBe(shown);
        Tick(hud, viewport, state with { OwnObjects = [] });
        Shown(hud.Items[0], "BuiltPanel").ShouldBeFalse("a list without it");
    }

    /// <summary>An Engineer who carries his sentry is not told it has no ammunition (c_obj_sentrygun.cpp:570).</summary>
    [Test]
    public void AlertOf_ACarriedSentry_IsNotItsAmmunition() =>
        TfHudBuildingStatusContainer.AlertOf(Sentry() with { Health = 150, SentryAmmoShells = 0, Carried = true }).ShouldBe(BuildingAlert.None);

    /// <summary>The second sentry's health and ammunition stand in its own place, and no alarm slides out behind it (:409).</summary>
    [Test]
    public void OnTick_TheSecondSentry_HasItsOwnPlaceAndNoAlarm()
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        hud.SeekReset();
        Tick(hud, viewport, State(Sentry() with { ObjectMode = 1, DisposableBuilding = true, Health = 10, SentryAmmoShells = 75 }));
        viewport.Animations.UpdateAnimations(10f, viewport.Context!);
        TfBuildingStatusItem item = hud.Items[4];
        (Shown(item, "BuiltPanel"), Shown(hud.Items[0], "BuiltPanel"), Bar(item, "Shells"), Shown(item, "Icon_Sentry_1")).ShouldBe((true, false, 0.5f, true));
        (((TfBuildingAlertTray)item.FindChildByName("AlertTray", recurseDown: true)!).Deployed, Shown(item, "WrenchIcon")).ShouldBe((0f, false));
    }

    /// <summary>Without a local player, or of another class, nothing warns (:1576).</summary>
    [TestCase(false, Engineer)]
    [TestCase(true, 3)]
    public void OnTick_WithNobodyToWarn_IsSilent(bool local, int playerClass)
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        viewport.SoundEmitter = static _ => throw new System.InvalidOperationException("nobody is there to hear it");
        HudState state = State(Sentry() with { Sapped = true }) with { HasLocalPlayer = local, PlayerClass = playerClass };
        Tick(hud, viewport, state);
        hud.ShouldDraw(state).ShouldBeFalse();
    }

    /// <summary>A mini has no level (:216).</summary>
    [Test]
    public void OnTick_AMini_HasNoLevel()
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        Tick(hud, viewport, State(Sentry() with { MiniBuilding = true }));
        (Shown(hud.Items[0], "Icon_Sentry_1"), Shown(hud.Items[0], "Icon_Upgrade_1")).ShouldBe((true, false));
    }

    /// <summary>
    /// How bad it is (c_baseobject.cpp:1054-1082, c_obj_sentrygun.cpp:560-583). **Its health is divided as whole numbers**, so any damage is very low; the
    /// worse of that and its ammunition counts.
    /// </summary>
    [TestCase(150, 150, false, false, BuildingAlert.None)]
    [TestCase(149, 150, false, false, BuildingAlert.VeryLowHealth)]
    [TestCase(149, 150, false, true, BuildingAlert.None)]
    [TestCase(150, 150, true, false, BuildingAlert.Sapper)]
    [TestCase(150, 75, false, false, BuildingAlert.None)]
    [TestCase(150, 74, false, false, BuildingAlert.LowAmmo)]
    [TestCase(150, 37, false, false, BuildingAlert.VeryLowAmmo)]
    [TestCase(150, 0, false, true, BuildingAlert.None)]
    [TestCase(149, 37, false, false, BuildingAlert.VeryLowHealth)]
    public void AlertOf_ASentry_IsTheWorse(int health, int shells, bool sapped, bool building, BuildingAlert alert) =>
        TfHudBuildingStatusContainer.AlertOf(Sentry() with { Health = health, SentryAmmoShells = shells, Sapped = sapped, Building = building }).ShouldBe(alert);

    /// <summary>A new alarm sounds twice, two seconds apart, by the setting; a sapper's every second for as long as it is there; low ammunition is silent (:1536-1597).</summary>
    [TestCase("health", null, "10 12")]
    [TestCase("health", "3", "10 12 14")]
    [TestCase("sapper", null, "10 11 12 13 14 15")]
    [TestCase("low ammo", null, "")]
    [TestCase("no ammo", null, "10 12")]
    [TestCase("mini's no ammo", null, "")]
    public void OnTick_AnAlarm_Sounds(string what, string? times, string heard)
    {
        SceneBuilding sentry = what switch
        {
            "health" => Sentry() with { Health = 10 },
            "sapper" => Sentry() with { Sapped = true },
            "low ammo" => Sentry() with { Health = 150, SentryAmmoShells = 70 },
            "no ammo" => Sentry() with { Health = 150, SentryAmmoShells = 0 },
            _ => Sentry() with { Health = 150, SentryAmmoShells = 0, MiniBuilding = true },
        };
        Heard(sentry, times, sought: false).ShouldBe(heard);
    }

    /// <summary>Where a seek lands what warned there has warned, and only a sapper is still heard (D270).</summary>
    [TestCase(false, "")]
    [TestCase(true, "10 11 12 13 14 15")]
    public void SeekReset_WhereAnAlarmIs_SoundsASappersAlone(bool sapped, string heard) =>
        Heard(Sentry() with { Health = 10, Sapped = sapped }, null, sought: true).ShouldBe(heard);

    /// <summary>The alarm slides out in three tenths of a second, and only then has its picture (:362-416, :602-622); it slides back in as it flashed.</summary>
    [Test]
    public void OnTick_AnAlarm_SlidesOutThenShowsItsPicture()
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        TfBuildingStatusItem item = hud.Items[0];
        TfBuildingAlertTray tray = (TfBuildingAlertTray)item.FindChildByName("AlertTray", recurseDown: true)!;
        HudState low = State(Sentry() with { Health = 10 });
        viewport.Animations.UpdateAnimations(10f, viewport.Context!);

        Run(10f);
        (tray.Deployed, Shown(item, "WrenchIcon")).ShouldBe((0f, false));
        Run(10.15f);
        (System.MathF.Round(tray.Deployed, 3), Shown(item, "WrenchIcon")).ShouldBe((0.5f, false));
        tray.SetAnimationValue("deployed", 0.5f);
        TextRecorder half = Painted(tray, viewport);
        half.SubRects.ShouldBe(["0 0 44 60 uv 0.3125 0.00390625 0.9296875 0.85546875"], "half of its 79 of 128 to the right");
        half.Calls.ShouldContain("color 255 240 240 255", "127 and 127 times the cosine of half a turn a second at 10.15");
        Run(10.3f);
        Run(10.31f);
        (tray.Deployed, Shown(item, "WrenchIcon"), Shown(item, "SapperIcon")).ShouldBe((1f, true, false));

        Run(11f);
        low = State(Sentry() with { Health = 150 });
        Run(11f);
        Run(11.15f);
        (System.MathF.Round(tray.Deployed, 3),Shown(item, "WrenchIcon")).ShouldBe((0.5f, false));
        Painted(tray, viewport).Calls.ShouldNotContain("color 255 255 255 255", "it keeps flashing");

        void Run(float now)
        {
            Tick(hud, viewport, low with { CurTime = now });
            viewport.Animations.UpdateAnimations(now, viewport.Context!);
        }
    }

    /// <summary>After a seek the alarm is out, with its picture, at once (D270).</summary>
    [Test]
    public void SeekReset_WhereAnAlarmIs_HasItOut()
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        hud.SeekReset();
        Tick(hud, viewport, State(Sentry() with { Sapped = true }));
        viewport.Animations.UpdateAnimations(10f, viewport.Context!);
        TfBuildingAlertTray tray = (TfBuildingAlertTray)hud.Items[0].FindChildByName("AlertTray", recurseDown: true)!;
        (tray.Deployed, Shown(hud.Items[0], "SapperIcon")).ShouldBe((1f, true));

        viewport.SetState(State() with { CurTime = 10.1f });
        Painted(tray, viewport).Calls.ShouldContain("color 255 201 201 255", "a sapper's flashes three times as fast (:556)");
    }

    /// <summary>The dispenser's metal, of half as much in a mini one, and the way to its next level (:930-962).</summary>
    [TestCase(false, 0.25f)]
    [TestCase(true, 0.5f)]
    public void OnTick_ADispenser_ShowsItsMetal(bool mini, float metal)
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        Tick(hud, viewport, State(Sentry() with { ObjectType = SceneBuilding.Dispenser, DispenserAmmoMetal = 100, MiniBuilding = mini }));
        (Bar(hud.Items[1], "Ammo"), Bar(hud.Items[1], "Upgrade"), Shown(hud.Items[0], "BuiltPanel")).ShouldBe((metal, 0.25f, false));
    }

    /// <summary>A teleporter's entrance counts who used it, or while it fills shows how far it is; its exit neither (:993-1087).</summary>
    [Test]
    public void OnTick_ATeleporter_ShowsItsUseOrItsCharge()
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        SceneBuilding entrance = Sentry() with { ObjectType = SceneBuilding.Teleporter, TimesUsed = 7, TeleporterState = 2, TeleporterRechargeTime = 14f, TeleporterRechargeDuration = 10f };
        TfBuildingStatusItem item = hud.Items[2];

        Tick(hud, viewport, State(entrance));
        (Shown(item, "FullyChargedPanel"), Shown(item, "ChargingPanel")).ShouldBe((true, false));
        ((VguiEditablePanel)item.FindChildByName("FullyChargedPanel", recurseDown: true)!).DialogVariable("timesused").ShouldBe("7");

        Tick(hud, viewport, State(entrance with { TeleporterState = 6 }));
        (Shown(item, "FullyChargedPanel"), Shown(item, "ChargingPanel"), Bar(item, "Recharge")).ShouldBe((false, true, 0.6f));

        Tick(hud, viewport, State(entrance with { ObjectMode = SceneBuilding.TeleporterExit }));
        (Shown(item, "BuiltPanel"), Shown(hud.Items[3], "BuiltPanel"), Bar(hud.Items[3], "Upgrade")).ShouldBe((false, true, 0.25f));
    }

    /// <summary>The second sentry's place is there only where he bought one (:1223-1262).</summary>
    [TestCase(true, 1f, true)]
    [TestCase(true, 0f, false)]
    [TestCase(false, 1f, false)]
    public void OnTick_TheSecondSentry_IsForWhoBoughtIt(bool upgrades, float bought, bool shown)
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        viewport.PlayerAttribute = (_, name, value) => name == "engy_disposable_sentries" ? bought : value;
        Tick(hud, viewport, State() with { Rules = new SceneGameRules(upgrades, 0, false) });
        hud.Items[4].Visible.ShouldBe(shown);
    }

    /// <summary>A living or dead Engineer's on a team, not in the freeze camera nor over the match's summary (:1201-1218).</summary>
    [Test]
    public void ShouldDraw_AnEngineers_IsHisAlone()
    {
        (TfHudEngineerBuildings hud, _) = Built();
        HudState state = State();
        hud.ShouldDraw(state).ShouldBeTrue();
        hud.ShouldDraw(state with { PlayerClass = Spy }).ShouldBeFalse();
        hud.ShouldDraw(state with { Team = SceneTeams.Spectator }).ShouldBeFalse();
        hud.ShouldDraw(state with { ObserverMode = ObserverModes.FreezeCam }).ShouldBeFalse();
        hud.ShouldDraw(state with { HideHud = HudVisibility.HideBuildingStatus }).ShouldBeFalse();
        hud.ShouldDraw(state with { Rules = default(SceneGameRules) with { ShowMatchSummary = true } }).ShouldBeFalse();
        hud.ShouldDraw(state with { Rules = default(SceneGameRules) with { ActiveMinigame = true } }).ShouldBeFalse();
    }

    /// <summary>A Spy's sapper shows what it is on, by its picture and health, and nothing while he has none out (:1106-1142).</summary>
    [Test]
    public void OnTick_ASapper_ShowsWhatItIsOn()
    {
        HudViewport viewport = Viewport();
        TfHudSpyBuildings hud = new(viewport);
        Laid(viewport);
        TfBuildingStatusItem item = hud.Items.Single();
        HudState his = State() with { PlayerClass = Spy };
        Tick(hud, viewport, his);
        item.Visible.ShouldBeFalse();

        SceneBuilding sapper = new(56) { ObjectType = SceneBuilding.Sapper, BuilderEntityIndex = 1, Health = 100, MaxHealth = 100, Parent = 90, UpgradeLevel = 1 };
        SceneBuilding theirs = Sentry() with { EntityIndex = 90, BuilderEntityIndex = 2, Health = 54, MaxHealth = 216, UpgradeLevel = 3 };
        Tick(hud, viewport, his with { Buildings = [theirs, sapper] });
        (item.Visible, Bar(item, "TargetHealth"), Icon(item, "TargetIcon")).ShouldBe((true, 0.25f, "obj_status_sentrygun_3"));
        Tick(hud, viewport, his with { Buildings = [theirs with { UpgradeLevel = 1 }, sapper] });
        Icon(item, "TargetIcon").ShouldBe("obj_status_sentrygun_3", "only another kind of building changes it (:1131)");
        Tick(hud, viewport, his with { Buildings = [theirs with { ObjectType = SceneBuilding.Dispenser }, sapper] });
        Icon(item, "TargetIcon").ShouldBe("obj_status_dispenser");

        // Of two it is the first in his list, whatever their entities.
        SceneBuilding[] two = [theirs, theirs with { EntityIndex = 91, Health = 108 }, sapper, sapper with { EntityIndex = 57, Parent = 91 }];
        Tick(hud, viewport, his with { Buildings = two, OwnObjects = [57, 56] });
        Bar(item, "TargetHealth").ShouldBe(0.5f);
        Tick(hud, viewport, his with { Buildings = [sapper] });
        Bar(item, "TargetHealth").ShouldBe(0f);
        (hud.ShouldDraw(his), hud.ShouldDraw(State())).ShouldBe((true, false));
    }

    /// <summary>The health in segments of 3 with 1 between, from the foot up, red below half, over an empty one (:49-101, :136-139).</summary>
    [TestCase(0.5f, 6, "color 0 255 0 255")]
    [TestCase(0.4f, 5, "color 255 0 0 255")]
    public void Paint_TheHealthBar_IsInSegments(float health, int segments, string color)
    {
        HudViewport viewport = Viewport();
        TfBuildingHealthBar bar = new(viewport, "Health") { Wide = 8, Tall = 53 };
        Laid(viewport);
        bar.SetProgress(health);

        TextRecorder surface = new();
        bar.PaintBackground(surface, viewport.Context!);
        surface.Calls.Count(static call => call.StartsWith("fill", System.StringComparison.Ordinal)).ShouldBe(13, "all of it in the ground's color");
        surface.Calls[0].ShouldBe("color 40 40 40 255");
        bar.Progress.ShouldBe(health);

        surface.Calls.Clear();
        bar.Paint(surface, viewport.Context!);
        surface.Calls[0].ShouldBe(color);
        surface.Calls.Skip(1).Count().ShouldBe(segments);
        surface.Calls[1].ShouldBe("fill 0 49 8 52");
    }

    private static string Heard(SceneBuilding sentry, string? times, bool sought)
    {
        (TfHudEngineerBuildings hud, HudViewport viewport) = Built();
        List<float> heard = [];
        float now = 10f;
        viewport.SoundEmitter = name =>
        {
            name.ShouldBe("Hud.Warning");
            heard.Add(now);
        };

        if (sought)
        {
            hud.SeekReset();
        }

        HudState state = State(sentry);

        if (times is not null)
        {
            state = state with { ConVars = TestConVars.Of(("tf_hud_num_building_alert_beeps", times)) };
        }

        for (int step = 0; step <= 10; step++)
        {
            now = 10f + (step * 0.5f);
            Tick(hud, viewport, state with { CurTime = now });
        }

        return string.Join(' ', heard.Select(static at => Text($"{at}")));
    }

    private static bool Shown(TfBuildingStatusItem item, string name) => item.FindChildByName(name, recurseDown: true)!.Visible;

    private static float Bar(TfBuildingStatusItem item, string name) => ((VguiProgressBar)item.FindChildByName(name, recurseDown: true)!).Progress;

    private static string Icon(TfBuildingStatusItem item, string name) => ((VguiIconPanel)item.FindChildByName(name, recurseDown: true)!).Icon?.TextureFile ?? string.Empty;

    private static string Text(System.FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static SceneBuilding Sentry() => new(55)
    {
        ObjectType = SceneBuilding.Sentrygun, BuilderEntityIndex = 1, Health = 120, MaxHealth = 150, UpgradeLevel = 1, UpgradeMetal = 50, UpgradeMetalRequired = 200,
        SentryAmmoShells = 150,
    };

    private static HudState State(params SceneBuilding[] buildings) =>
        new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 125, Alive: true, CurTime: 10f, LocalIndex: 1, PlayerClass: Engineer, Team: SceneTeams.Red) with
        {
            Buildings = buildings, Players = [new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 125, Engineer)],
        };

    private static void Tick(TfHudBuildingStatusContainer hud, HudViewport viewport, HudState state)
    {
        viewport.SetState(state);
        hud.OnTick();
    }

    private static TextRecorder Painted(VguiPanel panel, HudViewport viewport)
    {
        TextRecorder surface = new() { TextureSize = (128, 128) };
        panel.Paint(surface, viewport.Context!);
        return surface;
    }

    private static (TfHudEngineerBuildings Hud, HudViewport Viewport) Built()
    {
        HudViewport viewport = Viewport();
        TfHudEngineerBuildings hud = new(viewport);
        Laid(viewport);
        return (hud, viewport);
    }

    private static void Laid(HudViewport viewport) => VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);

    private static HudViewport Viewport()
    {
        string upgrade = Bar("Upgrade") + Icon("UpgradeIcon"), sentry = Icon("Icon_Sentry_1") + Icon("Icon_Sentry_2") + Icon("Icon_Sentry_3");
        Dictionary<string, byte[]> files = new()
        {
            ["resource/UI/hud_obj_sentrygun.res"] = Item(60, Bar("Shells") + Bar("Rockets") + upgrade + Block("RocketIcon", "ImagePanel"), sentry),
            ["resource/UI/hud_obj_sentrygun_disp.res"] = Item(31, Bar("Shells") + Icon("UpgradeIcon"), sentry),
            ["resource/UI/hud_obj_dispenser.res"] = Item(31, Bar("Ammo") + upgrade),
            ["resource/UI/hud_obj_tele_entrance.res"] = Item(31, Panel("ChargingPanel", Bar("Recharge")) + Panel("FullyChargedPanel", string.Empty) + upgrade),
            ["resource/UI/hud_obj_tele_exit.res"] = Item(31, upgrade),
            ["resource/UI/hud_obj_sapper.res"] = Item(31, Bar("TargetHealth") + Icon("TargetIcon")),
            ["scripts/mod_textures.txt"] = Encoding.UTF8.GetBytes(
                "sprites/640_hud { TextureData { \"tray\" { \"file\" \"tray\" \"x\" \"0\" \"y\" \"0\" \"width\" \"80\" \"height\" \"110\" } " + string.Concat(
                    ((string[])
                    [
                        "obj_status_background_disabled", "obj_status_background_red", "obj_status_background_blue", "obj_status_background_tall_disabled",
                        "obj_status_background_tall_red", "obj_status_background_tall_blue", "obj_status_sentrygun_1", "obj_status_sentrygun_2", "obj_status_sentrygun_3",
                        "obj_status_dispenser",
                    ]).Select(static name => $"\"{name}\" {{ \"file\" \"{name}\" \"x\" \"0\" \"y\" \"0\" \"width\" \"64\" \"height\" \"64\" }} ")) + "} }"),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes(
                "Scheme { Colors { \"BuildingHealthBar.BgColor\" \"40 40 40 255\" \"BuildingHealthBar.Health\" \"0 255 0 255\" \"BuildingHealthBar.LowHealth\" \"255 0 0 255\" } "
                + "Borders { } Fonts { } }"),
            "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiContext context = new(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Surface = new TextRecorder(), Read = files.GetValueOrDefault,
        };

        return new HudViewport { Wide = 640, Tall = 480, Context = context, Icons = HudTextures.Load(context) };

        static byte[] Item(int tall, string running, string more = "") => Encoding.UTF8.GetBytes(
            $"R {{ \"BuildingStatusItem\" {{ \"ControlName\" \"Frame\" \"wide\" \"160\" \"tall\" \"{tall}\" }} " + Icon("Background") + more + Panel("NotBuiltPanel", string.Empty)
            + Panel(
                "BuiltPanel",
                Block("Health", "CBuildingHealthBar") + Block("AlertTray", "CBuildingStatusAlertTray", "\"icon\" \"tray\" \"wide\" \"44\" \"tall\" \"60\"") + Icon("WrenchIcon")
                + Icon("SapperIcon") + Icon("Icon_Upgrade_1") + Icon("Icon_Upgrade_2") + Icon("Icon_Upgrade_3") + Panel("BuildingPanel", Bar("BuildingProgress"))
                + Panel("RunningPanel", running)) + " }");

        static string Panel(string name, string inside) => $"\"{name}\" {{ \"ControlName\" \"EditablePanel\" \"fieldName\" \"{name}\" \"wide\" \"160\" \"tall\" \"60\" \"visible\" \"0\" {inside} }} ";
        static string Icon(string name) => Block(name, "CIconPanel", "\"visible\" \"0\"");
        static string Bar(string name) => Block(name, "ContinuousProgressBar");
        static string Block(string name, string control, string more = "") => $"\"{name}\" {{ \"ControlName\" \"{control}\" \"fieldName\" \"{name}\" {more} }} ";
    }
}
