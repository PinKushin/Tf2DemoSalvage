using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

using static Tf2DemoSalvage.Core.Tests.TwoWriterDemo;

namespace Tf2DemoSalvage.Core.Tests.Container;

/// <summary>
/// A demo two servers wrote into (B1294, D309): the first's bytes up to a multiple of 65,536, the second's from there, whose load data had a few bytes
/// more or less before that place.
/// </summary>
public sealed class DemoMendTests
{
    private static (DemoMend? Mend, byte[] Read) Open(byte[] file)
    {
        string path = Path.GetTempFileName();

        try
        {
            File.WriteAllBytes(path, file);
            return (Mended(path, out byte[] read), read);
        }
        finally
        {
            File.Delete(path);
        }

        static DemoMend? Mended(string path, out byte[] read)
        {
            read = DemoFile.ReadAllBytes(path, out DemoMend? mend);
            return mend;
        }
    }

    private static List<DemoCommand> Commands(byte[] file) => [.. DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes))];

    /// <summary>
    /// The second's load data is 1 byte shorter before the seam, so its bytes stand one place early: one is missing. Or 2 or 400 longer, and that many are there
    /// twice. The commands are then all there, the last ones the second's, and every table but the player list reads as written.
    /// </summary>
    [TestCase(-1)]
    [TestCase(2)]
    [TestCase(400)]
    public void OpenRead_ADemoOfTwoWriters_ReadsWhole(int longer)
    {
        byte[] damaged = Bytes(longer);
        Commands(damaged).Count.ShouldBeLessThan(4, "the control: as it is, it breaks off after its tables");

        (DemoMend? mend, byte[] read) = Open(damaged);

        mend.ShouldNotBeNull().Missing.ShouldBe(-longer);
        List<DemoCommand> commands = Commands(read);
        commands.Select(static command => command.Type).ShouldBe(Commands(Recording(Second, 0, "Bob")).Select(static command => command.Type));

        IReadOnlyList<DemoStringTable> tables = DemoStringTables.Read(commands.Single(static command => command.Type == DemoCommandType.StringTables).Payload.Span);
        tables.Select(static table => table.Name).ShouldBe(["downloadables", RosterBuilder.TableName, "Scenes", "ServerMapCycle"]);
        tables[3].Entries.ShouldHaveSingleItem().Text.ShouldBe(Second);

        Dictionary<int, PlayerInfo> players = [];
        RosterBuilder.Apply(tables[1].Entries, players);
        players.Values.ShouldHaveSingleItem("nobody is given the other match's name; the recorder is the recorder").Name.ShouldBe("SourceTV");

        // One name is cut or run together at the seam, and no more.
        int off = tables[2].Entries.Select(static (entry, scene) => entry.Text == SceneName(scene)).Count(static right => !right);
        off.ShouldBeLessThanOrEqualTo(longer > 0 ? (longer / 26) + 2 : 1);
    }

    /// <summary>
    /// Two recordings that run into one another behind their load data (B1294): the first's packets up to the block's end, then the second's, in order, with the
    /// ticks going on whether the second's own are behind or ahead. The packet both wrote into is left out, the first's player goes, and what the first wrote behind
    /// the second's end does too.
    /// </summary>
    [TestCase(5000)]
    [TestCase(8)]
    public void OpenRead_TwoRecordingsRunTogether_PlaysThemBehindOneAnother(int secondFrom)
    {
        // Of another length than the first's, or the packets of the two would stand at the same places and the file would look whole.
        const string Other = "another server";
        byte[] first = Match("former server", "Alice", packets: 700, first: 4), second = Match(Other, "Bob", packets: 500, secondFrom);
        byte[] damaged = [.. first[..Seam], .. second[Seam..], .. first[second.Length..]];

        (DemoMend? mend, byte[] read) = Open(damaged);

        mend.ShouldNotBeNull().Joins.ShouldBe(1);
        List<DemoCommand> commands = Commands(read);
        List<DemoCommand> packets = [.. commands.Where(static command => command.Type == DemoCommandType.Packet)];
        string[] said = [.. packets.Select(static packet => NetMessageReader.Read(packet.Payload.Span, new NetDecodeState { NetworkProtocol = SyntheticDemo.DefaultProtocol })
            .Messages.OfType<PrintMessage>().Single().Text)];
        int ours = said.Count(static text => text.StartsWith("former", StringComparison.Ordinal));
        ours.ShouldBeGreaterThan(100, "the control: the block's end lies among the packets");

        said[..ours].ShouldBe(Enumerable.Range(0, ours).Select(static packet => Said("former server", packet)));
        int began = said.Length - ours;
        said[ours..].ShouldBe(Enumerable.Range(500 - began, began).Select(static packet => Said(Other, packet)));
        began.ShouldBe(500 - ours - 1, "one packet is of both");
        packets.Select(static packet => packet.Tick).ShouldBe(Enumerable.Range(1, packets.Count).Select(static packet => packet * 4));
        commands[^1].Type.ShouldBe(DemoCommandType.Stop);

        DemoCommand emptied = commands[commands.FindIndex(static command => command.Type == DemoCommandType.Packet) + ours];
        emptied.Type.ShouldBe(DemoCommandType.StringTables);
        Dictionary<int, PlayerInfo> players = [];
        RosterBuilder.Replace(DemoStringTables.Read(emptied.Payload.Span).ShouldHaveSingleItem().Entries, players);
        players.Values.ShouldHaveSingleItem().Name.ShouldBe("SourceTV");

        DemoHeader header = DemoHeader.Parse(read);
        (header.PlaybackTicks, header.PlaybackFrames).ShouldBe((packets.Count * 4, packets.Count));
    }

    /// <summary>A demo of one recording that is only cut, or has a stray end, is nobody's join.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void OpenRead_OneRecordingCutOrWithMoreBehindItsEnd_IsTheFile(bool cut)
    {
        byte[] whole = Match("a server", "Alice", packets: 600, first: 4);
        byte[] file = cut ? whole[..^150] : [.. whole, .. whole[(whole.Length / 2)..]];

        (DemoMend? mend, byte[] read) = Open(file);

        mend.ShouldBeNull();
        read.ShouldBe(file);
    }

    /// <summary>
    /// One recording that is cut close before a block's end, where the head of its last packet would reach over it, or damaged in one place with its own packets on
    /// both sides, or before its first packet: nothing of another is in it, and it ends there.
    /// </summary>
    [Test]
    public void Find_OneRecordingCutAtABlocksEndOrDamaged_IsNull()
    {
        byte[] whole = Match("a server", "Alice", packets: 600, first: 4);

        for (int cut = Seam - 200; cut <= Seam; cut++)
        {
            using MemoryStream file = new(whole[..cut]);
            DemoMend.Find(file).ShouldBeNull(cut.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // The third with fewer than twelve packets between the seam and the damage.
        foreach (int place in (int[])[DemoHeader.SizeBytes + 200, Seam / 2, Seam + 1000, Seam + 5000])
        {
            byte[] damaged = [.. whole[..place], .. Enumerable.Repeat((byte)0xFF, 300), .. whole[(place + 300)..]];
            Commands(damaged).Count.ShouldBeLessThan(Commands(whole).Count, "the control");
            using MemoryStream file = new(damaged);
            DemoMend.Find(file).ShouldBeNull();
        }
    }

    /// <summary>
    /// The second's byte where the first's last packet would end can pass for `dem_stop`: it is told by its tick, and the second goes on. A recording with no player
    /// list has a block of no tables there, which still says that another begins.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void OpenRead_AJoinWithAStopByChanceOrNoPlayerList_IsStillOne(bool stop)
    {
        const string Other = "another server";
        byte[] first = Match("former server", stop ? "Alice" : null, packets: 700, first: 4), second = Match(Other, "Bob", packets: 500, first: 5000);
        byte[] damaged = [.. first[..Seam], .. second[Seam..], .. first[second.Length..]];

        if (stop)
        {
            int end = DemoHeader.SizeBytes;

            foreach (DemoCommand command in Commands(first).TakeWhile(_ => end <= Seam))
            {
                end += 5 + (command.Type == DemoCommandType.SyncTick ? 0 : command.Prologue.Length + 4 + command.Payload.Length);
            }

            damaged[end] = (byte)DemoCommandType.Stop;
        }

        (DemoMend? mend, byte[] read) = Open(damaged);

        mend.ShouldNotBeNull().Joins.ShouldBe(1);
        List<DemoCommand> commands = Commands(read);

        // One is of both; the first has room for one more where it has no list.
        commands.Count(static command => command.Type == DemoCommandType.Packet).ShouldBe(stop ? 499 : 500);
        DemoStringTables.Read(commands.Last(static command => command.Type == DemoCommandType.StringTables).Payload.Span).Count.ShouldBe(stop ? 1 : 0);
    }

    /// <summary>
    /// Lost bytes that had the ends of names in them, some 27 to a name (B1294): as many names are there again, so that every one behind the loss stands at its
    /// number and the tables behind it read.
    /// </summary>
    [TestCase(-3)]
    [TestCase(-26)]
    [TestCase(-30)]
    [TestCase(-120)]
    public void OpenRead_WithTheEndsOfNamesLost_KeepsEveryOtherNameAtItsNumber(int longer)
    {
        (DemoMend? mend, byte[] read) = Open(Bytes(longer));

        mend.ShouldNotBeNull().Missing.ShouldBe(-longer);
        IReadOnlyList<DemoStringTable> tables =
            DemoStringTables.Read(Commands(read).Single(static command => command.Type == DemoCommandType.StringTables).Payload.Span);
        tables[2].Entries.Count.ShouldBe(4000);
        tables[2].Entries.Select(static (entry, scene) => entry.Text == SceneName(scene)).Count(static right => !right).ShouldBeLessThanOrEqualTo((-longer / 27) + 2);
        tables[3].Entries.ShouldHaveSingleItem().Text.ShouldBe(Second);
    }

    /// <summary>
    /// A block goes by between the seam and the break, and a byte put in at its end would fall in a table's count: the seam is the block before it.
    /// </summary>
    [Test]
    public void OpenRead_WithTheSeamABlockEarlier_FindsIt()
    {
        const int Scenes = 4750;
        int end = TablesEnd(Recording(Second, 0, "Bob", Scenes));

        // `ServerMapCycle`'s last 16 bytes are the server's name, its bits and a byte of the count before it.
        int longer = (2 * Seam) + 16 - end;
        longer.ShouldBeGreaterThan(0, "the control: the tables can be made to end just behind the second block");
        byte[] second = Recording(Second, longer, "Bob", Scenes);
        TablesEnd(second).ShouldBe((2 * Seam) + 16);
        byte[] damaged = [.. Recording("former server", longer + 1, "Alice", Scenes)[..Seam], .. second[Seam..]];

        (DemoMend? mend, byte[] read) = Open(damaged);

        mend.ShouldNotBeNull().Missing.ShouldBe(1);
        IReadOnlyList<DemoStringTable> tables =
            DemoStringTables.Read(Commands(read).Single(static command => command.Type == DemoCommandType.StringTables).Payload.Span);
        tables[3].Entries.ShouldHaveSingleItem().Text.ShouldBe(Second);
        tables[2].Entries.Select(static (entry, scene) => entry.Text == SceneName(scene)).Count(static right => !right).ShouldBeLessThanOrEqualTo(1);

        static int TablesEnd(byte[] file) => DemoHeader.SizeBytes + Commands(file)
            .TakeWhile(static command => command.Type is DemoCommandType.Signon or DemoCommandType.StringTables)
            .Take(2)
            .Sum(static command => 5 + command.Prologue.Length + 4 + command.Payload.Length);
    }

    /// <summary>A demo player reopens its file to resume, and each time has the mended commands.</summary>
    [Test]
    public void ReadFile_OfADamagedDemo_GivesTheMendedCommandsEachTime()
    {
        string path = Path.GetTempFileName();

        try
        {
            File.WriteAllBytes(path, Bytes(2));
            int whole = Commands(Recording(Second, 0, "Bob")).Count;
            IEnumerable<DemoCommand> commands = DemoCommandReader.ReadFile(path);

#pragma warning disable CA1851 // Reopening is what is tested.
            commands.Count().ShouldBe(whole);
            commands.Count().ShouldBe(whole);
#pragma warning restore CA1851
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The header's count of its load data is what the mended file has, as `ReadDemoHeader`'s readers take it, whichever of the two servers wrote the header.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void OpenRead_AMendedDemo_StatesItsLoadDatasLength(bool second)
    {
        byte[] damaged = Bytes(400);
        byte[] writer = second ? Recording(Second, 400, "Bob") : Recording("former server", 0, "Alice");
        int signon = Commands(writer).FindIndex(static command => command.Type == DemoCommandType.SyncTick);
        BitConverter.TryWriteBytes(damaged.AsSpan(1068), Length(writer, signon));

        (_, byte[] read) = Open(damaged);

        BitConverter.ToInt32(read, 1068).ShouldBe(Length(read, signon));

        static int Length(byte[] file, int commands)
        {
            int length = 0;

            foreach (DemoCommand command in Commands(file).Take(commands))
            {
                length += 5 + command.Prologue.Length + 4 + command.Payload.Length;
            }

            return length;
        }
    }

    /// <summary>A whole demo, one whose tables are broken with nothing behind them, and one cut inside its load data are read as they are.</summary>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void OpenRead_NothingToMend_IsTheFile(int kind)
    {
        byte[] whole = Recording("a server", 0, "Alice");
        byte[] file = kind switch
        {
            0 => whole,
            1 => [.. whole[..Seam], .. new byte[200_000]],
            _ => whole[..(Seam + 100)],
        };

        (DemoMend? mend, byte[] read) = Open(file);

        mend.ShouldBeNull();
        read.ShouldBe(file);
    }

    /// <summary>The stream is one file to whoever reads it: read in pieces across its two parts, and sought.</summary>
    [Test]
    public void Over_ReadInPiecesAndSought_IsTheSameBytes()
    {
        byte[] damaged = Bytes(2);
        (_, byte[] whole) = Open(damaged);
        using MemoryStream file = new(damaged);
        using Stream mended = DemoMend.Find(file).ShouldNotBeNull().Over(file);
        byte[] pieces = new byte[whole.Length];

        for (int at = 0; at < pieces.Length;)
        {
            at += mended.Read(pieces, at, Math.Min(7919, pieces.Length - at));
        }

        pieces.ShouldBe(whole);
        mended.Length.ShouldBe(whole.Length);
        mended.Seek(-10, SeekOrigin.End);
        byte[] end = new byte[10];
        mended.ReadExactly(end);
        end.ShouldBe(whole[^10..]);
        mended.ReadByte().ShouldBe(-1);

        Should.Throw<IOException>(() => mended.Seek(-1, SeekOrigin.Begin));
        mended.Seek(1, SeekOrigin.Begin);
        mended.ReadByte().ShouldBe(whole[1]);
    }

    /// <summary>A mended copy is a new file; one that is there is not written over, and a whole demo gives none.</summary>
    [Test]
    public void WriteMended_ToANewFile_WritesWhatIsReadAndNeverOver()
    {
        string folder = Directory.CreateTempSubdirectory("mend").FullName;

        try
        {
            string damaged = Path.Combine(folder, "damaged.dem"), whole = Path.Combine(folder, "whole.dem"), target = Path.Combine(folder, "mended.dem");
            File.WriteAllBytes(damaged, Bytes(-1));
            File.WriteAllBytes(whole, Recording("a server", 0, "Alice"));

            DemoFile.WriteMended(whole, target).ShouldBeNull();
            File.Exists(target).ShouldBeFalse();

            DemoFile.WriteMended(damaged, target).ShouldNotBeNull();
            File.ReadAllBytes(target).ShouldBe(DemoFile.ReadAllBytes(damaged, out _));
            File.ReadAllBytes(damaged).ShouldBe(Bytes(-1), "the damaged file is left as it is");
            DemoFile.ReadAllBytes(target, out DemoMend? again).ShouldBe(File.ReadAllBytes(target));
            again.ShouldBeNull("a mended copy needs no mending");

            File.WriteAllText(target, "another file");
            Should.Throw<IOException>(() => DemoFile.WriteMended(damaged, target));
            File.ReadAllText(target).ShouldBe("another file");
            Directory.GetFiles(folder).Length.ShouldBe(3, "no part of a copy is left");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>With nothing dropped a block is its own bytes, a name in no UTF-8 too; with one entry's data dropped it is the block without that data.</summary>
    [Test]
    public void WithoutData_ABlock_IsTheSameBytesButForWhatIsDropped()
    {
        byte[] block = SyntheticDemo.StringTablesBlock(("instancebaseline", [("12", [1, 2, 3]), ("13", [4])]), ("Scenes", [("a.vcd", null)]), ("empty", []));
        byte[] without = SyntheticDemo.StringTablesBlock(("instancebaseline", [("12", [1, 2, 3]), ("13", null)]), ("Scenes", [("a.vcd", null)]), ("empty", []));
        block[5] = without[5] = 0xE9;

        DemoStringTables.WithoutData(block, static (_, _, _) => false).ShouldBe(block);
        DemoStringTables.WithoutData(block, static (_, index, data) => index == 1 && data is [4]).ShouldBe(without);
    }

    /// <summary>Several entries' data go from one block, and a client's own entries behind their bit stay as they are.</summary>
    [Test]
    public void WithoutData_WithClientEntriesAndSeveralDropped_KeepsTheClients()
    {
        DemoStringTables.WithoutData(Block([1, 2], [3]), static (_, _, _) => true).ShouldBe(Block(null, null));

        static byte[] Block(byte[]? first, byte[]? second)
        {
            BitWriter writer = new();
            writer.Write(2, 8);

            foreach (string name in (string[])["one", "two"])
            {
                writer.WriteString(name);
                SyntheticDemo.StringTablesEntries(writer, [("a", first), ("b", second), ("c", null)]);
                writer.WriteBit(true);
                SyntheticDemo.StringTablesEntries(writer, [("client", [7, 8, 9])]);
            }

            return writer.Build();
        }
    }

    /// <summary>Tables that end before their payload does were not read as they were written.</summary>
    [Test]
    public void WithoutData_TablesEndingEarly_IsNull() =>
        DemoStringTables.WithoutData([.. SyntheticDemo.StringTablesBlock(("Scenes", [("a.vcd", null)])), 0], static (_, _, _) => false).ShouldBeNull();
}
