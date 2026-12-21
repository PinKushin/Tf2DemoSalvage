using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `GetClientInterpAmount()` by tick (B849): `cdll_bounded_cvars.cpp:127` computes it when asked, clamping the watcher's
/// `cl_interp_ratio` by the server's `sv_client_min_interp_ratio` and `_max_` as they stand, so a server that raises the
/// minimum mid-recording delays every entity further from that tick on.
/// </summary>
public sealed class InterpolationScheduleTests
{
    private const double Interval = 0.015d;

    /// <summary>The owner's config: one update behind, 0 / 1 / 66.</summary>
    private static readonly ClientInterp Owner = new(0f, 1f, 66f);

    private static ServerConVars Set(params (string Name, string Value)[] values)
    {
        ServerConVars server = new();
        server.Apply(new SetConVarMessage([.. values.Select(static value => new KeyValuePair<string, string>(value.Name, value.Value))]));
        return server.Snapshot();
    }

    /// <summary>
    /// A server that raises `sv_client_min_interp_ratio` to 4 at tick 100: before it the owner's ratio of 1 holds (1/66 s,
    /// 1 + 1 = 2 ticks), after it the ratio is clamped up to 4 (4/66 s, 4 + 1 = 5 ticks).
    /// </summary>
    [Test]
    public void TicksAt_BeforeAndAfterTheServerRaisedTheMinimumRatio_FollowsEachTick()
    {
        InterpolationSchedule schedule = InterpolationSchedule.From(
            Owner, new ServerConVars(), [(100, Set(("sv_client_min_interp_ratio", "4")))], Interval);

        (schedule.TicksAt(99.5), schedule.TicksAt(100)).ShouldBe((2, 5));
    }

    /// <summary>
    /// **Two changes on one tick: the tick runs under the later** (B848 review 2, Sonnet): 4 then 6 at tick 100 is 7 ticks
    /// there, not 5.
    /// </summary>
    [Test]
    public void TicksAt_TwoChangesOnOneTick_IsTheLaters()
    {
        InterpolationSchedule schedule = InterpolationSchedule.From(
            Owner,
            new ServerConVars(),
            [(100, Set(("sv_client_min_interp_ratio", "4"))), (100, Set(("sv_client_min_interp_ratio", "6")))],
            Interval);

        schedule.TicksAt(100).ShouldBe(7);
    }

    /// <summary>
    /// **A face's time on an exact step reads the step** (B848 review 2, Sonnet): 1.8 s at 0.015 s a tick is tick 120 by
    /// arithmetic, which the division leaves a hair short of (review 4, Fable: at 100 it is exact, so the step moved to 120);
    /// the delay there is the raised one, 5 ticks, 0.075 s.
    /// </summary>
    [Test]
    public void SecondsAtTime_TheTimeOfAStep_IsTheStepsDelay()
    {
        InterpolationSchedule schedule = InterpolationSchedule.From(
            Owner, new ServerConVars(), [(120, Set(("sv_client_min_interp_ratio", "4")))], Interval);

        ((120 * Interval) / Interval).ShouldBeLessThan(120d, "the control: the division falls short of the step");
        schedule.SecondsAtTime(120 * Interval).ShouldBe(5 * Interval, 1e-12);
    }

    /// <summary>
    /// **A delay that rises and comes back is three steps** (B848 review 4, Fable): 2 ticks, 5 from 100, and 2 again from 110,
    /// the same amount as the first, which is still a change from the step before it.
    /// </summary>
    [Test]
    public void TicksAt_ARiseThenBackToTheStart_FollowsEachStep()
    {
        InterpolationSchedule schedule = InterpolationSchedule.From(
            Owner,
            new ServerConVars(),
            [(100, Set(("sv_client_min_interp_ratio", "4"))), (110, new ServerConVars())],
            Interval);

        (schedule.TicksAt(99), schedule.TicksAt(105), schedule.TicksAt(110)).ShouldBe((2, 5, 2));
    }

    /// <summary>
    /// **A falling delay** (B848 review 2, Codex): the minimum ratio of 4 from the start (5 ticks) put back to Valve's at
    /// tick 100 (2 ticks).
    /// </summary>
    [Test]
    public void TicksAt_AFallingDelay_FollowsTheStep()
    {
        InterpolationSchedule schedule = InterpolationSchedule.From(
            Owner, Set(("sv_client_min_interp_ratio", "4")), [(100, new ServerConVars())], Interval);

        (schedule.TicksAt(99), schedule.TicksAt(100)).ShouldBe((5, 2));
    }
}
