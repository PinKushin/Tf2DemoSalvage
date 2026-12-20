using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The host's corpse builds (<see cref="SceneRagdoll.BuiltTick"/>, D283), which a decapitation sounds from, against the
/// timeline's corpses, which the schedule sounded it from before: each built host corpse's offset from its packet tick, and
/// the decapitations each side sounds.
/// </summary>
/// <remarks>
/// **The control is every corpse, not only the decapitations**, which a match may hold none of: a host corpse with no
/// timeline twin, or none at all, shows as a count, and a demo with no corpse exits 1. The host's sounds are counted through
/// the production path, <see cref="DecapitationSounds.Between"/> over the whole feed.
/// </remarks>
public sealed class DecapitationSoundsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "decapitation-sounds";

    /// <inheritdoc/>
    public string Summary => "the host's corpse builds and decapitation sounds against the timeline's corpses: decapitation-sounds <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game)
        {
            output.WriteLine("usage: decapitation-sounds <demo>, with TF2 installed");
            return;
        }

        byte[] file = File.ReadAllBytes(arguments[0]);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        SoundScriptCatalog catalog = SoundScriptCatalog.Load(archives.Read);

        IReadOnlyList<SceneRagdoll> hosted = [];
        foreach ((DemoHost host, TimelineFrame _) in HostTicks.Frames(file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp()))
        {
            hosted = host.Corpses.All;
        }

        HashSet<(int, int, int)> timelines = [.. timeline.Corpses.Select(static corpse => (corpse.EntityIndex, corpse.Serial, corpse.FirstTick))];
        SceneRagdoll[] built = [.. hosted.Where(static corpse => corpse.LastTick >= corpse.FirstTick)];
        int[] offsets = [.. built.Where(static corpse => corpse.BuiltTick is not null).Select(static corpse => corpse.BuiltTick!.Value - corpse.FirstTick)];
        int unmatched = hosted.Count(corpse => !timelines.Contains((corpse.EntityIndex, corpse.Serial, corpse.FirstTick)));
        int timelineHeads = timeline.Corpses.Count(static corpse => corpse.LastTick >= corpse.FirstTick && !corpse.Gib && RagdollProps.IsDecapitation(corpse));
        IReadOnlyList<SceneSound> sounds = DecapitationSounds.Between(hosted, int.MinValue, int.MaxValue, catalog.Entries);

        string spread = string.Join(", ", offsets.GroupBy(static offset => offset).OrderBy(static group => group.Key).Select(static group => $"{group.Key}: {group.Count()}"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(arguments[0])}: timeline {timeline.Corpses.Count} corpses, host {hosted.Count} ({built.Length} built, " +
            $"{hosted.Count - built.Length} placeholders); {unmatched} host corpses with no timeline twin; {built.Length - offsets.Length} built with no frame"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"built tick minus packet tick: {spread}"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"decapitations: timeline {timelineHeads}, host sounds {sounds.Count}{(catalog.Entries.ContainsKey(DecapitationSounds.Name) ? string.Empty : " (no script!)")}"));

        if (timeline.Corpses.Count == 0)
        {
            output.WriteLine("error: control failed: the timeline holds no corpse, so matching proves nothing.");
            Environment.ExitCode = 1;
        }
    }
}
