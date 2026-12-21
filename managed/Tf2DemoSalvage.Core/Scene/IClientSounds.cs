using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The sounds the client's own entities make in a frame (D283 group G): what `C_BaseAnimating::FireEvent`, TF2's footstep
/// and prediction's landing emit, made as the frame runs them.
/// </summary>
/// <remarks>
/// Held on the client's list and copied with it, as <see cref="ITempEntityReceiver"/> is: which foot is next and which
/// wade steps are skipped are this client's state, so a seek that resumes a checkpoint steps the playthrough's feet (D270).
/// </remarks>
public interface IClientSounds
{
    /// <summary>One host frame, run: its predicted landings and the animation events it fired.</summary>
    /// <param name="host">The host, as the frame left it.</param>
    public void Frame(DemoHost host);

    /// <summary>Every sound made so far, in the order they were made, each on the tick of the frame that made it.</summary>
    public IReadOnlyList<SceneSound> Made { get; }
}
