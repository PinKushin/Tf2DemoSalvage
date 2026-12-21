using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// A corpse's impacts and scrapes, the sounds the client's own physics makes each frame
/// (`CPhysicsSystem::PhysicsSimulate`, `physicssound::PlayImpactSounds`), as they left the view (D214).
/// </summary>
/// <remarks>
/// **What each sound is has its own suites** (`PhysicsImpactSoundsConformanceTests`,
/// `PhysicsFrictionSoundsConformanceTests`); asserted here is which reports a frame turns into sounds, from where, and that
/// each reaches <see cref="SoundPresenter.Emit"/>. The sounds an entity's own frame makes — an animation event's, a
/// footstep's, a landing's — are the host's (<see cref="EntityFrameSoundsTests"/>).
/// </remarks>
public sealed class SoundPresenterClientSoundsTests
{
    private const int Tick = 100;
    private const int Corpse = 40;
    private const double FrameSeconds = 0.015d;

    private static readonly VphysicsSurfaceProps Surfaces = Parse(
        "\"default\" { \"impacthard\" \"Stone.ImpactHard\" \"impactsoft\" \"Stone.ImpactSoft\" \"audiohardnessfactor\" \"1\" \"impacthardthreshold\" \"0.5\" " +
        "\"scraperough\" \"Stone.ScrapeRough\" \"scrapesmooth\" \"Stone.ScrapeSmooth\" \"audioroughnessfactor\" \"1\" \"scraperoughthreshold\" \"0.5\" } " +
        "\"flesh\" { \"impacthard\" \"Flesh.ImpactHard\" \"impactsoft\" \"Flesh.ImpactSoft\" \"audiohardnessfactor\" \"0.2\" \"impacthardthreshold\" \"0.5\" " +
        "\"scraperough\" \"Flesh.ScrapeRough\" \"scrapesmooth\" \"Flesh.ScrapeSmooth\" \"audioroughnessfactor\" \"0.1\" }");

    private static readonly (string Name, string Wave)[] Sounds =
    [
        ("Flesh.ImpactHard", "physics/flesh/hard.wav"),
        ("Flesh.ImpactSoft", "physics/flesh/soft.wav"),
        ("Stone.ImpactHard", "physics/stone/hard.wav"),
        ("Stone.ImpactSoft", "physics/stone/soft.wav"),
        ("Flesh.ScrapeRough", "physics/flesh/rough.wav"),
        ("Flesh.ScrapeSmooth", "physics/flesh/smooth.wav"),
        ("Stone.ScrapeRough", "physics/stone/rough.wav"),
        ("Stone.ScrapeSmooth", "physics/stone/smooth.wav"),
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

    /// <summary>One played frame of the client's own sounds.</summary>
    private static void Step(SoundPresenter presenter, int tick = Tick, Dictionary<int, Vector3>? roots = null) =>
        presenter.StepClientSoundsOver(tick, FrameSeconds, new CorpseSoundWorld(Surfaces, roots ?? []), new FakePosedEntities());

    private static PhysicsImpactSound Impact(float volume, Vector3 at) =>
        new(Surfaces.GetSurfaceIndex("flesh"), Surfaces.GetSurfaceIndex("default"), volume, 40000f, at);

    [Test]
    public void StepClientSoundsOver_TwoCorpseImpactsInOneFramesReach_AreMergedIntoOneSoundAndPlayedOnce()
    {
        SoundPresenter presenter = Presenter();
        PhysicsImpactSound first = Impact(0.2f, new Vector3(1f, 2f, 3f));
        PhysicsImpactSound second = Impact(0.3f, new Vector3(4f, 5f, 6f));

        presenter.CorpseImpactHeard(Tick - 1, first);
        presenter.CorpseImpactHeard(Tick, second);
        Step(presenter);

        List<PhysicsImpactSound> merged = [];

        PhysicsImpactSoundList.Add(merged, first);
        PhysicsImpactSoundList.Add(merged, second);

        SceneSound expected = PhysicsImpactSounds.For(Tick, merged.ShouldHaveSingleItem(), Surfaces, presenter.Scripts.ShouldNotBeNull().Entries).ShouldNotBeNull();

        presenter.Emitted.ShouldHaveSingleItem().ShouldBe(expected, "m_impactSounds is one list for the frame");

        Step(presenter, Tick + 1);

        presenter.Emitted.Count.ShouldBe(1, "consumed");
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

            Step(played, tick);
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
        presenter.DemoOpen = true;

        return presenter;
    }

    [TestCase(CorpsePhysics.HearingCatchUp - 1, 1, TestName = "StepClientSoundsOver_ACorpseImpactFifteenTicksOld_IsPlayed")]
    [TestCase(CorpsePhysics.HearingCatchUp, 0, TestName = "StepClientSoundsOver_ACorpseImpactOlderThanTheCatchUp_IsNotPlayed")]
    [TestCase(-1, 0, TestName = "StepClientSoundsOver_ACorpseImpactAheadOfTheFrame_IsNotPlayed")]
    public void StepClientSoundsOver_ACorpseImpactAtAnAge_IsPlayedOnlyInsideTheCatchUp(int ticksOld, int expected)
    {
        SoundPresenter presenter = Presenter();

        presenter.CorpseImpactHeard(Tick - ticksOld, Impact(0.5f, Vector3.Zero));
        Step(presenter);

        presenter.Emitted.Count.ShouldBe(expected);
    }

    [Test]
    public void ForgetCorpseSounds_WithImpactsAndScrapesHeard_PlaysNeither()
    {
        SoundPresenter presenter = Presenter();

        presenter.CorpseImpactHeard(Tick, Impact(0.5f, Vector3.Zero));
        presenter.CorpseFrictionHeard(Tick, Scrape());
        presenter.ForgetCorpseSounds();
        Step(presenter);

        presenter.Emitted.ShouldBeEmpty();
    }

    private static CorpseFriction Scrape() =>
        new(Corpse, 7750f, Surfaces.GetSurfaceIndex("flesh"), Surfaces.GetSurfaceIndex("default"));

    [Test]
    public void StepClientSoundsOver_ACorpseScrape_StartsItsLoopAtTheCorpsesRoot()
    {
        SoundPresenter presenter = Presenter();

        presenter.CorpseFrictionHeard(Tick, Scrape());
        Step(presenter, roots: new Dictionary<int, Vector3> { [Corpse] = new(1f, 2f, 3f) });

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

        presenter.CorpseFrictionHeard(Tick, Scrape());
        Step(presenter);
        presenter.CorpseFrictionHeard(Tick - 10, Scrape());
        Step(presenter, Tick - 10);

        presenter.Emitted.Count(static sound => !sound.IsStop).ShouldBe(2, "a seek back forgets the loop, and the scrape is new again");
    }

    [Test]
    public void StepClientSoundsOver_WithNoScripts_StillTakesTheCorpsesReports()
    {
        SoundPresenter presenter = Presenter(scripts: false);

        presenter.CorpseImpactHeard(Tick, Impact(0.5f, Vector3.Zero));
        Step(presenter);

        presenter.Scripts = Presenter().Scripts;
        Step(presenter, Tick + 1);

        presenter.Emitted.ShouldBeEmpty("the impact was consumed by the frame that could not sound it");
    }
}
