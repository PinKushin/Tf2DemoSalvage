using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Demo voice reaching a sink as the engine's voice channels play it: the records, their rings, the streaming sound.</summary>
/// <remarks>
/// **The sound** (engine.dll x64 <c>VoiceSE_StartChannel</c>, <c>FUN_18005a670</c>): <c>StartSoundParams_t</c> with
/// <c>entchannel = index + 8</c>, <c>fvol = 1.0</c>, <c>pitch = 100</c>, and
///
/// <code>
/// if ( bProximity == 1 ) { params.soundlevel = 0x50; params.soundsource = speaker entity; }   // SNDLVL_80dB
/// else                   { params.soundlevel = 0x3c; params.soundsource = view entity;    }   // SNDLVL_60dB
/// </code>
///
/// **The order is `_Host_RunFrame_Client`'s** (finding 118, "Group C, voice: step 3, the ring"): the mixer's paints of the
/// frame, each reading `Voice_GetOutputData` (<c>0x180057dc0</c>), then each packet heard (`ProcessVoiceData`,
/// <c>0x1801fa0d0</c>) decoded into its ring, then `Voice_Idle` (<c>0x180058090</c>) on the host frame time, demo time.
///
/// **The clock is exact here** (finding 118, "the mixer's bottom layer"): the fixture's init is `vaudio_celt` carrying
/// 22050, a rate the 22050 pass paints, so each 512-sample buffer `S_Update` paints reads 256 of the ring. Frames of
/// 1/64 s from tick 9 paint 9 buffers, then 1, 1, 2, 2, 1, 2, 1 to tick 16, and 1, 2, 1, 1, 2, 1, 1, 2 from 17 to 24
/// (<see cref="SoundPaint"/>; the queue holds 0.1 s ahead). The pad is `voice_buffer_ms`'s 0.1 s and crosses zero on the
/// seventh countdown, so a channel assigned at tick 10 starts at 16, on nothing, and its first read is the next frame's
/// paint, one sample ahead (<see cref="FirstRead"/>). A CELT frame decodes to 512 and the engine's write keeps 511
/// (<c>p &lt; n - 1</c>). Not `vaudio_speex`, which follows the 2011 client's ring, pad and paints (D288).
/// </remarks>
public sealed class VoicePresenterConformanceTests
{
    private const int View = 1;
    private const int Speaker = 3;
    private const float Tick = 1f / 64f;

    /// <summary>The fixture's ring rate: the 22050 pass paints it, 256 samples a 512-sample buffer.</summary>
    private const int Rate = 22050;

    /// <summary>What a paint after the first reads: a 512-sample buffer at 22050.</summary>
    private const int PerPaint = 256;

    /// <summary>
    /// The first paint's 256 read to <c>256 - 1 + 1 - (-1)</c> = 257 (`CAudioMixerWave::MixDataToDevice_`,
    /// `0x18004ddd0`): the mixer reads one sample ahead of its position.
    /// </summary>
    private const int FirstRead = PerPaint + 1;

    /// <summary>A playthrough's first tick 200 before the speech, so its mixer's clock has settled when the voice starts.</summary>
    private const int FromTheReplaysStart = 10 - 200;

    /// <summary>What a packet of <see cref="ThreeFrames"/> decodes to.</summary>
    private const int Decoded = 3 * 512;

    /// <summary>What the engine's write keeps of it: <c>n - 1</c>.</summary>
    private const int Written = Decoded - 1;

    /// <summary>Three bare CELT frames: 1536 samples decoded, 1535 written to the 22050 Hz ring.</summary>
    private static readonly byte[] ThreeFrames = new byte[3 * 64];

    /// <summary>One bare CELT frame: 512 samples decoded, 511 written.</summary>
    private static readonly byte[] OneFrame = new byte[64];

    private static readonly (float X, float Y, float Z) Origin = (0f, 0f, 0f);

    /// <summary>The listener's right vector: −Y, so a speaker at −Y is to the right.</summary>
    private static readonly (float X, float Y, float Z) Ears = (0f, -1f, 0f);

    [Test]
    public void Update_AChannelStarting_PlaysItCentredAtFullVolumeFromTheViewEntity()
    {
        Recording sink = new();

        Run(Presenter(), sink, Speech(proximity: false), 9, 16);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        (played.Entity, played.Channel, played.Pitch, played.Sample.IsVoiceSource).ShouldBe((View, 8, 1f, true));
        played.Gain.ShouldBe(0.99426425f, 1e-6f, "soundlevel 60 at the 12 units a local channel is ahead: 1 − 1 / (2^3.5 × 2.986^2.5) (B1038)");
        played.Left.ShouldBe(played.Right, "a non-proximity voice is sourced at the view entity");
    }

    /// <summary>
    /// The pad: assigned on tick 10's frame, whose `Voice_Idle` counts it down first, the sound starts on the seventh
    /// countdown, tick 16, on nothing (`Voice_Idle` starts it after the frame's paints), and the next frame's one paint
    /// reads <see cref="FirstRead"/>.
    /// </summary>
    [Test]
    public void Update_APacketHeard_StartsItsSoundSixTicksLateOnNothing()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);

        int started = RunUntil(presenter, sink, heard, 9, 30, () => sink.Played.Count > 0);
        Run(presenter, sink, heard, 17, 17, from: 8 * Tick);

        (started, sink.Played[0].Sample.FrameCount, sink.Fed.Single().Samples.Length).ShouldBe((16, 0, FirstRead));
    }

    /// <summary>
    /// A `vaudio_speex` voice plays as the 2011 client played it (D288): its pad a fixed 0.2 s (`FUN_101aa3f0`), which at
    /// 1/64 s crosses zero on the 13th countdown, so assigned at 10 it starts at 22, on nothing, at 11025 Hz (`0x10387e30`).
    /// The 2011 `S_Update` paints to <c>soundtime + 44100 × (estimate + snd_mixahead)</c>, rounded to 4 (`0x1017afa0`):
    /// tick 23's paint is 708 output samples, which the 11025 pass reads as 708 / 4 = 177, and one ahead, 178.
    /// </summary>
    [Test]
    public void Update_ASpeexPacketHeard_StartsAfterTheOldClientsPadAt11025()
    {
        Recording sink = new();
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_speex", 4, null));
        heard.Add(new SceneVoice(10, Speaker - 1, false, new byte[28], Init: 0));
        VoicePresenter presenter = Presenter(oldClient: true);

        int started = RunUntil(presenter, sink, heard, 9, 40, () => sink.Played.Count > 0);
        Run(presenter, sink, heard, 23, 23, from: 14 * Tick);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();

        // On channel 0's `index + 7`, as the 2011 `VoiceSE_StartChannel` (`FUN_101adc50`) starts it.
        (started, played.Sample.SampleRate, played.Sample.FrameCount, played.Channel, sink.Fed.Single().Samples.Length).ShouldBe(
            (22, 11025, 0, 7, 178));
    }

    /// <summary>
    /// The pad counts down by the demo's own interval: at 1/33 s a tick, 0.1 s crosses zero on the fourth countdown, so a
    /// channel assigned at tick 10 starts at 13 (at 1/64 s it is 16).
    /// </summary>
    [Test]
    public void Update_AThirtyThreeTickDemo_PadsByItsOwnInterval()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(interval: 1f / 33f);

        int started = RunUntil(presenter, sink, Speech(proximity: false), 9, 30, () => sink.Played.Count > 0, perTick: 1d / 33d);

        started.ShouldBe(13);
    }

    /// <summary>
    /// No default interval, first tick or client stands in for the demo's: a pass before all three are set is refused,
    /// not padded, clocked or painted at a guess. The control sets all three.
    /// </summary>
    [TestCase(0f, 9, false, true)]
    [TestCase(Tick, null, false, true)]
    [TestCase(Tick, 9, null, true)]
    [TestCase(Tick, 9, false, false)]
    public void Update_BeforeIntervalFirstTickOrClientIsSet_ThrowsOnlyWhenOneIsUnset(float interval, int? firstTick, bool? oldClient, bool throws)
    {
        VoicePresenter presenter = new()
        {
            Decoders = _ => new Writing(_ => 1000),
            Interval = interval,
            FirstTick = firstTick,
            OldClient = oldClient,
        };

        Action pass = () => presenter.Update(new Recording(), 9, jumped: false, Origin, Ears, 0d, View, Nowhere, heard: Speech(proximity: false));

        if (throws)
        {
            Should.Throw<InvalidOperationException>(pass);
        }
        else
        {
            Should.NotThrow(pass);
        }
    }

    /// <summary>
    /// Each paint after the start hands the sound what it read: a buffer's 256, the first one ahead. Ticks 17, 18 and 19
    /// paint 1, 2 and 1 buffers.
    /// </summary>
    [Test]
    public void Update_EachPaintAfterTheStart_FeedsWhatItRead()
    {
        Recording sink = new();

        Run(Presenter(), sink, Speech(proximity: false), 9, 19);

        sink.Fed.Select(fed => (fed.Voice, fed.Samples.Length)).ShouldBe([(7, FirstRead), (7, PerPaint), (7, PerPaint), (7, PerPaint)]);
    }

    /// <summary>
    /// What plays is the ring read in order: the decoded samples through the channel's `CAutoGain` and the engine's write,
    /// every feed end to end. The control is the gain run alone over the same decoded samples, then the write's blend from
    /// the carry 0.999, <c>(int)(0.999 × (s[k+1] - s[k]) + s[k])</c>; the five paints of 17 to 20 read 1281, all the first
    /// packet's. Four packets keep the ring past `voice_fadeouttime`'s 2,205 samples, which would fade the read.
    /// </summary>
    [Test]
    public void Update_WhatPlays_IsTheRingReadInOrder()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(index => (short)(index % 1000));

        Run(presenter, sink, Heard([.. Enumerable.Range(10, 4).Select(at => new SceneVoice(at, Speaker - 1, false, ThreeFrames, Init: 0))]), 9, 20);

        short[] gained = [.. Enumerable.Range(0, 4 * Decoded).Select(index => (short)(index % 1000))];
        new VoiceAutoGain(presenter.Scale).Process(gained);
        short[] written = [.. Enumerable.Range(0, Written).Select(k => (short)(int)((0.999 * (gained[k + 1] - gained[k])) + gained[k]))];
        short[] played = [.. sink.Played.Single().Sample.Pcm16.ToArray(), .. sink.Fed.SelectMany(fed => fed.Samples.ToArray())];

        played.ShouldBe(written[..(FirstRead + (4 * PerPaint))]);
    }

    /// <summary>
    /// A ring the mixer reads empty starves its channel, and the next `Voice_Idle` frees it, which ends its sound: one frame
    /// of 511 samples, 257 read by tick 17's paint, and tick 18's first paint asks 256 of the 254 left, so tick 18 silences
    /// it and nobody speaks.
    /// </summary>
    [Test]
    public void Update_AChannelReadEmpty_IsFreedAndItsSoundSilenced()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, OneFrame, Init: 0));

        int silenced = RunUntil(presenter, sink, heard, 9, 30, () => sink.Silenced.Count > 0);

        (silenced, sink.Silenced.Single(), presenter.Speaking.Count, presenter.Channels.InUse).ShouldBe((18, (View, 8), 0, 0));
    }

    /// <summary>
    /// Paused at 16, nothing arrives and the mixer paints on: 3,070 samples arrived, and frames of 1/16 s paint 5 buffers,
    /// then 7, so the second frame's last paint asks to 3,073 and empties the ring, and its `Voice_Idle` frees the
    /// channel; the first does not.
    /// </summary>
    [Test]
    public void Update_APause_StarvesTheVoiceOnceWhatArrivedIsRead()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        Run(presenter, sink, heard, 9, 16);
        double at = 7 * Tick;
        int frames = 0;

        while (sink.Silenced.Count == 0 && frames < 20)
        {
            frames++;
            presenter.Update(sink, 16, jumped: false, Origin, Ears, at + (frames / 16d), View, Nowhere, heard: heard);
        }

        frames.ShouldBe(2);
    }

    /// <summary>
    /// One long hitch plays the whole XAudio2 queue, so the frame after it paints the 13 buffers the queue holds (x64
    /// `0x1800306c0`, capped by the device's free count), not <c>snd_mixahead</c>: 257 and twelve of 256 asked of a ring of
    /// 3,070, so the twelfth starves it and the frame's `Voice_Idle` frees it.
    /// </summary>
    [Test]
    public void Update_OneLongHitch_PaintsTheThirteenBuffersTheQueueHolds()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        Run(presenter, sink, heard, 9, 16);

        presenter.Update(sink, 17, jumped: false, Origin, Ears, (7 * Tick) + 5d, View, Nowhere, heard: heard);

        (sink.Fed.Count, sink.Fed.Sum(fed => fed.Samples.Length), sink.Silenced.Count).ShouldBe((13, FirstRead + (12 * PerPaint), 1));
    }

    /// <summary>
    /// The mixer reads in real time and packets arrive in demo time: 511 samples a tick against about 345 read never runs
    /// dry at full speed, and at 6.4 times slower a frame of 0.1 s reads about 2,200 a tick, so it runs dry and plays
    /// silence (`Voice_GetOutputData`) — a stutter. The next packet clears the starve before `Voice_Idle`
    /// (`Voice_AddIncomingData`), so the channel is kept, as the engine's is.
    /// </summary>
    [TestCase(1d, false, 32)]
    [TestCase(6.4d, true, 207)]
    public void Update_PlayingBelowFullSpeed_UnderrunsIntoSilence(double slowdown, bool underruns, int paints)
    {
        Recording sink = new();
        HudHeard heard = Heard([.. Enumerable.Range(10, 61).Select(tick => new SceneVoice(tick, Speaker - 1, false, OneFrame, Init: 0))]);

        Run(Presenter(), sink, heard, 9, 40, perTick: slowdown * Tick);

        sink.Fed.Exists(fed => fed.Samples.Span.Contains((short)0)).ShouldBe(underruns);
        (sink.Silenced.Count, sink.Fed.Count).ShouldBe((0, paints), "the channel is kept either way");
    }

    /// <summary>
    /// **A jump lands on what the playthrough's device holds, sample for sample** (D270: the oracle is the playthrough). The
    /// device holds what it was handed in the paints it has not played, the queue <c>snd_mixahead</c> deep, so the jumped
    /// sound starts with the tail of what the playthrough handed, and the ring and the next reads are the playthrough's.
    /// The jump replays the mixer's clock from <see cref="VoicePresenter.FirstTick"/>, so the jumped device's queue is the
    /// playthrough's to the sample: estimate, position and painted, at frames of 689.0625 output samples (1/64 s), which no number of
    /// 512-sample buffers divides. A counting decoder makes every sample distinct. From the first tick the paints after the
    /// start at 16 begin at
    /// output sample 146,944 and come 1, 1, 2, 1, 1, 2, 1, 2 to tick 24. The ticks: mid-speech (20), where the device,
    /// at 144,703, has played none of the 1,281 read since the start; the last frame before the ring of 3,070 empties
    /// (24), 515 output samples past the first paint's start, where it has wholly played floor(515 / 2) = 257 source
    /// samples of the stream (2,817 - 257); a stream that overflows its ring, thirty packets of 1,535 against about 345
    /// read a tick (40), 22 paints and 138 output samples in, so 22 × 256 + 69 = 5,701 of the stream are played. The
    /// stream is cut, not each paint: every read after the first starts one sample ahead of its own paint (the first
    /// read's one ahead), so cutting a paint by its own start keeps one sample too few — 2,559 and 2,422 — and so does
    /// cutting it in proportion.
    /// </summary>
    [TestCase(20, false, 1281)]
    [TestCase(24, false, 2560)]
    [TestCase(40, true, 2423)]
    public void Update_AJump_StartsWithWhatThePlaythroughsDeviceHolds(int tick, bool overflowing, int held)
    {
        HudHeard heard = overflowing
            ? Heard([.. Enumerable.Range(10, 30).Select(at => new SceneVoice(at, Speaker - 1, false, ThreeFrames, Init: 0))])
            : Speech(proximity: false);
        Func<int, short> counting = index => (short)((index % 30000) + 1);
        Recording playthrough = new();
        VoicePresenter playing = Presenter(counting, firstTick: FromTheReplaysStart);
        Run(playing, playthrough, heard, FromTheReplaysStart, tick);
        int handedBefore = playthrough.Fed.Count;
        (float, double, long) queue = playing.Paint.State;
        Recording sink = new();
        VoicePresenter jumped = Presenter(counting, firstTick: FromTheReplaysStart);

        jumped.Update(sink, tick, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);
        (float, double, long) landed = jumped.Paint.State;
        playing.Update(playthrough, tick + 1, jumped: false, Origin, Ears, (tick + 1 - FromTheReplaysStart) * Tick, View, Nowhere, heard: heard);
        jumped.Update(sink, tick + 1, jumped: false, Origin, Ears, Tick, View, Nowhere, heard: heard);

        short[] handed = [.. playthrough.Fed.Take(handedBefore).SelectMany(fed => fed.Samples.ToArray())];
        short[] start = sink.Played.ShouldHaveSingleItem().Sample.Pcm16.ToArray();
        (landed, jumped.Paint.State).ShouldBe((queue, playing.Paint.State));
        start.Length.ShouldBe(held);
        start.ShouldBe(handed[^held..]);
        sink.Fed.Select(fed => fed.Samples.ToArray()).ShouldBe(playthrough.Fed.Skip(handedBefore).Select(fed => fed.Samples.ToArray()));
        jumped.Channels.Buffered(0).ShouldBe(playing.Channels.Buffered(0));
    }

    /// <summary>
    /// A jump lands on the playthrough's device under the old client too (D288), whose `S_Update` paints from
    /// <c>soundtime</c> to <c>44100 × (estimate + snd_mixahead)</c> ahead (`0x1017afa0`) in chunks. Thirty Speex packets of
    /// ten frames, 1,599 written each at 11025; the start at 22 is read by the chunks of 23 to 30, 692, 688, 688, 688, 692,
    /// 688, 688 and 688, at 11025 a quarter each and the first one ahead: 174, 172, 172, 172, 173, 172, 172, 172. The
    /// device has played 413 of the first chunk's 692 output samples, so it holds 174 - 103 = 71 of it and all the rest,
    /// 1,276.
    /// </summary>
    [Test]
    public void Update_ASpeexJump_StartsWithWhatThePlaythroughsDeviceHolds()
    {
        const int tick = 30;
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_speex", 4, null));
        foreach (int at in Enumerable.Range(10, 30))
        {
            heard.Add(new SceneVoice(at, Speaker - 1, false, new byte[28 * 10], Init: 0));
        }

        Func<int, short> counting = index => (short)((index % 30000) + 1);
        Recording playthrough = new();
        VoicePresenter playing = Presenter(counting, firstTick: FromTheReplaysStart, oldClient: true);
        Run(playing, playthrough, heard, FromTheReplaysStart, tick);
        Recording sink = new();
        VoicePresenter jumped = Presenter(counting, firstTick: FromTheReplaysStart, oldClient: true);

        jumped.Update(sink, tick, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);

        short[] handed = [.. playthrough.Fed.SelectMany(fed => fed.Samples.ToArray())];
        short[] start = sink.Played.ShouldHaveSingleItem().Sample.Pcm16.ToArray();
        jumped.Paint.State.ShouldBe(playing.Paint.State);
        start.Length.ShouldBe(1276);
        start.ShouldBe(handed[^start.Length..]);
        jumped.Channels.Buffered(0).ShouldBe(playing.Channels.Buffered(0));
    }

    /// <summary>
    /// `VoiceSE_StartChannel` plays a channel on <c>8 + index</c>: three speakers at once take the first three records, so
    /// their sounds play on 8, 9 and 10.
    /// </summary>
    [Test]
    public void Update_ThreeSpeakers_PlayOnChannelsEightNineAndTen()
    {
        Recording sink = new();

        Run(Presenter(), sink, Heard([.. Enumerable.Range(1, 3).Select(client => new SceneVoice(10, client, false, ThreeFrames, Init: 0))]), 9, 16);

        sink.Played.Select(played => played.Channel).ShouldBe([8, 9, 10]);
    }

    /// <summary>
    /// The entchannel is the client build's, once a demo (`VoiceSE_StartChannel`: <c>index + 7</c> in the 2011 client's
    /// `FUN_101adc50`, <c>index + 8</c> in today's `0x18005a670`), never the init in force: a protocol 24 demo with a
    /// `vaudio_speex` init plays on the old client, so its celt packet before that init starts on 7 as its speex one does;
    /// with celt alone both start on 8.
    /// </summary>
    [TestCase(true, new[] { 7, 7 })]
    [TestCase(false, new[] { 8, 8 })]
    public void Update_AProtocol24DemoWithOrWithoutASpeexInit_PlaysEveryStartOnItsClientsChannel(bool speex, int[] expected)
    {
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, ThreeFrames, Init: 0));
        heard.Add(new SceneVoiceInit(40, speex ? "vaudio_speex" : "vaudio_celt", 4, speex ? null : Rate));
        heard.Add(new SceneVoice(42, Speaker, false, speex ? new byte[28 * 10] : ThreeFrames, Init: 1));
        Recording sink = new();

        Run(Presenter(firstTick: 0, oldClient: VoicePresenter.IsOldClientsDemo(24, heard.VoiceInits)), sink, heard, 0, 90);

        sink.Played.Select(played => played.Channel).ShouldBe(expected);
    }

    /// <summary>A jump into the pad starts nothing until the pad drains, on the playthrough's frame.</summary>
    [Test]
    public void Update_AJumpIntoThePad_StartsWhenThePlaythroughWould()
    {
        HudHeard heard = Speech(proximity: false);
        Recording sink = new();
        VoicePresenter presenter = Presenter();

        presenter.Update(sink, 12, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);
        int quiet = sink.Played.Count;
        int started = RunUntil(presenter, sink, heard, 13, 30, () => sink.Played.Count > 0, from: Tick);

        (quiet, started).ShouldBe((0, 16));
    }

    /// <summary>A step back is a landing: what played is silenced, and the channel is the one the playthrough has at the tick.</summary>
    [Test]
    public void Update_AStepBack_SilencesAndLandsTheEarlierChannel()
    {
        HudHeard heard = Speech(proximity: false);
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        Run(presenter, sink, heard, 9, 20);

        presenter.Update(sink, 14, jumped: false, Origin, Ears, 1d, View, Nowhere, heard: heard);

        (sink.Silenced.Single(), presenter.Channels.HasStarted(0), presenter.Channels.Buffered(0), presenter.Speaking.Count).ShouldBe(
            ((View, 8), false, 2 * Written, 0));
    }

    /// <summary>
    /// A frame the host does not cover hears nothing, and the next one it does is a landing: the packet the uncovered frame
    /// missed is played in, so the channel matches the playthrough's (4,605 arrived, 1,281 read by the paints of 17 to 20).
    /// The device paints on through the uncovered frame and the landing's, so the paints are the playthrough's.
    /// </summary>
    [Test]
    public void Update_AFrameTheHostDoesNotCover_IsCaughtUpByTheNextThatIs()
    {
        HudHeard heard = Heard(
            new SceneVoice(10, Speaker - 1, false, ThreeFrames, Init: 0),
            new SceneVoice(11, Speaker - 1, false, ThreeFrames, Init: 0),
            new SceneVoice(12, Speaker - 1, false, ThreeFrames, Init: 0));
        VoicePresenter presenter = Presenter();
        Recording sink = new();
        Run(presenter, sink, heard, 9, 11);

        presenter.Update(sink, 12, jumped: false, Origin, Ears, 3 * Tick, View, Nowhere, heard: null);
        int missed = presenter.Channels.Buffered(0);
        Run(presenter, sink, heard, 13, 20, from: 4 * Tick);

        (missed, presenter.Channels.Buffered(0)).ShouldBe((2 * Written, (3 * Written) - (FirstRead + (4 * PerPaint))));
    }

    [Test]
    public void Update_WithVoiceDisabled_PlaysNothingAndIdlesTheOverdriveDisabled()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        presenter.Enabled = false;

        Run(presenter, sink, Speech(proximity: false), 9, 20);

        (sink.Played.Count, presenter.Speaking.Count, sink.Idles[^1]).ShouldBe((0, 0, (0, 0f, false)));
    }

    /// <summary>
    /// `voice_scale` is read by `CAutoGain::Reset` at the assignment: the first 128 samples pass at the reset's 1.0, and the
    /// second block's gain is <c>scale × 1.0</c>, so at 0 everything from sample 128 is silence. The write blends the
    /// edge: the 128th written is <c>(int)(0.999 × (0 - 1000) + 1000) = 1</c>. Tick 17's paint reads the first 257.
    /// </summary>
    [Test]
    public void Update_AtVoiceScaleZero_SilencesFromTheSecondBlock()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        presenter.Scale = 0f;

        Run(presenter, sink, Speech(proximity: false), 9, 17);

        short[] first = sink.Fed.Single().Samples.ToArray();
        (first[0], first[126], first[127]).ShouldBe(((short)1000, (short)1000, (short)1));
        first[128..].ShouldAllBe(sample => sample == 0);
    }

    /// <summary>
    /// The overdrive counts the channels in use (B549): from the assigning packet, through the pad, to the free, on the
    /// host frame time. One frame's 511, started at 16, is read empty at 18.
    /// </summary>
    [Test]
    public void Update_AChannelFromArrivalToItsFree_IsCountedInUseOnDemoTime()
    {
        Recording sink = new();
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, OneFrame, Init: 0));

        Run(Presenter(), sink, heard, 9, 19);

        sink.Idles.Select(idle => idle.Assigned).ShouldBe([0, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0]);
        sink.Idles[1].FrameTime.ShouldBe(Tick);
    }

    /// <summary>`IsPlayerSpeaking` follows `VoiceStatus`: from the start, not the pad, to the free (B549), 16 to 18.</summary>
    [Test]
    public void Update_ASpeaker_SpeaksFromTheStartToTheFree()
    {
        VoicePresenter presenter = Presenter();
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, OneFrame, Init: 0));
        List<bool> speaking = [];

        for (int tick = 9; tick <= 19; tick++)
        {
            presenter.Update(new Recording(), tick, jumped: false, Origin, Ears, (tick - 9) * Tick, View, Nowhere, heard: heard);
            speaking.Add(presenter.Speaking.Contains(Speaker));
        }

        speaking.ShouldBe([false, false, false, false, false, false, false, true, true, false, false]);
    }

    /// <summary>`cl_voice_filter` drops a packet whose speaker's name does not contain it before any channel is assigned.</summary>
    [TestCase("Alice", 1)]
    [TestCase("Bob", 0)]
    public void Update_AHeardPacketTheFilterDrops_AssignsNothing(string speaker, int assigned)
    {
        VoicePresenter presenter = Presenter();
        presenter.Filter = "lic";

        Run(presenter, new Recording(), Heard(new SceneVoice(10, Speaker - 1, false, ThreeFrames, Init: 0, Speaker: speaker)), 9, 10);

        presenter.Channels.Assignments.ShouldBe(assigned);
    }

    /// <summary>
    /// An init read mid-speech is `Voice_Init`, whose `Voice_Deinit` ends every channel on its frame, buffered speech and
    /// all; one `Voice_Init` refuses (an unknown codec) changes nothing, the control.
    /// </summary>
    [TestCase("vaudio_speex", 1, 0)]
    [TestCase("vaudio_miles", 0, 1)]
    public void Update_AnInitReadMidSpeech_EndsTheChannelOnItsFrame(string codec, int silenced, int inUse)
    {
        HudHeard heard = Speech(proximity: false);
        heard.Add(new SceneVoiceInit(18, codec, 4, null));
        Recording sink = new();
        VoicePresenter presenter = Presenter(oldClient: VoicePresenter.IsOldClientsDemo(0, heard.VoiceInits));

        Run(presenter, sink, heard, 9, 18);

        (sink.Silenced.Count, presenter.Channels.InUse, presenter.Speaking.Count).ShouldBe((silenced, inUse, inUse));
    }

    /// <summary>`Voice_AssignChannel` finds no free record for a sixth speaker at once: dropped, never decoded.</summary>
    [Test]
    public void Update_ASixthHeardSpeaker_HoldsNoChannel()
    {
        VoicePresenter presenter = Presenter();

        Run(presenter, new Recording(), Heard([.. Enumerable.Range(1, 6).Select(client => new SceneVoice(10, client, false, OneFrame, Init: 0))]), 9, 10);

        (presenter.Channels.Assignments, presenter.Channels.InUse).ShouldBe((5, 5));
    }

    /// <summary>
    /// A channel whose sound another start took is freed: the steal deletes the channel's mixer, whose release of
    /// `CAudioSourceVoice` (engine.dll x64 `0x18005a520`, the last reference) runs its destructor (`0x18005a3d0`), which
    /// calls the free (`0x1800578c0`) on its channel: the record empties and `VoiceStatus` reports 0. Fed once, at 17; the
    /// sink refuses the feed at 18, and the channel is free from then.
    /// </summary>
    [Test]
    public void Update_AStolenSound_FreesItsChannel()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        Run(presenter, sink, heard, 9, 17);
        bool speakingBefore = presenter.Speaking.Contains(Speaker);
        sink.Keeps = false;

        Run(presenter, sink, heard, 18, 18, from: 9 * Tick);

        (speakingBefore, sink.Fed.Count, presenter.Speaking.Contains(Speaker), presenter.Channels.InUse).ShouldBe((true, 1, false, 0));
    }

    /// <summary>
    /// **A landing replays the mixer on the playthrough's clock** (D270): frames of 0.015 s, 661.5 output samples, paint
    /// whole 512-sample buffers as the queue drains, and the replay paints the same buffers as a playthrough from its start.
    /// </summary>
    [Test]
    public void Update_AJumpOnFramesOf15Milliseconds_LandsThePlaythroughsRing()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, null));
        heard.Add(new SceneVoice(10, Speaker - 1, false, new byte[64 * 20], Init: 0));
        heard.Add(new SceneVoice(11, Speaker - 1, false, new byte[64 * 20], Init: 0));
        VoicePresenter playing = Presenter(interval: 0.015f);
        // At 1x the frame is the demo's float interval exactly, as the replay steps.
        Run(playing, new Recording(), heard, 9, 40, perTick: (double)0.015f);
        VoicePresenter jumped = Presenter(interval: 0.015f);

        jumped.Update(new Recording(), 40, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);

        (jumped.Channels.Buffered(0), playing.Channels.Buffered(0) > 0, jumped.Paint.State).ShouldBe(
            (playing.Channels.Buffered(0), true, playing.Paint.State));
    }

    /// <summary>
    /// A landing replays the start's frame and the paints after it as the playthrough does: one frame of 511 samples is read
    /// empty at 18 and freed there, so a jump to 18 lands with nobody speaking, as playing to 18 does.
    /// </summary>
    [Test]
    public void Update_AJumpPastAShortSpurtsStart_LandsItFreed()
    {
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, OneFrame, Init: 0));
        VoicePresenter playing = Presenter();
        Run(playing, new Recording(), heard, 9, 18);
        VoicePresenter jumped = Presenter();

        jumped.Update(new Recording(), 18, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);

        (playing.Channels.InUse, jumped.Channels.InUse, jumped.Speaking.Count).ShouldBe((0, 0, 0));
    }

    /// <summary>A landing on a tick the host holds nothing before still runs the inits read by it.</summary>
    [Test]
    public void Update_ALandingWithNothingHeldBeforeTheTick_RunsTheInitsReadByIt()
    {
        HudHeard heard = Speech(proximity: false);
        heard.Forget(20);
        VoicePresenter presenter = Presenter();

        presenter.Update(new Recording(), 20, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);

        presenter.Channels.InForce.ShouldNotBeNull().Codec.ShouldBe("vaudio_celt");
    }

    /// <summary>
    /// `ProcessVoiceData` drops a packet read while `voice_enable` is 0: re-enabled at 11, the packet read at 10 never plays,
    /// and the one read at 11 assigns on its own frame and starts after its own pad, at 17.
    /// </summary>
    [Test]
    public void Update_APacketReadWhileVoiceIsOff_NeverPlays()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        presenter.Enabled = false;
        Run(presenter, sink, heard, 9, 10);
        presenter.Enabled = true;

        int started = RunUntil(presenter, sink, heard, 11, 30, () => sink.Played.Count > 0, from: 2 * Tick);

        (started, presenter.Channels.Assignments).ShouldBe((17, 1));
    }

    /// <summary>
    /// The span voice was off for stays dropped when a landing follows without a jump: off through 10, on at 11 on a frame
    /// the host does not cover, then covered at 12, a landing. Its replay starts after 10, so the packet read at 10 never
    /// plays and the one at 11 starts after its own pad, at 17. The control is a jump to 12, the playthrough with voice on,
    /// which hears both and starts at 16.
    /// </summary>
    [TestCase(false, 17)]
    [TestCase(true, 16)]
    public void Update_ALandingRightAfterVoiceComesOn_ReplaysNothingReadWhileOff(bool jump, int expected)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        presenter.Enabled = false;
        Run(presenter, sink, heard, 9, 10);
        presenter.Enabled = true;
        presenter.Update(sink, 11, jumped: false, Origin, Ears, 2 * Tick, View, Nowhere, heard: null);

        presenter.Update(sink, 12, jumped: jump, Origin, Ears, 3 * Tick, View, Nowhere, heard: heard);
        int started = sink.Played.Count > 0 ? 12 : RunUntil(presenter, sink, heard, 13, 30, () => sink.Played.Count > 0, from: 4 * Tick);

        started.ShouldBe(expected);
    }

    /// <summary>
    /// A known codec's packet that frames as nothing (Steam Voice that is not a voice record) still assigns, holds its pad,
    /// starts and speaks. `Voice_Idle` (`0x180058090`) starts the sound whatever the ring holds, so it starts on nothing,
    /// at 16. Tick 17's paint at 44100 asks 513, all silence (`Voice_GetOutputData` pads what it does not hold); that read
    /// of the empty ring starves it, and the frame's `Voice_Idle` frees it, at 17.
    /// </summary>
    [Test]
    public void Update_APacketAKnownCodecFramesAsNothing_StartsOnNothingAndIsFreedAfter()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "steam", 4, null));
        heard.Add(new SceneVoice(10, 4, false, new byte[280], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = Presenter();

        int started = RunUntil(presenter, sink, heard, 9, 30, () => presenter.Speaking.Contains(5));
        int freed = RunUntil(presenter, sink, heard, started + 1, 30, () => sink.Silenced.Count > 0, from: (started + 1 - 9) * Tick);

        Recording.Play played = sink.Played.ShouldHaveSingleItem("it started on nothing");
        (presenter.Channels.Assignments, started, played.Sample.SampleRate, freed, presenter.Speaking.Count, played.Channel).ShouldBe(
            (1, 16, 44100, 17, 0, 8), "the control: today's client starts channel 0 on index + 8");
        (played.Sample.FrameCount, sink.Fed.Single().Samples.Length).ShouldBe((0, 513));
        sink.Fed.Single().Samples.ToArray().ShouldAllBe(sample => sample == 0);
    }

    /// <summary>
    /// `MIX_MixChannelsToPaintbuffer` (x64 `0x18003f7f0`, 2011 `FUN_10199f30`) runs passes at 11025, 22050 and 44100 only
    /// and mixes a channel only in the pass at its source's rate (`CAudioSourceVoice`, `Voice_SamplesPerSec`,
    /// `0x180058e80`). A ring at any other rate, 0 among them, is never read, so never starved: the channel speaks from its
    /// start until the next `Voice_Deinit`, here an init at 40. The control is 22050, which the pass reads empty and
    /// `Voice_Idle` frees at 18.
    /// </summary>
    [TestCase(0, 0, 1, 1)]
    [TestCase(8000, 0, 1, 1)]
    [TestCase(16000, 0, 1, 1)]
    [TestCase(24000, 0, 1, 1)]
    [TestCase(22050, 3, 0, 1)]
    public void Update_AChannelAtARateNoPassPaints_IsHeldUntilADeinit(int rate, int fed, int inUseBeforeTheDeinit, int silenced)
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, rate));
        heard.Add(new SceneVoice(10, 4, false, OneFrame, Init: 0));
        heard.Add(new SceneVoiceInit(40, "vaudio_celt", 4, rate));
        Recording sink = new();
        VoicePresenter presenter = Presenter();

        int started = RunUntil(presenter, sink, heard, 9, 30, () => presenter.Speaking.Contains(5));
        Run(presenter, sink, heard, started + 1, 39, from: (started + 1 - 9) * Tick);
        (int, int, int) before = (sink.Fed.Count, presenter.Channels.InUse, sink.Silenced.Count);
        Run(presenter, sink, heard, 40, 40, from: 31 * Tick);

        (started, before, presenter.Channels.InUse, sink.Silenced.Count).ShouldBe(
            (16, (fed, inUseBeforeTheDeinit, 1 - inUseBeforeTheDeinit), 0, silenced));
    }

    /// <summary>
    /// `S_StartDynamicSound` (`0x18002dd10`) picks the channel before it makes a mixer, and with none returns with neither.
    /// So a start refused for want of a channel is never painted or starved, and is held until a `Voice_Deinit`, at any
    /// rate. With a channel, a 22050 start is painted and freed at 18
    /// (<see cref="Update_AChannelReadEmpty_IsFreedAndItsSoundSilenced"/>, the control).
    /// </summary>
    [TestCase(0)]
    [TestCase(22050)]
    public void Update_AStartWithNoChannelFree_IsHeldUntilADeinit(int rate)
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, rate));
        heard.Add(new SceneVoice(10, 4, false, new byte[64], Init: 0));
        Recording sink = new() { Refuses = StartRefusal.NoDynamicChannel };
        VoicePresenter presenter = Presenter();

        int started = RunUntil(presenter, sink, heard, 9, 30, () => presenter.Speaking.Contains(5));
        Run(presenter, sink, heard, started + 1, 30, from: (started + 1 - 9) * Tick);

        (started, presenter.Channels.InUse, presenter.Speaking.Contains(5)).ShouldBe((16, 1, true));
    }

    /// <summary>
    /// A decoder's rejected frames are counted on the played path alone: two packets each rejecting one frame count 2,
    /// and a jump that replays them counts nothing more.
    /// </summary>
    [Test]
    public void Update_AJumpReplayingRejectedFrames_CountsThemOnlyAsPlayed()
    {
        HudHeard heard = Speech(proximity: false);
        VoicePresenter presenter = Presenter(rejects: 1);
        Recording sink = new();
        Run(presenter, sink, heard, 9, 12);
        int played = presenter.RejectedFrames;

        presenter.Update(sink, 20, jumped: true, Origin, Ears, 4 * Tick, View, Nowhere, heard: heard);

        // The control: the channels counted the replay's decodes too, so the landing did decode them.
        (played, presenter.RejectedFrames, presenter.Channels.RejectedFrames).ShouldBe((2, 2, 4));
    }

    /// <summary>A landing with no heard list reports nothing replayed, not the landing before it.</summary>
    [Test]
    public void Update_ALandingWithNoHeardListAfterOneWithPackets_ReportsNothing()
    {
        HudHeard heard = Speech(proximity: false);
        VoicePresenter presenter = Presenter();
        Recording sink = new();
        presenter.Update(sink, 20, jumped: true, Origin, Ears, 4 * Tick, View, Nowhere, heard: heard);
        int before = presenter.LastLanding.Packets;

        presenter.Update(sink, 30, jumped: true, Origin, Ears, 4 * Tick, View, Nowhere, heard: null);

        (before > 0, presenter.LastLanding).ShouldBe((true, (0, TimeSpan.Zero)));
    }

    /// <summary>A demo replaced: every voice is silenced and the channels start over.</summary>
    [Test]
    public void Withdraw_WhileAVoicePlays_SilencesItAndFreesTheChannels()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        Run(presenter, sink, Speech(proximity: false), 9, 17);

        presenter.Withdraw(sink);

        (sink.Silenced.Single(), presenter.Channels.InUse, presenter.Speaking.Count).ShouldBe(((View, 8), 0, 0));
    }

    /// <remarks>
    /// `SND_Spatialize` (engine.dll FUN_180029440) re-spatialises a voice channel every frame as any other (B731): a
    /// proximity voice joins the followed channels at its speaker, by its handle and at 80 dB, so a speaker who walks to
    /// the other side is heard there. A non-proximity voice is at the ears, which no turn moves, and is not followed.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Update_AChannelStarting_IsFollowedOnlyWhenProximity(bool proximity, int followed)
    {
        Recording sink = new();
        ActiveLoops loops = new();
        VoicePresenter presenter = Presenter();
        presenter.Loops = loops;

        Run(presenter, sink, Speech(proximity), 9, 16, speakerAt: entity => entity == Speaker ? (0f, -1000f, 0f, 0f) : null);

        sink.Played.ShouldHaveSingleItem("the control: the channel started");
        loops.Count.ShouldBe(followed);

        if (proximity)
        {
            loops.Follow(entity => entity == Speaker ? (0f, 1000f, 0f, 0f) : null);
            (int voice, float left, float right) = loops.PansAt(Origin, Ears).ShouldHaveSingleItem();
            voice.ShouldBe(7);
            left.ShouldBeGreaterThan(right, "walked round to the listener's left");
            loops.GainsAt(0f, 0f, 0f, 1f).ShouldHaveSingleItem().Gain.ShouldBe(SoundGain.AtDistance(80, 1000f));
        }
    }

    /// <remarks>
    /// A non-proximity voice is the view entity's sound (`VoiceSE_StartChannel`), 12 units ahead, and `SND_Spatialize`
    /// asks for the view entity's model radius (`soundsource != 0`, FUN_180029440): 12 inside a 49 radius is weight 1, and
    /// at weight 1 the view entity's ears are summed, 0.9 + 0.9 (FUN_180027560). With no radius known it is the forward
    /// share alone, 1 − 0x3eb52100 (the headphone law's 45° rear term), as `ActiveLoops` gives the same entity's sound.
    /// </remarks>
    [TestCase(49f, true)]
    [TestCase(0f, false)]
    public void Update_ANonProximityChannel_IsTheViewEntitysSoundInsideItsRadius(float radius, bool inside)
    {
        float share = inside ? 1.8f : 1f - BitConverter.Int32BitsToSingle(0x3eb52100);
        Recording sink = new();

        Run(Presenter(), sink, Speech(proximity: false), 9, 16, speakerAt: entity => entity == View ? (500f, 500f, 0f, radius) : null);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        played.Left.ShouldBe(share, 1e-5f);
        played.Right.ShouldBe(share, 1e-5f);
    }

    /// <remarks>
    /// The start is spatialised as each later pass is (B731): the speaker where the client puts it, with its model radius,
    /// so the pan the voice starts at is the one the followed channel holds. 1000 units off inside a 2000 radius is mono, 0.9
    /// in each ear; with no radius it is all in the right ear.
    /// </remarks>
    [TestCase(2000f)]
    [TestCase(0f)]
    public void Update_AProximityChannelStarting_StartsAtThePanItIsFollowedAt(float radius)
    {
        Recording sink = new();
        ActiveLoops loops = new();
        VoicePresenter presenter = Presenter();
        presenter.Loops = loops;

        Run(presenter, sink, Speech(proximity: true), 9, 16, speakerAt: entity => entity == Speaker ? (0f, -1000f, 0f, radius) : null);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        (_, float left, float right) = loops.PansAt(Origin, Ears).ShouldHaveSingleItem();
        (played.Left, played.Right).ShouldBe((left, right));
        (left < right).ShouldBe(radius == 0f, "the control: the radius decides the pan");
    }

    /// <remarks>
    /// A voice channel is a dynamic channel the steal weighs (engine.dll FUN_18002a480, B730): from the local player
    /// (`source == player slot + 1`, FUN_180018f30's +0x48 check) another source's start passes it over.
    /// </remarks>
    [TestCase(View, true)]
    [TestCase(5, false)]
    public void Update_TheViewEntitysChannel_TellsTheStealWhetherItIsTheLocalPlayers(int localPlayer, bool fromLocalPlayer)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        presenter.LocalPlayer = localPlayer;
        presenter.VoiceSteal = 1;

        Run(presenter, sink, Speech(proximity: false), 9, 16);

        SoundPlace place = sink.Places.ShouldHaveSingleItem();
        (place.FromLocalPlayer, place.VoiceSteal, place.Origin).ShouldBe((fromLocalPlayer, (int?)1, ((float, float, float)?)Origin));
    }

    [Test]
    public void Update_AProximityChannel_IsAttenuatedAt80DecibelsFromTheSpeaker()
    {
        Recording sink = new();

        Run(Presenter(), sink, Speech(proximity: true), 9, 16, speakerAt: entity => entity == Speaker ? (0f, -1000f, 0f, 0f) : null);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        (played.Entity, played.Gain).ShouldBe((Speaker, SoundGain.AtDistance(80, 1000f)));
        played.Right.ShouldBeGreaterThan(played.Left, "the speaker stands to the listener's right");
    }

    /// <remarks>A close speaker's voice is a channel in the world as any other, so a wall turns it down (B1039); the followed channel holds the same.</remarks>
    [Test]
    public void Update_AProximityChannelBehindAWall_StartsAndIsFollowedAtTheWallsShare()
    {
        Recording sink = new();
        ActiveLoops loops = new();
        loops.Walls.Trace = static (_, _) => (0.5f, false);
        VoicePresenter presenter = Presenter();
        presenter.Loops = loops;

        Run(presenter, sink, Speech(proximity: true), 9, 16, speakerAt: entity => entity == Speaker ? (0f, -1000f, 0f, 0f) : null);

        float expected = SoundGain.AtDistance(80, 1000f) * 0.3935489f;
        sink.Played.ShouldHaveSingleItem().Gain.ShouldBe(expected, 0.00001f);
        loops.GainsAt(0f, 0f, 0f, 1f).ShouldHaveSingleItem().Gain.ShouldBe(expected, 0.00001f);
    }

    /// <remarks>
    /// A voice channel pans by the device's law as any channel does (B724): a speaker 45° to the front right is 0.35/0.875
    /// on headphones and the right speaker alone on two.
    /// </remarks>
    [TestCase(true, 0.35002905f, 0.875f)]
    [TestCase(false, 0f, 1f)]
    public void Update_AProximityChannelAheadRight_IsPannedByTheDevicesLaw(bool headphones, float left, float right)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        presenter.Headphones = headphones;

        Run(presenter, sink, Speech(proximity: true), 9, 16, speakerAt: entity => entity == Speaker ? (100f, -100f, 0f, 0f) : null);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();
        played.Left.ShouldBe(left, 1e-6f);
        played.Right.ShouldBe(right, 1e-6f);
    }

    /// <summary>
    /// The seek HUD's speakers are the playthrough's at every tick (D270, B928: one state machine): the host's walk is this
    /// presenter's own passes, one every tick, and a playthrough at 1x from tick 0 leaves the same
    /// <see cref="VoicePresenter.Speaking"/> on each pass. The fixture: six speakers at once (the sixth finds no
    /// channel), one speaking again after its channel ran dry, a second init ending everyone, and speech after it.
    /// </summary>
    [Test]
    public void SpeakerWalk_SixSpeakersAndASecondInit_IsThePlaythroughsSpeakingAtEveryTick()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, Rate));
        foreach (int client in Enumerable.Range(0, 6))
        {
            heard.Add(new SceneVoice(10, client, false, ThreeFrames, Init: 0));
        }

        heard.Add(new SceneVoice(60, 1, false, OneFrame, Init: 0));
        heard.Add(new SceneVoice(61, 1, false, OneFrame, Init: 0));
        heard.Add(new SceneVoice(100, 5, false, ThreeFrames, Init: 0));
        heard.Add(new SceneVoiceInit(110, "vaudio_celt", 4, Rate));
        heard.Add(new SceneVoice(140, 2, false, ThreeFrames, Init: 1));
        VoicePresenter presenter = Presenter(firstTick: 0);
        VoiceSpeakerWalk walk = new(_ => new Writing(_ => 1000));
        Recording sink = new();
        List<string> played = [];
        List<string> walked = [];

        for (int tick = 0; tick <= 260; tick++)
        {
            presenter.Update(sink, tick, jumped: false, Origin, Ears, tick * (double)Tick, View, Nowhere, heard: heard);
            walk.Step(heard, tick, Tick);
            played.Add(tick + ": " + string.Join(",", presenter.Speaking.Order()));
        }

        for (int tick = 0; tick <= 260; tick++)
        {
            walked.Add(tick + ": " + string.Join(",", walk.SpeakingAt(tick, string.Empty).Order()));
        }

        walked.ShouldBe(played);
        played.ShouldContain("16: 1,2,3,4,5", "the control: five speak at once and the sixth finds no channel");
        walk.Speech.Count.ShouldBeGreaterThanOrEqualTo(8, "the control: every speaker's spans, the second init's included");
    }

    /// <summary>
    /// What the host has let go of leaves the walk with the last silence before it, and not inside a spurt: player 2 speaks
    /// alone, then 3 and 4 overlap, 3 ending first. Held after a tick where 4 still speaks, every span is kept, as a listed
    /// speaker's place in the rows is; held after all three ended, only 5's, who speaks now, is left.
    /// </summary>
    [Test]
    public void SpeakerWalk_OfAHostThatForgets_DropsSpansBackToASilence()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, Rate));
        heard.Add(new SceneVoice(10, 1, false, ThreeFrames, Init: 0));
        heard.Add(new SceneVoice(60, 2, false, ThreeFrames, Init: 0));

        foreach (int tick in new[] { 62, 66, 70, 74 })
        {
            heard.Add(new SceneVoice(tick, 3, false, ThreeFrames, Init: 0));
        }

        heard.Add(new SceneVoice(195, 4, false, ThreeFrames, Init: 0));

        VoiceSpeakerWalk walk = new(_ => new Writing(_ => 1000));

        for (int tick = 0; tick <= 200; tick++)
        {
            walk.Step(heard, tick, Tick);
        }

        walk.Speech.Select(static speech => speech.Entity).ShouldBe([2, 3, 4], "the control: every span so far");

        int ended = walk.Speech[1].EndTick;

        walk.Speech[2].EndTick.ShouldBeGreaterThan(ended + 1, "the control: the two overlap and 3 ends last");

        heard.Forget(ended);
        walk.Step(heard, 201, Tick);
        walk.Speech.Select(static speech => speech.Entity).ShouldBe([2, 3, 4, 5], "4 speaks on over the tick, and 5 begins");

        heard.Forget(150);
        walk.Step(heard, 202, Tick);
        walk.Speech.Select(static speech => (speech.Entity, speech.EndTick)).ShouldBe([(5, VoiceSpeech.Open)]);
    }

    /// <summary>
    /// A ring no pass paints is never read, so never starved: its speaker speaks from the start to the deinit. At 8000 a
    /// packet at tick 10 pads 0.1 s, crossing zero on the seventh countdown, and starts at 16; the second init at 50 ends
    /// it. Hand-computed, not compared with another run.
    /// </summary>
    [Test]
    public void SpeakerWalk_ARingNoPassPaints_SpeaksFromItsStartToTheDeinit()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, 8000));
        heard.Add(new SceneVoice(10, Speaker - 1, false, ThreeFrames, Init: 0));
        heard.Add(new SceneVoiceInit(50, "vaudio_celt", 4, 8000));

        VoiceSpeakerWalk walk = new(_ => new Writing(_ => 1000));

        // A host's frame can run several ticks: each is stepped.
        walk.Step(heard, 0, Tick);
        walk.Step(heard, 60, Tick);

        walk.Speech.ShouldBe([new VoiceSpeech(Speaker, 16, 50)]);
    }

    /// <summary>
    /// A packet on the demo's first tick: the walk's first pass is the playthrough's own first, a landing that plays that
    /// one frame with no frame time before it (D270), so the walk is the playthrough's at every tick, from its first.
    /// </summary>
    [Test]
    public void SpeakerWalk_APacketOnTheFirstTick_IsThePlaythroughsSpeakingAtEveryTick()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, Rate));
        heard.Add(new SceneVoice(5, Speaker - 1, false, ThreeFrames, Init: 0));
        heard.Add(new SceneVoice(6, Speaker - 1, false, ThreeFrames, Init: 0));

        VoicePresenter presenter = Presenter(firstTick: 5);
        VoiceSpeakerWalk walk = new(_ => new Writing(_ => 1000));
        Recording sink = new();
        List<string> played = [];
        List<string> walked = [];

        for (int tick = 5; tick <= 60; tick++)
        {
            presenter.Update(sink, tick, jumped: false, Origin, Ears, (tick - 5) * (double)Tick, View, Nowhere, heard: heard);
            walk.Step(heard, tick, Tick);
            played.Add(tick + ": " + string.Join(",", presenter.Speaking.Order()));
            walked.Add(tick + ": " + string.Join(",", walk.SpeakingAt(tick, string.Empty).Order()));
        }

        walked.ShouldBe(played);
        walk.Speech.ShouldHaveSingleItem("the control: the speaker spoke").StartTick.ShouldBe(11);
    }

    /// <summary>
    /// The mixer's paints are the client build's, decided once a demo: the 2011 client's for protocols 1 to 23 and for any
    /// demo carrying a `vaudio_speex` init (D288), today's otherwise. The first pass's frame of nothing paints toward
    /// 0.1 s ahead, which the 2011 client rounds to 4412 and today's paints as 9 buffers, 4608 — before any init is read.
    /// </summary>
    [TestCase(16, null, 4412L)]
    [TestCase(24, null, 4608L)]
    [TestCase(0, null, 4608L)]
    [TestCase(24, "vaudio_celt", 4608L)]
    [TestCase(24, "vaudio_speex", 4412L)]
    [TestCase(0, "VAUDIO_SPEEX", 4412L)]
    public void Update_TheFirstPassByProtocolAndInits_PaintsAsThatClient(int protocol, string? laterInit, long painted)
    {
        SceneVoiceInit[] inits = laterInit is null ? [] : [new SceneVoiceInit(500, laterInit, 4, null)];
        VoicePresenter presenter = Presenter(oldClient: VoicePresenter.IsOldClientsDemo(protocol, inits));

        presenter.Update(new Recording(), 9, jumped: false, Origin, Ears, 0d, View, Nowhere);

        presenter.Paint.Painted.ShouldBe(painted);
    }

    /// <summary>
    /// A demo is the 2011 client's when that client recorded it, protocol 1 to 23, or when it carries a `vaudio_speex` init
    /// (D288), at any protocol; protocol 0 is a demo with no `svc_ServerInfo`, today's client.
    /// </summary>
    [TestCase(0, null, false)]
    [TestCase(1, null, true)]
    [TestCase(16, null, true)]
    [TestCase(23, null, true)]
    [TestCase(24, null, false)]
    [TestCase(24, "vaudio_celt", false)]
    [TestCase(24, "vaudio_speex", true)]
    public void IsOldClientsDemo_ByProtocolAndInits_IsTheRecordingsClient(int protocol, string? init, bool expected)
    {
        SceneVoiceInit[] inits = init is null ? [] : [new SceneVoiceInit(0, "vaudio_celt", 4, Rate), new SceneVoiceInit(500, init, 4, null)];

        VoicePresenter.IsOldClientsDemo(protocol, inits).ShouldBe(expected);
    }

    /// <summary>
    /// The paint never switches mid-demo: at protocol 24 a demo with a `vaudio_speex` init paints as the 2011 client every
    /// frame, across a `vaudio_celt` init, the speex init, a speech and a deinit back to `vaudio_celt`. The control is a
    /// clock alone painting the 2011 way on the same frames.
    /// </summary>
    [Test]
    public void Update_AcrossASpeexInitAndADeinit_PaintsOneWayAllDemo()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, Rate));
        heard.Add(new SceneVoice(5, Speaker - 1, false, ThreeFrames, Init: 0));
        heard.Add(new SceneVoiceInit(20, "vaudio_speex", 4, null));
        heard.Add(new SceneVoice(22, Speaker - 1, false, new byte[28 * 10], Init: 1));
        heard.Add(new SceneVoiceInit(40, "vaudio_celt", 4, Rate));
        VoicePresenter presenter = Presenter(firstTick: 0, oldClient: VoicePresenter.IsOldClientsDemo(24, heard.VoiceInits));
        SoundPaint alone = new();
        List<int> paints = [];
        List<string> states = [];
        List<string> expected = [];

        for (int tick = 0; tick <= 60; tick++)
        {
            presenter.Update(new Recording(), tick, jumped: false, Origin, Ears, tick * (double)Tick, View, Nowhere, heard: heard);
            alone.Update(tick == 0 ? 0f : Tick, tick == 0 ? 0d : Tick, 0.1f, oldClient: true, paints);
            states.Add(tick + ": " + presenter.Paint.State);
            expected.Add(tick + ": " + alone.State);
        }

        states.ShouldBe(expected);
    }

    /// <summary>
    /// A landing on a tick whose whole span the host no longer holds is the playthrough's: the inits read in it are replayed
    /// on their frames (`HudHeard` keeps every init), so a `vaudio_speex` init read at 55 is in force at 56, as in the
    /// playthrough, with no packet after it to run it. The control: the playthrough's init in force is the 2011 client's.
    /// </summary>
    [Test]
    public void Update_ALandingPastAForgottenInit_LeavesThePlaythroughsChannels()
    {
        HudHeard all = new();
        HudHeard held = new();
        foreach (HudHeard heard in (HudHeard[])[all, held])
        {
            heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, Rate));
            heard.Add(new SceneVoice(10, Speaker - 1, false, ThreeFrames, Init: 0));
            heard.Add(new SceneVoiceInit(55, "vaudio_speex", 4, null));
        }

        held.Forget(56);
        VoicePresenter playthrough = Presenter(firstTick: 0, oldClient: true);
        VoicePresenter landed = Presenter(firstTick: 0, oldClient: true);

        Run(playthrough, new Recording(), all, 0, 56);
        landed.Update(new Recording(), 56, jumped: false, Origin, Ears, 0d, View, Nowhere, heard: held);

        ChannelState(landed).ShouldBe(ChannelState(playthrough));
        landed.Paint.State.ShouldBe(playthrough.Paint.State);
        playthrough.Channels.InForce?.Codec.ShouldBe("vaudio_speex", "the control: the speex init is in force");
    }

    /// <summary>
    /// A paused frame is frozen (D279): who is drawn speaking holds while the voice plays on and its channel is freed as
    /// it starves. The control: the channel is freed, and the first pass after the pause shows it.
    /// </summary>
    [Test]
    public void Update_WhileFrozen_HoldsWhoIsSpeaking()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        Run(presenter, sink, heard, 9, 20);
        string before = string.Join(",", presenter.Speaking);

        presenter.Frozen = true;
        for (int pass = 1; pass <= 60; pass++)
        {
            presenter.Update(sink, 20, jumped: false, Origin, Ears, (11 + pass) * (double)Tick, View, Nowhere, heard: heard);
        }

        string frozen = string.Join(",", presenter.Speaking);
        int inUse = presenter.Channels.InUse;
        presenter.Frozen = false;
        presenter.Update(sink, 20, jumped: false, Origin, Ears, 72 * (double)Tick, View, Nowhere, heard: heard);

        (before, frozen, inUse, presenter.Speaking.Count).ShouldBe(("3", "3", 0, 0));
    }

    /// <summary>
    /// Frozen holds only the paused frame itself (D279): played to 20 and paused there until the channel is freed, a pass
    /// on 20 still shows speaker 3; a step on to 21, a seek to 60 after all speech or into speaker 4's at 40, and a step
    /// back to 15 before speaker 3's start show their own tick's speakers, none of which is the held "3".
    /// </summary>
    [TestCase(20, false, "3")]
    [TestCase(21, false, "")]
    [TestCase(60, true, "")]
    [TestCase(40, true, "4")]
    [TestCase(15, false, "")]
    public void Update_WhileFrozen_HoldsOnlyTheSameFrame(int tick, bool jumped, string speaking)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Heard(
            new SceneVoice(10, Speaker - 1, false, ThreeFrames, Init: 0),
            new SceneVoice(11, Speaker - 1, false, ThreeFrames, Init: 0),
            new SceneVoice(30, Speaker, false, ThreeFrames, Init: 0),
            new SceneVoice(31, Speaker, false, ThreeFrames, Init: 0));
        Run(presenter, sink, heard, 9, 20);
        presenter.Frozen = true;
        for (int pass = 1; pass <= 60; pass++)
        {
            presenter.Update(sink, 20, jumped: false, Origin, Ears, (11 + pass) * (double)Tick, View, Nowhere, heard: heard);
        }

        int freed = presenter.Channels.InUse;

        presenter.Update(sink, tick, jumped, Origin, Ears, 72 * (double)Tick, View, Nowhere, heard: heard);

        (freed, string.Join(",", presenter.Speaking)).ShouldBe((0, speaking));
    }

    /// <summary>
    /// A paused frame the host had not landed on shows nobody; when the host lands on it, still paused and with no move,
    /// the landing's speakers show: the playthrough's at 20, speaker 3.
    /// </summary>
    [Test]
    public void Update_TheHostLandingWhileFrozen_ShowsItsSpeakers()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        Run(presenter, sink, null, 9, 20);
        presenter.Frozen = true;

        presenter.Update(sink, 20, jumped: false, Origin, Ears, 12 * (double)Tick, View, Nowhere, heard: heard);

        string.Join(",", presenter.Speaking).ShouldBe("3");
    }

    /// <summary>
    /// `voice_enable 0` ends every channel; while paused on the same frame the drawn speakers hold, and a move shows the
    /// nobody that voice off leaves: a step on to 21, or a seek that lands on 20 itself.
    /// </summary>
    [TestCase(20, false, "3")]
    [TestCase(21, false, "")]
    [TestCase(20, true, "")]
    public void Update_VoiceOffWhileFrozen_HoldsOnlyTheSameFrame(int tick, bool jumped, string speaking)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        Run(presenter, sink, Speech(proximity: false), 9, 20);
        presenter.Frozen = true;
        presenter.Enabled = false;

        presenter.Update(sink, tick, jumped, Origin, Ears, 12 * (double)Tick, View, Nowhere, heard: Speech(proximity: false));

        (presenter.Channels.InUse, string.Join(",", presenter.Speaking)).ShouldBe((0, speaking));
    }

    /// <summary>
    /// What a voice channel's mix groups are decided by (B1019): the engine's own name for its sound (0x180364a20), its source
    /// entity's class, and the level it is started at.
    /// </summary>
    [TestCase(false, View, 60)]
    [TestCase(true, Speaker, 80)]
    public void Update_AVoiceStarting_IsMixedAsVoiceSfxByItsSourcesClass(bool proximity, int source, int soundLevel)
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        presenter.ClassOf = static entity => $"C{entity}";

        Run(presenter, sink, Speech(proximity), 9, 20);

        sink.Places.ShouldHaveSingleItem().Mix.ShouldBe(new MixSource("?VoiceSfx", $"C{source}", soundLevel));
    }

    /// <summary>Every channel's part of the state the next pass reads, and the codec of the init in force.</summary>
    private static string ChannelState(VoicePresenter presenter)
    {
        VoiceChannels channels = presenter.Channels;
        IEnumerable<string> each = Enumerable.Range(0, VoiceChannels.Channels).Select(channel =>
            $"{channels.HasStarted(channel)}/{channels.EntityOf(channel)}/{channels.RateOf(channel)}/{channels.Buffered(channel)}");
        return channels.InForce?.Codec + ": " + string.Join(" ", each);
    }

    /// <summary>Two three-frame packets from <see cref="Speaker"/> at ticks 10 and 11, after the fixture's init at tick 0.</summary>
    private static HudHeard Speech(bool proximity) =>
        Heard(
            new SceneVoice(10, Speaker - 1, proximity, ThreeFrames, Init: 0),
            new SceneVoice(11, Speaker - 1, proximity, ThreeFrames, Init: 0));

    /// <summary>A host that heard the given packets, after a `vaudio_celt` init carrying <see cref="Rate"/> at tick 0.</summary>
    private static HudHeard Heard(params SceneVoice[] voice)
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, Rate));
        foreach (SceneVoice packet in voice)
        {
            heard.Add(packet);
        }

        return heard;
    }

    /// <summary>Plays ticks <paramref name="first"/> to <paramref name="last"/>, one a pass, the mixer at <paramref name="perTick"/> a tick from <paramref name="from"/>.</summary>
    private static void Run(
        VoicePresenter presenter,
        Recording sink,
        HudHeard? heard,
        int first,
        int last,
        double from = 0d,
        double perTick = Tick,
        Func<int, (float X, float Y, float Z, float Radius)?>? speakerAt = null) =>
        RunUntil(presenter, sink, heard, first, last, () => false, from, perTick, speakerAt);

    /// <summary>Plays ticks until <paramref name="until"/> holds; the tick it first held on, or -1.</summary>
    private static int RunUntil(
        VoicePresenter presenter,
        Recording sink,
        HudHeard? heard,
        int first,
        int last,
        Func<bool> until,
        double from = 0d,
        double perTick = Tick,
        Func<int, (float X, float Y, float Z, float Radius)?>? speakerAt = null)
    {
        for (int tick = first; tick <= last; tick++)
        {
            presenter.Update(sink, tick, jumped: false, Origin, Ears, from + ((tick - first) * perTick), View, speakerAt ?? Nowhere, heard: heard);

            if (until())
            {
                return tick;
            }
        }

        return -1;
    }

    private static (float X, float Y, float Z, float Radius)? Nowhere(int entity) => null;

    /// <summary>A presenter on 1/64 s ticks whose decoders write <paramref name="value"/> of a running sample index, 1000 by default.</summary>
    private static VoicePresenter Presenter(Func<int, short>? value = null, float interval = Tick, int rejects = 0, int firstTick = 9, bool oldClient = false) =>
        new()
        {
            Decoders = _ => new Writing(value ?? (_ => 1000), rejects),
            Interval = interval,
            FirstTick = firstTick,
            OldClient = oldClient,
            Scale = 1f,
        };

    /// <summary>Writes <paramref name="value"/> of a running sample index, and reports <paramref name="rejects"/> frames rejected a packet.</summary>
    private sealed class Writing(Func<int, short> value, int rejects = 0) : IVoiceStreamDecoder
    {
        private int _index;

        public int Decode(ReadOnlySpan<byte> body, Span<short> into)
        {
            for (int i = 0; i < into.Length; i++)
            {
                into[i] = value(_index++);
            }

            return rejects;
        }

        public void Dispose()
        {
            // Nothing native to release.
        }
    }

    private sealed class Recording : IAudioSink
    {
        public sealed record Play(SoundSample Sample, float Left, float Right, float Gain, float Pitch, int Entity, int Channel);

        public List<Play> Played { get; } = [];

        public List<(int Entity, int Channel)> Silenced { get; } = [];

        /// <summary>Each feed, by the handle it named.</summary>
        public List<(int Voice, ReadOnlyMemory<short> Samples)> Fed { get; } = [];

        /// <summary>Whether a fed voice still plays; false, as a stolen one.</summary>
        public bool Keeps { get; set; } = true;

        public float MasterGain { get; set; } = 1f;

        /// <summary>A refusal every start gets, as a device with no channel to give; null to start what is startable.</summary>
        public StartRefusal? Refuses { get; set; }

        public StartRefusal Refusal { get; private set; }

        bool IAudioSink.HandsOutVoices => true;

        int IAudioSink.Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel)
        {
            if (Refuses is { } why)
            {
                Refusal = why;
                return 0;
            }

            // What the device refuses before weighing a channel, this refuses too: a voice start is a stream.
            if (!AudioOutput.Startable(sample, stream: true))
            {
                Refusal = StartRefusal.Unplayable;
                return 0;
            }

            Played.Add(new Play(sample, leftPan, rightPan, gain, pitch, entity, channel));
            return 7;
        }

        /// <summary>Where each start said it was heard from, for the channel steal (B730).</summary>
        public List<SoundPlace> Places { get; } = [];

        int IAudioSink.PlayAt(
            SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel, SoundPlace place)
        {
            Places.Add(place);
            return ((IAudioSink)this).Play(sample, leftPan, rightPan, gain, pitch, entity, channel);
        }

        bool IAudioSink.Feed(int voice, ReadOnlyMemory<short> samples)
        {
            if (!Keeps)
            {
                return false;
            }

            Fed.Add((voice, samples.ToArray()));
            return true;
        }

        public bool SetGain(int entity, int channel, float gain) => false;

        public bool SetVoiceGain(int voice, float gain) => true;

        public bool SetVoicePitch(int voice, float pitch) => false;

        public bool SetPitch(int entity, int channel, float pitch) => false;

        public List<(int Assigned, float FrameTime, bool Enabled)> Idles { get; } = [];

        public void VoiceIdle(VoiceOverdriving overdriving, int assigned, float frameTime, bool enabled = true) =>
            Idles.Add((assigned, frameTime, enabled));

        public void SilenceAll() => Silenced.Add((-1, -1));

        public int Reclaim() => 0;

        public void Silence(int entity, int channel) => Silenced.Add((entity, channel));

        public int Silence(int entity, int channel, SoundSample sample)
        {
            Silenced.Add((entity, channel));
            return 0;
        }
    }
}
