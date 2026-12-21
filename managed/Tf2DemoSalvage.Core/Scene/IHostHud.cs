namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What the client's HUD carries from frame to frame while a host plays (D283 group G): state that lives in the client, as
/// the entities do, so it belongs to the host that plays it and is copied with it.
/// </summary>
/// <remarks>
/// **Its fields are plain data**: a checkpoint copies the host whole (<see cref="DemoHost.Checkpoint"/>), this with it, so
/// a host landed on any tick holds what playing to that tick left here (D270, above Valve).
/// </remarks>
public interface IHostHud
{
    /// <summary>One frame that ran a tick: what the host read and left, as the HUD's frame after it reads it.</summary>
    /// <param name="host">The host, its frame run.</param>
    public void HearFrame(DemoHost host);
}
