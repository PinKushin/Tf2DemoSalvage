using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What the engine's precache table callbacks fire on (finding 118, "Group D, precache"). `DataChanged` (engine.dll x64
/// `0x1801e6810`) fires as `AddString` (`0x1801e61a0`) reads a new string, or an existing one whose user data changed, and
/// `SetStringUserData` (`0x1801e8dd0`) when the data changed. Each table's callback then guards the index:
/// `modelprecache` above 1 (`0x18008ec30`), `soundprecache` and `genericprecache` from 1 (`0x18008ec50`, `0x18008ec10`),
/// and `decalprecache` and `DynamicModels` none. `SetModel` (`0x1800a3d10`) and `SetSound` (`0x1800a4290`) read flag 2 of
/// the user data (`RES_PRELOAD`, read by `CL_GetPrecacheUserData`, `0x18008c530`) as "load now".
/// </summary>
public sealed class PrecacheArrivalsConformanceTests
{
    private static readonly byte[] Preload = [2];

    [Test]
    public void Read_ModelPrecacheCreate_OffersEveryEntryAboveTheWorld()
    {
        PrecacheArrivals tables = new();

        IReadOnlyList<PrecacheArrival> arrived = tables.Read(
            ModelPrecache.TableName, Entries(string.Empty, "maps/cp_x.bsp", "models/a.mdl", "*1"), replace: true, tick: 5);

        arrived.Select(arrival => (arrival.Index, arrival.Name, arrival.Tick)).ShouldBe([(2, "models/a.mdl", 5), (3, "*1", 5)]);
    }

    [Test]
    public void Read_SoundPrecacheCreate_OffersFromIndexOne()
    {
        PrecacheArrivals tables = new();

        IReadOnlyList<PrecacheArrival> arrived = tables.Read(
            SoundNames.TableName, Entries(string.Empty, "a.wav", "b.wav"), replace: true, tick: 0);

        arrived.Select(arrival => arrival.Index).ShouldBe([1, 2]);
    }

    [Test]
    public void Read_DynamicModelsCreate_OffersEveryEntryFromZero()
    {
        PrecacheArrivals tables = new();

        IReadOnlyList<PrecacheArrival> arrived = tables.Read(
            ModelPrecache.DynamicTableName, Entries("models/hat.mdl", "models/vest.mdl"), replace: true, tick: 0);

        arrived.Select(arrival => arrival.Index).ShouldBe([0, 1]);
    }

    [Test]
    public void Read_ATableNamedInAnotherCase_FiresUnderTheInstalledName()
    {
        // `InstallStringTableCallback` (0x1800a3270) matches with `Q_stricmp` (0x180282b10), so `ModelPrecache` takes the
        // model callback, guard and all; the arrival names the table as installed, which every reader compares against.
        PrecacheArrivals tables = new();

        tables.Read("ModelPrecache", Entries(string.Empty, "maps/cp_x.bsp", "models/a.mdl"), replace: true, tick: 0)
            .Select(arrival => (arrival.Table, arrival.Index))
            .ShouldBe([(ModelPrecache.TableName, 2)]);
    }

    [Test]
    public void Read_ATableWithNoCallback_OffersNothing()
    {
        PrecacheArrivals tables = new();

        tables.Read("userinfo", Entries("0", "1"), replace: true, tick: 0).ShouldBeEmpty();
    }

    [Test]
    public void Read_FlagTwoOfTheUserData_IsPreload()
    {
        PrecacheArrivals tables = new();
        StringTableEntry[] entries =
        [
            new(0, string.Empty, []),
            new(1, "maps/cp_x.bsp", Preload),
            new(2, "models/loaded.mdl", Preload),
            new(3, "models/lazy.mdl", [1]),
            new(4, "models/none.mdl", []),
        ];

        tables.Read(ModelPrecache.TableName, entries, replace: true, tick: 0)
            .Select(arrival => (arrival.Name, arrival.Preload))
            .ShouldBe([("models/loaded.mdl", true), ("models/lazy.mdl", false), ("models/none.mdl", false)]);
    }

    [Test]
    public void Read_UserDataChangedOnAnExistingEntry_ArrivesAgain()
    {
        PrecacheArrivals tables = new();
        tables.Read(ModelPrecache.TableName, Entries(string.Empty, "maps/cp_x.bsp", "models/a.mdl", "models/b.mdl"), replace: true, tick: 0);

        IReadOnlyList<PrecacheArrival> arrived = tables.Read(
            ModelPrecache.TableName,
            [new StringTableEntry(2, "models/a.mdl", Preload), new StringTableEntry(3, "models/b.mdl", [])],
            replace: false,
            tick: 9);

        // The control: index 3 is sent again unchanged, so it does not arrive again.
        arrived.Select(arrival => (arrival.Index, arrival.Preload, arrival.Tick)).ShouldBe([(2, true, 9)]);
    }

    [Test]
    public void Read_AnUpdateWithNoText_KeepsTheEntrysName()
    {
        PrecacheArrivals tables = new();
        tables.Read(ModelPrecache.TableName, Entries(string.Empty, "maps/cp_x.bsp", "models/a.mdl"), replace: true, tick: 0);

        tables.Read(ModelPrecache.TableName, [new StringTableEntry(2, null, Preload)], replace: false, tick: 3)
            .Select(arrival => arrival.Name)
            .ShouldBe(["models/a.mdl"]);
    }

    [Test]
    public void Read_APreloadedEntrySentWithNoUserData_ArrivesWithoutPreload()
    {
        // `ParseUpdate` (0x1801e7b60) calls `SetStringUserData( index, 0, NULL )` for every existing index, user data bit or
        // not, and the item's `SetUserData` (0x1801ea350) sees old data, no new data and a length that differs: it frees
        // the old, stores none and returns true, so the callback fires with no `RES_PRELOAD` (review r1 asked; the engine
        // answers that the arrival is real).
        PrecacheArrivals tables = new();
        tables.Read(
            ModelPrecache.TableName,
            [new(0, string.Empty, []), new(1, "maps/cp_x.bsp", []), new(2, "models/a.mdl", Preload), new(3, "models/b.mdl", [])],
            replace: true,
            tick: 0);

        IReadOnlyList<PrecacheArrival> arrived = tables.Read(
            ModelPrecache.TableName,
            [new StringTableEntry(2, null, []), new StringTableEntry(3, null, [])],
            replace: false,
            tick: 9);

        // The control: index 3 had no data and is sent with none, which `SetUserData` returns false on.
        arrived.Select(arrival => (arrival.Index, arrival.Name, arrival.Preload)).ShouldBe([(2, "models/a.mdl", false)]);
    }

    [Test]
    public void Read_AnExistingEntrySentUnderAnotherName_KeepsItsNameAndArrivesOnlyOnData()
    {
        // `ParseUpdate` (0x1801e7b60) reads the string for an existing index and drops it: only `SetStringUserData` runs,
        // and the callback is handed `GetString( index )`, the name the table already holds.
        PrecacheArrivals tables = new();
        tables.Read(ModelPrecache.TableName, Entries(string.Empty, "maps/cp_x.bsp", "models/a.mdl", "models/b.mdl"), replace: true, tick: 0);

        IReadOnlyList<PrecacheArrival> arrived = tables.Read(
            ModelPrecache.TableName,
            [new StringTableEntry(2, "models/other.mdl", []), new StringTableEntry(3, "models/other.mdl", Preload)],
            replace: false,
            tick: 4);

        arrived.Select(arrival => (arrival.Index, arrival.Name)).ShouldBe([(3, "models/b.mdl")]);
    }

    [Test]
    public void Read_ANewIndexInAnUpdate_Arrives()
    {
        PrecacheArrivals tables = new();
        tables.Read(ModelPrecache.TableName, Entries(string.Empty, "maps/cp_x.bsp"), replace: true, tick: 0);

        tables.Read(ModelPrecache.TableName, [new StringTableEntry(2, "models/late.mdl", Preload)], replace: false, tick: 40)
            .Select(arrival => (arrival.Name, arrival.Tick))
            .ShouldBe([("models/late.mdl", 40)]);
    }

    [Test]
    public void Read_ACreateAfterEntriesWereHeld_OffersThemAgain()
    {
        // `ReadStringTable` (0x1801e82f0) empties the table first (`DeleteAllStrings`, 0x1801e6880), so every entry of a
        // `dem_stringtables` block is new to `AddString` and fires.
        PrecacheArrivals tables = new();
        tables.Read(ModelPrecache.TableName, Entries(string.Empty, "maps/cp_x.bsp", "models/a.mdl"), replace: true, tick: 0);

        tables.Read(ModelPrecache.TableName, Entries(string.Empty, "maps/cp_x.bsp", "models/a.mdl"), replace: true, tick: 7)
            .Select(arrival => (arrival.Index, arrival.Tick))
            .ShouldBe([(2, 7)]);
    }

    [TestCase(DemoCommandType.Signon, true)]
    [TestCase(DemoCommandType.StringTables, true)]
    [TestCase(DemoCommandType.Packet, false)]
    [TestCase(DemoCommandType.SyncTick, false)]
    public void AtLevelLoad_ByCommand_IsTheSignonAndTheBlock(DemoCommandType type, bool expected) =>
        PrecacheArrivals.AtLevelLoad(type).ShouldBe(expected);

    [Test]
    public void Precached_APreloadInTheStringTablesBlock_ArrivesAtLevelLoad()
    {
        // f12 carries its block inside the signon section, and `ReadStringTables` (0x1801e86a0) fires `SetModel` there.
        DemoTimeline timeline = DemoTimeline.Build(SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])),
            new DemoCommand(DemoCommandType.StringTables, 0, SyntheticDemo.StringTablesBlock(
                (ModelPrecache.TableName, [(string.Empty, null), ("maps/cp_x.bsp", null), ("models/block.mdl", Preload)])))));

        timeline.Precached.Where(arrival => arrival.Name == "models/block.mdl")
            .Select(arrival => (arrival.Preload, arrival.Signon))
            .ShouldBe([(true, true)]);
    }

    [Test]
    public void Precached_APreloadInTheBlock_IsThePreReadsAndTheTimelinePublishesIt()
    {
        // One builder (D293, D283 group G 3c): the pre-read reads the tables at open, before any host, and the timeline
        // hands out that list rather than building its own.
        byte[] file = SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.DataTables(new Core.Schema.DemoSchema([], [])),
            new DemoCommand(DemoCommandType.StringTables, 0, SyntheticDemo.StringTablesBlock(
                (ModelPrecache.TableName, [(string.Empty, null), ("maps/cp_x.bsp", null), ("models/block.mdl", Preload)]))));
        DemoPreRead read = DemoPreRead.Read(file);

        read.Precached.Where(arrival => arrival.Name == "models/block.mdl")
            .Select(arrival => (arrival.Preload, arrival.Signon, arrival.Tick))
            .ShouldBe([(true, true, 0)]);
        DemoTimeline.Build(file, preRead: read).Precached.ShouldBeSameAs(read.Precached);
    }

    private static StringTableEntry[] Entries(params string[] names) =>
        [.. names.Select((name, index) => new StringTableEntry(index, name, Array.Empty<byte>()))];
}
