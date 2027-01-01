using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Logging;

namespace Tf2DemoSalvage.Scene;

/// <summary>A demo read off disk: its header, and what a client learns of it before playing (D283).</summary>
/// <param name="Demo">The header and what it claims.</param>
/// <remarks>
/// Nothing of the recording is built here. The demo player reads the file as it plays (<see cref="DemoPlayback"/>); this is
/// the header and one quick pass for what the transport and the level load need first.
/// </remarks>
public sealed record DecodedDemo(LoadedDemo Demo)
{
    /// <summary>
    /// Every (class name, item definition) the recording's entities ever carry, D287's look-ahead (<see cref="ItemLookAhead"/>):
    /// what the worn and attachment models are resolved from at level load. Empty when the file's entities do not decode.
    /// </summary>
    /// <remarks>Above Valve (D287): the client registers an item's models when an entity first carries it; this holds them from level load.</remarks>
    public CarriedItems Items { get; init; } = [];

    /// <summary>The quick pre-read, which the demo player is made from; null when the file's entities do not decode.</summary>
    public DemoPreRead? PreRead { get; init; }

    /// <summary>The watcher's interpolation under the server's bounds (<see cref="DemoPreRead.Interpolation"/>); null with no pre-read.</summary>
    public InterpolationSchedule? Interpolation { get; init; }

    /// <summary>
    /// A face's `GetInterpolationAmount( LATCH_ANIMATION_VAR )`: one tick in a locally recorded demo, whose players are animated every tick
    /// (`player.cpp:5041-5042`, B861), else <see cref="Interpolation"/>.
    /// </summary>
    public InterpolationSchedule? FaceInterpolation =>
        PreRead is { LocallyRecorded: true, IntervalPerTick: float interval } ? InterpolationSchedule.Constant(interval, amount: 0d) : Interpolation;

    /// <summary>What to tell a user of a file that does not play to the end its header states; null for one that does (B1293).</summary>
    /// <remarks>
    /// Of 224 demos with a stated length, the 221 with a `dem_stop` are whole and the three without are damaged. One cut by a crash states no length: the
    /// file is measured instead (<see cref="LoadedDemo.LengthWasMeasured"/>), which <see cref="LoadedDemo.Describe"/> says. Two seconds of a cut tail are not told.
    /// A whole demo's last packet can lie minutes before the tick its header states, so that alone says nothing.
    /// </remarks>
    public string? Damage
    {
        get
        {
            const int Slack = 132;

            if (PreRead is not { } read)
            {
                return "this file could not be read: nothing of it plays";
            }

            if (read.Broken is null || Demo.LengthWasMeasured || Demo.LastTick - read.StopTick <= Slack)
            {
                return null;
            }

            double interval = read.IntervalPerTick > 0f ? read.IntervalPerTick : PlaybackClock.DefaultIntervalPerTick;
            return read.StopTick == 0
                ? "this file is damaged: nothing of it plays"
                : $"this file is damaged: it plays for {TimeSpan.FromSeconds(Math.Round(read.StopTick * interval)):hh\\:mm\\:ss} and ends";
        }
    }

    /// <summary>What was mended of a damaged file as it was read (D309); null for nothing.</summary>
    public string? Mended { get; init; }

    /// <summary>The model facts the demo's hosts read at the update that sets a model (B870).</summary>
    public IModelFacts? Models { get; init; }

    /// <summary>Reads a demo. Safe to call off the UI thread.</summary>
    /// <param name="path">The demo file.</param>
    /// <param name="demo">Where the read reports what it found.</param>
    /// <param name="progress">Told the fraction read, for a loading screen; null for none.</param>
    /// <param name="interp">The viewer's `cl_interp` settings; null for TF2's defaults.</param>
    /// <param name="models">The installed game's model facts, which `OnNewModel` reads at the update that sets a model (B870); null for none.</param>
    /// <returns>The header, and the pre-read when the file decodes.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The pre-read has its own guard, because it is not worth the demo.** A file truncated mid-packet, or whose deltas do
    /// not decode, still has a header, a map name and a length worth showing, and no player is made over it. A failure
    /// reading the demo ITSELF is not caught here: there is nothing left to show, and the caller decides what to say.
    /// </remarks>
    public static DecodedDemo Read(
        string path,
        ILogger demo,
        Action<double>? progress = null,
        ClientInterp? interp = null,
        StudioModelFacts? models = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(demo);

        demo.LogInformation("{Message}", $"opening {Path.GetFileName(path)}");

        LoadedDemo loaded = LoadedDemo.Load(path);

        demo.LogInformation(
            "{Message}",
            $"{loaded.MapName}, {loaded.LastTick} ticks, protocol {loaded.NetworkProtocol}" +
            (loaded.LengthWasMeasured ? ", length measured (truncated)" : string.Empty));

        DemoPreRead? preRead = null;
        DemoMend? mend = null;
        CarriedItems items = [];
        Action<double> report = Logged(progress, demo, Path.GetFileName(path));

        try
        {
            byte[] bytes = DemoFile.ReadAllBytes(path, out mend);
            DemoPreRead read;
            using (demo.Time("pre-reading the demo"))
            {
                read = DemoPreRead.Read(bytes);
            }

            report(0.5d);

            // D287's one step above Valve: the production entity decoder over the whole file, which also says whether its
            // deltas decode at all. A demo whose deltas do not is shown by its header alone.
            using (demo.Time("collecting the items worn"))
            {
                items = ItemLookAhead.Collect(bytes);
            }

            report(1d);
            demo.LogInformation("{Message}", $"{items.Count} (class, item) pairs carried");
            Report(read, demo);
            preRead = read;
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidDataException or IOException)
        {
            items = [];
            demo.LogWarning(failure, "{Message}", "pre-reading the demo");
        }

        // What its weapons lacked is made as it plays, and a copy can be saved with it (B1320).
        if (items.MadeBaselines.Count > 0)
        {
            mend = DemoMend.WithBaselines(mend, items.MadeBaselines.Count);
        }

        if (mend is not null)
        {
            demo.LogWarning("{Message}", mend.Said);
        }

        return new DecodedDemo(loaded)
        {
            Mended = mend?.Said,
            Items = items,
            PreRead = preRead,
            Interpolation = preRead?.Interpolation(interp ?? new ClientInterp()),
            // The host reads each model's animations in the order the demo numbers them (B380).
            Models = models?.NumberedAs(SequenceEras.Shipped.OrderOf(items)),
        };
    }

    /// <summary>The read's progress, written to the demo log and handed on (B613).</summary>
    /// <param name="onward">Where else the fraction goes, a loading screen's bar; null for none.</param>
    /// <param name="demo">The demo log.</param>
    /// <param name="name">The demo's file name, which each line names.</param>
    /// <returns>What the read reports to. Its clock starts here.</returns>
    private static Action<double> Logged(Action<double>? onward, ILogger demo, string name)
    {
        DecodeProgressLog lines = new(name);
        long from = Stopwatch.GetTimestamp();

        // Handed on first, so a log sink that throws cannot cost the loading screen its fraction. An `IOException` out of a
        // file sink would still reach the read's own catch and drop the demo, so a log line must never escape here.
        return fraction =>
        {
            onward?.Invoke(fraction);

            if (lines.Report(fraction, Stopwatch.GetElapsedTime(from).TotalSeconds) is { } line)
            {
                try
                {
                    demo.LogInformation("{Message}", line);
                }
                catch (IOException failure)
                {
                    // A progress line is worth nothing next to the read it describes: it is dropped, and said once on
                    // stderr, the only place left that cannot be the failing sink.
                    Console.Error.WriteLine($"decode progress line not logged: {failure.Message}");
                }
            }
        };
    }

    /// <summary>Says what the read found, once per demo: what makes a later "why is nothing drawing" answerable.</summary>
    private static void Report(DemoPreRead read, ILogger demo)
    {
        demo.LogInformation("{Message}", $"ticks {read.FirstTick} to {read.StopTick}");

        if (read.Broken is { } why)
        {
            demo.LogWarning("{Message}", $"the file is cut or damaged, and is played up to there: {why}");
        }

        bool said = read.IntervalPerTick > 0f;
        float interval = said ? read.IntervalPerTick : PlaybackClock.DefaultIntervalPerTick;
        demo.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{interval:F6}s per tick ({1f / interval:F1} per second), {(said ? "from svc_ServerInfo" : "the engine default - the demo never said")}"));

        // **A demo with no full snapshot plays nothing, and says so** (B880 review 14, item 7; D224 fail soft): the engine
        // drops every delta while `m_nDeltaTick` is −1 and never reaches signon state 6.
        if (!read.ReadAFullSnapshot)
        {
            demo.LogWarning(
                "{Message}",
                "no full entity snapshot in the demo: the engine drops every delta before one, so no entity is drawn");
        }
    }
}
