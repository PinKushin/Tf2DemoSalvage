using System;

using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>The engine's tools panel — `PANEL_TOOLS`, where `CFPSPanel` lives (`vgui_int.cpp:209`) — drawn through VGUI.</summary>
/// <remarks>
/// A full-screen root with no background, under the platform scheme `resource/SourceScheme.res`, which is where
/// `DefaultFixedOutline` is declared. Each frame: sample the meter, pass the tick, `SolveTraverse`, `PaintTraverse` into
/// the host's draw list. A new screen size loads the scheme again, as the engine does on a resolution change.
/// **The tick** is `ivgui()->AddTickSignal( panel, 250 )`: `OnTick` runs once 250 ms have passed since the last.
/// </remarks>
public sealed class VguiTools
{
    private const string SchemePath = "resource/SourceScheme.res";

    private readonly VguiSurfaceHost _host;
    private readonly VguiPanel _root = new(null, "ToolsPanel") { PaintBackgroundEnabled = false };
    private VguiContext? _context;
    private readonly VguiTickInterval _tick = new(250);

    /// <summary>Makes the tools root and the frame-rate panel on it.</summary>
    /// <param name="host">The surface the tools panel shares with the other roots.</param>
    public VguiTools(VguiSurfaceHost host)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        CenterPrint = new TfCenterPrint(_root);
        Fps = new FpsPanel(_root);
    }

    /// <summary>`internalCenterPrint`, of the client's tools, which are under the engine's, where the frame rate is (vgui_int.cpp:198-209); here one root has both.</summary>
    public TfCenterPrint CenterPrint { get; }

    /// <summary>`CFPSPanel`.</summary>
    public FpsPanel Fps { get; }

    /// <summary>The meter, which owns the smoothing and the watermarks.</summary>
    public FpsMeter Meter { get; } = new();

    /// <summary>Lays out and paints this frame into the host's list, begun already.</summary>
    /// <param name="realtime">Seconds since the viewer started, for the tick.</param>
    /// <param name="frameSeconds">How long the previous frame took.</param>
    /// <param name="mode">`cl_showfps`.</param>
    /// <param name="position">`cl_showpos` and what it reads.</param>
    /// <param name="mapName">The open map without its extension, or null.</param>
    public void Frame(double realtime, double frameSeconds, int mode, PositionReadout position, string? mapName)
    {
        Think(realtime, frameSeconds, mode, position, mapName);
        Paint();
    }

    /// <summary>The inputs half of <see cref="Frame"/>: sample the meter, the scheme on a new surface, the size, the tick (finding 105 B4).</summary>
    /// <param name="realtime">Seconds since the viewer started, for the tick.</param>
    /// <param name="frameSeconds">How long the previous frame took.</param>
    /// <param name="mode">`cl_showfps`.</param>
    /// <param name="position">`cl_showpos` and what it reads.</param>
    /// <param name="mapName">The open map without its extension, or null.</param>
    public void Think(double realtime, double frameSeconds, int mode, PositionReadout position, string? mapName)
    {
        long partAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
        Meter.Mode = mode;
        FpsReading? reading = Meter.Sample(frameSeconds);

        if (_context is null || !ReferenceEquals(_context.Surface, _host.List))
        {
            _context = _host.LoadScheme(SchemePath);

            // A resolution change reloads every panel's scheme — and `CFPSPanel::ApplySchemeSettings` calls `ComputeSize`.
            _root.InvalidateLayout(reloadScheme: true);
        }

        if ((_root.Wide, _root.Tall) != (_host.Wide, _host.Tall))
        {
            (_root.Wide, _root.Tall) = (_host.Wide, _host.Tall);

            // `CFPSPanel::OnScreenSizeChanged` (vgui_fpspanel.cpp:103): measured again whether shown or not.
            Fps.ComputeSize();
        }

        Fps.Mode = mode;
        Fps.FrameSeconds = frameSeconds;
        Fps.Position = position;
        Fps.Reading = reading;

        // `V_GetFileName( engine->GetLevelName() )` keeps the extension.
        Fps.MapName = mapName is { Length: > 0 } named ? named + ".bsp" : "no map";

        if (_tick.Due(VguiTickInterval.TimeMillis(realtime)))
        {
            Fps.OnTick();
        }

        _ = FrameParts.Lap(Parts, "hud tools inputs", partAt);
    }

    /// <summary>The half of <see cref="Frame"/> a HUD fork would move: layout and paint into the host's list (finding 105 B4).</summary>
    /// <exception cref="InvalidOperationException">No <see cref="Think"/> has loaded the scheme.</exception>
    public void Paint()
    {
        VguiContext context = _context ?? throw new InvalidOperationException("Paint before a Think that loaded the scheme");
        long partAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

        VguiLayout.SolveTraverse(_root, context);
        _root.PaintTraverse(_host.List, context);
        PaintTicks = FrameParts.Lap(Parts, "hud tools paint", partAt) - partAt;
    }

    /// <summary>Where the tools panel's inputs and paint are timed, or null for none (tests).</summary>
    public FrameParts? Parts { get; set; }

    /// <summary>This frame's `hud tools paint`, carried for the HUD fork's per-frame stall (finding 105 B7); 0 when not measuring.</summary>
    public long PaintTicks { get; private set; }
}
