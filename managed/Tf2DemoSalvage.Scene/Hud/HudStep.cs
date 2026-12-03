namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// What a seek's replays read of the HUD at one tick (D270, above Valve; B876): the spectator tip's inputs
/// (`UpdateKeyLabels`, tf_spectatorgui.cpp:466-490) and the item walk's (whether the GUI is up, whom it watches) — kept
/// once per demo, so a seek finds how far back to replay without building a whole HUD state a tick.
/// </summary>
/// <param name="CurTime">`gpGlobals->curtime`.</param>
/// <param name="DesiredClass">`m_Shared.GetDesiredPlayerClassIndex()` (:466).</param>
/// <param name="Arena">`TFGameRules()->IsInArenaMode()`.</param>
/// <param name="Updates">Whether `UpdateKeyLabels` runs: the GUI shown and not the tournament layout.</param>
/// <param name="Hltv">`engine->IsHLTV()`: the tip is the constant `#Tip_HLTV`.</param>
/// <param name="Shown">Whether the spectator GUI is up (<see cref="TfSpectatorGui.IsShown"/>).</param>
/// <param name="ObserverTarget">Whom the local observer watches, 0 for nobody.</param>
public readonly record struct HudStep(float CurTime, int DesiredClass, bool Arena, bool Updates, bool Hltv, bool Shown, int ObserverTarget)
{
    /// <summary>The replays' inputs in a state.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>The step.</returns>
    public static HudStep Of(HudState state) => new(
        state.CurTime,
        state.DesiredPlayerClass,
        state.Rules.GameType == Core.Scene.SceneGameRules.GameTypeArena,
        TfSpectatorGui.IsShown(state) && !TfSpectatorGui.InTournamentGui(state),
        state.IsHltv,
        TfSpectatorGui.IsShown(state),
        state.ObserverTarget);
}
