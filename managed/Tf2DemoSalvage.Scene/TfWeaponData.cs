using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a weapon's script and a class's script say about ammunition, read once per name.</summary>
/// <remarks>
/// `FileWeaponInfo_t::Parse` (game/shared/weapon_parse.cpp): `clip_size` defaults to `WEAPON_NOCLIP` (-1),
/// `primary_ammo` names an ammo definition — "None" or an unknown name is -1 (`GetAmmoDef()->Index`). TF's ammo
/// definitions are registered in `ETFAmmoType` order with `TF_AMMO_DUMMY` first "to make the CAmmoDef indices correct",
/// so a name's index is its enum value. `TFPlayerClassData_t::ParseData` (tf_classdata.cpp:170) reads `AmmoMax` by those
/// same names. Both files are encrypted `.ctx`, read the way <see cref="WeaponScript"/> reads them.
/// </remarks>
/// <param name="read">Reads a game file.</param>
public sealed class TfWeaponData(Func<string, byte[]?> read)
{
    /// <summary>`TF_AMMO_METAL`.</summary>
    public const int AmmoMetal = 3;

    /// <summary>`TF_AMMO_GRENADES1`, a Sandman's ball.</summary>
    public const int AmmoGrenades1 = 4;

    // `g_aAmmoNames`' order, which is `ETFAmmoType`'s (tf_shareddefs.h:357).
    private static readonly string[] AmmoNames =
    [
        "TF_AMMO_DUMMY", "TF_AMMO_PRIMARY", "TF_AMMO_SECONDARY", "TF_AMMO_METAL", "TF_AMMO_GRENADES1", "TF_AMMO_GRENADES2",
        "TF_AMMO_GRENADES3",
    ];

    // `g_aPlayerClassNames_NonLocalized`, 1 Scout through 9 Engineer.
    private static readonly string[] ClassFiles =
    [
        "", "scout", "sniper", "soldier", "demoman", "medic", "heavyweapons", "pyro", "spy", "engineer",
    ];

    private readonly Dictionary<(string ServerClass, int PlayerClass), (int MaxClip1, int PrimaryAmmo, bool NamesAmmo)> _weapons = [];
    private readonly Dictionary<int, int[]> _ammoMax = [];
    private readonly Dictionary<int, int?> _classHealth = [];
    private KeyValuesTree? _objects;

    // `g_ObjectInfos`' names, in `ObjectType_t` order (tf_shareddefs.cpp).
    private static readonly string[] ObjectNames = ["OBJ_DISPENSER", "OBJ_TELEPORTER", "OBJ_SENTRYGUN", "OBJ_ATTACHMENT_SAPPER"];
    private readonly Dictionary<(string ServerClass, int PlayerClass), (bool DrawCrosshair, IReadOnlyList<Hud.HudTexture> Icons)> _hud = [];

    // Each weapon script by bare name, a miss as null: `m_WeaponInfoDatabase`, one parse per name.
    private readonly Dictionary<string, KeyValuesTree?> _scripts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The weapon script of that bare name, parsed once for every question asked of it; null when neither form exists.</summary>
    private KeyValuesTree? Script(string name)
    {
        if (!_scripts.TryGetValue(name, out KeyValuesTree? data))
        {
            data = WeaponScript.Read(read, name) is { } script ? KeyValuesTree.Load(script.Text.ToArray(), name, _ => null) : null;
            _scripts[name] = data;
        }

        return data;
    }

    /// <summary>
    /// `PrecacheFileWeaponInfoDatabase` (`weapon_parse.cpp:163-194`), which `W_Precache` runs at level start
    /// (`c_world.cpp:149`): every script `scripts/weapon_manifest.txt` names, read and parsed now rather than at its weapon's
    /// first frame.
    /// </summary>
    public void Precache()
    {
        foreach (string name in WeaponScript.Manifest(read))
        {
            Script(name);
        }
    }

    /// <summary>A weapon's script: its `clip_size` and its primary ammo type.</summary>
    /// <param name="serverClass">The weapon's server class, such as `CTFScatterGun`.</param>
    /// <param name="playerClass">Who holds it, for the per-class script names.</param>
    /// <returns>
    /// `iMaxClip1`, the ammo index, and whether `szAmmo1` is non-empty — `Precache`'s guard for the metal override;
    /// (-1, -1, false) when no script could be found.
    /// </returns>
    public (int MaxClip1, int PrimaryAmmo, bool NamesAmmo) Weapon(string serverClass, int? playerClass)
    {
        ArgumentNullException.ThrowIfNull(serverClass);

        (string, int) key = (serverClass, playerClass ?? 0);

        if (_weapons.TryGetValue(key, out (int, int, bool) known))
        {
            return known;
        }

        (int MaxClip1, int PrimaryAmmo, bool NamesAmmo) found = (-1, -1, false);

        foreach (string candidate in WeaponScriptName.Candidates(serverClass, playerClass))
        {
            // Parsed as KeyValues rather than scanned: the shipped scripts write some keys bare — `clip_size 4`.
            if (Script(candidate) is not { } data)
            {
                continue;
            }

            string? ammo = data.Find("primary_ammo")?.Value;

            found = (Int(data.Find("clip_size")?.Value, -1), AmmoIndex(ammo), ammo is { Length: > 0 });
            break;
        }

        _weapons[key] = found;

        return found;
    }

    /// <summary>What the HUD reads of a weapon's script: `m_bDrawCrosshair` and the `TextureData` icons.</summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">Who holds it.</param>
    /// <returns>
    /// `DrawCrosshair` (tf_weapon_parse.cpp:78, `GetInt( "DrawCrosshair", 1 ) > 0`) and the script's icons as
    /// `LoadWeaponSprites` reads them (weapons_resource.cpp:111); true and none when no script is found.
    /// </returns>
    public (bool DrawCrosshair, IReadOnlyList<Hud.HudTexture> Icons) WeaponHud(string serverClass, int? playerClass)
    {
        ArgumentNullException.ThrowIfNull(serverClass);

        (string, int) key = (serverClass, playerClass ?? 0);

        if (_hud.TryGetValue(key, out (bool, IReadOnlyList<Hud.HudTexture>) known))
        {
            return known;
        }

        (bool DrawCrosshair, IReadOnlyList<Hud.HudTexture> Icons) found = (true, []);

        foreach (string candidate in WeaponScriptName.Candidates(serverClass, playerClass))
        {
            if (Script(candidate) is not { } data)
            {
                continue;
            }

            found = (Int(data.Find("DrawCrosshair")?.Value, 1) > 0, Hud.HudTextures.Parse(data));
            break;
        }

        _hud[key] = found;

        return found;
    }

    /// <summary>`m_aAmmoMax[ammo]` for a class — before any attribute.</summary>
    /// <param name="playerClass">1 Scout through 9 Engineer.</param>
    /// <param name="ammo">The ammo index.</param>
    /// <returns>The maximum; 0 for a class or ammo the scripts do not name.</returns>
    public int AmmoMax(int playerClass, int ammo)
    {
        if (playerClass < 1 || playerClass >= ClassFiles.Length || ammo < 0 || ammo >= AmmoNames.Length)
        {
            return 0;
        }

        if (!_ammoMax.TryGetValue(playerClass, out int[]? maxima))
        {
            maxima = new int[AmmoNames.Length];

            if (WeaponScript.Read(read, "playerclasses/" + ClassFiles[playerClass]) is { } script &&
                KeyValuesTree.Load(script.Text.ToArray(), script.Name, _ => null).Find("AmmoMax") is { } ammoMax)
            {
                // `ParseData` reads indices 1 up; index 0 stays `TF_AMMO_DUMMY`, which is 0.
                for (int index = 1; index < AmmoNames.Length; index++)
                {
                    maxima[index] = Int(ammoMax.Find(AmmoNames[index])?.Value, 0);
                }
            }

            _ammoMax[playerClass] = maxima;
        }

        return maxima[ammo];
    }

    /// <summary>`TFPlayerClassData_t::m_nMaxHealth`: the class script's <c>"health_max"</c> (tf_classdata.cpp:153; B1322) — what `GetDisguiseMaxHealth` returns.</summary>
    /// <param name="playerClass">1 Scout through 9 Engineer.</param>
    /// <returns>The health, or null when the class has no script (`GetDisguiseMaxHealth`'s fallback is the caller's).</returns>
    public int? ClassMaxHealth(int playerClass)
    {
        if (playerClass < 1 || playerClass >= ClassFiles.Length)
        {
            return null;
        }

        if (!_classHealth.TryGetValue(playerClass, out int? health))
        {
            health = WeaponScript.Read(read, "playerclasses/" + ClassFiles[playerClass]) is { } script
                ? Int(KeyValuesTree.Load(script.Text.ToArray(), script.Name, _ => null).Find("health_max")?.Value, 0)
                : null;
            _classHealth[playerClass] = health;
        }

        return health;
    }

    /// <summary>`GetObjectInfo( type )->m_Cost` (`scripts/objects.txt`).</summary>
    /// <param name="objectType">As <see cref="ObjectInfo"/>'s.</param>
    /// <returns>The cost in metal; 0 for a type the file does not describe.</returns>
    public int ObjectCost(int objectType)
    {
        if (objectType < 0 || objectType >= ObjectNames.Length)
        {
            return 0;
        }

        _objects ??= read("scripts/objects.txt") is { } bytes ? KeyValuesTree.Load(bytes, "scripts/objects.txt", _ => null) : null;

        return Int(_objects?.Find(ObjectNames[objectType])?.Find("Cost")?.Value, 0);
    }

    /// <summary>`GetObjectInfo( type )` as the target ID reads it (tf_shareddefs.cpp:1452, `scripts/objects.txt`).</summary>
    /// <param name="objectType">`OBJ_DISPENSER` 0, `OBJ_TELEPORTER` 1, `OBJ_SENTRYGUN` 2, `OBJ_ATTACHMENT_SAPPER` 3.</param>
    /// <param name="mode">`GetObjectMode()`.</param>
    /// <returns>
    /// `m_AltModes[mode].pszStatusName` and `.pszModeName`, and `m_iNumAltModes` — `iIndex - 1` over the `AltModeN` blocks
    /// (:1533), and mode 0's status name the object's own (:1537).
    /// </returns>
    public (string? StatusName, string? ModeName, int NumAltModes) ObjectInfo(int objectType, int mode)
    {
        if (objectType < 0 || objectType >= ObjectNames.Length)
        {
            return (null, null, 0);
        }

        _objects ??= read("scripts/objects.txt") is { } bytes ? KeyValuesTree.Load(bytes, "scripts/objects.txt", _ => null) : null;

        if (_objects?.Find(ObjectNames[objectType]) is not { } info)
        {
            return (null, null, 0);
        }

        int count = 0;

        if (info.Find("AltModes") is { } altModes)
        {
            while (altModes.Find("AltMode" + count.ToString(CultureInfo.InvariantCulture)) is not null)
            {
                count++;
            }

            count--;
        }

        KeyValuesTree? altMode = info.Find("AltModes")?.Find("AltMode" + mode.ToString(CultureInfo.InvariantCulture));
        string? statusName = mode == 0 ? info.Find("StatusName")?.Value : altMode?.Find("StatusName")?.Value;

        return (statusName, altMode?.Find("ModeName")?.Value, Math.Max(count, 0));
    }

    /// <summary>
    /// `CBaseCombatWeapon::GetWorldModel()` — the script's `szWorldModel`, its `playermodel` key (`weapon_parse.cpp:367`,
    /// `basecombatweapon_shared.cpp:339-342`, B873 review 2).
    /// </summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">Who holds it, for the per-class script names.</param>
    /// <returns>The value, "" when the key is absent (`GetString`'s default); null when no script is found.</returns>
    public string? ScriptWorldModel(string serverClass, int? playerClass) => ScriptString(serverClass, playerClass, "playermodel");

    /// <summary>
    /// `CBaseCombatWeapon::GetViewModel()` — the script's `szViewModel`, its `viewmodel` key (`weapon_parse.cpp:366`, B873
    /// review 3).
    /// </summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">Who holds it, for the per-class script names.</param>
    /// <returns>The value, "" when the key is absent; null when no script is found.</returns>
    public string? ScriptViewModel(string serverClass, int? playerClass) => ScriptString(serverClass, playerClass, "viewmodel");

    /// <summary>`GetTFWpnData().m_iWeaponType`: the script's `WeaponType`, `TF_WPN_TYPE_PRIMARY` (0) by default.</summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">Who holds it, for the per-class script names.</param>
    /// <returns>A `TF_WPN_TYPE_*`, or null when no script is found.</returns>
    public int? WeaponType(string serverClass, int? playerClass) =>
        ScriptString(serverClass, playerClass, "WeaponType") is { } text ? WeaponRoles.ParseWeaponType(text) : null;

    /// <summary>`GetTFWpnData().m_bHasTeamSkins_Viewmodel`: the script's `HasTeamSkins_Viewmodel`, 0 by default (`tf_weapon_parse.cpp:176`).</summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">Who holds it, for the per-class script names.</param>
    /// <returns>Whether its view model has a skin for each team; false when no script is found.</returns>
    public bool HasTeamSkinsViewmodel(string serverClass, int? playerClass) =>
        Int(ScriptString(serverClass, playerClass, "HasTeamSkins_Viewmodel"), 0) != 0;

    /// <summary>`pKeyValuesData->GetString( key )` of the weapon's script: "" when absent, null with no script.</summary>
    private string? ScriptString(string serverClass, int? playerClass, string key)
    {
        ArgumentNullException.ThrowIfNull(serverClass);

        foreach (string candidate in WeaponScriptName.Candidates(serverClass, playerClass))
        {
            if (Script(candidate) is { } data)
            {
                return data.Find(key)?.Value ?? string.Empty;
            }
        }

        return null;
    }

    /// <summary>
    /// `GetObjectInfo( type )`'s models (`tf_shareddefs.cpp:1501-1503`, B873 review 2): `Viewmodel`, `Playermodel` — ""
    /// when absent, `ReadAndAllocStringValue` (`util_shared.cpp:1301-1311`) — and `UseItemInfo`.
    /// </summary>
    /// <param name="objectType">`OBJ_DISPENSER` 0 through `OBJ_ATTACHMENT_SAPPER` 3.</param>
    /// <returns>The models; null for a type the file does not describe, or no file.</returns>
    public (string ViewModel, string PlayerModel, bool UseItemInfo)? ObjectModels(int objectType)
    {
        if (objectType < 0 || objectType >= ObjectNames.Length)
        {
            return null;
        }

        _objects ??= read("scripts/objects.txt") is { } bytes ? KeyValuesTree.Load(bytes, "scripts/objects.txt", _ => null) : null;

        return _objects?.Find(ObjectNames[objectType]) is { } info
            ? (info.Find("Viewmodel")?.Value ?? string.Empty,
                info.Find("Playermodel")?.Value ?? string.Empty,
                Int(info.Find("UseItemInfo")?.Value, 0) > 0)
            : null;
    }

    private readonly Dictionary<(string ServerClass, int PlayerClass), TfWeaponScript?> _infos = [];

    /// <summary>`GetTFWpnData()`: what prediction reads of the weapon's script (B862), parsed once per name.</summary>
    /// <param name="serverClass">The weapon's server class.</param>
    /// <param name="playerClass">Who holds it, for the per-class script names.</param>
    /// <returns>The script's data, or null when no script is found.</returns>
    public TfWeaponScript? WeaponInfo(string serverClass, int? playerClass)
    {
        ArgumentNullException.ThrowIfNull(serverClass);

        (string, int) key = (serverClass, playerClass ?? 0);
        if (_infos.TryGetValue(key, out TfWeaponScript? known))
        {
            return known;
        }

        TfWeaponScript? found = null;
        foreach (string candidate in WeaponScriptName.Candidates(serverClass, playerClass))
        {
            if (Script(candidate) is { } data)
            {
                found = Parse(data);
                break;
            }
        }

        _infos[key] = found;
        return found;
    }

    private static TfWeaponScript Parse(KeyValuesTree data)
    {
        TfWeaponMode primary = new(
            Int(data.Find("Damage")?.Value, 0),
            Int(data.Find("BulletsPerShot")?.Value, 0),
            Float(data, "TimeFireDelay", 0f),
            Float(data, "TimeIdle", 0f),
            Float(data, "TimeIdleEmpy", 0f),
            Float(data, "TimeReloadStart", 0f),
            Float(data, "TimeReload", 0f),
            Int(data.Find("AmmoPerShot")?.Value, 1),
            Int(data.Find("UseRapidFireCrits")?.Value, 0) != 0,
            Projectile(data.Find("ProjectileType")?.Value ?? "projectile_none", ProjectileNone),
            Float(data, "SmackDelay", 0.2f),
            Float(data, "Spread", 0f),
            Float(data, "PunchAngle", 0f));

        // The secondary inherits each primary value but the crits and the smack delay (tf_weapon_parse.cpp).
        TfWeaponMode secondary = new(
            Int(data.Find("Secondary_Damage")?.Value, primary.Damage),
            Int(data.Find("Secondary_BulletsPerShot")?.Value, primary.BulletsPerShot),
            Float(data, "Secondary_TimeFireDelay", primary.TimeFireDelay),
            Float(data, "Secondary_TimeIdle", primary.TimeIdle),
            Float(data, "Secondary_TimeIdleEmpy", primary.TimeIdleEmpty),
            Float(data, "Secondary_TimeReloadStart", primary.TimeReloadStart),
            Float(data, "Secondary_TimeReload", primary.TimeReload),
            Int(data.Find("Secondary_AmmoPerShot")?.Value, primary.AmmoPerShot),
            Int(data.Find("Secondary_UseRapidFireCrits")?.Value, 0) != 0,
            Projectile(data.Find("Secondary_ProjectileType")?.Value ?? "projectile_none", primary.ProjectileType),
            Float(data, "Secondary_SmackDelay", 0.2f),
            Float(data, "Secondary_Spread", primary.Spread),
            Float(data, "Secondary_PunchAngle", primary.PunchAngle));

        return new TfWeaponScript(
            primary,
            secondary,
            Int(data.Find("clip_size")?.Value, -1),
            Int(data.Find("clip2_size")?.Value, -1),
            ItemFlags(data),
            Int(data.Find("MeleeWeapon")?.Value, 0) != 0);
    }

    // `g_ItemFlags` (weapon_parse.cpp:61-71): bit i is named by entry i.
    private static readonly string[] ItemFlagNames =
    [
        "ITEM_FLAG_SELECTONEMPTY", "ITEM_FLAG_NOAUTORELOAD", "ITEM_FLAG_NOAUTOSWITCHEMPTY", "ITEM_FLAG_LIMITINWORLD",
        "ITEM_FLAG_EXHAUSTIBLE", "ITEM_FLAG_DOHITLOCATIONDMG", "ITEM_FLAG_NOAMMOPICKUPS", "ITEM_FLAG_NOITEMPICKUP",
    ];

    /// <summary>`iFlags` (`weapon_parse.cpp:392-405`): `item_flags`, then a named key of 0 clears its bit and 1 sets it.</summary>
    private static int ItemFlags(KeyValuesTree data)
    {
        int flags = Int(data.Find("item_flags")?.Value, 1 << 3);

        for (int bit = 0; bit < ItemFlagNames.Length; bit++)
        {
            int named = Int(data.Find(ItemFlagNames[bit])?.Value, -1);
            flags = named switch
            {
                0 => flags & ~(1 << bit),
                1 => flags | (1 << bit),
                _ => flags,
            };
        }

        return flags;
    }

    /// <summary>`TF_PROJECTILE_NONE`.</summary>
    public const int ProjectileNone = 0;

    // `g_szProjectileNames` (tf_shareddefs.cpp:943-975), by `ProjectileType_t`; the misspelt "projectfile_" are Valve's.
    private static readonly string[] ProjectileNames =
    [
        "", "projectile_bullet", "projectile_rocket", "projectile_pipe", "projectile_pipe_remote", "projectile_syringe",
        "projectile_flare", "projectile_jar", "projectile_arrow", "projectile_flame_rocket", "projectile_jar_milk",
        "projectile_healing_bolt", "projectile_energy_ball", "projectile_energy_ring", "projectile_pipe_remote_practice",
        "projectile_cleaver", "projectile_sticky_ball", "projectile_cannonball", "projectile_building_repair_bolt",
        "projectile_festive_arrow", "projectile_throwable", "projectile_spellfireball", "projectile_festive_urine",
        "projectile_festive_healing_bolt", "projectfile_breadmonster_jarate", "projectfile_breadmonster_madmilk",
        "projectile_grapplinghook", "projectile_sentry_rocket", "projectile_bread_monster", "projectile_jar_gas",
        "tf_projectile_balloffire",
    ];

    /// <summary>
    /// The parser's loop over `g_szProjectileNames` with `FStrEq` (`cdll_util.h:162`, case-insensitive): the first name it
    /// matches, else <paramref name="unmatched"/> — so the default `projectile_none`, which no entry spells, keeps it.
    /// </summary>
    private static int Projectile(string name, int unmatched)
    {
        int index = Array.FindIndex(ProjectileNames, known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : unmatched;
    }

    /// <summary>`KeyValues::GetFloat`: `atof` of the value narrowed to a float, or the default when the key is absent.</summary>
    private static float Float(KeyValuesTree data, string key, float fallback) =>
        data.Find(key)?.Value is { } value ? (float)Core.Primitives.CStdlib.Atof(value) : fallback;

    /// <summary>`KeyValues::GetInt`: the value's leading integer, or the default when the key is absent.</summary>
    private static int Int(string? value, int fallback) => value is null ? fallback : Hud.PanelLayout.Atoi(value);

    /// <summary>`CAmmoDef::Index`: the name's position, or -1.</summary>
    private static int AmmoIndex(string? name) =>
        name is null ? -1 : Array.FindIndex(AmmoNames, 1, AmmoNames.Length - 1, known => string.Equals(known, name, StringComparison.OrdinalIgnoreCase));
}
