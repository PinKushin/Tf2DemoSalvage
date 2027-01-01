using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>A repair of a damaged demo (D309): one two servers wrote into (B1294), one with a packet that ran full (<see cref="DemoFullPackets"/>, B1404), or one recorded several ticks at a time (<see cref="DemoStamps"/>, B1405).</summary>
/// <remarks>
/// **Two writers, a block of 65,536 bytes at a time.** Each server flushed its own recording to the same name, so up to some
/// multiple of that size the bytes are one's and from there the other's. *Measured* on the i46 LAN's archive, 12 of 113 files, each
/// place within a few hundred bytes of such a multiple.
///
/// **In the load data** the two are nearly the same, and one had a few bytes more or less before that place, so the string tables run
/// over their stated end and every command after them is missed: five files, 1 byte short, 1 short, 26 short, 2 too many and 462 too
/// many, each at 458,752. The commands after the tables are looked for near where they should be, by whether they run on to
/// `dem_synctick` and a packet; how far off they are is how many bytes are missing or too many. The seam is the last multiple of the
/// block before the break from which the tables then read through and end where those commands begin. Bytes that are lost are stood in
/// for; where they held the ends of names, as many ends are put there as make the tables read through.
///
/// **Behind it** (<see cref="DemoJoins"/>) the packets of the one break off and the other's go on.
///
/// **The player list goes** (D309), all but SourceTV: it was the first writer's, and the packets are the second's. Those who join
/// later are named by the updates in the packets; nobody is given another match's name.
///
/// The file itself is never written to.
/// </remarks>
public sealed class DemoMend
{
    /// <summary>What the server writes at a time.</summary>
    internal const int WriteBlock = 1 << 16;

    /// <summary>A payload's length, before it.</summary>
    internal const int LengthBytes = 4;

    /// <summary>The bytes before a packet's payload, which has the most.</summary>
    internal static readonly int LongestHead = HeadBytes(DemoCommandType.Packet);

    /// <summary>How far from their stated end the commands after the tables are looked for.</summary>
    private const int Reach = 4096;

    /// <summary>What of the load data after the tables is read to follow its commands.</summary>
    private const int ReadAhead = 1 << 18;

    /// <summary>More commands than any load data has: a file made of empty ones is not walked to its end.</summary>
    private const int MostCommands = 4096;

    /// <summary>More than any tables take, which are some 320 KB in the files at hand, or than comes before them: a longer one is a stranger's number.</summary>
    private const int MostTables = 1 << 23;

    /// <summary>The header's last field.</summary>
    private const int SignonLengthOffset = DemoHeader.SizeBytes - LengthBytes;

    /// <summary>What stands for a byte that is lost. The tables are a bit stream, so it can fall across two characters of a name.</summary>
    private const byte Lost = (byte)'?';

    private readonly DemoPieces _pieces;

    /// <summary>The player list with SourceTV alone, as a block of its own; one of no tables where there is none to be had.</summary>
    private readonly byte[] _roster;

    private DemoMend(DemoPieces pieces, int missing, int joins, byte[] roster)
    {
        _pieces = pieces;
        _roster = roster.Length > 0 ? roster : [0];
        Missing = missing;
        Joins = joins;
    }

    /// <summary>How many bytes were missing where the writers meet in the load data; below zero, how many were too many; 0 for none.</summary>
    public int Missing { get; }

    /// <summary>How often behind the load data the one's packets break off and the other's go on.</summary>
    public int Joins { get; }

    /// <summary>What was done, for a user.</summary>
    public string Said
    {
        get
        {
            string bytes = Math.Abs(Missing) == 1 ? "1 byte" : $"{Math.Abs(Missing)} bytes";
            List<string> said = [];

            if (Missing > 0)
            {
                said.Add($"{bytes} of its load data lost and stood in for");
            }
            else if (Missing < 0)
            {
                said.Add($"{bytes} too many in its load data left out");
            }

            if (Joins > 0)
            {
                said.Add(Joins == 1 ? "two recordings run into one another in it and are played one behind the other" : $"two recordings run into one another in it {Joins} times and are played one behind the other");
            }

            if (Full > 0)
            {
                said.Add($"{(Full == 1 ? "1 tick" : $"{Full.ToString(CultureInfo.InvariantCulture)} ticks")} of it lost where more was said in a pause than it had room for");
            }

            if (AtOnce > 0)
            {
                said.Add($"it was recorded {AtOnce.ToString(CultureInfo.InvariantCulture)} ticks at a time, which TF2 plays in jerks, and each is in its own place again");
            }

            if (FromLog > 0)
            {
                said.Add($"{Players(FromLog)} named by the server log");
            }

            if (Unknown > 0)
            {
                said.Add($"{Players(Unknown)} there before it began {(FromLog > 0 ? "in no log" : "not named: a server log beside it, of the demo's name, names them")}");
            }

            if (Baselines > 0)
            {
                said.Add($"the starting state of {(Baselines == 1 ? "1 kind of weapon" : $"{Baselines.ToString(CultureInfo.InvariantCulture)} kinds of weapon")} was not in it and was made anew");
            }

            return $"mended: {string.Join("; ", said)}";

            static string Players(int count) => count == 1 ? "1 player" : $"{count.ToString(CultureInfo.InvariantCulture)} players";
        }
    }

    /// <summary>How many packets ran full and lost what was behind (<see cref="DemoFullPackets"/>, B1404).</summary>
    public int Full { get; private init; }

    /// <summary>How many ticks the recorder wrote at once, which are told apart again (<see cref="DemoStamps"/>, B1405); 0 for one that wrote each in its time.</summary>
    public int AtOnce { get; private init; }

    /// <summary>How many players were there before a recording began and are named by nobody.</summary>
    public int Unknown { get; private init; }

    /// <summary>How many weapons' classes had no baseline and have one made (<see cref="Scene.CarriedItems.MadeBaselines"/>, B1320); 0 from <see cref="Find"/>, which does not play a demo.</summary>
    public int Baselines { get; private init; }

    /// <summary>The same repair, or one of nothing else, with baselines made.</summary>
    /// <param name="mend">The repair; null for a demo that needs no other.</param>
    /// <param name="count">How many.</param>
    /// <returns>It.</returns>
    public static DemoMend WithBaselines(DemoMend? mend, int count) =>
        new(mend?._pieces ?? new DemoPieces([], [], []), mend?.Missing ?? 0, mend?.Joins ?? 0, mend?._roster ?? [])
        {
            Unknown = mend?.Unknown ?? 0, FromLog = mend?.FromLog ?? 0, Full = mend?.Full ?? 0, AtOnce = mend?.AtOnce ?? 0, Baselines = count,
        };

    /// <summary>How many of those a server's log names.</summary>
    public int FromLog { get; private init; }

    /// <summary>The same repair with those in its player lists who were there before (B1298).</summary>
    /// <param name="mended">The demo as this reads it.</param>
    /// <param name="log">The server's log.</param>
    /// <returns>It.</returns>
    internal DemoMend Named(Stream mended, DemoRosters.ServerLog log)
    {
        // One recording whose list is its own.
        if (Missing == 0 && Joins == 0)
        {
            return this;
        }

        byte[] head = new byte[DemoHeader.SizeBytes];
        mended.ReadExactly(head);
        IReadOnlyList<DemoRosters.Recording> recordings =
            DemoRosters.RecordingsOf(DemoCommandReader.Read(mended), (ushort)DemoHeader.Parse(head).NetworkProtocol);

        // The first recording's own list stands where only what is behind it was mended. Behind a mended start a block of its own follows the tables.
        bool started = Missing != 0 && recordings[0].There.Count > 0;
        DemoRosters.Recording[] listed = [.. recordings.Skip(Missing != 0 ? 0 : 1)];
        int there = listed.Sum(static recording => recording.There.Count);

        if (there == 0)
        {
            return this;
        }

        DemoPieces pieces = _pieces.With((own, bytes) =>
        {
            if (own > 0)
            {
                int at = DemoCommandReader.CommandHeaderBytes + LengthBytes;
                return own < recordings.Count
                    ? DemoJoins.Tables(DemoRosters.With(bytes[at..], recordings[own], log), BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(1)))
                    : bytes;
            }

            if (!started)
            {
                return bytes;
            }

            byte[] start = [.. bytes, .. DemoJoins.Tables(DemoRosters.With(_roster, recordings[0], log), 0)];
            Span<byte> length = start.AsSpan(SignonLengthOffset, LengthBytes);
            BinaryPrimitives.WriteInt32LittleEndian(length, BinaryPrimitives.ReadInt32LittleEndian(length) + start.Length - bytes.Length);
            return start;
        });

        int known = listed.Sum(recording => recording.There.Values.Count(log.Of(recording).ContainsKey));

        if (known == 0 && log.Players.Count > 0)
        {
            Diagnostics.DecodeLog.Lost("roster", "the server log beside the demo has no five kills in a row with it, so it is taken for another match's and names nobody");
        }

        return new DemoMend(pieces, Missing, Joins, _roster) { FromLog = known, Unknown = there - known };
    }

    /// <summary>Looks for the damage and its repair.</summary>
    /// <param name="file">The demo; its position is not kept.</param>
    /// <returns>The repair; null for a demo that needs none or has none.</returns>
    public static DemoMend? Find(Stream file)
    {
        ArgumentNullException.ThrowIfNull(file);

        long at = DemoHeader.SizeBytes;
        (DemoCommandType Type, long PayloadAt) last = default, tables = default;
        long tablesEnd = 0;

        for (int commands = 0; commands < MostCommands && Command(file, at) is { } step && IsLoadData(step.Type); commands++)
        {
            last = (step.Type, step.PayloadAt);
            at = step.Next;

            if (step.Type == DemoCommandType.StringTables)
            {
                (tables, tablesEnd) = (last, at);
            }
        }

        // Behind whole tables stand more signons, so load data that runs through does not end with them.
        Start? start = null;

        if (last.Type == DemoCommandType.StringTables && Math.Max(last.PayloadAt, at - last.PayloadAt) <= MostTables && FollowingAt(file, at) is { } following)
        {
            start = Seams(at, last.PayloadAt)
                .Select(seam => Splice(file, last.PayloadAt, seam, following.At, (int)(at - following.At), following.SyncTickAt))
                .FirstOrDefault(static spliced => spliced is not null);

            if (start is null)
            {
                return null;
            }

            at = start.Resume;
        }

        byte[] roster = start?.Roster ?? (tables.PayloadAt == 0 || tablesEnd - tables.PayloadAt > MostTables
            ? []
            : RosterOf(BytesAt(file, tables.PayloadAt, (int)(tablesEnd - tables.PayloadAt))));

        if (DemoJoins.After(file, start?.Bytes ?? BytesAt(file, 0, DemoHeader.SizeBytes), start?.Resume ?? DemoHeader.SizeBytes, at, roster) is { } joined)
        {
            return new DemoMend(joined.Pieces, start?.Missing ?? 0, joined.Joins, roster);
        }

        if (start is null)
        {
            (DemoPieces Pieces, int Count)? full = DemoFullPackets.Of(file);
            DemoPieces pieces = full?.Pieces ?? new DemoPieces([new DemoPiece(0, file.Length)], [], []);
            using Stream ended = pieces.Within(file);

            if (DemoStamps.Of(ended) is { } stamped)
            {
                return new DemoMend(pieces.Stamped(stamped.Stamps), missing: 0, joins: 0, roster: []) { Full = full?.Count ?? 0, AtOnce = stamped.AtOnce };
            }

            return full is null ? null : new DemoMend(pieces, missing: 0, joins: 0, roster: []) { Full = full.Value.Count };
        }

        return new DemoMend(new DemoPieces([new DemoPiece(start.Bytes), new DemoPiece(start.Resume, file.Length)], [], []), start.Missing, joins: 0, roster);
    }

    /// <summary>The repaired demo, read through the file.</summary>
    /// <param name="file">The damaged file, seekable; closed with the answer.</param>
    /// <returns>A read-only stream that can be sought.</returns>
    public Stream Over(Stream file) => _pieces.Over(file);

    /// <summary>A command's kind and extent; null where none stands whole.</summary>
    /// <param name="file">The demo.</param>
    /// <param name="at">Where it begins.</param>
    /// <returns>It; its tick is as the file states it.</returns>
    internal static (DemoCommandType Type, int Tick, long PayloadAt, long Next)? Command(Stream file, long at)
    {
        Span<byte> bytes = stackalloc byte[LongestHead];

        file.Seek(at, SeekOrigin.Begin);
        ReadOnlySpan<byte> head = bytes[..file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false)];
        DemoCommandType type = head.Length > 0 ? (DemoCommandType)head[0] : default;

        if (!Enum.IsDefined(type) || head.Length < DemoCommandReader.CommandHeaderBytes)
        {
            return null;
        }

        int tick = BinaryPrimitives.ReadInt32LittleEndian(head[1..]);

        if (type is DemoCommandType.SyncTick or DemoCommandType.Stop)
        {
            return (type, tick, at + DemoCommandReader.CommandHeaderBytes, at + DemoCommandReader.CommandHeaderBytes);
        }

        if (head.Length < HeadBytes(type))
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(head[(HeadBytes(type) - LengthBytes)..]);
        long payload = at + HeadBytes(type);

        return length < 0 || payload + length > file.Length ? null : (type, tick, payload, payload + length);
    }

    /// <summary>Whether a command is of the load data and carries no tick of play.</summary>
    /// <param name="type">Its kind.</param>
    /// <returns>Whether it is.</returns>
    internal static bool IsLoadData(DemoCommandType type) => type is DemoCommandType.Signon or DemoCommandType.DataTables or DemoCommandType.StringTables;

    /// <summary>Bytes of a file.</summary>
    /// <param name="file">The file.</param>
    /// <param name="at">Where they begin.</param>
    /// <param name="count">How many.</param>
    /// <returns>Them; fewer at the file's end.</returns>
    internal static byte[] BytesAt(Stream file, long at, int count)
    {
        byte[] bytes = new byte[count];
        file.Seek(at, SeekOrigin.Begin);
        return bytes[..file.ReadAtLeast(bytes, count, throwOnEndOfStream: false)];
    }

    /// <summary>A demo's start with its tables whole again.</summary>
    /// <param name="Bytes">The file up to the tables' end, as it should be.</param>
    /// <param name="Resume">Where in the file its own bytes go on.</param>
    /// <param name="Missing"><see cref="DemoMend.Missing"/>.</param>
    /// <param name="Roster">The player list with SourceTV alone, as a block of its own; empty for none.</param>
    private sealed record Start(byte[] Bytes, long Resume, int Missing, byte[] Roster);

    /// <summary>The bytes before a command's payload.</summary>
    private static int HeadBytes(DemoCommandType type) =>
        DemoCommandReader.CommandHeaderBytes + DemoCommandReader.PrologueBytes(type) + LengthBytes;

    /// <summary>The multiples of the block between two places, the last one first.</summary>
    private static IEnumerable<long> Seams(long end, long begin)
    {
        for (long seam = end / WriteBlock * WriteBlock; seam > begin; seam -= WriteBlock)
        {
            yield return seam;
        }
    }

    /// <summary>
    /// Where the commands after the tables stand, near <paramref name="stated"/>, and where their `dem_synctick`; null where none do.
    /// </summary>
    private static (long At, long SyncTickAt)? FollowingAt(Stream file, long stated)
    {
        long from = Math.Max(DemoHeader.SizeBytes, stated - Reach);
        byte[] around = BytesAt(file, from, Reach + ReadAhead);
        int middle = (int)(stated - from);

        for (int distance = 1; distance <= Reach; distance++)
        {
            foreach (int at in (ReadOnlySpan<int>)[middle - distance, middle + distance])
            {
                if (SyncTickAfter(around, at) is { } sync)
                {
                    return (from + at, from + sync);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The `dem_synctick` that signon commands from here run on to, one behind the other, with a packet after it; null where they do not.
    /// </summary>
    private static int? SyncTickAfter(byte[] bytes, int from)
    {
        int head = HeadBytes(DemoCommandType.Signon);
        int at = from;

        while (at >= 0 && at + head <= bytes.Length && bytes[at] == (byte)DemoCommandType.Signon)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + head - LengthBytes));

            if (length < 0 || length > bytes.Length - at - head)
            {
                return null;
            }

            at += head + length;
        }

        int packet = at + DemoCommandReader.CommandHeaderBytes;

        return at > from && packet < bytes.Length &&
            bytes[at] == (byte)DemoCommandType.SyncTick && bytes[packet] == (byte)DemoCommandType.Packet
                ? at
                : null;
    }

    /// <summary>
    /// The start of the file with its tables read across the seam; null where they do not read, or end elsewhere than at <paramref name="resume"/>.
    /// </summary>
    private static Start? Splice(
        Stream file, long payloadAt, long seam, long resume, int missing, long syncTickAt)
    {
        long second = seam + Math.Max(0, -missing);

        if (second > resume)
        {
            return null;
        }

        byte[] before = BytesAt(file, payloadAt, (int)(seam - payloadAt)), behind = BytesAt(file, second, (int)(resume - second));

        if (Fillings(before, Math.Max(0, missing)).Select(Read).FirstOrDefault(static read => read is not null) is not { } tables)
        {
            return null;
        }

        byte[] start = [.. BytesAt(file, 0, (int)payloadAt), .. tables];
        BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan((int)payloadAt - LengthBytes), tables.Length);

        // The header's own count of the load data, up to `dem_synctick`. Told anew: which of the two servers wrote the header last is not known.
        BinaryPrimitives.WriteInt32LittleEndian(
            start.AsSpan(SignonLengthOffset), (int)(start.Length + (syncTickAt - resume) - DemoHeader.SizeBytes));

        return new Start(start, resume, missing, RosterOf(tables));

        byte[]? Read(byte[] between)
        {
            try
            {
                return DemoStringTables.WithoutData([.. before, .. between, .. behind], IsPlayer);
            }
            catch (Exception unread) when (unread is EndOfStreamException or InvalidDataException)
            {
                // The bytes that are lost held a count or a length: the tables after it are not to be had (B1294).
                return null;
            }
        }
    }

    /// <summary>What may stand for the bytes that are lost, one after the other, until the tables read through.</summary>
    /// <remarks>
    /// Most of the tables is names, one behind the other: its bytes, a zero, and a bit for whether it has data. A loss inside one name is any letters. A longer one
    /// has the ends of some in it, and how many is not known, but the tables' own counts are: with one too few or too many they do not end where the block does.
    /// *Measured*: of the 26 bytes a granary of the i46 archive lost, one name's end and the next's beginning.
    /// </remarks>
    private static IEnumerable<byte[]> Fillings(byte[] before, int missing)
    {
        if (missing == 0 || DemoStringTables.CutName(before) is not { } name)
        {
            yield return [.. Enumerable.Repeat(Lost, missing)];
            yield break;
        }

        const int Letter = 8, End = Letter + 1;

        // What is left of the letter the loss begins in.
        int begun = (Letter - (((before.Length * Letter) - name) % Letter)) % Letter;

        for (int ends = 0; begun + (ends * End) <= missing * Letter; ends++)
        {
            BitWriter filling = new();
            Ones(filling, begun);

            for (int end = 0; end < ends; end++)
            {
                filling.Write(0, End);
            }

            while (filling.BitCount + Letter <= missing * Letter)
            {
                filling.Write(Lost, Letter);
            }

            // The first bits of a letter whose others are there.
            Ones(filling, (missing * Letter) - filling.BitCount);
            yield return filling.Build();
        }

        static void Ones(BitWriter writer, int count)
        {
            for (int bit = 0; bit < count; bit++)
            {
                writer.WriteBit(true);
            }
        }
    }

    /// <summary>The player list of a block of tables with nobody's data but SourceTV's, as a block of its own; empty where it has none.</summary>
    private static byte[] RosterOf(byte[] tables)
    {
        try
        {
            return DemoStringTables.Read(tables).FirstOrDefault(static table => table.Name == RosterBuilder.TableName) is { } roster
                ? DemoStringTables.WithoutData(DemoStringTables.Alone(roster), IsPlayer) ?? []
                : [];
        }
        catch (Exception unread) when (unread is EndOfStreamException or InvalidDataException)
        {
            // Without it nobody's name is taken away behind a join, which is less than the join is worth.
            return [];
        }
    }

    /// <summary>Whether an entry's data is a player's: all of the player list but SourceTV, which is the recorder itself.</summary>
    private static bool IsPlayer(string table, int index, byte[] data) =>
        table == RosterBuilder.TableName && !(data.Length >= PlayerInfo.RecordBytes && PlayerInfo.Parse(data, index + 1).IsSourceTv);
}
