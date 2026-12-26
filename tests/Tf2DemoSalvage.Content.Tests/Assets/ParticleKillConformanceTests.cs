using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>Who ends a particle's life (B557 row 3).</summary>
/// <remarks>
/// Read in the disassembly of the SDK's `particles.lib`: `CParticleCollection::Simulate` (`particles.obj`) runs the
/// emitters and operators and applies the kill list (+0x276c) after an operator that wrote it — and has no age test of
/// its own. In `builtin_particle_ops.obj` exactly six operators write that list: `C_OP_Decay` ("Lifespan Decay"),
/// `C_OP_VelocityDecay`, `C_OP_Cull`, `C_OP_PlaneCull`, `C_OP_ModelCull` and `C_OP_FadeAndKill` ("Alpha Fade and Decay").
/// `C_OP_Decay` kills a particle when <c>lifetime &lt;= curtime − creation</c> or <c>lifetime &lt;= 0</c>. So a
/// particle in a system that declares none of them outlives its lifetime, held until the collection is full.
/// </remarks>
[TestFixture]
public sealed class ParticleKillConformanceTests
{
    private static readonly ParticleControlPoint Origin = ParticleControlPoint.Unoriented(Vector3.Zero);

    [Test]
    public void Step_NoOperatorThatKills_KeepsEveryParticlePastItsLifetime()
    {
        ParticleEffect effect = new(System());

        for (int step = 0; step < 200; step++)
        {
            effect.Step(Origin, seconds: 1f / 66f);
        }

        // 66 a second for 200/66 s with a one-second life: every one born is still there.
        effect.Particles.Count.ShouldBe(200);
    }

    [Test]
    public void Step_LifespanDecay_KillsAParticleAtItsLifetime()
    {
        ParticleEffect effect = new(System("Lifespan Decay"));

        for (int step = 0; step < 200; step++)
        {
            effect.Step(Origin, seconds: 1f / 66f);
        }

        // One second's worth, 66, give or take the step a particle dies on.
        effect.Particles.Count.ShouldBeInRange(65, 67);
    }

    /// <remarks>
    /// `C_OP_ContinuousEmitter::MayCreateMoreParticles` (`0x00067430`, `builtin_particle_emitters.obj`): false when the
    /// context's stopped flag (+0x10) is set or the rate (+0x40) is not above 0; true for a zero duration; otherwise
    /// <c>curtime − dt &lt;= start + duration</c>. So an empty system whose only emitter has rate 0 is finished
    /// (`IsFinished`, particles.h:1119); the control at rate 66 is not, because a zero duration is forever.
    /// </remarks>
    [TestCase(0d, true)]
    [TestCase(66d, false)]
    public void Finished_EmptyWithAContinuousEmitter_IsDecidedByTheRate(double rate, bool expected)
    {
        ParticleSystem system = System() with
        {
            Emitters =
            [
                new ParticleFunction("emit_continuously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["emission_rate"] = new DmxValue(DmxAttributeType.Real, rate),
                }),
            ],
        };

        ParticleEffect effect = new(system);
        effect.Step(Origin, 0f);

        effect.Finished.ShouldBe(expected);
    }

    /// <remarks>
    /// **`CParticleCollection::IsFinished` (particles.obj `0xe3c60`) asks, in order: the first-frame flag (+0x2720 bit 0),
    /// the active particles (+0x38), the dormant flag (+0x68), then each emitter's `MayCreateMoreParticles` (vtable +0xd0)
    /// and each child's `IsFinished`** (read by the coordinator in Ghidra, 2026-10-21). Every check can only answer "not
    /// finished", so the order decides nothing a caller sees; these pin each of the three that were missing or new.
    /// A system with no emitter is the subject: once simulated it is finished, the control.
    /// </remarks>
    [Test]
    public void Finished_BeforeItsFirstSimulate_IsFalseAndAfterItTrue()
    {
        ParticleEffect effect = new(System() with { Emitters = [] });

        bool before = effect.Finished;
        effect.Step(Origin, 0f);

        (before, effect.Finished).ShouldBe((false, true), "`Simulate( 0.0f )` on the first frame clears the flag (particlemgr.cpp:1572-1575)");
    }

    /// <remarks>
    /// **A dormant effect is never finished**: `SetDormant(true)` (`0xe5c60`) stops emission and sets +0x68, which
    /// `IsFinished` reads before the emitters; `SetDormant(false)` starts emission and clears it. So an empty effect whose
    /// owner left the PVS waits, and re-emits when he returns, where reading the emitters alone would have let it go.
    /// </remarks>
    [Test]
    public void Finished_EmptyAndDormant_IsFalseUntilItWakes()
    {
        ParticleEffect effect = new(System() with { Emitters = [] });
        effect.Step(Origin, 0f);

        bool awake = effect.Finished;
        effect.Dormant = true;
        bool dormant = effect.Finished;
        effect.Dormant = false;

        (awake, dormant, effect.Finished).ShouldBe((true, false, true));
    }

    /// <remarks>
    /// B1036: `StopEmission` sets +0x10 of each emitter's context, and `C_OP_ContinuousEmitter::MayCreateMoreParticles` (`0x00067430`) is false
    /// then whatever its duration, so one that emits for ever is finished once stopped and empty, and not while it is dormant.
    /// </remarks>
    [Test]
    public void Finished_AnEndlessEmitterStopped_IsTrueOnceEmpty()
    {
        ParticleEffect effect = new(System() with { Emitters = [new ParticleFunction("emit_continuously", "emit", Empty)] });
        effect.Step(Origin, 0f);
        bool running = effect.Finished;

        effect.Stopped = true;
        bool stopped = effect.Finished;
        effect.Dormant = true;

        (running, stopped, effect.Finished).ShouldBe((false, true, false));
        effect.Empty.ShouldBeTrue("the control: nothing was born in no time");
    }

    /// <remarks>
    /// `C_OP_InstantaneousEmitter::StopEmission` writes 0 to what it owes, which is all its `MayCreateMoreParticles` asks (`[0] > 0`): a burst
    /// stopped before its start time never fires, and its effect is finished.
    /// </remarks>
    [Test]
    public void Finished_ABurstStoppedBeforeItFires_IsTrue()
    {
        ParticleEffect effect = new(System() with
        {
            Emitters = [new ParticleFunction("emit_instantaneously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["num_to_emit"] = new DmxValue(DmxAttributeType.Whole, 5d),
                ["emission_start_time"] = new DmxValue(DmxAttributeType.Real, 1d),
            })],
        });
        effect.Step(Origin, 0.1f);
        bool waiting = effect.Finished;

        effect.Stopped = true;

        (waiting, effect.Finished).ShouldBe((false, true));
        effect.Fade(2f);
        effect.Particles.Count.ShouldBe(0, "past its start time, and none born");
    }

    /// <remarks>
    /// `IsFinished` asks each child in full: a stopped parent with none of its own waits for its child's last particle, and for a child its delay
    /// still holds, whose first-frame flag is set until it is simulated.
    /// </remarks>
    [TestCase(0f, 0.2f, 1.5f)]
    [TestCase(0.5f, 0.2f, 0.4f)]
    public void Finished_AStoppedParentOfAChild_IsTrueOnceTheChildIs(float delay, float before, float after)
    {
        ParticleSystem child = System("Lifespan Decay") with { Name = "child" };
        ParticleSystem parent = System() with { Emitters = [], Children = [new ParticleChild("child", delay)] };
        ParticleEffect effect = new(parent, new Dictionary<string, ParticleSystem>(StringComparer.Ordinal) { ["child"] = child });
        effect.Step(Origin, 0f);
        effect.Step(Origin, before);
        effect.Children[0].Particles.Count.ShouldBe(delay > 0f ? 0 : 13, "the control: 66 a second, or none while it waits");

        effect.Stopped = true;
        bool stopped = effect.Finished;
        effect.Fade(after);

        // The call that ends its delay simulates it not at all (`ParticleChildConformanceTests`); the one after does.
        effect.Fade(0.015f);

        (stopped, effect.Finished).ShouldBe((false, true));
    }

    /// <remarks>Stopped as it is made, it still has its first-frame flag, and is finished after the `Simulate( 0.0f )` that clears it.</remarks>
    [Test]
    public void Finished_StoppedBeforeItsFirstSimulate_IsTrueOnlyAfterIt()
    {
        ParticleEffect effect = new(System()) { Stopped = true };
        bool made = effect.Finished;

        effect.Fade(0f);

        (made, effect.Finished).ShouldBe((false, true));
    }

    /// <remarks>
    /// `emission_rate` unpacks with the default `"100"` (`DmxElementUnpackInit&lt;C_OP_ContinuousEmitter&gt;`, +0x40). A
    /// map's pakfile manifest (B554) can ship a system that leaves it out: it emits 100 a second and is not finished.
    /// </remarks>
    [Test]
    public void Step_AContinuousEmitterDeclaringNoRate_EmitsAHundredASecondAndIsNotFinished()
    {
        ParticleEffect effect = new(System() with
        {
            Emitters = [new ParticleFunction("emit_continuously", "emit", Empty)],
        });

        bool finished = effect.Finished;

        for (int step = 0; step < 66; step++)
        {
            effect.Step(Origin, seconds: 1f / 66f);
        }

        (finished, effect.Particles.Count).ShouldBe((false, 100));
    }

    private static readonly Dictionary<string, DmxValue> Empty = new(StringComparer.Ordinal);

    private static ParticleSystem System(params string[] operators) =>
        new(
            "trail",
            [
                new ParticleFunction("emit_continuously", "emit",
                    new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                    {
                        ["emission_rate"] = new DmxValue(DmxAttributeType.Real, 66d),
                    }),
            ],
            [
                new ParticleFunction("Lifetime Random", "life",
                    new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                    {
                        ["lifetime_min"] = new DmxValue(DmxAttributeType.Real, 1d),
                        ["lifetime_max"] = new DmxValue(DmxAttributeType.Real, 1d),
                    }),
            ],
            [.. Array.ConvertAll(operators, one => new ParticleFunction(one, one, Empty))],
            [],
            [],
            Empty);
}
