using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Every blast's sound as a played frame takes it from the host (D283, <see cref="ExplosionSounds.Between"/>), against the
/// whole-demo list the schedule held before (<see cref="ExplosionSounds.For"/> over the timeline's blasts, each under the
/// recorder's team at its tick).
/// </summary>
/// <remarks>
/// **The control is the schedule's own count**: a demo whose blasts give no sound, or an install with no scripts, makes an
/// equal count of nothing, and the probe exits 1. The production picker is used on both sides (<see cref="ExplosionSounds.Picker"/>);
/// only where the team comes from differs.
/// </remarks>
public sealed class BlastSoundsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "blast-sounds";

    /// <inheritdoc/>
    public string Summary => "each blast's sound taken from the host frame by frame, against the whole-demo list the schedule held: blast-sounds <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game)
        {
            output.WriteLine("usage: blast-sounds <demo>, with TF2 installed");
            return;
        }

        byte[] file = File.ReadAllBytes(arguments[0]);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        SoundScriptCatalog catalog = SoundScriptCatalog.Load(archives.Read);
        Func<SceneExplosion, string> picker = ExplosionSounds.Picker(new ExplosionEffects(archives.Read), game.Weapons.Items);

        IReadOnlyList<SceneSound> scheduled = ExplosionSounds.For(
            [.. timeline.Explosions.All.Select(blast => blast with { LocalTeam = timeline.RecorderTeamAt(blast.Tick) })],
            picker,
            catalog.Entries);

        List<SceneSound> hosted = [];
        int after = int.MinValue;
        int fired = 0;
        int late = 0;

        foreach ((DemoHost host, TimelineFrame _) in HostTicks.Frames(file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp()))
        {
            int tick = host.PlaybackTick;
            IReadOnlyList<SceneExplosion> blasts = host.Effects.Explosions.All;
            hosted.AddRange(ExplosionSounds.Between(blasts, after, tick, picker, catalog.Entries));

            // The blasts this frame fired whose stamp is an earlier tick: the ones a span by the stamp missed.
            for (int index = fired; index < blasts.Count; index++)
            {
                late += blasts[index].Tick < blasts[index].FrameTick ? 1 : 0;
            }

            after = tick;
            fired = blasts.Count;
        }

        int differ = 0;
        for (int index = 0; index < Math.Min(hosted.Count, scheduled.Count); index++)
        {
            if (!hosted[index].Equals(scheduled[index]) && differ++ < 3)
            {
                output.WriteLine($"    {index}: host {hosted[index]}, schedule {scheduled[index]}");
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(arguments[0])}: {hosted.Count} blast sounds from {fired} blasts the host fired; the schedule held " +
            $"{scheduled.Count} from {timeline.Explosions.All.Count}; {differ} differ; {late} fired by a frame after their stamp's tick"));

        // The level load's preload (D283): every script a blast can sound, from the carried items, against the waves the
        // whole-demo list preloaded. A wave the host's blasts play that the preload misses decodes in the frame that plays it.
        CarriedItems carried = ItemLookAhead.Collect(file);
        HashSet<string> preload = new(
            DemoSounds.Waves(
                ExplosionSounds.Scripts(new ExplosionEffects(archives.Read), game.Weapons.Items, carried.Carried.Select(item => item.DefinitionIndex).OfType<int>()),
                catalog.Entries),
            StringComparer.OrdinalIgnoreCase);
        HashSet<string> before = new(scheduled.Select(sound => sound.Name).Concat(DemoSounds.ScriptWaves(scheduled, catalog.Entries)), StringComparer.OrdinalIgnoreCase);
        string[] missed = [.. hosted.Select(sound => sound.Name).Distinct(StringComparer.OrdinalIgnoreCase).Where(name => !preload.Contains(name))];

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"preload: {preload.Count} waves from {carried.Carried.Count()} carried items, against {before.Count} from the whole-demo list; " +
            $"{missed.Length} played waves not preloaded{(missed.Length > 0 ? ": " + string.Join(' ', missed.Take(5)) : string.Empty)}"));

        if (scheduled.Count == 0)
        {
            output.WriteLine("error: control failed: the schedule held no blast sound, so equal counts prove nothing.");
            Environment.ExitCode = 1;
        }
    }
}
