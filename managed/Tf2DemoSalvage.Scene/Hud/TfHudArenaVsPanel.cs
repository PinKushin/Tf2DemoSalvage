using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudArenaVsPanel` (tf_hud_arena_vs_panel.cpp): one team's leader against the other's, slid in before a round of arena, B1309.</summary>
/// <remarks>
/// No server of the SDK sends its event by itself; a plugin can. Its `ShouldDraw` asks nothing of the HUD (:86), so what hides the rest leaves it.
/// *Not here*: the two leaders' pictures, which are Steam's. It stands <see cref="Seconds"/>, which the HUD's reach never falls below (`WindowSettings.HudSeconds`), so a seek hears of it again.
/// </remarks>
public sealed class TfHudArenaVsPanel : VguiEditablePanel, IHudElement
{
    /// <summary>The event it listens for (:57).</summary>
    public const string Shows = "show_vs_panel";

    /// <summary>For how long it stands (:125).</summary>
    private const float Seconds = (float)WindowSettings.ArenaVsSeconds;

    /// <summary>`m_flHideTime`, 0 while `m_bVisible` is false.</summary>
    private float _hideTime;

    /// <summary>`CHudArenaVsPanel( pElementName )` (:37).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudArenaVsPanel(HudViewport viewport)
        : base(viewport, "HudArenaVsPanel")
    {
    }

    /// <inheritdoc/>
    public override string ClassName => "CHudArenaVsPanel";

    /// <inheritdoc/>
    public int HiddenBits => 0;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`ShouldDraw` (:86) with what `OnTick` (:99) makes of the time.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) => state.Rules.GameType == SceneGameRules.GameTypeArena && _hideTime > 0f && state.CurTime <= _hideTime;

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudArenaVsPanel.res", context);
        base.ApplySchemeSettings(context);
    }

    /// <summary>A seek: not up until it is heard of again.</summary>
    public void Reset() => _hideTime = 0f;

    /// <summary>`FireGameEvent` (:114).</summary>
    /// <param name="fired">The event.</param>
    /// <param name="state">The game state.</param>
    public void HandleGameEvent(SceneGameEvent fired, HudState state)
    {
        _hideTime = fired is not null && fired.GetInt("show") != 0 ? state.CurTime + Seconds : 0f;

        if (_hideTime <= 0f)
        {
            return;
        }

        HudViewport.Of(this)?.Animations.StartAnimationSequence("ArenaVsPanelOnShow");

        foreach (SceneTeam team in state.Teams ?? [])
        {
            if (team.TeamNumber is SceneTeams.Blu or SceneTeams.Red)
            {
                (string side, string plain) = team.TeamNumber == SceneTeams.Blu ? ("blue", "Team BLU") : ("red", "Team RED");

                // `GetTeamLeader()` is the entity, null for one the recorder was not sent.
                string says = team.Leader is { } leader && state.HeldPlayer(leader) is not null && state.Names?.GetValueOrDefault(leader) is { } name ? $"Team {name}" : plain;

                // `char buf[100]` (:141).
                (FindChildByName($"{side}panel") as VguiEditablePanel)?.SetDialogVariable($"{side}leader", says.Length > 99 ? says[..99] : says);
            }
        }
    }
}
