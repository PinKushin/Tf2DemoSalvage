using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Text;

namespace Tf2DemoSalvage.Cli;

/// <summary>
/// Command-line entry point: reads a demo and writes it in one of several readable forms.
/// </summary>
/// <remarks>
/// Output goes to standard output by default so it can be piped or redirected; <c>-o</c>
/// writes to a file instead. Both are the same code path — every writer takes a
/// <see cref="TextWriter"/> and does not care which it got.
///
/// Progress is reported to standard error, and only when writing to a file. Standard output
/// may be the destination, and a progress bar interleaved with the trace would corrupt it.
/// </remarks>
public static class Program
{
    private const int ExitSuccess = 0;
    private const int ExitUsage = 2;
    private const int ExitFailure = 1;

    /// <summary>Entry point.</summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>0 on success, 1 on failure, 2 on a usage error.</returns>
    public static int Main(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);

        CommandLine line = CommandLine.Parse(args);

        if (line.HelpRequested)
        {
            WriteUsage(Console.Out);
            return ExitSuccess;
        }

        if (line.Error is not null)
        {
            Console.Error.WriteLine($"error: {line.Error}.");
            WriteUsage(Console.Error);
            return ExitUsage;
        }

        using ILoggerFactory factory = LogSetup.Create(line.Verbosity);
        ILogger logger = factory.CreateLogger("tf2demosalvage");

        try
        {
            return Run(line, logger);
        }
        catch (Exception exception) when (
            exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Expected failure modes: a file that is missing, unreadable, or not a demo.
            // Anything else is a defect and should surface with its stack trace rather than
            // being flattened into a tidy message. So this goes straight to stderr, as the usage
            // error above does: the logger's formatter prints the stack of any exception it is
            // handed, and the analyser requires handing it one inside a catch. The file is named.
            Console.Error.WriteLine($"error: {line.DemoPath}: {exception.Message}");
            return ExitFailure;
        }
    }

    private static int Run(CommandLine line, ILogger logger)
    {
        if (!File.Exists(line.DemoPath))
        {
            logger.LogError("no such file: {Path}", line.DemoPath);
            return ExitFailure;
        }

        if (line.Compile)
        {
            return Compile(line, logger);
        }

        if (line.Mend && line.OutputPath is { } target)
        {
            return Mend(line.DemoPath, target);
        }

        // Streamed, never held (B449): each writer pass re-reads the file a command at a time, so
        // a 2 GB idle-server recording costs what its state costs, not what its file costs.
        //
        // The assembly text is the file's own bytes, damage and all; every other form is of the demo as it can be read (D309).
        Stopwatch clock = Stopwatch.StartNew();
        DemoCommandCollection commands = DemoCommandCollection.Open(line.DemoPath, mended: line.Format != OutputFormat.Assembly);
        DemoHeader header = commands.Header;

        string name = Path.GetFileName(line.DemoPath);

        if (commands.Mend is { } mend)
        {
            logger.LogWarning("{Name} is damaged and is read {Mended}", name, mend.Said);
        }

        Report(logger, name, new FileInfo(line.DemoPath).Length, header, commands, clock);

        if (line.OutputPath is null)
        {
            Write(Console.Out, line, name, header, commands, null);
            return ExitSuccess;
        }

        // Nested so the bar is disposed *after* the writer but *before* the summary line
        // below: its Dispose ends the progress line, and printing the summary first would
        // append it to a line the bar had not finished. An earlier version called Finish()
        // explicitly here, which mutation testing flagged as unkillable - scoping expresses
        // the same ordering without a statement whose removal nothing can observe.
        using (ProgressBar bar = new(Console.Error))
        using (StreamWriter writer = new(line.OutputPath))
        {
            Write(writer, line, name, header, commands, bar);
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "wrote {Commands} commands to {Path} in {Elapsed:N1}s",
                commands.Count, line.OutputPath, clock.Elapsed.TotalSeconds);
        }

        return ExitSuccess;
    }

    /// <summary>Writes a mended copy of a damaged demo to a new file (D309).</summary>
    private static int Mend(string path, string target)
    {
        if (DemoFile.WriteMended(path, target) is { } mend)
        {
            Console.Error.WriteLine($"{target}: {mend.Said}");
            return ExitSuccess;
        }

        Console.Error.WriteLine($"{path}: nothing written. It is whole, or damaged in a way that cannot be mended.");
        return ExitFailure;
    }

    /// <summary>Reports what was read, and anything about it worth knowing before it is written.</summary>
    /// <remarks>
    /// **The warnings here are the point; the informational lines are context for them.** Both
    /// checks below are things a reader would otherwise discover only by noticing that output
    /// stopped early, and neither is an error — a demo missing its <c>dem_stop</c> is a recording
    /// that was killed rather than a file that is broken, and it still decodes.
    /// </remarks>
    internal static void Report(
        ILogger logger, string name, long bytes, DemoHeader header,
        IReadOnlyCollection<DemoCommand> commands, Stopwatch clock)
    {
        // One walk for every count below: a streamed demo re-reads its file per enumeration.
        Dictionary<DemoCommandType, int> kinds = [];

        foreach (DemoCommand command in commands)
        {
            kinds[command.Type] = kinds.GetValueOrDefault(command.Type) + 1;
        }

        int packets = kinds.GetValueOrDefault(DemoCommandType.Packet);

        // **Zero here means "the header says nothing", not "nothing happened".** The playback
        // fields are written by seeking back to offset zero when recording stops, so a recording
        // that ended any other way leaves them as they started. Reporting the zero as a duration
        // states a false measurement — "0.0s of play" on a 41 MB file — and that is worse than
        // declining to give one. DemoSurvey.Measure has always handled this; this line did not.
        //
        // Common in the wild and absent from this corpus: all 53 demos here declare real values,
        // while an outside survey reports 152 of 152 ESEA-sourced demos at zero. See
        // docs/memory/a-header-written-last-is-absent.md.
        // **NaN and infinity are treated as "not stated", exactly like zero, and they are a
        // different case from a negative count.** A negative tick count is at least a number a
        // reader can reason about; NaN is not. It compares false against every bound, so it passes
        // any `> 0` guard, and then `{Seconds:N1}` prints "NaN" — or, formatted differently,
        // propagates into anything derived from it without a single comparison failing
        // (docs/memory/numeric-decoding-traps.md).
        //
        // No engine writes it, so unlike an unfinalised zero this is not a case to preserve. It is
        // still not a reason to REFUSE the file: the rest of the header is fine and the match is
        // intact, which is the whole salvage argument. Declining to quote one field costs nothing.
        bool declared = header.PlaybackTicks > 0
            && header.PlaybackTimeSeconds >= 0f
            && float.IsFinite(header.PlaybackTimeSeconds);

        if (logger.IsEnabled(LogLevel.Information))
        {
            if (declared)
            {
                logger.LogInformation(
                    "{Name}: {Bytes:N0} bytes, protocol {Protocol}, map {Map}, {Seconds:N1}s of play",
                    name, bytes, header.NetworkProtocol, header.MapName,
                    header.PlaybackTimeSeconds);
            }
            else
            {
                // The frame count IS known — it is a property of the stream rather than of the
                // header — so report that rather than nothing at all.
                logger.LogInformation(
                    "{Name}: {Bytes:N0} bytes, protocol {Protocol}, map {Map}, "
                    + "{Frames:N0} frames (the header declares no length)",
                    name, bytes, header.NetworkProtocol, header.MapName, packets);
            }
        }

        // Guarded rather than left to the logger to discard: grouping the command list is real
        // work, and this runs once per demo in a batch that may cover hundreds.
        if (logger.IsEnabled(LogLevel.Debug))
        {
            logger.LogDebug(
                "read {Commands:N0} commands in {Elapsed:N2}s",
                commands.Count, clock.Elapsed.TotalSeconds);

            foreach ((DemoCommandType type, int count) in kinds.OrderByDescending(kind => kind.Value))
            {
                logger.LogDebug("  {Type}: {Count:N0}", type, count);
            }
        }

        // A recording that was ended by quitting the server rather than by `stop` still gets a
        // dem_stop from the engine, so its absence means the file was cut short - z1800.dem is
        // one byte short of complete and reads fine regardless.
        if (!kinds.ContainsKey(DemoCommandType.Stop))
        {
            logger.LogWarning(
                "{Name} has no dem_stop: the recording was truncated, not ended", name);
        }

        // Where and why the reading stopped, which tells a cut file from a damaged one (B1293).
        if (commands is DemoCommandCollection { Truncated: { } why })
        {
            logger.LogWarning("{Name}: read up to a place that is no whole command. {Why}", name, why);
        }

        // The header states the frame count and the stream contains it, by completely different
        // paths. They disagree when a demo was cut mid-write.
        //
        // **Only when the header actually stated one.** A header left unfinalised declares zero,
        // and zero is not a claim to disagree with — warning on it puts "declares 0 frames but
        // holds 41,006" on every demo from a source that drops those fields, which is a false
        // alarm on the entire long tail this project exists to read.
        int statedFrames = header.PlaybackFrames;

        if (statedFrames > 0 && packets != statedFrames)
        {
            logger.LogWarning(
                "{Name} declares {Declared:N0} frames but holds {Actual:N0}",
                name, statedFrames, packets);
        }
    }

    /// <summary>Compiles assembly text back into a demo.</summary>
    /// <remarks>
    /// The other direction, and the one that makes the text worth writing. A file produced by
    /// <c>--asm</c> and compiled here is byte-identical to the demo it came from, which is the
    /// only check that can show nothing was lost on the way out.
    /// </remarks>
    private static int Compile(CommandLine line, ILogger logger)
    {
        // The viewer's Compile button calls the same method, so the two cannot drift.
        (int commands, int bytes) = DemoAssembly.Compile(line.DemoPath, line.OutputPath!);

        if (logger.IsEnabled(LogLevel.Information))
        {
            logger.LogInformation(
                "compiled {Commands} commands to {Path} ({Bytes:N0} bytes)",
                commands, line.OutputPath, bytes);
        }

        return ExitSuccess;
    }

    /// <summary>Writes the demo in whichever form was asked for.</summary>
    private static void Write(
        TextWriter writer,
        CommandLine line,
        string name,
        DemoHeader header,
        DemoCommandCollection commands,
        IProgress<DumpProgress>? progress)
    {
        switch (line.Format)
        {
            case OutputFormat.Trace:
                DemoTraceWriter.Write(writer, name, header, commands, progress, new DemoTraceOptions
                {
                    IncludeEntities = line.IncludeEntities,
                    EntitySnapshotLimit = line.EntitySnapshotLimit,
                });
                break;

            case OutputFormat.JsonLines:
                DemoJsonLinesWriter.Write(writer, name, header, commands, progress);
                break;

            case OutputFormat.Assembly:
                DemoAssembly.Write(writer, header, commands, commands.Tail);
                break;

            default:
                // Summary and Dump differ only by the command listing, so they share a branch
                // rather than each getting an empty case that says nothing.
                DemoTextDumper.Write(
                    writer, name, header, commands,
                    new DemoDumpOptions { IncludeCommandListing = line.Format != OutputFormat.Summary },
                    progress);
                break;
        }
    }

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("tf2demosalvage - read a TF2 demo in readable form");
        writer.WriteLine();
        writer.WriteLine("usage: tf2demosalvage <demo.dem> [-o <out.txt>] [-s|-t|-j|-a] [-e] [--entity-limit <n>]");
        writer.WriteLine("       tf2demosalvage <demo.dasm> -c -o <out.dem>");
        writer.WriteLine();
        writer.WriteLine("  -o, --output <path>     write to a file instead of standard output");
        writer.WriteLine();
        writer.WriteLine("  -s, --summary           header, counts, players and events; no command listing");
        writer.WriteLine("  -t, --trace             decompile to text, message by message, in stream order");
        writer.WriteLine("  -j, --jsonl             one JSON object per line");
        writer.WriteLine("  -a, --asm                complete text that compiles back to the demo");
        writer.WriteLine();
        writer.WriteLine("  -c, --compile           read assembly text and write a demo (needs -o)");
        writer.WriteLine("                          (default: the summary plus a per-command listing)");
        writer.WriteLine();
        writer.WriteLine("  -m, --mend              write a mended copy of a damaged demo to a new file (needs -o)");
        writer.WriteLine("                          (the match's server log beside it, demo.log for demo.dem, names its players)");
        writer.WriteLine();
        writer.WriteLine("  -e, --entities          expand entity snapshots into properties (trace only)");
        writer.WriteLine("      --entity-limit <n>  expand only the first n snapshots; implies -e");
        writer.WriteLine();
        writer.WriteLine("  -v, --verbose           report per-stage detail and timings");
        writer.WriteLine("  -q, --quiet             warnings and errors only");
        writer.WriteLine();
        writer.WriteLine("  -h, --help              this message");
        writer.WriteLine();
        writer.WriteLine("Exit codes: 0 success, 1 failure (a file that is not a demo prints one line,");
        writer.WriteLine("'error: <path>: <reason>'), 2 usage error.");
        writer.WriteLine();
        writer.WriteLine("Entities are off by default because expanding them turns a 39 MB demo into");
        writer.WriteLine("gigabytes of text. --entity-limit is the practical way to inspect them.");
    }
}
