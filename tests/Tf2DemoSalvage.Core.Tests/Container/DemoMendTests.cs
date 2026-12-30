using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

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

    /// <summary>The header's count of its load data is what the mended file has, as `ReadDemoHeader`'s readers take it.</summary>
    [Test]
    public void OpenRead_AMendedDemo_StatesItsLoadDatasLength()
    {
        byte[] damaged = Bytes(-1);
        int signon = Commands(Recording(Second, 0, "Bob")).FindIndex(static command => command.Type == DemoCommandType.SyncTick);
        BitConverter.TryWriteBytes(damaged.AsSpan(1068), Length(Recording(Second, 0, "Bob"), signon));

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
            File.ReadAllBytes(damaged).ShouldBe(Bytes(-1),"the damaged file is left as it is");
            DemoFile.ReadAllBytes(target, out DemoMend? again).ShouldBe(File.ReadAllBytes(target));
            again.ShouldBeNull("a mended copy needs no mending");

            Should.Throw<IOException>(() => DemoFile.WriteMended(damaged, target));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>What <see cref="DemoStringTables.Read"/> reads is written back to the same bytes.</summary>
    [Test]
    public void Write_ABlockThatWasRead_IsTheSameBytes()
    {
        byte[] block = SyntheticDemo.StringTablesBlock(("instancebaseline", [("12", [1, 2, 3]), ("13", null)]), ("Scenes", [("a.vcd", null)]), ("empty", []));

        DemoStringTables.Write(DemoStringTables.Read(block)).ShouldBe(block);
    }
}
