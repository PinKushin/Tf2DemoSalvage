using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// A model-less <c>CTFPlayer</c> (entity 1) and a prop hanging from him by <c>moveparent</c> (entity 2), each sent only
/// on the ticks a test names (B891 round 23): the player's move child, a weapon or wearable in a real match.
/// </summary>
internal static class SyntheticPlayerWithChild
{
    public const int PlayerEntityIndex = 1;

    public const int ChildEntityIndex = 2;

    public const string ChildModel = "models/props_gameplay/door.mdl";

    private const int PlayerClassId = 0;

    private const int ChildClassId = 1;

    private const int Serial = 1;

    /// <summary>`EF_NODRAW`.</summary>
    private const int NoDraw = 0x020;

    private static DemoSchema Schema() => new(
        [
            new SendTable("DT_BaseEntity", NeedsDecoder: true,
            [
                UnsignedInt("m_nModelIndex", bits: 13),
                UnsignedInt("m_fEffects", bits: 11),
                Vector("m_vecOrigin"),
                UnsignedInt("moveparent", bits: 21),
            ]),
            new SendTable("DT_SyntheticPlayer", NeedsDecoder: true, [Table("baseclass", "DT_BaseEntity")]),
            new SendTable("DT_SyntheticChild", NeedsDecoder: true, [Table("baseclass", "DT_BaseEntity")]),
        ],
        [
            new ServerClass(PlayerClassId, "CTFPlayer", "DT_SyntheticPlayer"),
            new ServerClass(ChildClassId, "CDynamicProp", "DT_SyntheticChild"),
        ]);

    /// <summary>The demo: both enter at the first tick of either list, then each is sent at its own ticks.</summary>
    /// <param name="recorderSlot">`svc_ServerInfo`'s player slot: 0 makes the player the recorder.</param>
    /// <param name="player">Each tick the player is sent, his X and whether he is `EF_NODRAW`.</param>
    /// <param name="child">Each tick the child is sent, its X and whether it is `EF_NODRAW`.</param>
    /// <returns>The demo.</returns>
    public static byte[] Demo(
        byte recorderSlot,
        IReadOnlyList<(int Tick, float X, bool Hidden)> player,
        IReadOnlyList<(int Tick, float X, bool Hidden)> child)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(child);

        DemoSchema schema = Schema();
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                0,
                ServerInfo(recorderSlot),
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, ChildModel], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        if (player[0].Tick != child[0].Tick)
        {
            throw new ArgumentException("the player and the child enter at one tick", nameof(child));
        }

        SortedSet<int> ticks = [];
        ticks.UnionWith(player.Select(update => update.Tick));
        ticks.UnionWith(child.Select(update => update.Tick));
        int? previous = null;

        foreach (int tick in ticks)
        {
            List<DecodedEntity> entities = [];

            foreach ((int Tick, float X, bool Hidden) update in player.Where(update => update.Tick == tick))
            {
                entities.Add(Entity(decoder, PlayerEntityIndex, PlayerClassId, previous is null, new()
                {
                    ["m_fEffects"] = PropertyValue.FromInt(update.Hidden ? NoDraw : 0),
                    ["m_vecOrigin"] = PropertyValue.FromVector(update.X, 0f, 0f),
                }));
            }

            foreach ((int Tick, float X, bool Hidden) update in child.Where(update => update.Tick == tick))
            {
                Dictionary<string, PropertyValue> values = new()
                {
                    ["m_fEffects"] = PropertyValue.FromInt(update.Hidden ? NoDraw : 0),
                    ["m_vecOrigin"] = PropertyValue.FromVector(update.X, 0f, 0f),
                };

                if (previous is null)
                {
                    values["m_nModelIndex"] = PropertyValue.FromInt(1);
                    values["moveparent"] = PropertyValue.FromInt(PlayerEntityIndex | (Serial << 11));
                }

                entities.Add(Entity(decoder, ChildEntityIndex, ChildClassId, previous is null, values));
            }

            byte[] body = decoder.EncodeEntities(entities, [], isDelta: previous is not null, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol,
                tick,
                new PacketEntitiesMessage(
                    MaxEntries: 1024,
                    IsDelta: previous is not null,
                    DeltaFromTick: previous,
                    BaselineIndex: false,
                    UpdatedEntries: entities.Count,
                    LengthBits: bits,
                    UpdateBaseline: false,
                    Body: body)));
            previous = tick;
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }

    private static DecodedEntity Entity(
        EntityDecoder decoder, int entityIndex, int classId, bool enter, Dictionary<string, PropertyValue> values)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(classId);
        List<DecodedProperty> properties = [];

        foreach ((string name, PropertyValue value) in values)
        {
            int index = -1;

            for (int at = 0; at < flat.Count; at++)
            {
                if (string.Equals(flat[at].Property.Name, name, StringComparison.Ordinal))
                {
                    index = at;
                    break;
                }
            }

            if (index < 0)
            {
                throw new InvalidOperationException($"no flattened property named '{name}'");
            }

            properties.Add(new DecodedProperty(index, flat[index], value));
        }

        properties.Sort((left, right) => left.Index.CompareTo(right.Index));

        return new DecodedEntity(
            entityIndex, classId, Serial, enter ? EntityUpdateType.Enter : EntityUpdateType.Delta, properties);
    }

    private static ServerInfoMessage ServerInfo(byte playerSlot) => new(
        NetworkProtocol: SyntheticDemo.DefaultProtocol,
        ServerCount: 1,
        IsSourceTv: false,
        IsDedicated: true,
        MapCrc: 0,
        MaxClasses: 2,
        MapHash: new byte[16],
        PlayerSlot: playerSlot,
        MaxPlayers: 24,
        IntervalPerTick: 0.015f,
        Platform: 'w',
        GameDirectory: "tf",
        Map: "cp_process_f12",
        Skybox: "sky_tf2_04",
        ServerName: "synthetic",
        IsReplay: false);

    private static SendProperty UnsignedInt(string name, int bits) =>
        new(SendPropType.Int, name, 1 << 3, string.Empty, 0f, 0f, bits, 0);

    private static SendProperty Table(string name, string referenced) =>
        new(SendPropType.DataTable, name, 0, referenced, 0f, 0f, 0, 0);

    private static SendProperty Vector(string name) =>
        new(SendPropType.Vector, name, 0, string.Empty, -16384f, 16384f, 32, 0);
}
