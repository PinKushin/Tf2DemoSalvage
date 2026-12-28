using System.Numerics;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The client's `PostDataUpdate( DATA_UPDATE_CREATED )` for a temp entity as `CL_FireEvents` fires it (D283 group G): what
/// the client makes of a shot or a dispatch, made when it fires and against the world as it stands then.
/// </summary>
/// <remarks>
/// Held on the client's list and copied with it, so what it made is part of a host's state: a checkpoint keeps it and a
/// seek resumes it. What it reads but never writes — the map, the game's scripts — it reaches through delegates, which a
/// copy shares.
/// </remarks>
public interface ITempEntityReceiver
{
    /// <summary>One fired temp entity.</summary>
    /// <param name="host">The host firing it, as it stands at the fire.</param>
    /// <param name="className">The effect's server class.</param>
    /// <param name="effect">The decoded effect.</param>
    public void Receive(DemoHost host, string className, DecodedTempEntity effect);

    /// <summary>One shot the local player's prediction fired, which no temp entity carries (B945).</summary>
    /// <param name="host">The host predicting, as it stands when `CL_RunPrediction` returns.</param>
    /// <param name="shot">The shot.</param>
    public void Shoot(DemoHost host, OwnShot shot);

    /// <summary>One melee swing of the local player's that landed as prediction ran (B945).</summary>
    /// <param name="host">The host predicting, as it stands when `CL_RunPrediction` returns.</param>
    /// <param name="smack">The swing.</param>
    public void Smack(DemoHost host, OwnSmack smack);

    /// <summary>
    /// What a swing of the local player's would meet, asked while his command is predicted: `DoSwingTrace`, whose answer some weapons'
    /// state hangs on (B947).
    /// </summary>
    /// <param name="host">The host predicting.</param>
    /// <param name="smack">The swing.</param>
    /// <returns>What it meets, or null where this receiver cannot say, as before a map.</returns>
    public SwingStruck? Struck(DemoHost host, OwnSmack smack) => null;

    /// <summary>
    /// The end of `UTIL_BPerformNearMiss` (`cdll_util.cpp:1360-1376`, B1034): a projectile about to hit something makes no sound; any other
    /// sounds from the local player, whom it passes.
    /// </summary>
    /// <param name="host">The host, as it stands when the think list has run.</param>
    /// <param name="miss">The projectile's line.</param>
    public void NearMiss(DemoHost host, NearMiss miss);
}

/// <summary>A projectile that passes near the local player (B1034).</summary>
/// <param name="Projectile">Its entity index: the entity its trace passes over, with what it owns.</param>
/// <param name="Owner">`GetOwnerEntity()`, who fired it, whom the trace passes over too; null for none.</param>
/// <param name="From">Where it is.</param>
/// <param name="To">400 units ahead of it.</param>
/// <param name="Sound">The sound script.</param>
public readonly record struct NearMiss(int Projectile, int? Owner, Vector3 From, Vector3 To, string Sound);

/// <summary>What a swing's trace met.</summary>
/// <param name="Hit">Whether anything (`trace.fraction &lt; 1`).</param>
/// <param name="Player">The player it met; null for anything else.</param>
public readonly record struct SwingStruck(bool Hit, int? Player);
