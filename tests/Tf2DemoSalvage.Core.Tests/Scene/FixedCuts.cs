using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A test's prune cuts as functions of the frame alone, for <see cref="InterpolatedHistory.PrunedFloor"/>.</summary>
/// <param name="latchCut">`NoteChanged`'s cut at a frame.</param>
/// <param name="listedCut">`Interpolate`'s cut at a frame.</param>
/// <param name="listed">Whether the frame interpolated the variable.</param>
internal sealed class FixedCuts(Func<int, double> latchCut, Func<int, double> listedCut, Func<int, bool> listed)
    : InterpolatedHistory.IPruneCuts
{
    /// <summary>A rule answered by the three functions.</summary>
    /// <param name="latchCut">`NoteChanged`'s cut at a frame.</param>
    /// <param name="listedCut">`Interpolate`'s cut at a frame.</param>
    /// <param name="listed">Whether the frame interpolated the variable.</param>
    /// <returns>The rule.</returns>
    public static InterpolatedHistory.PruneRule Rule(
        Func<int, double> latchCut, Func<int, double> listedCut, Func<int, bool> listed) =>
        new(new FixedCuts(latchCut, listedCut, listed));

    public double LatchCut(in InterpolatedHistory.PruneRule rule, int frame) => latchCut(frame);

    public double ListedCut(in InterpolatedHistory.PruneRule rule, int frame) => listedCut(frame);

    public bool Listed(in InterpolatedHistory.PruneRule rule, int frame) => listed(frame);
}
