using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// Which activity table each held weapon animates the body with — <c>GetActivityWeaponRole</c> and
/// <c>ActivityList</c>, off the game's own weapon scripts and the item's <c>anim_slot</c>.
/// </summary>
/// <remarks>
/// **A weapon decides how the whole body animates, not just what is in the hands.**
/// <c>CTFWeaponBase::ActivityList</c> (<c>tf_weaponbase.cpp:4208</c>) switches on the weapon's role
/// and returns an <c>acttable_t</c> whose every entry maps a bare activity to a suffixed one —
/// <c>{ ACT_MP_RUN, ACT_MP_RUN_SECONDARY }</c>. So a medic holding a medigun runs with a different
/// animation from a scout holding a scattergun.
///
/// **The role is the script's until the item says otherwise** (B105). <c>GetActivityWeaponRole</c>
/// (<c>tf_weaponbase.cpp:4185</c>) starts from <c>GetTFWpnData().m_iWeaponType</c> — the script's
/// <c>WeaponType</c>, parsed in <c>tf_weapon_parse.cpp:134</c> — and replaces it with
/// <c>CEconItemView::GetAnimationSlot</c> whenever that is non-negative: the item definition's
/// <c>anim_slot</c> in <c>items_game.txt</c>, keyed by the weapon's <c>m_iItemDefinitionIndex</c>.
/// Seventy-five blocks declare one, and the stock demoman launchers are among them — his grenade
/// launcher animates as a secondary and his stickybomb launcher as a primary, the reverse of their
/// scripts. The scripts ship encrypted as <c>.ctx</c> under the key Valve publishes in
/// <c>tf_shareddefs.cpp:1616</c>.
///
/// **What each answer names is a TABLE, spelled as <c>WeaponActivityTable</c> keys it** —
/// <c>MELEEALLCLASS</c>, <c>PRIMARY2</c> — because the role is only ever used to look a row up.
/// `mp_forceactivityset` (<c>:4200</c>) is not read: it is FCVAR_DEVELOPMENTONLY and -1 in every
/// shipped build, so no recording can have set it.
/// </remarks>
/// <param name="readFile">Opens a file from the game, or returns null.</param>
public sealed class WeaponRoles(Func<string, byte[]?> readFile)
{
    /// <summary>
    /// The <c>WeaponType</c> strings and the <c>TF_WPN_TYPE_*</c> each one parses to.
    /// </summary>
    /// <remarks>
    /// Exactly the eight <c>tf_weapon_parse.cpp:134-167</c> compares against. A script naming anything
    /// else — the passtime gun's <c>utility</c> — keeps <c>m_iWeaponType</c>'s
    /// <c>TF_WPN_TYPE_PRIMARY</c> from the constructor (<c>:51</c>), which is what storing nothing and
    /// answering <c>PRIMARY</c> below reproduces. Ordinal, as <c>Q_strcmp</c> is: <c>"Secondary"</c> is none of the eight.
    /// </remarks>
    private static readonly Dictionary<string, int> WeaponTypes = new(StringComparer.Ordinal)
    {
        ["primary"] = 0,
        ["secondary"] = 1,
        ["melee"] = 2,
        ["grenade"] = 3,
        ["building"] = 4,
        ["pda"] = 5,
        ["item1"] = ItemOne,
        ["item2"] = 7,
    };

    /// <summary><c>m_iWeaponType</c> as <c>tf_weapon_parse.cpp:134-167</c> parses a script's <c>WeaponType</c>.</summary>
    /// <param name="weaponType">The key's text, or null with no key or no script.</param>
    /// <returns>A <c>TF_WPN_TYPE_*</c>: the constructor's <c>TF_WPN_TYPE_PRIMARY</c> (<c>:51</c>) for anything not one of the eight.</returns>
    /// <remarks>Case-sensitive, as <c>Q_strcmp</c> is: <c>"Secondary"</c> stays primary.</remarks>
    public static int ParseWeaponType(string? weaponType) =>
        weaponType is not null && WeaponTypes.TryGetValue(weaponType, out int parsed) ? parsed : 0;

    /// <summary><c>TF_WPN_TYPE_ITEM1</c>, <c>tf_item_constants.h:25</c>.</summary>
    private const int ItemOne = 6;

    /// <summary><c>TF_CLASS_DEMOMAN</c>, <c>tf_shareddefs.h:210</c>.</summary>
    private const int Demoman = 4, Spy = 8;

    /// <summary>The class a weapon's role is asked for: a Spy dressed as a Demoman holds the katana as one (tf_weapon_sword.cpp:577-584, 2026-12 SDK).</summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">`GetPlayerClass()->GetClassIndex()`.</param>
    /// <param name="disguiseClass">`m_Shared.GetDisguiseClass()`.</param>
    /// <returns>The class for <see cref="Suffix(string?, int?, int)"/>.</returns>
    public static int? HolderClass(string? serverClass, int? playerClass, int? disguiseClass) =>
        playerClass == Spy && disguiseClass == Demoman && string.Equals(serverClass, Katana, StringComparison.Ordinal) ? Demoman : playerClass;

    /// <summary>The katana's server class, <c>IMPLEMENT_NETWORKCLASS_ALIASED( TFKatana, … )</c> (<c>tf_weapon_sword.cpp:37</c>).</summary>
    private const string Katana = "CTFKatana";

    /// <summary>
    /// The weapons that replace <c>ActivityList</c> itself, so their role — and their item's slot — is
    /// never asked while they have an owner.
    /// </summary>
    /// <remarks>
    /// <c>CTFGrapplingHook::ActivityList</c> (<c>tf_weapon_grapplinghook.cpp:150</c>) and
    /// <c>CPasstimeGun::ActivityList</c> (<c>tf_weapon_passtime_gun.cpp:304</c>) return tables of their
    /// own. Those tables are not ported; what is ported is that the grappling hook's
    /// <c>MELEE_ALLCLASS</c> and the passtime gun's <c>PASSTIME_BALL</c> change nothing.
    /// </remarks>
    private static readonly HashSet<string> OwnActivityLists = new(StringComparer.Ordinal)
    {
        "CTFGrapplingHook",
        "CPasstimeGun",
    };

    /// <summary>The table <c>ActivityList</c> switches a role onto.</summary>
    /// <param name="weaponRole">A <c>TF_WPN_TYPE_*</c>.</param>
    /// <returns>The table's name as <c>WeaponActivityTable</c> keys it.</returns>
    /// <remarks>
    /// <c>tf_weaponbase.cpp:4226-4276</c>. <c>TF_WPN_TYPE_PRIMARY</c> shares its body with
    /// <c>default:</c>, so GRENADE, HEAD, MISC and PASSTIME_BALL — which no case names — run with the
    /// primary table, and so does anything out of range.
    /// </remarks>
    public static string ActivityList(int weaponRole) => weaponRole switch
    {
        1 => "SECONDARY",
        2 => "MELEE",
        4 => "BUILDING",
        5 => "PDA",
        ItemOne => "ITEM1",
        7 => "ITEM2",
        10 => "MELEEALLCLASS",
        11 => "SECONDARY2",
        12 => "PRIMARY2",
        13 => "ITEM3",
        14 => "ITEM4",
        _ => "PRIMARY",
    };

    /// <summary>The table each weapon's script drives in each class's hands, read the first time it is asked.</summary>
    /// <remarks>
    /// Keyed by both, because a weapon's role is not a property of the weapon alone:
    /// <c>tf_weapon_shotgun</c> is a primary for an engineer and a secondary for a soldier, a heavy
    /// and a pyro. See <see cref="WeaponScriptName.Translate"/>. Concurrent: the walk's and the recorder's hosts ask too.
    /// </remarks>
    private readonly ConcurrentDictionary<(string Weapon, int? Class), string> _byServerClass = new();

    /// <summary>A weapon's table from its script; <c>PRIMARY</c> with no script, or a type the engine does not parse.</summary>
    private string Read(string serverClass, int? playerClass)
    {
        foreach (string candidate in WeaponScriptName.Candidates(serverClass, playerClass))
        {
            // Plain text first and then the encrypted form, which is the engine's own order in
            // ReadEncryptedKVFile — a loose .txt is how a mod overrides a weapon. WeaponScript owns
            // that order and the cipher key, since the explosion effects read the same files (B415).
            // The first script that exists is the weapon's, whether or not it named a type
            // this understands — trying the next candidate would read a different weapon.
            if (WeaponScript.Read(readFile, candidate) is { } script)
            {
                return ActivityList(ParseWeaponType(script.Value("WeaponType")));
            }
        }

        return ActivityList(0);
    }

    /// <summary>The table a weapon's script drives, before any item is asked.</summary>
    /// <param name="serverClass">The weapon's server class, or null when nothing is held.</param>
    /// <returns>The table's name, defaulting to <c>PRIMARY</c>.</returns>
    /// <remarks>
    /// **Primary is the default in the engine too**, not a guess made here:
    /// <c>ActivityList</c>'s switch has <c>case TF_WPN_TYPE_PRIMARY:</c> sharing its body with
    /// <c>default:</c>. A weapon whose script is missing therefore animates exactly as the engine
    /// would animate one whose type it did not recognise.
    /// </remarks>
    public string Suffix(string? serverClass) => Suffix(serverClass, playerClass: null);

    /// <summary>The table a weapon's script drives in a particular class's hands, before any item is asked.</summary>
    /// <param name="serverClass">The weapon's server class, or null when nothing is held.</param>
    /// <param name="playerClass">Who is holding it, or null when the demo did not say.</param>
    /// <returns>The table's name, defaulting to <c>PRIMARY</c>.</returns>
    public string Suffix(string? serverClass, int? playerClass) => serverClass is null
        ? ActivityList(0)
        : _byServerClass.GetOrAdd((serverClass, playerClass), static (key, roles) => roles.Read(key.Weapon, key.Class), this);

    /// <summary>The table a weapon animates with, once its item has had its say.</summary>
    /// <param name="serverClass">The weapon's server class, or null when nothing is held.</param>
    /// <param name="playerClass">Who is holding it, or null when the demo did not say.</param>
    /// <param name="animSlot">
    /// The item's <c>GetAnimationSlot()</c>: a <c>TF_WPN_TYPE_*</c>, -2 for <c>FORCE_NOT_USED</c>, or -1 when the item
    /// names none or there is no item at all (<c>econ_item_view.cpp:1093-1103</c>).
    /// </param>
    /// <returns>The table's name, defaulting to <c>PRIMARY</c>.</returns>
    /// <remarks>
    /// <code>
    ///   int iWeaponRole = GetTFWpnData().m_iWeaponType;                 // tf_weaponbase.cpp:4187
    ///   ...
    ///       int iMaybeOverrideAnimSlot = pEconItemView->GetAnimationSlot();
    ///       if ( iMaybeOverrideAnimSlot >= 0 )
    ///           iWeaponRole = iMaybeOverrideAnimSlot;                    // :4192-4196
    /// </code>
    ///
    /// **Two classes answer before or instead of that.** <c>CTFKatana::GetActivityWeaponRole</c> returns ITEM1 for a
    /// demoman without asking the item (<c>tf_weapon_sword.cpp:577-587</c>), and the two weapons that replace
    /// <c>ActivityList</c> never ask for a role at all — see <see cref="OwnActivityLists"/>.
    /// </remarks>
    public string Suffix(string? serverClass, int? playerClass, int animSlot)
    {
        // A Spy dressed as a Demoman comes here as one: HolderClass.
        if (string.Equals(serverClass, Katana, StringComparison.Ordinal) && playerClass == Demoman)
        {
            return ActivityList(ItemOne);
        }

        return animSlot >= 0 && !OwnActivityLists.Contains(serverClass ?? string.Empty)
            ? ActivityList(animSlot)
            : Suffix(serverClass, playerClass);
    }
}
