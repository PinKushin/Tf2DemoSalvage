using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which of a model's sequences declare animation events, and what they are (B172).</summary>
/// <remarks>The control for "no footstep fired": if the sequence a player is given carries no 7001, the walk cannot fire one.</remarks>
public sealed class SequenceEventsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "seqevents";

    /// <inheritdoc/>
    public string Summary => "a model's sequences that declare events, or every model's events counted: seqevents [model] [label substring] | all [id]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is null)
        {
            output.WriteLine("The game is not installed.");
            return;
        }

        string model = arguments.Count > 0 ? arguments[0] : "models/player/heavy_animations.mdl";
        string filter = arguments.Count > 1 ? arguments[1] : string.Empty;
        GameContent game = ProbeInstall.Game(output);

        if (model == "all")
        {
            Census(output, game.Archives, int.TryParse(filter, CultureInfo.InvariantCulture, out int id) ? id : null);
            return;
        }

        if (game.Archives.Read(model) is not { } bytes)
        {
            output.WriteLine($"{model}: not found.");
            return;
        }

        WriteModel(output, model, filter, bytes);
    }

    /// <summary>Every client event of every shipped model: its id, its options, and how many models declare it.</summary>
    /// <param name="output">Where to write.</param>
    /// <param name="archives">The game's files.</param>
    /// <param name="only">The one id to list by options, or null for a count of each id.</param>
    private static void Census(TextWriter output, GameArchives archives, int? only)
    {
        Dictionary<string, (int Events, SortedSet<string> Models)> seen = new(StringComparer.Ordinal);

        foreach (string path in archives.Paths()
            .Where(static path => path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (archives.Read(path) is not { Length: > 4 } bytes || !bytes.AsSpan(0, 4).SequenceEqual("IDST"u8))
            {
                continue;
            }

            foreach (StudioEvent fired in StudioSequences.Read(bytes).SelectMany(sequence => sequence.FiredEvents))
            {
                if (only is null || fired.Id == only)
                {
                    string key = only is null ? fired.Id.ToString(CultureInfo.InvariantCulture) : fired.Options;
                    (int Events, SortedSet<string> Models) row = seen.GetValueOrDefault(key, (0, []));
                    row.Models.Add(path);
                    seen[key] = (row.Events + 1, row.Models);
                }
            }
        }

        foreach ((string key, (int Events, SortedSet<string> Models) row) in seen.OrderByDescending(pair => pair.Value.Events))
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"{row.Events,6} events {row.Models.Count,4} models  '{key}'  {row.Models.Min}"));
        }
    }

    private static void WriteModel(TextWriter output, string model, string filter, byte[] bytes)
    {
        IReadOnlyList<StudioSequence> sequences = StudioSequences.Read(bytes);
        int withEvents = 0;

        for (int index = 0; index < sequences.Count; index++)
        {
            StudioSequence sequence = sequences[index];

            if (!sequence.Label.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            IReadOnlyList<StudioEvent> events = sequence.FiredEvents;
            withEvents += events.Count > 0 ? 1 : 0;

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {index,4} {sequence.Label,-32} {sequence.Activity,-28} blend {(sequence.Blend is null ? "no " : "yes")} " +
                $"events {string.Join(' ', events.Select(e => $"{e.Id}@{e.Cycle:0.00}{(e.Options.Length > 0 ? ":" + e.Options : string.Empty)}"))}"));
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{model}: {sequences.Count} sequences, {withEvents} shown with events"));
        output.WriteLine("its own attachments: " + string.Join(' ', StudioAttachment.Read(bytes).Select(attachment => attachment.Name)));
    }
}
