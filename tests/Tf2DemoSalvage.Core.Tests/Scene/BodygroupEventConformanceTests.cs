using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The body groups animation events set (B963): `C_BaseAnimating::FireEvent` (`c_baseanimating.cpp:4144-4196`), and what
/// builds a player's body again and so takes them back (`c_tf_player.cpp:6903-6924`, `tf_weaponbase.cpp:3267-3278`).
/// </summary>
public sealed class BodygroupEventConformanceTests
{
    private const int Owner = 1;
    private const int Weapon = 9;

    /// <summary>Sequence 1 fires the event half way; the model's `rocket` group is its digit of place 4, `toolbox` of place 2.</summary>
    private static ModelFacts Firing(string name, string options)
    {
        (int id, int type) = AnimationEventList.Resolve(name, StudioEvent.NewSystemType);
        return new([], StaticProp: false, SequenceLoops: null)
        {
            SequenceCount = 2,
            SequenceEvents = sequence => sequence == 1 ? [new StudioEvent(0.5f, id, type, options)] : [],
            FindBodygroup = group => Array.IndexOf(["body", "toolbox", "rocket"], group),
            SetBodygroup = (group, value, body) => group < 0 ? body : (body & ~(1 << group)) | (value << group),
        };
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

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon) Soldier()
    {
        ClientEntityList list = new(_ => true, _ => Firing("AE_CL_BODYGROUP_SET_VALUE", "rocket 1"));
        ClientEntity player = Placed(list, Owner);
        player.IsPlayer = true;
        ClientEntity weapon = Placed(list, Weapon);
        weapon.IsTfWeapon = true;
        weapon.WeaponOwner = Owner;
        list.ProcessOnDataChangedEvents(1f);
        list.RecalcBodies();
        return (list, player, weapon);
    }

    private static void Cross(ClientEntityList list, ClientEntity entity)
    {
        entity.Sequence = 1;

        foreach (float cycle in (float[])[0f, 0.6f])
        {
            list.ForgetFiredEvents();
            entity.Cycle[0] = cycle;
            list.Simulate(new ClientFrameClock(1f, 0.1f, 1f), 0.01f);
            list.RecalcBodies();
        }
    }

    [TestCase("AE_CL_BODYGROUP_SET_VALUE", "rocket 1", 1, 5)]
    [TestCase("AE_CL_BODYGROUP_SET_VALUE", "rocket 0", 5, 1)]
    [TestCase("AE_CL_BODYGROUP_SET_VALUE", "rocket", 5, 1, TestName = "Simulate_ABodygroupEventWithNoValue_IsZero")]
    [TestCase("AE_CL_ENABLE_BODYGROUP", "toolbox", 1, 3)]
    [TestCase("AE_CL_DISABLE_BODYGROUP", "toolbox", 3, 1)]
    [TestCase("AE_CL_ENABLE_BODYGROUP", "hat", 1, 1, TestName = "Simulate_ABodygroupTheModelLacks_LeavesTheBody")]
    public void Simulate_ABodygroupEvent_SetsItsDigitOfTheBodySent(string name, string options, int sent, int drawn)
    {
        ClientEntityList list = new(_ => true, _ => Firing(name, options));
        ClientEntity entity = Placed(list, 5);

        Cross(list, entity);

        entity.Placed(new ScenePose { Body = sent }).Body.ShouldBe(drawn);
    }

    /// <remarks>
    /// `CEconEntity::InternalFireEvent` (`econ_entity.cpp:1330-1345`): a viewmodel's goes to its weapon's model on the hands,
    /// and `C_TFPlayer::FireEvent`'s (`c_tf_player.cpp:9178-9185`) to the weapon he holds. Neither turns its own.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void Simulate_AWeaponBodygroupEvent_SetsTheWeaponsGroup(bool onViewModel)
    {
        ClientEntityList list = new(_ => true, _ => Firing("AE_CL_BODYGROUP_SET_VALUE_CMODEL_WPN", "rocket 1"));
        ClientEntity weapon = Placed(list, Weapon);
        ClientEntity firing = Placed(list, onViewModel ? 7 : Owner);
        firing.IsPlayer = !onViewModel;
        firing.AlwaysInterpolate = onViewModel;
        firing.ViewModelWeapon = onViewModel ? Weapon : null;
        firing.ActiveWeapon = onViewModel ? null : Weapon;

        Cross(list, firing);

        firing.BodyEdits.ShouldBeEmpty();
        (string, int)[] set = [("rocket", 1)];
        weapon.HandsBodyEdits.ShouldBe(onViewModel ? set : []);
        weapon.BodyEdits.ShouldBe(onViewModel ? [] : set);

        weapon.HandsReleased();
        weapon.HandsBodyEdits.ShouldBeEmpty("the model on the hands goes as the weapon is put away");
    }

    [Test]
    public void EditBody_TheSameGroupAgain_ReplacesItAndAnUnchangedOneKeepsTheList()
    {
        ClientEntity entity = Placed(new ClientEntityList(_ => true, _ => Firing("AE_CL_ENABLE_BODYGROUP", "toolbox")), 5);

        entity.EditBody("rocket", 1);
        entity.EditBody("toolbox", 1);
        entity.EditBody("ROCKET", 0);
        IReadOnlyList<(string Group, int Value)> held = entity.BodyEdits;
        entity.EditBody("toolbox", 1);

        held.ShouldBe([("toolbox", 1), ("ROCKET", 0)]);
        entity.BodyEdits.ShouldBeSameAs(held, "what a drawn prop is kept by");
    }

    [Test]
    public void RecalcBodies_AfterHisWeaponsVisibilityWasWorkedOut_TakesTheEditsBack()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Soldier();
        Cross(list, player);
        player.BodyEdits.ShouldBe([("rocket", 1)], "the control: nothing dirtied him");

        ClientEntityList.SetEffects(weapon, ClientEntity.NoDrawEffect);
        list.RecalcBodies();

        player.BodyEdits.ShouldBeEmpty();
    }

    [Test]
    public void NotifyShouldTransmit_APlayerComingBack_HasHisItemsBodyAlone()
    {
        (ClientEntityList list, ClientEntity player, _) = Soldier();
        Cross(list, player);

        ClientEntityList.NotifyShouldTransmit(player, transmit: false);
        int away = player.BodyEdits.Count;
        ClientEntityList.NotifyShouldTransmit(player, transmit: true);

        away.ShouldBe(1);
        list.RecalcBodies();
        player.BodyEdits.ShouldBeEmpty();
    }

    /// <remarks>`C_TFPlayer::OnDataChanged` (`c_tf_player.cpp:4701-4787`): the recorder's own observing, not a stranger's.</remarks>
    [TestCase(Watcher, 4, null, 5, Owner, true, TestName = "OnDataChanged_TheRecorderStartingToWatchHim_BuildsHisBodyAgain")]
    [TestCase(Watcher, 5, Owner, 5, null, true, TestName = "OnDataChanged_TheRecorderLeavingHim_BuildsHisBodyAgain")]
    [TestCase(Watcher, 4, Owner, 5, Owner, true, TestName = "OnDataChanged_TheRecorderLeavingHisEyes_BuildsHisBodyAgain")]
    [TestCase(Watcher, 5, Owner, 6, Owner, false, TestName = "OnDataChanged_TheRecorderInAnotherOutsideView_LeavesHisBody")]
    [TestCase(Watcher, 4, Owner, 4, Owner, false, TestName = "OnDataChanged_TheRecorderStillInHisEyes_LeavesHisBody")]
    [TestCase(0, 4, null, 5, Owner, false, TestName = "OnDataChanged_AStrangerStartingToWatchHim_LeavesHisBody")]
    public void OnDataChanged_AChangeOfWhoIsWatched_BuildsTheirBodiesAgain(
        int recorder, int oldMode, int? oldTarget, int mode, int? target, bool taken)
    {
        (ClientEntityList list, ClientEntity player, _) = Soldier();
        ClientEntity watcher = Placed(list, Watcher);
        watcher.IsPlayer = true;
        watcher.Observing = (oldMode, oldTarget);
        list.LocalPlayer = recorder;
        list.ProcessOnDataChangedEvents(1f);
        Cross(list, player);
        player.BodyEdits.Count.ShouldBe(1, "the control");

        ClientEntityList.PreDataUpdate(watcher, created: false);
        watcher.Observing = (mode, target);
        list.ProcessOnDataChangedEvents(1f);

        list.RecalcBodies();
        player.BodyEdits.Count.ShouldBe(taken ? 0 : 1);
    }

    private const int Watcher = 3;

    [TestCase("post_inventory_application", "userid", 7, true)]
    [TestCase("hltv_changed_target", "obs_target", Owner, true)]
    [TestCase("hltv_changed_target", "old_target", Owner, true)]
    [TestCase("hltv_changed_target", "obs_target", 2, false)]
    [TestCase("player_death", "userid", 7, false)]
    public void BodiesHear_AnEventAboutHim_BuildsHisBodyAgain(string name, string field, int value, bool taken)
    {
        (ClientEntityList list, ClientEntity player, _) = Soldier();
        Cross(list, player);

        list.BodiesHear(new SceneGameEvent(
            1,
            name,
            new Dictionary<string, object?> { [field] = value },
            new Dictionary<int, PlayerInfo> { [Owner] = new PlayerInfo { UserId = 7 } })
        {
            Read = 1,
        });

        list.RecalcBodies();
        player.BodyEdits.Count.ShouldBe(taken ? 0 : 1);
    }

    /// <summary>`OBS_MODE_IN_EYE` is 4: into or out of his eyes, and not between two other modes.</summary>
    [TestCase(4, 5, 0)]
    [TestCase(5, 4, 0)]
    [TestCase(5, 6, 1)]
    public void BodiesHear_TheHltvModeChanged_BuildsHisBodyAgainForFirstPersonAlone(int from, int to, int left)
    {
        (ClientEntityList list, ClientEntity player, _) = Soldier();
        Cross(list, player);

        list.BodiesHear(new SceneGameEvent(
            1,
            "hltv_changed_mode",
            new Dictionary<string, object?> { ["obs_target"] = Owner, ["oldmode"] = from, ["newmode"] = to },
            new Dictionary<int, PlayerInfo>())
        {
            Read = 1,
        });

        list.RecalcBodies();
        player.BodyEdits.Count.ShouldBe(left);
    }

    /// <remarks>
    /// `SetBodygroupsDirty` is a flag his next drawing reads (`c_tf_player.cpp:6903-6935`), so an event in the same frame's
    /// `Simulate`, after the packet that dirtied him, is taken back with the rest.
    /// </remarks>
    [Test]
    public void RecalcBodies_DirtiedBeforeTheEventOfTheSameFrame_TakesThatEditToo()
    {
        (ClientEntityList list, ClientEntity player, _) = Soldier();
        ClientEntityList.NotifyShouldTransmit(player, transmit: true);
        player.EditBody("rocket", 1);

        list.RecalcBodies();

        player.BodyEdits.ShouldBeEmpty();
    }

    /// <remarks>`CreateTFRagdoll` builds his body again first when it is dirty (`c_tf_player.cpp:790-793`).</remarks>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void PoseOfTheDead_AReloadingSoldier_KeepsTheRocketUnlessHisWeaponWasPutAway(bool putAway, int left)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon) = Soldier();
        Cross(list, player);

        if (putAway)
        {
            ClientEntityList.SetEffects(weapon, ClientEntity.NoDrawEffect);
        }

        _ = list.PoseOfTheDead(Owner, new ClientFrameClock(1f, 0.1f, 1f));

        player.BodyEdits.Count.ShouldBe(left);
    }

    /// <remarks>`OnRemoveDisguised` dirties whom the spy was disguised as (`tf_player_shared.cpp:7217-7263`).</remarks>
    [Test]
    public void OnDataChanged_ASpyLosingHisDisguise_BuildsTheBodyOfWhomHeWasDisguisedAsAgain()
    {
        (ClientEntityList list, ClientEntity player, _) = Soldier();
        ClientEntity spy = Placed(list, Watcher);
        spy.IsPlayer = true;
        spy.DisguiseTarget = Owner;
        spy.Conditions = new PlayerConditions(1 << PlayerConditions.Disguised, 0, 0, 0, 0);
        list.ProcessOnDataChangedEvents(1f);
        Cross(list, player);
        player.BodyEdits.Count.ShouldBe(1, "the control");

        ClientEntityList.PreDataUpdate(spy, created: false);
        spy.Conditions = default;
        list.ProcessOnDataChangedEvents(1f);
        list.RecalcBodies();

        player.BodyEdits.ShouldBeEmpty();
    }
}
