using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// A merged model's sequence node graph, as `FindTransitionSequence` walks it (`animation.cpp:677-761`, B862).
/// </summary>
/// <remarks>
/// <para>
/// Each merged sequence keeps its `localentrynode`, `localexitnode` and `nodeflags` (`mstudioseqdesc_t` at 112, 116,
/// 120). With a virtual model, a node number maps through its group's `masterNode` (`CStudioHdr::EntryNode`/`ExitNode`,
/// `studio.cpp:1076-1112`). `virtualmodel_t::AppendNodes` builds that map by node name, ignoring case, against the nodes
/// earlier groups added (`studio_virtualmodel.cpp:494-533`).
/// </para>
/// <para>
/// `GetTransition` reads the root's `numlocalnodes`² byte table without a virtual model, and returns `iTo` with one: the
/// virtual table is commented out as "not connected" (`studio.cpp:1212-1227`). A virtual model exists whenever the root declares an
/// `$includemodel` (`studiohdr_t::GetVirtualModel`), even one that cannot be read.
/// </para>
/// </remarks>
public sealed class StudioTransitions
{
    private const int HeaderNodeCountOffset = 248;
    private const int HeaderNodeIndexOffset = 252;
    private const int HeaderNodeNameIndexOffset = 256;
    private const int SequenceEntryNodeOffset = 112;
    private const int SequenceExitNodeOffset = 116;
    private const int SequenceNodeFlagsOffset = 120;

    private readonly int[] _entry;
    private readonly int[] _exit;
    private readonly bool[] _nodeFlags;
    private readonly byte[]? _table;
    private readonly int _nodeCount;

    private StudioTransitions(int[] entry, int[] exit, bool[] nodeFlags, byte[]? table, int nodeCount)
    {
        _entry = entry;
        _exit = exit;
        _nodeFlags = nodeFlags;
        _table = table;
        _nodeCount = nodeCount;
    }

    /// <summary>Reads the graph of a merged model.</summary>
    /// <param name="files">The root model and its readable includes, in group order.</param>
    /// <param name="table">The merged sequence table.</param>
    /// <param name="isVirtual">Whether the root declares an `$includemodel`.</param>
    /// <returns>The graph.</returns>
    public static StudioTransitions Read(IReadOnlyList<byte[]> files, StudioSequenceTable table, bool isVirtual)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(table);

        int[][] masterNode = isVirtual ? MasterNodes(files) : [];
        int[] entry = new int[table.Count];
        int[] exit = new int[table.Count];
        bool[] nodeFlags = new bool[table.Count];

        for (int sequence = 0; sequence < table.Count; sequence++)
        {
            if (table.At(sequence) is not { } where || where.Group >= files.Count ||
                SequenceAt(files[where.Group], where.Local) is not { } at)
            {
                continue;
            }

            ReadOnlySpan<byte> file = files[where.Group];
            entry[sequence] = Map(BinaryPrimitives.ReadInt32LittleEndian(file[(at + SequenceEntryNodeOffset)..]), masterNode, where.Group, isVirtual);
            exit[sequence] = Map(BinaryPrimitives.ReadInt32LittleEndian(file[(at + SequenceExitNodeOffset)..]), masterNode, where.Group, isVirtual);
            nodeFlags[sequence] = BinaryPrimitives.ReadInt32LittleEndian(file[(at + SequenceNodeFlagsOffset)..]) != 0;
        }

        byte[]? transitions = null;
        int nodeCount = 0;

        if (!isVirtual && files.Count > 0 && files[0].Length >= HeaderNodeNameIndexOffset + 4)
        {
            nodeCount = BinaryPrimitives.ReadInt32LittleEndian(files[0].AsSpan(HeaderNodeCountOffset));
            int index = BinaryPrimitives.ReadInt32LittleEndian(files[0].AsSpan(HeaderNodeIndexOffset));
            long size = (long)nodeCount * nodeCount;

            transitions = nodeCount > 0 && index > 0 && index + size <= files[0].Length
                ? files[0].AsSpan(index, (int)size).ToArray()
                : null;
        }

        return new StudioTransitions(entry, exit, nodeFlags, transitions, nodeCount);
    }

    /// <summary>
    /// `C_BaseAnimating::FindTransitionSequence( current, goal, NULL )` (`c_baseanimating.cpp:5614-5634`): the next sequence
    /// on the way from <paramref name="current"/> to <paramref name="goal"/>, or −1 where the step runs backwards.
    /// </summary>
    /// <param name="current">The sequence playing now.</param>
    /// <param name="goal">The sequence wanted.</param>
    /// <returns>The sequence to play next.</returns>
    public int FindTransitionSequence(int current, int goal)
    {
        // `piDir` starts at 1, so the walk leaves through the current sequence's exit node.
        int count = _entry.Length;

        if (count == 0 || current < 0 || current >= count || goal < 0 || goal >= count)
        {
            return goal;
        }

        // "bail if we're going to or from a node 0"
        if (_entry[current] == 0 || _entry[goal] == 0)
        {
            return goal;
        }

        int endNode = _exit[current];

        // "if both sequences are on the same node, just go there"
        if (endNode == _entry[goal])
        {
            return goal;
        }

        int internNode = Transition(endNode, _entry[goal]);

        if (internNode == 0)
        {
            return goal;
        }

        for (int sequence = 0; sequence < count; sequence++)
        {
            if (_entry[sequence] == endNode && _exit[sequence] == internNode)
            {
                return sequence;
            }

            // A backward step sets `*piDir = -1`, which the client wrapper answers with −1.
            if (_nodeFlags[sequence] && _exit[sequence] == endNode && _entry[sequence] == internNode)
            {
                return -1;
            }
        }

        // "two parts of the node graph are not connected": "Go ahead and jump to the goal sequence".
        return goal;
    }

    /// <summary>`CStudioHdr::GetTransition( iFrom, iTo )`.</summary>
    private int Transition(int from, int to)
    {
        if (_table is null)
        {
            // A virtual model's answer; a root with no readable table answers the same way, an out-of-range read the
            // engine would make being no answer this port can give.
            return to;
        }

        int at = ((from - 1) * _nodeCount) + (to - 1);
        return at >= 0 && at < _table.Length ? _table[at] : to;
    }

    private static int Map(int local, int[][] masterNode, int group, bool isVirtual)
    {
        if (!isVirtual || local == 0)
        {
            return local;
        }

        int[] map = group < masterNode.Length ? masterNode[group] : [];
        return local - 1 < map.Length && local >= 1 ? map[local - 1] + 1 : 0;
    }

    /// <summary>Each group's `masterNode`, built as `AppendNodes` builds it, group by group.</summary>
    private static int[][] MasterNodes(IReadOnlyList<byte[]> files)
    {
        List<string> nodes = [];
        int[][] masters = new int[files.Count][];

        for (int group = 0; group < files.Count; group++)
        {
            string[] names = NodeNames(files[group]);
            int check = nodes.Count;
            masters[group] = new int[names.Length];

            for (int node = 0; node < names.Length; node++)
            {
                int found = nodes.FindIndex(0, check, name => string.Equals(name, names[node], StringComparison.OrdinalIgnoreCase));

                if (found < 0)
                {
                    nodes.Add(names[node]);
                    found = nodes.Count - 1;
                }

                masters[group][node] = found;
            }
        }

        return masters;
    }

    private static string[] NodeNames(byte[] file)
    {
        if (file.Length < HeaderNodeNameIndexOffset + 4)
        {
            return [];
        }

        ReadOnlySpan<byte> data = file;
        int count = BinaryPrimitives.ReadInt32LittleEndian(data[HeaderNodeCountOffset..]);
        int index = BinaryPrimitives.ReadInt32LittleEndian(data[HeaderNodeNameIndexOffset..]);

        if (count <= 0 || index <= 0 || index + ((long)count * 4) > file.Length)
        {
            return [];
        }

        string[] names = new string[count];

        for (int node = 0; node < count; node++)
        {
            int name = BinaryPrimitives.ReadInt32LittleEndian(data[(index + (node * 4))..]);
            int end = name >= 0 && name < file.Length ? data[name..].IndexOf((byte)0) : -1;
            names[node] = end >= 0 ? Encoding.ASCII.GetString(data.Slice(name, end)) : string.Empty;
        }

        return names;
    }

    /// <summary>The byte offset of a group's own sequence description, or null outside the file.</summary>
    private static int? SequenceAt(byte[] file, int local)
    {
        if (file.Length < StudioLayout.HeaderSequenceIndexOffset + 4)
        {
            return null;
        }

        int index = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(StudioLayout.HeaderSequenceIndexOffset));
        long at = index + ((long)local * StudioLayout.SequenceStride);

        return local >= 0 && at > 0 && at + SequenceNodeFlagsOffset + 4 <= file.Length ? (int)at : null;
    }
}
