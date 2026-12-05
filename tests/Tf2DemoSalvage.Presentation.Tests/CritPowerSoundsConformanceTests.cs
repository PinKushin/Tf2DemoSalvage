using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// A crit-boosted player's `Weapon_General.CritPower` loop, `m_pCritBoostSoundLoop` (B903): made beside the weapon glow by
/// `controller.SoundCreate( CLocalPlayerFilter, m_pOuter-&gt;entindex(), "Weapon_General.CritPower" )` and
/// `controller.Play( loop, 1.0, 100 )`, destroyed with it (`tf_player_shared.cpp:7541-7547`, `:7603-7611`).
/// </summary>
/// <remarks>
/// <see cref="CritBoostEffects.Loops"/> says which loops live at a tick; this starts and stops them as the frames reach
/// them. A loop is state, not an event (docs/memory/a-loop-is-state-not-an-event.md): a seek silences every sound in flight,
/// so the frame it lands on starts every loop alive there, as playing to it would have them.
/// </remarks>
public sealed class CritPowerSoundsConformanceTests
{
    [Test]
    public void Step_ALoopAppearing_StartsCritPowerAsAPatchFromThePlayer()
    {
        SceneSound started = new CritPowerSounds().Step(100, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: false)
            .ShouldHaveSingleItem();

        started.ShouldBe(started with
        {
            Tick = 100,
            Name = "weapons/crit_power.wav",
            EntityIndex = 3,
            Channel = 1,
            Pitch = 100,
            Volume = 1f,
            OriginX = 1f,
            OriginY = 2f,
            OriginZ = 3f,
            IsStop = false,
        });
        started.WaveDraw.ShouldNotBeNull();
        (started.WaveDraw.Scaled, started.WaveDraw.Kept, started.WaveDraw.Emitted).ShouldBe((true, true, false));
    }

    [Test]
    public void Step_ALoopStillAlive_IsNotStartedAgain()
    {
        CritPowerSounds sounds = new();
        sounds.Step(100, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: false);

        sounds.Step(101, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: false).ShouldBeEmpty();
    }

    [Test]
    public void Step_ALoopGone_StopsItOnThatTick()
    {
        CritPowerSounds sounds = new();
        SceneSound started = sounds.Step(100, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: false)[0];

        sounds.Step(120, [], At, Scripts(), silent: false, seeked: false).ShouldBe([started with { Tick = 120, IsStop = true }]);
    }

    /// <remarks>A refresh destroys the loop and makes a new one (`:7524-7548`): the old stops, then the new starts.</remarks>
    [Test]
    public void Step_ALoopRemade_StopsTheOldThenStartsTheNew()
    {
        CritPowerSounds sounds = new();
        sounds.Step(100, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: false);

        IReadOnlyList<SceneSound> changed = sounds.Step(120, [new CritPowerLoop(3, 120)], At, Scripts(), silent: false, seeked: false);

        changed.Count.ShouldBe(2);
        (changed[0].IsStop, changed[1].IsStop, changed[1].Tick).ShouldBe((true, false, 120));
    }

    /// <remarks>
    /// **The frame a seek lands on changes nothing**: the sound presenter deals that frame's emitted sounds and starts none
    /// (`SoundPresenter.DealRebuiltLanding`, and a jump drops them), so a start there would be lost while this believed it
    /// playing. The changes go out on the frame after — the control is the same step without the seek, which starts.
    /// </remarks>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Step_TheFrameASeekLandsOn_ChangesNothing(bool seeked, int started)
    {
        CritPowerSounds sounds = new();
        sounds.Step(100, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: false);

        sounds.Step(101, [new CritPowerLoop(3, 100), new CritPowerLoop(5, 101)], At, Scripts(), silent: false, seeked: seeked)
            .Count.ShouldBe(started);
    }

    /// <remarks>
    /// **A seek back reloads the demo, which silences everything** (`S_StopAllSounds`, `SoundPresenter.StopForReload`), so
    /// the frame after its landing starts every loop alive there again — the sound side's reload, counted where it decides
    /// it. **A seek ahead stops nothing**, so a loop still alive plays on and is not started twice, one that ended in the
    /// skipped ticks is stopped, and one made there is started: the playthrough's state either way (D270).
    /// </remarks>
    [TestCase(50, new[] { 3 }, new[] { false })]
    [TestCase(500, new[] { 5 }, new[] { false })]
    public void Step_TheFrameAfterASeeksLanding_LeavesThePlaythroughsLoops(int landing, int[] changedEntities, bool[] stops)
    {
        int reloads = landing < 100 ? 1 : 0;
        CritPowerSounds sounds = new();
        sounds.Step(100, [new CritPowerLoop(3, 10)], At, Scripts(), silent: false, seeked: false);
        sounds.Step(landing - 5, [new CritPowerLoop(5, 300)], At, Scripts(), silent: true, seeked: true).ShouldBeEmpty();
        sounds.Step(landing, [new CritPowerLoop(3, 10), new CritPowerLoop(5, 300)], At, Scripts(), silent: false, seeked: false)
            .ShouldBeEmpty();

        IReadOnlyList<CritPowerLoop> alive = landing < 100 ? [new CritPowerLoop(3, 10)] : [new CritPowerLoop(3, 10), new CritPowerLoop(5, 300)];
        IReadOnlyList<SceneSound> changed = sounds.Step(landing + 1, alive, At, Scripts(), silent: false, seeked: false, reloads);

        changed.Select(static sound => sound.EntityIndex).ShouldBe(changedEntities);
        changed.Select(static sound => sound.IsStop).ShouldBe(stops);
    }

    /// <remarks>
    /// A paused snap takes no skip but lands a rebuild, whose frame the sound presenter deals without starting: held as a
    /// seek's landing is, the loop starts the frame after. Without the landing it starts at once — the control.
    /// </remarks>
    [TestCase(true, 0, 1)]
    [TestCase(false, 1, 0)]
    public void Step_ARebuildsLanding_HoldsItsChangesUntilTheFrameAfter(bool landed, int atLanding, int after)
    {
        CritPowerSounds sounds = new();
        sounds.Step(100, [], At, Scripts(), silent: false, seeked: false);

        if (landed)
        {
            sounds.Land();
        }

        sounds.Step(100, [new CritPowerLoop(3, 50)], At, Scripts(), silent: false, seeked: false).Count.ShouldBe(atLanding);
        sounds.Step(101, [new CritPowerLoop(3, 50)], At, Scripts(), silent: false, seeked: false).Count.ShouldBe(after);
    }

    /// <remarks>
    /// A snap lands with nothing reloaded, so a loop playing plays on: the frame after starts nothing
    /// (`!m_pCritBoostSoundLoop`, `tf_player_shared.cpp:7604`). A loop born at the landing is held to the frame after, which
    /// shows the landing was taken.
    /// </remarks>
    [Test]
    public void Step_ARebuildLandingWithoutAReload_KeepsTheLoopPlaying()
    {
        CritPowerSounds sounds = new();
        sounds.Step(100, [new CritPowerLoop(3, 50)], At, Scripts(), silent: false, seeked: false).Count.ShouldBe(1);

        sounds.Land();
        sounds.Step(100, [new CritPowerLoop(3, 50), new CritPowerLoop(5, 100)], At, Scripts(), silent: false, seeked: false).ShouldBeEmpty();
        sounds.Step(101, [new CritPowerLoop(3, 50), new CritPowerLoop(5, 100)], At, Scripts(), silent: false, seeked: false)
            .Select(static sound => (sound.EntityIndex, sound.IsStop)).ShouldBe([(5, false)]);
    }

    /// <remarks>
    /// A new recording forgets the loops but not a landing its opening rebuild made first: its landing frame starts nothing
    /// and the frame after starts the loop. Without the landing the first frame starts it — the control.
    /// </remarks>
    [TestCase(true, 0, 1)]
    [TestCase(false, 1, 0)]
    public void Forget_AfterALanding_KeepsItHeld(bool landed, int atFirst, int after)
    {
        CritPowerSounds sounds = new();

        if (landed)
        {
            sounds.Land();
        }

        sounds.Forget();

        sounds.Step(10, [new CritPowerLoop(3, 5)], At, Scripts(), silent: false, seeked: false).Count.ShouldBe(atFirst);
        sounds.Step(11, [new CritPowerLoop(3, 5)], At, Scripts(), silent: false, seeked: false).Count.ShouldBe(after);
    }

    /// <remarks>
    /// The sound side's reload is what silenced the loop, whatever ticks this saw: a reload counted since the last frame
    /// starts it again the frame after the landing, even for a seek to a tick after every one heard. Without a reload the
    /// loop plays on — the control.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Step_AReloadSinceTheLastFrame_StartsTheLoopAgain(bool reloaded, int restarted)
    {
        int reloads = reloaded ? 1 : 0;
        CritPowerSounds sounds = new();
        sounds.Step(1000, [new CritPowerLoop(3, 900)], At, Scripts(), silent: false, seeked: false).Count.ShouldBe(1);

        sounds.Step(1500, [new CritPowerLoop(3, 900)], At, Scripts(), silent: false, seeked: true, reloads).ShouldBeEmpty();
        sounds.Step(1501, [new CritPowerLoop(3, 900)], At, Scripts(), silent: false, seeked: false, reloads).Count.ShouldBe(restarted);
    }

    [Test]
    public void Step_TheFrameAfterASeekAheadPastALoopsEnd_StopsIt()
    {
        CritPowerSounds sounds = new();
        sounds.Step(100, [new CritPowerLoop(3, 10)], At, Scripts(), silent: false, seeked: false);
        sounds.Step(500, [], At, Scripts(), silent: false, seeked: true).ShouldBeEmpty();

        SceneSound stopped = sounds.Step(501, [], At, Scripts(), silent: false, seeked: false).ShouldHaveSingleItem();
        (stopped.EntityIndex, stopped.IsStop, stopped.Tick).ShouldBe((3, true, 501));
    }

    /// <remarks>
    /// The wave is drawn from a stream seeded by the loop's own start, so the landing of a seek hears the wave playing
    /// through would have drawn.
    /// </remarks>
    [Test]
    public void Step_ALoopStartedOnASeeksLanding_DrawsAsItsOwnStartDid()
    {
        Dictionary<string, SoundScriptEntry> scripts = Scripts();
        scripts["Weapon_General.CritPower"] = scripts["Weapon_General.CritPower"] with { Waves = ["a.wav", "b.wav", "c.wav", "d.wav"] };

        SceneSound played = new CritPowerSounds().Step(100, [new CritPowerLoop(3, 100)], At, scripts, silent: false, seeked: false)[0];
        CritPowerSounds seeking = new();
        seeking.Step(900, [new CritPowerLoop(3, 100)], At, scripts, silent: false, seeked: true).ShouldBeEmpty();
        SceneSound landed = seeking.Step(901, [new CritPowerLoop(3, 100)], At, scripts, silent: false, seeked: false)[0];

        landed.ShouldBe(played with { Tick = 901 });
    }

    /// <remarks>
    /// **A demo charge's crit, added or removed, stops `DemoCharge.ChargeCritOn` and emits `…On` or `…Off` from the player**
    /// (B906, `OnAddDemoCharge`/`OnRemoveDemoCharge`, `tf_player_shared.cpp:3397-3403`, `:6922-6928`): `StopSound` then
    /// `EmitSound`, by script name, so the start deals its wave. Before `UpdateCritBoostEffect`, so before the loop changes.
    /// </remarks>
    /// <param name="added">An add, else a remove.</param>
    /// <param name="emitted">The wave the emit plays.</param>
    [TestCase(true, "weapons/weapon_crit_charged_on.wav")]
    [TestCase(false, "weapons/weapon_crit_charged_off.wav")]
    public void Step_AChargeCritAddedOrRemoved_StopsTheOnThenEmitsFromThePlayer(bool added, string emitted)
    {
        IReadOnlyList<SceneSound> changed = new CritPowerSounds().Step(
            100, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: false, charges: [new ChargeCritEdge(100, 3, added, (7f, 8f, 9f))]);

        changed.Count.ShouldBe(3);
        (changed[0].Name, changed[0].IsStop, changed[0].Channel, changed[0].EntityIndex, changed[0].Tick, changed[0].OriginX)
            .ShouldBe(("weapons/weapon_crit_charged_on.wav", true, 6, 3, 100, 7f));
        (changed[1].Name, changed[1].IsStop, changed[1].Tick, changed[1].Volume, changed[1].OriginX, changed[1].OriginZ)
            .ShouldBe((emitted, false, 100, 0.25f, 7f, 9f), "from where his record had him, not where the frame draws him");
        changed[1].WaveDraw.ShouldNotBeNull().Emitted.ShouldBeTrue();
        changed[2].Name.ShouldBe("weapons/crit_power.wav", "the loop the update makes after");
    }

    /// <remarks>
    /// **Each change goes out once, on the frame that reaches it**; one a seek's replay passed or its landing reached goes
    /// out on none, as an emitted sound a seek passes is never heard. The control is the frame after the landing, which
    /// emits the change it reaches.
    /// </remarks>
    [Test]
    public void Step_ChargeCritsAlreadyHeardOrPassedByASeek_AreNotEmittedAgain()
    {
        CritPowerSounds sounds = new();
        ChargeCritEdge[] charges = [new(100, 3, true), new(500, 3, false), new(901, 3, true)];

        sounds.Step(100, [], At, Scripts(), silent: false, seeked: false, charges: charges).Count.ShouldBe(2);
        sounds.Step(101, [], At, Scripts(), silent: false, seeked: false, charges: charges).ShouldBeEmpty();
        sounds.Step(600, [], At, Scripts(), silent: true, seeked: false, charges: charges).ShouldBeEmpty();
        sounds.Step(900, [], At, Scripts(), silent: false, seeked: true, charges: charges).ShouldBeEmpty();
        sounds.Step(901, [], At, Scripts(), silent: false, seeked: false, charges: charges)
            .Select(static sound => (sound.Tick, sound.IsStop)).ShouldBe([(901, true), (901, false)]);
    }

    /// <remarks>
    /// **A frame that steps over changes hears each, in order** (review): 100 to 105 reaches a remove and an add at 103, as
    /// stop, `…Off`, stop, `…On`; the frame before them reaches none. **All four carry one in-frame order** (review, Fable):
    /// the sound presenter's stable sort by phase keeps them as listed only then; a stop in the network phase went before
    /// every emit of the frame, and an `…Off` never cut the `…On` before it.
    /// </remarks>
    [Test]
    public void Step_AFrameSteppingOverTwoChargeCrits_EmitsBothInOrder()
    {
        CritPowerSounds sounds = new();
        ChargeCritEdge[] charges = [new(103, 3, false), new(103, 3, true)];

        sounds.Step(100, [], At, Scripts(), silent: false, seeked: false, charges: charges).ShouldBeEmpty();
        IReadOnlyList<SceneSound> heard = sounds.Step(105, [], At, Scripts(), silent: false, seeked: false, charges: charges);

        heard.Select(static sound => (sound.Name, sound.IsStop, sound.Tick))
            .ShouldBe([
                ("weapons/weapon_crit_charged_on.wav", true, 105), ("weapons/weapon_crit_charged_off.wav", false, 105),
                ("weapons/weapon_crit_charged_on.wav", true, 105), ("weapons/weapon_crit_charged_on.wav", false, 105)]);
        heard.Select(static sound => sound.Order).Distinct().ShouldHaveSingleItem()
            .ShouldBe(new ClientSoundOrder(ClientSoundPhase.DataChanged, 0, 0));
    }

    /// <remarks>
    /// **A frame whose effects do not run passes the changes it reaches** (review): heard later they would come in one
    /// burst. The control is the frame after, which hears its own.
    /// </remarks>
    [Test]
    public void PassCharges_AFrameWithoutEffects_LeavesItsChangesUnheard()
    {
        CritPowerSounds sounds = new();
        ChargeCritEdge[] charges = [new(100, 3, true), new(300, 3, false), new(301, 3, true)];
        sounds.Step(100, [], At, Scripts(), silent: false, seeked: false, charges: charges);

        sounds.PassCharges(300, silent: false);

        sounds.Step(301, [], At, Scripts(), silent: false, seeked: false, charges: charges)
            .Select(static sound => (sound.Name, sound.IsStop)).ShouldBe([("weapons/weapon_crit_charged_on.wav", true), ("weapons/weapon_crit_charged_on.wav", false)]);
    }

    /// <remarks>
    /// **A seek's replay frame passes nothing** (review, Fable): the replay hears nothing, and its landing decides what was
    /// heard. A silent pass leaves the cursor at 100, so the frame at 301 hears the remove at 300 too; the control is the
    /// heard pass above, after which 301 hears only its own.
    /// </remarks>
    [Test]
    public void PassCharges_ASilentFrame_LeavesTheCursorWhereItWas()
    {
        CritPowerSounds sounds = new();
        ChargeCritEdge[] charges = [new(100, 3, true), new(300, 3, false), new(301, 3, true)];
        sounds.Step(100, [], At, Scripts(), silent: false, seeked: false, charges: charges);

        sounds.PassCharges(300, silent: true);

        sounds.Step(301, [], At, Scripts(), silent: false, seeked: false, charges: charges)
            .Where(static sound => !sound.IsStop).Select(static sound => sound.Name)
            .ShouldBe(["weapons/weapon_crit_charged_off.wav", "weapons/weapon_crit_charged_on.wav"]);
    }

    /// <remarks>
    /// **`Forget` forgets what was heard** (review, Fable): a new demo's first frame hears its own tick's change, as any
    /// first frame does, and none before it. Unforgotten, the cursor at 500 would leave the change at 100 unheard.
    /// </remarks>
    [Test]
    public void Forget_AfterHearingChanges_HearsTheNextFirstFramesOwn()
    {
        CritPowerSounds sounds = new();
        sounds.Step(500, [], At, Scripts(), silent: false, seeked: false, charges: [new ChargeCritEdge(500, 3, true)]);

        sounds.Forget();

        sounds.Step(100, [], At, Scripts(), silent: false, seeked: false, charges: [new ChargeCritEdge(50, 3, false), new ChargeCritEdge(100, 3, true)])
            .Where(static sound => !sound.IsStop).Select(static sound => sound.Name)
            .ShouldBe(["weapons/weapon_crit_charged_on.wav"]);
    }

    [Test]
    public void Step_NoScriptForCritPower_StartsNothing() =>
        new CritPowerSounds().Step(100, [new CritPowerLoop(3, 100)], At, new Dictionary<string, SoundScriptEntry>(), silent: false, seeked: false)
            .ShouldBeEmpty();

    private static (float X, float Y, float Z) At(int entity) => (1f, 2f, 3f);

    private static Dictionary<string, SoundScriptEntry> Scripts() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Weapon_General.CritPower"] = new("Weapon_General.CritPower", 1, new SoundRange(0.75f, 0.75f), new SoundRange(90f, 110f), new SoundRange(75f, 75f), ["weapons/crit_power.wav"]),

        // `game_sounds_weapons.txt` as shipped: CHAN_STATIC, SNDLVL_74dB, 0.25.
        ["DemoCharge.ChargeCritOn"] = new("DemoCharge.ChargeCritOn", 6, new SoundRange(0.25f, 0.25f), new SoundRange(100f, 100f), new SoundRange(74f, 74f), ["weapons/weapon_crit_charged_on.wav"]),
        ["DemoCharge.ChargeCritOff"] = new("DemoCharge.ChargeCritOff", 6, new SoundRange(0.25f, 0.25f), new SoundRange(100f, 100f), new SoundRange(74f, 74f), ["weapons/weapon_crit_charged_off.wav"]),
    };
}
