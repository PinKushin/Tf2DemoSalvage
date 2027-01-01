using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Reading a demo and opening its playback, and which of the two a failure is allowed to cost.
/// </summary>
/// <remarks>
/// **The two failures are deliberately different shapes, and that is the whole of what is worth
/// pinning here.** A demo whose TIMELINE will not build still has a header, a map name and a length
/// worth showing, so that failure is caught and costs the player positions alone. A file that is not
/// a demo has nothing left to show, so it throws and the caller decides what to say.
///
/// This lived in <c>MainForm</c> as a private record and a static <c>Decode</c> (B188, D90), where
/// nothing tested it — it was already form-free, so the only thing keeping it untested was the file
/// it sat in.
///
/// **Built from an AUTHORED demo rather than from the corpus, and that is the stronger instrument
/// of the two.** A corpus test skips when the corpus is absent and takes minutes when it is not, so
/// it kills no mutants — and more importantly a real demo cannot isolate the case that matters here,
/// because every real demo carries a schema. Writing one that deliberately does NOT is what puts the
/// header on one side of the guard and the playback on the other
/// (<c>docs/memory/author-the-specimen-the-corpus-lacks.md</c>).
///
/// <c>DemoWriter</c> is production code, so the specimen costs nothing to keep. An end-to-end
/// assertion over a real demo lives in <c>CorpusDecodedDemoTests</c> as well — it catches what a
/// synthetic one cannot, a roster that decodes to nothing — but the load is carried here.
/// </remarks>
public sealed class DecodedDemoTests
{
    /// <summary>
    /// **The read keeps the install's model facts it was handed**, which the demo player is then made with.
    /// </summary>
    [Test]
    public void Read_WithModelFacts_KeepsThem()
    {
        string path = Temporary(SchemalessDemo("cp_process_final"));
        Tf2DemoSalvage.Content.Assets.StudioModelFacts models = new(_ => null);

        try
        {
            DecodedDemo decoded = DecodedDemo.Read(path, NullLogger.Instance, models: models);

            decoded.Models.ShouldBeSameAs(models);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// **The demo player is made from the pre-read** (D283), which the read keeps with its interpolation bounds.
    /// </summary>
    [Test]
    public void Read_ADemoWithServerInfo_KeepsThePreRead()
    {
        string path = Temporary(SyntheticViews.Demo(9, [SyntheticViews.Packet(5, (1f, 2f, 3f))]));

        try
        {
            DecodedDemo decoded = DecodedDemo.Read(path, NullLogger.Instance);

            decoded.PreRead.ShouldNotBeNull();
            decoded.PreRead.MaxClients.ShouldBe(9);
            decoded.Interpolation.ShouldNotBeNull();
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A player is animated every tick (`player.cpp:5041-5042`), so in a locally recorded demo his face waits one tick; in any other the full amount (B861).</summary>
    [TestCase("localhost:27025", 1)]
    [TestCase("169.254.1.2:27015", 8)]
    public void FaceInterpolation_ByTheHeadersServer_IsOneTickInALocallyRecordedDemo(string server, int ticks)
    {
        byte[] file = SyntheticViews.Demo(9, [SyntheticViews.Packet(5, (1f, 2f, 3f))]);
        Array.Clear(file, 16, 260);
        System.Text.Encoding.ASCII.GetBytes(server).CopyTo(file, 16);
        string path = Temporary(file);

        try
        {
            DecodedDemo decoded = DecodedDemo.Read(path, NullLogger.Instance);

            decoded.FaceInterpolation.ShouldNotBeNull().TicksAt(5).ShouldBe(ticks);
            decoded.Interpolation.ShouldNotBeNull().TicksAt(5).ShouldBe(8, "the control: a tenth of a second and the tick added to it, what every other entity waits");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>A demo that lacks weapons' baselines alone is mended, which is what the viewer says of it and offers a copy by (B1320).</summary>
    [Test]
    public void Read_ADemoThatLacksWeaponsBaselines_IsMended()
    {
        string path = Temporary(LostBaselineDemo.Bytes());

        try
        {
            DecodedDemo.Read(path, NullLogger.Instance).Mended.ShouldBe("mended: the starting state of 2 kinds of weapon was not in it and was made anew");
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <remarks>B380: the host reads a model by the demo's own numbers, so a demo of before Halloween 2013 gets facts of its own; the control is today's.</remarks>
    [TestCase("CTFPlayer", false)]
    [TestCase("CTFSpellBook", true)]
    public void Read_ADemosServerClasses_SayWhetherItsModelsAreInTodaysOrder(string serverClass, bool today)
    {
        Core.Schema.DemoSchema schema = new([new("DT_Any", NeedsDecoder: true, [])], [new(0, serverClass, "DT_Any")]);
        string path = Temporary(Demo("cp_process_final", [SyntheticDemo.DataTables(schema)]));
        Tf2DemoSalvage.Content.Assets.StudioModelFacts models = new(_ => null);

        try
        {
            ReferenceEquals(DecodedDemo.Read(path, NullLogger.Instance, models: models).Models, models).ShouldBe(today);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// A file with a byte in it that is no command plays up to it and says so (B1293): 2000 ticks at 0.015 are 30 seconds. The control is the same demo
    /// whole though its header states more, one whose header states no length, one that breaks off a second short of its end, and one damaged at its start.
    /// </summary>
    [TestCase(false, 4000, 2000, null)]
    [TestCase(true, 0, 2000, null)]
    [TestCase(true, 2066, 2000, null)]
    [TestCase(true, 4000, 2000, "this file is damaged: it plays for 00:00:30 and ends")]
    [TestCase(true, 4000, 0, "this file is damaged: nothing of it plays")]
    public void Damage_OfAFileDamagedHalfway_SaysHowLongItPlays(bool damaged, int stated, int at, string? said)
    {
        const int TicksAt = 1060;
        byte[] whole = SyntheticViews.Demo(9, [SyntheticViews.Packet(0, (1f, 2f, 3f)), SyntheticViews.Packet(at, (1f, 2f, 3f))]);
        byte[] file = [.. whole, .. damaged ? [0x63, 1, 2, 3, 4] : Array.Empty<byte>(), .. new byte[] { 7, 0, 0, 0 }];
        BitConverter.TryWriteBytes(file.AsSpan(TicksAt), stated);
        string path = Temporary(file);

        try
        {
            DecodedDemo.Read(path, NullLogger.Instance).Damage.ShouldBe(said);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Read_OnADemoWithNoSchema_KeepsTheHeaderAndThePreRead()
    {
        // **A schemaless demo is not a failed one**: a recording with no entities in it is read like any other.
        string path = Temporary(SchemalessDemo("cp_process_final"));

        try
        {
            DecodedDemo decoded = DecodedDemo.Read(path, NullLogger.Instance);

            decoded.Demo.MapName.ShouldBe("cp_process_final");
            decoded.PreRead.ShouldNotBeNull();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Read_OnADemoWhoseSchemaIsCorrupt_KeepsTheHeaderAndAnswersNoPreRead()
    {
        // **The pair the guard exists for, and no real demo can express it.** A file whose schema
        // will not parse still has a header, a map name and a length worth showing, so the pre-read
        // failing must cost the playback and NOTHING else. Asserting only that the pre-read
        // is null would pass against a decode that returned nothing at all, which is why both halves
        // are measured in one test.
        //
        // **This does NOT bless throwing as a decode path, and the distinction matters.** The
        // owner's rule: "build should basically never throw any exceptions, we just read bytes, turn
        // them into quake script, and compile that script back to a byte identical demo". Decoding a
        // real demo must be total — a throw on one is our defect, not an expected outcome
        // (`docs/memory/decode-must-be-total.md`). The input here is eight bytes of deliberate
        // garbage that no demo TF2 wrote contains, so what is pinned is the BACKSTOP: when something
        // does escape, the header survives it. A guard that should never fire still has to work.
        string path = Temporary(CorruptSchemaDemo("cp_process_final"));

        try
        {
            DecodedDemo decoded = DecodedDemo.Read(path, NullLogger.Instance);

            decoded.Demo.MapName.ShouldBe("cp_process_final");
            decoded.PreRead.ShouldBeNull();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Read_OnADemoWhoseSchemaIsCorrupt_ReportsTheHeaderAndWarnsAboutThePreRead()
    {
        // **The two are logged at different levels because they are different events.** The header
        // is what opened and belongs in a release run; the pre-read failing is a defect in the file
        // and is a warning. A decode that reported neither would look identical from the outside to
        // one that worked.
        string path = Temporary(CorruptSchemaDemo("koth_viaduct"));
        RecordingLogger log = new();

        try
        {
            DecodedDemo.Read(path, log);
        }
        finally
        {
            File.Delete(path);
        }

        log.Lines
            .Where(line => line.Message.Contains("koth_viaduct", StringComparison.Ordinal))
            .Select(line => line.Level)
            .ShouldAllBe(level => level == LogLevel.Information);

        log.Lines
            .Where(line => line.Message.Contains("pre-reading the demo", StringComparison.Ordinal))
            .Select(line => line.Level)
            .ShouldContain(LogLevel.Warning);
    }

    [Test]
    public void Read_WithBytesThatAreNotADemo_Throws()
    {
        // **Throws rather than answering an empty demo**, which is the distinction that matters: a
        // caller cannot tell an empty demo from a short one, and the viewer would open a file that
        // is not a demo and show nothing while reporting success.
        string path = Temporary(new byte[64]);

        try
        {
            Should.Throw<Exception>(() => DecodedDemo.Read(path, NullLogger.Instance));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public void Read_WithAMissingFile_Throws()
    {
        // The ordinary case behind "the playlist points at a file that has been moved".
        Should.Throw<Exception>(() =>
            DecodedDemo.Read(
                Path.Combine(Path.GetTempPath(), "no-such-demo-4f8c1e.dem"), NullLogger.Instance));
    }

    [Test]
    public void Read_WithNoLogger_Refuses()
    {
        // Everything this method finds is reported rather than returned, so a null sink is a caller
        // mistake rather than a quiet mode.
        Should.Throw<ArgumentNullException>(() => DecodedDemo.Read("anything.dem", demo: null!));
    }

    [Test]
    public void Read_WithNoPath_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => DecodedDemo.Read(null!, NullLogger.Instance));
    }

    [Test]
    public void Read_OnADemoOfTwentyPackets_LogsTheHalfNamingTheDemo()
    {
        // B613. The read reports two halves, the pre-read and the items worn, and a log line for a report short of the end.
        string path = Temporary(TwentyPacketDemo());
        RecordingLogger log = new();

        try
        {
            DecodedDemo.Read(path, log);
        }
        finally
        {
            File.Delete(path);
        }

        string name = Path.GetFileName(path);

        log.Lines
            .Select(line => line.Message)
            .Where(message => message.StartsWith(DecodeProgressLog.Stage, StringComparison.Ordinal))
            .Select(message => message.Split(" after ")[0])
            .ShouldBe([$"{DecodeProgressLog.Stage} {name}: 50%"]);
    }

    [Test]
    public void Read_OnADemoOfTwentyPackets_HandsEveryFractionOnToTheCaller()
    {
        // The overlay's bar is fed from the same report the log is; logging must not swallow it.
        string path = Temporary(TwentyPacketDemo());
        List<double> fractions = [];

        try
        {
            DecodedDemo.Read(path, NullLogger.Instance, fractions.Add);
        }
        finally
        {
            File.Delete(path);
        }

        fractions.ShouldBe([0.5d, 1d]);
    }

    [Test]
    public void Read_WithALogSinkThatThrows_StillReadsTheDemoAndHandsEveryFractionOn()
    {
        // A file sink's IOException out of a progress line would reach the read's own IOException catch and drop the
        // demo; a progress line is worth nothing next to the decode it describes.
        string path = Temporary(TwentyPacketDemo());
        List<double> fractions = [];
        DecodedDemo read;

        try
        {
            read = DecodedDemo.Read(path, new ThrowingProgressLogger(), fractions.Add);
        }
        finally
        {
            File.Delete(path);
        }

        read.PreRead.ShouldNotBeNull();
        fractions.Count.ShouldBe(2);
    }

    /// <summary>A demo log whose progress lines fail as a full disk would; every other line is kept.</summary>
    private sealed class ThrowingProgressLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            if (formatter(state, exception).StartsWith(DecodeProgressLog.Stage, StringComparison.Ordinal))
            {
                throw new IOException("the disk is full");
            }
        }
    }

    /// <summary>A demo with a schema and twenty empty packets, so its decode reports a fraction per command.</summary>
    private static byte[] TwentyPacketDemo() =>
        Demo(
            "cp_progress",
            [
                SyntheticDemo.DataTables(SyntheticPlayer.Schema()),
                .. Enumerable.Range(1, 20).Select(tick => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick)),
            ]);

    /// <summary>Writes bytes to a temporary file and answers its path.</summary>
    private static string Temporary(byte[] bytes)
    {
        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".dem");

        File.WriteAllBytes(path, bytes);

        return path;
    }

    /// <summary>A structurally valid demo that carries no entity schema.</summary>
    /// <remarks>
    /// **Authored through <see cref="DemoWriter"/>, which is production code**, so this is the
    /// container's own idea of a demo rather than bytes assembled by the test. A specimen built by
    /// hand from a reading of the format would prove only that the two readings agree.
    ///
    /// One <c>dem_stop</c> and nothing else: the header is complete and parses, and there is no
    /// <c>dem_datatables</c> — which produces an EMPTY playback rather than a failed one, the fact
    /// that corrected the first version of these tests.
    /// </remarks>
    private static byte[] SchemalessDemo(string map) => Demo(map, []);

    /// <summary>A demo carrying a <c>dem_datatables</c> the schema reader cannot parse.</summary>
    /// <remarks>
    /// **This is the input that separates the guard's two sides**, and it is one no real file
    /// contains — every demo TF2 wrote carries a schema that parses. Authoring it is the whole
    /// argument for a synthetic specimen over a corpus one: a corpus test cannot reach this branch
    /// at all, so it can never kill a mutant in it
    /// (<c>docs/memory/instrument-bugs-outnumber-decoder-bugs.md#a-faithful-fixture-can-be-blind</c>).
    /// </remarks>
    private static byte[] CorruptSchemaDemo(string map) =>
        Demo(
            map,
            [
                new DemoCommand(
                    DemoCommandType.DataTables,
                    Tick: 0,
                    Payload: new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x7F, 0x7F, 0x7F, 0x7F }),
            ]);

    /// <summary>A demo with the given commands, terminated properly.</summary>
    private static byte[] Demo(string map, IReadOnlyList<DemoCommand> commands) =>
        DemoWriter.Write(
            Header(map),
            [
                .. commands,
                new DemoCommand(DemoCommandType.Stop, Tick: 0, Payload: ReadOnlyMemory<byte>.Empty),
            ]);

    /// <summary>A complete, parseable header.</summary>
    private static DemoHeader Header(string map) =>
        new()
        {
            DemoProtocol = 3,
            NetworkProtocol = 24,
            ServerName = "a synthetic specimen",
            ClientName = "DecodedDemoTests",
            MapName = map,
            GameDirectory = "tf",
            PlaybackTimeSeconds = 0f,
            PlaybackTicks = 0,
            PlaybackFrames = 0,
            SignonLengthBytes = 0,
        };
}
