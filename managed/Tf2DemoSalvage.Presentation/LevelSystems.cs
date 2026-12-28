using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.GameSystems;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Tells every system about a newly-read level, and about the one being torn down.</summary>
/// <remarks>
/// **This was the wiring half of <c>MainForm.ReadMap</c> and all of <c>ClearMap</c>'s system half**
/// (B188, D90). Its line count was the least interesting thing about it: almost none of it read a
/// map — <see cref="LoadedMap.Read"/> already did that — and the rest told six collaborators about
/// the result, one statement each. **That is exactly the class of code B193 and B196 keep breaking**:
/// a system that stops being told does not fail, it keeps answering with whatever it last held.
///
/// **Valve's shape, and its name.** `LevelInitPreEntityAllSystems( pMapName )`
/// (`game/shared/igamesystem.h:77`) walks a LIST of registered systems and lets each initialise
/// itself. So does this. A new system is added by implementing <see cref="IGameSystem"/> and
/// appearing in the list, not by finding every place a level is loaded.
///
/// **Only three of our types are game systems, and checking that was the point.** Valve models the
/// renderables-list builder as one — `IClientLeafSystem : IClientLeafSystemEngine, IGameSystemPerFrame`
/// (`clientleafsystem.h:135`) — along with `C_SoundscapeSystem` and `CSoundEmitterSystem`. It does
/// NOT model model-geometry or the sound cache that way: `IVModelInfo` and `IEngineSound` are plain
/// `abstract_class` interfaces, set up once at init. So <see cref="EntityModelSet"/> and
/// <see cref="SoundCache"/> are configured here rather than walked, which is why their sources are
/// settable properties in the first place.
///
/// **The payload is assigned outside the walk, because Valve's hooks carry none.**
/// `LevelInitPreEntity()` takes no parameters; a system pulls what it needs from globals, and we
/// have none. So `Load` hands each system its data explicitly and THEN walks the list — the walk
/// carries the lifecycle, the assignments carry the level.
/// </remarks>
public sealed class LevelSystems
{
    private readonly MomentScene _moment;
    private readonly EntityModelSet _models;
    private readonly SoundCache _sounds;
    private readonly SoundscapeSystem _soundscape;

    /// <summary>The emitter, whose script table the install supplies.</summary>
    private readonly SoundPresenter _sound;

    private readonly ILoggerFactory _loggers;
    private readonly ILogger _audio;
    private readonly IReadOnlyList<IGameSystem> _systems;

    /// <summary>The appearance holder, told the install as soon as one is opened.</summary>
    private readonly PlayerAppearances _appearances;

    /// <summary>The install, once located. Null until the first map read.</summary>
    /// <remarks>
    /// **It is a field here and was a field in the window** (B188, D90). B208 made the content an
    /// ARGUMENT to <see cref="Load"/> so a wrong precache order would have nothing to pass, and that
    /// stays true: <see cref="Install"/> hands the value back rather than letting `Load` reach for
    /// this. What moved is only the question of who opens it and when.
    /// </remarks>
    private GameContent? _game;

    /// <summary>The install's sound scripts, which each level's overrides are laid over and cleared from (B485).</summary>
    private SoundScriptCatalog? _installScripts;

    /// <summary>Binds the systems that will be told about levels.</summary>
    /// <param name="moment">The scene rebuilt for each tick; Valve's client leaf system.</param>
    /// <param name="models">The packed entity geometry; Valve's <c>modelinfo</c>, not a system.</param>
    /// <param name="sounds">The sample cache; Valve's <c>enginesound</c>, not a system.</param>
    /// <param name="soundscape">The ambience system.</param>
    /// <param name="sound">The sound emitter.</param>
    /// <param name="appearances">The player appearance, whose install half is set here.</param>
    /// <param name="loggers">Where each system's own log goes.</param>
    /// <exception cref="ArgumentNullException">A collaborator is null.</exception>
    /// <remarks>
    /// **Every collaborator is required.** A null one is a system that silently stops being told,
    /// which is the failure this type exists to prevent — so it is refused at construction, the
    /// earliest point at which the caller still has a stack that names the mistake.
    /// </remarks>
    public LevelSystems(
        MomentScene moment,
        EntityModelSet models,
        SoundCache sounds,
        SoundscapeSystem soundscape,
        SoundPresenter sound,
        PlayerAppearances appearances,
        ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(moment);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(sounds);
        ArgumentNullException.ThrowIfNull(soundscape);
        ArgumentNullException.ThrowIfNull(sound);
        ArgumentNullException.ThrowIfNull(appearances);
        ArgumentNullException.ThrowIfNull(loggers);

        _appearances = appearances;
        _moment = moment;
        _models = models;
        _sounds = sounds;
        _soundscape = soundscape;
        _sound = sound;
        _loggers = loggers;
        _audio = loggers.CreateLogger("audio");

        // The registered list, in the order the engine would have added them. `EntityModelSet` and
        // `SoundCache` are absent on purpose — see the note on the type.
        //
        // The emitter is walked like every other system; it is ALSO a field only because the install supplies
        // its script table (`OpenGame`).
        _systems = [moment, soundscape, sound];
    }

    /// <summary>The systems this walks, in registration order.</summary>
    /// <remarks>
    /// Exposed so a test can assert WHICH systems are registered rather than only that a load ran.
    /// A system quietly dropped from the list is the exact regression this type exists to prevent,
    /// and a count is the only thing that notices it.
    /// </remarks>
    public IReadOnlyList<IGameSystem> Systems => _systems;

    /// <summary>Tells the systems about a newly-opened game install.</summary>
    /// <param name="game">What the install provides.</param>
    /// <exception cref="ArgumentNullException"><paramref name="game"/> is null.</exception>
    /// <remarks>
    /// **Once per process, on the first map read rather than at startup — and the reason recorded
    /// here was the wrong one until 2026-08-26.** It said the archives are slow to open and a viewer
    /// with no demo needs none of it: true, and not what decides it. The owner's constraint is that
    /// *"the user has to point us to their tf2 folder before we can do anything"*, so the install is
    /// not deferred because it is expensive, it is deferred because it is **not yet knowable**. That
    /// lateness is also why <see cref="DemoAppearance"/> has to build lazily.
    ///
    /// The distinction decides whether this is a candidate for being made eager. It is not.
    ///
    /// **The soundscape catalog is null when there are no archives, not empty.** An empty catalog
    /// would claim the install HAS no soundscapes, which is a statement about TF2 rather than about
    /// whether we could read it.
    /// </remarks>
    public void OpenGame(GameContent game) => Publish(Opened.Of(game, _audio));

    /// <summary>TF2's mix groups, the install's (B1019), or null before one or where its script is missing.</summary>
    /// <remarks>Once an install, not once a level: the engine loads the script at sound init (engine.dll FUN_18002c300).</remarks>
    public SoundMixer? SoundMixer { get; private set; }

    /// <summary>TF2's room effect with the install's presets (B1020), or null before one or where its script is missing; once an install, as the mix groups.</summary>
    public RoomEffect? Room { get; private set; }

    /// <summary>An install read and its catalogs loaded, not yet handed to anything the frame reads (B603).</summary>
    /// <param name="Game">The install.</param>
    /// <param name="Soundscapes">Its soundscape catalog, or null with no archives.</param>
    /// <param name="Scripts">Its soundscripts, or null with no archives.</param>
    /// <param name="Mixer">Its mix groups, or null with no archives or no readable script.</param>
    /// <param name="Room">Its room effect, or null with no archives or no readable presets.</param>
    private sealed record Opened(GameContent Game, SoundscapeCatalog? Soundscapes, SoundScriptCatalog? Scripts, SoundMixer? Mixer, RoomEffect? Room)
    {
        /// <summary>The slow half, which touches nothing the frame reads, so a worker can run it.</summary>
        public static Opened Of(GameContent game, ILogger audio)
        {
            ArgumentNullException.ThrowIfNull(game);

            // **The weapon scripts before play** (B595 part 6): `C_World::Precache` (c_world.cpp:161-176) reads every
            // registered weapon's script at each level's load. The scripts are the install's, so they are read here, as
            // the install arrives on the first map read, and a later level's precache would read nothing new.
            game.MuzzleFlashes.Precache();

            // Built inside the gate, before the install escapes: the property is a plain lazy field, and the decode
            // worker and a synchronous load can both read it (Fable review).
            _ = game.ClassAnimation;

            // Null when there are no archives, not empty, for all four.
            return game.Archives.IsEmpty
                ? new Opened(game, null, null, null, null)
                : new Opened(
                    game,
                    SoundscapeCatalog.Load(game.Archives.Read),
                    SoundScriptCatalog.Load(game.Archives.Read),
                    SoundMixer.Load(game.Archives.Read, audio),
                    RoomEffect.Load(game.Archives.Read, audio));
        }
    }

    /// <summary>The writes the frame reads, together, on the thread the frame runs on (B603).</summary>
    private void Publish(Opened opened)
    {
        GameContent game = opened.Game;

        _sounds.Read = game.Archives.Read;
        _soundscape.Catalog = opened.Soundscapes;
        _installScripts = opened.Scripts;
        _sound.Scripts = _installScripts;
        SoundMixer = opened.Mixer;
        Room = opened.Room;
        BindGame(_moment, _appearances, game);
    }

    /// <summary>
    /// What an install hands a moment and the appearance: the one wiring of a posing pipeline to the game.
    /// </summary>
    /// <param name="moment">The moment, whose weapon table this sets.</param>
    /// <param name="appearances">The appearance, whose install half this sets.</param>
    /// <param name="game">The install.</param>
    /// <remarks>
    /// The weapon table is the install's one object, shared by every pipeline: its lazily read scripts, schema and paint kits
    /// are each taken under their own lock, and its per-item paint answers are concurrent dictionaries (`WeaponModels`, B919).
    /// A new cache on it must be one or the other.
    /// </remarks>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void BindGame(MomentScene moment, PlayerAppearances appearances, GameContent game)
    {
        ArgumentNullException.ThrowIfNull(moment);
        ArgumentNullException.ThrowIfNull(appearances);
        ArgumentNullException.ThrowIfNull(game);

        moment.Weapons = game.Weapons;

        // **The install is half of the player appearance and this is when it arrives.** The other
        // half is the demo, which `DemoSystems.Open` supplies — two lifetimes, so two setters, and
        // neither can wait for the other. Set here rather than left for a per-frame reach into a
        // window field, which is what it was (B188, D90).
        appearances.Game = game;
    }

    /// <summary>Opens the install on a worker without publishing it: the slow half of <see cref="Install"/> (B603).</summary>
    /// <param name="locate">Where TF2 is, asked only once; null when it cannot be found.</param>
    /// <returns>The install's content — the one <see cref="Install"/> then publishes and answers.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="locate"/> is null.</exception>
    /// <remarks>
    /// The async demo load needs the install's class scripts for its decode, on a worker, while the frame runs. Opening it
    /// there wrote the five things the frame reads with no edge to the frame, so a frame could read some set and others
    /// not. Now the worker only prepares; <see cref="Install"/>, on the UI thread, publishes all five between frames.
    /// </remarks>
    public GameContent Prepare(Func<string?> locate)
    {
        ArgumentNullException.ThrowIfNull(locate);

        lock (_installGate)
        {
            if (_game is { } already)
            {
                return already;
            }

            _prepared ??= Opened.Of(GameContent.Open(locate(), _loggers, OldGameFolder()), _audio);

            return _prepared.Game;
        }
    }

    /// <summary>An install <see cref="Prepare"/> opened and nothing has published yet.</summary>
    private Opened? _prepared;

    /// <summary>The game install, opened on first use and reused after.</summary>
    /// <param name="locate">Where TF2 is, asked only once; null when it cannot be found.</param>
    /// <returns>The install's content, which may be empty.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="locate"/> is null.</exception>
    /// <remarks>
    /// **This was `if (_game is null) { … }` inside `MainForm.ReadMap`** (B188, D90) — a lifecycle
    /// question answered in a window, with the field that carried it, a call to
    /// <see cref="OpenGame"/> beside it, and no way to test any of it without a form.
    ///
    /// **Opening twice would be wrong rather than merely wasteful.** <see cref="OpenGame"/>
    /// destructures the content into the sound cache, the weapon table and the soundscape catalog,
    /// so a second open rebuilds all three mid-session and reloads every catalog.
    ///
    /// **`locate` is a delegate so this needs no map provider.** The dependency would run the wrong
    /// way — level systems asking a downloader where Steam is — and it would make the "asked once"
    /// property untestable, since counting calls is how a test can see it at all.
    ///
    /// **A null folder is a normal answer, not a failure**, per the owner's requirement that a
    /// missing install "must just error and mention it": `GameContent.Open` yields empty archives
    /// and the demo still plays. B211 covers what the person is told.
    ///
    /// **Called where the frame cannot read** (B603): on the UI thread, or by the map read while `_readingMap` holds the
    /// render loop off. A worker that needs the install before then calls <see cref="Prepare"/>, which this publishes.
    /// </remarks>
    public GameContent Install(Func<string?> locate)
    {
        ArgumentNullException.ThrowIfNull(locate);

        // **Gated, because the first calls race** (batch-31 review 2): the async demo load prepares on a worker while
        // the UI thread calls this for a map or a synchronous load. Ungated, both opened the install and both precached,
        // the second writing the weapon scripts' plain dictionary while the first still did. A later caller waits for the
        // first open rather than starting its own; neither `locate` nor the open touches the window, so no deadlock.
        lock (_installGate)
        {
            if (_game is { } already)
            {
                return already;
            }

            Opened opened = _prepared ?? Opened.Of(GameContent.Open(locate(), _loggers, OldGameFolder()), _audio);

            Publish(opened);

            _prepared = null;
            _game = opened.Game;

            return opened.Game;
        }
    }

    /// <summary>`cl_old_game_folder`, read when the install is opened (D303); none unless the viewer gives it.</summary>
    public Func<string?> OldGameFolder { get; init; } = static () => null;

    /// <summary>Serialises <see cref="Install"/>'s first open.</summary>
    private readonly System.Threading.Lock _installGate = new();

    /// <summary>
    /// The open demo's client as it stands now, for where an entity's sounds are; null with none. **Required**, because it had a default and
    /// no one set it from the day it was added: every sound stayed where it started, and his own were 5 dB too quiet with no radius to sum
    /// their ears inside (B945).
    /// </summary>
    public required Func<DemoHost?> Client { get; init; }

    /// <summary>Reads a level and tells every system about it.</summary>
    /// <param name="bytes">The BSP.</param>
    /// <param name="game">What the install provides.</param>
    /// <param name="precached">The open demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>), or null with none open.</param>
    /// <param name="items">Every (class, item) the demo's entities carry (<see cref="DecodedDemo.Items"/>); empty with none.</param>
    /// <param name="textureQuality">How far to downscale textures.</param>
    /// <param name="mapName">The level's name without path or extension — the engine's <c>MapName()</c>.</param>
    /// <returns>The level, for the caller to keep.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="game"/> or <paramref name="mapName"/> is null.</exception>
    /// <exception cref="System.IO.InvalidDataException">The file is not a readable BSP.</exception>
    public LoadedMap Load(
        ReadOnlyMemory<byte> bytes,
        GameContent game,
        IReadOnlyList<PrecacheArrival>? precached,
        CarriedItems items,
        int textureQuality,
        string mapName)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(mapName);

        // **A map load no longer depends on which VIEW is on** (B219). It took a `colourByClass`
        // flag until 2026-08-27, because the category view's colours were baked into the geometry —
        // which is what made switching the view a reload, and what let it throw the models away.
        LoadedMap map = LoadedMap.Read(bytes, game, precached, items, textureQuality, _loggers, mapName);

        // **The payload, assigned before the walk.** Valve's hooks take no arguments because a
        // system reads globals; ours are handed their data here and then told the level has begun.
        Bind(_moment, _models, map, map.Lighting);

        // **The catalog is the LEVEL's, rebuilt with the map's name** (B465): `C_SoundscapeSystem::LevelInitPreEntity`
        // is `Shutdown(); Init();` (`c_soundscape.cpp:99-102`), and `Init` appends the map's own script, read with its
        // pakfile mounted first. Before the placements, which resolve their names against it.
        Func<string, byte[]?> levelRead = LevelRead(bytes, game, mapName);

        _soundscape.Catalog = game.Archives.IsEmpty ? null : SoundscapeCatalog.Load(levelRead, mapName);

        // **Sounds and level sound scripts through the same path** (B485): every wave opens through `"GAME"`, and
        // `CSoundEmitterSystem::LevelInitPreEntity` adds the map's overrides over the install's scripts
        // (`SoundEmitterSystem.cpp:258-306`), cleared again at `LevelShutdownPostEntity`.
        _sounds.Level(levelRead);
        _sound.Scripts = _installScripts?.ForLevel(levelRead, mapName);

        // The crit glow's own path, run once here on scratch state, so its first frame compiles none of it (B909).
        if (precached is not null && map.Assets is { } assets)
        {
            ILogger assetLog = _loggers.CreateLogger("assets");
            long warmingAt = System.Diagnostics.Stopwatch.GetTimestamp();

            // A throw was logged as a warning there, and nothing was warmed, so no "warmed" line.
            if (BurstEffects.WarmUpCritBoosts(assets.ParticleSystemsByName, _sound.Scripts?.Entries, assetLog) is
                (int glows, int built, _, _, int sounds))
            {
                assetLog.LogInformation(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"warmed the crit glow's path ({glows} glows, {built} built, {sounds} sounds dealt) in {System.Diagnostics.Stopwatch.GetElapsedTime(warmingAt).TotalMilliseconds:0.0} ms"));
            }
        }

        // Each channel follows its entity every frame, a brush model from its centre (B724, `SoundOrigins`).
        _sound.EntityOrigin = SoundOrigins.For(() => Client(), () => _sound.Listener, map.Level.BrushModels, levelRead);

        _sound.Walls = SoundPresenter.WallsOf(map.Level);

        if (Room is { } room)
        {
            room.Level = RoomTraces.Of(map.Level, map.ImpactDecals, game.Surfaces);
        }

        _soundscape.Placements = _soundscape.Catalog is { } loaded
            ? SoundscapePlacements.From(map.Level.Entities, loaded, map.Level.Leaves, map.Level.BrushModels)
            : null;

        // `trigger_soundscape` touches, against each trigger's own brush (B483).
        _soundscape.Inside = map.Level.Leaves is { } tree
            ? (trigger, point) => SoundscapeSystem.Touches(tree, trigger, point)
            : null;

        _soundscape.Leaves = map.Level.Leaves;
        _soundscape.Visibility = map.Level.Visibility;

        // `soundscape.cpp:271`'s trace: brushes and terrain, the soundscape's mask; `tr.fraction == 1 && !tr.startsolid` (`:272`).
        // A start inside a brush now goes on to fraction 1 (B681), so the second half is what refuses it.
        MapLevel level = map.Level;
        _soundscape.LineOfSight = (from, to) =>
            level.TraceBrushOnly(from, to, 0f, SoundscapeSystem.LineOfSightMask) is { Fraction: >= 1f, StartSolid: false };

        foreach (IGameSystem system in _systems)
        {
            system.LevelInitPreEntity();
        }

        foreach (IGameSystem system in _systems)
        {
            system.LevelInitPostEntity();
        }

        Report(map);

        return map;
    }

    /// <summary>
    /// What a level hands a moment and its models: the one wiring of a posing pipeline to a map.
    /// </summary>
    /// <param name="moment">The moment.</param>
    /// <param name="models">Its models.</param>
    /// <param name="map">The level.</param>
    /// <param name="lighting">The map's lighting: it keeps a per-frame light cache written on every pose, so one pipeline's alone.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Bind(MomentScene moment, EntityModelSet models, LoadedMap map, LevelLighting lighting)
    {
        ArgumentNullException.ThrowIfNull(moment);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(lighting);

        moment.Lighting = lighting;
        moment.StaticProps = map.Assets?.StaticModels ?? [];
        models.StaticPropColours = map.Assets?.StaticModelColours ?? new Dictionary<int, float[]>();

        // **The level screen fade** (B432): `C_World::OnDataChanged` → `SetLevelScreenFadeRange` (`FUN_1801c9e50`).
        (float minWidth, float maxWidth) = Content.Bsp.BspEntities.PropScreenWidths(map.Level.Entities);
        models.LevelScreenFade = ScreenFadeRange.Set(minWidth, maxWidth);

        // **The tree, for the visibility half of the entity cull** (B254). Assigned here with the
        // lighting because it arrives with the map for the same reason, and left null by a map that
        // carries none — which leaves the cull frustum-only rather than culling everything.
        models.Tree = map.Level.Leaves;

        // **Through the engine's lookup, not the level-load set alone** (D283 group D): a model the level did not load reads
        // in the frame that asks, or a frame late through the dynamic loader (`ModelLoader`).
        moment.Loader = map.Assets is { } content ? new ModelLoader(content) : null;
        models.Geometry = moment.Loader is { } loader
            ? loader.Geometry
            : EntityModelSet.NoGeometry;

        // **The map's detail MODELS, packed here because this is where the loader arrives** (B363).
        // It is also the engine's own moment — `UnserializeModelDict` runs during level load
        // (`detailobjectsystem.cpp:1587`) — and it must be BEFORE anything demo-side packs, because
        // the packer skips a path it has already seen. An entry added while the loader was still
        // `NoGeometry` was empty for ever; since B779 review 20 binding a loader forgets such entries
        // (`EntityModelSet.Geometry`), but anything packed before this line still packed nothing.
        if (map.Assets is { DetailModelNames.Count: > 0 } detail)
        {
            models.Precache(detail.DetailModelNames);
        }

        // **Beside the geometry, because it arrives with the map for the same reason** (B219).
        // Valve's per-class brush entity colours used to be baked into vertices at load, so the
        // category view could not be switched without rebuilding; they travel per instance now.
        models.EntityTint = map.EntityTintFor;
    }

    /// <summary>The level's <c>"GAME"</c> search path: its pakfile, then the install (B465, B485).</summary>
    /// <remarks>
    /// **A malformed pakfile costs the map's own content, not the level** — the same trade every other pakfile reader
    /// here makes. It is reported, and the level reads the install alone.
    /// </remarks>
    private Func<string, byte[]?> LevelRead(ReadOnlyMemory<byte> bytes, GameContent game, string mapName)
    {
        try
        {
            return PakFile.ReadFrom(bytes).AheadOf(game.Archives.Read);
        }
        catch (InvalidDataException failure)
        {
            _audio.LogWarning(failure, "reading {Map}'s pakfile; the install's sounds and scripts alone are used", mapName);

            return game.Archives.Read;
        }
    }

    /// <summary>Tells every system the level is going away.</summary>
    /// <remarks>
    /// **The half that did not exist before, and its absence was a real asymmetry.** Teardown was
    /// split across two places: `ClearMap` reset the model geometry and the scene's upload flag,
    /// `Load` cleared the soundscape inline, and nothing tore down the sound schedule at all. Two
    /// of the systems in one place, one in another, one nowhere — and adding a fifth meant guessing
    /// which. Valve has `LevelShutdownPreEntity` and `LevelShutdownPostEntity` for exactly this.
    ///
    /// **Reverse registration order**, as a teardown should be: a system that was told last is told
    /// first that the level is going, so nothing is dismantled out from under something still using
    /// it.
    /// </remarks>
    public void Shutdown()
    {
        foreach (IGameSystem system in _systems.Reverse())
        {
            system.LevelShutdownPreEntity();
        }

        foreach (IGameSystem system in _systems.Reverse())
        {
            system.LevelShutdownPostEntity();
        }

        // Not a game system, so it is reset here rather than walked — `IVModelInfo` is an interface
        // the engine sets up once, and the geometry source is the same shape.
        _models.Geometry = EntityModelSet.NoGeometry;

        // And the lookup it was, which holds the level's assets: a level gone keeps no loader over them (D283 group D).
        _moment.Loader = null;

        // Nor its walls, which a demo with no map would be heard through (B1039).
        _sound.Walls = null;

        if (Room is { } room)
        {
            room.Level = null;
        }
    }

    /// <summary>Says what the level gave the ambience system to work with.</summary>
    /// <remarks>
    /// **Both lines describe a CAPABILITY rather than an event**, which is why they stay at
    /// `Information`: they run once per map and they are what a later "why is the ambience wrong"
    /// question is answered from. Without the visibility line, a soundscape chosen from across the
    /// map is indistinguishable from a chooser that ignores distance.
    /// </remarks>
    private void Report(LoadedMap map)
    {
        _audio.LogInformation(
            "{Message}",
            map.Level.Visibility is { HasData: true } pvs
                ? $"visibility: {pvs.ClusterCount.ToString(CultureInfo.InvariantCulture)} " +
                  "clusters, so soundscape selection is restricted to what the listener can see"
                : "no visibility data, so every soundscape on the map contends");

        _audio.LogInformation(
            "{Message}",
            _soundscape.Placements is { } placed
                ? $"{placed.Placements.Count} soundscape placements, " +
                  string.Join(
                      ", ",
                      placed.Placements
                          .GroupBy(placement => placement.Name)
                          .Select(group => $"{group.Count()}x {group.Key}"))
                : "no archives, so no soundscapes");
    }
}
