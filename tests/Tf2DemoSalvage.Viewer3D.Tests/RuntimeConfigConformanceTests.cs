using System.IO;
using System.Text.Json;

namespace Tf2DemoSalvage.Viewer3D.Tests;

/// <summary>The viewer runs with the runtime's default tiering: quick JIT on (finding 84).</summary>
/// <remarks>
/// **Turning quick JIT off was measured, and it lost** (finding 84, three runs per side of the published package on f12):
/// it removed the tier-0 warm-up of the first seconds of playback, but loading took 46 s longer (decode 216 s against
/// 169 s) and steady playback ran about 17% slower (53 against 64 fps). This pins the default so the trade is not
/// re-made without new numbers.
/// </remarks>
[TestFixture]
public sealed class RuntimeConfigConformanceTests
{
    /// <remarks>Tiering, quick JIT and dynamic PGO each absent from the viewer's runtimeconfig, or at their default, true.</remarks>
    [TestCase("System.Runtime.TieredCompilation.QuickJit")]
    [TestCase("System.Runtime.TieredCompilation")]
    [TestCase("System.Runtime.TieredPGO")]
    public void RuntimeConfig_ForTheViewer_LeavesTieringAtItsDefault(string setting)
    {
        // The viewer's own file, copied beside the tests by the project reference; reading it is the proof it arrived.
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "tf2demoview.runtimeconfig.json");

        using JsonDocument config = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement properties = config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");

        bool on = !properties.TryGetProperty(setting, out JsonElement set) || set.GetBoolean();

        on.ShouldBeTrue();
    }

    /// <remarks>
    /// **No call-counting delay** (2026-11-07, `docs/measurements/2026-11-06-detail-sprites-visible-leaves.md`): the default
    /// 100 ms kept a fight's code in dynamic PGO's instrumented tier, 9.5% of the pose in its probes; at 0, f12's fight seconds
    /// ran 1.4–2× faster with steady state unchanged.
    /// </remarks>
    [Test]
    public void RuntimeConfig_ForTheViewer_HasNoCallCountingDelay()
    {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "tf2demoview.runtimeconfig.json");

        using JsonDocument config = JsonDocument.Parse(File.ReadAllText(path));

        config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties")
            .GetProperty("System.Runtime.TieredCompilation.CallCountingDelayMs").GetInt32().ShouldBe(0);
    }

    /// <remarks>
    /// **The server collector with two heaps and a fixed budget** (`docs/measurements/2026-12-24-collector-budget.md`): the
    /// default's small young generation paused the frame about 20 times a second beside the read-ahead. No heap has a core of
    /// its own, or a core another program holds stalls every collection.
    /// </remarks>
    [Test]
    public void RuntimeConfig_ForTheViewer_GivesTheCollectorTwoHeapsAndAFixedBudget()
    {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "tf2demoview.runtimeconfig.json");

        using JsonDocument config = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement properties = config.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");

        properties.GetProperty("System.GC.Server").GetBoolean().ShouldBeTrue();
        properties.GetProperty("System.GC.HeapCount").GetInt32().ShouldBe(2);
        properties.GetProperty("System.GC.Gen0MaxBudget").GetInt32().ShouldBe(
            32 << 20, "a stop as long as the default 200 MB makes it leaves a gap in the sound (B1069, docs/measurements/2026-12-26-collector-stops.md)");
        properties.GetProperty("System.GC.NoAffinitize").GetBoolean().ShouldBeTrue();
        properties.GetProperty("System.GC.DynamicAdaptationMode").GetInt32().ShouldBe(0);
        properties.TryGetProperty("System.GC.Concurrent", out _).ShouldBeFalse("a full collection stays in the background");
    }

    /// <remarks>ReadyToRun was measured too and made the first seconds of playback worse (finding 84): no build file sets it.</remarks>
    [Test]
    public void BuildFiles_ForTheViewer_DoNotPublishReadyToRun()
    {
        DirectoryInfo? root = new(TestContext.CurrentContext.TestDirectory);

        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Tf2DemoSalvage.slnx")))
        {
            root = root.Parent;
        }

        root.ShouldNotBeNull("the repository root, found by its solution file");

        foreach (string file in new[] { "Directory.Build.props", Path.Combine("managed", "Tf2DemoSalvage.Viewer3D", "Tf2DemoSalvage.Viewer3D.csproj") })
        {
            File.ReadAllText(Path.Combine(root.FullName, file)).ShouldNotContain("PublishReadyToRun", Case.Insensitive, file);
        }
    }
}
