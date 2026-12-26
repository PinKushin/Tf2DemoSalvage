using System;
using System.Collections.Generic;
using System.Globalization;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the command line asked for, and whatever it did not recognise.</summary>
/// <param name="Settings">The config, with any <c>+command value</c> applied over it.</param>
/// <param name="Paths">Everything that was not an option: the demos to open.</param>
/// <param name="ShotPath">Where an automatic capture goes, or null when none was asked for.</param>
/// <param name="ShotTick">Which tick to show before capturing.</param>
/// <param name="FirstPerson">Whether the capture is taken through a player's eyes.</param>
/// <param name="ThirdPerson">
/// Whether the capture is taken over a player's shoulder — the chase camera, `OBS_MODE_CHASE`.
/// The owner asked for it while checking that a reload plays on a running player's arms, which is
/// a claim about a BODY and cannot be judged from first person or from the overhead free camera
/// (D134).
/// </param>
/// <param name="LookAt">Where the overhead camera is centred, or null to frame the map.</param>
/// <param name="Zoom">The overhead camera's zoom.</param>
/// <param name="SurfaceColours">Whether the capture uses the surface-category view.</param>
/// <param name="Spectate">Which entity to follow, or null to choose automatically.</param>
/// <param name="SpectateWho">
/// Who to follow as the user typed it — a player NAME, a user id, or an entity index. Resolved
/// against the demo's own roster once it is loaded, because that is the only place a name can be
/// looked up; <see cref="Spectate"/> keeps the number for the case where one was given.
/// </param>
/// <param name="AutoPlay">Whether playback starts as soon as a demo is loaded.</param>
/// <param name="MeasureSeconds">
/// How many seconds of PLAYBACK to run before printing the frame-cost summary and exiting, or null
/// for an ordinary interactive run.
/// </param>
/// <param name="ShowHelp">Whether to print the options and exit without opening anything.</param>
/// <param name="PlaybackSpeed">The speed <c>+demo_timescale</c> asked for, or null to play at the transport's own.</param>
/// <param name="ThenSeek">
/// With <c>--measure</c>: once the measured playback ends, pause, seek to this tick and measure the paused frame for as
/// long again, printing both (B420's scenario). Null for a single measurement.
/// </param>
/// <param name="Like">`--like`: the TF2-side sidecar this run reproduces, recorded in its own sidecar (D226); its values
/// were already expanded into the other options by <see cref="ShotSidecar.Expand(string[], Func{string, string}, Action{string, string})"/>.</param>
/// <param name="Hud">The HUD to draw — a folder or `.vpk` laid out as in `tf/custom` — or null for TF2's stock HUD (D193).</param>
/// <param name="AfterConfigs">
/// The console lines the launch line hands to the console after the configs, in the line's order, as TF2's `stuffcmds`
/// runs them after `exec autoexec.cfg` (`cfg/valve.rc`, B811): every `+sv_cheats` and every client cheat ConVar, so the
/// console's gate decides each against `sv_cheats` as the configs and the line so far left it; and every other declared
/// ConVar's `+name value`, so the line wins over the configs (B816). Null when there are none.
/// </param>
/// <param name="Movie">`--movie`: the clip to record before exiting, or null.</param>
/// <param name="MovieRefusal">Why what followed `--movie` names no clip, which ends the run; null when it does or was not asked for.</param>
/// <param name="View">`-w` and `-h`, TF2's own switches: the size every frame is drawn at, or null for the window's.</param>
public readonly record struct LaunchOptions(
    ViewerSettings Settings,
    IReadOnlyList<string> Paths,
    string? ShotPath = null,
    int ShotTick = 0,
    bool FirstPerson = false,
    (float X, float Y)? LookAt = null,
    float Zoom = 1f,
    bool SurfaceColours = false,
    int? Spectate = null,
    string? SpectateWho = null,
    bool AutoPlay = false,
    double? MeasureSeconds = null,
    bool ShowHelp = false,
    bool ThirdPerson = false,
    double? PlaybackSpeed = null,
    int? ThenSeek = null,
    string? Hud = null,
    string? Like = null,
    IReadOnlyList<string>? AfterConfigs = null,
    LaunchMovie? Movie = null,
    string? MovieRefusal = null,
    (int Width, int Height)? View = null);

/// <summary>The clip `--movie` records before it exits (D300).</summary>
/// <param name="Name">Its files' name, as `startmovie` takes it.</param>
/// <param name="From">The first tick.</param>
/// <param name="To">The tick it ends at.</param>
public sealed record LaunchMovie(string Name, int From, int To)
{
    /// <summary>`startmovie`'s types, as words: one AVI unless the line says others.</summary>
    public IReadOnlyList<string> Types { get; init; } = Avi;

    /// <summary>One list, so two clips of one kind are equal.</summary>
    private static readonly IReadOnlyList<string> Avi = [MovieRequest.AviWord];
}

/// <summary>Reads the viewer's launch options.</summary>
/// <remarks>
/// **This was <c>MainForm.ReadCaptureOptions</c>, writing into eight fields as it went** (B188,
/// D90). Parsing a command line is not window work, and nothing about it could be tested where it
/// was: reaching it meant constructing a form, so every option was covered only by whichever UI
/// test happened to pass one.
///
/// **`+command value` is Valve's own mechanism, not a second spelling of it.** Source sets a cvar at
/// startup exactly this way, and this viewer already speaks Source's vocabulary in its config
/// (D69, D70) — so the command line hands the string to the SAME parser reading the SAME command
/// names. Every setting the config understands is settable from the command line for free, and an
/// unknown command is ignored here exactly as it is in a config.
///
/// **It overrides the config rather than merging into it.** A value passed for one launch must not
/// become the value for every later launch — which is also what makes it usable from the UI suite,
/// which redirects its captures without editing, and therefore without clobbering, the settings the
/// owner actually uses.
///
/// **Every malformed value is reported rather than ignored.** A mistyped tick that quietly captures
/// tick zero is a picture of the wrong moment, which is worse than no picture.
/// </remarks>
public static class LaunchOptionsReader
{
    /// <summary>The least `-w` or `-h`: under it a panel's scaled height reaches zero.</summary>
    private const int SmallestView = 240;

    /// <summary>The most: the largest texture Direct3D 11 draws into.</summary>
    private const int LargestView = 16384;

    /// <summary>Valve's demo replay speed command.</summary>
    public const string DemoTimescaleCommand = "demo_timescale";

    /// <summary>Reads the arguments over a starting configuration.</summary>
    /// <param name="arguments">The command line, less the executable.</param>
    /// <param name="settings">The config as loaded, which options override.</param>
    /// <param name="log">Where a malformed or unrecognised value is reported.</param>
    /// <returns>What was asked for.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static LaunchOptions Read(
        IReadOnlyList<string> arguments, ViewerSettings settings, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);

        List<string> paths = [];
        Queue<string> pending = new(arguments);

        // `sv_cheats` as the launch line has set it so far (B718); 0, its default, until a `+sv_cheats` says otherwise.
        bool cheats = false;

        // What runs again after the configs, in order (B811): see `LaunchOptions.AfterConfigs`.
        List<string> afterConfigs = [];

        // Whether the console will refuse a command handed on so far, and so every later one (B830): see `Add`.
        bool refused = false;

        // The argument buffer's bytes the line's commands queued so far (B834): see `Add`.
        int queued = 0;

        bool tickAsked = false;
        int? viewWidth = null;
        int? viewHeight = null;

        LaunchOptions read = new(settings, paths);

        // A queue rather than an indexed loop: an option consumes the value after it, and moving a
        // loop counter from inside the body is the shape analyzers rightly object to.
        while (pending.Count > 0)
        {
            string argument = pending.Dequeue();

            if (argument == "--shot" && pending.Count > 0)
            {
                read = read with { ShotPath = pending.Dequeue() };
                continue;
            }

            if (argument == ShotSidecar.LikeOption && pending.Count > 0)
            {
                read = read with { Like = pending.Dequeue() };
                continue;
            }

            if (argument == "--look" && pending.Count > 1)
            {
                string x = pending.Dequeue();
                string y = pending.Dequeue();

                if (Number(x) is { } worldX && Number(y) is { } worldY)
                {
                    read = read with { LookAt = (worldX, worldY) };
                    continue;
                }

                log.LogWarning("{Message}", $"--look {x} {y} is not a position; ignoring it");
                continue;
            }

            // **Which HUD to draw, chosen rather than picked up from `custom/`** (D193): the stock HUD unless one is named,
            // so a player can keep several and compare them without deleting any.
            if (argument == "--hud" && pending.Count > 0)
            {
                read = read with { Hud = pending.Dequeue() };
                continue;
            }

            if (argument == "--colours")
            {
                read = read with { SurfaceColours = true };
                continue;
            }

            // **An option because it was an environment variable, and that is the whole reason it
            // had no coverage.** `TF2VIEW_AUTOPLAY` had exactly one reference in the repository —
            // its own declaration — so nothing set it, nothing asserted it, and its ordering broke
            // three separate times without a single test going red.
            //
            // A process-wide variable also cannot be exercised without setting it for every test in
            // the run, which is why the one place that read it had to be the window that owns the
            // process. As an option it is per-launch, and a test can simply pass it.
            //
            // The variable still works, because a shell somewhere may already export it; see
            // `MainForm.AutoPlayVariable`.
            if (argument == "--autoplay")
            {
                read = read with { AutoPlay = true };
                continue;
            }

            // **`+command` is TF2's `stuffcmds`, run after the configs** (B824; `engine.dll` x64 build 1007 FUN_1801683d0,
            // after `exec autoexec.cfg` in `cfg/valve.rc`). For each `+name` it asks `ParmValueByIndex` for the argument
            // after it, which the tier0 `CCommandLine` (x64 0x180003230) gives unless there is none or it starts with `+`
            // or `-`, and pastes `"%s %s\n"`, unquoted, or the name alone; a value taken is skipped. So `+exec x` runs
            // `exec x`, `+quit` at the end runs `quit`, and `+mat_picmip -1` runs `mat_picmip` alone, as in TF2. Before,
            // only a declared ConVar went on, quoted, and the rest ran nothing.
            // The test is the first character alone, as FUN_1801683d0's is, so a lone `+` is a command with an empty name.
            if (argument.StartsWith('+'))
            {
                string command = argument[1..];
                string? value = pending.TryPeek(out string? next) && IsParmValue(next) ? pending.Dequeue() : null;

                // **`demo_timescale` is Valve's command for demo replay speed**, and a runtime one rather than a saved
                // setting, so it is read here instead of going on to the console. Gate phase 3 plays at 8x through it (D189).
                // In any case, as the console finds a command (B791 review 11).
                if (command.Equals(DemoTimescaleCommand, StringComparison.OrdinalIgnoreCase))
                {
                    if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double speed) && speed > 0)
                    {
                        read = read with { PlaybackSpeed = speed };
                    }
                    else
                    {
                        log.LogWarning("{Message}", $"{DemoTimescaleCommand} wants a positive speed; '{value}' is not one");
                    }

                    continue;
                }

                Assign(command, value, quoted: false);
                continue;
            }

            // **`--set name value` is the `--like` sidecar's route** (B824; above Valve): a sidecar is a file the viewer
            // reads, so its keys and values are untrusted, and `+` now pastes a value unquoted and drops one that starts with
            // `-`. This keeps B811/B816's guard: a declared ConVar only (B816 review 5, Fable: an undeclared key is a console
            // line of the sidecar's own making), its value quoted, whole, and refused if it would close its quotes or start
            // another line (B811 reviews 10, 11).
            if (argument == SetOption)
            {
                // Missing its value, it is reported, and its name is not left as a demo (B824 review 1, Fable, Grok).
                if (pending.Count < 2)
                {
                    pending.Clear();
                    log.LogWarning("{Message}", $"{SetOption} wants a ConVar and a value; ignoring it");
                    continue;
                }

                string command = pending.Dequeue();
                string value = pending.Dequeue();

                if (value.AsSpan().IndexOfAny("\"\r\n\0") >= 0)
                {
                    log.LogWarning("{Message}", $"{SetOption} {command}: a value holding a quote, a line break or a NUL is refused");
                    continue;
                }

                if (!command.Equals(CheatsConVar, StringComparison.OrdinalIgnoreCase) && !Core.Net.EngineConVars.TryByConsoleName(command, out _))
                {
                    log.LogWarning("{Message}", $"{SetOption} {command}: not a ConVar this viewer declares; refused");
                    continue;
                }

                Assign(command, value, quoted: true);
                continue;
            }

            // **The capture a person actually wants to look at is the first-person one**, and until
            // this flag existed the only route to it was the UI suite pressing V — which meant it
            // could only be taken on whichever demo that suite happens to open, at whichever tick it
            // could reach. See docs/findings/29 for what that produced: a picture of a wall at the
            // last tick of a solo recording.
            if (argument == "--first-person")
            {
                read = read with { FirstPerson = true };
                continue;
            }

            // **The capture that can answer a question about a BODY** (D134). A gesture layer plays
            // on a player's arms while their legs keep running, and neither of the other two
            // cameras can show it: first person draws the viewmodel, and the free camera opens
            // overhead where a person is a few pixels. The mode already existed — `SwitchCameraMode`
            // is the second stop of its cycle, on Space, which is where TF2 puts it — and only the
            // launch route was missing, so a headless check had to be driven through a keystroke or
            // not at all.
            //
            // **This comment and the summary above both said "the C key", and nothing has ever been
            // bound to C.** The owner read it in `--help` and corrected it: *"it shouldnt be C, its
            // space like it is in the source engine"* — which is what the code already did, so the
            // defect was entirely in the three places that described it. A wrong key in help text
            // is worse than none, because the reader presses it, nothing happens, and the feature
            // reads as broken.
            if (argument == "--third-person")
            {
                read = read with { ThirdPerson = true };
                continue;
            }

            if (argument is "-w" or "-width" or "-h" or "-height" && pending.TryPeek(out string? pixels) && IsParmValue(pixels))
            {
                _ = pending.Dequeue();

                if (Whole(pixels) is not { } size || size < SmallestView || size > LargestView)
                {
                    log.LogWarning("{Message}", $"{argument} {pixels} is not a size from {SmallestView} to {LargestView}; ignoring it");
                }
                else if (argument is "-w" or "-width")
                {
                    viewWidth = size;
                }
                else
                {
                    viewHeight = size;
                }

                continue;
            }

            if (argument == "--movie")
            {
                pending.TryDequeue(out string? name);
                pending.TryDequeue(out string? first);
                pending.TryDequeue(out string? last);

                if (name is not null && int.TryParse(first, NumberStyles.None, CultureInfo.InvariantCulture, out int from) &&
                    int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out int until) && until > from)
                {
                    LaunchMovie clipAsked = new(name, from, until);
                    List<string> types = [];

                    while (pending.TryPeek(out string? type) && MovieRequest.IsType(type))
                    {
                        types.Add(pending.Dequeue());
                    }

                    read = read with { Movie = types.Count > 0 ? clipAsked with { Types = types } : clipAsked };
                }
                else
                {
                    // Kept, so a script's run ends with it instead of waiting on a window.
                    read = read with { MovieRefusal = $"--movie wants a name, a first tick and a later last tick, and '{name} {first} {last}' is not that" };
                    log.LogWarning("{Message}", read.MovieRefusal);
                }

                continue;
            }

            // **Seconds of PLAYBACK, not of wall clock** — the distinction that made every
            // hand-driven measurement wrong. A run timed from process start spends its first twenty
            // seconds reading archives and building the map, so a "forty second" measurement was
            // about two seconds of frames. Only the viewer knows when playback began.
            if (argument == "--then-seek" && pending.Count > 0)
            {
                string tick = pending.Dequeue();

                if (int.TryParse(tick, NumberStyles.Integer, CultureInfo.InvariantCulture, out int to) && to >= 0)
                {
                    read = read with { ThenSeek = to };
                }
                else
                {
                    log.LogWarning("{Message}", $"--then-seek wants a tick; '{tick}' is not one");
                }

                continue;
            }

            if (argument == "--measure" && pending.Count > 0)
            {
                string seconds = pending.Dequeue();

                if (double.TryParse(
                        seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out double run)
                    && run > 0)
                {
                    read = read with { MeasureSeconds = run };
                }
                else
                {
                    // Refused rather than absorbed, because a measurement that silently became an
                    // ordinary run is one somebody waits on and then reads nothing from.
                    log.LogWarning(
                        "{Message}", $"--measure wants a number of seconds; '{seconds}' is not one");
                }

                continue;
            }

            if (ViewerHelp.IsHelp(argument))
            {
                read = read with { ShowHelp = true };
                continue;
            }

            if (argument == "--zoom" && pending.Count > 0)
            {
                string value = pending.Dequeue();

                if (Number(value) is { } zoom)
                {
                    read = read with { Zoom = zoom };
                    continue;
                }

                log.LogWarning("{Message}", $"--zoom {value} is not a number; ignoring it");
                continue;
            }

            // **Which player to watch, because otherwise there is no choosing.** The viewer
            // spectates whoever `SpectatorTarget.Choose` picks — the lowest entity index on a
            // playing team — and a match has eighteen players. Anything that happens to anybody else
            // is on screen for nobody, which made the off hand unviewable: z1800 carries six spies
            // with a watch drawn, and not one of them is ever the chosen target.
            if (argument == "--spectate" && pending.Count > 0)
            {
                string value = pending.Dequeue();

                // **A NAME is the useful spelling, and it is why this no longer refuses one.** The
                // owner: *"allow the input of a player name or id to first person cam a specific
                // player on boot"*. An entity index is a number nobody knows; a name is on the
                // scoreboard. Both are kept, and the demo's roster decides which this is — so the
                // text is carried through rather than parsed here, where there is no roster to ask.
                read = Whole(value) is { } entity
                    ? read with { Spectate = entity, SpectateWho = value }
                    : read with { SpectateWho = value };

                continue;
            }

            if (argument == "--tick" && pending.Count > 0)
            {
                string value = pending.Dequeue();

                if (Whole(value) is { } tick)
                {
                    tickAsked = true;
                    read = read with { ShotTick = tick };
                    continue;
                }

                // Not silent: a mistyped tick that quietly captures tick zero is a picture of the
                // wrong moment, which is worse than no picture.
                log.LogWarning("{Message}", $"--tick {value} is not a number; capturing tick 0");
                continue;
            }

            // **An unrecognised option is REPORTED, not filed as a demo** (B357). Everything that
            // reaches here becomes a path, so a mistyped or renamed flag was silently added to the
            // demo list, failed to open, and left the viewer sitting on no map with nothing said —
            // which is exactly what `--surface-colours` did, a name this program's own `--help`
            // advertised and this parser never accepted.
            //
            // A leading dash is the test rather than a list of known flags, because the list is
            // above and duplicating it here is the copy that drifts. A demo whose filename begins
            // with a dash is not a case this viewer needs to serve.
            //
            // **Its value goes with it, as `stuffcmds` skips it** (B828; FUN_1801683d0 asks `ParmValueByIndex` for every
            // `-flag`), so `-threads 4` opens no demo named `4`. Above Valve (`docs/ABOVE-VALVE.md`, the owner's picks): a
            // `.dem` or an existing folder is never a value, so `-novid a.dem` still opens it (B828 review 1, Fable, Sonnet).
            if (argument.StartsWith('-'))
            {
                string? value = pending.TryPeek(out string? next) && IsParmValue(next)
                    && !next.EndsWith(".dem", StringComparison.OrdinalIgnoreCase) && !IsFolderPath(next)
                    ? pending.Dequeue()
                    : null;

                log.LogWarning(
                    "{Message}",
                    $"'{argument}'{(value is null ? string.Empty : $" '{value}'")} is not an option this viewer knows; " +
                    "ignoring it. Run with --help for the list.");

                continue;
            }

            paths.Add(argument);
        }

        // A clip is a run of its own: each of these would end it early or begin it elsewhere.
        if (read.Movie is { } clip)
        {
            if (read.ShotPath is not null || read.MeasureSeconds is not null || tickAsked)
            {
                log.LogWarning("{Message}", "--movie runs alone; --shot, --measure and --tick beside it are ignored");
            }

            read = read with { ShotPath = null, MeasureSeconds = null, ShotTick = Math.Max(0, clip.From - ViewerSession.MovieLeadTicks) };
        }

        if (viewWidth is { } wide && viewHeight is { } high)
        {
            read = read with { View = (wide, high) };
        }
        else if (viewWidth is not null || viewHeight is not null)
        {
            log.LogWarning("{Message}", "-w and -h are a size together; one alone is ignored");
        }

        // **Say what came in, because "no demo" and "a demo that would not open" look identical
        // afterwards** (B401). A `--shot` run whose demo path never reached the window drew an
        // empty viewport and wrote a 12 KB picture of nothing, and the log said nothing about a
        // demo at all — so there was no way to tell a lost argument from a failed open without
        // attaching a debugger. One line separates them.
        log.LogInformation(
            "{Message}",
            paths.Count == 0
                ? "no demo was named on the command line"
                : $"{paths.Count} path(s) from the command line, first: {paths[0]}");

        return afterConfigs.Count == 0 ? read : read with { AfterConfigs = afterConfigs };

        // Whether tier0's `CCommandLine::ParmValueByIndex` (x64 0x180003230) gives this next argument as a value: unless it
        // starts with `+` or `-` (B824, B828).
        static bool IsParmValue(string next) => next.Length == 0 || next[0] is not ('+' or '-');

        // An existing folder written as a path, full or with a separator (B828 review 2, Sonnet, Fable, Grok): a bare word is
        // a TF2 value however it names a folder beside the viewer, so `-game tf` drops `tf` as TF2 does.
        static bool IsFolderPath(string next) =>
            (System.IO.Path.IsPathRooted(next) || next.AsSpan().IndexOfAny('\\', '/') >= 0) && System.IO.Directory.Exists(next);

        // Hands a line to the console, noting whether the console will refuse it (B830): the launch line is one `AddText`
        // buffer, which drops a command of 511 bytes or more and every later one (`commandbuffer.cpp:120-126, 242-243`), so
        // from there on nothing is stored early or logged as run either. Measuring each line alone measures the joined
        // buffer, because `GetNextCommandLength` (`:163-203`) ends a command at every line feed and starts each with its
        // quote and comment state cleared.
        // Returns whether the line's first command will run, which is the set the early store mirrors: the commands before a
        // refused one on the same line still run (B830 review 1, Sonnet).
        // The buffer fills as the line goes, so a line past its 8192 bytes is refused too (B834).
        bool Add(string line)
        {
            bool runs = false;

            if (!refused)
            {
                runs = ConfigConsole.Adds(line, ref queued, out bool whole);
                refused = !whole;
            }

            afterConfigs.Add(line);
            return runs;
        }

        // Hands one command to the console after the configs, `quoted` for the sidecar's `--set`, as `stuffcmds` pastes it
        // otherwise; and keeps what the line already did for a ConVar it names.
        void Assign(string command, string? value, bool quoted)
        {
            // A lone `+` (B824 review 1, Fable, Sonnet): `"%s %s\n"` with an empty name puts the value first on the line,
            // where the console runs it as the command; with no value the line is empty and runs nothing.
            if (command.Length == 0)
            {
                if (value is not null)
                {
                    _ = Add($" {value}");
                }

                return;
            }

            // A name alone, as `stuffcmds` pastes it when no value follows: the console runs it, or prints a ConVar's value.
            if (value is null)
            {
                if (Add(command))
                {
                    log.LogInformation("{Message}", $"{command} (from the command line, after the configs)");
                }

                return;
            }

            // The ConVar's own name, found in any case, for the store and both log lines (B791 reviews 10, 11).
            string own = Core.Net.EngineConVars.TryByConsoleName(command, out Core.Net.EngineConVar? declared) ? declared.Name : command;
            string line = quoted ? $"{own} \"{value}\"" : $"{own} {value}";

            // **What the console's set will hold, by the console's own parse of the line** (B824 reviews 1 and 2, Fable,
            // Sonnet): its first clause (`SourceConfig.Clauses`: `;` outside quotes, `//`) and that clause's `ArgS`
            // (`ConVarValue`, B823), or null when the clause has no argument and only prints. A guess from the value's text
            // missed a quoted `;`, a quoted `""` and a `//`. The console splits its buffer into lines first
            // (`BufferCommands`), so only the line up to the first line feed counts (B824 review 3, Fable). Only for what
            // the console sets; see the store below.
            int lineFeed = line.IndexOf('\n', StringComparison.Ordinal);
            string firstLine = lineFeed < 0 ? line : line[..lineFeed];
            string? held = SourceConfig.Clauses(firstLine) is [string first, ..] && SourceConfig.Tokens(first).Count > 1
                ? SourceConfig.ConVarValue(first)
                : null;

            // **`sv_cheats` and every cheat ConVar go to the console after the configs, in the line's order** (B718, B811):
            // the console's gate decides each cheat against `sv_cheats` as the configs and the line so far left it. None is
            // stored here (B811 review 2: storing the ones the line itself admitted let an earlier deferred set of the same
            // ConVar win over a later admitted one).
            // A line the console refuses at its first command is neither stored nor logged as run (B830 review 1, Fable): TF2
            // prints only its `Command too long` line, which the console logs.
            if (!Add(line))
            {
                return;
            }

            if (own == CheatsConVar)
            {
                if (held is not null)
                {
                    cheats = ConfigConsole.CheatsAllowed(held);
                }

                log.LogInformation("{Message}", $"{CheatsConVar} {value} (from the command line, after the configs)");
                return;
            }

            if (ViewerSettings.IsCheat(own))
            {
                // A replicated cheat is the server's: the console's client sets never take it and the settings hold no copy
                // (B811 review 1, Sonnet; review 3, Fable), so its readers keep the demo's own server value (B818). Refused
                // with TF2's line against the line's own `sv_cheats`, as before; and the line is handed on either way, as
                // `stuffcmds` pastes it, so the rest of a line of several statements still runs (B824 review 1, Fable).
                if (declared is { Replicated: true })
                {
                    if (!cheats)
                    {
                        log.LogInformation(
                            "{Message}", $"Can't use cheat cvar {own} in multiplayer, unless the server has sv_cheats set to 1.");
                    }

                    return;
                }

                log.LogInformation("{Message}", $"{own} {value} (from the command line, after the configs)");
                return;
            }

            // **Stored now for what reads the launch before the console runs, and run after the configs too** (B816): a
            // config's `fps_max 123` must not beat a launch `+fps_max 60`. Stored whatever the name, as before: the viewer's
            // own settings (`cl_game_folder`, `cl_screenshot_folder`) are no engine ConVar, so the console takes none of
            // them and this is their only route (B824 review 1, Sonnet); an unknown name is ignored by the settings (D69). A
            // declared ConVar stores what the console's set will hold; the viewer's own setting stores its value whole, as
            // before, since the console never reads it: a folder may hold a `;` (B824 review 2, Fable).
            if (declared is null)
            {
                // Its quotes go as a console set drops them from its `ArgS`: one leading `"`, then one trailing `"` if it
                // began with one (B831 review 1, Fable; `engine.dll` build 1007 FUN_180178310, B823). Nothing else of the
                // set's trim, since no console reads it.
                string whole = value.StartsWith('"') ? value[1..] : value;
                whole = value.StartsWith('"') && whole.EndsWith('"') ? whole[..^1] : whole;
                read = read with { Settings = read.Settings.Set(own, whole) };
            }
            else if (held is not null)
            {
                read = read with { Settings = read.Settings.Set(own, held) };
            }

            log.LogInformation("{Message}", $"{own} {value} (from the command line, after the configs)");
        }
    }

    /// <summary>The sidecar's own route for a ConVar: <c>--set name value</c> (B824).</summary>
    public const string SetOption = "--set";

    /// <summary>The ConVar the cheat gate reads.</summary>
    private const string CheatsConVar = "sv_cheats";

    /// <summary>A number as the command line spells it, or null.</summary>
    /// <remarks>Invariant culture: a launch option is not localised, and "1,5" is not 1.5 here.</remarks>
    private static float? Number(string value) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float read)
            ? read
            : null;

    /// <summary>A whole number as the command line spells it, or null.</summary>
    private static int? Whole(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int read)
            ? read
            : null;
}
