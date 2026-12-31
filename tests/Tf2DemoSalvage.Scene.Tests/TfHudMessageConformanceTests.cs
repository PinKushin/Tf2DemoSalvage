using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudMessage` (message.cpp): what a server writes on the screen, B1309.</summary>
/// <remarks>On a screen of 640 by 480 with letters 10 wide and lines 12 tall; everything is said at time 10.</remarks>
public sealed class TfHudMessageConformanceTests
{
    private readonly List<string> _drawn = [];

    [SetUp]
    public void Forget() => _drawn.Clear();

    /// <summary>`XPosition` and `YPosition` (:326-368): from the left and the top, from the right and the bottom, in the middle, and never off the screen.</summary>
    [TestCase(0.25f, 0.5f, "a@160,240 b@170,240")]
    [TestCase(-1f, -1f, "a@310,234 b@320,234")]
    [TestCase(-0.5f, -0.25f, "a@300,348 b@310,348")]
    [TestCase(1f, 1f, "a@620,468 b@630,468")]
    [TestCase(-3f, -3f, "a@0,0 b@10,0")]
    public void Paint_AMessage_StandsWhereItSays(float x, float y, string drawn)
    {
        Said(Words("ab", x: x, y: y)).At(11f);
        string.Join(' ', _drawn).ShouldBe(drawn);
    }

    /// <summary>Each line in the middle for itself, and one sent from the right by the widest of them; a line that starts a new one takes its room (:483-560).</summary>
    [TestCase(-1f, "a@305,228 b@315,228 c@325,228 d@315,240")]
    [TestCase(-0.5f, "a@290,228 b@300,228 c@310,228 d@290,240")]
    public void Paint_AMessageOfLines_SetsThemUnderEachOther(float x, string drawn)
    {
        Said(Words("abc\nd", x: x, y: -1f)).At(11f);
        string.Join(' ', _drawn).ShouldBe(drawn);
    }

    /// <summary>It comes in a second and goes in two, there for three between; 255 of a color is 254 of it all there (`>> 8`, :404), and it is gone past its six seconds.</summary>
    [TestCase(10f, 0, 0)]
    [TestCase(10.5f, 128, 127)]
    [TestCase(11f, 255, 254)]
    [TestCase(14f, 255, 254)]
    [TestCase(15f, 128, 127)]
    [TestCase(16f, 0, 0)]
    [TestCase(16.1f, null, null)]
    public void Paint_ThroughItsLife_FadesInAndOut(float now, int? alpha, int? red)
    {
        Shown shown = Said(Words("a", effect: 1, fadeIn: 1f, hold: 3f, fadeOut: 2f));
        string.Join(' ', shown.At(now).Select(static color => $"{color.Alpha},{color.Red}")).ShouldBe(alpha is null ? string.Empty : $"{alpha},{red}");
        shown.Panel.Slots.Any.ShouldBe(alpha is not null);
    }

    /// <summary>
    /// Effect 2 writes a letter each half second, in the second color, which goes over into the first in a second (:363-392). "\n" is a letter of the count,
    /// by which it stands for `strlen` of them, and the letters not written yet are black.
    /// </summary>
    [TestCase(10.4f, "black black")]
    [TestCase(10.5f, "0,253,0 black")]
    [TestCase(11f, "127,126,0 0,253,0")]
    [TestCase(12.5f, "254,0,0 254,0,0")]
    [TestCase(14.4f, "254,0,0 254,0,0")]
    [TestCase(15f, "127,0,0 127,0,0")]
    [TestCase(15.6f, "")]
    public void Paint_AMessageWrittenOut_ComesALetterAtATime(float now, string colors)
    {
        Shown shown = Said(Words("a\nb", effect: 2, fadeIn: 0.5f, hold: 3f, fadeOut: 1f, write: 1f));
        string.Join(' ', shown.At(now).Select(static color => (color.Red, color.Green, color.Blue) is (0, 0, 0) ? "black" : $"{color.Red},{color.Green},{color.Blue}")).ShouldBe(colors);
    }

    /// <summary>
    /// A channel is one text: a message on it changes the one that is up, and is drawn a second time over it until that one's own time is out. One of another
    /// channel stands beside it, and the seventh channel is the first (:857, :795-806).
    /// </summary>
    [Test]
    public void HandleUserMessage_AnotherOnItsChannel_ChangesTheOneThatIsUp()
    {
        Shown shown = Said(Words("a", channel: 1, hold: 3f));
        shown.Say(Words("b", channel: 7, hold: 3f), 12f);
        shown.Say(Words("c", channel: 2, hold: 3f, x: 0.5f), 12f);
        shown.At(12.5f);
        string.Join(' ', _drawn).ShouldBe("b@0,0 b@0,0 c@320,0");
        shown.At(13.5f);
        string.Join(' ', _drawn).ShouldBe("b@0,0 c@320,0");
    }

    /// <summary>Sixteen are up at most, and one more is not shown; a kind the client does not know is never drawn (:675).</summary>
    [Test]
    public void HandleUserMessage_PastTheSixteenth_IsNotShown()
    {
        Shown shown = Said(Words("a", effect: 3));
        shown.At(10f);
        _drawn.ShouldBeEmpty();

        for (int at = 0; at < 17; at++)
        {
            shown.Say(Words("a", hold: 3f), 10f);
        }

        shown.At(10f).Count.ShouldBe(16);
    }

    /// <summary>A name of the game's own words is those, with its newline or without (:474-491); a body cut short says nothing and breaks nothing.</summary>
    [Test]
    public void Paint_ANameOfTheGamesWords_IsThose()
    {
        Said(Words("#Greeting\n", hold: 3f)).At(10f);
        string.Join(' ', _drawn).ShouldBe("h@0,0 i@10,0");
        Said([1, 0]).At(10f).ShouldBeEmpty();
    }

    /// <summary>It is there only while something is up, and goes with the rest of the HUD (:575).</summary>
    [Test]
    public void ShouldDraw_WithNothingUp_IsFalse()
    {
        Shown shown = Said(Words("a", hold: 3f));
        shown.Panel.ShouldDraw(State(10f)).ShouldBeTrue();
        shown.Panel.Slots.Take(null);
        shown.Panel.ShouldDraw(State(10f)).ShouldBeFalse();
    }

    private static HudState State(float now) => new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: now, LocalIndex: 1);

    private static byte[] Words(
        string text, int channel = 0, float x = 0f, float y = 0f, int effect = 0, float fadeIn = 0f, float fadeOut = 0f, float hold = 9f, float write = 0f) =>
    [
        (byte)channel, .. BitConverter.GetBytes(x), .. BitConverter.GetBytes(y), 255, 0, 0, 0, 0, 255, 0, 0, (byte)effect,
        .. BitConverter.GetBytes(fadeIn), .. BitConverter.GetBytes(fadeOut), .. BitConverter.GetBytes(hold), .. BitConverter.GetBytes(write), .. Encoding.UTF8.GetBytes(text), 0,
    ];

    private Shown Said(byte[] body)
    {
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { CenterPrintText { 1 { name \"Trebuchet MS\" tall 18 } } } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiSchemeFonts fonts = VguiSchemeFonts.Load(scheme, new VguiFontManager(new FakeGdi()), static _ => null, "english", 480);
        HudViewport viewport = new()
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english", fonts)
            {
                Surface = new TextRecorder(), Localize = static token => token == "Greeting" ? "hi" : null,
            },
        };
        Shown shown = new(viewport, new TfHudMessage(viewport), _drawn);
        VguiLayout.SolveTraverse(viewport, viewport.Context, forceApplySchemeSettings: true);
        shown.Say(body, 10f);
        return shown;
    }

    private sealed record Shown(HudViewport Viewport, TfHudMessage Panel, List<string> Drawn)
    {
        public void Say(byte[] body, float now) => Panel.HandleUserMessage(new SceneUserMessage(1, 27, body) { Name = SceneUserMessage.HudMsg }, State(now));

        /// <summary>The colors of what is painted then, letter by letter; <see cref="Drawn"/> has the letters.</summary>
        public List<(byte Red, byte Green, byte Blue, byte Alpha)> At(float now)
        {
            TextRecorder surface = new();
            Viewport.SetState(State(now));
            Panel.Paint(surface, Viewport.Context!);
            Drawn.Clear();
            Drawn.AddRange(surface.Glyphs);
            return surface.TextColors;
        }
    }
}
