using System;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The recorded origins laid evenly over the recorder's commands (<see cref="ViewByCommand"/>, B1401), above Valve.</summary>
/// <remarks>
/// Ground truth is a line of four units a command. The server has run one a tick, but in every seventh packet the one due came late: that packet
/// stands where the one before it did, and the next goes eight.
/// </remarks>
public sealed class ViewByCommandTests
{
    private const int Packets = 600, FirstTick = 100, FirstCommand = 5000;
    private const float Step = 4f;

    /// <summary>Every step is the line's own; the control is the recording, whose steps are 0, 4 and 8.</summary>
    [Test]
    public void Origins_OfARunWithLateCommands_MoveEvenly()
    {
        DemoViewCommand[] commands = Recording(static at => Step * at);
        float[] recorded = [.. commands.Select(static command => command.View.Origin.X)];
        Steps(recorded).Distinct().Order().ShouldBe([0f, Step, 2f * Step]);

        float[] even = [.. ViewByCommand.Origins(commands, Ticks(commands)).Select(static origin => origin.X)];

        // The first and last packets have a window held at its end.
        Steps(even[100..^100]).ShouldAllBe(static step => Math.Abs(step - Step) < 0.1f);

        // And in place: never a command from where he was recorded.
        even.Zip(recorded, static (a, b) => Math.Abs(a - b)).Max().ShouldBeLessThan(Step * 1.01f);
    }

    /// <summary>Nothing is drawn between the two sides of a teleport, nor of a hop of a few paces.</summary>
    [TestCase(5000f)]
    [TestCase(40f)]
    public void Origins_AcrossATeleport_AreOnOneSideOrTheOther(float far)
    {
        DemoViewCommand[] commands = Recording(at => (Step * at) + (at > 300 ? far : 0f));

        float[] even = [.. ViewByCommand.Origins(commands, Ticks(commands)).Select(static origin => origin.X)];

        even.ShouldAllBe(x => x <= 300 * Step || x >= far + (300 * Step));
        even.ShouldContain(x => x > far + (300 * Step));
    }

    /// <summary>One that acknowledges nothing, has no server tick, or is too short to have a pace, is as it was recorded.</summary>
    [TestCase(false, true, Packets)]
    [TestCase(true, false, Packets)]
    [TestCase(true, true, 100)]
    public void Origins_WithNothingToCountBy_AreTheRecorded(bool acknowledges, bool serverTicks, int packets)
    {
        DemoViewCommand[] commands =
        [
            .. Recording(static at => Step * at).Take(packets)
                .Select(command => command with { Acknowledged = acknowledges ? command.Acknowledged : 0, ServerTick = serverTicks ? command.ServerTick : null }),
        ];

        ViewByCommand.Origins(commands, Ticks(commands)).ShouldBe(commands.Select(static command => command.View.Origin));
    }

    /// <summary>Where the recorder's game stood still for three seconds, the view before and after is where it was, neither held up nor hurried.</summary>
    [Test]
    public void Origins_AcrossAStandstill_StayInPlace()
    {
        DemoViewCommand[] commands =
        [
            .. Recording(static at => Step * at)
                .Select(static (command, at) => at < 300 ? command : command with { Tick = command.Tick + 200, ServerTick = command.ServerTick + 200 }),
        ];

        ViewByCommand.Origins(commands, Ticks(commands)).Zip(commands, static (even, command) => Math.Abs(even.X - command.View.Origin.X)).Max().ShouldBeLessThan(Step * 1.5f);
    }

    private static DemoViewCommand[] Recording(Func<int, float> line) =>
    [
        .. Enumerable.Range(0, Packets).Select(at =>
        {
            int run = at % 7 == 3 ? at - 1 : at;
            return new DemoViewCommand(
                DemoCommandType.Packet, FirstTick + at, new RecordedView { ViewOrigin = (line(run), 1f, 1f) }, ServerTick: 1000 + at, Acknowledged: FirstCommand + run);
        }),
    ];

    private static int[] Ticks(DemoViewCommand[] commands) => [.. commands.Select(static command => command.Tick)];

    private static float[] Steps(float[] along) => [.. along.Zip(along.Skip(1), static (a, b) => b - a)];
}
