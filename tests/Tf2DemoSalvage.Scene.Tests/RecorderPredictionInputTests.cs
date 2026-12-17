using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// D283 group E: prediction reads the commands and acknowledgements the host has read (<see cref="CommandBuffer"/>), as
/// `CL_RunPrediction` reads `cl` (engine.dll `0x180092710`), where it is given one, and the timeline's lists, the control,
/// where not. A recorder in an empty world, airborne, a packet at 100 acknowledging command 5, commands 6 and 7 read at
/// 101 and 102: two ticks of gravity, <c>800 × 0.015 × 2 = 24</c> down; one tick, 12.
/// </summary>
public sealed class RecorderPredictionInputTests
{
    private const float Interval = 0.015f;

    [Test]
    public void VelocityThrough_TheHostsBufferHoldingWhatTheTimelineHolds_AgreesWithTheTimeline()
    {
        RecorderPrediction prediction = Prediction();
        CommandBuffer input = Buffer(6, 7);

        (prediction.VelocityThrough(102), prediction.VelocityThrough(102, input)).ShouldBe(((0f, 0f, -24f), (0f, 0f, -24f)));
    }

    [Test]
    public void FrameThrough_TheHostsBufferHoldingOneCommand_RunsOnlyThatOne()
    {
        RecorderPrediction prediction = Prediction();

        (prediction.FrameThrough(102)?.Commands.Count, prediction.FrameThrough(102, Buffer(6))?.Commands[^1].Velocity.Z).ShouldBe((2, -12f));
    }

    /// <summary>
    /// The answer is cached per tick AND per inputs: the same tick asked of the timeline, then of a buffer holding one
    /// command, then of that buffer once it has read the second, predicts each afresh (two ticks, one, two).
    /// </summary>
    [Test]
    public void MotionAt_TheSameTickFromOtherOrChangedInputs_PredictsAgain()
    {
        RecorderPrediction prediction = Prediction();
        CommandBuffer input = Buffer(6);
        float? fromTimeline = prediction.MotionAt(102)?.Velocity.Z;
        float? fromOne = prediction.MotionAt(102, input)?.Velocity.Z;

        input.ReadUserCmd(Command(102, 7));

        (fromTimeline, fromOne, prediction.MotionAt(102, input)?.Velocity.Z).ShouldBe((-24f, -12f, -24f));
    }

    /// <summary>
    /// The host's path stops past `lastoutgoingcommand` (`prediction.cpp:1617`): 7 read before 6 leaves 6 the last sent, so
    /// one command runs, 12 down. The control: read in order, both run, 24.
    /// </summary>
    /// <param name="first">The sequence read first.</param>
    /// <param name="second">The sequence read last.</param>
    /// <param name="fallen">The vertical velocity prediction leaves.</param>
    [TestCase(7, 6, -12f)]
    [TestCase(6, 7, -24f)]
    public void FrameThrough_AHostWhoseLastSentIsNotItsHighest_StopsPastTheLastSent(int first, int second, float fallen) =>
        (Prediction().FrameThrough(102, Buffer(first, second))?.Commands[^1].Velocity.Z).ShouldBe(fallen);

    /// <summary>
    /// `skipahead` counts from `outgoing_command − incoming_acknowledged` (`prediction.cpp:1448-1450`), not from the commands
    /// the loop reaches: a ring holding 7 and not 6 reaches none past the acknowledgement of 5 (`GetUserCmd` NULL,
    /// `:1625-1628`) and still has two outstanding. The control: holding 6 alone, one reached and one outstanding.
    /// </summary>
    [TestCase(7, 0, 2)]
    [TestCase(6, 1, 1)]
    public void FrameThrough_TheHostsBuffer_CountsOutstandingFromTheLastSent(int held, int reached, int outstanding)
    {
        PredictedFrame? frame = Prediction().FrameThrough(102, Buffer(held));

        (frame?.Commands.Count, frame?.Outstanding).ShouldBe((reached, outstanding));
    }

    /// <summary>
    /// **A paused frame predicts at a frame time of 0** (B949): `CPrediction::Update` takes `m_bEnginePaused =
    /// engine->IsPaused()` (`prediction.cpp:1714`) and `RunCommand` sets `gpGlobals->frametime` to 0 under it (`:895`), so
    /// both commands re-run and gravity takes nothing: he keeps the 0 he had. The control, not paused, falls 24.
    /// </summary>
    /// <param name="paused">Whether the server paused at 101.</param>
    /// <param name="fallen">The vertical velocity prediction leaves.</param>
    [TestCase(false, -24f)]
    [TestCase(true, 0f)]
    public void FrameThrough_APausedFrame_MovesAtAFrameTimeOfZero(bool paused, float fallen)
    {
        RecorderPrediction prediction = Prediction(paused ? 101 : null);

        PredictedFrame frame = prediction.FrameThrough(102).ShouldNotBeNull();

        (frame.Commands.Count, frame.Commands[^1].Velocity.Z).ShouldBe((2, fallen));
    }

    [Test]
    public void FrameThrough_TheHostsBufferWithNoPacket_IsNull() =>
        Prediction().FrameThrough(102, new CommandBuffer()).ShouldBeNull();

    private static RecorderPrediction Prediction(int? pausedFrom = null)
    {
        ScenePlayer recorder = new(1, 0f, 0f, 1000f, 2, 125, 1, Flags: 0, MaxSpeed: 400f);
        ClientClock clock = new();
        if (pausedFrom is { } from)
        {
            clock.Pause(from, paused: true);
        }

        DemoTimeline timeline = DemoTimeline.ForRecorder(
            [new TimelineFrame(100, [recorder])],
            PlayerFlagLayout.Current,
            [Command(101, 6), Command(102, 7)],
            [(100, 5)],
            Interval,
            clock);

        MapLevel level = RecorderPredictionFlagLayoutTests.EmptyWorld();

        return new RecorderPrediction(timeline, () => level);
    }

    private static CommandBuffer Buffer(params int[] sequences)
    {
        CommandBuffer buffer = new();
        buffer.ReadPacket(100, 5);
        foreach (int sequence in sequences)
        {
            buffer.ReadUserCmd(Command(95 + sequence, sequence));
        }

        return buffer;
    }

    private static RecordedUserCommand Command(int tick, int sequence) =>
        new(tick, sequence, new UserCommand(sequence, tick, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0));
}
