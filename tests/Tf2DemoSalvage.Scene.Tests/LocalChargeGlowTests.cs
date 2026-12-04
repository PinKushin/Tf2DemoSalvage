using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The local player's charge-glow cool-down, replayed from recorded ticks (B903).</summary>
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
/// A charge on ticks 100 to 200 at 0.015 s a tick, a packet every tick. `UpdateChargeMeter` runs in `OnPreDataChanged`, on
/// the player as the previous packet left him at this packet's curtime (`tf_player_shared.cpp:1426-1430`), so
/// `m_flLastNoChargeTime` freezes at tick 201's curtime — the first packet without the charge — once the glow holds.
/// </remarks>
public sealed class LocalChargeGlowTests
{
    private const float Interval = 0.015f;
    private const int Demoman = 4;

    private static PlayerConditions With(params int[] conditions)
    {
        int bits = 0;

        foreach (int condition in conditions)
        {
            bits |= 1 << condition;
        }

        return new PlayerConditions(bits, 0, 0, 0, 0);
    }

    /// <summary>A demoman who charged on ticks 100-200, owed a melee crit from 201 to <paramref name="meleeCritUntil"/>, and crit-boosted on <paramref name="critAt"/>.</summary>
    private static ScenePlayer? Recorded(int tick, int meleeCritUntil = 0, int critAt = -1, int playerClass = Demoman)
    {
        bool charging = tick is >= 100 and <= 200;
        int[] conditions = (charging, tick == critAt) switch
        {
            (true, _) => [PlayerConditions.ShieldCharge],
            (false, true) => [11],
            _ => [],
        };

        return new ScenePlayer(1, 0f, 0f, 0f, 2, 175, playerClass, Conditions: With(conditions))
        {
            ChargeMeter = tick < 100 ? 100f : 50f,
            NextMeleeCrit = tick > 200 && tick <= meleeCritUntil ? 2 : 0,
        };
    }

    private static float? At(double tick, int meleeCritUntil = 0, int critAt = -1, int playerClass = Demoman) =>
        new LocalChargeGlow().At(
            tick,
            at => Recorded(at, meleeCritUntil, critAt, playerClass),
            at => (float)(at * Interval),
            at => (float)(at * Interval));

    /// <remarks>
    /// `UpdateChargeMeter` writes on the packet, at its server curtime; the proxy binds at the frame's, which trails a slam by
    /// its lag. A frame clock five ticks behind: the fade at 211 is `1 - (206 - 201) · 0.015 / 0.3`, not the one-clock 0.5 —
    /// the control.
    /// </remarks>
    [TestCase(5, 0.75f)]
    [TestCase(0, 0.5f)]
    public void At_AFrameClockBehindTheServers_BindsOnTheFramesCurtime(int lag, float expected) =>
        new LocalChargeGlow().At(211, at => Recorded(at), at => (float)(at * Interval), at => (float)((at - lag) * Interval))!
            .Value.ShouldBe(expected, 1e-4f);

    /// <remarks>
    /// The fade outlasts 21 demo ticks when the frame clock trails (B903 re-review): five ticks behind, the bind at 222 reads
    /// `1 - (217 - 201) · 0.015 / 0.3` = 0.2, where a 21-tick quiet count called it out.
    /// </remarks>
    [Test]
    public void At_TwentyOneTicksQuietBehindALaggingFrameClock_IsStillTheFade() =>
        AtTwentyOneQuiet(lag: 5)!.Value.ShouldBe(0.2f, 1e-4f);

    /// <remarks>
    /// The control: with no lag 221's bind reads 0.3 s, which in floats falls just short and leaves a sliver of fade, so 222
    /// is the bind that reads nothing and clears it — 0, not none.
    /// </remarks>
    [Test]
    public void At_TwentyOneTicksQuietOnOneClock_IsTheClearingBind() => AtTwentyOneQuiet(lag: 0).ShouldBe(0f);

    private static float? AtTwentyOneQuiet(int lag) =>
        new LocalChargeGlow().At(222, at => Recorded(at), at => (float)(at * Interval), at => (float)((at - lag) * Interval));

    /// <remarks>
    /// A server pause from tick 205 holds both clocks (`CL_ReadPackets`; B880 review 13), and the fade with them: at 400,
    /// deep in the pause, it is still `1 - (205 - 201) · 0.015 / 0.3` = 0.8. A count of demo ticks called it out.
    /// </remarks>
    [Test]
    public void At_DeepInAServerPauseJustAfterTheCharge_HoldsTheFade() =>
        new LocalChargeGlow().At(
                400,
                at => Recorded(at),
                at => (float)(Math.Min(at, 205) * Interval),
                at => (float)(Math.Min(at, 205) * Interval))!
            .Value.ShouldBe(0.8f, 1e-4f);

    /// <remarks>
    /// Packets on even ticks only: the charge's last tick, 200, is a packet, and the first packet read without it is 202,
    /// whose think still sees 200's charge — `m_flLastNoChargeTime` is 202's curtime, and the fade at 212 is a half. On the
    /// state after the packet's data it would be 200's, 0.4.
    /// </remarks>
    [Test]
    public void At_PacketsOnEvenTicksOnly_WritesOnThePacketWithThePreviousPacketsState() =>
        new LocalChargeGlow().At(
                212,
                at => Recorded(at - (at % 2)),
                at => ((int)at - ((int)at % 2)) * Interval,
                at => (float)(at * Interval))!
            .Value.ShouldBe(0.5f, 1e-4f);

    [Test]
    public void At_WhileCharging_IsNoCoolDown() => At(150).ShouldBeNull();

    /// <remarks>
    /// A charge on the recording's first tick, quiet after: the walk back meets it, so the replay runs from tick 0. Tick 1's packet still sees the charge and writes its curtime, so tick 2's fade is `1 - 0.015 / 0.3`, not the rest
    /// answer.
    /// </remarks>
    [Test]
    public void At_TwoTicksAfterAChargeOnTickZero_IsTheFade() =>
        new LocalChargeGlow().At(
                2,
                at => new ScenePlayer(1, 0f, 0f, 0f, 2, 175, Demoman, Conditions: at == 0 ? With(PlayerConditions.ShieldCharge) : default)
                {
                    ChargeMeter = 50f,
                },
                at => (float)(at * Interval),
                at => (float)(at * Interval))!
            .Value.ShouldBe(0.95f, 1e-4f);

    /// <remarks>1.65 s after the charge: `1 - (1.65 - 1.5) / 0.3`.</remarks>
    [Test]
    public void At_AMeleeCritOwed1Point65SecondsAfterTheCharge_IsAHalf() =>
        At(311, meleeCritUntil: 400)!.Value.ShouldBe(0.5f, 1e-4f);

    /// <remarks>`MIN` caps only from above, so the glow is above one for the first 1.5 s: 0.15 s after, `1 + 1.35 / 0.3`.</remarks>
    [Test]
    public void At_AMeleeCritOwedJustAfterTheCharge_IsAboveOne() =>
        At(211, meleeCritUntil: 400)!.Value.ShouldBe(5.5f, 1e-3f);

    /// <remarks>No melee crit: the `m_bChargeGlowing` fade, 0.15 s of 0.3.</remarks>
    [Test]
    public void At_TheFadeHalfWayAfterTheCharge_IsAHalf() => At(211)!.Value.ShouldBe(0.5f, 1e-4f);

    [Test]
    public void At_TheFadeRunOut_IsZeroAndThenNone()
    {
        At(221)!.Value.ShouldBe(0f, 1e-4f);
        At(260).ShouldBeNull();
    }

    /// <remarks>A crit on tick 205 takes the crit branch, which clears `m_bChargeGlowing`; the fade never resumes.</remarks>
    [Test]
    public void At_ACritBoostDuringTheFade_EndsIt() => At(210, critAt: 205).ShouldBeNull();

    [Test]
    public void At_NotADemoman_IsNone() => At(310, meleeCritUntil: 400, playerClass: 3).ShouldBeNull();

    /// <remarks>A melee crit owed for 9 s: the replay walks back to the quiet run before the charge, and the glow has run out.</remarks>
    [Test]
    public void At_AMeleeCritOwedLongAfterTheCharge_IsZero() =>
        At(800, meleeCritUntil: 900)!.Value.ShouldBe(0f, 1e-4f);

    /// <remarks>
    /// A one-tick charge on 100, quiet before and after: the walk back must start the replay AT the charge, whose bind sets
    /// `m_bChargeGlowing`; the fade at 105 is `1 - (105 - 101) · 0.015 / 0.3` = 0.8. Started after it, the glow is lost.
    /// </remarks>
    [Test]
    public void At_AOneTickCharge_StartsTheReplayAtIt() =>
        new LocalChargeGlow().At(
                105,
                at => new ScenePlayer(1, 0f, 0f, 0f, 2, 175, Demoman, Conditions: at == 100 ? With(PlayerConditions.ShieldCharge) : default)
                {
                    ChargeMeter = 50f,
                },
                at => (float)(at * Interval),
                at => (float)(at * Interval))!
            .Value.ShouldBe(0.8f, 1e-4f);

    /// <remarks>
    /// Not recorded from 201 to 300 (B903 fourth review, Fable): no bind there, so nothing clears `m_bChargeGlowing`, and the
    /// first bind back, at 301, is the fade branch at nothing — 0, not none. A run ending where he is not recorded cannot be
    /// the one the walk back stops on.
    /// </remarks>
    [Test]
    public void At_TheFirstBindAfterARunNotRecorded_IsTheFadeAtNothing() =>
        new LocalChargeGlow().At(301, at => at is > 200 and <= 300 ? null : Recorded(at), at => (float)(at * Interval), at => (float)(at * Interval))
            .ShouldBe(0f);

    /// <remarks>
    /// **Stepped is replayed** (D270): one instance shown every tick from 0 to 450, through a charge, an owed melee crit and
    /// its fade, a lagging frame clock and a server pause, answers what a fresh one replaying to each tick answers.
    /// </remarks>
    [Test]
    public void At_SteppedTickByTick_AnswersWhatAReplayAnswers()
    {
        LocalChargeGlow stepped = new();
        List<int> differ = [];

        for (int tick = 0; tick <= 450; tick++)
        {
            float? kept = stepped.At(tick, Moving, Packet, Frame);
            float? replayed = new LocalChargeGlow().At(tick, Moving, Packet, Frame);

            // The same bits: both run the same arithmetic on the same ticks.
            if (!kept.Equals(replayed))
            {
                differ.Add(tick);
            }
        }

        differ.ShouldBeEmpty();

        static ScenePlayer? Moving(int at) => Recorded(at, meleeCritUntil: 260);
        static float Packet(double at) => (float)(Math.Min(at, 380) * Interval);
        static float Frame(double at) => (float)((Math.Min(at, 380) - 4) * Interval);
    }

    /// <remarks>
    /// **Every way into the kept state** (B903 fifth review): strides of seven, a jump back, a jump past a second, a step back
    /// of one, and an active-weapon rule swapped and swapped back on one instance answer what a fresh one answers at each.
    /// A rule kept across the swap leaves 204's crit clearing the glow that 205 still shows.
    /// </remarks>
    [Test]
    public void At_JumpsStridesAndARuleSwapOnOneInstance_AnswerWhatAReplayAnswers()
    {
        Func<ScenePlayer, bool> none = _ => false;
        Func<ScenePlayer, bool> all = _ => true;
        List<(int Tick, Func<ScenePlayer, bool> Crits)> frames = [];

        for (int tick = 0; tick <= 210; tick += 7)
        {
            frames.Add((tick, none));
        }

        frames.AddRange([(150, none), (205, none), (206, none), (300, none), (203, none), (204, all), (205, none), (206, none)]);

        LocalChargeGlow kept = new();
        List<int> differ = [];

        foreach ((int tick, Func<ScenePlayer, bool> crits) in frames)
        {
            float? answer = kept.At(tick, Moving, Packet, Frame, crits);

            if (!answer.Equals(new LocalChargeGlow().At(tick, Moving, Packet, Frame, crits)))
            {
                differ.Add(tick);
            }
        }

        differ.ShouldBeEmpty();

        static ScenePlayer? Moving(int at) => Recorded(at, meleeCritUntil: 260);
        static float Packet(double at) => (float)(at * Interval);
        static float Frame(double at) => (float)((at - 2) * Interval);
    }

    /// <remarks>
    /// **A pause costs a frame no walk** (B903 fourth review): shown tick by tick through a pause from 205, each frame looks up
    /// the player a bounded number of times — replaying from the charge every frame looked him up the pause's length.
    /// </remarks>
    [Test]
    public void At_SteppedThroughAServerPause_LooksUpAFewTicksAFrame()
    {
        LocalChargeGlow stepped = new();
        int lookups = 0;

        stepped.At(299, Counted, Held, Held);
        lookups = 0;

        for (int tick = 300; tick < 400; tick++)
        {
            stepped.At(tick, Counted, Held, Held);
        }

        // Each frame: the shown tick and the one tick stepped past.
        lookups.ShouldBe(200);

        ScenePlayer? Counted(int at)
        {
            lookups++;

            return Recorded(at);
        }

        static float Held(double at) => (float)(Math.Min(at, 205) * Interval);
    }
}
