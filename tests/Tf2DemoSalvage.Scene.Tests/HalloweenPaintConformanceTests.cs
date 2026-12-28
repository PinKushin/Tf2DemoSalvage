using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A Halloween paint spell's color: <c>CEconItemView::GetModifiedRGBValue</c>'s override and <c>RemapOverridePaintIndexToRGB</c>
/// (econ_item_view.cpp:1248-1558, :1576-1594; B1009).
/// </summary>
public sealed class HalloweenPaintConformanceTests
{
    private const int SpelledItem = 40;
    private const int UnknownSpellItem = 41;
    private const int Paint = 0xE7B53B;

    private const string Schema = """
        "items_game"
        {
            "attributes"
            {
                "142" { "name" "set item tint rgb" }
                "1004" { "name" "SPELL: set item tint RGB" }
            }
            "items"
            {
                "40" { "static_attrs" { "set item tint rgb" "15185211" "SPELL: set item tint RGB" "3" } }
                "41" { "static_attrs" { "set item tint rgb" "15185211" "SPELL: set item tint RGB" "6" } }
            }
        }
        """;

    /// <summary>Every color of every spell, both teams', against the SDK's own tables, read halfway to the next one.</summary>
    [TestCase(0, false, "WitchYellow")]
    [TestCase(1, false, "DistinctiveLackOfSanity")]
    [TestCase(2, true, "OverabundanceOfRottingFlesh")]
    [TestCase(3, false, "TheFlamesBelow")]
    [TestCase(3, true, "BubbleBubble")]
    [TestCase(4, true, "ThatQueesyFeeling")]
    [TestCase(5, false, "AfraidOfShadowsDark")]
    public void At_HalfwayBetweenTwoSamples_IsTheSdksBlend(int spell, bool blue, string table)
    {
        string source = Skip.Unless(SourceSdk.Text("src/game/shared/econ/econ_item_view.cpp"), SourceSdk.Missing);
        Match found = Regex.Match(source, $@"k_un{table}\[\]\s*=\s*\{{(?<all>[^}}]*)\}}", RegexOptions.None, TimeSpan.FromSeconds(5));
        List<int> samples =
        [
            .. Regex.Matches(found.Groups["all"].Value, @"\d+", RegexOptions.None, TimeSpan.FromSeconds(5))
                .Select(static number => int.Parse(number.Value, CultureInfo.InvariantCulture)),
        ];
        samples.Count.ShouldBe(256, "the control: the table was read");

        for (int index = 0; index < samples.Count; index++)
        {
            int color = HalloweenPaint.At(spell, blue, (index + 0.5f) / 22f);

            foreach (int shift in (int[])[16, 8, 0])
            {
                float half = (((samples[index] >> shift) & 0xFF) + ((samples[(index + 1) % 256] >> shift) & 0xFF)) / 2f;

                // Cut to an int from a blend a hair either side of the half.
                ((color >> shift) & 0xFF).ShouldBeInRange((int)(half - 0.01f), (int)(half + 0.01f), $"sample {index}, bit {shift}");
            }
        }
    }

    [TestCase(-1)]
    [TestCase(6)]
    public void At_NoSuchSpell_IsZero(int spell) => HalloweenPaint.At(spell, blue: false, 1f).ShouldBe(0);

    /// <summary>`:1540`: 256 colors at 22 a second, round and round.</summary>
    [Test]
    public void At_TheStartOfTheMap_IsTheFirstColor() => HalloweenPaint.At(3, blue: false, 0f).ShouldBe(11548953);

    /// <summary>
    /// While it is Halloween the spell hides the paint, by team and by the time; at any other time the paint shows (:1583). A spell with no
    /// color hides the paint and tints nothing.
    /// </summary>
    [TestCase(SpelledItem, SceneTeams.Red, null, Paint)]
    [TestCase(SpelledItem, SceneTeams.Red, 0f, 11548953)]
    [TestCase(SpelledItem, SceneTeams.Blu, 0f, 9094364)]
    [TestCase(UnknownSpellItem, SceneTeams.Red, null, Paint)]
    [TestCase(UnknownSpellItem, SceneTeams.Red, 0f, null)]
    public void PaintFor_ASpelledItem_IsTheSpellsColorAtHalloweenAlone(int item, int team, float? time, int? expected)
    {
        WeaponModels weapons = new(_ => Encoding.UTF8.GetBytes(Schema), NullLogger.Instance);
        SceneProp hat = new SceneProp(9, "models/player/items/all_class/hat.mdl", SceneModelKind.Studio, new ScenePose()) with { ItemDefinitionIndex = item };

        (float Red, float Green, float Blue)? tint = null;

        if (expected is { } packed)
        {
            tint = (((packed >> 16) & 0xFF) / 255f, ((packed >> 8) & 0xFF) / 255f, (packed & 0xFF) / 255f);
        }

        weapons.PaintFor(hat, team, time).ShouldBe(tint);
    }
}
