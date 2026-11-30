using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876, the skip grid step: a client-side cycle after a cold seek is the per-frame rule run over the frames TF2's
/// backwards `demo_gototick` renders.
/// </summary>
/// <remarks>
/// Engine read (B876 session 5c Part A, 5d; engine.dll PE stamp `0x6ac41507`): a backwards `demo_gototick` reloads and
/// skips from the file's first command (`SkipToTick`, `0x180074e10`); while skipping, `CDemoPlayer::ReadPacket`
/// (`0x1800741e0`) answers NULL at its 100th call, so each host frame renders after 99 `Packet`/`Signon` commands
/// (<see cref="LocalVisionHistory.LoopEndAfter"/>), and the frame that reaches the target renders it. Each of those frames runs
/// `C_BaseAnimating::FrameAdvance` once for a client-side-animated entity (`c_baseanimating.cpp:5134-5146`):
/// `cycle += (curtime − m_flAnimTime) × GetSequenceCycleRate( GetSequence() ) × m_flPlaybackRate` at the frame's own sequence
/// and rate, nothing at or below 0.001 s, then `m_flAnimTime = curtime` (`:5476-5546`). `m_flAnimTime` is never sent for
/// such an entity (`baseentity.cpp:148-157`), so its first frame advances nothing and stamps (`:5487-5490`); a frame reset
/// is `SetCycle( 0 )` alone (`c_baseanimating.h:348`), so the next frame integrates from the frame before it.
/// The reference here is that loop, run over the grid; the code under test is the track's cold clock.
/// </remarks>
public sealed class ClientClockGridConformanceTests
{
    /// <summary>The interval the synthetic demo states, a float widened: every clock stamp is on this axis.</summary>
    private const double DemoInterval = (double)0.015f;

    private const string Locker = "models/props_gameplay/resupply_locker.mdl";

    private static readonly string[] Models = ["", Locker];

    /// <summary>Sequences 0, 1 and 2 play at 1, 2 and 4 cycles a second; nothing else is known of the model.</summary>
    private static readonly ModelResetConformanceTests.FixedFacts Facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
    {
        [Locker] = new([], StaticProp: false, SequenceLoops: null)
        {
            SequenceCycleRate = (sequence, _) => sequence switch { 0 => 1f, 1 => 2f, _ => 4f },
        },
    });

    /// <summary>
    /// **Rate changes take the whole interval of the first frame that reads them** (items 5(f), 4 of session 5d): created at
    /// 100 at rate 1, 2 from 220, 0.5 from 320, an update every tick to 400. The grid's frames are 196, 295 and 394: two
    /// counted commands precede the first packet (arithmetic from the grid this asserts), so 97 packets close the first loop
    /// and 99 each later one.
    /// At 350: 196 stamps; 295 reads rate 2 over 99 ticks, 198; 350 reads 0.5 over 55, 27.5 — 225.5 ticks of clock. The
    /// closed form, which integrates each rate from its own update and starts at the creation tick, says 120 + 200 + 15 = 335.
    /// </summary>
    [TestCase(300, 208d)]
    [TestCase(350, 225.5d)]
    [TestCase(400, 250.5d)]
    public void At_AColdSeekAcrossRateChanges_IsTheSteppedWalkOnTheGrid(int target, double ticks)
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(rate: tick => tick switch { >= 320 => 0.5f, >= 220 => 2f, _ => 1f }), models: Facts);

        Frames(timeline, 400).ShouldBe([196, 295, 394, 400], "the instrument: the grid this fixture's numbers are written on");
        double walked = Walk(timeline, target, resetAt: null);

        walked.ShouldBe(ticks * DemoInterval, 1e-9, "the reference: the per-frame rule over the grid");
        Cold(timeline, target).ShouldBe(walked, 1e-6);
    }

    /// <summary>
    /// **A frame reset integrates from the frame before it** (session 5d, frame reset): created at 100, the reset bit toggled
    /// at 250. 295 zeroes the cycle and advances from 196, 99 ticks; 350 adds 55: 154. The closed form starts at 250: 100.
    /// </summary>
    [Test]
    public void At_AColdSeekAfterAFrameReset_IntegratesFromTheGridFrameBeforeIt()
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(reset: tick => tick >= 250), models: Facts);

        double walked = Walk(timeline, 350, resetAt: 250);

        walked.ShouldBe(154 * DemoInterval, 1e-9);
        Cold(timeline, 350).ShouldBe(walked, 1e-6);
    }

    /// <summary>
    /// **A sequence change applies to the whole interval of the first frame that reads it, at that sequence's cycle rate**
    /// (item 5(d), `ModelFacts.SequenceCycleRate`): created at 100 on sequence 0 (1 cycle a second), 1 from 220 (2), 2 from
    /// 320 (4). 295 reads sequence 1 over 99 ticks, 198 cycle-ticks; 350 reads sequence 2 over 55, 220: 418. The closed form
    /// multiplied the whole clock by the current sequence's rate: 250 × 4 = 1000.
    /// </summary>
    [Test]
    public void At_AColdSeekAcrossSequenceChanges_AdvancesEachIntervalAtItsFramesSequence()
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(sequence: tick => tick switch { >= 320 => 2, >= 220 => 1, _ => 0 }), models: Facts);

        double walked = Walk(timeline, 350, resetAt: null);

        walked.ShouldBe(418 * DemoInterval, 1e-9);
        Cold(timeline, 350).ShouldBe(walked, 1e-6);
    }

    /// <summary>
    /// **A prop created in the loop that reaches the target has played nothing** (session 5d, creation): with four packets
    /// the skip reads them all in one loop, so the frame drawing 350 is the prop's first, which stamps only. The closed form
    /// played 250 ticks.
    /// </summary>
    [Test]
    public void At_AColdSeekLandingInTheCreatingLoop_HasPlayedNothing()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.ServerFaithfulDemo(
                Models, [true, true, true], [1f, 1f, 1f], [false, false, false], [0, 0, 0],
                (100, 1, [], null, null), (200, 1, [], null, null), (300, 1, [], null, null)),
            models: Facts);

        Walk(timeline, 350, resetAt: null).ShouldBe(0d);
        Cold(timeline, 350).ShouldBe(0d);
    }

    /// <summary>
    /// **A frame draws only the changes it has read** (the grid step): server-animated at 100, where padding ends the first
    /// read loop, flipped at 110 at rate 1, rate 3 at 112 — inside the same loop, so on the grid it counts from 100, before
    /// the flip. A cold seek to 111 lands on a frame that read the flip and not the rate: its one `FrameAdvance` spans back
    /// to the server's last `m_flAnimTime`, 100 (item 5(a)), at rate 1 — 11 ticks. Taking the later update's change as
    /// read gave 31. The control states rate 1 at 112: 11 either way.
    /// </summary>
    [TestCase(3f)]
    [TestCase(1f)]
    public void At_AColdSeekBeforeALaterChangeOnTheSameGridFrame_UsesOnlyWhatItRead(float later)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.PaddedServerFaithfulDemo(
            AnimationReview4ConformanceTests.CreationClosesTheFirstLoop,
            Models,
            [false, true, true],
            [1f, 1f, later],
            (100, 1, [], 0.3f, null),
            (110, 1, [], 0.3f, null),
            (112, 1, [], 0.3f, null)));

        ScenePose pose = timeline.Props.ShouldHaveSingleItem().At(111)!.Value;

        pose.ClockStart.ShouldBe(ClientClockStart.Flip);
        AnimationReview4ConformanceTests.PlayedBy(pose, 111 * DemoInterval).ShouldBe(11 * DemoInterval, 1e-9);
    }

    /// <summary>A client-side prop stating every tick 100 to 400.</summary>
    private static byte[] Demo(Func<int, float>? rate = null, Func<int, bool>? reset = null, Func<int, int>? sequence = null)
    {
        int[] ticks = [.. Enumerable.Range(100, 301)];

        return SyntheticAnimatingProp.ServerFaithfulDemo(
            Models,
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(tick => (float?)(rate?.Invoke(tick) ?? 1f))],
            [.. ticks.Select(tick => (bool?)(reset?.Invoke(tick) ?? false))],
            [.. ticks.Select(tick => (int?)(sequence?.Invoke(tick) ?? 0))],
            [.. ticks.Select(tick => (tick, 1, Array.Empty<float>(), (float?)null, (int?)null))]);
    }

    /// <summary>
    /// The reference: `FrameAdvance` once per frame a backwards `demo_gototick` to <paramref name="target"/> renders, in
    /// cycles, each frame at the sequence and rate the updates it has read state.
    /// </summary>
    private static double Walk(DemoTimeline timeline, int target, int? resetAt)
    {
        ScenePropTrack track = timeline.Props.ShouldHaveSingleItem();
        double? animationTime = null;
        double cycle = 0d;
        int previous = int.MinValue;

        foreach (int frame in Frames(timeline, target))
        {
            if (track.StatedAt(frame) is not { } stated)
            {
                continue;
            }

            double curtime = frame * DemoInterval;

            if (resetAt is { } reset && previous < reset && reset <= frame)
            {
                cycle = 0d;
            }

            previous = frame;

            if (animationTime is not { } stamp)
            {
                animationTime = curtime;
                continue;
            }

            double interval = curtime - stamp;

            if (interval <= 0.001d)
            {
                continue;
            }

            cycle += interval * CyclesPerSecond(stated.Sequence) * stated.PlaybackRate;
            animationTime = curtime;
        }

        return cycle;
    }

    /// <summary>The frames a backwards `demo_gototick` to <paramref name="target"/> renders: each read loop's end, then the target.</summary>
    private static List<int> Frames(DemoTimeline timeline, int target)
    {
        LocalVisionHistory grid = timeline.LocalVision;
        List<int> frames = [];

        for (int read = 0; grid.LoopEndAfter(read) is { } through && through < target; read += LocalVisionHistory.SkipBatchCommands)
        {
            frames.Add(through);
        }

        frames.Add(target);
        return frames;
    }

    /// <summary>The cold seek's cycle, unwrapped, as the scene extends the track's clock to the frame (`EntityModels.Simulation`).</summary>
    private static double Cold(DemoTimeline timeline, int target)
    {
        ScenePose pose = timeline.Props.ShouldHaveSingleItem().At(target)!.Value;
        double played = pose.PlayedSeconds!.Value + (Math.Max(0d, (target * DemoInterval) - pose.PlayedAtSeconds) * pose.PlaybackRate);

        return pose.Cycle + (played * CyclesPerSecond(pose.Sequence));
    }

    private static double CyclesPerSecond(int sequence) => Facts.FactsOf(Locker)!.SequenceCycleRate!(sequence, []);
}
