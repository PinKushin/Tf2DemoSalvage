using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The first-stated team and class table (D217), an addition above the engine.</summary>
public sealed class FirstStatedRosterTests
{
    private static ScenePlayer Player(int? team, int? playerClass, int serial = 0) =>
        new(3, 0f, 0f, 0f, team, 125, playerClass) { SerialNumber = serial };

    /// <remarks>**The addition itself**: the first statement fills an unstated player, not a later one.</remarks>
    [Test]
    public void Fill_PlayerBeforeTheirFirstStatement_ReadsTheFirstStatement()
    {
        FirstStatedRoster roster = new();
        roster.Observe(3, 0, (null, null));
        roster.Knows(3, 0).ShouldBeFalse();
        roster.Observe(3, 0, (2, null));
        roster.Knows(3, 0).ShouldBeFalse();
        roster.Observe(3, 0, (3, 5));
        roster.Knows(3, 0).ShouldBeTrue();
        roster.Observe(3, 0, (3, 7));

        ScenePlayer filled = roster.Fill(Player(null, null));

        (filled.Team, filled.PlayerClass).ShouldBe((2, 5));
    }

    /// <remarks>**Never overwrites the demo**: a stated team stays, and only the missing class is filled.</remarks>
    [Test]
    public void Fill_TeamStatedClassMissing_KeepsTheTeamAndFillsTheClass()
    {
        FirstStatedRoster roster = new();
        roster.Observe(3, 0, (2, 5));

        ScenePlayer filled = roster.Fill(Player(3, null));

        (filled.Team, filled.PlayerClass).ShouldBe((3, 5));
    }

    /// <remarks>A newcomer in the slot is another player (B727).</remarks>
    [Test]
    public void Fill_AnotherSerialInTheSlot_IsNotFilled()
    {
        FirstStatedRoster roster = new();
        roster.Observe(3, 0, (2, 5));

        roster.Fill(Player(null, null, serial: 1)).Team.ShouldBeNull();
    }
}
