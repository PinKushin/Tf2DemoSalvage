using System;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The particles animation events make and stop (B963): `C_BaseAnimating::FireEvent` (`c_baseanimating.cpp:3893-3985`),
/// `C_TFPlayer::ModifyEventParticles` (`c_tf_player.cpp:11231-11245`) and `CParticleProperty` (`particle_property.cpp`).
/// </summary>
public sealed class ParticleEventConformanceTests
{
    private const int Thing = 5;
    private const int AbsOrigin = 0, AbsOriginFollow = 1, Point = 3, PointFollow = 4;

    /// <summary>Sequence 1 fires the events half way, in order; the model's second attachment is `hand`.</summary>
    private static ModelFacts Firing(params (string Name, string Options)[] events) =>
        new([], StaticProp: false, SequenceLoops: null)
        {
            SequenceCount = 2,
            SequenceEvents = sequence => sequence == 1
                ? Array.ConvertAll(events, fired =>
                {
                    (int id, int type) = AnimationEventList.Resolve(fired.Name, StudioEvent.NewSystemType);
                    return new StudioEvent(0.5f, id, type, fired.Options);
                })
                : [],
            LookupAttachment = name => string.Equals(name, "hand", StringComparison.OrdinalIgnoreCase) ? 2 : 0,
            AttachmentCount = 7,
        };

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

    private static void Cross(ClientEntityList list, ClientEntity entity, int tick = 100)
    {
        list.FrameTick = tick;
        entity.Sequence = 1;

        foreach (float cycle in (float[])[0f, 0.6f])
        {
            list.ForgetFiredEvents();
            entity.Cycle[0] = cycle;
            list.Simulate(new ClientFrameClock(1f, 0.1f, 1f), 0.01f);
        }
    }

    private static EffectDispatchFeed Fired(params (string Name, string Options)[] events)
    {
        ClientEntityList list = new(_ => true, _ => Firing(events));
        Cross(list, Placed(list, Thing));
        return list.Particles;
    }

    [TestCase("puff follow_attachment hand", PointFollow, 2)]
    [TestCase("puff start_at_attachment HAND", Point, 2)]
    [TestCase("puff follow_attachment 7", PointFollow, 7, TestName = "Simulate_AParticleEventWithANumberedAttachment_TakesTheNumber")]
    [TestCase("puff start_at_origin", AbsOrigin, -1, TestName = "Simulate_AParticleEventNamingNoAttachment_HasTheEnginesMinusOne")]
    [TestCase("puff   follow_origin hand ", AbsOriginFollow, 2, TestName = "Simulate_AParticleEventWithSpareSpaces_ReadsPastThem")]
    public void Simulate_AParticleEvent_CreatesItsSystemOnTheEntity(string options, int attach, int attachment)
    {
        EffectDispatchFeed feed = Fired(("AE_CL_CREATE_PARTICLE_EFFECT", options));

        SceneEffectDispatch made = feed.Created.ShouldHaveSingleItem();
        (made.Tick, made.Entity, made.System, made.DamageType, made.Attachment).ShouldBe((100, Thing, "puff", attach, attachment));
        feed.CreatedStops.ShouldBe([null]);
        feed.All.ShouldBeEmpty("the demo's own dispatches are kept apart");
    }

    /// <summary>The Horsemann's and Monoculus's `FireEvent` hand nothing on to their base (`c_headless_hatman.cpp:92-101`, `c_eyeball_boss.cpp:219-222`); Merasmus has none of his own (B1343).</summary>
    [TestCase("CHeadlessHatman", 0)]
    [TestCase("CEyeballBoss", 0)]
    [TestCase("CMerasmus", 1)]
    public void Simulate_AParticleEventOfABoss_IsHisClassesToRefuse(string className, int made)
    {
        ClientEntityList list = new(_ => true, _ => Firing(("AE_CL_CREATE_PARTICLE_EFFECT", "puff start_at_origin")));
        ClientEntity boss = Placed(list, Thing);
        boss.Boss = ClientBoss.For(className, 1f);

        Cross(list, boss);

        list.Particles.Created.Count(static one => one.System == "puff").ShouldBe(made);
    }

    [TestCase("puff", TestName = "Simulate_AParticleEventWithNoAttachType_CreatesNothing")]
    [TestCase("puff on_the_floor", TestName = "Simulate_AParticleEventWithAnUnknownAttachType_CreatesNothing")]
    [TestCase("puff follow_origin tail", TestName = "Simulate_AParticleEventNamingAnAttachmentTheModelLacks_CreatesNothing")]
    [TestCase("puff follow_attachment", TestName = "Simulate_AParticleEventFollowingNoAttachment_CreatesNothing")]
    public void Simulate_AParticleEventTheEngineRefuses_CreatesNothing(string options) =>
        Fired(("AE_CL_CREATE_PARTICLE_EFFECT", options)).Created.ShouldBeEmpty();

    [TestCase("steam hand", 1, 2, TestName = "Simulate_ARemoveEventWithAnAttachment_StopsThatSystemThereAlone")]
    [TestCase("STEAM", 2, 2, TestName = "Simulate_ARemoveEventWithNoAttachment_StopsThatSystemEverywhere")]
    [TestCase("steam -1", 2, 2, TestName = "Simulate_ARemoveEventStatingMinusOne_StopsThatSystemEverywhere")]
    [TestCase("steam tail", 0, 2, TestName = "Simulate_ARemoveEventNamingAnAttachmentTheModelLacks_StopsNothing")]
    public void Simulate_ARemoveEvent_StopsTheSystemNamed(string options, int stopped, int steams)
    {
        EffectDispatchFeed feed = Fired(
            ("AE_CL_CREATE_PARTICLE_EFFECT", "steam follow_attachment hand"),
            ("AE_CL_CREATE_PARTICLE_EFFECT", "steam follow_attachment 7"),
            ("AE_CL_CREATE_PARTICLE_EFFECT", "flies follow_attachment hand"),
            ("AE_CL_REMOVE_PARTICLE_EFFECT", options));

        int?[] stops = [stopped > 0 ? 100 : null, stopped == steams ? 100 : null, null];
        feed.CreatedStops.ShouldBe(stops);
    }

    [Test]
    public void StopEmission_TheEntityDeleted_StopsWhatItsEventsCreated()
    {
        EffectDispatchFeed feed = Fired(("AE_CL_CREATE_PARTICLE_EFFECT", "puff start_at_origin"));

        feed.StopEmission(Thing + 1, 120);
        feed.CreatedStops.ShouldBe([null], "the control: another entity's");
        feed.StopEmission(Thing, 150);

        feed.CreatedStops.ShouldBe([150]);
    }

    /// <remarks>`CBaseViewModel::LookupAttachment` asks the weapon (`baseviewmodel_shared.cpp:638-644`), so its own model refuses nothing.</remarks>
    [Test]
    public void Simulate_AViewModelsParticleEvent_NamesItsOwnerWeaponAndAttachment()
    {
        ClientEntityList list = new(_ => true, _ => Firing(("AE_CL_CREATE_PARTICLE_EFFECT", "energydrink_splash follow_attachment drink_spray")));
        ClientEntity weapon = Placed(list, 9);
        weapon.ClassName = "CTFJarMilk";
        ClientEntity viewModel = Placed(list, 60);
        viewModel.AlwaysInterpolate = true;
        viewModel.ViewModelOwner = 1;
        viewModel.ViewModelWeapon = 9;

        Cross(list, viewModel);

        SceneEffectDispatch made = list.Particles.Created.ShouldHaveSingleItem();
        (made.Entity, made.DamageType, made.OnViewModel).ShouldBe(
            (60, PointFollow, new ViewModelEffect(1, "CTFJarMilk", null, weapon.Team, "drink_spray")));
    }

    /// <remarks>`PATTACH_ABSORIGIN` is placed once, where he is as it fires (`particle_property.cpp:544-547`, `:633-640`).</remarks>
    [TestCase("start_at_origin", 7f)]
    [TestCase("follow_origin", 0f, TestName = "Simulate_AFollowingParticleEvent_RecordsNoPlace")]
    public void Simulate_AParticleEventThatStays_RecordsWhereItWasMade(string attach, float x)
    {
        ClientEntityList list = new(_ => true, _ => Firing(("AE_CL_CREATE_PARTICLE_EFFECT", "puff " + attach)));
        ClientEntity thing = Placed(list, Thing);
        thing.Origin[0] = 7f;

        Cross(list, thing);

        list.Particles.Created.ShouldHaveSingleItem().Origin.X.ShouldBe(x);
    }

    /// <remarks>
    /// One that cannot be placed stops every effect of its name (`particle_property.cpp:608-617`) as it is made, and again at
    /// its update after the frame's events (`particlemgr.cpp:1844-1848`), so one made after it in that frame stops too. One
    /// that stays has no such update unless its entity is parented (`particle_property.cpp:544-547`).
    /// </remarks>
    [TestCase("steam follow_attachment", 100)]
    [TestCase("steam follow_attachment 0", 100)]
    [TestCase("steam follow_attachment -1", 100)]
    [TestCase("steam start_at_attachment 8", null)]
    [TestCase("steam start_at_attachment 8", 100, true)]
    public void Simulate_AParticleEventFollowingNoAttachment_StopsTheOthersOfItsName(string orphan, int? later, bool parented = false)
    {
        ClientEntityList list = new(_ => true, _ => Firing(
            ("AE_CL_CREATE_PARTICLE_EFFECT", "steam follow_attachment hand"),
            ("AE_CL_CREATE_PARTICLE_EFFECT", "flies follow_attachment hand"),
            ("AE_CL_CREATE_PARTICLE_EFFECT", orphan),
            ("AE_CL_CREATE_PARTICLE_EFFECT", "Steam follow_attachment hand"),
            ("AE_CL_CREATE_PARTICLE_EFFECT", "flies follow_attachment hand")));
        ClientEntity thing = Placed(list, Thing);
        if (parented)
        {
            thing.MoveParent = Placed(list, Thing + 1);
        }

        Cross(list, thing);
        list.Particles.CreatedStops.ShouldBe([100, null, later, null]);

        // Its one update is that frame's: another on the same tick makes the effect as ever.
        list.ForgetFiredEvents();
        list.Particles.Create(Thing, "steam", PointFollow, 2, 100);
        list.Particles.CreatedStops[^1].ShouldBeNull();
    }

    /// <remarks>His weapon is no more drawn from his eyes than he is, so its event's effect says whose it is.</remarks>
    [Test]
    public void Simulate_AHeldWeaponsParticleEvent_NamesWhoHoldsIt()
    {
        ClientEntityList list = new(_ => true, _ => Firing(("AE_CL_CREATE_PARTICLE_EFFECT", "puff start_at_origin")));
        ClientEntity player = Placed(list, 1);
        player.IsPlayer = true;
        ClientEntity weapon = Placed(list, 9);
        weapon.IsTfWeapon = true;
        weapon.WeaponOwner = 1;

        Cross(list, weapon);

        SceneEffectDispatch made = list.Particles.Created.ShouldHaveSingleItem();
        (made.Entity, made.Bearer).ShouldBe((9, 1));
    }

    [TestCase("drink_spray", 1)]
    [TestCase("-1", 1)]
    [TestCase("elsewhere", 0)]
    public void Simulate_AViewModelsRemoveEvent_StopsTheSystemOnThatAttachmentAlone(string attachment, int stopped)
    {
        ClientEntityList list = new(_ => true, _ => Firing(
            ("AE_CL_CREATE_PARTICLE_EFFECT", "steam follow_attachment drink_spray"),
            ("AE_CL_REMOVE_PARTICLE_EFFECT", "steam " + attachment)));
        Placed(list, 9);
        ClientEntity viewModel = Placed(list, 60);
        viewModel.AlwaysInterpolate = true;
        viewModel.ViewModelOwner = 1;
        viewModel.ViewModelWeapon = 9;

        Cross(list, viewModel);

        list.Particles.CreatedStops.Count(static stop => stop is not null).ShouldBe(stopped);
    }

    [TestCase(1, 1, "doublejump_puff")]
    [TestCase(1, 2, "doublejump_puff_alt")]
    [TestCase(3, 2, "doublejump_puff", TestName = "Simulate_AnotherClassAfterTwoAirDashes_PuffsAsNamed")]
    public void Simulate_AScoutsJumpPuff_IsTheOtherOneFromHisThirdJump(int playerClass, int airDash, string system)
    {
        ClientEntityList list = new(_ => true, _ => Firing(("AE_CL_CREATE_PARTICLE_EFFECT", "doublejump_puff follow_attachment hand")));
        ClientEntity player = Placed(list, 1);
        player.IsPlayer = true;
        player.PlayerClass = playerClass;
        player.AirDash = airDash;

        Cross(list, player);

        list.Particles.Created.ShouldHaveSingleItem().System.ShouldBe(system);
    }
}
