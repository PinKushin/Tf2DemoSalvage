using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The level load's run of every precached particle system, so the first frame one is born in compiles nothing (B909).
/// </summary>
/// <remarks>
/// TF2's particle code is native, so a system precached at level load (`PrecacheParticleSystem`,
/// cdll_client_int.cpp:806-810) is ready to run when the first one is born. Ours is compiled on first call: the crit glow's
/// first two frames on `b903_local.dem` spent 28.2 and 18.4 ms of main-thread JIT. These tests say the warm-up births,
/// steps and gathers each precached system, and forks one step list; the JIT it saves is measured in the viewer (RISKS B909).
/// </remarks>
public sealed class ParticleWarmUpTests
{
    private static readonly Dictionary<string, ParticleMaterial> NoMaterials = new(StringComparer.OrdinalIgnoreCase);

    [Test]
    public void WarmUp_APrecachedSystem_IsSteppedEveryWarmUpTick()
    {
        (int warmed, List<ParticleEffects> scenes) = Warm([Emitting.Name], Systems, NoMaterials, NullLogger.Instance);

        warmed.ShouldBe(1);
        scenes[0].BurstSteps(0).ShouldBe(ParticleEffects.WarmUpTicks);
    }

    [Test]
    public void WarmUp_ANameWithNoLoadedSystem_IsSkipped()
    {
        (int warmed, List<ParticleEffects> scenes) = Warm(["not_loaded", Emitting.Name], Systems, NoMaterials, NullLogger.Instance);

        warmed.ShouldBe(1);
        scenes[0].BurstSteps(0).ShouldBe(ParticleEffects.WarmUpTicks);
    }

    /// <remarks>
    /// **A null name is skipped, not thrown on** (B909 review 2): the names are walked outside each system's own catch, so a
    /// null there failed the whole map load. The control: the system after it is warmed.
    /// </remarks>
    [Test]
    public void WarmUp_ANullName_IsSkippedAndTheNextIsWarmed()
    {
        string?[] names = [null, Emitting.Name];

        (int warmed, _) = Warm(names!, Systems, NoMaterials, NullLogger.Instance);

        warmed.ShouldBe(1);
    }

    [Test]
    public void WarmUp_ANameTwiceInEitherCase_IsWarmedOnce()
    {
        (int warmed, _) = Warm([Emitting.Name, Emitting.Name.ToUpperInvariant()], Systems, NoMaterials, NullLogger.Instance);

        warmed.ShouldBe(1);
    }

    /// <remarks>
    /// The warm-up hands its effect to the main view's gather. <see cref="ParticleEffects.Gathered"/> counts effects handed
    /// to the draw, whether or not their material resolves — a control without the material was tried and is gathered too
    /// (B909 review 2) — so this says the gather ran, not what it drew. The material is supplied so the renderer's own build
    /// runs as a drawn system's does. Named for the gather and not for a draw, since a draw is what it cannot tell
    /// apart (B909 retro review).
    /// </remarks>
    [Test]
    public void WarmUp_ASystemWithARendererAndItsMaterial_RunsTheGather()
    {
        Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase) { [Drawn.Name] = Drawn };
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(Drawn)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
        };

        (_, List<ParticleEffects> scenes) = Warm([Drawn.Name], systems, materials, NullLogger.Instance);

        scenes[0].Gathered.ShouldBeGreaterThan(0);
    }

    /// <remarks>
    /// **The forked step is warmed too** (B909 review 2): playback's lane forks a list longer than
    /// <see cref="ParticleEffects.DefaultWorkerThreshold"/> onto the pool, and every per-system scene is one burst on a serial
    /// lane, which never forks. The control: the per-system scene did not fork.
    /// </remarks>
    [Test]
    public void WarmUp_AWarmedSystem_IsAlsoSteppedOnAForkedLane()
    {
        (_, List<ParticleEffects> scenes) = Warm([Emitting.Name], Systems, NoMaterials, NullLogger.Instance);

        scenes.Count.ShouldBe(2);
        scenes[0].Workers.Forks.ShouldBe(0L);
        scenes[1].BurstCount.ShouldBe(ParticleEffects.DefaultWorkerThreshold + 1);
        scenes[1].Workers.Forks.ShouldBeGreaterThan(0L);
    }

    /// <remarks>
    /// **A system that throws is logged and passed over** (B909 review): before the warm-up, a bad or custom `.pcf` system
    /// failed only at its first birth; inside the map load it must not fail the map. Its child lookup throws here, which is
    /// made while the effect is built. The system after it is still warmed — the control.
    /// </remarks>
    [Test]
    public void WarmUp_ASystemThatThrows_IsLoggedAndTheNextIsWarmed()
    {
        ParticleSystem throwing = Emitting with { Name = "test_warm_throws", Children = [new ParticleChild("test_warm_boom", 0f)] };
        ThrowingLookup systems = new(new Dictionary<string, ParticleSystem>(StringComparer.OrdinalIgnoreCase)
        {
            [throwing.Name] = throwing,
            [Emitting.Name] = Emitting,
        });
        RecordingLogger log = new();

        (int warmed, List<ParticleEffects> scenes) = Warm([throwing.Name, Emitting.Name], systems, NoMaterials, log);

        warmed.ShouldBe(1);
        scenes[0].BurstSteps(0).ShouldBe(ParticleEffects.WarmUpTicks);
        log.Lines.ShouldContain(line => line.Level == LogLevel.Warning && line.Message.Contains("'test_warm_throws'", StringComparison.Ordinal));
    }

    /// <remarks>
    /// **The log line's three counts are three different counts** (B909 retro review): the names listed, the loaded
    /// systems among them and the systems warmed. Four names, one with no system, one that throws and one repeated, so
    /// the listed 4, the distinct 3, the found 2 and the warmed 1 all differ; the old line logged the distinct names as
    /// its denominator, which counted the unloaded one.
    /// </remarks>
    [Test]
    public void WarmUp_AnUnloadedNameAndAThrowingSystem_LogsListedFoundAndWarmedApart()
    {
        ParticleSystem throwing =
            Emitting with { Name = "test_warm_throws", Children = [new ParticleChild("test_warm_boom", 0f)] };
        ThrowingLookup systems = new(new Dictionary<string, ParticleSystem>(StringComparer.OrdinalIgnoreCase)
        {
            [throwing.Name] = throwing,
            [Emitting.Name] = Emitting,
        });
        RecordingLogger log = new();

        _ = Warm(["not_loaded", throwing.Name, Emitting.Name, Emitting.Name], systems, NoMaterials, log);

        log.Lines.ShouldContain(line =>
            line.Level == LogLevel.Information
            && line.Message == "warmed 1 of 2 loaded particle systems among 4 precached names");
    }

    /// <remarks>
    /// **A warm-up birth is not playback's** (B909 review): `--measure`'s "particle systems +N" reads
    /// <see cref="ParticleEffect.SystemsBorn"/> and <see cref="ParticleEffect.BirthsBySystem"/>, the instrument that found
    /// B909, and a warmed system counted there reads +0 at its real first birth. Each name is this test's own, and it runs
    /// alone, since the tally is process-wide. The control: the same system stepped outside the warm-up is counted.
    /// </remarks>
    [Test]
    [NonParallelizable]
    public void WarmUp_ABirth_IsNotCountedInBirthsBySystem()
    {
        ParticleSystem warmedOnly = Emitting with { Name = "test_warm_uncounted" };
        ParticleSystem played = Emitting with { Name = "test_warm_counted" };
        Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase) { [warmedOnly.Name] = warmedOnly };
        int bornBefore = ParticleEffect.SystemsBorn;

        (_, List<ParticleEffects> scenes) = Warm([warmedOnly.Name], systems, NoMaterials, NullLogger.Instance);

        int bornAfterWarmUp = ParticleEffect.SystemsBorn;
        ParticleEffects playing = new();
        ParticleBurst burst = new(1, played, new ParticleControlPoint(default, System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitZ), 100);
        playing.Bursts([burst], 1f / 66f, null, 100);
        playing.Bursts([burst], 1f / 66f, null, 101);

        scenes[0].BurstEffect(0)!.Particles.Count.ShouldBeGreaterThan(0, "the warm-up did give birth");
        bornAfterWarmUp.ShouldBe(bornBefore);
        ParticleEffect.BirthsBySystem.ContainsKey(warmedOnly.Name).ShouldBeFalse();
        ParticleEffect.BirthsBySystem.ContainsKey(played.Name).ShouldBeTrue();
    }

    /// <summary>The warm-up, with every scene it ran kept in order: each system's, then the forked one.</summary>
    private static (int Warmed, List<ParticleEffects> Scenes) Warm(
        IReadOnlyList<string> names,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        IReadOnlyDictionary<string, ParticleMaterial> materials,
        ILogger log)
    {
        List<ParticleEffects> scenes = [];
        int warmed = ParticleEffects.WarmUp(names, systems, materials, log, scenes.Add);

        return (warmed, scenes);
    }

    /// <summary>Emits for ever, a particle a tick, so it is never finished inside the warm-up.</summary>
    private static readonly ParticleSystem Emitting = new(
        Name: "test_warm",
        Emitters:
        [
            new ParticleFunction(
                Function: "emit_continuously",
                Name: "emitter",
                Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["emission_rate"] = new(DmxAttributeType.Real, 66d),
                }),
        ],
        Initializers: [],
        Operators: [],
        Renderers: [],
        Children: [],
        Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal));

    /// <summary>The same, drawn: a renderer this project implements.</summary>
    private static readonly ParticleSystem Drawn = Emitting with
    {
        Name = "test_warm_drawn",
        Renderers = [new ParticleFunction("render_animated_sprites", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal))],
    };

    private static readonly Dictionary<string, ParticleSystem> Systems =
        new(StringComparer.OrdinalIgnoreCase) { [Emitting.Name] = Emitting };

    /// <summary>A lookup that throws for one name, as a broken system would while it is built.</summary>
    private sealed class ThrowingLookup(Dictionary<string, ParticleSystem> inner) : IReadOnlyDictionary<string, ParticleSystem>
    {
        public ParticleSystem this[string key] => inner[key];

        public IEnumerable<string> Keys => inner.Keys;

        public IEnumerable<ParticleSystem> Values => inner.Values;

        public int Count => inner.Count;

        public bool ContainsKey(string key) => inner.ContainsKey(key);

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out ParticleSystem value) =>
            key == "test_warm_boom" ? throw new InvalidOperationException("a broken system") : inner.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<string, ParticleSystem>> GetEnumerator() => inner.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
