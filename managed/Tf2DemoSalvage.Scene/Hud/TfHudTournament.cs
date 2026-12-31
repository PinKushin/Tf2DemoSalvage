using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// `CHudTournament` (tf_hud_tournament.cpp:71-1017): before a match in tournament mode, both teams with who is ready, what wins the match, and the
/// countdown; under `mp_tournament_readymode` a card for each player with his mark (B1309).
/// </summary>
/// <remarks>
/// *Not here*: the matchmaking lobby's players who have not come yet, of whom a demo says nothing, and the Steam Controller's hint. `F4`, which it
/// names, is the player's own to press (`CHudTournamentSetup`); a demo has no use for that box.
/// </remarks>
public sealed class TfHudTournament : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`TOURNAMENT_NOCANCEL_TIME` (tf_shareddefs.h).</summary>
    private const int NoCancelTime = 10;

    /// <summary>`restart_timer_time`, made here as <see cref="SecondsToStart"/> changes.</summary>
    public const string StartTimer = "restart_timer_time";

    /// <summary>`localplayer_respawn`, which the client makes too.</summary>
    public const string Respawn = "localplayer_respawn";

    private const string Victory = "competitive_victory";

    private static readonly string[] LayoutVariables =
    [
        "team1_player_base_offset_x", "team1_player_base_x", "team1_player_base_y", "team2_player_base_x", "team2_player_base_offset_x",
        "team2_player_base_y", "team1_player_delta_x", "team1_player_delta_y", "team2_player_delta_x", "team2_player_delta_y",
        "teams_player_delta_x_comp",
    ];

    private readonly List<TfPlayerPanel> _players = [];
    private readonly VguiImagePanel _modeImage;
    private readonly TfExLabel _conditions;
    private KeyValuesTree? _playerPanelKvs;
    private (bool Red, bool Blue) _teamReady;
    private bool _reapplyPlayerPanelKvs, _shouldBeVisible, _readyStatusMode, _competitiveMode, _readyTextBlinking, _countdownVisible, _shown, _sought;

    /// <summary>`CHudTournament( pElementName )` (:71).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudTournament(HudViewport viewport)
        : base(viewport, "HudTournament")
    {
        viewport?.AddTickSignal(this, 50);
        _ = new VguiScalableImagePanel(this, "CountdownBG");
        _ = new TfExLabel(this, "CountdownLabel");
        _ = new TfExLabel(this, "CountdownLabelShadow");
        _modeImage = new VguiImagePanel(this, "ModeImage");
        _ = new VguiScalableImagePanel(this, "HudTournamentBG");
        _conditions = new TfExLabel(this, "TournamentConditionLabel");

        // `CPanelAnimationVarAliasType( int, …, "proportional_int" )` (tf_hud_tournament.h:85-95).
        foreach (string variable in LayoutVariables)
        {
            DeclareAnimationVar(variable, VguiPanelVarType.ProportionalInt, "0");
        }
    }

    /// <summary>What it listens for (:121-125) of what a demo has; of `tournament_stateupdate` it writes the chat's line, which is <see cref="TfHudChat"/>'s here.</summary>
    public static IReadOnlySet<string> ListensFor { get; } = new HashSet<string>([Victory], StringComparer.Ordinal);

    /// <summary>`m_PlayerPanels`.</summary>
    public IReadOnlyList<TfPlayerPanel> Players => _players;

    /// <inheritdoc/>
    public override string ClassName => "CHudTournament";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (tf_hud_tournament.h:42), which asks no hidden bits, and `SetVisible`, which shows it in the pre-match alone (:675).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state)
    {
        bool shown = _shouldBeVisible && IsInPreMatch(state);

        if (shown && !_shown && _readyStatusMode && _readyTextBlinking)
        {
            HudViewport.Of(this)?.Animations?.StartAnimationSequence("HudReadyPulse");
        }

        _shown = shown;
        return shown;
    }

    /// <summary>`IsInPreMatch()` (teamplayroundbased_gamerules.h:216).</summary>
    private static bool IsInPreMatch(HudState state) => state.ConVars.GetBool("mp_tournament") && state.Rules.WaitingForPlayers;

    /// <summary>Whether `OnTick` prepares the panel (:577-582), seen or not.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether a match is waited for.</returns>
    public static bool Prepares(HudState state) => IsInPreMatch(state) && state.RoundState != HudState.RoundStateGameOver;

    /// <summary>`CTFGameRules::UsePlayerReadyStatusMode` (tf_gamerules.cpp:2823).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether each player says for himself that he is ready.</returns>
    public static bool UsesPlayerReadyStatus(HudState state) =>
        state.Rules.MannVsMachine || state.Rules.IsCompetitiveMode || (state.ConVars.GetBool("mp_tournament") && state.ConVars.GetBool("mp_tournament_readymode"));

    /// <summary>`CMatchGroupDescription::BUsesAutoReady()`: casual's alone (tf_match_description_casual.cpp:41).</summary>
    private static bool UsesAutoReady(HudState state) =>
        TfMatchGroupDescription.For(state.Rules.MatchGroup)?.MatchType == TfMatchGroupDescription.MatchTypeCasual;

    /// <inheritdoc/>
    /// <remarks>`ApplySettings` (:733): the players' block kept for every card.</remarks>
    public override void ApplySettings(KeyValuesTree block, VguiContext context)
    {
        ArgumentNullException.ThrowIfNull(block);

        base.ApplySettings(block, context);
        _playerPanelKvs = block.Find("playerpanels_kv") ?? _playerPanelKvs;
    }

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:698).</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        base.ApplySchemeSettings(context);
        _reapplyPlayerPanelKvs = true;

        string? condition = null;

        if (HudViewport.Of(this)?.State.Rules.MannVsMachine == true)
        {
            condition = "if_mvm";
        }
        else if (_competitiveMode)
        {
            condition = "if_competitive";
        }
        else if (_readyStatusMode)
        {
            condition = "if_readymode";
        }

        LoadControlSettings("resource/UI/HudTournament.res", context, condition is null ? null : [condition]);
    }

    /// <inheritdoc/>
    /// <remarks>`PerformLayout` (:752).</remarks>
    protected override void PerformLayout()
    {
        base.PerformLayout();

        if (HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        if (_reapplyPlayerPanelKvs)
        {
            _reapplyPlayerPanelKvs = false;

            if (_playerPanelKvs is { } settings && viewport.Context is { } context)
            {
                foreach (TfPlayerPanel panel in _players)
                {
                    panel.ApplySettings(settings, context);
                    panel.InvalidateLayout(reloadScheme: true);
                }
            }
        }

        bool conditions = !_competitiveMode && !viewport.State.Rules.MannVsMachine;
        _conditions.Visible = conditions;
        FindChildByName("HudTournamentBG")?.Visible = conditions;
        UpdatePlayers(viewport.State);
    }

    /// <summary>`OnTick` (:567).</summary>
    public void OnTick()
    {
        if (HudViewport.Of(this) is not { State: HudState state } viewport || !(state.HasLocalPlayer || state.IsHltv))
        {
            return;
        }

        if (state.ConVars.GetBool("mp_tournament"))
        {
            _shouldBeVisible = Prepares(state);

            if (_shouldBeVisible)
            {
                Prepare(viewport, state);

                // `IsAlive()`: a spectator is not (`StartObserverMode`, player.cpp:2305), nor is SourceTV's own client, so its demos have no panel.
                _shouldBeVisible = state.Rules.GameType == SceneGameRules.GameTypeArena || state.Alive;
            }

            // Once looked at in the match's own mode, what it is like has been settled.
            _sought &= _readyStatusMode != UsesPlayerReadyStatus(state) || _competitiveMode != state.Rules.IsCompetitiveMode;

            if (UsesPlayerReadyStatus(state) != _readyStatusMode)
            {
                _readyStatusMode = !_readyStatusMode;
                InvalidateLayout(reloadScheme: true);
            }

            if (state.Rules.IsCompetitiveMode != _competitiveMode)
            {
                _competitiveMode = !_competitiveMode;
                InvalidateLayout(reloadScheme: true);
            }
        }
        else
        {
            _shouldBeVisible = false;
        }

        if (!_readyStatusMode)
        {
            return;
        }

        if (!UsesAutoReady(state))
        {
            RecalculatePlayers(viewport, state);
            bool ready = state.Rules.IsPlayerReady(state.LocalIndex);

            if (ready == _readyTextBlinking)
            {
                _readyTextBlinking = !ready;
                viewport.Animations?.StartAnimationSequence(ready ? "HudReadyPulseEnd" : "HudReadyPulse");
            }
        }

        _shouldBeVisible &= !ScoreboardVisible;
    }

    /// <summary>`m_pScoreboard->IsVisible()` (:654).</summary>
    public bool ScoreboardVisible { get; set; }

    private string Find(string token) => HudViewport.Of(this)?.Context?.Localize?.Invoke(token) ?? string.Empty;

    /// <summary>`PreparePanel` (:259).</summary>
    private void Prepare(HudViewport viewport, HudState state)
    {
        SceneGameRules rules = state.Rules;
        bool autoReady = UsesAutoReady(state);
        bool countdown = false;

        if (!autoReady && (rules.AwaitingReadyRestart || rules.RestartRoundTime < 0f))
        {
            string instructions = "Tournament_Instructions";

            if (_readyStatusMode)
            {
                instructions = rules.HaveMinPlayersToEnableReady ? "Tournament_Instructions_Ready" : "Tournament_Instructions_Waiting";
            }

            SetDialogVariable("readylabel", Find(instructions));
            SetDialogVariable("tournamentstatelabel", Find(_readyStatusMode ? "Tournament_WaitingForTeam" : "Tournament_WaitingForTeams"));
            ShowPlayers(_readyStatusMode);
            _modeImage.Visible = _readyStatusMode && _competitiveMode;
        }
        else
        {
            int seconds = (int)MathF.Ceiling(rules.RestartRoundTime - state.CurTime);
            string format = (_readyStatusMode, seconds) switch
            {
                (true, _) => "Tournament_CountDownTime",
                (_, 1) => "Tournament_Countdown_Sec",
                _ => "Tournament_Countdown",
            };

            SetDialogVariable("tournamentstatelabel", VguiLocalize.ConstructString(Find(format), 64, seconds.ToString(CultureInfo.InvariantCulture)));

            if (autoReady)
            {
                _modeImage.Visible = false;
                ShowPlayers(false);
            }

            SetDialogVariable("readylabel", !autoReady && seconds > NoCancelTime && _readyStatusMode ? Find("Tournament_Instructions_Ready") : string.Empty);
            countdown = _readyStatusMode && seconds >= 0;
        }

        FindChildByName("TournamentReadyHintIcon")?.Visible = false;

        if (countdown != _countdownVisible)
        {
            _countdownVisible = countdown;
            string shown = _competitiveMode ? "HudTournament_ShowTimerCompetitive" : "HudTournament_ShowTimerDefault";
            viewport.Animations?.StartAnimationSequence(this, countdown ? shown : "HudTournament_HideTimer", canBeCancelled: false);

            // A skip into a first competitive round's last seconds: the numbers had moved down before (D270).
            if (countdown && _sought && FirstCompetitiveRound(state) && rules.RestartRoundTime - state.CurTime <= NoCancelTime)
            {
                MoveTimerDown(viewport);
            }
        }

        (bool red, bool blue) = (rules.TeamReady.Red, rules.TeamReady.Blue);
        SetDialogVariable("bluenamelabel", TfTeamNames.Localized(SceneTeams.Blu, state, Find));
        SetDialogVariable("rednamelabel", TfTeamNames.Localized(SceneTeams.Red, state, Find));
        SetDialogVariable("bluestate", Find(blue ? "Tournament_TeamReady" : "Tournament_TeamNotReady"));
        SetDialogVariable("redstate", Find(red ? "Tournament_TeamReady" : "Tournament_TeamNotReady"));

        if (_teamReady != (red, blue))
        {
            _teamReady = (red, blue);
            viewport.SoundEmitter?.Invoke("Hud.Hint");
        }

        SetDialogVariable("winconditions", WinConditions(state));
    }

    /// <summary>What ends the match (:435-485): the time, the wins and the rounds the server asks for.</summary>
    private string WinConditions(HudState state)
    {
        List<string> parts = [];

        foreach ((string conVar, string one, string many) in (ReadOnlySpan<(string, string, string)>)
            [
                ("mp_timelimit", "Tournament_WinConditionsMinute", "Tournament_WinConditionsMinutes"),
                ("mp_winlimit", "Tournament_WinConditionsWin", "Tournament_WinConditionsWins"),
                ("mp_maxrounds", "Tournament_WinConditionsRound", "Tournament_WinConditionsRounds"),
            ])
        {
            int limit = state.ConVars.GetInt(conVar);

            if (limit > 0)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{limit} {Find(limit == 1 ? one : many)}"));
            }
        }

        // A round limit below 0 is one, and has no words (:438).
        return Find("Tournament_WinConditions") +
            (parts.Count > 0 || state.ConVars.GetInt("mp_maxrounds") != 0 ? string.Join(", ", parts) : Find("Tournament_WinConditionsNone"));
    }

    /// <summary>`FireGameEvent` (:493), but for the chat's line.</summary>
    /// <param name="fired">The event.</param>
    /// <param name="state">The game state at it.</param>
    public void HandleGameEvent(SceneGameEvent fired, HudState state)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (HudViewport.Of(this) is not { } viewport)
        {
            return;
        }

        if (fired.Name == Victory)
        {
            viewport.Animations?.StartAnimationSequence(this, "HudTournament_DoorsCloseEndRound", canBeCancelled: false);
        }
        else if (fired.Name == StartTimer)
        {
            int seconds = fired.GetInt("time");

            if ((state.HasLocalPlayer || state.IsHltv) && SoundAt(seconds, state) is { } sound)
            {
                viewport.SoundEmitter?.Invoke(sound);
            }

            if (seconds == 10 && FirstCompetitiveRound(state))
            {
                MoveTimerDown(viewport);
            }
        }
        else if (fired.Name == Respawn && _readyStatusMode && _readyTextBlinking)
        {
            viewport.Animations?.StartAnimationSequence("HudReadyPulse");
        }
    }

    private bool FirstCompetitiveRound(HudState state) => _competitiveMode && state.Rules.RoundsPlayed == 0;

    private void MoveTimerDown(HudViewport viewport) =>
        viewport.Animations?.StartAnimationSequence(this, "HudTournament_MoveTimerDown", canBeCancelled: false);

    /// <summary>
    /// `CTeamplayRoundBasedRules::Update` (teamplayroundbased_gamerules.cpp:3530), a frame: the whole seconds to the match, or to a competitive round, whose
    /// change is `restart_timer_time`, an event the client makes and no demo has.
    /// </summary>
    /// <param name="state">The game state.</param>
    /// <returns>The seconds, 0 for none.</returns>
    public static int SecondsToStart(HudState state)
    {
        float left = Math.Max(state.Rules.RestartRoundTime - state.CurTime, 0f);
        left = left > 0f ? left : Math.Max(state.Rules.CountdownTime - state.CurTime, 0f);
        return state.Rules.Present ? (int)MathF.Ceiling(left) : 0;
    }

    /// <summary>`PlaySounds` (:136-254): the announcer's seconds before a match, and Mann vs. Machine's music.</summary>
    /// <param name="seconds">The seconds left.</param>
    /// <param name="state">The game state.</param>
    /// <returns>The sound, or null for none.</returns>
    internal static string? SoundAt(int seconds, HudState state) => state.Rules.MannVsMachine && seconds is 9 or 10
        ? WaveSoundAt(seconds, state)
        : MatchSoundAt(seconds, state.Rules.IsCompetitiveMode);

    private static string? MatchSoundAt(int seconds, bool competitive) => seconds switch
    {
        60 or 30 => competitive ? string.Create(CultureInfo.InvariantCulture, $"Announcer.CompGame1Begins{seconds}Seconds") : null,
        10 => competitive ? "Announcer.CompGame1Begins10Seconds" : "Announcer.RoundBegins10Seconds",
        >= 1 and <= 5 => $"Announcer.{(competitive ? "CompGameBegins0" : "RoundBegins")}{seconds.ToString(CultureInfo.InvariantCulture)}Seconds",
        _ => null,
    };

    private static string? WaveSoundAt(int seconds, HudState state)
    {
        if (state.Wave is not { } wave)
        {
            return null;
        }

        if (seconds == 10)
        {
            // "Announcer.MVM_Manned_Up" is for who sits in such a lobby of the item server (:173), as nobody who plays a demo does.
            return (wave.Count >= wave.MaxCount, wave.Count <= 1) switch
            {
                (true, _) => "Announcer.MVM_Final_Wave_Start",
                (_, true) => "Announcer.MVM_First_Wave_Start",
                _ => "Announcer.MVM_Wave_Start",
            };
        }

        if (wave.Count == wave.MaxCount)
        {
            return "music.mvm_start_last_wave";
        }

        if (wave.Classes.Any(static robot => robot.Icon.Contains("tank", StringComparison.OrdinalIgnoreCase)))
        {
            return "music.mvm_start_tank_wave";
        }

        return wave.Count > wave.MaxCount / 2 ? "music.mvm_start_mid_wave" : "music.mvm_start_wave";
    }

    private void ShowPlayers(bool visible)
    {
        foreach (TfPlayerPanel panel in _players)
        {
            panel.Visible = visible;
        }
    }

    /// <summary>`RecalculatePlayerPanels` (:827), the lobby aside.</summary>
    private void RecalculatePlayers(HudViewport viewport, HudState state)
    {
        int localTeam = TfSpectatorGui.LocalTeam(state);
        int count = 0;

        foreach (SceneScoreboardPlayer player in (state.ScoreboardPlayers ?? []).OrderBy(static player => player.EntityIndex))
        {
            if (!player.Connected || player.Team is not (SceneTeams.Red or SceneTeams.Blu) ||
                (state.Rules.MannVsMachine && player.Team != localTeam && localTeam != SceneTeams.Spectator))
            {
                continue;
            }

            if (count == _players.Count)
            {
                TfPlayerPanel made = new(this, string.Create(CultureInfo.InvariantCulture, $"playerpanel{count}"));

                if (_playerPanelKvs is { } settings && viewport.Context is { } context)
                {
                    made.ApplySettings(settings, context);
                    made.InvalidateLayout(reloadScheme: true);
                }

                _players.Add(made);
            }

            _players[count++].SetPlayerIndex(player.EntityIndex, state);
        }

        for (int rest = count; rest < _players.Count; rest++)
        {
            _players[rest].SetPlayerIndex(0, state);
        }

        UpdatePlayers(state);
    }

    /// <summary>`UpdatePlayerPanels` (:905).</summary>
    private void UpdatePlayers(HudState state)
    {
        if (!(state.HasLocalPlayer || state.IsHltv))
        {
            return;
        }

        if (state.Rules.RestartRoundTime >= 0f && state.Rules.RestartRoundTime - state.CurTime <= NoCancelTime)
        {
            ShowPlayers(false);
            _modeImage.Visible = false;
            return;
        }

        bool needsLayout = false;

        foreach (TfPlayerPanel panel in _players)
        {
            needsLayout |= panel.Update(state);
        }

        if (!needsLayout)
        {
            return;
        }

        // His own team stands at the left, and blue always in a competitive match (:939-946).
        int localTeam = TfSpectatorGui.LocalTeam(state);
        int first = localTeam == SceneTeams.Red && !state.Rules.IsCompetitiveMode ? SceneTeams.Red : SceneTeams.Blu;
        int size = (state.ScoreboardPlayers ?? []).Count(player => player.Connected && player.Team == first);
        int center = (int)(Wide * 0.5);
        int offset = GetInt(_competitiveMode ? "teams_player_delta_x_comp" : "team2_player_delta_x");
        int gap = _competitiveMode ? (int)(30 * ((HudViewport.Of(this)?.Wide ?? 640) / 640.0)) : 0;
        int y = GetInt("team1_player_base_y") + GetInt("team1_player_delta_y");
        bool halves = _readyStatusMode && !state.Rules.MannVsMachine;
        int left = 0, right = 0;

        foreach (TfPlayerPanel panel in _players)
        {
            if (panel.PlayerIndex == 0)
            {
                continue;
            }

            int x = -gap;

            if (panel.Team == first)
            {
                x += (halves ? center - (size * offset) : (int)(center - (size * offset * 0.5))) + (left * offset);
                panel.SetSpecIndex(6 - left);
                left++;
            }
            else if (panel.Team == SceneTeams.Opposite(first))
            {
                x = center + (right * offset) + gap;
                panel.SetSpecIndex(7 + right);
                right++;
            }

            (panel.X, panel.Y) = (x, y);
        }
    }

    /// <summary>What a seek leaves behind: a panel begun afresh, whose next tick finds what is so then.</summary>
    /// <param name="teamReady">The readiness the playthrough has told of by now, whose next change is heard.</param>
    /// <param name="begins">Whether it is a demo's first tick, before which nothing moved.</param>
    public void SeekReset((bool Red, bool Blue) teamReady, bool begins)
    {
        (_shouldBeVisible, _readyTextBlinking, _countdownVisible, _shown, _sought) = (false, false, false, false, !begins);
        _teamReady = teamReady;
        FindChildByName("CountdownBG")?.Visible = false;
        FindChildByName("CountdownLabel")?.Visible = false;
        FindChildByName("CountdownLabelShadow")?.Visible = false;
    }
}
