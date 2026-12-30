using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CTFArenaWinPanel` (tf_hud_arena_winpanel.cpp): who won a round of arena and how, the score, and what his best did, then the other team's, B1309.</summary>
/// <remarks>
/// A viewport panel, not a HUD element: its own tick shows and hides it (:544). *Not here*, as with <see cref="TfWinPanel"/>: the players' pictures; and the
/// watcher's own menu of taunts, under which it hides (:637).
/// </remarks>
public sealed class TfArenaWinPanel : VguiEditablePanel, IVguiTickSignal
{
    /// <summary>`WINREASON_ALL_POINTS_CAPTURED`, `_OPPONENTS_DEAD` and `_STALEMATE` (teamplayroundbased_gamerules.h:84-101).</summary>
    private const int AllPointsCaptured = 1, OpponentsDead = 2, Stalemate = 5;

    private const int Chars = 256;

    private const string BlueGround = "../hud/winpanel_blue_bg_main.vmt", RedGround = "../hud/winpanel_red_bg_main.vmt", BlackGround = "../hud/winpanel_black_bg_main.vmt";

    private static readonly string[] Parts = ["Name", "Class", "Damage", "Healing", "Lifetime", "Kills"];

    private readonly VguiEditablePanel _scores, _winners, _losers;

    // `m_bShouldBeVisible`, `m_flTimeUpdateTeamScore`, `m_flFlipScoresTimes`, the scores, `m_iWinningPlayerTeam`, `m_bWasFlawlessVictory` and `m_wzTeamLose`.
    private bool _shows;
    private float _scoresAt, _flipsAt;
    private int _blueScore, _redScore, _winner;
    private bool _flawless;
    private string _lost = string.Empty;

    /// <summary>`CTFArenaWinPanel( pViewPort )` (:40).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfArenaWinPanel(HudViewport viewport)
        : base(viewport, "ArenaWinPanel")
    {
        _scores = new VguiEditablePanel(this, "ArenaWinPanelScores");
        _winners = new VguiEditablePanel(this, "ArenaWinPanelWinnersPanel");
        _losers = new VguiEditablePanel(this, "ArenaWinPanelLosersPanel");
        Visible = false;
        viewport?.AddTickSignal(this, 50);
    }

    /// <summary>The one that opens it; the others close it.</summary>
    public const string Opens = "arena_win_panel";

    /// <summary>The events it listens for (:54-57).</summary>
    public static IReadOnlySet<string> ListensFor { get; } =
        new HashSet<string>([Opens, "teamplay_round_start", "teamplay_game_over", "tf_game_over"], StringComparer.Ordinal);

    /// <inheritdoc/>
    public override string ClassName => "CTFArenaWinPanel";

    /// <summary>Whether the scoreboard is up, under which it hides (:630).</summary>
    public bool ScoreboardVisible { get; set; }

    /// <summary>`ApplySchemeSettings` (:533).</summary>
    /// <param name="context">What the scheme answers from.</param>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        LoadControlSettings("resource/UI/HudArenaWinPanel.res", context);
    }

    /// <summary>`IsFlawlessVictory` (:406): nobody of the winners died, and there were more than one of them.</summary>
    /// <param name="state">The game state.</param>
    /// <param name="winner">`m_iWinningPlayerTeam`.</param>
    /// <returns>Whether it was.</returns>
    public static bool Flawless(HudState state, int winner)
    {
        // Without the team it is one (`bAllAlive`), but only a team that won is asked.
        if (state.Teams is not { } teams || teams.All(team => team.TeamNumber != winner))
        {
            return true;
        }

        int players = teams.First(team => team.TeamNumber == winner).Players.Count;

        return players != 1 && TfHudArenaPlayerCount.Alive(state, winner) == players;
    }

    /// <summary>`FireGameEvent` (:107).</summary>
    /// <param name="fired">The event.</param>
    /// <param name="state">The game state.</param>
    public void HandleGameEvent(HudGameEvent fired, HudState state)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (fired.Event.Name == Opens)
        {
            Open(fired, state, Flawless(state, fired.Event.GetInt("winning_team")));
        }
        else
        {
            _shows = false;
        }
    }

    /// <summary>A seek (D270): as playing to here leaves it, what is past done and without the sounds.</summary>
    /// <param name="opened">The event that opened the one that is up and whether nobody of the winners had died then, or null.</param>
    /// <param name="state">The game state where the seek lands.</param>
    /// <remarks>*Interpolated*: the ConVars and the teams' names are those of the landing, as for <see cref="TfWinPanel.Restore"/>.</remarks>
    public void Restore((HudGameEvent Fired, bool Flawless)? opened, HudState state)
    {
        (_shows, _scoresAt, _flipsAt) = (false, 0f, 0f);

        if (opened is not { } up)
        {
            return;
        }

        Open(up.Fired, state, up.Flawless);

        if (_scoresAt > 0f && state.CurTime > _scoresAt)
        {
            CountUp();
        }

        if (_flipsAt > 0f && state.CurTime > _flipsAt)
        {
            Flip();
        }
    }

    /// <summary>`OnTick` (:544).</summary>
    public void OnTick()
    {
        if (HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        HudState state = viewport.State;

        if (_scoresAt > 0f && state.CurTime > _scoresAt)
        {
            viewport.SoundEmitter?.Invoke("Hud.EndRoundScored");
            CountUp();
        }

        if (_flipsAt > 0f && state.CurTime > _flipsAt)
        {
            Flip();

            if (_flawless && _winner != SceneTeams.Unassigned)
            {
                // SourceTV's own player is a spectator.
                viewport.SoundEmitter?.Invoke((state.IsHltv ? SceneTeams.Spectator : state.Team) switch
                {
                    int team when team == _winner => "Announcer.AM_FlawlessVictoryRandom",
                    SceneTeams.Spectator => "Announcer.AM_FlawlessVictory01",
                    _ => "Announcer.AM_FlawlessDefeatRandom",
                });
            }
        }

        bool hides = ScoreboardVisible || state.ObserverMode == ObserverModes.FreezeCam;

        // The round over, the players hidden for a while are not looked at: it comes down as they are back.
        if (_shows && !hides && state.RoundState is { } round && round != HudState.RoundStateTeamWin)
        {
            _shows = false;
        }

        // `SetVisible` (:87): while it is up nothing of "mid" is, whatever its priority, for it names no element as the one that locks.
        if (Visible != (_shows && !hides))
        {
            Visible = !Visible;
            viewport.HideRenderGroup("mid", Visible);
        }
    }

    private void Open(HudGameEvent fired, HudState state, bool flawless)
    {
        if (state.ScoreboardPlayers is not { } resource || HudViewport.Of(this)?.Context is not { } context)
        {
            return;
        }

        InvalidateLayout(layoutNow: false, reloadScheme: true, context);

        // `tf_arena_use_queue` 0 and a streak without end have no "Playing to".
        int streak = state.ConVars.GetInt("tf_arena_max_streak");
        bool playsTo = state.Rules.GameType == SceneGameRules.GameTypeArena && streak > 0 && state.ConVars.GetBool("tf_arena_use_queue");

        foreach (string part in (string[])["ArenaStreaksBG", "ArenaStreakLabel"])
        {
            if (_scores.FindChildByName(part) is { } child)
            {
                child.Visible = playsTo;
            }
        }

        if (playsTo)
        {
            _scores.SetDialogVariable("arenastreaktext", Say("#TF_Arena_PlayingTo", Whole(streak)));
        }

        _winner = fired.Event.GetInt("winning_team");
        _flawless = flawless;

        foreach (string label in (string[])["WinningTeamLabel", "AdvancingTeamLabel", "WinReasonLabel", "DetailsLabel"])
        {
            SetDialogVariable(label, string.Empty);
        }

        if (FindChildByName("WinPanelBG") is not VguiImagePanel ground)
        {
            return;
        }

        string blue = TfTeamNames.Localized(SceneTeams.Blu, state, Find), red = TfTeamNames.Localized(SceneTeams.Red, state, Find);
        ShowWinner(state, ground, blue, red);
        SetDialogVariable("WinReasonLabel", Reason(fired.Event.GetInt("winreason"), state, NameOf(_winner, blue, red)));
        SetDialogVariable("DetailsLabel", Details(fired, state));
        ShowScores(fired, blue, red);
        ShowPlayers(fired, state, resource);
        _shows = true;
    }

    private static string NameOf(int team, string blue, string red) => team switch
    {
        SceneTeams.Blu => blue,
        SceneTeams.Red => red,
        _ => string.Empty,
    };

    /// <summary>The ground's color and whose victory it is, and what is said of the others later (:178-248).</summary>
    private void ShowWinner(HudState state, VguiImagePanel ground, string blue, string red)
    {
        string winner = NameOf(_winner, blue, red), loser = NameOf(SceneTeams.Opposite(_winner), blue, red);
        bool tournament = state.ConVars.GetBool("mp_tournament");
        string? team = Find("#Winpanel_Team1");

        (string image, string? best, string won) = _winner switch
        {
            SceneTeams.Blu => (BlueGround, Find("#Winpanel_BlueMVPs"), string.Empty),
            SceneTeams.Red => (RedGround, Find("#Winpanel_RedMVPs"), string.Empty),
            _ => (BlackGround, Find("#Winpanel_TopPlayers"), Find("#Winpanel_Stalemate") ?? string.Empty),
        };

        if (_winner != SceneTeams.Unassigned)
        {
            won = tournament ? Say("#Winpanel_TournamentTeamWins", winner) : Say("#Winpanel_TeamWins", winner, team);
            _lost = tournament ? Say("#Winpanel_TournamentTeamLost", loser) : Say("#Winpanel_TeamLost", loser, team);
            best = tournament ? Say("#Winpanel_TournamentMVPs", winner) : best;
        }

        ground.SetImage(image);
        SetDialogVariable("TopPlayersLabel", best ?? string.Empty);
        SetDialogVariable("WinningTeamLabel", won);
        SetDialogVariable("LosingTeamLabel", string.Empty);
    }

    /// <summary>`WinReasonLabel` (:250-283).</summary>
    private string Reason(int reason, HudState state, string winner) => reason switch
    {
        AllPointsCaptured => Say("#Winreason_AllPointsCaptured", winner),
        OpponentsDead => Say(state.Rules.GameType == SceneGameRules.GameTypeArena ? "#Winreason_Arena" : "#Winreason_OpponentsDead", winner),
        Stalemate when !state.Rules.IsCompetitiveMode => Say("#Winreason_Stalemate"),
        _ => string.Empty,
    };

    /// <summary>Who took the point, or that none of the winners died (:287-318).</summary>
    private string Details(HudGameEvent fired, HudState state)
    {
        if (fired.Event.GetInt("winreason") == AllPointsCaptured)
        {
            string cappers = fired.Event.GetString("cappers");

            return cappers.Length == 0 ? string.Empty : Say("#Winpanel_WinningCapture", string.Join(", ", cappers.Select(capper => fired.PlayerName(capper))));
        }

        return _flawless && _winner != SceneTeams.Unassigned && state.Rules.GameType == SceneGameRules.GameTypeArena
            ? Find("#TF_Arena_FlawlessVictory") ?? string.Empty
            : string.Empty;
    }

    /// <summary>The score before the round, which counts up three and a half seconds later (:320-346).</summary>
    private void ShowScores(HudGameEvent fired, string blue, string red)
    {
        (int blueBefore, int redBefore) = (fired.Event.GetInt("blue_score_prev"), fired.Event.GetInt("red_score_prev"));
        (_blueScore, _redScore) = (fired.Event.GetInt("blue_score"), fired.Event.GetInt("red_score"));

        _scores.SetDialogVariable("blueteamname", blue);
        _scores.SetDialogVariable("redteamname", red);
        _scores.SetDialogVariable("blueteamscore", blueBefore);
        _scores.SetDialogVariable("redteamscore", redBefore);

        if ((_blueScore, _redScore) != (blueBefore, redBefore))
        {
            _scoresAt = fired.CurTime + 3.5f;
        }

        _scores.Visible = true;
    }

    private void CountUp()
    {
        _scores.SetDialogVariable("blueteamscore", _blueScore);
        _scores.SetDialogVariable("redteamscore", _redScore);
        _scoresAt = 0f;
    }

    /// <summary>What the best of either team did (:351-396), and `SetupPlayerStats` (:430): the winners first, for half of the time to the next round.</summary>
    private void ShowPlayers(HudGameEvent fired, HudState state, IReadOnlyList<SceneScoreboardPlayer> resource)
    {
        foreach (VguiEditablePanel panel in (VguiEditablePanel[])[_winners, _losers])
        {
            for (int row = 1; row <= 3; row++)
            {
                if (Row(panel, row) is { } empty)
                {
                    foreach (VguiLabel label in empty)
                    {
                        label.SetText(string.Empty, null);
                    }
                }
            }
        }

        _winners.Visible = true;
        _losers.Visible = false;

        // `GetBonusRoundTime()` (tf_gamerules.cpp:17735, teamplayroundbased_gamerules.cpp:3512).
        _flipsAt = fired.CurTime + (Math.Max(5, state.Rules.MannVsMachine ? 0 : state.ConVars.GetInt("mp_bonusroundtime")) * 0.5f);

        List<int> places =
            [.. Enumerable.Range(1, 6).Where(place => fired.Event.GetInt(Key(place)) is > 0 and int player && resource.Any(slot => slot.EntityIndex == player && slot.Connected))];
        int winners = 0, losers = 0;

        for (int at = 0; at < places.Count; at++)
        {
            int player = fired.Event.GetInt(Key(places[at]));

            // With no winner the first half stands where they would.
            bool first = _winner == SceneTeams.Unassigned ? at < places.Count * 0.5f : fired.Team(player) == _winner;
            int row = first ? ++winners : ++losers;

            if (Row(first ? _winners : _losers, row) is not { } labels)
            {
                continue;
            }

            string key = Key(places[at]);
            string[] texts =
            [
                fired.PlayerName(player), TfWinPanel.ClassOf(fired, player, Find), Whole(fired.Event.GetInt(key + "_damage")), Whole(fired.Event.GetInt(key + "_healing")),
                FormatSeconds(fired.Event.GetInt(key + "_lifetime")), Whole(fired.Event.GetInt(key + "_kills")),
            ];

            foreach ((VguiLabel label, string text) in labels.Zip(texts))
            {
                label.FgColor = TfHudVoiceStatus.TeamColor(fired.Team(player));
                label.SetText(text, null);
                label.Visible = true;
            }
        }

        static string Key(int place) => string.Create(CultureInfo.InvariantCulture, $"player_{place}");
    }

    /// <summary>A row's labels, or null where the file has not all of them, or the panel no such row.</summary>
    private static VguiLabel[]? Row(VguiEditablePanel panel, int row)
    {
        VguiLabel?[] labels = [.. Parts.Select(part => panel.FindChildByName(string.Create(CultureInfo.InvariantCulture, $"Player{row}{part}")) as VguiLabel)];

        return labels.Contains(null) ? null : [.. labels.OfType<VguiLabel>()];
    }

    /// <summary>The other team's best, on their color (:561-620).</summary>
    private void Flip()
    {
        _winners.Visible = false;
        _losers.Visible = true;
        _flipsAt = 0f;

        if (_winner == SceneTeams.Unassigned || FindChildByName("WinPanelBG") is not VguiImagePanel ground)
        {
            return;
        }

        bool blueWon = _winner == SceneTeams.Blu;
        ground.SetImage(blueWon ? RedGround : BlueGround);
        SetDialogVariable("TopPlayersLabel", Find(blueWon ? "#Winpanel_RedMVPs" : "#Winpanel_BlueMVPs") ?? string.Empty);
        SetDialogVariable("LosingTeamLabel", _lost);
        SetDialogVariable("WinningTeamLabel", string.Empty);
    }

    /// <summary>`FormatSeconds` (vgui/tf_statsummary.cpp:1295).</summary>
    private static string FormatSeconds(int seconds)
    {
        (int minutes, int left) = Math.DivRem(seconds, 60);
        (int hours, int rest) = Math.DivRem(minutes, 60);

        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours,2}:{rest:00}:{left:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{rest:00}:{left:00}");
    }

    private static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);

    private string Say(string token, params string?[] words) => VguiLocalize.ConstructString(Find(token), Chars, words);

    private string? Find(string token) => HudViewport.Of(this)?.Context?.Localize?.Invoke(token.TrimStart('#'));
}
