using System;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// A movie records the mixer that is already playing (finding 122): what sounds when it starts goes on into the file from
/// where it had got to, and out of the speakers again when it ends.
/// </summary>
/// <remarks>Every output here is a loopback, so each mix is read rather than heard.</remarks>
[TestFixture]
public sealed class AudioOutputMovieTests
{
    private const int Rate = 44100;

    /// <summary>A tone whose pitch climbs, so a wrong place in it is a different mix.</summary>
    private static SoundSample Climb()
    {
        float[] samples = new float[Rate];

        for (int at = 0; at < samples.Length; at++)
        {
            samples[at] = MathF.Sin(at * at * 0.000002f) * 0.25f;
        }

        return new SoundSample(Rate, 1, samples);
    }

    private static double Apart(float[] one, float[] other) =>
        one.Zip(other, static (a, b) => Math.Abs(a - b)).Skip(2048).Max();

    [Test]
    public void OpenMovie_WithASoundPlaying_MixesItOnFromWhereItWas()
    {
        float[] expected;

        using (AudioOutput uncut = AudioOutputDeviceTests.OpenLoopback())
        {
            uncut.Play(Climb(), 1f, 0.5f, entity: 1, channel: 1).ShouldNotBe(0);
            _ = uncut.Render(9000);
            expected = uncut.Render(8192);
        }

        using AudioOutput playing = AudioOutputDeviceTests.OpenLoopback();
        int voice = playing.Play(Climb(), 1f, 0.5f, entity: 1, channel: 1);
        _ = playing.Render(9000);

        using AudioOutput movie = AudioOutput.OpenMovie(playing, Rate, NullLogger.Instance).ShouldNotBeNull();

        playing.Playing.ShouldBe(0, "one mixer: the speakers fall silent");
        movie.Voices.ShouldBe([voice], "the handle its starter holds still names it");

        float[] mix = movie.Render(8192);
        AudioOutputDeviceTests.Level(mix).ShouldBeGreaterThan(0.02, "the control: something sounds");
        Apart(mix, expected).ShouldBeLessThan(0.005);
    }

    [Test]
    public void EndMovie_WithASoundPlaying_HandsItBackFromWhereItWas()
    {
        float[] expected;

        using (AudioOutput uncut = AudioOutputDeviceTests.OpenLoopback())
        {
            uncut.Play(Climb(), 1f, 1f, entity: 1, channel: 1).ShouldNotBe(0);
            _ = uncut.Render(9000);
            expected = uncut.Render(8192);
        }

        using AudioOutput speakers = AudioOutputDeviceTests.OpenLoopback();
        AudioOutput movie = AudioOutput.OpenMovie(speakers, Rate, NullLogger.Instance).ShouldNotBeNull();
        int voice = movie.Play(Climb(), 1f, 1f, entity: 1, channel: 1);
        _ = movie.Render(9000);

        movie.EndMovie(speakers);

        speakers.Voices.ShouldBe([voice]);
        Apart(speakers.Render(8192), expected).ShouldBeLessThan(0.005);
        speakers.SetVoiceGain(voice, 0f).ShouldBeTrue("its context is current again");
    }

    /// <summary>The climbing tone as a voice chat line: its first tenth of a second started, the rest fed behind it.</summary>
    private static int Speak(AudioOutput output)
    {
        short[] line = [.. Climb().Samples.ToArray().Select(static value => (short)(value * 32767f))];
        int voice = output.PlayStream(
            new SoundSample(Rate, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = line.AsMemory(0, 4410) },
            1f, 1f, 1f, entity: 3, channel: 0, new SoundPlace(null, default, false));
        voice.ShouldNotBe(0);

        for (int at = 4410; at < line.Length; at += 4410)
        {
            output.Feed(voice, line.AsMemory(at, 4410)).ShouldBeTrue();
        }

        return voice;
    }

    /// <remarks>9,000 frames in, two of its ten pieces are played and the third is part way.</remarks>
    [Test]
    public void OpenMovie_WithAVoiceLineBeingSpoken_MixesItOnFromWhereItWas()
    {
        float[] expected;

        using (AudioOutput uncut = AudioOutputDeviceTests.OpenLoopback())
        {
            Speak(uncut);
            _ = uncut.Render(9000);
            expected = uncut.Render(16384);
        }

        using AudioOutput playing = AudioOutputDeviceTests.OpenLoopback();
        int voice = Speak(playing);
        _ = playing.Render(9000);

        using AudioOutput movie = AudioOutput.OpenMovie(playing, Rate, NullLogger.Instance).ShouldNotBeNull();

        float[] mix = movie.Render(16384);
        AudioOutputDeviceTests.Level(mix).ShouldBeGreaterThan(0.02, "the control: something sounds");
        Apart(mix, expected).ShouldBeLessThan(0.005);
        movie.Feed(voice, new short[441]).ShouldBeTrue("its speaker goes on feeding it");
    }

    [Test]
    public void OpenMovie_WithAVoiceLinePlayedOut_StillTakesItsNextWords()
    {
        using AudioOutput playing = AudioOutputDeviceTests.OpenLoopback();
        int voice = Speak(playing);
        _ = playing.Render(Rate + 4096);

        using AudioOutput movie = AudioOutput.OpenMovie(playing, Rate, NullLogger.Instance).ShouldNotBeNull();
        movie.Feed(voice, new ReadOnlyMemory<short>([.. Enumerable.Repeat((short)8000, 8820)])).ShouldBeTrue();

        AudioOutputDeviceTests.Level(movie.Render(8192)).ShouldBeGreaterThan(0.02);
    }

    [Test]
    public void OpenMovie_WithASoundWaitingToStart_KeepsTheRestOfTheWait()
    {
        using AudioOutput playing = AudioOutputDeviceTests.OpenLoopback();
        int voice = playing.Play(
            Climb(), 1f, 1f, 1f, 1f, entity: 1, channel: 1, new SoundPlace(null, default, false, Delay: 0.2f));
        _ = playing.Render(4410);

        using AudioOutput movie = AudioOutput.OpenMovie(playing, Rate, NullLogger.Instance).ShouldNotBeNull();

        movie.StartsAt(voice).ShouldBe(4410, "a tenth of a second is left of two");
    }

    [Test]
    public void OpenMovie_WithADynamicChannelTaken_StillReplacesItsSound()
    {
        using AudioOutput playing = AudioOutputDeviceTests.OpenLoopback();
        int first = playing.Play(Climb(), 1f, 1f, entity: 1, channel: 1);

        using AudioOutput movie = AudioOutput.OpenMovie(playing, Rate, NullLogger.Instance).ShouldNotBeNull();
        int second = movie.Play(AudioOutputDeviceTests.Tone(), 1f, 1f, entity: 1, channel: 1);

        second.ShouldNotBe(first);
        movie.Voices.ShouldBe([second]);
    }

    /// <summary>
    /// A sound at full volume is mixed at its own level, an ear apart: the engine's paint adds a channel's samples times
    /// its speaker volume, and nothing else scales them.
    /// </summary>
    [TestCase(1f, 0f)]
    [TestCase(0f, 1f)]
    [TestCase(1f, 1f)]
    [TestCase(0.5f, 0.25f)]
    public void Render_AToneAtAVolumeAnEar_IsTheTonesLevelTimesEach(float left, float right)
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        output.Play(AudioOutputDeviceTests.Tone(frames: Rate), left, right, entity: 1, channel: 1);

        float[] mix = output.Render(16384);

        mix.Where(static (_, at) => at > 4096 && at % 2 == 0).Max().ShouldBe(0.25f * left, 0.003);
        mix.Where(static (_, at) => at > 4096 && at % 2 == 1).Max().ShouldBe(0.25f * right, 0.003);
    }

    [Test]
    public void OpenMovie_WithNoSpeakers_StillMixes()
    {
        if (AudioOutput.OpenMovie(null, Rate, NullLogger.Instance) is not { } movie)
        {
            Assert.Ignore("this OpenAL has no loopback device");
            return;
        }

        movie.Play(AudioOutputDeviceTests.Tone(), 1f, 1f, entity: 1, channel: 1).ShouldNotBe(0);
        AudioOutputDeviceTests.Level(movie.Render(8192)).ShouldBeGreaterThan(0.02);
        movie.EndMovie(null);
    }
}
