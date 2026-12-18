using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a window knows about a moment that the timeline does not.</summary>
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
/// <param name="RealTime">`gpGlobals->realtime`, the window's wall clock, which jiggle bones step on (B615); null is none.</param>
/// <param name="ViewerPaused">Whether the viewer itself is paused, which holds the jiggle bones (D279, B912).</param>
/// <param name="Jumps">The transport's count of jumps, after which a held jiggle bone re-seeds (D279 review 3).</param>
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
    int Jumps = 0);

/// <summary>Samples a moment from the demo and hands it to the scene.</summary>
/// <remarks>
/// **This was `MainForm.ShowMoment` and the two buffers it filled** (B188, D90). The owner's
/// question is what found it — *"does the view need to hold them to pass them on?"* — and the answer
/// was no: the window held a `DemoTimeline`, a `List&lt;ScenePlayer&gt;` and a `List&lt;SceneProp&gt;`
/// only because the sampling happened there.
///
/// **It had no tests and could not have had any.** `DemoTimeline`'s constructor is private and
/// `Build` takes the bytes of a real file, so anything sampling one directly needs a demo shipped
/// into the test project and, here, a window to hold it. `IMomentSource` is what changes that.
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

    /// <summary>
    /// The entities set up since the last report (B878): every pose's, because a paused view re-poses one build as the
    /// camera turns, and each re-pose starts a new world pass whose builds alone the scene names.
    /// </summary>
    private readonly HashSet<int> _bonesSetUp = [];

    /// <summary>One pose's builds, taken before the next pose starts a new world pass.</summary>
    private readonly HashSet<int> _posedOnce = [];

    /// <summary>The tick of a frame posed since the last report, which the next <see cref="Show"/> reports (B878).</summary>
    private double? _setUpAt;

    /// <summary>Whether the last pose was a real one whose builds are not yet taken (B878).</summary>
    private bool _untaken;

    /// <summary>Adds the last pose's builds to what the next report names (B878).</summary>
    private void TakeSetUps()
    {
        _moment.BonesSetUp(_posedOnce);
        _bonesSetUp.UnionWith(_posedOnce);
        _untaken = false;
    }

    /// <summary>Whether this source has been told anything, so its first frame is already under this view (B878).</summary>
    private bool _viewReported;

    /// <summary>Whether the last frame shown was the viewer's own pause (B880 review 15, item 7).</summary>
    private bool _viewerWasPaused;

    /// <summary>The frame the viewer last resumed playing on, or null before any pause.</summary>
    private int? _viewerResumedAt;

    /// <summary>The whole tick the viewer's last paused frame drew, or null before any pause.</summary>
    private int? _viewerHeldFrame;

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
            _moment.EarlierPlayer = value is null ? null : value.ActivityPlayerAt;

            // A new source has been told no model (D294 review 6): the model set reports once per entity and model, so
            // without this the new source's tracks of an entity already drawn would never hear theirs.
            _heard?.ForgetReports();
            _framedAt = null;

            // A new source has seen no setups of this view (B878), and the held build is the old source's: posing it would
            // name the old source's tick as a setup of the new one (review 4, the cavecrew reviewer). With none held,
            // `NextFrame` and `PoseNow` return first, and `Show` resets the rest.
            _builtFor = null;
            _setUpAt = null;
            _bonesSetUp.Clear();
            _viewReported = false;
            _untaken = false;
            (_viewerWasPaused, _viewerResumedAt, _viewerHeldFrame) = (false, null, null);

            // A new recording starts from a client that has computed nothing: no local player, so 0 (`cdll_util.cpp:94-104`).
            // A skip's HUD frame can run before its first `Show` and must not read the old recording's flags (review 9, item 3).
            VisionDrawn = null;
            VisionHeld = null;
            _visionAt = null;
            _visionHostFrame = null;
            _hostFrameRead = null;
            _hostFrameDrawn = false;
        }
    }

    private IMomentSource? _source;

    /// <summary>
    /// **The one fact that travels from the models back to the demo** (B269): only a model says which pose parameters wrap,
    /// and only the interpolator needs to know — `OnNewModel` in the engine. Read through <see cref="Source"/> per call, because
    /// the source arrives with a demo. Every posing pipeline is wired by this, the window's and the checkpoint pass's (D271).
    /// </summary>
    /// <param name="models">The models whose resolutions this hears.</param>
    /// <exception cref="ArgumentNullException"><paramref name="models"/> is null.</exception>
    public void Hear(EntityModelSet models)
    {
        ArgumentNullException.ThrowIfNull(models);

        models.ModelResolved = (entity, serial, model, looping, staticProp, sequenceLoops) =>
            Source?.OnNewModel(entity, serial, model, looping, staticProp, sequenceLoops);
        _heard = models;
    }

    /// <summary>The models this presenter hears, told to report every model again to a new source (D294 review 6).</summary>
    private EntityModelSet? _heard;

    /// <summary>The tick the last frame was shown at, or null before the first of this source (B860).</summary>
    private double? _framedAt;

    /// <summary>The tick this frame's <c>FRAME_START</c> had read through (B860).</summary>
    private double _frameRead;

    /// <summary>Where the players' appearance comes from, or null when nothing can build one.</summary>
    /// <remarks>
    /// **This was `MainForm.EnsureWeaponRoles`** (B188, D90): one line in the window, called every
    /// frame, reaching for the timeline and the game install. It is a property rather than a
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

    /// <summary>What the last <see cref="Show"/> spent sampling, and its build's phases, in stopwatch ticks.</summary>
    public (long Sampled, MomentPhases Built) LastBuild => (_sampled, _built);

    /// <summary>The most recent rebuild-cost line, or null before one has been produced.</summary>
    /// <remarks>For <c>--measure</c>. Read and cleared by the caller so a line is printed once.</remarks>
    public string? LastCost { get; set; }

    /// <summary>
    /// While true, a moment is built from the players alone — no world prop, projectile, building or worn item. For a
    /// seek's model-decal replay, which needs only the struck player's bones: his body comes from the player, and his
    /// sequence from the timeline, so nothing it poses depends on a prop. **The models hear it too** (B876 review 6): the
    /// one flag reaches <c>EntityModelSet.PlayersOnly</c> through <see cref="MomentScene.PlayersOnly"/>, so a replay that
    /// sets it cannot leave the main-sequence cache writable.
    /// </summary>
    public bool PlayersOnly
    {
        get => _moment.PlayersOnly;
        set => _moment.PlayersOnly = value;
    }

    /// <summary>While true, the frames shown are a skip's — its batches and the one it lands on — which read on from the last.</summary>
    /// <remarks>Not <c>FramePresenter.Skipping</c>, which is also true while a rewind rebuilds (B873 review 10, Sonnet).</remarks>
    public bool ShowsSkipFrames { get; set; }

    /// <summary>While true, the shows pose a rewind's pre-roll (D246): no render, so no vision flags computed (B873 review 12, item 7).</summary>
    /// <remarks>
    /// The engine's way back reloads and skips from the file's first command (`SkipToTick` `0x180074e10`); this viewer's
    /// pre-roll is its own posing and draws nothing, so the loading plaque's state stands until the landing, which
    /// <see cref="Jump"/> makes the last read loop on the file-start grid.
    /// </remarks>
    public bool PreRolls { get; set; }

    /// <summary>
    /// A seek forgets this view's bone-setup bookkeeping (B878; B876 review 7 E): what the frame before it posed is no frame of
    /// the playthrough its window poses again, so nothing of it is reported — as for a new source.
    /// </summary>
    public void ForgetSetUps()
    {
        _setUpAt = null;
        _bonesSetUp.Clear();
        _viewReported = false;
        _untaken = false;
    }

    /// <summary>
    /// The next show reads on from <paramref name="tick"/>, as if a frame had just drawn it: a seek's pre-roll from a
    /// checkpoint kept there, whose first tick the checkpoint pass read on from it (B876 review 7 D).
    /// </summary>
    /// <param name="tick">The checkpoint's tick.</param>
    public void ReadOnFrom(double tick)
    {
        _framedAt = tick;
        _hostFrameRead = null;
    }

    /// <summary>The next show is a jump from the file's start (negative infinity), whatever was shown before it.</summary>
    public void Jump()
    {
        _framedAt = null;
        _hostFrameRead = null;
    }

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
    /// rule by ticks (<see cref="DrawnVision"/>).
    /// </remarks>
    public void HostFrame(bool open)
    {
        _inHostFrame = open;
        _hostFrameRead = null;
        _hostFrameDrawn = false;

        // And the source's, whose frame keeps one answer to a jump waiting on the walk (D270).
        (Source as TimelineMoments)?.HostFrame(open);

        if (open)
        {
            _hostFrames++;
        }
    }

    /// <summary>
    /// A seek's pre-roll window tick is its own frame of the playthrough (D270, B876), though several are posed inside one host
    /// frame of the viewer's: the next show reads on from the last and renders its own `OnRenderStart`.
    /// </summary>
    public void NextPreRollFrame()
    {
        if (_inHostFrame)
        {
            _hostFrameRead = null;
            _hostFrameDrawn = false;
            _hostFrames++;

            // Its own frame for the source too: a jump that waited in the last pre-roll frame is asked again (round 9).
            (Source as TimelineMoments)?.HostFrame(open: true);
        }
    }

    /// <summary>Whether a host frame is open (<see cref="HostFrame"/>).</summary>
    private bool _inHostFrame;

    /// <summary>
    /// Host frames opened so far: the identity a vision render is kept under, since every jump reads at negative infinity
    /// and two host frames' jumps to one target would otherwise read as one frame (B873 review 14, item 1).
    /// </summary>
    private long _hostFrames;

    /// <summary>The read tick of this host frame's first show; null before it.</summary>
    private double? _hostFrameRead;

    /// <summary>Whether this host frame has computed its flags once.</summary>
    private bool _hostFrameDrawn;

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

        // **`FRAME_START` comes before the frame's packets are read** (B860): `CEngine::Frame` notifies the client before
        // the host frame's `CL_ReadPackets`, so a delay change read this frame is interpolated under from the next. While
        // playing forward the frame start had read what the last frame showed. A second build at the same tick is the
        // same frame, with the same frame start.
        // A paused frame has read everything to its tick — a scrub while paused is a skip its own frames finish — and
        // interpolates nothing (B399); so playing on from it starts there (B860 review 3, Fable). Anything else is a jump — a
        // rewind, the first frame of a demo opened part-way — which the engine reads as a skip, a hundred packets a frame:
        // negative infinity hands that to the source (review 2, Sonnet).
        // A skip's frames are not paused whatever the transport says (`CDemoPlayer::IsPlaybackPaused` answers false while
        // skipping, engine.dll FUN_1800729f0): each reads its batch on from the frame before (B873 review 9, item 1).
        // Every later show of one host frame keeps its first show's read tick (B873 review 10, items 1-2; `HostFrame`).
        // A players-only show — a seek's decal replay — is no frame the engine renders: it reads this frame's start from the
        // same rule but moves nothing a drawn frame reads after it (B873 review 11, item 1).
        double frameRead = _frameRead;

        if (_hostFrameRead is { } hostRead)
        {
            frameRead = hostRead;
        }
        else if (!view.Playing && !ShowsSkipFrames)
        {
            frameRead = tick;
        }
        else if (_framedAt is not { } shown || shown < tick || shown > tick)
        {
            frameRead = _framedAt is { } previous && previous < tick ? previous : double.NegativeInfinity;
        }
        else if (_inHostFrame)
        {
            // **A NEW host frame drawing the tick the last frame drew read through it** (B873 review 16, Fable): the frame
            // before read every command to that tick, so this one reads on — no jump, no reload, even after a jump landed
            // there. Outside a host frame a second build at the same tick is still the same frame.
            frameRead = tick;
        }

        if (!PlayersOnly)
        {
            _frameRead = frameRead;
            _framedAt = tick;

            if (_inHostFrame)
            {
                _hostFrameRead = frameRead;
            }

            // A players-only show is no frame, so it announces no `FRAME_START` either: the frame's own start, which the
            // timeline scopes to the frame's tick, stands for the frame's samples after it (B873 review 12, item 9).
            source.FrameStart(frameRead, tick);

            // A jump rebuilds what playing accumulated, so no pause before it is the viewer's any more (B880 review 16, 3c).
            if (double.IsNegativeInfinity(frameRead))
            {
                (_viewerWasPaused, _viewerResumedAt, _viewerHeldFrame) = (false, null, null);
            }

            // **The viewer's own pause takes entities off the interpolation list too** (B880 review 15, item 7): `IsPaused`
            // includes `demo_pause`, so after a resume an entity draws its last received values until its next latch.
            // **Its end is the frame after the held one** (review 16, 3b): the paused frame read through its whole tick, so
            // the first arrival a later frame can latch is the next tick's, whichever frame draws it. **Every frame that
            // does not run counts** (review 17, item 3): a server pause's last paused frame is `e − 1`, so it hands `e`,
            // the server's own end. **A skip's frames run** whatever the transport says (`IsPlaybackPaused` answers false
            // while skipping, B873 review 9, item 1), so they are no paused frames here either.
            bool viewerPaused = !view.Playing && !ShowsSkipFrames;
            _moment.LoadsFrozen = viewerPaused;

            if (viewerPaused)
            {
                _viewerHeldFrame = (int)Math.Floor(tick);
            }
            else if (_viewerWasPaused)
            {
                _viewerResumedAt = _viewerHeldFrame + 1;
            }

            _viewerWasPaused = viewerPaused;
        }

        source.ViewerPause(_viewerResumedAt);
        _players = _moment.EntitiesOnly ? _batchPlayers : _fullPlayers;
        source.PlayersAt(tick, _players, view.Playing);
        _shownTick = (int)Math.Floor(tick);

        // **Split because the whole of B258 rests on which half this is**, and it was about to be
        // assumed. `sample` is 2.0 ms of a 5.2 ms rebuild, and the plan — interpolate only what was
        // visible last frame, as `ShouldInterpolate` does — pays off against six hundred PROPS and
        // barely at all against two dozen players, who are nearly all visible anyway.
        long playersAt = Stopwatch.GetTimestamp();

        // **The view entity, and nothing else** (B385). This passed `MomentScene.PosedEntities` —
        // the entities that reached `SetupBones` last frame — on the belief that `IsVisible()`
        // reports the previous render. It does not: it is `m_hRender != INVALID_CLIENT_RENDER_HANDLE`
        // (`c_baseentity.h:691`), which `UpdateVisibility` sets from `ShouldDraw() && !IsDormant()`
        // and which no cull, no frame and no skeleton takes part in. The set was therefore wrong for
        // three whole populations at once — brush entities, which have no bones and so were never in
        // it, so no door in any map was ever interpolated; everything the frustum rejected; and, on
        // any frame with a viewmodel, the entire world, because that pass calls `Instances` again and
        // it clears the set.
        //
        // The source answers the other three clauses from the recording. Only
        // `render->GetViewEntity()` needs the window, because only the window knows who is followed.
        // **Paused is a different sample, not the same one frozen** (B399): the engine clears
        // `s_bInterpolate` while paused (`c_baseentity.cpp:3226`), so every entity draws its last
        // received position with no `cl_interp` delay. A `--shot` capture is a paused frame.
        // **The frame's flags before its props** (D283 group F): `OnRenderStart` computes them (`cdll_client_int.cpp:2151`)
        // before the frame's `OnDataChanged`s build its corpses (`:2194`), whose gear a jump's replay renders first.
        VisionFrame? vision = PreRolls ? VisionDrawn : DrawnVision(source, tick);

        if (PlayersOnly)
        {
            _props.Clear();
        }
        else
        {
            // **The last posed frame's bone setups, before this frame's sample** (B878): the engine's frame interpolates and
            // then sets bones up, so what a frame posed is what the next sample's cycle resets are judged against.
            // **Its own record of the posed frame, because `_posed` does not survive to here**: the frame loop calls
            // `NextFrame` before every `Show`, which clears it (B878 review 1, Fable).
            // **And the first frame of a source reports nothing set up**, so it samples under this view too rather than
            // blending once and snapping on the second (B878 review 2, Fable).
            if (_setUpAt is { } setUp)
            {
                _setUpAt = null;

                if (_untaken)
                {
                    TakeSetUps();
                }

                source.BonesSetUp(_bonesSetUp, setUp);
                _bonesSetUp.Clear();
                _viewReported = true;
            }
            else if (!_viewReported)
            {
                source.BonesSetUp(_bonesSetUp, tick);
                _viewReported = true;
            }

            source.PropsAt(tick, _props, view.Followed, view.Playing);

            // **What the read through this frame precached, loaded in this frame** (D283 group D, D286): `SetModel` loads a
            // `RES_PRELOAD` entry inside the message read, before the frame draws. From the whole record, so a seek past the
            // host's reach loads what playing there did (D270).
            _moment.Loader?.Arrive(source.Precached, tick);
        }

        long sampleTicks = Stopwatch.GetTimestamp() - sampledAt;

        _playerTicks = playersAt - sampledAt;

        _ledger.Sampled(sampleTicks);

        LastInterval = source.IntervalPerTick;

        MomentInfo info = new(
            tick,
            view.CurrentTick,
            view.FirstPerson,
            view.Followed,
            view.Eye,
            LastInterval,
            view.ViewmodelFieldOfView,
            view.DrawViewmodel,

            // From the recording, not from the window: the round is something the demo knows
            // and the viewer cannot derive.
            source.RoundStateAt(tick),

            // The same, and for the same reason: who recorded it (B354). The vision filters are not his own list any more
            // but the frame's flags, `Vision` below (B873 review 7, item 2).
            source.Recorder,
            source.HolidayVisionFlagsAt(tick),
            source.ServerTimeAt(tick),
            source.HalloweenScenarioAt(tick),
            view.FlipViewModels,
            view.UseMinViewmodels,
            view.Playing,
            view.LightAverage,
            view.LightInterp,
            view.WorldLights,
            view.AmbientBoost,
            source.DormantPlayersAt(tick),
            view.RealTime,
            EntityDormantAt(source, tick))
        {
            // Over the same source and tick as `EntityDormant` (B69 review 6), made once.
            DormantSince = _dormantSince ??= entity => _dormantOf.Source.DormantSinceAt(entity, _dormantOf.Tick),
            // The same: which model each slot's occupant holds, for the loader's references (D283 group D).
            EntityModel = _entityModel ??= entity => _dormantOf.Source.ModelAt(entity, _dormantOf.Tick),
            // None in a players-only replay, which builds no prop (B903 review 11).
            HiddenPropAt = PlayersOnly ? null : _hiddenPropAt ??= entity => _dormantOf.Source.HiddenPropAt(entity, _dormantOf.Tick),
            // A jump starts the latch from the wire; a frame reading on — a forward skip's batch included — continues (item 3).
            ReadFrom = frameRead,
            // Once per DRAWN frame, in playback order — `ConVarPlayback`'s contract (B873 review 7, item 7): a seek's
            // players-only replay builds no prop and must not reset the record of what each update was played with.
            Vision = vision,

            // The client's clocks: the time it ran (held through a server pause, B880 review 14 item 1), curtime (moved by a
            // slam too, item 5) and the highest curtime so far, `FrameAdvance`'s — one object (B880 review 15, item 14).
            Clock = source.Clock,

            // Stepped from the recording and replayed after a jump, so a seek's is a playthrough's (B903, D270); the only
            // caller, since a second at other ticks would replay every frame. A players-only replay draws nothing.
            LocalChargeGlow = PlayersOnly ? null : source.LocalChargeGlowAt(tick, _moment.WeaponCrits),

            // Above Valve, D279: nothing drawn moves while the viewer is paused (B912).
            HoldsJiggle = view.ViewerPaused,
            JiggleJumps = view.Jumps,
        };

        // **Selection only. The pose is `Pose`, and it runs after the camera** (B255).
        _built = _moment.Build(_players, _props, info);
        _builtFor = info;
        _sampled = sampleTicks;
        _posed = false;
        _reposing = false;
    }

    /// <summary>
    /// This drawn frame's flags from the source, once — and the frame before's kept as <see cref="VisionHeld"/>.
    /// </summary>
    private VisionFrame? DrawnVision(IMomentSource source, double tick)
    {
        if (PlayersOnly)
        {
            return null;
        }

        // Only a NEW frame moves the held flags on (B873 review 9, item 1): a second build of the same frame — a reprojection
        // after the camera moved, a skip's batch redrawn at its own tick, a landing on the last batch's tick — is the same
        // `OnRenderStart`, so the events of its packets still find the frame before's (`cdll_client_int.cpp:2151`). A frame
        // is new when the tick it had read through or the tick it draws moved. Inside a host frame, only its first
        // computation is a new frame (review 10, items 1-2): its later batches and a reprojection are the same frame. And
        // that first computation is the frame a show outside any host frame already drew when their ticks agree — a paused
        // step from the window thread's scrub (`PlaybackPresenter.OnScrubbed`), reprojected in the next host frame
        // (review 11, item 2). **A computation in ANOTHER host frame is never the same frame** (B873 review 15, Sonnet): two host
        // frames of reverse play landing on one tick both read from negative infinity, so their ticks agree, yet each is its
        // own `OnRenderStart` — the key is the host frame, as `VisionRenders` keeps it (review 14, item 1).
        // Under the guard, a computation in this host frame has not happened yet, so any recorded host frame is another.
        if ((!_inHostFrame || !_hostFrameDrawn) && (_visionAt != (_frameRead, tick) || (_inHostFrame && _visionHostFrame is not null)))
        {
            VisionHeld = VisionDrawn;
        }

        _visionAt = (_frameRead, tick);
        _visionHostFrame = _inHostFrame ? _hostFrames : null;
        _hostFrameDrawn = _inHostFrame;

        VisionDrawn = source.VisionFrameAt(_frameRead, tick, _inHostFrame ? _hostFrames : null);

        return VisionDrawn;
    }

    /// <summary>The read and drawn ticks of the frame <see cref="VisionDrawn"/> belongs to; null before the first of this source.</summary>
    private (double Read, double Tick)? _visionAt;

    /// <summary>The host frame <see cref="VisionDrawn"/> was computed in; null for a show outside any.</summary>
    private long? _visionHostFrame;

    /// <summary>The last drawn frame's flags (`g_nLocalPlayerVisionFlags` once its `OnRenderStart` ran); null with none.</summary>
    /// <remarks>What a game event read during a frame that draws nothing — a skip's — finds (B873 review 8, item 4).</remarks>
    public VisionFrame? VisionDrawn { get; private set; }

    /// <summary>
    /// The flags the frame before the last drawn one computed: what a game event of the last drawn frame's packets found,
    /// since those fire as the packet is read and the flags are computed after (`cdll_client_int.cpp:2151`; B873 review 8,
    /// item 4).
    /// </summary>
    public VisionFrame? VisionHeld { get; private set; }

    /// <summary>The source and tick <see cref="_entityDormant"/> answers for, this build's.</summary>
    private (IMomentSource Source, double Tick) _dormantOf;

    /// <summary>Any entity's dormancy at <see cref="_dormantOf"/>, made once (B69 review: no closure per <c>Show</c>).</summary>
    private Func<int, bool>? _entityDormant;

    /// <summary>Any entity's dormant spell's start at <see cref="_dormantOf"/>, made once, as <see cref="_entityDormant"/>.</summary>
    private Func<int, int?>? _dormantSince;

    /// <summary>A no-draw entity's prop at <see cref="_dormantOf"/>, made once, as <see cref="_dormantSince"/> (B903).</summary>
    private Func<int, SceneProp?>? _hiddenPropAt;

    /// <summary>Each slot's occupant's model at <see cref="_dormantOf"/>, made once, as <see cref="_dormantSince"/> (D283 group D).</summary>
    private Func<int, string?>? _entityModel;

    /// <summary>
    /// The moment's <c>IsDormant()</c> for any entity, asked of the source at the tick shown. One delegate over the build's
    /// source and tick: a build replaces the last, so the moment holding the delegate is always the one it answers for.
    /// </summary>
    private Func<int, bool> EntityDormantAt(IMomentSource source, double tick)
    {
        _dormantOf = (source, tick);

        return _entityDormant ??= entity => _dormantOf.Source.IsDormantAt(entity, _dormantOf.Tick);
    }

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
        // frame stays frozen (D279), so what finishes while paused shows on resume. **Not while a skip's frames are shown**
        // (review 3, Fable), a seek's pre-roll among them: its ticks step the loader on the demo's clock, as the
        // playthrough's did (D270), and a wall step between them would cost a batch its first tick's step and its clock the
        // time since the last. Read here, where the skip sets it, rather than passed by the view (review 4, Sonnet, Fable).
        if (!ShowsSkipFrames)
        {
            _ = _moment.StepLoads(frozen: viewerPaused);
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'info' unassigned (CS0165), and Safe Mode then
        // drops every mutation in this method — B410.
        if (_builtFor is not { } info || !_posed)
        {
            return;
        }

        _repose = realTime ?? info.RealTime;
        _reposeHeld = viewerPaused;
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

        // **Every pose starts a world pass whose builds alone the scene then names**, so a real pose's are taken before the
        // next pose of any kind (B878 reviews 2-3). **A players-only pose draws no props** (the decal replay's, at earlier
        // ticks): it sets nothing up that a prop's cycle reads, so its own builds are never taken.
        if (_untaken)
        {
            TakeSetUps();
        }

        _untaken = !PlayersOnly;

        if (!PlayersOnly)
        {
            _setUpAt = info.Tick;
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
