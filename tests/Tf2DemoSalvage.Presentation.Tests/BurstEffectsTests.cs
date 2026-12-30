using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The medigun beams and overheal pluses a frame offers — `CWeaponMedigun::UpdateEffects` (tf_weapon_medigun.cpp:2419-2479)
/// and `C_TFPlayer::UpdateOverhealEffect` (c_tf_player.cpp:10056-10115) — as they left the view (D214).
/// </summary>
/// <remarks>
/// **These had no test while they lived in `MainForm`**, which nothing can construct without a window. Each asserts the
/// burst offered: its key, its system, its two control points and its ticks. The paused frame is the one B538 fixed —
/// the client simulates no particle while paused (`ParticleMgr()->Simulate( gpGlobals->frametime )`,
/// cdll_client_int.cpp:2234), so the effect stays where a PLAYING frame drew it.
/// </remarks>
public sealed class BurstEffectsTests
{
    private const int Medigun = 40;
    private const int Medic = 5;
    private const int Patient = 6;
    private const int Blue = 3;
    private const long HealBeamKeys = 7L << 32;
    private const long OverhealKeys = 9L << 32;

    private static readonly ParticleControlPoint Muzzle = ParticleControlPoint.Unoriented(new Vector3(10f, 20f, 60f));

    private static readonly ParticleSystem Beam = System("medicgun_beam_blue");
    private static readonly ParticleSystem Targeted = System("medicgun_beam_blue_targeted");
    private static readonly ParticleSystem Custom = System("medicgun_beam_custom");
    private static readonly ParticleSystem Pluses = System("overhealedplayer_blue_pluses");

    private static readonly Dictionary<string, ParticleSystem> Systems = new(StringComparer.Ordinal)
    {
        [Beam.Name] = Beam,
        [Targeted.Name] = Targeted,
        [Custom.Name] = Custom,
        [Pluses.Name] = Pluses,
    };

    private static readonly ScenePlayer MedicDrawn = new(Medic, 10f, 20f, 0f, Blue, 150, 5);

    /// <summary>The patient, his `GetAbsAngles()` other than the yaw he is drawn at, so a test can tell which one it was given (B1265).</summary>
    private static readonly ScenePlayer PatientDrawn = new(Patient, 200f, 0f, 0f, Blue, 300, 6, Yaw: 90f) { AbsAngles = (0f, 20f, 0f) };

    private static readonly Dictionary<int, ScenePlayer> Played = new()
    {
        [Medic] = MedicDrawn with { X = 15f },
        [Patient] = PatientDrawn with { X = 190f, Yaw = 45f, AbsAngles = (0f, 10f, 0f) },
    };

    private static readonly Func<int, Dictionary<int, ScenePlayer>> NobodyPlayed = static _ => [];

    private static readonly Func<SceneHealBeam, string?> NoCustom = static _ => null;

    private static ParticleSystem System(string name) =>
        new(name, [], [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal));

    private static SceneHealBeam Healing(int start = 100, int? end = null) =>
        new(Medigun, Patient, false, Blue, start, end) { Owner = Medic };

    /// <summary>The presenter over a posed medigun, with both players drawn on the tick.</summary>
    private static (BurstEffects Bursts, FakePosedEntities Models) Drawn()
    {
        FakePosedEntities models = new() { Posed = { Medigun }, Named = { [(Medigun, "muzzle")] = Muzzle } };
        BurstEffects bursts = new(new ParticleEffects(), models, new RecordingLogger());

        bursts.DrawnPlayers([MedicDrawn, PatientDrawn]);

        return (bursts, models);
    }

    [Test]
    public void AddHealBeams_WhilePlaying_RunsFromTheMuzzleToFiftyAboveTheDrawnPatient()
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddHealBeams([Healing()], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 150, Systems);

        ParticleBurst beam = bursts.Bursts.ShouldHaveSingleItem();

        beam.Key.ShouldBe(HealBeamKeys);
        beam.Definition.ShouldBeSameAs(Beam);
        beam.At.ShouldBe(Muzzle);
        beam.End.ShouldBe(ParticleControlPoint.Facing(new Vector3(200f, 0f, 50f), 20f), "PATTACH_ABSORIGIN_FOLLOW, offset ( 0, 0, 50 ), on his entity's axes");
        beam.Tick.ShouldBe(100);
        beam.StopTick.ShouldBeNull();
    }

    [Test]
    public void AddHealBeams_WhilePaused_StaysWhereAPlayingFrameDrewBothEnds()
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddHealBeams([Healing()], null, _ => Played, NoCustom, paused: true, healTargetMarker: false, 150, Systems);

        ParticleBurst beam = bursts.Bursts.ShouldHaveSingleItem();

        beam.At.At.ShouldBe(new Vector3(15f, 20f, 60f), "the muzzle, carried the five units its medic was drawn away");
        beam.End.ShouldBe(ParticleControlPoint.Facing(new Vector3(190f, 0f, 50f), 10f));
    }

    [Test]
    public void AddHealBeams_AnEarlierTickOfACatchUp_IsAskedOfThePlayedSampleForThatTick()
    {
        (BurstEffects bursts, _) = Drawn();
        List<int> asked = [];

        bursts.AddHealBeams(
            [Healing()],
            null,
            then =>
            {
                asked.Add(then);

                return Played;
            },
            NoCustom,
            paused: false,
            healTargetMarker: false,
            150,
            Systems);

        asked.ShouldBeEmpty("a playing frame draws at this frame's points and asks for no history");

        (ParticleControlPoint at, ParticleControlPoint? end) = bursts.Bursts[0].History.ShouldNotBeNull()(140);

        asked.ShouldBe([140]);
        at.At.ShouldBe(new Vector3(15f, 20f, 60f));
        end.ShouldBe(ParticleControlPoint.Facing(new Vector3(190f, 0f, 50f), 10f));
    }

    [Test]
    public void AddHealBeams_AMedigunNotPosedHere_OffersNoBeam()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();

        models.Named.Clear();
        bursts.AddHealBeams([Healing()], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 150, Systems);

        bursts.Bursts.ShouldBeEmpty();
    }

    /// <summary>The first-person hands' copy of the medigun, `C_ViewmodelAttachmentModel`, and its own muzzle.</summary>
    private static readonly ParticleControlPoint HandsMuzzle =
        new(new Vector3(1f, 2f, 64f), new Vector3(0f, 0f, 1f), new Vector3(0f, -1f, 0f), new Vector3(1f, 0f, 0f));

    // Conformance (B539): a c_model weapon whose owner is not drawn (`!ShouldDrawThisPlayer()`, the view in his eyes) gets a
    // C_ViewmodelAttachmentModel parented to his viewmodel (econ_entity.cpp:1135-1178), and CEconEntity::GetAttachment answers
    // from it (econ_entity.cpp:1978-1984). The beam's control point 0 is `PATTACH_POINT_FOLLOW` on "muzzle", read through that
    // virtual (particle_property.cpp:599-623), so in the medic's eyes the beam starts at the hands' muzzle, on ITS axes, which
    // the path's bulge then follows.
    [Test]
    public void AddHealBeams_InTheMedicsEyes_StartsAtTheHandsMuzzleOnItsAxes()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();

        models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = HandsMuzzle;
        bursts.AddHealBeams(
            [Healing()], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 150, Systems,
            inEyesOf: Medic, handsHold: static _ => true);

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(HandsMuzzle);
    }

    // The attachment model belongs to THAT econ entity (econ_entity.cpp:1157, SetOuter( this )): hands holding another
    // weapon carry that weapon's model, whose muzzle is not the medigun's.
    [Test]
    public void AddHealBeams_InTheMedicsEyesHoldingAnotherWeapon_StartsAtTheWorldMuzzle()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();

        models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = HandsMuzzle;
        bursts.AddHealBeams(
            [Healing()], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 150, Systems,
            inEyesOf: Medic, handsHold: static _ => false);

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(Muzzle);
    }

    // particle_property.cpp:608-611: a failed GetAttachment falls back to C_BaseAnimating's own, the world medigun's.
    [Test]
    public void AddHealBeams_InTheMedicsEyesWithNoHandsModelPosed_FallsBackToTheWorldMuzzle()
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddHealBeams(
            [Healing()], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 150, Systems, inEyesOf: Medic);

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(Muzzle);
    }

    // The attachment model exists only while its owner is not drawn: in anyone else's eyes the world model's muzzle stands.
    [Test]
    public void AddHealBeams_InAnotherPlayersEyes_StartsAtTheWorldMuzzle()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();

        models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = HandsMuzzle;
        bursts.AddHealBeams(
            [Healing()], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 150, Systems,
            inEyesOf: Patient, handsHold: static _ => true);

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(Muzzle);
    }

    [Test]
    public void AddHealBeams_APatientTheFrameDidNotDraw_OffersNoBeam()
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.DrawnPlayers([MedicDrawn]);
        bursts.AddHealBeams([Healing()], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 150, Systems);

        bursts.Bursts.ShouldBeEmpty();
    }

    [TestCase(99, 0, TestName = "AddHealBeams_BeforeTheBeamStarts_OffersNone")]
    [TestCase(100, 1, TestName = "AddHealBeams_OnTheTickTheBeamStarts_OffersIt")]
    [TestCase(331, 1, TestName = "AddHealBeams_OneTickInsideTheFadeOfAStoppedBeam_StillOffersIt")]
    [TestCase(332, 0, TestName = "AddHealBeams_TwoSecondsAfterTheBeamStopped_OffersNone")]
    public void AddHealBeams_AroundABeamsLife_OffersItFromItsStartToTheEndOfItsFade(int tick, int expected)
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddHealBeams([Healing(100, 200)], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, tick, Systems);

        bursts.Bursts.Count.ShouldBe(expected, "a stopped beam fades for 132 ticks");

        if (expected == 1)
        {
            bursts.Bursts[0].StopTick.ShouldBe(200);
        }
    }

    /// <summary>
    /// **The fade window is counted on the client's clock** (B880 review 14, item 1): a stopped beam's particles live out
    /// their lives on `gpGlobals->frametime` (`ParticleMgr()->Simulate`, cdll_client_int.cpp:2234), which a server pause
    /// (read at 250, lifted at 300) holds, so the 132-tick fade ends 50 demo ticks later. The control without a pause is
    /// <see cref="AddHealBeams_AroundABeamsLife_OffersItFromItsStartToTheEndOfItsFade"/> (331 offered, 332 not).
    /// </summary>
    [TestCase(381, 1)]
    [TestCase(382, 0)]
    public void AddHealBeams_AStoppedBeamAcrossAServerPause_FadesOnTheClientsClock(int tick, int expected)
    {
        (BurstEffects bursts, _) = Drawn();
        ClientClock clock = new();
        clock.Pause(250, true);
        clock.Pause(300, false);

        bursts.AddHealBeams(
            [Healing(100, 200)], null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, tick, Systems, clock: clock);

        bursts.Bursts.Count.ShouldBe(expected, "132 client ticks of fade, the pause's 50 not among them");
    }

    /// <remarks>
    /// **A beam that is not live costs nothing** (B574): the history closure was allocated at the top of every
    /// iteration over all of the demo's beams (1,211 on f12), live or not — 173 MB per 20 s on the render thread
    /// (finding 89's measurement file). A frame where none is live must allocate nothing.
    /// </remarks>
    [Test]
    public void AddHealBeams_EveryBeamOutsideItsLife_AllocatesNothing()
    {
        (BurstEffects bursts, _) = Drawn();
        SceneHealBeam[] beams = [Healing(100, 200), Healing(600), Healing(100, 300)];
        bursts.AddHealBeams(beams, null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 500, Systems);

        long before = GC.GetAllocatedBytesForCurrentThread();
        bursts.AddHealBeams(beams, null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 500, Systems);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.ShouldBe(0);
        bursts.Bursts.ShouldBeEmpty();
    }

    [Test]
    public void AddHealBeams_ABeamMetBySeek_IsSteppedFromTwoSecondsBackAndKeepsThatUntilASeekBackward()
    {
        (BurstEffects bursts, _) = Drawn();
        SceneHealBeam[] beams = [Healing()];

        bursts.AddHealBeams(beams, null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 1000, Systems);
        bursts.Bursts[^1].Tick.ShouldBe(868, "1000 less the 132 ticks its particles can live");

        bursts.AddHealBeams(beams, null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 1100, Systems);
        bursts.Bursts[^1].Tick.ShouldBe(868, "fixed at first sight, or playing on would restart it every frame");

        bursts.AddHealBeams(beams, null, NobodyPlayed, NoCustom, paused: false, healTargetMarker: false, 180, Systems);
        bursts.Bursts[^1].Tick.ShouldBe(100, "a seek backward forgets it, and the beam's own start is nearer than two seconds");
    }

    [TestCase(true, Medic, "medicgun_beam_blue_targeted", TestName = "AddHealBeams_TheRecordersOwnBeamWithTheMarkerOn_IsTheTargetedSystem")]
    [TestCase(false, Medic, "medicgun_beam_blue", TestName = "AddHealBeams_TheRecordersOwnBeamWithTheMarkerOff_IsThePlainSystem")]
    [TestCase(true, Patient, "medicgun_beam_blue", TestName = "AddHealBeams_AnotherMedicsBeamWithTheMarkerOn_IsThePlainSystem")]
    public void AddHealBeams_TheHealTargetMarker_IsOnlyTheRecordingMedicsOwn(bool marker, int recorder, string expected)
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddHealBeams([Healing()], recorder, NobodyPlayed, NoCustom, paused: false, marker, 150, Systems);

        bursts.Bursts.ShouldHaveSingleItem().Definition.Name.ShouldBe(expected);
    }

    [Test]
    public void AddHealBeams_AnItemWithACustomParticleSystem_AddsItBesideTheBeamOnTheSamePoints()
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddHealBeams(
            [Healing(), Healing()], null, NobodyPlayed, static _ => "medicgun_beam_custom", paused: false, healTargetMarker: false, 150, Systems);

        bursts.Bursts.Count.ShouldBe(4);
        bursts.Bursts[3].Key.ShouldBe(HealBeamKeys + 3, "two keys a beam: the second beam's custom system is 2 * 1 + 1");
        bursts.Bursts[3].Definition.ShouldBeSameAs(Custom);
        bursts.Bursts[3].At.ShouldBe(bursts.Bursts[2].At);
        bursts.Bursts[3].End.ShouldBe(bursts.Bursts[2].End);
    }

    [Test]
    public void HealBeamThen_NeitherPlayerInThePlayedSample_IsThisFramesMuzzleAndPatient()
    {
        ParticleControlPoint patient = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));

        BurstEffects.HealBeamThen([], Healing(), Muzzle, new Vector3(10f, 20f, 0f), 0f, patient).ShouldBe((Muzzle, patient));
    }

    [Test]
    public void HealBeamThen_AMedicTheFrameDidNotDraw_KeepsTheMuzzleAndMovesOnlyThePatientsEnd()
    {
        (ParticleControlPoint at, ParticleControlPoint? end) =
            BurstEffects.HealBeamThen(Played, Healing(), Muzzle, null, 0f, ParticleControlPoint.Unoriented(Vector3.Zero));

        at.ShouldBe(Muzzle, "no lever arm to carry it by");
        end.ShouldBe(ParticleControlPoint.Facing(new Vector3(190f, 0f, 50f), 10f));
    }

    [Test]
    public void HealBeamThen_AMedicWhoTurned_SwingsTheMuzzleAboutHim()
    {
        Dictionary<int, ScenePlayer> turned = new() { [Medic] = MedicDrawn with { Yaw = 90f } };

        (ParticleControlPoint at, _) = BurstEffects.HealBeamThen(
            turned, Healing(), ParticleControlPoint.Unoriented(new Vector3(20f, 20f, 60f)), new Vector3(10f, 20f, 0f), 0f, Muzzle);

        // Ten units ahead of a medic at ( 10, 20 ) facing +x; a quarter turn left puts it ten units along +y.
        at.At.X.ShouldBe(10f, 0.001f);
        at.At.Y.ShouldBe(30f, 0.001f);
        at.At.Z.ShouldBe(60f, 0.001f);
    }

    private static readonly (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt) Boxes =
        ([ModelHitbox.At(-Vector3.One, Vector3.One, new Vector3(200f, 0f, 40f))], new Vector3(200f, 0f, 0f));

    /// <summary>The patient's pluses, made at tick 990 and running.</summary>
    private static readonly IReadOnlyList<OverhealRun> Overhealed = [new OverhealRun(Patient, SceneTeams.Blu, 990, null)];

    private static (BurstEffects Bursts, FakePosedEntities Models) Overhealing()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();

        models.Hitboxes[Patient] = Boxes;

        return (bursts, models);
    }

    [Test]
    public void AddOverheals_AnOverhealedPlayerPosedHere_HasHisTeamsPlusesOnHisDrawnOriginBornOnHisHitboxes()
    {
        (BurstEffects bursts, _) = Overhealing();

        bursts.AddOverheals(Overhealed, NobodyPlayed, paused: false, inEyes: null, 1000, Systems);

        ParticleBurst pluses = bursts.Bursts.ShouldHaveSingleItem();

        pluses.Key.ShouldBe(OverhealKeys + (990L << 7) + Patient);
        pluses.Definition.ShouldBeSameAs(Pluses);
        pluses.At.ShouldBe(ParticleControlPoint.Facing(new Vector3(200f, 0f, 0f), 20f), "PATTACH_ABSORIGIN_FOLLOW");
        pluses.Tick.ShouldBe(990);
        pluses.End.ShouldBeNull();
        pluses.StopTick.ShouldBeNull();
        pluses.Model.ShouldNotBeNull()().ShouldBe(Boxes);
    }

    [Test]
    public void AddOverheals_ThePlayerWhoseEyesTheViewIsIn_ShowsNone()
    {
        (BurstEffects bursts, _) = Overhealing();

        bursts.AddOverheals(Overhealed, NobodyPlayed, paused: false, inEyes: Patient, 1000, Systems);

        bursts.Bursts.ShouldBeEmpty("control point 0 is the camera: CNewParticleEffect::DrawModel, particles_new.cpp:541-571");
    }

    [Test]
    public void AddOverheals_APlayerNoPassHasPosed_IsOfferedUndrawn()
    {
        (BurstEffects bursts, FakePosedEntities models) = Overhealing();

        models.Hitboxes.Clear();
        bursts.AddOverheals(Overhealed, NobodyPlayed, paused: false, inEyes: null, 1000, Systems);

        ParticleBurst pluses = bursts.Bursts.ShouldHaveSingleItem();

        (pluses.Undrawn, pluses.Model).ShouldBe((true, null), "built without its boxes it is born on the control point, a heap at his feet");
    }

    [Test]
    public void AddOverheals_APlayerTheFrameDidNotDraw_IsOfferedUndrawn()
    {
        (BurstEffects bursts, _) = Overhealing();

        bursts.DrawnPlayers([MedicDrawn]);
        bursts.AddOverheals(Overhealed, NobodyPlayed, paused: false, inEyes: null, 1000, Systems);

        bursts.Bursts.ShouldHaveSingleItem().Undrawn.ShouldBeTrue();
    }

    /// <summary>
    /// An effect met long after its making steps two seconds, its particles' lives, and keeps that start while it plays; a
    /// seek or a clock gone back meets it again. Made 990; two seconds are 132 ticks.
    /// </summary>
    [Test]
    public void AddOverheals_MetLongAfterItsMaking_StepsFromTwoSecondsBackUntilASeek()
    {
        (BurstEffects bursts, _) = Overhealing();
        List<int> from = [];

        foreach ((int tick, bool seeked) in (ReadOnlySpan<(int, bool)>)[(2000, false), (2001, false), (3000, true), (1500, false), (1000, false)])
        {
            bursts.AddOverheals(Overhealed, NobodyPlayed, paused: false, inEyes: null, tick, Systems, seeked);
            from.Add(bursts.Bursts[^1].Tick);
        }

        from.ShouldBe([1868, 1868, 2868, 1368, 990]);
        bursts.Bursts.Select(burst => burst.Key).Distinct().ShouldHaveSingleItem("one effect, by its making");
    }

    /// <summary>
    /// `OwnerSetDormantTo` (particle_property.cpp:465-475): his dormancy stops the emission, one made on him already asleep
    /// emits until he next sleeps, and one met after he woke steps from the wake, not from a tick it was stopped on.
    /// </summary>
    [Test]
    public void AddOverheals_AnOwnerWhoSlept_IsStoppedWhileHeSleptAndMetFromHisWake()
    {
        (BurstEffects bursts, _) = Overhealing();

        bursts.AddOverheals(
            Overhealed, NobodyPlayed, paused: false, inEyes: null, 2000, Systems, dormantAt: static (_, tick) => tick is <= 995 or (>= 1500 and < 1950));

        ParticleBurst pluses = bursts.Bursts.ShouldHaveSingleItem();
        Func<int, bool> dormant = pluses.DormantAt.ShouldNotBeNull();

        (pluses.Tick, dormant(990), dormant(1499), dormant(1500), dormant(1949), dormant(1950)).ShouldBe((1950, false, false, true, true, false));
    }

    [Test]
    public void AddOverheals_WhilePaused_StaysWhereAPlayingFrameDrewHim()
    {
        (BurstEffects bursts, _) = Overhealing();

        bursts.AddOverheals(Overhealed, _ => Played, paused: true, inEyes: null, 1000, Systems);

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(ParticleControlPoint.Facing(new Vector3(190f, 0f, 0f), 10f));
    }

    private const long CritBoostKeys = 12L << 32;

    private const int PatientsGun = 41;

    private static readonly ParticleSystem CritGlow = System("critgun_weaponmodel_blu");

    /// <summary>The patient's glow, made on his gun at 990.</summary>
    private static readonly CritBoostRun PatientsGlow = new(Patient, PatientsGun, Blue, 990);

    /// <summary>What the host hands of it.</summary>
    private static readonly IReadOnlyList<CritBoostRun> Kritzed = [PatientsGlow];

    /// <summary>The same with his loop.</summary>
    private static readonly CritBoosts Looping = new(Kritzed, [new CritPowerLoop(Patient, 990)], []);

    /// <summary>The players <see cref="Drawn"/> drew.</summary>
    private static readonly IReadOnlyList<ScenePlayer> BothDrawn = [MedicDrawn, PatientDrawn];

    [Test]
    public void AddCritBoosts_ACritBoostedPlayersPosedWeapon_HasHisTeamsGlowOnHisDrawnOriginBornOnTheWeaponsHitboxes()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 1000, systems);

        ParticleBurst glow = bursts.Bursts.ShouldHaveSingleItem();

        glow.Key.ShouldBe(CritBoostKeys + (990L << 7) + Patient);
        glow.Definition.ShouldBeSameAs(CritGlow);
        glow.At.ShouldBe(ParticleControlPoint.Facing(new Vector3(200f, 0f, 0f), 90f), "PATTACH_ABSORIGIN_FOLLOW on a bone-merged weapon");
        glow.Tick.ShouldBe(990);
        glow.StopTick.ShouldBeNull();
        glow.Model.ShouldNotBeNull()().ShouldBe(Boxes, "the weapon's boxes, not his");
        glow.Undrawn.ShouldBeFalse();
        glow.RemovedWhenUnoffered.ShouldBeTrue("every end is StopEmissionAndDestroyImmediately (tf_player_shared.cpp:7530)");
        glow.Released.ShouldBeFalse();
    }

    /// <remarks>
    /// **The recorder's glow is on his view model** (`tf_player_shared.cpp:7555-7557`), at its origin and on its boxes, in
    /// the view-model pass (`RENDER_GROUP_VIEW_MODEL_TRANSLUCENT`, :7587-7593). The view model is posed only in first person
    /// on him, where he himself is not drawn; in third person he is drawn and it is not, and the glow is offered undrawn, as
    /// TF2's view-model pass does not run — the control.
    /// </remarks>
    [TestCase(true, TestName = "AddCritBoosts_TheRecordersGlowInFirstPerson_IsDrawnOnHisViewModelInItsPass")]
    [TestCase(false, TestName = "AddCritBoosts_TheRecordersGlowInThirdPerson_IsUndrawnInTheViewModelPass")]
    public void AddCritBoosts_TheRecordersGlow_IsOnHisViewModelInItsPass(bool firstPerson)
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };
        ParticleControlPoint arms = ParticleControlPoint.Facing(new Vector3(7f, 8f, 9f), 30f);

        models.Hitboxes[PatientsGun] = Boxes;

        IReadOnlyList<ScenePlayer> drawn = firstPerson ? [MedicDrawn] : BothDrawn;

        if (firstPerson)
        {
            bursts.DrawnPlayers(drawn);
            models.Hitboxes[ViewmodelScene.ArmsEntityIndex] = Boxes;
            models.Origins[ViewmodelScene.ArmsEntityIndex] = arms;
        }

        bursts.AddCritBoosts(
            [PatientsGlow with { Weapon = CritBoostGlow.ViewModelEntity, OnViewModel = true }], drawn, NobodyPlayed, paused: false, 1000, systems);

        ParticleBurst glow = bursts.Bursts.ShouldHaveSingleItem();
        (glow.ViewModel, glow.Undrawn).ShouldBe((true, !firstPerson));

        if (firstPerson)
        {
            glow.At.ShouldBe(arms, "PATTACH_ABSORIGIN_FOLLOW on view model 0");
        }
        else
        {
            // Each frame puts the view model at the view's eye whether or not it is drawn (`CViewRender::SetUpViews`,
            // view.cpp:690-693, :764-767), which playing his recording is his eye: his origin plus the heavy's standing height.
            glow.At.ShouldBe(ParticleControlPoint.Facing(new Vector3(200f, 0f, 75f), 90f));
        }
    }

    /// <remarks>
    /// A landing held while there is no install is heard by the frame without scripts, not left for a later recording's first
    /// frame (B903 review 16); without the landing nothing is held — the control.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void StepCritPower_ALandingWithNoInstall_IsHeard(bool landed)
    {
        (BurstEffects bursts, FakePosedEntities _) = Drawn();

        if (landed)
        {
            bursts.LandCritPower();
        }

        bursts.CritPowerLanding.ShouldBe(landed);
        bursts.StepCritPower(1000, Looping, null, seeked: false);

        (bursts.CritPowerLanding, bursts.CritPowerSounds.Count).ShouldBe((false, 0));
    }

    /// <remarks>
    /// A frame that cannot draw the glow — no demo, no game, no particle systems — leaves a loop playing: only the display
    /// ending or a refresh destroys it (`tf_player_shared.cpp:7541-7547`; B903 review 17): the frame stops nothing, and
    /// a frame that draws it after does not start it again. A seek after it that the sound side reloaded for starts the
    /// loop again the frame after its landing; one it did not reload for leaves the loop playing — the control.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void StepOver_AFrameThatCannotDrawTheGlow_LeavesAPlayingLoop(bool reloaded, int startedAfterTheSeek)
    {
        int reloads = reloaded ? 1 : 0;
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };
        Dictionary<string, Audio.SoundScriptEntry> scripts = new(StringComparer.OrdinalIgnoreCase)
        {
            [CritPowerSounds.ScriptName] = new(CritPowerSounds.ScriptName, 1, new Audio.SoundRange(1f, 1f), new Audio.SoundRange(100f, 100f), new Audio.SoundRange(75f, 75f), ["crit_power.wav"]),
        };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 1000, systems);
        bursts.StepCritPower(1000, Looping, scripts, seeked: false);
        bursts.CritPowerSounds.Count.ShouldBe(1);

        bursts.StepOver(
            new BurstFrame(null, null, 2000, new FreeCamera(), [], null, 2000d, true, false, null, true, false, null, false),
            new BurstWorld(null, null, null, null, null, null, scripts));

        bursts.CritPowerSounds.ShouldBeEmpty();

        GlowFrame(2001, seeked: false).ShouldBeEmpty();
        GlowFrame(2500, seeked: true);
        GlowFrame(2501, seeked: false).Count.ShouldBe(startedAfterTheSeek);

        IReadOnlyList<SceneSound> GlowFrame(int tick, bool seeked)
        {
            bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, tick, systems);
            bursts.StepCritPower(tick, Looping, scripts, seeked, tick > 2001 ? reloads : 0);

            return bursts.CritPowerSounds;
        }
    }

    /// <remarks>
    /// A seek's landing on a frame that cannot draw the glow is taken there, hearing the sound side's reload count it is
    /// handed: a reload silenced the loop, and the next frame that draws it starts it again. Without a reload it plays on —
    /// the control (B903 review 18, Fable; merge review).
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void StepOver_ASeekBackLandingWhereTheGlowCannotBeDrawn_StartsTheLoopAgain(bool reloaded, int started)
    {
        int reloads = reloaded ? 1 : 0;
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };
        Dictionary<string, Audio.SoundScriptEntry> scripts = new(StringComparer.OrdinalIgnoreCase)
        {
            [CritPowerSounds.ScriptName] = new(CritPowerSounds.ScriptName, 1, new Audio.SoundRange(1f, 1f), new Audio.SoundRange(100f, 100f), new Audio.SoundRange(75f, 75f), ["crit_power.wav"]),
        };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 1000, systems);
        bursts.StepCritPower(1000, Looping, scripts, seeked: false);
        bursts.CritPowerSounds.Count.ShouldBe(1);
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 1200, systems);
        bursts.StepCritPower(1200, Looping, scripts, seeked: false);
        bursts.CritPowerSounds.ShouldBeEmpty();

        bursts.StepOver(
            new BurstFrame(null, null, 1100, new FreeCamera(), [], null, 1100d, true, false, null, true, false, null, true, reloads),
            new BurstWorld(null, null, null, null, null, null, scripts));
        bursts.CritPowerReloadsHeard.ShouldBe(reloads);
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 1101, systems);
        bursts.StepCritPower(1101, Looping, scripts, seeked: false, reloads);

        bursts.CritPowerSounds.Count.ShouldBe(started);
    }

    /// <remarks>
    /// **A frame that cannot draw the glow passes the demo charges it reached** (B906; review 2, Fable): their sounds are
    /// the frame's own, so a later frame does not burst them late. Stepped straight on, the control, 1001 hears 1000's
    /// `DemoCharge.ChargeCritOn`.
    /// </remarks>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void StepOver_AChargeReachedOnAFrameThatCannotDrawTheGlow_IsNotHeardOnTheNext(bool passed, int heard)
    {
        CritBoosts charged = new([], [], [new ChargeCritEdge(1000, Patient, Added: true)]);
        (BurstEffects bursts, FakePosedEntities _) = Drawn();
        Dictionary<string, Audio.SoundScriptEntry> scripts = new(StringComparer.OrdinalIgnoreCase)
        {
            ["DemoCharge.ChargeCritOn"] = new("DemoCharge.ChargeCritOn", 6, new Audio.SoundRange(0.25f, 0.25f), new Audio.SoundRange(100f, 100f), new Audio.SoundRange(74f, 74f), ["weapons/weapon_crit_charged_on.wav"]),
        };

        bursts.StepCritPower(999, new CritBoosts([], [], []), scripts, seeked: false);

        if (passed)
        {
            bursts.StepOver(
                new BurstFrame(null, null, 1000, new FreeCamera(), [], null, 1000d, true, false, null, true, false, null, false),
                new BurstWorld(null, null, null, null, null, null, scripts));
        }

        bursts.StepCritPower(1001, charged, scripts, seeked: false);

        int on = 0;

        foreach (SceneSound sound in bursts.CritPowerSounds)
        {
            on += sound.Name == "weapons/weapon_crit_charged_on.wav" && !sound.IsStop ? 1 : 0;
        }

        on.ShouldBe(heard);
    }

    /// <remarks>
    /// **The glow's player loops `Weapon_General.CritPower` from where the frame drew him** (`tf_player_shared.cpp:7603-7611`):
    /// the loop the host hands is what is started, on the frame that reaches it. With no install there are no scripts and
    /// nothing starts — the control.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void StepCritPower_ACritBoostedPlayer_StartsHisLoopFromWhereHeIsDrawn(bool scripted, int started)
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };
        Dictionary<string, Audio.SoundScriptEntry> scripts = new(StringComparer.OrdinalIgnoreCase)
        {
            [CritPowerSounds.ScriptName] = new(CritPowerSounds.ScriptName, 1, new Audio.SoundRange(1f, 1f), new Audio.SoundRange(100f, 100f), new Audio.SoundRange(75f, 75f), ["crit_power.wav"]),
        };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 1000, systems);
        bursts.StepCritPower(1000, Looping, scripted ? scripts : null, seeked: false);

        bursts.CritPowerSounds.Count.ShouldBe(started);

        if (scripted)
        {
            SceneSound loop = bursts.CritPowerSounds[0];
            (loop.Name, loop.EntityIndex, loop.Tick, loop.OriginX, loop.OriginY, loop.OriginZ).ShouldBe(("crit_power.wav", Patient, 1000, 200f, 0f, 0f));
        }
    }

    /// <remarks>
    /// **A dormant player loops from the origin last received** (`SceneDormantPlayer`), as the client still holds him: the
    /// loop names his entity (`SoundCreate( filter, entindex(), … )`, `tf_player_shared.cpp:7608`). Drawn, the frame's
    /// position wins, and one in neither list plays from the world's origin — the controls.
    /// </remarks>
    [TestCase(false, true, 30f)]
    [TestCase(true, true, 200f)]
    [TestCase(false, false, 0f)]
    public void StepCritPower_ADormantPlayer_StartsHisLoopWhereHeWasLastReceived(bool drawn, bool dormant, float x)
    {
        (BurstEffects bursts, FakePosedEntities _) = Drawn();
        Dictionary<string, Audio.SoundScriptEntry> scripts = new(StringComparer.OrdinalIgnoreCase)
        {
            [CritPowerSounds.ScriptName] = new(CritPowerSounds.ScriptName, 1, new Audio.SoundRange(1f, 1f), new Audio.SoundRange(100f, 100f), new Audio.SoundRange(75f, 75f), ["crit_power.wav"]),
        };

        bursts.DrawnPlayers(drawn ? BothDrawn : [MedicDrawn]);

        // The frame's own tick, which no `StepOver` has set here.
        bursts.Drawn.Keep(0, [], dormant ? [new SceneDormantPlayer(Patient, 30f, 0f, 0f, true)] : []);
        bursts.StepCritPower(1000, Looping, scripts, seeked: false);

        SceneSound loop = bursts.CritPowerSounds.ShouldHaveSingleItem();
        (loop.OriginX, loop.OriginY, loop.OriginZ).ShouldBe((x, 0f, 0f));
    }

    /// <summary>Where a playing frame drew the patient at a tick: one unit along x a tick.</summary>
    private static Dictionary<int, ScenePlayer> PatientWalking(int then) => new() { [Patient] = PatientDrawn with { X = then } };

    /// <summary>The control point a playing frame put the patient's glow on at a tick (<see cref="PatientWalking"/>).</summary>
    private static ParticleControlPoint WalkedTo(int then) => ParticleControlPoint.Facing(new Vector3(then, 0f, 0f), PatientDrawn.Yaw);

    /// <remarks>
    /// A weapon deleted under the glow releases it (`particle_property.cpp:69-74`, :259-279): the same effect, stopped at the
    /// deletion and released, with no owner to move its points or give it boxes, so it stays where the weapon was on the tick
    /// before. It is still drawn — `CNewParticleEffect::DrawModel` asks nothing of an owner (particles_new.cpp:509-601) —
    /// whatever is posed under the index now, and it fades rather than being removed.
    /// </remarks>
    [Test]
    public void AddCritBoosts_AGlowWhoseWeaponWasDeleted_IsDrawnStoppedAndReleasedOnItsLastPoint()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(
            [PatientsGlow with { Released = 995 }], BothDrawn, PatientWalking, paused: false, 1000, systems);

        ParticleBurst glow = bursts.Bursts.ShouldHaveSingleItem();
        glow.Key.ShouldBe(CritBoostKeys + (990L << 7) + Patient, "the same effect, not a new one");
        (glow.StopTick, glow.Released, glow.RemovedWhenUnoffered, glow.Undrawn).ShouldBe(((int?)995, true, false, false));
        glow.Model.ShouldBeNull("its control point's entity is gone");
        glow.At.ShouldBe(WalkedTo(994));
        Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> history = glow.History.ShouldNotBeNull();
        (history(993).At, history(998).At).ShouldBe((WalkedTo(993), WalkedTo(994)));
    }

    /// <summary>The patient's glow released by his gun's deletion at 995 and restarted at 996, on a new gun.</summary>
    private static readonly CritBoostRun Restarted = PatientsGlow with { Released = 995, Rearmed = 996 };

    /// <remarks>
    /// **(a) Restarted, it emits again on its last point** (`tf_player_shared.cpp:7595-7598`): holding a new gun, the think
    /// at 996 updates it, and `StartEmission` re-arms it — stopped 995 only, as a dormant owner's is. **(b) The boost ending
    /// at 998 only stops it** (:7533-7536): it fades from there. Before then it emits on with no stop — the control.
    /// </remarks>
    [TestCase(997, null)]
    [TestCase(1000, 998)]
    public void AddCritBoosts_AReleasedGlowRestarted_EmitsAgainOnItsLastPointUntilItIsStopped(int tick, int? stop)
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(
            [Restarted with { Stop = stop }], BothDrawn, PatientWalking, paused: false, tick, systems);

        ParticleBurst glow = bursts.Bursts.ShouldHaveSingleItem();
        (glow.Key, glow.StopTick, glow.Released, glow.Undrawn).ShouldBe((CritBoostKeys + (990L << 7) + Patient, stop, false, false));
        glow.At.ShouldBe(WalkedTo(994));
        Func<int, bool> stopped = glow.DormantAt.ShouldNotBeNull();
        (stopped(994), stopped(995), stopped(996)).ShouldBe((false, true, false));
    }

    /// <remarks>
    /// **A restart re-arms a glow whose weapon slept when it was deleted**: `StartEmission` (`tf_player_shared.cpp:7595-7598`)
    /// asks nothing of the dead weapon's dormancy, which stopped it from 993 and no longer reaches it (`~CParticleProperty`,
    /// particle_property.cpp:69-74). A weapon awake throughout is the control.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void AddCritBoosts_AReleasedGlowWhoseWeaponSleptRestarted_EmitsAgain(bool slept)
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(
            [Restarted], BothDrawn, PatientWalking, paused: false, 997, systems,
            dormantAt: (entity, then) => slept && entity == PatientsGun && then >= 993);

        Func<int, bool> stopped = bursts.Bursts.ShouldHaveSingleItem().DormantAt.ShouldNotBeNull();
        (stopped(994), stopped(995), stopped(996), stopped(997)).ShouldBe((slept, true, false, false));
    }

    /// <remarks>
    /// The deletion at 995 takes the released glow out of its weapon's property list (`particle_property.cpp:273-278`), so the
    /// index going dormant at 997 — a new entity in the slot — never reaches it: its dormancy stays what it was at 994.
    /// </remarks>
    [Test]
    public void AddCritBoosts_AReleasedGlowWhoseIndexSleepsAfter_IsNotMadeDormant()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(
            [PatientsGlow with { Released = 995 }], BothDrawn, NobodyPlayed, paused: false, 1000, systems,
            dormantAt: static (entity, then) => entity == PatientsGun && then >= 997);

        Func<int, bool> dormant = bursts.Bursts.ShouldHaveSingleItem().DormantAt.ShouldNotBeNull();
        dormant(1000).ShouldBeFalse();
    }

    /// <remarks>
    /// The weapon's property holds the glow, so the weapon going dormant stops its emission (`OwnerSetDormantTo`,
    /// particle_property.cpp:465-475); it runs on a change only, so a glow made on a weapon already dormant emits until the
    /// weapon's next sleep after a wake.
    /// </remarks>
    /// <param name="dormantFrom">The tick the weapon goes dormant through 1000.</param>
    /// <param name="dormantAt1000">Whether the glow is dormant at 1000.</param>
    [TestCase(995, true)]
    [TestCase(985, false)]
    public void AddCritBoosts_AWeaponGoneDormant_StopsItsGlowOnlyAfterAWake(int dormantFrom, bool dormantAt1000)
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(
            Kritzed, BothDrawn, NobodyPlayed, paused: false, 1000, systems,
            dormantAt: (entity, then) => entity == PatientsGun && then >= dormantFrom);

        Func<int, bool> dormant = bursts.Bursts.ShouldHaveSingleItem().DormantAt.ShouldNotBeNull();
        dormant(1000).ShouldBe(dormantAt1000);
        dormant(990).ShouldBeFalse();
    }

    /// <remarks>
    /// Made at 990 on a weapon asleep 985-992, the glow emits through that spell; the wake at 993 and the sleep at 996 are
    /// changes, and the second stops its emission (`OwnerSetDormantTo`, particle_property.cpp:465-475).
    /// </remarks>
    [Test]
    public void AddCritBoosts_AWeaponMadeAsleepThatWakesAndSleepsAgain_StopsItsGlowAtTheSecondSleep()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(
            Kritzed, BothDrawn, NobodyPlayed, paused: false, 1000, systems,
            dormantAt: static (entity, then) => entity == PatientsGun && (then is >= 985 and <= 992 || then >= 996));

        Func<int, bool> dormant = bursts.Bursts.ShouldHaveSingleItem().DormantAt.ShouldNotBeNull();
        dormant(991).ShouldBeFalse("the spell it was made in");
        dormant(994).ShouldBeFalse();
        dormant(1000).ShouldBeTrue();
    }

    /// <remarks>
    /// A seek to 1000 steps a glow made at 100 from the window's start, 934 — the control, a weapon never dormant. One awake
    /// at the make that went dormant at 900 stopped the emission, so it is dormant at 1000 as playing through it was (D270):
    /// the wake is counted from the make, not from the window, where the weapon is already asleep, and no tick of the window
    /// emits.
    /// </remarks>
    [TestCase(int.MaxValue, 934)]
    [TestCase(900, 1000)]
    public void AddCritBoosts_ASeekPastAWeaponGoneDormantBeforeTheWindow_KeepsItDormant(int sleeps, int from)
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(
            [PatientsGlow with { Made = 100 }], BothDrawn, NobodyPlayed, paused: false, 1000, systems, seeked: true,
            dormantAt: (entity, then) => entity == PatientsGun && then >= sleeps);

        ParticleBurst glow = bursts.Bursts.ShouldHaveSingleItem();
        glow.Tick.ShouldBe(from);
        glow.DormantAt.ShouldNotBeNull()(1000).ShouldBe(sleeps <= 1000);
    }

    [Test]
    public void AddCritBoosts_AWeaponNoPassHasPosed_IsOfferedUndrawn()
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[Patient] = Boxes;
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 1000, systems);
        ParticleBurst unposed = bursts.Bursts.ShouldHaveSingleItem("unoffered, it would be removed and later replayed afresh");
        unposed.Undrawn.ShouldBeTrue("his own boxes are not the weapon's");
        unposed.Model.ShouldBeNull();
    }

    /// <remarks>
    /// A glow met long after its making steps one second, its `_glow` child's life, and keeps that start while it plays; a
    /// seek meets it again from its own second (D270).
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void AddCritBoosts_MetAgainWhilePlaying_KeepsTheTickItWasFirstSteppedFrom(bool seeked)
    {
        (BurstEffects bursts, FakePosedEntities models) = Drawn();
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal) { [CritGlow.Name] = CritGlow };

        models.Hitboxes[PatientsGun] = Boxes;
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 2000, systems);
        bursts.AddCritBoosts(Kritzed, BothDrawn, NobodyPlayed, paused: false, 2010, systems, seeked);

        bursts.Bursts.Select(static burst => burst.Tick).ShouldBe([1934, seeked ? 1944 : 1934]);
    }

    [Test]
    public void AddOverheals_AnEarlierTickWithNoPlayedSampleOfHim_IsWhereThisFrameDrewHim()
    {
        (BurstEffects bursts, _) = Overhealing();

        bursts.AddOverheals(Overhealed, NobodyPlayed, paused: false, inEyes: null, 1000, Systems);

        bursts.Bursts[0].History.ShouldNotBeNull()(995).ShouldBe((ParticleControlPoint.Facing(new Vector3(200f, 0f, 0f), 20f), null));
    }

    /// <summary>The patient, a heavy, carrying a mark and a nemesis icon from tick 990.</summary>
    private static IReadOnlyList<ScenePlayer> Marked(int tick) =>
        tick >= 990
            ? [PatientDrawn with { OverheadEffects = [new OverheadIcon("mark_for_death", 990), new OverheadIcon("particle_nemesis_blue", 990)] }]
            : [];

    private static readonly Func<int, IReadOnlyList<SceneDormantPlayer>> NobodyDormant = static _ => [];

    /// <remarks>
    /// **A dormant player's icons stand at his last place** (B765): his think keeps the mark (`OverheadEffects.Dormant`) and
    /// nothing moves him. Entity 9, a soldier (68), dormant at (500, 0, 0) with no recorder: straight up, 88.
    /// </remarks>
    [Test]
    public void AddOverheadIcons_ADormantPlayersMark_StandsAtHisLastPlace()
    {
        (BurstEffects bursts, _) = Drawn();
        SceneDormantPlayer asleep = new(9, 500f, 0f, 0f, IsAlive: true)
        {
            OverheadEffects = [new OverheadIcon("mark_for_death", 995)], PlayerClass = 3,
        };

        bursts.AddOverheadIcons(
            _ => [], _ => [asleep], null, _ => Played, paused: false, inEyes: null, Vector3.Zero, 1000, Icons);

        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(new Vector3(500f, 0f, 88f));
    }

    private static readonly Dictionary<string, ParticleSystem> Icons = new(StringComparer.Ordinal)
    {
        ["mark_for_death"] = System("mark_for_death"),
        ["particle_nemesis_blue"] = System("particle_nemesis_blue"),
    };

    /// <remarks>
    /// **Each icon at his drawn origin plus `UpdateOverheadEffects`' offset** (B765): a heavy's 75 plus 20 up, and 24 apart
    /// across the line from the recorder (the medic, drawn this frame at 10, 20; played at 15, 20, a moment the frame does
    /// not show) to him. Stepped from tick 990, when they arrived.
    /// </remarks>
    [Test]
    public void AddOverheadIcons_APlayerWithTwoIcons_StandsThemSideBySideAboveHim()
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddOverheadIcons(Marked, NobodyDormant, Medic, _ => Played, paused: false, inEyes: null, Vector3.Zero, 1000, Icons);

        bursts.Bursts.Count.ShouldBe(2);
        Vector2 toHim = new(200f - 10f, 0f - 20f);

        for (int index = 0; index < 2; index++)
        {
            ParticleBurst icon = bursts.Bursts[index];
            icon.Definition.Name.ShouldBe(index == 0 ? "mark_for_death" : "particle_nemesis_blue");
            icon.Tick.ShouldBe(990);
            icon.At.ShouldBe(ParticleControlPoint.Facing(
                new Vector3(200f, 0f, 0f) + OverheadIcons.Offset(index, 2, 75f, toHim), 20f));
        }

        bursts.Bursts[0].At.At.ShouldNotBe(bursts.Bursts[1].At.At, "the control: side by side, not stacked");
    }

    /// <summary>
    /// `AddOverheadEffect` makes nothing where the effect is there already (c_tf_player.cpp:11574-11576): an icon worn for minutes is one effect, stepped from
    /// where a seek met it, and `RemoveOverheadEffect` destroys it at once (B1242).
    /// </summary>
    [Test]
    public void AddOverheadIcons_AnIconWornForLong_IsOneEffectThroughout()
    {
        (BurstEffects bursts, _) = Drawn();
        List<(long Key, int Tick)> seen = [];

        foreach ((int tick, bool seeked) in new[] { (5000, true), (5001, false), (5400, false), (6000, true) })
        {
            bursts.AddOverheadIcons(Marked, NobodyDormant, Medic, _ => Played, paused: false, inEyes: null, Vector3.Zero, tick, Icons, seeked);
            seen.Add((bursts.Bursts[^1].Key, bursts.Bursts[^1].Tick));
            bursts.Bursts[^1].RemovedWhenUnoffered.ShouldBeTrue();
        }

        seen.Select(static one => one.Key).Distinct().ShouldHaveSingleItem();
        seen.Select(static one => one.Tick).ShouldBe(
            [5000 - OverheadIcons.ReplayTicks, 5000 - OverheadIcons.ReplayTicks, 5000 - OverheadIcons.ReplayTicks, 6000 - OverheadIcons.ReplayTicks]);
    }

    /// <summary>
    /// An icon left out while the view is in its wearer's eyes, or while nothing has a place for him, is met afresh after it: stepped from two seconds
    /// back, not from where it was first met, which after minutes would be every tick between in one frame (B1242).
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void AddOverheadIcons_AnIconLeftOutForAFrame_IsMetAfresh(bool inHisEyes)
    {
        (BurstEffects bursts, _) = Drawn();
        int wearer = inHisEyes ? Patient : 77;
        Dictionary<string, ParticleSystem> mark = new(StringComparer.Ordinal)
        {
            ["mark_for_death"] = System("mark_for_death") with
            {
                Parameters = new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["control point to disable rendering if it is the camera"] = new DmxValue(DmxAttributeType.Whole, 0d),
                },
            },
        };
        IReadOnlyList<ScenePlayer> Worn(int tick) => [Marked(tick)[0] with { EntityIndex = wearer }];

        // 77 is drawn by nothing here, so his place is only what dormancy gives him.
        IReadOnlyList<SceneDormantPlayer> Asleep(int tick) =>
            tick == 5400 || inHisEyes ? [] : [new SceneDormantPlayer(77, 500f, 0f, 0f, IsAlive: true) { OverheadEffects = Marked(tick)[0].OverheadEffects, PlayerClass = 3 }];

        List<int> from = [];

        foreach (int tick in new[] { 5000, 5400, 5401 })
        {
            bool left = tick == 5400;
            int before = bursts.Bursts.Count;
            bursts.AddOverheadIcons(
                then => inHisEyes || left ? Worn(then) : [], Asleep, Medic, _ => Played, paused: false,
                inEyes: left && inHisEyes ? Patient : null, Vector3.Zero, tick, mark);

            (bursts.Bursts.Count - before).ShouldBe(left ? 0 : 1);

            if (!left)
            {
                from.Add(bursts.Bursts[^1].Tick);
            }
        }

        from.ShouldBe([5000 - OverheadIcons.ReplayTicks, 5401 - OverheadIcons.ReplayTicks]);
    }

    /// <remarks>
    /// **A recorder observing in chase sees from the camera** (`CBasePlayer::EyePosition`, baseplayer_shared.cpp:343-351):
    /// the line runs from the view's origin, not from his body. The camera at (200, -100) puts him due north: the icons
    /// spread along X. His body at (15, 20) would tilt them; the control is the body-relative row above.
    /// </remarks>
    [Test]
    public void AddOverheadIcons_ARecorderInChase_SpacesThemFromTheCamera()
    {
        (BurstEffects bursts, _) = Drawn();
        Dictionary<int, ScenePlayer> chasing = new(Played) { [Medic] = Played[Medic] with { ObserverMode = ObserverModes.Chase } };

        bursts.AddOverheadIcons(
            Marked, NobodyDormant, Medic, _ => chasing, paused: false, inEyes: null, new Vector3(200f, -100f, 50f), 1000, Icons);

        bursts.Bursts[0].At.At.ShouldBe(new Vector3(200f, 0f, 0f) + OverheadIcons.Offset(0, 2, 75f, new Vector2(0f, 100f)));
    }

    /// <summary>Paused, an icon has the axes of his entity as a playing frame had them on that tick, and not those of now (B1265).</summary>
    [Test]
    public void AddOverheadIcons_WhilePaused_HasThatTicksAxes()
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddOverheadIcons(Marked, NobodyDormant, null, _ => Played, paused: true, inEyes: null, Vector3.Zero, 1000, Icons);

        bursts.Bursts[0].At.Forward.ShouldBe(ParticleControlPoint.Facing(default, 10f).Forward);
    }

    /// <summary>The recorder's own angles are his view's, pitch and all: `GetVectors` turns his pluses by it (`c_baseplayer.cpp:706-710`).</summary>
    [Test]
    public void AddOverheals_OnOneLookingDown_IsPitchedWithHim()
    {
        (BurstEffects bursts, _) = Overhealing();

        bursts.DrawnPlayers([PatientDrawn with { AbsAngles = (30f, 0f, 0f) }]);
        bursts.AddOverheals(Overhealed, NobodyPlayed, paused: false, inEyes: null, 1000, Systems);

        ParticleControlPoint at = bursts.Bursts.ShouldHaveSingleItem().At;
        at.Forward.Z.ShouldBe(-0.5f, 0.0001f);
        at.Up.X.ShouldBe(0.5f, 0.0001f);
    }

    /// <remarks>With no local player the icon keeps the offset it was made with, straight up (`:11626-11628`).</remarks>
    [Test]
    public void AddOverheadIcons_WithNoRecorder_StandsStraightAboveHim()
    {
        (BurstEffects bursts, _) = Drawn();

        bursts.AddOverheadIcons(Marked, NobodyDormant, null, _ => Played, paused: false, inEyes: null, Vector3.Zero, 1000, Icons);

        bursts.Bursts[1].At.At.ShouldBe(new Vector3(200f, 0f, 95f));
    }

    /// <remarks>
    /// **An icon whose system is not loaded never entered the map** (`AddOverheadEffect` inserts only what `Create` made,
    /// `c_tf_player.cpp:11578-11586`), so the nemesis icon alone is centred: index 0 of 1.
    /// </remarks>
    [Test]
    public void AddOverheadIcons_AnIconWhoseSystemIsMissing_LeavesTheOtherCentred()
    {
        (BurstEffects bursts, _) = Drawn();
        Dictionary<string, ParticleSystem> nemesisOnly = new(StringComparer.Ordinal)
        {
            ["particle_nemesis_blue"] = Icons["particle_nemesis_blue"],
        };

        bursts.AddOverheadIcons(Marked, NobodyDormant, Medic, _ => Played, paused: false, inEyes: null, Vector3.Zero, 1000, nemesisOnly);

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(ParticleControlPoint.Facing(
            new Vector3(200f, 0f, 0f) + OverheadIcons.Offset(0, 1, 75f, new Vector2(190f, -20f)), 20f));
    }

    /// <remarks>
    /// **A system that skips rendering on the camera's entity is not drawn on the player whose eyes the view is in**
    /// (`m_nSkipRenderControlPoint`, particles_new.cpp:541-571). The same icon without the setting is the control.
    /// </remarks>
    [TestCase(true, 0, TestName = "AddOverheadIcons_AnIconSkippingTheCameraOnThePlayerInEyes_IsNotDrawn")]
    [TestCase(false, 1, TestName = "AddOverheadIcons_AnIconWithoutTheSkipOnThePlayerInEyes_IsDrawn")]
    public void AddOverheadIcons_ThePlayerInEyes_HidesWhatSkipsTheCamera(bool skips, int drawn)
    {
        (BurstEffects bursts, _) = Drawn();
        Dictionary<string, ParticleSystem> mark = new(StringComparer.Ordinal)
        {
            ["mark_for_death"] = System("mark_for_death") with
            {
                Parameters = skips
                    ? new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                    {
                        ["control point to disable rendering if it is the camera"] = new DmxValue(DmxAttributeType.Whole, 0d),
                    }
                    : new Dictionary<string, DmxValue>(StringComparer.Ordinal),
            },
        };

        bursts.AddOverheadIcons(Marked, NobodyDormant, Medic, _ => Played, paused: false, inEyes: Patient, Vector3.Zero, 1000, mark);

        bursts.Bursts.Count.ShouldBe(drawn);
    }
}
