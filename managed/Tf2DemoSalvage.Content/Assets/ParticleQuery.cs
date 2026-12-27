using System;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>What a collection asks of the game: `CParticleSystemQuery` (`particlesystemquery.cpp`), which every one shares (B984).</summary>
/// <remarks>Set before the effects are stepped and only read while they are, since a burst's steps run on workers.</remarks>
public sealed class ParticleQuery
{
    /// <summary>
    /// The local player's `WorldSpaceCenter` and `EyeVectors` (`GetLocalPlayerPos`, `GetLocalPlayerEyeVectors`); null for none, which
    /// the engine answers with the origin and three zero axes.
    /// </summary>
    public ParticleControlPoint? LocalPlayer { get; set; }

    /// <summary>
    /// `UTIL_TraceLine` from a start to an end with a contents mask; null hits nothing, as the engine's does out of a game. Called
    /// from workers.
    /// </summary>
    public Func<Vector3, Vector3, int, BspTrace>? Trace { get; set; }

    /// <summary>The same of `COLLISION_GROUP_DEBRIS`, which most entities let pass (B1076); null hits nothing.</summary>
    public Func<Vector3, Vector3, int, BspTrace>? DebrisTrace { get; set; }

    /// <summary>`GetLightingAtPoint`: the light at a place as a color, 0..255 a channel; null for none. Called from workers.</summary>
    public Func<Vector3, Vector3>? Light { get; set; }
}
