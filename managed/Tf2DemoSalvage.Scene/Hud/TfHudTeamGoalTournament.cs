using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>When `CHudTeamGoalTournament` may be up (tf_hud_teamgoal_tournament.cpp:100-122, :543-575): from a second after a round's start, for fifteen. The host carries it, for that is longer than the HUD's reach.</summary>
/// <param name="ShowAt">`m_flShowAt`; null for its -1.</param>
public readonly record struct StopWatchGoalClock(float? ShowAt)
{
    /// <summary>For how long it stands (:571).</summary>
    private const float Seconds = 15f;

    private const string Starts = "teamplay_round_start", Ready = "tournament_stateupdate";

    /// <summary>What it listens for (:55-57), less `competitive_state_changed`, which has it laid out again: ours is as the ConVar changes.</summary>
    public static IReadOnlySet<string> ListensFor { get; } = new HashSet<string>([Starts, Ready], StringComparer.Ordinal);

    /// <summary>`FireGameEvent` (:100).</summary>
    /// <param name="name">The event, one of <see cref="ListensFor"/>.</param>
    /// <param name="curTime">The clock at it.</param>
    /// <param name="state">The game state.</param>
    /// <returns>The clock after it.</returns>
    public StopWatchGoalClock Hear(string name, float curTime, HudState state)
    {
        if (name == Ready)
        {
            return default;
        }

        // Once both have scored there is nothing new to tell (:118).
        return InStopWatch(state) && TfHudStopWatch.Sides(state) is ({ } attacks, { } defends) && (attacks.Score == 0 || defends.Score == 0)
            ? new StopWatchGoalClock(curTime + 1f)
            : this;
    }

    /// <summary>`ShouldDraw`'s own of it (:543-575), a frame.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>The clock after it.</returns>
    public StopWatchGoalClock Step(HudState state) =>
        !InStopWatch(state)
        || (state.RoundState != HudState.RoundStatePreround && !state.Rules.Setup)
        || state.RoundTimer(state.Rules.StopWatchTimer) is { CaptureWatch: true }
        || state.CurTime - ShowAt > Seconds
            ? default
            : this;

    /// <summary>Whether it is time (:565).</summary>
    /// <param name="curTime">The clock.</param>
    /// <returns>Whether it may be up.</returns>
    public bool IsUp(float curTime) => ShowAt <= curTime;

    private static bool InStopWatch(HudState state) => state.Rules.Present && state.ConVars.GetBool("mp_tournament") && state.Rules.StopWatch;
}

/// <summary>`CHudTeamGoalTournament` (tf_hud_teamgoal_tournament.cpp): as a stopwatch match changes sides, what the recorder's team has to beat, B1309.</summary>
/// <remarks>`F1` closes it (:80-95), which is the recorder's own key and not in a demo.</remarks>
public sealed class TfHudTeamGoalTournament : VguiEditablePanel, IHudElement
{
    /// <summary>`STOPWATCH_COLOR_NORMAL` and `STOPWATCH_COLOR_SUB` (:192), marks in the text.</summary>
    private const char Normal = '\x01', Highlighted = '\x03';

    private readonly TfHudTeamSwitch _teamSwitch;
    private StopWatchGoalClock _clock;
    private bool _said, _useMatchHud;

    /// <summary>`CHudTeamGoalTournament( pElementName )` (:36).</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="teamSwitch">The one whose place it is.</param>
    public TfHudTeamGoalTournament(HudViewport viewport, TfHudTeamSwitch teamSwitch)
        : base(viewport, "HudTeamGoalTournament") => _teamSwitch = teamSwitch;

    /// <inheritdoc/>
    public override string ClassName => "CHudTeamGoalTournament";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global", "commentary"];

    /// <summary>A seek: as the playthrough has it.</summary>
    /// <param name="clock">What the host carries.</param>
    public void Restore(StopWatchGoalClock clock) => (_clock, _said) = (clock, false);

    /// <summary>`FireGameEvent` (:100).</summary>
    /// <param name="fired">The event.</param>
    /// <param name="state">The game state at it.</param>
    public void HandleGameEvent(SceneGameEvent fired, HudState state)
    {
        ArgumentNullException.ThrowIfNull(fired);
        _clock = _clock.Hear(fired.Name, state.CurTime, state);
    }

    /// <summary>`ShouldDraw` (:543), and `SetVisible` (:199), which writes its words as it comes up.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state)
    {
        // `ApplySchemeSettings` asks the ConVar itself; ours has it from the first frame on.
        if (TfHudMatchStatus.ShouldUseMatchHud(state) != _useMatchHud)
        {
            _useMatchHud = !_useMatchHud;
            InvalidateLayout(reloadScheme: true);
        }

        _clock = _clock.Step(state);

        if (!_clock.IsUp(state.CurTime) || !state.HasLocalPlayer || !state.Alive || state.Team < SceneTeams.Red
            || !HudVisibility.ShouldDraw(state, this) || _teamSwitch.ShouldDraw(state))
        {
            _said = false;
            return false;
        }

        if (!_said)
        {
            _said = true;
            SetupStopWatchLabel(state);
        }

        return true;
    }

    /// <inheritdoc/>
    /// <remarks>`ApplySchemeSettings` (:133).</remarks>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudTeamGoalTournament.res", context, _useMatchHud ? ["if_comp"] : null);
        base.ApplySchemeSettings(context);
        _said = false;
    }

    /// <summary>`SetupStopWatchLabel` (:298).</summary>
    private void SetupStopWatchLabel(HudState state)
    {
        if (state.Objectives is not { } objectives || TfHudStopWatch.Sides(state) is not ({ } attacks, { } defends)
            || state.RoundTimer(state.Rules.StopWatchTimer) is not { } timer)
        {
            return;
        }

        VguiEditablePanel? goal = FindChildByName("HudStopWatchObjective") as VguiEditablePanel;
        goal?.Visible = !timer.CaptureWatch;
        FindChildByName("HudStopWatchObjectiveArrow")?.Visible = !timer.CaptureWatch;

        if (timer.CaptureWatch)
        {
            return;
        }

        string attackers = TfTeamNames.Localized(attacks.TeamNumber, state, Find), defenders = TfTeamNames.Localized(defends.TeamNumber, state, Find);
        int points = defends.Score;
        bool all = points > 0 && points == objectives.Points.Count, more = points > 0 && !all;
        string scored = Points(points);

        Say(goal, "HudStopWatchObjectiveText1", VguiLocalize.ConstructString(
            Find(GoalText(points, all)), 256, points > 0 ? [defenders, scored, Time(timer.TimeRemainingAt(state.CurTime)), attackers, scored] : [defenders, attackers]));
        Say(goal, "HudStopWatchObjectiveText2", more
            ? VguiLocalize.ConstructString(Find("Tournament_StopWatch_GoalTextPointsAndTime2"), 256, attackers, defenders, attackers, Points(points + 1))
            : string.Empty);

        foreach ((string part, bool visible) in (ReadOnlySpan<(string, bool)>)
            [
                ("HudStopWatchObjectiveText1", true), ("HudStopWatchObjectiveText2", more), ("HudStopWatchObjectiveBG", more),
                ("HudStopWatchObjectiveBGSmall", !more), ("HudStopWatchObjectiveShadedBar", more),
            ])
        {
            goal?.FindChildByName(part)?.Visible = visible;
        }

        string label = string.Empty;

        if (state.Team == defends.TeamNumber)
        {
            label = VguiLocalize.ConstructString(Find("Tournament_StopWatch_LabelDefender"), 256, attackers);
        }
        else if (state.Team == attacks.TeamNumber)
        {
            label = VguiLocalize.ConstructString(Find(points > 0 ? "Tournament_StopWatch_TimeVictory" : "Tournament_StopWatch_AttackerScore"), 256, defenders);
        }

        goal?.SetDialogVariable("objectivelabel", label);
    }

    private static string GoalText(int points, bool all)
    {
        if (points <= 0)
        {
            return "Tournament_StopWatch_GoalTextPoints";
        }

        return all ? "Tournament_StopWatch_GoalTextPointsAndTimeAndClose" : "Tournament_StopWatch_GoalTextPointsAndTime";
    }

    /// <summary>`PrepareStopWatchString` (:214): the text in the colors its marks ask for.</summary>
    private void Say(VguiEditablePanel? goal, string name, string text)
    {
        if (goal?.FindChildByName(name) is not TfExRichText rich)
        {
            return;
        }

        rich.SetText(string.Empty);
        VguiScheme? scheme = HudViewport.Of(this)?.Context?.Scheme;
        (byte, byte, byte, byte) color = (235, 226, 202, 255);
        int from = 0;

        for (int at = 0; at <= text.Length; at++)
        {
            if (at < text.Length && text[at] is not (Normal or Highlighted))
            {
                continue;
            }

            if (at > from)
            {
                rich.InsertColorChange(color);
                rich.InsertString(text[from..at]);
            }

            if (at < text.Length)
            {
                (byte red, byte green, byte blue, _) = scheme?.GetColor(text[at] == Normal ? "TanLight" : "GoalOrange", (0, 0, 0, 0)) ?? default;
                color = (red, green, blue, 255);
                from = at + 1;
            }
        }
    }

    /// <summary>The time the other team took (:381-395).</summary>
    private string Time(float remaining)
    {
        int minutes = (int)(remaining / 60f);
        string seconds = Counted((int)remaining % 60, "Tournament_WinConditionsSecond");

        return minutes > 0 ? $"{Counted(minutes, "Tournament_WinConditionsMinute")} {seconds}" : seconds;
    }

    private string Points(int points) => Counted(points, "Tournament_StopWatch_Point");

    /// <summary>A number and its word, whose plural has an "s" more in the name too.</summary>
    private string Counted(int count, string token) => string.Create(CultureInfo.InvariantCulture, $"{count} {Find(count == 1 ? token : token + "s")}");

    private string Find(string token) => HudViewport.Of(this)?.Context?.Localize?.Invoke(token.TrimStart('#')) ?? string.Empty;
}
