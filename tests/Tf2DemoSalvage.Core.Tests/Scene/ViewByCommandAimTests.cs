using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The recorded aim laid evenly over the recorder's inputs (<see cref="ViewByCommand.Aims"/>, B1401), above Valve.</summary>
/// <remarks>Ground truth is somebody who turns two degrees an input, one input a tick, across the seam at 180; every seventh packet comes an input early.</remarks>
public sealed class ViewByCommandAimTests
{
    private const int Count = 600, FirstTick = 100, FirstCommand = 5000;
    private const float Step = 2f, Punch = 3f;

    /// <summary>Each packet turns him two degrees more; the control is the recording, whose turns are 0, 2 and 4. The punch on top stays.</summary>
    [Test]
    public void Aims_OfPacketsThatMissedAnInput_TurnEvenly()
    {
        RecordedInput[] inputs = Inputs(static at => Turned(Step * at));
        DemoViewCommand[] commands = Packets(inputs);
        Turns(commands.Select(static command => command.View.LocalAngles.Yaw)).Select(static turn => MathF.Round(turn)).Distinct().Order().ShouldBe([0f, Step, 2f * Step]);

        ((float Pitch, float Yaw, float Roll) View, (float Pitch, float Yaw, float Roll) Local)[] aims = ViewByCommand.Aims(commands, Ticks(commands), inputs).ShouldNotBeNull();

        Turns(aims.Select(static aim => aim.Local.Yaw)).Skip(100).SkipLast(100).ShouldAllBe(static turn => Math.Abs(turn - Step) < 0.05f);
        aims.ShouldAllBe(static aim => Math.Abs(aim.View.Pitch - aim.Local.Pitch - Punch) < 0.001f);
    }

    /// <summary>Three inputs made in one slow frame have one aim: the turn goes through the last of each three, not up a stair.</summary>
    [Test]
    public void Aims_OfASlowGamesInputs_AreASlopeAndNoStair()
    {
        RecordedInput[] inputs = [.. Inputs(static at => Turned(Step * (at - (at % 3)))).Select(static (input, at) => input with { Tick = FirstTick + at - (at % 3) })];
        DemoViewCommand[] commands = Packets(inputs);

        ((float, float, float) View, (float Pitch, float Yaw, float Roll) Local)[] aims = ViewByCommand.Aims(commands, Ticks(commands), inputs).ShouldNotBeNull();

        Turns(aims.Select(static aim => aim.Local.Yaw)).Skip(100).SkipLast(100).ShouldAllBe(static turn => Math.Abs(turn - Step) < 0.1f);
    }

    /// <summary>A view that is not the recorder's own, another's eyes or one the server turned, is as it was recorded, and the ones about it are even.</summary>
    [TestCase(90f, 0f)]
    [TestCase(0f, 5f)]
    public void Aims_OfAViewThatIsNotHis_AreTheRecorded(float view, float local)
    {
        RecordedInput[] inputs = Inputs(static at => Turned(Step * at));
        DemoViewCommand[] commands =
        [
            .. Packets(inputs).Select((command, at) => at is < 300 or > 310
                ? command
                : command with { View = command.View with { ViewAngles = (0f, Turned(command.View.Angles.Yaw + view), 0f), LocalViewAngles = (10f + local, command.View.LocalAngles.Yaw, 0f) } }),
        ];

        ((float, float, float) View, (float Pitch, float Yaw, float Roll) Local)[] aims = ViewByCommand.Aims(commands, Ticks(commands), inputs).ShouldNotBeNull();

        aims[300..311].ShouldBe(commands[300..311].Select(static command => (command.View.Angles, command.View.LocalAngles)));
        Turns(aims[100..300].Select(static aim => aim.Local.Yaw)).ShouldAllBe(static turn => Math.Abs(turn - Step) < 0.05f);
    }

    /// <summary>Inputs that are not what the packets aim by, and too few of them, say nothing.</summary>
    [TestCase(40f, Count)]
    [TestCase(0f, 50)]
    public void Aims_WhereTheInputsAreNotTheAim_AreNone(float off, int inputs)
    {
        RecordedInput[] read = Inputs(static at => Turned(Step * at));
        DemoViewCommand[] commands = Packets(read);

        ViewByCommand.Aims(commands, Ticks(commands), [.. read.Take(inputs).Select(input => input with { Aim = (input.Aim.Pitch + off, input.Aim.Yaw, 0f) })]).ShouldBeNull();
    }

    private static RecordedInput[] Inputs(Func<int, float> yaw) =>
        [.. Enumerable.Range(0, Count).Select(at => new RecordedInput(FirstTick + at, FirstCommand + at, (10f, yaw(at), 0f)))];

    private static DemoViewCommand[] Packets(RecordedInput[] inputs) =>
    [
        .. Enumerable.Range(0, Count).Select(at =>
        {
            int newest = at % 7 == 3 ? at - 1 : at;
            (float pitch, float yaw, float roll) = inputs[newest].Aim;
            return new DemoViewCommand(
                DemoCommandType.Packet, FirstTick + at,
                new RecordedView { ViewOrigin = (1f, 1f, 1f), ViewAngles = (pitch + Punch, yaw, roll), LocalViewAngles = (pitch, yaw, roll) },
                ServerTick: 1000 + at, NewestInput: newest);
        }),
    ];

    private static int[] Ticks(DemoViewCommand[] commands) => [.. commands.Select(static command => command.Tick)];

    private static float Turned(float angle) => MathF.IEEERemainder(angle, 360f);

    private static IEnumerable<float> Turns(IEnumerable<float> yaws)
    {
        float[] all = [.. yaws];
        return all.Zip(all.Skip(1), static (a, b) => Turned(b - a));
    }
}
