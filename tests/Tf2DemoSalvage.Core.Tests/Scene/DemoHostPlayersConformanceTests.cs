using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The host's players (D283 group G): the wire's fields by the one builder the timeline used (D293), with what the client
/// keeps on `C_TFPlayer` stamped as his updates arrive and thought once a frame: `OnAddBurning`'s start time
/// (`tf_player_shared.cpp:7295-7306`, cleared by `OnRemoveBurning`, `:6884`), the overhead icons `OnDataChanged` and
/// `ClientThink` keep (B765), and `UTIL_PlayerByIndex` holding a dormant player at his last place (B725).
/// </summary>
public sealed class DemoHostPlayersConformanceTests
{
    private const float Interval = 0.015f;

    private const int Burning = 1 << PlayerConditions.Burning;

    private const int Soldier = 3;

    /// <summary>`cl_interp 0`, `cl_interp_ratio 0`: no window, so a player stands where his packet put him.</summary>
    private static readonly ClientInterp NoWindow = new(0f, 0f, 66f);

    /// <summary>
    /// `OnAddBurning` stamps `gpGlobals->curtime` when the bit is added, and the proxy reads curtime less that: ten ticks after
    /// the transition at 0.015 s is 0.15 s, twenty is 0.30. Before the transition, no clock (the control).
    /// </summary>
    [Test]
    public void PlayersInto_TicksAfterTheBurnTurnsOn_CountsFromTheTransition()
    {
        using DemoHost host = Host(SyntheticPlayer.DemoOfConditionsOverTicks(
            Interval, (100, 0), (110, Burning), (120, Burning), (130, Burning)));

        (Milliseconds(PlayerAt(host, 100)), Milliseconds(PlayerAt(host, 120)), Milliseconds(PlayerAt(host, 130)))
            .ShouldBe((null, 150, 300), "the transition at 110 starts the clock");
    }

    /// <summary>`OnRemoveBurning` clears the start, so a second burn counts from its own transition, not the first's.</summary>
    [Test]
    public void PlayersInto_ASecondBurnAfterTheFirstEnds_StartsAgain()
    {
        using DemoHost host = Host(SyntheticPlayer.DemoOfConditionsOverTicks(
            Interval, (100, Burning), (110, Burning), (120, 0), (130, Burning), (140, Burning)));

        (Milliseconds(PlayerAt(host, 110)), Milliseconds(PlayerAt(host, 120)), Milliseconds(PlayerAt(host, 140)))
            .ShouldBe((150, null, 150));
    }

    /// <summary>
    /// A player out of the PVS is no drawn player, and is still the client's player at his last place and life (B725); in
    /// the PVS he is a drawn player and no dormant one (the control).
    /// </summary>
    [Test]
    public void DormantPlayersInto_APlayerWhoLeftThePvs_IsHeldAtHisLastOriginAndLife()
    {
        using DemoHost host = Host(SyntheticPlayer.DemoOfGestures(
            Interval,
            SceneTeams.Red,
            Soldier,
            rules: null,
            alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround) { X = 80f },
            new SyntheticPlayer.GestureSnapshot(110, 0f, PlayerActivityState.OnGround) { Dormant = true }));

        (List<ScenePlayer> before, List<SceneDormantPlayer> dormantBefore) = Players(host, 100);
        (before.Single().X, dormantBefore.Count).ShouldBe((80f, 0), "the control: in the PVS he is drawn");

        (List<ScenePlayer> after, List<SceneDormantPlayer> dormant) = Players(host, 110);
        (after.Count, dormant.Single().EntityIndex, dormant.Single().X, dormant.Single().IsAlive).ShouldBe((0, 1, 80f, true));
    }

    /// <summary>
    /// The overhead icons as `OnDataChanged` sets them on the host's player (B765): the recorder's nemesis wears the icon
    /// unless a tournament hides it (`tf_tournament_hide_domination_icons`), as the timeline's do.
    /// </summary>
    /// <param name="tournament">`mp_tournament`.</param>
    /// <param name="hide">`tf_tournament_hide_domination_icons`.</param>
    /// <param name="shown">Whether the icon is up.</param>
    [TestCase("0", "1", true)]
    [TestCase("1", "1", false)]
    public void PlayersInto_ANemesisUnderATournamentSwitch_ShowsTheIconAsGetBoolReads(string tournament, string hide, bool shown)
    {
        using DemoHost host = Host(SyntheticPlayer.DemoOfANemesis(tournament, hide));

        ScenePlayer nemesis = Players(host, 100).Players.Single(player => player.EntityIndex == 2);

        (nemesis.OverheadEffects?.Any(icon => icon.Name == "particle_nemesis_blue") ?? false).ShouldBe(shown);
    }

    private static DemoHost Host(byte[] demo)
    {
        ReadOnlyMemory<byte> file = demo;
        return new DemoHost(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            NoWindow,
            _ => new ClientEntityList(_ => false));
    }

    /// <summary>The host's players at the first frame on <paramref name="tick"/>, one tick a frame.</summary>
    private static (List<ScenePlayer> Players, List<SceneDormantPlayer> Dormant) Players(DemoHost host, int tick)
    {
        for (int frame = 0; frame < 1000 && host.PlaybackTick < tick; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.PlaybackTick.ShouldBe(tick, "the host reached the tick");
        List<ScenePlayer> players = [];
        List<SceneDormantPlayer> dormant = [];
        host.PlayersInto(players);
        host.DormantPlayersInto(dormant);
        return (players, dormant);
    }

    private static ScenePlayer PlayerAt(DemoHost host, int tick) => Players(host, tick).Players.Single();

    /// <summary>The burn clock to the millisecond, or null with none.</summary>
    private static int? Milliseconds(ScenePlayer player) =>
        player.BurningFor is { } seconds ? (int)MathF.Round(seconds * 1000f) : null;
}
