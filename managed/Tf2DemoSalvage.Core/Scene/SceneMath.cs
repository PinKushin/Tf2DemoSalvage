using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The engine's own arithmetic on a networked value: `interpolatedvar.h` and `lerp_functions.h`'s curves, a cycle's wrap, and
/// what a model reference names.
/// </summary>
public static class SceneMath
{
    /// <summary><c>MAXSTUDIOPOSEPARAM</c> (<c>studio.h</c>), the engine's pose-parameter array length.</summary>
    internal const int MaxStudioPoseParameters = 24;

    /// <summary><c>MAXSTUDIOBONECTRLS</c> (<c>studio.h</c>), the length of <c>m_flEncodedController</c>.</summary>
    internal const int MaxStudioBoneControllers = 4;

    /// <summary>TF2's tick interval, and the fallback when a demo states none.</summary>
    /// <remarks>
    /// Every demo in the corpus measures 66.67 ticks a second, era specimens included, so this is
    /// the observed rate rather than an assumed one — and a header that states nothing is a real
    /// case (`docs/memory/a-header-written-last-is-absent.md`).
    /// </remarks>
    public const double Tf2TickInterval = 0.015d;

    /// <summary>TF2's <c>cl_interp</c> default, which is what a demo is replayed at.</summary>
    /// <remarks>
    /// <c>GetClientInterpAmount</c> (`cdll_bounded_cvars.cpp:127`) takes
    /// <c>MAX( cl_interp, cl_interp_ratio / cl_updaterate )</c>; at TF2's defaults that is
    /// <c>MAX( 0.1, 2/66 )</c> = 0.1. A recording does not carry the recorder's own cvars, so this
    /// is the setting a viewer has to assume.
    /// </remarks>
    public const double DefaultInterpolation = 0.1d;

    /// <summary>How many ticks behind the present an entity is drawn.</summary>
    /// <param name="intervalPerTick">The demo's seconds per tick; non-positive falls back to TF2's.</param>
    /// <param name="interpolation">The client's interp amount in seconds.</param>
    /// <returns>The delay in ticks.</returns>
    /// <remarks>
    /// **Valve's arithmetic, term for term** — <c>TIME_TO_TICKS( dt )</c> is
    /// <c>(int)( 0.5f + dt / TICK_INTERVAL )</c> (`shareddefs.h:17`), which rounds to NEAREST
    /// rather than truncating, and <c>GetInterpolationAmount</c> adds <c>serverTickMultiple</c>
    /// afterwards — one, except on a server simulating alternate ticks.
    ///
    /// Kept in TICKS rather than converted back to time because this class indexes keyframes by
    /// tick; the engine's `TICKS_TO_TIME` on the way out is for a caller that wants seconds.
    /// </remarks>
    public static int DelayTicksFor(
        double intervalPerTick, double interpolation = DefaultInterpolation)
    {
        double interval = intervalPerTick > 0d ? intervalPerTick : Tf2TickInterval;

        return (int)(0.5d + (interpolation / interval)) + 1;
    }

    /// <summary>
    /// `FrameAdvance`'s end (`c_baseanimating.cpp:5533-5544`): out of [0, 1) a looping cycle loses its whole part, any other
    /// clamps to 0 or 1 (B726). The one implementation (review 5, Fable). A finished one-shot ends at ONE and a loop played
    /// backwards stays NEGATIVE — truncation toward zero with no `+1`, not `StudioSequences.ClampCycle`; the bones bring it
    /// into range themselves (`StudioSequences.FrameAt`).
    /// </summary>
    /// <param name="cycle">The advanced cycle.</param>
    /// <param name="loops">Whether the sequence loops.</param>
    /// <returns>The cycle `SetCycle` stores.</returns>
    public static float FrameAdvanceCycle(float cycle, bool loops)
    {
        if (cycle is >= 0f and < 1f)
        {
            return cycle;
        }

        if (loops)
        {
            return cycle - (int)cycle;
        }

        return cycle < 0f ? 0f : 1f;
    }

    /// <summary>Works out what a model reference names.</summary>
    /// <param name="modelPath">The reference, as <c>modelprecache</c> carried it.</param>
    /// <returns>The kind, or <see cref="SceneModelKind.Unknown"/> for anything unrecognised.</returns>
    /// <remarks>
    /// **Unknown rather than a default of Studio.** A reference this does not recognise is a fact
    /// about the corpus worth surfacing — both kinds beyond <c>.mdl</c> were found exactly this
    /// way, by something refusing to classify them. Defaulting would have hidden both.
    /// </remarks>
    public static SceneModelKind Classify(string modelPath)
    {
        if (string.IsNullOrEmpty(modelPath))
        {
            return SceneModelKind.Unknown;
        }

        // **Two spellings of one kind.** `*N` is an inline submodel and `maps/<name>.bsp` is
        // submodel zero, the world itself; both are mod_brush and the engine tells them apart by
        // which submodel they name, not by type. The world reference only started arriving here
        // once instance baselines were applied (B132) — CWorld sends its model index once, in its
        // class baseline, and never again — so this looked for a long time like a kind that did
        // not exist. What keeps the world off the screen is C_BaseEntity::ShouldDraw's
        // `index != 0`, at c_baseentity.cpp:1450, not anything about its model.
        if (modelPath.StartsWith('*') ||
            modelPath.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase))
        {
            return SceneModelKind.Brush;
        }

        if (modelPath.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase))
        {
            return SceneModelKind.Studio;
        }

        // **Two extensions for one kind.** ".spr" is the Quake-descended sprite format Source
        // inherited; ".vmt" is a material used as one. Both are mod_sprite to the engine, and the
        // corpus carries both - .vmt on the 2008 demo, .spr on a 2026 one, so this is not an era
        // split and neither can be treated as legacy.
        return modelPath.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase) ||
               modelPath.EndsWith(".spr", StringComparison.OrdinalIgnoreCase)
            ? SceneModelKind.Sprite
            : SceneModelKind.Unknown;
    }

    /// <summary>Which of Valve's model types a path and item name.</summary>
    internal static SceneModelKind KindOf(string modelPath, int? itemDefinitionIndex) =>
        modelPath.Length == 0 && itemDefinitionIndex is not null
            ? SceneModelKind.Studio
            : Classify(modelPath);

    /// <summary>
    /// Whether the classes' `ComputeClientSideAnimationFlags` is `C_DynamicProp`'s (<c>c_props.cpp:104-117</c>):
    /// `C_BasePropDoor` inherits it (<c>:121</c>), and so does the choreo vehicle.
    /// </summary>
    /// <param name="className">The networked class.</param>
    /// <returns>True for those classes; every other `C_BaseAnimating` always has the flag (<c>c_baseanimating.cpp:5129-5132</c>).</returns>
    public static bool HasDynamicPropFlags(string className) =>
        className is "CDynamicProp" or "CBasePropDoor" or "CPropVehicleChoreoGeneric";

    /// <summary>Hermite through three samples, or linear when there is no third.</summary>
    /// <remarks>
    /// **<c>Lerp_Hermite</c> from <c>lerp_functions.h</c>**, transcribed:
    ///
    /// <code>
    /// T d1 = p1 - p0;
    /// T d2 = p2 - p1;
    /// output  = p1 * (2*tCube-3*tSqr+1);
    /// output += p2 * (-2*tCube+3*tSqr);
    /// output += d1 * (tCube-2*tSqr+t);
    /// output += d2 * (tCube-tSqr);
    /// </code>
    ///
    /// The tangents come from the differences either side, so a curving path bends through its
    /// updates rather than turning a corner at each one.
    /// </remarks>
    public static float Curve(float? p0, float p1, float p2, float t)
    {
        if (p0 is not { } previous)
        {
            // `Lerp` is `A + (B - A) * flPercent` (`mathlib.h:629-635`); `float.Lerp` rounds differently (B870 review 2).
            return p1 + ((p2 - p1) * t);
        }

        float d1 = p1 - previous;
        float d2 = p2 - p1;

        float tSqr = t * t;
        float tCube = t * tSqr;

        return (p1 * ((2f * tCube) - (3f * tSqr) + 1f)) +
               (p2 * ((-2f * tCube) + (3f * tSqr))) +
               (d1 * (tCube - (2f * tSqr) + t)) +
               (d2 * (tCube - tSqr));
    }

    /// <summary>Hermite for a value that wraps at 1, such as an animation cycle.</summary>
    /// <remarks>
    /// **<c>LoopingLerp_Hermite</c>**, and the second half of it is the interesting part. Raising
    /// <c>p1</c> to reach <c>p2</c> can leave it more than half a cycle from <c>p0</c>, so Valve
    /// re-checks that pair afterwards — its own comment gives the case it was written for:
    /// "important for vars that are decreasing from p0-&gt;p1-&gt;p2 where p1 is fixed up relative
    /// to p2, eg p0 = 0.2, p1 = 0.1, p2 = 0.9".
    ///
    /// Note the threshold here is <c>&gt;</c> where <c>LoopingLerp</c> uses <c>&gt;=</c>. That is
    /// Valve's, kept rather than tidied: an exactly-half-cycle step is treated as a wrap by one
    /// and not by the other, and choosing which is right is not this project's call to make.
    ///
    /// **The re-check's <c>else</c> arm is unreachable, and the arithmetic says so rather than the
    /// corpus.** It is reached only after <c>p1</c> has been raised, which puts it in
    /// <c>[1, 2)</c>; it then asks whether <c>p0 &lt; p1</c>. Two cases, and both answer yes:
    ///
    /// * <c>p0</c> was not raised, so it is still in <c>[0, 1)</c> and below <c>p1</c>;
    /// * <c>p0</c> was raised by the first pass, which happens only when <c>p0 &lt; p1</c> — and
    ///   raising both by one preserves that.
    ///
    /// A third case would need the first pass to have raised <c>p1</c>, but then <c>p1 &gt;= 1</c>
    /// and the <c>p1 &lt; p2</c> test guarding this block cannot hold against a <c>p2</c> in
    /// <c>[0, 1)</c>.
    ///
    /// Kept anyway, because this is a transcription: the arm is in Valve's own
    /// <c>LoopingLerp_Hermite</c> and deleting it would make the two harder to compare for no gain
    /// beyond a coverage line. Noted here so the gap is a recorded conclusion rather than an
    /// oversight — <c>docs/memory/the-denominator-decides-what-can-be-lost.md#an-uncoverable-gap-is-usually-your-reader</c> is the warning
    /// this is answering, and the answer survived it.
    /// </remarks>
    public static float LoopingCurve(float p0, float p1, float p2, float t)
    {
        if (Math.Abs(p1 - p0) > 0.5f)
        {
            if (p0 < p1)
            {
                p0 += 1f;
            }
            else
            {
                p1 += 1f;
            }
        }

        if (Math.Abs(p2 - p1) > 0.5f)
        {
            if (p1 < p2)
            {
                p1 += 1f;

                // Valve's re-check: p1 has moved, so it may now be more than half a cycle from p0.
                if (Math.Abs(p1 - p0) > 0.5f)
                {
                    if (p0 < p1)
                    {
                        p0 += 1f;
                    }
                    else
                    {
                        p1 += 1f;
                    }
                }
            }
            else
            {
                p2 += 1f;
            }
        }

        float value = Curve(p0, p1, p2, t);

        value -= (int)value;

        return value < 0f ? value + 1f : value;
    }

    /// <summary>Interpolates a normalised value that wraps, allowing for it having passed 1.</summary>
    /// <param name="from">The earlier value, 0..1.</param>
    /// <param name="to">The later one.</param>
    /// <param name="fraction">How far between them.</param>
    /// <returns>The blend, back inside 0..1.</returns>
    /// <remarks>
    /// **Valve's <c>LoopingLerp&lt;float&gt;</c>**, from <c>src/game/client/lerp_functions.h</c>:
    ///
    /// <code>
    /// if ( fabs( flTo - flFrom ) >= 0.5f )
    /// {
    ///     if (flFrom &lt; flTo) flFrom += 1.0f; else flTo += 1.0f;
    /// }
    /// float s = flTo * flPercent + flFrom * (1.0f - flPercent);
    /// s = s - (int)(s);
    /// if (s &lt; 0.0f) s = s + 1.0f;
    /// </code>
    ///
    /// The half-cycle threshold is the whole trick: a large gap means the animation looped rather
    /// than jumped, so the smaller value belongs to the next repetition.
    ///
    /// **The same function serves a looping POSE PARAMETER**, which is the other place the engine
    /// reaches for it: <c>CInterpolatedVarArray::_Interpolate</c> (<c>interpolatedvar.h:1333</c>)
    /// picks it per element from the model's <c>Pose.loop</c> flag. There the 0.5 is half the
    /// parameter's whole range rather than half a cycle — 180 degrees for a sentry's
    /// <c>aim_yaw</c>, crossed every time one tracks a target past due south.
    ///
    /// The comparison is <c>&gt;=</c>, so a gap of exactly half wraps. Both directions are the same
    /// distance there and the engine picks this one, which makes it arbitrary and worth pinning
    /// rather than tidying.
    /// </remarks>
    public static float LoopingLerp(float from, float to, float fraction)
    {
        if (Math.Abs(to - from) >= 0.5f)
        {
            if (from < to)
            {
                from += 1f;
            }
            else
            {
                to += 1f;
            }
        }

        float value = (to * fraction) + (from * (1f - fraction));

        value -= (int)value;

        return value < 0f ? value + 1f : value;
    }

    /// <summary>One component of `TimeFixup2_Hermite`'s respaced third sample (<c>interpolatedvar.h:1379-1405</c>).</summary>
    /// <param name="before">The third sample's value, `prev`.</param>
    /// <param name="after">The older of the pair's, `start`.</param>
    /// <param name="longer">`dt1`, the bracketing interval in ticks.</param>
    /// <param name="older">`dt2`, the older interval in ticks; positive, as the caller has checked.</param>
    /// <param name="looping">Whether the component wraps, `m_bLooping[i]`.</param>
    /// <returns>The value the spline reads as its third sample.</returns>
    /// <remarks>
    /// **Shared with the layers' guard** (B876), whose third sample may be one `CheckForLayerChanges` rewrote and so is not
    /// a stored entry.
    /// </remarks>
    public static float Respace(float before, float after, double longer, double older, bool looping)
    {
        // `fabs( dt1 - dt2 ) > 0.0001f`: on whole ticks the same test as equality; on frame seconds the engine's own.
        // Already evenly spaced, the stored entry is the one the spline wants.
        if (Math.Abs(longer - older) <= ChangeEpsilon)
        {
            return before;
        }

        // `Lerp( 1-frac, prev, start )` with `frac = dt1 / dt2`, which places the sample exactly
        // `dt1` before `start` rather than wherever the packet happened to land.
        float toward = 1f - ((float)longer / (float)older);

        // `Lerp` is `A + (B - A) * flPercent` (`mathlib.h:629-635`); `float.Lerp` rounds differently.
        return looping
            ? LoopingLerp(before, after, toward)
            : before + ((after - before) * toward);
    }

    /// <summary>
    /// The engine's changetime epsilon, `0.0001f` (`interpolatedvar.h:711`, `:844`, `:851`, `:1393`).
    /// </summary>
    private const double ChangeEpsilon = 0.0001f;
}
