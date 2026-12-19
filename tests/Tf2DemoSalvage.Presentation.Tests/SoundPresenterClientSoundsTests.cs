using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The sounds the client makes each frame, as they left the view (D214): `AE_CL_PLAYSOUND` from attachment 1
/// (`C_BaseAnimating::FireEvent`, `c_baseanimating.cpp:3988`), TF2's footstep (`C_TFPlayer::FireEvent`,
/// `c_tf_player.cpp:9066`) and a corpse's impacts and scrapes (`CPhysicsSystem::PhysicsSimulate`,
/// `physicssound::PlayImpactSounds`).
/// </summary>
/// <remarks>
/// **What each sound is has its own suites** (`FootstepsConformanceTests`, `PhysicsImpactSoundsConformanceTests`,
/// `PhysicsFrictionSoundsConformanceTests`); asserted here is which events and reports a frame turns into sounds, from
/// where, and that each reaches <see cref="SoundPresenter.Emit"/>.
///
/// **Not here:** the fall that makes the recorder's landing (the host list's, stated here); and a footstep on ground a
/// trace found, which needs a map with a floor and its surface properties.
/// </remarks>
public sealed class SoundPresenterClientSoundsTests
{
    private const int Tick = 100;
    private const int Corpse = 40;
    private const int Walker = 5;
    private const int OnGround = 1 << 0;

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly VphysicsSurfaceProps Surfaces = Parse(
        "\"default\" { \"impacthard\" \"Stone.ImpactHard\" \"impactsoft\" \"Stone.ImpactSoft\" \"audiohardnessfactor\" \"1\" \"impacthardthreshold\" \"0.5\" " +
        "\"scraperough\" \"Stone.ScrapeRough\" \"scrapesmooth\" \"Stone.ScrapeSmooth\" \"audioroughnessfactor\" \"1\" \"scraperoughthreshold\" \"0.5\" } " +
        "\"flesh\" { \"impacthard\" \"Flesh.ImpactHard\" \"impactsoft\" \"Flesh.ImpactSoft\" \"audiohardnessfactor\" \"0.2\" \"impacthardthreshold\" \"0.5\" " +
        "\"scraperough\" \"Flesh.ScrapeRough\" \"scrapesmooth\" \"Flesh.ScrapeSmooth\" \"audioroughnessfactor\" \"0.1\" } " +
        "\"water\" { \"stepleft\" \"Water.StepLeft\" \"stepright\" \"Water.StepRight\" } " +
        "\"wade\" { \"stepleft\" \"Wade.StepLeft\" \"stepright\" \"Wade.StepRight\" }");

    private static readonly (string Name, string Wave)[] Sounds =
    [
        ("Test.Reload", "weapons/reload.wav"),
        ("Flesh.ImpactHard", "physics/flesh/hard.wav"),
        ("Flesh.ImpactSoft", "physics/flesh/soft.wav"),
        ("Stone.ImpactHard", "physics/stone/hard.wav"),
        ("Stone.ImpactSoft", "physics/stone/soft.wav"),
        ("Flesh.ScrapeRough", "physics/flesh/rough.wav"),
        ("Flesh.ScrapeSmooth", "physics/flesh/smooth.wav"),
        ("Stone.ScrapeRough", "physics/stone/rough.wav"),
        ("Stone.ScrapeSmooth", "physics/stone/smooth.wav"),
        ("Water.StepLeft", "player/footsteps/slosh_left.wav"),
        ("Water.StepRight", "player/footsteps/slosh_right.wav"),
        ("Wade.StepLeft", "player/footsteps/wade_left.wav"),
        ("Wade.StepRight", "player/footsteps/wade_right.wav"),
    ];

    private static VphysicsSurfaceProps Parse(string text)
    {
        VphysicsSurfaceProps props = new([]);

        props.ParseSurfaceData(Encoding.Latin1.GetBytes(text));

        return props;
    }

    private static SoundPresenter Presenter(bool scripts = true)
    {
        SoundPresenter presenter = new(
            new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance),
            new ActiveLoops(),
            static _ => null,
            NullLogger.Instance);

        if (scripts)
        {
            byte[] manifest = Encoding.UTF8.GetBytes("\"game_sounds_manifest\"\n{\n\t\"precache_file\" \"scripts/test.txt\"\n}\n");
            byte[] script = Encoding.UTF8.GetBytes(string.Concat(Sounds.Select(
                static sound => $"\"{sound.Name}\"\n{{\n\t\"channel\" \"CHAN_STATIC\"\n\t\"volume\" \"0.8\"\n\t\"wave\" \"{sound.Wave}\"\n}}\n")));

            presenter.Scripts = SoundScriptCatalog.Load(path => path switch
            {
                "scripts/game_sounds_manifest.txt" => manifest,
                "scripts/test.txt" => script,
                _ => null,
            });

            presenter.Scripts.Entries.Count.ShouldBe(Sounds.Length, "the control: the catalog holds every script this file names");
        }

        return presenter;
    }

    private static ClientSoundWorld World(Dictionary<int, Vector3>? roots = null) =>
        new(Empty, null, SolidBrushEntities.None, Surfaces, Surfaces, roots ?? []);

    private static ClientSoundFrame Frame(int tick = Tick, bool silent = false, IMomentSource? source = null, double seconds = 0.015d) =>
        new(null, null, null, tick, Vector3.Zero, source, tick + 0.5d, true, silent, seconds);

    private static FiredAnimationEvent PlaySound(int entity = 9) =>
        new(entity, new StudioEvent(0.5f, SoundPresenter.PlaySoundEvent, StudioEvent.ClientType, "Test.Reload"), (10f, 20f, 30f));

    private static FiredAnimationEvent Step(int entity = Walker) =>
        new(entity, new StudioEvent(0.5f, SoundPresenter.FootstepEvent, StudioEvent.ClientType, "left"), (0f, 0f, 0f));

    [Test]
    public void StepClientSoundsOver_APlaySoundEvent_EmitsItsScriptFromAttachmentOne()
    {
        SoundPresenter presenter = Presenter();
        FakePosedEntities models = new() { Fired = { PlaySound() } };

        models.Numbered[(9, 1)] = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));
        presenter.StepClientSoundsOver(Frame(), World(), models);

        SceneSound sound = presenter.Emitted.ShouldHaveSingleItem();

        sound.Name.ShouldBe("weapons/reload.wav");
        sound.Tick.ShouldBe(Tick);
        sound.EntityIndex.ShouldBe(9);
        (sound.OriginX, sound.OriginY, sound.OriginZ).ShouldBe((1f, 2f, 3f));
    }

    [Test]
    public void StepClientSoundsOver_APlaySoundEventOnAModelWithNoAttachment_EmitsFromTheEventsOrigin()
    {
        SoundPresenter presenter = Presenter();
        FakePosedEntities models = new() { Fired = { PlaySound() } };

        presenter.StepClientSoundsOver(Frame(), World(), models);

        SceneSound sound = presenter.Emitted.ShouldHaveSingleItem();

        (sound.OriginX, sound.OriginY, sound.OriginZ).ShouldBe((10f, 20f, 30f));
    }

    [Test]
    public void StepClientSoundsOver_APassNobodyHears_TakesItsEventsAndNeverSoundsThem()
    {
        SoundPresenter presenter = Presenter();
        FakePosedEntities models = new() { Fired = { PlaySound() } };

        presenter.StepClientSoundsOver(Frame(silent: true), World(), models);

        models.Fired.ShouldBeEmpty("taken before any early return: an event is crossed once");
        presenter.Emitted.ShouldBeEmpty();

        presenter.StepClientSoundsOver(Frame(Tick + 1), World(), models);

        presenter.Emitted.ShouldBeEmpty("dropped, never sounded later");
    }

    /// <summary>The shown moment's players: one walker, and what the presenter asked with.</summary>
    private sealed class Moment(ScenePlayer walker) : IMomentSource
    {
        public (double Tick, bool Interpolating)? Asked { get; private set; }

        public float IntervalPerTick => 0.015f;

        public int? Recorder => null;

        public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true)
        {
            Asked = (tick, interpolating);
            into.Add(walker);
        }

        public void PropsAt(double tick, ICollection<SceneProp> into, int? viewEntity = null, bool interpolating = true)
        {
        }

        public int? RoundStateAt(double tick) => null;

        public void OnNewModel(
            int entityIndex, int serial, string model, IReadOnlyList<bool> looping, bool staticProp, Func<int, bool>? sequenceLoops = null)
        {
        }
    }

    /// <summary>
    /// The recorder's landing is the host list's: what its prediction ran for the first time this host frame
    /// (`PlayStepSound`, `baseplayer_shared.cpp:673-676`), heard once however many presenter frames draw that host frame.
    /// Each host frame here predicts one new landing command, so two host frames are two sounds.
    /// </summary>
    [Test]
    public void StepClientSoundsOver_AHostFramesLanding_SoundsOnceForThatFrame()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(3, string.Empty, damageCustom: 20, corpseLater: [(104, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        int sequence = 0;
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, _, _) => new PredictedFrame(
                    [new PredictedCommand(0, (1f, 2f, 3f), ++sequence) { Landing = (0.85f, "water") }]),
            },
            0.25);
        TimelineMoments moments = new(timeline) { Playback = playback };
        SoundPresenter presenter = Presenter();
        List<int> heard = [];

        for (int tick = 101; tick <= 103; tick++)
        {
            moments.PropsAt(tick, new List<SceneProp>());
            presenter.StepClientSoundsOver(Frame(tick, source: moments), World(), new FakePosedEntities());
            presenter.StepClientSoundsOver(Frame(tick, source: moments), World(), new FakePosedEntities());
            heard.Add(presenter.Emitted.Count);
        }

        int recorder = playback.Host.Entities.ShouldNotBeNull().LocalPlayer;
        sequence.ShouldBeGreaterThan(0, "the control: the host predicted");
        recorder.ShouldBePositive("the control: the demo names a local player");
        heard.ShouldBe([1, 2, 3]);
        presenter.Emitted.ShouldAllBe(sound => sound.Name.StartsWith("player/footsteps/slosh_", StringComparison.Ordinal) && sound.EntityIndex == recorder);
        (presenter.Emitted[0].OriginX, presenter.Emitted[0].OriginY, presenter.Emitted[0].OriginZ).ShouldBe((1f, 2f, 3f));
    }

    private static ScenePlayer Walking(int waterLevel) =>
        new(Walker, 7f, 8f, 9f, Team: 2, Health: 125, PlayerClass: 1, Speed: 350f, Flags: OnGround, WaterLevel: waterLevel, MaxSpeed: 400f);

    [Test]
    public void StepClientSoundsOver_AFootstepWithFeetInWater_IsTheWaterSurfacesStepForThePlayerAsShown()
    {
        SoundPresenter presenter = Presenter();
        FakePosedEntities models = new() { Fired = { Step() } };
        Moment moment = new(Walking(waterLevel: 1));
        DemoTimeline timeline = SyntheticEffects.TimelineWrittenWith(PlayerFlagLayout.Current);

        presenter.StepClientSoundsOver(Frame(source: moment) with { Timeline = timeline }, World(), models);

        SceneSound sound = presenter.Emitted.ShouldHaveSingleItem();

        sound.Name.ShouldStartWith("player/footsteps/slosh_");
        sound.EntityIndex.ShouldBe(Walker);
        (sound.OriginX, sound.OriginY, sound.OriginZ).ShouldBe((7f, 8f, 9f));
        moment.Asked.ShouldBe((Tick + 0.5d, true), "the shown tick, interpolated while playing");
    }

    /// <summary>
    /// **A seek steps the playthrough's feet** (D270; B876 review 7 I, GLM R1): a walker waist-deep, stepping every tick
    /// (event 7001) from 119, whose wade skips every fourth step and whose feet alternate. The playthrough steps each tick by
    /// a played frame's walk; the seek steps the same ticks through the production deals — a light step's to the checkpoint
    /// at 133, its deck saved, a pre-roll's restored from it and stepped through the window, adopted at the landing — and
    /// from 140 both step the same feet: which foot, and which steps the wade skips. The control: a presenter that adopted
    /// nothing (21 steps behind: the skip counter at 1, not 0; the right foot next, not the left) steps others.
    /// </summary>
    [Test]
    public void AdoptDeck_AWaderAcrossACheckpoint_StepsThePlaythroughsFeet()
    {
        const int Start = 119;
        const int Checkpoint = 133;
        const int Target = 140;
        DemoTimeline timeline = SyntheticEffects.TimelineWrittenWith(PlayerFlagLayout.Current);
        Moment wading = new(Walking(waterLevel: 2));
        SoundScriptCatalog scripts = Presenter().Scripts!;

        string Played(SoundPresenter presenter, int tick)
        {
            int before = presenter.Emitted.Count;

            presenter.StepClientSoundsOver(Frame(tick, source: wading) with { Timeline = timeline }, World(), new FakePosedEntities { Fired = { Step() } });

            return presenter.Emitted.Count > before ? presenter.Emitted[^1].Name : "skipped";
        }

        void Dealt(SoundPresenter deals, int from, int to)
        {
            for (int tick = from; tick <= to; tick++)
            {
                deals.EmitAnimationSounds(tick, [Step()], wading);
                deals.DealOnly(tick);
            }
        }

        string[] Next(SoundPresenter presenter) => [.. Enumerable.Range(Target, 8).Select(tick => Played(presenter, tick))];

        SoundPresenter played = Presenter();

        for (int tick = Start; tick < Target; tick++)
        {
            Played(played, tick);
        }

        SoundPresenter light = SoundPresenter.DealsOnly(scripts, [], World(), timeline);
        Dealt(light, Start, Checkpoint);

        SoundPresenter window = SoundPresenter.DealsOnly(scripts, [], World(), timeline);
        window.RestoreDeck(light.SaveDeck());
        window.PositionAt(Checkpoint);
        Dealt(window, Checkpoint + 1, Target - 1);

        SoundPresenter sought = Presenter();
        sought.AdoptDeck(window, Target - 1);

        string[] expected = Next(played);

        expected.ShouldContain("skipped", "the control: the wade skips");
        Next(Presenter()).ShouldNotBe(expected, "the control: a presenter that adopted nothing steps other feet");
        Next(sought).ShouldBe(expected);
    }

    [Test]
    public void StepClientSoundsOver_AFootstepOnAnotherEntityThanTheWalker_IsSilent()
    {
        SoundPresenter presenter = Presenter();
        FakePosedEntities models = new() { Fired = { Step(entity: Walker + 1) } };
        DemoTimeline timeline = SyntheticEffects.TimelineWrittenWith(PlayerFlagLayout.Current);

        presenter.StepClientSoundsOver(Frame(source: new Moment(Walking(waterLevel: 1))) with { Timeline = timeline }, World(), models);

        presenter.Emitted.ShouldBeEmpty("no player at the shown moment carries the event's entity");
    }

    [Test]
    public void StepClientSoundsOver_AFootstepOverNoGround_IsSilent()
    {
        SoundPresenter presenter = Presenter();
        FakePosedEntities models = new() { Fired = { Step() } };
        DemoTimeline timeline = SyntheticEffects.TimelineWrittenWith(PlayerFlagLayout.Current);

        presenter.StepClientSoundsOver(Frame(source: new Moment(Walking(waterLevel: 0))) with { Timeline = timeline }, World(), models);

        presenter.Emitted.ShouldBeEmpty("GetGroundSurface found nothing within 64 units");
    }

    private static PhysicsImpactSound Impact(float volume, Vector3 at) =>
        new(Surfaces.GetSurfaceIndex("flesh"), Surfaces.GetSurfaceIndex("default"), volume, 40000f, at);

    [Test]
    public void StepClientSoundsOver_TwoCorpseImpactsInOneFramesReach_AreMergedIntoOneSoundAndPlayedOnce()
    {
        SoundPresenter presenter = Presenter();
        FakePosedEntities models = new();
        PhysicsImpactSound first = Impact(0.2f, new Vector3(1f, 2f, 3f));
        PhysicsImpactSound second = Impact(0.3f, new Vector3(4f, 5f, 6f));

        presenter.CorpseImpactHeard(Tick - 1, first);
        presenter.CorpseImpactHeard(Tick, second);
        presenter.StepClientSoundsOver(Frame(), World(), models);

        List<PhysicsImpactSound> merged = [];

        PhysicsImpactSoundList.Add(merged, first);
        PhysicsImpactSoundList.Add(merged, second);

        SceneSound expected = PhysicsImpactSounds.For(Tick, merged.ShouldHaveSingleItem(), Surfaces, presenter.Scripts.ShouldNotBeNull().Entries).ShouldNotBeNull();

        presenter.Emitted.ShouldHaveSingleItem().ShouldBe(expected, "m_impactSounds is one list for the frame");

        presenter.StepClientSoundsOver(Frame(Tick + 1), World(), models);

        presenter.Emitted.Count.ShouldBe(1, "consumed");
    }

    /// <summary>
    /// **A seek's deals read the frame's map, not the last one the client sounds stepped** (B876 review 8, 5f): after a load,
    /// the first seek's pre-roll asks <see cref="SoundPresenter.WorldOf"/> with the new map before any frame has stepped it,
    /// and gets the new map's world — where it read the previous map's (`World`, set only by a step). The control: the two
    /// maps' levels are two.
    /// </summary>
    [Test]
    public void WorldOf_ANewMapBeforeAnyFrameStepsIt_IsTheNewMaps()
    {
        SoundPresenter presenter = Presenter();
        EntityModelSet models = new();
        LoadedMap before = SyntheticMap.Read();
        LoadedMap after = SyntheticMap.Read();

        presenter.StepClientSounds(Frame() with { Loaded = before }, models);

        after.Level.ShouldNotBeSameAs(before.Level, "the control: two maps");
        presenter.WorldOf(after, null, models).Level.ShouldBeSameAs(after.Level);
    }

    /// <summary>
    /// **A corpse's impacts deal nothing from the deck** (B876 review 8, item 4, found false): `physicssound::PlayImpactSounds`
    /// reads its script with a plain `GetParametersForSound` and emits the wave it names (`vphysics_sound.h:61, 71, 77`), so
    /// `PhysicsImpactSounds.For` draws with `emitted: false` (B503) and a playthrough's deck is the same with or without them —
    /// which is why the checkpoint pass and a seek's pre-roll, which make no corpse, need not deal them. An impact every third
    /// tick from 100 to 140 on a three-wave script, a frame a tick through the production step and update. The control: the
    /// same script emitted by name (`emitted: true`) moves the deck.
    /// </summary>
    [Test]
    public void Update_CorpseImpactsPlayedFrameAfterFrame_DealNothingFromTheDeck()
    {
        SoundPresenter played = ImpactPresenter();
        string fresh = played.SaveDeck().Fingerprint();
        int impacts = 0;

        for (int tick = 100; tick <= 140; tick++)
        {
            if (tick % 3 == 0)
            {
                played.CorpseImpactHeard(tick, Impact(0.5f, new Vector3(tick, 0f, 0f)));
            }

            played.StepClientSoundsOver(Frame(tick), World(), new FakePosedEntities());
            impacts += played.Emitted.Count;
            played.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, (0f, 0f, 0f), (0f, -1f, 0f), 0d);
        }

        impacts.ShouldBe(13, "the control: every impact (102, 105 … 138) was emitted");
        played.SaveDeck().Fingerprint().ShouldBe(fresh);

        played.Emit(EntitySounds.Emit(141, 0, "Flesh.ImpactSoft", (0f, 0f, 0f), played.Scripts!.Entries, emitted: true, ClientSoundPhase.Physics).ShouldNotBeNull());
        played.Update(new ScriptWaveDeckConformanceTests.Silent(), 141, (0f, 0f, 0f), (0f, -1f, 0f), 0d);

        played.SaveDeck().Fingerprint().ShouldNotBe(fresh, "the control: the script emitted by name deals");
    }

    /// <summary>A presenter whose catalog has the corpse impact scripts with three waves each, so a deal moves the flags.</summary>
    private static SoundPresenter ImpactPresenter()
    {
        SoundPresenter presenter = Presenter(scripts: false);
        byte[] manifest = Encoding.UTF8.GetBytes("\"game_sounds_manifest\"\n{\n\t\"precache_file\" \"scripts/test.txt\"\n}\n");
        byte[] script = Encoding.UTF8.GetBytes(string.Concat(
            new[] { "Flesh.ImpactHard", "Flesh.ImpactSoft" }.Select(static name =>
                $"\"{name}\"\n{{\n\t\"channel\" \"CHAN_STATIC\"\n\t\"rndwave\"\n\t{{\n\t\t\"wave\" \"{name}1.wav\"\n\t\t\"wave\" \"{name}2.wav\"\n\t\t\"wave\" \"{name}3.wav\"\n\t}}\n}}\n")));

        presenter.Scripts = SoundScriptCatalog.Load(path => path switch
        {
            "scripts/game_sounds_manifest.txt" => manifest,
            "scripts/test.txt" => script,
            _ => null,
        });
        presenter.Schedule = new SoundSchedule([]);

        return presenter;
    }

    [TestCase(CorpsePhysics.HearingCatchUp - 1, 1, TestName = "StepClientSoundsOver_ACorpseImpactFifteenTicksOld_IsPlayed")]
    [TestCase(CorpsePhysics.HearingCatchUp, 0, TestName = "StepClientSoundsOver_ACorpseImpactOlderThanTheCatchUp_IsNotPlayed")]
    [TestCase(-1, 0, TestName = "StepClientSoundsOver_ACorpseImpactAheadOfTheFrame_IsNotPlayed")]
    public void StepClientSoundsOver_ACorpseImpactAtAnAge_IsPlayedOnlyInsideTheCatchUp(int ticksOld, int expected)
    {
        SoundPresenter presenter = Presenter();

        presenter.CorpseImpactHeard(Tick - ticksOld, Impact(0.5f, Vector3.Zero));
        presenter.StepClientSoundsOver(Frame(), World(), new FakePosedEntities());

        presenter.Emitted.Count.ShouldBe(expected);
    }

    [Test]
    public void ForgetCorpseSounds_WithImpactsAndScrapesHeard_PlaysNeither()
    {
        SoundPresenter presenter = Presenter();

        presenter.CorpseImpactHeard(Tick, Impact(0.5f, Vector3.Zero));
        presenter.CorpseFrictionHeard(Tick, new CorpseFriction(Corpse, 7750f, Surfaces.GetSurfaceIndex("flesh"), Surfaces.GetSurfaceIndex("default")));
        presenter.ForgetCorpseSounds();
        presenter.StepClientSoundsOver(Frame(), World(), new FakePosedEntities());

        presenter.Emitted.ShouldBeEmpty();
    }

    [Test]
    public void StepClientSoundsOver_ACorpseScrape_StartsItsLoopAtTheCorpsesRoot()
    {
        SoundPresenter presenter = Presenter();

        presenter.CorpseFrictionHeard(Tick, new CorpseFriction(Corpse, 7750f, Surfaces.GetSurfaceIndex("flesh"), Surfaces.GetSurfaceIndex("default")));
        presenter.StepClientSoundsOver(Frame(), World(new Dictionary<int, Vector3> { [Corpse] = new(1f, 2f, 3f) }), new FakePosedEntities());

        SceneSound loop = presenter.Emitted.ShouldHaveSingleItem();

        loop.Name.ShouldBe("physics/flesh/rough.wav");
        loop.EntityIndex.ShouldBe(Corpse);
        loop.IsStop.ShouldBeFalse();
        (loop.OriginX, loop.OriginY, loop.OriginZ).ShouldBe((1f, 2f, 3f));
    }

    [Test]
    public void StepClientSoundsOver_AStepBackwards_ForgetsTheScrapeLoopsSoTheSameScrapeStartsAgain()
    {
        SoundPresenter presenter = Presenter();
        CorpseFriction scrape = new(Corpse, 7750f, Surfaces.GetSurfaceIndex("flesh"), Surfaces.GetSurfaceIndex("default"));

        presenter.CorpseFrictionHeard(Tick, scrape);
        presenter.StepClientSoundsOver(Frame(), World(), new FakePosedEntities());
        presenter.CorpseFrictionHeard(Tick - 10, scrape);
        presenter.StepClientSoundsOver(Frame(Tick - 10), World(), new FakePosedEntities());

        presenter.Emitted.Count(static sound => !sound.IsStop).ShouldBe(2, "a seek back forgets the loop, and the scrape is new again");
    }

    [Test]
    public void StepClientSoundsOver_WithNoScripts_StillTakesTheEventsAndTheCorpsesReports()
    {
        SoundPresenter presenter = Presenter(scripts: false);
        FakePosedEntities models = new() { Fired = { PlaySound() } };

        presenter.CorpseImpactHeard(Tick, Impact(0.5f, Vector3.Zero));
        presenter.StepClientSoundsOver(Frame(), World(), models);

        models.Fired.ShouldBeEmpty();

        presenter.Scripts = Presenter().Scripts;
        presenter.StepClientSoundsOver(Frame(Tick + 1), World(), models);

        presenter.Emitted.ShouldBeEmpty("the impact was consumed by the frame that could not sound it");
    }
}
