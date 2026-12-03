using System;

using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// **Which HUD a reverse-play frame draws** (D276, above Valve; B876 fix 17): whether a frame that must reset the HUD runs
/// D275's full pre-roll, exact, or the cheap reset — the frame's own window of events and the ledgers for unbounded state.
/// </summary>
/// <remarks>
/// A strategy, so the choice can be swapped without touching the frame (the owner, 2026-12-02, on D276: *"Can we design in
/// a way it can be swapped or easily changed if we decide this was a bad choice? Or video editors maybe needing it to be more
/// exact"*). Picked by `demo_reverse_hud_exact` (<see cref="ReverseHudPolicies.For"/>).
/// </remarks>
public interface IReverseHudPolicy
{
    /// <summary>Whether a frame that resets the HUD runs the full pre-roll.</summary>
    /// <param name="reversing">Whether reverse play is running this frame.</param>
    /// <returns>True for the exact HUD, false for the cheap reset.</returns>
    public bool PreRolls(bool reversing);
}

/// <summary>D276, the default: the cheap reset while reverse play runs, the full pre-roll on the first frame after it ends.</summary>
public sealed class ExactWhenStopped : IReverseHudPolicy
{
    /// <summary>The one instance: the policy holds nothing.</summary>
    public static ExactWhenStopped Instance { get; } = new();

    /// <inheritdoc/>
    public bool PreRolls(bool reversing) => !reversing;
}

/// <summary>D275 on every frame: each reverse-play frame runs the full pre-roll (fix 16: about 21 ms a frame on z1800, 54 ms on a busy POV).</summary>
public sealed class AlwaysExact : IReverseHudPolicy
{
    /// <summary>The one instance: the policy holds nothing.</summary>
    public static AlwaysExact Instance { get; } = new();

    /// <inheritdoc/>
    public bool PreRolls(bool reversing) => true;
}

/// <summary>The setting that picks the policy.</summary>
public static class ReverseHudPolicies
{
    /// <summary>`demo_reverse_hud_exact`, ours (D276): 1 runs the full pre-roll on every reverse frame, 0 (default) only once reverse ends.</summary>
    public const string ConVarName = "demo_reverse_hud_exact";

    /// <summary>The policy the watcher's ConVars pick, read on every overlay so a config line or the console flips it mid-play.</summary>
    /// <param name="client">The watcher's own ConVar values, or null where unset.</param>
    /// <returns><see cref="AlwaysExact"/> when `demo_reverse_hud_exact` is set, else <see cref="ExactWhenStopped"/>.</returns>
    public static IReverseHudPolicy For(Func<string, string?>? client) =>
        new HudConVars(null, client).GetBool(ConVarName) ? AlwaysExact.Instance : ExactWhenStopped.Instance;
}
