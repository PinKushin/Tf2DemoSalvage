using System;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_BaseAnimatingOverlay`'s interpolation half (`c_baseanimatingoverlay.cpp`): the length proxy re-adds every layer
/// variable at the head, armed, with new elements constructed unused (`:67-111`); a layer blends as its struct's `Lerp`
/// does, the sequence, prev cycle and order from the newer entry and the weight linear (`client/animationlayer.h:111-170`);
/// `Simulate` rewrites the two older entries when the head starts a new sequence (`CheckForLayerChanges`, `:207-290`,
/// from `DoAnimationEvents`, `:428-441`, only when the frame has time); a new model clears the live layers (`:554-566`).
/// </summary>
public sealed class ClientEntityOverlayConformanceTests
{
    private static readonly float[] Unused = [0f, 0f, 0f, 0f, SceneAnimationLayers.MaximumOverlays];

    /// <summary>One layer, created at time 1 holding <paramref name="first"/>, then one packet per further value, each a second later.</summary>
    private static (ClientEntityList List, ClientEntity Entity) Played(float[] first, params float[][] later)
    {
        ClientEntityList list = new(_ => true);
        ClientEntity entity = list.Create(5, animating: true);
        ClientEntityList.PreDataUpdate(entity, created: true);
        ClientEntityList.ResizeLayers(entity, 1);
        first.CopyTo(entity.Layers[0].Data, 0);
        entity.AnimTime = 1f;
        entity.SimulationTime = 1f;
        list.PostDataUpdate(entity, created: true, new ClientFrameClock(1f, 0.1f, 1f));

        float time = 1f;
        foreach (float[] value in later)
        {
            time++;
            ClientEntityList.PreDataUpdate(entity, created: false);
            value.CopyTo(entity.Layers[0].Data, 0);
            entity.AnimTime = time;
            list.PostDataUpdate(entity, created: false, new ClientFrameClock(time, 0.1f, time));
        }

        return (list, entity);
    }

    [Test]
    public void OnNewModel_TheNullModel_ReadsNoHeader()
    {
        // "" is `SetModelByIndex` of an index no table holds: the NULL model, with no studio header to read. A map's pakfile
        // reader refuses an empty path, so asking it killed the host on f12 (`host-props`, D283 group G).
        ClientEntityList list = new(_ => true, path => path.Length == 0 ? throw new ArgumentException("empty", nameof(path)) : null);
        ClientEntity entity = list.Create(5, animating: true);
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = string.Empty;

        list.PostDataUpdate(entity, created: true, new ClientFrameClock(1f, 0.1f, 1f));

        (entity.LoadedModelPath, entity.Model).ShouldBe((string.Empty, null));
    }

    [Test]
    public void ResizeLayers_FromNone_AddsUnusedArmedLayersAtTheHead()
    {
        ClientEntity entity = new ClientEntityList(_ => true).Create(5, animating: true);

        ClientEntityList.ResizeLayers(entity, 2);

        entity.Layers.Count.ShouldBe(2);
        entity.Layers[0].Data.ShouldBe(Unused);
        entity.Layers[1].Data.ShouldBe(Unused);
        entity.Layers[0].Watcher.Count.ShouldBe(0);
        entity.Vars[0].ShouldBeSameAs(entity.Layers[1]);
        entity.Vars[1].ShouldBeSameAs(entity.Layers[0]);
        entity.Layers.ShouldAllBe(layer => layer.NeedsToInterpolate);
    }

    [Test]
    public void ResizeLayers_Shrinking_KeepsTheSurvivorsHistoryAndArmsItAgain()
    {
        ClientEntity entity = new ClientEntityList(_ => true).Create(5, animating: true);
        ClientEntityList.ResizeLayers(entity, 2);
        InterpolatedVar survivor = entity.Layers[0].Watcher;
        survivor.Reset(1f, entity.Layers[0].Data);
        VarMapEntry removed = entity.Layers[1];
        entity.Layers[0].NeedsToInterpolate = false;

        ClientEntityList.ResizeLayers(entity, 1);

        entity.Layers.Count.ShouldBe(1);
        entity.Layers[0].Watcher.ShouldBeSameAs(survivor);
        entity.Layers[0].Watcher.Count.ShouldBe(3);
        entity.Layers[0].NeedsToInterpolate.ShouldBeTrue();
        entity.Vars.ShouldNotContain(removed);
    }

    [Test]
    public void ResizeLayers_TheSameLength_ChangesNothing()
    {
        ClientEntity entity = new ClientEntityList(_ => true).Create(5, animating: true);
        ClientEntityList.ResizeLayers(entity, 1);
        VarMapEntry layer = entity.Layers[0];
        layer.NeedsToInterpolate = false;

        ClientEntityList.ResizeLayers(entity, 1);

        entity.Layers[0].ShouldBeSameAs(layer);
        layer.NeedsToInterpolate.ShouldBeFalse();
    }

    [Test]
    public void InterpolateServerEntities_ALayerBetweenTwoEntries_BlendsAsTheStructsLerp()
    {
        (ClientEntityList list, ClientEntity entity) = Played([1f, 0.2f, 0.1f, 0f, 0f], [2f, 0.6f, 0.5f, 1f, 0f]);

        list.InterpolateServerEntities(new ClientFrameClock(1.6f, 0.1f, 2f), interpolate: true, extrapolate: false);

        float[] drawn = entity.Layers[0].Data;
        drawn[ClientEntity.LayerSequence].ShouldBe(2f);
        drawn[ClientEntity.LayerCycle].ShouldBe(0.4f, 0.000001f);
        drawn[ClientEntity.LayerPrevCycle].ShouldBe(0.5f);
        drawn[ClientEntity.LayerWeight].ShouldBe(0.5f, 0.000001f);
        drawn[ClientEntity.LayerOrder].ShouldBe(0f);
    }

    /// <summary>
    /// `Lerp_Clamp( C_AnimationLayer&amp; )` (`client/animationlayer.h:172-180`) after every element `_Interpolate` writes,
    /// the quick exit too (`interpolatedvar.h:1321`, `:1339`), and `_Interpolate_Hermite` (`:1452-1456`): each
    /// `CRangeCheckedVar` to its limits (`animationlayer.h:34-41`), the sequence [-1, 65535], both cycles [-2, 2], the
    /// weight [-5, 5].
    /// </summary>
    [TestCase(1.6f, false, 1f, TestName = "InterpolateServerEntities_ALayerLerpedPastItsUpperLimits_IsClamped")]
    [TestCase(2.6f, false, 1f, TestName = "InterpolateServerEntities_ALayerPastItsNewestOverItsUpperLimits_IsClamped")]
    [TestCase(2.6f, true, 1f, TestName = "InterpolateServerEntities_ALayerOnTheHermitePastItsUpperLimits_IsClamped")]
    [TestCase(1.6f, false, -1f, TestName = "InterpolateServerEntities_ALayerLerpedPastItsLowerLimits_IsClamped")]
    [TestCase(2.6f, true, -1f, TestName = "InterpolateServerEntities_ALayerOnTheHermitePastItsLowerLimits_IsClamped")]
    public void InterpolateServerEntities_ALayerPastItsLimits_IsClamped(float time, bool hermite, float sign)
    {
        float[] rest = [1f, 0f, 0f, 1f, 0f];
        float[] over = [70000f * sign, 6f * sign, 3f * sign, 13f * sign, 0f];
        (ClientEntityList list, ClientEntity entity) = hermite ? Played(rest, rest, over) : Played(rest, over);

        list.InterpolateServerEntities(new ClientFrameClock(time, 0.1f, time), interpolate: true, extrapolate: false);

        float[] drawn = entity.Layers[0].Data;
        (drawn[ClientEntity.LayerSequence], drawn[ClientEntity.LayerCycle], drawn[ClientEntity.LayerPrevCycle],
            drawn[ClientEntity.LayerWeight]).ShouldBe(sign > 0f ? (65535f, 2f, 2f, 5f) : (-1f, -2f, -2f, -5f));
    }

    [TestCase(0.015f, 3f)]
    [TestCase(0f, 2f)]
    public void Simulate_AHeadOnANewSequence_RewritesTheOlderEntriesOnlyWhenTheFrameHasTime(float frameTime, float expected)
    {
        (ClientEntityList list, ClientEntity entity) = Played(
            [2f, 0.2f, 0.1f, 1f, 0f], [2f, 0.4f, 0.3f, 1f, 0f], [3f, 0.6f, 0.5f, 1f, 0f]);
        entity.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null);

        list.Simulate(new ClientFrameClock(2.6f, 0.1f, 3f), frameTime);

        InterpolatedVar watcher = entity.Layers[0].Watcher;
        watcher.ValuesAt(1)[ClientEntity.LayerSequence].ShouldBe(expected);
    }

    [Test]
    public void Simulate_AHeadOnANewSequence_FakesThePreviousCyclesAndDrawsThem()
    {
        (ClientEntityList list, ClientEntity entity) = Played(
            [2f, 0.2f, 0.1f, 1f, 0f], [2f, 0.4f, 0.3f, 1f, 0f], [3f, 0.6f, 0.5f, 1f, 0f]);
        entity.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null);

        list.Simulate(new ClientFrameClock(2.6f, 0.1f, 3f), 0.015f);

        // The entry before the head takes its prev cycle; the one before that is lerped by the stamps, (1 − 2) / (3 − 2).
        InterpolatedVar watcher = entity.Layers[0].Watcher;
        watcher.ValuesAt(1)[ClientEntity.LayerCycle].ShouldBe(0.5f);
        watcher.ValuesAt(2)[ClientEntity.LayerSequence].ShouldBe(3f);
        watcher.ValuesAt(2)[ClientEntity.LayerCycle].ShouldBe(0.4f, 0.000001f);
        entity.Layers[0].Data[ClientEntity.LayerCycle].ShouldBe(0.55f, 0.000001f);
    }

    [Test]
    public void PostDataUpdate_ANewModel_ClearsTheLiveLayers()
    {
        ClientEntityList list = new(_ => true);
        ClientEntity entity = list.Create(5, animating: true);
        ClientEntityList.PreDataUpdate(entity, created: true);
        ClientEntityList.ResizeLayers(entity, 1);
        float[] received = [1f, 0.2f, 0.1f, 0.7f, 0f];
        received.CopyTo(entity.Layers[0].Data, 0);
        entity.ModelPath = "models/test.mdl";

        list.PostDataUpdate(entity, created: true, new ClientFrameClock(1f, 0.1f, 1f));

        entity.Layers[0].Data.ShouldBe(Unused);
    }
}
