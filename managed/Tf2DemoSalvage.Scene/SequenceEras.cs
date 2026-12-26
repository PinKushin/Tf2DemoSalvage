using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The sequence lists older TF2 installs shipped, for the models whose lists differ from today's
/// (B380, D160).
/// </summary>
/// <remarks>
/// **A networked <c>m_nSequence</c> is an index into the model the recording client loaded**, and
/// Valve reordered some models after 2008 — the sticky launcher gained a <c>ref</c> at index 0, so a
/// 2008 demo's <c>draw</c> plays as today's <c>fire</c>. The engine resolves the index against whatever
/// model it has (`studio_virtualmodel.cpp:142`), so the only faithful source is the old list, which is
/// what this carries: labels and activities, never Valve's meshes or animation data (D160).
///
/// **Which era a demo belongs to comes from its network protocol**, by the table's own
/// <c>protocol</c> lines, and where one protocol spans a change, as 24 does from 2013 to today, from a
/// server class its schema has only after it. A demo no line names is read against today's files.
/// </remarks>
public sealed class SequenceEras
{
    /// <summary>What the name of every table under `Data` begins with: one with the protocols, and one for each era too long to stand in it.</summary>
    private const string ResourcePrefix = "Tf2DemoSalvage.Scene.sequence-eras";

    private static readonly Lazy<SequenceEras> ShippedTable = new(LoadShipped);

    private readonly Dictionary<int, (string Era, string? Until)> _eraByProtocol;

    private readonly Dictionary<string, Dictionary<string, IReadOnlyList<EraSequence>>> _models;

    private SequenceEras(
        Dictionary<int, (string Era, string? Until)> eraByProtocol,
        Dictionary<string, Dictionary<string, IReadOnlyList<EraSequence>>> models)
    {
        _eraByProtocol = eraByProtocol;
        _models = models;
    }

    /// <summary>The table this program ships, embedded in the assembly.</summary>
    /// <exception cref="InvalidOperationException">The table is not embedded, which is a build fault.</exception>
    public static SequenceEras Shipped => ShippedTable.Value;

    /// <summary>Reads a table.</summary>
    /// <param name="text">The table's text, in the format `Data/sequence-eras.txt` documents.</param>
    /// <returns>The table.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is null.</exception>
    /// <exception cref="InvalidDataException">A line is malformed, or a model line comes before any era.</exception>
    public static SequenceEras Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Dictionary<int, (string Era, string? Until)> eraByProtocol = [];
        Dictionary<string, Dictionary<string, IReadOnlyList<EraSequence>>> models =
            new(StringComparer.OrdinalIgnoreCase);

        Dictionary<string, IReadOnlyList<EraSequence>>? era = null;
        int number = 0;

        foreach (string raw in text.Split('\n'))
        {
            number++;
            string line = raw.TrimEnd('\r');

            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (words[0] == "protocol")
            {
                // Stryker disable all : a mutant that empties the guard body leaves 'protocol'
                // unassigned below (CS0165), and Safe Mode then drops every mutation in this
                // method — B410.
                if (words is not [_, _, _] and not [_, _, _, "until", _] ||
                    !int.TryParse(words[1], NumberStyles.None, CultureInfo.InvariantCulture, out int protocol))
                {
                    throw new InvalidDataException($"Line {number} is not 'protocol <number> <era> [until <class>]': {line}");
                }

                // Stryker restore all

                eraByProtocol[protocol] = (words[2], words.Length > 3 ? words[4] : null);
                continue;
            }

            if (words[0] == "era")
            {
                if (words.Length != 2)
                {
                    throw new InvalidDataException($"Line {number} is not 'era <name>': {line}");
                }

                if (!models.TryGetValue(words[1], out era))
                {
                    era = new Dictionary<string, IReadOnlyList<EraSequence>>(StringComparer.OrdinalIgnoreCase);
                    models[words[1]] = era;
                }

                continue;
            }

            if (era is null)
            {
                throw new InvalidDataException($"Line {number} names a model before any era: {line}");
            }

            string[] fields = line.Split('\t');
            List<EraSequence> sequences = new(fields.Length - 1);

            for (int field = 1; field < fields.Length; field++)
            {
                int colon = fields[field].IndexOf(':', StringComparison.Ordinal);

                sequences.Add(colon < 0
                    ? new EraSequence(fields[field], string.Empty)
                    : new EraSequence(fields[field][..colon], fields[field][(colon + 1)..]));
            }

            era[Normalise(fields[0])] = sequences;
        }

        return new SequenceEras(eraByProtocol, models);
    }

    /// <summary>The era a demo was recorded in, or null when the table has none for it: today's.</summary>
    /// <param name="networkProtocol">The protocol the demo's header declares.</param>
    /// <param name="serverClasses">The names of its schema's server classes (<c>dem_datatables</c>); none tells nothing, and is read as today's.</param>
    /// <returns>The era's name, or null.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="serverClasses"/> is null.</exception>
    public string? EraFor(int networkProtocol, IReadOnlySet<string> serverClasses)
    {
        ArgumentNullException.ThrowIfNull(serverClasses);

        return _eraByProtocol.TryGetValue(networkProtocol, out (string Era, string? Until) line) &&
            (line.Until is null || (serverClasses.Count > 0 && !serverClasses.Contains(line.Until)))
                ? line.Era
                : null;
    }

    /// <summary>The order each model's animations stood in when a demo was recorded, for whoever loads the model.</summary>
    /// <param name="demo">What the demo carries, its protocol and its server's classes among it.</param>
    /// <returns>A model's old list by its path, null for one that did not differ; null altogether for a demo of today's order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="demo"/> is null.</exception>
    public Func<string, IReadOnlyList<EraSequence>?>? OrderOf(CarriedItems demo)
    {
        ArgumentNullException.ThrowIfNull(demo);

        return EraFor(demo.NetworkProtocol, demo.ServerClasses) is { } era ? path => For(era, path) : null;
    }

    /// <summary>A model's sequence list in an era, or null when it did not differ from today's.</summary>
    /// <param name="era">The era's name.</param>
    /// <param name="modelPath">The model, as the demo or the archives name it.</param>
    /// <returns>The old list, index by index, or null.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<EraSequence>? For(string era, string modelPath)
    {
        ArgumentNullException.ThrowIfNull(era);
        ArgumentNullException.ThrowIfNull(modelPath);

        return _models.TryGetValue(era, out Dictionary<string, IReadOnlyList<EraSequence>>? models) &&
            models.TryGetValue(Normalise(modelPath), out IReadOnlyList<EraSequence>? sequences)
                ? sequences
                : null;
    }

    private static string Normalise(string path) => path.Replace('\\', '/');

    private static SequenceEras LoadShipped()
    {
        StringBuilder text = new();

        foreach (string name in typeof(SequenceEras).Assembly.GetManifestResourceNames().Where(static name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using Stream stream = typeof(SequenceEras).Assembly.GetManifestResourceStream(name)!;
            using StreamReader reader = new(stream);
            text.Append(reader.ReadToEnd()).Append('\n');
        }

        return text.Length > 0
            ? Parse(text.ToString())
            : throw new InvalidOperationException($"No {ResourcePrefix} table is embedded in {typeof(SequenceEras).Assembly.GetName().Name}.");
    }
}
