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
/// **The order is `_Host_RunFrame_Client`'s** (finding 118, "Group C, voice: step 3, the ring"): the mixer's read since
/// the last pass (`Voice_GetOutputData`, <c>0x180057dc0</c>), then each packet heard (`ProcessVoiceData`,
/// <c>0x1801fa0d0</c>) decoded into its ring, then `Voice_Idle` (<c>0x180058090</c>) on the host frame time, demo time.
///
/// **The clock is exact here:** the fixture's init is `vaudio_celt` carrying 8000, so the x64 engine's ring is at 8 kHz
/// (`Voice_Init` sets `DAT_1804611bc` to the init's rate) and its pad is `voice_buffer_ms`'s 0.1 s. Ticks of 1/64 s are
/// 125 samples, and the pad crosses zero on the seventh countdown, so a channel assigned at tick 10 starts at 16 and its
/// first read, <c>snd_mixahead</c> ahead, is 801 samples (<see cref="FirstRead"/>). A CELT frame decodes to 512 and the engine's write keeps 511
/// (<c>p &lt; n - 1</c>). Not `vaudio_speex`, which follows the 2011 client's ring and pad (D288).
/// </remarks>
public sealed class VoicePresenterConformanceTests
{
    private const int View = 1;
    private const int Speaker = 3;
    private const float Tick = 1f / 64f;
    private const int PerTick = 125;
    /// <summary>
    /// The first paint's 4410 output samples at the step 8000 / 44100 read <c>floor(4409 × step) + 1 - (-1)</c> = 801
    /// (`CAudioMixerWave::MixDataToDevice_`, `0x18004ddd0`): the mixer reads one sample ahead of its position.
    /// </summary>
    private const int FirstRead = 801;

    /// <summary>What a packet of <see cref="ThreeFrames"/> decodes to.</summary>
    private const int Decoded = 3 * 512;

    /// <summary>What the engine's write keeps of it: <c>n - 1</c>.</summary>
    private const int Written = Decoded - 1;

    /// <summary>Three bare CELT frames: 1536 samples decoded, 1535 written to the 8 kHz ring.</summary>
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
        (played.Entity, played.Channel, played.Gain, played.Pitch, played.Sample.IsVoiceSource).ShouldBe((View, 8, 1f, 1f, true));
        played.Left.ShouldBe(played.Right, "a non-proximity voice is sourced at the view entity");
    }

    /// <summary>
    /// The pad: assigned on tick 10's frame, whose `Voice_Idle` counts it down first, the sound starts on the seventh
    /// countdown, tick 16, and its first read is <c>snd_mixahead</c>'s 0.1 s, 801 samples (<see cref="FirstRead"/>).
    /// </summary>
    [Test]
    public void Update_APacketHeard_StartsItsSoundSixTicksLateWithTheMixaheadsRead()
    {
        Recording sink = new();

        int started = RunUntil(Presenter(), sink, Speech(proximity: false), 9, 30, () => sink.Played.Count > 0);

        (started, sink.Played[0].Sample.FrameCount).ShouldBe((16, FirstRead));
    }

    /// <summary>
    /// A `vaudio_speex` voice plays as the 2011 client played it (D288): its pad a fixed 0.2 s (`FUN_101aa3f0`), which at
    /// 1/64 s crosses zero on the 13th countdown, so assigned at 10 it starts at 22; and its sound at 11025 Hz (`0x10387e30`),
    /// the one 28-byte frame's 160 samples written as 159, inside the first paint of 0.1 s, chunks asking 256, 255, 255,
    /// 255 and 83 at the step 0.25, 1104 in all, the first padded by `Voice_GetOutputData` with a copy of those 159's
    /// last 97 and the rest silence.
    /// </summary>
    [Test]
    public void Update_ASpeexPacketHeard_StartsAfterTheOldClientsPadAt11025()
    {
        Recording sink = new();
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_speex", 4, null));
        heard.Add(new SceneVoice(10, Speaker - 1, false, new byte[28], Init: 0));

        int started = RunUntil(Presenter(), sink, heard, 9, 40, () => sink.Played.Count > 0);

        Recording.Play played = sink.Played.ShouldHaveSingleItem();

        // On channel 0's `index + 7`, as the 2011 `VoiceSE_StartChannel` (`FUN_101adc50`) starts it.
        (started, played.Sample.SampleRate, played.Sample.FrameCount, played.Channel).ShouldBe((22, 11025, 1104, 7));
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

    /// <summary>No default interval stands in for the demo's: a pass before one is set is refused, not padded at a guess.</summary>
    [Test]
    public void Update_BeforeAnIntervalIsSet_Throws()
    {
        VoicePresenter presenter = new() { Decoders = _ => new Writing(_ => 1000) };

        Should.Throw<InvalidOperationException>(() =>
            presenter.Update(new Recording(), 9, jumped: false, Origin, Ears, 0d, View, Nowhere, heard: Speech(proximity: false)));
    }

    /// <summary>Each pass after the start hands the sound what the mixer read since the last: a tick's 125 samples.</summary>
    [Test]
    public void Update_EachPassAfterTheStart_FeedsTheMixersAdvance()
    {
        Recording sink = new();

        Run(Presenter(), sink, Speech(proximity: false), 9, 19);

        sink.Fed.Select(fed => (fed.Voice, fed.Samples.Length)).ShouldBe([(7, PerTick), (7, PerTick), (7, PerTick)]);
    }

    /// <summary>
    /// A pass paints the output samples the clock crossed, and the mixer reads the source to <c>floor((M - 1) × step) + 2</c>
    /// after <c>M</c> painted (`0x18004ddd0`), so no pass drifts: passes of 3/256 s are 93.75 samples at 8 kHz, and from the
    /// first paint's 801 the reads end at 895, 989, 1082, 1176, 1270, 1364, 1458 and 1551, 750 in all.
    /// </summary>
    [Test]
    public void Update_PassesOfAFractionalSampleCount_ReadTheSamplesTheClockCrossed()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        Run(presenter, sink, heard, 9, 16);

        Run(presenter, sink, heard, 17, 24, from: (7 * Tick) + (3d / 256d), perTick: 3d / 256d);

        sink.Fed.Select(fed => fed.Samples.Length).ShouldBe([94, 94, 93, 94, 94, 94, 94, 93]);
    }

    /// <summary>
    /// What plays is the ring read in order: the decoded samples through the channel's `CAutoGain` and the engine's write,
    /// the first read and every feed after it end to end. The control is the gain run alone over the same decoded samples,
    /// then the write's blend from the carry 0.999, <c>(int)(0.999 × (s[k+1] - s[k]) + s[k])</c>; the 1301 read are all
    /// the first packet's.
    /// </summary>
    [Test]
    public void Update_WhatPlays_IsTheRingReadInOrder()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter(index => (short)(index % 1000));

        Run(presenter, sink, Speech(proximity: false), 9, 20);

        short[] gained = [.. Enumerable.Range(0, 2 * Decoded).Select(index => (short)(index % 1000))];
        new VoiceAutoGain(presenter.Scale).Process(gained);
        short[] written = [.. Enumerable.Range(0, Written).Select(k => (short)(int)((0.999 * (gained[k + 1] - gained[k])) + gained[k]))];
        short[] played = [.. sink.Played.Single().Sample.Pcm16.ToArray(), .. sink.Fed.SelectMany(fed => fed.Samples.ToArray())];

        played.ShouldBe(written[..(FirstRead + (4 * PerTick))]);
    }

    /// <summary>
    /// A ring the mixer reads empty starves its channel, and the next `Voice_Idle` frees it, which ends its sound: one frame
    /// of 511 samples is read whole by the start at 16, so tick 17 silences it and nobody speaks.
    /// </summary>
    [Test]
    public void Update_AChannelReadEmpty_IsFreedAndItsSoundSilenced()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, OneFrame, Init: 0));

        int silenced = RunUntil(presenter, sink, heard, 9, 30, () => sink.Silenced.Count > 0);

        (silenced, sink.Silenced.Single(), presenter.Speaking.Count, presenter.Channels.InUse).ShouldBe((17, (View, 8), 0, 0));
    }

    /// <summary>
    /// Paused at 16, nothing arrives and the mixer reads on: 3,070 samples arrived, 800 by the start, and frames of 1/16 s
    /// read 500 each, so the fifth frame empties the ring and its `Voice_Idle` frees the channel; the fourth does not.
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

        frames.ShouldBe(5);
    }

    /// <summary>
    /// One long hitch paints no more than <c>snd_mixahead</c>, 0.1 s, so the ring is not drained at once: 4410 more output
    /// samples read to <c>floor(8819 × step) + 2</c> = 1601, 800 past the first paint's 801.
    /// </summary>
    [Test]
    public void Update_OneLongHitch_ReadsAtMostTheMixahead()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        HudHeard heard = Speech(proximity: false);
        Run(presenter, sink, heard, 9, 16);

        presenter.Update(sink, 17, jumped: false, Origin, Ears, (7 * Tick) + 5d, View, Nowhere, heard: heard);

        (sink.Fed.Single().Samples.Length, sink.Silenced.Count).ShouldBe((800, 0));
    }

    /// <summary>
    /// The mixer reads in real time and packets arrive in demo time: 511 samples a tick against 125 read never runs dry at
    /// full speed, and at 6.4 times slower the read is the mixahead's 800 a tick, so the 2,777 left after the start are gone
    /// by about the tenth pass, and from then it runs dry every tick and plays silence for the rest
    /// (`Voice_GetOutputData`) — a stutter. The next packet clears the starve before `Voice_Idle` (`Voice_AddIncomingData`),
    /// so the channel is kept, as the engine's is.
    /// </summary>
    [TestCase(1d, false)]
    [TestCase(6.4d, true)]
    public void Update_PlayingBelowFullSpeed_UnderrunsIntoSilence(double slowdown, bool underruns)
    {
        Recording sink = new();
        HudHeard heard = Heard([.. Enumerable.Range(10, 61).Select(tick => new SceneVoice(tick, Speaker - 1, false, OneFrame, Init: 0))]);

        Run(Presenter(), sink, heard, 9, 40, perTick: slowdown * Tick);

        sink.Fed.Exists(fed => fed.Samples.Span.Contains((short)0)).ShouldBe(underruns);
        (sink.Silenced.Count, sink.Fed.Count).ShouldBe((0, 24), "the channel is kept either way");
    }

    /// <summary>
    /// **A jump lands on what the playthrough's device holds, sample for sample** (D270: the oracle is the playthrough). The
    /// device has played what the mixer read since the start, so it still holds everything it was handed after that; the
    /// jumped sound starts with exactly those samples, and the ring and the next read are the playthrough's. A counting
    /// decoder makes every sample distinct, and `voice_fadeouttime` is the engine's 0.1 s. The ticks: mid-speech (20);
    /// within the fade and the mixahead of the spurt's end, where the ring of 3,070 empties at about 34 (33); a stream
    /// that overflows its ring, thirty packets of 1,535 against 125 read a tick (40).
    /// </summary>
    [TestCase(20, false)]
    [TestCase(33, false)]
    [TestCase(40, true)]
    public void Update_AJump_StartsWithWhatThePlaythroughsDeviceHolds(int tick, bool overflowing)
    {
        HudHeard heard = overflowing
            ? Heard([.. Enumerable.Range(10, 30).Select(at => new SceneVoice(at, Speaker - 1, false, ThreeFrames, Init: 0))])
            : Speech(proximity: false);
        Func<int, short> counting = index => (short)((index % 30000) + 1);
        Recording playthrough = new();
        VoicePresenter playing = Presenter(counting);
        Run(playing, playthrough, heard, 9, tick);
        Recording sink = new();
        VoicePresenter jumped = Presenter(counting);

        jumped.Update(sink, tick, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);
        playing.Update(playthrough, tick + 1, jumped: false, Origin, Ears, (tick + 1 - 9) * Tick, View, Nowhere, heard: heard);
        jumped.Update(sink, tick + 1, jumped: false, Origin, Ears, Tick, View, Nowhere, heard: heard);

        short[] held = Unplayed(playthrough, before: 1);
        held.Length.ShouldBeGreaterThan(0, "the control: the playthrough's device holds speech at the tick");
        sink.Played.ShouldHaveSingleItem().Sample.Pcm16.ToArray().ShouldBe(held);
        sink.Fed.Single().Samples.ToArray().ShouldBe(playthrough.Fed[^1].Samples.ToArray());
        jumped.Channels.Buffered(0).ShouldBe(playing.Channels.Buffered(0));
    }

    /// <summary>
    /// What a recording's single voice was handed after what its device has played: the start and every feed but the last
    /// <paramref name="before"/>, less the feeds' own count, which the device plays as the mixer reads them.
    /// </summary>
    private static short[] Unplayed(Recording sink, int before)
    {
        List<ReadOnlyMemory<short>> feeds = [.. sink.Fed.Take(sink.Fed.Count - before).Select(fed => fed.Samples)];
        short[] handed = [.. sink.Played.Single().Sample.Pcm16.ToArray(), .. feeds.SelectMany(fed => fed.ToArray())];
        return handed[feeds.Sum(fed => fed.Length)..];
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
    /// missed is played in, so the channel matches the playthrough's (4,605 arrived, 1,301 read by 20).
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

        (missed, presenter.Channels.Buffered(0)).ShouldBe((2 * Written, (3 * Written) - (FirstRead + (4 * PerTick))));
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
    /// edge: the 128th written is <c>(int)(0.999 × (0 - 1000) + 1000) = 1</c>.
    /// </summary>
    [Test]
    public void Update_AtVoiceScaleZero_SilencesFromTheSecondBlock()
    {
        Recording sink = new();
        VoicePresenter presenter = Presenter();
        presenter.Scale = 0f;

        Run(presenter, sink, Speech(proximity: false), 9, 16);

        short[] first = sink.Played.Single().Sample.Pcm16.ToArray();
        (first[0], first[126], first[127]).ShouldBe(((short)1000, (short)1000, (short)1));
        first[128..].ShouldAllBe(sample => sample == 0);
    }

    /// <summary>
    /// The overdrive counts the channels in use (B549): from the assigning packet, through the pad, to the free, on the
    /// host frame time.
    /// </summary>
    [Test]
    public void Update_AChannelFromArrivalToItsFree_IsCountedInUseOnDemoTime()
    {
        Recording sink = new();
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, OneFrame, Init: 0));

        Run(Presenter(), sink, heard, 9, 18);

        sink.Idles.Select(idle => idle.Assigned).ShouldBe([0, 1, 1, 1, 1, 1, 1, 1, 0, 0]);
        sink.Idles[1].FrameTime.ShouldBe(Tick);
    }

    /// <summary>`IsPlayerSpeaking` follows `VoiceStatus`: from the start, not the pad, to the free (B549).</summary>
    [Test]
    public void Update_ASpeaker_SpeaksFromTheStartToTheFree()
    {
        VoicePresenter presenter = Presenter();
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, OneFrame, Init: 0));
        List<bool> speaking = [];

        for (int tick = 9; tick <= 18; tick++)
        {
            presenter.Update(new Recording(), tick, jumped: false, Origin, Ears, (tick - 9) * Tick, View, Nowhere, heard: heard);
            speaking.Add(presenter.Speaking.Contains(Speaker));
        }

        speaking.ShouldBe([false, false, false, false, false, false, false, true, false, false]);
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
        VoicePresenter presenter = Presenter();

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
    /// **A landing replays the mixer on the playthrough's clock** (D270): at 22050 Hz a tick of 0.015 s is 330.75 samples,
    /// so a replay reading a whole 330 a frame would leave the ring 18 fuller after 24 frames. The playthrough is the oracle;
    /// the two mixer clocks start on different samples, so they may differ by the one sample a floor can move.
    /// </summary>
    [Test]
    public void Update_AJumpAt22050Hz_LandsThePlaythroughsRing()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, null));
        heard.Add(new SceneVoice(10, Speaker - 1, false, new byte[64 * 20], Init: 0));
        heard.Add(new SceneVoice(11, Speaker - 1, false, new byte[64 * 20], Init: 0));
        VoicePresenter playing = Presenter(interval: 0.015f);
        Run(playing, new Recording(), heard, 9, 40, perTick: 0.015d);
        VoicePresenter jumped = Presenter(interval: 0.015f);

        jumped.Update(new Recording(), 40, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);

        Math.Abs(jumped.Channels.Buffered(0) - playing.Channels.Buffered(0)).ShouldBeLessThanOrEqualTo(1);
    }

    /// <summary>
    /// A landing takes the start's <c>snd_mixahead</c> read on the start's frame, as the playthrough does: one frame of 511
    /// samples is read whole at 16 and freed at 17, so a jump to 17 lands with nobody speaking, as playing to 17 does.
    /// </summary>
    [Test]
    public void Update_AJumpPastAShortSpurtsStart_LandsItFreed()
    {
        HudHeard heard = Heard(new SceneVoice(10, Speaker - 1, false, OneFrame, Init: 0));
        VoicePresenter playing = Presenter();
        Run(playing, new Recording(), heard, 9, 17);
        VoicePresenter jumped = Presenter();

        jumped.Update(new Recording(), 17, jumped: true, Origin, Ears, 0d, View, Nowhere, heard: heard);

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
    /// starts and speaks. `Voice_Idle` (`0x180058090`) starts the sound whatever the ring holds, so it starts on nothing:
    /// the first paint's 0.1 s at the step 1, <c>4409 + 2</c> = 4411 samples, all silence (`Voice_GetOutputData` pads what it does not hold). That
    /// read of the empty ring starves it, and the `Voice_Idle` after frees it, at 17.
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
        (presenter.Channels.Assignments, started, played.Sample.FrameCount, played.Sample.SampleRate, freed, presenter.Speaking.Count, played.Channel).ShouldBe(
            (1, 16, 4411, 44100, 17, 0, 8), "the control: today's client starts channel 0 on index + 8");
        played.Sample.Pcm16.ToArray().ShouldAllBe(sample => sample == 0);
    }

    /// <summary>
    /// A CELT init carrying a rate of 0 sets the ring's rate to 0, so one sample is written. `S_StartDynamicSound`
    /// (`0x18002dd10`) still gives the sound a channel, the rate being only a warning, and its mixer makes its first paint
    /// (`0x18004ddd0`): a step of 0, asking `Voice_GetOutputData` for 2 samples. That read empties the ring at the start,
    /// 16, and the `Voice_Idle` after it frees the channel, at 17, which silences the sound. Without the read the ring
    /// would keep its sample and the channel would never be freed.
    /// </summary>
    [Test]
    public void Update_AChannelAtARingRateOfZero_IsFreedAfterItsStart()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, 0));
        heard.Add(new SceneVoice(10, 4, false, new byte[64], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = Presenter();

        int started = RunUntil(presenter, sink, heard, 9, 30, () => presenter.Speaking.Contains(5));
        int freed = RunUntil(presenter, sink, heard, started + 1, 30, () => presenter.Channels.InUse == 0, from: (started + 1 - 9) * Tick);

        Recording.Play played = sink.Played.ShouldHaveSingleItem("the device holds a rate-0 voice, as the engine's channel");
        // The 2 asked for find the ring's one sample, and its copy pads the second (`0x180057dc0`).
        (started, freed, played.Sample.SampleRate, played.Sample.FrameCount, sink.Silenced.Count).ShouldBe((16, 17, 0, 2, 1));
    }

    /// <summary>
    /// At a ring rate of 0 every paint after the first asks for nothing (`LoadMixBuffer`, `0x18004d900`, calls the source
    /// unguarded), and `Voice_GetOutputData` (`0x180057dc0`) starves the empty ring each time. Packets at 17 and 18, after
    /// the start at 16, each clear the starve and write nothing (the carry is a NaN), so the channel lives to the first
    /// frame with no packet, 19. Without the re-starve it is never freed.
    /// </summary>
    [Test]
    public void Update_PacketsAfterTheStartAtARingRateOfZero_AreFreedTheFrameAfterTheLast()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, 0));
        heard.Add(new SceneVoice(10, 4, false, new byte[64], Init: 0));
        heard.Add(new SceneVoice(17, 4, false, new byte[64], Init: 0));
        heard.Add(new SceneVoice(18, 4, false, new byte[64], Init: 0));
        Recording sink = new();
        VoicePresenter presenter = Presenter();

        int started = RunUntil(presenter, sink, heard, 9, 30, () => presenter.Speaking.Contains(5));
        int freed = RunUntil(presenter, sink, heard, started + 1, 30, () => presenter.Channels.InUse == 0, from: (started + 1 - 9) * Tick);

        (started, freed, presenter.Channels.Assignments).ShouldBe((16, 19, 1));
    }

    /// <summary>
    /// `S_StartDynamicSound` (`0x18002dd10`) picks the channel before it makes a mixer, and with none returns with neither.
    /// So a start refused for want of a channel is never painted or starved, and is held until a `Voice_Deinit`, at any
    /// rate: the start's own first read, which would starve a ring this short, is given back. With a channel, a rate-0
    /// start is painted and freed at 17 (<see cref="Update_AChannelAtARingRateOfZero_IsFreedAfterItsStart"/>, the control).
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
    /// The seek HUD's speakers are the playthrough's at every tick (D270, B928: one state machine): the plan is this
    /// presenter's own passes over every packet, passing over idle ticks, and a playthrough at 1x from tick 0 leaves the
    /// same <see cref="VoicePresenter.Speaking"/> on each pass. The fixture: six speakers at once (the sixth finds no
    /// channel), one speaking again after its channel ran dry, a second init ending everyone, and speech after it.
    /// </summary>
    [Test]
    public void LaySpeakers_SixSpeakersAndASecondInit_IsThePlaythroughsSpeakingAtEveryTick()
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, 8000));
        foreach (int client in Enumerable.Range(0, 6))
        {
            heard.Add(new SceneVoice(10, client, false, ThreeFrames, Init: 0));
        }

        heard.Add(new SceneVoice(60, 1, false, OneFrame, Init: 0));
        heard.Add(new SceneVoice(61, 1, false, OneFrame, Init: 0));
        heard.Add(new SceneVoice(100, 5, false, ThreeFrames, Init: 0));
        heard.Add(new SceneVoiceInit(110, "vaudio_celt", 4, 8000));
        heard.Add(new SceneVoice(140, 2, false, ThreeFrames, Init: 1));
        VoicePresenter presenter = Presenter();
        presenter.Plan = VoicePresenter.LaySpeakers(heard.VoiceInits, heard.Voice, Tick, decoders: _ => new Writing(_ => 1000)).Speech;
        Recording sink = new();
        List<string> played = [];
        List<string> planned = [];

        for (int tick = 0; tick <= 260; tick++)
        {
            presenter.Update(sink, tick, jumped: false, Origin, Ears, tick * (double)Tick, View, Nowhere, heard: heard);
            played.Add(tick + ": " + string.Join(",", presenter.Speaking.Order()));
            planned.Add(tick + ": " + string.Join(",", presenter.SpeakingAt(tick).Order()));
        }

        planned.ShouldBe(played);
        played.ShouldContain("16: 1,2,3,4,5", "the control: five speak at once and the sixth finds no channel");
        presenter.Plan.Count.ShouldBeGreaterThanOrEqualTo(8, "the control: every speaker's spans, the second init's included");
    }

    /// <summary>Two three-frame packets from <see cref="Speaker"/> at ticks 10 and 11, after the fixture's init at tick 0.</summary>
    private static HudHeard Speech(bool proximity) =>
        Heard(
            new SceneVoice(10, Speaker - 1, proximity, ThreeFrames, Init: 0),
            new SceneVoice(11, Speaker - 1, proximity, ThreeFrames, Init: 0));

    /// <summary>A host that heard the given packets, after a `vaudio_celt` init carrying 8000 at tick 0.</summary>
    private static HudHeard Heard(params SceneVoice[] voice)
    {
        HudHeard heard = new();
        heard.Add(new SceneVoiceInit(0, "vaudio_celt", 4, 8000));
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
    private static VoicePresenter Presenter(Func<int, short>? value = null, float interval = Tick, int rejects = 0) =>
        new() { Decoders = _ => new Writing(value ?? (_ => 1000), rejects), Interval = interval, Scale = 1f };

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
