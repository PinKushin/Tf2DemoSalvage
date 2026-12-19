using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What a client entity's `OnDataChanged`s and the local player's vision computation read of it, as one packet left it
/// (B873 review 12d): the input <see cref="VisionStep"/> runs on, recorded by the build and replayed by the playback side.
/// </summary>
/// <param name="Slot">The entity index.</param>
/// <param name="Serial">The client object's serial.</param>
/// <param name="Player">Whether it is a `CTFPlayer`.</param>
/// <param name="Parity">
/// `m_iReapplyProvisionParity`: a player's `DT_AttributeManager`'s, an item's `DT_AttributeContainer`'s
/// (`attribute_manager.cpp:62-74`); 0 when unsent.
/// </param>
/// <param name="TfWeapon">Whether its class is a `CTFWeaponBase`, whose `ReapplyProvision` overrides the base's.</param>
/// <param name="Disguise">`m_bDisguiseWeapon` or `m_bDisguiseWearable`: it never provides.</param>
/// <param name="ProvidesOnActive">`CALL_ATTRIB_HOOK_INT( iProvideMode, provide_on_active )` is 1.</param>
/// <param name="OwnerEntity">`m_hOwnerEntity` as the wire carried it: `GetOwnerEntity()`, the providee.</param>
/// <param name="WeaponOwner">A weapon's `m_hOwner`: `GetPlayerOwner()`.</param>
/// <param name="WireState">A weapon's received `m_iState`.</param>
/// <param name="Source">
/// Its attribute source: an item's definition (0 when unstated) and wire, a player's own `m_AttributeList`.
/// </param>
/// <param name="ActiveWeapon">A player's `m_hActiveWeapon` as the wire carried it.</param>
/// <param name="OnTarget">A player's `m_fOnTarget`.</param>
/// <param name="MyWeapons">A player's `m_hMyWeapons`, by slot.</param>
/// <param name="Team">A player's team.</param>
/// <param name="FreezeCam">Whether a player's observer mode is `OBS_MODE_FREEZECAM`.</param>
/// <param name="ObserverTarget">A player's `m_hObserverTarget` as the wire carried it.</param>
public readonly record struct VisionEntity(
    int Slot,
    int Serial,
    bool Player,
    int Parity,
    bool TfWeapon,
    bool Disguise,
    bool ProvidesOnActive,
    int? OwnerEntity,
    int? WeaponOwner,
    int? WireState,
    AttributeSource Source,
    int? ActiveWeapon,
    bool OnTarget,
    IReadOnlyList<int> MyWeapons,
    int Team,
    bool FreezeCam,
    int? ObserverTarget)
{
    /// <summary>Structural: the build records an entity's facts only when they changed, and the lists are fresh each read.</summary>
    /// <param name="other">The other facts.</param>
    /// <returns>Whether every input equals.</returns>
    public bool Equals(VisionEntity other) =>
        Slot == other.Slot && Serial == other.Serial && Player == other.Player && Parity == other.Parity
        && TfWeapon == other.TfWeapon && Disguise == other.Disguise && ProvidesOnActive == other.ProvidesOnActive
        && OwnerEntity == other.OwnerEntity && WeaponOwner == other.WeaponOwner && WireState == other.WireState
        && Source.Item == other.Source.Item && Equals(Source.Wire, other.Source.Wire)
        && (Source.Own ?? []).SequenceEqual(other.Source.Own ?? [])
        && ActiveWeapon == other.ActiveWeapon && OnTarget == other.OnTarget
        && (MyWeapons ?? []).SequenceEqual(other.MyWeapons ?? [])
        && Team == other.Team && FreezeCam == other.FreezeCam && ObserverTarget == other.ObserverTarget;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Slot, Serial, Parity, ActiveWeapon, WireState, Team, FreezeCam);
}

/// <summary>What one recorded input to <see cref="VisionStep"/> is.</summary>
public enum VisionInputKind
{
    /// <summary>An entity's facts as a packet left them (<see cref="VisionInput.Entity"/>).</summary>
    Entity,

    /// <summary>The client object in a slot released, as the packet is applied (`UpdateOnRemove`).</summary>
    Released,

    /// <summary>A full packet: every client object released.</summary>
    ReleasedAll,

    /// <summary>A weapon's `m_iState` received, which replaces the client's own.</summary>
    StateReceived,

    /// <summary>`IsHolidayActive( kHoliday_HalloweenOrFullMoon )` changed (<see cref="VisionInput.On"/>).</summary>
    Holiday,

    /// <summary>The local player's slot changed; -1 for none.</summary>
    LocalSlot,

    /// <summary>
    /// An entity in the packet whose facts did not change: its `OnDataChanged` is queued all the same (B873 review 13b,
    /// item 3).
    /// </summary>
    Updated,
}

/// <summary>One recorded input to <see cref="VisionStep"/>, in command order.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Slot">The slot it names.</param>
/// <param name="Entity">The facts, for <see cref="VisionInputKind.Entity"/>.</param>
/// <param name="On">The holiday, for <see cref="VisionInputKind.Holiday"/>.</param>
public readonly record struct VisionInput(VisionInputKind Kind, int Slot = 0, VisionEntity Entity = default, bool On = false);

/// <summary>
/// `CAttributeManager::OnDataChanged`, `C_TFPlayer::OnDataChanged`'s active-weapon block, the freeze cam's forced flags and
/// `UpdateLocalPlayerVisionFlags`, over recorded facts (B873 review 12d): one machine, run by the build once per tick for
/// its own model choices and by the playback side once per render.
/// </summary>
/// <remarks>
/// **`OnDataChanged` runs once per render** (`ProcessOnDataChangedEvents`, `cdll_client_int.cpp:2194`, its only caller),
/// and `OnPreDataChanged` once per render for an entity's first data-change event (`C_BaseEntity::PreDataUpdate`,
/// `c_baseentity.cpp:2153-2157`) — so the parity snapshot is the value at the previous render and an item whose owner goes
/// A→B→C inside one render moves A→C once. Which commands one render reads is the playback's to say: one read loop while
/// skipping, one host frame while playing. **Packet effects are immediate**: a release (`UpdateOnRemove` as the packet is
/// applied), a received `m_iState`, and the local player's `PostDataUpdate` freeze cam (`c_baseplayer.cpp:885-905`) run in
/// command order, whatever render reads them.
/// </remarks>
internal sealed class VisionStep(IModelFacts facts)
{
    /// <summary>Every client entity's facts, by slot: the step's entity list.</summary>
    private readonly Dictionary<int, VisionEntity> _entities = [];

    /// <summary>Each player's `m_Providers`, by his slot, in the list's own order (`AddToTail`, `FindAndFastRemove`).</summary>
    private readonly Dictionary<int, List<int>> _providers = [];

    /// <summary>Each econ entity's `m_iOldReapplyProvisionParity` and `m_hOldProvidee`, as its last `OnDataChanged` left them.</summary>
    private readonly Dictionary<int, ProvisionState> _provisionStates = [];

    /// <summary>Each player's `m_hOldActiveWeapon` as a handle (slot and serial), keyed by his slot, with his serial.</summary>
    private readonly Dictionary<int, (int Serial, (int Slot, int Serial)? Active)> _oldActiveWeapons = [];

    /// <summary>Each weapon's `m_iState` as the client's `UpdateClientData` last set it, with its serial.</summary>
    private readonly Dictionary<int, (int Serial, int State)> _clientWeaponStates = [];

    /// <summary>Every player's cached `vision_opt_in_flags` (`m_CachedResults`), by slot.</summary>
    private readonly Dictionary<int, int> _optInCaches = [];

    /// <summary>The entities whose data changed since the last `OnDataChanged`s, in the order each first changed.</summary>
    private readonly List<int> _changed = [];

    private readonly HashSet<int> _queued = [];

    /// <summary>The cache fills the last render made, committed with its `OnDataChanged`s.</summary>
    private readonly List<(int Slot, int Flags)> _fills = [];

    private int? _local;

    private bool _localUpdated;

    private bool _holiday;

    /// <summary>The local player's `m_nForceVisionFilterFlags` (`c_baseplayer.h:617`).</summary>
    private int _forcedVision;

    /// <summary>`m_bWasFreezeFraming`.</summary>
    private bool _wasFreezeFraming;

    /// <summary>How many times `AddProvider` ran.</summary>
    public int ProvisionsAdded { get; private set; }

    /// <summary>How many times an item's parity changed and `ReapplyProvision` ran for it.</summary>
    public int ParityReapplications { get; private set; }

    /// <summary>The last render's flags, without the cvar.</summary>
    public LocalVisionFlags Flags { get; private set; }

    /// <summary>`g_nLocalPlayerVisionFlags` as the last render computed it.</summary>
    public int Vision { get; private set; }

    /// <summary>`g_nLocalPlayerVisionFlagsWeaponsCheck` as the last render computed it.</summary>
    public int WeaponVision { get; private set; }

    /// <summary>One recorded input, in command order.</summary>
    /// <param name="input">The input.</param>
    public void Apply(in VisionInput input)
    {
        switch (input.Kind)
        {
            case VisionInputKind.Entity:
                _entities[input.Entity.Slot] = input.Entity;
                Queue(input.Entity.Slot);
                break;
            case VisionInputKind.Updated:
                Queue(input.Slot);
                break;
            case VisionInputKind.Released:
                Released(input.Slot);
                break;
            case VisionInputKind.ReleasedAll:
                ReleasedAll();
                break;
            case VisionInputKind.StateReceived:
                _clientWeaponStates.Remove(input.Slot);
                break;
            case VisionInputKind.Holiday:
                _holiday = input.On;
                break;
            default:
                _local = input.Slot >= 0 ? input.Slot : null;
                break;
        }
    }

    /// <summary>An entity's `PostDataUpdate`: its `OnDataChanged` queued, once per render, in the order each first came.</summary>
    private void Queue(int slot)
    {
        _localUpdated |= slot == _local;

        if (_queued.Add(slot))
        {
            _changed.Add(slot);
        }
    }

    /// <summary>
    /// The end of a packet's `PostDataUpdate`s: the local player's freeze cam (`c_baseplayer.cpp:885-934`), which reads the
    /// killer as the packet left him, through the killer's OWN cache (`:900`; B873 review 10, item 4).
    /// </summary>
    public void EndPacket()
    {
        if (!_localUpdated)
        {
            return;
        }

        _localUpdated = false;

        bool freezeFraming = LocalEntity() is { FreezeCam: true };

        if (freezeFraming && !_wasFreezeFraming)
        {
            // `m_nForceVisionFilterFlags = player->GetVisionFilterFlags()` of the observer target, a player.
            _forcedVision = Live(LocalEntity()!.Value.ObserverTarget) is { } target
                && _entities.TryGetValue(target.Slot, out VisionEntity killer) && killer.Player
                    ? VisionFilterFlags(CachedOptIn(killer))
                    : 0;
        }
        else if (!freezeFraming && _wasFreezeFraming)
        {
            _forcedVision = 0;
        }

        _wasFreezeFraming = freezeFraming;
    }

    /// <summary>
    /// `UpdateLocalPlayerVisionFlags` (`cdll_util.cpp:94-104`, `cdll_client_int.cpp:2151`): one render's computation, before
    /// its `OnDataChanged`s. A hook the cache does not hold is computed and its fill held until <see cref="CommitRender"/>,
    /// so a render the playback replaces leaves no fill behind.
    /// </summary>
    /// <param name="spectatePyrovision">
    /// The watcher's `tf_spectate_pyrovision` as this render reads it, which <see cref="Vision"/> and
    /// <see cref="WeaponVision"/> include (<see cref="LocalVisionFlags.With"/>); the timeline's build reads none.
    /// </param>
    /// <returns>The flags, without the watcher's cvar.</returns>
    public LocalVisionFlags Render(bool spectatePyrovision = false)
    {
        _fills.Clear();
        VisionEntity? local = LocalEntity();
        int vision = 0;

        if (local is { } player)
        {
            if (!_optInCaches.TryGetValue(player.Slot, out int optIn))
            {
                optIn = OptInFlags(player);
                _fills.Add((player.Slot, optIn));
            }

            vision = VisionFilterFlags(optIn);
        }

        Flags = new LocalVisionFlags(vision, local?.Team == SpectatorTeam, local is null ? 0 : _forcedVision);
        (Vision, WeaponVision) = Flags.With(spectatePyrovision);

        return Flags;
    }

    /// <summary>The last render's cache fills: `m_CachedResults` keeps the first value computed after a clear.</summary>
    public void CommitRender()
    {
        foreach ((int slot, int flags) in _fills)
        {
            _optInCaches.TryAdd(slot, flags);
        }

        _fills.Clear();
    }

    /// <summary>`ProcessOnDataChangedEvents` (`:2194`): every changed entity's `OnDataChanged`, in the order each first changed.</summary>
    public void DataChangedAll()
    {
        foreach (int slot in _changed)
        {
            DataChanged(slot);
        }

        ClearChanged();
    }

    /// <summary>
    /// A copy of every piece of state, which goes on exactly as this step would: a skip's checkpoint (B873 review 13,
    /// item 2). The entity facts are immutable; each player's provider list is copied.
    /// </summary>
    /// <returns>The copy.</returns>
    public VisionStep Clone()
    {
        VisionStep copy = new(facts)
        {
            _local = _local,
            _localUpdated = _localUpdated,
            _holiday = _holiday,
            _forcedVision = _forcedVision,
            _wasFreezeFraming = _wasFreezeFraming,
            ProvisionsAdded = ProvisionsAdded,
            ParityReapplications = ParityReapplications,
            Flags = Flags,
            Vision = Vision,
            WeaponVision = WeaponVision,
        };

        foreach ((int slot, VisionEntity entity) in _entities)
        {
            copy._entities.Add(slot, entity);
        }

        foreach ((int slot, List<int> providers) in _providers)
        {
            copy._providers.Add(slot, [.. providers]);
        }

        foreach ((int slot, ProvisionState state) in _provisionStates)
        {
            copy._provisionStates.Add(slot, state);
        }

        foreach ((int slot, (int, (int, int)?) old) in _oldActiveWeapons)
        {
            copy._oldActiveWeapons.Add(slot, old);
        }

        foreach ((int slot, (int, int) state) in _clientWeaponStates)
        {
            copy._clientWeaponStates.Add(slot, state);
        }

        foreach ((int slot, int flags) in _optInCaches)
        {
            copy._optInCaches.Add(slot, flags);
        }

        copy._changed.AddRange(_changed);
        copy._queued.UnionWith(_queued);
        copy._fills.AddRange(_fills);

        return copy;
    }

    /// <summary>Forgets the queue once the caller ran each entity's `OnDataChanged` itself.</summary>
    public void ClearChanged()
    {
        _changed.Clear();
        _queued.Clear();
    }

    /// <summary>One entity's `OnDataChanged`: a player's active-weapon block, then his or an item's attribute manager.</summary>
    /// <param name="slot">The entity.</param>
    public void DataChanged(int slot)
    {
        if (!_entities.TryGetValue(slot, out VisionEntity entity))
        {
            return;
        }

        if (entity.Player)
        {
            ActiveWeaponChanged(entity);

            // The player's own `CAttributeManager::OnDataChanged`: a parity change runs `ClearCache()` (`:157`).
            int held = _provisionStates.TryGetValue(slot, out ProvisionState player) ? player.Parity : 0;

            if (entity.Parity != held)
            {
                ClearOptInCache(slot);
            }

            _provisionStates[slot] = new ProvisionState(entity.Parity, null);
            return;
        }

        ProvisionState state = _provisionStates.TryGetValue(slot, out ProvisionState known) ? known : new ProvisionState(0, null);

        if (entity.Parity != state.Parity)
        {
            ParityReapplications++;
            state = new ProvisionState(entity.Parity, ReapplyProvision(entity, state.Providee));

            // `ClearCache()` after `ReapplyProvision()`: the item's receivers' caches (`:263-270`).
            foreach ((int receiver, List<int> providers) in _providers)
            {
                if (providers.Contains(slot))
                {
                    ClearOptInCache(receiver);
                }
            }
        }

        _provisionStates[slot] = state;
    }

    /// <summary>A player's `m_Providers`, in the list's own order.</summary>
    /// <param name="slot">The player.</param>
    /// <returns>The providers' slots; empty before any joined.</returns>
    public IReadOnlyList<int> Providers(int slot) => _providers.TryGetValue(slot, out List<int>? providers) ? providers : [];

    /// <summary>A player's attribute lists, as `CAttributeContainerPlayer` walks them: his own, then each provider in order.</summary>
    /// <param name="slot">The player.</param>
    /// <param name="own">His own `m_AttributeList`.</param>
    /// <returns>The sources.</returns>
    public List<AttributeSource> Sources(int slot, IReadOnlyList<EconAttributeValue>? own)
    {
        List<AttributeSource> sources = [new AttributeSource(null, null, own)];

        if (_providers.TryGetValue(slot, out List<int>? providers))
        {
            foreach (int index in providers)
            {
                if (_entities.TryGetValue(index, out VisionEntity item))
                {
                    sources.Add(item.Source);
                }
            }
        }

        return sources;
    }

    /// <summary>
    /// `C_TFPlayer::OnDataChanged`'s active-weapon block (`c_tf_player.cpp:4842-4866`): `UpdateClientData()` on a change of
    /// `m_hActiveWeapon`, whose `OnActiveStateChanged` reapplies a `provide_on_active` weapon's provision (`tf_weaponbase.cpp:1368-1378`).
    /// </summary>
    private void ActiveWeaponChanged(VisionEntity player)
    {
        (int Slot, int Serial)? active = Live(player.ActiveWeapon);

        // `m_hOldActiveWeapon` is a handle: it reads NULL once its weapon is gone.
        (int Slot, int Serial)? old = _oldActiveWeapons.TryGetValue(player.Slot, out (int Serial, (int Slot, int Serial)? Active) held)
            && held.Serial == player.Serial
            && held.Active is { } oldHandle
            && _entities.TryGetValue(oldHandle.Slot, out VisionEntity oldWeapon) && oldWeapon.Serial == oldHandle.Serial
                ? oldHandle
                : null;

        _oldActiveWeapons[player.Slot] = (player.Serial, active);

        if (old == active)
        {
            return;
        }

        int activeState = player.OnTarget ? WeaponIsOnTarget : WeaponIsActive;

        foreach (int slot in player.MyWeapons)
        {
            if (!_entities.TryGetValue(slot, out VisionEntity weapon))
            {
                continue;
            }

            int state = slot == active?.Slot ? activeState : WeaponIsCarriedByPlayer;

            if (ClientWeaponState(weapon) == state)
            {
                continue;
            }

            _clientWeaponStates[slot] = (weapon.Serial, state);

            if (weapon.TfWeapon && weapon.ProvidesOnActive)
            {
                ProvisionState provision = _provisionStates.GetValueOrDefault(slot);
                _provisionStates[slot] = provision with { Providee = ReapplyProvision(weapon, provision.Providee) };
            }
        }
    }

    /// <summary>The weapon's client `m_iState`: what `UpdateClientData` last set, until the wire's next; else the wire's.</summary>
    private int? ClientWeaponState(VisionEntity weapon) =>
        _clientWeaponStates.TryGetValue(weapon.Slot, out (int Serial, int State) set) && set.Serial == weapon.Serial
            ? set.State
            : weapon.WireState;

    /// <summary>
    /// `ReapplyProvision()`: `CTFWeaponBase`'s (`tf_weaponbase.cpp:5708-5740`), `CTFWearable`'s (`tf_item_wearable.cpp:709-720`),
    /// the base `CEconEntity`'s (`econ_entity.cpp:285-307`).
    /// </summary>
    /// <returns>`m_hOldProvidee` after it.</returns>
    private (int Slot, int Serial)? ReapplyProvision(VisionEntity item, (int Slot, int Serial)? oldProvidee)
    {
        if (item.Disguise)
        {
            return oldProvidee;
        }

        if (item.TfWeapon && item.ProvidesOnActive && ClientWeaponState(item) != WeaponIsActive)
        {
            // `StopProvidingTo( GetPlayerOwner() ); m_hOldProvidee = NULL;`
            if (Live(item.WeaponOwner) is { } owner && _entities.TryGetValue(owner.Slot, out VisionEntity holder) && holder.Player)
            {
                RemoveProvider(owner.Slot, item.Slot);
            }

            return null;
        }

        (int Slot, int Serial)? providee = Live(item.OwnerEntity);

        if (providee == oldProvidee)
        {
            return oldProvidee;
        }

        if (oldProvidee is { } old)
        {
            RemoveProvider(old.Slot, item.Slot);
        }

        if (providee is { } added)
        {
            // `AddProvider`: `m_Providers.AddToTail( pProvider )`.
            if (!_providers.TryGetValue(added.Slot, out List<int>? list))
            {
                _providers[added.Slot] = list = [];
            }

            list.Add(item.Slot);
            ProvisionsAdded++;
            ClearOptInCache(added.Slot);
        }

        return providee;
    }

    /// <summary>`RemoveProvider`: `m_Providers.FindAndFastRemove( pProvider )` (`attribute_manager.cpp:232-249`).</summary>
    private void RemoveProvider(int providee, int item)
    {
        if (_providers.TryGetValue(providee, out List<int>? list) && list.IndexOf(item) is int at and >= 0)
        {
            list[at] = list[^1];
            list.RemoveAt(list.Count - 1);
            ClearOptInCache(providee);
        }
    }

    /// <summary>`CAttributeManager::ClearCache()` reaching a player's manager: his cached hook result is gone.</summary>
    private void ClearOptInCache(int slot) => _optInCaches.Remove(slot);

    /// <summary>`CALL_ATTRIB_HOOK_INT( vision_opt_in_flags )` through a player's own cache, filled at once (a `PostDataUpdate` read).</summary>
    private int CachedOptIn(VisionEntity player)
    {
        if (!_optInCaches.TryGetValue(player.Slot, out int flags))
        {
            flags = OptInFlags(player);
            _optInCaches[player.Slot] = flags;
        }

        return flags;
    }

    private int OptInFlags(VisionEntity player) =>
        (int)MathF.Round(facts.AttributeHook(VisionOptInFlags, 0f, Sources(player.Slot, player.Source.Own)), MidpointRounding.ToEven);

    /// <summary>`C_TFPlayer::GetVisionFilterFlags( false )` of a player (`c_tf_player.cpp:8028-8105`), forced flags left to the caller.</summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item>`vision_opt_in_flags` hooked on the player: its own list, then what provides to it (<see cref="Sources"/>).</item>
    /// <item>For the local player on `TEAM_SPECTATOR`, `tf_spectate_pyrovision` — the WATCHER's cvar (`:8080-8087`), read
    /// every frame: added by <see cref="Render"/> (<see cref="LocalVisionFlags.With"/>), never here (review 6, item 3).</item>
    /// <item>`TF_VISION_FILTER_HALLOWEEN` while `IsHolidayActive( kHoliday_HalloweenOrFullMoon )` (`:8092-8095`), for ANY
    /// player — so a killer's forced flags carry it, and a nonzero forced value replaces the recorder's own (`:8048`): a
    /// holiday-only killer suppresses the recorder's Pyrovision (B873 review 5, item 2). `ValidateModelIndex` tests it too.</item>
    /// <item>`TF_VISION_FILTER_ROME` under MvM, `IsSharedVisionAvailable( TF_VISION_FILTER_ROME )` and
    /// `tf_romevision_opt_in` (`:8098-8103`) — **never set with no game coordinator**, *read*: the shared vision flags
    /// start at `TF_VISION_FILTER_NONE` (`tf_shared_content_manager.cpp`, `Init`), and `OfferSharedVision` is called only
    /// from `CTFPlayerInventory::SOCreated` for a Hardy Laurel (`tf_item_inventory.cpp:1271-1290`, `CLIENT_DLL`), a
    /// coordinator inventory event a demo viewer never receives. The Rome bit still arrives through the opt-in hook: the
    /// Hardy Laurel's `vision opt in flags` is 4. Not modelled (D180);
    /// `Build_TheKillersHolidayAndRomeBits_AreTheEnginesInTheForcedFlags` pins the answer.</item>
    /// <item>`tf_replay_pyrovision` replaces all of it only under `IsPlayingReplayDemo()`, which `playdemo` is not.</item>
    /// </list>
    /// </remarks>
    private int VisionFilterFlags(int optIn) => _holiday ? optIn | TfWeaponModels.HalloweenVision : optIn;

    /// <summary>The client object in a slot is released (`UpdateOnRemove`, `econ_entity.cpp:274-280`).</summary>
    private void Released(int slot)
    {
        if (_provisionStates.Remove(slot, out ProvisionState state) && state.Providee is { } providee)
        {
            RemoveProvider(providee.Slot, slot);
        }

        _entities.Remove(slot);
        _providers.Remove(slot);
        _clientWeaponStates.Remove(slot);
        _oldActiveWeapons.Remove(slot);
        _optInCaches.Remove(slot);

        // The local player's object goes with its `m_bWasFreezeFraming` and `m_nForceVisionFilterFlags`.
        if (slot == _local)
        {
            _wasFreezeFraming = false;
            _forcedVision = 0;
        }
    }

    /// <summary>A full packet destroys every client entity (`SetDestroyedOnRecreateEntities`, `iclientnetworkable.h:99-101`).</summary>
    private void ReleasedAll()
    {
        _entities.Clear();
        _provisionStates.Clear();
        _providers.Clear();
        _clientWeaponStates.Clear();
        _oldActiveWeapons.Clear();
        _optInCaches.Clear();

        // The local player is recreated too: `m_bWasFreezeFraming` and `m_nForceVisionFilterFlags` start from false and 0.
        _wasFreezeFraming = false;
        _forcedVision = 0;
    }

    /// <summary>A handle resolved against the step's entities, its serial checked (B231); null when it names nothing live.</summary>
    private (int Slot, int Serial)? Live(int? handle) =>
        EntityState.Slot(handle) is { } slot && handle is { } raw
            && _entities.TryGetValue(slot, out VisionEntity found) && found.Serial == raw >> EntityState.EdictBitCount
                ? (slot, found.Serial)
                : null;

    private VisionEntity? LocalEntity() =>
        _local is { } slot && _entities.TryGetValue(slot, out VisionEntity local) && local.Player ? local : null;

    private const int SpectatorTeam = 1;

    /// <summary>`WEAPON_IS_CARRIED_BY_PLAYER`, `WEAPON_IS_ACTIVE`, `WEAPON_IS_ONTARGET` (`shareddefs.h:294-298`).</summary>
    private const int WeaponIsCarriedByPlayer = 1;

    private const int WeaponIsActive = 2;

    private const int WeaponIsOnTarget = 0x40;

    private const string VisionOptInFlags = "vision_opt_in_flags";

    /// <summary>An econ entity's `m_iOldReapplyProvisionParity` and `m_hOldProvidee`, as its last `OnDataChanged` left them.</summary>
    private readonly record struct ProvisionState(int Parity, (int Slot, int Serial)? Providee);
}
