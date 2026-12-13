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
    /// **A seek's landing keeps what its own frame waits for, and only that** (review rounds 10 to 12): a decapitation is
    /// queued at 50 for a corpse the drawn list has not read, then a seek lands at 50 with its pre-roll dealt through 49,
    /// and the corpse is built at 51. A sound at or before the pre-roll's last tick is dealt by the pre-roll, against its
    /// timeline, which built the corpse, and is forgotten (49); one after it is the landing frame's, which the playthrough's
    /// frame at 50 queues as well, and plays once when its corpse is built (50). Each lands with the deck of a playthrough,
    /// played one frame a tick, that read the corpse at 51. The control: with no landing, it plays once. A paused snap lands
    /// with no skip (`CritPowerSounds`, B903 review 14), so nothing but the landing's own clear forgets what waited before
    /// it (round 14, Sonnet).
    /// </summary>
    /// <param name="made">The decapitation's tick.</param>
    /// <param name="lands">Whether a seek lands between the queueing frame and the one that builds the corpse.</param>
    /// <param name="skips">Whether the landing's frame takes a skip: a seek's does, a paused snap's does not.</param>
    /// <param name="expected">How many waves were opened.</param>
    [TestCase(50, false, true, 1, TestName = "Update_ADecapitationWaitingWithNoLanding_PlaysWhenItsCorpseIsBuilt")]
    [TestCase(49, true, true, 0, TestName = "Update_ADecapitationTheLandingsPreRollDealt_IsNotPlayed")]
    [TestCase(50, true, true, 1, TestName = "Update_ADecapitationWaitingAtTheLandingsOwnTick_PlaysOnceWithThePlaythroughsDeck")]
    [TestCase(49, true, false, 0, TestName = "Update_ADecapitationAPausedSnapsPreRollDealt_IsNotPlayed")]
    [TestCase(50, true, false, 1, TestName = "Update_ADecapitationWaitingAtAPausedSnapsOwnTick_PlaysOnceWithThePlaythroughsDeck")]
    public void Update_ADecapitationWaitingAcrossALanding_PlaysAsThePlaythroughDoes(int made, bool lands, bool skips, int expected)
    {
        SceneSound[] sounds = [Decapitation(made, 0, 7)];
        SceneRagdoll[] built = [Corpse(7, made, built: true)];
        List<string> opened = [];
        SoundPresenter presenter = Presenter(sounds, opened);
        SoundPresenter played = Presenter(sounds);

        Play(presenter, 40, 40, []);
        Play(presenter, 50, 50, []);
        Play(played, 40, 40, []);
        Play(played, 50, 50, []);

        if (lands)
        {
            Land(presenter, sounds, built, 50, skips);
        }

        Play(presenter, 51, 51, built);
        Play(played, 51, 51, built);

        opened.Count.ShouldBe(expected);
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

    /// <summary>A landing at <paramref name="at"/>: a pre-roll from 40 dealt through the tick before over a timeline of <paramref name="timelines"/>, adopted, then the landing's frame, which takes the seek's skip when <paramref name="skips"/> (a paused snap takes none).</summary>
    private static void Land(SoundPresenter presenter, IReadOnlyList<SceneSound> sounds, IReadOnlyList<SceneRagdoll> timelines, int at, bool skips = true)
    {
        SoundPresenter deals = SoundPresenter.DealsOnly(presenter.Scripts!, sounds, timeline: DemoTimeline.ForTracks([], corpses: timelines));
        for (int tick = 40; tick < at; tick++)
        {
            deals.DealOnly(tick);
        }

        // As production runs it: no sound step runs while the pre-roll is skipping (`ViewerPresenter.StepSounds` returns at
        // `FollowListener`), so the landing's own frame is the first `Update` after the jump and takes its skip.
        presenter.AdoptDeck(deals, at - 1);
        FrameSkip? move = skips ? new FrameSkip(at, 1, 1) { Skipped = true } : null;
        presenter.Update(new ScriptWaveDeckConformanceTests.Silent(), at, Ears, EarsRight, now: 0d, move: move, corpses: []);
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
