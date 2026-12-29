using System;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The min-mode offset — `tf_use_min_viewmodels` and the weapon's `min_viewmodel_offset`
/// (`CTFViewModel::CalcViewModelView`, `tf_viewmodel.cpp:196-221`; `CTFWeaponBase::GetViewmodelOffset`,
/// `tf_weaponbase.cpp:6937-6953`; B525).
/// </summary>
/// <remarks>
/// <code>
/// bool bMinMode = tf_use_min_viewmodels.GetBool();
/// if ( bMinMode ) {
///     AngleVectors( eyeAngles, &amp;forward, &amp;right, &amp;up );
///     viewmodelOffset = pWeapon->GetViewmodelOffset();     // UTIL_StringToVector of the string attribute, else zero
///     vecNewOrigin += viewmodelOffset.x * forward + viewmodelOffset.y * right + viewmodelOffset.z * up;
/// }
/// </code>
/// Applied to the origin BEFORE the base adds the bob. *Not built:* `tf_viewmodels_offset_override` (a cheat) and
/// the inspect animation's blend of the offset (`Gain( 1 − s_inspectInterp, 0.5 )`), which is one while nobody is
/// inspecting.
/// </remarks>
public static class MinViewmodel
{
    /// <summary>
    /// `CALL_ATTRIB_HOOK_STRING( attr_min_viewmodel_offset, min_viewmodel_offset )` on the held weapon
    /// (tf_weaponbase.cpp:6942): a hook walks the weapon item's attributes, and an owned item's networked demo list holds
    /// no strings (econ_item_view.cpp:633, B760), so only a definition walk finds it.
    /// </summary>
    /// <param name="held">The player whose eye it is, or null.</param>
    /// <param name="items">The item schema, or null.</param>
    /// <returns>The attribute, or null.</returns>
    /// <remarks>
    /// The definition and the walk are the same item's: the active weapon's, or <c>WeaponItem</c> when its entity did not
    /// arrive — *interpolated* as read through its definition. *Not built:* the hook also asks the weapon's attribute
    /// providers (attribute_manager.cpp:499-553), whose items could carry the string; no shipped wearable does.
    /// </remarks>
    public static string? OffsetAttribute(Core.Scene.ScenePlayer? held, Content.Assets.ItemSchema? items)
    {
        if (held is not { } player)
        {
            return null;
        }

        Core.Scene.SceneItem? weapon = player.ActiveWeaponItem();

        return weapon is { Wire.IteratesDefinition: false } || (weapon?.DefinitionIndex ?? player.WeaponItem) is not { } definition
            ? null
            : items?.DefinitionStringAttribute(definition, "min_viewmodel_offset");
    }

    /// <summary>Moves the eye by a weapon's min-mode offset.</summary>
    /// <param name="eye">The eye.</param>
    /// <param name="on">`tf_use_min_viewmodels`.</param>
    /// <param name="attribute">The weapon item's `min_viewmodel_offset`, such as <c>10 -3 -10</c>; null for none.</param>
    /// <returns>The eye, moved.</returns>
    public static ViewmodelPlacement Offset(ViewmodelPlacement eye, bool on, string? attribute)
    {
        if (!on || string.IsNullOrEmpty(attribute))
        {
            return eye;
        }

        // `UTIL_StringToVector`: up to three numbers, each `atof` of the text up to the next space.
        string[] parts = attribute.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Span<float> offset = stackalloc float[3];

        for (int axis = 0; axis < 3 && axis < parts.Length; axis++)
        {
            offset[axis] = (float)Core.Primitives.CStdlib.Atof(parts[axis]);
        }

        (float fx, float fy, float fz) = AngleVectors.Forward(eye.Pitch, eye.Yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(eye.Pitch, eye.Yaw, eye.Roll);
        (float ux, float uy, float uz) = AngleVectors.Up(eye.Pitch, eye.Yaw, eye.Roll);

        return eye with
        {
            X = eye.X + (offset[0] * fx) + (offset[1] * rx) + (offset[2] * ux),
            Y = eye.Y + (offset[0] * fy) + (offset[1] * ry) + (offset[2] * uy),
            Z = eye.Z + (offset[0] * fz) + (offset[1] * rz) + (offset[2] * uz),
        };
    }
}
