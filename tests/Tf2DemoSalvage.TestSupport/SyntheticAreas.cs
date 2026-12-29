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
    /// <returns>The demo's commands, to tick 20.</returns>
    public static List<DemoCommand> Demo(bool sourceTv, bool sent, bool areas = true)
    {
        DemoSchema schema = new(
            [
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
            [new ServerClass(0, "CTFPlayer", "DT_TFPlayer")]);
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

        // A player's own recording has his view.
        DemoCommand entered = SyntheticFog.Entities(
            decoder, 1, null, [new DecodedEntity(1, 0, 1, EntityUpdateType.Enter, player)], new NetTickMessage(640, 0, 0));

        return
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticPlayer.ServerInfo(0.015625f, sourceTv: sourceTv)),
            SyntheticDemo.DataTables(schema),
            SyntheticDemo.SignonFull(),
            entered with { Prologue = sourceTv ? entered.Prologue : SyntheticPlayer.ViewPrologue((64f, 0f, 64f)) },
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 20),
        ];
    }
}
