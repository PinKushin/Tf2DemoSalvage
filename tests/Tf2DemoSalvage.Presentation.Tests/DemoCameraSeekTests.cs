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

/// <summary>A seek's light ticks and the frames between its batches, with the demo's own camera behind them (D271, D272).</summary>
public sealed class DemoCameraSeekTests
{
    private const int Target = 600;

    /// <summary>One client-side-animated minigun prop, its wire sequence 1 from tick 200.</summary>
    private static readonly byte[] Bytes = SyntheticProp.Demo(
        clientSideAnimation: true,
        [.. Enumerable.Range(1, 700).Select(static tick => (tick, tick >= 200 ? 1 : 0, 0, 0))]);

    /// <summary>A camera behind the prop, looking at it.</summary>
    private static readonly FreeCamera Sees = new() { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    /// <summary>
    /// A light step builds on the transport's jump count, not 0 (D279 review 7, the lead's): an unheld build records the
    /// count, and a bone a light step built last would otherwise read as jumped at the next pause and re-seed on its goal.
    /// </summary>
    /// <remarks>The control is the count the shown moment hands the models before the step.</remarks>
    [Test]
    public void Step_AfterAJump_KeepsTheModelsJumpCount()
    {
        byte[] bytes = SyntheticProp.Demo(
            clientSideAnimation: true,
            [.. Enumerable.Range(1, 20).Select(tick => (tick, 0, 0, 0))]);
        Pipeline pipe = Pipe(DemoTimeline.Build(bytes));

        pipe.Moments.Show(1, LightStep.View(1) with { Jumps = 3 });
        pipe.Moments.PoseNow(ViewFrustum.Nothing);
        pipe.Models.JiggleJumps.ShouldBe(3, "the control: the shown moment's count");

        new LightStep(pipe.Moments, pipe.Moment, pipe.Models).Step(2);

        pipe.Models.JiggleJumps.ShouldBe(3);
    }

    /// <summary>
    /// **A frame between a seek's batches draws the last fully drawn frame's lists** (B876, the regression 75ecf1501 made
    /// visible): a batch's poses — a light tick's, under the demo's camera, and a window tick's — are entities only, so had they
    /// written the lists the frame draws, a frame between batches would draw no static prop (the map's props flickering out
    /// for the length of a seek; `WiringUiTests`' `0 of them static props`). Posed at 100 with a static crate and the minigun in
    /// view, then a seek to 600 spread over frames: after a batch of light ticks and after a batch ending in the window, the
    /// drawn lists are the 100 frame's. The controls: the crate was drawn at 100, and each frame is between batches.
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
            new(pipe.Posing.Timeline, null, null, (int)shown, shown, true, false, null, 1280, 720, 0.016f, pipe.Posing.Timeline.IntervalPerTick, true, true, true) { TransportPaused = false };

        ViewFrame Show(double shown)
        {
            pipe.Moments.Show(shown, LightStep.View((int)shown));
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

        frames.Skipping.ShouldBeTrue("the control: between batches, after light ticks");
        pipe.Moment.Instances.Select(static instance => instance.ModelPath).ShouldBe(full, "a light tick's batch");
        pipe.Moment.Drawn.ShouldBe(drawn, "a light tick's batch: the props drawn around the lists");
        pipe.Moments.PlayersShownAt(Target).ShouldBeSameAs(players, "a light tick's batch: the players drawn");

        while (frames.PreRollLeft > SceneCheckpoints.PreRollTicks - FramePresenter.RewindTicksPerFrame)
        {
            frames.StepSkip(Frame(Target));
        }

        frames.Skipping.ShouldBeTrue("the control: between batches, after window ticks");
        pipe.Moment.Instances.Select(static instance => instance.ModelPath).ShouldBe(full, "a window tick's batch");
        pipe.Moment.Drawn.ShouldBe(drawn, "a window tick's batch: the props drawn around the lists");
        pipe.Moments.PlayersShownAt(Target).ShouldBeSameAs(players, "a window tick's batch: the players drawn");

        frames.FinishSkip();
        pipe.Moments.PoseNow(Sees.Frustum(), default, eye: Sees.Origin);

        pipe.Moment.Instances.Select(static instance => instance.ModelPath).ShouldBe(full, "the landing draws its own, the crate included");
    }

    /// <summary>
    /// **A seek's light ticks cull by what the demo's camera shows playing through, a death cam across checkpoints included**
    /// (B876 review 9, Fable M1): real `DemoCamera`s on both sides — the pass's own, played once a tick from the first, and a
    /// playthrough's — over a point-of-view recorder who dies at 300 and watches his death cam to 900. Seeks to 790 then back
    /// to 620, each spread over playing frames, restore the checkpoints at 532 and 399 and run light ticks from there to their
    /// windows; after every batch the shot its last light tick culled by is the playthrough's at that tick. The window had a rig
    /// of its own, asked at the target first and then from the checkpoint on — a jump back, `SpectatorView.Eye`'s reload — so
    /// its death cam restarted at the 16-unit minimum where the playthrough's had grown to 96. The controls: light ticks ran in
    /// both seeks, and the playthrough's death cam is off its minimum there.
    /// </summary>
    [Test]
    public void StepSkip_LightTicksUnderADeathCamAcrossCheckpoints_CullByThePlaythroughsShots()
    {
        byte[] bytes = SyntheticPlayer.DemoOfADeathCam(1000f, deathTick: 300, lastTick: 900);
        DemoCamera played = new(DemoTimeline.Build(bytes), null, 1280, 720, new ViewerSettings());
        DemoTimeline own = DemoTimeline.Build(bytes);
        using CheckpointPass pass = new(
            DemoTimeline.Build(bytes),
            _ => Pipe(own).Posing with { Camera = new DemoCamera(own, null, 1280, 720, new ViewerSettings()).At },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        System.Collections.Generic.Dictionary<int, DemoShot> playthrough = [];

        for (int tick = pass.Serves.FirstTick; tick <= 900; tick++)
        {
            playthrough[tick] = played.At(tick);
        }

        Pipeline pipe = Pipe(pass.Serves);
        FramePresenter frames = new(
            pipe.Models,
            pipe.Moment,
            pipe.Moments,
            new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
            NullLogger.Instance,
            NullLogger.Instance)
        {
            CameraAt = static _ => Sees,
            SkipsAcrossFrames = true,
        };

        frames.Follow(pass);

        ViewFrame Frame(double shown) =>
            new(pass.Serves, null, null, (int)shown, shown, true, false, null, 1280, 720, 0.016f, pass.Serves.IntervalPerTick, true, true, true) { TransportPaused = false };

        ViewFrame Show(double shown)
        {
            pipe.Moments.Show(shown, LightStep.View((int)shown));
            return Frame(shown);
        }

        int light = 0;
        int jumps = 0;

        foreach (int target in (int[])[790, 620])
        {
            frames.ShowMomentOver(Frame(target), target, Show, jumps: ++jumps);

            while (frames.PreRollLeft is not null)
            {
                frames.StepSkip(Frame(target));

                if (frames.PreRollLeft is { } left && target - left - 1 is int posedThrough &&
                    posedThrough < target - SceneCheckpoints.PreRollTicks && frames.LightShot is { } shot)
                {
                    DemoShot expected = playthrough[posedThrough];

                    light++;
                    shot.Is(expected.Camera).ShouldBeTrue($"the light tick at {posedThrough}, seeking to {target}: {shot.Camera.Origin} against {expected.Camera.Origin}");
                    (shot.FirstPerson, shot.Followed).ShouldBe((expected.FirstPerson, expected.Followed));
                    (1000f - expected.Camera.Origin.X).ShouldBeGreaterThan(16f, "the control: the playthrough's death cam has backed off");
                }
            }
        }

        light.ShouldBeGreaterThan(20, "the control: both seeks ran light ticks across their batches");
    }

    private static Pipeline Pipe(DemoTimeline timeline)
    {
        EntityModelSet models = new() { Geometry = static _ => Minigun() };
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance) { Source = new TimelineMoments(timeline) };

        moments.Hear(models);

        return new Pipeline(models, moment, moments, new Posing(timeline, models, moment, moments));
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

    private sealed record Pipeline(EntityModelSet Models, MomentScene Moment, MomentPresenter Moments, Posing Posing);
}
