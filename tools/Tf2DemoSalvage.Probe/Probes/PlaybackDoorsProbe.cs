using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The door fence on a real demo (D283 step 5): driven by viewer-like fractional ticks, where the demo player draws each
/// `CBaseDoor` against where the old timeline draws it at the same tick, and what a rewind costs.
/// </summary>
/// <remarks>
/// **Its controls**: it prints how many door poses it compared and how far the doors moved over the run, since agreement
/// over doors that never moved, or over none, says nothing; and the worst disagreement names its tick and entity, so a
/// difference can be looked at. It asserts nothing (D38).
/// </remarks>
public sealed class PlaybackDoorsProbe : IProbe
{
    private const string Door = "CBaseDoor";

    /// <inheritdoc/>
    public string Name => "playback-doors";

    /// <inheritdoc/>
    public string Summary =>
        "where the demo player draws each door against the old timeline, at fractional ticks, and one rewind's cost: playback-doors <demo> [snapshot seconds [entity from-tick to-tick]]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("playback-doors <demo> [snapshot seconds]");
            return;
        }

        double snapshotSeconds = arguments.Count > 1 ? double.Parse(arguments[1], CultureInfo.InvariantCulture) : 5d;
        (int Entity, double From, double To)? trace = arguments.Count > 4
            ? (int.Parse(arguments[2], CultureInfo.InvariantCulture),
                double.Parse(arguments[3], CultureInfo.InvariantCulture),
                double.Parse(arguments[4], CultureInfo.InvariantCulture))
            : null;
        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        using DemoPlayback playback = new(
            DemoCommandReader.ReadFile(path),
            (ushort)header.NetworkProtocol,
            ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf),
            snapshotSeconds);

        // Frames of a third of a tick to two ticks, stepped by the golden ratio so they spread without a generator.
        double phase = 0d;
        int frame = 0;
        Dictionary<int, Disagreement> runs = [];
        List<Disagreement> closed = [];
        List<SceneProp> props = [];
        Dictionary<int, (float Low, float High)> travel = [];
        int compared = 0;
        int differ = 0;
        int otherClass = 0;
        int pastNewest = 0;
        int insideShown = 0;
        double worstInside = 0d;
        HashSet<(int, string)> otherClassSeen = [];
        (double Delta, double Tick, int Entity) worst = (0d, 0d, 0);
        System.Diagnostics.Stopwatch played = System.Diagnostics.Stopwatch.StartNew();

        for (double tick = 1d; tick < timeline.LastTick && !playback.Host.Stopped; tick += 0.3 + (1.9 * phase))
        {
            phase = (phase + 0.6180339887) % 1d;
            playback.AdvanceTo(tick, jumped: false, ViewGates.Drawn);
            timeline.PropsAt(tick, props);
            foreach (SceneProp prop in props)
            {
                if (!string.Equals(prop.ClassName, Door, StringComparison.Ordinal) ||
                    playback.Host.Entities?.Get(prop.EntityIndex) is not { } entity)
                {
                    continue;
                }

                // An index is not an identity: the player's slot may hold another class by now. Compared, such a pair
                // reads as a door hundreds of units off; it is counted apart, with where the player's door of that
                // model sits, if it has one.
                string hostClass = playback.Host.Table?.TryGet(prop.EntityIndex, out EntityState? state) == true
                    ? state?.ClassName ?? "none"
                    : "none";
                if (!string.Equals(hostClass, Door, StringComparison.Ordinal))
                {
                    otherClass++;
                    if (otherClassSeen.Add((prop.EntityIndex, hostClass)))
                    {
                        ClientEntity? twin = playback.Host.Entities.All.FirstOrDefault(other =>
                            string.Equals(other.ModelPath, prop.ModelPath, StringComparison.Ordinal) && other.Index != prop.EntityIndex);
                        output.WriteLine(
                            $"  slot {prop.EntityIndex} from tick {tick:0.00}: timeline door {prop.ModelPath} at z {prop.Pose.Z:0.00}, " +
                            $"player holds {hostClass}; player's {prop.ModelPath} is " +
                            (twin is null ? "nowhere" : $"entity {twin.Index} at z {twin.NetworkOrigin[2]:0.00}"));
                    }

                    continue;
                }

                ScenePose host = entity.Placed(prop.Pose);
                if (trace is { } at && prop.EntityIndex == at.Entity && tick >= at.From && tick <= at.To)
                {
                    output.WriteLine(
                        $"  trace {tick:0.000} host class {(playback.Host.Table?.TryGet(at.Entity, out EntityState? held) == true ? held.ClassName : "none")} " +
                        $"at x {host.X:0.0} y {host.Y:0.0} host z {host.Z:0.00} timeline x {prop.Pose.X:0.0} y {prop.Pose.Y:0.0} z {prop.Pose.Z:0.00} network z {entity.NetworkOrigin[2]:0.00} " +
                        $"sim {entity.SimulationTime:0.000} listed {entity.IsOnInterpolationList} interp frame {entity.InterpolationFrame} " +
                        $"no-interp {entity.IsNoInterpolationFrame} dormant {entity.IsDormant} handle {entity.HasRenderHandle} " +
                        $"should draw {entity.ShouldDraw} render mode {entity.RenderMode} effects 0x{entity.Effects:x} model {entity.ModelPath} children [{string.Join(", ", playback.Host.Entities.All.Where(other => other.MoveParent == entity).Select(other => $"{other.Index} handle {other.HasRenderHandle} parent {other.ResolvedMoveParent}"))}] " +
                        $"pointing here [{string.Join(", ", playback.Host.Entities.All.Where(other => other.ResolvedMoveParent == entity.Index).Select(other => $"{other.Index} dormant {other.IsDormant} handle {other.HasRenderHandle} linked {other.MoveParent?.Index}"))}] client tick {playback.Host.ClientTick} server tick {playback.Host.ServerTick}");
                    InterpolatedVar origin = entity.WatcherOf(entity.Origin) ?? throw new InvalidOperationException("no origin watcher");
                    double render = ((playback.Host.ClientTick + playback.Host.DrawnTick - playback.Host.PlaybackTick) * playback.Host.IntervalPerTick)
                        - playback.Host.InterpolationAmount;
                    output.Write($"    render time {render:0.000}, origin history:");
                    for (int entry = 0; entry < origin.Count; entry++)
                    {
                        output.Write(
                            $" ({origin.ChangeTimeAt(entry):0.000}, {origin.ValuesAt(entry)[0]:0.0} {origin.ValuesAt(entry)[1]:0.0} {origin.ValuesAt(entry)[2]:0.0})");
                    }

                    output.WriteLine();
                }

                double delta = Math.Sqrt(
                    Math.Pow(host.X - prop.Pose.X, 2) + Math.Pow(host.Y - prop.Pose.Y, 2) + Math.Pow(host.Z - prop.Pose.Z, 2));
                compared++;
                differ += delta > 0.01 ? 1 : 0;

                // Where the player's door has run past its newest sample, the engine extrapolates and then holds
                // (`interpolatedvar.h:997-1025`, `noMoreChanges`); the old timeline never does. Counted, so a
                // disagreement outside that region stands out.
                if (delta > 0.01 && entity.WatcherOf(entity.Origin) is { Count: > 0 } watched)
                {
                    double renderTime = ((playback.Host.ClientTick + playback.Host.DrawnTick - playback.Host.PlaybackTick)
                        * playback.Host.IntervalPerTick) - playback.Host.InterpolationAmount;
                    if (renderTime > watched.ChangeTimeAt(0) || !entity.IsOnInterpolationList)
                    {
                        pastNewest++;
                    }
                    else if (insideShown++ < 8 || delta > worstInside)
                    {
                        worstInside = Math.Max(worstInside, delta);
                        output.WriteLine(
                            $"  inside the history: entity {prop.EntityIndex} tick {tick:0.000} delta {delta:0.000} render {renderTime:0.000} newest {watched.ChangeTimeAt(0):0.000}");
                    }
                }
                if (delta > 0.01)
                {
                    // A run is one door's consecutive disagreeing frames, carried with the worst frame's two answers.
                    Disagreement run = runs.TryGetValue(prop.EntityIndex, out Disagreement? open) && open.LastFrame == frame - 1
                        ? open
                        : new Disagreement(prop.EntityIndex, tick);
                    (run.Last, run.LastFrame) = (tick, frame);
                    if (delta > run.Worst)
                    {
                        (run.Worst, run.At, run.Host, run.Timeline) = (delta, tick, host.Z, prop.Pose.Z);
                    }

                    if (!ReferenceEquals(run, open))
                    {
                        runs[prop.EntityIndex] = run;
                        closed.Add(run);
                    }
                }

                worst = delta > worst.Delta ? (delta, tick, prop.EntityIndex) : worst;
                (float low, float high) = travel.GetValueOrDefault(prop.EntityIndex, (prop.Pose.Z, prop.Pose.Z));
                travel[prop.EntityIndex] = (Math.Min(low, prop.Pose.Z), Math.Max(high, prop.Pose.Z));
            }

            frame++;
        }

        played.Stop();
        double moved = 0d;
        foreach ((float low, float high) in travel.Values)
        {
            moved = Math.Max(moved, high - low);
        }

        output.WriteLine(
            $"{Path.GetFileName(path)}: {compared} door poses over {travel.Count} doors, largest vertical travel {moved:0.0}; " +
            $"{differ} apart by more than a hundredth, worst {worst.Delta:0.000} at tick {worst.Tick:0.00} entity {worst.Entity}; " +
            $"played in {played.Elapsed.TotalSeconds:0.0} s; {otherClass} timeline doors whose slot the player holds as another class (not compared); " +
            $"{pastNewest} of the disagreements past the newest sample or off the interpolation list (extrapolated and held), " +
            $"{insideShown} inside the history (worst {worstInside:0.000})");
        output.WriteLine($"{closed.Count} runs; the worst twelve (entity, ticks, frames' worst: host z, timeline z):");
        foreach (Disagreement run in closed.OrderByDescending(run => run.Worst).Take(12))
        {
            output.WriteLine(
                $"  {run.Entity} {run.First:0.00}-{run.Last:0.00}: {run.Worst:0.000} at {run.At:0.00}, host {run.Host:0.00} timeline {run.Timeline:0.00}");
        }

        System.Diagnostics.Stopwatch rewind = System.Diagnostics.Stopwatch.StartNew();
        playback.AdvanceTo(timeline.LastTick / 2d, jumped: true, ViewGates.Drawn);
        output.WriteLine(
            $"rewind to tick {timeline.LastTick / 2d:0} took {rewind.Elapsed.TotalMilliseconds:0} ms at {snapshotSeconds} s between snapshots");
    }

    /// <summary>One door's consecutive disagreeing frames.</summary>
    private sealed class Disagreement(int entity, double first)
    {
        public int Entity { get; } = entity;

        public double First { get; } = first;

        public double Last { get; set; } = first;

        public int LastFrame { get; set; } = -2;

        public double Worst { get; set; }

        public double At { get; set; }

        public float Host { get; set; }

        public float Timeline { get; set; }
    }
}
