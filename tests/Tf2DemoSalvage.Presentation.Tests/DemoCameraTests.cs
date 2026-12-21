using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **The demo's own camera** (D272): the camera a fresh viewer opens a demo with, from a rig of its own — a point-of-view
/// demo's recorder's eyes, a SourceTV demo's free camera at its opening place — so a seek watched with it is recognised.
/// </summary>
public sealed class DemoCameraTests
{
    private const int Tick = 100;

    private static DemoTimeline Pov() => DemoTimeline.Build(SyntheticPlayer.DemoWithRecordedViews((0, (0f, 0f, 64f)), (200, (0f, 0f, 64f))));

    private static DemoTimeline SourceTv() => DemoTimeline.Build(SyntheticPlayer.DemoOfPlayersOverTicks(
        0.015f, (10, [(1, 100f, 0), (2, 400f, 0)]), (200, [(1, 110f, 0), (2, 410f, 0)])));

    /// <summary>A window's rig over the same demo, opened as a fresh viewer opens it.</summary>
    private static CameraPresenter Window(DemoTimeline timeline)
    {
        FakeLoadView window = new() { Window = new CameraWindow(Tick, Tick, 1280, 720, false) };
        SpectatorView spectator = new(NullLogger.Instance) { Eyes = new TimelineEyes(timeline, new DemoPlayer(timeline)) };
        CameraPresenter camera = new(
            window, spectator, NullLoggerFactory.Instance, () => window.Window, () => timeline, static () => null, static () => null,
            static () => new ViewerSettings());

        camera.DemoOpening(null);
        camera.DemoOpened();

        return camera;
    }

    /// <summary>
    /// A point-of-view demo's camera is the recorder's eyes: first person, and the camera a fresh window draws through. The
    /// control: that window's free camera is not it.
    /// </summary>
    [Test]
    public void At_APointOfViewDemo_IsTheRecordersEyesAFreshWindowOpensWith()
    {
        DemoTimeline timeline = Pov();
        DemoShot shot = new DemoCamera(timeline, null, 1280, 720, new ViewerSettings()).At(Tick);
        CameraPresenter window = Window(timeline);

        shot.FirstPerson.ShouldBeTrue();
        shot.Is(window.ViewCameraAt(Tick)).ShouldBeTrue();
        shot.Is(window.FreeLookCamera()).ShouldBeFalse("the control: another camera is not the demo's");
    }

    /// <summary>
    /// A SourceTV demo's camera is the free camera where a fresh window places it, following nobody. The control: moved, it
    /// is not the demo's.
    /// </summary>
    [Test]
    public void At_ASourceTvDemo_IsTheFreeCameraAFreshWindowOpensWith()
    {
        DemoTimeline timeline = SourceTv();
        DemoShot shot = new DemoCamera(timeline, null, 1280, 720, new ViewerSettings()).At(Tick);
        CameraPresenter window = Window(timeline);

        shot.FirstPerson.ShouldBeFalse();
        shot.Is(window.ViewCameraAt(Tick)).ShouldBeTrue();

        window.Free.Origin = (1f, 2f, 3f);

        shot.Is(window.ViewCameraAt(Tick)).ShouldBeFalse("the control: a moved free camera is not the demo's");
    }
}
