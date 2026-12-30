using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <content>
/// The device, handed over once, and the frame's calls on it (D214): the view's setup beside the camera, the pose's
/// cull inputs, the overlay, the draw. Moved from the window with their order and their arguments as they were; the
/// window still creates the device, sizes it and disposes it, and still makes the calls that are a device's alone
/// (a debug toggle, a capture, the exclusive mode). The engine's order is `CViewRender::SetUpView`, then
/// `BuildWorldLists` and `BuildRenderablesList`, then the draw (`viewrender.cpp`).
/// </content>
public sealed partial class ViewerPresenter
{
    /// <summary>The device as it was handed over: what the entries that upload to it take.</summary>
    private Device3D? _device;

    /// <summary>The camera the last frame was set up with, for <see cref="Pick"/>.</summary>
    private FreeCamera? _lastViewing;

    /// <summary>The rate line's name for each of the device's <see cref="IViewerDevice.SetCameraParts"/>, built once.</summary>
    private readonly Dictionary<string, string> _setCameraNames = new(StringComparer.Ordinal);

    /// <summary>
    /// `mat_bumpmap` and `mat_phong` as the settings hold them, handed to the device and the models: the one route for
    /// the device's attach, the menu, a bound key, the console and an exec'd cfg (B720, D69).
    /// </summary>
    /// <remarks>
    /// A change is TF2's reload: `CMaterialSystem::OverrideConfig` (`materialsystem.dll` `FUN_180018fd0`) reloads every
    /// material and model, so each model's bump flag is decided again, its static props' colours restored, and every
    /// model's decals removed (`engine.dll` `FUN_1800f7b40` on `MATERIAL_RESTORE_VERTEX_FORMAT_CHANGED`). A set that
    /// changes nothing reloads nothing.
    /// </remarks>
    public void ApplyMaterialSwitches()
    {
        Scene.MaterialSwitches switches = _settingsOwner.MaterialSwitches;

        if (_handingDevice is { } device)
        {
            device.BumpMap = switches.BumpMapping;
            device.Phong = switches.Phong;
        }

        if (switches == _models.MaterialSwitches)
        {
            return;
        }

        _models.MaterialSwitches = switches;
        _effects.RemoveAllModelDecals();
    }

    /// <summary>The switches the models were last loaded under.</summary>
    internal Scene.MaterialSwitches MaterialSwitches => _models.MaterialSwitches;

    /// <summary>Takes the device, gives it every setting a new device takes, and tells the scene where packed geometry goes.</summary>
    /// <param name="device">The device, just created.</param>
    /// <param name="specularOff">Unticks the menu's Reflections item, which is what switches `mat_specular` off.</param>
    /// <param name="setFullbright">Sets `mat_fullbright` through the menu's own method, so the check marks follow.</param>
    public void AttachDevice(Device3D device, Action specularOff, Action<int> setFullbright)
    {
        ArgumentNullException.ThrowIfNull(device);

        _device = device;

        // **Where packed geometry goes, and forgetting it draws NOTHING** (B193). Without this
        // the scene packs every model, poses it, transforms it correctly and submits it against
        // a vertex buffer the renderer never received — B148's symptom exactly, and silent.
        // Assigned here rather than at construction because the device does not exist until the
        // viewport has a handle.
        _moment.Upload = device;

        AttachOver(device, specularOff, setFullbright);
    }

    /// <summary><see cref="AttachDevice"/>'s settings and switches over a device a test can read.</summary>
    internal void AttachOver(IViewerDevice device, Action specularOff, Action<int> setFullbright)
    {
        // **From the moment it is attached**, not only from the first frame's pose (review of rung 3): a seek before that
        // frame poses too, and must count this device's hand-offs.
        _handingDevice = device;
        _settingsOwner.ApplyOver(device, specularOff, setFullbright);

        // The models load under the config's `mat_bumpmap` and `mat_phong`, as TF2's do (B720).
        ApplyMaterialSwitches();
    }

    /// <summary>The window is about to dispose the device: the scene uploads nowhere, and no frame call reaches it.</summary>
    public void DetachDevice()
    {
        _moment.Upload = null;
        _device = null;
        _handingDevice = null;
        _settingsOwner.ForgetDevice();
    }

    /// <summary>The device whose hand-offs pick the pose half (B581 rung 3): the one attached, then the one the frame last
    /// posed over; null before either.</summary>
    private IViewerDevice? _handingDevice;

    /// <summary>The bloom hold handed to the device each frame (D279, B915).</summary>
    private readonly PausedBloom _pausedBloom = new();

    /// <summary>Every camera upload's pieces so far, in stopwatch ticks, timed where they ran (B595).</summary>
    public CameraTotals CameraSpent { get; private set; }

    /// <summary>Sends the current view to the device, without rebuilding anything.</summary>
    /// <param name="flyTicks">How long the flight that asked for this took, for the stall report; zero from the frame.</param>
    /// <param name="exposureSeconds">Game time the exposure walks by: the demo's frame time, or a tick's worth for a pending capture (B520).</param>
    /// <param name="surfaceColours">Whether the surface-colour view is on.</param>
    public void UploadCamera(long flyTicks, float exposureSeconds, bool surfaceColours)
    {
        if (_device is null || !_device.HasWorld)
        {
            return;
        }

        UploadCameraOver(_device, _device, flyTicks, exposureSeconds, surfaceColours);
    }

    /// <summary><see cref="UploadCamera"/> over a device a test can read.</summary>
    internal void UploadCameraOver(IViewerDevice device, IFrameDevice drawing, long flyTicks, float exposureSeconds, bool surfaceColours)
    {
        long viewAt = Stopwatch.GetTimestamp();

        // **The camera itself rather than its matrix**, so the projection and the cull volume are
        // derived from one thing. `SetCamera(float[])` still exists for the viewmodel pass, which
        // has a camera of its own and no business culling against the world's.
        // **The one per-frame view setup, so this is what advances the chase camera's recovery** —
        // `CViewRender::SetUpView` computes the view once and everything downstream reads it.
        // **Its far plane is `GetZFar`** (`view.cpp:598-622`, `:633-638`): `SetUpViews` reads the local player's fog `farz` at
        // render start, before this frame's `RenderView`, which the host captured when it ran the frame.
        WindowFrame frame = Window.Frame();
        FreeCamera viewing = _camera.FrameView(frame.DemoFrameSeconds, frame.FrameSeconds, frame.ViewerPaused)
            .WithFarZ(TickFeeds.MainViewFarZ(_client?.Host));

        _lastViewing = viewing;

        // **After the view, as `RenderView` follows `SetUpViews`** (B738): the freeze cam's `FreezeFrame` call was made in
        // `CalcView`, so the frame that made it is the one taken.
        device.FreezeFrame = _freezeFrame.After(_spectator);

        long deviceAt = Stopwatch.GetTimestamp();

        // Above Valve, D279 (B915): the bloom amount holds while the viewer is paused, and a paused seek lands on the playthrough's.
        // A frame held while its seek's jump waits (D292) keeps the bloom it had: the jump is the landing's (Fable, review 2).
        device.BloomHold = Holding ? device.BloomHold with { Held = true } : _pausedBloom.Next(frame.ViewerPaused, frame.Tick, _client, _jumps.Jumps);

        // The exposure walks by game frame time and resets when the followed player changes (B514).
        device.ExposureSeconds = exposureSeconds;
        device.ObserverTarget = _camera.FollowedEntity();

        device.AreaState = _camera.AreasNow();
        device.Occlusion = _camera.OcclusionNow();
        device.SetCamera(viewing, surfaceColours);

        // **The host renders through what that view decided** (D283 group B): `CViewRender::RenderView` follows `SetUpViews`,
        // and its freeze frame, `DrawMonitors`, 3D sky and world fog calls are this frame's view's.
        _playback?.Render(device.ViewGates);
        LogSnapshot(_playback);

        // **The fog in force at this tick, from the demo** (B139): the host's render.
        TickFeeds feeds = _camera.FeedsNow();

        device.WorldFog = feeds.WorldFog;
        device.ClearFogColor = feeds.ClearFogColor;
        device.SkyFog = feeds.SkyFog;
        device.MonitorCameras = feeds.MonitorCameras;
        device.Tonemap = feeds.Tonemap;
        device.ColorCorrection = feeds.ColorCorrection is { } correction && _loaded?.ColorTables is { } tables
            ? tables.Of(correction)
            : ColorCorrectionDraw.None;

        // The monitors `DrawMonitors` drew, culled on the view just set, before the pose collates over them.
        device.CullMonitors();

        // **Posed before the particles read a single attachment** (D221, B539): `view->OnRenderStart()` places the
        // player and the view models (cdll_client_int.cpp:2184) before `ParticleMgr()->Simulate` (`:2234`) reads
        // them. Stepped first, every followed point read the LAST frame's pose, and the first frame after a seek read
        // a viewmodel posed for no camera at all. `ProjectWorld`'s own call then finds the moment posed and returns.
        // **The pose ends with the wait for the frame in flight**, timed on its own (B581 rung 3, finding 98 §9): `SetCamera`
        // above writes its own view half and the pose its own pose half, so both overlap the draw; the effects do not.
        MoreSound("the camera");
        long posingAt = Stopwatch.GetTimestamp();
        long waitAt = PoseOver(device);
        MoreSound("the pose");

        long particlesAt = Stopwatch.GetTimestamp();

        _effects.DrawOver(ViewFrameNow, viewing, drawing);

        // One reading of the clock for the particles' end, carried to both reports (B243).
        long particledAt = Stopwatch.GetTimestamp();

        if (_effects.Parts is { } parts)
        {
            parts.Add("camera view", deviceAt - viewAt);
            // `posingAt - deviceAt` also covers the six `device.*` feed writes before `SetCamera`, so it exceeds the seven parts' sum by microseconds.
            parts.Add("camera setcamera", posingAt - deviceAt);
            parts.Add("camera wait", particlesAt - waitAt);

            // The device's own split of that, as it timed it (B243). Indexed, because a foreach over the interface
            // allocates an enumerator on every measured frame.
            IReadOnlyList<(string Part, long Ticks)> split = device.SetCameraParts;

            for (int at = 0; at < split.Count; at++)
            {
                (string part, long ticks) = split[at];

                if (!_setCameraNames.TryGetValue(part, out string? name))
                {
                    name = "camera setcamera " + part;
                    _setCameraNames.Add(part, name);
                }

                parts.Add(name, ticks);
            }

            parts.Add("camera pose", waitAt - posingAt);
            parts.Add("camera particles", particledAt - particlesAt);
        }

        // Running totals, so a stalled frame can be told its own share by differencing two frame boundaries (B595).
        CameraSpent = new CameraTotals(
            CameraSpent.View + (deviceAt - viewAt),
            CameraSpent.SetCamera + (posingAt - deviceAt),
            CameraSpent.Wait + (particlesAt - waitAt),
            CameraSpent.Pose + (waitAt - posingAt),
            CameraSpent.Particles + (particledAt - particlesAt));

        // **Each piece named, because the `camera` column alone held 102 and 410 ms stalls** on f12
        // in seconds with no collection, and it is four unrelated pieces of work.
        StallReport.Camera(
            flyTicks,
            deviceAt - viewAt,
            particlesAt - deviceAt,
            particledAt - particlesAt,
            _renderLog);
    }

    /// <summary>The view's freeze frame (B738): <c>CViewRender::m_flFreezeFrameUntil</c> and its take flag.</summary>
    private readonly FreezeFrame _freezeFrame = new();

    /// <summary>Poses this frame's moment against the device's own frustum and visible set, or against nothing before a device.</summary>
    /// <remarks>
    /// **The frustum is the device's own**, the same one the world cull and the draw use, rather
    /// than a second one built from the camera here
    /// (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#one-camera-or-the-cull-lies`).
    /// A span cannot be null-coalesced, so the device is tested once and both halves come from
    /// the same one — which is also what stops a frustum and a visible set from different frames
    /// reaching the cull together.
    /// </remarks>
    public void PoseNow()
    {
        if (_device is { } device)
        {
            _ = PoseOver(device);
        }
        else
        {
            _moments.PoseNow();
        }
    }

    /// <summary>Told each time <see cref="PoseOver"/> has posed the moment, for a test that checks where the pose falls.</summary>
    internal Action? Posed { get; set; }

    /// <summary><see cref="PoseNow"/> over a device a test can read.</summary>
    /// <returns>The timestamp read when the pose ended and the wait for the frame in flight began, carried to the
    /// `camera pose` and `camera wait` parts (B243).</returns>
    /// <remarks>
    /// **The pose, then the one wait, for both callers** (B581 rung 3, finding 98 §9): the camera stage, and
    /// `ProjectWorld`'s pose on a frame whose camera upload returned early. The pose writes its own pose half
    /// (`PoseHalves`: instance lists, their matrices, skinning, face streams), so it overlaps the frame in flight, as the
    /// engine's game thread records frame N+1 into the other queued context while N plays (finding 99 §2). The effects
    /// after it still hand the device what the draw reads in place, so the wait sits between the two.
    /// </remarks>
    internal long PoseOver(IViewerDevice device)
    {
        // `ThreadedBoneSetup` reads `cl_threaded_bone_setup` each frame (c_baseanimating.cpp:2779), before any bone is built.
        _models.ThreadedBoneSetup = _settings.ThreadedBoneSetup;

        // `SetupCurrentView` hands the model info `r_screenfademinsize`/`maxsize` every view (`viewrender.cpp:883`, B717).
        _models.ViewScreenFade = Core.Scene.ScreenFadeRange.Set(_settings.ScreenFadeMinSize, _settings.ScreenFadeMaxSize);

        // **The device every pose counts hand-offs on**, the seek's and the replay's included (`MomentScene.HandOffs`):
        // they pose without a device argument, and must still read this one's count.
        _handingDevice = device;

        _moments.PoseNow(device.Frustum, device.Views, device.Eye, device.ScreenView, device.DrawsMonitor);
        Posed?.Invoke();

        long waitAt = Stopwatch.GetTimestamp();

        device.FinishDrawBeforeEffects();

        return waitAt;
    }

    /// <summary>Hands this frame's scene to the device.</summary>
    /// <param name="red">The background's red.</param>
    /// <param name="green">The background's green.</param>
    /// <param name="blue">The background's blue.</param>
    /// <param name="leafVis">Whether `mat_leafvis` is on.</param>
    /// <param name="overlay">The VGUI <see cref="BuildOverlay"/> built for this frame.</param>
    public void DrawScene(float red, float green, float blue, bool leafVis, FrameOverlay overlay)
    {
        if (_device is null)
        {
            return;
        }

        DrawSceneOver(_device, red, green, blue, leafVis, overlay);
    }

    /// <summary>The shader API's `CurrentTime()` over the HUD's wall clock, held while the viewer is paused (B916, D279).</summary>
    private readonly HeldClock _shaderClock = new();

    /// <summary><see cref="DrawScene"/> over a device a test can read.</summary>
    internal void DrawSceneOver(IViewerDevice device, float red, float green, float blue, bool leafVis, FrameOverlay overlay)
    {
        // The recorder's screen overlay, resolved against the map's loaded materials (`CViewRender::PerformScreenOverlay`).
        device.ScreenOverlay = ScreenOverlay;

        // The followed player, whom a monitor view force-draws though the main view does not (B511).
        device.MonitorOnlyModels = _moment.UndrawnInstances;

        // Each water view's own renderables, collated over its pruned leaves under its own frustum (B711).
        device.WaterViewEntries = _moment.WaterEntries;
        device.MonitorViewEntries = _moment.MonitorEntries;

        // The local player's FOV distance factor, which divides the detail fade when he zooms (B580).
        device.DetailFovFactor = _camera.DistanceFactorNow();

        // `gpGlobals->curtime` at the moment shown, which every time-driven material proxy reads (B914): the client's clock,
        // held by a pause, the viewer's or the server's (D279). The moment's own, which the model proxies read too (review,
        // Fable), so the world's and the models' cannot part; none before a moment is built.
        device.ProxySeconds = _moments.BuiltFor?.Seconds ?? 0d;

        // `CShaderAPIDx8::CurrentTime()`, which is `Plat_FloatTime` (wall time), read by water's scroll (`water.cpp:317-326`,
        // `:499-509`) (B916): the wall clock, held by the viewer's own pause (D279, above Valve), as the HUD's is.
        device.ShaderSeconds = _shaderClock.At(Window.VguiSeconds(), Window.Frame().ViewerPaused);

        device.DrawScene(
            red,
            green,
            blue,
            // **The line channel carries mat_leafvis, in WORLD units, drawn depth-tested** (D95).
            // It used to be the BSP's own edge segments projected for the overhead view; that view
            // is gone (D49) and `mat_wireframe` replaced the outline, so the channel now does what
            // the engine's debug lines do — absolute coordinates, transformed on the GPU, occluded
            // by the geometry the box describes.
            //
            // The projected outline is gone entirely (B151 closed by deletion rather than by the
            // split it proposed): nothing read it, and 615 ms of a 679 ms frame was spent building
            // it. `MapOutline` still supplies the play-area bounds, which is the half that was
            // actually wanted.
            LeafBoxLines(leafVis),
            _moment.Instances,
            _moment.ViewmodelInstances,
            _moment.ViewmodelCamera?.ToMatrix(),
            overlay.List);
    }

    /// <summary>Whether an install is open.</summary>
    public bool HasInstall => _game is not null;

    /// <summary>Where a second of frames went, counted and reported once a second; the window tells it of each frame.</summary>
    public FrameReporter Frames { get; }

    /// <summary>The playback snapshots already logged; <see cref="ClosePlayback"/> starts it again for the next playback.</summary>
    private int _snapshotsLogged;

    /// <summary>The line a playback snapshot's cost is logged with (B933).</summary>
    internal const string SnapshotLine = "playback snapshot at tick";

    /// <summary>
    /// Logs the latest playback snapshot's cost once, as the copy timed it (B933): when the recorder took several between
    /// two frames (B940), the last of them.
    /// </summary>
    private void LogSnapshot(Core.Scene.DemoPlayback? playback)
    {
        if (playback is null)
        {
            return;
        }

        Core.Scene.SnapshotTiming cost = playback.SnapshotCost;
        if (cost.Taken == _snapshotsLogged)
        {
            return;
        }

        _snapshotsLogged = cost.Taken;
        (double spacing, long free, long largest, double rate) = cost.Spacing;
        _renderLog.LogInformation(
            "{Line} {Tick} took {Milliseconds:0.0} ms, {Collections} generation 0 collections paused {Paused:0.0} ms; spacing {Spacing:0.0} s from {Free} bytes free, largest copy {Largest} bytes, replay {Rate:0.0} demo seconds a second",
            SnapshotLine, cost.Tick, cost.Milliseconds, cost.Collections, cost.PausedMilliseconds, spacing, free, largest, rate);
    }
}
