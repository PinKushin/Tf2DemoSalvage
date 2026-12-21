using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The drawn model of an entity whose model only the <c>dem_stringtables</c> block precaches (B452).
/// </summary>
/// <remarks>
/// **The shape is a real recording's.** The 2011 koth_viaduct POV (retired from gcor 2026-10-29, kept in lcor) creates
/// <c>modelprecache</c> with 552 entries in its signon, then writes a block of 553, and its <c>CBaseAnimating</c> 308
/// enters with <c>m_nModelIndex 552</c> — <c>models/props_forest/bird.mdl</c>, named nowhere but the block. The engine
/// rebuilds each table from the block (<c>StringTableReplaceTests</c>' disassembly), so the entity's model resolves.
/// </remarks>
public sealed class ModelPathsStringTablesBlockTests
{
    private const string Bird = "models/props_forest/bird.mdl";

    /// <summary>The index only the block states: the signon names 0 and 1.</summary>
    private const int BlockOnlyIndex = 2;

    [Test]
    public void PropsAt_AModelOnlyTheBlockPrecaches_DrawsIt() =>
        Drawn(SyntheticProp.DemoAfterABlock(BlockOnlyIndex, Block())).ShouldBe(Bird);

    /// <summary>
    /// **An entity with no model is drawn by nothing** (B880 review 12b, item 6): `C_BaseEntity::ShouldDraw`
    /// (<c>c_baseentity.cpp:1437-1451</c>) returns <c>(model != 0) &amp;&amp; …</c>, and <c>m_nModelIndex 0</c> names no
    /// model, so the engine never adds it to the leaf system. Control: the same entity at index 1, the precached prop.
    /// </summary>
    [TestCase(0, null)]
    [TestCase(1, SyntheticProp.ModelPath)]
    public void PropsAt_AnEntityWithModelIndexZero_IsNotDrawn(int index, string? drawn) =>
        Drawn(SyntheticProp.DemoAfterABlock(index, block: null)).ShouldBe(drawn);

    /// <summary>
    /// **The level's model list is the precache table's, as the engine's is** (D283 group D, finding 118): every
    /// <c>modelprecache</c> entry the table callback fires on (<c>PrecacheArrivals</c>, guard index &gt; 1) is on
    /// <see cref="DemoPreRead.Precached"/>, whether or not an entity ever names it. Here the block's bird, which no entity
    /// uses (the prop names index 1). The control: index 1, the signon's entry, is under the guard and absent, and without
    /// the block nothing at index 2 arrived.
    /// </summary>
    [Test]
    public void Precached_AModelThePrecacheTableNamesAndNoEntityUses_IsListed()
    {
        DemoPreRead read = DemoPreRead.Read(SyntheticProp.DemoAfterABlock(1, Block()));
        DemoPreRead without = DemoPreRead.Read(SyntheticProp.DemoAfterABlock(1, block: null));

        read.Precached.Where(arrival => arrival.Table == ModelPrecache.TableName).Select(arrival => (arrival.Index, arrival.Name))
            .ShouldBe([(BlockOnlyIndex, Bird)]);
        without.Precached.ShouldBeEmpty("the control: index 1 is under the guard");
    }

    [Test]
    public void PropsAt_TheSameDemoWithoutTheBlock_DrawsNothing() =>

        // The control: without the block the index names nothing, so the model above came from the block.
        Drawn(SyntheticProp.DemoAfterABlock(BlockOnlyIndex, block: null)).ShouldBeNull();

    /// <summary>
    /// **A class baseline only the block carries is the buffer the entity decodes from** (B452, B880 review 8):
    /// `DemoStringTables.MessagesOf` and `BaselineBuilder.Route` hand the block's <c>instancebaseline</c> to the decoder,
    /// as the engine rebuilds every table from it. The prop's wire omits its model; the block's baseline states the bird.
    /// The control is the same block without the baseline.
    /// </summary>
    [Test]
    public void PropsAt_AModelOnlyTheBlocksClassBaselineStates_DrawsIt()
    {
        string classId = SyntheticProp.PropClassId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (string Text, byte[]? Data)[] precache = [(string.Empty, null), (SyntheticProp.ModelPath, null), (Bird, null)];
        (string Text, byte[]? Data)[] baseline = [(classId, SyntheticProp.Baseline("m_nModelIndex", BlockOnlyIndex))];

        Drawn(SyntheticProp.DemoAfterABlock(
            modelIndex: null, Net.DemoStringTablesTests.Block((Name: ModelPrecache.TableName, Entries: precache))))
            .ShouldBeNull("the control: without the baseline nothing names the bird");
        Drawn(SyntheticProp.DemoAfterABlock(
            modelIndex: null,
            Net.DemoStringTablesTests.Block(
                (Name: ModelPrecache.TableName, Entries: precache),
                (Name: Core.Schema.BaselineBuilder.TableName, Entries: baseline))))
            .ShouldBe(Bird);
    }

    /// <summary>
    /// **A refused `Enter` draws nothing** (B880 review 13, item 3): the
    /// block creates <c>instancebaseline</c> with a baseline for another class only, so the prop's `Enter` finds no buffer
    /// and `CL_CopyNewEntity` would end in its fatal <c>Error</c> (engine.dll x64 PE stamp `0x6AC41507`,
    /// `FUN_180088f40`); `EntityStateTable.ApplySnapshot` leaves it out. Control:
    /// the same block with the prop class's baseline makes the prop.
    /// </summary>
    [Test]
    public void PropsAt_AnEnterWithNoBuffer_DrawsNothing()
    {
        foreach (bool holds in new[] { false, true })
        {
            int classId = SyntheticProp.PropClassId + (holds ? 0 : 1);
            (string Text, byte[]? Data)[] baseline =
                [(classId.ToString(System.Globalization.CultureInfo.InvariantCulture), SyntheticProp.Baseline("m_nModelIndex", 1))];

            Drawn(SyntheticProp.DemoAfterABlock(
                modelIndex: 1,
                Net.DemoStringTablesTests.Block((Name: Core.Schema.BaselineBuilder.TableName, Entries: baseline))))
                .ShouldBe(holds ? SyntheticProp.ModelPath : null, $"buffer {holds}");
        }
    }

    /// <summary>The model the demo's prop is drawn with at its last packet, or null when it is not drawn.</summary>
    private static string? Drawn(byte[] demo)
    {
        DemoTimeline played = DemoTimeline.Build(demo);
        return played.PropsAt(played.LastTick).SingleOrDefault(prop => prop.EntityIndex == SyntheticProp.PropEntityIndex)?.ModelPath;
    }

    /// <summary>A block whose <c>modelprecache</c> is the signon's two entries and one more.</summary>
    private static byte[] Block() => Net.DemoStringTablesTests.Block(
        (ModelPrecache.TableName,
        [
            (string.Empty, null),
            (SyntheticProp.ModelPath, null),
            (Bird, null),
        ]));
}
