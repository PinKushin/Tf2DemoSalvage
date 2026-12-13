using System;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>A voice channel's streaming sound on the loopback mix (D283 group C, voice step 3).</summary>
/// <remarks>
/// `VoiceSE_StartChannel` (engine.dll x64 FUN_18005a670) starts a sound whose source, `CAudioSourceVoice`, pulls the
/// channel's ring as the mixer paints (`Voice_GetOutputData`, `0x180057dc0`), and the channel lasts until `Voice_Idle`
/// frees it. Here the first read starts the sound and each later read is queued behind it: the device plays the reads end
/// to end, and the voice is a channel until it is silenced, however long it waits for its next read.
/// </remarks>
[NonParallelizable]
public sealed class AudioOutputStreamConformanceTests
{
    private const int Rate = 44100;
    private const int Frames = 441;

    private static SoundSample First(short value) => new(Rate, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = Constant(value) };

    private static short[] Constant(short value) => [.. Enumerable.Repeat(value, Frames)];

    /// <summary>The first read plays, then each fed read after it, in order: the left ear carries the mono samples.</summary>
    [Test]
    public void Feed_AfterTheFirstRead_PlaysEndToEnd()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int voice = output.PlayStream(First(8192), 1f, 0f, 1f, entity: 3, channel: 8, default);

        output.Feed(voice, Constant(-16384)).ShouldBeTrue();
        float[] mix = output.Render(2 * Frames);

        // Interleaved stereo: frame f's left ear is mix[2f]. 8192 / 32768 is 0.25, -16384 is -0.5, as stored at 16 bits.
        mix[2 * 10].ShouldBe(0.25f, 0.001f);
        mix[2 * (Frames + 10)].ShouldBe(-0.5f, 0.001f);
    }

    /// <summary>
    /// A stream played dry is still a channel: nothing reclaims it, and the next read starts it again, as the engine's
    /// channel plays on through a hitch. The control is the silence while it waits.
    /// </summary>
    [Test]
    public void Feed_AStreamPlayedDry_IsKeptAndStartsAgain()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int voice = output.PlayStream(First(8192), 1f, 0f, 1f, entity: 3, channel: 8, default);
        _ = output.Render(2 * Frames);

        // Past the 64 frames OpenAL Soft's mixer still paints of a source it has just run out of (measured on the loopback).
        float waiting = Peak(output.Render(Frames)[(2 * 128)..]);
        int reclaimed = output.Reclaim();
        bool fed = output.Feed(voice, Constant(8192));
        float resumed = Peak(output.Render(Frames / 2));

        (waiting, reclaimed, fed, output.Playing).ShouldBe((0f, 0, true, 1));
        resumed.ShouldBe(0.25f, 0.001f);
    }

    /// <summary>
    /// A stream whose first read was empty still starts: `Voice_Idle` (`0x180058090`) calls `VoiceSE_StartChannel` when the
    /// pad crosses zero, whatever the ring holds, and the mixer's first read of an empty ring starves the channel for the
    /// next `Voice_Idle` to free. Its handle takes reads after it; the control is the fed read heard.
    /// </summary>
    [Test]
    public void PlayStream_AnEmptyFirstRead_StartsAndTakesReads()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        SoundSample empty = new(Rate, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = Array.Empty<short>() };

        int voice = output.PlayStream(empty, 1f, 0f, 1f, entity: 3, channel: 8, default);
        bool fed = output.Feed(voice, Constant(8192));
        float heard = Peak(output.Render(Frames / 2));

        (voice > 0, fed, output.Playing).ShouldBe((true, true, 1));
        heard.ShouldBe(0.25f, 0.001f);
    }

    /// <summary>
    /// A voice channel that starts on nothing starts on the device: its rate comes from the init, as the engine's source
    /// takes it (FUN_18005a750). The control: a sound that does not stream, with no samples, is refused.
    /// </summary>
    [Test]
    public void PlayStream_AVoiceChannelStartingOnNothing_StartsOnTheDevice()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        VoiceChannels channels = new(_ => new SilentDecoder());
        channels.Init(new SceneVoiceInit(0, "steam", 4, null));
        channels.Add(3, proximity: false, new byte[] { 1, 2, 3, 4, 5 }, scale: 1f);
        channels.Idle(VoiceChannels.PadSeconds).ShouldHaveSingleItem("the control: it started");
        SoundSample empty = new(channels.RateOf(0), 1, ReadOnlyMemory<float>.Empty) { Pcm16 = Array.Empty<short>() };

        int refused = output.Play(empty, 1f, 0f, 1f, entity: 3, channel: 9);
        int voice = output.PlayStream(empty, 1f, 0f, 1f, entity: 3, channel: 8, default);

        (refused, voice > 0, output.Playing).ShouldBe((0, true, 1));
    }

    /// <summary>
    /// A stream at a rate of 0 holds its channel, silent: `S_StartDynamicSound` (`0x18002dd10`) takes the channel before it
    /// loads the source, a rate it does not expect is only a warning, and the mixer's step of 0 reads nothing after its
    /// first paint. Its first samples are not heard, nothing reclaims it, and it ends when silenced. The control: a sound
    /// that does not stream at rate 0 is refused.
    /// </summary>
    [Test]
    public void PlayStream_ARateOfZero_HoldsASilentChannel()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        SoundSample first = new(0, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = Constant(8192) };

        int refused = output.Play(first, 1f, 0f, 1f, entity: 3, channel: 9);
        int voice = output.PlayStream(first, 1f, 0f, 1f, entity: 3, channel: 8, default);
        bool fed = output.Feed(voice, ReadOnlyMemory<short>.Empty);
        float heard = Peak(output.Render(2 * Frames));
        int reclaimed = output.Reclaim();
        int held = output.Playing;
        int stopped = ((IAudioSink)output).Silence(3, 8, first);

        (refused, voice > 0, fed, heard, reclaimed, held).ShouldBe((0, true, true, 0f, 0, 1));
        (stopped, output.Playing).ShouldBe((voice, 0));
    }

    private sealed class SilentDecoder : IVoiceStreamDecoder
    {
        public int Decode(ReadOnlySpan<byte> body, Span<short> into) => 0;

        public void Dispose()
        {
            // Holds nothing.
        }
    }

    private static float Peak(float[] mix) => mix.Max(MathF.Abs);

    /// <summary>A stream silenced is gone: its handle takes no more reads.</summary>
    [Test]
    public void Feed_AfterTheStreamIsSilenced_IsRefused()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        SoundSample first = First(8192);
        int voice = output.PlayStream(first, 1f, 0f, 1f, entity: 3, channel: 8, default);

        int stopped = ((IAudioSink)output).Silence(3, 8, first);

        (stopped, output.Feed(voice, Constant(8192)), output.Playing).ShouldBe((voice, false, 0));
    }
}
