using System;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The engine's five voice channels with their rings and decoders, as packets arrive, frames pass and the mixer reads.</summary>
/// <remarks>
/// Read from TF2's x64 engine.dll (finding 118, "Group C, voice"): `CClientState::ProcessVoiceData` (`0x1801fa0d0`) runs
/// `Voice_GetChannel` (`0x180057a60`), then `Voice_AssignChannel` (`0x180057350`) when the speaker holds none — a fresh
/// ring, pad, `CAutoGain::Reset` and decoder `ResetState` — then `Voice_AddIncomingData` (`0x180056eb0`), which clears the
/// starved flag, decodes, gains (`CAutoGain::ProcessSamples`, `0x180058fe0`) and writes the ring (`FUN_180016fd0`, the
/// oldest unread samples lost on overflow). The mixer pulls through `Voice_GetOutputData` (`0x180057dc0`): the fade over
/// the last `voice_fadeouttime`, the starved flag on an empty ring, no pointer moved by an empty read. Once a frame,
/// `Voice_Idle` (`0x180058090`) counts each pad down and starts the sound as it crosses zero, or frees a starved channel
/// (`0x1800578c0`). `ProcessVoiceInit` (`0x1801fa2b0`) deinits for an empty codec; `Voice_Init` (`0x180058700`) refuses an
/// unknown codec before it deinits.
/// </remarks>
public sealed class VoiceChannelsConformanceTests
{
    private const int Samples = 160;

    /// <summary>What the engine's write keeps of one Speex packet: <c>n - 1</c> (`FUN_101aa250`, bound <c>p &lt; n - 1</c>).</summary>
    private const int Written = Samples - 1;

    /// <summary>The 2011 client's ring rate, which a `vaudio_speex` channel plays at (D288).</summary>
    private const int Rate = 11025;

    /// <summary>Two raw Speex frames' worth is 56 bytes; one is 28, 160 samples at 8 kHz nominal.</summary>
    private static readonly byte[] OneFrame = new byte[28];

    /// <summary>`Voice_AssignChannel` finds no free record: the sixth speaker's packet is dropped, never decoded.</summary>
    [Test]
    public void Add_ASixthSpeaker_IsDropped()
    {
        Fake fake = new();
        VoiceChannels channels = Speex(fake);

        int[] assigned = [.. Enumerable.Range(1, 6).Select(entity => Add(channels, entity).Channel)];

        assigned.ShouldBe([0, 1, 2, 3, 4, -1]);
        (channels.InUse, fake.Made).ShouldBe((5, 5), "the sixth is never decoded");
    }

    /// <summary>With no init's decoders in force, `ProcessVoiceData` drops every packet before any channel is assigned.</summary>
    [Test]
    public void Add_BeforeAnyInit_AssignsNothing()
    {
        VoiceChannels channels = new(new Fake().Make);

        Add(channels, 3).ShouldBe((-1, false));
        channels.InUse.ShouldBe(0);
    }

    /// <summary>
    /// A Speex packet is decoded as it arrives, by its channel's decoder, gained, and written as the 2011 engine writes it
    /// (`Voice_AddIncomingData`, `0x101ac100`): at a step of 1 from the carry 0.999 (`FUN_101aa3f0`), <c>n - 1</c> samples,
    /// each <c>(int)(0.999 × (s[k+1] - s[k]) + s[k])</c>. Samples <c>3k</c>: <c>(int)(3k + 2.997) = 3k + 2</c>. The first 128
    /// pass `CAutoGain` unchanged (its reset gain is 1.0 with no ramp), and a fade of nought (N = 2) touches only the last
    /// two buffered, which this read does not reach.
    /// </summary>
    [Test]
    public void Read_AStartedSpeexChannel_ReturnsTheOldEnginesWriteOfThePacket()
    {
        Fake fake = new() { Value = index => (short)(index * 3) };
        VoiceChannels channels = Started(fake);
        short[] read = new short[100];

        int count = channels.Read(0, read, fadeSeconds: 0f);

        (count, read[0], read[1], read[99], fake.Kind).ShouldBe((100, (short)2, (short)5, (short)299, VoiceKind.Speex));
        (channels.Buffered(0), channels.RateOf(0)).ShouldBe((Written - 100, Rate));
    }

    /// <summary>
    /// The fade: each sample read while the ring holds <c>N = max(2, rate × voice_fadeouttime)</c> or fewer is scaled by
    /// <c>1 - k / (N - 1)</c>, <c>k</c> how many short of <c>N</c> it holds. 159 samples of 1000 at 11025 Hz, N =
    /// <c>(int)(0.1 × 11025)</c> = 1102, counted at 11025 as the 2011 `Voice_Idle` counts it (`0x101ac390`): the first is
    /// read at k = 943, <c>(int)((1 - 943 / 1101) × 1000) = 143</c>, and the last at k = 1101, silence.
    /// </summary>
    [Test]
    public void Read_TheLastBufferedSamples_FadeToSilence()
    {
        VoiceChannels channels = Started(new Fake { Value = _ => 1000 });
        short[] read = new short[Written];

        channels.Read(0, read, fadeSeconds: 0.1f);

        (read[0], read[Written - 1]).ShouldBe(((short)143, (short)0));
    }

    /// <summary>
    /// Where a read crosses into the fade: 159 samples of 1000 at 11025 Hz with a fade of 0.01134 s, N = 125. The sample
    /// read at 126 held is whole, the one at 125 (k = 0) is scaled by one, and the next (k = 1) is
    /// <c>(int)((1 - 1 / 124) × 1000) = 991</c>.
    /// </summary>
    [Test]
    public void Read_AcrossTheFadesFirstSample_ScalesFromTheOneAfterIt()
    {
        VoiceChannels channels = Started(new Fake { Value = _ => 1000 });
        short[] read = new short[Written];

        channels.Read(0, read, fadeSeconds: 0.01134f);

        (read[33], read[34], read[35]).ShouldBe(((short)1000, (short)1000, (short)991));
    }

    /// <summary>
    /// A short read is padded as `Voice_GetOutputData` pads it (x64 `0x180057dc0`, 2011 `FUN_101aa470`): its samples, faded,
    /// then a copy of its own last <c>min(read, short)</c> = 100, faded as they were, then 55 of silence; all 255 asked are
    /// returned. A fade of nought (N = 2) scales only the last sample read, at k = 1, to 0, and the copy carries that 0.
    /// </summary>
    [Test]
    public void Read_PastWhatTheRingHolds_PadsWithACopyOfItsLastThenSilence()
    {
        Fake fake = new() { Value = index => (short)(index * 3) };
        VoiceChannels channels = Started(fake);
        channels.Read(0, new short[Written - 100], fadeSeconds: 0f);
        short[] read = new short[255];

        int count = channels.Read(0, read, fadeSeconds: 0f);

        // The control: the channel's gain run alone over the packet, then the engine's write of it, then the fade.
        short[] gained = [.. Enumerable.Range(0, Samples).Select(fake.Value)];
        new VoiceAutoGain(1f).Process(gained);
        short[] held = Blend(gained)[(Written - 100)..];
        held[^1] = 0;

        (count, channels.Buffered(0)).ShouldBe((255, 0));
        read[..100].ShouldBe(held);
        read[100..200].ShouldBe(held);
        read[200..].ShouldAllBe(sample => sample == 0);
        held[98].ShouldNotBe((short)0, "the control: the copied samples are not silence");
    }

    /// <summary>
    /// The source's buffer is 0x1000 bytes, halved to 2048, and that count caps the BYTES `Voice_GetOutputData` reads
    /// (`0x18005a4a0`, 2011 `0x101ad9a0`): a read of 1500 from a ring of 8 × 159 = 1272 takes 1024 samples, and returns
    /// all 1500 asked, its last 476 a copy of what it took.
    /// </summary>
    [Test]
    public void Read_MoreThan1024FromAFullerRing_Takes1024AndReturnsWhatWasAsked()
    {
        VoiceChannels channels = Started(new Fake { Value = index => (short)(index + 1) });
        for (int i = 0; i < 7; i++)
        {
            Add(channels, 3);
        }

        int held = channels.Buffered(0);
        short[] read = new short[1500];
        int count = channels.Read(0, read, fadeSeconds: 0f);

        (held, count, held - channels.Buffered(0)).ShouldBe((8 * Written, 1500, 1024));
        read[1024..].ShouldBe(read[(1024 - 476)..1024], "the 476 short are a copy of the last 476 taken");
        read[(1024 - 476)..1024].ShouldAllBe(sample => sample != 0, "the control: the copied samples are not silence");
    }

    /// <summary>
    /// `Voice_GetOutputData` returns at most the 2048 its buffer holds (`0x18005a4a0`): a read of 3000 from a ring of 1272
    /// takes 1024, copies 1024, and returns 2048, the rest of what was asked left silent.
    /// </summary>
    [Test]
    public void Read_MoreThan2048_Returns2048()
    {
        VoiceChannels channels = Started(new Fake { Value = index => (short)(index + 1) });
        for (int i = 0; i < 7; i++)
        {
            Add(channels, 3);
        }

        short[] read = new short[3000];
        int count = channels.Read(0, read, fadeSeconds: 0f);

        count.ShouldBe(VoiceChannels.MostReadSamples);
        read[1024..2048].ShouldBe(read[..1024]);
        read[2048..].ShouldAllBe(sample => sample == 0);
    }

    /// <summary>
    /// A pass at the Speex ring's own rate, 11025, asks for 128 of a 512-sample paint, at a step of 1
    /// (`CAudioMixerWave::MixDataToDevice_`, `0x18004ddd0`): <c>floor(0 + 127) + 1 - (-1)</c> = 129 at the first read, and
    /// 128 after. A started ring of 159 fills the first whole; the second finds 30, padded by a copy of those 30, then
    /// silence (finding 118, "the mixer's bottom layer").
    /// </summary>
    [Test]
    public void Paint_TwoPaintsAtTheSpeexPass_Ask129Then128()
    {
        VoiceChannels channels = Started(new Fake { Value = index => (short)(index + 1) });
        VoiceMixer mixer = new();
        short[] into = [];

        int first = mixer.Paint(channels, 0, SoundPaint.PassSamples(VoiceChannels.SpeexRate, SoundPaint.BufferSamples), 0f, ref into);
        int second = mixer.Paint(channels, 0, SoundPaint.PassSamples(VoiceChannels.SpeexRate, SoundPaint.BufferSamples), 0f, ref into);

        (first, second).ShouldBe((129, 128));
        into[30..60].ShouldBe(into[..30]);
        into[60..128].ShouldAllBe(sample => sample == 0);
        into[..29].ShouldAllBe(sample => sample != 0, "the control: the copied samples are not silence");
    }

    /// <summary>
    /// A read that empties the ring starves the channel for `Voice_Idle` to free, its short part padded with a copy of its
    /// last samples (min(159, 11) = 11); a read of an empty ring copies nothing and is silence, and moves no pointer, so a
    /// packet after it is read from its first sample. Both return what was asked.
    /// </summary>
    [Test]
    public void Read_AnEmptyRing_StarvesAndMovesNothing()
    {
        Fake fake = new() { Value = index => (short)(index + 1) };
        VoiceChannels channels = Started(fake);
        short[] read = new short[Samples + 10];

        int whole = channels.Read(0, read, fadeSeconds: 0f);
        int empty = channels.Read(0, read.AsSpan(0, 5), fadeSeconds: 0f);
        Add(channels, 3);
        short[] after = new short[1];
        channels.Read(0, after, fadeSeconds: 0f);

        // The control: the channel's gain run alone over both packets' samples, then the engine's write of the second.
        short[] gained = [.. Enumerable.Range(0, 2 * Samples).Select(fake.Value)];
        new VoiceAutoGain(1f).Process(gained);

        (whole, empty).ShouldBe((Samples + 10, 5), "both return what was asked");
        read[Written..(Samples + 10)].ShouldBe(read[(Written - 11)..Written], "the 11 short are a copy of the last 11");
        read[Samples + 9].ShouldBe((short)0, "the last copied is the fade's last, 0");
        read[..5].ShouldAllBe(sample => sample == 0, "the empty read is silence");
        after[0].ShouldBe(Blend(gained[Samples..])[0], "the second packet's first sample written");
        channels.Idle(0f).ShouldBeEmpty("the packet cleared the starve");
    }

    /// <summary>
    /// A packet that frames no samples on a started channel writes nothing and moves nothing: the ring keeps what it holds
    /// at the rate it holds it.
    /// </summary>
    [Test]
    public void Add_APacketOfNoSamplesOnAStartedChannel_KeepsTheRing()
    {
        VoiceChannels channels = Started(new Fake { Value = index => (short)(index + 1) });

        channels.Add(3, proximity: false, ReadOnlyMemory<byte>.Empty, scale: 1f).ShouldBe((0, false));
        short[] read = new short[1];
        channels.Read(0, read, fadeSeconds: 0f);

        // Samples 1, 2, ...: the first written is (int)(0.999 × 1 + 1) = 1.
        (channels.Buffered(0), channels.RateOf(0), read[0]).ShouldBe((Written - 1, Rate, (short)1));
    }

    /// <summary>
    /// `Voice_AddIncomingData`'s write (`0x180056eb0`): from the carry `Voice_AssignChannel` sets, 0.999 (`0x180057451`),
    /// at a step of 1 it writes a packet while <c>p &lt; n - 1</c>, each sample <c>(int)(0.999 × (s[k+1] - s[k]) + s[k])</c>
    /// for <c>k</c> = 0 to <c>n - 2</c>, and the carry left is 0.999 again. Two CELT packets of 512 at 22050, the init's
    /// rate, samples 100 apart: the first written is <c>(int)(0.999 × 100) = 99</c> (a carry of 0 would give 0, rounding
    /// 100), and the ring holds 511 of each.
    /// </summary>
    [Test]
    public void Add_TwoCeltPackets_WriteEachAsTheAssignCarrysBlend()
    {
        Fake fake = new() { Value = index => (short)(index % 200 * 100) };
        VoiceChannels channels = new(fake.Make);
        channels.Init(new SceneVoiceInit(0, "vaudio_celt", 255, 22050));
        channels.Add(3, proximity: false, new byte[64], scale: 1f);
        channels.Add(3, proximity: false, new byte[64], scale: 1f);
        channels.Idle(VoiceChannels.PadSeconds).ShouldHaveSingleItem("the control: it started");
        int held = channels.Buffered(0);

        // One short of the ring, so the fade (N = 2 at a fade of nought) touches none of what is read.
        short[] read = new short[held - 1];
        channels.Read(0, read, fadeSeconds: 0f);

        // The control: the channel's gain run alone over both packets, then the engine's blend, packet by packet.
        short[] gained = [.. Enumerable.Range(0, 1024).Select(fake.Value)];
        new VoiceAutoGain(1f).Process(gained);
        short[] expected = [.. Blend(gained[..512]), .. Blend(gained[512..])];
        (held, channels.RateOf(0), read[0], read[1]).ShouldBe((1022, 22050, (short)99, (short)199));
        read.ShouldBe(expected[..^1]);
    }

    /// <summary>
    /// A ring at a rate of 0 (a non-`steam` init carrying 0, `Voice_Init` setting `DAT_1804611bc` to it) steps by 0/0, a NaN:
    /// the first packet writes one sample, the carry is a NaN, and no later packet writes anything. The sample's value is
    /// <see cref="Stepped_ANaNStep_WritesTheCarrysBlendThenNothing"/>'s; the fade makes it unreadable here.
    /// </summary>
    [Test]
    public void Add_AtARingRateOfZero_WritesTheFirstSampleThenNothing()
    {
        Fake fake = new() { Value = index => (short)(index + 1) };
        VoiceChannels channels = new(fake.Make);
        channels.Init(new SceneVoiceInit(0, "vaudio_celt", 255, 0));

        channels.Add(3, proximity: false, new byte[64], scale: 1f);
        int first = channels.Buffered(0);
        channels.Add(3, proximity: false, new byte[64], scale: 1f);

        (first, channels.Buffered(0), channels.RateOf(0)).ShouldBe((1, 1, 0));
    }

    /// <summary>
    /// The write's arithmetic, exact: linear between <c>s[floor p]</c> and <c>s[floor p + 1]</c>, truncated toward zero,
    /// from the carry, while <c>p &lt; n - 1</c>; the fraction is carried into the next call. Samples −100, 49, −30, 200 at a
    /// step of 0.75 from 0.25 (every value exact in binary): −62.75 gives −62 (a floor gives −63, a round −63), then 49,
    /// −10.25 gives −10, and 85; 3.25 stops it, carrying 0.25. The next call starts from that 0.25: 10 to 20 gives 12.5,
    /// so 12.
    /// </summary>
    [Test]
    public void Stepped_AFractionalCarryOverNegativeSamples_TruncatesAndCarriesAcrossCalls()
    {
        double carry = 0.25;
        short[] into = new short[8];

        int first = VoiceChannels.Stepped([-100, 49, -30, 200], 0.75, ref carry, into);
        short[] firstWritten = into[..first];
        double between = carry;
        int second = VoiceChannels.Stepped([10, 20], 0.75, ref carry, into);

        (first, between, second, into[0], carry).ShouldBe((4, 0.25, 1, (short)12, 0.0));
        firstWritten.ShouldBe([(short)-62, (short)49, (short)-10, (short)85]);
    }

    /// <summary>
    /// A step of 0/0, a NaN (a ring rate of 0), from the assignment's carry: one sample, <c>(int)(0.999 × 100 + 0) = 99</c>,
    /// then <c>p</c> is a NaN, the loop's <c>p &lt; n - 1</c> fails, and the NaN carried writes nothing next time.
    /// </summary>
    [Test]
    public void Stepped_ANaNStep_WritesTheCarrysBlendThenNothing()
    {
        double carry = VoiceChannels.AssignCarry;
        short[] into = new short[4];

        int first = VoiceChannels.Stepped([0, 100, 200], double.NaN, ref carry, into);
        short value = into[0];
        int second = VoiceChannels.Stepped([5, 6, 7], double.NaN, ref carry, into);

        (first, value, double.IsNaN(carry), second).ShouldBe((1, (short)99, true, 0));
    }

    /// <summary>
    /// The interpolated Steam resampler runs over the whole stream: positions count from the last packet's last sample, so a
    /// packet of <c>n</c> at a step of 0.5 yields <c>2n</c> once the stream is under way. A fresh channel starts on the first
    /// packet's first sample: 0 to 300 by 100 gives 0, 50 ... 250 (six, 300 not yet reached); the next packet, 400 and 500,
    /// starts on the 300 carried over: 300, 350, 400, 450.
    /// </summary>
    [Test]
    public void Resampled_TwoPackets_InterpolateAcrossTheJoin()
    {
        double at = double.NaN;
        short last = 0;
        short[] into = new short[8];

        int first = VoiceChannels.Resampled([0, 100, 200, 300], 0.5, ref at, ref last, into);
        short[] firstWritten = into[..first];
        int second = VoiceChannels.Resampled([400, 500], 0.5, ref at, ref last, into);

        firstWritten.ShouldBe([(short)0, (short)50, (short)100, (short)150, (short)200, (short)250]);
        into[..second].ShouldBe([(short)300, (short)350, (short)400, (short)450]);
        (at, last).ShouldBe((0.0, (short)500));
    }

    /// <summary>
    /// Under <c>steam</c> with no rate the ring is at 44100 (`Voice_Init`), and an Opus packet of 480 at 24 kHz reaches it
    /// resampled (*interpolated*: Steam's own resampler is closed; see <see cref="Resampled_TwoPackets_InterpolateAcrossTheJoin"/>).
    /// A fresh channel starts on the first sample, so the positions 1 + k × 24000/44100 below 480 are
    /// <c>ceil(479 × 44100/24000) = 881</c>, and the engine's step of 1 writes 880.
    /// </summary>
    [Test]
    public void Add_AnOpusPacketUnderSteamWithNoRate_IsWrittenAt44100()
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, null));

        channels.Add(3, proximity: false, VoiceConformanceTests.SteamOpus(1), scale: 1f);

        (channels.Buffered(0), channels.RateOf(0)).ShouldBe((880, 44100));
    }

    /// <summary>
    /// `Voice_AddIncomingData` (`0x180056eb0`) gains what Steam's `DecompressVoice` (+0x58) handed over at the ring's rate,
    /// then writes it: the gain's 128-sample blocks fall on the 44100 stream. A constant 1000 resampled is 881 of 1000; the
    /// gain leaves the first block and ramps from the 129th; the write blends each pair. Gained before the resample, the
    /// ramp would start near the 234th instead.
    /// </summary>
    [Test]
    public void Add_AnOpusPacketUnderSteam_IsGainedAtTheRingsRate()
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, null));
        channels.Add(3, proximity: false, VoiceConformanceTests.SteamOpus(1), scale: 1f);
        channels.Idle(VoiceChannels.PadSeconds).ShouldHaveSingleItem("the control: it started");
        short[] read = new short[channels.Buffered(0) - 1];
        channels.Read(0, read, fadeSeconds: 0f);

        short[] gained = [.. Enumerable.Repeat((short)1000, 881)];
        new VoiceAutoGain(1f).Process(gained);

        (read.Length, read[127], read[130] > 1000).ShouldBe((879, (short)1000, true), "the control: the ramp is inside the packet");
        read.ShouldBe(Blend(gained)[..^1]);
    }

    /// <summary>
    /// The assignment resets the write: `Voice_AssignChannel` stores 0.999 at `+0xac60` (`0x180057451`), which the
    /// engine's free (`0x1800578c0`) leaves alone; here the reset of it and Steam's position is done in `Free`, which every
    /// assignment runs first. After a starve, the speaker's next Opus packet assigns afresh and writes 880, as the first did. A position carried from the freed channel would write 881
    /// (<see cref="Add_PacketsAtTwoRatesUnderSteam_AreBothWrittenAtTheInitsRate"/>).
    /// </summary>
    [Test]
    public void Add_AfterAFreeUnderSteam_WritesAsAFreshChannel()
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, null));
        channels.Add(3, proximity: false, VoiceConformanceTests.SteamOpus(1), scale: 1f);
        channels.Idle(VoiceChannels.PadSeconds).ShouldHaveSingleItem("the control: it started");
        channels.Read(0, new short[VoiceChannels.BufferSamples], 0f);
        channels.Idle(0.01f).ShouldHaveSingleItem("the control: the starve freed it");

        channels.Add(3, proximity: false, VoiceConformanceTests.SteamOpus(1), scale: 1f).ShouldBe((0, true));

        channels.Buffered(0).ShouldBe(880);
    }

    /// <summary>
    /// At a ring rate of 0 the write's carry turns to a NaN after one sample; the free puts back the assignment's 0.999, so
    /// the next assignment writes its one sample again.
    /// </summary>
    [Test]
    public void Add_AfterAFreeAtARingRateOfZero_WritesTheFirstSampleAgain()
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "vaudio_celt", 255, 0));
        channels.Add(3, proximity: false, new byte[64], scale: 1f);
        channels.Idle(VoiceChannels.PadSeconds).ShouldHaveSingleItem("the control: it started");
        channels.Read(0, new short[2], 0f);
        channels.Idle(0.01f).ShouldHaveSingleItem("the control: the starve freed it");

        channels.Add(3, proximity: false, new byte[64], scale: 1f).ShouldBe((0, true));

        channels.Buffered(0).ShouldBe(1);
    }

    /// <summary>
    /// Under <c>steam</c>, a body that is no Steam Voice payload frames as nothing, at no rate: it writes nothing and moves
    /// nothing, and the ring keeps its samples at 44100. Three SILK frames are 960 samples at 16 kHz, 2644 resampled, 2643
    /// written; one read leaves 2642.
    /// </summary>
    [Test]
    public void Add_APacketFramedAsNothingOnAStartedChannel_KeepsTheRingAndItsRate()
    {
        VoiceChannels channels = new(new Fake { Value = index => (short)(index + 1) }.Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, null));
        channels.Add(3, proximity: false, VoiceConformanceTests.SteamSilk(3), scale: 1f);
        channels.Idle(VoiceChannels.PadSeconds).ShouldHaveSingleItem("the control: the SILK packet started the channel");

        channels.Add(3, proximity: false, new byte[] { 1, 2, 3, 4, 5 }, scale: 1f).ShouldBe((0, false));
        short[] read = new short[1];
        channels.Read(0, read, fadeSeconds: 0f);

        (channels.Buffered(0), channels.RateOf(0), read[0]).ShouldBe((2642, 44100, (short)1));
    }

    /// <summary>
    /// A channel that starts on nothing still has a rate, as `CAudioSourceVoice` takes its rate from `Voice_Init`
    /// (FUN_18005a750, FUN_180058e80), never from a packet: the init codec's decode rate, or `steam`'s output rate, 44100
    /// with no rate in the init; for `vaudio_speex`, the 2011 client's 11025 (`0x10387e30`). A body too short for one Speex
    /// frame, and a Steam body that is no voice payload.
    /// </summary>
    [TestCase("vaudio_speex", 11025)]
    [TestCase("vaudio_celt", 22050)]
    [TestCase("vaudio_celt_high", 44100)]
    [TestCase("steam", 44100)]
    public void Idle_AChannelStartingOnNothing_HasTheInitsRate(string codec, int rate)
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, codec, 4, null));
        channels.Add(3, proximity: false, new byte[] { 1, 2, 3, 4, 5 }, scale: 1f).ShouldBe((0, true));

        channels.Idle(VoiceChannels.PadOf(channels.InForce)).ShouldHaveSingleItem("the control: it started");

        (channels.RateOf(0), channels.Buffered(0)).ShouldBe((rate, 0));
    }

    /// <summary>A frame the decoder rejects is left silent and counted, so a silent frame on the played path is visible.</summary>
    [Test]
    public void Add_AFrameTheDecoderRejects_IsCounted()
    {
        VoiceChannels channels = Speex(new Fake { Rejects = 2 });

        Add(channels, 3);
        Add(channels, 3);

        channels.RejectedFrames.ShouldBe(4);
    }

    /// <summary>
    /// Under <c>steam</c> the ring is at the init's rate whatever each payload's codec, as the engine asks Steam for that rate.
    /// Three SILK frames, 960 at 16 kHz from a fresh channel: <c>ceil(959 × 44100/16000) = 2644</c> resampled, ending at
    /// position 1 + 2644 × 16000/44100 = 960.274, and 2643 written. Then one Opus packet, 480 at 24 kHz, carried on from
    /// 0.274: <c>ceil(479.726 × 44100/24000) = 882</c>, and 881 written, the engine's carry having stayed 0.999. A resample
    /// started afresh each packet would give 881 and write 880.
    /// </summary>
    [Test]
    public void Add_PacketsAtTwoRatesUnderSteam_AreBothWrittenAtTheInitsRate()
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, null));

        channels.Add(3, proximity: false, VoiceConformanceTests.SteamSilk(3), scale: 1f);
        channels.Add(3, proximity: false, VoiceConformanceTests.SteamOpus(1), scale: 1f);

        (channels.Buffered(0), channels.RateOf(0)).ShouldBe((2643 + 881, 44100));
    }

    /// <summary>
    /// Steam SILK under a `vaudio_speex` init (B441, docs/ABOVE-VALVE.md): decoded as SILK by its payload's shape, ABOVE
    /// Valve for a demo recorded without `sv_use_steam_voice`, where the 2011 client decoded those bytes as Speex frames;
    /// and played at that client's Steam route's rate, 11025, where with it the client handed the whole payload to Steam's
    /// `DecompressVoice` (`0x101ac100`, no rate argument; *published, not read:* that Steamworks output 11025). Three SILK
    /// frames, 960 at 16 kHz, from a fresh channel: positions 1 + k × 16000/11025 below 960, <c>ceil(959 × 11025/16000) =
    /// 661</c>, and the write's step of 1 keeps 660.
    /// </summary>
    [Test]
    public void Add_ASteamSilkPayloadUnderSpeex_IsDecodedAsSilkAt11025()
    {
        Fake fake = new();
        VoiceChannels channels = Speex(fake);

        channels.Add(3, proximity: false, VoiceConformanceTests.SteamSilk(3), scale: 1f);

        (fake.Kind, channels.Buffered(0), channels.RateOf(0)).ShouldBe((VoiceKind.Silk, 660, 11025));
    }

    /// <summary>
    /// Steam's cap: `Voice_AddIncomingData` (`0x180056eb0`) hands `DecompressVoice` (+0x58) 0x5800 bytes. steamclient64's
    /// `FUN_1380d5750` decodes the whole payload into the speaker's own buffer first, resampling as it goes, then returns 4
    /// (`k_EVoiceResultBufferTooSmall`) and copies nothing when that is over the size. The engine takes a nonzero result
    /// as 0 samples. Thirteen SILK frames, 4160 at 16 kHz, resample to <c>ceil(4159 × 44100/16000) = 11464</c>, over 11264,
    /// so nothing is written. The resampler still moved: it ends at 1 + 11464 × 16000/44100 = 4160.274. Three more frames
    /// carry on from 0.274: <c>ceil(959.726 × 44100/16000) = 2646</c>, 2645 written. Afresh they would write 2643.
    /// </summary>
    [Test]
    public void Add_ASteamPacketOverTheCap_WritesNothingAndKeepsTheResamplersPlace()
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, null));

        channels.Add(3, proximity: false, VoiceConformanceTests.SteamSilk(13), scale: 1f).ShouldBe((0, true));
        int dropped = channels.Buffered(0);
        channels.Add(3, proximity: false, VoiceConformanceTests.SteamSilk(3), scale: 1f);

        (dropped, channels.Buffered(0)).ShouldBe((0, 2645));
    }

    /// <summary>
    /// The cap is on the bytes Steam hands over at the ring's rate, so it holds with no resample too: under <c>steam</c> at
    /// 24000, 23 Opus packets of 480 are 11040, under 11264, and 11039 are written; 24 are 11520, over it, and none are.
    /// </summary>
    [TestCase(23, 11039)]
    [TestCase(24, 0)]
    public void Add_SteamOpusAtTheRingsOwnRate_IsCutWholeOverTheCap(int packets, int written)
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, 24000));

        channels.Add(3, proximity: false, VoiceConformanceTests.SteamOpus(packets), scale: 1f);

        channels.Buffered(0).ShouldBe(written);
    }

    /// <summary>
    /// The cap's edge, `FUN_1380d5750`'s compare: 13 SILK frames, 4160 at 16 kHz, resample to a ring at 43333 as
    /// <c>ceil(4159 × 43333 / 16000) = 11264</c>, exactly 0x5800 bytes, which is kept (11263 written); at 43334 they are
    /// 11265, one over, and none are.
    /// </summary>
    [TestCase(43333, 11263)]
    [TestCase(43334, 0)]
    public void Add_ASteamPacketAtTheCapsEdge_IsKeptAtItAndDroppedOneOver(int ringRate, int written)
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, ringRate));

        channels.Add(3, proximity: false, VoiceConformanceTests.SteamSilk(13), scale: 1f);

        channels.Buffered(0).ShouldBe(written);
    }

    /// <summary>
    /// <see cref="VoiceChannels.Counting"/>'s silent decoders are refused where the native ones would be: a walk that counts
    /// must drop the packets a machine without the library drops. The control: a test's own decoders are never asked.
    /// </summary>
    [TestCase(true, "no library", 0)]
    [TestCase(false, null, 159)]
    public void Add_ADecoderThisMachineCannotMake_IsRefusedUnderCountingDecodersOnly(bool counting, string? refusal, int written)
    {
        VoiceChannels channels = new(counting ? VoiceChannels.Counting : new Fake().Make) { Unavailable = _ => "no library" };
        channels.Init(new SceneVoiceInit(0, "vaudio_speex", 4, null));

        Add(channels, 3);

        (channels.Refusal, channels.Buffered(0)).ShouldBe((refusal, written));
    }

    /// <summary>
    /// Each `Voice_AssignChannel` resets its channel's decoder (`ResetState`): a fresh one here, the first disposed when the
    /// channel is freed. Packets on one assignment share one.
    /// </summary>
    [Test]
    public void Add_AFreshAssignment_ResetsTheDecoder()
    {
        Fake fake = new();
        VoiceChannels channels = Started(fake);
        Add(channels, 3);
        int shared = fake.Made;

        channels.Read(0, new short[2 * Samples], 0f);
        channels.Idle(0f).ShouldHaveSingleItem().ShouldBe(new VoiceChannelChange(0, 3, Started: false), "the control: starved and freed");
        Add(channels, 3).ShouldBe((0, true));

        (shared, fake.Made, fake.Disposed).ShouldBe((1, 2, 1));
    }

    /// <summary>
    /// The 2011 ring is 0x5622 bytes of 16-bit samples (`FUN_102ad070`), 11025, and its write always lands: past it the read
    /// point jumps (`FUN_10174810`, as x64's `FUN_180016fd0`), so the OLDEST unread samples are lost. 70 packets write 159
    /// each, 11130, 105 over.
    /// </summary>
    [Test]
    public void Add_PastTheRing_DropsTheOldest()
    {
        Fake fake = new() { Value = index => (short)(index % 7 * 100) };
        VoiceChannels channels = Speex(fake);

        for (int packet = 0; packet < 70; packet++)
        {
            Add(channels, 3);
        }

        channels.Idle(VoiceChannels.SpeexPadSeconds);
        short[] gained = [.. Enumerable.Range(0, 70 * Samples).Select(fake.Value)];

        // The control: the gain the channel ran, run alone over the same samples, then the engine's write packet by packet.
        new VoiceAutoGain(1f).Process(gained);
        short[] written = [.. Enumerable.Range(0, 70).SelectMany(packet => Blend(gained[(packet * Samples)..((packet + 1) * Samples)]))];
        short[] read = new short[4];
        channels.Read(0, read, 0f);

        channels.Buffered(0).ShouldBe(VoiceChannels.SpeexRingSamples - 4);
        read.ShouldBe(written[105..109]);
    }

    /// <summary>`Voice_Idle` starts the sound on the frame the pad crosses from above zero to zero or below, once.</summary>
    [Test]
    public void Idle_APadCrossingZero_StartsTheSoundOnce()
    {
        VoiceChannels channels = Speex(new Fake());
        float half = VoiceChannels.SpeexPadSeconds * 0.6f;
        Add(channels, 3);

        string[] frames = [.. Enumerable.Range(0, 3).Select(_ => string.Join(",", channels.Idle(half)))];

        frames.ShouldBe(["", new VoiceChannelChange(0, 3, Started: true).ToString(), ""]);
    }

    /// <summary>A channel in its pad is not read: the mixer has no sound to pull it, so nothing starves it.</summary>
    [Test]
    public void Read_AChannelInItsPad_ReadsNothingAndStarvesNothing()
    {
        VoiceChannels channels = Speex(new Fake());
        Add(channels, 3);

        int read = channels.Read(0, new short[Samples], 0f);

        read.ShouldBe(0);
        channels.Idle(0f).ShouldBeEmpty();
        channels.Buffered(0).ShouldBe(Written);
    }

    /// <summary>
    /// A starved channel with no packet by `Voice_Idle` is freed; the speaker's next packet assigns afresh, with a fresh pad
    /// and an empty ring holding only it. Under `vaudio_speex` the pad is the 2011 client's fixed 0.2 s (`FUN_101aa3f0`
    /// stores 0.2f at `+0x564c`), not `voice_buffer_ms`'s 0.1.
    /// </summary>
    [Test]
    public void Idle_AStarvedChannelWithNoPacket_FreesItAndTheNextPacketAssignsAfresh()
    {
        VoiceChannels channels = Started(new Fake());
        channels.Read(0, new short[Samples], 0f);

        string freed = string.Join(",", channels.Idle(0.01f));
        (int channel, bool assigned) = Add(channels, 3);

        freed.ShouldBe(new VoiceChannelChange(0, 3, Started: false).ToString());
        (channel, assigned, channels.Pad(0), channels.Buffered(0), channels.HasStarted(0)).ShouldBe(
            (0, true, 0.2f, Written, false));
    }

    /// <summary>`ProcessVoiceInit` with an empty codec calls `Voice_Deinit` alone: every channel ends, and none is assigned after.</summary>
    [Test]
    public void Init_AnEmptyCodec_DeinitsAndAssignsNothingAfter()
    {
        VoiceChannels channels = Started(new Fake());

        channels.Init(new SceneVoiceInit(0, string.Empty, 0, null));
        int ended = channels.EntityOf(0);
        int after = Add(channels, 4).Channel;
        channels.Init(new SceneVoiceInit(0, "vaudio_speex", 4, null));
        int again = Add(channels, 4).Channel;

        (ended, after, again, channels.InForce?.Codec).ShouldBe((-1, -1, 0, "vaudio_speex"), "the control: a codec's init assigns again");
    }

    /// <summary>
    /// `Voice_Init` compares the name to `vaudio_speex`, `vaudio_celt_high`, `vaudio_celt` and `steam` and, for none of them,
    /// prints "Voice_Init Failed: invalid voice codec" and returns before `Voice_Deinit`: channels and decoders stay.
    /// </summary>
    [Test]
    public void Init_AnUnknownCodecUnderTodaysClient_ChangesNothing()
    {
        Fake fake = new();
        VoiceChannels channels = new(fake.Make);
        channels.Init(new SceneVoiceInit(0, "vaudio_celt", 4, 22050));
        Add(channels, 3);

        bool unknown = channels.Init(new SceneVoiceInit(0, "vaudio_miles", 4, null));
        (int kept, int disposed, string? codec) = (channels.EntityOf(0), fake.Disposed, channels.InForce?.Codec);
        bool known = channels.Init(new SceneVoiceInit(0, "VAUDIO_CELT_HIGH", 4, null));

        (unknown, kept, disposed, codec, known, channels.EntityOf(0)).ShouldBe(
            (false, 3, 0, "vaudio_celt", true, -1), "the control: a known name, in any case, deinits");
    }

    /// <summary>
    /// A demo older than protocol 24 was recorded by the old client, whose `Voice_Init` (2011, `0x101abc50`) has no list
    /// of names: it runs `Voice_Deinit` (`FUN_101ab840`) first, then fails to load `vaudio_celt`, whose DLL its install
    /// does not ship ("Unable to load voice codec"), and deinits again. Every channel ends, voice is off, and a packet
    /// after it assigns nothing until a `vaudio_speex` init.
    /// </summary>
    [Test]
    public void Init_ACodecTheOldClientCannotLoadAtProtocol16_EndsEveryChannelAndTurnsVoiceOff()
    {
        VoiceChannels channels = Started(new Fake());

        bool taken = channels.Init(new SceneVoiceInit(0, "vaudio_celt", 4, 22050, Protocol: 16));
        (int ended, string? codec, int after) = (channels.EntityOf(0), channels.InForce?.Codec, Add(channels, 4).Channel);
        channels.Init(new SceneVoiceInit(0, "vaudio_speex", 4, null, Protocol: 16));
        int again = Add(channels, 4).Channel;

        (taken, ended, codec, after, again).ShouldBe((true, -1, (string?)null, -1, 0), "the control: a Speex init assigns again");
    }

    /// <summary>
    /// The old client's install ships `vaudio_miles.dll`, so its `Voice_Init` loads that name and voice stays on under it,
    /// where today's client (protocol 24) refuses the name before its deinit.
    /// </summary>
    [Test]
    public void Init_VaudioMilesAtProtocol16And24_IsInForceAndIsRefused()
    {
        VoiceChannels old = Started(new Fake());
        VoiceChannels today = Started(new Fake());

        bool oldTaken = old.Init(new SceneVoiceInit(0, "vaudio_miles", 4, null, Protocol: 16));
        bool todayTaken = today.Init(new SceneVoiceInit(0, "vaudio_miles", 4, null, Protocol: 24));

        (oldTaken, old.InForce?.Codec, todayTaken, today.InForce?.Codec).ShouldBe((true, "vaudio_miles", false, "vaudio_speex"));
    }

    /// <summary>
    /// `VoiceSE_StartChannel` starts a voice channel's sound on <c>index + 8</c> in today's client (`0x18005a670`) and on
    /// <c>index + 7</c> in the 2011 one (`FUN_101adc50`), which tests no codec. `vaudio_speex` follows the old client at any
    /// protocol (D288), and every codec the old client loads below protocol 24 is under its `+ 7`.
    /// </summary>
    [Test]
    public void EngineChannel_SpeexAt24MilesAt16AndCeltAt24_Are7And7And8PastTheIndex()
    {
        VoiceChannels speex = Speex(new Fake());
        VoiceChannels miles = new(new Fake().Make);
        miles.Init(new SceneVoiceInit(0, "vaudio_miles", 4, null, Protocol: 16));
        VoiceChannels celt = new(new Fake().Make);
        celt.Init(new SceneVoiceInit(0, "vaudio_celt", 4, 22050));

        (speex.EngineChannel(2), miles.EngineChannel(2), celt.EngineChannel(2)).ShouldBe((9, 9, 10));
    }

    /// <summary>
    /// Protocol 0 is a demo with no `svc_ServerInfo`, which names no client, so its init meets today's `Voice_Init`: a name
    /// outside the four is refused and the codec in force stays, where protocol 1 is the old client's and turns voice off.
    /// </summary>
    [Test]
    public void Init_VaudioMilesAtProtocol0And1_IsRefusedAndIsInForce()
    {
        VoiceChannels unknown = Started(new Fake());
        VoiceChannels old = Started(new Fake());

        bool unknownTaken = unknown.Init(new SceneVoiceInit(0, "vaudio_miles", 4, null, Protocol: 0));
        bool oldTaken = old.Init(new SceneVoiceInit(0, "vaudio_miles", 4, null, Protocol: 1));

        (unknownTaken, unknown.InForce?.Codec, oldTaken, old.InForce?.Codec).ShouldBe((false, "vaudio_speex", true, "vaudio_miles"));
    }

    [TestCase("steam")]
    [TestCase("STEAM")]
    public void OutputRate_SteamWithNoRate_Is44100(string codec) =>
        VoiceChannels.OutputRate(new SceneVoiceInit(0, codec, 5, null), 24000).ShouldBe(44100, "Voice_Init: 0xac44 when steam and no rate");

    /// <summary>The engine's write of one packet at a step of 1 from a carry of 0.999, computed alone: the control.</summary>
    private static short[] Blend(short[] packet) =>
        [.. Enumerable.Range(0, packet.Length - 1).Select(k => (short)(int)((0.999 * (packet[k + 1] - packet[k])) + packet[k]))];

    private static (int Channel, bool Assigned) Add(VoiceChannels channels, int entity) =>
        channels.Add(entity, proximity: false, OneFrame, scale: 1f);

    private static VoiceChannels Speex(Fake fake)
    {
        VoiceChannels channels = new(fake.Make);
        channels.Init(new SceneVoiceInit(0, "vaudio_speex", 4, null));
        return channels;
    }

    /// <summary>Entity 3 on channel 0, one packet buffered, its sound started.</summary>
    private static VoiceChannels Started(Fake fake)
    {
        VoiceChannels channels = Speex(fake);
        Add(channels, 3);
        channels.Idle(VoiceChannels.SpeexPadSeconds).ShouldHaveSingleItem("the control: the pad drained and the sound started");
        return channels;
    }

    /// <summary>Makes decoders that write <see cref="Value"/> of a running sample index, counting what it made and disposed.</summary>
    private sealed class Fake
    {
        public Func<int, short> Value { get; init; } = _ => 1000;

        /// <summary>The frames each decode reports it rejected.</summary>
        public int Rejects { get; init; }

        public int Made { get; private set; }

        /// <summary>Packets decoded, by every decoder made.</summary>
        public int Decodes { get; set; }

        public int Disposed { get; private set; }

        /// <summary>The kind the last decoder was made for.</summary>
        public VoiceKind Kind { get; private set; }

        public IVoiceStreamDecoder Make(VoiceKind kind)
        {
            Made++;
            Kind = kind;
            return new Decoder(this);
        }

        private sealed class Decoder(Fake owner) : IVoiceStreamDecoder
        {
            private int _index;

            public int Decode(ReadOnlySpan<byte> body, Span<short> into)
            {
                for (int i = 0; i < into.Length; i++)
                {
                    into[i] = owner.Value(_index++);
                }

                owner.Decodes++;
                return owner.Rejects;
            }

            public void Dispose() => owner.Disposed++;
        }
    }
}
