using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The sounds of the host's medigun acts (<see cref="ClientMedigun"/>): `SoundCreate` of `GetHealSound()`,
/// `GetDetachSound()` or the disrupt, `SoundDestroy` of the same patch, and the Vaccinator's toggle
/// (`tf_weapon_medigun.cpp:1107-1162`, `:2036-2080`, `:2196-2222`, `:2311-2327`).
/// </summary>
public sealed class MedigunSoundsConformanceTests
{
    private const int Gun = 40;
    private const int Medic = 7;
    private const int Local = 1;

    [Test]
    public void Between_AHealAndItsDetach_SoundsTheLoopItsStopAndTheDetach()
    {
        SceneMedigunSound loop = Act(100, MedigunSoundAct.HealStart);
        IReadOnlyList<SceneSound> sounds = Sounds(loop, loop with { Tick = 160, Act = MedigunSoundAct.HealStop }, Act(160, MedigunSoundAct.DetachStart));

        sounds.Select(static sound => (sound.Tick, sound.Name, sound.EntityIndex, sound.IsStop)).ShouldBe(
        [
            (100, "weapons/medigun_heal.wav", Gun, false),
            (160, "weapons/medigun_heal.wav", Gun, true),
            (160, "weapons/medigun_heal_detach.wav", Gun, false),
        ]);
    }

    /// <remarks>`SoundDestroy` ends the wave `SoundCreate` drew, so the stop is drawn at its start's tick.</remarks>
    [Test]
    public void Between_AStopOfALoopWithTwoWaves_NamesTheWaveItsStartDrew()
    {
        Dictionary<string, SoundScriptEntry> scripts = Scripts();
        scripts["WeaponMedigun.HealingWorld"] = scripts["WeaponMedigun.HealingWorld"] with { Waves = ["a.wav", "b.wav"] };

        foreach (int start in Enumerable.Range(100, 20))
        {
            SceneMedigunSound loop = Act(start, MedigunSoundAct.HealStart);
            IReadOnlyList<SceneSound> sounds = MedigunSounds.Between(
                [loop, loop with { Tick = start + 1, Act = MedigunSoundAct.HealStop }], int.MinValue, int.MaxValue, scripts, null);

            sounds[1].Name.ShouldBe(sounds[0].Name);
        }
    }

    /// <remarks>A played frame takes the acts of its span, (after, through], by the frame each was done in.</remarks>
    [Test]
    public void Between_AFramesSpan_TakesOnlyItsActs()
    {
        SceneMedigunSound[] acts = [Act(100, MedigunSoundAct.HealStart), Act(101, MedigunSoundAct.DisruptStart), Act(102, MedigunSoundAct.DisruptStop)];

        MedigunSounds.Between(acts, 100, 101, Scripts(), null).ShouldHaveSingleItem().Tick.ShouldBe(101);
    }

    /// <remarks>
    /// Both are sound patches: `SoundCreate` → `CSoundPatch::Init` (`soundenvelope.cpp:353-381`) keeps the script's
    /// volume, wave, soundlevel and channel, but its PITCH is the patch's own — `controller.Play( patch, 1.f, 100.f )`
    /// (`tf_weapon_medigun.cpp:2061`, `:2327`) — so a ranged script pitch is never heard.
    /// </remarks>
    [Test]
    public void Between_ARangedScriptPitch_PlaysThePatchPitch100()
    {
        Dictionary<string, SoundScriptEntry> scripts = Scripts();
        scripts["WeaponMedigun.HealingWorld"] = scripts["WeaponMedigun.HealingWorld"] with { Pitch = new SoundRange(50f, 80f) };
        scripts["WeaponMedigun.HealingDetachWorld"] = scripts["WeaponMedigun.HealingDetachWorld"] with { Pitch = new SoundRange(50f, 80f) };

        MedigunSounds.Between([Act(100, MedigunSoundAct.HealStart), Act(160, MedigunSoundAct.DetachStart)], int.MinValue, int.MaxValue, scripts, null)
            .ShouldAllBe(sound => sound.Pitch == 100);
    }

    /// <remarks>
    /// `controller.Play( patch, 1.f, 100.f )`: the patch's volume is 1, which `GetVolumeForEngine` multiplies by the script
    /// volume `CSoundPatch::Init` drew — a SCALED draw, its volume when dealt the script's, 0.75 here. **A patch reads the
    /// deck and never deals from it** (B503): `CSoundPatch::Init` resolves the script through a plain
    /// `GetParametersForSound`, whose `isbeingemitted` is false. Each is ended by a later `SoundDestroy`, so its deal is kept.
    /// </remarks>
    [Test]
    public void Between_EachPatch_IsAKeptScaledReadAtVolumeOne()
    {
        Dictionary<string, SoundScriptEntry> scripts = Scripts();
        IReadOnlyList<SceneSound> sounds = Sounds(Act(100, MedigunSoundAct.HealStart), Act(160, MedigunSoundAct.DetachStart), Act(170, MedigunSoundAct.DisruptStart));

        sounds.Count.ShouldBe(3);
        sounds.ShouldAllBe(sound => sound.WaveDraw != null && sound.WaveDraw.Scaled && sound.WaveDraw.Kept && !sound.WaveDraw.Emitted);
        sounds.Select(static sound => sound.Volume).ShouldBe([1f, 1f, 1f]);
        new ScriptWaveDeck().Deal(sounds[0], scripts).ShouldNotBeNull().Volume.ShouldBe(0.75f);
    }

    /// <remarks>
    /// `GetHealSound` is `g_pszMedigunHealSounds[ GetMedigunType() ]` (`tf_weapon_medigun.cpp:208`), indexed by
    /// `set_weapon_mode`: 2, the Quick-Fix, plays its own loop, and 3, the Vaccinator, its own. With no local medic or
    /// patient the detach is `HealingDetachWorld` for every mode.
    /// </remarks>
    [TestCase(0, "weapons/medigun_heal.wav")]
    [TestCase(1, "weapons/medigun_heal.wav")]
    [TestCase(2, "weapons/quick_fix_heal.wav")]
    [TestCase(3, "weapons/vaccinator_heal.wav")]
    public void Between_AWeaponMode_PlaysThatModesLoopAndTheWorldDetach(int mode, string loop)
    {
        IReadOnlyList<SceneSound> sounds = MedigunSounds.Between(
            [Act(100, MedigunSoundAct.HealStart) with { Item = 411 }, Act(160, MedigunSoundAct.DetachStart) with { Item = 411 }],
            int.MinValue, int.MaxValue, Scripts(), item => item == 411 ? mode : 0);

        sounds.Select(static sound => sound.Name).ShouldBe([loop, "weapons/medigun_heal_detach.wav"]);
    }

    /// <remarks>The Uber and the Kritzkrieg name the healer's loop and detach when the local player is the medic (`:1119-1121`, `:1149-1151`).</remarks>
    [Test]
    public void Between_TheLocalMedic_PlaysTheHealersLoopAndDetach()
    {
        IReadOnlyList<SceneSound> sounds = Sounds(
            Act(100, MedigunSoundAct.HealStart) with { LocalIsOwner = true }, Act(160, MedigunSoundAct.DetachStart) with { LocalIsOwner = true });

        sounds.Select(static sound => (sound.Name, sound.EntityIndex)).ShouldBe([("weapons/healer.wav", Gun), ("weapons/detach_healer.wav", Gun)]);
    }

    /// <remarks>
    /// The local player as the patient: the target's loop and detach, sounded from him where he stands (`:1123-1125`,
    /// `:1153-1155`, `:2053-2058`, `:2316-2322`) — for the Uber and the Kritzkrieg only.
    /// </remarks>
    [TestCase(0, "weapons/target.wav", Local)]
    [TestCase(2, "weapons/quick_fix_heal.wav", Gun)]
    public void Between_TheLocalPatient_PlaysTheTargetsLoopFromHimForTheUberAlone(int mode, string loop, int entity)
    {
        SceneSound sound = MedigunSounds.Between(
            [Act(100, MedigunSoundAct.HealStart) with { Item = 411, LocalIsTarget = true }], int.MinValue, int.MaxValue, Scripts(), _ => mode)
            .ShouldHaveSingleItem();

        (sound.Name, sound.EntityIndex, sound.OriginX).ShouldBe((loop, entity, entity == Local ? 9f : 1f));
    }

    /// <remarks>The disrupt is `SoundCreate( filter, entindex(), … )`, the medigun's own even for the local patient (`:2216`).</remarks>
    [Test]
    public void Between_ADisruptForTheLocalPatient_SoundsFromTheMedigun()
    {
        SceneSound sound = Sounds(Act(100, MedigunSoundAct.DisruptStart) with { LocalIsTarget = true }).ShouldHaveSingleItem();

        (sound.Name, sound.EntityIndex).ShouldBe(("weapons/disrupt.wav", Gun));
    }

    /// <remarks>`pLocalPlayer->EmitSound( "WeaponMedigun_Vaccinator.Toggle" )` (`:2205`): a one-shot from him, which deals.</remarks>
    [Test]
    public void Between_AToggle_IsAnEmittedSoundFromTheLocalPlayer()
    {
        SceneSound sound = Sounds(Act(100, MedigunSoundAct.Toggle)).ShouldHaveSingleItem();

        (sound.Name, sound.EntityIndex, sound.WaveDraw!.Emitted).ShouldBe(("weapons/toggle.wav", Local, true));
    }

    /// <remarks>
    /// After a reload, which stopped everything, the landing starts each heal and disrupt loop alive on its tick — and no
    /// detach, a wave that ends by itself — each drawn as its start was.
    /// </remarks>
    [Test]
    public void Landing_AfterAReload_StartsEveryLoopAliveAndNoDetach()
    {
        SceneMedigunSound ended = Act(10, MedigunSoundAct.HealStart) with { Medigun = 41 };
        SceneMedigunSound[] acts =
        [
            ended,
            Act(20, MedigunSoundAct.HealStart),
            ended with { Tick = 30, Act = MedigunSoundAct.HealStop },
            Act(30, MedigunSoundAct.DetachStart) with { Medigun = 41 },
            Act(40, MedigunSoundAct.DisruptStart),
            Act(200, MedigunSoundAct.DisruptStop),
        ];

        IReadOnlyList<SceneSound> sounds = MedigunSounds.Landing(acts, int.MinValue, 100, Scripts(), null);

        sounds.Select(static sound => (sound.Tick, sound.Name, sound.IsStop)).ShouldBe(
            [(100, "weapons/medigun_heal.wav", false), (100, "weapons/disrupt.wav", false)]);
        sounds[0].WaveDraw.ShouldBe(Sounds(acts[1]).Single().WaveDraw);
    }

    /// <remarks>
    /// A skip ahead stops nothing on its way (B550), so a loop playing before it plays on; the landing starts only the
    /// loops begun in the skipped ticks and still alive, and stops the playing ones that ended in them.
    /// </remarks>
    [Test]
    public void Landing_AfterASkipAhead_StartsTheSkippedLoopsAndStopsTheEnded()
    {
        SceneMedigunSound playing = Act(10, MedigunSoundAct.HealStart);
        SceneMedigunSound ending = Act(10, MedigunSoundAct.HealStart) with { Medigun = 41 };
        SceneMedigunSound brief = Act(60, MedigunSoundAct.HealStart) with { Medigun = 42 };
        SceneMedigunSound[] acts =
        [
            playing,
            ending,
            Act(60, MedigunSoundAct.DisruptStart),
            brief,
            ending with { Tick = 70, Act = MedigunSoundAct.HealStop },
            brief with { Tick = 80, Act = MedigunSoundAct.HealStop },
        ];

        MedigunSounds.Landing(acts, 50, 100, Scripts(), null).Select(static sound => (sound.EntityIndex, sound.Name, sound.IsStop)).ShouldBe(
            [(41, "weapons/medigun_heal.wav", true), (Gun, "weapons/disrupt.wav", false)]);
    }

    /// <summary>An act of medigun 40, carried by medic 7 at (1, 2, 3), with the local player 1 at (9, 9, 9).</summary>
    internal static SceneMedigunSound Act(int tick, MedigunSoundAct act) =>
        new(tick, tick, Gun, act, ClientSoundPhase.Simulate, Item: null, Owner: Medic, LocalIsOwner: false, LocalIsTarget: false,
            LocalWasTarget: false, Local, (1f, 2f, 3f), (9f, 9f, 9f));

    private static IReadOnlyList<SceneSound> Sounds(params SceneMedigunSound[] acts) =>
        MedigunSounds.Between(acts, int.MinValue, int.MaxValue, Scripts(), null);

    private static SoundScriptEntry Entry(string name, string wave) =>
        new(name, 1, new SoundRange(0.75f, 0.75f), new SoundRange(100f, 100f), new SoundRange(64f, 64f), [wave]);

    private static Dictionary<string, SoundScriptEntry> Scripts() => new[]
    {
        Entry("WeaponMedigun.HealingWorld", "weapons/medigun_heal.wav"),
        Entry("WeaponMedigun.HealingDetachWorld", "weapons/medigun_heal_detach.wav"),
        Entry("Weapon_Quick_Fix.Healing", "weapons/quick_fix_heal.wav"),
        Entry("WeaponMedigun_Vaccinator.Healing", "weapons/vaccinator_heal.wav"),
        Entry("WeaponMedigun.HealingHealer", "weapons/healer.wav"),
        Entry("WeaponMedigun.HealingTarget", "weapons/target.wav"),
        Entry("WeaponMedigun.HealingDetachHealer", "weapons/detach_healer.wav"),
        Entry("WeaponMedigun.HealingDetachTarget", "weapons/detach_target.wav"),
        Entry("WeaponMedigun.HealingDisrupt", "weapons/disrupt.wav"),
        Entry("WeaponMedigun_Vaccinator.Toggle", "weapons/toggle.wav"),
    }.ToDictionary(static entry => entry.Name, StringComparer.OrdinalIgnoreCase);
}
