using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What a host keeps of what it read, for the HUD and the presenters (D283 group C).</summary>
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
}
