using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The engine's playback clock against the demo's (B880 review 10): each packet's <c>net_Tick</c> sets the client tick
/// (<c>CClockDriftMgr::SetServerTick</c>, engine.dll <c>0x180165fa0</c>), so a frame draws at its newest packet's server
/// time plus the ticks since, and every target is moved back by how far that clock has fallen behind the demo's.
/// </summary>
public sealed class ClientClockTests
{
    [Test]
    public void LagAt_PacketsThatMoveTheOffset_AnswerTheNewestPacketAtOrBeforeTheFrame()
    {
        ClientClock clock = new();

        clock.Note(100, 0);
        clock.Note(110, 1);
        clock.Note(110, 2);
        clock.Note(120, 2);
        clock.Note(130, -1);

        clock.LagAt(99).ShouldBe(0, "before any change");
        clock.LagAt(109.9).ShouldBe(0, "the frame at 109 read no packet of 110");
        clock.LagAt(110).ShouldBe(2, "the last net_Tick read at a tick sets the clock");
        clock.LagAt(125).ShouldBe(2, "an unchanged lag holds");
        clock.LagAt(130.5).ShouldBe(-1);
    }

    /// <summary>
    /// **A lag of five ticks draws what the frame five ticks earlier drew on an unlagged clock** — the engine's frame at
    /// demo tick d draws at server time <c>d − lag</c> — once both keyframes have arrived. The control is the same track
    /// with no lag, which must draw a different place.
    /// </summary>
    [Test]
    public void At_AClockFiveTicksBehind_DrawsTheTargetFiveTicksEarlier()
    {
        ClientClock clock = new();
        clock.Note(110, 5);

        ScenePropTrack lagged = Moving();
        lagged.Clock = clock;

        ScenePropTrack control = Moving();

        float laggedX = lagged.At(116d)!.Value.X;

        laggedX.ShouldBe(control.At(111d)!.Value.X);
        laggedX.ShouldNotBe(control.At(116d)!.Value.X, "the control: the unlagged clock draws further along");
    }

    private static ScenePropTrack Moving()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props/crate.mdl");

        track.Add(90, new ScenePose { X = 1f }, appliedAt: 90, animationAppliedAt: 90, simulationTime: 90, animationTime: null);
        track.Add(100, new ScenePose { X = 100f }, appliedAt: 100, animationAppliedAt: 100, simulationTime: 100, animationTime: null);
        track.Add(110, new ScenePose { X = 200f }, appliedAt: 110, animationAppliedAt: 110, simulationTime: 110, animationTime: null);

        return track;
    }
}
