using System;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The frames between a seek's batches of pre-roll ticks.</summary>
public sealed class SeekBatchTests
{
    private const int Target = 600;

    /// <summary>One client-side-animated minigun prop, its wire sequence 1 from tick 200.</summary>
    private static readonly byte[] Bytes = SyntheticProp.Demo(
        clientSideAnimation: true,
        [.. Enumerable.Range(1, 700).Select(static tick => (tick, tick >= 200 ? 1 : 0, 0, 0))]);

    /// <summary>A camera behind the prop, looking at it.</summary>
    private static readonly FreeCamera Sees = new() { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    /// <summary>
    /// **A frame between a seek's batches draws the last fully drawn frame's lists** (B876, the regression 75ecf1501 made
    /// visible): a batch's poses are entities only, so had they written the lists the frame draws, a frame between batches
    /// would draw no static prop (the map's props flickering out for the length of a seek; `WiringUiTests`' `0 of them static
    /// props`). Posed at 100 with a static crate and the minigun in view, then a seek to 600 spread over frames: after the
    /// first batch and after a later one, the drawn lists are the 100 frame's. The controls: the crate was drawn at 100, and
    /// each frame is between batches.
    /// </summary>
    [Test]
    public void StepSkip_TheFrameBetweenBatches_DrawsTheLastFullFramesListsStaticPropsIncluded()
    {
        const string Crate = "models/props/crate.mdl";
        Pipeline pipe = Pipe(DemoTimeline.Build(Bytes));

        pipe.Moment.StaticProps = [PropModels.StaticModel(new Content.Bsp.BspStaticProp(Crate, 0f, 40f, 0f, 0f, 0f, 0f, 1f), 0)];

        FramePresenter frames = new(
            pipe.Models,
            pipe.Moment,
            pipe.Moments,
            new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
            NullLogger.Instance,
            NullLogger.Instance)
        {
            CameraAt = static _ => Sees,
        };

        ViewFrame Frame(double shown) =>
            new(pipe.Timeline, null, null, (int)shown, shown, true, false, null, 1280, 720, 0.016f, pipe.Timeline.IntervalPerTick, true, true, true) { TransportPaused = false };

        ViewFrame Show(double shown)
        {
            pipe.Moments.Show(shown, new MomentView((int)shown, false, null, null, 54f, Playing: true));
            return Frame(shown);
        }

        frames.ShowMomentOver(Frame(100), 100, Show, jumps: 1);
        pipe.Moments.PoseNow(Sees.Frustum(), default, eye: Sees.Origin);

        string[] full = [.. pipe.Moment.Instances.Select(static instance => instance.ModelPath)];

        full.ShouldContain(Crate, "the control: the full frame at 100 drew the static crate");
        full.Length.ShouldBe(2, "the control: and the minigun");

        // **And what the frame draws around them** (B876 review 9, Fable M3, Gemini, GLM): the props its shadows, effects and
        // monitor models read (`Drawn`), and the players its shadows and head labels read (`PlayersShownAt`), are the 100
        // frame's, not the batch's build — the minigun's wire sequence is 1 from tick 200, so a batch's prop differs.
        SceneProp[] drawn = [.. pipe.Moment.Drawn];
        System.Collections.Generic.IReadOnlyList<ScenePlayer> players = pipe.Moments.PlayersShownAt(100).ShouldNotBeNull("the control: the 100 frame's players");

        drawn.ShouldContain(static prop => prop.EntityIndex == SyntheticProp.PropEntityIndex, "the control: the minigun at 100");

        frames.SkipsAcrossFrames = true;
        frames.ShowMomentOver(Frame(Target), Target, Show, jumps: 2);
        frames.StepSkip(Frame(Target));

        ShouldDrawTheFullFrame("the first batch");

        while (frames.PreRollLeft > FramePresenter.PreRollTicks - FramePresenter.RewindTicksPerFrame)
        {
            frames.StepSkip(Frame(Target));
        }

        ShouldDrawTheFullFrame("a later batch");

        void ShouldDrawTheFullFrame(string batch)
        {
            frames.Skipping.ShouldBeTrue($"the control: between batches, after {batch}");
            pipe.Moment.Instances.Select(static instance => instance.ModelPath).ShouldBe(full, batch);
            pipe.Moment.Drawn.ShouldBe(drawn, $"{batch}: the props drawn around the lists");
            pipe.Moments.PlayersShownAt(Target).ShouldBeSameAs(players, $"{batch}: the players drawn");
        }

        frames.FinishSkip();
        pipe.Moments.PoseNow(Sees.Frustum(), default, eye: Sees.Origin);

        pipe.Moment.Instances.Select(static instance => instance.ModelPath).ShouldBe(full, "the landing draws its own, the crate included");
    }

    private static Pipeline Pipe(DemoTimeline timeline)
    {
        EntityModelSet models = new() { Geometry = static _ => Minigun() };
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance) { Source = new TimelineMoments(timeline) };

        moments.Hear(models);

        return new Pipeline(timeline, models, moment, moments);
    }

    /// <summary>A one-sequence model with a barrel bone, as `MinigunBarrelWiringTests.Frames` builds it.</summary>
    internal static PropModels.ModelFrames Minigun() =>
        new(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new System.Collections.Generic.Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("weapon_bone", "barrel"))
        {
            // Bounds, so a camera turned away culls it (an empty box never culls).
            HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
        };

    private sealed record Pipeline(DemoTimeline Timeline, EntityModelSet Models, MomentScene Moment, MomentPresenter Moments);
}
