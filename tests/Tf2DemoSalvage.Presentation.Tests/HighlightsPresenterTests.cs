using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The list of a demo's moments as the window shows it (D300 step 2).</summary>
public sealed class HighlightsPresenterTests
{
    private static readonly Highlight[] Found =
    [
        new(HighlightKinds.Airshot | HighlightKinds.Medic, 1000, 1000, 3, "Ann") { Victim = "Bob", Weapon = "tf_projectile_rocket", Kills = 1, Charge = 82 },
        new(HighlightKinds.None, 2000, 2000, 4, "Cid") { Victim = "Ann", Weapon = "scattergun", Kills = 1 },
        new(HighlightKinds.None, 2500, 2500, 4, "Cid") { Victim = "Cid", Weapon = "world" },
        new(HighlightKinds.Streak, 4000, 4400, 4, "Cid") { Kills = 3 },
        new(HighlightKinds.Life, 4100, 12100, 3, "Ann") { Kills = 5 },
    ];

    /// <summary>At a hundredth of a second a tick: what each is, whose, and when.</summary>
    [Test]
    public void Row_OfEachKind_SaysWhenWhatAndWho()
    {
        HighlightsPresenter list = Opened();

        Enumerable.Range(0, list.Count).Select(at => list.Row(at)).ShouldBe(
        [
            new HighlightRow("0:10", "Airshot, Medic at 82%: Ann > Bob (rocket)"),
            new HighlightRow("0:40", "3 kills in 4 s: Cid"),
            new HighlightRow("0:41", "5 kills in one life of 1:20: Ann"),
        ]);
        list.Row(list.Count).ShouldBeNull();
    }

    /// <summary>The kinds and the search narrow together, and a death is listed where every one is asked for.</summary>
    [TestCase("Every death", "", 3)]
    [TestCase("Every death", "scatter", 1)]
    [TestCase("Airshots", "", 1)]
    [TestCase("Airshots", "cid", 0)]
    [TestCase("Big lives", "ann", 1)]
    public void Filter_ByKindAndText_LeavesThoseOfBoth(string kind, string search, int rows)
    {
        HighlightsPresenter list = Opened();

        list.Filter(HighlightsPresenter.Kinds.ToList().IndexOf(kind), search);

        list.Count.ShouldBe(rows);
    }

    /// <summary>A jump lands five seconds before, never before the demo, and a death by nobody's hand is the dead one's.</summary>
    [Test]
    public void Jump_ToARow_IsBeforeItAndWhoseItIs()
    {
        HighlightsPresenter list = Opened();

        list.Jump(0).ShouldBe((500, 3));
        list.Jump(2).ShouldBe((4100, 3), "a life from its spawn: before it he is dead");
        list.Open([Found[0] with { Tick = 100 }], 0.01d);
        list.Jump(0).ShouldBe((0, 3));
        list.Jump(1).ShouldBeNull();
        list.Filter(HighlightsPresenter.Kinds.Count - 1, string.Empty);
        list.Open([Found[2]], 0.01d);
        list.Row(0).ShouldBe(new HighlightRow("0:25", "Cid died"));
    }

    private static HighlightsPresenter Opened()
    {
        HighlightsPresenter list = new();
        list.Open(Found, 0.01d);
        return list;
    }
}
