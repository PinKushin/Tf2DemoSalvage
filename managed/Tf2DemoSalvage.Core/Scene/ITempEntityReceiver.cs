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
}
