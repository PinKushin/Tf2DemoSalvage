using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>When `CHudTeamGoal` is up (tf_hud_teamgoal.cpp:102-158): fifteen seconds from when it could first be, once a round. The host carries it, for a round is longer than the HUD's reach.</summary>
/// <param name="HideAt">`m_flHideAt`, 0 for none.</param>
/// <param name="Shows">`IsVisible()`.</param>
public readonly record struct TeamGoalClock(float HideAt, bool Shows)
{
    /// <summary>For how long it stands (:144).</summary>
    private const float Seconds = 15f;

    /// <summary>`ShouldDraw` (:102), a frame of it.</summary>
    /// <param name="state">The game state.</param>
    /// <param name="team">The local player's team.</param>
    /// <param name="alive">Whether he lives.</param>
    /// <param name="hidden">Whether `CHudElement::ShouldDraw` says no.</param>
    /// <param name="switching">Whether `CHudTeamSwitch` is up, whose place it is.</param>
    /// <returns>The clock after it.</returns>
    public TeamGoalClock Step(HudState state, int team, bool alive, bool hidden, bool switching)
    {
        // `ShouldShowTeamGoal` (tf_gamerules.cpp:18553), less `IsInItemTestingMode`, a developer's; `MATCH_TYPE_CASUAL` is the group 7 alone.
        bool could = state.Rules.Present
            && (state.RoundState is HudState.RoundStatePreround or HudState.RoundStateRunning || (state.Rules.Setup && !state.Rules.InTraining))
            && (!state.ConVars.GetBool("mp_tournament") || state.Rules.MatchGroup == Casual);

        if (HideAt != 0f && HideAt < state.CurTime)
        {
            return new TeamGoalClock(could ? HideAt : 0f, false);
        }

        if (!could || !alive || hidden || string.IsNullOrEmpty(state.Rules.GoalOf(team)))
        {
            return this with { Shows = false };
        }

        return new TeamGoalClock(Shows ? HideAt : state.CurTime + Seconds, !switching);
    }

    /// <summary>`k_eTFMatchGroup_Casual_12v12`.</summary>
    private const int Casual = 7;
}

/// <summary>`CHudTeamGoal` (tf_hud_teamgoal.cpp): what the recorder's team has to do, as a round begins, B1309.</summary>
/// <remarks>Not for one who has been on the map more than fifteen times (:135), by TF2's own count of the watcher, `media/viewed.res`, which only TF2 adds to.</remarks>
public sealed class TfHudTeamGoal : VguiEditablePanel, IHudElement
{
    /// <summary>Past so many it is shown no more (:135).</summary>
    private const int MostViews = 15;

    /// <summary>`pszTeamRoleIcons` and `pszTeamRoleSwitch` (:160-172), by `TEAM_ROLE_*`.</summary>
    private static readonly string[] Icons = ["../hud/hud_icon_capture", "../hud/hud_icon_defend", "../hud/hud_icon_attack"];

    /// <inheritdoc cref="Icons"/>
    internal static readonly string[] Switches = [" ", "#TF_teamswitch_defenders", "#TF_teamswitch_attackers"];

    private readonly TfHudTeamSwitch _teamSwitch;
    private TeamGoalClock _clock;
    private bool _said;
    private int _goalY;
    private (string? Map, int Count) _views;

    /// <summary>`CHudTeamGoal( pElementName )` (:57).</summary>
    /// <param name="viewport">The viewport.</param>
    /// <param name="teamSwitch">The one whose place it is.</param>
    public TfHudTeamGoal(HudViewport viewport, TfHudTeamSwitch teamSwitch)
        : base(viewport, "HudTeamGoal") => _teamSwitch = teamSwitch;

    /// <inheritdoc/>
    public override string ClassName => "CHudTeamGoal";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global", "commentary"];

    /// <summary>A seek: as the playthrough has it.</summary>
    /// <param name="clock">What the host carries.</param>
    public void Restore(TeamGoalClock clock) => (_clock, _said) = (clock, false);

    /// <summary>`ShouldDraw` (:102).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state)
    {
        _clock = _clock.Step(state, state.Team, state.Alive, !HudVisibility.ShouldDraw(state, this), _teamSwitch.ShouldDraw(state));

        if (!_clock.Shows || ViewsOf(state.LevelBaseName) > MostViews)
        {
            _said = false;
            return false;
        }

        if (!_said)
        {
            _said = true;
            SetupGoalPanel(state);
        }

        return true;
    }

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudTeamGoal.res", context);
        base.ApplySchemeSettings(context);
        _goalY = FindChildByName("GoalLabel")?.Y ?? 0;
        _said = false;
    }

    /// <summary>`SetupGoalPanel` (:177).</summary>
    private void SetupGoalPanel(HudState state)
    {
        VguiLabel? goal = FindChildByName("GoalLabel") as VguiLabel, turn = FindChildByName("SwitchLabel") as VguiLabel;
        Func<string, string?>? localize = HudViewport.Of(this)?.Context?.Localize;

        // `g_pVGuiLocalize->Find( pszGoal )`, which takes a token with its `#` or without, else the words as they are (:181-189, B1365).
        string? words = state.Rules.GoalOf(state.Team);
        goal?.SetText(words is null ? null : localize?.Invoke(words.TrimStart('#')) ?? words, null);
        bool turned = false;

        if (state.TeamStanding(state.Team) is { Role: >= 0 } team && team.Role < Icons.Length)
        {
            (FindChildByName("GoalImage") as TfImagePanel)?.SetImage(state.Rules.InTraining ? "../hud/hud_icon_training" : Icons[team.Role]);
            turned = !state.Rules.InTraining && state.Rules.SwitchedTeams;
            turn?.SetText(Switches[team.Role], localize);
        }

        if (turn is not null)
        {
            turn.Visible = turned;

            // With no word of a switch the goal stands where that would (:233).
            if (goal is not null)
            {
                goal.Y = turned ? _goalY : turn.Y;
            }
        }
    }

    /// <summary>`UTIL_GetMapKeyCount( "viewed" )` (cdll_util.cpp:1271).</summary>
    private int ViewsOf(string? map)
    {
        if (map is null || HudViewport.Of(this)?.Context?.Read is not { } read)
        {
            return 0;
        }

        if (map != _views.Map)
        {
            const string Path = "media/viewed.res";
            string? count = read(Path) is { } bytes ? KeyValuesTree.Load(bytes, Path, static _ => null).Find(map)?.Find("viewed")?.Value : null;
            _views = (map, PanelLayout.Atoi(count ?? "0"));
        }

        return _views.Count;
    }
}

/// <summary>`CHudTeamSwitch` (tf_hud_teamswitch.cpp): that the server has put the recorder on the other team to even them, for ten seconds, B1309.</summary>
public sealed class TfHudTeamSwitch : VguiEditablePanel, IHudElement
{
    /// <summary>The event it listens for (:75).</summary>
    public const string Tells = "teamplay_teambalanced_player";

    /// <summary>For how long it stands (:97).</summary>
    public const float Seconds = 10f;

    private float _hideAt;

    /// <summary>`CHudTeamSwitch( pElementName )` (:58).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudTeamSwitch(HudViewport viewport)
        : base(viewport, "HudTeamSwitch")
    {
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudTeamSwitch";

    /// <inheritdoc/>
    public int HiddenBits => HudVisibility.HideMiscStatus;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (:127) with `OnTick` (:106): it asks nothing of the HUD.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => _hideAt > 0f && state.CurTime <= _hideAt;

    /// <summary>A seek: not up until it is heard of again, which the HUD's reach has.</summary>
    public void Reset() => _hideAt = 0f;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudTeamSwitch.res", context);
        base.ApplySchemeSettings(context);
    }

    /// <summary>`FireGameEvent` (:84) and `SetupSwitchPanel` (:153).</summary>
    /// <param name="fired">The event.</param>
    /// <param name="state">The game state.</param>
    public void HandleGameEvent(SceneGameEvent fired, HudState state)
    {
        ArgumentNullException.ThrowIfNull(fired);

        if (!state.HasLocalPlayer || fired.GetInt("player") != state.LocalIndex)
        {
            return;
        }

        _hideAt = state.CurTime + Seconds;
        int team = fired.GetInt("team");

        if (state.TeamStanding(team) is { Role: >= 0 } joined && joined.Role < TfHudTeamGoal.Switches.Length)
        {
            string side = team == SceneTeams.Red ? "#TF_teamswitch_red" : "#TF_teamswitch_blue";
            (FindChildByName("BalanceLabel") as VguiLabel)?.SetText(joined.Role > 0 ? TfHudTeamGoal.Switches[joined.Role] : side, HudViewport.Of(this)?.Context?.Localize);
        }
    }
}
