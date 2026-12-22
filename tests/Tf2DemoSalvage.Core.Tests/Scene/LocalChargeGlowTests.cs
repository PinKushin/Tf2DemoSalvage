using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The local player's charge-glow cool-down, stepped a frame at a time (B903).</summary>
/// <remarks>
/// <code>
/// // c_tf_player.cpp:2061-2109
/// if ( InCond( TF_COND_SHIELD_CHARGE ) || GetNextMeleeCrit() != MELEE_NOCRIT ) {
///   flGlow = InCond( TF_COND_SHIELD_CHARGE ) ? ( 100 - GetDemomanChargeMeter() ) / 100
///                                            : 1 - MIN( ( curtime - m_flLastNoChargeTime - 1.5 ) / 0.3, 1 );
///   m_bChargeGlowing = true; }
/// else if ( m_bChargeGlowing ) {
///   flGlow = 1 - MIN( ( curtime - m_flLastNoChargeTime ) / 0.3, 1 );
///   if ( flGlow &lt;= 0 ) m_bChargeGlowing = false; }
/// // tf_player_shared.cpp:6017-6064, UpdateChargeMeter, local demoman only:
/// //   charging: m_flLastNoChargeTime = curtime;   recharging and !m_bChargeGlowing: m_flLastNoChargeTime = curtime;
/// </code>
/// A charge on ticks 100 to 200 at 0.015 s a tick, a packet and a frame every tick. `UpdateChargeMeter` runs in
/// `OnPreDataChanged`, on the player as the previous packet left him at this packet's curtime (`tf_player_shared.cpp:1426-1430`),
/// so `m_flLastNoChargeTime` freezes at tick 201's curtime, the first packet without the charge, once the glow holds.
/// </remarks>
public sealed class LocalChargeGlowTests
{
    private const float Interval = 0.015f;

    /// <summary>
    /// A player who charged on ticks 100-200, owed a melee crit from 201 to <paramref name="meleeCritUntil"/> and crit-boosted
    /// on <paramref name="critAt"/>, stepped from tick 90 to <paramref name="tick"/>.
    /// </summary>
    /// <param name="tick">The frame asked about.</param>
    /// <param name="meleeCritUntil">The last tick of the owed crit.</param>
    /// <param name="critAt">The tick crit-boosted on.</param>
    /// <param name="playerClass">His class.</param>
    /// <param name="lag">How far the frames' clock trails the packets'.</param>
    /// <param name="packetEvery">A packet every so many ticks; frames between keep the player.</param>
    /// <param name="heldFrom">The tick both clocks stand from, as a server pause holds them.</param>
    private static float? At(
        int tick, int meleeCritUntil = 0, int critAt = -1, int playerClass = LocalChargeGlow.Demoman, int lag = 0,
        int packetEvery = 1, int heldFrom = int.MaxValue)
    {
        LocalChargeGlow glow = new();

        for (int at = 90; at <= tick; at++)
        {
            float clock = Math.Min(at, heldFrom) * Interval;

            if (at % packetEvery == 0)
            {
                glow.Think(clock);
            }

            glow.Bind(Recorded(at - (at % packetEvery)), clock - (lag * Interval), weaponCrits: null);
        }

        return glow.Glow;

        ScenePlayer Recorded(int at)
        {
            int conditions = at is >= 100 and <= 200 ? 1 << PlayerConditions.ShieldCharge : 0;
            if (at == critAt)
            {
                conditions = 1 << PlayerConditions.CritBoosted;
            }

            return new ScenePlayer(
                1, 0f, 0f, 0f, 2, 175, playerClass,
                Conditions: new PlayerConditions(conditions, 0, 0, 0, 0))
            {
                ChargeMeter = at < 100 ? 100f : 50f,
                NextMeleeCrit = at > 200 && at <= meleeCritUntil ? 2 : 0,
            };
        }
    }

    [Test]
    public void Glow_WhileCharging_IsNoCoolDown() => At(150).ShouldBeNull();

    /// <remarks>No melee crit: the `m_bChargeGlowing` fade, 0.15 s of 0.3.</remarks>
    [Test]
    public void Glow_TheFadeHalfWayAfterTheCharge_IsAHalf() => At(211)!.Value.ShouldBe(0.5f, 1e-4f);

    /// <remarks>Five ticks behind, the fade at 211 is `1 - (206 - 201) · 0.015 / 0.3`: written on the packet's clock, bound on the frame's.</remarks>
    [Test]
    public void Glow_AFrameClockBehindThePackets_BindsOnTheFramesCurtime() => At(211, lag: 5)!.Value.ShouldBe(0.75f, 1e-4f);

    [Test]
    public void Glow_TheFadeRunOut_IsNone() => At(260).ShouldBeNull();

    /// <remarks>A server pause from tick 205 holds the fade at `1 - (205 - 201) · 0.015 / 0.3`.</remarks>
    [Test]
    public void Glow_DeepInAServerPauseJustAfterTheCharge_HoldsTheFade() => At(400, heldFrom: 205)!.Value.ShouldBe(0.8f, 1e-4f);

    /// <remarks>
    /// Packets on even ticks: the first read without the charge is 202, whose think still sees 200's, so the write is 202's
    /// curtime and the fade at 212 a half. On the state after the packet's data it would be 200's, 0.4.
    /// </remarks>
    [Test]
    public void Glow_PacketsOnEvenTicksOnly_ThinksOnThePreviousPacketsState() => At(212, packetEvery: 2)!.Value.ShouldBe(0.5f, 1e-4f);

    /// <remarks>1.65 s after the charge: `1 - (1.65 - 1.5) / 0.3`.</remarks>
    [Test]
    public void Glow_AMeleeCritOwed1Point65SecondsAfterTheCharge_IsAHalf() => At(311, meleeCritUntil: 400)!.Value.ShouldBe(0.5f, 1e-4f);

    /// <remarks>`MIN` caps only from above, so the glow is above one for the first 1.5 s: 0.15 s after, `1 + 1.35 / 0.3`.</remarks>
    [Test]
    public void Glow_AMeleeCritOwedJustAfterTheCharge_IsAboveOne() => At(211, meleeCritUntil: 400)!.Value.ShouldBe(5.5f, 1e-3f);

    [Test]
    public void Glow_AMeleeCritOwedLongAfterTheCharge_IsZero() => At(800, meleeCritUntil: 900)!.Value.ShouldBe(0f, 1e-4f);

    /// <remarks>A crit on tick 205 takes the crit branch, which clears `m_bChargeGlowing`; the fade never resumes.</remarks>
    [Test]
    public void Glow_ACritBoostDuringTheFade_EndsIt() => At(210, critAt: 205).ShouldBeNull();

    /// <remarks>`UpdateChargeMeter` returns for him, so `m_flLastNoChargeTime` stays 0 and the owed crit's cool-down is long over.</remarks>
    [Test]
    public void Glow_AMeleeCritOwedToNoDemoman_IsZero() => At(211, meleeCritUntil: 400, playerClass: 3)!.Value.ShouldBe(0f, 1e-4f);
}
