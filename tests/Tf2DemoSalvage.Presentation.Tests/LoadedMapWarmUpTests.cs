using System.Collections.Generic;

using Tf2DemoSalvage.Content.Tests.Bsp;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>A map load warms the precached particle systems (B909), which nothing else would notice stopping.</summary>
/// <remarks>
/// The warm-up's own line, written by <see cref="ParticleEffects.WarmUp"/> and not by the timing scope around it, so a load
/// that stops calling it reddens this. The map is <see cref="SyntheticMap"/>'s, read with no install, so nothing is found
/// to warm; that the warm-up ran at all is the question.
/// </remarks>
public sealed class LoadedMapWarmUpTests
{
    [Test]
    public void Read_ASyntheticMapWithNoInstall_RunsTheWarmUpOverNoSystems()
    {
        RecordingLoggers loggers = new();

        _ = LoadedMap.Read(
            SyntheticBsp.Build(new Dictionary<int, byte[]>()), SyntheticMap.NoInstall(), null, [], textureQuality: 0, loggers, "synthetic");

        loggers.Count("[assets] warmed 0 of 0 loaded particle systems among 0 listed names").ShouldBe(1);
    }
}
