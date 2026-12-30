using System;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a dissolving body throws off in each frame it is drawn in: `C_EntityDissolve::DrawModel` (`c_entitydissolve.cpp:583-790`, B1303).</summary>
/// <remarks>
/// <code>
/// each hitbox, seen flat as its two sides that face the view (`ComputeRenderInfo`), and pushed 8 units off along it, less as it comes and goes
///     twice, two times in three   a spark that drifts up, for some 0.45 s; twice that and small in the first third of a second
///     3 · how far it is along     a glow, for a tenth of a second
/// </code>
/// *Interpolated*: once a tick, where TF2 does it in every frame it draws, so its count goes with the frame rate; and each tick's is an emitter of its own,
/// where one entity has one, which only the order it is drawn in could tell. *Not here*: the branches of the other three types, which TF2's own dead never
/// are (`DissolveEffect`, `ragdoll_shared.cpp:1096-1134`).
/// </remarks>
public static class DissolveEffects
{
    /// <summary>`g_Material_AR2Glow`.</summary>
    public const string Glow = "effects/combinemuzzle2";

    /// <summary>One frame's.</summary>
    /// <param name="drawn">What was drawn.</param>
    /// <param name="eye">`CurrentViewOrigin()`.</param>
    /// <param name="forward">`CurrentViewForward()`.</param>
    /// <param name="random">`random->RandomFloat`.</param>
    /// <returns>The effect.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ImpactEffect Create(DissolveDraw drawn, Vector3 eye, Vector3 forward, Func<float, float, float> random)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(random);

        EffectDraw draw = new(random);
        ImpactEmitter emitter = new(ImpactEmitterKind.Simple) { SortOrigin = drawn.Origin };

        // `( fadeInPerc >= 1.0f ) ? fadeOutPerc : fadeInPerc`, and the way out has no length.
        float along = ClientDissolves.FadeIn(drawn.Age);
        Vector3 skew = forward * (8f - ((1f - along) * 32f));

        // The age over a length of none, held to 0.75 and 1: one, but in the first frame, where `clamp` makes 0.75 of nothing over nothing
        // (`_mm_max_ss` answers with its second operand, `mathlib.h:109-117`).
        float scale = drawn.Age > 0f ? 1f : 0.75f;
        int glows = (int)Math.Clamp(3f * along, 0f, 3f);
        (byte R, byte G, byte B) color = ((byte)drawn.Color.X, (byte)drawn.Color.Y, (byte)drawn.Color.Z);

        foreach (ModelHitbox box in drawn.Boxes)
        {
            (Vector3 middle, Vector3 across, Vector3 up) = Facing(box, eye);
            across *= 0.75f;
            up *= 0.75f;

            for (int each = 0; each < 2; each++)
            {
                Vector3 at = Somewhere();

                if (draw.Int(0, 2) != 0)
                {
                    continue;
                }

                Vector3 velocity = new(draw.Float(-4f, 4f), draw.Float(-4f, 4f), draw.Float(16f, 64f));
                byte size = (byte)(draw.Float(4f, 6f) * scale);
                float die = draw.Float(0.4f, 0.5f);

                // "If we're the last particles, last longer".
                bool last = glows == 0;
                emitter.Particles.Add(Of(ImpactEffects.Spark, at, velocity, last ? die * 2f : die) with
                {
                    StartSize = last ? (byte)(2f * scale) : size,
                    RollDelta = last ? draw.Float(-4f, 4f) : draw.Float(-8f, 8f),
                });
            }

            for (int each = 0; each < glows; each++)
            {
                Vector3 at = Somewhere();
                Vector3 velocity = new(draw.Float(-4f, 4f), draw.Float(-4f, 4f), draw.Float(-64f, 128f));

                emitter.Particles.Add(Of(Glow, at, velocity, 0.1f) with
                {
                    StartSize = (byte)(draw.Float(8f, 12f) * scale), RollDelta = draw.Float(-2f, 2f),
                });
            }

            Vector3 Somewhere() => middle + (across * draw.Float(-0.5f, 0.5f)) + (up * draw.Float(-0.5f, 0.5f)) + skew;
        }

        ImpactEffect effect = new();
        effect.Emitters.Add(emitter);
        return effect;

        ImpactParticle Of(string material, Vector3 at, Vector3 velocity, float die) =>
            new(material, at, velocity, die) { Roll = draw.Int(0, 360), Colour = color, StartAlpha = 255 };
    }

    /// <summary>`ComputeRenderInfo` (`:297-374`): a hitbox's middle, and its two sides that most face the view, laid flat to it and as long as they look.</summary>
    /// <param name="box">The hitbox.</param>
    /// <param name="eye">The view's place.</param>
    /// <returns>It.</returns>
    internal static (Vector3 Middle, Vector3 Across, Vector3 Up) Facing(ModelHitbox box, Vector3 eye)
    {
        Vector3 middle = box.Within(new Vector3(0.5f));
        ReadOnlySpan<Vector3> axes =
        [
            new(box.Row0.X, box.Row1.X, box.Row2.X), new(box.Row0.Y, box.Row1.Y, box.Row2.Y), new(box.Row0.Z, box.Row1.Z, box.Row2.Z),
        ];
        Vector3 view = Vector3.Normalize(eye - middle);

        // `SortAbsVectorComponents`: the one that points most at the view is last, and the other two follow it round.
        Vector3 toward = Vector3.Abs(new Vector3(Vector3.Dot(axes[0], view), Vector3.Dot(axes[1], view), Vector3.Dot(axes[2], view)));
        int last = toward.X > toward.Y ? 0 : 1;
        last = toward.Z > toward[last] ? 2 : last;
        int first = (last + 1) % 3;
        int second = (last + 2) % 3;

        Vector3 across = Vector3.Normalize(axes[first] - (view * Vector3.Dot(view, axes[first])));
        Vector3 up = Vector3.Normalize(axes[second] - (view * Vector3.Dot(view, axes[second])));
        Vector3 size = box.Max - box.Min;

        float wide = (size[first] * MathF.Abs(Vector3.Dot(axes[first], across))) + (size[last] * MathF.Abs(Vector3.Dot(axes[last], across)));
        float high = (size[second] * MathF.Abs(Vector3.Dot(axes[second], up))) + (size[last] * MathF.Abs(Vector3.Dot(axes[last], up)));

        // Bloated by two and no less than ten, and then half of it.
        return (middle, across * (MathF.Max(wide * 2f, 10f) * 0.5f), up * (MathF.Max(high * 2f, 10f) * 0.5f));
    }
}
