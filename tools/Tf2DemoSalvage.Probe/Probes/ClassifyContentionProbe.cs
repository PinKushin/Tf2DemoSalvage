using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How long a frame's <see cref="DemoTimeline.PropsAt"/> waits while <see cref="DemoTimeline.ClassifyListingsAhead"/>
/// runs (B933): the opening frame of z1800 logged 13.3 s in `sample` at tick 6, where a sample costs milliseconds.
/// </summary>
/// <remarks>
/// **The control** is the same call before the classifier starts, on the same timeline. Then the classifier starts and
/// the probe samples one tick after another, as frames would, until classification ends, printing each call's time
/// carried from its own stopwatch, the worst, and the classification's own duration.
/// <code>
///   classify-contention z1800 6
/// </code>
/// </remarks>
public sealed class ClassifyContentionProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "classify-contention";

    /// <inheritdoc/>
    public string Summary =>
        "ms each PropsAt waits while ClassifyListingsAhead runs, against the same call before it starts (B933): " +
        "classify-contention <demo> [tick 6] [jump tick: PropsAt there cold, then classified]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        int tick = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 6;
        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(path), output);
        List<SceneProp> into = [];

        Stopwatch control = Stopwatch.StartNew();
        timeline.PropsAt(tick, into);
        output.WriteLine($"control: PropsAt({tick}) with no classifier in {control.Elapsed.TotalMilliseconds:0.0} ms");

        // A jump before classification: the frame classifies every track it reaches itself (B932's residual).
        if (arguments.Count > 2)
        {
            int jump = int.Parse(arguments[2], CultureInfo.InvariantCulture);
            DemoTimeline cold = ProbeInstall.Timeline(File.ReadAllBytes(path), output);
            Stopwatch unclassified = Stopwatch.StartNew();
            cold.PropsAt(jump, into);
            output.WriteLine($"jump: PropsAt({jump}) unclassified in {unclassified.Elapsed.TotalMilliseconds:0} ms");

            into.Clear();
            DemoTimeline warm = ProbeInstall.Timeline(File.ReadAllBytes(path), output);
            warm.ClassifyListings(CancellationToken.None);
            Stopwatch classifiedJump = Stopwatch.StartNew();
            warm.PropsAt(jump, into);
            output.WriteLine($"jump: PropsAt({jump}) classified in {classifiedJump.Elapsed.TotalMilliseconds:0} ms");
            return;
        }

        Stopwatch whole = Stopwatch.StartNew();
        Task classify = timeline.ClassifyListingsAhead(CancellationToken.None);
        double worst = 0;
        int calls = 0;
        int sampled = tick;

        while (!classify.IsCompleted)
        {
            into.Clear();
            Stopwatch one = Stopwatch.StartNew();
            timeline.PropsAt(++sampled, into);
            double ms = one.Elapsed.TotalMilliseconds;
            worst = Math.Max(worst, ms);
            calls++;

            if (ms > 50)
            {
                output.WriteLine($"  PropsAt({sampled}) waited {ms:0.0} ms, {whole.Elapsed.TotalMilliseconds:0} ms into classification");
            }
        }

        classify.GetAwaiter().GetResult();
        output.WriteLine(
            $"classification: {whole.Elapsed.TotalMilliseconds:0} ms; {calls} PropsAt calls meanwhile, worst {worst:0.0} ms");
    }
}
