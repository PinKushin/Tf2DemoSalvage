using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The pictures of a scoreboard's rows (B1319): `UpdatePlayerList` (`tf_clientscoreboard.cpp:1335-1519`), named by `m_pImageList` as
/// `ApplySchemeSettings` fills it (:325-356).
/// </summary>
/// <remarks>The recorder is 1, a RED soldier; 2 is with him, 3 against him.</remarks>
public sealed class TfHudScoreboardPicturesConformanceTests
{
    private const int Red = SceneTeams.Red, Blue = SceneTeams.Blu;

    /// <summary>A mate's class, bright or dark; an enemy's is not told, unless the watcher is a spectator, as SourceTV's client is.</summary>
    [TestCase(Red, true, false, false, "leaderboard_class_medic")]
    [TestCase(Red, false, false, false, "leaderboard_class_medic_d")]
    [TestCase(Red, true, false, true, "class_icons/class_icon_orange_medic")]
    [TestCase(Blue, true, false, false, null)]
    [TestCase(Blue, true, true, false, "leaderboard_class_medic")]
    public void Update_AClass_IsShownToHisOwnAndToSpectators(int team, bool alive, bool sourceTv, bool alternate, string? picture)
    {
        HudState state = State(Player(2, team) with { Alive = alive, PlayerClass = 5 }) with
        {
            IsHltv = sourceTv, ConVars = new HudConVars(null, name => name == "tf_scoreboard_alt_class_icons" && alternate ? "1" : null),
        };

        Picture(state, "class").ShouldBe(picture);
    }

    /// <summary>A dead recorder's is the class he comes back as (:1474-1483), unless that is left to chance (12).</summary>
    [TestCase(false, 7, "leaderboard_class_pyro_d")]
    [TestCase(false, 12, "leaderboard_class_soldier_d")]
    [TestCase(true, 7, "leaderboard_class_soldier")]
    public void Update_TheDeadRecorder_HasTheClassHeWillBe(bool alive, int desired, string picture) =>
        Picture(State(Player(1, Red) with { Alive = alive, PlayerClass = 3 }) with { DesiredPlayerClass = desired }, "class").ShouldBe(picture);

    /// <summary>Under 125, 200, 275 and more (:1433-1448); none for a ping of 0.</summary>
    [TestCase(124, true, "scoreboard_ping_low")]
    [TestCase(125, true, "scoreboard_ping_med")]
    [TestCase(274, true, "scoreboard_ping_high")]
    [TestCase(275, false, "scoreboard_ping_very_high_d")]
    [TestCase(0, true, null)]
    public void Update_APing_IsOneOfFourPictures(int ping, bool alive, string? picture) =>
        Picture(State(Player(3, Blue) with { Ping = ping, Alive = alive }), "ping").ShouldBe(picture);

    /// <summary>A bot's own (:1398-1409), and `tf_scoreboard_ping_as_text`'s words.</summary>
    [Test]
    public void Update_ABot_HasNoPing()
    {
        HudState state = State(Player(3, Blue) with { Ping = 5 }) with
        {
            Roster = new Dictionary<int, PlayerInfo> { [2] = new PlayerInfo("Numnutz", UserId: 4, SteamId: "BOT", EntityIndex: 3, IsBot: true, IsSourceTv: false) },
        };

        Picture(state, "ping").ShouldBe("scoreboard_ping_bot_blue");

        HudState words = state with { ConVars = new HudConVars(null, static name => name == "tf_scoreboard_ping_as_text" ? "1" : null) };
        Cell(words, "ping").ShouldBe("#TF_Scoreboard_Bot");
        Cell(words with { Roster = null }, "ping").ShouldBe("5");
    }

    /// <summary>How many he dominates, up to 16 (:1349-1371), and his streak with its count (:1384-1394).</summary>
    [TestCase(0, true, null, null)]
    [TestCase(1, true, "leaderboard_dom1", "scoreboard_streak")]
    [TestCase(30, false, "leaderboard_dom16_d", "scoreboard_streak_d")]
    public void Update_DominationsAndAStreak_HaveTheirPictures(int count, bool alive, string? dominating, string? streak)
    {
        HudState state = State(Player(3, Blue) with { ActiveDominations = count, KillStreak = count, Alive = alive });

        (Picture(state, "dominating"), Picture(state, "killstreak_image")).ShouldBe((dominating, streak));
        Cell(state, "killstreak").ShouldBe(count == 0 ? string.Empty : count.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>An enemy who dominates the recorder, before one he dominates (:1507-1519).</summary>
    [TestCase(true, true, true, "leaderboard_nemesis")]
    [TestCase(false, true, true, "leaderboard_dominated")]
    [TestCase(false, true, false, "leaderboard_dominated_d")]
    [TestCase(false, false, true, null)]
    public void Update_AnEnemy_HasWhatHeIsToTheRecorder(bool nemesis, bool dominated, bool alive, string? picture)
    {
        System.UInt128 him = System.UInt128.One << 3;
        ScenePlayer recorder = new(1, 0f, 0f, 0f, Team: Red, Health: 100, PlayerClass: 3) { DominatingMe = nemesis ? him : 0, Dominated = dominated ? him : 0 };

        Picture(State(Player(3, Blue) with { Alive = alive }) with { Players = [recorder] }, "nemesis").ShouldBe(picture);
        Picture(State(Player(3, Red) with { Alive = alive }) with { Players = [recorder] }, "nemesis").ShouldBeNull("he is no enemy");
    }

    /// <summary>A feigning spy's class and color are a dead man's, his ping still a living one's (:1398-1465, :1541).</summary>
    [Test]
    public void Update_AFeigningSpy_IsDeadByHisClassAndColor()
    {
        PlayerConditions feigning = new(1 << 13, 0, 0, 0, 0);
        HudState state = State(Player(2, Red) with { PlayerClass = 8, Ping = 20 }) with
        {
            Players = [new ScenePlayer(2, 0f, 0f, 0f, Team: Red, Health: 100, PlayerClass: 8) { Conditions = feigning }],
        };

        (Picture(state, "class"), Picture(state, "ping")).ShouldBe(("leaderboard_class_spy_d", "scoreboard_ping_low"));
        Row(state).List.GetItemFgColor(0).ShouldBe(((byte)135, (byte)83, (byte)83, (byte)255));
        Picture(state with { Players = null }, "class").ShouldBe("leaderboard_class_spy", "the control");
    }

    /// <summary>No class of one not connected (:1471), nor for a watcher of no team (:1468); a coach sees his student's (:1276-1280).</summary>
    [Test]
    public void Update_WhoMaySeeAClass_IsWhomTf2Lets()
    {
        SceneScoreboardPlayer mate = Player(2, Red) with { PlayerClass = 1 };

        Picture(State(mate with { Connected = false }), "class").ShouldBeNull();
        Picture(State(mate) with { Team = SceneTeams.Unassigned }, "class").ShouldBeNull();
        Picture(State(mate) with { Team = Blue, Coaching = true, Student = 2, Players = [new ScenePlayer(2, 0f, 0f, 0f, Team: Red, Health: 100, PlayerClass: 1)] }, "class")
            .ShouldBe("leaderboard_class_scout");
    }

    /// <summary>A streak is told only of one with a weapon in hand (:1382).</summary>
    [TestCase(null, null)]
    [TestCase(30, "scoreboard_streak")]
    public void Update_AStreak_NeedsAWeapon(int? weapon, string? picture)
    {
        HudState state = State(Player(3, Blue) with { KillStreak = 5 }) with
        {
            Players = [new ScenePlayer(3, 0f, 0f, 0f, Team: Blue, Health: 100, PlayerClass: 1, ActiveWeapon: weapon)],
        };

        Picture(state, "killstreak_image").ShouldBe(picture);
    }

    /// <summary>`cc_scoreboard_convar_changed` (:71-79): the columns are made anew while the board stands, and back.</summary>
    [Test]
    public void Update_PingAsTextTurnedOnAndOff_FollowsAtOnce()
    {
        TfClientScoreBoardDialog board = TfHudScoreboardTests.Localized();
        HudState state = State(Player(3, Blue) with { Ping = 199 });
        HudState words = state with { ConVars = new HudConVars(null, static name => name == "tf_scoreboard_ping_as_text" ? "1" : null) };

        board.ApplySchemeSettings(HudViewport.Of(board)!.Context!);

        string[] cells = [.. new[] { state, words, state }.Select(each =>
        {
            board.UpdatePlayerList(each);

            // Each frame's rows have numbers of their own.
            return Enumerable.Range(0, 3).Select(board.PlayerListBlue.GetItemData).Single(static row => row is not null)!["ping"];
        })];

        cells[1].ShouldBe("199");
        cells[0].ShouldBe(cells[2]);
        board.PlayerListBlue.ImageList[int.Parse(cells[0], System.Globalization.CultureInfo.InvariantCulture)].Material.ShouldEndWith("ping_med");
    }

    private static SceneScoreboardPlayer Player(int index, int team) => new(index) { Connected = true, Valid = true, Team = team, Alive = true };

    private static HudState State(SceneScoreboardPlayer player) => new(true, true, 0, 100, true, Team: Red, LocalIndex: 1, ScoreboardPlayers: [player]);

    private static string Cell(HudState state, string column) => Row(state).Row[column];

    private static string? Picture(HudState state, string column)
    {
        (VguiSectionedListPanel list, IReadOnlyDictionary<string, string> row) = Row(state);
        int at = int.Parse(row[column], System.Globalization.CultureInfo.InvariantCulture);

        return at == 0 ? null : list.ImageList[at].Material.Replace("vgui/", string.Empty, System.StringComparison.Ordinal).Replace("../hud/", string.Empty, System.StringComparison.Ordinal);
    }

    private static (VguiSectionedListPanel List, IReadOnlyDictionary<string, string> Row) Row(HudState state)
    {
        TfClientScoreBoardDialog board = TfHudScoreboardTests.Localized();

        board.ApplySchemeSettings(HudViewport.Of(board)!.Context!);
        board.UpdatePlayerList(state);
        VguiSectionedListPanel list = new[] { board.PlayerListRed, board.PlayerListBlue }.Single(static each => each.ItemCount == 1);

        return (list, list.GetItemData(0)!);
    }
}
