using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What one frame's particles are built against.</summary>
/// <param name="Timeline">The loaded demo, or null.</param>
/// <param name="Loaded">The loaded map, or null.</param>
/// <param name="Tick">The whole tick being shown.</param>
/// <param name="Viewing">The camera this frame, whose basis the quads face.</param>
/// <param name="Drawn">The entities the frame drew.</param>
/// <param name="FrameSeconds">The demo time this frame covered, for the glow gate's fade: `gpGlobals->frametime`, zero while paused.</param>
/// <param name="ViewportHeight">The viewport's height in pixels, for the glow proxies.</param>
/// <param name="DoPixelVisibility">`r_dopixelvisibility`.</param>
/// <param name="ShownTick">The moment the frame showed, fraction included, which the trails are stepped to (D221); null for <paramref name="Tick"/>.</param>
/// <param name="Seeked">Whether this frame landed by a seek, the frame's one skip decision — a transport jump, never a long frame (`FrameSkip`, D221).</param>
/// <param name="View">The views the world pass collated by, which the effects are collated by too (finding 84, D1); null draws every effect.</param>
/// <param name="Playing">Whether the frame runs (`gpGlobals->frametime` not 0): one that does not steps no trail back (B880 review 16, item 2).</param>
/// <param name="Clock">The frame's clock — a seek's own after one (B876 session 5m); null for the timeline's.</param>
/// <param name="Host">The host landed on this tick, whose received feeds stand in for the timeline's; null reads the timeline.</param>
public readonly record struct ParticleFrame(
    DemoTimeline? Timeline,
    LoadedMap? Loaded,
    int Tick,
    FreeCamera Viewing,
    IReadOnlyList<SceneProp> Drawn,
    float FrameSeconds,
    int ViewportHeight,
    bool DoPixelVisibility,
    double? ShownTick = null,
    bool Seeked = false,
    CollationView? View = null,
    bool Playing = true,
    ClientClock? Clock = null,
    DemoHost? Host = null);

/// <summary>What a loaded map holds that a frame's particles read, as data (D214): a test supplies it by hand.</summary>
/// <param name="RocketTrail">The rocket trail's definition, or null when the map loaded none.</param>
/// <param name="Systems">The map's particle systems by name.</param>
/// <param name="ParticleMaterials">The particle materials by name.</param>
/// <param name="SpriteMaterials">The entity sprites by material.</param>
/// <param name="Level">The map's geometry, for a glow's line of sight.</param>
internal sealed record ParticleMap(
    ParticleSystem? RocketTrail,
    IReadOnlyDictionary<string, ParticleSystem>? Systems,
    IReadOnlyDictionary<string, ParticleMaterial>? ParticleMaterials,
    IReadOnlyDictionary<string, EngineSprite>? SpriteMaterials,
    MapLevel Level);

/// <summary>
/// A frame's particles in the order they are made: the rocket trails stepped, the effects' quads built against the
/// camera, the entity sprites and the strips gated by the glow occlusion, and the lot joined into one list (B373, B378).
/// </summary>
/// <remarks>
/// **Moved out of `MainForm.DrawParticles`** (D214, thin view slice 3): what is decided there — which projectile
/// carries a trail and from where, which batches there are, their order and what joins what — with the same
/// arithmetic and order. The view keeps the calls: <see cref="Trails"/>, the one-shot effects' step between,
/// <see cref="Build"/>, and handing the result to the device.
///
/// **The basis comes from the camera's ANGLES rather than from its matrix.** `AngleVectors.Right` and `Up` are the
/// engine's own decomposition and are what every other direction in this project is taken from; pulling rows out of
/// a view matrix would be a second route to the same number, free to disagree with the first (B243).
/// </remarks>
public sealed class FrameParticles
{
    /// <summary>What a machine with no TF2 has: no particle materials at all.</summary>
    private static readonly IReadOnlyDictionary<string, ParticleMaterial> NoParticleMaterials =
        new Dictionary<string, ParticleMaterial>(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a machine with no TF2 has: no entity sprites either (B390).</summary>
    private static readonly IReadOnlyDictionary<string, EngineSprite> NoEngineSprites =
        new Dictionary<string, EngineSprite>(StringComparer.OrdinalIgnoreCase);

    private readonly ParticleEffects _particles;

    /// <summary>The last build's water-view batches, one list per water view (B711).</summary>
    private readonly List<IReadOnlyList<ParticleBatch>> _water = [];

    /// <summary>Each water view's particle batches from the last build; empty when no build ran this frame.</summary>
    public IReadOnlyList<IReadOnlyList<ParticleBatch>> WaterBatches => _water;

    /// <summary>Forgets the water views', the sky view's and the monitor views' batches, for a frame that builds none.</summary>
    public void ClearWater()
    {
        _water.Clear();
        _sky.Clear();
        _monitorBatches.Clear();
    }

    /// <summary>Each water view's particles joined with its strips, reused.</summary>
    private readonly List<List<ParticleBatch>> _waterJoined = [];

    /// <summary>
    /// Appends each water view's strips after its particles (B711): the beams draw in that view's
    /// <c>DrawNoZBufferTranslucentRenderables</c>, after its translucent pass (`viewrender.cpp:5537-5538`).
    /// </summary>
    /// <param name="strips">Each water view's strips, in the water views' draw order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="strips"/> is null.</exception>
    public void JoinWater(IReadOnlyList<IReadOnlyList<ParticleBatch>> strips)
    {
        ArgumentNullException.ThrowIfNull(strips);

        for (int at = 0; at < strips.Count; at++)
        {
            AppendWater(at, strips[at]);
        }
    }

    /// <summary>Appends batches after a water view's own, into its joined list.</summary>
    private void AppendWater(int at, IReadOnlyList<ParticleBatch> batches)
    {
        if (batches.Count == 0)
        {
            return;
        }

        while (_water.Count <= at)
        {
            _water.Add([]);
        }

        while (_waterJoined.Count <= at)
        {
            _waterJoined.Add([]);
        }

        List<ParticleBatch> joined = _waterJoined[at];

        // A view already joined this build is its own joined list: appended to, never cleared from under itself.
        if (!ReferenceEquals(_water[at], joined))
        {
            joined.Clear();
            joined.AddRange(_water[at]);
            _water[at] = joined;
        }

        joined.AddRange(batches);
    }

    /// <summary>The views the frame collated by, for the sprites' cull.</summary>
    private CollationView? _view;

    private readonly BoxCollation _boxes = new();
    private Func<(Vector3 Min, Vector3 Max), bool>? _mainSpriteSeesMade;

    /// <summary>The main and sky views' sprite cull, made once.</summary>
    private Func<(Vector3 Min, Vector3 Max), bool> _mainSpriteSees =>
        _mainSpriteSeesMade ??= box => _view is not { } view || _boxes.Sees(view, box.Min, box.Max);

    private Func<(Vector3 Min, Vector3 Max), int>? _mainSpritePlaceMade;

    /// <summary>The main view's place for a collated sprite (B734), made once.</summary>
    private Func<(Vector3 Min, Vector3 Max), int> MainSpritePlace =>
        _mainSpritePlaceMade ??= box => _view is { } view ? _boxes.Place(view, box.Min, box.Max) : 0;

    /// <summary>Each water view's sprites, cull and place (B734), made once per view index (B599).</summary>
    private readonly List<(EntitySpriteBatches Sprites, Func<(Vector3 Min, Vector3 Max), bool> Sees, Func<(Vector3 Min, Vector3 Max), int> Place)> _waterSprites = [];

    /// <summary>Each glow view's gate, made once per view (B599).</summary>
    private readonly Dictionary<int, Func<GlowQuery, float>> _glows = [];

    /// <summary>
    /// A view's glow gate: <c>PixelVisibility_FractionVisible</c> asked as that view (B711).
    /// </summary>
    /// <param name="view">
    /// The view's glow identity: <see cref="RenderableView.ViewId"/>, <see cref="RenderableViews.SkyGlowView"/>; 0 is the main
    /// view.
    /// </param>
    /// <returns>The gate, made once per view.</returns>
    public Func<GlowQuery, float> ViewGlow(int view)
    {
        if (!_glows.TryGetValue(view, out Func<GlowQuery, float>? glow))
        {
            glow = query => _pixelVisibility.FractionVisible(query, view: view);
            _glows[view] = glow;
        }

        return glow;
    }

    /// <summary>A water view's sprite builder, cull and place, by its place among the frame's water views.</summary>
    private (EntitySpriteBatches Sprites, Func<(Vector3 Min, Vector3 Max), bool> Sees, Func<(Vector3 Min, Vector3 Max), int> Place) WaterSpritesOf(int at)
    {
        while (_waterSprites.Count <= at)
        {
            int index = _waterSprites.Count;

            _waterSprites.Add((
                new EntitySpriteBatches(),
                box => _view is { } views && _boxes.SeesInWater(views, index, box.Min, box.Max),
                box => _view is { } views ? _boxes.PlaceInWater(views, index, box.Min, box.Max) : 0));
        }

        return _waterSprites[at];
    }

    /// <summary>Where an attached entity sprite is drawn (<c>GetRenderOrigin</c>); null places every sprite at its own origin.</summary>
    internal Func<SceneProp, SpritePlace?>? SpritePlaces { get; set; }

    /// <summary>
    /// The client's time a sprite's ramps read, <c>gpGlobals-&gt;curtime</c> while drawing (`CSprite::GetRenderScale`,
    /// sprite.cpp:647-651): curtime at the moment the frame shows, which the ramps' stamps (`ThinkSprite`, sprite.cpp:734)
    /// are taken on too — held by a server pause, moved by a slam (B880 review 14, items 1 and 5).
    /// </summary>
    internal static double SpriteClock(in ParticleFrame frame)
    {
        double shown = frame.ShownTick ?? frame.Tick;

        return (frame.Timeline?.CurTickAt(shown) ?? shown) * (frame.Timeline?.IntervalPerTick ?? (1d / 66d));
    }

    /// <summary>
    /// Each water view's entity sprites (B711): the ones it collates, from its own camera, each glow asking that view's
    /// query, and the reflection refusing a sprite on a viewmodel (`c_sprite.cpp:395-401`).
    /// </summary>
    private void BuildWaterSprites(in ParticleFrame frame, ParticleMap? map, int at)
    {
        IReadOnlyList<RenderableView> water = frame.View?.Views.Water ?? [];

        if (at < water.Count)
        {
            RenderableView own = water[at];
            (EntitySpriteBatches sprites, Func<(Vector3 Min, Vector3 Max), bool> sees, Func<(Vector3 Min, Vector3 Max), int> place) =
                WaterSpritesOf(at);

            AppendWater(at, sprites.Build(
                frame.Drawn,
                new Vector3(own.Origin.X, own.Origin.Y, own.Origin.Z),
                new Vector3(own.Right.X, own.Right.Y, own.Right.Z),
                new Vector3(own.Up.X, own.Up.Y, own.Up.Z),
                new Vector3(own.Forward.X, own.Forward.Y, own.Forward.Z),
                map?.SpriteMaterials ?? NoEngineSprites,
                ViewGlow(own.ViewId),
                sees,
                SpriteClock(frame),
                SpritePlaces,
                RenderableViews.IsReflection(own.ViewId),

                // Each a translucent renderable in this view's own walk (B734).
                place));
        }
    }

    /// <summary>The 3D skybox view's batches from the last build (B711): its particles, its sprites, then its strips.</summary>
    public IReadOnlyList<ParticleBatch> SkyBatches => _sky;

    private readonly List<ParticleBatch> _sky = [];
    private readonly EntitySpriteBatches _skySprites = new();
    private Func<(Vector3 Min, Vector3 Max), bool>? _skySpriteSeesMade;

    /// <summary>The sky view's sprite cull, made once.</summary>
    private Func<(Vector3 Min, Vector3 Max), bool> SkySpriteSees =>
        _skySpriteSeesMade ??= box => _view is { } views && _boxes.SeesInSky(views, box.Min, box.Max);

    private Func<(Vector3 Min, Vector3 Max), int>? _skySpritePlaceMade;

    /// <summary>The sky view's place for a sprite it collates (B734), made once.</summary>
    private Func<(Vector3 Min, Vector3 Max), int> SkySpritePlace =>
        _skySpritePlaceMade ??= box => _view is { } views ? _boxes.PlaceInSky(views, box.Min, box.Max) : 0;

    /// <summary>
    /// Each monitor view's batches from the last build, in the monitors' order (B711, B715): its particles, its sprites, then
    /// its strips.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<ParticleBatch>> MonitorBatches => _monitorBatches;

    private readonly List<IReadOnlyList<ParticleBatch>> _monitorBatches = [];
    private readonly List<List<ParticleBatch>> _monitors = [];
    private readonly List<EntitySpriteBatches> _monitorSprites = [];

    /// <summary>Each monitor view's issued proxies, a copy per place, since every one ends the same <c>VIEW_MONITOR</c>.</summary>
    private readonly List<List<PixelVisibilityProxy>> _monitorProxyPool = [];
    private readonly List<IReadOnlyList<PixelVisibilityProxy>> _monitorProxies = [];

    /// <summary>Each water view's issued proxies, a copy per place, since views of one kind share a view id (B716).</summary>
    private readonly List<List<PixelVisibilityProxy>> _waterProxyPool = [];
    private readonly List<IReadOnlyList<PixelVisibilityProxy>> _waterProxies = [];

    /// <summary>This build's sub-views in draw order, and how many have run (B716).</summary>
    private readonly List<GlowViewStep> _steps = [];
    private int _stepAt;
    private bool _stepping;
    private ParticleFrame _stepFrame;
    private ParticleMap? _stepMap;
    private IGlowOcclusion? _stepOccluding;

    /// <summary>
    /// The camera of the sub-view asking now (B716): <c>GlowSightDistance</c> traces from <c>CurrentViewOrigin()</c>, which is
    /// each view in turn, and views of one kind share a view id, so the id alone cannot name the eye.
    /// </summary>
    private (Vector3 Eye, Vector3 Forward)? _asking;

    /// <summary>
    /// A sub-view's strips are built (<see cref="EffectEntities.ViewBuilt"/>): every step up to it runs now, its sprites then
    /// its <c>PixelVisibility_EndCurrentView</c>, so the next view that shares its view id asks after it issued (B716).
    /// </summary>
    /// <param name="step">The sub-view.</param>
    internal void ViewBuilt(GlowViewStep step)
    {
        if (!_stepping)
        {
            return;
        }

        int at = _steps.IndexOf(step, _stepAt);

        if (at >= 0)
        {
            RunSteps(at + 1);
        }
    }

    /// <summary>Runs the steps not yet run, up to <paramref name="end"/>.</summary>
    private void RunSteps(int end)
    {
        while (_stepAt < end && _stepAt < _steps.Count)
        {
            RunStep(_steps[_stepAt]);
            _stepAt++;
            _asking = AskingCamera(_stepAt);
        }
    }

    /// <summary>One sub-view's sprites and issue (`DrawExecute`'s end, `viewrender.cpp:5556-5560`).</summary>
    private void RunStep(GlowViewStep step)
    {
        RenderableViews views = _stepFrame.View?.Views ?? default;
        int fallbackHeight = Math.Max(1, _stepFrame.ViewportHeight);

        switch (step.Kind)
        {
            case GlowViewKind.Monitor:
                BuildMonitor(_stepFrame, _stepMap, step.Index);

                if (views.Monitors is { } monitors && step.Index < monitors.Count &&
                    monitors[step.Index].World is { Camera: { } monitorCamera } monitorView)
                {
                    _monitorProxyPool[step.Index].AddRange(_pixelVisibility.EndView(
                        PixelVisibilityView.From(monitorCamera, HeightOf(monitorView, fallbackHeight)), RenderableViews.MonitorGlowView));
                }

                break;

            case GlowViewKind.Sky:
                BuildSky(_stepFrame, _stepMap);

                if (views.SkyCamera is { } skyCamera)
                {
                    _stepOccluding?.SetOcclusionProxies(
                        _pixelVisibility.EndView(PixelVisibilityView.From(skyCamera, fallbackHeight), RenderableViews.SkyGlowView),
                        RenderableViews.SkyGlowView);
                }

                break;

            default:
                BuildWaterSprites(_stepFrame, _stepMap, step.Index);

                if (views.Water is { } water && step.Index < water.Count && water[step.Index] is { Camera: { } waterCamera } own)
                {
                    _waterProxyPool[step.Index].AddRange(_pixelVisibility.EndView(
                        PixelVisibilityView.From(waterCamera, HeightOf(own, fallbackHeight)), own.ViewId));
                }

                break;
        }
    }

    /// <summary>A sub-view's viewport height: its own target's, else the main view's.</summary>
    private static float HeightOf(RenderableView view, int fallback) => view.ViewportHeight > 0f ? view.ViewportHeight : fallback;

    /// <summary>The eye and forward of the step at <paramref name="at"/>, or null past the last.</summary>
    private (Vector3 Eye, Vector3 Forward)? AskingCamera(int at)
    {
        if (at >= _steps.Count)
        {
            return null;
        }

        RenderableViews views = _stepFrame.View?.Views ?? default;
        GlowViewStep step = _steps[at];

        if (step.Kind == GlowViewKind.Sky)
        {
            return views.SkyCamera is { } sky
                ? (new Vector3(sky.Origin.X, sky.Origin.Y, sky.Origin.Z),
                    new Vector3(sky.Basis().Forward.X, sky.Basis().Forward.Y, sky.Basis().Forward.Z))
                : null;
        }

        RenderableView? own = null;

        if (step.Kind == GlowViewKind.Monitor && views.Monitors is { } monitors && step.Index < monitors.Count)
        {
            own = monitors[step.Index].World;
        }
        else if (step.Kind == GlowViewKind.Water && views.Water is { } water && step.Index < water.Count)
        {
            own = water[step.Index];
        }

        return own is { } view
            ? (new Vector3(view.Origin.X, view.Origin.Y, view.Origin.Z), new Vector3(view.Forward.X, view.Forward.Y, view.Forward.Z))
            : null;
    }

    /// <summary>Per monitor view, its sprite cull: made once per place, so a frame allocates none (B599).</summary>
    private readonly List<Func<(Vector3 Min, Vector3 Max), bool>> _monitorSpriteSees = [];

    /// <summary>Per monitor view, its place for a sprite it collates (B734), made once per place.</summary>
    private readonly List<Func<(Vector3 Min, Vector3 Max), int>> _monitorSpritePlace = [];

    /// <summary>Appends each monitor view's strips after its particles and sprites (B711, B715).</summary>
    /// <param name="strips">Each monitor's ropes, beams and trails, in the monitors' order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="strips"/> is null.</exception>
    public void JoinMonitor(IReadOnlyList<IReadOnlyList<ParticleBatch>> strips)
    {
        ArgumentNullException.ThrowIfNull(strips);

        for (int at = 0; at < strips.Count; at++)
        {
            // A frame that built no particles prepared no list; the monitor's impacts still draw (B734 review).
            while (_monitorBatches.Count <= at)
            {
                int next = _monitorBatches.Count;

                EnsureMonitor(next);
                _monitors[next].Clear();
                _monitorBatches.Add(_monitors[next]);
            }

            _monitors[at].AddRange(strips[at]);
        }
    }

    /// <summary>Makes monitor <paramref name="at"/>'s reused list, cull and place, once.</summary>
    private void EnsureMonitor(int at)
    {
        while (_monitors.Count <= at)
        {
            int index = _monitors.Count;

            _monitors.Add([]);
            _monitorSprites.Add(new EntitySpriteBatches());
            _monitorSpriteSees.Add(box => _view is { } views && _boxes.SeesInMonitor(views, index, box.Min, box.Max));
            _monitorSpritePlace.Add(box => _view is { } views ? _boxes.PlaceInMonitor(views, index, box.Min, box.Max) : 0);
            _monitorProxyPool.Add([]);
        }
    }

    /// <summary>
    /// The monitor views' lists for this build, one per monitor, emptied (B711, B715): every <c>DrawOneMonitor</c>'s world view
    /// collates and draws its own renderables from its point camera (`viewrender.cpp:3168-3238`), its glows asking
    /// <c>VIEW_MONITOR</c>'s queries; each is filled at its step (B716).
    /// </summary>
    private void PrepareMonitors(in ParticleFrame frame)
    {
        _monitorBatches.Clear();
        _monitorProxies.Clear();

        IReadOnlyList<MonitorRenderableView> monitors = frame.View?.Views.Monitors ?? [];

        for (int at = 0; at < monitors.Count; at++)
        {
            EnsureMonitor(at);
            _monitors[at].Clear();
            _monitorBatches.Add(_monitors[at]);
            _monitorProxyPool[at].Clear();
            _monitorProxies.Add(_monitorProxyPool[at]);
        }
    }

    /// <summary>One monitor view's particles and entity sprites, into the list <see cref="PrepareMonitors"/> made.</summary>
    private void BuildMonitor(in ParticleFrame frame, ParticleMap? map, int at)
    {
        IReadOnlyList<MonitorRenderableView> monitors = frame.View?.Views.Monitors ?? [];

        if (at >= monitors.Count || at >= _monitors.Count || monitors[at].World.Camera is not { } camera)
        {
            return;
        }

        List<ParticleBatch> own = _monitors[at];
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = camera.Basis();
        Vector3 eye = new(camera.Origin.X, camera.Origin.Y, camera.Origin.Z);

        own.AddRange(_particles.BuildMonitor(
            at, eye, new Vector3(right.X, right.Y, right.Z), new Vector3(up.X, up.Y, up.Z),
            map?.ParticleMaterials ?? NoParticleMaterials));
        own.AddRange(_monitorSprites[at].Build(
            frame.Drawn,
            eye,
            new Vector3(right.X, right.Y, right.Z),
            new Vector3(up.X, up.Y, up.Z),
            new Vector3(forward.X, forward.Y, forward.Z),
            map?.SpriteMaterials ?? NoEngineSprites,
            ViewGlow(RenderableViews.MonitorGlowView),
            _monitorSpriteSees[at],
            SpriteClock(frame),
            SpritePlaces,
            placeOf: _monitorSpritePlace[at]));
    }

    /// <summary>Appends the sky view's strips after its particles and sprites (B711).</summary>
    /// <param name="strips">The sky view's ropes, beams and trails.</param>
    /// <exception cref="ArgumentNullException"><paramref name="strips"/> is null.</exception>
    public void JoinSky(IReadOnlyList<ParticleBatch> strips)
    {
        ArgumentNullException.ThrowIfNull(strips);

        _sky.AddRange(strips);
    }

    /// <summary>
    /// The 3D skybox view's particles and entity sprites (B711): <c>CSkyboxView::DrawInternal</c> collates and draws its own
    /// renderables from the sky camera (`viewrender.cpp:4869-5030`), its glows asking the sky view's own queries.
    /// </summary>
    private void BuildSky(in ParticleFrame frame, ParticleMap? map)
    {
        if (frame.View?.Views.SkyCamera is not { } sky)
        {
            return;
        }

        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = sky.Basis();
        Vector3 eye = new(sky.Origin.X, sky.Origin.Y, sky.Origin.Z);

        _sky.AddRange(_particles.BuildSky(
            eye, new Vector3(right.X, right.Y, right.Z), new Vector3(up.X, up.Y, up.Z), map?.ParticleMaterials ?? NoParticleMaterials));
        _sky.AddRange(_skySprites.Build(
            frame.Drawn,
            eye,
            new Vector3(right.X, right.Y, right.Z),
            new Vector3(up.X, up.Y, up.Z),
            new Vector3(forward.X, forward.Y, forward.Z),
            map?.SpriteMaterials ?? NoEngineSprites,
            ViewGlow(RenderableViews.SkyGlowView),
            SkySpriteSees,
            SpriteClock(frame),
            SpritePlaces,
            placeOf: SkySpritePlace));
    }

    private readonly ILogger _renderLog;

    /// <summary>This tick's projectiles, reused.</summary>
    private readonly
        List<(int Entity, ParticleControlPoint At, ParticleControlPoint? From, int Ticks)>
        _projectilesNow = [];

    /// <summary>This tick's projectiles' serials, parallel to <see cref="_projectilesNow"/> (B727), reused.</summary>
    private readonly List<int> _projectileSerials = [];

    /// <summary>Every `env_sprite` in the moment, as quads (B378).</summary>
    private readonly EntitySpriteBatches _sprites = new();

    /// <summary>How much of each glow the scene lets through — <c>CPixelVisibilitySystem</c> (B378, B521).</summary>
    private readonly PixelVisibility _pixelVisibility = new();

    /// <summary>Every <c>env_sun</c>'s core and glow (B378).</summary>
    private readonly SunGlow _sun = new();

    /// <summary>What the frame's map holds.</summary>
    private ParticleMap? _map;

    /// <summary>The `camera particles/build` sub-parts for the rate line, set only while measuring; else null.</summary>
    internal FrameParts? Parts { get; set; }

    /// <summary>The map <see cref="_map"/> was read out of.</summary>
    private LoadedMap? _mapOf;

    /// <summary>A frame's particles over the effects running for a demo.</summary>
    /// <param name="particles">The effects.</param>
    /// <param name="render">The render log.</param>
    public FrameParticles(ParticleEffects particles, ILogger render)
    {
        _particles = particles;
        _renderLog = render;
    }

    /// <summary>How many quads the effects built last frame, for an instrument.</summary>
    public int Quads { get; private set; }

    /// <summary>Whether every glow's brightness has reached what the scene lets through, for a capture that waits on it.</summary>
    public bool GlowsSettled => _pixelVisibility.Settled;

    /// <summary>The glows still moving, for the log of what a capture is waiting on.</summary>
    /// <returns>One clause a glow.</returns>
    public string GlowsUnsettled() => _pixelVisibility.Unsettled();

    /// <summary>A new level: every glow forgotten, and `r_dopixelvisibility` latched as the engine latches it at load.</summary>
    /// <param name="doPixelVisibility">`r_dopixelvisibility`.</param>
    public void LevelInit(bool doPixelVisibility) => _pixelVisibility.LevelInit(doPixelVisibility);

    /// <summary>Steps every rocket's trail to the frame's tick.</summary>
    /// <param name="frame">What this frame is built against.</param>
    /// <returns>
    /// Whether the map has a rocket trail at all. **A missing definition costs the trails and everything stepped with
    /// them** — no TF2 install means no `.pcf`, which is every CI run, and the rockets still draw.
    /// </returns>
    public bool Trails(in ParticleFrame frame) => TrailsOver(frame, MapOf(frame));

    /// <summary>The same, over what the frame's map holds as data (D214).</summary>
    /// <param name="frame">What this frame is built against; its map is not read here.</param>
    /// <param name="map">What the map holds, or null for none.</param>
    /// <returns>Whether the map has a rocket trail.</returns>
    internal bool TrailsOver(in ParticleFrame frame, ParticleMap? map)
    {
        _map = map;

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (map?.RocketTrail is not { } trail)
        {
            return false;
        }

        _projectilesNow.Clear();
        _projectileSerials.Clear();

        foreach (SceneProp prop in frame.Drawn)
        {
            if (string.Equals(
                prop.ClassName, ParticleEffects.RocketClass, StringComparison.Ordinal))
            {
                // **The rocket's own frame, not just its position.** `CreateTrails` attaches
                // with `PATTACH_POINT_FOLLOW`, so the control point carries the projectile's
                // orientation — and `rockettrail` pushes its particles ten units per second
                // down that point's LOCAL Z. Passing a bare position would blow every trail in
                // the game the same way regardless of where its rocket pointed.
                // Forward takes no roll, because rolling about the forward axis cannot move it.
                (float fx, float fy, float fz) = AngleVectors.Forward(
                    prop.Pose.Pitch, prop.Pose.Yaw);

                (float px, float py, float pz) = AngleVectors.Right(
                    prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll);

                (float qx, float qy, float qz) = AngleVectors.Up(
                    prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll);

                ParticleControlPoint here = new(
                    new Vector3(prop.Pose.X, prop.Pose.Y, prop.Pose.Z),
                    new Vector3(fx, fy, fz),
                    new Vector3(px, py, pz),
                    new Vector3(qx, qy, qz));

                // **Where it started and how long ago**, so a trail seen for the first time
                // mid-flight can be replayed along the path instead of piling up at the rocket.
                // The track is the demo's own record of where the thing was; nothing is guessed.
                ParticleControlPoint? born = null;
                int age = 0;

                // **`TrackFor` cannot answer this, because entity indices are REUSED.** This
                // demo has 1,669 rocket tracks across a couple of thousand edict slots, and
                // `_trackByEntity` keeps only the last track written for an index — so asking
                // it for entity 407 returns a rocket from later in the match, whose `FirstTick`
                // is past the current tick, so the age clamped to zero and the replay never ran.
                // That is a lookup keyed on something that does not identify the thing
                // (`docs/memory/key-a-lookup-on-the-question.md#lookups-must-match-exactly`).
                //
                // The track wanted is the one for this entity that CONTAINS this tick, found once per projectile and
                // kept while it covers the tick (B588).
                if (TrackAt(frame.Timeline, prop.EntityIndex, frame.Tick) is { } track)
                {
                    // The track's birth, not `Keyframes[0]`: a window's track is trimmed and index 0 is gone (D217 step 3).
                    ScenePose pose = track.FirstPose;

                    age = Math.Max(0, frame.Tick - track.FirstTick);
                    born = new ParticleControlPoint(
                        new Vector3(pose.X, pose.Y, pose.Z),
                        here.Forward,
                        here.Right,
                        here.Up);
                }

                _projectilesNow.Add((prop.EntityIndex, here, born, age));
                _projectileSerials.Add(prop.SerialNumber);
            }
        }

        _particles.Clock = frame.Clock ?? frame.Timeline?.Clock ?? ClientClock.None;
        _particles.Update(
            _projectilesNow,
            trail,
            frame.Timeline?.IntervalPerTick ?? (1f / 66f),
            map.Systems,
            frame.Tick,
            frame.ShownTick,
            frame.Seeked,
            _projectileSerials,
            frameRuns: frame.Playing);

        return true;
    }

    /// <summary>
    /// The frame's batches after <see cref="Trails"/> and the one-shot effects' step: the effects' quads, then the entity
    /// sprites, then the strips <paramref name="effectEntities"/> answers, the last two behind the glow occlusion gate.
    /// </summary>
    /// <param name="frame">What this frame is built against.</param>
    /// <param name="device">The device that counts the glows' pixels.</param>
    /// <param name="effectEntities">
    /// The entities drawn as strips rather than models — beams, trails, ropes — given the camera's forward, right and up
    /// and the gate their halos pass through.
    /// </param>
    /// <returns>The batches, in draw order.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<ParticleBatch> Build(
        in ParticleFrame frame,
        IGlowOcclusion device,
        Func<Vector3, Vector3, Vector3, Func<GlowQuery, float>, IReadOnlyList<ParticleBatch>> effectEntities)
    {
        ArgumentNullException.ThrowIfNull(device);

        return BuildOver(frame, MapOf(frame), device, effectEntities);
    }

    /// <summary>The same, over what the frame's map holds as data and any device (D214).</summary>
    /// <param name="frame">What this frame is built against; its map is not read here.</param>
    /// <param name="map">What the map holds, or null for none.</param>
    /// <param name="occluding">The device that counts the glows' pixels.</param>
    /// <param name="effectEntities">The entities drawn as strips.</param>
    /// <returns>The batches, in draw order.</returns>
    internal IReadOnlyList<ParticleBatch> BuildOver(
        in ParticleFrame frame,
        ParticleMap? map,
        IGlowOcclusion occluding,
        Func<Vector3, Vector3, Vector3, Func<GlowQuery, float>, IReadOnlyList<ParticleBatch>> effectEntities)
    {
        ArgumentNullException.ThrowIfNull(effectEntities);

        _map = map;

        long partAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

        FreeCamera viewing = frame.Viewing;

        (float rx, float ry, float rz) = AngleVectors.Right(
            viewing.Angles.Pitch, viewing.Angles.Yaw, viewing.Angles.Roll);

        (float ux, float uy, float uz) = AngleVectors.Up(
            viewing.Angles.Pitch, viewing.Angles.Yaw, viewing.Angles.Roll);

        IReadOnlyList<ParticleBatch> batches = _particles.Build(
            new Vector3(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z),
            new Vector3(rx, ry, rz),
            new Vector3(ux, uy, uz),
            map?.ParticleMaterials ?? NoParticleMaterials,
            frame.View);

        // **Each water view's own effects** (B711), billboarded to its own camera; a refracting one is skipped there.
        _water.Clear();

        IReadOnlyList<RenderableView> waterViews = frame.View?.Views.Water ?? [];

        for (int at = 0; at < _particles.WaterViews && at < waterViews.Count; at++)
        {
            RenderableView water = waterViews[at];

            _water.Add(_particles.BuildWater(
                at,
                new Vector3(water.Origin.X, water.Origin.Y, water.Origin.Z),
                new Vector3(water.Right.X, water.Right.Y, water.Right.Z),
                new Vector3(water.Up.X, water.Up.Y, water.Up.Z),
                map?.ParticleMaterials ?? NoParticleMaterials));
        }

        Quads = 0;

        foreach (ParticleBatch built in batches)
        {
            Quads += built.Corners.Count / 6;

            // What each particle material drew and where, so a glow seen on screen can be named from the log.
            if (_renderLog.IsEnabled(LogLevel.Debug) && built.Corners.Count > 0)
            {
                string named = map?.ParticleMaterials?
                    .FirstOrDefault(pair => pair.Value.Equals(built.Material)).Key ?? "?";
                DetailSpriteVertex first = built.Corners[0];

                // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
                _renderLog.LogDebug(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"particle batch {named} at {frame.Tick}: {built.Corners.Count / 6} quads, first corner ({first.X:0} {first.Y:0} {first.Z:0}) rgba ({first.Red:0.00} {first.Green:0.00} {first.Blue:0.00} {first.Alpha:0.00})"));
            }
        }

        partAt = FrameParts.Lap(Parts, "camera particles/build/systems", partAt);

        // **Entity sprites join the particle batches rather than getting a pass of their own**
        // (B378). A sprite IS a particle with one quad — a texture, a blend and six corners — so
        // it goes through the same renderer, and a second pass would agree with this one only
        // until one of them gained a feature.
        (float ahead, float across, float above) = AngleVectors.Forward(
            viewing.Angles.Pitch, viewing.Angles.Yaw);

        // **The occlusion gate: `PixelVisibility_FractionVisible`** (B378, B521) — how much of each glow's proxy
        // the last frame's depth let through, counted by the device and approached over the fade time. One gate
        // for the entity sprites and the beams' halos. It was a line of sight, all or nothing (`GlowSight`, the
        // engine's fallback), which left a ceiling lamp seen at a slant a fifth brighter than TF2's.
        //
        // **The demo's frame time, zero while paused** (B880 review 13d): `GetFractionVisible` approaches its target
        // at `gpGlobals->frametime * fadeTimeInv` (`c_pixel_visibility.cpp:362, 390`), and `GetFrameTime` (engine.dll
        // `0x1800a4040`) answers 0 while `cl.IsPaused()`, so a glow holds its fade through a pause and resumes after.
        // It was the real frame seconds, for a camera flying while paused; the engine's camera flies on the same
        // held fade.
        //
        // **`r_dopixelvisibility 0` is the engine's line of sight** (`GlowSight`, `c_pixel_visibility.cpp:567-570`),
        // and a user's config may say so (D69): brushes AND static props, as `MASK_OPAQUE` is — on
        // `koth_harvest_final` a lamp's halo sits under a roof of `corrugated_metal` props. Latched at the level's
        // load (`LevelInit`); the live reading only stops new queries.
        _pixelVisibility.DoPixelVisibility = frame.DoPixelVisibility;
        // `GlowSightDistance` traces from `CurrentViewOrigin()` along `CurrentViewForward()`: the asking view's own eye (B711).
        Vector3 mainEye = new(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z);
        Vector3 mainAhead = new(ahead, across, above);
        _pixelVisibility.BeginFrame(
            frame.FrameSeconds,
            (entity, view) => occluding.OcclusionResult(entity, view),
            (glow, view) =>
            {
                if (map?.Level is not { } level)
                {
                    return true;
                }

                // The main view asks as itself; a sub-view as the step asking now, since views of one kind share a view id
                // and each traces from its own eye (B716).
                (Vector3 eye, Vector3 forward) = view != 0 && _asking is { } other ? other : (mainEye, mainAhead);

                return GlowSight.Visible(
                    eye, forward, glow, (from, to) => level.Trace((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), 0f).Fraction >= 1f);
            });

        float Sees(GlowQuery glow) => _pixelVisibility.FractionVisible(glow);

        partAt = FrameParts.Lap(Parts, "camera particles/build/visibility", partAt);

        _view = frame.View;

        IReadOnlyList<ParticleBatch> glows = _sprites.Build(
            frame.Drawn,
            new Vector3(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z),
            new Vector3(rx, ry, rz),
            new Vector3(ux, uy, uz),
            new Vector3(ahead, across, above),
            map?.SpriteMaterials ?? NoEngineSprites,
            Sees,
            frame.View is null ? null : _mainSpriteSees,
            SpriteClock(frame),
            SpritePlaces,

            // Each a translucent renderable in the main view's walk, as the effects are (B734).
            placeOf: frame.View is null ? null : MainSpritePlace);

        // **Each sub-view's own, in draw order, each issuing before the next asks** (B711, B716): over its own collation, from
        // its own camera, its glows asking its own queries. Its sprites and its issue run at its step, when its strips are
        // built (`ViewBuilt`); what no strip build reached runs after.
        _sky.Clear();
        PrepareMonitors(frame);
        _waterProxies.Clear();

        for (int at = 0; at < (frame.View?.Views.Water?.Count ?? 0); at++)
        {
            while (_waterProxyPool.Count <= at)
            {
                _waterProxyPool.Add([]);
            }

            _waterProxyPool[at].Clear();
            _waterProxies.Add(_waterProxyPool[at]);
        }

        // A frame with no sky view issues nothing for it; its step, when it runs, sets its own.
        occluding.SetOcclusionProxies([], RenderableViews.SkyGlowView);
        GlowViewStep.Of(frame.View?.Views ?? default, _steps);
        _stepFrame = frame;
        _stepMap = map;
        _stepOccluding = occluding;
        _stepAt = 0;
        _stepping = true;
        _asking = AskingCamera(0);

        partAt = FrameParts.Lap(Parts, "camera particles/build/sprites", partAt);

        // **Beams join the same batches**, for the reason sprites do: a beam is a strip of sprite-material quads.
        IReadOnlyList<ParticleBatch> drawnByClass;

        try
        {
            drawnByClass = effectEntities(
                new Vector3(ahead, across, above), new Vector3(rx, ry, rz), new Vector3(ux, uy, uz), Sees);

            // The sub-views no strip build reached, in order, then their proxies to the device: each water view's and each
            // monitor's by its place, since views of one kind share a view id and each issues its own (B715, B716).
            RunSteps(_steps.Count);
        }
        finally
        {
            // A strip build outside this one runs no step of a frame already built.
            _stepping = false;
            _stepFrame = default;
            _stepOccluding = null;
            _stepMap = null;
        }

        occluding.SetMonitorOcclusionProxies(_monitorProxies);
        occluding.SetWaterOcclusionProxies(_waterProxies);

        partAt = FrameParts.Lap(Parts, "camera particles/build/entities", partAt);

        // **`CGlowOverlay::DrawOverlays`, after the world and its entities and before `PixelVisibility_EndCurrentView`**
        // (`viewrender.cpp:1444-1450`): the sun's core and glow, asking the same gate with screen-space proxies (B378).
        IReadOnlyList<ParticleBatch> sunGlow = _sun.Build(
            (frame.Host?.Suns ?? frame.Timeline?.Suns)?.At(frame.Tick) ?? [],
            new Vector3(viewing.Origin.X, viewing.Origin.Y, viewing.Origin.Z),
            new Vector3(ahead, across, above),
            viewing.FarZ,
            map?.SpriteMaterials ?? NoEngineSprites,
            Sees);

        partAt = FrameParts.Lap(Parts, "camera particles/build/sun", partAt);

        if (sunGlow.Count > 0)
        {
            drawnByClass = [.. drawnByClass, .. sunGlow];
        }

        // `PixelVisibility_EndCurrentView`: the proxies this frame's view counts, read back by the next.
        occluding.SetOcclusionProxies(
            _pixelVisibility.EndView(PixelVisibilityView.From(viewing, Math.Max(1, frame.ViewportHeight))));

        if (drawnByClass.Count > 0)
        {
            glows = [.. glows, .. drawnByClass];
        }

        // **The value the builder USED, carried here rather than recounted** (B243). A picture
        // can only show a glow the camera happens to face, so the count is what says the pass
        // ran at all — and DRAWN beside SKIPPED is what separates "no sprites in this moment"
        // from "every sprite refused for a reason nobody printed".
        if (_renderLog.IsEnabled(LogLevel.Debug) &&
            (_sprites.Drawn > 0 || _sprites.Skipped > 0))
        {
            _renderLog.LogDebug(
                "{Message}",
                $"entity sprites: {_sprites.Drawn} drawn in {glows.Count} batches, " +
                $"{_sprites.Skipped} skipped");
        }

        if (glows.Count > 0)
        {
            List<ParticleBatch> both = [.. batches, .. glows];

            batches = both;
        }

        _ = FrameParts.Lap(Parts, "camera particles/build/end", partAt);

        return batches;
    }

    /// <summary>What a frame's map holds, read out once a map.</summary>
    private ParticleMap? MapOf(in ParticleFrame frame)
    {
        if (!ReferenceEquals(frame.Loaded, _mapOf))
        {
            _mapOf = frame.Loaded;
            _map = frame.Loaded is { } loaded
                ? new ParticleMap(
                    loaded.Assets?.RocketTrail,
                    loaded.Assets?.ParticleSystemsByName,
                    loaded.Assets?.ParticleMaterials,
                    loaded.Assets?.SpriteMaterials,
                    loaded.Level)
                : null;
        }

        return _map;
    }

    /// <summary>How many times <see cref="TrackAt"/> walked the timeline, counted in the walk (B243, B588).</summary>
    internal int TrackScans { get; private set; }

    /// <summary>Each projectile's track as found, and the timeline it was found in (B588).</summary>
    private readonly Dictionary<int, ScenePropTrack> _tracks = [];

    private DemoTimeline? _tracksOf;

    /// <summary>The track for one entity that covers a given tick.</summary>
    /// <remarks>
    /// **An entity index does not identify a track**, because the engine reuses edict slots: this
    /// demo has 1,669 rocket tracks and a couple of thousand slots, so one index names many rockets
    /// across a match. Only the index PLUS the tick picks one.
    ///
    /// **Found once per projectile** (B588): `CTFBaseRocket::CreateTrails` runs once, from
    /// `OnDataChanged( DATA_UPDATE_CREATED )`. A track found is kept while it covers the tick; a slot reused by a later
    /// rocket, or a seek outside it, walks the timeline again.
    /// </remarks>
    private ScenePropTrack? TrackAt(DemoTimeline? timeline, int entity, int tick)
    {
        if (timeline is null)
        {
            return null;
        }

        if (!ReferenceEquals(timeline, _tracksOf))
        {
            _tracks.Clear();
            _tracksOf = timeline;
        }

        // **Strictly inside, so the answer is the walk's** (review): a slot holds one entity at a time, so two of its tracks
        // can share at most a boundary tick, where the walk answers the first in order. A boundary walks again.
        if (_tracks.TryGetValue(entity, out ScenePropTrack? kept) &&
            kept.Keyframes.Count > 0 && kept.FirstTick < tick && tick < kept.Keyframes[^1].Tick)
        {
            return kept;
        }

        TrackScans++;

        foreach (ScenePropTrack track in timeline.Props)
        {
            if (track.EntityIndex == entity && Covers(track, tick))
            {
                _tracks[entity] = track;
                return track;
            }
        }

        return null;
    }

    /// <summary>Whether a track has keyframes and spans the tick.</summary>
    private static bool Covers(ScenePropTrack track, int tick) =>
        track.Keyframes.Count > 0 && track.FirstTick <= tick && tick <= track.Keyframes[^1].Tick;
}
