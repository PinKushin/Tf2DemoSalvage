using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `CTFSpectatorGUI` (tf_spectatorgui.cpp) and `CTFPlayerPanel` (tf_playerpanel.cpp), B516: which layout a SourceTV demo's
/// spectator GUI loads, when it shows, and what each tournament player card says and where it sits.
/// </summary>
/// <remarks>
/// Every expected value is read from the published client: `InTournamentGUI` (:1060), `GetResFile` (:1037),
/// `RecalculatePlayerPanels` (:1071) with `g_ClassDefinesRemap` (tf_classmenu.cpp:1391), `UpdatePlayerPanels` (:1144), and
/// `CTFPlayerPanel::Update` (tf_playerpanel.cpp:81-298). The `.res` here is hand-written with round numbers so each
/// position is arithmetic: 640x480 is proportional scale 1.
/// </remarks>
public sealed class TfSpectatorGuiConformanceTests
{
    private const int Scout = 1;
    private const int Soldier = 3;
    private const int Medic = 5;

    [TestCase(false, false, -1, false, "Resource/UI/Spectator.res")]
    [TestCase(true, false, -1, false, "Resource/UI/Spectator.res")]
    [TestCase(true, true, -1, false, "Resource/UI/SpectatorTournament.res")]
    [TestCase(true, true, 2, false, "Resource/UI/Spectator.res")]
    [TestCase(true, false, -1, true, "Resource/UI/SpectatorTournament.res")]
    public void ResFile_ByTournamentSpecGuiCompetitiveAndMvm_IsInTournamentGuisChoice(
        bool tournament, bool specGui, int matchGroup, bool mvm, string expected)
    {
        HudState state = State(tournament, specGui) with { Rules = new SceneGameRules(mvm, 0, false) { MatchGroup = matchGroup } };

        TfSpectatorGui.ResFile(state).ShouldBe(expected);
    }

    [TestCase(true, false, true)]
    [TestCase(false, false, false)]
    [TestCase(true, true, false)]
    public void IsShown_ByHltvAndMatchSummary_IsTheGameNewmapRule(bool hltv, bool summary, bool expected)
    {
        HudState state = State(true, true) with { IsHltv = hltv, Rules = new SceneGameRules(false, 0, false) { ShowMatchSummary = summary } };

        TfSpectatorGui.IsShown(state).ShouldBe(expected);
    }

    [TestCase(false, true, false, true)]
    [TestCase(false, false, false, false)]
    [TestCase(false, true, true, false)]
    public void IsShown_APovRecorderTheServerOpenedItFor_ShowsUntilTheMatchSummary(bool hltv, bool opened, bool summary, bool expected)
    {
        // `ShowViewPortPanel( "specgui", ... )` (player.cpp:2294, tf_player.cpp:13992) reaches a POV recorder as a VGUIMenu.
        HudState state = State(true, true) with
        {
            IsHltv = hltv,
            SpectatorGuiShown = opened,
            Rules = new SceneGameRules(false, 0, false) { ShowMatchSummary = summary },
        };

        TfSpectatorGui.IsShown(state).ShouldBe(expected);
    }

    [Test]
    public void RecalculatePlayerPanels_AnStvDemoWithNoLocalSlotFound_StillListsBothTeams()
    {
        // The local player on SourceTV is the SourceTV client, team 1 — even where the demo found no slot for it, which
        // leaves `HudState.Team` 0 and would otherwise fail `iTeam != iLocalTeam && iLocalTeam != TEAM_SPECTATOR`.
        (TfSpectatorGui gui, HudState state) = Built();

        Frame(gui, state with { HasLocalPlayer = false, Team = 0, LocalIndex = 0 });

        gui.PlayerPanels.Count(panel => panel.Visible).ShouldBe(3);
    }

    [Test]
    public void ShowPanel_ShownThenHidden_TakesTheObjectiveStatusInAndGivesItBack()
    {
        // `CTFSpectatorGUI::ShowPanel` (tf_spectatorgui.cpp:791-883): on a change to shown, `pStatus->SetParent( this )` and
        // `SetProportional( true )` (:809-813); on a change to hidden, `pStatus->SetParent( g_pClientMode->GetViewport() )`
        // (:869-872). Inside the panel the status is the newest child, so at an equal z it paints over the bottom bar — the
        // stock `Spectator.res` bar is 70 tall at the bottom, where the control-point icons sit (B546).
        HudViewport viewport = new() { Wide = 640, Tall = 480 };
        TfHudObjectiveStatus status = new(viewport, new TfHudControlPointIcons(viewport));
        TfSpectatorGui gui = new(viewport, status);
        HudState shown = State(false, false) with { IsHltv = true, CurTime = 1f };

        status.Parent.ShouldBe(viewport, "the control: the status starts on the viewport");

        // Made non-proportional first, so the flag after the show is the show's doing: `Panel::SetParent` copies the new
        // parent's (Panel.cpp:1462), which makes ShowPanel's own `SetProportional( true )` (:812) redundant — this holds
        // the reparent, not that line.
        status.Proportional = false;
        status.Proportional.ShouldBeFalse("the control");

        gui.Update(shown);

        status.Parent.ShouldBe(gui);
        status.Proportional.ShouldBeTrue();
        List<VguiPanel> children = [.. gui.Children];

        children.IndexOf(status).ShouldBeGreaterThan(children.IndexOf(gui.BottomBarBlank), "painted after the bar");

        gui.Update(shown with { IsHltv = false });

        (gui.Visible, status.Parent).ShouldBe((false, viewport));
    }

    /// <remarks>`pEngBuilds->SetPos( xPos, GetTopBarHeight() )` as it is shown, and back where it stood after (:815-829, :874-882; B1368).</remarks>
    [Test]
    public void ShowPanel_ShownThenHidden_PutsTheBuildingsUnderTheTopBarAndBack()
    {
        HudViewport viewport = new() { Wide = 640, Tall = 480 };
        TfHudEngineerBuildings engineer = new(viewport) { Y = 7 };
        TfHudSpyBuildings spy = new(viewport) { Y = 5 };
        TfSpectatorGui gui = new(viewport);
        gui.TopBar.Tall = 52;
        HudState shown = State(false, false) with { IsHltv = true, CurTime = 1f };

        gui.Update(shown);
        gui.Update(shown with { CurTime = 2f });
        (engineer.Y, spy.Y).ShouldBe((52, 52));

        gui.Update(shown with { IsHltv = false });
        (engineer.Y, spy.Y).ShouldBe((7, 5));
    }

    [Test]
    public void TakeNewPlayerPanels_AfterCardsAreMade_IsTrueOnceThenFalse()
    {
        (TfSpectatorGui gui, HudState state) = Built();

        gui.Update(state);

        gui.TakeNewPlayerPanels().ShouldBeTrue();
        gui.TakeNewPlayerPanels().ShouldBeFalse();
    }

    [Test]
    public void RecalculatePlayerPanels_ForAnStvSpectator_OrdersByClassMenuAndPlacesBluAsTeam1()
    {
        (TfSpectatorGui gui, HudState state) = Built();

        Frame(gui, state);

        // Scout, then soldier, then medic — the class menu's order, not the entity order (medic 2, soldier 3, scout 4).
        gui.PlayerPanels.Select(panel => panel.PlayerIndex).ShouldBe([4, 3, 2]);

        // A spectator's team1 is BLU: base 10 + n * 0 across, 100 + n * 30 down; spec keys 6, 5. RED is team2 at x 500, key 7.
        TfPlayerPanel scout = gui.PlayerPanels[0];
        TfPlayerPanel soldier = gui.PlayerPanels[1];
        TfPlayerPanel medic = gui.PlayerPanels[2];

        (scout.X, scout.Y, scout.SpecIndex).ShouldBe((10, 100, 6));
        (medic.X, medic.Y, medic.SpecIndex).ShouldBe((10, 130, 5));
        (soldier.X, soldier.Y, soldier.SpecIndex).ShouldBe((500, 100, 7));
        gui.PlayerPanels.ShouldAllBe(panel => panel.Visible);
    }

    [Test]
    public void Update_ADeadPlayerAndAChargedMedic_ShowRespawnSecondsChargeAndPortraits()
    {
        (TfSpectatorGui gui, HudState state) = Built();

        Frame(gui, state);

        TfPlayerPanel soldier = gui.PlayerPanels.Single(panel => panel.PlayerIndex == 3);
        TfPlayerPanel medic = gui.PlayerPanels.Single(panel => panel.PlayerIndex == 2);

        // Dead: respawn at server time 20, now 12.5 — `(int)( 20 - 12.5 )` is 7. **The portrait is NOT greyed**: `Reset` sets
        // `m_bPrevAlive = false` and only a CHANGE of alive sets the draw colour (:168), so a card first filled for a player
        // who is already dead keeps the image's own white until he lives and dies again.
        soldier.DialogVariable("respawntime").ShouldBe("7 s");
        soldier.ClassImage!.ImageName.ShouldBe("class_portraits/soldier_alpha");
        soldier.ClassImage.DrawColor.ShouldBe(((byte)255, (byte)255, (byte)255, (byte)255));
        soldier.DialogVariable("playername").ShouldBe("Sol");

        medic.DialogVariable("chargeamount").ShouldBe("45%");
        medic.DialogVariable("respawntime").ShouldBe(string.Empty);
        medic.ClassImage!.ImageName.ShouldBe("class_portraits/medic_blue_alpha");
        medic.ClassImage.DrawColor.ShouldBe(((byte)255, (byte)255, (byte)255, (byte)255));
    }

    /// <summary>
    /// "Spectators see all players (except in MvM)": there the defenders alone, no bot among them, centered (:1108-1124, :1201-1229, B1234).
    /// </summary>
    /// <param name="team">The watcher's team.</param>
    /// <param name="y">Where the row is: under the top bar for one of a team, else where the `.res` says.</param>
    [TestCase(1, 100)]
    [TestCase(SceneTeams.Red, 50)]
    public void RecalculatePlayerPanels_InMannVsMachine_ShowsTheDefendersInTheMiddle(int team, int y)
    {
        (TfSpectatorGui gui, HudState state) = Built();

        // The first frame loads the layout.
        Frame(gui, state);
        gui.SetAnimationValue("team1_player_delta_x", 40);
        gui.SetAnimationValue("team1_player_delta_y", 0);

        Frame(gui, state with
        {
            Team = team,
            CurTime = 13f,
            Rules = new SceneGameRules(true, 0, false),
            Roster = new Dictionary<int, PlayerInfo> { [4] = new PlayerInfo("Bot", 105, string.Empty, 5, IsBot: true, IsSourceTv: false) },
            ScoreboardPlayers =
            [
                new SceneScoreboardPlayer(1) { Connected = true, Team = team, PlayerClass = 0 },
                .. state.ScoreboardPlayers!.Skip(1),
                new SceneScoreboardPlayer(5) { Connected = true, Team = SceneTeams.Red, PlayerClass = Medic },
                new SceneScoreboardPlayer(6) { Connected = true, Team = SceneTeams.Red, PlayerClass = Medic },
            ],
        });

        // Two of them, 40 apart: from 40 left of the middle.
        gui.PlayerPanels.Where(static panel => panel.Visible).Select(static panel => (panel.PlayerIndex, panel.X, panel.Y)).ShouldBe([(3, 280, y), (6, 320, y)]);
    }

    /// <summary>`UpdateReinforcements` (:344-446, B1234): who is told when he will be back, and in what words.</summary>
    /// <param name="playerState">`TF_STATE_*`: 0 alive, 2 observing, 3 dying.</param>
    /// <param name="observerMode">`OBS_MODE_*`: 2 the freeze cam, 4 in eye.</param>
    /// <param name="respawns">`m_flNextRespawnTime`; it is 12.5 now.</param>
    /// <param name="round">`GR_STATE_*`: 4 running, 5 won, 7 stalemate.</param>
    /// <param name="arena">Whether it is arena.</param>
    /// <param name="told">What he is told; null for nothing.</param>
    [TestCase(3, 4, 20.4f, 4, false, "Respawn in: 7 seconds")]
    [TestCase(2, 4, 14.4f, 4, false, "Respawn in: 1 second")]
    [TestCase(2, 4, 13f, 4, false, "Prepare to respawn")]
    [TestCase(2, 4, 0f, 7, false, "No respawning in Sudden Death")]
    [TestCase(2, 4, 0f, 7, true, "No respawning in Arena Mode")]
    [TestCase(2, 4, 20f, 5, false, "Respawn in: Wait for next round")]
    [TestCase(0, 0, 20f, 4, false, null)]
    [TestCase(2, 2, 20f, 4, false, null)]
    public void Update_ARecorderDeadOrNot_IsToldWhenHeIsBack(int playerState, int observerMode, float respawns, int round, bool arena, string? told)
    {
        (TfSpectatorGui gui, HudState state) = Dead(playerState, respawns);

        gui.Update(state with
        {
            ObserverMode = observerMode,
            RoundState = round,
            Rules = new SceneGameRules(false, 0, false) { GameType = arena ? SceneGameRules.GameTypeArena : 0 },
        });

        (gui.ReinforcementsLabel.Visible ? gui.ReinforcementsLabel.Text : null).ShouldBe(told);
        gui.BuyBackLabel.Visible.ShouldBeFalse();
    }

    /// <summary>
    /// A resource that says 0 hides it (:376-398), though a wave is known; a recording that sends no such time is told the next wave's
    /// (`GetNextRespawnWave`, :384-387), and there a Mann vs. Machine scout has none.
    /// </summary>
    [TestCase(0f, false, Soldier, null)]
    [TestCase(null, false, Soldier, "Respawn in: 17 seconds")]
    [TestCase(null, true, Soldier, "Respawn in: 17 seconds")]
    [TestCase(null, true, Scout, null)]
    public void Update_ADeadRecorderWithNoTime_IsToldTheWavesOnlyWhereNoneIsEverSent(float? sent, bool mannVsMachine, int playerClass, string? told)
    {
        (TfSpectatorGui gui, HudState state) = Dead(playerState: 2, respawns: sent);

        gui.Update(state with
        {
            Rules = new SceneGameRules(mannVsMachine, 0, false) { NextRespawnWave = (30f, 0f), TeamRespawnWaveTimes = (0f, 0f) },
            Players = [state.Players![0] with { PlayerClass = playerClass }],
        });

        (gui.ReinforcementsLabel.Visible ? gui.ReinforcementsLabel.Text : null).ShouldBe(told);
    }

    /// <summary>In Mann vs. Machine a second costs five credits, or a coming back one of so many (:414-435); with none left nothing is offered.</summary>
    [TestCase("0", 0, "Hit 'H' to pay 35 credits")]
    [TestCase("1", 2, "Hit 'H' (2 remaining)")]
    [TestCase("1", 0, null)]
    public void Update_ADeadDefender_IsToldWhatComingBackCosts(string method, int credits, string? told)
    {
        (TfSpectatorGui gui, HudState state) = Dead(playerState: 2, respawns: 20f, credits);

        gui.Update(state with
        {
            Rules = new SceneGameRules(true, 0, false),
            ConVars = new HudConVars(name => name == "tf_mvm_buybacks_method" ? method : null, static _ => null),
        });

        gui.ReinforcementsLabel.Text.ShouldBe("Respawn in: 7 seconds");
        (gui.BuyBackLabel.Visible ? gui.BuyBackLabel.Text : null).ShouldBe(told);
    }

    /// <summary>
    /// Both lines follow the seconds, the language and the keys from one frame to the next; `wSecs[4]` holds three figures; and in the last
    /// second nothing is offered (:399-435).
    /// </summary>
    [Test]
    public void Update_WhatTheLinesAreMadeOfChanges_MakesThemAnew()
    {
        (TfSpectatorGui gui, HudState state) = Dead(playerState: 2, respawns: 250f);
        HudState now = state with { Rules = new SceneGameRules(true, 0, false) };
        Dictionary<string, string> german = new()
        {
            ["game_respawntime_in_secs"] = "Wiedereinstieg in %s1", ["game_respawntime_in_sec"] = "Gleich", ["TF_PVE_Buyback"] = "'%use_action_slot_item%': %s1",
        };

        gui.Update(now);
        gui.BuyBackLabel.Text.ShouldBe("Hit 'H' to pay 118 credits", "237 seconds, 1185 credits");

        HudViewport viewport = (HudViewport)gui.Parent!;
        viewport.Context = viewport.Context! with { Localize = german.GetValueOrDefault };
        gui.Update(now);
        (gui.ReinforcementsLabel.Text, gui.BuyBackLabel.Text).ShouldBe(("Wiedereinstieg in 237", "'H': 118"));

        gui.Update(now with { ServerTime = 230f, KeyLookupBinding = new Dictionary<string, string> { ["use_action_slot_item"] = "k" }.GetValueOrDefault });
        (gui.ReinforcementsLabel.Text, gui.BuyBackLabel.Text).ShouldBe(("Wiedereinstieg in 20", "'K': 100"));

        gui.Update(now with { ServerTime = 248.5f });
        (gui.ReinforcementsLabel.Text, gui.BuyBackLabel.Visible).ShouldBe(("Gleich", false));

        gui.Update(now with { Team = 1 });
        gui.ReinforcementsLabel.Visible.ShouldBeFalse("a spectator comes back to nothing (:351)");
    }

    /// <summary>SourceTV is told neither: `IsHLTV()` (:350). The `.res` shows both labels.</summary>
    [Test]
    public void Update_OnSourceTv_ShowsNeitherReinforcementsNorBuyback()
    {
        (TfSpectatorGui gui, HudState state) = Dead(playerState: 2, respawns: 20f);

        gui.Update(state with { IsHltv = true, Rules = new SceneGameRules(true, 0, false) });

        (gui.ReinforcementsLabel.Visible, gui.BuyBackLabel.Visible).ShouldBe((false, false));
    }

    /// <summary>A red soldier who recorded, in some state, at 12.5 seconds.</summary>
    private static (TfSpectatorGui Gui, HudState State) Dead(int playerState, float? respawns, int credits = 0)
    {
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();
        strings["game_respawntime_now"] = "Prepare to respawn";
        strings["game_respawntime_in_sec"] = "Respawn in: 1 second";
        strings["game_respawntime_in_secs"] = "Respawn in: %s1 seconds";
        strings["game_respawntime_stalemate"] = "No respawning in Sudden Death";
        strings["game_respawntime_next_round"] = "Respawn in: Wait for next round";
        strings["TF_Arena_NoRespawning"] = "No respawning in Arena Mode";
        strings["TF_PVE_Buyback"] = "Hit '%use_action_slot_item%' to pay %s1 credits";
        strings["TF_PVE_Buyback_Fixed"] = "Hit '%use_action_slot_item%' (%s1 remaining)";

        return (gui, state with
        {
            IsHltv = false,
            HasLocalPlayer = true,
            SpectatorGuiShown = true,
            LocalIndex = 3,
            Team = SceneTeams.Red,
            ServerTime = 12.5f,
            RoundState = 4,
            ObserverMode = 4,
            Players = [new ScenePlayer(3, 0f, 0f, 0f, SceneTeams.Red, 0, Soldier) { PlayerState = playerState }],
            ScoreboardPlayers = [new SceneScoreboardPlayer(3) { Connected = true, Team = SceneTeams.Red, NextRespawnTime = respawns, BuybackCredits = credits }],
            KeyLookupBinding = static command => command == "use_action_slot_item" ? "h" : null,
        });
    }

    /// <summary>
    /// **A seek's pre-roll greys a player dead since before it** (D270, above Valve; B1015): playing there, the card saw him die.
    /// The controls: one the server names no killed class for has not lived, and the engine's own first look, in the test
    /// above, greys nobody.
    /// </summary>
    /// <param name="preRolls">Whether the frame is a pre-roll's.</param>
    /// <param name="classWhenKilled">`m_iPlayerClassWhenKilled`.</param>
    /// <param name="shade">The portrait's color, each channel.</param>
    [TestCase(true, Soldier, 96)]
    [TestCase(true, 0, 255)]
    [TestCase(false, Soldier, 255)]
    public void Update_APlayerDeadBeforeASeeksPreRoll_IsGreyAsOneSeenToDie(bool preRolls, int classWhenKilled, int shade)
    {
        (TfSpectatorGui gui, HudState state) = Built();
        HudState dead = state with
        {
            ScoreboardPlayers = [.. state.ScoreboardPlayers!.Select(player => player.EntityIndex == 3 ? player with { PlayerClassWhenKilled = classWhenKilled } : player)],
        };

        HudViewport viewport = HudViewport.Of(gui).ShouldNotBeNull();
        viewport.PreRolls = preRolls;
        viewport.Seeks = 1;
        viewport.SetState(dead);
        Frame(gui, dead);

        TfPlayerPanel card = gui.PlayerPanels.Single(static panel => panel.PlayerIndex == 3);

        card.ClassImage!.DrawColor.ShouldBe(((byte)shade, (byte)shade, (byte)shade, (byte)255));

        // Handed to another later in the pre-roll, the card has looked already and marks no death, as in TF2.
        card.ClassImage.DrawColor = (1, 2, 3, 255);
        card.Reset();
        card.Update(dead);
        card.ClassImage.DrawColor.ShouldBe(((byte)1, (byte)2, (byte)3, (byte)255));
    }

    /// <summary>The cards have settled after a seek once an update leaves nothing to lay out, and not before (D270; B1015).</summary>
    [Test]
    public void UpdatePlayerPanels_WithNothingToLayOut_HasTheCardsSettledOnTheSeek()
    {
        (TfSpectatorGui gui, HudState state) = Built();
        HudViewport viewport = HudViewport.Of(gui).ShouldNotBeNull();
        Frame(gui, state);
        gui.PlayerPanels.Count.ShouldBe(3);
        viewport.Seeks = 3;

        // The medic dies: his card changes, so all three are laid out.
        HudState died = state with
        {
            ScoreboardPlayers = [.. state.ScoreboardPlayers!.Select(static player => player.EntityIndex == 2 ? player with { Alive = false } : player)],
        };
        gui.UpdatePlayerPanels(died);
        gui.PlayerPanels.ShouldAllBe(static panel => panel.SettledSeek == 0);

        gui.UpdatePlayerPanels(died);
        gui.PlayerPanels.ShouldAllBe(static panel => panel.SettledSeek == 3);
    }

    [Test]
    public void Update_WithTheSpecGuiConVarOff_MakesNoPlayerPanels()
    {
        (TfSpectatorGui gui, HudState state) = Built();

        gui.Update(State(true, false) with { IsHltv = true, ScoreboardPlayers = state.ScoreboardPlayers, CurTime = 1f });

        gui.PlayerPanels.ShouldBeEmpty();
    }

    // `GetMapDisplayName` (tf_gamerules.cpp:18974): a shipped map's own name (:264, :300); else `_final` cut at the end
    // (:19007), `workshop/` and `.ugc<digits>` dropped (:19022), the mode prefix stripped (:19048), `_` to space, upper-cased
    // ASCII only (`Q_strupr`). **The `workshop/` cases are the function's, not the spectator GUI's:** its caller passes
    // `Q_FileBase( GetLevelName() )`, which has already dropped the folder — see
    // `Update_AWorkshopLevel_KeepsItsUgcSuffixAsTheEngineDoes` for what that caller really shows.
    [TestCase("cp_badlands", "Badlands")]
    [TestCase("CP_Badlands", "Badlands")]
    [TestCase("pl_enclosure_final", "Enclosure")]
    [TestCase("cp_process_final", "PROCESS")]
    [TestCase("cp_process_f12", "PROCESS F12")]
    [TestCase("koth_product_final1", "PRODUCT")]
    [TestCase("cp_final_stand", "FINAL STAND")]
    [TestCase("cp_x_final2", "X FINAL2")]
    [TestCase("workshop/cp_example.ugc12345", "EXAMPLE")]
    [TestCase("workshop/cp_example.ugc12a45", "EXAMPLE.UGC12A45")]
    [TestCase("workshop/koth_example.ugc1", "KOTH EXAMPLE", Description = "koth_ is tested on the name before workshop/ is dropped")]
    [TestCase("ctf_turbine", "TURBINE")]
    [TestCase("mvm_decoy", "DECOY")]
    [TestCase("ultiduo_baloo", "ULTIDUO BALOO")]
    [TestCase("CP_CAFé_final", "CAFé", Description = "Q_strlower/Q_strupr touch ASCII letters only")]
    public void MapDisplayName_ALevel_IsGetMapDisplayNamesAnswer(string level, string expected) =>
        TfMapDisplayName.Of(level).ShouldBe(expected);

    [Test]
    public void Update_OnAnStvDemo_SetsTheMapLabelFromTheLevelNotTheResPlaceholder()
    {
        // `UpdateKeyLabels` (tf_spectatorgui.cpp:685-709): `#Spec_Map` over `GetMapDisplayName( Q_FileBase( GetLevelName() ) )`.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();

        gui.MapLabel.Text.ShouldBe("map: cp_bridge", "the control: the .res placeholder before any update");

        gui.Update(state);

        gui.MapLabel.Text.ShouldBe("Map: PROCESS F12");
    }

    [Test]
    public void Update_OnAnStvDemo_SetsTheHltvTipAndTheAutoDirectorHintWithItsKey()
    {
        // `#Tip_HLTV` into `%tip%` (:472-479); `#TF_Spectator_AutoDirector` with `%strafe%` bound (:506-540).
        (TfSpectatorGui gui, HudState state) = BuiltPlain();

        gui.Update(state);

        ((VguiLabel)gui.FindChildByName("TipLabel")!).Text.ShouldBe("You are watching SourceTV.");
        gui.ClassOrTeamLabel.Text.ShouldBe("Press [ ALT ] for Auto Director");
    }

    [Test]
    public void Update_AWorkshopLevel_KeepsItsUgcSuffixAsTheEngineDoes()
    {
        // `Q_FileBase( "maps/workshop/cp_example.ugc12345.bsp" )` is `cp_example.ugc12345` (:692): the folder is gone before
        // `GetMapDisplayName` sees it, so its workshop branch never fires from here and the `.ugc` digits stay.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();

        gui.Update(state with { LevelBaseName = "cp_example.ugc12345" });

        gui.MapLabel.Text.ShouldBe("Map: EXAMPLE.UGC12345");
    }

    [Test]
    public void Update_ANewLevelOrNewBindings_RebuildTheCachedTexts()
    {
        // The engine rebuilds each string every frame; this port keeps them until an input changes, so a change must reach
        // the label — the map on a new level, the keys on a new binding table (a config reload replaces the table).
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        Dictionary<string, string> rebound = new() { ["attack"] = "mouse3", ["strafe"] = "shift" };

        gui.Update(state);
        gui.Update(state with { LevelBaseName = "cp_badlands", KeyLookupBinding = rebound.GetValueOrDefault });

        gui.MapLabel.Text.ShouldBe("Map: Badlands");
        gui.CycleTargetFwdKeyLabel.Text.ShouldBe("[MOUSE3]");
        gui.ClassOrTeamLabel.Text.ShouldBe("Press [ SHIFT ] for Auto Director");
    }

    /// <summary>What the tip says, by the label the last `.res` made: each load makes them anew (BuildGroup.cpp:998).</summary>
    private static string TipOf(TfSpectatorGui gui) => ((VguiLabel)gui.FindChildByName("TipLabel")!).Text;

    [Test]
    public void Update_TheTip_IsRefreshedEveryTenSecondsAndAfterASeekBack()
    {
        // `m_flNextTipChangeTime = curtime + 10.0f` (:490); a seek back is caught as the player panels' timer is (:333).
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();

        gui.Update(state with { CurTime = 12.5f });
        strings["Tip_HLTV"] = "second";

        gui.Update(state with { CurTime = 22.4f });
        TipOf(gui).ShouldBe("You are watching SourceTV.", "within ten seconds the tip stands");

        gui.Update(state with { CurTime = 22.5f });
        TipOf(gui).ShouldBe("second", "at ten seconds it is read again");

        strings["Tip_HLTV"] = "third";
        gui.Update(state with { CurTime = 1f });
        TipOf(gui).ShouldBe("third", "a seek back does not wait for the old clock");
    }

    [Test]
    public void Update_APovRecorderWithADesiredClass_ShowsHisClassTipsUnderTipFmtEveryTenSeconds()
    {
        // Not SourceTV (:481): `g_TFTips.GetNextClassTip( m_Shared.GetDesiredPlayerClassIndex() )` (:466, :484) under
        // `#Tip_Fmt` (:486), refreshed every ten seconds (:490). Before B733's POV half the label kept `%tip%`.
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();
        HudState pov = Pov(state, strings, Soldier);

        gui.Update(pov);
        TipOf(gui).ShouldBe("Tip: soldier one");

        gui.Update(pov with { CurTime = 22.4f });
        TipOf(gui).ShouldBe("Tip: soldier one", "within ten seconds the tip stands");

        gui.Update(pov with { CurTime = 22.5f });
        TipOf(gui).ShouldBe("Tip: soldier two");
    }

    [Test]
    public void Update_APovRecorderWhoChangesDesiredClass_ShowsTheNewClassesTipAtOnce()
    {
        // "or the player has changed desired class" (:470): no wait for the clock. `m_iCurrentClassTip` is one index for
        // every class (tf_tips.h), so after the soldier's first tip the scout's SECOND is next.
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();
        HudState pov = Pov(state, strings, Soldier);

        gui.Update(pov);
        gui.Update(pov with { CurTime = 13f, DesiredPlayerClass = Scout });

        TipOf(gui).ShouldBe("Tip: scout two");
    }

    [Test]
    public void Update_APovRecorderInArena_ShowsTheArenaTip()
    {
        // `TFGameRules()->IsInArenaMode()` (tf_tips.cpp:150), `m_nGameType == TF_GAMETYPE_ARENA`: a chosen class reads the
        // arena tips instead of his own.
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();
        HudState pov = Pov(state, strings, Soldier);

        strings["Tip_arena_Count"] = "1";
        strings["Tip_arena_1"] = "watch the player count";
        gui.Update(pov with { Rules = new SceneGameRules(false, 0, false) { GameType = SceneGameRules.GameTypeArena } });

        ((VguiLabel)gui.FindChildByName("TipLabel")!).Text.ShouldBe("Tip: watch the player count");
    }

    [Test]
    public void Update_APovRecorderWithNoTipFmt_ShowsAnEmptyTip()
    {
        // `ConstructString_safe( wzTipLabel, Find( "#Tip_Fmt" ), 1, wzTip )` (:486) with no format writes an empty string.
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();
        HudState pov = Pov(state, strings, Soldier);

        strings.Remove("Tip_Fmt");
        gui.Update(pov);

        ((VguiLabel)gui.FindChildByName("TipLabel")!).Text.ShouldBeEmpty();
    }

    /// <summary>A POV recorder on RED with the panel opened, his desired class given, and two tips each for scout and soldier.</summary>
    private static HudState Pov(HudState state, Dictionary<string, string> strings, int desiredClass)
    {
        strings["Tip_Fmt"] = "Tip: %s1";
        strings["Tip_1_Count"] = "2";
        strings["Tip_1_1"] = "scout one";
        strings["Tip_1_2"] = "scout two";
        strings["Tip_3_Count"] = "2";
        strings["Tip_3_1"] = "soldier one";
        strings["Tip_3_2"] = "soldier two";

        return state with
        {
            IsHltv = false,
            SpectatorGuiShown = true,
            HasLocalPlayer = true,
            Team = SceneTeams.Red,
            DesiredPlayerClass = desiredClass,
        };
    }

    [Test]
    public void Update_OnAnStvDemo_BindsTheCameraKeyLabels()
    {
        // `#TF_Spectator_SwitchCamModeKey` "[%jump%]" and the two cycle keys (:589, :626, :670), bound through
        // `UTIL_ReplaceKeyBindings` — the `.res` placeholders `#TF_Spectator_ClassOrTeamKey` replaced. The switch label is
        // null from the constructor (:97) and found from the `.res` in `ApplySchemeSettings` (:217), so it is driven.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();

        gui.Update(state);

        gui.SwitchCamModeKeyLabel!.Text.ShouldBe("[SPACE]");
        gui.CycleTargetFwdKeyLabel.Text.ShouldBe("[MOUSE1]");
        gui.CycleTargetRevKeyLabel.Text.ShouldBe("[MOUSE2]");
    }

    [Test]
    public void Update_APovSpectatorTeamRecorder_AsksToChangeTeam()
    {
        // `GetTeamNumber() == TEAM_SPECTATOR` outside arena (:510): `#TF_Spectator_ChangeTeam`, `%changeteam%` bound.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();

        gui.Update(state with { IsHltv = false, SpectatorGuiShown = true, HasLocalPlayer = true, Team = 1 });

        gui.ClassOrTeamLabel.Text.ShouldBe("Press [ COMMA ] to Change Team");
    }

    [Test]
    public void Update_ARecorderWhoStartsCoaching_ReloadsIntoSpectatorCoachRes()
    {
        // `m_bCoaching != pLocalPlayer->m_bIsCoaching` takes the flag and reloads the scheme (:314-318); `GetResFile` then
        // answers `SpectatorCoach.res` before every other layout (:1038-1041).
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        HudViewport viewport = (HudViewport)gui.Parent!;
        HudState coach = Coach(state);

        gui.Update(coach with { Coaching = false });
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        gui.LoadedRes.ShouldBe(TfSpectatorGui.SpectatorRes, "the control: not coaching");

        gui.Update(coach);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        gui.LoadedRes.ShouldBe(TfSpectatorGui.CoachRes);
    }

    [Test]
    public void Update_ASteadyCoachFrame_AllocatesNothing()
    {
        // The engine rebuilds the coach's strings each frame; this port keeps each until its input changes (student, name,
        // bindings, format, metres, health), as the class-or-team hint does — so a frame that changes nothing allocates
        // nothing. Measured on the frame AFTER two warm-ups and a layout, on this thread.
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();
        HudViewport viewport = (HudViewport)gui.Parent!;
        HudState coach = Coach(state) with { Names = new Dictionary<int, string> { [6] = "pupil" } };

        // A heavy at 350 of 450: numbers above the runtime's cached small-integer strings, so `SetHealth`'s text is
        // measured, and called every frame as the engine calls it (:771).
        coach = coach with { Players = [coach.Players![0], coach.Players[1] with { EntityHealth = 350, MaxHealth = 450, MaxHealthForBuffing = 450 }] };
        strings["TF_Coach_Student_Prefix"] = "Student: %s1";
        strings["TF_Coach_Slot1Label"] = "[%slot1%]";
        strings["TF_Coach_Slot2Label"] = "[%slot2%]";
        gui.Update(coach);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        gui.Update(coach);
        gui.Update(coach);

        // The MINIMUM over five frames: the thread counter also counts the runtime's own work (tiering, a resize), which
        // can land on any one call (docs/memory/a-thread-allocation-counter-counts-the-runtime.md). That is a retry in
        // effect; it hides only an allocation some frames make, and a steady coach frame has no such branch — every cache
        // here rebuilds only on a changed input, and none changes.
        long[] readings = new long[5];

        for (int sample = 0; sample < readings.Length; sample++)
        {
            long before = System.GC.GetAllocatedBytesForCurrentThread();
            gui.Update(coach);
            readings[sample] = System.GC.GetAllocatedBytesForCurrentThread() - before;
        }

        long allocated = System.Linq.Enumerable.Min(readings);

        gui.DialogVariable("student_name").ShouldBe("Student: pupil", "the control: the coach path ran");
        gui.StudentHealth.DialogVariable("Health").ShouldBe("350", "and the health panel was set");
        allocated.ShouldBe(0L, "readings: " + string.Join(", ", readings));
    }

    [Test]
    public void Update_ACoachWhoseStudentMovesRenamesAndIsHurt_RebuildsEachCachedText()
    {
        // The caches above must still follow their inputs: 1000 units is 25.4 m, a new name, 80 health.
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();
        HudViewport viewport = (HudViewport)gui.Parent!;
        HudState coach = Coach(state) with { Names = new Dictionary<int, string> { [6] = "pupil" } };

        strings["TF_Coach_Student_Prefix"] = "Student: %s1";
        gui.Update(coach);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        gui.Update(coach);

        ScenePlayer moved = coach.Players![1] with { X = 1000f, EntityHealth = 80 };

        gui.Update(coach with { Players = [coach.Players[0], moved], Names = new Dictionary<int, string> { [6] = "learner" } });

        gui.DialogVariable("student_distance").ShouldBe("Distance: 25 (must stay within 30)");
        gui.DialogVariable("student_name").ShouldBe("Student: learner");
        gui.StudentHealth.DialogVariable("Health").ShouldBe("80");
    }

    [Test]
    public void Update_ASteadyStudentHealthAcrossASchemeReload_ShowsTheHealthBackgroundAgain()
    {
        // The engine calls `m_pStudentHealth->SetHealth` every frame (:771). A scheme reload re-reads the panel's `.res`,
        // which hides `PlayerStatusHealthImageBG`; the next frame's `SetHealth` shows it again for a living student even
        // though his health has not changed (tf_hud_playerstatus.cpp `SetHealth`).
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        HudViewport viewport = (HudViewport)gui.Parent!;
        HudState coach = Coach(state);

        gui.Update(coach);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        gui.Update(coach);
        gui.StudentHealth.HealthImageBackground.Visible.ShouldBeTrue("the control: a living student's background shows");

        gui.StudentHealth.InvalidateLayout(reloadScheme: true);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        gui.StudentHealth.HealthImageBackground.Visible.ShouldBeFalse("the reload re-read the .res");

        gui.Update(coach);
        gui.StudentHealth.HealthImageBackground.Visible.ShouldBeTrue();
    }

    [Test]
    public void Update_OnSourceTvWithNoRecordedSlot_NeverCoaches()
    {
        // On SourceTV `GetLocalTFPlayer()` is the SourceTV client's own player, which never coaches: its local-exclusive
        // `m_bIsCoaching` is not sent to it, so :314 takes false. A state claiming coaching without a local player must
        // not reach the coach's layout.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        HudViewport viewport = (HudViewport)gui.Parent!;

        gui.Update(state with { IsHltv = true, HasLocalPlayer = false, Coaching = true });
        VguiLayout.SolveTraverse(viewport, viewport.Context!);

        gui.LoadedRes.ShouldBe(TfSpectatorGui.SpectatorRes);
    }

    [Test]
    public void Update_NoLocalPlayer_LeavesTheCoachingFlagAsItWas()
    {
        // `if ( pLocalPlayer && m_bCoaching != pLocalPlayer->m_bIsCoaching )` (:314): no local player, no change — so a
        // reload keeps the coach's layout.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        HudViewport viewport = (HudViewport)gui.Parent!;
        HudState coach = Coach(state);

        gui.Update(coach);
        gui.Update(coach with { HasLocalPlayer = false, Coaching = false });
        gui.InvalidateLayout(reloadScheme: true);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);

        gui.LoadedRes.ShouldBe(TfSpectatorGui.CoachRes);
    }

    [Test]
    public void ApplySchemeSettings_WhileCoaching_ClearsTheTopBarAndHidesTheBottomBarAndHint()
    {
        // The coach's scheme pass (:231-254), after the base's black bars: the top bar's colour (255, 255, 255, 0), the
        // bottom bar hidden, the class-or-team label hidden.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        HudViewport viewport = (HudViewport)gui.Parent!;

        gui.Update(Coach(state));
        VguiLayout.SolveTraverse(viewport, viewport.Context!);

        gui.TopBar.BgColor.ShouldBe(((byte)255, (byte)255, (byte)255, (byte)0));
        gui.BottomBarBlank.Visible.ShouldBeFalse();
        gui.ClassOrTeamLabel.Visible.ShouldBeFalse();
    }

    [Test]
    public void Update_ACoachWithAStudent_FillsTheStudentNameCommandsAndHealth()
    {
        // "coaching stuff" (:714-778): `#TF_Coach_Student_Prefix` over the student's name, `#TF_Coach_Slot%uLabel` bound,
        // the crosshair hidden only in eye, and the student's health panel shown with his health.
        (TfSpectatorGui gui, HudState state, Dictionary<string, string> strings) = BuiltPlainWithStrings();
        HudViewport viewport = (HudViewport)gui.Parent!;
        HudState coach = Coach(state) with { Names = new Dictionary<int, string> { [6] = "pupil" } };

        strings["TF_Coach_Student_Prefix"] = "Student: %s1";
        strings["TF_Coach_Slot1Label"] = "[%slot1%]";
        strings["TF_Coach_Slot2Label"] = "[%slot2%]";
        gui.Update(coach);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        gui.Update(coach with { ObserverMode = ObserverModes.InEye });

        gui.DialogVariable("student_name").ShouldBe("Student: pupil");
        gui.DialogVariable("coach_command_1").ShouldBe("[1]");
        gui.DialogVariable("coach_command_2").ShouldBe("[< NOT BOUND >]");
        gui.FindChildByName("Crosshair")!.Visible.ShouldBeFalse("in eye on the student");
        gui.StudentHealth.Visible.ShouldBeTrue();
        gui.StudentHealth.DialogVariable("Health").ShouldBe("125");

        gui.Update(coach with { ObserverMode = ObserverModes.Chase });
        gui.FindChildByName("Crosshair")!.Visible.ShouldBeTrue("the control: out of eye it shows");

        gui.Update(coach with { Student = 0 });
        gui.StudentHealth.Visible.ShouldBeFalse("no student, no health (:779-784)");
    }

    [Test]
    public void Update_ACoachWithAStudent_SetsTheDistanceInRoundedMetres()
    {
        // `RoundFloatToInt( flDistance * 0.0254f )` under `#TR_DistanceToStudent` into `student_distance` (:319-331):
        // 2000 units is 50.8 m, which rounds to 51 where a truncation would say 50.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();

        gui.Update(Coach(state));

        gui.DialogVariable("student_distance").ShouldBe("Distance: 51 (must stay within 30)");
    }

    [Test]
    public void Update_ACoachUnderHudMinmode_StillSetsTheMap()
    {
        // `m_bCoaching == true || !cl_hud_minmode` (:558): a coach keeps the key labels and map that minmode skips.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        Dictionary<string, string> client = new() { ["cl_hud_minmode"] = "1" };
        HudState coach = Coach(state) with { ConVars = state.ConVars with { Client = client.GetValueOrDefault } };

        gui.Update(coach with { Coaching = false });
        gui.MapLabel.Text.ShouldBe("map: cp_bridge", "the control: minmode without coaching skips it");

        // `UpdateKeyLabels` (:301) runs before the flag is taken (:314), so the frame that starts coaching still skips it.
        gui.Update(coach);
        gui.MapLabel.Text.ShouldBe("map: cp_bridge", "the frame the coaching starts reads the old flag");

        gui.Update(coach);
        gui.MapLabel.Text.ShouldBe("Map: PROCESS F12");
    }

    /// <summary>A POV recorder coaching player 6, 2000 units away along X.</summary>
    private static HudState Coach(HudState state) => state with
    {
        IsHltv = false,
        SpectatorGuiShown = true,
        HasLocalPlayer = true,
        Team = 1,
        LocalIndex = 1,
        Coaching = true,
        Student = 6,
        Players =
        [
            new ScenePlayer(EntityIndex: 1, X: 0f, Y: 0f, Z: 0f, Team: 1, Health: null, PlayerClass: null),
            new ScenePlayer(EntityIndex: 6, X: 2000f, Y: 0f, Z: 0f, Team: SceneTeams.Red, Health: 125, PlayerClass: 3)
            {
                EntityHealth = 125,
                MaxHealth = 200,
                MaxHealthForBuffing = 200,
            },
        ],
    };

    [Test]
    public void PerformLayout_ACoachLayout_PlacesTheStudentHealthOnHealthPositioning()
    {
        // `PerformLayout` (:191-201): the student's health panel takes `HealthPositioning`'s bounds.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        HudViewport viewport = (HudViewport)gui.Parent!;

        gui.Update(Coach(state));
        VguiLayout.SolveTraverse(viewport, viewport.Context!);

        (gui.StudentHealth.X, gui.StudentHealth.Y, gui.StudentHealth.Wide, gui.StudentHealth.Tall).ShouldBe((20, 30, 40, 50));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Update_InTraining_LeavesTheClassOrTeamHintEmpty(bool hltv)
    {
        // `TFGameRules()->IsInTraining()` (:502), `m_bIsInTraining` (tf_gamerules.h:678), is tested BEFORE SourceTV and the
        // team: `wzTemp = L""`, which `UTIL_ReplaceKeyBindings` turns into an empty `wzFinal` (cdll_util.cpp:872-875).
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        HudState training = state with
        {
            IsHltv = hltv,
            SpectatorGuiShown = true,
            HasLocalPlayer = !hltv,
            Team = 1,
            Rules = new SceneGameRules(false, 0, false) { InTraining = true },
        };

        gui.Update(training with { Rules = new SceneGameRules(false, 0, false) });
        gui.ClassOrTeamLabel.Text.ShouldNotBeEmpty("the control: outside training the hint is set");

        gui.Update(training);
        gui.ClassOrTeamLabel.Text.ShouldBeEmpty();
    }

    [Test]
    public void Update_ADeadPlayerUnderForceCameraNone_HidesTheCycleKeysAndTheirCaptions()
    {
        // `bSuppressCycle` (:595): a player on a team under `mp_forcecamera 2` (`OBS_ALLOW_NONE`).
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        Dictionary<string, string> server = new() { ["mp_forcecamera"] = "2" };

        gui.Update(state with
        {
            IsHltv = false,
            SpectatorGuiShown = true,
            HasLocalPlayer = true,
            Team = SceneTeams.Red,
            ConVars = state.ConVars with { Find = server.GetValueOrDefault },
        });

        gui.CycleTargetFwdKeyLabel.Visible.ShouldBeFalse();
        gui.FindChildByName("CycleTargetFwdLabel")!.Visible.ShouldBeFalse();
        gui.SwitchCamModeKeyLabel!.Visible.ShouldBeFalse();
        gui.ClassOrTeamLabel.Text.ShouldBe("Press [ PERIOD ] to Change Class");
    }

    [Test]
    public void Update_APlayerUnderForceCameraTeam_HidesOnlyTheSwitchKey()
    {
        // `mp_forcecamera 1` (`OBS_ALLOW_TEAM`, the default): the switch key hides (:562), the cycle keys do not (:595).
        (TfSpectatorGui gui, HudState state) = BuiltPlain();

        gui.Update(state with { IsHltv = false, SpectatorGuiShown = true, HasLocalPlayer = true, Team = SceneTeams.Red });

        gui.SwitchCamModeKeyLabel!.Visible.ShouldBeFalse();
        gui.FindChildByName("SwitchCamModeLabel")!.Visible.ShouldBeFalse();
        gui.CycleTargetFwdKeyLabel.Visible.ShouldBeTrue();
        gui.CycleTargetFwdKeyLabel.Text.ShouldBe("[MOUSE1]");
    }

    [Test]
    public void Update_APlayerUnderFadeToBlack_HidesTheCycleKeysToo()
    {
        // `mp_fadetoblack` alone suppresses both, under `mp_forcecamera 0` (`OBS_ALLOW_ALL`) (:562, :595).
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        Dictionary<string, string> server = new() { ["mp_forcecamera"] = "0", ["mp_fadetoblack"] = "1" };
        HudState playing = state with
        {
            IsHltv = false,
            SpectatorGuiShown = true,
            HasLocalPlayer = true,
            Team = SceneTeams.Blu,
            ConVars = state.ConVars with { Find = server.GetValueOrDefault },
        };

        gui.Update(playing);

        gui.CycleTargetRevKeyLabel.Visible.ShouldBeFalse();
        gui.FindChildByName("CycleTargetRevLabel")!.Visible.ShouldBeFalse();
        gui.SwitchCamModeKeyLabel!.Visible.ShouldBeFalse();

        server["mp_fadetoblack"] = "0";
        gui.Update(playing);

        gui.CycleTargetRevKeyLabel.Visible.ShouldBeTrue("the control: with neither set, all show");
        gui.SwitchCamModeKeyLabel.Visible.ShouldBeTrue();
    }

    [Test]
    public void Update_UnderHudMinmode_LeavesTheMapLabelAsLoaded()
    {
        // `cl_hud_minmode` skips the key labels and the map (:558) — the `.res`'s `visible_minmode 0` hides it instead.
        (TfSpectatorGui gui, HudState state) = BuiltPlain();
        Dictionary<string, string> client = new() { ["cl_hud_minmode"] = "1" };

        gui.Update(state with { ConVars = state.ConVars with { Client = client.GetValueOrDefault } });

        gui.MapLabel.Text.ShouldBe("map: cp_bridge");
        gui.ClassOrTeamLabel.Text.ShouldBe("Press [ ALT ] for Auto Director", "the hint is above the minmode test");
    }

    /// <summary>
    /// The viewport's frame as the game runs it: the panel's `Update` (which makes the cards), a layout pass (which applies
    /// their scheme, so `classimage` is found and `Reset` runs), then the next update (:1144) filling them in.
    /// </summary>
    private static void Frame(TfSpectatorGui gui, HudState state)
    {
        HudViewport viewport = (HudViewport)gui.Parent!;

        gui.Update(state);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);
        gui.UpdatePlayerPanels(state);
    }

    private static HudState State(bool tournament, bool specGui)
    {
        Dictionary<string, string> server = new() { ["mp_tournament"] = tournament ? "1" : "0" };
        Dictionary<string, string> client = new() { ["cl_use_tournament_specgui"] = specGui ? "1" : "0" };

        return new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 0, Alive: false)
        {
            ConVars = new HudConVars(server.GetValueOrDefault, client.GetValueOrDefault),
        };
    }

    /// <summary>
    /// The stock `Spectator.res`'s labels as shipped — their placeholder texts kept — over a SourceTV recording of
    /// cp_process_f12, with the strings `valve_english.txt` and `tf_english.txt` give and four keys bound.
    /// </summary>
    private static (TfSpectatorGui Gui, HudState State) BuiltPlain()
    {
        (TfSpectatorGui gui, HudState state, _) = BuiltPlainWithStrings();

        return (gui, state);
    }

    /// <summary><see cref="BuiltPlain"/>, with the localisation table to change under it.</summary>
    internal static (TfSpectatorGui Gui, HudState State, Dictionary<string, string> Strings) BuiltPlainWithStrings()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["Resource/UI/Spectator.res"] = Encoding.UTF8.GetBytes("""
                "Resource/UI/Spectator.res"
                {
                    "specgui" { }
                    "topbar" { "tall" "84" }
                    "MapLabel" { "ControlName" "CExLabel" "fieldName" "MapLabel" "labelText" "map: cp_bridge" }
                    "ClassOrTeamLabel" { "ControlName" "CExLabel" "fieldName" "ClassOrTeamLabel" "labelText" "#TF_Spectator_ChangeTeam" }
                    "SwitchCamModeKeyLabel" { "ControlName" "CExLabel" "fieldName" "SwitchCamModeKeyLabel" "labelText" "#TF_Spectator_ChangeTeam" }
                    "SwitchCamModeLabel" { "ControlName" "CExLabel" "fieldName" "SwitchCamModeLabel" "labelText" "#TF_Spectator_SwitchCamMode" }
                    "CycleTargetFwdKeyLabel" { "ControlName" "CExLabel" "fieldName" "CycleTargetFwdKeyLabel" "labelText" "#TF_Spectator_ClassOrTeamKey" }
                    "CycleTargetFwdLabel" { "ControlName" "CExLabel" "fieldName" "CycleTargetFwdLabel" "labelText" "#TF_Spectator_CycleTargetFwd" }
                    "CycleTargetRevKeyLabel" { "ControlName" "CExLabel" "fieldName" "CycleTargetRevKeyLabel" "labelText" "#TF_Spectator_ClassOrTeamKey" }
                    "CycleTargetRevLabel" { "ControlName" "CExLabel" "fieldName" "CycleTargetRevLabel" "labelText" "#TF_Spectator_CycleTargetRev" }
                    "TipLabel" { "ControlName" "CExLabel" "fieldName" "TipLabel" "labelText" "%tip%" }
                }
                """),
            // The student's health panel's own layout: the background hidden until `SetHealth` shows it, as a reload of
            // the shipped file leaves it.
            ["resource/UI/SpectatorGUIHealth.res"] = Encoding.UTF8.GetBytes("""
                "resource/UI/SpectatorGUIHealth.res"
                {
                    "PlayerStatusHealthImageBG" { "ControlName" "ImagePanel" "fieldName" "PlayerStatusHealthImageBG" "visible" "0" }
                }
                """),
            ["Resource/UI/SpectatorCoach.res"] = Encoding.UTF8.GetBytes("""
                "Resource/UI/SpectatorCoach.res"
                {
                    "specgui" { }
                    "topbar" { "tall" "84" }
                    "MapLabel" { "ControlName" "CExLabel" "fieldName" "MapLabel" "labelText" "map: cp_bridge" }
                    "StudentDistanceLabel" { "ControlName" "CExLabel" "fieldName" "StudentDistanceLabel" "labelText" "%student_distance%" }
                    "Crosshair" { "ControlName" "ImagePanel" "fieldName" "Crosshair" "visible" "1" }
                    "HealthPositioning" { "ControlName" "EditablePanel" "fieldName" "HealthPositioning" "xpos" "20" "ypos" "30" "wide" "40" "tall" "50" }
                }
                """),
        };
        Dictionary<string, string> strings = new()
        {
            ["Spec_Map"] = "Map: %s1",
            ["TR_DistanceToStudent"] = "Distance: %s1 (must stay within 30)",
            ["Tip_HLTV"] = "You are watching SourceTV.",
            ["TF_Spectator_ChangeTeam"] = "Press [ %changeteam% ] to Change Team",
            ["TF_Spectator_ChangeClass"] = "Press [ %changeclass% ] to Change Class",
            ["TF_Spectator_AutoDirector"] = "Press [ %strafe% ] for Auto Director",
            ["TF_Spectator_SwitchCamModeKey"] = "[%jump%]",
            ["TF_Spectator_SwitchCamMode"] = "Switch Camera Mode",
            ["TF_Spectator_CycleTargetFwdKey"] = "[%attack%]",
            ["TF_Spectator_CycleTargetFwd"] = "Cycle Targets (fwd)",
            ["TF_Spectator_CycleTargetRevKey"] = "[%attack2%]",
            ["TF_Spectator_CycleTargetRev"] = "Cycle Targets (rev)",
        };
        Dictionary<string, string> keys = new()
        {
            ["jump"] = "space", ["attack"] = "mouse1", ["attack2"] = "mouse2", ["changeteam"] = "comma", ["changeclass"] = "period",
            ["strafe"] = "alt", ["slot1"] = "1",
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);
        VguiContext context = new(colours, VguiBorders.Load(scheme, colours, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Surface = new TextRecorder(),
            Read = files.GetValueOrDefault,
            Localize = strings.GetValueOrDefault,
        };
        HudState state = State(true, false) with
        {
            IsHltv = true,
            HasLocalPlayer = false,
            CurTime = 12.5f,
            LevelBaseName = "cp_process_f12",
            KeyLookupBinding = keys.GetValueOrDefault,
        };
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context };

        viewport.SetState(state);

        TfSpectatorGui gui = new(viewport);

        gui.PerformApplySchemeSettings(context);
        return (gui, state, strings);
    }

    private static (TfSpectatorGui Gui, HudState State) Built()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["Resource/UI/SpectatorTournament.res"] = Encoding.UTF8.GetBytes("""
                "Resource/UI/SpectatorTournament.res"
                {
                    "specgui"
                    {
                        "team1_player_base_x" "10"
                        "team1_player_base_y" "100"
                        "team1_player_delta_x" "0"
                        "team1_player_delta_y" "30"
                        "team2_player_base_x" "500"
                        "team2_player_base_y" "100"
                        "team2_player_delta_x" "0"
                        "team2_player_delta_y" "30"
                        "playerpanels_kv"
                        {
                            "wide" "100"
                            "tall" "28"
                            "classimage" { "ControlName" "CTFClassImage" "fieldName" "classimage" "wide" "20" "tall" "20" }
                        }
                    }
                    "topbar" { "tall" "50" }
                }
                """),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colours = VguiScheme.Load(scheme);
        VguiContext context = new(colours, VguiBorders.Load(scheme, colours, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Surface = new TextRecorder(),
            Read = files.GetValueOrDefault,
        };
        HudState state = State(true, true) with
        {
            IsHltv = true,
            Team = 1,
            LocalIndex = 1,
            CurTime = 12.5f,
            ServerTime = 12.5f,
            Names = new Dictionary<int, string> { [2] = "Med", [3] = "Sol", [4] = "Sco" },
            ScoreboardPlayers =
            [
                new SceneScoreboardPlayer(1) { Connected = true, Team = 1, PlayerClass = 0 },
                new SceneScoreboardPlayer(2) { Connected = true, Team = SceneTeams.Blu, PlayerClass = Medic, Alive = true, Health = 150, MaxHealth = 150, ChargeLevel = 45 },
                new SceneScoreboardPlayer(3) { Connected = true, Team = SceneTeams.Red, PlayerClass = Soldier, Alive = false, NextRespawnTime = 20f },
                new SceneScoreboardPlayer(4) { Connected = true, Team = SceneTeams.Blu, PlayerClass = Scout, Alive = true, Health = 125, MaxHealth = 125 },
            ],
        };
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context };

        viewport.SetState(state);

        TfSpectatorGui gui = new(viewport);

        gui.PerformApplySchemeSettings(context);
        return (gui, state);
    }
}
