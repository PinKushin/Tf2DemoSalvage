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
    public static PlayedDemo Of(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        // No install, and the interpolation Valve's defaults give.
        return PlayedDemo.Recorded(File.ReadAllBytes(path), new ClientInterp(), static () => new ClientEntityList(_ => false));
    }

    /// <summary>The demo at a path, played with an install: what a TF weapon's client needs to choose its own model (B957).</summary>
    /// <param name="path">Full path to the demo.</param>
    /// <param name="install">The installed game's facts.</param>
    /// <returns>The demo, asked by tick.</returns>
    /// <exception cref="ArgumentNullException">An argument is <c>null</c>.</exception>
    public static PlayedDemo With(string path, IModelFacts install)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(install);

        return PlayedDemo.Recorded(
            File.ReadAllBytes(path), new ClientInterp(), () => new ClientEntityList(_ => false, install.FactsOf) { Install = () => install });
    }
}
