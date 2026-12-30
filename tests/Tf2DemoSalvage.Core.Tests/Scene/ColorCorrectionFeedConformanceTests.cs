using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A map's color tables as the client weighs them (B1253): <c>C_ColorCorrection::ClientThink</c> (`c_colorcorrection.cpp:107-146`),
/// <c>C_ColorCorrectionVolume::ClientThink</c> (`c_colorcorrectionvolume.cpp:104-108`), and the material system's
/// <c>AddLookup</c>, <c>SetLookupWeight</c> and <c>GetCurrentColorCorrection</c> (`materialsystem.dll` of 2026-12-16).
/// </summary>
public sealed class ColorCorrectionFeedConformanceTests
{
    private const string Badlands = "materials/correction/cc_badlands.raw";

    private static EntityState Correction(int index, string file, float weight, float min = -1f, float max = -1f, int serial = 0)
    {
        EntityState entity = new(index, 0, serial, ColorCorrectionFeed.ClassName);

        entity.Set("DT_ColorCorrection.m_vecOrigin", PropertyValue.FromVector(100f, 0f, 0f));
        entity.Set("DT_ColorCorrection.m_MinFalloff", PropertyValue.FromFloat(min));
        entity.Set("DT_ColorCorrection.m_MaxFalloff", PropertyValue.FromFloat(max));
        entity.Set("DT_ColorCorrection.m_flCurWeight", PropertyValue.FromFloat(weight));
        entity.Set("DT_ColorCorrection.m_netlookupFilename", PropertyValue.FromString(file));
        entity.Set("DT_ColorCorrection.m_bEnabled", PropertyValue.FromInt(1));

        return entity;
    }

    private static EntityState Volume(int index, string file, float weight)
    {
        EntityState entity = new(index, 0, 0, ColorCorrectionFeed.VolumeClassName);

        entity.Set("DT_ColorCorrectionVolume.m_Weight", PropertyValue.FromFloat(weight));
        entity.Set("DT_ColorCorrectionVolume.m_lookupFilename", PropertyValue.FromString(file));

        return entity;
    }

    private static ColorCorrectionFeed Holding(params EntityState[] entities)
    {
        ColorCorrectionFeed feed = new();

        foreach (EntityState entity in entities)
        {
            feed.Observe(entity.EntityIndex, entity, EntityUpdateType.Enter);
        }

        return feed;
    }

    /// <remarks>
    /// `weight = (dist - min) / (max - min)`, clamped, and `m_flCurWeight * ( 1 - weight )`; with either at -1, or both the same,
    /// distance counts for nothing. The table stands at (100, 0, 0).
    /// </remarks>
    [TestCase(-1f, -1f, 5000f, 0.5f)]
    [TestCase(200f, 200f, 5000f, 0.5f)]
    [TestCase(200f, 600f, 150f, 0.5f)]
    [TestCase(200f, 600f, 500f, 0.125f)]
    [TestCase(200f, 600f, 900f, 0f)]
    public void Frame_ATableWithAFalloff_WeighsByThePlayersDistance(float min, float max, float distance, float expected)
    {
        ColorCorrectionFeed feed = Holding(Correction(5, Badlands, 0.5f, min, max));

        feed.Frame(new Vector3(100f, distance, 0f), disabled: false);

        feed.Current.Unchanged.ShouldBe(1f - expected, 1e-6f);
        feed.Current.Tables.ShouldBe(expected > 0f ? [(Badlands, expected)] : []);
    }

    /// <remarks>`C_BasePlayer::GetLocalPlayer()` of none returns before the weight is set, and the ConVar weighs a table nothing; a volume asks neither.</remarks>
    [Test]
    public void Frame_WithNoPlayerOrTheEntitiesOff_WeighsTheVolumeAlone()
    {
        ColorCorrectionFeed feed = Holding(Correction(5, Badlands, 0.5f), Volume(6, "scripts/cave.raw", 0.25f));

        feed.Frame(null, disabled: false);
        feed.Current.Tables.ShouldBe([("scripts/cave.raw", 0.25f)]);
        feed.Frame(Vector3.Zero, disabled: true);
        feed.Current.Tables.ShouldBe([("scripts/cave.raw", 0.25f)]);
        feed.Frame(Vector3.Zero, disabled: false);
        feed.Current.Tables.ShouldBe([(Badlands, 0.5f), ("scripts/cave.raw", 0.25f)]);
    }

    /// <remarks>Weights that add up past 0.999 are divided by their sum and nothing of the picture stays; the heaviest four are taken (`0x180004ae0`).</remarks>
    [Test]
    public void Frame_FiveTablesOfMoreThanOne_AreTheHeaviestFourSharedToOne()
    {
        ColorCorrectionFeed feed = Holding(
            [.. new[] { 0.1f, 0.4f, 0.8f, 0.2f, 0.6f }.Select((weight, at) => Volume(10 + at, $"scripts/{at}.raw", weight))]);

        feed.Frame(null, disabled: false);

        feed.Current.Unchanged.ShouldBe(0f);
        feed.Current.Tables.Select(table => table.File).ShouldBe(["scripts/2.raw", "scripts/4.raw", "scripts/1.raw", "scripts/3.raw"]);
        feed.Current.Tables.Select(table => table.Weight).ShouldBe([0.4f, 0.3f, 0.2f, 0.1f], 1e-6f);
    }

    /// <remarks>
    /// `AddLookup` answers no usable handle for a name it has (`0x1800037e0`), whatever its case or slashes: the second entity of a
    /// file weighs nothing, and still nothing once the first is gone. One made after that has the name.
    /// </remarks>
    [Test]
    public void Frame_TwoEntitiesOfOneFile_OnlyTheFirstIsHeard()
    {
        ColorCorrectionFeed feed = Holding(Volume(5, "Scripts\\Cave.raw", 0.25f), Volume(6, "scripts/cave.raw", 0.75f));

        feed.Frame(null, disabled: false);
        feed.Current.Tables.ShouldBe([("Scripts/Cave.raw", 0.25f)]);

        feed.Observe(5, null, EntityUpdateType.Delete);
        feed.Frame(null, disabled: false);
        feed.Current.ShouldBe(SceneColorCorrection.None);

        feed.Observe(7, Volume(7, "scripts/cave.raw", 0.5f), EntityUpdateType.Enter);
        feed.Frame(null, disabled: false);
        feed.Current.Tables.ShouldBe([("scripts/cave.raw", 0.5f)]);
    }

    /// <remarks>
    /// A round's restart deletes the old one and sends a new one in the same packet: the deletion runs in the packet's read and
    /// `OnDataChanged` after it, so the name is free. Here the new one takes the old one's slot under a new serial, or another slot.
    /// </remarks>
    [TestCase(5)]
    [TestCase(9)]
    public void Frame_AfterARestart_HearsTheNewOne(int slot)
    {
        ColorCorrectionFeed feed = Holding(Correction(5, Badlands, 1f));
        feed.Frame(Vector3.Zero, disabled: false);

        feed.Observe(slot, Correction(slot, Badlands, 0.5f, serial: 1), EntityUpdateType.Enter);

        if (slot != 5)
        {
            feed.Observe(5, null, EntityUpdateType.Delete);
        }

        feed.Frame(Vector3.Zero, disabled: false);

        feed.Current.Tables.ShouldBe([(Badlands, 0.5f)]);
    }

    /// <remarks>The server fades `m_flCurWeight` (`server/colorcorrection.cpp:205-271`); a change of it is a new answer, none is the same object.</remarks>
    [Test]
    public void Frame_AFadingTable_FollowsItsWeightAndIsKeptWhileItStands()
    {
        EntityState fading = Correction(5, Badlands, 0.25f);
        ColorCorrectionFeed feed = Holding(fading);

        feed.Frame(Vector3.Zero, disabled: false);
        SceneColorCorrection first = feed.Current;
        feed.Frame(Vector3.One, disabled: false);
        feed.Current.ShouldBeSameAs(first);

        fading.Set("DT_ColorCorrection.m_flCurWeight", PropertyValue.FromFloat(0.75f));
        feed.Observe(5, fading, EntityUpdateType.Delta);
        feed.Frame(Vector3.Zero, disabled: false);

        feed.Current.Tables.ShouldBe([(Badlands, 0.75f)]);
        feed.Current.Unchanged.ShouldBe(0.25f);
    }

    /// <remarks>
    /// **The name is asked for once a frame, not once a packet**: `ProcessOnDataChangedEvents` runs in `OnRenderStart`
    /// (`cdll_client_int.cpp:2194`), so one made in a packet and the old one deleted in the next, with no frame between them, never
    /// meet. The control has a frame between, and the new one is dead for good.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Frame_TheOldOneDeletedAPacketAfterTheNewCame_HearsTheNewOnlyWithNoFrameBetween(bool frameBetween)
    {
        ColorCorrectionFeed feed = Holding(Volume(5, "scripts/cave.raw", 0.25f));
        feed.Frame(null, disabled: false);

        feed.Observe(6, Volume(6, "scripts/cave.raw", 0.5f), EntityUpdateType.Enter);

        if (frameBetween)
        {
            feed.Frame(null, disabled: false);
        }

        feed.Observe(5, null, EntityUpdateType.Delete);
        feed.Frame(null, disabled: false);

        feed.Current.Tables.ShouldBe(frameBetween ? [] : [("scripts/cave.raw", 0.5f)]);
    }

    /// <remarks>
    /// **A full packet destroys every entity and makes what it lists anew**, serials and all (<see cref="EntityState.JustCreated"/>), so
    /// the first of a file is then the first in the packet and not the one that had the name. The control is a plain re-entry.
    /// </remarks>
    [TestCase(true, 0.75f)]
    [TestCase(false, 0.25f)]
    public void Frame_AfterAFullPacket_GivesTheNameToTheFirstOfThePacket(bool made, float expected)
    {
        EntityState five = Volume(5, "scripts/cave.raw", 0.75f), six = Volume(6, "scripts/cave.raw", 0.25f);
        ColorCorrectionFeed feed = Holding(six, five);
        feed.Frame(null, disabled: false);
        feed.Current.Tables.ShouldBe([("scripts/cave.raw", 0.25f)]);

        (five.JustCreated, six.JustCreated) = (made, made);
        feed.Observe(5, five, EntityUpdateType.Enter);
        feed.Observe(6, six, EntityUpdateType.Enter);
        feed.Frame(null, disabled: false);

        feed.Current.Tables.ShouldBe([("scripts/cave.raw", expected)]);
    }

    /// <summary>A packet's entities and a frame make no garbage, with no table held and with ones that stand.</summary>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(5)]
    public void ObserveAndFrame_WhileNothingMoves_AllocateNothing(int held)
    {
        ColorCorrectionFeed feed = Holding([.. Enumerable.Range(0, held).Select(at => Correction(10 + at, $"scripts/{at}.raw", 0.5f, 200f, 600f))]);
        EntityState other = new(3, 0, 0, "CTFPlayer");
        Run(3);

        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(100);
        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBe(0);

        feed.Current.Tables.Count.ShouldBe(Math.Min(held, 4), "the control: they are weighed");

        void Run(int times)
        {
            for (int at = 0; at < times; at++)
            {
                feed.Observe(3, other, EntityUpdateType.Delta);
                feed.Frame(new Vector3(100f, 300f, 0f), disabled: false);
            }
        }
    }

    /// <remarks>
    /// **A seek back has the table as it was there, and playing on fades it again** (D270): the checkpoint's feed holds the
    /// checkpoint's own entity, the one its packets write to. The recorder is 300 of the 200 to 600 units off.
    /// </remarks>
    [Test]
    public void ColorCorrection_AfterASeekBackOverAFade_IsAsItWasThereAndFadesAgain()
    {
        using DemoHost host = SyntheticFog.Host(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
            [
                new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(100f, 300f, 0f, 2)),
                new(50, ColorCorrectionFeed.ClassName, Sent(Badlands)),
            ],
            [],
            [],
            [
                new(30, 50, new Dictionary<string, PropertyValue> { ["DT_ColorCorrection.m_flCurWeight"] = PropertyValue.FromFloat(0.5f) }),
                new(45, 50, new Dictionary<string, PropertyValue> { ["DT_ColorCorrection.m_flCurWeight"] = PropertyValue.FromFloat(0.25f) }),
            ])));

        To(host, 20);
        DemoHost checkpoint = host.Checkpoint();
        To(host, 40);
        Weight(host).ShouldBe(0.375f, 1e-4f, "the control: it faded");

        using DemoHost back = DemoHost.FromCheckpoint(checkpoint);
        To(back, 25);
        Weight(back).ShouldBe(0.75f, 1e-4f);
        To(back, 40);
        Weight(back).ShouldBe(0.375f, 1e-4f);
        Weight(host).ShouldBe(0.375f, 1e-4f);

        static float Weight(DemoHost of) => of.ColorCorrection.Current.Tables.Single().Weight;

        static void To(DemoHost of, int tick)
        {
            while (of.PlaybackTick < tick)
            {
                of.RunFrame(of.IntervalPerTick);
            }
        }
    }

    /// <remarks>**Through a played demo**, weighed by where the recorder stands: he is 300 of the 200 to 600 units off, so three quarters are left.</remarks>
    [Test]
    public void Current_ADemoWithATable_WeighsItByTheRecordersPlace()
    {
        using DemoHost host = SyntheticEffects.Played(SyntheticEffects.Demo(
            [
                new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(100f, 300f, 0f, 2)),
                new(50, ColorCorrectionFeed.ClassName, Sent(Badlands)),
            ],
            [],
            [],
            []));

        host.ColorCorrection.Current.Unchanged.ShouldBe(0.25f, 1e-4f);
        (string file, float weight) = host.ColorCorrection.Current.Tables.Single();
        file.ShouldBe(Badlands);
        weight.ShouldBe(0.75f, 1e-4f);
    }

    /// <summary>A table at full weight as a demo sends it, falling off from 200 to 600 units of (100, 0, 0).</summary>
    private static Dictionary<string, PropertyValue> Sent(string file) => new(StringComparer.Ordinal)
    {
        ["DT_ColorCorrection.m_vecOrigin"] = PropertyValue.FromVector(100f, 0f, 0f),
        ["DT_ColorCorrection.m_MinFalloff"] = PropertyValue.FromFloat(200f),
        ["DT_ColorCorrection.m_MaxFalloff"] = PropertyValue.FromFloat(600f),
        ["DT_ColorCorrection.m_flCurWeight"] = PropertyValue.FromFloat(1f),
        ["DT_ColorCorrection.m_netlookupFilename"] = PropertyValue.FromString(file),
        ["DT_ColorCorrection.m_bEnabled"] = PropertyValue.FromInt(1),
    };
}
