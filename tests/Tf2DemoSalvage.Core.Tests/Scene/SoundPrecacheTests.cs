using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The list of sounds a recording will play, which is what a precache loads before playback: the look-ahead's
/// <see cref="CarriedItems.PlayedSounds"/> (D283 group G 3c).
/// </summary>
/// <remarks>
/// **Valve refuses to load audio during play, rather than merely preferring not to.**
/// <c>CBaseEntity::PrecacheSound</c> (<c>SoundEmitterSystem.cpp:1489</c>) opens with
/// <c>if ( !CBaseEntity::IsPrecacheAllowed() )</c> and asserts
/// <c>"CBaseEntity::PrecacheSound:  too late"</c>. So a viewer that decodes a voice line the first
/// time it is heard is doing something the engine treats as a programming error, and it shows up
/// exactly where B163's model packing did: a freeze in one frame with the frame rate unchanged.
///
/// Measured on cp_process 2026-08-25 — six of eleven slow frames dominated by the sound step at
/// 27-91 ms, against posing and drawing at 1.7-2.6 ms on the same frames.
/// </remarks>
public sealed class SoundPrecacheTests
{
    [Test]
    public void Play_OneSoundPlayedRepeatedly_NamesItOnce()
    {
        // A footstep or a hit sound plays hundreds of times in a match. The precache wants the file
        // once; naming it per play would decode it hundreds of times or need the caller to dedupe.
        Played(Sound("weapons/shotgun_shoot.wav"), Sound("weapons/shotgun_shoot.wav"), Sound("weapons/shotgun_shoot.wav"))
            .ShouldBe(["weapons/shotgun_shoot.wav"]);
    }

    [Test]
    public void Play_SeveralDistinctSounds_NamesEveryOneInTheOrderFirstPlayed()
    {
        // **The control for the dedupe above.** Without it, an implementation that returned only the
        // first sound — or nothing at all — would pass that test, since one name is all it predicts. The order is the
        // cache's: at its cap the first precached are the first let go.
        Played(Sound("weapons/shotgun_shoot.wav"), Sound("vo/soldier_PainSharp07.mp3"), Sound("ambient/machine_hum.wav"))
            .ShouldBe(["weapons/shotgun_shoot.wav", "vo/soldier_PainSharp07.mp3", "ambient/machine_hum.wav"]);
    }

    [Test]
    public void Play_TheSameNameInDifferentCase_NamesItOnce()
    {
        // The string table's casing is not consistent, and the cache this feeds is keyed
        // OrdinalIgnoreCase. A case-sensitive dedupe here would hand it two names for one file and
        // decode it twice, which is the cost this exists to remove.
        Played(Sound("Weapons/Shotgun_Shoot.wav"), Sound("weapons/shotgun_shoot.wav")).Count.ShouldBe(1);
    }

    [Test]
    public void Play_AStopCommand_OmitsIt()
    {
        // A stop names a sound in order to silence it and plays nothing. Precaching it would read a
        // file to throw the samples away.
        Played(Sound("ambient/machine_hum.wav", stop: true)).ShouldBeEmpty();
    }

    [Test]
    public void Play_ASoundThatIsBothPlayedAndStopped_StillNamesIt()
    {
        // **The control for the stop above**, and the case a real demo always has: cp_process starts
        // six machine_hum loops at tick 4 and stops them at a round restart. An implementation that
        // rejected a name because ANY of its entries was a stop would drop the map's ambience from
        // the precache and put its decode back in a frame.
        Played(Sound("ambient/machine_hum.wav"), Sound("ambient/machine_hum.wav", stop: true))
            .ShouldBe(["ambient/machine_hum.wav"]);
    }

    [Test]
    public void Play_AnEmptyName_OmitsIt()
    {
        // An entry whose name never resolved. Handing it on would make the precache report a failure
        // for a sound nothing was ever going to play.
        Played(Sound(""), Sound("ambient/hum.wav")).ShouldBe(["ambient/hum.wav"]);
    }

    /// <summary>
    /// The look-ahead reads each `svc_Sounds` as the host does (`DemoHost`'s case, `CClientState::ProcessSounds`): the
    /// signon's ambience and a packet's shot, named through the `soundprecache` table; the stop of the hum plays nothing,
    /// and the shot played again is named once. The control: the same demo with no sound messages names nothing.
    /// </summary>
    [TestCase(true, TestName = "Collect_SignonAndPacketSounds_NamesEachPlayedOnce")]
    [TestCase(false, TestName = "Collect_NoSoundMessages_NamesNothing")]
    public void Collect_TheDemosSounds_NamesEachPlayedOnce(bool sounds)
    {
        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable(SoundNames.TableName, [")ambient/hum.wav", "weapons/shot.wav"])),
        ];
        if (sounds)
        {
            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, Sounds(Encoded(0, 0))) with { Type = DemoCommandType.Signon });
            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 102, Sounds(Encoded(1, 0), Encoded(0, SoundDecoder.StopFlag))));
            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 104, Sounds(Encoded(1, 0))));
        }

        CarriedItems carried = ItemLookAhead.Collect(commands, SyntheticDemo.DefaultProtocol);

        carried.PlayedSounds.ShouldBe(sounds ? [")ambient/hum.wav", "weapons/shot.wav"] : []);
    }

    private static List<string> Played(params SceneSound[] sounds)
    {
        CarriedItems carried = [];
        foreach (SceneSound sound in sounds)
        {
            carried.Play(sound);
        }

        return [.. carried.PlayedSounds];
    }

    private static SoundsMessage Sounds(params DecodedSound[] sounds)
    {
        (byte[] body, int bits) = SoundEncoder.Encode(sounds, SyntheticDemo.DefaultProtocol);
        return new SoundsMessage(IsReliable: false, Count: sounds.Length, BodyBits: bits, Body: body);
    }

    private static DecodedSound Encoded(int number, int flags) => new(
        EntityIndex: 1, SoundNumber: number, Flags: flags, Channel: 6,
        IsAmbient: false, IsSentence: false, SequenceNumber: 0, Volume: 1f,
        SoundLevel: 75, Pitch: 100, DelaySeconds: 0f,
        OriginX: 0f, OriginY: 0f, OriginZ: 0f, SpeakerEntity: -1,
        Sent: SoundFields.Entity | SoundFields.SoundNumber | SoundFields.Flags | SoundFields.Channel);

    private static SceneSound Sound(string name, bool stop = false) =>
        new(
            Tick: 0,
            Name: name,
            SoundNumber: 0,
            EntityIndex: 0,
            Channel: 0,
            Volume: 1f,
            SoundLevel: 75,
            Pitch: 100,
            DelaySeconds: 0f,
            OriginX: 0f,
            OriginY: 0f,
            OriginZ: 0f,
            IsStop: stop);
}
