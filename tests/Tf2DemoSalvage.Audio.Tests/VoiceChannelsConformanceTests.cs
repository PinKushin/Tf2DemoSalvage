using System.Linq;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The engine's five voice channels, as packets arrive and frames pass (D283 group C, voice step 2).</summary>
/// <remarks>
/// Read from TF2's x64 engine.dll (finding 118, "Group C, voice"): `CClientState::ProcessVoiceData` (`0x1801fa0d0`) runs
/// `Voice_GetChannel` (`0x180057a60`), then `Voice_AssignChannel` (`0x180057350`) when the speaker holds none, then
/// `Voice_AddIncomingData` (`0x180056eb0`), which clears the starved flag. Once a frame, after every packet is read,
/// `Voice_Idle` (`0x180058090`) counts each pad down by the frame time and starts the sound as it crosses zero, or frees
/// a channel the mixer starved (`0x1800578c0`). `ProcessVoiceInit` (`0x1801fa2b0`) deinits for an empty codec, and
/// `Voice_Init` (`0x180058700`) refuses an unknown codec before it deinits. The ring is 0xac44 bytes (`FUN_180016fd0`).
/// </remarks>
public sealed class VoiceChannelsConformanceTests
{
    private const int Samples = 160;
    private const int Rate = 8000;

    /// <summary>`Voice_AssignChannel` finds no free record: the sixth speaker's packet is dropped, never decoded.</summary>
    [Test]
    public void Add_ASixthSpeaker_IsDropped()
    {
        VoiceChannels channels = Speex();

        int[] assigned = [.. Enumerable.Range(1, 6).Select(entity => Add(channels, entity).Channel)];

        assigned.ShouldBe([0, 1, 2, 3, 4, -1]);
        channels.InUse.ShouldBe(5);
    }

    /// <summary>`Voice_Idle` starts the sound on the frame the pad crosses from above zero to zero or below, once.</summary>
    [Test]
    public void Idle_APadCrossingZero_StartsTheSoundOnce()
    {
        VoiceChannels channels = Speex();
        float half = VoicePlan.PadSeconds * 0.6f;
        Add(channels, 3);

        string[] frames = [.. Enumerable.Range(0, 3).Select(_ => string.Join(",", channels.Idle(half, 0d)))];

        frames.ShouldBe(["", new VoiceChannelChange(0, 3, Started: true).ToString(), ""]);
    }

    /// <summary>
    /// A packet after the mixer emptied the ring but before `Voice_Idle` clears the flag (`Voice_AddIncomingData`), so the
    /// channel is kept: no fresh assignment, no fresh pad, no second start.
    /// </summary>
    [Test]
    public void Add_APacketBetweenStarveAndIdle_KeepsTheChannel()
    {
        VoiceChannels channels = Started();
        channels.Starve(0);

        (int channel, bool assigned) = Add(channels, 3);

        (channel, assigned).ShouldBe((0, false));
        channels.Idle(1f, 0d).ShouldBeEmpty("neither freed nor started again");
        channels.EntityOf(0).ShouldBe(3);
        channels.Arrived(0).ShouldBe(2 * Samples);
    }

    /// <summary>
    /// A channel the mixer starved with no packet by `Voice_Idle` is freed; the speaker's next packet assigns afresh, with a
    /// fresh pad, gain and decoder state (`Voice_AssignChannel`).
    /// </summary>
    [Test]
    public void Idle_AStarvedChannelWithNoPacket_FreesItAndTheNextPacketAssignsAfresh()
    {
        VoiceChannels channels = Started();
        channels.Starve(0);

        string freed = string.Join(",", channels.Idle(0.01f, 0d));
        (int channel, bool assigned) = Add(channels, 3);

        freed.ShouldBe(new VoiceChannelChange(0, 3, Started: false).ToString());
        (channel, assigned).ShouldBe((0, true));
        channels.Pad(0).ShouldBe(VoicePlan.PadSeconds);
        channels.Arrived(0).ShouldBe(Samples, "the ring was reset");
    }

    /// <summary>`ProcessVoiceInit` with an empty codec calls `Voice_Deinit` alone: every channel ends, and none is assigned after.</summary>
    [Test]
    public void Init_AnEmptyCodec_DeinitsAndAssignsNothingAfter()
    {
        VoiceChannels channels = Started();

        channels.Init(string.Empty);
        int ended = channels.EntityOf(0);
        int after = Add(channels, 4).Channel;
        channels.Init("vaudio_speex");
        int again = Add(channels, 4).Channel;

        (ended, after, again).ShouldBe((-1, -1, 0), "the control: a codec's init assigns again");
    }

    /// <summary>
    /// `Voice_Init` (`0x180058700`) compares the name to `vaudio_speex`, `vaudio_celt_high`, `vaudio_celt` and `steam` and,
    /// for none of them, prints "Voice_Init Failed: invalid voice codec" and returns before `Voice_Deinit`: the channels and
    /// the decoders stay as they were.
    /// </summary>
    [Test]
    public void Init_AnUnknownCodec_ChangesNothing()
    {
        VoiceChannels channels = Started();

        bool unknown = channels.Init("vaudio_miles");
        int kept = channels.EntityOf(0);
        int assigned = Add(channels, 4).Channel;
        bool known = channels.Init("VAUDIO_CELT_HIGH");

        (unknown, kept, assigned, known, channels.EntityOf(0)).ShouldBe(
            (false, 3, 1, true, -1), "the control: a known name, in any case, deinits");
    }

    /// <summary>
    /// The mixer reads a started channel's ring whether or not anything plays it (`Voice_GetOutputData`): once it has read
    /// every sample that arrived the channel is starved, and the next `Voice_Idle` frees it to a fresh record. A run of no
    /// samples (Steam's silence records) is starved by the first read after its start.
    /// </summary>
    [Test]
    public void Drain_AStartedChannelReadEmpty_IsFreedByTheNextIdle()
    {
        VoiceChannels channels = Speex();
        Add(channels, 3);
        channels.Add(4, 0, Rate, 0, 0d);
        channels.Idle(VoicePlan.PadSeconds, 1d).Count.ShouldBe(2, "the control: both started at 1 s");

        channels.Drain(1d + (0.5d * Samples / Rate));
        string half = string.Join(",", channels.Idle(0.01f, 1.01d));
        channels.Drain(1d + ((double)Samples / Rate));
        string read = string.Join(",", channels.Idle(0.01f, 1.02d));

        half.ShouldBe(new VoiceChannelChange(1, 4, Started: false).ToString(), "the silent run starves at its first read");
        read.ShouldBe(new VoiceChannelChange(0, 3, Started: false).ToString(), "0.02 s arrived, read by 1.02 s");
        (channels.InUse, channels.Pad(0), channels.HasStarted(0), channels.Arrived(0)).ShouldBe((0, VoicePlan.PadSeconds, false, 0));
    }

    /// <summary>A channel still in its pad has no read to empty it: nothing starves it, by the drain or by hand.</summary>
    [Test]
    public void Starve_AChannelNotYetStarted_IsIgnored()
    {
        VoiceChannels channels = Speex();
        Add(channels, 3);

        channels.Drain(100d);
        channels.Starve(0);

        channels.Idle(0f, 0d).ShouldBeEmpty();
        channels.EntityOf(0).ShouldBe(3);
    }

    /// <summary>A held channel is its plan voice's to free: the records' drain leaves it however long it has sounded.</summary>
    [Test]
    public void Drain_AHeldChannel_IsLeftToItsVoice()
    {
        VoiceChannels channels = Speex();
        channels.Hold(2, 5);

        channels.Drain(100d);

        channels.Idle(0f, 0d).ShouldBeEmpty();
        channels.EntityOf(2).ShouldBe(5);
    }

    /// <summary>
    /// The ring is 0xac44 bytes of 16-bit samples at the output rate, and its write always lands: on overflow the read point
    /// jumps to it, so the oldest unread samples are lost (`FUN_180016fd0`), as <see cref="VoicePlan"/>'s cut is.
    /// </summary>
    [Test]
    public void Add_PastTheRing_KeepsOnlyWhatItHolds()
    {
        VoiceChannels channels = Speex();
        channels.Add(3, 20000, Rate, Rate, 0d);
        int under = channels.Arrived(0);
        channels.Add(3, 20000, Rate, Rate, 0d);
        int unread = channels.Arrived(0);
        channels.Idle(VoicePlan.PadSeconds, 0d);
        channels.Add(3, 20000, Rate, Rate, 1d);

        (under, unread, channels.Arrived(0)).ShouldBe(
            (20000, VoicePlan.BufferSamples, Rate + VoicePlan.BufferSamples), "after a second's read, the read plus the ring");
    }

    /// <summary>
    /// `Voice_GetChannel` (`0x180057a60`) finds one record per speaker, so a hold never gives a speaker a second channel, nor
    /// takes one in use; a free channel for a speaker with none is the control.
    /// </summary>
    [Test]
    public void Hold_ASpeakerOrAChannelInUse_HoldsNothingMore()
    {
        VoiceChannels channels = Speex();
        Add(channels, 3);

        channels.Hold(1, 3);
        channels.Hold(0, 4);
        channels.Hold(2, 4);

        (channels.EntityOf(0), channels.EntityOf(1), channels.EntityOf(2), channels.InUse).ShouldBe((3, -1, 4, 2));
    }

    /// <summary>
    /// A held ring is empty, so its read point is where the speaker's first packet lands (`Voice_GetOutputData`), and what
    /// the packets add fills the 0xac44-byte ring and no more (`FUN_180016fd0`): nothing is read by 10 s.
    /// </summary>
    [Test]
    public void Add_AfterAHold_IsCappedAtTheRing()
    {
        VoiceChannels channels = Speex();
        channels.Hold(0, 3);

        channels.Add(3, 20000, Rate, Rate, 10d);
        channels.Add(3, 20000, Rate, Rate, 10d);

        channels.Arrived(0).ShouldBe(VoicePlan.BufferSamples);
    }

    /// <summary>
    /// The mixer's read of an empty ring takes nothing and leaves the read point where it is (`Voice_GetOutputData`,
    /// `0x180057dc0`), so a packet after an underrun is read whole: 0.02 s arrived at 0 s, read by 0.02 s, and one more at
    /// 1 s leaves 0.02 s to read, not none.
    /// </summary>
    [Test]
    public void Add_AfterAnUnderrun_IsReadWhole()
    {
        VoiceChannels channels = Started();

        Add(channels, 3);
        double atOnce = channels.Left(0, 0d);
        channels.Add(3, Samples, Rate, 0, 1d);

        atOnce.ShouldBe(2d * Samples / Rate, 1e-9, "the control: two packets, nothing read yet");
        channels.Left(0, 1d).ShouldBe((double)Samples / Rate, 1e-9);
    }

    /// <summary>A new run started at once on a held channel reads its ring from the restart, not from the held voice's start.</summary>
    [Test]
    public void Restart_AHeldChannel_ReadsFromTheRestart()
    {
        VoiceChannels channels = Speex();
        channels.Hold(0, 3);
        Add(channels, 3);
        Add(channels, 3);

        channels.Restart(0, Samples, 5d);
        channels.Drain(5d + (0.5d * Samples / Rate));
        string kept = string.Join(",", channels.Idle(0f, 0d));
        channels.Drain(5d + (1.5d * Samples / Rate));

        (kept, channels.Arrived(0)).ShouldBe((string.Empty, Samples));
        channels.Idle(0f, 0d).ShouldHaveSingleItem().ShouldBe(new VoiceChannelChange(0, 3, Started: false), "no longer held: its own drain");
    }

    /// <summary>
    /// `Voice_Idle` counts `pad -= host_frametime` in floats; the plan's <see cref="VoicePlan.PadTicks"/> must land on the
    /// same countdown, a pad of a whole number of ticks included, where a quotient's rounding can disagree.
    /// </summary>
    /// <param name="interval">Seconds per tick.</param>
    [TestCase(0.01f)]
    [TestCase(0.02f)]
    [TestCase(0.025f)]
    [TestCase(0.015f)]
    [TestCase(1f / 66f)]
    public void PadTicks_AnyInterval_AgreesWithIdle(float interval)
    {
        VoiceChannels channels = Speex();
        Add(channels, 3);
        int countdowns = 1;

        while (channels.Idle(interval, 0d).Count == 0)
        {
            countdowns++;
        }

        VoicePlan.PadTicks(interval).ShouldBe(countdowns - 1, "the assigning frame's own countdown is not a tick after it");
    }

    private static (int Channel, bool Assigned) Add(VoiceChannels channels, int entity) => channels.Add(entity, Samples, Rate, 0, 0d);

    private static VoiceChannels Speex()
    {
        VoiceChannels channels = new();
        channels.Init("vaudio_speex");
        return channels;
    }

    /// <summary>Entity 3 on channel 0, its sound started.</summary>
    private static VoiceChannels Started()
    {
        VoiceChannels channels = Speex();
        Add(channels, 3);
        channels.Idle(VoicePlan.PadSeconds, 0d).ShouldHaveSingleItem("the control: the pad drained and the sound started");
        return channels;
    }
}
