using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Which shipped models give a sequence a transition node — what `FindTransitionSequence` walks (B862).
/// </summary>
/// <remarks>
/// `CBaseCombatWeapon::SetIdealActivity` plays a transition sequence only where `FindTransitionSequence` returns one other
/// than the goal (`basecombatweapon_shared.cpp:2406-2415`), and that returns the goal whenever either sequence's
/// `localentrynode` is 0 (`animation.cpp`, "bail if we're going to or from a node 0"). So whether prediction needs the node
/// graph at all is a fact about the content.
///
/// **The control is `fadeintime`**, read at the offset beside the nodes: studiomdl writes 0.2 unless told otherwise, so
/// a reader at the wrong offset finds no 0.2s and the node count it gives is not believed.
///
/// Offsets are `mstudioseqdesc_t`'s (`studio.h`), counted as `StudioLayout` counts them: 212 bytes a sequence,
/// `fadeintime` at 104, `localentrynode` 112, `localexitnode` 116; `numlocalseq` and `localseqindex` at 188 and 192 of
/// the header.
/// </remarks>
public sealed class SequenceNodeProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "sequence-nodes";

    /// <inheritdoc/>
    public string Summary => "which shipped models give a sequence a transition node (FindTransitionSequence, B862): sequence-nodes [path substring]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is not { } folder)
        {
            output.WriteLine("The game folder could not be found.");
            return;
        }

        string filter = arguments.Count > 0 ? arguments[0] : string.Empty;
        VpkArchive archive = VpkArchive.Open(Path.Combine(folder, "tf2_misc_dir.vpk"));

        int models = 0;
        int sequences = 0;
        int fadeDefault = 0;
        int noded = 0;
        int nodedModels = 0;
        List<string> examples = [];

        // A transition needs two DIFFERENT nodes: the same node on both ends returns the goal ("if both sequences are on
        // the same node, just go there").
        Dictionary<(int Entry, int Exit), int> pairs = [];

        foreach (string path in archive.Paths.Where(entry =>
            entry.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) &&
            entry.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            if (archive.ReadFile(path) is not { } bytes || bytes.Length < 196)
            {
                continue;
            }

            models++;
            ReadOnlySpan<byte> data = bytes;
            int count = BinaryPrimitives.ReadInt32LittleEndian(data[188..]);
            int index = BinaryPrimitives.ReadInt32LittleEndian(data[192..]);
            bool modelNoded = false;

            for (int sequence = 0; sequence < count; sequence++)
            {
                int at = index + (sequence * 212);

                if (at < 0 || at + 120 > data.Length)
                {
                    break;
                }

                sequences++;

                if (Math.Abs(BinaryPrimitives.ReadSingleLittleEndian(data[(at + 104)..]) - 0.2f) < 0.0001f)
                {
                    fadeDefault++;
                }

                int entry = BinaryPrimitives.ReadInt32LittleEndian(data[(at + 112)..]);
                int exit = BinaryPrimitives.ReadInt32LittleEndian(data[(at + 116)..]);

                if (entry != 0 || exit != 0)
                {
                    pairs[(entry, exit)] = pairs.GetValueOrDefault((entry, exit)) + 1;
                    noded++;
                    modelNoded = true;

                    // Node 2 first: the only sequences that can make a transition.
                    if (examples.Count < 24 && (entry > 1 || exit > 1))
                    {
                        examples.Add($"{path} #{sequence} entry {entry} exit {exit}");
                    }
                }
            }

            if (modelNoded)
            {
                nodedModels++;
            }
        }

        output.WriteLine($"{models} models matching '{filter}', {sequences} sequences");
        output.WriteLine($"control: fadeintime 0.2 on {fadeDefault} of {sequences}");
        output.WriteLine($"a node on {noded} sequences in {nodedModels} models");

        output.WriteLine("(entry, exit) pairs: " + string.Join(", ", pairs.Select(pair => $"({pair.Key.Entry}, {pair.Key.Exit}) x{pair.Value}")));

        foreach (string example in examples)
        {
            output.WriteLine($"  {example}");
        }
    }
}
