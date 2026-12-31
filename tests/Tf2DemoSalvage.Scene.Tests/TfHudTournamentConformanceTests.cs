using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudTournament` (tf_hud_tournament.cpp:71-1017), B1309.</summary>
/// <remarks>Two of RED, 1 and 2, and one of BLU, 3; the recorder is 1. The panel is 640 wide, so its middle is at 320, and a card's step is 52.</remarks>
public sealed class TfHudTournamentConformanceTests
{
    private const int Red = SceneTeams.Red, Blu = SceneTeams.Blu;

    private static readonly Dictionary<string, string> Words = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["TF_RedTeam_Name"] = "RED", ["TF_BlueTeam_Name"] = "BLU", ["Tournament_Instructions"] = "F4", ["Tournament_Instructions_Ready"] = "press F4",
        ["Tournament_Instructions_Waiting"] = "too few", ["Tournament_WaitingForTeam"] = "a team", ["Tournament_WaitingForTeams"] = "the teams",
        ["Tournament_CountDownTime"] = "%s1", ["Tournament_Countdown"] = "in %s1 seconds", ["Tournament_Countdown_Sec"] = "in %s1 second",
        ["Tournament_TeamReady"] = "READY", ["Tournament_TeamNotReady"] = "NOT READY", ["Tournament_WinConditions"] = "Win: ",
        ["Tournament_WinConditionsNone"] = "none", ["Tournament_WinConditionsMinute"] = "minute", ["Tournament_WinConditionsMinutes"] = "minutes",
        ["Tournament_WinConditionsWin"] = "win", ["Tournament_WinConditionsWins"] = "wins", ["Tournament_WinConditionsRound"] = "round",
        ["Tournament_WinConditionsRounds"] = "rounds",
    };

    /// <summary>It is there while a tournament waits for its players and the recorder lives, but in arena whether he does or not (:575-600, :688).</summary>
    [TestCase("1", true, true, 0, 4, true)]
    [TestCase("0", true, true, 0, 4, false)]
    [TestCase("1", false, true, 0, 4, false)]
    [TestCase("1", true, false, 0, 4, false)]
    [TestCase("1", true, false, SceneGameRules.GameTypeArena, 4, true)]
    [TestCase("1", true, true, 0, HudState.RoundStateGameOver, false)]
    public void ShouldDraw_ThePanel_IsForAMatchThatHasNotBegun(string tournament, bool waits, bool alive, int type, int round, bool draws)
    {
        HudState state = Waiting(("mp_tournament", tournament));
        state = state with { Alive = alive, RoundState = round, Rules = state.Rules with { WaitingForPlayers = waits, GameType = type } };

        Ticked(state).ShouldDraw(state).ShouldBe(draws);
    }

    /// <summary>What the teams are waited for with, and the seconds once all are ready (:280-388).</summary>
    [TestCase(true, -1f, "the teams", "F4")]
    [TestCase(false, -1f, "the teams", "F4")]
    [TestCase(false, 15f, "in 5 seconds", "")]
    [TestCase(false, 11f, "in 1 second", "")]
    [TestCase(false, 40.5f, "in 31 seconds", "")]
    public void OnTick_BeforeTheMatch_SaysWhatItWaitsFor(bool awaits, float restarts, string says, string ready)
    {
        HudState state = Waiting();
        TfHudTournament panel = Ticked(state with { Rules = state.Rules with { AwaitingReadyRestart = awaits, RestartRoundTime = restarts } });

        (panel.DialogVariable("tournamentstatelabel"), panel.DialogVariable("readylabel")).ShouldBe((says, ready));
        panel.Players.ShouldBeEmpty("no cards but where each player says for himself");
    }

    [TestCase(false, false, "NOT READY", "NOT READY")]
    [TestCase(true, false, "READY", "NOT READY")]
    [TestCase(false, true, "NOT READY", "READY")]
    public void OnTick_TheTeams_SayWhetherTheyAreReady(bool red, bool blue, string redSays, string blueSays)
    {
        HudState state = Waiting();
        TfHudTournament panel = Ticked(state with { Rules = state.Rules with { TeamReady = (red, blue) } }, out List<string> sounds);

        (panel.DialogVariable("redstate"), panel.DialogVariable("bluestate")).ShouldBe((redSays, blueSays));
        (panel.DialogVariable("rednamelabel"), panel.DialogVariable("bluenamelabel")).ShouldBe(("RED", "BLU"));
        sounds.Count(static sound => sound == "Hud.Hint").ShouldBe(red || blue ? 1 : 0, "once as it changes (:420-433)");
    }

    /// <summary>A skip to where a team is ready is silent, and the next change is heard (D270).</summary>
    [Test]
    public void SeekReset_ATeamAlreadyReady_IsNotHeardAgain()
    {
        HudState state = Waiting();
        TfHudTournament panel = Ticked(state with { Rules = state.Rules with { TeamReady = (true, false) } }, out List<string> sounds);
        sounds.ShouldBe(["Hud.Hint"], "the control: as it changed");

        panel.SeekReset((true, false), begins: false);
        panel.OnTick();

        sounds.ShouldBe(["Hud.Hint"]);
        panel.DialogVariable("redstate").ShouldBe("READY");

        panel.SeekReset((true, true), begins: false);
        panel.OnTick();

        sounds.Count.ShouldBe(2, "what the playthrough had last told of was not this");
    }

    /// <summary>`CTeamplayRoundBasedRules::Update` (teamplayroundbased_gamerules.cpp:3530): the match first, then a round's doors, at time 10.</summary>
    [TestCase(15f, -1f, true, 5)]
    [TestCase(10.2f, -1f, true, 1)]
    [TestCase(10f, -1f, true, 0)]
    [TestCase(-1f, 12.5f, true, 3)]
    [TestCase(12f, 20f, true, 2)]
    [TestCase(9f, 20f, true, 10)]
    [TestCase(15f, -1f, false, 0)]
    public void SecondsToStart_TheRulesTimes_AreWholeSeconds(float restarts, float countdown, bool rules, int expected) =>
        TfHudTournament.SecondsToStart(Waiting() with
        {
            Rules = SceneGameRules.Unsent with { Present = rules, RestartRoundTime = restarts, CountdownTime = countdown },
        }).ShouldBe(expected);

    /// <summary>"F4" turns red until he is ready (:636-648), and begins that again as he spawns (:534) and as the panel comes up (:680).</summary>
    [Test]
    public void OnTick_AsHeGetsReady_StopsItsPulse()
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(state, out _, out List<string> played);
        Played().ShouldBe(["HudReadyPulse"], "the control");

        panel.HandleGameEvent(Made(TfHudTournament.Respawn), state);
        Played().ShouldBe(["HudReadyPulse"]);

        panel.ShouldDraw(state).ShouldBeTrue();
        Played().ShouldBe(["HudReadyPulse"]);

        state = state with { Rules = state.Rules with { PlayersReady = (System.UInt128)1 << 1 } };
        HudViewport.Of(panel)!.SetState(state);
        panel.OnTick();
        Played().ShouldBe(["HudReadyPulseEnd"]);

        panel.HandleGameEvent(Made(TfHudTournament.Respawn), state);
        Played().ShouldBeEmpty();

        List<string> Played() => Animated(panel, played);
    }

    /// <summary>The numbers come up and go with the countdown (:392-402), by the kind of match, and in a first competitive round move down at ten (:547-557).</summary>
    [TestCase(-1, "HudTournament_ShowTimerDefault")]
    [TestCase(2, "HudTournament_ShowTimerCompetitive")]
    public void OnTick_TheCountdown_ShowsItsNumbers(int group, string shows)
    {
        HudState state = ReadyMode();
        state = state with { Rules = state.Rules with { MatchGroup = group, AwaitingReadyRestart = false, RestartRoundTime = 40f } };
        TfHudTournament panel = Ticked(state, out _, out List<string> played);
        Animated(panel, played).ShouldContain(shows);

        panel.HandleGameEvent(Seconds(10), state);
        Animated(panel, played).ShouldBe(group == 2 ? ["HudTournament_MoveTimerDown"] : []);

        HudViewport.Of(panel)!.SetState(state with { Rules = state.Rules with { AwaitingReadyRestart = true, RestartRoundTime = -1f } });
        panel.OnTick();
        Animated(panel, played).ShouldBe(["HudTournament_HideTimer"]);

        panel.HandleGameEvent(Made("competitive_victory"), state);
        Animated(panel, played).ShouldBe(["HudTournament_DoorsCloseEndRound"]);
    }

    /// <summary>A skip into the last ten seconds of a first competitive round has its numbers down there at once, as playing has (D270).</summary>
    /// <remarks>Not where the demo begins there: no tenth second ever passed.</remarks>
    [TestCase(18f, false, true)]
    [TestCase(18f, true, false)]
    [TestCase(40f, false, false)]
    public void SeekReset_IntoTheCountdown_HasItsNumbersWherePlayingHas(float restarts, bool begins, bool down)
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(
            state with { Rules = state.Rules with { MatchGroup = 2, AwaitingReadyRestart = false, RestartRoundTime = restarts } }, out _, out List<string> played);
        Animated(panel, played).ShouldNotContain("HudTournament_MoveTimerDown", "the control: which played, its event says so");

        panel.SeekReset(default, begins);
        panel.OnTick();

        Animated(panel, played).Contains("HudTournament_MoveTimerDown").ShouldBe(down);
    }

    /// <summary>A countdown that begins as a skip's landing is long past is played as it is, with no tenth second of its own.</summary>
    [Test]
    public void OnTick_ACountdownLongAfterASeek_KeepsItsNumbers()
    {
        HudState state = ReadyMode();
        state = state with { Rules = state.Rules with { MatchGroup = 2 } };
        TfHudTournament panel = Ticked(state, out _, out List<string> played);
        panel.SeekReset(default, begins: false);
        panel.OnTick();

        HudViewport.Of(panel)!.SetState(state with { Rules = state.Rules with { AwaitingReadyRestart = false, RestartRoundTime = 15f } });
        panel.OnTick();

        Animated(panel, played).ShouldContain("HudTournament_ShowTimerCompetitive", "the control");
        panel.HandleGameEvent(Made(TfHudTournament.Respawn), state);
        Animated(panel, played).ShouldNotContain("HudTournament_MoveTimerDown");
    }

    /// <summary>A card whose player is of neither team any more has no place among theirs (:1006): at the left of nothing, where any card begins.</summary>
    [Test]
    public void OnTick_APlayerOfNoTeam_LeavesTheRestInOrder()
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(state);
        HudViewport viewport = HudViewport.Of(panel)!;
        viewport.SetState(state with { ScoreboardPlayers = [Player(1, SceneTeams.Spectator), Player(2, Red), Player(3, Blu)] });

        // `PerformLayout`'s own pass, before the next tick deals the cards again.
        panel.InvalidateLayout();
        VguiLayout.SolveTraverse(viewport, viewport.Context!);

        (panel.Players[0].X, panel.Players[1].X, panel.Players[2].X).ShouldBe((0, 320 - 52, 320));
    }

    /// <summary>In Mann vs. Machine his own team alone, in the middle; in a competitive match blue at the left, with a gap for the picture between (:845-900, :939-1017).</summary>
    [TestCase(true, -1, "1@270 2@320")]
    [TestCase(false, 2, "1@350 2@390 3@250")]
    public void OnTick_AnotherKindOfMatch_HasItsOwnOrder(bool mannVsMachine, int group, string cards)
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(state with { Rules = state.Rules with { MannVsMachine = mannVsMachine, MatchGroup = group } });

        string.Join(' ', panel.Players.Where(static card => card.PlayerIndex > 0).Select(static card => $"{card.PlayerIndex}@{card.X}")).ShouldBe(cards);
        panel.FindChildByName("TournamentConditionLabel")!.Visible.ShouldBeFalse();
    }

    /// <summary>In a casual match nobody says he is ready: the seconds alone (:339-344, tf_match_description_casual.cpp:41).</summary>
    [Test]
    public void OnTick_ACasualMatch_CountsAndAsksNobody()
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(state with { Rules = state.Rules with { MatchGroup = 7, RestartRoundTime = 40f } });

        (panel.DialogVariable("tournamentstatelabel"), panel.DialogVariable("readylabel")).ShouldBe(("30", string.Empty));
        panel.Players.ShouldBeEmpty();
    }

    /// <summary>One who leaves has no card, and the rest close up (:893-897).</summary>
    [Test]
    public void OnTick_APlayerLeaves_HasNoCardLeft()
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(state);

        HudViewport.Of(panel)!.SetState(state with { ScoreboardPlayers = [Player(2, Red), Player(3, Blu)] });
        panel.OnTick();

        panel.Players.Select(static card => card.PlayerIndex).ShouldBe([2, 3, 0]);
        panel.Players[2].Visible.ShouldBeFalse();
    }

    /// <summary>*Seen* in TF2: "Win Conditions: 2 rounds" (:435-485).</summary>
    [TestCase("0", "0", "0", "Win: none")]
    [TestCase("0", "0", "-1", "Win: ")]
    [TestCase("0", "0", "2", "Win: 2 rounds")]
    [TestCase("30", "5", "0", "Win: 30 minutes, 5 wins")]
    [TestCase("1", "1", "1", "Win: 1 minute, 1 win, 1 round")]
    public void OnTick_TheServersLimits_AreTheWinConditions(string time, string wins, string rounds, string says) =>
        Ticked(Waiting(("mp_tournament", "1"), ("mp_timelimit", time), ("mp_winlimit", wins), ("mp_maxrounds", rounds))).DialogVariable("winconditions").ShouldBe(says);

    /// <summary>Under `mp_tournament_readymode` each has a card, his own team's at the left of the middle, with his mark (:939-1017, tf_playerpanel.cpp:266-300).</summary>
    [Test]
    public void OnTick_WhereEachPlayerSaysForHimself_HasACardForEach()
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(state with { Rules = state.Rules with { PlayersReady = (System.UInt128)1 << 2, HaveMinPlayersToEnableReady = true } });

        panel.Players.Select(static card => (card.PlayerIndex, card.X, card.Y)).ShouldBe([(1, 320 - 104, 66), (2, 320 - 52, 66), (3, 320, 66)]);
        panel.Players.Select(static card => card.FindChildByName("ReadyImage")!.Visible).ShouldBe([false, true, false]);
        panel.Players.ShouldAllBe(static card => card.FindChildByName("ReadyBG")!.Visible && !card.HealthIcon.Visible);
        (panel.DialogVariable("tournamentstatelabel"), panel.DialogVariable("readylabel")).ShouldBe(("a team", "press F4"));
        panel.Players[0].DialogVariable("specindex").ShouldBe(string.Empty, "no key to watch him by");
    }

    [Test]
    public void OnTick_WithTooFewPlayers_SaysSo() => Ticked(ReadyMode()).DialogVariable("readylabel").ShouldBe("too few");

    /// <summary>In the last ten seconds nobody can go back on it, and the cards go (:918-923).</summary>
    [TestCase(20.5f, true, "11", "press F4")]
    [TestCase(20f, false, "10", "")]
    public void OnTick_TheLastTenSeconds_HaveNoCards(float restarts, bool cards, string says, string ready)
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(state with { Rules = state.Rules with { AwaitingReadyRestart = false, RestartRoundTime = restarts } });

        panel.Players.ShouldAllBe(card => card.Visible == cards);
        (panel.DialogVariable("tournamentstatelabel"), panel.DialogVariable("readylabel")).ShouldBe((says, ready));
    }

    [Test]
    public void OnTick_UnderTheScoreboard_IsPutAwayInReadyMode()
    {
        HudState state = ReadyMode();
        TfHudTournament panel = Ticked(state);
        panel.ShouldDraw(state).ShouldBeTrue("the control");

        panel.ScoreboardVisible = true;
        panel.OnTick();

        panel.ShouldDraw(state).ShouldBeFalse();
    }

    /// <summary>`PlaySounds` (:136-254).</summary>
    [TestCase(60, 0, null)]
    [TestCase(60, 2, "Announcer.CompGame1Begins60Seconds")]
    [TestCase(30, 2, "Announcer.CompGame1Begins30Seconds")]
    [TestCase(10, 0, "Announcer.RoundBegins10Seconds")]
    [TestCase(10, 2, "Announcer.CompGame1Begins10Seconds")]
    [TestCase(9, 0, null)]
    [TestCase(6, 0, null)]
    [TestCase(5, 0, "Announcer.RoundBegins5Seconds")]
    [TestCase(1, 2, "Announcer.CompGameBegins01Seconds")]
    public void HandleGameEvent_TheSecondsBeforeAMatch_AreCalled(int seconds, int group, string? expected)
    {
        HudState state = Waiting();
        state = state with { Rules = state.Rules with { MatchGroup = group == 0 ? -1 : group } };
        TfHudTournament panel = Ticked(state, out List<string> sounds);

        panel.HandleGameEvent(Seconds(seconds), state);

        sounds.ShouldBe(expected is null ? [] : [expected]);
    }

    /// <summary>In Mann vs. Machine by which wave it is (:163-232).</summary>
    [TestCase(10, 1, 6, -1, "", "Announcer.MVM_First_Wave_Start")]
    [TestCase(10, 1, 6, 1, "", "Announcer.MVM_First_Wave_Start")]
    [TestCase(10, 3, 6, -1, "", "Announcer.MVM_Wave_Start")]
    [TestCase(10, 6, 6, -1, "", "Announcer.MVM_Final_Wave_Start")]
    [TestCase(9, 6, 6, -1, "tank", "music.mvm_start_last_wave")]
    [TestCase(9, 2, 6, -1, "tank_mk2", "music.mvm_start_tank_wave")]
    [TestCase(9, 4, 6, -1, "scout", "music.mvm_start_mid_wave")]
    [TestCase(9, 3, 6, -1, "scout", "music.mvm_start_wave")]
    [TestCase(5, 3, 6, -1, "scout", "Announcer.RoundBegins5Seconds")]
    public void SoundAt_AWaveOfRobots_IsThatWaves(int seconds, int wave, int waves, int group, string robot, string expected) =>
        TfHudTournament.SoundAt(seconds, Waiting() with
        {
            Rules = SceneGameRules.Unsent with { MannVsMachine = true, MatchGroup = group },
            Wave = new SceneWave([new SceneWaveClass(robot, 1, 0, true)], wave, waves, 10, false, 0),
        }).ShouldBe(expected);

    private static SceneGameEvent Seconds(int seconds) =>
        new(1, "restart_timer_time", new Dictionary<string, object?> { ["time"] = seconds }, new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 0 };

    private static HudState Waiting(params (string, string)[] conVars) =>
        new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1) with
        {
            ConVars = TestConVars.Of(conVars.Length > 0 ? conVars : [("mp_tournament", "1")]), Team = Red, RoundState = HudState.RoundStateBetweenRounds,
            Rules = SceneGameRules.Unsent with { Present = true, WaitingForPlayers = true, AwaitingReadyRestart = true },
            Names = new Dictionary<int, string> { [1] = "one", [2] = "two", [3] = "three" },
            ScoreboardPlayers = [Player(3, Blu), Player(1, Red), Player(2, Red), Player(4, SceneTeams.Spectator), Player(5, Blu) with { Connected = false }],
            Teams = [new SceneTeam(Red), new SceneTeam(Blu)],
        };

    private static HudState ReadyMode() => Waiting(("mp_tournament", "1"), ("mp_tournament_readymode", "1"));

    private static SceneScoreboardPlayer Player(int index, int team) =>
        new(index) { Connected = true, Valid = true, Alive = true, Team = team, PlayerClass = 1, Health = 100, MaxHealth = 125 };

    private static SceneGameEvent Made(string name) =>
        new(1, name, new Dictionary<string, object?>(), new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 0 };

    /// <summary>What animations have begun since it was last asked; each plays a sound of its own name.</summary>
    private static List<string> Animated(TfHudTournament panel, List<string> played)
    {
        HudViewport viewport = HudViewport.Of(panel)!;
        viewport.Animations.UpdateAnimations(viewport.State.CurTime, viewport.Context!);
        List<string> since = [.. played];
        played.Clear();
        return since;
    }

    private static TfHudTournament Ticked(HudState state) => Ticked(state, out _);

    private static TfHudTournament Ticked(HudState state, out List<string> sounds) => Ticked(state, out sounds, out _);

    private static TfHudTournament Ticked(HudState state, out List<string> sounds, out List<string> played)
    {
        const string Script = """
            event HudReadyPulse { PlaySound 0 HudReadyPulse }
            event HudReadyPulseEnd { PlaySound 0 HudReadyPulseEnd }
            event HudTournament_ShowTimerDefault { PlaySound 0 HudTournament_ShowTimerDefault }
            event HudTournament_ShowTimerCompetitive { PlaySound 0 HudTournament_ShowTimerCompetitive }
            event HudTournament_HideTimer { PlaySound 0 HudTournament_HideTimer }
            event HudTournament_MoveTimerDown { PlaySound 0 HudTournament_MoveTimerDown }
            event HudTournament_DoorsCloseEndRound { PlaySound 0 HudTournament_DoorsCloseEndRound }
            """;

        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        const string Layout = """
            R {
                HudTournament {
                    wide 250 tall 480 team2_player_delta_x 47 if_readymode { wide 640 team1_player_base_y 66 team2_player_delta_x 52 }
                    if_mvm { wide 640 team2_player_delta_x 50 } if_competitive { wide 640 teams_player_delta_x_comp 40 }
                }
                playerpanels_kv { visible 0 wide 50 tall 33 }
            }
            """;
        HudViewport viewport = new()
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Localize = Words.GetValueOrDefault,
                Read = static path => path switch
                {
                    "resource/UI/HudTournament.res" => Encoding.UTF8.GetBytes(Layout),
                    "scripts/ready.txt" => Encoding.UTF8.GetBytes(Script),
                    _ => null,
                },
            },
        };
        viewport.Animations.SetScriptFile(viewport, "scripts/ready.txt", wipeAll: true, viewport.Context).ShouldBeTrue();
        List<string> animated = [];
        played = animated;
        viewport.Animations.SoundPlayed = animated.Add;
        List<string> heard = [];
        sounds = heard;
        viewport.SoundEmitter = heard.Add;
        TfHudTournament panel = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context, forceApplySchemeSettings: true);
        viewport.SetState(state);

        // The mode is known with the first tick, the layout is loaded for it, and the next has the cards.
        for (int tick = 0; tick < 3; tick++)
        {
            panel.OnTick();
            VguiLayout.SolveTraverse(viewport, viewport.Context);
        }

        return panel;
    }
}
