using System;
using System.Collections.Generic;
using System.IO;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// One animating class on a real demo (D283 step 6, group A): where the demo player draws it and the cycle its host's
/// `FrameAdvance` reached, against the old timeline at the same fractional tick.
/// </summary>
/// <remarks>
/// **The timeline's cycle for a client-side prop is a seed the renderer advances** (`EntityModelSet.Simulate`), so the
/// comparison for one is against that closed form: the seed plus the track's played seconds, extended to the tick, at the
/// sequence's cycle rate, then `FrameAdvance`'s loop or clamp, on the renderer's restamped curtime. The renderer integrates per frame and differs from the closed
/// form only where a rate or sequence changed. A server-animated one compares the interpolated cycles directly.
///
/// **Its controls**: the counts compared, server- and client-side; how many client-side props the host advanced over the
/// run, since a cycle that never moves agrees with a seed that never moves; and the worst disagreement's tick and entity,
/// so it can be looked at. It asserts nothing (D38).
/// </remarks>
public sealed class PlaybackAnimatedPropsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "playback-animated";

    /// <inheritdoc/>
    public string Summary =>
        "where the demo player draws an animating class and its cycle, against the old timeline: playback-animated <demo> [class, default CDynamicProp]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("playback-animated <demo> [class]");
            return;
        }

        string className = arguments.Count > 1 ? arguments[1] : "CDynamicProp";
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
            snapshotSeconds: 5d);

        double phase = 0d;
        List<SceneProp> props = [];
        Dictionary<int, float> firstCycle = [];
        HashSet<int> advanced = [];
        (int Count, int Placed, int Sequence) seen = default;
        (int Count, int Differ, double Worst, double Tick, int Entity) server = default;
        (int Count, int Differ, double Worst, double Tick, int Entity) client = default;
        double worstPlaced = 0d;
        Dictionary<int, (int Count, int Differ, double Worst, string At)> perProp = [];
        Dictionary<int, bool> resets = [];
        int shownResets = 0;

        for (double tick = 1d; tick < timeline.LastTick && !playback.Host.Stopped; tick += 0.3 + (1.9 * phase))
        {
            phase = (phase + 0.6180339887) % 1d;
            playback.AdvanceTo(tick, jumped: false, ViewGates.Drawn);
            timeline.PropsAt(tick, props);
            foreach (SceneProp prop in props)
            {
                if (!string.Equals(prop.ClassName, className, StringComparison.Ordinal) ||
                    playback.Host.Entities?.Get(prop.EntityIndex) is not { } entity ||
                    playback.Host.Table?.TryGet(prop.EntityIndex, out EntityState? state) != true ||
                    !string.Equals(state?.ClassName, className, StringComparison.Ordinal))
                {
                    continue;
                }

                ScenePose host = entity.Placed(prop.Pose);
                ScenePose stated = prop.Pose;

                // When the host's frame-reset bit flips (the packet read) against the tick the timeline stamps the reset at.
                if (resets.TryGetValue(prop.EntityIndex, out bool before) && before != entity.ClientSideFrameReset && shownResets++ < 12)
                {
                    output.WriteLine(
                        $"  reset read: entity {prop.EntityIndex} drawn tick {tick:0.00} server tick {playback.Host.ServerTick} " +
                        $"client tick {playback.Host.ClientTick} curtime {playback.Host.CurTime:0.000} host cycle {host.Cycle:0.0000}; " +
                        $"timeline reset at tick {stated.PlayedAtSeconds / timeline.IntervalPerTick:0.00} clock {stated.ClockStart}");
                }

                resets[prop.EntityIndex] = entity.ClientSideFrameReset;
                seen.Count++;
                double placed = Math.Sqrt(
                    Math.Pow(host.X - stated.X, 2) + Math.Pow(host.Y - stated.Y, 2) + Math.Pow(host.Z - stated.Z, 2));
                seen.Placed += placed > 0.01 ? 1 : 0;
                worstPlaced = Math.Max(worstPlaced, placed);
                seen.Sequence += host.Sequence != stated.Sequence ? 1 : 0;

                ModelFacts? model = facts.FactsOf(prop.ModelPath);
                double expected = stated.Cycle;
                if (prop.ClientSideAnimated)
                {
                    // The renderer's clock for it: `FrameAdvance`'s restamped curtime (`MomentInfo.CycleSeconds`).
                    double seconds = MomentInfo.CycleSeconds(timeline.Clock, stated.AnimationJoinTick, tick, timeline.IntervalPerTick);
                    double played = stated.PlayedSeconds is { } integral
                        ? integral + (Math.Max(0d, seconds - stated.PlayedAtSeconds) * stated.PlaybackRate)
                        : Math.Max(0d, seconds - stated.AnimationStartSeconds) * stated.PlaybackRate;
                    float rate = model?.SequenceCycleRate?.Invoke(stated.Sequence, stated.PoseParameters) ?? 10f;
                    expected = ScenePropTrack.FrameAdvanceCycle(
                        (float)(stated.Cycle + (played * rate)), model?.SequenceLooping?.Invoke(stated.Sequence) ?? false);

                    if (!firstCycle.TryAdd(prop.EntityIndex, host.Cycle) &&
                        BitConverter.SingleToInt32Bits(firstCycle[prop.EntityIndex]) != BitConverter.SingleToInt32Bits(host.Cycle))
                    {
                        advanced.Add(prop.EntityIndex);
                    }
                }

                double delta = Math.Abs(host.Cycle - expected);
                (int Count, int Differ, double Worst, string At) mine = perProp.GetValueOrDefault(prop.EntityIndex, (0, 0, 0d, string.Empty));
                mine.Count++;
                mine.Differ += delta > 0.001 ? 1 : 0;
                if (delta > mine.Worst)
                {
                    mine.Worst = delta;
                    mine.At =
                        $"tick {tick:0.00} host {host.Cycle:0.0000} expected {expected:0.0000} seed {stated.Cycle:0.0000} sequence {stated.Sequence} " +
                        $"rate {model?.SequenceCycleRate?.Invoke(stated.Sequence, stated.PoseParameters):0.000} loops {model?.SequenceLooping?.Invoke(stated.Sequence)} " +
                        $"played {stated.PlayedSeconds:0.000} at {stated.PlayedAtSeconds:0.000} start {stated.AnimationStartSeconds:0.000} clock {stated.ClockStart} " +
                        $"anim time {entity.AnimTime:0.000} curtime {playback.Host.CurTime:0.000} advances {entity.ClientSideAnimation} model {prop.ModelPath}";
                }

                perProp[prop.EntityIndex] = mine;
                ref (int Count, int Differ, double Worst, double Tick, int Entity) bucket = ref prop.ClientSideAnimated ? ref client : ref server;
                bucket.Count++;
                bucket.Differ += delta > 0.001 ? 1 : 0;
                if (delta > bucket.Worst)
                {
                    (bucket.Worst, bucket.Tick, bucket.Entity) = (delta, tick, prop.EntityIndex);
                }
            }
        }

        output.WriteLine(
            $"{Path.GetFileName(path)} {className}: {seen.Count} poses compared; {seen.Placed} placed more than a hundredth apart " +
            $"(worst {worstPlaced:0.000}); {seen.Sequence} on another sequence");
        output.WriteLine(
            $"  server-animated: {server.Count} cycles, {server.Differ} more than a thousandth apart, worst {server.Worst:0.0000} " +
            $"at tick {server.Tick:0.00} entity {server.Entity}");
        output.WriteLine(
            $"  client-animated: {client.Count} cycles over {firstCycle.Count} props, {advanced.Count} of them advanced by the host; " +
            $"{client.Differ} more than a thousandth from the closed form, worst {client.Worst:0.0000} at tick {client.Tick:0.00} entity {client.Entity}");
        foreach ((int index, (int count, int differ, double _, string at)) in perProp)
        {
            output.WriteLine($"  entity {index}: {differ} of {count} apart; worst {at}");
        }
    }
}
