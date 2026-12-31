using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What one weapon's muzzle flash starts — `CTFWeaponBase::CreateMuzzleFlashEffects` (B415).</summary>
/// <param name="Particle">The particle system on its `muzzle` attachment, or null.</param>
/// <param name="Model">The muzzle flash model, or null.</param>
/// <param name="ModelLifetime">How long the model lives, `MuzzleFlashModelDuration`.</param>
/// <param name="Backblast">
/// Whether it also starts `rocketbackblast` on the weapon's own `backblast` attachment — `CTFRocketLauncher`'s override.
/// </param>
/// <param name="Colored">Whether it is given `GetParticleColor( 1 )` and `( 2 )`, its holder's team's.</param>
public readonly record struct WeaponMuzzleFlash(string? Particle, string? Model, float ModelLifetime, bool Backblast = false, bool Colored = false);

/// <summary>Resolves a weapon's muzzle flash from its item and script (B415).</summary>
/// <remarks>
/// <code>
/// // tf_weaponbase.cpp:2816, :2801, :2841
/// particle = item's muzzle_flash( team ) ?? script "MuzzleFlashParticleEffect"          // empty is none
/// model    = script "MuzzleFlashModel";  lifetime = script "MuzzleFlashModelDuration", default 0.2
/// // CreateMuzzleFlashEffects: nothing unless the model has a "muzzle" attachment; then
/// //   DispatchParticleEffect( particle, PATTACH_POINT_FOLLOW, model, "muzzle" )
/// </code>
/// Four classes name theirs in code, whatever their script and item say, and dispatch it with their holder's two colors (B1310):
/// <code>
/// // tf_weapon_raygun.cpp:85, tf_weapon_raygun.h:96, tf_weapon_flaregun.h:142, tf_weapon_particle_cannon.cpp:328
/// "drg_bison_muzzleflash";  "drg_pomson_muzzleflash";  "drg_manmelter_muzzleflash"
/// m_bChargedShot ? "drg_cow_muzzleflash_charged" : "drg_cow_muzzleflash_normal", and "_blue" but for RED
/// </code>
/// The 3rd-person dispatch effect `GetMuzzleFlashEffectName_3rd` names is null for every TF weapon — the base returns
/// null and no TF class overrides it — so there is none. A rocket launcher then adds its backblast:
/// <code>
/// // tf_weapon_rocketlauncher.cpp:378 — not for the local player
/// ParticleProp()->Create( "rocketbackblast", PATTACH_POINT_FOLLOW, "backblast" );
/// </code>
/// </remarks>
/// <param name="readFile">Reads a file from the game's archives.</param>
/// <param name="items">The item schema, or null when it did not load.</param>
public sealed class WeaponMuzzleFlashes(Func<string, byte[]?> readFile, ItemSchema? items)
{
    /// <summary>`m_flMuzzleFlashModelDuration`'s default (`tf_weapon_parse.cpp:187`).</summary>
    public const float DefaultModelLifetime = 0.2f;

    /// <summary>The system `CTFRocketLauncher::CreateMuzzleFlashEffects` adds, and the attachment it follows.</summary>
    public const string BackblastSystem = "rocketbackblast", BackblastAttachment = "backblast";

    /// <summary>
    /// The classes that inherit `CTFRocketLauncher`'s override (`tf_weapon_rocketlauncher.cpp:378`), by the name
    /// `LINK_ENTITY_TO_CLASS` gives them, which is their `item_class` — every subclass but `tf_weapon_particle_cannon`,
    /// whose own override skips "back blast effects".
    /// </summary>
    private static readonly HashSet<string> Backblasting = new(StringComparer.OrdinalIgnoreCase)
    {
        "tf_weapon_rocketlauncher", "tf_weapon_rocketlauncher_directhit", "tf_weapon_rocketlauncher_airstrike",
        "tf_weapon_crossbow", "tf_weapon_grapplinghook", "tf_weapon_raygun", "tf_weapon_drg_pomson",
    };

    private const string Bison = "drg_bison_muzzleflash", Pomson = "drg_pomson_muzzleflash", Manmelter = "drg_manmelter_muzzleflash",
        Cow = "drg_cow_muzzleflash_normal", CowBlue = "drg_cow_muzzleflash_normal_blue",
        CowCharged = "drg_cow_muzzleflash_charged", CowChargedBlue = "drg_cow_muzzleflash_charged_blue";

    /// <summary>The flashes named in code, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Coded { get; } = [Bison, Pomson, Manmelter, Cow, CowBlue, CowCharged, CowChargedBlue];

    private readonly Dictionary<string, WeaponScript?> _scripts = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads every weapon's script before play, as `C_World::Precache` does (B595 part 6).</summary>
    /// <remarks>
    /// `C_World::Precache` (c_world.cpp:161-176) runs `W_Precache` — the manifest, which TF2 ships listing only
    /// `weapon_ifm_steadycam` — and then `CPrecacheRegister::Precache`, which `UTIL_PrecacheOther`s every
    /// `PRECACHE_WEAPON_REGISTER` class (precache_register.h:15, cdll_util.cpp:474-494): each weapon's `Precache` reads its
    /// script (`ReadWeaponDataFromFileForSlot`, basecombatweapon_shared.cpp:258). The registered set is source, not data;
    /// **interpolated**: every `item_class` the schema names stands for it (a weapon's `item_class` is its entity class).
    /// A class neither names is still read on its first flash.
    /// </remarks>
    public void Precache()
    {
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        IEnumerable<string> classes = items is null
            ? []
            : items.DefinitionIndices.Select(items.ItemClass).OfType<string>().Where(name => name.Length > 0);

        foreach (string name in WeaponScript.Manifest(readFile).Concat(classes))
        {
            if (!_scripts.ContainsKey(name))
            {
                _scripts[name] = WeaponScript.Read(readFile, name);
            }
        }

        PrecachedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        PrecacheTicks = PrecachedAt - began;
    }

    /// <summary>How long the last <see cref="Precache"/> took, in Stopwatch ticks, for `--measure`; 0 before one.</summary>
    public long PrecacheTicks { get; private set; }

    /// <summary>The Stopwatch timestamp the last <see cref="Precache"/> ended at, or 0 before one.</summary>
    public long PrecachedAt { get; private set; }

    /// <summary>What a weapon's flash starts.</summary>
    /// <param name="item">The weapon's item definition.</param>
    /// <param name="team">The weapon's team.</param>
    /// <param name="charged"><see cref="Tf2DemoSalvage.Core.Scene.SceneMuzzleFlash.Charged"/>.</param>
    /// <returns>The particle and model, either of which may be absent.</returns>
    public WeaponMuzzleFlash For(int? item, int team, bool charged = false)
    {
        if (item is not { } definition || items?.ItemClass(definition) is not { Length: > 0 } itemClass)
        {
            return new WeaponMuzzleFlash(null, null, DefaultModelLifetime);
        }

        if (!_scripts.TryGetValue(itemClass, out WeaponScript? script))
        {
            script = WeaponScript.Read(readFile, itemClass);
            _scripts[itemClass] = script;
        }

        string? coded = CodedFor(itemClass, team, charged);
        string? particle = coded ?? items.MuzzleFlash(definition, team) ??
                           (script?.Value("MuzzleFlashParticleEffect") is { Length: > 0 } named ? named : null);
        string? model = script?.Value("MuzzleFlashModel") is { Length: > 0 } path ? path : null;
        float lifetime = float.TryParse(
            script?.Value("MuzzleFlashModelDuration"), NumberStyles.Float, CultureInfo.InvariantCulture, out float read)
            ? read
            : DefaultModelLifetime;

        return new WeaponMuzzleFlash(
            particle, model, lifetime, Backblasting.Contains(itemClass), coded is not null || itemClass.Equals(FlareGun, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>`tf_weapon_flaregun`, whose `DispatchMuzzleFlash` the Manmelter inherits and which has its script's flash (`tf_weapon_flaregun.cpp:279-282`).</summary>
    private const string FlareGun = "tf_weapon_flaregun";

    /// <summary>The classes that override `GetMuzzleFlashParticleEffect`: whatever their charge and team but the Cow Mangler's, which is by both.</summary>
    private static readonly Dictionary<string, string?> CodedFlashes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tf_weapon_raygun"] = Bison, ["tf_weapon_drg_pomson"] = Pomson, ["tf_weapon_flaregun_revenge"] = Manmelter, ["tf_weapon_particle_cannon"] = null,
    };

    /// <summary>`GetMuzzleFlashParticleEffect` of the classes that override it, or null.</summary>
    private static string? CodedFor(string itemClass, int team, bool charged)
    {
        if (!CodedFlashes.TryGetValue(itemClass, out string? coded))
        {
            return null;
        }

        return coded ?? (charged, team == SceneTeams.Red) switch
        {
            (false, true) => Cow,
            (false, false) => CowBlue,
            (true, true) => CowCharged,
            _ => CowChargedBlue,
        };
    }
}
