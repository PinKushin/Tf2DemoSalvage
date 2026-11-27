using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>A demo of one animating prop whose updates set its model, pose parameters, cycle and sequence parity (B870).</summary>
/// <remarks>
/// Shared by the model-reset conformance tests and the window check's wiring test, which both need an update that SETS a
/// model — the moment `OnNewModel` runs in the engine.
/// </remarks>
internal static class SyntheticAnimatingProp
{
    /// <summary>The prop's slot.</summary>
    public const int EntityIndex = 7;

    private const int ClassId = 0;

    /// <summary>One update per frame: tick, model precache index (into <paramref name="models"/>), pose, cycle, parity.</summary>
    /// <param name="models">The model precache table; index 0 is the engine's "no model" and should be empty.</param>
    /// <param name="frames">The updates; the first creates the entity.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models, params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Demo(models, animationLag: null, frames);

    /// <summary>The same, each update also stating an animation time <paramref name="animationLag"/> ticks before it.</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="animationLag">
    /// How far `m_flAnimTime` trails the packet tick, encoded as `SendProxy_AnimTime` does — an offset from the entity's
    /// network base (`EntityState.NetworkBase`); null sends no animation time, so it is the arrival.
    /// </param>
    /// <param name="frames">The updates; the first creates the entity.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        int? animationLag,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Demo(models, animationLag, kinds: null, frames);

    /// <summary>The same, each update of the kind given: an `Enter`, a `Delta` or a `Leave` (B871).</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="animationLag">How far `m_flAnimTime` trails the packet tick; null for none.</param>
    /// <param name="kinds">One per frame; null for `Enter` first and `Delta` after. A `Leave` carries no properties.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        int? animationLag,
        IReadOnlyList<EntityUpdateType>? kinds,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Demo(models, animationLag, kinds, fullPackets: null, frames);

    /// <summary>The same, with the frames whose packet is full (non-delta) named; the first always is.</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="animationLag">How far `m_flAnimTime` trails the packet tick; null for none.</param>
    /// <param name="kinds">One per frame; null for `Enter` first and `Delta` after.</param>
    /// <param name="fullPackets">The indices of the frames sent in a full packet besides the first; null for none.</param>
    /// <param name="frames">The updates.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Demo(
        IReadOnlyList<string> models,
        int? animationLag,
        IReadOnlyList<EntityUpdateType>? kinds,
        IReadOnlySet<int>? fullPackets,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag, kinds, fullPackets, weapon: null, frames);

    /// <summary>
    /// The same entity as a TF weapon of an item (B873): its class reaches `DT_TFWeaponBase` and every update states
    /// `m_iItemDefinitionIndex`, so the client sets its own model over the wire's.
    /// </summary>
    /// <param name="models">The model precache table; a frame's model index 0 is a weapon whose wire names no model.</param>
    /// <param name="item">The item definition index every update states.</param>
    /// <param name="frames">The updates; the first creates the entity.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] WeaponDemo(
        IReadOnlyList<string> models, int item, params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Weapon(models, new TfWeaponSpec { Item = item }, frames);

    /// <summary>The same weapon, owned by a player of the class given, created in the first packet.</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="item">The item definition index every update states.</param>
    /// <param name="ownerClass">The owner's `m_iClass`.</param>
    /// <param name="frames">The updates; the first creates both entities.</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] OwnedWeaponDemo(
        IReadOnlyList<string> models,
        int item,
        int ownerClass,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Weapon(models, new TfWeaponSpec { Item = item, OwnerClass = ownerClass }, frames);

    /// <summary>A TF weapon as <paramref name="weapon"/> describes it (B873).</summary>
    /// <param name="models">The model precache table.</param>
    /// <param name="weapon">The weapon's class, item, owner, viewmodel and the recording's point of view.</param>
    /// <param name="frames">The updates; the first creates the weapon (and its owner, when it has one).</param>
    /// <returns>The demo's bytes.</returns>
    public static byte[] Weapon(
        IReadOnlyList<string> models,
        TfWeaponSpec weapon,
        params (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames) =>
        Build(models, animationLag: null, kinds: null, fullPackets: null, weapon, frames);

    private static byte[] Build(
        IReadOnlyList<string> models,
        int? animationLag,
        IReadOnlyList<EntityUpdateType>? kinds,
        IReadOnlySet<int>? fullPackets,
        TfWeaponSpec? weapon,
        (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames)
    {
        if (kinds is not null && kinds.Count != frames.Length)
        {
            throw new ArgumentException($"{kinds.Count} kinds for {frames.Length} frames; give one per frame", nameof(kinds));
        }

        DemoSchema schema = Schema();

        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        int classId = ClassId;

        if (weapon is not null)
        {
            classId = string.Equals(weapon.ClassName, StickBombClass, StringComparison.Ordinal) ? StickBombClassId : WeaponClassId;
        }

        // A recording made from a player slot is a POV demo whose local player is that slot: its `svc_ServerInfo` says so.
        ServerInfoMessage? serverInfo = weapon?.RecorderSlot is { } recorder ? ServerInfo(recorder, schema) : null;

        List<DemoCommand> commands =
        [
            serverInfo is null
                ? SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol,
                    0,
                    SyntheticDemo.StringTable(ModelPrecache.TableName, [.. models], maxEntries: 8))
                : SyntheticDemo.Packet(
                    SyntheticDemo.DefaultProtocol,
                    0,
                    serverInfo,
                    SyntheticDemo.StringTable(ModelPrecache.TableName, [.. models], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < frames.Length; index++)
        {
            (int tick, int modelIndex, float[] pose, float? cycle, int? parity) = frames[index];

            IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(classId);

            List<DecodedProperty> properties =
            [
                Property(flat, "m_nModelIndex", PropertyValue.FromInt(modelIndex)),
                Property(flat, "m_vecOrigin", PropertyValue.FromVectorXY(64f, 0f)),
                Property(flat, "m_vecOrigin[2]", PropertyValue.FromFloat(0f)),
            ];

            for (int parameter = 0; parameter < pose.Length; parameter++)
            {
                properties.Add(Property(flat, $"{parameter:000}", PropertyValue.FromFloat(pose[parameter])));
            }

            if (animationLag is { } lag)
            {
                // Beside a simulation time on the packet tick, as a real entity sends both: the decode carries the
                // animation time onto the demo's axis through the simulation time's base.
                int networkBase = EntityState.NetworkBase(tick, EntityIndex);
                properties.Add(Property(flat, "m_flAnimTime", PropertyValue.FromInt((tick - lag - networkBase) & 0xff)));
                properties.Add(Property(flat, "m_flSimulationTime", PropertyValue.FromInt((tick - networkBase) & 0xff)));
            }

            if (cycle is { } stated)
            {
                properties.Add(Property(flat, "m_flCycle", PropertyValue.FromFloat(stated)));
            }

            if (parity is { } counter)
            {
                properties.Add(Property(flat, "m_nNewSequenceParity", PropertyValue.FromInt(counter)));
            }

            if (weapon is not null)
            {
                AddWeapon(flat, properties, weapon, index);
            }

            if (weapon?.AnimationTicks is { } animated)
            {
                // As the lag path above: an animation time beside a simulation time on the packet tick.
                int networkBase = EntityState.NetworkBase(tick, EntityIndex);
                properties.Add(Property(flat, "m_flAnimTime", PropertyValue.FromInt((animated[index] - networkBase) & 0xff)));
                properties.Add(Property(flat, "m_flSimulationTime", PropertyValue.FromInt((tick - networkBase) & 0xff)));
            }

            properties.Sort((left, right) => left.Index.CompareTo(right.Index));

            EntityUpdateType kind = kinds?[index] ?? (index == 0 ? EntityUpdateType.Enter : EntityUpdateType.Delta);

            DecodedEntity prop = new(
                EntityIndex,
                classId,
                SerialNumber: kind == EntityUpdateType.Enter ? 3 : 0,
                kind,
                kind == EntityUpdateType.Leave ? [] : properties);

            bool isDelta = index > 0 && fullPackets?.Contains(index) != true;

            // The watcher and the owner first, entities being encoded in ascending slot order; both exist from the first
            // packet on, and the owner is restated at the frame its observer mode changes.
            List<DecodedEntity> updated = [];

            if (weapon?.WatcherTargetSerial is { } targetSerial && index == 0)
            {
                updated.Add(Watcher(decoder, targetSerial));
            }

            if (weapon?.OwnerClass is { } playerClass)
            {
                if (index == 0)
                {
                    updated.Add(Owner(decoder, playerClass, weapon.OwnerObserverMode, weapon.OwnerTeam));
                }
                else if (weapon.OwnerObserverModeChange is { } change && change.Frame == index)
                {
                    updated.Add(OwnerMode(decoder, change.Mode));
                }
            }

            updated.Add(prop);

            byte[] body = decoder.EncodeEntities([.. updated], [], isDelta, 0, out int bits);

            PacketEntitiesMessage entities = new(
                MaxEntries: 64,
                IsDelta: isDelta,
                DeltaFromTick: isDelta ? frames[index - 1].Tick : null,
                BaselineIndex: false,
                UpdatedEntries: updated.Count,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body);

            // A tick-encoded time decodes against the SERVER tick, which `net_Tick` carries (`EntityState.NoteTickEncodedTimes`).
            INetMessage[] messages = animationLag is null && weapon?.AnimationTicks is null
                ? [entities]
                : [new NetTickMessage(tick, 0, 0), entities];

            commands.Add(serverInfo is not null
                ? SyntheticDemo.PacketAfter(serverInfo, tick, messages)
                : SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, messages));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    /// <summary>The weapon's own properties at frame <paramref name="index"/>.</summary>
    private static void AddWeapon(
        IReadOnlyList<FlatProperty> flat, List<DecodedProperty> properties, TfWeaponSpec weapon, int index)
    {
        if (weapon.Item is { } definition && index >= weapon.ItemFromFrame)
        {
            properties.Add(Property(flat, "m_iItemDefinitionIndex", PropertyValue.FromInt(definition)));
        }

        if (weapon.OwnerClass is not null && index >= weapon.OwnerFromFrame)
        {
            properties.Add(Property(
                flat, "m_hOwner", PropertyValue.FromInt(((weapon.OwnerHandleSerial ?? OwnerSerial) << EdictBits) | OwnerIndex)));
        }

        if (weapon.ViewModelIndex is { } viewmodel)
        {
            properties.Add(Property(flat, "m_iViewModelIndex", PropertyValue.FromInt(viewmodel)));
        }

        if (weapon.Sequence is { } sequence)
        {
            properties.Add(Property(flat, "m_nSequence", PropertyValue.FromInt(sequence)));
        }

        if (weapon.DetonatedFromFrame is { } detonated)
        {
            properties.Add(Property(flat, "m_iDetonated", PropertyValue.FromInt(index >= detonated ? 1 : 0)));
        }

        if (weapon.WorldModelIndex is { } world)
        {
            properties.Add(Property(flat, "m_iWorldModelIndex", PropertyValue.FromInt(world)));
        }
    }

    /// <summary>The owner's creating update: its class, its team, and its observer mode when one is given.</summary>
    private static DecodedEntity Owner(EntityDecoder decoder, int playerClass, int? observerMode, int? team)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PlayerClassId);
        List<DecodedProperty> properties = [Property(flat, "m_iClass", PropertyValue.FromInt(playerClass))];

        if (observerMode is { } mode)
        {
            properties.Add(Property(flat, "m_iObserverMode", PropertyValue.FromInt(mode)));
        }

        if (team is { } number)
        {
            properties.Add(Property(flat, "m_iTeamNum", PropertyValue.FromInt(number)));
        }

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        return new DecodedEntity(OwnerIndex, PlayerClassId, OwnerSerial, EntityUpdateType.Enter, properties);
    }

    /// <summary>The owner's update that changes its observer mode.</summary>
    private static DecodedEntity OwnerMode(EntityDecoder decoder, int observerMode) =>
        new(
            OwnerIndex,
            PlayerClassId,
            0,
            EntityUpdateType.Delta,
            [Property(decoder.FlattenedFor(PlayerClassId), "m_iObserverMode", PropertyValue.FromInt(observerMode))]);

    /// <summary>
    /// The recorder as a spectator watching the owner `OBS_MODE_IN_EYE`, its `m_hObserverTarget` carrying
    /// <paramref name="targetSerial"/>; the owner's own is <see cref="OwnerSerial"/>.
    /// </summary>
    private static DecodedEntity Watcher(EntityDecoder decoder, int targetSerial)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(PlayerClassId);
        List<DecodedProperty> properties =
        [
            Property(flat, "m_iObserverMode", PropertyValue.FromInt(ObserverModes.InEye)),
            Property(flat, "m_hObserverTarget", PropertyValue.FromInt((targetSerial << EdictBits) | OwnerIndex)),
        ];

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        return new DecodedEntity(WatcherIndex, PlayerClassId, WatcherSerial, EntityUpdateType.Enter, properties);
    }

    /// <summary>A POV recording's server info, its local player at <paramref name="playerSlot"/>.</summary>
    private static ServerInfoMessage ServerInfo(int playerSlot, DemoSchema schema) => new(
        NetworkProtocol: SyntheticDemo.DefaultProtocol,
        ServerCount: 1,
        IsSourceTv: false,
        IsDedicated: true,
        MapCrc: 0,
        MaxClasses: (ushort)schema.ServerClasses.Count,
        MapHash: new byte[16],
        PlayerSlot: (byte)playerSlot,
        MaxPlayers: 24,
        IntervalPerTick: 0.015f,
        Platform: 'w',
        GameDirectory: "tf",
        Map: "synthetic",
        Skybox: "sky_tf2_04",
        ServerName: "synthetic",
        IsReplay: false);

    private static DecodedProperty Property(IReadOnlyList<FlatProperty> flat, string name, PropertyValue value)
    {
        for (int candidate = 0; candidate < flat.Count; candidate++)
        {
            if (string.Equals(flat[candidate].Property.Name, name, StringComparison.Ordinal))
            {
                return new DecodedProperty(candidate, flat[candidate], value);
            }
        }

        throw new InvalidOperationException($"the fixture schema declares no {name}");
    }

    /// <summary>
    /// One animating prop class: a model index, a position, two pose parameters, a cycle and a parity; and a weapon class
    /// with the same, whose chain reaches `DT_BaseCombatWeapon` and its item (B873).
    /// </summary>
    private static DemoSchema Schema() => new(
        [
            new SendTable("DT_BaseEntity", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.Int, "m_nModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.Int, "m_hOwnerEntity", 1, string.Empty, 0f, 0f, 21, 0),
                new SendProperty(SendPropType.Int, "m_flSimulationTime", 1, string.Empty, 0f, 0f, 8, 0),
                new SendProperty(SendPropType.VectorXY, "m_vecOrigin", 1, string.Empty, -16384f, 16384f, 32, 0),
                new SendProperty(SendPropType.Float, "m_vecOrigin[2]", 1, string.Empty, -16384f, 16384f, 32, 0),
            ]),
            new SendTable("m_flPoseParameter", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Float, "000", 1, string.Empty, 0f, 1f, 32, 0),
                new SendProperty(SendPropType.Float, "001", 1, string.Empty, 0f, 1f, 32, 0),
            ]),
            new SendTable("DT_AnimTimeMustBeFirst", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_flAnimTime", 1, string.Empty, 0f, 0f, 8, 0),
            ]),
            new SendTable("DT_BaseAnimating", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_nSequence", 1, string.Empty, 0f, 0f, 9, 0),
                new SendProperty(SendPropType.Int, "m_nNewSequenceParity", 1, string.Empty, 0f, 0f, 3, 0),
            ]),
            new SendTable("DT_ServerAnimationData", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Float, "m_flCycle", 1, string.Empty, 0f, 1f, 32, 0),
            ]),
            new SendTable("DT_DynamicProp", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "AnimTimeMustBeFirst", 1, "DT_AnimTimeMustBeFirst", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_flPoseParameter", 1, "m_flPoseParameter", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseanimating", 1, "DT_BaseAnimating", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "serveranimdata", 1, "DT_ServerAnimationData", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_ScriptCreatedItem", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iItemDefinitionIndex", 1, string.Empty, 0f, 0f, 16, 0),
            ]),
            new SendTable("DT_BaseCombatWeapon", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_hOwner", 1, string.Empty, 0f, 0f, 21, 0),
                new SendProperty(SendPropType.Int, "m_iViewModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.Int, "m_iWorldModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                new SendProperty(SendPropType.DataTable, "item", 1, "DT_ScriptCreatedItem", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_TFWeaponBase", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.DataTable, "combatweapon", 1, "DT_BaseCombatWeapon", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_WeaponMedigun", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "AnimTimeMustBeFirst", 1, "DT_AnimTimeMustBeFirst", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_flPoseParameter", 1, "m_flPoseParameter", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseanimating", 1, "DT_BaseAnimating", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "serveranimdata", 1, "DT_ServerAnimationData", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "tfweapon", 1, "DT_TFWeaponBase", 0f, 0f, 0, 0),
            ]),
            new SendTable("DT_TFWeaponStickBomb", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "AnimTimeMustBeFirst", 1, "DT_AnimTimeMustBeFirst", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_flPoseParameter", 1, "m_flPoseParameter", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseanimating", 1, "DT_BaseAnimating", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "serveranimdata", 1, "DT_ServerAnimationData", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "tfweapon", 1, "DT_TFWeaponBase", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.Int, "m_iDetonated", 1, string.Empty, 0f, 0f, 1, 0),
            ]),
            new SendTable("DT_TFPlayerClassShared", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iClass", 1, string.Empty, 0f, 0f, 4, 0),
            ]),
            new SendTable("DT_BasePlayer", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iObserverMode", 1, string.Empty, 0f, 0f, 3, 0),
                new SendProperty(SendPropType.Int, "m_hObserverTarget", 1, string.Empty, 0f, 0f, 21, 0),
            ]),
            new SendTable("DT_BaseCombatCharacter", NeedsDecoder: false,
            [
                new SendProperty(SendPropType.Int, "m_iTeamNum", 1, string.Empty, 0f, 0f, 6, 0),
            ]),
            new SendTable("DT_TFPlayer", NeedsDecoder: true,
            [
                new SendProperty(SendPropType.DataTable, "bcc", 1, "DT_BaseCombatCharacter", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "baseplayer", 1, "DT_BasePlayer", 0f, 0f, 0, 0),
                new SendProperty(SendPropType.DataTable, "m_PlayerClass", 1, "DT_TFPlayerClassShared", 0f, 0f, 0, 0),
            ]),
        ],
        [
            new ServerClass(ClassId, "CDynamicProp", "DT_DynamicProp"),
            new ServerClass(WeaponClassId, "CWeaponMedigun", "DT_WeaponMedigun"),
            new ServerClass(PlayerClassId, "CTFPlayer", "DT_TFPlayer"),
            new ServerClass(StickBombClassId, StickBombClass, "DT_TFWeaponStickBomb"),
        ]);

    /// <summary>The weapon's class (B873).</summary>
    private const int WeaponClassId = 1;

    /// <summary>The weapon owner's class, a player that states only `m_iClass`.</summary>
    private const int PlayerClassId = 2;

    /// <summary>The Ullapool Caber's class, whose world model is hard-coded (B873).</summary>
    private const int StickBombClassId = 3;

    /// <summary>`CTFStickBomb`'s server class name.</summary>
    public const string StickBombClass = "CTFStickBomb";

    /// <summary>The owner's slot, below the weapon's so it is encoded first.</summary>
    private const int OwnerIndex = 3;

    /// <summary>The owner's serial, which its handle carries above `MAX_EDICT_BITS`.</summary>
    private const int OwnerSerial = 1;

    /// <summary><c>MAX_EDICT_BITS</c>.</summary>
    private const int EdictBits = 11;

    /// <summary>The owner's slot, as a test names it.</summary>
    public const int OwnerSlot = OwnerIndex;

    /// <summary>The spectator watching the owner in-eye, below the owner so it is encoded first.</summary>
    private const int WatcherIndex = 2;

    private const int WatcherSerial = 1;

    /// <summary>The watcher's slot, as a test names it: a POV demo recorded by it has local player slot one less.</summary>
    public const int WatcherSlot = WatcherIndex;

    /// <summary>The owner's serial, as a test names it.</summary>
    public const int OwnerSerialNumber = OwnerSerial;
}

/// <summary>What <see cref="SyntheticAnimatingProp.Weapon"/> builds (B873).</summary>
internal sealed record TfWeaponSpec
{
    /// <summary>The server class: `CWeaponMedigun`, or <see cref="SyntheticAnimatingProp.StickBombClass"/>.</summary>
    public string ClassName { get; init; } = "CWeaponMedigun";

    /// <summary>The item definition index, or null for a weapon that states none.</summary>
    public int? Item { get; init; }

    /// <summary>The first frame that states the item.</summary>
    public int ItemFromFrame { get; init; }

    /// <summary>The owner's `m_iClass`, or null for no owner.</summary>
    public int? OwnerClass { get; init; }

    /// <summary>The first frame whose `m_hOwner` names the owner.</summary>
    public int OwnerFromFrame { get; init; }

    /// <summary>The serial `m_hOwner` carries; null for the owner's own, another for a stale handle.</summary>
    public int? OwnerHandleSerial { get; init; }

    /// <summary>The owner's `m_iObserverMode`, or null for unsent.</summary>
    public int? OwnerObserverMode { get; init; }

    /// <summary>The recording's local player slot — `svc_ServerInfo`'s — or null for none sent.</summary>
    public int? RecorderSlot { get; init; }

    /// <summary>`m_iViewModelIndex` every frame states, or null.</summary>
    public int? ViewModelIndex { get; init; }

    /// <summary>`m_nSequence` every frame states, or null.</summary>
    public int? Sequence { get; init; }

    /// <summary>The first frame whose `m_iDetonated` is 1 (0 before), or null to send none.</summary>
    public int? DetonatedFromFrame { get; init; }

    /// <summary>The owner's `m_iTeamNum`, or null for unsent.</summary>
    public int? OwnerTeam { get; init; }

    /// <summary>The frame at which the owner's `m_iObserverMode` becomes the mode given, or null for never.</summary>
    public (int Frame, int Mode)? OwnerObserverModeChange { get; init; }

    /// <summary>
    /// The serial a spectator's `m_hObserverTarget` carries as it watches the owner in-eye, from the first packet; null for
    /// no spectator. <see cref="SyntheticAnimatingProp.OwnerSerialNumber"/> is the owner's own.
    /// </summary>
    public int? WatcherTargetSerial { get; init; }

    /// <summary>`m_iWorldModelIndex` every frame states, or null.</summary>
    public int? WorldModelIndex { get; init; }

    /// <summary>Each frame's `m_flAnimTime` as a demo tick, one per frame; null to send none.</summary>
    public IReadOnlyList<int>? AnimationTicks { get; init; }
}
