using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A one-shot effect at a point, which is what an explosion is (B415).</summary>
/// <remarks>
/// **A burst has a different lifetime from a trail and that is the whole reason it needs its own path.** Every
/// effect `ParticleEffects` held until now is owned by a live entity: it exists while the rocket does and stops
/// emitting when the rocket is gone. A blast has no entity at all — it happens at a tick and then runs on its own
/// for as long as its system says.
///
/// **And a viewer can scrub.** The engine never replays anything; a demo player must, so a burst's particles have
/// to be a function of how many ticks have passed since it fired rather than of how many times `Update` happened
/// to be called. That is the same rule `PlayerGibs` follows for a different reason
/// (`docs/memory/determinism-does-not-require-flattening-a-draw.md`), and the same rebuild-and-replay
/// `CorpsePhysics` does on a backward seek.
/// </remarks>
public sealed class ParticleBurstTests
{
    /// <summary>Ticks per second, as a demo runs.</summary>
    private const float Interval = 1f / 66f;

    [Test]
    public void Bursts_ABurstWithAModel_BearsItsParticlesOnTheBoxesWhereThePointWasThen()
    {
        // The boxes are posed for the tick being shown; a catch-up step to an earlier tick takes them where the
        // point stood then, as the engine met the entity there.
        ParticleSystem system = new(
            "on_model",
            [
                new ParticleFunction(
                    "emit_instantaneously",
                    "emit_instantaneously",
                    new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                    {
                        ["num_to_emit"] = new DmxValue(DmxAttributeType.Whole, Number: 4d),
                    }),
            ],
            [new ParticleFunction(PositionOnModel.Named, PositionOnModel.Named, new Dictionary<string, DmxValue>(StringComparer.Ordinal))],
            [],
            [],
            [],
            new Dictionary<string, DmxValue>(StringComparer.Ordinal));

        Vector3 now = new(1000f, 0f, 0f);
        Vector3 then = new(400f, 0f, 0f);
        ModelHitbox box = ModelHitbox.At(Vector3.Zero, new Vector3(10f, 10f, 10f), now);

        ParticleBurst burst = new(
            Key: 5,
            system,
            ParticleControlPoint.Unoriented(now),
            Tick: 100,
            History: _ => (ParticleControlPoint.Unoriented(then), null))
        {
            Model = () => ([box], now),
        };

        ParticleEffects effects = new();

        effects.Bursts([burst], Interval, null, tick: 110);

        ParticleStore particles = effects.BurstEffect(5).ShouldNotBeNull().Particles;

        particles.Count.ShouldBe(4);
        Enumerable.Range(0, 4).Select(particles.PositionOf).ShouldAllBe(at => at.X >= 400f && at.X <= 410f);
    }

    [Test]
    public void Bursts_AtTheTickItFired_HasNotBeenSteppedYet()
    {
        ParticleEffects effects = new();

        effects.Bursts([Burst(key: 1, tick: 100)], Interval, null, tick: 100);

        effects.BurstCount.ShouldBe(1);
        effects.BurstSteps(1).ShouldBe(0, "a blast on the tick it fired has had no time pass");
    }

    /// <remarks>
    /// **The count of steps is the tick difference, not the number of calls.** A viewer that renders at 300 frames
    /// a second calls this five times per tick, and a burst stepped per call would run five times too fast — which
    /// is exactly the fault B375 found in the rocket trail.
    /// </remarks>
    [Test]
    public void Bursts_AskedRepeatedlyAtOneTick_StepOnlyOnce()
    {
        ParticleEffects effects = new();

        for (int call = 0; call < 5; call++)
        {
            effects.Bursts([Burst(key: 1, tick: 100)], Interval, null, tick: 110);
        }

        effects.BurstSteps(1).ShouldBe(10, "ten ticks passed, however many frames were drawn");
    }

    /// <remarks>
    /// **A burst met mid-life catches up rather than starting fresh.** A viewer seeking into the middle of an
    /// explosion must see it half-finished, not beginning — the same replay the rocket trail does from its
    /// projectile's start position.
    /// </remarks>
    [Test]
    public void Bursts_MetPartWayThrough_CatchUpToWhereTheyShouldBe()
    {
        ParticleEffects effects = new();

        effects.Bursts([Burst(key: 1, tick: 100)], Interval, null, tick: 140);

        effects.BurstSteps(1).ShouldBe(40);
    }

    /// <remarks>
    /// **A backward seek rebuilds.** Stepping is one-way, so a burst that has run forty ticks cannot be asked for
    /// its state at ten by stepping again; it is thrown away and replayed. Without this a scrub backwards shows
    /// every explosion further through its life than it should be, which looks like the effects are too short.
    /// </remarks>
    [Test]
    public void Bursts_AfterSeekingBackwards_AreReplayedFromTheirOwnTick()
    {
        ParticleEffects effects = new();

        effects.Bursts([Burst(key: 1, tick: 100)], Interval, null, tick: 140);
        effects.Bursts([Burst(key: 1, tick: 100)], Interval, null, tick: 110);

        effects.BurstSteps(1).ShouldBe(10, "ten ticks after it fired, however it was reached");
    }

    /// <remarks>
    /// **Two blasts are two bursts, keyed apart.** They share a definition and a tick and differ only in where
    /// they happened, so a key that collapsed them would draw one explosion for two rockets.
    /// </remarks>
    [Test]
    public void Bursts_TwoBlastsOnOneTick_AreTwoEffects()
    {
        ParticleEffects effects = new();

        effects.Bursts(
            [Burst(key: 1, tick: 100), Burst(key: 2, tick: 100, x: 512f)], Interval, null, tick: 100);

        effects.BurstCount.ShouldBe(2);
    }

    /// <remarks>
    /// **A burst that is no longer offered keeps running until it is empty**, rather than vanishing the moment the
    /// caller's window moves past it. The same rule a rocket's trail follows when the rocket explodes: cutting the
    /// effect at the source is the opposite of what an explosion looks like.
    /// </remarks>
    /// <remarks>
    /// **With particles in it** (2026-10-17): this used an effect that emits nothing, which was kept only because an
    /// unoffered effect was frozen rather than run; now that it runs, an empty one is rightly gone.
    /// </remarks>
    [Test]
    public void Bursts_NoLongerOffered_KeepRunningUntilEmpty()
    {
        ParticleEffects effects = new();
        ParticleBurst blast = new(
            1, Beam, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100);

        for (int tick = 100; tick <= 105; tick++)
        {
            effects.Bursts([blast], Interval, null, tick);
        }

        effects.Bursts([], Interval, null, tick: 106);
        int atEnd = effects.BurstParticles(1)!.Count;
        // Born from tick 100 to 105, each living 33 ticks: by 136 the first are gone and none has replaced them.
        effects.Bursts([], Interval, null, tick: 136);
        int later = effects.BurstParticles(1)!.Count;

        effects.BurstCount.ShouldBe(1, "a blast does not stop because the window moved past it");

        // It RUNS, it is not held: a frozen effect keeps every particle, a stopped one only loses them.
        atEnd.ShouldBeGreaterThan(0, "the control: it had particles when the offer ended");
        later.ShouldBeLessThan(atEnd, "no particle is born after the offer ends, and the live ones age out");
    }

    /// <remarks>
    /// **An econ item's effect ends at once** (B69): every way it stops — a state change, the item's dormancy, its
    /// <c>Release</c> — is <c>StopParticlesNamed( name, true )</c> or <c>StopParticlesWithNameAndAttachment( …, true )</c>,
    /// whose <c>bForceRemoveInstantly</c> is <c>StopEmission( false, bRemoveAllParticles = true )</c>
    /// (econ_entity.cpp:946-1001, :1695-1720; particle_property.cpp:359-422). The control is the same blast without the
    /// flag, which keeps running.
    /// </remarks>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Bursts_RemovedWhenUnofferedAndNoLongerOffered_AreGoneAtOnce(bool removed, int left)
    {
        ParticleEffects effects = new();
        ParticleBurst blast = new(
            1, Beam, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100)
        {
            RemovedWhenUnoffered = removed,
        };

        for (int tick = 100; tick <= 105; tick++)
        {
            effects.Bursts([blast], Interval, null, tick);
        }

        effects.BurstParticles(1)!.Count.ShouldBeGreaterThan(0, "the precondition: it had particles while offered");

        effects.Bursts([], Interval, null, tick: 106);

        effects.BurstCount.ShouldBe(left);
    }

    /// <remarks>
    /// **A released effect fades unless it is asleep** (B69): an owner's <c>StopEmission( NULL, false, true )</c> — its
    /// <c>Release</c> or its particle property's destructor (econ_entity.cpp:946-989, particle_property.cpp:69-74, :251-281)
    /// — removes an effect at or past <c>m_flNextSleepTime</c> and only stops the rest emitting. Drawn to 105 and released
    /// at 106 it runs on unoffered; drawn to 110, undrawn past its 0.15 s no-draw time and released at 200, it is gone.
    /// </remarks>
    [TestCase(106, 1)]
    [TestCase(200, 0)]
    public void Bursts_ReleasedByTheirOwner_FadeUnlessAsleep(int released, int left)
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(1, Sleepy(Beam), Origin, 100) { RemovedWhenUnoffered = true };

        for (int tick = 100; tick < released; tick++)
        {
            effects.Bursts([tick <= 110 ? beam : beam with { Undrawn = true }], Interval, null, tick);
        }

        effects.Bursts(
            [beam with { Undrawn = true, Released = true, StopTick = released, RemovedWhenUnoffered = false }],
            Interval,
            null,
            released);
        effects.Bursts([], Interval, null, released + 1);

        effects.BurstCount.ShouldBe(left);
    }

    /// <remarks>
    /// **Further control points are set on the effect as each frame offers them** — an econ item's 1..6
    /// (<c>AddControlPoint</c>, econ_entity.cpp:1762-1770; B69): built, then moved.
    /// </remarks>
    [Test]
    public void Bursts_WithFurtherPoints_SetThemOnTheEffectEachFrame()
    {
        ParticleEffects effects = new();
        ParticleControlPoint origin = new(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        ParticleControlPoint first = origin with { At = new Vector3(1f, 2f, 3f) };
        ParticleControlPoint moved = origin with { At = new Vector3(4f, 5f, 6f) };

        effects.Bursts([new ParticleBurst(1, Beam, origin, 100) { Points = [(3, first)] }], Interval, null, tick: 100);
        effects.BurstEffect(1)!.ControlPoint(3).At.ShouldBe(first.At);

        effects.Bursts([new ParticleBurst(1, Beam, origin, 100) { Points = [(3, moved)] }], Interval, null, tick: 101);
        effects.BurstEffect(1)!.ControlPoint(3).At.ShouldBe(moved.At);
    }

    /// <remarks>
    /// **Offered again after a gap, it continues — one effect, not a second built from its start** (review): a heal beam
    /// across a moment its patient was not posed. Counted where a burst is built.
    /// </remarks>
    [Test]
    public void Bursts_OfferedAgainAfterAGap_ContinueRatherThanRebuild()
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(
            1, Beam, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100);

        for (int tick = 100; tick <= 105; tick++)
        {
            effects.Bursts([beam], Interval, null, tick);
        }

        effects.Bursts([], Interval, null, tick: 106);
        effects.Bursts([beam], Interval, null, tick: 107);

        effects.BurstBuilds.ShouldBe(1);
        effects.BurstCount.ShouldBe(1);
    }

    /// <remarks>
    /// **A finished effect is gone, and playing never makes it again** — `CParticleMgr` removes an effect once
    /// `IsFinished` (particles.h:1119), and only a new dispatch creates one. An entity's dispatch with no stop is offered
    /// for the rest of the demo, so when its owner was unposed for a frame and posed again, every finished rocket-jump
    /// smoke that player ever made was replayed from its own tick: 90 bursts, 23,559 steps, a 248 ms frame on f12, every
    /// few seconds (finding 84). **A seek still rebuilds**, which is our addition (D221) — the control.
    /// </remarks>
    [Test]
    public void Bursts_FinishedThenOfferedAgainWhilePlaying_AreNeverBuiltAgain()
    {
        ParticleEffects effects = new();
        ParticleSystem once = Beam with
        {
            Name = "test_once",
            Emitters = [new ParticleFunction("emit_instantaneously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["num_to_emit"] = new(DmxAttributeType.Whole, 1d),
            })],
        };
        ParticleBurst puff = new(1, once, Origin, 100);

        for (int tick = 100; tick <= 200; tick++)
        {
            effects.Bursts([puff], Interval, null, tick);
        }

        // The precondition: it ran out on its own, and an unoffered finished effect is let go.
        effects.BurstParticles(1)!.Count.ShouldBe(0, "one particle of 33 ticks is long gone by tick 200");
        effects.Bursts([], Interval, null, tick: 201);
        effects.BurstCount.ShouldBe(0);

        for (int tick = 202; tick <= 210; tick++)
        {
            effects.Bursts([puff], Interval, null, tick);
        }

        effects.BurstBuilds.ShouldBe(1, "played frames never rebuild what finished");
        effects.ReplaySteps.ShouldBe(0, "and nothing was replayed");

        effects.Bursts([puff], Interval, null, tick: 150, seeked: true);
        effects.BurstBuilds.ShouldBe(2, "the control: a seek still rebuilds it");
    }

    /// <remarks>
    /// **What playing will never touch again, asked by the caller before it builds an offer** (finding 86): `ProcessPSystem`
    /// sets the remove flag once `IsFinished` (particlemgr.cpp:1581-1584), so the engine spends nothing more on it, where
    /// the caller re-offered every finished stopless dispatch of the demo every frame — 1,169 a frame at tick 90000 on f12.
    /// Gone while finished and offered, gone once retired, and not gone after a seek rebuilt it — the control.
    /// </remarks>
    [Test]
    public void IsGone_AFinishedBurstWhilePlaying_IsTrueUntilASeekRebuildsIt()
    {
        ParticleEffects effects = new();
        ParticleBurst done = Finished(key: 1, tick: 100);

        ParticleBurst running = Burst(key: 2, tick: 100);

        effects.IsGone(1).ShouldBeFalse("never offered: nothing is known of it");
        effects.Bursts([done, running], Interval, null, tick: 100);
        effects.Bursts([done, running], Interval, null, tick: 101);
        effects.IsGone(1).ShouldBeTrue("finished and still offered");
        effects.IsGone(2).ShouldBeFalse("the control: a running burst");
        effects.Bursts([running], Interval, null, tick: 102);
        effects.IsGone(1).ShouldBeTrue("retired as spent");
        effects.Bursts([running], Interval, null, tick: 100, seeked: true);
        effects.IsGone(1).ShouldBeFalse("a seek forgets what was spent");
    }

    /// <remarks>
    /// B1036: an endless trail stopped at tick 110 and offered on is gone as its last particle dies, a seek's replay of it the same. A
    /// particle lives 33 ticks, so the last is dead by 144.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void IsGone_AnEndlessBurstStoppedAndStillOffered_IsTrueOnceItsParticlesAreDead(bool sought)
    {
        ParticleEffects effects = new();
        ParticleSystem endless = Beam with
        {
            Name = "test_endless",
            Emitters = [new ParticleFunction("emit_continuously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["emission_rate"] = new(DmxAttributeType.Real, 20d),
            })],
        };
        ParticleBurst trail = new ParticleBurst(1, endless, Origin, 100) with { StopTick = 110 };

        for (int tick = sought ? 111 : 100; tick <= 111; tick++)
        {
            effects.Bursts([trail], Interval, null, tick, seeked: sought);
        }

        (effects.IsGone(1), effects.BurstParticles(1)!.Count > 0).ShouldBe((false, true), "the control: stopped, its particles live on");

        for (int tick = 112; tick <= 180; tick++)
        {
            effects.Bursts([trail], Interval, null, tick);
        }

        effects.IsGone(1).ShouldBeTrue();
        int steps = effects.BurstSteps(1);
        effects.Bursts([trail], Interval, null, tick: 181);
        effects.BurstSteps(1).ShouldBe(steps, "and stepped no more");
    }

    /// <remarks>
    /// **A dormant owner's empty effect is not gone** (finding 86, review item 1): `IsFinished` (`0xe3c60`) answers false
    /// while the dormant flag `SetDormant` writes is set, so the engine keeps it and `SetDormant(false)` re-emits it. Here
    /// one particle of 33 ticks is emitted at tick 100, and the owner is dormant over ticks 110–200, so the effect is empty
    /// and dormant by tick 180. Not gone then, and still stepped a tick at a time, so the wake reaches the effect itself.
    /// Before this fix it became the finished marker at tick 133, inside the dormancy, and was never stepped again.
    /// </remarks>
    [Test]
    public void IsGone_AnEmptyBurstWhoseOwnerIsDormant_IsFalseAndItIsStillStepped()
    {
        ParticleEffects effects = new();
        ParticleSystem once = Beam with
        {
            Name = "test_once",
            Emitters = [new ParticleFunction("emit_instantaneously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["num_to_emit"] = new(DmxAttributeType.Whole, 1d),
            })],
        };
        ParticleBurst puff = new ParticleBurst(1, once, Origin, 100) with { DormantAt = static at => at is >= 110 and <= 200 };

        for (int tick = 100; tick <= 180; tick++)
        {
            effects.Bursts([puff], Interval, null, tick);
        }

        effects.BurstParticles(1)!.Count.ShouldBe(0, "the precondition: its one particle is gone");
        bool gone = effects.IsGone(1);
        int steps = effects.BurstSteps(1);

        for (int tick = 181; tick <= 190; tick++)
        {
            effects.Bursts([puff], Interval, null, tick);
        }

        // Still the effect and still stepped, so the wake's `StartEmission` reaches it; as a finished marker it was frozen.
        (gone, effects.BurstSteps(1) - steps).ShouldBe((false, 10));
    }

    /// <remarks>
    /// **Cut short by the offer is not finished** (Fable review, item 1). An unoffered burst is faded as if `StopEmission`
    /// had run, but for a stopless dispatch whose owner was unposed the engine never stopped it. Here a two-second emitter,
    /// half a second old, is unoffered for a second: faded empty and retired. Offered again at 1.5 s, inside its life, it is
    /// replayed from its own tick, as before finding 84, and is emitting: the engine shows its last half second of emission.
    /// </remarks>
    [Test]
    public void Bursts_CutShortByTheOfferAndOfferedAgainInsideTheirLife_AreBuiltFromTheirOwnTick()
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(1, Timed, Origin, 100);

        for (int tick = 100; tick <= 210; tick++)
        {
            effects.Bursts(tick is > 133 and < 200 ? [] : [beam], Interval, null, tick);

            if (tick == 199)
            {
                effects.BurstCount.ShouldBe(0, "the precondition: faded empty and retired");
            }
        }

        effects.BurstBuilds.ShouldBe(2);
        effects.BurstSteps(1).ShouldBe(110, "replayed from tick 100 to 200, then a step a frame to 210");
        effects.BurstParticles(1)!.Count.ShouldBeGreaterThan(0, "1.6 s into a 2 s emission");
    }

    /// <remarks>
    /// **An effect past its definition's whole life is not built by playing** — it would have finished, and the engine
    /// never re-creates a finished effect (`IsFinished`, particles.h:1119). A player out of view at the seek, posed eight
    /// seconds later, had every past rocket-jump smoke replayed from its own tick in one frame: 90 bursts, all long
    /// finished, 23,559 steps, 248 ms on f12 (finding 84). Here: one particle of half a second from an instantaneous
    /// emitter, and the default eight-second sleep, so 8.5 s of life; met 900 ticks (13.6 s) after it fired.
    /// </remarks>
    [Test]
    public void Bursts_PastTheirWholeLifeWhenTheirOwnerAppears_AreNotBuilt()
    {
        ParticleEffects effects = new();
        ParticleBurst old = new(1, Once, Origin, 100);

        effects.Bursts([old with { Undrawn = true }], Interval, null, tick: 1000, seeked: true);

        for (int tick = 1001; tick <= 1010; tick++)
        {
            effects.Bursts([old], Interval, null, tick);
        }

        effects.BurstSteps(1).ShouldBe(-1, "past its whole life: never built");
        effects.ReplaySteps.ShouldBe(0, "and nothing replayed");
    }

    /// <remarks>
    /// **A bound asked without the children is not kept for the call that has them** (review): `others` is an input to the
    /// bound, so a child that cannot be resolved makes it unbounded only while it cannot be.
    /// </remarks>
    [Test]
    public void Bursts_ABoundAskedWithoutTheChildren_IsAskedAgainWhenTheyArrive()
    {
        ParticleSystem parent = Timed with { Name = "test_parent", Children = ["test_child"] };
        Dictionary<string, ParticleSystem> others = new(StringComparer.Ordinal) { ["test_child"] = Once with { Name = "test_child" } };
        ParticleEffects effects = new();
        ParticleBurst old = new(1, parent, Origin, 100);

        effects.Bursts([old with { Undrawn = true }], Interval, null, tick: 3000, seeked: true);
        effects.Bursts([old with { Undrawn = true }], Interval, null, tick: 3001);
        effects.Bursts([old], Interval, others, tick: 3002);

        effects.BurstSteps(1).ShouldBe(-1, "44 s old against a 16.5 s life once the child is known: not built");
    }

    /// <remarks>
    /// **Inside its life, it IS built when its owner appears** (review): out of the camera's view is not dormant — dormancy
    /// follows the recording's PVS — so the engine made this effect at its dispatch and it is running when the owner comes
    /// into view. Here the owner is unplaceable at the seek and placeable one second later; the burst emits for two
    /// seconds, so at 1.15 s old it is still emitting, inside its 10.5 s bound.
    /// </remarks>
    [Test]
    public void Bursts_InsideTheirLifeWhenTheirOwnerAppearsAfterTheSeek_AreBuiltFromTheirOwnTick()
    {
        ParticleEffects effects = new();
        ParticleBurst young = new(1, Timed, Origin, 990);

        effects.Bursts([young with { Undrawn = true }], Interval, null, tick: 1000, seeked: true);

        for (int tick = 1001; tick <= 1066; tick++)
        {
            effects.Bursts([tick < 1066 ? young with { Undrawn = true } : young], Interval, null, tick);
        }

        effects.BurstBuilds.ShouldBe(1);
        effects.BurstSteps(1).ShouldBe(76, "replayed from tick 990 to 1066");
    }

    /// <remarks>
    /// **A held effect is never skipped by its age, because asleep its clock stands** — `BuildParticleSimList` skips an
    /// effect past `m_flNextSleepTime` (particlemgr.cpp:1775), so one undrawn for minutes is still alive, mid-life, when
    /// drawn again. The age bound is for an effect that is NOT running. Here a 0.65 s life (half-second particle, 0.15 s
    /// sleep) undrawn for 195 ticks: drawn again at 3 s old, it wakes and steps, built once.
    /// </remarks>
    [Test]
    public void Bursts_HeldAndAsleepPastTheirLifeBound_WakeAndAreBuiltOnce()
    {
        ParticleEffects effects = new();
        ParticleBurst puff = new(1, Sleepy(Once), Origin, 100);

        for (int tick = 100; tick <= 105; tick++)
        {
            effects.Bursts([puff], Interval, null, tick);
        }

        for (int tick = 106; tick <= 300; tick++)
        {
            effects.Bursts([puff with { Undrawn = true }], Interval, null, tick);
        }

        effects.Bursts([puff], Interval, null, tick: 301);
        int asleep = effects.BurstSteps(1);
        effects.Bursts([puff], Interval, null, tick: 302);

        effects.BurstParticles(1)!.Count.ShouldBe(1, "the precondition: its one particle is alive, frozen mid-life");
        effects.BurstSteps(1).ShouldBe(asleep + 1, "awake: stepped though it is older than its life bound");
        effects.BurstBuilds.ShouldBe(1);
    }

    /// <remarks>
    /// **A burst fired after the landing but unplaceable on its creation frame is built later by a replay from its own
    /// tick** — so it takes one more step of simulation than a burst created on its own frame, which simulates nothing
    /// there (`fix/particle-caller-parity`, row 6). Chosen and pinned here: the replay is what a seek into that moment
    /// shows, and the difference is one frame (finding 84).
    /// </remarks>
    [Test]
    public void Bursts_FiredAfterTheLandingAndUnplacedOnTheirFirstFrame_AreReplayedFromTheirTickOncePlaced()
    {
        ParticleEffects effects = new();
        ParticleBurst fresh = new(1, Once, Origin, 205);

        effects.Bursts([], Interval, null, tick: 200, seeked: true);

        for (int tick = 201; tick < 205; tick++)
        {
            effects.Bursts([], Interval, null, tick);
        }

        effects.Bursts([fresh with { Undrawn = true }], Interval, null, tick: 205);

        for (int tick = 206; tick <= 210; tick++)
        {
            effects.Bursts([fresh], Interval, null, tick);
        }

        effects.BurstSteps(1).ShouldBe(5, "built at 206 by replaying tick 205 to 206, then one step a frame to 210");
        effects.BurstBuilds.ShouldBe(1);
    }

    /// <summary>A beam that emits for two seconds, then lets its half-second particles run out.</summary>
    private static ParticleSystem Timed => Beam with
    {
        Name = "test_timed",
        Emitters = [new ParticleFunction("emit_continuously", "emitter", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["emission_rate"] = new(DmxAttributeType.Real, 66d),
            ["emission_duration"] = new(DmxAttributeType.Real, 2d),
        })],
    };

    /// <summary>One particle of half a second, from an instantaneous emitter: 0.5 s of particles, then the sleep time.</summary>
    private static ParticleSystem Once => Beam with
    {
        Name = "test_once",
        Emitters = [new ParticleFunction("emit_instantaneously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["num_to_emit"] = new(DmxAttributeType.Whole, 1d),
        })],
    };

    /// <remarks>
    /// **A paused frame asks for the same tick again, and a fading effect does not age** — while the frames before the pause,
    /// the control, do age it. A fade that ran a fixed step per call, not per tick, would fail the second assertion.
    /// </remarks>
    [Test]
    public void Bursts_NoLongerOfferedWhilePaused_DoNotAge()
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(
            1, Beam, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100);

        for (int tick = 100; tick <= 120; tick++)
        {
            effects.Bursts([beam], Interval, null, tick);
        }

        effects.Bursts([], Interval, null, tick: 121);
        float before = effects.BurstParticles(1)!.Age;
        effects.Bursts([], Interval, null, tick: 125);
        float paused = effects.BurstParticles(1)!.Age;
        effects.Bursts([], Interval, null, tick: 125);
        effects.Bursts([], Interval, null, tick: 125);

        paused.ShouldBeGreaterThan(before, "the control: four played ticks age it");
        effects.BurstParticles(1)!.Age.ShouldBe(paused);
    }

    /// <remarks>
    /// **A fade is simulated a tick at a time** (`CParticleMgr::UpdateNewEffects`, once a frame): ten ticks unoffered in one
    /// call are ten steps of one tick, not one of ten. The store's last step says which.
    /// </remarks>
    [Test]
    public void Bursts_NoLongerOfferedAcrossTenTicks_FadeOneTickAtATime()
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(
            1, Beam, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100);

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick);
        }

        effects.Bursts([], Interval, null, tick: 120);

        effects.BurstParticles(1)!.LastStep.ShouldBe(Interval, 1e-6f);
    }

    /// <remarks>
    /// **At this layer a seek keeps what the target offers and only that** — offered there, stopped and fading, it is
    /// built fading; no longer offered, it is gone. The feed offers a fading effect for as long as it shows (BurstEffects),
    /// so a seek into a fade builds it as playing through does.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Bursts_ASeekForward_KeepsWhatTheTargetOffers(bool offered, int left)
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(
            1, Beam, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100, StopTick: 115);

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick);
        }

        effects.Bursts(offered ? [beam] : [], Interval, null, tick: 120, seeked: true);

        effects.BurstCount.ShouldBe(left);
    }

    /// <remarks>
    /// **A dormant owner's effect stops emitting and keeps simulating; awake, it emits again** — not held, not rebuilt.
    /// `CParticleCollection::SetDormant(true)` is `StopEmission(false, false, false)` and `SetDormant(false)` is
    /// `StartEmission(false)` (particles.obj, read in Ghidra 2026-10-18), and `Simulate` has no dormant check at all, so
    /// the live particles go on aging out. A half-second beam dormant for ten ticks (0.15 s) loses no particle to
    /// lifespan yet gains none: the count stays put while every tick is stepped.
    /// </remarks>
    [Test]
    public void Bursts_WhileTheOwnerIsDormant_StopEmittingAndWakeWithoutARebuild()
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(
            1, Beam, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100);

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick);
        }

        int steps = effects.BurstSteps(1);
        int before = effects.BurstParticles(1)!.Count;

        ParticleBurst dormant = beam with { DormantAt = static at => at is >= 111 and <= 120 };

        for (int tick = 111; tick <= 120; tick++)
        {
            effects.Bursts([dormant], Interval, null, tick);
        }

        effects.BurstSteps(1).ShouldBe(steps + 10, "simulated: Simulate has no dormant check");
        effects.BurstParticles(1)!.Count.ShouldBe(before, "emission stopped, and nothing old enough to die yet");

        effects.Bursts([beam], Interval, null, tick: 121);

        effects.BurstBuilds.ShouldBe(1, "woken, not built again");

        // `SkipToTime` on the wake births the whole 0.3 s the effect has lived, 20 of them, at once — besides re-simulating.
        effects.BurstParticles(1)!.Count.ShouldBeGreaterThanOrEqualTo(before + 20, "StartEmission: SkipToTime( curtime )");
    }

    /// <remarks>
    /// **An undrawn effect sleeps once its no-draw time has passed, and wakes where it stood** — `Render` pushes
    /// `m_flNextSleepTime` to now plus `time to sleep when not drawn`, and `BuildParticleSimList` skips an effect past it
    /// (particlemgr.cpp:1775). Here that time is 0.15 s, 9.9 ticks: drawn to ten ticks old, it steps ten more undrawn
    /// ticks and then stands. Drawn again, the frame's `Simulate` runs BEFORE its `Render`, so the first drawn frame still
    /// sleeps and the next one steps. **Never rebuilt**: unoffered instead, an effect was replayed from its dispatch tick,
    /// 28,000 ticks for each of two ornament glitters on f12.
    /// </remarks>
    [Test]
    public void Bursts_UndrawnPastTheNoDrawTime_SleepAndWakeWithoutARebuild()
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(1, Sleepy(Beam), Origin, 100);

        // Never placed yet: nothing to replay on, so nothing is built.
        effects.Bursts([beam with { Undrawn = true }], Interval, null, tick: 100);
        effects.BurstCount.ShouldBe(0);

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick);
        }

        int steps = effects.BurstSteps(1);

        for (int tick = 111; tick <= 500; tick++)
        {
            effects.Bursts([beam with { Undrawn = true }], Interval, null, tick);
        }

        effects.BurstSteps(1).ShouldBe(steps + 10, "simulated through the no-draw time, then asleep");

        effects.Bursts([beam], Interval, null, tick: 501);
        effects.BurstSteps(1).ShouldBe(steps + 10, "Simulate comes before the Render that wakes it");

        effects.Bursts([beam], Interval, null, tick: 502);
        effects.BurstSteps(1).ShouldBe(steps + 11, "awake: one tick on from where it stood");
        effects.BurstBuilds.ShouldBe(1, "and never built again");
        effects.ReplaySteps.ShouldBe(0);
    }

    /// <summary>The first `net_Tick` at 100, and a slam 25 back at 120: curtime then stands 25 behind the run time.</summary>
    private static ClientClock SlammedBackAt120()
    {
        ClientClock clock = new();
        clock.Note(100, 1100);
        clock.Note(120, 1095);

        return clock;
    }

    /// <remarks>
    /// **A burst's sleep is asked on curtime** (B880 review 16, item 4): `BuildParticleSimList` compares
    /// `GetLastSimulationTime()` — curtime, `UpdateNewEffects` (particlemgr.cpp:1768-1775, 1833) — with
    /// `m_flNextSleepTime`, which `Render` stamps on the same clock. Drawn to age 10, the sleep time is 19.9; undrawn from
    /// 111, curtime ages with the run time until the slam at 120 sets it 25 back, so it reaches 19.9 only at tick 145 and
    /// every tick to 140 is stepped. The control: no slam, asleep after ten.
    /// </remarks>
    [TestCase(true, 30)]
    [TestCase(false, 10)]
    public void Bursts_UndrawnAcrossASlamBack_SleepWhenCurtimeReachesTheSleepTime(bool slammed, int stepped)
    {
        ParticleEffects effects = new() { Clock = slammed ? SlammedBackAt120() : ClientClock.None };
        ParticleBurst beam = new(1, Sleepy(Beam), Origin, 100);

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick, tick);
        }

        int steps = effects.BurstSteps(1);

        for (int tick = 111; tick <= 140; tick++)
        {
            effects.Bursts([beam with { Undrawn = true }], Interval, null, tick, tick);
        }

        effects.BurstSteps(1).ShouldBe(steps + stepped);
    }

    /// <remarks>
    /// **A burst rebuilt by a seek asks curtime's age from its own fire tick** (B880 review 17, item 1): a slam 25 back at 5,
    /// long before the burst fires at 100; seeked to 110, the seek frame's own draw pushes the sleep time to 10 + 9.9 = 19.9
    /// of curtime's age, so undrawn from 111 it steps ten ticks and stands. Asked from tick 0 before its `Commit`, the
    /// replay read the slam's 25 back as its own age.
    /// </remarks>
    [Test]
    public void Bursts_SeekedAfterASlamBack_SleepOnCurtimeFromTheirFireTick()
    {
        ClientClock clock = new();
        clock.Note(1, 1001);
        clock.Note(5, 980);
        ParticleEffects effects = new() { Clock = clock };
        ParticleBurst beam = new(1, Sleepy(Beam), Origin, 100);

        effects.Bursts([beam], Interval, null, 110, 110d, seeked: true);
        int steps = effects.BurstSteps(1);

        for (int tick = 111; tick <= 140; tick++)
        {
            effects.Bursts([beam with { Undrawn = true }], Interval, null, tick, tick);
        }

        effects.BurstSteps(1).ShouldBe(steps + 10);
    }

    /// <remarks>
    /// **The viewer's pause rebuilds no burst** (B880 review 17, item 2): playing at 110.7, paused at the whole tick 110 —
    /// the pause's floor (`ClientClock.HeldAtThePauseFloor`), where the engine steps nothing. The burst is neither rebuilt
    /// nor stepped back. The control: the same step back on a frame that runs is a seek, which rebuilds it.
    /// </remarks>
    [TestCase(false, 1)]
    [TestCase(true, 2)]
    public void Bursts_AStepBackToTheWholeTick_RebuildOnlyOnAFrameThatRuns(bool running, int builds)
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(1, Beam, Origin, 100);

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick, tick + 0.7d);
        }

        effects.Bursts([beam], Interval, null, 110, 110d, frameRuns: running);

        effects.BurstBuilds.ShouldBe(builds);
    }

    /// <remarks>
    /// **A wake stamps the sleep time on curtime too** (B880 review 16, item 4): `StartEmission` sets `m_flNextSleepTime` to
    /// now plus the no-draw time. Dormant from 111 to 120 and woken stepping into 121, after the slam at 120: curtime's age
    /// there is −5, so the sleep time is 4.9, reached at run age 29.9 — ten steps, 121 to 130, then it stands. Stamped on
    /// the run time it would be 29.9 on curtime, reached only at 155.
    /// </remarks>
    [Test]
    public void Bursts_WokenAfterASlamBack_SleepNoDrawTimeOfCurtimeLater()
    {
        ParticleEffects effects = new() { Clock = SlammedBackAt120() };
        ParticleBurst beam = new(1, Sleepy(Beam), Origin, 100);
        ParticleBurst dormant = beam with { Undrawn = true, DormantAt = static at => at is >= 111 and <= 120 };

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick, tick);
        }

        for (int tick = 111; tick <= 120; tick++)
        {
            effects.Bursts([dormant], Interval, null, tick, tick);
        }

        int steps = effects.BurstSteps(1);

        for (int tick = 121; tick <= 140; tick++)
        {
            effects.Bursts([dormant], Interval, null, tick, tick);
        }

        effects.BurstSteps(1).ShouldBe(steps + 10);
    }

    /// <remarks>
    /// **An effect with no live particles never sleeps** — `BuildParticleSimList` skips only one with
    /// `m_nActiveParticles > 0`. An emitter that starts at one second has nothing alive before then, so it is simulated
    /// undrawn well past its no-draw time.
    /// </remarks>
    [Test]
    public void Bursts_UndrawnWithNoLiveParticles_DoNotSleep()
    {
        ParticleEffects effects = new();
        ParticleSystem late = Sleepy(Beam) with
        {
            Emitters =
            [
                new ParticleFunction("emit_continuously", "emitter", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["emission_rate"] = new(DmxAttributeType.Real, 66d),
                    ["emission_start_time"] = new(DmxAttributeType.Real, 1d),
                }),
            ],
        };
        ParticleBurst burst = new(1, late, Origin, 100);

        effects.Bursts([burst], Interval, null, tick: 100);
        effects.Bursts([burst], Interval, null, tick: 101);

        for (int tick = 102; tick <= 140; tick++)
        {
            effects.Bursts([burst with { Undrawn = true }], Interval, null, tick);
        }

        effects.BurstParticles(1)!.Count.ShouldBe(0, "the control: nothing alive yet");
        effects.BurstSteps(1).ShouldBe(40, "stepped every tick, though undrawn for far past 9.9 ticks");
    }

    /// <remarks>
    /// **A played frame longer than a tick still meets a dormant tick inside it.** One frame of five ticks with the owner
    /// dormant on the third is cut at each tick, so the gap is met and the wake after it runs `SkipToTime`, which births
    /// the effect's whole life again at once. Sampled only at the frame's end, the gap would be stepped over and the
    /// frame would count exactly what an always-awake one does.
    /// </remarks>
    [Test]
    public void Bursts_AFrameLongerThanATick_MeetsADormantTickInside()
    {
        ParticleBurst awake = new(1, Beam, Origin, 100) { DormantAt = static _ => false };
        ParticleBurst gap = awake with { DormantAt = static at => at == 103 };

        (int Count, int Steps) Run(ParticleBurst burst)
        {
            ParticleEffects effects = new();
            effects.Bursts([burst], Interval, null, tick: 100);
            effects.Bursts([burst], Interval, null, tick: 110);
            return (effects.BurstParticles(1)!.Count, effects.BurstSteps(1));
        }

        Run(gap).Count.ShouldBeGreaterThan(Run(awake).Count, "the wake inside the frame re-emitted");

        // Ticks 101-102 awake, 103 dormant, 104-110 awake: three steps, each one dormancy state. Cut AT the change instead
        // of before it, ticks 101-103 would be one step asked at 103 (dormant) and the frame two steps.
        Run(gap).Steps.ShouldBe(3);
    }

    /// <remarks>
    /// **The control for the cut: an owner that never goes dormant changes nothing.** A played frame is one
    /// `Simulate( frametime )` (D221), and the integrator scales by the previous call's length, so ten one-tick steps are
    /// not one ten-tick step. Asking dormancy must not cut a frame in which it never changes.
    /// </remarks>
    [Test]
    public void Bursts_AFrameLongerThanATickWithAnOwnerAlwaysAwake_IsOneStepAsWithNoOwner()
    {
        (int Steps, float Age, int Count) Run(ParticleBurst burst)
        {
            ParticleEffects effects = new();
            effects.Bursts([burst], Interval, null, tick: 100);
            effects.Bursts([burst], Interval, null, tick: 110);
            ParticleStore store = effects.BurstParticles(1)!;
            return (effects.BurstSteps(1), store.Age, store.Count);
        }

        ParticleBurst none = new(1, Falling, Origin, 100);
        (int steps, float age, int count) = Run(none);

        Run(none with { DormantAt = static _ => false }).ShouldBe((steps, age, count));
        steps.ShouldBe(1, "the control: one played frame, one step");
    }

    /// <remarks>
    /// **An effect already stopped does not wake** — `CParticleCollection::SetDormant` returns early when emission is
    /// already stopped (`+0x69`), so it never records itself dormant and never calls `StartEmission`. Without that guard
    /// the wake after a dormant gap past the stop would run `SkipToTime` and birth the effect's whole life again.
    /// </remarks>
    [Test]
    public void Bursts_ADormantGapAfterTheStop_DoesNotWakeIntoAReEmission()
    {
        ParticleBurst stopped = new(1, Beam, Origin, 100, StopTick: 110) { DormantAt = static at => at is >= 112 and < 115 };
        ParticleEffects effects = new();

        for (int tick = 100; tick <= 111; tick++)
        {
            effects.Bursts([stopped], Interval, null, tick);
        }

        int before = effects.BurstParticles(1)!.Count;

        for (int tick = 112; tick <= 116; tick++)
        {
            effects.Bursts([stopped], Interval, null, tick);
        }

        effects.BurstParticles(1)!.Count.ShouldBeLessThanOrEqualTo(before, "stopped: nothing born, woken or not");
    }

    /// <remarks>
    /// **A stop that lands inside a dormant gap is for good.** `CParticleCollection::StopEmission` (`0x000e7070`) clears the
    /// dormant flag (`+0x68`) as it sets the stop, so `SetDormant( false )` finds no change and starts nothing. The test said
    /// the opposite until B1032's review 2: it had read `SetDormant` alone. The control is the same gap with the stop far off.
    /// </remarks>
    [Test]
    public void Bursts_AStopInsideADormantGap_DoesNotWake()
    {
        int Woken(int stop)
        {
            ParticleBurst gapped = new(1, Beam, Origin, 100, StopTick: stop) { DormantAt = static at => at is >= 112 and < 115 };
            ParticleEffects stepped = new();

            for (int tick = 100; tick <= 114; tick++)
            {
                stepped.Bursts([gapped], Interval, null, tick);
            }

            int asleep = stepped.BurstParticles(1)!.Count;
            stepped.Bursts([gapped], Interval, null, tick: 115);
            return stepped.BurstParticles(1)!.Count - asleep;
        }

        Woken(stop: 900).ShouldBeGreaterThanOrEqualTo(13, "the control: at 0.21 s old, 66 a second, `SkipToTime` births 13 at once");
        Woken(stop: 113).ShouldBeLessThanOrEqualTo(0);
    }

    /// <remarks>
    /// **A wake before the stop does not cancel the stop.** A `ParticleEffectStop` that arrives after the wake still stops the
    /// effect. Woken at 115 with its stop at 200, it emits between them, and after 200 its half-second particles all die within 33 ticks with none born.
    /// </remarks>
    [Test]
    public void Bursts_AWakeBeforeTheStop_StillStopsAtTheStop()
    {
        ParticleBurst burst = new(1, Beam, Origin, 100, StopTick: 200) { DormantAt = static at => at is >= 110 and < 115 };
        ParticleEffects effects = new();

        for (int tick = 100; tick <= 199; tick++)
        {
            effects.Bursts([burst], Interval, null, tick);
        }

        effects.BurstParticles(1)!.Count.ShouldBeGreaterThan(0, "the control: emitting between the wake and the stop");

        for (int tick = 200; tick <= 240; tick++)
        {
            effects.Bursts([burst], Interval, null, tick);
        }

        (effects.BurstParticles(1)?.Count ?? 0).ShouldBe(0, "stopped at 200 and faded: nothing born after it");
    }

    /// <remarks>
    /// **Only the root's own live particles keep an effect awake.** `BuildParticleSimList` reads
    /// `m_nActiveParticles` (particlemgr.cpp:1775), the top collection's own count; children are simulated with it and
    /// never sleep separately. A parent that emits nothing, with a child still alive, has a count of 0 and does not
    /// sleep, however long it goes undrawn.
    /// </remarks>
    [Test]
    public void Bursts_AnUndrawnParentWithNoParticlesAndALiveChild_DoesNotSleep()
    {
        ParticleSystem child = Beam with { Name = "test_child" };
        ParticleSystem parent = Sleepy(Beam) with { Name = "test_parent", Emitters = [], Children = ["test_child"] };
        Dictionary<string, ParticleSystem> others = new(StringComparer.Ordinal) { ["test_child"] = child };
        ParticleBurst burst = new(1, parent, Origin, 100);
        ParticleEffects effects = new();

        effects.Bursts([burst], Interval, others, tick: 100);
        effects.Bursts([burst], Interval, others, tick: 101);

        for (int tick = 102; tick <= 140; tick++)
        {
            effects.Bursts([burst with { Undrawn = true }], Interval, others, tick);
        }

        effects.BurstParticles(1)!.Count.ShouldBe(0, "the control: the root has none of its own");
        effects.BurstSteps(1).ShouldBe(40, "stepped every tick: the root's count is 0, so it never sleeps");
    }

    /// <remarks>
    /// **Asleep, an effect that moved still takes a bounds-only `Simulate`** (B557 row 9): `BuildParticleSimList` keeps an
    /// effect past its sleep time when `HasMoved()` (particlemgr.cpp:1785-1789), and `Simulate( dt, true )` skips the
    /// sub-steps but still stores `m_flPreviousDt = dt` and the previous control points (particles.obj). `HasMoved`
    /// compares each control point the definition reads with its previous position (`0x000e1410`). Asleep after tick 120,
    /// the effect is shown two ticks a frame: with its end point moving, the frame's two-tick `dt` is stored; held still,
    /// the last awake step's one tick stays.
    /// </remarks>
    [TestCase(true, 2f)]
    [TestCase(false, 1f)]
    public void Bursts_AsleepWithAMovedPoint_StoreTheFramesTimeWithoutSimulating(bool moving, float expectedTicks)
    {
        ParticleEffects effects = new();
        ParticleFunction reader = new("Position Within Sphere Random", "place", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["control_point_number"] = new(DmxAttributeType.Whole, 1d),
        });
        ParticleBurst beam = new(1, Sleepy(Beam) with { Initializers = [.. Beam.Initializers, reader] }, Origin, 100);

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick);
        }

        for (int tick = 111; tick <= 140; tick++)
        {
            effects.Bursts([beam with { Undrawn = true }], Interval, null, tick);
        }

        int steps = effects.BurstSteps(1);
        float age = effects.BurstParticles(1)!.Age;

        for (int tick = 142; tick <= 150; tick += 2)
        {
            ParticleControlPoint end = moving ? new(new Vector3(tick, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ) : Origin;

            effects.Bursts([beam with { Undrawn = true, End = end }], Interval, null, tick);
        }

        (effects.BurstSteps(1), effects.BurstParticles(1)!.Age).ShouldBe((steps, age), "asleep: nothing simulated");
        effects.BurstParticles(1)!.PreviousStep.ShouldBe(expectedTicks * Interval, 1e-6f);
    }

    private static readonly ParticleControlPoint Origin = new(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>
    /// B986: landed on, a map's effect whose particles live 10 s runs those 660 ticks and not its shorter no-draw time; one whose particles never
    /// die, every tick since it was made.
    /// </summary>
    [TestCase(true, 660)]
    [TestCase(false, 1900)]
    public void Bursts_AMapsOwnEffectLandedOn_RunsItsLongestParticlesLife(bool dies, int steps)
    {
        ParticleFunction life = new("Lifetime Random", "life", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["lifetime_min"] = new(DmxAttributeType.Real, 10d),
            ["lifetime_max"] = new(DmxAttributeType.Real, 10d),
        });
        ParticleSystem lasting = Beam with { Initializers = [life], Operators = dies ? Beam.Operators : [] };
        ParticleEffects effects = new();

        effects.Bursts([new(1, lasting, Origin, 100) { Standing = true, Skip = 2f }], Interval, null, 2000, seeked: true);

        effects.BurstSteps(1).ShouldBe(steps);
    }

    /// <summary>
    /// B986: `SkipToTime` moves the collection's clock, and `m_flNextSleepTime` is on the game's (particlemgr.cpp:1833), so one skipped far on and
    /// never drawn still runs its no-draw time, 0.15 s, before it sleeps.
    /// </summary>
    [Test]
    public void Bursts_AMapsOwnEffectNeverDrawn_RunsItsSleepTimeFirst()
    {
        ParticleEffects effects = new();
        ParticleBurst smoke = new(1, Sleepy(Beam), Origin, 100) { Standing = true, Skip = 5f };

        CollationView elsewhere = new(default, new RenderableViews([], null, default), Tree: null);

        for (int tick = 99; tick <= 130; tick++)
        {
            effects.Bursts([smoke], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitX, Vector3.UnitZ, new Dictionary<string, ParticleMaterial>(StringComparer.Ordinal), elsewhere);
        }

        effects.BurstSteps(1).ShouldBe(10);
    }

    /// <summary>
    /// B986: a map's own effect is moved on by its `SkipToTime` as it is made (`c_particle_system.cpp:165-172`). Landed on long after, one that
    /// never ends runs the no-draw time (8 s, 528 ticks) up to the moment, as a client that came then has it, and its clock reads the same.
    /// </summary>
    [TestCase(false, 110, 10)]
    [TestCase(true, 110, 10)]
    [TestCase(true, 10100, 528)]
    public void Bursts_AMapsOwnEffect_IsSkippedOnAndRunsNoMoreThanItsSleepTime(bool seeked, int tick, int steps)
    {
        ParticleEffects effects = new();
        ParticleBurst smoke = new(1, Beam, Origin, 100) { Standing = true, Skip = 2f };

        if (!seeked)
        {
            effects.Bursts([smoke], Interval, null, 99);

            for (int at = 100; at < tick; at++)
            {
                effects.Bursts([smoke], Interval, null, at);
            }
        }

        effects.Bursts([smoke], Interval, null, tick, seeked: seeked);

        effects.BurstSteps(1).ShouldBe(steps);
        effects.BurstParticles(1)!.Age.ShouldBe(2f + ((tick - 100) * Interval), 0.02f);
        effects.BurstParticles(1)!.Count.ShouldBeGreaterThan(20, "half a second's particles at 66 a second");
    }

    /// <summary>A system that sleeps 0.15 s after its last draw.</summary>
    private static ParticleSystem Sleepy(ParticleSystem system) => system with
    {
        Parameters = new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["time to sleep when not drawn"] = new(DmxAttributeType.Real, 0.15d),
        },
    };

    /// <remarks>
    /// **Scrubbing back before an explosion must remove it, and this is the only test that says so.** The
    /// per-burst rebuild handles a blast the caller still offers; a blast that fired AFTER the tick now being
    /// shown is not offered at all, so nothing would touch it — and it would go on running and go on drawing.
    /// An explosion visible before it happens is the symptom.
    ///
    /// **Found by sabotage, not by writing it.** Deleting the rewind clear reddened nothing, because every other
    /// test here keeps offering the burst.
    /// </remarks>
    [Test]
    public void Bursts_AfterSeekingBackPastABlast_ForgetIt()
    {
        ParticleEffects effects = new();

        effects.Bursts([Burst(key: 1, tick: 100)], Interval, null, tick: 140);
        effects.Bursts([], Interval, null, tick: 50);

        effects.BurstCount.ShouldBe(0, "a blast that has not fired yet must not be on screen");
    }

    /// <remarks>
    /// **A burst that has finished while its caller still offers it is kept, finished, rather than retired** — retired,
    /// the next call finds it missing, builds it again and replays it from its own tick, every frame until the window
    /// passes it. That cost was filed in B415 as a suspicion from a backgrounded run; it is read here from the code.
    /// Once it is no longer offered it goes.
    /// </remarks>
    [Test]
    public void Bursts_FinishedButStillOffered_AreKeptUntilTheWindowPassesThem()
    {
        ParticleEffects effects = new();

        effects.Bursts([Finished(key: 1, tick: 100)], Interval, null, tick: 110);
        effects.BurstCount.ShouldBe(1, "a finished burst the caller still offers is kept, not rebuilt next call");

        effects.Bursts([], Interval, null, tick: 111);
        effects.BurstCount.ShouldBe(0);
    }

    /// <remarks>A demo change forgets every burst, as it forgets every trail.</remarks>
    [Test]
    public void Clear_AfterBursts_ForgetsThem()
    {
        ParticleEffects effects = new();

        effects.Bursts([Burst(key: 1, tick: 100)], Interval, null, tick: 100);
        effects.Clear();

        effects.BurstCount.ShouldBe(0);
    }

    /// <summary>One burst of a long-lived system, at a point.</summary>
    /// <remarks>
    /// **The system emits for an hour on purpose.** What is under test is the LIFECYCLE — how many times a burst
    /// is stepped and when it is rebuilt — and a system that finished part way through would make the step counts
    /// depend on the operators as well. `ParticleProbe`'s `simulate` is where a real `.pcf` runs end to end.
    ///
    /// **It has to declare an emitter at all**, which is the thing this fixture got wrong first: a system with no
    /// emitters can never produce a particle, so it is genuinely finished on its first step and the burst is
    /// retired before anything can be asked about it. That was the fixture being degenerate, not the code being
    /// wrong — but chasing it is what surfaced `ParticleEffect.Finished`, which the code really did need.
    /// </remarks>
    /// <remarks>
    /// **Control point 1 is set before the first step**, as `ParticleEffectCallback` sets it before the effect
    /// simulates: a tracer spawned without it would head for the world origin.
    /// </remarks>
    [Test]
    public void Bursts_WithAnEnd_SendTheirParticlesToIt()
    {
        ParticleEffects effects = new();

        ParticleSystem tracer = new(
            Name: "test_tracer",
            Emitters: [new ParticleFunction("emit_instantaneously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["num_to_emit"] = new(DmxAttributeType.Whole, 1d),
            })],
            Initializers: [new ParticleFunction("Move Particles Between 2 Control Points", "move", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["minimum speed"] = new(DmxAttributeType.Real, 1000d),
                ["maximum speed"] = new(DmxAttributeType.Real, 1000d),
            })],
            Operators: [],
            Renderers: [],
            Children: [],
            Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal));

        effects.Bursts(
            [new ParticleBurst(
                7,
                tracer,
                ParticleControlPoint.Unoriented(new Vector3(100f, 0f, 0f)),
                100,
                ParticleControlPoint.Unoriented(new Vector3(100f, 300f, 0f)))],
            Interval,
            null,
            tick: 101);

        ParticleStore particles = effects.BurstParticles(7).ShouldNotBeNull();

        particles.Count.ShouldBe(1);
        particles.LifetimeOf(0).ShouldBe(0.3f, 0.0001f, "300 units at 1000 a second");
    }

    /// <remarks>
    /// **A continuous effect can be stopped** — `ParticleProp()->StopEmission`, what a medigun's beam gets when its
    /// target changes. Its particles live out their lives; no more are born.
    /// </remarks>
    [Test]
    public void Bursts_PastTheirStopTick_EmitNoMore()
    {
        ParticleEffects stopped = new();
        ParticleEffects running = new();

        stopped.Bursts([Emitting(key: 1, tick: 100, stop: 110)], Interval, null, tick: 110);
        int atStop = stopped.BurstParticles(1)!.Count;

        stopped.Bursts([Emitting(key: 1, tick: 100, stop: 110)], Interval, null, tick: 120);
        running.Bursts([Emitting(key: 1, tick: 100, stop: null)], Interval, null, tick: 120);

        atStop.ShouldBeGreaterThan(0);
        stopped.BurstParticles(1)!.Count.ShouldBe(atStop, "nothing was born after the stop, and none has died yet");
        running.BurstParticles(1)!.Count.ShouldBeGreaterThan(atStop);
    }

    [Test]
    public void Bursts_AStoppedBurstNoLongerOfferedOnceEmpty_IsRetired()
    {
        // Its emitter runs for ever, so it is never FINISHED; stopped and empty is what lets it go.
        ParticleEffects effects = new();

        // Played a tick at a time: a frame simulates at most 0.1 s (particlemgr.cpp:1947), so one 190-tick frame would not.
        for (int tick = 110; tick <= 300; tick++)
        {
            effects.Bursts([Emitting(key: 1, tick: 100, stop: 110)], Interval, null, tick);
        }

        effects.Bursts([], Interval, null, tick: 301);

        effects.BurstCount.ShouldBe(0);
    }

    /// <remarks>
    /// **A followed control point is read every frame** — `CParticleProperty::UpdateControlPoint`
    /// (particle_property.cpp:560-640) runs for every `PATTACH_*_FOLLOW` point before each simulation, so a particle is
    /// born where the entity WAS on its own tick. The engine reaches a seek's tick by playing to it, with the entities
    /// where they were on the way. A catch-up that steps every past tick at today's point lays a medigun beam between
    /// two players as if neither had moved for two seconds: a thin straight line where TF2 has a band (B527).
    /// </remarks>
    [Test]
    public void Bursts_AFollowingBurstMetBySeek_StepsEachPastTickAtThatTicksPoint()
    {
        ParticleEffects frozen = new();
        ParticleEffects followed = new();
        ParticleBurst burst = Emitting(key: 1, tick: 100, stop: null) with { At = Along(110) };

        frozen.Bursts([burst], Interval, null, tick: 110);
        followed.Bursts([burst with { History = static tick => (Along(tick), null) }], Interval, null, tick: 110);

        (float Least, float Most) = Span(followed.BurstParticles(1)!);

        Span(frozen.BurstParticles(1)!).ShouldBe((110f, 110f), "the control: with no history every tick is stepped at today's point");
        Least.ShouldBeLessThanOrEqualTo(101f, "the first tick's particles were born where the point was on tick 101");
        Most.ShouldBe(110f, "and the last where it is now");
    }

    /// <remarks>The second point follows too: the patient's end of a beam is where the patient was on each tick.</remarks>
    [Test]
    public void Bursts_AFollowingBurstMetBySeek_SetsEachPastTicksSecondPoint()
    {
        ParticleEffects effects = new();
        ParticleBurst emitting = Emitting(key: 1, tick: 100, stop: null);
        ParticleBurst burst = emitting with
        {
            Definition = emitting.Definition with
            {
                Initializers =
                [
                    new ParticleFunction(
                        "Position Within Sphere Random",
                        "at the second point",
                        new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                        {
                            ["control_point_number"] = new(DmxAttributeType.Whole, 1d),
                        }),
                ],
            },
            End = Along(110),
            History = static tick => (Along(0), Along(tick)),
        };

        effects.Bursts([burst], Interval, null, tick: 110);

        (float Least, float Most) = Span(effects.BurstParticles(1)!);

        Least.ShouldBeLessThanOrEqualTo(101f);
        Most.ShouldBe(110f);
    }

    /// <remarks>
    /// What its maker sets each frame is set on each step, a replayed tick's with that tick's (`UpdateFlameParticleControlPoint`,
    /// `tf_flame.cpp:924-953`, B1023), and left as it was where nothing is answered; point 0's place stays the burst's.
    /// </remarks>
    [TestCase(2)]
    [TestCase(0)]
    public void Bursts_WhoseMakerMovesItsPoints_StepEachPastTickWithThatTicks(int bornAt)
    {
        ParticleEffects effects = new();
        ParticleBurst emitting = Emitting(key: 1, tick: 100, stop: null);
        List<int?> asked = [];
        ParticleBurst burst = emitting with
        {
            Definition = emitting.Definition with
            {
                Initializers =
                [
                    new ParticleFunction(
                        "Position Within Sphere Random",
                        "at a point",
                        new Dictionary<string, DmxValue>(StringComparer.Ordinal) { ["control_point_number"] = new(DmxAttributeType.Whole, bornAt) }),
                ],
            },
            PointsAt = then =>
            {
                asked.Add(then);

                return then == 105
                    ? null
                    : new ParticlePoints(2, [(0, new Vector3(9f, 9f, 9f), default), (2, new Vector3(then ?? 110, 0f, 0f), new CarriedPoint(Vector3.UnitX, 3f, 1f, 0.5f))]);
            },
        };

        effects.Bursts([burst], Interval, null, tick: 110);

        asked[^1].ShouldBeNull("the moment itself is the maker's now");
        (float Least, float Most) = Span(effects.BurstParticles(1)!);

        if (bornAt == 0)
        {
            (Least, Most).ShouldBe((burst.At.At.X, burst.At.At.X), "point 0's place is the burst's");
            return;
        }

        Least.ShouldBeLessThanOrEqualTo(101f, "the first tick's particles were born where the point was on tick 101");
        Most.ShouldBe(110f);
    }

    /// <remarks>
    /// **`StopEmission` stops the emitters and nothing else.** `CParticleProperty::StopEmission` (particle_property.cpp:
    /// 251-263) leaves the effect in `m_ParticleEffects`, so `UpdateControlPoint` goes on reading its followed points
    /// every frame while the last particles live out their second. A medigun beam let go of keeps bending between the
    /// medic and the patient as they part; frozen at the stop it hangs where they were (B527).
    /// </remarks>
    [Test]
    public void Bursts_AStoppedBurstWhosePointMoves_GoesOnFollowingIt()
    {
        ParticleEffects effects = new();
        ParticleBurst emitting = Emitting(key: 1, tick: 100, stop: 110);
        ParticleBurst burst = emitting with
        {
            Definition = emitting.Definition with
            {
                Operators =
                [
                    new ParticleFunction(
                        "Movement Lock to Control Point",
                        "rides the point",
                        new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
                ],
            },
        };

        // Not from the origin, which the lock's context reads as "no point seen yet".
        effects.Bursts([burst with { At = Along(10) }], Interval, null, tick: 110);
        Span(effects.BurstParticles(1)!).ShouldBe((10f, 10f), "the control: born on a point that has not moved");

        effects.Bursts([burst with { At = Along(60) }], Interval, null, tick: 111);

        Span(effects.BurstParticles(1)!).ShouldBe((60f, 60f), "locked to a point that moved fifty units after the stop");
    }

    /// <summary>A point whose X is the tick it is asked for.</summary>
    private static ParticleControlPoint Along(int tick) =>
        new(new Vector3(tick, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>The least and greatest X of a store's particles.</summary>
    private static (float Least, float Most) Span(ParticleStore particles)
    {
        float least = float.MaxValue;
        float most = float.MinValue;

        for (int index = 0; index < particles.Count; index++)
        {
            least = MathF.Min(least, particles.PositionOf(index).X);
            most = MathF.Max(most, particles.PositionOf(index).X);
        }

        return (least, most);
    }

    /// <summary>A burst of a system emitting two particles a tick for ever, each living a second.</summary>
    private static ParticleBurst Emitting(long key, int tick, int? stop) =>
        new(
            key,
            LongLived with
            {
                Name = "test_emitting",
                Emitters =
                [
                    new ParticleFunction(
                        "emit_continuously",
                        "emitter",
                        new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                        {
                            ["emission_rate"] = new(DmxAttributeType.Real, 132d),
                        }),
                ],

                // Its particles must die for a stopped effect to empty: only an operator kills (B557 row 3).
                Operators =
                [
                    .. LongLived.Operators,
                    new ParticleFunction("Lifespan Decay", "decay", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
                ],
            },
            new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ),
            tick,
            StopTick: stop);

    /// <remarks>
    /// **A seekable effect is the engine's SEEDED collection** (B469, D136): its seed is fixed by its identity — a burst's
    /// key — so a replay after a seek draws the same numbers, and two bursts of one system do not draw the same ones.
    /// </remarks>
    [Test]
    public void Bursts_ANewBurst_IsSeededFromItsKey()
    {
        ParticleEffects effects = new();

        effects.Bursts([Burst(key: 1, tick: 100), Burst(key: 2, tick: 100)], Interval, null, tick: 100);

        (effects.BurstEffect(1)!.Particles.Seed, effects.BurstEffect(2)!.Particles.Seed)
            .ShouldBe((ParticleEffects.SeedFor(1), ParticleEffects.SeedFor(2)));
    }

    /// <remarks>
    /// The identity's Fibonacci hash — the upper 32 bits of it times <c>0x9E3779B97F4A7C15</c>, so neighbouring keys land
    /// far apart in the 4,096-entry table — and never 0, which is the engine's "unseeded".
    /// </remarks>
    [TestCase(0L, 1)]
    [TestCase(1L, unchecked((int)0x9E3779B9))]
    [TestCase(2L, 0x3C6EF372)]
    public void SeedFor_AnIdentity_IsItsFibonacciHashAndNeverZero(long identity, int expected) =>
        ParticleEffects.SeedFor(identity).ShouldBe(expected);

    /// <remarks>
    /// **An effect its caller stops offering, unstopped, is the owner's emission stopping** — the medic's beam when its
    /// patient dies is `UpdateEffects`' `StopEmission` (`tf_weapon_medigun.cpp:2374-2375`): no more particles are born,
    /// the live ones finish their lives, and the effect goes. Ours was held frozen — never stepped, never retired, drawn
    /// where its last particles stood: the owner's "old beams in the air". A beam emitting 66 a second, each living half a
    /// second, offered for ten ticks: a second and a half after the offer ends it is gone. The control is the tick after
    /// the offer ends, when it is still there and counted as no longer offered.
    /// </remarks>
    [Test]
    public void Bursts_AnEndlessEffectNoLongerOffered_StopsEmittingAndIsGoneWhenItsParticlesDie()
    {
        ParticleEffects effects = new();
        ParticleBurst beam = new(
            9, Beam, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100);

        for (int tick = 100; tick <= 110; tick++)
        {
            effects.Bursts([beam], Interval, null, tick);
        }

        effects.Bursts([], Interval, null, tick: 111);

        effects.BurstCount.ShouldBe(1, "the control: its particles are still alive");
        effects.Census().ShouldContain(("test_beam", 1, 1, 0));

        for (int tick = 112; tick <= 210; tick++)
        {
            effects.Bursts([], Interval, null, tick);
        }

        effects.BurstCount.ShouldBe(0);
    }

    /// <remarks>
    /// **Finished and still offered is a marker, held without stepping** — the rocket jump smoke an owner never stops
    /// (`tf_player.cpp:1511`) is offered as long as its owner lives. Its store is let go, and the census counts it apart.
    /// The control is the step count before it finished.
    /// </remarks>
    [Test]
    public void Bursts_FinishedButStillOffered_AreAMarkerNotSteppedAndCountedApart()
    {
        ParticleEffects effects = new();
        ParticleBurst done = Finished(key: 1, tick: 100);

        effects.Bursts([done], Interval, null, tick: 101);
        int steps = effects.BurstSteps(1);
        effects.Bursts([done], Interval, null, tick: 140);

        steps.ShouldBe(1, "the control: it stepped once, and finished");
        effects.BurstSteps(1).ShouldBe(steps);
        effects.BurstParticles(1)!.Count.ShouldBe(0);
        effects.Census().ShouldBe([("test_finished", 0, 0, 1)]);
    }

    /// <remarks>
    /// **A seek gives exactly what playing through gives** — Valve has no seek; a demo player answers one by replaying, so
    /// the replay walks the same ticks under the same rules: the dormant gap's stopped emission, the wake, the stop, the
    /// fade. Compared on the particles themselves (count, age, every position), not on a step count, at ticks inside the
    /// gap, after the wake, and after the stop. The effect moves (`Movement Basic` with gravity), so a replay that emitted
    /// through the gap, or skipped it, would leave different particles.
    /// </remarks>
    [TestCase(115, TestName = "Bursts_SeekIntoADormantGap_MatchesPlayingThrough")]
    [TestCase(130, TestName = "Bursts_SeekAfterTheWake_MatchesPlayingThrough")]
    [TestCase(170, TestName = "Bursts_SeekAfterTheStop_MatchesPlayingThrough")]
    public void Bursts_SeekToATick_MatchesPlayingThroughToIt(int target)
    {
        ParticleBurst burst = new(
            1, Falling, new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ), 100,
            StopTick: 150)
        {
            DormantAt = static at => at is >= 110 and < 125,
        };

        ParticleEffects played = new();

        for (int tick = 100; tick <= target; tick++)
        {
            played.Bursts([burst], Interval, null, tick);
        }

        ParticleEffects seeked = new();
        seeked.Bursts([burst], Interval, null, tick: 100);
        seeked.Bursts([burst], Interval, null, tick: target, seeked: true);

        ParticleStore a = played.BurstParticles(1)!;
        ParticleStore b = seeked.BurstParticles(1)!;

        a.Count.ShouldBeGreaterThan(0, "the control: there is something to compare");
        b.Count.ShouldBe(a.Count);
        b.Age.ShouldBe(a.Age, 1e-5f);

        for (int index = 0; index < a.Count; index++)
        {
            Vector3.Distance(a.PositionOf(index), b.PositionOf(index)).ShouldBeLessThan(1e-3f, $"particle {index}");
        }
    }

    /// <summary>Emits for ever and falls: each particle lives two seconds under 800 units a second of gravity.</summary>
    private static ParticleSystem Falling => Beam with
    {
        Name = "test_falling",
        Initializers =
        [
            new ParticleFunction("Lifetime Random", "life", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["lifetime_min"] = new(DmxAttributeType.Real, 2d),
                ["lifetime_max"] = new(DmxAttributeType.Real, 2d),
            }),
        ],
        Operators =
        [
            new ParticleFunction("Movement Basic", "move", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["gravity"] = new(DmxAttributeType.Vector3, Vector: new Vector4(0f, 0f, -800f, 0f)),
            }),
            new ParticleFunction("Lifespan Decay", "decay", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
        ],
    };

    /// <summary>A beam's shape: emits for ever, each particle lives half a second.</summary>
    private static readonly ParticleSystem Beam = new(
        Name: "test_beam",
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
        Initializers:
        [
            new ParticleFunction("Lifetime Random", "life", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["lifetime_min"] = new(DmxAttributeType.Real, 0.5d),
                ["lifetime_max"] = new(DmxAttributeType.Real, 0.5d),
            }),
        ],
        Operators: [new ParticleFunction("Lifespan Decay", "decay", new Dictionary<string, DmxValue>(StringComparer.Ordinal))],
        Renderers: [],
        Children: [],
        Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal));

    private static ParticleBurst Burst(long key, int tick, float x = 0f) =>
        new(
            key,
            LongLived,
            new ParticleControlPoint(
                new Vector3(x, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ),
            tick);

    /// <summary>A burst of a system with no emitters, which is finished on its first step.</summary>
    private static ParticleBurst Finished(long key, int tick) =>
        new(
            key,
            LongLived with { Name = "test_finished", Emitters = [] },
            new ParticleControlPoint(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ),
            tick);

    /// <summary>A system that emits a particle a minute for an hour, so it is never finished and barely grows.</summary>
    /// <remarks>
    /// The rate was 0, and a continuous emitter at rate 0 may create no more (`MayCreateMoreParticles`, `0x00067430`), so
    /// the engine would call that system finished at once (B557 row 17).
    /// </remarks>
    private static readonly ParticleSystem LongLived = new(
        Name: "test_burst",
        Emitters:
        [
            new ParticleFunction(
                Function: "emit_continuously",
                Name: "emitter",
                Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["emission_rate"] = new(DmxAttributeType.Real, 1d / 60d),
                    ["emission_duration"] = new(DmxAttributeType.Real, 3600d),
                }),
        ],
        Initializers: [],
        Operators: [],
        Renderers: [],
        Children: [],
        Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal));
}
