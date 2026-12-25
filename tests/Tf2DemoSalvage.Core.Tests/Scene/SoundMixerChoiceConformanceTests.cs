using System.Linq;

using Tf2DemoSalvage.Core.Net;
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

    /// <summary>`SyntheticPlayer.DemoOfSoundMixers`' sign for him made again.</summary>
    private const int MadeAgain = -1;

    private static SoundMixerChoice?[] Played(params (int? Soundscape, int Setter, int ObserverMode)[] ticks)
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

    /// <summary>He is a new entity, so it reverts; `m_params` is the system's, so his unchanged soundscape sets nothing again.</summary>
    [Test]
    public void SoundMixer_TheLocalPlayerMadeAgainUnderTheSameSoundscape_IsTheDefault() =>
        Played((3, 20, Alive), (3, 20, Alive), (3, 20, MadeAgain), (3, 20, Alive), (4, 21, Alive))
            .ShouldBe([Of(3), Of(3), Reverted, Reverted, Of(4)]);

    [Test]
    public void SoundMixer_AFreezeCamWithNoSoundscapeEverSent_IsTheFreezeCams() =>
        Played((null, 0, Alive), (null, 0, ObserverModes.FreezeCam), (null, 0, Alive)).ShouldBe([Reverted, FreezeCam, Reverted]);

    /// <summary>
    /// `host_time` (engine.dll 0x1801a6f4d-0x1801a6f68) is the tick count times the interval plus the remainder: it moves by the
    /// frame's own time, a part of a tick included, and not in a frame of none, which is a paused one.
    /// </summary>
    [Test]
    public void HostTime_OverFrames_MovesByTheirTimeAndNotInAPausedOne()
    {
        DemoHost host = new(
            [.. SyntheticDemo.Synced(SyntheticPlayer.DemoOfSoundMixers((3, 20, Alive), (3, 20, Alive), (3, 20, Alive)))],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0.015f, Ratio: 0f, UpdateRate: 66f),
            static _ => new ClientEntityList(static _ => false, null));
        host.RunFrame(0d);
        float before = host.HostTime;

        host.RunFrame(host.IntervalPerTick * 1.5f);
        (host.HostTime - before).ShouldBe(host.IntervalPerTick * 1.5f, 1e-5f);

        host.RunFrame(0d);
        (host.HostTime - before).ShouldBe(host.IntervalPerTick * 1.5f, 1e-5f);
    }
}
