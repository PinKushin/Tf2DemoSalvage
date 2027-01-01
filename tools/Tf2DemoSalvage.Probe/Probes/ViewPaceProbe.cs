using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How evenly the recorder's own view moves and turns, frame by frame, through the production <see cref="DemoPlayer"/>, with
/// <c>demo_retimeview</c> off (TF2's own playback) and on (D238, B1401).
/// </summary>
/// <remarks>
/// A frame is judged where the median step of the eleven around it says he moves. A stall is under 40% of both its neighbours, a jump over 160% of
/// both, as kindredtf's tool counts them; the spread is the standard deviation of a step over that median, 0 for a perfectly even one. Steps of a
/// teleport are left out. The off line is the control: it is the engine's answer, and uneven on any match a player recorded.
/// </remarks>
public sealed class ViewPaceProbe : IProbe
{
    private const int Half = 5;

    /// <inheritdoc/>
    public string Name => "viewpace";

    /// <inheritdoc/>
    public string Summary => "how evenly the recorder's view moves and turns, demo_retimeview off and on: viewpace <demo> [fps=60]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        int fps = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 60;
        DemoPreRead read = DemoPreRead.Read(File.ReadAllBytes(path));
        double length = 1d / fps / read.IntervalPerTick;
        int[] ticks = [.. read.ViewCommands.Where(static command => command.Type == Core.Container.DemoCommandType.Packet).Select(static command => command.Tick)];

        foreach (bool retimed in (bool[])[false, true])
        {
            DemoPlayer player = new(read, read.Interpolation(ProbeInstall.Interp())) { ConVars = () => DemoViewConVars.Defaults with { RetimeView = retimed } };
            List<(float X, float Y, float Z)> at = [];
            List<float> yaw = [];

            for (double tick = ticks[0] + 1; tick < ticks[^1] - 10; tick += length)
            {
                if (player.InterpolateViewpoint(tick) is { } view)
                {
                    at.Add(view.Origin);
                    yaw.Add(view.Angles.Yaw);
                }
            }

            double[] moved = [.. at.Zip(at.Skip(1), static (a, b) => Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2)))];
            double[] turned = [.. yaw.Zip(yaw.Skip(1), static (a, b) => Math.Abs(Math.IEEERemainder(b - a, 360d)))];
            output.WriteLine($"demo_retimeview {(retimed ? 1 : 0)}: moves {Pace(moved, 1d, 60d)}; turns {Pace(turned, 0.3d, 90d)}");
            Tell("moves", moved, 1d, 60d);
            Tell("turns", turned, 0.3d, 90d);
        }

        void Tell(string what, double[] steps, double least, double most)
        {
            foreach ((double ratio, int frame) in Worst(steps, least, most))
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  {what}, {ratio:0.0} times the pace at tick {ticks[0] + 1 + (frame * length):0.0}: {string.Join(' ', steps[(frame - 3)..(frame + 4)].Select(static step => step.ToString("0.0", CultureInfo.InvariantCulture)))}"));
            }
        }
    }

    /// <summary>The six frames furthest over the pace around them.</summary>
    private static IEnumerable<(double Ratio, int Frame)> Worst(double[] steps, double least, double most) =>
        Enumerable.Range(Half, Math.Max(0, steps.Length - (2 * Half)))
            .Select(frame => (Around: steps[(frame - Half)..(frame + Half + 1)].Order().ToArray(), Frame: frame))
            .Where(one => one.Around[Half] >= least && one.Around[^1] <= most)
            .Select(one => (steps[one.Frame] / one.Around[Half], one.Frame))
            .OrderByDescending(static one => one.Item1)
            .Take(6);

    /// <summary>The judged frames, and how even they are.</summary>
    /// <param name="steps">A step a frame.</param>
    /// <param name="least">The median below which he stands.</param>
    /// <param name="most">The step from which it is a teleport.</param>
    private static string Pace(double[] steps, double least, double most)
    {
        int judged = 0, stalls = 0, jumps = 0;
        double squares = 0d;
        double[] around = new double[(2 * Half) + 1];

        for (int frame = Half; frame < steps.Length - Half; frame++)
        {
            Array.Copy(steps, frame - Half, around, 0, around.Length);
            Array.Sort(around);

            if (around[Half] < least || around[^1] > most)
            {
                continue;
            }

            (double before, double step, double after) = (steps[frame - 1], steps[frame], steps[frame + 1]);
            judged++;
            stalls += step < 0.4d * Math.Min(before, after) ? 1 : 0;
            jumps += step > 1.6d * Math.Max(before, after) ? 1 : 0;
            squares += Math.Pow((step / around[Half]) - 1d, 2);
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{judged} frames, stalls {100d * stalls / Math.Max(judged, 1):0.00}%, jumps {100d * jumps / Math.Max(judged, 1):0.00}%, spread {Math.Sqrt(squares / Math.Max(judged, 1)):0.000}");
    }
}
