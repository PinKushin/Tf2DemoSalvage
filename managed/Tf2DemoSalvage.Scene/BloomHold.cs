namespace Tf2DemoSalvage.Scene;

/// <summary>Whether the bloom amount holds this frame because the viewer is paused (D279, above Valve; B915).</summary>
/// <param name="Held">The viewer is paused: the amount does not walk.</param>
/// <param name="Landing">Which paused landing <paramref name="Amount"/> belongs to; a new one sets the amount, once. 0 is none.</param>
/// <param name="Amount">The amount a playthrough had at the landing's tick (D270).</param>
public readonly record struct BloomHold(bool Held, int Landing, float Amount);
