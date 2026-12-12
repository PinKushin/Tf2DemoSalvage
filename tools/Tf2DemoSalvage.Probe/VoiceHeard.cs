using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe;

/// <summary>What a host playing a whole demo from its start has heard of its voice, for a probe or a corpus test.</summary>
/// <remarks>
/// <see cref="HudHeard"/> makes each item as <see cref="DemoTimeline"/> records it, so a heard set filled from the
/// timeline's lists, never pruned, is the one a host that covered the whole file would hold: every frame covered.
/// </remarks>
public static class VoiceHeard
{
    /// <summary>Every voice init and packet of a demo, in stream order.</summary>
    /// <param name="timeline">The demo.</param>
    /// <returns>The heard set.</returns>
    public static HudHeard From(DemoTimeline timeline)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        HudHeard heard = new();

        foreach (SceneVoiceInit init in timeline.VoiceInits)
        {
            heard.Add(init);
        }

        foreach (SceneVoice voice in timeline.Voice)
        {
            heard.Add(voice);
        }

        return heard;
    }
}
