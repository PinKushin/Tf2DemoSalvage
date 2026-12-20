using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The one-shot temp entities a host fired (<see cref="DemoHost.Effects"/>) against the timeline's, feed by feed (D283
/// group G): how many each holds, how many of the same place differ in anything but the tick, and how far the host's
/// stamp sits from the timeline's. It asserts nothing (D38).
/// </summary>
/// <remarks>
/// Paired by list position, the index the presenters key their seeds and caches on, so one entry one side lacks shows as
/// every later pair differing. The control is the count compared: zero pairs is no reading.
/// </remarks>
public sealed class HostEffectsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "host-effects";

    /// <inheritdoc/>
    public string Summary => "the host's fired temp entities against the timeline's, feed by feed: host-effects <demo> [shown, default 2]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("host-effects <demo> [shown]");
            return;
        }

        int shown = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 2;
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(path), game);
        DemoHost? played = null;
        int frames = 0;
        int lastTick = 0;

        foreach ((DemoHost host, TimelineFrame _) in HostTicks.Frames(path, game))
        {
            played = host;
            lastTick = host.PlaybackTick;
            frames++;
        }

        if (played is null)
        {
            output.WriteLine("The host drew no frame.");
            return;
        }

        EffectFeeds hosted = played.Effects;

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)}: {frames} host frames"));
        Compare(output, shown, "dispatches", hosted.Dispatches.All, timeline.Dispatches.All, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "explosions", hosted.Explosions.All, timeline.Explosions.All, one => one.Tick, one => one with { Tick = 0, LocalTeam = null, FrameTick = 0 });

        // The host stamps the local team as each blast fires; the timeline's sound builder asks for the recorder's at its tick.
        int teamed = 0;
        int teamsDiffer = 0;
        foreach (SceneExplosion blast in hosted.Explosions.All)
        {
            int? theirs = timeline.RecorderTeamAt(blast.Tick);
            teamed += blast.LocalTeam is null ? 0 : 1;
            if (blast.LocalTeam != theirs && teamsDiffer++ < shown)
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"    blast at {blast.Tick}: host team {blast.LocalTeam}, timeline recorder team {theirs}"));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  explosion teams: {hosted.Explosions.All.Count} blasts, {teamed} with a team, {teamsDiffer} differ from RecorderTeamAt"));
        Compare(output, shown, "shots", hosted.Shots.All, timeline.Shots.All, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "decals", hosted.Decals.All, timeline.Decals.All, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "blood", hosted.Blood.All, timeline.Blood.All, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "tf particles", hosted.TfParticleEffects.All, timeline.TfParticleEffects.All, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "sparks", hosted.Sparks.All, timeline.Sparks.All, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "muzzle flashes", played.MuzzleFlashes.All, timeline.MuzzleFlashes.All, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "rope impulses", played.RopeImpulses.All, timeline.RopeImpulses.All, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "heal beams", played.HealBeams.All, timeline.HealBeams.All, one => one.Start, one => one with { Start = 0 });
        Compare(output, shown, "healing stops", played.HealBeams.HealingStops, timeline.HealBeams.HealingStops, one => one.Tick, one => one with { Tick = 0 });
        Compare(output, shown, "sounds", played.Sounds, timeline.Sounds, one => one.Tick, one => one with { Tick = 0 });

        // The light styles are a table, not a list: every style's pattern compared at every tenth tick the host played.
        int samples = 0;
        int differ = 0;
        for (int tick = 0; tick <= lastTick; tick += 10)
        {
            for (int style = 0; style < 64; style++)
            {
                samples++;
                if (!string.Equals(played.LightStyles.PatternAt(style, tick), timeline.LightStyles.PatternAt(style, tick), StringComparison.Ordinal) &&
                    differ++ < shown)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"    style {style} at {tick}: host '{played.LightStyles.PatternAt(style, tick)}', tl '{timeline.LightStyles.PatternAt(style, tick)}'"));
                }
            }
        }

        string nonEmpty = played.LightStyles.PatternAt(0, lastTick);
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"  light styles: {samples} samples, {differ} differ; control: style 0 at the end is '{nonEmpty}'"));
    }

    private static void Compare<T>(
        TextWriter output, int shown, string name, IReadOnlyList<T> ours, IReadOnlyList<T> theirs, Func<T, int> tick, Func<T, T> untimed)
        where T : struct
    {
        int pairs = Math.Min(ours.Count, theirs.Count);
        int differ = 0;
        SortedDictionary<int, int> lags = [];

        for (int index = 0; index < pairs; index++)
        {
            int lag = tick(ours[index]) - tick(theirs[index]);
            lags[lag] = lags.GetValueOrDefault(lag) + 1;

            if (!EqualityComparer<T>.Default.Equals(untimed(ours[index]), untimed(theirs[index])) && differ++ < shown)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    [{index}] host {ours[index]}"));
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    [{index}] tl   {theirs[index]}"));
            }
        }

        string lagged = string.Join(", ", lags.Select(pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key}: {pair.Value}")));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {name}: {ours.Count} host, {theirs.Count} timeline; {pairs} pairs, {differ} differ beside the tick; host less timeline tick: {lagged}"));

        for (int index = pairs; index < Math.Max(ours.Count, theirs.Count) && index < pairs + shown; index++)
        {
            output.WriteLine(index < ours.Count
                ? string.Create(CultureInfo.InvariantCulture, $"    only host [{index}] {ours[index]}")
                : string.Create(CultureInfo.InvariantCulture, $"    only timeline [{index}] {theirs[index]}"));
        }
    }
}
