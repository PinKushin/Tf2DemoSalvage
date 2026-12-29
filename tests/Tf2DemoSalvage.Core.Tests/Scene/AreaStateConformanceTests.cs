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
}
