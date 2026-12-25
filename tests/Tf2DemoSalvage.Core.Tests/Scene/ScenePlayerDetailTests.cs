using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `ScenePlayer`'s rarely-changing half, held by reference so frames can share it (D217), must read exactly as the
/// inline fields it replaced.
/// </summary>
/// <remarks>
/// **Why it exists**: an 800-byte struct per player per frame was 1,498 MB of f12's 2,948 MB demo, and most of it
/// was these fields, unchanged since the tick before. Sharing is only safe while nothing a reader can observe changes —
/// values, `with`, equality — which is what these hold.
/// </remarks>
public sealed class ScenePlayerDetailTests
{
    private static ScenePlayer Player() => new(1, 0f, 0f, 0f, 2, 125, 5);

    /// <remarks>**The copy-on-write**: a `with` that sets a detail member must not reach back into the original's.</remarks>
    [Test]
    public void With_ADetailMember_LeavesTheOriginalUnchanged()
    {
        ScenePlayer original = Player() with { MaxHealth = 150, CloakMeter = 40f };

        ScenePlayer changed = original with { MaxHealth = 175 };

        (original.MaxHealth, original.CloakMeter, changed.MaxHealth, changed.CloakMeter).ShouldBe((150, 40f, 175, 40f));
    }

    /// <remarks>
    /// **A default set explicitly equals one never set**, as it did when the field was inline — a detail equal to
    /// every default is stored as none.
    /// </remarks>
    [Test]
    public void Equals_ADefaultSetExplicitly_EqualsOneNeverSet()
    {
        (Player() with { Gravity = 0f, MaxHealth = null }).ShouldBe(Player());
    }

    /// <remarks>The control for the line above: a value that is not the default makes them differ.</remarks>
    [Test]
    public void Equals_ADetailMemberSet_DiffersFromOneNeverSet()
    {
        (Player() with { Gravity = 1f }).ShouldNotBe(Player());
    }

    /// <remarks>What makes an unchanged detail equal its last: a list read again with the same elements is the one held.</remarks>
    [Test]
    public void Shared_AListReadAgain_IsTheOneHeldOnlyWithTheSameElements()
    {
        int[] held = [1, 2];
        int[] changed = [1, 3];

        ClientReads.Shared(held, new[] { 1, 2 }).ShouldBeSameAs(held);
        ClientReads.Shared(held, changed).ShouldBeSameAs(changed);
        ClientReads.Shared(null, changed).ShouldBeSameAs(changed);
        ClientReads.Shared(held, null).ShouldBeNull();
        (new ScenePlayerDetail { Ammo = held } == new ScenePlayerDetail { Ammo = ClientReads.Shared(held, new[] { 1, 2 }) }).ShouldBeTrue();
        (new ScenePlayerDetail { Ammo = held } == new ScenePlayerDetail { Ammo = changed }).ShouldBeFalse();
    }

    /// <remarks>**The output-level half**: a recorder's `m_iHideHUD`, held across three ticks or changed on the last.</remarks>
    [TestCase(null, 4)]
    [TestCase(8, 8)]
    public void PlayersAt_ARecordersHideHud_IsReadAtEveryTick(int? changedTo, int last)
    {
        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoOfLocalData([10, 11, 12], changedTo, (1, 5, 4)));

        new[] { 10, 11, 12 }.Select(tick => played.PlayersAt(tick).Single(player => player.EntityIndex == 1).HideHud)
            .ShouldBe([4, 4, last]);
    }
}
