using System;
using System.IO;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>A corpus demo played on a host of the test's own.</summary>
/// <remarks>
/// **Never shared between tests**: a host stands at one tick, so two tests asking one of them for different ticks would send
/// it back to the start for every ask. A test asks its ticks in rising order for the same reason.
/// </remarks>
internal static class CorpusPlay
{
    /// <summary>The demo at a path, not yet played.</summary>
    /// <param name="path">Full path to the demo.</param>
    /// <returns>The demo, asked by tick.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is <c>null</c>.</exception>
    public static DemoTimeline Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // No install, and the interpolation Valve's defaults give.
        return DemoTimeline.Recorded(File.ReadAllBytes(path), new ClientInterp(), static () => new ClientEntityList(_ => false));
    }
}
