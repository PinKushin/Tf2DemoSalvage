using System;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>Runs a frame's prediction with a frame the test already built, as a host's <c>LocalPrediction</c> would answer it.</summary>
internal static class ClientEntityListPrediction
{
    /// <summary><see cref="ClientEntityList.RunPrediction(Func{PredictedFrame?}?)"/> answered by <paramref name="frame"/>.</summary>
    /// <param name="list">The list.</param>
    /// <param name="frame">The frame; null for no prediction.</param>
    public static void RunPrediction(this ClientEntityList list, PredictedFrame? frame) => list.RunPrediction(() => frame);
}
