using System.Linq;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The engine's five voice channels, as packets arrive and frames pass (D283 group C, voice step 2).</summary>
/// <remarks>
/// Read from TF2's x64 engine.dll (finding 118, "Group C, voice"): `CClientState::ProcessVoiceData` (`0x1801fa0d0`) runs
/// `Voice_GetChannel` (`0x180057a60`), then `Voice_AssignChannel` (`0x180057350`) when the speaker holds none, then
/// `Voice_AddIncomingData` (`0x180056eb0`), which clears the starved flag. Once a frame, after every packet is read,
/// `Voice_Idle` (`0x180058090`) counts each pad down by the frame time and starts the sound as it crosses zero, or frees
/// a channel the mixer starved (`0x1800578c0`). `ProcessVoiceInit` (`0x1801fa2b0`) deinits for an empty codec.
/// </remarks>
public sealed class VoiceChannelsConformanceTests
{
    private const int Samples = 160;

    /// <summary>`Voice_AssignChannel` finds no free record: the sixth speaker's packet is dropped, never decoded.</summary>
    [Test]
    public void Add_ASixthSpeaker_IsDropped()
    {
        VoiceChannels channels = Speex();

        int[] assigned = [.. Enumerable.Range(1, 6).Select(entity => channels.Add(entity, Samples).Channel)];

        assigned.ShouldBe([0, 1, 2, 3, 4, -1]);
        channels.InUse.ShouldBe(5);
    }

    /// <summary>`Voice_Idle` starts the sound on the frame the pad crosses from above zero to zero or below, once.</summary>
    [Test]
    public void Idle_APadCrossingZero_StartsTheSoundOnce()
    {
        VoiceChannels channels = Speex();
        float half = VoicePlan.PadSeconds * 0.6f;
        channels.Add(3, Samples);

        string[] frames = [.. Enumerable.Range(0, 3).Select(_ => string.Join(",", channels.Idle(half)))];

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

        (int channel, bool assigned) = channels.Add(3, Samples);

        (channel, assigned).ShouldBe((0, false));
        channels.Idle(1f).ShouldBeEmpty("neither freed nor started again");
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

        string freed = string.Join(",", channels.Idle(0.01f));
        (int channel, bool assigned) = channels.Add(3, Samples);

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
        int after = channels.Add(4, Samples).Channel;
        channels.Init("vaudio_speex");
        int again = channels.Add(4, Samples).Channel;

        (ended, after, again).ShouldBe((-1, -1, 0), "the control: a codec's init assigns again");
    }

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
        channels.Add(3, Samples);
        channels.Idle(VoicePlan.PadSeconds).ShouldHaveSingleItem("the control: the pad drained and the sound started");
        return channels;
    }
}
