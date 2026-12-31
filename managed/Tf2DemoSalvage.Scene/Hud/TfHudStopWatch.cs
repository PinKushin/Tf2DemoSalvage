using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudStopWatch` (tf_hud_tournament.cpp:1320-1580): in a tournament on a map with attackers and defenders, the time or the score to beat, B1309.</summary>
public sealed class TfHudStopWatch : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`STOPWATCH_RUNNING` and `STOPWATCH_OVERTIME` (tf_gamerules.h:140-145); 0 is that no time is set.</summary>
    private const int Running = 1, Overtime = 2;

    /// <summary>`TEAM_ROLE_DEFENDERS` and `TEAM_ROLE_ATTACKERS` (tf_shareddefs.h:75).</summary>
    private const int Defenders = 1, Attackers = 2;

    private readonly TfExLabel _label, _score, _points, _description;
    private readonly VguiImagePanel _image;
    private bool _shouldBeVisible, _useMatchHud;

    /// <summary>`CHudStopWatch( pElementName )` (:1320).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudStopWatch(HudViewport viewport)
        : base(viewport, "HudStopWatch")
    {
        viewport?.AddTickSignal(this, 100);
        TimePanel = new TfHudTimeStatus(this, "ObjectiveStatusTimePanel");
        _label = new TfExLabel(this, "StopWatchLabel");
        _score = new TfExLabel(this, "StopWatchScoreToBeat");
        _points = new TfExLabel(this, "StopWatchPointsLabel");
        _image = new VguiImagePanel(this, "StopWatchImageCaptureTime");
        _description = new TfExLabel(this, "StopWatchDescriptionLabel");
    }

    /// <summary>`m_pTimePanel`.</summary>
    public TfHudTimeStatus TimePanel { get; }

    /// <inheritdoc/>
    public override string ClassName => "CHudStopWatch";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (:1343).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => _shouldBeVisible && HudVisibility.ShouldDraw(state, this);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        TimePanel.UseMatchHud = _useMatchHud;
        LoadControlSettings("resource/UI/HudStopWatch.res", context, _useMatchHud ? ["if_comp"] : null);
        base.ApplySchemeSettings(context);
    }

    /// <summary>The teams by what they do, null for a side nobody has.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Who attacks and who defends.</returns>
    internal static (SceneTeam? Attacks, SceneTeam? Defends) Sides(HudState state)
    {
        SceneTeam? attacker = null, defender = null;

        foreach (SceneTeam team in state.Teams ?? [])
        {
            if (team is { TeamNumber: SceneTeams.Red or SceneTeams.Blu, Role: Attackers })
            {
                attacker = team;
            }
            else if (team is { TeamNumber: SceneTeams.Red or SceneTeams.Blu, Role: Defenders })
            {
                defender = team;
            }
        }

        return (attacker, defender);
    }

    /// <summary>`OnTick` (:1399).</summary>
    public void OnTick()
    {
        if (HudViewport.Of(this) is not { State: HudState state } || !(state.HasLocalPlayer || state.IsHltv))
        {
            return;
        }

        SceneGameRules rules = state.Rules;
        bool tournament = state.ConVars.GetBool("mp_tournament");
        _shouldBeVisible = (tournament || rules.IsCompetitiveMode) && !(tournament && rules.WaitingForPlayers) && rules.StopWatch &&
            state.ObserverMode != ObserverModes.FreezeCam && state.RoundState != HudState.RoundStateGameOver;

        if (!_shouldBeVisible)
        {
            return;
        }

        // `ApplySchemeSettings` asks the ConVar itself; ours has it from the first tick on.
        if (TfHudMatchStatus.ShouldUseMatchHud(state) != _useMatchHud)
        {
            _useMatchHud = !_useMatchHud;
            InvalidateLayout(reloadScheme: true);
        }

        TimePanel.SetTimerIndex(rules.StopWatchTimer);
        (SceneTeam? attacker, SceneTeam? defender) = Sides(state);

        // Three bits hold eight states and TF2 has three (:1453-1532); at another it leaves all as it is.
        if (attacker is not { } attacks || defender is not { } defends || rules.StopWatchState is < 0 or > Overtime)
        {
            return;
        }

        SceneRoundTimer? timer = state.RoundTimer(rules.StopWatchTimer);
        bool running = rules.StopWatchState == Running, timed = running && timer is { CaptureWatch: false };
        TimePanel.Visible = _score.Visible = _points.Visible = running;
        _label.Visible = !running;
        _description.Visible = timed;
        FindChildByName("HudStopWatchDescriptionBG")?.Visible = timed;

        switch (rules.StopWatchState)
        {
            case Running:
                _image.SetImage("../hud/ico_time_10");
                Run(state, timer, attacks, defends);
                break;
            case Overtime:
                _image.SetImage("../hud/ico_time_60");
                Overrun(state, attacks, defends);
                break;
            default:
                _image.SetImage("../hud/ico_time_none");
                SetDialogVariable("stopwatchlabel", Find("Tournament_StopWatchNoCap"));
                break;
        }
    }

    /// <summary>What of the score is left to beat, and until when (:1466-1530).</summary>
    private void Run(HudState state, SceneRoundTimer? timer, SceneTeam attacks, SceneTeam defends)
    {
        int points = timer switch
        {
            null => 0,
            { CaptureWatch: true } => attacks.Score,
            _ => defends.Score - attacks.Score,
        };

        SetDialogVariable("pointslabel", Points(points));
        SetDialogVariable("scoretobeat", points.ToString(CultureInfo.InvariantCulture));
        SetDialogVariable("descriptionlabel", VguiLocalize.ConstructString(
            Find(state.Team == attacks.TeamNumber ? "Tournament_StopWatch_TimeVictory" : "Tournament_StopWatch_TimeVictoryDefender"), 128,
            TfTeamNames.Localized(defends.TeamNumber, state, Find)));
    }

    /// <summary>The time is up, and so many points win it still (:1532-1567). The number is hexadecimal, `L"%x"` (:1551).</summary>
    private void Overrun(HudState state, SceneTeam attacks, SceneTeam defends)
    {
        SetDialogVariable("descriptionlabel", Find("Tournament_StopWatch_CapVictory"));
        int points = defends.Score - attacks.Score + 1;
        string whose = "Spectator";

        if (state.Team == attacks.TeamNumber)
        {
            whose = "Attacker";
        }
        else if (state.Team == defends.TeamNumber)
        {
            whose = "Defender";
        }

        SetDialogVariable("stopwatchlabel", VguiLocalize.ConstructString(
            Find($"Tournament_StopWatchPointCapture{whose}"), 128, points.ToString("x", CultureInfo.InvariantCulture), Points(points)));
    }

    private string Points(int points) => Find(points == 1 ? "Tournament_StopWatch_Point" : "Tournament_StopWatch_Points");

    private string Find(string token) => HudViewport.Of(this)?.Context?.Localize?.Invoke(token.TrimStart('#')) ?? string.Empty;
}
