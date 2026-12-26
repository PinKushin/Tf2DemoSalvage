using System;

using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>Distance gain, as <c>SND_GetGainFromMult</c> gives it (B1038).</summary>
/// <remarks>
/// engine.dll of 2026-12-23 (x64), <c>0x1801ff790</c>, called from <c>SND_Spatialize</c> at <c>0x18002a732</c> with
/// <c>snd_gain</c>, the channel's <c>dist_mult</c> and the distance. The expected values were worked out from the disassembly in a
/// separate program, in the same single and double steps, before the code was written.
/// </remarks>
public sealed class SoundGainTests
{
    /// <remarks>
    /// The first four are inside the squeeze; 94 and 140 bend its power down above 90 dB, which is why the loudest sound there is
    /// plays at 0.959 however near; 1000 to 2500 are the plain inverse; from 60 dB at 2000 on is the taper, whose end is 0.001.
    /// </remarks>
    [TestCase(75, 0f, 0.99972051f)]
    [TestCase(75, 36f, 0.99877989f)]
    [TestCase(75, 100f, 0.98331577f)]
    [TestCase(75, 300f, 0.68490475f)]
    [TestCase(94, 570f, 0.98988688f)]
    [TestCase(140, 900f, 0.95889348f)]
    [TestCase(75, 500f, 0.33419439f)]
    [TestCase(75, 1000f, 0.13792272f)]
    [TestCase(75, 2500f, 0.03102386f)]
    [TestCase(94, 3000f, 0.19018710f)]
    [TestCase(60, 2000f, 0.00803092f)]
    [TestCase(75, 4500f, 0.0075f)]
    [TestCase(75, 6000f, 0.001f)]
    [TestCase(75, 9000f, 0.001f)]
    [TestCase(-5, 0f, 0.99972051f)]
    [TestCase(-5, 1000f, 0.001f)]
    public void AtDistance_ALevelAndADistance_IsTheEnginesGain(int soundLevel, float distance, float expected)
    {
        SoundGain.AtDistance(soundLevel, distance).ShouldBe(expected, 0.000001f);
    }

    /// <remarks>
    /// A start writes a <c>dist_mult</c> of 0 for soundlevel 0 alone (<c>0x18002f183</c>), and the caller then skips the function
    /// (<c>0x18002a720</c>), which settles B143.
    /// </remarks>
    [Test]
    public void AtDistance_SoundLevelNone_IsFullVolumeEverywhereRatherThanSilent()
    {
        SoundGain.AtDistance(0, 0f).ShouldBe(1f);
        SoundGain.AtDistance(0, 1_000_000f).ShouldBe(1f);
    }

    /// <remarks>
    /// 256 and up is goldsrc's attenuation (<c>0x18002a63b</c>-<c>0x18002a6ee</c>): <c>1 − distance × attenuation / 1000</c>, clamped to
    /// 0..1, the attenuation 20 / (level − 50) of the level less 256, or 4 at 50 and under and at 0. The level comes back
    /// truncated from the distance multiplier, so 75 may read 75 or 74; the expected value says which.
    /// </remarks>
    [TestCase(256 + 75, 0f, 1f)]
    [TestCase(256 + 75, 500f, 0.6f)]
    [TestCase(256 + 75, 1250f, 0f)]
    [TestCase(256 + 75, 5000f, 0f)]
    [TestCase(256 + 40, 125f, 0.5f)]
    [TestCase(256, 125f, 0.5f)]
    public void AtDistance_ACompatibilityLevel_FallsInAStraightLine(int soundLevel, float distance, float expected)
    {
        SoundGain.AtDistance(soundLevel, distance).ShouldBe(expected, 0.000001f);
    }

    /// <remarks>
    /// To where the volume rounds to 0. Past that the taper runs on towards 0 and then goes back up to 0.001, which nobody hears.
    /// </remarks>
    [TestCase(60, 2000f, 3000f)]
    [TestCase(75, 4500f, 5500f)]
    [TestCase(94, 8000f, 9000f)]
    public void AtDistance_AcrossItsRange_NeverRisesAndEndsInSilence(int soundLevel, float heardAt, float silentBy)
    {
        float previous = 1f;
        float distance = 0f;

        while (SpeakerVolume.Quantize(255f * previous) != 0)
        {
            float gain = SoundGain.AtDistance(soundLevel, distance);

            gain.ShouldBeInRange(0f, previous, $"gain rose, or left its bounds, at {distance}");
            previous = gain;
            distance += 25f;
        }

        distance.ShouldBeInRange(heardAt, silentBy);
    }

    [Test]
    public void AtDistance_NaNOrInfiniteDistance_IsNotNaN()
    {
        // A NaN gain silences a sound and reports nothing, which is indistinguishable from the
        // sound never having played. Origins come off the wire, so this is reachable.
        SoundGain.AtDistance(SoundAttenuation.Normal, float.NaN).ShouldBe(1f);
        SoundGain.AtDistance(SoundAttenuation.Normal, float.PositiveInfinity).ShouldBe(1f);
    }

    [Test]
    public void Attenuation_TheMapping_MatchesTheMacroTheSdkPublishes()
    {
        // The one piece of this file that can be compared against Valve's source directly.
        if (!SourceSdk.Available)
        {
            Assert.Ignore(SourceSdk.Missing);
            return;
        }

        string header = SourceSdk.Text("src/public/soundflags.h")
            ?? throw new InvalidOperationException("soundflags.h is missing");

        header.ShouldContain("20.0f / (float)(a - 50)", Case.Sensitive);

        SoundAttenuation.FromSoundLevel(75).ShouldBe(0.8f, 0.0001, "SNDLVL_NORM is ATTN_NORM");
        SoundAttenuation.FromSoundLevel(50).ShouldBe(4f, "at or below 50 the macro yields 4.0");
    }
}
