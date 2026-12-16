using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// `FindTransitionSequence` (`animation.cpp:677-761`) over `CStudioHdr`'s node graph (`studio.cpp:1076-1112`,
/// `:1212-1227`), through the client wrapper (`c_baseanimating.cpp:5614-5634`), on hand-built headers (B862).
/// </summary>
public sealed class StudioTransitionsConformanceTests
{
    private const int SequenceIndex = 400;

    /// <summary>A shotgun's reload chain, as `v_shotgun_soldier.mdl` lays it out: idle 1-1, start 1-2, loop 2-2, end 2-1.</summary>
    private static readonly (int Entry, int Exit, int Flags)[] Chain = [(1, 1, 0), (1, 2, 0), (2, 2, 0), (2, 1, 0)];

    [Test]
    public void FindTransitionSequence_FromIdleToTheLoop_IsTheStart()
    {
        // `GetTransition( 1, 2 )` is the table's byte 1, node 2; the sequence from node 1 to node 2 is the start.
        StudioTransitions graph = Graph([Model(Chain, ["idle", "reload"], [1, 2, 1, 2])], isVirtual: false);

        (graph.FindTransitionSequence(0, 2), graph.FindTransitionSequence(2, 0)).ShouldBe((1, 3));
    }

    [Test]
    public void FindTransitionSequence_ASequenceOnNodeZero_IsTheGoal()
    {
        // "bail if we're going to or from a node 0".
        StudioTransitions graph = Graph([Model([(0, 0, 0), (1, 2, 0), (2, 2, 0)], ["idle", "reload"], [1, 2, 1, 2])], isVirtual: false);

        (graph.FindTransitionSequence(0, 2), graph.FindTransitionSequence(2, 0)).ShouldBe((2, 0));
    }

    [Test]
    public void FindTransitionSequence_ABackwardStep_IsMinusOne()
    {
        // No sequence leaves node 1 for node 2, but one marked `nodeflags` runs 2-1, so `*piDir = -1` and the wrapper
        // answers −1.
        StudioTransitions graph = Graph([Model([(1, 1, 0), (2, 1, 1), (2, 2, 0)], ["idle", "reload"], [1, 2, 1, 2])], isVirtual: false);

        graph.FindTransitionSequence(0, 2).ShouldBe(-1);
    }

    [Test]
    public void FindTransitionSequence_AVirtualModel_MapsNodesByNameAndTransitionsToTheGoalsNode()
    {
        // The root names "idle"; the include names "reload" then "idle", so its local 2 is master node 1 and its local 1 is
        // master node 2. GetTransition is `iTo` with a virtual model, and the include's start (local 2-1) is 1-2 in the
        // merged graph. The root's table is ignored: it would say 0, no transition.
        byte[] root = Model([(1, 1, 0)], ["idle"], [0]);
        byte[] include = Model([(2, 1, 0), (1, 1, 0)], ["reload", "idle"], [0, 0, 0, 0]);

        StudioTransitions graph = Graph([root, include], isVirtual: true);

        // Merged: 0 root idle (1-1), 1 include start (1-2), 2 include loop (2-2).
        graph.FindTransitionSequence(0, 2).ShouldBe(1);
    }

    private static StudioTransitions Graph(byte[][] files, bool isVirtual)
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
        [
            .. files.Select((file, group) => (group, (IReadOnlyList<StudioSequence>)
                [.. Enumerable.Range(0, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(188))).Select(local => new StudioSequence(0, 0, Label: $"g{group}s{local}"))])),
        ];

        return StudioTransitions.Read(files, StudioSequenceTable.Merge(groups), isVirtual);
    }

    /// <summary>A header with its sequences' nodes, its node names and its transition table, at the offsets `studio.h` gives.</summary>
    private static byte[] Model((int Entry, int Exit, int Flags)[] sequences, string[] nodes, int[] table)
    {
        int namesAt = SequenceIndex + (sequences.Length * 212);
        int nameIndexAt = namesAt + nodes.Sum(name => name.Length + 1);
        int tableAt = nameIndexAt + (nodes.Length * 4);
        byte[] file = new byte[tableAt + table.Length];
        Span<byte> data = file;

        BinaryPrimitives.WriteInt32LittleEndian(data[188..], sequences.Length);
        BinaryPrimitives.WriteInt32LittleEndian(data[192..], SequenceIndex);
        BinaryPrimitives.WriteInt32LittleEndian(data[248..], nodes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(data[252..], tableAt);
        BinaryPrimitives.WriteInt32LittleEndian(data[256..], nameIndexAt);

        for (int sequence = 0; sequence < sequences.Length; sequence++)
        {
            int at = SequenceIndex + (sequence * 212);
            BinaryPrimitives.WriteInt32LittleEndian(data[(at + 112)..], sequences[sequence].Entry);
            BinaryPrimitives.WriteInt32LittleEndian(data[(at + 116)..], sequences[sequence].Exit);
            BinaryPrimitives.WriteInt32LittleEndian(data[(at + 120)..], sequences[sequence].Flags);
        }

        int name = namesAt;

        for (int node = 0; node < nodes.Length; node++)
        {
            Encoding.ASCII.GetBytes(nodes[node]).CopyTo(data[name..]);
            BinaryPrimitives.WriteInt32LittleEndian(data[(nameIndexAt + (node * 4))..], name);
            name += nodes[node].Length + 1;
        }

        for (int entry = 0; entry < table.Length; entry++)
        {
            file[tableAt + entry] = (byte)table[entry];
        }

        return file;
    }
}
