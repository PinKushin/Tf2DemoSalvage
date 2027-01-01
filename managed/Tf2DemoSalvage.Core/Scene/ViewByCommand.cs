using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The recorded origins laid out evenly over the recorder's own commands: the second half of <c>demo_retimeview</c> (D238, B1401).</summary>
/// <remarks>
/// **Why the server's tick alone leaves stalls.** The origin in a packet is where the server had the recorder after the last of his commands it
/// had run, and how many it has run by one of its ticks is the network's doing: none new in one tick and the view stands, two in the next and it
/// goes twice as far. The packet says which command that was (<c>m_nOutSequenceNrAck</c>, the last of its prologue), and the commands themselves
/// are one a tick. So each packet is given the origin of the command that an even count has reached by its tick, read off the line through the
/// origins of the commands.
///
/// **The even count** is the packet's tick less how far the commands lag behind it, smoothed over three seconds
/// (<see cref="Window"/>), so a slow drift is followed and a hitch is not.
///
/// **After kindredtf's `pov_demo_retime.py`** (https://github.com/kindredtf/tf2-pov-demo-fix, Copyright (c) 2026 kindredtf, MIT;
/// `tools/native-audio/licenses/TF2-POV-DEMO-FIX-LICENSE.txt`, in the download's `licenses`): the idea, the window, the test of the aim and the rule for a
/// slow game's inputs. That one writes the demo anew; here nothing in it changes.
///
/// **What is left as recorded**: a packet with no server tick or whose acknowledgements stand still, a run of few packets, an aim that is not the
/// recorder's own, and no origin is drawn across a jump of more than <see cref="Jump"/> units a command or a recorded cut.
/// </remarks>
internal static class ViewByCommand
{
    /// <summary>How many packets the lag is smoothed over, a Hann window: about three seconds.</summary>
    internal const int Window = 201;

    /// <summary>How many inputs either side a hitch counts for.</summary>
    private const int Around = 33;

    /// <summary>The difference below which two aims are one, and the most a shot, a blow or a shake puts on top of one, in degrees.</summary>
    private const float SameAim = 0.01f, MostPunch = 30f;

    /// <summary>The distance a command covers from which it is a teleport: 6,700 units a second, past any speed a player reaches.</summary>
    private const float Jump = 100f;

    /// <summary>The distance from which one command alone is a hop, if those around it go less than a quarter of it: 660 units a second.</summary>
    private const float Hop = 10f;

    /// <summary>The origins, one a command of the stream.</summary>
    /// <param name="commands">The view commands, in stream order.</param>
    /// <param name="ticks">Each one's tick on the server's clock, as <see cref="DemoPlayer.ServerTimed"/> placed it.</param>
    /// <returns>The even origin of each packet that has one, the recorded origin of every other command.</returns>
    public static (float X, float Y, float Z)[] Origins(IReadOnlyList<DemoViewCommand> commands, int[] ticks)
    {
        (float X, float Y, float Z)[] origins = new (float X, float Y, float Z)[commands.Count];

        for (int index = 0; index < commands.Count; index++)
        {
            origins[index] = commands[index].View.Origin;
        }

        for (int start = 0; start < commands.Count;)
        {
            int end = start + 1;

            if (Counted(commands[start]))
            {
                while (end < commands.Count && Counted(commands[end]) && ticks[end] >= ticks[end - 1] &&
                       commands[end].Acknowledged.GetValueOrDefault() >= commands[end - 1].Acknowledged.GetValueOrDefault() &&
                       !Leaps(ticks[end - 1] - (long)commands[end - 1].Acknowledged.GetValueOrDefault(), ticks[end] - (long)commands[end].Acknowledged.GetValueOrDefault()))
                {
                    end++;
                }

                Lay(commands, ticks, start, end, origins);
            }

            start = end;
        }

        return origins;
    }

    /// <summary>Each packet's view and local angles on the even count of the recorder's inputs, or null where his inputs do not say where he looked.</summary>
    /// <param name="commands">The view commands, in stream order.</param>
    /// <param name="ticks">Each one's tick on the server's clock.</param>
    /// <param name="inputs">His inputs (<see cref="DemoPreRead.Inputs"/>).</param>
    /// <returns>An angle pair a command, or null.</returns>
    /// <remarks>
    /// A packet's `localViewAngles` is the aim of the last input before it, exactly; an input is one tick, and how many come between two packets is
    /// the network's doing again. So the aim is read off the line through the inputs at an even count. `viewAngles` has the view punch and the
    /// shakes on top, which are carried over as they stand.
    ///
    /// **A slow game makes several inputs in one frame, all with one aim.** The last of such a run alone is on the line, or a turn is a staircase.
    /// A run longer than the hitches about it (<see cref="Around"/> inputs either side) is somebody who holds still, and all of it is.
    /// </remarks>
    public static ((float Pitch, float Yaw, float Roll) View, (float Pitch, float Yaw, float Roll) Local)[]? Aims(
        IReadOnlyList<DemoViewCommand> commands, int[] ticks, IReadOnlyList<RecordedInput> inputs)
    {
        if (inputs.Count < Window || !AreTheAims(commands, inputs))
        {
            return null;
        }

        for (int index = 1; index < inputs.Count; index++)
        {
            if (inputs[index].Command <= inputs[index - 1].Command)
            {
                return null;
            }
        }

        List<int> kept = Turned(inputs);
        ((float, float, float) View, (float, float, float) Local)[] aims = new ((float, float, float), (float, float, float))[commands.Count];

        for (int index = 0; index < commands.Count; index++)
        {
            aims[index] = (commands[index].View.Angles, commands[index].View.LocalAngles);
        }

        int knot = 0;

        for (int start = 0; start < commands.Count;)
        {
            int end = start + 1;

            if (Aimed(commands[start]))
            {
                while (end < commands.Count && Aimed(commands[end]) && ticks[end] >= ticks[end - 1] &&
                       !Leaps(ticks[end - 1] - (long)inputs[commands[end - 1].NewestInput].Command, ticks[end] - (long)inputs[commands[end].NewestInput].Command))
                {
                    end++;
                }

                if (end - start >= Window)
                {
                    Turn(commands, ticks, inputs, kept, ref knot, start, end, aims);
                }
            }

            start = end;
        }

        return aims;
    }

    private static bool Aimed(DemoViewCommand command) =>
        command.Type == DemoCommandType.Packet && command.ServerTick is not null && command.NewestInput >= 0 && !command.View.IsDefault;

    /// <summary>
    /// Whether the commands fall behind the ticks, or catch up, by more than half a second at once: the recorder's game or the server stood still. Smoothed over,
    /// that would stall the view before it and hurry it after, so each side is laid by itself.
    /// </summary>
    private static bool Leaps(long before, long after) => Math.Abs(after - before) > Around;

    /// <summary>Whether a packet's view is the recorder's own aim: what the input before it had, with no more on top than a punch.</summary>
    /// <remarks>The server can turn him, and while he is dead the view can be another's or look at his killer; his mouse has no say in those.</remarks>
    private static bool IsOwnAim(RecordedView view, RecordedInput input) =>
        Near(view.LocalAngles, input.Aim, SameAim) && Near(view.Angles, view.LocalAngles, MostPunch);

    private static bool Near((float Pitch, float Yaw, float Roll) one, (float Pitch, float Yaw, float Roll) other, float most) =>
        Math.Abs(Wrapped(one.Pitch - other.Pitch)) < most && Math.Abs(Wrapped(one.Yaw - other.Yaw)) < most;

    /// <summary>Whether nineteen packets in twenty have the aim of the input before them.</summary>
    private static bool AreTheAims(IReadOnlyList<DemoViewCommand> commands, IReadOnlyList<RecordedInput> inputs)
    {
        int asked = 0, same = 0;

        for (int index = 0; index < commands.Count; index++)
        {
            if (!Aimed(commands[index]))
            {
                continue;
            }

            asked++;
            same += Near(commands[index].View.LocalAngles, inputs[commands[index].NewestInput].Aim, SameAim) ? 1 : 0;
        }

        return asked > 0 && same > 0.95 * asked;
    }

    /// <summary>The inputs the line goes through: all but the earlier ones of a run of one aim no longer than a hitch.</summary>
    private static List<int> Turned(IReadOnlyList<RecordedInput> inputs)
    {
        // How many inputs share each one's tick, or how many ticks it waited.
        int[] busy = new int[inputs.Count];

        for (int start = 0; start < inputs.Count;)
        {
            int end = start + 1;

            while (end < inputs.Count && inputs[end].Tick == inputs[start].Tick)
            {
                end++;
            }

            int waited = end < inputs.Count ? inputs[end].Tick - inputs[start].Tick : 0;
            Array.Fill(busy, Math.Max(end - start, waited), start, end - start);
            start = end;
        }

        List<int> kept = [];

        for (int start = 0; start < inputs.Count;)
        {
            int end = start + 1;

            while (end < inputs.Count && inputs[end].Aim == inputs[start].Aim)
            {
                end++;
            }

            int hitch = 0;

            for (int near = Math.Max(0, start - Around); near < Math.Min(inputs.Count, end + Around); near++)
            {
                hitch = Math.Max(hitch, Math.Min(busy[near], Around));
            }

            // Held still: every one. Else the last, which is where the turn had got to.
            int longest = hitch > 1 ? hitch + 1 : 1;

            for (int index = end - start > longest ? start : end - 1; index < end; index++)
            {
                kept.Add(index);
            }

            start = end;
        }

        return kept;
    }

    private static void Turn(
        IReadOnlyList<DemoViewCommand> commands, int[] ticks, IReadOnlyList<RecordedInput> inputs, List<int> kept, ref int knot, int start, int end,
        ((float Pitch, float Yaw, float Roll) View, (float Pitch, float Yaw, float Roll) Local)[] aims)
    {
        double[] lag = new double[end - start];

        for (int index = start; index < end; index++)
        {
            lag[index - start] = ticks[index] - (double)inputs[commands[index].NewestInput].Command;
        }

        double[] even = Smooth(lag);
        double reached = double.NegativeInfinity;

        for (int index = start; index < end; index++)
        {
            reached = Math.Max(reached, ticks[index] - even[index - start]);

            // Back first: a run can begin before where the last one's count had got to.
            while (knot > 0 && inputs[kept[knot]].Command > reached)
            {
                knot--;
            }

            while (knot + 1 < kept.Count && inputs[kept[knot + 1]].Command <= reached)
            {
                knot++;
            }

            if (!IsOwnAim(commands[index].View, inputs[commands[index].NewestInput]))
            {
                continue;
            }

            (_, int from, (float pitch, float yaw, float roll)) = inputs[kept[knot]];

            if (knot + 1 < kept.Count && reached > from)
            {
                (_, int to, (float nextPitch, float nextYaw, float nextRoll)) = inputs[kept[knot + 1]];
                float along = (float)((reached - from) / (to - from));
                pitch += (nextPitch - pitch) * along;
                yaw = Wrapped(yaw + (Wrapped(nextYaw - yaw) * along));
                roll += Wrapped(nextRoll - roll) * along;
            }

            (float viewPitch, float viewYaw, float viewRoll) = commands[index].View.Angles;
            (float localPitch, float localYaw, float localRoll) = commands[index].View.LocalAngles;
            aims[index] = (
                (pitch + Wrapped(viewPitch - localPitch), Wrapped(yaw + Wrapped(viewYaw - localYaw)), roll + Wrapped(viewRoll - localRoll)),
                (pitch, yaw, roll));
        }
    }

    /// <summary>An angle between -180 and 180.</summary>
    private static float Wrapped(float angle) => MathF.IEEERemainder(angle, 360f);

    private static bool Counted(DemoViewCommand command) =>
        command.Type == DemoCommandType.Packet && command.ServerTick is not null && command.Acknowledged is not null && !command.View.IsDefault;

    /// <summary>One run: consecutive packets whose ticks and acknowledgements never step back.</summary>
    private static void Lay(IReadOnlyList<DemoViewCommand> commands, int[] ticks, int start, int end, (float X, float Y, float Z)[] origins)
    {
        List<Knot> knots = Knots(commands, start, end);

        // A recording that acknowledges nothing, or hardly, says nothing of where he was between.
        if (end - start < Window || knots.Count < (end - start) / 4)
        {
            return;
        }

        double[] lag = new double[end - start];

        for (int index = start; index < end; index++)
        {
            lag[index - start] = ticks[index] - (double)commands[index].Acknowledged.GetValueOrDefault();
        }

        double[] even = Smooth(lag);
        double reached = double.NegativeInfinity;
        int knot = 0;

        for (int index = start; index < end; index++)
        {
            reached = Math.Max(reached, ticks[index] - even[index - start]);

            while (knot + 1 < knots.Count && knots[knot + 1].Command <= reached)
            {
                knot++;
            }

            Knot from = knots[knot];

            if (knot + 1 == knots.Count || knots[knot + 1].Jumps || reached <= from.Command)
            {
                origins[index] = from.At;
                continue;
            }

            Knot to = knots[knot + 1];
            float along = (float)((reached - from.Command) / (to.Command - from.Command));
            origins[index] = (
                from.At.X + ((to.At.X - from.At.X) * along), from.At.Y + ((to.At.Y - from.At.Y) * along), from.At.Z + ((to.At.Z - from.At.Z) * along));
        }
    }

    /// <summary>Each acknowledged command once, with the origin of the first packet that acknowledged it.</summary>
    private static List<Knot> Knots(IReadOnlyList<DemoViewCommand> commands, int start, int end)
    {
        List<Knot> knots = [];

        for (int index = start; index < end; index++)
        {
            int command = commands[index].Acknowledged.GetValueOrDefault();
            (float X, float Y, float Z) at = commands[index].View.Origin;

            if (knots.Count == 0)
            {
                knots.Add(new Knot(command, at, false));
            }
            else if (command > knots[^1].Command)
            {
                Knot last = knots[^1];
                (float x, float y, float z) = (at.X - last.At.X, at.Y - last.At.Y, at.Z - last.At.Z);
                float far = Jump * (command - last.Command);
                float went = MathF.Sqrt((x * x) + (y * y) + (z * z));
                knots.Add(new Knot(command, at, commands[index].View.IsCut || went > far) { Went = went / (command - last.Command) });
            }
        }

        // A hop: far in one command, and hardly moving in the ones either side, which nobody with momentum does. His view goes so to another's
        // eyes or out of his corpse, and is as sharp as it was.
        for (int at = 1; at < knots.Count; at++)
        {
            float around = Math.Max(at > 1 ? knots[at - 1].Went : 0f, at + 1 < knots.Count ? knots[at + 1].Went : 0f);

            if (knots[at].Went > Hop && knots[at].Went > 4f * around)
            {
                knots[at] = knots[at] with { Jumps = true };
            }
        }

        return knots;
    }

    /// <summary>The lag under a Hann window, its ends held.</summary>
    /// <remarks>ponytail: a product a packet of the window, some 25 million for a long match, once as it opens.</remarks>
    private static double[] Smooth(double[] lag)
    {
        const int Half = Window / 2;
        double[] weights = new double[Window];
        double sum = 0d;

        for (int at = 0; at < Window; at++)
        {
            weights[at] = 0.5d - (0.5d * Math.Cos(2d * Math.PI * (at + 1) / (Window + 1)));
            sum += weights[at];
        }

        double[] smooth = new double[lag.Length];

        for (int index = 0; index < lag.Length; index++)
        {
            double total = 0d;

            for (int at = 0; at < Window; at++)
            {
                total += weights[at] * lag[Math.Clamp(index + at - Half, 0, lag.Length - 1)];
            }

            smooth[index] = total / sum;
        }

        return smooth;
    }

    /// <summary>Where the server had him after one of his commands.</summary>
    /// <param name="Command">The command's number.</param>
    /// <param name="At">The origin.</param>
    /// <param name="Jumps">Whether he did not walk there from the one before.</param>
    private readonly record struct Knot(int Command, (float X, float Y, float Z) At, bool Jumps)
    {
        /// <summary>How far he went a command from the one before.</summary>
        public float Went { get; init; }
    }
}
