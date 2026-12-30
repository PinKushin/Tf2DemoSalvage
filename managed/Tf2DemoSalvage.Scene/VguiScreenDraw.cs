using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A dispenser's gauge in the world (B1315): `scripts/screens/obj_dispenser_blue.res` through `DrawPanelIn3DSpace`.</summary>
/// <remarks>
/// The panel is 480 by 240, whatever the screen's size in units (`scripts/vgui_screens.txt`). *Left out*: `DrawScreenOverlay`, whose
/// `vgui/screens/vgui_overlay` multiplies by white all over (`Modulate`, its texture read whole) and so only writes depth, for what is drawn after it.
/// </remarks>
internal static class VguiScreenDraw
{
    private const string Blue = "vgui/dispenser_meter_bg_blue", Red = "vgui/dispenser_meter_bg_red", Needle = "vgui/dispenser_meter_arrow";

    /// <summary>`pixelswide` and `pixelshigh`.</summary>
    private const float Wide = 480f, Tall = 240f;

    /// <summary>What a level loads for them.</summary>
    internal static IReadOnlyList<string> Materials { get; } = [Blue, Red, Needle];

    /// <summary>`ComputeEdges` (`c_vguiscreen.cpp:432-444`): the upper left corner, and the panel's right and down, a pixel long.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="at">Its attachment.</param>
    internal static (Vector3 Corner, Vector3 Right, Vector3 Down) Edges(ClientVguiScreen screen, ParticleControlPoint at)
    {
        (float width, float height) = screen.Size;

        // The attachment's y axis is its left.
        return (at.At - (at.Right * height), at.Forward * (width / Wide), at.Right * (height / Tall));
    }

    /// <summary>The panel's box, for the view's collation.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="at">Its attachment.</param>
    internal static (Vector3 Min, Vector3 Max) BoxOf(ClientVguiScreen screen, ParticleControlPoint at)
    {
        (Vector3 corner, Vector3 right, Vector3 down) = Edges(screen, at);
        Vector3 across = corner + (right * Wide), below = corner + (down * Tall), far = across + (down * Tall);

        return (
            Vector3.Min(Vector3.Min(corner, across), Vector3.Min(below, far)),
            Vector3.Max(Vector3.Max(corner, across), Vector3.Max(below, far)));
    }

    /// <summary>`IsBackfacing` (`:465-478`).</summary>
    /// <param name="at">The attachment.</param>
    /// <param name="eye">The view's origin.</param>
    internal static bool FacesAway(ParticleControlPoint at, Vector3 eye) => Vector3.Dot(at.Up, at.At - eye) > 0f;

    /// <summary>`DrawModel`: the background, and the needle about its foot.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="at">Its attachment.</param>
    /// <param name="cornersFor">Each material's corners.</param>
    internal static void Build(ClientVguiScreen screen, ParticleControlPoint at, Func<string, List<DetailSpriteVertex>> cornersFor)
    {
        (Vector3 corner, Vector3 right, Vector3 down) = Edges(screen, at);

        Quad(cornersFor(screen.Red ? Red : Blue), [new(0f, 0f), new(Wide, 0f), new(Wide, Tall), new(0f, Tall)]);

        // `rotating_x` and its fellows, about `rot_origin_*_percent` of the needle's own rectangle (`RotatingProgressBar::Paint`).
        const float X = 215f, Y = 40f, W = 50f, H = 200f;
        Vector2 foot = new(X + (0.5f * W), Y + (0.90625f * H));
        Matrix3x2 turn = Matrix3x2.CreateRotation(screen.Needle * (MathF.PI / 180f), foot);

        Quad(
            cornersFor(Needle),
            [
                Vector2.Transform(new(X, Y), turn), Vector2.Transform(new(X + W, Y), turn), Vector2.Transform(new(X + W, Y + H), turn),
                Vector2.Transform(new(X, Y + H), turn),
            ]);

        void Quad(List<DetailSpriteVertex> into, ReadOnlySpan<Vector2> places)
        {
            DetailSpriteVertex a = Corner(places[0], 0f, 0f), b = Corner(places[1], 1f, 0f), c = Corner(places[2], 1f, 1f), d = Corner(places[3], 0f, 1f);

            into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[a, d, c, a, c, b]);
        }

        DetailSpriteVertex Corner(Vector2 place, float u, float v)
        {
            Vector3 world = corner + (right * place.X) + (down * place.Y);

            return new DetailSpriteVertex(world.X, world.Y, world.Z, u, v, 1f, 1f, 1f, 1f, u, v, 0f);
        }
    }
}
