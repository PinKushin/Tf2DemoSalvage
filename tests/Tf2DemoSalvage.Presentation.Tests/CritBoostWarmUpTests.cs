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
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void WarmUpCritBoosts_BothGlowsLoaded_BuildsTheDrawnGlowAndDealsTheLoopWithItsScript(bool scripted, int dealt)
    {
        (int, int, int)? warmed = BurstEffects.WarmUpCritBoosts(Glows(), scripted ? Scripts : null, NullLogger.Instance);

        warmed.ShouldBe((1, 1, dealt));
    }

    /// <remarks>
    /// **A throw is logged and passed over** (B909 review): the warm-up runs inside the map load, and a broken glow
    /// definition must not fail the load. The control is the test above, where the same call warms.
    /// </remarks>
    [Test]
    public void WarmUpCritBoosts_ALookupThatThrows_IsLoggedAndReturnsNoResult()
    {
        RecordingLogger log = new();

        (int, int, int)? warmed = BurstEffects.WarmUpCritBoosts(new ThrowingLookup(Glows()), Scripts, log);

        warmed.ShouldBeNull();
        log.Lines.ShouldContain(line => line.Level == LogLevel.Warning && line.Message.Contains("crit", StringComparison.Ordinal));
    }

    private static Dictionary<string, ParticleSystem> Glows() => new(StringComparer.OrdinalIgnoreCase)
    {
        [CritBoostEffects.EffectName(2)] = Glow(CritBoostEffects.EffectName(2)),
        [CritBoostEffects.EffectName(3)] = Glow(CritBoostEffects.EffectName(3)),
    };

    private static ParticleSystem Glow(string name) => new(
        Name: name,
        Emitters: [],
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
