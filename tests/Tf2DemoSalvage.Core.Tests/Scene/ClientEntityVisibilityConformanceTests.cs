using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_BaseEntity::ShouldInterpolate` (`c_baseentity.cpp:3029-3053`) as the client entity list asks it at a latch: the view
/// entity; else nothing without an index or a model; else an entity holding a render handle (`IsVisible`); else one with a
/// move child that should. The handle is `UpdateVisibility`'s (`:1422-1431`): `ShouldDraw() &amp;&amp; !IsDormant()`, where
/// `ShouldDraw` is not `kRenderNone`, a model, no `EF_NODRAW` and not the world (`:1437-1451`). It is recomputed where the
/// engine recomputes it: `SetEffects` on a change (`baseentity_shared.cpp:198-227`), `SetModelPointer` on a new model after
/// `OnNewModel` (`:1782-1792`), `SetDormant` (`:4015-4024`), and the end of `PostDataUpdate` when the parent or `ShouldDraw`
/// changed (`:2646-2656`). An entity is constructed dormant (`:996`) and `SHOULDTRANSMIT_START` wakes it after every
/// `PostDataUpdate` of the packet (engine.dll `CL_ProcessPacketEntities`, `0x180089550`).
/// </summary>
public sealed class ClientEntityVisibilityConformanceTests
{
    private const string Model = "*1";

    private static ClientFrameClock At(float time) => new(time, 0.1f, time);

    private static ClientEntity Created(ClientEntityList list, int index, int renderMode = RenderModes.Normal, int effects = 0)
    {
        ClientEntity entity = list.Create(index);
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = Model;
        entity.RenderMode = renderMode;
        ClientEntityList.SetEffects(entity, effects);
        entity.SimulationTime = 1f;
        list.PostDataUpdate(entity, created: true, At(1f));
        return entity;
    }

    private static void Moved(ClientEntityList list, ClientEntity entity, float x, float time, int? effects = null, int? parent = null)
    {
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkOrigin[0] = x;
        entity.SimulationTime = time;
        if (effects is { } set)
        {
            ClientEntityList.SetEffects(entity, set);
        }

        if (parent is { } moveParent)
        {
            entity.NetworkMoveParent = moveParent;
            entity.ResolvedMoveParent = moveParent;
        }

        list.PostDataUpdate(entity, created: false, At(time));
    }

    [Test]
    public void PostDataUpdate_ACreatedEntityBeforeItsStart_IsDormantWithNoHandle()
    {
        ClientEntityList list = new(_ => false);

        ClientEntity entity = Created(list, 5);

        (entity.IsDormant, entity.HasRenderHandle).ShouldBe((true, false));
    }

    /// <summary>The start wakes it and draws it; the next update's latch lists it. The control: no start, not listed.</summary>
    /// <param name="started">Whether `SHOULDTRANSMIT_START` ran after the creating update.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void PostDataUpdate_AMoveAfterTheStart_ListsAVisibleEntity(bool started)
    {
        ClientEntityList list = new(_ => false);
        ClientEntity entity = Created(list, 5);
        if (started)
        {
            ClientEntityList.NotifyShouldTransmit(entity, transmit: true);
        }

        Moved(list, entity, 10f, 2f);

        entity.IsOnInterpolationList.ShouldBe(started);
    }

    /// <summary>`kRenderNone` fails `ShouldDraw`, so a started entity holds no handle and is not listed.</summary>
    [Test]
    public void PostDataUpdate_AMoveOfARenderNoneEntity_IsNotListed()
    {
        ClientEntityList list = new(_ => false);
        ClientEntity entity = Created(list, 5, RenderModes.None);
        ClientEntityList.NotifyShouldTransmit(entity, transmit: true);

        Moved(list, entity, 10f, 2f);

        (entity.HasRenderHandle, entity.IsOnInterpolationList).ShouldBe((false, false));
    }

    /// <summary>
    /// `EF_NODRAW` received in the moving update: `SetEffects` drops the handle during the receive, before the latch asks.
    /// </summary>
    [Test]
    public void PostDataUpdate_AMoveThatSetsNoDraw_IsNotListedByItsOwnLatch()
    {
        ClientEntityList list = new(_ => false);
        ClientEntity entity = Created(list, 5);
        ClientEntityList.NotifyShouldTransmit(entity, transmit: true);

        Moved(list, entity, 10f, 2f, effects: ClientEntity.NoDrawEffect);

        entity.IsOnInterpolationList.ShouldBeFalse();
    }

    /// <summary>
    /// A `kRenderNone` mover with a visible child is listed by the child walk (`:3041-3049`), the clause a door carrying a
    /// grate passes. The control: the child not visible, the mover not listed.
    /// </summary>
    /// <param name="childVisible">Whether the child holds a handle.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void PostDataUpdate_AnInvisibleParentOfAVisibleChild_IsListed(bool childVisible)
    {
        ClientEntityList list = new(_ => false);
        ClientEntity door = Created(list, 5, RenderModes.None);
        ClientEntity grate = Created(list, 6, childVisible ? RenderModes.Normal : RenderModes.None);
        ClientEntityList.NotifyShouldTransmit(door, transmit: true);
        ClientEntityList.NotifyShouldTransmit(grate, transmit: true);
        Moved(list, grate, 0f, 2f, parent: door.Index);

        Moved(list, door, 10f, 3f);

        door.IsOnInterpolationList.ShouldBe(childVisible);
    }

    /// <summary>`SHOULDTRANSMIT_END` makes the entity dormant and drops its handle (`:2116-2122`), and unlinks its children.</summary>
    [Test]
    public void NotifyShouldTransmit_AnEnd_DropsTheHandleAndTheChildren()
    {
        ClientEntityList list = new(_ => false);
        ClientEntity door = Created(list, 5);
        ClientEntity grate = Created(list, 6);
        ClientEntityList.NotifyShouldTransmit(door, transmit: true);
        ClientEntityList.NotifyShouldTransmit(grate, transmit: true);
        Moved(list, grate, 0f, 2f, parent: door.Index);

        ClientEntityList.NotifyShouldTransmit(door, transmit: false);

        (door.IsDormant, door.HasRenderHandle, door.MoveChildren.Count, grate.MoveParent).ShouldBe((true, false, 0, (ClientEntity?)null));
    }

    /// <summary>An override (the view entity, the local player, `C_SpotlightEnd`) answers before the base's clauses.</summary>
    [Test]
    public void PostDataUpdate_AMoveOfADormantEntityTheOverrideAnswers_IsListed()
    {
        ClientEntityList list = new(entity => entity.Index == 5);
        ClientEntity entity = Created(list, 5);

        Moved(list, entity, 10f, 2f);

        entity.IsOnInterpolationList.ShouldBeTrue();
    }
}
