using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The bloom hold handed to the device (D279, above Valve; B915) [no engine counterpart: the engine's bloom walks every
/// drawn frame, paused or not]: none while playing, held while paused, and a new landing — the playthrough's amount, D270 —
/// on a paused tick the viewer did not play to.
/// </summary>
/// <remarks>The demo has no tonemap controller, so a playthrough's amount is the static's one at every tick.</remarks>
public sealed class PausedBloomTests
{
    private static readonly DemoTimeline Timeline = DemoTimeline.Build(SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
        [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
        [],
        [],
        [],
        new SyntheticEffects.Effect(900, "CTETFBlood", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)))));

    [Test]
    public void Next_PausedAfterPlayingAtTheSameTick_HoldsWithNoLanding()
    {
        PausedBloom bloom = new();
        int at = Timeline.FirstTick + 10;

        bloom.Next(viewerPaused: false, at, Timeline, jumps: 0).ShouldBe(new BloomHold(false, 0, 0f), "the control: playing holds nothing");
        bloom.Next(viewerPaused: true, at, Timeline, jumps: 0).ShouldBe(new BloomHold(true, 0, 0f));
        bloom.Next(viewerPaused: true, at, Timeline, jumps: 0).ShouldBe(new BloomHold(true, 0, 0f));
    }

    [Test]
    public void Next_PausedOnATickNotPlayedTo_LandsOnThePlaythroughsAmountOnce()
    {
        PausedBloom bloom = new();
        int at = Timeline.FirstTick + 10;

        bloom.Next(viewerPaused: true, at, Timeline, jumps: 0).ShouldBe(new BloomHold(true, 1, 1f), "a load lands");
        bloom.Next(viewerPaused: true, at, Timeline, jumps: 0).ShouldBe(new BloomHold(true, 1, 1f), "the same landing");
        bloom.Next(viewerPaused: true, at + 50, Timeline, jumps: 0).ShouldBe(new BloomHold(true, 2, 1f), "a paused seek lands again");
    }

    /// <remarks>
    /// **A pause that stops on a tick the frame before played to holds what playing left** (review, Fable): a pause set
    /// inside the advance, or the demo's end, draws its first paused frame a tick on from the last played one. The control is
    /// the paused seek after it, which lands.
    /// </remarks>
    [Test]
    public void Next_PausedOnTheTickAfterTheLastPlayedFrame_HoldsWithNoLanding()
    {
        PausedBloom bloom = new();
        int at = Timeline.FirstTick + 10;

        bloom.Next(viewerPaused: false, at, Timeline, jumps: 0);
        bloom.Next(viewerPaused: true, at + 1, Timeline, jumps: 0).Landing.ShouldBe(0, "played to: no landing");
        bloom.Next(viewerPaused: true, at + 40, Timeline, jumps: 0).Landing.ShouldBe(1, "the control: a paused seek lands");
    }

    /// <remarks>
    /// **A jump and a pause in one frame lands** (review 2, Sonnet and Fable): `demo_gototick` with its pause argument, or a
    /// pause and a scrub before the next frame, moves the tick while the frame before played, which the played-to rule alone
    /// took for a pause set inside the advance and held the amount of the tick left behind. The control is the played-to
    /// pause above, whose jumps are unchanged.
    /// </remarks>
    [Test]
    public void Next_PausedByAJumpFromAPlayedFrame_Lands()
    {
        PausedBloom bloom = new();
        int at = Timeline.FirstTick + 10;

        bloom.Next(viewerPaused: false, at, Timeline, jumps: 3);
        bloom.Next(viewerPaused: true, at + 400, Timeline, jumps: 4).Landing.ShouldBe(1, "jumped and paused: a landing");
        bloom.Next(viewerPaused: true, at + 400, Timeline, jumps: 4).Landing.ShouldBe(1, "the same landing held");
    }
}
