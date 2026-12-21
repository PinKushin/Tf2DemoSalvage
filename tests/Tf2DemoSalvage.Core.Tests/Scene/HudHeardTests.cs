using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;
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

    /// <summary>
    /// **An event's tick answers the server's ConVars in force then** (B843): Valve's 800 before any set, 400 from tick 10,
    /// 200 from tick 20, and still so once the HUD's items through tick 30 are forgotten. A set stamped before the last one
    /// holds from the last one's tick. The delegate is one, made once, and a copy makes its own.
    /// </summary>
    [Test]
    public void ServerLookupAt_EachTick_IsWhatTheServerHadSentByThen()
    {
        HudHeard heard = new();
        heard.Add(10, Gravity("400"));
        heard.Add(20, Gravity("200"));
        heard.Forget(30);

        At(9).ShouldBe("800");
        At(10).ShouldBe("400");
        At(19).ShouldBe("400");
        At(20).ShouldBe("200");

        heard.Add(5, Gravity("100"));
        (At(19), At(20)).ShouldBe(("400", "100"));

        heard.ServerLookupAt().ShouldBeSameAs(heard.ServerLookupAt());
        heard.ServerLookupAt()(20).ShouldBeSameAs(heard.ServerLookupAt()(21), "a set's lookup is one delegate too");
        HudHeard copy = StateCopy.Of(heard, new HashSet<object>());
        heard.Add(40, Gravity("50"));
        copy.ServerLookupAt()(40)!("sv_gravity").ShouldBe("100");

        string? At(int tick) => heard.ServerLookupAt()(tick)!("sv_gravity");

        static ServerConVars Gravity(string value)
        {
            ServerConVars conVars = new();
            conVars.Apply(new SetConVarMessage([new KeyValuePair<string, string>("sv_gravity", value)]));
            return conVars;
        }
    }
}
