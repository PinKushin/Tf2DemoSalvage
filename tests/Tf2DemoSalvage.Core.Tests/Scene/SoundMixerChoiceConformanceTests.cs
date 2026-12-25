using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>Who sets `snd_soundmixer` while a demo plays (B1019): the published client's own calls, on a host.</summary>
/// <remarks>
/// <code>
/// c_baseplayer.cpp:836-839  PostDataUpdate, DATA_UPDATE_CREATED of the local player: Revert
/// c_baseplayer.cpp:913-914  entering OBS_MODE_FREEZECAM: SetValue( "FreezeCam_Only" )
/// c_baseplayer.cpp:930-931  leaving it: Revert
/// c_baseplayer.cpp:967-971  CanSetSoundMixer: GetObserverMode() != OBS_MODE_FREEZECAM
/// c_soundscape.cpp:557      UpdateAudioParams returns on an unchanged index and entity
/// c_soundscape.cpp:621-624  StartNewSoundscape: Revert when the soundscape wrote no mixer
/// c_soundscape.cpp:705-713  ProcessSoundMixer: SetValue, wroteSoundMixer, only if CanSetSoundMixer
/// </code>
/// </remarks>
public sealed class SoundMixerChoiceConformanceTests
{
    private const int Alive = 0;
    private static readonly SoundMixerChoice Reverted = new(SoundMixerSetter.Reverted);
    private static readonly SoundMixerChoice FreezeCam = new(SoundMixerSetter.FreezeCam);

    private static SoundMixerChoice Of(int soundscape) => new(SoundMixerSetter.Soundscape, soundscape);

    private static SoundMixerChoice?[] Played(params (int Soundscape, int Setter, int ObserverMode)[] ticks)
    {
        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoOfSoundMixers(ticks));

        return [.. Enumerable.Range(1, ticks.Length).Select(played.SoundMixerAt)];
    }

    [Test]
    public void SoundMixer_AcrossAFreezeCam_IsItsOwnThenTheDefaultWhateverSoundscapePlays() =>
        Played((3, 20, Alive), (3, 20, ObserverModes.DeathCam), (3, 20, ObserverModes.FreezeCam), (3, 20, ObserverModes.FreezeCam), (3, 20, ObserverModes.Chase))
            .ShouldBe([Of(3), Of(3), FreezeCam, FreezeCam, Reverted]);

    [Test]
    public void SoundMixer_WhenAnotherSoundscapeStarts_IsThatOnesAndAnUnchangedOneSetsNothing() =>
        Played((3, 20, Alive), (4, 21, Alive), (4, 21, Alive), (4, 22, Alive))
            .ShouldBe([Of(3), Of(4), Of(4), Of(4)]);

    /// <summary>The key is refused and the revert is not, so a soundscape that starts in a freeze cam ends its mixer.</summary>
    [Test]
    public void SoundMixer_ASoundscapeStartingInAFreezeCam_RevertsIt() =>
        Played((3, 20, Alive), (3, 20, ObserverModes.FreezeCam), (4, 21, ObserverModes.FreezeCam), (4, 21, ObserverModes.FreezeCam))
            .ShouldBe([Of(3), FreezeCam, Reverted, Reverted]);

    /// <summary>`if ( audio.entIndex &gt; 0 &amp;&amp; audio.soundscapeIndex &gt;= 0 ... )` (c_soundscape.cpp:562): no entity, or none, starts nothing.</summary>
    [Test]
    public void SoundMixer_ParamsNamingNoSoundscape_LeavesIt() =>
        Played((3, 20, Alive), (3, 0, Alive), (-1, 20, Alive)).ShouldBe([Of(3), Of(3), Of(3)]);
}
