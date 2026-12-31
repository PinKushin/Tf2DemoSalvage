using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What one frame's impact effects, sparks and tracer lines are stepped and drawn against.</summary>
/// <param name="Demo">The open demo, or null.</param>
/// <param name="Loaded">The loaded map, or null.</param>
/// <param name="Tick">The whole tick being shown.</param>
/// <param name="Bullets">The shots the host fired.</param>
/// <param name="Viewing">The frame's camera.</param>
/// <param name="ViewportWidth">The viewport's width in pixels, which a tracer line's width is measured against.</param>
/// <param name="StyleScale">A light style's value now, for a surface's colour.</param>
/// <param name="Walk">The map as the engine's light walk sees it, built once per map by whoever owns it.</param>
/// <param name="DrawMonitors">`cl_drawmonitors`: whether the monitors' views run, and so their <c>DrawEffects</c> (B736).</param>
/// <param name="Host">The client as this frame left it, for the monitors' cameras; null for none.</param>
/// <param name="Effects">The temp entities the drawn host fired (D283 group G): its sparks and its tracer dispatches; null draws none.</param>
public readonly record struct ImpactFrame(
    DemoMoments? Demo,
    LoadedMap? Loaded,
    int Tick,
    BulletScene Bullets,
    FreeCamera Viewing,
    int ViewportWidth,
    Func<int, float> StyleScale,
    Func<LoadedMap, DecalWorld> Walk,
    bool DrawMonitors,
    DemoHost? Host = null,
    EffectFeeds? Effects = null)
{
    /// <summary>The view's field of view beside the default one, for the falling snow (B990); null for no zoom.</summary>
    public ViewFov? Fov { get; init; }

    /// <summary>Whom the view follows, from his eyes or not: the snow falls round the recorder himself where it is he (B990); null for nobody.</summary>
    public int? Followed { get; init; }
}

/// <summary>What a loaded map holds that the impact effects read, as data (D214): a test supplies it by hand.</summary>
/// <param name="Level">The map's geometry.</param>
/// <param name="Impacts">Every bullet the map stops.</param>
/// <param name="ImpactDecals">The surface a bullet struck, or null when the map's content would not load.</param>
/// <param name="LightSamples">The map's light samples, or null when they would not read.</param>
/// <param name="Lighting">The level's lights, for a static prop's colour.</param>
/// <param name="Thumbnail">A texdata's thumbnail, decoded; null when the map's assets would not load.</param>
/// <param name="ParticleMaterials">The particle materials by name; null when the map's assets would not load.</param>
/// <param name="Walk">The map as the engine's light walk sees it.</param>
internal sealed record ImpactMap(
    MapLevel Level,
    IReadOnlyList<ShotImpact> Impacts,
    ImpactDecals? ImpactDecals,
    BspLightSamples? LightSamples,
    LevelLighting Lighting,
    Func<int, SurfaceThumbnail?>? Thumbnail,
    IReadOnlyDictionary<string, ParticleMaterial>? ParticleMaterials,
    Func<DecalWorld> Walk);

/// <summary>
/// The legacy particles of a demo: the debris, dust and sparks of every bullet's impact (`ImpactCallback`'s
/// `PerformCustomEffects`), every spark temp entity (`IEffects::Sparks`, `::MetalSparks`, `::Ricochet`) and every
/// `"Tracer"` dispatch's line (`TracerCallback`, `CFXDiscreetLine`) — B415.
/// </summary>
/// <remarks>
/// **Moved out of `MainForm` whole** (D214, thin view slice 3), where it was `StepImpactEffects`, `StepSparks`,
/// `WithImpactEffects`, `AddTracerLines`, `ColourOf` and `WorldTrace` with their ten fields: the same arithmetic, the
/// same order, the same seeds. The view's side is the constructor, one <see cref="Step"/> and one <see cref="With"/> a
/// frame, and <see cref="ClearMap"/>.
///
/// **A presenter (D90): it decides WHICH effects run and what they are drawn against.** Simulating one is
/// `ImpactEffectRunner` and `ImpactEffects`, Scene's; the quads it returns are drawn by whoever draws particles.
/// </remarks>
public sealed class ImpactParticles
{
    /// <summary>How long an impact effect is offered: a fleck lives three seconds, which is 198 ticks.</summary>
    private const int ImpactWindowTicks = 200;

    /// <summary>How long a `"Tracer"` dispatch is offered: 8192 units at 5000 a second is 1.64 s.</summary>
    private const int TracerLineWindowTicks = 120;

    /// <summary>`TRACER_FLAG_USEATTACHMENT`.</summary>
    private const int TracerUseAttachment = 0x2;

    /// <summary>How long a spark is offered — ten seconds, past a magnitude-15 electric spark's thirty-second ceiling only in theory.</summary>
    private const int SparkWindowTicks = 660;

    private readonly IPosedEntities _models;

    private readonly ILogger _renderLog;

    /// <summary>The frame being stepped or drawn, for the methods <see cref="Step"/> and <see cref="With"/> call.</summary>
    private ImpactFrame _frame;

    /// <summary>What that frame's map holds.</summary>
    private ImpactMap? _map;

    /// <summary>The map <see cref="_map"/> was read out of.</summary>
    private LoadedMap? _mapOf;

    /// <summary>`GetColorForSurface` over this map, built with the first impact effect that asks.</summary>
    private SurfaceColour? _surfaceColour;

    /// <summary>Each texdata's thumbnail, decoded the first time a colour asks for it.</summary>
    private readonly Dictionary<int, SurfaceThumbnail?> _thumbnails = [];

    /// <summary>The impact effects in flight.</summary>
    private readonly ImpactEffectRunner _impactEffects = new();

    /// <summary>The impacts in the effects' window this tick, reused.</summary>
    private readonly List<(int Index, ShotImpact Impact)> _impactsNow = [];

    /// <summary>The main view's emitters, singleton particles and client-side effects (B734).</summary>
    private readonly ImpactRenderables _main = new();

    /// <summary>The 3D sky's, each water view's and each monitor's own (B734).</summary>
    private readonly ImpactRenderables _sky = new();
    private readonly List<ImpactRenderables> _water = [];
    private readonly List<ImpactRenderables> _monitors = [];
    private readonly List<IReadOnlyList<ParticleBatch>> _waterBuilt = [];
    private readonly List<IReadOnlyList<ParticleBatch>> _monitorsBuilt = [];

    /// <summary>Each view's collation of an emitter's box and its place there, made once per view (B599).</summary>
    private readonly BoxCollation _boxes = new();
    private readonly Func<(Vector3 Min, Vector3 Max), bool> _mainSees;
    private readonly Func<(Vector3 Min, Vector3 Max), int> _mainPlace;
    private readonly Func<(Vector3 Min, Vector3 Max), bool> _skySees;
    private readonly Func<(Vector3 Min, Vector3 Max), int> _skyPlace;
    private readonly List<(Func<(Vector3 Min, Vector3 Max), bool> Sees, Func<(Vector3 Min, Vector3 Max), int> Place)> _waterViews = [];
    private readonly List<(Func<(Vector3 Min, Vector3 Max), bool> Sees, Func<(Vector3 Min, Vector3 Max), int> Place)> _monitorViews = [];

    /// <summary>The 3D sky's impact batches from the last build (B734); empty with no sky view.</summary>
    public IReadOnlyList<ParticleBatch> SkyBuilt { get; private set; } = [];

    /// <summary>Each water view's impact batches from the last build, in the views' order (B734).</summary>
    public IReadOnlyList<IReadOnlyList<ParticleBatch>> WaterBuilt => _waterBuilt;

    /// <summary>Each monitor view's impact batches from the last build, in the monitors' order (B734).</summary>
    public IReadOnlyList<IReadOnlyList<ParticleBatch>> MonitorsBuilt => _monitorsBuilt;

    /// <summary>Every effect dispatch in the tracer window this frame, reused.</summary>
    private readonly List<(int Index, SceneEffectDispatch Dispatch)> _tracerDispatchesNow = [];

    /// <summary>Each `"Tracer"` dispatch's line by its index in the feed, fixed at first sight; null for one too short.</summary>
    private readonly Dictionary<int, DiscreetLine?> _tracerLines = [];

    /// <summary>Every spark temp entity's effect, stepped by ticks as the impacts' are.</summary>
    private readonly ImpactEffectRunner _sparkEffects = new();

    /// <summary>Every `env_explosion`'s, likewise (B1074), and those in the window this tick.</summary>
    private readonly ImpactEffectRunner _blastEffects = new();
    private readonly List<(int Index, SceneBlast Blast)> _blastsNow = [];
    private readonly List<(int Index, int Tick, int Seed)> _blastEvents = [];

    /// <summary>Every spark in the window this tick, reused.</summary>
    private readonly List<(int Index, SceneSpark Spark)> _sparksNow = [];

    /// <summary>The window's sparks as the runner's events, reused.</summary>
    private readonly List<(int Index, int Tick, int Seed)> _sparkEvents = [];

    /// <summary>The frame's batches with the impact batches after them, reused; see <see cref="WithImpactEffects"/>.</summary>
    private readonly List<ParticleBatch> _withImpacts = [];

    /// <summary><see cref="DrawEffectsAt"/>, made once.</summary>
    private readonly Func<int, int> _drawEffectsAt;

    /// <summary>
    /// How many views run <c>DrawEffects</c> at a tick, each stepping every client-side effect once (B736): the main view,
    /// and every camera <c>DrawMonitors</c> walks while `cl_drawmonitors` is on.
    /// </summary>
    /// <remarks>
    /// <c>ViewDrawScene</c> ends with <c>clienteffects->DrawEffects( gpGlobals->frametime )</c> (`viewrender.cpp:1462-1463`),
    /// and its two callers are <c>RenderView</c>'s main view and <c>DrawOneMonitor</c> (`:3224`), which <c>DrawMonitors</c>
    /// runs for every active, non-dormant camera whether or not a monitor shows it (`:3240-3293`). Each effect's
    /// <c>Draw</c> runs its own <c>Update( frametime )</c> (`fx_quad.cpp:42-47`, `fx_discreetline.cpp:64-72`), so a camera
    /// in play ages them twice a frame. *Not reproduced:* <c>DrawOneMonitor</c>'s refusal of a fogged camera with no local
    /// player, as a demo always has one; and the monitor's own draw at the earlier step, as the effects step by ticks.
    /// </remarks>
    private int DrawEffectsAt(int tick) =>
        1 + (_frame.DrawMonitors && _frame.Host?.PointCameras is { } cameras ? cameras.At(tick).Count : 0);

    /// <summary>The view's own: the model set it draws with.</summary>
    /// <param name="models">The posed entities, for a tracer's barrel.</param>
    /// <param name="render">The render log.</param>
    public ImpactParticles(EntityModelSet models, ILogger render)
        : this((IPosedEntities)models, render)
    {
    }

    /// <summary>Over any posed entities.</summary>
    /// <param name="models">The posed entities, for a tracer's barrel.</param>
    /// <param name="render">The render log.</param>
    public ImpactParticles(IPosedEntities models, ILogger render)
    {
        _models = models;
        _renderLog = render;
        _drawEffectsAt = DrawEffectsAt;
        _mainSees = box => _models.WorldView is not { } view || _boxes.Sees(view, box.Min, box.Max);
        _mainPlace = box => _models.WorldView is { } view ? _boxes.Place(view, box.Min, box.Max) : 0;
        _skySees = box => _models.WorldView is { } view && _boxes.SeesInSky(view, box.Min, box.Max);
        _skyPlace = box => _models.WorldView is { } view ? _boxes.PlaceInSky(view, box.Min, box.Max) : 0;
    }

    /// <summary>The `cl_drawmonitors` the last frame was stepped or drawn with, for a test of its wiring.</summary>
    internal bool DrawMonitors => _frame.DrawMonitors;

    /// <summary>How many impact effects and how many spark effects are running, for an instrument.</summary>
    internal (int Impacts, int Sparks) Running => (_impactEffects.Count, _sparkEffects.Count);

    /// <summary>How many splashes are running, or were and made nothing.</summary>
    internal int RunningSplashes => _splashEffects.Count;

    /// <summary>Forgets what belonged to the map that is going: its surface colours, its effects and its tracer lines.</summary>
    public void ClearMap()
    {
        _surfaceColour = null;
        _thumbnails.Clear();
        _impactEffects.Clear();
        _sparkEffects.Clear();
        _blastEffects.Clear();
        _splashEffects.Clear();
        _dissolveEffects.Clear();
        _tracerLines.Clear();
        _smokeCells.Clear();
        _steamLight.Clear();
        _snowfall.Clear();
        _passtime.Clear();
        _snowedTo = null;
    }

    /// <summary>The falling snow of the map's `func_precipitation`s, round this view (B990).</summary>
    private readonly Snowfall _snowfall = new();

    /// <summary>The map's volumes of it, read from the host each frame, reused.</summary>
    private readonly List<SnowVolume> _snowVolumes = [];

    /// <summary>`curtime` as the snow was last stepped; null where it has not been.</summary>
    private float? _snowedTo;

    /// <summary>Longer than any frame that is played, so what passed was a seek and the air is filled again (D270).</summary>
    private const float LongestPlayedFrame = 1f;

    /// <summary>`CSnowFallManager::ClientThink` and its effect's step, by the time the host's frame took: none while paused (D279).</summary>
    /// <remarks>
    /// Above Valve: it falls round whoever looks. TF2's falls round the local player, who in a SourceTV recording is the camera only while it
    /// chases (`baseplayer_shared.cpp:332-356`), so a free camera would leave the snow behind. The recorder's own demo snows round him, as his TF2 did.
    /// </remarks>
    private void StepSnow()
    {
        if (_frame.Host is not { Entities: { } entities } host || _map?.Level is not { } level)
        {
            return;
        }

        _snowVolumes.Clear();

        foreach (ClientEntity entity in entities.All)
        {
            if (entity.Precipitation is { IsSnowfall: true } snow)
            {
                (float x, float y, float z) = entity.AbsOrigin;

                _snowVolumes.Add(new SnowVolume(entity.ModelPath, new Vector3(x, y, z), snow.Min, snow.Max));
            }
        }

        float? passed = host.CurTime - _snowedTo;

        _snowedTo = host.CurTime;

        if (_snowVolumes.Count == 0)
        {
            _snowfall.Clear();
            return;
        }

        // Where a recorded pause begins or ends its clock steps by less than a tick (`DemoHost.FrameTime`), in no frame time.
        bool played = passed is >= -LongestPlayedFrame and <= LongestPlayedFrame;

        if (passed is 0f || (played && host.Paused))
        {
            return;
        }

        (float x0, float y0, float z0) = _frame.Viewing.Origin;
        (Vector3 eye, Vector3 velocity) = (new Vector3(x0, y0, z0), Vector3.Zero);

        // `EyePosition()` and `GetAbsVelocity()` of the recorder while he lives, whether the view is from his eyes, over his shoulder or a taunt's.
        if (_frame.Followed == entities.LocalPlayer && entities.Get(entities.LocalPlayer) is { LifeState: 0 } he && entities.LocalMotion is { } motion)
        {
            (eye, velocity) = (PlayerEye.Of(he), new Vector3(motion.Velocity.X, motion.Velocity.Y, motion.Velocity.Z));
        }

        // Only a view narrower than the default is a zoom here. TF2 asks whether the two differ, and `demo_fov_override`, 0 there and 90 here, would
        // have every demo of a player at 75 zoomed.
        ViewFov fov = _frame.Fov is { } zoom && zoom.World < zoom.Default ? zoom : default;
        SnowWatcher watcher = new(eye, _frame.Viewing.Angles.Pitch, _frame.Viewing.Angles.Yaw, velocity, fov.World, fov.Default);

        if (!ReferenceEquals(_snowLevel, level))
        {
            (_snowLevel, _snowWorld) = (level, SnowWorldOf(level));
        }

        // Played backwards it falls as it does forwards: which flakes those were is no part of the demo.
        if (played)
        {
            _snowfall.Step(MathF.Abs(passed ?? 0f), _snowVolumes, watcher, entities.Windspeed(), _snowWorld);
        }
        else
        {
            _snowfall.Settle(_snowVolumes, watcher, entities.Windspeed(), _snowWorld);
        }
    }

    /// <summary>The map the snow last asked, and what it asks of it, made once a map.</summary>
    private MapLevel? _snowLevel;
    private SnowWorld _snowWorld;

    private static SnowWorld SnowWorldOf(MapLevel level) => new(
        at => !level.TraceBrushOnly((at.X, at.Y, at.Z), (at.X, at.Y, at.Z), 0f, BspLeafTree.ContentsSolid).StartSolid,
        (volume, at) => level.SolidInModel(volume.Model, at - volume.Origin),
        (volume, at) => level.BoxInPvs(at, volume.Min + volume.Origin, volume.Max + volume.Origin));

    /// <summary>Starts and steps every impact effect and spark in the frame's windows.</summary>
    /// <param name="frame">What this frame is stepped against.</param>
    public void Step(in ImpactFrame frame) => StepOver(frame, MapOf(frame));

    /// <summary>The same, over what the frame's map holds as data (D214).</summary>
    /// <param name="frame">What this frame is stepped against; its map is not read here.</param>
    /// <param name="map">What the map holds, or null for none.</param>
    internal void StepOver(in ImpactFrame frame, ImpactMap? map)
    {
        _frame = frame;
        _map = map;

        StepImpactEffects(frame.Tick);
        StepSparks(frame.Tick);
        StepBlasts(frame.Tick);
        StepSplashes(frame.Tick);
        StepDissolves(frame.Tick);
        StepSnow();
        _passtime.Step(frame, map?.Level);
    }

    /// <summary>Pass Time's marks (B1349).</summary>
    private readonly PasstimeMarks _passtime = new();

    /// <summary>The impact effects' quads added to the frame's particle batches, one per material.</summary>
    /// <param name="batches">The frame's particle batches so far.</param>
    /// <param name="frame">What this frame is drawn against.</param>
    /// <returns>The batches with the impact effects', the sparks' and the tracer lines' after them; the same list when there are none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="batches"/> is null.</exception>
    /// <remarks>The corner lists are handed to the device and read by this frame's draw, before the next refill.</remarks>
    public IReadOnlyList<ParticleBatch> With(IReadOnlyList<ParticleBatch> batches, in ImpactFrame frame)
    {
        ArgumentNullException.ThrowIfNull(batches);

        return WithOver(batches, frame, MapOf(frame));
    }

    /// <summary>The same, over what the frame's map holds as data (D214).</summary>
    /// <param name="batches">The frame's particle batches so far.</param>
    /// <param name="frame">What this frame is drawn against; its map is not read here.</param>
    /// <param name="map">What the map holds, or null for none.</param>
    /// <returns>The batches, as <see cref="With"/> returns them.</returns>
    internal IReadOnlyList<ParticleBatch> WithOver(IReadOnlyList<ParticleBatch> batches, in ImpactFrame frame, ImpactMap? map)
    {
        _frame = frame;
        _map = map;

        return WithImpactEffects(batches, frame.Viewing);
    }

    /// <summary>What a frame's map holds, read out once a map.</summary>
    private ImpactMap? MapOf(in ImpactFrame frame)
    {
        if (!ReferenceEquals(frame.Loaded, _mapOf))
        {
            _mapOf = frame.Loaded;
            _map = frame.Loaded is { } loaded ? Unpack(loaded, frame.Walk) : null;
        }

        // The bullets are the drawn host's, made as each fired (D283 group G): the map holds none.
        return _map is null ? null : _map with { Impacts = frame.Bullets.Shots?.Impacts ?? [] };
    }

    private static ImpactMap Unpack(LoadedMap loaded, Func<LoadedMap, DecalWorld> walk)
    {
        MapAssets? assets = loaded.Assets;

        return new ImpactMap(
            loaded.Level,
            [],
            loaded.ImpactDecals,
            loaded.LightSamples,
            loaded.Lighting,
            assets is null ? null : texdata => Thumbnail(assets, texdata),
            assets?.ParticleMaterials,
            () => walk(loaded));
    }

    /// <summary>A texdata's thumbnail as `GetColorForSurface` samples it, or null for a texture with none.</summary>
    private static SurfaceThumbnail? Thumbnail(MapAssets assets, int texdata) =>
        texdata >= 0 && texdata < assets.Textures.Count &&
        assets.Textures[texdata] is { Thumbnail: { } small } texture
            ? new SurfaceThumbnail(
                small.Image.ToRgba(small.Width, small.Height), small.Width, small.Height,
                texture.MappingWidth, texture.MappingHeight)
            : null;

    /// <summary>Starts and steps the debris, dust and sparks of every impact in the window (B415).</summary>
    /// <remarks>
    /// **Only where `Impact` returned true**, as `ImpactCallback` asks: a bullet with a decal on the world, not one a
    /// player stopped. The surface's colour is asked only by the effects that tint.
    /// </remarks>
    private void StepImpactEffects(int tick)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Demo is not { } demo ||
            _map is not { ImpactDecals: { } impacts, LightSamples: { } samples, Thumbnail: { } thumbnail } loaded)
        {
            return;
        }

        MapLevel level = loaded.Level;

        TickWindow.Between(loaded.Impacts, static impact => impact.Tick, tick - ImpactWindowTicks, tick, _impactsNow);

        _impactEffects.Advance(
            _impactsNow,
            tick,
            demo.IntervalPerTick,
            (_, impact, random) =>
            {
                // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
                if (impact.WaterEntry is not null ||
                    impact.Struck is not null ||
                    impact.MetRagdoll ||
                    (impact.Solid is { } solid && !solid.Takes(impact)) ||
                    impacts.For(impact) is null ||
                    impacts.Surface(impact) is not { } surface)
                {
                    return null;
                }

                Vector3 start = new(impact.Start.X, impact.Start.Y, impact.Start.Z);
                Vector3 end = new(impact.End.X, impact.End.Y, impact.End.Z);
                Vector3 normal = new(impact.Normal.X, impact.Normal.Y, impact.Normal.Z);

                return ImpactEffects.Perform(
                    surface.GameMaterial,
                    surface.Flags,
                    end,
                    normal,
                    Vector3.Normalize(end - start),
                    () =>
                    {
                        // `GetColorForSurface`: a static prop asks the prop manager, an entity `GetModelMaterialColorAndLighting`
                        // as that does, the world `R_LightVec`.
                        // The sun from the state's own slot (B170): asked apart, a sun refused its slot would be counted in the cube and again.
                        bool model = impact.StaticProp >= 0 || impact.Solid is not null;
                        PointLighting propLight = model ? loaded.Lighting.LightingAt(end.X, end.Y, end.Z) : PointLighting.None;
                        (float r, float g, float b) = model
                            ? SurfaceColour.OfStaticProp(propLight, LevelLighting.SunOf(propLight.State), end, normal)
                            : ColourOf(loaded, samples, thumbnail).At(start, end);

                        return new Vector3(r, g, b);
                    },
                    WorldTrace(level),
                    random);
            },
            WorldTrace(level),
            _drawEffectsAt);
    }

    private IReadOnlyList<ParticleBatch> WithImpactEffects(IReadOnlyList<ParticleBatch> batches, FreeCamera viewing)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_map?.ParticleMaterials is not { } materials)
        {
            // The sub-views' lists are joined every frame: a frame that builds none must not hand them the last one's.
            ClearSubViews();

            return batches;
        }

        (float fx, float fy, float fz) = AngleVectors.Forward(viewing.Angles.Pitch, viewing.Angles.Yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(viewing.Angles.Pitch, viewing.Angles.Yaw, viewing.Angles.Roll);
        (float ux, float uy, float uz) = AngleVectors.Up(viewing.Angles.Pitch, viewing.Angles.Yaw, viewing.Angles.Roll);
        Vector3 eye = new(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z);

        // **Nothing here is made per frame** (B599): the runners are named rather than put in an array, and the
        // batch list is reused — `SetParticles` copies what it keeps before the next frame refills it, as it already does
        // for the corner lists.

        // **Every view draws the emitters it collates, from its own camera** (B734): each emitter is a translucent
        // renderable of the leaf system, the simple singleton is drawn by every view but the 3D sky, and the client-side
        // quads and tracer lines by the views that run `ViewDrawScene` — the main view and each monitor.
        CollationView? collated = _models.WorldView;

        BuildView(
            _main, eye, new Vector3(fx, fy, fz), new Vector3(rx, ry, rz), new Vector3(ux, uy, uz),
            collated is null ? null : _mainSees, collated is null ? null : _mainPlace, clientEffects: true, singletons: true,
            _frame.ViewportWidth * 0.5f);
        BuildSubViews(collated, materials);

        if (!_main.Any)
        {
            return batches;
        }

        List<ParticleBatch> all = _withImpacts;

        all.Clear();
        all.AddRange(batches);

        // Indexed: the list is interface-typed, and a `foreach` boxed its enumerator every frame (B599).
        IReadOnlyList<ParticleBatch> own = _main.Batches(materials);

        for (int at = 0; at < own.Count; at++)
        {
            ParticleBatch built = own[at];

            all.Add(built);

            // What each impact batch drew and where, so a glow seen on screen can be named from the log.
            if (_renderLog.IsEnabled(LogLevel.Debug))
            {
                DetailSpriteVertex first = built.Corners[0];

                // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                _renderLog.LogDebug(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"impact batch {built.Pass} at {_frame.Tick}: {built.Corners.Count / 6} quads, first corner ({first.X:0} {first.Y:0} {first.Z:0}) rgba ({first.Red:0.00} {first.Green:0.00} {first.Blue:0.00} {first.Alpha:0.00})"));
            }
        }

        return all;
    }

    /// <summary>One view's emitters, singleton particles and client-side effects (B734).</summary>
    private void BuildView(
        ImpactRenderables into,
        Vector3 eye,
        Vector3 forward,
        Vector3 right,
        Vector3 up,
        Func<(Vector3 Min, Vector3 Max), bool>? sees,
        Func<(Vector3 Min, Vector3 Max), int>? place,
        bool clientEffects,
        bool singletons,
        float halfWidth)
    {
        into.Begin();
        _impactEffects.Render(into, eye, forward, right, up, sees, place, clientEffects, singletons);
        _sparkEffects.Render(into, eye, forward, right, up, sees, place, clientEffects, singletons);
        _blastEffects.Render(into, eye, forward, right, up, sees, place, clientEffects, singletons);
        _splashEffects.Render(into, eye, forward, right, up, sees, place, clientEffects, singletons);
        _dissolveEffects.Render(into, eye, forward, right, up, sees, place, clientEffects, singletons);

        // A map's own dust and smoke (B990), the host's: dormant or not, as the effect is in the leaf system and not the entity.
        if (_frame.Host?.Entities is { } entities)
        {
            foreach (ClientEntity entity in entities.All)
            {
                if (entity.Dust is { } dust)
                {
                    into.Add(dust, eye, forward, right, up, sees, place);
                }
                else if (entity.SmokeStack is { } stack)
                {
                    bool sphere = stack.Material is { } named && _map?.ParticleMaterials is { } known &&
                        known.TryGetValue(named, out ParticleMaterial drawn) && drawn.Adds.Sphere;

                    into.Add(stack, eye, forward, right, up, sees, place, sphere);
                }
                else if (entity.SteamJet is { } jet)
                {
                    into.Add(jet, LightOf(entity.Index, jet.Ramp), eye, forward, right, up, sees, place);
                }
                else if (entity.Screen is { Watch: not null } watch)
                {
                    // On the view model of the eyes looked through, which the main view alone draws (`DrawViewModels`).
                    // One that names no owner is the recorder's, as `DemoHost.Viewmodel` has it.
                    if (ReferenceEquals(into, _main) && watch.On is { } held && _frame.Followed is { } followed &&
                        (entities.Get(held)?.ViewModelOwner ?? followed) == followed &&
                        _models.AttachmentPoint(ViewmodelScene.OffHandEntityIndex, watch.Attachment) is { } face)
                    {
                        into.AddToViewModel(watch, _models.ViewModelEffectPoint(face), eye);
                    }
                }
                else if (entity.Screen is { On: { } building } screen)
                {
                    if (_models.AttachmentPoint(building, screen.Attachment) is { } panel)
                    {
                        into.Add(screen, panel, eye, sees, place);
                    }
                }
                else if (entity is { WorldText: { } text, ShowsText: true })
                {
                    into.Add(text, entity.AbsOrigin, entity.AbsAngles, right, up, _frame.Host.CurTime, entities.ClientConVars, sees, place);
                }
                else if (entity is { IsFlagReturnIcon: true, IsDormant: false })
                {
                    if (FlagOf(_frame.Host, entity) is { } flag)
                    {
                        (float x, float y, float z) = entity.AbsOrigin;

                        into.Add(
                            flag, _frame.Host.Frame?.RoundState, new Vector3(x, y, z), right, up, _frame.Host.CurTime, entities.ClientConVars, sees, place);
                    }
                }
                else if (entity.SmokeVolume is { } volume)
                {
                    (float x, float y, float z) = entity.AbsOrigin;

                    into.Add(volume, new Vector3(x, y, z), CellsOf(entity, volume), eye, forward, right, up, sees, place);
                }
            }
        }

        into.Add(_snowfall.Effect, eye, forward, right, up, sees, place, clientEffects, singletons);
        into.Add(_passtime.Effect, eye, forward, right, up, sees, place, clientEffects, singletons);

        if (clientEffects)
        {
            AddTracerLines(into, eye, forward, halfWidth);
        }
    }

    /// <summary>`dynamic_cast&lt; CCaptureFlag * &gt;( GetOwnerEntity() )` of a ring over a dropped flag (B1351).</summary>
    private static SceneFlag? FlagOf(DemoHost host, ClientEntity ring)
    {
        if (host.OwnerEntityOf(ring.Index) is { } owner && host.Frame?.Flags is { } known)
        {
            foreach (SceneFlag flag in known.Flags)
            {
                if (flag.EntityIndex == owner)
                {
                    return flag;
                }
            }
        }

        return null;
    }

    /// <summary>Each smoke volume's cells, by its entity and when that was made: the map's, so worked out once (B990).</summary>
    private readonly Dictionary<int, ((float CurTime, float X, float Y, float Z)? Made, IReadOnlyList<SmokeCell> Cells)> _smokeCells = [];

    private IReadOnlyList<SmokeCell> CellsOf(ClientEntity entity, ClientSmokeVolume volume)
    {
        if (_smokeCells.TryGetValue(entity.Index, out ((float CurTime, float X, float Y, float Z)? Made, IReadOnlyList<SmokeCell> Cells) held) &&
            held.Made == entity.Created && held.Cells.Count == volume.Cells.X * volume.Cells.Y * volume.Cells.Z)
        {
            return held.Cells;
        }

        IReadOnlyList<SmokeCell> cells = MadeCells(_map!, volume);

        _smokeCells[entity.Index] = (entity.Created, cells);
        return cells;
    }

    /// <summary>Apart from <see cref="CellsOf"/>, whose every call would otherwise make the closure.</summary>
    private static IReadOnlyList<SmokeCell> MadeCells(ImpactMap map, ClientSmokeVolume volume) =>
        SmokeVolumeCells.Of(volume, at => EffectEntities.LightAt(map.Lighting, at), WorldTrace(map.Level));

    /// <summary>Each steam jet's light and what it was sampled with: the map's, so asked again only when the jet does (B990).</summary>
    private readonly Dictionary<int, (SteamRamp Ramp, Vector3[] Colors)> _steamLight = [];

    /// <summary>A jet's five colors; `internal` for a test of what is asked again.</summary>
    /// <param name="index">The jet's entity.</param>
    /// <param name="ramp">What it last sampled with.</param>
    internal Vector3[] LightOf(int index, SteamRamp ramp)
    {
        if (_steamLight.TryGetValue(index, out (SteamRamp Ramp, Vector3[] Colors) held) && held.Ramp == ramp)
        {
            return held.Colors;
        }

        Vector3[] colors = SteamLight(_map!, ramp);

        _steamLight[index] = (ramp, colors);
        return colors;
    }

    /// <summary>Apart from <see cref="LightOf"/>, whose every call would otherwise make the closure.</summary>
    private static Vector3[] SteamLight(ImpactMap map, SteamRamp ramp) =>
        ImpactDraw.SteamColors(ramp, at => EffectEntities.UnclampedLightAt(map.Lighting, at));

    /// <summary>Empties the sky's, the water views' and the monitors' lists.</summary>
    private void ClearSubViews()
    {
        SkyBuilt = [];
        _waterBuilt.Clear();
        _monitorsBuilt.Clear();
    }

    /// <summary>
    /// The 3D sky's, each water view's and each monitor's own (B734): every view collates the emitters over its own leaves,
    /// from its own camera (`viewrender.cpp:4869-5030`, `:5411-5440`, `:3168-3238`).
    /// </summary>
    private void BuildSubViews(CollationView? collated, IReadOnlyDictionary<string, ParticleMaterial> materials)
    {
        ClearSubViews();

        if (collated is null)
        {
            return;
        }

        if (collated.Views.SkyCamera is { } sky)
        {
            ((float X, float Y, float Z) f, (float X, float Y, float Z) r, (float X, float Y, float Z) u) = sky.Basis();

            BuildView(
                _sky, new Vector3(sky.Origin.X, sky.Origin.Y, sky.Origin.Z), new Vector3(f.X, f.Y, f.Z), new Vector3(r.X, r.Y, r.Z),
                new Vector3(u.X, u.Y, u.Z), _skySees, _skyPlace, clientEffects: false, singletons: false, 0f);
            SkyBuilt = _sky.Batches(materials);
        }

        IReadOnlyList<RenderableView> water = collated.Views.Water ?? [];

        for (int at = 0; at < water.Count; at++)
        {
            RenderableView own = water[at];
            (ImpactRenderables renderables, Func<(Vector3 Min, Vector3 Max), bool> sees, Func<(Vector3 Min, Vector3 Max), int> place) =
                ViewOf(_water, _waterViews, at, water: true);

            BuildView(
                renderables, new Vector3(own.Origin.X, own.Origin.Y, own.Origin.Z), new Vector3(own.Forward.X, own.Forward.Y, own.Forward.Z),
                new Vector3(own.Right.X, own.Right.Y, own.Right.Z), new Vector3(own.Up.X, own.Up.Y, own.Up.Z), sees, place,
                clientEffects: false, singletons: true, 0f);
            _waterBuilt.Add(renderables.Batches(materials));
        }

        IReadOnlyList<MonitorRenderableView> monitors = collated.Views.Monitors ?? [];

        for (int at = 0; at < monitors.Count; at++)
        {
            (ImpactRenderables renderables, Func<(Vector3 Min, Vector3 Max), bool> sees, Func<(Vector3 Min, Vector3 Max), int> place) =
                ViewOf(_monitors, _monitorViews, at, water: false);

            if (monitors[at].World.Camera is not { } camera)
            {
                _monitorsBuilt.Add([]);
                continue;
            }

            ((float X, float Y, float Z) f, (float X, float Y, float Z) r, (float X, float Y, float Z) u) = camera.Basis();

            // A tracer line's width is measured against the view's own width; a monitor's target is drawn at aspect one
            // unless the camera asks for the screen's (`viewrender.cpp:3218`). *Interpolated:* its height stands for its width.
            BuildView(
                renderables, new Vector3(camera.Origin.X, camera.Origin.Y, camera.Origin.Z), new Vector3(f.X, f.Y, f.Z),
                new Vector3(r.X, r.Y, r.Z), new Vector3(u.X, u.Y, u.Z), sees, place, clientEffects: true, singletons: true,
                monitors[at].World.ViewportHeight * 0.5f);
            _monitorsBuilt.Add(renderables.Batches(materials));
        }
    }

    /// <summary>A sub-view's renderables, cull and place by its index, made once per index (B599).</summary>
    private (ImpactRenderables Renderables, Func<(Vector3 Min, Vector3 Max), bool> Sees, Func<(Vector3 Min, Vector3 Max), int> Place) ViewOf(
        List<ImpactRenderables> renderables,
        List<(Func<(Vector3 Min, Vector3 Max), bool> Sees, Func<(Vector3 Min, Vector3 Max), int> Place)> views,
        int at,
        bool water)
    {
        while (views.Count <= at)
        {
            int index = views.Count;

            renderables.Add(new ImpactRenderables());
            views.Add(water
                ? (box => _models.WorldView is { } view && _boxes.SeesInWater(view, index, box.Min, box.Max),
                    box => _models.WorldView is { } view ? _boxes.PlaceInWater(view, index, box.Min, box.Max) : 0)
                : (box => _models.WorldView is { } view && _boxes.SeesInMonitor(view, index, box.Min, box.Max),
                    box => _models.WorldView is { } view ? _boxes.PlaceInMonitor(view, index, box.Min, box.Max) : 0));
        }

        return (renderables[at], views[at].Sees, views[at].Place);
    }

    /// <summary>Draws every `"Tracer"` dispatch in flight as `CFXDiscreetLine` quads — `TracerCallback` (B415).</summary>
    /// <remarks>
    /// **The start is read ONCE**, as `GetTracerOrigin` reads the attachment when the dispatch arrives: the line then
    /// flies its own path and does not follow the barrel. A server-side shooter's `m_vStart` is the multiplayer
    /// sentinel (999, 999, 999) from `ComputeTracerStartPosition`, "so the results … should never actually get used";
    /// so a dispatch whose entity is not posed yet is asked again next frame rather than fixed there. Stepped by
    /// ticks: `Draw` runs `Update` first, so the line is one tick old on the tick it arrives.
    /// </remarks>
    private void AddTracerLines(ImpactRenderables into, Vector3 eye, Vector3 forward, float halfWidth)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Demo is not { } demo || _frame.Effects?.Dispatches is not { } dispatches)
        {
            return;
        }

        int tick = _frame.Tick;

        TickWindow.Between(
            dispatches.All, static dispatch => dispatch.Tick, tick - TracerLineWindowTicks, tick, _tracerDispatchesNow);

        // A `CFXDiscreetLine` is a client-side effect, drawn after the view (B734).
        List<DetailSpriteVertex> corners = _tracerCorners;

        corners.Clear();

        foreach ((int index, SceneEffectDispatch dispatch) in _tracerDispatchesNow)
        {
            if (!string.Equals(dispatches.Names.Name(dispatch.Name), "Tracer", StringComparison.Ordinal))
            {
                continue;
            }

            if (!_tracerLines.TryGetValue(index, out DiscreetLine? line))
            {
                (float X, float Y, float Z)? barrel = (dispatch.Flags & TracerUseAttachment) != 0
                    ? _models.AttachmentPosition(dispatch.Entity, dispatch.Attachment)
                    : null;

                if (barrel is null && (dispatch.Flags & TracerUseAttachment) != 0 && !_models.IsPosed(dispatch.Entity))
                {
                    continue;
                }

                (float X, float Y, float Z) start = barrel ?? dispatch.Start;

                line = DiscreetLines.Tracer(
                    new Vector3(start.X, start.Y, start.Z),
                    new Vector3(dispatch.Origin.X, dispatch.Origin.Y, dispatch.Origin.Z),
                    dispatch.Scale != 0f ? dispatch.Scale : DiscreetLines.TracerSpeed,
                    SeededDraw.For(SeededDraw.Of(index, 0, salt: 3)));

                _tracerLines[index] = line;
            }

            if (line is { } flying)
            {
                // One `Update` for each view's `DrawEffects` on every tick it has flown, its own included (B736).
                DiscreetLines.Draw(
                    flying, StepsSince(dispatch.Tick, demo, tick) * demo.IntervalPerTick, eye, forward, halfWidth, corners);
            }
        }

        into.AddClientEffect(DiscreetLines.TracerMaterial, corners);
    }

    /// <summary>One view's tracer corners, reused.</summary>
    private readonly List<DetailSpriteVertex> _tracerCorners = [];

    /// <summary>
    /// The views' <c>DrawEffects</c> summed tick by tick over the tracer window ending at <see cref="_stepsTick"/>: entry
    /// <c>i</c> holds the sum from the window's first tick through its <c>i</c>th. Built once a frame, not once a line.
    /// </summary>
    private readonly int[] _stepsThrough = new int[TracerLineWindowTicks + 1];
    private int _stepsTick = int.MinValue;
    private DemoMoments? _stepsOf;
    private bool _stepsMonitors;

    /// <summary>How many `Update`s a client-side effect born at a tick has had by this one, both ends included (B736).</summary>
    private int StepsSince(int born, DemoMoments demo, int tick)
    {
        int first = tick - TracerLineWindowTicks;

        if (tick != _stepsTick || !ReferenceEquals(demo, _stepsOf) || _frame.DrawMonitors != _stepsMonitors)
        {
            int sum = 0;

            for (int i = 0; i < _stepsThrough.Length; i++)
            {
                sum += DrawEffectsAt(first + i);
                _stepsThrough[i] = sum;
            }

            _stepsTick = tick;
            _stepsOf = demo;
            _stepsMonitors = _frame.DrawMonitors;
        }

        int from = born - first;

        return _stepsThrough[^1] - (from > 0 ? _stepsThrough[from - 1] : 0);
    }

    /// <summary>Brings every spark's effect to this tick — `IEffects::Sparks`, `::MetalSparks` and `::Ricochet` (B415).</summary>
    /// <remarks>A ricochet's sound is <see cref="ClientFrameSounds"/>'s.</remarks>
    private void StepSparks(int tick)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Demo is not { } demo || _frame.Effects is not { } effects || _map?.Level is not { } level)
        {
            return;
        }

        IReadOnlyList<SceneSpark> sparks = effects.Sparks.All;

        TickWindow.Between(sparks, static spark => spark.Tick, tick - SparkWindowTicks, tick, _sparksNow);

        _sparkEvents.Clear();

        foreach ((int index, SceneSpark spark) in _sparksNow)
        {
            _sparkEvents.Add((index, spark.Tick, SeededDraw.Of(index, 0, salt: 4)));
        }

        Func<Vector3, Vector3, BspTrace> trace = WorldTrace(level);

        _sparkEffects.Advance(
            _sparkEvents,
            tick,
            demo.IntervalPerTick,
            (index, random) =>
            {
                SceneSpark spark = sparks[index];
                Vector3 at = new(spark.Position.X, spark.Position.Y, spark.Position.Z);
                Vector3 toward = new(spark.Direction.X, spark.Direction.Y, spark.Direction.Z);

                return spark.Kind == SparkKind.Electric
                    ? ImpactEffects.Sparks(at, spark.Magnitude, spark.TrailLength, toward, trace, random)
                    : ImpactEffects.MetalSparks(at, toward, random);
            },
            trace,
            _drawEffectsAt);
    }

    /// <summary>Brings every blast's effect to this tick — `C_TEExplosion::PostDataUpdate` (`c_te_explosion.cpp:249-281`; B1074).</summary>
    /// <remarks>Its flash is <see cref="BlastFlashes"/>'s, its sounds <see cref="ClientFrameSounds"/>'.</remarks>
    private void StepBlasts(int tick)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Demo is not { } demo || _frame.Effects is not { } effects || _map is not { } map)
        {
            return;
        }

        IReadOnlyList<SceneBlast> blasts = effects.Blasts.All;

        // The longest of it lives three seconds, as a bullet's flecks do.
        TickWindow.Between(blasts, static blast => blast.Tick, tick - ImpactWindowTicks, tick, _blastsNow);
        _blastEvents.Clear();

        foreach ((int index, SceneBlast blast) in _blastsNow)
        {
            _blastEvents.Add((index, blast.Tick, SeededDraw.Of(index, 0, salt: 5)));
        }

        Func<Vector3, Vector3, BspTrace> trace = WorldTrace(map.Level);

        _blastEffects.Advance(
            _blastEvents,
            tick,
            demo.IntervalPerTick,
            (index, random) => BlastEffects.Create(blasts[index], trace, at => EffectEntities.LightAt(map.Lighting, at), random),
            trace,
            _drawEffectsAt);
    }

    /// <summary>What the client's dead throw up as they fall into water (`PhysicsSplash`, B1074).</summary>
    private readonly ImpactEffectRunner _splashEffects = new();

    /// <summary>Every splash in the window this tick, reused.</summary>
    private readonly List<(int Index, BodySplash Splash)> _splashesNow = [];

    /// <summary>`MASK_WATER`: `CONTENTS_WATER | CONTENTS_MOVEABLE | CONTENTS_SLIME`.</summary>
    private const int WaterMask = 0x4030;

    /// <summary>Every splash the server sent in the window, reused.</summary>
    private readonly List<(int Index, int Tick)> _sentSplashes = [];
    private IReadOnlyList<SceneEffectDispatch>? _sentOf;
    private int _sentListed;

    /// <summary>Lists the splashes among what the server sent as the list grows, so a frame asks the names of its own alone; another list is listed anew.</summary>
    private void ListSplashes(EffectDispatchFeed? sent)
    {
        IReadOnlyList<SceneEffectDispatch> all = sent?.All ?? [];

        if (!ReferenceEquals(all, _sentOf) || all.Count < _sentListed)
        {
            (_sentOf, _sentListed) = (all, 0);
            _sentSplashes.Clear();
        }

        for (; _sentListed < all.Count; _sentListed++)
        {
            string? name = sent!.Names.Name(all[_sentListed].Name);

            if (ImpactEffects.IsSplash(name) || ImpactEffects.IsRipple(name))
            {
                _sentSplashes.Add((_sentListed, all[_sentListed].Tick));
            }
        }
    }

    private void StepSplashes(int tick)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Demo is not { } demo || _map is not { Level: { } level, Lighting: { } lighting })
        {
            return;
        }

        IReadOnlyList<BodySplash> bodies = ClientPhysics.Of(_frame.Host)?.Splashes.All ?? [];
        EffectDispatchFeed? sent = _frame.Effects?.Dispatches;
        _sparkEvents.Clear();
        TickWindow.Between(bodies, static splash => splash.Tick, tick - ImpactWindowTicks, tick, _splashesNow);

        // One runner for both: a corpse's have the even numbers.
        foreach ((int index, BodySplash splash) in _splashesNow)
        {
            _sparkEvents.Add((2 * index, splash.Tick, SeededDraw.Of(index, 0, salt: 6)));
        }

        ListSplashes(sent);

        for (int each = _sentSplashes.Count - 1; each >= 0 && _sentSplashes[each].Tick > tick - ImpactWindowTicks; each--)
        {
            (int index, int at) = _sentSplashes[each];

            if (at <= tick)
            {
                _sparkEvents.Add(((2 * index) + 1, at, SeededDraw.Of(index, 1, salt: 6)));
            }
        }

        _splashEffects.Advance(_sparkEvents, tick, demo.IntervalPerTick, Made, WorldTrace(level), _drawEffectsAt);

        ImpactEffect? Made(int number, Func<float, float, float> random)
        {
            bool shown = ImpactEffects.ShowSplashes(_frame.Host?.Entities);

            if (number % 2 == 0)
            {
                BodySplash body = bodies[number / 2];
                return shown || !body.Hard ? ImpactEffects.BodySplash(body, LightAt, WaterUnder, random) : null;
            }

            SceneEffectDispatch splash = sent!.All[number / 2];
            bool ripple = ImpactEffects.IsRipple(sent.Names.Name(splash.Name));
            return shown || ripple ? ImpactEffects.SentSplash(splash, ripple, LightAt, WaterUnder, random) : null;
        }

        Vector3 LightAt(Vector3 at) => EffectEntities.LightAt(lighting, at);

        // `UTIL_TraceLine` meets the brush entities too, whose water is found by asking places, as a bullet's is (`BulletWater`).
        BspTrace WaterUnder(Vector3 from, Vector3 to)
        {
            BspTrace world = level.TraceBrushOnly((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), 0f, WaterMask);

            return world.Fraction < 1f || _frame.Host?.Entities is not { } entities || BrushWater.Now(level, entities) is not { } contents
                ? world
                : BulletWater.Surface(from, to, contents);
        }
    }

    /// <summary>What the dissolving dead throw off (`C_EntityDissolve::DrawModel`, B1303).</summary>
    private readonly ImpactEffectRunner _dissolveEffects = new();

    /// <summary>How many frames of the dissolving are running, for an instrument.</summary>
    internal int RunningDissolves => _dissolveEffects.Count;

    private void StepDissolves(int tick)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Demo is not { } demo || _map is not { Level: { } level } || ClientPhysics.Of(_frame.Host)?.Dissolves is not { } dissolves ||
            (dissolves.Draws.Count == 0 && _dissolveEffects.Count == 0))
        {
            return;
        }

        IReadOnlyList<DissolveDraw> draws = dissolves.Draws;
        int first = dissolves.Dropped;
        _sparkEvents.Clear();

        for (int index = 0; index < draws.Count; index++)
        {
            _sparkEvents.Add((first + index, draws[index].Tick, SeededDraw.Of(draws[index].Entity, draws[index].Tick, salt: 7)));
        }

        // *Interpolated*: from where the view is now, for a frame that passed unseen.
        (float x, float y, float z) = _frame.Viewing.Origin;
        (float fx, float fy, float fz) = AngleVectors.Forward(_frame.Viewing.Angles.Pitch, _frame.Viewing.Angles.Yaw);
        Vector3 eye = new(x, y, z);

        _dissolveEffects.Advance(
            _sparkEvents, tick, demo.IntervalPerTick, (index, random) => DissolveEffects.Create(draws[index - first], eye, new Vector3(fx, fy, fz), random),
            WorldTrace(level), _drawEffectsAt);
    }

    /// <summary>The world trace the legacy particles collide with — `MASK_SOLID_BRUSHONLY`, terrain included.</summary>
    private static Func<Vector3, Vector3, BspTrace> WorldTrace(MapLevel level) =>
        (from, to) => level.TraceBrushOnly((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), 0f);

    private SurfaceColour ColourOf(ImpactMap loaded, BspLightSamples samples, Func<int, SurfaceThumbnail?> decode) =>
        _surfaceColour ??= new SurfaceColour(loaded.Walk(), samples, texdata =>
        {
            if (!_thumbnails.TryGetValue(texdata, out SurfaceThumbnail? thumbnail))
            {
                thumbnail = decode(texdata);

                _thumbnails[texdata] = thumbnail;
            }

            return thumbnail;
        })
        {
            StyleScale = _frame.StyleScale,
        };
}
