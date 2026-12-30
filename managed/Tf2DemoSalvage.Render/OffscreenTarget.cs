using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;
using Silk.NET.DXGI;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Render;

/// <summary>
/// A render target in memory, with the pixels readable back on the CPU.
/// </summary>
/// <remarks>
/// **This is what makes rendering testable.** Draw into a texture, copy it to a staging resource,
/// read the bytes: "a dot appears at this pixel" becomes an exact assertion instead of something a
/// person squints at. No window, no swap chain, no desktop — so it runs anywhere the ordinary unit
/// tests do.
///
/// It lives in the application rather than the test project because it needs the same Direct3D
/// types the renderer does, and because a debugging session benefits from being able to dump a
/// frame without a display attached.
///
/// **Falls back to WARP**, Direct3D's software rasteriser, when no hardware adapter answers. That
/// is what lets these tests run on a CI runner, and WARP is a reference implementation — a
/// difference between it and a GPU is a bug worth knowing about, not noise to design around.
/// </remarks>
internal sealed unsafe class OffscreenTarget : IDisposable
{
    private readonly int _width;
    private readonly int _height;

    private ComPtr<ID3D11Device> _device;
    private ComPtr<ID3D11DeviceContext> _context;
    private ComPtr<ID3D11Texture2D> _texture;
    private ComPtr<ID3D11Texture2D> _staging;
    private ComPtr<ID3D11Texture2D> _depthTexture;
    private ComPtr<ID3D11DepthStencilView> _depthView;
    private ComPtr<ID3D11RenderTargetView> _view;
    private PointRenderer? _points;
    private WorldRenderer? _world;

    /// <summary>The factory this hands to WorldRenderer, so an offscreen draw logs like an onscreen one.</summary>
    private readonly ILoggerFactory _loggers;

    private OffscreenTarget(
        ILoggerFactory loggers,
        int width,
        int height,
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        ComPtr<ID3D11Texture2D> texture,
        ComPtr<ID3D11Texture2D> staging,
        ComPtr<ID3D11RenderTargetView> view,
        ComPtr<ID3D11Texture2D> depthTexture,
        ComPtr<ID3D11DepthStencilView> depthView)
    {
        _loggers = loggers;
        _width = width;
        _height = height;
        _device = device;
        _context = context;
        _texture = texture;
        _staging = staging;
        _view = view;
        _depthTexture = depthTexture;
        _depthView = depthView;
    }

    /// <summary>Creates a target, or returns null if no Direct3D 11 device can be made at all.</summary>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="loggers">
    /// Where the renderer this drives reports what it drew, or <c>null</c> for none. **Optional
    /// with a null-object default rather than required (D83)**, because every caller is a test that
    /// wants a picture and not a log — making it required would have edited fifty test call sites
    /// to pass something none of them reads.
    /// </param>
    /// <returns>The target, or <c>null</c> when even WARP is unavailable.</returns>
    /// <remarks>
    /// Null rather than an exception because "this machine has no Direct3D" is a reason to skip a
    /// test, not to fail one. A missing GPU is a property of the machine; a wrongly drawn pixel is
    /// a property of the code.
    /// </remarks>
    public static OffscreenTarget? TryCreate(
        int width, int height, ILoggerFactory? loggers = null)
    {
        if (!Direct3DApi.IsAvailable)
        {
            return null;
        }

        // The process's one copy, shared with `Device3D` and never unloaded (B402). This type is
        // built 34 times across the render suite, and `D3D11.GetApi` loads the library afresh on
        // every call, so a per-target handle was both a leak and, when released, the crash.
        D3D11 d3d = Direct3DApi.Api;

        ComPtr<ID3D11Device> device = default;
        ComPtr<ID3D11DeviceContext> context = default;

        // Hardware first, then WARP. WARP is a full software implementation of the same feature
        // levels, so the same assertions hold on a machine with no adapter.
        // `TF2VIEW_WARP` here too, so one test can be run as a machine with no GPU runs it.
        // PreventInternalThreadingOptimizations: a card's driver makes no threads of its own, one of which is taken to put a better build of a shader in
        // its first one's place, so one draw is one picture however often it is drawn (B1268). Only here: the viewer's device keeps the driver's
        // threads. Not for WARP, which never differed and would rasterize on this one thread.
        foreach (D3DDriverType driver in Device3D.SoftwareRasteriserWanted ? [D3DDriverType.Warp] : new[] { D3DDriverType.Hardware, D3DDriverType.Warp })
        {
            int result = d3d.CreateDevice(
                default(ComPtr<IDXGIAdapter>),
                driver,
                0,
                driver == D3DDriverType.Hardware ? (uint)CreateDeviceFlag.PreventInternalThreadingOptimizations : 0u,
                null,
                0u,
                D3D11.SdkVersion,
                ref device,
                null,
                ref context);

            if (result >= 0)
            {
                return Build(
                    loggers ?? NullLoggerFactory.Instance, width, height, device, context);
            }
        }

        // No `d3d.Dispose()` here either: the instance is shared and outlives this failure.
        return null;
    }

    /// <summary>A pass profiler over this target's device, for its own tests.</summary>
    internal PassProfiler CreatePassProfiler() => PassProfiler.Create(_device);

    /// <summary>The immediate context the profiler's marks are issued on.</summary>
    internal ComPtr<ID3D11DeviceContext> Context => _context;

    /// <summary>Playback time handed to material proxies, which are functions of it.</summary>
    /// <remarks>
    /// Settable here so a test can draw the same geometry at two times and compare — which is the
    /// only way to observe a proxy from outside, since its whole effect is that the picture differs
    /// between them.
    /// </remarks>
    public double Seconds { get; set; }

    /// <summary>The shader API's `CurrentTime()` (B916), or null for <see cref="Seconds"/>: set apart so a test can tell the two clocks' readers apart.</summary>
    public double? ShaderSeconds { get; set; }

    /// <summary>The scroll constant the last water surface uploaded (B916 review 6), or zeros before any.</summary>
    internal (float, float, float, float) WaterScrollWritten => _world?.WaterScrollWritten ?? default;

    /// <summary>
    /// Draws world geometry through the real world shader, for tests with no screen.
    /// </summary>
    /// <param name="vertices">Triangle corners in world coordinates.</param>
    /// <param name="batches">Material runs.</param>
    /// <param name="matrix">Camera matrix, sixteen floats row major.</param>
    /// <param name="assets">Textures to bind; the shader clips on their alpha.</param>
    /// <param name="surfaceColours">Draw flat category colours instead of textures.</param>
    /// <param name="detail">Combine each material's detail texture; false renders without.</param>
    /// <param name="bumped">Light bumped surfaces directionally; false uses the flat lightmap.</param>
    /// <param name="decals">Overlay runs, drawn with the world and after its surfaces.</param>
    /// <param name="fullbright">Which <c>mat_fullbright</c> substitution to draw with.</param>
    /// <param name="drawWorld">Whether world surfaces and overlays draw — <c>r_drawworld</c>.</param>
    /// <param name="debug">
    /// Valve's per-surface debug substitutions, so a test can assert on what one of them actually
    /// draws rather than only on the flag reaching the constant buffer.
    /// </param>
    /// <param name="translucent">
    /// Draw the translucent world now; false leaves it for <see cref="DrawTranslucentWorld"/> after a model.
    /// </param>
    /// <param name="fog">The world fog in force, or null for none (B139).</param>
    /// <param name="toneMapScale">
    /// <c>LINEAR_LIGHT_SCALE</c> for this draw only, as <c>Device3D</c> sets it from the exposure under HDR_TYPE_INTEGER;
    /// null keeps the world renderer's own. Restored after the draw, so it never leaks into the next one (B635).
    /// </param>
    /// <param name="heightFog">
    /// A water volume's height fog, as a refraction view sets it (<c>SetWaterView</c>), or null for none (B637). Cleared
    /// after the draw.
    /// </param>
    /// <param name="bicubicLightmap">`r_lightmap_bicubic` for this draw (B679); every draw sets it, so none inherits it.</param>
    /// <param name="filterLightmaps">`mat_filterlightmaps` for this draw (B1084); as above.</param>
    /// <param name="specular">Valve's <c>mat_specular</c> for this draw (B720 part 5 review).</param>
    /// <param name="shotDecals">
    /// The game's decals for this draw, as <c>Device3D</c> uploads them, or none (B803). Every draw sets them, null to none,
    /// so no draw inherits the last one's; the world renderer is this target's own, so no other renderer's are touched.
    /// </param>
    /// <param name="entityDecals">The runs of <paramref name="shotDecals"/>' corners on brush entities, which <see cref="DrawEntityDecals"/> draws.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The renderer's own shader, not a copy of it.** Everything this project invents rather than
    /// reads from Valve - the camera matrix, the category view, the height cut - has no source to
    /// check against, so the only way to know it works is to draw it and look at the pixels. Doing
    /// that offscreen is what makes "look at the pixels" something a test can do.
    ///
    /// The height cut in particular went three rounds of "it does not work" with no way to tell
    /// whether the constant reached the shader, the depth values were wrong, or the key never
    /// arrived.
    /// </remarks>
    public void DrawWorld(
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        float[] matrix,
        MapAssets assets,
        bool surfaceColours = false,
        bool detail = true,
        bool bumped = true,
        IReadOnlyList<WorldBatch>? decals = null,
        Fullbright fullbright = Fullbright.Off,
        bool drawWorld = true,
        DebugModes debug = default,
        bool translucent = true,
        Tf2DemoSalvage.Core.Scene.SceneFog? fog = null,
        float? toneMapScale = null,
        VolumeFog? heightFog = null,
        bool bicubicLightmap = false,
        bool specular = true,
        (IReadOnlyList<WorldVertex> Vertices, IReadOnlyList<WorldBatch> Batches)? shotDecals = null,
        IReadOnlyList<WorldBatch>? entityDecals = null,
        bool filterLightmaps = true)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(assets);

        WorldRenderer world = EnsureWorld();
        world.BicubicLightmap = bicubicLightmap;
        world.FilterLightmaps = filterLightmaps;

        // The constant buffer takes the scale at SetCamera; restored after, so a later draw never inherits it.
        float before = world.LinearLightScale;

        world.LinearLightScale = toneMapScale ?? before;

        try
        {
            world.DrawDetail = detail;
            world.DrawBumped = bumped;
            world.DrawWorld = drawWorld;
            world.Wireframe = Wireframe;
            world.Seconds = Seconds;
            world.ShaderSeconds = ShaderSeconds ?? Seconds;

            // **Textures first, because the shader clips on their alpha.** With none bound the sample
            // returns zero and every fragment is discarded - which reads as "the geometry is wrong".
            world.UploadTextures(_device, _context, assets);
            _uploaded = assets;
            world.UploadGeometry(_device, vertices, batches);
            world.Overlays = decals ?? [];
            world.UploadShotDecals(_device, _context, shotDecals?.Vertices ?? [], shotDecals?.Batches ?? [], entityDecals ?? []);
            world.SetCamera(
                _device, _context, matrix, surfaceColours, specular, fullbright,
                debug, fog: fog);

            if (heightFog is { } volume)
            {
                world.SetWaterView(_context, HeightClip.None, volume);
            }

            // What a later DrawTranslucentWorld puts back: a model drawn between leaves its own camera constants. The
            // matrix is copied, so a caller reusing its array cannot move the camera after the fact.
            float drawnScale = world.LinearLightScale;
            float[] drawnMatrix = (float[])matrix.Clone();

            // The water view too (B637 review): DrawWorld's `finally` clears it, so a later translucent draw would otherwise
            // run with no height fog. It is cleared again after that draw (`ClearWorldWaterView`).
            _worldHeightFog = heightFog;
            _reapplyWorldCamera = () =>
            {
                world.LinearLightScale = drawnScale;
                world.SetCamera(_device, _context, drawnMatrix, surfaceColours, specular, fullbright, debug, fog: fog);

                if (heightFog is { } again)
                {
                    world.SetWaterView(_context, HeightClip.None, again);
                }
            };

            Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);

            _context.RSSetViewports(1, in viewport);
            _context.ClearDepthStencilView(_depthView, (uint)ClearFlag.Depth, 1f, 0);
            _context.OMSetRenderTarget(_view, _depthView);

            world.Draw(_context);

            if (translucent)
            {
                world.DrawTranslucentWorld(_context);
            }
        }
        finally
        {
            world.LinearLightScale = before;

            if (heightFog is not null)
            {
                world.SetWaterView(_context, HeightClip.None);
            }
        }
    }

    /// <summary>
    /// Draws one caster into each of a frame's shadow cells and hands the frame's world decals over, as
    /// <c>Device3D</c>'s atlas pass does (B702); a <see cref="DrawWorld"/> after it draws the world's shadows.
    /// </summary>
    /// <param name="frame">The shadows.</param>
    /// <param name="vertices">The caster's triangles, in its own space.</param>
    /// <param name="batches">Its runs.</param>
    /// <param name="model">Its model matrix.</param>
    /// <param name="assets">The materials, uploaded first: the opaque caster draws with the flat white they bring.</param>
    /// <param name="shadowLod">The caster's shadow LOD, with the same runs; null for a caster without one.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public void DrawShadowAtlas(
        Scene.ProjectedShadows.ShadowFrame frame,
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        float[] model,
        MapAssets assets,
        IReadOnlyList<WorldVertex>? shadowLod = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(assets);

        const string Caster = "offscreen/caster.mdl";

        WorldRenderer world = EnsureWorld();
        Dictionary<string, PackedModel> models = new(StringComparer.Ordinal) { [Caster] = new PackedModel(vertices, new[] { batches }) };

        // The caster's shadow LOD, packed beside it as `EntityModelSet` packs one, when the test gives it one.
        if (shadowLod is not null)
        {
            models[Caster + Scene.PropModels.ShadowLodSuffix] = new PackedModel(shadowLod, new[] { batches });
        }

        world.UploadTextures(_device, _context, assets);
        _uploaded = assets;
        world.ClearModels();
        world.UploadModels(_device, models);
        world.SetShadowBlob(_device, _context, frame.Blob);
        world.UploadShadowDecals(_device, _context, frame);
        world.BeginShadowTextures(_context, frame.Colour);

        foreach (Scene.ProjectedShadows.CastShadow shadow in frame.Casters)
        {
            if (!shadow.Redraw)
            {
                continue;
            }

            world.SetShadowCell(_context, shadow);
            world.DrawShadowModel(_context, new ModelInstance(Caster, model, null, null));
        }

        world.EndShadowTextures(_context);
    }

    /// <summary>Outlines one model over what is drawn, as <c>Device3D</c> does before the viewmodels (B1228).</summary>
    /// <param name="draw">The outline; its entities are not asked, the model is each one's.</param>
    /// <param name="vertices">The model's triangles.</param>
    /// <param name="camera">The view's matrix.</param>
    /// <param name="assets">The materials, uploaded first.</param>
    public void DrawGlow(Scene.GlowDraw draw, IReadOnlyList<WorldVertex> vertices, float[] camera, MapAssets assets)
    {
        const string Model = "offscreen/glowing.mdl";

        WorldRenderer world = EnsureWorld();

        world.UploadTextures(_device, _context, assets);
        _uploaded = assets;
        world.ClearModels();
        world.UploadModels(_device, new Dictionary<string, PackedModel>(StringComparer.Ordinal)
        {
            [Model] = new PackedModel(vertices, new[] { new[] { new WorldBatch(0, 0, vertices.Count) } }),
        });

        Dictionary<int, List<ModelInstance>> instances = [];

        foreach (int entity in draw.Entities)
        {
            instances[entity] = [new(Model, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f], null, null)];
        }

        world.DrawGlows(_context, [draw], instances, camera, GammaView(), _width, _height);
        _context.OMSetRenderTarget(_view, _depthView);
    }

    /// <summary>The last <see cref="DrawWorld"/>'s decals on brush entities, over what is drawn and with its camera.</summary>
    public void DrawEntityDecals() => EnsureWorld().DrawEntityDecals(_context);

    /// <summary>
    /// The shadow decals on brush entities from the last <see cref="DrawShadowAtlas"/>, over what <see cref="DrawWorld"/> drew
    /// last and with its camera — the viewer's draw after its opaque models and their entity decals.
    /// </summary>
    public void DrawEntityShadows() => EnsureWorld().DrawEntityShadows(_context);

    /// <summary>
    /// The last <see cref="DrawWorld"/>'s runs drawn again as the 3D sky room, through its camera and over what it drew —
    /// <c>WorldRenderer.DrawSky</c>, the viewer's sky pass, with the sky's shadow decals from the last
    /// <see cref="DrawShadowAtlas"/>. Depth is cleared, colour is not.
    /// </summary>
    /// <param name="batches">The room's runs.</param>
    public void DrawSkyRoom(IReadOnlyList<WorldBatch> batches)
    {
        WorldRenderer world = EnsureWorld();
        Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);

        _context.RSSetViewports(1, in viewport);
        _context.ClearDepthStencilView(_depthView, (uint)ClearFlag.Depth, 1f, 0);
        _context.OMSetRenderTarget(_view, _depthView);
        world.SkyBatches = batches;

        try
        {
            world.DrawSky(_context);
        }
        finally
        {
            world.SkyBatches = [];
        }
    }

    /// <summary>
    /// The last <see cref="DrawWorld"/>'s geometry drawn as a monitor view into <c>_rt_Camera</c> through the same camera —
    /// <c>WorldRenderer.DrawMonitor</c>, with no sky and no entities — and this target bound again after.
    /// </summary>
    /// <param name="matrix">The monitor's camera.</param>
    /// <param name="water">
    /// The monitor camera's own water views, drawn first into the global water targets (B711), its camera filled from
    /// <paramref name="matrix"/> and its frame the monitor's target; null for a simple view.
    /// </param>
    /// <remarks>No material binds <c>_rt_Camera</c> here: the monitor view runs regardless, as the engine's does (B737).</remarks>
    public void DrawMonitorWorld(float[] matrix, WaterDraw? water = null)
    {
        WorldRenderer world = EnsureWorld();

        world.DrawMonitor(
            _context, matrix, null, null, static () => false, () => _context.OMSetRenderTarget(_view, _depthView),
            water: water is null ? null : water with { Camera = matrix, Frame = world.CameraFrame });
    }

    /// <summary>How many monitor views have drawn on this target (B737).</summary>
    public int MonitorViewsDrawn => _world?.MonitorViewsDrawn ?? 0;

    /// <summary>Whether the monitor frame, read as a monitor's water plan reads it, holds a target and a depth buffer.</summary>
    internal (bool Target, bool Depth) CameraFrameHandles()
    {
        WaterFrameTarget frame = EnsureWorld().CameraFrame;

        return (frame.Target.Handle is not null, frame.Depth.Handle is not null);
    }

    /// <summary>How many shadow decal corners the world pass has drawn on this target, ever.</summary>
    public long ShadowDecalCornersDrawn => _world?.ShadowDecalCornersDrawn ?? 0;

    /// <summary>Draws a map's 2D skybox around the camera, as the viewer's sky pass does (B461).</summary>
    /// <param name="assets">The map, whose <c>SkyFaces</c> are drawn.</param>
    /// <param name="camera">The view.</param>
    /// <param name="linearLightScale"><c>LINEAR_LIGHT_SCALE</c>.</param>
    /// <returns>False when the map's sky did not load.</returns>
    internal bool DrawSky(MapAssets assets, FreeCamera camera, float linearLightScale = 1f)
    {
        ArgumentNullException.ThrowIfNull(assets);

        return DrawSky(assets.SkyFaces, camera, linearLightScale);
    }

    /// <summary><see cref="DrawSky(MapAssets, FreeCamera, float)"/> over six faces of the caller's.</summary>
    /// <param name="faces">The faces, in the sky's order.</param>
    /// <param name="camera">The view.</param>
    /// <param name="linearLightScale"><c>LINEAR_LIGHT_SCALE</c>.</param>
    /// <returns>False when there are not six.</returns>
    internal bool DrawSky(IReadOnlyList<MapTexture?> faces, FreeCamera camera, float linearLightScale = 1f)
    {
        ArgumentNullException.ThrowIfNull(faces);
        ArgumentNullException.ThrowIfNull(camera);

        if (faces.Count != SkyboxGeometry.Faces)
        {
            return false;
        }

        using SkyboxRenderer sky = SkyboxRenderer.Create(_device);
        List<ComPtr<ID3D11ShaderResourceView>> held = [];

        sky.UploadFaces(_device, _context, faces, held);

        Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);

        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_view, _depthView);
        sky.Draw(_device, _context, camera.Origin, camera.ToMatrix(), camera.FarZ, linearLightScale);

        foreach (ComPtr<ID3D11ShaderResourceView> view in held)
        {
            view.Dispose();
        }

        return true;
    }

    /// <summary><c>LINEAR_LIGHT_SCALE</c> for the sprites this target draws, one until a caller sets it.</summary>
    /// <remarks>
    /// A plain value: this target is the test and debugging harness, and no production view draws through it
    /// (monitors render through <c>Device3D</c>). A caller that wants the main view's exposure passes it here.
    /// **Not folded with the world's scale** (<see cref="DrawWorld"/>'s <c>toneMapScale</c>): this one persists for every
    /// later sprite draw by design, and the world renderer's own is pushed and popped by its water views, so one setting
    /// for both would change what the sprite and water tests draw.
    /// </remarks>
    internal float ToneMapScale { get; set; } = 1f;

    /// <summary>The world renderer's own tone-map scale as it stands (water views push and pop it), one before any draw.</summary>
    internal float WorldLinearLightScale => _world?.LinearLightScale ?? 1f;

    /// <summary>The scale the world's constants last carried to the GPU, one before any draw (B636, B243).</summary>
    internal float WorldUploadedLinearLightScale => _world?.UploadedLinearLightScale ?? 1f;

    /// <summary>Sets the frame's <c>LINEAR_LIGHT_SCALE</c> through the call <c>Device3D.DrawFrame</c> makes (B636).</summary>
    /// <param name="scale">The scale.</param>
    internal void SetToneMappingScaleLinear(float scale) => EnsureWorld().SetToneMappingScaleLinear(_context, scale);

    /// <summary>
    /// The last <see cref="DrawWorld"/>'s geometry drawn again under the constants as they stand, with no camera upload: a
    /// still camera's frame, whose camera <c>Device3D</c> does not send again (B636). Depth is cleared, colour is not.
    /// </summary>
    internal void RedrawWorld()
    {
        WorldRenderer world = EnsureWorld();
        Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);

        _context.RSSetViewports(1, in viewport);
        _context.ClearDepthStencilView(_depthView, (uint)ClearFlag.Depth, 1f, 0);
        _context.OMSetRenderTarget(_view, _depthView);
        world.Draw(_context);
    }

    /// <summary>Draws the world through its water views first, as <c>DrawWorldAndEntities</c> does (B62).</summary>
    /// <param name="vertices">Triangle corners in world coordinates.</param>
    /// <param name="batches">Material runs.</param>
    /// <param name="camera">The main view.</param>
    /// <param name="assets">The map's materials.</param>
    /// <param name="frame">The views; its matrices are filled from <paramref name="camera"/> here.</param>
    /// <param name="hdr">The HDR type to draw under in place of the map's own, or null for the map's.</param>
    /// <param name="toneMapScale">The frame's tone-map scale to draw at, or null to keep the world's as it stands.</param>
    /// <returns>How many water batches drew each pass.</returns>
    public (int Expensive, int Cheap, int Plain) DrawWaterWorld(
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        FreeCamera camera,
        MapAssets assets,
        WaterDraw frame,
        Content.Bsp.HdrType? hdr = null,
        float? toneMapScale = null)
    {
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(frame);

        float[] matrix = camera.ToMatrix();
        ((float X, float Y, float Z) origin, (float Pitch, float Yaw, float Roll) angles) =
            WaterViews.Reflect(camera.Origin, camera.Angles, frame.WaterHeight);
        FreeCamera reflected = new()
        {
            Origin = origin,
            Angles = angles,
            FieldOfView = camera.FieldOfView,
            NearZ = camera.NearZ,
            FarZ = camera.FarZ,
            Aspect = camera.Aspect,
        };

        WorldRenderer world = EnsureWorld();

        world.Seconds = Seconds;
        world.ShaderSeconds = ShaderSeconds ?? Seconds;
        world.UploadTextures(_device, _context, assets);
        _uploaded = assets;
        world.HdrType = hdr ?? assets.Hdr;
        world.WaterLod = assets.WaterLod ?? new WaterLodSession().Current;
        world.UploadGeometry(_device, vertices, batches);
        world.Overlays = [];

        float before = world.LinearLightScale;

        world.LinearLightScale = toneMapScale ?? before;

        // The main view this draw ends on is what a later DrawTranslucentWorld or DrawTranslucentLeaf puts back, not an
        // older DrawWorld's (B635 review). Captured BEFORE the water views on purpose: they push their own scale and pop
        // it, so the value now, before they run, is the main view's.
        float mainScale = world.LinearLightScale;

        _worldHeightFog = null;
        _reapplyWorldCamera = () =>
        {
            world.LinearLightScale = mainScale;
            world.SetCamera(_device, _context, matrix);
        };

        Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);
        WaterDraw draw = frame with
        {
            Camera = matrix,
            ReflectedCamera = reflected.ToMatrix(),
            Frame = new WaterFrameTarget(_view, _depthView, _width, _height),
        };

        try
        {
            world.DrawWaterViews(
                _context,
                draw,
                () =>
                {
                    _context.RSSetViewports(1, in viewport);
                    _context.OMSetRenderTarget(_view, _depthView);
                    world.SetCamera(_device, _context, matrix);
                });

            // The main view clears depth only (VIEW_CLEAR_DEPTH), so what it does not draw keeps the frame's colour.
            _context.ClearDepthStencilView(_depthView, (uint)ClearFlag.Depth, 1f, 0);
            world.Draw(_context);
            world.DrawTranslucentWorld(_context);
            world.DrawWaterIntersection(_context, draw);

            return world.WaterDraws;
        }
        finally
        {
            world.LinearLightScale = before;
        }
    }

    /// <summary>The simple main view's start as <c>Device3D</c> begins it, over what this target already holds (the 3D sky's place).</summary>
    /// <param name="draws">The view's draw flags.</param>
    /// <param name="fogClear">The eye-in-volume fog clear, or null.</param>
    internal void BeginSimpleView(ViewDraws draws, (float Red, float Green, float Blue)? fogClear) =>
        EnsureWorld().BeginSimpleView(_context, _view, draws, fogClear);

    /// <summary>How many water batches drew each pass since the last <see cref="DrawWaterWorld"/> reset them.</summary>
    internal (int Expensive, int Cheap, int Plain) WorldWaterDraws => EnsureWorld().WaterDraws;

    /// <summary>The world renderer's draw flags as they stand.</summary>
    internal ViewDraws WorldViewDraws => EnsureWorld().ViewDraws;

    /// <summary>A pixel of the water reflection or refraction target, as stored.</summary>
    /// <param name="refraction">The refraction target, else the reflection.</param>
    /// <param name="x">Column.</param>
    /// <param name="y">Row.</param>
    /// <returns>Red, green and blue.</returns>
    public (int Red, int Green, int Blue) WaterTargetPixel(bool refraction, int x, int y) =>
        (EnsureWorld()).WaterTargetPixel(_context, refraction, x, y);

    /// <summary>The assets whose textures the renderer holds now.</summary>
    private MapAssets? _uploaded;

    /// <summary>The last <see cref="DrawWorld"/>'s camera, tone-map scale and water view, set again; null before any.</summary>
    private Action? _reapplyWorldCamera;

    /// <summary>The last <see cref="DrawWorld"/>'s height fog, which <see cref="_reapplyWorldCamera"/> sets again; null for none.</summary>
    private VolumeFog? _worldHeightFog;

    /// <summary>Clears the water view a reapplied camera set, as <see cref="DrawWorld"/>'s own <c>finally</c> does.</summary>
    private void ClearWorldWaterView(WorldRenderer world)
    {
        if (_worldHeightFog is not null)
        {
            world.SetWaterView(_context, HeightClip.None);
        }
    }

    /// <summary>The translucent world of the last <see cref="DrawWorld"/>, drawn now — after a model, as the engine does (B426).</summary>
    /// <remarks>
    /// **Under that DrawWorld's camera and tone-map scale, not the last model's** (B635): the constant buffer keeps whatever
    /// the last <c>SetCamera</c> wrote, so a model drawn in between left its own scale on the world's glass. Production does
    /// the same with <c>ReapplyCamera</c>. The renderer's own scale is put back afterwards.
    /// </remarks>
    public void DrawTranslucentWorld()
    {
        if (_world is not { } world)
        {
            return;
        }

        float before = world.LinearLightScale;

        try
        {
            _reapplyWorldCamera?.Invoke();
            world.DrawTranslucentWorld(_context);
        }
        finally
        {
            world.LinearLightScale = before;
            ClearWorldWaterView(world);
        }
    }

    /// <summary>Hands the renderer the last <see cref="DrawWorld"/>'s translucent runs by leaf place (B426).</summary>
    /// <param name="leaves">The runs, over that world's vertices.</param>
    public void SetTranslucentLeaves(TranslucentLeafRuns? leaves)
    {
        if (_world is not null)
        {
            _world.TranslucentLeaves = leaves;
        }
    }

    /// <summary>One leaf place's translucent world runs, drawn now — the interleave's world step (B426).</summary>
    /// <param name="position">The leaf's place.</param>
    /// <remarks>Under the last world draw's camera and scale, as <see cref="DrawTranslucentWorld"/> is (B635 review).</remarks>
    public void DrawTranslucentLeaf(int position)
    {
        if (_world is not { } world)
        {
            return;
        }

        float before = world.LinearLightScale;

        try
        {
            _reapplyWorldCamera?.Invoke();
            world.DrawTranslucentLeaf(_context, position);
        }
        finally
        {
            world.LinearLightScale = before;
            ClearWorldWaterView(world);
        }
    }

    private DetailSpriteRenderer? _detail;
    private ComPtr<ID3D11ShaderResourceView> _detailSheet;

    /// <summary>Draws a run of detail sprite quads through the real sprite pass — the interleave's detail step (B434).</summary>
    /// <param name="corners">Every quad, six corners each.</param>
    /// <param name="sheet">The sprite sheet.</param>
    /// <param name="camera">The view-projection matrix.</param>
    /// <param name="firstQuad">The first quad to draw.</param>
    /// <param name="quads">How many.</param>
    /// <param name="fog">The fog they stand in, or null for none; the eye is at the world's origin.</param>
    /// <param name="toneMapScale">The view's tone-map scale.</param>
    /// <exception cref="ArgumentNullException">A list or the camera is null.</exception>
    public void DrawDetailSprites(
        IReadOnlyList<DetailSpriteVertex> corners, MapTexture sheet, float[] camera, int firstQuad, int quads,
        Tf2DemoSalvage.Core.Scene.SceneFog? fog = null, float toneMapScale = 1f)
    {
        ArgumentNullException.ThrowIfNull(corners);
        ArgumentNullException.ThrowIfNull(camera);

        _detail ??= DetailSpriteRenderer.Create(_device);

        // Uploaded afresh each call; a test draws a handful.
        _detailSheet.Dispose();
        _detailSheet = WorldRenderer.UploadTexture(_device, _context, sheet);

        _detail.SetSheet(_detailSheet);
        _detail.SetGrass(fog, default, toneMapScale);
        _detail.Upload(_device, _context, corners);
        _detail.Draw(_device, _context, camera, firstQuad * DetailSprites.CornersPerQuad, quads * DetailSprites.CornersPerQuad);
    }

    private DetailSpriteRenderer? _sprites;
    private readonly SceneDepthCopy _sceneDepth = new();
    private ComPtr<ID3D11ShaderResourceView> _spriteSheet;
    private ComPtr<ID3D11ShaderResourceView> _refractNormal;
    private ComPtr<ID3D11ShaderResourceView> _refractTint;
    private ComPtr<ID3D11ShaderResourceView> _cableBump;

    /// <summary>Draws one particle or entity sprite batch with its blend and depth state, as the viewer's particle pass does (B391).</summary>
    /// <param name="batch">The batch.</param>
    /// <param name="camera">The view-projection matrix.</param>
    /// <exception cref="ArgumentNullException">The camera is null.</exception>
    /// <exception cref="ArgumentException">The batch has no sheet.</exception>
    /// <param name="fog">The fog it is drawn in, or null for none.</param>
    /// <param name="toneMapScale">The view's tone-map scale, which shaderapi folds into the fog colour (B653 review).</param>
    public void DrawSprites(ParticleBatch batch, float[] camera, Tf2DemoSalvage.Core.Scene.SceneFog? fog = null, float toneMapScale = 1f)
    {
        ArgumentNullException.ThrowIfNull(camera);

        if (batch.Material.Sheet is not { } sheet)
        {
            throw new ArgumentException("A sprite batch without a sheet draws nothing.", nameof(batch));
        }

        _sprites ??= DetailSpriteRenderer.Create(_device);

        // Uploaded afresh each call; a test draws a handful.
        _spriteSheet.Dispose();
        // A gamma-space material's texture is read as stored: EnableSRGBRead( false ) (B521).
        _spriteSheet = WorldRenderer.UploadTexture(_device, _context, sheet, srgb: !batch.Material.GammaSpace);

        _sprites.SetSheet(_spriteSheet);

        if (batch.Material.Refract is { } refract)
        {
            // UpdateRefractTexture before the draw, as DrawTranslucentRenderables does per renderable (B476).
            ComPtr<ID3D11ShaderResourceView> frame = (EnsureWorld())
                .UpdateRefractTexture(_context, new WaterFrameTarget(_view, _depthView, _width, _height));

            _refractNormal.Dispose();
            _refractNormal = WorldRenderer.UploadTexture(_device, _context, refract.NormalMap, srgb: false);
            _refractTint.Dispose();
            _refractTint = WorldRenderer.UploadTexture(_device, _context, refract.RefractTintTexture);
            _sprites.SetRefract(refract, _refractNormal, frame, _refractTint, fog, toneMapScale: toneMapScale);
        }
        else
        {
            _sprites.SetRefract(null);
        }

        // A `Cable` material's normal map, raw (B478).
        _cableBump.Dispose();
        _cableBump = batch.Material.CableBump is { } bump
            ? WorldRenderer.UploadTexture(_device, _context, bump, srgb: false)
            : default;
        _sprites.SetCableBump(_cableBump);

        // What was drawn before this batch is what it fades against (B1081).
        _sprites.SetSceneDepth(batch.Material.Adds.Feather > 0f ? _sceneDepth.Take(_device, _context, _view) : default);
        _sprites.SetBlend(batch.Material.Blend, batch.Material.ShaderAdds, batch.Material.Overbright);
        _sprites.SetFog(fog, default, toneMapScale);
        _sprites.SetDepth(batch.Material.Depth);

        // The world's tone-map scale, one until a world pass sets one, through the same rule `Device3D` draws by (B378);
        // SpriteCard's `$overbrightfactor` is one for every material that states none (B523). Refract takes none.
        // ParticleSphere writes stored values by the linear scale (B990).
        _sprites.SetColourScale(SpriteLightScale.For(
            batch.Material.GammaSpace && !batch.Material.Adds.Sphere,
            batch.Material.ScalesByToneMap ? ToneMapScale : 1f,
            batch.Material.Overbright));
        _sprites.Upload(_device, _context, batch.Corners);

        if (!batch.Material.GammaSpace)
        {
            _sprites.Draw(_device, _context, camera);
            return;
        }

        // EnableSRGBWrite( false ): the same texture through a view without the curve, so the blend runs on the stored
        // values — as `Device3D` draws it through its own gamma view.
        _context.OMSetRenderTarget(GammaView(), _depthView);
        _sprites.Draw(_device, _context, camera);
        _context.OMSetRenderTarget(_view, _depthView);
    }

    private ComPtr<ID3D11RenderTargetView> _gammaView;

    /// <summary>The target through a view without the sRGB curve, created on first ask.</summary>
    private ComPtr<ID3D11RenderTargetView> GammaView()
    {
        if (_gammaView.Handle is null)
        {
            RenderTargetViewDesc stored = new()
            {
                Format = Format.FormatB8G8R8A8Unorm,
                ViewDimension = RtvDimension.Texture2D,
            };

            SilkMarshal.ThrowHResult(_device.CreateRenderTargetView(_texture, in stored, ref _gammaView));
        }

        return _gammaView;
    }

    /// <summary>How many modulating runs drew without a gamma twin — zero, or the B641 blend is not Valve's.</summary>
    internal int MissingGammaTwins => _world?.MissingGammaTwins ?? 0;

    /// <summary>Whether a gamma run was left open after a draw: always false, or later draws land in the twin.</summary>
    internal bool GammaRunOpen => _world?.GammaRunOpen ?? false;

    /// <summary>The world renderer's owned and mapped gamma twins, for its leak check (B641 review).</summary>
    internal (int Owned, int Mapped) GammaTwinCounts => _world?.GammaTwinCounts ?? (0, 0);

    /// <summary>Unmaps this target's gamma twin, so a modulating run finds none: the fallback's test (B641 review).</summary>
    internal void ForgetGammaTwin() => EnsureWorld().ClearGammaTwin(_view);

    /// <summary>Releases the water targets so the next water read makes them afresh (B641 review).</summary>
    internal void ReleaseWaterTargets() => _world?.ReleaseWaterTargets();

    /// <summary>Whether what is drawn is a main view's, its opaque draws' depth in alpha (B781). Set before the first draw.</summary>
    public bool DepthToAlpha { get; set; }

    /// <summary>`mat_queue_mode 0`'s order of a model's proxies and its draw (<see cref="WorldRenderer.SingleThreaded"/>).</summary>
    public bool SingleThreaded
    {
        get => EnsureWorld().SingleThreaded;
        set => EnsureWorld().SingleThreaded = value;
    }

    /// <summary>The world renderer, created on first ask with this target's gamma twin registered (B641).</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_world))]
    private WorldRenderer EnsureWorld()
    {
        if (_world is null)
        {
            _world = WorldRenderer.Create(_device, _loggers);
            _world.SetGammaTwin(_view, GammaView());
            _world.DepthToAlpha = DepthToAlpha;
        }

        return _world;
    }

    private OcclusionQueries? _occlusion;

    /// <summary>Counts occlusion proxies against the depth already drawn, as the viewer does at the end of its view (B378).</summary>
    /// <param name="proxies">The quads.</param>
    /// <param name="camera">The view-projection matrix.</param>
    /// <returns>For each proxy's key, the pixels that passed the depth test and the pixels on screen.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyDictionary<int, (int Pixels, int Possible)> CountOcclusion(
        IReadOnlyList<PixelVisibilityProxy> proxies, float[] camera)
    {
        ArgumentNullException.ThrowIfNull(proxies);

        _occlusion ??= OcclusionQueries.Create(_device);

        Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);

        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_view, _depthView);
        _occlusion.Issue(_device, _context, proxies, camera);
        WorldRenderer.ResetBlend(_context);

        Dictionary<int, (int Pixels, int Possible)> counts = [];

        foreach (PixelVisibilityProxy proxy in proxies)
        {
            // Waited for: a test has this one frame, where the viewer reads a frame later whatever is there.
            if (_occlusion.Result(_context, proxy.Key, wait: true) is { } counted)
            {
                counts[proxy.Key] = counted;
            }
        }

        return counts;
    }

    /// <summary>Draws one posed model through the model path, offscreen.</summary>
    /// <param name="vertices">The model's triangles, in model space.</param>
    /// <param name="batches">Its runs over those vertices.</param>
    /// <param name="camera">The view-projection matrix.</param>
    /// <param name="model">The model matrix, row-vector, translation in row three.</param>
    /// <param name="assets">The map's materials, which the model's own continue.</param>
    /// <param name="light">The ambient cube reaching it, or null for none.</param>
    /// <param name="bothSides">Draw every face regardless of winding, as <c>$nocull</c> does.</param>
    /// <param name="sun">The sun reaching it, or null for a model in shade.</param>
    /// <param name="fullbright">Which <c>mat_fullbright</c> substitution to apply, if any.</param>
    /// <param name="debug">
    /// The debug views to apply — <c>mat_drawflat</c> and its neighbours. Passing these at all is
    /// what makes B187 testable: a posed model was previously always drawn with them off.
    /// </param>
    /// <param name="phong">
    /// Valve's <c>mat_phong</c>, default 1. Present so a test can remove the specular term and
    /// measure what is left, which is the manipulation B170 turns on.
    /// </param>
    /// <param name="specular">
    /// Valve's <c>mat_specular</c>, default 1 — the baked cubemap reflection. Present for the same
    /// reason as <paramref name="phong"/>: the owner's decisive observation on B170 was made by
    /// toggling exactly this, and a harness that cannot toggle it cannot reproduce the finding.
    /// </param>
    /// <param name="origin">
    /// Where the model stands, for choosing its cubemap. Null takes the model matrix's translation.
    /// Present because a skinned model's placement is in its BONES, so the matrix reads as the map
    /// origin — the condition every earlier offscreen test made impossible by construction, since
    /// each translated its model through the matrix (B170).
    /// </param>
    /// <param name="overrideMaterial">
    /// One VMT path replacing every one of the model's own, or null. Present for the same reason as
    /// <paramref name="phong"/>: a corpse's gold is applied at the bind, so the only instrument that
    /// can see it working is one that renders with and without it and compares pixels (B325).
    /// </param>
    /// <param name="bakedColours">A baked static prop's colour mesh, per vertex, or null (B426).</param>
    /// <param name="surfaceColours">Draw the category view, which shows the vertex colour.</param>
    /// <param name="clearDepth">
    /// Clear depth first; false draws over a <see cref="DrawWorld"/> just made, as a static prop is drawn after
    /// the world and its overlays (B135, B426).
    /// </param>
    /// <param name="locals">The lamps lighting the model, or null (B424's static-plus-dynamic test).</param>
    /// <param name="cloak">What the invisibility proxies bind for the model; nobody cloaked by default.</param>
    /// <param name="bones">Row-major 3x4 bone matrices to skin the vertices by, or null for an unskinned draw.</param>
    /// <param name="flex">Position and normal deltas per vertex, added before skinning, or null (B513).</param>
    /// <param name="flexRange">The slots of <paramref name="flex"/> to send, or null for all (B597).</param>
    /// <param name="sameModel">The previous call drew these same vertices: keep the model and its face buffer (B597).</param>
    /// <param name="toneMapScale"><c>LINEAR_LIGHT_SCALE</c> for this draw only, restored after it; null keeps the renderer's own (B635).</param>
    /// <param name="fog">The fog the camera constants carry, or null for none, so a fogged model draw can be tested.</param>
    /// <param name="bumpMap">Valve's <c>mat_bumpmap</c> for this draw (B720); every draw sets it, so none inherits it.</param>
    /// <param name="eyes">Each eyeball's eye-shader values, by <see cref="WorldBatch.Eyeball"/>, or null (B725).</param>
    /// <param name="mouth">The teeth shader's values, or null for the material's own (B725).</param>
    /// <param name="weaponSkin">The war paint a <c>WeaponSkin</c> material binds as its base, or null (B754).</param>
    /// <param name="heightFog">A water volume's height fog, as a refraction view sets it before its models draw, or null; cleared after.</param>
    /// <param name="modelPath">The model's name: a studio model's path, or a brush entity's <c>*N</c>.</param>
    /// <param name="indices">The vertex each corner of the runs draws (<see cref="PackedModel.Indices"/>), or none.</param>
    /// <param name="facePlanes">A brush entity's stored face planes, as the upload hands them (B803 review 6), or null.</param>
    /// <param name="glow">The entity's <c>ModelGlowColor</c> multiplier (B903), or null for white.</param>
    /// <param name="alpha">The entity's `GetFxBlend() / 255` (B973).</param>
    /// <param name="modulate">The entity's own color, or null for white (B974).</param>
    /// <param name="conditions">What its <c>InvulnLevel</c> and <c>ShieldFalloff</c> write (B991), or null for both at 1.</param>
    /// <param name="pass">Which half of it.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The model path is not the world path and the difference has hidden a defect.** Every
    /// offscreen test so far drew through <see cref="DrawWorld"/>, so nothing exercised
    /// <c>DrawModel</c>'s own texture binding — which bound four slots of five and left the
    /// reflection to whatever the previous draw had left there. That was invisible for as long as
    /// no model material resolved a cubemap, and stopped being invisible the moment one did.
    /// </remarks>
    public void DrawModelPose(
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        float[] camera,
        float[] model,
        MapAssets assets,
        AmbientCube? light = null,
        bool bothSides = false,
        SunLight? sun = null,
        Fullbright fullbright = Fullbright.Off,
        DebugModes debug = default,
        bool phong = true,
        bool specular = true,
        (float X, float Y, float Z)? origin = null,
        string? overrideMaterial = null,
        float[]? bakedColours = null,
        bool surfaceColours = false,
        bool clearDepth = true,
        IReadOnlyList<LocalLight>? locals = null,
        CloakBind cloak = default,
        IReadOnlyList<float[]>? bones = null,
        float[]? flex = null,
        FlexSlots? flexRange = null,
        bool sameModel = false,
        float? toneMapScale = null,
        Tf2DemoSalvage.Core.Scene.SceneFog? fog = null,
        bool bumpMap = true,
        IReadOnlyList<EyeShading>? eyes = null,
        MouthShading? mouth = null,
        WeaponSkin? weaponSkin = null,
        VolumeFog? heightFog = null,
        string modelPath = "offscreen/posed.mdl",
        ReadOnlyMemory<int> indices = default,
        IReadOnlyList<StoredPlane>? facePlanes = null,
        (float Red, float Green, float Blue)? glow = null,
        float alpha = 1f,
        (float Red, float Green, float Blue)? modulate = null,
        ConditionProxies? conditions = null,
        ModelPass pass = ModelPass.EntireModel)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        ArgumentNullException.ThrowIfNull(batches);
        ArgumentNullException.ThrowIfNull(camera);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(modelPath);

        // The model's name — a studio model's path, or a brush entity's `*N` for a test that asks (B788).
        string Posed = modelPath;

        EnsureWorld();
        _world.Seconds = Seconds;
        _world.ShaderSeconds = ShaderSeconds ?? Seconds;
        _world.DrawBumped = bumpMap;
        _world.ModelVertexCap = ModelVertexCap;
        _world.Glint = Glint;
        _world.Wireframe = Wireframe;

        // **Not again for the world's own assets**: an upload releases the world's material classes and
        // its translucent sort, so a DrawTranslucentWorld after this model would draw nothing (B426).
        if (!ReferenceEquals(assets, _uploaded))
        {
            _world.UploadTextures(_device, _context, assets);
            _uploaded = assets;
        }

        // **Cleared first, because this target reuses one NAME for different geometry.** Every other
        // caller maps a model path to fixed vertices for the life of a map, which is what lets the
        // upload skip anything it already holds; here each Render is a different model under
        // `offscreen/posed.mdl`, so without this the second render draws the first one's mesh.
        // `sameModel` is the caller saying the previous call drew these vertices: the model, and what the device
        // keeps for it across frames (its face buffer, B597), stays.
        if (sameModel && _world.ModelBatches(Posed, 0).Count == 0)
        {
            throw new ArgumentException("sameModel needs a previous Render to have uploaded the model.", nameof(sameModel));
        }

        if (!sameModel)
        {
            _world.ClearModels();

            // One model, so its vertices are already its own and its offsets already start at zero —
            // which is exactly the shape a per-model static mesh wants (D86). The offscreen path was
            // always giving the renderer one model's worth; it is only the production path that had to
            // slice a shared pack apart.
            _world.UploadModels(
                _device,
                new Dictionary<string, PackedModel>(StringComparer.Ordinal)
                {
                    [Posed] = new PackedModel(vertices, new[] { batches }) { Indices = indices, FacePlanes = facePlanes },
                });
        }

        // **The debug state is passed rather than defaulted, which is what lets B187 be tested.**
        // This read `SetCamera(_device, _context, camera)` — three arguments against a method whose
        // remaining four are optional — so a posed model was always drawn with the debug views OFF
        // and no test could tell whether the model shader honours them.
        //
        // That is the same omission `Device3D.DrawViewmodels` had, and it is the reason the defect
        // could sit in the viewer with a full offscreen render suite in place: the harness reproduced
        // the bug rather than exposing it.
        // The scale reaches the constant buffer at SetCamera, so it is set for that call alone and put back (B635).
        float before = _world.LinearLightScale;

        _world.LinearLightScale = toneMapScale ?? before;

        try
        {
            _world.SetCamera(
                _device, _context, camera, surfaceColours, specular, fullbright, debug, phong, fog: fog);

            if (heightFog is { } volume)
            {
                _world.SetWaterView(_context, HeightClip.None, volume);
            }

            Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);

            _context.RSSetViewports(1, in viewport);

            if (clearDepth)
            {
                _context.ClearDepthStencilView(_depthView, (uint)ClearFlag.Depth, 1f, 0);
            }

            _context.OMSetRenderTarget(_view, _depthView);

            // A skinned pose: the matrices as production uploads them, and the count the shader skins by.
            if (bones is not null)
            {
                _world.SetBones(_context, bones);
            }

            _world.DrawModel(
                _context, Posed, model, _world.ModelBatches(Posed), light, sun, bones: bones?.Count ?? 0, bothSides: bothSides,
                origin: origin, locals: locals, overrideMaterial: overrideMaterial, bakedColours: bakedColours, cloak: cloak,
                flex: flex, flexRange: flexRange, eyes: eyes, mouth: mouth, weaponSkin: weaponSkin, glow: glow,
                alpha: alpha, modulate: modulate, conditions: conditions, pass: pass);
        }
        finally
        {
            _world.LinearLightScale = before;

            if (heightFog is not null)
            {
                _world.SetWaterView(_context, HeightClip.None);
            }
        }
    }

    /// <summary>Uploads a material table as a map load does, drawing nothing; whether the face shaders are then compiled (B725).</summary>
    /// <param name="assets">The materials.</param>
    /// <returns>Whether <c>VsEye</c> and its pixel shaders exist before any draw.</returns>
    internal bool UploadCompilesFaceShaders(MapAssets assets)
    {
        EnsureWorld();
        _world.UploadTextures(_device, _context, assets);
        _uploaded = assets;
        return _world.EyeShadersCompiled;
    }

    /// <summary>Uploads a material table as a map load does, or only what it appended since, drawing nothing (D283 group D).</summary>
    /// <param name="assets">The materials.</param>
    /// <param name="appended">True for the late tail, <see cref="WorldRenderer.UploadAppendedTextures"/>.</param>
    /// <returns>How many materials the device then holds, the first one's view, and how many full uploads have run.</returns>
    internal (int Materials, nint First, int FullUploads) UploadMaterials(MapAssets assets, bool appended)
    {
        EnsureWorld();

        if (appended)
        {
            _world.UploadAppendedTextures(_device, _context, assets);
        }
        else
        {
            _world.UploadTextures(_device, _context, assets);
        }

        _uploaded = assets;
        return (_world.UploadedMaterials, _world.FirstMaterialView, _world.TextureUploads);
    }

    /// <summary>Sets `mat_picmip` for what goes up after it (<see cref="Picmip"/>, B1262).</summary>
    /// <param name="value">The setting.</param>
    internal void SetPicmip(int? value) => Picmip.Set(_device, value);

    /// <summary>What <see cref="WorldRenderer.SizeOnDevice"/> says.</summary>
    /// <param name="material">The material.</param>
    /// <returns>The size and the count of levels.</returns>
    internal (int Width, int Height, int Levels) SizeOnDevice(int material) => _world?.SizeOnDevice(material) ?? default;

    /// <summary>Every uploaded material's base texture view (<see cref="WorldRenderer.MaterialViews"/>).</summary>
    internal IReadOnlyList<nint> MaterialViews => _world?.MaterialViews ?? [];

    /// <summary>What <see cref="WorldRenderer.ReferencesTo"/> says.</summary>
    /// <param name="material">The material.</param>
    /// <returns>The count, zero with nothing uploaded.</returns>
    internal uint ReferencesTo(int material) => _world?.ReferencesTo(material) ?? 0;

    /// <summary>What <see cref="WorldRenderer.StillShared"/> says.</summary>
    internal int StillShared => _world?.StillShared ?? 0;

    /// <summary>
    /// Draws a model into whatever the renderer has bound right now, under its current camera: a water view's
    /// <c>DrawEntities</c> callback, where <see cref="DrawModelPose"/> would rebind this target's own frame (B663).
    /// </summary>
    /// <param name="vertices">The model's corners.</param>
    /// <param name="batches">Its material runs.</param>
    /// <param name="model">Sixteen floats, row-vector model matrix.</param>
    internal void DrawModelInCurrentView(IReadOnlyList<WorldVertex> vertices, IReadOnlyList<WorldBatch> batches, float[] model)
    {
        // A name per call, never cleared: several models in one view each keep their own geometry.
        string name = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"offscreen/in-view-{_inViewModels++}.mdl");

        WorldRenderer world = EnsureWorld();

        world.UploadModels(
            _device,
            new Dictionary<string, PackedModel>(StringComparer.Ordinal) { [name] = new PackedModel(vertices, new[] { batches }) });
        world.DrawModel(_context, name, model, world.ModelBatches(name));
    }

    /// <summary>How many models <see cref="DrawModelInCurrentView"/> has drawn, for each one's name.</summary>
    private int _inViewModels;

    /// <summary>How many water view snapshots the world renderer has copied (B663).</summary>
    internal int WorldViewSnapshots => EnsureWorld().ViewSnapshots;

    /// <summary>The B597 vertex cap <see cref="DrawModelPose"/> draws under; null, the default, draws whole.</summary>
    internal int? ModelVertexCap { get; set; }

    /// <summary><c>r_glint_alwaysdraw</c> and <c>r_glint_procedural</c> for <see cref="DrawModelPose"/> (B725).</summary>
    internal Scene.GlintSwitches Glint { get; set; }

    /// <summary><c>mat_wireframe</c>'s value for <see cref="DrawModelPose"/> and <see cref="DrawWorld"/>, 0 off (B803).</summary>
    internal int Wireframe { get; set; }

    /// <summary>Draws decals on the model the last <see cref="DrawModelPose"/> drew, as <c>Device3D</c> does after it.</summary>
    /// <param name="vertices">The decal's corners.</param>
    /// <param name="batches">One run per decal material, into <paramref name="vertices"/>.</param>
    /// <param name="light">The cube the decals are lit by, or null (B642).</param>
    /// <param name="sun">The sun reaching them, or null.</param>
    /// <param name="locals">The lamps reaching them, or null.</param>
    /// <exception cref="InvalidOperationException">No model has been drawn.</exception>
    internal void DrawPosedModelDecals(
        IReadOnlyList<WorldVertex> vertices,
        IReadOnlyList<WorldBatch> batches,
        AmbientCube? light = null,
        SunLight? sun = null,
        IReadOnlyList<LocalLight>? locals = null)
    {
        WorldRenderer world =
            _world ?? throw new InvalidOperationException("DrawModelPose first: the decals draw with its camera and materials.");

        // The cap as it is now, so one set between the model and its decals is the one they draw under.
        world.ModelVertexCap = ModelVertexCap;
        world.DrawModelDecals(_device, _context, vertices, batches, 0, light, sun, locals);
    }

    /// <summary>How long <see cref="InputVertices"/> waits on the GPU before it gives up.</summary>
    private const long InputVerticesTimeoutSeconds = 5;

    /// <summary>The vertices the input assembler read while <paramref name="draw"/> ran, by a pipeline statistics query.</summary>
    /// <param name="draw">The draws to count.</param>
    /// <returns><c>IAVertices</c>: what the GPU was actually handed, which no counter on the CPU side can stand in for.</returns>
    internal ulong InputVertices(Action draw)
    {
        ArgumentNullException.ThrowIfNull(draw);

        ComPtr<ID3D11Query> query = default;
        QueryDesc description = new() { Query = Query.PipelineStatistics };

        SilkMarshal.ThrowHResult(_device.CreateQuery(in description, ref query));

        try
        {
            _context.Begin((ID3D11Asynchronous*)query.Handle);
            draw();
            _context.End((ID3D11Asynchronous*)query.Handle);

            QueryDataPipelineStatistics statistics = default;
            int result;
            long deadline = Stopwatch.GetTimestamp() + (InputVerticesTimeoutSeconds * Stopwatch.Frequency);

            // Flushing, and synchronised on the answer: S_FALSE until the GPU has finished the draws. Bounded, so a GPU
            // that never answers fails the test rather than spinning it forever.
            do
            {
                result = _context.GetData(
                    (ID3D11Asynchronous*)query.Handle, &statistics, (uint)sizeof(QueryDataPipelineStatistics), 0u);
                SilkMarshal.ThrowHResult(result);

                if (result != 0 && Stopwatch.GetTimestamp() > deadline)
                {
                    throw new TimeoutException(
                        $"The pipeline statistics query (IAVertices) had no answer after {InputVerticesTimeoutSeconds} s.");
                }
            }
            while (result != 0);

            return statistics.IAVertices;
        }
        finally
        {
            query.Dispose();
        }
    }

    /// <summary>Draws a screen overlay over what this target holds, as <c>Device3D</c> does after the world.</summary>
    /// <param name="overlay">The overlay material.</param>
    /// <param name="seconds">`curtime`, for its proxies.</param>
    /// <param name="underwater">Whether it is the under-water overlay's slot rather than the player's.</param>
    /// <returns>Whether anything was drawn.</returns>
    public bool DrawScreenOverlay(ScreenOverlayMaterial overlay, double seconds, bool underwater = false)
    {
        EnsureWorld();

        Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);

        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_view, _depthView);

        return _world.DrawScreenOverlay(_context, overlay, seconds, underwater);
    }

    private BloomRenderer? _bloom;

    private VguiRenderer? _vgui;

    /// <summary>Draws a VGUI draw list over what this target holds, through the HUD's own renderer and shader.</summary>
    /// <param name="list">The quads.</param>
    /// <param name="resolve">A material name to its texture.</param>
    public void DrawVgui(VguiDrawList list, Func<string, MapTexture?> resolve)
    {
        ArgumentNullException.ThrowIfNull(list);

        _vgui ??= VguiRenderer.Create(_device, _context);

        // Only a list that marks a refract update has a use for the world's shaders.
        bool refracts = System.Linq.Enumerable.Any(list.Models, static model => model.UpdatesRefract);

        if (refracts)
        {
            EnsureWorld();
        }

        Viewport viewport = new(0f, 0f, _width, _height, 0f, 1f);

        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_view, default);

        _vgui.Draw(_device, _context, list, resolve, _width, _height, world: refracts ? _world : null);
    }

    /// <summary>Blooms what this target holds, as <c>Device3D</c> does before the HUD (B514).</summary>
    /// <param name="amount">The vertical blur's <c>$bloomamount</c>.</param>
    /// <param name="correction">The map's color tables (B1253); null for none.</param>
    public void DrawBloom(float amount, Tf2DemoSalvage.Scene.ColorCorrectionDraw? correction = null)
    {
        RenderTargetViewDesc gamma = new()
        {
            Format = Format.FormatB8G8R8A8Unorm,
            ViewDimension = RtvDimension.Texture2D,
        };

        ComPtr<ID3D11RenderTargetView> gammaView = default;
        SilkMarshal.ThrowHResult(_device.CreateRenderTargetView(_texture, in gamma, ref gammaView));

        try
        {
            _bloom ??= BloomRenderer.Create(_device);
            _bloom.Draw(_device, _context, _texture, gammaView, _width, _height, amount, correction ?? Tf2DemoSalvage.Scene.ColorCorrectionDraw.None);
        }
        finally
        {
            gammaView.Dispose();
        }
    }

    /// <summary>A war paint plan composited on this device and read back (B754): the GPU's answer for the CPU reference.</summary>
    /// <param name="plan">The plan.</param>
    /// <param name="source">The source textures by name.</param>
    /// <returns>The composite's RGBA8 texels, sRGB-encoded, or null where it failed.</returns>
    internal byte[]? Composite(Tf2DemoSalvage.Content.Assets.CompositorPlan plan, Func<string, MapTexture?> source) =>
        Composite(plan, source, out _);

    /// <summary><see cref="Composite(Tf2DemoSalvage.Content.Assets.CompositorPlan, Func{string, MapTexture?})"/>, and how many mips it has.</summary>
    internal byte[]? Composite(Tf2DemoSalvage.Content.Assets.CompositorPlan plan, Func<string, MapTexture?> source, out int levels)
    {
        using CompositorRenderer compositor = CompositorRenderer.Create(_device);
        return compositor.CompositeToRgba(_device, _context, plan, source, out levels);
    }

    private ExposureHistogram? _exposure;

    /// <summary>Runs the exposure histogram's queries over what this target holds, as <c>Device3D</c> does each frame (B575).</summary>
    /// <param name="frames">How many frames to run; each waits for the answers it asks for.</param>
    /// <returns>The histogram's states and counts after them.</returns>
    public LuminanceHistogramSystem MeasureExposure(int frames)
    {
        _exposure ??= ExposureHistogram.Create(_device);
        _exposure.Wait = true;

        LuminanceHistogramSystem system = new();

        for (int frame = 0; frame < frames; frame++)
        {
            _exposure.Measure(_device, _context, _texture, _view, _width, _height, system);
        }

        WorldRenderer.ResetBlend(_context);
        return system;
    }

    /// <summary>
    /// Saves what has been drawn as a PNG, so a person can look at what a test verified.
    /// </summary>
    /// <param name="path">Where to write it; the folder is created if needed.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is empty.</exception>
    /// <remarks>
    /// **A test that renders can leave the picture behind, and it should.** Every assertion here
    /// reduces an image to a number - "this pixel is not black" - and the number is what fails,
    /// while the image is what explains. Writing both costs one file and turns a red test into
    /// something anyone can diagnose without rebuilding.
    ///
    /// It also answers the thing this project kept lacking: a way to see the renderer's output
    /// without a screen, a window, or a working screenshot tool.
    /// </remarks>
    public void SavePng(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));

        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }

        byte[] rgba = new byte[_width * _height * 4];
        int at = 0;

        foreach ((int red, int green, int blue) in Pixels())
        {
            rgba[at++] = (byte)red;
            rgba[at++] = (byte)green;
            rgba[at++] = (byte)blue;
            rgba[at++] = 255;
        }

        PngWriter.Write(path, _width, _height, rgba);
    }

    /// <summary>Fills the target with one colour.</summary>
    /// <param name="red">Red channel, 0 to 1.</param>
    /// <param name="green">Green channel, 0 to 1.</param>
    /// <param name="blue">Blue channel, 0 to 1.</param>
    /// <param name="alpha">Alpha channel, 0 to 1.</param>
    public void Clear(float red, float green, float blue, float alpha = 1f)
    {
        Span<float> colour = [red, green, blue, alpha];

        fixed (float* first = colour)
        {
            _context.ClearRenderTargetView(_view, first);
        }
    }

    /// <summary>Draws points into the target.</summary>
    /// <param name="points">Points in normalised device coordinates.</param>
    public void Draw(IReadOnlyList<ScenePoint> points)
    {
        _points ??= PointRenderer.Create(_device);

        Viewport viewport = new(0f, 0f, _width, _height, 0f, 1f);
        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_view, default);

        _points.Draw(_device, _context, points);
    }

    /// <summary>Draws line segments into the target.</summary>
    /// <param name="segments">Segments in normalised device coordinates.</param>
    /// <param name="red">Line colour, red channel.</param>
    /// <param name="green">Line colour, green channel.</param>
    /// <param name="blue">Line colour, blue channel.</param>
    public void DrawLines(
        IReadOnlyList<((float X, float Y) From, (float X, float Y) To)> segments,
        float red = 1f,
        float green = 1f,
        float blue = 1f)
    {
        _points ??= PointRenderer.Create(_device);

        Viewport viewport = new(0f, 0f, _width, _height, 0f, 1f);
        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_view, default);

        _points.DrawLines(_device, _context, segments, red, green, blue);
    }

    /// <summary>Every pixel's bytes, hashed row by row: the whole image, for an identity between two draws.</summary>
    internal long ImageHash()
    {
        _context.CopyResource(_staging, _texture);

        MappedSubresource mapped = default;
        SilkMarshal.ThrowHResult(_context.Map(_staging, 0, Map.Read, 0, ref mapped));

        try
        {
            StableHash hash = new();

            for (int y = 0; y < _height; y++)
            {
                hash.Bytes(new ReadOnlySpan<byte>((byte*)mapped.PData + ((uint)y * mapped.RowPitch), _width * 4));
            }

            return hash.Result;
        }
        finally
        {
            _context.Unmap(_staging, 0);
        }
    }

    /// <summary>
    /// The whole picture, read back once: <see cref="PixelAt"/> copies all of it and waits for the GPU for each pixel, 16,384 times for a picture 128
    /// across.
    /// </summary>
    /// <returns>Row by row from the top, <c>( y * width ) + x</c>.</returns>
    public (int Red, int Green, int Blue)[] Pixels()
    {
        _context.CopyResource(_staging, _texture);

        MappedSubresource mapped = default;
        SilkMarshal.ThrowHResult(_context.Map(_staging, 0, Map.Read, 0, ref mapped));

        try
        {
            (int Red, int Green, int Blue)[] pixels = new (int, int, int)[_width * _height];

            for (int y = 0; y < _height; y++)
            {
                byte* row = (byte*)mapped.PData + ((uint)y * mapped.RowPitch);

                for (int x = 0; x < _width; x++, row += 4)
                {
                    pixels[(y * _width) + x] = (row[2], row[1], row[0]);
                }
            }

            return pixels;
        }
        finally
        {
            _context.Unmap(_staging, 0);
        }
    }

    /// <summary>Reads one pixel back from the GPU; <see cref="Pixels"/> for many.</summary>
    /// <param name="x">Column, from the left.</param>
    /// <param name="y">Row, from the TOP — image order, not clip space.</param>
    /// <returns>The red, green and blue bytes.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The coordinates are outside the target.</exception>
    public (int Red, int Green, int Blue) PixelAt(int x, int y)
    {
        (int red, int green, int blue, _) = Stored(x, y);
        return (red, green, blue);
    }

    /// <summary>The alpha beside <see cref="PixelAt"/>'s colour: what the opaque draws of a view left there (B781).</summary>
    /// <param name="x">Column, from the left.</param>
    /// <param name="y">Row, from the top.</param>
    /// <returns>The byte.</returns>
    public int AlphaAt(int x, int y) => Stored(x, y).Alpha;

    private (int Red, int Green, int Blue, int Alpha) Stored(int x, int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(x, _width);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, _height);

        // A render target cannot be read by the CPU directly; it is copied into a staging
        // resource, which exists for exactly this.
        _context.CopyResource(_staging, _texture);

        MappedSubresource mapped = default;
        SilkMarshal.ThrowHResult(_context.Map(_staging, 0, Map.Read, 0, ref mapped));

        try
        {
            // RowPitch, not width * 4: the driver pads rows to its own alignment, and assuming
            // otherwise reads the wrong pixel on every row but the first.
            byte* row = (byte*)mapped.PData + ((uint)y * mapped.RowPitch);
            byte* pixel = row + (x * 4);

            // The target is B8G8R8A8, so the bytes arrive blue first.
            return (pixel[2], pixel[1], pixel[0], pixel[3]);
        }
        finally
        {
            _context.Unmap(_staging, 0);
        }
    }

    /// <summary>The device's reference count after this target's own release — zero when nothing it made outlives it.</summary>
    /// <remarks>
    /// **The instrument for a leak that cost the render suite most of its memory** (2026-10-18): a child object never
    /// released keeps the device alive, and the device keeps every texture uploaded through it. 99 of 117 targets in one
    /// run of the suite were left with three to eleven references. Carried from the release itself, not recomputed (B243).
    /// </remarks>
    internal uint DeviceReferencesLeft { get; private set; }

    /// <inheritdoc />
    public void Dispose()
    {
        // Unbind and flush before releasing anything, as Direct3D 11's teardown asks. The API
        // object itself is process-wide and nobody disposes it; see `Direct3DApi` (B402).
        _context.ClearState();
        _context.Flush();

        _points?.Dispose();
        _occlusion?.Dispose();
        _bloom?.Dispose();
        _exposure?.Dispose();
        _vgui?.Dispose();
        _detail?.Dispose();
        _detailSheet.Dispose();
        _sprites?.Dispose();
        _sceneDepth.Dispose();
        _spriteSheet.Dispose();
        _refractNormal.Dispose();
        _refractTint.Dispose();
        _world?.Dispose();
        _gammaView.Dispose();
        _view.Dispose();
        _depthView.Dispose();
        _depthTexture.Dispose();
        _staging.Dispose();
        _cableBump.Dispose();
        _texture.Dispose();
        _context.Dispose();

        if (_device.Handle is not null)
        {
            DeviceReferencesLeft = _device.Release();
            _device = default;
        }
    }

    private static OffscreenTarget Build(
        ILoggerFactory loggers,
        int width,
        int height,
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context)
    {
        Texture2DDesc description = new()
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            // Typeless, so the target can be viewed through the sRGB curve as the window's back buffer is
            // (Device3D.CreateBackBufferView) while the staging copy reads the stored bytes (B476).
            Format = Format.FormatB8G8R8A8Typeless,
            SampleDesc = new SampleDesc(1, 0),
            Usage = Usage.Default,
            BindFlags = (uint)BindFlag.RenderTarget,
        };

        ComPtr<ID3D11Texture2D> texture = default;
        SilkMarshal.ThrowHResult(device.CreateTexture2D(
            in description, ref Unsafe.NullRef<SubresourceData>(), ref texture));

        Texture2DDesc stagingDescription = description with
        {
            Usage = Usage.Staging,
            BindFlags = 0,
            CPUAccessFlags = (uint)CpuAccessFlag.Read,
        };

        ComPtr<ID3D11Texture2D> staging = default;
        SilkMarshal.ThrowHResult(device.CreateTexture2D(
            in stagingDescription, ref Unsafe.NullRef<SubresourceData>(), ref staging));

        // **The window's format, B8G8R8A8_UNORM_SRGB, so an offscreen picture blends like the real frame.** This was a
        // plain UNORM view, under which every blend and every frame copy ran on stored gamma values while the window
        // ran them in linear light — a picture that disagreed with the viewer for a reason nobody could see (B476).
        RenderTargetViewDesc viewDescription = new()
        {
            Format = Format.FormatB8G8R8A8UnormSrgb,
            ViewDimension = RtvDimension.Texture2D,
        };

        ComPtr<ID3D11RenderTargetView> view = default;
        SilkMarshal.ThrowHResult(device.CreateRenderTargetView(texture, in viewDescription, ref view));

        // **A depth buffer, because without one this target was not drawing the same picture.**
        // The window has one; this did not, so every draw simply overwrote what came before in
        // material-batch order. A dark surface batched late painted over a tree batched early, and
        // the result was black blobs sitting on top of foliage - in the TEST's pictures only. Those
        // pictures were then read as evidence about the viewer, which does not have the problem.
        // **The same format as the window's, and that matters more than it looks (D48).** A depth
        // bias is scaled by a factor the FORMAT decides, so an offscreen capture on a float buffer
        // and a window on a fixed-point one would place decals differently — and the capture is
        // what tests photograph. A picture that disagrees with the viewer for a reason nobody can
        // see is worse than no picture, which is the same trap the comment above records.
        Texture2DDesc depthDescription = description with
        {
            Format = Device3D.DepthFormat,
            BindFlags = (uint)BindFlag.DepthStencil,
        };

        ComPtr<ID3D11Texture2D> depthTexture = default;
        SilkMarshal.ThrowHResult(device.CreateTexture2D(
            in depthDescription, ref Unsafe.NullRef<SubresourceData>(), ref depthTexture));

        ComPtr<ID3D11DepthStencilView> depthView = default;
        SilkMarshal.ThrowHResult(device.CreateDepthStencilView(
            depthTexture, ref Unsafe.NullRef<DepthStencilViewDesc>(), ref depthView));

        return new OffscreenTarget(
            loggers,
            width, height, device, context, texture, staging, view, depthTexture, depthView);
    }
}
