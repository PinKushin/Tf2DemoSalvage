using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The props `ValidateModelIndex` redrew with another model, kept from one frame to the next (B873 review 7, S5).
/// </summary>
/// <remarks>
/// **Keyed by the sample's identity**: a track's sample is cached until the track changes (`ScenePropTrack.Live`), so the
/// same sample object arrives every frame while nothing about it moves, and its copy with the same model is reused rather
/// than allocated again. A copy unused for a whole frame is dropped, so the map holds one frame's redrawn props. Measured
/// on the 2026 gullywash under Pyro (review 6's probe): 245 tracks with a choice, each a copy a frame before this.
/// </remarks>
internal sealed class ValidatedProps
{
    private Dictionary<SceneProp, SceneProp> _previous = new(ReferenceEqualityComparer.Instance);

    private Dictionary<SceneProp, SceneProp> _current = new(ReferenceEqualityComparer.Instance);

    /// <summary>The sample with its model replaced: last frame's copy when it still fits, else a new one.</summary>
    /// <param name="sample">The sampled prop.</param>
    /// <param name="model">The model this frame validated it to.</param>
    /// <returns>The copy.</returns>
    public SceneProp Copy(SceneProp sample, string model)
    {
        if (!_previous.TryGetValue(sample, out SceneProp? copy) || !string.Equals(copy.ModelPath, model, System.StringComparison.Ordinal))
        {
            copy = sample with { ModelPath = model, Kind = ScenePropTrack.Classify(model) };
            Made++;
        }
        else
        {
            Reused++;
        }

        _current[sample] = copy;
        return copy;
    }

    /// <summary>How many copies were reused from the frame before: the instrument for the reuse (B873 review 8, item 9).</summary>
    public long Reused { get; private set; }

    /// <summary>How many copies were made.</summary>
    public long Made { get; private set; }

    /// <summary>How many samples the map holds for the next frame: one frame's redrawn props at most.</summary>
    public int Held => _previous.Count;

    /// <summary>Ends a frame: what it used is what the next may reuse.</summary>
    public void EndFrame()
    {
        (_previous, _current) = (_current, _previous);
        _current.Clear();
    }
}
