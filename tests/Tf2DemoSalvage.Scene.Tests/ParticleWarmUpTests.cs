using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The level load's run of every precached particle system, so the first frame one is born in compiles nothing (B909).
/// </summary>
/// <remarks>
/// TF2's particle code is native, so a system precached at level load (`PrecacheParticleSystem`,
/// cdll_client_int.cpp:806-810) is ready to run when the first one is born. Ours is compiled on first call: the crit glow's
/// first two frames on `b903_local.dem` spent 28.2 and 18.4 ms of main-thread JIT. These tests say the warm-up runs each
/// precached system through the same step and draw a frame does; the JIT it saves is measured in the viewer (RISKS B909).
/// </remarks>
public sealed class ParticleWarmUpTests
{
    [Test]
    public void WarmUp_APrecachedSystem_IsSteppedEveryWarmUpTick()
    {
        ParticleEffects warmed = ParticleEffects.WarmUp([Emitting.Name], Systems, new Dictionary<string, ParticleMaterial>());

        warmed.BurstSteps(0).ShouldBe(ParticleEffects.WarmUpTicks);
    }

    [Test]
    public void WarmUp_ANameWithNoLoadedSystem_IsSkipped()
    {
        ParticleEffects warmed = ParticleEffects.WarmUp(
            ["not_loaded", Emitting.Name], Systems, new Dictionary<string, ParticleMaterial>());

        warmed.BurstCount.ShouldBe(1);
        warmed.BurstSteps(1).ShouldBe(ParticleEffects.WarmUpTicks);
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

    private static readonly Dictionary<string, ParticleSystem> Systems =
        new(StringComparer.OrdinalIgnoreCase) { [Emitting.Name] = Emitting };
}
