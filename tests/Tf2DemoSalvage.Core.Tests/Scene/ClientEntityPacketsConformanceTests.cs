using System;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `CL_ProcessPacketEntities` into the client entities: a new object is created (`CL_CopyNewEntity`, `0x180088f40`), a
/// `Leave` writes nothing (`c_baseentity.cpp:2073-2134`), a `Delete` destroys, the wire's invalid move parent is the
/// default's invalid handle (`RecvProxy_IntToMoveParent`), and `m_nRenderFX` 23 is `kRenderFxRagdoll` (`const.h:393`).
/// </summary>
public sealed class ClientEntityPacketsConformanceTests
{
    private const int Prop = 40;
    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    private static DecodedProperty Property(int index, string name, PropertyValue value, SendPropType type = SendPropType.Int) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseEntity", null), value);

    private static DecodedProperty Origin(float x) =>
        Property(0, "m_vecOrigin", PropertyValue.FromVector(x, 0f, 0f), SendPropType.Vector);

    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Fixture()
    {
        ClientEntityList list = new(_ => true);
        return (list, new ClientEntityPackets(list, _ => false), new EntityStateTable(EntityBaselines.None));
    }

    private static void Send(ClientEntityPackets packets, EntityStateTable table, params DecodedEntity[] entities)
    {
        foreach (DecodedEntity entity in entities)
        {
            table.Apply(entity);
        }

        packets.Apply(entities, table, Clock);
    }

    private static DecodedEntity Enter(int serial, params DecodedProperty[] properties) =>
        new(Prop, ClassId: 1, serial, EntityUpdateType.Enter, properties);

    private static DecodedEntity Delta(params DecodedProperty[] properties) =>
        new(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Delta, properties);

    [Test]
    public void Apply_AnEnter_CreatesTheEntityAtItsReceivedOrigin()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(packets, table, Enter(3, Origin(7f)));

        ClientEntity entity = list.Get(Prop).ShouldNotBeNull();
        entity.Origin[0].ShouldBe(7f);
        entity.WatcherOf(entity.Origin)!.Count.ShouldBe(3);
    }

    [Test]
    public void Apply_ADeltaThatMoves_LatchesIntoTheSameEntity()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(packets, table, Enter(3, Origin(7f)));
        ClientEntity entity = list.Get(Prop)!;

        // No simulation time was sent, so each latch stamps at curtime (`c_baseentity.cpp:5982-5985`); a later frame keeps the
        // reset's three entries rather than flushing them.
        DecodedEntity delta = Delta(Origin(9f));
        table.Apply(delta);
        packets.Apply([delta], table, Clock with { CurTime = 2f });

        list.Get(Prop).ShouldBeSameAs(entity);
        entity.WatcherOf(entity.Origin)!.ValuesAt(0)[0].ShouldBe(9f);
        entity.WatcherOf(entity.Origin)!.Count.ShouldBe(4);
    }

    /// <summary>
    /// A brush that turns (`CFuncRotating`) sends its yaw as a number of its own (`bmodels.cpp:594`), which is latched and interpolated as any
    /// rotation is, `m_iv_angRotation`'s `Lerp&lt;QAngle&gt;` the short way round (`lerp_functions.h:103-108`): halfway from 350 to 30 is 10 (B1089), not
    /// 190, nor the 0 of a yaw nobody read.
    /// </summary>
    [Test]
    public void Apply_AYawSentAsItsOwnNumber_TurnsTheShortWayBetweenPackets()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(packets, table, Enter(3, Origin(7f), Yaw(350f)));
        DecodedEntity delta = Delta(Yaw(30f));
        table.Apply(delta);
        packets.Apply([delta], table, Clock with { CurTime = 2f });

        list.InterpolateServerEntities(Clock with { CurTime = 1.6f, LastTimeStamp = 2f }, interpolate: true, extrapolate: false);

        MathF.IEEERemainder(list.Get(Prop).ShouldNotBeNull().Angles[1], 360f).ShouldBe(10f, 1e-2f);

        static DecodedProperty Yaw(float degrees) =>
            new(1, new FlatProperty(new SendProperty(SendPropType.Float, "m_angRotation[1]", 0, string.Empty, 0f, 0f, 13, 0), "DT_FuncRotating", null),
                PropertyValue.FromFloat(degrees));
    }

    /// <summary>
    /// `RecvProxy_AnimTime` runs only for an update that carries `m_flAnimTime` (`c_baseentity.cpp:316-341`), so a client-side
    /// entity keeps the stamp its `FrameAdvance` left (`c_baseanimating.cpp:5525`); a new object writes every field. A
    /// same-serial re-entry keeps the object and writes only what its baseline and wire name (`CL_CopyNewEntity`,
    /// `0x180088f40`; `RecvTable_Decode`, `0x18018b740`), and neither names the field here.
    /// </summary>
    [TestCase(null, 3f)]
    [TestCase(3, 3f)]
    [TestCase(4, 0f)]
    public void Apply_AnUpdateWithoutAnimTime_KeepsTheClientsStamp(int? enterSerial, float expected)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(packets, table, Enter(3, Origin(7f)));
        ClientEntity entity = list.Get(Prop)!;
        entity.AnimTime = 3f;

        SendUpdate(packets, table, enterSerial, Origin(9f));

        list.Get(Prop)!.AnimTime.ShouldBe(expected);
    }

    /// <summary>A delta when <paramref name="enterSerial"/> is null, else a leave and an enter at that serial.</summary>
    private static void SendUpdate(
        ClientEntityPackets packets,
        EntityStateTable table,
        int? enterSerial,
        params DecodedProperty[] properties)
    {
        if (enterSerial is not { } serial)
        {
            Send(packets, table, Delta(properties));
            return;
        }

        Send(packets, table, new DecodedEntity(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Leave, []));
        Send(packets, table, Enter(serial, properties));
    }

    /// <summary>
    /// `RecvProxy_EffectFlags` (`c_baseentity.cpp:417-420`, `:454`) runs only for an update that carries `m_fEffects`, so a
    /// flag the client set itself (an arrow's dormant think, `c_tf_projectile_arrow.cpp:135-139`) survives an update that does
    /// not carry the field, a same-serial re-entry included. A carried field, or a new object, writes it.
    /// </summary>
    [TestCase(false, null, ClientEntity.NoDrawEffect)]
    [TestCase(true, null, 0)]
    [TestCase(false, 3, ClientEntity.NoDrawEffect)]
    [TestCase(true, 3, 0)]
    [TestCase(false, 4, 0)]
    public void Apply_AnUpdateWithoutEffects_KeepsTheClientsFlags(bool carriesEffects, int? enterSerial, int expected)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        DecodedProperty effects = Property(2, "m_fEffects", PropertyValue.FromInt(0));
        Send(packets, table, Enter(3, Origin(7f), effects));
        ClientEntityList.SetEffects(list.Get(Prop)!, ClientEntity.NoDrawEffect);

        SendUpdate(packets, table, enterSerial, carriesEffects ? [Origin(9f), effects] : [Origin(9f)]);

        list.Get(Prop)!.Effects.ShouldBe(expected);
    }

    [TestCase(3, false)]
    [TestCase(4, true)]
    public void Apply_AnEnterAfterALeave_IsANewObjectOnlyOnANewSerial(int serial, bool created)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(packets, table, Enter(3, Origin(7f)));
        ClientEntity first = list.Get(Prop)!;

        Send(packets, table, new DecodedEntity(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Leave, []));
        Send(packets, table, Enter(serial, Origin(8f)));

        ReferenceEquals(list.Get(Prop), first).ShouldBe(!created);
    }

    /// <summary>
    /// `CL_ReadPreserveEnt` (`0x1800a4b90`) → `CL_PreserveExistingEntity` (`0x180089510`) → `OnDataUnchangedInPVS`, which
    /// runs `HierarchySetParent( m_hNetworkMoveParent )` (`c_baseentity.cpp:2662-2668`), for each index the read passes
    /// over unchanged, in index order among the packet's enters: an unchanged child links to a parent entering in the
    /// same packet only when the parent's index is lower, and to any parent by the next packet.
    /// </summary>
    [TestCase(39, true)]
    [TestCase(41, false)]
    public void Apply_AParentEnteringAfterAnUnchangedChild_LinksTheChildInIndexOrder(int parent, bool linkedAtOnce)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        const int Serial = 5;
        Send(packets, table, Enter(3, Property(1, "moveparent", PropertyValue.FromInt(parent | (Serial << 11)))));
        ClientEntity child = list.Get(Prop)!;
        ClientEntity? before = child.MoveParent;

        Send(packets, table, new DecodedEntity(parent, ClassId: 1, Serial, EntityUpdateType.Enter, [Origin(1f)]));
        ClientEntity? atOnce = child.MoveParent;
        Send(packets, table);

        (before, atOnce, child.MoveParent).ShouldBe((null, linkedAtOnce ? list.Get(parent) : null, list.Get(parent)));
    }

    /// <summary>`C_BaseViewModel`'s constructor sets `ENTCLIENTFLAG_ALWAYS_INTERPOLATE` (`baseviewmodel_shared.cpp:44`).</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Apply_AnEnterOfAViewModelClass_SetsAlwaysInterpolate(bool viewModel)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, viewModel: _ => viewModel);

        Send(packets, new EntityStateTable(EntityBaselines.None), Enter(3, Origin(7f)));

        list.Get(Prop)!.AlwaysInterpolate.ShouldBe(viewModel);
    }

    /// <summary>
    /// `RecvProxy_SequenceNum` runs for a number that was sent (`baseviewmodel_shared.cpp:622-633`; B1070). A view model on 7 takes a model of
    /// three animations with no number sent, and the client puts it to 0 (`c_baseanimating.cpp:1172-1175`): two updates later it is still 0, and its
    /// animation goes on from where the client had it. A number that is sent starts it again.
    /// </summary>
    [TestCase(false, 0, 0.4f)]
    [TestCase(true, 2, 0f)]
    public void Apply_UpdatesAfterAModelWithFewerAnimations_ApplyTheNumberOnlyWhenSent(bool sent, int sequence, float cycle)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = ViewModelFixture();
        Send(packets, table, Enter(3, OfViewModel(0, "m_nModelIndex", 1), OfViewModel(1, "m_nSequence", 7)));
        ClientEntity entity = list.Get(Prop)!;
        entity.Sequence.ShouldBe(7, "the control: the first model has eight");

        Send(packets, table, Delta(OfViewModel(0, "m_nModelIndex", 2)));
        entity.Sequence.ShouldBe(0);
        PlayTo(entity, 0.4f);
        Send(packets, table, Delta(OfViewModel(2, "m_nSkin", 1)));
        Send(packets, table, Delta(sent ? OfViewModel(1, "m_nSequence", 2) : OfViewModel(2, "m_nSkin", 0)));

        (entity.Sequence, entity.Cycle[0]).ShouldBe((sequence, cycle));
    }

    /// <summary>
    /// `RecvProxy_Weapon` (`baseviewmodel_shared.cpp:533-548`; B1070): another `m_hWeapon`, by its serial too, starts the animation again at the
    /// packet's time; the same handle does not, nor one that names nothing where nothing was named.
    /// </summary>
    [TestCase(12, 5, 13, 6, true, TestName = "Apply_AViewModelsNextWeapon_StartsItsAnimationAgain")]
    [TestCase(12, 5, 12, 6, true, TestName = "Apply_AViewModelsWeaponInTheSameSlotByAnotherSerial_StartsItsAnimationAgain")]
    [TestCase(12, 5, 12, 5, false, TestName = "Apply_AViewModelsSameWeapon_LeavesItsAnimation")]
    [TestCase(20, 5, 21, 5, false, TestName = "Apply_AViewModelsWeaponThatIsNotHere_LeavesItsAnimation")]
    [TestCase(20, 5, 13, 6, true, TestName = "Apply_AViewModelsWeaponAfterNone_StartsItsAnimationAgain")]
    [TestCase(12, 5, 20, 5, true, TestName = "Apply_AViewModelsWeaponGone_StartsItsAnimationAgain")]
    [TestCase(12, 7, 12, 8, false, TestName = "Apply_AViewModelsWeaponOfAnotherSerial_IsNoWeapon")]
    public void Apply_AViewModelsWeapon_RestartsWhenItIsAnother(int slot, int serial, int nextSlot, int nextSerial, bool restarts)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = ViewModelFixture();
        Send(
            packets, table, new DecodedEntity(12, ClassId: 1, 5, EntityUpdateType.Enter, []), new DecodedEntity(13, ClassId: 1, 6, EntityUpdateType.Enter, []),
            Enter(3, OfViewModel(0, "m_nModelIndex", 1), OfViewModel(3, "m_hWeapon", slot | (serial << 11))));
        ClientEntity entity = list.Get(Prop)!;
        PlayTo(entity, 0.4f);
        entity.AnimTime = 0.25f;

        Send(packets, table, Delta(OfViewModel(3, "m_hWeapon", nextSlot | (nextSerial << 11))));

        (entity.Cycle[0], entity.AnimTime).ShouldBe(restarts ? (0f, Clock.CurTime) : (0.4f, 0.25f));
    }

    /// <summary>The animation as far as <paramref name="cycle"/>, latched too, which a packet restores before it is read.</summary>
    private static void PlayTo(ClientEntity entity, float cycle)
    {
        entity.Cycle[0] = cycle;
        entity.WatcherOf(entity.Cycle)!.NoteChanged(Clock.CurTime, Clock.CurTime, 0f, entity.Cycle, Clock.CurTime);
    }

    /// <summary>A view model is <see cref="Prop"/>; model 1 has eight animations and model 2 three.</summary>
    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) ViewModelFixture()
    {
        ModelPrecache models = new();
        models.Replace([new StringTableEntry(1, "eight", []), new StringTableEntry(2, "three", [])]);
        ClientEntityList list = new(_ => true, path => new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceCount = path == "eight" ? 8 : 3 });
        ClientEntityPackets packets = new(
            list, _ => false, state => state.EntityIndex == Prop, models, protocol: 24, viewModel: state => state.EntityIndex == Prop);
        return (list, packets, new EntityStateTable(EntityBaselines.None));
    }

    private static DecodedProperty OfViewModel(int index, string name, int value) =>
        new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseViewModel", null), PropertyValue.FromInt(value));

    [Test]
    public void Apply_ALeave_WritesNothing()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(packets, table, Enter(3, Origin(7f)));
        ClientEntity entity = list.Get(Prop)!;
        entity.Origin[0] = 99f;

        Send(packets, table, new DecodedEntity(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Leave, []));

        entity.Origin[0].ShouldBe(99f);
    }

    [Test]
    public void Apply_ADelete_DestroysTheEntity()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(packets, table, Enter(3, Origin(7f)));

        Send(packets, table, new DecodedEntity(Prop, ClassId: 1, SerialNumber: 0, EntityUpdateType.Delete, []));

        list.Get(Prop).ShouldBeNull();
    }

    [Test]
    public void Apply_TheWiresInvalidMoveParent_IsNoParentAndNoTeleport()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(packets, table, Enter(3, Property(1, "moveparent", PropertyValue.FromInt(EntityState.NoHandle))));

        ClientEntity entity = list.Get(Prop)!;
        entity.NetworkMoveParent.ShouldBe(ClientEntity.NoParent);
        list.TeleportList.ShouldBeEmpty();
    }

    [Test]
    public void Apply_ANewMoveParent_PutsTheEntityOnTheTeleportList()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(packets, table, Enter(3, Origin(7f)));

        Send(packets, table, Delta(Property(1, "moveparent", PropertyValue.FromInt(12))));

        list.TeleportList.ShouldBe(new[] { list.Get(Prop)! });
    }

    [TestCase(23, true)]
    [TestCase(22, false)]
    public void Apply_RenderFx_IsARagdollOnlyAt23(int renderFx, bool ragdoll)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(packets, table, Enter(3, Property(1, "m_nRenderFX", PropertyValue.FromInt(renderFx))));

        list.Get(Prop)!.IsRagdollRenderFx.ShouldBe(ragdoll);
    }
}
