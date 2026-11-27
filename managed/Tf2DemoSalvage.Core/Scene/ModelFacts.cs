using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a model's studio header says that `C_BaseAnimating::OnNewModel` and the interpolator read (B870).</summary>
/// <param name="PoseParameterLoops">
/// One entry per pose parameter the model declares, in its order, true where `Pose.loop != 0.0f`. Its COUNT is a fact of
/// its own: `m_iv_flPoseParameter.SetMaxCount( hdr->GetNumPoseParameters() )` (`c_baseanimating.cpp:1124`).
/// </param>
/// <param name="StaticProp">Whether the header carries `STUDIOHDR_FLAGS_STATIC_PROP` (`c_baseanimating.cpp:4745`).</param>
/// <param name="SequenceLoops">
/// Whether a sequence loops as the model plays it — `IsSequenceLooping` (`c_baseanimating.cpp:4471-4472`); null when the
/// model cannot say, which is the engine's no-model answer, nothing loops.
/// </param>
public sealed record ModelFacts(IReadOnlyList<bool> PoseParameterLoops, bool StaticProp, Func<int, bool>? SequenceLoops);

/// <summary>Answers <see cref="ModelFacts"/> for a model path, which only the game's own files can (B870).</summary>
/// <remarks>
/// **Handed to the build because the engine reads these when the recording SETS the model** — `OnNewModel` runs inside the
/// update that changed it (`c_baseentity.cpp:2609`, `:1782-1791`) — and Core cannot open a model. The install implements
/// it, as it does <see cref="IClassAnimationScripts"/>.
/// </remarks>
public interface IModelFacts : IWeaponModelFacts
{
    /// <summary>The model's facts, or null when the install has none for it — the file is absent, unreadable or not a
    /// studio model. The build tells the two kinds of null apart by path (B870): a brush model or a sprite has no studio
    /// header, which is the engine's early return before `SetMaxCount` (`c_baseanimating.cpp:1042-1043`); a `.mdl` without
    /// facts is unknown (B873).</summary>
    /// <param name="modelPath">The model, as the precache table names it.</param>
    /// <returns>The facts, or null.</returns>
    public ModelFacts? FactsOf(string modelPath);

    /// <summary>
    /// One of the WATCHER's own cvars as the decode reads it — `tf_spectate_pyrovision`, which
    /// `C_TFPlayer::GetVisionFilterFlags` reads for a local player on `TEAM_SPECTATOR` (`c_tf_player.cpp:8080-8087`, B873
    /// review 4, item 7) — or null for its default.
    /// </summary>
    /// <param name="name">The cvar.</param>
    /// <returns>Its value; null where the watcher set none.</returns>
    /// <remarks>
    /// **Beside the facts because it travels with them**: the facts reach every build of the recording — the straight build,
    /// the window walk, a checkpoint's resume (B872) — so a value read here is the same value everywhere. The viewer
    /// snapshots it when the decode starts (`ViewerPresenter`); a change made after is the B882 limit.
    /// </remarks>
    public string? WatcherConVar(string name);
}

/// <summary>
/// What a TF weapon's client class asks the install for its model (B873): the item schema, the weapon and object scripts,
/// the holiday calendar. Beside <see cref="IModelFacts.FactsOf"/>, which reads model files, and answered by a separate
/// reader of the scripts.
/// </summary>
public interface IWeaponModelFacts
{
    /// <summary>
    /// `GetWorldModel()` of a TF weapon's client class (B873): `CTFWeaponBase::GetWorldModel` — the valid item's
    /// `model_world`, else `GetPlayerDisplayModel( iClass, iTeam )` — and the overrides of it, `C_TFWeaponBuilder`'s and
    /// `CPasstimeGun`'s; for an invalid item, the weapon script's `playermodel`.
    /// </summary>
    /// <param name="question">The weapon and its owner as the creating update left them.</param>
    /// <returns>The answer; null when the install cannot say, which leaves the decision to the wire.</returns>
    /// <remarks>
    /// **Beside <see cref="IModelFacts.FactsOf"/> because the two travel together**: a walk handed one and not the other draws a weapon's
    /// histories unlike the whole timeline does (B872's lesson). **Abstract, with no default** (B873 review 1): a default
    /// let a wrapper — the `pose-reset` probe's counting facts — drop it silently, so every implementer must answer.
    /// </remarks>
    public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question);

    /// <summary>
    /// What `C_TFWeaponBuilder::PostDataUpdate` names for `m_iViewModelIndex` at `DATA_UPDATE_CREATED`, before its base
    /// runs (`c_tf_weapon_builder.cpp:175-190`): `GetViewModel( 0 )` of a builder or a sapper, every branch (B873 review 3).
    /// </summary>
    /// <param name="question">The weapon and its owner as the creating update left them.</param>
    /// <returns>The name; null or "" when it names nothing, so the wire's index stands; null for any other class.</returns>
    /// <remarks>
    /// `C_TFWeaponBuilder::GetViewModel` (`:385-401`): no player owner, or no valid object type, or an object that
    /// `UseItemInfo`s, is `CTFWeaponBase::GetViewModel` (`tf_weaponbase.cpp:649-676`) — the owner class's hand model for a
    /// valid item that attaches to hands, else the script's `szViewModel`, and with no player owner the script's alone —
    /// and any other object is its `Viewmodel`; `C_TFWeaponSapper::GetViewModel` is always `CTFWeaponBase::GetViewModel`
    /// (`:447-451`). The caller indexes the name, as `CBaseEntity::PrecacheModel` does on the client — `GetModelIndex`
    /// (`c_baseentity.cpp:4730-4733`).
    /// </remarks>
    public string? CreatedViewModel(WeaponModelQuestion question);

    /// <summary>
    /// A taunt item's prop for a class — `GetTauntData()->GetProp( iClass )` — when its `GetPropIntroScene( iClass )` is
    /// unset (`tf_weaponbase.cpp:3571-3578`, `tf_item_schema.cpp:824-830`); null otherwise (B873 review 3).
    /// </summary>
    /// <param name="tauntItem">The taunt item's definition index.</param>
    /// <param name="playerClass">The taunter's class.</param>
    /// <returns>The prop's model, or null for no taunt data, an intro scene, no prop, or an item the schema lacks.</returns>
    public string? TauntProp(int tauntItem, int playerClass);

    /// <summary>
    /// `CALL_ATTRIB_HOOK_FLOAT` over attribute lists in the order given (`attribute_manager.cpp:730-751`, B873 review 3).
    /// </summary>
    /// <param name="attributeClass">The hook, such as `set_weapon_mode`.</param>
    /// <param name="value">The value hooked.</param>
    /// <param name="sources">The lists: an item's, through `IterateAttributes`, or a player's own.</param>
    /// <returns>The hooked value; <paramref name="value"/> when the install has no schema.</returns>
    public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources);

    /// <summary>
    /// `TFGameRules()->IsHolidayActive( kHoliday_HalloweenOrFullMoon )`, which `C_TFPlayer::GetVisionFilterFlags` ORs in as
    /// `TF_VISION_FILTER_HALLOWEEN` (`c_tf_player.cpp:8092-8095`, B873 review 5, item 2).
    /// </summary>
    /// <param name="serverConVar">The demo's replicated cvars.</param>
    /// <param name="mapHolidayType">`m_nMapHolidayType`.</param>
    /// <returns>Whether it is active, the calendar half on the watcher's clock; false when the install cannot say.</returns>
    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType);
}

/// <summary>One attribute list an attribute hook walks (B873 review 3).</summary>
/// <param name="Item">An item's definition index; null for the `default` item or a player's own list.</param>
/// <param name="Wire">An item's networked attributes; null for none.</param>
/// <param name="Own">A player's own `m_AttributeList`; null for an item.</param>
public readonly record struct AttributeSource(int? Item, EconAttributeWire? Wire, IReadOnlyList<EconAttributeValue>? Own);

/// <summary>What a TF weapon's client asks its own class for its model (B873).</summary>
/// <param name="WeaponClass">The server class, which names the client class and its script.</param>
/// <param name="Item">`m_iItemDefinitionIndex`; null when the entity states none, an invalid item.</param>
/// <param name="Attributes">The item's networked attributes, for `GetItemStyle()`; null for none.</param>
/// <param name="OwnerClass">
/// `m_iClass` of `ToTFPlayer( GetOwner() )`; null when the owner is no player, which `GetWorldModel` reads as class 0.
/// </param>
/// <param name="OwnerTeam">The owner's `GetTeamNumber()`; 0 when it has none (`tf_weaponbase.cpp:690-696`).</param>
/// <param name="ObjectType">A builder's `m_iObjectType`; null when unsent, `BUILDER_INVALID_OBJECT`.</param>
/// <param name="ServerConVar">The demo's replicated cvars at the update, null for one never set.</param>
/// <param name="MapHolidayType">`m_nMapHolidayType`, 0 when unsent.</param>
public sealed record WeaponModelQuestion(
    string? WeaponClass,
    int? Item,
    EconAttributeWire? Attributes,
    int? OwnerClass,
    int OwnerTeam,
    int? ObjectType,
    Func<string, string?> ServerConVar,
    int MapHolidayType)
{
    /// <summary>
    /// The item view's `m_bInitialized` — `CEconItemView::IsValid()` (`econ_item_view.h:217`), networked
    /// (`econ_item_view.cpp:189`, `:202`) — or null where the recording's schema declares no such field, an item stated
    /// then being taken as valid (B873 review 3).
    /// </summary>
    public bool? ItemInitialized { get; init; }

    /// <summary>`IsValid()` as the client reads it: the networked flag, else an item stated.</summary>
    public bool ItemValid => ItemInitialized ?? Item is not null;

    /// <summary>
    /// The owner's attribute lists — its own, then each item it carries — for a hook on the owner; null unless asked
    /// (a builder's creation, `wrench_builds_minisentry`, `tf_weaponbase.cpp:660-664`).
    /// </summary>
    public IReadOnlyList<AttributeSource>? OwnerSources { get; init; }
}

/// <summary>`GetWorldModel()`'s answer for a TF weapon (B873).</summary>
/// <param name="Path">The model; null for the NULL pointer (`GetModelIndex` → -1), "" for an empty name (index 0).</param>
/// <param name="FromScript">
/// Whether it is the weapon script's `szWorldModel` — `CBaseCombatWeapon::GetWorldModel`, reached for an invalid item. The
/// server's `Precache` indexed that same string into the networked `m_iWorldModelIndex`
/// (`basecombatweapon_shared.cpp:248-318`), so the build prefers the demo's own wire to the install's script.
/// </param>
public readonly record struct WeaponModelAnswer(string? Path, bool FromScript);
