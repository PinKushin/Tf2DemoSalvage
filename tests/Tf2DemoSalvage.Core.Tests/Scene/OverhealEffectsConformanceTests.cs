using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The pluses on an overhealed player — <c>C_TFPlayer::UpdateOverhealEffect</c> (B538), on the host (D283 group G).</summary>
/// <remarks>
/// <code>
/// // c_tf_player.cpp:10056-10115
/// bool bShow = m_Shared.InCond( TF_COND_HEALTH_OVERHEALED );
/// int iTeam = GetTeamNumber();
/// if ( IsLocalPlayer() || ( m_Shared.IsStealthed() &amp;&amp; !InSameTeam( GetLocalTFPlayer() ) ) )
///     bShow = false;
/// else if ( IsPlayerClass( TF_CLASS_SPY ) &amp;&amp; !InSameTeam( GetLocalTFPlayer() ) &amp;&amp; m_Shared.InCond( TF_COND_DISGUISED ) )
///     iTeam = m_Shared.GetDisguiseTeam();
/// if ( bShow ) … CreateOverhealEffect( iTeam );  else … ParticleProp()->StopEmission( m_pOverHealedEffect );
///
/// // CreateOverhealEffect
/// if ( m_pOverHealedEffect ) { ParticleProp()->StopEmission( m_pOverHealedEffect ); m_pOverHealedEffect = NULL; }
/// case TF_TEAM_BLUE: pEffect = "overhealedplayer_blue_pluses";  case TF_TEAM_RED: pEffect = "overhealedplayer_red_pluses";
/// m_pOverHealedEffect = ParticleProp()->Create( pEffect, PATTACH_ABSORIGIN_FOLLOW );
/// </code>
/// Its callers are events: `OnAddOverhealed`/`OnRemoveOverhealed` (`tf_player_shared.cpp:7322`, `:6908`),
/// `UpdateSpyStateChange` from a cloak or a disguise added or removed (`:7035`, `:7123`, `:3390`, `:7257`) and
/// `OnDisguiseChanged` (`:3431`). `TF_COND_HEALTH_OVERHEALED` is 23, `TF_CLASS_SPY` 8, `TF_TEAM_RED` 2 and `TF_TEAM_BLUE` 3.
/// Shipped data: the pluses live two seconds, which is how long a stopped effect is still offered.
/// </remarks>
public sealed class OverhealEffectsConformanceTests
{
    private const int Watcher = 1;
    private const int Player = 3;
    private const int Spectator = 1;
    private const int Red = 2;
    private const int Blue = 3;
    private const int Heavy = 6;
    private const int Spy = 8;

    private const int Overhealed = 1 << OverhealEffects.Overhealed;
    private const int Cloaked = 1 << PlayerConditions.Stealthed;
    private const int Disguised = 1 << PlayerConditions.Disguised;

    [TestCase(Blue, "overhealedplayer_blue_pluses")]
    [TestCase(Red, "overhealedplayer_red_pluses")]
    [TestCase(1, null)]
    [TestCase(null, null)]
    public void EffectName_ATeam_IsItsPlusesAndNoOtherTeamHasAny(int? team, string? expected) =>
        OverhealEffects.EffectName(team).ShouldBe(expected);

    /// <summary>
    /// A player created already overhealed runs from there: `m_Shared.OnDataChanged()` is after the created branch closes
    /// (`c_tf_player.cpp:4589`), so his condition is an added one. The update that keeps it moves nothing.
    /// </summary>
    [Test]
    public void ProcessOnDataChangedEvents_APlayerCreatedOverhealed_RunsFromThatFrameAndKeepsItsStart()
    {
        Client client = new(watcherTeam: Blue);

        client.Frame(100, Overhealed, team: Blue);
        client.Runs(100).ShouldBe([new OverhealRun(Player, Blue, 100, null)]);

        client.Frame(150, Overhealed, team: Blue);
        client.Runs(150).ShouldBe([new OverhealRun(Player, Blue, 100, null)], "no hook ran");
    }

    [Test]
    public void ProcessOnDataChangedEvents_ThePlayerStopsBeingOverhealed_StopsThenAndIsOfferedTwoSecondsMore()
    {
        Client client = new(watcherTeam: Blue);

        client.Frame(100, 0, team: Blue);
        client.Runs(100).ShouldBeEmpty("the control: not overhealed");
        client.Frame(110, Overhealed, team: Blue);
        client.Frame(120, 0, team: Blue);

        client.Runs(120).ShouldBe([new OverhealRun(Player, Blue, 110, 120)]);
        client.Runs(120 + OverhealEffects.FadeTicks - 1).Count.ShouldBe(1);
        client.Runs(120 + OverhealEffects.FadeTicks).ShouldBeEmpty();
    }

    /// <summary>`IsLocalPlayer()`: the player who watches sees no pluses on himself.</summary>
    [Test]
    public void ProcessOnDataChangedEvents_TheLocalPlayerOverhealed_ShowsNone()
    {
        Client client = new(watcherTeam: Blue);
        client.List.LocalPlayer = Player;

        client.Frame(100, Overhealed, team: Blue);

        client.Runs(100).ShouldBeEmpty();
    }

    /// <summary>
    /// A cloak is an event of its own (`UpdateSpyStateChange`): a friend's pluses stop and are made again, an enemy's only
    /// stop, and the uncloak makes them again. SourceTV's own player is a spectator, on nobody's team.
    /// </summary>
    /// <param name="watcherTeam">The local player's team.</param>
    /// <param name="friend">Whether he is on the player's team.</param>
    [TestCase(Blue, true)]
    [TestCase(Red, false)]
    [TestCase(Spectator, false)]
    public void ProcessOnDataChangedEvents_AnOverhealedSpyCloaks_RestartsForAFriendAloneAndForAllAtTheUncloak(int watcherTeam, bool friend)
    {
        Client client = new(watcherTeam);
        OverhealRun first = new(Player, Blue, 100, 110);

        client.Frame(100, Overhealed, Blue, Spy);
        client.Frame(110, Overhealed | Cloaked, Blue, Spy);
        client.Runs(110).ShouldBe(friend ? [first, new OverhealRun(Player, Blue, 110, null)] : [first]);

        client.Frame(120, Overhealed, Blue, Spy);
        client.Runs(120).ShouldBe(friend
            ? [first, new OverhealRun(Player, Blue, 110, 120), new OverhealRun(Player, Blue, 120, null)]
            : [first, new OverhealRun(Player, Blue, 120, null)]);
    }

    /// <summary>`iTeam = m_Shared.GetDisguiseTeam()` for a spy alone, to a watcher not on his team.</summary>
    /// <param name="watcherTeam">The local player's team.</param>
    /// <param name="playerClass">The player's class.</param>
    /// <param name="shown">The team whose pluses show.</param>
    [TestCase(Blue, Spy, Blue)]
    [TestCase(Red, Spy, Red)]
    [TestCase(Spectator, Spy, Red)]
    [TestCase(Red, Heavy, Blue)]
    public void ProcessOnDataChangedEvents_ADisguisedOverhealedPlayer_ShowsHisDisguisesTeamToAllButHisOwn(int watcherTeam, int playerClass, int shown)
    {
        Client client = new(watcherTeam);

        client.Frame(100, Overhealed | Disguised, Blue, playerClass, disguiseTeam: Red);

        client.Runs(100).ShouldBe([new OverhealRun(Player, shown, 100, null)]);
    }

    /// <summary>`OnDisguiseChanged` (`tf_player_shared.cpp:1476-1479`, `:3431`): a changed disguise with no condition moved is an event too.</summary>
    [Test]
    public void ProcessOnDataChangedEvents_TheDisguisesTeamChangesUnderTheSameCondition_StartsTheOthersPluses()
    {
        Client client = new(watcherTeam: Red);

        client.Frame(100, Overhealed | Disguised, Blue, Spy, disguiseTeam: Red);
        client.Frame(110, Overhealed | Disguised, Blue, Spy, disguiseTeam: Blue);

        client.Runs(110).ShouldBe([new OverhealRun(Player, Red, 100, 110), new OverhealRun(Player, Blue, 110, null)]);
    }

    /// <summary>
    /// `InvisibilityThink`'s safety net (`tf_player_shared.cpp:7979-7988`): a cloaked player who is no spy is uncloaked by the
    /// client, whose `OnRemoveStealthed` makes the pluses an enemy's cloak had hidden. The server's word unchanged, the client's stays.
    /// </summary>
    [Test]
    public void ProcessOnDataChangedEvents_ACloakedOverhealedHeavy_IsUncloakedAndShowsThemToAnEnemy()
    {
        Client client = new(watcherTeam: Red);

        client.Frame(100, Overhealed | Cloaked, Blue, Heavy);
        client.Frame(110, Overhealed | Cloaked, Blue, Heavy);

        client.Runs(110).ShouldBe([new OverhealRun(Player, Blue, 100, null)]);
    }

    /// <summary>The host's own packets reach it, and a copy of the host carries what is running and what is fading.</summary>
    [Test]
    public void OverhealsInto_ADemosPlayerOverhealedAndNotAgain_IsTheHostsAndItsCheckpoints()
    {
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoOfConditionsOverTicks(0.015f, (100, 0), (110, Overhealed), (120, 0), (130, 0));
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(0f, 0f, 66f),
            _ => new ClientEntityList(_ => false));

        Reach(host, 115);
        Overheals(host).ShouldBe([new OverhealRun(1, Red, 110, null)]);

        using DemoHost copy = host.Checkpoint();
        Reach(host, 125);
        Overheals(host).ShouldBe([new OverhealRun(1, Red, 110, 120)]);
        Overheals(copy).ShouldBe([new OverhealRun(1, Red, 110, null)], "the copy stands where it was made");
        Reach(copy, 125);
        Overheals(copy).ShouldBe([new OverhealRun(1, Red, 110, 120)]);
    }

    private static void Reach(DemoHost host, int tick)
    {
        for (int frame = 0; frame < 1000 && host.PlaybackTick < tick; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.PlaybackTick.ShouldBe(tick);
    }

    private static List<OverhealRun> Overheals(DemoHost host)
    {
        List<OverhealRun> runs = [];
        host.OverhealsInto(runs);
        return runs;
    }

    /// <summary>A client with a watcher in the local player's slot and one other player.</summary>
    private sealed class Client
    {
        private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private bool _made;

        public Client(int watcherTeam)
        {
            _packets = new ClientEntityPackets(List, _ => false, animating: _ => true, player: _ => true);
            List.LocalPlayer = Watcher;
            Send(new DecodedEntity(Watcher, 1, 5, EntityUpdateType.Enter, [Int(0, "DT_BaseEntity", "m_iTeamNum", watcherTeam)]));
        }

        public ClientEntityList List { get; } = new(_ => true);

        public void Frame(int tick, int conditions, int team, int playerClass = Heavy, int disguiseTeam = 0)
        {
            Send(new DecodedEntity(
                Player,
                1,
                _made ? 0 : 6,
                _made ? EntityUpdateType.Delta : EntityUpdateType.Enter,
                [
                    Int(0, "DT_BaseEntity", "m_iTeamNum", team),
                    Int(1, "DT_TFPlayerClassShared", "m_iClass", playerClass),
                    Int(2, "DT_TFPlayerShared", "m_nPlayerCond", conditions),
                    Int(3, "DT_TFPlayerShared", "m_nDisguiseTeam", disguiseTeam),
                ]));
            _made = true;
            List.FrameTick = tick;
            List.ProcessOnDataChangedEvents(tick * 0.015f);
        }

        public List<OverhealRun> Runs(int tick)
        {
            List<OverhealRun> runs = [];
            List.Get(Player)?.Overheal?.Into(Player, tick, runs);
            return runs;
        }

        private void Send(DecodedEntity entity)
        {
            _table.Apply(entity);
            _packets.Apply([entity], _table, Clock);
        }

        private static DecodedProperty Int(int index, string table, string name, int value) =>
            new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));
    }
}
