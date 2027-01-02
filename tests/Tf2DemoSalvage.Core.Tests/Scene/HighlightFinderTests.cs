using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What of a demo's kills is worth a look (<see cref="HighlightFinder"/>, D300 step 2), at the default 66.67 ticks a second.</summary>
public sealed class HighlightFinderTests
{
    private const int Ann = 1, Bob = 2, AnnUser = 101, BobUser = 102, PlayerClass = 7, OnGround = 1, Blast = 1 << 6, Bullet = 1 << 1, Medic = 5, Soldier = 3;

    private readonly record struct Kill(int Flags, int DamageBits, string Weapon, int Custom, int VictimClass, int InAir);

    private static readonly Kill Rocket = new(0, Blast, "tf_projectile_rocket", 0, Soldier, 60);

    /// <summary>Off the ground for a while and by what flies is an airshot; on it, just hopped, by a bullet or by a sentry is not. A Medic is one whatever killed him.</summary>
    [TestCase(60, Blast, "tf_projectile_rocket", 0, Soldier, HighlightKinds.Airshot)]
    [TestCase(60, Bullet, "tf_projectile_arrow", 1, Soldier, HighlightKinds.Airshot | HighlightKinds.Headshot)]
    [TestCase(60, Blast, "tf_projectile_rocket", 0, Medic, HighlightKinds.Airshot | HighlightKinds.Medic)]
    [TestCase(0, Blast, "tf_projectile_rocket", 0, Soldier, HighlightKinds.None)]
    [TestCase(8, Blast, "tf_projectile_rocket", 0, Soldier, HighlightKinds.None)]
    [TestCase(60, Bullet, "scattergun", 0, Soldier, HighlightKinds.None)]
    [TestCase(60, Blast, "obj_sentrygun3", 0, Soldier, HighlightKinds.None)]
    [TestCase(60, Blast, "wrangler_kill", 0, Soldier, HighlightKinds.None)]
    [TestCase(60, 0, "tf_projectile_rocket", 0, Soldier, HighlightKinds.Airshot)]
    [TestCase(60, 0, "detonator", 0, Soldier, HighlightKinds.Airshot)]
    [TestCase(0, Bullet, "knife", 2, Medic, HighlightKinds.Backstab | HighlightKinds.Medic)]
    public void Found_AKill_IsOfItsKinds(int inAir, int damage, string weapon, int custom, int victimClass, HighlightKinds kinds)
    {
        Highlight found = Play([(1000, new Kill(0, damage, weapon, custom, victimClass, inAir))]).ShouldHaveSingleItem();

        found.Kinds.ShouldBe(kinds);
        (found.Tick, found.Player, found.Name, found.Victim, found.Weapon).ShouldBe((1000, Ann, "Ann", "Bob", weapon));
    }

    /// <summary>A Spy who feigns is no kill, and who dies by his own hand is his own moment.</summary>
    [Test]
    public void Found_AFeignedDeathAndASuicide_AreNoKill()
    {
        Play([(1000, Rocket with { Flags = 0x20 })]).ShouldBeEmpty();

        HighlightFinder finder = Opened();
        finder.Note(Death(BobUser, BobUser, Bob, Rocket), null, null, 50);
        Highlight alone = finder.Found().ShouldHaveSingleItem();
        (alone.Kinds, alone.Player, alone.Victim, alone.Kills).ShouldBe((HighlightKinds.None, Bob, "Bob", 0));
    }

    /// <summary>Kills no more than ten seconds apart are one streak of three or more, from its first to its last; four in one life are a life, from its spawn.</summary>
    [Test]
    public void Found_KillsCloseTogether_AreAStreakAndALife()
    {
        Kill shot = new(0, Bullet, "scattergun", 0, Soldier, 0);

        IReadOnlyList<Highlight> found = Play([(1000, shot), (1600, shot), (2200, shot), (4000, shot)]);

        Highlight streak = found.Where(static one => one.Kinds == HighlightKinds.Streak).ShouldHaveSingleItem();
        (streak.Tick, streak.End, streak.Kills, streak.Name).ShouldBe((1000, 2200, 3, "Ann"));
        Highlight life = found.Where(static one => one.Kinds == HighlightKinds.Life).ShouldHaveSingleItem();
        (life.Tick, life.Kills, life.Player).ShouldBe((1, 4, Ann));
        found.Select(static one => one.Tick).ShouldBeInOrder();
    }

    /// <summary>Two are no streak, nor are three too far apart.</summary>
    [Test]
    public void Found_FewKillsOrFarApart_AreNoStreak()
    {
        Kill shot = new(0, Bullet, "scattergun", 0, Soldier, 0);

        Play([(1000, shot), (1100, shot)]).ShouldAllBe(static one => one.Kinds == HighlightKinds.None);
        Play([(1000, shot), (1800, shot), (2600, shot)]).ShouldAllBe(static one => one.Kinds == HighlightKinds.None);
    }

    /// <summary>Who swims has no ground either and is not in the air; nor is one of whom nothing is told since he leaped out of sight.</summary>
    [TestCase(0, false, HighlightKinds.Airshot)]
    [TestCase(1 << 10, false, HighlightKinds.None)]
    [TestCase(0, true, HighlightKinds.None)]
    public void Found_AVictimWhoSwimsOrIsOutOfSight_IsNotInTheAir(int flags, bool hidden, HighlightKinds kinds)
    {
        HighlightFinder finder = Opened();
        EntityStateTable table = Table();

        for (int tick = 1; tick <= 100; tick++)
        {
            finder.Came(Bob, inSight: !hidden || tick < 50);
            finder.Moved(Player(table, Bob, Soldier, flags), tick);
        }

        finder.Note(Death(BobUser, AnnUser, Bob, Rocket), null, table, 101);

        finder.Found().ShouldHaveSingleItem().Kinds.ShouldBe(kinds);
    }

    /// <summary>A spawn begins another life, a shot that outlives who shot it is in none, and the last one ends with the demo.</summary>
    [Test]
    public void Found_KillsOfTwoLives_AreNotOne()
    {
        HighlightFinder finder = Opened();
        EntityStateTable table = Table();
        Kill shot = new(0, Bullet, "scattergun", 0, Soldier, 0);
        int[] kills = [100, 200, 300, 450, 600, 700, 800, 900];

        for (int tick = 1; tick <= 1000; tick++)
        {
            finder.Moved(Player(table, Ann, Soldier, OnGround, dead: tick is >= 400 and < 500), tick);

            if (tick == 400)
            {
                finder.Note(Death(AnnUser, BobUser, Ann, shot), null, table, tick);
            }

            if (tick == 500)
            {
                finder.Note(new GameEventMessage(2, "player_spawn", new Dictionary<string, object?> { ["userid"] = (short)AnnUser }), null, table, tick);
            }

            if (kills.Contains(tick))
            {
                finder.Note(Death(BobUser, AnnUser, Bob, shot), null, table, tick);
            }
        }

        Highlight life = finder.Found().Where(static one => one.Kinds == HighlightKinds.Life).ShouldHaveSingleItem();
        (life.Tick, life.End, life.Kills).ShouldBe((500, 1000, 4));
    }

    /// <summary>One nobody has seen, before the first snapshot or far from who recorded, has his streak; what he had shot as he died is in none, and a later life of his is.</summary>
    [Test]
    public void Found_KillsOfOneNobodySaw_AreAStreak()
    {
        HighlightFinder finder = Opened();
        Kill shot = new(0, Bullet, "scattergun", 0, Soldier, 0);

        foreach (int tick in (int[])[100, 200])
        {
            finder.Note(Death(BobUser, AnnUser, Bob, shot), null, null, tick);
        }

        finder.Note(Death(AnnUser, BobUser, Ann, shot), null, null, 250);

        foreach (int tick in (int[])[300, 1000, 1100, 1200])
        {
            finder.Note(Death(BobUser, AnnUser, Bob, shot), null, null, tick);
        }

        Highlight streak = finder.Found().Where(static one => one.Kinds == HighlightKinds.Streak).ShouldHaveSingleItem();
        (streak.Tick, streak.End, streak.Kills, streak.Name).ShouldBe((1000, 1200, 3, "Ann"));
    }

    /// <summary>One who takes another's slot has his own kills, and a field that is no whole number is none.</summary>
    [Test]
    public void Found_AnotherInHisSlotAndAStrangeField_AreNotCounted()
    {
        HighlightFinder finder = Opened();
        EntityStateTable table = Table();
        Kill shot = new(0, Bullet, "scattergun", 0, Soldier, 0);
        finder.Moved(Player(table, Ann, Soldier, OnGround), 1);

        for (int kill = 0; kill < 2; kill++)
        {
            finder.Note(Death(BobUser, AnnUser, Bob, shot), null, table, 100 + kill);
        }

        finder.Note(SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", Record("Cid", 103)), ("1", Record("Bob", BobUser))], maxEntries: 64), null, table, 110);

        for (int kill = 0; kill < 2; kill++)
        {
            GameEventMessage death = Death(BobUser, 103, Bob, shot);
            finder.Note(death with { Values = new Dictionary<string, object?>(death.Values) { ["damagebits"] = float.NaN } }, null, table, 120 + kill);
        }

        finder.Found().Select(static one => (one.Name, one.Kinds)).ShouldBe([("Ann", HighlightKinds.None), ("Ann", HighlightKinds.None), ("Cid", HighlightKinds.None), ("Cid", HighlightKinds.None)]);
    }

    /// <summary>The walk that opens a demo hands the finder its names, its entities and its deaths.</summary>
    [Test]
    public void Collect_ADemoWithADeath_HasIt()
    {
        GameEventListMessage events = new([new GameEventDefinition(1, "player_death", [new GameEventField("userid", GameEventValueType.Short)])]);

        byte[] demo = SyntheticPlayer.DemoOfOnePlayerWithMessagesAt(
            (10, []),
            (1000, [events, new GameEventMessage(1, "player_death", new Dictionary<string, object?> { ["userid"] = (short)AnnUser })]),
            (1200, []));

        // The names before the server's own message, as the writer lays a table out without one.
        CarriedItems collected = ItemLookAhead.Collect(
            [
                SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", Record("Ann", AnnUser))])),
                .. DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes)),
            ],
            SyntheticDemo.DefaultProtocol);

        Highlight died = collected.Highlights.ShouldHaveSingleItem();
        (died.Tick, died.Player, died.Victim).ShouldBe((1000, Ann, "Ann"));
    }

    private static IReadOnlyList<Highlight> Play((int Tick, Kill Kill)[] kills)
    {
        HighlightFinder finder = Opened();
        EntityStateTable table = Table();

        for (int tick = 1; tick <= kills[^1].Tick; tick++)
        {
            foreach ((int at, Kill kill) in kills.Where(one => one.Tick == tick))
            {
                finder.Note(Death(BobUser, AnnUser, Bob, kill), null, table, at);
            }

            Kill next = kills.FirstOrDefault(one => one.Tick > tick, kills[^1]).Kill;
            bool flies = kills.Any(one => one.Tick > tick && one.Tick - tick <= one.Kill.InAir);
            finder.Moved(Player(table, Ann, Soldier, OnGround), tick);
            finder.Moved(Player(table, Bob, next.VictimClass, flies ? 0 : OnGround), tick);
        }

        return finder.Found();
    }

    private static HighlightFinder Opened()
    {
        HighlightFinder finder = new();
        finder.Note(
            SyntheticDemo.StringTable(RosterBuilder.TableName, [("0", Record("Ann", AnnUser)), ("1", Record("Bob", BobUser))], maxEntries: 64), null, null, 0);
        return finder;
    }

    private static byte[] Record(string name, int user)
    {
        byte[] record = new byte[PlayerInfo.RecordBytes];
        Encoding.ASCII.GetBytes(name).CopyTo(record, 0);
        BitConverter.GetBytes(user).CopyTo(record, 32);
        return record;
    }

    private static GameEventMessage Death(int user, int attacker, int entity, Kill kill) => new(
        1,
        "player_death",
        new Dictionary<string, object?>
        {
            ["userid"] = (short)user, ["attacker"] = (short)attacker, ["victim_entindex"] = entity, ["weapon"] = kill.Weapon,
            ["damagebits"] = kill.DamageBits, ["customkill"] = (short)kill.Custom, ["death_flags"] = (short)kill.Flags,
        });

    private static EntityStateTable Table()
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(PlayerClass, "CTFPlayer");
        return table;
    }

    private static EntityState Player(EntityStateTable table, int entity, int playerClass, int flags, bool dead = false)
    {
        List<DecodedProperty> sent =
        [
            Of(0, "DT_TFPlayerClassShared", "m_iClass", playerClass), Of(1, "DT_BasePlayer", "m_lifeState", dead ? 1 : 0), Of(2, "DT_BasePlayer", "m_fFlags", flags),
        ];

        bool there = table.TryGet(entity, out EntityState? _);
        table.Apply(new DecodedEntity(entity, PlayerClass, 3, there ? EntityUpdateType.Delta : EntityUpdateType.Enter, sent));
        return table.TryGet(entity, out EntityState? state) ? state : throw new InvalidOperationException("no such player");
    }

    private static DecodedProperty Of(int index, string table, string name, int value) =>
        new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));
}
