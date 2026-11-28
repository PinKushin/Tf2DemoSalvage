using System;
using System.Collections.Generic;
using System.Linq;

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
/// <see cref="PlayerChanged"/>, <see cref="ItemChanged"/>, <see cref="AfterUpdate"/>. `OnRenderStart` runs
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
    /// Each player's `m_Providers`, by the player's slot: the econ entities providing to him, in the list's own order
    /// (B873 review 5, item 3).
    /// </summary>
    /// <remarks>
    /// `CAttributeManager::OnDataChanged` calls `ReapplyProvision()` only when `m_iReapplyProvisionParity` differs from the
    /// value `OnPreDataChanged` saved (`attribute_manager.cpp:140-160`) — the server bumps it in `ProvideTo` and
    /// `StopProvidingTo` — and `OnDataChanged` runs after every `PostDataUpdate` of the packet. So an item created in a
    /// packet provides nothing to its owner's hooks during that packet's `PostDataUpdate`s: a builder created beside its
    /// owner's Gunslinger asks `wrench_builds_minisentry` of a list without it. **A list per player, in the engine's
    /// order**: `AddProvider` appends (`m_Providers.AddToTail`, `:223`) and `RemoveProvider` is `FindAndFastRemove` (`:245`),
    /// which moves the LAST provider into the removed one's place; a hook walks the list in that order. A dictionary
    /// enumerated after a remove and an add is neither.
    /// </remarks>
    private Dictionary<int, List<int>> _providers = [];

    /// <summary>
    /// Each econ entity's `m_iReapplyProvisionParity` and `m_hOldProvidee` as its last `OnDataChanged` left them, by slot.
    /// </summary>
    private readonly Dictionary<int, ProvisionState> _provisionStates = [];

    /// <summary>`g_nLocalPlayerVisionFlagsWeaponsCheck` as the last frame left it (`cdll_util.cpp:87-104`).</summary>
    private int _weaponVision;

    /// <summary>`g_nLocalPlayerVisionFlags` as the last frame left it — the flags `ValidateModelIndex` reads (`cdll_util.cpp:88`).</summary>
    private int _vision;

    /// <summary>The local player's `m_nForceVisionFilterFlags` (`c_baseplayer.h:617`).</summary>
    private int _forcedVision;

    /// <summary>`m_bWasFreezeFraming`: whether the local player was in the freeze cam at its last update.</summary>
    private bool _wasFreezeFraming;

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
    /// An econ entity's `CAttributeManager::OnDataChanged` (`attribute_manager.cpp:146-160`): `ReapplyProvision()` when
    /// `m_iReapplyProvisionParity` differs from the value before the update (review 5, item 3).
    /// </summary>
    /// <param name="item">The entity as this packet left it.</param>
    /// <param name="tfWeapon">Whether its class is a `CTFWeaponBase`, whose `ReapplyProvision` overrides the base's.</param>
    /// <param name="context">The recording.</param>
    /// <remarks>
    /// The old value is the client object's: 0 for a new one, whose `CAttributeManager` is allocated zeroed (`:115-125`), so
    /// an item created with a parity of 0 registers nothing until the server bumps it. The players' own attribute managers
    /// are not here: a player provides to nobody this build reads.
    /// </remarks>
    public void ItemChanged(EntityState item, bool tfWeapon, in WeaponContext context)
    {
        // **Not gated on a stated definition** (review 6, item 10): every `CEconEntity` has its attribute manager, and the
        // stock Bat is definition 0, which a delta from a zeroed baseline never states. An entity with no
        // `CAttributeContainer` has no parity and never reaches a change.
        if (IsPlayer(item))
        {
            // The player's own `CAttributeManager::OnDataChanged`: a parity change runs `ClearCache()` (`:157`), whatever
            // `ReapplyProvision` does — so the local player's cached `vision_opt_in_flags` goes (B873 review 9, item 6).
            int playerParity = item.Integer(PlayerParityProperty) ?? 0;
            int heldParity = _provisionStates.TryGetValue(item.EntityIndex, out ProvisionState player) ? player.Parity : 0;

            if (playerParity != heldParity)
            {
                ClearOptInCache(item.EntityIndex);
            }

            _provisionStates[item.EntityIndex] = new ProvisionState(playerParity, null);
            return;
        }

        // By name, whichever table the class declares it in (B873 review 6, item 1): an item's `CAttributeContainer` is
        // `DT_AttributeContainer` (`attribute_manager.cpp:62-74`), a player's is keyed `DT_AttributeManager` on the wire —
        // *measured*, z1800's trace: 771 `DT_AttributeContainer.m_hOuter` on wearables and weapons, 33 `DT_AttributeManager`
        // on `CTFPlayer`. Review 5 read the player's key alone, so no real item ever registered a provision.
        // Only `DT_AttributeContainer`: a player returned above, and his is the only container keyed `DT_AttributeManager`
        // (review 6's z1800 trace: 33 values, all `CTFPlayer`), so the fallback review 6 kept was dead (review 7, D180).
        int parity = item.Integer(ContainerParityProperty) ?? 0;
        ProvisionState held = _provisionStates.TryGetValue(item.EntityIndex, out ProvisionState known)
            ? known
            : new ProvisionState(0, null);

        if (parity != held.Parity)
        {
            ParityReapplications++;
            held = new ProvisionState(parity, ReapplyProvision(item, tfWeapon, held.Providee, context));

            // `ClearCache()` after `ReapplyProvision()` (`:157`), even when it returned early: the item's cache, then its
            // receivers' (`:263-270`) as `ReapplyProvision` left them — every player whose `m_Providers` holds the item, since
            // `AddProvider` and `RemoveProvider` keep the two lists together (`:224-249`). An old providee `RemoveProvider`
            // took the item from was cleared there; one it returned early for (`:239-240`) is not a receiver and is not
            // cleared (B873 review 10, item 6). Transitive no further: a player's own receivers are none this build reads,
            // and `m_hOuter`'s manager is the item's own, which `m_bPreventLoopback` stops (`:258-275`). A receiver that is
            // itself an item — whose own receivers the clear would reach next — has no TF case: the providee is the item's
            // `GetOwnerEntity()` (`C_EconEntity::ReapplyProvision`, `econ_entity.cpp:285-308`), a player for every TF item, so
            // no item receives (review 11, item 11).
            foreach ((int receiver, List<int> providers) in _providers)
            {
                if (providers.Contains(item.EntityIndex))
                {
                    ClearOptInCache(receiver);
                }
            }
        }

        _provisionStates[item.EntityIndex] = held;
    }

    /// <summary>
    /// `C_TFPlayer::OnDataChanged`'s active-weapon block (`c_tf_player.cpp:4842-4866`): when `m_hActiveWeapon` differs from
    /// `m_hOldActiveWeapon`, `UpdateClientData()` gives each weapon its client state, and a TF weapon whose state changes
    /// runs `OnActiveStateChanged` — which reapplies a `provide_on_active` weapon's provision whatever its parity (B873
    /// review 6, item 9).
    /// </summary>
    /// <param name="player">The player as this packet left him.</param>
    /// <param name="tfWeapons">The classes that are a `CTFWeaponBase`.</param>
    /// <param name="context">The recording.</param>
    /// <remarks>
    /// `C_BasePlayer::UpdateClientData` walks `m_hMyWeapons` (`c_baseplayer.cpp:2041-2049`);
    /// `CBaseCombatWeapon::UpdateClientData` (`basecombatweapon_shared.cpp:1064-1094`) takes `WEAPON_IS_ONTARGET` or
    /// `WEAPON_IS_ACTIVE` for the active weapon by the player's `m_fOnTarget`, `WEAPON_IS_CARRIED_BY_PLAYER` for the rest, and
    /// calls `OnActiveStateChanged` only when that differs from the weapon's `m_iState` — the wire's, or the client's own
    /// since. `CTFWeaponBase::OnActiveStateChanged` (`tf_weaponbase.cpp:1368-1378`) hooks `provide_on_active` and calls
    /// `ReapplyProvision()` on 1. `m_hOldActiveWeapon` starts NULL, so a created player with a weapon runs it too.
    /// *Read, not modelled here*: the speed and bodygroup halves of `OnActiveStateChanged`, which draw nothing this build
    /// sets. `m_hMyWeapons` is taken by slot, without its serial.
    /// </remarks>
    public void ActiveWeaponChanged(EntityState player, HashSet<int> tfWeapons, in WeaponContext context)
    {
        int? active = context.Entities.Resolve(player.ActiveWeaponHandle());

        // `m_hOldActiveWeapon` is a HANDLE (review 7, S2): it reads NULL once its weapon is gone, so a new weapon made in
        // the old one's slot and made active is a change. Kept as the slot with the weapon's serial.
        (int Slot, int Serial)? activeHandle = active is { } activeSlot && context.Entities.TryGet(activeSlot, out EntityState? activeWeapon)
            ? (activeSlot, activeWeapon.SerialNumber)
            : null;
        // `m_hOldActiveWeapon.Get() != m_hActiveWeapon.Get()` (`c_tf_player.cpp:4843-4846`) compares POINTERS: a handle whose
        // weapon is gone — its slot empty or holding another serial — reads NULL (review 8, item 6).
        (int Slot, int Serial)? old = !player.JustCreated
            && _oldActiveWeapons.TryGetValue(player.EntityIndex, out (int Serial, (int Slot, int Serial)? Active) held)
            && held.Serial == player.SerialNumber
            && held.Active is { } oldHandle
            && context.Entities.TryGet(oldHandle.Slot, out EntityState? oldWeapon) && oldWeapon.SerialNumber == oldHandle.Serial
                ? oldHandle
                : null;

        _oldActiveWeapons[player.EntityIndex] = (player.SerialNumber, activeHandle);

        if (old == activeHandle)
        {
            return;
        }

        int activeState = (player.Integer(OnTargetProperty) ?? 0) != 0 ? WeaponIsOnTarget : WeaponIsActive;

        foreach (int slot in player.MyWeapons())
        {
            if (!context.Entities.TryGet(slot, out EntityState? weapon))
            {
                continue;
            }

            int state = slot == active ? activeState : WeaponIsCarriedByPlayer;

            if (ClientWeaponState(weapon) == state)
            {
                continue;
            }

            _clientWeaponStates[slot] = (weapon.SerialNumber, state);

            if (tfWeapons.Contains(weapon.ClassId) && ProvidesOnActive(weapon, context))
            {
                ProvisionState provision = _provisionStates.GetValueOrDefault(slot);
                _provisionStates[slot] = provision with { Providee = ReapplyProvision(weapon, tfWeapon: true, provision.Providee, context) };
            }
        }
    }

    /// <summary>A weapon's received `m_iState` replaces the client's own (review 6, item 9).</summary>
    /// <param name="weapon">The weapon's slot.</param>
    public void WeaponStateReceived(int weapon) => _clientWeaponStates.Remove(weapon);

    /// <summary>The weapon's client `m_iState`: what `UpdateClientData` last set, until the wire's next; else the wire's.</summary>
    private int? ClientWeaponState(EntityState weapon) =>
        _clientWeaponStates.TryGetValue(weapon.EntityIndex, out (int Serial, int State) set) && set.Serial == weapon.SerialNumber
            ? set.State
            : weapon.WeaponState();

    /// <summary>`CALL_ATTRIB_HOOK_INT( iProvideMode, provide_on_active )` is 1.</summary>
    private static bool ProvidesOnActive(EntityState weapon, in WeaponContext context) =>
        (int)MathF.Round(
            context.Facts.AttributeHook(ProvideOnActive, 0f, [new AttributeSource(weapon.ItemDefinitionIndex(), EconWireOf(weapon), null)]),
            MidpointRounding.ToEven) == 1;

    /// <summary>Each player's `m_hOldActiveWeapon` as a handle (slot and serial), keyed by his slot, with his serial.</summary>
    private readonly Dictionary<int, (int Serial, (int Slot, int Serial)? Active)> _oldActiveWeapons = [];

    /// <summary>Each weapon's `m_iState` as the client's `UpdateClientData` last set it, with its serial.</summary>
    private readonly Dictionary<int, (int Serial, int State)> _clientWeaponStates = [];

    /// <summary>
    /// `ReapplyProvision()` of an econ entity and its overrides: `CTFWeaponBase`'s (`tf_weaponbase.cpp:5708-5740`),
    /// `CTFWearable`'s (`tf_item_wearable.cpp:709-720`), the base `CEconEntity`'s (`econ_entity.cpp:285-307`).
    /// </summary>
    /// <returns>`m_hOldProvidee` after it: the slot and serial of the entity provided to, or null.</returns>
    /// <remarks>
    /// A disguise weapon (`m_bDisguiseWeapon`) or disguise wearable never provides. A weapon whose `provide_on_active`
    /// hooks 1 provides only while `WEAPON_IS_ACTIVE`, and otherwise stops providing to its player owner. The base moves
    /// the provision from the old providee to `GetOwnerEntity()` when they differ. **Not modelled**:
    /// `CTFPowerupBottle`'s extra provision while active (an MvM canteen; no hook this build reads is on one).
    /// </remarks>
    private (int Slot, int Serial)? ReapplyProvision(
        EntityState item, bool tfWeapon, (int Slot, int Serial)? oldProvidee, in WeaponContext context)
    {
        // `m_bDisguiseWeapon` or `m_bDisguiseWearable`, whichever the class declares.
        if (item.OfDisguise())
        {
            return oldProvidee;
        }

        if (tfWeapon && ProvidesOnActive(item, context) && ClientWeaponState(item) != WeaponIsActive)
        {
            // `StopProvidingTo( GetPlayerOwner() ); m_hOldProvidee = NULL;`
            if (OwnerPlayer(item, context.Entities) is { } playerOwner)
            {
                RemoveProvider(playerOwner.EntityIndex, item.EntityIndex);
            }

            return null;
        }

        // `GetOwnerEntity()`, an `EHANDLE`: resolved with its serial (B231).
        (int Slot, int Serial)? owner = context.Entities.Resolve(item.Integer(OwnerEntityProperty)) is { } slot
            && context.Entities.TryGet(slot, out EntityState? found)
                ? (slot, found.SerialNumber)
                : null;

        if (owner == oldProvidee)
        {
            return oldProvidee;
        }

        if (oldProvidee is { } old)
        {
            RemoveProvider(old.Slot, item.EntityIndex);
        }

        if (owner is { } added)
        {
            // `AddProvider`: `m_Providers.AddToTail( pProvider )`.
            if (!_providers.TryGetValue(added.Slot, out List<int>? list))
            {
                _providers[added.Slot] = list = [];
            }

            list.Add(item.EntityIndex);
            ProvisionsAdded++;
            ProviderListChanges++;
            ClearOptInCache(added.Slot);
        }

        return owner;
    }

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

        return _creationModels.TryGetValue(state.EntityIndex, out (int Serial, string? Model) created) && created.Serial == state.SerialNumber
            ? created.Model
            : null;
    }

    /// <summary>`g_nLocalPlayerVisionFlagsWeaponsCheck` as the last frame computed it.</summary>
    public int WeaponVisionFlags => _weaponVision;

    /// <summary>How many times `AddProvider` ran: the build's own count, for <see cref="DemoTimeline.ProvisionsRegistered"/>.</summary>
    public int ProvisionsAdded { get; private set; }

    /// <summary>How many times an item's parity changed and `ReapplyProvision` ran for it (`attribute_manager.cpp:146-160`).</summary>
    public int ParityReapplications { get; private set; }

    /// <summary>
    /// How many times any player's `m_Providers` changed — an `AddProvider`, or a `RemoveProvider` that found its item.
    /// </summary>
    /// <remarks>
    /// **One of the two inputs of `GetVisionFilterFlags` a packet's `OnDataChanged`s can change** (B873 review 8, item 1b;
    /// corrected in review 9, item 6): the other is the local player's attribute cache, which an item's or his own parity
    /// change clears (<see cref="OptInCacheClears"/>) — the receiving frame read the cached opt-in value, the frames after
    /// hook the new attributes. His providers' items, the game rules and the freeze cam's forced flags are set before them,
    /// as the packet was applied and in his `PostDataUpdate`. So when neither count moves across them, the frames after
    /// recompute exactly what the receiving frame did.
    /// </remarks>
    public int ProviderListChanges { get; private set; }

    /// <summary>`RemoveProvider`: `m_Providers.FindAndFastRemove( pProvider )` (`attribute_manager.cpp:232-249`).</summary>
    private void RemoveProvider(int providee, int item)
    {
        if (_providers.TryGetValue(providee, out List<int>? list) && list.IndexOf(item) is var at and >= 0)
        {
            list[at] = list[^1];
            list.RemoveAt(list.Count - 1);
            ProviderListChanges++;
            ClearOptInCache(providee);
        }
    }

    /// <summary>
    /// `CAttributeManager::ClearCache()` reaching a player's manager (`attribute_manager.cpp:254-287`): his cached
    /// `vision_opt_in_flags` is gone, and the next `GetVisionFilterFlags` on him runs the hook again (B873 review 9, item 6).
    /// </summary>
    /// <param name="slot">The entity index of the player whose manager cleared.</param>
    private void ClearOptInCache(int slot)
    {
        if (_optInCaches.Remove(slot) && slot == _localSlot)
        {
            OptInCacheClears++;
        }
    }

    /// <summary>
    /// `CALL_ATTRIB_HOOK_INT( vision_opt_in_flags )` through a player's own manager cache (`m_CachedResults`, `:358-385`):
    /// the cached value while it stands, else the hook, kept (B873 review 10, item 4).
    /// </summary>
    private int CachedOptIn(EntityState player, in WeaponContext context)
    {
        if (!_optInCaches.TryGetValue(player.EntityIndex, out int flags))
        {
            flags = OptInFlags(player, context);
            _optInCaches[player.EntityIndex] = flags;
        }

        return flags;
    }

    /// <summary>
    /// Every player's cached hook result, by entity index (B873 review 10, item 4): the local player's, read each frame, and
    /// a killer's, read when the freeze cam starts (`c_baseplayer.cpp:900`) — each manager keeps its own `m_CachedResults`.
    /// </summary>
    private Dictionary<int, int> _optInCaches = [];

    /// <summary>The local player's entity index as the last computation found it; null with none.</summary>
    private int? _localSlot;

    /// <summary>
    /// How many times the local player's cached `vision_opt_in_flags` was cleared: like <see cref="ProviderListChanges"/>, an
    /// `OnDataChanged` effect the receiving frame's computation cannot see, so the frames after compute again. Another
    /// player's clear changes nothing the local player's computation reads.
    /// </summary>
    public int OptInCacheClears { get; private set; }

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
        if (_provisionStates.Remove(entityIndex, out ProvisionState state) && state.Providee is { } providee)
        {
            RemoveProvider(providee.Slot, entityIndex);
        }

        _providers.Remove(entityIndex);
        _clientWeaponStates.Remove(entityIndex);
        _oldActiveWeapons.Remove(entityIndex);
        _creationModels.Remove(entityIndex);

        // A deleted player's manager goes with its cache (review 9, item 6; review 10, item 4: any player's).
        _optInCaches.Remove(entityIndex);

        // A release is immediate (`UpdateOnRemove` as the packet is applied), so a frame that started before it finds it
        // gone too (B873 review 11, item 3).
        foreach (FrameStart start in _frameStarts)
        {
            foreach ((int receiver, List<int> list) in start.Providers)
            {
                if (list.IndexOf(entityIndex) is var at and >= 0)
                {
                    list[at] = list[^1];
                    list.RemoveAt(list.Count - 1);
                    start.Caches.Remove(receiver);
                }
            }

            start.Providers.Remove(entityIndex);
            start.Caches.Remove(entityIndex);
        }
    }

    /// <summary>
    /// The provider lists and opt-in caches as they stood after a kept record's `OnDataChanged`s — where a frame starting
    /// after it computes from (B873 review 11, item 3).
    /// </summary>
    /// <param name="Registered">The running count of registering records through it (<see cref="LocalVisionHistory.Registered"/>).</param>
    /// <param name="Read">The ordinal of its command (<see cref="LocalVisionHistory.Reads"/>).</param>
    /// <param name="Providers">Every player's `m_Providers`, copied.</param>
    /// <param name="Caches">Every player's cached hook result, copied.</param>
    private sealed record FrameStart(int Registered, int Read, Dictionary<int, List<int>> Providers, Dictionary<int, int> Caches);

    /// <summary>The frame starts a read loop can still reach, oldest first; the empty one before any registration.</summary>
    private readonly List<FrameStart> _frameStarts = [new FrameStart(0, 0, [], [])];

    /// <summary>
    /// The receiving computation of this packet as a frame that started after each earlier registering record computes it:
    /// this packet's entity state, the providers and caches as that frame start held them (B873 review 11, item 3).
    /// </summary>
    /// <param name="context">The recording as of this packet.</param>
    /// <returns>One flags per frame start that differs from the latest, by its registered count; called before <see cref="UpdateVisionFlags"/>.</returns>
    /// <remarks>
    /// **One frame reading N packets** (`cdll_client_int.cpp:2151`, `:2194`): every packet's `PostDataUpdate`, then
    /// `UpdateLocalPlayerVisionFlags` once, then the `OnDataChanged`s of the whole frame — `ProcessOnDataChangedEvents` runs
    /// once per render. So the frame's flags are the LAST packet's state with the provider lists and `m_CachedResults` as
    /// they stood before the frame's first `OnDataChanged`. **A host frame reads at most its loops' commands**
    /// (<see cref="LocalVisionHistory.HostFrameCommands"/>: 99 a loop, `CDemoPlayer::ReadPacket`, engine.dll `0x1800741e0`,
    /// and at most ⌊0.1 / interval⌋ + 1 loops, `Host_FilterTime`; B873 review 12, item 3). **A start is reachable until the
    /// next one is out of reach** (review 12, item 2): a frame whose first packet comes after start i and at or before start
    /// i+1 computes over start i, so start i goes only once start i+1 lies further back than a host frame reads.
    /// </remarks>
    public IReadOnlyList<(int Registered, LocalVisionFlags Flags)> VisionUnderFrameStarts(in WeaponContext context)
    {
        int registered = Vision.Registered;
        int read = Vision.Reads;
        int window = Vision.HostFrameCommands;

        for (int next = _frameStarts.Count - 1; next > 0; next--)
        {
            if (read - _frameStarts[next].Read > window)
            {
                _frameStarts.RemoveRange(0, next);
                break;
            }
        }

        EntityState? local = LocalPlayer(context);

        if (local is null)
        {
            return [];
        }

        bool freezeStarts = local.ObserverMode() == ObserverModes.FreezeCam && !_wasFreezeFraming;
        List<(int, LocalVisionFlags)> variants = [];

        foreach (FrameStart start in _frameStarts)
        {
            if (start.Registered >= registered || (!freezeStarts && SameFor(local.EntityIndex, start)))
            {
                continue;
            }

            (Dictionary<int, List<int>> providers, Dictionary<int, int> caches) = (_providers, _optInCaches);
            (int forced, bool wasFreezing, int vision, int weaponVision, int? localSlot, LocalVisionFlags flags) =
                (_forcedVision, _wasFreezeFraming, _vision, _weaponVision, _localSlot, Flags);

            _providers = Copy(start.Providers);
            _optInCaches = new Dictionary<int, int>(start.Caches);
            MarkFrameStartVariant(true);

            try
            {
                variants.Add((start.Registered, UpdateVisionFlags(context)));
            }
            finally
            {
                MarkFrameStartVariant(false);
            }

            (_providers, _optInCaches) = (providers, caches);
            (_forcedVision, _wasFreezeFraming, _vision, _weaponVision, _localSlot, Flags) = (forced, wasFreezing, vision, weaponVision, localSlot, flags);
        }

        return variants;
    }

    /// <summary>
    /// Whether this thread is computing a frame start's variant — a frame grouping the recording may never have had — rather
    /// than the frame's own computation: for an instrument that records the hooks the build ran (D180, a test seam).
    /// </summary>
    internal static bool ComputingFrameStartVariant => _computingFrameStartVariant;

    [ThreadStatic]
    private static bool _computingFrameStartVariant;

    private static void MarkFrameStartVariant(bool computing) => _computingFrameStartVariant = computing;

    /// <summary>Keeps the state after a registering record's `OnDataChanged`s as a frame start; called after <see cref="LocalVisionHistory.Note"/>.</summary>
    public void NoteFrameStart()
    {
        int registered = Vision.Registered;
        _frameStarts.RemoveAll(start => start.Registered == registered);
        _frameStarts.Add(new FrameStart(registered, Vision.Reads, Copy(_providers), new Dictionary<int, int>(_optInCaches)));
    }

    /// <summary>Whether a frame start holds exactly the local player's provider list and cached hook the current state does.</summary>
    private bool SameFor(int local, FrameStart start) =>
        start.Caches.TryGetValue(local, out int held) == _optInCaches.TryGetValue(local, out int current) && held == current
        && (start.Providers.GetValueOrDefault(local) ?? []).SequenceEqual(_providers.GetValueOrDefault(local) ?? []);

    private static Dictionary<int, List<int>> Copy(Dictionary<int, List<int>> providers) =>
        providers.ToDictionary(pair => pair.Key, pair => new List<int>(pair.Value));

    /// <summary>
    /// A full (non-delta) packet: the engine destroys every client entity and recreates only what the packet lists
    /// (`IClientNetworkable::SetDestroyedOnRecreateEntities`, `iclientnetworkable.h:99-101`), so every econ entity's
    /// `UpdateOnRemove` takes its provision with it and every player's `m_Providers` goes (B873 review 6, item 8). The
    /// decoder emits no `Delete` for an entity a full packet omits (`EntityDecoder.Decode` reads removals only from a delta),
    /// so <see cref="Released"/> alone reached only the listed ones.
    /// </summary>
    public void ReleasedAll()
    {
        _provisionStates.Clear();
        _providers.Clear();
        _clientWeaponStates.Clear();
        _oldActiveWeapons.Clear();
        _creationModels.Clear();

        // The local player is recreated too, so his `m_bWasFreezeFraming` and `m_nForceVisionFilterFlags` start from the
        // constructor's false and 0 (review 7, item 7; `c_baseplayer.cpp:885-935`).
        _wasFreezeFraming = false;
        _forcedVision = 0;

        // And every player's attribute manager with its cache (review 9, item 6; review 10, item 4) — for a frame that
        // started before the packet too, since the release is immediate (review 11, item 3).
        _optInCaches.Clear();

        foreach (FrameStart start in _frameStarts)
        {
            start.Providers.Clear();
            start.Caches.Clear();
        }
    }

    /// <summary>
    /// The local player's freeze cam (`c_baseplayer.cpp:885-934`, in its `PostDataUpdate`) and then
    /// `UpdateLocalPlayerVisionFlags` (`cdll_util.cpp:94-104`): both of a packet's frame, between its `PostDataUpdate`s
    /// and its `OnDataChanged`s (B873 review 5, item 1).
    /// </summary>
    /// <param name="context">The recording as of this packet.</param>
    /// <remarks>
    /// **The order is `OnRenderStart`'s** (`cdll_client_int.cpp:2135-2194`): `UpdateLocalPlayerVisionFlags()` at `:2151`,
    /// `ProcessOnDataChangedEvents()` at `:2194`, both after the frame's packets have run their `PostDataUpdate`s. So a
    /// packet's `OnDataChanged`s translate with flags from that packet's own state and the providers registered through
    /// the packet before, and the next packet's `PostDataUpdate`s read those same flags. The freeze cam's forced flags are
    /// set in the local player's `PostDataUpdate` — the killer read as the decoded packet left him, his providers those of
    /// the packet before, as here — and reach a weapon only through this computation.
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
    /// <returns>The computation, for <see cref="LocalVisionHistory.Note"/>.</returns>
    public LocalVisionFlags UpdateVisionFlags(in WeaponContext context)
    {
        EntityState? local = LocalPlayer(context);
        bool freezeFraming = local?.ObserverMode() == ObserverModes.FreezeCam;

        if (freezeFraming && !_wasFreezeFraming)
        {
            // `m_nForceVisionFilterFlags = player->GetVisionFilterFlags()` of the observer target, a player — through the
            // killer's OWN manager cache, in the local player's `PostDataUpdate` (`c_baseplayer.cpp:900`): a clear this packet's
            // `OnDataChanged`s make on him runs after (`cdll_client_int.cpp:2194`; `c_tf_player.cpp:4471`,
            // `econ_entity.cpp:1032`), so this read finds what his cache held (B873 review 10, item 4).
            _forcedVision = context.Entities.Resolve(local!.ObserverTargetHandle()) is { } target
                && context.Entities.TryGet(target, out EntityState? killer) && IsPlayer(killer)
                    ? VisionFilterFlags(context, CachedOptIn(killer, context))
                    : 0;
        }
        else if (!freezeFraming && _wasFreezeFraming)
        {
            _forcedVision = 0;
        }

        _wasFreezeFraming = freezeFraming;

        // `g_nLocalPlayerVisionFlags = GetVisionFilterFlags( false )`; the weapons' check returns the forced flags first
        // (`if ( bWeaponsCheck && m_nForceVisionFilterFlags != 0 )`, `c_tf_player.cpp:8048-8051`), else the same flags.
        // The local player's hook result comes from his manager's cache while it stands (`attribute_manager.cpp:358-385`), so
        // the frame that reads a parity change still sees the old value; its `OnDataChanged` clears it (review 9, item 6).
        _localSlot = local?.EntityIndex;
        _vision = local is null ? 0 : VisionFilterFlags(context, CachedOptIn(local, context));
        _weaponVision = local is not null && _forcedVision != 0 ? _forcedVision : _vision;

        // `if ( GetTeamNumber() == TEAM_SPECTATOR )` of the local player, where the watcher's `tf_spectate_pyrovision` joins
        // (`c_tf_player.cpp:8080-8087`): kept beside the flags so the view adds the cvar per frame (review 6, item 3).
        Flags = new LocalVisionFlags(_vision, local?.Team() == SpectatorTeam, local is null ? 0 : _forcedVision);

        return Flags;
    }

    /// <summary>The last computation's flags, without the cvar: what an `OnDataChanged` running now translates with.</summary>
    public LocalVisionFlags Flags { get; private set; }

    /// <summary>
    /// The local player's vision flags as each frame computed them, without the watcher's `tf_spectate_pyrovision`, which
    /// the view adds (B873 review 6, items 2-3).
    /// </summary>
    public LocalVisionHistory Vision { get; } = new();

    /// <summary>`g_nLocalPlayerVisionFlags` as the last frame computed it: what `ValidateModelIndex` reads (review 5, item 5).</summary>
    public int VisionFlags => _vision;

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

        bool localsOwnInFirstPerson = call.FirstPerson && !call.Context.IsSourceTv
            && call.Owner is { } holder && holder == call.Context.RecorderSlot + 1;

        // `if ( overrideModelIndex != -1 && overrideModelIndex != GetModelIndex() ) SetModelIndex( overrideModelIndex )`:
        // compared with the client's `m_nModelIndex`, which an override's pointer leaves alone (review 5, item 5).
        if (localsOwnInFirstPerson || !known || world is null
            || string.Equals(world, call.Track.ClientModelIndex, StringComparison.Ordinal))
        {
            return null;
        }

        call.Track.ClientModelIndex = world;

        return string.Equals(world, call.Track.HeldModel, StringComparison.Ordinal) ? null : world;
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
    /// pickup validated under Pyro at an update draws its wire model again once the flag goes. **Not modelled**: the VR
    /// headset's alternate model (`:457-471`, `m_bUsingVRHeadset` and the item's `GetPlayerDisplayModelAlt`), filed (B882).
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
            : new VisionModels(halloween, pyro, rome, none, world, worldPyro, null, parachuteOwner, open, closed, wireModel);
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
        state.Integer(OverrideKeys[mode]) is > 0 and var index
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

    /// <summary>The B.A.S.E. Jumper's two packs, as `CTFWearable::GetWorldModelIndex` names them (`tf_item_wearable.cpp:475-476`).</summary>
    private const string ParachuteOpenModel = "models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack_open.mdl";

    private const string ParachuteClosedModel = "models/workshop/weapons/c_models/c_paratooper_pack/c_paratrooper_pack.mdl";

    /// <summary>
    /// `C_TFWeaponBuilder::PostDataUpdate` at creation, and what later updates do to it (B873 reviews 2-3).
    /// </summary>
    /// <param name="call">The weapon's update.</param>
    /// <param name="restatesViewModel">Whether this update carried `m_iViewModelIndex`.</param>
    /// <remarks>
    /// **At `DATA_UPDATE_CREATED`**: `m_iViewModelIndex = CBaseEntity::PrecacheModel( GetViewModel( 0 ) )` for a non-empty
    /// name (`c_tf_weapon_builder.cpp:175-190`) — on the client `PrecacheModel` is `modelinfo->GetModelIndex( name )`
    /// (`c_baseentity.cpp:4730-4733`), -1 for a name the tables lack, the NULL pointer (review 3, item 8). **Only then**: a
    /// later update that RECEIVES `m_iViewModelIndex` writes the wire's value over it — a delta that carries it, or any PVS
    /// re-entry, which decodes the baseline and its delta whether or not the delta names the field (review 4, item 2; the
    /// review-3 wording, a re-entry "restating" the value, read the delta alone and was wrong).
    /// </remarks>
    public static void NoteViewModel(ref WeaponCall call, bool restatesViewModel)
    {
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
    private bool WorldModelIndex(ref WeaponCall call, EntityState weapon, ScenePropTrack? track, out string? model)
    {
        ModelPrecache precache = call.Context.Precache;

        if (string.Equals(weapon.ClassName, StickBombClass, StringComparison.Ordinal))
        {
            model = Index(weapon.Detonated() == 1 ? CaberBroken : CaberNormal, precache);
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
                    ref call, disguiseWeapon, call.Context.Tracks.GetValueOrDefault(disguise), out model);
            }
        }

        model = Translate(cached, call.Context);
        call.TranslatedFrom = cached;
        return true;
    }

    /// <summary>`m_iCachedModelIndex` of a weapon (`tf_weaponbase.cpp:3597-3607`): computed while it is 0, then kept.</summary>
    /// <remarks>
    /// **Three states on the track** (<see cref="ScenePropTrack.CachedWorldModel"/>): null while it is 0 — the constructor's
    /// (`:335`), or an empty name's when the precache's entry 0 is "" — so it is asked again; "" for -1, kept for good; a
    /// path. `GetModelIndex` returns -1 for a name neither the precache, `DynamicModels` nor the client's own dynamic models
    /// hold (`engine.dll`, read 2026-11-27: `CModelInfoClient::GetModelIndex` is a lookup in each, no registration), so a
    /// name the precache gains only later stays -1 here, as the engine keeps it. **No install and no wire world model** is
    /// no answer at all, which leaves the cache at 0 to be asked next time — the build's own state, not the engine's.
    /// Asked once per update for <paramref name="call"/>'s own weapon, whichever of the two calls comes first.
    /// </remarks>
    private static bool CachedWorldModel(ref WeaponCall call, EntityState weapon, ScenePropTrack? track, out string? cached)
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
            bool known = GetWorldModel(weapon, call.Context, question, out string? named);

            if (own)
            {
                (call.WorldModelAsked, call.WorldModelKnown, call.WorldModelNamed) = (true, known, named);
            }
            else if (!known)
            {
                cached = null;
                return false;
            }
            else
            {
                return Cache(track, Index(named, call.Context.Precache), out cached);
            }
        }

        if (!call.WorldModelKnown)
        {
            cached = null;
            return false;
        }

        return Cache(track, Index(call.WorldModelNamed, call.Context.Precache), out cached);
    }

    /// <summary>Keeps a computed index unless it is 0 (an empty name's), and answers it.</summary>
    private static bool Cache(ScenePropTrack? track, string? index, out string? cached)
    {
        if (index is not { Length: 0 } && track is not null)
        {
            track.CachedWorldModel = index ?? string.Empty;
        }

        cached = index;
        return true;
    }

    /// <summary>`GetWorldModel()` (B873, review 2 items 2 and 6; review 3 item 4).</summary>
    /// <remarks>
    /// **The script's answer is on the wire** when the item is invalid: `CBaseCombatWeapon::GetWorldModel` is the script's
    /// `szWorldModel` (`basecombatweapon_shared.cpp:339-342`), which the server's `Precache` indexed into the networked
    /// `m_iWorldModelIndex` (`:248-318`), so the demo's own index is preferred to the install's script; with no install at
    /// all the wire's index is the best answer there is.
    /// </remarks>
    private static bool GetWorldModel(EntityState weapon, in WeaponContext context, WeaponModelQuestion question, out string? named)
    {
        WeaponModelAnswer? answer = context.Facts.WeaponWorldModel(question);
        string? wire = weapon.WorldModelIndex() is { } index ? context.Precache.Path(ModelPrecache.Unpack(index, context.Protocol)) : null;

        if (answer is not { FromScript: false } && !string.IsNullOrEmpty(wire))
        {
            named = wire;
            return true;
        }

        named = answer?.Path;
        return answer is not null;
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

        string? translated = (_weaponVision & PyroVision) != 0 && row.Pyro is not null ? row.Pyro : row.Plain;

        return translated is null || GameRules(context.Entities) is null
            ? model
            : Index(translated, context.Precache);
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

    /// <summary>
    /// `C_TFPlayer::GetVisionFilterFlags( false )` of a player (`c_tf_player.cpp:8028-8105`), with the local player's
    /// forced flags left to the caller.
    /// </summary>
    /// <param name="context">The recording.</param>
    /// <param name="optIn">The opt-in hook's result for the player asked, through his own cache (<see cref="CachedOptIn"/>).</param>
    /// <remarks>
    /// <list type="bullet">
    /// <item>`vision_opt_in_flags` hooked on the player: its own list, then what provides to it (<see cref="Sources"/>).</item>
    /// <item>For the local player on `TEAM_SPECTATOR`, `tf_spectate_pyrovision` — the WATCHER's cvar (`:8080-8087`), read
    /// every frame: added by the view (<see cref="LocalVisionHistory.At"/>), never here (review 6, item 3).</item>
    /// <item>`TF_VISION_FILTER_HALLOWEEN` while `IsHolidayActive( kHoliday_HalloweenOrFullMoon )` (`:8092-8095`), for ANY
    /// player — so a killer's forced flags carry it, and a nonzero forced value replaces the recorder's own (`:8048`): a
    /// holiday-only killer suppresses the recorder's Pyrovision (B873 review 5, item 2; review 4's deletion of the bit, on
    /// "no reader tests it", missed that the bit makes the forced value nonzero). `ValidateModelIndex` tests it too.</item>
    /// <item>`TF_VISION_FILTER_ROME` under MvM, `IsSharedVisionAvailable( TF_VISION_FILTER_ROME )` and
    /// `tf_romevision_opt_in` (`:8098-8103`) — **never set with no game coordinator**, *read*: the shared vision flags
    /// start at `TF_VISION_FILTER_NONE` (`tf_shared_content_manager.cpp`, `Init`), and `OfferSharedVision` is called only
    /// from `CTFPlayerInventory::SOCreated` for a Hardy Laurel (`tf_item_inventory.cpp:1271-1290`, `CLIENT_DLL`), a
    /// coordinator inventory event a demo viewer never receives — the same class of answer as the taunt slot. (Review 5
    /// said "no caller"; clangd had not indexed that file — review 6, item 5, PowerShell `Select-String`.) The Rome bit
    /// still arrives through the opt-in hook: the Hardy Laurel's `vision opt in flags` is 4. Not modelled (D180);
    /// `Build_TheKillersHolidayAndRomeBits_AreTheEnginesInTheForcedFlags` pins the answer.</item>
    /// <item>`tf_replay_pyrovision` replaces all of it only under `IsPlayingReplayDemo()`, the replay system's playback,
    /// which `playdemo` is not.</item>
    /// </list>
    /// </remarks>
    private static int VisionFilterFlags(in WeaponContext context, int optIn)
    {
        int flags = optIn;

        // The local spectator's `tf_spectate_pyrovision` is the WATCHER's, read every frame (`:8083`): the view adds it
        // (`LocalVisionHistory.At`), so the build never depends on it (B873 review 6, item 3).
        // `TFGameRules()->IsHolidayActive(…)`: no game rules, no holiday.
        if (GameRules(context.Entities) is not null
            && context.Facts.HalloweenOrFullMoon(context.ServerConVar, MapHolidayType(context.Entities)))
        {
            flags |= HalloweenVision;
        }

        return flags;
    }

    /// <summary>`CALL_ATTRIB_HOOK_INT_ON_OTHER( this, nVisionOptInFlags, vision_opt_in_flags )`, uncached.</summary>
    private static int OptInFlags(EntityState player, in WeaponContext context) =>
        (int)MathF.Round(context.Facts.AttributeHook(VisionOptInFlags, 0f, Sources(player, context)), MidpointRounding.ToEven);

    /// <summary>`m_nMapHolidayType` (tf_gamerules.h:595), 0 when unsent.</summary>
    internal static int MapHolidayType(EntityStateTable entities) => GameRules(entities)?.Integer(MapHolidayTypeProperty) ?? 0;

    /// <summary>The game rules proxy, or null before it exists — `GameRules()` is null until then.</summary>
    private static EntityState? GameRules(EntityStateTable entities)
    {
        using IEnumerator<EntityState> rules = entities.OfClass(GameRulesClass).GetEnumerator();

        return rules.MoveNext() ? rules.Current : null;
    }

    /// <summary>An item entity's networked attribute inputs; null when it states none (B252).</summary>
    /// <param name="item">The item entity.</param>
    /// <returns>The wire, or null.</returns>
    internal static EconAttributeWire? EconWireOf(EntityState item)
    {
        IReadOnlyList<EconAttributeValue> local = item.EconAttributes(EconAttributeList.Local);
        IReadOnlyList<EconAttributeValue> forDemos = item.EconAttributes(EconAttributeList.NetworkedForDemos);

        return local.Count > 0 || forDemos.Count > 0
            ? new EconAttributeWire(local, forDemos, DemoTimeline.ItemIdOf(item) != SceneItem.InvalidItemId)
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

        return new WeaponModelQuestion(
            weapon.ClassName,
            weapon.ItemDefinitionIndex(),
            EconWireOf(weapon),
            player is null ? null : player.PlayerClass() ?? 0,
            player?.Team() ?? 0,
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
    /// — registered by an `OnDataChanged` before now (<see cref="_providers"/>, reviews 4-5) — in the list's order.
    /// </summary>
    /// <remarks>
    /// **No serial check**: a slot's new object releases the old one's provision as the packet is applied
    /// (<see cref="Released"/>), so every index listed is the object that registered it.
    /// </remarks>
    private static List<AttributeSource> Sources(EntityState player, in WeaponContext context)
    {
        List<AttributeSource> sources = [new AttributeSource(null, null, player.EconAttributes(EconAttributeList.Local))];

        if (context.Weapons._providers.TryGetValue(player.EntityIndex, out List<int>? providers))
        {
            foreach (int index in providers)
            {
                // Definition 0 when unstated: the stock Bat a zeroed baseline never names (review 6, item 10).
                if (context.Entities.TryGet(index, out EntityState? item))
                {
                    sources.Add(new AttributeSource(item.ItemDefinitionIndex() ?? 0, EconWireOf(item), null));
                }
            }
        }

        return sources;
    }

    /// <summary>
    /// `TranslateEffectForVisionFilter`'s `"weapons"` block (`tf_gamerules.cpp:17405-17424`): a name, its `"0"` translation and
    /// its `"1"` (`TF_VISION_FILTER_PYRO`) one.
    /// </summary>
    private static readonly Dictionary<string, (string? Plain, string? Pyro)> WeaponTranslations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["models/weapons/c_models/c_rainblower/c_rainblower.mdl"] =
            ("models/weapons/c_models/c_flamethrower/c_flamethrower.mdl", "models/weapons/c_models/c_rainblower/c_rainblower.mdl"),
        ["models/weapons/c_models/c_lollichop/c_lollichop.mdl"] =
            ("models/weapons/w_models/w_fireaxe.mdl", "models/weapons/c_models/c_lollichop/c_lollichop.mdl"),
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

    /// <summary>`WEAPON_IS_CARRIED_BY_PLAYER`, `WEAPON_IS_ACTIVE`, `WEAPON_IS_ONTARGET` (`shareddefs.h:294-298`).</summary>
    private const int WeaponIsCarriedByPlayer = 1;

    private const int WeaponIsActive = 2;

    private const int WeaponIsOnTarget = 0x40;

    /// <summary>`m_fOnTarget`, sent to the local player alone (`player.cpp:8117`, `:8132`).</summary>
    private const string OnTargetProperty = "DT_LocalPlayerExclusive.m_fOnTarget";

    private const string ProvideOnActive = "provide_on_active";

    private const string ContainerParityProperty = "DT_AttributeContainer.m_iReapplyProvisionParity";

    /// <summary>A player's own manager's parity: keyed `DT_AttributeManager` on the wire (z1800's trace, review 6).</summary>
    private const string PlayerParityProperty = "DT_AttributeManager.m_iReapplyProvisionParity";


    private const string OwnerEntityProperty = "DT_BaseEntity.m_hOwnerEntity";

    private const string SetWeaponMode = "set_weapon_mode";

    private const string VisionOptInFlags = "vision_opt_in_flags";

    /// <summary>`TF_WEAPON_BUBBLE_WAND_MODEL` (`tf_weapon_flamethrower.cpp:148`).</summary>
    private const string BubbleWandModel = "models/player/items/pyro/mtp_bubble_wand.mdl";

    /// <summary>`TF_WEAPON_TAUNT_FRONTIER_JUSTICE_GUITAR_MODEL` (`tf_shareddefs.h:181`).</summary>
    private const string GuitarModel = "models/player/items/engineer/guitar.mdl";

    /// <summary>`TF_WEAPON_STICKBOMB_NORMAL_MODEL`, `_BROKEN_MODEL` (`tf_weapon_bottle.cpp:97-98`).</summary>
    private const string CaberNormal = "models/workshop/weapons/c_models/c_caber/c_caber.mdl";

    private const string CaberBroken = "models/workshop/weapons/c_models/c_caber/c_caber_exploded.mdl";

    private const string StickBombClass = "CTFStickBomb";

    private const string RevengeShotgunClass = "CTFShotgun_Revenge";

    private const string BuilderClass = "CTFWeaponBuilder";

    private const string SapperClass = "CTFWeaponSapper";

    /// <summary>`CTFFlameThrower` and its one subclass.</summary>
    private static readonly HashSet<string> FlameThrowerClasses = new(StringComparer.Ordinal) { "CTFFlameThrower", "CTFWeaponFlameBall" };

    private const string PlayerClass = "CTFPlayer";

    private const string GameRulesClass = "CTFGameRulesProxy";

    private const string MapHolidayTypeProperty = "DT_TFGameRules.m_nMapHolidayType";

    private const string TauntIndexProperty = "DT_TFPlayerShared.m_iTauntIndex";

    private const string DisguiseWeaponProperty = "DT_TFPlayerShared.m_hDisguiseWeapon";

    private const string ActiveTauntSlotProperty = "DT_TFPlayer.m_nActiveTauntSlot";

    private const string TauntItemProperty = "DT_TFPlayer.m_iTauntItemDefIndex";

    private const string ItemInitializedProperty = "DT_ScriptCreatedItem.m_bInitialized";

    /// <summary>A player's taunt item: the two inputs as last seen, and the view.</summary>
    private readonly record struct TauntItem(int Serial, int Slot, int Definition, int? View);

    /// <summary>An econ entity's `m_iOldReapplyProvisionParity` and `m_hOldProvidee`, as its last `OnDataChanged` left them.</summary>
    private readonly record struct ProvisionState(int Parity, (int Slot, int Serial)? Providee);
}

/// <summary>The recording as one update finds it, for <see cref="TfWeaponModels"/>.</summary>
internal readonly record struct WeaponContext(
    EntityStateTable Entities,
    ModelPrecache Precache,
    Dictionary<int, ScenePropTrack> Tracks,
    int Protocol,
    int? RecorderSlot,
    bool IsSourceTv,
    Func<string, string?> ServerConVar,
    IModelFacts Facts,
    TfWeaponModels Weapons);

/// <summary>One TF weapon update: its inputs, and what it asked the install, so neither is asked twice (review 3, item 11).</summary>
internal struct WeaponCall(EntityState state, ScenePropTrack track, int? owner, bool firstPerson, WeaponContext context)
{
    /// <summary>The weapon.</summary>
    public EntityState State { get; } = state;

    /// <summary>Its track.</summary>
    public ScenePropTrack Track { get; } = track;

    /// <summary>`GetOwner()`'s slot, resolved with its serial.</summary>
    public int? Owner { get; } = owner;

    /// <summary>`!pOwner->ShouldDrawThisPlayer()`.</summary>
    public bool FirstPerson { get; } = firstPerson;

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
}
