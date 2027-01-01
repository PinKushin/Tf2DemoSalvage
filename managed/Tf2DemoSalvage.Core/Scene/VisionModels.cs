using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What `ValidateModelIndex` chooses among at every draw (B873 review 6, items 2, 4, 5): the entity's
/// `m_nModelIndexOverrides`, and for a wearable or an ammo pack its `GetWorldModelIndex()`, all decided by the local
/// player's vision flags of THAT frame.
/// </summary>
/// <param name="Halloween">`m_nModelIndexOverrides[VISION_MODE_HALLOWEEN]` as a model; null when not above 0.</param>
/// <param name="Pyro">`[VISION_MODE_PYRO]`, likewise.</param>
/// <param name="Rome">`[VISION_MODE_ROME]`, likewise.</param>
/// <param name="None">`[VISION_MODE_NONE]`, likewise.</param>
/// <param name="World">
/// The model `GetWorldModelIndex()` translates to with no Pyro weapon flag: a wearable's or ammo pack's every draw, or a
/// TF weapon's at its last update; null when no translation applies and `m_nModelIndex` stands.
/// </param>
/// <param name="WorldPyro">What it translates to with `TF_VISION_FILTER_PYRO` in the weapon flags.</param>
/// <param name="ParachuteOwner">A B.A.S.E. Jumper's owner, whose `TF_COND_PARACHUTE_ACTIVE` chooses; null otherwise.</param>
/// <param name="ParachuteOpen">The open pack's model ("" for an index the tables lack).</param>
/// <param name="ParachuteClosed">The closed pack's.</param>
/// <param name="Wire">
/// The wire's `m_nModelIndex` the base falls back to (`SetModelByIndex( m_nModelIndex )`): "" for an index no table holds,
/// the NULL model (B873 review 8, item 3); null only for a TF weapon, whose `m_nModelIndex` is the model the caller holds
/// (review 7, item 9b).
/// </param>
/// <remarks>
/// **Every draw, not every update**: `C_BaseAnimating::DrawModel` calls `ValidateModelIndex()` before it draws
/// (`c_baseanimating.cpp:3194-3196`), and `C_BasePlayer::UpdateWearables` before a wearable's visibility
/// (`c_baseplayer.cpp:2906`); `IsLocalPlayerUsingVisionFilterFlags` reads `g_nLocalPlayerVisionFlags`, which
/// `UpdateLocalPlayerVisionFlags` sets once a frame (`cdll_util.cpp:87-125`). So a pickup created and never updated
/// takes its Pyro model from the first frame Pyrovision is on, with no update of its own — read here at the drawn tick.
/// A TF weapon's world model is different: `C_BaseCombatWeapon` has no `ValidateModelIndex` override, and its
/// translation is `CTFWeaponBase::UpdateModelIndex`'s and `OnDataChanged`'s, at an update (B873 review 3, item 5).
/// </remarks>
public sealed record VisionModels(
    string? Halloween,
    string? Pyro,
    string? Rome,
    string? None,
    string? World,
    string? WorldPyro,
    int? ParachuteOwner = null,
    string? ParachuteOpen = null,
    string? ParachuteClosed = null,
    string? Wire = null)
{
    /// <summary>`TF_VISION_FILTER_PYRO`, `TF_VISION_FILTER_HALLOWEEN`, `TF_VISION_FILTER_ROME` (`shareddefs.h:977-979`).</summary>
    public const int PyroFlag = 1;

    /// <summary>`TF_VISION_FILTER_HALLOWEEN`.</summary>
    public const int HalloweenFlag = 2;

    /// <summary>
    /// The choices of the creating update's own validation: `m_nWorldModelIndex` is still 0 in its `PostDataUpdate`, so
    /// `GetWorldModelIndex()` returns `m_nModelIndex` before the parachute or the translation (`tf_item_wearable.cpp:454-455`,
    /// `c_tf_ammo_pack.cpp:96-97`).
    /// </summary>
    /// <returns>The choices without the world model's translation or the parachute.</returns>
    /// <remarks>A method, not a property: a reflection walk of the record would recurse into it.</remarks>
    public VisionModels AtCreation() => this with { World = null, WorldPyro = null, ParachuteOwner = null };

    /// <summary>`TranslateEffectForVisionFilter( "weapons", name )` of what hangs on a weapon (`econ_entity.cpp:1119-1122`, 2026-12 SDK, B1372).</summary>
    /// <param name="model">The model's path.</param>
    /// <param name="weaponVision">The local player's weapon vision flags.</param>
    /// <returns>Its translation, or the name itself.</returns>
    public static string ForWeapon(string model, int weaponVision)
    {
        ArgumentNullException.ThrowIfNull(model);

        return TfWeaponModels.ForVision(model, weaponVision);
    }

    /// <summary>`TF_VISION_FILTER_ROME`.</summary>
    public const int RomeFlag = 4;

    /// <summary>The model drawn: `ValidateModelIndex` of the class, in the engine's order.</summary>
    /// <param name="model">`m_nModelIndex` as the build set it, which stands when nothing here applies.</param>
    /// <param name="vision">`g_nLocalPlayerVisionFlags` of the drawn frame.</param>
    /// <param name="weaponVision">
    /// `g_nLocalPlayerVisionFlagsWeaponsCheck`: of the drawn frame for a per-draw choice, the flags its last update used
    /// for a TF weapon.
    /// </param>
    /// <param name="parachuteActive">Whether <see cref="ParachuteOwner"/> holds `TF_COND_PARACHUTE_ACTIVE` now.</param>
    /// <param name="headset">
    /// The TF2VRH's `GetPlayerDisplayModelAlt( iClass )` while its wearer `IsUsingVRHeadset()`, the first branch of
    /// `CTFWearable::GetWorldModelIndex` past creation (`tf_item_wearable.cpp:457-471`); null otherwise.
    /// </param>
    /// <returns>The model; "" for the NULL pointer.</returns>
    /// <remarks>
    /// `C_BaseEntity::ValidateModelIndex` (`c_baseentity.cpp:2494-2532`): Halloween's override while the flags hold
    /// Halloween, Pyro's while they hold Pyro, Rome's while they hold Rome, each only when above 0; then the none-mode
    /// override; then `m_nModelIndex` — which `CTFWearable` (`tf_item_wearable.cpp:510-516`) and `C_TFAmmoPack`
    /// (`c_tf_ammo_pack.cpp:112-118`) first set to `GetWorldModelIndex()`: the parachute's pack by its owner's condition,
    /// else `TranslateEffectForVisionFilter( "weapons", … )` of the creation model (`tf_gamerules.cpp:17475-17513`).
    /// </remarks>
    public string Resolve(string model, int vision, int weaponVision, bool parachuteActive = false, string? headset = null)
    {
        if ((vision & HalloweenFlag) != 0 && Halloween is { } halloween)
        {
            return halloween;
        }

        if ((vision & PyroFlag) != 0 && Pyro is { } pyro)
        {
            return pyro;
        }

        if ((vision & RomeFlag) != 0 && Rome is { } rome)
        {
            return rome;
        }

        if (None is { } none)
        {
            return none;
        }

        if (headset is not null)
        {
            return headset;
        }

        if (ParachuteOwner is not null)
        {
            return (parachuteActive ? ParachuteOpen : ParachuteClosed) ?? string.Empty;
        }

        if (World is { } world)
        {
            return (weaponVision & PyroFlag) != 0 && WorldPyro is { } translated ? translated : world;
        }

        return Wire ?? model;
    }

    /// <summary>
    /// Every model <see cref="Resolve"/> can return for some flags, here or <see cref="AtCreation"/>: what a loader must have
    /// ready (D283 group F, round 3 item 6). Null for a choice the item lacks.
    /// </summary>
    /// <returns>The models, in <see cref="Resolve"/>'s order.</returns>
    /// <remarks>
    /// A none-mode override stands before everything after it, so the pack and the translation behind one are never drawn;
    /// the wire's model is reached by the creation's choices, which drop the parachute and the translation.
    /// </remarks>
    public IEnumerable<string?> Reachable()
    {
        yield return Halloween;
        yield return Pyro;
        yield return Rome;

        if (None is not null)
        {
            yield return None;
            yield break;
        }

        if (ParachuteOwner is not null)
        {
            yield return ParachuteOpen;
            yield return ParachuteClosed;
        }
        else if (World is not null)
        {
            yield return World;
            yield return WorldPyro;
        }

        yield return Wire;
    }
}
