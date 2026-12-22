using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A player condition is one bit of five networked variables, chosen by the condition's number.
/// </summary>
/// <remarks>
/// **`CTFPlayerShared::InCond`, `tf_player_shared.cpp:1209`:**
///
/// <code>
///   bool CTFPlayerShared::InCond( ETFCond eCond ) const
///   {
///       // Old condition system, only used for the first 32 conditions
///       if ( eCond &lt; 32 &amp;&amp; m_ConditionList.InCond( eCond ) )
///           return true;
///
///       CONDITION_VARS( cPlayerCond, eCond );
///       return (cPlayerCond.CondVar() &amp; cPlayerCond.CondBit()) != 0;
///   }
/// </code>
///
/// and `CConditionVars`' constructor (`:1041`) picks the variable by range, subtracting the range's
/// base to get the bit:
///
/// <code>
///   eCond &gt;= 128 -&gt; m_nPlayerCondEx4, bit eCond - 128
///   eCond &gt;=  96 -&gt; m_nPlayerCondEx3, bit eCond -  96
///   eCond &gt;=  64 -&gt; m_nPlayerCondEx2, bit eCond -  64
///   eCond &gt;=  32 -&gt; m_nPlayerCondEx,  bit eCond -  32
///   else            m_nPlayerCond,    bit eCond
/// </code>
///
/// **All five are on the wire and this project read none of them.** `docs/WIRE-COVERAGE.md` reports
/// `DT_TFPlayerShared` at 0 of 66, and the owner's recording carries `m_nPlayerCond` through
/// `m_nPlayerCondEx3` — measured, not assumed.
///
/// **The `m_ConditionList` half is read too (B902).** This file first called it a networked `CUtlVector` of per-condition
/// records and left it out; that was wrong. Its records stay on the server, and what is networked is one word,
/// `_condition_bits`, `SendPropInt( …, MIN( TF_COND_LAST, 32 ), SPROP_UNSIGNED )` in `DT_TFPlayerConditionListExclusive`
/// (`tf_condition.cpp:25-33`), linked from `DT_TFPlayerShared` (`tf_player_shared.cpp:414`). And it is not a second source
/// of the same bits: `AddCond` offers each condition to the list first and sets the bitfield's bit only when the list
/// declines (`tf_player_shared.cpp:1135-1139`), and the list takes `TF_COND_CRITBOOSTED` (`tf_condition.cpp:72-78`) — so
/// crit-boost is ONLY in the list, and a reader of the bitfield alone never saw a crit-boosted player.
///
/// Synthetic (D38): every bit asserted is one the test set.
/// </remarks>
public sealed class PlayerConditionConformanceTests
{
    [Test]
    public void InCond_AConditionBelowThirtyTwo_ReadsTheFirstVariable()
    {
        // TF_COND_DISGUISED is 3 (`tf_shareddefs.h:693`), so bit 3 of m_nPlayerCond.
        PlayerConditions conditions = new(1 << 3, 0, 0, 0, 0);

        conditions.Has(PlayerConditions.Disguised).ShouldBeTrue();
    }

    [Test]
    public void InCond_AConditionInEachRange_ReadsItsOwnVariable()
    {
        // **One per variable, because the ranges are the whole mechanism.** A reader that always
        // used `m_nPlayerCond` would pass a test of condition 3 and fail every condition past 31 —
        // and 31 of the 66 fields in this table live past it.
        new PlayerConditions(0, 1 << 0, 0, 0, 0).Has(32).ShouldBeTrue("cond 32 is bit 0 of Ex");
        new PlayerConditions(0, 0, 1 << 5, 0, 0).Has(69).ShouldBeTrue("cond 69 is bit 5 of Ex2");
        new PlayerConditions(0, 0, 0, 1 << 2, 0).Has(98).ShouldBeTrue("cond 98 is bit 2 of Ex3");
        new PlayerConditions(0, 0, 0, 0, 1 << 7).Has(135).ShouldBeTrue("cond 135 is bit 7 of Ex4");
    }

    [Test]
    public void InCond_ABitSetInTheWrongVariable_IsNotRead()
    {
        // **The control, and it is what makes the ranges mean anything.** Bit 3 set in every
        // variable EXCEPT the first must not answer TF_COND_DISGUISED — otherwise "picks the right
        // variable" and "ors everything together" are the same observation, and a disguised-looking
        // spy would appear whenever any unrelated condition shared a bit number.
        PlayerConditions conditions = new(0, 1 << 3, 1 << 3, 1 << 3, 1 << 3);

        conditions.Has(PlayerConditions.Disguised).ShouldBeFalse();
    }

    [Test]
    public void InCond_AConditionNobodySet_IsAbsent()
    {
        // The other control: an empty set answers no to everything, so a reader returning true
        // unconditionally cannot pass.
        PlayerConditions none = new(0, 0, 0, 0, 0);

        none.Has(PlayerConditions.Disguised).ShouldBeFalse();
        none.Has(32).ShouldBeFalse();
        none.Has(135).ShouldBeFalse();
    }

    [Test]
    public void InCond_TheTopBitOfAVariable_IsRead()
    {
        // **Bit 31, because the variables are 32 bits and this is where a sign error lives.** An
        // implementation using a signed shift or an int where the engine has an unsigned reads this
        // as negative and answers wrongly — the exact family
        // `docs/memory/numeric-decoding-traps.md` records.
        new PlayerConditions(unchecked((int)0x8000_0000), 0, 0, 0, 0).Has(31).ShouldBeTrue();
        new PlayerConditions(0, unchecked((int)0x8000_0000), 0, 0, 0).Has(63).ShouldBeTrue();
    }

    /// <summary>
    /// **A condition the list holds is the player's, read off the decoded demo** (B902): `TF_COND_CRITBOOSTED`, 11, set only
    /// in `_condition_bits` as `AddCond` leaves it, answers crit-boosted; the bitfield's word is zero. Red with the list unread.
    /// </summary>
    [Test]
    public void Conditions_ACritBoostOnlyInTheConditionList_IsCritBoosted()
    {
        PlayerConditions conditions = Decoded(conditions: 0, list: 1 << 11);

        conditions.Has(11).ShouldBeTrue();
    }

    /// <summary>
    /// **The list answers conditions below 32 only** (`InCond`'s `eCond &lt; 32`, `tf_player_shared.cpp:1214`): its bit 11 is
    /// not condition 43, which is bit 11 of `m_nPlayerCondEx`; and a player whose list is empty is in no condition. The
    /// controls for <see cref="Conditions_ACritBoostOnlyInTheConditionList_IsCritBoosted"/>.
    /// </summary>
    [Test]
    public void Conditions_TheListsBits_AnswerOnlyTheFirstWordsConditions()
    {
        Decoded(conditions: 0, list: 1 << 11).Has(43).ShouldBeFalse();
        Decoded(conditions: 0, list: 0).Has(11).ShouldBeFalse();
        Decoded(conditions: 1 << 3, list: 1 << 11).Has(PlayerConditions.Disguised).ShouldBeTrue("the bitfield is still read beside it");
    }

    /// <summary>
    /// What was last read is kept until a property is written (D292), so each tick's own conditions answer: the list alone,
    /// then the bitfield alone, then neither.
    /// </summary>
    [Test]
    public void Conditions_ChangedByALaterUpdate_AreTheLaterOnes()
    {
        PlayedDemo played = PlayedDemo.Build(
            SyntheticPlayer.DemoOfConditionListOverTicks(0.015f, (100, 0, 1 << 11), (101, 1 << 3, 0), (102, 0, 0)));

        new[] { 100, 101, 102 }.Select(tick => played.PlayersAt(tick)[0].Conditions.Cond).ShouldBe([1 << 11, 1 << 3, 0]);
    }

    /// <summary>A forgotten player is in no condition: forgetting writes nothing, so only the count of properties tells it.</summary>
    [Test]
    public void Conditions_AfterForget_AreNone()
    {
        EntityState player = new(1, 0, 0, "CTFPlayer");
        player.Set("DT_TFPlayerShared.m_nPlayerCond", PropertyValue.FromInt(1 << 3));
        player.Conditions().Has(PlayerConditions.Disguised).ShouldBeTrue("the control");

        player.Forget();

        player.Conditions().Has(PlayerConditions.Disguised).ShouldBeFalse();
    }

    /// <summary>The first player's conditions on an authored demo with one snapshot.</summary>
    private static PlayerConditions Decoded(int conditions, int list) =>
        PlayedDemo.Build(SyntheticPlayer.DemoOfConditionListOverTicks(0.015f, (100, conditions, list)))
            .PlayersAt(100)[0].Conditions;

    [TestCase(5)]
    [TestCase(51)]
    [TestCase(52)]
    [TestCase(57)]
    public void IsInvulnerable_EachConditionTheSharedTestNames_IsInvulnerable(int condition)
    {
        // `CTFPlayerShared::IsInvulnerable` (tf_player_shared.cpp): INVULNERABLE, _HIDE_UNLESS_DAMAGED, _USER_BUFF and
        // _CARD_EFFECT.
        With(condition).IsInvulnerable.ShouldBeTrue();
    }

    [TestCase(4)]
    [TestCase(50)]
    [TestCase(53)]
    public void IsInvulnerable_ANeighbouringCondition_IsNot(int condition) =>
        With(condition).IsInvulnerable.ShouldBeFalse();

    [TestCase(4, true)]
    [TestCase(64, true)]
    [TestCase(66, true)]
    [TestCase(65, false)]
    public void IsStealthed_EachConditionTheSharedTestNames_IsStealthed(int condition, bool expected) =>
        With(condition).IsStealthed.ShouldBe(expected);

    /// <summary>A set holding exactly one condition, in whichever of the five words it falls.</summary>
    private static PlayerConditions With(int condition)
    {
        int[] words = new int[5];
        words[condition / 32] = unchecked((int)(1u << (condition % 32)));

        return new PlayerConditions(words[0], words[1], words[2], words[3], words[4]);
    }
}
