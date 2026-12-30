using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>`CHudArenaPlayerCount` (tf_hud_arena_player_count.cpp): how many of either team are still alive, B1309.</summary>
public sealed class TfHudArenaPlayerCount : VguiEditablePanel, IHudElement, IVguiTickSignal
{
    /// <summary>`GR_STATE_PREROUND`.</summary>
    private const int Preround = 3;

    /// <summary>`CHudArenaPlayerCount( pElementName )` (:35).</summary>
    /// <param name="viewport">The viewport.</param>
    public TfHudArenaPlayerCount(HudViewport viewport)
        : base(viewport, "HudArenaPlayerCount") => viewport?.AddTickSignal(this, 100);

    /// <inheritdoc/>
    public override string ClassName => "CHudArenaPlayerCount";

    /// <inheritdoc/>
    public int HiddenBits => 0;

    /// <inheritdoc/>
    public IReadOnlyList<string> RenderGroups { get; } = ["global"];

    /// <summary>`GetNumPlayersForTeam( iTeam, true )` (c_tf_playerresource.cpp:196).</summary>
    /// <param name="state">The game state.</param>
    /// <param name="team">The team.</param>
    /// <returns>How many of them are alive.</returns>
    public static int Alive(HudState state, int team) => (state.ScoreboardPlayers ?? []).Count(slot => slot.Connected && slot.Alive && slot.Team == team);

    /// <summary>`ShouldDraw` (:72).</summary>
    /// <param name="state">The game state.</param>
    /// <returns>Whether it draws.</returns>
    public bool ShouldDraw(HudState state) =>
        (state.HasLocalPlayer || state.IsHltv) && state.ObserverMode != ObserverModes.FreezeCam && state.Rules.GameType == SceneGameRules.GameTypeArena &&
        !state.Rules.WaitingForPlayers && state.RoundState != Preround && HudVisibility.ShouldDraw(state, this);

    /// <inheritdoc/>
    public override void ApplySchemeSettings(VguiContext context)
    {
        LoadControlSettings("resource/UI/HudArenaPlayerCount.res", context);
        base.ApplySchemeSettings(context);
        Say("0", "0");
    }

    /// <summary>`OnTick` (:134).</summary>
    public void OnTick()
    {
        if (HudViewport.Of(this) is { } viewport && ShouldDraw(viewport.State))
        {
            Say(
                Alive(viewport.State, SceneTeams.Blu).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Alive(viewport.State, SceneTeams.Red).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private void Say(string blue, string red)
    {
        (FindChildByName("blueteam") as VguiEditablePanel)?.SetDialogVariable("blue_alive", blue);
        (FindChildByName("redteam") as VguiEditablePanel)?.SetDialogVariable("red_alive", red);
    }
}
