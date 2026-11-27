using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How many prop updates latched the animation variables, and how many of those did so on an update that did not carry
/// `m_flAnimTime` (B876 review 2).
/// </summary>
/// <remarks>
/// **The production counters, carried from the gate** (B243): `ScenePropTrack.Add` returns the latch it decided and the
/// build counts it beside the decoder's own sent list (`EntityState.AnimationSentBy`), so nothing here re-derives a latch.
/// The engine's count of the second is zero — only a carried time's receive proxy changes `m_flAnimTime`
/// (`c_baseentity.cpp:316`) — so a nonzero one is the retained offset re-decoded against a later packet's base.
/// **The control** is the first count: a demo whose props latch at all must show a nonzero one, or the instrument saw
/// nothing.
///
/// <code>
///   animation-latches z1800
/// </code>
/// </remarks>
public sealed class AnimationLatchProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "animation-latches";

    /// <inheritdoc/>
    public string Summary =>
        "prop animation latches, and those on an update that did not carry m_flAnimTime (B876 review 2): animation-latches <demo>";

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

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {timeline.AnimationLatches} animation latches; client-side writes " +
            $"{timeline.ClientSideAnimationWrites.Writes} over {timeline.ClientSideAnimationWrites.Entities} entities, " +
            $"{timeline.ClientSideAnimationWrites.TicksAfter} ticks after a first write; " +
            $"{timeline.ClientSideAnimationTimesCarried} client-side times carried"));
    }
}
