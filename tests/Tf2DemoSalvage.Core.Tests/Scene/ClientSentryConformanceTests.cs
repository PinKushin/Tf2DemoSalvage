using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What a wrangled sentry's client makes (`c_obj_sentrygun.cpp`, B1310); its bodies are quoted in <see cref="ClientSentry"/>.</summary>
public sealed class ClientSentryConformanceTests
{
    private const int Thing = 5, Dot = 6, Builder = 1, Man = 2;
    private const int Red = 2, Blu = 3;

    private const float Interval = 0.015f;

    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    private static readonly Dictionary<int, int> Everyone = new() { [Dot] = Dot, [Man] = Man };

    private static ClientEntityList List(bool origin = true, Func<Func<ClientEntity, ClientEntity, ClientEntity?, Vector3?>>? ends = null)
    {
        ClientEntityList list = new(static _ => true, _ => new ModelFacts([], StaticProp: false, SequenceLoops: null)
        {
            LookupAttachment = name => (origin, name) switch { (true, "laser_origin") => 3, (true, "siren") => 2, _ => 0 },
            AttachmentCount = 3,
        })
        {
            LaserEnds = _ => ends?.Invoke(),
        };
        list.Create(Builder);
        list.Create(Dot);
        list.Create(Man);
        return list;
    }

    private static ClientEntity Send(ClientEntityList list, int tick, SentrySent sent, int team = Red)
    {
        ClientEntity? held = list.Get(Thing);
        ClientEntity sentry = held ?? list.Create(Thing, animating: true);
        sentry.ClassName = SceneBuilding.SentrygunClass;
        sentry.Sentry ??= new ClientSentry();
        sentry.Builder = Builder;
        sentry.Team = team;
        list.FrameTick = tick;
        ClientEntityList.PreDataUpdate(sentry, created: held is null);
        sentry.Sentry.Sent = sent;
        sentry.ModelPath = "models/sentry1.mdl";
        list.PostDataUpdate(sentry, created: held is null, Clock);
        ClientEntityList.NotifyShouldTransmit(sentry, transmit: true);
        list.ProcessOnDataChangedEvents(tick * Interval);
        return sentry;
    }

    private static readonly SentrySent Free = new(Controlled: false, ShieldLevel: 0, UpgradeLevel: 1, Enemy: null, AutoAim: null);

    private static readonly SentrySent Wrangled = Free with { Controlled = true, ShieldLevel = 1, Enemy = Dot };

    private static string[] Running(ClientEntityList list) =>
        [.. list.Particles.Created.Zip(list.Particles.CreatedStops).Where(static made => made.Second is null).Select(static made => made.First.System!)];

    private static List<SceneProp> Shields(ClientEntityList list, int tick)
    {
        List<SceneProp> props = [];
        list.SentryShields.Fill(list, tick * Interval, props);
        return props;
    }

    /// <summary>The beam in its team's color at its origin, the glow in its team's 30 over the sentry's, and the shield in its team's skin (:265-351).</summary>
    [TestCase(Red, 255f, 0f, 255f, 50f, 50f, 0)]
    [TestCase(Blu, 0f, 255f, 50f, 150f, 255f, 1)]
    public void DataChanged_ASentryWrangled_HasItsBeamAndItsShield(int team, float beamRed, float beamBlue, float red, float green, float blue, int skin)
    {
        ClientEntityList list = List();
        ClientEntity sentry = Send(list, 100, Free, team);
        Running(list).ShouldBeEmpty();
        Shields(list, 100).ShouldBeEmpty();

        Send(list, 110, Wrangled, team);
        (sentry.Origin[0], sentry.Origin[1], sentry.Origin[2]) = (10f, 20f, 30f);

        IReadOnlyList<SceneEffectDispatch> made = list.Particles.Created;
        (made[0].System, made[0].Attachment, made[0].DamageType, made[0].Laser).ShouldBe(("laser_sight_beam", 3, 4, (beamRed, 0f, beamBlue)));
        (made[1].System, made[1].DamageType, made[1].Raised, made[1].ControlPoint1).ShouldBe(("turret_shield", 1, 30f, (red, green, blue)));
        made.Count.ShouldBe(2);
        made.ShouldAllBe(static effect => effect.WhoeverWatches);

        SceneProp shield = Shields(list, 110).ShouldHaveSingleItem();
        (shield.ModelPath, shield.Pose.Skin, shield.Pose.X, shield.Pose.Y, shield.Pose.Z, shield.Pose.RenderAlpha, shield.Pose.RenderMode).ShouldBe(
            (SentryShields.Model, skin, 10f, 20f, 30f, (byte)255, 0));
        (shield.Pose.NoShadow, shield.Pose.NoReceiveShadow).ShouldBe((true, true));
        shield.EntityIndex.ShouldBeInRange(SentryShields.FirstEntityIndex, (1 << 19) - 1);
    }

    /// <summary>Let go of, the beam is gone at once; three seconds later the server takes the shield, which fades in one while its glow stops (:297-305, :356-369).</summary>
    [Test]
    public void DataChanged_TheWranglerPutAway_EndsEachInItsOwnWay()
    {
        ClientEntityList list = List();
        Send(list, 90, Free);
        Send(list, 100, Wrangled);

        Send(list, 110, Wrangled with { Controlled = false });
        (list.Particles.Created[0].Removed, list.Particles.CreatedStops[0]).ShouldBe((true, 110));
        Running(list).ShouldBe(["turret_shield"]);

        Send(list, 300, Free);
        (list.Particles.Created[1].Removed, list.Particles.CreatedStops[1]).ShouldBe((false, 300));
        Shields(list, 300).ShouldHaveSingleItem().Pose.RenderAlpha.ShouldBe((byte)255);
        SceneProp half = Shields(list, 300 + 20).ShouldHaveSingleItem();
        (half.Pose.RenderAlpha, half.Pose.RenderMode).ShouldBe(((byte)(255 * 0.7), 2));
        Shields(list, 300 + 67).ShouldBeEmpty();

        // Released by its own think, with no other sentry to ask (:782-786).
        list.PerformThinkFunctions((300 + 60) * Interval);
        list.SentryShields.Count.ShouldBe(1);
        list.PerformThinkFunctions((300 + 67) * Interval);
        list.SentryShields.Count.ShouldBe(0);
    }

    /// <summary>One made while the last fades is another entity, however soon and however many (`C_SentrygunShield::Create`, :761).</summary>
    [Test]
    public void DataChanged_ManyShieldsInASecond_AreAllDifferentEntities()
    {
        ClientEntityList list = List();

        for (int tick = 100; tick < 160; tick += 2)
        {
            Send(list, tick, Wrangled);
            Send(list, tick, Free);
        }

        List<SceneProp> shown = Shields(list, 160);
        shown.Count.ShouldBe(30);
        shown.Select(static shield => shield.EntityIndex).Distinct().Count().ShouldBe(30);
    }

    /// <summary>Another level makes the beam again, on another model (:126), and only while it is wrangled.</summary>
    [Test]
    public void DataChanged_ASentryUpgraded_HasItsBeamAgain()
    {
        ClientEntityList list = List();
        Send(list, 100, Wrangled);
        Send(list, 110, Wrangled with { UpgradeLevel = 2 });
        Running(list).ShouldBe(["turret_shield", "laser_sight_beam"]);

        Send(list, 120, Free with { UpgradeLevel = 3 });
        Running(list).ShouldBeEmpty();
    }

    /// <summary>`m_nShieldLevel`, or an old demo's `m_bShielded` as 1 (:24-28, :41-48).</summary>
    [TestCase("m_nShieldLevel", 2, 2)]
    [TestCase("m_bShielded", 1, 1)]
    [TestCase("m_bShielded", 0, 0)]
    public void Receive_TheShield_IsUnderEitherName(string name, int value, int level)
    {
        ClientEntityList list = Received(new EntityStateTable(EntityBaselines.None), out _, (name, value));

        list.Get(Thing)!.Sentry!.Sent.ShouldBe(new SentrySent(Controlled: true, level, UpgradeLevel: 3, Enemy: 70, AutoAim: 71)
        {
            Mini = true, Carried = true, Unfinished = true, Disabled = true,
        });
        Shields(list, 100).Count.ShouldBe(level > 0 ? 1 : 0);
    }

    /// <summary>The server stops sending it and sends it again: its shield is made anew, and the one of before fades (`c_baseentity.cpp:2073-2134`).</summary>
    [Test]
    public void Apply_AWrangledSentryBackInThePvs_HasANewShield()
    {
        EntityStateTable table = new(EntityBaselines.None);
        ClientEntityList list = Received(table, out Action<int, EntityUpdateType> send, ("m_nShieldLevel", 1));

        send(110, EntityUpdateType.Leave);
        Shields(list, 110).ShouldHaveSingleItem().Pose.RenderMode.ShouldBe(0);

        send(120, EntityUpdateType.Enter);
        Shields(list, 120).Select(static shield => shield.Pose.RenderMode).ShouldBe([0, 2]);
    }

    /// <summary>A list that has read one packet with a sentry in it, and what sends the next.</summary>
    private static ClientEntityList Received(EntityStateTable table, out Action<int, EntityUpdateType> send, (string Name, int Value) shield)
    {
        ClientEntityList list = new(static _ => true, _ => new ModelFacts([], StaticProp: false, SequenceLoops: null));
        ClientEntityPackets packets = new(list, static _ => false, animating: static _ => true, protocol: 24, player: static _ => false);
        (string Table, string Name, int Value)[] fields =
        [
            ("DT_ObjectSentrygun", shield.Name, shield.Value), ("DT_ObjectSentrygun", "m_bPlayerControlled", 1), ("DT_ObjectSentrygun", "m_hEnemy", 70),
            ("DT_ObjectSentrygun", "m_hAutoAimTarget", 71), ("DT_BaseObject", "m_iUpgradeLevel", 3), ("DT_BaseObject", "m_bMiniBuilding", 1),
            ("DT_BaseObject", "m_bCarried", 1), ("DT_BaseObject", "m_bPlacing", 1), ("DT_BaseObject", "m_bDisabled", 1),
        ];
        DecodedProperty[] sent =
        [
            .. fields.Select(static (one, at) => new DecodedProperty(
                at, new FlatProperty(new SendProperty(SendPropType.Int, one.Name, 0, string.Empty, 0f, 0f, 32, 0), one.Table, null), PropertyValue.FromInt(one.Value))),
        ];
        table.SetClassName(1, SceneBuilding.SentrygunClass);

        send = (tick, update) =>
        {
            DecodedEntity entity = new(Thing, 1, 1, update, update == EntityUpdateType.Enter ? sent : []);
            table.Apply(entity);
            list.FrameTick = tick;
            packets.Apply([entity], table, Clock);
            list.ProcessOnDataChangedEvents(tick * Interval);
        };
        send(100, EntityUpdateType.Enter);
        return list;
    }

    private static readonly SentrySent Mini = Free with { Mini = true };

    /// <summary>A mini-sentry built has its team's light at its siren, once however often it is updated; any other sentry has none (:216-219, :374-391).</summary>
    [TestCase(Red, true, "cart_flashinglight_red")]
    [TestCase(Blu, true, "cart_flashinglight")]
    [TestCase(Red, false, null)]
    public void DataChanged_AMiniSentryBuilt_HasItsLight(int team, bool mini, string? system)
    {
        ClientEntityList list = List();
        Send(list, 90, (mini ? Mini : Free) with { Unfinished = true }, team);
        Running(list).ShouldBeEmpty();

        Send(list, 100, mini ? Mini : Free, team);
        Send(list, 110, mini ? Mini : Free, team);

        list.Particles.Created.Select(static made => (made.System, made.Attachment, made.DamageType, made.Tick, made.WhoeverWatches)).ShouldBe(
            system is null ? [] : [(system, 2, 4, 100, true)]);
    }

    /// <summary>One first seen as it stands is lit at once; carried off, sapped or set down again unbuilt it is dark, and lit again after.</summary>
    [Test]
    public void DataChanged_AMiniSentryPutOutOfUse_IsDarkTillItIsBack()
    {
        ClientEntityList list = List();
        Send(list, 100, Mini);
        Lights().ShouldBe([(100, null)]);

        Send(list, 110, Mini with { Disabled = true });
        Send(list, 120, Mini);
        Send(list, 130, Mini with { Carried = true, Unfinished = true });
        Send(list, 140, Mini with { Unfinished = true });
        Send(list, 150, Mini);
        Lights().ShouldBe([(100, 110), (120, 130), (150, null)]);
        Send(list, 160, Mini with { Unfinished = true });
        Lights().Last().ShouldBe((150, 160));

        IEnumerable<(int, int?)> Lights() => list.Particles.Created.Zip(list.Particles.CreatedStops, static (made, stop) => (made.Tick, stop));
    }

    /// <summary>A sapper taken off one that is still building lights it all the same (`OnEndDisabled`, :255-260), and picking it up puts it out (:207-214).</summary>
    [Test]
    public void DataChanged_AnUnfinishedMiniSentryEnabled_IsLitTillItIsCarried()
    {
        ClientEntityList list = List();
        Send(list, 100, Mini with { Unfinished = true, Disabled = true });
        Send(list, 110, Mini with { Unfinished = true });
        Running(list).ShouldBe(["cart_flashinglight_red"]);

        Send(list, 120, Mini with { Unfinished = true, Carried = true });
        Running(list).ShouldBeEmpty();
    }

    /// <summary>A model without the attachments has neither beam nor light.</summary>
    [Test]
    public void DataChanged_AMiniSentryWithNoSiren_HasNoLight()
    {
        ClientEntityList list = List(origin: false);
        Send(list, 100, Mini);
        Running(list).ShouldBeEmpty();
    }

    /// <summary>A model without the attachment has no beam to draw, and its sentry thinks of where one would end all the same (:273-279).</summary>
    [Test]
    public void DataChanged_AModelWithNoOrigin_HasNoBeamButThinks()
    {
        ClientEntityList list = List(origin: false, static () => static (_, _, _) => new Vector3(100f, 0f, 0f));
        ClientSentry sentry = Send(list, 100, Wrangled).Sentry!;
        Running(list).ShouldBe(["turret_shield"]);

        list.PerformThinkFunctions(1f, 0.02f, resolve: static handle => handle);
        sentry.LaserEnd.ShouldBe(new Vector3(50f, 0f, 0f));
        Send(list, 110, Free);
        list.PerformThinkFunctions(1f, 0.02f, resolve: static handle => handle);
        sentry.LaserEnd.ShouldBe(new Vector3(50f, 0f, 0f));
    }

    /// <summary>What the lines are traced against is asked once a frame, whatever the number of wrangled sentries, and not at all for none.</summary>
    [Test]
    public void PerformThinkFunctions_TwoWrangledSentries_AskForTheFrameOnce()
    {
        int asked = 0;
        ClientEntityList list = List(ends: () =>
        {
            asked++;
            return static (_, _, _) => new Vector3(100f, 0f, 0f);
        });
        Send(list, 100, Free);
        list.PerformThinkFunctions(1f, 0.02f, resolve: static handle => handle);
        asked.ShouldBe(0);

        Send(list, 110, Wrangled);
        ClientEntity other = list.Create(9);
        other.Builder = Builder;
        other.Sentry = new ClientSentry { Sent = Wrangled };
        other.Sentry.DataChanged(list, other, 1f);
        list.PerformThinkFunctions(1f, 0.02f, resolve: static handle => handle);

        (asked, other.Sentry.LaserEnd.X, list.Get(Thing)!.Sentry!.LaserEnd.X).ShouldBe((1, 50f, 50f));
    }

    /// <summary>One without a shield comes back into the PVS as it left: nothing is made (:315).</summary>
    [Test]
    public void Awake_ASentryWithNoShield_MakesNothing()
    {
        ClientEntityList list = List();
        Send(list, 90, Free);
        ClientEntity sentry = Send(list, 100, Wrangled with { ShieldLevel = 0 });
        Running(list).ShouldBe(["laser_sight_beam"]);

        sentry.Sentry!.Awake(list, sentry);
        Send(list, 110, Wrangled with { ShieldLevel = 0 });

        list.Particles.Created.Count.ShouldBe(1);
    }

    /// <summary>
    /// Out of the PVS its shield stays where the sentry was; back in it both are made again where it is now, and the old shield fades there (:310-323).
    /// </summary>
    [Test]
    public void Awake_ASentryMovedMeanwhile_HasItsShieldWhereItIs()
    {
        ClientEntityList list = List();
        Send(list, 90, Free);
        ClientEntity sentry = Send(list, 100, Wrangled);
        sentry.Origin[0] = 1f;
        ClientEntityList.NotifyShouldTransmit(sentry, transmit: false);
        list.SentryShields.Unlink(sentry);
        sentry.Origin[0] = 2f;
        Shields(list, 105).ShouldHaveSingleItem().Pose.X.ShouldBe(1f);

        sentry.Sentry!.Awake(list, sentry);
        Send(list, 110, Wrangled).Origin[0] = 2f;

        Shields(list, 110).Select(static shield => (shield.Pose.X, shield.Pose.RenderMode)).ShouldBe([(2f, 0), (1f, 2)]);
        Shields(list, 110).Select(static shield => shield.EntityIndex).Distinct().Count().ShouldBe(2);
        Running(list).ShouldBe(["laser_sight_beam", "turret_shield"]);
        Send(list, 120, Wrangled);
        list.Particles.Created.Count.ShouldBe(4, "once, not each packet");
    }

    /// <summary>A sentry destroyed takes its beam along at once, particles and all, its glow stops, and its shield fades where it stood (:76-83).</summary>
    [Test]
    public void Remove_AWrangledSentry_LeavesItsShieldToFade()
    {
        ClientEntityList list = List();
        Send(list, 90, Free);
        Send(list, 100, Wrangled).Origin[0] = 7f;
        list.FrameTick = 110;

        list.Remove(Thing, 110 * Interval);

        list.Particles.Created.Zip(list.Particles.CreatedStops, static (made, stop) => (made.System, made.Removed, stop)).ShouldBe(
            [("laser_sight_beam", true, 110), ("turret_shield", false, 110)]);

        SceneProp left = Shields(list, 130).ShouldHaveSingleItem();
        (left.Pose.X, left.Pose.RenderAlpha).ShouldBe((7f, (byte)(255 * 0.7)));
    }

    /// <summary>
    /// Each frame the beam's end goes 25 times the frame's length of the way to where the line ends, from the world's origin the first time (:442-446);
    /// without an enemy, a builder or a beam it stays.
    /// </summary>
    [Test]
    public void Think_TheBeamsEnd_FollowsTheLine()
    {
        Vector3 ends = new(100f, 0f, 40f);
        List<(int Enemy, int? Aimed)> asked = [];
        ClientEntityList list = List(ends: () => (_, enemy, aimed) =>
        {
            asked.Add((enemy.Index, aimed?.Index));
            return ends;
        });
        ClientSentry sentry = Send(list, 100, Wrangled).Sentry!;

        Frame(0.01f).ShouldBe(new Vector3(25f, 0f, 10f));
        Frame(0.02f).ShouldBe(new Vector3(62.5f, 0f, 25f));
        Frame(0f).ShouldBe(new Vector3(62.5f, 0f, 25f), "a paused frame");
        asked.ShouldAllBe(static one => one.Enemy == Dot && one.Aimed == null);

        Send(list, 110, Wrangled with { AutoAim = Man });
        Frame(0.04f).ShouldBe(ends);
        asked[^1].ShouldBe((Dot, Man));

        // A beam made anew ends at the origin till its first think, which goes on from where the last one was.
        Send(list, 120, Free);
        Send(list, 130, Wrangled with { Enemy = null });
        Frame(0.04f).ShouldBe(Vector3.Zero);
        Send(list, 140, Wrangled);
        ends = new Vector3(200f, 0f, 40f);
        Frame(0.02f).ShouldBe(new Vector3(150f, 0f, 40f));

        // A frame longer than 0.04 s takes it past where the line ends: `InterpolateVector` has no bound (cdll_util.cpp:230-238).
        Frame(0.08f).ShouldBe(new Vector3(250f, 0f, 40f));

        list.Remove(Builder);
        Frame(0.02f).ShouldBe(new Vector3(250f, 0f, 40f));

        Vector3 Frame(float frameTime)
        {
            list.PerformThinkFunctions(
                1f, frameTime, resolve: static handle => handle is { } index && Everyone.TryGetValue(index, out int at) ? at : null);
            return sentry.LaserEnd;
        }
    }
}
