using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The TF2VRH branch of `CTFWearable::GetWorldModelIndex` (`tf_item_wearable.cpp:457-471`), for one drawn frame.
/// </summary>
/// <param name="alternate">
/// An item's `GetPlayerDisplayModelAlt( iClass )` when it is "The TF2VRH", else null (<see cref="WeaponModels.VrHeadsetModel"/>).
/// </param>
/// <param name="tables">
/// Each model's first arrival tick in the model tables (<see cref="MomentScene.FirstModelArrivals"/>); null for no recording,
/// which finds every name.
/// </param>
/// <param name="tick">The drawn tick.</param>
internal sealed class HeadsetLookup(Func<int, int, string?> alternate, IReadOnlyDictionary<string, int>? tables, double tick)
{
    /// <summary>The model the TF2VRH draws this frame, or null when the branch does not apply.</summary>
    /// <param name="prop">The drawn prop.</param>
    /// <param name="players">This moment's players.</param>
    /// <returns>The alternate model; "" when no table names it (`GetModelIndex` returns -1, the NULL model); null otherwise.</returns>
    /// <remarks>
    /// The branch: a `CTFWearable` past `m_nWorldModelIndex == 0` (`:454-455`; the prop's model is the latched creation
    /// model, "" for index 0), the item is the TF2VRH, `GetOwnerEntity()` is a TF player who `IsUsingVRHeadset()`
    /// (`GetPlayerClass()` returns a member's address, never null, so class 0 asks slot 0), and the alternate is non-empty.
    /// </remarks>
    public string? ModelFor(SceneProp prop, IReadOnlyList<ScenePlayer> players)
    {
        if (!prop.TfWearable || prop.ItemDefinitionIndex is not { } item || prop.ModelPath.Length == 0
            || prop.OwnedBy is not { } owner)
        {
            return null;
        }

        for (int at = 0; at < players.Count; at++)
        {
            if (players[at].EntityIndex != owner)
            {
                continue;
            }

            if (!players[at].UsingVRHeadset || alternate(item, players[at].PlayerClass ?? 0) is not { Length: > 0 } name)
            {
                return null;
            }

            return tables is null || (tables.TryGetValue(name, out int arrived) && arrived <= tick) ? name : string.Empty;
        }

        return null;
    }
}
