using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A recording's vision inputs written by hand, command by command, and played through a <see cref="VisionStep"/> as
/// `TfWeaponModels` runs it: every read packet's inputs, one render, then the frame's `OnDataChanged`s
/// (`cdll_client_int.cpp:2151`, `:2194`). The local player is slot <see cref="Local"/>, every object serial 1.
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
        Step = new VisionStep(Facts);
        Step.Apply(new VisionInput(VisionInputKind.LocalSlot, Local));
    }

    private readonly List<(int Tick, VisionInput[] Inputs)> _commands = [];

    private int _read;

    /// <summary>The facts, which record every `vision_opt_in_flags` hook asked.</summary>
    public RecordingWeaponFacts Facts { get; }

    /// <summary>The state the frames played so far left.</summary>
    public VisionStep Step { get; }

    /// <summary>One `Packet` command at a tick, with its inputs in order.</summary>
    public VisionScript Read(int tick, params VisionInput[] inputs)
    {
        _commands.Add((tick, inputs));
        return this;
    }

    /// <summary>One frame reading every unread command through a tick.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision`.</param>
    /// <returns>The flags its render computed, before its `OnDataChanged`s.</returns>
    public LocalVisionFlags Frame(int tick, bool spectatePyrovision = false)
    {
        List<int> changed = [];

        for (; _read < _commands.Count && _commands[_read].Tick <= tick; _read++)
        {
            foreach (VisionInput input in _commands[_read].Inputs)
            {
                Step.Apply(input);

                if (input.Kind is VisionInputKind.Entity or VisionInputKind.Updated && !changed.Contains(input.Slot))
                {
                    changed.Add(input.Slot);
                }
            }

            Step.EndPacket();
        }

        LocalVisionFlags drawn = Step.Render(spectatePyrovision);
        Step.CommitRender();
        changed.ForEach(Step.DataChanged);
        Step.ClearChanged();
        return drawn;
    }

    /// <summary>One frame a tick, from 1 through <paramref name="tick"/>.</summary>
    /// <param name="tick">The last tick played.</param>
    /// <returns>This script.</returns>
    public VisionScript PlayTo(int tick)
    {
        for (int at = 1; at <= tick; at++)
        {
            Frame(at);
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
    /// <param name="slot">Its slot.</param>
    /// <param name="item">Its definition.</param>
    /// <param name="parity">`m_iReapplyProvisionParity`.</param>
    /// <param name="owner">The player's slot.</param>
    /// <param name="bottleActive">A canteen's `m_bActive`; null for no canteen.</param>
    public static VisionInput Item(int slot, int item, int parity, int owner, bool? bottleActive = null) =>
        new(
            VisionInputKind.Entity,
            slot,
            new VisionEntity(
                slot, 1, Player: false, parity, TfWeapon: false, Disguise: false, ProvidesOnActive: false, Handle(owner), null, null,
                new AttributeSource(item, null, null), null, OnTarget: false, [], 0, FreezeCam: false, null, bottleActive));

    /// <summary>The holiday turning on or off.</summary>
    public static VisionInput Holiday(bool on) => new(VisionInputKind.Holiday, On: on);

    /// <summary>A handle to a slot's serial-1 object.</summary>
    public static int Handle(int slot) => slot | (1 << EntityState.EdictBitCount);
}
