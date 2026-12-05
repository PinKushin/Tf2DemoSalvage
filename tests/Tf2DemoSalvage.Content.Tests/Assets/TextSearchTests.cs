using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Probe.Probes;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>The `game-file` probe's text rules (D280): which files are text, the path pattern, and the matching lines.</summary>
public sealed class TextSearchTests
{
    [Test]
    public void Decode_Utf16LittleEndianWithItsMark_IsTheText()
    {
        // TF2's localization files are UTF-16: full of NULs, and the files most worth searching.
        byte[] content = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("\"TF_Weapon\"")];

        TextSearch.Decode(content).ShouldBe("\"TF_Weapon\"");
    }

    [Test]
    public void Decode_Utf8WithItsMark_DropsTheMark() =>
        TextSearch.Decode([0xEF, 0xBB, 0xBF, (byte)'a']).ShouldBe("a");

    [Test]
    public void Decode_ANulPastTheFirstKilobyte_IsBinary()
    {
        byte[] content = Enumerable.Repeat((byte)'a', 4096).ToArray();
        content[^1] = 0;

        TextSearch.Decode(content).ShouldBeNull();
    }

    [Test]
    public void Decode_PlainAscii_IsTheText() => TextSearch.Decode("abc"u8.ToArray()).ShouldBe("abc");

    [Test]
    public void Matches_CrlfLines_MatchAnAnchoredEndAndNumberFromOne()
    {
        (int Line, string Text)[] found = TextSearch.Matches("one\r\ntwo\r\nthree", new Regex("o$", RegexOptions.None, TextSearch.MatchTimeout)).ToArray();

        found.ShouldBe([(2, "two")]);
    }

    [Test]
    public void Matches_ALineLongerThanTheCap_IsCutAroundTheMatch()
    {
        string line = new string('x', 1000) + "needle" + new string('y', 1000);

        string shown = TextSearch.Matches(line, new Regex("needle", RegexOptions.None, TextSearch.MatchTimeout)).Single().Text;

        shown.Length.ShouldBe(TextSearch.MaxShown + 2);
        shown.ShouldContain("needle");
    }

    [TestCase("scripts/*.txt", "SCRIPTS/ITEMS_GAME.TXT", true)]
    [TestCase("scripts/*.txt", "scripts/items/items_game.res", false)]
    [TestCase("scripts\\items", "scripts/items/items_game.txt", true)]
    [TestCase("resource/tf_?.txt", "resource/tf_x.txt", true)]
    [TestCase("resource", "materials/resource.vmt", false)]
    public void Glob_APattern_MatchesWholeOrAsAPrefix(string pattern, string path, bool expected)
    {
        ArgumentNullException.ThrowIfNull(path);

        TextSearch.Glob(pattern).IsMatch(path).ShouldBe(expected);
    }

    [TestCase("tf2_misc_000.vpk", true)]
    [TestCase("maps/cp_badlands.BSP", true)]
    [TestCase("scripts/items/items_game.txt", false)]
    public void IsBinaryByName_AnExtension_SaysWhetherItIsRead(string path, bool expected) =>
        TextSearch.IsBinaryByName(path).ShouldBe(expected);
}
