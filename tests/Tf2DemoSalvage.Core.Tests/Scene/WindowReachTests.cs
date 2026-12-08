using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// How far back a checkpoint keeps what its readers look back over, computed from the settings that bound each reader
/// (D220) — never a fixed number of seconds.
/// </summary>
public sealed class WindowReachTests
{
    private const double Interval = 0.015d;

    /// <remarks>
    /// **At TF2's defaults**: tracks reach back the interpolation delay — `cl_interp` 0.1 s, (int)(0.5 + 0.1/0.015) + 1 = 8
    /// ticks; a player's speed and heading are the same history's derivative at the same target (B876 part 2), so they add
    /// nothing. The output lists reach the longest HUD feed, `hud_saytext_time` 12 s = 800 ticks.
    /// </remarks>
    [Test]
    public void For_TheDefaults_IsTheInterpDelayAndTheChatFeed()
    {
        WindowReach reach = WindowReach.For(new WindowSettings(), new ServerConVars(), Interval);

        (reach.TrackTicks, reach.OutputTicks).ShouldBe((8, 800));
    }

    /// <remarks>
    /// **Each setting moves its own reader's reach**: `cl_interp` 0.5 s is (int)(0.5 + 33.3) + 1 = 34 ticks of delay; a kill feed of 20 s lasts 40 s for the local player (`GetExpiryTime` doubles it,
    /// hud_basedeathnotice.cpp:929), outlasting the chat's 12: 2,667 output ticks (2,666.7 rounded up).
    /// </remarks>
    [Test]
    public void For_LongerInterpAndKillFeed_ReachesFurther()
    {
        WindowSettings settings = new(new ClientInterp(Interp: 0.5f), DeathNoticeSeconds: 20d);

        WindowReach reach = WindowReach.For(settings, new ServerConVars(), Interval);

        (reach.TrackTicks, reach.OutputTicks).ShouldBe((34, 2667));
    }

    /// <remarks>
    /// **A settings change re-windows only when it reaches further**: a walk at the defaults covers the defaults and a
    /// shorter chat, and does not cover `cl_interp` 0.5.
    /// </remarks>
    [Test]
    public void Covers_ASettingThatReachesFurther_IsFalse()
    {
        byte[] demo = SyntheticPlayer.DemoOverTicks(0.015f, (10, 0f, 0f), (12, 4f, 0f), (14, 8f, 2f), (20, 30f, 4f));
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, new WindowSettings())!;

        checkpoints.Covers(new WindowSettings()).ShouldBeTrue();
        checkpoints.Covers(new WindowSettings(SayTextSeconds: 6d)).ShouldBeTrue();
        checkpoints.Covers(new WindowSettings(new ClientInterp(Interp: 0.5f))).ShouldBeFalse();
    }

    /// <summary>
    /// A player moving one unit a tick from 10 to 80, then `sv_client_min_interp_ratio` and `…max…` both 10 at tick 81: the
    /// default client's interpolation becomes 10 / 20 = 0.5 s at the END, where every checkpoint before it was trimmed for
    /// 0.1 s. The gap (41 track ticks against 15) is wider than the 8 history entries a trim keeps beyond its cut, so a
    /// window from a walk that did not walk again samples the player wrongly.
    /// </summary>
    private static byte[] LateInterpBound()
    {
        byte[] moving = SyntheticPlayer.DemoOverTicks(0.015f, [.. Enumerable.Range(10, 71).Select(tick => (tick, (float)tick, 0f))]);

        return SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            [
                .. DemoCommandReader.Read(moving.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop),
                SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol,
                    81,
                    new SetConVarMessage(
                    [
                        new KeyValuePair<string, string>("sv_client_min_interp_ratio", "10"),
                        new KeyValuePair<string, string>("sv_client_max_interp_ratio", "10"),
                    ])),
            ]);
    }

    /// <summary>
    /// The same moving player with the bounds raised to 10 at tick 40 and put back to Valve's (1, 5) at tick 60 (B849): the
    /// recording ENDS on the defaults, but between 40 and 60 the delay is 0.5 s.
    /// </summary>
    private static byte[] InterpBoundRaisedThenLowered()
    {
        byte[] moving = SyntheticPlayer.DemoOverTicks(0.015f, [.. Enumerable.Range(10, 71).Select(tick => (tick, (float)tick, 0f))]);

        static DemoCommand Bounds(int tick, string minimum, string maximum) => SyntheticDemo.Packet(
            SyntheticDemo.DefaultProtocol,
            tick,
            new SetConVarMessage(
            [
                new KeyValuePair<string, string>("sv_client_min_interp_ratio", minimum),
                new KeyValuePair<string, string>("sv_client_max_interp_ratio", maximum),
            ]));

        List<DemoCommand> commands = [.. DemoCommandReader.Read(moving.AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        int raise = commands.FindIndex(command => command.Tick >= 40);
        commands.Insert(raise, Bounds(40, "10", "10"));
        int lower = commands.FindIndex(command => command.Tick >= 60 && command.Type == DemoCommandType.Packet && command != commands[raise]);
        commands.Insert(lower, Bounds(60, "1", "5"));

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <remarks>
    /// **The delay is the server's bounds AT each tick, and the reach covers the widest** (B849): 0.1 s is
    /// (int)(0.5 + 0.1/0.015) + 1 = 8 ticks before 40 and after 60, and 0.5 s is (int)(0.5 + 0.5/0.015) + 1 = 34 between.
    /// The recording ends on the defaults, so a reach from the END bounds (8) would not walk again; the widest needs 34. A
    /// window inside the raised span answers as the whole build.
    /// </remarks>
    [Test]
    public void Walk_BoundsRaisedMidRecordingThenLowered_DelaysByTickAndReachesTheWidest()
    {
        byte[] demo = InterpBoundRaisedThenLowered();
        DemoTimeline whole = DemoTimeline.Build(demo);

        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, new WindowSettings())!;

        (whole.Interpolation.TicksAt(30), whole.Interpolation.TicksAt(50), whole.Interpolation.TicksAt(70)).ShouldBe((8, 34, 8));
        WindowReach.For(new WindowSettings(), whole.ServerConVars, Interval).TrackTicks.ShouldBe(8, "the control: the end bounds reach 8");
        checkpoints.Reach.TrackTicks.ShouldBe(34);

        // `Covers` asks the same widest reach (B848 review 2, Fable): a walk kept to 20 track ticks covers the end bounds'
        // 8 but not the raised span's 34.
        DemoTimeline.Checkpoints.Walk(demo, 2, lookbackTicks: 1000, trackLookbackTicks: 20)!.Covers(new WindowSettings()).ShouldBeFalse();

        foreach (int tick in new[] { 45, 55, 65 })
        {
            TimelineFingerprint.OfAnswer(TimelineAnswers.At(checkpoints.Window(tick, tick + 1), tick)).Hash
                .ShouldBe(TimelineFingerprint.OfAnswer(TimelineAnswers.At(whole, tick)).Hash, $"at {tick}");
        }
    }

    /// <remarks>
    /// **The END bounds are read before the walk** (B920, walk once): (int)(0.5 + 0.5/0.015) + 1 = 34 track ticks are
    /// needed, past the 8 the first checkpoint's bounds give; the clock pass reads the late bound, so the one walk keeps
    /// 34, and a window must answer as the whole build — the moving player is what makes a short reach visible to that
    /// comparison. Before walk-once this demo was walked twice.
    /// </remarks>
    [Test]
    public void Walk_EndBoundsReachingFurther_WalksOnceAtTheirReach()
    {
        byte[] demo = LateInterpBound();
        DemoTimeline whole = DemoTimeline.Build(demo);

        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, new WindowSettings())!;

        WindowReach.For(new WindowSettings(), whole.ServerConVars, Interval).TrackTicks.ShouldBe(34, "the control: the end bound reaches further");
        checkpoints.Passes.ConvertAll(pass => pass.Pass).ShouldBe(["clock", "walk"]);

        foreach (int tick in new[] { 50, 65, 79 })
        {
            TimelineFingerprint.OfAnswer(TimelineAnswers.At(checkpoints.Window(tick, tick + 1), tick)).Hash
                .ShouldBe(TimelineFingerprint.OfAnswer(TimelineAnswers.At(whole, tick)).Hash, $"at {tick}");
        }

        checkpoints.Reach.TrackTicks.ShouldBe(34);
    }

    /// <remarks>
    /// **What a second walk creates is counted once**: the same as one walk at the reach it settled on. A clock pass never
    /// leaves the reach short, so the walk is handed a short one (8 track ticks, the first checkpoint's bounds) to reach
    /// the second walk, the fallback for end facts that need further.
    /// </remarks>
    [Test]
    public void Walk_FromAShortReach_WalksAgainAndCountsWhatItCreatedOnce()
    {
        byte[] demo = LateInterpBound();
        Dictionary<Type, (long Objects, long Elements)> twice = [];
        Dictionary<Type, (long Objects, long Elements)> once = [];

        DemoTimeline.Checkpoints again = DemoTimeline.Checkpoints.Walk(
            demo, 2, new WindowSettings(), new WindowReach(8, 8), TimeSpan.Zero, twice).ShouldNotBeNull();
        DemoTimeline.Checkpoints.Walk(demo, 2, lookbackTicks: 800, trackLookbackTicks: 34, created: once);

        again.Passes.ConvertAll(pass => pass.Pass).ShouldBe(["clock", "walk", "walk"], "the control: it walked again");
        again.Reach.TrackTicks.ShouldBe(34);
        twice.ShouldNotBeEmpty("the control: something is created");
        twice.OrderBy(entry => entry.Key.FullName).ShouldBe(once.OrderBy(entry => entry.Key.FullName));
    }

    /// <remarks>
    /// **A window's FirstTick is its cut; the demo's start is a carried fact** — step 4's seek bar needs the real one.
    /// </remarks>
    [Test]
    public void FirstTick_OfAWindowLateInADemo_IsTheCutAndTheCheckpointsKeepTheStart()
    {
        byte[] demo = SyntheticPlayer.DemoOverTicks(0.015f, [.. Enumerable.Range(0, 30).Select(step => (10 + (step * 2), step * 3f, 0f))]);
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, lookbackTicks: 4)!;

        checkpoints.Window(whole.LastTick - 2, whole.LastTick).FirstTick.ShouldBeGreaterThan(whole.FirstTick, "the control: the window is cut");
        checkpoints.FirstTick.ShouldBe(whole.FirstTick);
    }
}
