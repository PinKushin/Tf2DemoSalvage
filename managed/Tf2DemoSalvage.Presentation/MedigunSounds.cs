using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// The sounds of the host's medigun acts (<see cref="ClientMedigun"/>, D283) — sound no demo carries (B415): each patch
/// `SoundCreate` makes and `SoundDestroy` ends, and the Vaccinator's toggle.
/// </summary>
/// <remarks>
/// The script is `GetHealSound` / `GetDetachSound` (`tf_weapon_medigun.cpp:1107-1162`): the charge type's loop from
/// `g_pszMedigunHealSounds`, by the item's `set_weapon_mode`, and for the Uber and Kritzkrieg the Healer or Target variant
/// when the local player is the medic or his target. Those two types sound a patch from the local player when he is its
/// target (`:2053-2058`, `:2316-2322`). A stop is its start's sound, the same draw, so it names the wave its start dealt.
/// ponytail: a patch sits where its source stood when it started; follow it when a moving source is carried.
/// </remarks>
public static class MedigunSounds
{
    private const string DetachWorld = "WeaponMedigun.HealingDetachWorld";
    private const string Disrupt = "WeaponMedigun.HealingDisrupt";
    private const string Toggle = "WeaponMedigun_Vaccinator.Toggle";

    /// <summary>`g_pszMedigunHealSounds` (`tf_weapon_medigun.cpp:208`), a charge-type table `GetHealSound` indexes with the weapon mode.</summary>
    private static readonly string[] HealSounds =
    [
        "WeaponMedigun.HealingWorld",
        "WeaponMedigun.HealingWorld",
        "Weapon_Quick_Fix.Healing",
        "WeaponMedigun_Vaccinator.Healing",
        "WeaponMedigun_Vaccinator.Healing",
        "WeaponMedigun_Vaccinator.Healing",
    ];

    /// <summary>
    /// The scripts the patches play that `CWeaponMedigun::Precache` precaches on the server, so their waves arrive in the
    /// sound precache table with the level (`tf_weapon_medigun.cpp:347`, `:368-374`). The Vaccinator's loop and toggle are not
    /// among them, and load when first played, as in TF2.
    /// </summary>
    public static IReadOnlyList<string> Precached { get; } =
    [
        "Weapon_Quick_Fix.Healing",
        "WeaponMedigun.HealingDisrupt",
        "WeaponMedigun.HealingDetachHealer",
        "WeaponMedigun.HealingDetachTarget",
        DetachWorld,
        "WeaponMedigun.HealingHealer",
        "WeaponMedigun.HealingTarget",
        "WeaponMedigun.HealingWorld",
    ];

    /// <summary>The sounds of the acts done by the frames of (<paramref name="after"/>, <paramref name="through"/>].</summary>
    /// <param name="acts">Every act the host's mediguns did, in order (<see cref="MedigunSoundFeed.All"/>).</param>
    /// <param name="after">The last tick already sounded.</param>
    /// <param name="through">The last tick to sound.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="weaponModeOf">An item's `set_weapon_mode`, `GetMedigunType`; null for the stock type.</param>
    /// <returns>One sound per act whose script is declared; an empty span allocates nothing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyList<SceneSound> Between(
        IReadOnlyList<SceneMedigunSound> acts,
        int after,
        int through,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        Func<int, int>? weaponModeOf)
    {
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(scripts);

        // From the end: a played frame's acts are the feed's last.
        int start = acts.Count;
        while (start > 0 && acts[start - 1].Tick > after)
        {
            start--;
        }

        List<SceneSound>? sounds = null;

        for (int index = start; index < acts.Count && acts[index].Tick <= through; index++)
        {
            if (Sound(acts[index], scripts, weaponModeOf) is { } sound)
            {
                (sounds ??= []).Add(sound);
            }
        }

        return sounds ?? (IReadOnlyList<SceneSound>)[];
    }

    /// <summary>
    /// What a landing on <paramref name="through"/> changes in the playing loops (D270: a seek is the playthrough, and a loop
    /// is state): each heal or disrupt loop alive there that started after <paramref name="after"/>, started at the landing,
    /// and a stop for each started by <paramref name="after"/> that ended since.
    /// </summary>
    /// <param name="acts">Every act the landed host's mediguns did, in order.</param>
    /// <param name="after">The last tick heard before the landing; <see cref="int.MinValue"/> after a reload, which stopped everything.</param>
    /// <param name="through">The landing's tick.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="weaponModeOf">An item's `set_weapon_mode`; null for the stock type.</param>
    /// <returns>The starts and stops, each drawn as its start was; empty when nothing changed.</returns>
    /// <remarks>
    /// A detach is a patch too, but one wave that ends by itself, which a landing long after its start would play from the
    /// beginning: it is never restarted. ponytail: a loop restarts at its first sample, not where the playthrough's would be.
    /// </remarks>
    public static IReadOnlyList<SceneSound> Landing(
        IReadOnlyList<SceneMedigunSound> acts,
        int after,
        int through,
        IReadOnlyDictionary<string, SoundScriptEntry> scripts,
        Func<int, int>? weaponModeOf)
    {
        ArgumentNullException.ThrowIfNull(acts);
        ArgumentNullException.ThrowIfNull(scripts);

        // Each medigun's heal and disrupt loop as the landing holds it.
        Dictionary<(int Medigun, bool Disrupt), SceneMedigunSound> alive = [];
        List<SceneSound>? sounds = null;

        for (int index = 0; index < acts.Count && acts[index].Tick <= through; index++)
        {
            SceneMedigunSound act = acts[index];
            switch (act.Act)
            {
                case MedigunSoundAct.HealStart or MedigunSoundAct.DisruptStart:
                    alive[(act.Medigun, act.Act == MedigunSoundAct.DisruptStart)] = act;
                    break;
                case MedigunSoundAct.HealStop or MedigunSoundAct.DisruptStop:
                    alive.Remove((act.Medigun, act.Act == MedigunSoundAct.DisruptStop));

                    // Playing since before the landing's span, and ended in it.
                    if (act.StartTick <= after && act.Tick > after && Sound(act, scripts, weaponModeOf) is { } stop)
                    {
                        (sounds ??= []).Add(stop with { Tick = through });
                    }

                    break;
                default:
                    break;
            }
        }

        foreach (SceneMedigunSound loop in alive.Values.OrderBy(static loop => (loop.StartTick, loop.Medigun, loop.Act)))
        {
            if (loop.StartTick > after && Sound(loop, scripts, weaponModeOf) is { } start)
            {
                (sounds ??= []).Add(start with { Tick = through });
            }
        }

        return sounds ?? (IReadOnlyList<SceneSound>)[];
    }

    /// <summary>One act's sound, or null when no script declares its name.</summary>
    /// <param name="act">The act.</param>
    /// <param name="scripts">The sound scripts.</param>
    /// <param name="weaponModeOf">An item's `set_weapon_mode`; null for the stock type.</param>
    /// <returns>The sound.</returns>
    internal static SceneSound? Sound(SceneMedigunSound act, IReadOnlyDictionary<string, SoundScriptEntry> scripts, Func<int, int>? weaponModeOf)
    {
        if (act.Act == MedigunSoundAct.Toggle)
        {
            // `pLocalPlayer->EmitSound`, a one-shot from the local player.
            return EntitySounds.Emit(act.Tick, act.Local, Toggle, act.LocalAt, scripts, emitted: true, act.Phase);
        }

        int mode = act.Item is { } item && weaponModeOf is not null ? weaponModeOf(item) : 0;
        int type = mode >= 0 && mode < HealSounds.Length ? mode : 0;

        // `MEDIGUN_CHARGE_INVULN` or `MEDIGUN_CHARGE_CRITICALBOOST`.
        bool targeted = type <= 1;
        bool fromLocal = targeted && act.LocalIsTarget;

        string name = act.Act switch
        {
            MedigunSoundAct.HealStart or MedigunSoundAct.HealStop => HealName(act, type, targeted),
            MedigunSoundAct.DetachStart or MedigunSoundAct.DetachStop => DetachName(act, targeted),
            _ => Disrupt,
        };

        // The disrupt is always the medigun's own (`:2216`).
        bool disrupt = act.Act is MedigunSoundAct.DisruptStart or MedigunSoundAct.DisruptStop;
        int entity = fromLocal && !disrupt ? act.Local : act.Medigun;
        (float X, float Y, float Z) at = fromLocal && !disrupt ? act.LocalAt : act.At;

        // `SoundCreate` then `controller.Play( patch, 1.f, 100.f )` (`:2061`, `:2217`, `:2327`), drawn at its start; each
        // patch is ended by a later `SoundDestroy`, so its deal is kept.
        if (EntitySounds.PlayedPatch(EntitySounds.Emit(act.StartTick, entity, name, at, scripts, emitted: false, act.Phase), kept: true) is not { } patch)
        {
            return null;
        }

        bool stop = act.Act is MedigunSoundAct.HealStop or MedigunSoundAct.DetachStop or MedigunSoundAct.DisruptStop;
        return stop ? patch with { Tick = act.Tick, IsStop = true } : patch;
    }

    private static string HealName(SceneMedigunSound act, int type, bool targeted)
    {
        if (targeted && act.LocalIsOwner)
        {
            return "WeaponMedigun.HealingHealer";
        }

        return targeted && act.LocalIsTarget ? "WeaponMedigun.HealingTarget" : HealSounds[type];
    }

    private static string DetachName(SceneMedigunSound act, bool targeted)
    {
        if (targeted && act.LocalIsOwner)
        {
            return "WeaponMedigun.HealingDetachHealer";
        }

        return targeted && act.LocalWasTarget ? "WeaponMedigun.HealingDetachTarget" : DetachWorld;
    }
}
