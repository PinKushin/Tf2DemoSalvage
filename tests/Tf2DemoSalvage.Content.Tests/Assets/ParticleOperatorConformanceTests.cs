using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// The particle operators, and what each assertion is grounded in (B373).
/// </summary>
/// <remarks>
/// **Each pins what a routine of `particles.lib` does**, worked by hand. A parameter's NAME is the one thing these cannot check: a test
/// writes the name the operator reads. `Step_EveryFunctionTheFilesUse_AsksOnlyForAttributesTheyState` checks those (B971).
/// </remarks>
[TestFixture]
public sealed class ParticleOperatorConformanceTests
{
    [Test]
    public void MovementBasic_AParticleWithNoDragOrGravity_CarriesItsStepForwardUnchanged()
    {
        // **Verlet, and this is the assertion that says so** — `particles.h:68` declares PREV_XYZ
        // "for verlet integration", so velocity is implied by the gap between position and
        // previous. A particle one unit ahead of where it was moves one more unit, with no stored
        // velocity anywhere.
        //
        // **An Euler integrator would need a velocity to carry and has none**, so it would leave
        // this particle still. That is the difference this test exists to catch.
        ParticleStore particles = new();

        particles.Add(new Vector3(1f, 0f, 0f), lives: 10f);

        // The previous call was this step's length, so `dt / m_flPreviousDt` is 1 (B494).
        particles.EndCall(1f / 66f);

        // Place it as though it had already travelled one unit along x.
        Step(particles, "Movement Basic", None, seconds: 1f / 66f, previous: new Vector3(0f, 0f, 0f));

        particles.PositionOf(0).X.ShouldBe(2f, 0.0001d);
    }

    /// <remarks>
    /// The carried step is scaled by `dt / m_flPreviousDt`, and a collection that has run no call has 0.05 there (B494): a
    /// fortieth-of-a-second step carries half the gap.
    /// </remarks>
    [Test]
    public void MovementBasic_BeforeAnyCall_ScalesByTheFirstFramesTwentieth()
    {
        ParticleStore particles = new();

        particles.Add(new Vector3(1f, 0f, 0f), lives: 10f);

        Step(particles, "Movement Basic", None, seconds: 0.025f, previous: Vector3.Zero);

        particles.PositionOf(0).X.ShouldBe(1.5f, 1e-5d);
    }

    [Test]
    public void MovementBasic_WithGravity_AddsItScaledByTheSquareOfTheStep()
    {
        // Verlet applies an acceleration as `a * dt²`, not `a * dt` — a distinction invisible at
        // one fixed step size and glaring at another, which is why the value is asserted rather
        // than the direction.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 10f);

        Dictionary<string, DmxValue> gravity = new(StringComparer.Ordinal)
        {
            ["gravity"] = new DmxValue(DmxAttributeType.Vector3, Vector: new Vector4(0f, 0f, -8f, 0f)),
        };

        Step(particles, "Movement Basic", gravity, seconds: 0.5f, previous: Vector3.Zero);

        // -8 * 0.5 * 0.5 = -2
        particles.PositionOf(0).Z.ShouldBe(-2f, 0.0001d);
    }

    [Test]
    public void MovementBasic_WithDrag_CarriesTheEnginesTimeScaledFraction()
    {
        // `C_OP_BasicMovement::Operate` (particles.lib): the step carried is `exp( ln( 1 − drag ) · 29.999998 · dt )`,
        // times `dt / prevDt` — drag is a fraction lost per thirtieth of a second, not per step. At 66 ticks a second
        // and drag 0.1 that carries 0.9533, where `1 − drag` would carry 0.9.
        ParticleStore particles = new();

        particles.Add(new Vector3(1f, 0f, 0f), lives: 10f);

        Dictionary<string, DmxValue> drag = new(StringComparer.Ordinal)
        {
            ["drag"] = new DmxValue(DmxAttributeType.Real, Number: 0.1d),
        };

        particles.EndCall(1f / 66f);
        Step(particles, "Movement Basic", drag, seconds: 1f / 66f, previous: Vector3.Zero);

        particles.PositionOf(0).X.ShouldBe(1f + MathF.Exp(MathF.Log(0.9f) * 29.999998f / 66f), 1e-5d);
    }

    [Test]
    public void LifespanDecay_AParticlePastItsDuration_IsRemovedAndAYoungerOneIsNot()
    {
        // The control is the second particle: an operator that removed everything would pass a
        // test that only checked the first.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 1f);
        particles.Tick(2f);
        particles.Add(Vector3.Zero, lives: 10f);

        Step(particles, "Lifespan Decay", None, seconds: 0f, previous: null);

        particles.Count.ShouldBe(1);
        particles.LifetimeOf(0).ShouldBe(10f);
    }

    /// <remarks>
    /// **`C_OP_FadeOut::Operate`** (`builtin_particle_ops.obj`, B971), a life of 4 and an own alpha of 0.8, worked by hand. The
    /// attribute names are the unpack table's and the files': spaces, not underscores. Smoothstep at ¼ is 0.15625, so 0.8 · 0.84375;
    /// the bias ¼ there is 0.25 / ( 2 · 0.75 + 1 ) = 0.1, so 0.8 · 0.9. *The controls*: before the fade begins the alpha is left as
    /// it was, at 0.3, and with nothing stated the fade is the last quarter.
    /// </remarks>
    /// <param name="age">The particle's age.</param>
    /// <param name="time">Both fade times, or null for none stated.</param>
    /// <param name="proportional">`proportional 0/1`.</param>
    /// <param name="ease">`ease in and out`.</param>
    /// <param name="bias">`fade bias`.</param>
    /// <param name="alpha">The alpha it leaves.</param>
    [TestCase(1.9f, 0.5d, 1d, 1d, 0.5d, 0.3f)]
    [TestCase(2.5f, 0.5d, 1d, 1d, 0.5d, 0.675f)]
    [TestCase(2.5f, 0.5d, 1d, 0d, 0.25d, 0.72f)]
    [TestCase(2.5f, 0.5d, 1d, 0d, 0d, 0.6f)]
    [TestCase(3f, 2d, 0d, 0d, 0.5d, 0.4f)]
    [TestCase(2.9f, null, 1d, 1d, 0.5d, 0.3f)]
    [TestCase(3.5f, null, 1d, 1d, 0.5d, 0.4f)]
    public void AlphaFadeOut_AtAnAge_IsTheEnginesFadeOfItsOwnAlpha(
        float age, double? time, double proportional, double ease, double bias, float alpha)
    {
        ParticleStore particles = Faded(age);
        Dictionary<string, DmxValue> fade = new(StringComparer.Ordinal)
        {
            ["proportional 0/1"] = new DmxValue(DmxAttributeType.Boolean, proportional),
            ["ease in and out"] = new DmxValue(DmxAttributeType.Boolean, ease),
            ["fade bias"] = new DmxValue(DmxAttributeType.Real, bias),
        };

        if (time is { } stated)
        {
            fade["fade out time min"] = new DmxValue(DmxAttributeType.Real, stated);
            fade["fade out time max"] = new DmxValue(DmxAttributeType.Real, stated);
        }

        Step(particles, "Alpha Fade Out Random", fade, seconds: 0f, previous: null);

        // Two reciprocals of twelve bits each (`RCPPS`).
        particles.AlphaOf(0).ShouldBe(alpha, 0.002d);
    }

    /// <remarks>
    /// **`C_OP_FadeIn::Operate`** (B971), as above: up from 0 to its own alpha and not to 1. The curve exponent 2 at half way is
    /// 0.25. *The controls*: past the fade the alpha is left at 0.3, and with nothing stated the fade is the first quarter.
    /// </remarks>
    /// <param name="age">The particle's age.</param>
    /// <param name="time">Both fade times, or null for none stated.</param>
    /// <param name="proportional">`proportional 0/1`.</param>
    /// <param name="curve">`fade in curve exponent`.</param>
    /// <param name="alpha">The alpha it leaves.</param>
    [TestCase(2.1f, 0.5d, 1d, 0d, 0.3f)]
    [TestCase(0.5f, 0.5d, 1d, 0d, 0.125f)]
    [TestCase(1f, 2d, 0d, 0d, 0.4f)]
    [TestCase(1f, 0.5d, 1d, 2d, 0.2f)]
    [TestCase(1.1f, null, 1d, 0d, 0.3f)]
    [TestCase(0.5f, null, 1d, 0d, 0.4f)]
    public void AlphaFadeIn_AtAnAge_IsTheEnginesFadeOfItsOwnAlpha(float age, double? time, double proportional, double curve, float alpha)
    {
        ParticleStore particles = Faded(age);
        Dictionary<string, DmxValue> fade = new(StringComparer.Ordinal)
        {
            ["proportional 0/1"] = new DmxValue(DmxAttributeType.Boolean, proportional),
            ["fade in curve exponent"] = new DmxValue(DmxAttributeType.Real, curve),
        };

        if (time is { } stated)
        {
            fade["fade in time min"] = new DmxValue(DmxAttributeType.Real, stated);
            fade["fade in time max"] = new DmxValue(DmxAttributeType.Real, stated);
        }

        Step(particles, "Alpha Fade In Random", fade, seconds: 0f, previous: null);

        particles.AlphaOf(0).ShouldBe(alpha, 0.0005d);
    }

    /// <summary>A fade's time is the particle's own draw between the two bounds, the running operator's, the same every step (B971).</summary>
    [Test]
    public void AlphaFadeOut_WithARange_DrawsItsTimeByTheOperatorsPlaceInTheStep()
    {
        const int place = 34;
        float time = 0.2f + (0.6f * ParticleRandom.Sample(0, 0, place));
        ParticleStore particles = Faded(3.6f);
        particles.OperatorDraws = place;
        float through = (0.9f - (1f - time)) / time;

        Step(
            particles,
            "Alpha Fade Out Random",
            new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["fade out time min"] = new DmxValue(DmxAttributeType.Real, 0.2d),
                ["fade out time max"] = new DmxValue(DmxAttributeType.Real, 0.8d),
                ["ease in and out"] = new DmxValue(DmxAttributeType.Boolean, 0d),
            },
            seconds: 0f,
            previous: null);

        particles.AlphaOf(0).ShouldBe(0.8f * (1f - through), 0.002d);
    }

    /// <summary>One particle of life 4, its own alpha 0.8 and its present one 0.3, at an age.</summary>
    private static ParticleStore Faded(float age)
    {
        ParticleStore particles = new();
        particles.Add(Vector3.Zero, lives: 4f);
        particles.AlphaAtBirth[0] = 0.8f;
        particles.Alpha[0] = 0.3f;
        particles.Tick(age);

        return particles;
    }

    /// <remarks>
    /// **`C_OP_ColorInterpolate::Operate`** (B971): nothing when the two times are equal, and eased when `ease_in_and_out` is not
    /// stated. From 200 to 0 at a quarter: eased 200 · 0.84375, straight 200 · 0.75.
    /// </remarks>
    /// <param name="start">`fade_start_time`.</param>
    /// <param name="end">`fade_end_time`.</param>
    /// <param name="ease">`ease_in_and_out`, or null for unstated.</param>
    /// <param name="red">The red it leaves.</param>
    [TestCase(0d, 1d, null, 168.75f)]
    [TestCase(0d, 1d, 0d, 150f)]
    [TestCase(0.1d, 0.1d, null, 200f)]
    public void ColorFade_AQuarterThrough_IsTheEnginesColor(double start, double end, double? ease, float red)
    {
        ParticleStore particles = Faded(1f);
        particles.Tint[0] = particles.TintAtBirth[0] = new Vector3(200f, 0f, 0f);
        Dictionary<string, DmxValue> fade = new(StringComparer.Ordinal)
        {
            ["color_fade"] = new DmxValue(DmxAttributeType.Colour, Vector: new Vector4(0f, 0f, 0f, 255f)),
            ["fade_start_time"] = new DmxValue(DmxAttributeType.Real, start),
            ["fade_end_time"] = new DmxValue(DmxAttributeType.Real, end),
        };

        if (ease is { } stated)
        {
            fade["ease_in_and_out"] = new DmxValue(DmxAttributeType.Boolean, stated);
        }

        Step(particles, "Color Fade", fade, seconds: 0f, previous: null);

        particles.Tint[0].X.ShouldBe(red, 0.01f);
    }

    /// <remarks>
    /// `CheckIfOperatorShouldRun` and `FadeInOut` (`particles.obj`, B971), each line of them: shut before its start and past its end,
    /// ramped at both ends, open for good with no end, and with a period the clock a fraction of it that starts again.
    /// </remarks>
    [TestCase(0f, 0f, 0f, 0f, 0f, 5f, 1f)]
    [TestCase(1f, 1f, 0f, 0f, 0f, 0.9f, 0f)]
    [TestCase(1f, 1f, 0f, 0f, 0f, 1f, 1f)]
    [TestCase(1f, 3f, 0f, 0f, 0f, 1.5f, 0.25f)]
    [TestCase(0f, 0f, 2f, 4f, 0f, 3.5f, 0.25f)]
    [TestCase(0f, 0f, 2f, 4f, 0f, 4.1f, 0f)]
    [TestCase(0f, 0f, 0.5f, 0.5f, 0f, 0.5f, 1f)]
    [TestCase(0.5f, 0.5f, 0f, 0f, 4f, 9f, 0f)]
    [TestCase(0.5f, 0.5f, 0f, 0f, 4f, 11f, 1f)]
    public void Strength_AtATime_IsTheEnginesWindow(
        float startIn, float endIn, float startOut, float endOut, float period, float time, float strength) =>
        new OperatorWindow(startIn, endIn, startOut, endOut, period).Strength(time).ShouldBe(strength, 1e-5f);

    /// <remarks>
    /// **The definition's own constants are what a particle is born with** (`CParticleCollection::Init`, B971), and its blue is its
    /// GREEN: one byte stored in two channels. *The control*: a definition stating none is white, opaque and of radius 5.
    /// </remarks>
    [Test]
    public void Spawn_WithNoInitializer_TakesTheDefinitionsConstants()
    {
        ParticleStore stated = Born(new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["radius"] = new DmxValue(DmxAttributeType.Real, 3d),
            ["color"] = new DmxValue(DmxAttributeType.Colour, Vector: new Vector4(10f, 20f, 30f, 51f)),
            ["rotation"] = new DmxValue(DmxAttributeType.Real, 2d),
            ["sequence_number"] = new DmxValue(DmxAttributeType.Whole, 4d),
        });
        ParticleStore plain = Born(None);

        (stated.RadiusOf(0), stated.Tint[0], stated.AlphaAtBirth[0], stated.RotationOf(0), stated.SequenceOf(0))
            .ShouldBe((3f, new Vector3(10f, 20f, 20f), 0.2f, 2f, 4));
        (plain.RadiusOf(0), plain.Tint[0], plain.AlphaOf(0)).ShouldBe((5f, new Vector3(255f, 255f, 255f), 1f));

        static ParticleStore Born(IReadOnlyDictionary<string, DmxValue> parameters)
        {
            ParticleStore store = new();
            ParticleSystems.Spawn(Of([], parameters: parameters), store, ParticleControlPoint.Unset, 1f, 1f / 66f);

            return store;
        }
    }

    /// <remarks>
    /// **An operator outside its window does not run, one inside runs at its strength, and each that runs moves the next one's draws
    /// 17 on**, built here or not (`Simulate`, B971). The fade's time is drawn, so its alpha says which entry it read.
    /// </remarks>
    /// <param name="before">The operator listed first.</param>
    /// <param name="start">Its `operator start fadein`.</param>
    /// <param name="place">The entry the fade then draws.</param>
    [TestCase("Movement Basic", 0d, 17)]
    [TestCase("Rotation Basic", 0d, 17)]
    [TestCase("Movement Basic", 9d, 0)]
    [TestCase("Set Control Point To Player", 0d, 0)]
    public void Step_AnOperatorBeforeADrawingOne_MovesItsDrawWhenItRuns(string before, double start, int place)
    {
        ParticleFunction first = new(before, before, new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["operator start fadein"] = new DmxValue(DmxAttributeType.Real, start),
            ["operator end fadein"] = new DmxValue(DmxAttributeType.Real, start),
        });
        ParticleFunction fade = new("Alpha Fade In Random", "fade", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["fade in time min"] = new DmxValue(DmxAttributeType.Real, 2d),
            ["fade in time max"] = new DmxValue(DmxAttributeType.Real, 4d),
            ["proportional 0/1"] = new DmxValue(DmxAttributeType.Boolean, 0d),
            ["fade in curve exponent"] = new DmxValue(DmxAttributeType.Real, 1d),
        });
        const int seed = 7;
        ParticleEffect effect = new(
            Of([first, fade], new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["initial_particles"] = new DmxValue(DmxAttributeType.Whole, 1d),
            }),
            seed: seed);

        effect.Step(ParticleControlPoint.Unset, 0.1f);

        float time = 2f + (2f * ParticleRandom.Sample(effect.Particles.Seed, effect.Particles.IdOf(0), place));
        effect.Particles.AlphaOf(0).ShouldBe(0.1f / time, 0.0002d);
    }

    /// <summary>An emitter outside its window emits nothing, and inside emits by its strength (`Simulate`, `C_OP_ContinuousEmitter::Emit`, B971).</summary>
    /// <param name="start">Its `operator start fadein`.</param>
    /// <param name="end">Its `operator end fadein`.</param>
    /// <param name="made">The particles after a tenth of a second at 100 a second.</param>
    [TestCase(0d, 0d, 10)]
    [TestCase(1d, 1d, 0)]
    [TestCase(0d, 0.2d, 5)]
    public void Step_AnEmitterWithAWindow_EmitsByItsStrength(double start, double end, int made)
    {
        ParticleSystem system = Of([]) with
        {
            Emitters =
            [
                new ParticleFunction("emit_continuously", "emit", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
                {
                    ["emission_rate"] = new DmxValue(DmxAttributeType.Real, 100d),
                    ["operator start fadein"] = new DmxValue(DmxAttributeType.Real, start),
                    ["operator end fadein"] = new DmxValue(DmxAttributeType.Real, end),
                }),
            ],
        };
        ParticleEffect effect = new(system);

        effect.Step(ParticleControlPoint.Unset, 0.1001f);

        effect.Particles.Count.ShouldBe(made);
    }

    private static ParticleSystem Of(IReadOnlyList<ParticleFunction> operators, IReadOnlyDictionary<string, DmxValue>? parameters = null) =>
        new("test", [], [], operators, [], [], parameters ?? None);

    /// <summary>A file's old or differently cased name is found by its registered one (`ParseOperators`, B971).</summary>
    /// <param name="stated">The file's name.</param>
    /// <param name="registered">The operator's.</param>
    [TestCase("alpha_fade", "Alpha Fade and Decay")]
    [TestCase("ALPHA_FADE", "Alpha Fade and Decay")]
    [TestCase("lifetime from sequence", "Lifetime From Sequence")]
    [TestCase("move particles between 2 control points", "Move Particles Between 2 Control Points")]
    [TestCase("movement basic", "Movement Basic")]
    [TestCase("Emit_Continuously", "emit_continuously")]
    [TestCase("cull relative to model", "Cull relative to model")]
    [TestCase("not an operator", "not an operator")]
    public void Registered_AStatedName_IsTheOperatorsOwn(string stated, string registered) =>
        ParticleFunctionNames.Registered(stated).ShouldBe(registered);

    [Test]
    public void RadiusScale_WithNeitherScaleDeclared_LeavesTheRadiusAlone()
    {
        // **Absent must not mean zero here or every particle would vanish**, which is the sentinel
        // trap this codebase keeps meeting. Both scales default to 1.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(2f);

        Step(particles, "Radius Scale", None, seconds: 0f, previous: null);

        particles.RadiusOf(0).ShouldBe(1f, 0.0001d);
    }

    [Test]
    public void RadiusScale_RunEveryStepAsTheEngineDoes_DoesNotCompoundItsOwnOutput()
    {
        // **The defect a one-step test cannot see, and it was found by running Valve's own
        // rockettrail definition for twenty steps: the radius reached 265.**
        //
        // An operator runs every frame, so one that reads the CURRENT radius and multiplies it
        // writes its own input next step. `particles.h:602` names the mechanism that avoids it —
        // `GetReadInitialAttributes`, "used when an operator needs to read the attributes of a
        // particle at spawn time" — so a scale reads the spawn radius and writes the current one.
        //
        // Twenty steps at a scale of 2 must therefore end at 2, not at 2^20.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 100f);

        Dictionary<string, DmxValue> doubled = new(StringComparer.Ordinal)
        {
            ["radius_start_scale"] = new DmxValue(DmxAttributeType.Real, 2d),
            ["radius_end_scale"] = new DmxValue(DmxAttributeType.Real, 2d),
        };

        for (int step = 0; step < 20; step++)
        {
            Step(particles, "Radius Scale", doubled, seconds: 0f, previous: null);
        }

        particles.RadiusOf(0).ShouldBe(2f, 0.0001d);
    }

    // **`C_OP_InterpolateRadius::Operate`, read out of `particles.lib`** (`builtin_particle_ops.obj`, by name; B523).
    // The operator behind `Radius Scale`, with its members at +0x38 start_time, +0x3c end_time, +0x40 and +0x44 the two
    // scales, +0x48 ease_in_and_out, +0x4c scale_bias and +0x50 the bias's precalculated parameter. Per lane:
    //
    //     if ( start_time < end_time ):
    //         life = age · rcp( lifetime )
    //         if ( lifetime > 0 and start_time ≤ life < end_time ):
    //             t = ( life − start_time ) / ( end_time − start_time )
    //             ease:              t = 3t² − 2t³
    //             else bias != 0.5:  t = t / ( ( 1 / bias − 2 ) · ( 1 − t ) + 1 )      — ssemath.h:3153-3165, BiasSIMD
    //             radius = ( start + ( end − start ) · t ) · radius at birth
    //     outside the window the radius is NOT WRITTEN
    //
    // B373 carried this as *interpolated* — a straight line over the whole life — and three parameters were unread.

    private static Dictionary<string, DmxValue> RadiusScaleOf(
        double start, double end, double bias = 0.5d, double from = 0d, double to = 1d, bool ease = false) =>
        new(StringComparer.Ordinal)
        {
            ["radius_start_scale"] = new DmxValue(DmxAttributeType.Real, start),
            ["radius_end_scale"] = new DmxValue(DmxAttributeType.Real, end),
            ["scale_bias"] = new DmxValue(DmxAttributeType.Real, bias),
            ["start_time"] = new DmxValue(DmxAttributeType.Real, from),
            ["end_time"] = new DmxValue(DmxAttributeType.Real, to),
            ["ease_in_and_out"] = new DmxValue(DmxAttributeType.Boolean, ease ? 1d : 0d),
        };

    /// <remarks>
    /// **The medigun beam's glow on its patient**: `medicgun_beam_blue_healing` scales 5 to 1 with a bias of 0.05, so
    /// half way through its life the scale is still 4.8 — `0.5 / ( 18 · 0.5 + 1 )` of the way down — where the
    /// straight line had it at 3. The control is the bias of one half, which is the straight line.
    /// </remarks>
    [TestCase(0.05d, 4.8f)]
    [TestCase(0.5d, 3f)]
    [TestCase(0.6d, 2.6f)]
    public void RadiusScale_HalfWayThroughALifeWithABias_IsSchlicksBiasOfTheWay(double bias, float expected)
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 2f);
        particles.Tick(1f);

        Step(particles, "Radius Scale", RadiusScaleOf(5d, 1d, bias), seconds: 0f, previous: null);

        particles.RadiusOf(0).ShouldBe(expected, 0.001d);
    }

    [Test]
    public void RadiusScale_WithEaseInAndOut_TakesTheSmoothStepOfTheWay()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(1f);

        // A quarter of the way: 3 · 0.0625 − 2 · 0.015625 = 0.15625, and the bias is not consulted.
        Step(particles, "Radius Scale", RadiusScaleOf(1d, 5d, bias: 0.05d, ease: true), seconds: 0f, previous: null);

        particles.RadiusOf(0).ShouldBe(1.625f, 0.001d);
    }

    /// <remarks>Before the window, and from its end on, the radius keeps what it had; inside, the way is the window's own.</remarks>
    [TestCase(0.5f, 1f)]
    [TestCase(1.5f, 3f)]
    [TestCase(3f, 1f)]
    public void RadiusScale_WithAWindow_ScalesInsideItAndWritesNothingOutside(float age, float expected)
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(age);

        // The window is a quarter to a half of the life: seconds 1 to 2.
        Step(particles, "Radius Scale", RadiusScaleOf(2d, 4d, from: 0.25d, to: 0.5d), seconds: 0f, previous: null);

        particles.RadiusOf(0).ShouldBe(expected, 0.001d);
    }

    // **`C_OP_FadeAndKill::Operate`, read out of `client.dll`** (`FUN_107aeb00`, B415). These replace two tests that
    // encoded B373's reading — flagged *interpolated* at the time — and the engine contradicts both. Per lane:
    //
    //     life = age · rcp( lifetime )
    //     if ( in_start  ≤ life < in_end  )  alpha = lerp( S(t), initial·start_alpha, initial )
    //     if ( out_start ≤ life < out_end )  alpha = lerp( S(t), initial, initial·end_alpha )
    //     S(t) = 3t² − 2t³ on t clamped to [0, 1]         — 3.0 and 2.0 at 0x10b51fa0 / 0x10b51f90
    //     outside both windows alpha is NOT WRITTEN
    //
    // The old reading had `start_alpha` as the HELD level; it is where the fade-in STARTS, as a fraction of the
    // particle's own alpha. The difference is every explosion's core flash — `start_alpha 0` with an empty fade-in
    // window — which the old reading held at zero for its whole life.

    /// <remarks>
    /// **`rockettrail` does not fade in.** It declares `start_alpha 1` over `0..0.1`, so the fade-in runs from
    /// <c>initial · 1</c> to <c>initial</c> — a constant. The old test asserted 0.5 here, on a rising ramp the engine
    /// never draws; every rocket's smoke began invisible at the rocket and TF2's does not.
    /// </remarks>
    [Test]
    public void AlphaFadeAndDecay_RocketTrailInsideItsFadeIn_HoldsItsOwnAlpha()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 20f);
        particles.Tick(1f);

        Step(particles, "Alpha Fade and Decay", Rocket(), seconds: 0f, previous: null);

        particles.AlphaOf(0).ShouldBe(1f, 0.001d);
    }

    /// <remarks>
    /// **The fade-out is a smoothstep, not a line.** A quarter through `rockettrail`'s life is a sixth of the way
    /// across its `0.1..1` fade-out; <c>S(1/6) = 3/36 − 2/216 = 0.0741</c>, so alpha is <c>0.9259</c> — where a linear
    /// ramp, which the old test asserted, gives 0.8333.
    /// </remarks>
    [Test]
    public void AlphaFadeAndDecay_RocketTrailInsideItsFadeOut_FollowsTheSmoothstep()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(1f);

        Step(particles, "Alpha Fade and Decay", Rocket(), seconds: 0f, previous: null);

        particles.AlphaOf(0).ShouldBe(0.9259259f, 0.0005d);
    }

    /// <remarks>
    /// **An explosion's core flash, which drew nothing.** `Explosion_CoreFlash` declares `start_alpha 0` with
    /// `start_fade_in_time` = `end_fade_in_time` = 0 — an EMPTY window, since the test is <c>in_start ≤ life &lt;
    /// in_end</c> — and a fade-out from 0.7. So until 70% of its life it keeps its initializer's alpha. The old reading
    /// held it at <c>initial · start_alpha</c> = zero, and the heart of every explosion was invisible.
    /// </remarks>
    [Test]
    public void AlphaFadeAndDecay_AnEmptyFadeInWindow_LeavesTheInitializersAlpha()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 1f);
        particles.Tick(0.5f);

        Step(particles, "Alpha Fade and Decay", CoreFlash(), seconds: 0f, previous: null);

        particles.AlphaOf(0).ShouldBe(1f, 0.001d);
    }

    /// <remarks>
    /// **The fade-in runs FROM <c>initial · start_alpha</c> TO <c>initial</c>**, on the smoothstep. A window of
    /// <c>0..0.5</c> sampled at a quarter of the life is halfway across it, and <c>S(0.5) = 0.5</c> — so from 0 to 1 it
    /// is 0.5; at an eighth, <c>S(0.25) = 0.15625</c>, which a linear ramp would put at 0.25.
    /// </remarks>
    [TestCase(1f, 4f, 0.5f)]
    [TestCase(0.5f, 4f, 0.15625f)]
    public void AlphaFadeAndDecay_InsideAFadeIn_RisesOnTheSmoothstep(float age, float lives, float expected)
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: lives);
        particles.Tick(age);

        Step(particles, "Alpha Fade and Decay", Windows(startAlpha: 0d, inFrom: 0d, inTo: 0.5d, outFrom: 0.9d, outTo: 1d),
            seconds: 0f, previous: null);

        particles.AlphaOf(0).ShouldBe(expected, 0.001d);
    }

    /// <remarks>
    /// **Between the windows the operator writes nothing at all** — its stores are masked by the window tests. So an
    /// alpha another operator (or anything) set is left alone. Pinned with a value the initializer never gave, which
    /// an operator that re-held the "held level" would overwrite.
    /// </remarks>
    [Test]
    public void AlphaFadeAndDecay_BetweenItsWindows_WritesNothing()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(2f);
        particles.Fade(0, 0.3f);

        Step(particles, "Alpha Fade and Decay", Windows(startAlpha: 0d, inFrom: 0d, inTo: 0.1d, outFrom: 0.9d, outTo: 1d),
            seconds: 0f, previous: null);

        particles.AlphaOf(0).ShouldBe(0.3f);
    }

    [Test]
    public void ColorFade_ReadsTheSpawnTint_SoItDoesNotConvergeEarly()
    {
        // **Reading the CURRENT tint would make every step a fresh interpolation from wherever the
        // last one landed**, converging on the target far faster than the declared window - the
        // same compounding shape that took a radius to 265, and equally invisible in one step.
        //
        // Ten steps at a fixed halfway point must leave the tint halfway, not at the target.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(2f);

        Dictionary<string, DmxValue> black = new(StringComparer.Ordinal)
        {
            ["color_fade"] = new DmxValue(DmxAttributeType.Colour, Vector: new Vector4(0f, 0f, 0f, 0f)),
            ["fade_start_time"] = new DmxValue(DmxAttributeType.Real, 0d),
            ["fade_end_time"] = new DmxValue(DmxAttributeType.Real, 1d),
        };

        for (int step = 0; step < 10; step++)
        {
            Step(particles, "Color Fade", black, seconds: 0f, previous: null);
        }

        // Halfway from 255 to 0, linear because ease_in_and_out is absent and defaults off.
        particles.TintOf(0).X.ShouldBe(127.5f, 0.01d);
    }

    // **`C_OP_OscillateScalar::Operate`, read out of `client.dll`** (`FUN_107a5220`, B415). Each step adds
    // `rate · dt · SinEst01( arg )` to the chosen field, with `arg = freq · ( multiplier · curtime + phase )`, or
    // `age · rcp( lifetime ) · freq · multiplier + phase` when proportional. `SinEst01SIMD` (`ssemath.h:3129`) is the
    // PARABOLA `x(4 − 4x)` over a period of 2, not a sine — so at an argument of 0.25 it gives exactly 0.75, where a
    // true sine gives 0.7071 and the 0.225-blended `Sin01SIMD` 0.7078.
    //
    // Most cases below hold multiplier 1, curtime 1 and phase 0 so the argument IS the frequency, and rate 2 over a
    // half-second step so the addition IS the sine estimate.

    [TestCase(0.25f, 0.75f)]
    [TestCase(1.25f, -0.75f)]
    [TestCase(-0.25f, -0.75f)]
    [TestCase(2.25f, 0.75f)]
    public void OscillateScalar_AtAnArgument_AddsTheParabolaNotASine(float argument, float expected)
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(1f);

        Step(particles, "Oscillate Scalar", Oscillation(field: 4, frequency: argument, proportional: false),
            seconds: 0.5f, previous: null);

        particles.RotationOf(0).ShouldBe(expected);
    }

    /// <remarks>
    /// **Proportional puts the LIFE FRACTION where the clock was.** Half-way through a two-second life with frequency
    /// 0.5, the argument is about 0.25 and the estimate about 0.75; read off the clock instead it would be 0.5 and 1.
    /// The fraction goes through `rcpps`, hence the tolerance.
    /// </remarks>
    [Test]
    public void OscillateScalar_WhenProportional_ReadsTheLifeFraction()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 2f);
        particles.Tick(1f);

        Step(particles, "Oscillate Scalar", Oscillation(field: 4, frequency: 0.5d, proportional: true),
            seconds: 0.5f, previous: null);

        particles.RotationOf(0).ShouldBe(0.75f, 0.001d);
    }

    [Test]
    public void OscillateScalar_BeforeItsStartTime_WritesNothing()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(1f);

        // A quarter through its life, and the window opens at a half.
        Step(particles, "Oscillate Scalar", Oscillation(field: 4, frequency: 0.25d, proportional: false, start: 0.5d),
            seconds: 0.5f, previous: null);

        particles.RotationOf(0).ShouldBe(0f);
    }

    /// <remarks>ALPHA, field 7 and the default, is the one field clamped to [0, 1] (`MINPS`/`MAXPS` at `0x107a56c8`).</remarks>
    [Test]
    public void OscillateScalar_OnAlpha_ClampsToOne()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(1f);
        particles.Fade(0, 0.9f);

        Step(particles, "Oscillate Scalar", Oscillation(field: 7, frequency: 0.25d, proportional: false),
            seconds: 0.5f, previous: null);

        particles.AlphaOf(0).ShouldBe(1f);
    }

    /// <remarks>
    /// `ALPHA2` (16) is not clamped here, and `s_GenerateData` (`particle_sort.obj`) draws the lowest byte of `ALPHA` · `ALPHA2` · 255: past 1
    /// it starts again from 0 (B1040). The wave's top for half a second at rate 2 adds 1.
    /// </remarks>
    [Test]
    public void OscillateScalar_OnTheSecondAlpha_GoesPastOneAndIsDrawnFromNothingAgain()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 4f);
        particles.Tick(1f);
        particles.SecondAlpha[0] = 0.25f;

        Step(particles, "Oscillate Scalar", Oscillation(field: 16, frequency: 0.5d, proportional: false),
            seconds: 0.5f, previous: null);

        particles.SecondAlpha[0].ShouldBe(1.25f, 1e-5f);
        particles.DrawnAlphaOf(0).ShouldBe(63f / 255f, "318.75 rounds to 319, which is 256 and 63");
    }

    /// <remarks>What a card is drawn at is both alphas, to the nearest 255th (`particles.h:944`); one nothing writes is 1, a new particle's too.</remarks>
    [Test]
    public void RemapScalar_IntoTheSecondAlpha_IsMultipliedIntoWhatIsDrawn()
    {
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 10f);
        particles.Fade(0, 0.5f);
        particles.DrawnAlphaOf(0).ShouldBe(128f / 255f, "the control: 127.5 to the even byte");

        Step(particles, "Remap Scalar", Remap(8, 0f, 1f, 16, 0.4f, 3f), seconds: 0f, previous: null);

        particles.AlphaOf(0).ShouldBe(0.5f);
        particles.DrawnAlphaOf(0).ShouldBe(51f / 255f, "half of 0.4");
        particles.Add(Vector3.Zero, lives: 10f);
        particles.DrawnAlphaOf(1).ShouldBe(1f);
    }

    /// <summary>`Oscillate Scalar` with rate 2, multiplier 1 and phase 0, and a start/end window as life fractions.</summary>
    private static Dictionary<string, DmxValue> Oscillation(
        double field, double frequency, bool proportional, double start = 0d) =>
        new(StringComparer.Ordinal)
        {
            ["oscillation field"] = new DmxValue(DmxAttributeType.Whole, field),
            ["oscillation rate min"] = new DmxValue(DmxAttributeType.Real, 2d),
            ["oscillation rate max"] = new DmxValue(DmxAttributeType.Real, 2d),
            ["oscillation frequency min"] = new DmxValue(DmxAttributeType.Real, frequency),
            ["oscillation frequency max"] = new DmxValue(DmxAttributeType.Real, frequency),
            ["oscillation multiplier"] = new DmxValue(DmxAttributeType.Real, 1d),
            ["oscillation start phase"] = new DmxValue(DmxAttributeType.Real, 0d),
            ["proportional 0/1"] = new DmxValue(DmxAttributeType.Boolean, proportional ? 1d : 0d),
            ["start time min"] = new DmxValue(DmxAttributeType.Real, start),
            ["start time max"] = new DmxValue(DmxAttributeType.Real, start),
        };

    /// <summary>`Explosion_CoreFlash`'s own Alpha Fade and Decay parameters, as the shipped `.pcf` declares them.</summary>
    private static Dictionary<string, DmxValue> CoreFlash() =>
        Windows(startAlpha: 0d, inFrom: 0d, inTo: 0d, outFrom: 0.7d, outTo: 1d, endAlpha: 0d);

    /// <summary>A fade with explicit windows.</summary>
    private static Dictionary<string, DmxValue> Windows(
        double startAlpha, double inFrom, double inTo, double outFrom, double outTo, double endAlpha = 0d) =>
        new(StringComparer.Ordinal)
        {
            ["start_alpha"] = new DmxValue(DmxAttributeType.Real, startAlpha),
            ["end_alpha"] = new DmxValue(DmxAttributeType.Real, endAlpha),
            ["start_fade_in_time"] = new DmxValue(DmxAttributeType.Real, inFrom),
            ["end_fade_in_time"] = new DmxValue(DmxAttributeType.Real, inTo),
            ["start_fade_out_time"] = new DmxValue(DmxAttributeType.Real, outFrom),
            ["end_fade_out_time"] = new DmxValue(DmxAttributeType.Real, outTo),
        };

    /// <summary>The real rockettrail's own Alpha Fade and Decay parameters.</summary>
    private static Dictionary<string, DmxValue> Rocket() =>
        new(StringComparer.Ordinal)
        {
            ["start_alpha"] = new DmxValue(DmxAttributeType.Real, 1d),
            ["end_alpha"] = new DmxValue(DmxAttributeType.Real, 0d),
            ["start_fade_in_time"] = new DmxValue(DmxAttributeType.Real, 0d),
            ["end_fade_in_time"] = new DmxValue(DmxAttributeType.Real, 0.1d),
            ["start_fade_out_time"] = new DmxValue(DmxAttributeType.Real, 0.1d),
            ["end_fade_out_time"] = new DmxValue(DmxAttributeType.Real, 1d),
        };

    /// <remarks>
    /// `C_OP_FadeAndKill::InitParams` (B970): a window ending before it starts ends as it starts, then the two are put in
    /// order. In 0.6 to 0.5 and out 0.2 to 1 become in 0.2 to 0.6 and out 0.6 to 1; raw, there is no fade in at all.
    /// </remarks>
    [TestCase(0.4f, 0.5f)]
    [TestCase(0.8f, 0.5f)]

    // In 0.1 to 0.9 and out 0.2 to 0.5 become in 0.1 to 0.5 and out 0.2 to 0.9: at 0.55 the out alone writes, half way.
    [TestCase(0.55f, 0.5f, 0.1d, 0.9d, 0.2d, 0.5d)]

    // Out 0.9 to 0.4 ends at 0.9 and not at the in's 0.6: at 0.5 the in is five sixths up, 0.926, where 0.4 would end it.
    [TestCase(0.5f, 0.926f, 0d, 0.6d, 0.9d, 0.4d)]
    public void AlphaFadeAndDecay_WindowsOutOfOrder_ArePutInOrder(
        float at, float alpha, double inFrom = 0.6d, double inTo = 0.5d, double outFrom = 0.2d, double outTo = 1d)
    {
        ParticleStore particles = new();
        particles.Add(Vector3.Zero, lives: 1f);
        particles.Tick(at);

        Step(particles, "Alpha Fade and Decay", Windows(startAlpha: 0d, inFrom, inTo, outFrom, outTo), seconds: 0f, previous: null);

        particles.Alpha[0].ShouldBe(alpha, 0.01f);
    }

    [Test]
    public void All_EveryOperator_IsFoundByTheNameAPcfUses()
    {
        // The registry is keyed by `functionName` because that is all a `.pcf` carries. A mismatch
        // between the key and the name in the file is silent - the operator simply never runs.
        IReadOnlyDictionary<string, IParticleOperator> all = ParticleOperators.All();

        all.ShouldContainKey("Movement Basic");
        all.ShouldContainKey("Lifespan Decay");
        all.ShouldContainKey("Alpha Fade Out Random");
        all.ShouldContainKey("Oscillate Scalar");

        foreach ((string named, IParticleOperator one) in all)
        {
            one.Named.ShouldBe(named);
        }
    }

    [Test]
    public void RemapScalar_CreationTimeToRadius_IsTheClampedLine()
    {
        // `C_OP_RemapScalar::Operate` (particles.lib): t = clamp( (in − inMin) / (inMax − inMin) ), out = lerp( outMin,
        // outMax, t ). `rocketjump_smoke`'s own mapping: born 0..2 s → radius 11..5.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 10f);
        particles.Tick(1f);
        particles.Add(Vector3.Zero, lives: 10f);
        particles.Tick(2f);
        particles.Add(Vector3.Zero, lives: 10f);

        Step(particles, "Remap Scalar", Remap(8, 0f, 2f, 3, 11f, 5f), seconds: 0f, previous: null);

        particles.RadiusOf(0).ShouldBe(11f, 1e-5d);
        particles.RadiusOf(1).ShouldBe(8f, 1e-5d);
        particles.RadiusOf(2).ShouldBe(5f, 1e-5d, "born at 3 s, past the input's maximum");
    }

    [Test]
    public void RemapScalar_EqualInputBounds_IsAStepAtThem()
    {
        // `if ( inMin == inMax ) out = ( in >= inMax ) ? outMax : outMin` — no division.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 10f);
        particles.Tick(1f);
        particles.Add(Vector3.Zero, lives: 10f);

        Step(particles, "Remap Scalar", Remap(8, 1f, 1f, 3, 2f, 7f), seconds: 0f, previous: null);

        particles.RadiusOf(0).ShouldBe(2f);
        particles.RadiusOf(1).ShouldBe(7f);
    }

    [Test]
    public void RemapScalar_IntoAlpha_ClampsItsOutputBoundsToOne()
    {
        // An output field in the mask `0x10080` — ALPHA (7) and ALPHA2 (16) — has both bounds clamped to [0, 1]
        // before the line is drawn.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 10f);

        Step(particles, "Remap Scalar", Remap(8, 0f, 1f, 7, -1f, 3f), seconds: 0f, previous: null);

        particles.AlphaOf(0).ShouldBe(0f, "born at 0, so the clamped minimum");
    }

    [Test]
    public void RemapScalar_NothingDeclared_MapsAlphaOntoRadius()
    {
        // The unpack defaults: input field 7 (alpha) over 0..1, output field 3 (radius) over 0..1.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 10f);
        particles.Alpha[0] = 0.25f;

        Step(particles, "Remap Scalar", None, seconds: 0f, previous: null);

        particles.RadiusOf(0).ShouldBe(0.25f, 1e-6d);
    }

    [Test]
    public void RotationSpinRoll_NoStopTime_TurnsByTheRateAsRevolutionsModTwoPi()
    {
        // `CGeneralSpin::InitParams` converts `spin_rate_degrees` to radians, and `Operate` then takes that as
        // REVOLUTIONS: `drot = fmod( dt · |rate · 2π|, 2π )` when `spin_stop_time` is 0. 36° is 0.6283 rad, so a half
        // second turns 0.5 · 0.6283 · 2π = 1.9739 rad — not the 0.314 the parameter's name suggests.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 10f);

        Step(particles, "Rotation Spin Roll", Spin(36, 0, 0f), seconds: 0.5f, previous: null);

        particles.RotationOf(0).ShouldBe(0.5f * float.DegreesToRadians(36f) * MathF.Tau, 1e-5d);
    }

    [Test]
    public void RotationSpinRoll_WithAStopTime_SlowsAcrossThatFractionOfTheLife()
    {
        // `factor = max( 0, 1 − ( now − born ) / ( stop · life ) )`: half way through a stop window of 0.5 of a
        // 2-second life, the turn is halved; no `fmod` once a stop time is set.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 2f);
        particles.Tick(0.5f);

        Step(particles, "Rotation Spin Roll", Spin(36, 0, 0.5f), seconds: 0.5f, previous: null);

        particles.RotationOf(0).ShouldBe(0.5f * 0.5f * float.DegreesToRadians(36f) * MathF.Tau, 1e-5d);
    }

    [Test]
    public void RotationSpinRoll_PastTwoPi_WrapsBack()
    {
        // `if ( rot >= 2π ) rot −= 2π`.
        ParticleStore particles = new();

        particles.Add(Vector3.Zero, lives: 10f);
        particles.Rotation[0] = 6f;

        Step(particles, "Rotation Spin Roll", Spin(36, 0, 0f), seconds: 0.5f, previous: null);

        particles.RotationOf(0).ShouldBe(6f + (0.5f * float.DegreesToRadians(36f) * MathF.Tau) - MathF.Tau, 1e-4d);
    }

    private static Dictionary<string, DmxValue> Spin(int degrees, int minimum, float stop) =>
        new(StringComparer.Ordinal)
        {
            ["spin_rate_degrees"] = new DmxValue(DmxAttributeType.Whole, Number: degrees),
            ["spin_rate_min"] = new DmxValue(DmxAttributeType.Whole, Number: minimum),
            ["spin_stop_time"] = new DmxValue(DmxAttributeType.Real, Number: stop),
        };

    private static Dictionary<string, DmxValue> Remap(
        int input, float inputMinimum, float inputMaximum, int output, float outputMinimum, float outputMaximum) =>
        new(StringComparer.Ordinal)
        {
            ["input field"] = new DmxValue(DmxAttributeType.Whole, Number: input),
            ["input minimum"] = new DmxValue(DmxAttributeType.Real, Number: inputMinimum),
            ["input maximum"] = new DmxValue(DmxAttributeType.Real, Number: inputMaximum),
            ["output field"] = new DmxValue(DmxAttributeType.Whole, Number: output),
            ["output minimum"] = new DmxValue(DmxAttributeType.Real, Number: outputMinimum),
            ["output maximum"] = new DmxValue(DmxAttributeType.Real, Number: outputMaximum),
        };

    /// <summary>An operator that declares nothing, so every parameter takes its default.</summary>
    private static readonly Dictionary<string, DmxValue> None = new(StringComparer.Ordinal);

    /// <summary>Runs one operator over the store, optionally placing the particle's previous point.</summary>
    private static void Step(
        ParticleStore particles,
        string named,
        IReadOnlyDictionary<string, DmxValue> parameters,
        float seconds,
        Vector3? previous)
    {
        if (previous is { } was)
        {
            particles.Previous[0] = was;
        }

        ParticleOperators.All()[named].Operate(
            particles, new ParticleFunction(named, named, parameters), seconds);
    }
}
