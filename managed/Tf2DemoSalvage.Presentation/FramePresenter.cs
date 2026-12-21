using System;
using System.Collections.Generic;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the window knows about the frame it is drawing: the demo, the map, the clock, the size, the settings.</summary>
/// <param name="Timeline">The loaded demo, or null.</param>
/// <param name="Loaded">The loaded map, or null.</param>
/// <param name="Game">The opened install, or null.</param>
/// <param name="Tick">The transport's whole tick.</param>
/// <param name="ShownTick">The moment last shown, fraction included — what the players are posed at.</param>
/// <param name="Playing">The client's running clock as the window last placed it: the transport playing, no seek held, no recorded pause. Not the transport (<see cref="TransportPaused"/>).</param>
/// <param name="FirstPerson">Whether the view is a player's own.</param>
/// <param name="Followed">The entity the camera follows, or null.</param>
/// <param name="ViewportWidth">The viewport's width in pixels.</param>
/// <param name="ViewportHeight">The viewport's height in pixels.</param>
/// <param name="FrameSeconds">The frame's real duration.</param>
/// <param name="DemoFrameSeconds">The demo time this frame covered: zero while paused.</param>
/// <param name="DoPixelVisibility">`r_dopixelvisibility`.</param>
/// <param name="DrawViewmodel">`r_drawviewmodel`.</param>
/// <param name="HealTargetMarker">`hud_medichealtargetmarker`.</param>
/// <param name="MaxDecals">`r_decals`.</param>
/// <param name="MaxModelDecals">`r_maxmodeldecal`.</param>
/// <param name="ThreadedParticles">`r_threaded_particles`: whether the played particle steps fork onto worker threads.</param>
/// <param name="RenderToTextureShadows">`r_shadowrendertotexture`: whether shadows are drawn by shape or as blobs (B702).</param>
/// <param name="BlobbyShadows">`cl_blobbyshadows`: whether players cast the blob (B702).</param>
/// <param name="ShadowMaxRendered">`r_shadowmaxrendered`: the shadow cells a view may redraw in a frame (B702).</param>
/// <param name="Shadows">`r_shadows`: whether any shadow is drawn (B702).</param>
/// <param name="Speaking">Who is speaking (`VoicePresenter.Speaking`), for the head labels; null where no voice plays.</param>
/// <param name="ViewerPaused">Whether the viewer itself is paused, which a pause recorded in the demo is not: everything drawn holds (D279).</param>
public readonly record struct ViewFrame(
    DemoTimeline? Timeline,
    LoadedMap? Loaded,
    GameContent? Game,
    int Tick,
    double ShownTick,
    bool Playing,
    bool FirstPerson,
    int? Followed,
    int ViewportWidth,
    int ViewportHeight,
    float FrameSeconds,
    double DemoFrameSeconds,
    bool DoPixelVisibility,
    bool DrawViewmodel,
    bool HealTargetMarker,
    int MaxDecals,
    int MaxModelDecals,
    bool ThreadedParticles = true,
    bool RenderToTextureShadows = true,
    bool BlobbyShadows = false,
    int ShadowMaxRendered = Scene.ProjectedShadows.ShadowCasters.MaxRendered,
    bool Shadows = true,
    IReadOnlySet<int>? Speaking = null,
    bool ViewerPaused = false)
{
    /// <summary>
    /// Whether the transport itself is paused: what a seek plays and lands as (D270, D292). Not <see cref="Playing"/>, the
    /// client's running clock, which a held seek and a recorded pause also stop (every seat, step 2a review 7). Required, so
    /// every frame built states it: a default made paused builders seek as playing (every seat, review 8).
    /// </summary>
    public required bool TransportPaused { get; init; }

    /// <summary>
    /// `gpGlobals->curtime` in ticks (<see cref="DemoTimeline.CurTickAt"/>) at the moment shown: held by a server pause
    /// (B880 review 14, item 1) and moved by a slam (item 5).
    /// </summary>
    public double CurTick => Timeline?.CurTickAt(ShownTick) ?? ShownTick;
}

/// <summary>
/// Everything a frame of a demo makes around its models — light styles, decals, the client's own sounds, impacts,
/// particles, beams and ropes, the target ID — as ONE presenter that owns each of those (D92: a presenter composes
/// downward).
/// </summary>
/// <remarks>
/// **The composition left `MainForm`** (D214, thin view slice 5). The window constructed eight presenters, shared one
/// `BulletStrikes` among four of them by hand, and called them in order from `DrawParticles`; that order, and what is
/// handed from one to the next, was behaviour living in a view. The window now constructs this, hands it what it knows
/// of the frame (<see cref="ViewFrame"/>), and calls <see cref="Draw"/>.
///
/// **What each part decides is still that part's.** This is the order they run in, the sounds one hands back for the
/// sound presenter to emit, and the two things two of them share: the map's walk and a light style's value.
/// </remarks>
public sealed partial class FramePresenter
{
    /// <summary>The seconds the glow gate fades over this frame: `gpGlobals->frametime`, 0 in either pause (B880 review 13d).</summary>
    /// <param name="frame">The frame being drawn.</param>
    /// <param name="capture">The time a pending capture gives each frame (B880 review 14, item 3; B520), or null for none.</param>
    /// <returns>The demo time the frame covered, never the real seconds (`c_pixel_visibility.cpp:362, 390`).</returns>
    internal static float GlowFadeSeconds(in ViewFrame frame, float? capture) => capture ?? (float)frame.DemoFrameSeconds;

    /// <summary>
    /// The frame time a pending `--shot` gives the glow gate, as it gives the exposure (B520), or null: the capture is a
    /// paused frame, which fades nothing, and TF2 reached its tick by playing, so its glows had arrived (B880 review 14).
    /// </summary>
    public float? CaptureFadeSeconds { get; set; }

    private readonly EntityModelSet _models;

    private readonly MomentScene _moment;

    private readonly MomentPresenter _moments;

    private readonly SoundPresenter _sound;

    private readonly ILogger _renderLog;

    private readonly ILogger _audioLog;

    /// <summary>The one pool every within-frame fork runs on (finding 105 C): the physical cores less one, the game thread included.</summary>
    /// <remarks>One core is left for `mat_queue_mode 2`'s render thread (finding 103). Ours; TF2's pool size is in the closed `vstdlib`.</remarks>
    internal static readonly GameWorkers Workers = new() { Degree = Tf2DemoSalvage.Render.MaterialQueueMode.PhysicalCores() - 1 };

    /// <summary>The effects running for this demo, their step forked on the shared pool.</summary>
    private readonly ParticleEffects _particles = new()
    {
        Workers = new WorkerLane(Workers)
        {
            Threshold = ThresholdFrom(ParticleThresholdVariable, ParticleEffects.DefaultWorkerThreshold),
        },
    };

    /// <summary>`TF2VIEW_PARTICLE_THRESHOLD`: the particle lane's <see cref="WorkerLane.Threshold"/>, for measuring it; debugging only.</summary>
    public const string ParticleThresholdVariable = "TF2VIEW_PARTICLE_THRESHOLD";

    /// <summary>A lane threshold from an environment variable, for measuring it, or the default.</summary>
    internal static int ThresholdFrom(string variable, int fallback) =>
        int.TryParse(
            Environment.GetEnvironmentVariable(variable),
            System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture,
            out int threshold)
            ? threshold
            : fallback;

    /// <summary>Whether this frame's particle steps may fork, as the last frame's `r_threaded_particles` said — for a test.</summary>
    internal bool ParticlesThreaded => _particles.Workers.Threaded;

    /// <summary>How many particle step lists were forked, ever — counted where the fork was taken, for `--measure`.</summary>
    public long ParticleForks => _particles.Workers.Forks;

    /// <summary>Where a bullet stops and which a player stopped — `FX_FireBullets`' trace (tf_fx_shared.cpp).</summary>
    private readonly BulletStrikes _strikes;

    /// <summary>Every one-shot particle effect the demo starts (B415).</summary>
    private readonly BurstEffects _bursts;

    /// <summary>The decals on the world, its props and the players' models (B415, B421).</summary>
    private readonly DecalEffects _decals;

    /// <summary>The decals, for a test to give a map without an install (<see cref="DecalEffects.Given"/>).</summary>
    internal DecalEffects Decals => _decals;

    /// <summary>The light styles, the lightmaps they rebuild and the faces under the dynamic lights (B424, B425).</summary>
    private readonly LightStyleEffects _lights;

    /// <summary>Every impact's debris and dust, every spark and every tracer line (B415).</summary>
    private readonly ImpactParticles _impacts;

    /// <summary>The `cl_drawmonitors` the impacts were last stepped with, as the device gave it (B736).</summary>
    internal bool ImpactsDrawMonitors => _impacts.DrawMonitors;

    /// <summary>A frame's particles in the order they are made: trails, effects, sprites, strips (B373, B378).</summary>
    private readonly FrameParticles _frameParticles;

    /// <summary>The beams, sprite trails and ropes, and the holiday lights the ropes dispatch (B231, B475, B477, B478).</summary>
    private readonly EffectEntities _effectEntities;

    /// <summary>What the local player is looking at, for the target ID and the weapon pickup prompt.</summary>
    private readonly IdTargets _idTargets;

    /// <summary>The render-to-texture shadows (B702).</summary>
    private readonly ShadowEffects _shadows;

    /// <summary>How many shadows and decal corners the last frame drew, for an instrument.</summary>
    public (int Shadows, int Corners, int BrushCorners) ShadowCounts => _shadows.Last;

    /// <summary>The map as the engine's walks see it — the decals', which the lights and the impact colours share. One delegate, made once.</summary>
    private readonly Func<LoadedMap, DecalWorld> _walk;

    /// <summary>A light style's value now, for the impact colours. One delegate, made once.</summary>
    private readonly Func<int, float> _styleScale;

    /// <summary>What the window knows of the frame being drawn or sought.</summary>
    private ViewFrame _frame;

    /// <summary>The particle batches the last frame drew, for <see cref="Pick"/>.</summary>
    private IReadOnlyList<ParticleBatch> _lastParticles = [];

    /// <summary>A frame's presenters over the model set, the moment and the sound presenter the window holds.</summary>
    /// <param name="models">The posed entities.</param>
    /// <param name="moment">The scene at the shown moment.</param>
    /// <param name="moments">What samples and poses that moment.</param>
    /// <param name="sound">Where a sound a part hands back is emitted.</param>
    /// <param name="render">The render log.</param>
    /// <param name="map">The map log.</param>
    /// <param name="audio">The audio log, where a seek's skip is reported.</param>
    public FramePresenter(
        EntityModelSet models,
        MomentScene moment,
        MomentPresenter moments,
        SoundPresenter sound,
        ILogger render,
        ILogger map,
        ILogger audio)
    {
        ArgumentNullException.ThrowIfNull(sound);

        _models = models;
        _moment = moment;
        _moments = moments;
        _sound = sound;
        _renderLog = render;
        _audioLog = audio;
        _strikes = new BulletStrikes(models, render);
        _bursts = new BurstEffects(_particles, models, _strikes, render);

        // An item's created effect clears its fast-cull bit (B69 h), decided at the start of the pose that reads it (B69 g).
        _moment.FastCullClearedAt = _bursts.FastCullClearedAt;
        _moment.DecideEconParticles = DecideEconParticles;
        _decals =new DecalEffects(models, _strikes, render);
        _lights = new LightStyleEffects(render);
        _impacts = new ImpactParticles(models, _strikes, render);
        _idTargets = new IdTargets(_strikes, map);
        _frameParticles = new FrameParticles(_particles, render);
        _effectEntities = new EffectEntities(models, render)
        {
            ViewGlows = _frameParticles.ViewGlow,
            ViewBuilt = _frameParticles.ViewBuilt,
        };
        _frameParticles.SpritePlaces = _effectEntities.SpritePlace;
        _shadows = new ShadowEffects(models);
        _walk = _decals.WorldOf;
        _styleScale = _lights.Scale;
        _lightStep = new LightStep(moments, moment, models)
        {
            // A light tick's decals, and its landings under the demo's camera, as the window's pre-roll steps its own (D270,
            // D272, B876 fix 8c item 2).
            Landings = tick => _decals.Advance(LightDecalFrameAt(tick)),

            // And its tracers' whizzes, through the pre-roll deck's wait (B876 fix 11).
            Whizzes = (tick, camera, gate) => _bursts.WhizzesAt(
                LightBurstFrame(_frame.Timeline, _frame.Loaded, _frame.Game, tick, camera, _moments.Source, _sound.Scripts), gate),
        };

        // A played frame's whizzes go through the sound presenter's wait, which a seek's landing hands its pre-roll's (fix 11).
        _bursts.Whizzes = sound.Whizzes;
    }

    /// <summary>The drawn host's overheal pluses, filled each frame the effects run.</summary>
    private readonly List<OverhealRun> _overheals = [];

    /// <summary>Its crit glows, filled the same way.</summary>
    private readonly List<CritBoostRun> _critGlows = [];

    /// <summary>Its `Weapon_General.CritPower` loops.</summary>
    private readonly List<CritPowerLoop> _critLoops = [];

    /// <summary>
    /// What the bursts read at a tick nobody draws (B876 fix 11): a pre-roll's or the checkpoint pass's, heard from
    /// <paramref name="camera"/>, playing.
    /// </summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="loaded">The map.</param>
    /// <param name="game">The install.</param>
    /// <param name="tick">The tick.</param>
    /// <param name="camera">The ears.</param>
    /// <param name="source">Where the tick's players come from, for a tracer's hitbox test.</param>
    /// <param name="scripts">The level's catalog.</param>
    /// <param name="shots">The shots of a host <paramref name="source"/> does not run, or null for its own.</param>
    /// <returns>The frame.</returns>
    internal static BurstFrame LightBurstFrame(
        DemoTimeline? timeline, LoadedMap? loaded, GameContent? game, int tick, FreeCamera camera, IMomentSource? source, SoundScriptCatalog? scripts,
        ClientShots? shots = null) =>
        new(timeline, loaded, game, tick, camera, [], source, tick, Playing: true, FirstPerson: false, Followed: null, DrawViewmodel: false, HealTargetMarker: false, scripts, Shots: shots);

    /// <summary>Whether every glow's brightness has settled, for a capture that waits on it.</summary>
    public bool GlowsSettled => _frameParticles.GlowsSettled;

    /// <summary>The glows still moving, for the log of what a capture is waiting on.</summary>
    /// <returns>One clause a glow.</returns>
    public string GlowsUnsettled() => _frameParticles.GlowsUnsettled();

    /// <summary>How many trails and bursts are running and how many quads the last frame built, for an instrument.</summary>
    public (int Trails, int Bursts, int Quads) ParticleCounts => (_particles.Count, _particles.BurstCount, _frameParticles.Quads);

    /// <summary>The running bursts by effect name, with how many of each their caller no longer offers — a leak census.</summary>
    public IReadOnlyList<(string Name, int Live, int Unoffered, int Spent)> ParticleCensus() => _particles.Census();

    /// <summary>What replaying rebuilt bursts has cost, ever: stopwatch ticks and steps — a seek's price.</summary>
    public (long Ticks, long Steps) ParticleReplay => (_particles.ReplayTicks, _particles.ReplaySteps);

    /// <summary>The last weapon-script precache's stopwatch ticks and end timestamp, carried from where it ran (B595 part 6).</summary>
    public (long Ticks, long At) WeaponScriptPrecache => (_bursts.PrecacheTicks, _bursts.PrecachedAt);

    /// <summary>
    /// The particle phase's direct counters, ever (finding 82): the bursts' timeline search and stepping, and the attachment
    /// queries that set up bones outside the pass — each carried from where it ran.
    /// </summary>
    public ParticleCost ParticleCost => new(
        _bursts.Searches,
        _bursts.SearchTicks,
        _bursts.BurstTicks,
        _models.AttachmentQueries,
        _models.AttachmentBuilds,
        _models.AttachmentRebuilds,
        _models.AttachmentTicks,
        _models.AttachmentRootBuilds,
        _models.AttachmentEligibleBuilds,
        _models.AttachmentEligibleTicks);

    /// <summary>The particle phase's work, ever (finding 84), carried from `ParticleEffects` where each was counted.</summary>
    public ParticleWork ParticleWork => new(_particles.Alive, _particles.Steps, _particles.Slept, _particles.Gathered);

    /// <summary>What else the frame keeps alive, for the same census: projectile trails and decals on models.</summary>
    public (int Trails, int ModelDecals) KeptCounts => (_particles.Count, _decals.ModelDecalCount);

    /// <summary>Every model's decals removed, as a material switch's reload removes them (B720).</summary>
    public void RemoveAllModelDecals() => _decals.RemoveAllModelDecals();

    /// <summary>Forgets what belonged to the map that is going.</summary>
    public void ClearMap()
    {
        // Tracer paths, blood, dispatch points and beam starts were fixed against the map that is going.
        _bursts.ClearMap();

        // The decal pool is the map's; the device's copy goes with ClearWorld below. So are the impact effects and
        // everything they read of the map.
        _decals.ClearMap();
        _lights.ClearMap();
        _strikes.Clear();
        _impacts.ClearMap();
        _shadows.ClearMap();
        ViewLeaves = null;

        // A map load as the HUD's model panels see it. **The shutdown half at every load** (B779 review 12): it releases each
        // `CModelPanel`'s model as `CHLClient::LevelShutdown` does with every client entity (`cl_entitylist->Release()`,
        // cdll_client_int.cpp:1735; review 8), always paired with the model set forgetting its models
        // (`ViewerPresenter.ClearMap`). The engine returns early before any level (:1714-1715; its own comment, :1713,
        // calls that a hack and gives no other reason). Ours releases exactly what the panels hold, so a panel holding
        // nothing loses nothing. **A divergence on paper, unreachable** (reviews 13-14): a model set up before the first
        // load would be released here, where the engine's first load would keep it until the dirty `SetupModel` replaces
        // it (basemodelpanel.cpp:395). Nothing sets one up then: with no demo there is no timeline, so the HUD's state is
        // `default` with no local player and no panel paints, sets up or hears an event; a skip needs a timeline, and both
        // load routes run this before a frame shows one (finding 75). Interpolated: that the engine sets no model
        // panel up before its first level is not read from source. No flag: reviews 9-11 armed
        // one, and every arming site was a place it could miss. **The event half at every load**: the next map's
        // `game_newmap` marks the panel dirty, so it sets its models up again from the next level's frames
        // (basemodelpanel.cpp:196-205, review 2). Here rather than at `LevelInit`, which only a load that succeeds reaches
        // (review 4 item 5); a panel that finds a model missing then keeps it and sets itself up again once the precache
        // brings it (review 5). The HUD outlives the level; a HUD not built yet has nothing to set up.
        _vguiHud?.Viewport.LevelShutdown();
        _vguiHud?.Viewport.NewMap();
    }

    /// <summary>A new level: its glows start from nothing, and its particle materials' sheets are the ones a system reads.</summary>
    /// <param name="map">The map that was read.</param>
    /// <param name="doPixelVisibility">`r_dopixelvisibility`.</param>
    /// <exception cref="ArgumentNullException"><paramref name="map"/> is null.</exception>
    public void LevelInit(LoadedMap map, bool doPixelVisibility)
    {
        ArgumentNullException.ThrowIfNull(map);

        // `CPixelVisibilitySystem::LevelInitPreEntity`: the level's glows start from nothing, and whether the
        // device counts their occlusion is decided here for the whole level (B378).
        _frameParticles.LevelInit(doPixelVisibility);

        // A seek's pre-roll collates its window over this level's main-view walk, as the draw does (B876).
        ViewLeaves = map.Level.ViewLeaves();

        // A collection's `m_Sheet` is its material's, which `Lifetime From Sequence` reads at birth; null for a
        // material with none, as the engine's pointer is.
        _particles.Sheets = map.Assets?.ParticleMaterials is { } sheetsFrom
            ? system => sheetsFrom.TryGetValue(ParticleEffects.MaterialOf(system), out ParticleMaterial material) &&
                        material.Sequences.Count > 0
                ? material.Sequences
                : null
            : null;
    }

    /// <summary>
    /// The corpses the freeze callouts walk for the local player's gibs and ragdoll: the drawn ones (D283 group F,
    /// <see cref="TimelineMoments.CorpsesAt"/>), the host's once it has a frame, whose places the simulated bodies are keyed by.
    /// </summary>
    /// <param name="shown">The frame's timeline, for a source with no host.</param>
    /// <returns>The corpses, or null with no demo.</returns>
    internal IReadOnlyList<Core.Scene.SceneRagdoll>? FreezeCalloutCorpses(Core.Scene.DemoTimeline? shown) =>
        (_moments.Source as TimelineMoments)?.CorpsesAt() ?? shown?.Corpses;

    /// <summary>What the HUD reads at a tick, with what the local player is looking at.</summary>
    /// <param name="view">What the window knows that the HUD reads.</param>
    /// <param name="worldToScreen">`engine->WorldToScreenMatrix()`.</param>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <param name="eye">The first-person camera, asked for only once the local player is known to be able to look.</param>
    /// <returns>The HUD's state.</returns>
    public HudState HudStateAt(in HudView view, float[] worldToScreen, in ViewFrame frame, Func<FreeCamera?> eye) =>
        WithFreezeCallouts(
            WithIdTargets(HudStates.At(view, _moments.PlayersShownAt(view.Tick), worldToScreen), view.Tick, frame, eye), view.Tick, frame);

    /// <summary>
    /// What the freeze panel's callouts point at (B752): the local player's spawned gibs and simulated ragdoll, and a
    /// `MASK_OPAQUE` trace of the map, in the freeze cam only.
    /// </summary>
    /// <param name="state">The HUD's state.</param>
    /// <param name="tick">The HUD's tick.</param>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <returns>The state with its callout sources, or as it was.</returns>
    /// <remarks>Gathered only when the panel asks, which is once a freeze cam; outside one the state is left as it is.</remarks>
    internal HudState WithFreezeCallouts(HudState state, int tick, in ViewFrame frame)
    {
        if (!state.HasLocalPlayer || state.ObserverMode != Core.Scene.ObserverModes.FreezeCam)
        {
            return state;
        }

        HudState asked = state;
        IReadOnlyList<Core.Scene.SceneRagdoll>? corpses = FreezeCalloutCorpses(frame.Timeline);
        MapLevel? level = frame.Loaded?.Level;
        SolidBrushEntities? doors = (_moments.Source as TimelineMoments)?.DoorsOn(level?.BrushModels);

        return state with
        {
            FreezeCallouts = () => FreezeCalloutsOf(asked, tick, corpses, _models.Corpses.MassCentres, _models.Corpses.Roots, level, doors),
        };
    }

    /// <summary>
    /// What turns the frame's state and corpses into callout sources: <see cref="FreezeCalloutSources.Of"/>. A test replaces
    /// it to read the list the frame handed over, which only corpse physics' simulated places would otherwise show.
    /// </summary>
    internal Func<HudState, int, IReadOnlyList<SceneRagdoll>?, IReadOnlyDictionary<int, Vector3>, IReadOnlyDictionary<int, Vector3>, MapLevel?, SolidBrushEntities?, FreezeCalloutSources?> FreezeCalloutsOf { get; set; } =
        FreezeCalloutSources.Of;

    /// <summary>The HUD's state with what the local player is looking at.</summary>
    /// <param name="state">The HUD's state.</param>
    /// <param name="tick">The HUD's tick.</param>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <param name="eye">The first-person camera, asked for only once the local player is known to be able to look.</param>
    /// <returns>The state with its target.</returns>
    public HudState WithIdTargets(HudState state, int tick, in ViewFrame frame, Func<FreeCamera?> eye) =>
        _idTargets.With(state, tick, new IdTargetFrame(frame.Timeline, frame.Loaded, frame.Game, _moments.PlayersShownAt(tick), eye));

    /// <summary>`TF2VIEW_PICK`: what lies under a pixel of the last frame, as one line — <see cref="PickReport"/>.</summary>
    /// <param name="asked">The request, or null.</param>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <param name="viewing">The camera the last frame was set up with.</param>
    /// <returns>The line, or null.</returns>
    public string? Pick(string? asked, in ViewFrame frame, FreeCamera? viewing) =>
        PickReport.Describe(
            asked,
            new PickFrame(
                frame.Loaded,
                frame.Tick,
                viewing,
                frame.ViewportWidth,
                frame.ViewportHeight,

                // The static props are off the draw list now (finding 83 item 1); a pick still names them, entities first.
                [.. _moment.Drawn, .. _moment.StaticProps],
                _lastParticles,
                _bursts.Bursts,
                _particles));

    /// <summary>The last <see cref="FrameSkip"/> the particles took.</summary>
    private (int Generation, int Skips) _particlesTaken;

    /// <summary>When the pose decides the econ effects, and whether as a landing: its own skip cursor (B69 g).</summary>
    private readonly EconDecisionGate _econGate = new();

    /// <summary>The frame's one-shot effects, for a test.</summary>
    internal BurstEffects Bursts => _bursts;

    /// <summary>
    /// The frame's econ effects, decided at the start of its pose (<see cref="MomentScene.DecideEconParticles"/>, B69 g):
    /// <c>ProcessOnDataChangedEvents</c> and <c>SimulateEntities</c> run before <c>ThreadedBoneSetup</c>
    /// (cdll_client_int.cpp:2193-2239), so a create's fast-cull clear places this frame.
    /// </summary>
    /// <remarks>
    /// When it decides is <see cref="EconDecisionGate"/>'s.
    /// </remarks>
    private void DecideEconParticles(MomentInfo info)
    {
        IReadOnlyDictionary<string, ParticleSystem>? systems = _frame.Loaded?.Assets?.ParticleSystemsByName;

        if (_econGate.Next(Skip, Skipping, systems is { Count: > 0 }) is not { } landed || systems is null)
        {
            // Nothing decided is nothing offered: the last decision belongs to a frame before this one (B69 review).
            _bursts.ForgetEconDecision();

            return;
        }

        // `FindParticleSystem` as one delegate per level's systems, not a method group made each frame (B69 review).
        if (!ReferenceEquals(systems, _econFoundIn))
        {
            _econFoundIn = systems;
            _econFound = systems.ContainsKey;
        }

        _bursts.DecideEconParticles(_moment.EconItems, info.CurrentTick, landed, _econFound!);
    }

    /// <summary>The systems <see cref="_econFound"/> asks.</summary>
    private IReadOnlyDictionary<string, ParticleSystem>? _econFoundIn;

    /// <summary>Whether a system of that name is loaded, over <see cref="_econFoundIn"/>.</summary>
    private Func<string, bool>? _econFound;

    /// <summary>A skip taken and not yet handed to effects that ran.</summary>
    private bool _seekPending;

    /// <summary>Whether a skip is held for the next frame whose effects run, for a test.</summary>
    internal bool SeekPending => _seekPending;

    /// <summary>The host landed on a tick (D283 group B), whose received feeds stand in for the timeline's; null otherwise.</summary>
    private DemoHost? LandedHost(int tick) => (_moments.Source as TimelineMoments)?.LandedHost(tick);

    /// <summary>
    /// The host whose reads the HUD hears at a tick, as the window hands the HUD its host (`ViewerPresenter.Frame`): the one
    /// the frame drew, which can stand a tick short (B954), else the one landed there; null with none.
    /// </summary>
    private DemoHost? HeardHost(int tick) =>
        _moments.Source is TimelineMoments moments ? moments.DrawnHost(tick) ?? moments.LandedHost(tick) : null;

    /// <summary>The temp entities the drawn host fired, its whole history read by window (D283 group G).</summary>
    private EffectFeeds? HostEffects => (_moments.Source as TimelineMoments)?.Effects;

    /// <summary>The drawn host, whose received feeds are read by window (D283 group G); null with none.</summary>
    private DemoHost? DrawnHost => (_moments.Source as TimelineMoments)?.Playback?.Host;

    /// <summary>What a bullet is traced against this frame.</summary>
    private BulletScene BulletSceneNow => new(_frame.Timeline, _frame.Loaded?.Level, _moments.Source, _frame.ShownTick, _moments.SamplesPlaying(_frame.Playing));

    /// <summary>What the decals are stepped against at a tick this frame shows.</summary>
    internal DecalFrame DecalFrameAt(int tick) =>
        new(
            _frame.Timeline,
            _frame.Loaded,
            _frame.Game,
            tick,
            _moments.PlayersShownAt(tick),
            BulletSceneNow,
            _frame.MaxDecals,
            _frame.MaxModelDecals,
            _sound.Scripts,
            DrawnHost?.Effects.Dispatches);

    /// <summary>The same for a light tick, which shows no frame of its own: its bullets traced at the tick, playing.</summary>
    private DecalFrame LightDecalFrameAt(int tick) =>
        DecalFrameAt(tick) with { Bullets = new BulletScene(_frame.Timeline, _frame.Loaded?.Level, _moments.Source, tick, Playing: true) };

    /// <summary>`CVoiceStatus::DrawHeadLabels` for this frame (<see cref="HeadLabels"/>, B549), or none where its gate refuses.</summary>
    private IReadOnlyList<ParticleBatch> PlayerSprites(FreeCamera viewing)
    {
        if (DrawnHost is not { } host)
        {
            // The lookup holds the host's values, which a closed demo must let go (B843 review 2, Fable).
            VoiceIconConVars = default;
            return [];
        }

        ((float X, float Y, float Z) _, (float X, float Y, float Z) right, (float X, float Y, float Z) _) = viewing.Basis();

        VoiceIconConVars = new Scene.Hud.HudConVars(host.ConVars.Lookup());

        return _headLabels.For(
            VoiceIconConVars,
            _frame.Speaking,
            _moments.PlayersShownAt(_frame.Tick),
            new System.Numerics.Vector3(right.X, right.Y, right.Z),
            _frame.Loaded?.Assets?.SpriteMaterials);
    }

    private readonly HeadLabels _headLabels = new();

    /// <summary>
    /// The ConVars the last frame's voice icons were gated by (`mp_tournament`, `mp_show_voice_icons`): a deliberate test seam
    /// (B843 review 1), read by no production code (D180's exception, named here), recording the value handed to
    /// `HeadLabels` rather than recomputing it. A mutant that hands `For` another value and keeps this one survives (review
    /// 2, Fable, Gemini); the property is the argument, in the one statement.
    /// </summary>
    internal Scene.Hud.HudConVars VoiceIconConVars { get; private set; }

    /// <summary>Steps this frame's particle effects and hands their quads to the device (B373).</summary>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <param name="viewing">The camera this frame, whose basis the quads face.</param>
    /// <param name="device">The device the frame is drawn with.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Beside `SetCamera` because it needs the same camera** — a billboard faces the view, so the
    /// quads cannot be built until the frame's camera is known, and this is the one per-frame view
    /// setup. **What is decided here is the presenters'** (D214): this is the order they are called in, the sounds they
    /// hand back, and the device.
    /// </remarks>
    public void Draw(in ViewFrame frame, FreeCamera viewing, Device3D device)
    {
        ArgumentNullException.ThrowIfNull(viewing);
        ArgumentNullException.ThrowIfNull(device);

        DrawOver(frame, viewing, device);
    }

    /// <summary>The same, over any device (D214).</summary>
    /// <param name="frame">What the window knows of the frame.</param>
    /// <param name="viewing">The camera this frame.</param>
    /// <param name="device">The device the frame is drawn with.</param>
    internal void DrawOver(in ViewFrame frame, FreeCamera viewing, IFrameDevice device)
    {
        _frame = frame;

        // **Every frame, a skip's included** (B702): the shadows are the frame's casters and the camera, with nothing
        // one-shot to fire, so a jump's frames draw them as any other. Timed where it runs (B243).
        long shadowsAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

        _shadows.Step(
            new ShadowStep(
                _frame.RenderToTextureShadows,
                _frame.Timeline,
                _frame.Loaded,
                _frame.Loaded is { } loaded ? _walk(loaded) : null,
                _frame.Tick,
                _moment.Drawn,
                _moments.PlayersShownAt(_frame.Tick),
                viewing,
                _frame.ViewportHeight,
                _frame.BlobbyShadows,
                _frame.ShadowMaxRendered,
                _frame.Shadows,
                LandedHost(_frame.Tick)),
            device,
            Parts);

        Part("camera particles/shadows", shadowsAt);

        // **`RenderPlayerSprites`, every frame a skip's too** (viewrender.cpp:2140): the head labels are the view's, not an
        // effect stepped through time (B549).
        device.SetPlayerSprites(PlayerSprites(viewing));

        // **No effects on a skip's frames** (B708): a jump rebuilds them at the landing (D221), and stepping them here over 99
        // ticks a frame would fire one-shots the engine's skip drops (`svc_TempEntities`, B504).
        if (Skipping)
        {
            _lastParticles = [];
            device.SetParticles([]);
            device.SetWaterParticles([]);

            // Every view's, the sky's and the monitors' too (Fable review, B734): they kept the frame before the skip.
            device.SetSkyParticles([]);
            device.SetMonitorParticles([]);

            return;
        }

        _particles.Workers.Threaded = frame.ThreadedParticles;

        int tick = _frame.Tick;

        // **Each step timed where it runs, nested under `camera particles`** (B243): that part held 1.3–1.8 ms no
        // counter named, even in an empty view (finding 86).
        long partAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

        _lights.Step(new LightStyleFrame(_frame.Timeline, _frame.Loaded, tick, _moment.WorldLights, _moment.Drawn, _walk, DrawnHost?.LightStyles), device);

        partAt = Part("camera particles/lights", partAt);

        // With the tracers' player pass, after the model pass has posed this frame's hitboxes.
        // A client bullet's landing sound comes back for the sound presenter: presenters do not reach sideways (D92).
        foreach (SceneSound landed in _decals.Step(DecalFrameAt(tick), device))
        {
            _sound.Emit(landed, view: true);
        }

        partAt = Part("camera particles/decals", partAt);

        _sound.StepClientSounds(
            new ClientSoundFrame(
                _frame.Timeline,
                _frame.Loaded,
                _frame.Game,
                tick,
                new Vector3(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z),
                _moments.Source,
                _frame.ShownTick,
                _frame.Playing,
                _frame.DemoFrameSeconds),
            _models);

        partAt = Part("camera particles/sounds", partAt);

        ImpactFrame impacts = new(
            _frame.Timeline, _frame.Loaded, tick, BulletSceneNow, viewing, _frame.ViewportWidth, _styleScale, _walk, device.DrawMonitors,
            LandedHost(tick), HostEffects);

        _impacts.Step(impacts);

        partAt = Part("camera particles/impacts", partAt);

        IReadOnlyList<ParticleBatch> batches = [];

        _frameParticles.ClearWater();

        // **A seek is the frame's one skip decision, not a long frame** (D221): a played frame of any length is one
        // step, as the engine's `Simulate( frametime )` is; only a frame the transport jumped to rebuilds the effects.
        // Held until the effects run, so a frame with no trail definition — which steps none — does not lose it.
        _seekPending |= Skip?.Take(ref _particlesTaken) == true;

        bool seeked = _seekPending;

        ParticleFrame particles = new(
            _frame.Timeline,
            _frame.Loaded,
            tick,
            viewing,
            _moment.Drawn,
            GlowFadeSeconds(_frame, CaptureFadeSeconds),
            _frame.ViewportHeight,
            _frame.DoPixelVisibility,
            _frame.ShownTick,
            seeked,
            _models.WorldView,
            _frame.Playing,
            _moment.FrameClock,
            LandedHost(tick));

        bool trails = _frameParticles.Trails(particles);

        partAt = Part("camera particles/trails", partAt);

        if (trails)
        {
            _bursts.Parts = Parts;
            _overheals.Clear();
            DrawnHost?.OverhealsInto(_overheals);
            DrawnHost?.CritBoostsInto(_critGlows, _critLoops);

            // The one-shot effects (D214). A tracer's near-miss whiz comes back for the sound presenter: presenters do
            // not reach sideways (D92).
            foreach (SceneSound whiz in _bursts.Step(new BurstFrame(
                         _frame.Timeline,
                         _frame.Loaded,
                         _frame.Game,
                         tick,
                         viewing,
                         _moments.Players,
                         _moments.Source,
                         _frame.ShownTick,
                         _frame.Playing,
                         _frame.FirstPerson,
                         _frame.Followed,
                         _frame.DrawViewmodel,
                         _frame.HealTargetMarker,
                         _sound.Scripts,
                         seeked,
                         _sound.Reloads,
                         HostEffects,
                         DrawnHost?.HealBeams,
                         DrawnHost?.MuzzleFlashes,
                         DrawnHost?.Dormancy,
                         Overheals: _overheals,
                         Crits: DrawnHost is { } crits ? new CritBoosts(_critGlows, _critLoops, crits.CritBoosts.ChargeCrits) : null)))
            {
                _sound.Emit(whiz, view: true);
            }

            // The crit-boosted players' loops, which are the demo's, not the camera's.
            foreach (SceneSound loop in _bursts.CritPowerSounds)
            {
                _sound.Emit(loop);
            }

            _seekPending = false;

            partAt = Part("camera particles/bursts", partAt);

            EffectEntityFrame strips = new(
                _frame.Timeline, _frame.Loaded, tick, viewing, _moment.Drawn, _frame.ViewportWidth, _moment.ViewerVisionFlags,
                DrawnHost);

            _frameParticles.Parts = Parts;
            _effectEntities.Parts = Parts;
            _effectEntities.Take(strips);
            batches = _frameParticles.Build(
                particles, device, (forward, right, up, sees) => _effectEntities.Build(strips, forward, right, up, sees));

            // The sky's and each water view's strips after its own particles and sprites (B711).
            _frameParticles.JoinMonitor(_effectEntities.MonitorsBuilt);
            _frameParticles.JoinSky(_effectEntities.SkyBuilt);
            _frameParticles.JoinWater(_effectEntities.WaterBuilt);

            partAt = Part("camera particles/build", partAt);
        }
        else
        {
            // No effects run, but the CritPower loops still take a landing held (B903 reviews 19, 20): the seek stays pending
            // for the effects, which may never run on this map.
            _bursts.PassCritPower(tick, seeked, _sound.Reloads);
        }

        batches = _impacts.With(batches, impacts);
        _lastParticles = batches;

        // Each sub-view's own impact emitters, singleton particles and client-side effects (B734).
        _frameParticles.JoinSky(_impacts.SkyBuilt);
        _frameParticles.JoinWater(_impacts.WaterBuilt);
        _frameParticles.JoinMonitor(_impacts.MonitorsBuilt);

        device.SetParticles(batches);

        // Each water view's own effects (B711), built with the main ones; none when no view collated this frame.
        device.SetWaterParticles(_frameParticles.WaterBatches);

        // The 3D sky's own, drawn in the sky pass through the sky camera, and the monitor's in its pass (B711).
        device.SetSkyParticles(_frameParticles.SkyBatches);
        device.SetMonitorParticles(_frameParticles.MonitorBatches);

        _ = Part("camera particles/hand", partAt);
    }
}
