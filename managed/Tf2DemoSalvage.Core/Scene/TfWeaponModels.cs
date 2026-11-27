using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The model a TF weapon's client class sets on itself — `CTFWeaponBase::UpdateModelIndex` before its update's latch and
/// `C_BaseCombatWeapon::OnDataChanged` after it — and the client state those read that is not on the weapon (B873).
/// </summary>
/// <remarks>
/// **Held by the build, one per recording**, because three inputs outlive one update: each player's taunt item view, which
/// `C_TFPlayer::UpdateTauntItem` keeps (`c_tf_player.cpp:4899-4926`); the local player's weapon vision flags, which
/// `UpdateLocalPlayerVisionFlags` computes once a frame (`cdll_util.cpp:94-106`, called at `cdll_client_int.cpp:2151`); and
/// the freeze cam's forced flags (`c_baseplayer.cpp:885-934`). Copied with the builder at a checkpoint (`StateCopy`).
///
/// **A model is a string here, as the build's tracks hold one**: a path, "" for the NULL pointer — index 0 or -1, which
/// `SetModelIndex` turns into no model alike — and null for an index of -1 where the caller must tell it from 0
/// (`CalcOverrideModelIndex`'s `!= -1` guard, `c_basecombatweapon.cpp:157-164`).
/// </remarks>
internal sealed class TfWeaponModels
{
    /// <summary>Each player's taunt item, by entity: what `UpdateTauntItem` last made of its two networked inputs.</summary>
    private readonly Dictionary<int, TauntItem> _taunts = [];

    /// <summary>Which `svc_PacketEntities` the build is in; a player updated in it has a taunt item the weapons' `PostDataUpdate` does not yet see.</summary>
    private int _packet;

    /// <summary>`g_nLocalPlayerVisionFlagsWeaponsCheck` as the last frame left it (`cdll_util.cpp:86-106`).</summary>
    private int _weaponVision;

    /// <summary>The local player's `m_nForceVisionFilterFlags` (`c_baseplayer.h:617`).</summary>
    private int _forcedVision;

    /// <summary>`m_bWasFreezeFraming`: whether the local player was in the freeze cam at its last update.</summary>
    private bool _wasFreezeFraming;

    /// <summary>Starts a `svc_PacketEntities`.</summary>
    public void BeginPacket() => _packet++;

    /// <summary>
    /// A player's `OnDataChanged`, as far as the taunt item goes: `UpdateTauntItem` when `m_nActiveTauntSlot` or
    /// `m_iTauntItemDefIndex` differs from the update before (`c_tf_player.cpp:4392-4393`, `:4455-4458`), never on the
    /// creating update (the test sits in its `else`, `:4419-4430`).
    /// </summary>
    /// <param name="player">The player as this update left it.</param>
    /// <remarks>
    /// The constructor sets neither field, so a new player starts from the zeroed allocation (`c_baseentity.cpp:3835-3842`)
    /// with an invalid view. **An active slot reads the WATCHER's inventory** — `Inventory()->GetCacheServerItemInLoadout`
    /// (`:4914-4920`) — which a demo does not carry: the view is left as it was, as the engine leaves it when the lookup
    /// answers null.
    /// </remarks>
    public void PlayerChanged(EntityState player)
    {
        int slot = player.Integer(ActiveTauntSlotProperty) ?? 0;
        int definition = player.Integer(TauntItemProperty) ?? 0;

        TauntItem previous = !player.JustCreated && _taunts.TryGetValue(player.EntityIndex, out TauntItem held) && held.Serial == player.SerialNumber
            ? held
            : new TauntItem(player.SerialNumber, 0, 0, null, null, 0);

        int? view = previous.View;

        if (!player.JustCreated && (slot != previous.Slot || definition != previous.Definition) && slot == InvalidLoadoutPosition)
        {
            // `Init( m_iTauntItemDefIndex, … )` — valid only for a definition the schema has, which `TauntProp` asks.
            view = definition != InvalidItemDefinition ? definition : null;
        }

        _taunts[player.EntityIndex] = new TauntItem(player.SerialNumber, slot, definition, view, previous.View, _packet);
    }

    /// <summary>
    /// The frame after a packet: `UpdateLocalPlayerVisionFlags`, the weapons' half, and the local player's freeze cam
    /// (`c_baseplayer.cpp:885-934`, in its `PostDataUpdate`, so before that frame).
    /// </summary>
    /// <param name="context">The recording as of this packet.</param>
    /// <remarks>
    /// **Computed only when a translation can apply**: `TranslateEffectForVisionFilter( "weapons", … )` swaps five model
    /// names (`tf_gamerules.cpp:17405-17424`), so a demo whose precache names none of them never asks. A SourceTV client's
    /// local player is a spectator holding nothing, and `tf_spectate_pyrovision` is the watcher's (default 0): 0.
    /// </remarks>
    public void EndPacket(in WeaponContext context)
    {
        EntityState? local = LocalPlayer(context);
        bool freezeFraming = local?.ObserverMode() == ObserverModes.FreezeCam;

        if (freezeFraming && !_wasFreezeFraming)
        {
            // `m_nForceVisionFilterFlags = player->GetVisionFilterFlags()` of the observer target, a player.
            _forcedVision = context.Entities.Resolve(local!.ObserverTargetHandle()) is { } target
                && context.Entities.TryGet(target, out EntityState? killer) && IsPlayer(killer)
                    ? VisionFilterFlags(killer, context)
                    : 0;
        }
        else if (!freezeFraming && _wasFreezeFraming)
        {
            _forcedVision = 0;
        }

        _wasFreezeFraming = freezeFraming;

        if (context.IsSourceTv || local is null || !Translatable(context.Precache))
        {
            _weaponVision = 0;
            return;
        }

        _weaponVision = _forcedVision != 0 ? _forcedVision : VisionFilterFlags(local, context);
    }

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

        return WorldModelIndex(ref call, call.State, call.Track, afterPlayers: false, out string? model)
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
    /// `GetWorldModelIndex()` (`:505-518`), set when it is not -1 and differs. Players precede their weapons in a packet and
    /// `OnDataChanged` runs in entity order, so the owner's taunt item is this packet's.
    /// </remarks>
    public string? AfterUpdate(ref WeaponCall call)
    {
        bool known = WorldModelIndex(ref call, call.State, call.Track, afterPlayers: true, out string? world);

        bool localsOwnInFirstPerson = call.FirstPerson && !call.Context.IsSourceTv
            && call.Owner is { } holder && holder == call.Context.RecorderSlot + 1;

        return localsOwnInFirstPerson || !known || world is null || string.Equals(world, call.Track.HeldModel, StringComparison.Ordinal)
            ? null
            : world;
    }

    /// <summary>
    /// `C_TFWeaponBuilder::PostDataUpdate` at creation, and what later updates do to it (B873 reviews 2-3).
    /// </summary>
    /// <param name="call">The weapon's update.</param>
    /// <param name="restatesViewModel">Whether this update carried `m_iViewModelIndex`.</param>
    /// <remarks>
    /// **At `DATA_UPDATE_CREATED`**: `m_iViewModelIndex = CBaseEntity::PrecacheModel( GetViewModel( 0 ) )` for a non-empty
    /// name (`c_tf_weapon_builder.cpp:175-190`) — on the client `PrecacheModel` is `modelinfo->GetModelIndex( name )`
    /// (`c_baseentity.cpp:4730-4733`), -1 for a name the tables lack, the NULL pointer (review 3, item 8). **Only then**: a
    /// later update whose delta carries `m_iViewModelIndex` writes the wire's value over it — a PVS re-entry restating the
    /// same value included, since a received property is written whatever it holds.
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
    /// <param name="afterPlayers">Whether this packet's players have run `OnDataChanged` — their taunt item is this packet's.</param>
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
    private bool WorldModelIndex(ref WeaponCall call, EntityState weapon, ScenePropTrack? track, bool afterPlayers, out string? model)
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
            && TauntView(owner, afterPlayers) is { } tauntItem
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
                    ref call, disguiseWeapon, call.Context.Tracks.GetValueOrDefault(disguise), afterPlayers, out model);
            }
        }

        model = Translate(cached, call.Context);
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

    /// <summary>The owner's `m_TauntEconItemView` as the weapon sees it: last packet's until the owner's `OnDataChanged` has run.</summary>
    private int? TauntView(EntityState owner, bool afterPlayers)
    {
        if (!_taunts.TryGetValue(owner.EntityIndex, out TauntItem taunt) || taunt.Serial != owner.SerialNumber)
        {
            return null;
        }

        return afterPlayers || taunt.Packet != _packet ? taunt.View : taunt.Before;
    }

    /// <summary>`GetVisionFilterFlags()` of a player other than through the freeze cam (`c_tf_player.cpp:8028-8105`).</summary>
    /// <remarks>
    /// `vision_opt_in_flags` hooked on the player — its own list, then each item it carries — plus `TF_VISION_FILTER_HALLOWEEN`
    /// while the holiday is active. `tf_spectate_pyrovision` and `tf_romevision_opt_in` are the watcher's, at their defaults
    /// (0); `tf_replay_pyrovision` only for a replay demo, which this is not.
    /// </remarks>
    private static int VisionFilterFlags(EntityState player, in WeaponContext context)
    {
        List<AttributeSource> sources = [new AttributeSource(null, null, player.EconAttributes(EconAttributeList.Local))];

        foreach (EntityState item in context.Entities.All)
        {
            if (item.Owner() == player.EntityIndex && item.ItemDefinitionIndex() is { } definition)
            {
                sources.Add(new AttributeSource(definition, EconWireOf(item), null));
            }
        }

        // ponytail: a walk of every entity, once per packet in a demo whose precache names a translatable model; a per-owner
        // index if that ever shows in a profile.
        int flags = (int)MathF.Round(context.Facts.AttributeHook(VisionOptInFlags, 0f, sources), MidpointRounding.ToEven);

        if (context.Facts.HalloweenOrFullMoon(context.ServerConVar, MapHolidayType(context.Entities)))
        {
            flags |= HalloweenVision;
        }

        return flags;
    }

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

    /// <summary>Whether the precache names any model the weapon translations swap.</summary>
    private static bool Translatable(ModelPrecache precache)
    {
        foreach (string name in WeaponTranslations.Keys)
        {
            if (precache.Names(name))
            {
                return true;
            }
        }

        return false;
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
            OwnerSources = hooksOwner ? Sources(player!, context.Entities) : null,
        };
    }

    /// <summary>A player's attribute lists, as `CAttributeContainerPlayer` walks them: his own, then each item he carries.</summary>
    private static List<AttributeSource> Sources(EntityState player, EntityStateTable entities)
    {
        List<AttributeSource> sources = [new AttributeSource(null, null, player.EconAttributes(EconAttributeList.Local))];

        foreach (EntityState item in entities.All)
        {
            if (item.Owner() == player.EntityIndex && item.ItemDefinitionIndex() is { } definition)
            {
                sources.Add(new AttributeSource(definition, EconWireOf(item), null));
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
    private const int PyroVision = 1;

    private const int HalloweenVision = 2;

    /// <summary>`LOADOUT_POSITION_INVALID`; `INVALID_ITEM_DEF_INDEX`, `(item_definition_index_t)-1` on a 16-bit index.</summary>
    private const int InvalidLoadoutPosition = -1;

    private const int InvalidItemDefinition = 65535;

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

    /// <summary>A player's taunt item: the two inputs as last seen, the view, the view before the last update, and that update's packet.</summary>
    private readonly record struct TauntItem(int Serial, int Slot, int Definition, int? View, int? Before, int Packet);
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
    IModelFacts Facts);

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

    /// <summary>Whether `GetWorldModel()` was asked this update.</summary>
    public bool WorldModelAsked { get; set; }

    /// <summary>Whether it had an answer.</summary>
    public bool WorldModelKnown { get; set; }

    /// <summary>The answer.</summary>
    public string? WorldModelNamed { get; set; }
}
