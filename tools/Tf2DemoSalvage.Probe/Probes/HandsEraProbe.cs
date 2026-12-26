using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Which numbering of the first-person hands' animations each demo was recorded with (B380, B1041), and what else in it could say so.
/// </summary>
/// <remarks>
/// After 2013 Valve put <c>r_handposes</c> at the front of every class's hands, so each animation's number is one higher. A weapon taken out begins with
/// its draw, so the first number after a change of weapon tells the two apart. Beside it: how many classes the demo's schema has, and whether its precache names
/// some models. **The control** is a demo of a known date: `20130518_0313_cp_granary_blu_blu` must come back with a scout's 16, the pistol's draw then.
/// <code>
///   hands-era F:/Tf2DemoSalvage-lcor
/// </code>
/// </remarks>
public sealed class HandsEraProbe : IProbe
{
    /// <summary>Ticks played before giving a demo up: two minutes, in which everybody has taken a weapon out.</summary>
    private const int MostTicks = 8000;

    /// <summary>Frames a weapon's first number may take to arrive after its model.</summary>
    private const int Settles = 8;

    private const int MostPlayers = 33;

    /// <inheritdoc/>
    public string Name => "hands-era";

    /// <inheritdoc/>
    public string Summary => "the first animation number of each weapon taken out, and what dates the demo: hands-era <demo or folder> [...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1)
        {
            output.WriteLine(Summary);
            return;
        }

        const int most = 8;
        IEnumerable<string> demos = arguments.SelectMany(named => Directory.Exists(named)
            ? Directory.EnumerateFiles(named, "*.dem", SearchOption.AllDirectories)
            : new[] { DemoCorpus.Find(named, output) }.OfType<string>());

        foreach (string demo in demos)
        {
            try
            {
                byte[] file = File.ReadAllBytes(demo);
                output.WriteLine($"{Path.GetFileName(demo)}\t{Marks(file)}\t{string.Join(' ', Drawn(file, most))}");
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException or InvalidOperationException or NotSupportedException)
            {
                output.WriteLine($"{Path.GetFileName(demo)}\t{failure.GetType().Name}: {failure.Message}");
            }
        }
    }

    /// <summary>What stands in the demo's first messages: its protocol, its classes, its models.</summary>
    private static string Marks(byte[] file)
    {
        int protocol = DemoHeader.Parse(file).NetworkProtocol;
        NetDecodeState state = new() { NetworkProtocol = (ushort)protocol };
        string named = "no model table";

        foreach (DemoCommand command in DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type == DemoCommandType.DataTables)
            {
                DemoSchema schema = SendTableParser.Parse(command.Payload.Span, (ushort)protocol);
                return $"p{protocol}\t{named}\tclasses {schema.ServerClasses.Count}\tproperties {schema.Tables.Sum(static table => table.Properties.Count)}";
            }

            if (command.Type is DemoCommandType.Signon or DemoCommandType.Packet)
            {
                foreach (INetMessage message in NetMessageReader.Read(command.Payload.Span, state).Messages)
                {
                    if (message is CreateStringTableMessage { Name: ModelPrecache.TableName } models)
                    {
                        HashSet<string> precached = models.Entries.Select(static entry => entry.Text).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
                        named = $"models {precached.Count}\tv_scattergun {Has("models/weapons/v_models/v_scattergun_scout.mdl")}\t" +
                            $"c_scattergun {Has("models/weapons/c_models/c_scattergun.mdl")}";

                        int Has(string model) => precached.Contains(model) ? 1 : 0;
                    }
                }
            }
        }

        return $"p{protocol}\t{named}\tno schema";
    }

    /// <summary>Each weapon's first number that is not 0, by hands and item, with its tick and player; then each one's longest held.</summary>
    private static IEnumerable<string> Drawn(byte[] file, int most)
    {
        Dictionary<int, (string Held, int Since)> held = [];
        HashSet<string> told = [];
        Dictionary<string, Dictionary<int, int>> shown = [];
        int frame = 0;

        foreach ((DemoHost host, HostFrame at) in HostTicks.Frames(file, null, new ClientInterp()))
        {
            if (++frame > MostTicks)
            {
                break;
            }

            for (int player = 1; player <= MostPlayers; player++)
            {
                if (host.Viewmodel(player, mainHand: true) is not { } hands)
                {
                    continue;
                }

                string weapon = $"{Path.GetFileNameWithoutExtension(hands.ModelPath)}/{hands.WeaponItem?.ToString(CultureInfo.InvariantCulture) ?? "-"}";

                if (!held.TryGetValue(player, out (string Held, int Since) was) || was.Held != weapon)
                {
                    held[player] = was = (weapon, frame);
                }

                if (was.Since + Settles >= frame && hands.Sequence != 0 && told.Count < most && told.Add(weapon))
                {
                    yield return string.Create(CultureInfo.InvariantCulture, $"{weapon}={hands.Sequence}@{at.Tick}/{player}");
                }

                if (!shown.TryGetValue(weapon, out Dictionary<int, int>? frames))
                {
                    shown[weapon] = frames = [];
                }

                frames[hands.Sequence] = frames.GetValueOrDefault(hands.Sequence) + 1;
            }
        }

        // The number each weapon stands on longest is its idle.
        foreach ((string weapon, Dictionary<int, int> frames) in shown)
        {
            (int number, int count) = frames.MaxBy(static pair => pair.Value);
            yield return $"{weapon}~{number.ToString(CultureInfo.InvariantCulture)}x{count.ToString(CultureInfo.InvariantCulture)}";
        }
    }
}
