using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A rocket's trail through the effect the viewer runs, on the install's own `rockettrail` (B490-B496).</summary>
/// <remarks>
/// **The output-level half of the particle follow-ups.** The chain is `MainForm`'s: the rocket's frame from
/// <see cref="AngleVectors"/>, <see cref="ParticleEffects.Bursts"/> with the install's own `rockettrail` as
/// <see cref="MapAssets"/> loads it, and
/// <see cref="ParticleEffects.Build(Vector3, Vector3, Vector3, IReadOnlyDictionary{string, ParticleMaterial}, CollationView)"/>.
///
/// **The rocket is written down, not read from a recording** (D213): z1800's entity 573, a `CTFProjectile_Rocket`, as
/// `moment-dump z1800 17318 573` printed it on 2026-10-11 — the only things this test takes from it are where it is,
/// which way it points and what class it is. The installed `rockettrail` declares `initial_particles 1` and
/// `emission_rate 150` (measured through this test, 2026-10-04 — not the 128 older notes quote); one tick is 0.015 s,
/// one sub-step.
/// </remarks>
public sealed class RocketTrailOutputTests
{
    private const int Rocket = 573;

    private const int FirstTick = 17318;

    /// <summary>z1800's tick: 66.67 a second.</summary>
    private const float IntervalPerTick = 0.015f;

    /// <remarks>
    /// **The first tick draws the initial puff alone; the next adds two.** The trail's creation frame is
    /// `Simulate( 0.0f )` — `ProcessPSystem` on the first-frame flag (particlemgr.cpp:1572-1575, set at construction,
    /// particles_new.cpp:53; the older binding the same, :135 and :1977-1980), read from published source — and
    /// `CParticleCollection::Simulate` runs `SimulateFirstFrame` and then stops at its `dt >= 1e-22` test (particles.obj,
    /// disassembly): the initial particle, born at 0 inside `rockettrail`'s 1.2-unit sphere, and nothing emitted (B557 row 6).
    /// **The expectation this replaced was our older model's**, which stepped the creation frame: "three puffs where it
    /// drew two" is that model, not the engine. The second tick is the first simulated one: the emitter adds
    /// `floor( 0.015 · 150 )` = 2, dated half and whole way through the step (B470). Six corners per particle drawn.
    /// </remarks>
    [Test]
    public void Bursts_ARocketsFirstTick_DrawsItsInitialPuffOnTheRocket()
    {
        MapAssets assets = MapCache.Load();
        ParticleSystem trail = assets.ParticleSystemsByName["rockettrail"];

        SceneProp rocket = new(
            EntityIndex: Rocket,
            ModelPath: "models/weapons/w_models/w_rocket.mdl",
            Kind: SceneModelKind.Studio,
            Pose: new ScenePose { X = -921f, Y = -1549f, Z = 91f, Pitch = 5.714286f, Yaw = 85.71429f },
            ClassName: "CTFProjectile_Rocket");

        ParticleControlPoint here = Frame(rocket);
        ParticleEffects effects = new();
        ParticleBurst made = new(Rocket, trail, here, FirstTick);

        // Playback arrives from the tick before, with the rocket not yet alive; a first call from nowhere is a seek.
        effects.Bursts([], IntervalPerTick, assets.ParticleSystemsByName, FirstTick - 1);
        effects.Bursts([made], IntervalPerTick, assets.ParticleSystemsByName, FirstTick);

        ParticleStore puffs = effects.BurstParticles(Rocket).ShouldNotBeNull();

        (puffs.Count, puffs.AgeOf(0)).ShouldBe((1, 0f), "the creation frame: the initial particle, nothing simulated");
        Vector3.Distance(puffs.PositionOf(0), here.At).ShouldBeLessThan(2f, "inside the 1.2-unit sphere");

        effects.Bursts([made], IntervalPerTick, assets.ParticleSystemsByName, FirstTick + 1);

        puffs.Count.ShouldBe(3, "one initial particle and two emitted on the first simulated tick");
        Enumerable.Range(0, puffs.Count).Select(puffs.AgeOf).ShouldBe([0.015f, 0.0075f, 0f], "born at 0, then spread across the step");
        Vector3.Distance(puffs.PositionOf(0), here.At).ShouldBeLessThan(2f, "inside the 1.2-unit sphere, one step on");

        Vector3 eye = here.At + new Vector3(-200f, 0f, 0f);
        IReadOnlyList<ParticleBatch> batches = effects.Build(eye, -Vector3.UnitY, Vector3.UnitZ, assets.ParticleMaterials);

        batches.Sum(batch => batch.Corners.Count).ShouldBeGreaterThanOrEqualTo(18, "the trail's three puffs reach the renderer");
    }

    /// <summary>
    /// B1025: every system a projectile's class names is one the install declares, but a thrown bread's, which no file TF2 ships declares,
    /// so TF2 draws none for it either.
    /// </summary>
    [Test]
    public void Systems_EveryNameAProjectileCanAskFor_IsDeclaredByTheInstallButTheThrowables()
    {
        IReadOnlyDictionary<string, ParticleSystem> declared = MapCache.Load().ParticleSystemsByName;

        declared.ContainsKey("trail_basic_red").ShouldBeFalse("the control: a name no file declares is missing");
        ProjectileTrails.Systems.Where(name => !declared.ContainsKey(name)).ShouldBeEmpty();
    }

    /// <summary>
    /// B1025, D270: a seek knows where a projectile was for <see cref="FramePresenter.ShotTicks"/> before its landing, so a trail whose
    /// particle lives longer would lose its far end.
    /// </summary>
    /// <remarks>
    /// Three have no bound here, since `Remap Initial Scalar` writes their lives: the Air Strike's line, 4 s down to 2, and the Pomson's and
    /// its crit's (B1032), less than one. An orb's one particle lives 999,999 s and is locked to the orb.
    /// </remarks>
    [Test]
    public void Systems_TheLongestAnyTrailsParticleLives_IsKeptByASeek()
    {
        const float Kept = FramePresenter.ShotTicks * IntervalPerTick;
        IReadOnlyDictionary<string, ParticleSystem> declared = MapCache.Load().ParticleSystemsByName;
        List<(string Name, double Lives)> lives =
            [.. ProjectileTrails.Systems.Select(name => (name, ParticleEffect.LongestParticle(declared[name], declared)))];

        lives.ShouldContain(("stunballtrail_red", 3d), "the control: the lives are read");
        lives.Where(static one => one.Lives > Kept).Select(static one => one.Name).ShouldBe(
        [
            "rockettrail_airstrike_line", "drg_pomson_projectile", "dxhr_lightningball_parent_red", "dxhr_lightningball_parent_blue",
            "spell_lightningball_parent_red", "spell_lightningball_parent_blue", "drg_pomson_projectile_crit",
        ]);
        Remapped("rockettrail_airstrike_line").ShouldBe(4d);
        Remapped("drg_pomson_projectile").ShouldBe(0.7d, 0.0001d);
        Remapped("drg_pomson_projectile_crit").ShouldBe(0.7d, 0.0001d);
        Kept.ShouldBeGreaterThan(4f);

        // The longest life a remap writes, in the system or what it is the parent of.
        double Remapped(string name) => Family(declared[name]).SelectMany(static system => system.Initializers)
            .Where(static one => one.Function == "Remap Initial Scalar" && one.Number("output field", 3d) is 1d)
            .Max(static one => Math.Max(one.Number("output minimum", 0d), one.Number("output maximum", 0d)));

        IEnumerable<ParticleSystem> Family(ParticleSystem system) => system.Children.SelectMany(child => Family(declared[child.Name])).Prepend(system);
    }

    /// <summary>The rocket's own frame, as `MainForm` builds it for `PATTACH_POINT_FOLLOW`.</summary>
    private static ParticleControlPoint Frame(SceneProp rocket)
    {
        (float fx, float fy, float fz) = AngleVectors.Forward(rocket.Pose.Pitch, rocket.Pose.Yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(rocket.Pose.Pitch, rocket.Pose.Yaw, rocket.Pose.Roll);
        (float ux, float uy, float uz) = AngleVectors.Up(rocket.Pose.Pitch, rocket.Pose.Yaw, rocket.Pose.Roll);

        return new ParticleControlPoint(
            new Vector3(rocket.Pose.X, rocket.Pose.Y, rocket.Pose.Z),
            new Vector3(fx, fy, fz),
            new Vector3(rx, ry, rz),
            new Vector3(ux, uy, uz));
    }
}
