using System;
using System.Collections.Generic;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Whether a recording ever sends a move child while its parent is out of the PVS (B891 round 9).
/// </summary>
/// <remarks>
/// `PostDataUpdate` relinks a child to its network move parent (<c>c_baseentity.cpp:2604</c>), and `:2602` notes the
/// case "a child was sent without its parent". A live server forces a transmitted entity's move parent to transmit
/// (server <c>baseentity.cpp:4133-4138</c>); SourceTV marks the child, not the parent, as always sent
/// (<c>:4116-4124</c>), so whether a recording can hold the case is a question about real bytes. On SourceTV it does
/// not decide the link: each frame's `FixupMovmentParents` relinks every child (<c>hltvcamera.cpp:494-517</c>).
///
/// Counted at every update of every prop track in the PVS that names a parent: the parent's occupant at that tick
/// in the PVS (the control: an instrument that finds no linked child at all is broken), out of it, or absent — a
/// player parent is not a prop track, so it counts as absent. The orphan count has no positive control.
/// </remarks>
public sealed class OrphanChildrenProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "orphan-children";

    /// <inheritdoc/>
    public string Summary =>
        "updates of a move child in the PVS whose parent is out of it (B891): orphan-children <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            output.WriteLine(Summary);
            return;
        }

        string? path = DemoCorpus.Find(arguments[0], output);
        if (path is null)
        {
            output.WriteLine($"No demo named '{arguments[0]}'.");
            return;
        }

        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(path), output);
        int linked = 0;
        int orphaned = 0;
        int absent = 0;

        // The second control: a recording in which nothing ever leaves the PVS (`tv_transmitall`) cannot hold the case.
        int parentsOut = 0;
        int first = timeline.FirstTick;
        int last = timeline.LastTick;

        foreach (ScenePropTrack child in timeline.Props)
        {
            for (int tick = first; tick <= last; tick++)
            {
                if (child.UpdatedAt(tick)
                    && child.StatedAt(tick) is { OutOfPvs: true }
                    && child.FactsAt(tick).AttachedTo is not null)
                {
                    parentsOut++;
                }

                if (!child.UpdatedAt(tick)
                    || child.StatedAt(tick) is not { OutOfPvs: false }
                    || child.FactsAt(tick).AttachedTo is not { } parent)
                {
                    continue;
                }

                if (timeline.TrackFor(parent, tick)?.StatedAt(tick) is not { } stated)
                {
                    absent++;
                }
                else if (stated.OutOfPvs)
                {
                    orphaned++;
                    output.WriteLine($"  orphan: {child.EntityIndex} {child.ClassName} on {parent} at {tick}");
                }
                else
                {
                    linked++;
                }
            }
        }

        output.WriteLine(
            $"{Path.GetFileName(path)}: linked {linked}, parent out of the PVS {orphaned}, absent {absent}; " +
            $"a parented entity leaving the PVS {parentsOut}");
    }
}
