using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The span a played frame takes of the host's sounds, (after, through] (D283 groups C and G).</summary>
public sealed class SceneSoundTests
{
    [Test]
    public void Span_AfterEqualsASoundsTick_ExcludesIt()
    {
        SceneSound.Span(Held(10, 11, 12), 11, 12).ShouldBe((2, 3));
    }

    [Test]
    public void Span_ThroughEqualsASoundsTick_IncludesIt()
    {
        SceneSound.Span(Held(10, 11, 12), 9, 11).ShouldBe((0, 2));
    }

    [Test]
    public void Span_NoSoundInTheSpan_StartEqualsEnd()
    {
        SceneSound.Span(Held(10, 12), 10, 11).ShouldBe((1, 1));
    }

    private static SceneSound[] Held(params int[] ticks) =>
        [.. ticks.Select(static tick => new SceneSound(tick, "s.wav", 1, 1, 0, 1f, 75, 100, 0f, 0f, 0f, 0f))];
}
