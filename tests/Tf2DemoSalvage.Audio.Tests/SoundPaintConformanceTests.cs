using System.Collections.Generic;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// The mixer's paints, a host frame at a time (finding 118, "the mixer's bottom layer, read"). Today's x64
/// `S_Update_Guts` (`0x1800306c0`) paints whole 512-sample buffers toward <c>est + snd_mixahead</c> ahead of an XAudio2
/// queue of 13; the 2011 client (`FUN_10185570`, DirectSound `0x1017afa0`) paints to an end time, at least 512, in
/// chunks of 0x3fc. Both keep <c>est = est × 0.9 + frametime × 0.1</c>.
/// </summary>
public sealed class SoundPaintConformanceTests
{
    private const float Frame = 0.015f;
    private const float MixAhead = 0.1f;

    /// <summary>
    /// The first frame: est = 0.0015, so (int)(0.1015 × 86.13281 + 1) = 9 buffers. The next: the device played 661 samples,
    /// one buffer, so 8 are queued; est = 0.00285, and (int)((0.10285 - 8 × 512 / 44100) × 86.13281 + 1) = 1.
    /// </summary>
    [Test]
    public void Update_TwoFramesAtFifteenMilliseconds_PaintsNineBuffersThenOne()
    {
        SoundPaint paint = new();
        List<int> first = [];
        List<int> second = [];

        paint.Update(Frame, Frame, MixAhead, oldClient: false, first);
        paint.Update(Frame, Frame, MixAhead, oldClient: false, second);

        (first.Count, first.TrueForAll(samples => samples == 512), second.Count, paint.Painted, paint.Played)
            .ShouldBe((9, true, 1, 10 * 512L, 661L));
    }

    /// <summary>
    /// After a 20 s stall the queue is empty and est is about 2: 182 buffers wanted, at most the 13 the device holds. The
    /// device plays only what it was handed, so it stops at what was painted.
    /// </summary>
    [Test]
    public void Update_AfterATwentySecondStall_PaintsTheThirteenTheQueueHolds()
    {
        SoundPaint paint = new();
        List<int> paints = [];
        paint.Update(Frame, Frame, MixAhead, oldClient: false, paints);

        paint.Update(20f, 20d, MixAhead, oldClient: false, paints);

        (paints.Count, paint.Played, paint.Painted).ShouldBe((13, 9 * 512L, 22 * 512L));
    }

    /// <summary>
    /// The 2011 client's first frame: the end is 0 + (int)(44100 × 0.1015) = 4476, painted as four chunks of 1020 and one of
    /// 396. The next: soundtime 661, the end 661 + (int)(44100 × 0.10285) = 5196, 720 more. The third, 0.001 s on: the end is
    /// 705 + 4589 = 5294, 98 more, rounded to 100 and raised to the 512 minimum.
    /// </summary>
    [Test]
    public void Update_TheOldClientsFirstThreeFrames_PaintToTheEndTimeInChunks()
    {
        SoundPaint paint = new();
        List<int> first = [];
        List<int> second = [];
        List<int> third = [];

        paint.Update(Frame, 0d, MixAhead, oldClient: true, first);
        paint.Update(Frame, Frame, MixAhead, oldClient: true, second);
        paint.Update(Frame, 0.001d, MixAhead, oldClient: true, third);

        (string.Join(',', first), string.Join(',', second), string.Join(',', third))
            .ShouldBe(("1020,1020,1020,1020,396", "720", "512"));
    }

    /// <summary>
    /// The 2011 end is capped at the DirectSound buffer, 16384 samples past soundtime, then 4 is added less its low bits:
    /// a 20 s frame paints 16388, as sixteen chunks of 1020 and one of 68.
    /// </summary>
    [Test]
    public void Update_TheOldClientAfterATwentySecondFrame_PaintsTheDeviceBufferPlusFour()
    {
        SoundPaint paint = new();
        List<int> paints = [];

        paint.Update(20f, 0d, MixAhead, oldClient: true, paints);

        (paints.Count, paints[^1], paint.Painted).ShouldBe((17, 68, 16388L));
    }

    /// <summary>`MIX_MixChannelsToPaintbuffer` (`0x18003f7f0`) runs at 11025, 22050 and 44100 only.</summary>
    [TestCase(11025, true)]
    [TestCase(22050, true)]
    [TestCase(44100, true)]
    [TestCase(0, false)]
    [TestCase(8000, false)]
    [TestCase(16000, false)]
    [TestCase(24000, false)]
    public void Paints_ByRate_IsOnlyAPassRate(int rate, bool expected) => SoundPaint.Paints(rate).ShouldBe(expected);

    /// <summary>A pass at <c>rate</c> asks <c>(end - painted) / (44100 / rate)</c>, integer division.</summary>
    [TestCase(11025, 512, 128)]
    [TestCase(22050, 512, 256)]
    [TestCase(44100, 512, 512)]
    [TestCase(11025, 1022, 255)]
    public void PassSamples_ByRateAndPaint_IsTheQuotient(int rate, int painted, int expected) =>
        SoundPaint.PassSamples(rate, painted).ShouldBe(expected);
}
