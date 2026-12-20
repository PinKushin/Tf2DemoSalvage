using System;
using System.Collections.Generic;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// `SND_CHANGE_VOL` and `SND_CHANGE_PITCH` (`soundflags.h:118`): `S_StartSound` hands a sound carrying either to
/// `S_AlterChannel`, which finds the channel playing that sound on that entity and channel and changes it in place. Only
/// when nothing matches does it fall through and start the sound.
/// </summary>
public sealed class SoundPresenterChangeConformanceTests
{
    private const string Loop = "physics/metal/metal_box_scrape_rough_loop1.wav";
    private const string Other = "doors/door_metal_rusty_move1.wav";
    private const string Third = "weapons/explode3.wav";
    private const int Entity = 12;
    private const int Channel = 4;

    [Test]
    public void Update_AChangeForTheLoopPlaying_AltersItRatherThanStartingIt()
    {
        Recording sink = Run(
            Sound(50, Loop, volume: 1f),
            Sound(55, Loop, volume: 0.5f, pitch: 120) with { ChangesVolume = true, ChangesPitch = true });

        sink.Played.ShouldBe([Loop]);
        sink.Pitched.ShouldBe([(Entity, Channel, 1.2f)]);
        sink.Gained[^1].Gain.ShouldBe(0.5f, 1e-6f, "the listener stands on it, so the gain is the new volume");
    }

    [Test]
    public void Update_AChangeWithNothingPlaying_StartsTheSound()
    {
        Recording sink = Run(Sound(55, Loop, volume: 0.5f) with { ChangesVolume = true });

        sink.Played.ShouldBe([Loop]);
    }

    [Test]
    public void Update_AChangeNamingAnotherSound_StartsIt()
    {
        // `S_AlterChannel` matches the sound as well as the entity and channel.
        Recording sink = Run(Sound(50, Loop, volume: 1f), Sound(55, Other, volume: 0.5f) with { ChangesVolume = true });

        sink.Played.ShouldBe([Loop, Other]);
    }

    /// <remarks>
    /// `SND_STOP` goes through `S_AlterChannel` too (B416, engine.dll `FUN_18002aa20`): it stops the first channel playing
    /// THAT sound on the entity and channel, and nothing else there.
    /// </remarks>
    [Test]
    public void Update_AStop_SilencesOnlyTheSoundItNames()
    {
        Recording sink = Run(Sound(50, Loop, volume: 1f), Sound(55, Loop, volume: 1f) with { IsStop = true });

        sink.Stopped.ShouldBe([(Entity, Channel, Loop)]);
        sink.Silenced.ShouldBeEmpty();
    }

    [Test]
    public void Update_AStopNamingASoundThatCannotLoad_StopsNothing()
    {
        Recording sink = Run(Sound(50, Loop, volume: 1f), Sound(55, "missing.wav", volume: 1f) with { IsStop = true });

        sink.Stopped.ShouldBeEmpty();
        sink.Silenced.ShouldBeEmpty();
    }

    /// <remarks>
    /// A sink without voice handles says a key has gone by answering false; the change then matches nothing, so the
    /// sound starts, as `S_AlterChannel` returning 0 leads to (FUN_18002aa20) — and the retry ends rather than
    /// matching the same entry again.
    /// </remarks>
    [Test]
    public void Update_AChangeForALoopWhoseKeyHasEnded_StartsTheSound()
    {
        Recording sink = Run(
            ended => ended.EndAll(),
            Sound(50, Loop, volume: 1f),
            Sound(55, Loop, volume: 0.5f) with { ChangesVolume = true });

        sink.Played.ShouldBe([Loop, Loop]);
    }

    /// <summary>
    /// The demo's own sounds come from what the landed host read (D283 group C): `CL_DispatchSounds` (engine.dll x64
    /// `0x18008bb10`) hands each queued sound on once, in order, the frame after it is read. The schedule's copy of the
    /// demo's sounds is not played beside them; a paused frame starts nothing again.
    /// </summary>
    [Test]
    public void Update_SoundsTheHostHeard_StartsEachOnceInOrder()
    {
        SceneSound[] heard =
        [
            Sound(50, Other, volume: 1f) with { FromServer = true },
            Sound(55, Loop, volume: 1f) with { FromServer = true },
            Sound(60, Other, volume: 1f) with { FromServer = true },
        ];

        PlayedWith([Sound(50, Loop, volume: 1f) with { FromServer = true }], heard: null)
            .ShouldBe([Loop], "the control: with no host, the schedule's own");
        PlayedWith([Sound(50, Loop, volume: 1f) with { FromServer = true }], heard).ShouldBe([Other, Loop, Other]);
    }

    /// <summary>
    /// The client's own sounds stay on the schedule and are merged into the host's in tick order (D283 group C,
    /// <see cref="ExplosionSounds.Merged"/>): a blast on the host's tick 55, in the same place on it, sounds after the host's
    /// 55, the recording's first on a tie, and before its 60. Only a tie can tell: the frame's own stable sort
    /// (`InFrameOrder`) puts every other pair in tick order whatever order they arrive in, so an append looks the same, and
    /// a prepend does not.
    /// </summary>
    [Test]
    public void Update_AClientMadeSoundBesideTheHosts_IsMergedInTickOrder()
    {
        SceneSound[] heard =
        [
            Sound(50, Other, volume: 1f) with { FromServer = true },
            Sound(55, Loop, volume: 1f) with { FromServer = true },
            Sound(60, Other, volume: 1f) with { FromServer = true },
        ];

        PlayedWith([Sound(50, Loop, volume: 1f) with { FromServer = true }, Sound(55, Third, volume: 1f)], heard)
            .ShouldBe([Other, Loop, Third, Other]);
    }

    /// <summary>
    /// **A decapitation plays only for a corpse the landed host built** (D283 group F, round 6-7): a host frame slower than
    /// the tick rate never makes a corpse made and deleted inside it (`OnDataChanged` runs once a frame,
    /// `cdll_client_int.cpp:2020-2041`), so it emits no `TFPlayer.Decapitated` (`c_tf_player.cpp:1239-1245`); the host lists
    /// it as a placeholder ending before it starts. Held with a landed host and with none, where the schedule's own sounds
    /// play (D270). The control: the same corpse built.
    /// </summary>
    /// <param name="tick">The decapitation's tick.</param>
    /// <param name="hosted">Whether a landed host's sounds are handed over.</param>
    /// <param name="built">Whether the host built the corpse.</param>
    /// <param name="expected">The waves played.</param>
    [TestCase(55, true, false, new[] { Other, Other }, TestName = "Update_ADecapitationOfACorpseTheHostNeverBuilt_IsNotPlayed")]
    [TestCase(55, true, true, new[] { Other, Third, Other }, TestName = "Update_ADecapitationOfACorpseTheHostBuilt_IsPlayed")]
    [TestCase(50, false, false, new string[0], TestName = "Update_ADecapitationOfANeverBuiltCorpseWithNoLandedHost_IsNotPlayed")]
    [TestCase(50, false, true, new[] { Third }, TestName = "Update_ADecapitationOfABuiltCorpseWithNoLandedHost_IsPlayed")]
    public void Update_ADecapitation_PlaysOnlyForACorpseTheHostBuilt(int tick, bool hosted, bool built, string[] expected)
    {
        SceneSound[] heard = [Sound(50, Other, volume: 1f) with { FromServer = true }, Sound(60, Other, volume: 1f) with { FromServer = true }];

        SceneRagdoll corpse = new(
            Entity, 1, null, null, 0f, 0f, 0f, false, false, false, false, tick, built ? int.MaxValue : tick - 1);

        PlayedWith([Sound(tick, Third, volume: 1f) with { Script = DecapitationSounds.Name }], hosted ? heard : null, [corpse]).ShouldBe(expected);
    }

    /// <summary>Only the decapitation is held to the host's corpses: another client sound from the same entity at the same tick plays.</summary>
    [Test]
    public void Update_AnotherClientSoundOfANeverBuiltCorpsesEntityAndTick_IsPlayed()
    {
        SceneSound[] heard = [Sound(50, Other, volume: 1f) with { FromServer = true }];
        SceneRagdoll placeholder = new(Entity, 1, null, null, 0f, 0f, 0f, false, false, false, false, 55, 54);

        PlayedWith([Sound(55, Third, volume: 1f)], heard, [placeholder]).ShouldBe([Other, Third]);
    }

    /// <summary>
    /// **A blast sounds from the landed host's own feed** (D283): `TFExplosionCallback` emits its sound as the temp entity
    /// fires (`tf_fx_explosions.cpp:162-163`), so the frame that crosses a blast the host fired sounds it, once, and a pause
    /// on that frame does not sound it again. With no landed host the client has read nothing, so nothing sounds.
    /// </summary>
    /// <param name="hosted">Whether a landed host is handed over.</param>
    /// <param name="expected">The waves played.</param>
    [TestCase(true, new[] { Third }, TestName = "Update_ABlastTheLandedHostFired_SoundsOnceInItsFrame")]
    [TestCase(false, new string[0], TestName = "Update_ABlastWithNoLandedHost_IsSilent")]
    public void Update_ABlast_SoundsFromTheLandedHost(bool hosted, string[] expected)
    {
        SceneExplosion blast = new(55, 0f, 0f, 0f, (0f, 0f, 1f), WeaponId: 22, Entity: SceneExplosion.NoEntity, SceneExplosion.NoCustomParticle);

        PlayedWith([], hosted ? [] : null, blasts: [blast]).ShouldBe(expected);
    }

    /// <summary>
    /// **A medigun's loop sounds from the landed host's own acts** (D283, <see cref="ClientMedigun"/>): the frame whose think
    /// started it sounds it, once; with no landed host, nothing.
    /// </summary>
    /// <param name="hosted">Whether a landed host is handed over.</param>
    /// <param name="expected">The waves played.</param>
    [TestCase(true, new[] { Other }, TestName = "Update_AHealLoopTheLandedHostStarted_SoundsOnceInItsFrame")]
    [TestCase(false, new string[0], TestName = "Update_AHealLoopWithNoLandedHost_IsSilent")]
    public void Update_AHealLoop_SoundsFromTheLandedHost(bool hosted, string[] expected)
    {
        PlayedWith([], hosted ? [] : null, mediguns: [MedigunSoundsConformanceTests.Act(55, MedigunSoundAct.HealStart)]).ShouldBe(expected);
    }

    /// <summary>
    /// **A seek lands on the playthrough's loops** (D270): a heal loop the landed host holds, begun in the skipped ticks,
    /// plays at the landing, though a skip drops every dynamic sound in those ticks (B550).
    /// </summary>
    /// <param name="alive">Whether the loop is still alive at the landing.</param>
    /// <param name="expected">The waves played.</param>
    [TestCase(true, new[] { Other }, TestName = "Update_ASeekPastAHealLoopsStart_PlaysTheLoopAtTheLanding")]
    [TestCase(false, new string[0], TestName = "Update_ASeekPastAWholeHealLoop_PlaysNothing")]
    public void Update_ASeekPastAHealLoop_PlaysItIfAlive(bool alive, string[] expected)
    {
        SceneMedigunSound loop = MedigunSoundsConformanceTests.Act(300, MedigunSoundAct.HealStart);
        SceneMedigunSound[] acts = alive ? [loop] : [loop, loop with { Tick = 350, Act = MedigunSoundAct.HealStop }];
        Recording sink = new(NameOf);
        SoundPresenter presenter = Presenter([]);
        HostReads host = new([], [], acts);

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0d, host: host);
        presenter.Update(sink, 400, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.15d, host: host);

        sink.Played.ShouldBe(expected);
    }

    /// <summary>Frames at 40, 50, 60 and 60 again (a pause), with what the host heard and fired handed to each.</summary>
    private static List<string> PlayedWith(
        SceneSound[] scheduled,
        IReadOnlyList<SceneSound>? heard,
        IReadOnlyList<SceneRagdoll>? corpses = null,
        IReadOnlyList<SceneExplosion>? blasts = null,
        IReadOnlyList<SceneMedigunSound>? mediguns = null)
    {
        Recording sink = new(NameOf);
        SoundPresenter presenter = Presenter(scheduled);
        HostReads? host = heard is null ? null : new HostReads(heard, blasts ?? [], mediguns);

        foreach ((int tick, double now) in new[] { (40, 0d), (50, 0.15d), (60, 0.3d), (60, 0.45d) })
        {
            presenter.Update(sink, tick, (0f, 0f, 0f), (0f, -1f, 0f), now, host: host, corpses: corpses);
        }

        return sink.Played;
    }

    private static SoundPresenter Presenter(SceneSound[] sounds)
    {
        Dictionary<string, SoundSample> samples = new(StringComparer.Ordinal)
        {
            [Loop] = new(SampleRate: 22050, Channels: 1, Samples: new float[] { 0.5f, -0.5f }, Loops: true),
            [Other] = new(SampleRate: 22050, Channels: 1, Samples: new float[] { 0.25f, -0.25f }, Loops: true),
            [Third] = new(SampleRate: 22050, Channels: 1, Samples: new float[] { 0.1f, -0.1f }, Loops: true),
        };

        byte[] manifest = Encoding.UTF8.GetBytes("\"game_sounds_manifest\"\n{\n\t\"precache_file\" \"scripts/test.txt\"\n}\n");
        byte[] script = Encoding.UTF8.GetBytes(
            "\"Test.Explode\"\n{\n\t\"wave\" \"" + Third + "\"\n}\n" +
            "\"WeaponMedigun.HealingWorld\"\n{\n\t\"wave\" \"" + Other + "\"\n}\n");

        return new(
            new SoundscapeSystem(new ActiveLoops(), _ => null, NullLogger.Instance),
            new ActiveLoops(),
            name => samples.TryGetValue(name, out SoundSample sample) ? sample : null,
            NullLogger.Instance)
        {
            Schedule = new SoundSchedule(sounds),
            Scripts = SoundScriptCatalog.Load(path => path switch
            {
                "scripts/game_sounds_manifest.txt" => manifest,
                "scripts/test.txt" => script,
                _ => null,
            }),
            ExplosionSound = static _ => "Test.Explode",

            // Everything these tests open stays held; a stop asks what is held and loads nothing.
            Held = name => samples.TryGetValue(name, out SoundSample sample) ? sample : null,
        };
    }

    private static Recording Run(params SceneSound[] sounds) => Run(static _ => { }, sounds);

    private static Recording Run(Action<Recording> between, params SceneSound[] sounds)
    {
        SoundPresenter presenter = Presenter(sounds);

        Recording sink = new(NameOf);

        // The first call only positions the schedule; the second crosses the first start, the third the rest.
        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0d);
        presenter.Update(sink, 50, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.15d);
        between(sink);
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.3d);

        return sink;
    }

    /// <summary>Which sample played, by its first value.</summary>
    private static string NameOf(SoundSample sample) => sample.Samples.Span[0] switch
    {
        > 0.3f => Loop,
        > 0.2f => Other,
        _ => Third,
    };

    private static SceneSound Sound(int tick, string name, float volume, int pitch = 100) =>
        new(tick, name, 1, Entity, Channel, volume, 75, pitch, 0f, 0f, 0f, 0f);

    private sealed class Recording(Func<SoundSample, string> nameOf) : IAudioSink
    {
        public float MasterGain { get; set; } = 1f;

        public List<string> Played { get; } = [];

        public List<(int Entity, int Channel, float Gain)> Gained { get; } = [];

        public List<(int Entity, int Channel, float Pitch)> Pitched { get; } = [];

        private readonly Dictionary<(int, int), string> _playing = [];

        /// <remarks>Returns no voice handle, so every gain and pitch here is by entity and channel.</remarks>
        public int Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel)
        {
            Played.Add(nameOf(sample));
            _playing[(entity, channel)] = nameOf(sample);
            _playingSamples[(entity, channel)] = sample;
            return 0;
        }

        public bool SetVoiceGain(int voice, float gain) => false;

        public bool SetVoicePitch(int voice, float pitch) => false;

        public bool SetGain(int entity, int channel, float gain)
        {
            Gained.Add((entity, channel, gain));
            return _playing.ContainsKey((entity, channel));
        }

        public bool SetPitch(int entity, int channel, float pitch)
        {
            Pitched.Add((entity, channel, pitch));
            return _playing.ContainsKey((entity, channel));
        }

        public void SilenceAll() => _playing.Clear();

        /// <summary>Every sound finishes on its own; the keys answer false from here on.</summary>
        public void EndAll() => _playing.Clear();

        public int Reclaim() => 0;

        public List<(int Entity, int Channel)> Silenced { get; } = [];

        public List<(int Entity, int Channel, string Sound)> Stopped { get; } = [];

        public void Silence(int entity, int channel)
        {
            Silenced.Add((entity, channel));
            _playing.Remove((entity, channel));
        }

        /// <remarks>
        /// Records a stop only when it matches what plays on that entity and channel, as a real sink does: a stop now
        /// reaches the sink by sfx key even for a sound with no data (a key-only sample), and matching nothing is what
        /// `S_AlterChannel` finding no channel looks like (finding 90).
        /// </remarks>
        public int Silence(int entity, int channel, SoundSample sample)
        {
            // Matched as `AudioOutput`'s voice matches (`Voice.Plays`): by sfx key when either side has one, else by data.
            if (_playing.ContainsKey((entity, channel)) && _playingSamples.TryGetValue((entity, channel), out SoundSample playing) &&
                (playing.Key is not null || sample.Key is not null
                    ? string.Equals(playing.Key, sample.Key, StringComparison.Ordinal)
                    : playing.Samples.Equals(sample.Samples) && playing.Pcm16.Equals(sample.Pcm16)))
            {
                Stopped.Add((entity, channel, nameOf(playing)));
            }

            return 0;
        }

        private readonly Dictionary<(int, int), SoundSample> _playingSamples = [];
    }
}
