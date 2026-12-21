using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// The viewer window's composite presenter (D92): it owns the frame presenter, the camera presenter, what a load fills —
/// the model set, the moment, the sound, the game systems — and the load itself: the decode, the map read behind the
/// render barrier, and the demo becoming the open one (D90, D214).
/// </summary>
/// <remarks>
/// **Was `LoadPresenter` for one slice.** It began as the owner of a load, then took the sound device, the camera
/// presenter and the draw's decisions, each because it already held what they read. D92 names the role — a composite
/// view gets a composite presenter that owns its sub-presenters — and the name now says it.
///
/// **Moved out of the window whole, in the order and on the threads it ran there** [no engine counterpart: the engine
/// loads a level on one thread behind a loading screen it draws itself; the worker and the barrier are this viewer's,
/// B146]. The window constructed these collaborators, kept the four things a load assigns (the demo, its timeline, the
/// install, the map) as its own fields, and ran the load from a click handler. It keeps what a window has: the dialog,
/// the progress display, the device, the camera — each asked for through <see cref="ILoadView"/> at the moment the old
/// code reached for it — and one call.
///
/// **Why one owner and not a second presenter beside <see cref="FramePresenter"/>:** a load tears down and fills what
/// the frame draws from, so two owners would each need the other. This one constructs the frame presenter, as that one
/// constructs its parts (D92: a presenter composes downward and never reaches sideways).
///
/// **The threads, because a move must not change them** (B146, B507):
/// the decode and the map read run on workers (`Task.Run`); everything that touches the window goes through
/// <see cref="ILoadView.OnUi{T}"/>; <see cref="ReadingMap"/> is raised on the UI thread before the map read and lowered
/// on it afterwards, and the render loop draws nothing in between.
/// </remarks>
public sealed partial class ViewerPresenter : IDisposable
{
    private readonly ILoadView _view;
    private readonly ILogger _log;
    private readonly ILogger _mapLog;
    private readonly ILogger _renderLog;
    private readonly ILogger _demoLog;
    private readonly ILogger _audioLog;
    private readonly SpectatorView _spectator;
    private readonly CameraPresenter _camera;
    private readonly ILoggerFactory _loggers;
    private readonly Func<CameraWindow> _window;
    private readonly Func<string?> _spectateWho;
    private readonly MapProvider _maps;
    private readonly SettingsPresenter _settingsOwner;
    private readonly CancellationToken _shutdown;

    /// <summary>The window's settings as they are now: the old code read the window's field at each use.</summary>
    private ViewerSettings _settings => _settingsOwner.Current;

    /// <summary>Entity models, packed once in model space and posed by the GPU.</summary>
    private readonly EntityModelSet _models;

    /// <summary>Assembles what one moment draws: the draw list, the packing, the poses.</summary>
    private readonly MomentScene _moment;

    /// <summary>Samples the demo for a moment and hands it to <see cref="_moment"/>.</summary>
    private readonly MomentPresenter _moments;

    /// <summary>Decides what should be audible at a tick.</summary>
    private readonly SoundPresenter _sound;

    /// <summary>The sound presenter, for a test of what a frame leaves it (B918).</summary>
    internal SoundPresenter Sound => _sound;

    /// <summary>The `snd_musicvolume` each sound system reads every pass, one-shots and loops then soundscapes (B545).</summary>
    internal (float Sounds, float Soundscapes) MusicVolumes => (_sound.MusicVolume(), _soundscape.MusicVolume());

    /// <summary>Everything a frame makes around its models (D92, D214).</summary>
    private readonly FramePresenter _effects;

    /// <summary>The looping sounds in flight, shared by the presenter and the soundscape.</summary>
    /// <remarks>
    /// **Still here only because two collaborators share it**, and the window is where they are
    /// both constructed. The schedule, the audible-crossing memory and Valve's MIN_AUDIBLE_VOLUME
    /// went with SoundPresenter on 2026-08-25 (B188) — they were its state, not a window's.
    /// </remarks>
    private readonly ActiveLoops _loops = new();

    /// <summary>The registered game systems, told about every level load and teardown.</summary>
    /// <remarks>
    /// **Valve's arrangement: a LIST walked at the level boundary** —
    /// `LevelInitPreEntityAllSystems( pMapName )` (`igamesystem.h:77`) — rather than one method
    /// reaching into six collaborators. That reaching is what let B193 and B196 drop assignments
    /// with every test still green, and what left teardown split across three places with one
    /// system torn down nowhere at all.
    ///
    /// **Three systems, and the two absences were checked rather than assumed.** Valve models the
    /// renderables builder as a game system (`IClientLeafSystem : … IGameSystemPerFrame`), and the
    /// soundscape and sound emitter likewise; it does NOT model model-geometry or the sample cache
    /// that way — `IVModelInfo` and `IEngineSound` are plain interfaces set up once. So those two
    /// are configured rather than walked.
    /// </remarks>
    private readonly LevelSystems _levels;

    /// <summary>The map's ambience, chosen and faded as the listener moves through it.</summary>
    /// <remarks>
    /// **A system rather than five fields and a method** (B188). The mixer, the voices the sink is
    /// holding, the choose timer, the fade clock and the two constants all moved with it — they were
    /// its state, not the window's, and nothing about any of them needed a window.
    ///
    /// Valve's own arrangement: <c>C_SoundscapeSystem : CBaseGameSystemPerFrame</c>
    /// (<c>c_soundscape.cpp:78</c>).
    /// </remarks>
    private readonly SoundscapeSystem _soundscape;

    /// <summary>Decoded sounds, kept because a demo plays the same footstep hundreds of times.</summary>
    /// <remarks>
    /// **The engine's sample cache, behind the engine's own interface shape.** <c>IEngineSound</c>
    /// carries <c>PrecacheSound</c>, <c>IsSoundPrecached</c> and <c>PrefetchSound</c> together
    /// (<c>IEngineSound.h:89-91</c>); game code asks rather than holding samples. The dictionary,
    /// the unopened count, the precache flag and <c>Sample</c> were all fields and methods here
    /// (B188, D90).
    /// </remarks>
    private readonly SoundCache _sounds;

    /// <summary>The systems told about a newly-opened demo, as `_levels` are told about a level.</summary>
    /// <remarks>
    /// **The demo mirror of <c>LevelSystems</c>, and ours rather than Valve's — checked, not
    /// assumed.** In the engine, playing a demo IS loading a level, so systems get `LevelInit*` and
    /// there is no separate event. It does not bind here because this viewer opens a demo BEFORE it
    /// knows whether the map exists, which the engine never faces: a client cannot play a demo whose
    /// map it lacks, and ours must (B201).
    /// </remarks>
    private readonly DemoSystems _demoSystems;

    /// <summary>What the installed game provides, opened once and reused for every map.</summary>
    /// <remarks>
    /// **`_archives`, `_classModels` and `_entityClasses` were three fields opened inside the first
    /// map read** (B188, D90). None of them is per-map: they are what the INSTALL supplies, and
    /// they sat there because that is where the first caller happened to be.
    ///
    /// Null until a map is read, because locating the install is the one thing that waits for a
    /// reason to happen.
    ///
    /// **Opening it stopped being this window's job on 2026-08-26** (B188, D90) —
    /// `LevelSystems.Install` owns the branch, the caching and the `OpenGame` call. What is left
    /// here is B208's arrangement and nothing else: the content is carried from the map read to the
    /// two precaches **as a value**, so a wrong order has nothing to pass. Every remaining use is
    /// either that assignment or one of those hand-offs; nothing asks it a question.
    ///
    /// **So this field is not a leftover, and the distinction matters** — the reason to keep it is
    /// the same reason B208 introduced it, and deleting it would restore the silent-ordering bug it
    /// was created to prevent.
    /// </remarks>
    private GameContent? _game;

    /// <summary>Each class model's gib list, read once per install — see where <c>Gibs</c> is set.</summary>
    private readonly Dictionary<string, IReadOnlyList<PhysicsBreakPiece>> _breakPieces =
        new(StringComparer.Ordinal);

    /// <summary>The install <see cref="_breakPieces"/> was read from, so a new one starts empty.</summary>
    private GameContent? _breakPiecesFor;

    /// <summary>The decoded demo, for the things a window still asks it.</summary>
    /// <remarks>
    /// **Still here, and worth saying why rather than leaving it implied.** The sampling left on
    /// 2026-08-26 (B188, D90) and took the two buffers with it, but four callers in this file still
    /// need the timeline itself — <c>EnsureWeaponRoles</c>, the model precache, the sound precache
    /// and <c>DemoSystems.Open</c>. Each of those hands it to something in Presentation or Scene; the
    /// window holds the reference and asks it nothing.
    /// </remarks>
    private DemoTimeline? _timeline;

    /// <summary>The open demo's look-ahead (<see cref="DecodedDemo.Items"/>), which its models load from with the level (D287).</summary>
    private CarriedItems _items = [];

    /// <summary>The open demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>), or null with none open.</summary>
    private IReadOnlyList<PrecacheArrival>? _precached;

    private LoadedDemo? _demo;

    /// <summary>The map, read and ready to draw, or null when none is open.</summary>
    /// <remarks>
    /// **Eleven fields until 2026-08-25** — the outline, the assets, the height range and the eight
    /// that were `MapLevel` unpacked. Reading a map is not window work and none of it happens here
    /// any more: what is left is handing the result to the systems that asked for it, which is the
    /// engine's `LevelInitPreEntity` shape (`igamesystem.h:39`).
    /// </remarks>
    private LoadedMap? _loaded;

    /// <summary>Said at the end of a load whose map drew nothing and gave no other reason.</summary>
    public const string MapNotFound = "map not found";

    /// <summary>Shown when no TF2 installation could be found.</summary>
    /// <remarks>
    /// **It names the fix, not just the fault** (B211). "Map not found" was what this said before,
    /// which sent the reader looking for the wrong thing entirely — and the demo still plays without
    /// a map, so the sentence has to say that too or it reads as a refusal.
    /// </remarks>
    public const string NoGameInstalled =
        "No Team Fortress 2 installation found, so maps and models cannot be loaded. "
        + "The demo will still play. Install TF2 through Steam, or put maps in the viewer's own "
        + "maps folder.";

    /// <summary>Composes what a load fills. Nothing is read and no device is touched.</summary>
    /// <param name="view">The window: its thread, its status line, its progress display, its device and its camera.</param>
    /// <param name="loggers">The viewer's loggers, by area.</param>
    /// <param name="cameraView">The window as the camera sees it.</param>
    /// <param name="window">The window's tick and shape, asked for when a camera is.</param>
    /// <param name="spectateWho">`--spectate`'s text as launched, or null; asked for when a demo opens.</param>
    /// <param name="maps">Where maps and the install are found.</param>
    /// <param name="settings">The window's settings as they are when asked.</param>
    /// <param name="playback">Owns the transport and the clock; the demo's systems drive it.</param>
    /// <param name="clientConVars">The watcher's own ConVar values, or null where unset (D190).</param>
    /// <param name="shutdown">Cancelled when the window closes, so the workers do not come back to a disposed one (B402).</param>
    public ViewerPresenter(
        ILoadView view,
        ILoggerFactory loggers,
        ICameraView cameraView,
        Func<CameraWindow> window,
        Func<string?> spectateWho,
        MapProvider maps,
        SettingsPresenter settings,
        PlaybackPresenter playback,
        Func<string, string?> clientConVars,
        CancellationToken shutdown)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(loggers);
        ArgumentNullException.ThrowIfNull(spectateWho);
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(playback);
        ArgumentNullException.ThrowIfNull(clientConVars);

        _view = view;
        _spectateWho = spectateWho;
        _loggers = loggers;
        _window = window;
        _jumps = playback;
        _spectator = new SpectatorView(loggers.CreateLogger("spectate"))
        {
            // **A point-of-view recorder's death and freeze cams read his corpse, his killer and the server's clock**
            // (B745), from the demo whether or not its map loaded: the corpse's simulated root, which the model set
            // holds, a building's position, which its track holds, and each tick's server tick.
            RagdollOf = CorpseOf,
            EntityOf = ObjectOf,
            // The landed host's last `net_Tick` once it has reached the tick (D283 group B), the timeline's record otherwise.
            ServerTickAt = tick => (_moments?.Source as TimelineMoments)?.LandedHost(tick)?.Frame?.ServerTick ?? _timeline?.ServerTickAt(tick),
            ClientTickAt = tick => _timeline?.ClientTickAt(tick) ?? tick,

            // The moment samples its players with the window's `Playing`, or as played in a seek's window
            // (`MomentPresenter.PlaysThrough`, D270); the cameras follow those same bodies (B747; Sonnet, B944 review 4).
            Interpolating = () =>
            {
                bool playing = _viewerWindow?.Frame().Playing ?? true;

                return _moments?.SamplesPlaying(playing) ?? playing;
            },
        };
        _camera = new CameraPresenter(cameraView, _spectator, loggers, window, () => _timeline, () => ServerConVars, () => _loaded, () => settings.Current);
        _maps = maps;
        _settingsOwner = settings;
        _shutdown = shutdown;
        _models = new EntityModelSet(loggers)
        {
            // `cl_threaded_bone_setup`'s fork, on the one pool the particle step shares (finding 105 C).
            BoneWorkers = new WorkerLane(FramePresenter.Workers)
            {
                Threshold = FramePresenter.ThresholdFrom(BoneThresholdVariable, 1),
            },
        };
        _log = loggers.CreateLogger("viewer");
        _mapLog = loggers.CreateLogger("map");
        _renderLog = loggers.CreateLogger("render");
        _demoLog = loggers.CreateLogger("demo");
        _audioLog = loggers.CreateLogger("audio");
        _world = new WorldPresenter(_renderLog);
        _leafBoxes = new LeafBoxes(_renderLog);

        // **Given its collaborators rather than reaching for them**, which is what lets it be
        // tested without a window: the loops it shares with one-shot playback, the decode cache,
        // and somewhere to report. Its map-dependent state arrives when a map is read.
        // A first play in the frame is read and decoded on the pool, not the render thread (B568, finding 90).
        _sounds = new SoundCache(_audioLog) { OffFrame = static work => System.Threading.ThreadPool.QueueUserWorkItem(_ => work()) };
        // `snd_musicvolume` is asked for on every pass, so the first frame and a live change both read the setting (B545).
        // A sound asked for while it loads plays late, when it arrives (finding 90).
        // `snd_surround_speakers` too: headphones or two speakers decides each pan (B724).
        _soundscape = new SoundscapeSystem(_loops, _sounds.Sample, _audioLog)
        {
            MusicVolume = () => _settingsOwner.MusicVolume,
            Headphones = () => _settingsOwner.Headphones,
            Loading = _sounds.Loading,
        };
        _sound = new SoundPresenter(_soundscape, _loops, _sounds.Sample, _audioLog)
        {
            Loading = _sounds.Loading,
            Held = _sounds.HeldSample,
            ClientSoundLog = _renderLog,
            MusicVolume = () => _settingsOwner.MusicVolume,
            Headphones = () => _settingsOwner.Headphones,
            VoiceSteal = () => _settingsOwner.VoiceSteal,
            DelaySoundShift = () => _settingsOwner.DelaySoundShift,
        };

        // A proximity voice is followed with every other channel (B731).
        _voice.Loops = _loops;

        // **A real source that answers unlit, rather than a null field checked at every call.** The
        // asset loader and the model set both take it as a delegate, and a null there is the shape
        // that hid a missed wiring across 193 call sites once already (D83).
        _moment = new MomentScene(_models, new ViewmodelScene(), _renderLog)
        {
            Lighting = LevelLighting.Unlit(_renderLog),
            Weapons = WeaponModels.None(_renderLog),

            // Every pose, the frame's and a seek's, counts on the device the frame last posed over (B581 rung 3).
            HandOffs = () => _handingDevice?.HandOffs ?? 0,
        };

        // **A local, not a field.** Both readers are constructed here and neither hands it back — keeping one is what
        // would let a later edit report a phase to a ledger nobody prints.
        FrameLedger ledger = new();

        _moments = new MomentPresenter(_moment, ledger, _renderLog);
        Frames = new FrameReporter(ledger, _models, new StopwatchTime(), _renderLog);

        // Everything a frame makes around its models, composed in one presenter (D92, D214).
        _effects = new FramePresenter(_models, _moment, _moments, _sound, _renderLog, _mapLog, _audioLog)
        {
            // A seek's pre-roll culls its window's ticks by the camera the view would have at each (D271).
            CameraAt = _camera.ViewCameraAt,
            FollowedAt = _camera.Followed,
        };

        // **The one fact that travels from the models back to the demo** (B269). Only a model says
        // which pose parameters wrap, and only the interpolator needs to know — `OnNewModel` in the
        // engine, where `m_iv_flPoseParameter.SetLooping` is called. Read through the property
        // rather than captured, because the source arrives with a demo and this runs before one is
        // open.
        _moments.Hear(_models);

        // **Registered here, after every system exists, and this is the only place the list is
        // written.** A system added later is added to this call rather than to whichever method
        // happens to load a map — which is the arrangement that let three assignments go missing
        // separately (B193) and two more sit unnoticed for a day (B196).
        // **One holder, two setters, and the window is neither.** The appearance needs a demo and an
        // install, which arrive at different moments — `DemoSystems.Open` supplies the first and
        // `LevelSystems.Install` the second. Held as a local here because both take it and neither
        // hands it back, the same reason `FrameLedger` is a local (B188, D90).
        PlayerAppearances appearances = new(_demoLog);

        _levels = new LevelSystems(
            _moment, _models, _sounds, _soundscape, _sound, appearances, loggers);

        _moments.Appearances = appearances;

        // Registered after the presenter it drives, for the same reason `_levels` waits for the
        // scene: a system list is only as good as every member existing when it is built.
        _demoSystems = new DemoSystems(
            _spectator, _moment, _moments, appearances, _sound, playback, _loops, loggers)
        {
            // The watcher's demo_* ConVars, read by InterpolateViewpoint (B56, D190).
            ClientConVars = clientConVars,
        };

        // **The gib list comes from the INSTALL, not from the model set** (B371). It was wired to
        // `_models.BreakPiecesOf` on the reasoning that a break list is a fact about a loaded model
        // — and that is the trap `docs/memory/precache-what-the-engine-precaches.md#a-lookup-is-not-a-loader`
        // names: the model set answers out of a cache filled from the props DRAWN at a tick, and a
        // gibbed corpse draws no body, so it asked for a model that could not be there and got
        // "no pieces" for one that
        // declares nine. Nothing was drawn at all, which is what the picture showed.
        //
        // The engine reads it at precache time, from the collide data, before anything spawns:
        // `PrecachePropsForModel` (`props_shared.cpp:1239`). So does this.
        //
        // **Read ONCE per model per install, as precache is once.** This called `BreakPiecesOf` on
        // every frame for every gibbed corpse, which reopened the archive and reparsed the `.phy`
        // each time — measured at 3.5% of a Debug frame, and most of the 3 ms `sample` column.
        _demoSystems.World = () => _loaded?.Level;

        // The ground's surface data, through the same texinfo-to-surfaceprop route a footstep and an impact take.
        _demoSystems.GroundSurface = trace =>
            _loaded?.ImpactDecals is { } decals ? _game?.Surfaces?.GetSurfaceData(decals.SurfacePropOfTrace(trace)) : null;

        _demoSystems.Gibs = model =>
        {
            // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
            if (_game is not { } install)
            {
                return [];
            }

            if (!ReferenceEquals(_breakPiecesFor, install))
            {
                _breakPieces.Clear();
                _breakPiecesFor = install;
            }

            if (!_breakPieces.TryGetValue(model, out IReadOnlyList<PhysicsBreakPiece>? pieces))
            {
                pieces = DemoModels.BreakPiecesOf(model, install);
                _breakPieces[model] = pieces;
            }

            return pieces;
        };

        // **The same owner, for the same reason** (B395). A corpse's `m_nBody` is the player's,
        // copied at death (`c_tf_player.cpp:790-793`), and turning a cosmetic's declared part name
        // into an index needs the loaded `.mdl` — which is this set. Without it every corpse draws
        // at body 0 and wears its hats on top of the stock geometry they replace.
        _demoSystems.Bodygroups = _models;
    }

    /// <summary>The model set, for the window's frame reporter and its map projection.</summary>
    public EntityModelSet Models => _models;

    /// <summary>`TF2VIEW_BONE_THRESHOLD`: the bone lane's <see cref="WorkerLane.Threshold"/>, for measuring the fork against its serial pre-pass; debugging only.</summary>
    public const string BoneThresholdVariable = "TF2VIEW_BONE_THRESHOLD";

    /// <summary>How many pre-pass root lists were forked, ever — counted where the fork was taken, for `--measure`.</summary>
    public long BoneForks => _models.BoneWorkers.Forks;

    /// <summary>What the sound cache holds and how many decodes playback paid for, for `--measure` (finding 80).</summary>
    public SoundCacheHeld SoundsHeld => _sounds.Held;

    /// <summary>The moment scene, for the window's draw.</summary>
    public MomentScene Moment => _moment;

    /// <summary>The moment presenter, for the window's show and its frame.</summary>
    public MomentPresenter Moments => _moments;

    /// <summary>The camera presenter this owns, with the spectator the map gives a world and a demo gives eyes.</summary>
    public CameraPresenter Camera => _camera;

    /// <summary>The parts of the frame's `camera` and `hud` phases for the rate line; null, and untimed, unless measuring.</summary>
    public FrameParts? FrameParts
    {
        get => _effects.Parts;
        set => _effects.Parts = value;
    }

    /// <summary>The settings' owner, which the window talks to in plain values.</summary>
    public SettingsPresenter Settings => _settingsOwner;

    /// <summary>Reads the command line and applies what it says of the settings and the HUD; the spectator and the
    /// lighting wait for the configs (<see cref="ApplyTheStartingSettings"/>).</summary>
    /// <param name="arguments">The command line.</param>
    /// <returns>What was asked for; the window keeps what is its own (the shot, the tick, the paths).</returns>
    public LaunchOptions ReadLaunch(IReadOnlyList<string> arguments)
    {
        LaunchOptions launch = _settingsOwner.ReadLaunch(arguments);

        // **`--hud` wins over the remembered choice, which wins over TF2's stock HUD (D193).** A
        // launch option is for one run; the settings file is what the picker changes and expects to
        // stick without being passed again every time.
        ChooseHud(launch.Hud ?? _settings.ChosenHud);

        return launch;
    }

    /// <summary>
    /// Applies what the settings say once the configs and the launch line have run (B816 review 1, Fable, Sonnet): the
    /// spectator's director and the lighting every loader takes.
    /// </summary>
    /// <param name="launch">What the launch line asked for.</param>
    /// <remarks>
    /// **After the configs, not when the line is read**: an autoexec's `mat_hdr_level 0` or `spec_autodirector 0` reaches
    /// the settings only once the configs run, and these are read once, before any map. Read earlier, the settings said
    /// one value while the run used another.
    /// </remarks>
    public void ApplyTheStartingSettings(LaunchOptions launch)
    {
        // The watcher's `spec_autodirector` (B535), with `--spectate`'s choice of whom to follow.
        _camera.Spectate(launch.Spectate, _settings.AutoDirector);
        ApplyTheConfiguredSettings();
    }

    /// <summary>
    /// What the configs decide that is read once before any map: the director and the lighting, for a game folder chosen
    /// before a map was read (B816 review 2, Grok, Fable, Sonnet). Whom the spectator follows is left as it is.
    /// </summary>
    public void ApplyTheConfiguredSettings()
    {
        _camera.UseAutoDirector(_settings.AutoDirector);

        // The watcher's `mat_hdr_level` (B537), before any map is read: which lighting every loader takes.
        Content.Bsp.BspHdr.MatHdrLevel = _settings.HdrLevel;
    }

    /// <summary>The picker chose a HUD: draw it from the next overlay, and remember it.</summary>
    /// <param name="hud">The HUD's folder or archive, or null for TF2's stock one.</param>
    /// <returns>What to say on the status line, or null for nothing.</returns>
    public string? SetChosenHud(string? hud)
    {
        ChooseHud(hud);

        return _settingsOwner.SetChosenHud(hud);
    }

    /// <summary>The HUD the user chose, held until the install opens; the install's copy is what the HUD and the preload read.</summary>
    private string? _chosenHud;

    /// <summary>Records the chosen HUD and hands it to the open install (`GameContent.ChosenHud`, B779 review 20 item 1).</summary>
    private void ChooseHud(string? hud)
    {
        lock (_hudChoice)
        {
            _chosenHud = hud;

            if (_game is { } game)
            {
                game.ChosenHud = hud;
            }
        }
    }

    /// <summary>
    /// Fixes the HUD this load's two model lists read (`GameContent.BeginLevelLoad`, B779 reviews 22-23): at the start of
    /// every map read — found, missing or failing — with the choice handed over first, and outside <see cref="_hudChoice"/>
    /// so opening the HUD never holds a choice up (review 23 item 10). <see cref="EndLevelHud"/> lets it go.
    /// </summary>
    private void BeginLevelHud()
    {
        GameContent installed = _levels.Install(_maps.GameFolder);

        lock (_hudChoice)
        {
            installed.ChosenHud = _chosenHud;
        }

        installed.BeginLevelLoad();
        _levelHud = installed;
    }

    /// <summary>Ends what <see cref="BeginLevelHud"/> fixed: once the load's `Apply` has run, or it failed.</summary>
    private void EndLevelHud() => Interlocked.Exchange(ref _levelHud, null)?.EndLevelLoad();

    /// <summary>The install whose HUD a load in progress fixed, or null outside a load.</summary>
    private GameContent? _levelHud;

    /// <summary>
    /// Held while the choice and the install are read and written together: `ChooseHud` on the UI thread, the map read's
    /// publish of the install on its worker. Whichever runs second writes the latest choice.
    /// </summary>
    private readonly System.Threading.Lock _hudChoice = new();

    /// <summary>The frame presenter this owns.</summary>
    public FramePresenter Effects => _effects;

    /// <summary>The demo currently open, or null.</summary>
    public LoadedDemo? Demo => _demo;

    /// <summary>The open demo's timeline, or null.</summary>
    public DemoTimeline? Timeline => _timeline;

    /// <summary>
    /// The server's replicated ConVars, every `net_SetConVar` the demo player has read (D283 group G); null with no demo.
    /// </summary>
    internal Core.Net.ServerConVars? ServerConVars => _playback?.Host.ConVars;

    /// <summary>The install, once a map read or a decode has opened it.</summary>
    public GameContent? Game => _game;

    /// <summary>The map as it was read, or null when none is open.</summary>
    public LoadedMap? Map => _loaded;

    /// <summary>Whether a map is being read on another thread right now; the render loop draws nothing while it is.</summary>
    public bool ReadingMap => _readingMap;

    /// <summary>Asynchronous loads not yet finished; the `--shot` patience waits while any is.</summary>
    public int LoadsInFlight => Volatile.Read(ref _loadsInFlight);

    /// <summary>A player's corpse as the death view reads it (B745): <see cref="ObserverRagdolls.Of"/>.</summary>
    internal ObserverRagdoll? CorpseOf(int player, int tick) =>
        ((_moments?.Source as TimelineMoments)?.CorpsesAt() ?? _timeline?.Corpses) is { } corpses
            ? ObserverRagdolls.Of(corpses, _models.Corpses.Roots, player, tick, _models.Corpses.MassCentres, _models.Corpses.Placements)
            : null;

    /// <summary>A building as an observer target, by entity index (B745): its position, size and model scale.</summary>
    private (Vector3 Origin, ObserverSubjectKind Kind, float Scale)? ObjectOf(int entity, int tick) =>
        _timeline is { } timeline
            ? ObserverRagdolls.BuildingOf(timeline, entity, tick, (_moments?.Source as TimelineMoments)?.LandedHost(tick))
            : null;

    /// <summary>Lets go of the background corpse pass. The window cancels its shutdown token first, which the pass is linked to.</summary>
    public void ReleaseCorpseRecord()
    {
        _corpseRecording?.Dispose();
        _corpseRecording = null;
    }

    /// <summary>Closes the sound device, and the corpse pass if the window has not already let go of it.</summary>
    /// <remarks>
    /// **Two calls from a closing window, in the order it made them**: the corpse pass goes first, before the idle loop
    /// stops, and the sound device after the display device.
    /// </remarks>
    public void Dispose()
    {
        ReleaseCorpseRecord();

        // **Waited for here, unlike a demo switch** (B910): a closed presenter must not keep reading the demo's file or
        // building a timeline on the pass's thread. The pass stops at its next tick or decode step once cancelled.
        if (_checkpointPass is { } pass)
        {
            pass.Cancel();

            if (!pass.Join(PassStopWait))
            {
                _log.LogWarning("{Message}", $"the checkpoint pass had not stopped {PassStopWait.TotalSeconds} s after closing");
            }
        }

        _checkpointPass?.Dispose();
        _checkpointPass = null;
        _voice.Dispose();

        _audio?.Dispose();
        _audio = null;
        ClosePlayback();
    }

    /// <summary>Loads the map a demo was recorded on, if a copy can be found.</summary>
    /// <param name="mapName">Map name from the demo header.</param>
    /// <returns>Whether a map was found and read.</returns>
    /// <remarks>
    /// **A missing or unreadable map is not an error.** A demo of a community map nobody has still
    /// plays; the viewport shows the players without a world behind them. Reporting it and
    /// carrying on is the behaviour this whole project is built around.
    ///
    /// **Never run beside a worker's read** (B779 reviews 26-28). Its one production caller is the reload after a lost
    /// world (`FollowUpload`), reached through `ProjectMap` from the frame (held off by the barrier), the map read (fresh
    /// assets: never a reload) and the window's `OpenDevice` (UI thread, no barrier). The guards sit on that route, not
    /// here: `ProjectMap` only marks the world while a worker reads, unless the call is the read's own, and `FollowUpload`
    /// skips the reload while any load is in flight.
    /// </remarks>
    public bool LoadMap(string mapName)
    {
        try
        {
            bool drawn = ReadDemoMap(mapName).Drawn;

            // The open demo's level set up again, as its load did (B814), the demo still open.
            if (_demo is not null && _precached is not null)
            {
                try
                {
                    PrecacheTheDemosLevel(_precached, _items);
                }
                catch (Exception failure) when (failure is IOException or InvalidDataException)
                {
                    // The load's own catch (`Apply`), here on the frame's path (B814 review 3, Sonnet): a malformed file
                    // ends the precache, not the frame; one the archives cannot read answers null per source (B933). Not from the packing: the loader it binds looks up
                    // models the map read and cannot throw one (B814 review 5, Fable). What the precache had not reached
                    // packs on sight; the sound precache and the corpse record after a throw are skipped, so sounds
                    // decode at first play and seeks replay corpses (D179) until the next load.
                    _log.LogWarning(failure, "{Message}", $"precaching the demo again on {mapName} after the lost device");
                }
            }

            return drawn;
        }
        finally
        {
            EndLevelHud();
        }
    }

    /// <summary>Whether the sounds have a demo open, so a test can see a reload keep it (B814 review 1).</summary>
    internal bool SoundDemoOpen => _sound.DemoOpen;

    /// <summary>
    /// What the open demo asks of the level once its map is read: its models packed, its sounds precached, and its corpses
    /// recorded.
    /// </summary>
    /// <param name="precached">The open demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>); null with none open.</param>
    /// <param name="items">The open demo's look-ahead (<see cref="DecodedDemo.Items"/>).</param>
    /// <remarks>
    /// **Run by every load and by the reload after a lost world** (B814): the reload's `ClearMap` shuts the level's
    /// systems down, which resets the packed models (`EntityModelSet` at level shutdown); its map read resets the sound
    /// cache's list (`LevelSystems.Load` calls `SoundCache.Level`) and drops the corpse record (`ReadMap`); the read
    /// restores only the map's own. **The open demo is the demo's and survives** (B228: `DemoSystems.Open` owns
    /// `DemoOpen`), so the demo is opened by the load alone, before this, and never here: opening it again would restart
    /// every sound in flight mid-playback (B814 review 1, Fable, Gemini, Sonnet). Not the engine's shape: a reload that re-reads
    /// the whole level is this viewer's (B819); that Source keeps its precache tables across a device reset is recalled,
    /// *not read*.
    /// </remarks>
    private void PrecacheTheDemosLevel(IReadOnlyList<PrecacheArrival>? precached, CarriedItems items)
    {
        DemoModels.Precache(_models, precached, items, _game, _renderLog);

        // On the device with the load, as the engine's precache loads each model's data (B933 part 1), not in the first frame.
        _moment.UploadPrecached();

        // The players' weapon scripts, sentences and face lengths, read at level start as `W_Precache` reads the weapon
        // scripts (B933), not by the first frame.
        _moments.PrecacheAppearance();

        // Cheap to call twice: `SoundCache.Precache` skips every name an earlier precache of this level listed, evicted or
        // not, so on the async path this decodes only the emitted ones, which the worker could not know yet (B570).
        DemoSounds.Precache(_sounds, precached is null ? null : items.PlayedSounds, _game, _soundscape, _audioLog, _demoSystems.ClientScripts, _sound.Scripts?.Entries, _models.AnimationEvents());

        // **After the map and the models, because the pass reads both** (D181): the environment is the map's, and a corpse's
        // bones come from its model.
        StartCorpseRecord();

        // The checkpoint pass too (D271): its pipeline is bound to the map and the install the window's now has.
        StartCheckpointPass();
    }

    /// <summary>Stops the background checkpoint pass for the demo and map being closed (D271); never waits for it.</summary>
    private void StopCheckpointPass()
    {
        _checkpointPass?.Dispose();
        _checkpointPass = null;
        _effects.Follow(null);
    }

    /// <summary>
    /// Starts the background checkpoint pass over the open demo and its map (D271): a pipeline of its own, bound by the same
    /// methods as the window's (`LevelSystems.Bind`, `LevelSystems.BindGame`, `DemoSystems.Bind`, `MomentPresenter.Hear`), over
    /// a reader of the window's own timeline (D294), on the pass's thread.
    /// </summary>
    /// <remarks>
    /// Its seeks then follow it (`FramePresenter.Follow`). **No pass without a map**: with no geometry nothing animates, and a
    /// map read later would make every checkpoint it kept a scene with no models.
    /// </remarks>
    private void StartCheckpointPass()
    {
        StopCheckpointPass();

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_timeline is not { } serves || _loaded is not { } map)
        {
            return;
        }

        GameContent? game = _game;
        DemoSystems demos = _demoSystems;

        // The `demo_*` ConVars as they stand, read here on the window's thread (B876 review 7, Sonnet, Fable M2): the pass
        // thread must not read the console's store while the window writes it, and its checkpoints are kept under these
        // values, so a change restarts it (`RestartCheckpointPassIfTheViewChanged`).
        DemoViewConVars viewConVars = demos.ViewConVars();
        _passViewConVars = viewConVars;

        // The window's catalog with a demo open, read here on its thread: the pass deals its own host's sounds with it (B876, D283).
        SoundScriptCatalog? deck = _sound.DemoOpen ? _sound.Scripts : null;
        Func<SceneExplosion, string>? explosionSound = _sound.ExplosionSound;
        Func<int, int>? medigunMode = _sound.MedigunMode;

        // The walk ahead of playback (D284), which plays the demo one tick a frame as the pass does: the pass's decks hear what
        // it read and made (D283), through copies the walk will not touch again, since the pass's moments run no host.
        DemoPlayback? walk = _playback;

        // **The demo's own camera, with the window's shape and settings now** (D272): one rig, the pass's, made on its thread and
        // played once a tick from the first; a seek's light ticks cull by what it answered (`CheckpointPass.ShotAt`; B876 review
        // 9, Fable M1). Its field of view and shape are the window's as they stand: a change restarts the pass (L2).
        CameraWindow shape = _window();
        ViewerSettings settings = _settingsOwner.Current;

        _passCamera = CameraKeyNow();

        // Its death cam reads the window's corpse record through a reader of its own (B876 fix 8c item 3), waiting for a tick
        // the record has not reached (fix 8d item 4).
        CorpseRecord? record = _models.Corpses.Record;
        Func<string, PropModels.ModelFrames?> geometry = _models.Geometry;

        Func<int, int, ObserverRagdoll?>? Corpses(CancellationToken waitWith) =>
            record is not null && serves.Corpses is { } corpses ? new RecordedObserverRagdolls(record, corpses, geometry, waitWith).Of : null;

        Posing? Open(CancellationToken token)
        {
            // **The window's own recording, through a reader of the pass's own** (D293, D294): the pass used to decode the whole
            // demo a second time (72 s and 1.3-2 GB on f12) only because a timeline kept its sample between calls.
            DemoTimeline timeline = serves.NewReader();

            EntityModelSet models = new();
            MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
            MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance);
            PlayerAppearances appearances = new(NullLogger.Instance);

            moments.Hear(models);
            LevelSystems.Bind(moment, models, map, LevelLighting.Unlit(NullLogger.Instance));

            if (game is not null)
            {
                LevelSystems.BindGame(moment, appearances, game);
            }

            moments.Appearances = appearances;
            demos.Bind(moment, moments, appearances, timeline, new DemoPlayer(timeline) { ConVars = () => viewConVars });

            // Bound to the map and install for the footsteps' ground trace and surfaces (review 7 I). No corpses: their impacts
            // only read the deck (`PhysicsImpactSounds`, B503; B876 review 8, item 4). Two decks (B876 fix 8c item 2): the
            // camera-free one, and the demo camera's with its view's sounds on top.
            SoundPresenter? Dealing() =>
                deck is { } dealing
                    ? SoundPresenter.DealsOnly(
                        dealing,
                        ClientSoundWorld.Of(map, game, new Tf2DemoSalvage.Animation.Animating.VphysicsSurfaceProps([]), new Dictionary<int, Vector3>()),
                        timeline,
                        explosionSound,
                        medigunMode)
                    : null;

            // The decals each tick places and the landings the demo's camera hears, through decals of the pass's own over its own
            // models (D270, D272), each checkpoint keeping the pools.
            BulletStrikes strikes = new(models, NullLogger.Instance);
            DecalEffects decals = new(models, strikes, NullLogger.Instance);

            // **The bullets, the doors and the dispatches are the walk's** (D283): the pass's moments run no host, so without it
            // every bullet and impact it stepped would be none.
            DecalFrame Placing(int tick)
            {
                DemoHost? walked = walk?.WalkedThrough(tick, token);

                return new DecalFrame(
                    timeline,
                    map,
                    game,
                    tick,
                    moments.PlayersShownAt(tick),
                    new BulletScene(timeline, map.Level, moments.Source, tick, Playing: true, walked),
                    settings.Decals,
                    settings.MaxModelDecals,
                    deck,
                    walked?.Effects.Dispatches);
            }

            // And the tracers' whizzes it hears, through bursts of the pass's own offering nothing (B876 fix 11).
            BurstEffects bursts = new(new ParticleEffects(), models, strikes, NullLogger.Instance);

            return new Posing(timeline, models, moment, moments)
            {
                // The demo's own camera and the level's main-view walk, the pass's own instances (D272).
                Camera = new DemoCamera(timeline, map, shape.Width, shape.Height, settings, Corpses(token)).At,
                Leaves = map.Level.ViewLeaves(),
                Deals = Dealing(),
                ViewDeals = Dealing(),
                Heard = tick => HostReads.Of(walk?.WalkedThrough(tick, token)),
                Landings = tick => decals.Advance(Placing(tick)),
                Decals = decals.SaveDecals,
                Whizzes = (tick, camera, gate) => bursts.WhizzesAt(
                    FramePresenter.LightBurstFrame(
                        timeline, map, game, tick, camera, moments.Source, deck, TimelineMoments.ShotsOf(walk?.WalkedThrough(tick, token))),
                    gate),
            };
        }

        _checkpointPass = new CheckpointPass(serves, Open, _renderLog, _shutdown);
        _effects.Follow(_checkpointPass);
    }

    /// <summary>The background checkpoint pass over the open demo, or null (D271).</summary>
    private CheckpointPass? _checkpointPass;

    /// <summary>How long <see cref="Dispose"/> waits for a cancelled pass to end before it says so and lets go (B910).</summary>
    private static readonly TimeSpan PassStopWait = TimeSpan.FromSeconds(10);

    /// <summary>The `demo_*` ConVars the running pass keeps its checkpoints under, or null with no pass.</summary>
    private DemoViewConVars? _passViewConVars;

    /// <summary>
    /// What the pass's camera culls by that the window can change — its shape, its exclusive full screen (`FovRestricted`) and
    /// `demo_fov_override`, the one setting a camera reads — or null with no pass: **its field of view and aspect cull** (B876
    /// review 9, Fable L2, GLM 4), so a change restarts the pass, as a `demo_*` change does, rather than leave
    /// `WatchesWithTheDemosCamera` false for the rest of the demo.
    /// </summary>
    private (int Width, int Height, bool Exclusive, float Fov)? _passCamera;

    private (int Width, int Height, bool Exclusive, float Fov) CameraKeyNow()
    {
        CameraWindow shape = _window();

        return (shape.Width, shape.Height, shape.FullScreenExclusive, _settingsOwner.Current.DemoFovOverride);
    }

    /// <summary>
    /// Restarts the checkpoint pass when the window's `demo_*` ConVars no longer match the ones it keeps under (B876 review 7):
    /// its checkpoints would otherwise mix two settings. Called once a frame on the window's thread.
    /// </summary>
    /// <returns>Whether it restarted.</returns>
    internal bool RestartCheckpointPassIfTheViewChanged()
    {
        if (_checkpointPass is null || _passViewConVars is not { } kept ||
            (_demoSystems.ViewConVars() == kept && _passCamera == CameraKeyNow()))
        {
            return false;
        }

        StartCheckpointPass();

        // A seek under way restored a checkpoint kept under the old setting: begun again over the new pass's store (review 8, 5a).
        _effects.RestartSeek();
        return true;
    }

    /// <summary>The pass, for a test or a probe that waits on it; null with none.</summary>
    public CheckpointPass? CheckpointPass => _checkpointPass;


    /// <summary><see cref="LoadMap"/>, with every reason the read gave about its map.</summary>
    private (bool Drawn, IReadOnlyList<string> Said) ReadDemoMap(string mapName)
    {
        ClearMap();
        (bool drawn, _, IReadOnlyList<string> said) = ReadMapNamed(mapName, _timeline, _precached, _items);
        return (drawn, said);
    }

    /// <summary>Whether a map is being read on another thread right now.</summary>
    /// <remarks>
    /// **Volatile because two threads share it and one of them is a tight loop.** The reader writes
    /// a dozen fields and the render loop reads them; this is what keeps the loop out from between.
    /// </remarks>
    private volatile bool _readingMap;

    // **`_mapProblem` was here until 2026-08-26, and it was a second copy of `_loaded.Problem`.**
    // Four assignments, in two perfectly matched pairs — `ClearMap` nulled both, `LoadMap` set both
    // from the same `map` — with nothing making them agree except that they were written next to
    // each other. Its own doc argued it had to be a field because the read runs off the UI thread,
    // which is true of `_loaded` as well and is therefore an argument for one field, not two.
    //
    // The status bar asks `_loaded?.Problem` now. That is the same value by construction rather
    // than by care, which is the whole of the difference.

    /// <summary>Drops the current map and its GPU resources. UI thread only.</summary>
    /// <remarks>
    /// **Separated from the reading because only this half belongs to the device (B146).**
    /// `ClearWorld` disposes Direct3D resources and an immediate context is owned by the thread that
    /// made it; everything after this point is file reading and arithmetic, which is where the
    /// thirteen to eighteen seconds go.
    /// </remarks>
    private void ClearMap()
    {
        // A map change replaces state the frame in flight draws from: a full drain first (B581, finding 99 section 5).
        _device?.Queue.Lock();

        _loaded = null;

        _effects.ClearMap();

        // **Every system is told the level is going, in reverse registration order** — Valve's
        // `LevelShutdownPreEntity`/`PostEntity`, which this window did not have.
        //
        // Teardown used to be split three ways and was asymmetric: two systems were reset here, the
        // soundscape was cleared inside the map READ, and the sound schedule was never torn down at
        // all. Adding a fifth system meant guessing which of the three places it belonged in.
        _levels.Shutdown();

        // **One field where four were cleared, and the fourth was never cleared at all.** `_terrain`
        // and `_overlays` were dropped here while `_brushModels` and `_leaves` were left pointing at
        // the previous map's lumps until the next read replaced them. Nothing read them in between —
        // `ClearMap` is followed immediately by a read — but "correct because of the call order two
        // methods away" is the kind of thing a record makes impossible to get wrong.
        //
        // `_level` was cleared here too until 2026-08-25. It was a SECOND map field left behind by
        // the move that created `LoadedMap`, never assigned anything but null, and `mat_leafvis`
        // read it (B196).
        _leafBoxes.Forget();
        _world.TexturesAreCurrent = false;

        // **The models go with the world, because the world owned their buffer.** `ClearWorld`
        // disposes the `WorldRenderer`, and `_modelVertices` is one of its fields — so the packed
        // set that is still in memory has nowhere on the device to live until it is uploaded again
        // (B148).
        // `_moment.Uploaded = false` was here. It is `MomentScene.LevelShutdownPreEntity`, told by
        // the walk above — the scene knows what it uploaded, so the scene is what forgets it.

        _view.ClearWorld();
    }

    /// <summary>Reads a map by name, and hands back the install it opened.</summary>
    /// <param name="mapName">The map the demo names.</param>
    /// <param name="timeline">The demo being opened, which decides what content loads with the map.</param>
    /// <returns>Whether a world was drawn, and the game content now open.</returns>
    /// <remarks>
    /// **Safe off the UI thread once <see cref="ClearMap"/> has run, verified by reading rather than
    /// assumed**: across its hundred and forty lines this path touches no control, no demo, no
    /// timeline and no device. The one exception was a `_status.Text` assignment in a catch, which
    /// records the failure on <see cref="LoadedMap.Problem"/> for the UI thread to show.
    ///
    /// **The `GameContent` is RETURNED rather than left in a field, and that is a correctness fix
    /// rather than a tidy-up** (B208). Reading a map is what opens the install, and both precaches
    /// begin `if (timeline is null || game is null) return;` — **silently**. So the three calls in
    /// `LoadDemoAsync` had a load-bearing order that nothing enforced: put either precache first and
    /// it does nothing at all, with no error and a green suite.
    ///
    /// Handing the content back makes the dependency an argument, so the wrong order has nothing to
    /// pass. **It is not airtight** — `_game` is still reachable as a field — but the natural form
    /// now carries the order, which is the difference between a comment and a shape.
    ///
    /// This is B203's lesson at a smaller scale: an order that matters, in a window, failing quietly.
    ///
    /// **The timeline is an argument for the same reason, and it was the same bug** (B393). This read
    /// `_timeline`, which `Apply` assigns — and `LoadDemoAsync` reads the map BEFORE `Apply`, so a demo
    /// opened from the playlist had its map read with the previous demo's timeline, or with none on
    /// the first open, and `MapAssets.Load` was told of no sprites and no worn items.
    /// </remarks>
    /// <param name="precached">The demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>), argued for the same reason.</param>
    /// <param name="items">The demo's (class, item) pairs (<see cref="DecodedDemo.Items"/>), argued for the same reason as the timeline.</param>
    /// <param name="prepared">
    /// What <see cref="MapProvider.PrepareAsync"/> came back with for this demo, or null on a path that prepared
    /// nothing — the synchronous <see cref="LoadDemo"/> and a reload, which never fetch.
    /// </param>
    /// <returns>
    /// Whether the map drew, the install, and every reason this read said about its map, the map's own first (B556): the
    /// load's last status names them. Returned rather than kept: the caller hands them to its own `Apply`.
    /// </returns>
    private (bool Drawn, GameContent? Game, IReadOnlyList<string> Said) ReadMapNamed(
        string mapName, DemoTimeline? timeline, IReadOnlyList<PrecacheArrival>? precached, CarriedItems items,
        MapFetch? prepared = null)
    {
        BeginLevelHud();

        List<string> said = [];
        MapSearch found = _maps.Find(mapName);

        // **Three outcomes, because "not here" had two causes and only one earns a download**
        // (B211). This asked `Locate`, got null, and said "not installed; fetching it" — so a
        // machine with no TF2 at all was told about the MAP and watched a download start, which is
        // the wrong cause and useless work. The owner's requirement is that a missing install "must
        // just error and mention it", and mentioning the wrong thing is worse than silence.
        // **Says so and CARRIES ON, which the first version of this did not** (B211). Returning here
        // was a regression and CI caught it: with no TF2 the viewer stopped downloading the map, so
        // the world was never built. Every UI test failed with `worlds 0, textures 0`.
        //
        // **"No TF2 install" is not "nothing can be done about the map."** The downloader writes into
        // the viewer's OWN maps folder, which `Locate` searches, and a map there draws without the
        // game — models and stock textures are what go missing. Watching a demo on a machine with no
        // TF2 is the salvage case, not an error case.
        //
        // The owner's requirement was to *mention* it, and mentioning it is all this does.
        if (found.Outcome == MapOutcome.NoGame)
        {
            _view.Status = NoGameInstalled;
            said.Add(NoGameInstalled);
            _mapLog.LogWarning("{Message}", NoGameInstalled);
        }

        // **The fetch already happened, from the header, and the load waited for it** (B507). This branch started it
        // fire-and-forget once the decode was done, and the read it ended in ran on a pool thread outside the
        // `_readingMap` barrier and skipped both precaches: a first download left the view mapless or crashed it.
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (found.Path is not { } path)
        {
            string absent = prepared?.Status is { Length: > 0 } why ? why : $"Map {mapName} is not installed";
            _view.Status = absent;
            said.Insert(0, absent);
            _mapLog.LogWarning("{Message}", absent);
            return (false, _game, said);
        }

        _mapLog.LogInformation("{Message}", $"found {path}");

        return (ReadMap(mapName, path, timeline, precached, items, said), _game, said);
    }

    // `DownloadMapAsync` was here until B507: a fetch started after the decode, fire-and-forget, whose map read ran
    // on a pool thread (the continuation of a task begun inside `Task.Run` has no UI context to return to) beside the
    // render loop. `MapProvider.PrepareAsync`, awaited inside `LoadDemoAsync`, replaces it. The D162 history it
    // carried — the recorded version is wanted, from the first source that has it — is in `docs/DECISIONS.md`.

    /// <summary>Reads a map file into the viewport's geometry.</summary>
    private bool ReadMap(
        string mapName, string path, DemoTimeline? timeline, IReadOnlyList<PrecacheArrival>? precached, CarriedItems items,
        List<string> said)
    {
        try
        {
            byte[] bytes = File.ReadAllBytes(path);

            _mapLog.LogInformation(
                "{Message}",
                $"loading {Path.GetFileName(path)} ({bytes.Length / 1024 / 1024} MB)");

            // **Opening the install is a lifecycle question, not a window's** (B188, D90). The
            // branch, the field and the `OpenGame` call beside it were all here; `LevelSystems.Install`
            // owns them and answers the same content every time after the first.
            //
            // It is deferred because the folder is not knowable until the user points at it, NOT
            // because it is slow — which is what the comment here used to say, and is the difference
            // between "this could be made eager" and "there is nothing to hurry".
            GameContent installed = _levels.Install(_maps.GameFolder);

            // Published with the HUD choice under the lock `ChooseHud` takes (B779 review 21 item 5): this runs on the worker,
            // and a choice made on the UI thread between reading `_chosenHud` and writing it here would be overwritten.
            lock (_hudChoice)
            {
                _game = installed;
                installed.ChosenHud = _chosenHud;
            }

            _world.TexturesAreCurrent = false;

            // **Reading a map is not window work and telling the systems about it is not either**
            // (B188, D90). `LevelSystems` is the engine's own shape: a registered LIST walked at the
            // level boundary — `LevelInitPreEntityAllSystems( pMapName )` (`igamesystem.h:77`) —
            // rather than one method reaching into six collaborators, which is the arrangement that
            // let B193 and B196 drop assignments unnoticed.
            LoadedMap map = _levels.Load(
                bytes,
                _game,
                timeline,
                precached,
                items,
                (int)_settings.TextureQuality,
                mapName);

            // The level's `C_World::Precache`, whose `W_Precache` reads the weapon scripts (`c_world.cpp:149`), on this worker
            // as the engine's runs under the loading screen.
            lock (_weaponGate)
            {
                WeaponMachine();
            }

            // **The LEVEL survives a content failure, and it did not before.** The old catch set
            // `_level = null` alongside `_assets = null`, throwing away lumps that had read
            // perfectly because the TEXTURES did not — so `mat_leafvis` went blank on a map whose
            // BSP tree was fine. `LoadedMap` separates the two: the lumps are read or they throw,
            // and the content is a nullable beside them.
            _loaded = map;

            _effects.LevelInit(map, _settings.DoPixelVisibility);

            // **The chase camera clips against the world, and this is where it gets one.** Valve
            // traces a twelve-unit hull from the target to the camera and pulls the camera in to
            // whatever it hits (`hltvcamera.cpp`, and see `ChaseCamera`). Null until a map is open,
            // which is why `SpectatorView.World` is nullable rather than assumed.
            // **`MapLevel.Sweep`, which asks the BRUSHES and the TERRAIN** (B227). This asked only
            // `Leaves` until 2026-08-29, and displacements are not in the BSP tree at all — measured
            // on cp_badlands, where none of the 1191 displacement faces is reachable from any leaf —
            // so the camera passed straight through every hillside in the game.
            _spectator.World = (from, to, extent) => map.Level.Sweep(from, to, extent);

            // **And the corpses get the map's BAKED physics collision, which is a different thing**
            // (B58). `Sweep` above answers a camera's question about brush faces; this is
            // `LUMP_PHYSCOLLIDE`, the hulls the compiler baked and the engine feeds to
            // `CreatePolyObjectStatic`. Set before any corpse is seeded — a simulation created
            // without a world falls through the map for its whole life, and `Clear` on a map change
            // is what stops one outliving its geometry.
            StopCorpseRecord();
            StopCheckpointPass();
            _models.Corpses.Clear();

            // **The corpses' environment is the ported driver's, with the map's collide in it** (D172, D179): the world, the
            // static solids, the virtual terrain and the static props, as `PhysicsLevelInit` builds `physenv`. The game's surfaces
            // are what stop a corpse sliding; a viewer with no game folder gives every body the no-install friction.
            Tf2DemoSalvage.Animation.Animating.VphysicsSurfaceProps surfaces =
                _game?.Surfaces ?? new Tf2DemoSalvage.Animation.Animating.VphysicsSurfaceProps([]);
            _models.Corpses.Surfaces = surfaces;
            _models.Corpses.CreateWorld = IvpMapWorld.Factory(bytes, _game, surfaces, _mapLog);

            // **The map's detail models are packed inside `LevelSystems.Load`** (B363), beside the
            // geometry loader that reads them — a call here instead ran after something else had
            // already added the path with no geometry, and the packer skips a path it has seen.

            // The window projects the map it was told of; its call says it is the read's own (`ProjectMap(…, fromTheRead: true)`).
            _view.MapRead();
            return !map.Outline.IsEmpty;
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            string unread = MapProvider.CouldNotRead(mapName, failure);
            _view.Status = unread;
            said.Insert(0, unread);
            return false;
        }
    }

    /// <summary>Loads a demo by path and brings the transport up on it.</summary>
    /// <param name="path">Full path to the demo.</param>
    /// <remarks>
    /// Split from the window's <c>LoadSelected</c> so loading can be exercised without a live ListView:
    /// selection state needs a created window handle, so a form that was never shown reports no
    /// selection at all — which made the first version of this test fail for a reason that had
    /// nothing to do with loading.
    ///
    /// **Reached only from tests**: its one other caller, `MainForm.LoadDemo`, is itself called only by `Viewer3D.Tests`.
    /// Whether it stays as a test seam or goes is B813.
    /// </remarks>
    public DemoLoadResult LoadDemo(string path)
    {
        // **Takes a ticket it never asks about**, so that starting a synchronous load supersedes any
        // async one already decoding. Both paths end by assigning the same fields.
        _loads.Take();

        try
        {
            GameContent game = _levels.Install(_maps.GameFolder);

            // **The level's pakfile first, as the asynchronous load reads it** (B873 review 2): the installed map only — this
            // load fetches nothing — and the install alone when there is none (D224).
            return Apply(DecodedDemo.Read(
                path,
                _demoLog,
                interp: _settings.Interp,
                classes: game.ClassAnimation,
                models: game.ModelFactsAt(_maps.Installed(path), _demoLog)));
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            return CouldNotOpen(path, failure);
        }
        finally
        {
            EndLevelHud();
        }
    }

    /// <summary>Opens a demo without freezing the window (B146).</summary>
    /// <param name="path">Full path to the demo.</param>
    /// <returns>A task that completes when the demo is on screen.</returns>
    /// <remarks>
    /// **The decode is seconds of work and it was running in the click handler.** Measured from the
    /// viewer's own log: 0.33–0.76 s for a small point-of-view recording, and **4.66–4.88 s** for
    /// `z1800.dem`, a 24-minute nine-versus-nine match. Windows marks a window that has not pumped
    /// messages for five seconds as "Not Responding", which is exactly the threshold a real match
    /// crosses — the owner watched it happen.
    ///
    /// **The split is decode-then-show, and the line between them is "does this touch the form".**
    /// <see cref="DecodedDemo.Read"/> reads and decodes and lives in another project entirely, so it
    /// cannot reach the UI at all; <see cref="Apply"/> assigns the fields, the transport, the
    /// clock and the map, and must be on the UI thread because it ends in Direct3D. The `await`
    /// returns to the UI thread on its own — WinForms installs a synchronisation context, so there
    /// is no marshalling to write and none to get wrong.
    ///
    /// **A newer request wins.** Double-clicking two demos in a row starts two decodes, and the
    /// slower one must not overwrite the faster: each takes a ticket and only the newest is shown.
    /// Without that, opening a big demo and changing your mind leaves you looking at the big one.
    ///
    /// **The synchronous <see cref="LoadDemo"/> stays** for the tests, where a caller that returns
    /// before the demo exists is simply wrong. Every production route opens demos through this method:
    /// the playlist, the command line and `--shot` (review 25 item 4).
    /// </remarks>
    public async Task<DemoLoadResult> LoadDemoAsync(string path)
    {
        int ticket = _loads.Take();

        _view.Status = DemoLoadResult.Opening(path);

        try
        {
            // **Counted inside the region whose `finally` counts it down** (review 29 item 3): a report that throws must
            // not leave a load counted for ever.
            Interlocked.Increment(ref _loadsInFlight);
            _view.ReportLoading(LoadingDecode, 0d);

            ILogger demoLog = _demoLog;
            Core.Net.ClientInterp interp = _settings.Interp;

            // **Posted, so a report can arrive after the decode has moved on** — the stage check
            // keeps a late one from dragging the overlay back to "decoding".
            bool decoding = true;
            IProgress<double> progress = new Progress<double>(fraction =>
            {
                if (decoding && _loads.IsCurrent(ticket))
                {
                    _view.ReportLoading(LoadingDecode, fraction);
                }
            });

            // **The shutdown token, on both worker hops** (B402). Neither read can be interrupted
            // part-way — a decode and a map read are one operation each — but the token means a
            // window that closes mid-load does not come back to a disposed form afterwards, which
            // is the same crash the map fetch had.
            // **The map is found or fetched from the HEADER, in parallel with the decode** (B507): the fetch used to start
            // only after a decode of tens of seconds, and its read then raced the render loop off the load's barrier.
            // **A fetch says so on the overlay** (B873 review 2): the decode waits for it below, so without this the overlay
            // would read "decoding 0" for the whole download. **Posted the way the decode's own reports are** (review 3,
            // item 13), never `Invoke`d from the pool thread: a closing form throws out of `Invoke`, and a form with no
            // handle yet would run the report on this thread against a control. The post is queued before the decode can
            // post anything — the decode awaits the very task that calls this — so it still lands first; dropped for a
            // superseded load. A post that cannot be queued any more is a window going away, which ends the load anyway.
            IProgress<string> fetchReport = new Progress<string>(_ =>
            {
                if (_loads.IsCurrent(ticket))
                {
                    _view.ReportLoading(LoadingFetch, fraction: null);
                }
            });

            Task<MapFetch> mapReady = _maps.PrepareAsync(
                path,
                mapName =>
                {
                    _mapLog.LogInformation("{Message}", $"{mapName} is not installed; fetching it");

                    try
                    {
                        fetchReport.Report(mapName);
                    }
                    catch (Exception closing) when (closing is InvalidOperationException or ObjectDisposedException)
                    {
                        _mapLog.LogInformation(closing, "{Message}", "the window is closing; the fetch goes unreported");
                    }
                },
                _shutdown);

            // **The install is opened first, because the decode reads its class scripts** (B437): `DontDoAirwalk` and
            // `DontDoNewJump` are anim-state inputs the demo does not carry. **Prepared here, published on the UI thread
            // below** (B603): the worker opens it and loads its catalogs, and `Install` hands the five things the frame
            // reads to their systems between frames, so no frame sees some set and others not.
            //
            // **The decode waits for the map** (B873 part 2): the engine has the level's pakfile mounted before the first
            // entity packet, so the model facts read it first. An installed map's task finished long ago; one being fetched
            // is waited for as the engine waits for it, and a map that cannot be had is the install alone (D224).
            DecodedDemo decoded = await Task
                .Run(
                    async () =>
                    {
                        GameContent game = _levels.Prepare(_maps.GameFolder);
                        MapFetch map = await mapReady.ConfigureAwait(false);

                        return DecodedDemo.Read(
                            path,
                            demoLog,
                            progress.Report,
                            interp,
                            game.ClassAnimation,
                            models: game.ModelFactsAt(map.Path, demoLog));
                    },
                    _shutdown)
                .ConfigureAwait(false);

            if (!_loads.IsCurrent(ticket))
            {
                return _view.OnUi(() => Superseded(_demoLog, path));
            }

            _view.OnUi(() =>
            {
                _levels.Install(_maps.GameFolder);
                decoding = false;
                _view.ReportLoading(LoadingMap, fraction: null);
                return 0;
            });

            // **Waited for here, under the loading overlay** — a first download ends with the map loaded, never a mapless
            // view left behind (owner, 2026-10-05). An installed map's task finished long ago.
            MapFetch prepared = await mapReady.ConfigureAwait(false);

            if (!_loads.IsCurrent(ticket))
            {
                return _view.OnUi(() => Superseded(_demoLog, path));
            }

            // **One map read at a time** (B779 review 22 item 1), as the engine loads one level at a time. A read cannot be
            // interrupted, so a newer load waits here for the one in flight to finish — its read, its precache and its
            // `Apply` — before it clears the map or touches the entity set; two workers never share `_models`, and the one
            // flag is never cleared under another read.
            TaskCompletionSource mine = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Task before;

            lock (_mapReadsGate)
            {
                before = _lastMapRead;
                _lastMapRead = mine.Task;
            }

            try
            {
                Volatile.Write(ref _awaited, before);
                await before.WaitAsync(_shutdown).ConfigureAwait(false);

                return await ReadAndApply(ticket, path, decoded, prepared, mine).ConfigureAwait(false);
            }
            finally
            {
                // Released in `ReadAndApply`'s last marshal on every path that reaches it; here for one that did not.
                mine.TrySetResult();
            }
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            return _view.OnUi(() => _loads.IsCurrent(ticket)
                ? CouldNotOpen(path, failure)
                : Superseded(_demoLog, path));
        }
        finally
        {
            _view.OnUi(() =>
            {
                // **Hidden only when no newer load is still running**, which would otherwise lose
                // its overlay to the one it superseded.
                if (Interlocked.Decrement(ref _loadsInFlight) == 0)
                {
                    // A world lost while loads were in flight waited for them, marked once (review 29 item 1): the next
                    // frame projects it, and if it is still lost the reload reads the map now. **Before the window's
                    // step** (review 30 item 2), so a throw there cannot leave the reload pending and the world unmarked.
                    TakePendingReload();
                    _view.HideLoading();
                }

                return 0;
            });
        }
    }

    /// <summary>
    /// The last map read queued: each read waits for the one before it to finish — from before it clears the map until
    /// its `Apply` — so one runs at a time, in the order asked (review 22 item 1).
    /// </summary>
    private Task _lastMapRead = Task.CompletedTask;

    private readonly System.Threading.Lock _mapReadsGate = new();

    /// <summary>
    /// The read the newest load waits on before its own. Whether that read is still in flight is what a test reads to see
    /// a load queued behind another (review 23 items 5 and 9: the one test-facing fact kept, as a test cannot otherwise tell
    /// "waiting" from "about to clear the world").
    /// </summary>
    internal bool MapReadWaiting => Volatile.Read(ref _awaited) is { IsCompleted: false };

    private Task? _awaited;

    /// <summary>
    /// Whether an asynchronous load is in flight — decoding, fetching, queued, reading or applying (review 28 item 2): from
    /// `LoadDemoAsync`'s start to its last marshal, which counts it down on every path. **Interlocked on both sides**
    /// (review 29 item 4): it is counted on the UI thread, or inline off it before the window's handle exists, and read
    /// from the map read's worker as well as the UI thread.
    /// </summary>
    private bool LoadInFlight => Volatile.Read(ref _loadsInFlight) > 0;

    /// <summary>
    /// A world was lost while loads were in flight, and its reload waits for the last to finish (review 29 item 1): set
    /// once by the skip (1), and turned into one mark on the world when the count reaches zero. An int, so both sides take
    /// it with one exchange (review 30 item 1).
    /// </summary>
    private int _reloadPending;

    /// <summary>
    /// Takes a pending reload, if one is there, and marks the world so the next frame projects it (reviews 29-30). Called
    /// by the last load to finish, in its marshal (review 31: the skip's re-check was unreachable, D180).
    /// </summary>
    private void TakePendingReload()
    {
        if (Interlocked.Exchange(ref _reloadPending, 0) == 1)
        {
            _world.Invalidate();
        }
    }

    /// <summary>Every declared ConVar the watcher has set, copied on the UI thread for a reader on another (B941).</summary>
    /// <returns>The values by engine name; one never set is absent, so it reads its default.</returns>
    private Dictionary<string, string> ClientConVarsNow()
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal);

        foreach (Core.Net.EngineConVar declared in Core.Net.EngineConVars.All)
        {
            if (_demoSystems.ClientConVars?.Invoke(declared.Name) is { } value)
            {
                values[declared.Name] = value;
            }
        }

        return values;
    }

    /// <summary>The map read behind the barrier, and the demo shown in the same marshal that lowers it.</summary>
    /// <param name="ticket">The load's ticket.</param>
    /// <param name="path">The demo.</param>
    /// <param name="decoded">The decoded demo.</param>
    /// <param name="prepared">What the map fetch came back with.</param>
    /// <param name="mine">This read's place in the queue, released in that same marshal, after `Apply`.</param>
    private async Task<DemoLoadResult> ReadAndApply(
        int ticket, string path, DecodedDemo decoded, MapFetch prepared, TaskCompletionSource mine)
    {
        // Superseded while it waited for the read before it: the newer load reads its own map.
        if (!_loads.IsCurrent(ticket))
        {
            return _view.OnUi(() => Superseded(_demoLog, path));
        }

        (bool Drawn, IReadOnlyList<string> Said) read;

        try
        {
            // **The map read is the expensive half — 13 to 18 seconds of it (B146).** Dropping the
            // old map touches the device and stays here; finding and reading the new one touches
            // nothing but files and arithmetic, and goes to a worker.
            //
            // **`_readingMap` is what makes that safe.** The read assigns a dozen fields as it
            // goes, and the render loop reads them, so between the two the world is half replaced.
            // The flag holds the loop off until the marshal back, which is also the barrier that
            // publishes the writes. **Raised inside the region that lowers it** (review 23 item 4): a skip or a
            // clear that throws here must not leave the view dark.
            _view.OnUi(() =>
            {
                _readingMap = true;

                // RenderFrame returns early from here, so nothing would step a skip under way, and `Skipping` would hold through the load.
                _effects.DropSkip();
                ClearMap();
                return 0;
            });

            read = await Task.Run(() =>
            {
                // **The read comes first because it is what opens the install**, and both
                // precaches return silently without one (B208). That order used to be three
                // statements anyone could reorder into a silent no-op; it is now carried by
                // `game`, which does not exist until the read has produced it.
                (bool drawn, GameContent? game, IReadOnlyList<string> said) =
                    ReadMapNamed(decoded.Demo.MapName, decoded.Timeline, decoded.PreRead?.Precached, decoded.Items, prepared);

                // **The watcher's ConVars copied here, on the UI thread** (B941 review 2): the console that holds them runs its
                // lines on the UI thread every frame, the barrier's too, so the HUD's load below reads this copy — taken after
                // the read, so a line run during it is in.
                IReadOnlyDictionary<string, string> hudConVars = _view.OnUi(() =>
                {
                    _view.ReportLoading(LoadingAssets, fraction: null);
                    return ClientConVarsNow();
                });

                // **Packed here rather than when a prop first appears, which is what Valve
                // does** (D86). `CBaseEntity::PrecacheModel` sits behind `IsPrecacheAllowed()`
                // and warns on an out-of-order precache: the engine loads models at level load,
                // deliberately, so nothing is decoded mid-game.
                //
                // Ours was packing on sight, and it cost 385 ms in a single frame the first time
                // a crowd of props came into view — measured 2026-08-24. Inside this Task.Run
                // and before `_readingMap` is cleared, so it runs on the worker behind the
                // barrier that already holds the render loop off during a map read (B146).
                DemoModels.Precache(_models, decoded.PreRead?.Precached, decoded.Items, game, _renderLog);

                // Same timing, same reason, and the audio path is where the cost actually
                // landed once the model stalls were gone. **No emitted sounds yet**: those are
                // precached in `Apply` (`AddEffectSounds`). **The scripts ARE here**:
                // the map read above set the level's (`LevelSystems.Load`, on this thread), so the
                // surfaces' sounds — 385 more names, 85–763 ms on f12 — decode on this worker,
                // behind the barrier, rather than in `Apply` on the UI thread (finding 84).
                DemoSounds.Precache(_sounds, decoded.Items.PlayedSounds, game, _soundscape, _audioLog, emittedScripts: [], _sound.Scripts?.Entries, _models.AnimationEvents());

                // **The HUD's scheme and layout too, behind the same barrier** (B941): `CHud::Init` loads its icons and lays
                // its elements out at the client DLL's load (hud.cpp:395-475), so TF2's first frame loads no HUD texture.
                _effects.LoadHud(new HudConVars(null, name => hudConVars.GetValueOrDefault(name)), (_loaded?.Assets?.ParticleSystemsByName, _loaded?.Assets?.ParticleMaterials));

                return (drawn, said);
            }, _shutdown).ConfigureAwait(false);
        }
        catch
        {
            // A read that throws lowers the barrier on its way out, and lets its fixed HUD go — in the same UI marshal, as
            // the success path does (review 25 item 2); the caller says why.
            _view.OnUi(() =>
            {
                try
                {
                    _readingMap = false;
                }
                finally
                {
                    EndLevelHud();
                }

                return 0;
            });
            throw;
        }

        // **Lowered in the marshal that shows the demo** (review 22 item 3): a separate marshal before `Apply` left a
        // gap in which a scrub built the old demo's moment against the new level's set. **And the queue is released in
        // it, after `Apply` and after the load's HUD is let go** (review 23 item 5): the next read cannot clear the world
        // before this demo is shown, nor fix its HUD before this load ends.
        return _view.OnUi(() =>
        {
            _readingMap = false;

            try
            {
                return _loads.IsCurrent(ticket)
                    ? Apply(decoded, read)
                    : Superseded(_demoLog, path);
            }
            finally
            {
                EndLevelHud();
                mine.TrySetResult();
            }
        });
    }

    /// <summary>Stops the background corpse pass for the demo and map being closed (D181).</summary>
    private void StopCorpseRecord()
    {
        _corpseRecording?.Cancel();
        _corpseRecording?.Dispose();
        _corpseRecording = null;
    }

    /// <summary>Starts simulating every corpse in the open demo in the background, straight through, for seeks to read (D181).</summary>
    /// <remarks>
    /// **The live viewer reads the record the moment it reaches a tick, and D179's replay covers the rest**, so a seek ahead of the
    /// pass still works — it is only slower. The pass has its own environment and entities and shares nothing writable with the
    /// render thread: the map's model frames are fixed once the map is read, and the record publishes a tick only after writing it.
    /// </remarks>
    private void StartCorpseRecord()
    {
        StopCorpseRecord();

        // The live corpses and the record step on the demo's one client clock (`CorpsePhysics.Clock`, B880 review 14).
        _models.Corpses.Clock = _timeline?.Clock ?? Tf2DemoSalvage.Core.Scene.ClientClock.None;

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_moments.Source is not TimelineMoments source || source.RecordedCorpses() is not { Count: > 0 } corpses)
        {
            return;
        }

        CorpseRecord record = new(corpses);
        _models.Corpses.Record = record;

        // **The corpse pass says what it heard, whichever path posed the corpse** — f12's 26990 death played none after a seek to
        // 26960, when only the record was read.
        _sound.ForgetCorpseSounds();
        _models.Corpses.FrictionHeard = _sound.CorpseFrictionHeard;
        _models.Corpses.ImpactHeard = _sound.CorpseImpactHeard;
        _corpseRecording = CancellationTokenSource.CreateLinkedTokenSource(_shutdown);

        Func<string, PropModels.ModelFrames?> geometry = _models.Geometry;
        Func<float, Tf2DemoSalvage.Animation.Animating.IvpRagdollWorld>? createWorld = _models.Corpses.CreateWorld;
        Tf2DemoSalvage.Animation.Animating.VphysicsSurfaceProps surfaces = _models.Corpses.Surfaces;
        float interval = source.IntervalPerTick;
        CancellationToken token = _corpseRecording.Token;
        Tf2DemoSalvage.Core.Scene.ClientClock clock = _models.Corpses.Clock;
        ILogger log = _renderLog;

        Stopwatch taken = Stopwatch.StartNew();

        // **Whatever ended it is said** (B876 review 9, Fable L5): a cancelled or failed record was silent, and the death cams
        // that read it (the checkpoint pass's) then aim at no corpse past where it stopped.
        CorpseRecording = record.Start(geometry, createWorld, surfaces, interval, token, clock).ContinueWith(
            ended =>
            {
                // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                string line = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{CorpseRecordLine}: {corpses.Count} bodies to tick {record.Reached} in {taken.Elapsed.TotalSeconds:F1} s");

                if (ended.Exception?.InnerException is OperationCanceledException && token.IsCancellationRequested)
                {
                    log.LogInformation("{Message}", $"{line} (cancelled)");
                }
                else if (ended.IsFaulted)
                {
                    log.LogError(ended.Exception, "{Message}", $"{line}; failed, death cams aim at no corpse past it");
                    ended.GetAwaiter().GetResult();
                }
                else
                {
                    log.LogInformation("{Message}", line);
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    /// <summary>The start of the line the corpse record writes when it ends, finished, cancelled or failed.</summary>
    public const string CorpseRecordLine = "corpse record";

    /// <summary>Cancels the pass on a demo or map change, and on shutdown through <see cref="_shutdown"/>.</summary>
    private CancellationTokenSource? _corpseRecording;

    /// <summary>The background corpse pass, held so its outcome is observed — a test awaits it, and a fault is not lost (D181).</summary>
    public Task CorpseRecording { get; private set; } = Task.CompletedTask;

    /// <summary>The overlay's words for the decode, which the decode's log lines use too (B613).</summary>
    private const string LoadingDecode = DecodeProgressLog.Stage;

    /// <summary>The overlay's words for the map read.</summary>
    private const string LoadingMap = "Loading the map";

    /// <summary>The overlay's words while the decode waits for a map being downloaded (B873 review 2).</summary>
    public const string LoadingFetch = "Fetching the map";

    /// <summary>The overlay's words for the model and sound precache.</summary>
    private const string LoadingAssets = "Loading models and sounds";

    /// <summary>Asynchronous loads not yet finished; the `--shot` patience waits while any is.</summary>
    private int _loadsInFlight;

    /// <summary>Says a load was overtaken, without touching anything.</summary>
    // The logger is a parameter because this is static (D83).
    private static DemoLoadResult Superseded(ILogger demoLog, string path)
    {
        // **The wording is `DemoLoadResult`'s** (B188, D90). This method was already static so it
        // could not reach the form — the same shape `DecodedDemo` was in before it moved, and the
        // same note applies: the only thing keeping the sentence here was the file it sat in.
        //
        // What is left is the logging, which is a side effect the result cannot perform for itself.
        DemoLoadResult result = DemoLoadResult.Superseded(path);

        demoLog.LogInformation("{Message}", result.Message);

        return result;
    }

    /// <summary>Which load is still the one wanted.</summary>
    /// <remarks>
    /// **Was `_loadsRequested` and four bare comparisons against it** (B188, D90). The policy — a
    /// newer request wins — needed no window to state and could only be reached by racing two real
    /// loads against a real 24-minute demo.
    /// </remarks>
    private readonly LoadTickets _loads = new();

    // `Decoded` and `Decode` were here until 2026-08-25. They are `DecodedDemo` in the Scene project
    // now (B188, D90). Nothing about them was ever window work: the static was made static when the
    // load went off-thread, precisely so it could not reach the form — so the only thing keeping it
    // here, and untested, was the file it sat in. That is the drift D89 names.

    /// <summary>
    /// The model facts the shown demo was decoded with — carried from the decode, an instrument (B873 review 3, item 12):
    /// a test reads which facts a load handed the build, the level's pakfile or the install alone.
    /// </summary>
    internal Core.Scene.IModelFacts? DecodedWith { get; private set; }

    /// <summary>The open demo's player as TF2's (D283), which draws the classes it has taken over; null with no demo.</summary>
    private DemoPlayback? _playback;

    /// <summary>
    /// What an entity list's predicted commands do to the local weapon (B862): the install's one machine (<see
    /// cref="WeaponMachine"/>). Without an install nothing runs, and the weapon keeps what the packets said.
    /// </summary>
    /// <remarks>
    /// **Shared by every host, on every thread**: the frame's, the walk ahead's, and every checkpoint's copy
    /// (<c>StateCopy.Immutable</c>). Its state is all on each host's own entities and list, the random stream's position
    /// included (<c>ClientEntityList.RandomStream</c>); the scripts and hooks it caches are not thread-safe, hence the lock.
    /// </remarks>
    internal Action<ClientEntityList, PredictedCommand, bool> WeaponPrediction() => (list, command, firstTime) =>
    {
        // ponytail: one lock over the whole run; per-cache locks if three threads predicting ever shows in a measure.
        lock (_weaponGate)
        {
            WeaponMachine()?.Run(list, command, firstTime);
        }
    };

    private readonly Lock _weaponGate = new();

    /// <summary>The machine and the install it was built for.</summary>
    private (GameContent Game, Scene.Prediction.TfWeaponPrediction Machine)? _weaponMachine;

    /// <summary>
    /// The machine built so far, without building one: a test seam, since a test install has no scripts whose reads would
    /// show when it was built.
    /// </summary>
    internal Scene.Prediction.TfWeaponPrediction? WeaponMachineBuilt
    {
        get
        {
            lock (_weaponGate)
            {
                return _weaponMachine?.Machine;
            }
        }
    }

    /// <summary>
    /// The install's weapon machine, built once with every weapon script read: `W_Precache` at level start
    /// (`c_world.cpp:149`), whose `PrecacheFileWeaponInfoDatabase` reads the manifest once a process and returns once the
    /// database holds anything (`weapon_parse.cpp:163-194`). Asked under <see cref="_weaponGate"/>.
    /// </summary>
    /// <returns>The machine, or null with no install.</returns>
    internal Scene.Prediction.TfWeaponPrediction? WeaponMachine()
    {
        if (_game is not { } game)
        {
            return null;
        }

        if (_weaponMachine is not { } built || !ReferenceEquals(built.Game, game))
        {
            ItemSchema? items = game.Weapons.Items;
            TfWeaponData scripts = new(path => game.HudArchives.Read(path));
            scripts.Precache();
            built = (game, new Scene.Prediction.TfWeaponPrediction(scripts, items is null ? null : new AttributeHooks(items), items));
            _weaponMachine = built;
        }

        return built.Machine;
    }

    /// <summary>Lets go of the open demo's player, and stops classifying its timeline.</summary>
    private void ClosePlayback()
    {
        _playback?.Dispose();
        _playback = null;
        _snapshotsLogged = 0;
        _classifying?.Cancel();
        _classifying?.Dispose();
        _classifying = null;
        Classifying = null;
    }

    /// <summary>Cancels the open demo's classification (B932) on a demo change, and on shutdown through <see cref="_shutdown"/>.</summary>
    private CancellationTokenSource? _classifying;

    /// <summary>The open demo's classification of its timeline off the window thread (B932), for a test to wait on; null with none.</summary>
    internal Task? Classifying { get; private set; }

    /// <summary>The token the latest classification was started with (B932), for a test to see it cancelled.</summary>
    internal CancellationToken ClassifyingCancel { get; private set; }

    /// <summary>
    /// The tick a load's classification reaches on every track first, asked as it starts (B933 reviews 1 and 2): the
    /// command line's `--tick` until the opening has sought there; 0 or less classifies each track to the end in turn.
    /// </summary>
    public Func<int> ClassifyFirstThrough { get; set; } = () => 0;

    /// <summary>Puts a decoded demo on screen. UI thread only.</summary>
    /// <param name="decoded">The demo and its timeline.</param>
    /// <param name="read">Whether the map was already read off-thread, or null to read it here.</param>
    /// <returns>What to tell the caller.</returns>
    /// <remarks>
    /// **Everything here touches the form, and the last thing it does is Direct3D**, which is why
    /// the split is where it is rather than a few lines either side. `LoadMap` reads a BSP and
    /// uploads textures to the device, and a device is owned by the thread that made it.
    /// </remarks>
    private DemoLoadResult Apply(DecodedDemo decoded, (bool Drawn, IReadOnlyList<string> Said)? read = null)
    {
        _effects.DropSkip();
        StopCheckpointPass();
        _demo = decoded.Demo;
        DecodedWith = decoded.Models;
        _timeline = decoded.Timeline;
        _items = decoded.Items;
        _precached = decoded.PreRead?.Precached;

        _camera.DemoOpening(_spectateWho());

        // **One call where there were six assignments, and that is the whole point** (B193). The
        // eyes, the viewmodels, the sound schedule and the appearance were each written inline
        // here, and three of them separately became a property nobody set — two of those shipped,
        // with the viewer suite green throughout. `DemoSystems` is the demo mirror of
        // `LevelSystems`: one place to read, and one place a test can reach.
        //
        // **Two ways to ask for autoplay, and only one of them is testable.** `--autoplay` is the
        // option (D118); the environment variable predates it and still works, because a shell
        // somewhere may already export it and silently dropping that would be a regression nobody
        // could see. The window is still the only place that reads the environment — a process-wide
        // variable is the business of whatever owns the process.
        (bool autoPlay, string autoPlayReason) = _view.AutoPlay;

        // **The doors, drawn by the demo player being rebuilt as TF2's** (D283 step 5): it reads the file again, one command
        // at a time, and runs to the tick each frame draws. The rest of the scene stays on the timeline until step 6.
        // **The view half is the pre-read's, not the timeline's** (D283 group G, 3c): the demo player's own lists, read
        // before any host runs. Only with a timeline until the scene's readers move to the host.
        ClosePlayback();
        _playback = _timeline is null || decoded.PreRead is not { } preRead || decoded.Interpolation is not { } schedule
            ? null
            : new DemoPlayback(
                Tf2DemoSalvage.Core.Container.DemoCommandReader.ReadFile(_demo.Path),
                (ushort)_demo.NetworkProtocol,
                _settings.Interp,
                _ => new ClientEntityList(_ => false, DecodedWith is { } models ? models.FactsOf : null)
                {
                    // Asked per player, not captured: the install can arrive after the demo (as `CorpseModels`).
                    Install = () => DecodedWith,

                    // The watcher's cvars, read where the client reads them (`tf_spectate_pyrovision` each render).
                    ClientConVars = name => _demoSystems.ClientConVars?.Invoke(name),
                    ClassModel = playerClass => _game?.Classes?.Model(playerClass),
                    ClassScripts = () => _game?.ClassAnimation,
                    TranslateActivity = (holder, activity, declared) =>
                        PlayerProps.TranslateActivity(holder, activity, _moment.Appearance, declared),
                    WeaponPoseParameters = holder => PlayerProps.WeaponPoseParameters(holder, _moment.Appearance),
                    ScenePlans = scene => _moment.Appearance.TauntForScene(scene),
                    ItemDefinitionAttribute = (definition, name) =>
                        _game?.Weapons.Items is { } items ? new AttributeHooks(items).DefinitionAttribute(definition, name) : null,

                    // Asked per update of a boosted player, the walk behind playback's too, so nothing is shared (B903).
                    CritRules = new CritWeaponRules(
                        player => _game?.Weapons is { } weapons &&
                            CritBoostEffects.WeaponCrits(weapons, weapons.Items is { } crits ? new AttributeHooks(crits) : null)(player),
                        player => CritBoostEffects.CanBeCritBoosted(
                            _game?.Weapons.Items is { } boosts ? new AttributeHooks(boosts) : null, player)),

                    // Read per frame: `Bind` makes the prediction after the playback (B862).
                    LocalPrediction = (tick, input, list) => _demoSystems.Prediction?.FrameThrough(tick, input, list),
                    CommandSimulation = WeaponPrediction(),

                    // Each fired shot and dispatch traced against the loaded map as it fires (D283 group G).
                    TempEntities = new ClientShots(() => _loaded?.Shots),
                },
                SnapshotSpacing.ForMachine(_demo.LastTick * preRead.IntervalPerTick),
                () => new DemoPlayer(preRead, schedule) { ConVars = _demoSystems.ViewConVars },
                () => new HudCarry(() => _game?.Weapons.Items));

        // The snapshots a seek lands from, copied off this thread (B940): a copy here was a hitch every spacing. A failure
        // is logged; a seek then replays from the snapshots taken before it.
        _playback?.RecordBehind().ContinueWith(
            ended => _demoLog.LogError(ended.Exception, "{Message}", "The recorder behind playback failed; a seek replays from its last snapshot"),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);

        // The timeline's listings classified off this thread (B932), map or none: left lazy, the first jump far ahead
        // classified every track here, 3 to 7 s on z1800. A failure is logged; a frame then classifies what it asks.
        if (_timeline is { } classified)
        {
            _classifying = CancellationTokenSource.CreateLinkedTokenSource(_shutdown);
            ClassifyingCancel = _classifying.Token;
            // How long it took beside the frames, which it gives way to (B933), and whether it finished, as it says itself
            // (review 1: a cancel just after it finished read as cancelled from the token).
            Stopwatch classifyingFor = Stopwatch.StartNew();
            int first = ClassifyFirstThrough();
            if (first > 0)
            {
                _demoLog.LogInformation("{Message}", string.Create(CultureInfo.InvariantCulture, $"timeline listings classified through tick {first} first"));
            }

            Task<bool> classifying = classified.ClassifyListingsAhead(_classifying.Token, first);
            Classifying = classifying;
            classifying.ContinueWith(
                ended => _demoLog.LogError(ended.Exception, "{Message}", "Classifying the timeline's listings failed; a frame classifies what it asks"),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default);
            classifying.ContinueWith(
                ended => _demoLog.LogInformation(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"timeline listings {(ended.Result ? "classified in" : "classification cancelled after")} {classifyingFor.Elapsed.TotalMilliseconds:0} ms, longest hold {classified.LongestListingHoldMs:0.0} ms ({classified.LongestListingHold})")),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion,
                TaskScheduler.Default);
        }

        // **The transport's length is the tick the demo player reads `dem_stop` on, not the header's count** (B937): the
        // engine plays to `dem_stop` and reads no count, and every reader of the transport's tick (sounds, console, camera)
        // is clamped to it. Read by the decode, off this thread (B937 review 3). With no demo player, the header's count.
        _demoSystems.Open(
            _timeline,
            _timeline?.StopTick ?? _demo.LastTick,
            _audio,
            autoPlay,
            autoPlayReason,
            _playback,
            decoded.PreRead is { } viewed && decoded.Interpolation is { } interpolated
                ? new DemoPlayer(viewed, interpolated) { ConVars = _demoSystems.ViewConVars }
                : null);

        _view.DemoOpened();
        _camera.DemoOpened();

        // **`_transport.SetDemoLength(_demo.LastTick)` was here, and it was the bug** (B223, D118).
        // `Open` starts autoplay; this line ran immediately afterwards and its last act is
        // `Playing = false`, which silently switched playback back off. `DemoSystems.Open` sets the
        // length itself now, before the clock exists, so there is no longer a gap for a second
        // caller to write into.

        // **The map may already have been read, off the UI thread (B146).** `LoadDemoAsync` does
        // that and passes what it found; the synchronous `LoadDemo`, which only tests call, passes null
        // and reads it here.
        (bool haveMap, IReadOnlyList<string> mapSaid) = read ?? ReadDemoMap(_demo.MapName);

        // The walk ahead (D284), so a jump past what has played lands from a snapshot near it rather than replaying up to
        // it on this thread. A failure is logged; a jump then lands from the snapshots it made, else replays here.
        // **After the map read** (D283 group G, step (C)): the walk's host traces each shot against the level as it fires
        // (`ClientShots`), and a shot fired before the level is read traces nothing, so its snapshots would lack it.
        _playback?.WalkAhead().ContinueWith(
            ended => _demoLog.LogError(ended.Exception, "{Message}", "The walk ahead of playback failed; a jump past its snapshots replays here"),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);

        // **Here as well as on the load worker, because there are TWO load paths and only one of
        // them went through the worker.** `LoadDemoAsync` is every production route today — the
        // playlist, the command line and `--shot`; `LoadDemo`, which only tests call, calls Apply directly
        // (review 25 item 4: the command line used it when this was written). The first attempt
        // put the precache only in the async path, so launching with a demo on the command line
        // precached nothing at all and the 425 ms stall was still in the log — which is
        // `docs/memory/one-place-or-it-drifts.md`, and the log is what caught it.
        //
        // Cheap to call twice: `EntityModelSet.Add` skips a model it already holds, so on the async
        // path this finds the work already done and returns.
        //
        // After `haveMap` rather than before, because packing reads the geometry the MAP read
        // decoded into `_assets.EntityModels`. Called earlier it would find nothing, mark every path
        // as seen, and models would never load at all.
        //
        // **This path reads `_game` rather than a returned value** (B208), unlike the one in
        // `LoadDemoAsync`, and the difference is real: here the map may have been read on either
        // path — `read ?? ReadDemoMap(...)` — so there is no single call whose result could carry it.
        // The comment above is the whole of the guarantee here, which is exactly why the other call
        // site was changed to carry it structurally instead.
        //
        // **The scripts of every sound the client emits and no demo carries** (B415), set here by the load alone (B814 review
        // 1): after the map read, because that is what opens the install whose scripts name them.
        _demoSystems.AddEffectSounds(_game, _items.Carried);
        PrecacheTheDemosLevel(_precached, _items);

        // **Where the memory is, once everything is loaded** (B407): the process held ~16 GB after a map load and nobody could say
        // whether that was the managed heap or native memory (textures, the device). The two numbers answer it.
        //
        // **One blocking, compacting collection first** (D199, B433). A load allocates many GB and reaches few gen2
        // collections, so the dead half stayed committed and the line reported it as if live. Collected here, the
        // working set gives it back and the heap figure is the live set. Paid once per load, about a second.
        long collectAt = Stopwatch.GetTimestamp();
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
#pragma warning disable S1215 // The owner chose this collection (D199): the load's dead gigabytes stay committed without it.
        // Aggressive, not Forced: Forced left 8.7 GB committed on z1800 (working set 9.6 GB against a 4.5 GB live heap);
        // Aggressive also decommits the freed regions, which is what hands them back to Windows.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
#pragma warning restore S1215
        double collectMs = Stopwatch.GetElapsedTime(collectAt).TotalMilliseconds;

        GCMemoryInfo heap = GC.GetGCMemoryInfo(GCKind.FullBlocking);
        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _log.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"memory after load (after a {collectMs:F0} ms full collection): working set {Environment.WorkingSet / 1048576d:F0} MB, live managed heap {heap.HeapSizeBytes / 1048576d:F0} MB " +
                $"(committed {heap.TotalCommittedBytes / 1048576d:F0} MB, fragmented {heap.FragmentedBytes / 1048576d:F0} MB); " +
                $"entity model vertices {_models.Vertices.Count:N0} in {_models.VertexBytes / 1048576d:F0} MB"));

        // **Every reason the map read gave, kept to the end, the map's own first** (B556, D224): the load's last status
        // replaced them with a bare "(map not found)", so a failed download's reason and a missing install were said and then
        // overwritten. A bare `map not found` is said only when the map drew nothing and the read gave no reason (a map with
        // no faces).
        IReadOnlyList<string> told = !haveMap && mapSaid.Count == 0 ? [MapNotFound] : mapSaid;

        _view.Status = _loaded?.Problem
            ?? (_demo.Describe() + (told.Count == 0 ? string.Empty : "  (" + string.Join("; ", told) + ")"));

        // **A marker pass ran here so opening a demo showed the players standing where they
        // started, rather than an empty map waiting for someone to press play** (D98). The intent
        // survives the markers: `ShowMoment` below draws the first tick's MODELS for the same
        // reason, which is the half that was always the better answer.

        _view.DemoShown();

        return new DemoLoadResult(DemoLoadOutcome.Loaded, _view.Status);
    }

    /// <summary>Puts the form back into a state with no demo, and says why. UI thread only.</summary>
    private DemoLoadResult CouldNotOpen(string path, Exception failure)
    {
        _effects.DropSkip();
        StopCheckpointPass();
        _demo = null;
        _timeline = null;
        _items = [];
        _precached = null;
        ClosePlayback();

        // **`DemoSystems.Open` with no timeline IS "close the demo", and calling it is what makes
        // this path complete** (B228). It was three hand-written lines — the clock, the transport
        // length, and nothing else — while `Open`'s null path clears every source there is: eyes,
        // viewmodels, moments, the open sound demo, the appearance and the loops in flight.
        //
        // That gap mattered as of 2026-08-29. The sound schedule used to be cleared by the LEVEL
        // teardown, which meant a failed load happened to be covered from the side; removing that
        // (it silenced every run, B228) leaves this the only place a failed load can let go of the
        // previous demo's sounds. Two hand-maintained lists of what a demo owns is the shape that
        // let three sources go missing separately in B193.
        _demoSystems.Open(_timeline, lastTick: 0, _audio, autoPlay: false, autoPlayReason: string.Empty);

        // **The wording is `DemoLoadResult`'s** (B188, D90), which also keeps the status line and
        // the returned message identically worded by construction rather than by `_status.Text`
        // being read back — two wordings for one event is how a log and a window come to disagree.
        DemoLoadResult result = DemoLoadResult.CouldNotOpen(path, failure);

        _view.Status = result.Message;

        _demoLog.LogWarning(failure, "{Message}", $"opening {System.IO.Path.GetFileName(path)}");

        return result;
    }
}
