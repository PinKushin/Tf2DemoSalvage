using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Logging;

namespace Tf2DemoSalvage.Scene;

/// <summary>A demo read off disk and decoded: its header, and what happened over time.</summary>
/// <param name="Demo">The header and what it claims.</param>
/// <param name="Timeline">Player positions over time, or null when they could not be built.</param>
/// <remarks>
/// **Lived in <c>MainForm</c> as a private record and a static <c>Decode</c>** (B188, D90). It was
/// already static and already touched no field — the split between reading a demo and putting it on
/// screen was made when the load went off-thread — so nothing about it was ever window work. It sat
/// in the form only because that is where its caller was, which is the drift D89 names.
/// </remarks>
public sealed record DecodedDemo(LoadedDemo Demo, DemoTimeline? Timeline)
{
    /// <summary>
    /// Every (class name, item definition) the recording's entities ever carry, D287's look-ahead (<see cref="ItemLookAhead"/>):
    /// what the worn and attachment models are resolved from at level load. Empty when the timeline could not be built.
    /// </summary>
    /// <remarks>Above Valve (D287): the client registers an item's models when an entity first carries it; this holds them from level load.</remarks>
    public IReadOnlySet<(string ClassName, int Item)> Items { get; init; } = new HashSet<(string ClassName, int Item)>();

    /// <summary>
    /// The quick pre-read (D283 group G, 3a), which the demo player is made from before any host has run; null when the file
    /// could not be read.
    /// </summary>
    public DemoPreRead? PreRead { get; init; }

    /// <summary>The watcher's interpolation under the server's bounds (<see cref="DemoPreRead.Interpolation"/>); null with no pre-read.</summary>
    public InterpolationSchedule? Interpolation { get; init; }

    /// <summary>The class scripts the timeline was built with, which a window walk of the same bytes must use too (B872).</summary>
    public IClassAnimationScripts? Classes { get; init; }

    /// <summary>The model facts the timeline was built with, which a window walk of the same bytes must use too (B872).</summary>
    public IModelFacts? Models { get; init; }

    /// <summary>Reads and decodes a demo. Safe to call off the UI thread.</summary>
    /// <param name="path">The demo file.</param>
    /// <param name="demo">Where the decode reports what it found.</param>
    /// <param name="progress">Told the fraction of the timeline decoded, for a loading screen; null for none.</param>
    /// <param name="interp">The viewer's `cl_interp` settings; null for TF2's defaults.</param>
    /// <param name="classes">The installed game's class scripts, which the anim state reads (B437); null for none.</param>
    /// <param name="models">The installed game's model facts, which `OnNewModel` reads at the update that sets a model (B870); null for none.</param>
    /// <returns>The header, and the timeline when one could be built.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The timeline has its own guard, because a timeline is not worth the demo.** A file with no
    /// schema, or one truncated mid-packet, still has a header, a map name and a length worth
    /// showing — so a failure there costs the player positions and nothing else. A failure reading
    /// the demo ITSELF is not caught here: there is nothing left to show, and the caller decides
    /// what to say about it.
    /// </remarks>
    public static DecodedDemo Read(
        string path,
        ILogger demo,
        Action<double>? progress = null,
        ClientInterp? interp = null,
        IClassAnimationScripts? classes = null,
        IModelFacts? models = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(demo);

        demo.LogInformation("{Message}", $"opening {Path.GetFileName(path)}");

        LoadedDemo loaded = LoadedDemo.Load(path);

        demo.LogInformation(
            "{Message}",
            $"{loaded.MapName}, {loaded.LastTick} ticks, protocol {loaded.NetworkProtocol}" +
            (loaded.LengthWasMeasured ? ", length measured (truncated)" : string.Empty));

        DemoTimeline? timeline = null;
        DemoPreRead? preRead = null;
        IReadOnlySet<(string ClassName, int Item)> items = new HashSet<(string ClassName, int Item)>();
        byte[] bytes = [];

        try
        {
            // GC pauses land in whichever phase allocates, so "rest" swinging 7.8 s to 210 s between
            // two local builds of one demo needs this number beside it.
            TimeSpan gcBefore = GC.GetTotalPauseDuration();
            int gen2Before = GC.CollectionCount(2);

            using (demo.Time("building the position timeline"))
            {
                bytes = File.ReadAllBytes(path);
                preRead = DemoPreRead.Read(bytes);
                timeline = DemoTimeline.Build(bytes, Logged(progress, demo, Path.GetFileName(path)), interp, classes, models, preRead);
            }

            TimeSpan gcPaused = GC.GetTotalPauseDuration() - gcBefore;
            int gen2 = GC.CollectionCount(2) - gen2Before;

            // **The columns, because the total alone says nothing about what to fix** (B265). The
            // frame was one number too until it was split, and splitting it is what took it from
            // 96 to 447 fps — the fat was never where it was assumed to be. This is the number the
            // owner waits through every time he opens a real match.
            TimelinePhases phases = timeline.Phases;

            demo.LogInformation(
                "{Message}",
                $"timeline {phases.Total:0} ms = commands {phases.Commands:0}, " +
                $"schema {phases.Schema:0}, messages {phases.Messages:0}, " +
                $"entities {phases.Entities:0}, sampling {phases.Sampling:0} " +
                $"(viewmodels {phases.Viewmodels:0}), " +
                $"rest {phases.Total - phases.Commands - phases.Schema - phases.Messages
                    - phases.Entities - phases.Sampling:0}; " +
                $"gc paused {gcPaused.TotalMilliseconds:0} ms over the build, {gen2} gen2");

            Report(timeline, demo);

            // **A demo with no full snapshot plays nothing, and says so** (B880 review 14, item 7; D224 fail soft): the
            // engine drops every delta while `m_nDeltaTick` is −1 and never reaches signon state 6. Not said of a demo with no
            // schema, which builds no frame at all and has a different reason to draw nothing (B880 review 15, item 13).
            if (!timeline.ReadAFullSnapshot && timeline.Frames.Count > 0)
            {
                demo.LogWarning(
                    "{Message}",
                    "no full entity snapshot in the demo: the engine drops every delta before one, so no entity is drawn");
            }
        }
        catch (Exception failure) when (
            failure is ArgumentException or InvalidDataException or IOException)
        {
            // **Not redundant, and a sabotage pass is what established that.** Removing it fails no
            // test, because when `Build` itself throws the assignment never completed and the local
            // is still null — so the only way this line does anything is `Report` throwing AFTER a
            // successful build. That input cannot be written from outside, so the line stays and
            // says why rather than being deleted on the strength of a green suite
            // (`docs/memory/most-of-a-decoder-is-untested.md#unreachable-can-be-proved-not-just-observed`).
            timeline = null;
            demo.LogWarning(failure, "{Message}", "building the position timeline");
        }

        // **D287's one step above Valve, over the bytes the build just read**: the production entity decoder again, no
        // host frames (finding 118, group D). Timed beside the timeline so its cost is never folded into another line, and
        // outside the timeline's catch (review r1): a look-ahead that fails costs its preload only, never the timeline.
        if (timeline is not null)
        {
            try
            {
                using (demo.Time("collecting the items worn"))
                {
                    items = ItemLookAhead.Collect(bytes);
                }

                demo.LogInformation("{Message}", $"{items.Count} (class, item) pairs carried");
            }
            catch (Exception failure) when (failure is ArgumentException or InvalidDataException or IOException)
            {
                demo.LogWarning(failure, "{Message}", "collecting the items worn");
            }
        }

        return new DecodedDemo(loaded, timeline)
        {
            Items = items,
            PreRead = preRead,
            Interpolation = preRead?.Interpolation(interp ?? new ClientInterp()),
            Classes = classes,
            Models = models,
        };
    }

    /// <summary>The decode's progress, written to the demo log at each tenth and handed on (B613).</summary>
    /// <param name="onward">Where else the fraction goes, a loading screen's bar; null for none.</param>
    /// <param name="demo">The demo log.</param>
    /// <param name="name">The demo's file name, which each line names.</param>
    /// <returns>What the build reports to. Its clock starts here, as the build is called.</returns>
    /// <remarks>
    /// Here rather than in a caller so every reader of a demo is covered (the viewer, the CLI, the probes), and on the
    /// decode's own thread, where the fraction is produced, so a line's seconds are not a post's lag.
    /// </remarks>
    private static Action<double> Logged(Action<double>? onward, ILogger demo, string name)
    {
        DecodeProgressLog lines = new(name);
        long from = Stopwatch.GetTimestamp();

        // Handed on first, so a log sink that throws cannot cost the loading screen its fraction. An `IOException` out of a
        // file sink would still reach the decode's own catch and drop the timeline, so a log line must never escape here.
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
                    // A progress line is worth nothing next to the decode it describes: it is dropped, and said once on
                    // stderr, the only place left that cannot be the failing sink.
                    Console.Error.WriteLine($"decode progress line not logged: {failure.Message}");
                }
            }
        };
    }

    /// <summary>Each player as first seen, in the order first seen, over every frame's players.</summary>
    /// <param name="frames">Each frame's players.</param>
    /// <returns>The roster.</returns>
    /// <remarks>
    /// **One pass, keeping the first of each entity** (finding 80). A grouping of every player of every frame gave the
    /// same answer and copied all of them: 1.1 GB of large-object garbage during f12's load.
    /// </remarks>
    internal static IReadOnlyList<ScenePlayer> Roster(IEnumerable<IReadOnlyList<ScenePlayer>> frames)
    {
        HashSet<int> seen = [];
        List<ScenePlayer> roster = [];

        foreach (IReadOnlyList<ScenePlayer> players in frames)
        {
            for (int at = 0; at < players.Count; at++)
            {
                if (seen.Add(players[at].EntityIndex))
                {
                    roster.Add(players[at]);
                }
            }
        }

        return roster;
    }

    /// <summary>Says what the decode found, once per demo.</summary>
    /// <remarks>
    /// **Information rather than Debug, because this runs once per demo and is the record of what
    /// opened.** The lines B191 had to silence were the per-frame ones; a load report is what makes
    /// a later "why is nothing drawing" answerable at all.
    /// </remarks>
    private static void Report(DemoTimeline timeline, ILogger demo)
    {
        demo.LogInformation(
            "{Message}",
            $"{timeline.Frames.Count} recorded moments, ticks {timeline.FirstTick} to " +
            $"{timeline.LastTick}");

        float interval = timeline.IntervalPerTick > 0f
            ? timeline.IntervalPerTick
            : PlaybackClock.DefaultIntervalPerTick;

        string source = timeline.IntervalPerTick > 0f
            ? "from svc_ServerInfo"
            : "the engine default - the demo never said";

        demo.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"{interval:F6}s per tick ({1f / interval:F1} per second), {source}"));

        // **What is actually going to be drawn, said once per demo.** Counts here are what a defect
        // looks like from the outside: a team colour that never arrives shows up as "0 red, 0 blu"
        // the moment the file opens, rather than as grey dots that have to be noticed and then
        // chased through a seven-minute suite.
        IReadOnlyList<ScenePlayer> roster = Roster(timeline.Frames.Select(frame => frame.Players));

        demo.LogInformation(
            "{Message}",
            $"roster: {roster.Count(p => p.Team == SceneTeams.Red)} red, " +
            $"{roster.Count(p => p.Team == SceneTeams.Blu)} blu, " +
            $"{roster.Count(p => p.Team is SceneTeams.Spectator or SceneTeams.Unassigned)} watching, " +
            $"{roster.Count(p => p.Team is null)} unknown, " +
            $"{roster.Count(p => p.PlayerClass is >= 1 and <= 9)} of {roster.Count} with a class");

        int drawn = timeline.Frames.Count == 0
            ? 0
            : timeline.PlayersAt(timeline.Frames[timeline.Frames.Count / 2].Tick)
                .Count(player => player.IsPlaying);

        demo.LogInformation("{Message}", $"{drawn} players drawn at the midpoint of the demo");
    }
}
