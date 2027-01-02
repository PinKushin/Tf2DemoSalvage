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

    /// <summary>Where his flags are not sent, one who falls faster than stairs is off the ground, and one who runs is not.</summary>
    [TestCase(-8f, HighlightKinds.Airshot)]
    [TestCase(-3f, HighlightKinds.None)]
    public void Found_AVictimWithoutFlags_FliesByHowFastHeFalls(float perTick, HighlightKinds kinds)
    {
        HighlightFinder finder = Opened();
        EntityStateTable table = Table();

        for (int tick = 1; tick <= 100; tick++)
        {
            finder.Moved(Player(table, Bob, Soldier, flags: null, z: 2000f + (perTick * tick)), tick);
        }

        finder.Note(Death(BobUser, AnnUser, Bob, Rocket), null, table, 101);

        finder.Found().ShouldHaveSingleItem().Kinds.ShouldBe(kinds);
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
            finder.Moved(Player(table, Ann, Soldier, OnGround, 0f), tick);
            finder.Moved(Player(table, Bob, next.VictimClass, flies ? 0 : OnGround, 0f), tick);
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

    private static EntityState Player(EntityStateTable table, int entity, int playerClass, int? flags, float z)
    {
        List<DecodedProperty> sent =
        [
            Of(0, SendPropType.Int, "DT_TFPlayerClassShared", "m_iClass", PropertyValue.FromInt(playerClass)),
            Of(1, SendPropType.Vector, "DT_BaseEntity", "m_vecOrigin", PropertyValue.FromVector(0f, 0f, z)),
        ];

        if (flags is { } stands)
        {
            sent.Add(Of(2, SendPropType.Int, "DT_BasePlayer", "m_fFlags", PropertyValue.FromInt(stands)));
        }

        bool there = table.TryGet(entity, out EntityState? _);
        table.Apply(new DecodedEntity(entity, PlayerClass, 3, there ? EntityUpdateType.Delta : EntityUpdateType.Enter, sent));
        return table.TryGet(entity, out EntityState? state) ? state : throw new InvalidOperationException("no such player");
    }

    private static DecodedProperty Of(int index, SendPropType type, string table, string name, PropertyValue value) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
