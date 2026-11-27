using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Which items are visible to the person watching — TF2's vision filters (B354).
/// </summary>
/// <remarks>
/// **`CEconEntity::ShouldDraw` is two lines and this is the first one** (<c>econ_entity.cpp:1800</c>):
///
/// <code>
///   bool CEconEntity::ShouldDraw()
///   {
///       if ( ShouldHideForVisionFilterFlags() )
///           return false;
///       return BaseClass::ShouldDraw();
///   }
/// </code>
///
/// An item declaring <c>vision_filter_flags</c> is drawn only to a viewer who has that vision — and
/// **the viewer, not the wearer**, which is what makes a Balloonicorn invisible to the eight players
/// who are not in Pyroland while its owner sees it perfectly well.
///
/// **23 shipped items declare a filter**, measured: the Pet Balloonicorn (738), the Infernal
/// Orchestrina (745), the Burning Bongos (746) and the Pet Reindoonicorn (995) at
/// <c>TF_VISION_FILTER_PYRO</c>, and the nineteen MvM robot skins 30143–30161 at
/// <c>TF_VISION_FILTER_ROME</c> (<c>shareddefs.h:977</c>).
///
/// **The viewer's flags are `g_nLocalPlayerVisionFlags` of the frame** (B873 review 7, item 2): the one value the
/// timeline computes per frame (`LocalVisionHistory` — the recorder's opt-in providers, the holiday, the freeze cam,
/// SourceTV's spectator with the watcher's `tf_spectate_pyrovision`, Rome by the opt-in attribute) and the scene reads,
/// as drawn models and holiday lights read it. Review 6 and earlier recomputed it here from the recorder's worn items,
/// which returned 0 for SourceTV and ignored the cvar, the freeze cam, the providers and Rome.
/// </remarks>
public static class VisionVisibility
{
    /// <summary>The attribute an item grants its wearer, as the schema names it.</summary>
    /// <remarks>
    /// `CALL_ATTRIB_HOOK_INT( nVisionOptInFlags, vision_opt_in_flags )` (<c>c_tf_player.cpp:8043</c>).
    /// The attribute's NAME is what <c>ItemSchema.AttributeDefinitionIndex</c> takes; its class is
    /// the same words with underscores, and they are not interchangeable.
    /// </remarks>
    public const string OptInAttribute = "vision opt in flags";

    /// <summary>`TF_VISION_FILTER_HALLOWEEN` (shareddefs.h:978).</summary>
    public const int HalloweenFlag = 1 << 1;

    /// <summary>Drops the items the person watching has no vision for.</summary>
    /// <param name="scene">Everything the timeline says exists at this tick.</param>
    /// <param name="viewer">The frame's `g_nLocalPlayerVisionFlags` (<see cref="MomentScene.ViewerVisionFlags"/>).</param>
    /// <param name="required">What an item requires, by definition index; 0 for most.</param>
    /// <returns>What to draw.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Every requested bit, not any** — `( nLocalPlayerFlags &amp; nFlags ) == nFlags`
    /// (<c>cdll_util.cpp:125</c>). No shipped item asks for two visions at once, so an overlap test
    /// would agree on all 23 and be wrong anyway.
    ///
    /// Returns the original list when nothing was dropped, like the other filters here: a scene with
    /// no Pyroland item in it — which is nearly every scene — pays a walk and no allocation.
    /// </remarks>
    public static IReadOnlyList<SceneProp> Visible(
        IReadOnlyList<SceneProp> scene, int viewer, Func<int, int> required)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(required);

        int hidden = 0;

        foreach (SceneProp prop in scene)
        {
            if (Hidden(prop, viewer, required))
            {
                hidden++;
            }
        }

        if (hidden == 0)
        {
            return scene;
        }

        List<SceneProp> kept = new(scene.Count - hidden);

        foreach (SceneProp prop in scene)
        {
            if (!Hidden(prop, viewer, required))
            {
                kept.Add(prop);
            }
        }

        return kept;
    }

    /// <summary>Whether this prop is one the watcher cannot see.</summary>
    private static bool Hidden(SceneProp prop, int viewer, Func<int, int> required)
    {
        if (prop.ItemDefinitionIndex is not { } item)
        {
            return false;
        }

        int wanted = required(item);

        // `if ( nVisionFilterFlags != 0 )` guards the whole test (`econ_entity.cpp:1821`), so an
        // item asking for nothing is never hidden — which is all but 23 of them.
        return wanted != 0 && (viewer & wanted) != wanted;
    }
}
