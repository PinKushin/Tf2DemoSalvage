using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The animation events of the models a level packed, which its sound precache walks. When an entity FIRES one is the
/// host's (`ClientEntityAnimationEventsConformanceTests`, Core).
/// </summary>
public sealed class PackedModelEventsConformanceTests
{
    private const string Model = "models/props_gameplay/resupply_locker.mdl";

    /// <remarks>
    /// `CModelSoundsCache::BuildAnimationEventSoundList` (`game/shared/ModelSoundsCache.cpp:131-218`): every event of every
    /// sequence of every model packed, without posing anything. The control is the same set before the model is packed.
    /// </remarks>
    [Test]
    public void AnimationEvents_OfAPackedModel_AreEverySequencesEventsWithoutPosing()
    {
        SceneProp prop = new(4, Model, ScenePropTrack.Classify(Model), new ScenePose { Sequence = 1 }, null, ClientSideAnimated: true);
        EntityModelSet models = new();
        models.AnimationEvents().ShouldBeEmpty("nothing packed, nothing to walk");

        models.Add([prop], _ => ModelFramesFixture.OneSecondLoop(Model) with { Skinned = WithEvents() });

        models.AnimationEvents().Select(static one => one.Options).ShouldBe(["zero", "half"]);
    }

    /// <summary>Two sequences, the second declaring a client event at cycle zero and one at a half.</summary>
    private static PropModels.SkinnedModel WithEvents()
    {
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithFlags(("idle", 0), ("run", 0));
        StudioSequence[] sequences = [.. model.Groups[0].Sequences];
        sequences[1] = sequences[1] with
        {
            Events = [new(0f, StudioEvent.ObsoleteSoundId, 0, "zero"), new(0.5f, StudioEvent.ObsoleteSoundId, 0, "half")],
        };

        return model with
        {
            Groups = [(0, sequences)],
            Sequences = StudioSequenceTable.Merge([(0, sequences)]),
            Models = [AnimatedStudioBytes.OneSecondLoop(animations: 2, sequences: 2)],
        };
    }
}
