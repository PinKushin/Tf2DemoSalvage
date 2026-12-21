namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Something the client keeps that each host frame moves on (D283 group G).</summary>
/// <remarks>
/// Held on the client's list and copied with it, as <see cref="ITempEntityReceiver"/> is, so a seek that resumes a
/// checkpoint resumes what the playthrough had (D270).
/// </remarks>
public interface IClientFrameStep
{
    /// <summary>One host frame, run, its events fired.</summary>
    /// <param name="host">The host, as the frame left it.</param>
    public void Frame(DemoHost host);
}
