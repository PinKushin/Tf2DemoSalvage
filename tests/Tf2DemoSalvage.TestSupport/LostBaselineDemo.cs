using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>A recording that lacks the baselines of a spy's knife and builder (B1320), and what it is made of.</summary>
/// <remarks>The player, 2, is a spy with a knife, 40, in his hand and a builder, 41; a wrench's and an axe's class have a baseline.</remarks>
public static class LostBaselineDemo
{
    /// <summary>The classes' numbers.</summary>
    public const int PlayerClass = 0, WrenchClass = 1, KnifeClass = 2, BuilderClass = 3, FogClass = 4, WatchClass = 5, AxeClass = 6;

    /// <summary>The entities' numbers, and the serial of each.</summary>
    public const int Player = 2, Knife = 40, Builder = 41, Serial = 6;

    /// <summary>A demo of one packet with the spy and his two in it, two classes' baselines in its tables.</summary>
    /// <returns>Its bytes.</returns>
    public static byte[] Bytes()
    {
        EntityDecoder decoder = Decoder();
        DecodedEntity[] entities = [Spy(decoder), Enter(decoder, Knife, KnifeClass), Enter(decoder, Builder, BuilderClass)];
        byte[] body = decoder.EncodeEntities(entities, [], isDelta: false, 0, out int bits);
        byte[] Baseline(int classId) => EntityDecoder.EncodeProperties(decoder.Baseline(classId)!);

        // The tables before any packet, as a recording has them.
        return SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(Schema()),
            SyntheticDemo.StringTables(
                0, ("before", [("a", null)]), ("instancebaseline", [("0", Baseline(PlayerClass)), ("1", Baseline(WrenchClass))]), ("behind", [("b", [7, 8])])),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1, new PacketEntitiesMessage(64, false, null, false, entities.Length, bits, false, body)));
    }

    /// <summary>An entity's handle.</summary>
    /// <param name="entity">Its number.</param>
    /// <returns>It.</returns>
    public static long Handle(int entity) => entity | (Serial << 11);

    /// <summary>The spy, with both weapons and the knife in his hand.</summary>
    /// <param name="decoder">The decoder.</param>
    /// <returns>Him, entering.</returns>
    public static DecodedEntity Spy(EntityDecoder decoder) => Enter(
        decoder, Player, PlayerClass, ("m_iTeamNum", 3), ("m_iClass", 8), ("m_hActiveWeapon", Handle(Knife)), ("000", Handle(Builder)), ("001", Handle(Knife)));

    /// <summary>An entity that enters.</summary>
    /// <param name="decoder">The decoder.</param>
    /// <param name="index">Its number.</param>
    /// <param name="classId">Its class.</param>
    /// <param name="values">What it says.</param>
    /// <returns>It.</returns>
    public static DecodedEntity Enter(EntityDecoder decoder, int index, int classId, params (string Name, long Value)[] values)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(values);

        return new(index, classId, Serial, EntityUpdateType.Enter, Properties(decoder, classId, values));
    }

    /// <summary>Gives a class its baseline, as the table does.</summary>
    /// <param name="decoder">The decoder.</param>
    /// <param name="classId">The class.</param>
    /// <param name="values">The baseline.</param>
    public static void Give(EntityDecoder decoder, int classId, params (string Name, long Value)[] values)
    {
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(values);

        BaselineBuilder.Apply(
            [new StringTableEntry(0, classId.ToString(CultureInfo.InvariantCulture), EntityDecoder.EncodeProperties(Properties(decoder, classId, values)))], decoder);
    }

    /// <summary>A decoder that has the table, with a player's baseline, an engineer's wrench's and a pyro's axe's.</summary>
    /// <returns>It.</returns>
    public static EntityDecoder Decoder()
    {
        DemoSchema schema = Schema();
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        decoder.ClearBaselines();
        Give(decoder, PlayerClass, ("m_iTeamNum", 2));
        Give(decoder, WrenchClass, ("m_hOwner", Handle(9)), ("m_iTeamNum", 2), ("m_nRenderMode", 5), ("m_nModelIndex", 77), ("m_iItemDefinitionIndex", 7), ("m_iState", 1),
            ("m_iClip1", 6), ("m_hExtraWearable", Handle(9)));
        Give(decoder, AxeClass, ("m_hOwner", Handle(9)), ("m_nRenderMode", 4));

        return decoder;
    }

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
