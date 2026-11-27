using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 3: the predicted var-map removal, the live draw after an unchanged latch, one layer settle rule, the guard
/// walk across a delay rise, the trim, the carried animation time and the interpolation list.
/// </summary>
/// <remarks>
/// Engine read for each: `UpdateRelevantInterpolatedVars` and `Remove`/`AddBaseAnimatingInterpolatedVars`
/// (<c>c_baseanimating.cpp:856-912</c>), `PostDataUpdate`'s latch, `OnStoreLastNetworkedValue` and `CheckInitPredictable`
/// (<c>c_baseentity.cpp:2570-2622</c>, <c>:2768-2797</c>, <c>:2674-2713</c>), `CTFWeaponBase::OnDataChanged`'s
/// `ShutdownPredictable` (<c>tf_weaponbase.cpp:3509-3512</c>), `AddVar` (<c>c_baseentity.cpp:6370-6417</c>),
/// `Interp_Interpolate` (<c>:861-893</c>), `OnLatchInterpolatedVariables` (<c>:2806-2836</c>), `BaseInterpolatePart1`
/// (<c>:2838-2873</c>), `GetInterpolationInfo` (<c>interpolatedvar.h:799-879</c>) and `CheckForLayerChanges`
/// (<c>c_baseanimatingoverlay.cpp:207-290</c>).
/// </remarks>
public sealed class AnimationReview3ConformanceTests
{
    private const double Interval = ScenePropTrack.Tf2TickInterval;

    /// <summary>
    /// **The guard runs for whichever pair a frame brackets, after a delay rise too** (item 4, the cavecrew reviewer):
    /// sequence 3 @100 and 4 @104, the 4 arriving at 112 under a one-tick delay — every frame from its arrival aims past
    /// 104, so no frame before the rise brackets (100, 104). The delay rises to 14 at 113, so the frame at 114 aims at 100,
    /// brackets the pair, runs the guard and sets the element's looping flag from sequence 4. The later pair 4 @104 →
    /// 4 @113 (0.9 → 0.1) then blends the looping way. Stopping the walk at the newer entry never sees frame 114, and the
    /// looping and non-looping models draw alike.
    /// </summary>
    [Test]
    public void At_ADelayRiseBringingTheTargetBackToAPair_RunsItsGuard()
    {
        // The instrument first: the schedule is the one described.
        InterpolationSchedule schedule = Stepped(initial: 0f, (113, 3.9f));
        schedule.TicksAt(112).ShouldBe(1);
        schedule.TicksAt(113).ShouldBe(14);

        float looping = RiseAfterPassing(loops: true).At(120d)!.Value.Layers.ShouldHaveSingleItem().Cycle;
        float straight = RiseAfterPassing(loops: false).At(120d)!.Value.Layers.ShouldHaveSingleItem().Cycle;

        looping.ShouldNotBe(straight);
    }

    /// <summary>
    /// **The walk reads the CALLER's schedule** (item 4, Sonnet): the same track on the default 8-tick schedule, sampled
    /// under the stepped one. Under its own schedule no frame brackets (100, 104) — the frame at 112 aims exactly at 104 —
    /// so only a walk under the schedule passed in finds frame 114's guard and tells the looping model apart.
    /// </summary>
    [Test]
    public void At_SampledUnderAnotherSchedule_WalksTheGuardsFramesUnderIt()
    {
        InterpolationSchedule stepped = Stepped(initial: 0f, (113, 3.9f));

        float looping = RiseAfterPassing(loops: true, InterpolationSchedule.Tf2Default)
            .At(120d, stepped)!.Value.Layers.ShouldHaveSingleItem().Cycle;
        float straight = RiseAfterPassing(loops: false, InterpolationSchedule.Tf2Default)
            .At(120d, stepped)!.Value.Layers.ShouldHaveSingleItem().Cycle;

        looping.ShouldNotBe(straight);
    }

    private static ScenePropTrack RiseAfterPassing(bool loops, InterpolationSchedule? own = null)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl")
        {
            Interpolation = own ?? Stepped(initial: 0f, (113, 3.9f)),
        };

        track.Add(100, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)), 100, 100);
        track.OnNewModel(new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceLooping = s => loops && s == 4 }, at: 100);
        track.Add(112, Layered(new SceneAnimationLayer(0, 4, 0.9f, 1f, PrevCycle: 0.8f)) with { X = 1f }, 112, 104);
        track.Add(113, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 2f }, 113, 113);

        return track;
    }

    /// <summary>
    /// A schedule of delays set by the server's interp-ratio bounds: a client at `cl_interp 0`, ratio 0 and 20 updates a
    /// second, so each step's amount is its ratio / 20 and its delay `TIME_TO_TICKS( amount ) + 1`.
    /// </summary>
    internal static InterpolationSchedule Stepped(float initial, params (int Tick, float Ratio)[] steps)
    {
        ClientInterp client = new(Interp: 0f, Ratio: 0f, UpdateRate: 20f);

        return InterpolationSchedule.From(
            client, Bounded(initial), [.. steps.Select(step => (step.Tick, Bounded(step.Ratio)))], Interval);

        static ServerConVars Bounded(float ratio)
        {
            ServerConVars server = new();
            string value = ratio.ToString(System.Globalization.CultureInfo.InvariantCulture);

            server.Apply(new SetConVarMessage(
            [
                new KeyValuePair<string, string>("sv_client_min_interp_ratio", value),
                new KeyValuePair<string, string>("sv_client_max_interp_ratio", value),
            ]));

            return server;
        }
    }

    internal static ScenePose Layered(params SceneAnimationLayer[] elements) =>
        new() { LayerElements = elements, Layers = SceneAnimationLayers.Accumulated(elements) };
}
