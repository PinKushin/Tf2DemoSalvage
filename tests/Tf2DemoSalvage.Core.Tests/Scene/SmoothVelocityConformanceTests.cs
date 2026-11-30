using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 part 2: a player who is not the local one is animated from `EstimateAbsVelocity`, the origin history's smoothed
/// derivative at the frame's target, in playback and on each skip frame of a seek — not a 0.1 s difference of positions.
/// </summary>
/// <remarks>
/// Engine read (SDK): `C_BaseEntity::EstimateAbsVelocity` (`c_baseentity.cpp:5852-5864`) asks
/// `m_iv_vecOrigin.GetDerivative_SmoothVelocity( &amp;vel, gpGlobals->curtime )` with extrapolation on
/// (`interpolatedvar.h:1080-1147`): a spline pair lerps the two segments' velocities by the fraction
/// (`_Derivative_Hermite_SmoothVelocity`, `:1490-1507`); a target past every entry extrapolates the last segment, ramped to
/// zero over the second `cl_extrapolate_amount` (0.25 s, `:1124-1141`), because the anim update runs outside
/// `InterpolateServerEntities`' context and the last time stamp it compares is the static's 0 (`interpolatedvar.cpp:24`,
/// `c_baseentity.cpp:3256`, `cdll_client_int.cpp:2156`, `:2189`); anything else is the pair's linear derivative
/// (`:1510-1531`). `ComputePoseParam_AimYaw` tests its length against 1 (`multiplayer_animstate.cpp:1709`).
/// </remarks>
public sealed class SmoothVelocityConformanceTests
{
    private const float Interval = 0.015f;

    /// <summary>X is the square of the ticks since 100: the segment before entry n moves 2n − 1 a tick, the one after 2n + 1.</summary>
    [Test]
    public void SmoothVelocityAt_AnAcceleratingRunnerHalfwayBetweenEntries_IsTheLerpOfTheTwoSegments()
    {
        DemoTimeline timeline = Runner(Enumerable.Range(100, 101).Select(tick => (tick, (float)((tick - 100) * (tick - 100)), 0f)));
        (ScenePropTrack track, double target) = TrackAndTarget(timeline, 150.5d);
        (target - Math.Floor(target)).ShouldBe(0.5d, "the instrument: a target halfway between two entries");
        double n = Math.Floor(target) - 100d;

        // Lerp( 0.5, 2n − 1, 2n + 1 ) = 2n a tick. The 0.1 s difference would centre 3.3 ticks earlier.
        Velocity(track, 150.5d).X.ShouldBe((float)(2d * n / Interval), 0.5f);
        Velocity(track, 150.5d).Y.ShouldBe(0f);
    }

    /// <summary>The first two entries have no third: the pair's own slope, 4.5 a tick.</summary>
    [Test]
    public void SmoothVelocityAt_BetweenTheFirstTwoEntries_IsTheirLinearDerivative()
    {
        DemoTimeline timeline = Runner(Enumerable.Range(100, 101).Select(tick => (tick, (tick - 100) * 4.5f, 0f)));
        double tick = 100.5d + (150.5d - TrackAndTarget(timeline, 150.5d).Target);
        TrackAndTarget(timeline, tick).Target.ShouldBe(100.5d, 1e-9d, "the instrument: a target inside the first segment");

        Velocity(timeline.TrackFor(1, tick).ShouldNotBeNull(), tick).X.ShouldBe(300f, 0.01f);
    }

    /// <summary>
    /// Packets at 4.5 a tick end at 200, the next at 300: past 200 the target extrapolates 300 units a second, ramped from
    /// 0.25 s past the last entry to 0 at 0.5 s.
    /// </summary>
    [TestCase(5d, 300f)]
    [TestCase(25d, 150f)]
    [TestCase(40d, 0f)]
    public void SmoothVelocityAt_PastTheLastEntry_ExtrapolatesTheLastSegmentRampedToZero(double ticksPast, float expected)
    {
        DemoTimeline timeline = Runner(
            [.. Enumerable.Range(100, 101).Select(tick => (tick, (tick - 100) * 4.5f, 0f)), (300, 450f, 0f)]);
        double lead = 250d - TrackAndTarget(timeline, 250d).Target;
        double tick = 200d + ticksPast + lead;
        TrackAndTarget(timeline, tick).Target.ShouldBe(200d + ticksPast, 1e-9d, "the instrument: the target past the last entry");

        Velocity(timeline.TrackFor(1, tick).ShouldNotBeNull(), tick).X.ShouldBe(expected, 0.01f);
    }

    /// <summary>
    /// **Playback**: a runner looks round to 90 at 195 while running (his feet follow his eyes), stops at 200 and looks on to
    /// 150 at 202 (standing, the goal steps 45). Each frame's feet are a hand-driven <see cref="FeetYaw"/> handed the drawn
    /// eyes and the smoothed velocity's length. The control: handed the 0.1 s difference instead, the feet end elsewhere
    /// (the difference still says moving for 6.7 ticks after the stop).
    /// </summary>
    [Test]
    public void PlayersAt_ARunnerWhoStopsAndLooksRound_TurnsTheFeetBySmoothedVelocity()
    {
        DemoTimeline timeline = Runner(Enumerable.Range(100, 161).Select(tick =>
            (tick, Stopping(tick, 200), LooksRound(tick))));
        PlayerFeet feet = new();
        FeetYaw expected = FeetYaw.Planted(Drawn(timeline, 190d, feet).Yaw);
        FeetYaw differenced = expected;
        ScenePropTrack track = timeline.TrackFor(1, 190d).ShouldNotBeNull();

        for (int tick = 191; tick <= 215; tick++)
        {
            ScenePlayer drawn = Drawn(timeline, tick, feet);
            float eyes = drawn.EyeYaw.ShouldNotBeNull();
            expected.Advance(eyes, Length(Velocity(track, tick)), Interval);
            differenced.Advance(eyes, Differenced(track, tick), Interval);

            drawn.Yaw.ShouldBe(expected.Current, 0.001f, $"tick {tick}");
        }

        MathF.Abs(differenced.Current - expected.Current).ShouldBeGreaterThan(1f, "the control: the difference turns other feet");
    }

    /// <summary>
    /// **A seek**: grid frames 196 and 295 before a reload at 350. The runner stops at 280 and looks round to 90 at 250, so
    /// at 295 (its target 8.5 ticks back) the smoothed velocity is under 1 (he stands: the goal steps 45) where the 0.1 s difference still says moving (the
    /// goal is his eyes).
    /// </summary>
    /// <remarks>The second case never stops: running at 295 by both measures, so a skip frame handed no speed stands him.</remarks>
    [TestCase(280, false)]
    [TestCase(400, true)]
    public void PlayersAt_AReloadOverARunner_HandsEachSkipFrameTheSmoothedVelocity(int stop, bool running)
    {
        DemoTimeline timeline = Runner(Enumerable.Range(100, 301).Select(tick =>
            (tick, Stopping(tick, stop), tick >= 250 ? 90f : 0f)));
        ScenePropTrack track = timeline.TrackFor(1, 350d).ShouldNotBeNull();
        Length(Velocity(track, 196d)).ShouldBeGreaterThan(1f, "the instrument: running at the first grid frame");
        (Length(Velocity(track, 295d)) > 1f).ShouldBe(running, "the instrument: the smoothed velocity at the second");
        Differenced(track, 295d).ShouldBeGreaterThan(1f, "the instrument: running by the difference at the second");

        PlayerFeet feet = new();
        feet.NoteFrame(reload: true, skipping: true, realSeconds: 0.004f);
        ScenePlayer landed = Drawn(timeline, 350d, feet);

        FeetYaw expected = default;
        expected.Advance(timeline.PlayerAt(196d, 1).ShouldNotBeNull().EyeYaw.ShouldNotBeNull(), Length(Velocity(track, 196d)), 0.004f);
        expected.Advance(timeline.PlayerAt(295d, 1).ShouldNotBeNull().EyeYaw.ShouldNotBeNull(), Length(Velocity(track, 295d)), 0.004f);
        expected.Advance(landed.EyeYaw.ShouldNotBeNull(), Length(Velocity(track, 350d)), 0.004f);

        landed.Yaw.ShouldBe(expected.Current, 0.001f);
    }

    /// <summary>
    /// **The activity and the movement blend read the same velocity as the feet** (`GetOuterAbsVelocity`,
    /// `multiplayer_animstate.cpp:1837-1843`): `HandleMoving` and `HandleDucking` test `GetOuterXYSpeed()` (`:1859`;
    /// `tf_playeranimstate.cpp:1299`, `:1351`) and `ComputePoseParam_MoveYaw` takes `m_flEstimateYaw` from its direction
    /// and `CalcMovementSpeed`'s `Length2D` (`:1575-1638`, `:1650-1684`, `:1048-1062`). A runner along X with his eyes at 90
    /// stops at 280: each frame's speed is the smoothed velocity's XY length and his `move_x`, `move_y` are (0, 1) while it
    /// is over 0.5, else zero — in playback, in the seek scan's side-effect-free read, and on a reload's and a forward
    /// skip's frames. The control: some frame after the stop is still running by the 0.1 s difference.
    /// </summary>
    [Test]
    public void PlayersAt_ARunnerWhoStops_ReadsSpeedAndMoveFromTheSmoothedVelocity()
    {
        DemoTimeline timeline = Runner(Enumerable.Range(100, 301).Select(tick => (tick, Stopping(tick, 280), 90f)));
        ScenePropTrack track = timeline.TrackFor(1, 300d).ShouldNotBeNull();
        bool parted = false;

        for (int tick = 250; tick <= 300; tick++)
        {
            (float X, float Y, float Z) velocity = Velocity(track, tick);
            float speed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y));
            bool moving = speed > 0.5f;
            parted |= !moving && Differenced(track, tick) > 0.5f;

            PlayerFeet reload = new();
            reload.NoteFrame(reload: true, skipping: true, realSeconds: 0.004f);
            PlayerFeet skipped = new();
            Drawn(timeline, 100d, skipped);
            skipped.NoteFrame(reload: false, skipping: true, realSeconds: 0.004f);

            foreach ((string path, ScenePlayer drawn) in (ReadOnlySpan<(string, ScenePlayer)>)[
                ("playback", Drawn(timeline, tick, new PlayerFeet())),
                ("the seek scan", timeline.PlayerAt(tick, 1).ShouldNotBeNull()),
                ("a reload", Drawn(timeline, tick, reload)),
                ("a forward skip", Drawn(timeline, tick, skipped))])
            {
                drawn.Speed.ShouldBe(speed, 0.01f, $"{path} at {tick}");
                // Eyes drawn at 90 within the angle encoding's step, so `move_x` within a thousandth of 0.
                drawn.MoveX.ShouldBe(0f, 0.001f, $"{path} at {tick}");
                drawn.MoveY.ShouldBe(moving ? 1f : 0f, 0.001f, $"{path} at {tick}");
            }
        }

        parted.ShouldBeTrue("the control: after the stop the 0.1 s difference still says moving where the velocity does not");
    }

    /// <summary>
    /// **A player rising straight up: the activity and the movement blend read the XY length, the feet the 3D length**
    /// (B876 review 5, B6): `GetOuterXYSpeed` and `CalcMovementSpeed` take `Length2D` (`multiplayer_animstate.cpp:1053`,
    /// `:1863`), `ComputePoseParam_AimYaw` tests `Length() &gt; 1` (`:1709`). Z rises 4.5 a tick to 200 and creeps after,
    /// eyes look round to 90 at 195 and to 150 at 202: every frame's speed and `move_y` are 0, and his feet follow his
    /// eyes while he rises. The control: the feet handed the XY length stand him and end elsewhere.
    /// </summary>
    [Test]
    public void PlayersAt_APlayerRisingStraightUp_ReadsTheXYSpeedAndTurnsTheFeetByTheWholeVelocity()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfARiseOverTicks(
            Interval, [.. Enumerable.Range(100, 161).Select(tick => (tick, Stopping(tick, 200), LooksRound(tick)))]));
        PlayerFeet feet = new();
        FeetYaw expected = FeetYaw.Planted(Drawn(timeline, 190d, feet).Yaw);
        FeetYaw flat = expected;
        ScenePropTrack track = timeline.TrackFor(1, 190d).ShouldNotBeNull();
        Velocity(track, 196d).Z.ShouldBeGreaterThan(1f, "the instrument: rising at 196");

        for (int tick = 191; tick <= 215; tick++)
        {
            ScenePlayer drawn = Drawn(timeline, tick, feet);
            (float X, float Y, float Z) velocity = Velocity(track, tick);
            float eyes = drawn.EyeYaw.ShouldNotBeNull();
            expected.Advance(eyes, Length(velocity), Interval);
            flat.Advance(eyes, MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y)), Interval);

            drawn.Speed.ShouldBe(0f, 0.01f, $"tick {tick}");
            drawn.MoveY.ShouldBe(0f, 0.001f, $"tick {tick}");
            drawn.Yaw.ShouldBe(expected.Current, 0.001f, $"tick {tick}");
        }

        MathF.Abs(flat.Current - expected.Current).ShouldBeGreaterThan(1f, "the control: the XY length turns other feet");
    }

    private static DemoTimeline Runner(IEnumerable<(int Tick, float X, float EyeYaw)> snapshots) =>
        DemoTimeline.Build(SyntheticPlayer.DemoOfEyesOverTicks(
            Interval, [.. snapshots.Select(snapshot => (snapshot.Tick, snapshot.X, snapshot.EyeYaw, 0f))]));

    /// <summary>
    /// 4.5 a tick from 100 to <paramref name="stop"/>, then a creep of 0.001 a tick (0.07 units a second, standing): an
    /// update that changes the origin, as a standing player's moving simulation time gives the engine an entry each tick.
    /// Without one the history ends at the stop and the target past it extrapolates the run for half a second.
    /// </summary>
    private static float Stopping(int tick, int stop) =>
        ((Math.Min(tick, stop) - 100) * 4.5f) + (Math.Max(0, tick - stop) * 0.001f);

    /// <summary>Eyes at 0, at 90 from 195, at 150 from 202.</summary>
    private static float LooksRound(int tick)
    {
        if (tick >= 202)
        {
            return 150f;
        }

        return tick >= 195 ? 90f : 0f;
    }

    private static InterpolationSchedule Schedule(ScenePropTrack track, double tick) =>
        track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));

    private static (ScenePropTrack Track, double Target) TrackAndTarget(DemoTimeline timeline, double tick)
    {
        ScenePropTrack track = timeline.TrackFor(1, tick).ShouldNotBeNull();

        return (track, track.OriginSampleAt(tick).Target);
    }

    private static (float X, float Y, float Z) Velocity(ScenePropTrack track, double tick) =>
        track.SmoothVelocityAt(tick, Schedule(track, tick));

    private static float Length((float X, float Y, float Z) v) => MathF.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));

    /// <summary>The 0.1 s difference the viewer used before, for the controls.</summary>
    private static float Differenced(ScenePropTrack track, double tick)
    {
        ScenePose now = track.At(tick, Schedule(track, tick)).ShouldNotBeNull();
        double before = tick - (0.1d / (double)0.015f);
        ScenePose was = track.At(before, Schedule(track, before)).ShouldNotBeNull();

        return MathF.Sqrt(((now.X - was.X) * (now.X - was.X)) + ((now.Y - was.Y) * (now.Y - was.Y))) / 0.1f;
    }

    private static ScenePlayer Drawn(DemoTimeline timeline, double moment, PlayerFeet feet)
    {
        List<ScenePlayer> players = [];
        timeline.PlayersAt(moment, players, interpolating: true, viewpoint: null, playerFeet: feet);

        return players.ShouldHaveSingleItem();
    }
}
