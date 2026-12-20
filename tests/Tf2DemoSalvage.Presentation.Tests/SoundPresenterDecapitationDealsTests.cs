using System.Collections.Generic;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **A decapitation is dealt by a seek as a played frame plays it** (D283, D270): from the frame of the host that built its
/// corpse (`C_TFRagdoll::OnDataChanged`, `c_tf_player.cpp:1239-1245`), once.
/// </summary>
public sealed class SoundPresenterDecapitationDealsTests
{
    private const int First = 100;
    private const int Landing = 140;
    private const int Last = 160;

    private static readonly (float X, float Y, float Z) Ears = (0f, 0f, 0f);

    private static readonly (float X, float Y, float Z) EarsRight = (0f, -1f, 0f);

    private static readonly SoundScriptEntry Decapitated = new(
        DecapitationSounds.Name, 0, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["a.wav", "b.wav", "c.wav"]);

    /// <summary>Decapitations the host built before the landing, on it and after it, each its own corpse.</summary>
    private static readonly HostReads Host = new(
        [], [], Corpses:
        [
            DecapitationSoundsConformanceTests.Corpse(20) with { EntityIndex = 7, BuiltTick = 120 },
            DecapitationSoundsConformanceTests.Corpse(20) with { EntityIndex = 8, BuiltTick = Landing },
            DecapitationSoundsConformanceTests.Corpse(20) with { EntityIndex = 9, BuiltTick = 150 },
        ]);

    private static SoundPresenter Presenter(List<string> played)
    {
        SoundPresenter presenter = ScriptWaveDeckConformanceTests.Presenter(played, Decapitated);
        presenter.DemoOpen = true;

        return presenter;
    }

    private static void Play(SoundPresenter presenter, int from, int to)
    {
        for (int tick = from; tick <= to; tick++)
        {
            presenter.Update(new ScriptWaveDeckConformanceTests.Silent(), tick, Ears, EarsRight, now: 0d, host: Host);
        }
    }

    /// <summary>
    /// **A seek lands with the playthrough's deck** (D270): the playthrough, played one frame a tick, deals all three; the
    /// seek's pre-roll deals the one its window's host built (`DealOnly`), the landing the one built on it
    /// (`DealRebuiltLanding`), and play the last. The control: a pre-roll whose host built none of the window's deals none
    /// of them, and the deck differs. (A pre-roll with no host at all hears nothing and leaves the window to the landing,
    /// whose host has read it: `SoundPresenter`'s heard cursor.)
    /// </summary>
    /// <param name="hosted">Whether the pre-roll's host built the window's corpses.</param>
    [TestCase(true, TestName = "AdoptDeck_APreRollWithItsHost_LandsWithThePlaythroughsDeck")]
    [TestCase(false, TestName = "AdoptDeck_APreRollWhoseHostBuiltNone_LandsWithAnotherDeck")]
    public void AdoptDeck_DecapitationsAroundALanding_LandWithThePlaythroughsDeck(bool hosted)
    {
        List<string> heard = [];
        SoundPresenter played = Presenter(heard);
        Play(played, First, Last);

        List<string> opened = [];
        SoundPresenter window = Presenter(opened);
        SoundPresenter deals = SoundPresenter.DealsOnly(window.Scripts!);
        for (int tick = First; tick < Landing; tick++)
        {
            deals.DealOnly(tick, hosted ? Host : new HostReads([], []));
        }

        window.AdoptDeck(deals, Landing - 1);
        Play(window, Landing, Last);

        heard.Count.ShouldBe(3, "the playthrough plays each once, in the frame that built its corpse");
        opened.Count.ShouldBe(1, "the landing deals what it lands on and play sounds only the one after it");
        (window.SaveDeck().Fingerprint() == played.SaveDeck().Fingerprint()).ShouldBe(hosted);
    }
}
