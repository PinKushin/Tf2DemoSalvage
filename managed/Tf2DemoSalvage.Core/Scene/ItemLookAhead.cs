using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The look-ahead's answer: each <c>(class name, item)</c> pair, and every model an item entity's wire named.
/// </summary>
/// <remarks>
/// **The wire models are what the client draws for a wearable** (D283 group D): the server resolves a worn item with the
/// wearer's backpack style and networks the model (`CEconWearable::InternalSetPlayerDisplayModel`, econ_wearable.cpp:66-99;
/// `UpdateModelToClass`, econ_entity.cpp:382-420, server only), and `CTFWearable::GetWorldModelIndex` draws that index
/// (tf_item_wearable.cpp:453-509). An attribute style (`item style override`, `style changes on strange level`) needs no
/// list of its own: `GetItemStyle` (econ_item_view.cpp:731-783) is shared code that asks those attributes before the
/// backpack, so the server's networked model already carries it.
/// </remarks>
public sealed class CarriedItems : HashSet<(string ClassName, int Item)>
{
    /// <summary>Every model an item entity's <c>m_iWorldModelIndex</c> or <c>m_nModelIndex</c> named, through the precache tables.</summary>
    public HashSet<string> WireModels { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Every <c>(class name, m_iItemDefinitionIndex)</c> a recording's entities ever carry: D287's look-ahead, the one step
/// above Valve that holds each worn item's models from level load (finding 118, "Group D, the plan after the measurements").
/// </summary>
/// <remarks>
/// **The host's own decode steps, and nothing else** (<c>DemoHost.ReadDataTables</c> and its packet path):
/// <c>SendTableParser</c>, <c>EntityDecoder</c>, an <c>EntityStateTable</c> given the server class names, the baselines
/// routed by <c>BaselineBuilder.Route</c> (early ones once the schema arrives), and each snapshot applied. No host frame, no
/// timeline. Measured with the `item-pass` probe: 1.6 s on z1800 and 3.2 s on a 2026 match, against 56 s and 126 s for a
/// timeline build, with every pair the timeline holds.
/// </remarks>
public static class ItemLookAhead
{
    /// <summary>The pairs, over a whole demo file: its header's protocol and every command after it.</summary>
    /// <param name="file">The demo's bytes, header included.</param>
    /// <returns>Each distinct pair.</returns>
    /// <exception cref="System.IO.InvalidDataException">The file is not a demo.</exception>
    /// <exception cref="System.IO.EndOfStreamException">The file is shorter than a header.</exception>
    public static CarriedItems Collect(ReadOnlyMemory<byte> file)
    {
        // The header first, so a short file throws the header's own exception rather than the slice's.
        ushort protocol = (ushort)DemoHeader.Parse(file.Span).NetworkProtocol;

        return Collect(DemoCommandReader.Read(file[DemoHeader.SizeBytes..]), protocol);
    }

    /// <summary>The pairs, over every command.</summary>
    /// <param name="commands">The demo's commands, from after its header.</param>
    /// <param name="protocol">The demo's network protocol.</param>
    /// <returns>Each distinct pair.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="commands"/> is null.</exception>
    public static CarriedItems Collect(IEnumerable<DemoCommand> commands, ushort protocol)
    {
        ArgumentNullException.ThrowIfNull(commands);

        NetDecodeState state = new() { NetworkProtocol = protocol };
        EntityDecoder? decoder = null;
        EntityStateTable? table = null;
        List<INetMessage> early = [];
        CarriedItems pairs = [];
        ModelPrecache precache = new();

        foreach (DemoCommand command in commands)
        {
            if (command.Type == DemoCommandType.DataTables)
            {
                DemoSchema schema = SendTableParser.Parse(command.Payload.Span, protocol);
                decoder = new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
                table = new EntityStateTable(decoder);
                foreach (ServerClass serverClass in schema.ServerClasses)
                {
                    table.SetClassName(serverClass.Id, serverClass.ClassName);
                }

                foreach (INetMessage baseline in early)
                {
                    BaselineBuilder.Route(baseline, state, decoder);
                }

                early.Clear();
                continue;
            }

            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                // The two model tables, as the timeline build keeps them, so an index resolves to the name it had then.
                switch (message)
                {
                    case CreateStringTableMessage { Name: ModelPrecache.TableName } created:
                        precache.Replace(created.Entries);
                        break;
                    case CreateStringTableMessage { Name: ModelPrecache.DynamicTableName } created:
                        precache.ReplaceDynamic(created.Entries);
                        break;
                    case UpdateStringTableMessage updated when state.StringTableName(updated.TableId) == ModelPrecache.TableName:
                        precache.Apply(updated.Entries);
                        break;
                    case UpdateStringTableMessage updated when state.StringTableName(updated.TableId) == ModelPrecache.DynamicTableName:
                        precache.ApplyDynamic(updated.Entries);
                        break;
                    default:
                        break;
                }

                if (decoder is null || table is null)
                {
                    if (message is CreateStringTableMessage or UpdateStringTableMessage)
                    {
                        early.Add(message);
                    }

                    continue;
                }

                if (BaselineBuilder.Route(message, state, decoder))
                {
                    continue;
                }

                table.NoteClock(message, command.Type, command.Tick);
                if (message is not PacketEntitiesMessage { LengthBits: > 0 } snapshot || table.Drops(snapshot))
                {
                    continue;
                }

                IReadOnlyList<DecodedEntity> wire = decoder.Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits);
                foreach (DecodedEntity applied in table.ApplySnapshot(wire, snapshot.IsDelta))
                {
                    if (table.TryGet(applied.EntityIndex, out EntityState? entity) &&
                        entity.ItemDefinitionIndex() is { } item &&
                        entity.ClassName is { } name)
                    {
                        pairs.Add((name, item));

                        // The model the wire names, the index the timeline's `ModelFor` reads for a track (an item entity
                        // is never a rope, its third choice).
                        if ((entity.WorldModelIndex() ?? entity.ModelIndex()) is { } index &&
                            precache.Path(ModelPrecache.Unpack(index, protocol)) is { Length: > 0 } model)
                        {
                            pairs.WireModels.Add(model);
                        }
                    }
                }
            }
        }

        return pairs;
    }
}
