using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What a host keeps of what it read, for the HUD and the presenters (D283 group C), the span a played frame takes of the
/// held sounds, and the count of sounds added (D283 group H).
/// </summary>
public sealed class HudHeardTests
{
    /// <summary>
    /// Voice packets go with the HUD's other items, but every `svc_VoiceInit` is kept: <see cref="SceneVoice.Init"/> is an
    /// ordinal into the list, so forgetting one would move every later packet onto the wrong codec.
    /// </summary>
    [Test]
    public void Forget_VoiceAndInits_DropsThePacketsAndKeepsEveryInit()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_speex", 4, null));
        heard.Add(new SceneVoice(5, 2, false, new byte[28], Init: 0));
        heard.Add(new SceneVoiceInit(8, "vaudio_celt", 3, null));
        heard.Add(new SceneVoice(12, 2, false, new byte[28], Init: 1));

        heard.Forget(10);

        heard.Voice.ShouldHaveSingleItem().Tick.ShouldBe(12, "the control: a packet after the forgotten tick is kept");
        heard.VoiceInits.Count.ShouldBe(2);
        heard.CoveredAfter.ShouldBe(10);
    }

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
