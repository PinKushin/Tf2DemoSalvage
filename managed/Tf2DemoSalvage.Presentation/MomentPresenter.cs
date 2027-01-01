using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a window knows about a moment that the demo does not.</summary>
/// <param name="CurrentTick">Where the transport says playback is.</param>
/// <param name="FirstPerson">Whether the view is through a player's eyes.</param>
/// <param name="Followed">The entity being spectated, or null.</param>
/// <param name="Eye">That player's camera, or null when nobody's eyes are available.</param>
/// <param name="ViewmodelFieldOfView">The user's viewmodel field of view, in degrees.</param>
/// <param name="DrawViewmodel">
/// Whether the weapon in hand is drawn — Valve's <c>r_drawviewmodel</c> (B166). A setting like the
/// field of view beside it, defaulted true because Valve ships it at <c>"1"</c>.
/// </param>
/// <param name="Playing">
/// Whether playback is running rather than paused — <c>engine-&gt;IsPaused()</c>, which clears
/// <c>s_bInterpolate</c> for every entity at once (<c>c_baseentity.cpp:3226</c>) so a paused client
/// draws last-received positions with no <c>cl_interp</c> delay (B399).
/// </param>
/// <remarks>
/// **Five values, and every one of them is genuinely the window's.** The camera mode is a UI state,
/// the transport tick is a control's position, the eye needs the viewport's aspect, and the field of
/// view is a setting. Everything else a moment needs — who is where, at what tick rate — belongs to
/// the recording and is read from <see cref="IMomentSource"/>.
/// </remarks>
/// <param name="FlipViewModels">The watcher's own <c>cl_flipviewmodels</c> (B515).</param>
/// <param name="UseMinViewmodels">The watcher's own <c>tf_use_min_viewmodels</c> (B525).</param>
/// <param name="LightAverage">The watcher's own <c>r_lightaverage</c> (B676).</param>
/// <param name="LightInterp">The watcher's own <c>r_lightinterp</c> (B676).</param>
/// <param name="WorldLights">The watcher's own <c>r_worldlights</c> (B676).</param>
/// <param name="AmbientBoost">The watcher's own <c>r_ambientboost</c> and its two thresholds (B672); null is their defaults.</param>
/// <param name="RealTime">`gpGlobals->realtime`, the window's wall clock, which jiggle bones step on (B615), a seek's ticks apart (`SpringTime`); null is none.</param>
/// <param name="ViewerPaused">Whether the viewer itself is paused, which holds the jiggle bones (D279, B912).</param>
/// <param name="Jumps">The transport's count of jumps, after which a held jiggle bone re-seeds (D279 review 3).</param>
/// <param name="DistanceFactor">The local player's `GetFOVDistanceAdjustFactor()` (B1244).</param>
public readonly record struct MomentView(
    int CurrentTick,
    bool FirstPerson,
    int? Followed,
    FreeCamera? Eye,
    float ViewmodelFieldOfView,
    bool DrawViewmodel = true,

    // **Whether playback is RUNNING, which decides whether anything is interpolated at all** —
    // `engine->IsPaused()` clears `s_bInterpolate` for every entity at once
    // (`c_baseentity.cpp:3226`), and a paused client then draws last-received positions (B399).
    // Genuinely the window's, like the transport tick beside it: the recording cannot know whether
    // someone has pressed pause.
    bool Playing = true,

    // The watcher's `cl_flipviewmodels` (B515), a setting like `r_drawviewmodel`.
    bool FlipViewModels = false,

    // The watcher's `tf_use_min_viewmodels` (B525), the same kind of thing.
    bool UseMinViewmodels = false,

    // The watcher's `r_lightaverage` and `r_lightinterp` (B676), the same kind of thing.
    bool LightAverage = true,
    float LightInterp = 5f,
    int WorldLights = 4,

    // The watcher's `r_ambientboost` and its two thresholds (B672); null is their defaults.
    AmbientBoostSettings? AmbientBoost = null,

    // `gpGlobals->realtime`: the window's wall clock, which the jiggle bones step on (B615); null is none.
    double? RealTime = null,

    // Whether the VIEWER is paused, which a pause recorded in the demo is not (D279, above Valve): the jiggle bones hold (B912).
    bool ViewerPaused = false,

    // The transport's jumps (`PlaybackPresenter.Jumps`): a held jiggle bone re-seeds after one (D279 review 3).
    int Jumps = 0,

    // The local player's `GetFOVDistanceAdjustFactor()`: what a scope takes off every fade's distance (B1244).
    float DistanceFactor = 1f);

/// <summary>Samples a moment from the demo and hands it to the scene.</summary>
/// <remarks>
/// **This was `MainForm.ShowMoment` and the two buffers it filled** (B188, D90). The owner's
/// question is what found it — *"does the view need to hold them to pass them on?"* — and the answer
/// was no: the window held the demo, a `List&lt;ScenePlayer&gt;` and a `List&lt;SceneProp&gt;`
/// only because the sampling happened there.
///
/// `IMomentSource` lets a test hand it a moment without a demo.
///
/// **One path from "which moment" to "what is drawn".** Scrubbing and playing both come through
/// here, so the two cannot disagree about what a tick looks like — which they did once, when
/// playback and the scrub bar each built the scene their own way.
/// </remarks>
public sealed class MomentPresenter
{
    private readonly MomentScene _moment;
    private readonly FrameLedger _ledger;
    private readonly ILogger _render;

    /// <summary>Averages the rebuild cost, since the threshold report cannot see this rate.</summary>
    private readonly MomentCostLog _cost = new();

    /// <summary>What <see cref="Show"/> measured, waiting for <see cref="PoseNow"/> to complete it.</summary>
    private MomentPhases _built;

    /// <summary>The moment <see cref="_built"/> belongs to, or null before the first build.</summary>
    private MomentInfo? _builtFor;

    /// <summary>What the last <c>Show</c> told the moment, for a test.</summary>
    internal MomentInfo? BuiltFor => _builtFor;

    /// <summary>Sampling ticks for the build being held, reported with the pose.</summary>
    private long _sampled;

    /// <summary>What PlayersAt cost, of the sampling total, for B258.</summary>
    private long _playerTicks;

    /// <summary>Whether the held build has already been posed, so a repaint does not pose it again.</summary>
    private bool _posed;

    // **`_rebuilt` was here until B385**, guarding the first frame against an empty interpolation set
    // so that a cold start interpolated everything. There is no set to be empty any more: the source
    // answers `ShouldInterpolate` from the recording, and a freshly created entity answers it the same
    // way on its first frame as on its thousandth. The first-frame special case went with the field.

    /// <summary>The players at a moment, refilled each time rather than reallocated.</summary>
    private List<ScenePlayer> _players;

    /// <summary>The players a full show fills, and the ones an entities-only show (a seek's batch) fills (B876 review 9).</summary>
    private readonly List<ScenePlayer> _fullPlayers = [];

    private readonly List<ScenePlayer> _batchPlayers = [];

    /// <summary>
    /// The players the last frame was built from — interpolated while playing, last received while paused — for an
    /// effect that follows one, which must stand where he was drawn (B523). Refilled by <see cref="Show"/>.
    /// </summary>
    public IReadOnlyList<ScenePlayer> Players => _players;

    /// <summary>What the installed game says they look like.</summary>
    public IPlayerAppearance Appearance => _moment.Appearance;

    /// <summary>The whole tick the last frame showed; null before any frame.</summary>
    private int? _shownTick;

    /// <summary>
    /// <see cref="Players"/> when the last frame showed this tick, else null — for a trace that must meet a player
    /// where his hitboxes were posed, and a replay over other ticks that must not be handed this frame's (B526).
    /// </summary>
    /// <param name="tick">The whole tick asked about.</param>
    /// <returns>The frame's players, or null when the frame was of another tick or there has been none.</returns>
    /// <remarks>
    /// **A frame drawn between a seek's batches is handed the last full show's players** (B876 review 9, Fable M3, Gemini): it
    /// draws that show's instances (`MomentScene.Drawn`), so its shadows and head labels stand where they were drawn, whatever
    /// tick the transport names; the batch's are its own poses' only.
    /// </remarks>
    public IReadOnlyList<ScenePlayer>? PlayersShownAt(int tick)
    {
        if (!_moment.EntitiesOnly && ReferenceEquals(_players, _batchPlayers))
        {
            return _fullPlayers;
        }

        return _shownTick == tick ? _players : null;
    }

    /// <summary>The props at a moment, refilled each time.</summary>
    private readonly List<SceneProp> _props = [];

    /// <summary>Wires a presenter to the scene it fills.</summary>
    /// <param name="moment">The scene being assembled.</param>
    /// <param name="ledger">Where the per-second frame counters live.</param>
    /// <param name="render">The render log, for slow-step reports.</param>
    /// <exception cref="ArgumentNullException">A collaborator is null.</exception>
    public MomentPresenter(MomentScene moment, FrameLedger ledger, ILogger render)
    {
        ArgumentNullException.ThrowIfNull(moment);
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(render);

        _moment = moment;
        _players = _fullPlayers;
        _ledger = ledger;
        _render = render;
    }

    /// <summary>The demo being shown, or null when none is open.</summary>
    /// <remarks>
    /// **Set when a demo opens, beside `SpectatorView.Eyes` and `MomentScene.Viewmodels`** — the
    /// two sources this one joins. `DemoSystems.Open` sets all three, so a demo that fails to decode
    /// clears every one of them rather than leaving one behind pointing at the previous recording.
    /// </remarks>
    /// <remarks>
    /// **And it hands the scene the side-effect-free player query** a seek needs to recover when each activity began
    /// (D233); a demo opened without it would key every roll on the landing tick.
    /// </remarks>
    public IMomentSource? Source
    {
        get => _source;
        set
        {
            _source = value;
            _moment.ForgetOwners();

            // The held build is the old source's: with none held, `NextFrame` and `PoseNow` return first.
            _builtFor = null;

            // A seek under way was the old source's (B1224).
            _windowSprings = null;
            _springsAhead = 0d;
        }
    }

    private IMomentSource? _source;

    /// <summary>The models each posed instance's decals are given to.</summary>
    /// <param name="models">The models.</param>
    /// <exception cref="ArgumentNullException"><paramref name="models"/> is null.</exception>
    public void Hear(EntityModelSet models)
    {
        ArgumentNullException.ThrowIfNull(models);

        _heard = models;
    }

    /// <summary>The models <see cref="Hear"/> named.</summary>
    private EntityModelSet? _heard;

    /// <summary>Where the players' appearance comes from, or null when nothing can build one.</summary>
    /// <remarks>
    /// **This was `MainForm.EnsureWeaponRoles`** (B188, D90): one line in the window, called every
    /// frame, reaching for the demo and the game install. It is a property rather than a
    /// constructor argument because the appearance depends on two things with different lifetimes —
    /// a demo, and an install located later — so there is no moment at which a finished one could be
    /// handed over.
    /// </remarks>
    public IAppearanceSource? Appearances { get; set; }

    /// <summary>The tick interval used by the last <see cref="Show"/>, for tests.</summary>
    /// <remarks>
    /// **Exposed because the alternative was worse.** The interval reaches `MomentScene` inside a
    /// `MomentInfo` that nothing hands back, so asserting it would otherwise need a fake scene —
    /// a second implementation of a large class, to observe one float.
    /// </remarks>
    public float LastInterval { get; private set; }

    /// <summary>`g_pClientMode->ShouldDrawViewModel()` for the moment last shown (<see cref="LocalPlayerVisibility.DrawsViewmodel"/>).</summary>
    public bool DrawsViewmodel { get; private set; } = true;

    /// <summary>What the last <see cref="Show"/> spent sampling, and its build's phases, in stopwatch ticks.</summary>
    public (long Sampled, MomentPhases Built) LastBuild => (_sampled, _built);

    /// <summary>The most recent rebuild-cost line, or null before one has been produced.</summary>
    /// <remarks>For <c>--measure</c>. Read and cleared by the caller so a line is printed once.</remarks>
    public string? LastCost { get; set; }

    /// <summary>While true, the frames shown are a skip's — its batches and the one it lands on — which read on from the last.</summary>
    /// <remarks>Not <c>FramePresenter.Skipping</c>, which is also true while a rewind rebuilds (B873 review 10, Sonnet).</remarks>
    public bool ShowsSkipFrames { get; set; }

    /// <summary>
    /// While true, the shows are a seek's ticks before its window (D275): the host stands on each for the HUD, nothing is built
    /// or posed, and no vision flags are computed (B873 review 12, item 7).
    /// </summary>
    public bool PreRolls { get; set; }

    /// <summary>
    /// Opens or closes one host frame (`_Host_RunFrame`): every show between the two is that frame's — its skip batches, its
    /// landing, a reprojection after the camera moved — with one <c>FRAME_START</c> and one `OnRenderStart` (B873 review 10,
    /// items 1-2).
    /// </summary>
    /// <param name="open">True at the frame's start, false at its end.</param>
    /// <remarks>
    /// **The engine renders once per host frame, after all its read loops** (`cdll_client_int.cpp:2151` runs at
    /// FRAME_RENDER_START, `:2194` is the only `ProcessOnDataChangedEvents`): a frame that read two batches draws the second's
    /// tick with the read tick it started from, and a reprojection in the frame a paused seek landed on is the landing's
    /// frame, not a paused frame of its own. A show outside a host frame — a test, a scrub on the window thread — keeps the
    /// rule by ticks.
    /// </remarks>
    public void HostFrame(bool open)
    {
        _inHostFrame = open;

        // The source's, whose frame keeps one answer to a jump waiting on the walk (D270).
        (Source as DemoMoments)?.HostFrame(open);
    }

    /// <summary>
    /// A seek's pre-roll window tick is its own frame of the playthrough (D270, B876), though several are posed inside one host
    /// frame of the viewer's: the next show reads on from the last and renders its own `OnRenderStart`.
    /// </summary>
    public void NextPreRollFrame()
    {
        if (_inHostFrame)
        {
            // Its own frame for the source too: a jump that waited in the last pre-roll frame is asked again (round 9).
            (Source as DemoMoments)?.HostFrame(open: true);
        }
    }

    /// <summary>Whether a host frame is open (<see cref="HostFrame"/>).</summary>
    private bool _inHostFrame;

    /// <summary>
    /// While true, every show samples as a playing frame whatever the transport says: a seek's window ticks, which are the
    /// playthrough's played frames even when the seek was made paused (D270; B876 review 7 C), and the frames drawn between
    /// its batches, which draw the window tick posed last (B944 review 6). Set at the first window tick, given back by the
    /// landing or a drop. The landing keeps its own.
    /// </summary>
    public bool PlaysThrough { get; set; }

    /// <summary>
    /// Whether what is read now samples as a playing frame: the window's own <paramref name="playing"/>, or a seek's window
    /// tick (<see cref="PlaysThrough"/>). The rule the cameras and the bullets read, and the show's own test below, so a
    /// window tick's camera and bullets follow the bodies its show drew (D270; Sonnet, Fable, B944 reviews 4-5).
    /// </summary>
    /// <param name="playing">Whether the window plays.</param>
    public bool SamplesPlaying(bool playing) => PlaysThrough || playing;

    /// <summary>Runs the client to a moment before anything asks where it stands: its server pause, its cameras, its HUD.</summary>
    /// <param name="tick">The moment.</param>
    /// <param name="playing">Whether the transport plays.</param>
    public void Run(double tick, bool playing) => Source?.Run(tick, SamplesPlaying(playing));

    /// <summary>Shows the moment at a tick.</summary>
    /// <param name="tick">The moment, which may fall between ticks.</param>
    /// <param name="view">What the window knows and the recording does not.</param>
    /// <remarks>
    /// **Silent with no source**, because the render loop calls this without asking whether a demo
    /// is open — a resize or a repaint arrives before anything is loaded.
    /// </remarks>
    public void Show(double tick, in MomentView view)
    {
        if (!view.Playing && SamplesPlaying(view.Playing))
        {
            // A played frame steps its jiggle springs too (D279 review 7): the landing carries the playthrough's swing.
            ShowAs(tick, view with { Playing = true, ViewerPaused = false });
        }
        else
        {
            ShowAs(tick, view);
        }
    }

    /// <summary>Builds the players' appearance at the level's precache, so the first frame finds it built.</summary>
    /// <remarks>
    /// As `W_Precache` reads the weapon scripts at level start (`PrecacheFileWeaponInfoDatabase`, `c_world.cpp:149`; B933).
    /// **A malformed `scenes.image` is logged and left for the first frame** (B933 reviews 16-18), which tries again and
    /// throws as it did before the build moved here: the load does not refuse the demo, nor skip what follows it. It is
    /// the one failure that reaches here: a file the archives cannot read answers null (`GameArchives.ReadUntimed` takes
    /// the error per source), and `SceneImage.Read` or a scene's decode (`TauntFor`, `ValveLzma.Decode`) throws on an
    /// image that is malformed.
    /// </remarks>
    public void PrecacheAppearance()
    {
        try
        {
            EnsureAppearance();
        }
        catch (InvalidDataException failure)
        {
            _render.LogWarning(failure, "{Message}", "the players' appearance could not be built at the precache; the first frame tries again");
        }
    }

    /// <summary>Builds the players' appearance once both the demo and the install are there; free after that.</summary>
    private void EnsureAppearance()
    {
        if (Appearances is { } appearances)
        {
            _moment.Appearance = appearances.Ensure(_moment.Appearance);
        }
    }

    /// <summary>
    /// `gpGlobals->realtime` as the jiggle bones read it (B615) — the window's clock, except that **a seek's window ticks are a tick
    /// apart**, as they are when played at 1x (D270, above Valve; B1224), the landing one more, and the clock goes on from there. On the
    /// window's own clock a tick took what the machine took to pose it, so a spring landed elsewhere at each seek. The HUD's is
    /// `FramePresenter.HudClockAt`.
    /// </summary>
    /// <param name="wall">The window's clock; null is none, and stays so.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <returns>The clock.</returns>
    private double? SpringTime(double? wall, double interval)
    {
        if (wall is not { } now)
        {
            return null;
        }

        if (PlaysThrough || _windowSprings is not null)
        {
            double clock = (_windowSprings ?? (now + _springsAhead)) + interval;

            _springsAhead = clock - now;
            _windowSprings = PlaysThrough ? clock : null;
        }

        return now + _springsAhead;
    }

    /// <summary>The clock the seek's last window tick was posed at; null outside one.</summary>
    private double? _windowSprings;

    /// <summary>How far the springs' clock is ahead of the window's, from the seeks so far.</summary>
    private double _springsAhead;

    /// <summary><see cref="Show"/>'s body, under the view it settled on.</summary>
    private void ShowAs(double tick, in MomentView view)
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'source'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Source is not { } source)
        {
            return;
        }

        // **Before the sampling and outside both timers, which is where it was and where it
        // belongs.** It is free after the first call, but the FIRST reads the weapon scripts out of
        // the archives and each one costs an ICE decryption — so counting it as sampling reports one
        // enormous `sampling` spike for work that is not sampling, and counting it as posing moves
        // the same lie one column along.
        //
        // **The return value IS the wiring.** The version of this that wrote into
        // `MomentScene.Appearance` as a side effect is the one that shipped B193 — every weapon
        // suffix answering null and every player animating in the generic primary pose, with the
        // suite green.
        EnsureAppearance();

        // **Timed because three untimed steps once hid 129 ms of a 133 ms pose** (B191). The column
        // moved out of the window with the sampling it measures.
        long sampledAt = Stopwatch.GetTimestamp();

        // The camera already ran this frame's tick, so this finds it drawn (`ViewerPresenter.Show`); a caller with no camera
        // runs it here. A held frame draws its last received positions (B399).
        source.Run(tick, view.Playing);
        _players = _moment.EntitiesOnly ? _batchPlayers : _fullPlayers;
        source.PlayersInto(_players);
        _shownTick = (int)Math.Floor(tick);

        // **Split because the whole of B258 rests on which half this is**, and it was about to be
        // assumed. `sample` is 2.0 ms of a 5.2 ms rebuild, and the plan — interpolate only what was
        // visible last frame, as `ShouldInterpolate` does — pays off against six hundred PROPS and
        // barely at all against two dozen players, who are nearly all visible anyway.
        long playersAt = Stopwatch.GetTimestamp();

        source.PropsInto(_props);
        DrawsViewmodel = LocalPlayerVisibility.DrawsViewmodel(view.DrawViewmodel, _players, source.Recorder, view.Followed);
        ClientShells.KeepOnly(_props, view.FirstPerson ? view.Followed : null, DrawsViewmodel);

        // **What the read through this frame precached, loaded in this frame** (D283 group D, D286): `SetModel` loads a
        // `RES_PRELOAD` entry inside the message read, before the frame draws. From the whole record, so a seek past the
        // host's reach loads what playing there did (D270).
        _moment.Loader?.Arrive(source.Precached, tick);

        long sampleTicks = Stopwatch.GetTimestamp() - sampledAt;

        _playerTicks = playersAt - sampledAt;

        _ledger.Sampled(sampleTicks);

        LastInterval = source.IntervalPerTick;

        // **A seek's tick before its window is heard, not drawn**: the host stands on it for the HUD, and nothing is built. The
        // frame between batches poses nothing either, so it keeps drawing the last frame drawn, not this tick (D292).
        if (PreRolls)
        {
            _posed = true;
            _reposing = false;
            return;
        }

        MomentInfo info = new(
            tick,
            view.CurrentTick,
            view.FirstPerson,
            view.Followed,
            view.Eye,
            LastInterval,
            view.ViewmodelFieldOfView,
            DrawsViewmodel,

            // From the recording, not from the window: the round is something the demo knows
            // and the viewer cannot derive.
            source.RoundState,

            // The same, and for the same reason: who recorded it (B354). The vision filters are not his own list any more
            // but the frame's flags, `Vision` below (B873 review 7, item 2).
            source.Recorder,
            source.HolidayVisionFlags,
            source.ServerTime,
            source.HalloweenScenario,
            view.FlipViewModels,
            view.UseMinViewmodels,
            view.Playing,
            view.LightAverage,
            view.LightInterp,
            view.WorldLights,
            view.AmbientBoost,
            source.DormantPlayers,
            SpringTime(view.RealTime, LastInterval),
            _entityDormant ??= entity => Source?.IsDormant(entity) == true)
        {
            LastReceived = _lastReceived ??= entity => Source?.LastReceived(entity),
            // Which model each slot's occupant holds, for the loader's references (D283 group D).
            EntityModel = _entityModel ??= entity => Source?.ModelOf(entity),
            HiddenPropAt = _hiddenPropAt ??= entity => Source?.HiddenProp(entity),
            Vision = source.Vision,

            // The client's clocks: the time it ran (held through a server pause, B880 review 14 item 1), curtime (moved by a
            // slam too, item 5) and the highest curtime so far, `FrameAdvance`'s — one object (B880 review 15, item 14).
            Clock = source.Clock,

            LocalChargeGlow = source.LocalChargeGlow,
            Shake = source.Shake,

            // Above Valve, D279: nothing drawn moves while the viewer is paused (B912).
            HoldsJiggle = view.ViewerPaused,
            JiggleJumps = view.Jumps,
            DistanceFactor = view.DistanceFactor,
        };

        // **Selection only. The pose is `Pose`, and it runs after the camera** (B255).
        _built = _moment.Build(_players, _props, info);
        _builtFor = info;
        _sampled = sampleTicks;
        _posed = false;
        _reposing = false;
    }

    /// <summary><see cref="MomentInfo"/>'s questions of the source, each made once (B69 review: no closure per <c>Show</c>).</summary>
    private Func<int, bool>? _entityDormant;

    private Func<int, ScenePlayer?>? _lastReceived;

    private Func<int, SceneProp?>? _hiddenPropAt;

    private Func<int, string?>? _entityModel;

    /// <summary>A new render frame: the moment held from an earlier frame is posed again, at this frame's real time (B744).</summary>
    /// <param name="realTime">`gpGlobals->realtime` now; null is none.</param>
    /// <param name="viewerPaused">Whether the viewer is paused, which holds the jiggle bones (D279, B912).</param>
    /// <remarks>
    /// **The engine rebuilds every skeleton every frame, paused or not.** `OnRenderStart` runs `InvalidateBoneCaches` each
    /// render frame (`cdll_client_int.cpp:2163`), so `SetupBones` sees `m_iMostRecentModelBoneCounter != g_iModelBoneCounter`
    /// and builds again (`c_baseanimating.cpp:2874-2911`). Nothing on that path tests for a pause. A paused frame's
    /// animation stands still because `curtime` does, but the jiggle bones step on `gpGlobals->realtime`
    /// (`c_baseanimating.cpp:1586`) and settle. Posing a held build once per build, as this did, froze them mid-swing.
    ///
    /// No build ran for a re-pose, so it is not reported as one: the cost line's mean is over rebuilds (B243), and a pose
    /// alone is not a rebuild. A playing frame's `Show` replaces the held build before the pose, which drops the re-pose
    /// unread. A real time that cannot be read keeps the last one, so the jiggle clock does not fall to demo seconds.
    /// </remarks>
    public void NextFrame(double? realTime, bool viewerPaused = false)
    {
        // The dynamic loader steps every render frame, paused too, and before this frame's show (D283 group D); a paused
        // frame stays frozen (D279), so what finishes while paused shows on resume. A skip's frames run whatever
        // the transport says, a paused seek's among them, so what they finish shows at the landing.
        _ = _moment.StepLoads(frozen: viewerPaused && !ShowsSkipFrames);

        // Stryker disable once : a mutant that empties the guard body leaves 'info' unassigned (CS0165), and Safe Mode then
        // drops every mutation in this method — B410.
        if (_builtFor is not { } info || !_posed)
        {
            return;
        }

        // A frame drawn between a seek's batches draws the window's last tick again, so its springs hold at that tick (B1224).
        // A seek dropped since holds nothing.
        double? between = PlaysThrough ? _windowSprings : null;
        _repose = between ?? (realTime + _springsAhead) ?? info.RealTime;
        _reposeHeld = viewerPaused || between is not null;
        _reposing = true;
        _posed = false;
    }

    /// <summary>Whether the next <see cref="PoseNow"/> re-poses the held build rather than posing a new one (B744).</summary>
    private bool _reposing;

    /// <summary>The real time a re-pose runs at.</summary>
    private double? _repose;

    /// <summary>Whether a re-pose holds the jiggle bones, because the viewer is paused (D279, B912).</summary>
    private bool _reposeHeld;

    /// <summary>Poses the moment already built, once the view for this frame exists.</summary>
    /// <param name="frustum">The view being drawn, for the cull that precedes the pose (B254).</param>
    /// <param name="views">The views' leaf lists the scene collates over before posing (B262).</param>
    /// <remarks>
    /// **Called after `PlaceCamera` and not from `Show`**, because the engine computes the view
    /// before it decides what is visible and long before it sets up any bones — `SetUpView`, then
    /// `BuildWorldLists`, then `BuildRenderablesList`, then the draw that reaches `SetupBones`
    /// (B255). Posing inside `Show` meant the newest frustum available was the previous frame's.
    ///
    /// **Silent when there is nothing built**, which is every frame before a demo is open and every
    /// frame a resize arrives on — the same reason <see cref="Show"/> is.
    ///
    /// **Guarded against posing twice for one build**, because the frame loop is not the only caller
    /// of a repaint: a paused viewer draws repeatedly off one moment, and posing again per draw is
    /// exactly the per-frame cost this change exists to remove.
    /// </remarks>
    /// <param name="eye">
    /// <c>CurrentViewOrigin()</c> — where this frame is drawn from, in EVERY camera mode (B365).
    /// It arrives here rather than in <see cref="MomentInfo"/> because the view does not exist when
    /// the moment is built, and it comes from the device so that it is the same origin the frustum
    /// beside it was built from.
    /// </param>
    /// <param name="screen">The main view for the static props' screen fades (B432), from the same device.</param>
    /// <param name="monitor">Whether a monitor can draw this frame, so the first-person player is worth posing (B511).</param>
    public void PoseNow(
        ViewFrustum frustum = default,
        RenderableViews views = default,
        (float X, float Y, float Z)? eye = null,
        ScreenFadeView? screen = null,
        bool monitor = true)
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'info'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (_builtFor is not { } info || _posed)
        {
            return;
        }

        _posed = true;

        // Each instance posed is given its model's decals, from the host this moment is read from.
        if (_heard is { } models)
        {
            models.Decals = ClientDecals.Of((Source as DemoMoments)?.Host)?.Models;
        }

        // A re-pose of the held build (B744): the frame's real time, and no rebuild to report.
        if (_reposing)
        {
            _reposing = false;
            info = info with { RealTime = _repose, HoldsJiggle = _reposeHeld };
            _builtFor = info;
            _ledger.Posed(_moment.Pose(info, frustum, views, eye, screen, monitor).Pose);

            return;
        }

        MomentPhases posing = _moment.Pose(info, frustum, views, eye, screen, monitor);

        // **One line per rebuild, not two.** The two halves are measured apart and read together;
        // reporting each on its own would put `advance`'s parts in separate lines that a reader has
        // to add up, and the residual columns would stop meaning anything.
        MomentPhases phases = _built with
        {
            Total = _built.Total + posing.Total,
            Pose = posing.Pose,
            Weapons = posing.Weapons,
            Viewmodel = posing.Viewmodel,
            ViewmodelCounters = posing.ViewmodelCounters,
            ViewmodelSplit = posing.ViewmodelSplit,
            Counters = posing.Counters,

            // **From the POSE's record, because only the pose has seen the frustum.** Taking these
            // from `_built` reported the selection count as though it were the survivor count and
            // the survivor count as zero — a line that read "posed 600 of 0 selected" and was
            // believed for one measurement. `docs/memory/instrument-bugs-outnumber-decoder-bugs.md#log-the-event-not-a-sample-of-it`'s
            // sibling rule: report the value the code USED, carried to it, never the one a
            // neighbouring record happens to hold.
            Drawn = posing.Drawn,
            LightAveraged = posing.LightAveraged,
            Selected = posing.Selected,
            Hidden = posing.Hidden,

            // **And `Unjudgeable`, which this list omitted while the comment above described
            // exactly why it must not.** `Build` never names it, so `_built` carried the record's
            // default of zero and the printed column read `0 unjudgeable` on every frame however
            // many props had no usable bounds — the counter existing, the pose carrying it
            // correctly, and the one line that reads it silently dropping it. The same defect the
            // three fields above were fixed for, one field short of finished.
            Unjudgeable = posing.Unjudgeable,
            Undrawn = posing.Undrawn,

            // B594's census: the first run of it read all zeros, world sun included, because this list omitted it.
            UndrawnCensus = posing.UndrawnCensus,
        };

        _ledger.Posed(phases.Pose);

        StallReport.Moment(phases, _sampled, _playerTicks, _render);

        // **Every rebuild, averaged — the line above fires only past 30 ms and this runs at 8.**
        // `advance` is seventy per cent of the frame at the rate this actually plays, and until this
        // existed nothing said which part of it.
        if (_cost.Report(phases, _sampled, _playerTicks) is { } mean)
        {
            _render.LogInformation("{Message}", mean);

            // **Kept for `--measure`, which prints to stdout because the log is buffered.** The
            // rebuild breakdown is the more useful half of a measurement and was missing from it.
            LastCost = mean;
        }
    }
}
