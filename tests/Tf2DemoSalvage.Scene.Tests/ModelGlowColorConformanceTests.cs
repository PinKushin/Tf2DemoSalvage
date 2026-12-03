using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The tint on a crit-boosted, hyped or buffed player's weapon — <c>CProxyModelGlowColor::OnBind</c> (B903).</summary>
/// <remarks>
/// <code>
/// // c_tf_player.cpp:1985-2121, ModelGlowColor; default [1 1 1]
/// IHasOwner *pOwnerInterface = dynamic_cast&lt; IHasOwner* &gt;( pEntity );   // a TF weapon, a view model, their attachment models
/// if ( pOwnerInterface ) pPlayer = ToTFPlayer( pOwnerInterface-&gt;GetOwnerViaInterface() );
/// if ( pPlayer ) {
///   if ( IsCritBoosted() ) { if ( !InCond( TF_COND_DISGUISED ) || IsLocalPlayer() ) vResult = RED ? (80,8,5) : (5,20,80); }
///   else if ( IsHypeBuffed() ) vResult = (50,2,48);                                     // TF_COND_SODAPOPPER_HYPE, 36
///   else if ( InCond( TF_COND_OFFENSEBUFF ) || InCond( TF_COND_ENERGY_BUFF ) )        // 16, 19
///     vResult = RED ? (226,150,62) : (29,202,135);
///   else /* shield charge or next melee crit: MAX( colour * flGlow, 1 ) */ }
/// </code>
/// **The charge glow is white for everyone but the local player.** Its ramp reads `m_flChargeMeter` and
/// `m_flLastNoChargeTime`, and the client runs `UpdateChargeMeter` for the local player alone
/// (`tf_player_shared.cpp:3110-3119`): for anyone else `m_flLastNoChargeTime` stays at its start, every `flGlow` is 0 once
/// curtime passes 1.8 s, and `MAX( 5 * 0, 1 )` is 1 in every lane. A disguised non-local spy's crit tint is white too:
/// the guard skips the assignment and leaves the default.
///
/// The result is a MULTIPLIER: the weapon VMTs copy `$glowcolor` into `$selfillumtint` and `$color2` with `Equals`
/// (`c_minigun.vmt`), so (5,20,80) is a twentyfold-to-eightyfold brightening, not a 0-255 colour.
/// </remarks>
public sealed class ModelGlowColorConformanceTests
{
    private const int Red = 2;
    private const int Blue = 3;

    private static PlayerConditions With(params int[] conditions)
    {
        int[] words = new int[5];

        foreach (int condition in conditions)
        {
            words[condition / 32] |= unchecked((int)(1u << (condition % 32)));
        }

        return new PlayerConditions(words[0], words[1], words[2], words[3], words[4]);
    }

    /// <summary>The proxy's result as the chain takes it: null is white.</summary>
    private static (float Red, float Green, float Blue) Glow(ScenePlayer? owner, bool isLocal) =>
        MaterialProxies.ModelGlowColor(owner, isLocal)?.Multiplier ?? (1f, 1f, 1f);

    private static ScenePlayer Player(int team, params int[] conditions) =>
        new(3, 0f, 0f, 0f, team, 300, 5, Conditions: With(conditions));

    [TestCase(11)]
    [TestCase(33)]
    [TestCase(34)]
    [TestCase(35)]
    [TestCase(37)]
    [TestCase(38)]
    [TestCase(39)]
    [TestCase(40)]
    [TestCase(56)]
    [TestCase(105)]
    public void ModelGlowColor_EachCritBoostCondition_IsTheTeamsCritTint(int condition)
    {
        Glow(Player(Red, condition), isLocal: false).ShouldBe((80f, 8f, 5f));
        Glow(Player(Blue, condition), isLocal: false).ShouldBe((5f, 20f, 80f));
    }

    /// <remarks>Not `IsCritBoosted`: the energy buff is in the buff branch, the sniper's rage crits in none.</remarks>
    [TestCase(46)]
    [TestCase(44)]
    [TestCase(12)]
    public void ModelGlowColor_AConditionOutsideEveryBranch_IsWhite(int condition)
    {
        Glow(Player(Blue, condition), isLocal: false).ShouldBe((1f, 1f, 1f));
    }

    [Test]
    public void ModelGlowColor_ADisguisedCritBoostedPlayer_IsWhiteUnlessLocal()
    {
        Glow(Player(Blue, 11, PlayerConditions.Disguised), isLocal: false).ShouldBe((1f, 1f, 1f));
        Glow(Player(Blue, 11, PlayerConditions.Disguised), isLocal: true).ShouldBe((5f, 20f, 80f));
    }

    [Test]
    public void ModelGlowColor_Hyped_IsPurpleWhateverTheTeam()
    {
        Glow(Player(Red, 36), isLocal: false).ShouldBe((50f, 2f, 48f));
        Glow(Player(Blue, 36), isLocal: false).ShouldBe((50f, 2f, 48f));
    }

    [TestCase(16)]
    [TestCase(19)]
    public void ModelGlowColor_Buffed_IsTheTeamsBuffTint(int condition)
    {
        Glow(Player(Red, condition), isLocal: false).ShouldBe((226f, 150f, 62f));
        Glow(Player(Blue, condition), isLocal: false).ShouldBe((29f, 202f, 135f));
    }

    /// <remarks>The order of the branches: crits before hype before the buffs.</remarks>
    [Test]
    public void ModelGlowColor_CritBoostedHypedAndBuffed_IsTheCritTint()
    {
        Glow(Player(Red, 11, 36, 16), isLocal: false).ShouldBe((80f, 8f, 5f));
        Glow(Player(Red, 36, 16), isLocal: false).ShouldBe((50f, 2f, 48f));
    }

    /// <remarks>A disguised crit-boosted spy who is also buffed stays white: the crit branch is taken and assigns nothing.</remarks>
    [Test]
    public void ModelGlowColor_ADisguisedCritBoostedBuffedPlayer_IsWhite()
    {
        Glow(Player(Red, 11, 16, PlayerConditions.Disguised), isLocal: false).ShouldBe((1f, 1f, 1f));
    }

    [Test]
    public void ModelGlowColor_ShieldChargingNonLocalPlayer_IsWhite()
    {
        Glow(Player(Red, 17), isLocal: false).ShouldBe((1f, 1f, 1f));
    }

    [Test]
    public void ModelGlowColor_NoOwner_IsWhite()
    {
        Glow(null, isLocal: false).ShouldBe((1f, 1f, 1f));
    }
}
