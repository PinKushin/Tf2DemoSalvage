using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What one frame's beams, sprite trails and ropes are built against.</summary>
/// <param name="Loaded">The loaded map, or null.</param>
/// <param name="Tick">The whole tick being shown.</param>
/// <param name="Viewing">The frame's camera.</param>
/// <param name="Drawn">The entities the frame drew.</param>
/// <param name="ViewportWidth">The viewport's width in pixels, which a rope's width is measured against.</param>
/// <param name="ViewerVisionFlags">The local player's vision filter flags, for Pyrovision's holiday lights.</param>
/// <param name="Host">
/// The client as this frame left it: its entities end the beams and ropes, its fired `ShakeRopes` and received impulses move
/// the ropes, and its rules and server ConVars decide their holiday lights. Null ends nothing, moves none and lights none.
/// </param>
public readonly record struct EffectEntityFrame(
    LoadedMap? Loaded,
    int Tick,
    FreeCamera Viewing,
    IReadOnlyList<SceneProp> Drawn,
    int ViewportWidth,
    int ViewerVisionFlags,
    DemoHost? Host = null)
{
    /// <summary>The local player while the view is through his eyes, whose sniper's dot is then the view's own (B989); null otherwise.</summary>
    public int? OwnEyes { get; init; }
}

/// <summary>What a loaded map holds that the effect entities read, as data (D214): a test supplies it by hand.</summary>
/// <param name="SpriteMaterials">The entity sprite materials by path; null when the map's assets would not load.</param>
/// <param name="Lighting">The level's lights, for a rope's colour.</param>
/// <param name="Level">The map's geometry, for a rope's collision and the sky camera.</param>
internal sealed record EffectEntityMap(
    IReadOnlyDictionary<string, EngineSprite>? SpriteMaterials,
    LevelLighting Lighting,
    MapLevel Level);

/// <summary>
/// The entities whose class draws a strip rather than a model: every <c>CBeam</c>, <c>CSpriteTrail</c> and
/// <c>C_RopeKeyframe</c> in the moment, and the holiday lights the ropes dispatch (B231, B475, B477, B478).
/// </summary>
/// <remarks>
/// **Moved out of `MainForm` whole** (D214, thin view slice 4), where it was `BuildEffectEntities` and the fifteen
/// methods only it called, with their state: the same arithmetic, the same order. The view's side is the constructor
/// and one <see cref="Build"/> a frame, called by `FrameParticles.Build` where `DrawParticles` called it.
///
/// **A presenter (D90): it decides what each strip is built against** — the frame's clock, where a handle's entity is
/// now, what a rope end hangs from. Building a strip is `EntityBeams`, `EntityTrails` and `EntityRopes`, Scene's.
/// </remarks>
public sealed class EffectEntities
{
    private readonly IPosedEntities _models;

    private readonly ILogger _renderLog;

    /// <summary>The frame being built, for the callbacks the builders are handed.</summary>
    private EffectEntityFrame _frame;

    /// <summary>What that frame's map holds.</summary>
    private EffectEntityMap? _map;

    /// <summary>The map <see cref="_map"/> was read out of.</summary>
    private LoadedMap? _mapOf;

    /// <summary>The view's own: the model set it draws with.</summary>
    /// <param name="models">The posed entities, for an attachment or a hitbox a strip ends on.</param>
    /// <param name="render">The render log.</param>
    public EffectEntities(EntityModelSet models, ILogger render)
        : this((IPosedEntities)models, render)
    {
    }

    /// <summary>Over any posed entities.</summary>
    /// <param name="models">The posed entities.</param>
    /// <param name="render">The render log.</param>
    public EffectEntities(IPosedEntities models, ILogger render)
    {
        _models = models;
        _renderLog = render;

        // **Each callback made once** (B599): a method group or a lambda over `this` is a new delegate every time it is
        // passed, and these were passed every frame.
        _absolutePose = AbsolutePose;
        _beamEnd = BeamEnd;
        _trailOrigin = TrailOrigin;
        _ropeEnd = RopeEnd;
        _ropeLight = RopeLight;
        _ropeCollide = RopeCollide;
        _ropeEndDormant = RopeEndDormantWithModel;
        _christmas = () => ChristmasActive(_frame.Host);
        _beamSees = box => _boxes.Sees(_models.WorldView!, box.Min, box.Max, box.Renderable);
        _trailPlace = box => _boxes.Place(_models.WorldView!, box.Min, box.Max, box.Renderable);
        _beamBox = BeamBox;
        _sniperLines = () => _frame.Host is { } host ? DemoMoments.ShotsOf(host)?.LinesOf(host) : null;
    }

    /// <summary>Each sniper's dot (B989).</summary>
    private readonly SniperDots _sniperDots = new();

    private readonly Func<Func<int, int, Func<Vector3, Vector3, Vector3>>?> _sniperLines;

    private readonly BoxCollation _boxes = new();

    /// <summary>How many of its boxes were put through the map's tree (<see cref="BoxCollation.Walked"/>).</summary>
    public long BoxesWalked => _boxes.Walked;

    /// <summary>The main view's place for a collated trail's box (B734).</summary>
    private readonly Func<CollatedBox, int> _trailPlace;
    private readonly Func<CollatedBox, bool> _beamSees;
    private readonly Func<int, BeamEntityBox?> _beamBox;

    /// <summary>The entity a beam end's handle names, and its render box — what <c>ComputeBounds</c> unions.</summary>
    private BeamEntityBox? BeamBox(int handle)
    {
        if (Dereference(handle, out _) is not { } prop)
        {
            return null;
        }

        (Vector3 min, Vector3 max) = _models.RenderBoundsWorldspace(prop);
        return new BeamEntityBox(prop.EntityIndex, min, max);
    }

    private readonly Func<bool> _christmas;

    private readonly Func<SceneProp, ScenePose> _absolutePose;
    private readonly BeamEntityPosition _beamEnd;
    private readonly Func<SceneProp, Vector3?> _trailOrigin;
    private readonly RopeEndPointResolver _ropeEnd;
    private readonly Func<Vector3, Vector3> _ropeLight;
    private readonly RopeCollision _ropeCollide;
    private readonly Func<int, bool> _ropeEndDormant;

    /// <summary>The frame's batches, ropes first, reused: the caller copies them before the next frame.</summary>
    private readonly List<ParticleBatch> _built = [];

    /// <summary>The frame's strips, ropes first.</summary>
    /// <param name="frame">What this frame is built against.</param>
    /// <param name="forward">The camera's forward axis.</param>
    /// <param name="right">Its right axis.</param>
    /// <param name="up">Its up axis.</param>
    /// <param name="sees">The halo occlusion gate the entity sprites use.</param>
    /// <returns>The batches; empty when the moment holds none.</returns>
    public IReadOnlyList<ParticleBatch> Build(
        in EffectEntityFrame frame, Vector3 forward, Vector3 right, Vector3 up, Func<GlowQuery, float> sees)
    {
        if (!ReferenceEquals(frame.Loaded, _mapOf))
        {
            _mapOf = frame.Loaded;
            _map = frame.Loaded is { } loaded
                ? new EffectEntityMap(loaded.Assets?.SpriteMaterials, loaded.Lighting, loaded.Level)
                : null;
        }

        return BuildOver(frame, _map, forward, right, up, sees);
    }

    /// <summary>The same, over what the frame's map holds as data (D214).</summary>
    /// <param name="frame">What this frame is built against; its map is not read here.</param>
    /// <param name="map">What the map holds, or null for none.</param>
    /// <param name="forward">The camera's forward axis.</param>
    /// <param name="right">Its right axis.</param>
    /// <param name="up">Its up axis.</param>
    /// <param name="sees">The halo occlusion gate.</param>
    /// <returns>The batches.</returns>
    internal IReadOnlyList<ParticleBatch> BuildOver(
        in EffectEntityFrame frame, EffectEntityMap? map, Vector3 forward, Vector3 right, Vector3 up, Func<GlowQuery, float> sees)
    {
        if (_taken)
        {
            _frame = frame;
        }
        else
        {
            Take(frame);
        }

        _taken = false;
        _map = map;
        _partAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

        return BuildEffectEntities(frame.Viewing, forward, right, up, sees);
    }

    /// <summary>
    /// Takes the frame before the sprite pass asks <see cref="SpritePlace"/>, which runs ahead of this frame's strips.
    /// </summary>
    /// <param name="frame">What this frame is built against.</param>
    /// <remarks>The strips' build that follows uses this index rather than building it again.</remarks>
    internal void Take(in EffectEntityFrame frame)
    {
        _frame = frame;
        IndexDrawn();
        _taken = true;
    }

    /// <summary>Whether <see cref="Take"/> indexed the frame the next build is for.</summary>
    private bool _taken;

    /// <summary>Indexes the frame's drawn props by entity, for the handles this pass dereferences.</summary>
    private void IndexDrawn()
    {
        _drawnByEntity.Clear();

        for (int p = 0; p < _frame.Drawn.Count; p++)
        {
            _drawnByEntity[_frame.Drawn[p].EntityIndex] = _frame.Drawn[p];
        }
    }

    /// <summary>The `camera particles/build/entities` sub-parts for the rate line, set only while measuring; else null.</summary>
    internal FrameParts? Parts { get; set; }

    private long _partAt;

    /// <summary>Times one sub-part; the name is built only while measuring, so an unmeasured frame allocates nothing.</summary>
    private void Lap(string name)
    {
        if (Parts is not null)
        {
            _partAt = FrameParts.Lap(Parts, "camera particles/build/entities/" + name, _partAt);
        }
    }

    /// <summary>
    /// The entities whose class overrides <c>DrawModel</c> with a strip rather than a model — <c>CBeam</c> — as batches.
    /// </summary>
    /// <param name="viewing">The camera.</param>
    /// <param name="forward">Its forward axis.</param>
    /// <param name="right">Its right axis.</param>
    /// <param name="up">Its up axis.</param>
    /// <param name="sees">The halo occlusion gate the entity sprites use.</param>
    /// <returns>The batches; empty when the moment holds none.</returns>
    /// <remarks>
    /// **The clock is the demo's, and a frame that does not advance it has a frame time of zero** — which is what
    /// <c>gpGlobals-&gt;frametime</c> is while a demo is paused, and what makes <c>UpdateBeam</c> re-seed its noise so a
    /// paused frame repeats itself. A step backwards is a seek, not negative time, and counts as zero too.
    /// </remarks>
    private List<ParticleBatch> BuildEffectEntities(
        FreeCamera viewing, Vector3 forward, Vector3 right, Vector3 up, Func<GlowQuery, float> sees)
    {
        double interval = _frame.Host?.IntervalPerTick ?? (1d / 66d);
        ClientClock clock = _frame.Host?.Table?.Clock ?? ClientClock.None;
        double tick = _frame.Tick;

        // `gpGlobals->curtime` and `frametime` on the client's clocks, which a server pause holds (B880 review 14, item 1):
        // curtime is moved by a slam too, the frame time — the run time's step — is not (item 5).
        double clientTick = clock.ClientTickAt(tick);
        float seconds = (float)(clock.CurTickAt(tick) * interval);
        float elapsed = (float)Math.Max(0d, (clientTick - _effectEntitiesClientTick) * interval);
        int previousTick = (int)_effectEntitiesTick;

        _effectEntitiesTick = tick;
        _effectEntitiesClientTick = clientTick;

        BeamView view = new(new Vector3(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z), forward, right, up);

        _effectViewOrigin = view.Origin;
        Lap("index");

        IReadOnlyDictionary<string, EngineSprite> spriteMaterials = _map?.SpriteMaterials ?? NoEngineSprites;

        // **Every `ClientThink` before any view draws** (B711): the trails sample and the ropes simulate once a frame.
        _trails.Think(_frame.Drawn, _trailOrigin, seconds);

        // Before the think, as the client reads them with the packet (B478): each rope's impulse and each ShakeRopes.
        if (elapsed > 0f)
        {
            KickRopes(previousTick + 1, (int)tick);
        }

        int? holidayStyle = RopeHolidayStyle();

        // `CHolidayLightManager::Update`: the lights the last frame dispatched are made or moved now.
        _ropeLights.Update(seconds, holidayStyle ?? 0);
        Lap("kick");

        RopeView ropeView = new(view.Origin, forward, Math.Max(1, _frame.ViewportWidth));

        _ropes.Think(_frame.Drawn, ropeView, _ropeEnd, _ropeLight, _ropeCollide, elapsed, _frame.Host?.Entities?.Windspeed() ?? Vector3.Zero);
        _sniperDots.Place(_frame.Host, _sniperLines, _frame.OwnEyes);
        Lap("think");

        // **The monitor's water views and its strips, then the 3D sky's, then each water view's, then the main view's** (B711):
        // the monitors draw before the scene (`viewrender.cpp:2074-2081`), each camera's water views before its world view
        // (`CAboveWaterView::Draw`, `:5907-5949`), and the sky view first of the scene (`:4869-5030`), each over its own
        // collation and from its own camera, and every beam draw takes its noise from `beamRandom`.
        BuildMonitorViews(sees, seconds, elapsed, holidayStyle);
        BuildSkyView(sees, seconds, elapsed, holidayStyle);
        BuildWaterViews(sees, seconds, elapsed, holidayStyle, MonitorWaterViews, WaterViewCount);

        // The main view's own collation, read from the models that collated them: no caller can forget to pass it.
        bool collated = _models.WorldView is not null;

        IReadOnlyList<ParticleBatch> beams = _beams.Build(
            _frame.Drawn,
            view,
            spriteMaterials,
            _absolutePose,
            _beamEnd,
            sees,
            seconds,
            elapsed,
            collated ? _beamSees : null,
            _beamBox,
            placeOf: collated ? _trailPlace : null);
        Lap("beams");

        // Each trail a translucent renderable in the main view's walk (B734).
        IReadOnlyList<ParticleBatch> trails = _trails.Draw(
            view.Origin, spriteMaterials, seconds, collated ? _beamSees : null, placeOf: collated ? _trailPlace : null);
        IReadOnlyList<ParticleBatch> dots = _sniperDots.Draw(
            view, spriteMaterials, collated ? _beamSees : null, placeOf: collated ? _trailPlace : null);
        Lap("trails");

        IReadOnlyList<ParticleBatch> ropes = _ropes.Draw(
            ropeView, spriteMaterials, _ropeEndDormant, holidayStyle, collated ? _beamSees : null);
        Lap("ropes");

        QueueHolidayLights();

        IReadOnlyList<ParticleBatch> holidayLights =
            _ropeLights.Batches(spriteMaterials, forward, right, up, collated ? _beamSees : null);
        Lap("lights");

        // The values the builders USED, carried rather than recounted (B243), so "none here" and "every one
        // refused" read differently in the log.
        if (_renderLog.IsEnabled(LogLevel.Debug) &&
            (_beams.Drawn + _beams.Skipped + _beams.Culled + _trails.Drawn + _trails.Skipped + _trails.Culled +
                _ropes.Drawn + _ropes.Skipped + _ropes.Culled > 0))
        {
            // The main view's counts: its draw is the last, so a water view's are not what is read.
            _renderLog.LogDebug(
                "{Message}",
                $"beams: {_beams.Drawn} drawn in {beams.Count} batches, {_beams.Skipped} skipped, {_beams.Culled} culled; " +
                $"trails: {_trails.Drawn} drawn in {trails.Count} batches, {_trails.Skipped} skipped, {_trails.Culled} culled; " +
                $"ropes: {_ropes.Drawn} drawn in {ropes.Count} batches, {_ropes.Skipped} skipped, {_ropes.Culled} culled");
        }

        // Ropes first: the rope manager draws its cache with the opaque renderables, before anything translucent.
        _built.Clear();
        _built.AddRange(ropes);
        _built.AddRange(beams);
        _built.AddRange(trails);
        _built.AddRange(dots);
        _built.AddRange(holidayLights);
        Lap("end");

        return _built;
    }

    /// <summary>
    /// A view's glow gate by its glow identity (<see cref="RenderableView.ViewId"/>, <see cref="RenderableViews.SkyGlowView"/>),
    /// which its beam halos ask (B711); null asks the main view's gate, as a caller with no per-view queries must.
    /// </summary>
    public Func<int, Func<GlowQuery, float>>? ViewGlows { get; set; }

    /// <summary>
    /// Told when a sub-view's strips are built, in draw order, so that view's glows are issued before the next view asks
    /// (B716, <see cref="GlowViewStep"/>); null for a caller with no per-view queries.
    /// </summary>
    internal Action<GlowViewStep>? ViewBuilt { get; set; }

    /// <summary>Each water view's strips from the last build, in the water views' draw order (B711).</summary>
    public IReadOnlyList<IReadOnlyList<ParticleBatch>> WaterBuilt => _waterBuilt;

    private readonly List<IReadOnlyList<ParticleBatch>> _waterBuilt = [];

    /// <summary>Per water view, the cull its strips pass: made once per view index, so a frame allocates none (B599).</summary>
    private readonly List<Func<CollatedBox, bool>> _waterSees = [];

    /// <summary>Per water view, its place for a trail it collates (B734), made once per place.</summary>
    private readonly List<Func<CollatedBox, int>> _waterPlace = [];

    /// <summary>Each water view's ropes, beams and trails joined, reused.</summary>
    private readonly List<List<ParticleBatch>> _waterJoined = [];

    /// <summary>
    /// Each water view's ropes, beams and trails: the ones it collates, drawn from its own camera into its own slot (B711).
    /// </summary>
    /// <remarks>
    /// Ropes first, as the rope cache draws at the end of the view's opaque renderables (`viewrender.cpp:4270`); then the
    /// beams and trails. A beam halo asks the view's own query (<see cref="ViewGlows"/>). Each monitor's own water views come
    /// first in the list, in the monitors' order, and are built before its world (<see cref="MonitorRenderableView.WaterViews"/>),
    /// so each call builds one camera's run: a monitor's, then the main view's.
    /// </remarks>
    private void BuildWaterViews(Func<GlowQuery, float> sees, float seconds, float elapsed, int? holidayStyle, int from, int to)
    {
        if (_models.WorldView is not { } world || world.Views.Water is not { Count: > 0 } water)
        {
            return;
        }

        IReadOnlyDictionary<string, EngineSprite> sprites = _map?.SpriteMaterials ?? NoEngineSprites;

        for (int at = Math.Max(from, 0); at < Math.Min(to, water.Count); at++)
        {
            while (_waterSees.Count <= at)
            {
                int index = _waterSees.Count;

                _waterSees.Add(box =>
                    _models.WorldView is { } views && _boxes.SeesInWater(views, index, box.Min, box.Max, box.Renderable));
                _waterPlace.Add(box =>
                    _models.WorldView is { } views ? _boxes.PlaceInWater(views, index, box.Min, box.Max, box.Renderable) : 0);
            }

            while (_waterJoined.Count <= at)
            {
                _waterJoined.Add([]);
            }

            RenderableView own = water[at];

            _waterBuilt.Add(DrawViewStrips(
                _waterJoined[at],
                new BeamView(
                    new Vector3(own.Origin.X, own.Origin.Y, own.Origin.Z),
                    new Vector3(own.Forward.X, own.Forward.Y, own.Forward.Z),
                    new Vector3(own.Right.X, own.Right.Y, own.Right.Z),
                    new Vector3(own.Up.X, own.Up.Y, own.Up.Z)),
                _waterSees[at],
                ViewGlows?.Invoke(own.ViewId) ?? sees,
                at + WaterSlots,
                (seconds, elapsed, holidayStyle, sprites),
                _waterPlace[at]));
            ViewBuilt?.Invoke(new GlowViewStep(GlowViewKind.Water, at));
        }

        Lap("water");
    }

    /// <summary>The slot the 3D skybox view's strips are built into.</summary>
    private const int SkySlot = 1;

    /// <summary>The first water view's slot; the monitors' follow the water views'.</summary>
    private const int WaterSlots = SkySlot + 1;

    /// <summary>How many water views the scene collated this frame.</summary>
    private int WaterViewCount => _models.WorldView?.Views.Water?.Count ?? 0;

    /// <summary>How many of them, from the first, are the monitors' own.</summary>
    private int MonitorWaterViews => _models.WorldView?.Views.MonitorWaterViews ?? 0;

    /// <summary>Each monitor view's strips from the last build, in the monitors' order (B711, B715); empty with none.</summary>
    public IReadOnlyList<IReadOnlyList<ParticleBatch>> MonitorsBuilt => _monitorsBuilt;

    private readonly List<IReadOnlyList<ParticleBatch>> _monitorsBuilt = [];

    private readonly List<List<ParticleBatch>> _monitorJoined = [];

    /// <summary>Per monitor view, the cull its strips pass: made once per place, so a frame allocates none (B599).</summary>
    private readonly List<Func<CollatedBox, bool>> _monitorSees = [];

    /// <summary>Per monitor view, its place for a trail it collates (B734), made once per place.</summary>
    private readonly List<Func<CollatedBox, int>> _monitorPlace = [];

    /// <summary>
    /// Each monitor view's ropes, beams and trails, its own water views' first (B711, B715): <c>DrawMonitors</c> runs every
    /// camera before the main view (`viewrender.cpp:2074-2081`, `:3274-3290`), and each camera's <c>DrawWorldAndEntities</c>
    /// draws its water views before its world view, which collates and draws its own from the point camera.
    /// </summary>
    private void BuildMonitorViews(Func<GlowQuery, float> sees, float seconds, float elapsed, int? holidayStyle)
    {
        _waterBuilt.Clear();
        _monitorsBuilt.Clear();

        if (_models.WorldView is not { Views.Monitors: { } monitors })
        {
            return;
        }

        int water = 0;

        for (int at = 0; at < monitors.Count; at++)
        {
            BuildWaterViews(sees, seconds, elapsed, holidayStyle, water, water + monitors[at].WaterViews);
            water += monitors[at].WaterViews;

            while (_monitorSees.Count <= at)
            {
                int index = _monitorSees.Count;

                _monitorSees.Add(box => _models.WorldView is { } views && _boxes.SeesInMonitor(views, index, box.Min, box.Max, box.Renderable));
                _monitorPlace.Add(box => _models.WorldView is { } views ? _boxes.PlaceInMonitor(views, index, box.Min, box.Max, box.Renderable) : 0);
                _monitorJoined.Add([]);
            }

            FreeCamera? camera = monitors[at].World.Camera;

            if (camera is null)
            {
                _monitorsBuilt.Add([]);
                ViewBuilt?.Invoke(new GlowViewStep(GlowViewKind.Monitor, at));
                continue;
            }

            ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = camera.Basis();

            _monitorsBuilt.Add(DrawViewStrips(
                _monitorJoined[at],
                new BeamView(
                    new Vector3(camera.Origin.X, camera.Origin.Y, camera.Origin.Z),
                    new Vector3(forward.X, forward.Y, forward.Z),
                    new Vector3(right.X, right.Y, right.Z),
                    new Vector3(up.X, up.Y, up.Z)),
                _monitorSees[at],
                ViewGlows?.Invoke(RenderableViews.MonitorGlowView) ?? sees,
                WaterSlots + WaterViewCount + at,
                (seconds, elapsed, holidayStyle, _map?.SpriteMaterials ?? NoEngineSprites),
                _monitorPlace[at]));
            ViewBuilt?.Invoke(new GlowViewStep(GlowViewKind.Monitor, at));
        }

        Lap("monitor");
    }

    /// <summary>The 3D skybox view's strips from the last build (B711); empty with no sky view.</summary>
    public IReadOnlyList<ParticleBatch> SkyBuilt { get; private set; } = [];

    private readonly List<ParticleBatch> _skyJoined = [];

    private Func<CollatedBox, bool>? _skySeesMade;

    /// <summary>The sky view's cull, made once.</summary>
    private Func<CollatedBox, bool> SkySees =>
        _skySeesMade ??= box => _models.WorldView is { } views && _boxes.SeesInSky(views, box.Min, box.Max, box.Renderable);

    private Func<CollatedBox, int>? _skyPlaceMade;

    /// <summary>The sky view's place for a trail it collates (B734), made once.</summary>
    private Func<CollatedBox, int> SkyPlace =>
        _skyPlaceMade ??= box => _models.WorldView is { } views ? _boxes.PlaceInSky(views, box.Min, box.Max, box.Renderable) : 0;

    /// <summary>
    /// The 3D skybox view's ropes, beams and trails (B711): <c>CSkyboxView::DrawInternal</c> collates and draws its own
    /// renderables from the sky camera, first in the frame (`viewrender.cpp:4869-5030`).
    /// </summary>
    private void BuildSkyView(Func<GlowQuery, float> sees, float seconds, float elapsed, int? holidayStyle)
    {
        SkyBuilt = [];

        if (_models.WorldView is not { Views.SkyCamera: { } sky })
        {
            return;
        }

        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = sky.Basis();

        SkyBuilt = DrawViewStrips(
            _skyJoined,
            new BeamView(
                new Vector3(sky.Origin.X, sky.Origin.Y, sky.Origin.Z),
                new Vector3(forward.X, forward.Y, forward.Z),
                new Vector3(right.X, right.Y, right.Z),
                new Vector3(up.X, up.Y, up.Z)),
            SkySees,
            ViewGlows?.Invoke(RenderableViews.SkyGlowView) ?? sees,
            SkySlot,
            (seconds, elapsed, holidayStyle, _map?.SpriteMaterials ?? NoEngineSprites),
            SkyPlace);
        ViewBuilt?.Invoke(new GlowViewStep(GlowViewKind.Sky, 0));

        Lap("sky");
    }

    /// <summary>
    /// One view's ropes, beams and trails, the ones it collates, from its own camera into its own slot (B711): ropes first,
    /// as the rope cache draws at the end of the view's opaque renderables (`viewrender.cpp:4270`), then the beams, whose
    /// halos ask the view's own query, and the trails.
    /// </summary>
    private List<ParticleBatch> DrawViewStrips(
        List<ParticleBatch> joined,
        in BeamView view,
        Func<CollatedBox, bool> cull,
        Func<GlowQuery, float> glow,
        int slot,
        (float Seconds, float Elapsed, int? HolidayStyle, IReadOnlyDictionary<string, EngineSprite> Sprites) frame,
        Func<CollatedBox, int> place)
    {
        joined.Clear();
        joined.AddRange(_ropes.Draw(
            new RopeView(view.Origin, view.Forward, Math.Max(1, _frame.ViewportWidth)),
            frame.Sprites,
            _ropeEndDormant,
            frame.HolidayStyle,
            cull,
            slot));
        joined.AddRange(_beams.Build(
            _frame.Drawn,
            view,
            frame.Sprites,
            _absolutePose,
            _beamEnd,
            glow,
            frame.Seconds,
            frame.Elapsed,
            cull,
            _beamBox,
            slot,
            place));
        // Each trail a translucent renderable in this view's own walk (B734).
        joined.AddRange(_trails.Draw(view.Origin, frame.Sprites, frame.Seconds, cull, slot, place));
        joined.AddRange(_sniperDots.Draw(view, frame.Sprites, cull, slot, place));

        // The holiday lights, temp-entity sprites collated by this view as points at their origins.
        joined.AddRange(_ropeLights.Batches(frame.Sprites, view.Forward, view.Right, view.Up, cull, slot));

        return joined;
    }

    /// <summary>
    /// The rope events of the ticks played since the last frame (B478): <c>C_RopeKeyframe::ReceiveMessage</c>'s impulses and
    /// <c>ShakeRopesCallback</c>'s shakes, in arrival order within each kind.
    /// </summary>
    private void KickRopes(int fromTick, int toTick)
    {
        if (toTick < fromTick)
        {
            return;
        }

        TickWindow.Between(_frame.Host?.RopeImpulses.All ?? [], static impulse => impulse.Tick, fromTick, toTick, _ropeImpulsesNow);

        foreach ((int _, SceneRopeImpulse impulse) in _ropeImpulsesNow)
        {
            _ropes.Impulse(impulse.EntityIndex, new Vector3(impulse.Impulse.X, impulse.Impulse.Y, impulse.Impulse.Z));
        }

        if (_frame.Host?.Effects.Dispatches is not { } dispatches)
        {
            return;
        }

        TickWindow.Between(dispatches.All, static dispatch => dispatch.Tick, fromTick, toTick, _ropeShakesNow);

        foreach ((int _, SceneEffectDispatch shake) in _ropeShakesNow)
        {
            if (string.Equals(dispatches.Names.Name(shake.Name), "ShakeRopes", StringComparison.Ordinal))
            {
                _ropes.Shake(new Vector3(shake.Origin.X, shake.Origin.Y, shake.Origin.Z), shake.Radius, shake.Magnitude);
            }
        }
    }

    /// <summary>
    /// <c>CRopeManager::IsHolidayLightMode</c>'s answer this tick, as a style or null (B478): the game rules' gates, Christmas
    /// on the watcher's calendar, and the local player's Pyrovision.
    /// </summary>
    private int? RopeHolidayStyle()
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_frame.Host?.Frame is not { Rules: { } rules })
        {
            return null;
        }

        // The Christmas question is asked lazily, through one delegate made once rather than a closure per frame (B599).
        return _ropeHolidayMode.Style(
            rules.Present,
            rules.PowerupMode,
            rules.RopesHolidayLightsAllowed,
            _christmas,
            (_frame.ViewerVisionFlags & PyroVisionFlag) == PyroVisionFlag);
    }

    /// <summary>
    /// `TF_IsHolidayActive( kHoliday_Christmas )` (tf_gamerules.cpp:1030-1060) as a host stands: its rules and every
    /// `net_SetConVar` it has read (B848), or the watcher's calendar.
    /// </summary>
    /// <param name="host">The drawn host, or null.</param>
    /// <returns>Whether Christmas is active; false with no host.</returns>
    internal static bool ChristmasActive(DemoHost? host) =>
        host is not null &&
        TfHolidays.IsChristmasActive(host.ConVars.Value, host.Frame?.Rules.MapHolidayType ?? 0, TfHolidays.WatcherClock);

    /// <summary>The local player's `GetAbsOrigin()`. Null with no host or no local player.</summary>
    /// <param name="host">The client.</param>
    /// <returns>The origin, or null.</returns>
    internal static Vector3? LocalPlayerOrigin(DemoHost? host) =>
        host?.LocalPlayer is { } local && host.Entities?.Get(local)?.AbsOrigin is { } at ? new Vector3(at.X, at.Y, at.Z) : null;

    /// <summary>
    /// <c>CHolidayLightManager::AddHolidayLight</c> for each light the build just dispatched, against the local player's
    /// origin and the map's <c>sky_camera</c> — the origin <c>m_skybox3d</c> carries.
    /// </summary>
    private void QueueHolidayLights()
    {
        if (!ReferenceEquals(_ropeLightsLevel, _frame.Loaded))
        {
            // `LevelShutdownPreEntity` and the temp entities' level shutdown.
            _ropeLights.Clear();
            _ropeLightsLevel = _frame.Loaded;
        }

        if (_ropes.HolidayLights.Count == 0)
        {
            return;
        }

        Vector3? player = LocalPlayerOrigin(_frame.Host);

        (float X, float Y, float Z) sky = _map?.Level is { } level
            ? BspEntities.SkyCamera(level.Entities)?.Origin ?? default
            : default;

        foreach (RopeHolidayDispatch dispatch in _ropes.HolidayLights)
        {
            _ropeLights.Add(dispatch, player, new Vector3(sky.X, sky.Y, sky.Z));
        }
    }

    /// <summary>
    /// Whether a rope end's <c>EHANDLE</c> names an entity that is dormant and has a model index — <c>DrawModel</c>'s two
    /// tests of each end (`c_rope.cpp:1462-1467`).
    /// </summary>
    internal bool RopeEndDormantWithModel(int handle) => _frame.Host?.Named(handle) is { IsDormant: true, ModelPath.Length: > 0 };

    /// <summary><c>TF_VISION_FILTER_PYRO</c> (`shareddefs.h:977`).</summary>
    private const int PyroVisionFlag = 1;

    /// <summary>The impulses of the ticks played since the last frame.</summary>
    private readonly List<(int Index, SceneRopeImpulse Impulse)> _ropeImpulsesNow = [];

    /// <summary>The effect dispatches of those ticks, of which the ShakeRopes are taken.</summary>
    private readonly List<(int Index, SceneEffectDispatch Dispatch)> _ropeShakesNow = [];

    /// <summary><c>s_RopeManager</c>'s holiday state, which lives as long as the client.</summary>
    private readonly RopeHolidayMode _ropeHolidayMode = new();

    /// <summary>The <c>TF_HolidayLight</c> temp entities.</summary>
    private readonly RopeHolidayLights _ropeLights = new();

    /// <summary>The level the lights belong to.</summary>
    private LoadedMap? _ropeLightsLevel;

    /// <summary>
    /// <c>CalculateEndPointAttachment</c> (`c_rope.cpp:1923-1967`): with <c>ROPE_PLAYER_WPN_ATTACH</c> a player's weapon's
    /// <c>buff_attach</c>; else an attachment above zero; else the entity's <c>WorldSpaceCenter</c> — a rope keyframe's
    /// origin, a player's hull centre, anything else's origin.
    /// </summary>
    /// <remarks>
    /// **One answer is approximate, and the corpus does not reach it**: the angles are the entity's own even for an
    /// attachment, which only a direction lock reads. Every corpus rope ends on another rope keyframe.
    /// </remarks>
    internal RopeEndPoint? RopeEnd(int handle, int attachment, bool playerWeapon)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        SceneProp? prop = Dereference(handle, out ClientEntity? named);

        if (named is null)
        {
            return null;
        }

        // Drawn or not, a player or not: an end's handle is followed all the same, and a rope's last keyframe is never drawn (`:1475-1484`; B1104).
        ScenePose placed = prop is null ? Held(named) : AbsolutePose(prop);
        Vector3 forward = AngleForward(placed.Pitch, placed.Yaw);
        bool player = named.IsPlayer;

        if (playerWeapon && player)
        {
            return _drawnByEntity.Values.FirstOrDefault(weapon => weapon.OwnedBy == named.Index && weapon.WeaponState == 2)
                    is { } weapon && _models.AttachmentPosition(weapon.EntityIndex, "buff_attach") is { } buff
                ? new RopeEndPoint(new Vector3(buff.X, buff.Y, buff.Z), forward)
                : null;
        }

        if (attachment > 0 && _models.AttachmentPositionOnDemand(named.Index, attachment) is { } at)
        {
            return new RopeEndPoint(new Vector3(at.X, at.Y, at.Z), forward);
        }

        // `WorldSpaceCenter()`: a rope keyframe's override is its origin (`c_rope.cpp:1486-1489`); anything else's is its
        // collision box's centre (`collisionproperty.h:391-396`, B478).
        if (player)
        {
            return new RopeEndPoint(new Vector3(placed.X, placed.Y, placed.Z + PlayerHull.CenterHeight(named.Flags)), forward);
        }

        return new RopeEndPoint(
            string.Equals(named.ClassName, RopeImpulseFeed.RopeClassName, StringComparison.Ordinal)
                ? new Vector3(placed.X, placed.Y, placed.Z)
                : WorldSpaceCenter.Of(placed, named.Collision),
            forward);
    }

    /// <summary>The forward of a pitch and yaw, in degrees — <c>AngleVectors</c>' first output.</summary>
    private static Vector3 AngleForward(float pitch, float yaw)
    {
        (float sinPitch, float cosPitch) = MathF.SinCos(float.DegreesToRadians(pitch));
        (float sinYaw, float cosYaw) = MathF.SinCos(float.DegreesToRadians(yaw));

        return new Vector3(cosPitch * cosYaw, cosPitch * sinYaw, -sinPitch);
    }

    /// <summary>
    /// <c>engine-&gt;ComputeLighting( pos, NULL, true, … )</c> with <c>rope_averagelight</c> 1: the six faces of the light
    /// cube averaged, each channel clamped to one.
    /// </summary>
    internal Vector3 RopeLight(Vector3 at)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_map?.Lighting is not { } lighting)
        {
            return Vector3.One;
        }

        return LightAt(lighting, at);
    }

    /// <summary>`engine-&gt;ComputeLighting( at, NULL, true, … )` with the cube's faces averaged — `GetLightForPoint` too (B984).</summary>
    /// <param name="lighting">The map's light.</param>
    /// <param name="at">Where.</param>
    /// <returns>The light, 0..1 a channel.</returns>
    internal static Vector3 LightAt(LevelLighting lighting, Vector3 at) => Vector3.Min(UnclampedLightAt(lighting, at), Vector3.One);

    /// <summary>`GetLightForPoint( at, false )`: the same, as bright as it is.</summary>
    /// <param name="lighting">The map's light.</param>
    /// <param name="at">Where.</param>
    /// <returns>The light.</returns>
    internal static Vector3 UnclampedLightAt(LevelLighting lighting, Vector3 at)
    {
        AmbientCube cube = lighting.ComputeLighting(at.X, at.Y, at.Z);
        Vector3 sum = Face(cube.PositiveX) + Face(cube.NegativeX) + Face(cube.PositiveY) +
            Face(cube.NegativeY) + Face(cube.PositiveZ) + Face(cube.NegativeZ);

        return sum / 6f;

        static Vector3 Face((float Red, float Green, float Blue) face) => new(face.Red, face.Green, face.Blue);
    }

    /// <summary>A rope node's ±2 hull sweep, world brushes only — <c>MASK_SOLID_BRUSHONLY</c>.</summary>
    internal RopeHit RopeCollide(Vector3 from, Vector3 to)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_map?.Level is not { } level)
        {
            return new RopeHit(1f, Vector3.Zero, 0f, false);
        }

        BspTrace trace = level.TraceBrushOnly((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), 2f);

        return new RopeHit(
            trace.Fraction,
            new Vector3(trace.Normal.X, trace.Normal.Y, trace.Normal.Z),
            trace.Distance,
            trace.AllSolid || trace.StartSolid);
    }

    /// <summary>
    /// <c>CSpriteTrail::GetRenderOrigin</c> (`SpriteTrail.cpp:537-553`): the attached entity's attachment — or, for an
    /// attachment that does not exist, that entity's origin, as <c>C_BaseAnimating::GetAttachment</c> answers
    /// (`c_baseanimating.cpp:2129-2134`) — and the trail's own place when it is attached to nothing.
    /// </summary>
    /// <returns>
    /// The head, or null when its move parent is no longer held, which stops it where it was: `UnlinkFromHierarchy` leaves a
    /// child's absolute origin as it stood (`c_baseentity.cpp:2460-2488`). Measured on z1800: 34 of its 41 trails outlive their
    /// projectile's track while still naming it (`trails` probe). **Whether the entity named is drawn is not asked** (B1254). A
    /// handle that names nothing any more leaves the trail's own origin, as <c>if ( ent )</c> does (`SpriteTrail.cpp:540-550`): where
    /// it last stood, since `SetAttachment` had it follow that entity (`Sprite.h:142-150`) and its offset from it is no place.
    /// </returns>
    internal Vector3? TrailOrigin(SceneProp prop)
    {
        const int InvalidHandle = (1 << 21) - 1;

        if (prop.Pose.SpriteTrail is { AttachedTo: not InvalidHandle } trail)
        {
            Vector3? head = AttachedPlace(trail.AttachedTo, trail.Attachment);

            if (head is not null || prop.AttachedTo is null)
            {
                return head;
            }
        }

        return _models.PlaceOf(prop) is { } own ? new Vector3(own.X, own.Y, own.Z) : null;
    }

    /// <summary>
    /// <c>CSprite::GetRenderOrigin</c> for an attached entity sprite (`Sprite.cpp:817-833`): the attached entity's
    /// attachment, or its origin when it has none (`c_baseanimating.cpp:2129-2134`); null when the handle names no entity,
    /// which leaves the sprite at its own origin as <c>if ( m_hAttachedToEntity )</c> does.
    /// </summary>
    /// <param name="prop">The sprite.</param>
    /// <returns>Where it is drawn, or null for its own origin.</returns>
    /// <remarks>
    /// **An entity the client holds but does not draw** answers where it stands, as a dormant one does. **Never on a viewmodel:**
    /// TF2's server attaches a <c>CSprite</c> only in <c>CSpriteTrail</c>'s
    /// <c>CreateTrail</c> and <c>CGibShooter::InitPointGib</c> (`effects.cpp:508-515`, read from published source by
    /// <c>SetAttachment</c>'s callers), to a projectile and a gib, so <see cref="SpritePlace.OnViewModel"/> is false.
    /// </remarks>
    internal SpritePlace? SpritePlace(SceneProp prop)
    {
        if (prop.Pose.Sprite is not { } sprite || sprite.AttachedTo == SceneSprite.NotAttached)
        {
            return null;
        }

        return AttachedPlace(sprite.AttachedTo, sprite.Attachment) is { } at ? new SpritePlace(at, OnViewModel: false) : null;
    }

    /// <summary>
    /// `ent->GetAttachment( n, … )` for the entity a handle names, drawn or not: the attachment, or the entity's own origin where it
    /// has none (`c_baseanimating.cpp:2129-2134`, `c_baseentity.cpp:1916-1921`); null for a handle that names nothing now.
    /// </summary>
    private Vector3? AttachedPlace(int handle, int attachment)
    {
        SceneProp? drawn = Dereference(handle, out ClientEntity? named);

        if (named is null)
        {
            return null;
        }

        if (_models.AttachmentPositionOnDemand(named.Index, attachment) is { } at)
        {
            return new Vector3(at.X, at.Y, at.Z);
        }

        ScenePose entity = drawn is null ? Held(named) : AbsolutePose(drawn);

        return new Vector3(entity.X, entity.Y, entity.Z);
    }

    /// <summary>
    /// The drawn prop an <c>EHANDLE</c> names this tick, or null — <c>CBaseHandle::Get</c>, whose serial must match the
    /// slot's occupant now (B231).
    /// </summary>
    private SceneProp? Dereference(int handle, out ClientEntity? named)
    {
        named = _frame.Host?.Named(handle);
        return named is not null && _drawnByEntity.TryGetValue(named.Index, out SceneProp? prop) ? prop : null;
    }

    /// <summary>Where an entity stands that is not drawn: its `GetAbsOrigin()` and `GetAbsAngles()`.</summary>
    private ScenePose Held(ClientEntity named)
    {
        (float x, float y, float z) = HeldPlace.OriginOf(_models, named);
        (float pitch, float yaw, float roll) = named.AbsAngles;

        return new ScenePose { X = x, Y = y, Z = z, Pitch = pitch, Yaw = yaw, Roll = roll };
    }

    /// <summary>A drawn prop's place in the world, through its move parents, drawn or not — <c>GetAbsOrigin()</c>.</summary>
    /// <remarks>
    /// The scene lacks a parent that is a player it does not draw; the client has him, and where the prop hangs from him. A prop
    /// whose parent the client does not hold either has none in TF2, and its own pose is then its place (`c_baseentity.cpp:4376-4385`).
    /// </remarks>
    internal ScenePose AbsolutePose(SceneProp prop)
    {
        if (_models.PlaceOf(prop) is { } at)
        {
            return at;
        }

        if (_frame.Host?.Entities?.Get(prop.EntityIndex) is not { MoveParent: not null } held)
        {
            return prop.Pose;
        }

        ScenePose place = Held(held);

        return prop.Pose with { X = place.X, Y = place.Y, Z = place.Z, Pitch = place.Pitch, Yaw = place.Yaw, Roll = place.Roll };
    }

    /// <summary><c>ComputeBeamEntPosition</c> for one beam end, the handle dereferenced as the client does (B231).</summary>
    /// <remarks>
    /// **The serial decides, as <c>CBaseHandle::Get</c>'s does**: the slot's occupant must carry the handle's
    /// serial, or the handle names an entity that is gone and the end is "not found". Then the engine's three answers —
    /// the attachment (or the hitbox point nearest the view), a player's <c>WorldSpaceCenter</c>, anything else's render
    /// origin. **Whether it is drawn is not asked** (B1213): a turning <c>point_spotlight</c>'s beam ends at a
    /// <c>C_SpotlightEnd</c>, which has no model and never draws (`c_spotlight_end.cpp:70-73`).
    /// </remarks>
    internal Vector3? BeamEnd(int handle, int attachment, bool hitboxes)
    {
        SceneProp? prop = Dereference(handle, out ClientEntity? named);

        if (named is null)
        {
            return null;
        }

        if (!hitboxes)
        {
            if (_models.AttachmentPositionOnDemand(named.Index, attachment) is { } at)
            {
                return new Vector3(at.X, at.Y, at.Z);
            }
        }
        else if (_models.HitboxPointNearest(named.Index, attachment, _effectViewOrigin) is { } nearest)
        {
            return nearest;
        }

        ScenePose placed = prop is null ? Held(named) : AbsolutePose(prop);

        // "Player origins are at their feet": a player answers the middle of its hull.
        return named.IsPlayer
            ? new Vector3(placed.X, placed.Y, placed.Z + PlayerHull.CenterHeight(named.Flags))
            : new Vector3(placed.X, placed.Y, placed.Z);
    }

    /// <summary>The demo tick the last frame's effect entities were built at, for the rope kicks since.</summary>
    private double _effectEntitiesTick;

    /// <summary>The client tick the last frame's effect entities were built at, for their frame time.</summary>
    private double _effectEntitiesClientTick;

    /// <summary>Where the camera was for the last effect-entity build — <c>MainViewOrigin()</c> for a hitbox end.</summary>
    private Vector3 _effectViewOrigin;

    /// <summary>This frame's drawn props by entity index, for what a handle names.</summary>
    private readonly Dictionary<int, SceneProp> _drawnByEntity = [];

    /// <summary>Every <c>CBeam</c> in the moment, as strips.</summary>
    private readonly EntityBeams _beams = new();

    /// <summary>Every <c>CSpriteTrail</c>, sampled frame by frame as the client samples it (B475).</summary>
    private readonly EntityTrails _trails = new();

    /// <summary>Every <c>C_RopeKeyframe</c>, simulated frame by frame as the client simulates it (B477).</summary>
    private readonly EntityRopes _ropes = new();

    /// <summary>What a machine with no TF2 has: no entity sprites either (B390).</summary>
    private static readonly IReadOnlyDictionary<string, EngineSprite> NoEngineSprites =
        new Dictionary<string, EngineSprite>(StringComparer.OrdinalIgnoreCase);
}
