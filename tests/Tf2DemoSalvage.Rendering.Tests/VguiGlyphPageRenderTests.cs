using Tf2DemoSalvage.Scene.Hud;
using Tf2DemoSalvage.Scene.Tests;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A surface made anew draws its own glyphs (B1011).</summary>
/// <remarks>
/// A new screen size makes a new surface, whose first page has the name and, with as many glyphs in it, the version of the old
/// one's. The renderer is one for the window's life.
/// </remarks>
public sealed class VguiGlyphPageRenderTests
{
    private const int Size = 32;

    [Test]
    public void DrawVgui_ANewSurfaceWithAsManyGlyphs_DrawsItsOwnPage()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D");

        target.Clear(0f, 0f, 0f);
        target.DrawVgui(ALetter(new FakeGdi()), static _ => null);
        Lit(target).ShouldBe(0, "the first surface's glyph is blank");

        target.DrawVgui(ALetter(new FakeGdi { Colour = (255, 255, 255) }), static _ => null);
        Lit(target).ShouldBeGreaterThan(50, "the second's is solid");
    }

    /// <summary>One letter on a surface of its own.</summary>
    private static VguiDrawList ALetter(FakeGdi gdi)
    {
        VguiFontManager fonts = new(gdi);
        VguiFontAmalgam font = fonts.CreateFont();
        VguiPanel panel = new(null, "Panel") { Wide = Size, Tall = Size };
        VguiDrawList list = new(static _ => (0, 0), fonts);

        fonts.SetFontGlyphSet(font, new VguiFont("Tahoma", 20, 400, 0, 0, 0, 1f, 1f), 0, 0).ShouldBeTrue();
        VguiLayout.InternalSolveTraverse(panel);
        list.PushMakeCurrent(panel, useInset: false);
        list.DrawSetTextFont(font);
        list.DrawSetTextColor((255, 255, 255, 255));
        list.DrawSetTextPos(4, 4);
        list.DrawPrintText("A");

        return list;
    }

    private static int Lit(OffscreenTarget target)
    {
        int lit = 0;

        for (int pixel = 0; pixel < Size * Size; pixel++)
        {
            lit += target.PixelAt(pixel % Size, pixel / Size).Red > 100 ? 1 : 0;
        }

        return lit;
    }
}
