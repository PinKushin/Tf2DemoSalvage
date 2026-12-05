using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A client clock with one server pause, for the consumers of the one clock (B880 review 14, item 1).</summary>
internal static class PausedClock
{
    /// <summary>
    /// A pause read at <paramref name="start"/> and lifted at <paramref name="end"/>: the client's clock holds on the
    /// frames between (`CL_ReadPackets`, engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x18008e4f0</c>), so a span across
    /// it is <c>end − start</c> ticks shorter on the client's clock than on the demo's.
    /// </summary>
    /// <param name="start">The demo tick the pause is read at.</param>
    /// <param name="end">The demo tick the unpause is read at.</param>
    /// <returns>The clock.</returns>
    public static ClientClock From(int start, int end)
    {
        ClientClock clock = new();

        clock.Pause(start, true);
        clock.Pause(end, false);
        return clock;
    }
}
