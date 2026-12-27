using System;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// A channel's speaker volume as engine.dll sets and ramps it each time the channel is spatialised (B724).
/// </summary>
/// <remarks>
/// Read in disassembly, x64 <c>engine.dll</c> build 11191711. <c>SND_Spatialize</c> (<c>FUN_180029440</c>) calls, per
/// channel per <c>S_Update</c> (<c>0x180030cf2</c>; every channel every frame with <c>snd_spatialize_roundrobin</c> "0"):
/// <code>
/// FUN_1800214a0  per speaker: v &lt; 2.0 (0x1803613c8) → v + (v − 2); max 0, min 255; cvttss2si; clamp 0..255 → target
///                (+0x48). Bit 7 of +0x13c set, or |target − current| &lt; 5.0 (double, 0x1803613d8): current = target,
///                increment (+0x78) = 0. Else increment = (float)(frametime × (target − current) × 14.285714285714286
///                (double, 0x1803613e8)), max −20, min 20. frametime is the sound services' +0x30 (0x180018f10), the
///                member SetSoundFrametime (0x180018eb0) sets to the REAL frame time unless a movie is recording.
/// FUN_180021670  per speaker with a nonzero increment: current += increment; at or past target, current = target and
///                the increment 0.
/// </code>
/// Bit 7 of <c>+0x13c</c> is set only by the channel's activation (<c>FUN_18002a3e0</c>, from both sound starts) and
/// cleared at the end of a spatialisation in game (<c>0x18002a337</c>), so a new channel's first volume is its target and
/// every later change ramps, a <c>SND_CHANGE_VOL</c> included. The paint reads the float current (<c>FUN_180021270</c>).
/// </remarks>
public sealed class SpeakerVolumeConformanceTests
{
    /// <summary>70 ms, where the ramp's rate is the whole difference a frame (0.07 × 14.2857 = 1), so the clamp decides.</summary>
    private const float SeventyMs = 0.07f;

    /// <summary>7/128 s, where the rate is 0.78125 of the difference exactly.</summary>
    private const float SevenOver128 = 0.0546875f;

    [TestCase(1.5f, 1)]
    [TestCase(1f, 0)]
    [TestCase(1.25f, 0)]
    [TestCase(0.9f, 0)]
    [TestCase(1.99f, 1)]
    [TestCase(2f, 2)]
    [TestCase(2.5f, 2)]
    [TestCase(127.5f, 127)]
    [TestCase(255f, 255)]
    [TestCase(300f, 255)]
    [TestCase(-4f, 0)]
    public void Quantize_ASpeakerVolume_IsTheEnginesInteger(float volume, int expected)
    {
        // Below 2 the volume is 2v − 2, so 1.5 is 1, 1 is 0, and 1.99 is 1.98; truncated, never rounded.
        SpeakerVolume.Quantize(volume).ShouldBe(expected);
    }

    /// <remarks>`cvttss2si( fvol * 255 )`, and 255 at most (engine.dll of 2026-12-23, `0x18002eed6-0x18002ef04`, B1023).</remarks>
    [TestCase(1f, 255)]
    [TestCase(1.5f, 255)]
    [TestCase(0.5f, 127)]
    [TestCase(0.0095f, 2)]
    [TestCase(0.0039f, 0)]
    [TestCase(0f, 0)]
    public void Master_AVolume_IsAWholeNumberOf255ths(float volume, int parts) => SpeakerVolume.Master(volume).ShouldBe(parts / 255f);

    [Test]
    public void Step_ANewChannel_StartsAtItsTarget()
    {
        SpeakerVolume volume = new();

        volume.Aim(200f);
        volume.Current.ShouldBe(200f, "the activation's first pass sets the volume, it does not ramp from 0");

        volume.Step(SeventyMs);
        volume.Current.ShouldBe(200f);
    }

    [Test]
    public void Step_AChangeOf200_ClimbsExactly20AFrameAndLandsOnTheTarget()
    {
        SpeakerVolume volume = Settled(50f);

        volume.Aim(250f);
        volume.Current.ShouldBe(50f, "a change after the first pass waits for the frame's spatialisation");

        float[] expected = [70f, 90f, 110f, 130f, 150f, 170f, 190f, 210f, 230f, 250f, 250f];

        foreach (float current in expected)
        {
            volume.Step(SeventyMs);
            volume.Current.ShouldBe(current);
        }
    }

    [Test]
    public void Step_AChangeDownward_FallsExactly20AFrame()
    {
        SpeakerVolume volume = Settled(250f);

        volume.Aim(190f);

        float[] expected = [230f, 210f, 190f, 190f];

        foreach (float current in expected)
        {
            volume.Step(SeventyMs);
            volume.Current.ShouldBe(current);
        }
    }

    [Test]
    public void Step_ARampFrom0To64_ClampsThenFollowsTheDifferenceThenSnapsUnder5()
    {
        // At 7/128 s the increment is 0.78125 × the difference: 64 → 50 clamped to 20; 44 → 34.375, 20; 24 → 18.75;
        // 5.25 → 4.1015625, not under 5 so still a step; 1.1484375 is under 5 and snaps.
        SpeakerVolume volume = Settled(0f);

        volume.Aim(64f);

        float[] expected = [20f, 40f, 58.75f, 62.8515625f, 64f];

        foreach (float current in expected)
        {
            volume.Step(SevenOver128);
            volume.Current.ShouldBe(current);
        }
    }

    [TestCase(104f, 104f)]
    [TestCase(96f, 96f)]
    [TestCase(105f, 103.90625f)]
    [TestCase(95f, 96.09375f)]
    public void Step_AChangeUnder5_SnapsAndOf5Ramps(float target, float afterOneFrame)
    {
        SpeakerVolume volume = Settled(100f);

        volume.Aim(target);
        volume.Step(SevenOver128);

        volume.Current.ShouldBe(afterOneFrame);
    }

    [Test]
    public void Step_AFrameLongerThan70Ms_LandsOnTheTargetNeverPast()
    {
        // 0.25 × 8 × 14.2857 = 28.6, clamped to 20, which passes 108: the step clamps at the target.
        SpeakerVolume volume = Settled(100f);

        volume.Aim(108f);
        volume.Step(0.25f);

        volume.Current.ShouldBe(108f);
    }

    [Test]
    public void Step_AZeroFrameTime_HoldsTheVolume()
    {
        // A paused frame: the increment is 0, which FUN_180021670 skips.
        SpeakerVolume volume = Settled(0f);

        volume.Aim(200f);
        volume.Step(0f);

        volume.Current.ShouldBe(0f);
    }

    [TestCase(100f, 200f, 200f)]
    [TestCase(200f, 100f, 100f)]
    public void Step_ANegativeFrameTime_StepsAwayAndSoLandsOnTheTarget(float from, float to, float expected)
    {
        // −0.07 × 100 × 14.2857 = −100, clamped to −20: a step AWAY from a target above. FUN_180021670 tests a negative
        // increment against "at or below the target", which 80 is, so it lands; mirrored for a target below.
        SpeakerVolume volume = Settled(from);

        volume.Aim(to);
        volume.Step(-SeventyMs);

        volume.Current.ShouldBe(expected);
    }

    [TestCase(100f, 200f, 200f)]
    [TestCase(200f, 100f, 180f)]
    public void Step_ANaNFrameTime_IsAStepOfMinus20AsMaxssMakesIt(float from, float to, float expected)
    {
        // `maxss xmm3, −20` answers its second operand when the first is NaN, and `minss xmm3, 20` keeps −20: the
        // increment is −20 (0x1800215f2-0x1800215fb). Toward a target above that lands (80 is below 200); toward one
        // below it is an ordinary step, 200 to 180. The volume never becomes NaN.
        SpeakerVolume volume = Settled(from);

        volume.Aim(to);
        volume.Step(float.NaN);

        volume.Current.ShouldBe(expected);
    }

    [Test]
    public void Quantize_NaN_IsZeroAsMaxssMakesIt()
    {
        // `maxss xmm0, 0` (0x18002156f) answers 0 for NaN, then `minss 255`, then the truncation.
        SpeakerVolume.Quantize(float.NaN).ShouldBe(0);
    }

    [Test]
    public void Aim_AVolumeUnder2_TargetsTheMappedInteger()
    {
        SpeakerVolume volume = Settled(0f);

        volume.Aim(1.5f);

        volume.Target.ShouldBe(1);
    }

    /// <summary>
    /// **TF2's own two numbers for a shot, at five places** (B1053): `snd_show 1` prints each channel's volumes as it plays, and `cl_showpos 1` where the ears
    /// are. A flare gun of 94 dB fired at 224 -528 -191.875 in `b1023pyrostv.dem` on `itemtest`, two speakers: from the open, then from the closed room, where
    /// all of its edges are behind the wall. The distance's gain, the wall's, the mix group's 0.72 and each ear's share, made whole as the engine makes them.
    /// </summary>
    /// <remarks>
    /// TF2 of 2026-12-23, played live on 2026-12-27. Ours are the distance's gain, the pan and the rounding; how many edges are hidden, what each costs and
    /// the 0.72 are given here, their own tests being `SoundObscurance`'s and the mixer's.
    /// </remarks>
    [TestCase(0f, 0f, 0f, -28.41f, 0, 17, 177)]
    [TestCase(665.28f, -272.94f, -127.44f, 0f, 3, 12, 50)]
    [TestCase(716.14f, -272.94f, -138.54f, 0f, 3, 14, 49)]
    [TestCase(746.15f, -272.94f, -138.54f, 0f, 3, 15, 48)]
    [TestCase(796.34f, -289.19f, -124.24f, 0f, 3, 18, 46)]
    public void Quantize_AShotAsLiveTf2PlaysIt_IsTf2sOwnVolumes(float x, float y, float z, float yaw, int edges, int left, int right)
    {
        (float X, float Y, float Z) shot = (224f, -528f, -191.875f);
        (float sine, float cosine) = MathF.SinCos(yaw * MathF.PI / 180f);
        float walls = MathF.Pow(MathF.Pow(10f, -2.7f / 20f), edges);
        (float distance, float l, float r) = SpeakerPan.Spatialize(
            shot, (x, y, z), (sine, -cosine, 0f), mono: 0f, ChannelTraits.None, headphones: false);
        float volume = SoundGain.AtDistance(94, distance) * walls * 0.72f * 255f;

        (SpeakerVolume.Quantize(volume * l), SpeakerVolume.Quantize(volume * r)).ShouldBe((left, right));
    }

    /// <summary>A channel past its first pass, at <paramref name="at"/>.</summary>
    private static SpeakerVolume Settled(float at)
    {
        SpeakerVolume volume = new();
        volume.Aim(at);
        volume.Step(SeventyMs);
        volume.Current.ShouldBe(at, "the control: the first pass set it");

        return volume;
    }
}
