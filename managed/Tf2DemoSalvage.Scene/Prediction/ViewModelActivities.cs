using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Scene.Prediction;

/// <summary>
/// `CEconEntity::TranslateViewmodelHandActivity` (`econ_entity.cpp:333-345`) and `CTFWeaponBase`'s
/// `TranslateViewmodelHandActivityInternal` (`tf_weaponbase.cpp:4513-4542`): what `SendWeaponAnim` asks the arms model
/// for, where a weapon is drawn bone-merged to the hands (B862).
/// </summary>
/// <remarks>
/// `s_viewmodelacttable` (`tf_weaponbase.cpp:4292-4508`) is held here as its rule: each row's weapon activity is its base
/// activity with the role's prefix after `ACT_`, an `ACT_MP_` base losing its `MP_`, except the melee role's special and
/// backstab rows, which map to themselves, and the second primary role's three reload rows, which end in `_3`. Each role
/// lists the bases it has rows for.
/// </remarks>
public static class ViewModelActivities
{
    private static readonly string[] Lowering = ["ACT_VM_IDLE_TO_LOWERED", "ACT_VM_IDLE_LOWERED", "ACT_VM_LOWERED_TO_IDLE"];

    private static readonly string[] Common =
        ["ACT_VM_DRAW", "ACT_VM_HOLSTER", "ACT_VM_IDLE", "ACT_VM_PULLBACK", "ACT_VM_PRIMARYATTACK"];

    private static readonly string[] ReloadSteps = ["ACT_RELOAD_START", "ACT_RELOAD_FINISH"];

    private static readonly string[] Attacks =
    [
        "ACT_MP_ATTACK_STAND_PREFIRE", "ACT_MP_ATTACK_STAND_POSTFIRE", "ACT_MP_ATTACK_STAND_STARTFIRE",
        "ACT_MP_ATTACK_CROUCH_PREFIRE", "ACT_MP_ATTACK_CROUCH_POSTFIRE", "ACT_MP_ATTACK_SWIM_PREFIRE",
        "ACT_MP_ATTACK_SWIM_POSTFIRE",
    ];

    private static readonly string[] Swings = ["ACT_VM_HITCENTER", "ACT_VM_SWINGHARD"];

    private static readonly string[] Identity =
    [
        "ACT_VM_DRAW_SPECIAL", "ACT_VM_HOLSTER_SPECIAL", "ACT_VM_IDLE_SPECIAL", "ACT_VM_PULLBACK_SPECIAL",
        "ACT_VM_PRIMARYATTACK_SPECIAL", "ACT_VM_SECONDARYATTACK_SPECIAL", "ACT_VM_HITCENTER_SPECIAL",
        "ACT_VM_SWINGHARD_SPECIAL", "ACT_VM_IDLE_TO_LOWERED_SPECIAL", "ACT_VM_IDLE_LOWERED_SPECIAL",
        "ACT_VM_LOWERED_TO_IDLE_SPECIAL", "ACT_BACKSTAB_VM_DOWN", "ACT_BACKSTAB_VM_UP", "ACT_BACKSTAB_VM_IDLE",
    ];

    /// <summary>`TF_WPN_TYPE_*` (`tf_item_constants.h:17-34`).</summary>
    private const int Primary = 0, Secondary = 1, Melee = 2, Pda = 5, Item1 = 6, Item2 = 7, MeleeAllClass = 10,
        Secondary2 = 11, Primary2 = 12, Item3 = 13, Item4 = 14;

    private static readonly FrozenDictionary<int, FrozenDictionary<string, string>> Table = new Dictionary<int, FrozenDictionary<string, string>>
    {
        [Primary] = Rows("PRIMARY", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", .. ReloadSteps, "ACT_VM_DRYFIRE", .. Lowering, .. Attacks]),
        [Secondary] = Rows("SECONDARY", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", .. ReloadSteps, "ACT_VM_DRYFIRE", .. Lowering, .. Attacks]),
        [Melee] = Rows("MELEE", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", "ACT_VM_DRYFIRE", .. Lowering, .. Swings, .. Attacks], Identity),
        [Pda] = Rows("PDA", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", "ACT_VM_DRYFIRE", .. Lowering]),
        [Item1] = Rows("ITEM1", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", .. ReloadSteps, "ACT_VM_DRYFIRE", .. Lowering, .. Attacks]),
        [Item2] = Rows("ITEM2", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", "ACT_VM_DRYFIRE", .. Lowering, .. Attacks]),
        [Item3] = Rows("ITEM3", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", "ACT_VM_DRYFIRE", .. Lowering, .. Attacks]),
        [Item4] = Rows("ITEM4", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", "ACT_VM_DRYFIRE", .. Lowering, .. Attacks]),
        [MeleeAllClass] = Rows("MELEE_ALLCLASS", [.. Common, "ACT_VM_SECONDARYATTACK", "ACT_VM_RELOAD", "ACT_VM_DRYFIRE", .. Lowering, .. Swings]),
        [Secondary2] = Rows("SECONDARY2", [.. Common, "ACT_VM_RELOAD", .. ReloadSteps, "ACT_VM_DRYFIRE", .. Lowering]),
        [Primary2] = Rows("PRIMARY", [.. Common, "ACT_VM_RELOAD", .. ReloadSteps, "ACT_VM_DRYFIRE", .. Lowering], suffixed: ["ACT_VM_RELOAD", .. ReloadSteps]),
    }.ToFrozenDictionary();

    /// <summary>One role's rows.</summary>
    /// <param name="prefix">The role's prefix.</param>
    /// <param name="bases">The bases mapped by the rule.</param>
    /// <param name="identity">Bases that map to themselves.</param>
    /// <param name="suffixed">Bases whose mapped name ends in `_3`.</param>
    private static FrozenDictionary<string, string> Rows(
        string prefix, string[] bases, string[]? identity = null, string[]? suffixed = null)
    {
        Dictionary<string, string> rows = new(StringComparer.Ordinal);
        foreach (string activity in bases)
        {
            string rest = activity["ACT_".Length..];
            rest = rest.StartsWith("MP_", StringComparison.Ordinal) ? rest["MP_".Length..] : rest;
            string mapped = $"ACT_{prefix}_{rest}";
            rows[activity] = suffixed?.Contains(activity) is true ? mapped + "_3" : mapped;
        }

        foreach (string activity in identity ?? [])
        {
            rows[activity] = activity;
        }

        return rows.ToFrozenDictionary(StringComparer.Ordinal);
    }

    /// <summary>
    /// `CTFDecapitationMeleeWeaponBase::TranslateViewmodelHandActivityInternal`'s demoman map (`tf_weapon_sword.cpp:108-148`),
    /// applied before the base translation; `ACT_VM_SECONDARYATTACK` goes to the primary attack's special.
    /// </summary>
    private static readonly FrozenDictionary<string, string> DemomanSpecial = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ACT_VM_DRAW"] = "ACT_VM_DRAW_SPECIAL",
        ["ACT_VM_HOLSTER"] = "ACT_VM_HOLSTER_SPECIAL",
        ["ACT_VM_IDLE"] = "ACT_VM_IDLE_SPECIAL",
        ["ACT_VM_PULLBACK"] = "ACT_VM_PULLBACK_SPECIAL",
        ["ACT_VM_PRIMARYATTACK"] = "ACT_VM_PRIMARYATTACK_SPECIAL",
        ["ACT_VM_SECONDARYATTACK"] = "ACT_VM_PRIMARYATTACK_SPECIAL",
        ["ACT_VM_HITCENTER"] = "ACT_VM_HITCENTER_SPECIAL",
        ["ACT_VM_SWINGHARD"] = "ACT_VM_SWINGHARD_SPECIAL",
        ["ACT_VM_IDLE_TO_LOWERED"] = "ACT_VM_IDLE_TO_LOWERED_SPECIAL",
        ["ACT_VM_IDLE_LOWERED"] = "ACT_VM_IDLE_LOWERED_SPECIAL",
        ["ACT_VM_LOWERED_TO_IDLE"] = "ACT_VM_LOWERED_TO_IDLE_SPECIAL",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>A demoman's decapitation weapon's activity before the base translation, unless its slot is the all-class melee.</summary>
    /// <param name="activity">The base activity.</param>
    /// <param name="animSlot">The item's `GetAnimationSlot()`.</param>
    /// <returns>The `_SPECIAL` activity, or the activity itself.</returns>
    public static string ForDemomanDecapitation(string activity, int animSlot) =>
        animSlot != MeleeAllClass ? Special(activity) : activity;

    /// <summary>
    /// The `_SPECIAL` activity, the same map in `CTFBat_Wood::SendWeaponAnim` (`tf_weapon_bat.cpp:543-592`), or the activity
    /// itself.
    /// </summary>
    /// <param name="activity">The base activity.</param>
    /// <returns>The `_SPECIAL` activity, or the activity itself.</returns>
    public static string Special(string activity) =>
        DemomanSpecial.TryGetValue(activity, out string? special) ? special : activity;

    /// <summary>`s_viewmodelacttable`'s answer for an activity and a role, or the activity itself where no row matches.</summary>
    /// <param name="activity">The base activity.</param>
    /// <param name="role">The weapon role.</param>
    /// <returns>The weapon activity.</returns>
    public static string ForRole(string activity, int role)
    {
        ArgumentNullException.ThrowIfNull(activity);

        return Table.TryGetValue(role, out FrozenDictionary<string, string>? rows) && rows.TryGetValue(activity, out string? mapped)
            ? mapped
            : activity;
    }

    /// <summary>`TranslateViewmodelHandActivity` for a TF weapon with no override of its own.</summary>
    /// <param name="activity">The activity `SendWeaponAnim` was asked for.</param>
    /// <param name="attachesToHands">Its item is valid and `ShouldAttachToHands`; false leaves the activity.</param>
    /// <param name="itemOverride">
    /// `GetActivityOverride( owner team, activity )` of its item, null when the weapon has no owner entity or no valid item.
    /// </param>
    /// <param name="weaponType">`GetViewModelWeaponRole()`: the script's `m_iWeaponType`.</param>
    /// <param name="animSlot">The item's `GetAnimationSlot()`, -1 for none; a value of 0 or more replaces the role.</param>
    /// <returns>The activity the weapon's model is asked for.</returns>
    public static string Translate(string activity, bool attachesToHands, Func<string, string>? itemOverride, int weaponType, int animSlot)
    {
        ArgumentNullException.ThrowIfNull(activity);

        if (!attachesToHands)
        {
            return activity;
        }

        if (itemOverride?.Invoke(activity) is { } overridden && !string.Equals(overridden, activity, StringComparison.Ordinal))
        {
            return overridden;
        }

        return ForRole(activity, animSlot >= 0 ? animSlot : weaponType);
    }
}
