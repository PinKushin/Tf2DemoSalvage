using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_WeaponMedigun`'s sound patches (`tf_weapon_medigun.cpp`), as its `OnDataChanged`, `ClientThink`, `StopHealSound` and
/// `UpdateOnRemove` make and destroy them (<see cref="ClientMedigun"/>).
/// </summary>
public sealed class ClientMedigunConformanceTests
{
    private const int Local = 1;
    private const int Patient = 2;
    private const int Medic = 3;
    private const int Gun = 10;

    /// <remarks>`ClientThink` creates the loop when a target is set and `m_bPlayingSound` is false, then sets it (`:2311-2327`).</remarks>
    [Test]
    public void Think_ATargetEveryFrame_StartsTheHealLoopOnceInTheThink()
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();

        gun.DataChanged(list, Healing());
        gun.Think(list);
        gun.Think(list);

        list.MedigunSounds.All.Select(static sound => (sound.Act, sound.Phase))
            .ShouldBe([(MedigunSoundAct.HealStart, ClientSoundPhase.Simulate)]);
    }

    /// <remarks>
    /// `m_bHealing` falling: `StopHealSound( true, false, false )` destroys the loop and creates the detach (`:2228-2229`,
    /// `:2038-2062`). The next loop's think destroys that detach first (`:2325`).
    /// </remarks>
    [Test]
    public void DataChanged_HealingFallsThenRises_StopsTheLoopWithADetachWhichTheNextLoopDestroys()
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();

        gun.DataChanged(list, Healing());
        gun.Think(list);
        gun.DataChanged(list, Healing() with { Healing = false, Target = null, LastTarget = Patient });
        gun.DataChanged(list, Healing());
        gun.Think(list);

        list.MedigunSounds.All.Select(static sound => (sound.Act, sound.Phase)).ShouldBe(
        [
            (MedigunSoundAct.HealStart, ClientSoundPhase.Simulate),
            (MedigunSoundAct.HealStop, ClientSoundPhase.DataChanged),
            (MedigunSoundAct.DetachStart, ClientSoundPhase.DataChanged),
            (MedigunSoundAct.DetachStop, ClientSoundPhase.Simulate),
            (MedigunSoundAct.HealStart, ClientSoundPhase.Simulate),
        ]);
    }

    /// <remarks>`SoundDestroy( m_pHealSound )` ends the patch `SoundCreate` made: the stop is its start's act, at its own frame.</remarks>
    [Test]
    public void DataChanged_HealingFalls_StopsTheLoopAsItWasStarted()
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();
        list.FrameTick = 100;
        gun.DataChanged(list, Healing());
        gun.Think(list);

        list.FrameTick = 160;
        gun.DataChanged(list, Healing() with { Healing = false, Item = 411, Target = null });

        SceneMedigunSound start = list.MedigunSounds.All[0];
        list.MedigunSounds.All[1].ShouldBe(start with { Tick = 160, Act = MedigunSoundAct.HealStop, Phase = ClientSoundPhase.DataChanged });
        start.StartTick.ShouldBe(100);
    }

    /// <remarks>The medic dead: `StopHealSound()`'s defaults destroy the loop and make no detach (`:2286-2290`).</remarks>
    [Test]
    public void Think_TheMedicDead_StopsTheLoopWithNoDetach()
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();

        gun.DataChanged(list, Healing());
        gun.Think(list);
        list.Get(Medic)!.DeadFlag = true;
        gun.Think(list);
        gun.Think(list);

        list.MedigunSounds.All.Select(static sound => sound.Act).ShouldBe([MedigunSoundAct.HealStart, MedigunSoundAct.HealStop]);
    }

    /// <remarks>The control: a dormant medic stops it the same way; a live one in view does not.</remarks>
    [TestCase(true, 2)]
    [TestCase(false, 1)]
    public void Think_TheMedicDormantOrNot_StopsTheLoopOnlyWhenDormant(bool dormant, int acts)
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();

        gun.DataChanged(list, Healing());
        gun.Think(list);
        list.Get(Medic)!.IsDormant = dormant;
        gun.Think(list);

        list.MedigunSounds.All.Count.ShouldBe(acts);
    }

    /// <remarks>`UpdateOnRemove`: playing, so `StopHealSound()`, in the packet's parse (`:470-476`).</remarks>
    [Test]
    public void Remove_WhilePlaying_StopsTheLoopWithNoDetach()
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();

        gun.DataChanged(list, Healing());
        gun.Think(list);
        list.Remove(Gun);

        list.MedigunSounds.All.Select(static sound => (sound.Act, sound.Phase))
            .ShouldBe([(MedigunSoundAct.HealStart, ClientSoundPhase.Simulate), (MedigunSoundAct.HealStop, ClientSoundPhase.Network)]);
    }

    /// <remarks>The destructor destroys a detach still playing (`:252-255`).</remarks>
    [Test]
    public void Remove_AfterADetach_DestroysIt()
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();

        gun.DataChanged(list, Healing());
        gun.Think(list);
        gun.DataChanged(list, Healing() with { Healing = false });
        list.Remove(Gun);

        list.MedigunSounds.All[^1].Act.ShouldBe(MedigunSoundAct.DetachStop);
    }

    /// <remarks>
    /// `if ( !m_pDisruptSound &amp;&amp; pTarget &amp;&amp; debuffed ) create; else if ( m_pDisruptSound ) destroy` (`:2210-2222`): while
    /// the debuff holds, each `OnDataChanged` flips it.
    /// </remarks>
    [Test]
    public void DataChanged_ADebuffedTarget_FlipsTheDisruptEachChange()
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();
        list.Get(Patient)!.Conditions = new PlayerConditions(0, 0, 0, 1 << (ClientMedigun.HealingDebuff - 96), 0);

        gun.DataChanged(list, Healing());
        gun.DataChanged(list, Healing());
        gun.DataChanged(list, Healing());

        list.MedigunSounds.All.Select(static sound => sound.Act)
            .ShouldBe([MedigunSoundAct.DisruptStart, MedigunSoundAct.DisruptStop, MedigunSoundAct.DisruptStart]);
    }

    /// <remarks>The local medic's resist type changing plays the toggle (`:2196-2205`); another medic's does not.</remarks>
    [TestCase(Local, 1)]
    [TestCase(Medic, 0)]
    public void DataChanged_AResistTypeChange_TogglesOnlyForTheLocalMedic(int owner, int toggles)
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();

        gun.DataChanged(list, Healing() with { Owner = owner, ResistType = 2, Healing = false, Target = null });

        list.MedigunSounds.All.Count(static sound => sound.Act == MedigunSoundAct.Toggle).ShouldBe(toggles);
    }

    /// <remarks>The local player as the patient: the loop sounds from him, which the act says (`:2316-2322`).</remarks>
    [Test]
    public void Think_TheLocalPlayerHealed_SaysTheLoopsTargetIsLocal()
    {
        (ClientEntityList list, ClientMedigun gun) = Setup();

        gun.DataChanged(list, Healing() with { Target = Local });
        gun.Think(list);

        list.MedigunSounds.All.ShouldHaveSingleItem().LocalIsTarget.ShouldBeTrue();
    }

    private static MedigunSent Healing() =>
        new(Healing: true, Target: Patient, LastTarget: null, Owner: Medic, Item: 29, ResetParity: false, ResistType: 0);

    private static (ClientEntityList List, ClientMedigun Gun) Setup()
    {
        ClientEntityList list = new(static _ => false) { LocalPlayer = Local };

        foreach (int player in (int[])[Local, Patient, Medic])
        {
            ClientEntity made = list.Create(player);
            made.IsPlayer = true;
            made.IsDormant = false;
        }

        ClientMedigun gun = new(Gun);
        list.Create(Gun).Medigun = gun;
        return (list, gun);
    }
}
