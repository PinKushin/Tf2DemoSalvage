using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Sampling a moment and handing it to the scene.</summary>
/// <remarks>
/// **This was `MainForm.ShowMoment`, and it had no tests because it could not have any.** Sampling
/// went straight through a `DemoTimeline`, whose constructor is private and whose `Build` takes the
/// bytes of a real file — so reaching this code meant shipping a demo into the test project and
/// launching a window. `IMomentSource` is what makes the stub below possible.
/// </remarks>
public sealed class MomentPresenterTests
{
    [Test]
    public void Show_WithNoDemoOpen_DoesNothing()
    {
        // The render loop calls this without asking whether a demo is open — a resize or a repaint
        // arrives before anything is loaded — so the quiet path is the common one.
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);

        presenter.Show(tick: 100, View());

        source.PlayerCalls.ShouldBe(0);
    }

    [Test]
    public void Show_WithASource_SamplesAtTheTickItWasGiven()
    {
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(tick: 123.5, View());

        source.PlayerCalls.ShouldBe(1);
        source.PropCalls.ShouldBe(1);
        source.LastTick.ShouldBe(123.5);
    }

    /// <remarks>
    /// **`engine-&gt;IsPaused()` clears `s_bInterpolate` for every entity at once**
    /// (`c_baseentity.cpp:3226`), and `BaseInterpolatePart1` then calls `MoveToLastReceivedPosition`
    /// (`:2845`). Only the window knows whether someone pressed pause, so the sampler can only obey
    /// it if the presenter carries it — and a `--shot` capture is a paused frame, which is how B397
    /// came to compare an airborne soldier against a landed one.
    /// </remarks>
    [Test]
    public void Show_WhenPaused_TellsTheSourceNotToInterpolate()
    {
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(tick: 123.5, View() with { Playing = false });

        source.LastPropsInterpolating.ShouldBe(false);
        source.LastPlayersInterpolating.ShouldBe(false);
    }

    /// <summary>
    /// **A paused frame's build steps the loader frozen** (D283 group D review 4, Fable F2, Gemini; D279): the build's own
    /// step (a seek's landing, paused) holds back what it finishes, as the render frame's paused step does. A skip's frames
    /// run whatever the transport says, and a played frame draws what it finishes. Each case asserts the scene's flag the
    /// build reads (`MomentScene.Pack`), which `ModelLoaderTests` proves holds a load back.
    /// </summary>
    /// <param name="playing">Whether the transport plays.</param>
    /// <param name="skipping">Whether a skip's frames are shown.</param>
    /// <param name="frozen">Whether the build steps the loader frozen.</param>
    [TestCase(false, false, true, TestName = "Show_PausedFrame_StepsLoadsFrozen")]
    [TestCase(true, false, false, TestName = "Show_PlayedFrame_StepsLoadsLive")]
    [TestCase(false, true, false, TestName = "Show_PausedSkipFrame_StepsLoadsLive")]
    public void Show_AFrame_StepsLoadsFrozenOnlyWhenPaused(bool playing, bool skipping, bool frozen)
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene scene);
        presenter.Source = new StubSource();
        presenter.ShowsSkipFrames = skipping;

        presenter.Show(11.5, View() with { Playing = playing });

        scene.LoadsFrozen.ShouldBe(frozen);
    }

    /// <remarks>
    /// **The viewer's pause and its resume reach the source before it samples** (B880 review 15, item 7): playing at 10,
    /// paused at 11.5 (the whole tick 11 held), resumed at 13.25 and playing on at 14 — the resume stands. **Its end is
    /// the tick after the held one, 12, not the first frame drawn, 13** (review 16, item 3b): the paused frame read through
    /// 11, so an arrival at 12 is the first a later frame latches.
    /// </remarks>
    [Test]
    public void Show_APauseAndAResume_HandTheSourceTheHeldFrameAndTheTickAfterIt()
    {
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(10, View());
        presenter.Show(11.5, View() with { Playing = false });
        presenter.Show(13.25, View());
        presenter.Show(14, View());

        source.ViewerPauses.ShouldBe([null, null, 12, 12]);
    }

    /// <remarks>
    /// **A frame a server pause stops hands the server's own end** (B880 review 17, item 3, reverting review 16's 3a): paused
    /// by the server from 11 to 13, the view arrives not playing on frame 12, so the first running frame hands 12 + 1 = 13,
    /// the frame that read the unpause — what `ClientClock.LastPauseEndAtOrBefore` already answers. The transport's pause at
    /// 15.5 hands 16 alike. Review 16's rule left the server's frame uncounted (B880 review 18, item 1: a clock with the
    /// pause, or the test cannot tell the two rules apart).
    /// </remarks>
    [Test]
    public void Show_AServerPause_HandsTheServersOwnEnd()
    {
        ClientClock clock = new();
        clock.Pause(11, paused: true);
        clock.Pause(13, paused: false);
        StubSource source = new() { Clock = clock };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(10, View());
        presenter.Show(12, View() with { Playing = false });
        presenter.Show(14, View());
        presenter.Show(15.5, View() with { Playing = false });
        presenter.Show(16, View());

        source.ViewerPauses.ShouldBe([null, null, 13, 13, 16]);
    }

    /// <remarks>
    /// **A scrub while paused into a server pause leaves no stale resume** (B880 review 17, item 3; Gemini, Sonnet, GLM):
    /// paused at 11.5 and resumed at 12, paused again and scrubbed back to 5 and 7, inside a server pause from 4 to 8, then
    /// playing at 8, the frame that reads the unpause. Review 16's rule did not count the frames at 5 and 7, so 12 survived
    /// and held every entity off the list there; every frame that does not run counts, so 8 hands 8.
    /// </remarks>
    [Test]
    public void Show_AScrubWhilePausedIntoAServerPause_HandsTheResumeAfterIt()
    {
        ClientClock clock = new();
        clock.Pause(4, paused: true);
        clock.Pause(8, paused: false);
        StubSource source = new() { Clock = clock };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(10, View());
        presenter.Show(11.5, View() with { Playing = false });
        presenter.Show(12, View());
        presenter.Show(5, View() with { Playing = false });
        presenter.Show(7, View() with { Playing = false });
        presenter.Show(8, View());

        source.ViewerPauses.ShouldBe([null, null, 12, 12, 12, 8]);
    }

    /// <remarks>
    /// **A new host frame drawing the tick the last one drew reads on from it** (B873 review 16, Fable): a jump lands at 100
    /// and reads every command through it; a playing host frame after it at the same tick (a high frame rate) read through
    /// 100 before its packets, so it is no jump — no reload (`SkipToTick` runs only for a jump, `0x180074e10`). Carrying the
    /// jump's negative infinity, it was taken as a second jump and reloaded. The control: a show in the SAME host frame keeps
    /// its first show's read, negative infinity.
    /// </remarks>
    /// <param name="newHostFrame">Whether the second show opens a host frame of its own.</param>
    /// <param name="secondRead">The read tick the second show asks with.</param>
    [TestCase(true, 100d)]
    [TestCase(false, double.NegativeInfinity)]
    public void Show_ANewHostFrameAtTheTickAJumpLandedOn_ReadsOnFromIt(bool newHostFrame, double secondRead)
    {
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.HostFrame(true);
        presenter.Jump();
        presenter.Show(100, View());

        if (newHostFrame)
        {
            presenter.HostFrame(false);
            presenter.HostFrame(true);
        }

        presenter.Show(100, View());
        presenter.HostFrame(false);

        source.VisionReads.ShouldBe([double.NegativeInfinity, secondRead]);
    }

    /// <remarks>
    /// **The same rule after a frame that read on, not jumped** (B873 review 17, Fable): playing from 95 to 100, then a new
    /// host frame at 100 reads on from 100, the tick the frame before read through. The read before 100's own frame is 95.
    /// </remarks>
    [Test]
    public void Show_ANewHostFrameAtTheTickAPlayedFrameDrew_ReadsOnFromIt()
    {
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        foreach (double tick in new[] { 95d, 100d, 100d })
        {
            presenter.HostFrame(true);
            presenter.Show(tick, View());
            presenter.HostFrame(false);
        }

        source.VisionReads.ShouldBe([double.NegativeInfinity, 95d, 100d]);
    }

    /// <remarks>
    /// **Two host frames jumping to one target are two frames** (B873 review 15, Sonnet; review 14, item 1 one layer down):
    /// reverse play at a high frame rate lands two frames on one tick, each a jump (`SkipToTick` `0x180074e10`), each its own
    /// `OnRenderStart`. So the second frame's events find the first's flags. Keyed by `(read, tick)` alone, the second was
    /// taken as the first redrawn and the held flags never moved. The control: two shows in ONE host frame are one frame.
    /// </remarks>
    /// <param name="secondInItsOwnHostFrame">Whether the second show opens a host frame of its own.</param>
    /// <param name="held">The held flags after the second show.</param>
    [TestCase(true, 0)]
    [TestCase(false, -1)]
    public void Show_TwoHostFramesJumpingToOneTarget_HoldTheFirstsFlags(bool secondInItsOwnHostFrame, int held)
    {
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.HostFrame(true);
        presenter.Jump();
        presenter.Show(100, View());

        if (secondInItsOwnHostFrame)
        {
            presenter.HostFrame(false);
            presenter.HostFrame(true);
        }

        source.VisionFlags = VisionModels.PyroFlag;
        presenter.Jump();
        presenter.Show(100, View());
        presenter.HostFrame(false);

        (presenter.VisionHeld?.Vision ?? -1).ShouldBe(held);
    }

    /// <remarks>
    /// **A skip's batches run, even from a paused transport** (B873 review 15, Fable; `CDemoPlayer::IsPlaybackPaused`
    /// answers false while skipping, engine.dll `0x1800729f0`, B873 review 9, item 1): paused at 11.5 (11 held), a scrub
    /// forward reads batches at 50 and 99 and lands paused at 120. The batches are the frames after the held one, so the
    /// first hands 12; the landing holds again and keeps it. The control: the same shows with the batches counted as paused
    /// frames hand nothing.
    /// </remarks>
    /// <param name="showsSkipFrames">Whether the batches are shown as a skip's.</param>
    /// <param name="expected">Each show's handed resume, 0 for none.</param>
    [TestCase(true, new[] { 0, 0, 12, 12, 12 })]
    [TestCase(false, new[] { 0, 0, 0, 0, 0 })]
    public void Show_ASkipFromAPausedTransport_ResumesAtItsFirstBatch(bool showsSkipFrames, int[] expected)
    {
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(10, View());
        presenter.Show(11.5, View() with { Playing = false });
        presenter.ShowsSkipFrames = showsSkipFrames;
        presenter.Show(50, View() with { Playing = false });
        presenter.Show(99, View() with { Playing = false });
        presenter.ShowsSkipFrames = false;
        presenter.Show(120, View() with { Playing = false });

        source.ViewerPauses.Select(resumed => resumed ?? 0).ShouldBe(expected);
    }

    /// <remarks>
    /// **A players-only show is no frame** (B873 review 15, Fable): a seek's model-decal replay poses players without a
    /// `FRAME_START` (B873 review 12, item 9), so it neither ends nor starts the viewer's pause. Paused at 11.5, a playing
    /// players-only show at 13, then the paused frame again: no resume. Counted as a frame, it handed 12 from then on.
    /// </remarks>
    [Test]
    public void Show_APlayersOnlyShowWhilePaused_LeavesTheViewersPauseAlone()
    {
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(10, View());
        presenter.Show(11.5, View() with { Playing = false });
        presenter.PlayersOnly = true;
        presenter.Show(13, View());
        presenter.PlayersOnly = false;
        presenter.Show(11.5, View() with { Playing = false });

        source.ViewerPauses.ShouldBe([null, null, null, null]);
    }

    /// <remarks>
    /// **A jump forgets the viewer's pause** (B880 review 16, item 3c): a pause held 11 and resumed at 12; a rewind to 5 then
    /// rebuilds the state, and a resume at 12 would hold every entity off the list until a latch it has not reached.
    /// </remarks>
    [Test]
    public void Show_ARewindAfterAPause_ClearsTheViewersPause()
    {
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(10, View());
        presenter.Show(11.5, View() with { Playing = false });
        presenter.Show(12, View());
        presenter.Show(5, View());

        source.ViewerPauses.ShouldBe([null, null, 12, null]);
    }

    /// <summary>
    /// **`FRAME_START` comes before the frame reads its packets** (B860): `CEngine::Frame` notifies the client, then the
    /// host frame's `CL_ReadPackets` reads. Playing forward, each frame starts having read the tick the last one showed, and
    /// a second build of the same frame keeps its start. The first frame and a rewind are jumps, which the engine reads as a
    /// skip (B860 review 2): negative infinity hands that to the source. A paused frame has read to its own tick.
    /// </summary>
    [Test]
    public void Show_FrameAfterFrame_StartsEachHavingReadTheLastOnesTick()
    {
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        foreach (double tick in (double[])[10d, 10.5d, 10.5d, 11.25d, 9d])
        {
            presenter.Show(tick, View());
        }

        presenter.Show(12d, View() with { Playing = false });
        presenter.Show(12d, View());

        // Unpausing on the paused tick reads nothing new (B860 review 3, Fable): the paused frame had read to 12.
        source.FrameStarts.ShouldBe(
            [double.NegativeInfinity, 10d, 10d, 10.5d, double.NegativeInfinity, 12d, 12d]);
        source.FrameTicks.ShouldBe([10d, 10.5d, 10.5d, 11.25d, 9d, 12d, 12d]);
    }

    /// <summary>
    /// **A posed frame's bone setups are reported at the next frame, before its sample** (B878): the engine's frame
    /// interpolates, then sets bones up, so the next sample's cycle resets are judged against what this frame posed. Driven
    /// as the frame loop drives it, `NextFrame` before each `Show` (B878 review 1, Fable: that cleared the flag the first cut
    /// read). The first frame of a source reports nothing set up, before its sample (B878 review 2, Fable: else it blended
    /// once and snapped). Shown at 10 and posed, shown at 11: a report for 10, made before 11's sample (the second). A
    /// players-only pose in between — the decal replay's, at an earlier tick — sets nothing up and leaves it for 10 (review
    /// 2, the cavecrew reviewer). Shown at 12 with 11 never posed: no report.
    /// </summary>
    [Test]
    public void Show_AfterAPosedFrame_ReportsItsSetupsBeforeSampling()
    {
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.NextFrame(null);
        presenter.Show(10d, View());
        source.SetUpReports.ShouldBe([(10d, 0)], "the control: the first frame reports nothing set up");
        presenter.PoseNow();

        presenter.PlayersOnly = true;
        presenter.Show(9d, View());
        presenter.PoseNow();
        presenter.PlayersOnly = false;

        presenter.NextFrame(null);
        presenter.Show(11d, View());
        presenter.NextFrame(null);
        presenter.Show(12d, View());

        source.SetUpReports.ShouldBe([(10d, 0), (10d, 1)]);
    }

    /// <summary>
    /// **A new source is never told the old one's setups** (B878 review 4, the cavecrew reviewer): shown at 10 under one
    /// source, then a second source is set and a pose is asked for before its first `Show`. The held build is the old
    /// source's, so nothing is posed, and the new source's first frame reports nothing set up — not a setup at 10.
    /// </summary>
    [Test]
    public void Source_ChangedWithABuildHeld_ReportsNothingOfTheOldSource()
    {
        StubSource first = new();
        StubSource second = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = first;
        presenter.Show(10d, View());

        presenter.Source = second;
        presenter.PoseNow();
        presenter.NextFrame(null);
        presenter.Show(20d, View());

        second.SetUpReports.ShouldBe([(20d, 0)]);
        first.SetUpReports.ShouldBe([(10d, 0)], "the control: the first source's own first frame");
    }

    [Test]
    public void Show_WhilePlaying_LeavesInterpolationOn()
    {
        // The control: without it, a presenter that hardcoded `false` would pass the paused test
        // and stop interpolating the whole demo.
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(tick: 123.5, View() with { Playing = true });

        source.LastPropsInterpolating.ShouldBe(true);
        source.LastPlayersInterpolating.ShouldBe(true);
    }

    /// <remarks>
    /// **An effect that follows a player follows where the frame DREW him** (B523). `CParticleProperty::UpdateControlPoint`
    /// reads `GetAbsOrigin()` (`particle_property.cpp:637`), the interpolated origin while playing; the medigun beam's
    /// far end read the newest recorded frame instead and led a running patient by the interpolation delay. The sample
    /// the frame was built from is kept so nothing asks the recording a second, different question.
    /// </remarks>
    [Test]
    public void Show_WithASource_KeepsThePlayersTheFrameWasBuiltFrom()
    {
        StubSource source = new() { Players = 3 };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Players.ShouldBeEmpty("the control: nothing before the first frame");

        presenter.Show(tick: 123.5, View());

        presenter.Players.Count.ShouldBe(3);
        source.PlayerCalls.ShouldBe(1, "kept, not asked for again");
    }

    /// <remarks>
    /// **A trace against a player is against where he was DRAWN** (B526): `GetCollisionOrigin()` is the interpolated abs
    /// origin and his hitboxes were posed there. The frame's sample answers for the tick it showed and for no other —
    /// a replay asking about an earlier tick gets nothing here and falls back to the recording.
    /// </remarks>
    [Test]
    public void PlayersShownAt_TheTickTheFrameShowed_IsItsSampleAndAnyOtherTickIsNot()
    {
        StubSource source = new() { Players = 2 };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.PlayersShownAt(123).ShouldBeNull("the control: nothing has been shown");

        presenter.Show(tick: 123.5, View());

        presenter.PlayersShownAt(123).ShouldNotBeNull().Count.ShouldBe(2);
        presenter.PlayersShownAt(124).ShouldBeNull();
        presenter.PlayersShownAt(122).ShouldBeNull();
    }

    [Test]
    public void Show_WithASource_AsksItForTheRoundAtTheTickBeingShown()
    {
        // **The wiring assertion, and it is the only kind that can fail when a value is decoded,
        // retained, unit-tested and never read.** `m_flPlaybackRate` was all four of those for
        // weeks and every animation played at rate 1 with a green suite.
        //
        // The round decides whether a spawn's team wall is drawn at all
        // (`C_FuncRespawnRoomVisualizer::DrawModel`, `c_func_respawnroom.cpp:47`), and only the
        // recording knows it — so a presenter that never asked would leave the scene deciding on
        // null for ever, which is the state that draws.
        StubSource source = new() { RoundState = RespawnRoomVisibility.TeamWin };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(tick: 123.5, View());

        source.RoundStateCalls.ShouldBe(1, "the scene cannot derive the round; it must be asked for");
    }

    /// <remarks>
    /// **The frame's vision flags have to ARRIVE at the scene, not merely be asked for** (B354; B873 review 7, item 3).
    /// Asserted through the SCENE: the source's flags for the frame decide both whether the Pyroland item is drawn and
    /// which model a pickup with a Pyro override draws — observable only at the far end of the wiring. Deleting the
    /// presenter's `Vision = source.VisionFrameAt(…)` or the scene's `ValidateModels` call reddens it; review 6's suite
    /// stayed green under both. The control: flags 0. And the source is asked with the frame's READ tick (`FRAME_START`,
    /// B860): a first frame is a jump.
    /// </remarks>
    /// <param name="flags">The frame's `g_nLocalPlayerVisionFlags`.</param>
    /// <param name="items">How many filtered or unfiltered items are drawn.</param>
    /// <param name="pickup">The pickup's drawn model.</param>
    [TestCase(1, 2, PyroPickup)]
    [TestCase(0, 1, Pickup)]
    public void Show_TheSourcesVisionFlags_DecideTheDrawnItemsAndModels(int flags, int items, string pickup)
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene scene);
        scene.Weapons = new WeaponModels(VisionSchema, NullLogger.Instance);
        StubSource source = new()
        {
            Recorder = null,
            VisionFlags = flags,
            Props =
            [
                Balloonicorn(),
                Rainblower(),
                new SceneProp(30, Pickup, SceneModelKind.Studio, new ScenePose(), Vision: new VisionModels(null, PyroPickup, null, null, null, null)),
            ],
        };
        presenter.Source = source;

        presenter.Show(tick: 123.5, View());

        scene.ShouldSatisfyAllConditions(
            () => scene.Drawn.Count(prop => prop.ItemDefinitionIndex is not null).ShouldBe(items),
            () => scene.Drawn.Single(prop => prop.EntityIndex == 30).ModelPath.ShouldBe(pickup),
            () => source.VisionReads.ShouldBe([double.NegativeInfinity]));
    }

    /// <remarks>
    /// **A game event finds the flags the frame BEFORE computed** (B873 review 8, item 4; `tf_hud_deathnotice.cpp:790`,
    /// `cdll_client_int.cpp:2151`): events fire as a frame reads its packets, and `UpdateLocalPlayerVisionFlags` runs after.
    /// So after the frame drawing 11 (Pyro) the held flags are the frame drawing 10's (none); a new recording holds nothing.
    /// </remarks>
    [Test]
    public void Show_TwoFramesThenANewSource_HoldsTheFrameBeforesFlagsAndForgetsThemOnTheNewSource()
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        presenter.Source = source;

        presenter.Show(tick: 10, View());
        source.VisionFlags = VisionModels.PyroFlag;
        presenter.Show(tick: 11, View());
        (int? Held, int? Drawn) twoFrames = (presenter.VisionHeld?.Vision, presenter.VisionDrawn?.Vision);

        presenter.Source = new StubSource { Recorder = null, VisionFlags = VisionModels.PyroFlag };
        (int? Held, int? Drawn) beforeAnyShow = (presenter.VisionHeld?.Vision, presenter.VisionDrawn?.Vision);
        presenter.Show(tick: 12, View());

        ((int? Held, int? Drawn) TwoFrames, (int? Held, int? Drawn) BeforeAnyShow, int? AfterNewSource) expected =
            ((0, VisionModels.PyroFlag), (null, null), null);

        (twoFrames, beforeAnyShow, presenter.VisionHeld?.Vision).ShouldBe(expected);
    }

    /// <remarks>
    /// **A second build of one frame is the same `OnRenderStart`** (B873 review 9, item 1): `ReprojectScene` shows the moment
    /// again at the same tick whenever a followed camera moves, before the overlay reads <see cref="MomentPresenter.VisionHeld"/>.
    /// The events of the frame drawing 11 must still find the frame drawing 10's flags (0), not this frame's (Pyro). The
    /// control: the next frame (12) moves them on.
    /// </remarks>
    [Test]
    public void Show_TheSameFrameTwice_HoldsTheFrameBeforesFlagsUntilANewFrame()
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        presenter.Source = source;

        presenter.Show(tick: 10, View());
        source.VisionFlags = VisionModels.PyroFlag;
        presenter.Show(tick: 11, View());
        presenter.Show(tick: 11, View());
        int? reshown = presenter.VisionHeld?.Vision;
        presenter.Show(tick: 12, View());

        (reshown, presenter.VisionHeld?.Vision).ShouldBe((0, VisionModels.PyroFlag));
    }

    /// <remarks>
    /// **A skip's frames read on while the transport is paused** (B873 review 9, item 1): `CDemoPlayer::IsPlaybackPaused`
    /// answers false while skipping (engine.dll FUN_1800729f0), so a batch drawn at 20 had read through the batch before
    /// (10), not through 20 — the source is asked for the receiving frame. Paused and not skipping, the frame read its tick.
    /// </remarks>
    /// <param name="skipping">Whether the frames are a skip's.</param>
    /// <param name="read">The read tick the second frame asks for.</param>
    [TestCase(true, 10d)]
    [TestCase(false, 20d)]
    public void Show_APausedSkipsBatch_ReadsOnFromTheBatchBefore(bool skipping, double read)
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        presenter.Source = source;
        presenter.ShowsSkipFrames = skipping;
        MomentView paused = View() with { Playing = false };

        presenter.Show(tick: 10, paused);
        presenter.Show(tick: 20, paused);

        source.VisionReads[^1].ShouldBe(read);
    }

    /// <remarks>
    /// **A SourceTV death notice under the watcher's `tf_spectate_pyrovision` sees Pyro** (B873 review 8, item 4): the HUD's
    /// events take the frame's one value — the spectator's `GetVisionFilterFlags` with the cvar (`c_tf_player.cpp:8080-8087`)
    /// — through the real moment source and presenter, so `CTFHudDeathNotice` applies the pyro assister fallback
    /// (`tf_hud_deathnotice.cpp:790-877`, pinned by `HandleGameEvent_APyroVisionFallbackAssister_IsReadByItsFirstByte`).
    /// Review 7 hooked the recorder's own list: 0 on SourceTV whatever the cvar. The control: the cvar off.
    /// </remarks>
    /// <param name="cvar">The watcher's `tf_spectate_pyrovision`.</param>
    /// <param name="expected">The flags the event carries.</param>
    [TestCase("1", VisionModels.PyroFlag)]
    [TestCase("0", 0)]
    public void Show_ASourceTvRecordingUnderSpectatePyrovision_GivesTheHudsEventsPyro(string cvar, int expected)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                ["", "models/items/ammopack_large.mdl"],
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.DynamicPropClass,
                    GameRules = true,
                    SourceTv = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 1 } : null,
                },
                (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
                (10, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: new Tf2DemoSalvage.Content.Assets.StudioModelFacts(_ => null));
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        presenter.Source = new TimelineMoments(timeline) { WatcherConVar = name => name == "tf_spectate_pyrovision" ? cvar : null };

        presenter.Show(tick: 5, View());
        presenter.Show(tick: 6, View());

        IReadOnlyList<Tf2DemoSalvage.Scene.Hud.HudGameEvent> events = HudEventFeed.Resolve(
            timeline,
            [new SceneGameEvent(6, "player_death", new Dictionary<string, object?>(), new Dictionary<int, Tf2DemoSalvage.Core.Net.PlayerInfo>()) { Read = 0 }],
            "cp_test",
            presenter.VisionHeld?.Vision ?? 0);

        events.Single().LocalVisionFlags.ShouldBe(expected);
    }

    /// <remarks>
    /// **A TF weapon's world model keeps the translation its update was played with, end to end** (B873 review 14, item
    /// 5; review 7, item 1): `C_BaseCombatWeapon` has no `ValidateModelIndex` override, so `GetWorldModelIndex`'s
    /// `TranslateEffectForVisionFilter( "weapons", … )` (`c_basecombatweapon.cpp:104-118`, `tf_gamerules.cpp:17475-17513`)
    /// runs in the update's `OnDataChanged`, with the flags of the render that read it. A SourceTV Rainblower updated at 10
    /// with the watcher's `tf_spectate_pyrovision` one way, drawn at 15 with it the other: the drawn model is the update's.
    /// Through `TimelineMoments`, the presenter and the scene, the route `VisionFrame.Resolve` takes (`PlayedBy` and
    /// `PlayedWith` of the update's read). Per draw, each case would flip.
    /// </remarks>
    /// <param name="atUpdate">The cvar while the update is read.</param>
    /// <param name="atDraw">The cvar at the frame drawn.</param>
    /// <param name="expected">The weapon's drawn model.</param>
    [TestCase("1", "0", RainblowerModel)]
    [TestCase("0", "1", FlamethrowerModel)]
    public void Show_AWeaponUpdatedUnderOneSpectatePyrovision_DrawsItsUpdatesTranslation(string atUpdate, string atDraw, string expected)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                ["", FlamethrowerModel, RainblowerModel],
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.FlameThrowerClass,
                    Item = RainblowerItem,
                    OwnerClass = 7,
                    GameRules = true,
                    SourceTv = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 1 } : null,
                },
                (0, 2, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
                (10, 2, new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: new Tf2DemoSalvage.Content.Assets.StudioModelFacts(_ => null, new WeaponModels(RainblowerSchema, NullLogger.Instance)));
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene scene);
        string cvar = atUpdate;
        presenter.Source = new TimelineMoments(timeline) { WatcherConVar = name => name == "tf_spectate_pyrovision" ? cvar : null };

        presenter.Show(tick: 5, View());
        presenter.Show(tick: 10, View());
        cvar = atDraw;
        presenter.Show(tick: 15, View());

        scene.Drawn.Single(prop => prop.EntityIndex == SyntheticAnimatingProp.EntityIndex).ModelPath.ShouldBe(expected);
    }

    private const string FlamethrowerModel = "models/weapons/c_models/c_flamethrower/c_flamethrower.mdl";

    private const string RainblowerModel = "models/weapons/c_models/c_rainblower/c_rainblower.mdl";

    private const int RainblowerItem = 741;

    /// <summary>The Rainblower's `model_world`, which `GetWorldModel` answers for a valid item (`tf_weaponbase.cpp:681-701`).</summary>
    private static byte[]? RainblowerSchema(string path) =>
        path == "scripts/items/items_game.txt"
            ? Encoding.UTF8.GetBytes(
                """
                "items_game"
                {
                    "items"
                    {
                        "741"
                        {
                            "name" "The Rainblower"
                            "model_world" "models/weapons/c_models/c_rainblower/c_rainblower.mdl"
                        }
                    }
                }
                """)
            : null;

    /// <remarks>
    /// **The validated copies are reused while their sample stands, and released by a frame with no flags** (B873 review 7,
    /// S5; review 8, item 9): the pickup redrawn under Pyro is copied once and reused the next frame; a frame whose source
    /// has no flags still ends the frame, so nothing is held after it: Pyro again makes a new copy. Read from the drawn
    /// props alone; the reuse counters went with their measurement (review 9, item 9).
    /// </remarks>
    [Test]
    public void Show_APickupRedrawnTwiceThenAFrameWithoutFlags_ReusesItsCopyThenHoldsNothing()
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene scene);
        StubSource source = new()
        {
            Recorder = null,
            VisionFlags = VisionModels.PyroFlag,
            Props = [new SceneProp(30, Pickup, SceneModelKind.Studio, new ScenePose(), Vision: new VisionModels(null, PyroPickup, null, null, null, null))],
        };
        presenter.Source = source;

        presenter.Show(tick: 10, View());
        SceneProp first = scene.Drawn.Single(prop => prop.EntityIndex == 30);
        presenter.Show(tick: 11, View());
        SceneProp second = scene.Drawn.Single(prop => prop.EntityIndex == 30);
        source.VisionFlags = null;
        presenter.Show(tick: 12, View());
        source.VisionFlags = VisionModels.PyroFlag;
        presenter.Show(tick: 13, View());
        SceneProp after = scene.Drawn.Single(prop => prop.EntityIndex == 30);

        first.ShouldSatisfyAllConditions(
            () => first.ModelPath.ShouldBe(PyroPickup),
            () => second.ShouldBeSameAs(first),
            () => after.ShouldNotBeSameAs(first));
    }

    /// <remarks>
    /// **A seek's players-only replay never asks for the frame's vision** (B873 review 7, item 7): the cvar's played-with
    /// record is one call per drawn frame in playback order, and a replay at an earlier tick would read as a rewind and
    /// reset it. The control: the same presenter drawing normally asks once.
    /// </remarks>
    /// <param name="playersOnly">Whether the build is a players-only replay.</param>
    /// <param name="calls">How many times the source was asked.</param>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Show_APlayersOnlyReplay_AsksNoVisionFrame(bool playersOnly, int calls)
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { VisionFlags = 1 };
        presenter.Source = source;
        presenter.PlayersOnly = playersOnly;

        presenter.Show(tick: 10d, View());

        source.VisionReads.Count.ShouldBe(calls);
    }

    /// <remarks>
    /// **The frame's flags before its props** (D283 group F, round 3): `OnRenderStart` computes them
    /// (`cdll_client_int.cpp:2151`) before the frame's `OnDataChanged`s build its corpses (`:2194`), and a corpse's gear reads
    /// the render a jump's replay made.
    /// </remarks>
    [Test]
    public void Show_AFrame_AsksTheVisionFlagsBeforeTheProps()
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { VisionFlags = 1 };
        presenter.Source = source;

        presenter.Show(tick: 10d, View());

        string.Join(",", source.FrameOrder).ShouldBe("vision,props");
    }

    /// <remarks>
    /// **A players-only replay moves no frame's read tick** (B873 review 11, item 1): a seek's decal replay shows the
    /// struck player at the decal's tick before the frame's own show. The engine renders no such frame, so a skip's batch
    /// drawn at 20 in the host frame after the one drawn at 10 reads on from 10 (`At(20, 10)`), and the next host frame,
    /// drawn at 30 after a replay at 25, from 20. Paused while skipping and playing both read on. The replay at 15 read
    /// as a frame would have made the batch read on from 15, and the next from 25.
    /// </remarks>
    /// <param name="playing">Whether the transport plays; paused, the frames are a skip's.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Show_APlayersOnlyReplayInsideHostFrames_LeavesEachFramesReadTick(bool playing)
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        presenter.Source = source;
        presenter.ShowsSkipFrames = !playing;
        MomentView view = View() with { Playing = playing };

        void HostFrame(double replay, double tick)
        {
            presenter.HostFrame(true);
            presenter.PlayersOnly = true;
            presenter.Show(replay, view);
            presenter.PlayersOnly = false;
            presenter.Show(tick, view);
            presenter.HostFrame(false);
        }

        presenter.HostFrame(true);
        presenter.Show(10, view);
        presenter.HostFrame(false);
        HostFrame(replay: 15, tick: 20);
        HostFrame(replay: 25, tick: 30);

        source.VisionReads.ShouldBe([double.NegativeInfinity, 10d, 20d]);
    }

    /// <summary>
    /// **A players-only replay announces no `FRAME_START`** (B873 review 12, item 9): it is no frame the engine renders, so
    /// the frame shown before it keeps its start for the samples after it. Playing: the frame at 10, a decal replay at 9,
    /// then the frame at 11 — two announcements, 10's and 11's; the replay announcing its own replaced the frame's start.
    /// </summary>
    [Test]
    public void Show_APlayersOnlyReplayAfterTheFramesShow_AnnouncesNoFrameStart()
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        presenter.Source = source;
        MomentView view = View() with { Playing = true };

        presenter.Show(10, view);
        presenter.PlayersOnly = true;
        presenter.Show(9, view);
        presenter.PlayersOnly = false;
        presenter.Show(11, view);

        source.FrameTicks.ShouldBe([10d, 11d]);
    }

    /// <remarks>
    /// **A jump after a players-only replay still reads as a jump** (B873 review 11, item 1; `FramePresenter.Seek`'s plain
    /// seek): playing at 100, the replay at 40 and the frame at 50. The frame is behind the last drawn (100), so it reads on
    /// from the skip grid — negative infinity to the source — not from the replay's 40.
    /// </remarks>
    [Test]
    public void Show_AJumpBehindAfterAPlayersOnlyReplay_ReadsAsAJump()
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        presenter.Source = source;

        presenter.Show(100, View());
        presenter.PlayersOnly = true;
        presenter.Show(40, View());
        presenter.PlayersOnly = false;
        presenter.Show(50, View());

        source.VisionReads[^1].ShouldBe(double.NegativeInfinity);
    }

    /// <remarks>
    /// **A frame first shown outside a host frame is the same frame when the next host frame reprojects it** (B873 review
    /// 11, item 2): a paused step arrives through the window thread's scrub (`PlaybackPresenter.OnScrubbed`), outside
    /// `FrameSequence.Run`, and draws 11 (Pyro) over 10 (none); the next host frame reprojects 11 at the same read tick, so
    /// the held flags stay the frame drawing 10's (0). The control: a host frame drawing 12 moves them on.
    /// </remarks>
    [Test]
    public void Show_AStepOutsideAHostFrameThenReprojected_KeepsTheHeldFlags()
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        presenter.Source = source;
        MomentView paused = View() with { Playing = false };

        presenter.Show(10, paused);
        source.VisionFlags = VisionModels.PyroFlag;
        presenter.Show(11, paused);
        presenter.HostFrame(true);
        presenter.Show(11, paused);
        presenter.HostFrame(false);
        int? reprojected = presenter.VisionHeld?.Vision;
        presenter.HostFrame(true);
        presenter.Show(12, paused);
        presenter.HostFrame(false);

        (reprojected, presenter.VisionHeld?.Vision).ShouldBe((0, VisionModels.PyroFlag));
    }

    /// <remarks>
    /// **Each host frame hands the source its own identity** (B873 review 14, item 1): two host frames of reverse play
    /// landing on one tick are two frames, which the read tick alone (negative infinity for both) cannot tell apart; two shows
    /// of one host frame carry the same; a show outside one carries none, so a scrub stays the frame the next host frame
    /// reprojects.
    /// </remarks>
    [Test]
    public void Show_TwoHostFramesAndAShowOutside_HandTheSourceEachHostFrame()
    {
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene _);
        StubSource source = new() { Recorder = null, VisionFlags = 0 };
        presenter.Source = source;

        presenter.HostFrame(true);
        presenter.Show(100, View());
        presenter.Show(100, View());
        presenter.HostFrame(false);
        presenter.Jump();
        presenter.HostFrame(true);
        presenter.Show(100, View());
        presenter.HostFrame(false);
        presenter.Show(100, View());

        source.VisionHostFrames.ShouldBe([1L, 1L, 2L, null]);
    }

    private const string Pickup = "models/items/ammopack_large.mdl";

    private const string PyroPickup = "models/items/ammopack_large_bday.mdl";

    private static SceneProp Balloonicorn() =>
        new(
            EntityIndex: 20,
            ModelPath: "models/player/items/pyro/balloonicorn.mdl",
            Kind: SceneModelKind.Studio,
            Pose: new ScenePose(),
            AttachedTo: 3,
            BoneMerged: true,
            ItemDefinitionIndex: 738);

    private static SceneProp Rainblower() =>
        new(
            EntityIndex: 21,
            ModelPath: "models/weapons/c_models/c_rainblower/c_rainblower.mdl",
            Kind: SceneModelKind.Studio,
            Pose: new ScenePose(),
            AttachedTo: 3,
            BoneMerged: true,
            ItemDefinitionIndex: 741);

    /// <summary>The two shipped items this needs, with their real numbers and keys.</summary>
    private static byte[]? VisionSchema(string path) =>
        path == "scripts/items/items_game.txt"
            ? Encoding.UTF8.GetBytes(
                """
                "items_game"
                {
                    "attributes"
                    {
                        "406"
                        {
                            "name" "vision opt in flags"
                            "attribute_class" "vision_opt_in_flags"
                            "description_format" "value_is_or"
                            "stored_as_integer" "0"
                        }
                    }
                    "items"
                    {
                        "738"
                        {
                            "name" "Pet Balloonicorn"
                            "vision_filter_flags" "1"
                        }
                        "741"
                        {
                            "name" "The Rainblower"
                            "attributes"
                            {
                                "vision opt in flags"
                                {
                                    "attribute_class" "vision_opt_in_flags"
                                    "value" "1"
                                }
                            }
                        }
                    }
                }
                """)
            : null;

    [Test]
    public void Show_CalledTwice_HandsTheSourceTheSameBuffersAgain()
    {
        // **The buffers are fields rather than locals, and this is the claim that encodes.** A
        // moment is rebuilt every frame while playing, so fresh lists would be two allocations a
        // frame for the collector to find again.
        //
        // **Clearing is deliberately NOT asserted here**, because it is the source's job:
        // `DemoTimeline.PlayersAt` calls `into.Clear()` first and `IMomentSource` says so. An
        // earlier version of this test asserted the buffer count after two samples — which the stub
        // decides by clearing, so it held identically against every possible presenter. A test whose
        // subject is the stub is not a test.
        StubSource source = new() { Players = 3 };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(tick: 10, View());
        presenter.Show(tick: 11, View());

        source.SawOneBufferThroughout.ShouldBeTrue("fresh lists per frame is the allocation this avoids");
    }

    [Test]
    public void Show_WithASource_TakesTheIntervalFromItRatherThanTheCaller()
    {
        // **The tick rate is the recording's, not the window's.** It is a server setting — 33 where
        // a box was left at its default, 66 where it was configured — so a caller cannot supply it
        // and interpolating at the wrong one reads as a slow server rather than a defect.
        StubSource source = new() { Interval = 0.03f };
        MomentPresenter presenter = Presenter(out FrameLedger _);
        presenter.Source = source;

        presenter.Show(tick: 10, View());

        presenter.LastInterval.ShouldBe(0.03f);
    }

    [Test]
    public void Show_WithASource_ChargesTheSamplingToTheLedger()
    {
        // The sampling column exists because three untimed steps once hid 129 ms of a 133 ms pose
        // (B191). It moved out of the window with the sampling it measures.
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger ledger);
        presenter.Source = source;

        presenter.Show(tick: 10, View());

        ledger.SampledTicks.ShouldBeGreaterThan(0);
    }

    [Test]
    public void Show_WithAnAppearanceSource_AsksItBeforeBuildingTheScene()
    {
        // **This was `MainForm.EnsureWeaponRoles`, called from `ShowMoment` every frame** (B188,
        // D90). It has to run before the scene is built — the scene poses players with it — and
        // OUTSIDE both timers, because the first call reads the weapon scripts out of the archives
        // and each one costs an ICE decryption. Counting that as sampling reported one enormous
        // spike for work that is not sampling.
        StubSource source = new();
        StubAppearances appearances = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);

        presenter.Source = source;
        presenter.Appearances = appearances;

        presenter.Show(tick: 10, View());

        appearances.Asked.ShouldBe(1);
    }

    [Test]
    public void Show_WithNoAppearanceSource_StillDrawsTheMoment()
    {
        // **A viewer with no demo open legitimately has no appearance source**, and the frame loop
        // calls `Show` before anything is loaded. Refusing to draw would be the wrong failure.
        StubSource source = new();
        MomentPresenter presenter = Presenter(out FrameLedger _);

        presenter.Source = source;

        presenter.Show(tick: 10, View());

        source.PlayerCalls.ShouldBe(1);
    }

    [Test]
    public void Show_WithAnAppearanceSource_KeepsWhatItAnswered()
    {
        // **The return value IS the wiring** — the old version wrote into `MomentScene.Appearance`
        // as a side effect, and a side effect is exactly what goes missing when code moves. That is
        // B193: every weapon suffix answered null and every player animated in the generic primary
        // pose, with the suite green.
        StubSource source = new();
        StubAppearances appearances = new();
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene scene);

        presenter.Source = source;
        presenter.Appearances = appearances;

        presenter.Show(tick: 10, View());

        scene.Appearance.ShouldBeSameAs(appearances.Answer);
    }

    /// <remarks>
    /// **The level's precache builds the appearance, and a malformed scene image does not fail the load** (B933 review
    /// 16, Sonnet, Fable): `SceneImage.Read` or a scene's decode throws on a malformed image, which used to escape the first frame; at the
    /// precache it would refuse the demo, or skip the sounds, corpses and checkpoints after it on a reload. Left unbuilt,
    /// the first frame tries again and throws as it did. The control: the build was asked. A read error never reaches here:
    /// `GameArchives.ReadUntimed` takes it per source and answers null (reviews 17-18).
    /// </remarks>
    [Test]
    public void PrecacheAppearance_AMalformedSceneImage_LeavesItForTheFrame()
    {
        StubAppearances appearances = new() { Failure = new InvalidDataException("malformed") };
        MomentPresenter presenter = Presenter(out FrameLedger _, out MomentScene scene);
        presenter.Appearances = appearances;
        presenter.Source = new StubSource();

        presenter.PrecacheAppearance();

        appearances.Asked.ShouldBe(1, "the control: the build was asked");
        scene.Appearance.ShouldBeSameAs(DemoAppearance.None);

        Should.Throw<InvalidDataException>(() => presenter.Show(tick: 10, View()));
        appearances.Asked.ShouldBe(2, "the first frame tried again");
    }

    /// <summary>The view's two cvars reach the average a pose uses (B676).</summary>
    [Test]
    public void PoseNow_AViewWithTheLightAverageOff_HandsItToTheModelSet()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.Show(0d, View() with { LightAverage = false, LightInterp = 2f });
        presenter.PoseNow();

        models.LightAverage.Enabled.ShouldBeFalse();
        models.LightAverage.Rate.ShouldBe(2f);
    }

    /// <summary>
    /// B744: every render frame poses, paused or not. `OnRenderStart` invalidates every bone cache each frame
    /// (cdll_client_int.cpp:2163), and the jiggle bones step on `gpGlobals->realtime` (c_baseanimating.cpp:1586).
    /// </summary>
    [Test]
    public void NextFrame_AHeldMoment_IsPosedAgainAtTheNewRealTime()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.Show(0d, View() with { RealTime = 5d });
        presenter.PoseNow();
        models.RealTime.ShouldBe(5d);

        presenter.NextFrame(6d);
        presenter.PoseNow();

        models.RealTime.ShouldBe(6d);
    }

    /// <summary>D279, above Valve (B912): the re-pose of a frame drawn while the viewer is paused holds every jiggle bone.</summary>
    /// <remarks>The control is the build before it, shown playing, which does not hold them.</remarks>
    [Test]
    public void NextFrame_WhileTheViewerIsPaused_HoldsTheJiggleBones()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.Show(0d, View() with { RealTime = 5d });
        presenter.PoseNow();
        models.HoldsJiggle.ShouldBeFalse("the control: a playing frame steps its springs");

        presenter.NextFrame(6d, viewerPaused: true);
        presenter.PoseNow();

        models.HoldsJiggle.ShouldBeTrue();
    }

    /// <summary>A moment shown while the viewer is paused — a paused seek's — holds them too.</summary>
    [Test]
    public void Show_WhileTheViewerIsPaused_HoldsTheJiggleBones()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.Show(0d, View() with { RealTime = 5d, ViewerPaused = true });
        presenter.PoseNow();

        models.HoldsJiggle.ShouldBeTrue();
    }

    /// <summary>
    /// A paused seek's window ticks are the playthrough's played frames (D270), so they step the springs and the landing
    /// carries the playthrough's swing, as the HUD's pre-roll and the bloom's landing do (D279 review 7, the lead's).
    /// </summary>
    /// <remarks>The control is the same view shown outside a window, which holds them.</remarks>
    [Test]
    public void Show_AWindowTickOfAPausedSeek_StepsTheJiggleBones()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        // A paused viewer's view, as production makes it: not playing, and paused (`ClientFrameTime.Of`, review 7, Sonnet).
        presenter.Show(0d, View() with { RealTime = 5d, Playing = false, ViewerPaused = true });
        presenter.PoseNow();
        models.HoldsJiggle.ShouldBeTrue("the control: the landing itself holds");

        presenter.PlaysThrough = true;
        presenter.Show(1d, View() with { RealTime = 6d, Playing = false, ViewerPaused = true });
        presenter.PoseNow();

        models.HoldsJiggle.ShouldBeFalse();
    }

    /// <summary>The transport's jump count reaches the models, so a held bone re-seeds after a jump (D279, review 3).</summary>
    /// <remarks>The control is the shown moment before it, with no jump.</remarks>
    [Test]
    public void Show_AfterAJump_HandsTheModelsTheJumpCount()
    {
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.Show(0d, View() with { RealTime = 5d });
        presenter.PoseNow();
        models.JiggleJumps.ShouldBe(0, "the control: no jump yet");

        presenter.Show(1d, View() with { RealTime = 6d, Jumps = 3 });
        presenter.PoseNow();

        models.JiggleJumps.ShouldBe(3);
    }

    [Test]
    public void NextFrame_WithNoRealTime_KeepsTheLastOne()
    {
        // A clock that cannot be read must not drop the jiggle onto demo seconds.
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.Show(0d, View() with { RealTime = 5d });
        presenter.PoseNow();
        presenter.NextFrame(null);
        presenter.PoseNow();

        models.RealTime.ShouldBe(5d);
    }

    [Test]
    public void NextFrame_ThenANewBuild_PosesTheBuildAtItsOwnRealTime()
    {
        // A playing frame: `Show` replaces the held build after `NextFrame`, and the new build is what is posed.
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.Show(0d, View() with { RealTime = 5d });
        presenter.PoseNow();
        presenter.NextFrame(6d);
        presenter.Show(1d, View() with { RealTime = 7d });
        presenter.PoseNow();

        models.RealTime.ShouldBe(7d);
    }

    [Test]
    public void NextFrame_BeforeAnyBuild_PosesNothing()
    {
        EntityModelSet models = new() { RealTime = 3d };
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.NextFrame(6d);
        presenter.PoseNow();

        models.RealTime.ShouldBe(3d);
    }

    [Test]
    public void PoseNow_TwiceInOneFrame_PosesOnce()
    {
        // The control for the one above: the frame's two callers (the camera stage and the projection) pose it once.
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource() };

        presenter.Show(0d, View() with { RealTime = 5d });
        presenter.PoseNow();
        models.RealTime = 9d;

        presenter.PoseNow();

        models.RealTime.ShouldBe(9d, "not posed again within the frame");
    }

    /// <summary>The source's dormant players reach the model set the eyes read (B725).</summary>
    [Test]
    public void Show_ASourceWithDormantPlayers_HandsThemToTheModelSet()
    {
        SceneDormantPlayer[] dormant = [new(7, 1f, 2f, 3f, true)];
        EntityModelSet models = new();
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource { Dormant = dormant } };

        presenter.Show(0d, View());

        models.DormantPlayers.ShouldBeSameAs(dormant);
    }

    /// <summary>
    /// Any entity's own dormancy reaches the moment from the source (B69 part 5): an econ item's effects stop when THE ITEM
    /// leaves the snapshot (<c>CEconEntity::SetDormant</c>, econ_entity.cpp:994-1001), asked at the tick shown.
    /// </summary>
    [Test]
    public void Show_ASourceWithADormantEntity_HandsItsDormancyToTheMoment()
    {
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource { AsleepEntity = 40 } };

        presenter.Show(12d, View());

        System.Func<int, bool> dormant = presenter.BuiltFor.ShouldNotBeNull().EntityDormant.ShouldNotBeNull();
        (dormant(40), dormant(41)).ShouldBe((true, false));

        // Where each spell began, from the same source at the same tick (B69 review 6: a seek's dormant owner).
        System.Func<int, int?> since = presenter.BuiltFor.ShouldNotBeNull().DormantSince.ShouldNotBeNull();
        (since(40), since(41)).ShouldBe((5, null));
    }

    /// <summary>
    /// A no-draw entity's prop reaches the moment from the source, asked at the tick shown (B903): a holstered weapon is in
    /// no prop list, yet a crit glow on it reads its hitboxes (<c>particlesystemquery.cpp:392-462</c>).
    /// </summary>
    [Test]
    public void Show_ASourceWithAHiddenProp_HandsItToTheMoment()
    {
        AssertHiddenProp(playersOnly: false);
    }

    /// <summary>A players-only replay builds no prop, so it asks for no hidden one either (B903 review 11).</summary>
    [Test]
    public void Show_APlayersOnlyReplay_HandsTheMomentNoHiddenProp()
    {
        AssertHiddenProp(playersOnly: true);
    }

    private static void AssertHiddenProp(bool playersOnly)
    {
        const string model = "models/weapons/c_models/c_rocketlauncher/c_rocketlauncher.mdl";
        SceneProp hidden = new(40, model, ScenePropTrack.Classify(model), new ScenePose { Hidden = true });
        MomentScene scene = new(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter presenter = new(scene, new FrameLedger(), NullLogger.Instance) { Source = new StubSource { AsleepEntity = 40, Hidden = hidden }, PlayersOnly = playersOnly };

        presenter.Show(12d, View());

        System.Func<int, SceneProp?>? hiddenAt = presenter.BuiltFor.ShouldNotBeNull().HiddenPropAt;

        if (playersOnly)
        {
            hiddenAt.ShouldBeNull();
            return;
        }

        hiddenAt.ShouldNotBeNull();
        (hiddenAt(40), hiddenAt(41)).ShouldBe((hidden, null));
    }

    /// <remarks>
    /// **One players-only flag** (B876 review 6): the seek's decal replay sets the presenter's, and the models' — which keeps
    /// the replay from writing the main-sequence cache — follows it both ways, so no path can set one and leave the other.
    /// </remarks>
    [Test]
    public void PlayersOnly_SetOnThePresenter_ReachesTheModels()
    {
        EntityModelSet models = new();
        MomentPresenter moments = new(new MomentScene(models, new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance);

        moments.PlayersOnly = true;
        models.PlayersOnly.ShouldBeTrue();

        moments.PlayersOnly = false;
        models.PlayersOnly.ShouldBeFalse();
    }

    /// <summary>
    /// What is read now samples playing when the window plays, or inside a seek's window tick whatever the window says (D270;
    /// B944 reviews 4-5): the one rule the cameras and the bullets read beside the show.
    /// </summary>
    [TestCase(false, false, false)]
    [TestCase(true, false, true)]
    [TestCase(false, true, true)]
    [TestCase(true, true, true)]
    public void SamplesPlaying_TheWindowAndASeekWindowTick_PlaysIfEither(bool playing, bool playsThrough, bool expected)
    {
        MomentPresenter moments = Presenter(out FrameLedger _);
        moments.PlaysThrough = playsThrough;

        moments.SamplesPlaying(playing).ShouldBe(expected);
    }

    /// <remarks>
    /// **A new source hears every model again** (D294 review 6): the model set reports once per entity and model, so an
    /// entity drawn under the old source was never reported to the new one, whose tracks then blended with the no-model
    /// answer. The control is the same source kept, which hears nothing more.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void Source_SetToANewSource_HearsEveryModelAgain(bool replaced)
    {
        EntityModelSet models = new() { Geometry = _ => DemoCameraSeekTests.Minigun() };
        MomentPresenter presenter = new(new MomentScene(models, new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance);
        StubSource first = new();
        StubSource second = new();
        SceneProp[] props = [new(7, "models/weapons/w_models/w_minigun.mdl", SceneModelKind.Studio, new ScenePose(), null)];

        presenter.Hear(models);
        presenter.Source = first;
        models.Add(props, _ => DemoCameraSeekTests.Minigun());
        models.Instances(props, [], seconds: 0d);
        first.NewModels.Count.ShouldBe(1, "the control: the first source heard the model");

        if (replaced)
        {
            presenter.Source = second;
        }

        models.Instances(props, [], seconds: 0.1d);

        (replaced ? second : first).NewModels.Count.ShouldBe(1, "the source now listening has heard the model once");
    }

    private static MomentPresenter Presenter(out FrameLedger ledger) =>
        Presenter(out ledger, out MomentScene _);

    private static MomentPresenter Presenter(out FrameLedger ledger, out MomentScene scene)
    {
        ledger = new FrameLedger();
        scene = new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance);

        return new MomentPresenter(scene, ledger, NullLogger.Instance);
    }

    /// <summary>An appearance source that counts, and answers something identifiable.</summary>
    private sealed class StubAppearances : IAppearanceSource
    {
        /// <summary>An answer distinguishable from the sentinel, so an assignment is observable.</summary>
        public IPlayerAppearance Answer { get; } = new GameAppearance(Classes: null, Roles: null);

        public int Asked { get; private set; }

        /// <summary>What the build throws, as a malformed archive does; null for none.</summary>
        public System.Exception? Failure { get; init; }

        public IPlayerAppearance Ensure(IPlayerAppearance current)
        {
            Asked++;

            return Failure is { } failure ? throw failure : Answer;
        }
    }

    private static MomentView View() =>
        new(CurrentTick: 0, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f);

    /// <summary>A moment source that counts what was asked of it.</summary>
    internal sealed class StubSource : IMomentSource
    {
        public int Players { get; init; }

        public float Interval { get; init; } = 0.015f;

        public int PlayerCalls { get; private set; }

        public int PropCalls { get; private set; }

        /// <summary>What the presenter passed as <c>render->GetViewEntity()</c> (B385).</summary>
        public int? LastViewEntity { get; private set; }

        public double LastTick { get; private set; }

        /// <summary>Whether every sample arrived in the one buffer, rather than a fresh list.</summary>
        /// <remarks>
        /// **True until contradicted**, so a single call cannot make it pass by accident — it starts
        /// with nothing seen, and the first sample records the instance without asserting anything.
        /// </remarks>
        public bool SawOneBufferThroughout { get; private set; } = true;

        public float IntervalPerTick => Interval;

        /// <summary>The dormant players the source answers with, for any tick (B725).</summary>
        public IReadOnlyList<SceneDormantPlayer> Dormant { get; init; } = [];

        public IReadOnlyList<SceneDormantPlayer> DormantPlayersAt(double tick) => Dormant;

        /// <summary>The flags every frame answers with; null for a source with no recording (B873 review 7, item 3).</summary>
        public int? VisionFlags { get; set; }

        /// <summary>The flags by drawn tick, over <see cref="VisionFlags"/> when set.</summary>
        public System.Func<double, int?>? VisionAt { get; init; }

        /// <summary>The flags by read and drawn tick, over <see cref="VisionAt"/> when set (B873 review 10, item 2).</summary>
        public System.Func<double, double, int?>? VisionAtRead { get; init; }

        /// <summary>The flags the playthrough gave an event at a tick (B876); null answers none.</summary>
        public System.Func<double, int?>? PlayedBefore { get; init; }

        /// <summary>The tick of each event asked about, in order.</summary>
        public List<int> HeardTicks { get; } = [];

        public int? VisionPlayedBefore(SceneGameEvent fired)
        {
            HeardTicks.Add(fired.Tick);

            return PlayedBefore?.Invoke(fired.Tick);
        }

        /// <summary>The read tick of each vision call, in order.</summary>
        public List<double> VisionReads { get; } = [];

        /// <summary>The host frame each vision call carried (B873 review 14, item 1): null outside one.</summary>
        public List<long?> VisionHostFrames { get; } = [];

        /// <summary>The frame's vision and props calls, in order.</summary>
        public List<string> FrameOrder { get; } = [];

        public VisionFrame? VisionFrameAt(double frameRead, double tick, long? hostFrame = null)
        {
            FrameOrder.Add("vision");
            VisionReads.Add(frameRead);
            VisionHostFrames.Add(hostFrame);

            return (VisionAtRead?.Invoke(frameRead, tick) ?? VisionAt?.Invoke(tick) ?? VisionFlags) is { } flags
                ? new VisionFrame(flags, flags, new ConVarPlayback())
                : null;
        }

        /// <summary>The one entity the source calls dormant, at tick 12 only (B69).</summary>
        public int? AsleepEntity { get; init; }

        public bool IsDormantAt(int entity, double tick) => entity == AsleepEntity && System.Math.Abs(tick - 12d) < 1e-9;

        /// <summary>The asleep entity's spell began at 5, asked at tick 12 only (B69 review 6).</summary>
        public int? DormantSinceAt(int entity, double tick) => IsDormantAt(entity, tick) ? 5 : null;

        /// <summary>The asleep entity's no-draw prop, asked at tick 12 only (B903).</summary>
        public SceneProp? Hidden { get; init; }

        public SceneProp? HiddenPropAt(int entity, double tick) => IsDormantAt(entity, tick) ? Hidden : null;

        /// <summary>What the presenter passed as <c>IsInterpolationEnabled()</c> (B399).</summary>
        /// <remarks>
        /// **Nullable so "never asked" and "asked with false" are different observations.** A plain
        /// bool starting false would let a presenter that dropped the argument entirely pass the
        /// paused assertion.
        /// </remarks>
        public bool? LastPlayersInterpolating { get; private set; }

        /// <summary>The same, for the prop sampling.</summary>
        public bool? LastPropsInterpolating { get; private set; }

        /// <summary>Every <c>FRAME_START</c> the presenter announced, in order (B860).</summary>
        public List<double> FrameStarts { get; } = [];

        /// <summary>The tick each announced frame draws, which scopes the start to that frame (B860 review 2, Fable).</summary>
        public List<double> FrameTicks { get; } = [];

        public void FrameStart(double lastRead, double frameTick)
        {
            FrameStarts.Add(lastRead);
            FrameTicks.Add(frameTick);
        }

        /// <summary>The viewer's pause as each show handed it (B880 review 15, item 7).</summary>
        public List<int?> ViewerPauses { get; } = [];

        public void ViewerPause(int? resumedAt) => ViewerPauses.Add(resumedAt);

        /// <summary>The recording's client clock, for a server pause (B880 review 16, item 3a).</summary>
        public ClientClock Clock { get; init; } = ClientClock.None;

        /// <summary>Each bone-setup report's tick, and the props sampled before it in the same call order (B878).</summary>
        public List<(double Tick, int PropCallsBefore)> SetUpReports { get; } = [];

        public void BonesSetUp(IReadOnlySet<int> entities, double tick) => SetUpReports.Add((tick, PropCalls));

        /// <summary>Every player sample's tick and whether it interpolated, in order (B876 review 7 C).</summary>
        public List<(double Tick, bool Interpolating)> PlayerSamples { get; } = [];

        public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true)
        {
            PlayerCalls++;
            LastTick = tick;
            LastPlayersInterpolating = interpolating;
            PlayerSamples.Add((tick, interpolating));

            if (_firstBuffer is null)
            {
                _firstBuffer = into;
            }
            else if (!ReferenceEquals(_firstBuffer, into))
            {
                SawOneBufferThroughout = false;
            }

            // Clears first, exactly as `DemoTimeline` does, so the presenter is exercised against
            // the contract its production source honours rather than a laxer one.
            into.Clear();

            for (int player = 0; player < Players; player++)
            {
                into.Add(default);
            }
        }

        private ICollection<ScenePlayer>? _firstBuffer;

        /// <summary>Props this stub hands over at every tick, so a scene has something to filter.</summary>
        public IReadOnlyList<SceneProp> Props { get; init; } = [];

        public void PropsAt(
            double tick,
            ICollection<SceneProp> into,
            int? viewEntity = null,
            bool interpolating = true)
        {
            FrameOrder.Add("props");
            PropCalls++;
            LastPropsInterpolating = interpolating;
            LastViewEntity = viewEntity;
            into.Clear();

            foreach (SceneProp prop in Props)
            {
                into.Add(prop);
            }
        }

        /// <summary>What round this stub claims, and whether it was asked.</summary>
        public int? RoundState { get; init; }

        public int RoundStateCalls { get; private set; }

        public int? RoundStateAt(double tick)
        {
            RoundStateCalls++;
            return RoundState;
        }

        /// <summary>Who recorded it, so a test can assert the fact reaches the moment (B354).</summary>
        public int? Recorder { get; init; }

        /// <summary>Which entities were told what, so a test can assert the fact travelled.</summary>
        public List<(int Entity, IReadOnlyList<bool> Looping, bool StaticProp)> NewModels { get; } = [];

        public void OnNewModel(
            int entityIndex, int serial, string model, IReadOnlyList<bool> looping, bool staticProp, System.Func<int, bool>? sequenceLoops = null) =>
            NewModels.Add((entityIndex, looping, staticProp));
    }
}
