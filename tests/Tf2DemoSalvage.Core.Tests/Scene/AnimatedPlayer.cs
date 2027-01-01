using System;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// One player on a client, received by packets and stepped by frames in the order the client runs them: his animation, then his
/// `OnDataChanged` (`cdll_client_int.cpp:2189`, `:2194`).
/// </summary>
internal sealed class AnimatedPlayer
{
    /// <summary>His entity index.</summary>
    public const int Index = 3;

    private const int Serial = 5;
    private const int Spy = 8;

    private readonly ClientEntityPackets _packets;
    private readonly EntityStateTable _table = new(EntityBaselines.None);
    private bool _entered;

    /// <summary>A client-animated spy on the given model.</summary>
    /// <param name="facts">His model.</param>
    /// <param name="recorder">Whether he is the local player.</param>
    /// <param name="ground">The ground's normal under a kart; null for none met.</param>
    /// <param name="attribute">An item definition's attribute, by name; null for no items.</param>
    /// <param name="install">What answers his attribute hooks; null for none.</param>
    public AnimatedPlayer(
        ModelFacts facts, bool recorder = false, Vector3? ground = null, Func<int, string, int?>? attribute = null, IModelFacts? install = null)
    {
        List = new ClientEntityList(_ => true, _ => facts)
        {
            LocalPlayer = recorder ? Index : 0,
            IntervalPerTick = 0.015f,
            ClassModel = static _ => "class.mdl",
            KartGround = (_, _) => _ => ground,
            ItemDefinitionAttribute = attribute,
            Install = () => install,
        };
        _packets = new ClientEntityPackets(List, _ => false, animating: _ => true, player: _ => true);
        Receive(
            Property("DT_TFPlayerClassShared", "m_iClass", Spy),
            Property("DT_BaseAnimating", "m_bClientSideAnimation", 1),
            Property("DT_BasePlayer", "m_fFlags", PlayerActivityState.OnGround));
        List.ProcessOnDataChangedEvents(0f);
    }

    /// <summary>The client's entities.</summary>
    public ClientEntityList List { get; }

    /// <summary>Him.</summary>
    public ClientEntity Entity => List.Get(Index)!;

    /// <summary>An integer property.</summary>
    public static DecodedProperty Property(string table, string name, int value) =>
        Property(table, name, PropertyValue.FromInt(value), SendPropType.Int);

    /// <summary>A float property.</summary>
    public static DecodedProperty Property(string table, string name, float value) =>
        Property(table, name, PropertyValue.FromFloat(value), SendPropType.Float);

    private static DecodedProperty Property(string table, string name, PropertyValue value, SendPropType type) =>
        new(0, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);

    /// <summary>A packet that carries the given properties.</summary>
    public void Receive(params DecodedProperty[] properties)
    {
        DecodedEntity entity = new(
            Index,
            1,
            _entered ? 0 : Serial,
            _entered ? EntityUpdateType.Delta : EntityUpdateType.Enter,
            [.. properties.Select(static (property, index) => property with { Index = index })]);
        _entered = true;
        _table.Apply(entity);
        _packets.Apply([entity], _table, new ClientFrameClock(1f, 0.1f, 1f));
    }

    /// <summary>A packet that puts a weapon with the given properties in his hands, or changes the one there.</summary>
    public void Hold(params DecodedProperty[] properties)
    {
        const int Weapon = 9, WeaponSerial = 4;
        bool there = _table.TryGet(Weapon, out _);

        _table.Apply(new DecodedEntity(
            Weapon,
            2,
            there ? 0 : WeaponSerial,
            there ? EntityUpdateType.Delta : EntityUpdateType.Enter,
            [.. properties.Select(static (property, index) => property with { Index = index })]));
        Receive(Property("DT_BaseCombatCharacter", "m_hActiveWeapon", Weapon | (WeaponSerial << 11)));
    }

    /// <summary>One frame.</summary>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    public void Frame(float curTime, float frameTime = 0.015f)
    {
        Animate(List, curTime, frameTime);
        List.ProcessOnDataChangedEvents(curTime);
    }

    /// <summary>A frame's animation alone, on this client or a copy of it.</summary>
    public void Animate(ClientEntityList list, float curTime, float frameTime = 0.015f) =>
        list.UpdateClientSideAnimations(new ClientFrameClock(curTime, 0.1f, curTime), frameTime, tick: 10, entities: _table);
}
