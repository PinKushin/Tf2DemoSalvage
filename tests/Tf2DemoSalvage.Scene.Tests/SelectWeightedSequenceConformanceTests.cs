using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// D233: a player's main sequence is picked the way the engine picks it — at random by weight, once per activity
/// change, then held.
/// </summary>
/// <remarks>
/// <code>
/// int animDesired = SelectWeightedSequence( TranslateActivity( idealActivity ) );
/// if ( GetSequenceActivity( GetSequence() ) == GetSequenceActivity( animDesired ) ) return;
/// </code>
/// `multiplayer_animstate.cpp:1170-1172` rolls every frame and keeps the roll only when the activity changed.
/// The roll is `CActivityToSequenceMapping::SelectWeightedSequence` (`animation.cpp:277-335`): the current
/// sequence is kept when it answers to the activity with a NEGATIVE `actweight` (`:291-297`), otherwise
/// `RandomInt( 0, totalWeight - 1 )` walks the tuples, each weighing `iabs(actweight)` with 0 raised to 1
/// (`studio.cpp:1822-1829`).
///
/// **The one addition is the seed**: the engine's `RandomInt` differs per client run, a viewer that seeks must
/// show the same pick at the same tick, so ours comes from (entity, activity, the tick it began). It changes which
/// random value comes up, never the distribution.
/// </remarks>
[TestFixture]
public sealed class SelectWeightedSequenceConformanceTests
{
    /// <summary>`animation.cpp:329-335`: the random value walks the cumulative weights; 0 counts as 1.</summary>
    [TestCase(0u, 0)]
    [TestCase(1u, 1)]
    [TestCase(3u, 1)]
    [TestCase(4u, 3)]
    [TestCase(5u, 0)]
    public void SelectWeightedSequence_RandomValue_LandsInItsWeightSlot(uint random, int expected)
    {
        // Weights 1, 3, (other activity), 0 → total 5: slots [0], [1,2,3], [4]; 5 wraps to 0.
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithWeights(("ACT_A", 1), ("act_a", -3), ("ACT_B", 9), ("ACT_A", 0));

        model.SelectWeightedSequence("ACT_A", current: -1, random).ShouldBe(expected);
    }

    /// <summary>`animation.cpp:291-297`: the current sequence stays when it answers to the activity with a negative weight.</summary>
    [Test]
    public void SelectWeightedSequence_CurrentOfTheActivityWithNegativeWeight_KeepsIt()
    {
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithWeights(("ACT_A", 2), ("ACT_A", -3), ("ACT_B", -1));

        for (uint random = 0; random < 5; random++)
        {
            model.SelectWeightedSequence("ACT_A", current: 1, random).ShouldBe(1);
        }

        // The controls: a positive current rolls, and a negative current of ANOTHER activity rolls.
        model.SelectWeightedSequence("ACT_A", current: 0, 2u).ShouldBe(1);
        model.SelectWeightedSequence("ACT_A", current: 2, 0u).ShouldBe(0);
    }

    /// <summary>
    /// A fuzzed `actweight` of <c>int.MinValue</c>: C's <c>iabs</c> has no positive answer for it (INTERPOLATED, RISKS
    /// B601). It weighs as its mathematical absolute value, 2^31, so it outweighs <c>int.MaxValue</c>.
    /// </summary>
    [Test]
    public void ForActivity_WeightIntMinValue_WeighsAsTwoToThe31() =>
        SyntheticSkinnedModel.WithWeights(("ACT_A", int.MaxValue), ("ACT_A", int.MinValue)).ForActivity("ACT_A").ShouldBe(1);

    /// <summary>
    /// Weights whose sum passes 32 bits: no saturation, so every tuple keeps its slot. Total 2^32: slots
    /// [0, 2^31-2], [2^31-1, 2^32-3], [2^32-2, 2^32-1].
    /// </summary>
    [TestCase(0UL, 0)]
    [TestCase((ulong)int.MaxValue - 1, 0)]
    [TestCase((ulong)int.MaxValue, 1)]
    [TestCase((ulong)uint.MaxValue - 2, 1)]
    [TestCase((ulong)uint.MaxValue - 1, 2)]
    [TestCase((ulong)uint.MaxValue, 2)]
    [TestCase((ulong)uint.MaxValue + 1, 0)]
    public void SelectWeightedSequence_WeightsSumPastIntMax_EveryTupleKeepsItsSlot(ulong random, int expected) =>
        SyntheticSkinnedModel.WithWeights(("ACT_A", int.MaxValue), ("ACT_A", int.MaxValue), ("ACT_A", 2))
            .SelectWeightedSequence("ACT_A", current: -1, random).ShouldBe(expected);

    /// <summary>A total past 2^32 needs a roll wider than 32 bits, or the last tuple's slot cannot come up.</summary>
    [Test]
    public void SelectWeightedSequence_TotalPast32Bits_LastTupleReachable()
    {
        const ulong Total = (3UL * int.MaxValue) + 1;

        SyntheticSkinnedModel.WithWeights(("ACT_A", int.MaxValue), ("ACT_A", int.MaxValue), ("ACT_A", int.MaxValue), ("ACT_A", 1))
            .SelectWeightedSequence("ACT_A", current: -1, Total - 1).ShouldBe(3);
    }

    [Test]
    public void SelectWeightedSequence_ActivityAbsent_IsMinusOne() =>
        SyntheticSkinnedModel.WithWeights(("ACT_A", 1)).SelectWeightedSequence("ACT_B", -1, 0u).ShouldBe(-1);

    /// <summary>Many picks through the seed converge to the weights — the seed must not bias the roll.</summary>
    [Test]
    public void SelectWeightedSequence_ThroughTheSeed_ConvergesToTheWeights()
    {
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithWeights(("ACT_A", 1), ("ACT_A", 3), ("ACT_A", 6));
        int[] counts = new int[3];
        const int Picks = 30000;

        for (int tick = 0; tick < Picks; tick++)
        {
            counts[model.SelectWeightedSequence("ACT_A", -1, PlayerAnimState.ActivityPickSeed(7, "ACT_A", tick))]++;
        }

        ((double)counts[0] / Picks).ShouldBe(0.1, 0.01);
        ((double)counts[1] / Picks).ShouldBe(0.3, 0.01);
        ((double)counts[2] / Picks).ShouldBe(0.6, 0.01);
    }

    [Test]
    public void ActivityPickSeed_SameInputs_SameValueAndNamesCompareIgnoringCase()
    {
        PlayerAnimState.ActivityPickSeed(3, "ACT_A", 100).ShouldBe(PlayerAnimState.ActivityPickSeed(3, "act_a", 100));
        PlayerAnimState.ActivityPickSeed(3, "ACT_A", 100).ShouldNotBe(PlayerAnimState.ActivityPickSeed(3, "ACT_A", 101));
        PlayerAnimState.ActivityPickSeed(3, "ACT_A", 100).ShouldNotBe(PlayerAnimState.ActivityPickSeed(4, "ACT_A", 100));
        PlayerAnimState.ActivityPickSeed(3, "ACT_A", 100).ShouldNotBe(PlayerAnimState.ActivityPickSeed(3, "ACT_B", 100));
    }

    /// <summary>The cached delegate answers for its own model after a `with` copy, and the record still hashes.</summary>
    [Test]
    public void Declares_AfterAWithCopy_AnswersForTheCopyAndHashes()
    {
        PropModels.SkinnedModel first = SyntheticSkinnedModel.WithWeights(("ACT_A", 1));
        first.Declares("ACT_A").ShouldBeTrue();

        PropModels.SkinnedModel other = SyntheticSkinnedModel.WithWeights(("ACT_B", 1));
        PropModels.SkinnedModel copy = first with { Sequences = other.Sequences, Groups = other.Groups };

        copy.Declares("ACT_A").ShouldBeFalse();
        copy.Declares("ACT_B").ShouldBeTrue();
        first.GetHashCode().ShouldBe(first.GetHashCode());
        first.Equals(copy).ShouldBeFalse();
    }
}
