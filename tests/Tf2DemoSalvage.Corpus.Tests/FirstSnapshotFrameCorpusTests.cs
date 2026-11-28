using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// **The first snapshot is drawn from playback frame 0** (B880 review 13b, item 4): `CDemoPlayer::ReadPacket` (engine.dll
/// x64 PE stamp <c>0x6AC41507</c>, <c>0x1800741e0</c>) holds nothing back before signon state 6, which the first full
/// <c>PacketEntities</c> sets (<c>0x18006ac80</c>), so the packet carrying it is read on frame 0 whatever its demo tick.
/// <c>z1800</c>'s is at demo 6 (`tick-offset`, B880 review 12c): read at its demo tick, frames 0 to 5 drew nothing.
/// </summary>
public sealed class FirstSnapshotFrameCorpusTests
{
    [Test]
    public void PropsAt_FrameZeroOfZ1800_DrawsTheFirstSnapshot()
    {
        if (Corpus.Demo("z1800") is not { } path)
        {
            Assert.Ignore("z1800.dem is not available");
            return;
        }

        DemoTimeline timeline = TimelineCache.For(path);
        List<SceneProp> drawn = [];

        timeline.PropsAt(0, drawn);

        timeline.FirstTick.ShouldBe(0, "the first snapshot's frame");
        drawn.ShouldNotBeEmpty("the first snapshot's props drawn at frame 0");
    }
}
