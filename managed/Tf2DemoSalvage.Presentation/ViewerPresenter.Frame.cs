using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Text;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a window knows of the frame it is drawing: the transport, the tick it showed, its size, its clock.</summary>
/// <param name="Tick">The transport's whole tick.</param>
/// <param name="ShownTick">The moment last shown, which may fall between ticks.</param>
/// <param name="Playing">The client's running clock as last placed: the transport playing, no seek held, no recorded pause.</param>
/// <param name="ViewportWidth">The viewport's width in pixels.</param>
/// <param name="ViewportHeight">The viewport's height in pixels.</param>
/// <param name="FrameSeconds">How long the last frame took.</param>
/// <param name="DemoFrameSeconds">Demo time the last frame covered: zero while paused.</param>
/// <param name="ViewerPaused">Whether the viewer itself is paused, which a pause recorded in the demo is not: everything drawn holds (D279).</param>
public readonly record struct WindowFrame(
    int Tick,
    double ShownTick,
    bool Playing,
    int ViewportWidth,
    int ViewportHeight,
    float FrameSeconds,
    double DemoFrameSeconds,
    bool ViewerPaused = false)
{
    /// <summary>Whether the transport itself is paused, which neither a held seek nor a recorded pause is: what a seek plays and lands as (D270, D292).</summary>
    public required bool TransportPaused { get; init; }
}

/// <summary>What the presenter asks of the window at its own moment — attached once, read when needed (D214).</summary>
/// <param name="Frame">The window's frame facts as they are now.</param>
/// <param name="ShowOnly">Shows a tick with no replay before it: the window notes the tick, then calls <see cref="ViewerPresenter.Show"/>.</param>
/// <param name="Bindings">Which key performs which action, for the HUD's key labels.</param>
/// <param name="ClientConVars">The watcher's own ConVar values, or null where unset.</param>
/// <param name="ClientConVarsAt">Those values as a demo tick of the frame reads them, or null where it reads them as they are now (B839).</param>
/// <param name="VguiSeconds">The HUD's real-time clock.</param>
/// <param name="ScoresHeld">Whether `+showscores` is held.</param>
/// <param name="LastFrameSeconds">How long the last frame took, for `cl_showfps`.</param>
/// <remarks>
/// **Delegates and not values, as <see cref="HudWindow"/> is and for its reason**: the old code read each at its own
/// moment — the bindings when a HUD frame is built, the clock when the tools panel is framed, the frame facts after a
/// tick was shown.
/// </remarks>
public sealed record ViewerWindow(
    Func<WindowFrame> Frame,
    Action<double> ShowOnly,
    Func<KeyBindings> Bindings,
    Func<string, string?> ClientConVars,
    Func<int, Func<string, string?>?> ClientConVarsAt,
    Func<double> VguiSeconds,
    Func<bool> ScoresHeld,
    Func<double> LastFrameSeconds);

/// <content>
/// The frame records, filled here: the window says what a window knows (<see cref="WindowFrame"/>) and this adds the
/// demo, the map, the install, the camera's answers and the settings it already holds (D214) [no engine counterpart:
/// the engine's view setup reads globals].
/// </content>
public sealed partial class ViewerPresenter
{
    private ViewerWindow? _viewerWindow;

    /// <summary>The window's questions, once attached. Asking before is a wiring fault, said plainly.</summary>
    private ViewerWindow Window =>
        _viewerWindow ?? throw new InvalidOperationException("the window was not attached to the presenter before a frame was asked for");

    /// <summary>Attaches the window's questions and its font rasteriser, and gives the HUD what it asks of both.</summary>
    /// <typeparam name="TGdi">The rasteriser's type: the window's project is the one that has GDI (D84).</typeparam>
    /// <param name="window">The window's questions.</param>
    /// <param name="gdi">The font rasteriser.</param>
    public void AttachWindow<TGdi>(ViewerWindow window, TGdi gdi)
        where TGdi : IVguiGdi
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(gdi);

        _viewerWindow = window;
        _effects.AttachHud(new HudWindow(
            gdi, () => _game, () => _demo?.MapName, HudWindowAt, _camera.ReadPosition, window.VguiSeconds, _camera.FirstPersonCamera, () => _camera.Spectating));
    }

    /// <summary>Whether a demo is open.</summary>
    public bool HasDemo => _demo is not null;

    /// <summary>The open demo's path, or null.</summary>
    public string? DemoPath => _demo?.Path;

    /// <summary>What was mended of the open demo as it was read (D309); null for a whole one, or none open.</summary>
    public string? Mended { get; private set; }

    /// <summary>The open demo's moments (D300 step 2); none with no demo, or one that could not be read.</summary>
    public IReadOnlyList<Core.Scene.Highlight> Highlights => _items.Highlights;

    /// <summary>The open demo's seconds a tick; 0 for none.</summary>
    public double SecondsPerTick { get; private set; }

    /// <summary>Told when <see cref="Highlights"/> are another demo's, or gone.</summary>
    public Action? HighlightsChanged { get; set; }

    /// <summary>The map the open demo names, or null.</summary>
    public string? MapName => _demo?.MapName;

    /// <summary>The camera the last frame was drawn from, as handed to the device; null before one had a world (D226).</summary>
    public FreeCamera? LastViewing => _lastViewing;

    /// <summary>Whether the open demo has a client to show: one whose entities do not decode has a header alone.</summary>
    public bool HasClient => _client is not null;

    /// <summary>Whether the server the client follows is paused (`svc_SetPause`), as its last frame left it.</summary>
    public bool ServerPaused => _client?.Host is { Paused: true };

    /// <summary>Runs the client to the tick this frame shows, before anything reads where it stands.</summary>
    /// <param name="tick">The transport's tick.</param>
    /// <param name="playing">Whether the transport plays.</param>
    public void RunClient(double tick, bool playing) => _moments.Run(tick, playing);

    /// <summary>What this presenter knows of the frame the window is drawing, for the presenters that draw it.</summary>
    private ViewFrame ViewFrameNow => FrameOf(Window.Frame());

    private ViewFrame FrameOf(in WindowFrame window) =>
        new(
            _client,
            _loaded,
            _game,
            window.Tick,
            window.ShownTick,
            window.Playing,
            _camera.FirstPerson,
            _camera.FollowedEntity(),
            window.ViewportWidth,
            window.ViewportHeight,
            window.FrameSeconds,
            window.DemoFrameSeconds,
            _settings.DoPixelVisibility,
            _settings.DrawViewmodel,
            _settings.HealTargetMarker,
            _settings.ThreadedParticles,
            _settings.ShadowRenderToTexture,
            _settings.BlobbyShadows,
            _settings.ShadowMaxRendered,
            _settings.Shadows,
            SpeakingNow,
            window.ViewerPaused)
        {
            TransportPaused = window.TransportPaused,
            Fov = _camera.ViewFovNow(),

            // Either policy's HUD is exact while reverse play is not running, so the ConVar is read only while it is.
            HudExact = !_jumps.Reversing || ReverseHudPolicies.For(Window.ClientConVars).PreRolls(_jumps.Reversing),
        };

    /// <summary>
    /// `IsPlayerSpeaking` for the demo on screen (B549): only its own channels', so one replaced before the next sound pass
    /// speaks for nobody.
    /// </summary>
    private System.Collections.Generic.IReadOnlySet<int>? SpeakingNow => ReferenceEquals(_voiceClient, _client) ? _voice.Speaking : null;

    /// <summary>What the HUD reads at a tick, its projection, and the frame — asked for by the HUD.</summary>
    private (HudView View, float[] WorldToScreen, ViewFrame Frame) HudWindowAt(int hudTick) =>
        (new HudView(
            _client,
            hudTick,
            null,
            null,
            Window.Bindings(),
            Window.ClientConVars,
            (float)Window.VguiSeconds(),
            _camera.ViewFovNow().World,
            _camera.ObserverMode,
            _camera.ObserverTarget(hudTick),
            _lastViewing,

            // The live channels are the transport's tick's: at any other, a seek's window, the host there answers.
            hudTick == Window.Frame().Tick ? SpeakingNow : null,
            Window.ClientConVarsAt,
            Host: _client?.Host),
         _camera.ViewMatrix(),
         ViewFrameNow);

    /// <summary>Draws the whole world at a moment: players and every model-bearing entity.</summary>
    /// <param name="tick">The moment to show, which may fall between ticks.</param>
    /// <remarks>
    /// Takes a fractional tick rather than a whole one so the interpolation actually reaches the
    /// picture. Truncating here would leave every pose snapped to the last packet and make the
    /// whole interpolation layer a no-op that still passed its own tests.
    /// </remarks>
    public void ShowMoment(double tick)
    {
        // **Nothing of the level is shown while a map reads** (B779 review 21 item 1), as `RenderFrame` already holds: the
        // engine's client draws no world during a level load. A scrub (`MomentChanged`) reaches here on the UI thread outside
        // the frame (the camera's `ReprojectScene` and the measure seek run only inside `RenderFrame`, which already returns
        // during a read — review 22 item 5), and a moment built now would pack models into the entity set while the worker
        // binds its loader and precaches into it.
        if (_client is null || _readingMap)
        {
            return;
        }

        // What a seek rebuilds on the way is the frame presenter's (D214); it comes back to show each tick it needs.
        _effects.ShowMoment(
            ViewFrameNow,
            tick,
            _device,
            shown =>
            {
                Window.ShowOnly(shown);

                return ViewFrameNow;
            },
            _jumps.Jumps);
    }

    /// <summary>Whether a skip is under way, so the moment shown is on its way to the transport's tick (B708).</summary>
    public bool Skipping => _effects.Skipping || _effects.Holding;

    /// <summary>Whether a seek waits to begin while its jump waits on the walk, so the frame is the tick shown last, paused (D292).</summary>
    public bool Holding => _effects.Holding;

    /// <summary>Runs this frame's part of a skip under way, or the exact HUD reverse play owes once it stops (D276, B966).</summary>
    /// <returns>Whether a skip took this frame, the one it lands on included.</returns>
    /// <remarks>
    /// Not gated on <see cref="Skipping"/>: the owed rebuild is due with no skip under way (review 7, Fable H1). The frame's
    /// <see cref="ViewFrame.TransportPaused"/> is the transport now, which an owed rebuild begun here reads (B876 review 8, 5c;
    /// step 2a review 8).
    /// </remarks>
    public bool StepSkip() => _effects.StepSkip(ViewFrameNow);

    /// <summary>Opens or closes one host frame: <see cref="MomentPresenter.HostFrame"/>.</summary>
    /// <param name="open">True at the frame's start, false at its end.</param>
    public void HostFrame(bool open) => _effects.HostFrame(open);

    /// <summary>Forgets a skip under way: the demo or the map it was on is going.</summary>
    public void DropSkip() => _effects.DropSkip();

    /// <summary>Whether a skip spreads over frames, as the engine's does.</summary>
    public bool SkipsAcrossFrames
    {
        get => _effects.SkipsAcrossFrames;
        set => _effects.SkipsAcrossFrames = value;
    }

    /// <summary>Runs a skip under way to its landing.</summary>
    public void FinishSkip() => _effects.FinishSkip();

    /// <summary>The transport, asked only how many times playback has jumped — what makes a move a skip (D221).</summary>
    private readonly PlaybackPresenter _jumps;

    /// <summary>`TF2VIEW_PICK="x y"`: what lies under that pixel of the shot — <see cref="PickReport"/> — or null.</summary>
    /// <param name="asked">The variable's text, or null.</param>
    public string? Pick(string? asked) => _effects.Pick(asked, ViewFrameNow, _lastViewing);

    /// <summary>This frame's VGUI: the client's HUD, then the tools panel and `CFPSPanel` on it above.</summary>
    /// <returns>The overlay, to hand to <see cref="DrawScene"/>.</returns>
    public FrameOverlay BuildOverlay()
    {
        WindowFrame window = Window.Frame();

        return new FrameOverlay(_effects.BuildOverlay(
            new OverlayFrame(
                _client,
                _loaded,
                _demo?.MapName,
                window.Tick,
                window.ViewportWidth,
                window.ViewportHeight,
                _settings.Crosshair,
                _settings.ShowFrameRate,
                Window.ScoresHeld(),
                Window.LastFrameSeconds(),
                _jumps.Reversing,
                ReverseHudPolicies.For(Window.ClientConVars)),
            _device));
    }

    /// <summary>Writes a demo's assembly text — the CLI's `--asm` — and says how much.</summary>
    /// <param name="demoPath">The demo.</param>
    /// <param name="output">Where to write.</param>
    /// <returns>The words for the status line.</returns>
    public static string ExportDemo(string demoPath, string output) =>
        string.Create(CultureInfo.CurrentCulture, $"Exported {DemoAssembly.Export(demoPath, output):N0} commands to {output}");

    /// <summary>Writes a damaged demo as it is mended — the CLI's `--mend` — to a new file.</summary>
    /// <param name="demoPath">The damaged demo, which is not written to.</param>
    /// <param name="output">The new file; one that exists is refused.</param>
    /// <returns>The words for the status line.</returns>
    public static string SaveMended(string demoPath, string output) =>
        Core.Container.DemoFile.WriteMended(demoPath, output) is { } mend ? $"Saved {output}: {mend.Said}" : NeedsNoMending;

    /// <summary>What is said of a demo that is not damaged, or not so that it can be mended.</summary>
    public const string NeedsNoMending = "Nothing to save: this demo was read as it is, with nothing mended.";

    /// <summary>Rebuilds a demo from its assembly text, and says how much.</summary>
    /// <param name="source">The assembly text.</param>
    /// <param name="output">Where to write the demo.</param>
    /// <returns>The words for the status line.</returns>
    public static string CompileDemo(string source, string output)
    {
        (int commands, int bytes) = DemoAssembly.Compile(source, output);

        return string.Create(CultureInfo.CurrentCulture, $"Compiled {commands:N0} commands to {output} ({bytes:N0} bytes)");
    }

    /// <summary>Gives Core and Content somewhere to say what they lost: both are libraries and neither can see the log.</summary>
    /// <param name="sink">Takes an area and a finished message, as a warning.</param>
    /// <param name="notes">Takes an area and a finished message, as an ordinary observation.</param>
    public static void AttachDecodeLog(Action<string, string> sink, Action<string, string> notes)
    {
        Core.Diagnostics.DecodeLog.Sink = sink;
        Core.Diagnostics.DecodeLog.Notes = notes;
    }
}
