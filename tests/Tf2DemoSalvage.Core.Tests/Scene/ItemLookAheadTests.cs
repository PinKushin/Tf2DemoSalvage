using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// D287's look-ahead: every <c>(class name, m_iItemDefinitionIndex)</c> a recording's entities ever carry, read by the
/// host's own decode steps with no timeline (finding 118, "Group D, the plan after the measurements").
/// </summary>
public sealed class ItemLookAheadTests
{
    private const int WearableClass = 0;

    private const int WrenchClass = 1;

    private const int PropClass = 2;

    private const int Serial = 3;

    [Test]
    public void Collect_ItemsOnEnterAndOnALaterDelta_HoldsEveryPairOnce()
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_ScriptCreatedItem", NeedsDecoder: true, [SyntheticFog.Int("m_iItemDefinitionIndex", 16)]),
                new SendTable("DT_Plain", NeedsDecoder: true, [SyntheticFog.Int("m_nSkin", 8)]),
            ],
            [
                new ServerClass(WearableClass, "CTFWearable", "DT_ScriptCreatedItem"),
                new ServerClass(WrenchClass, "CTFWrench", "DT_ScriptCreatedItem"),
                new ServerClass(PropClass, "CDynamicProp", "DT_Plain"),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        IReadOnlyList<FlatProperty> item = decoder.FlattenedFor(WearableClass);
        IReadOnlyList<FlatProperty> plain = decoder.FlattenedFor(PropClass);

        byte[] demo = SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(schema),
            SyntheticFog.Entities(
                decoder,
                1,
                null,
                [
                    new DecodedEntity(10, WearableClass, Serial, EntityUpdateType.Enter, [Item(item, 133)]),
                    new DecodedEntity(11, WrenchClass, Serial, EntityUpdateType.Enter, [Item(item, 329)]),
                    new DecodedEntity(12, PropClass, Serial, EntityUpdateType.Enter, [SyntheticFog.Property(plain, "m_nSkin", PropertyValue.FromInt(1))]),
                ]),
            SyntheticFog.Entities(
                decoder, 2, 1, [new DecodedEntity(10, WearableClass, Serial, EntityUpdateType.Delta, [Item(item, 5869)])]),
            SyntheticFog.Entities(
                decoder, 3, 2, [new DecodedEntity(11, WrenchClass, Serial, EntityUpdateType.Delta, [Item(item, 329)])]),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 4));

        ReadOnlyMemory<byte> file = demo;
        IReadOnlySet<(string ClassName, int Item)> pairs =
            ItemLookAhead.Collect(DemoCommandReader.Read(file[DemoHeader.SizeBytes..]), SyntheticDemo.DefaultProtocol);

        pairs.OrderBy(pair => pair.Item).ShouldBe([("CTFWearable", 133), ("CTFWrench", 329), ("CTFWearable", 5869)]);
    }

    private static DecodedProperty Item(IReadOnlyList<FlatProperty> flat, int definition) =>
        SyntheticFog.Property(flat, "m_iItemDefinitionIndex", PropertyValue.FromInt(definition));
}
