using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The model a worn item is drawn from when Valve has moved the file the demo names (D303, B1041; above the engine, which
/// draws `models/error.mdl`).
/// </summary>
/// <remarks>
/// **Nothing else about a model is decided here** (B957). A TF weapon's is the host's, chosen as its update arrives
/// (`CTFWeaponBase::UpdateModelIndex`, `tf_weaponbase.cpp:3462-3484`; `TfWeaponModels`). A wearable's is its
/// networked one: `UpdateModelToClass` is `#ifdef TF_DLL`, the server's (`econ_entity.cpp:382-420`), and
/// `CTFWearable::GetWorldModelIndex` draws `m_nWorldModelIndex` or `m_nModelIndex` (`tf_item_wearable.cpp:453-509`). A
/// dropped weapon is no econ entity and draws the model the server set (`tf_dropped_weapon.cpp:98`).
/// </remarks>
public static class WornItemFiles
{
    /// <summary>Renames the model of each worn item, a corpse's copy of one included.</summary>
    /// <param name="drawn">The props for this moment, edited in place.</param>
    /// <param name="players">Players, for the wearer's class: a file differs per class.</param>
    /// <param name="shipped">
    /// What to draw for a name, item and class, the name itself when its file is there.
    /// <see cref="WeaponModels.Shipped"/> in production.
    /// </param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static void Resolve(
        IList<SceneProp> drawn, IReadOnlyList<ScenePlayer> players, Func<string, int?, int?, string> shipped)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(shipped);

        for (int index = 0; index < drawn.Count; index++)
        {
            SceneProp prop = drawn[index];

            // A corpse's copy of a hat has its item apart.
            if (!prop.TfWearable && prop.GibItem is null)
            {
                continue;
            }

            string draws = shipped(
                prop.ModelPath,
                prop.ItemDefinitionIndex ?? prop.GibItem?.DefinitionIndex,
                prop.WearerClass ?? ClassOf(players, prop.AttachedTo ?? prop.OwnedBy, prop.OfDisguise));

            if (!string.Equals(draws, prop.ModelPath, StringComparison.Ordinal))
            {
                drawn[index] = prop with { ModelPath = draws };
            }
        }
    }

    /// <summary>Which class the wearer plays, or is disguised as; null for no known player.</summary>
    private static int? ClassOf(IReadOnlyList<ScenePlayer> players, int? wearer, bool disguise)
    {
        // Indexed, because a `foreach` over the interface boxes an enumerator on every call.
        for (int at = 0; wearer is not null && at < players.Count; at++)
        {
            if (players[at].EntityIndex == wearer)
            {
                return (disguise ? players[at].DisguiseClass : null) ?? players[at].PlayerClass;
            }
        }

        return null;
    }
}
