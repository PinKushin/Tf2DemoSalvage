using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The half of <see cref="BurstEffects"/> that reads a demo: explosions (`TFExplosionCallback`, tf_fx_explosions.cpp),
/// tracers (`ParticleTracerCallback`), blood (`TFBloodSprayCallback`), splashes (`TFSplashCallbackHelper`,
/// tf_fx_impacts.cpp:141), sentry and weapon muzzle flashes (`CTFWeaponBase::CreateMuzzleFlashEffects`) and dispatched
/// particles (`ParticleEffectCallback`, c_particle_system.cpp:181).
/// </summary>
/// <remarks>
/// **Every demo here is one this file wrote** (D38, D213): a temp entity with chosen fields, through the decoder
/// and the feeds production uses, then the burst the presenter offers for it — its key, its system, its control points
/// and its tick. Slice 1 of D214 moved this code with only four screenshots holding it; these are what it lacked.
/// </remarks>
public sealed class BurstEffectsStepTests
{
    private const int Red = 2;
    private const int Blue = 3;
    private const int Soldier = 1;
    private const int Scout = 2;
    private const int Weapon = 50;
    private const int Sentry = 30;

    private const long TracerKeys = 1L << 32;
    private const long BloodKeys = 2L << 32;
    private const long MuzzleFlashKeys = 3L << 32;
    private const long ParticleDispatchKeys = 4L << 32;
    private const long WeaponFlashKeys = 5L << 32;
    private const long TfParticleKeys = 6L << 32;
    private const long SplashKeys = 8L << 32;

    private static readonly string[] EffectNames = [string.Empty, "ParticleEffect", SentryMuzzleFlash.EffectName, "Impact"];

    private static readonly string[] ParticleNames = [string.Empty, "rocketjump_smoke", "not_loaded", "test_finished"];

    /// <summary>The dispatched system emits for ever, so an offer outlives its first step; every other one has no emitter and finishes at once.</summary>
    private static readonly Dictionary<string, ParticleSystem> Systems = new[]
    {
        ExplosionEffects.DefaultEffect, "bullet_tracer01_red", BloodEffects.Impact, BloodEffects.Spray, BloodEffects.SprayFar,
        "water_bulletsplash01", SentryMuzzleFlash.Level1, SentryMuzzleFlash.Level2, "rocketjump_smoke", "muzzle_scattergun",
        WeaponMuzzleFlashes.BackblastSystem, "test_finished", "blood_decap",
        "burningplayer_corpse", "electrocuted_blue", "drg_fiery_death", "drg_bison_muzzleflash",
        "drg_cow_muzzleflash_normal", "drg_cow_muzzleflash_charged", "bombinomicon_burningdebris", "bombinomicon_burningdebris_halloween",
    }.ToDictionary(
        static name => name,
        static name => new ParticleSystem(
            name,
            name == "rocketjump_smoke"
                ? [new ParticleFunction("emit_continuously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["emission_rate"] = new DmxValue(DmxAttributeType.Real, 10f),
                })]
                : [],
            [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
        StringComparer.Ordinal);

    private static readonly Dictionary<string, byte[]> Files = new(StringComparer.Ordinal)
    {
        ["scripts/tf_weapon_scattergun.txt"] = Encoding.UTF8.GetBytes(
            "WeaponData\n{\n\"MuzzleFlashParticleEffect\" \"muzzle_scattergun\"\n}\n"),
        ["scripts/tf_weapon_rocketlauncher.txt"] = Encoding.UTF8.GetBytes("WeaponData\n{\n}\n"),
    };

    private static readonly ItemSchema Items = ItemSchema.Read(Encoding.UTF8.GetBytes(
        """
        "items_game"
        {
            "items"
            {
                "200" { "item_class" "tf_weapon_scattergun" }
                "513" { "item_class" "tf_weapon_rocketlauncher" }
                "441" { "item_class" "tf_weapon_particle_cannon" }
                "442" { "item_class" "tf_weapon_raygun" }
                "46" { "item_class" "tf_weapon_lunchbox_drink" }
                "222" { "item_class" "tf_weapon_jar_milk" "visuals" { "custom_particlesystem" { "system" "test_milk" } } }
                "812" { "item_class" "tf_weapon_cleaver" }
            }
        }
        """));

    private static readonly Dictionary<string, SoundScriptEntry> Scripts = new(StringComparer.Ordinal)
    {
        [TracerWhiz.Sound] = new SoundScriptEntry(
            TracerWhiz.Sound, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["whiz.wav"]),
    };

    private static readonly SyntheticEffects.Placed[] Players =
    [
        new(Soldier, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, Red)),
        new(Scout, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(300f, 0f, 0f, Blue)),
    ];

    private static readonly FreeCamera FarAway = new() { Origin = (5000f, 5000f, 5000f) };

    private static DemoMoments Timeline(params SyntheticEffects.Effect[] effects) =>
        Hosted.Drawn(SyntheticEffects.Demo(Players, EffectNames, ParticleNames, [], effects));

    private static SyntheticEffects.Effect Effect(int tick, string className, params (string Name, PropertyValue Value)[] values) =>
        new(tick, className, values.ToDictionary(static value => value.Name, static value => value.Value, StringComparer.Ordinal));

    private static (string, PropertyValue) Number(string name, int value) => (name, PropertyValue.FromInt(value));

    private static (string, PropertyValue) Real(string name, float value) => (name, PropertyValue.FromFloat(value));

    private static (string, PropertyValue) Triple(string name, float x, float y, float z) =>
        (name, PropertyValue.FromVector(x, y, z));

    private static (BurstEffects Bursts, FakePosedEntities Models, ParticleEffects Particles) Presenter()
    {
        FakePosedEntities models = new();
        ParticleEffects particles = new();

        return (new BurstEffects(particles, models, new RecordingLogger()), models, particles);
    }

    private static BurstFrame Frame(DemoMoments whole, int tick, FreeCamera? viewing = null, bool firstPerson = false, int? followed = null, bool drawViewmodel = true) =>
        new(null, null, tick, viewing ?? FarAway, [], whole, tick, true, firstPerson, followed, drawViewmodel, false, null,
            Effects: Hosted.Fired(whole), HealBeams: Hosted.Host(whole)?.HealBeams, MuzzleFlashes: Hosted.Host(whole)?.MuzzleFlashes, Dormancy: Hosted.Host(whole)?.Dormancy);

    private static BurstWorld World(IReadOnlyList<ShotTracer>? tracers = null, IReadOnlyList<ShotImpact>? impacts = null) =>
        new(Systems, tracers, impacts, null, static path => Files.GetValueOrDefault(path), Items, Scripts);

    private static SyntheticEffects.Effect Explosion(int tick, int weapon = 0, int custom = 65535) => Effect(
        tick,
        "CTETFExplosion",
        Real("m_vecOrigin[0]", 100f), Real("m_vecOrigin[1]", 200f), Real("m_vecOrigin[2]", 300f),
        Triple("m_vecNormal", 0f, 0f, 1f), Number("m_iWeaponID", weapon), Number("entindex", 2047),
        Number("m_iCustomParticleIndex", custom));

    /// <summary>A blast that names its own effect, as a Rocket Jumper's does (`tf_weaponbase_rocket.cpp:468`), draws that one out of the demo's table (B1207).</summary>
    [Test]
    public void StepOver_AnExplosionThatNamesItsEffect_IsThatEffect()
    {
        DemoMoments whole = Timeline(Explosion(100, custom: 3));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Explosions.All.ShouldHaveSingleItem().Tick;
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, fired), World());

        bursts.Bursts.ShouldHaveSingleItem().Definition.Name.ShouldBe("test_finished");
    }

    /// <summary>
    /// A blast where the client's map has water as it fires takes its weapon's water effect (`tf_fx_explosions.cpp:73`, `:100-107`; B1074): asked by the
    /// host at the blast's own place, and of water alone.
    /// </summary>
    [TestCase(0x20, "water_bulletsplash01")]
    [TestCase(0x10, ExplosionEffects.DefaultEffect, Description = "slime")]
    public void StepOver_AnExplosionInWater_IsItsWeaponsWaterEffect(int contents, string effect)
    {
        const int rocketLauncher = 22;
        byte[] demo = SyntheticEffects.Demo(Players, EffectNames, ParticleNames, [], Explosion(100, rocketLauncher));
        DemoMoments whole = Hosted.Build(demo);
        EffectFeeds feeds = SyntheticEffects.Played(
            demo,
            list: () => new ClientEntityList(static _ => false)
            {
                PointContents = _ => (x, y, z) => (x, y, z) == (100f, 200f, 300f) ? contents : 0,
            }).Effects;
        SceneExplosion blast = feeds.Explosions.All.ShouldHaveSingleItem();
        blast.ShouldSatisfyAllConditions(
            () => blast.WeaponId.ShouldBe(rocketLauncher),
            () => (blast.X, blast.Y, blast.Z).ShouldBe((100f, 200f, 300f)),
            () => blast.InWater.ShouldBe(contents == 0x20));
        int fired = blast.Tick;
        (BurstEffects bursts, _, _) = Presenter();
        BurstWorld world = new(
            Systems, null, null, null,
            static path => path.Equals("scripts/tf_weapon_rocketlauncher.txt", StringComparison.OrdinalIgnoreCase)
                ? Encoding.UTF8.GetBytes("WeaponData\n{\n\"ExplosionWaterEffect\" \"water_bulletsplash01\"\n}\n")
                : null,
            Items, Scripts);

        bursts.StepOver(Frame(whole, fired) with { Effects = feeds }, world);

        bursts.Bursts.ShouldHaveSingleItem().Definition.Name.ShouldBe(effect);
    }

    /// <remarks>
    /// **The bursts step on the frame's clock** (B876 session 5m): after a seek, `gpGlobals->curtime` runs on the clock the
    /// skip left, which the moment source hands; with no source, the demo's own stands.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void StepOver_AFrameWhoseSourceHoldsASeeksClock_StepsTheEffectsOnIt(bool fromSource)
    {
        DemoMoments whole = Timeline(Explosion(100));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Explosions.All.ShouldHaveSingleItem().Tick;
        (BurstEffects bursts, _, ParticleEffects particles) = Presenter();
        ClientClock seek = new();
        BurstFrame frame = Frame(whole, fired);

        bursts.StepOver(fromSource ? frame with { Source = new MomentPresenterTests.StubSource { Clock = seek } } : frame, World());

        particles.Clock.ShouldBeSameAs(fromSource ? seek : whole.Clock);
    }

    /// <remarks>
    /// A frame with no particle systems draws no glow, but it is heard: a landing held is taken there, not left for a later
    /// recording's first frame (B903 review 16, Gemini). Without the landing nothing is held — the control.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void StepOver_ALandingOnAFrameWithNoSystems_IsHeard(bool landed)
    {
        (BurstEffects bursts, _, _) = Presenter();

        if (landed)
        {
            bursts.LandCritPower();
        }

        bursts.CritPowerLanding.ShouldBe(landed);
        bursts.StepOver(Frame(Timeline(Explosion(100)), 100), World() with { Systems = null });

        (bursts.CritPowerLanding, bursts.CritPowerSounds.Count).ShouldBe((false, 0));
    }

    [Test]
    public void StepOver_AnExplosionOnAFloor_IsTheDefaultEffectAtItsOriginFacingAlongTheNormal()
    {
        DemoMoments whole = Timeline(Explosion(100));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Explosions.All.ShouldHaveSingleItem().Tick;
        (BurstEffects bursts, _, ParticleEffects particles) = Presenter();

        bursts.StepOver(Frame(whole, fired), World()).ShouldBeEmpty("an explosion makes no whiz");

        ParticleBurst burst = bursts.Bursts.ShouldHaveSingleItem();

        burst.Key.ShouldBe(0, "an explosion's key is its index in the feed");
        burst.Definition.Name.ShouldBe(ExplosionEffects.DefaultEffect);
        burst.At.At.ShouldBe(new Vector3(100f, 200f, 300f));
        Vector3.Distance(burst.At.Forward, Vector3.UnitZ).ShouldBeLessThan(1e-5f, "VectorAngles of the normal, then AngleVectors");
        burst.Tick.ShouldBe(fired);
        burst.End.ShouldBeNull();
        particles.BurstCount.ShouldBe(1, "what is offered is what is stepped");
    }

    /// <remarks>**The frame's moment reaches the bursts** (D221): a frame half a tick on steps the explosion by half a tick.</remarks>
    [Test]
    public void StepOver_AFrameHalfATickLater_StepsTheBurstByHalfATick()
    {
        DemoMoments whole = Timeline(Explosion(100));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Explosions.All.ShouldHaveSingleItem().Tick;
        (BurstEffects bursts, _, ParticleEffects particles) = Presenter();

        // An explosion still running: one with nothing in it is finished after its first step and, rightly, not stepped again.
        Dictionary<string, ParticleSystem> running = new(Systems, StringComparer.Ordinal)
        {
            [ExplosionEffects.DefaultEffect] = new ParticleSystem(
                ExplosionEffects.DefaultEffect,
                [
                    new ParticleFunction("emit_continuously", "emitter", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                    {
                        // Not 0: a rate-0 emitter may create no more, so the engine finishes it at once (B557 row 17).
                        ["emission_rate"] = new(DmxAttributeType.Real, 1d / 60d),
                        ["emission_duration"] = new(DmxAttributeType.Real, 3600d),
                    }),
                ],
                [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
        };

        bursts.StepOver(Frame(whole, fired + 1), World() with { Systems = running });
        float before = particles.BurstParticles(0)!.Age;

        bursts.StepOver(Frame(whole, fired + 1) with { ShownTick = fired + 1.5d }, World() with { Systems = running });

        (particles.BurstParticles(0)!.Age - before).ShouldBe(0.5f * whole.IntervalPerTick, 1e-6f);
        particles.BurstSteps(0).ShouldBe(2, "one tick on landing, then one step for the half");
    }

    [TestCase(-1, 0, TestName = "StepOver_TheTickBeforeAnExplosionFires_OffersNone")]
    [TestCase(200, 1, TestName = "StepOver_TwoHundredTicksAfterAnExplosion_StillOffersIt")]
    [TestCase(201, 0, TestName = "StepOver_PastAnExplosionsWindow_OffersNone")]
    public void StepOver_AroundAnExplosionsWindow_OffersItForTwoHundredTicks(int after, int expected)
    {
        DemoMoments whole = Timeline(Explosion(100));
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, Hosted.Fired(whole).ShouldNotBeNull().Explosions.All[0].Tick + after), World());

        bursts.Bursts.Count.ShouldBe(expected);
    }

    [Test]
    public void StepOver_WithNoGameToReadFrom_OffersNothing()
    {
        DemoMoments whole = Timeline(Explosion(100));
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, Hosted.Fired(whole).ShouldNotBeNull().Explosions.All[0].Tick), World() with { Read = null });

        bursts.Bursts.ShouldBeEmpty();
    }

    [Test]
    public void StepOver_AnEffectWhoseSystemTheMapDidNotLoad_DrawsNothing()
    {
        DemoMoments whole = Timeline(Explosion(100));
        (BurstEffects bursts, _, _) = Presenter();
        Dictionary<string, ParticleSystem> without = new(Systems, StringComparer.Ordinal);

        without.Remove(ExplosionEffects.DefaultEffect);
        bursts.StepOver(Frame(whole, Hosted.Fired(whole).ShouldNotBeNull().Explosions.All[0].Tick), World() with { Systems = without });

        bursts.Bursts.ShouldBeEmpty("a missing effect is a missing effect, not a chequer");
    }

    private static ShotTracer Tracer(int tick, int bullet = 0) =>
        new(0, bullet, tick, Soldier, Weapon, "bullet_tracer01_red", (0f, 0f, 64f), (500f, 0f, 64f), (1000f, 0f, 64f));

    [Test]
    public void StepOver_ATracerOnItsOwnTick_RunsFromTheWeaponsMuzzleToWhereTheBulletStopped()
    {
        DemoMoments whole = Timeline();
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));
        bursts.StepOver(Frame(whole, 100), World([Tracer(100)]));

        ParticleBurst tracer = bursts.Bursts.ShouldHaveSingleItem();

        tracer.Key.ShouldBe(TracerKeys);
        tracer.Definition.Name.ShouldBe("bullet_tracer01_red");
        tracer.At.At.ShouldBe(new Vector3(20f, 0f, 60f), "FireBullet's pWeapon->GetAttachment( iAttachment, vecStart )");
        tracer.End.ShouldBe(ParticleControlPoint.Unoriented(new Vector3(500f, 0f, 64f)));
        Vector3.Distance(tracer.At.Forward, Vector3.Normalize(new Vector3(480f, 0f, 4f))).ShouldBeLessThan(1e-5f, "control point 0 faces the end");
        tracer.Tick.ShouldBe(100);
    }

    [Test]
    public void StepOver_ATracerWhoseGunMovesAfterwards_KeepsThePathItWasFirstDrawnOn()
    {
        DemoMoments whole = Timeline();
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ShotTracer[] tracers = [Tracer(100)];

        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));
        bursts.StepOver(Frame(whole, 100), World(tracers));
        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(-90f, 50f, 60f));
        bursts.StepOver(Frame(whole, 101), World(tracers));

        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(new Vector3(20f, 0f, 60f), "read once, as the engine reads it when the shot arrives");
    }

    [Test]
    public void StepOver_ATracerWhoseWeaponIsNotPosed_StartsAtTheBulletsOrigin()
    {
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Timeline(), 100), World([Tracer(100)]));

        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(new Vector3(0f, 0f, 64f));
    }

    [TestCase(120, 1, TestName = "StepOver_ATracerAHundredAndTwentyTicksOld_IsStillOffered")]
    [TestCase(121, 0, TestName = "StepOver_ATracerPastItsWindow_IsNotOffered")]
    public void StepOver_AroundATracersWindow_OffersItForItsLongestTrip(int after, int expected)
    {
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Timeline(), 100 + after), World([Tracer(100)]));

        bursts.Bursts.Count.ShouldBe(expected);
    }

    /// <summary>A camera the tracer of <see cref="Tracer"/> passes ten units beside.</summary>
    private static readonly FreeCamera BesideThePath = new() { Origin = (250f, 10f, 64f) };

    [Test]
    public void StepOver_ATracerPassingTheListenerOnItsOwnTick_WhizzesFromItsStartInItsShotsOrder()
    {
        DemoMoments whole = Timeline();
        (BurstEffects bursts, _, _) = Presenter();

        SceneSound whiz = bursts.StepOver(Frame(whole, 100, BesideThePath), World([Tracer(100, bullet: 4) with { Place = 7 }])).ShouldHaveSingleItem();

        whiz.ShouldBe(TracerWhiz.SoundAt(100, (0f, 0f, 64f), Scripts, new ClientSoundOrder(ClientSoundPhase.TempEntities, 7, 4)).ShouldNotBeNull());
    }

    /// <summary>
    /// The recorder's own tracer (B945): from the view model's `muzzle` in his own eyes and from his world weapon's outside them
    /// (`tf_player_shared.cpp:10556-10592`), then 4 along his view's right and half a unit down in either
    /// (`fx_tracer.cpp:158-171`). A view model with no weapon attached to the hands is the arms' own.
    /// </summary>
    [TestCase(true, true, 11f, 5f, 59.5f)]
    [TestCase(true, false, 21f, 5f, 59.5f)]
    [TestCase(false, true, 31f, 5f, 59.5f)]
    public void StepOver_TheRecordersOwnTracer_StartsBesideTheMuzzleTheViewShows(bool firstPerson, bool attached, float x, float y, float z)
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Named[(ViewmodelScene.ArmsEntityIndex, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(21f, 1f, 60f));
        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(31f, 1f, 60f));
        if (attached)
        {
            models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(11f, 1f, 60f));
        }

        bursts.StepOver(
            Frame(Timeline(), 100, firstPerson: firstPerson, followed: Soldier), World([Tracer(100) with { OwnRight = Vector3.UnitY }]));

        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(new Vector3(x, y, z));
    }

    /// <summary>Another player's tracer never asks for a view model, whoever's eyes the view is in: `C_TEFireBullets` gives no `pWpn`.</summary>
    [Test]
    public void StepOver_AWatchedPlayersTracer_StartsAtHisWorldWeapon()
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(11f, 1f, 60f));
        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(31f, 1f, 60f));

        bursts.StepOver(Frame(Timeline(), 100, firstPerson: true, followed: Soldier), World([Tracer(100)]));

        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(new Vector3(31f, 1f, 60f));
    }

    [Test]
    public void StepOver_ATracerFirstMetTicksAfterItWasFired_MakesNoWhiz()
    {
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Timeline(), 105, BesideThePath), World([Tracer(100)])).ShouldBeEmpty("made in a stretch nobody heard");
        bursts.Bursts.ShouldHaveSingleItem().End.ShouldBe(ParticleControlPoint.Unoriented(new Vector3(500f, 0f, 64f)));
    }

    [Test]
    public void StepOver_TwoTracersPassingWithinATenthOfASecond_WhizOnce()
    {
        (BurstEffects bursts, _, _) = Presenter();
        ShotTracer[] tracers = [Tracer(100), Tracer(103, bullet: 1)];

        bursts.StepOver(Frame(Timeline(), 100, BesideThePath), World(tracers)).Count.ShouldBe(1);
        bursts.StepOver(Frame(Timeline(), 103, BesideThePath), World(tracers)).ShouldBeEmpty("g_BulletWhiz.m_nextWhizTime: 0.1 s is 6.7 ticks");
    }

    /// <summary>
    /// **The whiz's 0.1 s is `gpGlobals->curtime`** (`FX_TracerSound`, clientsideeffects_test.cpp:262,288; B880 review 14,
    /// item 1): two tracers eight demo ticks apart (0.12 s) whiz twice, but with a server pause read at 101 and lifted at
    /// 106 between them the client's clock has run three ticks (0.045 s), so the second is inside the cooldown.
    /// </summary>
    [TestCase(false, 2, TestName = "StepOver_TwoTracersEightTicksApart_WhizTwice")]
    [TestCase(true, 1, TestName = "StepOver_TwoTracersEightTicksApartAcrossAServerPause_WhizOnce")]
    public void StepOver_TwoTracersAroundAServerPause_CoolDownOnTheClientsClock(bool paused, int expected)
    {
        DemoMoments whole = Timeline();

        if (paused)
        {
            whole.Clock.Pause(101, true);
            whole.Clock.Pause(106, false);
        }

        (BurstEffects bursts, _, _) = Presenter();
        ShotTracer[] tracers = [Tracer(100), Tracer(108, bullet: 1)];

        int whizzes = bursts.StepOver(Frame(whole, 100, BesideThePath), World(tracers)).Count +
                      bursts.StepOver(Frame(whole, 108, BesideThePath), World(tracers)).Count;

        whizzes.ShouldBe(expected);
    }

    [Test]
    public void StepOver_Blood_IsItsImpactAndItsSprayTurnedAgainstTheViewItArrivedUnder()
    {
        DemoMoments whole = Timeline(Effect(
            100,
            "CTETFBlood",
            Real("m_vecOrigin[0]", 0f), Real("m_vecOrigin[1]", 0f), Real("m_vecOrigin[2]", 50f),
            Triple("m_vecNormal", 1f, 0f, 0f), Number("entindex", Scout)));
        SceneBlood blood = Hosted.Fired(whole).ShouldNotBeNull().Blood.All.ShouldHaveSingleItem();
        FreeCamera viewing = new() { Origin = (-300f, 0f, 50f), Angles = (0f, 0f, 0f) };
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, blood.Tick, viewing), World());

        (BloodBurst impact, BloodBurst spray) = BloodEffects.For(
            blood, new Vector3(-300f, 0f, 50f), (0f, 0f, 0f), SeededDraw.For(SeededDraw.Of(0, 0, salt: 2)));

        bursts.Bursts.Count.ShouldBe(2);
        bursts.Bursts[0].ShouldBe(new ParticleBurst(
            BloodKeys, Systems[impact.System], impact.Point, blood.Tick, ParticleControlPoint.Unoriented(impact.Point.At)));
        bursts.Bursts[1].ShouldBe(new ParticleBurst(
            BloodKeys + 1, Systems[spray.System], spray.Point, blood.Tick, ParticleControlPoint.Unoriented(spray.Point.At)));
        spray.Point.ShouldNotBe(impact.Point, "the control: the normal faces the view, so the spray is pushed aside");

        // The camera turns away; the spray does not swing with it.
        bursts.StepOver(Frame(whole, blood.Tick + 1, new FreeCamera { Origin = (0f, 900f, 50f), Angles = (0f, -90f, 0f) }), World());

        bursts.Bursts[1].At.ShouldBe(spray.Point, "MainViewOrigin and MainViewAngles are read inside the callback, once");
    }

    private static ShotImpact IntoWater(int tick) =>
        new(0, 0, tick, Soldier, Red, (0f, 0f, 64f), (500f, 0f, 0f), (1000f, 0f, 0f), -1)
        {
            WaterEntry = (250f, 0f, 32f),
            Splash = "water_bulletsplash01",
        };

    [TestCase(0, 1, TestName = "StepOver_ABulletIntoWater_SplashesWhereItEntered")]
    [TestCase(66, 1, TestName = "StepOver_ASplashASecondOld_IsStillOffered")]
    [TestCase(67, 0, TestName = "StepOver_ASplashPastItsWindow_IsNotOffered")]
    public void StepOver_ABulletThatEnteredWater_SplashesAtTheSurfaceForASecond(int after, int expected)
    {
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Timeline(), 100 + after), World(impacts: [IntoWater(100), IntoWater(100) with { WaterEntry = null }]));

        bursts.Bursts.Count.ShouldBe(expected, "and the bullet that entered no water makes none");

        if (expected == 1)
        {
            bursts.Bursts[0].ShouldBe(new ParticleBurst(
                SplashKeys, Systems["water_bulletsplash01"], ParticleControlPoint.Unoriented(new Vector3(250f, 0f, 32f)), 100));
        }
    }

    private static SyntheticEffects.Effect SentryFlash(int tick, int level) => Effect(
        tick, "CTEEffectDispatch", Number("m_iEffectName", 2), Number("m_fFlags", level), Number("entindex", Sentry),
        Number("m_nAttachmentIndex", 3));

    [TestCase(1, SentryMuzzleFlash.Level1, TestName = "StepOver_ALevelOneSentrysFlash_IsMuzzleSentryOnItsBarrel")]
    [TestCase(2, SentryMuzzleFlash.Level2, TestName = "StepOver_ALevelTwoSentrysFlash_IsMuzzleSentry2OnItsBarrel")]
    public void StepOver_ASentrysMuzzleFlash_FollowsTheBarrelItNames(int level, string system)
    {
        DemoMoments whole = Timeline(SentryFlash(100, level));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All.ShouldHaveSingleItem().Tick;
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint barrel = ParticleControlPoint.Facing(new Vector3(700f, 0f, 40f), 30f);

        models.Numbered[(Sentry, 3)] = barrel;
        bursts.StepOver(Frame(whole, fired), World());

        bursts.Bursts.ShouldHaveSingleItem().ShouldBe(new ParticleBurst(MuzzleFlashKeys, Systems[system], barrel, fired));

        // PATTACH_POINT_FOLLOW: the barrel is read every frame.
        ParticleControlPoint turned = ParticleControlPoint.Facing(new Vector3(700f, 0f, 40f), 90f);

        models.Numbered[(Sentry, 3)] = turned;
        bursts.StepOver(Frame(whole, fired + 1), World());

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(turned);
    }

    /// <remarks>
    /// **A decapitated corpse spurts `blood_decap` from its `head`, following it** (B762): `ParticleProp()->Create(
    /// "blood_decap", PATTACH_POINT_FOLLOW, "head" )` when the ragdoll is made and is a decapitation
    /// (`c_tf_player.cpp:1247-1257`). The head is the BODY's, drawn as `RagdollProps.FirstCorpseEntityIndex` plus the
    /// corpse's place in the list, not the server's ragdoll slot, which nothing poses. It is read every frame. Two
    /// decapitations keep two keys.
    /// </remarks>
    [Test]
    public void StepOver_TwoDecapitatedCorpses_SpurtFromTheirBodysHeadsAndFollowThem()
    {
        DemoMoments moments = Corpses(Decapitation, (104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint head = ParticleControlPoint.Facing(new Vector3(10f, 20f, 30f), 0f);
        ParticleControlPoint other = ParticleControlPoint.Facing(new Vector3(-10f, 20f, 30f), 0f);
        IReadOnlyList<SceneRagdoll> made = Through(moments, 104, 105);

        models.Named[(RagdollProps.FirstCorpseEntityIndex, "head")] = head;
        models.Named[(RagdollProps.FirstCorpseEntityIndex + 1, "head")] = other;

        // The server's slot answers a head too, which only a lookup by the wrong index would find.
        models.Named[(made[0].EntityIndex, "head")] = ParticleControlPoint.Facing(Vector3.One, 0f);

        bursts.StepOver(Bleeding(moments, 105), World());

        bursts.Bursts.ShouldBe(
        [
            new ParticleBurst(DecapitationKeys, Systems["blood_decap"], head, made[0].FirstTick),
            new ParticleBurst(DecapitationKeys + 1, Systems["blood_decap"], other, 105),
        ]);

        ParticleControlPoint fallen = ParticleControlPoint.Facing(new Vector3(10f, 20f, 5f), 0f);

        models.Named[(RagdollProps.FirstCorpseEntityIndex, "head")] = fallen;
        bursts.StepOver(Bleeding(moments, 106) with { Seeked = true }, World());

        bursts.Bursts[0].At.ShouldBe(fallen);
    }

    /// <summary>
    /// One that died alight and shocked is made with both effects (`c_tf_player.cpp:928-940`, B1092), on its body as it falls, unturned: the entity's
    /// origin is the ragdoll's, its root bone. The control: with no body posed it has neither.
    /// </summary>
    [Test]
    public void StepOver_ACorpseThatDiedAlightAndShocked_BurnsWhereItsBodyIs()
    {
        DemoMoments moments = Corpses(null, ["m_bBurning", "m_bElectrocuted"]);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        int made = Through(moments, 104).ShouldHaveSingleItem().FirstTick;

        bursts.StepOver(Bleeding(moments, 104), World());
        bursts.Bursts.ShouldBeEmpty();

        foreach (Vector3 at in new[] { new Vector3(10f, 20f, 60f), new Vector3(10f, 20f, 5f) })
        {
            models.Roots[RagdollProps.FirstCorpseEntityIndex] = ParticleControlPoint.Facing(at, 90f);

            // The prop's own pose is where he died, and the boxes are where the body is.
            models.Hitboxes[RagdollProps.FirstCorpseEntityIndex] = ([], new Vector3(0f, 0f, 900f));
            bursts.StepOver(Bleeding(moments, 105) with { Seeked = true }, World());

            bursts.Bursts.Select(static burst => (burst.Definition.Name, burst.At, burst.Tick)).ShouldBe(
            [
                ("burningplayer_corpse", ParticleControlPoint.Facing(at, 0f), made),
                ("electrocuted_blue", ParticleControlPoint.Facing(at, 0f), made),
            ]);
            bursts.Bursts.Select(static burst => burst.Key).Distinct().Count().ShouldBe(2);
            bursts.Bursts[0].Model.ShouldNotBeNull()().ShouldNotBeNull().PosedAt.ShouldBe(at);
        }
    }

    /// <summary>Which each is made with, by its flags and its team; one in pieces with none, since `CreateTFRagdoll` never makes it.</summary>
    [Test]
    public void MadeWith_ByItsFlagsAndTeam_IsTheEnginesList()
    {
        SceneRagdoll all = Corpse(90, null) with { Ice = true, Burning = true, Electrocuted = true };

        BurstEffects.MadeWith(all).ShouldBe(["xms_icicle_impact_dryice", "burningplayer_corpse", "electrocuted_red"]);
        BurstEffects.MadeWith(all with { Team = Blue, Ice = false, Burning = false }).ShouldBe(["electrocuted_blue"]);
        BurstEffects.MadeWith(all with { Ice = false, Ash = true }).ShouldBe(["burningplayer_corpse", "electrocuted_red", "drg_fiery_death"]);
        BurstEffects.MadeWith(all with { Gib = true, Ash = true }).ShouldBeEmpty();
        BurstEffects.MadeWith(all with { Gib = true, Bombinomicon = true }).ShouldBe(["bombinomicon_burningdebris"], "`CreateTFGibs`' own (B1305)");
        BurstEffects.MadeWith(all with { Gib = true, Bombinomicon = true }, halloween: true).ShouldBe(["bombinomicon_burningdebris_halloween"]);
        BurstEffects.MadeWith(Corpse(90, null) with { Bombinomicon = true }, halloween: true).ShouldBeEmpty("not before it blows up");
        BurstEffects.MadeWith(Corpse(90, null)).ShouldBeEmpty();
    }

    /// <summary>
    /// One that burns to ash is hidden half a second on: its flames go with it at once, and the ash stays where its body lies, though nothing poses it any
    /// more (`c_tf_player.cpp:1435-1465`). One that dissolves stops its flames as it is gone, and they go out by themselves (`c_entitydissolve.cpp:578`), B1303.
    /// </summary>
    [TestCase("m_bBecomeAsh", 1, 33)]
    [TestCase("m_iDamageCustom", SceneRagdoll.PlasmaDamage, 134)]
    public void StepOver_ACorpseThatIsHidden_KeepsItsAshAloneOrStopsItsFlames(string how, int value, int hidden)
    {
        const string Flames = "burningplayer_corpse";
        const string Ash = "drg_fiery_death";
        bool ash = value == 1;
        byte[] demo = LoosePropFixture.DemoOfADeath(60f, 0f, gib: false, [("m_bBurning", 1), (how, value)]);
        ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent()) with { Corpses = LoosePropFixture.JointedBodies() };
        DemoMoments moments = Hosted.On(demo, new DemoPlayback(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level) }, 0.25));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        const int Body = RagdollProps.FirstCorpseEntityIndex;
        const int Dies = LoosePropFixture.Death;

        Through(moments, [.. Enumerable.Range(Dies - 5, hidden + 5).Select(static tick => (double)tick)]).Count.ShouldBe(1);
        models.Roots[Body] = ParticleControlPoint.Facing(new Vector3(1f, 2f, 3f), 0f);
        bursts.StepOver(Bleeding(moments, Dies + hidden - 1) with { Seeked = true }, World());
        bursts.Bursts.Select(static burst => (burst.Definition.Name, burst.StopTick, burst.RemovedWhenUnoffered)).ShouldBe(
            ash ? [(Flames, null, true), (Ash, null, false)] : [(Flames, null, false)]);

        Through(moments, Dies + hidden);
        models.Roots.Clear();
        bursts.StepOver(Bleeding(moments, Dies + hidden) with { Seeked = true }, World());

        Vector3 root = ClientPhysics.Of(moments.Host)!.Corpses.Root(Body)!.Value;
        bursts.Bursts.Select(static burst => (burst.Definition.Name, burst.StopTick, burst.At.At)).ShouldBe(
            [ash ? (Ash, (int?)null, root) : (Flames, Dies + hidden, root)]);
    }

    /// <summary>
    /// A wearer of the Bombinomicon burns where he lies, then his blast is where he lay and his flames are offered no more (`c_tf_player.cpp:1088-1100`,
    /// `:1634-1650`), B1305. Which of its two looks it has is the calendar's.
    /// </summary>
    [Test]
    public void StepOver_AWearerOfTheBombinomicon_BlastsWhereHeLay()
    {
        byte[] demo = LoosePropFixture.DemoOfADeath(60f, 0f, gib: false, [("m_bBurning", 1)]);
        ClientPhysicsLevel level = LoosePropFixture.World(LoosePropFixture.Silent()) with { Corpses = LoosePropFixture.JointedBodies() };
        SyntheticInstall install = new() { Hooked = "bombinomicon_effect_on_death" };
        DemoMoments moments = Hosted.On(demo, new DemoPlayback(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(static _ => false) { Physics = new ClientPhysics(() => level), Install = () => install }, 0.25));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        const int Dies = LoosePropFixture.Death;

        Through(moments, [.. Enumerable.Range(Dies - 5, 80).Select(static tick => (double)tick)]).Count.ShouldBe(1, "the control: he lies there");
        models.Roots[RagdollProps.FirstCorpseEntityIndex] = ParticleControlPoint.Facing(new Vector3(1f, 2f, 3f), 0f);
        bursts.StepOver(Bleeding(moments, Dies + 74) with { Seeked = true }, World());
        bursts.Bursts.ShouldHaveSingleItem().Definition.Name.ShouldBe("burningplayer_corpse");

        Through(moments, [.. Enumerable.Range(Dies + 75, 10).Select(static tick => (double)tick)]).Count.ShouldBe(2);
        models.Roots.Clear();
        bursts.StepOver(Bleeding(moments, Dies + 84) with { Seeked = true }, World());

        ParticleBurst blast = bursts.Bursts.ShouldHaveSingleItem();
        blast.Definition.Name.ShouldStartWith("bombinomicon_burningdebris");
        blast.At.At.ShouldBe(ClientPhysics.Of(moments.Host)!.Corpses.Blasts.ShouldHaveSingleItem().Value);
    }

    /// <remarks>**An ordinary corpse spurts nothing** (`c_tf_player.cpp:1239`), its body answering a head as the bleeding one's does.</remarks>
    [Test]
    public void StepOver_AnOrdinaryCorpse_DoesNotBleed()
    {
        DemoMoments moments = Corpses(0);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        Through(moments, 104).Count.ShouldBe(1, "the control: the corpse is made");
        models.Named[(RagdollProps.FirstCorpseEntityIndex, "head")] = ParticleControlPoint.Facing(Vector3.Zero, 0f);
        bursts.StepOver(Bleeding(moments, 104), World());

        bursts.Bursts.ShouldBeEmpty();
    }

    /// <remarks>
    /// **Not in Mann vs. Machine on an invading robot** (`TF_TEAM_PVE_INVADERS`, `c_tf_player.cpp:1248-1252`): only that
    /// combination, and only with the player found, since the engine asks `pPlayer`. A defender in MvM still bleeds, as does
    /// a Blu player outside it.
    /// </remarks>
    [TestCase(true, Blue, 3, false, TestName = "Bleeds_AnInvadingRobotDecapitatedInMvm_IsFalse")]
    [TestCase(true, Red, 3, true, TestName = "Bleeds_ADefenderDecapitatedInMvm_IsTrue")]
    [TestCase(false, Blue, 3, true, TestName = "Bleeds_ABluPlayerDecapitatedOutsideMvm_IsTrue")]
    [TestCase(true, Blue, null, true, TestName = "Bleeds_AnInvaderWhosePlayerIsNotFound_IsTrue")]
    public void Bleeds_ADecapitation_IsTrueUnlessItIsAnInvaderInMvm(bool mannVsMachine, int team, int? player, bool expected) =>
        BurstEffects.Bleeds(mannVsMachine, Corpse(90, Decapitation) with { Team = team, PlayerIndex = player }).ShouldBe(expected);

    /// <remarks>**A gibbed corpse has no body to spurt from**: made as pieces, not as a ragdoll. The control: the same corpse whole.</remarks>
    [Test]
    public void Bleeds_AGibbedDecapitation_IsFalse() =>
        (BurstEffects.Bleeds(false, Corpse(90, Decapitation) with { Gib = true }), BurstEffects.Bleeds(false, Corpse(90, Decapitation)))
            .ShouldBe((false, true));

    /// <summary>
    /// **The blood is decided from the client's corpses** (D283 group F, round 7): two decapitated corpses, the second made
    /// at 105 and deleted at 106, both ticks read by one frame, which never makes it (`OnDataChanged` once a frame,
    /// `cdll_client_int.cpp:2020-2041`) and lists a placeholder in its place. Both places answer a `head`: the first
    /// spurts, the second does not. The control: with no client, nothing spurts.
    /// </summary>
    [Test]
    public void StepOver_ADecapitationTheHostNeverMade_DoesNotSpurt()
    {
        DemoMoments moments = Corpses(
            Decapitation, (104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, EntityUpdateType.Delete));
        Through(moments, 104, 106).Count.ShouldBe(2, "the control: the second has its place in the list");

        string Spurting(IMomentSource? source)
        {
            (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
            models.Named[(RagdollProps.FirstCorpseEntityIndex, "head")] = ParticleControlPoint.Facing(Vector3.Zero, 0f);
            models.Named[(RagdollProps.FirstCorpseEntityIndex + 1, "head")] = ParticleControlPoint.Facing(Vector3.One, 0f);
            bursts.StepOver(Bleeding(source, 106), World());
            return string.Join(',', bursts.Bursts.Select(static burst => burst.Key - DecapitationKeys));
        }

        (Spurting(null), Spurting(moments)).ShouldBe((string.Empty, "0"));
    }

    /// <summary>A demo of one corpse at 100, and what the ragdoll slot does later, not yet run.</summary>
    private static DemoMoments Corpses(int damageCustom, params (int Tick, EntityUpdateType Update)[] later) => Corpses(damageCustom, [], later);

    /// <summary>The same, with more of the corpse's flags set.</summary>
    private static DemoMoments Corpses(int? damageCustom, string[] flags, params (int Tick, EntityUpdateType Update)[] later)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(3, string.Empty, damageCustom: damageCustom, corpseLater: later, corpseFlags: flags);

        return Hosted.On(demo, new DemoPlayback(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25));
    }

    /// <summary>Runs the frames given, in order, and answers the corpses the client has made by the last.</summary>
    private static IReadOnlyList<SceneRagdoll> Through(DemoMoments moments, params double[] ticks)
    {
        foreach (double tick in ticks)
        {
            moments.Run(tick, playing: true);
            moments.Playback.Render(ViewGates.Drawn);
        }

        return moments.Corpses;
    }

    private static BurstFrame Bleeding(IMomentSource? source, int tick) =>
        new(null, null, tick, FarAway, [], source, tick, true, false, null, true, false, null);

    private const long DecapitationKeys = 10L << 32;

    /// <summary><c>TF_DMG_CUSTOM_DECAPITATION</c>.</summary>
    private const int Decapitation = 20;

    private static SceneRagdoll Corpse(int entity, int? damageCustom) =>
        new(entity, 1, 5, Red, 0f, 0f, 0f, Gib: false, Burning: false, FeignDeath: false, WasDisguised: false, FirstTick: 100,
            LastTick: 300, DamageCustom: damageCustom);

    [Test]
    public void StepOver_AFlashOnASentryNotPosedHere_IsNotStarted()
    {
        DemoMoments whole = Timeline(SentryFlash(100, 1));
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All[0].Tick), World());

        bursts.Bursts.ShouldBeEmpty("which stands in for the callback's IsDormant refusal");
    }

    private static SyntheticEffects.Effect Particle(int tick, int flags, int attach, params (string, PropertyValue)[] more) => Effect(
        tick,
        "CTEEffectDispatch",
        [
            Number("m_iEffectName", 1), Number("m_nHitBox", 1), Number("m_fFlags", flags), Number("m_nDamageType", attach),
            Number("entindex", Sentry), Number("m_nAttachmentIndex", 3),
            Real("m_vOrigin[0]", 5f), Real("m_vOrigin[1]", 6f), Real("m_vOrigin[2]", 7f),
            Real("m_vStart[0]", 1f), Real("m_vStart[1]", 2f), Real("m_vStart[2]", 3f),
            Triple("m_vAngles", 0f, 90f, 0f),
            .. more,
        ]);

    [Test]
    public void StepOver_AParticleDispatchedAtAPoint_IsAtItsOriginFacingItsAnglesWithItsStartAsPointOne()
    {
        DemoMoments whole = Timeline(Particle(100, flags: 0, attach: 0));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All.ShouldHaveSingleItem().Tick;
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, fired), World());

        ParticleBurst burst = bursts.Bursts.ShouldHaveSingleItem();

        burst.Key.ShouldBe(ParticleDispatchKeys);
        burst.Definition.Name.ShouldBe("rocketjump_smoke", "GetParticleSystemNameFromIndex( m_nHitBox )");
        burst.At.At.ShouldBe(new Vector3(5f, 6f, 7f));
        Vector3.Distance(burst.At.Forward, Vector3.UnitY).ShouldBeLessThan(1e-5f);
        burst.End.ShouldBe(ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f)));
        burst.Tick.ShouldBe(fired);
    }

    [Test]
    public void StepOver_AParticleDispatchThatSendsControlPointOne_UsesItOverTheStart()
    {
        DemoMoments whole = Timeline(Particle(
            100, flags: 0, attach: 0, Number("m_bControlPoint1", 1), Real("m_ControlPoint1.m_vecOffset[0]", 40f),
            Real("m_ControlPoint1.m_vecOffset[1]", 50f), Real("m_ControlPoint1.m_vecOffset[2]", 60f)));
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All[0].Tick), World());

        bursts.Bursts.ShouldHaveSingleItem().End.ShouldBe(ParticleControlPoint.Unoriented(new Vector3(40f, 50f, 60f)));
    }

    [Test]
    public void StepOver_AParticleFollowingAnAttachment_IsOnItEveryFrameWithNoPointOne()
    {
        DemoMoments whole = Timeline(Particle(100, flags: 1, attach: 4));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All[0].Tick;
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint first = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 0f));
        ParticleControlPoint moved = ParticleControlPoint.Unoriented(new Vector3(90f, 0f, 0f));

        bursts.StepOver(Frame(whole, fired), World());
        bursts.Bursts.ShouldHaveSingleItem().Undrawn.ShouldBeTrue(
            "an entity not posed here offers its effect undrawn: unoffered, it would be retired and replayed from its dispatch tick");

        models.Numbered[(Sentry, 3)] = first;
        bursts.StepOver(Frame(whole, fired), World());
        ParticleBurst offered = bursts.Bursts.ShouldHaveSingleItem();

        // An entity's effect carries its owner's dormancy, asked per tick (owner awake here); the rest is the dispatch's.
        offered.DormantAt.ShouldNotBeNull()(fired).ShouldBeFalse();
        offered.Model.ShouldNotBeNull("its particles on a model are on the entity's (`SetControlPointEntity`)");
        Comparable(offered).ShouldBe(new ParticleBurst(ParticleDispatchKeys, Systems["rocketjump_smoke"], first, fired));

        models.Numbered[(Sentry, 3)] = moved;
        bursts.StepOver(Frame(whole, fired + 1), World());
        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(moved, "PATTACH_POINT_FOLLOW");
    }

    [Test]
    public void StepOver_AParticleCreatedAtAnAttachment_StaysWhereItWasCreated()
    {
        DemoMoments whole = Timeline(Particle(100, flags: 1, attach: 3));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All[0].Tick;
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint first = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 0f));

        models.Numbered[(Sentry, 3)] = first;
        bursts.StepOver(Frame(whole, fired), World());
        models.Numbered[(Sentry, 3)] = ParticleControlPoint.Unoriented(new Vector3(90f, 0f, 0f));
        bursts.StepOver(Frame(whole, fired + 1), World());

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(first, "PATTACH_POINT, not the following kind");

        // A new map forgets where it was fixed.
        bursts.ClearMap();
        bursts.StepOver(Frame(whole, fired + 2), World());

        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(new Vector3(90f, 0f, 0f));
    }

    /// <remarks>
    /// B963: what an animation event creates is `ParticleProp()->Create`, the call a dispatch makes, so it is placed the same
    /// way: where `UpdateControlPoint` puts each attach type (`particle_property.cpp:594-658`), and fixed or followed.
    /// </remarks>
    [TestCase(0, false, TestName = "StepOver_AnEventsParticleAtTheOrigin_StaysWhereItBegan")]
    [TestCase(1, true, TestName = "StepOver_AnEventsParticleOnTheOrigin_FollowsIt")]
    [TestCase(5, true, TestName = "StepOver_AnEventsParticleNamedForTheRootBone_FollowsTheOriginAsTheEnginesListHasIt")]
    [TestCase(6, true, TestName = "StepOver_AParticleOnTheRootBone_FollowsIt")]
    public void StepOver_AnEventsParticle_IsPlacedByItsAttachType(int attach, bool follows)
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(Sentry, "rocketjump_smoke", attach, 0, 100, at: ((70f, 0f, 0f), default));
        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds };
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint first = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 0f));
        ParticleControlPoint moved = ParticleControlPoint.Unoriented(new Vector3(90f, 0f, 0f));
        Dictionary<int, ParticleControlPoint> places = attach == 6 ? models.Roots : models.Origins;

        places[Sentry] = first;
        bursts.StepOver(frame, World());
        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(first.At);

        places[Sentry] = moved;
        bursts.StepOver(frame with { Tick = 101, ShownTick = 101 }, World());
        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(follows ? moved.At : first.At);

        // Landed on for the first time after he moved, it is where it was made all the same (D270).
        (BurstEffects landed, FakePosedEntities later, _) = Presenter();
        (attach == 6 ? later.Roots : later.Origins)[Sentry] = moved;
        landed.StepOver(frame with { Tick = 101, ShownTick = 101 }, World());
        landed.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(follows ? moved.At : first.At);

        // Stopped, it is offered with its stop, and past the window not at all.
        feeds.Dispatches.StopParticles(Sentry, "rocketjump_smoke", null, 110);
        bursts.StepOver(frame with { Tick = 111, ShownTick = 111 }, World());
        bursts.Bursts.ShouldHaveSingleItem().StopTick.ShouldBe(110);
    }

    /// <summary>
    /// B1265: what follows a player's origin steps, on a landing, along the axes his entity had on each tick, not the yaw he was drawn at.
    /// </summary>
    [Test]
    public void StepOver_AConditionsEffectAtALanding_HasTheAxesHisEntityHadThen()
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(Scout, "rocketjump_smoke", 1, -1, 100, whoeverWatches: true);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds };
        models.Origins[Scout] = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 0f));

        bursts.StepOver(frame, World());
        bursts.Drawn.Keep(111, [new ScenePlayer(Scout, 40f, 0f, 0f, 2, 125, 1, Yaw: 90f) { AbsAngles = (0f, 20f, 0f) }], []);
        bursts.StepOver(frame with { Tick = 113, ShownTick = 113, Seeked = true }, World());

        bursts.Bursts.ShouldHaveSingleItem().History.ShouldNotBeNull()(111).At
            .ShouldBe(ParticleControlPoint.Facing(new Vector3(40f, 0f, 0f), 20f));
    }

    /// <remarks>
    /// B987: what a condition puts on a player is made however the view is, so it is drawn in his own eyes, where what his animation makes is
    /// not; unless its definition is not to be drawn from its own point 0 (particles_new.cpp:541-571).
    /// </remarks>
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(false, false, false)]
    public void StepOver_AConditionsEffectInHisEyes_IsDrawnUnlessItsDefinitionSaysNot(bool condition, bool skipsItsCamera, bool drawn)
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(Scout, "rocketjump_smoke", 1, -1, 100, whoeverWatches: condition);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Origins[Scout] = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 0f));
        ParticleSystem smoke = Systems["rocketjump_smoke"];
        Dictionary<string, DmxValue> parameters = new(smoke.Parameters, StringComparer.Ordinal)
        {
            ["control point to disable rendering if it is the camera"] = new(DmxAttributeType.Whole, skipsItsCamera ? 0d : -1d),
        };
        BurstWorld world = World() with
        {
            Systems = new Dictionary<string, ParticleSystem>(StringComparer.OrdinalIgnoreCase) { ["rocketjump_smoke"] = smoke with { Parameters = parameters } },
        };

        bursts.StepOver(Frame(Timeline(), 100, firstPerson: true, followed: Scout) with { Effects = feeds }, world);

        bursts.Bursts.ShouldHaveSingleItem().Undrawn.ShouldBe(!drawn);
    }

    /// <summary>`Create`'s offset for one on an attachment is along the attachment's own forward (`particle_property.cpp:620-623`), as Merasmus's book is 16 off his hand (B1343).</summary>
    [Test]
    public void StepOver_AnEffectAheadOfAnAttachment_IsAlongItsForward()
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(Sentry, "rocketjump_smoke", 4, 2, 100, whoeverWatches: true, ahead: 16f);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Numbered[(Sentry, 2)] = new ParticleControlPoint(new Vector3(1f, 2f, 30f), Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ);

        bursts.StepOver(Frame(Timeline(), 100) with { Effects = feeds }, World());

        bursts.Bursts.ShouldHaveSingleItem().At.At.ShouldBe(new Vector3(1f, 18f, 30f));
    }

    /// <summary>
    /// What is made on a player's head as he dies, `crit_text`, follows the bones he has yet though nothing draws him (B1374). What his own animation made
    /// does not: no one saw it begin.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void StepOver_AnEffectOnAPlayerJustKilled_FollowsHisHead(bool whoeverWatches)
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(Scout, "rocketjump_smoke", 4, 8, 100, whoeverWatches: whoeverWatches);
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(
            Frame(Timeline(), 100) with
            {
                Effects = feeds,
                UndrawnPoint = static (entity, number) => ParticleControlPoint.Unoriented(new Vector3(entity, number, 75f)),
            },
            World());

        bursts.Bursts.Where(static burst => !burst.Undrawn).Select(static burst => burst.At.At)
            .ShouldBe(whoeverWatches ? [new Vector3(Scout, 8f, 75f)] : []);
    }

    /// <summary>B1308: a dispenser's beam ends 50 above whom it heals, `AddControlPoint( …, 1, pTarget, …, Vector( 0, 0, 50 ) )`, wherever it is drawn.</summary>
    [Test]
    public void StepOver_ABeamToWhomItHeals_EndsAtHisChest()
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(Sentry, "rocketjump_smoke", 4, 2, 100, whoeverWatches: true, points: [(1, Scout)], pointsRaised: 50f);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Numbered[(Sentry, 2)] = ParticleControlPoint.Unoriented(new Vector3(0f, 0f, 30f));
        models.Origins[Scout] = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 5f));

        bursts.StepOver(Frame(Timeline(), 100) with { Effects = feeds }, World());

        ParticleBurst beam = bursts.Bursts.ShouldHaveSingleItem();
        beam.At.At.ShouldBe(new Vector3(0f, 0f, 30f));
        beam.Points.ShouldBe([(1, ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 55f)))]);
    }

    /// <remarks>
    /// B986: a map's particle system has no model and is never posed, so it is where the client's entity is, turned by its angles, and so
    /// is each control point entity. Any other entity not posed still draws nothing.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void StepOver_AMapsParticleSystem_StandsWhereItsEntityDoes(bool system)
    {
        const int Smoke = 300;
        const int Point = 301;
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        ClientEntity smoke = entities.Create(Smoke);
        ClientEntity point = entities.Create(Point);

        smoke.ParticleSystem = system ? new ClientParticleSystem() : null;
        (smoke.Origin[0], smoke.Origin[1], smoke.Angles[1]) = (512f, -384f, 90f);
        point.Origin[2] = 7f;
        feeds.Dispatches.Create(Smoke, "rocketjump_smoke", 1, -1, 100, skip: 2f, points: [(2, Point), (3, 302)]);
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Timeline(), 100) with { Effects = feeds, Entities = entities }, World());

        ParticleBurst burst = bursts.Bursts.ShouldHaveSingleItem();
        burst.Undrawn.ShouldBe(!system);
        (burst.Standing, burst.Skip).ShouldBe((true, 2f));
        burst.At.At.ShouldBe(system ? new Vector3(512f, -384f, 0f) : Vector3.Zero);
        burst.Points.ShouldNotBeNull().Select(static one => (one.Point, one.At.At)).ShouldBe([(2, new Vector3(0f, 0f, 7f))]);

        if (system)
        {
            Vector3.Distance(burst.At.Forward, Vector3.UnitY).ShouldBeLessThan(1e-6f);
        }
    }

    /// <remarks>
    /// B1025: a trail hangs on its attachment or its projectile's origin, posed or not; the projectile gone, it stays where it was last
    /// drawn (`CNewParticleEffect` keeps its points), and one made since in its place does not take it.
    /// </remarks>
    [TestCase(1)]
    [TestCase(4)]
    public void StepOver_AProjectilesTrail_FollowsItAndStaysWhereItEnded(int attach)
    {
        const int Rocket = 300;
        const int Tail = 2;
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        ClientEntity rocket = Projectile(entities, Rocket, born: 1.5f);
        ParticleControlPoint ended = ParticleControlPoint.Unoriented(new Vector3(200f, 0f, 0f));

        feeds.Dispatches.Create(Rocket, "rocketjump_smoke", attach, attach == 4 ? Tail : -1, 100, projectile: rocket.Created);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds, Entities = entities };
        rocket.Origin[0] = 50f;
        models.Numbered[(Rocket, Tail)] = ParticleControlPoint.Unoriented(new Vector3(40f, 0f, 0f));

        bursts.StepOver(frame, World());
        bursts.Bursts.ShouldHaveSingleItem().At.At.X.ShouldBe(attach == 4 ? 40f : 50f, "not posed, its origin is the client's");

        // Long enough for a particle, ten a second, which it lives on for once stopped (B1036).
        bursts.StepOver(frame with { Tick = 110, ShownTick = 110 }, World());
        bursts.Drawn.Keep(114, [], []);
        bursts.Drawn.KeepShot(114, Rocket, new DrawnShot(rocket.Created!.Value, ended, ended));
        bursts.Drawn.Keep(115, [], []);
        feeds.Dispatches.StopEmission(Rocket, 115);
        entities.Remove(Rocket);
        bursts.StepOver(frame with { Tick = 116, ShownTick = 116 }, World());
        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(ended);

        Projectile(entities, Rocket, born: 1.8f).Origin[0] = 900f;
        models.Numbered[(Rocket, Tail)] = ParticleControlPoint.Unoriented(new Vector3(900f, 0f, 0f));
        bursts.StepOver(frame with { Tick = 117, ShownTick = 117 }, World());
        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(ended, "the next projectile there is not it");
    }

    /// <remarks>
    /// B1026, B1043: what a building's or a sapper's own effect follows is kept as a projectile's place is. A seek replays it where the
    /// attachment was on a tick that posed it, and where it is now on one that did not, not at the building's feet; the building gone, its smoke
    /// is where the attachment was last.
    /// </remarks>
    [Test]
    public void StepOver_AnEffectABuildingsAttachmentHolds_IsThereWhenTheBuildingIsGone()
    {
        const int Building = 300, Vent = 2;
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        ClientEntity sentry = Projectile(entities, Building, born: 1.5f);
        sentry.Projectile = ProjectileKind.None;
        sentry.EffectPoints = [Vent];
        feeds.Dispatches.Create(Building, "rocketjump_smoke", 4, Vent, 100, projectile: sentry.Created);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds, Entities = entities };
        models.Numbered[(Building, Vent)] = ParticleControlPoint.Unoriented(new Vector3(40f, 0f, 60f));

        bursts.StepOver(frame, World());
        bursts.StepOver(frame with { Tick = 110, ShownTick = 110 }, World());
        bursts.Drawn.Keep(111, [], []);
        bursts.KeepShotsOf(entities, 111, posed: false);
        bursts.Drawn.Keep(112, [], []);
        bursts.KeepShotsOf(entities, 112, posed: true);
        models.Numbered[(Building, Vent)] = ParticleControlPoint.Unoriented(new Vector3(44f, 0f, 60f));
        bursts.StepOver(frame with { Tick = 113, ShownTick = 113, Seeked = true }, World());

        Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> path = bursts.Bursts.ShouldHaveSingleItem().History.ShouldNotBeNull();
        path(112).At.At.ShouldBe(new Vector3(40f, 0f, 60f));
        path(111).At.At.ShouldBe(new Vector3(44f, 0f, 60f), "not posed then: where it is now");

        feeds.Dispatches.StopEmission(Building, 114);
        entities.Remove(Building);
        models.Numbered.Clear();
        bursts.StepOver(frame with { Tick = 115, ShownTick = 115 }, World());

        ParticleBurst left = bursts.Bursts.ShouldHaveSingleItem();
        (left.At.At, left.Undrawn).ShouldBe((new Vector3(40f, 0f, 60f), false));
    }

    /// <remarks>
    /// B1026, B1043: a building out of the PVS stops emitting (`CParticleProperty::OwnerSetDormantTo`, `CNewParticleEffect::SetDormant`,
    /// `particles_new.cpp:197-200`), and what it had emitted is drawn on: `CNewParticleEffect::ShouldDraw` (`particles_new.h:201`) does not ask its owner.
    /// Nothing poses the building then, and its attachment is where it last was, for as long as it is away.
    /// </remarks>
    [Test]
    public void StepOver_AnEffectOfABuildingOutOfThePvs_StopsEmittingAndIsStillDrawn()
    {
        const int Building = 300, Vent = 2;
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        ClientEntity sentry = Projectile(entities, Building, born: 1.5f);
        sentry.Projectile = ProjectileKind.None;
        sentry.EffectPoints = [Vent];
        feeds.Dispatches.Create(Building, "rocketjump_smoke", 4, Vent, 100, projectile: sentry.Created);
        EntityDormancy dormancy = new();
        (BurstEffects bursts, FakePosedEntities models, ParticleEffects particles) = Presenter();
        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds, Entities = entities, Dormancy = dormancy };
        models.Numbered[(Building, Vent)] = ParticleControlPoint.Unoriented(new Vector3(40f, 0f, 60f));
        bursts.StepOver(frame, World());
        bursts.KeepShotsOf(entities, 100, posed: true);

        dormancy.Observe(Building, EntityUpdateType.Leave, 101);
        ClientEntityList.NotifyShouldTransmit(sentry, transmit: false);
        models.Numbered.Clear();
        bursts.StepOver(frame with { Tick = 102, ShownTick = 102 }, World());
        bursts.KeepShotsOf(entities, 102, posed: true);
        bursts.StepOver(frame with { Tick = 100 + FramePresenter.ShotTicks, ShownTick = 100 + FramePresenter.ShotTicks }, World());
        bursts.KeepShotsOf(entities, 100 + FramePresenter.ShotTicks, posed: true);
        bursts.StepOver(frame with { Tick = 103 + FramePresenter.ShotTicks, ShownTick = 103 + FramePresenter.ShotTicks }, World());

        ParticleBurst burst = bursts.Bursts.ShouldHaveSingleItem();
        Func<int, bool> dormant = burst.DormantAt.ShouldNotBeNull();
        (burst.Unplaced, burst.Undrawn, dormant(100), dormant(103)).ShouldBe((true, false, false, true));
        particles.BurstEffect(burst.Key).ShouldNotBeNull().ControlPoint(0).At.ShouldBe(new Vector3(40f, 0f, 60f), "the effect's own last point");
    }

    /// <summary>
    /// D270: a landing three ticks after a building left the PVS, or was removed, has its smoke where playing there has it, each puff where the
    /// vent was as it was born, and the effect's point where the vent last was.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void StepOver_ALandingJustAfterABuildingLeft_HasItsSmokeWherePlayingHasIt(bool removed)
    {
        (Vector3 Point, Vector3[] Puffs) played = Smoke(removed, landing: false);

        played.Puffs.Length.ShouldBeGreaterThan(2, "the control");
        played.Point.ShouldBe(new Vector3(130f, 0f, 60f), "the last tick that posed it");
        (Vector3 Point, Vector3[] Puffs) landed = Smoke(removed, landing: true);
        landed.Point.ShouldBe(played.Point);
        landed.Puffs.ShouldBe(played.Puffs);
    }

    /// <summary>Smoke from tick 100 at a vent as far along x as the tick, of a building that leaves at 131, as tick 133 has it.</summary>
    private static (Vector3 Point, Vector3[] Puffs) Smoke(bool removed, bool landing)
    {
        const int Building = 300, Vent = 2, Left = 131, Shown = 133;
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        ClientEntity sentry = Projectile(entities, Building, born: 1.5f);
        sentry.Projectile = ProjectileKind.None;
        sentry.EffectPoints = [Vent];
        feeds.Dispatches.Create(Building, "rocketjump_smoke", 4, Vent, 100, projectile: sentry.Created);
        EntityDormancy dormancy = new();
        (BurstEffects bursts, FakePosedEntities models, ParticleEffects particles) = Presenter();
        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds, Entities = entities, Dormancy = dormancy };

        // From the tick before it is made: the first step of a demo forgets every other demo's ticks, as opening one does.
        for (int tick = 99; tick <= Shown; tick++)
        {
            models.Numbered[(Building, Vent)] = ParticleControlPoint.Unoriented(new Vector3(tick, 0f, 60f));
            if (tick == Left)
            {
                dormancy.Observe(Building, EntityUpdateType.Leave, tick);
                feeds.Dispatches.StopEmission(Building, tick);
                if (removed)
                {
                    entities.Remove(Building);
                }
            }

            if (tick >= Left)
            {
                models.Numbered.Clear();
            }

            if (!landing || tick is 99 or Shown)
            {
                bursts.StepOver(frame with { Tick = tick, ShownTick = tick, Seeked = landing && tick == Shown }, World());
            }

            bursts.Drawn.Keep(tick, [], []);
            bursts.KeepShotsOf(entities, tick, posed: true);
        }

        ParticleEffect effect = particles.BurstEffect(bursts.Bursts.ShouldHaveSingleItem().Key).ShouldNotBeNull();
        return (effect.ControlPoint(0).At, [.. Enumerable.Range(0, effect.Particles.Count).Select(effect.Particles.PositionOf)]);
    }

    /// <summary>
    /// B1032: the trail of a projectile the client flies itself, which is no entity of its list, is where that is now, kept by each tick for a
    /// seek, and stays where it was last once it is gone.
    /// </summary>
    [Test]
    public void StepOver_TheTrailOfAClientsOwnProjectile_FollowsItAndIsKept()
    {
        EffectFeeds feeds = new();
        ClientShells shells = new(static () => null);
        ClientEntityList entities = new(_ => true) { ClientTempModels = shells };
        (float CurTime, float X, float Y, float Z) born = (1.5f, 0f, 0f, 0f);
        ThrownShell syringe = new()
        {
            Index = 0,
            Owner = null,
            Model = "models/syringe.mdl",
            Tick = 100,
            Die = 9f,
            Origin = new Vector3(50f, 0f, 0f),
            Angles = new Vector3(0f, 90f, 0f),
            Flight = new ProjectileFlight { Born = born, Shooter = 1 },
        };
        shells.Keep(syringe);
        feeds.Dispatches.CreateOnTempEntity(syringe.Entity, "rocketjump_smoke", 100, born);
        (BurstEffects bursts, _, _) = Presenter();
        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds, Entities = entities };

        bursts.StepOver(frame, World());

        ParticleBurst trail = bursts.Bursts.ShouldHaveSingleItem();
        trail.At.At.ShouldBe(new Vector3(50f, 0f, 0f));
        Vector3.Distance(trail.At.Forward, Vector3.UnitY).ShouldBeLessThan(1e-6f, "facing the way it goes");

        bursts.Drawn.Keep(101, [], []);
        bursts.KeepShotsOf(entities, 101, posed: false);
        syringe.Origin = new Vector3(65f, 0f, 0f);
        bursts.Drawn.Keep(102, [], []);
        bursts.KeepShotsOf(entities, 102, posed: false);
        ClientEntityList freed = new(_ => true) { ClientTempModels = new ClientShells(static () => null) };
        bursts.StepOver(frame with { Tick = 103, ShownTick = 103, Seeked = true, Entities = freed }, World());

        ParticleBurst left = bursts.Bursts.ShouldHaveSingleItem();
        (left.At.At, left.Undrawn).ShouldBe((new Vector3(65f, 0f, 0f), false));
        left.History.ShouldNotBeNull()(101).At.At.ShouldBe(new Vector3(50f, 0f, 0f));
    }

    /// <summary>
    /// B1032: of the two trails of a syringe of the recorder's, his eyes draw the one that leaves them, and every other view, another player's eyes
    /// among them, the one from his muzzle.
    /// </summary>
    [TestCase(true, Scout, 50f)]
    [TestCase(true, Soldier, 70f)]
    [TestCase(false, Scout, 70f)]
    public void StepOver_TheTrailsOfTheRecordersOwnSyringe_AreEachForTheirOwnView(bool firstPerson, int followed, float x)
    {
        EffectFeeds feeds = new();
        ClientShells shells = new(static () => null);
        ClientEntityList entities = new(_ => true) { ClientTempModels = shells };

        foreach ((int index, float at, SeenFrom seen) in new[] { (0, 50f, SeenFrom.HisEyes), (1, 70f, SeenFrom.OutsideHim) })
        {
            (float CurTime, float X, float Y, float Z) born = (1.5f, at, 0f, 0f);
            ThrownShell syringe = new()
            {
                Index = index,
                Owner = Scout,
                Seen = seen,
                Model = "models/syringe.mdl",
                Tick = 100,
                Die = 9f,
                Origin = new Vector3(at, 0f, 0f),
                Flight = new ProjectileFlight { Born = born, Shooter = Scout },
            };
            shells.Keep(syringe);
            feeds.Dispatches.CreateOnTempEntity(syringe.Entity, "rocketjump_smoke", 100, born, player: Scout, fromHisEyes: seen == SeenFrom.HisEyes);
        }

        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Timeline(), 100, firstPerson: firstPerson, followed: followed) with { Effects = feeds, Entities = entities }, World());

        bursts.Bursts.Where(static burst => !burst.Undrawn).ShouldHaveSingleItem().At.At.X.ShouldBe(x);
    }

    /// <summary>B1025, D270: a seek replays a trail through each place its projectile was drawn, an arc's as a line's.</summary>
    [Test]
    public void StepOver_AProjectilesTrail_ReplaysThroughWhereItWasDrawn()
    {
        const int Pipe = 300;
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        ClientEntity pipe = Projectile(entities, Pipe, born: 1.5f);
        (BurstEffects bursts, _, _) = Presenter();

        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds, Entities = entities };

        feeds.Dispatches.Create(Pipe, "rocketjump_smoke", 1, -1, 100, projectile: pipe.Created);

        // The demo's first frame, before which nothing is kept.
        bursts.StepOver(frame, World());
        bursts.Drawn.Keep(101, [], []);
        bursts.Drawn.KeepShot(101, Pipe, new DrawnShot(pipe.Created!.Value, ParticleControlPoint.Unoriented(new Vector3(10f, 0f, 30f)), null));
        bursts.Drawn.Keep(102, [], []);
        bursts.Drawn.KeepShot(102, Pipe, new DrawnShot((9f, 0f, 0f, 0f), ParticleControlPoint.Unoriented(new Vector3(99f, 0f, 0f)), null));
        pipe.Origin[0] = 30f;

        bursts.StepOver(frame with { Tick = 103, ShownTick = 103, Seeked = true }, World());

        Func<int, (ParticleControlPoint At, ParticleControlPoint? End)> path = bursts.Bursts.ShouldHaveSingleItem().History.ShouldNotBeNull();
        path(101).At.At.ShouldBe(new Vector3(10f, 0f, 30f));
        path(102).At.At.ShouldBe(new Vector3(30f, 0f, 0f), "another projectile's place: where it is now");

        bursts.StepOver(frame with { Tick = 104, ShownTick = 104.5 }, World());
        bursts.Bursts.ShouldHaveSingleItem().History.ShouldBeNull("running and played on, nothing reads it");
        bursts.StepOver(frame with { Tick = 104, ShownTick = 104 }, World());
        bursts.Bursts.ShouldHaveSingleItem().History.ShouldNotBeNull("a pause back inside the tick, which rebuilds it");
    }

    /// <summary>
    /// B1025, D270: a rocket gone before the seek's window left its line four seconds long; its place on the undrawn ticks before the window
    /// is its origin's, its `trail` not posed, and the line stays where the last of them had it.
    /// </summary>
    [Test]
    public void StepOver_ARocketGoneBeforeTheWindow_LeavesItsTrailWhereItWasLast()
    {
        const int Rocket = 300;
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        (float CurTime, float X, float Y, float Z) born = (1.5f, 0f, 0f, 0f);
        ParticleControlPoint last = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 0f));
        (BurstEffects bursts, _, _) = Presenter();
        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds, Entities = entities };

        feeds.Dispatches.Create(Rocket, "rocketjump_smoke", 4, 2, 100, projectile: born);
        bursts.StepOver(frame, World());
        bursts.Drawn.Keep(110, [], []);
        bursts.Drawn.KeepShot(110, Rocket, new DrawnShot(born, last, Tail: null));
        feeds.Dispatches.StopEmission(Rocket, 111);
        int landing = 110 + FramePresenter.PreRollTicks + 40;

        bursts.StepOver(frame with { Tick = landing, ShownTick = landing, Seeked = true }, World());

        ParticleBurst line = bursts.Bursts.ShouldHaveSingleItem();
        (line.At, line.Undrawn).ShouldBe((last, false));
        line.History.ShouldNotBeNull()(110).At.ShouldBe(last);
    }

    /// <summary>B1025: `CUSTOM_COLOR_CP1` and `CUSTOM_COLOR_CP2` are control points 9 and 10 (`effect_dispatch_data.h:37-38`).</summary>
    [Test]
    public void StepOver_AnEffectWithItsOwnColors_CarriesThemInPointsNineAndTen()
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(Sentry, "rocketjump_smoke", 1, -1, 100, colours: ((0.1f, 0.2f, 0.3f), (0.4f, 0.5f, 0.6f)));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Origins[Sentry] = ParticleControlPoint.Unoriented(Vector3.Zero);

        bursts.StepOver(Frame(Timeline(), 100) with { Effects = feeds }, World());

        bursts.Bursts.ShouldHaveSingleItem().Points.ShouldNotBeNull().Select(static one => (one.Point, one.At.At))
            .ShouldBe([(9, new Vector3(0.1f, 0.2f, 0.3f)), (10, new Vector3(0.4f, 0.5f, 0.6f))]);
    }

    /// <summary>
    /// B1056: a kill streak's glow has the color its player's think left (`tf_player_shared.cpp:6535-6546`), one stopped the color it was made
    /// with, and neither is drawn from his own eyes (`c_tf_player.cpp:10575`).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void StepOver_AKillStreaksGlow_HasItsPlayersColorWhileHeHoldsIt(bool stopped)
    {
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        entities.Create(Scout).KillStreakEyes = new KillStreakEyes();
        int glow = feeds.Dispatches.Create(Scout, "rocketjump_smoke", 4, 2, 100, colours: ((0.1f, 0.2f, 0.3f), default), eyeGlow: true);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Numbered[(Scout, 2)] = ParticleControlPoint.Unoriented(new Vector3(0f, 0f, 70f));

        if (stopped)
        {
            feeds.Dispatches.StopCreated(Scout, glow, 100);
        }

        BurstFrame frame = Frame(Timeline(), 100) with { Effects = feeds, Entities = entities };
        bursts.StepOver(frame, World());

        ParticleBurst burst = bursts.Bursts.ShouldHaveSingleItem();
        burst.Undrawn.ShouldBeFalse();
        burst.Points.ShouldNotBeNull()[0].ShouldBe((9, ParticleControlPoint.Unoriented(stopped ? new Vector3(0.1f, 0.2f, 0.3f) : Vector3.Zero)));

        // Stopped before it emitted, it is gone by a second frame.
        if (!stopped)
        {
            bursts.StepOver(frame with { FirstPerson = true, Followed = Scout }, World());
            bursts.Bursts.ShouldHaveSingleItem().Undrawn.ShouldBeTrue();
        }
    }

    /// <summary>
    /// B1310: a wrangled sentry's beam ends each frame where its think put the end, its team's color at point 2 (`c_obj_sentrygun.cpp:285`, `:445`); without
    /// the sentry it keeps what it had.
    /// </summary>
    [Test]
    public void StepOver_AWrangledSentrysBeam_EndsWhereItsThinkPutIt()
    {
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true);
        entities.Create(1);
        entities.Create(Scout).Builder = 1;
        ClientEntity gun = entities.Get(Scout)!;
        gun.Sentry = new ClientSentry { Sent = new SentrySent(Controlled: true, ShieldLevel: 0, UpgradeLevel: 1, Enemy: 1, AutoAim: null) };
        gun.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null) { LookupAttachment = static _ => 2, AttachmentCount = 2 };
        gun.Sentry.DataChanged(entities, gun, 1f);
        feeds.Dispatches.Create(Scout, "rocketjump_smoke", 4, 2, 100, whoeverWatches: true, laser: (255f, 0f, 0f));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Numbered[(Scout, 2)] = ParticleControlPoint.Unoriented(new Vector3(0f, 0f, 30f));

        Ends(0.02f, 100).ShouldBe([(1, new Vector3(50f, 0f, 0f)), (2, new Vector3(255f, 0f, 0f))]);
        Ends(0.02f, 101).ShouldBe([(1, new Vector3(75f, 0f, 0f)), (2, new Vector3(255f, 0f, 0f))]);

        IEnumerable<(int, Vector3)> Ends(float frameTime, int tick)
        {
            gun.Sentry.Think(entities, gun, frameTime, static handle => handle, static (_, _, _) => new Vector3(100f, 0f, 0f));
            bursts.StepOver(Frame(Timeline(), tick) with { Effects = feeds, Entities = entities }, World());

            return bursts.Bursts.ShouldHaveSingleItem().Points.ShouldNotBeNull().Select(static one => (one.Point, one.At.At));
        }
    }

    /// <summary>B1310: a Short Circuit's beam ends each frame where its line did, moved with who holds it (`tf_weapon_mechanical_arm.cpp:396-402`).</summary>
    [Test]
    public void StepOver_AShortCircuitsBeam_EndsWhereItsLineDid()
    {
        EffectFeeds feeds = new();
        ClientEntityList entities = new(_ => true) { LocalPlayer = Soldier, ShotLines = static _ => static (_, _, _) => (new Vector3(100f, 0f, 0f), false) };
        ClientEntity him = entities.Create(Soldier);
        him.PlayerLocal = him.PlayerLocal with { Buttons = 1 };
        (him.IsPlayer, him.ActiveWeapon) = (true, Scout);
        ClientEntity arm = entities.Create(Scout);
        (arm.WeaponOwner, arm.Held) = (Soldier, ClientHeldEffects.For("CTFMechanicalArm"));
        arm.Held!.DataChanged(entities, arm, 1f);
        feeds.Dispatches.Create(Scout, "rocketjump_smoke", 4, 2, 100, whoeverWatches: true, laser: default((float, float, float)));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Numbered[(Scout, 2)] = ParticleControlPoint.Unoriented(new Vector3(0f, 0f, 30f));

        End(100).ShouldBe(new Vector3(100f, 0f, 0f));
        him.Origin[1] += 7f;
        End(101).ShouldBe(new Vector3(100f, 7f, 0f));

        Vector3 End(int tick)
        {
            entities.PerformThinkFunctions(1f);
            bursts.StepOver(Frame(Timeline(), tick) with { Effects = feeds, Entities = entities }, World());

            return bursts.Bursts.ShouldHaveSingleItem().Points.ShouldNotBeNull().Single(static one => one.Point == 1).At.At;
        }
    }

    /// <summary>
    /// B1102: a robot's eye has its color at control point 1 (`c_tf_player.cpp:10636`), and one put out is gone with its particles
    /// (`StopParticlesNamed( …, bForceRemoveInstantly )`, `particle_property.cpp:373-383`), where one that is stopped lives them out.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void StepOver_AnEffectDestroyed_IsNotSeenAgain(bool destroyed)
    {
        EffectFeeds feeds = new();
        int glow = feeds.Dispatches.Create(Scout, "rocketjump_smoke", 4, 2, 100, whoeverWatches: true, color: (255f, 180f, 36f));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Numbered[(Scout, 2)] = ParticleControlPoint.Unoriented(new Vector3(0f, 0f, 70f));

        bursts.StepOver(Frame(Timeline(), 100) with { Effects = feeds }, World());
        ParticleBurst lit = bursts.Bursts.ShouldHaveSingleItem();
        (lit.Undrawn, lit.End?.At, lit.RemovedWhenUnoffered).ShouldBe((false, new Vector3(255f, 180f, 36f), false));
        bursts.StepOver(Frame(Timeline(), 110) with { Effects = feeds }, World());

        if (destroyed)
        {
            feeds.Dispatches.DestroyCreated(Scout, glow, 111);
        }
        else
        {
            feeds.Dispatches.StopCreated(Scout, glow, 111);
        }

        bursts.StepOver(Frame(Timeline(), 111) with { Effects = feeds }, World());
        ParticleBurst put = bursts.Bursts.ShouldHaveSingleItem();
        (put.Undrawn, put.RemovedWhenUnoffered).ShouldBe((destroyed, destroyed));

        bursts.StepOver(Frame(Timeline(), 112) with { Effects = feeds }, World());
        bursts.Bursts.Count.ShouldBe(destroyed ? 0 : 1);
    }

    private static ClientEntity Projectile(ClientEntityList entities, int index, float born)
    {
        ClientEntity made = entities.Create(index);
        made.Projectile = ProjectileKind.Rocket;
        made.Created = (born, 0f, 0f, 0f);

        return made;
    }

    /// <remarks>
    /// B963: a step's print stays where it was made, its colour in control point 1 (`c_tf_player.cpp:9230-9254`). The one made
    /// for a player not drawn (`tf_player_shared.cpp:12157-12190`) is seen in his eyes alone, and his animation's from anywhere
    /// else: undrawn, he walks no event (`c_baseanimating.cpp:3567-3572`). Neither asks a pose of him.
    /// </remarks>
    [TestCase(false, false, true)]
    [TestCase(false, true, false, TestName = "StepOver_APrintOfHisAnimation_IsNotSeenFromHisEyes")]
    [TestCase(true, true, true, TestName = "StepOver_APrintOfHisOwnEyes_IsSeenFromThem")]
    [TestCase(true, false, false, TestName = "StepOver_APrintOfHisOwnEyes_IsNotSeenFromOutside")]
    public void StepOver_AStepsPrint_IsAtItsPlaceInItsColour(bool ofHisEyes, bool inHisEyes, bool drawn)
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.CreateStep(Scout, "rocketjump_smoke", 100, ((3f, 4f, 5f), default), (0.5f, 0.25f, 1f), ofHisEyes);
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Timeline(), 100, firstPerson: inHisEyes, followed: Scout) with { Effects = feeds }, World());

        bursts.Bursts.Where(static burst => !burst.Undrawn).Select(static burst => (burst.At.At, burst.End?.At))
            .ShouldBe(drawn ? [(new Vector3(3f, 4f, 5f), new Vector3(0.5f, 0.25f, 1f))] : []);
    }

    /// <remarks>His weapon is drawn from outside him alone, as he is (`c_baseanimating.cpp:3567-3572`), so what it makes is seen as his is.</remarks>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void StepOver_AnEffectOfTheWeaponHeHolds_IsNotSeenFromHisEyes(bool inHisEyes, int drawn)
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(Sentry, "rocketjump_smoke", 0, -1, 100, at: ((3f, 4f, 5f), default), bearer: Scout);
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Timeline(), 100, firstPerson: inHisEyes, followed: Scout) with { Effects = feeds }, World());

        bursts.Bursts.Count(static burst => !burst.Undrawn).ShouldBe(drawn);
    }

    /// <remarks>
    /// A landing offers what is still going, not every step ever taken: one past its system's life is over, its owner's sleep
    /// left out of the count, since a sleeping effect's clock stands.
    /// </remarks>
    [Test]
    public void StepOver_LandingAfterAStepsEffectEnded_OffersOnlyTheOneStillGoing()
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.CreateStep(Scout, "test_finished", 100, ((1f, 0f, 0f), default));
        feeds.Dispatches.CreateStep(Scout, "test_finished", 60000, ((2f, 0f, 0f), default));
        BurstWorld world = World() with { Systems = FiniteSystems };
        BurstFrame frame = Frame(Timeline(), 60001) with { Effects = feeds, Seeked = true };
        EntityDormancy asleep = new();
        asleep.Observe(Scout, EntityUpdateType.Leave, 101);
        asleep.Observe(Scout, EntityUpdateType.Enter, 59999);

        (BurstEffects awake, _, _) = Presenter();
        awake.StepOver(frame, world);
        (BurstEffects slept, _, _) = Presenter();
        slept.StepOver(frame with { Dormancy = asleep }, world);

        awake.Bursts.ShouldHaveSingleItem().At.At.X.ShouldBe(2f);
        slept.Bursts.Select(static burst => burst.At.At.X).ShouldBe([1f, 2f]);

        // Nothing kills a particle of a system with no operator that does, so it is never over.
        Dictionary<string, ParticleSystem> unending = new(FiniteSystems, StringComparer.Ordinal)
        {
            ["test_finished"] = FiniteSystems["test_finished"] with { Operators = [] },
        };
        (BurstEffects lasting, _, _) = Presenter();
        lasting.StepOver(frame, World() with { Systems = unending });
        lasting.Bursts.Count.ShouldBe(2);
    }

    /// <remarks>
    /// `CTFViewModel::ModifyEventParticles` asks the weapon (`tf_viewmodel.cpp:406-414`), and `CBaseViewModel::GetAttachment`
    /// the model on the hands (`baseviewmodel_shared.cpp:649-677`): seen only in the owner's own eyes.
    /// </remarks>
    [TestCase("CTFJarMilk", 222, true, "test_milk", TestName = "StepOver_MadMilksSplash_IsItsItemsCustomSystem")]
    [TestCase("CTFLunchBox_Drink", 46, true, "energydrink_splash", TestName = "StepOver_BonksSplash_IsAsNamed")]
    [TestCase("CTFCleaver", 812, true, null, TestName = "StepOver_ACleaversSplash_IsNone")]
    [TestCase("CTFJarMilk", 222, false, null, TestName = "StepOver_ASplashSeenFromOutside_IsNotDrawn")]
    public void StepOver_AViewModelsEventParticle_IsItsWeaponsOnTheHands(string weapon, int item, bool inEyes, string? system)
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(60, "energydrink_splash", 4, 0, 100, new ViewModelEffect(Scout, weapon, item, Red, "drink_spray"));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint spray = ParticleControlPoint.Unoriented(new Vector3(10f, 0f, 60f));
        models.Named[(ViewmodelScene.WeaponEntityIndex, "drink_spray")] = spray;
        Dictionary<string, ParticleSystem> systems = new(Systems, StringComparer.Ordinal)
        {
            ["energydrink_splash"] = Systems["rocketjump_smoke"] with { Name = "energydrink_splash" },
            ["test_milk"] = Systems["rocketjump_smoke"] with { Name = "test_milk" },
        };

        bursts.StepOver(
            Frame(Timeline(), 100, firstPerson: inEyes, followed: Scout) with { Effects = feeds },
            World() with { Systems = systems });

        bursts.Bursts.Where(static burst => !burst.Undrawn).Select(static burst => (burst.Definition.Name, burst.At))
            .ShouldBe(system is null ? [] : [(system, spray)]);
    }

    /// <summary>
    /// B1270: with `r_drawviewmodel 0`, or zoomed, what hangs on the view model is made and drawn all the same, but for what asks `ShouldDrawViewModel`:
    /// a minigun's muzzle and brass (`tf_weapon_minigun.cpp:1214`, `:1246`).
    /// </summary>
    [TestCase("CTFSniperRifleClassic", false, 1)]
    [TestCase("CTFMinigun", false, 0)]
    [TestCase("CTFMinigun", true, 1)]
    public void StepOver_AnEffectOnAHiddenViewModel_IsThereButAMiniguns(string weapon, bool drawViewmodel, int seen)
    {
        EffectFeeds feeds = new();
        feeds.Dispatches.Create(60, "rocketjump_smoke", 4, 0, 100, new ViewModelEffect(Scout, weapon, null, Red, "laser"));
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        models.Named[(ViewmodelScene.WeaponEntityIndex, "laser")] = ParticleControlPoint.Unoriented(new Vector3(10f, 0f, 60f));

        bursts.StepOver(Frame(Timeline(), 100, firstPerson: true, followed: Scout, drawViewmodel: drawViewmodel) with { Effects = feeds }, World());

        bursts.Bursts.Count(static burst => !burst.Undrawn).ShouldBe(seen);
    }

    /// <remarks>
    /// **A finished entity effect is not offered again while playing** (finding 86): `ProcessPSystem` flags a finished
    /// effect for removal (particlemgr.cpp:1581-1584), and nothing updates its control points after that. A stopless
    /// dispatch was re-offered every frame for the rest of the demo, each with an attachment query and a new burst — 434 a
    /// frame at tick 30000 on f12, 1,169 at 90000. **A seek still offers it**, since a seek rebuilds from the offer (D221).
    /// </remarks>
    [Test]
    public void StepOver_AnEntityParticleFinishedWhilePlaying_IsNoLongerOfferedUntilASeek()
    {
        DemoMoments whole = Timeline(Effect(
            100,
            "CTEEffectDispatch",
            Number("m_iEffectName", 1),
            Number("m_nHitBox", 3),
            Number("m_fFlags", 1),
            Number("m_nDamageType", 4),
            Number("entindex", Sentry),
            Number("m_nAttachmentIndex", 3)));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All[0].Tick;
        (BurstEffects bursts, FakePosedEntities models, ParticleEffects particles) = Presenter();
        models.Numbered[(Sentry, 3)] = ParticleControlPoint.Unoriented(new Vector3(70f, 0f, 0f));

        bursts.StepOver(Frame(whole, fired), World());
        bursts.Bursts.ShouldHaveSingleItem("the control: offered when it fires");
        bursts.StepOver(Frame(whole, fired + 1), World());
        particles.IsGone(ParticleDispatchKeys).ShouldBeTrue("the precondition: a system with no emitter finishes at once");

        bursts.StepOver(Frame(whole, fired + 2), World());
        bursts.Bursts.ShouldBeEmpty();

        bursts.StepOver(Frame(whole, fired + 2) with { Seeked = true }, World());
        bursts.Bursts.ShouldHaveSingleItem("a seek rebuilds from the offer");

        bursts.StepOver(Frame(whole, fired + 4), World());
        bursts.StepOver(Frame(whole, fired + 5), World());
        bursts.Bursts.ShouldBeEmpty("finished again while playing");
        bursts.StepOver(Frame(whole, fired + 3), World());
        bursts.Bursts.ShouldHaveSingleItem("a clock gone back lands as surely as a seek");
    }

    [Test]
    public void StepOver_AParticleAtACustomOriginOnAnEntity_WaitsForTheEntityAndThenTakesTheSentOrigin()
    {
        DemoMoments whole = Timeline(Particle(100, flags: 1, attach: 2));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All[0].Tick;
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        bursts.StepOver(Frame(whole, fired), World());
        bursts.Bursts.ShouldHaveSingleItem().Undrawn.ShouldBeTrue("an owner not posed here offers its effect undrawn");

        models.Posed.Add(Sentry);
        bursts.StepOver(Frame(whole, fired), World());

        ParticleBurst burst = bursts.Bursts.ShouldHaveSingleItem();

        burst.At.At.ShouldBe(new Vector3(5f, 6f, 7f));
        burst.End.ShouldBe(ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f)), "PATTACH_CUSTOMORIGIN sets point 1 from m_vStart");
    }

    [Test]
    public void StepOver_ADispatchThatIsNotAParticleEffect_StartsNoParticle()
    {
        DemoMoments whole = Timeline(Effect(100, "CTEEffectDispatch", Number("m_iEffectName", 3), Number("m_nHitBox", 1)));
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All.ShouldHaveSingleItem().Tick), World());

        bursts.Bursts.ShouldBeEmpty("m_nHitBox is a hitbox to any other effect");
    }

    [TestCase(660, 1, TestName = "StepOver_ADispatchedParticleTenSecondsOld_IsStillOffered")]
    [TestCase(661, 0, TestName = "StepOver_ADispatchedParticlePastItsWindow_IsNotOffered")]
    public void StepOver_AroundADispatchedParticlesWindow_OffersItForTenSeconds(int after, int expected)
    {
        DemoMoments whole = Timeline(Particle(100, flags: 0, attach: 0));
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, Hosted.Fired(whole).ShouldNotBeNull().Dispatches.All[0].Tick + after), World());

        bursts.Bursts.Count.ShouldBe(expected);
    }

    [Test]
    public void StepOver_ATfParticleEffect_IsTheSameDispatchUnderItsOwnKeys()
    {
        DemoMoments whole = Timeline(Effect(
            100,
            "CTETFParticleEffect",
            Real("m_vecOrigin[0]", 5f), Real("m_vecOrigin[1]", 6f), Real("m_vecOrigin[2]", 7f),
            Real("m_vecStart[0]", 1f), Real("m_vecStart[1]", 2f), Real("m_vecStart[2]", 3f),
            Number("m_iParticleSystemIndex", 1), Number("entindex", 2047)));
        int fired = Hosted.Fired(whole).ShouldNotBeNull().TfParticleEffects.All.ShouldHaveSingleItem().Tick;
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(whole, fired), World());

        ParticleBurst burst = bursts.Bursts.ShouldHaveSingleItem();

        burst.Key.ShouldBe(TfParticleKeys);
        burst.Definition.Name.ShouldBe("rocketjump_smoke");
        burst.At.At.ShouldBe(new Vector3(5f, 6f, 7f));
        burst.End.ShouldBe(ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f)));
    }

    /// <summary>A demo whose weapon, of an item and owned by a player, raises its muzzle flash parity at tick 100.</summary>
    /// <remarks>The soldier, in slot 1, is this SourceTV recording's local player (`docs/findings/58`); the scout is not.</remarks>
    private static DemoMoments Firing(int item, int owner = Scout) =>
        Hosted.Drawn(SyntheticEffects.Demo(
            [
                .. Players,
                new SyntheticEffects.Placed(Weapon, SyntheticEffects.WeaponClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(item),
                    ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(Red),
                    ["m_hOwnerEntity"] = PropertyValue.FromInt(owner),
                    ["m_nMuzzleFlashParity"] = PropertyValue.FromInt(0),
                }),
            ],
            EffectNames,
            ParticleNames,
            [
                new SyntheticEffects.Change(100, Weapon, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_nMuzzleFlashParity"] = PropertyValue.FromInt(1),
                }),
            ]));

    [Test]
    public void StepOver_AWeaponThatFired_FlashesItsScriptsParticleOnItsMuzzle()
    {
        DemoMoments whole = Firing(item: 200);
        SceneMuzzleFlash flash = Hosted.Host(whole).ShouldNotBeNull().MuzzleFlashes.All.ShouldHaveSingleItem();
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint muzzle = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));

        flash.Tick.ShouldBe(100, "an entity's counter is read on the tick it arrives, with no event delay");
        models.Named[(Weapon, "muzzle")] = muzzle;
        bursts.StepOver(Frame(whole, 100), World());

        bursts.Bursts.ShouldHaveSingleItem().ShouldBe(new ParticleBurst(WeaponFlashKeys, Systems["muzzle_scattergun"], muzzle, 100));
    }

    /// <summary>
    /// A Righteous Bison names its flash in code and gives it its holder's two colors, `CUSTOM_COLOR_CP1` and `CP2` (`tf_weapon_raygun.cpp:132-135`, B1310),
    /// whatever team the gun is of, here RED (`tf_weaponbase.cpp:6594-6619`).
    /// </summary>
    [TestCase(Soldier, 0.72f, 0.22f, 0.23f, 0.5f, 0.18f, 0.125f)]
    [TestCase(Scout, 0.345f, 0.52f, 0.635f, 0.145f, 0.427f, 0.55f)]
    public void StepOver_ABisonThatFired_FlashesItsOwnInItsHoldersColors(int owner, float r, float g, float b, float r2, float g2, float b2)
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));
        DemoMoments fired = Firing(item: 442, owner);
        bursts.StepOver(Frame(fired, 100) with { Entities = Hosted.Host(fired).ShouldNotBeNull().Entities }, World());

        ParticleBurst flash = bursts.Bursts.Where(static burst => burst.Key == WeaponFlashKeys).ShouldHaveSingleItem();
        flash.Definition.ShouldBe(Systems["drg_bison_muzzleflash"]);
        flash.Points.ShouldNotBeNull().Select(static point => (point.Point, point.At.At))
            .ShouldBe([(9, new Vector3(r, g, b)), (10, new Vector3(r2, g2, b2))]);
    }

    /// <summary>A Cow Mangler's flash is by whether its holder's client says the shot was a charged one (<see cref="SceneMuzzleFlash.Charged"/>).</summary>
    [TestCase(false, "drg_cow_muzzleflash_normal")]
    [TestCase(true, "drg_cow_muzzleflash_charged")]
    public void StepOver_ACowManglersFlash_IsByItsCharge(bool charged, string system)
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        MuzzleFlashFeed feed = new();
        feed.Observe(Weapon, entering: false, isWeapon: true, parity: 0, item: 441, team: Red, tick: 99, owner: Soldier);
        feed.Observe(Weapon, entering: false, isWeapon: true, parity: 1, item: 441, team: Red, tick: 100, owner: Soldier, charged);

        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));
        bursts.StepOver(Frame(Firing(item: 441), 100) with { MuzzleFlashes = feed }, World());

        bursts.Bursts.Where(static burst => burst.Key == WeaponFlashKeys).ShouldHaveSingleItem().Definition.ShouldBe(Systems[system]);
    }

    /// <summary>
    /// The local player's weapon is not visible in his own first person, so `DoAnimationEvents` returns before its parity
    /// (`c_baseanimating.cpp:3567-3572`, B945); in third person, in another's eyes, and for anyone else's, it flashes.
    /// </summary>
    [TestCase(Soldier, true, Soldier, 0)]
    [TestCase(Soldier, false, Soldier, 1)]
    [TestCase(Soldier, true, Scout, 1)]
    [TestCase(Scout, true, Scout, 1)]
    public void StepOver_TheRecordersWorldWeapon_FlashesOnlyOutsideHisEyes(int owner, bool firstPerson, int followed, int flashes)
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));
        bursts.StepOver(Frame(Firing(item: 200, owner), 100, firstPerson: firstPerson, followed: followed), World());

        bursts.Bursts.Count.ShouldBe(flashes);
    }

    [Test]
    public void StepOver_AWeaponNotPosedHere_FlashesNothing()
    {
        (BurstEffects bursts, _, _) = Presenter();

        bursts.StepOver(Frame(Firing(item: 200), 100), World());

        bursts.Bursts.ShouldBeEmpty();
    }

    [Test]
    public void StepOver_ARocketLauncherThatFired_BlastsBackFromItsOwnAttachment()
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint behind = ParticleControlPoint.Unoriented(new Vector3(-30f, 0f, 60f));

        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));
        models.Named[(Weapon, WeaponMuzzleFlashes.BackblastAttachment)] = behind;
        bursts.StepOver(Frame(Firing(item: 513), 100), World());

        bursts.Bursts.ShouldHaveSingleItem().ShouldBe(
            new ParticleBurst(WeaponFlashKeys + 1, Systems[WeaponMuzzleFlashes.BackblastSystem], behind, 100),
            "its script names no muzzle particle, and the backblast takes the second key");
    }

    [Test]
    public void StepOver_TheLocalPlayersOwnRocketLauncher_NeverBlastsBack()
    {
        DemoMoments whole = Firing(item: 513, owner: Soldier);
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        Hosted.Host(whole).ShouldNotBeNull().LocalPlayer.ShouldBe(Soldier, "the control: slot 0 is entity 1");
        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));
        models.Named[(Weapon, WeaponMuzzleFlashes.BackblastAttachment)] = ParticleControlPoint.Unoriented(new Vector3(-30f, 0f, 60f));
        bursts.StepOver(Frame(whole, 100), World());

        bursts.Bursts.ShouldBeEmpty("pOwner->IsLocalPlayer(): tf_weapon_rocketlauncher.cpp:383");
    }

    /// <summary>The four one-shot kinds B577's remainder lets go of, each with what poses it.</summary>
    public enum OneShot
    {
        WeaponFlash,
        SentryFlash,
        EntitylessDispatch,
        TfParticle,
    }

    /// <summary>Puts the one-shot's attachment, when it has one, at <paramref name="x"/>; posed, as a pass would.</summary>
    private static void PlaceOneShot(OneShot kind, FakePosedEntities models, float x)
    {
        switch (kind)
        {
            case OneShot.WeaponFlash:
                models.Posed.Add(Weapon);
                models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(x, 0f, 60f));
                break;
            case OneShot.SentryFlash:
                models.Posed.Add(Sentry);
                models.Numbered[(Sentry, 3)] = ParticleControlPoint.Facing(new Vector3(x, 0f, 40f), 30f);
                break;
            default:
                break;
        }
    }

    private static (DemoMoments Timeline, int Fired) OneShotDemo(OneShot kind, FakePosedEntities models)
    {
        PlaceOneShot(kind, models, 20f);

        switch (kind)
        {
            case OneShot.WeaponFlash:
                DemoMoments firing = Firing(item: 200);
                return (firing, Hosted.Host(firing).ShouldNotBeNull().MuzzleFlashes.All.ShouldHaveSingleItem().Tick);
            case OneShot.SentryFlash:
                DemoMoments sentry = Timeline(SentryFlash(100, 1));
                return (sentry, Hosted.Fired(sentry).ShouldNotBeNull().Dispatches.All.ShouldHaveSingleItem().Tick);
            case OneShot.EntitylessDispatch:
                DemoMoments dispatched = Timeline(Effect(
                    100, "CTEEffectDispatch", Number("m_iEffectName", 1), Number("m_nHitBox", 3), Number("m_fFlags", 0),
                    Number("m_nDamageType", 0), Number("entindex", 2047)));
                return (dispatched, Hosted.Fired(dispatched).ShouldNotBeNull().Dispatches.All.ShouldHaveSingleItem().Tick);
            default:
                DemoMoments tf = Timeline(Effect(
                    100, "CTETFParticleEffect", Number("m_iParticleSystemIndex", 3), Number("entindex", 2047)));
                return (tf, Hosted.Fired(tf).ShouldNotBeNull().TfParticleEffects.All.ShouldHaveSingleItem().Tick);
        }
    }

    /// <remarks>
    /// **B577's remainder: a finished one-shot is offered again from cache only where the cache IS the fresh build** (B577
    /// review). Every system here has no emitter, so each is finished on its first played step. The attachment then moves:
    /// a sentry or weapon flash, whose offer hangs on a pose, is built fresh at the new point, played or seeked, because
    /// whether a fresh build offers it at all is the attachment query a cache would skip. An entity-less dispatch or TF
    /// effect offers the same burst either way, its point fixed at first sight. The playback test below holds that the
    /// cache served them.
    /// </remarks>
    [Test]
    public void StepOver_AFinishedOneShotAfterItsAttachmentMoved_IsBuiltFreshWhereItsOfferHangsOnAPose(
        [Values] OneShot kind, [Values] bool seeked)
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        (DemoMoments whole, int fired) = OneShotDemo(kind, models);

        BurstWorld world = World();

        bursts.StepOver(Frame(whole, fired), world);
        ParticleBurst first = bursts.Bursts.ShouldHaveSingleItem("the control: offered when it fires");

        // The creation frame simulates nothing (particlemgr.cpp:1572-1575), so it finishes on the next.
        bursts.StepOver(Frame(whole, fired + 1), world);
        bursts.Bursts.Count.ShouldBe(1, "the control: offered while it runs");

        PlaceOneShot(kind, models, 500f);
        bursts.StepOver(Frame(whole, fired + 2) with { Seeked = seeked }, world);

        ParticleBurst again = bursts.Bursts.ShouldHaveSingleItem();
        bool attached = kind is OneShot.WeaponFlash or OneShot.SentryFlash;

        again.Key.ShouldBe(first.Key);
        again.At.At.X.ShouldBe(attached ? 500f : first.At.At.X);
    }

    /// <remarks>
    /// **B577's remainder may change only the WORK**: every frame's drawn batches byte for byte and in order, its whizzes,
    /// the keys offered in order, the census and the step counters must be what offering every one-shot built afresh
    /// gave. The reference is the same presenter with <see cref="BurstEffects.OfferGoneBursts"/> set, through its own
    /// <see cref="ParticleEffects"/>. The one-shots are finite and drawn: three sprites a fifth of a second long. A fixed
    /// pseudo-random playback of weapon flashes, sentry flashes, entity-less and TF dispatches, with several frames a tick,
    /// seeks both ways, a clock gone back without a seek flag, and the weapon and the sentry unposed and posed again, their
    /// attachments moving each time. The work control: the live side re-offers hundreds of bursts it did not rebuild,
    /// which it can only do from its last offer.
    /// </remarks>
    [Test]
    public void StepOver_OneShotsLetGoOverAPlayback_DrawAndCountWhatOfferingThemAllDid()
    {
        (DemoMoments whole, List<PlaybackFrame> frames) = OneShotPlayback();
        (BurstEffects reference, FakePosedEntities referenceModels, ParticleEffects referenceParticles) = Presenter();
        (BurstEffects live, FakePosedEntities liveModels, ParticleEffects liveParticles) = Presenter();
        reference.OfferGoneBursts = true;

        long corners = 0;
        int swapped = 0;
        int shownBack = 0;
        double lastShown = double.MinValue;
        int lastTick = int.MinValue;

        for (int frame = 0; frame < frames.Count; frame++)
        {
            PlaybackFrame played = frames[frame];

            // Unposed one frame in twelve; one in seventeen posed with NO barrel, a sentry whose upgrade swapped its model.
            // Otherwise posed, the attachments where this frame puts them.
            bool posed = frame % 12 != 5;
            bool swap = posed && frame % 17 == 9;

            foreach (FakePosedEntities models in (FakePosedEntities[])[referenceModels, liveModels])
            {
                ShowOneShotOwners(models, posed, frame % 7);

                if (swap)
                {
                    models.Numbered.Remove((Sentry, 3));
                }
            }

            // The shown time inside the tick wanders, so on some played frames it moves BACK within one tick: a finished
            // burst then has `SimulatedTo > wanted` and is rebuilt from whatever it was offered.
            double shown = played.At + (((frame * 37) % 10) / 10d);

            swapped += swap ? 1 : 0;
            shownBack += !played.Seeked && shown < lastShown && played.At == lastTick ? 1 : 0;
            lastShown = shown;
            lastTick = played.At;

            BurstFrame step = Frame(whole, played.At) with { Seeked = played.Seeked, ShownTick = shown };
            BurstWorld world = World() with { Systems = FiniteSystems };
            string at = $"frame {frame} at tick {played.At}";

            reference.StepOver(step, world).ShouldBe(live.StepOver(step, world), at);

            live.Bursts.Select(static burst => burst.Key).ShouldBe(reference.Bursts.Select(static burst => burst.Key), at);
            liveParticles.Census().ShouldBe(referenceParticles.Census(), at);
            (liveParticles.BurstBuilds, liveParticles.ReplaySteps, liveParticles.Steps, liveParticles.Slept).ShouldBe(
                (referenceParticles.BurstBuilds, referenceParticles.ReplaySteps, referenceParticles.Steps, referenceParticles.Slept), at);

            byte[] drawn = BatchBytes(referenceParticles);

            BatchBytes(liveParticles).ShouldBe(drawn, at);
            corners += drawn.Length;
        }

        corners.ShouldBeGreaterThan(0, "the control: the one-shots are drawn");
        live.Reoffers.ShouldBeGreaterThan(200, "the control: let-go bursts were offered from cache, not rebuilt");
        reference.Reoffers.ShouldBe(0, "the control: the reference builds every offer");
        swapped.ShouldBeGreaterThan(100, "the control: the sentry's model swaps under it");
        shownBack.ShouldBeGreaterThan(100, "the control: the shown time moves back within a tick on played frames");
    }

    /// <summary>Poses or unposes the weapon and the sentry, their attachments at a place that moves with <paramref name="shift"/>.</summary>
    private static void ShowOneShotOwners(FakePosedEntities models, bool posed, int shift)
    {
        if (!posed)
        {
            models.Posed.Remove(Weapon);
            models.Posed.Remove(Sentry);
            models.Named.Remove((Weapon, "muzzle"));
            models.Numbered.Remove((Sentry, 3));
            return;
        }

        models.Posed.Add(Weapon);
        models.Posed.Add(Sentry);
        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f + shift, 0f, 60f));
        models.Numbered[(Sentry, 3)] = ParticleControlPoint.Facing(new Vector3(70f + shift, 0f, 40f), 30f);
    }

    /// <summary>The one-shots' systems made finite and drawn: three sprites, a fifth of a second, then decayed.</summary>
    private static readonly Dictionary<string, ParticleSystem> FiniteSystems = new(
        new[] { "muzzle_scattergun", SentryMuzzleFlash.Level1, "test_finished" }.ToDictionary(
            static name => name,
            static name => new ParticleSystem(
                name,
                [new ParticleFunction("emit_instantaneously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["num_to_emit"] = new DmxValue(DmxAttributeType.Whole, 3d),
                })],
                [new ParticleFunction("Lifetime Random", "life", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["lifetime_min"] = new DmxValue(DmxAttributeType.Real, 0.2d),
                    ["lifetime_max"] = new DmxValue(DmxAttributeType.Real, 0.2d),
                })],
                [new ParticleFunction("Lifespan Decay", "decay", new Dictionary<string, DmxValue>(StringComparer.Ordinal))],
                [],
                [],
                new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["material"] = new DmxValue(DmxAttributeType.Text, Text: "effects\\smoke.vmt"),
                })
            {
                Renderers = [new ParticleFunction("render_animated_sprites", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal))],
            }),
        StringComparer.Ordinal);

    /// <summary>A fixed pseudo-random playback over every one-shot kind; see its use.</summary>
    private static (DemoMoments Timeline, List<PlaybackFrame> Frames) OneShotPlayback()
    {
        uint state = 5770;
        int Next(int below)
        {
            state = (state * 1664525u) + 1013904223u;

            return (int)(state >> 8) % below;
        }

        List<SyntheticEffects.Effect> effects = [];
        List<SyntheticEffects.Change> changes = [];
        int parity = 0;

        for (int tick = 100; tick < 1600; tick += 1 + Next(20))
        {
            switch (Next(4))
            {
                case 0:
                    parity ^= 1;
                    changes.Add(new SyntheticEffects.Change(tick, Weapon, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                    {
                        ["m_nMuzzleFlashParity"] = PropertyValue.FromInt(parity),
                    }));
                    break;
                case 1:
                    effects.Add(SentryFlash(tick, 1));
                    break;
                case 2:
                    effects.Add(Effect(
                        tick, "CTEEffectDispatch", Number("m_iEffectName", 1), Number("m_nHitBox", 3), Number("m_fFlags", 0),
                        Number("m_nDamageType", 0), Number("entindex", 2047)));
                    break;
                default:
                    effects.Add(Effect(tick, "CTETFParticleEffect", Number("m_iParticleSystemIndex", 3), Number("entindex", 2047)));
                    break;
            }
        }

        List<PlaybackFrame> frames = [];
        int at = 90;

        for (int frame = 0; frame < 3000; frame++)
        {
            int roll = Next(100);

            at = roll switch
            {
                < 1 => Math.Max(90, at - 1 - Next(400)),
                < 2 => at + 1 + Next(400),
                < 3 => Math.Max(90, at - 1 - Next(30)),
                < 50 => at,
                _ => at + 1,
            };

            frames.Add(new PlaybackFrame(at, roll < 2, null, default));
        }

        DemoMoments whole = Hosted.Build(SyntheticEffects.Demo(
            [
                .. Players,
                new SyntheticEffects.Placed(Weapon, SyntheticEffects.WeaponClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(200),
                    ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(Red),
                    ["m_hOwnerEntity"] = PropertyValue.FromInt(Scout),
                    ["m_nMuzzleFlashParity"] = PropertyValue.FromInt(0),
                }),
            ],
            EffectNames,
            ParticleNames,
            changes,
            [.. effects]));

        return (whole, frames);
    }

    private const int Viewmodel = 60;

    /// <summary>What the by-value walk produced over the B577 playback (B592); see its use.</summary>
    /// <remarks>
    /// Recorded again for B1036, which ends a stopped effect as it empties. *Measured*, frame by frame against the walk before it: the census
    /// differs in 94 of the 3,000 frames, by `rocketjump_smoke` alone, stopped before its first particle; as many effects are built, 1,857,
    /// and 2,621 fewer steps replayed and 38 fewer played. It was 3714805257722811873.
    /// </remarks>
    private const ulong PlaybackFingerprint = 7460578806261615718ul;

    /// <summary>
    /// A demo whose viewmodel, the scout's and holding his scattergun, raises its own muzzle flash parity at tick
    /// 100 — the first-person flash, which the server sends in the viewmodel's counter and to its owner alone (B415).
    /// </summary>
    private static readonly DemoMoments FiringInFirstPerson = Hosted.Build(SyntheticEffects.Demo(
        [
            .. Players,
            new SyntheticEffects.Placed(Weapon, SyntheticEffects.WeaponClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_iItemDefinitionIndex"] = PropertyValue.FromInt(200),
                ["DT_BaseEntity.m_iTeamNum"] = PropertyValue.FromInt(Blue),
                ["m_hOwnerEntity"] = PropertyValue.FromInt(Scout),
                ["DT_BaseAnimating.m_nMuzzleFlashParity"] = PropertyValue.FromInt(0),
            }),
            new SyntheticEffects.Placed(Viewmodel, SyntheticEffects.ViewmodelClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["m_hWeapon"] = PropertyValue.FromInt(Weapon),
                ["m_hOwner"] = PropertyValue.FromInt(Scout),
                ["DT_BaseViewModel.m_nMuzzleFlashParity"] = PropertyValue.FromInt(0),
            }),
        ],
        EffectNames,
        ParticleNames,
        [
            new SyntheticEffects.Change(100, Viewmodel, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
            {
                ["DT_BaseViewModel.m_nMuzzleFlashParity"] = PropertyValue.FromInt(1),
            }),
        ]));

    private static readonly ParticleControlPoint OnTheHands = ParticleControlPoint.Unoriented(new Vector3(5f, 5f, 60f));

    [Test]
    public void StepOver_AViewmodelFlashInItsOwnersEyes_StartsOnTheWeaponAttachedToTheHands()
    {
        SceneMuzzleFlash flash = Hosted.Host(FiringInFirstPerson).ShouldNotBeNull().MuzzleFlashes.All.ShouldHaveSingleItem();
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        flash.ShouldBe(new SceneMuzzleFlash(100, Weapon, 200, Blue) { Viewmodel = Viewmodel, Owner = Scout }, "the control: the feed's own reading");
        models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = OnTheHands;
        models.Named[(ViewmodelScene.ArmsEntityIndex, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(-9f, -9f, 60f));
        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(300f, 0f, 60f));
        bursts.StepOver(Frame(FiringInFirstPerson, 100, firstPerson: true, followed: Scout), World());

        bursts.Bursts.ShouldHaveSingleItem().ShouldBe(
            new ParticleBurst(WeaponFlashKeys, Systems["muzzle_scattergun"], OnTheHands, 100),
            "GetAppropriateWorldOrViewModel: the viewmodel's weapon, not the world model");
    }

    /// <remarks>
    /// B591: the per-flash line is a diagnostic, written at Debug and only when Debug is enabled — an Information line
    /// per first-person shot was flushed per line on the main thread (the B191 shape, profile 2026-10-24).
    /// </remarks>
    [Test]
    public void StepOver_AViewmodelFlashWithDebugEnabled_LogsItsLineAtDebug()
    {
        RecordingLogger log = new();
        FakePosedEntities models = new();
        BurstEffects bursts = new(new ParticleEffects(), models, log);

        models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = OnTheHands;
        bursts.StepOver(Frame(FiringInFirstPerson, 100, firstPerson: true, followed: Scout), World());

        log.Lines.Where(static line => line.Message.Contains("viewmodel muzzle flash", StringComparison.Ordinal))
            .ShouldHaveSingleItem().Level.ShouldBe(LogLevel.Debug);
    }

    /// <remarks>B591, the guard covers the WORK: below Debug the logger is never called, so the string is never built.</remarks>
    [Test]
    public void StepOver_AViewmodelFlashWithDebugDisabled_NeverCallsTheLogger()
    {
        InformationOnly log = new();
        FakePosedEntities models = new();
        BurstEffects bursts = new(new ParticleEffects(), models, log);

        models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = OnTheHands;
        bursts.StepOver(Frame(FiringInFirstPerson, 100, firstPerson: true, followed: Scout), World());

        bursts.Bursts.Count.ShouldBe(1, "the control: the flash was offered");
        log.Calls.ShouldBe(0);
    }

    /// <summary>Enabled at Information and above; counts every <see cref="ILogger.Log{TState}"/> call whatever its level.</summary>
    private sealed class InformationOnly : ILogger
    {
        public int Calls { get; private set; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Calls++;
    }

    [Test]
    public void StepOver_AViewmodelFlashWithNoWeaponOnTheHands_StartsOnTheViewmodelItself()
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();
        ParticleControlPoint arms = ParticleControlPoint.Unoriented(new Vector3(-9f, -9f, 60f));

        models.Named[(ViewmodelScene.ArmsEntityIndex, "muzzle")] = arms;
        bursts.StepOver(Frame(FiringInFirstPerson, 100, firstPerson: true, followed: Scout), World());

        bursts.Bursts.ShouldHaveSingleItem().At.ShouldBe(arms);
    }

    [TestCase(false, Scout, true, TestName = "StepOver_AViewmodelFlashOutsideFirstPerson_StartsNothing")]
    [TestCase(true, Soldier, true, TestName = "StepOver_AViewmodelFlashInSomeoneElsesEyes_StartsNothing")]
    [TestCase(true, Scout, false, TestName = "StepOver_AViewmodelFlashWithTheViewmodelHidden_StartsNothing")]
    public void StepOver_AViewmodelFlashItsOwnerDoesNotSee_StartsNothing(bool firstPerson, int followed, bool drawViewmodel)
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        models.Named[(ViewmodelScene.WeaponEntityIndex, "muzzle")] = OnTheHands;
        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(300f, 0f, 60f));
        bursts.StepOver(
            Frame(FiringInFirstPerson, 100, firstPerson: firstPerson, followed: followed, drawViewmodel: drawViewmodel), World());

        bursts.Bursts.ShouldBeEmpty("CTFViewModel::ProcessMuzzleFlashEvent, and r_drawviewmodel 0");
    }

    [TestCase(66, 1, TestName = "StepOver_AWeaponsFlashASecondOld_IsStillOffered")]
    [TestCase(67, 0, TestName = "StepOver_AWeaponsFlashPastItsWindow_IsNotOffered")]
    public void StepOver_AroundAWeaponFlashsWindow_OffersItForASecond(int after, int expected)
    {
        (BurstEffects bursts, FakePosedEntities models, _) = Presenter();

        models.Named[(Weapon, "muzzle")] = ParticleControlPoint.Unoriented(new Vector3(20f, 0f, 60f));
        bursts.StepOver(Frame(Firing(item: 200), 100 + after), World());

        bursts.Bursts.Count.ShouldBe(expected);
    }

    /// <remarks>
    /// **B577: visiting only the live owned dispatches offers exactly what the walk from the first did**, frame by frame,
    /// in order, and leaves the effects in the same state. The reference is the same presenter with
    /// <see cref="BurstEffects.WalkEveryOwnedDispatch"/> set, run through its own <see cref="ParticleEffects"/> so the
    /// finished-effect feedback (`IsGone` read from the frame before) is real on both sides. A fixed pseudo-random
    /// playback: several frames a tick, same-tick dispatches, RESET stops, owners posed and unposed, seeks back and
    /// forward, and a clock gone back without a seek flag.
    /// </remarks>
    [Test]
    public void StepOver_LiveOwnedDispatchesOverAPlayback_OfferWhatTheWalkFromTheFirstOffered()
    {
        (DemoMoments whole, List<PlaybackFrame> frames) = Playback();
        (BurstEffects reference, FakePosedEntities referenceModels, ParticleEffects referenceParticles) = Presenter();
        (BurstEffects live, FakePosedEntities liveModels, ParticleEffects liveParticles) = Presenter();
        reference.WalkEveryOwnedDispatch = true;

        int offered = 0;
        Fingerprint fingerprint = new();

        for (int frame = 0; frame < frames.Count; frame++)
        {
            PlaybackFrame played = frames[frame];

            played.Toggle(referenceModels);
            played.Toggle(liveModels);

            BurstFrame step = Frame(whole, played.At) with { Seeked = played.Seeked };

            reference.StepOver(step, World());
            live.StepOver(step, World());

            live.Bursts.Select(Comparable).ShouldBe(reference.Bursts.Select(Comparable), $"frame {frame} at tick {played.At}");
            liveParticles.Census().ShouldBe(referenceParticles.Census(), $"frame {frame} at tick {played.At}");
            offered += live.Bursts.Count;
            fingerprint.Fold(liveParticles);
        }

        // B592: the whole playback's census and step counters, recorded from `ParticleEffects.Bursts` while it still
        // walked its list with a by-value `foreach`; the by-reference walk must reproduce it exactly.
        fingerprint.Value.ShouldBe(PlaybackFingerprint, "the census and counters the by-value walk produced");

        (liveParticles.BurstBuilds, liveParticles.ReplaySteps, liveParticles.Steps, liveParticles.Slept).ShouldBe(
            (referenceParticles.BurstBuilds, referenceParticles.ReplaySteps, referenceParticles.Steps, referenceParticles.Slept));
        offered.ShouldBeGreaterThan(1000, "the control: the playback offers owned effects at all");
        referenceParticles.BurstBuilds.ShouldBeGreaterThan(50, "the control: effects are built and rebuilt");
    }

    /// <remarks>
    /// **`r_threaded_particles` over B577's playback** (finding 103 §5): two presenters, each with its own effects, one
    /// serial and one forking, frame by frame — the offers, the census and counters, every batch's corner bytes in order,
    /// and the whizzes in order. Unrendered, the forking side must also reproduce B592's fingerprint, which the serial
    /// by-value walk recorded. Rendered, the smoke has a material and a renderer and tracers pass the listener, so the
    /// bytes and the sounds are not empty — the controls below say so.
    /// </remarks>
    [TestCase(false, false, TestName = "StepOver_APlaybackStepsBackwardsOnWorkers_IsTheSerialPlaybackAndItsFingerprint")]
    [TestCase(true, false, TestName = "StepOver_ARenderedPlaybackStepsBackwardsOnWorkers_IsTheSerialPlaybackByteForByte")]
    [TestCase(true, true, TestName = "StepOver_ARenderedPlaybackStepsOnThreads_IsTheSerialPlaybackByteForByte")]
    public void StepOver_APlaybackOnWorkers_IsTheSerialPlayback(bool rendered, bool parallel)
    {
        (DemoMoments whole, List<PlaybackFrame> frames) = Playback();
        WorkerLane workers = parallel
            ? new WorkerLane(new GameWorkers { Degree = 8 }) { Threshold = 0 }
            : new WorkerLane(new GameWorkers(static (count, body) =>
            {
                for (int index = count - 1; index >= 0; index--)
                {
                    body(index);
                }
            }));
        (BurstEffects serial, FakePosedEntities serialModels, ParticleEffects serialParticles) = Presenter();
        (BurstEffects threaded, FakePosedEntities threadedModels, ParticleEffects threadedParticles) = Presenter();
        serialParticles.Workers = new WorkerLane { Threaded = false };
        threadedParticles.Workers = workers;

        Dictionary<string, ParticleSystem> systems = rendered ? RenderedSystems : Systems;
        ShotTracer[]? tracers = rendered ? [.. Enumerable.Range(0, 12).Select(static at => Tracer(150 + (at * 120), bullet: at))] : null;
        FreeCamera camera = rendered ? BesideThePath : FarAway;
        Fingerprint fingerprint = new();
        long corners = 0;
        int sounds = 0;

        for (int frame = 0; frame < frames.Count; frame++)
        {
            PlaybackFrame played = frames[frame];

            played.Toggle(serialModels);
            played.Toggle(threadedModels);

            BurstFrame step = Frame(whole, played.At, camera) with { Seeked = played.Seeked };
            BurstWorld world = World(tracers) with { Systems = systems };
            string at = $"frame {frame} at tick {played.At}";

            IReadOnlyList<SceneSound> heard = serial.StepOver(step, world);

            threaded.StepOver(step, world).ShouldBe(heard, at);
            threaded.Bursts.Select(Comparable).ShouldBe(serial.Bursts.Select(Comparable), at);
            threadedParticles.Census().ShouldBe(serialParticles.Census(), at);
            (threadedParticles.BurstBuilds, threadedParticles.ReplaySteps, threadedParticles.Steps, threadedParticles.Slept)
                .ShouldBe((serialParticles.BurstBuilds, serialParticles.ReplaySteps, serialParticles.Steps, serialParticles.Slept), at);

            byte[] drawn = BatchBytes(serialParticles);

            BatchBytes(threadedParticles).ShouldBe(drawn, at);
            corners += drawn.Length;
            sounds += heard.Count;
            fingerprint.Fold(threadedParticles);
        }

        workers.Forks.ShouldBeGreaterThan(100, "the control: the played steps were forked");

        if (rendered)
        {
            corners.ShouldBeGreaterThan(0, "the control: the smoke is drawn");
            sounds.ShouldBeGreaterThan(0, "the control: a tracer whizzes past the listener");
        }
        else
        {
            fingerprint.Value.ShouldBe(PlaybackFingerprint, "the census and counters the serial walk produced");
        }
    }

    private static readonly Dictionary<string, ParticleSystem> RenderedSystems = new(Systems, StringComparer.Ordinal)
    {
        ["rocketjump_smoke"] = Systems["rocketjump_smoke"] with
        {
            Renderers = [new ParticleFunction("render_animated_sprites", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal))],
            Parameters = new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["material"] = new DmxValue(DmxAttributeType.Text, Text: "effects\\smoke.vmt"),
            },
        },
    };

    private static readonly Dictionary<string, ParticleMaterial> SmokeMaterial = new(StringComparer.OrdinalIgnoreCase)
    {
        ["effects/smoke"] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
    };

    /// <summary>Every batch this frame draws, its blend then its corners' bytes, in order.</summary>
    private static byte[] BatchBytes(ParticleEffects particles)
    {
        List<byte> bytes = [];

        foreach (ParticleBatch batch in particles.Build(Vector3.Zero, Vector3.UnitX, Vector3.UnitZ, SmokeMaterial))
        {
            bytes.Add((byte)batch.Material.Blend);
            bytes.AddRange(System.Runtime.InteropServices.MemoryMarshal.AsBytes(batch.Corners.ToArray().AsSpan()).ToArray());
        }

        return [.. bytes];
    }

    private static ParticleBurst Comparable(ParticleBurst burst) => burst with { DormantAt = null, Model = null };

    /// <summary>One frame of B577's playback: the tick, whether it was sought, and the owner whose point it toggles.</summary>
    private readonly record struct PlaybackFrame(int At, bool Seeked, int? Owner, ParticleControlPoint Point)
    {
        /// <summary>Poses the owner's attachment if it was not, unposes it if it was.</summary>
        public void Toggle(FakePosedEntities models)
        {
            if (Owner is { } owner && !models.Numbered.Remove((owner, 3)))
            {
                models.Numbered[(owner, 3)] = Point;
            }
        }
    }

    /// <summary>
    /// B577's fixed pseudo-random playback: several frames a tick, same-tick dispatches, RESET stops, owners posed and
    /// unposed, seeks back and forward, and a clock gone back without a seek flag.
    /// </summary>
    /// <remarks>A fixed linear congruential sequence, so a failure names a reproducible case; drawn in one order, once.</remarks>
    private static (DemoMoments Timeline, List<PlaybackFrame> Frames) Playback()
    {
        uint state = 577;
        int Next(int below)
        {
            state = (state * 1664525u) + 1013904223u;

            return (int)(state >> 8) % below;
        }

        List<SyntheticEffects.Effect> effects = [];
        int[] owners = [Sentry, Sentry + 1, Sentry + 2];

        for (int tick = 100; tick < 1600; tick += Next(25))
        {
            int owner = owners[Next(owners.Length)];
            int flags = Next(4) switch { 0 => 0, 1 => 3, _ => 1 };

            effects.Add(Effect(
                tick,
                "CTEEffectDispatch",
                Number("m_iEffectName", 1),
                Number("m_nHitBox", Next(2) == 0 ? 1 : 3),
                Number("m_fFlags", flags),
                Number("m_nDamageType", Next(2) == 0 ? 4 : 3),
                Number("entindex", owner),
                Number("m_nAttachmentIndex", 3)));
        }

        List<PlaybackFrame> frames = [];
        int at = 90;

        for (int frame = 0; frame < 3000; frame++)
        {
            int roll = Next(100);
            bool seeked = roll < 2;

            at = roll switch
            {
                < 1 => Math.Max(90, at - 1 - Next(400)),
                < 2 => at + 1 + Next(400),
                < 3 => Math.Max(90, at - 1 - Next(30)),
                < 50 => at,
                _ => at + 1,
            };

            int? toggled = Next(20) == 0 ? owners[Next(owners.Length)] : null;

            frames.Add(new PlaybackFrame(
                at, seeked, toggled, ParticleControlPoint.Unoriented(new Vector3(toggled ?? 0, frame, 0f))));
        }

        return (Timeline([.. effects]), frames);
    }

    /// <summary>FNV-1a over every frame's census and counters, so one number records a whole playback.</summary>
    private sealed class Fingerprint
    {
        public ulong Value { get; private set; } = 14695981039346656037ul;

        public void Fold(ParticleEffects particles)
        {
            Fold(string.Join(';', particles.Census()));
            Fold($"{particles.BurstBuilds},{particles.ReplaySteps},{particles.Steps},{particles.Slept}");
        }

        private void Fold(string text)
        {
            foreach (char c in text)
            {
                Value = (Value ^ c) * 1099511628211ul;
            }
        }
    }
}
