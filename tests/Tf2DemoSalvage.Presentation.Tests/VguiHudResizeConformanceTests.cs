using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// A window that changes size while a demo plays (B1060): every font is made again, and what holds a font handle draws with the new one.
/// </summary>
/// <remarks>
/// An engine handle is a number, and a font reload fills the same ones again (`CScheme::ReloadFontGlyphs`, vgui2.dll 0x18000ebf0). A panel may so keep one for
/// good: `CHudVoiceStatus`'s `Default` font is set from its default once in the panel's life (`InternalInitDefaultValues`), and TF2's `HudLayout.res` never sets it.
/// </remarks>
public sealed class VguiHudResizeConformanceTests
{
    /// <summary>
    /// The first voice after the window has changed size: its name is drawn with a font that still is. Before, the panel drew with the one from before, whose
    /// bitmap had been freed, and the viewer died of an access violation.
    /// </summary>
    [Test]
    public void Frame_TheFirstVoiceAfterAResize_DrawsWithAFontThatStillIs()
    {
        OwnedGdi gdi = new();
        VguiSurfaceHost host = Host(gdi);
        VguiHud hud = new(host, new EntityModelSet());

        host.BeginFrame(640, 480);
        hud.Frame(Speaking("Ab"));
        gdi.Drawn.ShouldBe(['A', 'b'], "the control: a voice is drawn at the first size");
        gdi.Drawn.Clear();

        host.BeginFrame(800, 600);
        hud.Frame(Speaking("Cd"));

        gdi.Drawn.ShouldBe(['C', 'd']);
        gdi.Freed.ShouldBeGreaterThan(0, "the control: the first size's fonts are given back (B428)");
    }

    /// <summary>The handle a scheme gave before a resize is the one it gives after, measured at the new size, whichever root asks.</summary>
    [Test]
    public void LoadScheme_AfterAResize_GivesTheSameHandlesAtTheNewSize()
    {
        VguiSurfaceHost host = Host(new OwnedGdi());
        host.BeginFrame(640, 480);
        VguiFontAmalgam before = host.LoadScheme("resource/ClientScheme.res").GetFont("Default", proportional: true).ShouldNotBeNull();
        int height = before.Height;

        host.BeginFrame(1280, 960);

        before.Height.ShouldBe(2 * height, "filled again as the size changed, before any root loads its scheme");
        host.LoadScheme("resource/ClientScheme.res").GetFont("Default", proportional: true).ShouldBeSameAs(before);
    }

    private static HudState Speaking(string name) =>
        new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: [])
        {
            Speaking = new HashSet<int> { 3 },
            Names = new Dictionary<int, string> { [3] = name },
            ScoreboardPlayers = [new SceneScoreboardPlayer(3) { Connected = true, Valid = true, Alive = true, Team = 2 }],
        };

    private static VguiSurfaceHost Host(IVguiGdi gdi)
    {
        Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase)
        {
            ["resource/ClientScheme.res"] = """ Scheme { Colors { } Borders { } Fonts { "Default" { "1" { "name" "Tahoma" "tall" "12" } } } } """,
            ["scripts/HudLayout.res"] = """ x { HudVoiceStatus { "fieldName" "HudVoiceStatus" "visible" "1" "enabled" "1" "wide" "145" "tall" "400" } } """,
            ["scripts/hud_textures.txt"] =
                """ "sprites/640_hud" { TextureData { "voice_player" { "file" "voice/icntlk_pl" "x" "0" "y" "0" "width" "32" "height" "32" } } } """,
        };
        return new VguiSurfaceHost(path => files.TryGetValue(path, out string? text) ? Encoding.UTF8.GetBytes(text) : null, _ => null, gdi, _ => (32, 32));
    }

    /// <summary>A GDI that knows which fonts it was given back, and answers for no other: Windows reads freed memory there.</summary>
    private sealed class OwnedGdi : IVguiGdi
    {
        private readonly HashSet<object> _held = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, int> _bytes = new(ReferenceEqualityComparer.Instance);

        /// <summary>Every character drawn, in order.</summary>
        public List<char> Drawn { get; } = [];

        public int Freed { get; private set; }

        public bool AddFontResource(string path) => true;

        public bool FamilyExists(string family) => true;

        public VguiGdiFont? CreateFont(string face, int tall, int weight, bool italic, bool underline, bool strikeout, int charset, int quality)
        {
            object handle = new();
            _held.Add(handle);
            return new VguiGdiFont(handle, tall, tall - 2, 6);
        }

        public void CreateBitmap(VguiGdiFont font, int wide, int tall) => _bytes[Owned(font)] = wide * tall * 4;

        public void DeleteFont(VguiGdiFont font)
        {
            _held.Remove(Owned(font)).ShouldBeTrue();
            Freed++;
        }

        public (int A, int B, int C)? GetCharAbcWidths(VguiGdiFont font, char character) => Owned(font) is not null ? (0, 6, 0) : null;

        public int? GetTextExtent(VguiGdiFont font, char character) => 6;

        public VguiGrayGlyph? GetGlyphOutlineGray8(VguiGdiFont font, int character) => null;

        public byte[] DrawGlyph(VguiGdiFont font, char character, int penX, int clearWide, int clearTall)
        {
            Drawn.Add(character);
            return new byte[_bytes[Owned(font)]];
        }

        private object Owned(VguiGdiFont font) =>
            _held.Contains(font.Handle) ? font.Handle : throw new InvalidOperationException("a font that was given back is asked to draw");
    }
}
