using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The bone controllers and the animation layers interpolate as the engine's `m_iv_flEncodedController` and
/// `m_iv_AnimOverlay` do, and the layers' sequence-change guard runs where the engine runs it, at bone setup (B876).
/// </summary>
/// <remarks>
/// **Both are animation-latched interpolated variables**: `AddVar( m_flEncodedController, &amp;m_iv_flEncodedController,
/// LATCH_ANIMATION_VAR, true )` (`c_baseanimating.cpp:889`) and one `CInterpolatedVar&lt; C_AnimationLayer &gt;` per
/// `m_AnimOverlay` element (`AddVar( &amp;pVec->Element( i ), pWatcher, LATCH_ANIMATION_VAR, true )`,
/// `c_baseanimatingoverlay.cpp:103-108`). A layer lerps its cycle and weight and takes the newer entry's sequence, prev
/// cycle and order (`Lerp( float, const C_AnimationLayer&amp;, const C_AnimationLayer&amp; )`, `client/animationlayer.h:126-139`).
/// The viewer copied both from the earlier keyframe.
/// </remarks>
public sealed class LayerControllerInterpolationConformanceTests
{
    private static readonly int Delay = ScenePropTrack.DelayTicksFor(ScenePropTrack.Tf2TickInterval);

    /// <summary>`STUDIO_X`, a translation controller: no wrap (`studio.h`).</summary>
    private const int TranslateX = 0x0001;

    /// <summary>`STUDIO_XR`, a rotation controller: its history element loops (`c_baseanimating.cpp:1146-1147`).</summary>
    private const int RotateX = 0x0008;

    /// <summary>
    /// **A sweeping controller blends.** A one-controller model set at 0 shrinks the history from four to one, a wipe
    /// seeding three entries of the networked 0.2 at 0 (`SetMaxCount`, `interpolatedvar.h`; `Reset`, `:740-751`); its
    /// `SetBoneController( 0, 0.0 )` overwrites only the live value (`c_baseanimating.cpp:1148`, `:5971-5982`), which the
    /// next update's `PreDataUpdate` restores from the last networked one (`c_baseentity.cpp:2164-2167`) before writing 0.6.
    /// At a target of 5 the pair is (0.2 @0, 0.6 @10), the third sample shares 0's changetime so the blend is linear
    /// (`interpolatedvar.h:851-858`): 0.4. The earlier keyframe gave 0.6.
    /// </summary>
    [Test]
    public void At_ASweepingController_BlendsBetweenTwoUpdates()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.2f, 0f, 0f, 0f] });
        track.OnNewModel(Facts(new ModelBoneController(TranslateX, 0f, 1f, 0)), at: 0);
        track.Add(10, new ScenePose { X = 1f, BoneControllers = [0.6f, 0f, 0f, 0f] });

        track.At(5d + Delay)!.Value.BoneControllers[0].ShouldBe(0.4f, 1e-6f);
    }

    /// <summary>
    /// **A rotation controller loops**: `SetLooping( loop, i )` for `STUDIO_XR | STUDIO_YR | STUDIO_ZR`
    /// (`c_baseanimating.cpp:1146-1147`), so 0.9 @0 to 0.1 @10 at a quarter way is `LoopingLerp( ¼, 0.9, 0.1 )`: the 0.1 is
    /// raised to 1.1 and 0.95 drawn. A straight lerp would give 0.7.
    /// </summary>
    [Test]
    public void At_ALoopingControllerAcrossTheWrap_TakesTheShortWay()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.9f, 0f, 0f, 0f] });
        track.OnNewModel(Facts(new ModelBoneController(RotateX, 0f, 360f, 0)), at: 0);
        track.Add(10, new ScenePose { X = 1f, BoneControllers = [0.1f, 0f, 0f, 0f] });

        track.At(2.5d + Delay)!.Value.BoneControllers[0].ShouldBe(0.95f, 1e-6f);
    }

    /// <summary>
    /// **On a creation the overwrite sticks**: `OnNewModel` writes `Studio_SetController( hdr, 0, 0.0 )` into
    /// `m_flEncodedController` — for a controller over −10..10 that is (0 + 10) / 20 = 0.5 (`bone_setup.cpp:4994-5044`) — and
    /// `ResetLatched` then seeds three entries of 0.5 and makes it the last networked value (`c_baseentity.cpp:2612-2617`,
    /// `interpolatedvar.h:740-751`). The update at 10 restates 0.9, which it does not carry, so
    /// `PreDataUpdate` restores 0.5 and the latch appends it; 0.3 at 20 is sent. At 5 the pair is two 0.5s; at 15 it is
    /// (0.5 @10, 0.3 @20) with the reset's 0.5 @0 a spaced third sample: `Lerp_Hermite( ½, 0.5, 0.5, 0.3 )` = 0.425.
    /// </summary>
    [Test]
    public void At_ACreatedEntitysController_HoldsTheModelsZeroUntilTheServerSendsOne()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.9f, 0f, 0f, 0f] });
        track.OnNewModel(Facts(new ModelBoneController(TranslateX, -10f, 10f, 0)), at: 0);
        track.ResetLatched(0);
        track.Add(10, new ScenePose { X = 1f, BoneControllers = [0.9f, 0f, 0f, 0f] }, 10, 10, 10, sent: new AnimationSent(0, 0) { AnimationTime = true }, predictable: false);
        track.Add(20, new ScenePose { X = 2f, BoneControllers = [0.3f, 0f, 0f, 0f] });

        track.At(5d + Delay)!.Value.BoneControllers[0].ShouldBe(0.5f, 1e-6f);
        track.At(15d + Delay)!.Value.BoneControllers[0].ShouldBe(0.425f, 1e-6f);
    }

    /// <summary>
    /// **A layer's cycle and weight blend**: `Lerp( ½, from, to )` on a `C_AnimationLayer` lerps `m_flCycle` and
    /// `m_flWeight` (`animationlayer.h:126-139`): cycle 0.2 → 0.6 and weight 0.4 → 0.8 draw 0.4 and 0.6 halfway. The
    /// layer's history has one entry before the pair, so no spline.
    /// </summary>
    [Test]
    public void At_ALayerOfOneSequence_BlendsItsCycleAndWeight()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.4f, Element: 0)));
        track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.6f, 0.8f, Element: 0)) with { X = 1f });

        SceneAnimationLayer drawn = track.At(5d + Delay)!.Value.Layers.ShouldHaveSingleItem();

        drawn.Cycle.ShouldBe(0.4f, 1e-6f);
        drawn.Weight.ShouldBe(0.6f, 1e-6f);
    }

    /// <summary>
    /// **The guard overwrites the older entry**: the pair plays 3 then 4, so `CheckForLayerChanges` writes the newer's
    /// sequence, its `m_flPrevCycle` (0.1) and its weight (0.8) into the older (`c_baseanimatingoverlay.cpp:230-248`) and
    /// interpolates again (`:278`). Halfway the cycle runs 0.1 → 0.3, so 0.2, and the weight holds 0.8. With no guard it
    /// would be 0.6 and 0.65; the earlier keyframe gave 0.3.
    /// </summary>
    [Test]
    public void At_APairPlayingTwoSequences_BlendsFromThePrevCycleAndHoldsTheWeight()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.9f, 0.5f, Element: 0, PrevCycle: 0.85f)));
        track.Add(10, Layered(new SceneAnimationLayer(0, 4, 0.3f, 0.8f, Element: 0, PrevCycle: 0.1f)) with { X = 1f });

        SceneAnimationLayer drawn = track.At(5d + Delay)!.Value.Layers.ShouldHaveSingleItem();

        drawn.Sequence.ShouldBe(4);
        drawn.Cycle.ShouldBe(0.2f, 1e-6f);
        drawn.Weight.ShouldBe(0.8f, 1e-6f);
    }

    /// <summary>
    /// **The guard's effect persists**: firing between 3 @0 and 4 @10 set the element's looping flag from sequence 4, which
    /// loops (`SetLooping( IsSequenceLooping( hdr, pHead->m_nSequence ) )`, `c_baseanimatingoverlay.cpp:277`); the flag
    /// starts false and nothing else sets it. So the later pair (0.9 @20, 0.2 @30), one sequence, splines through 0.1 @10
    /// the looping way: `LoopingLerp_Hermite( ½, 0.1, 0.9, 0.2 )` = 0.9875. Never fired, it would be `Lerp_Hermite` =
    /// 0.7375.
    /// </summary>
    [Test]
    public void At_ALaterPairAfterTheGuardFired_KeepsTheLoopingFlagItSet()
    {
        Persisting().At(25d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(0.9875f, 1e-5f);
    }

    /// <summary>
    /// **Per view, as B878's cycle reset is**: the guard runs only at bone setup (`AccumulateLayers`,
    /// `c_baseanimatingoverlay.cpp:325`), so a view that set the prop up while the pair was (3 @0, 4 @10) — tick 12, whose
    /// target is 4 — has the flag set and draws 0.9875 at 25; a view that never set it up then never fired, and draws
    /// 0.7375.
    /// </summary>
    [Test]
    public void At_AViewThatDidNotSetUpAcrossTheChange_NeverFiredTheGuard()
    {
        ScenePropTrack track = Persisting();
        double tick = 25d + Delay;

        BoneSetups unseen = new();
        unseen.NoteSetUp(track, 8, InterpolationSchedule.Tf2Default);

        BoneSetups seen = new();
        seen.NoteSetUp(track, 12, InterpolationSchedule.Tf2Default);

        track.At(tick, InterpolationSchedule.Tf2Default, unseen.For(track))!.Value.Layers.Single().Cycle
            .ShouldBe(0.7375f, 1e-5f);
        track.At(tick, InterpolationSchedule.Tf2Default, seen.For(track))!.Value.Layers.Single().Cycle
            .ShouldBe(0.9875f, 1e-5f);
    }

    /// <summary>3 @0, then 4 @10, 20 and 30, sequence 4 looping and 3 not.</summary>
    private static ScenePropTrack Persisting()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f, Element: 0)));
        track.OnNewModel(Facts() with { SequenceLooping = sequence => sequence == 4 }, at: 0);
        track.Add(10, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, Element: 0)) with { X = 1f });
        track.Add(20, Layered(new SceneAnimationLayer(0, 4, 0.9f, 1f, Element: 0)) with { X = 2f });
        track.Add(30, Layered(new SceneAnimationLayer(0, 4, 0.2f, 1f, Element: 0)) with { X = 3f });

        return track;
    }

    /// <summary>A pose whose overlay vector is these elements.</summary>
    private static ScenePose Layered(params SceneAnimationLayer[] elements) =>
        new() { LayerElements = elements, Layers = SceneAnimationLayers.Accumulated(elements) };

    /// <summary>A model with no pose parameters and these controllers.</summary>
    private static ModelFacts Facts(params ModelBoneController[] controllers) =>
        new([], StaticProp: false, SequenceLoops: null) { BoneControllers = controllers };
}
