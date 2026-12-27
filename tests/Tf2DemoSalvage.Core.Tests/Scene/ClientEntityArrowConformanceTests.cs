using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The arrow family on the client (D283 step 6, group A). `C_TFProjectile_Arrow::OnDataChanged` replaces the rocket's and does
/// not call its base, so neither `C_BaseAnimating`'s `ResetLatched` nor `C_BaseEntity`'s `UpdateVisibility` runs for one; on
/// creation it sets `CLIENT_THINK_ALWAYS` (`c_tf_projectile_arrow.cpp:63-70`), and the healing bolt's and the grappling
/// hook's call it (`:209`, `:215`). `CClientThinkList::PerformThinkFunctions` runs from `SimulateEntities` with no dormancy test
/// (`cdll_client_int.cpp:2005`, `client_thinklist.cpp:186-220`, `:266-300`). The arrow's `ClientThink`
/// (`c_tf_projectile_arrow.cpp:98-140`) checks for a near miss every 0.05 s until one is settled, and hides a dormant arrow
/// with `EF_NODRAW`; `CheckNearMiss` (`:146-158`) settles a stationary arrow without stopping the think, and stops it when
/// `UTIL_BPerformNearMiss` returns true (`cdll_util.cpp:1327-1378`). The grappling hook's `ClientThink` is its rope only
/// (`:273-276`), so it is never hidden.
/// </summary>
public sealed class ClientEntityArrowConformanceTests
{
    private const int Arrow = 40;
    private const int Local = 1;
    private const int MoveTypeNone = 0;
    private const int MoveTypeFlyGravity = 5;
    private const int Red = 2;
    private const int Blue = 3;
    private const int LifeAlive = 0;
    private const int LifeDead = 2;

    /// <summary>
    /// An arrow created at curtime 10 and its data-change event run at 11, flying along +x from the origin, with an alive
    /// red local player at <paramref name="player"/>.
    /// </summary>
    private static (ClientEntityList List, ClientEntity Arrow) Created(
        ArrowFamily family = ArrowFamily.Arrow,
        float[]? player = null,
        int playerTeam = Red,
        int lifeState = LifeAlive,
        int moveType = MoveTypeFlyGravity)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local };
        if (player is not null)
        {
            ClientEntity local = list.Create(Local, animating: true);
            local.IsPlayer = true;
            local.Team = playerTeam;
            local.LifeState = lifeState;
            player.CopyTo(local.Origin, 0);
        }

        ClientEntity arrow = list.Create(Arrow, animating: true);
        arrow.Projectile = ProjectileKind.Rocket;
        arrow.Arrow = family;
        arrow.ProjectileSpawnTime = 10f;
        arrow.Team = Blue;
        arrow.MoveType = moveType;
        ClientEntityList.PreDataUpdate(arrow, created: true);
        arrow.SimulationTime = 5f;
        list.PostDataUpdate(arrow, created: true, new ClientFrameClock(10f, 0.1f, 10f));
        ClientEntityList.NotifyShouldTransmit(arrow, transmit: true);
        list.ProcessOnDataChangedEvents(11f);
        return (list, arrow);
    }

    /// <summary>Thinks once at 12, then goes dormant and thinks again: whether the arrow ends hidden.</summary>
    private static bool HiddenAfterDormantThink(ClientEntityList list, ClientEntity arrow)
    {
        list.PerformThinkFunctions(12f);
        ClientEntityList.NotifyShouldTransmit(arrow, transmit: false);
        list.PerformThinkFunctions(12.01f);
        return (arrow.Effects & ClientEntity.NoDrawEffect) != 0;
    }

    [TestCase(ArrowFamily.Arrow)]
    [TestCase(ArrowFamily.GrapplingHook)]
    public void ProcessOnDataChangedEvents_ACreatedArrow_KeepsItsSpawnHistory(ArrowFamily family)
    {
        (_, ClientEntity arrow) = Created(family);

        InterpolatedVar origin = arrow.WatcherOf(arrow.Origin)!;
        (origin.Count, origin.ChangeTimeAt(0), origin.ChangeTimeAt(1)).ShouldBe((2, 5f, 4f));
    }

    [TestCase(ArrowFamily.Arrow, true)]
    [TestCase(ArrowFamily.GrapplingHook, false)]
    public void PerformThinkFunctions_ADormantArrow_HidesOnlyAnArrow(ArrowFamily family, bool hidden)
    {
        (ClientEntityList list, ClientEntity arrow) = Created(family);

        HiddenAfterDormantThink(list, arrow).ShouldBe(hidden);
    }

    [Test]
    public void PerformThinkFunctions_AnArrowInView_StaysDrawn()
    {
        (ClientEntityList list, ClientEntity arrow) = Created();

        list.PerformThinkFunctions(12f);

        (arrow.Effects & ClientEntity.NoDrawEffect).ShouldBe(0);
    }

    /// <summary>
    /// `UTIL_BPerformNearMiss`: false with no local player, a dead one, or a teammate; true when the arrow points away
    /// (its point 200 units ahead is farther than it), false when its 200-unit segment passes more than 120 units off
    /// (`NEAR_MISS_THRESHOLD`, `c_tf_projectile_arrow.cpp:36`), and true within it, whatever the trace finds. A true stops
    /// the think, so the arrow is never hidden; a stationary arrow settles the check and goes on thinking.
    /// </summary>
    [TestCase(null, Red, LifeAlive, MoveTypeFlyGravity, true)]
    [TestCase(new[] { -500f, 0f, 0f }, Red, LifeDead, MoveTypeFlyGravity, true)]
    [TestCase(new[] { -500f, 0f, 0f }, Blue, LifeAlive, MoveTypeFlyGravity, true)]
    [TestCase(new[] { -500f, 0f, 0f }, Red, LifeAlive, MoveTypeFlyGravity, false)]
    [TestCase(new[] { 500f, 0f, 0f }, Red, LifeAlive, MoveTypeFlyGravity, true)]
    [TestCase(new[] { 150f, 100f, 0f }, Red, LifeAlive, MoveTypeFlyGravity, false)]
    [TestCase(new[] { 150f, 130f, 0f }, Red, LifeAlive, MoveTypeFlyGravity, true)]
    [TestCase(new[] { -500f, 0f, 0f }, Red, LifeAlive, MoveTypeNone, true)]
    public void PerformThinkFunctions_ANearMiss_StopsTheThink(float[]? player, int team, int lifeState, int moveType, bool hidden)
    {
        (ClientEntityList list, ClientEntity arrow) = Created(player: player, playerTeam: team, lifeState: lifeState, moveType: moveType);

        HiddenAfterDormantThink(list, arrow).ShouldBe(hidden);
    }

    /// <summary>The check runs when curtime is past the last one's plus 0.05 s (`:101-105`), not every frame.</summary>
    [TestCase(12.04f, true)]
    [TestCase(12.06f, false)]
    public void PerformThinkFunctions_ANearMissCheck_WaitsAFiftiethOfASecond(float second, bool hidden)
    {
        float[] far = [500f, 0f, 0f];
        (ClientEntityList list, ClientEntity arrow) = Created(player: far);
        list.PerformThinkFunctions(12f);

        // The player steps behind the arrow, which now points away from them.
        list.Get(Local)!.Origin[0] = -500f;
        list.PerformThinkFunctions(second);
        ClientEntityList.NotifyShouldTransmit(arrow, transmit: false);
        list.PerformThinkFunctions(second + 0.001f);

        ((arrow.Effects & ClientEntity.NoDrawEffect) != 0).ShouldBe(hidden);
    }

    /// <summary>
    /// What it asks a trace for (B1034): the sound of one passing within its threshold, 400 units on from where it is, once; one flying away
    /// settles the check with none. The Dragon's Fury's reaches 200 units off (`tf_projectile_dragons_fury.cpp:532-536`), and never for the local
    /// player's own.
    /// </summary>
    [TestCase(false, 100f, 1, "Weapon_Arrow.Nearmiss")]
    [TestCase(false, 130f, 0, null)]
    [TestCase(true, 100f, 1, "Weapon_DragonsFury.Nearmiss")]
    [TestCase(true, 190f, 1, "Weapon_DragonsFury.Nearmiss")]
    [TestCase(true, 210f, 0, null)]
    public void PerformThinkFunctions_OnePassingNear_AsksForItsSoundOnce(bool fireball, float aside, int asked, string? sound)
    {
        (ClientEntityList list, ClientEntity shot) = Created(player: [150f, aside, 0f]);
        if (fireball)
        {
            shot.Arrow = default;
            shot.ClassName = ProjectileTrails.FireballClass;
            shot.Trails = new ProjectileTrails();
        }

        list.PerformThinkFunctions(12f);
        list.PerformThinkFunctions(12.1f);

        list.NearMisses.Count.ShouldBe(asked);
        if (asked > 0)
        {
            NearMiss miss = list.NearMisses[0];
            (miss.Sound, miss.From, miss.To).ShouldBe((sound!, default, new System.Numerics.Vector3(400f, 0f, 0f)));
        }
    }

    /// <remarks>
    /// `gpGlobals->curtime - m_flLastNearMissCheck >= 0.05f` (`tf_projectile_dragons_fury.cpp:530-533`), the time kept being the last check's. He stands out of
    /// its reach at the first and in it from then on, so when he hears it is when it next asks.
    /// </remarks>
    [TestCase(0.03125f, false)]
    [TestCase(0.0625f, true)]
    public void PerformThinkFunctions_AFireballThatLastAskedSoLongAgo_AsksAgain(float later, bool asks)
    {
        (ClientEntityList list, ClientEntity shot) = Created(player: [150f, 300f, 0f]);
        shot.Arrow = default;
        shot.ClassName = ProjectileTrails.FireballClass;
        shot.Trails = new ProjectileTrails();

        list.PerformThinkFunctions(12f);
        list.NearMisses.ShouldBeEmpty("the control: too far off");

        list.Get(Local)!.Origin[1] = 100f;
        list.PerformThinkFunctions(12f + later);
        list.NearMisses.Count.ShouldBe(asks ? 1 : 0);
    }

    [TestCase(false, -150f)]
    [TestCase(true, 150f)]
    public void PerformThinkFunctions_OneFlyingAwayOrHisOwn_AsksForNone(bool own, float ahead)
    {
        (ClientEntityList list, ClientEntity shot) = Created(player: [ahead, 0f, 0f]);
        shot.Arrow = default;
        shot.ClassName = ProjectileTrails.FireballClass;
        shot.Trails = new ProjectileTrails();
        shot.Shot = shot.Shot with { Owner = own ? Local : null };

        list.PerformThinkFunctions(12f);

        list.NearMisses.ShouldBeEmpty();
        shot.NearMiss.ShouldBe(!own, "flying away settles it; his own never asks");
    }
}
