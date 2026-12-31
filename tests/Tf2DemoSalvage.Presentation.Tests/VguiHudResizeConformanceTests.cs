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
        int made = gdi.Made;
        gdi.Freed.ShouldBe(0);

        host.BeginFrame(800, 600);
        hud.Frame(Speaking("Cd"));

        gdi.Drawn.ShouldBe(['C', 'd']);
        gdi.Freed.ShouldBe(made, "every font of the first size is given back (B428)");
        made.ShouldBeGreaterThan(0);
    }

    /// <summary>Every scheme's fonts are filled again, not the first's alone (`ReloadFonts`, vgui2.dll 0x18000f410).</summary>
    [Test]
    public void BeginFrame_TwoSchemes_FillsTheFontsOfBothAgain()
    {
        VguiSurfaceHost host = Host(new OwnedGdi());
        host.BeginFrame(640, 480);
        VguiFontAmalgam[] fonts =
            [.. new[] { ClientScheme, ChatScheme }.Select(scheme => host.LoadScheme(scheme).GetFont("Default", proportional: true).ShouldNotBeNull())];
        int[] heights = [.. fonts.Select(static font => font.Height)];
        heights.ShouldBe([12, 20], "the control: each has its own");

        host.BeginFrame(1280, 960);

        fonts.Select(static font => font.Height).ShouldBe([24, 40]);
    }

    /// <summary>A hundred sizes and a hundred loads make no handle more, and hold no Windows font more.</summary>
    [Test]
    public void BeginFrame_AHundredSizes_MakesNoMoreHandles()
    {
        OwnedGdi gdi = new();
        VguiSurfaceHost host = Host(gdi);
        VguiHud hud = new(host, new EntityModelSet());
        host.BeginFrame(640, 480);
        hud.Frame(Speaking("Ab"));
        (int handles, int held) = (host.FontHandles, gdi.Made - gdi.Freed);
        handles.ShouldBeGreaterThan(0);

        for (int turn = 1; turn <= 100; turn++)
        {
            host.BeginFrame(640 + turn, 480);
            hud.Frame(Speaking("Ab"));
        }

        host.FontHandles.ShouldBe(handles);
        (gdi.Made - gdi.Freed).ShouldBe(held);
        gdi.Freed.ShouldBeGreaterThanOrEqualTo(100, "the control: each size made its own");
    }

    /// <summary>B1326: the frames a seek passes undrawn are there for a material drawn first after it, with the clock and the player of each.</summary>
    [Test]
    public void Frame_UndrawnThenDrawn_AMaterialHasSeenEachOfThem()
    {
        VguiSurfaceHost host = Host(new OwnedGdi(), new VguiMaterials(_ => Content.Assets.VmtMaterial.Parse(
            "UnlitGeneric { $basetexture a $color \"[0 0 0]\" $n 0.0 $k 0.1 $alpha 0.0 Proxies { PlayerSpeed { scale .001 resultVar $n } Add { srcVar1 $alpha srcVar2 $n resultVar $alpha } } }"u8.ToArray()), _ => 1));
        VguiHud hud = new(host, new EntityModelSet());
        host.BeginFrame(640, 480);

        for (int at = 1; at <= 3; at++)
        {
            hud.Frame(Running(at), paint: false);
        }

        hud.Frame(Running(4));

        host.Materials!.Bind("a").ShouldNotBeNull().Modulation.W.ShouldBe(0.4f, 1e-5f, "four frames at a speed of 100");

        static HudState Running(int at) => Speaking("Ab") with
        {
            CurTime = at, LocalVelocity = new(0f, 100f, 0f), PlaceOf = static _ => new HudEntityPlace(default, default, 1f, false),
        };
    }

    /// <summary>A font icon is as big as its font at the new size (`RefreshHudTextures`, which `CBaseViewport::ReloadScheme` calls, baseviewport.cpp:748).</summary>
    [Test]
    public void Frame_AfterAResize_MeasuresTheFontIconsAgain()
    {
        VguiSurfaceHost host = Host(new OwnedGdi());
        VguiHud hud = new(host, new EntityModelSet());
        host.BeginFrame(640, 480);
        hud.Frame(Speaking("Ab"));
        HudTexture icon = hud.Viewport.Icons!.GetIcon("plus").ShouldNotBeNull();
        icon.Height.ShouldBe(12);

        host.BeginFrame(1280, 960);
        hud.Frame(Speaking("Ab"));

        icon.Height.ShouldBe(24);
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

    /// <summary>
    /// The freeze panel, which the layout names visible, is down after a resize: `CBaseViewport::ReloadScheme` ends in `gHUD.ResetHUD()`
    /// (baseviewport.cpp:753), and its `Reset` hides it (tf_hud_freezepanel.cpp:123). Seen in play: "YOU WERE KILLED BY %KILLERNAME%" over a living player.
    /// </summary>
    [Test]
    public void Frame_AfterAResize_LeavesTheFreezePanelDown()
    {
        VguiSurfaceHost host = Host(new OwnedGdi());
        VguiHud hud = new(host, new EntityModelSet());
        host.BeginFrame(640, 480);
        hud.Frame(Speaking("Ab"));
        hud.FreezePanel.Visible.ShouldBeTrue("the control: the layout shows it, and no first frame's reset has hidden it");
        hud.Frame(Speaking("Ab"), reset: true);
        hud.FreezePanel.Visible.ShouldBeFalse();

        host.BeginFrame(1280, 960);
        hud.Frame(Speaking("Ab"));

        hud.FreezePanel.Visible.ShouldBeFalse();
    }

    /// <summary>
    /// `CHud::ResetHUD` (hud_msg.cpp:29-45) at the end of the reload: the class panel's reset begins `HudSpyDisguiseHide` and the flag panel's
    /// `FlagOutlineHide`, five seconds long in these scripts, and both are over in the same frame (`RunAllAnimationsToCompletion`); training's goal is
    /// emptied, and the timer's added seconds are gone.
    /// </summary>
    [Test]
    public void Frame_AfterAResize_RunsWhatTheResetsBeginToItsEnd()
    {
        VguiSurfaceHost host = Host(new OwnedGdi());
        VguiHud hud = new(host, new EntityModelSet());
        host.BeginFrame(640, 480);
        hud.Frame(Speaking("Ab"));
        hud.VoiceStatus.GetFloat("alpha").ShouldBe(255f, "the control: nothing has begun them");
        hud.Crosshair.GetFloat("alpha").ShouldBe(255f);
        hud.ObjectiveStatus.Training.SetDialogVariable("goal", "win");
        hud.MatchStatus.TimePanel.SetTimeAdded(0, 30, curTime: 0f, hasLocalPlayer: true);
        hud.MatchStatus.TimePanel.Added.ShouldBe(1);

        host.BeginFrame(1280, 960);
        hud.Frame(Speaking("Ab"));

        (hud.VoiceStatus.GetFloat("alpha"), hud.Crosshair.GetFloat("alpha"), hud.ObjectiveStatus.Training.DialogVariable("goal"), hud.MatchStatus.TimePanel.Added)
            .ShouldBe((40f, 60f, string.Empty, 0));
    }

    /// <summary>A first frame with the key held, as a picture is, has the board, and so has the frame at a new size (B1235).</summary>
    [Test]
    public void Frame_OpenedWithTheScoreboard_ShowsItAtOnce()
    {
        VguiSurfaceHost host = Host(new OwnedGdi());
        VguiHud hud = new(host, new EntityModelSet());
        host.BeginFrame(640, 480);
        hud.Frame(Speaking("Ab"), showScoreboard: true);
        hud.Scoreboard.Visible.ShouldBeTrue();

        host.BeginFrame(1280, 960);
        hud.Frame(Speaking("Ab"), showScoreboard: true);
        hud.Scoreboard.Visible.ShouldBeTrue();
    }

    /// <summary>
    /// While the scoreboard is up the elements of the HUD are not (`gHUD.LockRenderGroup( "global" )`, tf_clientscoreboard.cpp:437-441), in the frame it opens
    /// in (B1235); as it closes they are back. **Four answer for themselves**, whatever their group: the kill feed (tf_hud_deathnotice.cpp:688), who speaks
    /// (hud_voicestatus.cpp), spectators' name tags (tf_hud_spectator_extras.cpp) and the freeze panel.
    /// </summary>
    [Test]
    public void Frame_WithTheScoreboard_HidesWhatAsksItsGroup()
    {
        Type[] stay = [typeof(TfHudDeathNotice), typeof(TfHudVoiceStatus), typeof(TfHudSpectatorExtras), typeof(TfFreezePanel)];
        VguiSurfaceHost host = Host(new OwnedGdi());
        VguiHud hud = new(host, new EntityModelSet());
        host.BeginFrame(640, 480);
        hud.Frame(Speaking("Ab"));
        HudState ammo = Speaking("Ab") with { Ammo = new TfAmmoState { Shown = true } };
        hud.Frame(ammo);
        hud.Frame(ammo); // the HUD thinks on the state of the frame before
        Type[] before = Shown();
        before.ShouldContain(typeof(TfHudWeaponAmmo));
        before.ShouldContain(typeof(TfHudMatchStatus));

        hud.Frame(ammo, showScoreboard: true);
        hud.Scoreboard.Visible.ShouldBeTrue();
        Shown().ShouldBeEmpty();

        hud.Frame(ammo);
        hud.Scoreboard.Visible.ShouldBeFalse();
        Shown().ShouldBe(before);

        Type[] Shown() => [.. hud.Viewport.Children.Where(panel => panel is IHudElement && panel.Visible && !stay.Contains(panel.GetType())).Select(static panel => panel.GetType())];
    }

    private static HudState Speaking(string name) =>
        new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: [])
        {
            Speaking = new HashSet<int> { 3 },
            Names = new Dictionary<int, string> { [3] = name },
            ScoreboardPlayers = [new SceneScoreboardPlayer(3) { Connected = true, Valid = true, Alive = true, Team = 2 }],
        };

    /// <summary>An icon that Half-Life 2's file and TF2's own both have is TF2's from the first frame on, as the game's first layout refreshes them (clientmode_shared.cpp:949, B1339).</summary>
    [Test]
    public void Frame_AnIconInBothFiles_IsTheGamesOwn()
    {
        static string Icon(int left, int top, int size) =>
            $$""" x { TextureData { "crosshair_default" { "file" "sprites/crosshairs" "x" "{{left}}" "y" "{{top}}" "width" "{{size}}" "height" "{{size}}" } } } """;

        VguiSurfaceHost host = new(
            static path => path switch
            {
                ClientScheme => [],
                "scripts/hud_textures.txt" => Encoding.UTF8.GetBytes(Icon(0, 48, 24)),
                "scripts/mod_textures.txt" => Encoding.UTF8.GetBytes(Icon(32, 0, 32)),
                _ => null,
            },
            static _ => null, new FpsPanelTests.SolidGdi(), static _ => (64, 64));
        VguiHud hud = new(host, new EntityModelSet());

        host.BeginFrame(640, 480);
        hud.Frame(Speaking("x"));

        hud.Viewport.Icons.ShouldNotBeNull().GetIcon("crosshair_default").ShouldNotBeNull().Rc.ShouldBe((32, 0, 64, 32));
        hud.Crosshair.DefaultCrosshair.ShouldBeSameAs(hud.Viewport.Icons.GetIcon("crosshair_default"));
    }

    private const string ClientScheme = "resource/ClientScheme.res", ChatScheme = "resource/ChatScheme.res";

    /// <summary>A scheme file of one font, so tall on a screen of 480.</summary>
    private static string Scheme(int tall) => $$""" Scheme { Colors { } Borders { } Fonts { "Default" { "1" { "name" "Tahoma" "tall" "{{tall}}" } } } } """;

    private static VguiSurfaceHost Host(IVguiGdi gdi, VguiMaterials? materials = null)
    {
        Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase)
        {
            [ClientScheme] = Scheme(12),
            [ChatScheme] = Scheme(20),
            ["scripts/HudLayout.res"] = """ x { HudVoiceStatus { "fieldName" "HudVoiceStatus" "visible" "1" "enabled" "1" "wide" "145" "tall" "400" } FreezePanel { "fieldName" "FreezePanel" "visible" "1" "enabled" "1" } } """,
            ["scripts/hudanimations_manifest.txt"] = "x { file scripts/a.txt }",
            ["scripts/a.txt"] = """
                event HudSpyDisguiseHide { Animate HudVoiceStatus Alpha "40" Linear 0.0 5.0 }
                event FlagOutlineHide { Animate HudCrosshair Alpha "60" Linear 0.0 5.0 }
                """,
            ["scripts/hud_textures.txt"] =
                """ "sprites/640_hud" { TextureData { "voice_player" { "file" "voice/icntlk_pl" "x" "0" "y" "0" "width" "32" "height" "32" } "plus" { "font" "Default" "character" "+" } } } """,
        };
        return new VguiSurfaceHost(path => files.TryGetValue(path, out string? text) ? Encoding.UTF8.GetBytes(text) : null, _ => null, gdi, _ => (32, 32)) { Materials = materials };
    }

    /// <summary>A GDI that knows which fonts it was given back, and answers for no other: Windows reads freed memory there.</summary>
    private sealed class OwnedGdi : IVguiGdi
    {
        private readonly HashSet<object> _held = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<object, int> _bytes = new(ReferenceEqualityComparer.Instance);

        /// <summary>Every character drawn, in order.</summary>
        public List<char> Drawn { get; } = [];

        public int Made { get; private set; }

        public int Freed { get; private set; }

        public bool AddFontResource(string path) => true;

        public void RemoveFontResource(string path)
        {
        }

        public bool FamilyExists(string family) => true;

        public VguiGdiFont? CreateFont(string face, int tall, int weight, bool italic, bool underline, bool strikeout, int charset, int quality)
        {
            object handle = new();
            _held.Add(handle);
            Made++;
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
