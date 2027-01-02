using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What a window knows that a camera needs: the transport's tick, the tick last shown, and its own shape.</summary>
/// <param name="Tick">The transport's whole tick.</param>
/// <param name="ShownTick">The moment last shown, which may fall between ticks.</param>
/// <param name="Width">The viewport's width in pixels; zero before it has one.</param>
/// <param name="Height">The viewport's height in pixels; zero before it has one.</param>
/// <param name="FullScreenExclusive">Whether the window is full screen in the exclusive mode (`view.cpp:1077`'s "not windowed").</param>
public readonly record struct CameraWindow(int Tick, double ShownTick, int Width, int Height, bool FullScreenExclusive);

/// <summary>What the user and the window ask of the camera: at one shown tick, two equal ones are one view (B1000).</summary>
/// <param name="Mode">The mode in force.</param>
/// <param name="Followed">The entity followed, or null.</param>
/// <param name="Origin">The free camera's place, or null before it has one.</param>
/// <param name="Angles">The free camera's angles.</param>
/// <param name="Fov">The field of view.</param>
/// <param name="Window">The window's tick and shape.</param>
/// <param name="AutoDirector">Whether the chase camera takes the director's angles.</param>
/// <param name="Interpolating">Whether the bodies the camera follows are sampled as a playing frame's.</param>
public readonly record struct CameraAsked(
    CameraMode Mode, int? Followed, (float X, float Y, float Z)? Origin, (float Pitch, float Yaw) Angles, ViewFov Fov, CameraWindow Window,
    bool AutoDirector, bool Interpolating);

/// <summary>What the demo says of a tick that the device is set with beside the camera: the fog, the monitor's camera, the tonemap.</summary>
/// <param name="WorldFog">The fog in force (B139): `EnableWorldFog` runs in every view setup.</param>
/// <param name="SkyFog">The 3D sky's fog.</param>
/// <param name="MonitorCameras">The `point_camera`s the monitors render, in `DrawMonitors`' order; the last is the one shown.</param>
/// <param name="Tonemap">The tonemap controller's state.</param>
/// <param name="ClearFogColor">
/// The render context's fog color `SetClearColorToFogColor` reads (`viewrender.cpp:754-768`):
/// <see cref="DemoHost.ClearFogColor"/>.
/// </param>
/// <param name="ColorCorrection">The map's color tables and their weights (B1253); null for none.</param>
public readonly record struct TickFeeds(
    SceneFog? WorldFog, SceneFog? SkyFog, IReadOnlyList<ScenePointCamera> MonitorCameras, SceneTonemap Tonemap,
    (float Red, float Green, float Blue)? ClearFogColor = null, SceneColorCorrection? ColorCorrection = null)
{
    /// <summary>
    /// The main view's `zFar`, `GetZFar` at the shipped convars (<see cref="FreeCamera.MainViewFarZ"/>): the client's fog
    /// `farz` as its render start read it (<see cref="DemoHost.FogFarZ"/>), else `r_mapextents · 1.73205080757f`.
    /// </summary>
    /// <param name="host">The client, or null.</param>
    /// <returns>The far plane.</returns>
    public static float MainViewFarZ(DemoHost? host) => FreeCamera.MainViewFarZ(host?.FogFarZ);

    /// <summary>The feeds as the client's last frame left them; none without one.</summary>
    /// <param name="host">The client, or null.</param>
    /// <param name="tick">The transport's whole tick.</param>
    /// <returns>The feeds.</returns>
    public static TickFeeds Of(DemoHost? host, int tick) => host is null
        ? new(null, null, [], default)
        : new(host.WorldFog, host.SkyFog, host.MonitorsDrawn, host.Tonemap.At(tick), host.ClearFogColor, host.ColorCorrection.Current);
}

/// <summary>
/// Owns which camera the viewport is drawn through — the requested mode, the spectator, the free camera — and every
/// decision about entering, leaving, cycling and moving one (D90, D92, D214).
/// </summary>
/// <remarks>
/// **Moved out of the window whole.** The engine computes a view on the PLAYER and dispatches on observer mode —
/// `C_BasePlayer::CalcView` (`c_baseplayer.h:112`) to `CalcObserverView` to `CalcInEyeCamView`, `CalcChaseCamView` or
/// `CalcRoamingView` — and the mode beside the target is `C_HLTVCamera`'s (`hltvcamera.cpp`). None of it is a window's
/// there either; what a window has is its size, its tick and its input, which arrive as <see cref="CameraWindow"/> and
/// as arguments: a wheel notch, a drag in pixels, an action already resolved through the bindings.
///
/// **A point-of-view demo takes no manual camera** (D128, D188): <see cref="RefusedByTheDemo"/> is asked before every
/// change of mode, here, so no caller can forget it.
/// </remarks>
public sealed class CameraPresenter
{
    private readonly ICameraView _view;
    private readonly SpectatorView _spectator;
    private readonly ILogger _log;
    private readonly ILogger _renderLog;
    private readonly ILogger _spectateLog;
    private readonly Func<CameraWindow> _window;
    private readonly Func<DemoMoments?> _clientNow;
    private readonly Func<Core.Net.ServerConVars?> _serverNow;
    private readonly Func<LoadedMap?> _loadedNow;
    private readonly Func<ViewerSettings> _settingsNow;

    /// <summary>The open demo's client, as its owner holds it now.</summary>
    private DemoMoments? _client => _clientNow();

    /// <summary>The open map, as its owner holds it now.</summary>
    private LoadedMap? _loaded => _loadedNow();

    /// <summary>The window's settings as they are now.</summary>
    private ViewerSettings _settings => _settingsNow();

    /// <summary>Where the free camera is and how it is placed.</summary>
    private readonly FreeCameraController _freeCamera;

    /// <summary>Which camera the viewport is drawn through.</summary>
    /// <remarks>
    /// **Free by default, because after D98 there is no other kind.** The orthographic top-down
    /// camera is gone; what remains is the free camera and the first-person one, and a demo opens
    /// into the free camera.
    ///
    /// **A stale doc block sat above this one until 2026-08-26**, describing a deleted `_freeLook`
    /// bool — *"Off by default, because the top-down view is what this viewer is for"*. Two
    /// <c>&lt;summary&gt;</c> tags on one field, of which the compiler says nothing, and the first
    /// asserted the exact opposite of what the code now does. Residue of the ortho removal itself:
    /// the field went, its documentation did not.
    /// </remarks>
    private CameraMode _cameraMode
    {
        get;
        set
        {
            // Whoever changes it since has chosen, and the opening's own is let go (B1001).
            _beforeOpening = null;
            field = value;
        }
    }
    = CameraMode.Free;

    /// <summary>Composes the camera's parts. Nothing is placed until a camera is asked for.</summary>
    /// <param name="view">The window: its status line, its invalidation, its held keys, its headless exit.</param>
    /// <param name="spectator">Whose eyes the view uses.</param>
    /// <param name="loggers">The viewer's loggers, by area.</param>
    /// <param name="window">The window's tick and shape, asked for when a camera is.</param>
    /// <param name="client">The open demo's client as it is when asked.</param>
    /// <param name="server">The server's replicated ConVars as the demo player has read them when asked; null before it has read any.</param>
    /// <param name="map">The open map as it is when asked.</param>
    /// <param name="settings">The window's settings as they are when asked.</param>
    public CameraPresenter(
        ICameraView view,
        SpectatorView spectator,
        ILoggerFactory loggers,
        Func<CameraWindow> window,
        Func<DemoMoments?> client,
        Func<Core.Net.ServerConVars?> server,
        Func<LoadedMap?> map,
        Func<ViewerSettings> settings)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(spectator);
        ArgumentNullException.ThrowIfNull(loggers);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(settings);

        _view = view;
        _spectator = spectator;
        _window = window;
        _clientNow = client;
        _serverNow = server;
        _loadedNow = map;
        _settingsNow = settings;
        _log = loggers.CreateLogger("viewer");
        _renderLog = loggers.CreateLogger("render");
        _spectateLog = loggers.CreateLogger("spectate");
        _freeCamera = new FreeCameraController(_renderLog);
    }

    /// <summary>The demo's feeds at the transport's tick, for the device, read where the window read them: after the camera.</summary>
    /// <returns>
    /// The client's render: its local player's world and sky fog (the transition and the lerp on its frame clock), the monitors
    /// `DrawMonitors` drew with the fog each drew through, and its received tonemap.
    /// </returns>
    public TickFeeds FeedsNow() => TickFeeds.Of(_client?.Host, _window().Tick);

    /// <summary>
    /// What the server says of the map's areas to the player who records (B1214, <see cref="DemoHost.AreaState"/>), or null for the whole view: in a
    /// SourceTV demo, under `r_portalsopenall`, and through a free camera or one left in place, which he does not stand at (above Valve: it loses no
    /// room, D246).
    /// </summary>
    /// <returns>The state.</returns>
    public AreaState? AreasNow() =>
        !_followingAPlayer || _settings.PortalsOpenAll ? null : _client?.Host?.AreaState;

    /// <summary>What the map's occluders are asked by (B1229, <see cref="DemoHost.Occluders"/>): every view, a free camera's too.</summary>
    /// <returns>It; none before a demo.</returns>
    public Occlusion OcclusionNow() => new(_client?.Host?.Occluders ?? default, _settings.Occlusion);

    /// <summary>The mode the user asked for, which death does not change.</summary>
    public CameraMode Mode => _cameraMode;

    /// <summary>Whether first person is the mode asked for, which a dead target does not change.</summary>
    public bool AskedFirstPerson => _cameraMode == CameraMode.FirstPerson;

    /// <summary>Whether third person is the mode asked for.</summary>
    public bool AskedThirdPerson => _cameraMode == CameraMode.ThirdPerson;

    /// <summary>The first-person action: enters a player's eyes outright, rather than cycling to them.</summary>
    /// <returns>Always true: the key was the camera's.</returns>
    public bool EnterFirstPerson() => EnterCamera(CameraMode.FirstPerson);

    /// <summary>The third-person action: enters the chase camera outright.</summary>
    /// <returns>Always true: the key was the camera's.</returns>
    public bool EnterThirdPerson() => EnterCamera(CameraMode.ThirdPerson);

    /// <summary>The free-camera action: leaves the players outright (B851).</summary>
    /// <returns>Always true: the key was the camera's.</returns>
    public bool EnterFreeCamera() => EnterCamera(CameraMode.Free);

    /// <summary>The free camera's controller: where it is and how it is placed.</summary>
    public FreeCameraController Free => _freeCamera;

    /// <summary>Whether the free camera is the one asked for.</summary>
    public bool FreeLook => _freeLook;

    /// <summary>Whether the viewport is drawn through a player's eyes.</summary>
    public bool FirstPerson => _firstPerson;

    /// <summary>
    /// Shorthand for the free camera, so the flight and drag handlers read as they did.
    /// </summary>
    /// <remarks>
    /// **Kept deliberately rather than replaced everywhere.** A dozen sites ask "is the free camera
    /// on" to decide whether a drag turns the view or pans the map, and rewriting each to compare
    /// against an enum would be a dozen chances to write the comparison backwards for no gain. The
    /// mode is the state; this is a reading of it.
    /// </remarks>
    private bool _freeLook => _cameraMode == CameraMode.Free;

    /// <summary>The mode actually drawn through, which death can change.</summary>
    /// <remarks>
    /// **`_cameraMode` is what the user ASKED for; this is what the engine allows.** A dead target
    /// cannot be watched from inside his head, so `C_HLTVCamera::CalcInEyeCamView` hands to the
    /// chase camera — see <c>SpectatorView.Effective</c> for the citation.
    ///
    /// **Everything that asks "are we in first person" must ask THIS**, because the answer carries
    /// more than the camera: the viewmodel is drawn only in first person
    /// (<c>ShouldDrawViewModel</c>), and the followed player is hidden only in first person. Reading
    /// the requested mode instead would draw a weapon over a chase view and hide the very player
    /// the chase camera is pointed at.
    /// </remarks>
    private CameraMode _effectiveMode =>
        _spectator.Effective(_window().Tick, _cameraMode);

    /// <summary>Whether the viewport is drawn through a player's eyes.</summary>
    private bool _firstPerson => _effectiveMode == CameraMode.FirstPerson;

    /// <summary>Whether the camera is pointed at a player at all, from inside or behind.</summary>
    /// <remarks>
    /// **The engine's observer-mode gate, which is a range and not an equality.** `spec_next` and
    /// `spec_prev` both run under `if ( GetObserverMode() &gt; OBS_MODE_FIXED )`
    /// (<c>player.cpp:6643</c> and <c>:6661</c>), and `shareddefs.h:493` orders the modes so that
    /// `OBS_MODE_IN_EYE` and `OBS_MODE_CHASE` are the two directly above `OBS_MODE_FIXED`. So
    /// cycling targets is a property of following somebody, not of being inside their head.
    ///
    /// **Distinct from <see cref="_firstPerson"/> and it must stay distinct.** That one decides the
    /// viewmodel and whether the followed player is hidden, which really are first-person-only
    /// (<c>ShouldDrawViewModel</c>). Widening it would draw a weapon over the chase view; this is a
    /// second question with a wider answer, asked by the things that care who is followed.
    ///
    /// **`OBS_MODE_ROAMING` is also above the gate and the free camera is deliberately excluded**
    /// (D135). A roaming spectator in TF2 looks with raw mouse movement, so its `+attack` is free;
    /// here the left button is the look-around drag, and a click that both turned the camera and
    /// jumped to another player would fight itself. Stated as a decision rather than left as an
    /// oversight — see <c>Click_TheCycleTargetButton_InTheFreeCamera_DoesNotCycle</c>, which pins it.
    /// </remarks>
    private bool _followingAPlayer =>
        _effectiveMode is CameraMode.FirstPerson or CameraMode.ThirdPerson;

    /// <summary>The camera that stays where the last view was (B1108).</summary>
    private HeldCamera _held = new();

    /// <summary>`m_iTraget1`: whom a view last followed, or a camera that stays put was given.</summary>
    private int? _heldTarget;

    /// <summary>Whether that camera, and not the watcher, picked whom the spectator follows.</summary>
    private bool _pickedByHolding;

    /// <summary>Whether the next view is the free camera's flight's own, which the frame's follows with the same time.</summary>
    private bool _flown;

    /// <summary>Whether this demo has said it has no such camera: a `+` bind that ends in `spec_mode` asks at every press.</summary>
    private bool _saidNoHolding;

    /// <summary>The number of a mode without a view, while <see cref="CameraMode.Kept"/> is on.</summary>
    private int _keptMode;

    /// <summary>Whether the view stays where the last one was.</summary>
    private bool _holding => _cameraMode is CameraMode.Fixed or CameraMode.Kept;

    /// <summary>`C_HLTVCamera::GetMode`: the mode asked for, by TF2's number (`shareddefs.h:491-501`).</summary>
    public int ObserverMode => _cameraMode switch
    {
        CameraMode.FirstPerson => ObserverModes.InEye,
        CameraMode.ThirdPerson => ObserverModes.Chase,
        CameraMode.Fixed => ObserverModes.Fixed,
        CameraMode.Kept => _keptMode,
        _ => ObserverModes.Roaming,
    };

    /// <summary>Where the free camera is, once it has been placed.</summary>
    /// <remarks>
    /// **A position, not an orbit.** Orbiting a point was the first version and it could not do the
    /// one thing the view was added for: a side-on look at a player. The orbit centre sat at the
    /// middle of the map's height range, so levelling the camera looked out well above everybody's
    /// heads, and there was no way to bring it down — the owner's "not low enough for actual side
    /// on, and the camera doesn't move".
    ///
    /// So the camera flies. The orbit maths is still what PLACES it on entry, which keeps whatever
    /// the map view was centred on in the middle of the first frame.
    /// </remarks>
    private (float X, float Y, float Z)? _freeOrigin
    {
        get => _freeCamera.Origin;
        set => _freeCamera.Origin = value;
    }

    /// <summary>Where `mat_leafvis` measures from: the free camera's own origin, so the box is the leaf the VIEWER is in.</summary>
    public (float X, float Y, float Z) LeafEye => _freeOrigin ?? FreeLookCamera().Origin;

    /// <summary>The free camera, orbiting whatever the top-down view is centred on.</summary>
    /// <remarks>
    /// **Orbits the same point the map view is looking at**, so toggling between them does not
    /// move the subject — drag the map to a player, switch, and that player is still in the middle.
    ///
    /// The height it orbits is the middle of the map's own vertical range rather than the ground:
    /// a focus at floor level puts half the picture below the world, and the range is already known
    /// because the depth projection needs it.
    /// </remarks>
    /// <summary>The view matrix for whichever camera is active.</summary>
    /// <returns>Sixteen floats for the camera constant buffer.</returns>
    /// <remarks>
    /// **One chooser rather than a conditional at each draw site.** There are two places that set
    /// the camera — the world draw and the resize path — and they were a copied ternary apart.
    /// Adding a third mode to a copied ternary is how the viewer's two drawing paths drifted until
    /// one of them stopped showing decals.
    ///
    /// First person falls back rather than failing: a demo can lose its subject mid-playback — the
    /// recorded view runs out before the first packet, and a spectated player can leave — and a
    /// black screen would read as a rendering fault rather than as the end of the material.
    /// </remarks>
    /// <remarks>
    /// **Zero seconds, because projecting the map is not a frame.** It happens on load, on resize
    /// and when the world asks to be re-projected, so advancing the chase camera's wall recovery
    /// from here would ease it by an amount that depends on how often the map was invalidated.
    /// </remarks>
    public float[] ViewMatrix() => ViewCameraNow(0d).ToMatrix();

    /// <summary>What the camera is asked for now. Builds no camera: the chase camera's sweep and its wall recovery are a drawn frame's.</summary>
    /// <returns>Everything that picks the view but the map, whose arrival is not the user's doing.</returns>
    public CameraAsked Asked() =>
        new(_effectiveMode, FollowedEntity(), _freeCamera.Origin, _freeCamera.Angles, ViewFovNow(), _window(),
            _spectator.AutoDirector, _spectator.Interpolating?.Invoke() ?? true);

    /// <summary>The camera this frame is seen through, whichever mode is on.</summary>
    /// <returns>The first-person camera when there is one and the mode asks for it, else the free one.</returns>
    /// <remarks>
    /// **One answer to "which camera", because two things now derive from it** — the projection and
    /// the view frustum the draw culls against. A frustum built from the free camera while the
    /// picture is drawn through a player's eyes would cull the geometry the viewer is looking at.
    /// </remarks>
    /// <remarks>
    /// **Only the active mode's camera is built**, as `C_BasePlayer::CalcView` dispatches to one of `CalcInEyeCamView`,
    /// `CalcChaseCamView` or `CalcRoamingView`. All three were built every frame, and the chase camera's world sweep then cost
    /// 16 ms a frame in the free camera: measured paused on `z1800` after the playback UI test, `camera` 1.3 → 16.3 ms,
    /// which made every automation call after it slow. Building it eagerly also advanced its wall recovery
    /// (`m_flLastDistance`) on frames that were not chasing.
    /// </remarks>
    public FreeCamera ViewCameraNow(double seconds) =>
        ViewCamera.Active(
            _effectiveMode,
            _effectiveMode == CameraMode.FirstPerson ? FirstPersonCamera() : null,
            _effectiveMode == CameraMode.ThirdPerson ? ChaseCamera(seconds) : null,
            FreeLookCamera(),
            _holding ? HeldView() : null);

    /// <summary>The view of one drawn frame: <see cref="ViewCameraNow"/>, and the frame's step of the camera that stays in place (B1108).</summary>
    /// <param name="demoSeconds">Demo time since the last frame.</param>
    /// <param name="seconds">How long the frame was: the engine turns that camera on `realtime`.</param>
    /// <param name="paused">Whether the viewer is paused, which holds it (above Valve, D279).</param>
    /// <returns>The camera.</returns>
    public FreeCamera FrameView(double demoSeconds, double seconds, bool paused)
    {
        // Paused, or the flight's view before the frame's: no time of its own.
        double passed = paused || _flown ? 0d : seconds;
        _flown = false;

        if (_holding)
        {
            StepHeld(_window().ShownTick, passed, paused);
            return ViewCameraNow(demoSeconds);
        }

        if (_followingAPlayer)
        {
            TakeTarget(FollowedEntity());
        }

        FreeCamera view = ViewCameraNow(demoSeconds);
        Follow(view, turned: _effectiveMode == CameraMode.ThirdPerson, passed);
        return view;
    }

    /// <summary>One frame of the camera that stays put: `CalcFixedView`, or nothing at all in a mode `CalcView` has no case for.</summary>
    private void StepHeld(double tick, double seconds, bool paused)
    {
        TakeTarget(_spectator.Spectating);

        if (_cameraMode == CameraMode.Kept)
        {
            _held.Wait(seconds);
        }
        else if (paused)
        {
            _held.Hold(_spectator.LivingTarget(tick));
        }
        else
        {
            _held.Turn(_spectator.LivingTarget(tick), seconds);
        }
    }

    private void Follow(FreeCamera view, bool turned, double seconds) =>
        _held.Follow(new(view.Origin.X, view.Origin.Y, view.Origin.Z), view.Angles, turned, seconds);

    private void TakeTarget(int? target)
    {
        if (target != _heldTarget)
        {
            _heldTarget = target;
            _held.Retarget();
        }
    }

    private FreeCamera HeldView() =>
        new FreeCamera { Origin = (_held.Origin.X, _held.Origin.Y, _held.Origin.Z), Angles = _held.Angles, Aspect = Aspect }
            .WithFieldOfView(ViewFovNow().Rendered(Aspect, FovRestricted()));

    /// <summary>
    /// Where the ears are: the camera drawn through, whichever it is (B1042). Behind a player they were at the free camera, wherever that
    /// had been left.
    /// </summary>
    /// <returns>The camera; null in first person with nobody's eyes to use.</returns>
    public FreeCamera? Ears() => FirstPerson ? FirstPersonCamera() : ViewCameraNow(0d);

    /// <summary>
    /// The view entity, whose own sounds are at the ears: whoever's eyes are used, and in a point-of-view demo its recorder while the view is his
    /// own, though his camera is out behind him (`svc_ServerInfo`'s player slot + 1, `docs/findings/31-game-audio.md`), so his own sounds stay his
    /// while he taunts. Not a camera the watcher placed in such a demo, which hears him from where it stands.
    /// </summary>
    /// <returns>The entity, or null for a camera that is nobody's.</returns>
    public int? EarsIn() => FirstPerson || (AskedFirstPerson && _client is { HasRecordedView: true }) ? FollowedEntity() : null;

    /// <summary>The camera for the third-person view, or <c>null</c> when there is no target.</summary>
    /// <remarks>
    /// Sibling of <see cref="FirstPersonCamera"/>, and it follows the same target for the reason
    /// recorded on <c>SpectatorView.Chase</c>: `C_HLTVCamera` keeps one target with a mode beside
    /// it, so two independent choices would let the modes drift apart.
    /// </remarks>
    /// <summary>The camera for the third-person view, or <c>null</c> when there is no target.</summary>
    /// <param name="seconds">
    /// Demo time since the last frame, which advances the wall clip's recovery. Zero from anything
    /// that is not the per-frame view setup, so only the frame advances it.
    /// </param>
    /// <remarks>
    /// Sibling of <see cref="FirstPersonCamera"/>, and it follows the same target for the reason
    /// recorded on <c>SpectatorView.Chase</c>: `C_HLTVCamera` keeps one target with a mode beside
    /// it, so two independent choices would let the modes drift apart.
    /// </remarks>
    private FreeCamera? ChaseCamera(double seconds) => ChaseCameraAt(_window().ShownTick, seconds);

    private FreeCamera? ChaseCameraAt(double tick, double seconds) =>
        _spectator.Chase(tick, Aspect, seconds)?.WithFieldOfView(ViewFovNow().Rendered(Aspect, FovRestricted()));

    /// <summary>
    /// The camera the view would be seen through at <paramref name="tick"/>, in the mode on now: a seek's pre-roll culls its
    /// window's ticks with it (D271, the lead's design), so what each of them sets up bones for and light-averages is what
    /// playing through that tick would have drawn. **The free camera is the user's camera now**, which no tick moves. Each tick
    /// is a frame of the playthrough, one tick long, so the chase camera's wall recovery and the held camera's turn step by it.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The camera.</returns>
    public FreeCamera ViewCameraAt(double tick)
    {
        if (_holding)
        {
            StepHeld(tick, _spectator.SecondsPerTick, paused: false);
            return HeldView();
        }

        return ViewCamera.Active(
            _effectiveMode,
            _effectiveMode == CameraMode.FirstPerson ? FirstPersonCameraAt(tick) : null,
            _effectiveMode == CameraMode.ThirdPerson ? ChaseCameraAt(tick, _spectator.SecondsPerTick) : null,
            FreeLookCamera());
    }

    /// <summary>Whether the fov's widening stops at 1.85:1 this frame — `view.cpp:1077-1078`, `ViewFov.RestrictsAspect`.</summary>
    /// <remarks>
    /// `sv_restrict_aspect_ratio_fov` is the SERVER's, so it is the demo's: 1 unless a `net_SetConVar` said otherwise
    /// (*interpolated*: the default, which the engine declares and the SDK does not publish). The viewer is a window
    /// unless it is full screen in the exclusive mode.
    /// </remarks>
    private bool FovRestricted()
    {
        string? sent = _serverNow()?.Value(ViewFov.RestrictAspectConVar);

        return ViewFov.RestrictsAspect(
            sent is null ? 1 : Core.Net.ConVarNumber.GetInt(sent),
            windowed: !(_window().FullScreenExclusive),
            _client?.MaxClients ?? 0);
    }

    /// <summary>The view's field of view this frame — <see cref="SpectatorView.Fov"/>, which every camera takes.</summary>
    /// <remarks>
    /// `curtime` is the client's, the clock `m_flFOVTime` is stamped on.
    /// </remarks>
    public ViewFov ViewFovNow() => _spectator.Fov(_window().Tick, _effectiveMode, _settings.DemoFovOverride, CurTimeNow());

    /// <summary>The local player's `GetFOVDistanceAdjustFactor()` this frame — <see cref="SpectatorView.DistanceFactor"/>.</summary>
    public float DistanceFactorNow() => _spectator.DistanceFactor(_window().Tick, _settings.DemoFovOverride, CurTimeNow());

    private float CurTimeNow() => _client?.ServerTime ?? _window().Tick * _spectator.SecondsPerTick;

    /// <summary>Enters or leaves the first-person view, saying why when it cannot be entered.</summary>
    /// <returns>Whether the key was handled.</returns>
    /// <remarks>
    /// **Refusing has to be visible.** A key that silently does nothing reads as a broken key, and
    /// the reason it can refuse is a real property of the demo rather than a failure — a recording
    /// with nobody in it has no eyes to borrow.
    /// </remarks>
    /// <summary>Enters a camera mode outright, rather than cycling to it.</summary>
    /// <param name="mode">The mode wanted.</param>
    /// <returns>Always true: the key was ours whether or not the mode could be entered.</returns>
    /// <remarks>
    /// **Both player modes need a target, and acquiring one is what can fail** — a demo with nobody
    /// worth following has no eye and nothing to chase. `SpectatorView.Enter` already answers that
    /// question and says why when the answer is no, so this reuses it rather than asking again.
    ///
    /// **Failing to enter leaves the mode alone rather than dropping to Free.** The user asked for a
    /// view they cannot have; taking away the one they were in as well would be a second surprise.
    /// </remarks>
    public bool EnterCamera(CameraMode mode)
    {
        // **Before anything else, because a refused mode must change nothing** (D128). The key was
        // still ours — returning true stops it falling through to whatever else Space means.
        if (RefusedByTheDemo(mode))
        {
            return true;
        }

        // `C_HLTVCamera::SetMode` returns where the mode is the one it has (`hltvcamera.cpp:549-550`); a kept one is by its number (`SetObserverMode`).
        if (mode == _cameraMode && mode != CameraMode.Kept)
        {
            return true;
        }

        CameraMode leftFrom = _cameraMode;

        if (mode is CameraMode.Fixed or CameraMode.Kept)
        {
            // With no demo there is no local player, and `spec_mode` returns (`SpectatorGUI.cpp:832-835`).
            if (_client is null)
            {
                return true;
            }

            // From the view as it is, where no frame has been drawn of it yet, and with whom it follows: picked by nobody he would be chosen anew
            // each tick, where `m_iTraget1` stays until a command changes it (`hltvcamera.cpp:568-573`).
            if (!_holding)
            {
                Follow(ViewCameraNow(0d), turned: false, 0d);

                if (_spectator.Spectating is null)
                {
                    _spectator.Spectating = _followingAPlayer ? FollowedEntity() : _heldTarget;
                    _pickedByHolding = true;
                }
            }

            _cameraMode = mode;
            _view.CameraChanged();
            _renderLog.LogInformation(
                "{Message}", mode == CameraMode.Fixed ? "fixed camera on: it stays here and turns to the player" : $"mode {_keptMode} has no view: the camera stays here");

            return true;
        }

        if (mode == CameraMode.Free)
        {
            _cameraMode = CameraMode.Free;
            _view.CameraChanged();

            // **Leaving has to say so, and this line was missing.** Every other mode change is
            // logged, so a silent one is invisible to anything reading the log — including the UI
            // suite, which waits for it to know the camera came back. The cycle reached Free
            // correctly and appeared to skip straight past it, which reads as a broken cycle rather
            // than as a missing sentence.
            //
            // Named for the mode being LEFT, since "first person off" is untrue when the camera was
            // chasing; the shared tail is what a reader waits on.
            _renderLog.LogInformation(
                "{Message}",
                leftFrom switch
                {
                    CameraMode.ThirdPerson => "third person off, back to the free camera",
                    CameraMode.FirstPerson => "first person off, back to the free camera",
                    CameraMode.Fixed => "fixed camera off, back to the free camera",
                    _ => $"mode {_keptMode} off, back to the free camera",
                });

            return true;
        }

        FirstPersonEntry entry = _spectator.Enter(_window().Tick, Aspect);

        if (!entry.Entered)
        {
            _renderLog.LogWarning("{Message}", entry.Message);
            _view.Say(entry.Status);

            return true;
        }

        _cameraMode = mode;
        _view.CameraChanged();

        // **Third person says so in its own words.** `Enter`'s message is about acquiring a target,
        // which both player modes share; without a line naming the MODE, a log cannot distinguish
        // watching through a player's eyes from watching over his shoulder — and those look very
        // different on screen while producing identical target messages.
        _renderLog.LogInformation(
            "{Message}",
            mode == CameraMode.ThirdPerson
                ? $"third person on, chasing {entry.Message}"
                : entry.Message);

        return true;
    }

    /// <summary>Moves to the next camera mode, which is what TF2's "Switch Camera Mode" does.</summary>
    /// <remarks>
    /// **Three modes, because the engine has three and cycles them.** A TF2 spectator's mode runs
    /// through `OBS_MODE_IN_EYE`, `OBS_MODE_CHASE` and `OBS_MODE_ROAMING` (`shareddefs.h:490`), and
    /// `C_HLTVCamera::ToggleChaseAsFirstPerson` (`hltvcamera.cpp:843`) flips between the first two
    /// directly. This viewer had only two, so third person was unreachable from the key TF2 puts
    /// the cycle on — the commands `firstperson` and `thirdperson` were the only way in.
    ///
    /// Free comes last so the cycle ends where a viewer with no target can always sit, which is the
    /// same reason D98 makes it the fallback.
    /// </remarks>
    /// <remarks>
    /// **One up from the number held, as `spec_mode` counts** (`SpectatorGUI.cpp:852-861`, B1108): past roaming to in-eye, never to the point of interest.
    /// </remarks>
    public bool CycleCameraMode()
    {
        int next = ObserverMode + 1;

        if (next > ObserverModes.Roaming)
        {
            next = ObserverModes.InEye;
        }
        else if (next == ObserverModes.PointOfInterest)
        {
            next = ObserverModes.Roaming;
        }

        return SetObserverMode(next);
    }

    /// <summary>`spec_mode n` (`SpectatorGUI.cpp:847-864`): any number is taken, one without a view too (B1108).</summary>
    /// <param name="mode">The number.</param>
    /// <returns>Always true: the key was the camera's.</returns>
    public bool SetObserverMode(int mode)
    {
        switch (mode)
        {
            case ObserverModes.InEye:
                return EnterCamera(CameraMode.FirstPerson);
            case ObserverModes.Chase:
                return EnterCamera(CameraMode.ThirdPerson);
            case ObserverModes.Roaming:
                return EnterCamera(CameraMode.Free);
            case ObserverModes.Fixed:
                return EnterCamera(CameraMode.Fixed);
            default:
                if (mode == ObserverMode)
                {
                    return true;
                }

                _keptMode = mode;
                return EnterCamera(CameraMode.Kept);
        }
    }

    /// <summary>Refuses a camera this demo cannot answer, saying why — the D128 lock.</summary>
    /// <param name="wanted">The mode about to be entered.</param>
    /// <returns>True when the mode was refused and reported; the caller should change nothing.</returns>
    /// <remarks>
    /// **The rule is <see cref="SpectatorView.Refuses"/>; this is only the reporting.** A
    /// point-of-view recording is locked to the recorder's view because entities outside his
    /// visibility were never transmitted — the refusal names that, in the log and the status bar,
    /// because a key that silently does nothing reads as a broken key.
    ///
    /// **The headless instrument is exempt, and deliberately.** `TF2VIEW_CAMERA` places a camera
    /// for a capture or a measurement; refusing it would blind this project's own instruments on
    /// every point-of-view specimen. An explicitly placed camera is a measurement, not playback —
    /// the lock is about what a VIEWER offers, and the environment variable is not offered, it is
    /// typed.
    /// </remarks>
    private bool RefusedByTheDemo(CameraMode wanted)
    {
        if (Environment.GetEnvironmentVariable(FreeCameraController.CameraVariable)
            is { Length: > 0 })
        {
            return false;
        }

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_spectator.Refuses(wanted) is not { } refusal)
        {
            return false;
        }

        if (wanted is CameraMode.Fixed or CameraMode.Kept)
        {
            if (_saidNoHolding)
            {
                return true;
            }

            _saidNoHolding = true;
        }

        _renderLog.LogWarning("{Message}", refusal.Message);
        _view.Say(refusal.Status);

        return true;
    }

    public bool ToggleFirstPerson()
    {
        // **The REQUESTED mode, not the effective one.** A dead target is drawn in third person, so
        // `_firstPerson` reads false while the user is still in the first-person mode — asking that
        // here would make this key try to ENTER a mode the user is already in, and leaving would
        // become impossible for the whole of a death.
        if (_cameraMode == CameraMode.FirstPerson)
        {
            // Leaving first person is entering the free camera, so the D128 lock applies to the
            // exit exactly as it does to the cycle: on a point-of-view recording there is nowhere
            // to leave TO.
            if (RefusedByTheDemo(CameraMode.Free))
            {
                return true;
            }

            _cameraMode = CameraMode.Free;
            _view.CameraChanged();
            _renderLog.LogInformation("{Message}", "first person off, back to the free camera");
            return true;
        }

        FirstPersonEntry entry = _spectator.Enter(_window().Tick, Aspect);

        if (!entry.Entered)
        {
            _renderLog.LogWarning("{Message}", entry.Message);
            _view.Say(entry.Status);
            return true;
        }

        _cameraMode = CameraMode.FirstPerson;
        _view.CameraChanged();

        _renderLog.LogInformation("{Message}", entry.Message);

        return true;
    }

    /// <summary>Whose eyes the first-person camera is in, or <c>null</c> when it is not in any.</summary>
    /// <remarks>
    /// **The same choice the camera makes, asked separately** — the camera needs a position and
    /// the renderer needs an entity to hide, and deriving one from the other would let them
    /// disagree. On a point-of-view demo it is the recorder; on a SourceTV demo it is whoever is
    /// being spectated.
    /// </remarks>
    public int? FollowedEntity() => Followed(_window().Tick);

    /// <summary>The viewport's width over its height, which is all a camera needs from a window.</summary>
    /// <remarks>16:9 before the control has a size, so a camera built during construction is sane.</remarks>
    public float Aspect =>
        _window().Height > 0
            ? _window().Width / (float)_window().Height
            : 16f / 9f;

    /// <summary>The camera for the first-person view, or <c>null</c> when there is none.</summary>
    /// <remarks>
    /// **The field of view is the view's, as in the free camera**: `CalcInEyeCamView` and `CalcChaseCamView` both end with
    /// `fov = GetFOV()` (c_baseplayer.cpp:1609, :1751). Both cameras were built at the compiled-in 90 and ignored the setting.
    /// </remarks>
    public FreeCamera? FirstPersonCamera() => FirstPersonCameraAt(_window().ShownTick);

    private FreeCamera? FirstPersonCameraAt(double tick) =>
        _spectator.Eye(tick, Aspect)?.WithFieldOfView(ViewFovNow().Rendered(Aspect, FovRestricted()));

    /// <summary>The free camera, placed by the controller if nothing has placed it yet.</summary>
    /// <remarks>
    /// **All that is left here is the aspect ratio** (D90). Placing a camera, parsing a placement
    /// and framing a map are presenter work and moved to <see cref="FreeCameraController"/>; the
    /// viewport's width over its height is the only part that needs a window, and it is one float.
    /// </remarks>
    public FreeCamera FreeLookCamera()
    {
        // **Read from the settings every time, not captured once.** A config can be reloaded while
        // the viewer runs, and a field of view latched at construction would ignore it — which is
        // the shape of no-op this project keeps catching: the setting exists, the config is read,
        // and nothing downstream asks.
        // The controller holds the player's fov, clamped as `demo_fov_override` is; the widening is `CViewRender::Render`'s,
        // applied to the finished view, so it goes on after (B518 — set through the clamp, 106° came back as 90°).
        ViewFov fov = ViewFovNow();
        _freeCamera.FieldOfView = fov.World;

        return _freeCamera.Camera(
            Math.Max(1, _window().Width) / (float)Math.Max(1, _window().Height),
            _loaded?.Outline,
            _loaded?.HeightRange is { } range ? range.Highest : 0f).WithFieldOfView(fov.Rendered(Aspect, FovRestricted()));
    }

    /// <summary>Follows the next or previous player.</summary>
    /// <remarks>
    /// **Only while spectating, which is the gate the game applies too.** `spec_next` does nothing
    /// unless `GetObserverMode() > OBS_MODE_FIXED`, and in the free camera the left button is
    /// already the look-around drag — cycling on it would fight the gesture.
    ///
    /// **A cycle that finds nobody leaves the camera where it is**, following
    /// `if ( target ) SetObserverTarget( target );`. The first seconds of a competitive match really
    /// are SourceTV alone, and a click then must not blank the view.
    ///
    /// **This read `_firstPerson` until B289, which excluded the chase view** — the one mode where
    /// choosing a subject matters most, since you can see who you are following. The gate is a
    /// range in the engine and was an equality here, so third person accepted the click and threw
    /// it away. Found by the owner using it, not by any test: every unit test of the search passed,
    /// because the search was never the part that was wrong.
    /// </remarks>
    public void CycleTarget(bool reverse)
    {
        // **Following somebody is the window's condition, not the spectator's.** Which player comes
        // next is a fact about the roster whether or not anyone is watching; that this key does
        // nothing in the free camera is a decision about this UI, recorded on `_followingAPlayer`.
        // On SourceTV `spec_next` asks no mode at all (`SpectatorGUI.cpp:793-799`), so a camera that stays in place turns to the next one (B1108).
        if (_freeLook)
        {
            return;
        }

        SpectatorSwitch switched = _spectator.Cycle(_window().Tick, reverse, fromPicked: _holding);

        _spectateLog.LogDebug("{Message}", switched.Message);

        if (!switched.Switched)
        {
            return;
        }

        _view.CameraChanged();
    }

    /// <summary>
    /// `spec_player` (`SpectatorGUI.cpp:881-911`, B1239): on SourceTV turns to whom the argument names (`C_HLTVCamera::SpecPlayerByPredicate`,
    /// `hltvcamera.cpp:648-662`), in any mode, unless he observes and is no spectator. The auto-director stays as it is.
    /// The free camera is put behind him, looking as it did (`SetPrimaryTarget`, `:575-582`: `CalcChaseCamView` leaves its place in `m_vCamOrigin`).
    /// </summary>
    /// <param name="argument">What was typed.</param>
    public void SpectateNamed(string argument)
    {
        // In a recording a player made the command goes to the server, which is not there.
        if (_client is not { IsSourceTv: true, Host: { Entities: { } entities } host })
        {
            return;
        }

        // `UTIL_PlayerByIndex` has the dormant too.
        int? named = Core.Net.PlayerLookup.ByCommandArgument(
            [.. host.Roster.Values.Where(known => entities.Get(known.EntityIndex) is { IsPlayer: true })], argument);

        if (named is not { } index || entities.Get(index) is not { } chosen ||
            (chosen.ObserverMode > ObserverModes.None && chosen.Team != SceneTeams.Spectator))
        {
            _spectateLog.LogInformation("{Message}", $"spec_player {argument}: nobody to follow by that");
            return;
        }

        if (ObserverTarget(_window().Tick) == index)
        {
            return;
        }

        _spectator.Spectating = index;

        if (_freeLook && _spectator.Chase(_window().ShownTick, Aspect)?.Origin is { } behind)
        {
            _freeOrigin = behind;
        }

        _view.CameraChanged();
    }

    /// <summary>
    /// `GetPrimaryTarget`, whom the HUD is told: a free camera's is whom a view last followed or a command named, and nobody before either (B1239).
    /// </summary>
    /// <param name="tick">The tick asked about.</param>
    /// <returns>The entity, or null for nobody.</returns>
    public int? ObserverTarget(int tick)
    {
        if (!_freeLook || _client is not { IsSourceTv: true })
        {
            return Followed(tick);
        }

        return _spectator.Spectating is null ? _heldTarget : _spectator.Picked(tick)?.EntityIndex;
    }

    /// <summary>Who to follow and whether the director chooses: the launch option and the watcher's `spec_autodirector`.</summary>
    /// <param name="spectating">The entity named on the command line, or null.</param>
    /// <param name="autoDirector">The watcher's `spec_autodirector` (B535).</param>
    public void Spectate(int? spectating, bool autoDirector)
    {
        _spectator.Spectating = spectating;
        _spectator.AutoDirector = autoDirector;
    }

    /// <summary>
    /// Watches a player, whose moment was chosen from the list (D300 step 2): through his eyes where the camera was free or stayed in place, as `--spectate`
    /// does, and else as it follows now. In a recording a player made, whose moments are seen from there or not at all, it does nothing.
    /// </summary>
    /// <param name="entity">The player's entity; 0 for nobody known.</param>
    public void Watch(int entity)
    {
        if (_client is not { IsSourceTv: true } || entity <= 0)
        {
            return;
        }

        _spectator.Spectating = entity;
        _pickedByHolding = false;

        // Set and not entered, which asks for somebody who lives at this tick: he may be dead yet.
        if (_freeLook || _holding)
        {
            _cameraMode = CameraMode.FirstPerson;
            _renderLog.LogInformation("{Message}", $"first person on entity {entity}, whose moment was chosen");
        }

        _view.CameraChanged();
    }

    /// <summary>Whom the watcher asked to follow (`--spectate`, a spectate key), or null for whom the spectator picks.</summary>
    public int? Spectating => _spectator.Spectating;

    /// <summary>The watcher's `spec_autodirector`, leaving whom the spectator follows as it is (B816 review 2).</summary>
    /// <param name="autoDirector">Whether the director picks the view.</param>
    public void UseAutoDirector(bool autoDirector) => _spectator.AutoDirector = autoDirector;

    /// <summary>Whose eyes the camera is in at a tick other than the transport's: the HUD's, during a seek.</summary>
    /// <param name="tick">The tick asked about.</param>
    /// <returns>The entity; from a camera that stays put, only one picked (B1108).</returns>
    public int? Followed(int tick) => _holding ? _spectator.Picked(tick)?.EntityIndex : _spectator.Followed(tick);

    /// <summary>A demo is becoming the open one: the camera for its kind, `--spectate`, the server's flight speeds.</summary>
    /// <param name="spectateWho">`--spectate`'s text — a name, a user id or an entity index — or null.</param>
    /// <remarks>Called by the load, after it holds the demo and before the demo's systems open.</remarks>
    public void DemoOpening(string? spectateWho)
    {
        // The last demo's opening, left before it landed, is not this one's.
        if (_beforeOpening is { } before)
        {
            _cameraMode = before;
        }

        // A camera that stays in place stays in the last demo's map: `game_newmap` ends in roaming (`hltvcamera.cpp:661-677`, B1108).
        if (_holding)
        {
            _cameraMode = CameraMode.Free;
        }

        // `Reset` (`:90-108`): no place, no target, no time of the last turn.
        _held = new HeldCamera();
        _heldTarget = null;
        _saidNoHolding = false;

        if (_pickedByHolding)
        {
            _pickedByHolding = false;
            _spectator.Spectating = null;
        }

        // **A point-of-view demo HAS one camera, so it opens on it** (D153). The recorder's own
        // view is in the file — `democmdinfo_t` on every packet — and it is what that player saw
        // alive and dead alike, because a POV recording keeps rolling through the deathcam and
        // through whoever they spectated afterwards. Opening such a demo on a free camera offers a
        // choice the recording does not contain.
        //
        // **A SourceTV recording has no such view** and keeps the free camera, because there the
        // choice is real: eighteen players and no recorder.
        //
        // **The headless instrument is exempt here too** (B378): `TF2VIEW_CAMERA` is a placed camera, as at every other
        // lock site (`RefusedByTheDemo`, `DemoOpened`). Without this a POV capture placed the free camera, logged it, and
        // photographed the recorder's eyes.
        if (_client?.HasRecordedView == true &&
            Environment.GetEnvironmentVariable(FreeCameraController.CameraVariable) is not { Length: > 0 })
        {
            _cameraMode = CameraMode.FirstPerson;
        }

        // A name is looked up once the client holds a roster (`FindSpectated`).
        _spectateWho = spectateWho is { Length: > 0 } ? spectateWho : null;

        // **The free camera flies at the SERVER's speeds** (D106). `sv_maxspeed * sv_specspeed` is
        // what TF2's roaming spectator clamps to, both are replicated, and a mod that changes
        // movement sends the new values in this demo. One assignment, here, because this is where
        // the demo arrives — and a camera whose speed is decided anywhere else is the shape
        // B193 collected six of.
        // Valve's defaults until the new demo has been read (`Fly` asks on every move): carrying the PREVIOUS
        // demo's server would be silently wrong rather than merely vanilla.
        _freeCamera.SetServer(FreeFlightPath.Shipped);
    }

    /// <summary>Whom `--spectate` asked to watch, until the client's roster names them; null with nothing asked.</summary>
    private string? _spectateWho;

    /// <summary>
    /// Follows whom `--spectate` asked for once the client's `userinfo` names them: a player name, a user id or an entity index,
    /// and only the demo can say which.
    /// </summary>
    /// <param name="opening">The opening's tick is on screen: a headless capture is taken now, of them or of nobody.</param>
    public void FindSpectated(bool opening = false)
    {
        if (_spectateWho is not { } who || _client is not { Host: { } host } client)
        {
            return;
        }

        if (Core.Net.PlayerLookup.Resolve(host.Roster.Values, who) is { } chosen)
        {
            _spectateWho = null;
            _spectator.Spectating = chosen;

            // **Naming somebody is asking to WATCH them**, which is the option's whole purpose:
            // *"allow the input of a player name or id to first person cam a specific player on
            // boot"*. Setting the target and leaving the camera overhead answers half of it and
            // shows the map from above, which is what it did.
            // A mode the launch asked for beside the name stands until the landing.
            if (_beforeOpening is null)
            {
                _cameraMode = CameraMode.FirstPerson;
            }
            else
            {
                _beforeOpening = CameraMode.FirstPerson;
            }

            return;
        }

        // Not in the game yet. Whoever joins later is found then; whom the whole file never names is a mistyped name.
        bool nobody = client.Playback.WalkedRoster is { } roster && Core.Net.PlayerLookup.Resolve(roster.Values, who) is null;
        if (nobody)
        {
            // Not silent: spectating somebody else because a name was mistyped is a recording
            // of the wrong person, which is worse than refusing.
            _spectateWho = null;
            _log.LogWarning("{Message}", $"--spectate {who} matches nobody in this demo; choosing normally");
        }

        if (nobody || opening)
        {
            // **A capture of the wrong subject is not a capture** (2026-10-11): headless, this ends the run —
            // stderr, exit 1 — as a demo that will not open does. A person's window keeps the warning.
            _view.FailHeadless($"--spectate {who} matches nobody in this demo (`roster <demo>` lists who is in it)");
        }
    }

    /// <summary>The mode <see cref="OpenIn"/> replaced, which the landing puts back; null with no opening on its way.</summary>
    private CameraMode? _beforeOpening;

    /// <summary>
    /// The mode the launch asks for, on before the opening's seek (B1001): its window is lit and posed through the camera on
    /// now (<see cref="ViewCameraAt"/>, D270), and one put on at the landing first meets every player there.
    /// </summary>
    /// <param name="mode">The mode, which is entered at the landing: nothing is said here, as nobody can be followed yet.</param>
    /// <returns>Whether it is on: false for a mode the demo refuses.</returns>
    public bool OpenIn(CameraMode mode)
    {
        if (_spectator.Refuses(mode) is not null)
        {
            return false;
        }

        CameraMode before = _cameraMode;
        _cameraMode = mode;
        _beforeOpening = before;
        return true;
    }

    /// <summary>The opening's seek has landed: the mode before <see cref="OpenIn"/> is back, and its own is entered at the tick shown.</summary>
    /// <returns>Whether it was still on: false once the user, or another demo, has chosen a mode since.</returns>
    public bool OpeningLanded()
    {
        if (_beforeOpening is not { } before)
        {
            return false;
        }

        _cameraMode = before;
        _view.CameraChanged();
        return true;
    }

    /// <summary>The demo's systems are open: a demo that refuses the free camera enters its recorder's eyes.</summary>
    public void DemoOpened()
    {
        // **A point-of-view recording opens through the recorder's eyes** (D128). TF2's playback
        // of a POV demo is the recorded view and nothing else, so the free camera this viewer
        // normally starts in does not exist for the demo kind — entering first person at load is
        // not a preference, it is the only camera the file can answer. Through `EnterCamera` so
        // the entry is logged and the target acquired exactly as a keypress would. The headless
        // instrument (`TF2VIEW_CAMERA`) keeps the free camera, the same exemption every lock site
        // honours.
        if (_spectator.Refuses(CameraMode.Free) is { }
            && _cameraMode != CameraMode.FirstPerson
            && Environment.GetEnvironmentVariable(FreeCameraController.CameraVariable)
                is not { Length: > 0 })
        {
            _ = EnterCamera(CameraMode.FirstPerson);
        }
    }

    /// <summary>A wheel notch: in the free camera it flies forward or back; with no map drawn it does nothing.</summary>
    /// <param name="forward">Whether the wheel turned away from the user.</param>
    public void Wheel(bool forward)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_loaded is not { } shown || shown.Outline.IsEmpty)
        {
            return;
        }

        // In the free view the wheel moves the camera in and out instead of magnifying a flat map.
        // The near limit is a little over a player's height, so a model can be filled the frame
        // with without the near plane cutting into it.
        // In the free view the wheel flies forward and back, which is what a wheel does in every
        // editor and is far quicker than tapping W across a map.
        if (_freeLook)
        {
            // **The whole branch is one call now** (B204, B206). It was a hand-inlined copy of
            // `AngleVectors`' forward vector — the fourth in this repository — multiplied by a
            // travel distance spelled `FlySpeed * 4f`. How far a notch flies and along which vector
            // are both camera rules; that the WHEEL is what asks is the part this window owns.
            _freeCamera.Dolly(forward, FreeLookCamera().Origin);

            _view.CameraChanged();
        }
    }

    /// <summary>A drag, in pixels since the last one: it turns the free camera, when a map is drawn.</summary>
    /// <param name="deltaX">Pixels right.</param>
    /// <param name="deltaY">Pixels down.</param>
    /// <returns>Whether the camera turned; the window then moves its drag origin and re-projects.</returns>
    public bool Drag(float deltaX, float deltaY)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_loaded is not { } shown || shown.Outline.IsEmpty)
        {
            return false;
        }

        // **A drag turns the camera.** Pitch is clamped by the camera itself, at the same 89 degrees
        // the engine clamps a player to, because the basis is degenerate looking exactly along the
        // world's up axis.
        //
        // **The `if (_freeLook)` around this went with the pan branch on 2026-08-26** (D98). The
        // other arm slid the orthographic map by converting pixels to world units through
        // `WorldUnitsPerPixel`; with one camera left there is no second thing for a drag to mean.
        _freeCamera.Drag(deltaX, deltaY);

        return true;
    }

    /// <summary>The reset-camera action: back to the overhead placement, unless the demo refuses the free camera.</summary>
    /// <returns>Always true: the key was the camera's.</returns>
    public bool ResetCamera()
    {
        // The reset lands in the free camera, so the D128 lock applies here too: on a
        // point-of-view recording "show me the whole map" asks for a map that was never
        // transmitted.
        if (RefusedByTheDemo(CameraMode.Free))
        {
            return true;
        }

        // **F now RESETS the camera to the overhead placement rather than switching mode.**
        // It used to toggle between the map view and the free camera; with the orthographic
        // camera gone (D49) there is no second mode to switch to, and the overhead view is a
        // placement of this one. So the key keeps its meaning — "show me the whole map again" —
        // and drops the mode it used to carry.
        _cameraMode = CameraMode.Free;
        _freeOrigin = null;

        // A key still recorded as held would move the camera the instant it is re-placed.
        _view.ReleaseHeldKeys();

        _view.CameraChanged();

        // **Says what it did, not which mode it is in.** The old line reported "free camera on"
        // or "free camera off, back to the map view", and both are now false: there is one
        // camera and this key does not switch anything. A log that names the wrong quantity
        // misdirects with authority (`docs/memory/logs-are-the-debugger.md#a-log-must-name-what-it-measured`).
        // **Information rather than Debug since 2026-08-26.** It is a thing the user did and the
        // picture jumps because of it, which is the same class as "wrote shot-…" beside it — and
        // at Debug the app discarded it, so nothing outside a debugger could ever tell whether
        // the key arrived (`docs/memory/logs-are-the-debugger.md#a-log-level-regression-is-invisible-to-unit-tests`).
        // Found because a UI test asserted on this line and watched a line that is never written.
        _renderLog.LogInformation("{Message}", "camera reset to the overhead placement");

        return true;
    }

    /// <summary>Flies the free camera by one frame of input; in any other mode the input is not read.</summary>
    /// <param name="intent">Reads this frame's flight input, which consumes its impulse bits: asked at most once.</param>
    /// <param name="seconds">How long the last frame took.</param>
    /// <returns>Whether the camera moved.</returns>
    public bool Fly(Func<FlightInput> intent, double seconds)
    {
        ArgumentNullException.ThrowIfNull(intent);

        if (!_freeLook)
        {
            return false;
        }

        // **`Intent` is read exactly once per frame, and that is a requirement rather than a
        // convenience.** Reading a button consumes its impulse bits — Valve's `CInput::KeyState`
        // ends with `key->state &= 1` — so a second read in the same frame reports a plain held
        // button and loses the partial credit a tapped key earns. This is the only call site.
        //
        // **The old "nothing is held, so skip" guard is gone with it.** A key pressed and released
        // between two frames is up by the time anyone looks, so that guard would have thrown the
        // tap away; `Fly` returning false still costs nothing when genuinely idle.
        // **The server's values as of this tick** (B848): `FullNoClipMove` reads `sv_maxspeed` and `sv_specspeed` on every
        // move, and the client applies each `net_SetConVar` as its packet is read, so a mid-recording change flies at the
        // new speed from its tick on, not over the whole demo.
        _freeCamera.SetServer(_serverNow() ?? FreeFlightPath.Shipped);

        // One that moved is shown at once, and again by the frame it is in (`ViewerSession.FlyCamera`, `PlaceCamera`), which counts the time.
        _flown = _freeCamera.Fly(intent(), seconds, FreeLookCamera().Origin);

        return _flown;
    }

    /// <summary>This frame's <c>cl_showpos</c> subject, gathered from the camera and the demo.</summary>
    /// <returns>The readout; hidden when the convar is off.</returns>
    /// <remarks>
    /// **Gathering only — every rule about what is SHOWN lives in <see cref="PositionReadout"/>**
    /// (D55). This picks up the four values the engine's own `Paint` picks up and hands them over;
    /// which of them reaches the screen is the readout's decision, not a window's.
    ///
    /// **The angles for mode 2 are the player's BODY angles**, which is what
    /// <c>GetAbsAngles()</c> returns for a player: pitch and roll are zero and the yaw is the
    /// entity's. The eyes are a separate question the engine answers with <c>EyeAngles()</c>, and
    /// <c>cl_showpos</c> does not ask it — so `EyePitch` is deliberately not substituted here even
    /// though this project decodes it.
    ///
    /// **`vel` is a DIVERGENCE and it is forced by the data.** Valve reports
    /// <c>GetLocalVelocity().Length()</c>, a 3D velocity the server sends; `m_vecVelocity` lives in
    /// <c>DT_LocalPlayerExclusive</c>, so a SourceTV recording carries nobody's and a POV recording
    /// carries only the recorder's. `ScenePlayer.Speed` is differenced from position over a tenth
    /// of a second and is HORIZONTAL, so this line is that number,
    /// which is the same quantity the animation system already runs on. It is close for a player
    /// running and reads low for one falling.
    /// </remarks>
    public PositionReadout ReadPosition()
    {
        int mode = _settings.ShowPosition;

        if (mode <= PositionReadout.Hidden)
        {
            // **Returned early rather than built and discarded**, because the camera below is not
            // free: `ViewCameraNow` resolves the spectator target and the free camera's placement.
            // A viewer that never switches this on should pay nothing for it.
            return default;
        }

        FreeCamera camera = ViewCameraNow(0d);
        ScenePlayer? watched = _spectator.Viewed(_window().Tick);

        return new PositionReadout(
            mode,
            camera.Origin,
            camera.Angles,
            watched is { } player ? (player.X, player.Y, player.Z) : default,
            watched is { } angles ? (0f, angles.Yaw, 0f) : default,
            watched?.Speed ?? 0f);
    }
}
