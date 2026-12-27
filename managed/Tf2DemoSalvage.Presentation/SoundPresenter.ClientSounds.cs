using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the client's own sounds, which its host makes (<see cref="ClientFrameSounds"/>), ask of the view.</summary>
public sealed partial class SoundPresenter
{
    /// <summary>The posed entities, for a sound that plays from one's attachment (<see cref="SceneSound.FromAttachment"/>).</summary>
    public IPosedEntities? PosedEntities { get; set; }

    /// <summary>The sounds emitted and not yet started, for a test of what a frame emitted.</summary>
    internal IReadOnlyList<SceneSound> Emitted => _emitted;
}
