using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The span a played frame takes of the held sounds, and the count of sounds added: <see cref="HudHeard"/>.</summary>
public sealed class HudHeardTests
{
    [Test]
    public void SoundSpan_AfterEqualsASoundsTick_ExcludesIt()
    {
        HudHeard heard = Held(10, 11, 12);

        heard.SoundSpan(11, 12).ShouldBe((2, 3));
    }

    [Test]
    public void SoundSpan_ThroughEqualsASoundsTick_IncludesIt()
    {
        HudHeard heard = Held(10, 11, 12);

        heard.SoundSpan(9, 11).ShouldBe((0, 2));
    }

    [Test]
    public void SoundSpan_NoSoundInTheSpan_StartEqualsEnd()
    {
        HudHeard heard = Held(10, 12);

        heard.SoundSpan(10, 11).ShouldBe((1, 1));
    }

    [Test]
    public void SoundsAdded_AddAndAnInsertBelowTheTail_CountsBoth()
    {
        HudHeard heard = Held(10, 12);
        heard.AddInTickOrder(Sound(11));

        (heard.SoundsAdded, heard.Sounds[1].Tick).ShouldBe((3L, 11));
    }

    [Test]
    public void SoundsAdded_AfterForget_IsUnchanged()
    {
        HudHeard heard = Held(10, 11, 12);
        heard.Forget(11);

        (heard.SoundsAdded, heard.Sounds.Count).ShouldBe((3L, 1));
    }

    private static HudHeard Held(params int[] ticks)
    {
        HudHeard heard = new();
        foreach (int tick in ticks)
        {
            heard.Add(Sound(tick));
        }

        return heard;
    }

    private static SceneSound Sound(int tick) => new(tick, "s.wav", 1, 1, 0, 1f, 75, 100, 0f, 0f, 0f, 0f);
}
