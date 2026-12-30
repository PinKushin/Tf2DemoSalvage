using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene;

/// <summary>A dispenser's gauge in the world (B1315) and the face of a spy's watch (B1318): the panels of `scripts/screens` through `DrawPanelIn3DSpace`.</summary>
/// <remarks>
/// A gauge is 480 by 240 and a face 280 by 100, whatever the screen's size in units (`scripts/vgui_screens.txt`). *Left out*: `DrawScreenOverlay`, whose
/// `vgui/screens/vgui_overlay` multiplies by white all over (`Modulate`, its texture read whole) and so only writes depth, for what is drawn after it.
/// </remarks>
internal static class VguiScreenDraw
{
    private const string Blue = "vgui/dispenser_meter_bg_blue", Red = "vgui/dispenser_meter_bg_red", Needle = "vgui/dispenser_meter_arrow";

    /// <summary>`DrawFilledRect`'s.</summary>
    private const string White = "vgui/white";

    private static readonly Vector3 AllWhite = Vector3.One, BarColor = new(64f / 255f, 224f / 255f, 224f / 255f);

    /// <summary>`COLOR_GREEN`, `COLOR_RED` and `COLOR_YELLOW` (`shareddefs.h:565-568`).</summary>
    private static readonly Vector3 GreenColor = new(153f / 255f, 1f, 153f / 255f), RedColor = new(1f, 64f / 255f, 64f / 255f), YellowColor = new(1f, 178f / 255f, 0f);

    /// <summary>`bg_image` and `fg_image` of each face but the bars', by <see cref="ClientVguiScreen.Face"/>.</summary>
    private static readonly (string Back, string Front)[] Faces =
    [
        ("vgui/pocket_watch_bg", "vgui/pocket_watch_fg"), ("vgui/ttg_watch_bg", "vgui/ttg_watch_fg"),
        ("vgui/workshop_partner/hm_watch/hm_watch_bg", "vgui/workshop_partner/hm_watch/hm_watch_fg"),
    ];

    /// <summary>What a level loads for them.</summary>
    internal static IReadOnlyList<string> Materials { get; } =
        [Blue, Red, Needle, White, Faces[0].Back, Faces[0].Front, Faces[1].Back, Faces[1].Front, Faces[2].Back, Faces[2].Front];

    /// <summary>`pixelswide` and `pixelshigh`.</summary>
    private static (float Wide, float Tall) PixelsOf(ClientVguiScreen screen) => screen.Watch is null ? (480f, 240f) : (280f, 100f);

    /// <summary>`ComputeEdges` (`c_vguiscreen.cpp:432-444`): the upper left corner, and the panel's right and down, a pixel long.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="at">Its attachment.</param>
    internal static (Vector3 Corner, Vector3 Right, Vector3 Down) Edges(ClientVguiScreen screen, ParticleControlPoint at)
    {
        (float width, float height) = screen.Size;
        (float wide, float tall) = PixelsOf(screen);

        // The attachment's y axis is its left.
        return (at.At - (at.Right * height), at.Forward * (width / wide), at.Right * (height / tall));
    }

    /// <summary>The panel's box, for the view's collation.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="at">Its attachment.</param>
    internal static (Vector3 Min, Vector3 Max) BoxOf(ClientVguiScreen screen, ParticleControlPoint at)
    {
        (Vector3 corner, Vector3 right, Vector3 down) = Edges(screen, at);
        (float wide, float tall) = PixelsOf(screen);
        Vector3 across = corner + (right * wide), below = corner + (down * tall), far = across + (down * tall);

        return (
            Vector3.Min(Vector3.Min(corner, across), Vector3.Min(below, far)),
            Vector3.Max(Vector3.Max(corner, across), Vector3.Max(below, far)));
    }

    /// <summary>
    /// An attachment as `GetAttachment( n, origin, angles )` hands it on: through `MatrixAngles` (`mathlib_base.cpp:208-255`) and `AngleVectors`. Only a
    /// left-handed one is changed by it, which a view model turned over by `cl_flipviewmodels` has: three angles hold no mirror image.
    /// </summary>
    /// <param name="at">The attachment.</param>
    internal static ParticleControlPoint ThroughAngles(ParticleControlPoint at)
    {
        Vector3 level = Vector3.Cross(Vector3.UnitZ, at.Forward);

        // Straight up or down, where the engine reads a yaw instead (`:244-253`), no watch is held.
        if (level.Length() <= 0.001f)
        {
            return at;
        }

        level = Vector3.Normalize(level);
        (float sine, float cosine) = MathF.SinCos(MathF.Atan2(-at.Right.Z, at.Up.Z));
        Vector3 left = (level * cosine) + (Vector3.Cross(at.Forward, level) * sine);

        return at with { Right = -left, Up = Vector3.Cross(at.Forward, left) };
    }

    /// <summary>`IsBackfacing` (`:465-478`).</summary>
    /// <param name="at">The attachment.</param>
    /// <param name="eye">The view's origin.</param>
    internal static bool FacesAway(ParticleControlPoint at, Vector3 eye) => Vector3.Dot(at.Up, at.At - eye) > 0f;

    /// <summary>`DrawModel`.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="at">Its attachment.</param>
    /// <param name="cornersFor">Each material's corners.</param>
    internal static void Build(ClientVguiScreen screen, ParticleControlPoint at, Func<string, List<DetailSpriteVertex>> cornersFor)
    {
        Paper paper = new(Edges(screen, at));

        switch (screen.Watch)
        {
            case null:
                BuildGauge(screen, paper, cornersFor);
                break;
            case ClientVguiScreen.Face.Bars:
                BuildBars(screen.Cloak / 100f, paper, cornersFor);
                break;
            case { } face:
                BuildPie(face, screen.Cloak, paper, cornersFor);
                break;
        }
    }

    /// <summary>The background, and the needle about its foot.</summary>
    private static void BuildGauge(ClientVguiScreen screen, Paper paper, Func<string, List<DetailSpriteVertex>> cornersFor)
    {
        paper.Quad(cornersFor(screen.Red ? Red : Blue), [new(0f, 0f), new(480f, 0f), new(480f, 240f), new(0f, 240f)], AllWhite);

        // `rotating_x` and its fellows, about `rot_origin_*_percent` of the needle's own rectangle (`RotatingProgressBar::Paint`).
        const float X = 215f, Y = 40f, W = 50f, H = 200f;
        Vector2 foot = new(X + (0.5f * W), Y + (0.90625f * H));
        Matrix3x2 turn = Matrix3x2.CreateRotation(screen.Needle * (MathF.PI / 180f), foot);

        paper.Quad(
            cornersFor(Needle),
            [
                Vector2.Transform(new(X, Y), turn), Vector2.Transform(new(X + W, Y), turn), Vector2.Transform(new(X + W, Y + H), turn),
                Vector2.Transform(new(X, Y + H), turn),
            ],
            AllWhite);
    }

    /// <summary>`InvisProgress`, at (10, 10), 260 by 80, on every face.</summary>
    private const int BarAt = 10, BarWide = 260, BarTall = 80;

    /// <summary>
    /// `ProgressBar::Paint` (`ProgressBar.cpp:111-160`): bars of 8 every 12, 4 in from its top and foot. Its color is the `BrightControlText` of
    /// `PDAControlPanelScheme.res`, which names no `ProgressBar.FgColor` (<see cref="VguiScheme"/>'s table); its background and its border are clear there, but the
    /// border's inset, 2 from the left and 1 from the top, moves what is painted (`Panel::PaintTraverse`, `Panel.cpp:1208`).
    /// </summary>
    private static void BuildBars(float progress, Paper paper, Func<string, List<DetailSpriteVertex>> cornersFor)
    {
        const int Gap = 4, Bar = 8, Inset = 4, BorderLeft = 2, BorderTop = 1;
        int drawn = (int)(BarWide / (Gap + Bar) * Math.Clamp(progress, 0f, 1f));

        if (drawn == 0)
        {
            return;
        }

        List<DetailSpriteVertex> into = cornersFor(White);

        for (int each = 0; each < drawn; each++)
        {
            float left = BarAt + BorderLeft + Gap + (each * (Gap + Bar)), top = BarAt + BorderTop + Inset, foot = top + BarTall - (2 * Inset);

            paper.Quad(into, [new(left, top), new(left + Bar, top), new(left + Bar, foot), new(left, foot)], BarColor);
        }
    }

    /// <summary>`CPDAPanel_Spy_Invis_Pocket::OnTick` (`vgui_pda_panel.cpp:257-292`) and a `CircularProgressBar` in reverse: what is spent is painted over.</summary>
    private static void BuildPie(ClientVguiScreen.Face face, float meter, Paper paper, Func<string, List<DetailSpriteVertex>> cornersFor)
    {
        (string back, string front) = Faces[(int)face];

        paper.Quad(
            cornersFor(back),
            [new(BarAt, BarAt), new(BarAt + BarWide, BarAt), new(BarAt + BarWide, BarAt + BarTall), new(BarAt, BarAt + BarTall)],
            AllWhite);

        Span<VguiVertex> triangles = stackalloc VguiVertex[8 * 3];
        int count = VguiCircularProgressBar.CircleSegment(
            1f - Math.Clamp(meter / 100f, 0f, 1f), true, BarWide, BarTall, triangles, face == ClientVguiScreen.Face.Timepiece ? 7 : 0);

        if (count == 0)
        {
            return;
        }

        Vector3 color = meter switch { < 40f => RedColor, < 100f => YellowColor, _ => GreenColor };
        List<DetailSpriteVertex> into = cornersFor(front);

        // Its wedges are a square's, so on this one they reach past its edges, where the surface cuts them.
        for (int each = 0; each < count; each++)
        {
            List<VguiVertex> fan = VguiDrawList.Clip([.. triangles.Slice(each * 3, 3)], 0f, 0f, BarWide, BarTall);

            for (int at = 1; at + 1 < fan.Count; at++)
            {
                into.Add(On(fan[0]));
                into.Add(On(fan[at]));
                into.Add(On(fan[at + 1]));
            }
        }

        DetailSpriteVertex On(VguiVertex corner) => paper.Corner(new(BarAt + corner.X, BarAt + corner.Y), corner.S, corner.T, color);
    }

    /// <summary>`m_PanelToWorld`: a panel's pixels in the world.</summary>
    private readonly struct Paper((Vector3 Corner, Vector3 Right, Vector3 Down) edges)
    {
        public void Quad(List<DetailSpriteVertex> into, ReadOnlySpan<Vector2> places, Vector3 color)
        {
            DetailSpriteVertex a = Corner(places[0], 0f, 0f, color), b = Corner(places[1], 1f, 0f, color),
                c = Corner(places[2], 1f, 1f, color), d = Corner(places[3], 0f, 1f, color);

            into.AddRange((ReadOnlySpan<DetailSpriteVertex>)[a, d, c, a, c, b]);
        }

        public DetailSpriteVertex Corner(Vector2 place, float u, float v, Vector3 color)
        {
            Vector3 world = edges.Corner + (edges.Right * place.X) + (edges.Down * place.Y);

            return new DetailSpriteVertex(world.X, world.Y, world.Z, u, v, color.X, color.Y, color.Z, 1f, u, v, 0f);
        }
    }
}
