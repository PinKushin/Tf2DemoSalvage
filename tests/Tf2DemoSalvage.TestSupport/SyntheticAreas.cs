using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>A demo whose one player, the local one, is sent area bits or not (B1214): areas 2 to 7, portal 9.</summary>
internal static class SyntheticAreas
{
    /// <param name="sourceTv">Whether <c>svc_ServerInfo</c> says SourceTV recorded it.</param>
    /// <param name="sent">Whether he is sent the bits.</param>
    /// <param name="areas">Whether his area array is among them; without it he is sent portal byte 1 alone.</param>
    /// <param name="occluder">
    /// Whether the world and an occluder are there too (B1229): number 3, on at tick 1 and off at 10, when the world says other sizes than it began with.
    /// </param>
    /// <returns>The demo's commands, to tick 20.</returns>
    public static List<DemoCommand> Demo(bool sourceTv, bool sent, bool areas = true, bool occluder = false)
    {
        DemoSchema schema = new(
            [
                .. occluder
                    ?
                    [
                        new SendTable("DT_WORLD", NeedsDecoder: true, [SyntheticFog.NoScale("m_flMaxOccludeeArea"), SyntheticFog.NoScale("m_flMinOccluderArea")]),
                        new SendTable("DT_FuncOccluder", NeedsDecoder: true, [SyntheticFog.Int("m_bActive", 1), SyntheticFog.Int("m_nOccluderIndex", 10)]),
                    ]
                    : System.Array.Empty<SendTable>(),
                new SendTable("m_chAreaBits", NeedsDecoder: false, [SyntheticFog.Int("000", 8)]),
                new SendTable("m_chAreaPortalBits", NeedsDecoder: false, [SyntheticFog.Int("001", 8)]),
                new SendTable("DT_Local", NeedsDecoder: false,
                [
                    new SendProperty(SendPropType.DataTable, "m_chAreaBits", 0, "m_chAreaBits", 0f, 0f, 0, 0),
                    new SendProperty(SendPropType.DataTable, "m_chAreaPortalBits", 0, "m_chAreaPortalBits", 0f, 0f, 0, 0),
                    SyntheticFog.Int("m_iHideHUD", 8),
                ]),
                new SendTable("DT_TFPlayer", NeedsDecoder: true,
                    [new SendProperty(SendPropType.DataTable, "localdata", 0, "DT_Local", 0f, 0f, 0, 0)]),
            ],
            [
                new ServerClass(0, "CTFPlayer", "DT_TFPlayer"),
                .. occluder ? [new ServerClass(1, "CWorld", "DT_WORLD"), new ServerClass(2, "CFuncOccluder", "DT_FuncOccluder")] : System.Array.Empty<ServerClass>(),
            ]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(0);
        List<DecodedProperty> player = [SyntheticFog.Property(flat, "m_iHideHUD", PropertyValue.FromInt(8))];

        if (sent && areas)
        {
            player.Add(SyntheticFog.Property(flat, "000", PropertyValue.FromInt(0xFC)));
        }

        if (sent)
        {
            player.Add(SyntheticFog.Property(flat, "001", PropertyValue.FromInt(2)));
            player.Sort(static (a, b) => a.Index.CompareTo(b.Index));
        }

        List<DecodedEntity> all = [new DecodedEntity(1, 0, 1, EntityUpdateType.Enter, player)];
        List<DemoCommand> later = [];

        if (occluder)
        {
            IReadOnlyList<FlatProperty> world = decoder.FlattenedFor(1), one = decoder.FlattenedFor(2);
            all.Insert(0, new DecodedEntity(0, 1, 1, EntityUpdateType.Enter, Sizes(world, 10f, 1f)));
            all.Add(new DecodedEntity(
                2, 2, 1, EntityUpdateType.Enter,
                [SyntheticFog.Property(one, "m_bActive", PropertyValue.FromInt(1)), SyntheticFog.Property(one, "m_nOccluderIndex", PropertyValue.FromInt(3))]));
            later.Add(SyntheticFog.Entities(
                decoder, 10, 640,
                [
                    new DecodedEntity(0, 1, 1, EntityUpdateType.Delta, Sizes(world, 50f, 60f)),
                    new DecodedEntity(2, 2, 1, EntityUpdateType.Delta, [SyntheticFog.Property(one, "m_bActive", PropertyValue.FromInt(0))]),
                ]));
        }

        // A player's own recording has his view.
        DemoCommand entered = SyntheticFog.Entities(decoder, 1, null, all, new NetTickMessage(640, 0, 0));

        return
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticPlayer.ServerInfo(0.015625f, sourceTv: sourceTv)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.SignonFull(),
            entered with { Prologue = sourceTv ? entered.Prologue : SyntheticPlayer.ViewPrologue((64f, 0f, 64f)) },
            .. later,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 20),
        ];

        static List<DecodedProperty> Sizes(IReadOnlyList<FlatProperty> world, float occludee, float least) =>
        [
            SyntheticFog.Property(world, "m_flMaxOccludeeArea", PropertyValue.FromFloat(occludee)),
            SyntheticFog.Property(world, "m_flMinOccluderArea", PropertyValue.FromFloat(least)),
        ];
    }}
