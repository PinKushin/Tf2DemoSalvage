using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>A channel at zero volume: a loop stands where it is, and anything else but a voice is freed (B1023).</summary>
/// <remarks>
/// engine.dll of 2026-12-23, the channel list each paint makes (<c>0x180040fb5-0x180041007</c>), read in disassembly:
/// <code>
/// silent = every speaker volume and every speaker's target ≤ 0     FUN_180021480( channel, 0 )
/// silent, source IsLooped (vtable +0x58)                            left out of the list: not mixed, not advanced
/// silent, dry (bit 2 of +0x13c)                                     the same
/// silent, not a voice source (vtable +0x88)                         S_FreeChannel, and left out
/// silent, a voice source                                            mixed
/// </code>
/// </remarks>
[NonParallelizable]
public sealed class AudioOutputSilentChannelConformanceTests
{
    private const int Weapon = 1;
    private const float Frame = 1f / 30f;

    private static SoundSample Tone(bool loops) => AudioOutputDeviceTests.Tone(44100) with { Key = "tone", Loops = loops };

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

    [Test]
    public void Update_ALoopTurnedSilent_StandsWhereItWas()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int loop = output.Play(Tone(loops: true), 1f, 1f, gain: 1f, entity: Weapon, channel: Weapon);
        output.Update(default, Frame);
        _ = output.Render(1024);

        output.SetVoiceGain(loop, 0f);

        // The ramp down is at most 20 of 255 a frame (B724), and the channel is mixed until it is over.
        for (int frame = 0; frame < 20; frame++)
        {
            output.Update(default, Frame);
        }

        _ = output.Render(4096);
        output.OffsetOf(loop).ShouldBe(1024);
        _ = output.Reclaim();
        output.Playing.ShouldBe(1);
    }

    [Test]
    public void Update_AOneShotAtNoVolume_IsFreed()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int shot = output.Play(Tone(loops: false), 1f, 1f, gain: 0f, entity: Weapon, channel: Weapon);
        int heard = output.Play(Tone(loops: false), 1f, 1f, gain: 1f, entity: Weapon + 1, channel: Weapon);

        output.Update(default, Frame);

        output.SetVoiceGain(shot, 1f).ShouldBeFalse("freed, so nothing brings it back");
        output.SetVoiceGain(heard, 1f).ShouldBeTrue("the control");
    }

    [Test]
    public void Update_AVoiceSourceAtNoVolume_PlaysOn()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int voice = output.Play(
            Tone(loops: false) with { IsVoiceSource = true }, 1f, 1f, gain: 0f, entity: Weapon, channel: Weapon);

        output.Update(default, Frame);
        _ = output.Render(1024);

        output.OffsetOf(voice).ShouldBe(1024);
    }

    [Test]
    public void Update_ASilentLoopWithADelay_DoesNotBeginBeforeIt()
    {
        using AudioOutput output = AudioOutputDeviceTests.OpenLoopback();
        int loop = output.Play(
            Tone(loops: true), 1f, 1f, gain: 1f, entity: Weapon, channel: Weapon, place: new SoundPlace(null, (0f, 0f, 0f), false) { Delay = 0.1f });

        output.Update(default, Frame);
        _ = output.Render(1024);

        output.OffsetOf(loop).ShouldBe(0);
    }
}
