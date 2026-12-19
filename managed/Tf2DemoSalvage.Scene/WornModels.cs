using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Which models are placed by somebody else's skeleton, and so may never be baked.
/// </summary>
/// <remarks>
/// **A bone-merged model must be skinned however cheap it is, and this is not an optimisation
/// choice.** Baking pre-transforms the vertices by one pose and discards the bone indices, which is
/// fine for a model drawn at its own transform and useless for one placed entirely by its wearer's
/// bones: there is nothing left to attach it by. `PropModels` then keeps the model's own matrices and
/// the caller has already applied the WEARER's transform, so it draws at the wearer's origin.
///
/// **That origin is a different disaster depending on the wearer, which is why this has bitten
/// twice.** On a player it is their feet — every cosmetic on cp_process baked, and the hats sat at
/// ankle height. On a viewmodel it is the CAMERA, so a fourteen-unit knife against a near plane of
/// one clipped away entirely and the spy's hand was empty (B119).
///
/// **Both failures are silent.** The model packs, uploads, instances and draws; the merge returns at
/// its first guard without logging; the poser reports the full count. Only looking at the picture
/// shows it, which is why the rule lives here as one testable function rather than inline in a form.
/// </remarks>
public static class WornModels
{
    /// <summary>Every model path that must be loaded skinned rather than baked.</summary>
    /// <param name="items">The look-ahead, whose attached models are worn (<see cref="CarriedItems.AttachedModels"/>).</param>
    /// <param name="heldWeapons">
    /// The first-person weapon models, which are worn but are NOT entities in the demo.
    /// </param>
    /// <returns>Paths, compared without case like every other model path here.</returns>
    /// <exception cref="ArgumentNullException">Either argument is null.</exception>
    /// <remarks>
    /// **The second argument exists because the first cannot see it.** The weapon drawn in first
    /// person is created by the CLIENT (<c>econ_entity.cpp:1153</c>,
    /// <c>InitializeAsClientEntity</c>), so no demo carries it — the viewer builds it from the item
    /// definition and attaches it to the viewmodel. A rule that read only the demo's entities was
    /// therefore correct about every model the demo describes and blind to the one place the
    /// consequence is most visible. A TF weapon's own model is its item's for the same reason, and
    /// is named here through the item schema the engine uses.
    /// </remarks>
    public static HashSet<string> From(
        CarriedItems items,
        IEnumerable<string> heldWeapons)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(heldWeapons);

        HashSet<string> paths = new(items.AttachedModels, StringComparer.OrdinalIgnoreCase);

        foreach (string weapon in heldWeapons)
        {
            if (weapon.Length > 0)
            {
                paths.Add(weapon);
            }
        }

        return paths;
    }
}
