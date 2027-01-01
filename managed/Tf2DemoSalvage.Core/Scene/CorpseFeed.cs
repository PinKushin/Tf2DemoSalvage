using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>An entity that may hang off a player, as a corpse's gear is walked (`CreateBoneAttachmentsFromWearables`).</summary>
/// <param name="EntityIndex">Its entity index.</param>
/// <param name="AttachedTo">The entity its move parent resolves to, or null.</param>
/// <param name="BoneMerged">Whether it rides its parent's skeleton.</param>
/// <param name="OfDisguise">`m_bDisguiseWearable`.</param>
/// <param name="ModelPath">Its model, empty for none.</param>
/// <param name="ClassName">Its network class.</param>
/// <param name="ItemDefinitionIndex">Its econ item definition, or null.</param>
/// <param name="Vision">What its <c>ValidateModelIndex</c> chooses among (<see cref="ClientEntity.Vision"/>), or null.</param>
internal readonly record struct PlayerChild(
    int EntityIndex, int? AttachedTo, bool BoneMerged, bool OfDisguise, string ModelPath, string ClassName, int? ItemDefinitionIndex,
    VisionModels? Vision = null)
{
    /// <summary>
    /// An entity as the corpse's build finds it, on both paths (D283 group F round 6): its parent resolved now, against the
    /// slots as they stand (`GetMoveParent`), a merge by its flag or its class, and a wearable's model and vision choices by
    /// the track's route (<see cref="TfWeaponModels.WornModel"/>), which the drawn scene resolves with the playback side's
    /// flags (B873).
    /// </summary>
    /// <param name="table">The entity table.</param>
    /// <param name="state">The entity.</param>
    /// <param name="creationModel">`m_nWorldModelIndex`, its creating update's wire model; null for none kept.</param>
    /// <param name="wearable">Whether its class is a `CTFWearable`.</param>
    /// <param name="mergesItself">Whether its class bone-merges itself on the client (`CEconWearable::Spawn`).</param>
    /// <param name="precache">The model precache.</param>
    /// <param name="protocol">The demo's protocol.</param>
    /// <returns>The child.</returns>
    internal static PlayerChild Describe(
        EntityStateTable table, EntityState state, string? creationModel, bool wearable, bool mergesItself, ModelPrecache precache, int protocol)
    {
        string? wire = ClientReads.ModelFor(state, precache, protocol);
        (string? model, VisionModels? vision) = wearable
            ? TfWeaponModels.WornModel(state, wire, creationModel, precache, protocol, table)
            : (wire, null);

        return new PlayerChild(
            state.EntityIndex,
            table.Resolve(state.AttachmentHandle()),
            state.IsBoneMerged || mergesItself,
            state.OfDisguise(),
            model ?? string.Empty,
            state.ClassName ?? string.Empty,
            state.ItemDefinitionIndex(),
            vision);
    }
}

/// <summary>
/// What a dead player's gear was last validated with when his corpse copies it (`CreateBoneAttachmentsFromWearables`,
/// `c_tf_player.cpp:10169-10251`): the frame's packets, in the order their entities queued `OnDataChanged`s, and the frame
/// before's draw (D283 group F round 4). One per <see cref="CorpseFeed"/>.
/// </summary>
internal sealed class GearValidation
{
    /// <summary>The players the last frame drew holding `TF_COND_PARACHUTE_ACTIVE`.</summary>
    private readonly HashSet<int> _parachuting = [];

    /// <summary>The players `TF_COND_DISGUISED` as the last packet left them.</summary>
    private readonly HashSet<int> _disguised = [];

    /// <summary>
    /// Each player updated this frame: `m_bDisguised`, the condition before his first update of the frame, the one that queued
    /// his event and so ran `OnPreDataChanged` (`c_tf_player.cpp:4386`; `c_baseentity.cpp:2153-2157`).
    /// </summary>
    private readonly Dictionary<int, bool> _disguisedBefore = [];

    /// <summary>Each entity updated this frame, by the place its first update queued its event (`cdll_client_int.cpp:2020-2041`).</summary>
    private readonly Dictionary<int, int> _queued = [];

    /// <summary>The events queued this frame so far.</summary>
    private int _queuing;

    /// <summary>
    /// Each entity whose queued event this frame is `DATA_UPDATE_CREATED`, which "always overrides DATA_UPDATE_CHANGED"
    /// (`cdll_client_int.cpp:2028-2030`), as `ClientEntityList.DataChangeEventCreated` keeps it: a wearable's
    /// `m_nWorldModelIndex` is 0 until that event runs (`tf_item_wearable.cpp:796-806`).
    /// </summary>
    private readonly HashSet<int> _created = [];

    /// <summary>Each entity updated this frame whose owner is a player: whether he held the parachute after that update.</summary>
    private readonly Dictionary<int, bool> _packs = [];

    /// <summary>The packets read before this frame: an entity updated after them was validated by its `PostDataUpdate`.</summary>
    internal int PacketsBefore { get; private set; }

    /// <summary>A packet of the frame, applied to <paramref name="table"/>.</summary>
    /// <param name="applied">The packet's entities in wire order.</param>
    /// <param name="table">The entity table.</param>
    internal void Packet(IEnumerable<DecodedEntity> applied, EntityStateTable table)
    {
        _packetsRead = table.Packets;
        foreach (DecodedEntity entity in applied)
        {
            int index = entity.EntityIndex;

            // A released client object takes its queued event (`~C_BaseEntity`, `c_baseentity.cpp:986`) and its state with it,
            // and a new object made in the slot — a new serial or any `Enter` of a full packet (B877) — starts with
            // `m_bDisguised` false, having drawn nothing. Its first update is where both are forgotten. A `Delete` needs no
            // arm of its own: the table drops the slot (`EntityStateTable.Apply`), so whatever enters it next, in this frame or
            // a later one, is `JustCreated`. Until then nothing reads the slot: a corpse's children are entities parented to a player the table
            // holds, and a pack's parachute owner is its wearer, whose disconnect removes it (`TeamFortress_ClientDisconnected` →
            // `RemoveAllWeapons` → `RemoveWearable`, `tf_player.cpp:13344`, `:20556-20580`; `player.cpp:7594-7608`), so no pack
            // names a deleted one.
            if (table.TryGet(index, out EntityState? made) && made.JustCreated)
            {
                _queued.Remove(index);
                _created.Remove(index);
                _disguisedBefore.Remove(index);
                _packs.Remove(index);
                _disguised.Remove(index);
                _parachuting.Remove(index);
            }

            // A `Leave` or a `Delete` queues no event, as the frame's `frameChanged` keeps it.
            if (entity.UpdateType is not (EntityUpdateType.Enter or EntityUpdateType.Delta)
                || !table.TryGet(index, out EntityState? state))
            {
                continue;
            }

            // A running count, not the map's size: a released object's place is not given to the next one queued.
            if (_queued.TryAdd(index, _queuing))
            {
                _queuing++;
            }

            if (state.JustCreated)
            {
                _created.Add(index);
            }

            if (ClientReads.PlayerClass.Equals(state.ClassName, StringComparison.Ordinal))
            {
                _disguisedBefore.TryAdd(index, _disguised.Contains(index));
            }
            else if (TfWeaponModels.OwnerParachuting(state, table) is { } open)
            {
                _packs[entity.EntityIndex] = open;
            }
        }
    }

    /// <summary>A player as the packet just given to <see cref="Packet"/> left him: whether he is disguised now.</summary>
    /// <param name="player">The player.</param>
    internal void Player(EntityState player)
    {
        if (player.Conditions().Has(PlayerConditions.Disguised))
        {
            _disguised.Add(player.EntityIndex);
        }
        else
        {
            _disguised.Remove(player.EntityIndex);
        }
    }

    /// <summary>The frame's events have run: its draws validate every pack with the players as they stand.</summary>
    /// <param name="table">The entity table.</param>
    internal void EndFrame(EntityStateTable table)
    {
        foreach (EntityState player in table.OfClass(ClientReads.PlayerClass))
        {
            TfWeaponModels.NoteParachute(_parachuting, player);
        }

        _queued.Clear();
        _queuing = 0;
        _created.Clear();
        _disguisedBefore.Clear();
        _packs.Clear();

        // The frame's last packet, not the table's count now: a frame can end once the next tick's command is
        // already counted.
        PacketsBefore = _packetsRead;
    }

    /// <summary>The table's packet count at the last packet observed.</summary>
    private int _packetsRead;

    /// <summary>Whether an entity's queued event this frame is `DATA_UPDATE_CREATED`, so its `m_nWorldModelIndex` is still 0.</summary>
    /// <param name="entity">The entity's index.</param>
    /// <returns>Whether it is.</returns>
    internal bool CreatedThisFrame(int entity) => _created.Contains(entity);

    /// <summary>Whether <paramref name="first"/>'s event this frame runs before <paramref name="second"/>'s.</summary>
    /// <param name="first">An entity's index.</param>
    /// <param name="second">Another's.</param>
    /// <returns>Whether both queued and the first ahead.</returns>
    internal bool QueuedBefore(int first, int second) =>
        _queued.TryGetValue(first, out int firstAt) && _queued.TryGetValue(second, out int secondAt) && firstAt < secondAt;

    /// <summary>
    /// Whether the dead player's `OnDataChanged` validated every wearable again before his corpse's built: his disguise
    /// changed in the frame, either way (`m_bDisguised != InCond( TF_COND_DISGUISED )`, `UpdateWearables`,
    /// `c_tf_player.cpp:4591-4597`) — a death clears every condition (`tf_player.cpp:12764`), a feigned one may begin one —
    /// and his event queued before the corpse's.
    /// </summary>
    /// <param name="player">The dead player.</param>
    /// <param name="corpse">The corpse.</param>
    /// <param name="table">The entity table.</param>
    /// <returns>Whether his gear was validated with the frame's own render.</returns>
    internal bool Revalidates(int player, int corpse, EntityStateTable table) =>
        QueuedBefore(player, corpse)
        && _disguisedBefore.TryGetValue(player, out bool was)
        && table.TryGet(player, out EntityState? dead) && was != dead.Conditions().Has(PlayerConditions.Disguised);

    /// <summary>Whether an entity's last update was in this frame, so its `PostDataUpdate` validated it (`c_baseentity.cpp:2609`).</summary>
    /// <param name="wearing">The entity.</param>
    /// <returns>Whether it was.</returns>
    internal bool UpdatedThisFrame(EntityState wearing) => wearing.UpdatedInPacket > PacketsBefore;

    /// <summary>The parachute a pack's last validation saw: its own update's this frame, or the last frame's draw.</summary>
    /// <param name="pack">The pack's entity index.</param>
    /// <param name="vision">Its choices.</param>
    /// <param name="validatedNow">Whether it was validated this frame.</param>
    /// <param name="eventTime">Whether that validation was an `OnDataChanged`, reading the owner after every packet.</param>
    /// <param name="table">The entity table.</param>
    /// <returns>Whether the open pack was chosen.</returns>
    internal bool PackOpen(int pack, VisionModels vision, bool validatedNow, bool eventTime, EntityStateTable table)
    {
        if (!validatedNow)
        {
            return vision.ParachuteOwner is { } wearer && _parachuting.Contains(wearer);
        }

        return !eventTime && _packs.TryGetValue(pack, out bool open) ? open : TfWeaponModels.ParachuteActive(vision, table);
    }
}

/// <summary>
/// The corpses the host's entity list creates (D283 group F, finding 118): every `C_TFRagdoll` the received entities create,
/// built once by its queued `OnDataChanged( DATA_UPDATE_CREATED )` (`c_tf_player.cpp:1157-1266`) at the frame's
/// `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2194`), in creation order.
/// </summary>
/// <remarks>
/// A corpse is open (<see cref="Open"/>) while its entity is held and in the PVS: a dormant entity is not drawn, and one
/// that comes back is the same `C_TFRagdoll`. It is closed for good when its client object is released: a `Delete`, or a new
/// object made in its slot (`EntityState.JustCreated`: a new serial, or any `Enter` of a full packet, B877). One released
/// before its frame's events run is never built, as `~C_BaseEntity` clears its queued event (`c_baseentity.cpp:986`).
/// Closed corpses stay in the list, because a corpse's place in it is its drawn index (`RagdollProps`) and its gibs outlive
/// it. Its description is <see cref="ClientReads.DescribeCorpse"/>'s.
/// </remarks>
public sealed class CorpseFeed
{
    /// <summary>The last tick of a corpse whose entity is held and in the PVS.</summary>
    public const int Open = int.MaxValue;

    private readonly List<SceneRagdoll> _all = [];

    /// <summary>The place in <see cref="_all"/> of the corpse each slot holds now.</summary>
    private readonly Dictionary<int, int> _held = [];

    /// <summary>Each slot's corpse created this frame and not yet built: its serial, first tick and last.</summary>
    private readonly Dictionary<int, (int Serial, int FirstTick, int LastTick)> _created = [];

    /// <summary>This frame's corpses released before their event ran, which are never built.</summary>
    private readonly List<(int Key, int Serial, int FirstTick, int LastTick, bool Unbuilt)> _unbuilt = [];

    /// <summary>
    /// Each corpse created this frame, by slot and serial: its networked player as sent (`m_hPlayer`, resolved at the
    /// frame's data-change events, or `m_iPlayerIndex`) and `m_bFeignDeath`, for a placeholder if it is released before it
    /// is built.
    /// </summary>
    private readonly Dictionary<(int Index, int Serial), (int? Handle, int? PlayerIndex, bool Feign)> _madeAs = [];

    /// <summary>
    /// Each player's last held weapon while alive, for a corpse's bodygroups (B395): measured on
    /// `demostf-cp_process_f12-2026-08-07`, `m_hActiveWeapon` is readable at the death tick for only 15 of 204 corpses, and
    /// matches one of his own children 15 times of 15 — a dying player holds nothing, and the engine's `m_nBody` is copied off
    /// a player it tracked all along.
    /// </summary>
    private readonly Dictionary<int, int> _lastHeld = [];

    /// <summary>The serial of the player at each slot, to forget a slot's held weapon when another player takes it.</summary>
    private readonly Dictionary<int, int> _players = [];

    /// <summary>
    /// Every corpse created so far, built or released before its event ran (a placeholder ending before it begins), in
    /// creation order: `FirstTick`, then entity index, then the order the packets made them; and the pieces of each that blew up later
    /// (<see cref="SceneRagdoll.BlownFrom"/>), as it did.
    /// </summary>
    public IReadOnlyList<SceneRagdoll> All => _all;

    /// <summary>Whether the frame created a corpse, so its <see cref="DataChanged"/> builds or places one.</summary>
    internal bool Building => _created.Count + _unbuilt.Count > 0;

    /// <summary>A packet's received entities: each corpse created, left, returned or released, then each player's held weapon.</summary>
    /// <param name="applied">The packet's entities, as applied to <paramref name="table"/>, with any releases.</param>
    /// <param name="table">The entity table.</param>
    /// <param name="tick">The packet's tick.</param>
    internal void Observe(IReadOnlyList<DecodedEntity> applied, EntityStateTable table, int tick)
    {
        foreach (DecodedEntity entity in applied)
        {
            int index = entity.EntityIndex;

            // **A corpse ends when it is DELETED, not when it was last spoken about**: measured on
            // `serveme-627619-stv-2026-08-07`, 158 of 159 corpses receive exactly ONE update, everything `DT_TFRagdoll`
            // carries being a fact about the moment of death. **And the record leaves the slot with it**: left there, a later
            // delete at the index, of whatever took the slot next, moved the dead corpse's end on — on `z1800`, one removed at
            // 3610 by its player's next death (`UTIL_Remove`, `tf_player.cpp:15602`) ran to 12670.
            if (entity.UpdateType == EntityUpdateType.Delete)
            {
                Released(index, tick);
                continue;
            }

            if (!table.TryGet(index, out EntityState? state))
            {
                continue;
            }

            // **A slot is REUSED, so a new client object in it ends the corpse there** (B92): keying only by index collapsed
            // the two and undercounted a match's dead by more than half, 87 against the 299 `PARITY-AUDIT.md` #4 measured.
            // Ended at the tick before the successor's, so two never share an index in one frame.
            if (state.JustCreated)
            {
                Released(index, tick - 1);
            }

            if (!ClientReads.RagdollClass.Equals(state.ClassName, StringComparison.Ordinal))
            {
                continue;
            }

            // **Dormant at a `Leave`, back at anything else**: nothing dormant is drawn. One that re-enters spans the gap, which the
            // demo says nothing about. This was once put down to a SourceTV recording "almost never" deleting a ragdoll, 56 alive at
            // three quarters of a match; it deletes them in the packet's deletion list, which was not read (B997).
            int last = entity.UpdateType == EntityUpdateType.Leave ? tick : Open;
            if (state.JustCreated)
            {
                _created[index] = (state.SerialNumber, tick, last);
                _madeAs[(index, state.SerialNumber)] = (state.RagdollPlayerHandle(), state.RagdollPlayerIndex(), state.Ragdoll().FeignDeath);
            }
            else if (_created.TryGetValue(index, out (int Serial, int FirstTick, int LastTick) queued))
            {
                _created[index] = queued with { LastTick = last };
            }
            else if (_held.TryGetValue(index, out int at))
            {
                // The same `C_TFRagdoll`, not built again (`:1267-1274`).
                _all[at] = _all[at] with { LastTick = last };
            }
        }

        _gear.Packet(applied, table);

        // Each player's held weapon after the corpses, and his disguise
        // as the packet left it, in one walk.
        foreach (EntityState player in table.OfClass(ClientReads.PlayerClass))
        {
            _gear.Player(player);
            if (_players.TryGetValue(player.EntityIndex, out int serial) && serial != player.SerialNumber)
            {
                _lastHeld.Remove(player.EntityIndex);
            }

            _players[player.EntityIndex] = player.SerialNumber;
            if (table.Resolve(player.ActiveWeaponHandle()) is { } holding)
            {
                _lastHeld[player.EntityIndex] = holding;
            }
        }
    }

    /// <summary>
    /// The frame's `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2194`): each corpse created this frame is built, from
    /// the player as the client holds him after every packet of the frame (`CreateTFRagdoll`, `c_tf_player.cpp:681-930`).
    /// </summary>
    /// <param name="table">The entity table.</param>
    /// <param name="recorderSlot">The local player's slot.</param>
    /// <param name="child">An entity as a child of a player (<see cref="PlayerChild.Describe"/>); null when not <see cref="Building"/>.</param>
    /// <param name="renders">
    /// The host's flags, the render before this frame's and this frame's own, which a corpse's gear is baked with
    /// (<see cref="SceneRagdoll.GearVision"/>); null leaves them to the draw.
    /// </param>
    /// <param name="frameTick">The host frame's playback tick (<see cref="SceneRagdoll.BuiltTick"/>).</param>
    /// <param name="posed">A player as his last frame posed him (<see cref="SceneRagdoll.Died"/>).</param>
    /// <param name="fadeTime"><see cref="SceneRagdoll.FadeTime"/> of those built.</param>
    /// <param name="started">Where a player is drawn and how he moved (<see cref="SceneRagdoll.Stood"/>, <see cref="SceneRagdoll.Motion"/>).</param>
    /// <param name="halloween">What he is at Halloween (<see cref="SceneRagdoll.Zombie"/>, <see cref="SceneRagdoll.Bombinomicon"/>).</param>
    internal void DataChanged(
        EntityStateTable table,
        int? recorderSlot,
        Func<EntityState, PlayerChild>? child,
        ((int Vision, int WeaponVision) Before, (int Vision, int WeaponVision) Now)? renders = null,
        int? frameTick = null,
        Func<int, HostPlayerPose?>? posed = null,
        float fadeTime = SceneRagdoll.DefaultFadeTime,
        Func<int?, ((float X, float Y, float Z)? Stood, (float X, float Y, float Z) Motion)>? started = null,
        Func<int?, (bool Zombie, bool Bombinomicon)>? halloween = null)
    {
        // The caller names no child when there is nothing to build: most frames, which skip the build's closures.
        if (child is not null)
        {
            Build(table, recorderSlot, child, renders, frameTick, posed, fadeTime, started, halloween);
        }

        _created.Clear();
        _unbuilt.Clear();
        _madeAs.Clear();

        // The players as this frame's draws validate their packs, for the next frame's corpses (D283 group F).
        _gear.EndFrame(table);
    }

    private void Build(
        EntityStateTable table,
        int? recorderSlot,
        Func<EntityState, PlayerChild> child,
        ((int Vision, int WeaponVision) Before, (int Vision, int WeaponVision) Now)? renders,
        int? frameTick,
        Func<int, HostPlayerPose?>? posed,
        float fadeTime,
        Func<int?, ((float X, float Y, float Z)? Stood, (float X, float Y, float Z) Motion)>? started,
        Func<int?, (bool Zombie, bool Bombinomicon)>? halloween)
    {
        // Built in creation order, so each is appended in place (a frame's ticks follow the frames before); a slot's released
        // corpse before the one made in it after, the order being stable.
        IEnumerable<(int Key, int Serial, int FirstTick, int LastTick, bool Unbuilt)> made = _unbuilt
            .Concat(_created.Select(created =>
                (created.Key, created.Value.Serial, created.Value.FirstTick, created.Value.LastTick, Unbuilt: false)))
            .OrderBy(created => created.FirstTick)
            .ThenBy(created => created.Key);
        foreach ((int index, int serial, int first, int last, bool unbuilt) in made)
        {
            if (unbuilt || !table.TryGet(index, out EntityState? state) || state.SerialNumber != serial)
            {
                // Never built and never drawn: no class, and gone before it began. Kept so each later corpse keeps the place,
                // and so the drawn index (`RagdollProps`, D181). **But the death happened**: the server
                // killed the player, so his respawn purged his spawned gibs (`ClientPlayerRespawn`, `c_tf_player.cpp:7994`)
                // and a feign death left his handles, whether or not the client built the ragdoll. So it keeps the ragdoll's
                // own networked player and feign death, as its packet carried them, and every walk of a player's corpses
                // (`ObserverRagdolls`, `RagdollProps.Before`) finds it; it threw nothing, which is what it made. The player is
                // resolved here, as a built corpse's is (`CorpseOwner`): `m_hPlayer` is an `EHANDLE`, looked up when used, and
                // a built corpse uses it after every packet of the frame, so a player who arrives later in it is found.
                (int? handle, int? playerIndex, bool feign) = _madeAs.GetValueOrDefault((index, serial));
                int? player = ClientReads.CorpseOwner(handle, playerIndex, table);
                _all.Add(new SceneRagdoll(
                    index, serial, null, null, 0f, 0f, 0f, false, false, feign, false, first, first - 1, PlayerIndex: player, BuiltTick: frameTick));
                continue;
            }

            int? dead = ClientReads.CorpseOwner(state, table);
            IEnumerable<PlayerChild> children = table.All
                .Where(entity => dead is not null && table.Resolve(entity.AttachmentHandle()) == dead)
                .Select(child);
            _held[index] = _all.Count;
            SceneRagdoll built = ClientReads.DescribeCorpse(state, table, first, recorderSlot, _lastHeld, children, _gear, posed);
            (int Vision, int WeaponVision)? gearVision = null;
            if (renders is { } flags)
            {
                // The wearables' last validation: this frame's `UpdateWearables` for a revalidated spy, else the draw before.
                gearVision = built.GearRevalidated ? flags.Now : flags.Before;
            }

            ((float X, float Y, float Z)? Stood, (float X, float Y, float Z) Motion)? start = started?.Invoke(dead);
            (bool zombie, bool bombinomicon) = halloween?.Invoke(dead) ?? default;
            built = built.AtHalloween(zombie, bombinomicon) with
            {
                LastTick = last, GearVision = gearVision, BuiltTick = frameTick, FadeTime = fadeTime, Motion = start?.Motion, Stood = start?.Stood,
            };
            if (built.Fuse is { } fuse)
            {
                // A whole one that dissolves is given its time by its first think, which counts nothing off it (`:1404-1407`).
                _fuses.Add((_all.Count, fuse, Lit: !built.Dissolves || built.Gib));
            }

            _all.Add(built);
        }
    }

    /// <summary>Those that will blow up: their place in <see cref="_all"/>, and `m_flTimeToDissolve`.</summary>
    private readonly List<(int At, float Left, bool Lit)> _fuses = [];

    /// <summary>
    /// The end of `C_TFRagdoll::ClientThink` for a wearer of the Bombinomicon (`c_tf_player.cpp:1427-1492`, B1305): when his time is up
    /// `CreateTFGibs( true, true )` throws his pieces from where the player is, and the corpse is gone. The pieces are a corpse of their own in the
    /// list, so that whatever follows one blown up at once follows them.
    /// </summary>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <param name="tick">The frame's playback tick.</param>
    /// <param name="drawnAt">`pPlayer->GetRenderOrigin()`; null for one who is not there.</param>
    internal void Think(float frameTime, int tick, Func<int?, (float X, float Y, float Z)?> drawnAt)
    {
        int index = 0;

        while (index < _fuses.Count)
        {
            (int at, float left, bool lit) = _fuses[index];
            left -= lit ? frameTime : 0f;

            // One whose entity went first thinks no more, in this very tick too; one out of sight thinks on (`CClientThinkList::PerformThinkFunctions`).
            bool there = _held.TryGetValue(_all[at].EntityIndex, out int held) && held == at;

            if (there && left > 0f)
            {
                _fuses[index++] = (at, left, Lit: true);
                continue;
            }

            _fuses.RemoveAt(index);

            if (there)
            {
                BlowUp(at, tick, drawnAt);
            }
        }
    }

    private void BlowUp(int at, int tick, Func<int?, (float X, float Y, float Z)?> drawnAt)
    {
        SceneRagdoll whole = _all[at];
        (float x, float y, float z) = drawnAt(whole.PlayerIndex) ?? whole.Start;

        // What the demo says of the entity from now on is said of the pieces.
        _held[whole.EntityIndex] = _all.Count;
        _all.Add(whole with
        {
            X = x, Y = y, Z = z, Stood = null, Gib = true, FirstTick = tick, LastTick = Math.Max(whole.LastTick, tick), BuiltTick = tick, BlownFrom = at,
            Worn = null, Gear = null,
        });
        _all[at] = whole with { LastTick = Math.Min(whole.LastTick, tick - 1) };
    }

    /// <summary>What each dead player's gear was last validated with, by this host's frames.</summary>
    private readonly GearValidation _gear = new();

    /// <summary>The client object in a slot is released: a corpse not yet built never is; a built one ends.</summary>
    private void Released(int index, int end)
    {
        // `~C_BaseEntity` clears the queued `DATA_UPDATE_CREATED` (`c_baseentity.cpp:986`, `cdll_client_int.cpp:2044-2048`).
        if (_created.Remove(index, out (int Serial, int FirstTick, int LastTick) queued))
        {
            _unbuilt.Add((index, queued.Serial, queued.FirstTick, queued.FirstTick - 1, true));
        }

        if (_held.Remove(index, out int at))
        {
            // A dormant corpse keeps the tick it left on.
            _all[at] = _all[at] with { LastTick = Math.Min(_all[at].LastTick, end) };
        }
    }
}
