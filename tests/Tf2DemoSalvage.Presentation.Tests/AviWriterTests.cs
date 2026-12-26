using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The movie in one file: OpenDML's AVI, byte by byte, past a piece's end and cut off half way (D300 step 1).</summary>
/// <remarks>
/// <see cref="AviFile"/> reads it back by the format and shares nothing with the writer; `AviWriterReaderTests` has Windows read one.
/// </remarks>
public sealed class AviWriterTests
{
    private string _path = string.Empty;

    [SetUp]
    public void NameAFile() => _path = Path.Combine(Path.GetTempPath(), $"avi-{Guid.NewGuid():N}.avi");

    [TearDown]
    public void RemoveIt() => File.Delete(_path);

    /// <summary>A picture of one value that says which it is, its fourth bytes the ones to drop.</summary>
    private static byte[] Plain(int width, int height, int number) =>
        [.. Enumerable.Range(0, width * height * 4).Select(at => at % 4 == 3 ? (byte)0xEE : (byte)(number + 1))];

    private static short[] Tone(int number) => [(short)number, (short)-number];

    private void Record(int pictures, long piece = AviWriter.PieceBytes, int parts = 64, double rate = 2d, int width = 2, int height = 2)
    {
        using AviWriter movie = new(_path, rate, 4, piece, parts);

        for (int number = 0; number < pictures; number++)
        {
            movie.Picture(width, height, Plain(width, height, number), width * 4);
            movie.Sound(Tone(number));
        }
    }

    /// <remarks>
    /// Two pictures of two by two at two a second, a frame of sound each at a pretended four a second, and room for three parts. Every number
    /// is written out from the format's own tables: `avih`, `strh`, `BITMAPINFOHEADER`, `PCMWAVEFORMAT`, `AVISUPERINDEX`, `AVISTDINDEX`.
    /// </remarks>
    [Test]
    public void Picture_TwoOfTwoByTwo_AreTheseBytes()
    {
        using (AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, 3))
        {
            // Rows of 1,2,3 4,5,6 over 7,8,9 10,11,12, in a stride two pixels wider than the picture.
            byte[] first = [1, 2, 3, 0xEE, 4, 5, 6, 0xEE, 0xDD, 0xDD, 0xDD, 0xDD, 0xDD, 0xDD, 0xDD, 0xDD, 7, 8, 9, 0xEE, 10, 11, 12, 0xEE];
            movie.Picture(2, 2, first, 16);
            movie.Sound([0x0102, 0x0304]);

            // The second's sound comes before it, as it can where another thread draws.
            movie.Sound([0x0506, 0x0708]);
            movie.Picture(2, 2, Plain(2, 2, 0x20), 8);
        }

        // To the first chunk: 12 RIFF, 12 LIST hdrl, 64 avih, 204 and 180 the streams, 268 odml, 12 LIST movi.
        const int Front = 752, Movi = Front - 4;
        using MemoryStream made = new();
        using BinaryWriter file = new(made);
        void Id(string four) => file.Write(Encoding.ASCII.GetBytes(four));
        void Ints(params int[] values) => Array.ForEach(values, file.Write);
        void Shorts(params short[] values) => Array.ForEach(values, file.Write);
        void Index(string id, int bytes, int length, int at)
        {
            Id("indx");
            Ints(24 + 48);
            Shorts(4, 0);
            Ints(1);
            Id(id);
            Ints(0, 0, 0, at, 0, bytes, length);
            file.Write(new byte[32]);
        }

        // Each picture's chunk is 24 bytes and its sound's 12; then ix00 and ix01, 48 each, and idx1, 72.
        const int Ix00 = Front + 72, Ix01 = Ix00 + 48, Idx1 = Ix01 + 48, End = Idx1 + 72;

        Id("RIFF");
        Ints(End - 8);
        Id("AVI ");
        Id("LIST");
        Ints(Front - 32);
        Id("hdrl");
        Id("avih");
        Ints(56, 500000, (16 * 2) + (4 * 4), 0, 0x910, 2, 0, 2, 16, 2, 2, 0, 0, 0, 0);

        Id("LIST");
        Ints(196);
        Id("strl");
        Id("strh");
        Ints(56);
        Id("vids");
        Id("DIB ");
        Ints(0, 0, 0, 1, 2, 0, 2, 16, -1, 0, 0);
        Shorts(2, 2);
        Id("strf");
        Ints(40, 40, 2, 2);
        Shorts(1, 24);
        Ints(0, 16, 0, 0, 0, 0);
        Index("00db", 48, 2, Ix00);

        Id("LIST");
        Ints(172);
        Id("strl");
        Id("strh");
        Ints(56);
        Id("auds");
        Ints(0, 0, 0, 0, 4, 16, 0, 2, 16, -1, 4, 0);
        Shorts(0, 0);
        Id("strf");
        Ints(16);
        Shorts(1, 2);
        Ints(4, 16);
        Shorts(4, 16);
        Index("01wb", 48, 2, Ix01);

        Id("LIST");
        Ints(260);
        Id("odml");
        Id("dmlh");
        Ints(248, 2);
        file.Write(new byte[244]);

        Id("LIST");
        Ints(Idx1 - Movi);
        Id("movi");
        Id("00db");
        Ints(16);

        // The bottom row first, blue first, two bytes to fill each row to eight.
        file.Write([7, 8, 9, 10, 11, 12, 0, 0, 1, 2, 3, 4, 5, 6, 0, 0]);
        Id("01wb");
        Ints(4);
        Shorts(0x0102, 0x0304);
        Id("00db");
        Ints(16);
        file.Write([0x21, 0x21, 0x21, 0x21, 0x21, 0x21, 0, 0, 0x21, 0x21, 0x21, 0x21, 0x21, 0x21, 0, 0]);
        Id("01wb");
        Ints(4);
        Shorts(0x0506, 0x0708);

        Id("ix00");
        Ints(40);
        Shorts(2, 0x0100);
        Ints(2);
        Id("00db");
        Ints(0, 0, 0, Front + 8, 16, Front + 36 + 8, 16);
        Id("ix01");
        Ints(40);
        Shorts(2, 0x0100);
        Ints(2);
        Id("01wb");
        Ints(0, 0, 0, Front + 24 + 8, 4, Front + 60 + 8, 4);

        Id("idx1");
        Ints(64);

        foreach ((string id, int at, int bytes) in ((string, int, int)[])[("00db", 4, 16), ("01wb", 28, 4), ("00db", 40, 16), ("01wb", 64, 4)])
        {
            Id(id);
            Ints(0x10, at, bytes);
        }

        file.Flush();
        made.Length.ShouldBe(End, "the control: this test's own arithmetic");
        File.ReadAllBytes(_path).ShouldBe(made.ToArray());
    }

    /// <remarks>Pieces of 4,000 bytes stand in for the gigabyte: a minute does not fit two, and every picture is still found by the index in front.</remarks>
    [Test]
    public void Picture_PastAPiecesEnd_IsFoundInTheNext()
    {
        Record(pictures: 121, piece: 4000);

        AviFile read = AviFile.Read(File.ReadAllBytes(_path));

        read.Pieces.Count.ShouldBeGreaterThan(2);
        read.Pieces.ShouldAllBe(static bytes => bytes <= 4000);
        read.Pictures.Select(static picture => picture[0]).ShouldBe(Enumerable.Range(1, 121).Select(static number => (byte)number));
        read.Sound.ShouldBe(Enumerable.Range(0, 121).SelectMany(Tone));
        (read.Total, read.InFirstPiece).ShouldBe((121, read.OldIndex.Count(static id => id == "00db")));
        read.InFirstPiece.ShouldBeInRange(1, 120, "an old reader's count is of what it can reach");
    }

    /// <summary>
    /// **Cut anywhere, it holds every whole second before the cut** and says no more than it has. The writer's file is copied while it is
    /// still open, which is what a crash leaves.
    /// </summary>
    /// <param name="pictures">How many, two a second.</param>
    /// <param name="parts">The index's room: at 160 each part here is a second; at 16 they are two past the 8th picture and four past the 24th.</param>
    /// <param name="piece">A piece's bytes: 7000 ends in the middle of the longest of these.</param>
    [TestCase(2, 160, 7000)]
    [TestCase(3, 160, 7000)]
    [TestCase(20, 160, 7000)]
    [TestCase(37, 160, 7000)]
    [TestCase(15, 16, 100000)]
    [TestCase(31, 16, 100000)]
    [TestCase(47, 16, 3000)]
    public void Read_ARecordingThatNeverEnded_HasEveryWholeSecond(int pictures, int parts, int piece)
    {
        byte[] left;

        using (AviWriter movie = new(_path, 2d, 4, piece, parts))
        {
            for (int number = 0; number < pictures; number++)
            {
                movie.Picture(2, 2, Plain(2, 2, number), 8);
                movie.Sound(Tone(number));
            }

            using FileStream open = new(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            left = new byte[open.Length];
            open.ReadExactly(left);
        }

        AviFile read = AviFile.Read(left);

        read.Total.ShouldBeInRange(pictures - 1, pictures);
        read.Pictures.Select(static picture => picture[0]).ShouldBe(Enumerable.Range(1, read.Total).Select(static number => (byte)number));
        read.Sound.Count.ShouldBe(read.Total * 2);
    }

    /// <remarks>Windows refuses a write over bytes another handle has locked, which stands in for a full disk.</remarks>
    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public void Dispose_AfterAWriteThatFailed_CutsBackToTheLastWholeSecond()
    {
        FailAfter(pictures: 5);

        byte[] file = File.ReadAllBytes(_path);
        AviFile read = AviFile.Read(file);
        (read.Total, read.Pictures.Count).ShouldBe((4, 4));
        read.Pieces.Sum().ShouldBe(file.Length, "nothing after what is whole");
    }

    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public void Dispose_AfterAWriteThatFailedInTheFirstSecond_LeavesNoFile()
    {
        FailAfter(pictures: 1);

        File.Exists(_path).ShouldBeFalse("a movie of no pictures would only keep its name");
    }

    [SupportedOSPlatform("windows")]
    private void FailAfter(int pictures)
    {
        using AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, 64);

        for (int number = 0; number < pictures; number++)
        {
            movie.Picture(2, 2, Plain(2, 2, number), 8);
            movie.Sound(Tone(number));
        }

        using (FileStream other = new(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            other.Lock(other.Length, 1 << 20);
            string why = Should.Throw<IOException>(() => movie.Picture(2, 2, Plain(2, 2, 0), 8)).Message;
            other.Unlock(other.Length, 1 << 20);
            Should.Throw<IOException>(() => movie.Sound(Tone(0)), "it takes nothing after a write that failed").Message.ShouldBe(why, "and says why it did");
        }
    }

    /// <remarks>
    /// In the order they are written: the first piece's second size, the count of the pictures' parts, and the count of the sound's, from where
    /// the pictures are readable.
    /// </remarks>
    [TestCase(PicturesSizeAt, 1, false)]
    [TestCase(PicturesSizeAt, 5, true)]
    [TestCase(PictureIndexCount, 1, false)]
    [TestCase(PictureIndexCount, 5, true)]
    [TestCase(SoundIndexCount, 1, true)]
    [TestCase(SoundIndexCount, 5, true)]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public void Dispose_AfterAFailureHalfWayThroughTheFront_LeavesAFileAsLongAsItSaysOrNone(int at, int pictures, bool left)
    {
        using (AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, Parts))
        {
            for (int number = 0; number < pictures; number++)
            {
                movie.Picture(2, 2, Plain(2, 2, number), 8);
                movie.Sound(Tone(number));
            }

            using FileStream other = new(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            other.Lock(at, 4);
            movie.Picture(2, 2, Plain(2, 2, pictures), 8);
            Should.Throw<IOException>(() => movie.Sound(Tone(pictures)));
        }

        File.Exists(_path).ShouldBe(left);

        if (left)
        {
            byte[] file = File.ReadAllBytes(_path);
            AviFile read = AviFile.Read(file);
            read.Pieces.Sum().ShouldBe(file.Length);
            read.Pictures.Count.ShouldBeInRange(pictures - 1, pictures + 1);
        }
    }

    /// <summary>With this many parts, where in front the pictures' format is and the count of their index's entries, the sound's own header, and its count.</summary>
    private const int Parts = 64, PictureFormat = 88 + 12 + 64, PictureIndexCount = PictureFormat + 8 + 40 + 8 + 4, Entries = PictureIndexCount + 20,
        Audio = Entries + (Parts * 16), SoundIndexCount = Audio + 12 + 64 + 8 + 16 + 8 + 4;

    /// <summary>The size of the first piece's list of pictures and sound, the last of the front but its name.</summary>
    private const int PicturesSizeAt = SoundIndexCount + 20 + (Parts * 16) + 12 + 256 + 4;

    /// <remarks>
    /// Everything in front but the counts, the sizes and the first entries, of both streams: a front rewritten whole would write over them each
    /// second, and a power cut in it lose all.
    /// </remarks>
    [Test]
    [Platform("Win")]
    [SupportedOSPlatform("windows")]
    public void Sound_EndingASecond_WritesOverNothingInFrontButItsCounts()
    {
        const int AudioLength = Audio + 12 + 8 + 32;
        using AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, Parts);
        movie.Picture(2, 2, Plain(2, 2, 0), 8);
        using FileStream other = new(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        other.Lock(PictureFormat, PictureIndexCount - PictureFormat);
        other.Lock(8, 40);
        other.Lock(Entries + (8 * 16), AudioLength - Entries - (8 * 16));
        other.Lock(AudioLength + 4, SoundIndexCount - AudioLength - 4);
        other.Lock(SoundIndexCount + 20 + (8 * 16), (Parts - 8) * 16);

        for (int number = 0; number < 9; number++)
        {
            movie.Sound(Tone(number));
            movie.Picture(2, 2, Plain(2, 2, number + 1), 8);
        }

        other.Unlock(8, 40);
        other.Lock(PictureIndexCount, 4);
        Should.Throw<IOException>(() => movie.Sound(Tone(9)), "the control: the count itself is written");
    }

    /// <remarks>Refused before anything is written: the movie takes the next right one, and keeps what it had.</remarks>
    [Test]
    public void Picture_OfAnotherSize_IsRefusedAndCostsNothing()
    {
        using (AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, 64))
        {
            for (int number = 0; number < 5; number++)
            {
                movie.Picture(2, 2, Plain(2, 2, number), 8);
                movie.Sound(Tone(number));
            }

            Should.Throw<IOException>(() => movie.Picture(4, 4, Plain(4, 4, 0), 16)).Message.ShouldContain("4x4");
        }

        AviFile.Read(File.ReadAllBytes(_path)).Pictures.Count.ShouldBe(5);
    }

    [Test]
    public void Dispose_BeforeTheFirstPicture_LeavesNoFile()
    {
        using (AviWriter movie = new(_path, 2d, 4))
        {
            movie.Sound(Tone(0));
            File.Exists(_path).ShouldBeTrue("the control");
        }

        File.Exists(_path).ShouldBeFalse();
    }

    /// <remarks>Another thread draws, so the second's index can be written before its last picture's sound is here.</remarks>
    [Test]
    public void Dispose_WithASoundAfterTheLastIndex_KeepsIt()
    {
        using (AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, 64))
        {
            movie.Picture(2, 2, Plain(2, 2, 0), 8);
            movie.Picture(2, 2, Plain(2, 2, 1), 8);
            movie.Sound(Tone(0));
            movie.Sound(Tone(1));
        }

        AviFile read = AviFile.Read(File.ReadAllBytes(_path));
        (read.Pictures.Count, read.Total).ShouldBe((2, 2));
        read.Sound.ShouldBe([.. Tone(0), .. Tone(1)]);
    }

    /// <remarks>The buffer is a rented one, with whatever was in it last: three pixels are 9 bytes of a row of 12.</remarks>
    [Test]
    public void Picture_InABufferUsedBefore_FillsItsRowsWithZeros()
    {
        byte[] used = ArrayPool<byte>.Shared.Rent(24);
        used.AsSpan().Fill(0xAB);
        ArrayPool<byte>.Shared.Return(used);

        using (AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, 64))
        {
            movie.Picture(3, 2, Plain(3, 2, 0), 12);
        }

        AviFile.Read(File.ReadAllBytes(_path)).Pictures.ShouldHaveSingleItem()
            .ShouldBe([1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0]);
    }

    /// <remarks>The index in front has room for eight parts: the first two of a second, then two each of two, four and eight.</remarks>
    [Test]
    public void Full_AsTheIndexFills_IsTrueWithRoomToEnd()
    {
        int pictures = 0;

        using (AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, 8))
        {
            while (!movie.Full)
            {
                movie.Picture(2, 2, Plain(2, 2, pictures), 8);
                movie.Sound(Tone(pictures++));
            }

            movie.Picture(2, 2, Plain(2, 2, pictures), 8);
            movie.Sound(Tone(pictures++));
        }

        pictures.ShouldBe((2 * (2 + 4 + 8)) + 1);
        AviFile.Read(File.ReadAllBytes(_path)).Pictures.Select(static picture => picture[0])
            .ShouldBe(Enumerable.Range(1, pictures).Select(static number => (byte)number), "each once, though a long part is indexed every second");
    }

    /// <remarks>Its next entry would be over the sound's own header.</remarks>
    [Test]
    public void Sound_PastAFullIndex_IsRefused()
    {
        using AviWriter movie = new(_path, 2d, 4, AviWriter.PieceBytes, 8);

        Should.Throw<IOException>(() =>
        {
            for (int number = 0; number < 200; number++)
            {
                movie.Picture(2, 2, Plain(2, 2, number), 8);
                movie.Sound(Tone(number));
            }
        }).Message.ShouldBe("the movie's index is full");

        using FileStream open = new(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        byte[] header = new byte[4];
        open.Position = Entries + (8 * 16);
        open.ReadExactly(header);
        header.ShouldBe("LIST"u8.ToArray(), "the sound's header is whole");
    }

    /// <remarks>NTSC's rates as people type them are a millionth from the ones an editor knows; one that is near none stays as it is.</remarks>
    [TestCase(60d, 60, 1)]
    [TestCase(59.94d, 60000, 1001)]
    [TestCase(59.94f, 60000, 1001)]
    [TestCase(29.97d, 30000, 1001)]
    [TestCase(23.976d, 24000, 1001)]
    [TestCase(23.98d, 1199, 50)]
    [TestCase(1000d, 1000, 1)]
    [TestCase(0.5d, 1, 2)]
    public void Rate_OfAFrameRate_IsInWholeNumbers(double frameRate, int rate, int scale)
    {
        Record(pictures: 1, rate: frameRate);

        AviFile.Read(File.ReadAllBytes(_path)).Rate.ShouldBe((rate, scale));
    }

    [TestCase(1920, 1080, 6220800)]
    [TestCase(3, 2, 24)]
    public void PictureBytes_OfASize_FillsEachRowToFour(int width, int height, long bytes) => AviWriter.PictureBytes(width, height).ShouldBe(bytes);
}

/// <summary>An AVI as OpenDML's index in front of it finds it: a reader for the tests, by the format alone.</summary>
internal sealed record AviFile(
    IReadOnlyList<byte[]> Pictures, IReadOnlyList<short> Sound, IReadOnlyList<long> Pieces, IReadOnlyList<string> OldIndex, int Total, int InFirstPiece,
    (int Rate, int Scale) Rate)
{
    public static AviFile Read(byte[] file)
    {
        string Id(long at) => Encoding.ASCII.GetString(file, (int)at, 4);
        uint Size(long at) => BitConverter.ToUInt32(file, (int)at);

        List<long> pieces = [];
        List<string> old = [];

        for (long at = 0; at + 12 <= file.Length && Id(at) == "RIFF"; at += Size(at + 4) + 8)
        {
            Id(at + 8).ShouldBe(at == 0 ? "AVI " : "AVIX");
            (at + 8 + Size(at + 4)).ShouldBeLessThanOrEqualTo(file.Length, "a piece says no more than there is");
            pieces.Add(Size(at + 4) + 8);

            if (at > 0)
            {
                (Id(at + 12), Id(at + 20)).ShouldBe(("LIST", "movi"));
                Size(at + 16).ShouldBe(Size(at + 4) - 12, "a later piece is its movi and nothing else");
            }
        }

        List<byte[]> pictures = [];
        List<short> sound = [];
        int total = 0, inFirst = 0;
        (int, int) rate = default;

        // The lists of the first piece, walked; what they do not hold is not looked for.
        void Walk(long at, long end)
        {
            while (at + 8 <= end)
            {
                long body = at + 8;

                switch (Id(at))
                {
                    case "LIST" when Id(body) != "movi":
                        Walk(body + 4, body + Size(at + 4));
                        break;
                    case "avih":
                        inFirst = (int)Size(body + 16);
                        break;
                    case "dmlh":
                        total = (int)Size(body);
                        break;
                    case "strh" when Id(body) == "vids":
                        rate = ((int)Size(body + 24), (int)Size(body + 20));
                        break;
                    case "indx":
                        Follow(body);
                        break;
                    case "idx1":
                        old.AddRange(Enumerable.Range(0, (int)Size(at + 4) / 16).Select(entry => Id(body + (entry * 16))));
                        break;
                    default:
                        break;
                }

                at = body + Size(at + 4) + (Size(at + 4) & 1);
            }
        }

        void Follow(long index)
        {
            for (int part = 0; part < Size(index + 4); part++)
            {
                long at = BitConverter.ToInt64(file, (int)index + 24 + (part * 16));
                Id(at).ShouldBe(Id(index + 8) == "00db" ? "ix00" : "ix01");
                long from = BitConverter.ToInt64(file, (int)at + 20);

                for (int chunk = 0; chunk < Size(at + 12); chunk++)
                {
                    long data = from + Size(at + 32 + (chunk * 8));
                    int bytes = (int)Size(at + 36 + (chunk * 8));
                    Id(data - 8).ShouldBe(Id(index + 8));
                    Size(data - 4).ShouldBe((uint)bytes);
                    byte[] read = file[(int)data..((int)data + bytes)];

                    if (Id(data - 8) == "00db")
                    {
                        pictures.Add(read);
                    }
                    else
                    {
                        sound.AddRange(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(read).ToArray());
                    }
                }
            }
        }

        Walk(12, pieces[0]);

        return new AviFile(pictures, sound, pieces, old, total, inFirst, rate);
    }
}
