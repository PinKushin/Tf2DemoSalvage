using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Schema;

/// <summary>
/// The baseline made for a weapon's class a recording never wrote one for (B1320): the state of the first such entity, which was sent as equal to it.
/// </summary>
/// <remarks>The player, 2, is a spy with a knife, 40, in his hand and a builder, 41; a wrench's class alone has a baseline.</remarks>
public sealed class LostBaselineTests
{
    private const int PlayerClass = 0, WrenchClass = 1, KnifeClass = 2, BuilderClass = 3, FogClass = 4, WatchClass = 5, AxeClass = 6;
    private const int Player = 2, Knife = 40, Builder = 41, Serial = 6;

    [Test]
    public void Decode_AWeaponEqualToALostBaseline_IsTheStockOneOfWhoHasIt()
    {
        EntityDecoder decoder = Decoder();

        IReadOnlyList<DecodedEntity> read = Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass), Enter(decoder, Builder, BuilderClass));

        Dictionary<string, long> knife = State(decoder, read[1]), builder = State(decoder, read[2]);
        (decoder.LacksBuffer(read[1]), read[1].Properties.Count).ShouldBe((false, 0), "what was sent stays what was sent");
        (knife["m_hOwner"], knife["moveparent"], knife["m_hOuter"], knife["m_iTeamNum"]).ShouldBe((Handle(Player), Handle(Player), Handle(Knife), 3));

        // In his hand, and drawn; the other is carried, with `EF_NODRAW`.
        (knife["m_iState"], knife["m_fEffects"], builder["m_iState"], builder["m_fEffects"]).ShouldBe((2, 129, 1, 161));
        (knife["m_iItemDefinitionIndex"], builder["m_iItemDefinitionIndex"]).ShouldBe((4, 735), "a spy's builder is his sapper");

        // What every weapon has is the wrench's, which shares more with it than the axe; what is a weapon's own is not.
        knife["m_nRenderMode"].ShouldBe(5);
        (knife.ContainsKey("m_nModelIndex"), knife.ContainsKey("m_iClip1"), knife["m_hExtraWearable"]).ShouldBe((false, false, (1 << 21) - 1));
        (knife["m_nViewModelIndex"], builder["m_iObjectType"]).ShouldBe((0, 3));
    }

    /// <summary>A spy's watch is in his other hand (tf_weapon_invis.cpp:53).</summary>
    [Test]
    public void Decode_AWatchEqualToALostBaseline_IsInTheOtherHand()
    {
        EntityDecoder decoder = Decoder();

        Dictionary<string, long> watch = State(decoder, Decode(decoder, isDelta: false, Enter(decoder, Knife, WatchClass))[0]);
        (watch["m_nViewModelIndex"], watch["m_iItemDefinitionIndex"]).ShouldBe((1, 30));
    }

    /// <summary>One that says it is in his hand differs by that from the baseline, which was therefore of one that was not, and the other way round.</summary>
    [TestCase(2, 1, 161)]
    [TestCase(1, 2, 129)]
    public void Decode_AWeaponThatSaysItsState_IsOfABaselineInTheOther(int says, int state, int effects)
    {
        EntityDecoder decoder = Decoder();
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass, ("m_iState", says)));

        Dictionary<string, long> later = State(decoder, Decode(decoder, isDelta: true, Enter(decoder, 50, KnifeClass))[0]);
        (later["m_iState"], later["m_fEffects"]).ShouldBe((state, effects));
    }

    /// <summary>Where two recordings stand in one file, a copy's one table is the first's, and so are the baselines put in it.</summary>
    [Test]
    public void MadeBaselines_OfTwoRecordings_AreTheFirsts()
    {
        EntityDecoder decoder = Decoder();
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass));
        decoder.TablesReplaced();
        decoder.ClearBaselines();
        Give(decoder, PlayerClass, ("m_iTeamNum", 2));
        Give(decoder, WrenchClass, ("m_nRenderMode", 1));
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass), Enter(decoder, Builder, BuilderClass));

        decoder.MadeBaselines.Keys.ShouldBe([KnifeClass]);
        decoder.MadeBaselines[KnifeClass].ShouldContain(static property => property.Definition.Property.Name == "m_nRenderMode" && property.Value.AsInt == 5);
    }

    /// <summary>A later one is what it says, over the made one.</summary>
    [Test]
    public void Decode_ALaterWeaponOfTheClass_DiffersByWhatItSays()
    {
        EntityDecoder decoder = Decoder();
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass));

        DecodedEntity later = Decode(decoder, isDelta: true, Enter(decoder, 50, KnifeClass, ("m_iItemDefinitionIndex", 225)))[0];

        Dictionary<string, long> state = State(decoder, later);
        (state["m_iItemDefinitionIndex"], state["m_nRenderMode"]).ShouldBe((225, 5));
    }

    /// <summary>A real baseline that comes after all is the class's.</summary>
    [Test]
    public void Decode_ABaselineThatComesLater_ReplacesTheMadeOne()
    {
        EntityDecoder decoder = Decoder();
        Decode(decoder, isDelta: false, Spy(decoder), Enter(decoder, Knife, KnifeClass));

        Give(decoder, KnifeClass, ("m_nRenderMode", 1));

        decoder.Baseline(KnifeClass).ShouldNotBeNull().Select(static property => property.Value.AsInt).ShouldBe([1L]);
    }

    /// <summary>No weapon has one made: it is refused, as before.</summary>
    [Test]
    public void Decode_WhatIsNoWeapon_StaysWithout()
    {
        EntityDecoder decoder = Decoder();

        decoder.LacksBuffer(Decode(decoder, isDelta: false, Enter(decoder, 60, FogClass))[0]).ShouldBeTrue();
    }

    /// <summary>One nobody has is nobody's.</summary>
    [Test]
    public void Decode_AWeaponOfNobody_HasNoOwner()
    {
        EntityDecoder decoder = Decoder();

        State(decoder, Decode(decoder, isDelta: false, Enter(decoder, Knife, KnifeClass))[0])["m_hOwner"].ShouldBe((1 << 21) - 1);
    }

    /// <summary>A fixed copy has the made ones in its string tables, so that a reader which makes none, as TF2, finds them; and a copy needs no other.</summary>
    [Test]
    public void WriteMended_ADemoWithLostBaselines_PutsThemInTheTables()
    {
        string folder = Directory.CreateTempSubdirectory("baselines").FullName;

        try
        {
            string lacking = Path.Combine(folder, "lacking.dem"), target = Path.Combine(folder, "fixed.dem");
            File.WriteAllBytes(lacking, Recording());

            DemoMend mend = DemoFile.WriteMended(lacking, target).ShouldNotBeNull();

            (mend.Baselines, mend.Said).ShouldBe((2, "mended: the starting state of 2 kinds of weapon was not in it and was made anew"));
            File.ReadAllBytes(lacking).ShouldBe(Recording());

            byte[] written = File.ReadAllBytes(target);
            BinaryPrimitives.ReadInt32LittleEndian(written.AsSpan(DemoHeader.SizeBytes - 4))
                .ShouldBe(BinaryPrimitives.ReadInt32LittleEndian(Recording().AsSpan(DemoHeader.SizeBytes - 4)) + written.Length - Recording().Length);
            DemoCommand tables = DemoCommandReader.Read(written.AsMemory(DemoHeader.SizeBytes)).Single(static command => command.Type == DemoCommandType.StringTables);
            IReadOnlyList<DemoStringTable> read = DemoStringTables.Read(tables.Payload.Span);
            read.Select(static table => table.Name).ShouldBe(["before", "instancebaseline", "behind"]);
            read[1].Entries.Select(static entry => entry.Text).ShouldBe(["0", "1", "2", "3"]);
            read[2].Entries[0].UserData.ShouldBe([7, 8]);

            // The knife's, as it was made for playing.
            EntityDecoder playing = Decoder(), given = Decoder();
            Decode(playing, isDelta: false, Spy(playing), Enter(playing, Knife, KnifeClass), Enter(playing, Builder, BuilderClass));
            BaselineBuilder.Apply(read[1].Entries, given);
            Values(given.Baseline(KnifeClass)).ShouldBe(Values(playing.Baseline(KnifeClass)));

            DemoFile.WriteMended(target, Path.Combine(folder, "again.dem")).ShouldBeNull();
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }

        static (int, long)[] Values(IReadOnlyList<DecodedProperty>? properties) =>
            [.. properties.ShouldNotBeNull().Select(static property => (property.Index, property.Value.AsInt))];
    }

    /// <summary>A demo of one packet with the spy and his two in it, two classes' baselines in its tables.</summary>
    private static byte[] Recording()
    {
        EntityDecoder decoder = Decoder();
        DecodedEntity[] entities = [Spy(decoder), Enter(decoder, Knife, KnifeClass), Enter(decoder, Builder, BuilderClass)];
        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);
        byte[] Bytes(int classId) => EntityDecoder.EncodeProperties(decoder.Baseline(classId)!);

        // The tables before any packet, as a recording has them.
        return SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(Schema()),
            SyntheticDemo.StringTables(
                0, ("before", [("a", null)]), ("instancebaseline", [("0", Bytes(PlayerClass)), ("1", Bytes(WrenchClass))]), ("behind", [("b", [7, 8])])),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1, new PacketEntitiesMessage(64, false, null, false, entities.Length, bits, false, body)));
    }

    private static long Handle(int entity) => entity | (Serial << 11);

    private static Dictionary<string, long> State(EntityDecoder decoder, DecodedEntity entity) =>
        decoder.EffectiveProperties(entity).ToDictionary(static property => property.Definition.Property.Name, static property => property.Value.AsInt);

    private static DecodedEntity Spy(EntityDecoder decoder) => Enter(
        decoder, Player, PlayerClass, ("m_iTeamNum", 3), ("m_iClass", 8), ("m_hActiveWeapon", Handle(Knife)), ("000", Handle(Builder)), ("001", Handle(Knife)));

    private static DecodedEntity Enter(EntityDecoder decoder, int index, int classId, params (string Name, long Value)[] values) =>
        new(index, classId, Serial, EntityUpdateType.Enter, Properties(decoder, classId, values));

    private static List<DecodedProperty> Properties(EntityDecoder decoder, int classId, (string Name, long Value)[] values)
    {
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(classId);

        return
        [
            .. values.Select(value =>
            {
                int at = Enumerable.Range(0, flat.Count).Single(each => flat[each].Property.Name == value.Name);
                return new DecodedProperty(at, flat[at], PropertyValue.FromInt(value.Value));
            }).OrderBy(static property => property.Index),
        ];
    }

    private static IReadOnlyList<DecodedEntity> Decode(EntityDecoder decoder, bool isDelta, params DecodedEntity[] entities)
    {
        byte[] body = decoder.EncodeEntities(entities, [], isDelta, 0, out int bits);

        return decoder.Decode(body, new PacketEntitiesMessage(64, isDelta, isDelta ? 1 : null, false, entities.Length, bits, false, body), bits);
    }

    private static void Give(EntityDecoder decoder, int classId, params (string Name, long Value)[] values) => BaselineBuilder.Apply(
        [new StringTableEntry(0, classId.ToString(CultureInfo.InvariantCulture), EntityDecoder.EncodeProperties(Properties(decoder, classId, values)))], decoder);

    private static EntityDecoder Decoder()
    {
        DemoSchema schema = Schema();
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));

        // A recording that has the table, with a player's baseline and an engineer's wrench's.
        decoder.ClearBaselines();
        Give(decoder, PlayerClass, ("m_iTeamNum", 2));
        Give(decoder, WrenchClass, ("m_hOwner", Handle(9)), ("m_iTeamNum", 2), ("m_nRenderMode", 5), ("m_nModelIndex", 77), ("m_iItemDefinitionIndex", 7), ("m_iState", 1),
            ("m_iClip1", 6), ("m_hExtraWearable", Handle(9)));
        Give(decoder, AxeClass, ("m_hOwner", Handle(9)), ("m_nRenderMode", 4));

        return decoder;
    }

    private static DemoSchema Schema()
    {
        static SendProperty Int(string name) => new(SendPropType.Int, name, 1, string.Empty, 0f, 0f, 21, 0);
        static SendProperty Table(string name) => new(SendPropType.DataTable, name, 0, name, 0f, 0f, 0, 0);
        static SendTable Of(string name, params SendProperty[] properties) => new(name, NeedsDecoder: true, properties);

        SendProperty[] axe = [Table("DT_BaseEntity"), Table("DT_BaseCombatWeapon")];
        SendProperty[] weapon = [.. axe, Table("DT_AttributeContainer"), Table("DT_ScriptCreatedItem"), Table("DT_LocalWeaponData"), Table("DT_TFWeaponBase")];

        return new(
            [
                Of("DT_BaseEntity", Int("m_iTeamNum"), Int("moveparent"), Int("m_fEffects"), Int("m_nRenderMode"), Int("m_nModelIndex")),
                Of("DT_BaseCombatWeapon", Int("m_hOwner"), Int("m_iState")),
                Of("DT_AttributeContainer", Int("m_hOuter")),
                Of("DT_ScriptCreatedItem", Int("m_iItemDefinitionIndex")),
                Of("DT_BaseCombatCharacter", Int("m_hActiveWeapon")),
                Of("DT_TFPlayerClassShared", Int("m_iClass")),
                Of("m_hMyWeapons", Int("000"), Int("001")),
                Of("DT_TFPlayer", Table("DT_BaseEntity"), Table("DT_BaseCombatCharacter"), Table("DT_TFPlayerClassShared"), Table("m_hMyWeapons")),
                Of("DT_TFWeaponWrench", weapon), Of("DT_TFWeaponKnife", weapon), Of("DT_TFWeaponInvis", weapon),
                Of("DT_LocalWeaponData", Int("m_iClip1"), Int("m_nViewModelIndex")), Of("DT_TFWeaponBase", Int("m_hExtraWearable")), Of("DT_TFFireAxe", axe),
                Of("DT_BuilderLocalData", Int("m_iObjectType")), Of("DT_TFWeaponBuilder", [.. weapon, Table("DT_BuilderLocalData")]),
                Of("DT_FogController", Table("DT_BaseEntity")),
            ],
            [
                new ServerClass(PlayerClass, "CTFPlayer", "DT_TFPlayer"), new ServerClass(WrenchClass, "CTFWrench", "DT_TFWeaponWrench"),
                new ServerClass(KnifeClass, "CTFKnife", "DT_TFWeaponKnife"), new ServerClass(BuilderClass, "CTFWeaponBuilder", "DT_TFWeaponBuilder"),
                new ServerClass(FogClass, "CFogController", "DT_FogController"), new ServerClass(WatchClass, "CTFWeaponInvis", "DT_TFWeaponInvis"),
                new ServerClass(AxeClass, "CTFFireAxe", "DT_TFFireAxe"),
            ]);
    }
}
