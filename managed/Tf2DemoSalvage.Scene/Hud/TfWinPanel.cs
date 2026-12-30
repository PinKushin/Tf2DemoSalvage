using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CTFWinPanel` (tf_hud_winpanel.cpp): who won the round and how, the score, and the round's three best, B1309.</summary>
/// <remarks>
/// **Not here, for no recording has it:** the players' pictures and rank badges, which are Steam's and the item server's. What `g_PR` says of a player's team
/// and class is read off the player as the event found him. *Interpolated*: the panels of a premade party's leaders are shown as they are, empty.
/// </remarks>
public sealed class TfWinPanel : VguiEditablePanel, IHudElement
{
    /// <summary>`WINREASON_*` (teamplayroundbased_gamerules.h:84-101).</summary>
    private const int
        AllPointsCaptured = 1, OpponentsDead = 2, FlagCaptureLimit = 3, DefendUntilTimeLimit = 4, Stalemate = 5, TimeLimit = 6, WinLimit = 7, WinDiffLimit = 8,
        ReactorCaptured = 9, CoresCollected = 10, ReactorReturned = 11, PlayerDestructionPoints = 12, Scored = 13, StopWatchWatchingRounds = 14,
        StopWatchWatchingFinalRound = 15, StopWatchPlayingRounds = 16;

    /// <summary>`TEAM_INVALID`.</summary>
    private const int Invalid = -1;

    /// <summary>`TF_GAMETYPE_ESCORT`, `HALLOWEEN_SCENARIO_HIGHTOWER` and `_DOOMSDAY`, and `TEAM_ROLE_ATTACKERS`.</summary>
    private const int Escort = 3, Hightower = 4, Doomsday = 5, AttackersRole = 2;

    private const int Chars = 256;

    private readonly VguiEditablePanel _teamScores;

    // `m_bShouldBeVisible`, `m_flTimeUpdateTeamScore`, `m_iBlueTeamScore` and `m_iRedTeamScore`.
    private bool _shows;
    private float _scoresAt;
    private int _blueScore, _redScore;

    /// <summary>`CTFWinPanel( pElementName )` (:39).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfWinPanel(VguiPanel viewport)
        : base(viewport, "WinPanel")
    {
        _teamScores = new VguiEditablePanel(this, "TeamScoresPanel");
        _ = new TfExLabel(_teamScores, "RedTeamLabel");
        _ = new TfExLabel(_teamScores, "BlueTeamLabel");
        _ = new VguiAvatarImagePanel(_teamScores, "RedLeaderAvatar");
        _ = new VguiAvatarImagePanel(_teamScores, "BlueLeaderAvatar");
        _ = new VguiEditablePanel(_teamScores, "RedLeaderAvatarBG");
        _ = new VguiEditablePanel(_teamScores, "BlueLeaderAvatarBG");
    }

    /// <inheritdoc/>
    public override string ClassName => "CTFWinPanel";

    /// <inheritdoc/>
    public int HiddenBits => 0;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global", "mid"];

    /// <inheritdoc/>
    public int RenderGroupPriority => 70;

    /// <summary>The events it listens for (:83-88).</summary>
    public static IReadOnlySet<string> ListensFor { get; } = new HashSet<string>(
        ["teamplay_win_panel", "teamplay_round_start", "teamplay_game_over", "tf_game_over", "training_complete", "show_match_summary"], StringComparer.Ordinal);

    /// <summary>The one that opens it; the others close it.</summary>
    public const string Opens = "teamplay_win_panel";

    /// <summary>`ShouldDraw` (:703), and `SetVisible` (:95): while it is up what is of less account in "mid" is not.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state)
    {
        bool draws = _shows && HudVisibility.ShouldDraw(state, this);

        if (HudViewport.Of(this) is { } viewport)
        {
            if (draws)
            {
                viewport.LockRenderGroup("mid", this);
            }
            else
            {
                viewport.UnlockRenderGroup("mid", this);
            }
        }

        return draws;
    }

    /// <summary>`Reset` (:72).</summary>
    public void Reset() => _shows = false;

    /// <summary>`FireGameEvent` (:115).</summary>
    /// <param name="fired">The event.</param>
    /// <param name="state">The game state.</param>
    public void HandleGameEvent(HudGameEvent fired, HudState state)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (fired.Event.Name != Opens)
        {
            _shows = false;
            return;
        }

        if (state.ScoreboardPlayers is null || HudViewport.Of(this)?.Context is not { } context)
        {
            return;
        }

        LoadControlSettings("resource/UI/WinPanel.res", context);
        InvalidateLayout(layoutNow: false, reloadScheme: true, context);

        foreach (string label in (string[])["WinningTeamLabel", "AdvancingTeamLabel", "WinReasonLabel", "DetailsLabel"])
        {
            SetDialogVariable(label, string.Empty);
        }

        // A HUD file without one of the three grounds (:182-190), or without a label of the best (:556), leaves it as it was, up or not.
        if (FindChildByName("WinPanelBGBorder") is not VguiEditablePanel ground ||
            FindChildByName("BlueScoreBG", recurseDown: true) is not VguiEditablePanel blue ||
            FindChildByName("RedScoreBG", recurseDown: true) is not VguiEditablePanel red)
        {
            return;
        }

        Round round = Round.Of(fired, state, Find);
        ShowWinner(fired, state, round, context, (ground, blue, red));
        SetDialogVariable("WinReasonLabel", Reason(state, round));
        SetDialogVariable("DetailsLabel", Details(fired, round));
        ShowScores(fired, round);

        if (!ShowBest(fired))
        {
            return;
        }

        ShowKillStreak(fired);
        ShowTeams(state);
        _shows = true;
    }

    /// <summary>The ground's color and whose victory it is (:172-296).</summary>
    private void ShowWinner(HudGameEvent fired, HudState state, Round round, VguiContext context, (VguiPanel All, VguiPanel Blue, VguiPanel Red) grounds)
    {
        // A competitive match's last is on a more opaque ground (:139-146).
        string opaque = fired.Event.GetInt("game_over") != 0 && state.Rules.IsMatchTypeCompetitive ? "MoreOpaque" : string.Empty;
        string blue = "TFFatLineBorderBlueBG" + opaque, red = "TFFatLineBorderRedBG" + opaque;

        grounds.Blue.Border = context.Borders.Get(blue);
        grounds.Red.Border = context.Borders.Get(red);
        grounds.All.Border = context.Borders.Get(round.Winner switch
        {
            SceneTeams.Blu => blue,
            SceneTeams.Red => red,
            _ => "TFFatLineBorder",
        });

        (string label, string best) = round.Winner switch
        {
            SceneTeams.Blu or SceneTeams.Red when round.Tournament && !state.Rules.StopWatch =>
                (Say(round.WinLabel, round.WinnerName), Say("#Winpanel_TournamentMVPs", round.WinnerName)),
            SceneTeams.Blu or SceneTeams.Red =>
                (Say(round.WinLabel, round.WinnerName, Find("#Winpanel_Team1")), Find(round.Winner == SceneTeams.Blu ? "#Winpanel_BlueMVPs" : "#Winpanel_RedMVPs") ?? string.Empty),
            SceneTeams.Unassigned => (Find("#Winpanel_Stalemate") ?? string.Empty, Find("#Winpanel_TopPlayers") ?? string.Empty),
            Invalid when round.Complete => (Find("#WinPanel_StopWatch_Watching_RoundFinal") ?? string.Empty, Find("#Winpanel_TopPlayers") ?? string.Empty),
            Invalid => (Say("#WinPanel_StopWatch_Round_Complete", round.Attackers), Find("#Winpanel_TopPlayers") ?? string.Empty),
            _ => (string.Empty, string.Empty),
        };

        SetDialogVariable("TopPlayersLabel", best);
        SetDialogVariable("WinningTeamLabel", round.Complete ? label : string.Empty);
        SetDialogVariable("AdvancingTeamLabel", round.Complete ? string.Empty : label);
    }

    /// <summary>`WinReasonLabel` (:298-422).</summary>
    private string Reason(HudState state, Round round)
    {
        string limit = round.CaptureLimit.ToString(CultureInfo.InvariantCulture);

        return round.Reason switch
        {
            AllPointsCaptured => Say(
                state.Rules is { GameType: Escort, MultipleTrains: true } && round.Remaining == 0 ? "#Winreason_PayloadRace" : "#Winreason_AllPointsCaptured", round.WinnerName),
            FlagCaptureLimit => Construct(One("#Winreason_FlagCaptureLimit"), round.WinnerName, limit),
            Scored => Construct(One("#Winreason_ScoreLimit"), round.WinnerName, limit),
            OpponentsDead => Say("#Winreason_OpponentsDead", round.WinnerName),
            DefendUntilTimeLimit => Say("#Winreason_DefendedUntilTimeLimit", round.WinnerName),
            Stalemate when !state.Rules.IsCompetitiveMode => Say("#Winreason_Stalemate"),
            TimeLimit => Say("#Winreason_TimeLimit", round.WinnerName),
            WinLimit => Say("#Winreason_WinLimit", round.WinnerName),
            WinDiffLimit => Say("#Winreason_WinDiffLimit", round.WinnerName),
            ReactorCaptured => Say("#Winreason_ReactorCaptured", round.WinnerName),
            CoresCollected => Say("#Winreason_CoresCollected", round.WinnerName),
            ReactorReturned => Say("#Winreason_ReactorReturned", round.WinnerName),
            PlayerDestructionPoints => Say("#Winreason_PlayerDestructionPoints", round.WinnerName),
            StopWatchWatchingRounds => Say("#Winreason_Stopwatch_Watching_Rounds", round.Attackers, round.Defenders),
            StopWatchWatchingFinalRound => Say("#Winreason_Stopwatch_SwitchSides", round.Defenders, round.Attackers),
            StopWatchPlayingRounds => Say("#Winreason_Stopwatch_Playing_Rounds", round.Attackers, round.Defenders),
            _ => string.Empty,
        };

        string? One(string token) => (round.CaptureLimit == 1 ? Find(token + "_One") : null) ?? Find(token);
    }

    /// <summary>What is left to take after a part of a round, or who took the last of it (:424-457).</summary>
    private string Details(HudGameEvent fired, Round round)
    {
        if (!round.Complete && round.Reason is not (Stalemate or StopWatchWatchingRounds or StopWatchWatchingFinalRound or StopWatchPlayingRounds))
        {
            return Say(
                round.Remaining == 1 ? "#Winpanel_CapturePointRemaining" : "#Winpanel_CapturePointsRemaining", round.Remaining.ToString(CultureInfo.InvariantCulture));
        }

        string cappers = round.Reason is AllPointsCaptured or FlagCaptureLimit ? fired.Event.GetString("cappers") : string.Empty;

        return cappers.Length == 0 ? string.Empty : Say("#Winpanel_WinningCapture", string.Join(", ", cappers.Select(capper => fired.PlayerName(capper))));
    }

    /// <summary>The score before the round, which counts up two seconds later (:459-485, :714).</summary>
    private void ShowScores(HudGameEvent fired, Round round)
    {
        (int blueBefore, int redBefore) = (fired.Event.GetInt("blue_score_prev"), fired.Event.GetInt("red_score_prev"));
        (_blueScore, _redScore) = (fired.Event.GetInt("blue_score"), fired.Event.GetInt("red_score"));

        _teamScores.SetDialogVariable("blueteamname", round.BlueName);
        _teamScores.SetDialogVariable("redteamname", round.RedName);

        if (round.Complete)
        {
            _teamScores.SetDialogVariable("blueteamscore", blueBefore);
            _teamScores.SetDialogVariable("redteamscore", redBefore);

            if ((_blueScore, _redScore) != (blueBefore, redBefore))
            {
                _scoresAt = fired.CurTime + 2f;
            }
        }

        _teamScores.Visible = round.Complete;
    }

    /// <inheritdoc/>
    protected override void OnThink()
    {
        base.OnThink();

        if (_scoresAt > 0f && HudViewport.Of(this) is { } viewport && viewport.State.CurTime > _scoresAt)
        {
            viewport.SoundEmitter?.Invoke("Hud.EndRoundScored");
            CountUp();
        }
    }

    /// <summary>
    /// A seek (D270): down where none is up, else as it was opened, and with the score counted up already where that is past, without the sound.
    /// </summary>
    /// <param name="fired">The event that opened the one that is up, or null.</param>
    /// <param name="state">The game state where the seek lands.</param>
    /// <remarks>
    /// The engine's `Reset` (:72) keeps the time the score is due, which there never goes back. *Interpolated*: the ConVars, the teams' names and roles
    /// and the rules are those of the landing, where playing has the event's.
    /// </remarks>
    public void Restore(HudGameEvent? fired, HudState state)
    {
        (_shows, _scoresAt) = (false, 0f);

        if (fired is null)
        {
            return;
        }

        HandleGameEvent(fired, state);

        if (_scoresAt > 0f && state.CurTime > _scoresAt)
        {
            CountUp();
        }
    }

    private void CountUp()
    {
        _teamScores.SetDialogVariable("blueteamscore", _blueScore);
        _teamScores.SetDialogVariable("redteamscore", _redScore);
        _scoresAt = 0f;
    }

    /// <summary>The three who scored most (:490-585); false where the file has no label for one.</summary>
    private bool ShowBest(HudGameEvent fired)
    {
        for (int place = 1; place <= 3; place++)
        {
            string slot = string.Create(CultureInfo.InvariantCulture, $"player_{place}"), row = string.Create(CultureInfo.InvariantCulture, $"Player{place}");
            int points = fired.Event.GetInt(slot + "_points");

            if (FindChildByName(row + "Avatar") is { } avatar)
            {
                avatar.Visible = points > 0;
            }

            if (!ShowPlayer(fired, row, fired.Event.GetInt(slot), points))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The longest kill streak (:587-658), whose missing labels keep nothing down (:600).</summary>
    private void ShowKillStreak(HudGameEvent fired)
    {
        int count = fired.Event.GetInt("killstreak_player_1_count");

        if (ShowPlayer(fired, "KillStreakPlayer1", fired.Event.GetInt("killstreak_player_1"), count) && count > 0 &&
            FindChildByName("KillStreakPlayer1Avatar") is { } avatar)
        {
            avatar.Visible = true;
        }
    }

    /// <summary>`g_aPlayerClassNames[ g_TF_PR->GetPlayerClass( iPlayerIndex ) ]`, as a label shows it.</summary>
    internal static string ClassOf(HudGameEvent fired, int player, Func<string, string?> find) =>
        find(TfTargetId.ClassNames[Math.Clamp(fired.Player(player)?.PlayerClass ?? 0, 0, TfTargetId.ClassNames.Length - 1)]) ?? string.Empty;

    private bool ShowPlayer(HudGameEvent fired, string row, int player, int score)
    {
        VguiLabel?[] labels = [.. ((string[])["Name", "Class", "Score"]).Select(part => FindChildByName(row + part) as VguiLabel)];

        if (labels.Contains(null))
        {
            return false;
        }

        string[] texts =
        [
            fired.PlayerName(player), ClassOf(fired, player, Find), score.ToString(CultureInfo.InvariantCulture),
        ];

        foreach ((VguiLabel label, string text) in labels.OfType<VguiLabel>().Zip(texts))
        {
            if (score > 0)
            {
                label.FgColor = TfHudVoiceStatus.TeamColor(fired.Team(player));
                label.SetText(text, null);
            }

            label.Visible = score > 0;
        }

        return true;
    }

    /// <summary>`UpdateTeamInfo` (:671): with premade parties their leaders stand in the names' places.</summary>
    private void ShowTeams(HudState state)
    {
        foreach ((string part, bool visible) in ((string, bool)[])
            [("LeaderAvatar", state.Rules.HasPremadeParties), ("LeaderAvatarBG", state.Rules.HasPremadeParties), ("TeamLabel", !state.Rules.HasPremadeParties)])
        {
            foreach (string team in (string[])["Red", "Blue"])
            {
                if (_teamScores.FindChildByName(team + part) is { } child)
                {
                    child.Visible = visible;
                }
            }
        }
    }

    private string Say(string token, params string?[] words) => Construct(Find(token), words);

    private static string Construct(string? format, params string?[] words) => VguiLocalize.ConstructString(format, Chars, words);

    private string? Find(string token) => HudViewport.Of(this)?.Context?.Localize?.Invoke(token.TrimStart('#'));

    /// <summary>What the event says of the round, as a stopwatch makes of it (:133-223).</summary>
    private readonly record struct Round(int Winner, int Reason, bool Complete, int Remaining, int CaptureLimit, bool Tournament, string RedName, string BlueName, bool BlueAttacks)
    {
        public string WinnerName => Winner switch
        {
            SceneTeams.Blu => BlueName,
            SceneTeams.Red => RedName,
            _ => string.Empty,
        };

        public string Attackers => BlueAttacks ? BlueName : RedName;

        public string Defenders => BlueAttacks ? RedName : BlueName;

        /// <summary>The whole round won, a part of one defended to its end, or the attackers a step on (:206-223).</summary>
        public string WinLabel
        {
            get
            {
                string how = Reason == DefendUntilTimeLimit ? "Defends" : "Advances";

                return (Tournament ? "#Winpanel_TournamentTeam" : "#Winpanel_Team") + (Complete ? "Wins" : how);
            }
        }

        public static Round Of(HudGameEvent fired, HudState state, Func<string, string?> find)
        {
            SceneGameEvent told = fired.Event;
            bool complete = told.GetInt("round_complete") != 0, tournament = state.ConVars.GetBool("mp_tournament");
            (int winner, int reason) = (told.GetInt("winning_team"), told.GetInt("winreason"));

            if (tournament && state.Rules.StopWatch && state.RoundTimer(state.Rules.StopWatchTimer) is { } timer)
            {
                if (timer.CaptureWatch)
                {
                    (winner, reason) = (Invalid, complete ? StopWatchWatchingFinalRound : StopWatchWatchingRounds);
                }
                else if (!state.Rules.StopWatchWinner && !complete)
                {
                    (winner, reason) = (Invalid, StopWatchPlayingRounds);
                }
            }

            // "we want to suppress the winreason for sd_doomsday_event and plr_hightower_event".
            if (state.Rules is { HalloweenScenario: Hightower } or { HalloweenScenario: Doomsday, ActiveMinigame: true })
            {
                reason = 0;
            }

            return new Round(
                winner, reason, complete, told.GetInt("rounds_remaining"), told.GetInt("flagcaplimit"), tournament, TfTeamNames.Localized(SceneTeams.Red, state, find),
                TfTeamNames.Localized(SceneTeams.Blu, state, find),
                (state.Teams ?? []).Any(static team => team is { TeamNumber: SceneTeams.Blu, Role: AttackersRole }));
        }
    }
}
