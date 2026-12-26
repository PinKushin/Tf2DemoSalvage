using System;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Audio;

/// <summary>How loud a sound is at a distance; how it splits across the ears is <see cref="SpeakerPan"/>.</summary>
/// <remarks>
/// All of it is the engine's, read from the shipped `engine.dll`; `docs/findings/31-game-audio.md` has how, and the two curves
/// that stood here before and were wrong (B142, B1038).
/// </remarks>
public static class SoundGain
{
    /// <summary>`snd_refdist`: the distance a sound of <see cref="ReferenceDecibels"/> is at full volume at, before the squeeze.</summary>
    /// <remarks>These six are in no published source; `SoundConVarConformanceTests` holds where each default comes from.</remarks>
    private static float ReferenceDistance => EngineConVars.ByName("snd_refdist").Number;

    /// <summary>`snd_refdb`: the soundlevel that distance belongs to.</summary>
    private static float ReferenceDecibels => EngineConVars.ByName("snd_refdb").Number;

    /// <summary>`snd_gain`: what every channel's gain starts from.</summary>
    private static float BaseGain => EngineConVars.ByName("snd_gain").Number;

    /// <summary>`snd_gain_max`: what a squeezed gain is multiplied by.</summary>
    private static float MaximumGain => EngineConVars.ByName("snd_gain_max").Number;

    /// <summary>`snd_gain_min`: below it the inverse gives way to a straight taper.</summary>
    private static float MinimumGain => EngineConVars.ByName("snd_gain_min").Number;

    /// <summary>`snd_foliage_db_loss`: decibels lost every 1200 units, for every sound in every place, trees or none.</summary>
    private static float FoliageLoss => EngineConVars.ByName("snd_foliage_db_loss").Number;

    /// <summary>Gain for a sound at a distance.</summary>
    /// <param name="soundLevel">The <c>soundlevel_t</c> from the sound event or its script.</param>
    /// <param name="distance">Units from the listener to the source.</param>
    /// <returns>A multiplier up to 1. Below 256 it never reaches 0: the mixer's 0..255 volume rounds the last of it away.</returns>
    /// <remarks>
    /// <c>SND_Spatialize</c>'s gain, engine.dll of 2026-12-23 (x64), <c>0x18002a62e</c>-<c>0x18002a737</c>. Soundlevel 0 has no
    /// distance multiplier (<c>0x18002f183</c>) and skips the curve, so an announcer is as loud everywhere; the published macros
    /// disagree about that level and the engine asks neither (B143).
    /// </remarks>
    public static float AtDistance(int soundLevel, float distance)
    {
        if (soundLevel == 0 || !float.IsFinite(distance))
        {
            // Ours: a nonsensical distance is full volume rather than NaN, which would silence a voice for good and report nothing.
            return BaseGain;
        }

        return soundLevel >= CompatibilityBase
            ? Compatible(DistanceMultiplier(soundLevel - CompatibilityBase), distance)
            : FromMultiplier(BaseGain, DistanceMultiplier(soundLevel), distance);
    }

    /// <summary>The channel's <c>dist_mult</c>, from a start: <c>10^((snd_refdb − level) / 20) / snd_refdist</c>, and 0 for level 0 (<c>0x18002f183</c>).</summary>
    private static float DistanceMultiplier(int soundLevel) => soundLevel == 0
        ? 0f
        : (float)(Math.Pow(10.0, ReferenceDecibels / 20f) / Math.Pow(10.0, soundLevel / 20f) / ReferenceDistance);

    /// <summary>The soundlevel back out of a <c>dist_mult</c>, truncated: 94 comes back 93, as it does there.</summary>
    private static int LevelOf(float multiplier) => multiplier == 0f
        ? 0
        : (int)(Math.Log10(Math.Pow(10.0, ReferenceDecibels / 20f) / (multiplier * ReferenceDistance)) * 20.0);

    /// <summary>A soundlevel as it comes back out of its channel, which sizes a sound with no model (<see cref="SoundObscurance"/>).</summary>
    internal static int EncodedLevel(int soundLevel) => LevelOf(DistanceMultiplier(soundLevel));

    /// <summary>The same with compatibility mode's 256 taken off, as either start does before it makes the multiplier (<see cref="RoomEffect"/>).</summary>
    internal static int ChannelLevel(int soundLevel) =>
        EncodedLevel(soundLevel >= CompatibilityBase ? soundLevel - CompatibilityBase : soundLevel);

    /// <summary><c>SND_GetGainFromMult</c> (<c>0x1801ff790</c>), step for step.</summary>
    /// <remarks>
    /// The plain inverse of the distance, up to ten times over close by. Anything above 0.5 is then squeezed under 1, so a sound
    /// is near full volume well past where the inverse alone would have it: 94 dB is at 0.97 from 800 units. Above 90 dB the squeeze bends
    /// harder, which leaves the very loudest a little under 1 however near.
    /// </remarks>
    private static float FromMultiplier(float gain, float multiplier, float distance)
    {
        float foliage = (float)Math.Pow(10.0, distance / 1200f * FoliageLoss / 20f);
        float relative = foliage * (multiplier * distance);

        gain = relative > 0.1 ? gain * (1f / relative) : (float)(gain * 10.0);

        if (gain > 0.5f)
        {
            float power = 2.5f;
            float level = LevelOf(multiplier);

            if (level > 90f)
            {
                power -= (level - 90f) * 1.7f / 50f;
            }

            float scale = (float)(-1.0 / (Math.Pow(0.5, power) * -0.5));
            gain = (float)(1.0 - (1.0 / (scale * Math.Pow(gain, power)))) * MaximumGain;
        }

        float minimum = MinimumGain;

        if (minimum > gain)
        {
            gain = (float)((2.0 - (minimum * relative)) * minimum);

            return gain <= 0f ? 0.001f : gain;
        }

        return gain;
    }

    /// <summary>Compatibility mode's gain: goldsrc's straight line, <c>1 − distance × attenuation / 1000</c> (<c>0x18002a63b</c>).</summary>
    private static float Compatible(float multiplier, float distance)
    {
        float attenuation = SoundAttenuation.FromSoundLevel(LevelOf(multiplier));

        return Math.Clamp(1f - (attenuation / SoundAttenuation.NormalClipDistance * distance), 0f, 1f);
    }

    /// <summary>Whether the engine mixes a sound as music, the channels <c>snd_musicvolume</c> scales (B545).</summary>
    /// <param name="name">The wave as played, sound characters included.</param>
    /// <param name="soundLevel">Its <c>SNDLVL</c> as sent.</param>
    /// <returns>True for a <c>'#'</c> among the leading sound characters at soundlevel exactly 0.</returns>
    /// <remarks>
    /// engine.dll: FUN_18002d5c0 walks the name's leading sound characters with no length cap and sets bit 4 at
    /// +0x13c on reaching <c>'#'</c>; any other character ends the walk. FUN_1800292f0 (1800293ba) scales by
    /// <c>snd_musicvolume</c> when that bit is set and the distance multiplier is 0, which both start paths
    /// (18002e0b5, 18002eef2) write only for soundlevel 0; 256 and up takes the other gain branch. Citation:
    /// <c>SoundMusicVolumeConformanceTests</c>. Allocation-free because soundscape loops ask every frame.
    ///
    /// Those addresses are an earlier build's. In build 11191711 the walk is the first loop of FUN_18002dc10 and the
    /// bit is mask 4, bit 2, of <c>+0x13c</c>: the same walk, read again for <see cref="IsDry"/>.
    /// </remarks>
    public static bool IsMusic(string name, int soundLevel) => soundLevel == 0 && HasDryCharacter(name);

    /// <summary>Whether <c>SND_Spatialize</c> takes a channel as dry: <c>'#'</c> among its sound characters and no distance multiplier (B724).</summary>
    /// <param name="name">The wave as played, sound characters included.</param>
    /// <param name="soundLevel">Its <c>SNDLVL</c> as sent.</param>
    /// <returns>True for a <c>'#'</c> name at soundlevel 0 or 256.</returns>
    /// <remarks>
    /// engine.dll build 11191711. FUN_18002dc10's first loop walks the name from its first byte: <c>! * ?</c> (the mask
    /// <c>0x8000040200000000</c>), <c>) &lt; &gt; @ ^</c> (the mask <c>0x20000000a80001</c> from <c>')'</c>) and
    /// <c>}</c> are stepped over, <c>'#'</c> sets mask 4 of <c>+0x13c</c> and ends it, and any other byte ends it with
    /// the bit clear. Those nine and <c>'#'</c> are <see cref="SoundName.IsSoundChar"/>'s ten, with no length cap.
    /// FUN_180029440 then tests the bit with <c>dist_mult &lt;= 0</c> (<c>0x18002950a</c>).
    ///
    /// **Wider than <see cref="IsMusic"/> by one soundlevel.** Both starts set the compatibility bit and subtract 256
    /// from a soundlevel of 256 or more before they test it for 0 (FUN_18002e6e0, <c>0x18002e9f9</c>-), so 256 has no
    /// distance multiplier either: dry, and summed, but on the gain branch that never reads <c>snd_musicvolume</c>.
    /// </remarks>
    public static bool IsDry(string name, int soundLevel) => HasNoDistance(soundLevel) && HasDryCharacter(name);

    /// <summary>Whether a soundlevel leaves the channel's distance multiplier 0: 0, or 256, compatibility mode's 0.</summary>
    /// <param name="soundLevel">The <c>SNDLVL</c> as sent.</param>
    /// <returns>True at 0 and at 256.</returns>
    public static bool HasNoDistance(int soundLevel) => soundLevel is 0 or CompatibilityBase;

    /// <summary>
    /// <c>SNDLEVEL_TO_COMPATIBILITY_MODE</c>'s 256 (IEngineSound.h:40): a soundlevel at or above it asks for goldsrc
    /// attenuation, which both starts mark in bit 3 of <c>+0x13d</c>.
    /// </summary>
    private const int CompatibilityBase = 256;

    /// <summary>Whether a soundlevel is one of compatibility mode's, which no wall turns down (<see cref="SoundObscurance"/>).</summary>
    internal static bool IsCompatible(int soundLevel) => soundLevel >= CompatibilityBase;

    /// <summary>Whether a name sets the channel's dry bit, whatever its soundlevel: a <c>'#'</c> before the first byte that is not a sound character.</summary>
    /// <param name="name">The wave as played, sound characters included.</param>
    /// <returns>True for a <c>'#'</c> name.</returns>
    internal static bool HasDryCharacter(string name) => HasCharacter(name, '#');

    /// <summary>Whether a sound character is among those a name starts with; <c>'*'</c> is a stream's (<c>0x18002d190</c>).</summary>
    internal static bool HasCharacter(string name, char wanted)
    {
        ArgumentNullException.ThrowIfNull(name);

        foreach (char character in name)
        {
            if (character == wanted)
            {
                return true;
            }

            if (!SoundName.IsSoundChar(character))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>The 2 dB a local channel's weapon sound is raised by: 1.2589254 on <c>CHAN_WEAPON</c>, else 1 (B724).</summary>
    /// <param name="local">Whether the channel is the listener's own (<see cref="ChannelTraits.Local"/>).</param>
    /// <param name="channel">Its <c>CHAN_*</c>.</param>
    /// <param name="soundLevel">Its <c>SNDLVL</c> as sent.</param>
    /// <returns>The multiplier on its gain.</returns>
    /// <remarks>
    /// <c>SND_Spatialize</c> (engine.dll build 11191711, FUN_180029440): after the distance gain, a local channel whose
    /// entchannel is 1 (the test at <c>0x18002a095</c>) is multiplied by the float at <c>0x18036137c</c>. That is inside
    /// the branch for a channel without bit 3 of <c>+0x13d</c>, which a soundlevel of 256 or more sets, so a
    /// compatibility-mode sound is not raised.
    /// </remarks>
    public static float LocalWeapon(bool local, int channel, int soundLevel) =>
        local && channel == SoundScript.WeaponChannel && soundLevel < CompatibilityBase ? 1.2589254f : 1f;

    /// <summary>One channel's gain before its ears' shares: what a start plays at and every pass re-gains to.</summary>
    /// <param name="volume">The sound's own volume.</param>
    /// <param name="soundLevel">Its <c>SNDLVL</c> as sent.</param>
    /// <param name="distance">The distance its gain is taken at (<see cref="SpeakerPan.Distance"/>).</param>
    /// <param name="local">Whether the channel is the listener's own.</param>
    /// <param name="channel">Its <c>CHAN_*</c>.</param>
    /// <param name="isMusic">What <see cref="IsMusic"/> answered at its start.</param>
    /// <param name="musicVolume">`snd_musicvolume`.</param>
    /// <returns>Volume × distance gain × the local weapon's 2 dB × the music volume.</returns>
    public static float OfChannel(
        float volume, int soundLevel, float distance, bool local, int channel, bool isMusic, float musicVolume) =>
        volume * AtDistance(soundLevel, distance) * LocalWeapon(local, channel, soundLevel) * Music(isMusic, musicVolume);

    /// <summary>`snd_musicvolume`'s share of a sound's gain: the setting for music, 1 for everything else.</summary>
    /// <param name="isMusic">What <see cref="IsMusic"/> answered.</param>
    /// <param name="musicVolume">`snd_musicvolume`; NaN is silence, as a NaN `volume` is.</param>
    /// <returns>The multiplier.</returns>
    public static float Music(bool isMusic, float musicVolume)
    {
        if (!isMusic)
        {
            return 1f;
        }

        return float.IsNaN(musicVolume) ? 0f : musicVolume;
    }
}
