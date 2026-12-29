using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.ProjectedShadows;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a frame's shadows are worked out from.</summary>
/// <param name="Enabled">`r_shadowrendertotexture`: off, every shadow is the blob, cast straight down.</param>
/// <param name="Loaded">The map; null for none.</param>
/// <param name="World">The map as the decal walk sees it; null for none.</param>
/// <param name="Tick">The tick shown.</param>
/// <param name="Drawn">What the moment draws.</param>
/// <param name="Players">The players at that tick; null when none were sampled.</param>
/// <param name="Viewing">The camera.</param>
/// <param name="ViewportHeight">The viewport's height in pixels.</param>
/// <param name="Blobby">`cl_blobbyshadows`: a player casts the blob.</param>
/// <param name="MaxRendered">`r_shadowmaxrendered`: the cells a view may redraw this frame.</param>
/// <param name="Shadows">`r_shadows`: off, no shadow is drawn at all.</param>
/// <param name="Host">The client as this frame left it, for its <c>shadow_control</c>, local player and clock; null for none.</param>
internal readonly record struct ShadowStep(
    bool Enabled,
    LoadedMap? Loaded,
    DecalWorld? World,
    int Tick,
    IReadOnlyList<SceneProp> Drawn,
    IReadOnlyList<ScenePlayer>? Players,
    FreeCamera Viewing,
    int ViewportHeight,
    bool Blobby = false,
    int MaxRendered = ShadowCasters.MaxRendered,
    bool Shadows = true,
    DemoHost? Host = null);

/// <summary>
/// The frame's render-to-texture shadows (B702, finding 107): the casters (<see cref="ShadowCasters"/>), the world
/// decals they land as (<see cref="ShadowReceivers"/>), and the <c>shadow_control</c> they are cast by — handed to the
/// device once a frame.
/// </summary>
/// <remarks>
/// **The client's own values before any controller**: direction (0.1, 0.1, −1), distance 50 (`clientshadowmgr.cpp:1287-1289`),
/// and the colour <see cref="LevelColour"/>.
/// </remarks>
internal sealed class ShadowEffects(EntityModelSet models)
{
    private static readonly Vector3 DefaultDirection = new(0.1f, 0.1f, -1f);
    private const float DefaultDistance = 50f;

    /// <summary>
    /// The shadow colour a level starts with — <c>LevelInitPreEntity</c> (`clientshadowmgr.cpp:1513-1526`): the engine's
    /// ambient light × 3 + 0.3, each channel 255 above one and <c>(unsigned char)( 255 · c )</c> otherwise.
    /// </summary>
    /// <param name="lights">The level's world lights.</param>
    /// <returns>The colour.</returns>
    /// <remarks>
    /// <c>GetAmbientLightColor</c> (`engine.dll` `0x180071000`, IVEngineClient slot 46) is the intensity of the FIRST
    /// <c>emit_skyambient</c> world light (`FUN_1801ba290`, type 5), or zero for a map with none (disassembled).
    /// </remarks>
    internal static (byte Red, byte Green, byte Blue) LevelColour(IReadOnlyList<Content.Bsp.BspWorldLight> lights)
    {
        Vector3 ambient = Vector3.Zero;

        foreach (Content.Bsp.BspWorldLight light in lights)
        {
            if (light.Kind == Content.Bsp.WorldLightKind.SkyAmbient)
            {
                ambient = new Vector3(light.Intensity.Red, light.Intensity.Green, light.Intensity.Blue);
                break;
            }
        }

        ambient = (ambient * 3f) + new Vector3(0.3f);

        return (Channel(ambient.X), Channel(ambient.Y), Channel(ambient.Z));

        static byte Channel(float c) => c > 1f ? (byte)255 : (byte)(255f * c);
    }

    private readonly ShadowCasters _casters = new();
    private readonly ShadowEntities _gather = new();
    private readonly List<ShadowEntity> _entities = [];
    private readonly HashSet<int> _players = [];

    private readonly List<ShadowBrush> _brushes = [];

    /// <summary>Two lists each, one a frame: the device may still be drawing the last one while this one is filled.</summary>
    private readonly List<ShadowVertex>[] _vertices = [[], []];
    private readonly List<ShadowVertex>[] _brushVertices = [[], []];
    private readonly List<List<ShadowVertex>>[] _monitorVertices = [[], []];
    private readonly List<ShadowVertex>[] _skyVertices = [[], []];
    private readonly List<ShadowVertex>[] _reflectionVertices = [[], []];
    private readonly List<List<ShadowVertex>>[] _monitorReflectionVertices = [[], []];
    private readonly List<ShadowView> _views = [];
    private readonly List<ModelInstance>[] _casterInstances = [[], []];
    private readonly HashSet<int> _undrawnCasters = [];
    private readonly List<SceneProp> _casterProps = [];
    private int _half;

    /// <summary>The shadows last handed to the device, owed again if no draw takes them (<see cref="ShadowCasters.Undrawn"/>).</summary>
    private IReadOnlyList<CastShadow> _handed = [];

    private (LoadedMap Map, ShadowReceivers? Receivers)? _receivers;

    /// <summary>The delegates the gather asks, made once.</summary>
    private Func<int, bool>? _isPlayer;
    private Func<SceneProp, (Vector3 Min, Vector3 Max)>? _bounds;
    private Func<SceneProp, bool>? _animates;
    private Func<SceneProp, byte>? _falloffBias;
    private Func<SceneProp, ShadowPhysics?>? _physics;
    private Func<SceneProp, (int Sequence, float Cycle)>? _animation;
    private Func<SceneProp, ScenePose?>? _place;
    private Func<int, SceneProp?>? _parentOf;

    /// <summary>How many shadows and decal corners — on the world, and on brush entities — the last frame handed over, for an instrument.</summary>
    public (int Shadows, int Corners, int BrushCorners) Last { get; private set; }

    /// <summary>A new level: every cell free (`LevelInitPreEntity`) and the old map's receivers gone.</summary>
    public void ClearMap()
    {
        _casters.Reset();
        _receivers = null;
        _handed = [];
        _last = ShadowFrame.None;
        _held = false;
    }

    /// <summary>The frame <see cref="Step"/> handed over last on this level.</summary>
    private ShadowFrame _last = ShadowFrame.None;

    /// <summary>Whether <see cref="_last"/> is already the device's, with no cell to draw.</summary>
    private bool _held;

    /// <summary>
    /// Keeps the shadows as they were, for a frame drawn between a seek's batches (B1013): such a frame shows the picture from
    /// before the seek and poses nothing (B876 review 8), and <see cref="Step"/> would pose that picture's undrawn casters over
    /// the entities the seek's window is posing. The cells are in the atlas already, so none is drawn again.
    /// </summary>
    /// <param name="device">The device that draws them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="device"/> is null.</exception>
    public void Hold(IFrameDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);

        // Cells no draw has taken yet are still to be drawn, from the frame that posed them.
        if (_held || (!device.ShadowsTaken && _handed.Count > 0))
        {
            return;
        }

        device.SetShadows(_last with { Casters = [.. _last.Casters.Select(static shadow => shadow with { Redraw = false })], CasterInstances = [] });
        _handed = [];
        _held = true;
    }

    /// <summary>Works out this frame's shadows and hands them to the device.</summary>
    /// <param name="step">What they are worked out from.</param>
    /// <param name="device">The device that draws them.</param>
    /// <exception cref="ArgumentNullException"><paramref name="device"/> is null.</exception>
    /// <param name="parts">Where its own parts are timed, or null.</param>
    public void Step(in ShadowStep step, IFrameDevice device, FrameParts? parts = null)
    {
        ArgumentNullException.ThrowIfNull(device);

        long at = parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

        // The last frame handed over no draw took: its redraws are still owed, inside this frame's budgets.
        if (!device.ShadowsTaken)
        {
            _casters.Undrawn(_handed);
        }

        _handed = [];
        _held = false;

        SceneShadowControl? control = step.Host?.ShadowControl.At(step.Tick);

        // `r_shadows 0`: `ComputeShadowTextures` draws no cell (`clientshadowmgr.cpp:4005`) and engine.dll draws no shadow
        // decal (`FUN_180120f00`, `FUN_18012aac0`), blobs included.
        if (!step.Shadows || control is { Disabled: true } || step.Loaded is not { } loaded || step.World is not { } world ||
            loaded.Level.Leaves is not { } tree)
        {
            Last = (0, 0, 0);
            _last = ShadowFrame.None;
            device.SetShadows(_last);
            return;
        }

        // `GetShadowDirection` (`clientshadowmgr.cpp:1666-1674`): "This will cause blobby shadows to always project straight
        // down" when render-to-texture is off; the controller's direction otherwise.
        Vector3 direction = control is { } c ? new Vector3(c.Direction.X, c.Direction.Y, c.Direction.Z) : DefaultDirection;

        if (!step.Enabled)
        {
            direction = -Vector3.UnitZ;
        }
        float distance = control?.Distance ?? DefaultDistance;
        (byte red, byte green, byte blue) = control?.Color ?? LevelColour(loaded.Level.WorldLights);

        Gather(step.Drawn, step.Players, ContextOf(step));
        at = FrameParts.Lap(parts, "camera particles/shadows/gather", at);

        // Each world view's leaves decide which shadows it considers (`EnumerateShadowsInLeaves`), in the order the frame
        // draws them; a device that reports none is a main view through the step's camera that culls nothing.
        IReadOnlyList<ShadowWorldView> views = device.ShadowViews;

        if (views.Count == 0)
        {
            views = [new ShadowWorldView(
                ShadowViewKind.Main, step.Viewing.Frustum(), step.Viewing.ScreenView(step.ViewportHeight), null, null, null)];
        }

        _views.Clear();

        foreach (ShadowWorldView view in views)
        {
            _views.Add(new ShadowView(view.Frustum, view.Screen, view.LeafDrawn));
        }

        IReadOnlyList<CastShadow> casters = _casters.Frame(_entities, direction, distance, tree, _views, step.MaxRendered);

        at = FrameParts.Lap(parts, "camera particles/shadows/casters", at);

        List<ShadowVertex> vertices = _vertices[_half];
        List<List<ShadowVertex>> monitorVertices = _monitorVertices[_half];
        List<ShadowVertex> skyVertices = _skyVertices[_half];
        List<ShadowVertex> reflectionVertices = _reflectionVertices[_half];
        List<List<ShadowVertex>> monitorReflectionVertices = _monitorReflectionVertices[_half];
        List<ShadowVertex> brushVertices = _brushVertices[_half];
        _half ^= 1;
        brushVertices.Clear();

        ShadowReceivers receivers = ReceiversOf(loaded, world, tree);

        ShadowEntities.Brushes(step.Drawn, loaded.Level.BrushModels ?? [], _brushes);
        receivers.Begin(_brushes);

        foreach (CastShadow shadow in casters)
        {
            receivers.Project(shadow);
        }

        at = FrameParts.Lap(parts, "camera particles/shadows/receivers", at);

        BuildViews(
            receivers, views, new ViewDecals(vertices, monitorVertices, skyVertices, reflectionVertices, monitorReflectionVertices));
        receivers.BuildBrushes(brushVertices);
        at = FrameParts.Lap(parts, "camera particles/shadows/decals", at);

        List<ModelInstance> casterInstances = _casterInstances[_half ^ 1];

        PoseUndrawnCasters(casters, step.Drawn, casterInstances);
        FrameParts.Lap(parts, "camera particles/shadows/pose", at);
        Last = (casters.Count, vertices.Count, brushVertices.Count);
        _handed = casters;
        _last = new ShadowFrame(casters, vertices, new Vector3(Linear(red), Linear(green), Linear(blue)), brushVertices)
        {
            Monitors = monitorVertices,
            Sky = skyVertices,
            Reflection = reflectionVertices,
            MonitorReflections = monitorReflectionVertices,
            Blob = loaded.Assets?.ShadowBlob,
            CasterInstances = casterInstances,
        };
        device.SetShadows(_last);
    }

    /// <summary>
    /// Poses each entity of a redrawn cell's hierarchy that no view drew this frame — <c>DrawShadowHierarchy</c> draws the
    /// caster whether or not a view did, and its <c>DrawModel</c> sets the bones up then (`clientshadowmgr.cpp:3774`, B723).
    /// </summary>
    private void PoseUndrawnCasters(IReadOnlyList<CastShadow> casters, IReadOnlyList<SceneProp> drawn, List<ModelInstance> into)
    {
        _undrawnCasters.Clear();

        foreach (CastShadow shadow in casters)
        {
            if (!shadow.Redraw)
            {
                continue;
            }

            foreach (int entity in shadow.Hierarchy)
            {
                if (!models.InView.Contains(entity))
                {
                    _undrawnCasters.Add(entity);
                }
            }
        }

        _casterProps.Clear();

        if (_undrawnCasters.Count > 0)
        {
            foreach (SceneProp prop in drawn)
            {
                if (_undrawnCasters.Contains(prop.EntityIndex))
                {
                    _casterProps.Add(prop);
                }
            }
        }

        models.ShadowInstances(_casterProps, into);
    }

    /// <summary>
    /// Each view's decals from the surfaces it draws — <c>RenderShadows</c> inside that view's <c>R_DrawWorldLists</c>
    /// (finding 107): each monitor's, the 3D sky's and each reflection's from their own lists; the main view's, which the
    /// other water views draw too because their world list is the main view's (B711, B715).
    /// </summary>
    /// <param name="receivers">The frame's linked shadows.</param>
    /// <param name="views">The frame's views.</param>
    /// <param name="into">Each view's decals, each cleared first; the monitors' sized to the frame's monitors.</param>
    internal static void BuildViews(ShadowReceivers receivers, IReadOnlyList<ShadowWorldView> views, ViewDecals into)
    {
        into.World.Clear();
        into.Sky.Clear();
        into.Reflection.Clear();

        int monitors = 0;

        foreach (ShadowWorldView view in views)
        {
            if (view.Kind is ShadowViewKind.Monitor or ShadowViewKind.MonitorReflection)
            {
                monitors = Math.Max(monitors, view.Monitor + 1);
            }
        }

        Size(into.Monitors, monitors);
        Size(into.MonitorReflections, monitors);

        foreach (ShadowWorldView view in views)
        {
            if (DecalsOf(view, into) is { } list)
            {
                receivers.Build(view.Surfaces, view.Displacements, list);
            }
        }
    }

    /// <summary>Trims or grows a list of decal lists to <paramref name="count"/>, each kept list cleared.</summary>
    private static void Size(List<List<ShadowVertex>> lists, int count)
    {
        while (lists.Count > count)
        {
            lists.RemoveAt(lists.Count - 1);
        }

        while (lists.Count < count)
        {
            lists.Add([]);
        }

        foreach (List<ShadowVertex> list in lists)
        {
            list.Clear();
        }
    }

    /// <summary>The list a view cuts its decals into, or null for a water view whose world list is its camera's own (B711).</summary>
    /// <param name="view">The view.</param>
    /// <param name="into">The frame's lists.</param>
    /// <returns>Its list, or null.</returns>
    private static List<ShadowVertex>? DecalsOf(ShadowWorldView view, ViewDecals into) => view.Kind switch
    {
        ShadowViewKind.Main => into.World,
        ShadowViewKind.Monitor => into.Monitors[view.Monitor],
        ShadowViewKind.Sky => into.Sky,
        ShadowViewKind.Reflection => into.Reflection,
        ShadowViewKind.MonitorReflection => into.MonitorReflections[view.Monitor],
        _ => null,
    };

    /// <summary>The lists <see cref="BuildViews"/> fills, one a view with surfaces of its own.</summary>
    /// <param name="World">The main view's.</param>
    /// <param name="Monitors">Each monitor's, by its place in <c>DrawMonitors</c>' walk (B715).</param>
    /// <param name="Sky">The 3D sky's.</param>
    /// <param name="Reflection">The water reflection's (B711).</param>
    /// <param name="MonitorReflections">Each monitor camera's water reflection's, by its place (B711, B715).</param>
    internal readonly record struct ViewDecals(
        List<ShadowVertex> World, List<List<ShadowVertex>> Monitors, List<ShadowVertex> Sky, List<ShadowVertex> Reflection,
        List<List<ShadowVertex>> MonitorReflections);

    /// <summary>The frame's shadow entities, asked of the posed model set — its bounds, cast types and falloff biases.</summary>
    /// <param name="drawn">What the moment draws.</param>
    /// <param name="players">The players at the tick; null when none were sampled.</param>
    /// <param name="context">The local player and the clock, for a NextBot's shadow type.</param>
    /// <returns>The entities, valid until the next call.</returns>
    internal IReadOnlyList<ShadowEntity> Gather(
        IReadOnlyList<SceneProp> drawn, IReadOnlyList<ScenePlayer>? players, ShadowGatherContext context = default)
    {
        _players.Clear();

        foreach (ScenePlayer player in players ?? [])
        {
            _players.Add(player.EntityIndex);
        }

        _isPlayer ??= _players.Contains;
        _bounds ??= models.RenderBounds;
        _animates ??= models.AnimatesShadow;
        _falloffBias ??= models.ShadowFalloffBias;
        _physics ??= models.SimulatedShadow;
        _animation ??= models.ShadowAnimation;
        _place ??= models.PlaceOf;
        _parentOf ??= models.ParentOf;
        _gather.Gather(drawn, _isPlayer, _bounds, _animates, _falloffBias, _physics, _animation, _place, _parentOf, context, _entities);
        return _entities;
    }

    /// <summary>
    /// The local player — `C_BasePlayer::GetLocalPlayer()`, the recorder, or SourceTV's own client on a SourceTV demo — and
    /// the clock at the tick.
    /// </summary>
    private static ShadowGatherContext ContextOf(in ShadowStep step)
    {
        Vector3? local = null;

        if (step.Host?.LocalPlayer is { } recorder)
        {
            foreach (ScenePlayer player in step.Players ?? [])
            {
                if (player.EntityIndex == recorder)
                {
                    local = new Vector3(player.X, player.Y, player.Z);
                    break;
                }
            }
        }

        return new ShadowGatherContext(
            local, step.Tick * (double)(step.Host?.IntervalPerTick ?? 0f), RenderToTextureOff: !step.Enabled, Blobby: step.Blobby);
    }

    /// <summary>`SetPixelShaderConstantGammaToLinear`: a colour byte as the shader's linear constant, `pow( c, 2.2 )`.</summary>
    private static float Linear(byte value) => MathF.Pow(value / 255f, 2.2f);

    private ShadowReceivers ReceiversOf(LoadedMap loaded, DecalWorld world, Content.Bsp.BspLeafTree tree)
    {
        if (_receivers is { } held && ReferenceEquals(held.Map, loaded) && held.Receivers is { } built)
        {
            return built;
        }

        IReadOnlyList<MapTexture?> textures = loaded.Assets?.Textures ?? [];
        ShadowReceivers receivers = ShadowReceivers.ForMap(
            tree,
            world,
            loaded.Level.Surfaces,
            texdata => texdata >= 0 && texdata < textures.Count ? ShadowReceivers.MaterialBits(textures[texdata]) : SurfaceShadowBits.None);

        _receivers = (loaded, receivers);
        return receivers;
    }
}
