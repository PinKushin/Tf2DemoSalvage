using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// The longest a definition's effect can live, drawn throughout — what lets playing decline to rebuild one long finished
/// (finding 84): the last emission, plus the longest particle lifetime, plus the no-draw time.
/// </summary>
[TestFixture]
public sealed class ParticleMaximumLifeTests
{
    [Test]
    public void MaximumLife_AnEmitterForTwoSecondsWithHalfSecondParticles_IsTwoAndAHalfPlusTheSleep()
    {
        ParticleEffect.MaximumLife(Timed(2d), null).ShouldBe(2d + 0.5d + 8d, 1e-6);
    }

    [Test]
    public void MaximumLife_AnEmitterForEver_IsUnbounded()
    {
        ParticleEffect.MaximumLife(Timed(0d), null).ShouldBe(double.PositiveInfinity);
    }

    [Test]
    public void MaximumLife_AChild_BoundsByTheLongerAndAMissingChildIsUnbounded()
    {
        ParticleSystem child = Timed(5d) with { Name = "test_child" };
        ParticleSystem parent = Timed(2d) with { Children = ["test_child"] };

        ParticleEffect.MaximumLife(parent, new Dictionary<string, ParticleSystem>(StringComparer.Ordinal) { ["test_child"] = child })
            .ShouldBe(5d + 0.5d + 8d + 8d, 1e-6, "the child's own life and sleep, then the parent's sleep: an upper bound");
        ParticleEffect.MaximumLife(parent, null).ShouldBe(double.PositiveInfinity);
    }

    /// <remarks>
    /// **`Lifetime Random` mirrored exactly** (`ParticleSystems`, `C_INIT_RandomLifeTime`): both bounds default to 0 (its unpack
    /// table, B971), whatever life an earlier initializer gave, and the draw lies between the two either way round.
    /// </remarks>
    [Test]
    public void MaximumLife_LifetimeRandomDefaults_AreThoseTheInitializerReads()
    {
        ParticleEffect.MaximumLife(WithLifetime(("lifetime_min", 3d)), null).ShouldBe(2d + 3d + 8d, 1e-6, "no max: from 3 down to 0");
        ParticleEffect.MaximumLife(WithLifetime(("lifetime_min", 4d), ("lifetime_max", 2d)), null)
            .ShouldBe(2d + 4d + 8d, 1e-6, "max below min: the larger bounds the draw");
        ParticleEffect.MaximumLife(WithLifetime(), null).ShouldBe(2d + 0d + 8d, 1e-6, "no keys: a life of 0");
    }

    /// <remarks>`C_INIT_SequenceLifeTime` answers `InitMultipleOverride` with true, so it runs after `Lifetime Random` wherever it is declared (B1072).</remarks>
    [Test]
    public void MaximumLife_LifetimeFromSequenceBeforeLifetimeRandom_IsTheSequences()
    {
        ParticleSystem flame = Timed(2d) with
        {
            Initializers =
            [
                new ParticleFunction("Lifetime From Sequence", "seq", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["Frames Per Second"] = new(DmxAttributeType.Real, 10d),
                }),
                new ParticleFunction("Lifetime Random", "life", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            ],
        };
        IReadOnlyList<SheetSequence> sheet = [new SheetSequence(0, false, 0f, [VtfSheet.Whole with { Duration = 50f }])];

        ParticleEffect.MaximumLife(flame, null, _ => sheet).ShouldBe(2d + 5d + 8d, 1e-6);
    }

    /// <remarks>
    /// **Every lifetime writer ParticleSystems runs is bounded or called unbounded** (review): `move particles between 2
    /// control points` sets the life to distance over speed, and `remap initial scalar` can write the life (field 1), so
    /// neither can be bounded from the definition. An initializer the viewer does not run writes no lifetime here.
    /// </remarks>
    [Test]
    public void MaximumLife_LifetimeWritersWithoutABound_AreUnboundedAndOthersAreNot()
    {
        ParticleEffect.MaximumLife(Initialized("Move Particles Between 2 Control Points"), null).ShouldBe(double.PositiveInfinity);
        ParticleEffect.MaximumLife(Initialized("Remap Initial Scalar", ("output field", 1d)), null).ShouldBe(double.PositiveInfinity);
        ParticleEffect.MaximumLife(Initialized("Remap Initial Scalar", ("output field", 3d)), null)
            .ShouldBe(2d + 0.5d + 8d, 1e-6, "the control: remapping the radius leaves the life bounded");
    }

    private static ParticleSystem WithLifetime(params (string Key, double Value)[] keys)
    {
        Dictionary<string, DmxValue> parameters = new(StringComparer.Ordinal);

        foreach ((string key, double value) in keys)
        {
            parameters[key] = new DmxValue(DmxAttributeType.Real, value);
        }

        return Timed(2d) with { Initializers = [new ParticleFunction("Lifetime Random", "life", parameters)] };
    }

    private static ParticleSystem Initialized(string function, params (string Key, double Value)[] keys)
    {
        Dictionary<string, DmxValue> parameters = new(StringComparer.Ordinal);

        foreach ((string key, double value) in keys)
        {
            parameters[key] = new DmxValue(DmxAttributeType.Real, value);
        }

        return Timed(2d) with { Initializers = [.. Timed(2d).Initializers, new ParticleFunction(function, "it", parameters)] };
    }

    /// <remarks>
    /// **`Lifetime From Sequence` is bounded by the sheet** (`C_INIT_SequenceLifeTime`): a particle's life is its sequence's
    /// span over "Frames Per Second", or 1 when the span is zero. `rocketjump_flame` uses it, and treating it as unbounded
    /// kept every past rocket-jump smoke buildable — the stall stayed (finding 84). Without a sheet the initializer does
    /// nothing and the earlier lifetime stands.
    /// </remarks>
    [Test]
    public void MaximumLife_LifetimeFromSequence_IsTheLongestSpanOverTheRate()
    {
        ParticleSystem flame = Timed(2d) with
        {
            Initializers =
            [
                .. Timed(2d).Initializers,
                new ParticleFunction("Lifetime From Sequence", "seq", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["Frames Per Second"] = new(DmxAttributeType.Real, 10d),
                }),
            ],
        };
        IReadOnlyList<SheetSequence> sheet =
            [new SheetSequence(0, false, 0f, [VtfSheet.Whole with { Duration = 30f }]), new SheetSequence(1, false, 0f, [VtfSheet.Whole with { Duration = 12f }])];

        ParticleEffect.MaximumLife(flame, null, _ => sheet).ShouldBe(2d + 3d + 8d, 1e-6, "30 frames at 10 a second");
        ParticleEffect.MaximumLife(flame, null, _ => null).ShouldBe(2d + 0.5d + 8d, 1e-6, "no sheet: the random lifetime stands");
    }

    /// <summary>
    /// **A child starts after its own delay plus every delay above it** (B564): its clock begins at minus both, and it
    /// advances only while the parent simulates, which the parent does once its own clock has crossed zero.
    /// </summary>
    [Test]
    public void MaximumLife_DelayedChildren_StartAfterTheirOwnDelayPlusTheirParents()
    {
        ParticleSystem grandchild = Timed(4d) with { Name = "grandchild" };
        ParticleSystem child = Timed(1d) with { Name = "child", Children = [new ParticleChild("grandchild", 0.25f)] };
        ParticleSystem parent = Timed(1d) with { Name = "parent", Children = [new ParticleChild("child", 0.5f)] };
        Dictionary<string, ParticleSystem> others = new(StringComparer.OrdinalIgnoreCase)
        {
            ["grandchild"] = grandchild,
            ["child"] = child,
        };

        // The grandchild's clock is −0.75 and stands until the child starts at 0.5, so it starts at 1.25 and lives 4 + 0.5;
        // each level's own sleep is added as MaximumLife already adds it.
        double sleeps = ParticleEffect.SleepAfter(grandchild) + ParticleEffect.SleepAfter(child) + ParticleEffect.SleepAfter(parent);

        ParticleEffect.MaximumLife(parent, others).ShouldBe(1.25d + 4.5d + sleeps, 1e-6);
    }

    /// <summary>A function with a window of its own runs when that says, so neither a killer nor an emitter with one bounds the life (B971).</summary>
    [Test]
    public void MaximumLife_AKillerOrEmitterWithAWindow_IsUnbounded()
    {
        ParticleSystem system = Timed(2d);
        ParticleFunction decay = Operator("Lifespan Decay", "operator start fadein", 5d);

        ParticleEffect.MaximumLife(system with { Operators = [Operator("Lifespan Decay")] }, null).ShouldBeLessThan(double.PositiveInfinity, "the control");
        ParticleEffect.MaximumLife(system with { Operators = [decay] }, null).ShouldBe(double.PositiveInfinity);
        ParticleEffect.MaximumLife(
            system with
            {
                Operators = [Operator("Lifespan Decay")],
                Emitters = [Operator("emit_instantaneously", "operator start fadein", 5d)],
            },
            null).ShouldBe(double.PositiveInfinity);
    }

    private static ParticleFunction Operator(string function, string? key = null, double value = 0d)
    {
        Dictionary<string, DmxValue> parameters = new(StringComparer.Ordinal);
        if (key is not null)
        {
            parameters[key] = new DmxValue(DmxAttributeType.Whole, value);
        }

        return new ParticleFunction(function, "it", parameters);
    }

    /// <remarks>
    /// The engine kills no particle for its age (B557 row 3): only `C_OP_Decay` and `C_OP_FadeAndKill` take every one at its
    /// lifetime. The other killers take those meeting a condition, so nothing bounds a particle that never does.
    /// </remarks>
    [TestCase("Lifespan Decay", true)]
    [TestCase("Alpha Fade and Decay", true)]
    [TestCase("Cull when crossing plane", false)]
    [TestCase("Cull Random", false)]
    [TestCase("Cull relative to model", false)]
    [TestCase(null, false, TestName = "MaximumLife_NoKiller_IsUnbounded")]
    public void MaximumLife_ByWhatKills_IsBoundedOnlyWhereEveryParticleDies(string? killer, bool bounded)
    {
        double bound = bounded ? 2d + 0.5d + 8d : double.PositiveInfinity;
        ParticleSystem system = Timed(2d) with { Operators = killer is null ? [] : [Operator(killer)] };

        ParticleEffect.MaximumLife(system, null).ShouldBe(bound);

        // A child's particles are no more bounded than its parent's, and a parent that makes none needs no killer.
        ParticleSystem parent = Timed(2d) with { Emitters = [], Operators = [], Children = ["test_child"] };
        ParticleEffect.MaximumLife(parent, new Dictionary<string, ParticleSystem>(StringComparer.Ordinal) { ["test_child"] = system })
            .ShouldBe(bound + 8d);
    }

    [TestCase("Remap Scalar", "output field", 1d, false)]
    [TestCase("Remap Scalar", "output field", 3d, true)]
    [TestCase("Oscillate Scalar", "oscillation field", 1d, false)]
    [TestCase("Oscillate Scalar", "oscillation field", 8d, false, TestName = "MaximumLife_AnOperatorWritingTheBirth_IsUnbounded")]
    [TestCase("Oscillate Scalar", "oscillation field", 7d, true)]
    public void MaximumLife_AnOperatorWritingTheLife_IsUnbounded(string function, string key, double field, bool bounded) =>
        ParticleEffect.MaximumLife(Timed(2d) with { Operators = [Operator("Lifespan Decay"), Operator(function, key, field)] }, null)
            .ShouldBe(bounded ? 2d + 0.5d + 8d : double.PositiveInfinity);

    [TestCase(20d, 1d, false)]
    [TestCase(20d, 20d, true)]
    [TestCase(20d, -1d, true)]
    [TestCase(null, 99d, false, TestName = "MaximumLife_ABurstOfTheDefaultHundred_IsCappedBelowIt")]
    public void MaximumLife_ABurstCappedPerFrame_IsUnboundedWhereItTakesSeveral(double? count, double cap, bool bounded)
    {
        ParticleFunction burst = Operator("emit_instantaneously", "maximum emission per frame", cap);
        if (count is { } stated)
        {
            ((Dictionary<string, DmxValue>)burst.Parameters)["num_to_emit"] = new DmxValue(DmxAttributeType.Whole, stated);
        }

        ParticleEffect.MaximumLife(Timed(2d) with { Emitters = [burst] }, null).ShouldBe(bounded ? 0.5d + 8d : double.PositiveInfinity);
    }

    private static ParticleSystem Timed(double duration) => new(
        Name: "test_timed",
        Emitters:
        [
            new ParticleFunction("emit_continuously", "emitter", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["emission_rate"] = new(DmxAttributeType.Real, 10d),
                ["emission_duration"] = new(DmxAttributeType.Real, duration),
            }),
        ],
        Initializers:
        [
            new ParticleFunction("Lifetime Random", "life", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["lifetime_min"] = new(DmxAttributeType.Real, 0.25d),
                ["lifetime_max"] = new(DmxAttributeType.Real, 0.5d),
            }),
        ],
        Operators: [Operator("Lifespan Decay")],
        Renderers: [],
        Children: [],
        Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal));
}
