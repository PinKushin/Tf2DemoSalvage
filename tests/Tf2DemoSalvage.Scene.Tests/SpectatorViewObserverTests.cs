using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A point-of-view recorder who is observing is drawn through the engine's observer view (B745).</summary>
/// <remarks>
/// **The wiring half.** <see cref="ObserverCameraConformanceTests"/> holds each view to the engine's arithmetic; this
/// holds that <see cref="SpectatorView.Eye(double, float)"/> hands the recorder's observer mode, target and freeze-cam
/// start to it. The recorder (a soldier, entity 7) has been in freeze cam since the recording began, on a living killer
/// (entity 9) standing 500 units along +X; the recorded viewpoint sits at the world origin.
/// </remarks>
public sealed class SpectatorViewObserverTests
{
    private const int Recorder = 7;

    private const int Killer = 9;

    [Test]
    public void Eye_ARecorderInFreezeCam_StandsTheDrawnDistanceBeforeHisKiller()
    {
        SpectatorView view = View(ObserverModes.FreezeCam);

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        UniformRandomStream random = new();
        float distance = random.RandomFloat(ObserverCamera.FreezeDistanceMin, ObserverCamera.FreezeDistanceMax);
        float offset = random.RandomFloat(-30f, 20f);

        eye.Origin.X.ShouldBe(500f - distance, 0.01f, "the killer's chest, less the distance PostDataUpdate drew");
        eye.Origin.Y.ShouldBe(0f, 0.01f);
        eye.Origin.Z.ShouldBe(offset, 0.01f, "the killer's EyePosition is his feet, plus the drawn height");
        view.LastObserved.ShouldNotBeNull().FreezeFrameStarted.ShouldBeTrue("1.5 s in, the 0.4 s travel is over");
    }

    /// <summary>
    /// Killed by a sentry, the freeze cam stands at its eyes' height and the drawn offset (`c_baseplayer.cpp:1689-1690`, B1361). With no eyes it
    /// stood under them, met the ground on the way there, and stopped right at the sentry.
    /// </summary>
    [Test]
    public void Eye_ARecorderKilledByASentry_StandsAtItsEyesHeight()
    {
        const int Sentry = 60;
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, target: Sentry),
            SecondsPerTick = 0.015f,
            EntityOf = (entity, _) => entity == Sentry ? (new Vector3(500f, 0f, 0f), (0f, 0f, 0f), ObserverSubjectKind.Building, 1f, 40f) : null,
        };

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        UniformRandomStream random = new();
        float distance = random.RandomFloat(ObserverCamera.FreezeDistanceMin, ObserverCamera.FreezeDistanceMax);

        (eye.Origin.X, eye.Origin.Z).ShouldBe((500f - distance, 40f + random.RandomFloat(-30f, 20f)));
    }

    /// <summary>
    /// One who has not joined a team: `OBS_MODE_FIXED` on the map's own camera is `CalcRoamingView`, that entity's `EyePosition()` and
    /// `EyeAngles()` (`c_baseplayer.cpp:1612-1625`, B1096), not his own recorded eyes. The control: with no such entity, his own.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Eye_ARecorderFixedOnAMapsCamera_SeesFromIt(bool known)
    {
        const int Camera = 60;
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.Fixed, target: Camera),
            SecondsPerTick = 0.015f,
            EntityOf = (entity, _) => known && entity == Camera ? (new Vector3(100f, 200f, 300f), (20f, 45f, 0f), ObserverSubjectKind.Other, 1f, 0f) : null,
        };

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        (eye.Origin == (100f, 200f, 300f)).ShouldBe(known);
        (eye.Angles == (20f, 45f, 0f)).ShouldBe(known);
    }

    [Test]
    public void Eye_ARecorderTenTicksIntoHisFreezeCam_IsAThirdOfTheWayFromTheLastView()
    {
        // In freeze cam from tick 90: at tick 100 the travel is 0.15 of its 0.4 s, which SimpleSpline makes 0.3164.
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, freezeFrom: 90),
            SecondsPerTick = 0.015f,
        };

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        UniformRandomStream random = new();
        float distance = random.RandomFloat(ObserverCamera.FreezeDistanceMin, ObserverCamera.FreezeDistanceMax);
        float blend = 0.375f * 0.375f * (3f - (2f * 0.375f));

        eye.Origin.X.ShouldBe((500f - distance) * blend, 0.01f, "from the camera's first view, at the origin");
        view.LastObserved.ShouldNotBeNull().FreezeFrameStarted.ShouldBeFalse();
    }

    [Test]
    public void Eye_ARecorderInTheDeathCamASecondAfterHisDeathOnTheServersClock_FacesHisKiller()
    {
        // Demo tick 100 is server tick 1067, just past a second after the server stamped his death at 15 s, so the swing is
        // done; the killer stands 500 along +Y and his own eyes look along +X. On the demo's own clock (1.5 s) the swing
        // would not have begun.
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.DeathCam, killerAt: (0f, 500f, 0f), deathTime: 1000 * 0.015f, curTime: 1067 * 0.015d),
            SecondsPerTick = 0.015f,
        };

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        eye.Angles.Yaw.ShouldBe(90f, 0.01f);
    }

    [Test]
    public void Eye_ARecorderNotObserving_IsTheRecordedViewpointAtHisEyeHeight()
    {
        SpectatorView view = View(ObserverModes.None);

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        (eye.Origin.X, eye.Origin.Y, eye.Origin.Z).ShouldBe((0f, 0f, PlayerEye.Standing(3)));
        view.LastObserved.ShouldBeNull();
    }

    /// <summary>
    /// Where the host knows his eyes the view is them (`CalcPlayerView`, B1106), under the taunt camera's offset, and it is the view kept; an
    /// observer's is his observer view, his punch on it.
    /// </summary>
    [Test]
    public void Eye_ARecorderWhoseEyesTheHostKnows_IsThem()
    {
        EyeView own = new(new Vector3(1f, 2f, 63f), (-3f, 20f, 2f));
        SpectatorView view = new(new RecordingLogger()) { Eyes = new Demo(ObserverModes.None, own: own), SecondsPerTick = 0.015f };

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        (eye.Origin, eye.Angles).ShouldBe(((1f, 2f, 63f), (-3f, 20f, 2f)));
        (view.Observer.LastOrigin, view.Observer.LastAngles).ShouldBe((own.Origin, own.Angles));

        SpectatorView observing = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.InEye, own: own, punch: new Vector3(-4f, 0f, 0f)), SecondsPerTick = 0.015f,
        };
        SpectatorView unpunched = View(ObserverModes.InEye);
        float kicked = observing.Eye(tick: 100, aspect: 1f).ShouldNotBeNull().Angles.Pitch - unpunched.Eye(tick: 100, aspect: 1f).ShouldNotBeNull().Angles.Pitch;
        kicked.ShouldBe(-4f, 0.001f);
    }

    private static SpectatorView View(int observerMode) =>
        new(new RecordingLogger())
        {
            Eyes = new Demo(observerMode),
            SecondsPerTick = 0.015f,
        };

    [Test]
    public void Eye_AnotherDemoOpenedAtTheSameTick_IsThatDemosView()
    {
        // The frame cache is keyed on the tick alone, so a demo opened at the tick the last one stopped on must not
        // be handed the last one's camera (B745 review).
        SpectatorView view = View(ObserverModes.FreezeCam);
        view.Eye(tick: 100, aspect: 16f / 9f);

        view.Eyes = new Demo(ObserverModes.None, viewX: 300f);

        view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull().Origin.X.ShouldBe(300f);
    }

    [Test]
    public void Eye_AFreezeCamLeftStraightForPlay_EndsTheFreezeFrame()
    {
        // Freeze cam until tick 110, then playing: `PostDataUpdate` calls `FreezeFrame( 0 )` whatever mode it leaves for.
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, playFrom: 110),
            SecondsPerTick = 0.015f,
        };

        view.Eye(tick: 100, aspect: 16f / 9f);
        view.Eye(tick: 110, aspect: 16f / 9f);

        view.LastObserved.ShouldNotBeNull().FreezeFrameEnded.ShouldBeTrue();
    }

    [Test]
    public void Eye_ARecorderRoamingOnHimself_IsHisRecordedEye()
    {
        // His own m_hObserverTarget is the engine's `this`: the recorded origin and his own view offset, not his entity.
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.Roaming, target: Recorder, viewX: 40f),
            SecondsPerTick = 0.015f,
        };

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        (eye.Origin.X, eye.Origin.Z).ShouldBe((40f, PlayerEye.Standing(3)));
    }

    /// <summary>
    /// `CalcChaseCamView` with no target copies the player's own `EyeAngles()` (`c_baseplayer.cpp:1487`), which a move
    /// parent turns (`baseplayer_shared.cpp:312-321`, B936): the eyes the source answers, not the recorded `pl.v_angle`.
    /// </summary>
    [Test]
    public void Eye_AChaseWithNoTarget_TakesTheRecordersEyesInTheWorld()
    {
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.Chase, target: 99, eyesTurn: 40f),
            SecondsPerTick = 0.015f,
        };

        FreeCamera eye = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull();

        eye.Angles.Yaw.ShouldBe(40f);
    }

    [Test]
    public void Eye_InEyeOnAMovingTargetBetweenTicks_FollowsHimAsDrawn()
    {
        // The drawn sample puts him 50 units on at half a tick; the whole tick's would leave him at 500 (B747).
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.InEye, moving: true),
            SecondsPerTick = 0.015f,
        };

        view.Eye(tick: 100.5, aspect: 16f / 9f).ShouldNotBeNull().Origin.X.ShouldBe(550f, 0.01f);
    }

    /// <summary>
    /// **The chase distance eases by `gpGlobals->frametime`** (`CalcDeathCamView`, c_tf_player.cpp:7177; B880 review 14,
    /// item 1), which a server pause holds: from tick 100 to 110 the camera backs off 48 units a second for ten ticks (7.2),
    /// but across a pause read at 102 and lifted at 107 the client's clock has run five (3.6).
    /// </summary>
    [TestCase(false, 48f * 10 * 0.015f, TestName = "Eye_TheDeathCamTenTicksOn_BacksOffTenTicksOfGrowth")]
    [TestCase(true, 48f * 5 * 0.015f, TestName = "Eye_TheDeathCamTenTicksOnAcrossAServerPause_BacksOffTheClientsFive")]
    public void Eye_TheDeathCamAroundAServerPause_EasesOnTheClientsFrameTime(bool paused, float expected)
    {
        ClientClock clock = PausedClock.From(102, 107);
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.DeathCam),
            SecondsPerTick = 0.015f,
            ClientTickAt = paused ? clock.ClientTickAt : null,
        };

        // Along the camera's own axis, which pitches down to the killer's eyes: the distance between the two eyes.
        (float X, float Y, float Z) before = view.Eye(tick: 100, aspect: 16f / 9f).ShouldNotBeNull().Origin;
        (float X, float Y, float Z) after = view.Eye(tick: 110, aspect: 16f / 9f).ShouldNotBeNull().Origin;

        Vector3.Distance(new(before.X, before.Y, before.Z), new(after.X, after.Y, after.Z)).ShouldBe(expected, 1e-4f);
    }

    [Test]
    public void Eye_InEyeOnAMovingTargetWhilePaused_IsWhereHeIsHeld()
    {
        // Paused, the moment draws him at his last update, undelayed (B399); the camera must sit in that body (B747 review).
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.InEye, moving: true),
            SecondsPerTick = 0.015f,
            Interpolating = static () => false,
        };

        view.Eye(tick: 100.5, aspect: 16f / 9f).ShouldNotBeNull().Origin.X.ShouldBe(500f, 0.01f);
    }

    [Test]
    public void After_TheFreezeCamsTravelEnding_TakesTheFrameThenHoldsItForFourSeconds()
    {
        // In freeze cam since tick 90 (server time 1.35 s): the travel ends 0.4 s later, past tick 116.
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, freezeFrom: 90),
            SecondsPerTick = 0.015f,
        };
        FreezeFrame freeze = new();

        view.Eye(tick: 110, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Normal, "still travelling");

        view.Eye(tick: 117, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Take, "the frame FreezeFrame was called on is drawn and copied");

        view.Eye(tick: 118, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Hold);

        view.Eye(tick: 117 + 266, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Hold, "3.99 s on");

        view.Eye(tick: 117 + 267, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Normal, "4 s on, the hold is over");
    }

    [Test]
    public void After_APausedFrameDrawnAgain_DoesNotLengthenTheHold()
    {
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, freezeFrom: 90),
            SecondsPerTick = 0.015f,
        };
        FreezeFrame freeze = new();

        view.Eye(tick: 117, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Take);

        for (int redraw = 0; redraw < 10; redraw++)
        {
            view.Eye(tick: 117, aspect: 1f);
            freeze.After(view);
        }

        view.Eye(tick: 117 + 267, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Normal, "ten redraws of one moment called FreezeFrame once");
    }

    [Test]
    public void After_ARewindIntoTheFreezeCam_EndsTheHoldAndTakesAgain()
    {
        // TF2 reaches an earlier tick by reloading the demo: a new local player, a cleared freeze frame.
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, freezeFrom: 90),
            SecondsPerTick = 0.015f,
        };
        FreezeFrame freeze = new();

        view.Eye(tick: 117, aspect: 1f);
        freeze.After(view);
        view.Eye(tick: 250, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Hold);

        // Two seconds back: a seek, which TF2 makes by reloading.
        view.Eye(tick: 120, aspect: 1f);

        freeze.After(view).ShouldBe(FreezeFrameDraw.Take, "landed past the travel, the reloaded freeze cam freezes again");
    }

    [Test]
    public void After_AFreezeStartedThenLeftBeforeTheNextFrame_HoldsNothing()
    {
        // Two views between frames: one reaches the end of the travel, the next has him playing again. The engine's last
        // call is `FreezeFrame( 0 )` (B738 review).
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, freezeFrom: 90, playFrom: 125),
            SecondsPerTick = 0.015f,
        };
        FreezeFrame freeze = new();

        view.Eye(tick: 117, aspect: 1f);
        view.Eye(tick: 130, aspect: 1f);

        freeze.After(view).ShouldBe(FreezeFrameDraw.Normal);
    }

    [Test]
    public void After_PlayingBackwardsThroughAHold_KeepsHolding()
    {
        // Reverse play, above Valve, steps back a frame at a time: a step back is not TF2's reload (B738 review).
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, freezeFrom: 90),
            SecondsPerTick = 0.015f,
        };
        FreezeFrame freeze = new();

        view.Eye(tick: 117, aspect: 1f);
        freeze.After(view);
        view.Eye(tick: 150, aspect: 1f);
        freeze.After(view);

        view.Eye(tick: 149, aspect: 1f);

        freeze.After(view).ShouldBe(FreezeFrameDraw.Hold);
    }

    [Test]
    public void After_AHoldPastTicksWithNoRecordedViewpoint_StillRunsOut()
    {
        // The recording's viewpoints stop at tick 200; the clock must still reach the end of the hold (B738 review).
        SpectatorView view = new(new RecordingLogger())
        {
            Eyes = new Demo(ObserverModes.FreezeCam, freezeFrom: 90, noViewFrom: 200),
            SecondsPerTick = 0.015f,
        };
        FreezeFrame freeze = new();

        view.Eye(tick: 117, aspect: 1f);
        freeze.After(view).ShouldBe(FreezeFrameDraw.Take);

        view.Eye(tick: 117 + 267, aspect: 1f);

        freeze.After(view).ShouldBe(FreezeFrameDraw.Normal);
    }

    /// <summary>The recorder and his killer, the same at every tick unless told otherwise.</summary>
    private sealed class Demo(
        int observerMode,
        (float X, float Y, float Z)? killerAt = null,
        float deathTime = 0f,
        int freezeFrom = 0,
        int playFrom = int.MaxValue,
        int target = Killer,
        float viewX = 0f,
        bool moving = false,
        int noViewFrom = int.MaxValue,
        float eyesTurn = 0f,
        double? curTime = null,
        EyeView? own = null,
        Vector3 punch = default) : IEyeSource
    {
        /// <inheritdoc/>
        public EyeView? RecorderEyes => own;

        /// <inheritdoc/>
        public Vector3 RecorderPunch => punch;

        /// <inheritdoc/>
        public double? CurTime => curTime;

        /// <inheritdoc/>
        public double? FreezeFrameStart => freezeFrom * 0.015d;

        private readonly (float X, float Y, float Z) _killer = killerAt ?? (500f, 0f, 0f);

        /// <remarks>A move parent turned by <c>eyesTurn</c>.</remarks>
        public (float Pitch, float Yaw, float Roll) RecorderEyeAngles(
            double tick, (float Pitch, float Yaw, float Roll) viewAngles, bool interpolating = true) =>
            (viewAngles.Pitch, viewAngles.Yaw + eyesTurn, viewAngles.Roll);

        public bool HasRecordedView => true;

        public int? RecorderEntityIndex => Recorder;

        public RecordedView? RecordedViewAt(int tick) =>
            tick >= noViewFrom ? null : new RecordedView { ViewOrigin = (viewX, 0f, 0f) };

        public IReadOnlyList<ScenePlayer> PlayersAt(int tick) => At(tick, 0f);

        /// <remarks>Paused, he stands where the tick put him: the held sample.</remarks>
        public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true)
        {
            into.Clear();

            foreach (ScenePlayer player in At((int)System.Math.Floor(tick), moving && interpolating ? (float)(tick % 1d) * 100f : 0f))
            {
                into.Add(player);
            }
        }

        private List<ScenePlayer> At(int tick, float killerAhead)
        {
            int mode = tick >= freezeFrom ? observerMode : ObserverModes.DeathCam;

            if (tick >= playFrom)
            {
                mode = ObserverModes.None;
            }

            return
            [
                new(Recorder, viewX, 0f, 0f, SceneTeams.Red, 0, 3, LifeState: mode == ObserverModes.None ? null : 2)
                {
                    ObserverMode = mode,
                    ObserverTarget = target,
                    DeathTime = deathTime,
                },
                new(Killer, _killer.X + killerAhead, _killer.Y, _killer.Z, SceneTeams.Red, 125, 2),
            ];
        }
    }
}
