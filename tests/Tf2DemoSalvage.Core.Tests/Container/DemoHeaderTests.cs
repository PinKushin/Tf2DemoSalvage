using System;
using System.IO;
using System.Text;
using Tf2DemoSalvage.Core.Container;

namespace Tf2DemoSalvage.Core.Tests.Container;

/// <summary>
/// Tests for the fixed 1072-byte demo header, written before the implementation (D6).
/// Layout is CONFIRMED against three corpus demos - see docs/SPEC.md.
/// </summary>
public sealed class DemoHeaderTests
{
    private const int HeaderBytes = 1072;

    /// <summary>
    /// Builds a header with the documented field offsets. Text fields are fixed-width and
    /// NUL-padded, deliberately with trailing garbage after the NUL so tests prove the reader
    /// truncates at the terminator rather than trusting the rest of the field to be zero.
    /// </summary>
    private static byte[] BuildHeader(
        string stamp = "HL2DEMO",
        int demoProtocol = 3,
        int networkProtocol = 24,
        string server = "serveme.tf (#1055422)",
        string client = "SourceTV Demo",
        string map = "cp_process_final",
        string gameDirectory = "tf",
        float playbackTime = 1814.0249f,
        int ticks = 120935,
        int frames = 120913,
        int signonLength = 850953,
        bool padWithGarbage = true)
    {
        byte[] buffer = new byte[HeaderBytes];
        if (padWithGarbage)
        {
            Array.Fill(buffer, (byte)0xCC);
        }

        void WriteText(int offset, int width, string value)
        {
            Span<byte> field = buffer.AsSpan(offset, width);
            field.Clear();
            // UTF-8, not ASCII. The engine writes these fields as raw bytes from a UTF-8 source,
            // so a helper that can only express ASCII cannot construct the case that matters.
            int written = Encoding.UTF8.GetBytes(value, field);
            if (padWithGarbage && written + 1 < width)
            {
                // Garbage *after* the NUL terminator, which a correct reader must ignore.
                field[(written + 1)..].Fill(0xCC);
            }
        }

        WriteText(0, 8, stamp);
        BitConverter.TryWriteBytes(buffer.AsSpan(8), demoProtocol);
        BitConverter.TryWriteBytes(buffer.AsSpan(12), networkProtocol);
        WriteText(16, 260, server);
        WriteText(276, 260, client);
        WriteText(536, 260, map);
        WriteText(796, 260, gameDirectory);
        BitConverter.TryWriteBytes(buffer.AsSpan(1056), playbackTime);
        BitConverter.TryWriteBytes(buffer.AsSpan(1060), ticks);
        BitConverter.TryWriteBytes(buffer.AsSpan(1064), frames);
        BitConverter.TryWriteBytes(buffer.AsSpan(1068), signonLength);
        return buffer;
    }

    [Test]
    public void Parse_WellFormedHeader_ReadsEveryField()
    {
        DemoHeader header = DemoHeader.Parse(BuildHeader());

        header.DemoProtocol.ShouldBe(3);
        header.NetworkProtocol.ShouldBe(24);
        header.ServerName.ShouldBe("serveme.tf (#1055422)");
        header.ClientName.ShouldBe("SourceTV Demo");
        header.MapName.ShouldBe("cp_process_final");
        header.GameDirectory.ShouldBe("tf");
        header.PlaybackTimeSeconds.ShouldBe(1814.0249f, 0.001f);
        header.PlaybackTicks.ShouldBe(120935);
        header.PlaybackFrames.ShouldBe(120913);
        header.SignonLengthBytes.ShouldBe(850953);
    }

    [Test]
    public void Parse_TextFieldsWithGarbageAfterTerminator_TruncatesAtTheNul()
    {
        // The fixture writes 0xCC after every NUL. A reader that decodes the whole 260 bytes
        // would produce trailing junk; one that stops at the terminator will not.
        DemoHeader header = DemoHeader.Parse(BuildHeader(map: "koth_harvest_final"));

        header.MapName.ShouldBe("koth_harvest_final");
        header.GameDirectory.ShouldBe("tf");
    }

    [Test]
    public void Parse_TextFieldFillingItsEntireWidth_DoesNotOverrun()
    {
        string longMap = new('m', 259);

        DemoHeader header = DemoHeader.Parse(BuildHeader(map: longMap));

        header.MapName.ShouldBe(longMap);
    }

    [Test]
    public void Parse_EmptyTextField_ReturnsEmptyNotTrailingGarbage()
    {
        // A NUL at index 0 means an empty field. Found by a surviving mutant: with the
        // terminator search written as `<= 0`, this returns 260 bytes of padding instead of "".
        DemoHeader header = DemoHeader.Parse(BuildHeader(server: "", gameDirectory: ""));

        header.ServerName.ShouldBe(string.Empty);
        header.GameDirectory.ShouldBe(string.Empty);
    }

    [Test]
    public void Parse_NonAsciiText_SurvivesAsUtf8()
    {
        // Found by running a real demo, not by a mutant. A demo recorded on 2026-08-10 with a
        // 2013 client reported the same player two different ways in one dump:
        //
        //   Client             mia??ker          <- from the header
        //        0       2  miałker              <- from the userinfo string table
        //
        // The table reads UTF-8 and the header read ASCII, and `ł` is two bytes in UTF-8, so it
        // became exactly two question marks. Nothing failed: both fields held a plausible name,
        // and the wrong one only looked wrong next to the right one.
        //
        // The map name is the field that makes this more than cosmetic - community maps carry
        // non-ASCII names, and a corrupted one silently fails to match anything keyed on it.
        DemoHeader header = DemoHeader.Parse(BuildHeader(client: "miałker", map: "cp_köln"));

        header.ClientName.ShouldBe("miałker");
        header.MapName.ShouldBe("cp_köln");
    }

    [Test]
    public void Parse_WrongStamp_ThrowsInvalidData()
    {
        InvalidDataException exception = Should.Throw<InvalidDataException>(
            () => DemoHeader.Parse(BuildHeader(stamp: "NOTADEMO")));

        exception.Message.ShouldContain("HL2DEMO");
    }

    [Test]
    public void Parse_BufferShorterThanTheHeader_ThrowsEndOfStream()
    {
        byte[] truncated = BuildHeader();

        Should.Throw<EndOfStreamException>(() => DemoHeader.Parse(truncated.AsSpan(0, 1071)));
    }

    /// <summary>A Git LFS pointer: what a worktree holds for a demo before <c>git lfs pull</c>.</summary>
    private static readonly byte[] LfsPointer = System.Text.Encoding.ASCII.GetBytes(
        "version https://git-lfs.github.com/spec/v1\n" +
        "oid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\n" +
        "size 12345\n");

    [Test]
    public void Parse_AShortFileWithTheWrongStamp_SaysInvalidHeaderIdBeforeLength()
    {
        // **The stamp is checked before the length, as the engine's CDemoFile::Open does** — its
        // message, read from the shipped engine.dll, is "%s has invalid demo header ID." A 130-byte
        // text file is not a short demo, and "only 130 bytes" hid that it was not a demo at all.
        InvalidDataException exception = Should.Throw<InvalidDataException>(
            () => DemoHeader.Parse(LfsPointer));

        exception.Message.ShouldContain("invalid demo header ID");
        exception.Message.ShouldContain("'version '");
    }

    [Test]
    public void Parse_AnLfsPointer_NamesGitLfs()
    {
        InvalidDataException exception = Should.Throw<InvalidDataException>(
            () => DemoHeader.Parse(LfsPointer));

        exception.Message.ShouldContain("git lfs pull");
    }

    [Test]
    public void Parse_ANonDemoThatIsNotAPointer_DoesNotMentionGitLfs()
    {
        InvalidDataException exception = Should.Throw<InvalidDataException>(
            () => DemoHeader.Parse("NOTADEMO and some more text"u8));

        exception.Message.ShouldNotContain("lfs");
    }

    [Test]
    public void Parse_AnEmptyBuffer_ThrowsEndOfStream()
    {
        Should.Throw<EndOfStreamException>(() => DemoHeader.Parse([]));
    }

    [Test]
    public void Parse_TheRightStampThenTruncated_ThrowsEndOfStream()
    {
        // The control for the stamp-first order: a real demo cut short still reports its length.
        byte[] header = BuildHeader();

        Should.Throw<EndOfStreamException>(() => DemoHeader.Parse(header.AsSpan(0, 500)));
    }

    [Test]
    public void SizeBytes_OfTheHeader_MatchesTheDocumentedLayout()
    {
        DemoHeader.SizeBytes.ShouldBe(1072);
    }
    [TestCase(-1)]
    [TestCase(0)]
    public void Parse_NonPositiveSignonLength_IsAcceptedAndReported(int signonLength)
    {
        // Not rejected: a malformed value is the parser's caller's problem to judge, and a
        // salvage tool should surface what the file claims rather than refuse to open it.
        DemoHeader header = DemoHeader.Parse(BuildHeader(signonLength: signonLength));

        header.SignonLengthBytes.ShouldBe(signonLength);
    }
}
