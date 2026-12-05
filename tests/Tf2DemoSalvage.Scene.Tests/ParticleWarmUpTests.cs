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
/// steps and gathers each precached system; the JIT it saves is measured in the viewer (RISKS B909).
/// </remarks>
public sealed class ParticleWarmUpTests
{
    private static readonly Dictionary<string, ParticleMaterial> NoMaterials = new(StringComparer.OrdinalIgnoreCase);

    [Test]
    public void WarmUp_APrecachedSystem_IsSteppedEveryWarmUpTick()
    {
        IReadOnlyList<ParticleEffects> warmed = ParticleEffects.WarmUp([Emitting.Name], Systems, NoMaterials, NullLogger.Instance);

        warmed.ShouldHaveSingleItem().BurstSteps(0).ShouldBe(ParticleEffects.WarmUpTicks);
    }

    [Test]
    public void WarmUp_ANameWithNoLoadedSystem_IsSkipped()
    {
        IReadOnlyList<ParticleEffects> warmed = ParticleEffects.WarmUp(
            ["not_loaded", Emitting.Name], Systems, NoMaterials, NullLogger.Instance);

        warmed.ShouldHaveSingleItem().BurstSteps(0).ShouldBe(ParticleEffects.WarmUpTicks);
    }

    [Test]
    public void WarmUp_ANameTwiceInEitherCase_IsWarmedOnce()
    {
        IReadOnlyList<ParticleEffects> warmed = ParticleEffects.WarmUp(
            [Emitting.Name, Emitting.Name.ToUpperInvariant()], Systems, NoMaterials, NullLogger.Instance);

        warmed.Count.ShouldBe(1);
    }

    /// <remarks>The control: the same system with no material is gathered too, so the material is what the draw reads.</remarks>
    [Test]
    public void WarmUp_ASystemWithARendererAndItsMaterial_IsGathered()
    {
        Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase) { [Drawn.Name] = Drawn };
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(Drawn)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
        };

        ParticleEffects warmed = ParticleEffects.WarmUp([Drawn.Name], systems, materials, NullLogger.Instance).ShouldHaveSingleItem();

        warmed.Gathered.ShouldBeGreaterThan(0);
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

        IReadOnlyList<ParticleEffects> warmed = ParticleEffects.WarmUp([throwing.Name, Emitting.Name], systems, NoMaterials, log);

        warmed.ShouldHaveSingleItem().BurstSteps(0).ShouldBe(ParticleEffects.WarmUpTicks);
        log.Lines.ShouldContain(line => line.Level == LogLevel.Warning && line.Message.Contains("'test_warm_throws'", StringComparison.Ordinal));
    }

    /// <remarks>
    /// **A warm-up birth is not playback's** (B909 review): `--measure`'s "particle systems +N" reads
    /// <see cref="ParticleEffect.BirthsBySystem"/>, the instrument that found B909, and a warmed system counted there reads +0
    /// at its real first birth. Each name is this test's own, since the tally is process-wide. The control: the same system
    /// stepped outside the warm-up is counted.
    /// </remarks>
    [Test]
    public void WarmUp_ABirth_IsNotCountedInBirthsBySystem()
    {
        ParticleSystem warmedOnly = Emitting with { Name = "test_warm_uncounted" };
        ParticleSystem played = Emitting with { Name = "test_warm_counted" };
        Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase) { [warmedOnly.Name] = warmedOnly };

        ParticleEffects warmed = ParticleEffects.WarmUp([warmedOnly.Name], systems, NoMaterials, NullLogger.Instance).ShouldHaveSingleItem();

        ParticleEffects playing = new();
        ParticleBurst burst = new(1, played, new ParticleControlPoint(default, System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitZ), 100);
        playing.Bursts([burst], 1f / 66f, null, 100);
        playing.Bursts([burst], 1f / 66f, null, 101);

        warmed.BurstEffect(0)!.Particles.Count.ShouldBeGreaterThan(0, "the warm-up did give birth");
        ParticleEffect.BirthsBySystem.ContainsKey(warmedOnly.Name).ShouldBeFalse();
        ParticleEffect.BirthsBySystem.ContainsKey(played.Name).ShouldBeTrue();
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
