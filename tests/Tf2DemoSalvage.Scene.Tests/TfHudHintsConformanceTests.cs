using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudHintDisplay`, `CHudHintKeyDisplay` (hud_hintdisplay.cpp) and `CHudMenu` (menu.cpp): what a server tells or asks the recorder, B1309.</summary>
/// <remarks>On a screen of 640 by 480 with letters 10 wide and lines 12 tall; everything is said at time 10.</remarks>
public sealed class TfHudHintsConformanceTests
{
    private const string Scripts =
        """
        event HintMessageShow { Animate HudHintDisplay HintSize "1" Linear 0.0 1.0 }
        event HintMessageHide { Animate HudHintDisplay HintSize "0" Linear 0.0 1.0 }
        event KeyHintMessageShow { Animate HudHintKeyDisplay Alpha "255" Linear 0.0 1.0 }
        event KeyHintMessageHide { Animate HudHintKeyDisplay Alpha "0" Linear 0.0 1.0 }
        event MenuOpen { Animate HudMenu SelectionAlpha "255" Linear 0.0 0.1 }
        event MenuClose { Animate HudMenu SelectionAlpha "0" Linear 0.0 1.0 }
        """;

    private readonly List<string> _heard = [];
    private HudViewport _viewport = new();

    [SetUp]
    public void Build()
    {
        _heard.Clear();
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes(
                "Scheme { Colors { MenuColor \"1 2 3 200\" ItemColor \"4 5 6 100\" MenuBoxBg \"7 8 9 50\" } Borders { } Fonts { " +
                string.Concat(new[] { "Default", "MenuTextFont", "MenuItemFont", "HudHintText", "HudHintTextSmall", "HudHintTextLarge" }.Select(static name =>
                    name + " { 1 { name \"Verdana\" tall 12 } } ")) + "} }"),
            "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiSchemeFonts fonts = VguiSchemeFonts.Load(scheme, new VguiFontManager(new FakeGdi()), static _ => null, "english", 480);
        _viewport = new HudViewport
        {
            Wide = 640, Tall = 480, SoundEmitter = _heard.Add,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english", fonts)
            {
                Surface = new TextRecorder(), Localize = static token => token switch { "Hint_Go" => "go\nnow", "Hint_Keys" => "%+attack%hit%+jump%hop", _ => null },
                Read = static name => name.EndsWith("hints.txt", StringComparison.Ordinal) ? Encoding.UTF8.GetBytes(Scripts) : null,
            },
        };
        _viewport.Animations.SetScriptFile(_viewport, "scripts/hints.txt", wipeAll: true, _viewport.Context).ShouldBeTrue();
    }

    /// <summary>`SetHintText` (:117) and `PerformLayout` (:172): each line in the middle, the ground about them all, grown as `HintSize` grows; and it is heard.</summary>
    [Test]
    public void HintText_ANameOfTheGamesWords_IsItsLinesOnAGround()
    {
        TfHudHintDisplay hint = Shown(new TfHudHintDisplay(_viewport), 480, 100);
        hint.HandleUserMessage(Text("#Hint_Go"), State(10f));

        // A think lays out first and then asks for the next frame's.
        Solve(10.5f);
        Solve(10.5f);
        VguiLabel ground = (VguiLabel)hint.FindChildByName("HudHintDisplayLabel")!;

        // The widest line, "now", is 30; with 8 on each side 46, and half of it halfway.
        (ground.Wide, ground.X).ShouldBe((23, 228));
        Solve(11f);
        Solve(11.1f);
        int line = _viewport.Context!.GetFont("HudHintText", proportional: true)!.Height;
        line.ShouldBeGreaterThan(0);
        (ground.Wide, ground.X, ground.Tall).ShouldBe((46, 217, (2 * line) + 16));
        hint.Children.OfType<VguiLabel>().Where(label => label != ground).Select(static label => (label.Text, label.X, label.Y))
            .ShouldBe([("go", 230, ground.Y + 8), ("now", 225, ground.Y + 8 + line)]);
        _heard.ShouldBe(["Hud.Hint"]);
    }

    /// <summary>It is heard only where the server and the watcher have it so (:324), and an empty line has all the rest in it (cdll_util.cpp:879).</summary>
    [TestCase("sv_hudhint_sound")]
    [TestCase("cl_hudhint_sound")]
    public void HintText_WithItsSoundOff_IsNotHeard(string off)
    {
        TfHudHintDisplay hint = Shown(new TfHudHintDisplay(_viewport), 480, 100);
        hint.Show("a\n\nb", State(10f) with { ConVars = new HudConVars(name => name == off ? "0" : null, name => name == off ? "0" : null) });
        _heard.ShouldBeEmpty();
        hint.Children.OfType<VguiLabel>().Skip(1).Select(static label => label.Text).ShouldBe(["a", "\nb", "b"]);
    }

    /// <summary>A text of nothing takes the hint away and is not heard (:340), and one that is no name is itself, 127 letters of it (:290).</summary>
    [Test]
    public void HintText_NothingThenAPlainText_HidesThenShowsIt()
    {
        TfHudHintDisplay hint = Shown(new TfHudHintDisplay(_viewport), 480, 100);
        hint.HandleUserMessage(Text(string.Empty), State(10f));
        (_heard.Count, hint.Children.Count).ShouldBe((0, 1));
        hint.Show(new string('a', 200), State(10f));
        hint.Children.OfType<VguiLabel>().Last().Text.Length.ShouldBe(127);
    }

    /// <summary>
    /// `SetHintText` (:455): each command as its key beside what it does, a row for each two; the panel as large as they, its right side and its bottom where
    /// the layout's "r" had them (:745-757).
    /// </summary>
    [Test]
    public void KeyHintText_CommandsAndWords_StandInTwoColumns()
    {
        TfHudHintKeyDisplay keys = Shown(new TfHudHintKeyDisplay(_viewport), 100, 200, "r120", "r340");
        keys.ShouldDraw(State(10f)).ShouldBeFalse();
        (int right, int bottom) = (keys.X + keys.Wide, keys.Y + keys.Tall);
        keys.HandleUserMessage(Text("#Hint_Keys", count: 1), State(10f));
        Solve(10f);
        Solve(10.5f);
        keys.ShouldDraw(State(10.5f)).ShouldBeTrue();
        VguiLabel[] labels = [.. keys.Children.OfType<VguiLabel>()];
        labels.Select(static label => label.Text).ShouldBe(["MOUSE1", "hit", "SPACE", "hop"]);

        // "MOUSE1" is 60 wide: 8, 60 and 8 to the second column, and 8, 30 after it.
        labels.Select(static label => label.X).ShouldBe([8, 76, 8, 76]);
        labels[2].Y.ShouldBe(8 + labels[0].Tall + 8);
        (keys.Wide, keys.Tall).ShouldBe((8 + 76 + 30, 8 + (2 * (labels[0].Tall + 8))));
        (keys.X + keys.Wide, keys.Y + keys.Tall).ShouldBe((right, bottom));
        keys.Reset();
        keys.ShouldDraw(State(10.5f)).ShouldBeFalse();
    }

    /// <summary>Two texts at once, and a name the game has no words for, are none (:771, :487).</summary>
    [TestCase(2, "#Hint_Keys")]
    [TestCase(1, "#Hint_None")]
    [TestCase(1, "")]
    public void KeyHintText_WhatItCannotShow_ShowsNothing(int count, string text)
    {
        TfHudHintKeyDisplay keys = Shown(new TfHudHintKeyDisplay(_viewport), 100, 200);
        keys.HandleUserMessage(Text(text, count), State(10f));
        Solve(10f);
        Solve(11f);
        keys.ShouldDraw(State(11f)).ShouldBeFalse();
        keys.Children.ShouldBeEmpty();
    }

    /// <summary>`Paint` (:166): at the left in the middle of the height, an item in its color, "->" said by nothing, an empty line left out.</summary>
    [Test]
    public void ShowMenu_LinesAndItems_AreDrawnAtTheLeft()
    {
        TfHudMenu menu = Shown(new TfHudMenu(_viewport), 640, 480);
        menu.HandleUserMessage(Menu("ab\n\n->1c\n"), State(10f));
        TextRecorder drawn = Drawn(menu, 10.5f);

        // Two lines of 12: (480 - 24 - 20) / 2.
        string.Join(' ', drawn.Glyphs).ShouldBe("a@20,218 b@30,218 1@20,230 c@30,230");
        drawn.TextColors.ShouldBe([(1, 2, 3, 200), (1, 2, 3, 200), (4, 5, 6, 100), (4, 5, 6, 100)]);
        drawn.Calls.ShouldContain("color 7 8 9 50");
    }

    /// <summary>A text in parts is one, shown with its last (:480-506); `Reset` (:87) forgets the parts and leaves what is up.</summary>
    [Test]
    public void ShowMenu_InParts_IsOneText()
    {
        TfHudMenu menu = Shown(new TfHudMenu(_viewport), 640, 480);
        menu.HandleUserMessage(Menu("a", more: true), State(10f));
        Drawn(menu, 10f).Glyphs.ShouldBeEmpty();
        menu.HandleUserMessage(Menu("b"), State(10f));
        Drawn(menu, 10f).Glyphs.Count.ShouldBe(2);
        menu.HandleUserMessage(Menu("cde", more: true), State(10f));
        menu.Reset();
        Drawn(menu, 10f).Glyphs.Count.ShouldBe(2);
        menu.HandleUserMessage(Menu("f"), State(10f));
        Drawn(menu, 10f).Glyphs.Count.ShouldBe(1);
        menu.SeekReset();
        menu.ShouldDraw(State(10f)).ShouldBeFalse();
    }

    /// <summary>It is gone past five seconds whatever was asked (:112), a second past its time where that is less (:126), and a second past one with no keys (:364).</summary>
    [TestCase(0, 15f, 15.1f)]
    [TestCase(20, 15f, 15.1f)]
    [TestCase(255, 15f, 15.1f)]
    [TestCase(2, 12.9f, 13f)]
    public void ShouldDraw_AsItsTimeRunsOut_IsFalse(byte seconds, float there, float gone)
    {
        TfHudMenu menu = Shown(new TfHudMenu(_viewport), 640, 480);
        menu.HandleUserMessage(Menu("a", seconds: seconds), State(10f));
        (menu.ShouldDraw(State(there)), menu.ShouldDraw(State(gone))).ShouldBe((true, false));
        menu.HandleUserMessage(Menu("a"), State(20f));
        menu.HandleUserMessage(Menu("b", keys: 0), State(20f));
        (menu.ShouldDraw(State(20.9f)), menu.ShouldDraw(State(21f))).ShouldBe((true, false));
    }

    private static HudState State(float now) => new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: now, LocalIndex: 1) with
    {
        KeyLookupBinding = static command => command switch { "attack" => "MOUSE1", "jump" => "SPACE", _ => null },
    };

    private static SceneUserMessage Text(string text, int? count = null) =>
        new(1, 0, (byte[])[.. count is { } number ? new[] { (byte)number } : [], .. Encoding.UTF8.GetBytes(text), 0]);

    private static SceneUserMessage Menu(string text, bool more = false, byte seconds = 0, byte keys = 3) =>
        new(1, 0, (byte[])[keys, 0, seconds, more ? (byte)1 : (byte)0, .. Encoding.UTF8.GetBytes(text), 0]);

    private T Shown<T>(T panel, int wide, int tall, string x = "0", string y = "0")
        where T : VguiPanel
    {
        VguiLayout.SolveTraverse(_viewport, _viewport.Context!, forceApplySchemeSettings: true);
        panel.ApplySettings(
            KeyValuesTree.Load(Encoding.UTF8.GetBytes($"P {{ xpos {x} ypos {y} wide {wide} tall {tall} }}"), "p.res", static _ => null), _viewport.Context!);
        // The layout's defaults show it (`m_flAlpha`, "255"), and the reset that ends a load does not (baseviewport.cpp:753).
        (panel as TfHudHintKeyDisplay)?.Reset();
        Solve(10f);
        return panel;
    }

    private void Solve(float now)
    {
        _viewport.SetState(State(now));
        _viewport.Animations.UpdateAnimations(now, _viewport.Context!);
        VguiLayout.SolveTraverse(_viewport, _viewport.Context!);
    }

    private TextRecorder Drawn(TfHudMenu menu, float now)
    {
        TextRecorder surface = new();
        Solve(now);
        menu.Paint(surface, _viewport.Context!);
        return surface;
    }
}
