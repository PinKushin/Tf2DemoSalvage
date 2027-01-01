using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Turns live particles into camera-facing quads — <c>render_animated_sprites</c> (B373).
/// </summary>
/// <remarks>
/// **The most-used renderer in the game**, by the census: `render_animated_sprites` appears in 8,503
/// of TF2's shipped systems, more than any other function except `Lifetime Random`. Every trail,
/// smoke and spark goes through it.
///
/// **It reuses the detail-sprite pass rather than adding a second one.** `DetailSpriteRenderer`
/// already uploads CPU-built corners with a tint and an alpha and draws them against a sheet, which
/// is exactly a particle quad — so this produces <see cref="DetailSpriteVertex"/> and nothing new
/// reaches the device. Two sprite pipelines that must agree about blending is a defect waiting to
/// happen, and this project has met that shape before.
///
/// **Camera-facing is done HERE and not in a shader**, because the existing pass takes explicit
/// corner positions. The basis is the view's right and up, so a quad is
/// `centre ± right·radius ± up·radius` — which is what "billboard" means and is the same
/// construction the detail sprites use.
///
/// **The sheet IS read now** — `VtfSheet` gives each particle the frame its sequence and age put it
/// on, and the frame it is mixing toward. What that replaced was every particle stretching the whole
/// 512×256 texture across itself: four columns of smoke at once, on every puff, identically.
///
/// **Which way a card is turned is the renderer's** (<see cref="SpriteFacing"/>, B984): facing the view is one of four.
/// </remarks>
public static class ParticleSprites
{
    /// <summary>How many vertices one quad costs — two triangles, no index buffer.</summary>
    public const int CornersPerParticle = 6;

    /// <summary>Builds the corners for every live particle.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="right">The camera's right vector, normalised.</param>
    /// <param name="up">The camera's up vector, normalised.</param>
    /// <param name="into">Where corners are appended; NOT cleared.</param>
    /// <param name="sheet">
    /// The sequences the material's texture declares, or an empty list for a texture that carries no
    /// sheet — in which case every particle takes the whole image, which is what a non-sheet texture
    /// means.
    /// </param>
    /// <param name="rate">The renderer's <c>animation rate</c>.</param>
    /// <param name="asFramesPerSecond">Its <c>use animation rate as FPS</c>.</param>
    /// <param name="fitLifetime">Its <c>animation_fit_lifetime</c>.</param>
    /// <param name="eye">Where the camera is, for <paramref name="size"/>; null applies none.</param>
    /// <param name="size">The material's size clamps and fades by distance; null applies none.</param>
    /// <param name="gammaTint">Whether the material's shader converts the tint from gamma to linear, as SpriteCard's does.</param>
    /// <param name="facing">Which way the cards are turned (B984); null for sprite cards that face the view.</param>
    /// <param name="second">A `$dualsequence` card's second sequence: its `second sequence animation rate` and `$zoomanimateseq2` (B984); null for none.</param>
    /// <param name="sorted">The definition's "Sort particles" (<see cref="ParticleDrawOrder"/>); nothing sorts with no <paramref name="eye"/>.</param>
    /// <param name="cameraBias">Its <c>Visibility Camera Depth Bias</c> (B1381): how far each card is moved toward the eye.</param>
    /// <param name="visibility">What its visibility proxy scales every particle's alpha and radius by (<see cref="ParticleVisibility"/>, B1382); null for none.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Two triangles rather than a quad**, because the existing pass draws a triangle list. The
    /// winding follows the detail sprites' own, so a particle is not culled where a detail sprite
    /// is drawn.
    ///
    /// **Tint is 0..255 and alpha is 0..1**, which is the split the attributes themselves use —
    /// `TINT_RGB` is a colour and `ALPHA` is a scalar — and mixing them up produces a picture that
    /// is either invisible or fully saturated rather than one that looks slightly wrong.
    /// </remarks>
    public static void Build(
        ParticleStore particles,
        Vector3 right,
        Vector3 up,
        ICollection<DetailSpriteVertex> into,
        IReadOnlyList<SheetSequence> sheet,
        float rate,
        bool asFramesPerSecond,
        bool fitLifetime,
        Vector3? eye = null,
        SpriteCardSize? size = null,
        bool gammaTint = false,
        SpriteFacing? facing = null,
        (float Rate, float Zoom)? second = null,
        bool sorted = true,
        float cameraBias = 0f,
        (float Alpha, float Radius)? visibility = null)
    {
        (float seen, float grown) = visibility ?? (1f, 1f);
        SpriteFacing faces = facing ?? SpriteFacing.View;

        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(into);
        ArgumentNullException.ThrowIfNull(sheet);

        foreach (int index in ParticleDrawOrder.Of(particles, eye, Vector3.Cross(up, right), sorted))
        {
            // `s_GenerateData` (`particle_sort.obj`): both scaled as the render list is filled, the alpha clamped.
            float radius = particles.RadiusOf(index) * grown;
            float opacity = visibility is null ? particles.DrawnAlphaOf(index) : Math.Clamp(particles.DrawnAlphaOf(index) * seen, 0f, 1f);
            Vector3 centre = particles.PositionOf(index);
            float fade = 1f;

            // `m_flCameraBias`, *read in disassembly* out of `builtin_particle_render_ops.obj` (B1381): each of `C_OP_RenderSprites`' ways to draw moves the
            // particle that far toward the eye first, whether or not the system has a visibility proxy (`InitializeContextData`). Its order is the unmoved one's.
            if (eye is { } viewer && cameraBias is not 0f)
            {
                Vector3 toward = viewer - centre;
                centre += toward * (cameraBias / MathF.Sqrt(toward.LengthSquared() + 1e-10f));
            }

            // The vertex shader's size clamps and fades (`spritecard_vsxx.fxc:199-229`), done here with the corners.
            if (eye is { } from && size is { } sized)
            {
                (radius, fade) = sized.Apply(radius, Vector3.Distance(centre, from));
            }

            if (radius <= 0f || opacity <= 0f)
            {
                // A particle with no size or no opacity costs six vertices and draws nothing.
                continue;
            }

            if (faces.Axes(centre, particles.YawOf(index), radius, right, up, eye) is not { } card)
            {
                continue;
            }

            fade *= card.Fade;
            Vector3 middle = faces.FacesView(particles.YawOf(index), eye) ? centre : default;

            // `ORIENTATION == 2` lays the card out by the vertex's own radius and not the clamped one (`spritecard_vsxx.fxc:272`).
            if (faces is { Card: true, Type: 2 })
            {
                radius = particles.RadiusOf(index) * grown;
            }

            // **`ROTATION` spins the CARD about the view axis**, which is what the engine does with
            // it: `spritecard.cpp:271` passes rotation in texcoord 2 beside the frame blend and the
            // vertex shader turns the quad. This pass builds corners on the CPU, so the basis is
            // rotated here instead and the result is identical.
            //
            // **Without it a trail is a visible grid.** `rockettrail` gives every puff
            // `rotation_initial -45` plus 0..45 degrees precisely so that no two cards line up; drawn
            // axis-aligned, the same five tiles repeat in lockstep across the whole plume.
            (float sine, float cosine) = MathF.SinCos(particles.RotationOf(index));

            Vector3 across = ((card.Across * cosine) + (card.Above * sine)) * radius;
            Vector3 above = ((card.Above * cosine) - (card.Across * sine)) * radius;

            // `tint *= …` is all four channels in the shader, so the fade scales the colour and the alpha both.
            float alpha = opacity * fade;

            // **`TINT_RGB` is 0..255 and the vertex takes 0..1**, which is the split this class's
            // remarks already named — and which was being sidestepped by writing white. A rocket
            // trail is firelight on smoke: `Color Random` gives it (247 194 117) to (251 142 0), and
            // ignoring that drew the raw texture at full brightness.
            Vector3 tint = particles.TintOf(index) / 255f;

            // **SpriteCard's tint is a gamma colour** (B538): `tint = GammaToLinear( v.vTint )`, `pow( rgb, 2.2 )` with
            // the alpha passed through (`spritecard_vsxx.fxc:182`, `common_fxc.h:195-198`), BEFORE the size fade
            // scales it. Read as linear light the medigun's blue drew as a pale cyan.
            if (gammaTint)
            {
                tint = new Vector3(MathF.Pow(tint.X, GammaPower), MathF.Pow(tint.Y, GammaPower), MathF.Pow(tint.Z, GammaPower));
            }

            tint *= fade;

            // **Which flags count is by how the card is drawn**, *read in disassembly* out of `builtin_particle_render_ops.obj` (B1240): a sprite card
            // looks at the FPS flag alone (`RenderSpriteCard`), so `animation_fit_lifetime` does nothing on one; a card of another shader that faces the
            // view at both, the lifetime first (`RenderNonSpriteCardCameraFacing`); two sequences, and a card turned any other way, at neither.
            (SheetFrame frame, SheetFrame next, float blend) = sheet.Count == 0
                ? (VtfSheet.Whole, VtfSheet.Whole, 0f)
                : VtfSheet.At(
                    VtfSheet.Numbered(sheet, particles.SequenceOf(index)),
                    particles.AgeOf(index),
                    rate,
                    asFramesPerSecond && second is null && (faces.Card || faces.Type == 0),
                    particles.LifetimeOf(index),
                    fitLifetime && second is null && faces is { Card: false, Type: 0 });

            (float U0, float V0, float U1, float V1) image = frame.Second;

            // `RenderTwoSequenceSpriteCard`: `SEQUENCE_NUMBER1` at its own rate. It reads neither of the flags the one-sequence card has.
            (SheetFrame other, SheetFrame later, float along) = second is not { } two || sheet.Count == 0
                ? (VtfSheet.Whole, VtfSheet.Whole, 0f)
                : VtfSheet.At(
                    VtfSheet.Numbered(sheet, particles.SecondSequenceOf(index)),
                    particles.AgeOf(index), two.Rate, asFramesPerSecond: false, particles.LifetimeOf(index), fitLifetime: false);

            // `ZOOM_ANIMATE_SEQ2`, for a zoom above 1: each frame goes on shrinking its window on the sheet, from 1 to the middle of 1 and
            // 1 / zoom while it is the later one and from there to 1 / zoom while it is the earlier (`spritecard_vsxx.fxc`, `spritecard.cpp:417`).
            float least = second is { Zoom: > 1f } zoomed ? 1f / zoomed.Zoom : 1f;
            float halfway = 0.5f * (1f + least);
            float earlierScale = Mix(halfway, least, along);
            float laterScale = Mix(1f, halfway, along);

            DetailSpriteVertex Corner(Vector3 at, float across0, float down0)
            {
                DetailSpriteVertex one = First(at, across0, down0);

                return second is null
                    ? one
                    : one with
                    {
                        Blend = one.Blend + DetailSpriteVertex.Dual,
                        SecondU = Mix(other.U0, other.U1, About(across0, earlierScale)),
                        SecondV = Mix(other.V0, other.V1, About(down0, earlierScale)),
                        SecondNextU = Mix(later.U0, later.U1, About(across0, laterScale)),
                        SecondNextV = Mix(later.V0, later.V1, About(down0, laterScale)),
                    };
            }

            static float About(float corner, float scale) => 0.5f + ((corner - 0.5f) * scale);

            DetailSpriteVertex First(Vector3 at, float across0, float down0) =>
                new(
                    at.X,
                    at.Y,
                    at.Z,
                    Mix(frame.U0, frame.U1, across0),
                    Mix(frame.V0, frame.V1, down0),
                    tint.X,
                    tint.Y,
                    tint.Z,
                    alpha,
                    Mix(next.U0, next.U1, across0),
                    Mix(next.V0, next.V1, down0),
                    blend,

                    // `texCoord2`, the frame's second image, for `$addbasetexture2` (`spritecard_vsxx.fxc:282-283`, B1023).
                    Mix(image.U0, image.U1, across0),
                    Mix(image.V0, image.V1, down0))
                {
                    Middle = middle,
                };

            DetailSpriteVertex topLeft = Corner(centre - across + above, 0f, 0f);
            DetailSpriteVertex topRight = Corner(centre + across + above, 1f, 0f);
            DetailSpriteVertex bottomLeft = Corner(centre - across - above, 0f, 1f);
            DetailSpriteVertex bottomRight = Corner(centre + across - above, 1f, 1f);

            into.Add(topLeft);
            into.Add(topRight);
            into.Add(bottomLeft);

            into.Add(bottomLeft);
            into.Add(topRight);
            into.Add(bottomRight);
        }
    }

    /// <summary>`GammaToLinear`'s exponent, `2.2f` (`common_fxc.h:192`).</summary>
    private const float GammaPower = 2.2f;

    /// <summary>Where a corner sits inside a frame's rectangle.</summary>
    /// <remarks>
    /// **A frame's UVs are its BOUNDS, not a single point** — `spritecard.cpp:271` calls texcoord 0
    /// "sheet bounding uvs". So a quad's corners interpolate across that rectangle, and the code this
    /// replaced emitted a fixed 0..1, which is the whole texture: four columns of smoke drawn on
    /// every particle at once.
    /// </remarks>
    private static float Mix(float from, float to, float along) => from + ((to - from) * along);
}
