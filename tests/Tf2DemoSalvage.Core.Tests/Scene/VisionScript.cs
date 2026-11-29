using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A recording's vision inputs written by hand, command by command, as <c>TfWeaponModels.Packet</c> records them (B873
/// review 12d): the local player is slot <see cref="Local"/>, every object serial 1.
/// </summary>
internal sealed class VisionScript
{
    /// <summary>The local player's slot.</summary>
    public const int Local = 1;

    /// <summary>An item whose `vision_opt_in_flags` grants Pyrovision.</summary>
    public const int Goggles = 9001;

    /// <summary>An item whose `vision_opt_in_flags` ORs the Halloween bit.</summary>
    public const int HalloweenItem = 9002;

    /// <summary>An item that grants nothing.</summary>
    public const int Plain = 9003;

    public VisionScript()
    {
        Facts = new RecordingWeaponFacts(null, new Dictionary<string, ModelFacts>())
        {
            Pyrovision = new HashSet<int> { Goggles },
            HalloweenBit = new HashSet<int> { HalloweenItem },
        };
        History.Facts = Facts;
        History.Record(new VisionInput(VisionInputKind.LocalSlot, Local));
    }

    /// <summary>The facts, which record every `vision_opt_in_flags` hook asked.</summary>
    public RecordingWeaponFacts Facts { get; }

    /// <summary>The recording.</summary>
    public LocalVisionHistory History { get; } = new();

    /// <summary>One `Packet` command at a tick, with its inputs in order.</summary>
    public VisionScript Read(int tick, params VisionInput[] inputs)
    {
        History.NoteRead(tick);

        foreach (VisionInput input in inputs)
        {
            History.Record(input);
        }

        return this;
    }

    /// <summary>Commands carrying nothing, one at each tick from <paramref name="from"/> through <paramref name="to"/>.</summary>
    public VisionScript Through(int from, int to)
    {
        for (int tick = from; tick <= to; tick++)
        {
            History.NoteRead(tick);
        }

        return this;
    }

    /// <summary><paramref name="count"/> commands carrying nothing, all at one tick.</summary>
    public VisionScript Repeat(int count, int tick)
    {
        for (int read = 0; read < count; read++)
        {
            History.NoteRead(tick);
        }

        return this;
    }

    /// <summary>A player's facts.</summary>
    public static VisionInput Player(
        int slot, int team = 2, int? freezeTarget = null, int parity = 0, int? activeWeapon = null, IReadOnlyList<int>? myWeapons = null) =>
        new(
            VisionInputKind.Entity,
            slot,
            new VisionEntity(
                slot, 1, Player: true, parity, TfWeapon: false, Disguise: false, ProvidesOnActive: false, null, null, null,
                new AttributeSource(null, null, []), activeWeapon is { } active ? Handle(active) : null, OnTarget: false,
                myWeapons ?? [], team, FreezeCam: freezeTarget is not null, freezeTarget is { } target ? Handle(target) : null));

    /// <summary>A TF weapon whose item provides only while it is active (`provide_on_active`), carried by a player.</summary>
    public static VisionInput ProvideOnActiveWeapon(int slot, int item, int owner, int parity = 0) =>
        new(
            VisionInputKind.Entity,
            slot,
            new VisionEntity(
                slot, 1, Player: false, parity, TfWeapon: true, Disguise: false, ProvidesOnActive: true, Handle(owner), Handle(owner),
                null, new AttributeSource(item, null, null), null, OnTarget: false, [], 0, FreezeCam: false, null));

    /// <summary>The client object in a slot released as its packet is applied.</summary>
    public static VisionInput Released(int slot) => new(VisionInputKind.Released, slot);

    /// <summary>An entity in the packet whose facts did not change, its `OnDataChanged` queued all the same.</summary>
    public static VisionInput Updated(int slot) => new(VisionInputKind.Updated, slot);

    /// <summary>An econ item's facts: its definition, its parity, and the player it is owned by.</summary>
    public static VisionInput Item(int slot, int item, int parity, int owner) =>
        new(
            VisionInputKind.Entity,
            slot,
            new VisionEntity(
                slot, 1, Player: false, parity, TfWeapon: false, Disguise: false, ProvidesOnActive: false, Handle(owner), null, null,
                new AttributeSource(item, null, null), null, OnTarget: false, [], 0, FreezeCam: false, null));

    /// <summary>The holiday turning on or off.</summary>
    public static VisionInput Holiday(bool on) => new(VisionInputKind.Holiday, On: on);

    /// <summary>A handle to a slot's serial-1 object.</summary>
    public static int Handle(int slot) => slot | (1 << EntityState.EdictBitCount);
}
