namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Who last set `snd_soundmixer` (B1019).</summary>
public enum SoundMixerSetter
{
    /// <summary>`ConVar::Revert`: "Default_Mix".</summary>
    Reverted = 0,

    /// <summary>The local player's freeze cam: "FreezeCam_Only" (`c_baseplayer.cpp:914`).</summary>
    FreezeCam,

    /// <summary>A soundscape as it started: its own `soundmixer` key, or a revert when it has none (`c_soundscape.cpp:621-624`).</summary>
    Soundscape,
}

/// <summary>
/// `snd_soundmixer` as the local player's entity left it (B1019), named by who set it: the soundscapes are the install's, so
/// whoever has them turns it into a mixer's name.
/// </summary>
/// <param name="Setter">Who set it.</param>
/// <param name="Soundscape">For <see cref="SoundMixerSetter.Soundscape"/>, which one started; else 0.</param>
/// <remarks>
/// **State, not a function of the tick**: a soundscape that starts in a freeze cam reverts it (<see cref="Started"/>), and a
/// freeze cam's end reverts it whatever soundscape plays. The host keeps it, so a checkpoint restores it with a seek (D270).
/// </remarks>
public readonly record struct SoundMixerChoice(SoundMixerSetter Setter, int Soundscape = 0)
{
    /// <summary>What a data update of the local player writes (`C_BasePlayer::PostDataUpdate`, `c_baseplayer.cpp:819-935`).</summary>
    /// <param name="created">`DATA_UPDATE_CREATED`, which reverts it first (`:836-839`).</param>
    /// <param name="wasFreezing">`m_bWasFreezeFraming`.</param>
    /// <param name="freezing">`GetObserverMode() == OBS_MODE_FREEZECAM`.</param>
    /// <returns>The choice written, the same as before or not, or null for no write (B1022).</returns>
    public static SoundMixerChoice? Updated(bool created, bool wasFreezing, bool freezing)
    {
        if (freezing && !wasFreezing)
        {
            return new SoundMixerChoice(SoundMixerSetter.FreezeCam);
        }

        return created || (wasFreezing && !freezing) ? default(SoundMixerChoice) : null;
    }

    /// <summary>
    /// What is written by `Soundscape_Update( m_Local.m_audio )` (`c_soundscape.cpp:555-626`, `:705-713`): a new soundscape sets
    /// it, except in a freeze cam, where `CanSetSoundMixer` refuses its key and the revert for a soundscape that wrote none runs.
    /// </summary>
    /// <param name="before">`m_params`, or null before the first.</param>
    /// <param name="now">What the player's data carries.</param>
    /// <param name="freezing">`GetObserverMode() == OBS_MODE_FREEZECAM`.</param>
    /// <returns>The choice written, or null for no write.</returns>
    public static SoundMixerChoice? Started(SceneSoundscape? before, SceneSoundscape now, bool freezing)
    {
        bool same = before is { } last && last.Index == now.Index && last.EntityIndex == now.EntityIndex;

        if (same || now.EntityIndex <= 0 || now.Index < 0)
        {
            return null;
        }

        return freezing ? default(SoundMixerChoice) : new SoundMixerChoice(SoundMixerSetter.Soundscape, now.Index);
    }
}
