using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 5, group A: a trim keeps what a window's questions need; two packets at one tick are two latches. (The
/// per-clock memo tests went with the per-seek clock, D270.)
/// </summary>
/// <remarks>
/// Engine read for each: `BaseInterpolatePart1` (<c>c_baseentity.cpp:2838-2873</c>), `Interp_Interpolate`
/// (<c>:861-893</c>), `GetInterpolationInfo` (<c>interpolatedvar.h:799-879</c>) and the frame's target
/// `curtime − lerp` on the client's own clock (`CL_ReadPackets`/`SetServerTick`, as B880 recorded them).
/// </remarks>
public sealed class AnimationReview5GroupAConformanceTests
{
    /// <summary>
    /// **A packet at the flip's own tick, read before it, is the flip's prior** (A6, Fable 7): server-animated at 100
    /// (0.3), then two packets at 120 — the first stating 0.7 server-animated, the second flipping to client-side.
    /// `PreDataUpdate` saves `m_flOldCycle = GetCycle()` (<c>c_baseanimating.cpp:4648</c>) and the flip's `PostDataUpdate`
    /// puts it back (<c>:4689-4692</c>); between the two packets no frame runs and the first wrote `m_flCycle` (restore
    /// and unpack, <c>c_baseentity.cpp:2164-2167</c>), so the seed is its 0.7. Its arrival is not before the flip's tick,
    /// and the prior was taken as the update before it, 100's 0.3. The control is the same flip one tick later: the frame
    /// played before it drew the blend at its target, 0.3 + 0.4 × (121 − 8 − 100) / 20 = 0.56 (TF2's cold seek read both in
    /// one skip frame, 0.7; D270 put every path on the playthrough's frames).
    /// </summary>
    [TestCase(120, 0.7f)]
    [TestCase(121, 0.56f)]
    public void PropsAt_AFlipAfterAPacketAtItsOwnTick_SeedsThatPacketsCycle(int flip, float seed)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [false, false, true],
            [null, null, null],
            (100, 1, [], 0.3f, null),
            (120, 1, [], 0.7f, null),
            (flip, 1, [], 0.9f, null)));

        List<SceneProp> drawn = [];
        timeline.PropsAt(125, drawn);

        drawn.ShouldHaveSingleItem().Pose.Cycle.ShouldBe(seed, 1e-3f);
    }

    /// <summary>
    /// **A window draws a flip's seed as the whole timeline does, the flip noted after the checkpoint's trim** (A3): a prop
    /// server-animated every tick 100 to 196, cycle (tick − 100) / 200, silent until it flips to client-side at 230. Its
    /// seed is the cycle drawn the frame before the flip (`c_baseanimating.cpp:4648`, `:4689-4692`), sampled the
    /// interpolation delay behind it. The checkpoint at 230 trims the track to one tick before it, before the flip's
    /// packet is read; the window resumes there, notes the flip, and must not sample on what the trim kept. **And a flip
    /// read before the trim but after its cut** (five ticks of track history, the window from a later checkpoint): its
    /// sample is behind the cut too. The control is a flip at 150, read long before the trim.
    /// </summary>
    [TestCase(230, 1, 232)]
    [TestCase(230, 5, 235)]
    [TestCase(150, 1, 232)]
    public void Window_AFlipAfterACheckpoint_SeedsWhatTheWholeTimelineSeeds(int flip, int lookback, int at)
    {
        int[] ticks = [.. Enumerable.Range(100, 97), .. Enumerable.Range(230, 11)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= flip))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]);

        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, 16, trackLookbackTicks: lookback)!;
        List<SceneProp> drawn = [];

        whole.PropsAt(at, drawn);
        float expected = drawn.ShouldHaveSingleItem().Pose.Cycle;
        drawn.Clear();
        checkpoints.Window(at, at + 1).PropsAt(at, drawn);

        drawn.ShouldHaveSingleItem().Pose.Cycle.ShouldBe(expected);
    }

    /// <summary>
    /// **Two latches at one tick are two `ShouldInterpolate` questions** (A5, Sonnet 7, Gemini 3, Fable 6): a crate at 0,
    /// then two packets at 14 — the first moving it to 100 and turning it `kRenderNone`, the second moving it to 200 and
    /// back to `kRenderNormal`. Each `PostDataUpdate` latches (`c_baseentity.cpp:2579-2591`) and asks
    /// `ShouldInterpolate` under the membership the update before it left (`:2829`, `:2647-2656`): the first under 0's
    /// visible state, which lists it; the second under the first's `kRenderNone`, which refuses — and a refusal removes
    /// nothing (`AddToInterpolationList` only adds). So the entity is listed and blends. The first packet's simulation time
    /// is 13, so its origin history holds 0@0, 100@13, 200@14 (no tie for `GetInterpolationInfo` to break); at 14 the
    /// target is 6, bracketing 0@0 and 100@13: 100 × 6/13. Asked once as the second latch, it held 200. The control turns
    /// the first packet visible too: still listed, the same blend.
    /// </summary>
    [TestCase(RenderModes.None)]
    [TestCase(RenderModes.Normal)]
    public void PropsAt_TwoLatchesAtOneTickTheFirstListing_Blends(int firstMode)
    {
        ScenePropTrack track = new(3, "models/props/crate.mdl");

        track.Add(0, new ScenePose { X = 0f });
        track.Add(14, new ScenePose { X = 100f, RenderMode = firstMode }, 13);
        track.Add(14, new ScenePose { X = 200f });

        List<SceneProp> props = [];
        DemoTimeline.ForTracks([track]).PropsAt(14d, props);

        props.ShouldHaveSingleItem().Pose.X.ShouldBe(100f * 6f / 13f, 1e-4f);
    }

    /// <summary>
    /// **A trim keeps what its oldest listing's question needs** (A4, Gemini 1): a sentry 0.2 at 10, latched 0.6 at 40 (a
    /// new time, so listed under 10's visible state), then 42 and 44 writing the pose without a new time — keyframes, no
    /// latch. The checkpoint at 44 trims one tick of track history: it keeps the keyframes from 40 and the listing at 40,
    /// and drops 10, the state 40's question reads (`StatedBeforeUpdateAt`). The window's track must be on the list at 45
    /// as the whole's is; re-asked when the window rebinds, it fell off. *Not output-level*: this prop's origin never moves
    /// and the settle carry already draws its pose, so nothing drawn differs here — the listing is the observable.
    /// </summary>
    [Test]
    public void Window_AListingWhosePredecessorTheTrimDropped_StaysListed()
    {
        byte[] demo = SyntheticAnimatingProp.EffectsDemo(
            ["", "models/buildables/sentry1.mdl"],
            [0, 0, 0, 0, 0],
            [null, null, 40, 40, 40],
            (10, 1, [0.2f, 0f], null, null),
            (40, 1, [0.6f, 0f], null, null),
            (42, 1, [0.7f, 0f], null, null),
            (44, 1, [0.8f, 0f], null, null),
            (60, 1, [0.8f, 0f], null, null));
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints checkpoints = DemoTimeline.Checkpoints.Walk(demo, 2, 16, trackLookbackTicks: 1)!;
        ScenePropTrack wholeTrack = whole.Props.ShouldHaveSingleItem();
        ScenePropTrack windowed = checkpoints.Window(45, 46).Props.ShouldHaveSingleItem();

        windowed.Keyframes.Count.ShouldBe(3, "the instrument: the trim dropped 10");
        wholeTrack.OnTheListAt(45, wholeTrack.Interpolation).ShouldBeTrue("the control: listed at 40");
        windowed.OnTheListAt(45, windowed.Interpolation).ShouldBeTrue();
    }

    /// <summary>A clock whose every frame lags the stamps by <paramref name="lag"/>: one slam past the drift limit.</summary>
    internal static ClientClock Lagged(int lag)
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Note(1, 1 - lag);
        clock.LagAt(1).ShouldBe(lag, "the instrument: the clock lags");

        return clock;
    }
}
