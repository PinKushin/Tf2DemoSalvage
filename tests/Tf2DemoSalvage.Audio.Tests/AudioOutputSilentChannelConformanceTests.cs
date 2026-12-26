using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>A channel at zero volume: which one stands, which plays on unheard, and which is freed (B1023, B1021).</summary>
/// <remarks>
/// engine.dll of 2026-12-23, the channel list each paint makes (<c>0x180040fb5-0x180041007</c>), read in disassembly. The source's
/// functions are named by its classes' own tables, found through their type names:
/// <code>
/// silent = every speaker volume and every speaker's target ≤ 0     FUN_180021480( channel, 0 )
/// silent, source IsLooped (vtable +0x58)                            left out of the list: not mixed, not advanced
/// silent, dry (bit 2 of +0x13c, a `#` name)                         the same
/// silent, GetSentence() null (vtable +0x88)                         S_FreeChannel, and left out
/// silent, one with a sentence                                       mixed
/// </code>
/// GetSentence is null for a player's voice chat (<c>CAudioSourceVoice</c>) and a streamed MP3, and for any other wave the sentence its
/// file holds, when valid. A start has another rule (<c>S_StartDynamicSound</c>, 0x18002e6e0 in build 1007): freed when silent unless it
/// loops, has a sentence or streams (+0x68), a static one not being asked.
/// </remarks>
[NonParallelizable]
public sealed class AudioOutputSilentChannelConformanceTests
{
    private const int Weapon = 1;
    private const float Frame = 1f / 30f;

    private static SoundSample Tone(bool loops = false, string key = "tone") =>
        AudioOutputDeviceTests.Tone(44100) with { Key = key, Loops = loops };

    private static int Heard(AudioOutput output, SoundSample sample)
    {
        int voice = output.Play(sample, 1f, 1f, gain: 1f, entity: Weapon, channel: Weapon);
        output.Update(default, Frame);
        _ = output.Render(1024);

        return voice;
    }

    /// <summary>Down to nothing: the ramp is at most 20 of 255 a frame (B724), and the channel is mixed until it is over.</summary>
    private static void Hush(AudioOutput output, int voice)
    {
        output.SetVoiceGain(voice, 0f);

        for (int frame = 0; frame < 20; frame++)
        {
            output.Update(default, Frame);
        }
    }

    [Test]
    public void Update_ALoopStartedSilent_BeginsAtItsFirstSampleWhenHeard()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int loop = output.Play(Tone(loops: true), 1f, 1f, gain: 0f, entity: Weapon, channel: Weapon);

        output.Update(default, Frame);
        _ = output.Render(3072);
        output.OffsetOf(loop).ShouldBe(0, "not advanced while silent");

        output.SetVoiceGain(loop, 1f).ShouldBeTrue("the channel is held");
        output.Update(default, Frame);
        _ = output.Render(1024);

        output.OffsetOf(loop).ShouldBe(1024);
    }

    [TestCase(true, "tone", TestName = "Update_ALoopTurnedSilent_StandsWhereItWas")]
    [TestCase(false, "#tone", TestName = "Update_ADrySoundTurnedSilent_StandsWhereItWas")]
    public void Update_TurnedSilent_StandsWhereItWas(bool loops, string key)
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int voice = Heard(output, Tone(loops, key));

        Hush(output, voice);
        _ = output.Render(4096);
        output.OffsetOf(voice).ShouldBe(1024);
        _ = output.Reclaim();
        output.Playing.ShouldBe(1);

        output.SetVoiceGain(voice, 1f).ShouldBeTrue();
        output.Update(default, Frame);
        _ = output.Render(1024);
        output.OffsetOf(voice).ShouldBe(2048, "and goes on from there when heard");
    }

    [TestCase(false, TestName = "Update_AOneShotTurnedSilent_IsFreed")]
    [TestCase(true, TestName = "Update_AVoiceSourceWithNoSentenceTurnedSilent_IsFreed")]
    public void Update_TurnedSilent_IsFreed(bool voiceSource)
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int shot = Heard(output, Tone() with { IsVoiceSource = voiceSource });

        output.SetVoiceGain(shot, 1f).ShouldBeTrue("the control: it plays while heard");
        Hush(output, shot);

        output.SetVoiceGain(shot, 1f).ShouldBeFalse("freed, so nothing brings it back");
    }

    [Test]
    public void Update_VoiceChatTurnedSilent_IsFreed()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int voice = output.PlayStream(Tone(), 1f, 1f, 1f, Weapon, SoundScript.VoiceChannel, default);
        output.Update(default, Frame);
        output.SetVoiceGain(voice, 1f).ShouldBeTrue("the control");

        Hush(output, voice);

        output.Feed(voice, default).ShouldBeFalse();
    }

    [Test]
    public void Update_ASoundWithASentenceTurnedSilent_PlaysOn()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int line = Heard(output, Tone() with { HasSentence = true });

        Hush(output, line);
        _ = output.Render(1024);

        output.OffsetOf(line).ShouldBe(2048);
    }

    [Test]
    public void PlayStream_Silent_Starts()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();

        output.PlayStream(Tone(), 1f, 1f, 0f, Weapon, SoundScript.VoiceChannel, default).ShouldNotBe(0, "a voice's source streams, whatever its name");
    }

    /// <remarks>The start is weighed with its mix applied (0x18002f410 before 0x18002f663): a freeze cam's 1% of a fifth rounds to nothing.</remarks>
    [TestCase("FreezeCam_Only", StartRefusal.Silent)]
    [TestCase("Default_Mix", StartRefusal.None)]
    public void Play_AShotItsMixAloneSilences_IsRefused(string mix, StartRefusal expected)
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        output.Mixer = SoundMixerConformanceTests.Mixer();
        output.Mixer.Choose(mix);

        output.Play(
            Tone(key: "doors/a.wav"), 1f, 1f, gain: 0.2f, entity: Weapon, channel: Weapon,
            place: new SoundPlace(null, default, FromLocalPlayer: false) { Mix = new MixSource("doors/a.wav", null, 75) });

        output.Refusal.ShouldBe(expected);
    }

    /// <remarks>
    /// `snd_defer_trace` (0x18002aa90, B1039): the first spatialise has not asked what stands between, so the wall alone refuses nothing;
    /// what plays has the wall's share at once.
    /// </remarks>
    [TestCase(0.008f, StartRefusal.None, 0f)]
    [TestCase(1f, StartRefusal.None, 0.2f)]
    [TestCase(0f, StartRefusal.Silent, 0f)]
    public void Play_AShotBehindAWall_IsWeighedWithoutTheWallAndHeardWithIt(float gain, StartRefusal expected, float heard)
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();

        int voice = output.Play(
            Tone(), 1f, 1f, gain, entity: Weapon, channel: Weapon,
            place: new SoundPlace(null, default, FromLocalPlayer: false) { Walls = 0.2f });

        output.Refusal.ShouldBe(expected);

        if (expected == StartRefusal.None)
        {
            output.GainOf(voice).ShouldBe(heard, 0.000001f);
        }
    }

    [TestCase("tone", false, false, 0)]
    [TestCase("#tone", false, false, 0)]
    [TestCase("*tone", false, false, 1)]
    [TestCase("tone", true, false, 1)]
    [TestCase("tone", false, true, 1)]
    public void Play_Silent_TakesItsChannelWhetherOrNotItStarts(string key, bool loops, bool sentence, int playing)
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int was = Heard(output, Tone(key: "was"));

        int voice = output.Play(Tone(loops, key) with { HasSentence = sentence }, 1f, 1f, gain: 0f, entity: Weapon, channel: Weapon);

        output.Refusal.ShouldBe(playing == 0 ? StartRefusal.Silent : StartRefusal.None);
        (voice != 0).ShouldBe(playing == 1);
        output.Playing.ShouldBe(playing);
        output.SetVoiceGain(was, 1f).ShouldBeFalse("the pick took its channel first");
    }

    [Test]
    public void Play_ASilentStaticSound_StartsAndIsFreedByThePaint()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();

        output.Play(Tone(), 1f, 1f, gain: 0f, entity: Weapon, channel: SoundScript.StaticChannel).ShouldNotBe(0);
        output.Update(default, Frame);

        output.Playing.ShouldBe(0);
    }

    [Test]
    public void Update_ASilentLoopWhoseDelayIsOver_StandsAtItsFirstSample()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int loop = output.Play(
            Tone(loops: true), 1f, 1f, gain: 0f, entity: Weapon, channel: Weapon, place: new SoundPlace(null, (0f, 0f, 0f), false) { Delay = 0.01f });

        // Its 441 samples run out inside a frame, before any paint has listed it.
        _ = output.Render(1024);
        _ = output.Reclaim();
        _ = output.Render(1024);
        output.OffsetOf(loop).ShouldBe(0);

        output.SetVoiceGain(loop, 1f);
        output.Update(default, Frame);
        _ = output.Render(1024);
        output.OffsetOf(loop).ShouldBe(1024);
    }

    [Test]
    public void Update_ASilentLoopWithADelay_WaitsTheWholeOfItOnceHeard()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int loop = output.Play(
            Tone(loops: true), 1f, 1f, gain: 0f, entity: Weapon, channel: Weapon, place: new SoundPlace(null, (0f, 0f, 0f), false) { Delay = 0.1f });
        output.StartsAt(loop).ShouldBe(4410);

        _ = output.Render(1024);
        output.Update(default, Frame);
        output.StartsAt(loop).ShouldBe(4410 + 1024, "the mixer counts the delay, and it mixed none of this");

        output.SetVoiceGain(loop, 1f);
        output.Update(default, Frame);
        _ = output.Render(1024);
        output.Update(default, Frame);
        output.StartsAt(loop).ShouldBe(4410 + 1024, "heard, it counts down");
    }

    [Test]
    public void OpenMovie_WithALoopStandingSilent_StandsItThereToo()
    {
        using AudioOutput speakers = AudioOutputDeviceTests.OpenLoopback();
        int loop = Heard(speakers, Tone(loops: true));
        Hush(speakers, loop);

        using AudioOutput movie = AudioOutput.OpenMovie(speakers, 44100, NullLogger.Instance).ShouldNotBeNull();
        movie.Update(default, Frame);
        _ = movie.Render(4096);
        movie.OffsetOf(loop).ShouldBe(1024);

        movie.SetVoiceGain(loop, 1f);
        movie.Update(default, Frame);
        _ = movie.Render(1024);
        movie.OffsetOf(loop).ShouldBe(2048);
    }
}
