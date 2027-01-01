using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The model a TF weapon's client class sets on itself — `CTFWeaponBase::UpdateModelIndex` before its update's latch and
/// `C_BaseCombatWeapon::OnDataChanged` after it — and the client state those read that is not on the weapon (B873).
/// </summary>
/// <remarks>
/// **Held by the build, one per recording**, because four inputs outlive one update: each player's taunt item view, which
/// `C_TFPlayer::UpdateTauntItem` keeps (`c_tf_player.cpp:4899-4926`); each econ entity's attribute provision, which
/// `CAttributeManager::OnDataChanged` registers (`attribute_manager.cpp:146-160`); the local player's two vision flag sets,
/// which `UpdateLocalPlayerVisionFlags` computes once a frame (`cdll_util.cpp:94-104`, called at `cdll_client_int.cpp:2151`);
/// and the freeze cam's forced flags (`c_baseplayer.cpp:885-934`). Copied with the builder at a checkpoint (`StateCopy`).
///
/// **A packet runs in the engine's frame order** (B873 reviews 4-5): every entity decoded, then each one's
/// `PostDataUpdate` — <see cref="BeforeLatch"/> reads the others as the packet left them, and the flags the frame before
/// computed — then <see cref="UpdateVisionFlags"/>, then each one's `OnDataChanged` in entity order:
/// <see cref="PlayerChanged"/>, <see cref="DataChanged"/>, <see cref="AfterUpdate"/>. `OnRenderStart` runs
/// `UpdateLocalPlayerVisionFlags()` (`cdll_client_int.cpp:2151`) before `ProcessOnDataChangedEvents()` (`:2194`), and both
/// after the frame's packets' `PostDataUpdate`s (review 5, item 1).
///
/// **A model is a string here, as the build's tracks hold one**: a path, "" for the NULL pointer — index 0 or -1, which
/// `SetModelIndex` turns into no model alike — and null for an index of -1 where the caller must tell it from 0
/// (`CalcOverrideModelIndex`'s `!= -1` guard, `c_basecombatweapon.cpp:157-164`).
/// </remarks>
internal sealed class TfWeaponModels
{
    /// <summary>Each player's taunt item, by entity: what `UpdateTauntItem` last made of its two networked inputs.</summary>
    private readonly Dictionary<int, TauntItem> _taunts = [];

    /// <summary>
    /// The provision lists, client weapon states, opt-in caches and vision flags, as the build runs them once per tick for
    /// its own model choices (B873 review 12d): the same machine the playback side runs once per render; null without the
    /// install's facts. An item created in a packet provides nothing to its owner's hooks during that packet's
    /// `PostDataUpdate`s (`attribute_manager.cpp:140-160`): a builder created beside its owner's Gunslinger asks
    /// `wrench_builds_minisentry` of a list without it.
    /// </summary>
    internal VisionStep? Step { get; private set; }

    /// <summary>Each recorded entity's facts as last recorded, so only a change is recorded; cleared by a release.</summary>
    private readonly Dictionary<int, VisionEntity> _recorded = [];

    private bool? _recordedHoliday;

    private int? _recordedLocal;

    /// <summary>Packets recorded; a mark below is the count when it was made, so a release before a packet shares its mark.</summary>
    private int _packets;

    /// <summary>The mark at which each slot's object was last released: a handle naming it may have changed liveness.</summary>
    private readonly Dictionary<int, int> _arrivals = [];

    /// <summary>The mark at which each player last queued its `OnDataChanged` on the playback side.</summary>
    private readonly Dictionary<int, int> _playerQueued = [];

    /// <summary>
    /// A player's `OnDataChanged`, as far as the taunt item goes: `UpdateTauntItem` when `m_nActiveTauntSlot` or
    /// `m_iTauntItemDefIndex` differs from the update before (`c_tf_player.cpp:4392-4393`, `:4455-4458`), never on the
    /// creating update (the test sits in its `else`, `:4419-4430`).
    /// </summary>
    /// <param name="player">The player as this update left it.</param>
    /// <remarks>
    /// The constructor sets neither field, so a new player starts from the zeroed allocation (`c_baseentity.cpp:3835-3842`)
    /// with an invalid view. **No active slot** is `Init( m_iTauntItemDefIndex, … )` unless the definition is
    /// `INVALID_ITEM_DEF_INDEX` (`:4901-4910`) — 65535, which the wire never carries: "no taunt item" is -1 on it (measured:
    /// z1800 and a 2026 gullywash, B873 review 4, item 12), so the client's `int` compares unequal and `Init` runs, -1
    /// naming no definition and so no `TauntProp`. The `Invalidate()` branch is unreachable from a demo and not modelled
    /// (D180; review 5, item 10). **An active slot reads the player's `Inventory()`** —
    /// `GetCacheServerItemInLoadout` (`:4914-4920`), an inventory the client requests from the game coordinator by the
    /// player's SteamID (`UpdateInventory`, `:4133-4153`). This viewer has no game coordinator, and even a recorder
    /// rewatching his own demo would be answered with his loadout of TODAY, not the recording's. **The lookup is not
    /// null** (review 6, item 6, *read*; review 5 said it was): `Inventory()` is the member `&amp;m_Inventory`
    /// (`c_tf_player.h:842`), and an inventory with nothing from the coordinator answers a taunt slot with the invalidated
    /// default item (<see cref="BaseItemIsTheDefault"/>), which the view is set to — so a taunt by definition then one by
    /// slot leaves no taunt prop. For every player, the recorder included. A refused taunt (`HandleTauntCommand` sets the
    /// slot before `PlayTauntSceneFromItem` can return false, `tf_player.cpp:18268-18273`, `:17428`) changes the slot alone
    /// and reaches the same branch.
    /// </remarks>
    public void PlayerChanged(EntityState player)
    {
        int slot = player.Integer(ActiveTauntSlotProperty) ?? 0;
        int definition = player.Integer(TauntItemProperty) ?? 0;

        TauntItem previous = !player.JustCreated && _taunts.TryGetValue(player.EntityIndex, out TauntItem held) && held.Serial == player.SerialNumber
            ? held
            : new TauntItem(player.SerialNumber, 0, 0, null);

        int? view = previous.View;

        if (!player.JustCreated && (slot != previous.Slot || definition != previous.Definition))
        {
            if (slot == InvalidLoadoutPosition)
            {
                // `Init( m_iTauntItemDefIndex, AE_UNIQUE, 1 )`.
                view = definition;
            }
            else if (BaseItemIsTheDefault(player.PlayerClass() ?? 0, slot))
            {
                // `m_TauntEconItemView = *GetCacheServerItemInLoadout(…)`: the invalidated `m_pDefaultItem` (review 6, item 6).
                view = null;
            }
        }

        _taunts[player.EntityIndex] = new TauntItem(player.SerialNumber, slot, definition, view);
    }

    /// <summary>
    /// Whether `GetCacheServerItemInLoadout( iClass, iSlot )` answers the invalidated `m_pDefaultItem` for a player whose
    /// inventory holds nothing from the game coordinator (B873 review 6, item 6).
    /// </summary>
    /// <remarks>
    /// `tf_item_inventory.cpp:1473-1492`: NULL for a slot outside `[0, CLASS_LOADOUT_POSITION_COUNT)` or a class outside
    /// `[TF_FIRST_NORMAL_CLASS, TF_LAST_NORMAL_CLASS)`; otherwise the cached server loadout's item, which with no coordinator
    /// is `LOADOUT_SLOT_USE_BASE_ITEM` everywhere — `m_CachedServerLoadoutItems` is a copy of `m_LoadoutItems` (`:897-900`),
    /// which the constructor fills with it (`:858`) — so `GetBaseItemForClass`. That returns `m_pDefaultItem`, made
    /// `Invalidate()`d (`:241-242`), for every slot from `LOADOUT_POSITION_HEAD` on (`:705-706`) but the action slot, which
    /// may first find a stock spellbook, grappling hook or canteen (`:670-703`). A taunt slot — the only kind the server
    /// sets `m_nActiveTauntSlot` to — is past both. **Not modelled**: the action slot's stock items and a slot below the head,
    /// whose base item is a stock weapon; no server path sets the active taunt slot to either, and the view is then left as
    /// it was, as a NULL answer leaves it.
    /// </remarks>
    private static bool BaseItemIsTheDefault(int playerClass, int slot) =>
        playerClass is >= FirstNormalClass and < LastNormalClass
        && slot is >= LoadoutPositionHead and < ClassLoadoutPositionCount and not LoadoutPositionAction;

    /// <summary>
    /// One packet's inputs to <see cref="Step"/>, recorded for the playback side and applied to the build's own (B873 review
    /// 12d): the local slot, the holiday, then each entity's facts when they changed, then the local player's `PostDataUpdate`.
    /// </summary>
    /// <param name="decoded">The packet's entities, applied to the table.</param>
    /// <param name="context">The recording as the packet left it.</param>
    /// <param name="tfWeapons">The classes that are a `CTFWeaponBase`.</param>
    /// <param name="combatWeapons">The classes that declare `m_iState`.</param>
    /// <remarks>
    /// **By name, whichever table declares the parity** (review 6, item 1): an item's is `DT_AttributeContainer`
    /// (`attribute_manager.cpp:62-74`), a player's is keyed `DT_AttributeManager` — *measured*, z1800's trace: 771
    /// `DT_AttributeContainer.m_hOuter` on wearables and weapons, 33 `DT_AttributeManager` on `CTFPlayer`. **Not gated on a
    /// stated definition** (review 6, item 10): the stock Bat is definition 0, which a zeroed baseline never states.
    /// </remarks>
    public void Packet(IReadOnlyList<DecodedEntity> decoded, in WeaponContext context, HashSet<int> tfWeapons, HashSet<int> combatWeapons)
    {
        UseFacts(context.Facts);
        int local = context.RecorderSlot is { } recorder ? recorder + 1 : -1;

        if (_recordedLocal != local)
        {
            _recordedLocal = local;
            Record(new VisionInput(VisionInputKind.LocalSlot, local));
        }

        // `TFGameRules()->IsHolidayActive(…)`: no game rules, no holiday (`c_tf_player.cpp:8092-8095`).
        bool holiday = GameRules(context.Entities) is not null
            && context.Facts.HalloweenOrFullMoon(context.ServerConVar, MapHolidayType(context.Entities));

        if (_recordedHoliday != holiday)
        {
            _recordedHoliday = holiday;
            Record(new VisionInput(VisionInputKind.Holiday, On: holiday));
        }

        foreach (DecodedEntity entity in decoded)
        {
            if (entity.UpdateType is not (EntityUpdateType.Enter or EntityUpdateType.Delta)
                || !context.Entities.TryGet(entity.EntityIndex, out EntityState? state))
            {
                continue;
            }

            bool player = IsPlayer(state);
            bool tfWeapon = tfWeapons.Contains(state.ClassId);
            int? parity = state.Integer(player ? PlayerParityProperty : ContainerParityProperty);

            // An entity with no attribute container and no weapon state never reaches an `OnDataChanged` this step reads.
            if (!player && !tfWeapon && parity is null && !combatWeapons.Contains(state.ClassId))
            {
                continue;
            }

            VisionEntity facts = new(
                state.EntityIndex,
                state.SerialNumber,
                player,
                parity ?? 0,
                tfWeapon,
                state.OfDisguise(),
                tfWeapon && ProvidesOnActive(state, context),
                state.Integer(OwnerEntityProperty),
                state.WeaponOwnerHandle(),
                state.WeaponState(),
                player
                    ? new AttributeSource(null, null, state.EconAttributes(EconAttributeList.Local))
                    : new AttributeSource(state.ItemDefinitionIndex() ?? 0, EconWireOf(state), null),
                player ? state.ActiveWeaponHandle() : null,
                player && (state.Integer(OnTargetProperty) ?? 0) != 0,
                player ? state.MyWeapons() : [],
                player ? state.Team() ?? 0 : 0,
                player && state.ObserverMode() == ObserverModes.FreezeCam,
                player ? state.ObserverTargetHandle() : null,
                state.ClassName == "CTFPowerupBottle" ? state.Integer("DT_TFPowerupBottle.m_bActive") is > 0 : null);

            if (!_recorded.TryGetValue(facts.Slot, out VisionEntity last) || !last.Equals(facts))
            {
                _recorded[facts.Slot] = facts;
                Record(new VisionInput(VisionInputKind.Entity, facts.Slot, facts));

                if (player)
                {
                    _playerQueued[facts.Slot] = _packets;
                }
            }
            else if (player && ActiveWeaponMayHaveChanged(facts))
            {
                // **Every entity in the packet gets its `OnDataChanged`** (`PostDataUpdate` queues it): unchanged facts
                // still run `C_TFPlayer::OnDataChanged`'s active-weapon block (`c_tf_player.cpp:4843-4866`), which sees
                // `m_hActiveWeapon` resolve once its weapon has arrived, or stop resolving once it has gone, and runs
                // `UpdateClientData()` (B873 review 13b, item 3). Recorded only then: otherwise the block compares equal
                // and the queue is all it would add.
                _playerQueued[facts.Slot] = _packets;
                Record(new VisionInput(VisionInputKind.Updated, facts.Slot));
            }
        }

        Step?.EndPacket();
        _packets++;
    }

    /// <summary>
    /// Whether an unchanged player's active weapon handle may resolve differently from his last queued `OnDataChanged`:
    /// its slot's object was released since — a delete, or a new object, which the packet's apply releases before this packet's
    /// facts are read.
    /// </summary>
    private bool ActiveWeaponMayHaveChanged(in VisionEntity player) =>
        EntityState.Slot(player.ActiveWeapon) is { } weapon
        && _arrivals.TryGetValue(weapon, out int at)
        && at > _playerQueued.GetValueOrDefault(player.Slot, -1);

    /// <summary>One input, applied to the step.</summary>
    private void Record(in VisionInput input) => Step?.Apply(input);

    /// <summary>
    /// A player's `m_Providers` as his attribute manager holds them, in the list's own order: what his hooks visit after
    /// his own list (`CAttributeContainerPlayer`, `attribute_manager.cpp`).
    /// </summary>
    /// <param name="player">The player's entity index.</param>
    /// <returns>The providers' entity indices; empty before any joined.</returns>
    public IReadOnlyList<int> Providers(int player) => Step?.Providers(player) ?? [];

    /// <summary>Starts the step once the install's facts are known.</summary>
    /// <param name="facts">The install's facts.</param>
    public void UseFacts(IModelFacts facts) => Step ??= new VisionStep(facts);

    /// <summary>One entity's `OnDataChanged`, as far as attribute provision goes (<see cref="VisionStep.DataChanged"/>).</summary>
    /// <param name="slot">The entity.</param>
    public void DataChanged(int slot) => Step?.DataChanged(slot);

    /// <summary>The frame's `OnDataChanged`s are done.</summary>
    public void DataChangedDone() => Step?.ClearChanged();

    /// <summary>
    /// A received `m_iState` is written at the receive, before any `OnDataChanged` (B873 review 6, item 9). **Received,
    /// not entered** (review 7, S1; B895): a PVS re-entry keeps what its buffer omits, so only a new object — a creation,
    /// which a full packet's every `Enter` is — or an update carrying the field replaces the client's own state. Only a
    /// class that declares `m_iState` (`DT_BaseCombatWeapon`) can receive it (review 8, item 1c).
    /// </summary>
    /// <param name="decoded">The packet's entities.</param>
    /// <param name="entities">The table as the packet left it.</param>
    /// <param name="combatWeapons">The classes that declare `m_iState`.</param>
    public void StatesReceived(IReadOnlyList<DecodedEntity> decoded, EntityStateTable entities, HashSet<int> combatWeapons)
    {
        foreach (DecodedEntity entity in decoded)
        {
            if (!combatWeapons.Contains(entity.ClassId))
            {
                continue;
            }

            bool created = entity.UpdateType is EntityUpdateType.Enter
                && entities.TryGet(entity.EntityIndex, out EntityState? entered) && entered.JustCreated;

            // A re-entry receives its baseline overlaid by its wire (`RecordProp`'s rule, B880).
            IReadOnlyList<DecodedProperty> received = entity.UpdateType is EntityUpdateType.Enter && !created
                ? entities.Received(entity)
                : entity.Properties;

            if (created || Carries(received, ClientReads.CombatWeaponTable, "m_iState"))
            {
                WeaponStateReceived(entity.EntityIndex);
            }
        }
    }

    /// <summary>Whether an update received a property — a receive, whatever its value.</summary>
    /// <param name="received">The properties received.</param>
    /// <param name="table">The declaring table.</param>
    /// <param name="property">The property.</param>
    /// <returns>Whether it was received.</returns>
    internal static bool Carries(IReadOnlyList<DecodedProperty> received, string table, string property)
    {
        foreach (DecodedProperty carried in received)
        {
            if (string.Equals(carried.Definition.Property.Name, property, StringComparison.Ordinal) &&
                string.Equals(carried.Definition.OwnerTable, table, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A weapon's received `m_iState` replaces the client's own (review 6, item 9).</summary>
    /// <param name="weapon">The weapon's slot.</param>
    public void WeaponStateReceived(int weapon) => Record(new VisionInput(VisionInputKind.StateReceived, weapon));

    /// <summary>`CALL_ATTRIB_HOOK_INT( iProvideMode, provide_on_active )` is 1.</summary>
    private static bool ProvidesOnActive(EntityState weapon, in WeaponContext context) =>
        (int)MathF.Round(
            context.Facts.AttributeHook(ProvideOnActive, 0f, [new AttributeSource(weapon.ItemDefinitionIndex(), EconWireOf(weapon), null)]),
            MidpointRounding.ToEven) == 1;

    /// <summary>The classes whose `ValidateModelIndex` first sets `m_nModelIndex = GetWorldModelIndex()`: wearables, ammo packs.</summary>
    public HashSet<int> TranslatesEachDraw { get; } = [];

    /// <summary>The `CTFWearable` classes of <see cref="TranslatesEachDraw"/>, whose `GetWorldModelIndex` has the parachute branch.</summary>
    public HashSet<int> Wearables { get; } = [];

    /// <summary>Each client object's `m_nWorldModelIndex`: the wire's model at its creating update, with its serial.</summary>
    private readonly Dictionary<int, (int Serial, string? Model)> _creationModels = [];

    /// <summary>
    /// `m_nWorldModelIndex = m_nModelIndex` in the creating `OnDataChanged` (`tf_item_wearable.cpp:800-805`,
    /// `c_tf_ammo_pack.cpp:72-91`), kept per client object — **not on the track** (B873 review 7, item 7): a creating
    /// update with no parent or origin returns before its track records anything, and the engine's object still has it.
    /// </summary>
    /// <param name="state">The entity as this update left it.</param>
    /// <param name="wireModel">The wire's `m_nModelIndex` model this update.</param>
    /// <returns>The creation model; null for an object created before anything was kept.</returns>
    public string? CreationModel(EntityState state, string? wireModel)
    {
        if (state.JustCreated)
        {
            _creationModels[state.EntityIndex] = (state.SerialNumber, wireModel);
            return wireModel;
        }

        return CreatedModel(state);
    }

    /// <summary>The creation model <see cref="CreationModel"/> kept for this client object, without noting one.</summary>
    /// <param name="state">The entity.</param>
    /// <returns>The model; null for none kept.</returns>
    public string? CreatedModel(EntityState state) =>
        _creationModels.TryGetValue(state.EntityIndex, out (int Serial, string? Model) created) && created.Serial == state.SerialNumber
            ? created.Model
            : null;

    /// <summary>`g_nLocalPlayerVisionFlagsWeaponsCheck` as the last frame computed it.</summary>
    public int WeaponVisionFlags => Step?.WeaponVision ?? 0;

    /// <summary>How many times `AddProvider` ran.</summary>
    public int ProvisionsAdded => Step?.ProvisionsAdded ?? 0;

    /// <summary>How many times an item's parity changed and `ReapplyProvision` ran for it (`attribute_manager.cpp:146-160`).</summary>
    public int ParityReapplications => Step?.ParityReapplications ?? 0;

    /// <summary>
    /// The client object in a slot is released — a delete, or a new object made in its place: a new serial, or every
    /// `Enter` of a full packet (B877). Called as the packet is applied, before any `PostDataUpdate` (review 5, item 3).
    /// </summary>
    /// <param name="entityIndex">The slot.</param>
    /// <remarks>
    /// `CEconEntity::UpdateOnRemove` sets no owner and runs `ReapplyProvision()` (`econ_entity.cpp:274-280`), which takes the
    /// item out of its providee's list; a released player's own `m_Providers` goes with it. *Read* (review 6, item 10):
    /// `C_BaseEntity::Release` calls `UpdateOnRemove()` before `delete this` (`c_baseentity.cpp:1253-1270`).
    /// </remarks>
    public void Released(int entityIndex)
    {
        _creationModels.Remove(entityIndex);
        _recorded.Remove(entityIndex);
        _arrivals[entityIndex] = _packets;
        Record(new VisionInput(VisionInputKind.Released, entityIndex));
    }

    /// <summary>
    /// A full (non-delta) packet: the engine destroys every client entity and recreates only what the packet lists
    /// (`IClientNetworkable::SetDestroyedOnRecreateEntities`, `iclientnetworkable.h:99-101`), so every econ entity's
    /// `UpdateOnRemove` takes its provision with it and every player's `m_Providers` goes (B873 review 6, item 8). The
    /// decoder emits no `Delete` for an entity a full packet omits (`EntityDecoder.Decode` reads removals only from a delta),
    /// so <see cref="Released"/> alone reached only the listed ones.
    /// </summary>
    public void ReleasedAll()
    {
        _creationModels.Clear();
        _recorded.Clear();

        // The local player is recreated too, so his `m_bWasFreezeFraming` and `m_nForceVisionFilterFlags` start from the
        // constructor's false and 0 (review 7, item 7; `c_baseplayer.cpp:885-935`), and every player's attribute manager
        // goes with its cache (review 9, item 6; review 10, item 4).
        Record(new VisionInput(VisionInputKind.ReleasedAll));
    }

    /// <summary>
    /// `UpdateLocalPlayerVisionFlags` (`cdll_util.cpp:94-104`) as the build's own frame computes it, between its
    /// `PostDataUpdate`s and its `OnDataChanged`s (B873 review 5, item 1), for the model choices the build makes; the drawn
    /// frames' own are the playback side's (review 12d).
    /// </summary>
    /// <remarks>
    /// **The order is `OnRenderStart`'s** (`cdll_client_int.cpp:2135-2194`): `UpdateLocalPlayerVisionFlags()` at `:2151`,
    /// `ProcessOnDataChangedEvents()` at `:2194`, both after the frame's packets have run their `PostDataUpdate`s. The freeze
    /// cam's forced flags are set in the local player's `PostDataUpdate` (<see cref="VisionStep.EndPacket"/>) and reach a
    /// weapon only through this computation.
    ///
    /// **Computed every frame, whatever the precache holds** (review 4, item 6): `UpdateLocalPlayerVisionFlags` runs every
    /// frame, and a model the precache gains before the next packet is translated by the flags this frame computed. A
    /// SourceTV client's local player is its own spectator `CTFPlayer` (team 1), holding nothing: its flags are
    /// `tf_spectate_pyrovision`'s and the holiday's (`c_tf_player.cpp:8080-8095`).
    ///
    /// **A packet is a frame here** (review 4, item 9): the engine's `PostDataUpdate` runs per packet and `OnDataChanged`
    /// and this computation per frame (`iclientnetworkable.h:68-69`), and in demo playback one frame reads every packet whose
    /// tick the playback has reached — `CNetChan::ProcessPlayback` loops `CDemoPlayer::ReadPacket` until it answers NULL
    /// (`engine.dll` x64 PE stamp `0x6ac41507`, `0x1801d2870` and `0x1800741e0`, read 2026-11-27, corrected 2026-11-28,
    /// disassembly), up to 100
    /// while skipping. So it is one packet a frame exactly when the watcher's frame rate is at least the tick rate, the
    /// viewer's target; a slower frame, a timescale above 1 or a skip folds several into one — the watcher's frame timing,
    /// which the build cannot know (B882).
    /// </remarks>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision` as the render reads it (`:8080-8087`); the build's own reads none.</param>
    public void UpdateVisionFlags(bool spectatePyrovision = false)
    {
        // `g_nLocalPlayerVisionFlags = GetVisionFilterFlags( false )`; the weapons' check returns the forced flags first
        // (`if ( bWeaponsCheck && m_nForceVisionFilterFlags != 0 )`, `c_tf_player.cpp:8048-8051`), else the same flags. The
        // local player's hook result comes from his manager's cache while it stands (`attribute_manager.cpp:358-385`), so the
        // frame that reads a parity change still sees the old value; its `OnDataChanged` clears it (review 9, item 6).
        Step?.Render(spectatePyrovision);
        Step?.CommitRender();
    }

    /// <summary>`g_nLocalPlayerVisionFlags` as the last frame computed it: what `ValidateModelIndex` reads (review 5, item 5).</summary>
    public int VisionFlags => Step?.Vision ?? 0;

    /// <summary>
    /// `CTFWeaponBase::UpdateModelIndex` (`tf_weaponbase.cpp:3462-3484`): the model wanted before the latch.
    /// </summary>
    /// <param name="call">The weapon's update.</param>
    /// <returns>The model; null when nothing can name it, so the wire's stands.</returns>
    /// <remarks>
    /// **First person** takes `m_iViewModelIndex` (`:3468-3471`) — a builder's or sapper's creation override until a later
    /// update restates the field (<see cref="NoteViewModel"/>), else the wire's, 0 when never stated. **Otherwise**
    /// `GetWorldModelIndex()`, -1 and 0 alike the NULL pointer, since `SetModelIndex` has no -1 guard.
    /// </remarks>
    public string? BeforeLatch(ref WeaponCall call)
    {
        if (call.FirstPerson)
        {
            return call.Track.CreatedViewModel
                ?? call.Context.Precache.Path(ModelPrecache.Unpack(call.State.ViewModelIndex() ?? 0, call.Context.Protocol))
                ?? string.Empty;
        }

        return WorldModelIndex(ref call, call.State, call.Track, out string? model)
            ? model ?? string.Empty
            : null;
    }

    /// <summary>
    /// `C_BaseCombatWeapon::OnDataChanged`'s else branch (`c_basecombatweapon.cpp:134-164`): the model set after the whole
    /// of `PostDataUpdate`, or null for none.
    /// </summary>
    /// <param name="call">The weapon's update.</param>
    /// <returns>The model to set, "" for index 0; null when the branch sets nothing.</returns>
    /// <remarks>
    /// **`GetWorldModelIndex` runs whichever branch is taken** — `CTFWeaponBase::OnDataChanged`'s skin test asks it every
    /// update (`tf_weaponbase.cpp:3515`) — so the cache is computed even for the local player's own weapon in first person
    /// (review 2, item 3). The branch is skipped for that weapon (`:138-139`); otherwise `CalcOverrideModelIndex` is
    /// `GetWorldModelIndex()` (`:505-518`), set when it is not -1 and differs. **Called in the packet's second phase**, after
    /// every `PostDataUpdate` and in entity order (review 4, item 1): a player precedes its weapons, so the owner's taunt
    /// item is this packet's.
    /// </remarks>
    public string? AfterUpdate(ref WeaponCall call)
    {
        call.TranslatedFrom = null;

        bool known = WorldModelIndex(ref call, call.State, call.Track, out string? world);
        call.Track.FirstPersonWorldModel = call.FirstPerson && known ? world ?? string.Empty : null;

        bool locals = !call.Context.IsSourceTv && call.Owner is { } holder && holder == call.Context.RecorderSlot + 1;
        bool localsOwnInFirstPerson = call.FirstPerson && locals;
        call.Track.StepHands(
            call.State.WeaponState() == EntityState.WeaponActive && !call.State.RepurposedForTaunt(),
            CaberModel(call.State) is null ? call.State.Broken() : call.State.Detonated() == 1,
            locals);

        // `if ( overrideModelIndex != -1 && overrideModelIndex != GetModelIndex() ) SetModelIndex( overrideModelIndex )`:
        // compared with the client's `m_nModelIndex`, which an override's pointer leaves alone (review 5, item 5).
        if (localsOwnInFirstPerson || !known || world is null
            || string.Equals(world, call.Track.ClientModelIndex, StringComparison.Ordinal))
        {
            return null;
        }

        call.Track.ClientModelIndex = world;

        return string.Equals(world, call.Track.ModelPath, StringComparison.Ordinal) ? null : world;
    }

    /// <summary>
    /// `C_BaseEntity::ValidateModelIndex`'s `m_nModelIndexOverrides` (`c_baseentity.cpp:2494-2532`, B873 review 5 item 5):
    /// the model an override sets, or null when none does and `m_nModelIndex` stands.
    /// </summary>
    /// <param name="state">The entity.</param>
    /// <param name="precache">The model precache.</param>
    /// <param name="protocol">The demo's protocol.</param>
    /// <param name="vision">`g_nLocalPlayerVisionFlags` — <see cref="VisionFlags"/> — as the frame before computed it.</param>
    /// <returns>The override's model; null for none.</returns>
    /// <remarks>
    /// In the engine's order, each when above 0: `VISION_MODE_HALLOWEEN`'s while the local player's flags hold
    /// `TF_VISION_FILTER_HALLOWEEN`, `VISION_MODE_PYRO`'s while they hold `TF_VISION_FILTER_PYRO`, `VISION_MODE_ROME`'s while
    /// they hold `TF_VISION_FILTER_ROME` (review 6, item 5: the Hardy Laurel's `vision opt in flags` is 4), then
    /// `VISION_MODE_NONE`'s whatever the flags. Every entity runs it — `C_BaseEntity::PostDataUpdate`, `:2609` — with
    /// `IsLocalPlayerUsingVisionFilterFlags( flag )`, the non-weapon flags, which the freeze cam never forces. This is the
    /// UPDATE's validation, for the histories `OnNewModel` sizes; every DRAW validates again with that frame's flags
    /// (<see cref="VisionModels.Resolve"/>, review 6, item 2).
    /// </remarks>
    internal static string? ModelIndexOverride(EntityState state, ModelPrecache precache, int protocol, int vision) =>
        ((vision & HalloweenVision) != 0 ? OverridePath(state, VisionModeHalloween, precache, protocol) : null)
        ?? ((vision & PyroVision) != 0 ? OverridePath(state, VisionModePyro, precache, protocol) : null)
        ?? ((vision & VisionModels.RomeFlag) != 0 ? OverridePath(state, VisionModeRome, precache, protocol) : null)
        ?? OverridePath(state, VisionModeNone, precache, protocol);

    /// <summary>`TF_COND_PARACHUTE_ACTIVE` (`tf_shareddefs.h:770`).</summary>
    private const int ParachuteActiveCondition = 80;

    /// <summary>
    /// The model an update's `ValidateModelIndex` leaves a non-weapon entity drawn with (`c_baseentity.cpp:2494-2532`, B873
    /// review 5 item 5): the choices <see cref="VisionOf"/> found, by the flags given; the creating update's untranslated
    /// (<see cref="VisionModels.AtCreation"/>). The one route for a prop track's model and a corpse's worn gear (D283 group F).
    /// </summary>
    /// <param name="state">The entity as the update left it.</param>
    /// <param name="model">The wire's model, or null for none.</param>
    /// <param name="vision">The choices, or null for none.</param>
    /// <param name="entities">The entities, for a parachute's wearer.</param>
    /// <param name="visionFlags">`g_nLocalPlayerVisionFlags`.</param>
    /// <param name="weaponVisionFlags">`g_nLocalPlayerVisionFlagsWeaponsCheck`.</param>
    /// <returns>The model, or null for none.</returns>
    internal static string? Validated(
        EntityState state, string? model, VisionModels? vision, EntityStateTable entities, int visionFlags, int weaponVisionFlags)
    {
        if ((state.JustCreated ? vision?.AtCreation() : vision) is not { } update)
        {
            return model;
        }

        string validated = update.Resolve(model ?? string.Empty, visionFlags, weaponVisionFlags, ParachuteActive(update, entities));

        return model is null && validated.Length == 0 ? null : validated;
    }

    /// <summary>
    /// A wearable's model as its prop track is given it (`RecordProp`), for a corpse's gear (D283 group F): the wire's
    /// `m_nModelIndex`, its creation model, then <see cref="Validated"/>.
    /// </summary>
    /// <param name="state">The wearable.</param>
    /// <param name="wireModel">The wire's model, or null for none.</param>
    /// <param name="creationModel">`m_nWorldModelIndex`, the model its creating update left.</param>
    /// <param name="precache">The model precache.</param>
    /// <param name="protocol">The demo's protocol.</param>
    /// <param name="entities">The entities.</param>
    /// <returns>
    /// The model with no vision flag, or null for none, and the choices a corpse's gear is resolved among (as the track's
    /// <c>Vision</c>), or null.
    /// </returns>
    internal static (string? Model, VisionModels? Vision) WornModel(
        EntityState state, string? wireModel, string? creationModel, ModelPrecache precache, int protocol, EntityStateTable entities)
    {
        VisionModels? vision = VisionOf(
            state, creationModel, translatesEachDraw: true, wearable: true, wireModel ?? string.Empty, precache, protocol, entities);
        return (Validated(state, wireModel, vision, entities, 0, 0), vision);
    }

    /// <summary>Whether a B.A.S.E. Jumper's owner holds `TF_COND_PARACHUTE_ACTIVE` now; false for any other choices.</summary>
    /// <param name="vision">The choices.</param>
    /// <param name="entities">The entities.</param>
    /// <returns>Whether the open pack is chosen.</returns>
    internal static bool ParachuteActive(VisionModels vision, EntityStateTable entities) =>
        vision.ParachuteOwner is { } wearer
        && entities.TryGet(wearer, out EntityState? parachutist) && parachutist.Conditions().Has(ParachuteActiveCondition);

    /// <summary>Whether an entity's owner holds `TF_COND_PARACHUTE_ACTIVE` now; null when its owner is not a player.</summary>
    /// <param name="state">The entity, as a packet left it.</param>
    /// <param name="entities">The entities, as the same packet left them.</param>
    /// <returns>The owner's condition, or null.</returns>
    internal static bool? OwnerParachuting(EntityState state, EntityStateTable entities) =>
        !IsPlayer(state) && entities.Resolve(state.Integer(OwnerEntityProperty)) is { } owner
            && entities.TryGet(owner, out EntityState? holder) && IsPlayer(holder)
            ? holder.Conditions().Has(ParachuteActiveCondition)
            : null;

    /// <summary>
    /// Notes whether a player holds `TF_COND_PARACHUTE_ACTIVE` as a frame's draws leave him: what his pack's next corpse
    /// copies when no update in the corpse's frame validates it again (D283 group F, round 3 item 4).
    /// </summary>
    /// <param name="parachuting">The players who held it.</param>
    /// <param name="player">The player.</param>
    internal static void NoteParachute(HashSet<int> parachuting, EntityState player)
    {
        if (player.Conditions().Has(ParachuteActiveCondition))
        {
            parachuting.Add(player.EntityIndex);
        }
        else
        {
            parachuting.Remove(player.EntityIndex);
        }
    }

    /// <summary>
    /// What `ValidateModelIndex` will choose among at each draw of an entity, as this update left it (B873 review 6,
    /// items 2, 4, 5); null when no vision flag can change its model.
    /// </summary>
    /// <param name="state">The entity.</param>
    /// <param name="creationModel">`m_nWorldModelIndex` as the draws see it: the model its creating update left.</param>
    /// <param name="translatesEachDraw">Whether its class is a `CTFWearable` or a `C_TFAmmoPack`.</param>
    /// <param name="wearable">Whether its class is a `CTFWearable`, the one with the parachute branch.</param>
    /// <param name="wireModel">The wire's `m_nModelIndex` model, the base's fallback: "" for the NULL model; null for a TF weapon.</param>
    /// <param name="precache">The model precache.</param>
    /// <param name="protocol">The demo's protocol.</param>
    /// <param name="entities">The entities, for a parachute's owner.</param>
    /// <returns>The choices; null for none.</returns>
    /// <remarks>
    /// **The overrides**, every entity's but a player's (`c_baseentity.cpp:2494-2532`). A player runs the base too, after
    /// `C_TFPlayer::ValidateModelIndex` sets his class model (`c_tf_player.cpp:8988-9040`), but *read*, PowerShell
    /// `Select-String` over the SDK's `game` tree: every server caller of `SetModelIndexOverride` is a tank
    /// (`tf_tank_boss.cpp:107`, `:340`, `:350`, `:372`, `:394`, `:655`), a pickup (`entity_ammopack.h:41-108`,
    /// `entity_healthkit.h:44-168`) or a prop (`props.cpp:1952-1953`), never a player — so his overrides stay 0, as measured
    /// (B873 review 5). **`GetWorldModelIndex()`** of a wearable or ammo pack (`tf_item_wearable.cpp:452-509`,
    /// `c_tf_ammo_pack.cpp:94-111`): `m_nWorldModelIndex` is `m_nModelIndex` as its creating `OnDataChanged` left it
    /// (`tf_item_wearable.cpp:796-806`, `c_tf_ammo_pack.cpp:59-91`), 0 before — so the creating update's own validation, in
    /// its `PostDataUpdate`, takes `m_nModelIndex` untranslated (the caller's <see cref="VisionModels.AtCreation"/>), and
    /// every draw, the first included, translates the creation model by the frame's weapon flags. A B.A.S.E. Jumper's pack is its owner's `TF_COND_PARACHUTE_ACTIVE`, before any
    /// translation — a wearable's only: `C_TFAmmoPack::GetWorldModelIndex` has no parachute branch (review 7, item 7).
    /// **With no translation row the answer is still the creation model** (`return m_nWorldModelIndex`, `:508`, `:110`;
    /// review 7, item 9d): a wire that later changes `m_nModelIndex` is overwritten at the next validate, so it is never
    /// drawn. **The fallback is the wire's `m_nModelIndex`** (review 7, item 9b): the base `ValidateModelIndex` ends in
    /// `SetModelByIndex( m_nModelIndex )` (`c_baseentity.cpp:2494-2532`), and an override sets the pointer only — so a
    /// pickup validated under Pyro at an update draws its wire model again once the flag goes. The VR headset's alternate
    /// model (`:457-471`, `m_bUsingVRHeadset` and the item's `GetPlayerDisplayModelAlt`) is decided per frame in
    /// `MomentScene.ValidateModels`, before the parachute and the translation, as the engine's branch order has it.
    /// </remarks>
    internal static VisionModels? VisionOf(
        EntityState state,
        string? creationModel,
        bool translatesEachDraw,
        bool wearable,
        string? wireModel,
        ModelPrecache precache,
        int protocol,
        EntityStateTable entities)
    {
        if (IsPlayer(state))
        {
            return null;
        }

        string? halloween = OverridePath(state, VisionModeHalloween, precache, protocol);
        string? pyro = OverridePath(state, VisionModePyro, precache, protocol);
        string? rome = OverridePath(state, VisionModeRome, precache, protocol);
        string? none = OverridePath(state, VisionModeNone, precache, protocol);

        string? world = null;
        string? worldPyro = null;
        int? parachuteOwner = null;
        string? open = null;
        string? closed = null;

        if (translatesEachDraw && creationModel is { Length: > 0 } created)
        {
            if (wearable && IsParachute(created) && entities.Resolve(state.Integer(OwnerEntityProperty)) is { } owner
                && entities.TryGet(owner, out EntityState? holder) && IsPlayer(holder))
            {
                parachuteOwner = owner;
                open = Index(ParachuteOpenModel, precache) ?? string.Empty;
                closed = Index(ParachuteClosedModel, precache) ?? string.Empty;
            }
            else if (WeaponTranslations.TryGetValue(created, out (string? Plain, string? Pyro) row))
            {
                // `TranslateEffectForVisionFilter` with and without the Pyro block; a different pointer is looked up again.
                world = row.Plain is null ? created : Index(row.Plain, precache) ?? string.Empty;
                worldPyro = row.Pyro is null ? world : Index(row.Pyro, precache) ?? string.Empty;
            }
            else if (!string.Equals(created, wireModel, StringComparison.Ordinal))
            {
                // No row: `m_nWorldModelIndex` itself, whatever the wire says now. Equal to the wire, nothing to choose.
                world = created;
                worldPyro = created;
            }
        }

        return halloween is null && pyro is null && rome is null && none is null && world is null && parachuteOwner is null
            ? null
            : new VisionModels(halloween, pyro, rome, none, world, worldPyro, parachuteOwner, open, closed, wireModel);
    }

    /// <summary>
    /// A TF weapon's translated world model, chosen at an update by that frame's weapon flags (B873 review 6, item 3):
    /// both answers, for the view to pick by the flags the update was played with.
    /// </summary>
    /// <param name="cached">`m_iCachedModelIndex`'s model, which `C_BaseCombatWeapon::GetWorldModelIndex` translates.</param>
    /// <param name="precache">The model precache.</param>
    /// <returns>The two answers; null when no translation row names the model.</returns>
    internal static (string Plain, string Pyro)? WeaponTranslation(string? cached, ModelPrecache precache)
    {
        if (cached is not { Length: > 0 } name || !WeaponTranslations.TryGetValue(name, out (string? Plain, string? Pyro) row))
        {
            return null;
        }

        string plain = row.Plain is null ? name : Index(row.Plain, precache) ?? string.Empty;
        string pyro = row.Pyro is null ? plain : Index(row.Pyro, precache) ?? string.Empty;

        return (plain, pyro);
    }

    private static bool IsParachute(string model) =>
        string.Equals(model, ParachuteOpenModel, StringComparison.OrdinalIgnoreCase)
        || string.Equals(model, ParachuteClosedModel, StringComparison.OrdinalIgnoreCase);

    /// <summary>One `m_nModelIndexOverrides` element as a model: null when not above 0, "" for an index the precache lacks.</summary>
    private static string? OverridePath(EntityState state, int mode, ModelPrecache precache, int protocol) =>
        state.Integer(OverrideKeys[mode]) is > 0 and int index
            ? precache.Path(ModelPrecache.Unpack(index, protocol)) ?? string.Empty
            : null;

    /// <summary>`m_nModelIndexOverrides`' elements, by `VISION_MODE_*` (`shareddefs.h:982-990`), as the decode keys them.</summary>
    private static readonly string[] OverrideKeys =
        ["m_nModelIndexOverrides.000", "m_nModelIndexOverrides.001", "m_nModelIndexOverrides.002", "m_nModelIndexOverrides.003"];

    private const int VisionModeNone = 0;

    private const int VisionModePyro = 1;

    private const int VisionModeHalloween = 2;

    /// <summary>`VISION_MODE_ROME` (`shareddefs.h:987`), slot 3 (B873 review 6, item 5).</summary>
    private const int VisionModeRome = 3;

    private const string ViewModelIndexProperty = "m_iViewModelIndex";

    /// <summary>`C_TFWeaponBuilder` or `C_TFWeaponSapper` beneath it, whose `PostDataUpdate` sets the viewmodel at creation.</summary>
    private static bool BuildsObjects(EntityState state) =>
        string.Equals(state.ClassName, "CTFWeaponBuilder", StringComparison.Ordinal)
        || string.Equals(state.ClassName, "CTFWeaponSapper", StringComparison.Ordinal);

    /// <summary>`!pOwner->ShouldDrawThisPlayer()` for a weapon's owner, as far as the demo can say (B873).</summary>
    /// <param name="owner">The owner's slot, resolved with its serial; null for none.</param>
    /// <param name="entities">The entities as of this update.</param>
    /// <param name="recorderSlot">The recorder's player slot, the POV demo's local player.</param>
    /// <param name="isSourceTv">Whether the demo is a SourceTV recording.</param>
    /// <returns>Whether the owner is seen in first person, so its weapon takes its viewmodel.</returns>
    /// <remarks>
    /// `ShouldDrawThisPlayer` is `!InFirstPersonView()` while `cl_first_person_uses_world_model` is 0, its default
    /// (`c_baseplayer.cpp:1992-2011`). `InFirstPersonView`: the local player, or the one the local player watches
    /// `OBS_MODE_IN_EYE`, when `LocalPlayerInFirstPersonView` — the local player's mode is `OBS_MODE_NONE` or
    /// `OBS_MODE_IN_EYE` and the camera is not third person (`:1919-1986`). A null owner is no local player and no in-eye
    /// target, so false. `input->CAM_IsThirdPerson()` is the host's to add (`DemoHost.InFirstPerson`, B1042). **What the demo
    /// cannot say, taken at its default and filed (B882)**: `m_Local.m_bForceLocalPlayerDraw`, the competitive match-summary
    /// stage, the cvar; and a SourceTV demo, whose `GetObserverMode()` is the watcher's `HLTVCamera()->GetMode()`
    /// (`:642-682`), takes every weapon's world model here.
    ///
    /// **The watched target is `m_hObserverTarget` resolved with its serial** (review 2, item 7), as `GetObserverTarget()`'s
    /// `EHANDLE` is: a stale handle watches nobody.
    ///
    /// **A weapon with no owner** — *interpolated, not read*: `UpdateModelIndex` calls `pOwner->ShouldDrawThisPlayer()` on
    /// `ToBasePlayer( GetOwner() )` with no null test (`tf_weaponbase.cpp:3467-3468`), undefined behaviour on a null owner.
    /// Taken as the world-model branch, the answer `InFirstPersonView` gives anything that is neither the local player nor
    /// the one it watches.
    /// </remarks>
    public static bool OwnerInFirstPerson(int? owner, EntityStateTable entities, int? recorderSlot, bool isSourceTv)
    {
        ArgumentNullException.ThrowIfNull(entities);
        if (isSourceTv || owner is not { } holder || recorderSlot is not { } slot
            || !entities.TryGet(slot + 1, out EntityState? local))
        {
            return false;
        }

        int mode = local.ObserverMode() ?? ObserverModes.None;

        return holder == slot + 1
            ? mode is ObserverModes.None or ObserverModes.InEye
            : mode == ObserverModes.InEye && entities.Resolve(local.ObserverTargetHandle()) == holder;
    }

    /// <summary>The B.A.S.E. Jumper's two packs, as `CTFWearable::GetWorldModelIndex` names them (`tf_item_wearable.cpp:475-476`).</summary>
    private const string ParachuteOpenModel = "models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack_open.mdl";

    private const string ParachuteClosedModel = "models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack.mdl";

    /// <summary>
    /// `C_TFWeaponBuilder::PostDataUpdate` at creation, before its base (`c_tf_weapon_builder.cpp:175-190`), and what later
    /// updates do to it (B873 reviews 2-3); nothing for any other weapon.
    /// </summary>
    /// <param name="call">The weapon's update.</param>
    /// <param name="received">What this update received: a delta's wire, or a re-entry's baseline overlaid by its wire.</param>
    /// <remarks>
    /// **At `DATA_UPDATE_CREATED`**: `m_iViewModelIndex = CBaseEntity::PrecacheModel( GetViewModel( 0 ) )` for a non-empty
    /// name (`c_tf_weapon_builder.cpp:175-190`) — on the client `PrecacheModel` is `modelinfo->GetModelIndex( name )`
    /// (`c_baseentity.cpp:4730-4733`), -1 for a name the tables lack, the NULL pointer (review 3, item 8). **Only then**: a
    /// later update that RECEIVES `m_iViewModelIndex` writes the wire's value over it — a delta that carries it, or any PVS
    /// re-entry, which decodes the baseline and its delta whether or not the delta names the field (review 4, item 2; the
    /// review-3 wording, a re-entry "restating" the value, read the delta alone and was wrong).
    /// </remarks>
    public static void NoteViewModel(ref WeaponCall call, IReadOnlyList<DecodedProperty> received)
    {
        if (!BuildsObjects(call.State))
        {
            return;
        }

        bool restatesViewModel = Carries(received, ClientReads.CombatWeaponTable, ViewModelIndexProperty);
        if (call.State.JustCreated)
        {
            call.Track.CreatedViewModel = call.Context.Facts.CreatedViewModel(call.Question) is { Length: > 0 } name
                ? Index(name, call.Context.Precache) ?? string.Empty
                : null;
        }
        else if (restatesViewModel)
        {
            call.Track.CreatedViewModel = null;
        }
    }

    /// <summary>
    /// `GetWorldModelIndex()` of a TF weapon and its overrides, as a model (B873 reviews 1-3).
    /// </summary>
    /// <param name="call">The update being run.</param>
    /// <param name="weapon">The weapon asked: <paramref name="call"/>'s, or a disguise weapon it defers to.</param>
    /// <param name="track">That weapon's track; null when it has none yet.</param>
    /// <param name="model">The model: a path, "" for index 0, null for -1.</param>
    /// <returns>False when nothing can name it — no install and no wire world model — so the caller keeps the wire's.</returns>
    /// <remarks>
    /// <list type="bullet">
    /// <item>**`CTFStickBomb`** (`tf_weapon_bottle.cpp:322-339`): two hard-coded models by `m_iDetonated`, uncached.</item>
    /// <item>**`CTFFlameThrower`**, and `CTFWeaponFlameBall` beneath it (`tf_weapon_flamethrower.cpp:2312-2326`; clangd's
    /// type hierarchy names no other subclass): the bubble wand while `set_weapon_mode` is `TF_FLAMETHROWER_MODE_RAINBOW` and
    /// the owner taunts `TAUNT_BASE_WEAPON`. Its `m_iWorldModelIndex` write is read by nothing before the base overwrites
    /// it with the cache.</item>
    /// <item>**`CTFShotgun_Revenge`** (`tf_weapon_shotgun.cpp:263-275`, no subclass): the guitar while an engineer owner
    /// taunts `TAUNT_BASE_WEAPON`.</item>
    /// <item>**`CTFWeaponBase`** (`tf_weaponbase.cpp:3559-3635`): a taunt item's prop while the owner taunts
    /// `TAUNT_MISC_ITEM` or `TAUNT_LONG` — returned before the cache is computed; then `m_iCachedModelIndex`, computed
    /// while 0; then, for an owner disguised as the other team of a local player on a playing team, the disguise weapon's
    /// own `GetWorldModelIndex()` — 0 with no local player — else the base's.</item>
    /// <item>**`C_BaseCombatWeapon`** (`c_basecombatweapon.cpp:104-118`), the base: `m_iWorldModelIndex`, which is the cache
    /// here, translated by `TranslateEffectForVisionFilter( "weapons", name )` while game rules exist.</item>
    /// </list>
    /// **Lookups are `modelinfo->GetModelIndex`** (<see cref="Index"/>); none of the hard-coded models is translated.
    /// </remarks>
    private bool WorldModelIndex(ref WeaponCall call, EntityState weapon, ClientEntity? track, out string? model)
    {
        ModelPrecache precache = call.Context.Precache;

        if (CaberModel(weapon) is { } caber)
        {
            model = Index(caber, precache);

            // An old demo's server indexed the file under the name it had then.
            if (track is not null)
            {
                track.UnindexedWorldModel = model is null ? caber : null;
            }

            return true;
        }

        EntityState? owner = OwnerPlayer(weapon, call.Context.Entities);
        PlayerConditions conditions = owner?.Conditions() ?? default;
        bool taunting = conditions.Has(TauntingCondition);
        int tauntIndex = owner?.Integer(TauntIndexProperty) ?? TauntBaseWeapon;

        if (taunting && tauntIndex == TauntBaseWeapon && owner is not null)
        {
            if (FlameThrowerClasses.Contains(weapon.ClassName ?? string.Empty) && RainbowMode(weapon, owner, call.Context.Facts))
            {
                model = Index(BubbleWandModel, precache);
                return true;
            }

            if (string.Equals(weapon.ClassName, RevengeShotgunClass, StringComparison.Ordinal) && owner.PlayerClass() == EngineerClass)
            {
                model = Index(GuitarModel, precache);
                return true;
            }
        }

        if (owner is not null && taunting && tauntIndex is TauntMiscItem or TauntLong
            && TauntView(owner) is { } tauntItem
            && call.Context.Facts.TauntProp(tauntItem, owner.PlayerClass() ?? 0) is { } prop)
        {
            model = Index(prop, precache);
            return true;
        }

        if (!CachedWorldModel(ref call, weapon, track, out string? cached))
        {
            model = null;
            return false;
        }

        // A recording with no `svc_ServerInfo` names no local player at all — only a synthetic one — and is taken past the
        // disguise test rather than as the engine's 0.
        if (owner is not null && call.Context.RecorderSlot is not null)
        {
            if (LocalPlayer(call.Context) is not { } local)
            {
                // `if ( !pLocalPlayer ) return 0;`
                model = string.Empty;
                return true;
            }

            int localTeam = call.Context.IsSourceTv ? SpectatorTeam : local.Team() ?? 0;

            // `pDisguiseWeapon == this` is the base's answer; a disguise weapon's own call reaches that branch, so only
            // the update's own weapon defers (a guard the engine does not need: the disguise weapon's owner is the spy).
            if ((owner.Team() ?? 0) != localTeam && localTeam > LastSharedTeam && conditions.Has(PlayerConditions.Disguised)
                && ReferenceEquals(weapon, call.State)
                && call.Context.Entities.Resolve(owner.Integer(DisguiseWeaponProperty)) is { } disguise
                && disguise != weapon.EntityIndex
                && call.Context.Entities.TryGet(disguise, out EntityState? disguiseWeapon))
            {
                // `pDisguiseWeapon->GetWorldModelIndex()`, virtual: its own class's overrides, its own cache.
                return WorldModelIndex(
                    ref call, disguiseWeapon, call.Context.StateOf(disguise), out model);
            }
        }

        model = Translate(cached, call.Context);
        call.TranslatedFrom = cached;
        return true;
    }

    /// <summary>`m_iCachedModelIndex` of a weapon (`tf_weaponbase.cpp:3597-3607`): computed while it is 0, then kept.</summary>
    /// <remarks>
    /// **Three states on the entity** (<see cref="ClientEntity.CachedWorldModel"/>): null while it is 0 — the constructor's
    /// (`:335`), or an empty name's when the precache's entry 0 is "" — so it is asked again; "" for -1, kept for good; a
    /// path. `GetModelIndex` returns -1 for a name neither the precache, `DynamicModels` nor the client's own dynamic models
    /// hold (`engine.dll`, read 2026-11-27: `CModelInfoClient::GetModelIndex` is a lookup in each, no registration), so a
    /// name the precache gains only later stays -1 here, as the engine keeps it. **No install and no wire world model** is
    /// no answer at all, which leaves the cache at 0 to be asked next time — the build's own state, not the engine's.
    /// Asked once per update for <paramref name="call"/>'s own weapon, whichever of the two calls comes first.
    /// </remarks>
    private static bool CachedWorldModel(ref WeaponCall call, EntityState weapon, ClientEntity? track, out string? cached)
    {
        if (track?.CachedWorldModel is { } held)
        {
            cached = held.Length == 0 ? null : held;
            return true;
        }

        bool own = ReferenceEquals(weapon, call.State);

        if (!own || !call.WorldModelAsked)
        {
            WeaponModelQuestion question = own ? call.Question : Question(weapon, call.Context);
            bool known = GetWorldModel(weapon, call.Context, question, out string? named, out string? unindexed);

            if (own)
            {
                (call.WorldModelAsked, call.WorldModelKnown, call.WorldModelNamed, call.WorldModelUnindexed) = (true, known, named, unindexed);
            }
            else if (!known)
            {
                cached = null;
                return false;
            }
            else
            {
                return Cache(track, named, unindexed, call.Context.Precache, out cached);
            }
        }

        if (!call.WorldModelKnown)
        {
            cached = null;
            return false;
        }

        return Cache(track, call.WorldModelNamed, call.WorldModelUnindexed, call.Context.Precache, out cached);
    }

    /// <summary>Indexes a name and keeps the answer unless it is 0 (an empty name's); what is drawn for want of an index is kept beside it.</summary>
    private static bool Cache(ClientEntity? track, string? named, string? unindexed, ModelPrecache precache, out string? cached)
    {
        cached = Index(named, precache);

        if (cached is not { Length: 0 } && track is not null)
        {
            track.CachedWorldModel = cached ?? string.Empty;
            track.UnindexedWorldModel = cached is null ? unindexed : null;
        }

        return true;
    }

    /// <summary>`GetWorldModel()` (B873, review 2 items 2 and 6; review 3 item 4).</summary>
    /// <remarks>
    /// **The script's answer is on the wire** when the item is invalid: `CBaseCombatWeapon::GetWorldModel` is the script's
    /// `szWorldModel` (`basecombatweapon_shared.cpp:339-342`), which the server's `Precache` indexed into the networked
    /// `m_iWorldModelIndex` (`:248-318`), so the demo's own index is preferred to the install's script; with no install at
    /// all the wire's index is the best answer there is.
    ///
    /// **<paramref name="unindexed"/> is above the engine** (<see cref="ClientEntity.UnindexedWorldModel"/>): the name itself, and for
    /// an item today's list no longer has, the wire's, which its own server took from the list of its day. An item that is listed
    /// and has no model (the Gunslinger) keeps none.
    /// </remarks>
    private static bool GetWorldModel(
        EntityState weapon, in WeaponContext context, WeaponModelQuestion question, out string? named, out string? unindexed)
    {
        WeaponModelAnswer? answer = context.Facts.WeaponWorldModel(question);
        string? wire = weapon.WorldModelIndex() is { } index ? context.Precache.Path(ModelPrecache.Unpack(index, context.Protocol)) : null;
        wire = string.IsNullOrEmpty(wire) ? null : wire;

        named = answer is not { FromScript: false } && wire is not null ? wire : answer?.Path;
        unindexed = answer is { Undefined: true } ? wire : named;
        return named is not null || answer is not null;
    }

    /// <summary>
    /// `C_BaseCombatWeapon::GetWorldModelIndex`'s translation (`c_basecombatweapon.cpp:104-118`, B873 review 3 item 5).
    /// </summary>
    /// <remarks>
    /// `CTFGameRules::TranslateEffectForVisionFilter` (`tf_gamerules.cpp:17475-17513`) starts a list with the name, and for
    /// each flag block of `"weapons"` (`:17405-17424`) — `"0"` always, `"1"` while the local player's weapon flags hold
    /// `TF_VISION_FILTER_PYRO` — adds the block's translation at the head; the head is the answer. A translation is a
    /// different pointer even when it spells the same name, so the result is looked up again: -1 for one the tables lack.
    /// `GameRules()` exists once the game rules proxy does. **Not modelled**: a name translated from a client-only dynamic
    /// model.
    /// </remarks>
    private string? Translate(string? model, in WeaponContext context)
    {
        if (model is not { Length: > 0 } name || !WeaponTranslations.TryGetValue(name, out (string? Plain, string? Pyro) row))
        {
            return model;
        }

        string? translated = (WeaponVisionFlags & PyroVision) != 0 && row.Pyro is not null ? row.Pyro : row.Plain;

        return translated is null || GameRules(context.Entities) is null
            ? model
            : Index(translated, context.Precache);
    }

    /// <summary><see cref="VisionModels.ForWeapon"/>.</summary>
    internal static string ForVision(string model, int weaponVision)
    {
        // A name no row holds reads as an empty row, so as itself.
        _ = WeaponTranslations.TryGetValue(model, out (string? Plain, string? Pyro) row);

        return ((weaponVision & PyroVision) != 0 ? row.Pyro : null) ?? row.Plain ?? model;
    }

    /// <summary>`modelinfo->GetModelIndex( name )` as a model: null (-1) for NULL or a name no table holds.</summary>
    /// <remarks>
    /// `engine.dll` (read 2026-11-27, `CModelInfoClient::GetModelIndex`): NULL is -1; then `FindStringIndex` in the model
    /// precache, `DynamicModels`, and the client's own dynamic models; else -1. "" is whatever entry the precache holds "" at
    /// — its entry 0, measured on the corpus — so "" maps to "", index 0.
    /// </remarks>
    internal static string? Index(string? name, ModelPrecache precache) =>
        name switch
        {
            null => null,
            { Length: 0 } => string.Empty,
            _ => precache.Names(name) ? name : null,
        };

    /// <summary>`GetFlameThrowerMode() == TF_FLAMETHROWER_MODE_RAINBOW`: `set_weapon_mode` on the weapon, its item then its owner's own list.</summary>
    private static bool RainbowMode(EntityState weapon, EntityState owner, IModelFacts facts) =>
        (int)MathF.Round(
            facts.AttributeHook(
                SetWeaponMode,
                0f,
                [
                    new AttributeSource(weapon.ItemDefinitionIndex(), EconWireOf(weapon), null),
                    new AttributeSource(null, null, owner.EconAttributes(EconAttributeList.Local)),
                ]),
            MidpointRounding.ToEven) == FlameThrowerRainbow;

    /// <summary>
    /// The owner's `m_TauntEconItemView` as `UpdateTauntItem` last left it: last packet's during the `PostDataUpdate` phase,
    /// this packet's once the owner's `OnDataChanged` has run (review 4, item 1).
    /// </summary>
    private int? TauntView(EntityState owner) =>
        _taunts.TryGetValue(owner.EntityIndex, out TauntItem taunt) && taunt.Serial == owner.SerialNumber ? taunt.View : null;


    /// <summary>`m_nMapHolidayType` (tf_gamerules.h:595), 0 when unsent.</summary>
    internal static int MapHolidayType(EntityStateTable entities) => GameRules(entities)?.Integer(MapHolidayTypeProperty) ?? 0;

    /// <summary>The game rules proxy, or null before it exists — `GameRules()` is null until then.</summary>
    private static EntityState? GameRules(EntityStateTable entities) => entities.OfClass(GameRulesClass).FirstOrDefault();

    /// <summary>An item entity's networked attribute inputs; null when it states none (B252).</summary>
    /// <param name="item">The item entity.</param>
    /// <returns>The wire, or null.</returns>
    internal static EconAttributeWire? EconWireOf(EntityState item)
    {
        IReadOnlyList<EconAttributeValue> local = item.EconAttributes(EconAttributeList.Local);
        IReadOnlyList<EconAttributeValue> forDemos = item.EconAttributes(EconAttributeList.NetworkedForDemos);

        return local.Count > 0 || forDemos.Count > 0
            ? new EconAttributeWire(local, forDemos, ItemFields.ItemIdOf(item) != SceneItem.InvalidItemId)
            : null;
    }

    /// <summary>`C_BasePlayer::GetLocalPlayer()`: the recording's local slot's player, or null.</summary>
    private static EntityState? LocalPlayer(in WeaponContext context) =>
        context.RecorderSlot is { } slot && context.Entities.TryGet(slot + 1, out EntityState? local) && IsPlayer(local)
            ? local
            : null;

    /// <summary>`ToTFPlayer( GetOwner() )`: `m_hOwner` resolved with its serial, when it is a player.</summary>
    internal static EntityState? OwnerPlayer(EntityState weapon, EntityStateTable entities) =>
        entities.Resolve(weapon.WeaponOwnerHandle()) is { } holder && entities.TryGet(holder, out EntityState? found) && IsPlayer(found)
            ? found
            : null;

    private static bool IsPlayer(EntityState state) => string.Equals(state.ClassName, PlayerClass, StringComparison.Ordinal);

    /// <summary>What the weapon's client class asks of its item and owner, as this update left them (B873).</summary>
    /// <remarks>
    /// `ToTFPlayer( GetOwner() )` is a player or nothing, and nothing is class 0 and team 0 (`tf_weaponbase.cpp:689-696`).
    /// The owner's attribute lists only for a builder or a sapper, whose `GetViewModel` hooks `wrench_builds_minisentry` on
    /// him (`:660-664`).
    /// </remarks>
    internal static WeaponModelQuestion Question(EntityState weapon, in WeaponContext context)
    {
        EntityState? player = OwnerPlayer(weapon, context.Entities);
        bool hooksOwner = player is not null
            && (string.Equals(weapon.ClassName, BuilderClass, StringComparison.Ordinal)
                || string.Equals(weapon.ClassName, SapperClass, StringComparison.Ordinal));

        int? playerClass = player is null ? null : player.PlayerClass() ?? 0;
        int team = player?.Team() ?? 0;

        // "if this is a disguise weapon we need the disguise target's team and class" (tf_weaponbase.cpp:697-702, 2026-12 SDK).
        if (player is not null && weapon.OfDisguise())
        {
            playerClass = player.DisguiseClass() is { } asClass and not 0 ? asClass : playerClass;
            team = player.DisguiseTeam() is { } asTeam and not 0 ? asTeam : team;
        }

        return new WeaponModelQuestion(
            weapon.ClassName,
            weapon.ItemDefinitionIndex(),
            EconWireOf(weapon),
            playerClass,
            team,
            weapon.ObjectType(),
            context.ServerConVar,
            MapHolidayType(context.Entities))
        {
            ItemInitialized = weapon.Integer(ItemInitializedProperty) is { } initialized ? initialized != 0 : null,
            OwnerSources = hooksOwner ? Sources(player!, context) : null,
        };
    }

    /// <summary>
    /// A player's attribute lists, as `CAttributeContainerPlayer` walks them: his own, then each item in his `m_Providers`
    /// — registered by an `OnDataChanged` before now (<see cref="VisionStep.Sources"/>, reviews 4-5) — in the list's order.
    /// </summary>
    /// <remarks>
    /// **No serial check**: a slot's new object releases the old one's provision as the packet is applied
    /// (<see cref="Released"/>), so every index listed is the object that registered it.
    /// </remarks>
    private static List<AttributeSource> Sources(EntityState player, in WeaponContext context) =>
        context.Weapons.Step?.Sources(player.EntityIndex, player.EconAttributes(EconAttributeList.Local))
            ?? [new AttributeSource(null, null, player.EconAttributes(EconAttributeList.Local))];

    /// <summary>
    /// `TranslateEffectForVisionFilter`'s `"weapons"` block (`tf_gamerules.cpp:17520-17542`, 2026-12 SDK): a name, its `"0"` translation and
    /// its `"1"` (`TF_VISION_FILTER_PYRO`) one.
    /// </summary>
    private static readonly Dictionary<string, (string? Plain, string? Pyro)> WeaponTranslations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["models/weapons/c_models/c_rainblower/c_rainblower.mdl"] =
            ("models/weapons/c_models/c_flamethrower/c_flamethrower.mdl", "models/weapons/c_models/c_rainblower/c_rainblower.mdl"),
        ["models/weapons/c_models/c_lollichop/c_lollichop.mdl"] =
            ("models/weapons/c_models/c_fireaxe_pyro/c_fireaxe_pyro.mdl", "models/weapons/c_models/c_lollichop/c_lollichop.mdl"),
        ["models/weapons/c_models/c_rainblower/c_rainblower_festivizer.mdl"] =
            ("models/weapons/c_models/c_flamethrower/c_flamethrower_festivizer.mdl", "models/weapons/c_models/c_rainblower/c_rainblower_festivizer.mdl"),
        ["models/weapons/c_models/c_lollichop/c_lollichop_festivizer.mdl"] =
            ("models/weapons/c_models/c_fireaxe_pyro/c_fireaxe_pyro_festivizer.mdl", "models/weapons/c_models/c_lollichop/c_lollichop_festivizer.mdl"),
        ["models/player/items/demo/demo_bombs.mdl"] = (null, "models/player/items/all_class/mtp_bottle_demo.mdl"),
        ["models/player/items/pyro/xms_pyro_bells.mdl"] = (null, "models/player/items/all_class/mtp_bottle_pyro.mdl"),
        ["models/player/items/soldier/ds_can_grenades.mdl"] = (null, "models/player/items/all_class/mtp_bottle_soldier.mdl"),
    };

    /// <summary>`TF_COND_TAUNTING` (`tf_shareddefs.h:697`).</summary>
    private const int TauntingCondition = 7;

    /// <summary>`TAUNT_BASE_WEAPON`, `TAUNT_MISC_ITEM`, `TAUNT_LONG` (`tf_shareddefs.h:1831-1837`).</summary>
    private const int TauntBaseWeapon = 0;

    private const int TauntMiscItem = 1;

    private const int TauntLong = 3;

    /// <summary>`TF_FLAMETHROWER_MODE_RAINBOW` (`tf_weapon_flamethrower.h:45`).</summary>
    private const int FlameThrowerRainbow = 3;

    /// <summary>`TF_CLASS_ENGINEER`.</summary>
    private const int EngineerClass = 9;

    /// <summary>`TEAM_SPECTATOR`, which is `LAST_SHARED_TEAM`: a SourceTV client's local player's team.</summary>
    private const int SpectatorTeam = 1;

    private const int LastSharedTeam = 1;

    /// <summary>`TF_VISION_FILTER_PYRO`, `TF_VISION_FILTER_HALLOWEEN` (`shareddefs.h:977-978`).</summary>
    internal const int PyroVision = 1;

    internal const int HalloweenVision = 2;

    /// <summary>`LOADOUT_POSITION_INVALID`.</summary>
    private const int InvalidLoadoutPosition = -1;

    /// <summary>`LOADOUT_POSITION_HEAD`, `LOADOUT_POSITION_ACTION`, `CLASS_LOADOUT_POSITION_COUNT` (`tf_item_constants.h:47-81`).</summary>
    private const int LoadoutPositionHead = 7;

    private const int LoadoutPositionAction = 9;

    private const int ClassLoadoutPositionCount = 19;

    /// <summary>`TF_FIRST_NORMAL_CLASS`, `TF_LAST_NORMAL_CLASS` (`tf_shareddefs.h:198-199`): scout, civilian.</summary>
    private const int FirstNormalClass = 1;

    private const int LastNormalClass = 10;

    /// <summary>`m_fOnTarget`, sent to the local player alone (`player.cpp:8117`, `:8132`).</summary>
    private const string OnTargetProperty = "DT_LocalPlayerExclusive.m_fOnTarget";

    private const string ProvideOnActive = "provide_on_active";

    internal const string ContainerParityProperty = "DT_AttributeContainer.m_iReapplyProvisionParity";

    /// <summary>A player's own manager's parity: keyed `DT_AttributeManager` on the wire (z1800's trace, review 6).</summary>
    private const string PlayerParityProperty = "DT_AttributeManager.m_iReapplyProvisionParity";


    internal const string OwnerEntityProperty = "DT_BaseEntity.m_hOwnerEntity";

    private const string SetWeaponMode = "set_weapon_mode";

    /// <summary>`TF_WEAPON_BUBBLE_WAND_MODEL` (`tf_weapon_flamethrower.cpp:148`).</summary>
    private const string BubbleWandModel = "models/player/items/pyro/mtp_bubble_wand.mdl";

    /// <summary>`TF_WEAPON_TAUNT_FRONTIER_JUSTICE_GUITAR_MODEL` (`tf_shareddefs.h:181`).</summary>
    private const string GuitarModel = "models/player/items/engineer/guitar.mdl";

    /// <summary>`TF_WEAPON_STICKBOMB_NORMAL_MODEL`, `_BROKEN_MODEL` (`tf_weapon_bottle.cpp:97-98`).</summary>
    private const string CaberNormal = "models/workshop/weapons/c_models/c_caber/c_caber.mdl";

    private const string CaberBroken = "models/workshop/weapons/c_models/c_caber/c_caber_exploded.mdl";

    /// <summary>The four above (<see cref="CarriedItems.NamedByClass"/>).</summary>
    public static IReadOnlyList<string> NamedByClass { get; } = [BubbleWandModel, GuitarModel, CaberNormal, CaberBroken];

    /// <summary>The Caber's two (<see cref="CarriedItems.CaberModels"/>).</summary>
    public static IReadOnlyList<string> CaberModels { get; } = [CaberNormal, CaberBroken];

    /// <summary>A Caber's model by `m_iDetonated`, in the hand and in the world (`tf_weapon_bottle.cpp:294-339`); null for any other weapon.</summary>
    /// <param name="weapon">The weapon.</param>
    /// <returns>The model's name.</returns>
    public static string? CaberModel(EntityState weapon)
    {
        if (!string.Equals(weapon.ClassName, StickBombClass, StringComparison.Ordinal))
        {
            return null;
        }

        return weapon.Detonated() == 1 ? CaberBroken : CaberNormal;
    }

    /// <summary>`CTFStickBomb`, the Caber's server class.</summary>
    public const string StickBombClass = "CTFStickBomb";

    private const string RevengeShotgunClass = "CTFShotgun_Revenge";

    private const string BuilderClass = "CTFWeaponBuilder";

    private const string SapperClass = "CTFWeaponSapper";

    /// <summary>`CTFFlameThrower` and its one subclass.</summary>
    private static readonly HashSet<string> FlameThrowerClasses = new(StringComparer.Ordinal) { "CTFFlameThrower", "CTFWeaponFlameBall" };

    private const string PlayerClass = "CTFPlayer";

    private const string GameRulesClass = "CTFGameRulesProxy";

    internal const string MapHolidayTypeProperty = "DT_TFGameRules.m_nMapHolidayType";

    private const string TauntIndexProperty = "DT_TFPlayerShared.m_iTauntIndex";

    private const string DisguiseWeaponProperty = "DT_TFPlayerShared.m_hDisguiseWeapon";

    private const string ActiveTauntSlotProperty = "DT_TFPlayer.m_nActiveTauntSlot";

    /// <summary>`m_iTauntItemDefIndex`.</summary>
    internal const string TauntItemProperty = "DT_TFPlayer.m_iTauntItemDefIndex";

    private const string ItemInitializedProperty = "DT_ScriptCreatedItem.m_bInitialized";

    /// <summary>A player's taunt item: the two inputs as last seen, and the view.</summary>
    private readonly record struct TauntItem(int Serial, int Slot, int Definition, int? View);
}

/// <summary>The recording as one update finds it, for <see cref="TfWeaponModels"/>.</summary>
internal readonly record struct WeaponContext(
    EntityStateTable Entities,
    ModelPrecache Precache,
    int Protocol,
    int? RecorderSlot,
    bool IsSourceTv,
    Func<string, string?> ServerConVar,
    IModelFacts Facts,
    TfWeaponModels Weapons,
    ClientEntityList? Host = null)
{
    /// <summary>Another weapon as the client holds it.</summary>
    /// <param name="index">The weapon's entity index.</param>
    /// <returns>Its entity; null for none.</returns>
    public ClientEntity? StateOf(int index) => Host?.Get(index);
}

/// <summary>One TF weapon update: its inputs, and what it asked the install, so neither is asked twice (review 3, item 11).</summary>
internal struct WeaponCall(EntityState state, ClientEntity track, int? owner, bool firstPerson, WeaponContext context)
{
    /// <summary>The weapon.</summary>
    public EntityState State { get; } = state;

    /// <summary>The weapon's client entity, which holds its model state.</summary>
    public ClientEntity Track { get; } = track;

    /// <summary>`GetOwner()`'s slot, resolved with its serial.</summary>
    public int? Owner { get; } = owner;

    /// <summary>`!pOwner->ShouldDrawThisPlayer()`, asked again at the data change: his camera can have left or returned since (B1042).</summary>
    public bool FirstPerson { get; set; } = firstPerson;

    /// <summary>The recording.</summary>
    public WeaponContext Context { get; } = context;

    private WeaponModelQuestion? _question;

    /// <summary>The question, built the first time something asks it.</summary>
    public WeaponModelQuestion Question => _question ??= TfWeaponModels.Question(State, Context);

    /// <summary>The model `C_BaseCombatWeapon::GetWorldModelIndex` last translated this update, or null (B873 review 6, item 3).</summary>
    public string? TranslatedFrom { get; set; }

    /// <summary>Whether `GetWorldModel()` was asked this update.</summary>
    public bool WorldModelAsked { get; set; }

    /// <summary>Whether it had an answer.</summary>
    public bool WorldModelKnown { get; set; }

    /// <summary>The answer.</summary>
    public string? WorldModelNamed { get; set; }

    /// <summary>What a view draws when the answer has no index (<see cref="ClientEntity.UnindexedWorldModel"/>).</summary>
    public string? WorldModelUnindexed { get; set; }
}
