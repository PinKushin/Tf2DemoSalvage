using System.Collections.Generic;


namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// Which baked frames an entity's sequence and cycle select, as the engine's <c>CalcAnimation</c> does.
/// </summary>
/// <remarks>
/// The cycle is the entity's, advanced by the demo player (`FrameAdvance`, Core's `ClientEntityClientAnimationConformanceTests`);
/// nothing here advances it.
/// </remarks>
public sealed class AnimationSelectionConformanceTests
{
    /// <summary>Frames baked for the one animation these tests use.</summary>
    private const int Frames = 11;

    /// <summary>Cycles per second, chosen so one second is exactly one cycle.</summary>
    private const float CycleRate = 1f;

    [Test]
    public void Select_ANegativeSequence_IsSequenceZeroRatherThanAnError()
    {
        // **Every health pack in the corpus reports -1 and every one of them animates in game.**
        // A property that never changes from its default is never networked, so an absent
        // m_nSequence means the entity is still on its first sequence.
        (int frame, _, _) = Select(cycle: 0.5f, sequence: -1);

        frame.ShouldBe(5);
    }

    [Test]
    public void Select_ASequencePastTheModel_DrawsTheFirstFrameRatherThanThrowing()
    {
        // A sequence index the model does not have is a demo recorded against a different build.
        // Frame zero is a pose; an exception is a viewer that stops.
        Select(cycle: 0.5f, sequence: 99).ShouldBe((0, 0, 0f));
    }

    [Test]
    public void Select_AModelWithNoGeometry_SelectsNothing()
    {
        // A model that failed to load is remembered as empty rather than retried every frame, so
        // this is reached once per such model per frame and must be cheap and silent.
        PropModels.ModelFrames empty = new(
            Geometry: [],
            Layout: new Dictionary<int, (int, int, float)>(),
            SequenceAnimation: [],
            SequenceLoops: []);

        empty.Select(0, 0f).ShouldBe((0, 0, 0f));
    }

    [Test]
    public void Select_ABlendBetweenFrames_ReportsTheFractionAndTheNextFrame()
    {
        // The renderer interpolates between two baked frames, so the pair and the fraction are the
        // answer rather than a single index. A quarter of the way into the interval between frame
        // 2 and frame 3 must say so, not round to one of them.
        (int frame, int next, float blend) = Select(cycle: 0.225f);

        frame.ShouldBe(2);
        next.ShouldBe(3);
        blend.ShouldBe(0.25f, 0.001f);
    }

    /// <remarks>
    /// **A loop's last interval blends toward its LAST frame, not back to its first** (B60 review). `CalcAnimation`
    /// (`bone_setup.cpp:1056`) takes `fFrame = cycle * (numframes - 1)`, `iFrame = (int)fFrame`, and blends `iFrame` with
    /// `iFrame + 1` — with no wrap: frame `numframes - 1` is a pose it reaches, and the cycle itself is what wraps
    /// (`:1977-1983`). This blended frame 9 toward frame 0. Equal only on a model whose last frame repeats its first.
    /// </remarks>
    [Test]
    public void Select_ALoopInItsLastInterval_BlendsTowardTheLastFrame()
    {
        (int frame, int next, float blend) = Select(cycle: 0.95f);

        (frame, next).ShouldBe((9, 10));
        blend.ShouldBe(0.5f, 0.001f);
    }

    /// <remarks>
    /// **A one-shot's frame is truncated, as the engine's is** (`bone_setup.cpp:1056`, `iFrame = (int)fFrame`). This
    /// ROUNDED the frame and kept the truncated fraction, so 2.7 frames in drew frame 3 blended 0.7 toward 4: 3.7, a
    /// whole frame ahead. The control is the end: cycle one holds the last frame with nothing to blend.
    /// </remarks>
    [TestCase(0.27f, 2, 3, 0.7f)]
    [TestCase(1f, 10, 10, 0f)]
    public void Select_AOneShot_TruncatesTheFrameAsTheEngineDoes(float cycle, int frame, int next, float blend)
    {
        (int drawn, int toward, float fraction) = Model(loops: false).Select(0, cycle);

        (drawn, toward).ShouldBe((frame, next));
        fraction.ShouldBe(blend, 0.001f);
    }

    /// <remarks>
    /// **A one-shot past its end holds its last frame** (B60 review): `CalcPoseSingle` clamps it
    /// (`bone_setup.cpp:1977-1988`), so cycle 50.5 is frame 10 with nothing to blend. The control is the loop, which wraps to
    /// half a cycle.
    /// </remarks>
    [TestCase(false, 10, 10)]
    [TestCase(true, 5, 6)]
    public void Select_ACycleFarPastTheEnd_HoldsOrWrapsByItsLoopFlag(bool loops, int frame, int next)
    {
        (int drawn, int toward, float fraction) = Model(loops).Select(0, 50.5f);

        (drawn, toward).ShouldBe((frame, next));
        fraction.ShouldBe(0f, 0.001f);
    }

    /// <summary>Runs the selector over a model with one looping animation.</summary>
    private static (int Frame, int Next, float Blend) Select(float cycle, int sequence = 0) => Model().Select(sequence, cycle);

    /// <summary>
    /// A model with one sequence, one looping animation and <see cref="Frames"/> baked frames.
    /// </summary>
    /// <remarks>
    /// The geometry is empty per frame — the selector reads only the COUNT, and giving it real
    /// vertices would make the fixture large without making the measurement sharper. Frame count
    /// is 11 rather than 10 so that frames and intervals differ: they span one fewer interval than
    /// they have frames, and a fixture where the two are equal cannot tell the arithmetic apart.
    /// </remarks>
    private static PropModels.ModelFrames Model(bool loops = true) => new(
        Geometry: [.. new IReadOnlyList<PropVertex>[Frames]],
        Layout: new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)>
        {
            [0] = (0, Frames, CycleRate),
        },
        SequenceAnimation: [0],
        SequenceLoops: [loops]);
}
