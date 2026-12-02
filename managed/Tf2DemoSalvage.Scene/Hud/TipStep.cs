namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// What the spectator GUI's tip reads at one tick (`UpdateKeyLabels`, tf_spectatorgui.cpp:466-490): the clock, the recorder's
/// desired class, arena, whether the GUI runs its update there at all, and SourceTV — the inputs a seek replays the tip walk
/// over (D270, above Valve; B876).
/// </summary>
/// <param name="CurTime">`gpGlobals->curtime`.</param>
/// <param name="DesiredClass">`m_Shared.GetDesiredPlayerClassIndex()` (:466).</param>
/// <param name="Arena">`TFGameRules()->IsInArenaMode()`.</param>
/// <param name="Updates">Whether `UpdateKeyLabels` runs: the GUI shown and not the tournament layout.</param>
/// <param name="Hltv">`engine->IsHLTV()`: the tip is the constant `#Tip_HLTV`.</param>
public readonly record struct TipStep(float CurTime, int DesiredClass, bool Arena, bool Updates, bool Hltv)
{
    /// <summary>The tip's inputs in a state.</summary>
    /// <param name="state">The game state.</param>
    /// <returns>The step.</returns>
    public static TipStep Of(HudState state) => new(
        state.CurTime,
        state.DesiredPlayerClass,
        state.Rules.GameType == Core.Scene.SceneGameRules.GameTypeArena,
        TfSpectatorGui.IsShown(state) && !TfSpectatorGui.InTournamentGui(state),
        state.IsHltv);
}
