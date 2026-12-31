using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

using static Tf2DemoSalvage.Core.Tests.Scene.EntityWorld;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A capture as the client counts it down between the server's updates, which come about every three seconds, and the announcer's
/// warnings: `C_BaseTeamObjectiveResource::SetCappingTeam`, `OnDataChanged` and `ClientThink` (c_team_objectiveresource.cpp:193-464) and
/// `C_TFObjectiveResource::SetCappingTeam` (c_tf_objective_resource.cpp:136), B1336 and B1337. BLU takes a point of 22 seconds that nobody owns; the
/// local player is RED.
/// </summary>
public sealed class SceneObjectivesCaptureConformanceTests
{
    private const string Table = "DT_BaseTeamObjectiveResource.";
    private const string Neutral = "Announcer.ControlPointContested_Neutral";

    private float _now;
    private SceneObjectives? _last;
    private int? _team;
    private string _warnSound = string.Empty;

    [SetUp]
    public void Begin()
    {
        (_team, _warnSound) = (2, "Map.Warn");
        _now = 8f;
        _last = null;
        After(0f, new Point());
    }

    [Test]
    public void Read_ACaptureBegins_CountsFromTheWholeTimeWhateverTheLastShareWas()
    {
        After(1f, new Point { Lazy = 0.113f });
        SceneControlPoint point = After(1f, new Point { Lazy = 0.113f, Capping = 3, InZone = 3, Blue = 1 });

        (point.CapTimeLeft, point.CapPercent).ShouldBe((22f, 0f));
    }

    [Test]
    public void Read_BetweenTheServersUpdates_CountsDownByThePlayersOnThePoint()
    {
        After(1f, Taken(1));
        After(1f, Taken(1)).CapTimeLeft.ShouldBe(21f, 1e-4f);

        // "Diminishing returns for successive players": a second counts half, a third a third.
        After(1f, Taken(3)).CapTimeLeft.ShouldBe(21f - 1f - (1f / 2f) - (1f / 3f), 1e-4f);
        After(0.05f, Taken(3)).CapTimeLeft.ShouldBe(21f - 1f - (1f / 2f) - (1f / 3f), 1e-4f, "the control: it thinks every tenth of a second");
        After(1f, Taken(3) with { Scales = false }).CapTimeLeft.ShouldBe(21f - 1f - (1f / 2f) - (1f / 3f) - 1.05f, 1e-4f);
    }

    [Test]
    public void Read_TheServersShareArrives_TakesIt()
    {
        After(1f, Taken(1));

        After(0.05f, Taken(1) with { Lazy = 0.5f }).CapTimeLeft.ShouldBe(11f, 1e-4f);
        After(1f, Taken(1) with { Lazy = 0.5f }).CapTimeLeft.ShouldBe(10f - 0.05f, 1e-4f, "it is counted from the last think, as TF2 does");
    }

    [Test]
    public void Read_NobodyOnThePoint_GoesBack()
    {
        Point left = Taken(0) with { InZone = 0 };

        After(1f, Taken(1) with { Lazy = 0.5f });
        After(1f, left with { Lazy = 0.5f }).CapTimeLeft.ShouldBe(11f + (22f / 90f), 1e-4f);
        After(1f, left with { Lazy = 0.5f }, new SceneGameRules { Overtime = true }).CapTimeLeft.ShouldBe(11f + (22f / 90f * 7f), 1e-4f, "six times as fast in overtime");
        After(1f, left with { Lazy = 0.5f, Locked = true }).CapTimeLeft.ShouldBe(0f, "not cappable at all: wiped");
    }

    [Test]
    public void Read_NobodyOnAPointThatTakesNoCountOfPlayers_GoesBackAsFastAsItWasTaken()
    {
        After(1f, Taken(1) with { Lazy = 0.5f, Scales = false });

        After(1f, new Point { Capping = 3, Lazy = 0.5f, Scales = false }).CapTimeLeft.ShouldBe(12f, 1e-4f);
    }

    /// <summary>TF2 thinks on for good (:463), so what the server sends of a capture that was wiped counts again, from the last think that had one.</summary>
    [Test]
    public void Read_AShareArrivesAfterAWipe_CountsAgain()
    {
        Point left = Taken(0) with { InZone = 0, Lazy = 0.5f };

        After(1f, Taken(1) with { Lazy = 0.5f });
        After(1f, left with { Locked = true }).CapTimeLeft.ShouldBe(0f, "the control: wiped");
        _last!.NextThink.ShouldBeNull();
        After(1f, left with { Lazy = 0.4f }).CapTimeLeft.ShouldBe(8.8f, 1e-4f);
        After(1f, left with { Lazy = 0.4f }).CapTimeLeft.ShouldBe(8.8f + (22f / 90f * 2f), 1e-4f);
    }

    /// <summary>In arena the client allows a capture five seconds before the server does, once the round is on (tf_gamerules.cpp:16796).</summary>
    [TestCase(7, 15f, true)]
    [TestCase(7, 14.9f, false)]
    [TestCase(4, 30f, false)]
    public void TeamMayCapturePoint_InArena_IsFromFiveSecondsBefore(int roundState, float now, bool may) =>
        _last!.TeamMayCapturePoint(new SceneGameRules { GameType = SceneGameRules.GameTypeArena, CapturePointEnableTime = 20f }, roundState, now, 3, 0).ShouldBe(may);

    [Test]
    public void Read_TheOtherTeamAloneOnThePoint_TakesItBackAsFastAsItWasTaken()
    {
        After(1f, Taken(1) with { Lazy = 0.5f });

        After(1f, Taken(0) with { Lazy = 0.5f, InZone = 2, Red = 2 }).CapTimeLeft.ShouldBe(11f + 1.5f, 1e-4f);
    }

    [Test]
    public void Read_ABlockedCapture_Stands()
    {
        After(1f, Taken(1));
        After(1f, Taken(1) with { Blocked = true }).CapTimeLeft.ShouldBe(22f);
        After(1f, Taken(1)).CapTimeLeft.ShouldBe(21f, 1e-4f, "and what it stood does not count after");
    }

    [Test]
    public void Read_ThePointIsTaken_HasNothingLeft()
    {
        After(1f, Taken(1));
        After(1f, new Point { Owner = 3 }).CapTimeLeft.ShouldBe(0f);
        _last!.NextThink.ShouldBeNull();
    }

    /// <summary>`SetOwningTeam` (:306) asks of the capping team as the same packet left it: the owner's own has nothing left to take, another's has all.</summary>
    [TestCase(3, 0f)]
    [TestCase(2, 22f)]
    public void Read_ThePointIsTakenAndTheSamePacketNamesACapper_AsksOfTheNewOne(int capping, float left)
    {
        After(1f, Taken(1));

        After(1f, new Point { Owner = 3, Capping = capping, InZone = capping }).CapTimeLeft.ShouldBe(left);
    }

    [Test]
    public void Read_AnotherTeamBeginsToCapture_WarnsOnce()
    {
        _last!.Warnings.ShouldBeEmpty();
        After(1f, Taken(1));
        _last.Warnings.ShouldBe([Neutral]);
        After(1f, Taken(2));
        _last.Warnings.ShouldBe([Neutral]);
    }

    /// <summary>One who watches SourceTV is on neither team, so he hears of both; without a local player nobody is told.</summary>
    [TestCase(1, 1)]
    [TestCase(null, 0)]
    public void Read_ACaptureBegins_WarnsWhoeverIsNotOnThatTeam(int? team, int count)
    {
        _team = team;
        After(1f, Taken(1));
        _last!.Warnings.Count.ShouldBe(count);
    }

    /// <summary>Our own point has the other sound; our own team's capture, a point that never warns, and the last point's own way have none at the start.</summary>
    [TestCase(2, 3, 0, "Announcer.ControlPointContested")]
    [TestCase(0, 2, 0, null)]
    [TestCase(2, 3, 2, null)]
    [TestCase(2, 3, 1, null)]
    public void Read_ACaptureBegins_WarnsByOwnerAndLevel(int owner, int capping, int level, string? sound)
    {
        After(1f, new Point { Owner = owner, Level = level });
        After(1f, new Point { Owner = owner, Level = level, Capping = capping, InZone = capping, Blue = capping == 3 ? 1 : 0, Red = capping == 2 ? 1 : 0 });

        _last!.Warnings.ShouldBe(sound is null ? [] : [sound]);
    }

    /// <summary>The last point's sound is the map's own, as the first think finds it being taken, and at most every five seconds.</summary>
    [Test]
    public void Read_TheLastPointIsBeingTaken_WarnsAsItCountsDown()
    {
        Point final = Taken(1) with { Owner = 2, Level = 1 };
        Point idle = new() { Owner = 2, Level = 1 };

        After(1f, idle);
        After(1f, final);
        _last!.Warnings.ShouldBeEmpty();
        After(0.2f, final);
        _last.Warnings.ShouldBe(["Map.Warn"]);

        After(1f, idle);
        After(1f, final);
        After(0.2f, final);
        _last.Warnings.Count.ShouldBe(1, "too soon after the last");
        _warnSound = string.Empty;
        After(5f, final);
        _last.Warnings.Count.ShouldBe(1, "a map that names no sound is silent");
        _last.Points[0].WarnedOnFinalCap.ShouldBeTrue();
        _warnSound = "Map.Warn";
        After(1f, idle);
        After(1f, final);
        After(5f, final);
        _last.Warnings.Count.ShouldBe(2);
    }

    private static Point Taken(int players) => new() { Capping = 3, InZone = 3, Blue = players };

    private SceneControlPoint After(float seconds, Point point, SceneGameRules rules = default)
    {
        _now += seconds;

        EntityState resource = new EntityWorld().Add(
            "CTFObjectiveResource", 1, 1,
            Int(Table + "m_iNumControlPoints", 1),
            Int("m_iOwner.000", point.Owner),
            Int("m_iCappingTeam.000", point.Capping),
            Int("m_iTeamInZone.000", point.InZone),
            Int("m_iNumTeamMembers.016", point.Red),
            Int("m_iNumTeamMembers.024", point.Blue),
            Int("m_bBlocked.000", point.Blocked ? 1 : 0),
            Int("m_bCPLocked.000", point.Locked ? 1 : 0),
            Int("m_bCPCapRateScalesWithPlayers.000", point.Scales ? 1 : 0),
            Int("m_iWarnOnCap.000", point.Level),
            Float("m_flLazyCapPerc.000", point.Lazy),
            Float("m_flTeamCapTime.016", 22f),
            Float("m_flTeamCapTime.024", 22f),
            (Table + "m_iszWarnSound", PropertyValue.FromArray(new List<PropertyValue> { PropertyValue.FromString(_warnSound) })));

        _last = SceneObjectives.Read(resource, _last, new NameTable(), _now, _team, rules, roundState: 4);

        return _last!.Points[0];
    }

    private sealed record Point
    {
        public int Owner { get; init; }

        public int Capping { get; init; }

        public int InZone { get; init; }

        public int Red { get; init; }

        public int Blue { get; init; }

        public bool Blocked { get; init; }

        public bool Locked { get; init; }

        public bool Scales { get; init; } = true;

        public int Level { get; init; }

        public float Lazy { get; init; }
    }
}
