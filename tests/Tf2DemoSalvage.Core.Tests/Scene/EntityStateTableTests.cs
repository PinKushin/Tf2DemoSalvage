using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Tests the accumulation of entity state across delta snapshots.
/// </summary>
/// <remarks>
/// **A snapshot carries only what changed**, so the current state of the world is nowhere in the
/// file — it exists only as the sum of every update so far. That makes this the first component
/// where a bug is invisible in the trace: the trace prints each delta correctly and the
/// accumulated view is still wrong.
/// </remarks>
public sealed class EntityStateTableTests
{
    private const string PlayerClass = "CTFPlayer";

    /// <summary>
    /// **A signon's <c>net_Tick</c> is read before every packet, not at its block tick** (B880 review 12, item 1): the one
    /// rule every walker shares. Hand-computed: the signon (block 5,000, server 100) is taken as read at demo 0, offset
    /// −100; the packet at demo 0, server 130, is 30 off and slams, lag −30 from demo 0. Filed at block 5,000 the first
    /// offset would be 4,900 and the lag at demo 0 −5,030. A signon after the packet applies from the tick after it.
    /// </summary>
    [Test]
    public void NoteNetTick_ASignonBeforeEveryPacket_IsReadAtDemoZero()
    {
        EntityStateTable table = new(EntityBaselines.None);

        table.NoteNetTick(100, Core.Container.DemoCommandType.Signon, 5000);
        table.NoteNetTick(130, Core.Container.DemoCommandType.Packet, 0);
        table.NoteClock(FullSnapshot, Core.Container.DemoCommandType.Packet, 0);

        table.Clock.FirstOffset.ShouldBe(-100);
        table.Clock.CurTickAt(0).ShouldBe(130d, "30 ahead: lag -30");
        table.ReadAt(Core.Container.DemoCommandType.Signon, 9000).ShouldBe(1, "after the last packet read, at 0");
        table.NotePacket(7);
        table.ReadAt(Core.Container.DemoCommandType.Packet, 7).ShouldBe(7);
    }

    /// <summary>
    /// **A delta before any full snapshot is dropped unread** (B880 review 14, item 7): `CClientState::ProcessPacketEntities`
    /// (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1801faf60</c>) returns before `CL_ProcessPacketEntities` for a
    /// delta while `m_nDeltaTick` is −1, which only a full packet sets (<c>0x18006ac80</c>). The delta before the full one
    /// is dropped; the full one and the delta after it are not — the control.
    /// </summary>
    [Test]
    public void Drops_ADeltaBeforeTheFirstFullSnapshot_IsTrueAndAfterItFalse()
    {
        EntityStateTable table = new(EntityBaselines.None);
        const Core.Container.DemoCommandType Packet = Core.Container.DemoCommandType.Packet;

        table.NoteClock(DeltaSnapshot, Packet, 0);
        bool before = table.Drops(DeltaSnapshot);
        table.NoteClock(FullSnapshot, Packet, 1);
        bool full = table.Drops(FullSnapshot);
        table.NoteClock(DeltaSnapshot, Packet, 2);

        (before, full, table.Drops(DeltaSnapshot), table.SignonFull).ShouldBe((true, false, false, true));
    }

    /// <summary>
    /// A walker that hands only its clock messages to <see cref="EntityStateTable.NoteClock"/> still reaches signon state
    /// 6 when it asks about the full snapshot (B880 review 14, item 7): the delta after it is kept, as the engine's one call
    /// both drops and sets the state. Before the fix every such walker dropped every delta.
    /// </summary>
    [Test]
    public void Drops_AFullSnapshotNeverNotedAsAClockMessage_StillKeepsTheDeltasAfterIt()
    {
        EntityStateTable table = new(EntityBaselines.None);

        (table.Drops(DeltaSnapshot), table.Drops(FullSnapshot), table.Drops(DeltaSnapshot)).ShouldBe((true, false, false));
    }

    /// <summary>
    /// Playback drops the same deltas (B880 review 14, item 7): a prop at X = tick, entering in a delta at tick 1, the
    /// first full snapshot at frame index 4 (tick 5), so the first X drawn is 5; with no full snapshot
    /// there is no prop and <see cref="DemoPreRead.ReadAFullSnapshot"/> is false. The control: full from the first packet,
    /// X 1.
    /// </summary>
    [TestCase(4, 5f, true)]
    [TestCase(99, null, false)]
    [TestCase(0, 1f, true)]
    public void Build_ADeltaBeforeTheFirstFullSnapshot_IsDropped(int firstFull, float? firstX, bool full)
    {
        PlayedDemo played = PlayedDemo.Build(SyntheticProp.DemoWithFullAt(
            firstFull, [.. Enumerable.Range(1, 10).Select(tick => (tick, 1000 + tick, (int?)null, (float?)tick, true))]));

        played.PreRead.ReadAFullSnapshot.ShouldBe(full);
        Enumerable.Range(0, 11).SelectMany(played.PropsAt).Select(prop => (float?)prop.Pose.X).DefaultIfEmpty(null).Min().ShouldBe(firstX);
    }

    /// <summary>An empty full <c>PacketEntities</c>: signon state 6 (<see cref="EntityStateTable.ReadAt"/>).</summary>
    private static readonly Core.Net.PacketEntitiesMessage FullSnapshot = new(64, false, null, false, 0, 0, false, default);

    /// <summary>An empty delta <c>PacketEntities</c>, which leaves the signon state at 5.</summary>
    private static readonly Core.Net.PacketEntitiesMessage DeltaSnapshot = new(64, true, 4, false, 0, 0, false, default);

    /// <summary>
    /// **A later packet at the first full packet's demo tick is held until its tick** (B880 review 13b, item 4a).
    /// `CDemoPlayer::ReadPacket` (<c>0x1800741e0</c>) holds a packet whose tick is past the playback tick once the signon
    /// state is 6, which the first full snapshot set (<c>0x18006ac80</c>). Hand-computed: the full packet at demo 6 is
    /// read at 0; the next, also demo 6, at 6 — not 0, which a rule keyed on the first packet's tick would give.
    /// </summary>
    [Test]
    public void ReadAt_ALaterPacketAtTheFirstFullPacketsTick_IsHeldUntilItsTick()
    {
        EntityStateTable table = new(EntityBaselines.None);
        const Core.Container.DemoCommandType Packet = Core.Container.DemoCommandType.Packet;

        table.NotePacket(6);
        int first = table.ReadAt(Packet, 6);
        table.NoteClock(FullSnapshot, Packet, 6).ShouldBeFalse("a snapshot is the caller's to apply");
        table.NotePacket(6);

        (first, table.ReadAt(Packet, 6)).ShouldBe((0, 6));
    }

    /// <summary>
    /// **One first-frame latch per packet, set at its start** (B880 review 14, item 6): `CDemoPlayer::ReadPacket`
    /// (<c>0x1800741e0</c>) decides once, before the packet's messages, so a <c>net_Tick</c> read after the packet's full
    /// <c>PacketEntities</c> is still read on frame 0. Hand-computed: signon server 1,000 (offset −1,000); the packet at
    /// demo 6 carries the full snapshot, then <c>net_Tick</c> 1,300: read at 0, so lag −300 from 0. Re-latched mid-packet
    /// it was read at 6, leaving lag 0 before 6.
    /// </summary>
    [Test]
    public void NoteClock_ANetTickAfterThePacketsFullSnapshot_IsReadOnThePacketsFrame()
    {
        EntityStateTable table = new(EntityBaselines.None);
        const Core.Container.DemoCommandType Packet = Core.Container.DemoCommandType.Packet;

        table.NoteNetTick(1000, Core.Container.DemoCommandType.Signon, 5000);
        table.NotePacket(6);
        table.NoteClock(FullSnapshot, Packet, 6);
        table.NoteClock(new Core.Net.NetTickMessage(1300, 0, 0), Packet, 6);

        (table.Clock.CurTickAt(0), table.ReadAt(Packet, 6)).ShouldBe((1300d, 0));
    }

    /// <summary>
    /// **A packet with a <c>svc_SetPause</c> and no <c>net_Tick</c> is its own packet** (B880 review 14, item 6): a walker
    /// that routes only clock messages still starts it. Hand-computed: the full packet at demo 0; the next, at 10, carries
    /// only the pause, read at 10 once signon state is 6 — so frame 5 is not paused. A stale latch read it at 0.
    /// </summary>
    [Test]
    public void NoteClock_APauseAloneInAPacketAfterTheFullOne_IsReadAtItsOwnTick()
    {
        EntityStateTable table = new(EntityBaselines.None);
        const Core.Container.DemoCommandType Packet = Core.Container.DemoCommandType.Packet;

        table.NoteClock(new Core.Net.NetTickMessage(100, 0, 0), Packet, 0);
        table.NoteClock(FullSnapshot, Packet, 0);
        table.NoteClock(new Core.Net.SetPauseMessage(true), Packet, 10);

        (table.Clock.ServerPausedAt(5), table.Clock.ServerPausedAt(10)).ShouldBe((false, true));
    }

    /// <summary>
    /// **A first packet that is not full leaves the signon state at 5, so reading goes on at frame 0** (B880 review 13b,
    /// item 4b; <c>0x18006ac80</c> moves 5 → 6 on a full snapshot only). Hand-computed: packets at demo 5 (no entities)
    /// and 6 (a delta) and the full one at 8 are all read at 0; the packet at 9 at 9. A `ConsoleCmd` at demo 7, before
    /// the full one, is read at 0 too, and one at 9 after it at 9.
    /// </summary>
    [Test]
    public void ReadAt_AFirstPacketThatIsNotFull_ReadsOnAtFrameZeroThroughTheFirstFullOne()
    {
        EntityStateTable table = new(EntityBaselines.None);
        const Core.Container.DemoCommandType Packet = Core.Container.DemoCommandType.Packet;
        const Core.Container.DemoCommandType Console = Core.Container.DemoCommandType.ConsoleCmd;
        List<int> read = [];

        table.NotePacket(5);
        read.Add(table.ReadAt(Packet, 5));
        table.NotePacket(6);
        table.NoteClock(DeltaSnapshot, Packet, 6);
        read.Add(table.ReadAt(Packet, 6));
        read.Add(table.ReadAt(Console, 7));
        table.NotePacket(8);
        read.Add(table.ReadAt(Packet, 8));
        table.NoteClock(FullSnapshot, Packet, 8);
        read.Add(table.ReadAt(Packet, 8));
        table.NotePacket(9);
        read.Add(table.ReadAt(Packet, 9));
        read.Add(table.ReadAt(Console, 9));

        read.ShouldBe([0, 0, 0, 0, 0, 9, 9]);
    }

    /// <summary>
    /// **The first packet is read at playback start, not at its demo tick** (B880 review 12b, item 4).
    /// `CDemoPlayer::ReadPacket` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1800741e0</c>) holds a packet back for
    /// its tick only once the client's signon state is 6 (FULL); `dem_synctick` starts the playback tick at 0, and the
    /// client reaches FULL only on the first packet entities (`CClientState::ProcessPacketEntities`, <c>0x18006ac80</c>:
    /// state 5 → 6). So the first packet, at demo 6, is read on frame 0. Hand-computed: the signon (server 1,000) sets the
    /// offset 0 − 1,000; the first packet, server 1,300, is 300 off and slams on frame 0: client 1,300 there, lag −300. The
    /// packet at demo 7, server 1,301, finds the client at 1,307, 6 off: no slam, lag −300. Read at its demo tick the slam
    /// would leave lag −294.
    /// </summary>
    [Test]
    public void NoteNetTick_TheFirstPacket_IsReadAtPlaybackStart()
    {
        EntityStateTable table = new(EntityBaselines.None);

        table.NoteNetTick(1000, Core.Container.DemoCommandType.Signon, 5000);
        table.NoteNetTick(1300, Core.Container.DemoCommandType.Packet, 6);
        table.NoteClock(FullSnapshot, Core.Container.DemoCommandType.Packet, 6);
        table.NoteNetTick(1301, Core.Container.DemoCommandType.Packet, 7);

        (table.Clock.CurTickAt(0), table.Clock.CurTickAt(7)).ShouldBe((1300d, 1307d));
        table.ReadAt(Core.Container.DemoCommandType.Packet, 7).ShouldBe(7, "the control: a later packet at its own tick");
    }

    /// <summary>
    /// **Every walker reads the clock's messages through one route** (B880 review 12c, item 1): `NoteClock` takes a
    /// <c>net_Tick</c> and a <c>svc_SetPause</c>, so a walker that routes its messages there cannot drop the pause.
    /// `CL_ReadPackets` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x18008e4f0</c>) advances the client tick only while
    /// not paused. Hand-computed: the signon (server 100) sets offset −100; paused at demo 10, the frozen server's packet
    /// at demo 40 says 110 and the server unpauses there. Frames 11–40 held: lag 15 at demo 25 and 30 at 40, the packet's
    /// offset −70 matching the held −100 + 30 (no slam). Without the pause the lag is 0 at 25 and the packet slams to 30.
    /// </summary>
    [Test]
    public void NoteClock_ASetPauseThroughTheSharedRoute_HoldsTheClientTick()
    {
        EntityStateTable table = new(EntityBaselines.None);
        const Core.Container.DemoCommandType Packet = Core.Container.DemoCommandType.Packet;

        table.NoteClock(new Core.Net.NetTickMessage(100, 0, 0), Core.Container.DemoCommandType.Signon, 5000).ShouldBeTrue();
        table.NoteClock(new Core.Net.NetTickMessage(100, 0, 0), Packet, 0).ShouldBeTrue();
        table.NoteClock(FullSnapshot, Packet, 0).ShouldBeFalse();
        table.NotePacket(10);
        table.NoteClock(new Core.Net.SetPauseMessage(true), Packet, 10).ShouldBeTrue();
        table.NoteClock(new Core.Net.NetTickMessage(110, 0, 0), Packet, 40).ShouldBeTrue();
        table.NoteClock(new Core.Net.SetPauseMessage(false), Packet, 40).ShouldBeTrue();

        (table.Clock.CurTickAt(25), table.Clock.CurTickAt(40), table.Clock.CurTickAt(60)).ShouldBe((110d, 110d, 130d));
        table.NoteClock(new Core.Net.SetConVarMessage([]), Packet, 41).ShouldBeFalse("the control: not a clock message");
    }

    [Test]
    public void EntityState_ADelta_KeepsPropertiesEarlierSnapshotsSet()
    {
        // The whole point of the accumulator. A player who stops moving stops sending an origin,
        // and a table that forgot it would place them at the world origin - a real position, in
        // the middle of the map, indistinguishable from a decoding success.
        EntityStateTable table = new(EntityBaselines.None);

        table.Apply(Entity(1, EntityUpdateType.Enter,
            Property("DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(3)),
            Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(125))));

        table.Apply(Entity(1, EntityUpdateType.Delta,
            Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(70))));

        table.TryGet(1, out EntityState? state).ShouldBeTrue();

        // The changed one moved.
        state.Integer("DT_BasePlayer.m_iHealth").ShouldBe(70);

        // The untouched one survived, which the delta alone does not say.
        state.Integer("DT_BaseEntity.m_iTeamNum").ShouldBe(3);
    }

    [Test]
    public void EntityState_ADeltaWithNoSerialNumber_StillKeepsEarlierProperties()
    {
        // **The shape the decoder actually produces, which the test above does not use.** Only an
        // Enter update carries a serial number on the wire; EntityDecoder passes zero for a Delta
        // because there is nothing to read. The test above hands its delta a serial of 1, matching
        // the enter, so it passes whether or not the table handles the real case - correct and
        // broken predict the same observation, and the fixture is why.
        //
        // Untreated, every delta looks like a different entity in a reused slot and the table
        // throws away everything accumulated. Position survives because deltas usually resend an
        // origin; team does not, because it is sent once and never again. The symptom is a demo
        // that shows team colours when it opens and loses them the moment it is scrubbed.
        EntityStateTable table = new(EntityBaselines.None);

        table.Apply(new DecodedEntity(
            9, ClassId: 212, SerialNumber: 640, EntityUpdateType.Enter,
            [Property("DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(3)),
             Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(125))]));

        table.Apply(new DecodedEntity(
            9, ClassId: 212, SerialNumber: 0, EntityUpdateType.Delta,
            [Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(70))]));

        table.TryGet(9, out EntityState? state).ShouldBeTrue();

        state.Integer("DT_BasePlayer.m_iHealth").ShouldBe(70);
        state.Integer("DT_BaseEntity.m_iTeamNum").ShouldBe(
            3, "a delta states no serial, so it is not evidence of a new occupant");
    }

    /// <remarks>
    /// **Only a creation is `JustCreated`** (B871): the first `Enter` in a slot and a new serial in it, which the engine runs as
    /// `DATA_UPDATE_CREATED`; a delta, and a re-entry of the same serial after it left the visible set, are not.
    /// </remarks>
    [Test]
    public void JustCreated_OverAnEntitysLife_IsTrueOnlyForItsCreationAndANewSerial()
    {
        EntityStateTable table = new(EntityBaselines.None);
        EntityState? state;

        (EntityUpdateType Kind, int Serial)[] updates =
        [
            (EntityUpdateType.Enter, 640),
            (EntityUpdateType.Delta, 0),
            (EntityUpdateType.Leave, 0),
            (EntityUpdateType.Enter, 640),
            (EntityUpdateType.Enter, 641),
            (EntityUpdateType.Delete, 0),
            (EntityUpdateType.Enter, 641),
        ];

        bool[] seen = new bool[updates.Length];

        for (int index = 0; index < updates.Length; index++)
        {
            table.Apply(new DecodedEntity(9, ClassId: 212, updates[index].Serial, updates[index].Kind, []));
            seen[index] = table.TryGet(9, out state) && state.JustCreated;
        }

        // A delete removes the entity, so the same serial entering again is a creation.
        seen.ShouldBe([true, false, false, false, true, false, true]);

        // A delta for a slot the table never held is the engine's "missing client entity", not a creation.
        table.Apply(new DecodedEntity(10, ClassId: 212, SerialNumber: 0, EntityUpdateType.Delta, []));
        table.TryGet(10, out state).ShouldBeTrue();
        state.JustCreated.ShouldBeFalse();
    }

    /// <remarks>
    /// **Every `Enter` of a full packet is a creation** (B871 review 3): the engine destroys all client entities on a non-delta
    /// update and recreates them (`iclientnetworkable.h:99-101`), so a live entity restated with its own serial is
    /// `DATA_UPDATE_CREATED`. The control: the same restatement in a delta packet is a re-entry, not a creation.
    /// </remarks>
    [Test]
    public void JustCreated_ASameSerialEnterInAFullPacket_IsTrueAndInADeltaPacketFalse()
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.Apply(new DecodedEntity(9, ClassId: 212, 640, EntityUpdateType.Enter, []));

        table.Apply(new DecodedEntity(9, ClassId: 212, 640, EntityUpdateType.Enter, []), inFullPacket: false);
        table.TryGet(9, out EntityState? state).ShouldBeTrue();
        state.JustCreated.ShouldBeFalse("the control: a same-serial re-entry in a delta packet");

        table.Apply(new DecodedEntity(9, ClassId: 212, 640, EntityUpdateType.Enter, []), inFullPacket: true);
        table.TryGet(9, out state).ShouldBeTrue();
        state.JustCreated.ShouldBeTrue();

        // Only an `Enter` is a creation, in a full packet as anywhere (B871 review 4, Fable).
        table.Apply(new DecodedEntity(9, ClassId: 212, 0, EntityUpdateType.Delta, []), inFullPacket: true);
        table.TryGet(9, out state).ShouldBeTrue();
        state.JustCreated.ShouldBeFalse("a delta in a full packet");

        table.Apply(new DecodedEntity(9, ClassId: 212, 0, EntityUpdateType.Leave, []), inFullPacket: true);
        table.TryGet(9, out state).ShouldBeTrue();
        state.JustCreated.ShouldBeFalse("a leave in a full packet");
    }

    [Test]
    public void EntityState_LeavingTheVisibleSet_IsNotDestruction()
    {
        // `Leave` and `Delete` are different messages and mean different things: an entity that
        // leaves the potentially-visible set still exists, and discarding its properties there
        // loses everything - which for a player who walked behind a wall is all of them.
        //
        // A viewer still must not draw it, so visibility is tracked rather than the state being
        // thrown away. Those are two different questions and this is the test that keeps them
        // separate.
        //
        // **What this test used to claim past that point, and no longer does** (B245): that the
        // entity "will come back with a DELTA, not a fresh ENTER", and therefore keeps its health
        // through the return. The first half is wrong — a decompilation of `engine.dll` shows an
        // entity re-entering the visible set goes through `CL_CopyNewEntity`, and the corpus agrees:
        // entity 1138 of `tf2-2026-pub-pov-clean` re-ENTERS at ticks 8317 and 10901. That path keeps
        // the same-serial object and decodes its baseline INTO it (B880 reviews 7 and 8: a field the
        // baseline omits keeps its value), so the health survives unless the baseline restates it.
        //
        // The RETURN is therefore a question about baselines, and it is asked where a baseline can
        // be modelled — `ReentryPreservesStateTests`. What belongs here is the leave itself.
        EntityStateTable table = new(EntityBaselines.None);
        table.Apply(Entity(4, EntityUpdateType.Enter,
            Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(125))));

        table.TryGet(4, out EntityState? entered).ShouldBeTrue();
        entered.IsVisible.ShouldBeTrue();

        table.Apply(Entity(4, EntityUpdateType.Leave));

        table.TryGet(4, out EntityState? left).ShouldBeTrue();
        left.IsVisible.ShouldBeFalse();
        left.Integer("DT_BasePlayer.m_iHealth").ShouldBe(125);

        // And coming back makes it visible again. What it is WORTH on return is decided by the
        // baseline it is decoded against, which this fixture has none of — `EntityBaselines.None`.
        table.Apply(Entity(4, EntityUpdateType.Enter));
        table.TryGet(4, out EntityState? returned).ShouldBeTrue();
        returned.IsVisible.ShouldBeTrue();
    }

    [Test]
    public void EntityState_ADeletedEntity_IsGone()
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.Apply(Entity(5, EntityUpdateType.Enter,
            Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(125))));

        table.Apply(Entity(5, EntityUpdateType.Delete));

        table.TryGet(5, out _).ShouldBeFalse();
    }

    [Test]
    public void EntityState_AReusedSlot_DoesNotInheritTheLastOccupantsProperties()
    {
        // Entity indices are recycled when a player disconnects, and the serial number is what
        // distinguishes the new occupant. Without this the new entity inherits the old one's
        // health, team and position and then partially overwrites them - which produces a player
        // who is on the wrong team until they happen to send a team update.
        EntityStateTable table = new(EntityBaselines.None);

        table.Apply(new DecodedEntity(
            7, ClassId: 212, SerialNumber: 100, EntityUpdateType.Enter,
            [Property("DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(2)),
             Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(125))]));

        table.Apply(new DecodedEntity(
            7, ClassId: 212, SerialNumber: 101, EntityUpdateType.Enter,
            [Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(150))]));

        table.TryGet(7, out EntityState? state).ShouldBeTrue();
        state.Integer("DT_BasePlayer.m_iHealth").ShouldBe(150);

        // The control, and the actual assertion: the previous occupant's team must not survive.
        state.Integer("DT_BaseEntity.m_iTeamNum").ShouldBeNull();
    }

    [Test]
    public void EntityState_Origin_ResolvesFromWhicheverExclusiveTableCarriedIt()
    {
        // The trap this class exists for. TF2 sends a player's position through
        // DT_TFLocalPlayerExclusive for the recording client and
        // DT_TFNonLocalPlayerExclusive for everyone else, and a reader that knows only one of
        // them silently loses either the recorder or the whole rest of the server.
        //
        // Both cases are asserted here rather than one, because "reads the local table" and
        // "reads both tables" agree on any test that only ever supplies the local one.
        EntityStateTable local = new(EntityBaselines.None);
        local.Apply(Entity(1, EntityUpdateType.Enter,
            Property("DT_TFLocalPlayerExclusive", "m_vecOrigin",
                PropertyValue.FromVectorXY(-480f, -4512f)),
            Property("DT_TFLocalPlayerExclusive", "m_vecOrigin[2]",
                PropertyValue.FromFloat(192.031f))));

        local.TryGet(1, out EntityState? recorder).ShouldBeTrue();
        recorder.Origin().ShouldBe((-480f, -4512f, 192.031f));

        EntityStateTable other = new(EntityBaselines.None);
        other.Apply(Entity(2, EntityUpdateType.Enter,
            Property("DT_TFNonLocalPlayerExclusive", "m_vecOrigin",
                PropertyValue.FromVectorXY(128f, 256f)),
            Property("DT_TFNonLocalPlayerExclusive", "m_vecOrigin[2]",
                PropertyValue.FromFloat(64f))));

        other.TryGet(2, out EntityState? teammate).ShouldBeTrue();
        teammate.Origin().ShouldBe((128f, 256f, 64f));
    }

    /// <remarks>
    /// **Both exclusive tables carry an origin once a player has been recorded both ways, and the NEWER write is the position.**
    /// A fixed order returns whichever table is listed first even when the other was updated a thousand ticks later. Asserted
    /// in both directions, since either fixed order passes one of them. Added with B407's rewrite of the ordering, which no
    /// test reddened when it was reversed.
    /// </remarks>
    [Test]
    public void Origin_BothExclusiveTablesWritten_AnswersTheNewer()
    {
        EntityStateTable localLast = new(EntityBaselines.None);
        localLast.Apply(Entity(1, EntityUpdateType.Enter,
            Property("DT_TFNonLocalPlayerExclusive", "m_vecOrigin", PropertyValue.FromVectorXY(128f, 256f))));
        localLast.Apply(Entity(1, EntityUpdateType.Delta,
            Property("DT_TFLocalPlayerExclusive", "m_vecOrigin", PropertyValue.FromVectorXY(-480f, -4512f))));

        localLast.TryGet(1, out EntityState? recorder).ShouldBeTrue();
        recorder.Origin().ShouldBe((-480f, -4512f, 0f));

        EntityStateTable nonLocalLast = new(EntityBaselines.None);
        nonLocalLast.Apply(Entity(1, EntityUpdateType.Enter,
            Property("DT_TFLocalPlayerExclusive", "m_vecOrigin", PropertyValue.FromVectorXY(-480f, -4512f))));
        nonLocalLast.Apply(Entity(1, EntityUpdateType.Delta,
            Property("DT_TFNonLocalPlayerExclusive", "m_vecOrigin", PropertyValue.FromVectorXY(128f, 256f))));

        nonLocalLast.TryGet(1, out EntityState? teammate).ShouldBeTrue();
        teammate.Origin().ShouldBe((128f, 256f, 0f));
    }

    [Test]
    public void EntityState_OriginDeclaredByTheClasssOwnTable_IsStillFound()
    {
        // **A class may declare `m_vecOrigin` in its OWN table instead of inheriting
        // `DT_BaseEntity`'s, and the engine does not care which.** `CTFBaseRocket` does exactly
        // that — `RecvPropVector( RECVINFO_NAME( m_vecNetworkOrigin, m_vecOrigin ) )` inside
        // `BEGIN_NETWORK_TABLE( CTFBaseRocket, DT_TFBaseRocket )`, `tf_weaponbase_rocket.cpp:43` —
        // so the property arrives keyed `DT_TFBaseRocket.m_vecOrigin`. The recv proxy is bound by
        // NAME wherever the property is declared, which is what makes the table a detail here.
        //
        // **Reading only a fixed list of tables dropped every projectile in the game** (B372):
        // `Origin()` answered null, `DemoHost` returned before creating a track, and 3,846
        // rocket updates in `z1800` produced nothing to draw while the decoder saw all of them.
        //
        // The values are a real rocket's, out of that demo's own trace at entity 658.
        EntityStateTable rockets = new(EntityBaselines.None);

        rockets.Apply(Entity(3, EntityUpdateType.Enter,
            Property("DT_TFBaseRocket", "m_vecOrigin",
                PropertyValue.FromVector(-414f, -2288f, 108f))));

        rockets.TryGet(3, out EntityState? rocket).ShouldBeTrue();
        rocket.Origin().ShouldBe((-414f, -2288f, 108f));
    }

    [Test]
    public void EntityState_ANamedTable_WinsOverAClassTableCarryingTheSameProperty()
    {
        // **The control for the test above, and the reason the fallback runs LAST.** A player's
        // local/non-local pair has a real priority between them, so a scan over every table that
        // happens to carry an origin must not be allowed to answer first and disturb it.
        //
        // Without this, "searches every table" and "searches the named tables then every table"
        // agree on every input that only ever supplies one of them — which is every other test here.
        EntityStateTable both = new(EntityBaselines.None);

        both.Apply(Entity(4, EntityUpdateType.Enter,
            Property("DT_TFNonLocalPlayerExclusive", "m_vecOrigin",
                PropertyValue.FromVectorXY(128f, 256f)),
            Property("DT_TFNonLocalPlayerExclusive", "m_vecOrigin[2]",
                PropertyValue.FromFloat(64f)),
            Property("DT_SomeOtherTable", "m_vecOrigin",
                PropertyValue.FromVector(-1f, -2f, -3f))));

        both.TryGet(4, out EntityState? player).ShouldBeTrue();
        player.Origin().ShouldBe((128f, 256f, 64f));
    }

    [Test]
    public void EntityState_AnglesDeclaredByTheClasssOwnTable_AreStillFound()
    {
        // **The other half of B372, and fixing only the origin would have hidden it.** A rocket
        // declares its rotation beside its position — `RecvPropQAngles( RECVINFO_NAME(
        // m_angNetworkAngles, m_angRotation ) )`, `tf_weaponbase_rocket.cpp:44` — so with the
        // origin found and the angles not, every projectile would be drawn in the right PLACE at
        // the identity rotation, pointing the wrong way. That reads as a modelling fault rather
        // than a decode one, which is why it gets its own test rather than riding along.
        //
        // A QAngle is (pitch, yaw, roll), not (x, y, z); the values are rocket entity 658's out of
        // `z1800`'s own trace.
        EntityStateTable rockets = new(EntityBaselines.None);

        rockets.Apply(Entity(5, EntityUpdateType.Enter,
            Property("DT_TFBaseRocket", "m_angRotation",
                PropertyValue.FromVector(17.143f, 274.286f, 0f))));

        rockets.TryGet(5, out EntityState? rocket).ShouldBeTrue();
        rocket.Angles().ShouldBe((17.143f, 274.286f, 0f));
    }

    [Test]
    public void EntityState_AnglesOnTheBaseTable_WinOverAClassTableCarryingThem()
    {
        // The control for the test above: `DT_BaseEntity` is still tried first, so a class table
        // that also carries `m_angRotation` cannot displace it. Without this, "reads any table" and
        // "reads the base table then any" agree on every other input here.
        EntityStateTable both = new(EntityBaselines.None);

        both.Apply(Entity(6, EntityUpdateType.Enter,
            Property("DT_BaseEntity", "m_angRotation", PropertyValue.FromVector(0f, 90f, 0f)),
            Property("DT_SomeOtherTable", "m_angRotation",
                PropertyValue.FromVector(45f, 45f, 45f))));

        both.TryGet(6, out EntityState? prop).ShouldBeTrue();
        prop.Angles().ShouldBe((0f, 90f, 0f));
    }

    /// <summary>
    /// The classes that leave `DT_BaseEntity`'s rotation out and send it as three numbers of their own (B1089): `CTFAmmoPack`
    /// (`tf_ammo_pack.cpp:25-28`) and `CFuncRotating` (`bmodels.cpp:588-595`), into `m_angNetworkAngles[0]` to `[2]`
    /// (`c_tf_ammo_pack.cpp:19-21`, `c_func_rotating.cpp:31-33`). A number not sent yet is the new object's 0.
    /// </summary>
    [TestCase("DT_AmmoPack", 3)]
    [TestCase("DT_FuncRotating", 3)]
    [TestCase("DT_AmmoPack", 2)]
    public void Angles_SentAsThreeNumbers_AreOneRotation(string table, int sent)
    {
        float[] angles = [10f, 200f, 30f];
        EntityStateTable packs = new(EntityBaselines.None);
        packs.Apply(Entity(5, EntityUpdateType.Enter,
            [.. Enumerable.Range(0, sent).Select(axis => Property(table, $"m_angRotation[{axis}]", PropertyValue.FromFloat(angles[axis])))]));

        packs.TryGet(5, out EntityState? pack).ShouldBeTrue();
        pack.Angles().ShouldBe((10f, 200f, sent > 2 ? 30f : 0f));
    }

    /// <summary>A later packet names only the number that changed, and the others stand.</summary>
    [Test]
    public void Angles_WhenOneOfThreeNumbersChanges_KeepsTheOthers()
    {
        EntityStateTable packs = new(EntityBaselines.None);
        packs.Apply(Entity(5, EntityUpdateType.Enter,
            Property("DT_AmmoPack", "m_angRotation[0]", PropertyValue.FromFloat(10f)),
            Property("DT_AmmoPack", "m_angRotation[1]", PropertyValue.FromFloat(200f)),
            Property("DT_AmmoPack", "m_angRotation[2]", PropertyValue.FromFloat(30f))));
        packs.Apply(Entity(5, EntityUpdateType.Delta, Property("DT_AmmoPack", "m_angRotation[1]", PropertyValue.FromFloat(210f))));

        packs.TryGet(5, out EntityState? pack).ShouldBeTrue();
        pack.Angles().ShouldBe((10f, 210f, 30f));
    }

    [Test]
    public void EntityState_TheLaunchEra_SendsOriginAsOneVector()
    {
        // An era change, found by this accumulator producing zero positioned players on the 2007
        // demo while every later demo worked. At protocol 11 m_vecOrigin is a full three-component
        // vector; by 2013 Valve had split it into a two-component XY plus a separate scalar
        // m_vecOrigin[2], so that Z can delta independently of the horizontal position.
        //
        // A reader that knows only the modern shape finds no origin at all on a launch-era demo -
        // not a wrong position, no position - which is why this was invisible until players were
        // counted rather than spot-checked.
        EntityStateTable table = new(EntityBaselines.None);
        table.Apply(Entity(1, EntityUpdateType.Enter,
            Property("DT_TFLocalPlayerExclusive", "m_vecOrigin",
                PropertyValue.FromVector(-1343.862f, -6527.691f, -287.969f))));

        table.TryGet(1, out EntityState? state).ShouldBeTrue();
        state.Origin().ShouldBe((-1343.862f, -6527.691f, -287.969f));
    }

    [Test]
    public void EntityState_ANonPlayerEntity_PositionsFromTheBaseEntityTable()
    {
        // Players are the special case, not the rule. Everything else - projectiles, buildings,
        // ammo packs - sends its position through DT_BaseEntity, and a viewer that drew only
        // players would be ignoring most of what moves.
        EntityStateTable table = new(EntityBaselines.None);
        table.Apply(Entity(40, EntityUpdateType.Enter,
            Property("DT_BaseEntity", "m_vecOrigin",
                PropertyValue.FromVector(-992f, -5537.5f, -358.438f))));

        table.TryGet(40, out EntityState? state).ShouldBeTrue();
        state.Origin().ShouldBe((-992f, -5537.5f, -358.438f));
    }

    [Test]
    public void EntityState_AnEntityWithNoOrigin_HasNoPosition()
    {
        // Absence has to be representable. (0,0,0) is a real place on every map, so returning it
        // for "not known" puts unpositioned entities in the middle of the world and calls it
        // data.
        EntityStateTable table = new(EntityBaselines.None);
        table.Apply(Entity(9, EntityUpdateType.Enter,
            Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(125))));

        table.TryGet(9, out EntityState? state).ShouldBeTrue();
        state.Origin().ShouldBeNull();
    }

    [Test]
    public void EntityState_TheClassName_IsCarriedWithTheEntity()
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(212, PlayerClass);
        table.Apply(Entity(1, EntityUpdateType.Enter,
            Property("DT_BasePlayer", "m_iHealth", PropertyValue.FromInt(125))));

        table.TryGet(1, out EntityState? state).ShouldBeTrue();
        state.ClassName.ShouldBe(PlayerClass);

        // An unmapped class id is reported as unknown rather than guessed at or thrown on: a
        // demo whose datatables were not read still has usable entity indices.
        table.Apply(Entity(2, EntityUpdateType.Enter, classId: 999));
        table.TryGet(2, out EntityState? unknown).ShouldBeTrue();
        unknown.ClassName.ShouldBeNull();
    }

    [Test]
    public void OfClass_AcrossEnterReplaceDeleteAndRename_TracksTheLiveOccupants()
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, "CA");
        table.SetClassName(2, "CB");

        table.Apply(Entity(10, EntityUpdateType.Enter, classId: 1));
        table.Apply(Entity(11, EntityUpdateType.Enter, classId: 1));
        table.Apply(Entity(12, EntityUpdateType.Enter, classId: 2));
        table.OfClass("CA").Select(e => e.EntityIndex).Order().ShouldBe([10, 11]);

        // A new serial in slot 11 is a new occupant of another class.
        table.Apply(new DecodedEntity(11, 2, SerialNumber: 7, EntityUpdateType.Enter, []));
        table.OfClass("CA").Select(e => e.EntityIndex).ShouldBe([10]);
        table.OfClass("CB").Select(e => e.EntityIndex).Order().ShouldBe([11, 12]);

        table.Apply(Entity(12, EntityUpdateType.Delete, classId: 2));
        table.OfClass("CB").Select(e => e.EntityIndex).ShouldBe([11]);

        // A class named after its entities arrived still finds them, and loses its old name.
        table.Apply(Entity(13, EntityUpdateType.Enter, classId: 3));
        table.OfClass("CC").ShouldBeEmpty();
        table.SetClassName(3, "CC");
        table.OfClass("CC").Select(e => e.EntityIndex).ShouldBe([13]);
        table.SetClassName(3, "CD");
        (table.OfClass("CC").Count(), table.OfClass("CD").Count()).ShouldBe((0, 1));

        // Two classes of one name are one answer, past the first when it holds nobody.
        table.SetClassName(4, "CD");
        table.Apply(Entity(14, EntityUpdateType.Enter, classId: 4));
        table.OfClass("CD").Select(e => e.EntityIndex).ShouldBe([13, 14]);
        table.OfClass("CD").Count().ShouldBe(2);
        table.OfClass("CD").FirstOrDefault().ShouldNotBeNull().EntityIndex.ShouldBe(13);
        table.OfClass("never").Count().ShouldBe(0);
        table.Apply(Entity(13, EntityUpdateType.Delete, classId: 3));
        table.OfClass("CD").FirstOrDefault().ShouldNotBeNull().EntityIndex.ShouldBe(14);
        (table.OfClass("CD").Any(), table.OfClass("CC").Any(), table.OfClass("never").Any()).ShouldBe((true, false, false));
    }

    /// <summary>
    /// Behind a join a handle has the second recording's serial (B1294), so it names what stands in its slot until that enters anew; before one, and after that, its serial counts.
    /// One found to be another thing has no serial, and the second such in a slot is another thing again.
    /// </summary>
    [Test]
    public void Resolve_AHandleOfTheSecondRecording_NamesItsSlotUntilThatEntersAnew()
    {
        const int Slot = 30, Theirs = (9 << EntityState.EdictBitCount) | Slot;
        EntityStateTable table = new(EntityBaselines.None);
        table.Apply(Entity(Slot, EntityUpdateType.Enter, classId: 3));
        table.Resolve(Theirs).ShouldBeNull("one recording");

        table.TablesReplaced();
        table.Resolve(Theirs).ShouldBe(Slot);

        table.Apply(new DecodedEntity(Slot, 4, SerialNumber: 0, EntityUpdateType.Enter, []));
        table.Apply(new DecodedEntity(Slot, 5, SerialNumber: 0, EntityUpdateType.Enter, []));
        table.All.ShouldHaveSingleItem().ClassId.ShouldBe(5);
        table.Resolve(Theirs).ShouldBe(Slot);

        table.Apply(new DecodedEntity(Slot, 5, SerialNumber: 8, EntityUpdateType.Enter, []));
        table.Resolve(Theirs).ShouldBeNull("entered anew, with another serial");
    }

    private static DecodedEntity Entity(
        int index, EntityUpdateType update, params DecodedProperty[] properties) =>
        new(index, ClassId: 212, SerialNumber: 1, update, properties);

    private static DecodedEntity Entity(int index, EntityUpdateType update, int classId) =>
        new(index, classId, SerialNumber: 1, update, []);

    private static DecodedProperty Property(string table, string name, PropertyValue value) =>
        new(0, new FlatProperty(
                new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0),
                table,
                null),
            value);
}
