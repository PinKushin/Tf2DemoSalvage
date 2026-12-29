using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The area bits a recording player was sent, as `SetAreaState` takes them (`c_baseplayer.cpp:1027-1029`, `playerlocaldata.cpp:25-26`; B1214).</summary>
public sealed class AreaStateConformanceTests
{
    /// <summary>A bit is `1 &lt;&lt; (n &amp; 7)` of byte `n &gt;&gt; 3`, to the end of 32 bytes of areas and 24 of portals.</summary>
    [Test]
    public void Of_ABitInEachPartOfTheArrays_IsThatAreaAndPortalAlone()
    {
        int[] numbers = [0, 7, 8, 127, 128, 191, 192, 255];

        foreach (int number in numbers)
        {
            AreaState state = AreaState.Of(at => at == number >> 3 ? 1 << (number & 7) : 0, at => at == number >> 3 ? 1 << (number & 7) : 0);

            foreach (int asked in numbers)
            {
                state.HasArea(asked).ShouldBe(asked == number, $"area {asked} of {number}");
                state.HasPortal(asked).ShouldBe(asked == number && number < 8 * AreaState.PortalBytes, $"portal {asked} of {number}");
            }
        }
    }

    /// <summary>
    /// A player's own bits in his own demo, an element that was not sent 0; none for a player with neither array; and none in a SourceTV demo,
    /// whoever has them: the engine asks no area there (engine.dll <c>0x180117003</c>).
    /// </summary>
    [TestCase(false, true, true, true)]
    [TestCase(false, true, false, true, Description = "a later element of one array alone")]
    [TestCase(false, false, false, false)]
    [TestCase(true, true, true, false)]
    public void AreaState_OfTheLocalPlayer_IsWhatHeWasSentOutsideSourceTv(bool sourceTv, bool sent, bool areas, bool has)
    {
        using DemoHost host = SyntheticFog.Host(SyntheticAreas.Demo(sourceTv, sent, areas));

        host.RunFrame(host.IntervalPerTick);
        while (host.PlaybackTick < 3)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        AreaState? state = host.AreaState;

        (state is not null).ShouldBe(has);

        if (state is { } bits)
        {
            (bits.HasArea(1), bits.HasArea(2), bits.HasArea(9)).ShouldBe((false, areas, false));
            (bits.HasPortal(1), bits.HasPortal(9)).ShouldBe((false, true));
        }
    }

    /// <summary>
    /// What the client tells the engine of the occluders (B1229): the local player's area bits, in a SourceTV demo too; `ActivateOccluder` at each update
    /// of a `CFuncOccluder` (`c_func_occluder.cpp:36-40`); and the world's two sizes as it was created, never again (`c_world.cpp:97-119`).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Occluders_AcrossASwitch_AreTheEntitysWordAndTheWorldsFirst(bool sourceTv)
    {
        using DemoHost host = SyntheticFog.Host(SyntheticAreas.Demo(sourceTv, sent: true, occluder: true));
        List<(int Count, bool On, float Occludee, float Least, bool? Area)> seen = [];

        foreach (int tick in (int[])[3, 12])
        {
            while (host.PlaybackTick < tick)
            {
                host.RunFrame(host.IntervalPerTick);
            }

            OccluderState state = host.Occluders;
            seen.Add((state.Switched.Count, state.Switched[3], state.MaxOccludeeArea, state.MinOccluderArea, state.Areas?.HasArea(2)));
        }

        seen.ShouldBe([(1, true, 10f, 1f, true), (1, false, 10f, 1f, true)]);
    }

    /// <summary>
    /// What was handed out before a switch is not what is handed out after it, and stays as it was: a view that stands still is culled by whether they are
    /// equal. With none they are.
    /// </summary>
    [Test]
    public void Occluders_HandedOutBeforeASwitch_StayAsTheyWere()
    {
        using DemoHost host = SyntheticFog.Host(SyntheticAreas.Demo(sourceTv: true, sent: true, occluder: true));
        To(host, 3);
        OccluderState before = host.Occluders;
        To(host, 5);
        host.Occluders.ShouldBe(before, "nothing was switched");

        To(host, 12);

        host.Occluders.ShouldNotBe(before);
        before.Switched[3].ShouldBeTrue();
    }

    /// <summary>A seek back over a switch has the occluder as it was there, and playing on switches it again (D270).</summary>
    [Test]
    public void Occluders_AfterASeekBackOverASwitch_AreAsTheyWereThere()
    {
        using DemoHost host = SyntheticFog.Host(SyntheticAreas.Demo(sourceTv: true, sent: true, occluder: true));
        To(host, 3);
        DemoHost checkpoint = host.Checkpoint();
        To(host, 12);
        host.Occluders.Switched[3].ShouldBeFalse("the control");

        using DemoHost back = DemoHost.FromCheckpoint(checkpoint);
        back.Occluders.Switched[3].ShouldBeTrue();

        To(back, 12);
        back.Occluders.Switched[3].ShouldBeFalse();
    }

    private static void To(DemoHost host, int tick)
    {
        while (host.PlaybackTick < tick)
        {
            host.RunFrame(host.IntervalPerTick);
        }
    }
}
