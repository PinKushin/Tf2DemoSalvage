using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// What a seek rebuilds before its moment is shown, as it left the view (D214): the entities posed one frame a tick from a
/// checkpoint (D270, above Valve) and the decals' replay.
/// </summary>
/// <remarks>
/// The demo is one this file wrote (D38, D213): one player, and a temp entity late enough that the timeline spans a few
/// hundred ticks. No map is loaded, so nothing lands; asserted here is which ticks a seek shows, what is held still around
/// them and what the log lines say.
///
/// **Superseded with TF2's skip** (B876): `demo_gototick`'s frames — a HUD frame and a show per 99 packets, a skip back
/// reading from the demo's start, a retarget going on or reloading — were the forward skip until B876. Eighteen cases
/// that asserted them are deleted: `RepeatedTargetsBehindTheOldOneButAheadOfTheRead_ReloadOnce`,
/// `AnotherTargetAfterItsFramesHaveEnded_GoesOnAndLandsOnce`, `AFrameOfManyTicks_SaysTheMostBatchesItReadInAFrame`,
/// `AcrossFrames_ReadsAtMostOneBatchAFrameAndLandsOnTheTick`, `AFrameOfManyTicks_ReadsOneBatchPerTick`,
/// `AnotherTickDuringASkip_GoesOnForwardAndRestartsBackward`, `DuringAWalkToATickBetweenShownAndTarget_ReadsNoFurtherFrames`,
/// `BatchesThisFrame_…`, `TheFirstSeek_RunsAHudFrameAndAShowEveryNinetyNinePackets…`, `ASeekForward_RunsItsFramesFromTheTickAfterTheLastShown`,
/// `ASeekBack_RunsItsFramesFromTheDemosStartAgain`, `WithNoHudYet_RunsTheFramesWithoutItAndSaysSo`,
/// `HudSound_InsideASkipsFrame_IsDealtWithTheSkipAtTheFramesTickAndNotPlayed` and five of their cases' HUD-frame asserts.
/// </remarks>
public sealed class FramePresenterSeekTests
{
    private const string HudScript = "Hud.Hint";

    private static void Stamp(Seeking seeking) => seeking.Models.LightAverage.Draw(1, "model", null, default, null, [], 0f, 0f, 0f, 1d, 0, null);

    /// <summary>A skip back reloads the demo in TF2, so every instance is new (B676); a skip forward keeps them, and so does a frame behind within its tick.</summary>
    [Test]
    public void Show_ASkipBack_ForgetsTheModelsLightHistoryAndNothingForwardDoes()
    {
        Seeking seeking = new();

        seeking.Show(100d);
        Stamp(seeking);

        seeking.Show(200.75d);
        seeking.Models.LightAverage.Instances.ShouldBe(1, "a skip forward keeps them");

        seeking.Show(200.25d, jump: false);
        seeking.Models.LightAverage.Instances.ShouldBe(1, "a played frame behind within its tick keeps them");

        seeking.Show(50d);
        seeking.Models.LightAverage.Instances.ShouldBe(0);
    }

    /// <summary>Reverse play changes no jump count, and going back behaves as a reload, or each model holds its light until forward play passes the old time.</summary>
    [Test]
    public void Show_ReversePlayWithNoJump_ForgetsTheModelsLightHistory()
    {
        Seeking seeking = new();

        seeking.Show(100d);
        seeking.Show(120d, jump: false);
        Stamp(seeking);

        seeking.Show(119d, jump: false);

        seeking.Models.LightAverage.Instances.ShouldBe(0);
    }

    /// <summary>A pre-roll's own shows return before the decision, so what clears a jump back is the outer call, before its first show.</summary>
    [Test]
    public void Show_AJumpBack_HasClearedBeforeItsPreRollsFirstShow()
    {
        Seeking seeking = new();
        List<int> during = [];

        seeking.Show(500d);
        Stamp(seeking);
        seeking.InShow = () => during.Add(seeking.Models.LightAverage.Instances);

        seeking.Show(300d);

        during.ShouldNotBeEmpty("the instrument: the pre-roll ran");
        during.ShouldAllBe(static count => count == 0);
    }

    private static readonly DemoTimeline Timeline = DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
        [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
        [],
        [],
        [],
        new SyntheticEffects.Effect(900, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)))));

    /// <summary>A frame presenter with its parts in reach, and everything a seek calls back recorded.</summary>
    private sealed class Seeking
    {
        public Seeking(bool scripts = true)
        {
            Moment = new MomentScene(Models, new ViewmodelScene(), NullLogger.Instance);
            Moments = new MomentPresenter(Moment, new FrameLedger(), NullLogger.Instance);
            Sound = new SoundPresenter(
                new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance),
                new ActiveLoops(),
                static _ => null,
                Audio);

            if (scripts)
            {
                byte[] manifest = Encoding.UTF8.GetBytes("\"game_sounds_manifest\"\n{\n\t\"precache_file\" \"scripts/test.txt\"\n}\n");
                byte[] script = Encoding.UTF8.GetBytes($"\"{HudScript}\"\n{{\n\t\"channel\" \"CHAN_STATIC\"\n\t\"wave\" \"ui/hint.wav\"\n}}\n");

                Sound.Scripts = SoundScriptCatalog.Load(path => path switch
                {
                    "scripts/game_sounds_manifest.txt" => manifest,
                    "scripts/test.txt" => script,
                    _ => null,
                });
            }

            Frames = new FramePresenter(Models, Moment, Moments, Sound, Render, NullLogger.Instance, Audio);
        }

        public EntityModelSet Models { get; } = new();

        public MomentScene Moment { get; }

        public MomentPresenter Moments { get; }

        public SoundPresenter Sound { get; }

        public RecordingLogger Render { get; } = new();

        public RecordingLogger Audio { get; } = new();

        public FramePresenter Frames { get; }

        /// <summary>Every tick the seek asked the window to show, in order.</summary>
        public List<double> Shown { get; } = [];

        /// <summary>What was held still each time the window was asked to show a tick.</summary>
        public List<(bool Corpses, bool EntitiesOnly, bool SimulatesOnly, bool PlayersOnly, bool WalksEvents, bool Replaying)> Held { get; } = [];

        /// <summary>Called each time the window is asked to show a tick, for a test that reads the presenter there.</summary>
        public Action? InShow { get; set; }

        /// <summary>A tick whose show throws, once, for a test of what a failure mid-rebuild leaves; null for none.</summary>
        public int? ThrowAt { get; set; }

        /// <summary>Whether the models were told the frame covers no demo time, each time the window was asked to show a tick.</summary>
        public List<bool> Paused { get; } = [];

        private int _jumps;

        /// <summary>A render queue the seek is given, or null for none (B581).</summary>
        public Render.QueuedRenderThread? Queue { get; init; }

        /// <summary>Whether a frame was in flight on <see cref="Queue"/> each time a tick was shown.</summary>
        public List<bool> InFlight { get; } = [];

        /// <summary>Shows a moment; <paramref name="jump"/> is whether the transport jumped there, which is what a skip is (D221).</summary>
        public void Show(double tick, IDecalUpload? device = null, double demoFrameSeconds = 0d, bool jump = true) =>
            Frames.ShowMomentOver(
                Frame(tick, demoFrameSeconds),
                tick,
                device,
                shown =>
                {
                    if (ThrowAt is { } failing && (int)shown == failing)
                    {
                        ThrowAt = null;
                        throw new InvalidOperationException("the window failed to show " + shown);
                    }

                    InFlight.Add(Queue?.InFlight ?? false);
                    Shown.Add(shown);
                    Held.Add((Models.HoldsCorpses, Moment.EntitiesOnly, Models.SimulatesOnly, Moments.PlayersOnly, Models.WalksEvents, Frames.Replaying));
                    Paused.Add(Models.Paused);
                    InShow?.Invoke();

                    return Frame(shown, demoFrameSeconds);
                },
                jump ? ++_jumps : _jumps,
                Queue);

        /// <summary>The demo the window has open.</summary>
        public DemoTimeline Demo { get; set; } = Timeline;

        /// <summary>The transport as the last show gave it, which a step's frame states as production's does (step 2a review 9).</summary>
        private bool _transportPaused = true;

        private ViewFrame Frame(double shown, double demoFrameSeconds)
        {
            _transportPaused = demoFrameSeconds == 0d;

            return new(Demo, null, null, (int)shown, shown, demoFrameSeconds > 0d, false, null, 1280, 720, 0.016f, demoFrameSeconds, true, true, true, 2048, 50) { TransportPaused = _transportPaused };
        }

        /// <summary>One frame's step of the seek: the host's frame over the open demo.</summary>
        public bool Step() =>
            Frames.StepSkip(new ViewFrame(Demo, null, null, 0, 0d, false, false, null, 1280, 720, 0f, 0d, true, true, true, 2048, 50) { TransportPaused = _transportPaused });
    }

    /// <summary>
    /// **A seek's pre-roll shows skip frames and its landing does not** (review 5, Sonnet, Fable, GLM; D270): the render
    /// frames a pre-roll spans take no loader step of their own, since its ticks step on the demo's clock, and the landing is
    /// the playthrough's frame at the target, which does. The control: the pre-roll's shows are skip frames.
    /// </summary>
    [Test]
    public void ShowMomentOver_ASeekAcrossFrames_ShowsSkipFramesUntilTheLanding()
    {
        Seeking seek = new();
        List<bool> skipFrames = [];
        seek.InShow = () => skipFrames.Add(seek.Moments.ShowsSkipFrames);

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);

        while (seek.Frames.Skipping)
        {
            seek.Step();
        }

        skipFrames.ShouldSatisfyAllConditions(
            () => skipFrames.Count.ShouldBeGreaterThan(1, "the control: a pre-roll and a landing"),
            () => skipFrames[..^1].ShouldAllBe(shown => shown, "the pre-roll's"),
            () => skipFrames[^1].ShouldBeFalse("the landing's"),
            () => seek.Shown[^1].ShouldBe(500d),
            () => seek.Moments.ShowsSkipFrames.ShouldBeFalse("after the landing"));
    }

    /// <remarks>
    /// A second demo opened during a seek is not a new target for it: its ticks are another recording's, and what the pre-roll
    /// posed is not its history.
    /// </remarks>
    [Test]
    public void ShowMomentOver_AnotherDemoDuringASeek_DropsItsPreRollAndSeeksInTheNewOne()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Step();

        seek.Demo = DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
            [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
            [],
            [],
            [],
            new SyntheticEffects.Effect(900, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)))));
        seek.Show(300d);

        seek.Frames.Skipping.ShouldBeTrue("the new demo's own seek");

        while (seek.Frames.Skipping)
        {
            seek.Step();
        }

        seek.Shown[^1].ShouldBe(300d, "the moment asked of the new demo is shown");
        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} {500 - Timeline.FirstTick} ticks before 500 ").ShouldBe(0, "the old pre-roll never landed");
        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} {300 - seek.Demo.FirstTick} ticks before 300 ").ShouldBe(1, "from the new demo's start");
    }

    /// <summary>The close and load paths' call: `RenderFrame` steps nothing during a map read, so nothing else would end the seek.</summary>
    [Test]
    public void DropSkip_DuringASeek_LandsNothingAndHoldsNothing()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Step();
        seek.Models.HoldsCorpses.ShouldBeTrue("the control: the pre-roll holds them");

        seek.Frames.DropSkip();

        seek.Frames.Skipping.ShouldBeFalse();
        seek.Render.Count(FramePresenter.RewindRebuiltLine).ShouldBe(0);
        (seek.Models.HoldsCorpses, seek.Models.WalksEvents).ShouldBe((false, true));
        seek.Step().ShouldBeFalse("nothing is left to step");
    }

    /// <summary>
    /// A jump during a seek's pre-roll starts again for its own tick (D270: every seek poses from a checkpoint, so nothing of
    /// the one under way is owed); the next played tick is no skip of its own, and there is one landing (D221).
    /// </summary>
    [Test]
    public void ShowMomentOver_APlayedTickAfterASecondJumpLands_IsNoSecondSkip()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Step();
        seek.Show(600d);
        seek.Frames.FinishSkip();

        seek.Show(601d, jump: false);

        seek.Frames.Skipping.ShouldBeFalse("a played tick starts no seek");
        seek.Frames.Skip.ShouldNotBeNull().Skipped.ShouldBeFalse();
        seek.Render.Count(FramePresenter.RewindRebuiltLine).ShouldBe(1);
        seek.Render.Count($"ticks before 600 ").ShouldBe(1);
        seek.Shown[^1].ShouldBe(601d);
    }

    /// <remarks>
    /// The frame drawn between pre-roll batches shows nothing of its own (B876 review 8, item 3: it showed the tick posed last,
    /// whose pose advanced what only a bone setup advances), and corpses stay held and events unwalked until the landing (B708).
    /// </remarks>
    [Test]
    public void StepSkip_TheFrameBetweenBatches_ShowsNothingWithCorpsesHeldAndEventsNotWalked()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Step();

        seek.Frames.Skipping.ShouldBeTrue("the control: between batches");
        seek.Shown.ShouldBeEmpty("its light ticks show nothing, and the frame shows nothing of its own");
        (seek.Models.HoldsCorpses, seek.Models.WalksEvents).ShouldBe((true, false), "held for the pose that follows it in the camera stage");

        seek.Frames.FinishSkip();

        (seek.Models.HoldsCorpses, seek.Models.WalksEvents).ShouldBe((false, true), "released at the landing");
        seek.Held[^1].ShouldBe((false, false, false, false, true, false));
    }

    /// <summary>
    /// `RenderPlayerSprites` runs on every frame a skip draws (viewrender.cpp:2140, B549): a seek's frame, which hands the
    /// device no particles of its own, still tells it the player sprites.
    /// </summary>
    [Test]
    public void DrawOver_ASeeksFrame_StillHandsTheDeviceThePlayerSprites()
    {
        Seeking seek = new();
        FakeFrameDevice device = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(150d, device: new FakeFrameDevice());
        seek.Step();
        seek.Frames.Skipping.ShouldBeTrue("the control: a seek under way");

        seek.Frames.DrawOver(
            new ViewFrame(seek.Demo, null, null, 150, 150d, false, false, null, 1280, 720, 0.016f, 0d, true, true, true, 2048, 50) { TransportPaused = true },
            new FreeCamera(),
            device);

        (device.PlayerSprites.Count, device.Particles.ShouldHaveSingleItem().Count).ShouldBe((1, 0));
    }

    /// <summary>
    /// **No effects on a seek's frames, in any view** (D221, B708; Fable review, B734): the sky's and the monitors' are
    /// cleared as the main view's and the water views' are, rather than kept from the frame before the seek.
    /// </summary>
    [Test]
    public void DrawOver_ASeeksFrame_ClearsTheSkysAndTheMonitorsParticles()
    {
        Seeking seek = new();
        FakeFrameDevice device = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(150d, device: new FakeFrameDevice());
        seek.Step();
        seek.Frames.Skipping.ShouldBeTrue("the control: a seek under way");

        seek.Frames.DrawOver(
            new ViewFrame(seek.Demo, null, null, 150, 150d, false, false, null, 1280, 720, 0.016f, 0d, true, true, true, 2048, 50) { TransportPaused = true },
            new FreeCamera(),
            device);

        device.SkyParticles.ShouldHaveSingleItem().ShouldBeEmpty();
        device.MonitorParticles.ShouldHaveSingleItem().ShouldBeEmpty();
    }

    /// <remarks>A paused seek's pre-roll walks its events, as playing through does; the landing's frame has the pause's frametime (B541).</remarks>
    [Test]
    public void StepSkip_ASeekWhilePausedAcrossFrames_WalksItsPreRollAndLandsPaused()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);

        while (seek.Frames.Skipping)
        {
            seek.Step();
        }

        seek.Shown[^1].ShouldBe(500d);
        seek.Paused[^1].ShouldBeTrue("the frame it lands on has the flag's frametime");
        seek.Paused.ShouldContain(false, "the pre-roll's ticks do not");
        seek.Models.Paused.ShouldBeTrue();
    }

    /// <summary>
    /// Rewind is the owner's addition above the engine (D246). B504 made it read from tick 0 with nobody told; this test holds what
    /// came before: a step back never poses from the demo's start once checkpoints are kept — its shows are its window's.
    /// </summary>
    [Test]
    public void Rewind_AShortStepBack_ShowsNoMoreThanItsWindow()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Shown.Clear();

        seek.Show(490d);
        seek.Frames.FinishSkip();

        seek.Shown.ShouldAllBe(tick => tick >= 490 - SceneCheckpoints.PreRollTicks, "a step back shows only its window");
        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} {490 - 267} ticks before 490 ").ShouldBe(1, "posed from the checkpoint at 266");
        seek.Shown[^1].ShouldBe(490d);
    }

    /// <remarks>
    /// **A rewind rebuilds what playing accumulated in its entities** (B527, `docs/memory/a-seek-rebuilds-what-playing-accumulated.md`):
    /// a transition fading out, the animation-event walk, the minigun's barrel speed and the duck jump are each built frame by frame, and
    /// each forgets its past within a second. So a rewind forgets every entity's state and poses the two seconds before its target from
    /// the timeline — entities only, events walked and not dealt, no demo read (D246) — then shows the target. Since D270 the window
    /// starts after the newest checkpoint a pre-roll back (266, kept by the seek to 500), which here is the two seconds before 400.
    /// </remarks>
    [Test]
    public void Rewind_AStepBack_PosesTheTwoSecondsBeforeItsTargetSilently()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Shown.Clear();
        seek.Held.Clear();

        seek.Show(400d);
        seek.Frames.FinishSkip();

        seek.Shown[^1].ShouldBe(400d);

        List<double> preRoll = seek.Shown[..^1];

        // A paused seek's window ends on its target, the played frame before the paused landing (review 7 C).
        preRoll.ShouldBe([.. Enumerable.Range(400 - SceneCheckpoints.PreRollTicks, SceneCheckpoints.PreRollTicks + 1).Select(static tick => (double)tick)]);
        // The window's shows set bones up as played frames do (B876 review 7 A).
        seek.Held[..^1].ShouldAllBe(held => held.EntitiesOnly && !held.SimulatesOnly && held.WalksEvents && held.Corpses);

        // Everything put back as it was before the rewind: the target is shown whole, walking its events, its corpses stepped.
        seek.Held[^1].ShouldBe((false, false, false, false, true, false), "the target is shown with nothing held");
    }

    /// <summary>
    /// **A seek poses on from the newest checkpoint at least a pre-roll back** (D270, above Valve), light up to its target's
    /// own window and through the window's show over it (D271): the seek to 500 posed every tick from the demo's first, light to
    /// 366, and kept 133 and 266 — a light tick keeps a checkpoint, a window's does not; the rewind to 450 restores 266 — the
    /// newest at or before 450 − 133 — and poses 267 to 449 (183 ticks, not the 133 of the two seconds before it), the window
    /// showing 317 to 449. The forward seek to 900 then restores 266 again, poses 267 to 899 and keeps 399, 532 and 665 on the
    /// way, showing 767 to 899.
    /// </summary>
    [Test]
    public void Seek_AfterCheckpointsWereKept_PosesOnFromTheNewestAtLeastAPreRollBack()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Frames.Checkpoints.ShouldBe(2, "the control: the first seek's light ticks kept 133 and 266");
        seek.Shown.Clear();

        seek.Show(450d);
        seek.Frames.FinishSkip();

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 183 ticks before 450 ").ShouldBe(1, "posed from 267, after the checkpoint at 266");
        // Paused: the window runs through the target, then the landing (review 7 C).
        seek.Shown.ShouldBe([.. Enumerable.Range(317, 450 - 317 + 1).Select(static tick => (double)tick), 450d]);

        seek.Shown.Clear();
        seek.Show(900d);
        seek.Frames.FinishSkip();

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 633 ticks before 900 ").ShouldBe(1, "posed from 267 again");
        seek.Frames.Checkpoints.ShouldBe(5, "399, 532 and 665 kept by its light ticks");
        seek.Shown.TakeLast(135).ShouldBe([.. Enumerable.Range(767, 900 - 767 + 1).Select(static tick => (double)tick), 900d]);
    }

    /// <remarks>
    /// **The window draws the tick being posed while a rewind rebuilds** (B727): `Skipping` is what `ViewerSession.TickOfThisFrame`
    /// reads to take the shown tick rather than the transport's, so a first-person view, the followed entity and the fog of each
    /// pre-roll tick are that tick's, not the target's against earlier players. False again for the target's own show.
    /// </remarks>
    [Test]
    public void Rewind_EachPreRollShow_IsSkippingAndTheTargetsIsNot()
    {
        Seeking seek = new();
        List<bool> skipping = [];

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Shown.Clear();
        seek.InShow = () => skipping.Add(seek.Frames.Skipping);

        seek.Show(400d);
        seek.Frames.FinishSkip();

        // Paused: the window runs through the target, then the landing (review 7 C).
        seek.Shown.Count.ShouldBe(SceneCheckpoints.PreRollTicks + 2, "the control: the pre-roll ran");
        skipping[..^1].ShouldAllBe(static skipped => skipped);
        skipping[^1].ShouldBeFalse();
        seek.Frames.Skipping.ShouldBeFalse();
    }

    /// <remarks>
    /// **A backward scrub drag jumps on every event** (`OnScrubbed`), and a whole pre-roll cost 230 ms a rewind on f12 mid-match
    /// (`docs/measurements/2026-11-13-b727-rewind-rebuild-cost.md`), so the rebuild spreads over drawn frames (B708): no
    /// event poses more than a frame's ticks, a new jump starts the rebuild again for its own target, and only the tick the drag stops on
    /// is posed through its whole window (B527) before it is shown.
    /// </remarks>
    [Test]
    public void Rewind_ADragBackOverFrames_PosesAFramesTicksAnEventAndTheLastTargetsWholeWindow()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Shown.Clear();

        List<int> perEvent = [];

        foreach (double target in (double[])[450d, 430d, 410d])
        {
            int before = seek.Shown.Count;

            seek.Show(target);
            seek.Step();
            perEvent.Add(seek.Shown.Count - before);
        }

        perEvent.ShouldAllBe(static shown => shown <= FramePresenter.RewindTicksPerFrame + 1, "an event and its frame pose at most a frame's ticks, and draw one");
        seek.Frames.Skipping.ShouldBeTrue("the control: the last target has not landed in one frame");

        seek.Frames.FinishSkip();

        int posed = seek.Shown.LastIndexOf(410d - SceneCheckpoints.PreRollTicks);

        // A drawn frame between two batches shows the tick its batch posed last, so the window's ticks repeat but never go back.
        seek.Shown[posed..].ShouldBeInOrder();
        seek.Shown[posed..].Distinct().ShouldBe([.. Enumerable.Range(410 - SceneCheckpoints.PreRollTicks, SceneCheckpoints.PreRollTicks + 1).Select(static tick => (double)tick)]);
        seek.Held[^1].ShouldBe((false, false, false, false, true, false), "the target is shown with nothing held");
        seek.Frames.Skipping.ShouldBeFalse();
    }

    /// <summary>
    /// A drag that turns forward while a rebuild is part way drops it and poses the forward target from a checkpoint (D270):
    /// nothing of the dropped rebuild is owed, since the forward target's own pre-roll starts from a checkpoint's whole state.
    /// Before B876 the rebuild landed first and a skip walked forward from its target.
    /// </summary>
    [Test]
    public void Rewind_AForwardJumpDuringARebuild_DropsItAndPosesTheForwardTarget()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Shown.Clear();
        seek.Show(400d);
        seek.Step();
        seek.Frames.Skipping.ShouldBeTrue("the control: the rebuild is part way");

        seek.Show(650d);
        seek.Frames.FinishSkip();

        seek.Shown.ShouldNotContain(400d, "the dropped rebuild never landed");
        seek.Shown[^1].ShouldBe(650d);
        seek.Render.Count("ticks before 400 ").ShouldBe(0);
        seek.Render.Count("ticks before 650 ").ShouldBe(1);
    }

    /// <summary>
    /// A batch whose show throws leaves no rewind behind: the corpses, the event walk and the entities-only show are all put back, so
    /// the next show is a whole one rather than a viewer wedged holding them (review of B727).
    /// </summary>
    [Test]
    public void Rewind_AShowThatThrowsMidRebuild_DropsItWithEveryFlagPutBack()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Show(400d);
        seek.Frames.Skipping.ShouldBeTrue("the control: the rebuild is under way");
        seek.ThrowAt = 400 - SceneCheckpoints.PreRollTicks + 2;

        Should.Throw<InvalidOperationException>(() => seek.Step());

        seek.Frames.Skipping.ShouldBeFalse();
        (seek.Models.HoldsCorpses, seek.Moment.EntitiesOnly, seek.Models.SimulatesOnly, seek.Models.WalksEvents).ShouldBe((false, false, false, true));
        seek.Shown.Clear();

        seek.Show(300d, jump: false);

        seek.Shown.ShouldBe([300d], "a show after it is the tick alone, with no rebuild left to land");
    }

    /// <summary>
    /// A repaint of the target while the rebuild runs waits for the landing, and a pause taken there holds: the landing shows the
    /// target with the pause its last frame gave, not the one the jump had (review of B727; `Paused` is per frame, B541).
    /// </summary>
    [Test]
    public void Rewind_APausedRepaintOfItsTarget_WaitsAndLandsPaused()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d, demoFrameSeconds: 0.015);
        seek.Frames.FinishSkip();
        seek.Show(400d, demoFrameSeconds: 0.015);
        seek.Step();

        int before = seek.Shown.Count;

        seek.Show(400d, demoFrameSeconds: 0d, jump: false);

        seek.Shown.Count.ShouldBe(before, "a repaint of the target shows nothing until the landing");
        seek.Frames.Skipping.ShouldBeTrue();

        seek.Frames.FinishSkip();

        seek.Shown[^1].ShouldBe(400d);
        seek.Paused[^1].ShouldBeTrue("the landing shows the pause the last frame gave");
    }

    /// <summary>A step back that is no jump — reverse play, one tick a frame — rebuilds nothing: only a jump is a seek (D221).</summary>
    [Test]
    public void Rewind_ReversePlayWithNoJump_PosesOnlyItsOwnTick()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Shown.Clear();

        seek.Show(499d, jump: false);

        seek.Shown.ShouldBe([499d]);
    }

    /// <summary>A step back during a forward seek is a rewind too, and the seek it interrupts is dropped.</summary>
    [Test]
    public void Rewind_DuringAForwardSeek_ShowsItsTick()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Frames.FinishSkip();
        seek.Show(600d);
        seek.Step();

        seek.Show(400d);
        seek.Frames.FinishSkip();

        seek.Frames.Skipping.ShouldBeFalse();
        seek.Shown[^1].ShouldBe(400d);
        seek.Render.Count("ticks before 600 ").ShouldBe(0, "the forward seek never landed");
    }

    [Test]
    public void ShowMomentOver_TheSameTickAgainDuringASeek_DoesNoWorkOfItsOwn()
    {
        Seeking seek = new();

        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(500d);
        seek.Step();

        int shown = seek.Shown.Count;

        seek.Show(500d, jump: false);
        seek.Show(500d, jump: false);

        seek.Shown.Count.ShouldBe(shown, "a repaint asks again; only the frame's step poses");
    }

    /// <remarks>
    /// `C_BaseAnimating::Simulate` walks events only `if ( gpGlobals->frametime != 0.0f )` (`c_baseanimating.cpp:5162`). A seek
    /// made while paused poses its pre-roll as the playthrough played it, walking events, and not the frame it lands on (B541).
    /// </remarks>
    [Test]
    public void ShowMomentOver_ASeekWhilePaused_WalksEventsOnItsPreRollAndNotOnTheMoment()
    {
        Seeking seek = new();

        seek.Show(500d);

        seek.Paused.Count.ShouldBeGreaterThan(2, "the control: the seek showed its pre-roll");
        seek.Paused.Take(seek.Paused.Count - 1).Distinct().ShouldBe([false], "the playthrough was not paused");
        seek.Paused[^1].ShouldBeTrue("the frame the seek lands on is a paused frame: frametime zero");
    }

    /// <remarks>
    /// **A seek drains the render thread before its pre-roll poses** (B581, B585): the poses rewrite the bones, flex and
    /// instance lists the frame in flight draws. Deterministic: the in-flight draw is held on a gate only the drain opens,
    /// so a show before the drain sees the frame in flight however fast the machine is.
    /// </remarks>
    /// <param name="scripts">Whether the sound presenter has a catalog: no difference since D270, which reads no skip frame.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ShowMomentOver_ASeekInModeTwo_DrainsBeforeItsPreRoll(bool scripts)
    {
        using System.Threading.ManualResetEventSlim gate = new();
        using Render.QueuedRenderThread queue = new() { Mode = Render.MaterialThreadMode.QueuedThreaded };
        string? drainedBy = null;

        queue.Waiting = caller =>
        {
            drainedBy ??= caller;
            gate.Set();
        };

        try
        {
            Seeking seek = new(scripts) { Queue = queue };

            queue.Submit(gate.Wait);
            seek.Show(500d, device: new FakeFrameDevice());

            seek.Render.Count("model decals: a seek to 500 replayed ticks ").ShouldBe(1, "the control: the decals replayed");
            seek.InFlight.ShouldAllBe(inFlight => !inFlight);
            drainedBy.ShouldBe("BeginRebuild");
        }
        finally
        {
            gate.Set();
        }
    }

    [Test]
    public void ShowMomentOver_WhilePlaying_WalksEventsOnTheMoment()
    {
        Seeking seek = new();

        seek.Show(500d, demoFrameSeconds: 0.015d);

        seek.Paused.Distinct().ShouldBe([false]);
    }

    /// <remarks>The pose comes after the show, so what the seek leaves set is what the landing frame's pose reads.</remarks>
    [Test]
    public void ShowMomentOver_ASeekWhilePaused_LeavesTheModelsPausedForTheMomentsPose()
    {
        Seeking seek = new();

        seek.Show(500d, demoFrameSeconds: 0.015d);
        seek.Show(900d);

        seek.Models.Paused.ShouldBeTrue();
    }

    [Test]
    public void ShowMomentOver_APreRollsShows_AreShownWithCorpsesHeldAndOnlyEntitiesSimulatedAndTheMomentIsNot()
    {
        Seeking seek = new();

        seek.Show(500d);

        // The window's shows set bones up as played frames do, so not SimulatesOnly (B876 review 7 A).
        seek.Held.Take(seek.Held.Count - 1).Distinct()
            .ShouldBe([(true, true, false, false, true, false)], "every window show: HoldsCorpses, EntitiesOnly, its bones set up");
        seek.Held[^1].ShouldBe((false, false, false, false, true, false), "and the moment itself is shown with nothing held");
    }

    [Test]
    public void ShowMomentOver_TheNextTick_IsNoSkip()
    {
        Seeking seek = new();

        seek.Show(500d);
        seek.Shown.Clear();
        seek.Show(501d, jump: false);

        seek.Shown.ShouldBe([501d]);
        seek.Frames.Skip.ShouldNotBeNull().Skipped.ShouldBeFalse();
    }

    /// <remarks>A jump that lands on the tick already shown is a skip all the same, and its readers see it (D221).</remarks>
    [Test]
    public void ShowMomentOver_ASeekToTheTickShown_IsASkip()
    {
        Seeking seek = new();

        seek.Show(500d);
        int skips = seek.Frames.Skip.ShouldNotBeNull().Skips;

        seek.Show(500d);

        seek.Frames.Skip.ShouldNotBeNull().Skips.ShouldBe(skips + 1);
    }

    /// <remarks>
    /// **A played frame is never a skip, however many ticks it covers** (D221): `Host_FilterTime` (engine.dll
    /// x64 `0x1801a1920`) clamps a demo frame's time to 0.1 s times the timescale, and only `demo_gototick` skips. At 8x a
    /// slow frame covers many ticks; it plays them.
    /// </remarks>
    [Test]
    public void ShowMomentOver_APlayedFrameCoveringThousandsOfTicks_IsNoSkip()
    {
        Seeking seek = new();

        seek.Show(100d);
        seek.Shown.Clear();
        seek.Show(2600d, jump: false);

        seek.Shown.ShouldBe([2600d]);
        seek.Frames.Skip.ShouldNotBeNull().Skipped.ShouldBeFalse();
    }

    /// <summary>
    /// The first seek poses every tick from the start, then the moment (D270), with or without sound scripts — light, keeping
    /// 133 and 266, up to the target's own window, which the window shows (D271). Before B876 a seek with scripts walked TF2's
    /// skip frames first.
    /// </summary>
    /// <param name="scripts">Whether the sound presenter has a catalog.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ShowMomentOver_TheFirstSeek_PosesEveryTickFromTheStartThenShowsTheMoment(bool scripts)
    {
        Seeking seek = new(scripts);

        seek.Show(500d);

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} {500 - Timeline.FirstTick} ticks before 500 ").ShouldBe(1);
        seek.Frames.Checkpoints.ShouldBe(2);
        // Paused: the window runs through the target, then the landing (review 7 C).
        seek.Shown.ShouldBe([.. Enumerable.Range(500 - SceneCheckpoints.PreRollTicks, SceneCheckpoints.PreRollTicks + 1).Select(static tick => (double)tick), 500d]);
    }

    /// <summary>
    /// A landing that adopts its pre-roll's deck has its frame's emitted sounds dealt, not started (`DealRebuiltLanding`), so
    /// the crit-boost loops hold their changes for the frame after (B903 review 14-15). Without scripts no deck is adopted
    /// and the sound presenter starts them as ever — the control.
    /// </summary>
    /// <param name="scripts">Whether the sound presenter has a catalog.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ShowMomentOver_ASeekLandingItsDeck_HoldsTheCritPowerLoops(bool scripts)
    {
        Seeking seek = new(scripts);

        // A pre-roll deals only with a schedule to deal from (`PreRollDeals`); without scripts it has none either way.
        seek.Sound.Schedule = new SoundSchedule([]);
        seek.Show(500d);

        seek.Frames.CritPowerLanding.ShouldBe(scripts);
    }

    /// <summary>A HUD sound asked for while a seek's pre-roll shows is neither played nor dealt there (D246): it is at a tick before the target.</summary>
    [Test]
    public void HudSound_DuringAPreRoll_IsNotPlayed()
    {
        Seeking seek = new();
        int asked = 0;

        seek.InShow = () =>
        {
            asked++;
            seek.Frames.HudSound(12345, HudScript, hudReplaying: false);
        };
        seek.Show(500d);

        asked.ShouldBeGreaterThan(1, "the control: the pre-roll showed");
        seek.Sound.Emitted.Count.ShouldBe(1, "the landing's show only, outside the pre-roll");
    }

    [Test]
    public void HudSound_OutsideASkip_IsEmittedAtTheTransportsTick()
    {
        Seeking seek = new();

        seek.Frames.HudSound(321, HudScript, hudReplaying: false);

        SceneSound sound = seek.Sound.Emitted.ShouldHaveSingleItem();

        sound.Name.ShouldBe("ui/hint.wav");
        sound.Tick.ShouldBe(321);
    }

    [Test]
    public void HudSound_WhileTheHudHandlesASeeksReplayedEvents_IsSilent()
    {
        Seeking seek = new();

        seek.Frames.HudSound(321, HudScript, hudReplaying: true);

        seek.Sound.Emitted.ShouldBeEmpty();
    }

    [Test]
    public void ShowMomentOver_WithADevice_HasTheDecalsReplayTheSeekAndLeavesNothingHeld()
    {
        Seeking seek = new();
        FakeFrameDevice device = new();

        seek.Show(500d, device: device);

        // No map, so the decals pose no tick; what they were asked and what is left afterwards is all there is to see.
        seek.Render.Count("model decals: a seek to 500 replayed ticks ").ShouldBe(1);
        seek.Render.Count("posing 0 of them").ShouldBe(1);
        seek.Frames.Replaying.ShouldBeFalse();
        seek.Held[^1].ShouldBe((false, false, false, false, true, false), "the moment itself is shown with nothing held");
        (seek.Models.HoldsCorpses, seek.Moments.PlayersOnly, seek.Models.PlayersOnly, seek.Models.WalksEvents).ShouldBe((false, false, false, true));
    }
}
