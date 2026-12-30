using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Schema;

/// <summary>What an entity is, where one recording has gone over into another (B1294, D309).</summary>
/// <remarks>
/// **Above Valve**: the engine ends such a demo. The second recording's entities were made in its beginning, which the first wrote over, and an update says neither its
/// entity's class nor anything else to tell it by. What the map makes has the same number in both. What the game makes as it goes, a weapon, a rocket, a dropped
/// medikit, may be another thing under the number.
///
/// **Only the right class reads**: an update's bits are laid out by its class, and a snapshot has to end where it says. So where one does not read, the entities that
/// have not entered since are tried as every other class, and the reading that comes to the end with the fewest of them changed is taken. A wrong one that happens to
/// read is found out by a later snapshot, and looked for again.
/// </remarks>
public sealed partial class EntityDecoder
{
    /// <summary>What taking an entity for another class costs a reading: one the game makes as it goes, and one it does not.</summary>
    private const int MadeInPlay = 1000, NotMadeInPlay = 2000;

    /// <summary>How many updates are read in one search before it is given up.</summary>
    private const int MostTried = 60_000;

    /// <summary>How many snapshots in a row are searched in vain before no more are.</summary>
    private const int MostInVain = 40;

    /// <summary>The entities that entered since the recording changed, whose class is known for certain; null for a demo of one recording.</summary>
    private HashSet<int>? _cameSince;

    /// <summary>The classes of what came after the first snapshot: what the game makes as it goes.</summary>
    private readonly HashSet<int> _madeInPlay = [];

    /// <summary>Those found to be of another class, until their first update is handed out.</summary>
    private readonly HashSet<int> _foundAnew = [];

    private int _inVain;

    /// <summary>How far a reading of a snapshot has come: what follows depends on nothing else.</summary>
    /// <param name="Read">How many entities.</param>
    /// <param name="Bits">How many bits.</param>
    /// <param name="Entity">The last one's number.</param>
    private readonly record struct Place(int Read, int Bits, int Entity);

    /// <summary>
    /// Says that another block of string tables came, as one does where a mended demo goes over from one recording into the other. In a demo of one recording it
    /// comes before there is any entity, and nothing changes.
    /// </summary>
    public void TablesReplaced()
    {
        if (_entityClasses.Count > 0)
        {
            _cameSince = [];
            _inVain = 0;
        }
    }

    /// <summary><see cref="Decode"/> for what plays a demo: behind a join a snapshot that cannot be read is said and has nothing in it, and playback goes on.</summary>
    /// <param name="snapshot">The message.</param>
    /// <returns>The entities it described; none for one that is lost.</returns>
    /// <exception cref="InvalidDataException">The same in a demo of one recording, where nothing explains it.</exception>
    public IReadOnlyList<DecodedEntity> DecodePlayed(PacketEntitiesMessage snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        try
        {
            return Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits);
        }
        catch (InvalidDataException failure) when (_cameSince is not null && snapshot.IsDelta)
        {
            Diagnostics.DecodeLog.Lost("entities", "decoding a snapshot behind a join", failure);
            _removed.Clear();
            _removedClasses.Clear();
            _entityEndBits.Clear();
            _snapshotBaselines.Clear();
            return [];
        }
    }

    private int? PlayerClassId() => _classesById.Values
        .Where(static serverClass => serverClass.ClassName == SchemaClasses.PlayerClass)
        .Select(static serverClass => (int?)serverClass.Id)
        .FirstOrDefault();

    /// <summary>The player class for an entity that never entered and can only be a player; null for any other.</summary>
    /// <remarks>
    /// The slots of players come before everything of the map, so an entity below the first thing that is no player is a player's: one the first recording never had.
    /// </remarks>
    private int? UnmetPlayer(int entityIndex)
    {
        if (_cameSince is null)
        {
            return null;
        }

        int? player = PlayerClassId();
        int first = _entityClasses.Where(entity => entity.Key > 0 && entity.Value != player).Select(static entity => entity.Key).DefaultIfEmpty(0).Min();

        return entityIndex > 0 && entityIndex < first ? player : null;
    }

    /// <summary>Whether a snapshot reads to its end, if need be with other classes, which are then taken.</summary>
    private bool ReadsToItsEnd(ReadOnlySpan<byte> body, PacketEntitiesMessage header, int lengthBits)
    {
        if (Found(body, header, lengthBits, []) is not null)
        {
            return true;
        }

        if (_inVain >= MostInVain)
        {
            return false;
        }

        // Those there are most of first: a snapshot of one small update may read as several. A player is told by his number alone.
        int? player = PlayerClassId();
        Dictionary<int, int> common = _entityClasses.Values.CountBy(static id => id).ToDictionary();
        int[] classes = [.. _classesById.Keys.Where(id => id != player).OrderByDescending(id => common.GetValueOrDefault(id)).ThenBy(static id => id)];

        if (Found(body, header, lengthBits, classes) is not { } taken)
        {
            // Whatever entered in it is not known, and may stand where something is that was.
            _cameSince!.Clear();
            _inVain++;
            return false;
        }

        _inVain = 0;

        foreach ((int entity, int classId) in taken)
        {
            _entityClasses[entity] = classId;
            _occupied.Add(entity);
            _foundAnew.Add(entity);
        }

        return true;
    }

    /// <summary>The cheapest reading of a snapshot that comes to its end: the entities it takes for another class. Null where there is none.</summary>
    private List<(int Entity, int Class)>? Found(ReadOnlySpan<byte> body, PacketEntitiesMessage header, int lengthBits, int[] classes)
    {
        Dictionary<Place, (Place From, int? Taken)> reached = [];
        PriorityQueue<(Place At, Place From, int? Taken), int> next = new();
        next.Enqueue((new Place(0, 0, -1), default, null), 0);
        int tried = 0;

        while (tried < MostTried && next.TryDequeue(out (Place At, Place From, int? Taken) step, out int cost))
        {
            Place at = step.At;

            if (!reached.TryAdd(at, (step.From, step.Taken)))
            {
                continue;
            }

            if (at.Read == header.UpdatedEntries)
            {
                if (!Ends(body, at.Bits, lengthBits))
                {
                    continue;
                }

                List<(int Entity, int Class)> taken = [];

                for (; at.Read > 0; at = reached[at].From)
                {
                    if (reached[at].Taken is { } other)
                    {
                        taken.Add((at.Entity, other));
                    }
                }

                return taken;
            }

            if (UpdateAt(body, at) is not { } update)
            {
                continue;
            }

            (int entity, int bits, int? known, bool isOpen) = update;

            if (known is { } own)
            {
                Go(body, own, null, cost, ref tried);
            }

            for (int rank = 0; isOpen && rank < classes.Length; rank++)
            {
                if (classes[rank] != known)
                {
                    Go(body, classes[rank], classes[rank], cost + rank + (_madeInPlay.Contains(classes[rank]) ? MadeInPlay : NotMadeInPlay), ref tried);
                }
            }

            void Go(ReadOnlySpan<byte> body, int classId, int? takenFor, int price, ref int tried)
            {
                tried++;

                if ((classId == NoProperties ? bits : BehindProperties(body, bits, classId)) is { } behind)
                {
                    next.Enqueue((new Place(at.Read + 1, behind, entity), at, takenFor), price);
                }
            }
        }

        return null;
    }

    /// <summary>Stands for the class of an update that has no properties behind it.</summary>
    private const int NoProperties = -1;

    /// <summary>The entity at a place, where its properties begin, its class where one is known, and whether it may be another; null where none can stand there.</summary>
    private (int Entity, int Bits, int? Class, bool IsOpen)? UpdateAt(ReadOnlySpan<byte> body, Place at)
    {
        try
        {
            BitReader reader = From(body, at.Bits, out int before);
            int entity = at.Entity + (int)UBitVar.Read(ref reader, out _) + 1;

            if (entity is < 0 or >= MaxEntities)
            {
                return null;
            }

            EntityUpdateType type = (EntityUpdateType)reader.ReadUInt32(2);

            if (type == EntityUpdateType.Enter)
            {
                int entering = (int)reader.ReadUInt32(_classBits);
                _ = reader.ReadUInt32(SerialNumberBits);
                return _classesById.ContainsKey(entering) ? (entity, before + reader.BitsRead, entering, false) : null;
            }

            if (type != EntityUpdateType.Delta)
            {
                return (entity, before + reader.BitsRead, NoProperties, false);
            }

            int? known = _entityClasses.TryGetValue(entity, out int had) ? had : UnmetPlayer(entity);
            bool isPlayer = known is { } id && _classesById[id].ClassName == SchemaClasses.PlayerClass;
            return (entity, before + reader.BitsRead, known, !isPlayer && !_cameSince!.Contains(entity));
        }
        catch (EndOfStreamException)
        {
            // What is asked is whether one can.
            return null;
        }
    }

    /// <summary>Where the properties of a class end that begin at a bit; null where they do not read.</summary>
    private int? BehindProperties(ReadOnlySpan<byte> body, int bits, int classId)
    {
        try
        {
            BitReader reader = From(body, bits, out int before);
            _ = ReadProperties(ref reader, classId);
            return before + reader.BitsRead;
        }
        catch (Exception unread) when (unread is InvalidDataException or EndOfStreamException)
        {
            // What is asked is whether they do.
            return null;
        }
    }

    /// <summary>Whether what is behind the last entity is a list of removals and then the end.</summary>
    /// <remarks>As <see cref="ReadRemovals"/> reads them: the sender's room may run out behind a flag. One that is not known may go all the same, having been there before.</remarks>
    private static bool Ends(ReadOnlySpan<byte> body, int bits, int lengthBits)
    {
        if (bits > lengthBits)
        {
            return false;
        }

        BitReader reader = From(body, bits, out int before);

        while (before + reader.BitsRead < lengthBits && reader.ReadBit())
        {
            if (lengthBits - before - reader.BitsRead < RemovedIndexBits)
            {
                return true;
            }

            _ = reader.ReadUInt32(RemovedIndexBits);
        }

        // It is stated in bits and filled up to a byte at most, with nothing.
        int left = lengthBits - before - reader.BitsRead;
        return left < 8 && (left == 0 || reader.ReadUInt32(left) == 0);
    }

    /// <summary>A reader that stands at a bit.</summary>
    private static BitReader From(ReadOnlySpan<byte> body, int bits, out int before)
    {
        before = bits / 8 * 8;
        BitReader reader = new(body[(bits / 8)..]);

        if (bits > before)
        {
            _ = reader.ReadUInt32(bits - before);
        }

        return reader;
    }
}
