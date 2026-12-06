using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The level load's run of the crit glow's own path on scratch state, so the first crit start compiles none of it in its
/// frame (B909).
/// </summary>
/// <remarks>
/// After the particle warm-up the glow's first frame on `b903_local.dem` still held 229 methods and 17.0 ms of main-thread
/// tier-0 JIT, all crit-only: `CritBoostEffects`, `CritBoostRun`, `BurstEffects.CritPowerAt`, `EntitySounds.Emit`,
/// `ScriptWaveDeck.Deal`. That frame put the first `crit_power` start at tick 178 for 177. These tests say the warm-up
/// builds the drawn glow and reaches the loop's emit and deal; what it saves is measured in the viewer (RISKS B909).
/// </remarks>
public sealed class CritBoostWarmUpTests
{
    private static readonly Dictionary<string, SoundScriptEntry> Scripts = new(StringComparer.OrdinalIgnoreCase)
    {
        [CritPowerSounds.ScriptName] = new(
            CritPowerSounds.ScriptName, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["crit_power.wav"]),
    };

    /// <remarks>
    /// One glow offered, drawn, so the scratch scene builds its effect once — an undrawn offer is never built, which is how
    /// the first version warmed none of the drawn glow's particle path (B909 review 2). A dealt sound means the loop's
    /// `EntitySounds.Emit` returned it. The control: with no scripts, the glow is still built and nothing is dealt.
    /// The glow takes 3 steps across its offers: a replay step on the first, since the scratch scene has shown no
    /// earlier tick, then played ones; no creation frame, unlike the particle warm-up's systems. The count pins the
    /// loop's bound (B909 retro review 2), not which kind of step ran. It is a literal 3, the loop the viewer
    /// measurements ran, not <see cref="ParticleEffects.WarmUpTicks"/>, which the loop reads: a change to that
    /// constant would move this loop too, and only a literal reddens (lead review).
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void WarmUpCritBoosts_BothGlowsLoaded_BuildsTheDrawnGlowAndDealsTheLoopWithItsScript(bool scripted, int dealt)
    {
        (int Glows, int Built, int Steps, int Particles, int Sounds)? warmed =
            BurstEffects.WarmUpCritBoosts(Glows(), scripted ? Scripts : null, NullLogger.Instance);

        warmed.ShouldNotBeNull();
        (warmed.Value.Glows, warmed.Value.Built, warmed.Value.Steps, warmed.Value.Sounds)
            .ShouldBe((1, 1, 3, dealt));
    }

    /// <remarks>
    /// **A throw is logged and passed over** (B909 review): the warm-up runs inside the map load, and a broken glow
    /// definition must not fail the load. The control is the test above, where the same call warms.
    /// </remarks>
    [Test]
    public void WarmUpCritBoosts_ALookupThatThrows_IsLoggedAndReturnsNoResult()
    {
        RecordingLogger log = new();

        (int, int, int, int, int)? warmed = BurstEffects.WarmUpCritBoosts(new ThrowingLookup(Glows()), Scripts, log);

        warmed.ShouldBeNull();
        log.Lines.ShouldContain(line => line.Level == LogLevel.Warning && line.Message.Contains("crit", StringComparison.Ordinal));
    }

    /// <remarks>
    /// **The warm-up's births are left out of `--measure`'s tally** (B909 retro review), as the particle warm-up's are
    /// (<c>ParticleWarmUpTests.WarmUp_ABirth_IsNotCountedInBirthsBySystem</c>). The boosted player is on team 2, so
    /// the red glow is the one offered. Each glow is filed under its effect name but carries a name of this test's own,
    /// which is what the tally keys on, and the test runs alone since the tally is process-wide. The control is on the
    /// same path: the warm-up's own glow holds particles, so it gave birth, and the tally still lacks it. The blue glow
    /// emits nothing, so a glow holding particles can only be the red one: the absence is checked on the glow offered.
    /// </remarks>
    [Test]
    [NonParallelizable]
    public void WarmUpCritBoosts_AGlowBirth_IsNotCountedInBirthsBySystem()
    {
        const string Red = "test_crit_warm_uncounted_red";
        Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase)
        {
            [CritBoostEffects.EffectName(2)] = Glow(Red),
            [CritBoostEffects.EffectName(3)] = Glow("test_crit_warm_uncounted_blue") with { Emitters = [] },
        };

        (int Glows, int Built, int Steps, int Particles, int Sounds)? warmed =
            BurstEffects.WarmUpCritBoosts(systems, Scripts, NullLogger.Instance);

        warmed.ShouldNotBeNull();
        warmed.Value.Particles.ShouldBeGreaterThan(0, "the warm-up's glow gave birth");
        ParticleEffect.BirthsBySystem.ContainsKey(Red).ShouldBeFalse();
    }

    private static Dictionary<string, ParticleSystem> Glows() => new(StringComparer.OrdinalIgnoreCase)
    {
        [CritBoostEffects.EffectName(2)] = Glow(CritBoostEffects.EffectName(2)),
        [CritBoostEffects.EffectName(3)] = Glow(CritBoostEffects.EffectName(3)),
    };

    /// <summary>A glow that emits about three particles a tick, so a birth does not ride a float edge.</summary>
    private static ParticleSystem Glow(string name) => new(
        Name: name,
        Emitters:
        [
            new ParticleFunction(
                Function: "emit_continuously",
                Name: "emitter",
                Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["emission_rate"] = new(DmxAttributeType.Real, 200d),
                }),
        ],
        Initializers: [],
        Operators: [],
        Renderers: [],
        Children: [],
        Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal));

    /// <summary>A lookup that throws on every read, as a broken definition would while it is asked for.</summary>
    private sealed class ThrowingLookup(Dictionary<string, ParticleSystem> inner) : IReadOnlyDictionary<string, ParticleSystem>
    {
        public ParticleSystem this[string key] => throw new InvalidOperationException("a broken system");

        public IEnumerable<string> Keys => inner.Keys;

        public IEnumerable<ParticleSystem> Values => inner.Values;

        public int Count => inner.Count;

        public bool ContainsKey(string key) => throw new InvalidOperationException("a broken system");

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out ParticleSystem value) =>
            throw new InvalidOperationException("a broken system");

        public IEnumerator<KeyValuePair<string, ParticleSystem>> GetEnumerator() => inner.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
