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
/// host's own decode steps with no host (finding 118, "Group D, the plan after the measurements").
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
        CarriedItems pairs =
            ItemLookAhead.Collect(DemoCommandReader.Read(file[DemoHeader.SizeBytes..]), SyntheticDemo.DefaultProtocol);

        // What says which TF2 wrote it (B380).
        pairs.NetworkProtocol.ShouldBe(SyntheticDemo.DefaultProtocol);
        pairs.ServerClasses.ShouldContain("CTFWearable");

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
    /// **A player's custom model is on the level load's list from the entity pass** (D283 group G 3c). The control: no
    /// custom model sent, none listed.
    /// </remarks>
    [TestCase("models/bots/soldier/bot_soldier.mdl", TestName = "Collect_APlayerWithACustomModel_ListsIt")]
    [TestCase("", TestName = "Collect_APlayerWithNoCustomModel_ListsNone")]
    public void Collect_APlayersCustomModel_ListsIt(string custom)
    {
        ArgumentNullException.ThrowIfNull(custom);
        byte[] demo = SyntheticPlayer.DemoOfACorpse(3, custom);

        CarriedItems carried = ItemLookAhead.Collect(demo);

        carried.CustomModels.ShouldBe(custom.Length == 0 ? [] : [custom]);
    }

    /// <remarks>
    /// **A ghost anywhere in the recording is seen by the entity pass** (B767): <c>TF_COND_HALLOWEEN_GHOST_MODE</c> is bit
    /// 13 of <c>m_nPlayerCondEx2</c>. The control: the same player out of ghost mode.
    /// </remarks>
    [TestCase(true, TestName = "Collect_APlayerInGhostMode_HasGhosts")]
    [TestCase(false, TestName = "Collect_APlayerOutOfGhostMode_HasNoGhosts")]
    public void Collect_AGhost_HasGhosts(bool ghost)
    {
        byte[] demo = SyntheticPlayer.DemoOfGestures(
            0.015f, SceneTeams.Red, 3, rules: null, alwaysLoser: false,
            new SyntheticPlayer.GestureSnapshot(100, 0f, 0)
            {
                PlayerCondEx2 = ghost ? 1 << (PlayerConditions.HalloweenGhostMode - 64) : 0,
            });

        CarriedItems carried = ItemLookAhead.Collect(demo);

        carried.HasGhosts.ShouldBe(ghost);
    }

    /// <remarks>
    /// **A taunt item is named by its player's <c>m_iTauntItemDefIndex</c> alone** (B957), and its prop replaces the weapon in
    /// his hand (tf_weaponbase.cpp:3567-3595), so the level load needs it with his class. The control: -1, no taunt item.
    /// </remarks>
    [TestCase(30000, true)]
    [TestCase(-1, false)]
    public void Collect_APlayersTauntItem_IsListedWithHisClass(int definition, bool listed)
    {
        byte[] demo = SyntheticAnimatingProp.Weapon(
            [string.Empty, "models/weapons/wire.mdl"],
            new TfWeaponSpec
            {
                Item = 208,
                OwnerClass = 6,
                OwnerFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTauntItemDefIndex"] = definition } : null,
            },
            (0, 0, [0.5f, 0.5f], null, null));

        ItemLookAhead.Collect(demo).TauntItems.ShouldBe(listed ? [(definition, 6)] : []);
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

    /// <remarks>
    /// **The items a frame's player carries are what the HUD's item panels can show** (D283 group G 3c): his
    /// <c>m_hMyWeapons</c> (12 then 11, items 200 and 199) and his <c>m_hMyWearables</c> (10 then 13, items 30 and 31). The
    /// hat at 14 hangs off him in neither list and is not carried. The control: the same gear with no lists in the schema.
    /// </remarks>
    [TestCase(true, TestName = "Collect_APlayersWeaponAndWearableLists_CarryEachListedItem")]
    [TestCase(false, TestName = "Collect_APlayerWithNoGearLists_CarriesNothing")]
    public void Collect_APlayersGearLists_CarryEachListedItem(bool lists)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(3, string.Empty, gear: true, gearLists: lists);

        CarriedItems carried = ItemLookAhead.Collect(demo);

        carried.Carried.Select(item => (item.DefinitionIndex, item.ClassName)).ShouldBe(
            lists ? [(200, "CTFShotgun"), (199, "CTFShotgun"), (30, "CTFWearable"), (31, "CTFWearable")] : [],
            ignoreOrder: true);
    }

    /// <remarks>
    /// **An attached entity's model, and every vision override a draw can choose, is worn** (<c>ValidateModelIndex</c>,
    /// c_baseentity.cpp:2494-2532; B548): the dead player's hat hangs off him, and with <c>pyroHat</c> sends its Pyro model as
    /// its <c>VISION_MODE_PYRO</c> override. The controls: no override names no Pyro hat, and no gear attaches nothing.
    /// </remarks>
    [TestCase(true, true, true, true, TestName = "Collect_AnAttachedHatWithAPyroOverride_HoldsBothModels")]
    [TestCase(true, false, true, false, TestName = "Collect_AnAttachedHatWithNoOverride_HoldsOnlyItsModel")]
    [TestCase(false, false, false, false, TestName = "Collect_NoGear_HoldsNoAttachedModel")]
    public void Collect_AnAttachedEntity_HoldsEveryModelItCanDraw(bool gear, bool pyroHat, bool hat, bool pyro)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(3, string.Empty, gear: gear, pyroHat: pyroHat);

        CarriedItems carried = ItemLookAhead.Collect(demo);

        (carried.AttachedModels.Contains(SyntheticPlayer.CorpseHat), carried.AttachedModels.Contains(SyntheticPlayer.CorpsePyroHat),
            carried.AttachedModels.Count > 0).ShouldBe((hat, pyro, gear));
    }

    /// <remarks>
    /// **A weapon with no item is held by its own model** (B1070): one of 2007 or 2008 sends no `m_iItemDefinitionIndex`, so its
    /// `m_iWorldModelIndex` is all that names what the player carries. Left out, a model of one bone and one pose is baked and stands at his
    /// origin, as today's machete did in a 2008 sniper's demo. The control: a weapon that is no TF2 weapon, which was held before.
    /// </remarks>
    [TestCase(true, TestName = "Collect_ACarriedTfWeaponWithNoItem_HoldsItsModel")]
    [TestCase(false, TestName = "Collect_ACarriedPlainWeaponWithNoItem_HoldsItsModel")]
    public void Collect_ACarriedWeaponWithNoItem_HoldsItsModel(bool tfWeapon)
    {
        const string Machete = "models/weapons/w_models/w_machete.mdl";

        CarriedItems carried = ItemLookAhead.Collect(SyntheticPlayer.DemoWithOwnedWeapon(1, tfWeapon, Machete));

        carried.AttachedModels.ShouldBe([Machete]);
        carried.WireModels.ShouldBeEmpty("it has no item");
    }

    /// <remarks>
    /// Only a Studio model with a path is held as worn: a brush entity (<c>*27</c>) has no skeleton to merge onto, and "" is
    /// the NULL model. The control: a hat's <c>.mdl</c>, held once whatever its case.
    /// </remarks>
    [TestCase("*27", 0, TestName = "Wear_ABrushModel_IsNotHeld")]
    [TestCase("", 0, TestName = "Wear_AnEmptyPath_IsNotHeld")]
    [TestCase(null, 0, TestName = "Wear_NoModel_IsNotHeld")]
    [TestCase("models/player/items/spy/spy_hat.mdl", 1, TestName = "Wear_AStudioModel_IsHeldOnceWhateverItsCase")]
    public void Wear_AModel_IsHeldOnlyWhenStudio(string? model, int expected)
    {
        CarriedItems carried = [];

        carried.Wear(model);
        carried.Wear(model?.ToUpperInvariant());

        carried.AttachedModels.Count.ShouldBe(expected);
    }

    /// <remarks>
    /// **A spy's disguise weapon is carried as a weapon** (<c>m_Shared.GetDisguiseWeapon()</c>, tf_hud_playerstatus.cpp:457):
    /// the scattergun at 30, item 13. The control: a handle naming an empty slot carries nothing.
    /// </remarks>
    [TestCase(30, TestName = "Collect_ADisguiseWeapon_IsCarried")]
    [TestCase(40, TestName = "Collect_ADisguiseWeaponInAnEmptySlot_CarriesNothing")]
    public void Collect_TheDisguiseWeapon_IsCarried(int disguiseWeapon)
    {
        byte[] demo = SyntheticPlayer.DemoWithPlayerClassHud(0f, 0f, disguiseWeapon, (0f, 0f, 0f), 7u, 6);

        CarriedItems carried = ItemLookAhead.Collect(demo);

        carried.Carried.Select(item => (item.DefinitionIndex, item.ClassName)).ShouldBe(
            disguiseWeapon == 30 ? [(13, "CTFScatterGun")] : []);
    }

    /// <remarks>
    /// **A rope's material is the model index it sends** (<c>C_RopeKeyframe::OnDataChanged</c>, c_rope.cpp:1294-1309), and
    /// only a rope's is a rope material: <c>m_nSegments</c> marks the class (rope.cpp:41). The control: a prop's model is
    /// an entity model and not a rope material.
    /// </remarks>
    [Test]
    public void Collect_ARopeBesideAProp_ListsOnlyTheRopesMaterialAsARopeMaterial()
    {
        DemoSchema schema = new(
            [
                new SendTable("DT_BaseEntity", NeedsDecoder: false, [new SendProperty(SendPropType.Int, "m_nModelIndex", 0, string.Empty, 0f, 0f, 13, 0)]),
                new SendTable(
                    "DT_RopeKeyframe",
                    NeedsDecoder: true,
                    [SyntheticFog.Int("m_nSegments", 4), SyntheticFog.Int("m_iRopeMaterialModelIndex", 16)]),
                new SendTable(
                    "DT_Plain",
                    NeedsDecoder: true,
                    [new SendProperty(SendPropType.DataTable, "baseclass", 1, "DT_BaseEntity", 0f, 0f, 0, 0)]),
            ],
            [new ServerClass(WearableClass, "CRopeKeyframe", "DT_RopeKeyframe"), new ServerClass(PropClass, "CDynamicProp", "DT_Plain")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        IReadOnlyList<FlatProperty> rope = decoder.FlattenedFor(WearableClass);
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
                        [
                            SyntheticFog.Property(rope, "m_nSegments", PropertyValue.FromInt(4)),
                            SyntheticFog.Property(rope, "m_iRopeMaterialModelIndex", PropertyValue.FromInt(1)),
                        ]),
                    new DecodedEntity(12, PropClass, Serial, EntityUpdateType.Enter,
                        [SyntheticFog.Property(plain, "m_nModelIndex", PropertyValue.FromInt(2))]),
                ],
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, "cable/a.vmt", "models/props/b.mdl"])),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 2));

        ReadOnlyMemory<byte> file = demo;
        CarriedItems carried = ItemLookAhead.Collect(DemoCommandReader.Read(file[DemoHeader.SizeBytes..]), SyntheticDemo.DefaultProtocol);

        carried.RopeMaterials.ShouldBe(["cable/a.vmt"]);
        carried.EntityModels.ShouldBe(["cable/a.vmt", "models/props/b.mdl"], ignoreOrder: true, "the control: the prop's model");
    }

    /// <remarks>
    /// **An item's wire is what its war paint is composited from** (B754), held from level load (D287): read when the entity
    /// is created and again on an update carrying an attribute element, and kept once per distinct wire however many
    /// updates restate it (the wire's equality is structural). An attribute first sent by a later update adds that wire
    /// beside the creation's. The control: the same weapon with no attribute holds one empty wire, its creation's.
    /// </remarks>
    [TestCase(0, 1, TestName = "Collect_AWeaponWithAWireAttribute_HoldsItsWireOnce")]
    [TestCase(1, 2, TestName = "Collect_AWeaponWhoseAttributeComesLater_HoldsBothWires")]
    [TestCase(null, 0, TestName = "Collect_AWeaponWithNoWireAttribute_HoldsOneEmptyWire")]
    public void Collect_AnItemsWire_IsHeldOncePerDistinctWire(int? fromFrame, int withAttribute)
    {
        byte[] demo = SyntheticAnimatingProp.Weapon(
            [string.Empty, "models/weapons/w_test.mdl"],
            new TfWeaponSpec
            {
                ClassName = "CTFRocketLauncher",
                Item = 18,
                WireAttribute = fromFrame is null ? null : (542, 1f),
                WireAttributeFromFrame = fromFrame ?? 0,
            },
            (0, 1, [0.5f, 0.5f], null, null),
            (10, 1, [0.5f, 0.5f], null, null),
            (20, 1, [0.5f, 0.5f], null, null));

        CarriedItems carried = ItemLookAhead.Collect(demo);

        EconAttributeValue[] expected = [new EconAttributeValue(542, BitConverter.SingleToInt32Bits(1f))];
        carried.ItemWires.Select(static pair => pair.Item).Distinct().ShouldBe([18]);
        carried.ItemWires.Count(pair => pair.Wire.Local.Concat(pair.Wire.NetworkedForDemos).SequenceEqual(expected))
            .ShouldBe(withAttribute == 0 ? 0 : 1);
        carried.ItemWires.Count.ShouldBe(withAttribute == 0 ? 1 : withAttribute);
    }

    private static DecodedProperty Item(IReadOnlyList<FlatProperty> flat, int definition) =>
        SyntheticFog.Property(flat, "m_iItemDefinitionIndex", PropertyValue.FromInt(definition));
}
