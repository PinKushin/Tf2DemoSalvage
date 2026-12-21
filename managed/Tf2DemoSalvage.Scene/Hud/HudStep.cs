namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// The spectator tip's inputs at one tick (`UpdateKeyLabels`, tf_spectatorgui.cpp:466-490): what the host's HUD carry keeps of
/// each change, and what the GUI draws it from (D270, above Valve).
/// </summary>
/// <param name="CurTime">`gpGlobals->curtime`.</param>
/// <param name="DesiredClass">`m_Shared.GetDesiredPlayerClassIndex()` (:466).</param>
/// <param name="Arena">`TFGameRules()->IsInArenaMode()`.</param>
/// <param name="Updates">Whether `UpdateKeyLabels` runs: the GUI shown and not the tournament layout.</param>
/// <param name="Hltv">`engine->IsHLTV()`: the tip is the constant `#Tip_HLTV`.</param>
public readonly record struct HudStep(float CurTime, int DesiredClass, bool Arena, bool Updates, bool Hltv)
{
    /// <summary>The inputs in a state.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>The step.</returns>
    public static HudStep Of(HudState state) => new(
        state.CurTime,
        state.DesiredPlayerClass,
        state.Rules.GameType == Core.Scene.SceneGameRules.GameTypeArena,
        TfSpectatorGui.IsShown(state) && !TfSpectatorGui.InTournamentGui(state),
        state.IsHltv);
}
