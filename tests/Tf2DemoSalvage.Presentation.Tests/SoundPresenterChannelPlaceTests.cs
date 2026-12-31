using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// What the sound presenter tells the sink for the channel steal (B730): each start's origin, the listener, whether its
/// source is the local player, and each followed channel's origin as its entity moves.
/// </summary>
/// <remarks>
/// `SND_PickDynamicChannel` (engine.dll FUN_18002a480) passes over the local player's channels for another source's start
/// (sound services +0x48, FUN_180018f30: `source == player slot + 1`), and weighs the squared distances of the new
/// sound's origin and a busy channel's `ch->origin` from the listener, the latter moved by `SND_Spatialize` each frame.
/// </remarks>
public sealed class SoundPresenterChannelPlaceTests
{
    private const int Player = 1;
    private const int Other = 7;

    [Test]
    public void Update_StartsFromThePlayerAndAnother_PlaceEachAtItsOriginAndOnlyThePlayersAsThePlayers()
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(
            origins: null,
            new SceneSound(50, "ui/a.wav", 1, Player, 0, 1f, 75, 100, 0f, 10f, 20f, 30f),
            new SceneSound(51, "ui/b.wav", 1, Other, 0, 1f, 75, 100, 0f, -5f, 0f, 2f));
        presenter.LocalPlayer = Player;

        presenter.Update(sink, 40, (1f, 2f, 3f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 60, (1f, 2f, 3f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));

        sink.Places.ShouldBe(
        [
            new SoundPlace((10f, 20f, 30f), (1f, 2f, 3f), FromLocalPlayer: true) { Mix = new MixSource("ui/a.wav", "CTFPlayer", 75) },

            // What its mix groups are decided by (B1019): the name as sent, the class of whoever makes it, its soundlevel.
            new SoundPlace((-5f, 0f, 2f), (1f, 2f, 3f), FromLocalPlayer: false) { Mix = new MixSource("ui/b.wav", null, 75) },
        ]);
    }

    /// <summary>
    /// `AE_CL_PLAYSOUND` (`c_baseanimating.cpp:3988-4005`) plays from attachment 1 of a model with any, else from the entity's
    /// origin; the host makes it at the origin and marks it, and the models drawn know the attachment.
    /// </summary>
    /// <param name="attached">Whether the model drawn has attachment 1.</param>
    /// <param name="marked">Whether the sound asks for it.</param>
    /// <param name="x">Where it is placed.</param>
    [TestCase(true, true, 1f)]
    [TestCase(false, true, 10f)]
    [TestCase(true, false, 10f)]
    public void Update_AMadeSoundFromAnAttachment_IsPlacedAtAttachmentOneWhereTheModelHasIt(bool attached, bool marked, float x)
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(origins: null);
        FakePosedEntities models = new();
        SceneSound made = new(50, "ui/a.wav", 1, Other, 0, 1f, 75, 100, 0f, 10f, 20f, 30f) { FromAttachment = marked };

        if (attached)
        {
            models.Numbered[(Other, 1)] = Content.Assets.ParticleControlPoint.Unoriented(new System.Numerics.Vector3(1f, 2f, 3f));
        }

        presenter.PosedEntities = models;
        presenter.Scripts = SoundScriptCatalog.Load(static _ => null);
        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: new HostReads([], Made: [made]));
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: new HostReads([], Made: [made]));

        sink.Places.ShouldHaveSingleItem().Origin.ShouldNotBeNull().X.ShouldBe(x);
    }

    /// <summary>
    /// What the HUD plays is as loud wherever the ears are, though its script names a soundlevel (B1341): both ears' 0.9 summed into each, as `SND_Spatialize` does for
    /// the listener's own at mono weight 1, which TF2's film of the announcer measures. The control is the same script from the world, which is at its
    /// middle and fades.
    /// </summary>
    [Test]
    public void Emit_AHudSoundFarFromTheWorldsMiddle_IsAsLoudAsInItsFile()
    {
        Dictionary<string, SoundScriptEntry> scripts = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Announcer.Test"] = new SoundScriptEntry("Announcer.Test", 2, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["vo/a.wav"]),
        };
        SceneSound made = HudSounds.Emit(50, "Announcer.Test", scripts).ShouldNotBeNull();
        SceneSound dealt = new ScriptWaveDeck().Dealt(made, scripts).ShouldNotBeNull();
        SceneSound world = new ScriptWaveDeck().Dealt(made with { EntityIndex = 0 }, scripts).ShouldNotBeNull();

        (made.SoundLevel, dealt.SoundLevel, world.SoundLevel).ShouldBe((0, 0, 75));

        Sink sink = new();
        SoundPresenter presenter = Presenter(origins: null, dealt with { WaveDraw = null }, world with { WaveDraw = null, Tick = 51 });
        presenter.Update(sink, 40, (4000f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 60, (4000f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));

        sink.Ears.Count.ShouldBe(2);
        (sink.Ears[0].Gain, sink.Ears[0].Left, sink.Ears[0].Right).ShouldBe((1f, 1.8f, 1.8f));
        sink.Places[0].FromLocalPlayer.ShouldBeTrue();
        sink.Ears[1].Gain.ShouldBeLessThan(0.05f, "the control");
    }

    [Test]
    public void Update_WithNoLocalPlayer_PlacesNoStartAsThePlayers()
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(origins: null, new SceneSound(50, "ui/a.wav", 1, Player, 0, 1f, 75, 100, 0f, 0f, 0f, 0f));

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));

        sink.Places.ShouldHaveSingleItem().FromLocalPlayer.ShouldBeFalse();
    }

    [Test]
    public void Update_AFollowedChannelsEntityMoving_MovesItsVoiceEachPass()
    {
        Sink sink = new();
        (float X, float Y, float Z) at = (5f, 0f, 0f);
        SoundPresenter presenter = Presenter(
            origins: entity => entity == Other ? (at.X, at.Y, at.Z, 0f) : null,
            new SceneSound(50, "ambient/hum_loop.wav", 1, Other, 0, 1f, 75, 100, 0f, 0f, 0f, 0f));

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));
        at = (9f, 1f, 2f);
        presenter.Update(sink, 61, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.61, host: Heard(presenter));

        sink.Moves[^1].ShouldBe((1, (9f, 1f, 2f)));
    }

    /// <remarks>
    /// `SND_Spatialize` hands the client the listener of the frame it asks in (engine.dll 0x180029440, `vListenerOrigin`), which a
    /// train's sound is placed by (B1028): at its start, on a later pass, and on a skip's frames.
    /// </remarks>
    [Test]
    public void Listener_WhenAnEntitysPlaceIsAsked_IsThePassesOwn()
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(
            origins: null, new SceneSound(50, "ambient/hum_loop.wav", 1, Other, 0, 1f, 75, 100, 0f, 0f, 0f, 0f));
        presenter.EntityOrigin = (entity, _) => entity == Other ? (presenter.Listener.X, 0f, 0f, 0f) : null;

        presenter.Update(sink, 40, (1f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 60, (2f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));
        presenter.Update(sink, 61, (3f, 0f, 0f), (0f, -1f, 0f), now: 0.61, host: Heard(presenter));
        presenter.FollowListener(sink, (4f, 0f, 0f), (0f, -1f, 0f));

        sink.Places.ShouldHaveSingleItem().Origin.ShouldNotBeNull().X.ShouldBe(2f);
        sink.Moves.ConvertAll(static move => move.Origin.X).ShouldBe([3f, 4f]);
    }

    /// <remarks>
    /// **A landing's own starts are placed at the landing's tick** (B793), as every pass's are (B724). (B876: the case with a
    /// skip batch read before the landing is superseded with TF2's skip batches.)
    /// </remarks>
    [TestCase(ExpectedResult = 1000f)]
    public float Update_ALanding_PlacesItsOwnStartAtTheLandingsTick()
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(
            origins: null,
            new SceneSound(1000, "ambient/bell.wav", 1, Other, SoundScript.StaticChannel, 1f, 75, 100, 0f, 0f, 0f, 0f));
        presenter.EntityOrigin = (entity, tick) => entity == Other ? ((float)tick, 0f, 0f, 0f) : null;

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 41, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.41, host: Heard(presenter));
        presenter.Update(sink, 1000, (0f, 0f, 0f), (0f, -1f, 0f), now: 15.0, host: Heard(presenter));

        return sink.Places.ShouldHaveSingleItem().Origin.ShouldNotBeNull().X;
    }

    /// <remarks>The follow half of B793: a channel playing through the skip is moved, at the landing, to where its entity is then.</remarks>
    [TestCase(ExpectedResult = 1000f)]
    public float Update_ALanding_FollowsAPlayingChannelAtTheLandingsTick()
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(
            origins: null,
            new SceneSound(41, "ambient/hum_loop.wav", 1, Other, 0, 1f, 75, 100, 0f, 0f, 0f, 0f));
        presenter.EntityOrigin = (entity, tick) => entity == Other ? ((float)tick, 0f, 0f, 0f) : null;

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 41, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.41, host: Heard(presenter));
        presenter.Update(sink, 1000, (0f, 0f, 0f), (0f, -1f, 0f), now: 15.0, host: Heard(presenter));

        return sink.Moves[^1].Origin.X;
    }

    /// <remarks>
    /// `CL_DispatchSound` (engine.dll FUN_18008caf0, 0x18008cd57-0x18008cd9c): `params.delay` is the sound's own delay, but
    /// with `SND_DELAY` (`test cl, 0x10`) and a delay above -0.1f (`comiss`, 0x18037b9dc) it is
    /// `S_ComputeDelayForSoundtime( delay + last server tick time − (ticks this frame − 1) × interval, CLOCK_SYNC_SERVER )`,
    /// which the sink's mixer clock answers (B732). Ticks this frame is 1 on a demo: `_Host_RunFrame` (FUN_1801a5eb0) sets
    /// `DAT_180472a74 = 1` on its single-threaded path (0x1801a62c3), which `FUN_1801a4860` picks without a local server.
    /// </remarks>
    [Test]
    public void Update_DelayedStarts_AskTheSinkOnlyForSndDelayAboveMinusATenthAtTheTicksOwnTime()
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(
            origins: null,
            new SceneSound(50, "ui/a.wav", 1, Other, 0, 1f, 75, 100, -0.05f, 0f, 0f, 0f) { FromServer = true },
            new SceneSound(51, "ui/b.wav", 1, Other, 1, 1f, 75, 100, 0.03f, 0f, 0f, 0f) { ServerTimed = true },
            new SceneSound(52, "ui/c.wav", 1, Other, 3, 1f, 75, 100, -0.1f, 0f, 0f, 0f) { ServerTimed = true });
        presenter.SecondsPerTick = () => 0.015f;
        presenter.DelaySoundShift = () => 0.04f;

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 52, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));

        sink.Places.Count.ShouldBe(3);
        sink.Times.ShouldHaveSingleItem().Shift.ShouldBe(0.04f, "the user's snd_delay_sound_shift, read at the start");
        sink.Places[0].Delay.ShouldBe(-0.05f, "no SND_DELAY: the delay as sent");
        sink.Places[0].FromServer.ShouldBeTrue();
        sink.Places[1].FromServer.ShouldBeFalse("the control: carried, not assumed");

        // Twelve ticks crossed this pass, and still no step back: one tick a frame on the engine's path.
        ServerSoundTime time = sink.Times.ShouldHaveSingleItem();
        time.Time.ShouldBe(0.03f + (51 * 0.015f), 1e-5f);
        time.IntervalPerTick.ShouldBe(0.015f);
        sink.Places[1].Delay.ShouldBe(Sink.FirstDelay, "the sink's answer is the delay");

        sink.Places[2].Delay.ShouldBe(-0.1f, "-0.1 is not above -0.1: the delay as sent, a skip ahead");
    }

    /// <remarks>
    /// The engine asks the clock once, in `CL_DispatchSound`, and a channel waiting on its wave keeps that delay; its mixer
    /// pays the wait only once the channel mixes (FUN_18003f2c0 leaves an unready mixer out of the pass). A sound retried
    /// here carries the delay its own pass got.
    /// </remarks>
    [Test]
    public void Update_ASndDelayStartWaitingOnItsWave_KeepsTheDelayItsOwnPassGot()
    {
        Sink sink = new();
        bool arrived = false;
        SoundSample tone = new(22050, 1, new float[] { 0.5f, -0.5f });
        SoundPresenter presenter = Opened(
            new SoundPresenter(
                new SoundscapeSystem(new ActiveLoops(), _ => null, NullLogger.Instance),
                new ActiveLoops(),
                name => arrived ? tone with { Key = name } : null,
                NullLogger.Instance)
            {
                Loading = _ => !arrived,
            },
            new SceneSound(51, "ui/b.wav", 1, Other, 1, 1f, 75, 100, 0.03f, 0f, 0f, 0f) { ServerTimed = true });

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 52, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));
        sink.Places.ShouldBeEmpty("the control: waiting on its wave");

        arrived = true;
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.7, host: Heard(presenter));

        sink.Times.Count.ShouldBe(1, "asked once, at dispatch");
        sink.Places.ShouldHaveSingleItem().Delay.ShouldBe(Sink.FirstDelay);
    }

    /// <remarks>
    /// `SND_SPEAKER` goes to the sink with the start, looping wave or not: the engine's refusal of a speaker's loop comes
    /// after the channel pick has stopped what the channel held (FUN_18002e6e0, 0x18002ec0a), so it is the sink's to make
    /// (`AudioOutputSpeakerLoopConformanceTests`), not a start the presenter withholds (B724).
    /// </remarks>
    [Test]
    public void Update_AStart_TellsTheSinkWhetherASpeakerPlaysIt()
    {
        Sink sink = new();
        SoundPresenter presenter = Presenter(
            origins: null,
            new SceneSound(50, "ambient/hum_loop.wav", 1, Other, 4, 1f, 75, 100, 0f, 0f, 0f, 0f) { ThroughSpeaker = true },
            new SceneSound(51, "ambient/fan_loop.wav", 1, Other, 3, 1f, 75, 100, 0f, 0f, 0f, 0f));

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));

        sink.Places.Count.ShouldBe(2, "a speaker's loop still reaches the sink");
        sink.Places[0].Speaker.ShouldBeTrue();
        sink.Places[1].Speaker.ShouldBeFalse("the control: carried, not assumed");
    }

    [TestCase(StartRefusal.LoopKept)]
    [TestCase(StartRefusal.SpeakerLoop)]
    public void Update_AStartTheSinkRefuses_LogsTheSinksReason(StartRefusal refusal)
    {
        Sink sink = new() { Refuses = refusal };
        RecordingLogger log = new();
        SoundSample tone = new(22050, 1, new float[] { 0.5f, -0.5f });
        SoundPresenter presenter = Opened(
            new SoundPresenter(
                new SoundscapeSystem(new ActiveLoops(), _ => null, NullLogger.Instance),
                new ActiveLoops(),
                name => tone with { Key = name },
                log),
            new SceneSound(50, "ui/a.wav", 1, Other, 1, 1f, 75, 100, 0f, 0f, 0f, 0f));

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));

        sink.Places.ShouldHaveSingleItem("the control: the start reached the sink");
        log.Count($"sound started no voice ({refusal})").ShouldBe(1);
    }

    /// <remarks>
    /// The stop line is the instrument B903's CritPower loop was lined up with TF2's `snd_showstart` by, so what it says it
    /// stopped is the branch the stop took: the sink's voice first, then a start still waiting for its data (finding 90).
    /// </remarks>
    [TestCase(9, false, "stopped a voice")]
    [TestCase(0, true, "stopped a waiting start")]
    [TestCase(0, false, "stopped nothing")]
    public void Update_AStop_LogsWhatItStopped(int silences, bool loading, string expected)
    {
        Sink sink = new() { Silences = silences };
        RecordingLogger log = new();
        SoundSample tone = new(22050, 1, new float[] { 0.5f, -0.5f });
        SoundPresenter presenter = Opened(
            new SoundPresenter(
                new SoundscapeSystem(new ActiveLoops(), _ => null, NullLogger.Instance),
                new ActiveLoops(),
                name => loading ? null : tone with { Key = name },
                log)
            {
                Loading = _ => loading,
            },
            new SceneSound(50, "ui/a.wav", 1, Other, 1, 1f, 75, 100, 0f, 0f, 0f, 0f),
            new SceneSound(55, "ui/a.wav", 1, Other, 1, 1f, 75, 100, 0f, 0f, 0f, 0f) { IsStop = true });

        presenter.Update(sink, 40, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.4, host: Heard(presenter));
        presenter.Update(sink, 60, (0f, 0f, 0f), (0f, -1f, 0f), now: 0.6, host: Heard(presenter));

        log.Lines.Where(line => line.Message.StartsWith("sound stop tick 55 ui/a.wav", StringComparison.Ordinal))
            .ShouldHaveSingleItem().Message.ShouldEndWith($" : {expected}");
    }

    private static SoundPresenter Presenter(Func<int, (float X, float Y, float Z, float Radius)?>? origins, params SceneSound[] sounds)
    {
        SoundSample tone = new(22050, 1, new float[] { 0.5f, -0.5f });

        return Opened(
            new SoundPresenter(
                new SoundscapeSystem(new ActiveLoops(), _ => null, NullLogger.Instance),
                new ActiveLoops(),
                name => tone with { Key = name, Loops = name.EndsWith("_loop.wav", StringComparison.Ordinal) },
                NullLogger.Instance)
            {
                EntityOrigin = (entity, _) => origins?.Invoke(entity),
                ClassOf = static entity => entity == Player ? "CTFPlayer" : null,
            },
            sounds);
    }

    /// <summary>What each presenter's host has read, handed to every pass (`DemoHost.Sounds`).</summary>
    private static readonly ConditionalWeakTable<SoundPresenter, StrongBox<HostReads>> HeardBy = [];

    /// <summary>A presenter with a demo open whose host has read <paramref name="sounds"/>.</summary>
    private static SoundPresenter Opened(SoundPresenter presenter, params SceneSound[] sounds)
    {
        presenter.DemoOpen = true;
        HeardBy.AddOrUpdate(presenter, new StrongBox<HostReads>(new HostReads(sounds)));

        return presenter;
    }

    /// <summary>What the presenter's host has read.</summary>
    private static HostReads Heard(SoundPresenter presenter) => HeardBy.TryGetValue(presenter, out StrongBox<HostReads>? heard) ? heard.Value : new([]);

    private sealed class Sink : IAudioSink
    {
        /// <summary>The first delay <see cref="DelayFor"/> answers; the nth is n times it, so a second ask shows.</summary>
        public const float FirstDelay = 0.07f;

        private int _voices;

        public List<SoundPlace> Places { get; } = [];

        public List<(float Gain, float Left, float Right)> Ears { get; } = [];

        public List<ServerSoundTime> Times { get; } = [];

        /// <summary>When set, every start answers 0 and this is the reason.</summary>
        public StartRefusal Refuses { get; init; }

        public StartRefusal Refusal => Refuses;

        /// <summary>The voice every stop by name answers it silenced; 0, nothing.</summary>
        public int Silences { get; init; }

        public float DelayFor(ServerSoundTime time)
        {
            Times.Add(time);

            return FirstDelay * Times.Count;
        }

        public List<(int Voice, (float X, float Y, float Z) Origin)> Moves { get; } = [];

        public float MasterGain { get; set; } = 1f;

        public bool HandsOutVoices => true;

        public int Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel) =>
            throw new InvalidOperationException("the presenter starts every sound with its place");

        public int PlayAt(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel, SoundPlace place)
        {
            Places.Add(place);
            Ears.Add((gain, leftPan, rightPan));

            return Refuses == StartRefusal.None ? ++_voices : 0;
        }

        public void MoveVoice(int voice, (float X, float Y, float Z) origin) => Moves.Add((voice, origin));

        public bool SetGain(int entity, int channel, float gain) => true;

        public bool SetVoiceGain(int voice, float gain) => true;

        public bool SetVoicePitch(int voice, float pitch) => true;

        public bool SetPitch(int entity, int channel, float pitch) => true;

        public void SilenceAll()
        {
            // Nothing is held.
        }

        public int Reclaim() => 0;

        public void Silence(int entity, int channel)
        {
            // Nothing is held.
        }

        public int Silence(int entity, int channel, SoundSample sample) => Silences;
    }
}
