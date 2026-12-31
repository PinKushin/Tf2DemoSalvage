using System;
using System.Collections.Generic;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the window knows about the overlay it is asked for: the demo, the map, the size, three settings.</summary>
/// <param name="Demo">The open demo, or null.</param>
/// <param name="Loaded">The loaded map, or null.</param>
/// <param name="MapName">The demo's map name, or null.</param>
/// <param name="Tick">The transport's whole tick.</param>
/// <param name="ViewportWidth">The viewport's width in pixels.</param>
/// <param name="ViewportHeight">The viewport's height in pixels.</param>
/// <param name="Crosshair">The watcher's crosshair settings.</param>
/// <param name="ShowFrameRate">`cl_showfps`.</param>
/// <param name="ScoresHeld">Whether `+showscores` is held.</param>
/// <param name="LastFrameSeconds">How long the last frame took.</param>
/// <param name="Reversing">Whether reverse play is running (D276).</param>
/// <param name="ReverseHud">Which HUD a reverse-play frame draws (`demo_reverse_hud_exact`), or null for D276's default.</param>
public readonly record struct OverlayFrame(
    DemoMoments? Demo,
    LoadedMap? Loaded,
    string? MapName,
    int Tick,
    int ViewportWidth,
    int ViewportHeight,
    CrosshairSettings Crosshair,
    int ShowFrameRate,
    bool ScoresHeld,
    double LastFrameSeconds,
    bool Reversing = false,
    IReverseHudPolicy? ReverseHud = null);

/// <summary>What the HUD asks of the window while it builds: each is read at the moment the HUD needs it, as it was.</summary>
/// <param name="Gdi">GDI, as VGUI's fonts reach it.</param>
/// <param name="Game">The opened install, or null.</param>
/// <param name="MapName">The open demo's map name, or null.</param>
/// <param name="At">What the window knows that the HUD reads at a tick, its projection, and the frame.</param>
/// <param name="Position">`cl_showpos`' subject.</param>
/// <param name="RealSeconds">Seconds since the window opened, for VGUI's 250 ms ticks.</param>
/// <param name="Eye">The first-person camera.</param>
/// <param name="Spectating">Whom the watcher asked the camera to follow, or null (`CameraPresenter.Spectating`).</param>
public sealed record HudWindow(
    IVguiGdi Gdi,
    Func<GameContent?> Game,
    Func<string?> MapName,
    Func<int, (HudView View, float[] WorldToScreen, ViewFrame Frame)> At,
    Func<PositionReadout> Position,
    Func<double> RealSeconds,
    Func<FreeCamera?> Eye,
    Func<int?> Spectating);

/// <summary>The frame's VGUI: the client's HUD and the tools panel over it (D214, thin view slice 5).</summary>
/// <remarks>
/// **Moved out of `MainForm` whole**, where it was `BuildOverlay`, `SkipHudFrame`, `HudArchives`, `ResolveVguiMaterial`
/// and `PlayHudSound` with the surface host, the HUD, the tools panel and the HUD's scripts, hooks and event feed: the
/// same construction on first use, the same order every frame. In this presenter because the HUD and the frame need
/// each other — a seek runs HUD frames, and the HUD asks for the target ID and plays through the skip — and one owner
/// of both needs no callbacks between two.
/// </remarks>
public sealed partial class FramePresenter
{
    /// <summary>What the HUD asks of the window; null until the window attaches it.</summary>
    private HudWindow? _window;

    /// <summary>The overlay frame being built, for the methods <see cref="BuildOverlay"/> calls.</summary>
    private OverlayFrame _overlay;

    /// <summary>Whether the HUD exists yet, for a seek that would run its skip frames.</summary>
    public bool HasHud => _vguiHud is not null && _vguiHost is not null;

    /// <summary>Hands over what the HUD asks of the window. Once, when the window is constructed.</summary>
    /// <param name="window">What the HUD asks.</param>
    public void AttachHud(HudWindow window) => _window = window;

    private GameContent? _game => _window?.Game();

    /// <summary>The state the HUD is handed for a tick, through the window the session attached (internal for its tests, B839).</summary>
    internal HudState HudStateAt(int hudTick)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_window is not { } window)
        {
            return default;
        }

        (HudView view, float[] worldToScreen, ViewFrame frame) = window.At(hudTick);

        ReadHudFades(view);

        // Above Valve, D279 (B913): the animation clock holds while the viewer is paused; the tick signals' clock runs on, so
        // the HUD still answers a camera switch and `+showscores`. A pre-roll's frames are a playthrough's, never held.
        float tickClock = HudClockAt(view.RealTime, hudTick, HudEventFeed.Interval(view.Demo?.IntervalPerTick ?? 0f));
        bool held = frame.ViewerPaused && _rebuild is null;
        float animationClock = AnimationClockAt(tickClock, held);

        // Counted here, where the hold is decided, so a panel hidden across a pause's edge still sees the new pause (B917).
        if (held && !_animationHeld)
        {
            _animationPauses++;
        }

        _animationHeld = held;
        _waterLod.EnterMap(frame.Loaded?.Assets?.WaterLod);

        return HudStateAt(
            view with
            {
                Scripts = _hudScripts,
                Hooks = _hudHooks,
                RealTime = animationClock,
                TickTime = tickClock,
                AnimationHeld = held,
                AnimationPauses = _animationPauses,
            },
            worldToScreen,
            frame,
            window.Eye) with { WaterLod = _waterLod.Current };
    }

    /// <summary>The view's cheap-water distances, as the device's own session keeps them (B1326).</summary>
    private readonly WaterLodSession _waterLod = new();

    /// <summary>The HUD's animation clock over its tick clock, held while the viewer is paused outside any pre-roll (D279).</summary>
    private readonly HeldClock _animationClock = new();

    /// <summary>Whether the last HUD state was held (B917).</summary>
    private bool _animationHeld;

    /// <summary>How many holds the HUD's states have begun: a held jiggle bone's new pause (B917, D279 review 4).</summary>
    private int _animationPauses;

    /// <summary>
    /// The HUD's animation clock (D279, above Valve; B913): the tick clock less the time the viewer has spent paused, held while
    /// it is, so a chat line's fade or a model panel's cycle stops with the picture and goes on from there.
    /// </summary>
    /// <param name="tickClock">The HUD's tick clock (<see cref="HudClockAt"/>).</param>
    /// <param name="held">Whether the viewer is paused and no pre-roll runs.</param>
    /// <returns>The animation clock.</returns>
    private float AnimationClockAt(float tickClock, bool held) => (float)_animationClock.At(tickClock, held);

    /// <summary>The HUD's clock less the window's: set at a seek's landing, so the seek's own wall time never reaches the HUD.</summary>
    private double _hudClockShift;

    /// <summary>While a seek's window is heard: the HUD clock its landing reads, and the moment it lands on.</summary>
    private (double Clock, double Tick)? _hudLanding;

    /// <summary>
    /// The clock of the last landing no frame read — its seek was dropped, or another began first, as a dragged slider does:
    /// the HUD heard its ticks, so the clock never reads less again (B1012).
    /// </summary>
    private double _hudClockFloor;

    /// <summary>The tick, clock and tick length of the HUD frame last asked for, which the reset frame's replays read.</summary>
    private (int Tick, double Clock, double Interval) _hudFrame;

    /// <summary>
    /// The HUD's `gpGlobals->realtime` — which `system()->GetCurrentTime()`, a chat line's fade, runs on — at a tick (D270,
    /// above Valve; B876 fix 10): the window's wall clock, as B530 has it, except that a seek's HUD pre-roll is heard at the
    /// clock a playthrough at 1x read there — its landing's, less the demo time between — and the landing goes on from that
    /// clock. So a line's age after a seek is its playthrough age, however long the seek took.
    /// </summary>
    /// <param name="wall">The window's wall clock.</param>
    /// <param name="tick">The tick the HUD is heard at.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <returns>The clock.</returns>
    /// <remarks>
    /// *Reasoned*: the playthrough's wall time between two ticks is their demo time at 1x. **A server pause is in it already**
    /// (B876 review 10, Grok's case judged false): a recording's demo ticks run on through a pause and only the client's tick
    /// is held (`ClientClock.PausedTicksAt`), so the pause's wall time is demo ticks the transport plays at 1x.
    /// **The landing is a whole reach after the clock the seek began on** (D275): the pre-roll's first tick is never before
    /// the HUD's clock then, and anything the moment before left — a chat line, a banner, a notice — has aged at least the
    /// reach by the landing, the longest any lives (`WindowSettings.HudSeconds`), so it is gone without a forget of its own;
    /// a pre-roll cut short by the demo's first tick still ages it the whole reach. A seek no frame landed counts too
    /// (<see cref="_hudClockFloor"/>): two seeks with no frame between once landed on one clock (B1012).
    /// </remarks>
    private float HudClockAt(float wall, int tick, double interval)
    {
        double clock;

        _hudClockShift = Math.Max(_hudClockShift, _hudClockFloor - wall);

        (double Lands, int Reach)? running = _rebuild is { } rebuilding ? (rebuilding.Tick, rebuilding.HudReach) : null;

        if (running is { } preRoll)
        {
            _hudLanding ??= (wall + _hudClockShift + (preRoll.Reach * interval), preRoll.Lands);
            clock = _hudLanding.Value.Clock - ((_hudLanding.Value.Tick - tick) * interval);
        }
        else
        {
            if (_hudLanding is { } landed)
            {
                _hudClockShift = landed.Clock + ((tick - landed.Tick) * interval) - wall;
                _hudLanding = null;
            }

            clock = wall + _hudClockShift;
        }

        _hudFrame = (tick, clock, interval);

        return (float)clock;
    }

    /// <summary>
    /// **The seek's HUD reach takes the watcher's own fade times** (D278): `hud_deathnotice_time` (tf/hud_basedeathnotice.cpp:31),
    /// `hud_saytext_time` (hud_basechat.cpp:37) and `cl_hud_killstreak_display_time` (tf_hud_deathnotice.cpp:53), as the
    /// panels themselves read them, so a longer fade in a user's config lengthens the pre-roll. The streak's is clamped to
    /// 1-100 as `AddStreakMsg` reads it (tf_hud_deathnotice.cpp:161); a value that is not a finite non-negative number
    /// counts as zero, so it cannot make the reach NaN. A seek before the session's first HUD frame (a `--tick` launch) still
    /// takes the defaults: the reach is read before any frame has handed over the watcher's ConVars.
    /// </summary>
    private void ReadHudFades(in HudView view)
    {
        HudConVars watcher = new(null, view.ClientConVars);
        double deathNotice = Seconds(watcher.GetFloat("hud_deathnotice_time"));

        // With the line in the middle of the screen, which stands for a time of its own (vgui_centerstringpanel.cpp:24, B1309).
        double sayText = Math.Max(Seconds(watcher.GetFloat("hud_saytext_time")), Seconds(watcher.GetFloat("scr_centertime")));
        double streak = Math.Clamp(watcher.GetInt("cl_hud_killstreak_display_time"), 1, 100);
        WindowSettings now = _hudEvents.Settings;
        WindowSettings read = now with { DeathNoticeSeconds = deathNotice, SayTextSeconds = sayText, KillStreakSeconds = streak };

        if (read != now)
        {
            _hudEvents.Settings = read;
        }

        static double Seconds(float value) => float.IsFinite(value) ? Math.Max(value, 0d) : 0d;
    }

    /// <summary>
    /// The HUD carry of the host standing on the reset frame (<see cref="VguiHud.CarryBefore"/>). A cheap reset restores it too:
    /// it is read, not walked (D276).
    /// </summary>
    private HudCarry? CarryBefore() => _window?.At(_hudFrame.Tick).View.Host?.Hud as HudCarry;

    /// <summary>The engine's tools panel and `CFPSPanel` on it, drawn through VGUI; null until the game's files are open.</summary>
    /// <remarks>
    /// **Its scheme is `platform/resource/SourceScheme.res`, read live from the install**, which D85's table allows:
    /// that file is Valve-shipped game content, not user content under `tf/custom/`.
    /// </remarks>
    private VguiTools? _vguiTools;

    /// <summary>The surface, font manager and strings every VGUI root shares; null until the game's files are open.</summary>
    private VguiSurfaceHost? _vguiHost;

    /// <summary>The client's HUD viewport under `ClientScheme.res`; null until the game's files are open.</summary>
    private VguiHud? _vguiHud;

    /// <summary>The HUD, once built, for the tests of what the frame hands it.</summary>
    internal VguiHud? Hud => _vguiHud;

    /// <summary>The tools' panel, likewise.</summary>
    internal VguiTools? Tools => _vguiTools;


    // Which game events the HUD has heard, so each fires once as playback crosses it.
    private readonly HudEventFeed _hudEvents = new();

    /// <summary>The weapon and class scripts the HUD's ammo reads; null until the game's files are open.</summary>
    private TfWeaponData? _hudScripts;

    /// <summary>`CALL_ATTRIB_HOOK_*` over `items_game.txt`; null until the schema is loaded.</summary>
    private AttributeHooks? _hudHooks;

    /// <summary>The device the VGUI resolver was last handed to.</summary>
    private Device3D? _vguiResolverDevice;

    /// <summary>VGUI textures decoded at HUD load, held for the renderer's first draw (B595 part 6).</summary>
    private VguiMaterialLoads<MapTexture>? _vguiLoads;

    /// <summary>Whether the HUD is handling a seek's replayed events, which <see cref="PlayHudSound"/> keeps silent.</summary>
    private bool _hudReplaying;

    /// <summary>The game events the last HUD frame was handed, as the HUD received them — the value both frames carry (B243).</summary>
    /// <remarks>
    /// For the frame sequence's tests (B873 review 9, item 2): the CI install has no HUD scheme, so `VguiHud.Think` returns
    /// before any listener hears them, and nothing downstream can show which flags they carried.
    /// </remarks>
    internal IReadOnlyList<HudGameEvent> HudEventsHeard { get; private set; } = [];

    /// <summary>Whether a pre-roll's HUD frame is running, whose script sounds <see cref="HudSound"/> deals (B876).</summary>
    private bool _preRollHud;

    /// <summary>
    /// One tick of a seek's HUD pre-roll, not painted (D270, D275, above Valve; B876): its events and user messages, as the
    /// playthrough's frame at that tick heard them. The pre-roll's first tick resets the HUD (the seek forgot it).
    /// </summary>
    /// <param name="demo">The demo.</param>
    /// <param name="tick">The tick heard.</param>
    /// <param name="window">
    /// Whether the tick is one of the scene's window (<see cref="PreRollTicks"/>), which renders its frame:
    /// its script sounds are dealt into the pre-roll's deck. Before the window its sounds are no deck's: the HUD's are the
    /// view's (D272). Either way its events carry the flags the host's frame before computed.
    /// </param>
    /// <remarks>
    /// The HUD follows the watched player, so this is a view-dependent source of deals; with the HUD heard over the pre-roll,
    /// the landing's overlay reads on from the tick before, as the playthrough's frame does. No callouts, as a skip had none
    /// (B752): the freeze cam places them from a drawn view. *Interpolated*: a tick before the window is heard with the scene
    /// as the pre-roll left it — no target ID traces it, and nothing in the HUD reads the posed scene but those.
    /// </remarks>
    private void HearHud(DemoMoments demo, int tick, bool window)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_vguiHud is not { } hud)
        {
            return;
        }

        // What the host standing on the tick read (D283 group G), as a played frame's HUD hears it.
        (bool reset, IReadOnlyList<Core.Scene.SceneGameEvent> crossed, IReadOnlyList<Core.Scene.SceneUserMessage> messages) =
            _hudEvents.Advance(demo.IntervalPerTick, demo.Host, tick);

        HudEventsHeard = HudEventFeed.ResolveFrame(crossed, _window?.MapName() ?? string.Empty);
        _preRollHud = window;
        _hudReplaying = reset || !window;
        hud.Viewport.PreRolls = true;
        hud.AtDemosStart = tick == demo.FirstTick;

        try
        {
            hud.Frame(HudStateAt(tick) with { FreezeCallouts = null }, HudEventsHeard, reset, messages, paint: false);
        }
        finally
        {
            _preRollHud = false;
            _hudReplaying = false;
            hud.Viewport.PreRolls = false;
        }
    }

    /// <summary>
    /// The HUD's reset at a pre-roll's first tick (D275): the feed hears from there, or — from the demo's first tick —
    /// everything before it, and the clock lands a reach on.
    /// </summary>
    private void BeginHudPreRoll(DemoMoments demo, int first)
    {
        _hudEvents.Forget(first > demo.FirstTick ? first - 1 : int.MinValue / 2);
        ForgetHudLanding();
        _vguiHost?.Materials?.Restart();
        _hudApproximate = false;
        _hudSettlesAt = null;
        HudPreRolls++;
    }

    /// <summary>Forgets a landing no frame read; the clock goes on from it all the same (B1012).</summary>
    private void ForgetHudLanding()
    {
        _hudClockFloor = _hudLanding?.Clock ?? _hudClockFloor;
        _hudLanding = null;
    }

    /// <summary>Every HUD pre-roll begun — a seek's or an overlay's — since the presenter was made, for the tests' counts (D276).</summary>
    internal int HudPreRolls { get; private set; }

    /// <summary>
    /// When the HUD of a paused frame that was loaded again owes its pre-roll (<see cref="StepSkip"/>), or null. **Not at once and not in one call**:
    /// it takes seconds late in a match, and an edge dragged gives a new size every frame.
    /// </summary>
    private double? _hudSettlesAt;

    /// <summary>How long a paused window keeps one size before its HUD is worked out for it.</summary>
    internal const double HudSettleSeconds = 0.5;

    /// <summary>Starts that wait again, if one runs: an edge held still in the middle of a drag is not a size kept.</summary>
    public void HoldHudSettle()
    {
        if (_hudSettlesAt is not null && _window is { } window)
        {
            _hudSettlesAt = window.RealSeconds() + HudSettleSeconds;
        }
    }

    /// <summary>Whether the HUD on screen came from a cheap reset (D276), so the first frame after reverse play runs the pre-roll.</summary>
    private bool _hudApproximate;

    /// <summary>Whether the last pre-roll threw, so a second that throws is not retried; a finished pre-roll clears it.</summary>
    private bool _hudPreRollRetried;

    /// <summary>
    /// **A reverse-play frame's cheap reset** (D276, above Valve; B876 fix 17): no pre-roll — the reset frame hears its own
    /// tick's events only, reads the host's carry (the tip, duck level-ups, the item walk) and the speakers. Roughly right
    /// while moving; the first frame after reverse ends runs the pre-roll and is exact.
    /// </summary>
    /// <remarks>
    /// **Not the feed's window, as a reset heard before D275** (*measured*, fix 17's first draft): with no pre-roll the HUD's clock
    /// does not land a reach on, so the chat's lines of the frame before do not age out, and each step back printed the window's
    /// lines again — twenty copies of one line after twenty frames. Before D275 `VguiRichText.EndFades` ended them; D275 deleted
    /// it. So the kill feed is empty while reverse play runs (the reset clears it) and chat lines fade on as drawn.
    /// </remarks>
    private void CheapHudReset()
    {
        _hudEvents.Forget();
        _hudApproximate = true;
    }

    /// <summary>A seek's HUD reach in ticks under the feed's settings (<see cref="WindowReach.HudTicks"/>).</summary>
    private int HudReachOf(DemoMoments demo) => WindowReach.HudTicks(_hudEvents.Settings, HudEventFeed.Interval(demo.IntervalPerTick));

    /// <summary>
    /// **A reset frame no seek's pre-roll led to runs one first** (D275): a step back with no seek and the frame after reverse play,
    /// both before the frame is posed (B966), or the first overlay of a session whose opening seek ran before the HUD existed. It
    /// is a seek to the frame's own moment, run here to its landing:
    /// the one walk from the host's snapshot before the HUD's reach (D283 group G), whose every tick the HUD hears on the host
    /// standing on it, unpainted, so the frame reads on from the tick before as a seek's landing does.
    /// </summary>
    internal void HudPreRollBefore(DemoMoments demo, double tick)
    {
        bool finished = false;

        try
        {
            BeginRebuild(demo, (int)tick, tick);
            FinishSkip();
            finished = true;
        }
        finally
        {

            // A pre-roll that threw left the HUD half-built; the throw goes on to the viewer's unhandled-exception log with its
            // stack, and the next frame runs the pre-roll again rather than keep that HUD (D276 review; the owner: "so its not silent").
            // Once: a throw the data makes every time would otherwise throw, log and drain the log on every frame (review 2).
            _hudApproximate |= !finished && !_hudPreRollRetried;
            _hudPreRollRetried = !finished;
        }
    }

    /// <summary>
    /// The files the HUD reads: the install's <see cref="GameContent.HudArchives"/> — the chosen HUD over the stock files, the
    /// one view the level's preload reads too (B779 review 20 item 1) — remade there when the choice changes.
    /// </summary>
    private GameArchives? HudArchives() => _game?.HudArchives;

    /// <summary>The files the HUD was made from (<see cref="HudArchives"/>).</summary>
    private GameArchives? _hudFiles;

    /// <summary>
    /// **Another HUD chosen starts one anew** (B1062): surface, fonts, icons, layout and all, as TF2's restart does; there is no other way to change
    /// it there, since `hud_reloadscheme` reads no scheme file again (`LoadSchemeFromFileEx`, vgui2.dll 0x18000e6e0) and adds no icon
    /// (`RefreshHudTextures`, hud.cpp:825). What was on it, the chat and the kill feed, is heard again by the pre-roll the new one owes. Not under a
    /// seek, whose pre-roll is this HUD's; it waits for the landing.
    /// </summary>
    private void DropAnotherHuds()
    {
        if (_vguiHost is not { } host || ReferenceEquals(HudArchives(), _hudFiles) || _rebuild is not null || _heldSeek is not null)
        {
            return;
        }

        host.Shutdown();
        (_vguiHost, _vguiHud, _vguiTools, _vguiLoads) = (null, null, null, null);
        (_hudScripts, _hudHooks, _vguiResolverDevice) = (null, null, null);
        _hudDrawn = false;
        _hudApproximate = true;
        _hudAnewAt = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    /// <summary>When another HUD was begun, for the line that says what it took; 0 once said.</summary>
    private long _hudAnewAt;

    /// <summary>The HUD, its host and its material loads, made once per window and chosen HUD.</summary>
    private (VguiMaterialLoads<MapTexture> Loads, VguiSurfaceHost Host, VguiHud Hud) HudOf(HudWindow window)
    {
        DropAnotherHuds();

        if (_vguiHost is null)
        {
            _hudFiles = HudArchives();
        }

        // TF2's stock HUD by default (D193): a HUD in `custom/` is the user's to choose, not one the viewer picks up.
        // One decode per sheet: the load-time size query keeps the texture and the renderer's first draw takes it (B595 part 6).
        // All of the files this HUD was made from: one chosen while a seek runs waits, and this one draws on until then.
        GameArchives? files = _hudFiles;
        VguiMaterialLoads<MapTexture> loads = _vguiLoads ?? new VguiMaterialLoads<MapTexture>(ResolveVguiMaterial, () => _mapFiles);
        VguiSurfaceHost host = _vguiHost ?? new VguiSurfaceHost(
            path => files is null ? null : HudFile(path, _mapFiles, files.Read),
            path => files?.FullPathOnDisk(path),
            window.Gdi,
            new VguiTextureSizes(
                material => loads.Load(material) is { } texture ? (texture.MappingWidth, texture.MappingHeight) : (0, 0),
                () => files is null ? null : _mapFiles).Size)
        {
            Materials = files is null ? null : new Scene.Hud.VguiMaterials(
                material => MapAssets.ReadVguiMaterial(material, _mapFiles, files), texture => MapAssets.TextureFrames(texture, _mapFiles, files)),
        };
        VguiHud hud = _vguiHud ?? new VguiHud(host, _models) { CarryBefore = CarryBefore, Spectating = window.Spectating };

        return (loads, host, hud);
    }

    /// <summary>
    /// Loads the HUD's scheme and lays it out at a level's load, before the first frame draws it (B941): `CHud::Init` does so at
    /// the client DLL's load (hud.cpp:395-475), so TF2's first frame loads no HUD texture, where ours loaded 127 of them in it.
    /// Run behind the map read's barrier, which holds the render loop off (`ViewerPresenter._readingMap`), on the screen the
    /// last frame drew; with no frame drawn yet, or no install, the first frame loads it as before.
    /// </summary>
    /// <param name="conVars">The watcher's ConVars, which `cl_hud_minmode` and the `.res` conditions read.</param>
    /// <param name="particles">The level just read's particle systems and materials by name, which a `.res` `ParticleEffects`
    /// entry resolves at layout; null for none.</param>
    /// <param name="mapFiles">The level's own files; null for none.</param>
    /// <returns>Whether the scheme was loaded.</returns>
    public bool LoadHud(
        HudConVars conVars,
        (IReadOnlyDictionary<string, ParticleSystem>? Systems, IReadOnlyDictionary<string, ParticleMaterial>? Materials) particles,
        PakFile? mapFiles = null)
    {
        UseMapFiles(mapFiles);
        (int wide, int tall) = (_overlay.ViewportWidth, _overlay.ViewportHeight);

        if (_window is not { } window || window.Game() is not { } game || wide <= 0 || tall <= 0)
        {
            _renderLog.LogInformation("{Message}", $"hud scheme left to the first frame: no screen drawn yet ({wide}x{tall}) or no install");

            return false;
        }

        (_vguiLoads, _vguiHost, _vguiHud) = HudOf(window);
        _vguiHost.BeginFrame(wide, tall);

        // Wired as the overlay wires it (B941 review 2): `CHud::Init` builds the elements whole, and a seek may hear this HUD
        // before any overlay has run.
        WireHud(_vguiHud, game);

        // **Before the layout** (B941 review 3): `CTFParticlePanel::ApplySettings` resolves each effect's system as it reads
        // it (TfParticlePanel.cs:254), and only a `start` command retries one left without.
        (_vguiHud.Viewport.ParticleSystems, _vguiHud.Viewport.ParticleMaterials) = particles;
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        bool loaded = _vguiHud.LoadScheme(conVars);

        _renderLog.LogInformation(
            "{Message}",
            $"hud scheme loaded at the level's load: {loaded}, {wide}x{tall}, in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms");

        return loaded;
    }

    /// <summary>
    /// What the HUD reads from the install rather than the frame: the weapon scripts, the items and their attribute hooks,
    /// the class models and the sound emitters. The overlay wires it each frame, and a level's load before any (B941).
    /// </summary>
    /// <param name="hud">The HUD.</param>
    /// <param name="game">The open install.</param>
    private void WireHud(VguiHud hud, GameContent game)
    {
        GameArchives? files = _hudFiles;
        _hudScripts ??= new TfWeaponData(path => files?.Read(path));

        if (_hudHooks is null && game.Weapons.Items is { } items)
        {
            _hudHooks = new AttributeHooks(items);
            hud.Viewport.PlayerAttribute = _hudHooks.OnPlayer;
            hud.Viewport.WeaponAttribute = _hudHooks.OnItem;
            hud.Viewport.Items = items;
            hud.Viewport.PaintKits = game.Weapons.PaintKits;
            hud.Viewport.Weapons = game.Weapons;
        }

        hud.Viewport.Scripts = _hudScripts;
        hud.Viewport.ClassModels = game.Classes;
        hud.DeathNotice.SoundEmitter ??= PlayHudSound;
        hud.Chat.SoundEmitter ??= PlayHudSound;
        hud.MatchStatus.SoundEmitter ??= PlayHudSound;
        hud.ItemEffectMeters.SoundEmitter ??= PlayHudSound;
        hud.Viewport.SoundEmitter ??= PlayHudSound;
        hud.DamageAccount.HitSound ??= PlayHitSound;
    }

    /// <summary>This frame's VGUI: the client's HUD, then the tools panel and `CFPSPanel` on it above.</summary>
    /// <returns>The draw list.</returns>
    /// <remarks>
    /// Everything but the window size, the clock and the settings is <see cref="VguiHud"/> and <see cref="VguiTools"/>
    /// (D90). The meter is sampled every frame, drawn or not, because the frame-rate log reports it in exactly the
    /// headless case nobody watches. The HUD's state is `default` — not in game, so every element hidden — until the
    /// first element that reads the local player lands.
    /// </remarks>
    /// <param name="frame">What the window knows about the overlay.</param>
    /// <param name="device">The device, or null before there is one.</param>
    public VguiDrawList? BuildOverlay(in OverlayFrame frame, Device3D? device)
    {
        _overlay = frame;
        long partAt = Parts is null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();

        // **How long a paint forked at the last overlay's end would have had, and whether it would have stalled** (finding
        // 105 B7): until the next writer of what it reads — this frame's `Pack`, or, on a frame with no rebuild, this
        // overlay itself. The two kinds are kept apart, since a frame with no `Pack` has a far longer window, and the stall
        // is taken per frame against that frame's own forkable span. Spans other phases: never added into `hud`.
        if (Parts is { } windowParts && _overlayEndedAt != 0)
        {
            bool packed = _moment.PackedAt > _overlayEndedAt;
            long forkWindow = (packed ? _moment.PackedAt : partAt) - _overlayEndedAt;

            windowParts.Add(packed ? "hud window packed" : "hud window unpacked", forkWindow);

            if (packed)
            {
                windowParts.Count("hud packed frames");
            }

            if (_forkableLast > forkWindow)
            {
                windowParts.Add("hud stall", _forkableLast - forkWindow);
                windowParts.Count("hud stalled frames");
            }
        }

        // A scheme read before the install is open is empty, and an empty scheme's `Panel.BgColor` falls back to opaque
        // white — the viewport would fill the screen with it and keep it, since only a new size loads the scheme again.
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_window is not { } window || window.Game() is not { } game)
        {
            return null;
        }

        UseMapFiles(_overlay.Loaded?.Pak);
        (_vguiLoads, _vguiHost, _vguiHud) = HudOf(window);
        _vguiHud.Parts = Parts;
        _vguiTools ??= new VguiTools(_vguiHost);
        _vguiHud.Chat.CenterPrint ??= _vguiTools.CenterPrint.Print;
        _vguiTools.Parts = Parts;

        if (device is not null && !ReferenceEquals(device, _vguiResolverDevice))
        {
            device.SetVguiResolver(_vguiLoads.Take);
            _vguiResolverDevice = device;
        }

        // **A frame between a seek's batches runs no HUD frame** (D275): its pre-roll hears every tick a frame a tick, and a
        // frame at the transport's tick between them would be heard out of order — a think, its schedules and its walk at
        // another moment. It shows the HUD drawn last, as the scene shows the pose drawn last; the first one only begins the
        // surface, which the pre-roll's scheme is loaded at.
        if (_rebuild is not null && _hudDrawn)
        {
            return _vguiHost.List;
        }

        _ = _vguiHost.BeginFrame(_overlay.ViewportWidth, _overlay.ViewportHeight);
        WireHud(_vguiHud, game);
        partAt = Part("hud setup", partAt);
        _vguiHud.Viewport.ParticleSystems = _overlay.Loaded?.Assets?.ParticleSystemsByName;
        _vguiHud.Viewport.ParticleMaterials = _overlay.Loaded?.Assets?.ParticleMaterials;

        // No precache of the panels' models: each panel loads its own in the call, as the engine's do (`IMdlCache.LoadMdl`;
        // basemodelpanel.cpp:407, mdlpanel.cpp:185; B779 review 15), and what the paint packs is uploaded at the overlay's
        // end, before the draw (`MomentScene.UploadGrown`, below; review 16).
        _vguiHud.Crosshair.Settings = _overlay.Crosshair;

        partAt = Part("hud wiring", partAt);

        // Between a seek's batches, or while a seek is held (D292): the surface begun, the HUD wired, no frame heard (above).
        if (_rebuild is not null || _heldSeek is not null)
        {
            return _vguiHost.List;
        }

        int hudTick = _overlay.Tick;
        IReadOnlyList<HudGameEvent>? hudEvents = null;
        IReadOnlyList<Core.Scene.SceneUserMessage>? hudMessages = null;
        bool hudReset = false;

        if (_overlay.Demo is { } demo)
        {
            // A reset no seek's pre-roll led to runs its own first, so this frame reads on from the tick before (D275) — unless
            // reverse play is running under D276's policy, whose frames take the cheap reset; the first frame after it runs the
            // pre-roll once, reset or not.
            bool exact = (_overlay.ReverseHud ?? ExactWhenStopped.Instance).PreRolls(_overlay.Reversing);

            if (_hudEvents.Resets(hudTick, HudEventFeed.Interval(demo.IntervalPerTick)) || (_hudApproximate && exact))
            {
                if (exact)
                {
                    HudPreRollBefore(demo, hudTick);
                }
                else
                {
                    CheapHudReset();
                }
            }

            (hudReset, IReadOnlyList<Core.Scene.SceneGameEvent> crossed, hudMessages) = _hudEvents.Advance(demo.IntervalPerTick, demo.Host, hudTick);
            // Each event carries the flags of the render before its read, stamped by the host (`HudEventFeed.ResolveFrame`).
            hudEvents = HudEventFeed.ResolveFrame(crossed, _overlay.MapName ?? string.Empty);
            HudEventsHeard = hudEvents;
        }

        partAt = Part("hud events", partAt);
        HudState hudState = HudStateAt(hudTick);
        partAt = Part("hud state", partAt);

        _hudReplaying = hudReset;
        _vguiHud.AtDemosStart = hudTick == _overlay.Demo?.FirstTick;

        // An exact reset here had no pre-roll, so it is the demo's first tick, before which nothing was said (B1012).
        if (hudReset && !_hudApproximate)
        {
            _vguiHud.Chat.History.SetText(null);
        }

        int reloads = _vguiHud.Reloads;

        try
        {
            _vguiHud.Frame(
                hudState,
                hudEvents,
                hudReset,
                hudMessages,
                _overlay.ScoresHeld);
        }
        finally
        {
            _hudReplaying = false;
        }

        // **A paused frame stays the picture it was** (D279), and the `ResetHUD` of a new size or of `cl_hud_minmode` empties what only playing on
        // fills again: the HUD is then to be what a seek to its own tick draws. Playing, it resets as TF2's does, and this frame does too.
        if (_vguiHud.Reloads != reloads)
        {
            _hudSettlesAt = _animationHeld ? window.RealSeconds() + HudSettleSeconds : null;
        }

        partAt = Part("hud frame", partAt);
        _vguiTools.CenterPrint.Think(hudState.CurTime);
        _vguiTools.Frame(
            window.RealSeconds(),
            _overlay.LastFrameSeconds,
            _overlay.ShowFrameRate,
            window.Position(),
            _overlay.MapName);

        partAt = Part("hud tools", partAt);

        // **What the paint packed reaches the device before this frame draws** (B779 review 16): a panel loads its model in
        // the call (`IMdlCache.LoadMdl`), as the engine's load and draw in one frame (basemodelpanel.cpp:407, mdlpanel.cpp:185),
        // but the moment's upload (`MomentScene.Pack`) ran from the show, before this overlay, or not at all on a paused
        // still frame. On the UI thread with nothing in flight: the camera stage waited for the last frame's draw
        // (`FinishDrawBeforeEffects`), and `Device3D.UploadModels` takes the queue's lock itself.
        _moment.UploadGrown();
        _overlayEndedAt = Part("hud upload", partAt);
        _forkableLast = _vguiHud.ForkableTicks + _vguiTools.PaintTicks;
        Parts?.Add("hud forkable", _forkableLast);
        _hudDrawn = true;

        if (_hudAnewAt != 0)
        {
            _renderLog.LogInformation(
                "{Message}", $"another hud begun and drawn in {System.Diagnostics.Stopwatch.GetElapsedTime(_hudAnewAt).TotalMilliseconds:0} ms, its pre-roll included");
            _hudAnewAt = 0;
        }

        return _vguiHost.List;
    }

    /// <summary>Whether an overlay has been drawn, which a frame between a seek's batches shows again.</summary>
    private bool _hudDrawn;

    /// <summary>When the last overlay finished, for the `hud window` parts (finding 105 B7); 0 when not measuring.</summary>
    private long _overlayEndedAt;

    /// <summary>The last overlay's forkable span — HUD layout to paint end, plus the tools' paint — carried (finding 105 B7).</summary>
    private long _forkableLast;

    /// <summary>The parts of the frame's `camera` and `hud` phases for the rate line — set only for `--measure`, else null.</summary>
    public FrameParts? Parts { get; set; }

    /// <summary>Adds the time since <paramref name="since"/> to a part and returns now, to time the next; nothing unmeasured.</summary>
    internal long Part(string name, long since) => FrameParts.Lap(Parts, name, since);

    /// <summary>A VGUI material's texture, from the install — `DrawSetTextureFile`.</summary>
    private MapTexture? ResolveVguiMaterial(string material) =>
        _hudFiles is { } archives
            ? MapAssets.ResolveVguiMaterial(_renderLog, material, _mapFiles, archives, MaximumVguiTextureSize)
            : null;

    /// <summary>
    /// The map's own files, mounted before the install's while it is the level (B1350). ponytail: a picture two maps pack under one name stays the
    /// first one's on the graphics card until the viewer starts again.
    /// </summary>
    private PakFile _mapFiles = NoPak;

    private static readonly PakFile NoPak = PakFile.Read(ReadOnlyMemory<byte>.Empty);

    private void UseMapFiles(PakFile? files)
    {
        files ??= NoPak;

        if (!ReferenceEquals(files, _mapFiles))
        {
            _mapFiles = files;
            _vguiHost?.Materials?.Forget();
        }
    }

    /// <summary>
    /// A file the HUD asks for. A map's own stand first for a panel's layout alone, `resource/UI/…`, which a panel may load again at any time, as
    /// the objective's of player destruction does with the file its map names (tf_hud_robot_destruction_status.cpp:417). The schemes, the HUD's
    /// layout, its animations and its icons are read as the client starts, before any map is there.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="map">The map's files.</param>
    /// <param name="game">The install's.</param>
    /// <returns>Its bytes, or null.</returns>
    internal static byte[]? HudFile(string path, PakFile map, Func<string, byte[]?> game) =>
        path.Replace('\\', '/').StartsWith("resource/ui/", StringComparison.OrdinalIgnoreCase) ? map.AheadOf(game)(path) : game(path);

    /// <summary>The decode cap for VGUI textures, which are small and never want reducing.</summary>
    private const int MaximumVguiTextureSize = 4096;

    /// <summary>
    /// Wired into the HUD as its <c>HudSoundEmitter</c>: resolves a `game_sounds.txt` name the same way a world sound
    /// does (<see cref="HudSounds"/>) and hands it to the presenter, at the current tick, from the local player.
    /// </summary>
    /// <param name="scriptName">The script the HUD element asked for.</param>
    /// <remarks>
    /// **Silent while a seek replays the events before it.** They fired before the tick the viewer landed on, so the
    /// sounds they ask for were over before then — the notices are rebuilt, and a burst of every kill in the window is not.
    /// </remarks>
    private void PlayHudSound(string scriptName) => HudSound(_overlay.Tick, scriptName, _hudReplaying);

    /// <summary>The same for the sound of a hit, which has its own volume and pitch (tf_hud_account.cpp:598-615, B1309).</summary>
    private void PlayHitSound(TfHitSound hit) => HudSound(_overlay.Tick, hit.Script, _hudReplaying, (hit.Volume, hit.Pitch));
}
