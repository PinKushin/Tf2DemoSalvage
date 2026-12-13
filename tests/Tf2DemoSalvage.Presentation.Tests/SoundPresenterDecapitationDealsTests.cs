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
    /// **A decapitation waiting for its corpse is forgotten by a seek's landing** (review round 10, Fable, Sonnet): the
    /// pre-roll dealt the seek's ticks, so a sound a frame before the landing queued would play again when play crosses its
    /// corpse. The landing here is not a skip (the frame's move says played, or the tick repeats), so `Kept` does not forget
    /// it. The control: with no landing, the corpse built a frame later plays it.
    /// </summary>
    /// <param name="lands">Whether a seek lands between the queueing frame and the one that builds the corpse.</param>
    /// <param name="expected">How many waves were opened.</param>
    [TestCase(false, 1, TestName = "Update_ADecapitationWaitingWithNoLanding_PlaysWhenItsCorpseIsBuilt")]
    [TestCase(true, 0, TestName = "Update_ADecapitationWaitingAcrossALanding_IsNotPlayed")]
    public void Update_ADecapitationWaiting_PlaysOnlyWithoutALanding(bool lands, int expected)
    {
        SceneSound[] sounds = [Decapitation(50, 0, 7)];
        List<string> opened = [];
        SoundPresenter presenter = Presenter(sounds, opened);

        Play(presenter, 40, 40, []);
        Play(presenter, 50, 50, []);

        if (lands)
        {
            presenter.AdoptDeck(SoundPresenter.DealsOnly(presenter.Scripts!, sounds), 49);
            Play(presenter, 50, 50, []);
        }

        Play(presenter, 51, 51, [Corpse(7, 50, built: true)]);

        opened.Count.ShouldBe(expected);
    }
}
