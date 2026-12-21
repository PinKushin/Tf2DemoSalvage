using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **Every reader at the playback frame the engine reads a command on** (B880 review 13b, item 4). `CDemoPlayer::ReadPacket`
/// (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1800741e0</c>) holds a command whose tick is past the playback tick only
/// once the signon state is 6, which the first full <c>PacketEntities</c> sets (<c>0x18006ac80</c>:
/// <c>if ( state == 5 ) SetSignonState( 6, … )</c>). Asserted on what the timeline hands its readers: the tick of each
/// recorded view, which `DemoPlayer` plays and the camera draws.
/// </summary>
public sealed class FirstFullSnapshotTimelineTests
{
    /// <summary>
    /// The full packet at demo 6 is read at frame 0, and so is drawn from playback start; a later packet at demo 6 is held
    /// until 6 (item 4a); the packet at 7 at 7.
    /// </summary>
    [Test]
    public void Build_AFullFirstPacketThenAPacketAtItsTick_ReadsTheFirstAtZeroAndHoldsTheSecond()
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(
            Full(SyntheticViews.Packet(6, (6f, 0f, 0f))),
            SyntheticViews.Packet(6, (60f, 0f, 0f)),
            SyntheticViews.Packet(7, (7f, 0f, 0f))));

        PacketTicks(timeline).ShouldBe([0, 6, 7]);
        timeline.RecordedViewAt(0)!.Value.Origin.X.ShouldBe(6f, "the first snapshot drawn at frame 0");
    }

    /// <summary>
    /// A first packet with no entities (demo 5) and a delta (6) leave the signon state at 5, so they and the full packet
    /// (8) are read at frame 0; the packet at 9 at 9 (item 4b).
    /// </summary>
    [Test]
    public void Build_AFirstPacketThatIsNotFull_ReadsOnAtZeroThroughTheFirstFullPacket()
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(
            SyntheticViews.Packet(5, (5f, 0f, 0f)),
            With(SyntheticViews.Packet(6, (6f, 0f, 0f)), new PacketEntitiesMessage(64, true, 5, false, 0, 0, false, default)),
            Full(SyntheticViews.Packet(8, (8f, 0f, 0f))),
            SyntheticViews.Packet(9, (9f, 0f, 0f))));

        PacketTicks(timeline).ShouldBe([0, 0, 0, 9]);
    }

    private static int[] PacketTicks(DemoTimeline timeline) =>
        [.. timeline.PreRead.ViewCommands.Where(static command => command.Type == DemoCommandType.Packet).Select(static command => command.Tick)];

    private static DemoCommand Full(DemoCommand packet) => packet with { Payload = SyntheticDemo.SignonFull().Payload };

    private static DemoCommand With(DemoCommand packet, INetMessage message) =>
        packet with { Payload = SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, packet.Tick, message).Payload };

    private static byte[] Demo(params DemoCommand[] packets) =>
        SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            [SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])), .. packets]);
}
