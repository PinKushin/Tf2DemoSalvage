using System;
using System.Collections.Generic;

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
    /// A seek's replay is heard by nobody and changes nothing; the seek silences what was playing, so its landing starts
    /// every loop alive there again — the control is the same step without the seek, which starts nothing.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Step_TheFrameASeekLandsOn_StartsEveryLiveLoopAgainOnlyAfterASeek(bool seeked, int started)
    {
        CritPowerSounds sounds = new();
        sounds.Step(100, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: false);
        sounds.Step(400, [new CritPowerLoop(3, 100), new CritPowerLoop(5, 300)], At, Scripts(), silent: true, seeked: false).ShouldBeEmpty();

        IReadOnlyList<SceneSound> landed = sounds.Step(500, [new CritPowerLoop(3, 100)], At, Scripts(), silent: false, seeked: seeked);

        landed.Count.ShouldBe(started);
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
        SceneSound landed = new CritPowerSounds().Step(900, [new CritPowerLoop(3, 100)], At, scripts, silent: false, seeked: true)[0];

        landed.ShouldBe(played with { Tick = 900 });
    }

    [Test]
    public void Step_NoScriptForCritPower_StartsNothing() =>
        new CritPowerSounds().Step(100, [new CritPowerLoop(3, 100)], At, new Dictionary<string, SoundScriptEntry>(), silent: false, seeked: false)
            .ShouldBeEmpty();

    private static (float X, float Y, float Z) At(int entity) => (1f, 2f, 3f);

    private static Dictionary<string, SoundScriptEntry> Scripts() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["Weapon_General.CritPower"] = new("Weapon_General.CritPower", 1, new SoundRange(0.75f, 0.75f), new SoundRange(90f, 110f), new SoundRange(75f, 75f), ["weapons/crit_power.wav"]),
    };
}
