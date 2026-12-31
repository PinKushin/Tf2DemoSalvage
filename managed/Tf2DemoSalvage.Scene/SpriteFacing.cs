using System;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>Which way `render_animated_sprites` turns its cards: the renderer's `orientation_type` (B984).</summary>
/// <param name="Type">`orientation_type`.</param>
/// <param name="Card">Whether the material is a <c>SpriteCard</c>, whose vertex shader turns the card; the renderer turns any other's.</param>
/// <param name="Forward">The forward of the `orientation control point`, or the world's x when it is −1.</param>
/// <param name="Right">Its right, or the world's −y.</param>
/// <remarks>
/// `C_OP_RenderSprites::Render` (`builtin_particle_render_ops.obj`) hands the type to the material's `$orientation` and lets the shader
/// do it, or branches on it itself for a material that is no sprite card. The two do not agree, and each is as it is:
/// <code>
/// type              SpriteCard (`spritecard_vsxx.fxc:230-287`, clamped to 0..2)      any other material
/// 0  faces the view  right and up of the view, turned by YAW about its up             the view's, no yaw
/// 1  stands upright  square to the eye, turned by YAW; gone within half its radius    square to the line from the MAP'S ORIGIN to the eye
/// 2  lies flat       in the world's xy, its top to +x; its radius unclamped           in the control point's forward and right
/// 3                  as 2                                                             as 2, its forward turned by YAW about the right
/// </code>
/// The upright card of the last column takes the camera's own coordinates where the direction to it was meant
/// (`RenderNonSpriteCardZRotating`, +0x270). A Valve bug, reproduced.
///
/// *Not reproduced*: `Render` also sets `$orientationMatrix` from the control point, which the published shader does not declare.
/// </remarks>
public readonly record struct SpriteFacing(int Type, bool Card, Vector3 Forward, Vector3 Right)
{
    /// <summary>A sprite card that faces the view.</summary>
    public static SpriteFacing View => new(0, Card: true, Vector3.UnitX, -Vector3.UnitY);

    /// <summary>The facing a renderer states.</summary>
    /// <param name="renderer">The declared renderer.</param>
    /// <param name="card">Whether its material is a sprite card.</param>
    /// <param name="points">The effect's control points by number.</param>
    /// <returns>The facing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static SpriteFacing Of(ParticleFunction renderer, bool card, Func<int, ParticleControlPoint> points)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(points);

        int type = (int)renderer.Number("orientation_type", 0d);
        int number = (int)renderer.Number("orientation control point", -1d);

        if (card || number < 0)
        {
            return View with { Type = card ? Math.Clamp(type, 0, 2) : type, Card = card };
        }

        ParticleControlPoint point = points(number);

        return new SpriteFacing(type, card, point.Forward, point.Right);
    }

    /// <summary>Whether <see cref="Axes"/> lays a card in the view's plane: `ORIENTATION == 0` with no yaw, which alone turns it out of it.</summary>
    /// <param name="yaw">The particle's yaw.</param>
    /// <param name="eye">The eye, or null for a caller with none.</param>
    /// <returns>Whether it does.</returns>
    public bool FacesView(float yaw, Vector3? eye) => (Type == 0 || eye is null) && !(Card && yaw != 0f);

    /// <summary>The two directions a particle's card is laid along before its rotation turns it, or null where it is not drawn.</summary>
    /// <param name="at">The particle.</param>
    /// <param name="yaw">Its yaw.</param>
    /// <param name="radius">Its radius, clamped.</param>
    /// <param name="right">The view's right.</param>
    /// <param name="up">The view's up.</param>
    /// <param name="eye">The eye, or null for a caller with none, which has every card face the view.</param>
    /// <returns>The card's right and up, and what its tint is scaled by.</returns>
    public (Vector3 Across, Vector3 Above, float Fade)? Axes(Vector3 at, float yaw, float radius, Vector3 right, Vector3 up, Vector3? eye)
    {
        if (Type == 0 || eye is not { } from)
        {
            return (Card && yaw != 0f ? (right * MathF.Cos(yaw)) + (Vector3.Cross(up, right) * MathF.Sin(yaw)) : right, up, 1f);
        }

        float distance = Vector3.Distance(at, from);

        // `ORIENTATION == 2` alone has no such test (`spritecard_vsxx.fxc:246-274`); every one of `C_OP_RenderSprites`' own ways has it.
        bool near = distance < radius / 2f && this is not { Card: true, Type: 2 };

        if (Type is < 0 or > 3 || near)
        {
            return null;
        }

        if (Type == 1)
        {
            return Card ? Upright(at, yaw, radius, from, distance) : (ParticleMath.Unit(new Vector3(-from.Y, from.X, 0f)), Vector3.UnitZ, 1f);
        }

        if (Card)
        {
            return (-Vector3.UnitY, Vector3.UnitX, 1f);
        }

        Vector3 forward = Type == 3 && yaw != 0f ? (Forward * MathF.Cos(yaw)) + (Vector3.Cross(Right, Forward) * MathF.Sin(yaw)) : Forward;

        return (forward, Right, 1f);
    }

    /// <summary>`ORIENTATION == 1`: <c>right = normalize( up × v2p )</c>, turned by the yaw, the card fading out within its diameter.</summary>
    private static (Vector3 Across, Vector3 Above, float Fade) Upright(Vector3 at, float yaw, float radius, Vector3 eye, float distance)
    {
        // Straight above or below the eye the shader's `normalize` has nothing to turn by and the card is not drawn; here it has no width.
        Vector3 left = ParticleMath.Unit(Vector3.Cross(Vector3.UnitZ, at - eye));
        (float sine, float cosine) = MathF.SinCos(yaw);
        Vector3 turned = new((left.X * cosine) + (left.Y * sine), (left.Y * cosine) - (left.X * sine), 0f);
        float near = Math.Clamp((distance - (radius / 2f)) / (radius / 2f), 0f, 1f);

        return (-turned, Vector3.UnitZ, distance < radius * 2f ? near * near * (3f - (2f * near)) : 1f);
    }
}
