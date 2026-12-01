using System;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the demo's own camera shows at a tick: the camera, and whose eyes it is in (D272).</summary>
/// <param name="Camera">The camera.</param>
/// <param name="FirstPerson">Whether it is a player's eyes, which hides his body and draws his viewmodel.</param>
/// <param name="Followed">The player it follows, or null.</param>
public readonly record struct DemoShot(FreeCamera Camera, bool FirstPerson, int? Followed)
{
    /// <summary>Whether <paramref name="camera"/> is this shot's camera: the same place, angles, field of view and shape.</summary>
    /// <param name="camera">The camera a seek is watched through.</param>
    /// <returns>True when they would cull alike.</returns>
    public bool Is(FreeCamera camera)
    {
        ArgumentNullException.ThrowIfNull(camera);

        // An identity, not a range: the same camera computed twice is the same bits, and any other culls otherwise.
        return (Camera.Origin, Camera.Angles, Camera.FieldOfView, Camera.Aspect) == (camera.Origin, camera.Angles, camera.FieldOfView, camera.Aspect);
    }
}

/// <summary>
/// **The demo's own camera** (D272, the owner's pick): the camera a fresh viewer opens a demo with — a point-of-view recording
/// through its recorder's eyes, a SourceTV one through the free camera's opening placement — which the checkpoint pass and a
/// seek's light ticks cull, set bones up and deal by.
/// </summary>
/// <remarks>
/// **The presenter's own rig, an instance of its own** (`CameraPresenter` over a `SpectatorView` of its own), never the
/// window's: a spectator view keeps its observer camera, freeze cam and chase distance between frames, so the pass thread and
/// the window must each step their own. It is opened as a fresh viewer opens a demo (`DemoOpening`, `DemoOpened`), with the
/// window's shape and settings as they were when it was made, and nothing ever moves it.
///
/// **SourceTV is the free camera's opening place, not a director's shot** (*read* in `CameraPresenter.DemoOpening`): a fresh
/// viewer opens a SourceTV demo in the free camera, and this viewer has no director camera; the auto-director only picks whom
/// a chase or first-person camera follows. D272's "the director's shot" is recorded as read that way (RISKS B876).
///
/// **What it does not have**: the window's corpses (a death cam aimed at the recorder's corpse finds none) and the buildings
/// a death cam can look at (`EntityOf`) — the pass makes no corpses, and the buildings' track is the window's.
/// </remarks>
public sealed class DemoCamera
{
    private readonly CameraPresenter _rig;
    private double _tick;

    /// <summary>Opens the rig over a demo, as a fresh viewer would.</summary>
    /// <param name="timeline">The demo — the pass's own, or the window's for the window's light ticks.</param>
    /// <param name="map">The map, for the free camera's placement and the death cam's traces; null for none.</param>
    /// <param name="width">The viewport's width when made.</param>
    /// <param name="height">The viewport's height when made.</param>
    /// <param name="settings">The settings when made.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public DemoCamera(DemoTimeline timeline, LoadedMap? map, int width, int height, ViewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(settings);

        SpectatorView spectator = new(NullLogger.Instance)
        {
            ServerTickAt = timeline.ServerTickAt,
            ClientTickAt = timeline.ClientTickAt,
            World = map is null ? null : (from, to, extent) => map.Level.Sweep(from, to, extent),
            Eyes = new TimelineEyes(timeline, new DemoPlayer(timeline)),
            SecondsPerTick = timeline.IntervalPerTick > 0f ? timeline.IntervalPerTick : PlaybackClock.DefaultIntervalPerTick,
        };

        _rig = new CameraPresenter(
            Unwatched.Instance,
            spectator,
            NullLoggerFactory.Instance,
            () => new CameraWindow((int)Math.Floor(_tick), _tick, width, height, FullScreenExclusive: false),
            () => timeline,
            () => map,
            () => settings);

        _rig.DemoOpening(null);
        _rig.DemoOpened();
    }

    /// <summary>The shot at a tick.</summary>
    /// <param name="tick">The tick, which may fall between ticks.</param>
    /// <returns>The camera and whose eyes it is in.</returns>
    public DemoShot At(double tick)
    {
        _tick = tick;

        // As the window's `Show` builds its view: the mode drawn through, and whom the spectator follows (`ViewerPresenter.Draw`).
        return new DemoShot(_rig.ViewCameraAt(tick), _rig.FirstPerson, _rig.FollowedEntity());
    }

    /// <summary>A rig nobody watches: no status line, no window to redraw, no keys held.</summary>
    private sealed class Unwatched : ICameraView
    {
        public static Unwatched Instance { get; } = new();

        public void Say(string? status)
        {
            // Nobody reads a rig's status line.
        }

        public void CameraChanged()
        {
            // No window to redraw.
        }

        public void ReleaseHeldKeys()
        {
            // No keys are held.
        }

        public void FailHeadless(string reason)
        {
            // Only the window's rig ends a headless run.
        }
    }
}
