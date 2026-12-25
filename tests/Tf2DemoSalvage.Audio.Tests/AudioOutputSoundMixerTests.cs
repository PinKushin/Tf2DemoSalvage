using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>What the device plays under TF2's mix groups (B1019), read back from it: a loopback, so no sound card.</summary>
[TestFixture]
public sealed class AudioOutputSoundMixerTests
{
    private const float Frame = 0.07f;

    /// <summary>What a gain of <paramref name="gain"/> comes to at the device: an integer of 255 (B724).</summary>
    private static float Device(float gain) => (int)(gain * 255f) / 255f;

    private static SoundSample Hum() => new(44100, 1, new float[44100]) { Loops = true };

    private static int Play(AudioOutput output, string name, int channel = 1, float gain = 1f) =>
        output.Play(
            Hum(), 1f, 1f, gain, entity: 7, channel: channel,
            place: new SoundPlace(null, default, FromLocalPlayer: false) { Mix = new MixSource(name, "CTFPlayer", 75) });

    [Test]
    public void Play_ASoundOfAGroup_StartsAtTheGroupsMix()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        output.Mixer = SoundMixerConformanceTests.Mixer();

        output.GainOf(Play(output, "impact_bullet.wav")).ShouldBe(Device(0.67f), 1e-5f);
        output.GainOf(Play(output, "doors/a.wav", channel: 2, gain: 0.5f)).ShouldBe(Device(0.36f), 1e-5f);
    }

    [Test]
    public void Play_WithNoMixer_IsTheSoundsOwnGain()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();

        output.GainOf(Play(output, "impact_bullet.wav")).ShouldBe(1f, 1e-5f);
    }

    /// <summary>
    /// The mix is under the channel's ramp (B724), and `S_Update` spatialises before its paint reads `snd_soundmixer`: the
    /// frame that changes it still plays the last, the next moves at most 20 of 255.
    /// </summary>
    [Test]
    public void Update_WhenTheMixerChanges_RampsFromTheNextFrame()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        output.Mixer = SoundMixerConformanceTests.Mixer();
        int voice = Play(output, "doors/a.wav");
        output.Update(SpeechDucking.Engine, Frame);

        output.Mixer.Asked = "FreezeCam_Only";
        output.Update(SpeechDucking.Engine, Frame);
        output.GainOf(voice).ShouldBe(183f / 255f, 1e-5f, "the paint chose it after this frame's channels were spatialised");

        output.Update(SpeechDucking.Engine, Frame);
        output.GainOf(voice).ShouldBe(163f / 255f, 1e-5f);

        for (int frame = 0; frame < 20; frame++)
        {
            output.Update(SpeechDucking.Engine, Frame);
        }

        output.GainOf(voice).ShouldBe(Device(0.01f), 1e-5f);
    }

    /// <summary>A voice line ducks a room's hum through the device: the groups' ducking measures what the channels play at.</summary>
    [Test]
    public void Update_WhileAVoiceLinePlays_DucksTheAmbience()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        output.Mixer = SoundMixerConformanceTests.Mixer();
        int hum = Play(output, "ambient/hum.wav");
        _ = Play(output, "vo/hello.mp3", channel: 2);

        for (int frame = 0; frame < 40; frame++)
        {
            output.Update(SpeechDucking.Engine, 0.1f);
        }

        output.GainOf(hum).ShouldBe(Device(0.72f * 0.6f), 1e-5f);

        output.Mixer.Asked = "No_All";
        ((IAudioSink)output).SilenceAll();
        output.GainOf(Play(output, "ambient/hum.wav")).ShouldBe(1f, 1e-5f, "a reload plays under its own mix at once, with nothing ducking it");
    }

    /// <summary>
    /// **A soundscape left behind falls silent on the device, its first loop included** (B1019): the mixer numbered its loops
    /// from 0, which `AudioOutput.Stop` takes as `CHAN_AUTO` and refuses, so the first loop a session started played on for
    /// good. A frame longer than the fade left it at full: `Gorge.Outside`'s birds all through a spawn room's clip.
    /// </summary>
    /// <param name="frame">A frame's length: many to a fade of 3 seconds, or one past it.</param>
    [TestCase(0.05)]
    [TestCase(4.0)]
    public void Update_LeavingASoundscape_StopsItsFirstLoopOnTheDevice(double frame)
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        SoundscapeSystem system = new(new ActiveLoops(), static name => Hum() with { Key = name }, NullLogger.Instance)
        {
            Catalog = SoundscapeCatalog.ForSoundscapes([Room("outside", "ambient/birds.wav"), Room("inside", "ambient/room.wav")]),
        };

        double now = 0;
        Listen(0);
        output.Playing.ShouldBe(1, "the control: the first soundscape's loop");
        Listen(1);
        output.Playing.ShouldBe(1, "only the second's");

        void Listen(int soundscape)
        {
            for (double until = now + 8; now < until; now += frame)
            {
                system.Update(
                    output, default, (0f, -1f, 0f), now,
                    new Core.Scene.SceneSoundscape(soundscape, 0, new (float X, float Y, float Z)?[8], EntityIndex: 20 + soundscape));
            }
        }

        static Soundscape Room(string name, string wave) => new(
            name, 1,
            [new SoundscapeSound(wave, new Core.Primitives.Interval(0.75f, 0f), new Core.Primitives.Interval(100f, 0f), null, SoundscapeLevel.Normal)],
            []);
    }

    /// <summary>One mixer: a voice moved to a movie's output keeps its groups, and so does what it is ducked by.</summary>
    [Test]
    public void OpenMovie_WithAMixer_CarriesEachVoicesGroups()
    {
        using AudioOutput playing = AudioOutputDeviceTests.OpenLoopback();
        playing.Mixer = SoundMixerConformanceTests.Mixer();
        int voice = Play(playing, "vo/hello.mp3");
        playing.Update(SpeechDucking.Engine, Frame);

        using AudioOutput movie = AudioOutput.OpenMovie(playing, 44100, NullLogger.Instance).ShouldNotBeNull();
        movie.GainOf(voice).ShouldBe(Device(0.72f), 1e-5f);

        movie.Mixer.ShouldNotBeNull().Asked ="FreezeCam_Only";
        movie.Update(SpeechDucking.Engine, Frame);
        movie.Update(SpeechDucking.Engine, Frame);
        movie.GainOf(voice).ShouldBe(Device(0.72f), 1e-5f, "Dialog keeps 0.72 in the freeze cam; All alone would fall");
    }
}
