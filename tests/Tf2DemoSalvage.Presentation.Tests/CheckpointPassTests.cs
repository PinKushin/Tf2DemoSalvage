using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **The background checkpoint pass and the seek it serves** (D271, above Valve; the owner's choice): the pass's
/// checkpoints are a playthrough's, and a seek past its progress draws the approximate rebuild at once and the exact one
/// when the pass reaches it, keeping nothing approximate. Over a synthetic demo of one scout, whose feet and the frame clock
/// are state a checkpoint holds; that a light step keeps the models' own state is `LightStepTests` (Scene).
/// </summary>
public sealed partial class CheckpointPassTests
{
    private const int Looping = 1;

    /// <summary>A red scout from tick 100 to 1000, walking back and forth, jumping at 300 and landing at 320.</summary>
    private static readonly byte[] Bytes = Jumping(turns: false, 300);

    /// <summary>What a host that played <see cref="Bytes"/> through read: every playthrough's sound updates hear it.</summary>
    private static readonly Lazy<HostReads?> BytesHeard = new(static () => HostReads.Of(SyntheticEffects.Played(Bytes)));

    /// <summary>
    /// The same scout, jumping at each of <paramref name="jumps"/> and landing 20 ticks later; turning, he stands and his eyes
    /// turn 30 degrees further three ticks before each checkpoint tick, so his feet (`PlayerFeet`, which a checkpoint keeps)
    /// are mid-turn at each, where a view that samples him otherwise would see them elsewhere.
    /// </summary>
    private static byte[] Jumping(bool turns, params int[] jumps) => SyntheticPlayer.DemoOfGestures(
        0.015f,
        SceneTeams.Red,
        SyntheticPlayer.ScoutClass,
        rules: null,
        alwaysLoser: false,
        [
            .. Enumerable.Range(100, 901).Select(tick =>
            {
                int? jumped = jumps.Where(jump => tick >= jump && tick < jump + 20).Select(static jump => (int?)jump).FirstOrDefault();

                return new SyntheticPlayer.GestureSnapshot(
                    tick,
                    jumped is { } at ? tick - at + 1f : 0f,
                    jumped is not null ? 0 : PlayerActivityState.OnGround)
                {
                    X = turns ? 64f : 64f + (tick % 200),
                    Events = jumps.Contains(tick) ? [PlayerAnimEvent.Jump] : [],
                    Blasts = tick >= FirstBlast && (tick - FirstBlast) % BlastEvery == 0 ? 1 : 0,
                    EyeYaw = turns ? ((tick + 3) / SceneCheckpoints.SpacingTicks % 12 * 30f) - 180f : null,
                };
            }),
        ]);

    /// <summary>A jump every 150 ticks and a turn before every checkpoint, so the kept state moves at each.</summary>
    private static readonly byte[] JumpingInEveryWindow = Jumping(turns: true, 300, 450, 600, 750, 900);

    /// <summary>
    /// The pass, walked to the demo's end on its own thread over its own timeline, keeps at every checkpoint tick the state a
    /// playthrough keeps there: a second pipeline over a third timeline from the same bytes, each tick built through the light
    /// step's view and posed in full (no light step), entities only, against the view that sees nothing. The control: the
    /// state holds the scout's cycle and moves from one checkpoint to the next.
    /// </summary>
    [Test]
    public void Pass_EveryCheckpoint_EqualsAPlaythroughsFullStep()
    {
        using CheckpointPass pass = new(DemoTimeline.Build(Bytes), static _ => Pipe.Over(DemoTimeline.Build(Bytes)).Posing, NullLogger.Instance);

        ShouldEqualAPlaythrough(pass, Bytes);
    }

    /// <summary>
    /// The pass over the turning scout (a jump and a turn every 150 ticks) keeps what a playthrough keeps: the whole-timeline
    /// pass at the state the view tests below use. (B876: the pass is one whole timeline again, the lead's call; the windowed
    /// pass and its span cutting are removed with their two tests.)
    /// </summary>
    [Test]
    public void Pass_ATurningScout_EveryCheckpointEqualsAPlaythroughsFullStep()
    {
        using CheckpointPass pass = new(
            DemoTimeline.Build(JumpingInEveryWindow), static _ => Pipe.Over(DemoTimeline.Build(JumpingInEveryWindow)).Posing, NullLogger.Instance);

        ShouldEqualAPlaythrough(pass, JumpingInEveryWindow);
    }

    private static void ShouldEqualAPlaythrough(CheckpointPass pass, byte[] bytes)
    {
        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        Pipe played = Pipe.Over(DemoTimeline.Build(bytes));
        DemoTimeline timeline = played.Posing.Timeline;
        List<(string Models, string? Feet)> compared = [];

        // The playthrough is played frames under a camera (B876 review 7 A: production against production).
        played.Moment.EntitiesOnly = true;
        played.Moments.PreRolls = true;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            played.Moments.Show(tick, LightStep.View(tick));
            played.Moments.PoseNow(Watching.Frustum(), default, eye: Watching.Origin);
            played.Models.TakeFiredEvents([]);

            if (tick % SceneCheckpoints.SpacingTicks == 0)
            {
                (string, string?) expected = (played.Models.Save().Fingerprint(), played.Moments.Source?.SaveFeet()?.Fingerprint());

                pass.Into.FingerprintAt(tick).ShouldBe(expected, $"the checkpoint at {tick}");
                compared.Add(expected);
            }
        }

        compared.Count.ShouldBeGreaterThanOrEqualTo(6, "the control: the demo runs past 900");
        compared[0].Feet.ShouldNotBeNull().ShouldContain(" 1=(FeetYaw", Case.Sensitive, "the control: the scout's feet are held");
        compared.Select(static kept => kept.Models + kept.Feet).ShouldBeUnique("the control: the state moves");
    }

    /// <summary>
    /// **A seek's light ticks inside one host frame keep the pass's checkpoints** (D271; B876 review 7 D): production poses a
    /// seek's batch inside a host frame, and each light tick is its own frame of the playthrough, reading on from the one
    /// before — not the batch's first read. The seek to 500 from the demo's start keeps 133 and 266, each equal to the pass's.
    /// The control: the two checkpoints differ.
    /// </summary>
    [Test]
    public void Seek_InsideAHostFrame_KeepsThePassesCheckpoints()
    {
        using CheckpointPass pass = new(DemoTimeline.Build(JumpingInEveryWindow), static _ => Pipe.Over(DemoTimeline.Build(JumpingInEveryWindow)).Posing, NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");

        Seeker seek = new(bytes: JumpingInEveryWindow) { Playing = true };

        seek.Frames.HostFrame(true);
        seek.Show(500d);
        seek.Frames.HostFrame(false);

        pass.Into.FingerprintAt(133).ShouldNotBe(pass.Into.FingerprintAt(266), "the control: the state moves");
        seek.Frames.CheckpointStore.FingerprintAt(133).ShouldBe(pass.Into.FingerprintAt(133));
        seek.Frames.CheckpointStore.FingerprintAt(266).ShouldBe(pass.Into.FingerprintAt(266));
    }

    /// <summary>
    /// **A seek's HUD hears each tick of its reach on the host standing on that tick** (D275, D283 group G): the HUD's
    /// listeners read the world as the frame at that tick left it, so its pre-roll is frames of the one walk, which starts
    /// at a checkpoint before the reach. Seeking to 1000 with the pass's checkpoints, every tick the HUD asks the window for,
    /// from a reach before the target, has the walk's host landed on it. Before group G the HUD's ticks before the scene's
    /// window ran ahead of the walk, with no host on them.
    /// </summary>
    [Test]
    public void Seek_WithAHud_HearsEachTickOfItsReachOnTheHostStandingOnIt()
    {
        using DemoPlayback playback = Walked();
        Seeker seek = new(playback: playback) { Playing = true };
        using CheckpointPass pass = new(seek.Timeline, static _ => Pipe.Over(DemoTimeline.Build(Bytes)).Posing, NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        seek.Frames.Follow(pass);
        List<(int Tick, int? Landed)> asked = WithAHud(seek);
        seek.Frames.BuildOverlay(
            new OverlayFrame(seek.Timeline, null, "cp_test", seek.Timeline.FirstTick, 1280, 720, new CrosshairSettings(), 0, false, 0.016d, false, null), null);
        asked.Clear();

        seek.Show(1000d);

        ShouldHaveHeardTheReachOnTheHost(asked, seek.Timeline, 1000);
    }

    /// <summary>
    /// **An overlay's reset that no seek led to walks too** (D275, D283 group G): a seek run before the HUD existed leaves the
    /// first overlay to reset, which is a seek to its own tick run to its landing — each tick of the reach heard on the host
    /// standing on it. Before group G the overlay heard those ticks on its own, with no walk and no host.
    /// </summary>
    [Test]
    public void BuildOverlay_AResetNoSeekLedTo_HearsEachTickOfItsReachOnTheHostStandingOnIt()
    {
        using DemoPlayback playback = Walked();
        Seeker seek = new(playback: playback) { Playing = true };
        using CheckpointPass pass = new(seek.Timeline, static _ => Pipe.Over(DemoTimeline.Build(Bytes)).Posing, NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        seek.Frames.Follow(pass);
        seek.Show(1000d);

        List<(int Tick, int? Landed)> asked = WithAHud(seek);
        seek.Frames.BuildOverlay(
            new OverlayFrame(seek.Timeline, null, "cp_test", 1000, 1280, 720, new CrosshairSettings(), 0, false, 0.016d, false, null), null);

        ShouldHaveHeardTheReachOnTheHost(asked, seek.Timeline, 1000);
    }

    /// <summary>Every tick of the HUD's reach before <paramref name="target"/> asked once, in order, each on a host landed there.</summary>
    private static void ShouldHaveHeardTheReachOnTheHost(List<(int Tick, int? Landed)> asked, DemoTimeline timeline, int target)
    {
        int reach = WindowReach.HudTicks(new WindowSettings(), timeline.IntervalPerTick);
        int from = Math.Max(timeline.FirstTick, target - reach);
        List<(int Tick, int? Landed)> heard = [.. asked.Where(pair => pair.Tick < target)];

        heard.Select(pair => pair.Tick).ShouldBe(Enumerable.Range(from, target - from), "the control: the HUD heard its reach");
        heard.Where(pair => pair.Landed != pair.Tick).ShouldBeEmpty();
    }

    /// <summary>Attaches a HUD whose window records each tick asked and the tick the walk's host had landed on then.</summary>
    private static List<(int Tick, int? Landed)> WithAHud(Seeker seek)
    {
        List<(int Tick, int? Landed)> asked = [];
        TimelineMoments moments = (TimelineMoments)seek.Moments.Source!;

        seek.Frames.AttachHud(new HudWindow(
            new FpsPanelTests.SolidGdi(),
            static () => GameContent.Open(null, NullLoggerFactory.Instance),
            static () => "cp_test",
            tick =>
            {
                asked.Add((tick, moments.LandedHost(tick)?.PlaybackTick));

                return (new HudView(seek.Timeline, tick, null, null, null, null, 1f, 90f, CameraMode.Free, null), [], seek.Frame(tick));
            },
            static () => default,
            static () => 2.5d,
            static () => null,
            static () => null));

        return asked;
    }

    /// <summary>
    /// A seek past the pass's progress draws at once — every entity forgotten, nothing restored, the target's own window posed
    /// (133 ticks) — keeps nothing, and is owed its exact frame; once the pass has reached it, the next frame rebuilds it from
    /// the pass's checkpoint at 266 (183 ticks) and redraws 450 with nothing more asked. A seek behind the pass is exact at
    /// once.
    /// </summary>
    [Test]
    public void Seek_BeforeThePassReachesIt_IsApproximateThenExactOnceItHas()
    {
        using ManualResetEventSlim gate = new();
        Seeker seek = new();
        using CheckpointPass pass = new(
            seek.Timeline,
            token =>
            {
                gate.Wait(token);
                return Pipe.Over(DemoTimeline.Build(Bytes)).Posing;
            },
            NullLogger.Instance);

        seek.Frames.Follow(pass);
        seek.Show(450d);

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 133 ticks before 450 ").ShouldBe(1, "the approximate window");
        seek.Frames.Approximate.ShouldBeTrue();
        pass.Into.Count.ShouldBe(0, "nothing approximate is kept");
        seek.Frames.StepSkip(seek.Window(450d)).ShouldBeFalse("the control: owed, and not due while the pass waits");

        gate.Set();
        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        seek.Shown.Clear();

        seek.Frames.StepSkip(seek.Window(450d)).ShouldBeTrue("the exact frame, with nothing asked");

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 183 ticks before 450 ").ShouldBe(1, "restored from the pass's 266");
        seek.Frames.Approximate.ShouldBeFalse();
        seek.Shown[^1].ShouldBe(450d, "and drawn again");

        seek.Show(300d);

        seek.Render.Count($"{FramePresenter.RewindRebuiltLine} 166 ticks before 300 ").ShouldBe(1, "exact at once from 133");
        seek.Frames.Approximate.ShouldBeFalse();
    }

    /// <summary>
    /// **The owed exact frame is the one shown** (D271; B876 review 7 F, Fable L1): an approximate seek to 450, a played frame
    /// at 450.5 inside the same whole tick, then paused; once the pass reaches it, the exact rebuild — paused, so the full one —
    /// redraws 450.5, not 450. The control: the approximate seek drew 450.
    /// </summary>
    [Test]
    public void Seek_ApproximateThenPlayedOnInsideItsTickThenPaused_SnapsToTheFractionShown()
    {
        using ManualResetEventSlim gate = new();
        Seeker seek = new() { Playing = true };
        using CheckpointPass pass = Gated(seek, gate, Bytes);

        seek.Frames.Follow(pass);
        seek.Show(450d);
        seek.Shown[^1].ShouldBe(450d, "the control: the approximate seek drew 450");
        seek.Play(450.5d);
        seek.Playing = false;

        gate.Set();
        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        seek.Shown.Clear();

        seek.Frames.StepSkip(seek.Window(450.5d)).ShouldBeTrue("the exact frame, with nothing asked");
        seek.Frames.Approximate.ShouldBeFalse();
        seek.Shown[^1].ShouldBe(450.5d);
    }

    /// <summary>
    /// **While playing, an approximate seek is made exact without replaying the past** (B876 review 8 item 2; Fable H2, the
    /// lead's design): the pass reaches the seek's tick while the transport plays on from 450, a frame of 2.5 ticks at a
    /// time. No frame holds the clock or draws other than the transport's moment; the first frame crossing a checkpoint tick a
    /// pre-roll past the landing (665) puts the checkpoint's state into the live models in place, and from there the models
    /// equal a playthrough one frame a tick to 665 that then plays the same frames. The controls: approximate until then; the
    /// state moves (the scout jumps and turns every 150 ticks); with no adoption the models would differ from the playthrough.
    /// </summary>
    /// <param name="pausedFirst">Whether the seek was made paused and played on after (review 8, 5c's case).</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Seek_ApproximateWhilePlaying_AdoptsTheFirstKeptCheckpointItCrosses(bool pausedFirst)
    {
        using ManualResetEventSlim gate = new();
        Seeker seek = new(bytes: JumpingInEveryWindow) { Playing = !pausedFirst };
        using CheckpointPass pass = Gated(seek, gate, JumpingInEveryWindow);

        seek.EntitiesOnly();
        seek.Frames.Follow(pass);
        seek.Show(450d);
        seek.Frames.Approximate.ShouldBeTrue("the control: drawn ahead of the pass");

        gate.Set();
        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        seek.Playing = true;

        string? adopted = null;
        double[] frames = [.. Enumerable.Range(1, 120).Select(static frame => 450d + (frame * 2.5d))];

        foreach (double shown in frames)
        {
            seek.Frames.StepSkip(seek.Window(shown)).ShouldBeFalse($"no clock held at {shown}");
            seek.Shown.Clear();
            seek.Play(shown);
            seek.Shown.ShouldBe([shown], $"the transport's moment alone at {shown}");

            if (adopted is null && !seek.Frames.Approximate)
            {
                shown.ShouldBe(665d, "the first frame at or past 665");
                adopted = seek.Models.Save().Fingerprint();
            }

            seek.Frames.Approximate.ShouldBe(shown < 665d, $"exact from 665 on, at {shown}");
            Pose(seek);
        }

        adopted.ShouldBe(pass.Into.FingerprintAt(665)?.Models, "the checkpoint's state, in place");
        seek.Render.Count(FramePresenter.AdoptedLine).ShouldBe(1);
        seek.Render.Count(FramePresenter.RewindRebuiltLine).ShouldBe(1, "the approximate seek's own window, and nothing replayed after");

        // The playthrough: one frame a tick to 665, then the session's frames.
        Seeker played = new(bytes: JumpingInEveryWindow) { Playing = true };

        played.EntitiesOnly();
        played.Show(seek.Timeline.FirstTick);
        Pose(played);

        foreach (double shown in Enumerable.Range(seek.Timeline.FirstTick + 1, 665 - seek.Timeline.FirstTick).Select(static tick => (double)tick).Concat(frames.Where(static shown => shown > 665d)))
        {
            played.Play(shown);
            Pose(played);
        }

        string after = seek.Models.Save().Fingerprint();

        after.ShouldBe(played.Models.Save().Fingerprint());
        after.ShouldNotBe(adopted, "the control: the state moved after the adoption");
    }

    /// <summary>
    /// **A played frame crossing several checkpoints adopts the newest** (B876 review 9, Sonnet 3): an approximate seek to 450,
    /// the pass done, then one played frame from 450 to 950 — past 665, 798 and 931, every one a pre-roll after the landing. The
    /// frame reads on from 931, the nearest kept state behind it; adopting the first crossed (665) read on from three spacings
    /// back. The controls: approximate before the frame, exact after, and one adoption.
    /// </summary>
    /// <param name="clientStopped">
    /// Whether the client's clock as last placed is stopped while the transport plays, as in a recorded pause or the frame
    /// after a resume: the adoption asks the transport, since `Snap` declines a playing one (Sonnet, Fable, Gemini, step 2a
    /// review 8).
    /// </param>
    [TestCase(false)]
    [TestCase(true)]
    public void Seek_ApproximateThenAFrameCrossingThreeCheckpoints_AdoptsTheNewest(bool clientStopped)
    {
        using ManualResetEventSlim gate = new();
        Seeker seek = new(bytes: JumpingInEveryWindow) { Playing = true };
        using CheckpointPass pass = Gated(seek, gate, JumpingInEveryWindow);

        seek.EntitiesOnly();
        seek.Frames.Follow(pass);
        seek.Show(450d);
        seek.Frames.Approximate.ShouldBeTrue("the control: drawn ahead of the pass");

        gate.Set();
        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        seek.Client = clientStopped ? false : null;
        seek.Frames.StepSkip(seek.Window(950d)).ShouldBeFalse("no clock held");
        seek.Play(950d);

        seek.Frames.Approximate.ShouldBeFalse("the control: made exact by the frame");
        seek.Render.Count(FramePresenter.AdoptedLine).ShouldBe(1, "the control: one adoption");
        seek.Render.Count($"{FramePresenter.AdoptedLine} 931,").ShouldBe(1, "the newest crossed");
    }

    /// <summary>
    /// **The adoption takes the checkpoint's deck from its tick on** (B876 review 8 item 2): an approximate seek to 450 deals
    /// only its window, so its deck is not the playthrough's; played on two and a half ticks a frame, the frame crossing 665
    /// adopts the pass's deck there, and every frame's update from then on leaves the deck a playthrough's updates leave at
    /// that tick — nothing dealt twice across the crossing frame. The second case crosses 798 on a frame from 780 to 800, whose
    /// sound at 790 the checkpoint has dealt and whose sound at 800 it has not. The control (the first case): before it, the
    /// deck differed; the second's approximate deck happens to match the playthrough's, so its control is the sabotage that
    /// takes the checkpoint's deck at the frame's start (790 dealt twice), which reddens it.
    /// </summary>
    /// <param name="target">The approximate seek's tick.</param>
    /// <param name="step">The ticks each played frame covers.</param>
    /// <param name="crossed">The checkpoint the frames cross first, a pre-roll past the landing.</param>
    /// <param name="differs">Whether the approximate deck differs from the playthrough's before the crossing.</param>
    [TestCase(450, 2.5d, 665, true)]
    [TestCase(540, 20d, 798, false)]
    public void Seek_ApproximateWhilePlaying_AdoptsTheCheckpointsDeck(int target, double step, int crossed, bool differs)
    {
        Dictionary<int, string> played = PlayedDecks();
        SoundPresenter sound = DeckPresenter();
        using ManualResetEventSlim gate = new();
        using DemoPlayback playback = Walked();
        Seeker seek = new(sound, playback: playback) { Playing = true };
        using CheckpointPass pass = new(
            seek.Timeline,
            token =>
            {
                gate.Wait(token);
                return Pipe.Over(DemoTimeline.Build(Bytes)).Posing with { Deals = DeckDeals(), Heard = static _ => BytesHeard.Value };
            },
            NullLogger.Instance);

        seek.Frames.Follow(pass);
        seek.Show(target);
        sound.Update(new ScriptWaveDeckConformanceTests.Silent(), target, Ears, EarsRight, now: 0d, move: seek.Frames.Skip, host: seek.Heard(target));
        gate.Set();
        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");

        bool differedBefore = false;

        foreach (double shown in Enumerable.Range(1, 120).Select(frame => target + (frame * step)).Where(static shown => shown <= 1000d))
        {
            seek.Frames.StepSkip(seek.Window(shown)).ShouldBeFalse();
            seek.Play(shown);
            sound.Update(new ScriptWaveDeckConformanceTests.Silent(), (int)shown, Ears, EarsRight, now: 0d, move: seek.Frames.Skip, host: seek.Heard((int)shown));

            string deck = sound.SaveDeck().Fingerprint();
            seek.Frames.Approximate.ShouldBe(shown < crossed, $"exact from {crossed} on, at {shown}");

            if (shown >= crossed)
            {
                deck.ShouldBe(played[(int)shown], $"the playthrough's deck at {shown}");
            }
            else
            {
                differedBefore |= deck != played[(int)shown];
            }
        }

        differedBefore.ShouldBe(differs, "the control: whether the approximate seek's deck was the playthrough's");
    }

    /// <summary>
    /// A scout walking 66 units a second, waist deep (`WL_Waist`), from 100 to 700, his class named by a player resource so
    /// he is drawn and posed: each footstep (event 7001) turns `UpdateStepSound`'s shared skip counter (`iSkipStep`) whether
    /// or not a surface is found, so a step leaves its mark on the feet a checkpoint keeps with no map.
    /// </summary>
    private static readonly byte[] Wading = SyntheticPlayer.DemoOfGestures(
        0.015f,
        SceneTeams.Red,
        SyntheticPlayer.ScoutClass,
        rules: null,
        alwaysLoser: false,
        [
            .. Enumerable.Range(100, 601).Select(static tick => new SyntheticPlayer.GestureSnapshot(tick, 0f, PlayerActivityState.OnGround)
            {
                X = 64f + tick,
                WaterLevel = 2,
                PlayerResource = true,
                ClientSideAnimation = true,
            }),
        ]);

    /// <summary>
    /// **The oracle for the footsteps**: the deck and feet a playthrough one frame a tick deals, each tick's played frame
    /// posed under the watching camera and its fired events dealt as a played frame deals them.
    /// </summary>
    private static Dictionary<int, string> PlayedSteps(bool footsteps)
    {
        DemoTimeline timeline = DemoTimeline.Build(Wading);
        Pipe played = Pipe.Over(timeline, footsteps: footsteps);
        SoundPresenter deals = DeckDeals(timeline);
        Dictionary<int, string> kept = [];
        List<FiredAnimationEvent> fired = [];

        played.Moment.EntitiesOnly = true;
        played.Moments.PreRolls = true;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            played.Moments.Show(tick, LightStep.View(tick));
            played.Moments.PoseNow(Watching.Frustum(), default, eye: Watching.Origin);
            fired.Clear();
            played.Models.TakeFiredEvents(fired);
            deals.EmitAnimationSounds(tick, fired, played.Moments.Source);
            deals.DealOnly(tick);
            kept[tick] = deals.SaveDeck().Fingerprint();
        }

        return kept;
    }

    /// <summary>
    /// **A footstep fired through the light step** (B876 review 8 item 4; D261): the background pass's light ticks walk the
    /// drawn scout's events, deal each 7001 as a played frame does, and keep the feet in every checkpoint — equal to the
    /// playthrough's at each. The controls: the feet move (the same demo with no footstep event keeps other feet), and the
    /// scout is posed at all (his cycle is in the checkpoint).
    /// </summary>
    [Test]
    public void Pass_AFootstepEvent_KeepsThePlaythroughsFeet()
    {
        Dictionary<int, string> played = PlayedSteps(footsteps: true);
        Dictionary<int, string> silent = PlayedSteps(footsteps: false);
        using CheckpointPass pass = new(
            DemoTimeline.Build(Wading),
            static _ =>
            {
                Posing posing = Pipe.Over(DemoTimeline.Build(Wading), footsteps: true).Posing;

                return posing with { Deals = DeckDeals(posing.Timeline) };
            },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        foreach (int tick in new[] { 133, 266, 399, 532, 665 })
        {
            pass.Into.SoundsAt(tick).ShouldBeOfType<SavedDeals>().Fingerprint().ShouldBe(played[tick], $"the feet at {tick}");
        }

        // The skip counter runs 0, 1, 2, 3, 0 a step (`iSkipStep`), so it reads the steps modulo four: two by 266 and 532.
        played[266].ShouldContain("steps skip 2 ", Case.Sensitive, "the control: the footsteps fired");
        played[532].ShouldContain("steps skip 2 ", Case.Sensitive);
        silent.Values.ShouldAllBe(static feet => feet.Contains("steps skip 0 "), "the control: no event, no step");

        pass.Into.FingerprintAt(266)?.Models.ShouldContain($"cycles {ScoutEntity}=", Case.Sensitive, "the control: the scout is posed");
    }

    /// <summary>
    /// **A first-person viewmodel's `AE_CL_PLAYSOUND` is the demo camera's deal alone** (D272; B876 fix 8d item 2): a
    /// point-of-view demo's recorder holding one viewmodel whose sequences fire the deck's script at a quarter cycle, stepped
    /// by the light step under a first-person demo camera following him, deals that script into the demo camera's deck and
    /// not into the camera-free deck every seek starts from. The control: the same steps under a third-person shot (no
    /// viewmodel drawn) leave both decks as they started.
    /// </summary>
    /// <param name="firstPerson">Whether the demo's camera is the recorder's eyes.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Step_AFirstPersonViewmodelsPlaySound_DealsIntoTheDemoCamerasDeckAlone(bool firstPerson)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoWithViewmodel(owner: null));
        Pipe pipe = Pipe.Over(timeline, sounds: true);

        // As `DemoSystems.Bind` sets it for the window's and the pass's moments.
        pipe.Moment.Viewmodels = new TimelineViewmodels(timeline);

        SoundPresenter deals = SoundPresenter.DealsOnly(DeckPresenter().Scripts!, timeline: timeline);
        SoundPresenter view = SoundPresenter.DealsOnly(DeckPresenter().Scripts!, timeline: timeline);
        string fresh = deals.SaveDeck().Fingerprint();
        LightStep step = new(pipe.Moments, pipe.Moment, pipe.Models)
        {
            Camera = _ => new DemoShot(Watching, FirstPerson: firstPerson, Followed: firstPerson ? 1 : null),
        };

        for (int tick = timeline.FirstTick; tick <= timeline.FirstTick + 200; tick++)
        {
            step.Step(tick, deals, view);
        }

        deals.SaveDeck().Fingerprint().ShouldBe(fresh, "the camera-free deck takes no view's sound");

        if (firstPerson)
        {
            view.SaveDeck().Fingerprint().ShouldNotBe(fresh, "the demo camera's deck dealt the viewmodel's sound");
        }
        else
        {
            view.SaveDeck().Fingerprint().ShouldBe(fresh, "the control: no viewmodel drawn, nothing dealt");
        }
    }

    /// <summary>
    /// **A footstep fired through a seek's window** (B876 review 8 item 4; D261): a cold seek to 450 through
    /// `FramePresenter`, playing, poses the scout from the first tick — light ticks, then the window under the watching
    /// camera — deals each 7001, and lands with the playthrough's feet after 449. The control: with no footstep event the
    /// feet differ.
    /// </summary>
    [Test]
    public void Seek_AFootstepEventInThePreRoll_LandsThePlaythroughsFeet()
    {
        Dictionary<int, string> played = PlayedSteps(footsteps: true);
        SoundPresenter sound = DeckPresenter();
        Seeker seek = new(sound, bytes: Wading, footsteps: true) { Playing = true };

        seek.Frames.CameraAt = static _ => Watching;
        seek.Show(450d);

        sound.SaveDeck().Fingerprint().ShouldBe(played[449]);
        played[449].ShouldNotContain("steps skip 0 ", Case.Sensitive, "the control: the footsteps fired");
        PlayedSteps(footsteps: false)[449].ShouldContain("steps skip 0 ", Case.Sensitive, "the control: no event, no step");
    }

    private static CheckpointPass Gated(Seeker seek, ManualResetEventSlim gate, byte[] bytes) =>
        new(
            seek.Timeline,
            token =>
            {
                gate.Wait(token);
                return Pipe.Over(DemoTimeline.Build(bytes)).Posing;
            },
            NullLogger.Instance);

    /// <summary>A played frame's pose and event walk under the watching camera.</summary>
    private static void Pose(Seeker seeker)
    {
        seeker.Moments.PoseNow(Watching.Frustum(), default, eye: Watching.Origin);
        seeker.Models.TakeFiredEvents([]);
    }

    /// <summary>
    /// **A seek under way when the pass restarts begins again over the new store** (B876 review 8, 5a; Fable L1): a pass that
    /// ended short (cancelled before its first tick) leaves a seek to 900 posing from the demo's first tick, keeping every
    /// checkpoint it crosses; a `demo_*` change restarts the pass, and the seek's light ticks, posed under the old setting,
    /// must not keep into the new pass's store. Begun again, the seek is approximate (the new pass has not reached it) and
    /// keeps nothing. The control: the seek was keeping checkpoints before the restart.
    /// </summary>
    [Test]
    public void RestartSeek_ASeekKeepingCheckpointsWhenThePassRestarts_KeepsNoneIntoTheNewStore()
    {
        Seeker seek = new() { Playing = true };
        CheckpointPass ended = new(seek.Timeline, static _ => null, NullLogger.Instance);

        ended.Join(TimeSpan.FromMinutes(1)).ShouldBeTrue("the old pass ended short");
        seek.Frames.Follow(ended);
        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(900d);

        for (int frame = 0; frame < 40; frame++)
        {
            seek.Frames.StepSkip(seek.Window(900d));
        }

        seek.Frames.Checkpoints.ShouldBeGreaterThan(0, "the control: the seek keeps the checkpoints it crosses");

        using ManualResetEventSlim gate = new();
        using CheckpointPass restarted = new(
            seek.Timeline,
            token =>
            {
                gate.Wait(token);
                return Pipe.Over(DemoTimeline.Build(Bytes)).Posing;
            },
            NullLogger.Instance);

        seek.Frames.Follow(restarted);
        seek.Frames.RestartSeek();
        seek.Frames.FinishSkip();

        restarted.Into.Count.ShouldBe(0);
        seek.Frames.Approximate.ShouldBeTrue("begun again ahead of the new pass");
        gate.Set();
        ended.Dispose();
    }

    /// <summary>
    /// **An owed exact rebuild goes with its demo** (B876 review 8, 5d; GLM 4): a demo or map change drops the seek
    /// (`DropSkip`), and the approximate frame's owed rebuild with it. The control: owed before.
    /// </summary>
    [Test]
    public void DropSkip_WithAnExactRebuildOwed_OwesNothing()
    {
        using ManualResetEventSlim gate = new();
        Seeker seek = new();
        using CheckpointPass pass = new(
            seek.Timeline,
            token =>
            {
                gate.Wait(token);
                return Pipe.Over(DemoTimeline.Build(Bytes)).Posing;
            },
            NullLogger.Instance);

        seek.Frames.Follow(pass);
        seek.Show(450d);
        seek.Frames.Approximate.ShouldBeTrue("the control: owed");

        seek.Frames.DropSkip();

        seek.Frames.Approximate.ShouldBeFalse();
        gate.Set();
    }

    /// <summary>
    /// **A pre-roll's window is posed through the camera the view would have at each of its ticks** (D271, the lead's design):
    /// the camera is asked for 317 to 449 and no light tick, and each tick's world pass collates under that camera's frustum
    /// (the models' own record of the view they collated by, `EntityModelSet.WorldView`), where with no camera it collates
    /// under the view that sees nothing — the control.
    /// </summary>
    [Test]
    public void Seek_TheWindowsTicks_ArePosedThroughTheCameraAtEach()
    {
        Seeker blind = new();

        blind.Show(450d);

        blind.Models.WorldView.ShouldNotBeNull().Frustum.SeesNothing.ShouldBeTrue("the control: with no camera the window draws nothing");

        Seeker seek = new();
        List<int> asked = [];
        List<bool> collatedByACamera = [];

        seek.Frames.CameraAt = tick =>
        {
            collatedByACamera.Add(seek.Models.WorldView is { Frustum: { IsBuilt: true, SeesNothing: false } });
            asked.Add((int)tick);

            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Show(450d);

        // Paused: the window runs through the target (review 7 C).
        asked.ShouldBe([.. Enumerable.Range(317, 450 - 317 + 1)]);
        collatedByACamera.Skip(1).ShouldAllBe(static camera => camera, "every window tick after the first collated by its camera");
        seek.Models.WorldView.ShouldNotBeNull().Frustum.SeesNothing.ShouldBeFalse();
    }

    /// <summary>
    /// **A paused seek's window asks its camera as the played frame it is** (D270; Sonnet, B944 review 4): the camera is asked
    /// while the window's show still plays through, so a first-person or chase camera that reads the moment's `Playing`
    /// follows the bodies just shown, rather than asking paused and holding the host at its last received for the pose and
    /// sounds after it. The control is the transport, paused throughout.
    /// </summary>
    [Test]
    public void Seek_PausedTheWindowsCamera_IsAskedWhileTheWindowPlaysThrough()
    {
        Seeker seek = new();
        List<bool> playsThrough = [];
        seek.Frames.CameraAt = tick =>
        {
            playsThrough.Add(seek.Moments.PlaysThrough);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };

        seek.Show(450d);

        seek.Playing.ShouldBeFalse("the control: a seek made paused");
        playsThrough.Count.ShouldBe(450 - 317 + 1);
        playsThrough.ShouldAllBe(static through => through);
        seek.Moments.PlaysThrough.ShouldBeFalse("given back once the window is posed");
    }

    /// <summary>
    /// **A paused seek spread over frames stays played through between its window's batches** (D270; Fable, B944 review 6):
    /// a frame between batches draws the window tick posed last, so its camera, asked paused, would compute that tick's view
    /// again and step the observer camera once more than the same seek in one call. The control: window ticks ran on
    /// several frames before the landing gave the flag back.
    /// </summary>
    [Test]
    public void StepSkip_PausedBetweenTheWindowsBatches_StaysPlayedThroughToTheLanding()
    {
        Seeker seek = new();
        int windowTicks = 0;
        seek.Frames.CameraAt = _ =>
        {
            windowTicks++;
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(450d);

        int betweenBatches = 0;

        for (int frame = 0; frame < 400 && seek.Frames.Skipping; frame++)
        {
            if (windowTicks > 0)
            {
                betweenBatches++;
                seek.Moments.PlaysThrough.ShouldBeTrue($"between batches with {windowTicks} window ticks posed");
            }

            seek.Frames.StepSkip(seek.Window(450d));
        }

        seek.Frames.Skipping.ShouldBeFalse("the control: the seek landed");
        betweenBatches.ShouldBeGreaterThan(1, "the control: the window spread over frames");
        seek.Moments.PlaysThrough.ShouldBeFalse("given back by the landing");
    }

    /// <summary>
    /// **A jump the walk has yet to reach freezes the frame drawn, as TF2's skip does** (D292): a spread seek holds before its
    /// window's first tick, showing nothing new, while the host's jump there would wait on the walk, and enters it once the
    /// walk can land it. Each held frame is read as a playing frame at the tick it draws, as a first-person camera and the
    /// client sounds read it: taken there, the jump would land where it started and end the hold (Sonnet, the lead, step 2a
    /// review 1). The control: the walk is under way and the jump waited over several frames.
    /// </summary>
    [Test]
    public void StepSkip_AJumpTheWalkHasYetToReach_HoldsTheFrameDrawnUntilItCanLand()
    {
        Seeker seek = new() { Playing = true };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        TimelineMoments moments = new(seek.Timeline) { Playback = playback, Jumps = () => jumps };
        seek.Moments.Source = moments;
        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");
        int drawn = seek.Timeline.FirstTick + 20;
        List<SceneProp> props = [];

        for (int frame = 0; frame < 400 && playback.WaitsFor(drawn); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        for (int tick = seek.Timeline.FirstTick; tick <= drawn; tick++)
        {
            moments.PropsAt(tick, props);
        }

        // Shown, so the frame drawn is this demo's (review 5): a demo's first show is a seek, in one call here.
        seek.Play(drawn);
        moments.Drew(drawn).ShouldBeTrue("the control: the host drew the frame shown");
        int windowFirst = 450 - SceneCheckpoints.PreRollTicks;
        long hostDrawn = BitConverter.DoubleToInt64Bits(playback.Host.DrawnTick);
        List<double> windowTicks = [];
        seek.Frames.CameraAt = tick =>
        {
            windowTicks.Add(tick);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        FrameSkip? before = seek.Frames.Skip;
        seek.Show(450d);
        int held = 0;

        for (int frame = 0; frame < 400 && windowTicks.Count == 0; frame++)
        {
            int shown = seek.Shown.Count;

            // Asked a tick past the pre-roll: a checkpoint there starts the window one later (review 2).
            bool waits = moments.JumpWaits(windowFirst + 1);

            seek.Frames.StepSkip(seek.Window(450d));

            if (windowTicks.Count == 0)
            {
                seek.Frames.Holding.ShouldBe(waits, "held exactly while the jump waits (the lead, review 3)");
            }

            if (seek.Frames.Holding)
            {
                windowTicks.ShouldBeEmpty("held before the window while the jump waits");
                seek.Shown.Count.ShouldBe(shown, "nothing new shown while held");
                seek.Frames.Skip.ShouldBe(before, "the skip is the landing's, not a held frame's (review 2)");
                moments.HoldsFrame.ShouldBeTrue("the frame drawn, its corpses included, is the host's (review 4)");
                seek.Models.Paused.ShouldBeTrue("a held frame covers no demo time, so it walks no events (review 6)");
                moments.PropsAt(drawn, props);
                BitConverter.DoubleToInt64Bits(playback.Host.DrawnTick).ShouldBe(hostDrawn, "the host holds the frame drawn");
                held++;
                playback.WalkFrame().ShouldBeTrue("the walk reaches the window before dem_stop");
            }
        }

        held.ShouldBeGreaterThan(1, "the control: the jump waited over several frames");
        windowTicks.ShouldNotBeEmpty();
        windowTicks[0].ShouldBe(windowFirst);
        moments.HoldsFrame.ShouldBeFalse("a begun seek's light ticks pose the timeline's corpses");
        seek.Frames.Skip.ShouldNotBeNull().Skipped.ShouldBeTrue("the begun seek publishes its jump");
        seek.Frames.Skip.Tick.ShouldBe(450);
    }

    /// <summary>
    /// **A seek short enough to land in one call still freezes while its jump waits** (D292): it waits to begin, so the frame
    /// drawn holds until the walk can land it, and it publishes no skip until then (the lead, Gemini, step 2a review 1;
    /// every seat, review 2). The control: the jump waits when asked.
    /// </summary>
    [Test]
    public void Show_AShortSeekWhoseJumpWaits_HoldsBeforeItBegins()
    {
        Seeker seek = new();
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        TimelineMoments moments = new(seek.Timeline) { Playback = playback, Jumps = () => jumps };
        seek.Moments.Source = moments;
        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");
        int target = seek.Timeline.FirstTick + 5;
        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        FrameSkip? before = seek.Frames.Skip;

        moments.JumpWaits(target).ShouldBeTrue("the control: the jump waits");
        seek.Show(target);

        seek.Frames.Holding.ShouldBeTrue("held, not landed in the call");
        seek.Shown.ShouldBeEmpty();
        moments.SeekHolds.ShouldBeTrue("the host holds its frame drawn and its jump");
        moments.HoldsFrame.ShouldBeFalse("nothing of this demo was shown, so the frame drawn is not the host's (review 5)");
        seek.Frames.Skip.ShouldBe(before, "nothing published while held (review 2)");

        seek.Frames.DropSkip();

        seek.Frames.Holding.ShouldBeFalse("a dropped seek holds nothing");
        moments.SeekHolds.ShouldBeFalse();
        seek.Frames.Skip.ShouldBe(before, "a dropped hold published nothing");
    }

    /// <summary>
    /// **A jump that drops a seek under way begins at once, even while it would wait** (D292; Fable, step 2a review 3): the
    /// dropped seek has restored the scene and published its skip, so the frame drawn is no longer the last landed one. The
    /// control: the second jump waits when asked, and the first seek was under way.
    /// </summary>
    [Test]
    public void Show_AJumpDroppingASeekUnderWay_BeginsWithoutHolding()
    {
        Seeker seek = new() { Playing = true };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        TimelineMoments moments = new(seek.Timeline) { Playback = playback, Jumps = () => jumps };
        seek.Moments.Source = moments;
        int near = seek.Timeline.FirstTick + 40;
        List<SceneProp> props = [];

        for (int tick = seek.Timeline.FirstTick; tick <= seek.Timeline.FirstTick + 20; tick++)
        {
            moments.PropsAt(tick, props);
        }

        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");

        // The first seek's window starts at the demo's first tick, the tick after it asked (`HeldWindowFirst`).
        for (int frame = 0; frame < 400 && playback.WaitsFor(seek.Timeline.FirstTick + 1); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        seek.Show(near);
        seek.Frames.Skipping.ShouldBeTrue("the control: the first seek is under way");
        seek.Frames.Holding.ShouldBeFalse();
        moments.JumpWaits(450 - SceneCheckpoints.PreRollTicks + 1).ShouldBeTrue("the control: the second jump waits where the hold asks");

        jumps = 2;
        seek.Show(450d);

        seek.Frames.Holding.ShouldBeFalse("a seek dropped under way leaves nothing to hold");
        seek.Frames.Skipping.ShouldBeTrue("the second seek begins");

        // And it poses nothing off the timeline while its jump waits: its first tick is the host's.
        seek.Shown.Clear();
        int waited = 0;

        for (int frame = 0; frame < 400 && moments.JumpWaits(450 - SceneCheckpoints.PreRollTicks + 1); frame++)
        {
            seek.Frames.StepSkip(seek.Window(450d)).ShouldBeTrue("the seek takes the frame");
            seek.Shown.ShouldBeEmpty("nothing posed while the jump waits");
            playback.WalkFrame().ShouldBeTrue("the walk reaches the window before dem_stop");
            waited++;
        }

        waited.ShouldBeGreaterThan(1, "the control: the jump waited over several frames");

        // The light ticks before the window show nothing, so it is stepped to its first shown batch.
        for (int frame = 0; frame < 400 && seek.Shown.Count == 0; frame++)
        {
            seek.Frames.StepSkip(seek.Window(450d)).ShouldBeTrue();
        }

        seek.Shown.ShouldNotBeEmpty("the window poses once the walk can land it");
        playback.Host.PlaybackTick.ShouldBe((int)seek.Shown[^1], "on the host");
    }

    /// <summary>
    /// **A seek wanted in one call waits for the walk and lands on the host** (D292): `demo_gototick` returns with its target
    /// reached. The walk is held before its first command until the seek waits on it; held or spread first, the seek ends on
    /// the host standing at its target. The control: the jump waits when asked, and nothing of the demo was walked.
    /// </summary>
    /// <param name="spread">Whether the seek was made spread over frames, so held, and then wanted now.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void FinishSkip_AJumpTheWalkHasYetToReach_WaitsAndLandsOnTheHost(bool spread)
    {
        using ManualResetEventSlim walks = new();
        Thread asking = Thread.CurrentThread;
        Seeker seek = new();
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ =>
            {
                if (Thread.CurrentThread != asking)
                {
                    walks.Wait();
                }

                return new ClientEntityList(_ => false);
            },
            0);
        int jumps = 0;
        TimelineMoments moments = new(seek.Timeline) { Playback = playback, Jumps = () => jumps };
        seek.Moments.Source = moments;
        playback.WalkAhead();
        seek.Frames.SkipsAcrossFrames = spread;
        jumps = 1;

        // Let go once the seek waits on it, or after a bound for a seek that never does.
        Thread release = new(() =>
        {
            SpinWait.SpinUntil(() => asking.ThreadState.HasFlag(ThreadState.WaitSleepJoin), TimeSpan.FromSeconds(20));
            walks.Set();
        });

        try
        {
            moments.JumpWaits(450).ShouldBeTrue("the control: the walk has read nothing");
            seek.Frames.Holding.ShouldBeFalse();

            if (spread)
            {
                seek.Show(450d);
                seek.Frames.Holding.ShouldBeTrue("the control: held");
                release.Start();
                seek.Frames.FinishSkip();
            }
            else
            {
                release.Start();
                seek.Show(450d);
            }

            (playback.Host.PlaybackTick, (int)seek.Shown[^1]).ShouldBe((450, 450));
        }
        finally
        {
            walks.Set();
        }
    }

    /// <summary>
    /// **A seek's window keeps where each of its ticks drew the players** (D270): the landing's beams and glows are stepped
    /// again over those ticks, as playing stepped them. A paused landing's target is one of them; a playing one's is its own
    /// frame's to keep.
    /// </summary>
    /// <param name="playing">Whether the transport plays.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Show_ASeek_KeepsWhereItsWindowDrewThePlayers(bool playing)
    {
        Seeker seek = new() { Playing = playing };

        seek.Show(450d);

        Enumerable.Range(0, 600).Where(seek.Frames.Bursts.Drawn.Holds).ShouldBe(
            Enumerable.Range(450 - SceneCheckpoints.PreRollTicks, SceneCheckpoints.PreRollTicks + (playing ? 0 : 1)));
    }

    /// <summary>
    /// **A jump that ends a hold lands with the transport's pause, not the held frames'** (D292; every seat, step 2a review 4;
    /// Fable, reviews 5-7): a held frame covers no demo time and its client clock is stopped whatever the transport does, so
    /// the seek reads the transport's own pause (`ViewFrame.TransportPaused`). A paused seek's window plays its target, and
    /// its landing shows it again; a playing one's stops short of it (D270). The control: the held seek was made while
    /// playing.
    /// </summary>
    /// <param name="pausedWhileHeld">Whether the transport is paused while the seek is held.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Show_AJumpEndingAHold_LandsWithTheTransportsPause(bool pausedWhileHeld)
    {
        Seeker seek = new() { Playing = true };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        TimelineMoments moments = new(seek.Timeline) { Playback = playback, Jumps = () => jumps };
        seek.Moments.Source = moments;
        int near = seek.Timeline.FirstTick + 40;
        List<SceneProp> props = [];

        for (int tick = seek.Timeline.FirstTick; tick <= seek.Timeline.FirstTick + 20; tick++)
        {
            moments.PropsAt(tick, props);
        }

        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");

        for (int frame = 0; frame < 400 && playback.WaitsFor(seek.Timeline.FirstTick + 1); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        List<double> windowTicks = [];
        seek.Frames.CameraAt = tick =>
        {
            windowTicks.Add(tick);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        seek.Show(450d);
        seek.Frames.Holding.ShouldBeTrue("the control: held while playing");

        seek.Playing = !pausedWhileHeld;
        seek.DemoSeconds = 0d;
        seek.Frames.StepSkip(seek.Window(450d));
        seek.Frames.Holding.ShouldBeTrue("still held");
        jumps = 2;
        seek.Show(near);
        seek.DemoSeconds = null;

        for (int frame = 0; frame < 400 && seek.Frames.Skipping; frame++)
        {
            seek.Frames.StepSkip(seek.Window(near));
        }

        windowTicks.Contains(near).ShouldBe(pausedWhileHeld, "a paused seek's window plays its target (End = target + 1)");
    }

    /// <summary>
    /// **Over the window's frames as production fills them, a seek plays and lands as the transport** (D270, D292; Fable,
    /// step 2a review 7, whose test this is): a show's frame carries the client's running clock as last placed, a frame
    /// behind the transport and stopped while held, so the seek reads the transport's own pause. Cases: a jump ending a hold
    /// while playing, a pause then a seek before a frame is placed, a pause or a play pressed in the landing frame, and two
    /// controls.
    /// </summary>
    /// <param name="what">The case.</param>
    [TestCase("rejumpPlaying")]
    [TestCase("pauseThenSeek")]
    [TestCase("pauseInLandingFrame")]
    [TestCase("playInLandingFrame")]
    [TestCase("controlPlaying")]
    [TestCase("controlPaused")]
    public void StepSkip_OverProductionWindowFrames_LandsAsTheTransport(string what)
    {
        ArgumentNullException.ThrowIfNull(what);
        Seeker seek = new() { Playing = what is not ("playInLandingFrame" or "controlPaused") };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        TimelineMoments moments = new(seek.Timeline) { Playback = playback, Jumps = () => jumps };
        seek.Moments.Source = moments;
        int near = seek.Timeline.FirstTick + 40;
        List<SceneProp> props = [];

        for (int tick = seek.Timeline.FirstTick; tick <= seek.Timeline.FirstTick + 20; tick++)
        {
            moments.PropsAt(tick, props);
        }

        playback.WalkFrame().ShouldBeTrue();

        for (int frame = 0; frame < 400 && playback.WaitsFor(seek.Timeline.FirstTick + 1); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        List<double> windowTicks = [];
        seek.Frames.CameraAt = tick =>
        {
            windowTicks.Add(tick);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;

        // `FlyCamera`: the client's clock, running as the transport is and not while held, once a frame is placed.
        void Placed() => seek.Client = seek.Playing && !seek.Frames.Holding;

        Placed();

        if (what == "rejumpPlaying")
        {
            jumps = 1;
            seek.Show(450d);
            seek.Frames.StepSkip(seek.Window(450d));
            Placed();
            seek.Frames.Holding.ShouldBeTrue("the control: still held");
            jumps = 2;
        }
        else
        {
            seek.Playing = what != "pauseThenSeek" && seek.Playing;
            jumps = 1;
        }

        bool beganPaused = !seek.Playing;

        seek.Show(near);
        Placed();
        seek.Frames.Skipping.ShouldBeTrue("the control: spread over frames");
        bool pressInLanding = what.EndsWith("InLandingFrame", StringComparison.Ordinal);

        for (int frame = 0; frame < 400 && seek.Frames.Skipping; frame++)
        {
            if (pressInLanding && seek.Frames.PreRollLeft <= FramePresenter.RewindTicksPerFrame)
            {
                seek.Playing = what == "playInLandingFrame";
            }

            seek.Frames.StepSkip(seek.Window(near));

            if (seek.Frames.Skipping)
            {
                Placed();
            }
        }

        // A pause or a play pressed while the window is under way is the landing's (Fable, step 2a review 9): the window plays
        // its target when the landing is paused, however it began.
        bool landsPaused = !seek.Playing;
        landsPaused.ShouldBe(pressInLanding ? !beganPaused : beganPaused, "the control: the press turned the transport");
        windowTicks.Contains(near).ShouldBe(landsPaused, "a seek landing paused plays its target in its window (End = target + 1)");
        seek.Models.Paused.ShouldBe(!seek.Playing, "the landing's pose reads the transport's pause as it lands");
    }

    /// <summary>
    /// **A seek's landing is posed with the transport's pause at the landing**, however it began: unheld, held while
    /// playing, a pause or a play pressed while held, or a new jump ending a hold (D270, D292; Fable, step 2a review 6, whose
    /// test this is). The pose follows the landing's show, so the flag must outlive it. The control: held or not as asked,
    /// and the seek spread over frames.
    /// </summary>
    /// <param name="what">The case.</param>
    [TestCase("unheldPaused")]
    [TestCase("unheldPlaying")]
    [TestCase("heldPlaying")]
    [TestCase("pausePressed")]
    [TestCase("playPressed")]
    [TestCase("rejump")]
    public void StepSkip_ASpreadSeekLanding_PosesWithTheTransportsPause(string what)
    {
        ArgumentNullException.ThrowIfNull(what);
        bool unheld = what.StartsWith("unheld", StringComparison.Ordinal);
        Seeker seek = new() { Playing = what is not ("unheldPaused" or "playPressed") };
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0);
        int jumps = 0;
        TimelineMoments moments = new(seek.Timeline) { Playback = playback, Jumps = () => jumps };
        seek.Moments.Source = moments;
        int near = seek.Timeline.FirstTick + 40;
        List<SceneProp> props = [];

        for (int tick = seek.Timeline.FirstTick; tick <= seek.Timeline.FirstTick + 20; tick++)
        {
            moments.PropsAt(tick, props);
        }

        playback.WalkFrame().ShouldBeTrue();

        for (int frame = 0; frame < 400 && playback.WaitsFor(seek.Timeline.FirstTick + 1); frame++)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        seek.Frames.SkipsAcrossFrames = true;
        jumps = 1;
        double target = unheld ? near : 450d;
        seek.Show(target);
        seek.Frames.Holding.ShouldBe(!unheld, "the control: held or not");

        if (!unheld)
        {
            seek.DemoSeconds = 0d;
            seek.Playing = what != "pausePressed";
            seek.Frames.StepSkip(seek.Window(target));
            seek.Frames.Holding.ShouldBeTrue("still held");
            seek.Models.Paused.ShouldBeTrue("a held frame covers no demo time, so it walks no events (Sonnet, review 6)");

            if (what == "rejump")
            {
                jumps = 2;
                target = near;
                seek.Show(near);
            }

            for (int frame = 0; frame < 4000 && seek.Frames.Holding; frame++)
            {
                playback.WalkFrame();
                seek.Frames.StepSkip(seek.Window(target));
            }
        }

        seek.DemoSeconds = null;
        seek.Frames.Skipping.ShouldBeTrue("the control: the seek is spread over frames");

        for (int frame = 0; frame < 4000 && seek.Frames.Skipping; frame++)
        {
            seek.Frames.StepSkip(seek.Window(target));
        }

        seek.Shown[^1].ShouldBe(target, "the control: the last show is the landing");
        seek.Models.Paused.ShouldBe(!seek.Playing, "the landing's pose reads the transport's pause");
    }

    /// <summary>
    /// **A paused seek dropped inside its window gives the played-through flag back** (Fable, Sonnet, B944 review 7): no
    /// batch's `finally` does any more, so a drop that left it would sample every later paused show and camera as playing.
    /// The control: the flag held before the drop.
    /// </summary>
    [Test]
    public void DropSkip_APausedSeekInsideItsWindow_GivesThePlayedThroughFlagBack()
    {
        Seeker seek = new();
        List<double> windowTicks = [];
        seek.Frames.CameraAt = tick =>
        {
            windowTicks.Add(tick);
            return new FreeCamera { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };
        };
        seek.Frames.SkipsAcrossFrames = true;
        seek.Show(450d);

        for (int frame = 0; frame < 400 && windowTicks.Count == 0; frame++)
        {
            seek.Frames.StepSkip(seek.Window(450d));
        }

        seek.Frames.Skipping.ShouldBeTrue("the control: dropped before its landing");
        seek.Moments.PlaysThrough.ShouldBeTrue("the control: inside its window");

        seek.Frames.DropSkip();

        seek.Moments.PlaysThrough.ShouldBeFalse();
    }

    /// <summary>
    /// **A checkpoint does not depend on the view it was kept under** (B876, D270): a playthrough one frame a tick watched
    /// following the scout, in third person or through his eyes, keeps at every checkpoint tick what the light step's fixed
    /// view (third person, following nobody) keeps. The control: the scout jumps and turns, so the state moves.
    /// </summary>
    /// <param name="firstPerson">Through his eyes, or behind him.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Checkpoint_UnderAWatcherFollowingTheScout_EqualsTheLightStepsView(bool firstPerson)
    {
        List<(int Tick, string Kept)> fixedView = Played(JumpingInEveryWindow, LightStep.View);
        List<(int Tick, string Kept)> following = Played(
            JumpingInEveryWindow, tick => LightStep.View(tick) with { FirstPerson = firstPerson, Followed = ScoutEntity });

        following.ShouldBe(fixedView);
        fixedView.Select(static kept => kept.Kept).ShouldBeUnique("the control: the state moves");
    }

    /// <summary>The scout's entity index in the synthetic demo.</summary>
    private const int ScoutEntity = 1;

    /// <summary>Every checkpoint a playthrough one frame a tick keeps, each tick shown under <paramref name="view"/>.</summary>
    private static List<(int Tick, string Kept)> Played(byte[] bytes, Func<int, MomentView> view)
    {
        Pipe played = Pipe.Over(DemoTimeline.Build(bytes));
        DemoTimeline timeline = played.Posing.Timeline;
        List<(int, string)> kept = [];

        // Played frames under a camera (B876 review 7 A).
        played.Moment.EntitiesOnly = true;
        played.Moments.PreRolls = true;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            played.Moments.Show(tick, view(tick));
            played.Moments.PoseNow(Watching.Frustum(), default, eye: Watching.Origin);
            played.Models.TakeFiredEvents([]);

            if (tick % SceneCheckpoints.SpacingTicks == 0)
            {
                kept.Add((tick, played.Models.Save().Fingerprint() + played.Moments.Source?.SaveFeet()?.Fingerprint()));
            }
        }

        return kept;
    }

    /// <summary>
    /// **The pre-roll's cull is the draw's** (B876): each window tick collates over the leaves its camera's main view lists
    /// (`ViewLeaves`, the PVS walk the draw's world list comes from), not every leaf, so a leaf the camera's cluster cannot see
    /// is never collated, inside the frustum or not. The control: with no map's walk the window collates over every leaf.
    /// </summary>
    [Test]
    public void Seek_TheWindowsTicks_CollateOverTheCamerasWorldList()
    {
        Seeker everyLeaf = new();

        everyLeaf.Frames.CameraAt = static _ => OneWayLeaves.Camera(300f);
        everyLeaf.Show(450d);

        everyLeaf.Models.WorldView.ShouldNotBeNull().Views.MainLeaves.ShouldBeNull("the control: no map's walk, every leaf");

        Seeker seek = new();

        seek.Frames.ViewLeaves = new ViewLeaves(OneWayLeaves.Tree(), OneWayLeaves.Pvs(), skyArea: -1);
        seek.Frames.CameraAt = static _ => OneWayLeaves.Camera(300f);
        seek.Show(450d);

        seek.Models.WorldView.ShouldNotBeNull().Views.MainLeaves.ShouldBe([OneWayLeaves.Above], "the leaf below is out of the camera's PVS");
    }

    /// <summary>The jumping demo's first blast (<see cref="SyntheticPlayer.GestureSnapshot.Blasts"/>).</summary>
    private const int FirstBlast = 110;

    /// <summary>The ticks from one of the jumping demo's blasts to the next.</summary>
    private const int BlastEvery = 20;

    /// <summary>The script each of the demo's blasts sounds: the three-wave one, each blast's draw seeded by its place in the feed.</summary>
    private static string Explode(SceneExplosion blast) => ScriptWaveDeckConformanceTests.Script;

    private static readonly (float X, float Y, float Z) Ears = (0f, 0f, 0f);

    private static readonly (float X, float Y, float Z) EarsRight = (0f, -1f, 0f);

    /// <summary>A sound presenter whose demo's blasts sound <see cref="Explode"/>, its catalog the script's three waves.</summary>
    private static SoundPresenter DeckPresenter()
    {
        SoundPresenter sound = ScriptWaveDeckConformanceTests.Presenter([], ScriptWaveDeckConformanceTests.Entry(0, "a.wav", "b.wav", "c.wav"));

        sound.DemoOpen = true;
        sound.ExplosionSound = Explode;

        return sound;
    }

    /// <summary>A presenter that only deals, as the pass's and a pre-roll's do, its demo's blasts sounding <see cref="Explode"/>.</summary>
    private static SoundPresenter DeckDeals(DemoTimeline? timeline = null) =>
        SoundPresenter.DealsOnly(DeckPresenter().Scripts!, timeline: timeline, explosionSound: Explode);

    /// <summary>
    /// **The oracle**: the deck a playthrough one frame a tick from the demo's first tick leaves after each tick's update,
    /// through the production <see cref="SoundPresenter.Update"/>, hearing what a host that played the same bytes read.
    /// </summary>
    private static Dictionary<int, string> PlayedDecks()
    {
        SoundPresenter played = DeckPresenter();
        DemoTimeline timeline = DemoTimeline.Build(Bytes);
        Dictionary<int, string> decks = [];

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            played.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, Ears, EarsRight, now: 0d, host: BytesHeard.Value);

            decks[tick] = played.SaveDeck().Fingerprint();
        }

        return decks;
    }

    /// <summary>
    /// **The pass deals what a playthrough deals, silently, and every checkpoint keeps its deck** (B876 item 4, the lead's
    /// call): each checkpoint's deck equals the deck a playthrough's sound updates leave at that tick. The control: the decks
    /// move from one checkpoint to the next.
    /// </summary>
    [Test]
    public void Pass_EveryCheckpointsDeck_EqualsAPlaythroughs()
    {
        Dictionary<int, string> played = PlayedDecks();
        using CheckpointPass pass = new(
            DemoTimeline.Build(Bytes),
            static _ => Pipe.Over(DemoTimeline.Build(Bytes)).Posing with { Deals = DeckDeals(), Heard = static _ => BytesHeard.Value },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        List<string> kept = [];

        for (int tick = SceneCheckpoints.SpacingTicks; tick <= 1000; tick += SceneCheckpoints.SpacingTicks)
        {
            string deck = pass.Into.SoundsAt(tick).ShouldBeOfType<SavedDeals>().Fingerprint();

            deck.ShouldBe(played[tick], $"the deck at {tick}");
            kept.Add(deck);
        }

        kept.Count.ShouldBeGreaterThanOrEqualTo(6, "the control: the demo runs past 900");
        kept.Distinct().Count().ShouldBeGreaterThan(1, "the control: the deck moves");
    }

    /// <summary>
    /// **Each checkpoint keeps the decals as its tick's landings left them** (D270): the pass saves them after stepping the
    /// tick, so a seek restores what a playthrough held there. The save here names the last tick the landings stepped.
    /// </summary>
    [Test]
    public void Pass_EveryCheckpointsDecals_AreSavedAfterItsTicksLandings()
    {
        using CheckpointPass pass = new(
            DemoTimeline.Build(Bytes),
            static _ =>
            {
                int stepped = int.MinValue;

                return Pipe.Over(DemoTimeline.Build(Bytes)).Posing with
                {
                    Landings = tick =>
                    {
                        stepped = tick;
                        return [];
                    },
                    Decals = () => stepped,
                };
            },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        pass.Failed.ShouldBeNull();

        for (int tick = SceneCheckpoints.SpacingTicks; tick <= 900; tick += SceneCheckpoints.SpacingTicks)
        {
            pass.Into.DecalsAt(tick).ShouldBe(tick, $"the decals at {tick}");
        }
    }

    /// <summary>
    /// **A seek lands with the playthrough's deck** (B876 items 4 and 6; D270): with the pass done, a cold seek forward to
    /// 450, a rewind from 800 to 450 and a forward skip from 450 to 800, each pre-rolled from the checkpoint before its window,
    /// leave after the landing's update the deck a playthrough's updates leave there. The host's blasts before a window are
    /// in the checkpoint's deck alone: TF2's skip never fires an unreliable one (B504), so with no checkpoint a seek's deck
    /// is approximate until it adopts one. The control: the two targets' decks differ, so a seek landing with the wrong one
    /// reddens.
    /// </summary>
    [Test]
    public void Seek_ColdRewindAndForward_LandWithThePlaythroughsDeck()
    {
        Dictionary<int, string> played = PlayedDecks();
        SoundPresenter sound = DeckPresenter();
        using DemoPlayback playback = Walked();
        Seeker seek = new(sound, playback: playback);
        using CheckpointPass pass = new(
            seek.Timeline,
            static _ => Pipe.Over(DemoTimeline.Build(Bytes)).Posing with { Deals = DeckDeals(), Heard = static _ => BytesHeard.Value },
            NullLogger.Instance);

        pass.Join(TimeSpan.FromMinutes(2)).ShouldBeTrue("the pass ended");
        seek.Frames.Follow(pass);

        string Land(double tick)
        {
            seek.Show(tick);
            sound.Update(new ScriptWaveDeckConformanceTests.Silent(), (int)tick, Ears, EarsRight, now: 0d, move: seek.Frames.Skip, host: seek.Heard((int)tick));

            return sound.SaveDeck().Fingerprint();
        }

        played[450].ShouldNotBe(played[800], "the control: the decks at the two targets differ");

        Land(450d).ShouldBe(played[450], "a cold seek to 450");
        Land(800d).ShouldBe(played[800], "a forward skip to 800");
        Land(450d).ShouldBe(played[450], "a rewind to 450");
    }

    /// <summary>
    /// **A seek's deck is a function of its tick and its camera alone** (D270; B876 review 7 H, the lead's design): the same
    /// seek to 450 twice in one session, with the HUD dealing the schedule's own script at 800 in between, lands the same deck
    /// — the checkpoint's as the camera-free pass dealt it, plus the window's view deals (none here). It replaced a set of
    /// scripts heard by the view, which the HUD sound grew, so the second seek left that script out of the checkpoint. The
    /// control: the HUD sound moved the deck.
    /// </summary>
    [Test]
    public void Seek_TheSameTwiceWithAHudSoundHeardBetween_LandsTheSameDeck()
    {
        SoundPresenter sound = DeckPresenter();
        Seeker seek = new(sound);

        string Land(double tick)
        {
            seek.Show(tick);
            sound.Update(new ScriptWaveDeckConformanceTests.Silent(), (int)tick, Ears, EarsRight, now: 0d, move: seek.Frames.Skip, host: seek.Heard((int)tick));

            return sound.SaveDeck().Fingerprint();
        }

        string first = Land(450d);
        string before = Land(800d);

        seek.Frames.HudSound(800, ScriptWaveDeckConformanceTests.Script, hudReplaying: false);
        sound.Update(new ScriptWaveDeckConformanceTests.Silent(), 800, Ears, EarsRight, now: 0d, move: seek.Frames.Skip, host: seek.Heard(800));
        sound.SaveDeck().Fingerprint().ShouldNotBe(before, "the control: the HUD's sound was dealt");

        Land(450d).ShouldBe(first);
    }

    /// <summary>
    /// **The presenter-level oracle, the whole frame** (D270, above Valve; B876 item 4): a cold seek to 450, a forward skip to
    /// 800 and a rewind to 450, each through the production <see cref="FramePresenter"/> with a playing transport, land on
    /// the frame a playthrough one frame a tick — the same presenter, played frames, the same camera — draws there: the
    /// scene's state after the frame's pose (the models' kept state, which holds the scout's main cycle, restarts and
    /// sequences, and his feet), the vision flags drawn and held, and the sound deck after the frame's update, which deals
    /// the schedule's explosions (and any `AE_CL_PLAYSOUND` the scout's sequences fire at a quarter cycle — none here, below).
    /// The controls: the two targets' frames differ, and the scout's feet are held.
    /// </summary>
    /// <remarks>
    /// **What a synthetic demo cannot reach here, measured**: the posed skeleton and everything it drives. In this
    /// device-free pipeline the scout is never set up — `CycleOf` answers none, the kept state's cycles, sequences and
    /// gestures are empty on both sides, and the `AE_CL_PLAYSOUND` the fixture's sequences declare never fires (the deck is
    /// the explosions' alone) — the same instrument failure as B876's entity-level cull test (RISKS B876). So the compared
    /// state is the feet, the frame clock, the vision flags (none: built without facts) and the deck;
    /// `SeekDrawsThePlaythroughTests` holds the posed cycle and layers at the scene level, and the animation-event sound's
    /// deal is held only by its shared code (`PlaySoundOf`, used by the played frame and the pre-roll alike). Also not here:
    /// corpses (no death; `SeekCorpseOracleTests` holds them at the scene
    /// level), the HUD feed's entries (no HUD scheme outside an install; its events and flags are held by
    /// `FramePresenterHudTests`), vision flags that move (the scout demo is built without the install's facts, so both
    /// sides draw none — `FrameAt_AJump_DrawsAndHearsThePlaythrough` holds them in Core), B878's camera-dependent bone setups
    /// and `r_lightaverage` (no map with leaves and lighting), and a client bullet's landing sound (the decals' synthetic map,
    /// <see cref="Seek_AClientBulletLandingInTheWindow_LandsWithThePlaythroughsDeck"/>).
    /// </remarks>
    [Test]
    public void Seek_ColdForwardAndRewind_LandOnThePlaythroughsWholeFrame()
    {
        SoundPresenter playedSound = DeckPresenter();
        Seeker played = new(playedSound, eventSounds: true) { Playing = true };
        Dictionary<int, string> drew = [];

        played.EntitiesOnly();

        // Every frame inside a host frame, as production's are (review 7 D).
        for (int tick = played.Timeline.FirstTick; tick <= 800; tick++)
        {
            played.Frames.HostFrame(true);

            if (tick == played.Timeline.FirstTick)
            {
                played.Show(tick);
            }
            else
            {
                played.Play(tick);
            }

            drew[tick] = Landed(played, playedSound, tick);
            played.Frames.HostFrame(false);
        }

        SoundPresenter sound = DeckPresenter();
        Seeker seek = new(sound, eventSounds: true) { Playing = true };

        seek.Frames.CameraAt = static _ => Watching;
        seek.EntitiesOnly();

        string Seek(int tick)
        {
            seek.Frames.HostFrame(true);

            try
            {
                seek.Show(tick);

                return Landed(seek, sound, tick);
            }
            finally
            {
                seek.Frames.HostFrame(false);
            }
        }

        drew[450].ShouldNotBe(drew[800], "the control: the two targets' frames differ");
        drew[450].ShouldContain(" 1=(FeetYaw", Case.Sensitive, "the control: the scout's feet are held");

        Seek(450).ShouldBe(drew[450], "a cold seek to 450");
        Seek(800).ShouldBe(drew[800], "a forward skip to 800");
        Seek(450).ShouldBe(drew[450], "a rewind to 450");
    }

    /// <summary>
    /// **A playing seek to a fraction draws its whole tick as its own frame first** (B876 review 8, 5b; Fable L2): the
    /// playthrough's frames are one a tick, so the one before 450.5 is 450's; the window poses 450 as a played frame and the
    /// landing is 450.5's. The control: a playthrough that went from 449 straight to 450.5 lands another frame.
    /// </summary>
    [Test]
    public void Seek_PlayingToAFraction_LandsOnThePlaythroughThroughItsWholeTick()
    {
        string Played(bool throughTheWholeTick)
        {
            SoundPresenter playedSound = DeckPresenter();
            Seeker played = new(playedSound, eventSounds: true) { Playing = true };
            string drew = string.Empty;

            played.EntitiesOnly();

            for (int tick = played.Timeline.FirstTick; tick <= (throughTheWholeTick ? 450 : 449); tick++)
            {
                played.Frames.HostFrame(true);

                if (tick == played.Timeline.FirstTick)
                {
                    played.Show(tick);
                }
                else
                {
                    played.Play(tick);
                }

                Landed(played, playedSound, tick);
                played.Frames.HostFrame(false);
            }

            played.Frames.HostFrame(true);
            played.Play(450.5d);
            drew = Landed(played, playedSound, 450);
            played.Frames.HostFrame(false);

            return drew;
        }

        SoundPresenter sound = DeckPresenter();
        Seeker seek = new(sound, eventSounds: true) { Playing = true };

        seek.Frames.CameraAt = static _ => Watching;
        seek.EntitiesOnly();
        seek.Frames.HostFrame(true);
        seek.Show(450.5d);
        string sought = Landed(seek, sound, 450);
        seek.Frames.HostFrame(false);

        string expected = Played(throughTheWholeTick: true);

        Played(throughTheWholeTick: false).ShouldNotBe(expected, "the control: the frame at 450 is part of the picture");
        sought.ShouldBe(expected);
    }

    /// <summary>The tick the window's client bullet lands on: inside 450's window (317-449), between two explosions.</summary>
    private const int LandingTick = 400;

    /// <summary>The world's bullet impact in the decals' synthetic surfaces (`DecalEffectsTests`).</summary>
    private const string LandingScript = "Default.BulletImpact";

    /// <summary>
    /// **A client bullet's landing in the window is dealt as the played frame deals it** (B876, D270): a cold seek to 450 and
    /// a rewind to it land with the deck of a playthrough whose drawn frames (`DrawOver`, the decals' step) heard a bullet
    /// land on the world at 400 — the landing's own script dealt there, silently, by the pre-roll tick posed through the
    /// camera at 400. The map is the decals' synthetic one (`DecalEffectsTests.Content`, no install): the bullet is a brush
    /// trace, so no hitbox is asked. The control: the playthrough's deck moves at 400, where no explosion is scheduled.
    /// </summary>
    /// <remarks>
    /// The forward skip to 800 between them is not compared: its checkpoint (665) is after the landing, and the landing's
    /// script, heard by the view, is put back fresh there (the lead's call) where the playthrough dealt it at 400.
    /// </remarks>
    [Test]
    public void Seek_AClientBulletLandingInTheWindow_LandsWithThePlaythroughsDeck()
    {
        SoundPresenter playedSound = LandingPresenter();
        Seeker played = new(playedSound) { Playing = true };
        FakeFrameDevice device = new();
        Dictionary<int, string> decks = [];

        played.Frames.Decals.Given = LandingMap(playedSound);
        played.EntitiesOnly();

        for (int tick = played.Timeline.FirstTick; tick <= 450; tick++)
        {
            if (tick == played.Timeline.FirstTick)
            {
                played.Show(tick);
            }
            else
            {
                played.Play(tick);
            }

            Landed(played, playedSound, tick, device);
            decks[tick] = playedSound.SaveDeck().Fingerprint();
        }

        SoundPresenter sound = LandingPresenter();
        Seeker seek = new(sound) { Playing = true };

        seek.Frames.Decals.Given = LandingMap(sound);
        seek.Frames.CameraAt = static _ => Watching;
        seek.EntitiesOnly();

        string Seek(int tick)
        {
            seek.Show(tick);
            Landed(seek, sound, tick, device);

            return sound.SaveDeck().Fingerprint();
        }

        decks[LandingTick].ShouldNotBe(decks[LandingTick - 1], "the control: the landing deals at 400");

        Seek(450).ShouldBe(decks[450], "a cold seek to 450");
        Seek(800);
        Seek(450).ShouldBe(decks[450], "a rewind to 450");
    }

    /// <summary>
    /// **A landing before the window is the demo camera's deal** (D272; B876 fix 8c item 2, two decks per checkpoint): the
    /// light ticks deal the demo camera's view sounds into a deck of their own beside the camera-free one, so a seek to 800
    /// watched with the demo's camera — cold, then again from the checkpoint at 665 after a rewind to 450 — lands with the deck
    /// of a playthrough that heard the bullet land at 400, before the window (667-799). Watched with another camera, it lands
    /// the camera-free deck plus its window's: a playthrough's that heard no landing at all.
    /// </summary>
    [Test]
    public void Seek_ALandingBeforeTheWindow_LandsTheDeckOfTheCameraWatching()
    {
        string Played(bool landing)
        {
            SoundPresenter playedSound = LandingPresenter();
            Seeker played = new(playedSound) { Playing = true };
            FakeFrameDevice device = new();

            played.Frames.Decals.Given = landing ? LandingMap(playedSound) : NoLandingMap(playedSound);
            played.EntitiesOnly();

            for (int tick = played.Timeline.FirstTick; tick <= 800; tick++)
            {
                if (tick == played.Timeline.FirstTick)
                {
                    played.Show(tick);
                }
                else
                {
                    played.Play(tick);
                }

                Landed(played, playedSound, tick, device);
            }

            return playedSound.SaveDeck().Fingerprint();
        }

        Func<double, string> Seeking(FreeCamera watched)
        {
            SoundPresenter sound = LandingPresenter();
            Seeker seek = new(sound) { Playing = true };
            FakeFrameDevice device = new();

            seek.Frames.Decals.Given = LandingMap(sound);
            seek.Frames.CameraAt = _ => watched;
            seek.Frames.DemoShotsAt = static _ => new DemoShot(Watching, FirstPerson: false, Followed: null);
            seek.EntitiesOnly();

            return tick =>
            {
                seek.Show(tick);
                Landed(seek, sound, (int)tick, device);

                return sound.SaveDeck().Fingerprint();
            };
        }

        string heard = Played(landing: true);
        string unheard = Played(landing: false);

        heard.ShouldNotBe(unheard, "the control: the landing at 400 is in the playthrough's deck at 800");

        Func<double, string> demo = Seeking(Watching);

        demo(800).ShouldBe(heard, "a cold seek watched with the demo's camera");
        demo(450);
        demo(800).ShouldBe(heard, "from the checkpoint at 665, watched with the demo's camera");

        Func<double, string> other = Seeking(Beside);

        other(800).ShouldBe(unheard, "a cold seek watched with another camera: the camera-free deck and its window's");
        other(450);
        other(800).ShouldBe(unheard, "from the checkpoint at 665, watched with another camera");
    }

    /// <summary>Another camera than the demo's: a unit aside, drawing the same.</summary>
    private static readonly FreeCamera Beside = new() { Origin = (-400f, 1f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    /// <summary>The decals' synthetic map with no client bullet.</summary>
    private static DecalContent NoLandingMap(SoundPresenter sound) => DecalEffectsTests.Content([]) with { Scripts = sound.Scripts!.Entries };

    /// <summary>A sound presenter whose demo's blasts sound <see cref="Explode"/>, its catalog the explosion's script and the world's bullet impact.</summary>
    private static SoundPresenter LandingPresenter()
    {
        SoundPresenter sound = ScriptWaveDeckConformanceTests.Presenter(
            [],
            ScriptWaveDeckConformanceTests.Entry(0, "a.wav", "b.wav", "c.wav"),
            ScriptWaveDeckConformanceTests.Entry(0, "d.wav", "e.wav", "f.wav") with { Name = LandingScript });

        sound.DemoOpen = true;
        sound.ExplosionSound = Explode;

        return sound;
    }

    /// <summary>The decals' synthetic map, one client bullet landing on its world at <see cref="LandingTick"/>, heard through <paramref name="sound"/>'s catalog.</summary>
    private static DecalContent LandingMap(SoundPresenter sound) =>
        DecalEffectsTests.Content([DecalEffectsTests.Pellet() with { Tick = LandingTick, BrushOnly = true }]) with { Scripts = sound.Scripts!.Entries };

    /// <summary>
    /// **A seek made paused lands on what playing to the tick and then pausing draws** (D270; B876 review 7 C): the window's
    /// ticks are the playthrough's played frames, so they sample as playing whatever the transport says, and only the landing
    /// is paused. Each side in host frames, as production's are. The control: the paused frame differs from the played one.
    /// </summary>
    [Test]
    public void Seek_WhilePaused_LandsOnPlayingToItThenPausing()
    {
        SoundPresenter playedSound = DeckPresenter();
        Seeker played = new(playedSound, eventSounds: true) { Playing = true };
        string playedFrame = string.Empty;

        played.EntitiesOnly();

        for (int tick = played.Timeline.FirstTick; tick <= 450; tick++)
        {
            played.Frames.HostFrame(true);

            if (tick == played.Timeline.FirstTick)
            {
                played.Show(tick);
            }
            else
            {
                played.Play(tick);
            }

            playedFrame = Landed(played, playedSound, tick);
            played.Frames.HostFrame(false);
        }

        played.Playing = false;
        played.Frames.HostFrame(true);
        played.Play(450);
        string paused = Landed(played, playedSound, 450);
        played.Frames.HostFrame(false);

        SoundPresenter sound = DeckPresenter();
        Seeker seek = new(sound, eventSounds: true) { Playing = false };

        seek.Frames.CameraAt = static _ => Watching;
        seek.EntitiesOnly();
        seek.Frames.HostFrame(true);
        seek.Show(450);
        string sought = Landed(seek, sound, 450);
        seek.Frames.HostFrame(false);

        paused.ShouldNotBe(playedFrame, "the control: a paused frame is another frame");
        sought.ShouldBe(paused);
    }

    /// <summary>The camera both sides watch through: behind the scout, looking along x at him.</summary>
    private static readonly FreeCamera Watching = new() { Origin = (-400f, 0f, 40f), Angles = (0f, 0f, 0f), Aspect = 16f / 9f };

    /// <summary>
    /// One frame's pose, events and sound update after its show, and everything the oracle compares; with a device, the
    /// frame is drawn too (its decals' step) before the update.
    /// </summary>
    private static string Landed(Seeker seeker, SoundPresenter sound, int tick, FakeFrameDevice? device = null)
    {
        seeker.Moments.PoseNow(Watching.Frustum(), default, eye: Watching.Origin);

        List<FiredAnimationEvent> fired = [];
        seeker.Models.TakeFiredEvents(fired);
        sound.EmitAnimationSounds(tick, fired, seeker.Moments.Source);

        if (device is not null)
        {
            seeker.Frames.DrawOver(seeker.Frame(tick), Watching, device);
        }

        sound.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, Ears, EarsRight, now: 0d, move: seeker.Frames.Skip, host: seeker.Heard(tick));

        return $"{seeker.Models.Save().Fingerprint()} {seeker.Moments.Source?.SaveFeet()?.Fingerprint()} " +
            $"vision {seeker.Moments.VisionDrawn?.Vision} deck {sound.SaveDeck().Fingerprint()}";
    }

    /// <summary>A pipeline of the test's own, wired as the window's and the pass's are.</summary>
    private sealed class Pipe
    {
        private Pipe(DemoTimeline timeline, bool sounds, bool footsteps = false)
        {
            PropModels.ModelFrames frames = ScoutFrames(sounds, footsteps);

            Models = new() { Geometry = _ => frames };
            Moment = new MomentScene(Models, new ViewmodelScene(), NullLogger.Instance) { Appearance = new Scout() };
            Moments = new MomentPresenter(Moment, new FrameLedger(), NullLogger.Instance) { Source = new TimelineMoments(timeline) };
            Moments.Hear(Models);
            Posing = new Posing(timeline, Models, Moment, Moments);
        }

        public EntityModelSet Models { get; }

        public MomentScene Moment { get; }

        public MomentPresenter Moments { get; }

        public Posing Posing { get; }

        public static Pipe Over(DemoTimeline timeline, bool sounds = false, bool footsteps = false) => new(timeline, sounds, footsteps);

        /// <summary>
        /// A stand, a run and a float, each one cycle a second (as `SeekDrawsThePlaythroughTests`); with
        /// <paramref name="sounds"/>, every sequence fires an `AE_CL_PLAYSOUND` of the deck's script at a quarter cycle; with
        /// <paramref name="footsteps"/>, a footstep (event 7001) there instead.
        /// </summary>
        private static PropModels.ModelFrames ScoutFrames(bool sounds, bool footsteps = false)
        {
            PropModels.SkinnedModel model = SyntheticSkinnedModel.WithFlags(
                ("ACT_MP_RUN_PRIMARY", Looping),
                ("ACT_MP_RELOAD_STAND_PRIMARY", 0),
                ("ACT_MP_STAND_PRIMARY", Looping),
                ("ACT_MP_JUMP_FLOAT_PRIMARY", Looping));

            if (sounds || footsteps)
            {
                StudioEvent fired = footsteps
                    ? new StudioEvent(0.25f, SoundPresenter.FootstepEvent, StudioEvent.ClientType, string.Empty)
                    : new StudioEvent(0.25f, SoundPresenter.PlaySoundEvent, StudioEvent.ClientType, ScriptWaveDeckConformanceTests.Script);
                List<StudioSequence> sequences = [.. model.Groups[0].Sequences.Select(sequence => sequence with { Events = [fired] })];
                List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups = [(0, sequences)];

                model = model with { Groups = groups, Sequences = StudioSequenceTable.Merge(groups) };
            }

            return new(
                [
                    new PropVertex[]
                    {
                        new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                        new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                        new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                    },
                ],
                new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
                [0],
                [true],
                Skinned: model with
                {
                    Models = [AnimatedStudioBytes.OneSecondLoop(animations: 4)],
                })
            {
                HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
            };
        }
    }

    /// <summary>
    /// A playback of <see cref="Bytes"/> as the window's, its walk run to the end so no jump waits on it: with
    /// <see cref="BytesHeard"/>'s interpolation, since a temp entity fires when the client's clock reaches it.
    /// </summary>
    private static DemoPlayback Walked()
    {
        DemoPlayback playback = new(
            SyntheticDemo.Synced(Bytes), SyntheticDemo.DefaultProtocol, new ClientInterp(), _ => new ClientEntityList(_ => false), 0);

        while (playback.WalkFrame())
        {
            // One frame of the walk a call.
        }

        return playback;
    }

    /// <summary>A frame presenter over a pipeline of the window's, whose show builds the moment as the window's does.</summary>
    /// <remarks>
    /// Given a playback (<see cref="Walked"/>), its moments run that host as the window's do: a frame shown lands it, and what
    /// it read is what the frame hears (D283).
    /// </remarks>
    private sealed class Seeker
    {
        private readonly Pipe _pipe;
        private int _jumps;

        public Seeker(SoundPresenter? sound = null, bool eventSounds = false, byte[]? bytes = null, bool footsteps = false, DemoPlayback? playback = null)
        {
            _pipe = Pipe.Over(DemoTimeline.Build(bytes ?? Bytes), eventSounds, footsteps);

            if (playback is not null)
            {
                _pipe.Moments.Source = new TimelineMoments(_pipe.Posing.Timeline) { Playback = playback, Jumps = () => _jumps };
            }

            Frames = new FramePresenter(
                _pipe.Models,
                _pipe.Moment,
                _pipe.Moments,
                sound ?? new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
                Render,
                NullLogger.Instance,
                NullLogger.Instance);
        }

        public DemoTimeline Timeline => _pipe.Posing.Timeline;

        public EntityModelSet Models => _pipe.Models;

        public MomentPresenter Moments => _pipe.Moments;

        /// <summary>What the host landed on <paramref name="tick"/> has read, as production's sound pass asks it (`ViewerPresenter.Sound`).</summary>
        public HostReads? Heard(int tick) => HostReads.Of((_pipe.Moments.Source as TimelineMoments)?.DrawnHost(tick));

        /// <summary>
        /// Entities only on every frame (no effects or HUD to build without an install). **Not simulating only** (B876 review
        /// 7 A): the played frames set bones up as production's do, and the seek's pre-roll sets its own flags.
        /// </summary>
        public void EntitiesOnly() => _pipe.Moment.EntitiesOnly = true;

        public FramePresenter Frames { get; }

        public RecordingLogger Render { get; } = new();

        public List<double> Shown { get; } = [];

        /// <summary>Whether the transport plays: each frame then covers a tick of demo time, and its moment is a playing one.</summary>
        public bool Playing { get; set; }

        public void Show(double tick) => Frames.ShowMomentOver(Window(tick), tick, Shows, ++_jumps);

        /// <summary>
        /// The client's running clock as production's window last placed it (`FlyCamera`), a frame behind the transport, or
        /// null for the transport's own; every frame production gives reads it, `StepSkip`'s too (Fable, step 2a reviews 7, 9).
        /// </summary>
        public bool? Client { get; set; }

        public ViewFrame Window(double shown)
        {
            if (Client is not { } running)
            {
                return Frame(shown);
            }

            double seconds = running ? Timeline.IntervalPerTick : 0d;

            return Frame(shown) with { Playing = running, DemoFrameSeconds = seconds };
        }

        /// <summary>A played frame: the transport moved without a jump (D221).</summary>
        public void Play(double tick) => Frames.ShowMomentOver(Window(tick), tick, Shows, _jumps);

        /// <summary>The frame's demo time, when not the transport's: a held frame's is zero while playing (D292).</summary>
        public double? DemoSeconds { get; set; }

        /// <summary>
        /// A frame as production's window gives it: its <see cref="ViewFrame.Playing"/> the client's running clock, stopped
        /// while a seek is held, and the transport's own pause beside it (step 2a review 7).
        /// </summary>
        public ViewFrame Frame(double shown) =>
            new(Timeline, null, null, (int)shown, shown, Playing && !Frames.Holding, false, null, 1280, 720, 0.016f, DemoSeconds ?? (Playing && !Frames.Holding ? Timeline.IntervalPerTick : 0d), true, true, true, 2048, 50) { TransportPaused = !Playing };

        private ViewFrame Shows(double shown)
        {
            Shown.Add(shown);
            _pipe.Moments.Show(shown, new MomentView((int)shown, false, null, null, 54f, Playing: Playing));

            return Window(shown);
        }
    }

    private sealed class Scout : IPlayerAppearance
    {
        public string? ModelOf(int playerClass) => "models/player/scout.mdl";

        public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) => "PRIMARY";

        public string? Hands(int playerClass) => null;

        public SceneTaunt? TauntForScene(string scene) => null;

        public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) => ItemBodygroups.None;
    }
}
