using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Every model the HUD's panels ask to load over a demo's playback, against the level's preload list (B779, B812).</summary>
/// <remarks>
/// **The output-level check for "a model only a panel draws is packed through the world's set".** The set's loader is the
/// level's preload (`MapAssets.Geometry`, a lookup over `DemoModels.Needed`), so a panel model missing from that list never
/// loads. This runs the production HUD (`VguiHud`, over `GameContent.HudArchives` with no HUD chosen — the stock files, as
/// the preload reads them) over the demo — the state `HudStates.For` reads at each sampled tick and the events the viewer's
/// feed delivers — with a model cache that records each `LoadMdl` and answers only what `DemoModels.Needed(timeline, game)`
/// lists, as production's loader would. It reports the paths asked, and those the preload does not hold.
///
/// **"Held" means LISTED, not loaded**: the cache answers from the list alone and reads no file, so a listed path whose
/// `.mdl` is absent or unreadable still counts as held here. Whether the listed models load is the level load's own check.
///
/// **Controls, asserted (the run throws when one fails)**:
/// <list type="bullet">
/// <item>a class model (`PlayerClassModels.Model` of a class the local player had — not any `models/player/` path, which
/// a worn item's is too) is asked and held on any demo whose local player has a class — else the HUD never painted the
/// class panel's model and the census measured nothing;</item>
/// <item>a path no list names is answered missing — else the cache answers everything and "held" means nothing;</item>
/// <item>every path the HUD asked is listed — a MISSING path is the defect itself;</item>
/// <item>`Needed` and `ToPack` agree on every path the HUD asked, in both directions (B195).</item>
/// </list>
///
/// **Layout census**: every `.res` the HUD read during the run is walked for model blocks, and any file with one outside
/// `HudPanelModels.Layouts` fails the run — the list of layouts is measured each run rather than trusted. It also times the
/// level's two lists as a load runs them — a fresh timeline each run, `Needed` walking and `ToPack` taking the held walk —
/// and the carried-item walk alone, each a warm median of three.
/// <code>
///   hud-model-loads "F:/SteamLibrary/steamapps/common/Team Fortress 2/tf/tf2-2026-pub-pov-clean.dem" [stride] [from]
/// </code>
/// `from` opens the demo part way (B873 review 13c): a first open at its first tick plays the first 99 commands' events
/// in played frames, so only an open past them replays them in a skip's first read loop, which the control splits out.
/// </remarks>
public sealed class HudModelLoadsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "hud-model-loads";

    /// <inheritdoc/>
    public string Summary => "every model the HUD's panels ask to load over a demo, against the level's preload, and a back skip's first loop: hud-model-loads <demo> [stride] [from] [backTo]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1)
        {
            output.WriteLine("usage: hud-model-loads <demo> [stride] [from] [backTo]");
            return;
        }

        // One frame a tick by default: the production cadence at the tick rate (B873 review 12, item 12), where every frame's
        // events hear the frame before's flags. A stride skips the renders the events between would have heard.
        int stride = arguments.Count >= 2 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 1;
        GameContent game = ProbeInstall.Game(output);
        game.ChosenHud = null;
        GameArchives archives = game.HudArchives;
        // Built with the install's facts, as the viewer builds it (B873 review 11, item 10): without them the timeline computes
        // no vision flags at all, and every event resolved 0 — the control below caught it.
        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(arguments[0]), game);

        // The level's two lists as a load runs them (review 21 item 6, one method): a FRESH timeline each run, so `Needed`
        // walks the carried items as a load's does and `ToPack` takes the held walk; one discarded warm-up, then the median
        // of three of `Needed`, of `ToPack`, and of the two together. The walk alone is timed the same way.
        HashSet<string> needed = DemoModels.Needed(timeline, game);
        HashSet<string> toPack = DemoModels.ToPack(timeline, game);
        System.Diagnostics.Stopwatch clock = new();
        List<(double Needed, double ToPack, double Walk)> runs = [];
        HashSet<string> carried = new(StringComparer.OrdinalIgnoreCase);
        byte[] demoBytes = File.ReadAllBytes(arguments[0]);

        for (int run = 0; run < 4; run++)
        {
            DemoTimeline fresh = ProbeInstall.Timeline(demoBytes, game);
            clock.Restart();
            DemoModels.Needed(fresh, game);
            double neededRun = clock.Elapsed.TotalMilliseconds;
            clock.Restart();
            DemoModels.ToPack(fresh, game);
            double toPackRun = clock.Elapsed.TotalMilliseconds;
            carried.Clear();
            clock.Restart();

            if (game.Weapons.Items is { } walkSchema)
            {
                DemoModels.AddCarriedItemModels(fresh.Frames.SelectMany(static frame => frame.Players), walkSchema, carried);
            }

            double walkRun = clock.Elapsed.TotalMilliseconds;

            if (run > 0)
            {
                runs.Add((neededRun, toPackRun, walkRun));
            }
        }

        static double Median(IEnumerable<double> values) => values.Order().ElementAt(1);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"warm medians of 3, fresh timeline each: Needed {Median(runs.Select(r => r.Needed)):F1} ms ({needed.Count} models, walks), " +
            $"ToPack {Median(runs.Select(r => r.ToPack)):F1} ms ({toPack.Count}, takes the held walk), both " +
            $"{Median(runs.Select(r => r.Needed + r.ToPack)):F1} ms; the carried-item walk alone {Median(runs.Select(r => r.Walk)):F1} ms " +
            $"({carried.Count} paths); {timeline.Frames.Count} frames"));

        AskedCache cache = new(needed);
        ItemSchema? items = game.Weapons.Items;
        AttributeHooks? hooks = items is null ? null : new AttributeHooks(items);
        HashSet<string> resRead = new(StringComparer.OrdinalIgnoreCase);
        byte[]? Read(string path)
        {
            if (path.EndsWith(".res", StringComparison.OrdinalIgnoreCase))
            {
                resRead.Add(path);
            }

            return archives.Read(path);
        }

        TfWeaponData scripts = new(archives.Read);
        VguiSurfaceHost host = new(Read, archives.FullPathOnDisk, new NoFonts(), _ => (64, 64));
        VguiHud hud = new(host, cache);

        hud.Viewport.Scripts = scripts;
        hud.Viewport.ClassModels = game.Classes;
        hud.Viewport.Items = items;
        hud.Viewport.Weapons = game.Weapons;
        hud.Viewport.PaintKits = archives.Read(PaintKitDefinitions.FilePath) is { } kits ? PaintKitDefinitions.Read(kits) : null;

        if (hooks is not null)
        {
            hud.Viewport.PlayerAttribute = hooks.OnPlayer;
            hud.Viewport.WeaponAttribute = hooks.OnItem;
        }

        HudEventFeed feed = new();
        string map = Path.GetFileNameWithoutExtension(arguments[0]);

        // The flags production resolves with, carried from production's own presenter (B873 review 11, item 10; B243): each
        // frame is shown as the viewer shows it, and its events take the presenter's `VisionHeld`, never one rebuilt here.
        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(timeline),
        };
        // **The control for the flags** (B873 review 11, item 10): the same frames through a second production presenter whose
        // watcher has `tf_spectate_pyrovision` on — a SourceTV recording's local player is a spectator, so from his first
        // render every event must resolve with Pyro (`c_tf_player.cpp:8080-8087`). An instrument that reads 0 there is broken.
        MomentPresenter control = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(timeline) { WatcherConVar = name => name == "tf_spectate_pyrovision" ? "1" : null },
        };
        HudEventFeed controlFeed = new();
        SortedDictionary<int, int> flagCounts = [];
        SortedDictionary<int, int> controlCounts = [];

        // The control's events split at the first render (B873 review 12, item 12): a first open's first read loop hears the
        // loading plaque, which has no local player (0, `cdll_util.cpp:95-97`); every later event hears a render that had
        // the spectator, so Pyro (`c_tf_player.cpp:8080-8087`).
        SortedDictionary<int, int> controlFirstLoop = [];
        int? spectatorFrom = null;
        int frames = 0;
        int local = 0;
        int withClass = 0;
        HashSet<int> classesSeen = [];

        int from = arguments.Count >= 3 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : timeline.FirstTick;

        for (int tick = from; tick <= timeline.LastTick; tick += stride)
        {
            (bool reset, IReadOnlyList<SceneGameEvent> crossed, IReadOnlyList<SceneUserMessage> messages) = feed.Advance(timeline, tick);
            HudState state = HudStates.For(timeline, tick, scripts, hooks);

            // The watcher's ConVars at their engine defaults, as a fresh config has them (`cl_hud_playerclass_use_playermodel`
            // "1" draws the class panel's model).
            state = state with { ConVars = state.ConVars with { Client = WatcherDefault } };

            host.BeginFrame(1920, 1080);
            MomentView view = new(CurrentTick: tick, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f);
            // One host frame a show, as the viewer's loop opens and closes one around each drawn frame.
            presenter.HostFrame(true);
            presenter.Show(tick, view);
            presenter.HostFrame(false);
            IReadOnlyList<HudGameEvent> heard = HudEventFeed.ResolveFrame(timeline, crossed, map, reset, feed.ResetFrom, feed.ReloadedFrom, presenter.Source, presenter.VisionHeld);
            hud.Frame(state, heard, reset, messages);

            // Each event's flags as production resolved them — the value the HUD was handed (B243).
            foreach (int flags in heard.Select(fired => fired.LocalVisionFlags))
            {
                flagCounts[flags] = flagCounts.GetValueOrDefault(flags) + 1;
            }

            (bool controlReset, IReadOnlyList<SceneGameEvent> controlCrossed, _) = controlFeed.Advance(timeline, tick);
            control.HostFrame(true);
            control.Show(tick, view);
            control.HostFrame(false);

            foreach (HudGameEvent fired in HudEventFeed.ResolveFrame(timeline, controlCrossed, map, controlReset, controlFeed.ResetFrom, controlFeed.ReloadedFrom, control.Source, control.VisionHeld))
            {
                bool firstLoop = controlReset && controlFeed.ResetFrom is null && controlFeed.ReloadedFrom is null && fired.Event.Read <= LocalVisionHistory.SkipBatchCommands;
                SortedDictionary<int, int> counts = firstLoop ? controlFirstLoop : controlCounts;
                counts[fired.LocalVisionFlags] = counts.GetValueOrDefault(fired.LocalVisionFlags) + 1;
            }

            // The control's own computation: the first frame whose render had a spectator local player to apply the cvar to.
            if (spectatorFrom is null && (control.VisionDrawn?.Vision & VisionModels.PyroFlag) != 0)
            {
                spectatorFrom = tick;
            }

            frames++;
            local += state.HasLocalPlayer ? 1 : 0;
            if (state.HasLocalPlayer && state.Player(state.LocalIndex) is { PlayerClass: > 0 and var playerClass })
            {
                withClass++;
                classesSeen.Add(playerClass);
            }
        }

        // **The back skip's first loop on real bytes** (B873 review 14, item 2): a first open's first loop answers the plaque's
        // `default` whatever the instrument, so a 0 there checks a constant. A rewind's does not: the reload's plaque renders
        // over the state the viewer left (`SCR_BeginLoadingPlaque`, engine.dll `0x1800e9ba0`), which after the control's
        // forward pass is the spectator under `tf_spectate_pyrovision` — Pyro. Driven through production's route: a
        // `SkipWalk` from the file's start, each batch's HUD resolved BEFORE its show as `RunSkipFrame` runs them
        // (`FramePresenter.Seek.cs`, `_skipHudFrame` then `ShowOnly`), the batch shown with the commands its loop read.
        int backTo = arguments.Count >= 4 ? int.Parse(arguments[3], CultureInfo.InvariantCulture) : timeline.FirstTick + ((timeline.LastTick - timeline.FirstTick) / 2);
        SortedDictionary<int, int> backFirstLoop = [];
        SortedDictionary<int, int> backLater = [];
        int? backReloadedFrom = null;
        SkipWalk walk = new(timeline, from: null, timeline.FirstTick, backTo, backTo);
        MomentView backView = new(CurrentTick: backTo, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f);

        control.Jump();
        control.ShowsSkipFrames = true;

        // `_skipFrameVision.Held` (`FramePresenter.Seek.cs`): the flags drawn when the host frame opened, which every batch's
        // events in that frame resolve with (B873 review 15, Fable) — `VisionDrawn` before the frame's show, not `VisionHeld`,
        // which is one render older.
        void BackFrame(int through, int? reads, VisionFrame? held)
        {
            (bool backReset, IReadOnlyList<SceneGameEvent> backCrossed, _) = controlFeed.Advance(timeline, through);
            backReloadedFrom ??= controlFeed.ReloadedFrom;

            foreach (HudGameEvent fired in HudEventFeed.ResolveFrame(timeline, backCrossed, map, backReset, controlFeed.ResetFrom, controlFeed.ReloadedFrom, control.Source, held))
            {
                SortedDictionary<int, int> counts = fired.Event.Read <= LocalVisionHistory.SkipBatchCommands ? backFirstLoop : backLater;
                counts[fired.LocalVisionFlags] = counts.GetValueOrDefault(fired.LocalVisionFlags) + 1;
            }

            control.SkipReads = reads;
            control.Show(through, backView with { CurrentTick = through });
        }

        List<(int Through, int Reads)> batches = [];

        while (walk.NextThrough() is { } through)
        {
            batches.Add((through, walk.Read));
        }

        // One batch a host frame, then the landing in a host frame of its own: production's `Land` runs two `StepWalk` steps
        // after the last batch (`FramePresenter.Seek.cs`, Frames to Decals, then `Land`), so with a budget of a batch or two a
        // frame it lands in a later host frame, holding the last batch's render (B873 review 16, Fable). One batch a host frame
        // is one grouping `DemoSkip.BatchesThisFrame` gives (a short frame); a longer frame reads several in one host frame,
        // whose events then hear the render before that frame (review 16, Sonnet) — the first loop's plaque either way.
        foreach ((int through, int? reads) in batches.Select(static batch => (batch.Through, (int?)batch.Reads)).Append((backTo, null)))
        {
            control.HostFrame(true);
            BackFrame(through, reads, control.VisionDrawn);
            control.HostFrame(false);
        }

        control.ShowsSkipFrames = false;

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"back skip to {backTo} (reloaded from {backReloadedFrom?.ToString(CultureInfo.InvariantCulture) ?? "none"}), control: first loop " +
            $"{string.Join(", ", backFirstLoop.Select(pair => $"{pair.Key}: {pair.Value}"))} (none when empty), after it " +
            $"{string.Join(", ", backLater.Select(pair => $"{pair.Key}: {pair.Value}"))}"));

        TfPlayerModelPanel classPanel = hud.PlayerStatus.PlayerClass.PlayerModelPanel;

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"frames with a local player: {local}, of them with a class: {withClass}; class panel: class {classPanel.CurrentClassIndex}, model '{classPanel.ModelName}', " +
            $"shown {classPanel.Visible}, class element shown {hud.PlayerStatus.PlayerClass.Visible}; recorder {timeline.RecorderEntityIndex}"));
        output.WriteLine($"HUD layout models (HudPanelModels): {string.Join(", ", HudPanelModels.Named(archives.Read))}");
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{frames} HUD frames, every {stride} ticks; preload list {needed.Count} models; asked {cache.Asked.Count} distinct paths, " +
            $"{cache.Asked.Keys.Count(path => !needed.Contains(path))} not listed in the preload (held = listed, not loaded)"));

        // The layout census: every `.res` the HUD read, walked for model blocks.
        List<string> withModels = [.. resRead.Order(StringComparer.OrdinalIgnoreCase).Where(res => HudPanelModels.Named(archives.Read, [res]).Count > 0)];
        List<string> outside = [.. withModels.Where(res => !HudPanelModels.Layouts.Contains(res, StringComparer.OrdinalIgnoreCase))];
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"layout census: {resRead.Count} .res files read, {withModels.Count} with model blocks: {string.Join(", ", withModels)}; outside Layouts: {outside.Count}"));

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"events heard, by the vision flags they resolved with: {string.Join(", ", flagCounts.Select(pair => $"{pair.Key}: {pair.Value}"))}; " +
            $"control (tf_spectate_pyrovision 1): first open's first loop {string.Join(", ", controlFirstLoop.Select(pair => $"{pair.Key}: {pair.Value}"))}" +
            $" (none when empty), after it {string.Join(", ", controlCounts.Select(pair => $"{pair.Key}: {pair.Value}"))}; " +
            $"the control first drew Pyro at tick {spectatorFrom?.ToString(CultureInfo.InvariantCulture) ?? "never"} (first tick {timeline.FirstTick})"));

        // The controls.
        List<string> failed = [];

        // **The flags' control** (B873 review 12, item 12): where the cvar can apply — a SourceTV recording whose spectator
        // the first render already had — every event after the first open's first loop must resolve with Pyro, every event
        // inside it with 0, and an empty run proves nothing. Fable F9, Sonnet F10, GLM F3: "some Pyro" passed a broken
        // instrument that resolved most events 0.
        if (timeline.IsSourceTv)
        {
            if (controlCounts.Count == 0)
            {
                failed.Add("the control: no event after the first loop, so the flags were never tested");
            }
            else if (controlCounts.Keys.Any(flags => (flags & VisionModels.PyroFlag) == 0))
            {
                failed.Add($"the control: {controlCounts.Where(pair => (pair.Key & VisionModels.PyroFlag) == 0).Sum(pair => pair.Value)} events after the first loop resolved without Pyro");
            }

            if (controlFirstLoop.Keys.Any(flags => flags != 0))
            {
                failed.Add("the control: an event in a first open's first loop resolved non-zero (the plaque has no local player)");
            }

            // The back skip's reload: the plaque is the pre-rewind spectator's, so every first-loop event hears Pyro.
            if (backReloadedFrom is null)
            {
                failed.Add("the control: the back skip did not reload, so its first loop was never a rewind's");
            }

            // An empty first loop checked nothing (B873 review 15, Sonnet): an empty search needs a control.
            if (backFirstLoop.Count == 0)
            {
                failed.Add("the control: the back skip's first loop heard no event, so the rewind's plaque was never tested");
            }

            if (backFirstLoop.Keys.Any(flags => (flags & VisionModels.PyroFlag) == 0) || backLater.Keys.Any(flags => (flags & VisionModels.PyroFlag) == 0))
            {
                failed.Add("the control: an event of the back skip resolved without Pyro (the reload's plaque is the pre-rewind state)");
            }
        }

        if (outside.Count > 0)
        {
            failed.Add($"layouts with model blocks outside HudPanelModels.Layouts: {string.Join(", ", outside)}");
        }

        // The class model itself, from the class script (`PlayerClassModels.Model`) — not any `models/player/` path, which a
        // worn item's model also is (review 21 item 7).
        List<string> classModels = [.. classesSeen.Select(seen => game.Classes?.Model(seen)).OfType<string>()];

        if (withClass > 0 && !classModels.Any(model => cache.Asked.ContainsKey(model) && needed.Contains(model)))
        {
            failed.Add($"the local player had a class ({string.Join(", ", classesSeen)}), and none of its class models " +
                $"({string.Join(", ", classModels)}) was asked and held: the HUD painted no class model panel");
        }

        // **A path the HUD asked and the preload does not list fails the run** (review 21 item 8): it is the defect this
        // probe exists to find, not a line to read past.
        List<string> unlisted = [.. cache.Asked.Keys.Where(path => !needed.Contains(path))];

        if (unlisted.Count > 0)
        {
            failed.Add($"asked paths the preload does not list: {string.Join(", ", unlisted)}");
        }

        const string Unlisted = "models/probe/never_listed.mdl";
        bool unlistedAnswered = cache.LoadMdl(Unlisted) is not null;
        cache.Asked.Remove(Unlisted);
        cache.FirstAsker.Remove(Unlisted);

        if (unlistedAnswered || needed.Contains(Unlisted))
        {
            failed.Add("an unlisted path was answered: the cache does not discriminate");
        }

        List<string> heldNotPacked = [.. cache.Asked.Keys.Where(path => needed.Contains(path) && !toPack.Contains(path))];

        if (heldNotPacked.Count > 0)
        {
            failed.Add($"asked paths Needed lists and ToPack does not (B195): {string.Join(", ", heldNotPacked)}");
        }

        // And the other direction: a path packed and not loaded draws nothing (B195).
        List<string> packedNotHeld = [.. cache.Asked.Keys.Where(path => toPack.Contains(path) && !needed.Contains(path))];

        if (packedNotHeld.Count > 0)
        {
            failed.Add($"asked paths ToPack lists and Needed does not (B195): {string.Join(", ", packedNotHeld)}");
        }

        // The models that passed, not every one the classes name: the check is "any", so say which did (review 22 item 6).
        List<string> heldClassModels = [.. classModels.Where(model => cache.Asked.ContainsKey(model) && needed.Contains(model))];
        string classControl = withClass > 0
            ? $"{string.Join(", ", heldClassModels)} asked and held, of {string.Join(", ", classModels)}"
            : "NOT APPLICABLE (no frame's local player has a class)";
        output.WriteLine(failed.Count == 0
            ? $"controls: class model {classControl}, unlisted path missing, every asked path listed, both lists agree on every ask, " +
              "no layout outside Layouts"
            : "CONTROLS FAILED: " + string.Join("; ", failed));

        foreach ((string path, int asks) in cache.Asked)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {(needed.Contains(path) ? "held   " : "MISSING")} {asks,6} asks  {path}"));

            if (needed.Contains(path))
            {
                continue;
            }

            // What the preload holds under a like name, and who asked: the lead for why the list missed it.
            string stem = Path.GetFileNameWithoutExtension(path).Replace("c_", string.Empty, StringComparison.Ordinal);

            foreach (string near in needed.Where(held => held.Contains(stem, StringComparison.OrdinalIgnoreCase)))
            {
                output.WriteLine($"           preload has {near}");
            }

            output.WriteLine($"           first asked by {cache.FirstAsker.GetValueOrDefault(path) ?? "?"}");

            // The carried items whose panel model would be this path, as the preload's walk resolves them.
            if (items is null)
            {
                continue;
            }

            HashSet<(int, ulong)> reported = [];

            foreach (ScenePlayer player in timeline.Frames.SelectMany(frame => frame.Players))
            {
                foreach (SceneItem item in (player.Items ?? []).Concat(player.DisguiseWeaponItem is { } disguise ? [disguise] : []))
                {
                    if (item.DefinitionIndex is not { } definition || !reported.Add((definition, item.ItemId)))
                    {
                        continue;
                    }

                    TfItemView? view = TfItemView.From(item, items);
                    string? spy = view is null ? null : TfPlayerModelPanel.DisplayModel(items, view, 8, player.Team ?? 0);

                    if (spy?.Contains(stem, StringComparison.OrdinalIgnoreCase) == true || items.PlayerDisplayModel(definition, 8, 0, 0)?.Contains(stem, StringComparison.OrdinalIgnoreCase) == true)
                    {
                        output.WriteLine($"           carried def {definition} item {item.ItemId} view {(view is null ? "none" : "made")} panel model '{spy}'");
                    }
                }
            }
        }

        if (failed.Count > 0)
        {
            throw new InvalidOperationException("hud-model-loads: " + string.Join("; ", failed));
        }
    }

    /// <summary>A ConVar's engine default, or null for one not declared.</summary>
    private static string? WatcherDefault(string name) =>
        Tf2DemoSalvage.Core.Net.EngineConVars.TryByName(name, out Tf2DemoSalvage.Core.Net.EngineConVar? declared) ? declared.Default : null;

    /// <summary>The level's loader as production has it: answers only the preload's paths; records every ask.</summary>
    private sealed class AskedCache(HashSet<string> needed) : IMdlCache
    {
        private static readonly float[] Identity = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f];

        private static readonly PropModels.ModelFrames Frames = new(
            [], new Dictionary<int, (int, int, float)>(), [], [], Skinned: OneBone());

        private readonly HashSet<string> _loaded = new(StringComparer.OrdinalIgnoreCase);

        public SortedDictionary<string, int> Asked { get; } = new(StringComparer.OrdinalIgnoreCase);

        public PropModels.ModelFrames? FindMdl(string path) => _loaded.Contains(path) ? Frames : null;

        /// <summary>The first frames of the stack that asked for each path, for a miss's lead.</summary>
        public Dictionary<string, string> FirstAsker { get; } = new(StringComparer.OrdinalIgnoreCase);

        public PropModels.ModelFrames? LoadMdl(string path)
        {
            Asked[path] = Asked.GetValueOrDefault(path) + 1;

            if (!needed.Contains(path) && !FirstAsker.ContainsKey(path))
            {
                FirstAsker[path] = string.Join(" < ", new System.Diagnostics.StackTrace().GetFrames().Skip(1).Take(5)
                    .Select(frame => frame.GetMethod() is { } method ? $"{method.DeclaringType?.Name}.{method.Name}" : "?"));
            }

            if (needed.Contains(path))
            {
                _loaded.Add(path);
            }

            return FindMdl(path);
        }

        public int FindBodygroup(string modelPath, string group) => -1;

        public int SetBodygroup(string modelPath, int group, int value, int body) => body;

        private static PropModels.SkinnedModel OneBone()
        {
            List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
                [(0, [new StudioSequence(Animation: 0, Flags: 0, Label: "idle", Blend: null, Activity: "idle", ActivityWeight: 1)])];

            return new PropModels.SkinnedModel(
                Bones:
                [
                    new StudioBone(
                        Name: "root",
                        Parent: -1,
                        Position: (0f, 0f, 0f),
                        Rotation: (0f, 0f, 0f, 1f),
                        PoseToBone: Identity,
                        Flags: ~0),
                ],
                Models: [[]],
                Sequences: StudioSequenceTable.Merge(groups),
                Groups: groups,
                PoseParameters: [],
                MasterPose: []);
        }
    }
}
