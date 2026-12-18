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

/// <summary>
/// **The checkpoint pass culls with the demo's own camera** (D272, the owner's pick): what only a bone setup writes — a
/// minigun's barrel spin (`CTFMinigun::StandardBlendingRules`, `tf_weapon_minigun.cpp:1068`) and a missing sequence's reset
/// (`c_baseanimating.cpp:1967-1970`) — is kept by the pass as that camera drew it, and a seek watched with that camera lands
/// on the playthrough's; any other camera rebuilds it over the window with its own.
/// </summary>
/// <remarks>
/// One client-side-animated minigun prop spinning from its first tick, its wire sequence 1 from tick 200 (its one-sequence
/// model lacks it), seen by the demo's camera until 450 and turned away from after: so the spin and the reset are made
/// before the target's window (467-600) and no frame of the window advances them. Through `FramePresenter`'s seek, playing,
/// against a playthrough one frame a tick under the same camera; the pass on its own thread over its own timeline.
/// </remarks>
public sealed class DemoCameraSeekTests
{
    private const int Target = 600;

    private const int TurnsAway = 450;

    private static readonly byte[] Bytes = SyntheticProp.Demo(
        clientSideAnimation: true,
        [.. Enumerable.Range(1, 700).Select(static tick => (tick, tick >= 200 ? 1 : 0, 0, 0))]);

    /// <summary>The demo's own camera: behind the prop looking at it, then turned around.</summary>
    private static readonly FreeCamera Sees = new() { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    private static readonly FreeCamera Away = new() { Origin = (-400f, 0f, 40f), Angles = (0f, 180f, 0f), Aspect = 16f / 9f };

    /// <summary>The control's camera: the same path a unit to the side, which draws the same and is not the demo's.</summary>
    private static readonly FreeCamera SeesBeside = new() { Origin = (-400f, 1f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    private static readonly FreeCamera AwayBeside = new() { Origin = (-400f, 1f, 40f), Angles = (0f, 180f, 0f), Aspect = 16f / 9f };

    private static FreeCamera DemoCamera(double tick) => tick < TurnsAway ? Sees : Away;

    private static DemoShot Shot(double tick) => new(DemoCamera(tick), FirstPerson: false, Followed: null);

    /// <summary>
    /// Watched with the demo's camera, a seek to 600 lands the playthrough's barrel (velocity 20, the playthrough's angle) and
    /// its sequence reset, restored from the pass's checkpoint at 399 and stepped on by the light ticks under that camera.
    /// The controls: the pass kept the playthrough's state; a seek watched with another camera lands with no spin and no
    /// reset, since its window draws neither.
    /// </summary>
    [Test]
    public void Seek_WatchedWithTheDemosCamera_LandsThePlaythroughsBarrelAndReset()
    {
        string played = Playthrough(out string at399);

        played.ShouldContain($"barrels {SyntheticProp.PropEntityIndex}=(20, ", Case.Sensitive, "the control: spun up before the window");
        played.ShouldContain($"resets {SyntheticProp.PropEntityIndex}=(1, ", Case.Sensitive, "the control: reset before the window");

        using CheckpointPass pass = new(DemoTimeline.Build(Bytes), static _ => Pipe(DemoTimeline.Build(Bytes)).Posing with { Camera = Shot }, NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();
        pass.Into.FingerprintAt(399)?.Models.ShouldBe(at399, "the pass keeps what the playthrough has at 399");

        Seek(pass, DemoCamera).ShouldBe(played);

        string other = Seek(pass, static tick => tick < TurnsAway ? SeesBeside : AwayBeside);

        other.ShouldNotBe(played, "the control: another camera's seek rebuilds over the window, which draws nothing");
        other.ShouldNotContain($"barrels {SyntheticProp.PropEntityIndex}=", Case.Sensitive);
        other.ShouldNotContain($"resets {SyntheticProp.PropEntityIndex}=", Case.Sensitive);
    }

    /// <summary>
    /// **On SourceTV another free camera is not the demo's, though both name the director's target** (B876 review 10, Fable
    /// H1): a free camera's shot carries whom the spectator view follows whatever the mode (`CameraPresenter.FollowedEntity`,
    /// `SpectatorView.Followed` → `Target` on SourceTV), so a followed entity said nothing about which free camera it is. The
    /// pass's shots and the window name the same target, 7; watched from a unit to the side the seek rebuilds with its own
    /// camera, which draws nothing. Red before the fix: the target alone made it the demo's camera, barrel and reset restored.
    /// The control: the demo's own free camera, the same target, lands the playthrough's.
    /// </summary>
    [Test]
    public void Seek_AnotherFreeCameraNamingTheDemosTarget_RebuildsWithItsOwnCamera()
    {
        const int Director = 7;
        string played = Playthrough(out _);

        using CheckpointPass pass = new(
            DemoTimeline.Build(Bytes),
            static _ => Pipe(DemoTimeline.Build(Bytes)).Posing with { Camera = static tick => Shot(tick) with { Followed = Director } },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        Seek(pass, DemoCamera, Director).ShouldBe(played, "the control: the demo's own free camera is the demo's");

        string other = Seek(pass, static tick => tick < TurnsAway ? SeesBeside : AwayBeside, Director);

        other.ShouldNotContain($"barrels {SyntheticProp.PropEntityIndex}=", Case.Sensitive);
        other.ShouldNotContain($"resets {SyntheticProp.PropEntityIndex}=", Case.Sensitive);
    }

    /// <summary>
    /// **In first person the demo's camera is judged at the shot's own tick** (B876 review 10, Fable M1): a point-of-view
    /// recorder's eyes move from entity 3 to entity 4 at tick 500, between the window's last light tick (466, where the decision
    /// is made) and the target (600). The window's view looks through 3 at 466 as the demo's camera did, so the checkpoint's
    /// barrel and reset are this view's and the seek lands the playthrough's. Red before the fix: the frame's eyes at 600 (4)
    /// against the shot's at 466 (3) called the demo's own camera another, and the window rebuilt with no spin. The control:
    /// a view that looks through 4 at 466 is another camera.
    /// </summary>
    [Test]
    public void Seek_FirstPersonWhoseEyesChangeBeforeTheTarget_IsTheDemosCameraAtTheDecisionTick()
    {
        const int Changes = 500;
        static int? Eyes(int tick) => tick < Changes ? 3 : 4;
        string played = Playthrough(out _);

        using CheckpointPass pass = new(
            DemoTimeline.Build(Bytes),
            static _ => Pipe(DemoTimeline.Build(Bytes)).Posing with
            {
                Camera = static tick => new DemoShot(DemoCamera(tick), FirstPerson: true, Followed: Eyes((int)tick)),
            },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        Seek(pass, DemoCamera, followed: Eyes(Target), firstPerson: true, followedAt: Eyes).ShouldBe(played);

        string other = Seek(pass, DemoCamera, followed: Eyes(Target), firstPerson: true, followedAt: static _ => 4);

        other.ShouldNotContain($"barrels {SyntheticProp.PropEntityIndex}=", Case.Sensitive, "the control: other eyes rebuild");
    }

    /// <summary>
    /// **A light tick under the demo's camera sets up only what can change a checkpoint's draw-dependent state** (B876 fix 8c
    /// item 1, the lead's call: the full setup made the z1800 pass four times longer): an entity the camera draws is set up when
    /// its setup could write a barrel's spin (`SpinBarrel`'s own guard: a minigun state and a `barrel` bone) or a sequence reset
    /// (`BuildBlend`'s: the sequence posed is not the wire's), and no other; one the camera does not draw is not, as a full
    /// setup would not.
    /// </summary>
    /// <param name="barrel">Whether the model has a barrel bone.</param>
    /// <param name="sequence">The wire's sequence: 1 is one the one-sequence model lacks.</param>
    /// <param name="seen">Whether the demo's camera faces the prop.</param>
    /// <returns>Whether the light tick set the prop up.</returns>
    [TestCase(true, 0, true, ExpectedResult = true)]
    [TestCase(false, 1, true, ExpectedResult = true)]
    [TestCase(false, 0, true, ExpectedResult = false)]
    [TestCase(true, 1, false, ExpectedResult = false)]
    public bool Step_UnderTheDemosCamera_SetsUpOnlyWhatAKeptStateWriterReaches(bool barrel, int sequence, bool seen)
    {
        byte[] bytes = SyntheticProp.Demo(
            clientSideAnimation: true,
            [.. Enumerable.Range(1, 20).Select(tick => (tick, sequence, 0, 0))]);
        Pipeline pipe = Pipe(DemoTimeline.Build(bytes), barrel ? Minigun : Plain);
        FreeCamera camera = seen ? Sees : Away;
        LightStep step = new(pipe.Moments, pipe.Moment, pipe.Models) { Camera = _ => new DemoShot(camera, FirstPerson: false, Followed: null) };
        System.Collections.Generic.HashSet<int> setUp = [];

        for (int tick = pipe.Posing.Timeline.FirstTick; tick <= 20; tick++)
        {
            step.Step(tick);
        }

        pipe.Moment.BonesSetUp(setUp);

        return setUp.Contains(SyntheticProp.PropEntityIndex);
    }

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
        Pipeline pipe = Pipe(DemoTimeline.Build(bytes), Plain);

        pipe.Moments.Show(1, LightStep.View(1) with { Jumps = 3 });
        pipe.Moments.PoseNow(ViewFrustum.Nothing);
        pipe.Models.JiggleJumps.ShouldBe(3, "the control: the shown moment's count");

        new LightStep(pipe.Moments, pipe.Moment, pipe.Models).Step(2);

        pipe.Models.JiggleJumps.ShouldBe(3);
    }

    /// <summary>
    /// **The demo camera's death cam aims at the recorder's corpse, and what it draws follows** (B876 fix 8d item 3): a
    /// point-of-view recorder standing at x 1000 facing +X dies at tick 5; his corpse, given at x -400, is where
    /// `CalcDeathCamView` looks over from (`GetDeathViewPosition`, `c_tf_player.cpp:7149`), so the demo's camera backs off
    /// behind it facing +X and sees a minigun at the origin, whose barrel then spins in the light ticks' kept state. The
    /// control: with no corpse the death cam looks over the recorder's own place at x 1000, the minigun behind it, and
    /// nothing spins.
    /// </summary>
    /// <param name="corpse">Whether the death cam is given his corpse.</param>
    /// <returns>Whether the light ticks spun the barrel.</returns>
    [TestCase(true, ExpectedResult = true)]
    [TestCase(false, ExpectedResult = false)]
    public bool Step_UnderTheDemosDeathCam_DrawsWhatItsCorpseAims(bool corpse)
    {
        const int Last = 40;
        DemoTimeline dying = DemoTimeline.Build(SyntheticPlayer.DemoOfADeathCam(1000f, deathTick: 5, lastTick: Last));
        DemoCamera demo = new(
            dying,
            null,
            1280,
            720,
            new ViewerSettings(),
            corpse ? static (player, tick) => player == 1 && tick >= 5 ? new ObserverRagdoll(DeathAnimation: false, new System.Numerics.Vector3(-400f, 0f, 0f)) : null : null);
        byte[] bytes = SyntheticProp.Demo(clientSideAnimation: true, [.. Enumerable.Range(1, Last).Select(static tick => (tick, 0, 0, 0))]);
        Pipeline pipe = Pipe(DemoTimeline.Build(bytes));
        LightStep step = new(pipe.Moments, pipe.Moment, pipe.Models) { Camera = tick => demo.At(tick) };

        for (int tick = pipe.Posing.Timeline.FirstTick; tick <= Last; tick++)
        {
            step.Step(tick);
        }

        DemoShot shot = demo.At(Last);

        shot.FirstPerson.ShouldBeFalse("the death cam is a third-person view");
        (shot.Camera.Origin.X < -400f).ShouldBe(corpse, $"the death cam looks over the corpse, not the recorder: {shot.Camera.Origin}");
        shot.Camera.Angles.Yaw.ShouldBe(0f, "facing +X, his eyes' yaw");

        return pipe.Models.Save().Fingerprint().Contains($"barrels {SyntheticProp.PropEntityIndex}=", StringComparison.Ordinal);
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
            NullLogger.Instance,
            NullLogger.Instance)
        {
            CameraAt = static _ => Sees,
        };

        ViewFrame Frame(double shown) =>
            new(pipe.Posing.Timeline, null, null, (int)shown, shown, true, false, null, 1280, 720, 0.016f, pipe.Posing.Timeline.IntervalPerTick, true, true, true, 2048, 50) { TransportPaused = false };

        ViewFrame Show(double shown)
        {
            pipe.Moments.Show(shown, LightStep.View((int)shown));
            return Frame(shown);
        }

        frames.ShowMomentOver(Frame(100), 100, null, Show, jumps: 1);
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
        frames.ShowMomentOver(Frame(Target), Target, null, Show, jumps: 2);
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
            NullLogger.Instance,
            NullLogger.Instance)
        {
            CameraAt = static _ => Sees,
            SkipsAcrossFrames = true,
        };

        frames.Follow(pass);

        ViewFrame Frame(double shown) =>
            new(pass.Serves, null, null, (int)shown, shown, true, false, null, 1280, 720, 0.016f, pass.Serves.IntervalPerTick, true, true, true, 2048, 50) { TransportPaused = false };

        ViewFrame Show(double shown)
        {
            pipe.Moments.Show(shown, LightStep.View((int)shown));
            return Frame(shown);
        }

        int light = 0;
        int jumps = 0;

        foreach (int target in (int[])[790, 620])
        {
            frames.ShowMomentOver(Frame(target), target, null, Show, jumps: ++jumps);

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

    /// <summary>The playthrough one frame a tick to the target, under the demo's camera: the models' kept state there, and at 399.</summary>
    private static string Playthrough(out string at399)
    {
        Pipeline played = Pipe(DemoTimeline.Build(Bytes));

        played.Moment.EntitiesOnly = true;
        played.Moments.PreRolls = true;
        at399 = string.Empty;

        for (int tick = played.Posing.Timeline.FirstTick; tick <= Target; tick++)
        {
            FreeCamera camera = DemoCamera(tick);

            played.Moments.Show(tick, LightStep.View(tick));
            played.Moments.PoseNow(camera.Frustum(), default, eye: camera.Origin);
            played.Models.TakeFiredEvents([]);

            at399 = tick == 399 ? played.Models.Save().Fingerprint() : at399;
        }

        return played.Models.Save().Fingerprint();
    }

    /// <summary>A seek to the target through `FramePresenter`, playing, following the pass, watched with <paramref name="watched"/>.</summary>
    private static string Seek(
        CheckpointPass pass, Func<double, FreeCamera> watched, int? followed = null, bool firstPerson = false, Func<int, int?>? followedAt = null)
    {
        Pipeline pipe = Pipe(pass.Serves);
        FramePresenter frames = new(
            pipe.Models,
            pipe.Moment,
            pipe.Moments,
            new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
            NullLogger.Instance,
            NullLogger.Instance,
            NullLogger.Instance)
        {
            CameraAt = watched,
            FollowedAt = followedAt,
        };

        pipe.Moment.EntitiesOnly = true;
        frames.Follow(pass);

        ViewFrame Frame(double shown) =>
            new(pass.Serves, null, null, (int)shown, shown, true, firstPerson, followed, 1280, 720, 0.016f, pass.Serves.IntervalPerTick, true, true, true, 2048, 50) { TransportPaused = false };

        frames.ShowMomentOver(
            Frame(Target),
            Target,
            null,
            shown =>
            {
                pipe.Moments.Show(shown, LightStep.View((int)shown));
                return Frame(shown);
            },
            jumps: 1);

        FreeCamera landing = watched(Target);

        pipe.Moments.PoseNow(landing.Frustum(), default, eye: landing.Origin);

        return pipe.Models.Save().Fingerprint();
    }

    private static Pipeline Pipe(DemoTimeline timeline) => Pipe(timeline, Minigun);

    private static Pipeline Pipe(DemoTimeline timeline, Func<PropModels.ModelFrames> geometry)
    {
        EntityModelSet models = new() { Geometry = _ => geometry() };
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance) { Source = new TimelineMoments(timeline) };

        moments.Hear(models);

        return new Pipeline(models, moment, moments, new Posing(timeline, models, moment, moments));
    }

    /// <summary>A one-sequence model with a barrel bone, as `MinigunBarrelWiringTests.Frames` builds it.</summary>
    internal static PropModels.ModelFrames Minigun() => Model(SyntheticSkinnedModel.WithBones("weapon_bone", "barrel"));

    /// <summary>The same model without a barrel bone, which `SpinBarrel` never turns.</summary>
    private static PropModels.ModelFrames Plain() => Model(SyntheticSkinnedModel.WithBones("weapon_bone", "stock"));

    private static PropModels.ModelFrames Model(PropModels.SkinnedModel skinned) =>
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
            Skinned: skinned)
        {
            // Bounds, so a camera turned away culls it (an empty box never culls).
            HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
        };

    private sealed record Pipeline(EntityModelSet Models, MomentScene Moment, MomentPresenter Moments, Posing Posing);
}
