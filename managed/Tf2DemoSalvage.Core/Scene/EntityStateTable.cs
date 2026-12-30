using System.Collections.Generic;
using System.Linq;
using System.Diagnostics.CodeAnalysis;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// Accumulates entity snapshots into the current state of the world.
/// </summary>
/// <remarks>
/// Deliberately separate from <see cref="EntityDecoder"/>. That class answers "what did this
/// snapshot say", which is a question about bits; this one answers "what is true now", which is a
/// question about the sum of every snapshot so far. Keeping them apart is what lets the decoder
/// stay stateless per message while the viewer gets a world to draw.
/// </remarks>
public sealed class EntityStateTable
{
    private readonly Dictionary<int, EntityState> _entities = [];
    private readonly Dictionary<int, string> _classNames = [];

    // Live entities by class id, and class ids by name: `OfClass` without a walk of every entity.
    // The host asks it dozens of times per packet, and the walk was 57 of z1800's 77 s build.
    // The client does the same thing with direct pointers (`g_TF_PR`, `TFGameRules()`).
    private readonly Dictionary<int, Dictionary<int, EntityState>> _byClass = [];
    private readonly Dictionary<string, List<int>> _classIds = new(System.StringComparer.Ordinal);
    private readonly IEntityBaselines _baselines;

    /// <summary>Creates an accumulator that reads entities against their class baselines.</summary>
    /// <param name="baselines">
    /// Resolves an entity's full state from what its snapshot said. Pass the
    /// <see cref="EntityDecoder"/> that produced the snapshots, or
    /// <see cref="EntityBaselines.None"/> when there is no schema to resolve against.
    /// </param>
    /// <exception cref="System.ArgumentNullException"><paramref name="baselines"/> is null.</exception>
    public EntityStateTable(IEntityBaselines baselines)
    {
        System.ArgumentNullException.ThrowIfNull(baselines);

        _baselines = baselines;
    }

    /// <summary>The table of a demo, which knows what TF2 of its time numbered otherwise.</summary>
    /// <param name="baselines">As the constructor's.</param>
    /// <param name="schema">Its schema.</param>
    /// <param name="protocol">Its network protocol.</param>
    internal static EntityStateTable Of(IEntityBaselines baselines, DemoSchema schema, int protocol) => new(baselines)
    {
        HasOldObjectNumbers = ObjectNumbers.AreOld(schema),
        HealedCondition = ConditionNumbers.HealedOf(schema),
        HasOldObserverModes = ObserverModes.AreOld(schema),
        Weapons = WeaponNumbers.Of(schema, protocol),
    };

    /// <summary>Whether the demo has the old numbers of what an engineer builds (<see cref="ObjectNumbers.AreOld"/>).</summary>
    public bool HasOldObjectNumbers { get; init; }

    /// <summary>The demo's number of `TF_COND_HEALTH_BUFF` (<see cref="ConditionNumbers.HealedOf"/>, B1301).</summary>
    public int HealedCondition { get; init; } = ConditionNumbers.Healed;

    /// <summary>Whether in the demo an observer who roams has mode 6 (<see cref="ObserverModes.AreOld"/>, B1301).</summary>
    public bool HasOldObserverModes { get; init; }

    /// <summary>The demo's numbers of weapons (B1300).</summary>
    public WeaponNumbers Weapons { get; init; } = WeaponNumbers.Todays;

    /// <summary>Dereferences an entity handle, checking its serial as the engine does.</summary>
    /// <param name="handle">The handle as the wire carried it, or <c>null</c> when absent.</param>
    /// <returns>The entity's slot, or <c>null</c> when the handle names nothing live.</returns>
    /// <remarks>
    /// **A handle is an index AND a serial, and dropping the serial is not a simplification**
    /// (B231). <c>RecvProxy_IntToEHandle</c> (<c>client/recvproxy.cpp:80</c>) keeps both —
    /// <c>pEHandle-&gt;Init( iEntity, iSerialNum )</c> — and dereferencing one compares the serial
    /// against the slot's current occupant. That comparison is the whole point: entity slots are
    /// reused, so a handle taken before a slot changed hands must resolve to NOTHING rather than to
    /// whoever moved in.
    ///
    /// **Masking alone resolves a dangling handle to a real, existing, different entity**, which is
    /// silent and plausible. Measured on `cp_fulgur`: a spawn resupply locker was composed onto
    /// entity 434 — a door — because its parent handle pointed at a slot that had been reused, and
    /// the locker then appeared thousands of units from where it belongs.
    ///
    /// The invalid sentinel is tested BEFORE the mask, for the reason
    /// <see cref="EntityState.Slot"/> records: it is 21 bits of ones and its low 11 mask to 2047, a
    /// perfectly ordinary-looking slot.
    ///
    /// **On the table rather than on <see cref="EntityState"/>**, because resolving needs the slot's
    /// CURRENT occupant and an entity cannot see its neighbours. That is the same split the engine
    /// has: the handle is a value, and `cl_entitylist` is what turns it into an entity.
    /// </remarks>
    public int? Resolve(int? handle)
    {
        if (EntityState.Slot(handle) is not { } slot || handle is not { } raw)
        {
            return null;
        }

        // Absent, and a slot nothing occupies, are the same answer: nothing to point at.
        return _entities.TryGetValue(slot, out EntityState? occupant)
            && (occupant.SerialNumber == raw >> EntityState.EdictBitCount || _withoutSerial?.Contains(slot) == true)
                ? slot
                : null;
    }

    /// <summary>
    /// The entities held as one recording went over into another, until they enter anew: the second's handles have serials of its own, which its lost beginning
    /// gave out (B1294, above Valve). Null for a demo of one recording.
    /// </summary>
    private HashSet<int>? _withoutSerial;

    /// <summary>Says that another block of string tables came: <see cref="EntityDecoder.TablesReplaced"/>.</summary>
    public void TablesReplaced()
    {
        if (_entities.Count > 0)
        {
            _withoutSerial = [.. _entities.Keys];
        }
    }

    /// <summary>
    /// Moved by every update and class name the table takes, and by nothing else: a read of several entities at one count
    /// answers the same, so its answer may be handed out again while the count holds.
    /// </summary>
    internal long Edits { get; private set; }

    /// <summary>Names a networked class, so accumulated entities can report it.</summary>
    /// <param name="classId">The id entity snapshots carry.</param>
    /// <param name="className">The server class name, e.g. <c>CTFPlayer</c>.</param>
    public void SetClassName(int classId, string className)
    {
        Edits++;

        if (_classNames.TryGetValue(classId, out string? previous))
        {
            _classIds[previous].Remove(classId);
        }

        _classNames[classId] = className;

        if (!_classIds.TryGetValue(className, out List<int>? ids))
        {
            _classIds[className] = ids = [];
        }

        ids.Add(classId);

        foreach (EntityState state in _entities.Values.Where(state => state.ClassId == classId))
        {
            state.ClassName = className;
        }
    }

    /// <summary>The tick of the packet being applied.</summary>
    /// <remarks>
    /// **Ambient rather than a parameter, which is what the engine does too** (B273).
    /// <c>m_flSimulationTime</c> carries <c>SPROP_ENCODED_AGAINST_TICKCOUNT</c> — eight bits of
    /// offset from a base derived from the packet's own tick — so it cannot be decoded without
    /// knowing when it arrived, and this table retains properties across packets by design.
    /// <c>RecvProxy_SimulationTime</c> reads <c>gpGlobals->tickcount</c> the same way rather than
    /// being handed it.
    ///
    /// Zero is a legitimate starting value and means the base is zero, which is right for a caller
    /// that has not started reading a demo.
    /// </remarks>
    public int PacketTick { get; set; }

    /// <summary>
    /// The first <c>net_Tick</c>'s demo-minus-server offset: the ONE offset every tick-encoded time is carried by (B880
    /// review 10, <see cref="ClientClock"/>), or null before one (stamps on the server's axis).
    /// </summary>
    /// <remarks>The first <c>net_Tick</c>, not the first entity packet (B880 review 11): until then the engine's
    /// <c>clientTick + simTicksThisFrame − 1</c> is 0, which <c>SetServerTick</c> slams on, so that packet sets it.</remarks>
    public int? StampOffset => Clock.FirstOffset;

    /// <summary>The engine's playback clock against the demo's, run at every <c>net_Tick</c> (<see cref="NoteNetTick"/>).</summary>
    public ClientClock Clock { get; } = new();

    /// <summary>The playback tick each command is read on (<see cref="ReadAt"/>).</summary>
    private readonly ReadTicks _reads = new();

    /// <summary>A packet read, whatever it carries: where a later signon applies from (<see cref="ReadAt"/>).</summary>
    /// <param name="demoTick">Its tick.</param>
    /// <remarks>A packet's <c>net_Tick</c> notes it too, so a walker reading only <c>net_Tick</c>s agrees on every
    /// recording a server wrote, each of whose packets carries one.</remarks>
    public void NotePacket(int demoTick)
    {
        _reads.NotePacket(demoTick);
        Packets++;
    }

    /// <summary>How many packets have been read (<see cref="NotePacket"/>): what <see cref="EntityState.UpdatedInPacket"/> counts.</summary>
    public int Packets { get; private set; }

    /// <summary>Whether a full <c>PacketEntities</c> has been read: signon state 6, and `m_nDeltaTick` set.</summary>
    public bool SignonFull => _reads.SignonFull;

    /// <summary>
    /// Whether the engine drops a snapshot unread: a delta while no full one has been read (B880 review 14, item 7).
    /// </summary>
    /// <param name="snapshot">The snapshot, before it is decoded.</param>
    /// <returns>True for a delta before signon state 6.</returns>
    /// <remarks>
    /// `CClientState::ProcessPacketEntities` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1801faf60</c>) returns true
    /// for a delta while `m_nDeltaTick` (+0x1a8) is −1, before `CL_ProcessPacketEntities` (<c>0x180089550</c>) parses it;
    /// `CBaseClientState::ProcessPacketEntities` (<c>0x18006ac80</c>) sets `m_nDeltaTick` to the server tick only after a
    /// full packet (or a delta once it is set), and moves signon state 5 to 6 on that full packet. So until the first full
    /// snapshot nothing is applied and nothing is decoded.
    ///
    /// **A full snapshot asked about is signon state 6**, as the same engine call sets it: a walker that hands only its clock
    /// messages to <see cref="NoteClock"/> still reaches FULL here, rather than dropping every delta after it.
    /// </remarks>
    public bool Drops(Net.PacketEntitiesMessage snapshot)
    {
        System.ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.IsFullSnapshot)
        {
            _reads.NoteFullSnapshot();
        }

        return snapshot.IsDelta && !_reads.SignonFull;
    }

    /// <summary>
    /// The demo tick a command's messages apply at: a packet's own, or 0 through the first full update; a signon's before
    /// every packet (<see cref="int.MinValue"/>), or the tick after the last packet read. The rule and its evidence:
    /// <see cref="ReadTicks.ReadAt"/>.
    /// </summary>
    /// <param name="type">The command carrying the messages.</param>
    /// <param name="demoTick">Its block tick.</param>
    /// <returns>The tick.</returns>
    public int ReadAt(DemoCommandType type, int demoTick) => _reads.ReadAt(type, demoTick);

    /// <summary>A command's stamp: a signon's block tick, otherwise <see cref="ReadAt"/> (<see cref="ReadTicks.StampAt"/>).</summary>
    /// <param name="type">The command.</param>
    /// <param name="demoTick">Its block tick.</param>
    /// <returns>The stamp.</returns>
    public int StampAt(DemoCommandType type, int demoTick) => _reads.StampAt(type, demoTick);

    /// <summary>A <c>net_Tick</c> read: the server tick for what follows, and the clock it sets.</summary>
    /// <param name="serverTick">The tick the message carries.</param>
    /// <param name="type">The command carrying it.</param>
    /// <param name="demoTick">That command's block tick; a signon's is placed by <see cref="ReadAt"/>.</param>
    /// <remarks>
    /// **Once per message, where it is read** (B880 review 11): <c>CClientState::ProcessTick</c> runs
    /// <c>SetServerTick</c> for every <c>net_Tick</c>, so a packet with no entities, or an empty entity list, moves the
    /// clock as surely as one that updates a thousand.
    /// </remarks>
    public void NoteNetTick(int serverTick, DemoCommandType type, int demoTick)
    {
        StartsPacket(type, demoTick);
        PacketTick = serverTick;
        Clock.Note(ReadAt(type, demoTick), serverTick);
    }

    /// <summary>
    /// One snapshot applied: <see cref="WithFullPacketReleases"/>, then <see cref="Apply(DecodedEntity, bool)"/>
    /// each in order (B880 review 12b, item 7) — the route every walker shares, in one place (B880
    /// review 13, item 3). Then a delete for each slot of the packet's deletion list that holds one: `ReadDeletions` runs once
    /// the entities are read, before any `PostDataUpdate`, and an empty slot is passed over (engine.dll x64 `0x1800a3620`,
    /// `CL_DeleteDLLEntity` `0x1800880b0`; B997). It is how a slot the server freed and gave to an entity it does not send is ended.
    /// </summary>
    /// <param name="decoded">What the snapshot listed, in wire order.</param>
    /// <param name="removed">The snapshot's deletion list, <see cref="EntityDecoder.RemovedEntities"/>, read as the result is walked: before the next decode.</param>
    /// <param name="isDelta">Whether the snapshot was a delta.</param>
    /// <returns>
    /// The entities applied, refused ones left out, with any releases. **Lazy**: each is applied as the enumeration reaches
    /// it, so a caller observing the table per entity sees it as that entity left it — a release's delete before the
    /// `Enter` that follows it in the same slot.
    /// </returns>
    public IEnumerable<DecodedEntity> ApplySnapshot(IReadOnlyList<DecodedEntity> decoded, IReadOnlyList<int> removed, bool isDelta) =>
        WithFullPacketReleases(decoded, isDelta)
            .Concat(removed.Where(_entities.ContainsKey).Select(index => Release(_entities[index])))
            .Where(entity => Apply(entity, inFullPacket: !isDelta));

    /// <summary>A <c>svc_SetPause</c> read: the client tick holds while the server is paused (<see cref="ClientClock.Pause"/>).</summary>
    /// <param name="paused">The message's <c>m_bPaused</c>.</param>
    /// <param name="type">The command carrying it.</param>
    /// <param name="demoTick">That command's block tick; a signon's is placed by <see cref="ReadAt"/>.</param>
    public void NotePause(bool paused, DemoCommandType type, int demoTick)
    {
        StartsPacket(type, demoTick);
        Clock.Pause(ReadAt(type, demoTick), paused);
    }

    /// <summary>
    /// A clock message of a packet not yet noted starts it (B880 review 14, item 6): ONE first-frame latch per packet, set
    /// before its messages as `CDemoPlayer::ReadPacket` (<c>0x1800741e0</c>) decides — never again mid-packet, where a full
    /// <c>PacketEntities</c> already read would flip it.
    /// </summary>
    // ponytail: a packet is told from the last by its demo tick, so a walker that never calls NotePacket reads a second
    // packet at the same tick with the first's latch; the host calls NotePacket at every packet's start.
    private void StartsPacket(DemoCommandType type, int demoTick)
    {
        if (type == DemoCommandType.Packet && demoTick != _reads.LastPacketTick)
        {
            NotePacket(demoTick);
        }
    }

    /// <summary>
    /// The clock's messages in one route (B880 review 12c, item 1): a <c>net_Tick</c> (<see cref="NoteNetTick"/>) or a
    /// <c>svc_SetPause</c> (<see cref="NotePause"/>), so no walker advances the client clock while ignoring a pause.
    /// </summary>
    /// <param name="message">Any message read.</param>
    /// <param name="type">The command carrying it.</param>
    /// <param name="demoTick">That command's block tick.</param>
    /// <returns>Whether the message was one of the two, and so consumed.</returns>
    public bool NoteClock(Net.INetMessage message, DemoCommandType type, int demoTick)
    {
        switch (message)
        {
            case Net.NetTickMessage netTick:
                NoteNetTick(netTick.Tick, type, demoTick);
                return true;

            case Net.SetPauseMessage pause:
                NotePause(pause.Paused, type, demoTick);
                return true;

            // Signon state 6 (`ReadAt`); not consumed, the snapshot is still the caller's to apply.
            case Net.PacketEntitiesMessage { IsFullSnapshot: true }:
                _reads.NoteFullSnapshot();
                return false;

            default:
                return false;
        }
    }

    /// <summary>
    /// A snapshot's entities as the engine applies them: on a full packet, a delete first for every entity it omits; on
    /// any packet, a delete just before an <c>Enter</c> that <see cref="Apply(DecodedEntity, bool)"/> will refuse over a
    /// held entity (B880 review 10).
    /// </summary>
    /// <param name="decoded">What the snapshot listed, in wire order.</param>
    /// <param name="isDelta">Whether the snapshot was a delta.</param>
    /// <returns><paramref name="decoded"/> itself for a delta refusing nothing held; for a full packet a <see cref="EntityUpdateType.Delete"/> per held
    /// entity the packet does not list, ascending, then <paramref name="decoded"/>.</returns>
    /// <remarks>
    /// **A full packet destroys every client entity and recreates what it lists** (B880 review 9, B877 half 1):
    /// <c>IClientNetworkable::SetDestroyedOnRecreateEntities</c> (<c>iclientnetworkable.h:99-101</c>), and a full packet
    /// carries no removal list (<c>EntityDecoder.Decode</c> reads removals only on a delta), so an entity it omits is
    /// gone without being named. Kept, it was a REUSED object: the next same-serial <c>Enter</c> in a delta packet kept
    /// its properties (B880's re-entry rule) where the engine's object is new — zeroed, its parity null. Released as a
    /// delete through the same path, so the table, the dormancy record and the tracks end it as they end any delete.
    /// Before the listed entities, as the engine destroys all before it recreates any.
    /// </remarks>
    /// <exception cref="System.ArgumentNullException"><paramref name="decoded"/> is null.</exception>
    public IReadOnlyList<DecodedEntity> WithFullPacketReleases(IReadOnlyList<DecodedEntity> decoded, bool isDelta)
    {
        System.ArgumentNullException.ThrowIfNull(decoded);

        // **A refused `Enter` releases what the slot held** (B880 review 10): `Apply` drops it, so its observers end it as a
        // delete, just before the refused `Enter` (which they skip). "Held" is as the packet leaves it up to that `Enter`
        // (B880 review 11, GLM): a wire `Delete` or a full packet's release earlier in the list has already ended it, so it is
        // not released twice.
        if (isDelta && !decoded.Any(entity =>
            entity.UpdateType == EntityUpdateType.Enter && _entities.ContainsKey(entity.EntityIndex) && _baselines.LacksBuffer(entity)))
        {
            return decoded;
        }

        HashSet<int> listed = isDelta ? [] : [.. decoded.Select(entity => entity.EntityIndex)];
        List<DecodedEntity> applied = isDelta ? [] : [.. _entities.Values
            .Where(held => !listed.Contains(held.EntityIndex))
            .OrderBy(held => held.EntityIndex)
            .Select(Release)];
        HashSet<int> ended = [];

        foreach (DecodedEntity entity in decoded)
        {
            if (entity.UpdateType == EntityUpdateType.Delete)
            {
                ended.Add(entity.EntityIndex);
            }
            else if (entity.UpdateType == EntityUpdateType.Enter && _entities.TryGetValue(entity.EntityIndex, out EntityState? held) &&
                _baselines.LacksBuffer(entity) && ended.Add(entity.EntityIndex))
            {
                applied.Add(Release(held));
            }

            applied.Add(entity);
        }

        return applied;
    }

    private static DecodedEntity Release(EntityState held) =>
        new(held.EntityIndex, held.ClassId, held.SerialNumber, EntityUpdateType.Delete, []);

    /// <summary>Applies one snapshot's view of an entity.</summary>
    /// <param name="entity">The entity as a snapshot described it.</param>
    /// <exception cref="System.ArgumentNullException"><paramref name="entity"/> is null.</exception>
    /// <returns>Whether the update was applied; false for one refused (<see cref="Apply(DecodedEntity, bool)"/>).</returns>
    public bool Apply(DecodedEntity entity) => Apply(entity, inFullPacket: false);

    /// <summary>Applies one snapshot's view of an entity, saying whether the snapshot was a full (non-delta) packet.</summary>
    /// <param name="entity">The entity as a snapshot described it.</param>
    /// <param name="inFullPacket">
    /// The packet is not a delta: the engine destroys every client entity and recreates what it lists
    /// (`IClientNetworkable::SetDestroyedOnRecreateEntities`, `iclientnetworkable.h:99-101`), so each `Enter` in it is
    /// `DATA_UPDATE_CREATED` (B871 review 3).
    /// </param>
    /// <returns>
    /// Whether the update was applied: false for an <c>Enter</c> refused for want of a buffer, and for any later update of
    /// that index until an <c>Enter</c> lands — the caller's observers skip it, as nothing of it exists.
    /// </returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="entity"/> is null.</exception>
    public bool Apply(DecodedEntity entity, bool inFullPacket)
    {
        System.ArgumentNullException.ThrowIfNull(entity);
        Edits++;

        // **An `Enter` with no buffer is refused, as the engine refuses it** (B880 review 9, Sonnet): `CL_CopyNewEntity`
        // ends in a fatal `Error( "CL_CopyNewEntity: GetClassBaseline(%d) failed." )` (engine.dll x64 PE stamp
        // `0x6AC41507`, `FUN_180088f40`) and plays nothing more. Decode must be total here (decode-must-be-total), so the
        // viewer refuses the ENTITY, not the recording: nothing is created or kept from it, and each loss is logged through
        // `DecodeLog.Lost` (B880 review 10 deleted a counter nothing in production read, D180) — never decoded from the wire
        // alone, which no engine ever drew. Above Valve, listed in `docs/ABOVE-VALVE.md`. Measured 0 on every recording
        // read (review 8: 0 of 29,440 on `tf2-2026-pub-pov-clean`, 0 of 9,723 on `z1800`).
        //
        // **Refused WHOLE** (B880 review 10, Fable, Sonnet): an object held in the slot is dropped — the engine would never
        // reach a later frame with it — and every later update of the index is refused until an `Enter` lands, as
        // `CL_CopyExistingEntity: missing client entity %d.` creates nothing from a delta. Kept, a refused new serial
        // left the old occupant drawn, and the next delta rebuilt an entity from the wire alone.
        if (_baselines.LacksBuffer(entity))
        {
            Remove(entity.EntityIndex);
            _refused.Add(entity.EntityIndex);
            Tf2DemoSalvage.Core.Diagnostics.DecodeLog.Lost(
                "entities",
                string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"CL_CopyNewEntity: GetClassBaseline({entity.ClassId}) failed; entity {entity.EntityIndex} refused at server tick {PacketTick}."));
            return false;
        }

        if (entity.UpdateType == EntityUpdateType.Enter)
        {
            _refused.Remove(entity.EntityIndex);
        }
        else if (_refused.Contains(entity.EntityIndex))
        {
            // **A delete does not end the refusal** (B880 review 11, GLM): the engine has no client entity there either way,
            // and a delta after the delete still finds none (`CL_CopyExistingEntity: missing client entity`). Only an
            // `Enter` creates one. A full packet that omits the index leaves it as empty, so the refusal survives that too.
            return false;
        }

        if (entity.UpdateType == EntityUpdateType.Delete)
        {
            Remove(entity.EntityIndex);
            return true;
        }

        // **Only an Enter states a serial number.** It travels with an entity's creation and
        // nowhere else, so EntityDecoder passes zero for a Delta because there is nothing on the
        // wire to read. Comparing that zero against the stored serial makes every delta look like
        // a new occupant, and the table then throws away everything it has accumulated.
        //
        // The symptom was a demo showing team colours the moment it opened and losing them as soon
        // as it was scrubbed: position survives because deltas usually resend an origin, and team
        // does not because it is sent once and never again. Found by the owner scrubbing, not by
        // the suite - the existing test for this hands its delta the same serial as its enter,
        // which is a value the decoder never produces, so correct and broken agreed on it.
        bool statesSerial = entity.UpdateType == EntityUpdateType.Enter;
        bool created = false;

        // One the decoder found out to be another thing has no serial to state, and says so by 0.
        if (statesSerial && _withoutSerial is { } without)
        {
            _ = entity.SerialNumber == 0 ? without.Add(entity.EntityIndex) : without.Remove(entity.EntityIndex);
        }

        // The class as well: two such, one after the other in one slot, have the same serial.
        if (!_entities.TryGetValue(entity.EntityIndex, out EntityState? state) ||
            (statesSerial && (state.SerialNumber != entity.SerialNumber || state.ClassId != entity.ClassId)))
        {
            created = true;

            if (state is not null)
            {
                _byClass[state.ClassId].Remove(state.EntityIndex);
            }

            // A different serial number in the same slot is a different entity. Merging into the
            // old one leaves the newcomer holding whichever properties it has not happened to
            // resend - a player who is on the previous occupant's team until they next change it,
            // which is a wrong answer that looks entirely reasonable.
            state = new EntityState(
                entity.EntityIndex,
                entity.ClassId,
                entity.SerialNumber,
                _classNames.GetValueOrDefault(entity.ClassId))
            {
                HasOldObjectNumbers = HasOldObjectNumbers,
                HealedCondition = HealedCondition,
                HasOldObserverModes = HasOldObserverModes,
            };

            _entities[entity.EntityIndex] = state;

            if (!_byClass.TryGetValue(state.ClassId, out Dictionary<int, EntityState>? members))
            {
                _byClass[state.ClassId] = members = [];
            }

            members[state.EntityIndex] = state;
        }

        // Leave is not Delete: the entity has left the potentially-visible set and still exists,
        // so its properties stay and only its visibility changes.
        state.IsVisible = entity.UpdateType != EntityUpdateType.Leave;

        // **Whether this update made the entity** — the engine's `DATA_UPDATE_CREATED` (B871): an `Enter` into an empty slot
        // or with a new serial, and every `Enter` of a full packet, since the engine recreates all entities on one
        // (`iclientnetworkable.h:99-101`). A re-entry of the same serial in a delta packet, and a delta for a slot the table
        // never saw (the engine's "missing client entity"), are not. The properties of a restated entity are rebuilt below as
        // a recreation's would be (`Forget`); what a full packet omits, and a track's own memory, are kept — B877.
        state.JustCreated = statesSerial && (created || inFullPacket);

        // **`PreDataUpdate`'s copy of the interpolation parity, before this update's values land** (B880 review 4):
        // `m_ubOldInterpolationFrame = m_ubInterpolationFrame` (`c_baseentity.cpp:2198`), on every data update and only on
        // one — a `Leave` runs no `PreDataUpdate`. Here because every update passes here; a consumer that skips an entity
        // on some packets cannot then miss the change. Before `Forget`, so a full packet's restatement compares against
        // the value held. **Null on every object the engine makes NEW** (B880 review 7): a new slot or serial, and a
        // full packet's same-serial `Enter`, which the engine recreates as a zeroed allocation (B877) — its first sighting
        // is not a toggle (B346). Otherwise the held value; a re-entry keeps it unless its buffer restates it (below).
        if (entity.UpdateType != EntityUpdateType.Leave)
        {
            state.OldNoInterpolationParity = created || state.JustCreated ? null : state.HeldNoInterpolationParity;

            // The packet whose `PostDataUpdate` this is (D283 group F): a `Leave` runs none.
            state.UpdatedInPacket = Packets;
        }

        // **The entity's state, not the snapshot's bits, and the two differ on every Enter.** An
        // entity entering the visible set is a delta against its class's instance baseline and
        // omits everything equal to it, so `entity.Properties` is what the wire carried rather
        // than what the entity is. The engine merges the baseline in CL_CopyNewEntity before the
        // entity exists at all; this table skipped that step and accumulated the difference.
        //
        // For most entities the difference is nothing visible: a player sends an origin, a health
        // and a team every time, so the baseline adds only values that arrive again seconds later.
        // For an entity whose whole state IS its baseline the difference is everything - a fog
        // controller enters once at tick 1 with fifteen properties, none of them on the wire, and
        // is never mentioned again. It reached this table with its class name and nothing else,
        // on every demo in the corpus, and stayed that way for the life of the file (B132).
        // **Only for an entity being CREATED, which is what the paragraph above actually
        // describes** (B231). `CL_CopyNewEntity` runs "before the entity exists at all" — and an
        // entity re-entering the potentially visible set already exists. Merging the baseline on
        // every `Enter` overwrote everything it had accumulated with class defaults.
        //
        // Measured on `cp_fulgur`, one spawn-door prop across the whole recording:
        //
        //     tick  9781: Enter, serial 91, 11 properties, moveparent 1587610
        //     tick  9860: Leave
        //     tick 14180: Enter, serial 91,  0 properties
        //     tick 14635: Leave
        //     tick 15059: Enter, serial 91,  0 properties
        //
        // Same serial, so the same entity, so `created` is false above and the state was rightly
        // kept — and then the baseline put `moveparent` back to its no-parent default and the gate
        // came off its door. The owner described it exactly: *"the things are showing up at tick 0,
        // but immedietly dissapearing when you hit play"*.
        //
        // **An `Enter` carrying ZERO properties is unreadable any other way.** As "rebuild from
        // baseline" it would mean the server discarding everything it knows about a live, unchanged
        // entity; as "this is visible again, nothing has changed" it is what a delta-compressed
        // protocol should send.
        //
        // **This is not a door bug.** Every entity that leaves and re-enters the PVS was losing
        // team, skin, parent, render mode and anything else sent once — which on a point-of-view
        // recording is most of the map, repeatedly.
        // **Every Enter decodes from a BASELINE, and a baseline is a starting point rather than an
        // overlay** (B245). The engine keeps three paths and `engine.dll` still carries their names:
        // `CL_CopyNewEntity: GetClassBaseline(%d) failed.` for an entity entering the visible set,
        // `CL_CopyExistingEntity: missing client entity %d.` for an ordinary delta, and
        // `CL_PreserveExistingEntity` for one that did not change. Only the middle one is a delta
        // against what the client already holds.
        //
        // **What the baseline and the update both omit: kept on a re-entry, the default on a new object** (B880
        // review 7, B895; this paragraph said "an Enter forgets first" until then, which was half right). Read in the
        // installed engine.dll (x64, PE stamp `0x6AC41507`): `CL_CopyNewEntity` (`FUN_180088f40`) keeps the slot's
        // object when the serial matches and decodes the chosen baseline and the wire INTO it with `RecvTable_Decode`
        // (`FUN_18018b740`), which writes only the property indices its buffer names — no zeroing pass. A field neither
        // names keeps the object's value. And baselines do omit fields: on `z1800`, 94 of 109 class baselines leave at
        // least one flattened property unstated (`m_flCycle`, `m_flAnimTime`, `m_PredictableID` — the ones a send proxy
        // withholds), so 96 of 118 re-entries leave one unstated. So a same-serial re-entry in a delta packet keeps
        // every property; a new object, or a full packet's restatement (recreated, B877), starts empty.
        //
        // **No exception for a buffer "this reader does not hold"** (B880 review 8; review 7 forgot there, B896). That
        // premise came from the `reentry-fields` probe walking packets and signons and skipping the `dem_stringtables`
        // block, which this project has read since B452: through the full route (`DemoStringTables.MessagesOf`,
        // `BaselineBuilder.Route`) `tf2-2026-pub-pov-clean` holds 107 class baselines, `CTFBonesaw`'s among them, and not
        // one of its 29,440 `Enter`s finds no buffer. B245's bonesaw re-enters with `m_iState 1` STATED by its baseline
        // (8317, 10901: carried, not active), so keeping is the engine's answer there as everywhere. The engine itself has
        // no such branch: a missing class baseline is a fatal `Error` (`FUN_1800696d0`), not a forget.
        //
        // **`Interp_RestoreToLastNetworked` needs no step here** (B880 review 8, the cavecrew reviewer): the engine's
        // `PreDataUpdate` for a kept object (`c_baseentity.cpp:2164-2167`) first puts back the last NETWORKED values of its
        // interpolated variables, which its per-frame interpolation had overwritten with blended ones. This table never
        // writes a blended value into an entity — interpolation happens on the client's entities — so what it holds is
        // already the last networked value, and the copy of the old parity above runs against exactly what the engine's
        // does. A forget, the only reset, runs after that copy and only for a new object, whose old parity is null.
        //
        // **The paragraphs above are B231 and they were RIGHT about what they measured.** Rebuilding
        // a door from the CLASS baseline does take the gate off its door — `CDynamicProp`'s
        // baseline declares `moveparent = 2097151`, which is `0x1FFFFF`, the invalid-handle
        // sentinel. What has changed since is that `EffectiveProperties` prefers the entity's OWN
        // stored baseline and falls back to the class one only when the snapshot named no slot for
        // it, so the door is described against itself and keeps its parent.
        IReadOnlyList<DecodedProperty> properties = entity.Properties;

        // An `Enter` therefore writes every field, which is why `EntityState.AnimationSentBy` answers "everything" for one
        // (B876 reviews 1-2): the baseline read here is what the unpack writes over the restore.
        if (entity.UpdateType == EntityUpdateType.Enter)
        {
            properties = _baselines.EffectiveProperties(entity);

            if (state.JustCreated)
            {
                state.Forget();
            }
        }

        // A decoded list hands over its key and value without building the property and its definition (D217 step 4).
        // Which tick-encoded times the update wrote is noted by `EntityState.Set` (B880 review 8; B876 review 2's rule).
        for (int index = 0; properties is DecodedProperties decoded && index < decoded.Count; index++)
        {
            state.Set(decoded.KeyAt(index), decoded.ValueAt(index));
        }

        foreach (DecodedProperty property in properties is DecodedProperties ? [] : properties)
        {
            // **Element-scoped properties key by PATH, because their flat name collides by
            // construction** (B234). Every element of a `SendPropUtlVectorDataTable` references the
            // same sub-table, so twenty attributes flatten to one `Table.Prop` name and the last
            // write wins — 50,447 properties in one demo sharing two keys, nineteen twentieths of
            // them silently discarded. The path — `…m_AttributeList.m_Attributes.001.m_iRawValue32`
            // — is the identity the wire actually has.
            //
            // Everything else keeps the flat key, deliberately: every accessor in this file's
            // consumers spells `DT_Table.m_Prop`, and no non-element key collides.
            state.Set(PropertyKeys.Of(property.Definition), property.Value);
        }

        // **After the loop and before anything can read it**, which is where the engine's receive
        // proxy sits. A tick-encoded offset that survives into the next packet is a number about
        // the wrong base, and this is the only moment the right one is in hand.
        state.NoteTickEncodedTimes(PacketTick);
        return true;
    }

    /// <summary>Indices whose <c>Enter</c> was refused and which no <c>Enter</c> has landed in since.</summary>
    private readonly HashSet<int> _refused = [];

    private void Remove(int entityIndex)
    {
        if (_entities.Remove(entityIndex, out EntityState? deleted))
        {
            _byClass[deleted.ClassId].Remove(deleted.EntityIndex);
        }
    }

    /// <summary>
    /// The properties an `Enter` writes into its entity: its baseline — its own, else its class's — overlaid by its wire,
    /// as <see cref="Apply(DecodedEntity, bool)"/> decodes it (B873 review 5, item 7).
    /// </summary>
    /// <param name="entity">An entering entity.</param>
    /// <returns>The effective properties; a field neither names is not among them.</returns>
    public IReadOnlyList<DecodedProperty> Received(DecodedEntity entity) => _baselines.EffectiveProperties(entity);

    /// <summary>Looks up an entity's accumulated state.</summary>
    /// <param name="entityIndex">Slot in the entity table.</param>
    /// <param name="state">The state, when the slot is occupied.</param>
    /// <returns>Whether an entity occupies that slot.</returns>
    public bool TryGet(int entityIndex, [NotNullWhen(true)] out EntityState? state) =>
        _entities.TryGetValue(entityIndex, out state);

    /// <summary>Every entity currently held, in no particular order.</summary>
    public IEnumerable<EntityState> All => _entities.Values;

    /// <summary>Every entity of one class.</summary>
    /// <param name="className">Server class name to match exactly.</param>
    /// <returns>Matching entities.</returns>
    public ClassMembers OfClass(string className) => new(_classIds.GetValueOrDefault(className), _byClass);
}
