using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Whose eyes the first-person view uses, and which of the two mechanisms answers.
/// </summary>
/// <remarks>
/// **This was <c>MainForm.FollowedEntity</c>, <c>Spectated</c>, <c>FirstPersonCamera</c>,
/// <c>PlayerAt</c> and <c>Ducking</c>** (B188, D90), so none of it had a test — reaching it meant an
/// STA thread, a device and the desktop lock. The only thing it wanted from a window was the
/// viewport's aspect ratio.
///
/// **Valve computes a view on the PLAYER, dispatching on observer mode** —
/// <c>C_BasePlayer::CalcView</c> (<c>c_baseplayer.h:112</c>) to <c>CalcObserverView</c> (<c>:455</c>)
/// to <c>CalcInEyeCamView</c>/<c>CalcChaseCamView</c>/<c>CalcRoamingView</c> (<c>:463</c>). Not in
/// the window there either.
///
/// **Every case here is a PAIR of demo kinds**, because the two mechanisms are the whole subject: a
/// POV demo carries a recorded camera and an STV demo does not, and a test using only one cannot
/// tell "picked the right mechanism" from "only ever does one thing".
/// </remarks>
public sealed class SpectatorViewTests
{
    [Test]
    public void Followed_OnAPovDemo_IsTheRecorder()
    {
        // A point-of-view demo carries the camera the recording client computed, so the entity to
        // hide is the one that did the recording — whatever the roster says.
        SpectatorView view = View(Eyes(recorder: 7, recorded: true, players: [Player(3), Player(7)]));

        view.Followed(tick: 100).ShouldBe(7);
    }

    [Test]
    public void Followed_OnAPovDemoInEye_IsTheObserverTarget()
    {
        // **B417.** A recorder spectating in-eye sees through the target's eyes, with the target's viewmodel:
        // `CBaseViewModel::ShouldTransmit` sends it for `OBS_MODE_IN_EYE` on its owner (`baseviewmodel.cpp:91`).
        SpectatorView view = View(Eyes(
            recorder: 7,
            recorded: true,
            players: [Player(3), Player(7) with { ObserverMode = ObserverModes.InEye, ObserverTarget = 3, LifeState = 2 }]));

        view.Followed(tick: 100).ShouldBe(3);
    }

    [Test]
    public void Followed_OnAPovDemoInAnyOtherObserverMode_IsTheRecorder()
    {
        // The control: a target is only followed in-eye. In chase the recorder still names one, and it is not "me".
        SpectatorView view = View(Eyes(
            recorder: 7,
            recorded: true,
            players: [Player(3), Player(7) with { ObserverMode = ObserverModes.Chase, ObserverTarget = 3, LifeState = 2 }]));

        view.Followed(tick: 100).ShouldBe(7);
    }

    [Test]
    public void Effective_OnAPovDemoInEyeOnALivingTarget_IsFirstPerson()
    {
        // The recorder is dead and in-eye: TF2 is in first person on the target (`LocalPlayerInFirstPersonView` allows IN_EYE).
        SpectatorView view = View(Eyes(
            recorder: 7,
            recorded: true,
            players: [Player(3), Player(7) with { ObserverMode = ObserverModes.InEye, ObserverTarget = 3, LifeState = 2 }]));

        view.Effective(tick: 100, CameraMode.FirstPerson).ShouldBe(CameraMode.FirstPerson);
    }

    [Test]
    public void Chase_OnAPovDemoInTheDeathCam_IsTheRecordersDeathCam()
    {
        // **D128, D153 and the owner, 2026-09-22:** a POV demo only ever shows what the recorder saw — *"run the cam the
        // same way tf2 does"*. With the recorder in his deathcam that is `C_TFPlayer::CalcDeathCamView` (B745), not a
        // chase behind somebody else and not the recorded viewpoint: on its first frame it backs the minimum sixteen
        // units along his own eye angles from his eye, which is the recorded origin plus his class's height.
        SpectatorView view = View(Eyes(
            recorder: 7,
            recorded: true,
            players: [Player(7, x: 500f) with { ObserverMode = ObserverModes.DeathCam, LifeState = 2 }],
            viewX: 100f));

        FreeCamera camera = view.Chase(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        camera.Origin.X.ShouldBe(100f - 16f, 0.001f);
        camera.Origin.Z.ShouldBe(PlayerEye.Standing(3), 0.001f);
    }

    [Test]
    public void Followed_OnASourceTvDemo_IsTheChosenPlayer()
    {
        // **The control, and the case that found a real bug.** An STV recording carries no camera,
        // so a target has to be chosen — and taking the first player in the list took the SourceTV
        // camera entity instead (docs/findings/29).
        SpectatorView view = View(Eyes(recorder: null, recorded: false, players: [Player(3)]));

        view.Followed(tick: 100).ShouldBe(3);
    }

    [Test]
    public void Followed_WithAnOverride_IsTheNamedEntity()
    {
        // `--spectate 4`, which is how a capture is aimed at one player.
        SpectatorView view = View(Eyes(recorder: null, recorded: false, players: [Player(3), Player(4)]));

        view.Spectating = 4;

        view.Followed(tick: 100).ShouldBe(4);
    }

    [Test]
    public void Followed_WithAnOverrideNobodyMatches_FallsBackAndSaysSo()
    {
        // **Falls back rather than failing.** A spy is dead, in the lobby, or another class for most
        // of a match, and a viewer that went black for those stretches would be worse than one that
        // shows somebody. It says so, because "I asked for entity 11 and got somebody else" is
        // exactly the kind of thing that reads as a decode bug.
        RecordingLogger log = new();
        SpectatorView view = new(log)
        {
            Eyes = Eyes(recorder: null, recorded: false, players: [Player(3)]),
            Spectating = 11,
        };

        view.Followed(tick: 100).ShouldBe(3);
        log.Count("--spectate 11 is not playing").ShouldBe(1);
    }

    [Test]
    public void Followed_WithNoDemoLoaded_IsNull()
    {
        // Every frame of a freshly opened viewer.
        new SpectatorView(new RecordingLogger()).Followed(tick: 0).ShouldBeNull();
    }

    [Test]
    public void Eye_OnAPovDemo_UsesTheRecordedCamera()
    {
        // **Used as it stands while the recorder plays.** Rebuilding it from the recorder's entity would be wrong — measured,
        // the two part company by 169 units the moment the recorder dies. Observing, the engine's observer view takes over
        // (B745, `SpectatorViewObserverTests`).
        SpectatorView view = View(
            Eyes(recorder: 7, recorded: true, players: [Player(7, x: 500f)], viewX: 100f));

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        eye.Origin.X.ShouldBe(100f);
    }

    [Test]
    public void Eye_OnASourceTvDemo_UsesTheSpectatedPlayersOwnPosition()
    {
        // **The control for the pair**, and it is what shows the two mechanisms are actually
        // different: same tick, same aspect, and the camera comes from the player rather than from a
        // recorded view that does not exist.
        SpectatorView view = View(
            Eyes(recorder: null, recorded: false, players: [Player(3, x: 500f)]));

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        eye.Origin.X.ShouldBe(500f);
    }

    [Test]
    public void Eye_ForACrouchingPlayer_IsLowerThanForAStandingOne()
    {
        // `FL_DUCKING` on `m_fFlags` lowers the eye by more than a foot. Two players who differ only
        // in that flag, because one height on its own cannot say whether the flag was read.
        SpectatorView standing = View(Eyes(recorder: null, recorded: false, players: [Player(3)]));
        SpectatorView ducking = View(
            Eyes(
                recorder: null,
                recorded: false,
                players: [Player(3) with { Flags = PlayerActivityState.Ducking }]));

        float up = standing.Eye(100, 1.6f).ShouldNotBeNull().Origin.Z;
        float down = ducking.Eye(100, 1.6f).ShouldNotBeNull().Origin.Z;

        down.ShouldBeLessThan(up);
    }

    [Test]
    public void Eye_WithNobodyToFollow_IsNull()
    {
        // An STV demo seeked to a tick before anyone spawned. Null rather than a camera at the world
        // origin, which would look like a rendering fault rather than the end of the material.
        View(Eyes(recorder: null, recorded: false, players: [])).Eye(100, 1.6f).ShouldBeNull();
    }

    [Test]
    public void Constructor_WithNoLogger_Refuses()
    {
        Should.Throw<ArgumentNullException>(() => new SpectatorView(spectate: null!));
    }

    /// <summary>The fixed camera looks at `VEC_VIEW` over his feet, 72, ducking or not (`hltvcamera.cpp:482`), and at him alone who was picked (B1108).</summary>
    [Test]
    public void LivingTarget_OfOnePicked_Is72OverHisFeetDuckingOrNot()
    {
        SpectatorView view = View(Eyes(
            recorder: 1, recorded: false, [Player(2, x: 50f), Player(3, x: 80f) with { Flags = PlayerActivityState.Ducking }, Player(4) with { LifeState = 2 }]));

        view.LivingTarget(drawn: 100).ShouldBeNull("nobody is picked, though there is one to choose");

        view.Spectating = 2;
        view.LivingTarget(drawn: 100).ShouldBe(new System.Numerics.Vector3(50f, 0f, 72f));
        view.Spectating = 3;
        view.LivingTarget(drawn: 100).ShouldBe(new System.Numerics.Vector3(80f, 0f, 72f));

        view.Spectating = 4;
        view.LivingTarget(drawn: 100).ShouldBeNull("dead");
        view.Spectating = 9;
        view.LivingTarget(drawn: 100).ShouldBeNull("not there, and no other instead");
    }

    [Test]
    public void Cycle_WithSeveralToFollow_MovesToTheNextAndSaysWhere()
    {
        // **This was `MainForm.CycleTarget`** (B188, D90). Which player comes next is a question
        // about a roster, and the window's only stake in the answer is that something changed.
        SpectatorView view = View(Eyes(recorder: 1, recorded: false, [Player(1), Player(2)]));
        view.Spectating = 1;

        SpectatorSwitch switched = view.Cycle(tick: 100, reverse: false);

        switched.Switched.ShouldBeTrue();
        view.Spectating.ShouldBe(2, "the point of cycling is that the target actually moves");
        switched.Message.ShouldContain("entity 2");
    }

    [Test]
    public void Cycle_WithAnEmptyRoster_LeavesTheTargetAloneAndSaysSo()
    {
        // **The target must NOT move on a refusal.** A cycle that reported failure while still
        // reassigning `Spectating` would look identical in the log and differ only on screen.
        SpectatorView view = View(Eyes(recorder: 1, recorded: false, []));
        view.Spectating = 7;

        SpectatorSwitch switched = view.Cycle(tick: 100, reverse: false);

        switched.Switched.ShouldBeFalse();
        view.Spectating.ShouldBe(7);
        switched.Message.ShouldBe("nobody else to follow at this tick");
    }

    [Test]
    public void Cycle_WithOnlyOnePlayer_WrapsBackToThatSamePlayer()
    {
        // **Pins existing behaviour rather than proposing better behaviour.** `SpectatorTarget.Next`
        // steps modulo the observable count, so one player cycles to itself and this reports a
        // switch that changes nothing — the log then says "following entity 1" when nothing moved.
        //
        // That is mildly odd and it is NOT this refactor's to change: `MainForm.CycleTarget` did
        // exactly the same, and a move that quietly improves behaviour is the hardest kind of
        // regression to find later. Written down here so the next reader knows it was seen and left.
        SpectatorView view = View(Eyes(recorder: 1, recorded: false, [Player(1)]));
        view.Spectating = 1;

        SpectatorSwitch switched = view.Cycle(tick: 100, reverse: false);

        switched.Switched.ShouldBeTrue();
        view.Spectating.ShouldBe(1);
    }

    [Test]
    public void Cycle_WithNoDemoOpen_RefusesRatherThanThrowing()
    {
        SpectatorView view = new(new RecordingLogger());

        view.Cycle(tick: 0, reverse: false).Switched.ShouldBeFalse();
    }

    [Test]
    public void Cycle_InReverse_MovesTheOtherWay()
    {
        // **A control on the direction flag.** Without it, `reverse` could be ignored entirely and
        // every forward test would still pass — the classic condition where correct and broken
        // predict the same observation.
        SpectatorView forward = View(Eyes(1, false, [Player(1), Player(2), Player(3)]));
        SpectatorView backward = View(Eyes(1, false, [Player(1), Player(2), Player(3)]));

        forward.Spectating = 2;
        backward.Spectating = 2;

        forward.Cycle(tick: 100, reverse: false);
        backward.Cycle(tick: 100, reverse: true);

        forward.Spectating.ShouldBe(3);
        backward.Spectating.ShouldBe(1);
    }

    [Test]
    public void Cycle_OverARoster_CountsTheObservableRatherThanEveryone()
    {
        // The line reports both numbers on purpose: "of N observable (M on the roster)" is what
        // tells a reader whether a small N is a filter working or a demo with nobody in it.
        SpectatorView view = View(Eyes(1, false, [Player(1), Player(2)]));
        view.Spectating = 1;

        view.Cycle(tick: 100, reverse: false).Message.ShouldContain("2 on the roster");
    }

    [Test]
    public void Fov_OnAPovDemo_IsTheRecordersGetFov()
    {
        // `CalcPlayerView` ends with `fov = GetFOV()`, and `OnRenderStart` sets `default_fov` from `m_iDefaultFOV`.
        ViewFov fov = View(Eyes(7, true, [Zoomed(7) with { DefaultFov = 80 }])).Fov(100, CameraMode.FirstPerson, 0f, 0f);

        fov.ShouldBe(new ViewFov(20f, 80));
    }

    [Test]
    public void Fov_OnAPovDemoInTheFreeCamera_IsStillTheRecordersFov() =>
        View(Eyes(7, true, [Zoomed(7)])).Fov(100, CameraMode.Free, 0f, 0f).World.ShouldBe(20f);

    [Test]
    public void Fov_WithDemoFovOverride_IsTheOverride() =>
        View(Eyes(7, true, [Zoomed(7)])).Fov(100, CameraMode.FirstPerson, 70f, 0f).World.ShouldBe(70f);

    /// <remarks>Above Valve (D310): the viewer's own default zooms from a player's eyes, and leaves every other camera wide.</remarks>
    [TestCase(true, CameraMode.FirstPerson, 20f)]
    [TestCase(true, CameraMode.ThirdPerson, 90f)]
    [TestCase(true, CameraMode.Free, 90f)]
    [TestCase(false, CameraMode.FirstPerson, 20f)]
    [TestCase(false, CameraMode.Free, 90f)]
    public void Fov_ByTheViewersDefault_ZoomsFromHisEyesAlone(bool pov, CameraMode mode, float expected)
    {
        SpectatorView view = View(pov ? Eyes(7, true, [Zoomed(7)]) : Eyes(1, false, [Player(1) with { DefaultFov = 75, Team = 1 }, Zoomed(7)]));
        view.Spectating = 7;
        _ = view.Fov(100, CameraMode.FirstPerson, new ViewerSettings().DemoFovOverride, 0f);

        view.Fov(100, mode, new ViewerSettings().DemoFovOverride, 0f).World.ShouldBe(expected);
    }

    [Test]
    public void Fov_OnASourceTvDemoInEye_IsTheTargetsFovAndTheLocalDefault()
    {
        // `C_HLTVCamera::CalcInEyeCamView` takes `pPlayer->GetFOV()`; the local player here is the SourceTV client.
        SpectatorView view = View(Eyes(1, false, [Player(1) with { DefaultFov = 75, Team = 1 }, Zoomed(3)]));
        view.Spectating = 3;

        view.Fov(100, CameraMode.FirstPerson, 0f, 0f).ShouldBe(new ViewFov(20f, 75));
    }

    [Test]
    public void Fov_OnASourceTvDemoChasing_IsDefaultFovNotTheZoom()
    {
        // `C_HLTVCamera::CalcChaseCamView` never writes `fov`, so the view keeps `default_fov`.
        SpectatorView view = View(Eyes(1, false, [Player(1) with { DefaultFov = 75, Team = 1 }, Zoomed(3)]));
        view.Spectating = 3;

        view.Fov(100, CameraMode.ThirdPerson, 0f, 0f).World.ShouldBe(75f);
    }

    [Test]
    public void Fov_OnASourceTvDemoInEyeOnADeadTarget_IsDefaultFov()
    {
        // Dead, `CalcInEyeCamView` hands over to `CalcChaseCamView`, which leaves the field of view alone.
        SpectatorView view = View(Eyes(1, false, [Player(1) with { DefaultFov = 75, Team = 1 }, Zoomed(3) with { LifeState = 2 }]));
        view.Spectating = 3;

        view.Fov(100, CameraMode.FirstPerson, 0f, 0f).World.ShouldBe(75f);
    }

    [Test]
    public void Fov_OnASourceTvDemoRoaming_Is90UntilAnInEyeViewThenKeepsIt()
    {
        // `m_flFOV`: 90 from `C_HLTVCamera::Reset`, then whatever the last in-eye view set; `CalcRoamingView` reads it back.
        SpectatorView view = View(Eyes(1, false, [Player(1) with { DefaultFov = 75, Team = 1 }, Zoomed(3)]));
        view.Spectating = 3;

        float before = view.Fov(100, CameraMode.Free, 0f, 0f).World;
        view.Fov(100, CameraMode.FirstPerson, 0f, 0f);

        (before, view.Fov(100, CameraMode.Free, 0f, 0f).World).ShouldBe((90f, 20f));
    }

    [Test]
    public void Viewmodel_ZoomedFromTheDefault_NarrowsByTheSameAmount() =>
        new ViewFov(70f, 90).Viewmodel(54f).ShouldBe(34f);

    /// <remarks>
    /// **`m_flLastDistance` is history** (`hltvcamera.cpp:224-237`): a wall pulls the camera in at once and it comes back
    /// out at 32 units a second of game time, so half a second after a doorway it is still most of the way in. TF2
    /// reaches a tick by playing to it and has that history, and so does a seek here (D270): it draws every frame on the
    /// way, and the paused frame it lands on adds nothing. Before that a paused frame after a seek took the full 96, 36
    /// units further back than the reference (B528), and was patched by replaying three seconds of ticks (deleted, D295).
    /// </remarks>
    [Test]
    public void Chase_PausedHalfASecondAfterAWallLetGo_IsStillEasingOut()
    {
        // He runs along +X one unit a tick; a wall holds the camera to a quarter of its reach until he passes x = 100.
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Runner(),
            Spectating = 2,
            SecondsPerTick = 0.015f,
            World = static (from, _, _) => from.X < 100f ? 0.25f : 1f,
        };

        FreeCamera clear = view.Chase(tick: 400, aspect: 1f)!;
        for (int tick = 0; tick <= 133; tick++)
        {
            view.Chase(tick, aspect: 1f, seconds: 0.015d);
        }

        FreeCamera easing = view.Chase(tick: 133, aspect: 1f)!;

        (400f - clear.Origin.X).ShouldBe(96f, 0.01f, "the control: three seconds clear of any wall is the full distance");
        (133f - easing.Origin.X).ShouldBe(24f + (32f * 34 * 0.015f), 0.01f, "24 at tick 99, then 32 a second for 34 ticks");
    }

    /// <remarks>
    /// **The camera's trace is `MASK_SOLID` and skips only its target** (`hltvcamera.cpp:221`:
    /// `UTIL_TraceHull( targetOrigin1, cameraOrigin, WALL_MIN, WALL_MAX, MASK_SOLID, target1, COLLISION_GROUP_NONE, … )`),
    /// and `MASK_SOLID` carries `CONTENTS_MONSTER` (bspflags.h), which a player's hull is. A medic running behind his
    /// patient pulls the patient's chase camera in to the medic's chest, and it eases out from there (B533).
    /// </remarks>
    [Test]
    public void Chase_AnotherPlayerStandingBehindTheTarget_StopsTheCameraAtHisHull()
    {
        SpectatorView view = new(new RecordingLogger())
        {
            // The target at x = 200; a second player 40 units behind him. Hull ±24, and the camera's own box is ±6.
            Eyes = Eyes(null, false, [Player(2, 200f), Player(3, 160f)]),
            Spectating = 2,
            World = static (_, _, _) => 1f,
        };

        FreeCamera blocked = view.Chase(tick: 10, aspect: 1f)!;

        (200f - blocked.Origin.X).ShouldBe(40f - 24f - 6f, 0.01f);
    }

    [Test]
    public void Chase_ADeadPlayerBehindTheTarget_DoesNotStopTheCamera()
    {
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = Eyes(null, false, [Player(2, 200f), Player(3, 160f) with { LifeState = 2 }]),
            Spectating = 2,
            World = static (_, _, _) => 1f,
        };

        (200f - view.Chase(tick: 10, aspect: 1f)!.Origin.X).ShouldBe(96f, 0.01f);
    }

    /// <remarks>
    /// **A camera whose trace starts within <c>DIST_EPSILON</c> of a wall** (B604, the clip's Source form). The slab is
    /// |x| ≤ 4, grown to |x| ≤ 10 by the camera's ±6 box. Eyes 0.01 off its face: tracing INTO it clamps the entry to 0 and
    /// the camera goes to the eyes, `cameraOrigin = trace.endpos` (hltvcamera.cpp:232-236); tracing AWAY is in front of the
    /// face throughout, `d1 &gt; 0 &amp;&amp; d2 &gt; 0`, and reaches the whole 96.
    /// </remarks>
    [TestCase(10.01f, 0f, TestName = "Chase_EyesInsideTheEpsilonOfAWallBehindThem_SitsAtTheEyes")]
    [TestCase(-10.01f, 96f, TestName = "Chase_EyesInsideTheEpsilonOfAWallInFront_IsNotHeldAtTheWall")]
    public void Chase_EyesInsideTheEpsilonOfAWall_TracesFromThereAsSourceDoes(float x, float back)
    {
        MapLevel level = RotatedBrushTraceConformanceTests.Level();
        SolidBrush slab = RotatedBrushTraceConformanceTests.Slab(0f, 0f, 0f);
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = Eyes(null, false, [Player(2, x)]),
            Spectating = 2,
            World = (from, to, extent) => level.Trace(from, to, extent, [slab]).Fraction,
        };

        (x - view.Chase(tick: 10, aspect: 1f)!.Origin.X).ShouldBe(back, 0.01f);
    }

    /// <remarks>
    /// **`spec_autodirector` 0 is the watcher's own camera** (hltvcamera.cpp:109, :174-178): `bManual` takes
    /// `engine->GetViewAngles` and adds no offset. In demo playback those are the angles the demo recorded, and a
    /// SourceTV recording's are zero — so the camera looks along +X, level, while the target turns under it.
    /// `spec_mode` typed by hand turns the director off (SpectatorGUI.cpp:869), which is how every reference capture
    /// was taken (B535).
    /// </remarks>
    [Test]
    public void Chase_WithTheAutoDirectorOffOnASourceTvDemo_LooksAlongTheRecordingsOwnZeroAngles()
    {
        SpectatorView held = new(new RecordingLogger()) { Eyes = new Turner(), Spectating = 2, AutoDirector = false };
        SpectatorView directed = new(new RecordingLogger()) { Eyes = new Turner(), Spectating = 2 };

        FreeCamera camera = held.Chase(tick: 90, aspect: 1f)!;

        camera.Angles.ShouldBe((0f, 0f, 0f));
        camera.Origin.X.ShouldBe(-96f, 0.01f, "ninety-six units back along +X from a target at the origin");
        directed.Chase(tick: 90, aspect: 1f)!.Angles.ShouldBe((0f, 90f, 0f), "the control: the director's camera is his yaw now");
    }

    /// <remarks>
    /// **The target is where he is drawn, the fraction included** (B747): `C_HLTVCamera::CalcChaseCamView` reads
    /// `target1->GetRenderOrigin()` (hltvcamera.cpp:125), the interpolated origin the model is drawn at. He runs ten units a
    /// tick, so half a tick on the camera is five units on; read at the whole tick it would not move at all.
    /// </remarks>
    [Test]
    public void Chase_OnARunningTargetBetweenTicks_FollowsHimAsDrawn()
    {
        SpectatorView view = new(new RecordingLogger()) { Eyes = new Moving(static tick => [Player(2, (float)(tick * 10d))]), Spectating = 2 };

        float atTick = view.Chase(tick: 100, aspect: 1f)!.Origin.X;

        (view.Chase(tick: 100.5, aspect: 1f)!.Origin.X - atTick).ShouldBe(5f, 0.001f);
    }

    /// <remarks>`CalcInEyeCamView` puts the eye at `pPlayer->GetAbsOrigin()` (hltvcamera.cpp:315), the drawn origin (B747).</remarks>
    [Test]
    public void Eye_OnASourceTvTargetBetweenTicks_IsAtHisDrawnPosition()
    {
        SpectatorView view = new(new RecordingLogger()) { Eyes = new Moving(static tick => [Player(2, (float)(tick * 10d))]), Spectating = 2 };

        view.Eye(tick: 100.5, aspect: 1f)!.Origin.X.ShouldBe(1005f, 0.001f);
    }

    /// <remarks>
    /// **The players the trace meets are drawn too** (B747): the hull trace hits each one's collision box, which sits at
    /// his interpolated origin. The target stands at x = 200; a second player closes on him ten units a tick from 150 at
    /// tick 100, so the gap behind the target is 50 at the tick and 45 half a tick later. Less the ±24 hull and the
    /// camera's ±6 box, the camera sits 20 back, then 15 — a closer wall is taken at once (hltvcamera.cpp:232-236).
    /// </remarks>
    [Test]
    public void Chase_APlayerClosingBehindTheTargetBetweenTicks_StopsTheCameraAtHisDrawnHull()
    {
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Moving(static tick => [Player(2, 200f), Player(3, 150f + (float)((tick - 100d) * 10d))]),
            Spectating = 2,
            World = static (_, _, _) => 1f,
        };

        (200f - view.Chase(tick: 100, aspect: 1f, seconds: 0.015)!.Origin.X).ShouldBe(20f, 0.01f);
        (200f - view.Chase(tick: 100.5, aspect: 1f, seconds: 0.0075)!.Origin.X).ShouldBe(15f, 0.01f);
    }

    /// <remarks>
    /// **Paused, the camera is in the body the moment draws** (B747 review): `interpolating` off holds every entity at its
    /// last update (B399), and a camera sampled interpolated would sit `cl_interp` away from it.
    /// </remarks>
    [Test]
    public void Eye_OnASourceTvTargetWhilePaused_IsWhereHeIsHeld()
    {
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Moving(static tick => [Player(2, (float)(tick * 10d))], static _ => [Player(2, 7f)]),
            Spectating = 2,
            Interpolating = static () => false,
        };

        view.Eye(tick: 100.5, aspect: 1f)!.Origin.X.ShouldBe(7f, 0.001f);
    }

    /// <summary>Players as a function of the moment, the whole tick and the drawn fraction alike, as the demo answers.</summary>
    /// <param name="at">The players playing, interpolated.</param>
    /// <param name="held">The players paused; the same as playing when not given.</param>
    private sealed class Moving(Func<double, ScenePlayer[]> at, Func<double, ScenePlayer[]>? held = null) : IEyeSource
    {
        public bool HasRecordedView => false;

        public int? RecorderEntityIndex => null;

        public RecordedView? RecordedViewAt(int tick) => null;

        public IReadOnlyList<ScenePlayer> PlayersAt(int tick) => at(tick);

        public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true)
        {
            into.Clear();

            foreach (ScenePlayer player in (interpolating ? at : held ?? at)(tick))
            {
                into.Add(player);
            }
        }
    }

    /// <summary>One living player standing still, his eye yaw the tick asked for and his eye pitch ten degrees down.</summary>
    private sealed class Turner : IEyeSource
    {
        public bool HasRecordedView => false;

        public int? RecorderEntityIndex => null;

        public RecordedView? RecordedViewAt(int tick) => null;

        public IReadOnlyList<ScenePlayer> PlayersAt(int tick) => [Player(2) with { EyeYaw = tick, EyePitch = 10f }];
    }

    /// <summary>One living player at x = the tick asked for, looking along +X.</summary>
    private sealed class Runner : IEyeSource
    {
        public bool HasRecordedView => false;

        public int? RecorderEntityIndex => null;

        public RecordedView? RecordedViewAt(int tick) => null;

        public IReadOnlyList<ScenePlayer> PlayersAt(int tick) => [Player(2, tick)];
    }

    private static ScenePlayer Zoomed(int entity) => Player(entity) with { Fov = 20, DefaultFov = 90 };

    [Test]
    public void Target_WhileTheNamedPlayerIsAbsent_SaysSoOncePerAbsenceAndFollowsTheDefault()
    {
        // `--spectate 5` on a demo whose first ticks have no player 5: every camera, the HUD and the sound step ask
        // for the target several times a frame, and each asking wrote the warning again — over a hundred lines before
        // a capture's seek landed. The answer was always right; only the saying of it repeated.
        RecordingLogger log = new();
        SpectatorView view = new(log) { Eyes = new LateArrival(), Spectating = 5 };

        for (int asked = 0; asked < 4; asked++)
        {
            view.Target(tick: 0).ShouldNotBeNull().EntityIndex.ShouldBe(2, "the default is followed while the named player is away");
        }

        view.Target(tick: 3).ShouldNotBeNull().EntityIndex.ShouldBe(2);
        log.Count("--spectate 5 is not playing").ShouldBe(1);
        log.Count("--spectate 5 is not playing at tick 0; following the default").ShouldBe(1, "the tick it says is the first it was asked at");

        // He arrives, is followed, and leaves again: a second absence is news and is said once more.
        view.Target(tick: LateArrival.Arrives).ShouldNotBeNull().EntityIndex.ShouldBe(5);
        view.Target(tick: LateArrival.Leaves).ShouldNotBeNull().EntityIndex.ShouldBe(2);
        view.Target(tick: LateArrival.Leaves + 1).ShouldNotBeNull().EntityIndex.ShouldBe(2);

        log.Count("--spectate 5 is not playing").ShouldBe(2);
    }

    /// <summary>A roster whose player 5 is present only between two ticks.</summary>
    private sealed class LateArrival : IEyeSource
    {
        public const int Arrives = 10;

        public const int Leaves = 20;

        public bool HasRecordedView => false;

        public int? RecorderEntityIndex => null;

        public RecordedView? RecordedViewAt(int tick) => null;

        public IReadOnlyList<ScenePlayer> PlayersAt(int tick) =>
            tick is >= Arrives and < Leaves ? [Player(2), Player(5)] : [Player(2)];
    }

    private static SpectatorView View(IEyeSource eyes) =>
        new(new RecordingLogger()) { Eyes = eyes };

    private static Demo Eyes(
        int? recorder, bool recorded, IReadOnlyList<ScenePlayer> players, float viewX = 0f) =>
        new(recorder, recorded, players, viewX);

    private static ScenePlayer Player(int entity, float x = 0f) =>
        new(
            EntityIndex: entity,
            X: x,
            Y: 0f,
            Z: 0f,
            Team: SceneTeams.Red,
            Health: 125,
            PlayerClass: 3);

    /// <summary>A stand-in demo, which is three members rather than a file.</summary>
    private sealed class Demo(
        int? recorder, bool recorded, IReadOnlyList<ScenePlayer> players, float viewX) : IEyeSource
    {
        public bool HasRecordedView => recorded;

        public int? RecorderEntityIndex => recorder;

        public RecordedView? RecordedViewAt(int tick) =>
            recorded
                ? new RecordedView { ViewOrigin = (viewX, 0f, 0f) }
                : null;

        public IReadOnlyList<ScenePlayer> PlayersAt(int tick) => players;
    }
}
