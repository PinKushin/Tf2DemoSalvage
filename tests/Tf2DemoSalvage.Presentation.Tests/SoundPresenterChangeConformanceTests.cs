using System;
using System.Collections.Generic;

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
    private const string Shot = "weapons/shotgun_shoot.wav";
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
        sink.Gained[^1].Gain.ShouldBe(
            127f / 255f * 0.99972051f, 1e-6f, "the listener stands on it: the new volume, in whole 255ths, times the curve's start (SoundGainTests)");
    }

    /// <remarks>"S_StartDynamicSound (%s) Ignored, called with pitch 0" (engine.dll x64); a channel already playing is altered before that is asked (B1023).</remarks>
    [Test]
    public void Update_APitchOfNothing_StartsNoneAndStandsTheOnePlaying()
    {
        Run(Sound(55, Loop, volume: 1f, pitch: 0)).Played.ShouldBeEmpty();

        Recording sink = Run(Sound(50, Loop, volume: 1f), Sound(55, Loop, volume: 1f, pitch: 0) with { ChangesPitch = true });
        sink.Played.ShouldBe([Loop]);
        sink.Pitched.ShouldHaveSingleItem().Pitch.ShouldBeInRange(0.00001f, 0.001f, "all but stopped, and not at its usual rate");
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
    /// `0x18008bb10`) hands each queued sound on once, in order, the frame after it is read; a paused frame starts nothing
    /// again. The control: with no host the client has read nothing, so nothing plays.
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

        PlayedWith(heard: null).ShouldBeEmpty("the control: with no host, nothing read");
        PlayedWith(heard).ShouldBe([Other, Loop, Other]);
    }

    /// <summary>
    /// What the host made is played with what it read in the frame's order (D283 group C, B505): the frame from 50 to 60
    /// parses both ticks before it fires the temp entities, so a blast on tick 55 sounds after the host's 55 and its 60 —
    /// once, though the frame is paused on.
    /// </summary>
    [Test]
    public void Update_ABlastBesideTheHostsReads_SoundsOnceAfterTheFramesParse()
    {
        SceneSound[] heard =
        [
            Sound(50, Other, volume: 1f) with { FromServer = true },
            Sound(55, Loop, volume: 1f) with { FromServer = true },
            Sound(60, Other, volume: 1f) with { FromServer = true },
        ];
        SceneSound blast = Sound(55, Third, volume: 1f) with { Order = new ClientSoundOrder(ClientSoundPhase.TempEntities, 0, 0) };

        PlayedWith(heard, made: [blast]).ShouldBe([Other, Loop, Other, Third]);
    }

    /// <remarks>
    /// The distance curve ends at 0.001 and not at 0 (B1038), so what decides is the volume the mixer would hold, which the engine
    /// frees a start for when it is 0 in every speaker (B1021). At soundlevel 75 that is about 5,000 units. To the listener's right, −Y,
    /// the left ear has nothing at all: one ear that hears it is enough. One with a sentence, by the game's cache, is kept however far.
    /// </remarks>
    [TestCase(Shot, 4000f, 0f, false, true)]
    [TestCase(Shot, 0f, -1000f, false, true)]
    [TestCase(Shot, 5500f, 0f, false, false)]
    [TestCase(Shot, 5500f, 0f, true, true)]
    [TestCase(Loop, 5500f, 0f, false, true)]
    public void Update_AStartTooFarToHear_IsKeptOnlyForALoopOrASentence(string name, float x, float y, bool sentence, bool starts)
    {
        using AudioOutput output = AudioOutput.TryCreateLoopback(44100, NullLogger.Instance).ShouldNotBeNull();
        SoundPresenter presenter = Presenter(asked => sentence && asked == name);
        HostReads host = new([Sound(50, name, volume: 1f) with { OriginX = x, OriginY = y }]);

        presenter.Update(output, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0d, host: host);
        presenter.Update(output, 50, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.15d, host: host);

        output.Playing.ShouldBe(starts ? 1 : 0);
        output.Refusal.ShouldBe(starts ? StartRefusal.None : StartRefusal.Silent);
    }

    /// <summary>
    /// **A landing starts the loops the landed host holds and stops those it lacks** (D270): a seek draws the playthrough and
    /// a loop is state, though a skip drops every dynamic sound of its ticks (B550). Playing at 40 are one heal loop and a
    /// second; the host landed on at 400 holds the second and one begun in the skipped ticks, so the first stops, the second
    /// plays on and the third starts, once.
    /// </summary>
    [Test]
    public void Update_ASeekToAHostWithOtherLoops_StopsAndStartsTheDifference()
    {
        static SceneSound Held(int entity, string name) =>
            Sound(10, name, volume: 1f) with { EntityIndex = entity, WaveDraw = new ScriptWaveDraw("WeaponMedigun.HealingWorld", Emitted: false, default) { Kept = true } };

        SceneSound ended = Held(30, Loop);
        SceneSound kept = Held(31, Loop);
        SceneSound begun = Held(32, Other);
        Recording sink = new(NameOf);
        SoundPresenter presenter = Presenter();

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0d, host: new HostReads([], Loops: [ended, kept]));
        sink.Played.ShouldBe([Loop, Loop], "the control: the opening lands on both");

        HostReads landed = new([], Loops: [kept, begun]);
        presenter.Update(sink, 400, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.15d, host: landed);
        presenter.Update(sink, 401, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.3d, host: landed);

        sink.Played.ShouldBe([Loop, Loop, Other]);
        sink.Stopped.ShouldBe([(30, Channel, Loop)]);
    }

    /// <summary>
    /// **A patch's ramp is the host's state** (B1023; `CSoundPatch::Update`, `soundenvelope.cpp:503-560`): each pass that finds a loop at another
    /// volume or pitch changes it where it plays, and one that finds it as it was does nothing.
    /// </summary>
    [Test]
    public void Update_ALoopThatRamps_IsChangedWhereItPlays()
    {
        SceneSound start = Sound(45, Loop, volume: 0f) with { WaveDraw = new ScriptWaveDraw("Weapon_FlameThrower.FireLoop", Emitted: false, default) { Kept = true } };
        SceneSound half = start with { Volume = 0.5f, Pitch = 140, ChangesVolume = true, ChangesPitch = true };
        Recording sink = new(NameOf);
        SoundPresenter presenter = Presenter();
        void Pass(int tick, params SceneSound[] loops) =>
            presenter.Update(sink, tick, (0f, 0f, 0f), (0f, -1f, 0f), now: tick * 0.015d, host: new HostReads([], [start], loops));

        Pass(40);
        Pass(50, start);
        sink.Played.ShouldBe([Loop], "the control: it starts, silent");
        sink.Pitched.ShouldBeEmpty();

        Pass(51, half);
        Pass(52, half);

        sink.Played.ShouldBe([Loop], "never started again");
        sink.Pitched.ShouldHaveSingleItem().Pitch.ShouldBe(1.4f, 0.001f);
        sink.Gained[^1].Gain.ShouldBeGreaterThan(0f);
    }

    /// <summary>Frames at 40, 50, 60 and 60 again (a pause), with what the host heard and made handed to each.</summary>
    private static List<string> PlayedWith(IReadOnlyList<SceneSound>? heard, IReadOnlyList<SceneSound>? made = null)
    {
        Recording sink = new(NameOf);
        SoundPresenter presenter = Presenter();
        HostReads? host = heard is null ? null : new HostReads(heard, made);

        foreach ((int tick, double now) in new[] { (40, 0d), (50, 0.15d), (60, 0.3d), (60, 0.45d) })
        {
            presenter.Update(sink, tick, (0f, 0f, 0f), (0f, -1f, 0f), now, host: host);
        }

        return sink.Played;
    }

    private static SoundPresenter Presenter(Func<string, bool>? sentence = null)
    {
        Dictionary<string, SoundSample> samples = new(StringComparer.Ordinal)
        {
            [Loop] = new(SampleRate: 22050, Channels: 1, Samples: new float[] { 0.5f, -0.5f }, Loops: true),
            [Other] = new(SampleRate: 22050, Channels: 1, Samples: new float[] { 0.25f, -0.25f }, Loops: true),
            [Third] = new(SampleRate: 22050, Channels: 1, Samples: new float[] { 0.1f, -0.1f }, Loops: true),
            [Shot] = new(SampleRate: 22050, Channels: 1, Samples: new float[] { -0.5f, 0.5f }, Loops: false),
        };

        return new(
            new SoundscapeSystem(new ActiveLoops(), _ => null, NullLogger.Instance),
            new ActiveLoops(),
            name => samples.TryGetValue(name, out SoundSample sample) ? sample : null,
            NullLogger.Instance)
        {
            DemoOpen = true,
            HasSentence = sentence ?? (static _ => false),

            // Everything these tests open stays held; a stop asks what is held and loads nothing.
            Held = name => samples.TryGetValue(name, out SoundSample sample) ? sample : null,
        };
    }

    private static Recording Run(params SceneSound[] sounds) => Run(static _ => { }, sounds);

    private static Recording Run(Action<Recording> between, params SceneSound[] sounds)
    {
        SoundPresenter presenter = Presenter();
        HostReads host = new(sounds);

        Recording sink = new(NameOf);

        // The first call is the opening's skip; the second crosses the first start, the third the rest.
        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0d, host: host);
        presenter.Update(sink, 50, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.15d, host: host);
        between(sink);
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.3d, host: host);

        return sink;
    }

    /// <summary>Which sample played, by its first value.</summary>
    private static string NameOf(SoundSample sample) => sample.Samples.Span[0] switch
    {
        > 0.3f => Loop,
        > 0.2f => Other,
        < 0f => Shot,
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
