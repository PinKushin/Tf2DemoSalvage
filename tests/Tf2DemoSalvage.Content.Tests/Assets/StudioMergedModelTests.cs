using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>`GetSequenceCycleRate` and `Studio_CPS` on a hand-built model (B876 session 5e).</summary>
/// <remarks>
/// Animation 0 runs 30 fps over 31 frames (1 cycle a second), animation 1 runs 24 fps over 26 frames (0.96 a second,
/// chosen because `1.0f / (1.0f / 0.96f)` is 0.9599999, so the reciprocal is observable),
/// animation 2 has one frame (`Studio_CPS` skips it, `bone_setup.cpp:5543`). Sequence 0 plays animation 1 alone; sequence 1
/// blends 0 and 1 along `move_x` (a two-by-one grid), so its rate follows the pose parameter; sequence 2 plays animation 2.
/// </remarks>
public sealed class StudioMergedModelTests
{
    private static readonly StudioPoseParameter[] Parameters = [new("move_x", 0f, 1f, 0f)];

    /// <summary>The header's animation count and index (180, 184), each description's fps (+8) and frame count (+16).</summary>
    private static byte[] Animations(params (float Fps, int Frames)[] animations)
    {
        const int header = 256;
        const int stride = 100;
        byte[] file = new byte[header + (animations.Length * stride)];

        BitConverter.TryWriteBytes(file.AsSpan(180), animations.Length);
        BitConverter.TryWriteBytes(file.AsSpan(184), header);

        for (int animation = 0; animation < animations.Length; animation++)
        {
            BitConverter.TryWriteBytes(file.AsSpan(header + (animation * stride) + 8), animations[animation].Fps);
            BitConverter.TryWriteBytes(file.AsSpan(header + (animation * stride) + 16), animations[animation].Frames);
        }

        return file;
    }

    private static readonly byte[] File = Animations((30f, 31), (24f, 26), (30f, 1));

    private static List<(int Group, IReadOnlyList<StudioSequence> Sequences)> Groups() =>
    [
        (0,
        [
            new StudioSequence(1, 0, Label: "plain"),
            new StudioSequence(
                0, 0, Label: "blend", Blend: new StudioBlendGrid(2, 1, [0, 1], 0, -1, 0f, 1f, 0f, 0f)),
            new StudioSequence(2, 0, Label: "still"),
        ]),
    ];

    private static StudioMergedModel Model()
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups = Groups();
        return new StudioMergedModel([File], StudioSequenceTable.Merge(groups), groups, Parameters, [[0]]);
    }

    /// <summary>
    /// **`1 / Studio_Duration`, which is `1 / (1 / cps)`** (`c_baseanimating.cpp:5258-5267`, `bone_setup.cpp:5555-5564`):
    /// predicted as the engine's two float divisions of animation 1's 24 / 25, which round to 0.9599999 — not the cps.
    /// </summary>
    [Test]
    public void SequenceCycleRate_APlainSequence_IsTheReciprocalOfItsDuration()
    {
        float cps = 24f / 25;
        float expected = 1.0f / (1.0f / cps);

        expected.ShouldNotBe(cps, "the control: this cps does not survive the round trip");
        Model().SequenceCycleRate(0, [0f]).ShouldBe(expected);
        Model().BlendedCyclesPerSecond(0, [0f]).ShouldBe(cps);
    }

    /// <summary>
    /// **Pose-parameter dependent** (`Studio_CPS` blends by `Studio_SeqAnims`' weights): `move_x` 0 is animation 0 alone, 1
    /// a second; 1 is animation 1 alone, 0.96 a second.
    /// </summary>
    [TestCase(0f, 1f)]
    [TestCase(1f, 24f / 25)]
    public void SequenceCycleRate_ABlendSequence_FollowsThePoseParameter(float moveX, float cps)
    {
        Model().SequenceCycleRate(1, [moveX]).ShouldBe(1.0f / (1.0f / cps));
    }

    /// <summary>
    /// **A sequence the model does not have lasts 0.1 s** (`c_baseanimating.cpp:5604-5608`), so it plays at `1.0f / 0.1f`;
    /// a one-frame animation has no rate, and `GetSequenceCycleRate` returns the zero duration itself.
    /// </summary>
    [TestCase(-1, 1.0f / 0.1f)]
    [TestCase(3, 1.0f / 0.1f)]
    [TestCase(2, 0f)]
    public void SequenceCycleRate_OutOfRangeOrOneFrame_IsTheEnginesEdge(int sequence, float expected)
    {
        Model().SequenceCycleRate(sequence, [0f]).ShouldBe(expected);
    }

    /// <summary>
    /// **The build's facts answer from a table of rates, read once, and agree with the bytes**: the same three sequences
    /// through <see cref="StudioModelFacts.StudioRates"/>, which keeps no model bytes.
    /// </summary>
    [TestCase(0, 0f)]
    [TestCase(1, 0f)]
    [TestCase(1, 1f)]
    [TestCase(1, 0.25f)]
    [TestCase(2, 0f)]
    public void SequenceCycleRate_FromTheFactsTable_MatchesTheBytes(int sequence, float moveX)
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups = Groups();
        StudioModelFacts.StudioRates rates = new([File], StudioSequenceTable.Merge(groups), groups, Parameters, [[0]]);

        rates.SequenceCycleRate(sequence, [moveX]).ShouldBe(Model().SequenceCycleRate(sequence, [moveX]));
    }

    /// <summary>**The build sees it**: a header with no sequences answers any sequence as out of range, 10 a second.</summary>
    [Test]
    public void FactsOf_AModel_CarriesTheSequenceCycleRate()
    {
        StudioModelFacts facts = new(_ => StudioModelFactsTests.Header(0));

        ModelFacts read = facts.FactsOf("models/props/x.mdl").ShouldNotBeNull();

        read.SequenceCycleRate.ShouldNotBeNull()(0, []).ShouldBe(1.0f / 0.1f);
    }
}
