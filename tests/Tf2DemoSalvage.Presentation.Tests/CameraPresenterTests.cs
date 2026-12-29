using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The owner of the camera's mode (D214) — `C_HLTVCamera`'s mode beside its target (`hltvcamera.cpp`), and the D128
/// lock on a point-of-view recording — over demos a test wrote and a window that writes down what it was asked.
/// </summary>
/// <remarks>
/// **Two demos, because the camera's rules differ by kind**: a SourceTV demo of two players, one of whom dies, where
/// every mode can be asked for; and a point-of-view demo, which has the recorder's view and takes no other (D188).
///
/// **Not here:** a wheel notch or a drag, in either direction. Both ask first whether a map with an outline is
/// drawn, and the map a test can write has no faces, so the moving half cannot be reached; the refusing half is a
/// guard the code does not compile without, and a test of it cannot fail. The UI suite drives both.
/// </remarks>
public sealed class CameraPresenterTests
{
    private const int First = 1;
    private const int Second = 2;
    private const int Alive = 0;
    private const int Dead = 2;
    private const int BothAlive = 20;
    private const int FirstDead = 60;

    private static DemoMoments SourceTv() => Hosted.Build(SyntheticPlayer.DemoOfPlayersOverTicks(
        0.015f,
        (10, [(First, 100f, Alive), (Second, 400f, Alive)]),
        (40, [(First, 110f, Dead), (Second, 400f, Alive)]),
        (80, [(First, 110f, Dead), (Second, 410f, Alive)])));

    private static DemoMoments Pov() => Hosted.Build(SyntheticPlayer.DemoWithRecordedViews(
        (0, (0f, 0f, 64f)), (200, (0f, 0f, 64f))));

    private static (CameraPresenter Camera, FakeLoadView Window, SpectatorView Spectator) Camera(
        DemoMoments? played, int tick = BothAlive, System.Func<Core.Net.ServerConVars?>? server = null, string config = "")
    {
        // The camera reads the client where the frame drawn left it.
        played?.Run(tick, playing: true);

        FakeLoadView window = new() { Window = new CameraWindow(tick, tick, 1280, 720, false) };
        SpectatorView spectator = new(NullLogger.Instance)
        {
            Eyes = played is null ? null : new DemoEyes(played),
        };

        CameraPresenter camera = new(
            window, spectator, NullLoggerFactory.Instance, () => window.Window, () => played, server ?? (static () => null), static () => null,
            () => ViewerSettings.Parse(config));

        return (camera, window, spectator);
    }

    /// <summary>The map's areas are asked by the recorder's bits in his own view alone: not through a free camera, nor under `r_portalsopenall` (B1214).</summary>
    [TestCase(false, "", true)]
    [TestCase(true, "", false, Description = "a free camera loses no room (D246)")]
    [TestCase(false, "sv_cheats 1\nr_portalsopenall 1", false)]
    public void AreasNow_InAPointOfViewDemo_IsTheRecordersInHisOwnView(bool free, string config, bool his)
    {
        (CameraPresenter camera, _, _) = Camera(
            Hosted.Build(SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. SyntheticAreas.Demo(sourceTv: false, sent: true)])), tick: 3, config: config);

        if (!free)
        {
            camera.DemoOpening(spectateWho: null);
        }

        camera.Mode.ShouldBe(free ? CameraMode.Free : CameraMode.FirstPerson);
        (camera.AreasNow() is { } bits && bits.HasArea(2)).ShouldBe(his);
    }

    [Test]
    public void Mode_OfANewCamera_IsFreeAndFollowsNobody()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());

        camera.Mode.ShouldBe(CameraMode.Free);
        camera.FreeLook.ShouldBeTrue();
        camera.FirstPerson.ShouldBeFalse();
        camera.EffectiveMode.ShouldBe(CameraMode.Free);
        window.Names.ShouldBeEmpty("asking changes nothing");
    }

    [Test]
    public void EnterCamera_WithNobodyToFollow_SaysWhyAndLeavesTheModeAlone()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(played: null);

        camera.EnterCamera(CameraMode.ThirdPerson).ShouldBeTrue("the key was the camera's whether or not it could be entered");

        camera.Mode.ShouldBe(CameraMode.Free);
        window.Names.ShouldBe(["Say: No first-person view here: nothing to follow at this tick."]);
    }

    [Test]
    public void EnterCamera_ThirdPersonOnASourceTvDemo_ChasesAndTellsTheWindowOnce()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());

        camera.EnterCamera(CameraMode.ThirdPerson).ShouldBeTrue();

        camera.Mode.ShouldBe(CameraMode.ThirdPerson);
        camera.EffectiveMode.ShouldBe(CameraMode.ThirdPerson);
        camera.FirstPerson.ShouldBeFalse("the viewmodel and the hidden player are first person's alone");
        camera.FollowedEntity().ShouldNotBeNull();
        window.Names.ShouldBe([nameof(ICameraView.CameraChanged)]);
    }

    /// <summary>The ears are at the camera drawn through (B1042): behind a player they were at the free camera, left at the map's middle.</summary>
    [Test]
    public void Ears_BehindAPlayer_AreAtTheChaseCameraAndNobodys()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());
        camera.EnterCamera(CameraMode.ThirdPerson);

        camera.Ears()!.Origin.ShouldBe(camera.ViewCameraNow(0d).Origin);
        camera.Ears()!.Origin.ShouldNotBe(camera.FreeLookCamera().Origin);
        camera.EarsIn().ShouldBeNull("a SourceTV watcher's own entity is not the player he follows");
    }

    /// <summary>
    /// In a point-of-view demo the recorder's own sounds are at the ears in his view, and while his taunt's camera is out behind him; a camera
    /// placed elsewhere in that demo hears him from where it stands.
    /// </summary>
    [TestCase(false, false, true)]
    [TestCase(false, true, true)]
    [TestCase(true, false, false)]
    public void EarsIn_InAPointOfViewDemo_IsTheRecorderOnlyInHisOwnView(bool placed, bool taunting, bool his)
    {
        DemoMoments played = Hosted.Build(SyntheticPlayer.DemoOfConditionListOverTicks(
            0.015f, playerSlot: 0, sourceTv: false,
            [.. Enumerable.Range(100, 41).Select(static tick => (tick, tick is >= 110 and < 130 ? 1 << PlayerConditions.Taunting : 0, 0))]));
        (CameraPresenter camera, _, _) = Camera(played, tick: taunting ? 120 : 105);

        if (!placed)
        {
            camera.DemoOpening(spectateWho: null);
        }

        camera.EffectiveMode.ShouldBe((placed, taunting) switch
        {
            (true, _) => CameraMode.Free,
            (_, true) => CameraMode.ThirdPerson,
            _ => CameraMode.FirstPerson,
        });
        camera.EarsIn().ShouldBe(his ? 1 : null);
    }

    [Test]
    public void CycleCameraMode_FromFree_GoesThroughTheEyesThenTheChaseThenBack()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());

        camera.CycleCameraMode().ShouldBeTrue();
        camera.Mode.ShouldBe(CameraMode.FirstPerson);

        camera.CycleCameraMode().ShouldBeTrue();
        camera.Mode.ShouldBe(CameraMode.ThirdPerson);

        camera.CycleCameraMode().ShouldBeTrue();
        camera.Mode.ShouldBe(CameraMode.Free);

        window.Names.Count(static name => name == nameof(ICameraView.CameraChanged)).ShouldBe(3);
    }

    /// <summary>
    /// The next mode is one up from the number held, past 7 to 4 and never to 6 (`SpectatorGUI.cpp:852-861`), a number without a view included (B1108).
    /// </summary>
    [TestCase(3, 4)]
    [TestCase(4, 5)]
    [TestCase(5, 7)]
    [TestCase(6, 7)]
    [TestCase(7, 4)]
    [TestCase(9, 4)]
    [TestCase(1, 2)]
    [TestCase(2, 3)]
    [TestCase(-1, 0)]
    public void CycleCameraMode_FromANumber_IsTheOneAfterIt(int from, int to)
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());

        camera.SetObserverMode(from).ShouldBeTrue();
        camera.ObserverMode.ShouldBe(from);

        camera.CycleCameraMode();
        camera.ObserverMode.ShouldBe(to);
    }

    /// <summary>`spec_mode 3` keeps the last view's place and turns to whom is followed (`CalcFixedView`, `hltvcamera.cpp:469-487`, B1108).</summary>
    [Test]
    public void FrameView_InTheFixedCamera_StaysAndTurnsToTheNextPlayer()
    {
        (CameraPresenter camera, _, SpectatorView spectator) = Camera(SourceTv());
        spectator.Spectating = Second;
        camera.EnterThirdPerson();
        FreeCamera chase = camera.FrameView(0.01d, 0.01d, paused: false);

        camera.SetObserverMode(ObserverModes.Fixed);
        camera.FrameView(0.01d, 0.01d, paused: false).Origin.ShouldBe(chase.Origin);
        chase.Origin.X.ShouldBeGreaterThan(100f, "the control: the first player is behind this camera");

        camera.CycleTarget(reverse: false);
        spectator.Spectating.ShouldBe(First);
        camera.FrameView(0.01d, 0.01d, paused: false);
        FreeCamera turned = camera.FrameView(0.01d, 0.01d, paused: false);

        turned.Origin.ShouldBe(chase.Origin);
        System.MathF.Abs(turned.Angles.Yaw).ShouldBe(180f, 0.1f);
        camera.Ears()!.Origin.ShouldBe(chase.Origin);
        turned.FieldOfView.ShouldBe(chase.WithFieldOfView(new ViewFov(90f, 75).Rendered(camera.Aspect, false)).FieldOfView, 0.01f, "`m_flFOV`, as roaming has");
    }

    /// <summary>A pause holds the fixed camera mid-turn (above Valve, D279), and a playing frame goes on.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void FrameView_InTheFixedCamera_TurnsOnlyWhilePlaying(bool paused)
    {
        DemoMoments played = SourceTv();
        (CameraPresenter camera, FakeLoadView window, SpectatorView spectator) = Camera(played);
        spectator.Spectating = First;
        camera.EnterThirdPerson();
        At(FirstDead);
        camera.FrameView(0.01d, 0.01d, paused: false).Angles.Pitch.ShouldBe(ChaseCamera.DeadPitch, "the control: down at the dead");

        camera.SetObserverMode(ObserverModes.Fixed);
        camera.FrameView(0.01d, 0.01d, paused: false);
        camera.FrameView(0.01d, 0.01d, paused: false).Angles.Pitch.ShouldBe(ChaseCamera.DeadPitch, 0.01f, "nobody alive to look at");

        At(BothAlive);
        camera.FrameView(0.1d, 0.1d, paused);
        float after = camera.FrameView(0.1d, 0.1d, paused: true).Angles.Pitch;

        (System.MathF.Abs(after - ChaseCamera.DeadPitch) > 1f).ShouldBe(!paused);

        void At(int tick)
        {
            played.Run(tick, playing: true);
            window.Window = window.Window with { Tick = tick, ShownTick = tick };
        }
    }

    /// <summary>A seek's window turns it a tick at a time, as playing through those ticks would (D270).</summary>
    [Test]
    public void ViewCameraAt_InTheFixedCamera_StepsAsPlayingDoes()
    {
        FreeCamera Landed(bool seeking)
        {
            (CameraPresenter camera, _, SpectatorView spectator) = Camera(SourceTv());
            spectator.Spectating = Second;
            camera.EnterThirdPerson();
            camera.FrameView(0.01d, 0.01d, paused: false);
            camera.SetObserverMode(ObserverModes.Fixed);
            camera.CycleTarget(reverse: false);

            for (int tick = 0; tick < 3; tick++)
            {
                _ = seeking
                    ? camera.ViewCameraAt(BothAlive)
                    : camera.FrameView(spectator.SecondsPerTick, spectator.SecondsPerTick, paused: false);
            }

            return camera.ViewCameraNow(0d);
        }

        Landed(seeking: true).Angles.ShouldBe(Landed(seeking: false).Angles);
        System.MathF.Abs(Landed(seeking: true).Angles.Yaw).ShouldBe(180f, 0.1f, "the control: it turned");
    }

    /// <summary>A number `CalcView` has no case for leaves the view where it was (`hltvcamera.cpp:531-545`), looking at nobody.</summary>
    [Test]
    public void FrameView_InAModeWithoutAView_IsTheLastView()
    {
        (CameraPresenter camera, _, SpectatorView spectator) = Camera(SourceTv());
        spectator.Spectating = Second;
        camera.EnterThirdPerson();
        FreeCamera chase = camera.FrameView(0.01d, 0.01d, paused: false);

        camera.SetObserverMode(9);
        camera.CycleTarget(reverse: false);
        camera.FrameView(0.01d, 0.01d, paused: false);
        FreeCamera kept = camera.FrameView(0.01d, 0.01d, paused: false);

        (kept.Origin, kept.Angles, kept.FieldOfView).ShouldBe((chase.Origin, chase.Angles, chase.FieldOfView));
        camera.FirstPerson.ShouldBeFalse();
        camera.Fly(static () => throw new System.InvalidOperationException("no flight here"), 0.01d).ShouldBeFalse();
    }

    /// <summary>Neither a point-of-view demo nor no demo has such a camera: `spec_mode` is an observer's (`SpectatorGUI.cpp:832-835`, D128).</summary>
    [Test]
    public void SetObserverMode_OfAFixedCameraWithNoSourceTvDemo_ChangesNothing()
    {
        (CameraPresenter recorded, _, _) = Camera(Pov());
        recorded.DemoOpening(spectateWho: null);
        recorded.SetObserverMode(ObserverModes.Fixed).ShouldBeTrue();
        recorded.Mode.ShouldBe(CameraMode.FirstPerson);

        (CameraPresenter none, _, _) = Camera(played: null);
        none.SetObserverMode(ObserverModes.Fixed).ShouldBeTrue();
        none.Mode.ShouldBe(CameraMode.Free);
    }

    /// <summary>The next demo does not open in a place of the last one's map (`game_newmap`, `hltvcamera.cpp:661-677`).</summary>
    [Test]
    public void DemoOpening_FromAFixedCamera_OpensInTheFreeOne()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());
        camera.SetObserverMode(ObserverModes.Fixed);

        camera.DemoOpening(spectateWho: null);

        camera.Mode.ShouldBe(CameraMode.Free);
    }

    /// <summary>Asked for the mode it has, the camera does nothing (`C_HLTVCamera::SetMode`, `hltvcamera.cpp:549-550`), so it says nothing either.</summary>
    [TestCase(CameraMode.Free)]
    [TestCase(CameraMode.FirstPerson)]
    [TestCase(CameraMode.ThirdPerson)]
    public void EnterCamera_TheModeItHas_ChangesNothing(CameraMode mode)
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());
        camera.EnterCamera(mode);
        int changes = window.Names.Count(static name => name == nameof(ICameraView.CameraChanged));

        camera.EnterCamera(mode).ShouldBeTrue("the key is still the camera's");

        camera.Mode.ShouldBe(mode);
        window.Names.Count(static name => name == nameof(ICameraView.CameraChanged)).ShouldBe(changes);
        changes.ShouldBe(mode == CameraMode.Free ? 0 : 1, "the control: it opens in the free camera");
    }

    [Test]
    public void ToggleFirstPerson_Twice_EntersTheEyesAndLeavesToTheFreeCamera()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());

        camera.ToggleFirstPerson().ShouldBeTrue();
        camera.Mode.ShouldBe(CameraMode.FirstPerson);
        camera.FirstPerson.ShouldBeTrue();

        camera.ToggleFirstPerson().ShouldBeTrue();
        camera.Mode.ShouldBe(CameraMode.Free);
        window.Names.ShouldBe([nameof(ICameraView.CameraChanged), nameof(ICameraView.CameraChanged)]);
    }

    [Test]
    public void EffectiveMode_InTheEyesOfADeadTarget_IsTheChaseWhileTheModeAskedForStays()
    {
        DemoMoments played = SourceTv();
        (CameraPresenter camera, FakeLoadView window, SpectatorView spectator) = Camera(played);
        spectator.Spectating = First;
        camera.ToggleFirstPerson();

        camera.EffectiveMode.ShouldBe(CameraMode.FirstPerson, "the control: alive at this tick");

        played.Run(FirstDead, playing: true);
        window.Window = new CameraWindow(FirstDead, FirstDead, 1280, 720, false);

        camera.Mode.ShouldBe(CameraMode.FirstPerson);
        camera.EffectiveMode.ShouldBe(CameraMode.ThirdPerson, "CalcInEyeCamView hands a dead target to the chase camera");
        camera.FirstPerson.ShouldBeFalse();

        // Leaving asks the mode that was ASKED FOR: a dead target must not make the key enter a mode already on.
        camera.ToggleFirstPerson();
        camera.Mode.ShouldBe(CameraMode.Free);
    }

    [Test]
    public void DemoOpening_OfAPointOfViewDemo_OpensOnTheRecordersCamera()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(Pov());

        camera.DemoOpening(spectateWho: null);

        camera.Mode.ShouldBe(CameraMode.FirstPerson);
        window.Names.ShouldBeEmpty("opening on it is not a change the window is told of; the load shows the demo next");
    }

    /// <remarks>
    /// **The headless instrument is exempt from the POV lock** (B378), as at `RefusedByTheDemo` and `DemoOpened`: a
    /// placed `TF2VIEW_CAMERA` is a measurement. Without the exemption here a POV capture logged the placed camera and
    /// photographed the recorder's eyes. The test above is the control: same demo, no variable, first person.
    /// </remarks>
    [Test]
    [NonParallelizable]
    public void DemoOpening_OfAPointOfViewDemoWithAPlacedCamera_KeepsTheFreeCamera()
    {
        string? before = System.Environment.GetEnvironmentVariable(FreeCameraController.CameraVariable);

        try
        {
            System.Environment.SetEnvironmentVariable(FreeCameraController.CameraVariable, "0 -152 600 -35 235");

            (CameraPresenter camera, _, _) = Camera(Pov());

            camera.DemoOpening(spectateWho: null);

            camera.Mode.ShouldBe(CameraMode.Free);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable(FreeCameraController.CameraVariable, before);
        }
    }

    [Test]
    public void DemoOpening_OfASourceTvDemo_KeepsTheFreeCamera()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());

        camera.DemoOpening(spectateWho: null);

        camera.Mode.ShouldBe(CameraMode.Free, "a SourceTV recording has no recorder: the choice of camera is real");
    }

    [Test]
    public void DemoOpening_WithAPlayerNamedByEntity_FollowsThemInFirstPerson()
    {
        (CameraPresenter camera, FakeLoadView window, SpectatorView spectator) = Camera(SourceTv());

        camera.DemoOpening(spectateWho: "2");
        camera.FindSpectated();

        spectator.Spectating.ShouldBe(Second);
        camera.Mode.ShouldBe(CameraMode.FirstPerson, "naming somebody is asking to watch them");
        window.Names.ShouldBeEmpty();
    }

    /// <summary>B1001: the launch's camera is the one the opening's window is seen through, and is entered at its landing.</summary>
    [TestCase(CameraMode.FirstPerson)]
    [TestCase(CameraMode.ThirdPerson)]
    public void OpenIn_AModeTheLaunchAsksFor_IsTheWindowsCameraUntilTheLanding(CameraMode mode)
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());
        System.Numerics.Vector3 free = Origin(camera);

        camera.OpenIn(mode);

        camera.EffectiveMode.ShouldBe(mode);
        Origin(camera).ShouldNotBe(free, "the window is seen from a player and not from the free camera");
        window.Names.ShouldBeEmpty("entered at the landing, which says so");

        camera.OpeningLanded();

        camera.Mode.ShouldBe(CameraMode.Free);
        window.Names.ShouldBe([nameof(ICameraView.CameraChanged)]);
    }

    /// <summary>The name is looked up on every frame shown, so it may be found on either side of the opening.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void OpenIn_ThirdPersonWithAPlayerNamed_ChasesThem(bool foundFirst)
    {
        (CameraPresenter camera, _, SpectatorView spectator) = Camera(SourceTv());
        camera.DemoOpening(spectateWho: "2");

        if (foundFirst)
        {
            camera.FindSpectated();
        }

        camera.OpenIn(CameraMode.ThirdPerson).ShouldBeTrue();
        camera.FindSpectated();

        (spectator.Spectating, camera.Mode).ShouldBe((Second, CameraMode.ThirdPerson));

        // Where the name alone leaves it, for a landing with nobody to follow.
        camera.OpeningLanded().ShouldBeTrue();
        camera.Mode.ShouldBe(CameraMode.FirstPerson);
    }

    /// <summary>The name found first has put on the mode the launch asks for: a choice made since is still a choice.</summary>
    [Test]
    public void OpenIn_FirstPersonWithAPlayerAlreadyFound_StillKnowsALaterChoice()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());
        camera.DemoOpening(spectateWho: "2");
        camera.FindSpectated();

        camera.OpenIn(CameraMode.FirstPerson).ShouldBeTrue();
        camera.EnterCamera(CameraMode.ThirdPerson);

        camera.OpeningLanded().ShouldBeFalse();
        camera.Mode.ShouldBe(CameraMode.ThirdPerson);
    }

    /// <summary>A demo opened over one still seeking to its opening starts on its own camera, and the old landing leaves it alone.</summary>
    [Test]
    public void DemoOpening_BeforeTheLastDemosOpeningLanded_StartsOnItsOwnCamera()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());
        camera.OpenIn(CameraMode.ThirdPerson).ShouldBeTrue();

        camera.DemoOpening(spectateWho: "2");

        camera.Mode.ShouldBe(CameraMode.Free);

        camera.FindSpectated();

        (camera.Mode, camera.OpeningLanded()).ShouldBe((CameraMode.FirstPerson, false));
    }

    [Test]
    public void OpenIn_AModeTheDemoRefuses_LeavesTheRecordersEyes()
    {
        (CameraPresenter camera, _, _) = Camera(Pov());
        camera.DemoOpening(spectateWho: null);

        camera.OpenIn(CameraMode.ThirdPerson).ShouldBeFalse();

        camera.Mode.ShouldBe(CameraMode.FirstPerson);
    }

    [Test]
    public void OpeningLanded_AfterTheUserChoseAnotherCamera_LeavesTheirs()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());
        camera.OpenIn(CameraMode.FirstPerson).ShouldBeTrue();

        camera.EnterCamera(CameraMode.ThirdPerson);

        camera.OpeningLanded().ShouldBeFalse();
        camera.Mode.ShouldBe(CameraMode.ThirdPerson);
    }

    [Test]
    public void OpeningLanded_OnADemoThatOpenedInItsRecordersEyes_StaysThere()
    {
        (CameraPresenter camera, _, _) = Camera(Pov());
        camera.DemoOpening(spectateWho: null);

        camera.OpenIn(CameraMode.FirstPerson);
        camera.OpeningLanded();

        camera.Mode.ShouldBe(CameraMode.FirstPerson);
    }

    private static System.Numerics.Vector3 Origin(CameraPresenter camera)
    {
        (float x, float y, float z) = camera.ViewCameraAt(BothAlive).Origin;
        return new System.Numerics.Vector3(x, y, z);
    }

    [Test]
    public void DemoOpening_WithANameNobodyHas_EndsAHeadlessRunAndChoosesNormally()
    {
        (CameraPresenter camera, FakeLoadView window, SpectatorView spectator) = Camera(SourceTv());

        camera.DemoOpening(spectateWho: "nobody by this name");
        camera.FindSpectated();

        spectator.Spectating.ShouldBeNull();
        camera.Mode.ShouldBe(CameraMode.Free);
        window.Names.ShouldBe([nameof(ICameraView.FailHeadless)]);
    }

    [Test]
    public void EnterCamera_TheFreeCameraOnAPointOfViewDemo_IsRefusedAndSaysSo()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(Pov());
        camera.DemoOpening(spectateWho: null);

        camera.EnterCamera(CameraMode.Free).ShouldBeTrue();
        camera.EnterCamera(CameraMode.ThirdPerson).ShouldBeTrue();
        camera.ToggleFirstPerson().ShouldBeTrue();
        camera.ResetCamera().ShouldBeTrue();

        camera.Mode.ShouldBe(CameraMode.FirstPerson, "a point-of-view demo takes no manual camera (D128, D188)");
        window.Names.ShouldBe(Enumerable.Repeat("Say: POV demo: the camera is the recorder's own.", 4));
    }

    [Test]
    public void DemoOpened_OfAPointOfViewDemoNotYetInItsEyes_EntersThem()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(Hosted.Build(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true)), tick: 105);

        camera.Mode.ShouldBe(CameraMode.Free, "the control: nothing told the camera a demo was opening");

        camera.DemoOpened();

        camera.Mode.ShouldBe(CameraMode.FirstPerson);
        window.Names.ShouldBe([nameof(ICameraView.CameraChanged)]);
    }

    [Test]
    public void DemoOpened_OfASourceTvDemo_ChangesNothing()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());

        camera.DemoOpened();

        camera.Mode.ShouldBe(CameraMode.Free);
        window.Names.ShouldBeEmpty();
    }

    [Test]
    public void ResetCamera_FromTheChase_ReturnsToAnUnplacedFreeCameraAndLetsGoOfHeldKeys()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());
        camera.EnterCamera(CameraMode.ThirdPerson);
        camera.Free.Origin = (1f, 2f, 3f);

        camera.ResetCamera().ShouldBeTrue();

        camera.Mode.ShouldBe(CameraMode.Free);
        camera.Free.Origin.ShouldBeNull("the overhead placement is computed when the camera is next asked for");
        window.Names.ShouldBe(
            [nameof(ICameraView.CameraChanged), nameof(ICameraView.ReleaseHeldKeys), nameof(ICameraView.CameraChanged)],
            "the keys are let go before the window is told, so a held key cannot move the re-placed camera");
    }

    [Test]
    public void Fly_OutsideTheFreeCamera_NeverReadsTheInput()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());
        camera.EnterCamera(CameraMode.ThirdPerson);
        int read = 0;

        bool moved = camera.Fly(
            () =>
            {
                read++;

                return default;
            },
            seconds: 0.016);

        moved.ShouldBeFalse();
        read.ShouldBe(0, "reading a button consumes its impulse bits; a chase frame must not spend them");
    }

    [Test]
    public void Fly_InTheFreeCamera_ReadsTheInputExactlyOnce()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());
        int read = 0;

        camera.Fly(
            () =>
            {
                read++;

                return default;
            },
            seconds: 0.016);

        read.ShouldBe(1);
    }

    /// <remarks>
    /// **The free camera flies at the server's speeds as they stand at each move** (B848): `FullNoClipMove` reads
    /// `sv_maxspeed` and `sv_specspeed` on every move (`gamemovement.cpp:2260`), and the client applies each `net_SetConVar`
    /// as its packet is read. Before the demo player has read anything a move is Valve's 96 units in a tenth of a second;
    /// once the server quadrupled the ceiling it is 384; and with no demo it is 96 again.
    /// </remarks>
    [Test]
    public void Fly_BeforeAndAfterTheServerRaisedItsSpeeds_MovesAtTheSpeedInForce()
    {
        Core.Net.ServerConVars raised = new();
        raised.Apply(new Core.Net.SetConVarMessage([new("sv_maxspeed", "640"), new("sv_specspeed", "6")]));
        Core.Net.ServerConVars? server = null;
        (CameraPresenter camera, _, _) = Camera(SourceTv(), server: () => server);
        camera.Free.Angles = (0f, 0f);
        System.Collections.Generic.List<float> moved = [];

        foreach (Core.Net.ServerConVars? read in (Core.Net.ServerConVars?[])[null, raised, null])
        {
            server = read;
            float before = camera.Free.Origin?.X ?? 0f;
            camera.Fly(static () => new FlightInput(Forward: 1f, Right: 0f, Up: 0f, Walk: false), FreeCameraController.MaximumFrameSeconds);
            moved.Add(camera.Free.Origin!.Value.X - before);
        }

        moved.ConvertAll(static step => System.MathF.Round(step, 2)).ShouldBe([96f, 384f, 96f]);
    }

    [Test]
    public void CycleTarget_InTheFreeCamera_DoesNothing()
    {
        (CameraPresenter camera, FakeLoadView window, SpectatorView spectator) = Camera(SourceTv());
        spectator.Spectating = First;

        camera.CycleTarget(reverse: false);

        spectator.Spectating.ShouldBe(First, "in the free camera the button is the look-around drag (D135)");
        window.Names.ShouldBeEmpty();
    }

    [Test]
    public void CycleTarget_WhileChasing_FollowsTheNextPlayerAndTellsTheWindow()
    {
        (CameraPresenter camera, FakeLoadView window, SpectatorView spectator) = Camera(SourceTv());
        spectator.Spectating = First;
        camera.EnterCamera(CameraMode.ThirdPerson);

        camera.CycleTarget(reverse: false);

        spectator.Spectating.ShouldBe(Second);
        window.Names.ShouldBe([nameof(ICameraView.CameraChanged), nameof(ICameraView.CameraChanged)]);
    }

    [Test]
    public void Aspect_BeforeTheViewportHasASize_IsSixteenByNine()
    {
        (CameraPresenter camera, FakeLoadView window, _) = Camera(SourceTv());

        camera.Aspect.ShouldBe(1280f / 720f);

        window.Window = new CameraWindow(BothAlive, BothAlive, 0, 0, false);

        camera.Aspect.ShouldBe(16f / 9f);
    }

    [Test]
    public void ReadPosition_WithTheReadoutOff_IsNothing()
    {
        (CameraPresenter camera, _, _) = Camera(SourceTv());

        camera.ReadPosition().ShouldBe(default);
    }

    [Test]
    public void Spectate_FromTheLaunchOptions_SetsWhoAndWhetherTheDirectorChooses()
    {
        (CameraPresenter camera, _, SpectatorView spectator) = Camera(SourceTv());

        camera.Spectate(Second, autoDirector: false);

        spectator.Spectating.ShouldBe(Second);
        spectator.AutoDirector.ShouldBeFalse();
        camera.Followed(BothAlive).ShouldBe(Second);
    }

    /// <remarks>
    /// **A config's `spec_autodirector` read again leaves whom the spectator follows** (B816 reviews 2, 3): a game folder
    /// chosen later applies its configs' director without the launch line's `--spectate` resetting the choice. The control:
    /// the director was on before.
    /// </remarks>
    [Test]
    public void UseAutoDirector_AfterASpectateChoice_ChangesOnlyTheDirector()
    {
        (CameraPresenter camera, _, SpectatorView spectator) = Camera(SourceTv());
        camera.Spectate(Second, autoDirector: true);
        spectator.AutoDirector.ShouldBeTrue("the control: the director was on");

        camera.UseAutoDirector(false);

        spectator.AutoDirector.ShouldBeFalse();
        spectator.Spectating.ShouldBe(Second);
    }

    /// <summary>What the camera is asked for changes with the mode and with how the bodies are sampled (B1000 review 4); the control: nothing changed.</summary>
    [Test]
    public void Asked_AfterTheModeOrTheSamplingChanges_IsAnother()
    {
        (CameraPresenter camera, _, SpectatorView spectator) = Camera(SourceTv());
        bool playing = true;
        spectator.Interpolating = () => playing;
        CameraAsked first = camera.Asked();

        camera.Asked().ShouldBe(first, "the control");
        camera.EnterThirdPerson().ShouldBeTrue();
        CameraAsked chasing = camera.Asked();
        playing = false;

        chasing.ShouldNotBe(first);
        camera.Asked().ShouldNotBe(chasing);
    }
}
