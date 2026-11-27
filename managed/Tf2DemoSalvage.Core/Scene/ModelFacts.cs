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
public interface IModelFacts
{
    /// <summary>The model's facts, or null when the install has none for it — the file is absent, unreadable or not a
    /// studio model. The build tells the two kinds of null apart by path (B870): a brush model or a sprite has no studio
    /// header, which is the engine's early return before `SetMaxCount` (`c_baseanimating.cpp:1042-1043`); a `.mdl` without
    /// facts is unknown (B873).</summary>
    /// <param name="modelPath">The model, as the precache table names it.</param>
    /// <returns>The facts, or null.</returns>
    public ModelFacts? FactsOf(string modelPath);

    /// <summary>
    /// `GetWorldModel()` of a TF weapon's client class (B873): `CTFWeaponBase::GetWorldModel` — the valid item's
    /// `model_world`, else `GetPlayerDisplayModel( iClass, iTeam )` — and the overrides of it, `C_TFWeaponBuilder`'s and
    /// `CPasstimeGun`'s; for an invalid item, the weapon script's `playermodel`.
    /// </summary>
    /// <param name="question">The weapon and its owner as the creating update left them.</param>
    /// <returns>The answer; null when the install cannot say, which leaves the decision to the wire.</returns>
    /// <remarks>
    /// **Beside <see cref="FactsOf"/> because the two travel together**: a walk handed one and not the other draws a weapon's
    /// histories unlike the whole timeline does (B872's lesson). **Abstract, with no default** (B873 review 1): a default
    /// let a wrapper — the `pose-reset` probe's counting facts — drop it silently, so every implementer must answer.
    /// </remarks>
    public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question);

    /// <summary>
    /// What `C_TFWeaponBuilder::PostDataUpdate` sets `m_iViewModelIndex` to at `DATA_UPDATE_CREATED`, before its base runs
    /// (`c_tf_weapon_builder.cpp:175-190`): `GetViewModel( 0 )` (`:385-401`), the object's `Viewmodel` from
    /// `scripts/objects.txt` for a player-owned builder of a valid type that does not `UseItemInfo` (B873 review 2).
    /// </summary>
    /// <param name="question">The weapon and its owner as the creating update left them.</param>
    /// <returns>The path; null when the override does not apply or names nothing, the wire's index standing.</returns>
    /// <remarks>
    /// The other branches return `BaseClass::GetViewModel()`, the server's own `Precache` answer, which the wire already
    /// carries (*reasoned*: both sides run the same shared code on the same item).
    /// </remarks>
    public string? CreatedViewModel(WeaponModelQuestion question);
}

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
    int MapHolidayType);

/// <summary>`GetWorldModel()`'s answer for a TF weapon (B873).</summary>
/// <param name="Path">The model; null for the NULL pointer (`GetModelIndex` → -1), "" for an empty name (index 0).</param>
/// <param name="FromScript">
/// Whether it is the weapon script's `szWorldModel` — `CBaseCombatWeapon::GetWorldModel`, reached for an invalid item. The
/// server's `Precache` indexed that same string into the networked `m_iWorldModelIndex`
/// (`basecombatweapon_shared.cpp:248-318`), so the build prefers the demo's own wire to the install's script.
/// </param>
public readonly record struct WeaponModelAnswer(string? Path, bool FromScript);
