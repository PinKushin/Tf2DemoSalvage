using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **A decapitation is dealt by a seek as a played frame plays it** (D283 group F, review round 10; D270): only for a corpse
/// the list built (`C_TFRagdoll::OnDataChanged`, `c_tf_player.cpp:1239-1245`), and once.
/// </summary>
public sealed class SoundPresenterDecapitationDealsTests
{
    private const int First = 100;
    private const int Landing = 140;
    private const int Last = 160;

    private static readonly (float X, float Y, float Z) Ears = (0f, 0f, 0f);

    private static readonly (float X, float Y, float Z) EarsRight = (0f, -1f, 0f);

    /// <summary>A decapitation of <paramref name="entity"/>'s corpse at <paramref name="tick"/>, drawing wave <paramref name="draw"/>.</summary>
    private static SceneSound Decapitation(int tick, int draw, int entity) =>
        ScriptWaveDeckConformanceTests.Dealt(tick, draw) with { Script = DecapitationSounds.Name, EntityIndex = entity };

    /// <summary>A corpse of <paramref name="entity"/> made at <paramref name="tick"/>: built, or a placeholder ending before it starts.</summary>
    private static SceneRagdoll Corpse(int entity, int tick, bool built) =>
        new(entity, 1, null, null, 0f, 0f, 0f, false, false, false, false, tick, built ? int.MaxValue : tick - 1);

    private static SoundPresenter Presenter(IReadOnlyList<SceneSound> sounds, List<string>? played = null)
    {
        SoundPresenter presenter = ScriptWaveDeckConformanceTests.Presenter(played ?? [], ScriptWaveDeckConformanceTests.Entry(0, "a.wav", "b.wav", "c.wav"));
        presenter.Schedule = new SoundSchedule(sounds);

        return presenter;
    }

    private static void Play(SoundPresenter presenter, int from, int to, IReadOnlyList<SceneRagdoll> corpses)
    {
        for (int tick = from; tick <= to; tick++)
        {
            presenter.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, Ears, EarsRight, now: 0d, corpses: corpses);
        }
    }

    /// <summary>
    /// **A seek lands with the playthrough's deck when a decapitation's corpse was never built** (review round 10, Fable):
    /// played one frame a tick, a placeholder's decapitation is never dealt; the seek's pre-roll (`DealOnly`, its timeline's
    /// corpses) and its landing (`DealRebuiltLanding`, the drawn list) deal the same. One placeholder before the landing, one
    /// on it. The control: a timeline that built the first corpse deals its sound, and the deck differs.
    /// </summary>
    [Test]
    public void AdoptDeck_ADecapitationNeverBuilt_LandsWithThePlaythroughsDeck()
    {
        SceneSound[] sounds =
        [
            ScriptWaveDeckConformanceTests.Dealt(110, 0), Decapitation(120, 1, 7), ScriptWaveDeckConformanceTests.Dealt(130, 2),
            Decapitation(Landing, 1, 8), ScriptWaveDeckConformanceTests.Dealt(150, 3),
        ];
        SceneRagdoll[] corpses = [Corpse(7, 120, built: false), Corpse(8, Landing, built: false)];

        SoundPresenter played = Presenter(sounds);
        Play(played, First, Last, corpses);

        string Sought(IReadOnlyList<SceneRagdoll> timelines)
        {
            SoundPresenter window = Presenter(sounds);
            SoundPresenter deals = SoundPresenter.DealsOnly(window.Scripts!, sounds, timeline: DemoTimeline.ForTracks([], corpses: timelines));
            for (int tick = First; tick < Landing; tick++)
            {
                deals.DealOnly(tick);
            }

            window.AdoptDeck(deals, Landing - 1);
            Play(window, Landing, Last, corpses);

            return window.SaveDeck().Fingerprint();
        }

        Sought([Corpse(7, 120, built: true), corpses[1]]).ShouldNotBe(played.SaveDeck().Fingerprint(), "the control: a built corpse's sound is dealt");
        Sought(corpses).ShouldBe(played.SaveDeck().Fingerprint());
    }

    /// <summary>
    /// **A decapitation waiting across a landing plays as the playthrough plays it** (rounds 10 to 15; D270): the drawn list
    /// does not read the corpse until 51, so the playthrough, played one frame a tick from 40, queues the sound at its tick
    /// and plays it once at 51. A seek's pre-roll waits on the same list (`DealOnly`'s drawn corpses), and its landing at 50
    /// adopts what still waits: a sound before the landing (49) and one at it (50). A paused snap's pre-roll runs through
    /// its own tick and lands with no skip (`CritPowerSounds`, B903 review 14), so what waited on the presenter before it is
    /// forgotten only by the landing taking the pre-roll's list in its place (round 14, Sonnet; round 15, Fable). The
    /// control: with no landing, it plays once. Each ends with the playthrough's deck.
    /// </summary>
    /// <param name="made">The decapitation's tick.</param>
    /// <param name="lands">Whether a seek lands between the queueing frame and the one that builds the corpse.</param>
    /// <param name="skips">Whether the landing is a seek's, with its skip, or a paused snap's, with none.</param>
    [TestCase(50, false, true, TestName = "Update_ADecapitationWaitingWithNoLanding_PlaysOnceWhenItsCorpseIsBuilt")]
    [TestCase(49, true, true, TestName = "Update_ADecapitationWaitingBeforeASeeksLanding_PlaysOnceWithThePlaythroughsDeck")]
    [TestCase(50, true, true, TestName = "Update_ADecapitationWaitingAtASeeksLanding_PlaysOnceWithThePlaythroughsDeck")]
    [TestCase(49, true, false, TestName = "Update_ADecapitationWaitingBeforeAPausedSnap_PlaysOnceWithThePlaythroughsDeck")]
    [TestCase(50, true, false, TestName = "Update_ADecapitationWaitingAtAPausedSnapsOwnTick_PlaysOnceWithThePlaythroughsDeck")]
    public void Update_ADecapitationWaitingAcrossALanding_PlaysAsThePlaythroughDoes(int made, bool lands, bool skips)
    {
        SceneSound[] sounds = [Decapitation(made, 0, 7)];
        SceneRagdoll[] built = [Corpse(7, made, built: true)];
        List<string> opened = [];
        List<string> heard = [];
        SoundPresenter presenter = Presenter(sounds, opened);
        SoundPresenter played = Presenter(sounds, heard);

        Play(presenter, 40, 50, []);
        Play(played, 40, 50, []);

        if (lands)
        {
            Land(presenter, sounds, [], 50, skips);
        }

        Play(presenter, 51, 51, built);
        Play(played, 51, 51, built);

        heard.Count.ShouldBe(1, "the playthrough plays it once, when its corpse is built");
        opened.Count.ShouldBe(1);
        presenter.SaveDeck().Fingerprint().ShouldBe(played.SaveDeck().Fingerprint());
    }

    /// <summary>
    /// **A seek back forgets a decapitation queued past where it lands** (review round 12, Fable): queued at 60 for a corpse
    /// not read, then a seek back lands at 50; play crosses 60 again and queues it again, and the corpse built at 61 plays
    /// it once, with the deck of a playthrough that read the corpse at 61. Kept from before the seek, it would play twice:
    /// the landing's skip (`DecapitationSounds.Kept`) and `DealRebuiltLanding` each forget it, so only with both removed
    /// does it play twice.
    /// </summary>
    [Test]
    public void Update_ADecapitationQueuedPastASeekBack_PlaysOnceWithThePlaythroughsDeck()
    {
        SceneSound[] sounds = [Decapitation(60, 0, 7)];
        SceneRagdoll[] built = [Corpse(7, 60, built: true)];
        List<string> opened = [];
        SoundPresenter presenter = Presenter(sounds, opened);
        SoundPresenter played = Presenter(sounds);

        Play(presenter, 40, 40, []);
        Play(presenter, 50, 60, []);
        Land(presenter, sounds, built, 50);
        Play(presenter, 51, 60, []);
        Play(presenter, 61, 61, built);

        Play(played, 40, 40, []);
        Play(played, 50, 60, []);
        Play(played, 61, 61, built);

        opened.Count.ShouldBe(1);
        presenter.SaveDeck().Fingerprint().ShouldBe(played.SaveDeck().Fingerprint());
    }

    /// <summary>
    /// A landing at <paramref name="at"/>, as `FramePresenter.LandRebuild` makes it: a window from 40 whose frames drew
    /// <paramref name="drawn"/>, adopted, then the landing's frame. A seek's window ends the tick before and its frame takes
    /// the seek's skip; a paused snap's runs through its own tick (`Rebuild.End` is the target's next) and takes none.
    /// </summary>
    private static void Land(SoundPresenter presenter, IReadOnlyList<SceneSound> sounds, IReadOnlyList<SceneRagdoll> drawn, int at, bool skips = true)
    {
        SoundPresenter deals = SoundPresenter.DealsOnly(presenter.Scripts!, sounds, timeline: DemoTimeline.ForTracks([], corpses: drawn));
        int through = skips ? at - 1 : at;
        for (int tick = 40; tick <= through; tick++)
        {
            deals.DealOnly(tick, drawn);
        }

        // As production runs it: no sound step runs while the pre-roll is skipping (`ViewerPresenter.StepSounds` returns at
        // `FollowListener`), so the landing's own frame is the first `Update` after the jump and takes its skip.
        presenter.AdoptDeck(deals, through);
        FrameSkip? move = skips ? new FrameSkip(at, 1, 1) { Skipped = true } : null;
        presenter.Update(new ScriptWaveDeckConformanceTests.Silent(), at, Ears, EarsRight, now: 0d, move: move, corpses: drawn);
    }

    /// <summary>
    /// **A new schedule forgets a seek's adopted pre-roll** (review round 16, all four seats): a decapitation the pre-roll
    /// left waiting is adopted, and a demo is opened before the landing's frame. The new demo's first frame takes its own
    /// skip, and nothing of the old seek lands, so the corpse built at 51 plays nothing. The control: kept, the landing takes
    /// the waiting sound and it plays once. The new schedule holds the same sound, so only the adopted list could play it.
    /// </summary>
    /// <param name="replaced">Whether a new schedule is set between the adoption and the landing.</param>
    /// <param name="expected">How many waves were opened.</param>
    [TestCase(false, 1, TestName = "Schedule_KeptBetweenASeeksAdoptionAndItsLanding_LandsTheWaitingDecapitation")]
    [TestCase(true, 0, TestName = "Schedule_SetBetweenASeeksAdoptionAndItsLanding_LandsNothingOfTheOldDemo")]
    public void Schedule_SetBetweenASeeksAdoptionAndItsLanding_ForgetsTheAdoptedPreRoll(bool replaced, int expected)
    {
        SceneSound[] sounds = [Decapitation(49, 0, 7)];
        List<string> opened = [];
        SoundPresenter presenter = Presenter(sounds, opened);
        SoundPresenter deals = SoundPresenter.DealsOnly(presenter.Scripts!, sounds, timeline: DemoTimeline.ForTracks([], corpses: []));
        for (int tick = 40; tick < 50; tick++)
        {
            deals.DealOnly(tick, []);
        }

        presenter.AdoptDeck(deals, 49);
        if (replaced)
        {
            presenter.Schedule = new SoundSchedule(sounds);
        }

        presenter.Update(
            new ScriptWaveDeckConformanceTests.Silent(), 50, Ears, EarsRight, now: 0d, move: new FrameSkip(50, 1, 1) { Skipped = true },
            corpses: []);
        Play(presenter, 51, 51, [Corpse(7, 49, built: true)]);

        opened.Count.ShouldBe(expected);
    }

    /// <summary>
    /// **A new schedule forgets the old demo's waiting decapitations** (review round 11, Sonnet, GLM, Fable): its first pass
    /// need not be a skip, since a fresh move that was a played step makes `FrameSkip.Take` answer false. The control: the
    /// same schedule kept plays the sound when its corpse is built.
    /// </summary>
    /// <param name="replaced">Whether a new schedule is set between the queueing frame and the one that builds the corpse.</param>
    /// <param name="expected">How many waves were opened.</param>
    [TestCase(false, 1, TestName = "Schedule_KeptWhileADecapitationWaits_PlaysIt")]
    [TestCase(true, 0, TestName = "Schedule_SetWhileADecapitationWaits_ForgetsIt")]
    public void Schedule_SetWhileADecapitationWaits_ForgetsItOnlyWhenReplaced(bool replaced, int expected)
    {
        List<string> opened = [];
        SoundPresenter presenter = Presenter([Decapitation(50, 0, 7)], opened);

        Play(presenter, 40, 40, []);
        Play(presenter, 50, 50, []);
        if (replaced)
        {
            presenter.Schedule = new SoundSchedule([]);
        }

        presenter.Update(
            new ScriptWaveDeckConformanceTests.Silent(), 51, Ears, EarsRight, now: 0d, move: new FrameSkip(51, 1, 0),
            corpses: [Corpse(7, 50, built: true)]);

        opened.Count.ShouldBe(expected);
    }
}
