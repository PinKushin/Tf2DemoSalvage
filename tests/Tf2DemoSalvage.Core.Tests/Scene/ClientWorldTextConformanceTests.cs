using System;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_PointWorldText`'s receive (`c_point_worldtext.cpp:590-645`, `:704-716`; B1201).</summary>
public sealed class ClientWorldTextConformanceTests
{
    private const int Sign = 41;

    [Test]
    public void Receive_EveryField_IsHeld()
    {
        ClientWorldText text = Text(
            Of(0, "m_szText", PropertyValue.FromString("Hi\né"), SendPropType.String),
            Int(1, "m_colTextColor", unchecked((int)0x80030201)),
            Float(2, "m_flTextSize", 24f),
            Float(3, "m_flTextSpacingX", 2f),
            Float(4, "m_flTextSpacingY", -3f),
            Int(5, "m_nOrientation", 2),
            Int(6, "m_nFont", 7),
            Int(7, "m_bRainbow", 1));

        // A letter to a byte, whatever the byte's character was.
        text.Text.ToArray().ShouldBe(Encoding.UTF8.GetBytes("Hi\né"));
        text.Color.ShouldBe(((byte)1, (byte)2, (byte)3, (byte)128));
        (text.Size, text.Spacing, text.Orientation, text.Font, text.Rainbow).ShouldBe((24f, (2f, -3f), 2, 7, true));
    }

    /// <summary>A server's text need not be UTF-8, and each byte is a letter: `é` of an old Windows code page is one, not the three of U+FFFD.</summary>
    [Test]
    public void Receive_AByteThatIsNoUtf8_IsOneLetter()
    {
        BitWriter writer = new();
        writer.Write(4, SendPropDecoder.StringLengthBits).WriteBytes([0x63, 0x61, 0x66, 0xE9]);
        BitReader reader = new(writer.Build());
        string read = SendPropDecoder.ReadString(ref reader);

        Text(Of(0, "m_szText", PropertyValue.FromString(read), SendPropType.String)).Text.ToArray().ShouldBe([0x63, 0x61, 0x66, 0xE9]);

        // And written back as it came.
        BitWriter again = new();
        SendPropEncoder.WriteString(again, read);
        again.Build().ShouldBe(writer.Build());
    }

    [Test]
    public void Receive_NothingSaid_IsWhatTheConstructorMade()
    {
        ClientWorldText text = Text();

        text.Color.ShouldBe((byte.MaxValue, byte.MaxValue, byte.MaxValue, byte.MaxValue));
        (text.Text.IsEmpty, text.Size, text.Spacing, text.Orientation, text.Font, text.Rainbow).ShouldBe((true, 10f, (0f, 0f), 0, 0, false));
    }

    /// <summary>`Clamp( nFont, 0, ARRAYSIZE( g_mapfonts ) - 1 )`: there are thirteen.</summary>
    [TestCase(12, 12)]
    [TestCase(13, 12)]
    [TestCase(65535, 12)]
    public void Receive_AFontPastTheLast_IsTheLast(int sent, int held) => Text(Int(0, "m_nFont", sent)).Font.ShouldBe(held);

    /// <summary>
    /// `ShouldDraw` asks for no `EF_NODRAW` alone, so `kRenderNone` (10) does not hide it; an alpha of 0 does in any mode but `kRenderNormal`, and
    /// `kRenderEnvironmental` (6) is drawn by no view (`c_baseentity.cpp:5661-5701`).
    /// </summary>
    [TestCase(0, 0, 255, true)]
    [TestCase(0x020, 0, 255, false)]
    [TestCase(0, 0, 0, true)]
    [TestCase(0, 10, 255, true)]
    [TestCase(0, 10, 0, false)]
    [TestCase(0, 6, 255, false)]
    public void ShowsText_ByItsEffectsAndRenderMode_IsWhatItsShouldDrawSays(int effects, int mode, int alpha, bool shows)
    {
        ClientEntity entity = Made(
            Of(0, "m_fEffects", PropertyValue.FromInt(effects), SendPropType.Int, "DT_BaseEntity"),
            Of(1, "m_nRenderMode", PropertyValue.FromInt(mode), SendPropType.Int, "DT_BaseEntity"),
            Of(2, "m_clrRender", PropertyValue.FromInt(unchecked((int)((uint)alpha << 24))), SendPropType.Int, "DT_BaseEntity"));

        entity.ShowsText.ShouldBe(shows);
    }

    [Test]
    public void ShowsText_OneThatLeftThePvs_IsNot()
    {
        ClientEntity entity = Made();

        entity.ShowsText.ShouldBeTrue("the control");
        entity.IsDormant = true;
        entity.ShowsText.ShouldBeFalse();
    }

    /// <summary>The level load's look-ahead has each font a text was ever drawn with, a later one too, and none for a demo without a text.</summary>
    [Test]
    public void Collect_ATextThatChangesItsFont_HoldsBoth()
    {
        DemoSchema schema = new(
            [
                new SendTable(ClientWorldText.Table, NeedsDecoder: true, [SyntheticFog.Int("m_nFont", 16)]),
                new SendTable("DT_Plain", NeedsDecoder: true, [SyntheticFog.Int("m_nFont", 16)]),
            ],
            [new ServerClass(0, ClientWorldText.ClassName, ClientWorldText.Table), new ServerClass(1, "CDynamicProp", "DT_Plain")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        ReadOnlyMemory<byte> file = SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(schema),
            SyntheticFog.Entities(
                decoder, 1, null,
                [
                    new DecodedEntity(10, 0, 3, EntityUpdateType.Enter, [Font(0, 4)]),
                    new DecodedEntity(11, 1, 3, EntityUpdateType.Enter, [Font(1, 9)]),
                ]),
            SyntheticFog.Entities(decoder, 2, 1, [new DecodedEntity(10, 0, 3, EntityUpdateType.Delta, [Font(0, 40)])]),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 3));

        ItemLookAhead.Collect(DemoCommandReader.Read(file[DemoHeader.SizeBytes..]), SyntheticDemo.DefaultProtocol)
            .WorldTextFonts.ShouldBe([4, 12], ignoreOrder: true);

        DecodedProperty Font(int of, int number) => SyntheticFog.Property(decoder.FlattenedFor(of), "m_nFont", PropertyValue.FromInt(number));
    }

    private static ClientWorldText Text(params DecodedProperty[] properties) => Made(properties).WorldText.ShouldNotBeNull();

    private static ClientEntity Made(params DecodedProperty[] properties)
    {
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientWorldText.ClassName);
        DecodedEntity made = new(Sign, 1, 3, EntityUpdateType.Enter, properties);

        table.Apply(made);
        new ClientEntityPackets(list, _ => false, protocol: 24).Apply([made], table, new ClientFrameClock(10f, 0.1f, 10f));
        list.ProcessOnDataChangedEvents(10f);
        return list.Get(Sign).ShouldNotBeNull();
    }

    private static DecodedProperty Int(int index, string name, int value) => Of(index, name, PropertyValue.FromInt(value), SendPropType.Int);

    private static DecodedProperty Float(int index, string name, float value) => Of(index, name, PropertyValue.FromFloat(value), SendPropType.Float);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientWorldText.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
