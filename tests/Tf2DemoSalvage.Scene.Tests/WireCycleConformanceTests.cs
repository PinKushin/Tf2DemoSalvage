using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A SERVER-animated entity's received cycle, at its two consumers (B726): the bones and the shadow's
/// <c>ANIMATION_CHANGED</c> key. Neither goes through <c>C_BaseAnimating::ClampCycle</c>.
/// </summary>
/// <remarks>
/// **The key is <c>m_flCycle</c> as received.** <c>RecvPropFloat(RECVINFO(m_flCycle))</c> has no proxy
/// (<c>c_baseanimating.cpp:152</c>), the interpolator writes the variable unclamped (<c>Lerp_Clamp( float )</c> is empty,
/// <c>lerp_functions.h:82-84</c>; <c>LoopingLerp</c> wraps a looping one, <c>:22-39</c>), and <c>PostDataUpdate</c> and
/// <c>Interpolate</c> compare it raw (<c>:4721</c>, <c>:4485</c>).
///
/// **The bones take <c>CalcPoseSingle</c>'s own rule** (<c>bone_setup.cpp:1977-1988</c>): only a cycle outside [0, 1) is
/// touched, a looping one wrapped, any other clamped to [0, 1] — one, not <c>ClampCycle</c>'s 0.999. The fixture has 31
/// frames, so <c>fFrame = cycle × 30</c>.
///
/// **The 1023/1024 rows are the case a demo really holds.** TF2 sends the cycle in 10 bits (<c>ANIMATION_CYCLE_BITS</c>
/// under <c>TF_DLL</c>, <c>shareddefs.h:22-23</c>) with <c>SPROP_ROUNDDOWN</c> over [0, 1] (<c>baseanimating.cpp:226</c>),
/// so the high value is <c>1 − 1/1024</c> (<c>dt_send.cpp:285-286</c>) and a finished one-shot, held at 1.0 by the server
/// (<c>StudioFrameAdvanceInternal</c>, <c>baseanimating.cpp:465-475</c>), arrives as 0.9990234375 — above 0.999. The others
/// are an interpolated value's: a non-looping Hermite overshoots (the comment at <c>interpolatedvar.h:1452-1455</c>).
/// </remarks>
public sealed class WireCycleConformanceTests
{
    private const float LastStep = 1023f / 1024f;

    [TestCase(false, LastStep, 29, 0.970703125f)]
    [TestCase(false, 1f, 30, 0f)]
    [TestCase(false, 1.25f, 30, 0f)]
    [TestCase(false, -0.01f, 0, 0f)]
    [TestCase(true, LastStep, 29, 0.970703125f)]
    [TestCase(true, 1f, 0, 0f)]
    [TestCase(true, 1.25f, 7, 0.5f)]
    [TestCase(true, -0.01f, 29, 0.7f)]
    public void Simulate_AServerAnimatedWireCycle_IsTheShadowKeyRawAndCalcPoseSinglesPhase(
        bool loops, float wire, int frame, float fraction)
    {
        EntityModelSet models = new();
        SceneProp prop = new(
            7,
            "models/props_gameplay/resupply_locker.mdl",
            SceneModelKind.Studio,
            new ScenePose { X = 100f, Cycle = wire },
            null);
        SceneProp[] props = [prop];
        List<ModelInstance> into = [];
        Func<string, PropModels.ModelFrames> load = loops ? Boxed(ModelFramesFixture.OneSecondLoop) : Boxed(ModelFramesFixture.OneSecondOneShot);

        models.Add(props, load);
        models.Instances(props, into, seconds: 0.5d, frustum: default);

        into.Count.ShouldBe(1, "the control: the prop is posed");
        models.ShadowAnimation(prop).ShouldBe((0, wire));

        (int Frame, float Fraction) posed = SampledFrame.Of(models.CycleOf(prop.EntityIndex).ShouldNotBeNull().Cycle, loops);
        posed.Frame.ShouldBe(frame);
        posed.Fraction.ShouldBe(fraction, 1e-4d);
    }

    /// <remarks>
    /// **A sequence the model does not have is played as sequence 0.** `StandardBlendingRules` sets `SetSequence( 0 )` when `GetSequence() &gt;= hdr-&gt;GetNumSeq()`
    /// (`c_baseanimating.cpp:1967-1970`), as `OnNewModel` does (`:1172-1178`), so the next `Interpolate`'s
    /// `IsSequenceLooping( GetSequence() )` asks about 0. **A negative sequence takes the same 0** here: `ScenePose.Sequence`
    /// is never negative from a demo (the wire's `m_nSequence` is unsigned, `baseanimating.cpp:245`, and its default is 0),
    /// and every drawing consumer already reads a negative one as 0 (`PropModels.Select`), where the engine's −1 would not
    /// draw at all (`SetupBones`, `:2824`). The fixture has one looping sequence.
    /// </remarks>
    [TestCase(999)]
    [TestCase(-1)]
    public void Simulate_ASequenceTheModelDoesNotHave_IsPosedAsSequenceZero(int wire)
    {
        EntityModelSet models = new();
        SceneProp prop = new(
            7, "models/props_gameplay/resupply_locker.mdl", SceneModelKind.Studio, new ScenePose { X = 100f, Sequence = wire }, null);
        SceneProp[] props = [prop];

        models.Add(props, Boxed(ModelFramesFixture.OneSecondLoop));
        models.Instances(props, [], seconds: 0.5d, frustum: default);

        models.CycleOf(prop.EntityIndex).ShouldNotBeNull().Sequence.ShouldBe(0);
    }

    /// <remarks>
    /// **The baked path takes the same rule** (the Fable review): `CalcPoseSingle` brings the entity's cycle into range
    /// (`bone_setup.cpp:1977-1988`): 1.25 is the last frame, 30, as is the 1 `FrameAdvance` ends a one-shot at
    /// (`c_baseanimating.cpp:5533-5546`), and 0.5 is frame 15. A 31-frame one-shot baked at one cycle a second.
    /// </remarks>
    [TestCase(1.25f, 30, 0f)]
    [TestCase(1f, 30, 0f)]
    [TestCase(0.5f, 15, 0f)]
    public void SelectFor_ABakedOneShot_TakesTheEntitysCycleAsTheEngineDoes(float cycle, int frame, float blend)
    {
        EntityModelSet models = new();
        SceneProp prop = new(
            7,
            "models/props_gameplay/resupply_locker.mdl",
            SceneModelKind.Studio,
            new ScenePose { X = 100f, Cycle = cycle },
            null);

        models.Add([prop], BakedOneShot);

        (int at, int _, float between) = models.SelectFor(prop);

        at.ShouldBe(frame);
        between.ShouldBe(blend, 1e-4f);
    }

    private static PropModels.ModelFrames BakedOneShot(string path)
    {
        PropModels.ModelFrames triangle = ModelFramesFixture.BoxedTriangle(path);
        List<IReadOnlyList<PropVertex>> frames = [];

        for (int frame = 0; frame < 31; frame++)
        {
            frames.Add(triangle.Geometry[0]);
        }

        return triangle with
        {
            Geometry = frames,
            Layout = new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 31, 1f) },
            SequenceAnimation = [0],
            SequenceLoops = [false],
        };
    }

    private static Func<string, PropModels.ModelFrames> Boxed(Func<string, PropModels.ModelFrames> frames) =>
        path => frames(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) };
}
