using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

using Silk.NET.Core.Native;
using Silk.NET.Direct3D11;
using Silk.NET.DXGI;

namespace Tf2DemoSalvage.Render;

/// <summary>
/// Owns the Direct3D 11 device, swap chain and back buffer view for one window.
/// </summary>
/// <remarks>
/// **Direct3D 11 rather than OpenGL, and not for the reason it looks like.** The map data this
/// will eventually draw is API-agnostic — BSP geometry is vertices and faces, and VTF textures are
/// DXT-compressed, which uploads unconverted as BC1/BC3 under either API. Nothing about TF2 being
/// a Direct3D game constrains a tool that reads its files rather than using its renderer. The
/// actual reasons are that this project is Windows-only regardless, and that PIX and the Windows
/// graphics tooling are better than the OpenGL equivalents. Recorded in `docs/DECISIONS.md` D18
/// so the wrong rationale does not get re-derived later.
///
/// Everything here is COM through raw pointers, which is what the project's `AllowUnsafeBlocks`
/// is for: the alternative at this boundary is a copy per frame, and this is exactly the case the
/// "unsafe before native" rule describes.
/// </remarks>
public sealed unsafe class Device3D : IDisposable, IModelUpload, IWorldUpload, IFrameDevice, IViewerDevice, IRenderDevice
{
    /// <summary>Whether to present in step with the display's refresh.</summary>
    /// <remarks>
    /// Off by default, matching the setting: it adds latency, and a driver that disables it
    /// globally ignores the request anyway.
    /// </remarks>
    public bool VerticalSync { get; set { Lock(); field = value; } }

    /// <summary>The material system's queue: in mode 2 the frame is drawn on its thread (B581, D228).</summary>
    /// <remarks>
    /// **Every public member that touches the immediate context or state the draw reads takes <see cref="Lock"/> first**,
    /// the engine's `CMaterialSystem::Lock` (finding 99 section 5): it waits for the frame in flight, and is free when
    /// there is none and on the render thread itself. Exempt, by name: <see cref="IViewerDevice.DrawScene"/>, which
    /// hands off; and the cull answers the pose reads (<see cref="Frustum"/>, <see cref="Views"/>, <see cref="Eye"/>,
    /// <see cref="ScreenView"/>, <see cref="DrawsMonitor"/>), which only <see cref="SetCamera(FreeCamera, bool)"/> writes.
    /// </remarks>
    public QueuedRenderThread Queue { get; } = new();

    /// <summary>`--measure` only: time each pass of the draw on the CPU and the GPU. Off, the draw makes no query and no clock read.</summary>
    public bool ProfilePasses { get; set; }

    private PassProfiler? _profiler;

    /// <summary>The passes profiled since the last call, as report lines, and a fresh ledger; empty before any profiled frame.</summary>
    /// <returns>The report.</returns>
    /// <remarks>ponytail: the ledger is swapped without a drain, so a frame in flight may land in either; one frame in a measurement.</remarks>
    public string TakePassReport() => _profiler?.TakeLedger().Report(_width, _height) ?? string.Empty;

    /// <summary>`mat_queue_mode`, resolved to a mode on this machine as `EndFrame` does.</summary>
    public int QueueMode
    {
        get;
        set
        {
            field = value;
            int cores = MaterialQueueMode.PhysicalCores();
            Queue.Mode = MaterialQueueMode.Resolve(value, cores);

            if (_world is not null)
            {
                _world.SingleThreaded = Queue.Mode == MaterialThreadMode.SingleThreaded;
            }

            // The mode USED, and the core count it was resolved from: what a UI or CI run actually drew in (D229).
            _render.LogInformation("mat_queue_mode {Value}: {Mode} on {Cores} physical cores", value, Queue.Mode, cores);
        }
    }

    /// <summary>Waits for the frame in flight, if any (the engine's `Lock`).</summary>
    private void Lock([System.Runtime.CompilerServices.CallerMemberName] string caller = "") => Queue.Lock(caller);


    /// <summary>Back buffers. Two is the minimum a flip-model swap chain accepts.</summary>
    private const uint BufferCount = 2;

    /// <summary>Set this to draw through WARP, the software rasteriser, as a GPU-less machine does.</summary>
    public const string SoftwareRasteriserVariable = "TF2VIEW_WARP";

    /// <summary>Whether to ask for WARP instead of the hardware adapter.</summary>
    /// <remarks>
    /// **This exists so B402's crash is reproducible off CI, and it is the whole reason that bug
    /// cost six runs.** A machine with a display adapter gets a hardware driver and never enters
    /// the path that killed the process; a GitHub runner has no adapter, falls back to WARP, and
    /// died on every capture. Four fixes were written from stories about the log because nobody
    /// could produce the condition here. With this set, one command reproduces it exactly.
    ///
    /// **Opt-in only, and no test sets it** (D167). The owner, having watched a WARP capture run:
    /// *"the fps was shit, do not run the tests as warp locally please"*. Software rasterisation
    /// is minutes where hardware is seconds, and a suite that took it would be paying that on
    /// every run to guard a crash that only a GPU-less machine can have. CI already runs on WARP
    /// by having no adapter at all, so the case is covered where it actually occurs.
    ///
    /// Read once per device creation rather than cached: it is set around a single launch.
    /// </remarks>
    internal static bool SoftwareRasteriserWanted =>
        Environment.GetEnvironmentVariable(SoftwareRasteriserVariable) is { Length: > 0 };

    private ComPtr<ID3D11Device> _device;
    private ComPtr<ID3D11DeviceContext> _context;
    private ComPtr<IDXGISwapChain> _swapChain;
    private PointRenderer? _points;

    /// <summary>Draws world-space debug lines, created on first use.</summary>
    /// <remarks>
    /// **Separate from <see cref="PointRenderer"/> rather than a method on it** (D95). That one is
    /// clip-space by design — its shader writes the incoming pair straight to `SV_POSITION` — and
    /// this one transforms on the GPU through the camera constant buffer, which is a different
    /// shader, a different input layout and a different vertex stride. Folding them together would
    /// mean one type holding two of each and choosing between them per call.
    /// </remarks>
    private WorldLineRenderer? _worldLines;
    private WorldRenderer? _world;

    /// <summary>The glows' occlusion queries, made when the first proxy arrives.</summary>
    private OcclusionQueries? _occlusion;

    /// <summary>The proxies to count through at the end of this frame's main view.</summary>
    private IReadOnlyList<PixelVisibilityProxy> _occlusionProxies = [];

    /// <summary>Each water view's proxies, by its glow view (<see cref="WaterGlowView"/>), counted at the end of its draw (B711).</summary>
    private readonly Dictionary<int, IReadOnlyList<PixelVisibilityProxy>> _waterOcclusionProxies = [];

    /// <summary>Sets the occlusion proxies a view counts — <c>PixelVisibility_EndCurrentView</c>'s list (B378, B711).</summary>
    /// <param name="proxies">The quads; the list is read when the frame is drawn, so it must not be reused before then.</param>
    /// <param name="view">0 the main view; 1 onward each water view, in draw order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="proxies"/> is null.</exception>
    public void SetOcclusionProxies(IReadOnlyList<PixelVisibilityProxy> proxies, int view = 0)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        Lock();

        if (view == 0)
        {
            _occlusionProxies = proxies;
        }
        else
        {
            _waterOcclusionProxies[view] = proxies;
        }
    }

    /// <summary>Each monitor view's proxies, in the walk's order, counted at the end of its draw under <c>VIEW_MONITOR</c> (B715).</summary>
    private IReadOnlyList<IReadOnlyList<PixelVisibilityProxy>> _monitorOcclusionProxies = [];

    /// <inheritdoc/>
    public void SetMonitorOcclusionProxies(IReadOnlyList<IReadOnlyList<PixelVisibilityProxy>> proxies)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        Lock();

        _monitorOcclusionProxies = proxies;
    }

    /// <summary>Each collated water view's proxies, by its place, counted at the end of its draw (B716).</summary>
    private IReadOnlyList<IReadOnlyList<PixelVisibilityProxy>> _waterViewOcclusionProxies = [];

    /// <inheritdoc/>
    public void SetWaterOcclusionProxies(IReadOnlyList<IReadOnlyList<PixelVisibilityProxy>> proxies)
    {
        ArgumentNullException.ThrowIfNull(proxies);
        Lock();

        _waterViewOcclusionProxies = proxies;
    }

    /// <summary>What an entity's proxy counted in a view, in the last frame that drew it there.</summary>
    /// <param name="entity">The entity.</param>
    /// <param name="view">0 the main view; 1 onward each water view.</param>
    /// <returns>Pixels that passed the depth test and pixels on screen, or null where none was ever counted.</returns>
    public (int Pixels, int Possible)? OcclusionResult(int entity, int view = 0)
    {
        Lock();

        return _occlusion?.Result(_context, entity, view: view);
    }

    /// <summary>Each model's own vertices and rebased runs, built once per model (D86).</summary>
    /// <remarks>
    /// Cleared with the world, because the packed set is rebuilt for a new map and the paths in it
    /// would otherwise resolve to the previous map's geometry.
    /// </remarks>
    private readonly Dictionary<string, PackedModel> _packedModels =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Draws HUD text, once an atlas has been given to it (D84).</summary>
    private VguiRenderer? _vgui;
    private Func<string, MapTexture?>? _vguiResolve;

    /// <summary>How the VGUI surface finds a material's texture — the install plus the loaded map's pakfile.</summary>
    /// <param name="resolve">A material name under `materials/` to its texture, null when it does not resolve.</param>
    public void SetVguiResolver(Func<string, MapTexture?> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        Lock();

        // A new resolver can answer differently (a new map's pakfile), so what the old one uploaded goes.
        _vgui?.Dispose();
        _vgui = null;
        _vguiResolve = resolve;
    }

    private int _width;
    private int _height;

    /// <summary>Where to write the next presented frame, when a capture has been asked for.</summary>
    private string? _captureTo;

    /// <summary>Whether the last frame drawn had settled post-processing, as it was drawn; for the capture log (B243).</summary>
    private bool _drawnSettled;

    /// <summary>The bloom amount the last frame was drawn with, 0 when bloom was off; for the capture log (B243).</summary>
    private float _drawnBloom;

    /// <summary>The tone-map scale the last frame's scene was drawn with, before the HUD's reset; for the capture log (B243).</summary>
    private float _drawnScale = 1f;
    private ComPtr<ID3D11RenderTargetView> _backBufferView;

    /// <summary>A plain-UNORM view of the back buffer: the bloom is added to the stored gamma values (B514).</summary>
    private ComPtr<ID3D11RenderTargetView> _gammaView;

    private BloomRenderer? _bloom;

    private readonly BloomAmount _bloomAmount = new();

    /// <summary>The map's <c>env_tonemap_controller</c> overrides in force (B514), set per frame beside the fog.</summary>
    /// <remarks>The game thread's; the draw reads its half's <see cref="DrawFeeds"/>, so this takes no lock (finding 98 §9 step 4).</remarks>
    public Core.Scene.SceneTonemap Tonemap { get; set; }

    /// <summary>The map's color tables this frame (B1253).</summary>
    /// <remarks>Game-thread only, like <see cref="Tonemap"/>.</remarks>
    public Tf2DemoSalvage.Scene.ColorCorrectionDraw ColorCorrection { get; set; } = Tf2DemoSalvage.Scene.ColorCorrectionDraw.None;

    /// <summary>Whether the post-processing has settled, which a comparison capture waits for (D192).</summary>
    /// <remarks>
    /// The bloom walks per FRAME, as TF2's does, except while the viewer itself is paused (D279, B915): then it holds, counts
    /// as settled, and a paused seek lands on the playthrough's amount (<see cref="BloomHold"/>). The exposure walks by frame TIME and holds while
    /// paused, exactly as TF2's does (<see cref="AutoExposure.Walk"/>) — so a capture gives it time
    /// (<see cref="ExposureSeconds"/>) and waits here, or it photographs the reset value of 1 (B520).
    /// </remarks>
    /// <remarks>
    /// The exposure also waits for every bin to be counted again since the last reset, and a full history of goals
    /// since: the engine's counts survive a reset (B575), so a goal from them is of a frame drawn at the old scale.
    /// </remarks>
    public bool PostProcessingSettled
    {
        get
        {
            Lock();

            return _bloomAmount.Settled && (!ExposureWalks || ExposureSettled);
        }
    }

    /// <summary>Whether the frame on screen is a held freeze frame, which draws no world (B738, B753).</summary>
    /// <remarks>
    /// `CFreezeFrameView::Draw` (`viewrender.cpp:5192-5246`) shows the copied frame in place of the 3D view, so nothing it
    /// shows can change until the hold ends: no bloom step, no histogram count, no glow query answered.
    /// </remarks>
    public bool ShowingFreezeFrame => LockThen(() => _freezeHeld);

    private bool ExposureSettled => _exposure.Settled && _histogramSystem.FramesFresh >= AutoExposure.History;

    /// <summary>The values <see cref="PostProcessingSettled"/> read, for the log of a capture that is waiting on it.</summary>
    public string PostProcessingReport => LockThen(() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"bloom settled {_bloomAmount.Settled} at {_bloomAmount.Current:0.####}; exposure walks {ExposureWalks}, settled {ExposureSettled} (bins fresh {_histogramSystem.FramesFresh} frames), at {_exposure.Current:0.####} toward {_exposure.Goal:0.####}"));

    /// <summary>Takes <see cref="Lock"/>, then answers.</summary>
    private T LockThen<T>(Func<T> answer, [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
    {
        Lock(caller);

        return answer();
    }

    /// <summary>Whether the exposure is being measured at all: integer HDR, and not forced.</summary>
    private bool ExposureWalks => _world is { HdrType: Content.Bsp.HdrType.IntegerHdr } && ForceToneMapScale <= 0f;

    private readonly AutoExposure _exposure = new();

    private ExposureHistogram? _histogram;

    private readonly LuminanceHistogramSystem _histogramSystem = new();

    private readonly bool[] _exposureValid = new bool[AutoExposure.Bins];

    private int? _observerTarget;

    /// <summary>The tone-map scale the main view draws at now, <c>LINEAR_LIGHT_SCALE</c> (B514).</summary>
    public float ToneMapScale => LockThen(() => _exposure.Current);

    /// <summary>The game time this frame advanced: what the material system's exposure walk is given (zero when paused).</summary>
    /// <remarks>Game-thread only, like <see cref="Tonemap"/>.</remarks>
    public float ExposureSeconds { get; set; }

    /// <inheritdoc/>
    /// <remarks>Game-thread only, like <see cref="Tonemap"/>.</remarks>
    public BloomHold BloomHold { get; set; }

    /// <inheritdoc/>
    /// <remarks>
    /// Game-thread only, carried to the draw in its <see cref="DrawFeeds"/> as the other feeds are. **A take is kept until
    /// a hand-off sends it** (B738 review): the camera can be uploaded twice before one draw, and the second asking already
    /// answers "hold", which would leave nothing taken.
    /// </remarks>
    public FreezeFrameDraw FreezeFrame
    {
        get => _freezeFrameDraw;
        set => _freezeFrameDraw = _freezeFrameDraw == FreezeFrameDraw.Take && value == FreezeFrameDraw.Hold
            ? FreezeFrameDraw.Take
            : value;
    }

    private FreezeFrameDraw _freezeFrameDraw;

    /// <summary>Whether <see cref="_freezeTexture"/> holds a frame taken for the hold now running (B738 review).</summary>
    /// <remarks>
    /// Draw-side. A frame drawn as ever clears it, so a hold can only show the frame its own take copied — never an earlier
    /// death's, or another demo's, and never nothing when the take drew no world.
    /// </remarks>
    private bool _freezeHeld;

    /// <summary>
    /// `_rt_FullScreen` as the freeze frame uses it: the back buffer copied after post-processing and before the HUD
    /// (`viewrender.cpp:2218-2240`), shown in place of the 3D view while the freeze holds (`CFreezeFrameView::Draw`,
    /// `:5192-5246`). Made at the first take, at the back buffer's size; dropped when that changes.
    /// </summary>
    private ComPtr<ID3D11Texture2D> _freezeTexture;

    /// <summary>Copies the back buffer into the freeze frame, or the freeze frame back over it (B738).</summary>
    /// <param name="take">True to take the frame; false to show the held one.</param>
    /// <returns>Whether a copy was made: showing one needs one taken at this size.</returns>
    private bool CopyFreezeFrame(bool take)
    {
        if (!take && (!_freezeHeld || _freezeTexture.Handle is null))
        {
            return false;
        }

        ComPtr<ID3D11Texture2D> back = default;

        try
        {
            SilkMarshal.ThrowHResult(_swapChain.GetBuffer(0, out back));

            if (!take)
            {
                _context.CopyResource(back, _freezeTexture);
                return true;
            }

            if (_freezeTexture.Handle is null)
            {
                Texture2DDesc description = default;
                back.GetDesc(ref description);

                description.Usage = Usage.Default;
                description.BindFlags = 0;
                description.CPUAccessFlags = 0;
                description.MiscFlags = 0;

                SilkMarshal.ThrowHResult(_device.CreateTexture2D(in description, null, ref _freezeTexture));
            }

            _context.CopyResource(_freezeTexture, back);
            _freezeHeld = true;
            return true;
        }
        finally
        {
            back.Dispose();
        }
    }

    /// <summary>The player the view follows, or null; a change resets the exposure as <c>SetObserverTarget</c> does.</summary>
    /// <remarks>**The reset is the draw's**: the next hand-off carries it and the draw applies it first (finding 98 §9 step
    /// 4), so this writes nothing the frame in flight reads and takes no lock. Mode 0 sees the same values: nothing reads
    /// the exposure between this setter and the draw (the capture's settle test runs at the frame's start).</remarks>
    public int? ObserverTarget
    {
        get => _observerTarget;
        set
        {
            if (value != _observerTarget)
            {
                _views.RequestToneMappingReset();
            }

            _observerTarget = value;
        }
    }

    /// <summary>Depth buffer, so a roof covers the floor beneath it rather than the draw order.</summary>
    /// <remarks>
    /// **Batching by material destroyed the ordering the flat fill relied on.** That version sorted
    /// faces by height and let the later draw win, which works only while every face is in one
    /// stream. Grouping by texture reorders them by definition, so ground-level terrain painted
    /// over buildings - on cp_process_final the result was a dirt field swallowing the map.
    ///
    /// A depth buffer is the honest fix rather than a sort: the height is already on every vertex,
    /// and the comparison belongs to the hardware.
    /// </remarks>
    private ComPtr<ID3D11DepthStencilView> _depthView;
    private ComPtr<ID3D11Texture2D> _depthBuffer;

    /// <summary>The local player's screen overlay for the next frame, or null for none.</summary>
    public ScreenOverlayMaterial? ScreenOverlay { get; set { Lock(); field = value; } }
    private ComPtr<ID3D11DepthStencilState> _depthOn;
    private ComPtr<ID3D11DepthStencilState> _depthOff;

    /// <summary>Depth tested but not written, for the pass that blends model materials.</summary>
    private ComPtr<ID3D11DepthStencilState> _depthReadOnly;
    private bool _disposed;

    /// <summary>Where this reports what it drew and what it silently did not (D83).</summary>
    private readonly ILogger _render;

    /// <summary>Kept so <see cref="WorldRenderer"/> can be given its own categories.</summary>
    private readonly ILoggerFactory _loggers;

    private Device3D(
        ILoggerFactory loggers,
        ComPtr<ID3D11Device> device,
        ComPtr<ID3D11DeviceContext> context,
        ComPtr<IDXGISwapChain> swapChain)
    {
        ArgumentNullException.ThrowIfNull(loggers);

        _loggers = loggers;
        _render = loggers.CreateLogger("render");
        _device = device;
        _context = context;
        _swapChain = swapChain;
        _views = new ViewHalves(ReplayUploads);

        // **A wait that does not end says where the frame in flight stopped** (B581 rung 3, the phase-2 hang that would not
        // reproduce): the caller, and the last pass `Passed` marked, logged once per wait from the waiting thread.
        Queue.Stalled = (caller, stage) => _render.LogWarning(
            "{Message}",
            $"queue stall: {caller} has waited {Queue.StallAfter.TotalSeconds:0} s on the frame in flight, whose last finished pass is {(stage < 0 ? "none" : ((RenderPass)stage).ToString())} (render thread {Queue.RenderThreadId})");
    }

    /// <summary>Creates a device and swap chain bound to a window.</summary>
    /// <param name="handle">Win32 window handle to present into.</param>
    /// <param name="width">Back buffer width in pixels.</param>
    /// <param name="height">Back buffer height in pixels.</param>
    /// <returns>The device.</returns>
    /// <exception cref="ArgumentException">The handle is zero, or a dimension is not positive.</exception>
    /// <remarks>
    /// **Takes a handle, not a window.** A swap chain needs an HWND and nothing else, so binding
    /// this to a particular windowing framework would be a dependency the renderer does not
    /// actually have — and it was one: the first version took Silk's <c>IWindow</c> purely to read
    /// <c>Native.DXHandle</c> off it. Hosting the viewport in a WinForms control then meant
    /// changing the renderer, which is the wrong direction for that change to travel.
    /// </remarks>
    /// <param name="loggers">Where the renderer reports what it drew (D83).</param>
    public static Device3D Create(nint handle, int width, int height, ILoggerFactory loggers)
    {
        if (handle == 0)
        {
            throw new ArgumentException(
                "A swap chain cannot be bound to a null window handle.", nameof(handle));
        }

        // A zero or negative dimension reaches DXGI as a huge unsigned value after the cast
        // below, which fails as an opaque HRESULT rather than as a statement about the argument.
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), width, "Width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), height, "Height must be positive.");
        }

        // The process's one copy, never unloaded — `Direct3DApi` carries the whole reason (B402).
        D3D11 d3d = Direct3DApi.Api;

        SwapChainDesc description = new()
        {
            BufferDesc = new ModeDesc
            {
                Width = (uint)width,
                Height = (uint)height,

                // The presentation format, not the working one. Lighting and blending happen
                // before this in linear space; sRGB here is what makes the result look right on
                // a display rather than washed out.
                Format = Format.FormatB8G8R8A8Unorm,
            },
            SampleDesc = new SampleDesc(count: 1, quality: 0),
            BufferUsage = DXGI.UsageRenderTargetOutput,
            BufferCount = BufferCount,
            OutputWindow = handle,
            Windowed = true,
            SwapEffect = SwapEffect.FlipDiscard,

            // **Required for exclusive full screen, and it has to be set at creation.** Without
            // it DXGI refuses a mode change, so the swap chain can only ever be a window. The same
            // value must then be passed to every ResizeBuffers call or the buffers come back
            // without the capability.
            Flags = (uint)SwapChainFlag.AllowModeSwitch,
        };

        ComPtr<ID3D11Device> device = default;
        ComPtr<ID3D11DeviceContext> context = default;
        ComPtr<IDXGISwapChain> swapChain = default;

        SilkMarshal.ThrowHResult(d3d.CreateDeviceAndSwapChain(
            pAdapter: default(ComPtr<IDXGIAdapter>),
            DriverType: SoftwareRasteriserWanted
                ? D3DDriverType.Warp
                : D3DDriverType.Hardware,
            Software: 0,
            Flags: 0u,
            pFeatureLevels: null,
            FeatureLevels: 0u,
            SDKVersion: D3D11.SdkVersion,
            pSwapChainDesc: &description,
            ppSwapChain: ref swapChain,
            ppDevice: ref device,
            pFeatureLevel: null,
            ppImmediateContext: ref context));

        Device3D created = new(loggers, device, context, swapChain)
        {
            _width = width,
            _height = height,
        };
        created.CreateBackBufferView();
        created.TakeAltEnterFromDxgi(handle);
        return created;
    }

    /// <summary>`DXGI_MWA_NO_ALT_ENTER`: DXGI stops toggling full screen itself on Alt+Enter.</summary>
    private const uint NoAltEnter = 2;

    /// <summary>Stops DXGI's own Alt+Enter toggle (review finding 1).</summary>
    /// <remarks>
    /// **Left on, DXGI switches full screen INSIDE the next `Present`**, which in mode 2 runs on the render thread while
    /// the window thread waits in a drain, or takes `Resize`'s drain on the `WM_SIZE` the switch posts: a hang. In mode 0
    /// it left <see cref="IsExclusiveFullScreen"/> stale, since only <see cref="SetExclusiveFullScreen"/> sets it. Full
    /// screen goes only through the viewer's own toggle, which drains. The call must be made on the factory that created
    /// the swap chain (its parent); a factory from `CreateDXGIFactory` is another object and the call would do nothing.
    ///
    /// **`DXGI_MWA_NO_WINDOW_CHANGES` is deliberately not set**: it stops DXGI watching the message queue altogether, so
    /// losing focus in exclusive full screen would no longer hand the display back. That is a change to what a mode-0 user
    /// sees, and the hang is Alt+Enter's.
    /// </remarks>
    private void TakeAltEnterFromDxgi(nint handle)
    {
        int result = _swapChain.GetParent(out ComPtr<IDXGIFactory> factory);

        if (result >= 0)
        {
            result = factory.MakeWindowAssociation(handle, NoAltEnter);
            factory.Dispose();
        }

        if (result < 0)
        {
            _render.LogError("could not take Alt+Enter from DXGI: 0x{HResult:X8}", result);
        }
    }

    /// <summary>Clears the back buffer and presents it.</summary>
    /// <param name="red">Clear colour, red channel.</param>
    /// <param name="green">Clear colour, green channel.</param>
    /// <param name="blue">Clear colour, blue channel.</param>
    public void ClearAndPresent(float red, float green, float blue) =>
        DrawAndPresent(red, green, blue, []);

    /// <summary>Uploads every entity model's geometry, in model space.</summary>
    /// <param name="models">The packed set.</param>
    /// <exception cref="ArgumentNullException"><paramref name="models"/> is null.</exception>
    /// <remarks>
    /// Called when the set grows, which stops happening within a few seconds of playback: a demo
    /// shows most of its models early and none of them twice.
    /// </remarks>
    public void UploadModels(EntityModelSet models)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(models);
        Lock();

        // **Created here rather than skipped, like every other entry point.** This read
        // "if (_world is null) return;", and MainForm calls it only when a model is packed for the
        // first time - which happens once per model, ever. Loading a demo from the command line
        // packs the first models before anything has drawn, so the renderer did not exist yet, the
        // upload was skipped, and nothing ever asked again: 47 instances drawn per frame out of an
        // empty buffer, with every count in the log looking correct.
        EnsureWorld();

        // **A model read after the level brings its materials, which go up first** (D283 group D): its batches index the
        // table past what the level uploaded. Nothing appended, nothing done.
        if (_worldAssets is { } assets)
        {
            _world.UploadAppendedTextures(_device, _context, assets);
        }

        // **The seam where a shared pack becomes per-model meshes** (D86). `EntityModelSet` keeps
        // every model's vertices in one list and records batch offsets into it; a static mesh per
        // model wants its own vertices with its offsets rebased to zero. Doing that here means the
        // renderer never learns that a shared list existed.
        //
        // **A model's vertices are contiguous**, which is what makes a slice correct rather than a
        // gather: `EntityModelSet.Add` takes one model, groups its corners by material, and appends
        // every group before moving to the next model. So the span from its lowest batch start to
        // its highest end contains that model and nothing else.
        // **Cached per path, because slicing is O(total) and would undo half the fix.** The buffers
        // below are created once each, but this loop was rebuilding every model's vertex array and
        // rebasing every batch on every call — so the GPU work became O(added) while the CPU work
        // stayed O(the whole set). Measured: uploads fell from 193-231 ms to 35-53 ms rather than to
        // nothing, and the residue was exactly this.
        //
        // Safe for the same reason the renderer's own skip is: a model path maps to fixed geometry
        // for the life of a map, and `ClearWorld` empties this with the buffers it feeds.
        Dictionary<string, PackedModel> packed = new(StringComparer.OrdinalIgnoreCase);
        List<string> fresh = [];

        foreach (string path in models.Paths)
        {
            if (_packedModels.TryGetValue(path, out PackedModel? already))
            {
                packed[path] = already;
                continue;
            }

            IReadOnlyList<IReadOnlyList<WorldBatch>> frames = models.AllFrames(path);

            int lowest = int.MaxValue;
            int highest = 0;

            foreach (IReadOnlyList<WorldBatch> frame in frames)
            {
                foreach (WorldBatch batch in frame)
                {
                    lowest = Math.Min(lowest, batch.FirstVertex);
                    highest = Math.Max(highest, batch.FirstVertex + batch.VertexCount);
                }
            }

            if (lowest == int.MaxValue || highest <= lowest)
            {
                // No geometry packed for this path. Recorded with empty vertices rather than
                // skipped, so its batches still reach the renderer and the "posed but no geometry"
                // report stays the one that fires.
                //
                // **Deliberately NOT cached**, because this is the one state that changes: a model
                // with nothing packed yet may have geometry on a later frame, and caching the empty
                // answer would make that permanent.
                packed[path] = new PackedModel([], frames);
                continue;
            }

            // **Offsets are global and the set may have let go of what was uploaded before** (B407), so the slice starts at
            // `lowest - VertexBase`. A model not yet uploaded is always in what the set still holds.
            //
            // **A view, not a copy** (finding 80): a fresh array per model was 54 MB of large-object garbage per 20 s of
            // f12, read once by the renderer's packing and then dropped below. The view is dropped with it.
            //
            // **A model whose corners share vertices hands over those, and an index a corner** (B968): the runs' offsets are
            // into the indices then.
            EntityModelSet.IndexedMesh? mesh = models.MeshOf(path);
            IReadOnlyList<WorldVertex> own = mesh?.Vertices ?? new Slice(models.Vertices, lowest - models.VertexBase, highest - lowest);

            List<IReadOnlyList<WorldBatch>> rebased = [];

            foreach (IReadOnlyList<WorldBatch> frame in frames)
            {
                List<WorldBatch> local = [];

                foreach (WorldBatch batch in frame)
                {
                    local.Add(batch with { FirstVertex = batch.FirstVertex - lowest });
                }

                rebased.Add(local);
            }

            // A brush entity's faces' stored planes come with its vertices, for the outline's cull (B803 review 6).
            PackedModel built = new(own, rebased) { Indices = mesh?.Indices, FacePlanes = models.PackedFacePlanes(path) };

            _packedModels[path] = built;
            packed[path] = built;
            fresh.Add(path);
        }

        _world.UploadModels(_device, packed);

        // **The vertices are dropped from the cache once the renderer holds them** (B407): it never reads a model's vertices
        // again after creating its buffer — its own skip is keyed on the buffer — and what makes them (`PackedVertices`) is
        // the set's to let go of. After the call rather than before, so a failed upload leaves them to retry.
        //
        // **Skinned models' too** (finding 80): they were kept for a decal on a player, 623 MB on f12, which reads the
        // model's own corners now (`HostBodies.Skin`).
        foreach (string path in fresh)
        {
            _packedModels[path] = _packedModels[path] with { Vertices = [], Indices = default };
        }
    }

    /// <summary>A run of the model set's vertices, read in place by the upload (finding 80).</summary>
    private sealed class Slice(IReadOnlyList<WorldVertex> source, int start, int count) : IReadOnlyList<WorldVertex>
    {
        public int Count => count;

        public WorldVertex this[int index] =>
            (uint)index < (uint)count ? source[start + index] : throw new ArgumentOutOfRangeException(nameof(index));

        public IEnumerator<WorldVertex> GetEnumerator()
        {
            for (int index = 0; index < count; index++)
            {
                yield return source[start + index];
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>Writes the next presented frame to a PNG.</summary>
    /// <param name="path">Where to write it.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is null or blank.</exception>
    /// <remarks>
    /// **A picture from the renderer that actually runs, rather than one that resembles it.** The
    /// offscreen target exists so tests can draw without a window, and it drifted from the viewer
    /// the moment either gained an argument the other did not — decals were added to the window and
    /// not to the test, so the test kept passing on a map with none, and its pictures were then
    /// read as evidence about the window.
    ///
    /// Capturing here cannot drift, because there is nothing to keep in step: this is the swap
    /// chain the user is looking at. The cost is that it needs a real window, so the test that uses
    /// it is a UI test and takes the desktop.
    ///
    /// **Taken just before Present, as the engine takes its own** (`CL_TakeSnapshotAndSwap`, finding 122): a flip chain's
    /// buffer 0 is another buffer once it has presented, an older frame's. Taken after, as this was, a picture of a playing
    /// demo was a frame or more behind the one it was asked for; of a paused one, which every shot is, the same.
    /// </remarks>
    /// <param name="failed">Told why when the file cannot be written; null leaves it to throw.</param>
    public void CaptureNextFrame(string path, Action<string>? failed = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        // The frame in flight reads this before its Present, so it would photograph itself instead of the next one: a
        // read-back is a mode-0 operation in the engine (`viewpostprocess.cpp:1479-1486`), and this drains first.
        Lock();

        _captureTo = path;
        _captureReader = null;
        _captureFailed = failed;
    }

    /// <inheritdoc/>
    public void CaptureNextFrame(PictureReader read, Action<string> failed)
    {
        ArgumentNullException.ThrowIfNull(read);
        Lock();

        _captureTo = "a movie's picture";
        _captureReader = read;
        _captureFailed = failed;
    }

    /// <summary>Who takes the picture <see cref="_captureTo"/> names, or null for a file of that name.</summary>
    private PictureReader? _captureReader;

    /// <summary>Waits until the picture last asked for is written, or its failure told: the frame drawing it is done.</summary>
    public void FinishCapture() => Lock();

    /// <summary>Who hears that <see cref="_captureTo"/> could not be written.</summary>
    private Action<string>? _captureFailed;

    private void SaveBackBuffer(string path)
    {
        Action<string>? failed = _captureFailed;
        _captureFailed = null;

        // The write's failure is caught inside the read, whose own catch answers for the read-back alone.
        bool read = ReadBackBuffer(
            (width, height, mapped) =>
            {
                WriteOrTell(
                    () =>
                    {
                        if (_captureReader is { } reader)
                        {
                            _captureReader = null;
                            reader(width, height, new ReadOnlySpan<byte>(mapped.PData, (int)mapped.RowPitch * height), (int)mapped.RowPitch);
                        }
                        else if (path.EndsWith(".tga", StringComparison.OrdinalIgnoreCase))
                        {
                            WriteTga(path, width, height, mapped);
                        }
                        else
                        {
                            WritePngAndLog(path, width, height, mapped);
                        }
                    },
                    failed,
                    _render,
                    path);
            },
            path);

        if (!read)
        {
            failed?.Invoke("the graphics device could not hand the picture back");
        }
    }

    /// <summary>Writes a picture, and tells whoever asked for it of any failure at all.</summary>
    /// <remarks>
    /// Any, and not a disk's alone: the write is the asker's own code on the drawing thread, where what nobody catches ends the viewer, and a
    /// movie that stops with its reason is the better end. It is logged whole, so a defect is not hidden. With nobody to tell, it is thrown.
    /// </remarks>
    internal static void WriteOrTell(Action write, Action<string>? failed, ILogger log, string what)
    {
        try
        {
            write();
        }
        catch (Exception failure) when (failed is not null)
        {
            log.LogError(failure, "{File} could not be written", what);
            failed(failure.Message);
        }
    }

    /// <summary>A movie's picture, which says nothing: sixty lines a second would bury the log.</summary>
    private static void WriteTga(string path, int width, int height, MappedSubresource mapped)
    {
        using FileStream file = new(path, FileMode.Create);
        TgaWriter.Write(file, width, height, new ReadOnlySpan<byte>(mapped.PData, (int)mapped.RowPitch * height), (int)mapped.RowPitch);
    }

    private void WritePngAndLog(string path, int width, int height, MappedSubresource mapped)
    {
        WritePng(_render, path, width, height, mapped);

        // **A capture said nothing at all until 2026-08-20.** Pressing F12 and getting
        // no file is indistinguishable from pressing it and missing the key, which is
        // the silent fallback this project bans everywhere else — and it cost a
        // capture run that reported success and produced nothing. The size is here
        // because a zero-byte PNG is the other way this fails quietly.
        // Guarded: `new FileInfo(path).Length` is a filesystem call, which is exactly
        // the kind of argument CA1873 exists to keep out of a disabled log.
        if (_render.IsEnabled(LogLevel.Information))
        {
            _render.LogInformation(
                "wrote {File}, {Width}x{Height}, {Kilobytes} KB, drawn with tone-map scale {Scale}, bloom {Bloom}, post-processing settled {PostProcessingSettled}; after it: {PostProcessing}",
                Path.GetFileName(path),
                width,
                height,
                new FileInfo(path).Length / 1024,
                _drawnScale,
                _drawnBloom,
                _drawnSettled,
                PostProcessingReport);
        }
    }

    /// <summary>`TF2VIEW_FRAME_HASH=1`: log every presented frame's pixel hash and its draw-input hash, for the mode 0/2 equivalence (B581).</summary>
    /// <remarks>An instrument, not a user control: a read-back every frame. Each line carries the tick the game thread handed with the frame.</remarks>
    public const string FrameHashVariable = "TF2VIEW_FRAME_HASH";

    private static readonly bool FrameHash = Environment.GetEnvironmentVariable(FrameHashVariable) == "1";

    /// <summary>The tick the next handed frame shows, for <see cref="FrameHashVariable"/>'s lines; set by the game thread before the draw.</summary>
    public double FrameLabel { get; set; }

    /// <summary>The hash of the frame last presented, taken before its swap.</summary>
    private long _frameImage;

    private void LogFrameHash(double label, (long Pose, long Particles, long Other, long Cull) inputs) =>
        _render.LogInformation("{Message}", string.Create(
            System.Globalization.CultureInfo.InvariantCulture, $"frame hash at {label:0.####}: pose {inputs.Pose:x16} particles {inputs.Particles:x16} rest {inputs.Other:x16} cull {inputs.Cull:x16} image {_frameImage:x16}"));

    private long HashBackBuffer()
    {
        long image = 0;

        ReadBackBuffer(
            (width, height, mapped) =>
            {
                StableHash hash = new();

                for (int y = 0; y < height; y++)
                {
                    hash.Bytes(new ReadOnlySpan<byte>((byte*)mapped.PData + ((uint)y * mapped.RowPitch), width * 4));
                }

                image = hash.Result;
            },
            "frame hash");

        return image;
    }

    /// <summary>Copies the back buffer to a staging texture and hands its mapped rows to <paramref name="read"/>.</summary>
    /// <returns>Whether it was handed over; false says why in the log.</returns>
    private bool ReadBackBuffer(Action<int, int, MappedSubresource> read, string what)
    {
        ComPtr<ID3D11Texture2D> back = default;

        try
        {
            SilkMarshal.ThrowHResult(_swapChain.GetBuffer(0, out back));

            Texture2DDesc description = default;
            back.GetDesc(ref description);

            description.Usage = Usage.Staging;
            description.BindFlags = 0;
            description.CPUAccessFlags = (uint)CpuAccessFlag.Read;
            description.MiscFlags = 0;

            ComPtr<ID3D11Texture2D> staging = default;

            try
            {
                SilkMarshal.ThrowHResult(
                    _device.CreateTexture2D(in description, null, ref staging));

                _context.CopyResource(staging, back);

                MappedSubresource mapped = default;
                SilkMarshal.ThrowHResult(_context.Map(staging, 0, Map.Read, 0, ref mapped));

                try
                {
                    read((int)description.Width, (int)description.Height, mapped);
                }
                finally
                {
                    _context.Unmap(staging, 0);
                }
            }
            finally
            {
                staging.Dispose();
            }

            return true;
        }
        catch (Exception failure) when (failure is InvalidOperationException or System.IO.IOException or System.Runtime.InteropServices.COMException or OutOfMemoryException)
        {
            // A capture that fails costs a picture, not the frame the user is watching.
            _render.LogWarning(failure, "reading back the viewport for {What}", what);
            return false;
        }
        finally
        {
            back.Dispose();
        }
    }

    private static void WritePng(
        ILogger render, string path, int width, int height, MappedSubresource mapped)
    {
        // Packed tightly into RGBA for PngWriter, which is this project's own encoder. It replaced
        // System.Drawing here because that assembly is Windows-only by design in modern .NET and
        // was the one thing keeping this layer on the net10.0-windows framework (D61).
        byte[] rgba = new byte[width * height * 4];

        for (int y = 0; y < height; y++)
        {
            // RowPitch, not width * 4: the driver pads rows to its own alignment.
            byte* row = (byte*)mapped.PData + ((uint)y * mapped.RowPitch);

            for (int x = 0; x < width; x++)
            {
                byte* pixel = row + (x * 4);
                int at = ((y * width) + x) * 4;

                // The back buffer is B8G8R8A8, so the bytes arrive blue first and are swapped here.
                rgba[at] = pixel[2];
                rgba[at + 1] = pixel[1];
                rgba[at + 2] = pixel[0];
                rgba[at + 3] = 255;
            }
        }

        PngWriter.Write(path, width, height, rgba);

        render.LogInformation("captured the viewport to {Path}", path);
    }

    /// <summary>Clears, draws a set of points, and presents.</summary>
    /// <param name="red">Clear colour, red channel.</param>
    /// <param name="green">Clear colour, green channel.</param>
    /// <param name="blue">Clear colour, blue channel.</param>
    /// <param name="points">Points in normalised device coordinates.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <remarks>
    /// The same <see cref="PointRenderer"/> the offscreen tests drive, given the swap chain's
    /// render target instead of a texture. That is the point of the renderer not owning a target:
    /// what the tests measure and what the window shows are the same code, not two copies that
    /// agree until one is changed.
    /// </remarks>
    public void DrawAndPresent(
        float red, float green, float blue, IReadOnlyList<ScenePoint> points)
    {
        Lock();

        // A draw like any other: of the half the game thread last culled (finding 98 §9 step 1).
        _views.Begin(HandOff());
        DrawFrame(red, green, blue, [], [], points);
    }

    /// <summary>The hand-off: the half the game thread culled, carrying the feeds it set for this frame (finding 98 §9 step 4).</summary>
    /// <returns>The half the draw reads.</returns>
    /// <remarks>**Drains first when no `SetCamera` flipped since the last hand-off** (finding 98 §9 step 5): the half is
    /// then the one last handed, which may still be drawing, and this writes its feeds. Free on every other frame, whose
    /// effects already drained (<see cref="FinishDrawBeforeEffects"/>). Counted in <see cref="HandOffs"/>, which moves the
    /// pose to its other half (B581 rung 3).</remarks>
    private ViewHalf HandOff()
    {
        if (_views.CullWasHanded)
        {
            Lock();
        }

        HandOffs++;

        // The draw handed off here takes the shadow frame last set (B702), when it draws a world, as only then does it run
        // `DrawShadowTextures`: its redraws are paid. With no map yet they stay owed, and so do they through a held freeze
        // frame, which draws no 3D view (B738 review).
        ShadowsTaken = _world is { HasMap: true } && _freezeFrameDraw != FreezeFrameDraw.Hold;

        DrawFeeds feeds = new(
            _specular, _fullbright, _debug, _phong, _worldFog, _skyFog, Tonemap, ExposureSeconds,
            ResetToneMapping: false, _freezeFrameDraw, BloomHold, ClearFogColor, ColorCorrection);

        // The take is sent with this draw; what follows it is the hold.
        if (_freezeFrameDraw == FreezeFrameDraw.Take)
        {
            _freezeFrameDraw = FreezeFrameDraw.Hold;
        }

        return _views.Hand(feeds);
    }

    /// <summary>Draws the first-person models in their own pass, as the engine does.</summary>
    /// <param name="viewmodels">The posed arms and weapon, or null when there are none.</param>
    /// <param name="camera">The viewmodel projection, or null to skip the pass.</param>
    /// <remarks>
    /// **A viewmodel is not drawn with the world's camera and cannot be made visible by moving it.**
    /// <c>CViewRender::DrawViewModels</c> keeps the view's origin and angles and replaces the
    /// projection and the depth range:
    ///
    /// <code>
    /// viewModelSetup.zNear = viewRender.zNearViewmodel;   // 1, against the world's 7
    /// viewModelSetup.fov   = viewRender.fovViewmodel;     // viewmodel_fov, 54
    /// pRenderContext->DepthRange( 0.0f, 0.1f );
    /// </code>
    ///
    /// This project drew them in the world list instead. They packed, posed, instanced and appeared
    /// in the frame's own draw summary while being nowhere on screen, and three offsets were tried
    /// against that before the pass was read — <c>docs/findings/30-viewmodel-drawing.md</c>.
    ///
    /// **The depth range is what keeps a gun out of a wall.** Every viewmodel writes into the
    /// nearest tenth of the buffer, so it is in front of all world geometry without being moved.
    /// The world's camera is restored afterwards, because the next frame's map draw assumes it.
    /// </remarks>
    private void DrawViewmodels(IReadOnlyList<ModelInstance>? viewmodels, float[]? camera)
    {
        // **Every transition, never a sample — and the difference is the whole point.** The rate
        // limited lines below report the viewmodel pass once a second, which cannot see an event
        // shorter than a second. The symptom this was added for is a weapon that vanishes for a few
        // FRAMES while a sticky charges, so a one-second sample reports "drawing 2" on both sides of
        // the gap and the gap itself never happened as far as the log is concerned.
        //
        // A change-triggered line has no such blind spot and no spam problem either: it is silent
        // while the state holds and writes exactly one line per flip, however brief. That is the
        // right shape for any state whose CHANGES are the signal.
        //
        // Information, not Debug, because the previous version of this was invisible without
        // `developer 1` — which is how a blind instrument stays blind.
        int drawing = _world is null || camera is null ? -1 : viewmodels?.Count ?? 0;

        if (drawing != _viewmodelsDrawn)
        {
            if (_render.IsEnabled(LogLevel.Debug))
            {
                _render.LogDebug(
                    "{Message}",
                    $"viewmodel pass {(_viewmodelsDrawn < 0 ? "start" : "changed")}: " +
                    $"{Describe(_viewmodelsDrawn)} -> {Describe(drawing)}");
            }

            _viewmodelsDrawn = drawing;
        }

        // **Is the camera itself usable?** The owner reports that during a dropout the ARMS vanish
        // too, not only the weapon — so the whole pass produces nothing while this instrument
        // happily reports two models drawn with a camera present. A count and a null check cannot
        // see a camera whose MATRIX is degenerate: one NaN anywhere in it sends every vertex of
        // every model to nowhere the rasteriser will accept, which is exactly "the pass ran and
        // nothing appeared".
        //
        // Checked here rather than assumed, because "camera is not null" and "camera describes a
        // view" are different claims and only the first was ever tested.
        if (camera is not null)
        {
            bool sane = true;

            foreach (float value in camera)
            {
                sane &= float.IsFinite(value);
            }

            if (!sane != _viewmodelCameraBroken)
            {
                _viewmodelCameraBroken = !sane;

                // Guarded on the work: the join below formats sixteen floats.
                if (!_render.IsEnabled(LogLevel.Debug))
                {
                    return;
                }

                _render.LogDebug(
                    "{Message}",
                    $"viewmodel camera matrix {(sane ? "RECOVERED" : "went NON-FINITE")}: " +
                    string.Join(", ", camera.Select(each => each.ToString("0.###", CultureInfo.InvariantCulture))));
            }
        }

        if (_world is null || viewmodels is not { Count: > 0 } || camera is null)
        {
            // **Which of the three, because they are different faults.** No renderer, nothing to
            // draw, or no camera — and a pass that silently does nothing looks exactly like a pass
            // that drew something invisible, which is the confusion this whole feature has lived in.
            // Rate limited for the same reason as the line below: a first-person view with nothing
            // to draw reports this EVERY frame otherwise, and a fault that persists does not become
            // more true for being said a hundred times a second.
            if (ViewmodelReportIsDue(drawing: false))
            {
                // Debug rather than Information: per-frame detail, which is what `developer 1`
                // admits and `developer 0` does not (B191). Rate limiting reduced how often this
                // line is written; it did not stop a production run writing it at all.
                _render.LogDebug(
                    "viewmodel pass skipped: world {World}, instances {Instances}, camera {Camera}",
                    _world is not null,
                    viewmodels?.Count ?? -1,
                    camera is not null);
            }

            // No view-model effect either: the engine draws the translucent view-model list only inside
            // `if ( bShouldDrawPlayerViewModel || bShouldDrawToolViewModels )` (`viewrender.cpp:1111-1150`, B734 review).
            // *Interpolated:* an empty list here stands for `ShouldDrawViewModel` being false; a first-person weapon whose
            // model failed to load also lands here, where the engine would still draw its effects.
            return;
        }

        // **Where they actually are, in world units.** Every earlier check confirmed the model was
        // packed, posed, instanced and listed — none of them said where it ended up, and "drawn
        // somewhere off screen" and "drawn nowhere" look identical from every one of them.
        // Guarded: the join below walks every viewmodel and formats nine numbers each, which is
        // exactly the work CA1873 keeps out of a disabled log.
        //
        // **And rate limited, because the guard above only asks whether anyone is listening.**
        // Measured 2026-08-24: this printed 6,534 times in two minutes — once per frame — as part of
        // a log reaching 64,425 lines and 8.2 MB at roughly 1,280 writes a second. What it answers
        // is "where did the viewmodel end up", which is a question about a PLACE and does not need
        // a fresh answer sixty times a second.
        if (_render.IsEnabled(LogLevel.Debug) && ViewmodelReportIsDue(drawing: true))
        {
            _render.LogDebug(
                "viewmodel pass: drawing {Count} at {Where}",
                viewmodels.Count,
                string.Join(
                    ", ",
                    viewmodels.Select(instance =>
                        $"{System.IO.Path.GetFileNameWithoutExtension(instance.ModelPath)} " +
                        $"at ({instance.Matrix[12]:0.#}, {instance.Matrix[13]:0.#}, {instance.Matrix[14]:0.#}) " +

                        // **Where the model's own forward tip lands in the world.** Row-major, so a
                        // model-space point times the matrix is p.x*row0 + p.y*row1 + p.z*row2 +
                        // row3. The posed arms reach about 36 units along model +X, so this is the
                        // far end of them — and comparing it against the eye says whether the model
                        // is pointing where the camera is looking or somewhere else entirely.
                        $"tip36 ({(36f * instance.Matrix[0]) + instance.Matrix[12]:0.#}, " +
                        $"{(36f * instance.Matrix[1]) + instance.Matrix[13]:0.#}, " +
                        $"{(36f * instance.Matrix[2]) + instance.Matrix[14]:0.#})")));
        }

        // **What the viewmodel pass tells the shader the eye is, said once** (B170). The reflection
        // is `reflect(-normalize(eyePosition - wpos), normal)`, and `eyePosition` is not passed in —
        // it is DERIVED from this pass's own camera by inverting it (`EyePosition.From`). Every
        // offscreen measurement of the reflection came back inside its material's tint, including on
        // the real weapon model at eye range, so what is left is the state this pass supplies that
        // no harness can reach.
        //
        // Compared against where the models actually are, which the line below prints: if the eye
        // and the weapon disagree, the reflection is being computed from a view direction that is
        // not the viewer's, and it would sample the cube somewhere arbitrary — which is the shape of
        // a wash rather than a highlight.
        if (!_reportedViewmodelEye)
        {
            _reportedViewmodelEye = true;

            _render.LogInformation(
                "{Message}",
                $"viewmodel pass eye: {(EyePosition.From(camera) is { } eye
                    ? $"({eye.X:0.#}, {eye.Y:0.#}, {eye.Z:0.#})"
                    : "NONE — the camera would not invert, so the shader reflects nothing")}");
        }

        // **The light each viewmodel instance actually carries into the draw** (B170). The scene
        // computes a healthy cube at the eye — luminance 0.2344 measured in that control room — and
        // the weapon still renders at about linear 0.004, roughly twenty times darker than TF2's in
        // the same place. Between those two numbers there is exactly one link nothing has reported:
        // whether the cube reaches the instance the renderer is handed.
        if (!_reportedViewmodelInstanceLight)
        {
            _reportedViewmodelInstanceLight = true;

            _render.LogInformation(
                "{Message}",
                "viewmodel instance light: " + string.Join(
                    "; ",
                    viewmodels.Select(instance =>
                        $"{System.IO.Path.GetFileNameWithoutExtension(instance.ModelPath)} " +
                        $"{(instance.Light is { } cube
                            ? $"cube +Z ({cube.PositiveZ.Red:0.###}, {cube.PositiveZ.Green:0.###}, " +
                              $"{cube.PositiveZ.Blue:0.###}), -Z ({cube.NegativeZ.Red:0.###}, " +
                              $"{cube.NegativeZ.Green:0.###}, {cube.NegativeZ.Blue:0.###})"
                            : "NO CUBE — the shader draws it at full brightness")}, " +
                        $"sun {(instance.Sun is null ? "none" : "reaching")}, " +
                        $"bones {instance.Bones?.Count ?? 0}")));
        }

        Viewport near = PixelCentre.Scene(
            0f, 0f, _width, _height, ViewmodelPass.DepthMinimum, ViewmodelPass.DepthMaximum);

        _context.RSSetViewports(1, in near);

        // **The debug state travels with the camera, and omitting it is what B187 was.** This called
        // the same method with three arguments, and every remaining parameter is OPTIONAL — so the
        // viewmodel pass silently ran with `surfaceColours: false, specular: true,
        // fullbright: Off, debug: default` while the world around it ran with whatever the user had
        // chosen. `mat_drawflat`, `mat_luxels`, `mat_normalmaps`, `mat_bumpbasis` and
        // `mat_fullbright` therefore changed the world and left the weapon in hand alone.
        //
        // **In TF2 these are material-system overrides**, applied to everything drawn rather than to
        // a pass, so a viewmodel exempt from them is a departure nobody chose.
        //
        // **It cost more than the debug views themselves**: B170 is washed-out viewmodels, and the
        // tools built to diagnose exactly that could not be pointed at the thing that was wrong.
        //
        // Defaults on a parameter list are what made this invisible — the call compiled, ran, and
        // drew something plausible. Passing them explicitly is the whole fix.
        _world.SetCamera(
            _device,
            _context,
            camera,
            Drawn.WorldCamera?.Colours ?? false,
            Drawn.Feeds.Specular,
            Drawn.Feeds.Fullbright,
            Drawn.Feeds.Debug,
            Drawn.Feeds.Phong,
            // The world's fog: the viewmodel pass runs inside the main view, after EnableWorldFog.
            Drawn.Feeds.WorldFog);
        _context.OMSetDepthStencilState(_depthOn, 0);

        // **No depth clear, which is the engine's arrangement.** Source compresses the viewmodel
        // into the near tenth of the buffer instead, and only clears under Portal. Clearing was
        // tried here as a diagnostic and changed nothing, which is how depth was ruled out.

        foreach (ModelInstance instance in viewmodels)
        {
            // **Is the model collapsed rather than absent?** The pass draws it every frame and it is
            // still not on screen, so the remaining candidates are all about the POSE — and a
            // skinned model whose bones go degenerate occupies no pixels while reporting a perfectly
            // ordinary draw. The launcher is five bones merged onto the arms and only four of them
            // match by name, which is exactly the shape that produces one unset matrix.
            //
            // Transition-logged, like the pass count above, because the event is a few frames long:
            // a sample would sit on either side of it and see nothing.
            //
            // **The arms are passed as the reference, because "is it posed" was the wrong
            // question.** A weapon can have perfectly valid, non-collapsed bones and still be four
            // thousand units from the hands — which is a viewmodel that is simply not on screen, and
            // reads on screen as no viewmodel at all. Measured on the Iron Bomber, whose bones came
            // back `0 of 4 degenerate, span 31.11` and centred 4,400 units from the arms.
            ReportBonesIfDegenerate(instance, viewmodels[0]);

            if (instance.Bones is { Count: > 0 } bones)
            {
                _world.SetBones(_context, bones);
            }

            _world.DrawModel(
                _context,
                instance.ModelPath,
                instance.Matrix,
                _world.ModelBatches(instance.ModelPath, instance.Frame),
                instance.Light,
                instance.Sun,
                instance.Blend,
                instance.Bones?.Count ?? 0,
                instance.SkinSwap,

                // **Whole, because a viewmodel is drawn in one pass here.** This filtered to opaque
                // materials only, so a weapon's blended parts — a scope lens, a glow, a cloaked
                // spy's own hands — were dropped and nothing said so. Valve keeps two viewmodel
                // lists (`viewrender.cpp:1150` draws the translucent one with STUDIO_TRANSPARENCY);
                // this project has one, and drawing the whole model in it loses nothing where
                // filtering lost the blended half outright.
                ModelPass.EntireModel,
                instance.BodyParts,
                instance.Body,
                // Culled normally, per material, like everything else. Drawing both sides was tried
                // as a diagnostic and changed nothing, which ruled winding out.
                instance.Mirrored,

                // **The whole of B170.** A viewmodel is always skinned, so its matrix is identity
                // and its translation reads (0, 0, 0) — every weapon reflected the cubemap nearest
                // the MAP ORIGIN, thousands of units from the player, at whatever brightness that
                // cube happened to hold. This is where it stands instead.
                origin: instance.Origin,

                // **The lamps near the weapon**, which is the whole point for a viewmodel: it sits
                // at the player's eye, the position in the scene most reliably under whatever light
                // the player is walking beneath (B170).
                locals: instance.Locals,

                // Always null on a viewmodel — only a corpse sets one — but passed rather than
                // omitted so the four draw sites stay one shape (B325).
                overrideMaterial: instance.MaterialOverride,

                // Always null on a viewmodel's own three, and passed anyway so the four draw sites
                // stay one shape — a painted weapon a player HOLDS is a world model (B330).
                paint: instance.Paint,
                burn: instance.Burn,
                urine: instance.Urine,
                glow: instance.Glow?.Multiplier, conditions: instance.Conditions,

                // A cloaking spy's own arms and weapon — `invis` on every viewmodel material.
                cloak: instance.Cloak,

                // Always null on a viewmodel, passed so the draw sites stay one shape (B513).
                flex: instance.Flex,
                flexRange: instance.FlexRange,
                eyes: instance.Face?.Eyes is { Length: > 0 } eyeShading ? eyeShading : null,
                mouth: instance.Face?.Mouth,
                weaponSkin: instance.WeaponSkin,

                // `C_BaseViewModel::DrawModel` sets both itself (c_baseviewmodel.cpp:306-321, B974).
                alpha: instance.Alpha / (float)RenderGroups.FullyOpaque,
                modulate: instance.Color);
        }

        // **Then the view-model effects, `DrawRenderablesInList( translucentViewModelList )`** (`viewrender.cpp:1150`,
        // B734): after the viewmodels, through their camera and depth range.
        DrawViewModelEffects(camera);

        // **Both of the pass's changes are put back, and forgetting the camera was a real defect.**
        // The world's camera constant is set when the VIEW changes rather than every frame, so a
        // pass that leaves its own projection behind is not corrected next frame — the whole map
        // then draws at the viewmodel's 54 degrees instead of the world's, which looks like a
        // zoom nobody asked for and is visible immediately.
        Viewport whole = PixelCentre.Scene(0f, 0f, _width, _height);
        _context.RSSetViewports(1, in whole);

        ReapplyCamera(Drawn);
    }

    /// <summary>
    /// The main view's view-model effects (<see cref="ParticlePass.ViewModel"/>, B734), through the viewmodel camera in its
    /// near depth range, the viewport put back after.
    /// </summary>
    private void DrawViewModelEffects(float[] camera)
    {
        if (_mainPlaced.ViewModel.Count == 0)
        {
            return;
        }

        Viewport near = PixelCentre.Scene(0f, 0f, _width, _height, ViewmodelPass.DepthMinimum, ViewmodelPass.DepthMaximum);

        _context.RSSetViewports(1, in near);

        // `DrawViewModels` comes after `DisableFog()` (`viewrender.cpp:2132`, `:2160`; B1109).
        // All of them under one copy of the frame: `DrawViewModels` takes it before the first (`viewrender.cpp:1000-1016`, `:1144-1146`).
        DrawParticleBatches(
            _mainPlaced.ViewModel, camera, new WaterFrameTarget(_backBufferView, _depthView, _width, _height), (null, default), oneEffect: true);

        Viewport whole = PixelCentre.Scene(0f, 0f, _width, _height);

        _context.RSSetViewports(1, in whole);
        WorldRenderer.ResetBlend(_context);
        _context.OMSetDepthStencilState(_depthOn, 0);
    }

    /// <summary>
    /// One vgui panel's 3D paint — `CPotteryWheelPanel::Paint` (matsys_controls/potterywheelpanel.cpp:842) between
    /// `Begin3DPaint` and `End3DPaint` — drawn at its place in the HUD's paint order.
    /// </summary>
    /// <param name="draw">The panel's rectangle, camera and models.</param>
    /// <remarks>
    /// `Begin3DPaint` (vguimatsurface `CMatSystemSurface_Begin3DPaint`, 0x180008db0) sets the viewport to the whole panel,
    /// unclipped; `CPotteryWheelPanel::Paint` then clears depth — colour only for a render texture, which the HUD's panels
    /// are not (`render_texture` 0) — and draws with its own camera, depth tested. `End3DPaint` puts the HUD's full-screen
    /// viewport back.
    /// **Interpolated:** the whole depth buffer is cleared where Source's `ClearBuffers` clears the viewport; nothing after the
    /// HUD begins reads the world's depth, and every later panel clears its own, so what is drawn is the same.
    /// </remarks>
    private void DrawPanelModels(VguiModelDraw draw)
    {
        if (_world is null || draw.Wide <= 0 || draw.Tall <= 0)
        {
            return;
        }

        Viewport panel = PixelCentre.Scene(draw.X, draw.Y, draw.Wide, draw.Tall);

        _context.RSSetViewports(1, in panel);
        _context.ClearDepthStencilView(_depthView, (uint)ClearFlag.Depth, 1f, 0);
        DrawFeeds feeds = Drawn.Feeds;

        _world.SetCamera(
            _device, _context, draw.Camera, Drawn.WorldCamera?.Colours ?? false, feeds.Specular, feeds.Fullbright, feeds.Debug,
            feeds.Phong);
        _context.OMSetDepthStencilState(_depthOn, 0);

        foreach (ModelInstance instance in draw.Models)
        {
            if (instance.Bones is { Count: > 0 } bones)
            {
                _world.SetBones(_context, bones);
            }

            _world.DrawModel(
                _context,
                instance.ModelPath,
                instance.Matrix,
                _world.ModelBatches(instance.ModelPath, instance.Frame),
                instance.Light,
                instance.Sun,
                instance.Blend,
                instance.Bones?.Count ?? 0,
                instance.SkinSwap,
                ModelPass.EntireModel,
                instance.BodyParts,
                instance.Body,
                instance.Mirrored,
                origin: instance.Origin,
                locals: instance.Locals,
                overrideMaterial: instance.MaterialOverride,
                paint: instance.Paint,
                burn: instance.Burn,
                urine: instance.Urine,
                glow: instance.Glow?.Multiplier, conditions: instance.Conditions,
                cloak: instance.Cloak,
                flex: instance.Flex,
                flexRange: instance.FlexRange,
                eyes: instance.Face?.Eyes is { Length: > 0 } eyeShading ? eyeShading : null,
                mouth: instance.Face?.Mouth,
                weaponSkin: instance.WeaponSkin);
        }

        // `CBaseModelPanel::PostPaint3D` renders the panel's particles after its models, under its camera
        // (basemodel_panel.cpp:904-912).
        _panelParticles.Clear();
        Drawable(draw.Particles ?? [], _panelParticles);
        DrawParticleBatches(_panelParticles, draw.Camera, fogView: (null, default));

        // `End3DPaint`: the HUD's own viewport, depth off, and the world's camera constant back for next frame.
        Viewport whole = new(0f, 0f, _width, _height, 0f, 1f);

        _context.RSSetViewports(1, in whole);
        _context.OMSetDepthStencilState(_depthOff, 0);
        ReapplyCamera(Drawn);
    }

    /// <summary>When the viewmodel pass last reported, so it cannot report per frame.</summary>
    private long _viewmodelReportedAt;

    /// <summary>Whether a second has passed since the viewmodel pass last said anything.</summary>
    /// <remarks>
    /// **A rate limit rather than a level, because these lines are wanted by DEFAULT.** They answer
    /// "did the viewmodel draw, and where" — the questions this feature has spent its whole life
    /// failing to answer — so hiding them behind `developer 1` would take away the thing that made
    /// them worth writing. What was wrong was the frequency, not the level: 6,534 identical lines in
    /// two minutes, one per frame, in a log that reached 64,425 lines and 8.2 MB.
    ///
    /// One a second keeps the answer available and costs nothing measurable.
    /// </remarks>
    /// <summary>Whether the viewmodel pass should report, given what it is about to say.</summary>
    /// <param name="drawing">Whether the pass drew this frame, as opposed to declining.</param>
    /// <returns>Whether to write the line.</returns>
    /// <remarks>
    /// **A CHANGE reports at once; only an unchanged state waits for the throttle** (B266). This
    /// was a bare one-second timer, so the first frame after the pass started or stopped drawing
    /// could sit unreported for most of a second — and that is the moment the line exists to
    /// record. `docs/memory/instrument-bugs-outnumber-decoder-bugs.md#log-the-event-not-a-sample-of-it` is the rule: transition logs, not
    /// samples.
    ///
    /// **It also priced four tests.** Every negative viewmodel test synchronises by waiting for
    /// this line to appear after a camera change — the honest way to observe "the pass ran and
    /// declined" — so each paid a throttle interval rather than a frame. Measured on the UI suite:
    /// `ThirdPerson_WhileChasing_DrawsNoViewmodel` 1.96s,
    /// `SwitchCameraModeWhileThePlaylistHasFocus` 1.92s, `CycleTargetButton_InTheFreeCamera` 1.90s
    /// and `TheViewmodel_IsNotDrawnInTheFreeCamera` 1.63s, out of 20.9s of test time.
    ///
    /// The throttle is kept for the repeat, which is what it was for: a pass that declines every
    /// frame still says so at most once a second rather than a hundred times.
    /// </remarks>
    private bool ViewmodelReportIsDue(bool drawing)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();

        if (drawing != _viewmodelWasDrawing)
        {
            _viewmodelWasDrawing = drawing;
            _viewmodelReportedAt = now;

            return true;
        }

        if (now - _viewmodelReportedAt < ViewmodelRepeatTicks)
        {
            return false;
        }

        _viewmodelReportedAt = now;
        return true;
    }

    /// <summary>How long an UNCHANGED viewmodel state waits before repeating itself.</summary>
    /// <remarks>
    /// **A tenth of a second rather than a whole one** (B266). The throttle exists because a pass
    /// that declines every frame would otherwise write this a hundred times a second; at a tenth
    /// it writes ten, which is a few hundred lines across a whole test run and still nothing next
    /// to the 21,745 that one model produced before the flood was fixed.
    ///
    /// **The second was priced by anything asking "is it STILL declining".** A change reports at
    /// once, so a test observing a transition is already fast; a test asserting a steady state has
    /// to see a fresh line after its own baseline, and that could only arrive on the throttle.
    /// Measured: three such tests at 1.5-1.6s each out of 17s of test time, nearly all of it this
    /// interval.
    /// </remarks>
    private static readonly long ViewmodelRepeatTicks =
        System.Diagnostics.Stopwatch.Frequency / 10;

    /// <summary>Whether the pass drew last time it reported, so a flip can report at once.</summary>
    /// <remarks>
    /// Starts as though it had drawn, so the first SKIP of a run is itself a change and is
    /// reported — which is the case a viewer with no demo open is in.
    /// </remarks>
    private bool _viewmodelWasDrawing = true;

    /// <summary>
    /// The <c>point_camera</c>s the monitors render this frame, in <c>DrawMonitors</c>' order; the last is the one
    /// <c>_rt_Camera</c> shows (B511, B715).
    /// </summary>
    /// <remarks>Set beside the fog before <see cref="SetCamera(FreeCamera, bool)"/>, which builds each view from it, into the
    /// half's <see cref="ViewHalf.Monitors"/> that the monitor pass reads. Game-thread only (finding 98 §9 step 4).</remarks>
    public IReadOnlyList<Tf2DemoSalvage.Core.Scene.ScenePointCamera> MonitorCameras { get; set; } = [];

    /// <summary>Whether the monitor pass runs — Valve's <c>cl_drawmonitors</c>, default 1 (`viewrender.cpp:168`).</summary>
    public bool DrawMonitors { get; set { Lock(); field = value; } } = true;

    /// <summary>Valve's <c>mat_disable_bloom</c>, default 0 (`viewpostprocess.cpp:57`): no bloom pass.</summary>
    public bool DisableBloom { get; set { Lock(); field = value; } }

    /// <summary>Valve's <c>mat_colorcorrection</c>: whether a map's color tables are applied (B1253).</summary>
    public bool ColorCorrects { get; set { Lock(); field = value; } } = true;

    /// <summary>The size a material's base texture is read from, for a test.</summary>
    internal (int Width, int Height, int Levels) SizeOnDevice(int material) => _world?.SizeOnDevice(material) ?? default;

    /// <summary>Valve's <c>mat_picmip</c> (B1262): a change puts every texture up again at once, as TF2's re-download does (`materialsystem.dll` `0x1800192d0`).</summary>
    /// <remarks>A texture that cannot be made leaves no world rather than half of one, as at the load (`WorldPresenter.Project`), and the map is read again.</remarks>
    public int? PicMip
    {
        get;
        set
        {
            Lock();

            if (field == value)
            {
                return;
            }

            field = value;
            Picmip.Set(_device, value);

            // The HUD's go up again at its next draw.
            _vgui?.Dispose();
            _vgui = null;

            try
            {
                if (_worldAssets is { } assets && HasWorldTextures)
                {
                    PutUpWorldTextures(assets, again: true);
                }

                SetSkyFaces(_skyFaces);
                UploadDetailSheet();
            }
            catch (Exception failure) when (failure is System.Runtime.InteropServices.ExternalException or InvalidOperationException or System.IO.IOException or System.IO.InvalidDataException)
            {
                _render.LogWarning(failure, "putting the textures up again for mat_picmip");
                ClearWorld();
            }
        }
    }

    /// <summary>What holds a texture made before the last <see cref="PicMip"/>, or would: for a test.</summary>
    internal (int Sky, int Grass, bool Hud, int Sheets) SizesOnDevice() =>
        (_skyTextures.Count == 0 ? 0 : WorldRenderer.SizeOf(_skyTextures[0]).Width,
            _detailSheet.Handle is null ? 0 : WorldRenderer.SizeOf(_detailSheet).Width,
            _vgui is not null,
            _particleSheets.Count + _storedSheets.Count + _refractNormals.Count);

    /// <summary>Valve's <c>r_glint_alwaysdraw</c> and <c>r_glint_procedural</c>, default 0: handed to the eyes (B725).</summary>
    public Scene.GlintSwitches EyeGlint
    {
        get;
        set
        {
            Lock();
            field = value;

            if (_world is not null)
            {
                _world.Glint = value;
            }
        }
    }

    /// <summary>Valve's <c>r_lightmap_bicubic</c>: handed to the world's lightmap reads (<see cref="WorldRenderer.BicubicLightmap"/>, B679).</summary>
    public bool BicubicLightmap
    {
        get;
        set
        {
            Lock();
            field = value;

            if (_world is not null)
            {
                _world.BicubicLightmap = value;
            }
        }
    }

    /// <summary>Valve's <c>mat_filterlightmaps</c>, handed to the world's lightmap reads (<see cref="WorldRenderer.FilterLightmaps"/>, B1084).</summary>
    public bool FilterLightmaps
    {
        get;
        set
        {
            Lock();
            field = value;

            if (_world is not null)
            {
                _world.FilterLightmaps = value;
            }
        }
    } = true;

    /// <summary>Valve's <c>mat_bumpmap</c>, default 1: handed to the world renderer's binds (<see cref="WorldRenderer.DrawBumped"/>, B720).</summary>
    public bool BumpMap
    {
        get;
        set
        {
            Lock();
            field = value;

            if (_world is not null)
            {
                _world.DrawBumped = value;
            }
        }
    } = true;

    /// <summary>
    /// Valve's <c>mat_force_tonemap_scale</c>, default 0 (`viewpostprocess.cpp:1128`): above zero, the tone-map
    /// scale is reset to exactly this every frame and the histogram is not consulted (`SetToneMapScale`, `:1143-1148`).
    /// </summary>
    public float ForceToneMapScale { get; set { Lock(); field = value; } }

    /// <summary>Valve's <c>r_shader_srgb</c>, default 0: handed to the world's height-fog colour (<see cref="WorldRenderer.ShaderSrgb"/>).</summary>
    public int ShaderSrgb
    {
        get;
        set
        {
            Lock();
            field = value;

            if (_world is not null)
            {
                _world.ShaderSrgb = value;
            }
        }
    }

    /// <summary>Valve's <c>cl_drawhud</c>, default 1: whether the HUD pass runs.</summary>
    public bool DrawHud { get; set { Lock(); field = value; } } = true;

    /// <summary>
    /// What the main view hides and a monitor draws: the local player, whom TF2 force-draws for the pass
    /// (<c>ForceTempForceDraw</c>, `viewrender.cpp:3266-3287`).
    /// </summary>
    public IReadOnlyList<ModelInstance> MonitorOnlyModels { get; set { Lock(); field = value; } } = [];

    /// <inheritdoc/>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> WaterViewEntries { get; set { Lock(); field = value; } } = [];

    /// <inheritdoc/>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> MonitorViewEntries { get; set { Lock(); field = value; } } = [];

    /// <summary>
    /// <c>DrawMonitors</c> (`viewrender.cpp:2074-2081`, `:3240-3293`): before the main view, every camera of the half in the
    /// walk's order, each a whole view into the one <c>_rt_Camera</c> (B715), whether or not a material shows it (B737).
    /// </summary>
    /// <returns>Each camera's under-water overlay in the walk's order, and whether it drew: what <see cref="FrameUnderwaterOverlay"/>
    /// reads. Reused.</returns>
    private List<(ScreenOverlayMaterial? Overlay, bool Drew)> DrawMonitorPasses(IReadOnlyList<ModelInstance> models, Viewport viewport)
    {
        _monitorOverlays.Clear();

        for (int at = 0; at < Drawn.MonitorCount; at++)
        {
            MonitorHalf monitor = Drawn.Monitors[at];

            _monitorOverlays.Add((monitor.Water.UnderwaterOverlay, DrawMonitorPass(monitor, at, models, viewport)));
        }

        return _monitorOverlays;
    }

    private readonly List<(ScreenOverlayMaterial? Overlay, bool Drew)> _monitorOverlays = [];

    /// <summary><c>DrawOneMonitor</c> (`viewrender.cpp:3168-3238`): one camera's whole view into <c>_rt_Camera</c>.</summary>
    /// <returns>Whether the camera drew, and so whether its under-water view could set the frame's overlay.</returns>
    private bool DrawMonitorPass(MonitorHalf monitor, int at, IReadOnlyList<ModelInstance> models, Viewport viewport)
    {
        // Every active camera, whatever the map's materials bind: `_rt_Camera` always exists in the engine (B737).
        if (!DrawMonitors || _world is not { } world || monitor.View is not { } view)
        {
            return false;
        }

        Core.Scene.ScenePointCamera pointCamera = monitor.Camera;
        float[] matrix = view.ToMatrix();

        // **The world from the CAMERA's eye**: `ViewDrawScene` builds the monitor view's own visible set, and the main
        // view's frustum would leave out exactly what a mirror shows — everything behind the player. Culled with the main
        // view on the game thread (`SetCamera`), so the monitor's shadows are cut from the same surfaces (B702).
        IReadOnlyList<WorldBatch>? monitorBatches = monitor.Batches;

        IReadOnlyList<WorldBatch>? mainBatches = world.VisibleBatches;
        (TranslucentLeafRuns? Translucent, IReadOnlyList<WorldBatch>? Overlays) mainLists = (world.TranslucentLeaves, world.Overlays);

        // **Its own collation** (B711): the scene collated the monitor's pruned world list under its frustum, and the entries
        // index the frame's models. Without one (no cull this frame), the main view's models as before. The force-drawn local
        // player joins either way.
        _waterViewModels = models;

        // The scene's entries are per collated monitor (`Views`), so this camera's are at its place among those.
        int collatedAt = 0;

        for (int before = 0; before < at; before++)
        {
            collatedAt += Drawn.Monitors[before].Collated ? 1 : 0;
        }

        IReadOnlyList<int>? monitorLeaves = monitor.Collated ? monitor.Cull.Leaves : null;
        IReadOnlyList<ViewEntry>? entries = monitor.Collated && collatedAt < MonitorViewEntries.Count
            ? MonitorViewEntries[collatedAt]
            : null;
        RenderableView? monitorView = entries is not null && monitorLeaves is not null
            ? MonitorRenderable(monitor.Water.MainPruned?.Leaves ?? monitorLeaves, view, view.Frustum())
            : null;
        List<int>? monitorActual = monitorView is { } listed
            ? monitor.Water.MainPruned?.Actual ?? IdentityPlaces(listed.Leaves.Count)
            : null;
        List<ModelInstance>? unlisted = monitorView is null ? [.. models, .. MonitorOnlyModels] : null;

        world.VisibleBatches = monitorBatches;

        // Its own blended runs and overlays with them (B711). A map without a cull has one answer for every view, the main one's.
        (world.TranslucentLeaves, world.Overlays) = monitorBatches is not null && monitor.Lists is { } own
            ? (own.Translucent, own.Overlays)
            : mainLists;

        // Its own water views under its own fog, the under-water refraction through its own target (B711). From inside a
        // volume its world view draws under the volume's fog instead, as the main view's does (`SetFogVolumeState`).
        Core.Scene.SceneFog? monitorFog = pointCamera.DrawnFog;
        Core.Scene.SceneFog? monitorMainFog = monitor.Water.WaterMainFog ?? monitorFog;
        WaterDraw? monitorWater = monitor.Water.WaterDraw is { } planned
            ? planned with { Frame = world.CameraFrame, Fog = monitorFog, MonitorAt = at }
            : null;

        world.DrawMonitor(
            _context,
            matrix,
            monitorMainFog,
            through =>
            {
                if (DrawSkybox && _skybox is { HasSky: true } sky)
                {
                    sky.Draw(_device, _context, view.Origin, through, view.FarZ, world.LinearLightScale);
                }
            },
            () =>
            {
                // `DrawOpaqueRenderables` then `DrawTranslucentRenderables` with its translucent world, over its own list,
                // interleaved leaf by leaf as the main view's (`CSimpleWorldView::Draw`, `viewrender.cpp:5705-5751`), with
                // the detail props of its own build around the point camera.
                bool drewTranslucent = false;
                PlacedEffects? monitorEffects =
                    monitor.Collated && collatedAt < _monitorPlaced.Count ? _monitorPlaced[collatedAt] : null;

                if (unlisted is not null || !DrawEntities)
                {
                    // No walk to sort its effects into. Its opaque sprites and rope cache first, before the entities, whose
                    // translucent models draw in the same call (B734 review); then each effect after the entities, as before
                    // B734 (Fable review), then its no-Z pass (B734). `r_drawentities 0` draws none of them: the translucent
                    // and no-Z passes both ask `ShouldDrawEntities()` (`viewrender.cpp:4431`, `:4566`).
                    PlacedEffects? drawn = DrawEntities ? monitorEffects : null;

                    if (drawn is not null)
                    {
                        DrawOpaqueParticles(drawn, matrix, world.CameraFrame, (monitorMainFog, view.Origin));
                    }

                    if (unlisted is not null)
                    {
                        DrawViewEntities(unlisted, view.Origin, view.Basis().Forward);
                    }

                    if (drawn is not null)
                    {
                        if (drawn.Singletons.Count > 0)
                        {
                            DrawParticleBatches(drawn.Singletons, matrix, world.CameraFrame, (monitorMainFog, view.Origin));
                        }

                        for (int effect = 0; effect < drawn.Used; effect++)
                        {
                            DrawEffectEntry(drawn, effect, matrix, world.CameraFrame, (monitorMainFog, view.Origin));
                        }

                        DrawIgnoringDepth(
                            drawn, view.Origin, view.Basis().Forward, 0, matrix, world.CameraFrame, (monitorMainFog, view.Origin));
                        WorldRenderer.ResetBlend(_context);
                        _context.OMSetDepthStencilState(_depthOn, 0);
                    }
                }
                else
                {
                    DrawViewRenderables(new SubViewDraw(
                        entries, MonitorOnlyModels, monitorView, matrix, monitor.Detail, null, monitorActual,
                        monitor.Detail.Leaves, MonitorDetailSlots(at).View.Buffer, WaterTarget: false,
                        monitorEffects, world.CameraFrame, (monitorMainFog, view.Origin)));
                    WorldRenderer.ResetBlend(_context);
                    _context.OMSetDepthStencilState(_depthOn, 0);
                    drewTranslucent = true;
                }

                // **Its own sprites and strips** (B711), with its renderables, through its camera; its effects drew in its
                // walk (B734).
                if (monitor.Collated && collatedAt < _monitorParticleBatches.Count && _monitorParticleBatches[collatedAt].Count > 0)
                {
                    DrawParticleBatches(_monitorParticleBatches[collatedAt], matrix, world.CameraFrame, (monitorMainFog, view.Origin));
                    WorldRenderer.ResetBlend(_context);
                    _context.OMSetDepthStencilState(_depthOn, 0);
                }

                return drewTranslucent;
            },
            () =>
            {
                world.VisibleBatches = mainBatches;
                (world.TranslucentLeaves, world.Overlays) = mainLists;
                _context.RSSetViewports(1, in viewport);
                _context.OMSetRenderTarget(_backBufferView, _depthView);
                _context.OMSetDepthStencilState(_depthOn, 0);
                ReapplyCamera(Drawn);
            },
            () =>
            {
                // `PixelVisibility_EndCurrentView` under `VIEW_MONITOR`, against the monitor's own depth (`:5556-5560`).
                if (collatedAt < _monitorOcclusionProxies.Count && monitor.Collated &&
                    _monitorOcclusionProxies[collatedAt] is { Count: > 0 } proxies)
                {
                    _occlusion ??= OcclusionQueries.Create(_device);
                    _occlusion.Issue(_device, _context, proxies, matrix, RenderableViews.MonitorGlowView);
                    WorldRenderer.ResetBlend(_context);
                    _context.OMSetDepthStencilState(_depthOn, 0);
                }
            },
            monitorWater,
            monitor.Water.SimpleViewDraws,
            monitor.Water.WaterMainClear,
            at);

        return true;
    }

    /// <summary>
    /// The frame's under-water overlay: the last one an under-water view set (B711). <c>RenderView</c> shuts it down first
    /// (`viewrender.cpp:2030`), each <c>CUnderWaterView::Setup</c> sets it on the one <c>CViewRender</c>
    /// (<c>m_pMainView->SetWaterOverlayMaterial</c>, `:6115-6128`), and the monitors draw before the main view
    /// (`:2074-2081`). <c>DrawUnderwaterOverlay</c> draws it once, over the main screen after the viewmodels (`:2160-2162`).
    /// </summary>
    /// <param name="main">The main view's, or null when it set none.</param>
    /// <param name="monitors">Each monitor camera's, or null, and whether it drew this frame, in <c>DrawMonitors</c>' order
    /// (B715): a dry camera after one under water leaves that one's set.</param>
    /// <returns>The overlay, or null.</returns>
    internal static ScreenOverlayMaterial? FrameUnderwaterOverlay(
        ScreenOverlayMaterial? main, IReadOnlyList<(ScreenOverlayMaterial? Overlay, bool Drew)> monitors)
    {
        ScreenOverlayMaterial? set = null;

        foreach ((ScreenOverlayMaterial? overlay, bool drew) in monitors)
        {
            if (drew && overlay is not null)
            {
                set = overlay;
            }
        }

        return main ?? set;
    }

    /// <summary>Re-sends the remembered world camera with the CURRENT debug modes.</summary>
    /// <remarks>
    /// **Two bugs lived in the three lines this replaces, and they had the same cause.**
    ///
    /// The restore after the viewmodel pass passed only the matrix, the category switch and the
    /// height cut — so specular, fullbright and the debug views were reset to their defaults every
    /// time a viewmodel drew. A restore that does not restore everything is the same failure as a
    /// pass that does not establish its own state (B154), from the other end.
    ///
    /// And the mode setters cleared `_worldCamera` to force an update, which does the opposite:
    /// forgetting the camera means the restore is skipped, so a mode change reached the GPU only
    /// when something else happened to call SetCamera. The owner saw exactly that — a mode would
    /// appear "if u move the camera or disable or enable reflections", and immediately when it did,
    /// so it was never a loading delay. Reflections looked like an exception only because its
    /// handler also rebuilt the world.
    ///
    /// The modes are read from the fields rather than captured, so there is one place they come
    /// from and adding another cannot be forgotten here.
    /// </remarks>
    /// <summary>A half's context uploads, played when its draw begins (finding 98 §9 step 2).</summary>
    /// <param name="half">The half about to draw.</param>
    /// <param name="camera">The camera recorded for it since its last draw, or null.</param>
    /// <remarks>**Before `DrawFrame` sets the frame's scale**, so the camera upload carries the previous frame's end value;
    /// `SetToneMappingScaleLinear` then writes the frame's own into the same constants (B636).</remarks>
    private void ReplayUploads(ViewHalf half, CameraUpload? camera)
    {
        // `SetObserverTarget`'s reset, before anything reads the exposure (finding 98 §9 step 4).
        if (half.Feeds.ResetToneMapping)
        {
            ResetToneMapping();
        }

        // **The half's runs into the renderer** (step 3): the cull writes only its half, so the draw installs what it was handed.
        if (_world is not null)
        {
            half.InstallInto(_world);
        }

        if (_world is not null && camera is { } c)
        {
            _world.SetCamera(
                _device, _context, c.Matrix, c.Colours, c.Specular, c.Fullbright, c.Debug, c.Phong,
                half.Water.WaterMainFog ?? half.Feeds.WorldFog);
        }

        // **The device has one detail buffer and each half its own quads**: sent in DRAW order, when it holds another key's.
        if (_detailSprites is not null && _views.TakeDetailUpload(half))
        {
            _detailSprites.Upload(_device, _context, half.Detail.Corners);
        }

        // The other views' own sprites, each in a buffer of its own, sent when they differ from what it holds (B711).
        UploadDetail(_reflectionDetail, half, half.Water.ReflectionDetailBuiltFor, half.Water.ReflectionDetailCorners);
        for (int at = 0; at < half.MonitorCount; at++)
        {
            MonitorHalf monitor = half.Monitors[at];
            (DetailSpriteSlot view, DetailSpriteSlot reflection) = MonitorDetailSlots(at);

            UploadDetail(view, half, monitor.Detail.BuiltFor, monitor.Detail.Corners);
            UploadDetail(reflection, half, monitor.Water.ReflectionDetailBuiltFor, monitor.Water.ReflectionDetailCorners);
        }

        UploadDetail(_skyDetail, half, half.SkyDetail.BuiltFor, half.SkyDetail.Corners);
    }

    /// <summary>Records <paramref name="half"/>'s world camera for its draw to send: the game-thread side of
    /// <see cref="ReapplyCamera"/>, whose draw-time restores stay immediate.</summary>
    /// <param name="half">The half being culled.</param>
    private void RecordCamera(ViewHalf half)
    {
        if (_world is null || half.WorldCamera is not { } camera)
        {
            return;
        }

        half.RecordCamera(new CameraUpload(
            camera.Matrix, camera.Colours, _specular, _fullbright, _debug, _phong));
    }

    /// <param name="half">The half being drawn, whose camera and feeds are put back: draw-time only (step 3).</param>
    private void ReapplyCamera(ViewHalf half)
    {
        if (_world is null || half.WorldCamera is not { } restore)
        {
            return;
        }

        DrawFeeds feeds = half.Feeds;

        _world.SetCamera(
            _device,
            _context,
            restore.Matrix,
            restore.Colours,
            feeds.Specular,
            feeds.Fullbright,
            feeds.Debug,
            feeds.Phong,
            half.Water.WaterMainFog ?? feeds.WorldFog);
    }

    /// <summary>Draws one model instance, whole or one half of it.</summary>
    /// <param name="instance">The instance.</param>
    /// <param name="pass">Which half.</param>
    private void DrawInstance(ModelInstance instance, ModelPass pass)
    {
        if (_world is null)
        {
            return;
        }

        if (instance.Bones is { Count: > 0 } bones)
        {
            _world.SetBones(_context, bones);
        }

        _world.DrawModel(
            _context,
            instance.ModelPath,
            instance.Matrix,
            _world.ModelBatches(instance.ModelPath, instance.Frame),
            instance.Light,
            instance.Sun,
            instance.Blend,
            instance.Bones?.Count ?? 0,
            instance.SkinSwap,
            pass,
            instance.BodyParts,
            instance.Body,
            instance.Mirrored,

            // Where the model stands, for its cubemap. Its matrix cannot say, because a skinned model's placement is
            // in its bones (B170).
            origin: instance.Origin,

            // Valve's class colour for a brush entity, in the category view (B219).
            tint: instance.Tint,

            // The lamps near this model, which its ambient cube no longer carries.
            locals: instance.Locals,

            // Gold or ice on a corpse and the items it wears, both halves — the override replaces every material
            // rather than a subset (B325).
            overrideMaterial: instance.MaterialOverride,

            // TF2's paint, feeding the ItemTintColor proxy at the bind (B330).
            paint: instance.Paint,
            burn: instance.Burn,
            urine: instance.Urine,
            glow: instance.Glow?.Multiplier, conditions: instance.Conditions,

            // A baked static prop's colour mesh (B426).
            bakedColours: instance.BakedColours,

            // What `spy_invis` and `invis` write into `$cloakfactor` for this entity.
            cloak: instance.Cloak,

            // The face, added before skinning (B513).
            flex: instance.Flex,
                flexRange: instance.FlexRange,
                eyes: instance.Face?.Eyes is { Length: > 0 } eyeShading ? eyeShading : null,
                mouth: instance.Face?.Mouth,
                weaponSkin: instance.WeaponSkin,

                // `render->SetBlend( GetFxBlend() / 255.0f )` (viewrender.cpp:4327-4342, B973).
                alpha: instance.Alpha / (float)RenderGroups.FullyOpaque,
                modulate: instance.Color);
    }

    /// <summary>The frame's models, which the water views' entries index (B711).</summary>
    private IReadOnlyList<ModelInstance> _waterViewModels = [];

    /// <summary>A water view's collated instances, each at that view's own place and bucket, reused per view.</summary>
    private readonly List<ModelInstance> _waterScene = [];

    /// <summary>A sub-view's opaque groups and translucent entries, reused per view (B711).</summary>
    private readonly List<(int Place, ModelInstance Instance, bool TwoPass)>[] _waterOpaque = [[], [], [], []];
    private readonly List<(int Place, ModelInstance Instance, bool TwoPass)> _waterTranslucent = [];
    private readonly List<(int Leaf, float Along, (ModelInstance Instance, bool TwoPass, int Effect) Entry)> _waterTranslucentDraw = [];

    /// <summary>
    /// A water view's <c>DrawOpaqueRenderables</c> then <c>DrawTranslucentRenderables</c>, for a view with
    /// <c>DF_DRAW_ENTITITES</c> (B62, B711, <c>viewrender.cpp:5524-5538</c>).
    /// </summary>
    /// <param name="plan">The plan the view belongs to: the main view's or the monitor's.</param>
    /// <param name="view">The view, whose camera is bound and whose world list the renderer has installed.</param>
    /// <returns>True: the translucent world was drawn here, interleaved or whole.</returns>
    /// <remarks>
    /// **Over the view's own collation and its own pruned list.** The scene collated the pruned leaves under the view's own
    /// frustum (<see cref="PlanWaterLeaves"/>). Its translucent entries sort per leaf from the view's own origin and forward
    /// (<c>SortEntities</c>). The translucent pass walks the pruned leaves back to front (`:4577-4698`): each leaf's
    /// translucent world surfaces, by <c>m_pActualLeafIndex</c> into the view's world list (`:4298-4323`, `:4278-4292`), and
    /// that leaf's entities after them, skipping one that reads the frame buffer (`:4614-4617`), with the view's detail props
    /// and particles.
    /// </remarks>
    private bool DrawWaterViewRenderables(WaterPlan plan, WaterView view)
    {
        if (_world is null)
        {
            return false;
        }

        // `at` is the view's place in its plan; `collated`, its place among the views the scene collated, the monitor's first.
        int at = DrawEntities && plan.CollatedFrom is not null
            ? plan.WaterRenderers.FindIndex(each => each.View == view)
            : -1;
        int collated = at >= 0 ? plan.CollatedFrom.GetValueOrDefault() + at : -1;
        bool reflection = view.Kind == WaterViewKind.Reflection;

        // **The view's detail props** (`:4583-4639`): every water view's are its camera's build, the main view's or the
        // monitor's, which the refraction shares. The reflection walks the same leaves around the un-mirrored origin, but fades
        // and turns its models from its mirrored one, and builds its sprites from there (`BuildDetailObjectRenderLists( origin )`
        // after `AdjustView`, `viewrender.cpp:3488-3491`, `:5251-5289`). Only a view that draws entities draws them.
        int monitorAt = plan.Monitor ? MonitorPlaceOf(Drawn, plan) : -1;
        DetailBuild cameraDetail = monitorAt >= 0 ? Drawn.Monitors[monitorAt].Detail : Drawn.Detail;
        (float X, float Y, float Z)? detailEye = reflection ? plan.ReflectionDetailEye?.Eye : null;
        DetailSpriteLeaves? detailStore = reflection ? plan.ReflectionDetailLeaves : cameraDetail.Leaves;
        DetailSpriteRenderer? detailSprites = (reflection, monitorAt >= 0) switch
        {
            (true, false) => _reflectionDetail.Buffer,
            (true, true) => MonitorDetailSlots(monitorAt).Reflection.Buffer,
            (false, true) => MonitorDetailSlots(monitorAt).View.Buffer,
            _ => _detailSprites,
        };

        // `EnableWorldFog` from the view's own eye, mirrored in a reflection: the reflection (`viewrender.cpp:6011`) and what is seen up through
        // the surface (`:6232`). What is seen down through it has the water's own there, by its depth (`:6060`), which is left (B1109).
        Tf2DemoSalvage.Core.Scene.SceneFog? airFog = monitorAt >= 0 ? Drawn.Monitors[monitorAt].Camera.DrawnFog : Drawn.Feeds.WorldFog;
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? air = at >= 0 ? (airFog, plan.WaterRenderables[at].Origin) : null;

        DrawViewRenderables(new SubViewDraw(
            at >= 0 && collated < WaterViewEntries.Count ? WaterViewEntries[collated] : null,
            [],
            at >= 0 ? plan.WaterRenderables[at] : null,
            at >= 0 ? plan.WaterRenderers[at].Matrix : null,
            cameraDetail,
            detailEye,
            plan.PrunedActual(view),
            at >= 0 ? detailStore : null,
            detailSprites,
            WaterTarget: true,
            Effects: at >= 0 && collated < _waterPlaced.Count ? _waterPlaced[collated] : null,
            EffectRefract: air));

        // **The view's own sprites, strips and beams** (B711), after its translucent pass; its effects drew in that pass
        // (B734). A refracting one was left out when they were built (`:4614-4617`).
        if (at >= 0 && collated < _waterParticleBatches.Count && _waterParticleBatches[collated].Count > 0)
        {
            DrawParticleBatches(_waterParticleBatches[collated], plan.WaterRenderers[at].Matrix, frame: null, air);
        }

        // **"issue the pixel visibility tests for sub-views"** (`viewrender.cpp:5556-5560`, B711): at the end of the view's
        // `DrawExecute`, against its own depth in its own target, through its own camera.
        int glowView = at >= 0 ? plan.WaterRenderables[at].ViewId : 0;

        if (at >= 0 && collated < _waterViewOcclusionProxies.Count && _waterViewOcclusionProxies[collated] is { Count: > 0 } proxies)
        {
            _occlusion ??= OcclusionQueries.Create(_device);
            _occlusion.Issue(_device, _context, proxies, plan.WaterRenderers[at].Matrix, glowView);
            WorldRenderer.ResetBlend(_context);
        }

        WorldRenderer.ResetBlend(_context);
        _context.OMSetDepthStencilState(_depthOn, 0);

        return true;
    }

    /// <summary>What one sub-view's renderables are drawn from: a water view's or the monitor's world view (B711).</summary>
    /// <param name="Entries">The scene's collation for the view, at its own places and buckets; null for none.</param>
    /// <param name="Extra">Models the view draws beside its collation, placed as the leaf system would: the monitor's force-drawn local player.</param>
    /// <param name="View">The view's leaves, frustum, origin and forward, or null when it collated nothing.</param>
    /// <param name="Matrix">Its camera matrix, which its detail sprites draw through; null with <paramref name="View"/>.</param>
    /// <param name="Detail">The detail build its models are collated from: its own, or its camera's.</param>
    /// <param name="DetailEye">The origin its detail models fade and turn from when not the one they were built at, or null.</param>
    /// <param name="Actual">Its pruned list's places in the installed world list; null draws the translucent world whole.</param>
    /// <param name="DetailStore">Its detail sprites by leaf, or null for none.</param>
    /// <param name="DetailSprites">The buffer those sprites are in.</param>
    /// <param name="WaterTarget">
    /// Whether it draws into a water target, which skips a translucent renderable that reads the frame buffer (`:4614-4617`).
    /// </param>
    /// <param name="Effects">Its particle effects, translucent renderables of its walk (B734); null for none.</param>
    /// <param name="EffectFrame">The frame a refracting effect copies; null where it has none, which skips such an effect.</param>
    /// <param name="EffectRefract">The fog and eye its effects and its grass draw under; null for the main view's.</param>
    private readonly record struct SubViewDraw(
        IReadOnlyList<ViewEntry>? Entries,
        IReadOnlyList<ModelInstance> Extra,
        RenderableView? View,
        float[]? Matrix,
        DetailBuild Detail,
        (float X, float Y, float Z)? DetailEye,
        List<int>? Actual,
        DetailSpriteLeaves? DetailStore,
        DetailSpriteRenderer? DetailSprites,
        bool WaterTarget,
        PlacedEffects? Effects = null,
        WaterFrameTarget? EffectFrame = null,
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? EffectRefract = null);

    /// <summary>
    /// A sub-view's <c>DrawOpaqueRenderables</c> then <c>DrawTranslucentRenderables</c> with its translucent world (B711,
    /// <c>viewrender.cpp:5524-5538</c>), through the camera and the world list already bound.
    /// </summary>
    /// <remarks>
    /// **Over the view's own collation and its own pruned list.** The scene collated its leaves under its own frustum; its
    /// translucent entries sort per leaf from its own origin and forward (<c>SortEntities</c>). The translucent pass walks the
    /// leaves back to front (`:4577-4698`): each leaf's translucent world surfaces, by <c>m_pActualLeafIndex</c> into the
    /// installed world list (`:4298-4323`, `:4278-4292`), then that leaf's entities, with its detail props.
    /// </remarks>
    private void DrawViewRenderables(in SubViewDraw draw)
    {
        if (_world is null)
        {
            return;
        }

        _waterTranslucentDraw.Clear();
        _waterSkipsFrameBuffer = draw.WaterTarget;
        _context.OMSetDepthStencilState(_depthOn, 0);

        if (draw.View is { } own && (draw.Entries is not null || draw.Extra.Count > 0))
        {
            _waterScene.Clear();

            foreach (ViewEntry entry in draw.Entries ?? [])
            {
                if (entry.Instance < _waterViewModels.Count)
                {
                    ModelInstance model = _waterViewModels[entry.Instance];

                    // A static prop's fade from this view's own eye (`ComputePropOpacity( origin )`, per view).
                    _waterScene.Add(model with
                    {
                        LeafPlace = entry.LeafPlace, SizeBucket = entry.SizeBucket, Alpha = entry.Alpha ?? model.Alpha,
                        InSky = false, OutsideMainView = false,
                    });
                }
            }

            // A renderable the scene did not collate for this view (the monitor's force-drawn local player) is collated here as
            // `CollateRenderablesInLeaf` would: culled by the view's frustum, at the first listed leaf its box touches.
            foreach (ModelInstance extra in draw.Extra)
            {
                if (PlaceInView(extra, own) is { } place)
                {
                    _waterScene.Add(extra with { LeafPlace = place, InSky = false, OutsideMainView = false });
                }
            }

            // **The view's detail models** (B711): `CollateRenderablesInLeaf` adds each listed leaf's own detail props
            // (`clientleafsystem.cpp:1718-1751`), faded and turned from this view's origin where the build was not made from it.
            File(_waterScene, _waterOpaque, _waterTranslucent, collated: null, DetailModelsIn(draw.Detail, own.Leaves, draw.DetailEye));
            DrawOpaqueGroups(_waterOpaque);

            // The brush entities' render-to-texture shadows, each brush model's own `RenderProjectedTextures` after its
            // surfaces (`engine.dll` `FUN_1800e05d0`), in this view as in the main one (B702).
            _world.DrawEntityShadows(_context);

            SortTranslucent(_waterTranslucent, _waterTranslucentDraw, own.Origin, own.Forward, draw.Effects, draw.Actual?.Count ?? 0);
        }
        else if (draw.View is { } bare && draw.Effects is { Used: > 0 })
        {
            // No models to sort, but effects still walk with the view's translucent world (B734).
            SortTranslucent([], _waterTranslucentDraw, bare.Origin, bare.Forward, draw.Effects, draw.Actual?.Count ?? 0);
        }

        // The view's opaque sprites and rope cache, closing its `DrawOpaqueRenderables` (B734).
        DrawOpaqueParticles(draw.Effects, draw.Matrix, draw.EffectFrame, draw.EffectRefract);

        DrawInterleavedTranslucent(draw);
    }

    /// <summary>
    /// A view's <c>DrawTranslucentRenderables</c> over its sorted entries in <see cref="_waterTranslucentDraw"/>: its
    /// translucent world leaf by leaf, back to front, each leaf's entities and detail props after its surfaces
    /// (`viewrender.cpp:4547-4701`, B711), with the world list the caller installed.
    /// </summary>
    private void DrawInterleavedTranslucent(in SubViewDraw draw)
    {
        if (_world is null)
        {
            return;
        }

        _waterActual = draw.Actual;

        _context.OMSetDepthStencilState(_depthReadOnly, 0);

        // **`DrawParticleSingletons`, before the leaf walk** (`viewrender.cpp:4570`, B734).
        if (draw.Effects is { Singletons.Count: > 0 } singletons && draw.Matrix is { } singletonMatrix)
        {
            DrawParticleBatches(singletons.Singletons, singletonMatrix, draw.EffectFrame, draw.EffectRefract);
            _context.OMSetDepthStencilState(_depthReadOnly, 0);
        }

        if (_world.TranslucentLeaves is null || _waterActual is null)
        {
            // No leaves to interleave by, a map that cannot be culled: the whole translucent world, then the entities.
            _world.DrawTranslucentWorld(_context);
            _context.OMSetDepthStencilState(_depthReadOnly, 0);

            for (int entity = _waterTranslucentDraw.Count; --entity >= 0;)
            {
                DrawSubViewEntry(draw, _waterTranslucentDraw[entity].Entry);
            }
        }
        else
        {
            _waterEntityLeaves.Clear();

            foreach ((int leaf, float _, (ModelInstance, bool, int) _) in _waterTranslucentDraw)
            {
                _waterEntityLeaves.Add(leaf);
            }

            _waterDetailStore = draw.View is not null ? draw.DetailStore : null;
            _waterDetailSprites = draw.DetailSprites;
            _waterDetailLeaves = draw.View?.Leaves;
            _waterDetailStore?.Begin();

            TranslucentInterleave.Plan(
                _waterActual.Count, _waterEntityLeaves, _hasWaterDetailAtPlace ??= HasWaterDetailAtPlace,
                _hasWaterTranslucentAtPlace ??= HasWaterTranslucentAtPlace, _waterSteps);

            foreach (InterleaveStep step in _waterSteps)
            {
                if (step.Kind is InterleaveKind.Detail or InterleaveKind.DetailFast or InterleaveKind.DetailBeyond)
                {
                    if (draw.View is { } viewing && draw.Matrix is { } matrix)
                    {
                        DrawWaterDetailStep(step, viewing.Origin, matrix, draw.Effects, draw.EffectRefract);
                    }

                    continue;
                }

                if (step.IsEntity)
                {
                    DrawSubViewEntry(draw, _waterTranslucentDraw[step.Index].Entry);
                }
                else if (_world.DrawTranslucentLeaf(_context, _waterActual[step.Index]))
                {
                    _context.OMSetDepthStencilState(_depthReadOnly, 0);
                }
            }
        }

        // **Its `DrawNoZBufferTranslucentRenderables`, after its walk** (`viewrender.cpp:5537-5538`, B734).
        if (draw.View is { } own)
        {
            DrawIgnoringDepth(
                draw.Effects, own.Origin, own.Forward, draw.Actual?.Count ?? 0, draw.Matrix, draw.EffectFrame, draw.EffectRefract);
        }

        // Left writing fog to alpha as a translucent pass does: the caller's effects follow, then it closes the pass.
    }

    /// <summary>
    /// The place <c>CollateRenderablesInLeaf</c> files a renderable at: the first leaf of the view's list its box touches,
    /// as <c>BuildRenderablesList</c> walks the list in order and takes a renderable once (`clientleafsystem.cpp:1574-1600`,
    /// `:1813`, B711).
    /// </summary>
    /// <param name="leaves">The view's leaves, in list order.</param>
    /// <param name="touched">The leaves the renderable's box touches.</param>
    /// <returns>Its place, or -1 when it touches no listed leaf and is not collated.</returns>
    internal static int FirstListedPlace(IReadOnlyList<int> leaves, IReadOnlySet<int> touched)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        ArgumentNullException.ThrowIfNull(touched);

        for (int place = 0; place < leaves.Count; place++)
        {
            if (touched.Contains(leaves[place]))
            {
                return place;
            }
        }

        return -1;
    }

    /// <summary>A renderable's place in a view's list, or null when the view's frustum culls it or no listed leaf holds it.</summary>
    /// <remarks>A box that is not placed, or a map without a tree, files at the first place, as one leaf holds everything.</remarks>
    private int? PlaceInView(in ModelInstance instance, in RenderableView view)
    {
        (float minX, float minY, float minZ, float maxX, float maxY, float maxZ) = instance.WorldBounds;

        if (!WorldSpaceBounds.IsPlaced(instance.WorldBounds) || _leavesInBox is not { } leavesInBox)
        {
            return 0;
        }

        if (view.Frustum.Cull(minX, minY, minZ, maxX, maxY, maxZ))
        {
            return null;
        }

        _touchedLeaves.Clear();
        leavesInBox((minX, minY, minZ), (maxX, maxY, maxZ), _touchedLeaves);

        int place = FirstListedPlace(view.Leaves, _touchedLeaves);

        return place >= 0 ? place : null;
    }

    /// <summary>The map tree's leaf enumeration, which a renderable outside the scene's collation is placed by; null for none.</summary>
    private Action<(float X, float Y, float Z), (float X, float Y, float Z), ICollection<int>>? _leavesInBox;

    private readonly HashSet<int> _touchedLeaves = [];

    private readonly List<int> _identityPlaces = [];

    /// <summary>An unpruned list's places as themselves, <c>m_pActualLeafIndex</c> when nothing was pruned; reused.</summary>
    private List<int> IdentityPlaces(int count)
    {
        while (_identityPlaces.Count < count)
        {
            _identityPlaces.Add(_identityPlaces.Count);
        }

        if (_identityPlaces.Count > count)
        {
            _identityPlaces.RemoveRange(count, _identityPlaces.Count - count);
        }

        return _identityPlaces;
    }

    /// <summary>Whether the sub-view being drawn is a water target, which skips a renderable reading the frame buffer.</summary>
    private bool _waterSkipsFrameBuffer;

    /// <summary>
    /// A sub-view's translucent renderable, unless it reads the frame buffer in a water target: in a refraction or reflection
    /// target `DrawTranslucentRenderables` skips it (`viewrender.cpp:4614-4617`, B711).
    /// </summary>
    private void DrawWaterTranslucentEntry((ModelInstance Instance, bool TwoPass) entry)
    {
        if (!_waterSkipsFrameBuffer || !ReadsFrameBuffer(entry.Instance))
        {
            DrawTranslucentEntry(entry);
        }
    }

    /// <summary>
    /// <c>C_BaseAnimating::UsesPowerOfTwoFrameBufferTexture</c> (`c_baseanimating.cpp:790-793`), <c>IsUsingFBTexture</c> over the
    /// model's materials with the entity's proxies bound: a cloak pass whose <c>$cloakfactor</c> is strictly inside (0, 1)
    /// this frame (`vertexlitgeneric_dx9.cpp:286-301`).
    /// </summary>
    /// <remarks>
    /// *Interpolated:* the engine's <c>IsUsingFBTexture</c> is closed; this reads the shader's per-frame answer through the same
    /// cloak bind <see cref="Classify"/> already takes as the material's, and the materials' own answer — a sheen pass or a
    /// shader that sets <c>MATERIAL_VAR2_NEEDS_POWER_OF_TWO_FRAME_BUFFER_TEXTURE</c> (<c>FrameBufferUse</c>) — over the skin
    /// and body the entity shows.
    /// </remarks>
    private bool ReadsFrameBuffer(in ModelInstance instance) =>
        ReadsFrameBuffer(
            instance,
            _world is { } world &&
            world.UsesFrameBuffer(world.ModelBatches(instance.ModelPath, instance.Frame), instance.SkinSwap, instance.BodyParts, instance.Body));

    /// <summary>The cloak's per-frame answer, or the materials'.</summary>
    /// <param name="instance">The model.</param>
    /// <param name="materialsNeed">Whether a material it shows needs the copy whatever its cloak.</param>
    /// <returns>Whether a water target skips it.</returns>
    internal static bool ReadsFrameBuffer(in ModelInstance instance, bool materialsNeed) =>
        instance.Cloak.Cloaking || materialsNeed;

    /// <summary>The water view being drawn's detail sprites: their leaf store, their buffer and the view's leaves.</summary>
    private DetailSpriteLeaves? _waterDetailStore;
    private DetailSpriteRenderer? _waterDetailSprites;
    private IReadOnlyList<int>? _waterDetailLeaves;
    private Func<int, bool>? _hasWaterDetailAtPlace;

    /// <summary>Whether a water view's pruned place has detail sprites — <c>ShouldDrawDetailObjectsInLeaf</c>.</summary>
    private bool HasWaterDetailAtPlace(int place) =>
        _waterDetailSprites is not null && _waterDetailStore is { } store && _waterDetailLeaves is { } leaves &&
        place >= 0 && place < leaves.Count && store.Has(leaves[place]);

    /// <summary>One detail step of a water view's interleave, as <see cref="DrawDetailStep"/> draws the main view's.</summary>
    private void DrawWaterDetailStep(
        InterleaveStep step, (float X, float Y, float Z) eye, float[] matrix, PlacedEffects? effects,
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? fogView)
    {
        if (_waterDetailStore is not { } store || _waterDetailLeaves is not { } leaves)
        {
            return;
        }

        float? nearest = null;
        int place = step.Index;

        if (step.Kind == InterleaveKind.DetailBeyond)
        {
            place = _waterEntityLeaves[step.Index];

            (ModelInstance instance, bool _, int effect) = _waterTranslucentDraw[step.Index].Entry;
            (float minX, float minY, float minZ, float maxX, float maxY, float maxZ) = instance.WorldBounds;
            (float X, float Y, float Z) boxOrEye = WorldSpaceBounds.IsPlaced(instance.WorldBounds)
                ? ((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f)
                : eye;

            // An effect's render origin is its sort origin (`particles_new.h:224-227`, B734).
            (float x, float y, float z) = effect >= 0 && effects is not null && effect < effects.Used
                ? effects.Items[effect].Placement.Origin
                : instance.Origin ?? boxOrEye;

            x -= eye.X;
            y -= eye.Y;
            z -= eye.Z;
            nearest = (x * x) + (y * y) + (z * z);
        }

        if (place < 0 || place >= leaves.Count)
        {
            return;
        }

        int leaf = leaves[place];

        if (step.Kind != InterleaveKind.Detail)
        {
            DrawDetailRun(_waterDetailSprites, matrix, store.Take(leaf, nearest, fast: true), fogView);
        }

        if (step.Kind != InterleaveKind.DetailFast)
        {
            DrawDetailRun(_waterDetailSprites, matrix, store.Take(leaf, nearest, fast: false), fogView);
        }
    }

    /// <summary>The water view being drawn's <c>m_pActualLeafIndex</c>, which the interleave's leaf test reads.</summary>
    private List<int>? _waterActual;

    private readonly List<int> _waterEntityLeaves = [];
    private readonly List<InterleaveStep> _waterSteps = [];
    private Func<int, bool>? _hasWaterTranslucentAtPlace;

    /// <summary>Whether a water view's pruned place has translucent surfaces in its world list — <c>LeafContainsTranslucentSurfaces</c>.</summary>
    /// <remarks>
    /// A place past the list answers no: an entry collated for an earlier plan of this view can name one, and the planner
    /// asks every place below an entity's (Fable review of c8b6b302). The entity itself still draws at its step.
    /// </remarks>
    private bool HasWaterTranslucentAtPlace(int place) =>
        _waterActual is { } actual && place >= 0 && place < actual.Count &&
        _world?.TranslucentLeaves is { } runs && runs.Leaf(actual[place]).Count > 0;

    /// <summary>A secondary view's renderables — a water view's or the monitor's — opaque then translucent, sorted along its axis.</summary>
    private void DrawViewEntities(
        IReadOnlyList<ModelInstance> models, (float X, float Y, float Z) eye, (float X, float Y, float Z) forward)
    {
        if (_world is null || !DrawEntities)
        {
            return;
        }

        _context.OMSetDepthStencilState(_depthOn, 0);

        List<(int Leaf, float Along, (ModelInstance Instance, bool TwoPass) Entry)> translucent = [];

        foreach (ModelInstance instance in models)
        {
            // The sky room's entities are the sky view's (B262); what only a water view collated is that view's (B711).
            if (instance.InSky || instance.OutsideMainView)
            {
                continue;
            }

            (bool joinsOpaque, bool joinsTranslucent, bool twoPass) = Classify(instance);

            if (joinsOpaque)
            {
                DrawInstance(instance, twoPass ? ModelPass.OpaqueOnly : ModelPass.EntireModel);
            }

            if (joinsTranslucent)
            {
                translucent.Add((0, TranslucentOrder.Along(instance, eye, forward), (instance, twoPass)));
            }
        }

        // The brush entities' render-to-texture shadows, each brush model's own `RenderProjectedTextures` after its surfaces
        // (`engine.dll` `FUN_1800e05d0`), in this view as in the main one (B702).
        _world.DrawEntityShadows(_context);

        TranslucentOrder.Sort(translucent);
        _context.OMSetDepthStencilState(_depthReadOnly, 0);

        // Walked backwards, farthest first, as `TranslucentOrder.Sort` is read (viewrender.cpp:4577): this walked forwards,
        // nearest first, until B711.
        for (int at = translucent.Count; --at >= 0;)
        {
            (ModelInstance instance, bool twoPass) = translucent[at].Entry;

            DrawInstance(instance, twoPass ? ModelPass.TranslucentOnly : ModelPass.EntireModel);
        }

        WorldRenderer.ResetBlend(_context);
        _context.OMSetDepthStencilState(_depthOn, 0);
    }

    /// <summary>A pass of the draw has finished: told to the profiler, when one runs, and to the queue's stall report.</summary>
    /// <param name="profile">The pass profiler, or null.</param>
    /// <param name="pass">The pass just finished.</param>
    private void Passed(PassProfiler? profile, RenderPass pass)
    {
        Queue.Stage = (int)pass;
        profile?.Mark(_context, pass);
    }

    /// <summary>Clears, draws the map and the players, and presents.</summary>
    /// <param name="red">Clear colour, red channel.</param>
    /// <param name="green">Clear colour, green channel.</param>
    /// <param name="blue">Clear colour, blue channel.</param>
    /// <param name="mapFill">Filled map surfaces in clip space, three corners per triangle.</param>
    /// <param name="mapLines">Debug line segments in WORLD units, drawn through the world camera.</param>
    /// <param name="points">Player positions in clip space.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <param name="models">Posed entity models, or null to draw none.</param>
    /// <param name="viewmodels">
    /// The first-person arms and weapon, drawn after the world in their own pass.
    /// </param>
    /// <param name="viewmodelCamera">
    /// The projection that pass uses, or null when there is nothing to draw in it.
    /// </param>
    /// <param name="vgui">
    /// The VGUI surface's draw list for this frame, drawn over everything, or null to draw none. Requires
    /// <see cref="SetVguiResolver"/>.
    /// </param>
    /// <remarks>
    /// The map goes down first so the players draw over it. There is no depth buffer and none is
    /// wanted: for a flat overhead view the draw order IS the layering, and it is one fewer
    /// resource to resize when the window changes.
    /// </remarks>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1062:Validate arguments of public methods",
        Justification =
            "viewmodels is OPTIONAL - nullable with a default of null - so throwing on null would " +
            "break its contract rather than protect it. The only use is DrawViewmodels, which " +
            "handles null explicitly and logs which of its three preconditions failed. The rule " +
            "fires because it does not follow the null check across the private call. Raised when " +
            "this type became public at the Render seam (D61); it was internal before and the rule " +
            "did not apply.")]
    public void DrawFrame(
        float red,
        float green,
        float blue,
        IReadOnlyList<(float X, float Y, float Shade)> mapFill,
        IReadOnlyList<((float X, float Y, float Z) From, (float X, float Y, float Z) To)> mapLines,
        IReadOnlyList<ScenePoint> points,
        IReadOnlyList<ModelInstance>? models = null,
        IReadOnlyList<ModelInstance>? viewmodels = null,
        float[]? viewmodelCamera = null,
        VguiDrawList? vgui = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(mapLines);
        ArgumentNullException.ThrowIfNull(mapFill);

        PassProfiler? profile = ProfilePasses ? _profiler ??= PassProfiler.Create(_device) : null;

        // Every time-driven proxy's `curtime` (B914): the world, its water and the screen overlays read it this frame.
        if (_world is not null)
        {
            _world.Seconds = ProxySeconds;
            _world.ShaderSeconds = ShaderSeconds;
        }

        // Closed at the throw if the draw throws, so a measurement's last frame is counted abandoned before its report.
        using PassFrame profiledFrame = PassProfiler.Begin(profile, _context);

        // **A held freeze frame replaces the whole 3D view** (B738): `RenderView` adds a `CFreezeFrameView`, which draws
        // `_rt_FullScreen` over the viewport, and runs none of the else branch — no shadow advance, monitors, sky, scene,
        // viewmodels, fade, overlays or post-processing, and so no exposure walk (`viewrender.cpp:2059-2240`). The HUD
        // below still paints (`:2298-2446`). A hold with no frame taken for it draws the view as ever. The colour is not
        // cleared under a held frame, which covers every pixel (B738 review).
        FreezeFrameDraw freeze = Drawn.Feeds.FreezeFrame;

        // Anything but a hold ends what was held: a take copies afresh below, and one that drew no world copied nothing.
        if (freeze != FreezeFrameDraw.Hold)
        {
            _freezeHeld = false;
        }

        bool held = freeze == FreezeFrameDraw.Hold && _world is { HasMap: true } && CopyFreezeFrame(take: false);

        if (!held)
        {
            float* colour = stackalloc float[4] { red, green, blue, 1f };
            _context.ClearRenderTargetView(_backBufferView, colour);
        }

        if (_depthView.Handle is not null)
        {
            _context.ClearDepthStencilView(_depthView, (uint)ClearFlag.Depth, 1f, 0);
        }

        Passed(profile, RenderPass.Clear);

        // **Nothing walks while a frame is held** — no exposure, no bloom — so the picture is as settled as it will be until
        // the hold ends; a capture waiting for it to settle would otherwise wait for ever on a paused frame (B738 review).
        if (held)
        {
            _drawnSettled = true;
        }

        if (!held && (mapFill.Count > 0 || mapLines.Count > 0 || points.Count > 0 ||
            _world is { HasMap: true }))
        {
            _points ??= PointRenderer.Create(_device);

            // D3D9's pixel centres for everything of the 3D view (B686); the HUD and post passes set their own.
            Viewport viewport = PixelCentre.Scene(0f, 0f, _width, _height);
            _context.RSSetViewports(1, in viewport);
            _context.OMSetRenderTarget(_backBufferView, _depthView);

            // **The textured world replaces the flat fill when it is available.** Drawing both
            // would put a shaded grey slab over the map's own textures.
            if (_world is { HasMap: true })
            {
                // **`LINEAR_LIGHT_SCALE` is the exposure's current scale under integer HDR, and one otherwise**
                // (`SetToneMappingScaleLinear`, shaderapidx9.dll 0x180023be0; B514). Set before anything of this view, and
                // written into the world's constants now: a frame that sends no camera after it draws at it too (B636).
                // `mat_force_tonemap_scale` wins first, as `SetToneMapScale` lets it (viewpostprocess.cpp:1143).
                if (ForceToneMapScale > 0f)
                {
                    _exposure.Reset(ForceToneMapScale);
                }

                _world.SetToneMappingScaleLinear(
                    _context, _world.HdrType == Content.Bsp.HdrType.IntegerHdr ? _exposure.Current : 1f);

                // The shadow atlas before every view that draws the world (B702) — the casters drawn into it whether or not
                // entities are drawn, since `ComputeShadowTextures` is not gated by `r_drawentities` and a cell it redraws
                // empty would stay so.
                DrawShadowTextures(models ?? [], viewport);
                Passed(profile, RenderPass.Shadows);

                // **The monitors before anything of this view** (B511): `RenderView` calls `DrawMonitors` ahead of
                // `SceneBegin` (`viewrender.cpp:2074-2081`), so `_rt_Camera` holds this frame's camera view when the
                // monitor's material samples it below.
                List<(ScreenOverlayMaterial? Overlay, bool Drew)> monitorOverlays =
                    DrawMonitorPasses(DrawEntities ? models ?? [] : [], viewport);
                Passed(profile, RenderPass.Monitors);

                // **The 2D skybox first of everything**, because `MATERIAL_VAR_IGNOREZ` means it
                // neither tests nor writes depth and only draw ORDER puts it behind the world
                // (`sky_dx9.cpp:28`). It goes ahead of the 3D room too: the room is scenery IN the
                // sky, so the flat sky is what sits behind IT (B303).
                //
                // **Gated on the same visibility the 3D room uses.** `r_skybox` is a bool where
                // `r_3dsky` is an int, which is Valve's own asymmetry — and cheat-gated where the
                // other is not, because turning the 3D room off is a preference and turning the sky
                // off is seeing through the world.
                ViewHalf view = Drawn;

                if (DrawSkybox && _skybox is { HasSky: true } flatSky &&
                    view.SkyVisible != SkyboxVisibility.None && view.WorldCamera is { } through)
                {
                    // `sky_ps2x.fxc` ends in `FinalOutput( ..., TONEMAP_SCALE_LINEAR, ... )`: the sky takes the scale like any surface (B519).
                    flatSky.Draw(_device, _context, view.Eye, through.Matrix, view.FarZ, _world.LinearLightScale);
                }

                _context.OMSetDepthStencilState(_depthOn, 0);
                Passed(profile, RenderPass.Sky2D);

                // **`r_drawentities 0` draws no renderable** — `DrawOpaqueRenderables` and the translucent
                // pass return at the top on it, static props included. It gated only the merged prop
                // batches here until static props became model draws (B426), and gates the models now.
                IReadOnlyList<ModelInstance> drawn = DrawEntities ? models ?? [] : [];

                // **Filed, not filtered** (B262): the scene collated its renderables per view before posing them;
                // this files them into render groups with the map's detail models, which join the same list rather
                // than getting a pass (B363): `CollateRenderablesInLeaf` adds a `CDetailModel` of each listed leaf
                // under `RENDER_GROUP_OPAQUE_ENTITY` or `RENDER_GROUP_TRANSLUCENT_ENTITY` (`clientleafsystem.cpp:1718`).
                // Ahead of the sky view, which draws its own collated entities (`CSkyboxView::DrawInternal`,
                // `viewrender.cpp:4920-4932`).
                CollateRenderables(drawn, DrawEntities);

                // **The 3D skybox, first and from its own view** — `CSkyboxView` runs before
                // `CBaseWorldView` and is the reason a TF2 map's horizon has distant scenery on it
                // (B152). The room is a miniature far outside the level, drawn from a camera that
                // moves a fraction as far as the player does.
                //
                // **Then the depth buffer is cleared, and that is what makes the order safe.** The
                // sky is behind everything by construction, not by depth: its geometry is at the
                // wrong distance for the world's depth range, so keeping its depth would let a
                // miniature hillside occlude a wall. Valve reaches the same place by drawing the
                // sky into its own view and clearing before the main one (`viewrender.cpp:5030`,
                // `VIEW_CLEAR_DEPTH` on the main view when a 3D sky was drawn).
                // **`_world.SetCamera` directly, NOT this class's `SetCamera`.** The public one
                // records what it set as the world's camera, so using it here would make
                // `ReapplyCamera` put the SKY view back and leave the map drawn through it until
                // the user next moved. The viewmodel pass avoids the same trap the same way.
                if (view.SkyCamera is { } skyView)
                {
                    _world.SetCamera(
                        _device,
                        _context,
                        skyView,
                        view.WorldCamera?.Colours ?? false,
                        view.Feeds.Specular,
                        view.Feeds.Fullbright,
                        view.Feeds.Debug,
                        view.Feeds.Phong,
                        view.Feeds.SkyFog,
                        SkyFogDistanceScale);

                    // **Its own world list's translucent runs and overlays** (B711), installed while it draws and the main
                    // view's put back after; without a cull of its own, none.
                    (TranslucentLeafRuns? Translucent, IReadOnlyList<WorldBatch>? Overlays) mainLists =
                        (_world.TranslucentLeaves, _world.Overlays);

                    (_world.TranslucentLeaves, _world.Overlays) = view.SkyLists is { } skyLists
                        ? (skyLists.Translucent, skyLists.Overlays)
                        : (null, null);

                    // **Its own flags, every water side** (`DF_RENDER_UNDERWATER | DF_RENDER_ABOVEWATER | DF_RENDER_WATER`,
                    // `viewrender.cpp:4981`), and no water view's clip or fog: it ran on the last frame's main view's (Fable
                    // review). The main view sets its own after, through its water views or its simple view.
                    ViewDraws mainDraws = _world.ViewDraws;

                    _world.ViewDraws = WorldRenderer.AllWaterDraws;
                    _world.SetWaterView(_context, HeightClip.None);

                    _world.DrawSky(_context);

                    // **The sky room's entities, through the sky camera** — `DrawOpaqueRenderables` then
                    // `DrawTranslucentRenderables` over the sky view's own collation (`viewrender.cpp:4929-4932`).
                    DrawSkyRenderables();

                    // **The sky room's sprites and strips, through the sky camera** (B711): its own collation's, after its
                    // translucent walk, which drew its effects (B734), then its pixel visibility tests against its own depth
                    // (`CSkyboxView::DrawInternal`, `viewrender.cpp:4869-5030`), all before the depth is cleared.
                    // Into the back buffer, so a refracting one copies the sky room as `UpdateRefractTexture` does: the sky
                    // view is no water target, so nothing that reads the frame buffer is skipped (`:4614-4617`).
                    if (_skyParticleBatches.Count > 0)
                    {
                        DrawParticleBatches(
                            _skyParticleBatches,
                            skyView,
                            new WaterFrameTarget(_backBufferView, _depthView, _width, _height),
                            (SkyEffectFog, view.SkyEye));
                    }

                    if (_waterOcclusionProxies.TryGetValue(RenderableViews.SkyGlowView, out IReadOnlyList<PixelVisibilityProxy>? skyProxies) &&
                        skyProxies.Count > 0)
                    {
                        _occlusion ??= OcclusionQueries.Create(_device);
                        _occlusion.Issue(_device, _context, skyProxies, skyView, RenderableViews.SkyGlowView);
                    }

                    WorldRenderer.ResetBlend(_context);
                    _context.OMSetDepthStencilState(_depthOn, 0);
                    (_world.TranslucentLeaves, _world.Overlays) = mainLists;
                    _world.ViewDraws = mainDraws;

                    if (_depthView.Handle is not null)
                    {
                        _context.ClearDepthStencilView(
                            _depthView, (uint)ClearFlag.Depth, 1f, 0);
                    }

                    ReapplyCamera(view);
                }

                Passed(profile, RenderPass.Sky3D);

                // **The water views before the main one** (B62) — DrawWorldAndEntities' AddViewToScene order:
                // the reflection and refraction render into their targets, then this view draws.
                if (view.Water.WaterDraw is { } water)
                {
                    _waterViewModels = DrawEntities ? models ?? [] : [];

                    _world.DrawWaterViews(
                        _context,
                        water with { Frame = new WaterFrameTarget(_backBufferView, _depthView, _width, _height), Fog = view.Feeds.WorldFog },
                        () =>
                        {
                            _context.RSSetViewports(1, in viewport);
                            _context.OMSetRenderTarget(_backBufferView, _depthView);
                            _context.OMSetDepthStencilState(_depthOn, 0);
                            ReapplyCamera(view);
                        });
                }
                else
                {
                    // A simple view still draws only its sides of the water (CSimpleWorldView::Setup, viewrender.cpp:5710),
                    // and from inside a volume clears to its fog after the 3D sky (:5772-5780), which overrides the colour
                    // `ViewDrawScene` set when it cleared to fog for radial vis (:1417-1424); from solid space it is black (:2108-2115), the
                    // colour every view leaves behind (:5789). Real water loses both: `CAboveWaterView` is not handed the flags and clears depth
                    // alone (:2708, :5870), so from a wall by it the sky stands.
                    (float Red, float Green, float Blue)? clear =
                        view.Water.WaterMainClear ?? (view.ClearsToFog ? _world.MainViewRadialFogClear(view.Feeds.ClearFogColor) : null);
                    _world.BeginSimpleView(
                        _context, _backBufferView, view.Water.SimpleViewDraws, clear is null && view.ClearsInSolid ? (0f, 0f, 0f) : clear);
                }

                Passed(profile, RenderPass.WaterViews);
                _world.Draw(_context);

                // **The scale the world pass READ, carried from its constants** (B636, B243): the capture log's figure.
                _drawnScale = _world.UploadedLinearLightScale;
                Passed(profile, RenderPass.World);

                // **The grass is NOT drawn here** but in the translucent pass below, leaf by leaf
                // (B434): `RenderOpaqueDetailObjects` has an empty body (`detailobjectsystem.cpp:1954`).

                // **After the map, and through the depth buffer**, so a model behind a wall is
                // hidden by it rather than by draw order. The map's own identity matrix is set at
                // the top of Draw each frame, which is what stops these leaving their transform
                // behind for the world.

                // **Depth writing is turned back ON, because the world's last pass turned it off.**
                // DrawTranslucent sets a read-only depth state — correct for glass, which must not
                // stop what is behind it from drawing — and never restores it, so every model after
                // it inherited a state where nothing writes depth.
                //
                // That single leak produced every model complaint in this session. WITHIN a model
                // its own triangles stop occluding each other, so a player's eyes draw through the
                // back of his head and the back of his head shows from the front. BETWEEN models,
                // submission order decides instead of distance, so a medkit draws over the medic
                // standing in front of it from every angle.
                //
                // Set here rather than restored inside DrawTranslucent deliberately: this is the
                // pass that requires it, and a pass that depends on a state should say so rather
                // than trust the last one to have tidied up.
                _context.OMSetDepthStencilState(_depthOn, 0);

                SubmitSpans.Restart();
                ReportRepeatedModels(models);

                // **Biggest first, which is what the engine does and why it does it.**
                // `DrawOpaqueRenderables` walks its size buckets from huge down to crate-sized
                // (`viewrender.cpp:4188`), so a large object fills the depth buffer early and
                // everything behind it fails the depth test before its pixels are shaded. It is
                // occlusion bought with a sort, which is why it belongs before any culling work
                // rather than after it.
                //
                // **Opaque only.** The translucent pass below must stay back-to-front by distance —
                // blending is order-dependent, and a size sort there would put a window in front of
                // what should show through it.
                ReportDrawOrder(models, _collatedInstances);
                SubmitSpans.Lap(SubmitSpan.Diagnostics);

                // Biggest bucket first, each in collation order (`viewrender.cpp:4188`).
                for (int bucket = 0; bucket < ClientLeafSystem.BucketCount; bucket++)
                {
                    foreach ((int _, ModelInstance instance, bool twoPass) in _opaqueDraw[bucket])
                    {
                        DrawOpaqueRenderable(instance, twoPass);
                    }
                }

                // The opaque sprites and the rope cache, closing `DrawOpaqueRenderables` (B734).
                DrawOpaqueParticles(
                    _mainPlaced, view.WorldCamera?.Matrix, new WaterFrameTarget(_backBufferView, _depthView, _width, _height), null);

                Passed(profile, RenderPass.OpaqueModels);

                // Bullet holes on doors, after the doors (`R_DrawBrushModel`'s order).
                _world.DrawEntityDecals(_context);

                // Their render-to-texture shadows after both (`FUN_1800e05d0`'s `RenderProjectedTextures`). Both leave
                // the decal depth state bound and the translucent world sets none, so the opaque state goes back.
                _world.DrawEntityShadows(_context);
                _context.OMSetDepthStencilState(_depthOn, 0);
                Passed(profile, RenderPass.EntityDecals);

                // **The translucent world, after every opaque renderable** — `DrawTranslucentRenderables`
                // (`viewrender.cpp:4465`), not `DrawWorld`. A static prop behind glass was painted over it (B426).
                // A culled map draws it leaf by leaf between the translucent models below; one that cannot be
                // culled has no leaves to interleave by and draws it all here.
                TranslucentLeafRuns? worldLeaves = view.Culling is not null ? view.TranslucentLeaves : null;

                // "So immediately after opaques are done is the best time to snap off the depth buffer to a texture" (`viewrender.cpp:4511-4529`,
                // B1081): what the main view's particles fade against, its view model's too, until the frame ends. No other view has any.
                TakeSceneDepth(viewmodelCamera is not null && viewmodels is { Count: > 0 });

                if (worldLeaves is null)
                {
                    _world.DrawTranslucentWorld(_context);

                    // No leaves to interleave the grass by either: all of it, after the translucent world (B434).
                    if (_detailSprites is not null && view.WorldCamera is { } grassCamera)
                    {
                        SetGrass(_detailSprites);
                        _detailSprites.Draw(_device, _context, grassCamera.Matrix);
                    }
                }

                // `BeginTranslucentDetailRendering` (`viewrender.cpp:4564`): every leaf's sprite cursor rewound.
                view.Detail.Leaves.Begin();

                // **The see-through parts of models, after every solid one.** A hologram, a glass
                // visor and a cloaked spy all have to blend against what is behind them, so they
                // can only be drawn once that has been drawn — which is the same reason the world
                // keeps its translucent surfaces to the end.
                //
                // Depth is still TESTED so a hologram behind a wall stays hidden, and no longer
                // WRITTEN so it does not erase whatever is meant to show through it.
                _context.OMSetDepthStencilState(_depthReadOnly, 0);

                // **`DrawParticleSingletons`, before the leaf walk** (`viewrender.cpp:4570`, B734).
                if (view.WorldCamera is { } singletonCamera && _mainPlaced.Singletons.Count > 0)
                {
                    DrawParticleBatches(
                        _mainPlaced.Singletons, singletonCamera.Matrix, new WaterFrameTarget(_backBufferView, _depthView, _width, _height));
                    _context.OMSetDepthStencilState(_depthReadOnly, 0);
                }

                // **Back to front by the camera, never in input order** (the outside audit's
                // finding 2). This loop used to draw in scene order under a comment that defended
                // it with the sort's own argument — "blending is order-dependent" is exactly why
                // the order must come from the camera. The engine sorts translucent entries
                // ascending along the view axis (`CClientLeafSystem::SortEntities`,
                // `clientleafsystem.cpp:1758`) and walks the list backwards
                // (`viewrender.cpp:4577`), so the farthest blends first; this collects the
                // survivors, sorts them the same way, and walks them the same way.
                _translucentDraw.Clear();

                // **The collated translucent group** (B262): culled and classified once with the opaque
                // buckets, each at its nearest listed leaf (`ComputeTranslucentRenderLeaf`). Detail models
                // are in it too — a detail model mid-fade is translucent (B363).
                foreach ((int place, ModelInstance instance, bool twoPass) in _translucentEntries)
                {
                    _translucentDraw.Add((
                        worldLeaves is null ? 0 : place,
                        TranslucentOrder.Along(instance, view.TranslucentEye, view.TranslucentForward),
                        (instance, twoPass, -1)));
                }

                // **Each particle effect is a translucent renderable of the same list** (B734): `CreateRenderableHandle`
                // files it `RENDER_GROUP_TRANSLUCENT_ENTITY` (`clientleafsystem.cpp:651`), collated at its nearest listed
                // leaf and sorted there with the models by its box centre (`SortEntities`, `:1758`).
                if (view.WorldCamera is not null)
                {
                    // **The same list the models' places index** (Fable review): `Views.MainLeaves` at the collation, which
                    // is the plan's list here; a place past its end — the two gates disagreeing for one frame — draws at the
                    // last leaf rather than walking the planner off the list.
                    int planLeaves = worldLeaves is null ? 0 : view.Water.MainPruned?.Actual.Count ?? worldLeaves.LeafCount;

                    for (int effect = 0; effect < _mainPlaced.Used; effect++)
                    {
                        TranslucentPlacement placed = _mainPlaced.Items[effect].Placement;

                        _translucentDraw.Add((
                            planLeaves == 0 ? 0 : Math.Clamp(placed.Place, 0, planLeaves - 1),
                            TranslucentOrder.Along(placed.Centre, view.TranslucentEye, view.TranslucentForward),
                            (default, false, effect)));
                    }
                }

                // Sorted within each leaf, leaves in list order; with no leaves every entry is in place 0.
                TranslucentOrder.Sort(_translucentDraw);

                _translucentLeaves.Clear();

                foreach ((int leaf, float _, (ModelInstance, bool, int) _) in _translucentDraw)
                {
                    _translucentLeaves.Add(leaf);
                }

                // **The interleave** (`viewrender.cpp:4554-4695`): each leaf's world surfaces, back to front, with
                // that leaf's models after them — so a cloaked spy behind glass is covered by it (B426).
                // The grass goes in the same walk, per leaf, split around each entity in its leaf (B434).
                // Over the main view's pruned list when it draws one water side (B711): places map back to the world list.
                TranslucentInterleave.Plan(
                    worldLeaves is null ? 0 : view.Water.MainPruned?.Actual.Count ?? worldLeaves.LeafCount,
                    _translucentLeaves, _hasDetailAtPlace ??= HasDetailAtPlace,
                    _hasTranslucentAtPlace ??= HasTranslucentAtPlace, _translucentSteps);

                foreach (InterleaveStep step in _translucentSteps)
                {
                    if (step.Kind is InterleaveKind.Detail or InterleaveKind.DetailFast or InterleaveKind.DetailBeyond)
                    {
                        DrawDetailStep(step);
                        continue;
                    }

                    if (!step.IsEntity)
                    {
                        // The world's pass binds its own pipeline; the models' depth state goes back after it.
                        if (_world.DrawTranslucentLeaf(_context, view.Water.MainActual(step.Index)))
                        {
                            _context.OMSetDepthStencilState(_depthReadOnly, 0);
                        }

                        continue;
                    }

                    (ModelInstance instance, bool twoPass, int effect) = _translucentDraw[step.Index].Entry;

                    if (effect >= 0 && view.WorldCamera is { } effectCamera)
                    {
                        // `DrawModel( STUDIO_RENDER | STUDIO_TRANSPARENCY )` renders the effect whole, each renderer in turn
                        // (`particles_new.cpp:509-601`); one that refracts copies the frame first
                        // (`UpdateRefractTexture`, `viewrender.cpp:4614-4635`). The sprites set their own state, so the
                        // models' depth state goes back after.
                        DrawParticleBatches(
                            _mainPlaced.Items[effect].Batches,
                            effectCamera.Matrix,
                            new WaterFrameTarget(_backBufferView, _depthView, _width, _height),
                            oneEffect: true);
                        _context.OMSetDepthStencilState(_depthReadOnly, 0);
                        continue;
                    }

                    DrawInstance(instance, twoPass ? ModelPass.TranslucentOnly : ModelPass.EntireModel);

                    // **A fading static prop keeps its holes** (B642): `DrawModelStaticProp` draws its decals in whichever
                    // pass draws it, and the world decal pass that used to carry them drew them whatever the fade. A
                    // two-pass prop's were drawn with its opaque half.
                    // Blend and raster need no restoring after it: every step of this walk sets its own, the next model per
                    // batch (`DrawModel`), the world leaf per run (`DrawTranslucentLeaf`) and the grass on its draw
                    // (`DetailSpriteRenderer`).
                    if (ModelDecals.DrawsAfterTranslucent(instance, twoPass))
                    {
                        DrawDecalsOf(instance, _depthReadOnly);
                    }
                }

                // **`DrawNoZBufferTranslucentRenderables`, then what has no place** (B734): the beams and the glow-mode
                // sprites and trails in the walk's order, then the sun's `DrawOverlays` and the client effects, which the
                // engine draws after the view (`viewrender.cpp:1444`, `:1462-1463`). `DetailSpriteRenderer` owns every state
                // it needs (B373, `docs/findings/32-the-opaque-pass-blend-leak.md`), and what follows sets its own.
                if (view.WorldCamera is { } particleCamera)
                {
                    DrawIgnoringDepth(
                        _mainPlaced,
                        view.TranslucentEye,
                        view.TranslucentForward,
                        worldLeaves is null ? 0 : view.Water.MainPruned?.Actual.Count ?? worldLeaves.LeafCount,
                        particleCamera.Matrix,
                        new WaterFrameTarget(_backBufferView, _depthView, _width, _height),
                        null);
                    DrawParticleBatches(particleCamera.Matrix);
                }

                WorldRenderer.ResetBlend(_context);
                Passed(profile, RenderPass.Translucent);

                // **The intersection view, after the main one** (viewrender.cpp:5958-5961): the water side of a near
                // plane that crosses the surface, under the volume's height fog.
                // It is drawn as `VIEW_NONE` (:6098), and the end of its opaques marks the depth's copy not valid (:4541): its own particles do not fade,
                // nor does anything after it.
                if (view.Water.WaterDraw is { Intersects: true })
                {
                    _sceneBehind = default;
                }

                if (view.Water.WaterDraw is { } crossing && _world.DrawWaterIntersection(_context, crossing))
                {
                    _context.OMSetDepthStencilState(_depthOn, 0);
                    ReapplyCamera(view);
                }

                Passed(profile, RenderPass.WaterIntersection);

                // **"issue the pixel visibility tests"** (viewrender.cpp:1446-1450, B378): at the end of the main view,
                // against its finished depth and before the viewmodels, which the engine draws after the view and which
                // write the nearest tenth of this buffer.
                if (_occlusionProxies.Count > 0 && view.WorldCamera is { } occlusionCamera)
                {
                    _occlusion ??= OcclusionQueries.Create(_device);
                    _occlusion.Issue(_device, _context, _occlusionProxies, occlusionCamera.Matrix);
                    WorldRenderer.ResetBlend(_context);
                    _context.OMSetDepthStencilState(_depthOn, 0);
                }

                Passed(profile, RenderPass.Occlusion);

                // **`RenderPlayerSprites`, then `DrawViewModels`** (`viewrender.cpp:2140`, `:2160`; B549, B734): the
                // speaking head labels, unfogged, after the whole view and before the viewmodels, so a viewmodel part,
                // opaque or translucent, draws over a label. The particle effects drew in the translucent walk above.
                if (view.WorldCamera is { } labelCamera)
                {
                    DrawParticleBatches(_playerSpriteBatches, labelCamera.Matrix);
                }

                if (view.WorldCamera is { } glowCamera)
                {
                    DrawGlows(models ?? [], glowCamera.Matrix, viewport);
                }

                Passed(profile, RenderPass.PlayerSprites);
                DrawViewmodels(viewmodels, viewmodelCamera);
                _sceneBehind = default;
                Passed(profile, RenderPass.Viewmodels);

                // **`DrawUnderwaterOverlay`, right after the viewmodels** (viewrender.cpp:2160-2162, :1300-1340, B658): the
                // under-water view's `$underwateroverlay`, before the fade and the player's own overlay — the last one set
                // this frame, which a monitor under water sets when the main view sets none (B711).
                if (FrameUnderwaterOverlay(view.Water.UnderwaterOverlay, monitorOverlays) is { } underwater)
                {
                    _world.DrawScreenOverlay(_context, underwater, _world.Seconds, underwater: true);
                }

                // **`PerformScreenOverlay`, after the viewmodels and before the HUD** (viewrender.cpp:2177): the local
                // player's overlay over the finished world.
                if (ScreenOverlay is { } screenOverlay)
                {
                    _world.DrawScreenOverlay(_context, screenOverlay, _world.Seconds);
                }

                // **`DoEnginePostProcessing`, after the overlay and before the HUD** (viewrender.cpp:2194): the bloom
                // (B514). The HUD is drawn after it, so the HUD neither blooms nor is bloomed over.
                // **`DoPreBloomTonemapping` first** (viewpostprocess.cpp:1600-1661): the histogram of the frame as drawn,
                // the goal from it, then the material system's walk by this frame's game time.
                // **Whether THIS frame was drawn settled, read before the walk moves the exposure on** (B243): the world
                // above used `LinearLightScale`, which the walk below changes only for the next frame.
                Passed(profile, RenderPass.Overlay);

                bool exposureSettled = !ExposureWalks || _exposure.Settled;

                UpdateExposure();
                Passed(profile, RenderPass.Exposure);

                // Held while the viewer is paused (D279, above Valve; B915): no walk, and a paused seek lands on the playthrough's.
                float bloom = _bloomAmount.Next(
                    view.Feeds.Bloom, _world.Bloom, _world.HdrType, view.Feeds.Tonemap.UseBloom, view.Feeds.Tonemap.Bloom);

                _drawnSettled = exposureSettled && _bloomAmount.Settled;
                _drawnBloom = DisableBloom ? 0f : bloom;

                // **`Engine_Post` colors the picture by the map's tables in the same pass** (viewpostprocess.cpp:2325-2336, B1253).
                Tf2DemoSalvage.Scene.ColorCorrectionDraw correction =
                    ColorCorrects && view.Feeds.ColorCorrection is { } tables ? tables : Tf2DemoSalvage.Scene.ColorCorrectionDraw.None;

                if (_drawnBloom > 0f || correction.Tables.Count > 0)
                {
                    DrawBloom(_drawnBloom, correction);
                }

                Passed(profile, RenderPass.Bloom);

                // **The scale the HUD draws under is not the scene's** (viewrender.cpp:2211-2216): reset to 1 under integer
                // HDR before the 2D section, so a HUD panel's model draws unexposed. The capture log's is the world pass's (above).
                _world.SetToneMappingScaleLinear(
                    _context, ToneMapScaleAfterPostProcessing(_world.HdrType, _world.LinearLightScale));

                // **The freeze frame is taken here**: after the post-processing and the tone-map reset, before the 2D
                // (`viewrender.cpp:2218-2240`), so the held copy carries the bloom and not the HUD.
                if (freeze == FreezeFrameDraw.Take)
                {
                    CopyFreezeFrame(take: true);
                }
            }
            else
            {
                _points.DrawTriangles(_device, _context, mapFill, (0.30f, 0.34f, 0.42f));
            }

            // **The leaf box is depth TESTED, and the player markers are not.** That split is
            // Valve's, not ours: every debug overlay in the SDK carries its own `noDepthTest` flag
            // (`ndebugoverlay.h:24`) rather than the drawing code deciding for all of them.
            //
            // A leaf box describes GEOMETRY — it is the volume the engine culls and traces against —
            // so it has to be occluded by that geometry or it says nothing about where the wall is.
            // A player marker is the opposite: it stands in for somebody you cannot see, and hiding
            // it behind the wall they are behind would defeat the whole point of drawing it.
            //
            // **Back on the view's own viewport first** (B686): the exposure and bloom passes above set a whole-pixel
            // one, and the leaf boxes test against the world's depth, drawn half a pixel right and down.
            _context.RSSetViewports(1, in viewport);

            if (mapLines.Count > 0 && Drawn.WorldCamera is { } lineCamera)
            {
                _worldLines ??= WorldLineRenderer.Create(_device);

                _context.OMSetDepthStencilState(_depthReadOnly, 0);

                _worldLines.Draw(
                    _device, _context, mapLines, lineCamera.Matrix, 0.55f, 0.62f, 0.74f);
            }

            // Players are annotations on the world, so they ignore its depth.
            _context.OMSetDepthStencilState(_depthOff, 0);

            _points.Draw(_device, _context, points);
            Passed(profile, RenderPass.DebugLines);
        }

        // **The HUD is drawn OUTSIDE the block above, and that is deliberate.** Everything in there
        // is skipped when there is no map and nothing to plot — which is exactly the state the frame
        // rate meter is most wanted in, since a viewer sitting on an empty viewport is one that may
        // be struggling to load something.
        //
        // Last, so it is over everything, with depth off because a HUD is not in the world. Before
        // the capture below and Present, so it lands in both.
        if (DrawHud && vgui is not null && (vgui.Quads.Count > 0 || vgui.Models.Count > 0) && _vguiResolve is not null)
        {
            Viewport vguiViewport = new(0f, 0f, _width, _height, 0f, 1f);
            _context.RSSetViewports(1, in vguiViewport);
            _context.OMSetRenderTarget(_backBufferView, _depthView);
            _context.OMSetDepthStencilState(_depthOff, 0);

            _vgui ??= VguiRenderer.Create(_device, _context);
            _vgui.Draw(_device, _context, vgui, _vguiResolve, _width, _height, DrawPanelModels, _world);

            // VGUI sets an alpha blend and the world expects none, so it is put back rather than
            // left for whatever draws first next frame to discover.
            WorldRenderer.ResetBlend(_context);
        }

        Passed(profile, RenderPass.Hud);

        // Before the swap, while buffer 0 is still this frame's (`CaptureNextFrame`).
        if (_captureTo is { } file)
        {
            _captureTo = null;
            SaveBackBuffer(file);
        }

        if (FrameHash)
        {
            _frameImage = HashBackBuffer();
        }

        // **Synced to the display, which is also what paces the render loop.** The loop draws for
        // as long as Windows has nothing else for the thread, so without a sync interval it spins
        // a core producing frames no one can see. Blocking here until the next vertical blank
        // costs nothing, removes tearing, and hands the pacing to the one clock that matches what
        // the user is looking at.
        //
        // It does not pace playback: the clock is told how long the frame took, so a 60 Hz display
        // and a 144 Hz one play the same demo at the same speed.
        // **Asked for, not guaranteed.** A driver set to force vertical sync off ignores this
        // entirely - measured at about 600 frames a second with an interval of one - which is why
        // the frame limit in MainForm exists and is the ceiling that actually holds.
        SilkMarshal.ThrowHResult(
            _swapChain.Present(SyncInterval: VerticalSync ? 1u : 0u, Flags: 0u));

        Passed(profile, RenderPass.Present);
        profile?.EndFrame(_context);
    }

    /// <summary>
    /// The tone-map scale after post-processing, which the HUD is drawn under: `CViewRender::Render` resets it to 1 under
    /// integer HDR before the 2D section (viewrender.cpp:2211-2216).
    /// </summary>
    /// <param name="hdr">The HDR type in use.</param>
    /// <param name="scale">The scale the scene was drawn at.</param>
    /// <returns>The scale from here to the end of the frame.</returns>
    internal static float ToneMapScaleAfterPostProcessing(Content.Bsp.HdrType hdr, float scale) =>
        hdr == Content.Bsp.HdrType.IntegerHdr ? 1f : scale;

    /// <summary><c>ResetToneMapping( 1.0 )</c>: the scale and its average, not the bins' counts (`viewpostprocess.cpp:1121-1126`).</summary>
    private void ResetToneMapping()
    {
        _exposure.Reset(1f);
        _histogramSystem.MarkStale();
    }

    /// <summary>
    /// One frame of <c>DoPreBloomTonemapping</c> (`viewpostprocess.cpp:1614-1622`): the histogram's queries, then the
    /// goal from whatever counts it holds, EVERY frame, then the walk (B575, B514).
    /// </summary>
    private void UpdateExposure()
    {
        if (!ExposureWalks)
        {
            return;
        }

        SilkMarshal.ThrowHResult(_swapChain.GetBuffer(0u, out ComPtr<ID3D11Texture2D> back));

        try
        {
            _histogram ??= ExposureHistogram.Create(_device);
            _histogram.Measure(_device, _context, back, _backBufferView, _width, _height, _histogramSystem);
        }
        finally
        {
            back.Dispose();
        }

        Viewport viewport = new(0f, 0f, _width, _height, 0f, 1f);
        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_backBufferView, _depthView);
        WorldRenderer.ResetBlend(_context);

        for (int bin = 0; bin < AutoExposure.Bins; bin++)
        {
            _exposureValid[bin] = _histogramSystem.IsValid(bin);
        }

        DrawFeeds feeds = Drawn.Feeds;

        _exposure.Update(
            _histogramSystem.Counts,
            AutoExposure.Range(feeds.Tonemap.UseMin, feeds.Tonemap.Min, feeds.Tonemap.UseMax, feeds.Tonemap.Max),
            feeds.ExposureSeconds,
            _exposureValid);
    }

    /// <summary>Runs <see cref="BloomRenderer"/> over the back buffer, then puts the frame's target and viewport back.</summary>
    private void DrawBloom(float amount, Tf2DemoSalvage.Scene.ColorCorrectionDraw correction)
    {
        SilkMarshal.ThrowHResult(_swapChain.GetBuffer(0u, out ComPtr<ID3D11Texture2D> back));

        try
        {
            _bloom ??= BloomRenderer.Create(_device);
            _bloom.Draw(_device, _context, back, _gammaView, _width, _height, amount, correction);
        }
        finally
        {
            back.Dispose();
        }

        Viewport viewport = new(0f, 0f, _width, _height, 0f, 1f);
        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_backBufferView, _depthView);
        WorldRenderer.ResetBlend(_context);
    }

    /// <summary>Rebuilds the back buffer at a new size.</summary>
    /// <param name="width">New width in pixels.</param>
    /// <param name="height">New height in pixels.</param>
    /// <remarks>
    /// The view has to be released before <c>ResizeBuffers</c>, because the swap chain cannot
    /// resize a buffer something still holds a reference to. Skipping that release fails with a
    /// generic E_INVALIDARG that says nothing about the cause.
    /// </remarks>
    public void Resize(int width, int height)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        if (width <= 0 || height <= 0)
        {
            // Minimising reports a zero-sized framebuffer, which is not an error and must not
            // reach ResizeBuffers.
            return;
        }

        // A frame held at the old size cannot be copied over the new back buffer; the engine's `_rt_FullScreen` is remade too.
        // The same size keeps it (B738 review): a restore or a repeated size message is no reason to end a hold.
        if (width != _width || height != _height)
        {
            _freezeTexture.Dispose();
            _freezeTexture = default;
            _freezeHeld = false;
        }

        _world?.ClearGammaTwin(_backBufferView);
        _backBufferView.Dispose();
        _backBufferView = default;
        _gammaView.Dispose();
        _gammaView = default;
        ReleaseDepth();

        SilkMarshal.ThrowHResult(_swapChain.ResizeBuffers(
            BufferCount,
            (uint)width,
            (uint)height,
            Format.FormatB8G8R8A8Unorm,
            (uint)SwapChainFlag.AllowModeSwitch));

        // Kept in step with the swap chain, because the viewport passed to the rasteriser comes
        // from here. A stale size draws into a rectangle that no longer matches the buffer, which
        // scales and clips silently rather than failing.
        _width = width;
        _height = height;

        CreateBackBufferView();
    }

    /// <summary>Uploads a map's textured geometry, replacing anything already there.</summary>
    /// <param name="world">The triangles and their material batches.</param>
    /// <param name="assets">The map's textures and lightmap atlas.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <remarks>
    /// Once per map. The geometry does not move, the lighting is baked and the textures do not
    /// change, so a frame afterwards is a couple of hundred draw calls over resident resources.
    /// </remarks>
    public void UploadWorld(MapWorld world, MapAssets assets)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(assets);
        Lock();

        EnsureWorld();
        _world.UploadMap(_device, _context, world.Vertices, world.Batches, assets);
        DropMaterialRuns();
    }

    /// <summary>The material upload's invalidation (B426), in both halves: the renderer drops its translucent runs and
    /// overlays, gathered by the material kinds it just released, and either half could cull next.</summary>
    private void DropMaterialRuns()
    {
        foreach (ViewHalf half in _views.Both)
        {
            half.TranslucentLeaves = null;
            half.Overlays = null;

            // Each monitor's and the sky's too (B711): made again at the next cull, whether or not its camera moved.
            foreach (MonitorHalf monitor in half.Monitors)
            {
                monitor.Lists = null;
            }

            half.SkyLists = null;
        }
    }

    /// <summary>The level whose textures are up, whose table a late model grows (<see cref="UploadModels"/>).</summary>
    private MapAssets? _worldAssets;

    /// <summary>Uploads the textures a late model appended since the level's went up (<see cref="UploadWorldTextures"/>).</summary>
    /// <param name="assets">The map's textures, with whatever a late load appended.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    public void UploadAppendedWorldTextures(MapAssets assets)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(assets);
        Lock();

        EnsureWorld();
        _world.UploadAppendedTextures(_device, _context, assets);
    }

    /// <summary>Uploads a map's textures, without touching its geometry.</summary>
    /// <param name="assets">The map's textures and lightmap atlas.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    public void UploadWorldTextures(MapAssets assets) => PutUpWorldTextures(assets, again: false);

    private void PutUpWorldTextures(MapAssets assets, bool again)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(assets);
        Lock();

        EnsureWorld();
        ReleaseSheets();

        if (again)
        {
            _world.ReuploadTextures(_device, _context, assets);
        }
        else
        {
            _world.UploadTextures(_device, _context, assets);
        }

        // Each effect's texture goes up at its first draw, which reads its file: usually from Windows' memory after this (B968).
        _ = System.Threading.Tasks.Task.Run(assets.ReadSheetsAhead).ContinueWith(
            read => _render.LogWarning(read.Exception, "reading the effects' textures ahead"),
            System.Threading.CancellationToken.None,
            System.Threading.Tasks.TaskContinuationOptions.OnlyOnFaulted,
            System.Threading.Tasks.TaskScheduler.Default);
        _worldAssets = assets;
        DropMaterialRuns();

        _water = assets.Water;
        _waters = assets.Waters;
        _screenOverlays = assets.ScreenOverlays;

        // A new map's first plan is said even when its indices match the last map's.
        foreach (ViewHalf each in _views.Both)
        {
            each.Water.LastWaterPlan = null;
        }
        _materialNames = [.. assets.Materials.Select(material => material.Name)];

        foreach (ViewHalf half in _views.Both)
        {
            half.ClearWater();
        }

        // The view keeps the last map's distances unless this one places a water_lod_control.
        _waterLod.EnterMap(assets.WaterLod);
        _world.WaterLod = _waterLod.Current;
    }

    private Content.Bsp.BspWater _water = new([], []);
    private IReadOnlyList<MapWater?> _waters = [];
    private IReadOnlyDictionary<string, ScreenOverlayMaterial> _screenOverlays = new Dictionary<string, ScreenOverlayMaterial>();
    private string[] _materialNames = [];

    /// <summary>
    /// <c>r_debugcheapwater</c>'s question, answered with the values the plan USED (B664): the fog volume the walk found,
    /// the distance and cheap end <c>Determine</c> compared, and its answer. Said when the half's plan changes; the
    /// distance is printed but not compared, so a moving camera inside one leaf does not log every frame.
    /// </summary>
    private void ReportWaterPlan(WaterPlan water, FogVolumeInfo fog, int material, float cheapEnd, WaterRenderInfo info)
    {
        (int, int, bool, int, float, WaterRenderInfo) plan = (fog.Volume, fog.Leaf, fog.EyeInFogVolume, material, cheapEnd, info);

        if (water.LastWaterPlan is { } last && last.Equals(plan))
        {
            return;
        }

        water.LastWaterPlan = plan;
        _render.LogInformation(
            "{Message}",
            string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"{(water.Monitor ? "monitor " : "")}water plan: volume {fog.Volume} leaf {fog.Leaf} eye in {fog.EyeInFogVolume} dist to water {fog.DistanceToWater} " +
                $"cheap end {cheapEnd} material {(material >= 0 && material < _materialNames.Length ? _materialNames[material] : "-")} " +
                $"cheap {info.CheapWater} refract {info.Refract} reflect {info.Reflect}"));
    }

    /// <summary>
    /// A water view's world list as its <c>DrawSetup</c> prunes it, and, with <c>DF_DRAW_ENTITITES</c>, its renderables as
    /// that list collates them (B711): under the frustum it pushes, the reflection's mirrored one and every other view's the
    /// main one, sorted from that view's own origin and forward (<c>SetupRenderablesList</c>, <c>viewrender.cpp:3431-3465</c>).
    /// </summary>
    /// <param name="plan">The camera's plan, which the lists go into.</param>
    /// <param name="culling">The camera's culling, whose world list every water view but the reflection prunes.</param>
    /// <param name="view">The water view.</param>
    /// <param name="reflection">Whether it is the reflection, which prunes its own cull's list.</param>
    /// <param name="viewing">Its camera: the reflection's mirrored one, every other view's the main one.</param>
    /// <param name="frustum">That camera's volume, with its areas' (B1214).</param>
    private void PlanWaterLeaves(
        WaterPlan plan, WorldCulling culling, WaterView view, bool reflection, FreeCamera viewing, ViewFrustum frustum)
    {
        int at = plan.WaterPruned.Count;

        if (plan.WaterLeafLists.Count == at)
        {
            plan.WaterLeafLists.Add(([], []));
        }

        (List<int> leaves, List<int> actual) = plan.WaterLeafLists[at];

        if (reflection)
        {
            plan.ReflectionCull.PruneList(view.Draw, leaves, actual);
        }
        else
        {
            WaterViews.PruneList(culling.MainLeaves, view.Draw, culling.LeafInWaterTest, leaves, actual);
        }

        plan.WaterPruned.Add((view, actual));

        if ((view.Draw & ViewDraws.DrawEntities) == 0)
        {
            return;
        }

        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = viewing.Basis();

        // Its glow queries are its kind's (`CurrentViewID()`), and its target is 1024 square (`AdjustView`, `:5251-5289`).
        plan.WaterRenderables.Add(new RenderableView(
            leaves,
            reflection ? Occluded(culling, frustum, viewing) : frustum,
            viewing.Origin,
            right,
            up,
            forward,
            viewing,
            WaterGlowView(view.Kind),
            WorldRenderer.WaterTargetSize));
        plan.WaterRenderers.Add((view, viewing.Origin, forward, viewing.ToMatrix()));

        if (reflection)
        {
            plan.ReflectionDetailEye = (viewing.Origin, forward);
        }
    }

    /// <summary>
    /// <c>CViewRender::DrawWorldAndEntities</c> for this camera (B62): the visible fog volume, its material's
    /// <c>WaterRenderInfo</c> and the views it needs.
    /// </summary>
    /// <remarks>
    /// The visible-set test is the cull's own <see cref="WorldCulling.VisibleByLeaf"/>, which is already the PVS
    /// within the frustum, so the walk's separate frustum test passes everything (the engine tests the node box
    /// against the frustum at 0x1800e0fac; a leaf in the visible set has passed the same test).
    /// </remarks>
    /// <param name="plan">The camera's plan: the main view's or the monitor's (B711), cleared and refilled.</param>
    /// <param name="culling">The camera's own culling, walked from it.</param>
    /// <param name="camera">The camera, which the water views' eye, frustum and 2D sky follow.</param>
    /// <param name="walked">Whether its world list was walked, so its prunes keep leaves and not every face.</param>
    /// <param name="frustum">The volume it was walked by, which every water view but the reflection keeps.</param>
    /// <param name="areas">What the server says of the areas, for the reflection's own walk of the portals (B1214); null for none.</param>
    /// <remarks>
    /// The monitor's plan says so in its log line, and its water views draw no renderables yet (B711). The fog its water
    /// views draw under where they take the view's is handed over at its draw, the main view's from the half's feeds, as
    /// the host renders it after this cull (<see cref="ViewGates"/>).
    /// </remarks>
    private void PlanWater(
        WaterPlan plan, WorldCulling? culling, FreeCamera camera, bool walked, ViewFrustum frustum, Core.Scene.AreaState? areas)
    {
        plan.Clear();

        if (culling is not { CanCull: true } || _water.Volumes.Count == 0)
        {
            // Not planning: the next plan, whenever it comes, is new.
            plan.LastWaterPlan = null;
            return;
        }

        FogVolumeInfo fog = VisibleFogVolume.Find(
            culling.Tree, _water, camera.Origin,
            leaf => leaf >= 0 && leaf < culling.VisibleByLeaf.Length && culling.VisibleByLeaf[leaf],
            (_, _) => true);

        (int material, MapWater? water) = WaterViews.FogVolumeWater(fog, _water.Volumes, _waters, _materialNames);

        float cheapEnd = _waterLod.Current.End;
        WaterRenderInfo info = WaterRenderInfo.Determine(water?.View, fog.DistanceToWater, cheapEnd, WaterConVars.Defaults);

        ReportWaterPlan(plan, fog, material, cheapEnd, info);

        // DoesViewPlaneIntersectWater (viewrender.cpp:2741) through DoesBoxIntersectWaterVolume (engine.dll 0x18012ea20).
        bool crosses = WaterViews.ViewPlaneIntersectsWater(
            WaterViews.NearPlane(camera), fog.WaterHeight, fog.Volume,
            (min, max) => VisibleFogVolume.BoxIntersectsVolume(culling.Tree, min, max, fog.Volume));

        IReadOnlyList<WaterView> views = WaterViews.Plan(
            info, new WaterFrame(fog.EyeInFogVolume, DrawSkybox, fog.WaterHeight, crosses), ViewClears.Depth);

        WaterView main = views.First(view => view.Target == WaterViewTarget.BackBuffer);

        plan.SimpleViewDraws = main.Draw;

        // CUnderWaterView::Setup's overlay, from the fog volume's material (the bottom one from inside), B658.
        plan.UnderwaterOverlay = WaterViews.UnderwaterOverlay(info, fog.EyeInFogVolume, water) is { } overlay &&
            _screenOverlays.TryGetValue(overlay, out ScreenOverlayMaterial? loaded)
                ? loaded
                : null;

        // From inside the volume the main view draws under its own fog: SetFogVolumeState( fogInfo, false ), the bottom
        // material's (engine.dll 0x1800e0cd0).
        if (main.Fog == WaterViewFog.Volume &&
            WaterViews.VolumeFogFor(water, fog.WaterHeight, useHeightFog: false) is { } inside)
        {
            plan.WaterMainFog = new(inside.Start, inside.End, inside.Color.Red, inside.Color.Green, inside.Color.Blue, inside.MaxDensity);
            plan.WaterMainClear = WorldRenderer.MainViewFogClear(main, inside);
        }

        if (info.CheapWater)
        {
            return;
        }

        // The surface's own material: with the eye out, FogVolumeMaterial returns the surface index without a name search.
        int surface = WaterViews.FogVolumeMaterial(fog with { EyeInFogVolume = false }, _water.Volumes, _waters, _materialNames);

        ((float X, float Y, float Z) origin, (float Pitch, float Yaw, float Roll) angles) =
            WaterViews.Reflect(camera.Origin, camera.Angles, fog.WaterHeight);

        FreeCamera reflected = new()
        {
            Origin = origin,
            Angles = angles,
            FieldOfView = camera.FieldOfView,
            NearZ = camera.NearZ,
            FarZ = camera.FarZ,
            Aspect = camera.Aspect,
        };

        // **The reflection's own world list** (B711, `ReflectionCull`): walked from the mirrored camera under the main
        // view's PVS. Every other water view's list is the main view's (`g_WorldListCache`), so it draws the main runs.
        // Its walk of the area portals starts in the water's leaf and has them mirrored too (`viewrender.cpp:6009`, `:5427`).
        bool reflects = views.Any(each => each.Kind == WaterViewKind.Reflection);
        ViewFrustum mirroredFrustum = reflects && culling.Portals is { } portals
            ? portals.Clip(reflected, areas, fog.WaterHeight, fog.Leaf)
            : reflected.Frustum();
        ReflectionWorld? reflection = reflects && _world is { } world
            ? plan.ReflectionCull.Cull(
                reflected, camera.Origin, world.IsTwoSidedMaterial, world.IsBlendedMaterial, plan.ReflectionOverlayLists, mirroredFrustum)
            : null;

        // **Each water view's own `ComputeShadowTextures`** (`CBaseWorldView::DrawExecute`, `viewrender.cpp:5494`), in the
        // order they draw, ahead of the main view (B702): the leaves of its own world list as its `PruneWorldListInfo` keeps
        // them (`DrawSetup`, `:5429`). Its frustum and screen are the main view's, so not kept here: that call runs after
        // `DrawSetup`'s `PopView` (`:5440`) and before `PushView`'s `Push3DView` (`:5506` to `:5329`, `:5349`), and
        // `PopView` (engine.dll `0x1800d7150`) restores the view under it — the main one — with its frustum and origin
        // (`0x1800d6600`), which `CullBox` and `ComputePixelDiameterOfSphere` then read.
        bool mainSkipped = false;

        foreach (WaterView each in views)
        {
            if (!mainSkipped && each == main)
            {
                mainSkipped = true;
                continue;
            }

            bool own = each.Kind == WaterViewKind.Reflection;

            plan.WaterShadowViews.Add((own, own ? plan.ReflectionCull.PrunedLeaves(each.Draw) : culling.PrunedLeaves(walked, each.Draw)));
            PlanWaterLeaves(plan, culling, each, own, own ? reflected : camera, own ? mirroredFrustum : frustum);
        }

        // **The camera's eye, not the device's**: the closure runs while this half draws, by when the other half may hold the
        // next frame's (finding 98 §9 step 1). The 2D sky is centred on it, as the half's eye is the main camera's.
        (float X, float Y, float Z) eye = camera.Origin;
        float farZ = camera.FarZ;

        // Its own eye for the reflection, whose view origin is the mirrored one: the box's corners just reach the far plane.
        float[] mirrored = reflected.ToMatrix();

        plan.WaterDraw = new WaterDraw(
            views, material, fog.WaterHeight, camera.ToMatrix(), mirrored, Fog: null,
            through =>
            {
                if (DrawSkybox && _skybox is { HasSky: true } sky)
                {
                    sky.Draw(_device, _context, ReferenceEquals(through, mirrored) ? origin : eye, through, farZ, _world?.LinearLightScale ?? 1f);
                }
            },
            view => DrawWaterViewRenderables(plan, view))
        {
            SurfaceMaterial = surface,
            Reflection = reflection,

            // This plan's pruned lists, read while its half draws (finding 98 §9 step 1).
            PrunedLeaves = plan.PrunedActual,
        };
    }

    /// <summary>One camera's monitor view for this half: its view, cull, lists and water plan (B511, B702, B711, B715).</summary>
    /// <param name="monitor">The half's monitor at the camera's place in the walk.</param>
    /// <param name="pointCamera">The camera.</param>
    /// <param name="camera">The main view, whose setup the monitor view rides on.</param>
    private void SetMonitorCamera(MonitorHalf monitor, Core.Scene.ScenePointCamera pointCamera, FreeCamera camera)
    {
        // The monitor view rides on the main one's setup (`DrawMonitors( GetView( STEREO_EYE_MONO ) )`, B511).
        monitor.Camera = pointCamera;
        monitor.View = MonitorView.Camera(pointCamera, camera);

        // **The monitor's world from its own camera, culled here with the main view** (B702): its surfaces are what its
        // shadows are cut on, and the game thread cuts them. Kept while the point camera does not move (`MonitorCull`).
        monitor.Batches = DrawsMonitor && _world is { } monitorWorld && monitor.View is { } monitorView
            ? monitor.Cull.Batches(
                pointCamera, monitorView.Origin.X, monitorView.Origin.Y, monitorView.Origin.Z, monitorView.Frustum(), monitorWorld.IsTwoSidedMaterial)
            : null;

        // **Its own translucent runs and overlays, from the same walk** (B711): `ViewDrawScene` builds the monitor view's own
        // world list (`DrawSetup`, `viewrender.cpp:5411-5440`), whose translucent pass walks its leaves and whose overlays are
        // queued from its surfaces. Made again only when that cull ran again; the eye they sort from is the cull's key.
        if (monitor.Batches is not null && monitor.View is { } listed && _world is { } blendedWorld &&
            monitor.Lists?.Version != monitor.Cull.Version)
        {
            (TranslucentLeafRuns? translucent, IReadOnlyList<WorldBatch> overlays) = WorldLists.TranslucentAndOverlays(
                monitor.Cull.Culling, walked: true, monitor.OverlayLists, listed.Origin, blendedWorld.IsBlendedMaterial);

            monitor.Lists = (translucent, overlays, monitor.Cull.Version);

            // Its detail build covers this walk's leaves: built again though its key is the same.
            monitor.Detail.BuiltFor = null;
        }

        PlanMonitorWater(monitor);
    }

    /// <summary>
    /// The monitor's own <c>DrawWorldAndEntities</c> (B711): <c>ViewDrawScene( …, VIEW_MONITOR )</c> plans its water from the
    /// point camera exactly as the main view does from its own, with no view-id branch in <c>DetermineWaterRenderInfo</c> or
    /// <c>DrawWorldAndEntities</c> (`viewrender.cpp:2485-2718`, `:3168-3238`), and walks its reflection under its own
    /// <c>ViewSetupVis</c>.
    /// </summary>
    /// <remarks>
    /// Planned again only when what it is a function of changed: the monitor's cull, <c>r_skybox</c>, the cheap-water end and
    /// the lens. The fog it draws under is handed over at draw time.
    /// </remarks>
    private void PlanMonitorWater(MonitorHalf monitor)
    {
        if (monitor.Batches is null || monitor.View is not { } monitorView)
        {
            monitor.Water.Clear();
            monitor.WaterFor = null;
            return;
        }

        // The lens is the main view's (`MonitorView.Camera`), which the cull's key, the point camera, does not hold. A new
        // map's culling makes a new monitor, whose key starts empty.
        (int, bool, float, float, float, float, Occlusion) key = (
            monitor.Cull.Version, DrawSkybox, _waterLod.Current.End, monitorView.Aspect, monitorView.NearZ, monitorView.FarZ, Occlusion);

        if (monitor.WaterFor is { } planned && planned.Equals(key))
        {
            return;
        }

        monitor.WaterFor = key;
        monitor.Frustum = Occluded(monitor.Cull.Culling, monitorView.Frustum(), monitorView);
        PlanWater(monitor.Water, monitor.Cull.Culling, monitorView, walked: true, monitor.Frustum, areas: null);

        // Its reflection walked again: its sprites are built again though their key is the same.
        monitor.Water.ReflectionDetailBuiltFor = null;
        PruneOwnView(monitor.Water, monitor.Cull.Culling, walked: true);
    }

    /// <summary>
    /// A camera's own view's pruned list (B711, D251): <c>PruneWorldListInfo</c> by the water sides it draws
    /// (`DrawSetup`, `viewrender.cpp:5429`; `:3539-3582`), which its renderables collate over and its translucent pass walks.
    /// Null when it draws both sides, the list as it is.
    /// </summary>
    private static void PruneOwnView(WaterPlan plan, WorldCulling? culling, bool walked)
    {
        plan.MainPruned = null;

        if (culling is { CanCull: true } && walked &&
            (plan.SimpleViewDraws & (ViewDraws.RenderUnderWater | ViewDraws.RenderAboveWater)) !=
            (ViewDraws.RenderUnderWater | ViewDraws.RenderAboveWater))
        {
            (List<int> leaves, List<int> actual) = plan.MainPrunedStorage;
            WaterViews.PruneList(culling.MainLeaves, plan.SimpleViewDraws, culling.LeafInWaterTest, leaves, actual);
            plan.MainPruned = (leaves, actual);
        }
    }

    /// <summary>The view's cheap-water distances for this viewer's life (B62).</summary>
    private readonly WaterLodSession _waterLod = new();

    /// <summary>Uploads a map's projected geometry, keeping the textures already resident.</summary>
    /// <param name="world">The triangles and their material batches.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <remarks>
    /// **This is the resize path.** The projection is baked into the vertices, so a viewport that
    /// changes size needs new vertices - and nothing else. Re-uploading the textures alongside them
    /// cost 208 texture creations and mip chains per resize.
    /// </remarks>
    public void UploadWorldGeometry(MapWorld world)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        EnsureWorld();
        _world.UploadGeometry(_device, world.Vertices, world.Batches);

        // Queued per view from the walk, in SetCamera (B457); null until then.
        // One queue per view half, because each reuses the lists it returns (B581 rung 2).
        // Each monitor's own queues are made with it (`MonitorAt`) from these; the resize path keeps the monitors themselves.
        _overlaySource = (world.OverlayFragments, world.FaceSpans);

        foreach (ViewHalf half in _views.Both)
        {
            half.OverlayLists = new OverlayRenderLists(world.OverlayFragments, world.FaceSpans);
            half.Water.ReflectionOverlayLists = new OverlayRenderLists(world.OverlayFragments, world.FaceSpans);

            foreach (MonitorHalf monitor in half.Monitors)
            {
                monitor.OverlayLists = new OverlayRenderLists(world.OverlayFragments, world.FaceSpans);
                monitor.Water.ReflectionOverlayLists = new OverlayRenderLists(world.OverlayFragments, world.FaceSpans);
                monitor.Lists = null;
            }

            half.SkyOverlayLists = new OverlayRenderLists(world.OverlayFragments, world.FaceSpans);
            half.SkyLists = null;
            half.Overlays = null;
        }

        _world.Overlays = null;
    }

    /// <summary>Replaces the decals the game has placed on the world — bullet holes and the demo's decal events (B415).</summary>
    /// <param name="vertices">Their triangles, grouped by material.</param>
    /// <param name="batches">One run per material.</param>
    /// <param name="entityBatches">The runs on brush entities, drawn with them after the world's.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    public void UploadShotDecals(
        IReadOnlyList<WorldVertex> vertices, IReadOnlyList<WorldBatch> batches, IReadOnlyList<WorldBatch> entityBatches)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        _world?.UploadShotDecals(_device, _context, vertices, batches, entityBatches);
    }

    /// <summary>The two view halves `SetCamera` alternates between (B581 rung 2, <see cref="ViewHalves"/>).</summary>
    private readonly ViewHalves _views;

    /// <summary>The half the game thread's current frame culls into, flipped at the start of each
    /// <see cref="SetCamera(FreeCamera, bool)"/>.</summary>
    /// <remarks>**Game-thread readers only.** The draw reads <see cref="Drawn"/>, the half its frame was handed, because
    /// this one is the next frame's once the wait moves past the camera (finding 98 §9 step 5); the readers of each are
    /// listed in finding 98 §9 step 3.</remarks>
    private ViewHalf Half => _views.Cull;

    /// <summary>The half the draw running now was handed.</summary>
    private ViewHalf Drawn => _views.Drawn;

    /// <summary>The map's <c>sky_camera</c>, or null when it declares none.</summary>
    private ((float X, float Y, float Z) Origin, float Scale)? _skyRoom;

    /// <summary>Whether and when the 3D skybox draws — Valve's <c>r_3dsky</c>.</summary>
    /// <remarks>
    /// **An INT with three states, not a switch** (<c>viewrender.cpp:113</c>):
    /// <c>static ConVar r_3dsky( "r_3dsky","1", 0, "Enable the rendering of 3d sky boxes" );</c>
    ///
    /// 0 off, 1 draws the room only when a `SURF_SKY` face is in view, 2 draws it regardless. The
    /// third state is the one a bool would delete, and it is the one that matters here: this viewer
    /// has a free camera that can stand where the map never expected, and `2` is how you see the
    /// room from there.
    ///
    /// **Not cheat-gated, and that is deliberate on Valve's part** — the flags argument is 0, where
    /// <c>r_skybox</c> on the next line carries <c>FCVAR_CHEAT</c>. So turning the 3D sky off is
    /// something a player may do in a real game, which is the owner's requirement exactly.
    /// </remarks>
    public int Draw3dSky
    {
        get => _draw3dSky;

        set
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            Lock();

            _draw3dSky = value;

            // The cull is only rerun on a view change, so a toggle flipped while the camera is
            // still would otherwise not take effect until the user next moved. Both halves: either could cull next.
            foreach (ViewHalf half in _views.Both)
            {
                half.CulledFor = null;
            }
        }
    }

    private int _draw3dSky = SkyboxView.DrawsByDefault;

    /// <summary>Tells the renderer where the map's 3D skybox is anchored.</summary>
    /// <param name="skyCamera">The <c>sky_camera</c>'s origin and scale, or null for no 3D sky.</param>
    /// <remarks>
    /// **Set with the map, because it is a property OF the map** — the same lifetime as the cull
    /// this pairs with. Null leaves the sky pass off entirely, which is what an indoor map with no
    /// `sky_camera` needs and what every map got before the pass existed.
    /// </remarks>
    public void SetSkyCamera(((float X, float Y, float Z) Origin, float Scale)? skyCamera)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        _skyRoom = skyCamera;
    }

    /// <summary>The fog the main view and the viewmodels draw through, or null for none (B139).</summary>
    /// <remarks>
    /// `CRendering3dView::EnableWorldFog` (viewrender.cpp:4708): the local player's fog.
    ///
    /// **The game thread's, with no lock** (finding 98 §9 step 4): the draw reads its half's <see cref="DrawFeeds"/>, taken
    /// at the hand-off, and nothing before it reads this. So it is set AFTER <see cref="SetCamera(FreeCamera, bool)"/>: the
    /// host renders the fog through the gates that cull decided (<see cref="ViewGates"/>, D283 group B), as
    /// `CViewRender::RenderView` follows `SetUpViews`.
    /// </remarks>
    public Tf2DemoSalvage.Core.Scene.SceneFog? WorldFog
    {
        get => _worldFog;
        set
        {
            if (_worldFog == value)
            {
                return;
            }

            _worldFog = value;

            // A transition, so it is logged once per change rather than per frame.
            _render.LogInformation("{Message}", $"world fog: {value?.ToString() ?? "none"}");
        }
    }

    private Tf2DemoSalvage.Core.Scene.SceneFog? _worldFog;

    /// <summary>
    /// What the server says of the map's areas (B1214), or null for the whole view. Set BEFORE <see cref="SetCamera(FreeCamera, bool)"/>, whose cull
    /// reads it: `SetAreaState` runs as the packet is read, before any view.
    /// </summary>
    public Core.Scene.AreaState? AreaState { get; set; }

    /// <summary>What the map's occluders are asked by (B1229). Set BEFORE <see cref="SetCamera(FreeCamera, bool)"/>, as <see cref="AreaState"/> is.</summary>
    public Occlusion Occlusion { get; set; }

    /// <summary>A view's volume with the occluders its own eye has before it: each view pushed is `SetView` of its own (engine.dll <c>0x18010cbf0</c>).</summary>
    private ViewFrustum Occluded(WorldCulling? culling, ViewFrustum frustum, FreeCamera camera) =>
        culling?.Occluders?.In(frustum, camera, Occlusion) ?? frustum;

    /// <summary>
    /// The render context's fog colour `SetClearColorToFogColor` reads (`viewrender.cpp:754-768`), or null: the main view
    /// clears to it where `ViewDrawScene` says (<see cref="WorldRenderer.ClearsMainViewToFog"/>). The game thread's, with no
    /// lock, like <see cref="WorldFog"/>, and set after <see cref="SetCamera(FreeCamera, bool)"/> for the same reason.
    /// </summary>
    public (float Red, float Green, float Blue)? ClearFogColor { get; set; }

    /// <summary>The 3D skybox's own fog, <c>m_skybox3d.fog</c>, or null for none (B139).</summary>
    /// <remarks>
    /// `CSkyboxView::Enable3dSkyboxFog` (viewrender.cpp:4806), its distances divided by the sky
    /// camera's scale there. The game thread's, with no lock, like <see cref="WorldFog"/>.
    /// </remarks>
    public Tf2DemoSalvage.Core.Scene.SceneFog? SkyFog
    {
        get => _skyFog;
        set
        {
            if (_skyFog != value)
            {
                _render.LogInformation("{Message}", $"sky fog: {value?.ToString() ?? "none"}");
            }

            _skyFog = value;
        }
    }

    private Tf2DemoSalvage.Core.Scene.SceneFog? _skyFog;

    /// <summary>`1 / m_skybox3d.scale`, or one when the scale is not positive (viewrender.cpp:4821).</summary>
    private float SkyFogDistanceScale => _skyRoom is { Scale: > 0f } room ? 1f / room.Scale : 1f;

    /// <summary>The sky room's fog in its own small units, which its effects are drawn in.</summary>
    private Tf2DemoSalvage.Core.Scene.SceneFog? SkyEffectFog =>
        Drawn.Feeds.SkyFog is { } fog
            ? fog with { Start = fog.Start * SkyFogDistanceScale, End = fog.End * SkyFogDistanceScale }
            : null;

    /// <summary>The 2D skybox, drawn around the eye.</summary>
    private SkyboxRenderer? _skybox;

    /// <summary><c>CurrentViewOrigin()</c> — where this frame is being drawn from.</summary>
    /// <remarks>
    /// **The same field the frustum, the world cull and the 2D sky already read**, exposed rather
    /// than recomputed, because everything that measures a distance from the viewer has to agree
    /// with the cull about where the viewer is (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#one-camera-or-the-cull-lies`).
    ///
    /// **Null until a camera has been uploaded**, which is a real state — a device exists before
    /// the first frame is placed — and not the map origin. A consumer that read `(0, 0, 0)` there
    /// would measure every distance from the corner of the world.
    /// </remarks>
    public (float X, float Y, float Z)? Eye => Half.Placed ? Half.Eye : null;

    /// <summary>Whether the 2D skybox draws — Valve's <c>r_skybox</c>.</summary>
    /// <remarks>
    /// <c>static ConVar r_skybox( "r_skybox","1", FCVAR_CHEAT, "Enable the rendering of sky boxes" );</c>
    /// (<c>viewrender.cpp:114</c>). **Cheat-gated, where `r_3dsky` on the line above is not** — and
    /// that difference is Valve's rather than a choice here: turning the 3D room off is a legitimate
    /// preference, turning the sky itself off is seeing through the world.
    ///
    /// Read as a bool, because Valve reads it as one: `r_skybox.GetBool()` at
    /// <c>viewrender.cpp:1426</c>, <c>:2849</c> and <c>:4982</c>, unlike `r_3dsky`'s `GetInt()`.
    /// </remarks>
    public bool DrawSkybox { get; set { Lock(); field = value; } } = true;

    /// <summary>Gives the 2D skybox its six faces, replacing whichever it had.</summary>
    /// <param name="faces">
    /// The six textures in <c>SkyboxGeometry</c>'s order, or empty for a map whose sky would not
    /// load — which draws no sky rather than a partial box.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="faces"/> is null.</exception>
    public void SetSkyFaces(IReadOnlyList<MapTexture?> faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        ReleaseSkyFaces();
        _skyFaces = faces;

        if (faces.Count != SkyboxGeometry.Faces)
        {
            _skybox?.SetFaces([]);
            return;
        }

        _skybox ??= SkyboxRenderer.Create(_device);
        _skybox.UploadFaces(_device, _context, faces, _skyTextures);
    }

    /// <summary>The faces last given, to put up again (<see cref="PicMip"/>).</summary>
    private IReadOnlyList<MapTexture?> _skyFaces = [];

    private readonly List<ComPtr<ID3D11ShaderResourceView>> _skyTextures = [];

    private void ReleaseSkyFaces()
    {
        foreach (ComPtr<ID3D11ShaderResourceView> held in _skyTextures)
        {
            held.Dispose();
        }

        _skyTextures.Clear();
    }

    /// <summary>Gives the device the map's detail props — the grass (B361).</summary>
    /// <param name="props">The detail props, from <see cref="MapAssets.DetailProps"/>.</param>
    /// <param name="rectangles">The sprite dictionary they index.</param>
    /// <param name="sheet">The one material they are all drawn from, or null.</param>
    /// <param name="controller">
    /// The map's <c>env_detail_controller</c> distances, or null when it carries none — see
    /// <see cref="LiveDetailFade"/>.
    /// </param>
    /// <param name="models">
    /// The detail model dictionary — one path per entry, indexed by a model-type prop's
    /// <see cref="BspDetailProp.DetailModel"/> (B363). Empty for a map that scatters only sprites.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <remarks>
    /// **Held as data rather than uploaded as geometry**, because a detail sprite's quad depends on
    /// where the eye is: its alpha comes from the distance and two of the three orientations have
    /// their angles recomputed from the view every frame. The quads are built in
    /// <see cref="RebuildDetailSprites"/> when the view changes.
    ///
    /// **A map with no detail props is ordinary** — `cp_badlands` has none — and so is a machine
    /// with no TF2 install, where the sheet does not resolve. Both draw no grass rather than
    /// failing.
    /// </remarks>
    public void SetDetailProps(
        IReadOnlyList<BspDetailProp> props,
        IReadOnlyList<BspDetailSprite> rectangles,
        MapTexture? sheet,
        (float FadeStart, float FadeEnd)? controller,
        IReadOnlyList<string> models)
    {
        ArgumentNullException.ThrowIfNull(props);
        ArgumentNullException.ThrowIfNull(rectangles);
        ArgumentNullException.ThrowIfNull(models);
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        _detailTexture = props.Count == 0 || rectangles.Count == 0 ? null : sheet;

        _detailProps = props;
        _detailRectangles = rectangles;
        _detailReach = new DetailReach(props, rectangles);
        _detailModelNames = models;

        // **Set before the early return below, not after it.** A map with no detail props still
        // has a controller, and the next map's props would otherwise be drawn at this one's
        // distance — the stale-pairing fault `SetWorldCulling` documents.
        _detailController = controller;

        UploadDetailSheet();
    }

    /// <summary>The grass's texture as last given, to put up again (<see cref="PicMip"/>); null for a map with none.</summary>
    private MapTexture? _detailTexture;

    /// <summary>Puts the grass's texture up, and has every view build its grass anew.</summary>
    private void UploadDetailSheet()
    {
        _detailSheet.Dispose();
        _detailSheet = default;

        // Both halves: either could draw next.
        foreach (ViewHalf half in _views.Both)
        {
            half.ClearDetail();
        }

        _views.ForgetDetailUpload();

        // The other views' buffers forget too, and their sheets go with the old one (Fable review of 160074f9).
        _reflectionDetail.Forget();
        _skyDetail.Forget();

        foreach ((DetailSpriteSlot view, DetailSpriteSlot reflection) in _monitorDetail)
        {
            view.Forget();
            reflection.Forget();
        }

        if (_detailTexture is not { } sheet)
        {
            _detailSprites?.SetSheet(default);
            return;
        }

        _detailSprites ??= DetailSpriteRenderer.Create(_device);

        _detailSheet = WorldRenderer.UploadTexture(_device, _context, sheet);

        _detailSprites.SetSheet(_detailSheet);
    }

    /// <summary>Hands this frame's particle quads and their material to the device (B373).</summary>
    /// <param name="batches">
    /// One per material with quads this frame, each six corners per particle and already
    /// camera-facing — see <c>ParticleSprites</c>. A rocket runs three systems on three materials.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="batches"/> is null.</exception>
    /// <remarks>
    /// **A SECOND `DetailSpriteRenderer` rather than sharing the grass one**, because the two carry
    /// different materials and a shared instance would have each frame overwrite the other's sheet.
    /// Reusing the TYPE is the point — one sprite pipeline, two instances — since two pipelines that
    /// must agree about blending is the defect this project has already met.
    ///
    /// **The corners are built on the CPU** by `ParticleSprites`, which is what lets the existing
    /// pass take them unchanged: it wants explicit positions with a tint and an alpha, and a
    /// billboarded particle is exactly that.
    ///
    /// **An empty list clears the pass rather than leaving the last frame's**, which is the
    /// stale-pairing fault `SetDetailProps` documents for the grass: a rocket that has exploded must
    /// take its trail with it.
    ///
    /// **Textures are cached by their `MapTexture`, not re-uploaded per frame.** A material keeps
    /// its texture for the map's lifetime, and re-creating three of them sixty times a second is
    /// pure cost — the limit this method used to carry ("one material at a time") is now the number
    /// of distinct materials on screen.
    /// </remarks>
    public void SetParticles(IReadOnlyList<ParticleBatch> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);
        Lock();

        _particleBatches.Clear();
        FillPlaced(batches, _mainPlaced, _particleBatches);
    }

    /// <summary>
    /// One view's particle effects, each a translucent renderable with its batches (B734); the first <see cref="Used"/> of
    /// <see cref="Items"/> are this frame's.
    /// </summary>
    private sealed class PlacedEffects
    {
        public List<(TranslucentPlacement Placement, List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend,
            SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump,
            bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> Batches)> Items { get; } = [];

        public int Used { get; set; }

        /// <summary>The view's depth-ignoring renderables, drawn after its walk in the walk's order (B734); the first <see cref="IgnoringDepthUsed"/>.</summary>
        public List<(TranslucentPlacement Placement, List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend,
            SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump,
            bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> Batches)> IgnoringDepth { get; } = [];

        public int IgnoringDepthUsed { get; set; }

        /// <summary>The view's opaque renderables and rope cache, drawn after its opaque models (B734).</summary>
        public List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth,
            IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace,
            float Overbright, SpriteAdds Adds, bool ToneMapped)> Opaque { get; } = [];

        /// <summary>The main view's view-model effects, drawn after its viewmodels (B734); no other view draws them.</summary>
        public List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth,
            IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace,
            float Overbright, SpriteAdds Adds, bool ToneMapped)> ViewModel { get; } = [];

        /// <summary>The view's simple-singleton particles, drawn at the start of its translucent pass (B734).</summary>
        public List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth,
            IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace,
            float Overbright, SpriteAdds Adds, bool ToneMapped)> Singletons { get; } = [];

        /// <summary>Forgets the frame's, keeping the lists.</summary>
        public void Reset()
        {
            Used = 0;
            IgnoringDepthUsed = 0;
            Opaque.Clear();
            ViewModel.Clear();
            Singletons.Clear();
        }
    }

    /// <summary>
    /// Splits a view's batches by the pass that draws them (B734): an opaque one into <paramref name="placed"/>'s opaque list;
    /// a placed translucent one into its walk, a placed depth-ignoring one into its no-Z pass, each renderable an entry; the
    /// rest, drawn after the view, into <paramref name="unplaced"/>. A renderable's batches arrive together, so a change of
    /// renderable starts the next entry.
    /// </summary>
    private void FillPlaced(
        IReadOnlyList<ParticleBatch> batches,
        PlacedEffects placed,
        List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> unplaced)
    {
        placed.Reset();
        int last = -1;
        int lastIgnoring = -1;

        foreach (ParticleBatch batch in batches)
        {
            if (batch.Pass == ParticlePass.Opaque)
            {
                AddDrawable(batch, placed.Opaque);
                continue;
            }

            if (batch.Pass == ParticlePass.ViewModel)
            {
                AddDrawable(batch, placed.ViewModel);
                continue;
            }

            if (batch.Pass == ParticlePass.Singletons)
            {
                AddDrawable(batch, placed.Singletons);
                continue;
            }

            if (batch.Placement is not { } placement)
            {
                AddDrawable(batch, unplaced);
                continue;
            }

            if (batch.Pass == ParticlePass.IgnoresDepth)
            {
                placed.IgnoringDepthUsed = AddPlaced(placed.IgnoringDepth, placed.IgnoringDepthUsed, ref lastIgnoring, placement, batch);
                continue;
            }

            placed.Used = AddPlaced(placed.Items, placed.Used, ref last, placement, batch);
        }
    }

    /// <summary>A placed batch into its renderable's entry, starting the next entry on a change of renderable.</summary>
    /// <returns>The entries used after it.</returns>
    private int AddPlaced(
        List<(TranslucentPlacement Placement, List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend,
            SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump,
            bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> Batches)> items,
        int used,
        ref int last,
        TranslucentPlacement placement,
        ParticleBatch batch)
    {
        if (placement.Renderable != last || used == 0)
        {
            if (items.Count == used)
            {
                items.Add((placement, []));
            }

            items[used] = (placement, items[used].Batches);
            items[used].Batches.Clear();
            used++;
            last = placement.Renderable;
        }

        AddDrawable(batch, items[used - 1].Batches);

        return used;
    }

    /// <summary>
    /// A view's opaque renderables drawn as sprites — a <c>kRenderNormal</c> sprite, the rope cache — after its opaque models,
    /// as <c>DrawOpaqueRenderables</c> ends (`viewrender.cpp:4267-4271`, B734).
    /// </summary>
    private void DrawOpaqueParticles(
        PlacedEffects? effects,
        float[]? matrix,
        WaterFrameTarget? frame,
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? refract)
    {
        if (effects is not { Opaque.Count: > 0 } || matrix is null)
        {
            return;
        }

        DrawParticleBatches(effects.Opaque, matrix, frame, refract);
        WorldRenderer.ResetBlend(_context);
        _context.OMSetDepthStencilState(_depthOn, 0);
    }

    /// <summary>
    /// A view's <c>DrawNoZBufferTranslucentRenderables</c> (`viewrender.cpp:4427-4458`, B734): its depth-ignoring renderables,
    /// sorted as its walk is and drawn from the list's end, after the walk.
    /// </summary>
    private void DrawIgnoringDepth(
        PlacedEffects? effects,
        (float X, float Y, float Z) eye,
        (float X, float Y, float Z) forward,
        int leaves,
        float[]? matrix,
        WaterFrameTarget? frame,
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? refract)
    {
        if (effects is not { IgnoringDepthUsed: > 0 } || matrix is null)
        {
            return;
        }

        _ignoringDepthSort.Clear();

        for (int at = 0; at < effects.IgnoringDepthUsed; at++)
        {
            TranslucentPlacement placed = effects.IgnoringDepth[at].Placement;

            _ignoringDepthSort.Add((
                leaves == 0 ? 0 : Math.Clamp(placed.Place, 0, leaves - 1), TranslucentOrder.Along(placed.Centre, eye, forward), at));
        }

        TranslucentOrder.BackToFront(_ignoringDepthSort, _ignoringDepthOrder);

        foreach (int at in _ignoringDepthOrder)
        {
            DrawParticleBatches(effects.IgnoringDepth[at].Batches, matrix, frame, refract, oneEffect: true);
        }

        WorldRenderer.ResetBlend(_context);
    }

    private readonly List<(int Leaf, float Along, int Entry)> _ignoringDepthSort = [];
    private readonly List<int> _ignoringDepthOrder = [];

    /// <inheritdoc/>
    public void SetWaterParticles(IReadOnlyList<IReadOnlyList<ParticleBatch>> views)
    {
        ArgumentNullException.ThrowIfNull(views);
        Lock();

        while (_waterParticleBatches.Count < views.Count)
        {
            _waterParticleBatches.Add([]);
        }

        while (_waterPlaced.Count < _waterParticleBatches.Count)
        {
            _waterPlaced.Add(new PlacedEffects());
        }

        for (int at = 0; at < _waterParticleBatches.Count; at++)
        {
            _waterParticleBatches[at].Clear();
            _waterPlaced[at].Reset();

            if (at < views.Count)
            {
                FillPlaced(views[at], _waterPlaced[at], _waterParticleBatches[at]);
            }
        }
    }

    /// <summary>Each water view's effects in its own translucent walk (B734), as <see cref="_waterParticleBatches"/> holds the rest.</summary>
    private readonly List<PlacedEffects> _waterPlaced = [];

    /// <summary>The 3D sky's effects in its translucent walk (B734).</summary>
    private readonly PlacedEffects _skyPlaced = new();

    /// <summary>Each collated monitor view's effects in its translucent walk (B734).</summary>
    private readonly List<PlacedEffects> _monitorPlaced = [];

    /// <summary>Each water view's particle batches, as <see cref="_particleBatches"/> is the main view's (B711).</summary>
    private readonly List<List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth,
        IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace,
        float Overbright, SpriteAdds Adds, bool ToneMapped)>> _waterParticleBatches = [];

    /// <inheritdoc/>
    public void SetPlayerSprites(IReadOnlyList<ParticleBatch> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);
        Lock();

        _playerSpriteBatches.Clear();
        Drawable(batches, _playerSpriteBatches);
    }

    /// <summary>The main view's player sprites (<see cref="SetPlayerSprites"/>), as <see cref="_particleBatches"/> are its particles.</summary>
    private readonly List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth,
        IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace,
        float Overbright, SpriteAdds Adds, bool ToneMapped)> _playerSpriteBatches = [];

    /// <inheritdoc/>
    public void SetSkyParticles(IReadOnlyList<ParticleBatch> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);
        Lock();

        _skyParticleBatches.Clear();
        FillPlaced(batches, _skyPlaced, _skyParticleBatches);
    }

    /// <inheritdoc/>
    public void SetMonitorParticles(IReadOnlyList<IReadOnlyList<ParticleBatch>> batches)
    {
        ArgumentNullException.ThrowIfNull(batches);
        Lock();

        while (_monitorParticleBatches.Count > batches.Count)
        {
            _monitorParticleBatches.RemoveAt(_monitorParticleBatches.Count - 1);
        }

        // A monitor the scene sent nothing for this frame draws no effect of an earlier one (Fable review).
        for (int at = batches.Count; at < _monitorPlaced.Count; at++)
        {
            _monitorPlaced[at].Reset();
        }

        for (int at = 0; at < batches.Count; at++)
        {
            if (_monitorParticleBatches.Count == at)
            {
                _monitorParticleBatches.Add([]);
            }

            if (_monitorPlaced.Count == at)
            {
                _monitorPlaced.Add(new PlacedEffects());
            }

            _monitorParticleBatches[at].Clear();
            FillPlaced(batches[at], _monitorPlaced[at], _monitorParticleBatches[at]);
        }
    }

    /// <summary>Each collated monitor view's particle batches, in the scene's order, drawn in its monitor pass (B711, B715).</summary>
    private readonly List<List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth,
        IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace,
        float Overbright, SpriteAdds Adds, bool ToneMapped)>> _monitorParticleBatches = [];

    /// <summary>The 3D skybox view's particle batches, drawn in the sky pass (B711).</summary>
    private readonly List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth,
        IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace,
        float Overbright, SpriteAdds Adds, bool ToneMapped)> _skyParticleBatches = [];

    /// <summary>This frame's render-to-texture shadows, drawn by the next frame draw (B702).</summary>
    private Scene.ProjectedShadows.ShadowFrame _shadows = Scene.ProjectedShadows.ShadowFrame.None;

    /// <summary>The frame's instances by entity, for the shadow hierarchies; reused.</summary>
    private readonly Dictionary<int, List<ModelInstance>> _shadowInstances = [];

    /// <summary>The entities whose cell instances came from the shadow's own pose this frame; reused.</summary>
    private readonly HashSet<int> _shadowPosed = [];

    /// <summary>The frame's world views for the shadows, rebuilt on each ask; the game thread's alone.</summary>
    private readonly List<Scene.ProjectedShadows.ShadowWorldView> _shadowViews = [];

    /// <inheritdoc/>
    /// <remarks>
    /// The game thread's half, which this frame's <c>SetCamera</c> just culled, in `RenderView`'s order: `DrawMonitors`
    /// (`viewrender.cpp:2074-2081`), then the 3D sky (`CSkyboxView`, `:4869-4957`), the water views and the main view
    /// (`DrawWorldAndEntities`). Null surfaces and leaves for a view that walked nothing, which draws every face.
    /// </remarks>
    public IReadOnlyList<Scene.ProjectedShadows.ShadowWorldView> ShadowViews
    {
        get
        {
            ViewHalf half = Half;

            _shadowViews.Clear();

            if (half.ScreenView is not { } screen)
            {
                return _shadowViews;
            }

            // **Every monitor, in `DrawMonitors`' order** (B715): each camera's whole view, its water views then its world view.
            for (int at = 0; DrawsMonitor && at < half.MonitorCount; at++)
            {
                MonitorHalf own = half.Monitors[at];

                if (own.View is not { } monitor)
                {
                    continue;
                }

                (IReadOnlyList<int>? surfaces, IReadOnlyList<ReachedDisplacement>? displacements, Func<int, bool>? leaves) = own.Cull.Drawn;
                Core.Scene.ScreenFadeView monitorScreen = monitor.ScreenView(WorldRenderer.CameraTargetSize);

                // **Its own water views first** (B711): its `DrawWorldAndEntities` draws them ahead of its world view, each
                // enumerating by its own pruned leaves; the reflection cuts decals on its own walk's surfaces, the rest draw
                // the monitor's list. Through the monitor's frustum and screen, as the main view's water views take the main
                // view's (`PlanWater`).
                if (own.Water.WaterDraw is not null)
                {
                    foreach ((bool reflection, Func<int, bool>? waterLeaves) in own.Water.WaterShadowViews)
                    {
                        (IReadOnlyList<int>? waterSurfaces, IReadOnlyList<ReachedDisplacement>? waterDisplacements, _) = reflection
                            ? own.Water.ReflectionCull.Drawn
                            : (surfaces, displacements, null);

                        _shadowViews.Add(new(
                            reflection
                                ? Scene.ProjectedShadows.ShadowViewKind.MonitorReflection
                                : Scene.ProjectedShadows.ShadowViewKind.Water,
                            monitor.Frustum(), monitorScreen, waterLeaves, waterSurfaces, waterDisplacements, at));
                    }
                }

                // Its own view enumerates by its pruned list, as the main view's does (`DrawSetup`'s `PruneWorldListInfo`,
                // `viewrender.cpp:5429`, before `ComputeShadowTextures`, `:5494`; Fable review).
                Func<int, bool>? ownLeaves = own.Cull.Culling?.PrunedLeaves(walked: true, own.Water.SimpleViewDraws) ?? leaves;

                _shadowViews.Add(new(
                    Scene.ProjectedShadows.ShadowViewKind.Monitor, monitor.Frustum(), monitorScreen, ownLeaves, surfaces, displacements, at));
            }

            WorldCulling? culling = half.VisibleBatches is not null ? half.Culling : null;

            if (half.SkyCamera is not null && half.SkyScreen is { } skyScreen && half.Culling is { } sky)
            {
                _shadowViews.Add(new(
                    Scene.ProjectedShadows.ShadowViewKind.Sky, half.SkyFrustum, skyScreen, sky.SkyLeafTest, sky.SkySurfaces, sky.SkyDisplacements));
            }

            // The water views: the main view's frustum and screen (`PlanWater` says why), their own pruned leaves, and the
            // reflection's own surfaces; the rest draw the main view's list, so its surfaces (B711).
            if (half.Water.WaterDraw is not null)
            {
                foreach ((bool reflection, Func<int, bool>? leaves) in half.Water.WaterShadowViews)
                {
                    (IReadOnlyList<int>? surfaces, IReadOnlyList<ReachedDisplacement>? displacements, _) = reflection
                        ? half.Water.ReflectionCull.Drawn
                        : (culling?.Surfaces, culling?.Displacements, null);

                    _shadowViews.Add(new(
                        reflection ? Scene.ProjectedShadows.ShadowViewKind.Reflection : Scene.ProjectedShadows.ShadowViewKind.Water,
                        half.Frustum, screen, leaves, surfaces, displacements));
                }
            }

            _shadowViews.Add(new(
                Scene.ProjectedShadows.ShadowViewKind.Main, half.Frustum, screen, half.Water.MainShadowLeaves, culling?.Surfaces, culling?.Displacements));

            return _shadowViews;
        }
    }

    /// <inheritdoc/>
    public void SetShadows(Scene.ProjectedShadows.ShadowFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        Lock();

        _shadows = frame;
        ShadowsTaken = false;
    }

    /// <inheritdoc/>
    /// <remarks>Set by <see cref="HandOff"/>, on the game thread, on every draw path; that draw takes <see cref="_shadows"/>.</remarks>
    public bool ShadowsTaken { get; private set; } = true;

    /// <summary>
    /// The shadow atlas, before anything of the frame — `ComputeShadowTextures`, which each world view runs before
    /// `DrawWorld` (`viewrender.cpp:5487-5568`) and the first view to see a shadow draws: here once, ahead of the monitors.
    /// Each shadow's cell gets its caster and the caster's move children (`DrawShadowHierarchy`).
    /// </summary>
    /// <param name="models">The frame's posed instances.</param>
    /// <param name="viewport">The frame's viewport, restored after.</param>
    private void DrawShadowTextures(IReadOnlyList<ModelInstance> models, Viewport viewport)
    {
        if (_world is null)
        {
            return;
        }

        Scene.ProjectedShadows.ShadowFrame shadows = _shadows;

        _world.SetShadowBlob(_device, _context, shadows.Blob);
        _world.UploadShadowDecals(_device, _context, shadows);

        if (shadows.Casters.Count == 0)
        {
            return;
        }

        // **A caster no view drew is drawn from its shadow's own pose** (B723): `DrawShadowHierarchy` draws it whether or
        // not a view did (`clientshadowmgr.cpp:3774`).
        GatherInstances(models, shadows.CasterInstances);

        _world.BeginShadowTextures(_context, shadows.Colour);

        foreach (Scene.ProjectedShadows.CastShadow shadow in shadows.Casters)
        {
            // Only a new or dirty cell is drawn; a blob, a clean cell and a shadow the view did not enumerate draw nothing.
            if (!shadow.Redraw)
            {
                continue;
            }

            _world.SetShadowCell(_context, shadow);

            foreach (int entity in shadow.Hierarchy)
            {
                if (!_shadowInstances.TryGetValue(entity, out List<ModelInstance>? instances))
                {
                    continue;
                }

                foreach (ModelInstance instance in instances)
                {
                    if (instance.Bones is { Count: > 0 } bones)
                    {
                        _world.SetBones(_context, bones);
                    }

                    _world.DrawShadowModel(_context, instance);
                }
            }
        }

        _world.EndShadowTextures(_context);
        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_backBufferView, _depthView);
        _context.OMSetDepthStencilState(_depthOn, 0);
    }

    private GlowFrame _glows = GlowFrame.None;

    /// <inheritdoc/>
    public void SetGlows(GlowFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);

        // Nothing to wait for where there was none and is none.
        if (ReferenceEquals(frame, _glows))
        {
            return;
        }

        Lock();
        _glows = frame;
    }

    /// <summary>`RenderGlowEffects`, after the view and before the viewmodels (`viewrender.cpp:2157`, clientmode_tf.cpp:1628; B1228).</summary>
    /// <param name="models">The frame's posed instances.</param>
    /// <param name="camera">The view's matrix.</param>
    /// <param name="viewport">The frame's viewport, restored after.</param>
    private void DrawGlows(IReadOnlyList<ModelInstance> models, float[] camera, Viewport viewport)
    {
        GlowFrame glows = _glows;

        if (_world is null || glows.Draws.Count == 0)
        {
            return;
        }

        GatherInstances(models, glows.Instances);
        _world.DrawGlows(_context, glows.Draws, _shadowInstances, camera, _gammaView, _width, _height);
        _context.RSSetViewports(1, in viewport);
        _context.OMSetRenderTarget(_backBufferView, _depthView);
        _context.OMSetDepthStencilState(_depthOn, 0);
    }

    /// <summary>
    /// Each entity's posed instances into <see cref="_shadowInstances"/>: the frame's own, or those posed apart for one no view drew.
    /// </summary>
    private void GatherInstances(IReadOnlyList<ModelInstance> models, IReadOnlyList<ModelInstance> apart)
    {
        foreach (List<ModelInstance> list in _shadowInstances.Values)
        {
            list.Clear();
        }

        foreach (ModelInstance instance in models)
        {
            if (instance.EntityIndex < 0)
            {
                continue;
            }

            if (!_shadowInstances.TryGetValue(instance.EntityIndex, out List<ModelInstance>? list))
            {
                list = [];
                _shadowInstances[instance.EntityIndex] = list;
            }

            list.Add(instance);
        }

        // An entity the frame drew keeps the frame's instances.
        foreach (ModelInstance instance in apart)
        {
            if (instance.EntityIndex < 0)
            {
                continue;
            }

            if (!_shadowInstances.TryGetValue(instance.EntityIndex, out List<ModelInstance>? list))
            {
                list = [];
                _shadowInstances[instance.EntityIndex] = list;
            }
            else if (list.Count > 0 && !_shadowPosed.Contains(instance.EntityIndex))
            {
                continue;
            }

            _shadowPosed.Add(instance.EntityIndex);
            list.Add(instance);
        }

        _shadowPosed.Clear();
    }

    /// <summary>Each batch with corners and a sheet, its sheet uploaded once, into <paramref name="into"/>.</summary>
    private void Drawable(
        IReadOnlyList<ParticleBatch> batches,
        List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> into)
    {
        foreach (ParticleBatch batch in batches)
        {
            AddDrawable(batch, into);
        }
    }

    /// <summary>Adds a batch list's blends, depth states and corners to a frame hash.</summary>
    private static void HashParticles(
        ref StableHash into,
        List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> batches)
    {
        foreach ((ComPtr<ID3D11ShaderResourceView> _, SpriteBlend blend, SpriteDepth depth, IReadOnlyList<DetailSpriteVertex> corners, RefractMaterial? _, MapTexture? _, bool _, float _, SpriteAdds _, bool _) in batches)
        {
            into.Value((int)blend);
            into.Value((int)depth);

            foreach (DetailSpriteVertex corner in corners)
            {
                into.Value(corner);
            }
        }
    }

    /// <summary>Adds the first <paramref name="used"/> placed renderables to a frame hash, each with where it draws.</summary>
    private static void HashPlaced(
        ref StableHash into,
        List<(TranslucentPlacement Placement, List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend,
            SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump,
            bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> Batches)> items,
        int used)
    {
        for (int at = 0; at < used; at++)
        {
            TranslucentPlacement placed = items[at].Placement;

            into.Value(placed.Place);
            into.Value(placed.Centre.X);
            into.Value(placed.Centre.Y);
            into.Value(placed.Centre.Z);
            HashParticles(ref into, items[at].Batches);
        }
    }

    /// <summary>One batch made drawable, its sheet uploaded once; an empty or sheetless one is dropped.</summary>
    private void AddDrawable(
        ParticleBatch batch,
        List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> into)
    {
        if (batch.Corners.Count == 0 || batch.Material.Sheet is not { } sheet)
        {
            return;
        }

        bool gamma = batch.Material.GammaSpace;

        into.Add((Sheet(gamma ? _storedSheets : _particleSheets, sheet, srgb: !gamma), batch.Material.Blend, batch.Material.Depth, batch.Corners, batch.Material.Refract, batch.Material.CableBump, gamma, batch.Material.Overbright, batch.Material.ShaderAdds, batch.Material.ScalesByToneMap));
    }

    /// <summary>A particle texture on the device, uploaded the first time it is asked for.</summary>
    /// <param name="sheets">The textures read the same way.</param>
    /// <param name="texture">The texture.</param>
    /// <param name="srgb">Whether it is read through the sRGB curve.</param>
    /// <returns>The view, which <paramref name="sheets"/> keeps for the map's lifetime.</returns>
    /// <remarks>
    /// **Uploaded once, not per frame**: re-creating a texture sixty times a
    /// second for an effect that keeps the same material all its life is pure cost. The key
    /// is the image's levels, which every material of a load naming one file shares (B968).
    /// </remarks>
    private ComPtr<ID3D11ShaderResourceView> Sheet(
        Dictionary<IReadOnlyList<ReadOnlyMemory<byte>>, ComPtr<ID3D11ShaderResourceView>> sheets, MapTexture texture, bool srgb)
    {
        if (!sheets.TryGetValue(texture.Image.Levels, out ComPtr<ID3D11ShaderResourceView> view))
        {
            view = WorldRenderer.UploadTexture(_device, _context, texture, srgb);
            sheets[texture.Image.Levels] = view;
        }

        return view;
    }

    /// <summary>Lets go of the last map's particle textures, which nothing did until B968: each map's stayed for the process.</summary>
    private void ReleaseSheets()
    {
        // The last frame's batches name these views, and the next frame hands its own.
        _particleBatches.Clear();
        _playerSpriteBatches.Clear();
        _skyParticleBatches.Clear();
        _waterParticleBatches.ForEach(static batches => batches.Clear());
        _monitorParticleBatches.ForEach(static batches => batches.Clear());
        _mainPlaced.Reset();
        _skyPlaced.Reset();
        _waterPlaced.ForEach(static placed => placed.Reset());
        _monitorPlaced.ForEach(static placed => placed.Reset());

        foreach (Dictionary<IReadOnlyList<ReadOnlyMemory<byte>>, ComPtr<ID3D11ShaderResourceView>> sheets in new[] { _particleSheets, _storedSheets, _refractNormals })
        {
            foreach (ComPtr<ID3D11ShaderResourceView> view in sheets.Values)
            {
                view.Dispose();
            }

            sheets.Clear();
        }
    }

    /// <summary>Draws each material's particles, one pass per material.</summary>
    /// <param name="viewProjection">The camera, row major, sixteen floats.</param>
    /// <remarks>
    /// **A draw per material is the minimum, not an optimisation.** An additive glow and translucent
    /// smoke cannot share a call because the blend state differs, and a rocket runs three systems on
    /// three materials.
    ///
    /// **One renderer reused across them**, because the corners are re-uploaded per batch anyway and
    /// a renderer per material would mean a shader and a layout per material for no gain.
    /// </remarks>
    private void DrawParticleBatches(float[] viewProjection) =>
        DrawParticleBatches(_particleBatches, viewProjection, new WaterFrameTarget(_backBufferView, _depthView, _width, _height));

    /// <summary>Draws the given batches under one camera — the world's, or a model panel's.</summary>
    /// <param name="batches">The batches.</param>
    /// <param name="viewProjection">The camera.</param>
    /// <param name="frame">The frame a <c>Refract</c> batch copies and warps; null where there is none, which skips it.</param>
    /// <param name="fogView">
    /// The fog and eye the batches are drawn under, where the view is not the main one — the sky's, a monitor's,
    /// whose <c>DrawOneMonitor</c> sets the camera's own fog and origin (`viewrender.cpp:3185-3214`); null for the main view's.
    /// </param>
    /// <param name="oneEffect">Whether the batches are one effect's, or the view models', which copy the frame once, before any of them.</param>
    private void DrawParticleBatches(
        List<(ComPtr<ID3D11ShaderResourceView> Sheet, SpriteBlend Blend, SpriteDepth Depth, IReadOnlyList<DetailSpriteVertex> Corners, RefractMaterial? Refract, MapTexture? CableBump, bool GammaSpace, float Overbright, SpriteAdds Adds, bool ToneMapped)> batches,
        float[] viewProjection,
        WaterFrameTarget? frame = null,
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? fogView = null,
        bool oneEffect = false)
    {
        if (batches.Count == 0)
        {
            return;
        }

        (Tf2DemoSalvage.Core.Scene.SceneFog? fog, System.Numerics.Vector3 eye) = FogOf(fogView);

        _particleSprites ??= DetailSpriteRenderer.Create(_device);
        _particleSprites.SetSceneDepth(_sceneBehind);
        _particleSprites.SetFog(fog, eye, _world?.LinearLightScale ?? 1f);

        // UpdateRefractTexture() once before a renderable that refracts (`viewrender.cpp:4609-4635`): what an effect's haze shows has nothing of
        // the effect itself (B1402). A list of several copies before each batch of theirs.
        // Not a conditional: its null would be a pointer to nothing, and never absent (B754).
        ComPtr<ID3D11ShaderResourceView>? copied = null;

        if (oneEffect && frame is { } whole && _world is not null && batches.Exists(static one => one.Refract is not null))
        {
            copied = _world.UpdateRefractTexture(_context, whole);
        }

        foreach ((ComPtr<ID3D11ShaderResourceView> sheet,
                  SpriteBlend blend,
                  SpriteDepth depth,
                  IReadOnlyList<DetailSpriteVertex> corners,
                  RefractMaterial? refract,
                  MapTexture? cableBump,
                  bool gammaSpace,
                  float overbright,
                  SpriteAdds adds,
                  bool toneMapped) in batches)
        {
            // A `Cable` material's normal map, raw like the refract one (B478); none for everything else.
            ComPtr<ID3D11ShaderResourceView> bump = default;

            if (cableBump is { } bumpMap)
            {
                bump = Sheet(_refractNormals, bumpMap, srgb: false);
            }

            _particleSprites.SetCableBump(bump);

            if (refract is not null)
            {
                if (frame is not { } target || _world is null)
                {
                    continue;
                }

                ComPtr<ID3D11ShaderResourceView> normal = Sheet(_refractNormals, refract.NormalMap, srgb: false);
                ComPtr<ID3D11ShaderResourceView> tint =
                    refract.RefractTintTexture is { } tinted ? Sheet(_particleSheets, tinted, srgb: true) : default;

                _particleSprites.SetRefract(
                    refract, normal, copied ?? _world.UpdateRefractTexture(_context, target), tint, fog,
                    eye,
                    _world.LinearLightScale);
            }
            else
            {
                _particleSprites.SetRefract(null);
            }

            _particleSprites.SetSheet(sheet);
            _particleSprites.SetBlend(blend, adds, overbright);
            _particleSprites.SetDepth(depth);
            _particleSprites.Upload(_device, _context, corners);

            // **The Sprite shader's gamma path** (B521): the stored texel, times GAMMA_LIGHT_SCALE, blended onto the
            // frame's STORED values — the back buffer through its view without the curve, the one the bloom adds
            // through. **A model panel's sprites too**: `CPotteryWheelPanel::Paint` draws its models and
            // `CBaseModelPanel::PostPaint3D` its particles through the same materials on the same frame buffer
            // (potterywheelpanel.cpp:842-905, basemodel_panel.cpp:904-912; `render_texture` 0), so the shader's path is
            // the material's there as here. They kept the linear target until 2026-10-11, with the texture already
            // uploaded raw for this path — read as linear light, which is neither. While the HUD paints, the tone-map
            // scale is 1 under integer HDR (viewrender.cpp:2211-2216, `ToneMapScaleAfterPostProcessing`), for these as
            // for the panel's models.
            if (gammaSpace)
            {
                _particleSprites.SetColourScale(SpriteLightScale.For(gammaSpace: !adds.Sphere, _world?.LinearLightScale ?? 1f, overbright));
                DrawThroughGammaTwin(viewProjection);
                _particleSprites.SetColourScale(1f);
            }
            else
            {
                // **SpriteCard's `$overbrightfactor`** (B523): `blended_rgb.rgb *= fOverbrightFactor` before the vertex
                // colour (spritecard_ps2x.fxc:143-144), which is the vertex colour times it. One for everything else —
                // the Sprite shader above has no such parameter. **Times the tone-map scale where the material's shader
                // ends in TONEMAP_SCALE_LINEAR** (B378): `ParticleMaterial.ScalesByToneMap` carries each shader's citation.
                _particleSprites.SetColourScale(
                    SpriteLightScale.For(gammaSpace: false, toneMapped ? _world?.LinearLightScale ?? 1f : 1f, overbright));
                _particleSprites.Draw(_device, _context, viewProjection);
                _particleSprites.SetColourScale(1f);
            }
        }
    }

    private DetailSpriteRenderer? _particleSprites;

    private readonly SceneDepthCopy _sceneDepth = new();

    /// <summary>What the main view's particles fade against (B1081); none before its opaques are drawn, and in every other view.</summary>
    private ComPtr<ID3D11ShaderResourceView> _sceneBehind;

    /// <summary>Takes the depth as the opaques left it, where the main view has a card to fade.</summary>
    /// <param name="viewmodel">Whether the view model is drawn, and so its effects.</param>
    private void TakeSceneDepth(bool viewmodel)
    {
        bool particles = _mainPlaced.Used > 0 || _mainPlaced.Singletons.Count > 0 || _mainPlaced.IgnoringDepthUsed > 0 ||
            (viewmodel && _mainPlaced.ViewModel.Count > 0) || _particleBatches.Count > 0 || _playerSpriteBatches.Count > 0;

        _sceneBehind = particles ? _sceneDepth.Take(_device, _context, _backBufferView) : default;
    }

    /// <summary>
    /// Draws the sprite renderer's batch through the non-sRGB twin of whatever target the pass has bound, with its depth, and
    /// puts the pass's own views back (B711).
    /// </summary>
    /// <remarks>
    /// **The bound target's twin, not the back buffer's.** A water view, the sky and the monitor each draw their sprites into
    /// their own target; binding the main frame's twin here drew a monitor's or a reflection's gamma sprites onto the main
    /// back buffer, under that view's viewport and against the main depth (Fable review). A target with no twin falls back
    /// to the main frame's, as before.
    /// </remarks>
    private void DrawThroughGammaTwin(float[] viewProjection)
    {
        ComPtr<ID3D11RenderTargetView> target = default;
        ComPtr<ID3D11DepthStencilView> depth = default;

        _context.OMGetRenderTargets(1u, ref target, ref depth);

        ComPtr<ID3D11RenderTargetView> twin = _world?.GammaTwinOf(target) ?? default;

        if (twin.Handle is not null)
        {
            _context.OMSetRenderTarget(twin, depth);
        }
        else
        {
            _context.OMSetRenderTarget(_gammaView, _depthView);
        }

        _particleSprites!.Draw(_device, _context, viewProjection);

        if (target.Handle is not null)
        {
            _context.OMSetRenderTarget(target, depth);
        }
        else
        {
            _context.OMSetRenderTarget(_backBufferView, _depthView);
        }

        target.Dispose();
        depth.Dispose();
    }

    /// <summary>One uploaded texture per particle material, kept for the map's lifetime.</summary>
    private readonly Dictionary<IReadOnlyList<ReadOnlyMemory<byte>>, ComPtr<ID3D11ShaderResourceView>> _particleSheets = [];

    /// <summary>One model panel's batches, reused.</summary>
    private readonly List<(
        ComPtr<ID3D11ShaderResourceView> Sheet,
        SpriteBlend Blend,
        SpriteDepth Depth,
        IReadOnlyList<DetailSpriteVertex> Corners,
        RefractMaterial? Refract,
        MapTexture? CableBump,
        bool GammaSpace,
        float Overbright,
        SpriteAdds Adds,
        bool ToneMapped)> _panelParticles = [];

    /// <summary>This frame's batches, reused so a frame costs no allocation.</summary>
    private readonly List<(
        ComPtr<ID3D11ShaderResourceView> Sheet,
        SpriteBlend Blend,
        SpriteDepth Depth,
        IReadOnlyList<DetailSpriteVertex> Corners,
        RefractMaterial? Refract,
        MapTexture? CableBump,
        bool GammaSpace,
        float Overbright,
        SpriteAdds Adds,
        bool ToneMapped)> _particleBatches = [];

    /// <summary>
    /// A gamma-space material's texture, uploaded WITHOUT the sRGB curve — <c>EnableSRGBRead( false )</c> (B521) — and
    /// kept for the map's lifetime beside <see cref="_particleSheets"/>.
    /// </summary>
    private readonly Dictionary<IReadOnlyList<ReadOnlyMemory<byte>>, ComPtr<ID3D11ShaderResourceView>> _storedSheets = [];

    /// <summary>
    /// Each refract material's normal map and each cable's, uploaded raw — a bump map is a direction, not a colour
    /// (B476, B478).
    /// </summary>
    private readonly Dictionary<IReadOnlyList<ReadOnlyMemory<byte>>, ComPtr<ID3D11ShaderResourceView>> _refractNormals = [];

    private DetailSpriteRenderer? _detailSprites;

    /// <summary>The detail sprite buffers of the views that build their own (B711): the main view's reflection, the 3D sky's,
    /// and each monitor's view and reflection by its place in the walk (B715).</summary>
    private readonly DetailSpriteSlot _reflectionDetail = new();
    private readonly List<(DetailSpriteSlot View, DetailSpriteSlot Reflection)> _monitorDetail = [];
    private readonly DetailSpriteSlot _skyDetail = new();

    /// <summary>The detail sprite buffers of the monitor at a place in the walk, made when first asked; draw thread only.</summary>
    private (DetailSpriteSlot View, DetailSpriteSlot Reflection) MonitorDetailSlots(int at)
    {
        while (_monitorDetail.Count <= at)
        {
            _monitorDetail.Add((new DetailSpriteSlot(), new DetailSpriteSlot()));
        }

        return _monitorDetail[at];
    }

    /// <summary><see cref="WaterPlan.Collate"/>'s monitors and counts, reused; game thread only.</summary>
    private readonly List<(WaterPlan Plan, bool Draws)> _collateMonitors = [];
    private readonly List<int> _collateCounts = [];

    /// <summary>The map's culling each monitor's cull twins (B715); null on a map without one.</summary>
    private WorldCulling? _monitorCulling;

    /// <summary>The overlay fragments and face spans each monitor's overlay queues are made from; null before a world.</summary>
    private (IReadOnlyList<OverlayFragment> Fragments, IReadOnlyList<WorldFaceSpan> Spans)? _overlaySource;

    /// <summary>
    /// The half's monitor at a place in the walk, made from the map's culling and world when the pool is short (B715); game
    /// thread only.
    /// </summary>
    private MonitorHalf MonitorAt(ViewHalf half, int at)
    {
        while (half.Monitors.Count <= at)
        {
            half.Monitors.Add(new MonitorHalf(
                _monitorCulling,
                _overlaySource is { } own ? new OverlayRenderLists(own.Fragments, own.Spans) : null,
                _overlaySource is { } reflected ? new OverlayRenderLists(reflected.Fragments, reflected.Spans) : null));
        }

        return half.Monitors[at];
    }

    /// <summary>The place in the walk of the monitor whose water plan <paramref name="plan"/> is, or -1.</summary>
    private static int MonitorPlaceOf(ViewHalf half, WaterPlan plan)
    {
        for (int at = 0; at < half.MonitorCount; at++)
        {
            if (ReferenceEquals(half.Monitors[at].Water, plan))
            {
                return at;
            }
        }

        return -1;
    }
    private ComPtr<ID3D11ShaderResourceView> _detailSheet;

    /// <summary>A device buffer for one view's detail sprites, with the build and half it holds (B711).</summary>
    private sealed class DetailSpriteSlot
    {
        public DetailSpriteRenderer? Buffer { get; set; }

        public (float X, float Y, float Z, float Distance, float Fade, float Factor, (float, float, float) Forward)? OnDevice { get; set; }

        public ViewHalf? Half { get; set; }

        /// <summary>Forgets what it holds, and its sheet with the old map's.</summary>
        public void Forget()
        {
            OnDevice = null;
            Half = null;
            Buffer?.SetSheet(default);
        }
    }

    /// <summary>Sends a view's detail sprites into its buffer when it holds another build or another half's.</summary>
    private void UploadDetail(
        DetailSpriteSlot slot,
        ViewHalf half,
        (float X, float Y, float Z, float Distance, float Fade, float Factor, (float, float, float) Forward)? builtFor,
        List<DetailSpriteVertex> corners)
    {
        if (_detailSprites is null || builtFor is not { } key || (slot.OnDevice == key && ReferenceEquals(slot.Half, half)))
        {
            return;
        }

        slot.Buffer ??= DetailSpriteRenderer.Create(_device);
        slot.Buffer.SetSheet(_detailSheet);
        slot.Buffer.Upload(_device, _context, corners);
        slot.OnDevice = key;
        slot.Half = half;
    }
    private IReadOnlyList<BspDetailProp> _detailProps = [];

    /// <summary>The detail props by leaf run, so a rebuild visits only the runs near the eye (B580).</summary>
    private DetailReach? _detailReach;
    private IReadOnlyList<BspDetailSprite> _detailRectangles = [];
    private (float FadeStart, float FadeEnd)? _detailController;

    /// <summary>The map's detail model dictionary — one path per entry (B363).</summary>
    private IReadOnlyList<string> _detailModelNames = [];

    /// <summary>Rebuilds the detail sprite quads for an eye that has moved.</summary>
    /// <remarks>
    /// **Gated on the EYE rather than on the frame**, which the engine cannot do and we can. Valve
    /// rebuilds its detail mesh every frame because it has no cheap way to know the view is
    /// unchanged; here the geometry is a pure function of the eye, so a still camera rebuilds
    /// nothing. That is the same trade `SetCamera`'s cull gate already makes — and it is why this
    /// project is faster than the engine while doing the same thing (D89).
    ///
    /// **The view direction enters it too** (B435): the fast lane drops a group of four sprites all behind the eye
    /// plane (`BuildOutSortedSprites`, `detailobjectsystem.cpp:2164`), so turning changes which are built.
    /// </remarks>
    private void RebuildDetailSprites(ViewHalf half, (float X, float Y, float Z) eye, (float X, float Y, float Z) forward)
    {
        // Built here; sent by the draw handed this half (`ReplayUploads`).
        BuildDetailSprites(half, eye, forward);
    }

    /// <summary>
    /// The reflection's own detail sprites, from its mirrored eye and forward (B711): every view with entities builds its
    /// detail lists from its own origin (`UpdateRenderablesOpacity`, `viewrender.cpp:3470-3491`), over the leaves its own walk
    /// reached. A refraction or intersection view shares the main view's camera, so it draws the main view's build.
    /// </summary>
    /// <remarks>The reflection's detail models are faded and turned from the same eye where they are collated (<see cref="DetailModels.ForView"/>).</remarks>
    /// <param name="plan">The camera's water plan, the main view's or the monitor's.</param>
    private void RebuildReflectionDetailSprites(WaterPlan plan)
    {
        if (_detailSprites is null || _detailProps.Count == 0 || plan.ReflectionDetailEye is not { } at)
        {
            plan.ReflectionDetailBuiltFor = null;
            return;
        }

        (float Distance, float Fade) live = LiveDetailFade;
        float factor = DetailFovFactor;
        (float X, float Y, float Z, float Distance, float Fade, float Factor, (float, float, float) Forward) key =
            (at.Eye.X, at.Eye.Y, at.Eye.Z, live.Distance, live.Fade, factor, at.Forward);

        if (plan.ReflectionDetailBuiltFor == key)
        {
            return;
        }

        plan.ReflectionDetailBuiltFor = key;
        plan.ReflectionDetailCorners.Clear();

        _ = DetailSprites.Build(
            _detailProps,
            _detailRectangles,
            at.Eye,
            DetailFade.For(live.Distance, live.Fade, factor),
            plan.ReflectionDetailCorners,
            plan.ReflectionDetailLeaves,
            at.Forward,
            reach: _detailReach,
            visibleLeaf: plan.ReflectionCull.Drawn.LeafDrawn);
    }

    /// <summary>
    /// A secondary view's own detail build around its own origin (B711): the monitor's around the point camera, the 3D sky's
    /// around the sky camera, each over the leaves its own walk reached. Forgotten while the view does not draw.
    /// </summary>
    private void RebuildViewDetail(DetailBuild build, FreeCamera? view, Func<int, bool>? visibleLeaf)
    {
        if (view is null)
        {
            if (build.BuiltFor is not null)
            {
                build.Clear();
            }

            return;
        }

        _ = BuildDetail(build, view.Origin, view.Basis().Forward, visibleLeaf, report: false);
    }

    private void BuildDetailSprites(ViewHalf half, (float X, float Y, float Z) eye, (float X, float Y, float Z) forward)
    {
        if (BuildDetail(
                half.Detail, eye, forward,
                half.Culling is { CanCull: true } culling && half.CulledFor is not null ? culling.MainLeafTest : null,
                report: true) is { } frame)
        {
            ReportDetailSprites(half, frame);
        }
    }

    /// <summary>
    /// One view's detail build around its origin: <c>BuildDetailObjectRenderLists( origin )</c>, over the leaves its own
    /// walk reached (`viewrender.cpp:3488-3491`, B711).
    /// </summary>
    /// <param name="build">The view's build.</param>
    /// <param name="eye">The view's origin.</param>
    /// <param name="forward">The view's forward, which the sprites' fast lane culls behind.</param>
    /// <param name="visibleLeaf">Whether the view's walk reached a leaf; null for every leaf.</param>
    /// <param name="report">Whether to report the models' build, which only the main view's does.</param>
    /// <returns>The sprites' build when it ran, or null when the key had not changed or there is no sprite sheet.</returns>
    private DetailSprites.Frame? BuildDetail(
        DetailBuild build, (float X, float Y, float Z) eye, (float X, float Y, float Z) forward, Func<int, bool>? visibleLeaf,
        bool report)
    {
        // **The fade is part of the key, not just the eye.** A config setting `cl_detaildist` while
        // the camera stands still would otherwise change nothing until it next moved, which reads
        // as the setting being ignored — the shape
        // `docs/memory/logs-are-the-debugger.md#a-null-object-default-hides-a-missed-wiring` records.
        (float Distance, float Fade) live = LiveDetailFade;

        float factor = DetailFovFactor;

        (float X, float Y, float Z, float Distance, float Fade, float Factor, (float, float, float) Forward) key =
            (eye.X, eye.Y, eye.Z, live.Distance, live.Fade, factor, forward);

        if (_detailProps.Count == 0 || build.BuiltFor == key)
        {
            return null;
        }

        build.BuiltFor = key;

        // `m_flCurMaxSqDist /= factor` (`detailobjectsystem.cpp:2813-2825`): a zoom pushes the fade out (B580).
        DetailFade fade = DetailFade.For(live.Distance, live.Fade, factor);

        // **The models first, and OUTSIDE the sprite renderer's own guard** (B363). A map can carry
        // detail models and no sprites at all — `SetDetailProps` leaves `_detailSprites` null when
        // the sheet does not resolve — and gating the models on a sprite sheet would draw none of
        // them on exactly that map. They are separate populations of one lump.
        RebuildDetailModels(build, eye, fade, report);

        if (_detailSprites is null)
        {
            return null;
        }

        build.Corners.Clear();

        return DetailSprites.Build(
            _detailProps,
            _detailRectangles,
            eye,
            fade,
            build.Corners,
            build.Leaves,
            forward,
            reach: _detailReach,
            visibleLeaf: visibleLeaf);
    }

    /// <summary>Rebuilds the detail MODELS for an eye that has moved (B363).</summary>
    /// <remarks>
    /// **Beside the sprites and keyed the same way**, because they are the same objects: Valve's
    /// `EnumerateLeaf` sets a model's alpha and calls its `ComputeAngles` in the same untyped loop
    /// that serves the sprites (`detailobjectsystem.cpp:2742`). Splitting the two rebuilds would let
    /// a map's grass and its grass models disagree about where the viewer is.
    ///
    /// **The instances are built here rather than in the scene** for the same reason the sprites
    /// are: the fade is <see cref="LiveDetailFade"/>, which is the config's value after the map's
    /// `env_detail_controller` has had its say, and that pair lives on this side.
    /// </remarks>
    private void RebuildDetailModels(DetailBuild build, (float X, float Y, float Z) eye, DetailFade fade, bool report)
    {
        if (_detailModelNames.Count == 0 || _detailProps.Count == 0)
        {
            return;
        }

        build.Placed.Clear();
        build.Instances.Clear();
        build.Props.Clear();

        foreach (List<int> inLeaf in build.ByLeaf.Values)
        {
            inLeaf.Clear();
        }

        DetailModels.Frame frame = DetailModels.Build(_detailProps, eye, fade, build.Placed, _detailReach);

        foreach (DetailModelInstance placed in build.Placed)
        {
            if (placed.Model < 0 || placed.Model >= _detailModelNames.Count)
            {
                // A dictionary index the lump does not have. Untrusted map data (D32), and the
                // alternative to skipping is an exception on a frame.
                continue;
            }

            // Filed by its lump leaf, which every view collates it at (B711).
            if (!build.ByLeaf.TryGetValue(placed.Leaf, out List<int>? inLeaf))
            {
                inLeaf = [];
                build.ByLeaf[placed.Leaf] = inLeaf;
            }

            inLeaf.Add(build.Instances.Count);
            build.Props.Add(placed.Prop);

            build.Instances.Add(new ModelInstance(
                _detailModelNames[placed.Model],
                new PropTransform(
                    placed.Origin.X, placed.Origin.Y, placed.Origin.Z,
                    placed.Angles.Pitch, placed.Angles.Yaw, placed.Angles.Roll, 1f).ToMatrix(),

                // **The lump's own colour, not a sampled cube.** `UnserializeModelDict` REFUSES a
                // vertex-lit detail model — *"It must use unlit materials!"* — and substitutes
                // `models/error.mdl` (`detailobjectsystem.cpp:1587`), so a legitimate detail model
                // has no vertex lighting to be lit by. What it has is `m_Lighting` out of the lump,
                // which `CDetailModel::Init` keeps as `m_Color`, and vrad baked per instance.
                //
                // **It is the draw's color modulation** (`DrawOpaqueRenderable`, `viewrender.cpp`), in gamma, below: an unlit
                // material reads no light, so carried as a cube alone it was lost and every one was as bright as its texture (B1317).
                Light: DetailModelLight(placed.Lighting),
                Sun: null,
                Alpha: placed.Alpha,

                // The same point the fade measured from, so lighting and reflection would agree
                // with it if either is added.
                Origin: placed.Origin)
            {
                RenderColor = DetailModels.Modulation(placed.Lighting),
            });
        }

        if (report)
        {
            ReportDetailModels(frame);
        }
    }

    /// <summary>Writes, at most once a second, what the detail models came to.</summary>
    private void ReportDetailModels(DetailModels.Frame frame)
    {
        long now = Stopwatch.GetTimestamp();

        if (_reportedDetailModelsAt != 0 &&
            now - _reportedDetailModelsAt < Stopwatch.Frequency)
        {
            return;
        }

        _reportedDetailModelsAt = now;

        // **No geometry count here, and the reason is worth keeping.** A `resolved` column was added
        // asking `_world.ModelBatches(name, 0)` whether each dictionary model had batches — and it
        // reported `0 of 1` on a frame where the models were plainly on screen. Wrong instruments
        // outnumber wrong decoders here, and a counter that contradicts the picture is worse than
        // no counter: it sends the next person looking for a defect that is not there.
        //
        // **The failure it was meant to catch is already instrumented, correctly.** A placed
        // instance whose model packed to nothing produces the renderer's own
        // *"was posed before its geometry was uploaded"*, once per instance — which is exactly how
        // the packing order bug behind B363 was found, and how its fix was confirmed.
        _render.LogDebug(
            "{Message}",
            $"detail models: {frame.Built} placed of {_detailProps.Count} detail props " +
            $"({frame.Faded} in view beyond {LiveDetailFade.Distance:0}, {frame.Aligned} turned toward the " +
            $"eye, {frame.Translucent} mid-fade), {_detailModelNames.Count} in the dictionary");
    }

    private long _reportedDetailModelsAt;

    /// <summary>The lump's per-object colour, as the light a detail model is drawn with.</summary>
    /// <remarks>
    /// **Measured rather than assumed, and the first attempt was wrong.** Handing the lump's colour
    /// to <see cref="AmbientCube"/> unchanged drew every detail model pure white: the cube the model
    /// shader wants is 0–1, and `ColorRGBExp32` decodes to 0–255. Both readings produce a picture,
    /// which is why this needed looking at rather than reasoning about.
    ///
    /// **All six faces equal**, because one colour lights the model the same from every direction —
    /// which is what an unlit material modulated by a single colour does, and a detail model is
    /// required to be unlit (`detailobjectsystem.cpp:1587`).
    /// </remarks>
    private static AmbientCube DetailModelLight((float Red, float Green, float Blue) lighting)
    {
        (float Red, float Green, float Blue) scaled =
            (lighting.Red / 255f, lighting.Green / 255f, lighting.Blue / 255f);

        return new AmbientCube(scaled, scaled, scaled, scaled, scaled, scaled);
    }

    /// <summary><c>cl_detaildist</c> — how far detail props are drawn.</summary>
    /// <remarks>
    /// <c>ConVar cl_detaildist( "cl_detaildist", "1200", 0, "Distance at which detail props are no
    /// longer visible" );</c> — `detailobjectsystem.cpp:52`.
    ///
    /// **Settable, because it is a default and not a constant**
    /// (`docs/memory/a-default-is-not-a-constant.md`). The game's own quality configs move it a
    /// long way: `tf/cfg/low.cfg` sets **0**, which draws no detail props at all, and
    /// `tf/cfg/ultra.cfg` sets **8592**. A user pasting either in must get what TF2 gives them,
    /// which is D69.
    ///
    /// **Zero is a real value here**, not a disabled state to guard against: `DetailFade.For`
    /// reaches "draw nothing" through Valve's own arithmetic rather than through a special case.
    ///
    /// **This is the CONFIG's value and not necessarily the one in force**, because a map may cut
    /// it — see <see cref="LiveDetailFade"/>. It is the engine's `m_flDefaultFadeEnd`, captured in
    /// `CDetailObjectSystem::Init` (`detailobjectsystem.cpp:371`) before any map loads, which is
    /// what lets a config value survive a map that overrode it.
    /// </remarks>
    public float DetailDistance { get; set { Lock(); field = value; } } = 1200f;

    /// <summary><c>cl_detailfade</c> — how wide the band they fade across is.</summary>
    /// <remarks>
    /// <c>ConVar cl_detailfade( "cl_detailfade", "400", 0, "Distance across which detail props fade
    /// in" );</c> — `detailobjectsystem.cpp:53`. The engine's `m_flDefaultFadeStart`; the same
    /// distinction <see cref="DetailDistance"/> draws applies.
    /// </remarks>
    public float DetailFadeWidth { get; set { Lock(); field = value; } } = 400f;

    /// <inheritdoc />
    public float DetailFovFactor { get; set { Lock(); field = value; } } = 1f;

    /// <inheritdoc />
    /// <remarks>Handed to the world at the draw (<see cref="DrawFrame"/>), whichever thread runs it.</remarks>
    public double ProxySeconds { get; set { Lock(); field = value; } }

    /// <inheritdoc />
    /// <remarks>Handed to the world at the draw (<see cref="DrawFrame"/>), beside <see cref="ProxySeconds"/>.</remarks>
    public double ShaderSeconds { get; set { Lock(); field = value; } }

    /// <summary>The two distances actually in force, after the loaded map has had its say.</summary>
    /// <remarks>
    /// **`CDetailObjectSystem::LevelInitPostEntity` (`detailobjectsystem.cpp:1524`) writes the
    /// cvars themselves**; here the config pair is kept and the map's `MIN` is applied on the way
    /// out, which reaches the same numbers without a map load being able to destroy what the
    /// config said. `DetailFade.ForLevel` holds the branch and its citation.
    ///
    /// **Read by everything that draws or reports**, including the rebuild key — so a map with a
    /// controller rebuilds its sprites at the map's distance rather than at the config's.
    /// </remarks>
    internal (float Distance, float Fade) LiveDetailFade =>
        DetailFade.ForLevel(DetailDistance, DetailFadeWidth, _detailController);

    /// <summary>Gives the device the map's visibility, or takes it away.</summary>
    /// <param name="culling">The map's culling, or null for a map that cannot be culled.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <remarks>
    /// **Set beside the geometry it culls, because the two describe one map.** A stale culling
    /// object paired with a new map's vertex buffer would name face spans that belong to somewhere
    /// else entirely — runs at plausible offsets into the wrong geometry, which draws a scrambled
    /// map rather than failing.
    ///
    /// **The visible runs are dropped here rather than recomputed**, so a map change cannot leave
    /// the previous map's runs standing until the camera next moves.
    /// </remarks>
    public void SetWorldCulling(WorldCulling? culling)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        _views.Both[0].Culling = culling;
        _views.Both[1].Culling = culling?.Twin();

        // A monitor cull per camera per half (B702, B715): culled on the game thread with the main view, read by that half's
        // draw. Each is made with its monitor (`MonitorAt`), from this culling, with a reflection cull of its own.
        _monitorCulling = culling;

        // And a reflection cull per water plan (B711): culled with the plan, read by that half's draw and shadows.
        foreach (ViewHalf half in _views.Both)
        {
            half.Water.ReflectionCull = new ReflectionCull(culling);
            half.Monitors.Clear();
            half.MonitorCount = 0;
        }
        _reportedWorldCull = false;

        // **A new map is a new leaf system** (`LevelInitPreEntity`): every handle names the old tree's leaves.
        _handleOf.Clear();
        _translucency.Clear();

        if (culling is { CanCull: true })
        {
            BspLeafTree tree = culling.Tree;
            _leafSystem = new ClientLeafSystem(tree.LeafCount, tree.EnumerateLeavesInBox, tree.AreaOf);
            _leavesInBox = tree.EnumerateLeavesInBox;
            _everyLeaf = [.. System.Linq.Enumerable.Range(0, tree.LeafCount)];
        }
        else
        {
            _leafSystem = OneLeaf();
            _leavesInBox = null;
            _everyLeaf = [];
        }

        // Both halves: either could draw next.
        foreach (ViewHalf half in _views.Both)
        {
            half.VisibleBatches = null;
            half.TranslucentLeaves = null;

            // Its frustum was clipped to the old map's areas.
            half.CulledFor = null;
        }

        if (_world is not null)
        {
            _world.VisibleBatches = null;
            _world.TranslucentLeaves = null;
        }
    }

    /// <inheritdoc/>
    void IViewerDevice.DrawScene(
        float red,
        float green,
        float blue,
        IReadOnlyList<((float X, float Y, float Z) From, (float X, float Y, float Z) To)> mapLines,
        IReadOnlyList<ModelInstance>? models,
        IReadOnlyList<ModelInstance>? viewmodels,
        float[]? viewmodelCamera,
        VguiDrawList? vgui)
    {
        // **Mode 0 builds no closure** (review finding 4): its frame is drawn here, as before the queue existed. The
        // lambdas live in `SubmitScene`, not behind an early return, because C# allocates a method's display class for
        // captured parameters at ENTRY: an early return in the same method would still pay it every frame.
        if (Queue.Mode != MaterialThreadMode.QueuedThreaded && !FrameHash)
        {
            Queue.FinishPreviousDraw();
            _views.Begin(HandOff());
            DrawFrame(red, green, blue, [], mapLines, [], models, viewmodels, viewmodelCamera, vgui);

            return;
        }

        SubmitScene(red, green, blue, mapLines, models, viewmodels, viewmodelCamera, vgui);
    }

    private void SubmitScene(
        float red,
        float green,
        float blue,
        IReadOnlyList<((float X, float Y, float Z) From, (float X, float Y, float Z) To)> mapLines,
        IReadOnlyList<ModelInstance>? models,
        IReadOnlyList<ModelInstance>? viewmodels,
        float[]? viewmodelCamera,
        VguiDrawList? vgui)
    {
        // **The half is taken now, at the hand-off** (finding 98 §9 step 1): the draw begins it on whichever thread runs it.
        ViewHalf half = HandOff();

        // The fill and the markers are empty, always: the first was dead by construction and the second went with the
        // orthographic camera (D98). Both parameters stay until this signature is revised, which is a change to the render seam.
        //
        // **The hand-off** (B581, D228): in mode 2 the frame is drawn on the queue's thread and this returns at once, after
        // the previous frame's draw (if still running) finished, as `EndFrame` does. Exclusive full screen draws here,
        // as the engine's `EndFrame` drops to mode 0 for a shader API that cannot take it: a Present on the render thread
        // while the window thread waits in a drain is the deadlock DXGI documents for full screen.
        Submit(
            half,
            _views.Job(half, () => DrawFrame(red, green, blue, [], mapLines, [], models, viewmodels, viewmodelCamera, vgui)),
            () => DrawInputParts(half, mapLines, models, viewmodels, viewmodelCamera, vgui));
    }

    /// <summary>`TF2VIEW_QUEUE_VERIFY=1`: hash what a queued frame draws at the hand-off and again after the draw, and log a mismatch.</summary>
    /// <remarks>An instrument for the validation run, not a user control: it costs about what a full copy did (3.4 MB a frame on f12).</remarks>
    public const string QueueVerifyVariable = "TF2VIEW_QUEUE_VERIFY";

    private static readonly bool QueueVerify = Environment.GetEnvironmentVariable(QueueVerifyVariable) == "1";

    /// <summary>Frames the queue verifier checked, and how many changed under the draw.</summary>
    public (long Checked, long Changed) QueueVerified =>
        (System.Threading.Interlocked.Read(ref _queueChecked), System.Threading.Interlocked.Read(ref _queueChanged));

    private long _queueChecked;
    private long _queueChanged;

    private static long Fold((long Pose, long Particles, long Other, long Cull) parts) =>
        parts.Pose ^ (parts.Particles * 31) ^ (parts.Other * 961) ^ (parts.Cull * 29791);

    private static string Changed(long handed, long after) =>
        handed == after ? "same" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{handed:x16}->{after:x16}");

    private void Submit(ViewHalf half, Action draw, Func<(long Pose, long Particles, long Other, long Cull)> parts)
    {
        bool queued = !IsExclusiveFullScreen;

        if (FrameHash)
        {
            // Both hashes for the frame as handed: its inputs now, on the game thread; its pixels before its own Present.
            double label = FrameLabel;
            (long Pose, long Particles, long Other, long Cull) handedParts = parts();

            Queue.Submit(
                () =>
                {
                    draw();
                    LogFrameHash(label, handedParts);
                },
                queued);

            return;
        }

        if (!QueueVerify || Queue.Mode != MaterialThreadMode.QueuedThreaded || !queued)
        {
            Queue.Submit(draw, queued);

            return;
        }

        (long Pose, long Particles, long Other, long Cull) handed = parts();
        double handedLabel = FrameLabel;
        long[] handedPieces = CullPieces(half);

        Queue.Submit(
            () =>
            {
                draw();

                (long Pose, long Particles, long Other, long Cull) after = parts();
                long[] afterPieces = CullPieces(half);

                long checkedNow = System.Threading.Interlocked.Increment(ref _queueChecked);

                if (after != handed)
                {
                    // **Each part named on its own** (finding 98 §9): one folded hash said a frame changed, not what.
                    System.Threading.Interlocked.Increment(ref _queueChanged);
                    _render.LogError("{Message}", string.Create(
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"queue verify: the frame's inputs changed while it was drawn at {handedLabel:0.####} ({Fold(handed):x8} -> {Fold(after):x8}): " +
                        $"pose {Changed(handed.Pose, after.Pose)} particles {Changed(handed.Particles, after.Particles)} " +
                        $"rest {Changed(handed.Other, after.Other)} cull {Changed(handed.Cull, after.Cull)} " +
                        $"(world/sky/overlays/leaves/sky decision/water/detail: {string.Join(' ', handedPieces.Zip(afterPieces, Changed))})"));
                }

                // The control: a verifier that checked nothing proves nothing, so the count is reported as it grows.
                if (checkedNow % 500 == 0)
                {
                    _render.LogInformation("{Message}", $"queue verify: {checkedNow} frames checked, {System.Threading.Interlocked.Read(ref _queueChanged)} changed");
                }
            },
            queued);
    }

    /// <summary>Everything a queued frame reads that a game-thread stage could rewrite, by content, in three parts so a difference names its source.</summary>
    /// <remarks>
    /// **By content only, and not `HashCode`**: `HashCode` is seeded per process, so its values never match between two
    /// runs, and a record struct's own hash folds in array references. Pose: per instance its path, entity, frame, body,
    /// alpha and every float array, local lights by count. Particles: every corner by value. Rest: the leaf lines, the
    /// VGUI's quad and model-draw counts, the screen overlay.
    /// </remarks>
    private (long Pose, long Particles, long Other, long Cull) DrawInputParts(
        ViewHalf half,
        IReadOnlyList<((float X, float Y, float Z) From, (float X, float Y, float Z) To)> mapLines,
        IReadOnlyList<ModelInstance>? models,
        IReadOnlyList<ModelInstance>? viewmodels,
        float[]? viewmodelCamera,
        VguiDrawList? vgui)
    {
        StableHash pose = new();

        AddInstances(ref pose, models, lights: !FrameHash);
        AddInstances(ref pose, viewmodels, lights: !FrameHash);
        AddInstances(ref pose, MonitorOnlyModels, lights: !FrameHash);
        pose.Floats(viewmodelCamera);

        StableHash particles = new();

        HashParticles(ref particles, _particleBatches);

        // Every pass's batches, the walk's and the no-Z pass's with where each draws (Fable reviews, B734).
        HashParticles(ref particles, _mainPlaced.Opaque);
        HashParticles(ref particles, _mainPlaced.Singletons);
        HashParticles(ref particles, _mainPlaced.ViewModel);
        HashPlaced(ref particles, _mainPlaced.Items, _mainPlaced.Used);
        HashPlaced(ref particles, _mainPlaced.IgnoringDepth, _mainPlaced.IgnoringDepthUsed);

        StableHash rest = new();

        foreach (((float X, float Y, float Z) From, (float X, float Y, float Z) To) line in mapLines)
        {
            rest.Value(line.From.X);
            rest.Value(line.From.Y);
            rest.Value(line.From.Z);
            rest.Value(line.To.X);
            rest.Value(line.To.Y);
            rest.Value(line.To.Z);
        }

        rest.Value(vgui?.Quads.Count ?? -1);
        rest.Value(vgui?.Models.Count ?? -1);
        rest.Text(ScreenOverlay?.ToString());

        return (pose.Result, particles.Result, rest.Result, CullPart(half));
    }

    /// <summary>What `SetCamera`'s cull handed the draw: a pure function of the camera, so it must match exactly between
    /// modes and runs (rung 2's equivalence, B581). The world, sky and overlay runs, the translucent leaves, the detail
    /// sprites, the sky decision and whether a water view was planned.</summary>
    /// <param name="half">The half the frame was handed, read both at the hand-off and after the draw.</param>
    private static long CullPart(ViewHalf half)
    {
        StableHash cull = new();

        // **The half's lists, never the renderer's** (finding 98 §9 step 5): since step 3 the renderer holds a half's
        // lists only from `ReplayUploads`, at the draw's start, so at the hand-off it still held the PREVIOUS frame's and
        // the verifier read every frame as changed under the draw (519 on f12).
        cull.Batches(half.VisibleBatches);
        cull.Batches(half.SkyBatches);
        cull.Batches(half.Overlays);
        cull.Value(half.TranslucentLeaves is null ? -1 : 1);
        cull.Value((int)half.SkyVisible);
        cull.Value(half.Water.WaterDraw is null ? 0 : 1);
        cull.Value(half.Detail.Corners.Count);

        foreach (DetailSpriteVertex corner in half.Detail.Corners)
        {
            cull.Value(corner);
        }

        return cull.Result;
    }

    /// <summary>The cull part's pieces, in a fixed order — world, sky, overlays, translucent leaves, sky decision, water,
    /// detail — so a verifier mismatch names the one that moved (finding 98 §9).</summary>
    /// <param name="half">The half the frame was handed.</param>
    private static long[] CullPieces(ViewHalf half)
    {
        StableHash detail = new();

        detail.Value(half.Detail.Corners.Count);

        foreach (DetailSpriteVertex corner in half.Detail.Corners)
        {
            detail.Value(corner);
        }

        return
        [
            StableHash.OfBatches(half.VisibleBatches),
            StableHash.OfBatches(half.SkyBatches),
            StableHash.OfBatches(half.Overlays),
            half.TranslucentLeaves is null ? -1 : 1,
            (int)half.SkyVisible,
            half.Water.WaterDraw is null ? 0 : 1,
            detail.Result,
        ];
    }

    /// <param name="hash">The pose part.</param>
    /// <param name="instances">A list the draw reads.</param>
    /// <param name="lights">Whether to hash the light cube and the local lights by value: the verifier's only, so
    /// `TF2VIEW_FRAME_HASH` values stay comparable with every run recorded before rung 3.</param>
    private static void AddInstances(ref StableHash hash, IReadOnlyList<ModelInstance>? instances, bool lights)
    {
        if (instances is null)
        {
            hash.Value(-1);

            return;
        }

        foreach (ModelInstance instance in instances)
        {
            hash.Text(instance.ModelPath);
            // Field by field: a `ValueTuple`'s bytes are not its fields' (StableHash).
            hash.Value(instance.EntityIndex);
            hash.Value(instance.Frame);
            hash.Value(instance.Body);
            hash.Value(instance.Alpha);
            hash.Value(instance.Color?.Red ?? 1f);
            hash.Value(instance.Color?.Green ?? 1f);
            hash.Value(instance.Color?.Blue ?? 1f);
            hash.Floats(instance.Matrix);
            hash.Floats(instance.Flex);
            hash.Value(instance.FlexRange?.First ?? -1);
            hash.Value(instance.FlexRange?.Count ?? -1);
            hash.Floats(instance.BakedColours);
            hash.Value(instance.Locals?.Count ?? -1);

            if (instance.Bones is { } bones)
            {
                foreach (float[] bone in bones)
                {
                    hash.Floats(bone);
                }
            }

            // **The lights by value, not by count** (B581 rung 3): the pose now overlaps the draw, so a light list
            // rewritten in place would be invisible to a count. Field by field, never a struct's raw bytes (StableHash).
            if (!lights)
            {
                continue;
            }

            if (instance.Locals is { } locals)
            {
                foreach (LocalLight light in locals)
                {
                    hash.Value(light.X);
                    hash.Value(light.Y);
                    hash.Value(light.Z);
                    hash.Value(light.Red);
                    hash.Value(light.Green);
                    hash.Value(light.Blue);
                }
            }

            if (instance.Light is { } cube)
            {
                foreach ((float red, float green, float blue) in (ReadOnlySpan<(float, float, float)>)[cube.PositiveX, cube.NegativeX, cube.PositiveY, cube.NegativeY, cube.PositiveZ, cube.NegativeZ])
                {
                    hash.Value(red);
                    hash.Value(green);
                    hash.Value(blue);
                }
            }
        }
    }

    /// <inheritdoc/>
    /// <remarks>Named in the wait ledger as itself, so its `queue wait` part is a column of its own.</remarks>
    public void FinishDrawBeforeEffects() => Queue.FinishPreviousDraw(nameof(FinishDrawBeforeEffects));

    /// <inheritdoc/>
    /// <remarks>Counted at <see cref="HandOff"/>, on the game thread, which is the only thread that reads it.</remarks>
    public long HandOffs { get; private set; }

    /// <summary>Sets the view the world is drawn through, and the volume it culls against.</summary>
    /// <param name="camera">The camera the frame is seen through.</param>
    /// <param name="surfaceColours">Whether to draw flat category colours instead of textures.</param>
    /// <exception cref="ArgumentNullException"><paramref name="camera"/> is null.</exception>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <remarks>
    /// **The projection and the cull come from one camera, on purpose.** Deriving them separately
    /// invites the two to disagree, and a frustum that describes a camera nobody is looking through
    /// removes exactly the geometry in front of the viewer — which reads as a rendering fault
    /// rather than as a stale camera. Taking the camera itself makes the pair a single decision.
    ///
    /// **Set on a view CHANGE rather than per frame**, like the matrix it replaces: the frustum is
    /// a function of the camera and nothing else, so recomputing it while nothing moved would be
    /// six planes of arithmetic for the same six planes.
    /// </remarks>
    public void SetCamera(FreeCamera camera, bool surfaceColours = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(camera);

        // **No lock** (finding 98 §9 step 4): everything below writes the game thread's own half and fields; the draw
        // installs that half's runs into the renderer when it begins. The wait is `FinishDrawBeforeEffects`, after this and
        // after the pose, so this cull runs while the previous frame draws (step 5): the flip below never lands on the half
        // last handed.

        // **Timed here, where each part runs, and carried to the rate line** (B243): `camera setcamera` was one number
        // over the view setup, the constant upload, the world cull and the detail rebuild (finding 83).
        long startAt = Stopwatch.GetTimestamp();
        long batchesAt = 0, overlaysAt = 0, skyAt = 0, culledAt = 0, marks = 0;

        // **This frame's view half** (B581 rung 2): the other may still be what the frame in flight draws from.
        _views.Flip();

        ViewHalf half = Half;

        (( float X, float Y, float Z) Origin, (float Pitch, float Yaw, float Roll) Angles, float Fov, float Near, float Far,
         float Aspect, Core.Scene.AreaState? Areas, Occlusion Occlusion) view =
            ((camera.Origin.X, camera.Origin.Y, camera.Origin.Z),
             camera.Angles, camera.FieldOfView, camera.NearZ, camera.FarZ, camera.Aspect, AreaState, Occlusion);

        // With each area's own part of it (B1214), which the world and what collates by leaf is asked by. Kept while the view is the one it was made for.
        if (half.CulledFor != view)
        {
            half.Frustum = Occluded(half.Culling, half.Culling?.Portals?.Clip(camera, AreaState) ?? camera.Frustum(), camera);
        }

        half.FarZ = camera.FarZ;

        // The main view the static props' screen fades measure through (B432), from the same camera.
        half.ScreenView = camera.ScreenView(_height);

        // For the translucent back-to-front sort: the same two values the engine hands
        // `SortEntities` as vecRenderOrigin and vecRenderForward, read from the same camera the
        // frustum came from — one camera or the cull lies, and so would the sort.
        half.TranslucentEye = camera.Origin;
        half.TranslucentForward = camera.Basis().Forward;

        // No monitor view until `CullMonitors`, which the host's render decides (`DrawMonitors` inside `RenderView`).
        half.MonitorCount = 0;
        _culledCamera = camera;

        long viewAt = Stopwatch.GetTimestamp();

        // **Remembered here, recorded below** (review of rung 2): the record reads the half's water fog, which `PlanWater`
        // rewrites in the cull branch, so recording here would ship the half's PREVIOUS view's fog until overwritten.
        RememberWorldCamera(camera.ToMatrix(), surfaceColours);

        long uploadAt = Stopwatch.GetTimestamp();

        // **The world's own cull, from the same camera and in the same call.** Null when the map
        // carried no visibility data, which the renderer reads as "draw the batches you already
        // had" — see WorldRenderer.VisibleBatches for why that is not the same as an empty list.
        //
        // **Only when the view actually MOVED, and skipping this cost 40% of the frame rate.**
        // `MainForm.PlaceCamera` uploads the camera every frame whether or not it changed, so the
        // first version of this walked the whole BSP and every face span sixty times a second to
        // produce the same answer. Measured on the UI suite: 274 frames a second before, 149 after,
        // with per-frame DRAWING time unchanged at ~1 ms — the cost was entirely in this call and
        // therefore invisible to the drawing timer.
        //
        // The engine builds its world lists once per view for exactly this reason; a view that has
        // not changed has the same lists. `FreeCamera` is a class without value equality, so the
        // comparison is on the values the answer depends on and nothing else (`view`, above).
        //
        // **Also when the translucent runs were dropped** by a material upload, which the view did not change (B426).
        // **And when the PREVIOUS frame saw another view** (B581 rung 2). Added when the sky and water decision was the
        // device's, which the other half's frame could rewrite; it is each half's own now (finding 98 §9 step 1), so this
        // is no longer needed for correctness. Kept so mode 0 culls on exactly the frames it did; removing it is for the
        // step 6-7 measurements to decide. A still camera still culls once per half.
        bool sameAsPrevious = _previousView == view;

        _previousView = view;

        WorldCulling? culling = half.Culling;

        if (_world is not null &&
            (!sameAsPrevious || half.CulledFor != view || half.VisibleBatches is null || half.Overlays is null ||
             (half.TranslucentLeaves is null && culling is { CanCull: true })))
        {
            half.CulledFor = view;

            // The detail sprites are built from this cull's leaves, so a new cull rebuilds them and re-sends them: the
            // detail key holds no aspect or clip planes, so a resize keeps the key while the leaves change.
            half.Detail.BuiltFor = null;
            half.Water.ReflectionDetailBuiltFor = null;
            _views.ForgetDetailUpload();

            // And the sky's build, whose leaves are this cull's sky walk (B711). A slot is sent whenever its half differs, and
            // the halves alternate, so a rebuild at the same key reaches its buffer.
            half.SkyDetail.BuiltFor = null;

            // **Into the half, never the renderer** (step 3): the renderer is what the frame in flight draws from.
            half.VisibleBatches = culling?.Batches(
                camera.Origin.X, camera.Origin.Y, camera.Origin.Z, half.Frustum, _world.IsTwoSidedMaterial);

            batchesAt = Stopwatch.GetTimestamp();

            // The PVS re-mark inside that, carried from where it ran (B259): 0 while the eye stays in its cluster.
            marks = culling?.MarkTicks ?? 0;

            (float X, float Y, float Z) overlayEye = (camera.Origin.X, camera.Origin.Y, camera.Origin.Z);

            // **The same view's blended surfaces, by leaf place**, for the translucent interleave (B426) — a surface
            // carrying overlays in a run of its own, its overlays drawn straight after it (0x1800e4fd0, B457) — and the
            // opaque world's overlays, queued from the surfaces that same walk reached (B457). A map that cannot be walked
            // queues every face in buffer order.
            (half.TranslucentLeaves, half.Overlays) = WorldLists.TranslucentAndOverlays(
                culling, half.VisibleBatches is not null, half.OverlayLists, overlayEye, _world.IsBlendedMaterial);

            overlaysAt = Stopwatch.GetTimestamp();

            // **The sky view is its OWN view, with its own eye, frustum and visibility.** Valve
            // builds it as a separate `CSkyboxView` and calls `ViewSetupVis` at the sky camera's
            // origin (`viewrender.cpp:4900`) — the room sits ten thousand units outside the level
            // and is in nobody's PVS but its own, so asking from the player's eye returns nothing.
            // Measured before that was understood: `sky area 1 contributes 0 runs`, correct and
            // useless.
            //
            // **Built from the same camera OBJECT rather than from its numbers**, so the two views
            // cannot disagree about where the player is looking or how wide the lens is.
            // **`r_3dsky`'s three states, decided exactly where Valve decides them** — the gate is
            // `PreRender3dSkyboxWorld` and the visibility it tests is taken from the MAIN view's
            // eye, before the sky camera's offset is applied.
            half.SkyVisible = culling?.SkyVisibleFrom(
                camera.Origin.X, camera.Origin.Y, camera.Origin.Z) ?? SkyboxVisibility.None;

            // The 2D box is centred here. Kept from the same camera the cull used, so the sky and
            // the world cannot disagree about where the viewer is standing.
            half.Eye = (camera.Origin.X, camera.Origin.Y, camera.Origin.Z);
            half.Placed = true;

            if (_skyRoom is { } room && culling is { } cull &&
                SkyboxView.Draws(Draw3dSky, half.SkyVisible, cull.SkyArea))
            {
                FreeCamera sky = SkyboxView.CameraFor(camera, room.Origin, room.Scale);

                half.SkyFrustum = Occluded(cull, sky.Frustum(), sky);
                half.SkyEye = (sky.Origin.X, sky.Origin.Y, sky.Origin.Z);
                // With the walk's surfaces, which the sky view's shadows are cut on (B702).
                half.SkyBatches = cull.SkyRunsFrom(
                    sky.Origin.X, sky.Origin.Y, sky.Origin.Z, half.SkyFrustum, _world.IsTwoSidedMaterial);

                // Whether or not the room has a face in view: many are models alone, and `CSkyboxView::Draw` (`viewrender.cpp:4994`) asks
                // nothing after `PreRender3dSkyboxWorld` (B1252).
                half.SkyCamera = sky.ToMatrix();
                half.SkyScreen = sky.ScreenView(_height);
                half.SkyView = sky;

                // Its own translucent runs and overlays, from the same walk (B711): `CSkyboxView::DrawInternal`'s
                // `DrawWorld` and translucent pass over its own world list (`viewrender.cpp:4920-4932`).
                half.SkyLists = WorldLists.SkyTranslucentAndOverlays(cull, half.SkyOverlayLists, half.SkyEye, _world.IsBlendedMaterial);
            }
            else
            {
                half.SkyBatches = [];
                half.SkyCamera = null;
                half.SkyScreen = null;
                half.SkyView = null;
                half.SkyLists = null;
            }

            // `ViewDrawScene`'s fog clear (`viewrender.cpp:1417-1424`): `bDrew3dSkybox` is the branch above, `SkyboxView.Draws`.
            bool drew3dSky = _skyRoom is not null && culling is { } skyCull && SkyboxView.Draws(Draw3dSky, half.SkyVisible, skyCull.SkyArea);
            half.ClearsToFog = WorldRenderer.ClearsMainViewToFog(
                drew3dSky,
                half.SkyVisible,
                culling?.UsesRadialVisFrom(camera.Origin.X, camera.Origin.Y, camera.Origin.Z) ?? false);
            half.ClearsInSolid = WorldRenderer.ClearsMainViewInSolid(
                culling?.Tree.ContentsAt(camera.Origin.X, camera.Origin.Y, camera.Origin.Z) ?? 0, drew3dSky, half.SkyVisible);

            ReportWorldCull(half);

            skyAt = Stopwatch.GetTimestamp();

            // The water views, from the same cull (B62); the main view's fog may be the volume's.
            PlanWater(half.Water, culling, camera, half.VisibleBatches is not null, half.Frustum, AreaState);

            // The main view's shadow leaves, its world list as its `PruneWorldListInfo` keeps them by the water sides it
            // draws (`DrawSetup`, `viewrender.cpp:5429`; `:3539-3582`, B711).
            half.Water.MainShadowLeaves = culling?.PrunedLeaves(half.VisibleBatches is not null, half.Water.SimpleViewDraws);

            // And its renderables' list (B711, D251): the same prune as a list, which the scene collates over and the
            // translucent pass walks, each place mapped back to the world list by `m_pActualLeafIndex`.
            PruneOwnView(half.Water, culling, half.VisibleBatches is not null);

            RecordCamera(half);

            culledAt = Stopwatch.GetTimestamp();
        }
        else
        {
            // A skip keeps this half's own runs, sky and water decision, made for this same view; the draw installs them,
            // and the fog the record reads is that decision's.
            RecordCamera(half);
            batchesAt = overlaysAt = skyAt = culledAt = uploadAt;
        }

        // **Outside the cull gate, because it turns on a different thing**: the eye and the view direction (the fast
        // lane's behind-the-eye cull, B435), not the lens.
        RebuildDetailSprites(half, (camera.Origin.X, camera.Origin.Y, camera.Origin.Z), half.TranslucentForward);
        RebuildReflectionDetailSprites(half.Water);

        // **The 3D sky's own** (B711): every view builds its detail lists around its own origin (`BuildDetailObjectRenderLists(
        // origin )`, `viewrender.cpp:3488-3491`, the sky view's at `:4920`); the monitors' in `CullMonitors`.
        RebuildViewDetail(half.SkyDetail, half.SkyView, half.Culling?.SkyLeafTest);

        long detailAt = Stopwatch.GetTimestamp();

        _setCameraParts[0] = ("view", viewAt - startAt);
        _setCameraParts[1] = ("upload", uploadAt - viewAt);
        _setCameraParts[2] = ("batches", batchesAt - uploadAt);
        _setCameraParts[3] = ("overlays", overlaysAt - batchesAt);
        _setCameraParts[4] = ("sky", skyAt - overlaysAt);
        _setCameraParts[5] = ("water", culledAt - skyAt);
        _setCameraParts[6] = ("detail", detailAt - culledAt);

        // Nested in `batches`, so it is named under it and not added to the seven parts' sum.
        _setCameraParts[7] = ("batches/marks", marks);

        ViewGates = GatesOf(half);
    }

    /// <summary>Sets the view the world is drawn through, without a cull volume.</summary>
    /// <param name="matrix">Sixteen floats, row major.</param>
    /// <param name="surfaceColours">Whether to draw flat category colours instead of textures.</param>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <remarks>
    /// **The resize path, now.** Geometry is uploaded in world coordinates and stays; a viewport
    /// change rewrites one 64-byte buffer instead of rebuilding every vertex.
    ///
    /// **This overload leaves the frustum alone rather than clearing or inventing one.** A matrix
    /// can be decomposed back into six planes, and doing so would be a SECOND derivation of the
    /// camera — the thing <see cref="SetCamera(FreeCamera, bool)"/> exists to prevent. A caller
    /// that only ever uses this overload culls nothing, which is slower and never wrong; the
    /// viewmodel pass, which sets a camera of its own and restores the world's, relies on that.
    /// </remarks>
    public void SetCamera(float[] matrix, bool surfaceColours = false)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // **Locked, unlike the FreeCamera overload** (finding 98 §9 step 4): called on its own (the world upload's resize
        // path) there is no flip, so `Half` is the half last handed, which may be the one in flight.
        Lock();
        RecordWorldCamera(matrix, surfaceColours);
    }

    /// <summary>The main view <see cref="SetCamera(FreeCamera, bool)"/> last culled, which the monitor views ride on.</summary>
    private FreeCamera? _culledCamera;

    /// <inheritdoc/>
    public void CullMonitors()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        long startAt = Stopwatch.GetTimestamp();
        ViewHalf half = Half;

        // **Every monitor view, in `DrawMonitors`' order** (B715): each active, non-dormant camera renders a whole view.
        FreeCamera? main = _culledCamera;
        half.MonitorCount = main is null ? 0 : MonitorCameras.Count;

        for (int at = 0; main is not null && at < half.MonitorCount; at++)
        {
            SetMonitorCamera(MonitorAt(half, at), MonitorCameras[at], main);
        }

        // A place no camera reaches this frame forgets what it built, as the one monitor's did with no camera.
        for (int at = half.MonitorCount; at < half.Monitors.Count; at++)
        {
            MonitorHalf idle = half.Monitors[at];

            idle.View = null;
            idle.Batches = null;
            idle.Detail.Clear();
            idle.Water.Clear();
            idle.WaterFor = null;
        }

        // The water views the scene collates, the monitor's own first as they draw (B711): here, after both plans, so the
        // scene's read of `Views` writes nothing the draw reads.
        _collateMonitors.Clear();

        for (int at = 0; at < half.MonitorCount; at++)
        {
            _collateMonitors.Add((half.Monitors[at].Water, half.Monitors[at].Collated));
        }

        WaterPlan.Collate(half.CollatedWater, _collateMonitors, half.Water, _collateCounts);

        for (int at = 0; at < half.MonitorCount; at++)
        {
            half.Monitors[at].WaterViews = _collateCounts[at];
        }

        // **The monitor's own detail** (B711): built around its own origin, as every view's is.
        for (int at = 0; at < half.MonitorCount; at++)
        {
            MonitorHalf monitor = half.Monitors[at];

            RebuildViewDetail(monitor.Detail, monitor.Collated ? monitor.View : null, monitor.Cull.Drawn.LeafDrawn);
            RebuildReflectionDetailSprites(monitor.Water);
        }

        _setCameraParts[8] = ("monitors", Stopwatch.GetTimestamp() - startAt);
    }

    /// <summary>
    /// What this frame's view decided its render draws (<see cref="Core.Scene.ViewGates"/>), from the half
    /// <see cref="SetCamera(FreeCamera, bool)"/> last culled: the host renders through it before the fog is handed over.
    /// </summary>
    public Core.Scene.ViewGates ViewGates { get; private set; } = Core.Scene.ViewGates.Drawn;

    /// <summary>
    /// The gates of a culled half, from the values its cull and water plan USED (B243). Reflective glass is not drawn
    /// (`IsReflectiveGlassInView`, `c_func_reflective_glass.cpp:68`), so it is never in view: exact on a demo with no
    /// non-dormant `CFuncReflectiveGlass`.
    /// </summary>
    private Core.Scene.ViewGates GatesOf(ViewHalf half)
    {
        // Not planned: no water volume in the map, or nothing to cull, so `DetermineWaterRenderInfo`'s defaults.
        (bool eyeIn, bool cheap, bool reflect, bool refract) water = half.Water.LastWaterPlan is { } plan
            ? (plan.EyeIn, plan.Info.CheapWater, plan.Info.Reflect, plan.Info.Refract)
            : (false, true, false, false);

        return new(
            Frozen: _freezeFrameDraw == FreezeFrameDraw.Hold,
            DrawMonitors: DrawMonitors,
            Skybox3dVisible: SkyboxView.Visible(Draw3dSky, half.SkyVisible),
            WorldFogCalls: Core.Scene.ViewGates.WorldFogCallsFor(
                water.eyeIn, water.cheap, water.reflect, water.refract, reflectiveGlassInView: false));
    }

    /// <summary>The matrix overload's work, for <see cref="SetCamera(FreeCamera, bool)"/> after its flip: no lock, because
    /// it writes only the half just flipped to. Building the renderer is the one shared write, made once, so only that drains.</summary>
    private void RecordWorldCamera(float[] matrix, bool surfaceColours)
    {
        RememberWorldCamera(matrix, surfaceColours);

        // Recorded, not sent: the draw handed this half sends it (finding 98 §9 step 2).
        RecordCamera(Half);
    }

    /// <summary>Builds the renderer if needed and remembers the camera on the current half, without recording it: the
    /// FreeCamera overload records once, AFTER its water plan, so no record ever carries the half's previous view's fog.</summary>
    private void RememberWorldCamera(float[] matrix, bool surfaceColours)
    {
        if (_world is null)
        {
            Lock();
            EnsureWorld();
        }

        // Remembered so the viewmodel pass can put it back. The world's camera is set on a view
        // CHANGE rather than per frame, so anything that overwrites it has to restore it or the
        // map keeps the wrong projection until the user next moves.
        Half.WorldCamera = (matrix, surfaceColours);
    }

    /// <summary>Builds the world renderer if there is none, with the switches it does not own.</summary>
    /// <remarks>The <c>mat_wireframe</c> and <c>r_drawworld</c> setters write a renderer that exists; this gives a new one the
    /// value set before it existed. `SetCamera` used to copy both every frame, which wrote the renderer under the draw.</remarks>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_world))]
    private void EnsureWorld()
    {
        if (_world is not null)
        {
            return;
        }

        _world = WorldRenderer.Create(_device, _loggers);
        _world.DepthToAlpha = true;
        _world.SingleThreaded = Queue.Mode == MaterialThreadMode.SingleThreaded;
        _world.Wireframe = _wireframe;
        _world.DrawWorld = _drawWorld;
        _world.ShaderSrgb = ShaderSrgb;
        _world.BicubicLightmap = BicubicLightmap;
        _world.FilterLightmaps = FilterLightmaps;
        _world.Glint = EyeGlint;
        _world.DrawBumped = BumpMap;
        _world.SetGammaTwin(_backBufferView, _gammaView);
    }

    /// <summary>The view the previous <see cref="SetCamera(FreeCamera, bool)"/> was given, culled or not.</summary>
    private ((float X, float Y, float Z) Origin, (float Pitch, float Yaw, float Roll) Angles,
             float Fov, float Near, float Far, float Aspect, Core.Scene.AreaState? Areas, Occlusion Occlusion)? _previousView;

    /// <summary>The parts of the last <see cref="SetCamera(FreeCamera, bool)"/>, refilled in place, so a frame allocates nothing.</summary>
    private readonly (string Part, long Ticks)[] _setCameraParts =
        [("view", 0), ("upload", 0), ("batches", 0), ("overlays", 0), ("sky", 0), ("water", 0), ("detail", 0),
         ("batches/marks", 0), ("monitors", 0)];

    /// <inheritdoc/>
    public IReadOnlyList<(string Part, long Ticks)> SetCameraParts => _setCameraParts;

    /// <summary>Valve's <c>mat_wireframe</c>: the ConVar's value, 0 off (B803).</summary>
    /// <remarks>
    /// **The engine's debug view, not this renderer's instrument** (B803 review 1). Until B803 it put every pass in line
    /// fill (D75), which separated "never drawn" from "drawn and invisible" for any surface; it now binds the debug
    /// materials the engine binds: over a solid world and its brush entities, and in place of a displacement (opaque or
    /// translucent), a world decal and a studio model's own materials. A world surface drawn invisibly keeps its own look
    /// and only its outline shows. <see cref="WorldRenderer.Wireframe"/> says what each value draws.
    /// </remarks>
    public int Wireframe
    {
        get => _wireframe;

        set
        {
            Lock();
            _wireframe = value;

            if (_world is not null)
            {
                _world.Wireframe = value;
            }
        }
    }

    private int _wireframe;

    /// <summary>Valve's <c>mat_specular</c>: off drops the reflection where the material's params pass would (B720 part 5).</summary>
    /// <remarks>
    /// **A surface reflecting the sky at full strength IS the sky.** That is not a figure of
    /// speech: an opaque prop whose envmap term dominates draws in the background's own colour and
    /// reads as missing geometry, which is why this needs a switch rather than a code reading.
    /// Valve's note, "If mat_specular 0, then get rid of envmap", governs two params passes only and only beside a base
    /// texture (`vertexlitgeneric_dx9_helper.cpp:214-218`, `lightmappedgeneric_dx9_helper.cpp:166-170`), so a material
    /// with no base, the skin params pass and every other shader keep theirs; the bind decides per material.
    /// </remarks>
    public bool Specular
    {
        get => _specular;

        set
        {
            Lock();
            _specular = value;

            // Re-sent immediately rather than left for the next SetCamera. Clearing the remembered
            // camera was the previous approach and it did the opposite of what it read as: it
            // forgot the camera, so nothing re-sent anything and the change waited for an unrelated
            // event. Recorded for the next draw, which sends it first (finding 98 §9 step 2).
            RecordCamera(Half);
        }
    }

    private bool _specular = true;

    /// <summary>Whether materials declaring <c>$phong</c> get their highlight — <c>mat_phong</c>.</summary>
    /// <remarks>
    /// **Valve's convar, default 1**, read from the game's own shipped list: <c>mat_phong : 1 : :</c>.
    /// It carries no flags and no help text there, which is why the description here is this
    /// project's own rather than a quotation.
    ///
    /// **The switch exists because the term is large and additive.** `$phongboost` is described by
    /// Valve as an "overbrightening factor (specular mask channel should be authored to account for
    /// this)", so a material pairs a big boost with a small mask — and anything that reads the mask
    /// wrong lands the boost raw. Measured on one `cp_process_final` material, the highlight was
    /// roughly three quarters of the surface's whole brightness, so "is phong doing this" is a
    /// question worth being able to answer by looking (B170).
    ///
    /// Re-sent immediately for the same reason <see cref="Specular"/> is: this is a shader constant
    /// the world camera carries, and the camera is set on a view CHANGE rather than per frame.
    /// </remarks>
    public bool Phong
    {
        get => _phong;

        set
        {
            Lock();
            _phong = value;
            RecordCamera(Half);
        }
    }

    private bool _phong = true;

    /// <summary>Which <c>mat_fullbright</c> substitution the world draws with.</summary>
    /// <remarks>
    /// **The two non-zero states answer opposite questions**, which is why Valve has both and why
    /// this is not a boolean: 1 removes the lighting and asks "is that dark patch a shadow or a
    /// missing texture", 2 removes the albedo and asks "is that shape in the lighting or painted
    /// into the texture". See <see cref="Fullbright"/>.
    /// </remarks>
    public Fullbright Fullbright
    {
        get => _fullbright;

        set
        {
            Lock();
            _fullbright = value;
            RecordCamera(Half);
        }
    }

    private Fullbright _fullbright = Fullbright.Off;

    /// <summary>Whether world surfaces and their overlays draw — Valve's <c>r_drawworld</c>.</summary>
    public bool DrawWorld
    {
        get => _drawWorld;

        set
        {
            Lock();
            _drawWorld = value;

            if (_world is not null)
            {
                _world.DrawWorld = value;
            }
        }
    }

    private bool _drawWorld = true;

    /// <summary>Whether static props and models draw — Valve's <c>r_drawentities</c>.</summary>
    public bool DrawEntities { get; set { Lock(); field = value; } } = true;

    /// <summary>Valve's per-surface debug visualisations — see <see cref="DebugModes"/>.</summary>
    public DebugModes Debug
    {
        get => _debug;

        set
        {
            Lock();
            _debug = value;
            RecordCamera(Half);
        }
    }

    private DebugModes _debug = DebugModes.None;

    /// <summary>Whether a map's textures are resident.</summary>
    public bool HasWorldTextures => _world?.HasTextures ?? false;

    /// <summary>How many times a map's textures have been decoded and uploaded.</summary>
    public int TextureUploads => _world?.TextureUploads ?? 0;

    /// <summary>Forgets any uploaded map.</summary>
    /// <summary>Whether packed model geometry is still on the device (B148, B219).</summary>
    /// <remarks>
    /// **The authoritative answer, which is why the scene asks instead of remembering.**
    /// <see cref="ClearWorld"/> empties `_packedModels` along with the buffers they feed, and it has
    /// three callers — only one of which used to be paired with a reset on the other side.
    /// </remarks>
    public bool HasModels => _packedModels.Count > 0;

    public void ClearWorld()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        _world?.Dispose();
        _world = null;

        // `ResetToneMapping( 1.0 )` in `LevelInitPreEntity` (B514).
        ResetToneMapping();

        // `LevelInit` ends the view's freeze frame (view.cpp:334-338, B738 review): no hold outlives its map.
        _freezeFrameDraw = FreezeFrameDraw.Normal;
        _freezeHeld = false;

        // The renderer's buffers went with it, so the slices that fed them must go too — otherwise
        // a path from the previous map resolves to geometry nothing holds any more.
        _packedModels.Clear();
    }

    /// <summary>Whether a textured map is loaded.</summary>
    public bool HasWorld => _world?.HasMap ?? false;

    /// <summary>Uploads the lightmap atlas's rebuilt regions, when a light style changed.</summary>
    /// <param name="pixels">The whole atlas.</param>
    /// <param name="width">Its width in texels.</param>
    /// <param name="regions">What was rebuilt.</param>
    public void UpdateLightmap(byte[] pixels, int width, IReadOnlyList<AtlasRegion> regions)
    {
        Lock();
        _world?.UpdateLightmap(_context, pixels, width, regions);
    }

    /// <summary>Whether the swap chain currently owns the display exclusively.</summary>
    public bool IsExclusiveFullScreen { get; private set; }

    /// <summary>Takes or releases exclusive control of the display.</summary>
    /// <param name="enabled">Whether to take the display.</param>
    /// <returns>Whether the request succeeded.</returns>
    /// <exception cref="ObjectDisposedException">The device has been disposed.</exception>
    /// <remarks>
    /// **Exclusive full screen is a real mode change, unlike a borderless window that merely
    /// covers the screen.** The swap chain owns the output, the display may switch mode, and
    /// presentation skips the desktop compositor.
    ///
    /// **It is allowed to fail, and failure is not an error here.** DXGI returns
    /// DXGI_ERROR_NOT_CURRENTLY_AVAILABLE when another application already holds the output, when
    /// the device is WARP, or when the window is not in a state it will accept — none of which is
    /// a defect in this program. The caller falls back to borderless and says so, because a viewer
    /// that refuses to go full screen at all is worse than one that goes full screen differently.
    /// </remarks>
    public bool SetExclusiveFullScreen(bool enabled)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lock();

        if (IsExclusiveFullScreen == enabled)
        {
            return true;
        }

        // Silk exposes SetFullscreenState on IDXGISwapChain1 rather than on the base interface,
        // so the swap chain is queried for it. Every swap chain created through
        // CreateDeviceAndSwapChain on a DXGI 1.2 runtime supports it; a machine old enough not to
        // is a machine that gets borderless.
        if (_swapChain.QueryInterface(out ComPtr<IDXGISwapChain1> queried) < 0)
        {
            return false;
        }

        // Null output: let DXGI pick the output the window is on, rather than naming one.
        int result = queried.SetFullscreenState(new Silk.NET.Core.Bool32(enabled), (IDXGIOutput*)null);
        queried.Dispose();

        if (result < 0)
        {
            return false;
        }

        IsExclusiveFullScreen = enabled;
        return true;
    }

    /// <summary>Which alternatives a model offers the draw, and which one it was told to show.</summary>
    /// <param name="instance">The model about to be drawn.</param>
    /// <param name="batches">The runs it will draw from.</param>
    /// <remarks>
    /// **The last unmeasured hop in B73.** The model offers four capture-point signs, the demo says
    /// which each point wants, and the packer keeps all four in separate tagged batches — every one
    /// of those was measured and every one was right, while the picture kept showing "?" on all
    /// three points. Three correct measurements only prove the fault is in the hop nobody looked at,
    /// and this is that hop: what the draw call actually receives.
    ///
    /// Reported once per model rather than per frame, because this runs sixty times a second.
    /// </remarks>
    private void ReportBodySelection(ModelInstance instance, IReadOnlyList<WorldBatch> batches)
    {
        // **The guard alone, and keyed on a tuple.** The report's lambdas made the compiler build a
        // closure on EVERY call, and the key was an interpolated string — together 20 MB a second
        // of garbage on f12 for a line that is written once per model.
        if (_reportedBodies.Add((instance.ModelPath, instance.Body, instance.Frame)))
        {
            DescribeBodySelection(instance, batches);
        }
    }

    /// <summary>Writes the once-per-model line <see cref="ReportBodySelection"/> guards.</summary>
    private void DescribeBodySelection(ModelInstance instance, IReadOnlyList<WorldBatch> batches)
    {
        int alternatives = batches
            .Select(batch => batch.BodyModel)
            .Distinct()
            .Count();

        // **Every model, not only the interesting ones.** The first version of this reported only
        // models with a choice to make, and it printed nothing at all for the run — which is the
        // one outcome that cannot be read, because "no model had alternatives" and "the model was
        // never drawn" produce the same silence. Naming everything drawn separates them: if the
        // hologram is absent from this list, the body number was never the problem.
        // **How many batches the body number actually keeps**, which is the question the earlier
        // version of this line could not answer. It reported what was available and not what
        // survived the filter, so a selection that kept everything looked identical to one that
        // kept a third — and "the BLU point draws every beam at once" is exactly that difference.
        //
        // Uses the renderer's own predicate rather than repeating its arithmetic here: a log that
        // computes the answer a second way can disagree with the draw, and then it is evidence
        // about itself.
        int kept = instance.BodyParts is { Count: > 0 } parts
            ? batches.Count(batch => WorldRenderer.Shows(parts, batch.BodyPart, batch.BodyModel, instance.Body))
            : batches.Count;

        // **Which materials the kept batches use, and which pass each lands in.** RED and neutral
        // are right and BLU is not, on one model with the same three meshes per team and a
        // selection measured as keeping three of nine for every one of them — so the difference is
        // ours and it is downstream of the choice. Naming the materials makes red and blue directly
        // comparable, which is the whole value of having a control that works.
        string drawn = _world is null
            ? "no renderer"
            : string.Join(
                ", ",
                batches
                    .Where(batch => instance.BodyParts is not { Count: > 0 } parts ||
                        WorldRenderer.Shows(parts, batch.BodyPart, batch.BodyModel, instance.Body))
                    .Select(batch =>
                        $"{batch.MaterialIndex}:{_world.DescribeMaterial(batch.MaterialIndex)}" +
                        $"/{_world.DescribeTexture(batch.MaterialIndex)}" +
                        $"@{batch.FirstVertex}+{batch.VertexCount}"));

        _render.LogInformation(
            "drawing {Model}: body {Body}, {Parts} parts, drawing {Kept} of {Batches} batches " +
            "spanning {Alternatives} alternatives — kept [{Drawn}]",
            instance.ModelPath,
            instance.Body,
            instance.BodyParts?.Count.ToString(CultureInfo.InvariantCulture) ?? "NO",
            kept,
            batches.Count,
            alternatives,
            drawn);
    }

    /// <summary>Models already reported on, so the log carries one line each.</summary>
    private readonly HashSet<(string Model, int Body, int Frame)> _reportedBodies = [];


    /// <summary>Whether the repeated-model census has been written.</summary>
    private bool _reportedRepeats;

    /// <summary>The volume the draw culls against, or an unbuilt one that culls nothing.</summary>
    /// <remarks>
    /// **Unbuilt until a camera arrives, and unbuilt draws everything.** The safe direction: a
    /// viewer drawing more than it needs is slow, and one drawing nothing is a black screen that
    /// reads as a much deeper fault.
    /// </remarks>
    /// <summary>The view this frame is being drawn through.</summary>
    /// <remarks>
    /// **Exposed so the entity cull uses the SAME frustum as the world cull and the draw** (B254).
    /// Built once in <c>SetCamera</c> from the camera itself; a caller that rebuilt one from the
    /// camera's numbers would be a second derivation, free to disagree
    /// (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#one-camera-or-the-cull-lies`).
    ///
    /// Unbuilt before the first camera is set, and an unbuilt frustum culls nothing.
    /// </remarks>
    public ViewFrustum Frustum => Half.Frustum;

    /// <summary>The main view for <c>ComputePixelWidthOfSphere</c> (B432); null before a camera is set.</summary>
    public Core.Scene.ScreenFadeView? ScreenView => Half.ScreenView;

    /// <inheritdoc/>
    /// <remarks>
    /// **`DrawMonitorPass`'s own refusals, all of them**: `MonitorCamera` is fed and `SetCamera` builds the half's monitor
    /// view before the pose (`UploadCameraOver`), so the answer here is the one the draw of that half will reach.
    /// `cl_drawmonitors` cannot change between the two: settings arrive through the message pump, and pose and draw run
    /// inside one `RenderFrame`.
    /// </remarks>
    public bool DrawsMonitor => DrawMonitors && _world is not null && MonitorCameras.Count > 0;

    /// <summary>The views' leaf lists the scene collates its renderables over (B254, B262).</summary>
    /// <remarks>
    /// The main list is null until a view walk has run, or on a map that cannot be culled — the scene then lists
    /// every leaf and the frustum alone decides. The sky list is the 3D skybox view's, present only when that view
    /// draws (<c>CSkyboxView::DrawInternal</c>, <c>viewrender.cpp:4920-4932</c>).
    /// </remarks>
    public RenderableViews Views
    {
        get
        {
            if (Half.Culling is not { CanCull: true } culling || Half.CulledFor is null)
            {
                return default;
            }

            IReadOnlyList<int>? sky = Half.SkyCamera is not null ? culling.SkyLeaves : null;

            // Each monitor's own list, under its own frustum, when it draws (B711, B715): its renderables are its view's
            // collation. Over its pruned list, as the main view's (`PruneWorldListInfo`, `viewrender.cpp:3539-3582`). Its own
            // water views too, collated before the main view's as they draw (`SetCamera`'s `WaterPlan.Collate`).
            Half.MonitorViews.Clear();

            for (int at = 0; at < Half.MonitorCount; at++)
            {
                MonitorHalf monitor = Half.Monitors[at];

                if (monitor.Collated && monitor.View is { } monitorView && monitor.Cull.Leaves is { } monitorLeaves)
                {
                    Half.MonitorViews.Add(new MonitorRenderableView(
                        MonitorRenderable(monitor.Water.MainPruned?.Leaves ?? monitorLeaves, monitorView, monitor.Frustum),
                        monitor.WaterViews));
                }
            }

            return new RenderableViews(
                Half.Water.MainPruned?.Leaves ?? culling.MainLeaves, sky, Half.SkyFrustum, Half.CollatedWater, Half.MonitorViews,
                sky is not null ? Half.SkyEye : null,
                sky is not null ? Half.SkyView : null);
        }
    }

    /// <summary>A water view's glow-query identity, <see cref="RenderableViews.WaterGlowView"/> (B711).</summary>
    internal static int WaterGlowView(WaterViewKind kind) => RenderableViews.WaterGlowView(kind);

    /// <summary>
    /// The monitor's world list under its own frustum, with the eye its static props fade from and its effects face, its glow
    /// identity and its 1024-square target (B711).
    /// </summary>
    private static RenderableView MonitorRenderable(IReadOnlyList<int> leaves, FreeCamera view, ViewFrustum frustum)
    {
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = view.Basis();

        return new RenderableView(
            leaves, frustum, view.Origin, right, up, forward, view, RenderableViews.MonitorGlowView,
            WorldRenderer.CameraTargetSize);
    }

    /// <summary>
    /// The translucent pass's reusable sort buffer: survivors with their view distance — a model, or a particle effect
    /// (<see cref="_mainPlaced"/>'s index, −1 for a model; B734).
    /// </summary>
    private readonly List<(int Leaf, float Along, (ModelInstance Instance, bool TwoPass, int Effect) Entry)>
        _translucentDraw = [];

    /// <summary>The main view's particle effects, each a translucent renderable of its own with its batches (B734).</summary>
    private readonly PlacedEffects _mainPlaced = new();

    /// <summary>The sorted survivors' leaf places, for the interleave planner.</summary>
    private readonly List<int> _translucentLeaves = [];

    /// <summary>The translucent pass's steps, reused a frame to the next.</summary>
    private readonly List<InterleaveStep> _translucentSteps = [];

    /// <summary>The planner's detail question, bound once so a frame allocates no delegate.</summary>
    private Func<int, bool>? _hasDetailAtPlace;

    /// <summary>Whether a leaf place has detail sprites — <c>ShouldDrawDetailObjectsInLeaf</c> (B434).</summary>
    /// <remarks>
    /// The engine asks whether the leaf lies within <c>cl_detaildist</c> and holds props
    /// (<c>clientleafsystem.cpp:1380</c>); a leaf whose sprites all faded out draws nothing either way, so "has a
    /// sprite this view" draws the same pixels.
    /// </remarks>
    private bool HasDetailAtPlace(int place) =>
        _detailSprites is not null && Drawn.Culling is { } culling && Drawn.Detail.Leaves.Has(culling.LeafAt(Drawn.Water.MainActual(place)));

    /// <summary>The planner's glass question, bound once (B435).</summary>
    private Func<int, bool>? _hasTranslucentAtPlace;

    /// <summary>Whether a leaf place has translucent world surfaces — <c>LeafContainsTranslucentSurfaces</c> (B435).</summary>
    private bool HasTranslucentAtPlace(int place) =>
        Drawn.TranslucentLeaves is { } runs && runs.Leaf(Drawn.Water.MainActual(place)).Count > 0;

    /// <summary>Draws one detail step of the interleave: a leaf's remaining sprites, or those farther than an entity.</summary>
    /// <remarks>
    /// <c>RenderTranslucentDetailObjectsInLeaf</c> (<c>detailobjectsystem.cpp:2633</c>) with the entity's
    /// <c>GetRenderOrigin()</c> (<c>viewrender.cpp:4606</c>) or NULL (<c>:4639</c>); a leaf with no entity draws all
    /// of its sprites (<c>RenderTranslucentDetailObjects</c>, <c>:2394</c>).
    /// </remarks>
    private void DrawDetailStep(InterleaveStep step)
    {
        ViewHalf view = Drawn;

        if (_detailSprites is null || view.Culling is not { } culling || view.WorldCamera is not { } camera)
        {
            return;
        }

        float? nearest = null;
        int place = step.Index;

        if (step.Kind == InterleaveKind.DetailBeyond)
        {
            place = _translucentLeaves[step.Index];

            (ModelInstance instance, bool _, int effect) = _translucentDraw[step.Index].Entry;
            (float minX, float minY, float minZ, float maxX, float maxY, float maxZ) = instance.WorldBounds;

            (float X, float Y, float Z) boxOrEye = WorldSpaceBounds.IsPlaced(instance.WorldBounds)
                ? ((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f)
                : view.TranslucentEye;

            // An effect's render origin is its sort origin (`particles_new.h:224-227`, B734).
            (float x, float y, float z) = effect >= 0
                ? _mainPlaced.Items[effect].Placement.Origin
                : instance.Origin ?? boxOrEye;

            x -= view.TranslucentEye.X;
            y -= view.TranslucentEye.Y;
            z -= view.TranslucentEye.Z;
            nearest = (x * x) + (y * y) + (z * z);
        }

        int leaf = culling.LeafAt(view.Water.MainActual(place));

        // An entity split is one `RenderTranslucentDetailObjectsInLeaf`: the fast lane first (`:2637`), then the ordinary.
        if (step.Kind != InterleaveKind.Detail)
        {
            DrawDetailRun(camera, view.Detail.Leaves.Take(leaf, nearest, fast: true));
        }

        if (step.Kind != InterleaveKind.DetailFast)
        {
            DrawDetailRun(camera, view.Detail.Leaves.Take(leaf, nearest, fast: false));
        }
    }

    /// <summary>Draws one run of uploaded sprite quads.</summary>
    private void DrawDetailRun((float[] Matrix, bool Colours) camera, (int First, int Count) run) =>
        DrawDetailRun(_detailSprites, camera.Matrix, run);

    /// <summary>Draws one run of a sprite buffer's quads through a camera.</summary>
    private void DrawDetailRun(
        DetailSpriteRenderer? sprites, float[] matrix, (int First, int Count) run,
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? fogView = null)
    {
        if (run.Count == 0 || sprites is null)
        {
            return;
        }

        SetGrass(sprites, fogView);
        sprites.Draw(
            _device, _context, matrix,
            run.First * DetailSprites.CornersPerQuad, run.Count * DetailSprites.CornersPerQuad);

        // The sprite pass owns its state; the models' depth state goes back after it, as after a world leaf.
        _context.OMSetDepthStencilState(_depthReadOnly, 0);
    }

    /// <summary>The grass's material, in the fog the sprites of the same view take (<see cref="FogOf"/>, B1109).</summary>
    private void SetGrass(DetailSpriteRenderer sprites, (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? fogView = null)
    {
        (Tf2DemoSalvage.Core.Scene.SceneFog? fog, System.Numerics.Vector3 eye) = FogOf(fogView);
        sprites.SetGrass(fog, eye, _world?.LinearLightScale ?? 1f);
    }

    /// <summary>The fog and eye a view's sprites and grass are drawn under: its own where it names one, else the main view's.</summary>
    private (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, System.Numerics.Vector3 Eye) FogOf(
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? fogView)
    {
        (Tf2DemoSalvage.Core.Scene.SceneFog? fog, (float X, float Y, float Z) eye) =
            fogView ?? (Drawn.Water.WaterMainFog ?? Drawn.Feeds.WorldFog, Drawn.TranslucentEye);

        return (fog, new(eye.X, eye.Y, eye.Z));
    }

    /// <summary>Whether the opaque draw order has been reported.</summary>
    private bool _reportedDrawOrder;

    /// <summary>Whether the world cull has said what it kept, for this map.</summary>
    private bool _reportedWorldCull;

    /// <summary>Says what one view's detail sprite build produced, at most once a second.</summary>
    /// <remarks>
    /// **Rate limited rather than reported once, because the interesting number MOVES.** A count
    /// taken at the first view says nothing about the one that matters — how much of the map's
    /// grass a player standing in a field is looking at — and a line per rebuild would be a line
    /// per camera movement.
    ///
    /// **Reports the value the build RETURNED**, carried here, rather than recomputing anything
    /// from the vertex list (B243). The corner count is the one derived number and it is stated as
    /// what it is: six per quad.
    /// </remarks>
    private void ReportDetailSprites(ViewHalf half, DetailSprites.Frame frame)
    {
        if (!_render.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        long now = Stopwatch.GetTimestamp();

        if (_reportedDetailAt != 0 &&
            now - _reportedDetailAt < Stopwatch.Frequency)
        {
            return;
        }

        _reportedDetailAt = now;

        _render.LogDebug(
            "{Message}",
            $"detail sprites: {frame.Built} quads of {_detailProps.Count} props " +
            $"({frame.Fast} fast, {frame.Aligned} turned toward the eye, {frame.Faded} in view beyond {LiveDetailFade.Distance:0}" +
            $"{(_detailController is null ? string.Empty : ", the map's own")}), " +
            $"{half.Detail.Corners.Count} corners");
    }

    private long _reportedDetailAt;

    /// <summary>Writes, once per map, how much of the world this eye can see.</summary>
    /// <remarks>
    /// **The world cull is even less visible than the model cull, and that is saying something.**
    /// It changes no pixel: the surfaces it removes are ones the depth buffer or the back-face test
    /// would have discarded anyway. Its entire effect is work not done, so nothing that looks at the
    /// output — a screenshot, a pixel assertion, a unit test — can tell whether it ran.
    ///
    /// **The three numbers separate the three ways it can quietly do nothing.** A map with no
    /// visibility data reports that in words rather than looking like a cull that kept everything; a
    /// leaf count equal to the map's total means the frustum or the PVS is inert; and runs equal to
    /// the uploaded batch count means the gather kept every face.
    /// </remarks>
    private void ReportWorldCull(ViewHalf half)
    {
        if (_reportedWorldCull || _world is null)
        {
            return;
        }

        if (half.Culling is not { CanCull: true } culling)
        {
            _reportedWorldCull = true;

            _render.LogInformation(
                "world cull: not available for this map, drawing every batch");

            return;
        }

        if (half.VisibleBatches is not { } visible)
        {
            return;
        }

        _reportedWorldCull = true;

        // **The sky room's share is reported beside the world's, because the two are now separate
        // passes and a silent zero would be indistinguishable from a sky that is never drawn**
        // (B152). `sky area -1` means the map declares no `sky_camera`; `0 runs` from a real area
        // means the room is outside the PVS from here, which is the normal case indoors.
        _render.LogInformation(
            "world cull: {Leaves} of {TotalLeaves} leaves, {Corners} of {TotalCorners} corners, "
            + "{Runs} runs against {Batches} batches, {Unreachable} spans have no leaf and are "
            + "boxed instead; sky area {SkyArea} contributes {SkyRuns} runs, r_3dsky {Setting} "
            + "with {Visible} from the eye",
            culling.LeafCount,
            culling.TotalLeaves,
            culling.Corners.Drawn,
            culling.Corners.Total,
            visible.Count,
            _world.BatchCount,
            culling.UnreachableSpans,
            culling.SkyArea,
            half.SkyBatches.Count,
            _draw3dSky,
            half.SkyVisible);

        // **B262's first number is already reported, by `opaque draw order` below** — "152 of 152
        // models kept". A second line saying the same thing from its own counters is the fault
        // B243 names: two routes to one number, free to disagree. Looked for before adding.
    }

    /// <summary>Whether the viewmodel pass has said where it thinks the eye is (B170).</summary>
    private bool _reportedViewmodelEye;

    /// <summary>Whether the light the viewmodel instances carry has been reported (B170).</summary>
    private bool _reportedViewmodelInstanceLight;

    /// <summary>Every model drawn more than once, with the body number of each instance.</summary>
    /// <param name="models">This frame's instances.</param>
    /// <remarks>
    /// **Because the remaining suspect is a second instance, not a second mesh.** Everything about
    /// the capture point hologram measured symmetric across the three teams — the same three meshes
    /// per alternative, the same three of nine batches kept, and materials classified identically
    /// (two additive and one opaque for each). Nothing our chain does distinguishes BLU, yet BLU is
    /// the one drawing every beam.
    ///
    /// That rules out the shading and leaves the count. Five points on a five-point map should be
    /// five holograms carrying two RED, two BLU and one neutral at the start; anything else — a
    /// duplicate entity, or one point holding two — shows up here and nowhere else.
    /// </remarks>
    private void ReportRepeatedModels(IReadOnlyList<ModelInstance>? models)
    {
        if (_reportedRepeats || models is not { Count: > 0 })
        {
            return;
        }

        _reportedRepeats = true;

        foreach (IGrouping<string, ModelInstance> group in models
            .GroupBy(instance => instance.ModelPath)
            .Where(group => group.Count() > 1))
        {
            _render.LogInformation(
                "census {Model}: {Instances} instances, bodies {Bodies}",
                group.Key,
                group.Count(),
                string.Join(", ", group.Select(instance => instance.Body).Order()));
        }
    }

    /// <summary>
    /// The leaf system for what the scene did NOT collate — detail models, which the engine keeps per leaf too
    /// (<c>m_FirstDetailProp</c>, <c>clientleafsystem.cpp:1720-1750</c>) — or one leaf when the map cannot be culled.
    /// </summary>
    private ClientLeafSystem _leafSystem = OneLeaf();

    /// <summary>Every leaf of a tree, for a frame collated before any view walk has listed leaves.</summary>
    private int[] _everyLeaf = [];

    private static readonly int[] PlaceZero = [0];

    private static ClientLeafSystem OneLeaf() => new(1, static (_, _, into) => into.Add(0));

    /// <summary>Each renderable's handle, by entity, model and occurrence in the frame's list.</summary>
    private readonly Dictionary<(int Entity, string Model, int Occurrence), int> _handleOf = [];

    private readonly Dictionary<(int Entity, string Model), int> _occurrences = [];
    private readonly List<(int Entity, string Model, int Occurrence)> _stale = [];
    private readonly List<int> _seenAt = [];
    private int _collateFrame;

    /// <summary>This frame's instance per handle.</summary>
    private readonly List<ModelInstance> _byHandle = [];

    /// <summary>This frame's classification per handle, asked once at collation.</summary>
    private readonly List<(bool Opaque, bool Translucent, bool TwoPass)> _classOf = [];

    private readonly CollatedRenderables _collated = new();
    private readonly List<ModelInstance> _collatedInstances = [];
    private Func<int, LeafRenderGroup>? _groupOf;

    /// <summary>Registers the frame's renderables and collates the view's leaves — <c>BuildRenderablesList</c> (B262).</summary>
    /// <param name="drawn">The frame's model instances.</param>
    /// <param name="detail">Whether the view collates the map's detail models, each in its lump leaf (B711).</param>
    /// <remarks>
    /// **The scene hands a fresh list each frame, so registration is reconciled against it**: an instance keeps its
    /// handle while its entity, model and occurrence persist, is re-linked only when its box moved
    /// (<c>RenderableChanged</c>), and is removed when it is gone. A seek is therefore just a frame in which many boxes
    /// moved — the index cannot outlive the frame that contradicts it (D131's hazard).
    /// </remarks>
    private void CollateRenderables(IReadOnlyList<ModelInstance> drawn, bool detail)
    {
        _collateFrame++;
        _occurrences.Clear();
        _sceneMain.Clear();
        _sceneSky.Clear();

        foreach (ModelInstance instance in drawn)
        {
            // Posed for a water view alone (B711): neither this view nor the sky draws it.
            if (instance.OutsideMainView)
            {
                continue;
            }

            // **Collated by the scene, before it was posed** (B262): placed, bucketed and in order already.
            if (instance.SizeBucket is not null)
            {
                (instance.InSky ? _sceneSky : _sceneMain).Add(instance);
                continue;
            }

            (int, string) identity = (instance.EntityIndex, instance.ModelPath);
            int occurrence = _occurrences.GetValueOrDefault(identity);
            _occurrences[identity] = occurrence + 1;

            if (_handleOf.TryGetValue((instance.EntityIndex, instance.ModelPath, occurrence), out int handle))
            {
                _leafSystem.RenderableChanged(handle, instance.WorldBounds);
            }
            else
            {
                handle = _leafSystem.AddRenderable(instance.WorldBounds);
                _handleOf[(instance.EntityIndex, instance.ModelPath, occurrence)] = handle;
            }

            while (_byHandle.Count <= handle)
            {
                _byHandle.Add(default);
                _classOf.Add(default);
                _seenAt.Add(0);
            }

            _byHandle[handle] = instance;
            _seenAt[handle] = _collateFrame;
        }

        _stale.Clear();

        foreach (KeyValuePair<(int Entity, string Model, int Occurrence), int> entry in _handleOf)
        {
            if (_seenAt[entry.Value] != _collateFrame)
            {
                _stale.Add(entry.Key);
            }
        }

        foreach ((int Entity, string Model, int Occurrence) key in _stale)
        {
            _leafSystem.RemoveRenderable(_handleOf[key]);
            _handleOf.Remove(key);
        }

        _leafSystem.PreRender();

        // **The view's leaf list**; before any walk has listed leaves, every leaf, so nothing is lost to a frame drawn
        // ahead of its camera. A map that cannot be culled has the one leaf.
        IReadOnlyList<int> leaves = PlaceZero;

        if (_everyLeaf.Length > 0)
        {
            // The half being drawn: collation runs inside the draw (step 3).
            // The main view's pruned list when it has one (B711), so a detail model's place is the scene's place.
            leaves = Drawn.Culling is { MainLeaves.Count: > 0 } culling ? culling.MainLeaves : _everyLeaf;

            if (Drawn.Water.MainPruned is { } pruned)
            {
                leaves = pruned.Leaves;
            }
        }

        _leafSystem.BuildRenderablesList(leaves, Drawn.Frustum, _groupOf ??= GroupOf, _collated);

        File(_sceneMain, _opaqueDraw, _translucentEntries, _collated, detail ? DetailModelsIn(Drawn.Detail, leaves) : null);

        // The 3D sky view's own detail models, from its own build around the sky camera, over its own leaves (B711).
        File(
            _sceneSky, _skyOpaque, _skyTranslucent, collated: null,
            detail && Drawn.SkyView is not null && Drawn.Culling?.SkyLeaves is { Count: > 0 } skyLeaves
                ? DetailModelsIn(Drawn.SkyDetail, skyLeaves)
                : null);

        // The report's alone, and it is written once.
        if (!_reportedDrawOrder)
        {
            KeptOnce(_opaqueDraw, _translucentEntries, instance => Classify(instance).Translucent, _collatedInstances);
        }
    }

    /// <summary>Every instance the view kept, one in both lists counted once: in halves or whole twice (B1206).</summary>
    /// <param name="opaque">The opaque groups.</param>
    /// <param name="translucent">The translucent entries.</param>
    /// <param name="joinsTranslucent">Whether an instance is in the translucent list.</param>
    /// <param name="into">Filled; cleared first.</param>
    internal static void KeptOnce(
        IEnumerable<List<(int Place, ModelInstance Instance, bool TwoPass)>> opaque,
        List<(int Place, ModelInstance Instance, bool TwoPass)> translucent,
        Predicate<ModelInstance> joinsTranslucent,
        List<ModelInstance> into)
    {
        into.Clear();
        into.AddRange(opaque.SelectMany(static bucket => bucket).Select(static entry => entry.Instance).Where(instance => !joinsTranslucent(instance)));
        into.AddRange(translucent.Select(static entry => entry.Instance));
    }

    private readonly TranslucencyCache _translucency = new();

    private readonly List<ModelInstance> _sceneMain = [];
    private readonly List<ModelInstance> _sceneSky = [];

    /// <summary>The main view's opaque groups, biggest bucket first, each in collation order.</summary>
    private readonly List<(int Place, ModelInstance Instance, bool TwoPass)>[] _opaqueDraw = [[], [], [], []];

    /// <summary>The main view's translucent entries with their leaf places, unsorted.</summary>
    private readonly List<(int Place, ModelInstance Instance, bool TwoPass)> _translucentEntries = [];

    private readonly List<(int Place, ModelInstance Instance, bool TwoPass)>[] _skyOpaque = [[], [], [], []];
    private readonly List<(int Place, ModelInstance Instance, bool TwoPass)> _skyTranslucent = [];
    private readonly List<(int Place, ModelInstance Instance, bool TwoPass)> _merging = [];

    /// <summary>Files the scene's collated instances into render groups, with the device's own collation merged in.</summary>
    /// <param name="scene">The scene's instances for one view, in collation order.</param>
    /// <param name="opaque">The view's opaque groups; cleared here.</param>
    /// <param name="translucent">The view's translucent entries; cleared here.</param>
    /// <param name="collated">
    /// The view's renderables the device's own leaf system collated (those the scene did not place), or null for none.
    /// </param>
    /// <param name="detailModels">The view's detail models by place, from <see cref="CollateDetailModels"/>; null for none.</param>
    /// <remarks>
    /// **The group is the one thing the scene could not decide** — it needs the materials — so it is asked here, once
    /// per instance, through the cached classification (<see cref="Classify"/>). The rest is
    /// <c>CollateRenderablesInLeaf</c>'s filing (<c>clientleafsystem.cpp:1678-1715</c>): an opaque renderable to its
    /// size bucket, a translucent one to the translucent list, a two-pass one to both, its opaque half in
    /// <c>RENDER_GROUP_OPAQUE_ENTITY</c>, the last bucket. The device-collated renderables and the detail models arrive in
    /// the same leaf order and are merged by place — at one place, the leaf's renderables before its detail props, which
    /// is the order <c>CollateRenderablesInLeaf</c> appends them in (<c>:1583</c> then <c>:1720</c>).
    /// </remarks>
    private void File(
        List<ModelInstance> scene,
        List<(int Place, ModelInstance Instance, bool TwoPass)>[] opaque,
        List<(int Place, ModelInstance Instance, bool TwoPass)> translucent,
        CollatedRenderables? collated,
        List<(int Place, ModelInstance Model)>? detailModels = null)
    {
        foreach (List<(int, ModelInstance, bool)> bucket in opaque)
        {
            bucket.Clear();
        }

        translucent.Clear();

        foreach (ModelInstance instance in scene)
        {
            (bool joinsOpaque, bool joinsTranslucent, bool twoPass) = Classify(instance);

            if (joinsTranslucent)
            {
                translucent.Add((instance.LeafPlace, instance, twoPass));
            }

            if (joinsOpaque)
            {
                int bucket = joinsTranslucent ? ClientLeafSystem.BucketCount - 1 : instance.SizeBucket ?? ClientLeafSystem.BucketCount - 1;

                opaque[bucket].Add((instance.LeafPlace, instance, twoPass));
            }
        }

        if (collated is not null)
        {
            for (int bucket = 0; bucket < ClientLeafSystem.BucketCount; bucket++)
            {
                MergeByPlace(opaque[bucket], collated.Opaque(bucket), handle => (_byHandle[handle], _classOf[handle].TwoPass));
            }

            foreach ((int handle, int place, bool _) in collated.Translucent)
            {
                translucent.Add((place, _byHandle[handle], _classOf[handle].TwoPass));
            }
        }

        if (detailModels is null || detailModels.Count == 0)
        {
            return;
        }

        // **The leaf's detail models after its renderables** (`clientleafsystem.cpp:1718-1751`): one transparent while
        // mid-fade or by its model joins the translucent list, if its blend is above nought; any other the opaque entity
        // group, the last bucket.
        _detailOpaque.Clear();
        _detailOpaqueModels.Clear();

        foreach ((int place, ModelInstance model) in detailModels)
        {
            if (model.Alpha == 0)
            {
                continue;
            }

            (bool _, bool joinsTranslucent, bool _) = Classify(model);

            if (joinsTranslucent || model.Alpha < byte.MaxValue)
            {
                translucent.Add((place, model, false));
            }
            else
            {
                _detailOpaque.Add((_detailOpaqueModels.Count, place));
                _detailOpaqueModels.Add(model);
            }
        }

        MergeByPlace(opaque[ClientLeafSystem.BucketCount - 1], _detailOpaque, at => (_detailOpaqueModels[at], false));
        _detailOpaqueModels.Clear();
    }

    /// <summary>
    /// A view's detail models by place: each listed leaf's own, in build order (`CollateRenderablesInLeaf`,
    /// `clientleafsystem.cpp:1718-1751`, B711).
    /// </summary>
    /// <param name="leaves">The view's leaves, in list order.</param>
    /// <param name="byLeaf">The build's models by their lump leaf, as indices into the build.</param>
    /// <param name="count">How many models the build holds.</param>
    /// <param name="everyAtZero">A map without a tree: one place holds every model.</param>
    /// <param name="into">Filled with each model's place and index.</param>
    internal static void CollateDetailModels(
        IReadOnlyList<int> leaves, IReadOnlyDictionary<int, List<int>> byLeaf, int count, bool everyAtZero,
        List<(int Place, int Index)> into)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        ArgumentNullException.ThrowIfNull(byLeaf);
        ArgumentNullException.ThrowIfNull(into);

        into.Clear();

        if (everyAtZero)
        {
            for (int index = 0; index < count; index++)
            {
                into.Add((0, index));
            }

            return;
        }

        for (int place = 0; place < leaves.Count; place++)
        {
            if (byLeaf.TryGetValue(leaves[place], out List<int>? models))
            {
                foreach (int index in models)
                {
                    into.Add((place, index));
                }
            }
        }
    }

    private readonly List<(int Place, int Index)> _detailPlaces = [];
    private readonly List<(int Place, ModelInstance Model)> _detailByPlace = [];

    /// <summary>A view's detail models from a half's build, by place over the view's leaves (B711); reused, so read at once.</summary>
    /// <param name="build">The detail build the view collates: its own, or its camera's (a water view's).</param>
    /// <param name="leaves">The view's leaves.</param>
    /// <param name="eye">
    /// The view's origin when it is not the one the build was made from (the reflection's mirrored eye): each model is
    /// faded and turned from it, as that view's own build would (<see cref="DetailModels.ForView"/>); null keeps them.
    /// </param>
    private List<(int Place, ModelInstance Model)> DetailModelsIn(
        DetailBuild build, IReadOnlyList<int> leaves, (float X, float Y, float Z)? eye = null)
    {
        CollateDetailModels(
            leaves, build.ByLeaf, build.Instances.Count, everyAtZero: _everyLeaf.Length == 0, _detailPlaces);

        _detailByPlace.Clear();

        DetailFade fade = DetailFade.For(LiveDetailFade.Distance, LiveDetailFade.Fade, DetailFovFactor);

        foreach ((int place, int index) in _detailPlaces)
        {
            ModelInstance model = build.Instances[index];
            int source = build.Props[index];

            if (eye is { } from && source >= 0 && source < _detailProps.Count)
            {
                BspDetailProp prop = _detailProps[source];
                (byte alpha, (float pitch, float yaw, float roll)) = DetailModels.ForView(prop, from, fade);

                // `CDetailModel::DrawModel` returns for nought, and the collation adds no blend of nought (`:1734`).
                if (alpha == 0)
                {
                    continue;
                }

                model = model with { Alpha = alpha };

                // A screen-aligned model turns to this view's eye (`ComputeAngles`); any other keeps the lump's angles.
                if (prop.Orientation is 1 or 2)
                {
                    model = model with
                    {
                        Matrix = new PropTransform(prop.Origin.X, prop.Origin.Y, prop.Origin.Z, pitch, yaw, roll, 1f).ToMatrix(),
                    };
                }
            }

            _detailByPlace.Add((place, model));
        }

        return _detailByPlace;
    }

    /// <summary>A view's opaque detail models by place, each handle an index into <see cref="_detailOpaqueModels"/>; reused.</summary>
    private readonly List<(int Handle, int Place)> _detailOpaque = [];
    private readonly List<ModelInstance> _detailOpaqueModels = [];

    /// <summary>
    /// Merges a view's later-collated entries into a filed group by place: at one place the group's own first, as
    /// <c>CollateRenderablesInLeaf</c> appends a leaf's renderables before its detail props (<c>:1583</c> then <c>:1720</c>).
    /// </summary>
    private void MergeByPlace(
        List<(int Place, ModelInstance Instance, bool TwoPass)> filed,
        IReadOnlyList<(int Handle, int Place)> later,
        Func<int, (ModelInstance Instance, bool TwoPass)> entry)
    {
        if (later.Count == 0)
        {
            return;
        }

        _merging.Clear();
        _merging.AddRange(filed);
        filed.Clear();

        int at = 0;

        foreach ((int handle, int place) in later)
        {
            while (at < _merging.Count && _merging[at].Place <= place)
            {
                filed.Add(_merging[at++]);
            }

            (ModelInstance instance, bool twoPass) = entry(handle);
            filed.Add((place, instance, twoPass));
        }

        while (at < _merging.Count)
        {
            filed.Add(_merging[at++]);
        }
    }

    /// <summary>The sky view's entities: its opaque groups biggest first, then its translucent back to front.</summary>
    /// <remarks>
    /// <c>CSkyboxView::DrawInternal</c> (<c>viewrender.cpp:4929-4932</c>) through the sky camera, which is bound. The
    /// translucent entries are sorted per leaf along the sky eye's axis (<c>SortEntities</c>, <c>:1758</c>) and walked
    /// backwards; the sky room's own translucent world is not interleaved with them here.
    /// </remarks>
    private void DrawSkyRenderables()
    {
        DrawOpaqueGroups(_skyOpaque);

        ViewHalf view = Drawn;

        // Its opaque sprites and rope cache, closing its `DrawOpaqueRenderables` (B734).
        DrawOpaqueParticles(
            _skyPlaced, view.SkyCamera, new WaterFrameTarget(_backBufferView, _depthView, _width, _height),
            (SkyEffectFog, view.SkyEye));

        // **Its translucent pass interleaved over its own world list** (B711): `DrawTranslucentRenderables( true, false )`
        // walks the sky's leaves back to front, each leaf's translucent surfaces, then its entities and detail props
        // (`viewrender.cpp:4932`, `:4547-4701`), through the sky camera, with the sky's runs installed by the caller.
        if (view.SkyLists is { Translucent: not null } && view.Culling?.SkyLeaves is { Count: > 0 } skyLeaves &&
            view.SkyCamera is { } skyMatrix)
        {
            _waterTranslucentDraw.Clear();
            _waterSkipsFrameBuffer = false;
            SortTranslucent(
                _skyTranslucent, _waterTranslucentDraw, view.SkyEye, view.TranslucentForward, _skyPlaced, skyLeaves.Count);

            // Its effects in its own walk (B734), a refracting one copying the frame as the sky's sprites do.
            DrawInterleavedTranslucent(new SubViewDraw(
                null,
                [],
                new RenderableView(skyLeaves, view.SkyFrustum, view.SkyEye, Forward: view.TranslucentForward),
                skyMatrix,
                view.SkyDetail,
                null,
                IdentityPlaces(skyLeaves.Count),
                view.SkyDetail.Leaves,
                _skyDetail.Buffer,
                WaterTarget: false,
                _skyPlaced,
                new WaterFrameTarget(_backBufferView, _depthView, _width, _height),
                (SkyEffectFog, view.SkyEye)));

            WorldRenderer.ResetBlend(_context);
            _context.OMSetDepthStencilState(_depthOn, 0);
            return;
        }

        if (_skyTranslucent.Count == 0 && _skyPlaced.Used == 0 && _skyPlaced.IgnoringDepthUsed == 0)
        {
            return;
        }

        SortTranslucent(_skyTranslucent, _skyTranslucentDraw, view.SkyEye, view.TranslucentForward, _skyPlaced);
        _context.OMSetDepthStencilState(_depthReadOnly, 0);

        for (int at = _skyTranslucentDraw.Count; --at >= 0;)
        {
            (ModelInstance instance, bool twoPass, int effect) = _skyTranslucentDraw[at].Entry;

            if (effect >= 0)
            {
                DrawEffectEntry(
                    _skyPlaced, effect, view.SkyCamera, new WaterFrameTarget(_backBufferView, _depthView, _width, _height),
                    (SkyEffectFog, view.SkyEye));
                continue;
            }

            DrawTranslucentEntry((instance, twoPass));
        }

        // Its no-Z pass after the walk (B734).
        DrawIgnoringDepth(
            _skyPlaced, view.SkyEye, view.TranslucentForward, 0, view.SkyCamera,
            new WaterFrameTarget(_backBufferView, _depthView, _width, _height), (SkyEffectFog, view.SkyEye));

        WorldRenderer.ResetBlend(_context);
        _context.OMSetDepthStencilState(_depthOn, 0);
    }

    /// <summary>A view's opaque groups, biggest bucket first, each in collation order — <c>DrawOpaqueRenderables</c>.</summary>
    /// <param name="opaque">The view's groups.</param>
    private void DrawOpaqueGroups(List<(int Place, ModelInstance Instance, bool TwoPass)>[] opaque)
    {
        for (int bucket = 0; bucket < ClientLeafSystem.BucketCount; bucket++)
        {
            foreach ((int _, ModelInstance instance, bool twoPass) in opaque[bucket])
            {
                DrawOpaqueRenderable(instance, twoPass);
            }
        }
    }

    /// <summary>
    /// A view's translucent entries sorted per leaf along its axis (<c>SortEntities</c>, <c>clientleafsystem.cpp:1758</c>),
    /// leaves in list order: walked backwards to draw (<c>viewrender.cpp:4577</c>).
    /// </summary>
    /// <remarks>
    /// **The view's particle effects join the same sort** (B734): each is a `RENDER_GROUP_TRANSLUCENT_ENTITY` renderable of the
    /// view's collation (`clientleafsystem.cpp:651`), keyed by its box centre. A place past the view's list (the two gates
    /// disagreeing for a frame) draws at its last leaf.
    /// </remarks>
    private static void SortTranslucent(
        List<(int Place, ModelInstance Instance, bool TwoPass)> translucent,
        List<(int Leaf, float Along, (ModelInstance Instance, bool TwoPass, int Effect) Entry)> sorted,
        (float X, float Y, float Z) eye,
        (float X, float Y, float Z) forward,
        PlacedEffects? effects = null,
        int leaves = 0)
    {
        sorted.Clear();

        foreach ((int place, ModelInstance instance, bool twoPass) in translucent)
        {
            sorted.Add((place, TranslucentOrder.Along(instance, eye, forward), (instance, twoPass, -1)));
        }

        for (int effect = 0; effect < (effects?.Used ?? 0); effect++)
        {
            TranslucentPlacement placed = effects!.Items[effect].Placement;

            sorted.Add((
                leaves == 0 ? 0 : Math.Clamp(placed.Place, 0, leaves - 1),
                TranslucentOrder.Along(placed.Centre, eye, forward),
                (default, false, effect)));
        }

        TranslucentOrder.Sort(sorted);
    }

    /// <summary>
    /// One of a view's particle effects, whole, in its translucent walk (B734): `DrawModel( STUDIO_RENDER | STUDIO_TRANSPARENCY )`
    /// (`particles_new.cpp:509-601`). A refracting one copies the view's frame where it has one and is skipped where it has
    /// none, as a water target skips a renderable that reads the frame buffer (`viewrender.cpp:4614-4617`).
    /// </summary>
    private void DrawEffectEntry(
        PlacedEffects? effects,
        int effect,
        float[]? matrix,
        WaterFrameTarget? frame,
        (Tf2DemoSalvage.Core.Scene.SceneFog? Fog, (float X, float Y, float Z) Eye)? refract)
    {
        if (effects is null || matrix is null || effect < 0 || effect >= effects.Used)
        {
            return;
        }

        DrawParticleBatches(effects.Items[effect].Batches, matrix, frame, refract, oneEffect: true);
        _context.OMSetDepthStencilState(_depthReadOnly, 0);
    }

    /// <summary>A sub-view's translucent entry: a model through <see cref="DrawWaterTranslucentEntry"/>, or one of its effects.</summary>
    private void DrawSubViewEntry(in SubViewDraw draw, (ModelInstance Instance, bool TwoPass, int Effect) entry)
    {
        if (entry.Effect >= 0)
        {
            DrawEffectEntry(draw.Effects, entry.Effect, draw.Matrix, draw.EffectFrame, draw.EffectRefract);
            return;
        }

        DrawWaterTranslucentEntry((entry.Instance, entry.TwoPass));
    }

    /// <summary>One translucent renderable, then the decals a fading static prop keeps (B642).</summary>
    private void DrawTranslucentEntry((ModelInstance Instance, bool TwoPass) entry)
    {
        DrawInstance(entry.Instance, entry.TwoPass ? ModelPass.TranslucentOnly : ModelPass.EntireModel);

        if (ModelDecals.DrawsAfterTranslucent(entry.Instance, entry.TwoPass))
        {
            DrawDecalsOf(entry.Instance, _depthReadOnly);
        }
    }

    private readonly List<(int Leaf, float Along, (ModelInstance Instance, bool TwoPass, int Effect) Entry)> _skyTranslucentDraw = [];

    /// <summary>Draws one collated opaque renderable, then its decals.</summary>
    /// <param name="instance">The renderable.</param>
    /// <param name="twoPass">Whether only its solid half draws here — classified once at collation (RenderGroups).</param>
    private void DrawOpaqueRenderable(ModelInstance instance, bool twoPass)
    {
        if (_world is null)
        {
            return;
        }

        SubmitSpans.Restart();
        ReportBodySelection(instance, _world.ModelBatches(instance.ModelPath, instance.Frame));
        SubmitSpans.Lap(SubmitSpan.Renderable);

        DrawInstance(instance, twoPass ? ModelPass.OpaqueOnly : ModelPass.EntireModel);

        // **Its decals straight after it, with its bones still bound** — `CStudioRender::DrawModel` draws a
        // model's decal meshes after its own (B415).
        SubmitSpans.Restart();
        DrawDecalsOf(instance, _depthOn);
        SubmitSpans.Lap(SubmitSpan.Renderable, counted: false);
    }

    /// <summary>Draws a renderable's model decals after it, a static prop's included, under their light (B642).</summary>
    /// <param name="instance">The renderable just drawn.</param>
    /// <param name="depth">The depth state its pass goes back to.</param>
    /// <remarks>
    /// **A static prop's decals draw here too, not in the world decal pass**: that routing (B421) dates from when static
    /// props were baked into the world's vertices, and every one is a model draw since B426. **The light is the
    /// engine's**: an entity's decals are lit as the model is, and a colour-mesh static prop's by the full state at its
    /// lighting origin (<see cref="ModelInstance.DecalLight"/>, `engine.dll` `0x1800f1bd0`, `0x1800eb5e0`).
    /// </remarks>
    private void DrawDecalsOf(ModelInstance instance, ComPtr<ID3D11DepthStencilState> depth)
    {
        if (_world is null || instance.Decals is not { } decals)
        {
            return;
        }

        (AmbientCube? light, SunLight? sun, IReadOnlyList<LocalLight>? locals, bool decalLit) =
            ModelDecals.LightFor(instance);

        _world.DrawModelDecals(
            _device, _context, decals.Vertices, decals.Batches, instance.Bones?.Count ?? 0, light, sun, locals,
            ModelDecals.PlacementFor(instance));
        _context.OMSetDepthStencilState(depth, 0);

        ReportFirstDecalLight(ModelDecals.SourceOf(instance, decalLit), instance.EntityIndex, decals.Batches[0].MaterialIndex, light);
    }

    /// <summary>The <see cref="DecalLightSource"/> kinds whose first draw has been logged.</summary>
    private readonly bool[] _reportedDecalLight = new bool[Enum.GetValues<DecalLightSource>().Length];

    /// <summary>
    /// Logs the first static prop decal drawn under each kind of light (B642): its decal light, a bump-mapped prop's own
    /// full state (right), or a colour-mesh prop's own light (the defect, worded as one).
    /// </summary>
    private void ReportFirstDecalLight(DecalLightSource source, int entity, int material, AmbientCube? light)
    {
        if (source == DecalLightSource.Entity || _reportedDecalLight[(int)source])
        {
            return;
        }

        _reportedDecalLight[(int)source] = true;

        string kind = source switch
        {
            DecalLightSource.DecalLight => "under its decal light",
            DecalLightSource.OwnFullState => "under a bump-mapped prop's own light, its full state",
            _ => "under the FALLBACK, a colour-mesh prop's own flags-6 light: a defect",
        };

        string cube = light is { } lit
            ? string.Create(CultureInfo.InvariantCulture, $", +z {lit.PositiveZ.Red:0.###} {lit.PositiveZ.Green:0.###} {lit.PositiveZ.Blue:0.###}")
            : ", no cube (the texel)";

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _render.LogInformation(
            "{Message}",
            string.Create(CultureInfo.InvariantCulture, $"first static prop decal drawn {kind}: entity {entity}, material {material}{cube}"));
    }

    /// <summary>The render group collation asks for — <see cref="Classify"/>, once per collated renderable.</summary>
    private LeafRenderGroup GroupOf(int handle)
    {
        (bool opaque, bool translucent, bool twoPass) classified = Classify(_byHandle[handle]);

        _classOf[handle] = classified;

        return classified switch
        {
            (true, true, _) => LeafRenderGroup.TwoPass,
            (_, true, _) => LeafRenderGroup.Translucent,
            (true, _, _) => LeafRenderGroup.Opaque,
            _ => LeafRenderGroup.None,
        };
    }

    /// <summary>Which render lists a model joins, and whether it is drawn in halves.</summary>
    /// <param name="instance">The model about to be drawn.</param>
    /// <returns>Whether it joins the opaque pass, the translucent pass, and whether it is split.</returns>
    /// <remarks>
    /// **<c>GetRenderGroup</c> then <c>SetRenderGroup</c> then <c>CollateRenderablesInLeaf</c>**, in
    /// that order and with those responsibilities — see <see cref="RenderGroups"/>, which is where
    /// the transcription and its citations live. Nothing is decided here; this is the wiring that
    /// asks.
    ///
    /// **What it replaced was every model drawn twice**, once filtered to its opaque materials and
    /// once to its blended ones, with nothing asking whether the engine would have split it. A
    /// model with no blended material was still walked in the translucent pass, batch by batch, to
    /// draw nothing.
    ///
    /// **A model attached to an item is asked as the item**, inside whose draw it is drawn (<see cref="ModelInstance.DrawnInside"/>).
    /// </remarks>
    internal (bool Opaque, bool Translucent, bool TwoPass) Classify(ModelInstance instance)
    {
        if (_world is null)
        {
            return (true, false, false);
        }

        // **The model's flag, asked once at its default skin and body** (B262) — see TranslucencyCache. The alpha
        // and render mode below are applied every frame, as ComputeFxBlend → GetRenderGroup does.
        string listed = instance.DrawnInside?.ModelPath ?? instance.ModelPath;
        IReadOnlyList<(int Base, int Count)>? bodyParts = instance.DrawnInside is { } item ? item.BodyParts : instance.BodyParts;
        bool translucent = _translucency.For(
            listed,
            (World: _world, Path: listed, instance.Frame, BodyParts: bodyParts),
            static asked => asked.World.IsTranslucent(asked.World.ModelBatches(asked.Path, asked.Frame), null, asked.BodyParts, 0));

        // **The alpha and the render mode are real now** (B221). These were `FullyOpaque` and
        // `Normal` from every caller because nothing decoded `m_clrRender`, `m_nRenderFX` or
        // `m_nRenderMode`; `EntityModels` runs `C_BaseEntity::ComputeFxBlend` per entity per frame
        // and the answer arrives on the instance.
        // **A cloaking material is translucent for the frame** — the shader's `IsTranslucent` answers true while
        // `$cloakfactor` is strictly inside (0, 1) — so a cloaking spy sorts with the translucent renderables, and its
        // copy of the frame holds everything opaque behind it.
        RenderGroup requested = RenderGroups.For(
            translucent || instance.Cloak.Cloaking, instance.TwoPass, isBrushModel: false, instance.Alpha, instance.RenderMode);

        (RenderGroup stored, bool twoPass) = RenderGroups.Store(requested);

        // **The same alpha, not `FullyOpaque` again.** `Lists` drops an invisible renderable
        // entirely — "Don't need to sort invisible stuff" — and 118 entities in a real match are
        // `kRenderNone`, which the engine does not draw at all.
        (bool opaque, bool blended) = RenderGroups.Lists(stored, twoPass, instance.Alpha);

        // **Logged when it CHANGES, not once per model, and the difference is the whole point.**
        // The symptom this was added for is a weapon that draws sometimes and not others, reported
        // around the moments a weapon's animation changes — so the question is not "what group is
        // this model in" but "did it move". A once-per-model line answers the first and is blind to
        // the second; a per-frame line buries it at sixty a second.
        //
        // The frame is carried because it is the input that varies: `Classify` resolves batches
        // through `ModelBatches(path, frame)`, so a model whose frame selects different batches can
        // legitimately classify differently from one frame to the next.
        // **Says when an entity is drawn at anything other than full alpha, once per model** (B221).
        // Without it "the fade path is wired" is unfalsifiable from a run: the classification line
        // below reports the GROUP, and a model can be opaque-grouped at alpha 200 exactly as it is
        // at 255. Guarded on the work as well as the write, and reported through `_faded` so a
        // model that fades every frame writes one line rather than sixty a second.
        if (instance.Alpha != RenderGroups.FullyOpaque &&
            _render.IsEnabled(LogLevel.Debug) &&
            _faded.Add(instance.ModelPath))
        {
            _render.LogDebug(
                "{Message}",
                $"{System.IO.Path.GetFileNameWithoutExtension(instance.ModelPath)} drawn at alpha " +
                $"{instance.Alpha} of 255, render mode {instance.RenderMode}, group {requested}");
        }

        // **The model AND the entity, because a diagnostic that cannot tell two lockers apart reports
        // a flip that never happened** (B356). An unidentified instance carries −1, which groups
        // every hand-built one together — that is the same fault one value along, and it is why the
        // path stays in the key rather than being replaced by the index.
        (string Model, int Entity) key = (instance.ModelPath, instance.EntityIndex);

        _classified.TryGetValue(
            key,
            out (RenderGroup Group, bool Opaque, bool Translucent, int Reported) was);

        bool moved = was.Group != requested || was.Opaque != opaque || was.Translucent != blended;

        // **Rate limited, because the cap this comment described was never written** (B355). A
        // model that alternates every frame is exactly the case worth seeing and exactly the case
        // that writes sixty lines a second — and `Reported` below was incremented and never read,
        // so nothing bounded it. Measured on one two-minute UI run: `_locker` alone wrote 11,576
        // lines, 5,788 in each direction.
        //
        // **A rate limit rather than a count**, per `DrawTally.Report`'s rule — *"A change guard
        // against a value that oscillates is not a guard. Paired with a rate limit"* — and because
        // a budget spent in the first second is silent for the run where the flip starts late.
        //
        // **Two instances of one model no longer share a slot** (B356). This was keyed by MODEL PATH
        // while `Frame` is the input the comment above names as the one that varies, so a map with
        // two resupply lockers at different animation frames reported a change on every draw:
        // measured, `_locker` alone wrote 11,576 lines on one two-minute run, 5,788 in each
        // direction, and not one of them was a model changing its mind. The rate limit bounded that
        // noise without answering the question; the entity index answers it.
        long now = Stopwatch.GetTimestamp();

        _classifiedAt.TryGetValue(key, out long lastAt);

        if (moved && _classified.ContainsKey(key) &&
            now - lastAt >= Stopwatch.Frequency &&
            _render.IsEnabled(LogLevel.Debug))
        {
            _classifiedAt[key] = now;

            _render.LogDebug(
                "{Message}",
                $"{System.IO.Path.GetFileNameWithoutExtension(instance.ModelPath)} " +
                $"(entity {instance.EntityIndex.ToString(CultureInfo.InvariantCulture)}) changed " +
                $"render group: {was.Group} (opaque {was.Opaque}, translucent {was.Translucent}) -> " +
                $"{requested} (opaque {opaque}, translucent {blended}) at frame {instance.Frame}");
        }

        _classified[key] =
            (requested, opaque, blended, moved ? was.Reported + 1 : was.Reported);

        return (opaque, blended, RenderGroups.DrawnInHalves(opaque, blended, instance.Follows));
    }

    /// <summary>How many viewmodels the last frame drew: −1 for no pass at all.</summary>
    private int _viewmodelsDrawn = -2;

    /// <summary>Whether the viewmodel camera's matrix was last seen non-finite.</summary>
    private bool _viewmodelCameraBroken;

    /// <summary>Reports a viewmodel whose bones stop describing a pose, and when they recover.</summary>
    /// <param name="instance">The viewmodel about to be drawn.</param>
    /// <param name="arms">The first viewmodel prop, which the weapon is merged onto.</param>
    /// <remarks>
    /// **Three ways a bone can fail to place anything, and they are not the same fault.** A matrix of
    /// all zeros collapses its vertices onto the model origin; a non-finite one sends them nowhere
    /// the rasteriser will accept; and a zero-length basis flattens the model into a plane. All
    /// three draw perfectly and cover no pixels, which is indistinguishable on screen from a model
    /// that was never submitted — the difference this whole search has turned on.
    ///
    /// **Reported on CHANGE only.** A weapon that is fine for a minute and wrong for four frames
    /// writes two lines; a weapon that is always wrong writes one. Neither writes per frame.
    /// </remarks>
    private void ReportBonesIfDegenerate(ModelInstance instance, ModelInstance arms)
    {
        int bad = 0;

        // The span the bones cover, which is what says whether the model has any SIZE. A matrix can
        // be finite and non-zero and still collapse its vertices, so "not degenerate" is not the
        // same claim as "occupies space" — the first version of this checked only the first and is
        // why a confirmed reproduction came back clean.
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        if (instance.Bones is { Count: > 0 } bones)
        {
            foreach (float[] bone in bones)
            {
                bool finite = true;
                bool anySet = false;

                foreach (float value in bone)
                {
                    finite &= float.IsFinite(value);
                    anySet |= value != 0f;
                }

                // **A basis row of zero length flattens the model onto a plane or a point**, and
                // every value in it is a perfectly ordinary finite number. Rows 0, 1 and 2 of a
                // 3x4 row-major matrix are the axes; index 3, 7, 11 are the translation.
                bool collapsed = false;

                if (finite && bone.Length >= 12)
                {
                    for (int row = 0; row < 3; row++)
                    {
                        float a = bone[(row * 4) + 0];
                        float b = bone[(row * 4) + 1];
                        float c = bone[(row * 4) + 2];

                        collapsed |= (a * a) + (b * b) + (c * c) < 1e-8f;
                    }
                }

                if (!finite || !anySet || collapsed)
                {
                    bad++;
                }

                if (finite && bone.Length >= 12)
                {
                    minX = MathF.Min(minX, bone[3]);
                    maxX = MathF.Max(maxX, bone[3]);
                    minY = MathF.Min(minY, bone[7]);
                    maxY = MathF.Max(maxY, bone[7]);
                    minZ = MathF.Min(minZ, bone[11]);
                    maxZ = MathF.Max(maxZ, bone[11]);
                }
            }
        }

        // **Bucketed rather than reported raw, because a viewmodel's bones move every frame.** What
        // is wanted is not the number but whether it left the band a drawable weapon lives in: a
        // span of nought is a model collapsed to a point, and a huge one is a model whose bones have
        // been scattered. Anything between is ordinary and says nothing.
        float span = maxX < minX
            ? 0f
            : MathF.Max(maxX - minX, MathF.Max(maxY - minY, maxZ - minZ));

        string band = span switch
        {
            < 0.01f => "COLLAPSED",
            > 4096f => "SCATTERED",
            _ => "normal",
        };

        (float X, float Y, float Z) centre =
            ((minX + maxX) / 2f, (minY + maxY) / 2f, (minZ + maxZ) / 2f);

        // **How far the weapon is from the hands, which is the question that matters.** A viewmodel
        // weapon is merged onto the arms, so it lives within a few tens of units of them. A hundred
        // is generous — a weapon further away than the arms are long is not on screen, whatever its
        // bones look like in isolation.
        //
        // The arms are their own reference and always read `here`, which is the control: if that
        // ever says `AWAY`, the fault is in the measurement rather than in the weapon.
        string place = "here";

        if (!string.Equals(instance.ModelPath, arms.ModelPath, StringComparison.Ordinal) &&
            Centre(arms) is { } where)
        {
            float dx = centre.X - where.X;
            float dy = centre.Y - where.Y;
            float dz = centre.Z - where.Z;

            place = MathF.Sqrt((dx * dx) + (dy * dy) + (dz * dz)) > 100f ? "AWAY" : "here";
        }

        _boneState.TryGetValue(instance.ModelPath, out (int Bad, string Band, string Place) was);

        if (bad == was.Bad && band == (was.Band ?? string.Empty) &&
            place == (was.Place ?? string.Empty))
        {
            return;
        }

        _boneState[instance.ModelPath] = (bad, band, place);

        if (!_render.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        _render.LogDebug(
            "{Message}",
            $"{System.IO.Path.GetFileNameWithoutExtension(instance.ModelPath)} bones changed: " +
            $"{was.Bad} degenerate -> {bad} of {instance.Bones?.Count ?? 0}, " +
            $"span {span:0.##} ({was.Band ?? "(first)"} -> {band}), " +
            $"placement {was.Place ?? "(first)"} -> {place}, " +
            $"centre ({centre.X:0.#}, {centre.Y:0.#}, {centre.Z:0.#}), " +
            $"frame {instance.Frame}");
    }

    /// <summary>The centre of a model's posed bones, or null when it has none.</summary>
    private static (float X, float Y, float Z)? Centre(ModelInstance instance)
    {
        if (instance.Bones is not { Count: > 0 } bones)
        {
            return null;
        }

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        foreach (float[] bone in bones)
        {
            if (bone.Length < 12 || !float.IsFinite(bone[3]))
            {
                continue;
            }

            minX = MathF.Min(minX, bone[3]);
            maxX = MathF.Max(maxX, bone[3]);
            minY = MathF.Min(minY, bone[7]);
            maxY = MathF.Max(maxY, bone[7]);
            minZ = MathF.Min(minZ, bone[11]);
            maxZ = MathF.Max(maxZ, bone[11]);
        }

        return maxX < minX
            ? null
            : ((minX + maxX) / 2f, (minY + maxY) / 2f, (minZ + maxZ) / 2f);
    }

    /// <summary>Each viewmodel's last reported bone state: degenerate count, span band, placement.</summary>
    private readonly Dictionary<string, (int Bad, string Band, string Place)> _boneState = [];


    /// <summary>How a viewmodel count reads in the log.</summary>
    private static string Describe(int drawing) => drawing switch
    {
        -2 => "(first frame)",
        -1 => "NO PASS (no world or no first-person camera)",
        0 => "NOTHING (the scene supplied no viewmodel)",
        _ => $"{drawing} drawn",
    };

    /// <summary>The last render group each ENTITY's model classified into, to report a change.</summary>
    /// <remarks>
    /// **Keyed by model and entity, not by model alone** (B356). Two instances of one model at
    /// different animation frames legitimately classify differently, so a per-model slot reported a
    /// change on every draw for any map carrying two of anything.
    /// </remarks>
    private readonly Dictionary<(string Model, int Entity),
        (RenderGroup Group, bool Opaque, bool Translucent, int Reported)> _classified = [];

    /// <summary>When each entity last reported a change, so an alternating one is rate limited.</summary>
    private readonly Dictionary<(string Model, int Entity), long> _classifiedAt = [];

    /// <summary>Models already reported as drawn below full alpha, so each says so once.</summary>
    /// <remarks>
    /// **Not capped by a count** — the project's rule is that a diagnostic is never bounded by a
    /// report limit, because the run that matters is the one where the interesting thing happens
    /// late. Bounded by IDENTITY instead: one line per model path, however many frames it fades for.
    /// </remarks>
    private readonly HashSet<string> _faded = [];

    /// <summary>Whether a frame's offered models are the one the draw-order line reports (B426).</summary>
    /// <param name="offered">The models handed to the draw.</param>
    /// <returns>True once a networked entity is among them, not merely a static prop.</returns>
    /// <remarks>
    /// [no-parity] an instrument's trigger. **Static props are models from map load (B426)**, so "the first
    /// frame with any model" became the seek's capture frame, which draws the pose from before the opening
    /// state: on z1800 that was three cobwebs at the wrong camera, read as static props going missing. The
    /// line fired on the first frame with an entity before static props were models, and does again.
    /// </remarks>
    internal static bool ReportsDrawOrder(IReadOnlyList<ModelInstance> offered)
    {
        ArgumentNullException.ThrowIfNull(offered);

        foreach (ModelInstance instance in offered)
        {
            if (instance.EntityIndex < PropModels.FirstStaticPropEntityIndex)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Writes, once, what the cull kept and how it spread across Valve's size buckets.</summary>
    /// <param name="offered">Every instance the scene produced, before culling.</param>
    /// <param name="ordered">What survived, in the order it is about to be drawn.</param>
    /// <remarks>
    /// **Because neither the sort nor the cull is visible in the picture, and an invisible step is
    /// one that can quietly stop happening.** Measured before this line existed: removing
    /// the opaque sort (then `OpaqueBuckets.InDrawOrder`, now <see cref="ClientLeafSystem.BuildRenderablesList"/>) from the draw loop left all 566 rendering tests
    /// green. Both steps change a frame rate rather than an image, so nothing that looks at the
    /// output can see them either.
    ///
    /// **Three numbers, each distinguishing a different silent failure.**
    ///
    /// * The offered count against the kept count says whether the cull ran at all. Equal counts
    ///   mean an unbuilt frustum, which is the state a caller reaches by setting the camera through
    ///   the float-matrix overload — legal, and indistinguishable from "everything is on screen"
    ///   without this line.
    /// * The bucket spread says whether <see cref="ModelInstance.WorldBounds"/> arrived. A zero box
    ///   buckets as the smallest, so an unset one reads as `0/0/0/N` — and would also be culled by
    ///   nothing, since a degenerate box straddles every plane it touches.
    /// * The kept count being ZERO on a map with models is the frustum pointing the wrong way, which
    ///   is the failure that produces a black screen.
    ///
    /// One line per device, like the repeated-model census beside it: this is a wiring check, and a
    /// per-frame version would be tens of thousands of lines saying the same thing.
    /// </remarks>
    private void ReportDrawOrder(
        IReadOnlyList<ModelInstance>? offered, List<ModelInstance> ordered)
    {
        if (_reportedDrawOrder || offered is null || !ReportsDrawOrder(offered))
        {
            return;
        }

        _reportedDrawOrder = true;

        int statics = offered.Count(static instance => instance.EntityIndex >= PropModels.FirstStaticPropEntityIndex);

        int[] perBucket = new int[OpaqueBuckets.Count];

        foreach (ModelInstance instance in ordered)
        {
            perBucket[OpaqueBuckets.BucketFor(
                WorldSpaceBounds.LongestAxisOf(instance.WorldBounds))]++;
        }

        // **Says whether the FRUSTUM WAS BUILT, not only how many survived it** (B241). The count
        // alone cannot distinguish a cull that ran and kept everything from a cull that never ran:
        // `Culled` returns false outright when the frustum's `IsBuilt` is false, so an unbuilt frustum
        // and a scene entirely on screen produce the identical line.
        //
        // A UI test asserted `kept < offered` for exactly this and passed for months on a scene
        // that happened to have models behind the camera — until placing parented props correctly
        // brought them back into view and it read 20 of 20. The number it wanted was never the
        // count; it was this flag.
        _render.LogInformation(
            "opaque draw order: {Kept} of {Offered} models kept ({Statics} of them static props), frustum {Frustum}, buckets {Buckets}",
            ordered.Count,
            offered.Count,
            statics,
            Drawn.Frustum.IsBuilt ? "built" : "UNBUILT",
            string.Join('/', perBucket));

        // **Which models were dropped, by name and by box.** A count says the cull ran; it cannot
        // say whether it ate something it should not have. The owner watched badlands roller doors
        // show the wall behind them, and no log anywhere could answer "was the door culled" — which
        // is the first question and was unanswerable.
        HashSet<string> kept = [];

        foreach (ModelInstance instance in ordered)
        {
            kept.Add(instance.ModelPath);
        }

        foreach (ModelInstance instance in offered)
        {
            if (kept.Contains(instance.ModelPath))
            {
                continue;
            }

            (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ) box =
                instance.WorldBounds;

            _render.LogInformation(
                "  not among the opaque {Model}: alpha {Alpha}, {Placed}, {Pass}, world box {World}",
                instance.ModelPath,
                instance.Alpha,
                instance.SizeBucket is null ? "collated here" : "collated by the scene",
                _translucentEntries.Exists(entry => entry.Instance.EntityIndex == instance.EntityIndex && entry.Instance.ModelPath == instance.ModelPath) ? "translucent" : "in no pass",
                $"({box.MinX:0},{box.MinY:0},{box.MinZ:0})..({box.MaxX:0},{box.MaxY:0},{box.MaxZ:0})");

            kept.Add(instance.ModelPath);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        // Teardown is a full drain: the frame in flight holds the context and every resource released below.
        Queue.Dispose();

        // A failed last frame is reported, not thrown: a throw here skipped leaving full screen and every release below.
        if (Queue.TakeFailure() is { } failure)
        {
            _render.LogError(failure, "the last queued frame failed before teardown");
        }

        // **Mandatory, and not merely tidy.** Releasing a swap chain while it holds the display
        // exclusively is undefined: DXGI documents that the swap chain must be returned to windowed
        // mode first, and in practice it hangs or leaves the display in the switched mode.
        if (IsExclusiveFullScreen)
        {
            // Reported rather than dropped: a failure here leaves the display in exclusive mode as
            // the swap chain goes, which is the hang or stuck mode the comment above describes, and
            // without a line naming the HRESULT it arrives with nothing to explain it. Teardown
            // carries on either way, since there is nothing else left to try.
            int queried = _swapChain.QueryInterface(out ComPtr<IDXGISwapChain1> windowed);

            if (queried < 0)
            {
                _render.LogError(
                    "could not leave exclusive full screen before release: QueryInterface(IDXGISwapChain1) returned 0x{HResult:X8}",
                    queried);
            }
            else
            {
                int left = windowed.SetFullscreenState(new Silk.NET.Core.Bool32(false), (IDXGIOutput*)null);
                windowed.Dispose();

                if (left < 0)
                {
                    _render.LogError(
                        "could not leave exclusive full screen before release: SetFullscreenState returned 0x{HResult:X8}",
                        left);
                }
            }

            IsExclusiveFullScreen = false;
        }

        // **Unbind everything and finish the queue BEFORE a single object is released** (B402).
        // Direct3D 11 destroys resources lazily: a view still bound to the pipeline, or work still
        // sitting in the immediate context, outlives the `Release` that looks like it freed it. The
        // back buffer is bound as the render target at this moment, so releasing the swap chain
        // below was releasing something the pipeline still referenced.
        //
        // `ClearState` unbinds it; `Flush` makes the deferred destruction happen HERE, inside a
        // call that can still report a failure, instead of at some later moment on a driver thread
        // with no managed frame anywhere on its stack.
        // **Not the B402 fix, and measured to be irrelevant to it** — with `d3d11.dll` still being
        // unloaded below, adding these changed nothing at all on WARP. They stay because they are
        // Direct3D 11's documented teardown: the back buffer is bound as the render target at this
        // moment, and `Flush` makes the deferred destruction happen inside a call that can still
        // report a failure. Kept with its evidence class stated rather than implied.
        _context.ClearState();
        _context.Flush();

        _world?.Dispose();
        _vgui?.Dispose();
        _points?.Dispose();
        _worldLines?.Dispose();
        _occlusion?.Dispose();
        _sceneDepth.Dispose();
        _profiler?.Dispose();
        _detailSprites?.Dispose();
        _reflectionDetail.Buffer?.Dispose();
        foreach ((DetailSpriteSlot view, DetailSpriteSlot reflection) in _monitorDetail)
        {
            view.Buffer?.Dispose();
            reflection.Buffer?.Dispose();
        }
        _skyDetail.Buffer?.Dispose();
        ReleaseSkyFaces();
        _skybox?.Dispose();
        _particleSprites?.Dispose();
        ReleaseSheets();
        _detailSheet.Dispose();
        _freezeTexture.Dispose();
        ReleaseDepth();
        _depthOn.Dispose();
        _depthReadOnly.Dispose();
        _depthOff.Dispose();
        _backBufferView.Dispose();
        _gammaView.Dispose();
        _bloom?.Dispose();
        _histogram?.Dispose();
        _swapChain.Dispose();
        _context.Dispose();
        _device.Dispose();

        // **`_d3d` is not disposed here, and it is not ours to dispose** (B402). It is the
        // process-wide instance from `Direct3DApi`, which holds the only `d3d11.dll` handle for
        // the program's whole life; disposing it would unload the library while a driver thread
        // may still be inside it, which is the crash this bug was. The full account, including
        // why loading it per device instead would leak, is on `Direct3DApi`.
        _disposed = true;
    }

    private void ReleaseDepth()
    {
        if (_depthView.Handle is not null)
        {
            _depthView.Dispose();
            _depthView = default;
        }

        if (_depthBuffer.Handle is not null)
        {
            _depthBuffer.Dispose();
            _depthBuffer = default;
        }
    }

    private void CreateBackBufferView()
    {
        SilkMarshal.ThrowHResult(_swapChain.GetBuffer(0u, out ComPtr<ID3D11Texture2D> buffer));

        // **An sRGB view over a UNORM buffer, which is how the hardware applies gamma on write.**
        // Colour arithmetic belongs in linear space - the engine multiplies linear lightmaps by
        // linear albedo and lets the target encode the result once (B54). A flip-model swap chain
        // may not itself be sRGB, so the conversion is asked for here, on the view.
        RenderTargetViewDesc description = new()
        {
            Format = Silk.NET.DXGI.Format.FormatB8G8R8A8UnormSrgb,
            ViewDimension = RtvDimension.Texture2D,
        };

        ComPtr<ID3D11RenderTargetView> view = default;
        SilkMarshal.ThrowHResult(_device.CreateRenderTargetView(buffer, in description, ref view));

        RenderTargetViewDesc gamma = description with { Format = Silk.NET.DXGI.Format.FormatB8G8R8A8Unorm };
        SilkMarshal.ThrowHResult(_device.CreateRenderTargetView(buffer, in gamma, ref _gammaView));

        buffer.Dispose();
        _backBufferView = view;

        // The twin a modulating run draws through, so its blend multiplies stored values (B641).
        _world?.SetGammaTwin(_backBufferView, _gammaView);

        CreateDepthView();

        _context.OMSetRenderTarget(_backBufferView, _depthView);
    }

    /// <summary>Creates a depth buffer matching the back buffer.</summary>
    /// <remarks>
    /// **24-bit fixed point, because that is what the engine uses, and depth constants only mean
    /// something relative to a format (D48).** This was <c>D32_FLOAT</c>, and the difference is not
    /// cosmetic: D3D11 applies a rasteriser's <c>DepthBias</c> as <c>DepthBias × r</c>, where for a
    /// UNORM buffer <c>r</c> is the fixed <c>1 / 2^24</c> and for a FLOAT buffer it is
    /// <c>2^(exponent(max depth in the primitive) − 23)</c> — data-dependent, and roughly double
    /// near a depth of 1.
    ///
    /// So every depth constant in this renderer meant something other than what it said. The decal
    /// bias was the plain case: a <c>SetDecalBias</c> method computed <c>2^24 / worldRange</c> and
    /// called the result "about one world unit", which is the arithmetic for a 24-bit fixed-point
    /// buffer. Against a float buffer it was neither one unit nor any fixed distance, and the wall
    /// stripes were tuned around it. That method is gone — see B135; it also overwrote the state
    /// built at load, which made every later experiment on the constant measure nothing.
    ///
    /// **The projection already matched and this was the last piece that did not.** The near plane
    /// is the engine's own <c>VIEW_NEARZ</c> of 7, the field of view its <c>CViewSetup</c> default
    /// of 75, and the viewmodel pass mirrors Source's separate near plane of 1. Leaving the buffer
    /// format different meant every depth comparison against the game carried a silent translation
    /// step — which is a debugging cost paid on every future depth question, not just this one.
    ///
    /// **The trade, stated so it is not rediscovered as a defect:** this forecloses reversed-Z,
    /// which pairs float precision with a projection's distribution and would beat both options in
    /// the far field. Parity was chosen over it deliberately. The eight stencil bits are unused.
    /// </remarks>
    /// <summary>The depth buffer format, matching the engine's (D48).</summary>
    /// <remarks>
    /// **Named rather than repeated, because two buffers have to agree and a test has to be able to
    /// ask.** <see cref="OffscreenTarget"/> builds its depth buffer from this same constant: a
    /// D3D11 rasteriser's <c>DepthBias</c> is scaled by a factor the FORMAT decides — a fixed 1/2²⁴
    /// for UNORM, data-dependent for FLOAT — so a capture on one format and a window on the other
    /// place markings differently, and the capture is what tests and screenshots are read from.
    ///
    /// It was two literals in two files until the conformance sweep, and the test that checked they
    /// agreed did it by reading both files as TEXT. That instrument passes on a comment and fails
    /// on a rename, neither of which is the question.
    /// </remarks>
    internal const Format DepthFormat = Format.FormatD24UnormS8Uint;

    private void CreateDepthView()
    {
        Texture2DDesc description = new()
        {
            Width = (uint)_width,
            Height = (uint)_height,
            MipLevels = 1,
            ArraySize = 1,
            Format = DepthFormat,
            SampleDesc = new SampleDesc(1, 0),
            Usage = Usage.Default,
            BindFlags = (uint)BindFlag.DepthStencil,
        };

        ComPtr<ID3D11Texture2D> buffer = default;
        SilkMarshal.ThrowHResult(_device.CreateTexture2D(
            in description, ref Unsafe.NullRef<SubresourceData>(), ref buffer));

        ComPtr<ID3D11DepthStencilView> view = default;
        SilkMarshal.ThrowHResult(_device.CreateDepthStencilView(
            buffer, ref Unsafe.NullRef<DepthStencilViewDesc>(), ref view));

        _depthBuffer = buffer;
        _depthView = view;

        if (_depthOn.Handle is null)
        {
            _depthOn = DepthState(enabled: true);
            _depthReadOnly = DepthState(enabled: true, writes: false);
            _depthOff = DepthState(enabled: false);
        }
    }

    /// <summary>Builds a depth-stencil state.</summary>
    /// <remarks>
    /// The world draws with depth testing so a roof hides the floor under it. The map outline and
    /// the players draw with it OFF, because they are annotations on the world rather than part of
    /// it - a player marker must not disappear behind the roof they are standing on.
    /// </remarks>
    /// <param name="enabled">Whether depth is tested at all.</param>
    /// <param name="writes">Whether it is also written; ignored when depth is off.</param>
    private ComPtr<ID3D11DepthStencilState> DepthState(bool enabled, bool writes = true)
    {
        DepthStencilDesc description = new()
        {
            DepthEnable = new Silk.NET.Core.Bool32(enabled),
            DepthWriteMask = enabled && writes ? DepthWriteMask.All : DepthWriteMask.Zero,
            DepthFunc = DefaultDepth.Func,
        };

        ComPtr<ID3D11DepthStencilState> state = default;
        SilkMarshal.ThrowHResult(_device.CreateDepthStencilState(in description, ref state));

        return state;
    }
}
