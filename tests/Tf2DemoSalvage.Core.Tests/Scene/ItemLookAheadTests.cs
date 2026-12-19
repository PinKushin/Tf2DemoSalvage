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

    /// <remarks>
    /// **The model an item entity's wire names is what the client draws for a wearable** (D283 group D): the server set it
    /// with the wearer's backpack style (`CEconWearable::InternalSetPlayerDisplayModel`, econ_wearable.cpp:66-99) and the
    /// client draws that index (`CTFWearable::GetWorldModelIndex`, tf_item_wearable.cpp:453-509), loading the
    /// `DynamicModels` entry it names. A negative index is dynamic: `-2 - index` halved is the table slot
    /// (ivmodelinfo.h:90), so -4 is slot 1. The control: a prop that carries no item names slot 0 and is not collected.
    /// </remarks>
    [Test]
    public void Collect_AnItemEntitysModelIndex_NamesItsDynamicModel()
    {
        // `m_nModelIndex` is read as `DT_BaseEntity`'s, the table that declares it.
        SendProperty baseEntity = new(SendPropType.DataTable, "baseclass", 1, "DT_BaseEntity", 0f, 0f, 0, 0);
        DemoSchema schema = new(
            [
                new SendTable("DT_BaseEntity", NeedsDecoder: false, [new SendProperty(SendPropType.Int, "m_nModelIndex", 0, string.Empty, 0f, 0f, 13, 0)]),
                new SendTable("DT_ScriptCreatedItem", NeedsDecoder: false, [SyntheticFog.Int("m_iItemDefinitionIndex", 16)]),
                new SendTable(
                    "DT_Wearable",
                    NeedsDecoder: true,
                    [baseEntity, new SendProperty(SendPropType.DataTable, "m_Item", 1, "DT_ScriptCreatedItem", 0f, 0f, 0, 0)]),
                new SendTable("DT_Plain", NeedsDecoder: true, [baseEntity]),
            ],
            [
                new ServerClass(WearableClass, "CTFWearable", "DT_Wearable"),
                new ServerClass(WrenchClass, "CTFWrench", "DT_Wearable"),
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
                    new DecodedEntity(10, WearableClass, Serial, EntityUpdateType.Enter,
                        [Item(item, 30168), SyntheticFog.Property(item, "m_nModelIndex", PropertyValue.FromInt(-4))]),
                    new DecodedEntity(12, PropClass, Serial, EntityUpdateType.Enter,
                        [SyntheticFog.Property(plain, "m_nModelIndex", PropertyValue.FromInt(-2))]),
                ],
                SyntheticDemo.StringTable(ModelPrecache.DynamicTableName, ["models/props/other.mdl", "models/hat/style1.mdl"])),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 2));

        ReadOnlyMemory<byte> file = demo;
        CarriedItems carried = ItemLookAhead.Collect(DemoCommandReader.Read(file[DemoHeader.SizeBytes..]), SyntheticDemo.DefaultProtocol);

        carried.ShouldBe([("CTFWearable", 30168)], "the condition: the wearable's pair");
        carried.WireModels.ShouldBe(["models/hat/style1.mdl"]);
        carried.EntityModels.ShouldBe(
            ["models/hat/style1.mdl", "models/props/other.mdl"], ignoreOrder: true, "every entity's model, the prop's included");
    }

    /// <remarks>
    /// **A player's custom model is on the level load's list from the entity pass** (D283 group G 3c): the timeline's
    /// <c>CustomModels</c> was the one reader, and it is the same set. The control: no custom model sent, none listed.
    /// </remarks>
    [TestCase("models/bots/soldier/bot_soldier.mdl", TestName = "Collect_APlayerWithACustomModel_ListsIt")]
    [TestCase("", TestName = "Collect_APlayerWithNoCustomModel_ListsNone")]
    public void Collect_APlayersCustomModel_ListsItAsTheTimelineDid(string custom)
    {
        ArgumentNullException.ThrowIfNull(custom);
        byte[] demo = SyntheticPlayer.DemoOfACorpse(3, custom);

        CarriedItems carried = ItemLookAhead.Collect(demo);

        carried.CustomModels.ShouldBe(custom.Length == 0 ? [] : [custom]);
        carried.CustomModels.ShouldBe(DemoTimeline.Build(demo).CustomModels, ignoreOrder: true);
    }

    /// <remarks>
    /// **A ghost anywhere in the recording is seen by the entity pass** (B767): <c>TF_COND_HALLOWEEN_GHOST_MODE</c> is bit
    /// 13 of <c>m_nPlayerCondEx2</c>. The control: the same player out of ghost mode.
    /// </remarks>
    [TestCase(true, TestName = "Collect_APlayerInGhostMode_HasGhosts")]
    [TestCase(false, TestName = "Collect_APlayerOutOfGhostMode_HasNoGhosts")]
    public void Collect_AGhost_HasGhostsAsTheTimelineDid(bool ghost)
    {
        byte[] demo = SyntheticPlayer.DemoOfGestures(
            0.015f, SceneTeams.Red, 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, 0)
            {
                PlayerCondEx2 = ghost ? 1 << (PlayerConditions.HalloweenGhostMode - 64) : 0,
            });

        CarriedItems carried = ItemLookAhead.Collect(demo);

        carried.HasGhosts.ShouldBe(ghost);
        carried.HasGhosts.ShouldBe(DemoTimeline.Build(demo).HasGhosts);
    }

    /// <remarks>
    /// **The weapon in hand is read as <c>GetActiveWeapon</c> reads it** — by handle and serial — with its item, its class
    /// and the holder's class, the three <c>GetPlayerDisplayModel</c> reads (econ_entity.cpp:1167). The control: no weapon
    /// in hand, nothing held.
    /// </remarks>
    [TestCase(18, TestName = "Collect_APlayerHoldingARocketLauncher_HoldsIt")]
    [TestCase(null, TestName = "Collect_APlayerHoldingNothing_HoldsNothing")]
    public void Collect_TheActiveWeapon_IsHeldWithItsHoldersClass(int? item)
    {
        byte[] demo = SyntheticPlayer.DemoOfGestures(
            0.015f, SceneTeams.Red, 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, 0) { WeaponItem = item });

        CarriedItems carried = ItemLookAhead.Collect(demo);

        carried.HeldWeapons.ShouldBe(item is null ? [] : [(item, "CTFRocketLauncher", 3)]);
    }

    private static DecodedProperty Item(IReadOnlyList<FlatProperty> flat, int definition) =>
        SyntheticFog.Property(flat, "m_iItemDefinitionIndex", PropertyValue.FromInt(definition));
}
