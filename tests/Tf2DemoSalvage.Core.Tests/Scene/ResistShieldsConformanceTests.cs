using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `AddResistShield` and `RemoveResistShield` (`tf_player_shared.cpp:4806-4895`), and the temp entity they keep on a player
/// (`c_te_legacytempents.cpp:260-314`, B987); the engine is quoted in <see cref="ResistShields"/>.
/// </summary>
public sealed class ResistShieldsConformanceTests
{
    private const int Watcher = 1;
    private const int Player = 3;
    private const int Red = SceneTeams.Red;
    private const int Blu = SceneTeams.Blu;
    private const int Heavy = 6;
    private const int Spy = 8;
    private const int Rune = 93;
    private const float Interval = 1f / 66f;

    [TestCase(58, Red, 0)]
    [TestCase(59, Blu, 1)]
    [TestCase(60, Red, 0)]
    [TestCase(67, Red, 0)]
    [TestCase(Rune, Red, 0)]
    public void DataChanged_AnUberResist_IsABubbleOnHimInHisTeamsSkin(int condition, int team, int skin)
    {
        (ClientEntityList list, ClientEntity player) = Client(team);

        Change(list, player, 100, [], [condition]);
        (player.Origin[0], player.Origin[1], player.Origin[2]) = (4f, 5f, 6f);

        SceneProp shield = Shown(list, 120).ShouldHaveSingleItem();
        (shield.ModelPath, shield.Pose.X, shield.Pose.Y, shield.Pose.Z, shield.Pose.Yaw, shield.Pose.Skin, shield.Pose.Scale, shield.Pose.RenderAlpha)
            .ShouldBe((ResistShields.Model, 4f, 5f, 6f, 90f, skin, 1.5f, (byte)255));
    }

    /// <summary>It fades over a second where he is, and is gone.</summary>
    [Test]
    public void DataChanged_TheUberEnds_FadesTheBubbleOverASecond()
    {
        (ClientEntityList list, ClientEntity player) = Client(Red);

        Change(list, player, 100, [], [58]);
        Change(list, player, 200, [58], []);

        SceneProp half = Shown(list, 233).ShouldHaveSingleItem();
        (half.Pose.RenderAlpha, half.Pose.RenderMode).ShouldBe(((byte)127, 2));
        Shown(list, 266).ShouldBeEmpty();
    }

    /// <summary>One of two resists ending leaves it; the lasting, small resist never had one.</summary>
    [Test]
    public void DataChanged_OneOfTwoEnds_KeepsTheBubble()
    {
        (ClientEntityList list, ClientEntity player) = Client(Red);

        Change(list, player, 100, [], [58, 59]);
        Change(list, player, 200, [58, 59], [59, 61]);
        Shown(list, 300).Count.ShouldBe(1);
        Change(list, player, 300, [59, 61], [61]);
        Shown(list, 400).ShouldBeEmpty();
    }

    /// <summary>None on the recorder, on one cloaked, nor on a spy for fire alone.</summary>
    [TestCase("local", 58, 0)]
    [TestCase("cloaked", 58, 0)]
    [TestCase("spy", 69, 0)]
    [TestCase("spy", 68, 1)]
    public void DataChanged_OnOneItIsNotFor_MakesNoBubble(string who, int condition, int shields)
    {
        (ClientEntityList list, ClientEntity player) = Client(Red);
        List<int> conditions = [condition];

        switch (who)
        {
            case "local":
                list.LocalPlayer = Player;
                break;
            case "cloaked":
                conditions.Add(PlayerConditions.Stealthed);
                break;
            default:
                player.PlayerClass = Spy;
                break;
        }

        Change(list, player, 100, [], conditions);

        Shown(list, 100).Count.ShouldBe(shields);
    }

    /// <summary>`:6968`, `:7084`: a cloak takes a resist rune's bubble off, and gives it back.</summary>
    [Test]
    public void DataChanged_ARuneCarrierCloaks_LosesTheBubbleUntilHeUncloaks()
    {
        (ClientEntityList list, ClientEntity player) = Client(Red);

        Change(list, player, 100, [], [Rune]);
        Change(list, player, 200, [Rune], [Rune, PlayerConditions.Stealthed]);
        Shown(list, 290).ShouldBeEmpty();
        Change(list, player, 300, [Rune, PlayerConditions.Stealthed], [Rune]);
        Shown(list, 300).Count.ShouldBe(1);
    }

    /// <summary>In Mann vs. Machine a robot's is colored by the resist, and changes with what is left.</summary>
    [Test]
    public void DataChanged_ARobotsResists_ColorItsBubble()
    {
        (ClientEntityList list, ClientEntity player) = Client(Blu);
        list.GameRules = new GameRulesState(0, 0, false, MannVsMachine: true);

        Change(list, player, 100, [], [60]);
        Shown(list, 100).Single().Pose.Skin.ShouldBe(4);
        Change(list, player, 110, [60], [60, 58]);
        Change(list, player, 120, [60, 58], [58]);
        Shown(list, 120).Single().Pose.Skin.ShouldBe(2);
    }

    /// <summary>
    /// `:5786-5791`, `:5834-5868`: a plagued recorder sees a bubble round the enemy who carries it, whichever of the two comes first, and it
    /// stays past the plague for a resist of his own.
    /// </summary>
    [TestCase(true, false, 0)]
    [TestCase(false, false, 0)]
    [TestCase(true, true, 1)]
    public void DataChanged_ThePlaguesCarrier_HasABubbleToAPlaguedRecorder(bool carrierFirst, bool resists, int left)
    {
        (ClientEntityList list, ClientEntity carrier) = Client(Red);
        ClientEntity recorder = list.Get(Watcher)!;
        int[] carried = resists ? [110, 58] : [110];

        // Both are received before either's data change runs.
        carrier.Conditions = Conditions(carried);
        recorder.Conditions = Conditions([112]);

        foreach (ClientEntity player in (ClientEntity[])(carrierFirst ? [carrier, recorder] : [recorder, carrier]))
        {
            Change(list, player, 100, [], ReferenceEquals(player, carrier) ? carried : [112]);
        }

        Shown(list, 100).Count.ShouldBe(1);

        recorder.Conditions = Conditions([]);
        Change(list, recorder, 200, [112], []);
        Shown(list, 300).Count.ShouldBe(left);
    }

    /// <summary>His entity gone, what fades stays where he was.</summary>
    [Test]
    public void Remove_AShieldedPlayer_LeavesTheBubbleToFadeWhereHeWas()
    {
        (ClientEntityList list, ClientEntity player) = Client(Red);

        player.Origin[0] = 9f;
        Change(list, player, 100, [], [58]);
        list.FrameTick = 200;
        list.Remove(Player);

        Shown(list, 210).ShouldHaveSingleItem().Pose.X.ShouldBe(9f);
    }

    /// <summary>`RemapValClamped( since, 0, 0.4, 7, -4 )` from his last `damage_resisted`; his alone, and at rest before any (B991).</summary>
    [TestCase(Player, 100, 7f)]
    [TestCase(Player, 120, 1.5f)]
    [TestCase(Player, 200, -4f)]
    [TestCase(Watcher, 100, -4f)]
    public void BodiesHear_DamageResisted_PulsesHisBubble(int resisted, int tick, float falloff)
    {
        const float Fiftieth = 0.01f;
        (ClientEntityList list, ClientEntity player) = Client(Red);

        Change(list, player, 100, [], [58]);
        list.BodiesHear(new SceneGameEvent(
            100, "damage_resisted", new Dictionary<string, object?> { ["entindex"] = resisted }, new Dictionary<int, PlayerInfo>()) { Read = 1 });

        List<SceneProp> props = [];
        list.Shields.Fill(list, tick, Fiftieth, ClientClock.None, props);
        props.ShouldHaveSingleItem().ShieldFalloff!.Value.ShouldBe(falloff, 0.0001f);
    }

    private static (ClientEntityList List, ClientEntity Player) Client(int team)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Watcher };
        ClientEntity watcher = list.Create(Watcher);
        ClientEntity player = list.Create(Player);

        watcher.IsPlayer = player.IsPlayer = true;
        watcher.Team = Blu;
        player.Team = team;
        player.PlayerClass = Heavy;
        player.ModelScale = 1.5f;
        player.Angles[1] = 90f;

        return (list, player);
    }

    private static void Change(ClientEntityList list, ClientEntity player, int tick, IEnumerable<int> was, IEnumerable<int> now)
    {
        list.FrameTick = tick;
        list.Shields.DataChanged(list, player, Conditions(was), Conditions(now));
    }

    private static List<SceneProp> Shown(ClientEntityList list, int tick)
    {
        List<SceneProp> props = [];

        list.Shields.Fill(list, tick, Interval, ClientClock.None, props);

        return props;
    }

    private static PlayerConditions Conditions(IEnumerable<int> conditions)
    {
        uint[] words = new uint[5];

        foreach (int condition in conditions)
        {
            words[condition / 32] |= 1u << (condition % 32);
        }

        return new PlayerConditions((int)words[0], (int)words[1], (int)words[2], (int)words[3], (int)words[4]);
    }
}
