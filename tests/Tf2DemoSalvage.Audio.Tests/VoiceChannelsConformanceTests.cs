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
    private const int Rate = 8000;

    /// <summary>Two raw Speex frames' worth is 56 bytes; one is 28, 160 samples at 8 kHz.</summary>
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
    /// A packet is decoded as it arrives, by its channel's decoder, and gained into the ring; the mixer's read hands back
    /// exactly that. The first 128 samples pass `CAutoGain` unchanged (its reset gain is 1.0 with no ramp), and a fade of
    /// nought (N = 2) touches only the last two buffered, which this read does not reach.
    /// </summary>
    [Test]
    public void Read_AStartedChannel_ReturnsWhatThePacketDecodedTo()
    {
        Fake fake = new() { Value = index => (short)(index * 3) };
        VoiceChannels channels = Started(fake);
        short[] read = new short[100];

        int count = channels.Read(0, read, fadeSeconds: 0f);

        (count, read[0], read[1], read[99], fake.Kind).ShouldBe((100, (short)0, (short)3, (short)297, VoiceKind.Speex));
        channels.Buffered(0).ShouldBe(Samples - 100);
    }

    /// <summary>
    /// The fade: each sample read while the ring holds <c>N = max(2, rate × voice_fadeouttime)</c> or fewer is scaled by
    /// <c>1 - k / (N - 1)</c>, <c>k</c> how many short of <c>N</c> it holds. 160 samples of 1000 at 8 kHz, N = 800: the first
    /// is read at k = 640, <c>(int)((1 - 640 / 799) × 1000) = 198</c>, and the last at k = 799, silence.
    /// </summary>
    [Test]
    public void Read_TheLastBufferedSamples_FadeToSilence()
    {
        VoiceChannels channels = Started(new Fake { Value = _ => 1000 });
        short[] read = new short[Samples];

        channels.Read(0, read, fadeSeconds: 0.1f);

        (read[0], read[Samples - 1]).ShouldBe(((short)198, (short)0));
    }

    /// <summary>
    /// Where a read crosses into the fade: 160 samples of 1000 at 8 kHz with a fade of 1/64 s, N = 125. The sample read at
    /// 126 held is whole, the one at 125 (k = 0) is scaled by one, and the next (k = 1) is
    /// <c>(int)((1 - 1 / 124) × 1000) = 991</c>.
    /// </summary>
    [Test]
    public void Read_AcrossTheFadesFirstSample_ScalesFromTheOneAfterIt()
    {
        VoiceChannels channels = Started(new Fake { Value = _ => 1000 });
        short[] read = new short[Samples];

        channels.Read(0, read, fadeSeconds: 0.015625f);

        (read[34], read[35], read[36]).ShouldBe(((short)1000, (short)1000, (short)991));
    }

    /// <summary>
    /// What the ring does not hold is silence, and a read that empties the ring starves the channel for `Voice_Idle` to free;
    /// an empty read moves no pointer, so a packet after it is read from its first sample.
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

        // The control: the channel's gain run alone over both packets' samples.
        short[] gained = [.. Enumerable.Range(0, 2 * Samples).Select(fake.Value)];
        new VoiceAutoGain(1f).Process(gained);

        (whole, read[Samples], empty).ShouldBe((Samples, (short)0, 0), "the rest of the read is silence, and the empty read takes none");
        after[0].ShouldBe(gained[Samples], "the second packet's first sample");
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

        (channels.Buffered(0), channels.RateOf(0), read[0]).ShouldBe((Samples - 1, Rate, (short)1));
    }

    /// <summary>
    /// Under <c>steam</c>, a body that is no Steam Voice payload frames as nothing, at no rate: it writes nothing and moves
    /// nothing, and the ring keeps its SILK samples at 16 kHz. Three SILK frames are 960 samples.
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

        (channels.Buffered(0), channels.RateOf(0), read[0]).ShouldBe((959, 16000, (short)1));
    }

    /// <summary>
    /// Deferred, the ring moves by the framing alone, and <see cref="VoiceChannels.Settle"/> lands it on the playthrough's
    /// samples exactly. The engine resets a channel's decoder and `CAutoGain` only in `Voice_AssignChannel`
    /// (`0x180057350`: decoder vtable `+0x28`, `FUN_1800591d0`), and `Voice_AddIncomingData` (`0x180056eb0`) decodes and
    /// gains packet by packet with no reset, so the settle decodes from the assignment. The fake decoder counts its
    /// samples, so one started at the suffix (packet 9 of 10) would read 11 where the playthrough reads 1451. Ten packets
    /// of 160, 1,500 read mid-spurt, a lead of 50 and the 100 left.
    /// </summary>
    [Test]
    public void Settle_AMidSpurtSuffix_EqualsThePlaythroughsSamples()
    {
        VoiceChannels played = Speex(new Fake { Value = index => (short)(index + 1) });
        VoiceChannels landed = Speex(new Fake { Value = index => (short)(index + 1) });
        landed.Deferred = true;
        for (int packet = 0; packet < 10; packet++)
        {
            Add(played, 3);
            Add(landed, 3);
        }

        played.Idle(VoiceChannels.PadSeconds);
        landed.Idle(VoiceChannels.PadSeconds);
        short[] heard = new short[1500];
        played.Read(0, heard, fadeSeconds: 0f);
        landed.Read(0, new short[1500], fadeSeconds: 0f);
        landed.Deferred = false;

        short[] lead = landed.Settle(0, 50);
        short[] ring = new short[100];
        short[] playedRing = new short[100];
        landed.Read(0, ring, fadeSeconds: 0f);
        played.Read(0, playedRing, fadeSeconds: 0f);

        lead.ShouldBe(heard[1450..]);
        ring.ShouldBe(playedRing);
        playedRing[0].ShouldBe((short)15010, "the control: the counter's 1,501, which `CAutoGain` has raised by `voice_maxgain`, 10");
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
    /// **The ring's ceiling, pinned:** it holds its first packet's rate, and a later packet at another rate is written at it
    /// unresampled. The engine's ring is at the output rate, each packet resampled into it, so a stream whose codec changed
    /// mid-run would play it at the wrong speed here. Steam Voice names one codec per payload, and none measured changes it
    /// within a speaker's run (findings/02). Three SILK frames (960 at 16 kHz), then one Opus packet (480 at 24 kHz).
    /// </summary>
    [Test]
    public void Add_ALaterPacketAtAnotherRate_IsWrittenAtTheRingsRate()
    {
        VoiceChannels channels = new(new Fake().Make);
        channels.Init(new SceneVoiceInit(0, "steam", 5, null));

        channels.Add(3, proximity: false, VoiceConformanceTests.SteamSilk(3), scale: 1f);
        channels.Add(3, proximity: false, VoiceConformanceTests.SteamOpus(1), scale: 1f);

        (channels.Buffered(0), channels.RateOf(0)).ShouldBe((960 + 480, 16000));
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
    /// The ring is 0xac44 bytes of 16-bit samples at the output rate, 22050 at 8 kHz, and its write always lands: past it the
    /// read point jumps (`FUN_180016fd0`), so the OLDEST unread samples are lost. 140 packets are 22400 samples, 350 over.
    /// </summary>
    [Test]
    public void Add_PastTheRing_DropsTheOldest()
    {
        Fake fake = new() { Value = index => (short)(index % 2 == 0 ? 0 : 1) };
        VoiceChannels channels = Speex(fake, outputRate: Rate);

        for (int packet = 0; packet < 140; packet++)
        {
            Add(channels, 3);
        }

        channels.Idle(VoiceChannels.PadSeconds);
        short[] gained = new short[140 * Samples];
        for (int i = 0; i < gained.Length; i++)
        {
            gained[i] = fake.Value(i);
        }

        // The control: the gain the channel ran, run alone over the same samples.
        new VoiceAutoGain(1f).Process(gained);
        short[] read = new short[4];
        channels.Read(0, read, 0f);

        channels.Buffered(0).ShouldBe(VoiceChannels.BufferSamples - 4);
        read.ShouldBe(gained[350..354]);
    }

    /// <summary>`Voice_Idle` starts the sound on the frame the pad crosses from above zero to zero or below, once.</summary>
    [Test]
    public void Idle_APadCrossingZero_StartsTheSoundOnce()
    {
        VoiceChannels channels = Speex(new Fake());
        float half = VoiceChannels.PadSeconds * 0.6f;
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
        channels.Buffered(0).ShouldBe(Samples);
    }

    /// <summary>
    /// A starved channel with no packet by `Voice_Idle` is freed; the speaker's next packet assigns afresh, with a fresh pad
    /// and an empty ring holding only it.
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
            (0, true, VoiceChannels.PadSeconds, Samples, false));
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
    public void Init_AnUnknownCodec_ChangesNothing()
    {
        Fake fake = new();
        VoiceChannels channels = Started(fake);

        bool unknown = channels.Init(new SceneVoiceInit(0, "vaudio_miles", 4, null));
        (int kept, int buffered, int disposed) = (channels.EntityOf(0), channels.Buffered(0), fake.Disposed);
        bool known = channels.Init(new SceneVoiceInit(0, "VAUDIO_CELT_HIGH", 4, null));

        (unknown, kept, buffered, disposed, known, channels.EntityOf(0)).ShouldBe(
            (false, 3, Samples, 0, true, -1), "the control: a known name, in any case, deinits");
    }

    [TestCase("steam")]
    [TestCase("STEAM")]
    public void OutputRate_SteamWithNoRate_Is44100(string codec) =>
        VoiceChannels.OutputRate(new SceneVoiceInit(0, codec, 5, null), 24000).ShouldBe(44100, "Voice_Init: 0xac44 when steam and no rate");

    private static (int Channel, bool Assigned) Add(VoiceChannels channels, int entity) =>
        channels.Add(entity, proximity: false, OneFrame, scale: 1f);

    private static VoiceChannels Speex(Fake fake, int? outputRate = null)
    {
        VoiceChannels channels = new(fake.Make);
        channels.Init(new SceneVoiceInit(0, "vaudio_speex", 4, outputRate));
        return channels;
    }

    /// <summary>Entity 3 on channel 0, one packet buffered, its sound started.</summary>
    private static VoiceChannels Started(Fake fake)
    {
        VoiceChannels channels = Speex(fake);
        Add(channels, 3);
        channels.Idle(VoiceChannels.PadSeconds).ShouldHaveSingleItem("the control: the pad drained and the sound started");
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
