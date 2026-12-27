using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// A movie records the mixer that is already playing (finding 122, D304): what sounds when it starts goes on into the file from
/// where it had got to, and out of the speakers again when it ends.
/// </summary>
/// <remarks>Alone, since one opens the device (<see cref="AudioOutputMixTests"/>).</remarks>
[TestFixture]
[NonParallelizable]
public sealed class AudioOutputMovieTests
{
    [Test]
    public void OpenMovie_WithSpeakers_IsTheOutputThatIsPlaying()
    {
        using AudioOutput playing = AudioOutputDeviceTests.OpenLoopback();
        int voice = playing.Play(AudioOutputDeviceTests.Tone(), 1f, 1f, entity: 1, channel: 1);
        _ = playing.Render(1024);

        AudioOutput movie = AudioOutput.OpenMovie(playing, NullLogger.Instance);

        movie.ShouldBeSameAs(playing, "one mixer");
        movie.OffsetOf(voice).ShouldBe(1024, "from where it was");
    }

    /// <summary>
    /// With a speaker: the movie takes the paint, however many frames pass, and gives it back at its end. The control: before it, a frame
    /// paints for the speaker, and rendering is refused.
    /// </summary>
    [Test]
    public void OpenMovie_OnARealSpeaker_TakesThePaintUntilItEnds()
    {
        if (AudioOutput.TryCreate(NullLogger.Instance) is not { } speakers)
        {
            Assert.Ignore("no audio device on this machine");
            return;
        }

        using (speakers)
        {
            speakers.MasterGain = 0f;
            int voice = speakers.Play(AudioOutputDeviceTests.Tone(44100) with { Loops = true }, 1f, 1f, entity: 1, channel: 1);
            speakers.Update(SpeechDucking.Engine, 0.01f);
            long painted = speakers.Painted;
            painted.ShouldBeGreaterThan(0);
            Should.Throw<InvalidOperationException>(() => speakers.Render(4));

            AudioOutput movie = AudioOutput.OpenMovie(speakers, NullLogger.Instance);
            movie.Update(SpeechDucking.Engine, 0.5f);
            movie.Painted.ShouldBe(painted, "the speaker is painted nothing");
            _ = movie.Render(1000);
            movie.OffsetOf(voice).ShouldBe((int)painted + 1000);

            movie.EndMovie();
            speakers.Update(SpeechDucking.Engine, 0.01f);
            speakers.Painted.ShouldBeGreaterThan(painted + 1000, "the speaker's again");
        }
    }

    /// <summary>A second movie begins with a block of its own, not with what the first left of its last.</summary>
    [Test]
    public void OpenMovie_AfterOneThatEndedInsideABlock_StartsWithItsOwnPaint()
    {
        using AudioOutput playing = AudioOutputDeviceTests.OpenLoopback();
        AudioOutput first = AudioOutput.OpenMovie(playing, NullLogger.Instance);
        _ = first.Play(AudioOutputDeviceTests.Tone(), 1f, 1f, entity: 1, channel: 1);

        // A block is whole fours, so one frame leaves three.
        _ = first.Render(1);
        long painted = first.Painted;
        painted.ShouldBe(4);

        _ = AudioOutput.OpenMovie(playing, NullLogger.Instance).Render(1);

        playing.Painted.ShouldBe(painted + 4);
    }

    /// <summary>A movie's sound is the same with the paint's thread running as without: the thread leaves the paint to it (D304).</summary>
    [Test]
    public void Render_WhileTheThreadRuns_IsTheSameSound()
    {
        Filmed(apart: true).ShouldBe(Filmed(apart: false));

        static float[] Filmed(bool apart)
        {
            if (AudioOutput.TryCreate(NullLogger.Instance) is not { } speakers)
            {
                Assert.Ignore("no audio device on this machine");
                throw new InvalidOperationException("unreachable: Assert.Ignore throws");
            }

            using (speakers)
            {
                speakers.MasterGain = 0.5f;
                speakers.Painting = new SoundPainting(0.1f, apart);
                speakers.Update(SpeechDucking.Engine, 0.01f);
                long before = speakers.Painted;
                SpinWait.SpinUntil(() => speakers.Painted != before, apart ? 20_000 : 100).ShouldBe(apart, "the control: the thread paints until the movie begins");
                AudioOutput movie = AudioOutput.OpenMovie(speakers, NullLogger.Instance);
                movie.Play(AudioOutputDeviceTests.Tone(44100) with { Loops = true }, 1f, 0.5f, entity: 1, channel: 1);
                List<float> sound = [];

                for (int frame = 0; frame < 8; frame++)
                {
                    movie.Update(SpeechDucking.Engine, 1f / 60f);
                    sound.AddRange(movie.Render(735));
                    long painted = movie.Painted;

                    // Some turns of the thread's, 33 ms each: any paint of its own would be missing from the file.
                    SpinWait.SpinUntil(() => movie.Painted != painted, 50).ShouldBeFalse();
                }

                return [.. sound];
            }
        }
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
        output.Play(AudioOutputDeviceTests.Tone(frames: 44100), left, right, entity: 1, channel: 1);

        float[] mix = output.Render(16384);

        mix.Where(static (_, at) => at > 4096 && at % 2 == 0).Max().ShouldBe(0.25f * left, 0.003);
        mix.Where(static (_, at) => at > 4096 && at % 2 == 1).Max().ShouldBe(0.25f * right, 0.003);
    }

    [Test]
    public void OpenMovie_WithNoSpeakers_StillMixesAndClosesAtItsEnd()
    {
        AudioOutput movie = AudioOutput.OpenMovie(null, NullLogger.Instance);

        movie.Play(AudioOutputDeviceTests.Tone(), 1f, 1f, entity: 1, channel: 1).ShouldNotBe(0);
        AudioOutputDeviceTests.Level(movie.Render(8192)).ShouldBeGreaterThan(0.02);
        movie.EndMovie();

        Should.Throw<ObjectDisposedException>(() => movie.Render(4));
    }
}
