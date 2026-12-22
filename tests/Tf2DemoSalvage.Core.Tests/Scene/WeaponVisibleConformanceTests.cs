using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What hides and shows a player's held weapon on the client (B963): `C_TFPlayer::FireEvent`'s weapon and taunt events
/// (`c_tf_player.cpp:9123-9193`), `CTFWeaponBase::SetWeaponVisible` (`tf_weaponbase.cpp:2735-2755`) and the conditions that call
/// it (`tf_player_shared.cpp:1489-1492`, `:4110-4115`, `:5532-5535`, `:5573-5576`, `:7341-7369`).
/// </summary>
public sealed class WeaponVisibleConformanceTests
{
    private const int Player = 1;
    private const int Weapon = 9;
    private const int NoDraw = ClientEntity.NoDrawEffect;

    /// <summary>Sequence 1 fires one event half way.</summary>
    private static ModelFacts Firing(string name)
    {
        (int id, int type) = AnimationEventList.Resolve(name, StudioEvent.NewSystemType);
        return new([], StaticProp: false, SequenceLoops: null)
        {
            SequenceCount = 2,
            SequenceEvents = sequence => sequence == 1 ? [new StudioEvent(0.5f, id, type, string.Empty)] : [],
        };
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon) Held(
        string name, string? weaponClass = "CTFShotgun", string? hooked = null)
    {
        ClientEntityList list = new(_ => true, _ => Firing(name))
        {
            Install = () => new FixedFacts(new Dictionary<string, ModelFacts>()) { Hooked = hooked },
        };
        ClientEntity player = Placed(list, Player);
        player.IsPlayer = true;
        ClientEntity weapon = Placed(list, Weapon);
        weapon.IsTfWeapon = true;
        weapon.ClassName = weaponClass;
        weapon.WeaponOwner = Player;
        player.ActiveWeapon = Weapon;
        list.ProcessOnDataChangedEvents(1f);
        return (list, player, weapon);
    }

    private static ClientEntity Placed(ClientEntityList list, int index)
    {
        ClientEntity entity = list.Create(index, animating: true);
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = "model.mdl";
        entity.ReceivedSequence = true;
        list.PostDataUpdate(entity, created: true, new ClientFrameClock(1f, 0.1f, 1f));
        ClientEntityList.NotifyShouldTransmit(entity, transmit: true);
        return entity;
    }

    /// <summary>The player's sequence crosses the event: the frame it starts, which walks from cycle 0, then one past it.</summary>
    private static void Cross(ClientEntityList list, ClientEntity player)
    {
        player.Sequence = 1;

        foreach (float cycle in (float[])[0f, 0.6f])
        {
            list.ForgetFiredEvents();
            player.Cycle[0] = cycle;
            list.Simulate(new ClientFrameClock(1f, 0.1f, 1f), 0.01f);
        }
    }

    /// <summary>An update that leaves the player in these conditions.</summary>
    private static void Condition(ClientEntityList list, ClientEntity player, PlayerConditions conditions)
    {
        ClientEntityList.PreDataUpdate(player, created: false);
        player.Conditions = conditions;
        list.ProcessOnDataChangedEvents(1f);
    }

    private static PlayerConditions In(int condition) => condition switch
    {
        >= 96 => new(0, 0, 0, 1 << (condition - 96), 0),
        >= 64 => new(0, 0, 1 << (condition - 64), 0, 0),
        >= 32 => new(0, 1 << (condition - 32), 0, 0, 0),
        _ => new(1 << condition, 0, 0, 0, 0),
    };

    [Test]
    public void Simulate_WeaponHide_TakesTheHeldWeaponOutOfTheDrawList()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Held("AE_WPN_HIDE");
        weapon.HasRenderHandle.ShouldBeTrue("the control");

        Cross(list, player);

        weapon.Effects.ShouldBe(NoDraw);
        weapon.HasRenderHandle.ShouldBeFalse();
        weapon.DataChangeEventQueued.ShouldBeTrue("`PreDataUpdate( DATA_UPDATE_DATATABLE_CHANGED )`");
    }

    [Test]
    public void Simulate_WeaponHideWithTheAttributeAgainstIt_LeavesTheWeapon()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) =
            Held("AE_WPN_HIDE", hooked: "disable_weapon_hiding_for_animations");

        Cross(list, player);

        weapon.HasRenderHandle.ShouldBeTrue();
    }

    [Test]
    public void Simulate_WeaponHideOnTheFists_LeavesThem()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Held("AE_WPN_HIDE", "CTFFists");

        Cross(list, player);

        weapon.HasRenderHandle.ShouldBeTrue();
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Simulate_WeaponUnhide_ShowsItUnlessHisControlsAreStunned(bool stunned, bool shown)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Held("AE_WPN_UNHIDE");
        ClientEntityList.SetEffects(weapon, NoDraw);

        if (stunned)
        {
            player.Conditions = In(PlayerConditions.Stunned);
            player.StunIndex = 0;
            player.StunFlags = 1 << 1;
        }

        Cross(list, player);

        weapon.HasRenderHandle.ShouldBe(shown);
    }

    [TestCase("AE_TAUNT_ENABLE_MOVE", false, true)]
    [TestCase("AE_TAUNT_DISABLE_MOVE", true, false)]
    public void Simulate_TauntMove_SetsWhetherHeMayMove(string name, bool before, bool after)
    {
        (ClientEntityList list, ClientEntity player, _) = Held(name);
        player.AllowMoveDuringTaunt = before;

        Cross(list, player);

        player.AllowMoveDuringTaunt.ShouldBe(after);
    }

    [Test]
    public void SyncConditions_ATauntEnding_ShowsTheWeaponItsAnimationHid()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Held("AE_WPN_HIDE");
        Condition(list, player, In(PlayerConditions.Taunting));
        Cross(list, player);
        weapon.HasRenderHandle.ShouldBeFalse("the control");

        Condition(list, player, default);

        weapon.HasRenderHandle.ShouldBeTrue();
    }

    [Test]
    public void SyncConditions_AKart_HidesTheWeaponUntilItEnds()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Held("AE_WPN_HIDE");

        Condition(list, player, In(PlayerConditions.HalloweenKart));
        bool riding = weapon.HasRenderHandle;
        Condition(list, player, default);

        riding.ShouldBeFalse();
        weapon.HasRenderHandle.ShouldBeTrue();
    }

    /// <summary>`TF_STUN_CONTROLS` and `TF_STUN_LOSER_STATE` hide it; a slow alone (`TF_STUN_MOVEMENT`) does not.</summary>
    [TestCase(1 << 1, false)]
    [TestCase(1 << 6, false)]
    [TestCase(1 << 0, true)]
    public void SyncConditions_AStun_HidesTheWeaponWhenItTakesTheControlsOrTheRound(int flags, bool shown)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Held("AE_WPN_HIDE");
        player.StunIndex = 0;
        player.StunFlags = flags;

        Condition(list, player, In(PlayerConditions.Stunned));

        weapon.HasRenderHandle.ShouldBe(shown);
    }

    [TestCase(3, false)]
    [TestCase(2, true)]
    public void OnDataChanged_ALoserOnceTheRoundIsWon_HidesHisWeapon(int winningTeam, bool shown)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Held("AE_WPN_HIDE");
        player.Team = 2;
        list.GameRules = new GameRulesState(LoserState.TeamWin, winningTeam, false, Exists: true);

        Condition(list, player, default);

        weapon.HasRenderHandle.ShouldBe(shown);
    }

    /// <summary>`CTFShotgun_Revenge::SetWeaponVisible` (`tf_weapon_shotgun.cpp:230-258`): the guitar of its own taunt, and no other's.</summary>
    [TestCase("AE_WPN_HIDE", "CTFShotgun_Revenge", 9, 0, true, 1)]
    [TestCase("AE_WPN_UNHIDE", "CTFShotgun_Revenge", 9, 0, true, 0)]
    [TestCase("AE_WPN_HIDE", "CTFShotgun", 9, 0, true, 0)]
    [TestCase("AE_WPN_HIDE", "CTFShotgun_Revenge", 1, 0, true, 0)]
    [TestCase("AE_WPN_HIDE", "CTFShotgun_Revenge", 9, 1, true, 0)]
    [TestCase("AE_WPN_HIDE", "CTFShotgun_Revenge", 9, 0, false, 0)]
    public void Simulate_TheFrontierJusticeHiddenInItsTaunt_BreaksTheGuitar(
        string name, string weaponClass, int playerClass, int taunt, bool taunting, int broken)
    {
        (ClientEntityList list, ClientEntity player, _) = Held(name, weaponClass);
        player.PlayerClass = playerClass;
        player.TauntIndex = taunt;
        player.Conditions = taunting ? In(PlayerConditions.Taunting) : default;

        Cross(list, player);

        list.BrokenGuitars.Count.ShouldBe(broken);
        list.ForgetFiredEvents();
        list.BrokenGuitars.ShouldBeEmpty();
    }

    /// <remarks>
    /// The weapon stands before its owner in the list here, and is walked again in the same pass: one queued by another's
    /// `OnDataChanged` joins the end of the queue being walked (`cdll_client_int.cpp:2051-2067`).
    /// </remarks>
    [Test]
    public void ProcessOnDataChangedEvents_AWeaponHiddenByItsOwnersUpdate_HasItsOwnUpdateInTheSamePass()
    {
        ClientEntityList list = new(_ => true, _ => Firing("AE_WPN_HIDE"));
        ClientEntity weapon = Placed(list, Weapon);
        weapon.IsTfWeapon = true;
        weapon.WeaponOwner = Player;
        ClientEntity player = Placed(list, Player);
        player.IsPlayer = true;
        player.ActiveWeapon = Weapon;
        list.ProcessOnDataChangedEvents(1f);

        Condition(list, player, In(PlayerConditions.CompetitiveLoser));

        weapon.HasRenderHandle.ShouldBeFalse("the control");
        weapon.DataChangeEventQueued.ShouldBeFalse();
    }

    [Test]
    public void OnDataChanged_ACompetitiveLoser_HidesHisWeapon()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Held("AE_WPN_HIDE");

        Condition(list, player, In(PlayerConditions.CompetitiveLoser));

        weapon.HasRenderHandle.ShouldBeFalse();
    }
}
