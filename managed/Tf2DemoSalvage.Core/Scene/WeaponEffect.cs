using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One particle effect a weapon keeps on `GetAppropriateWorldOrViewModel()` (`tf_weaponbase.cpp:3080-3109`): created at an attachment, and
/// stopped by the weapon (B1023).
/// </summary>
/// <remarks>
/// **Made on both models, and drawn on the one the view shows**: the engine asks whether its watcher is in the holder's eyes as it creates it,
/// and a watcher here can move between the two while it runs. `BurstEffects` draws the view model's in his eyes alone and the world
/// model's from anywhere else (<see cref="SceneEffectDispatch.Bearer"/>).
/// </remarks>
public sealed class WeaponEffect
{
    /// <summary>
    /// Every system the miniguns and flamethrowers name, which a map loads whether or not the demo's table lists it. The items' own flames
    /// (`fire particle red` and its kin, `tf_weapon_flamethrower.cpp:285-318`) are on no item TF2 ships.
    /// </summary>
    public static IReadOnlyList<string> Systems { get; } =
    [
        "muzzle_minigun_constant", "eject_minigunbrass", "pyro_blast", "new_flame", "new_flame_crit_red", "new_flame_crit_blue",
        "flamethrower_underwater", "flamethrower_halloween_new_flame", "flamethrower_halloween_crit_red_new_flame",
        "flamethrower_halloween_crit_blue_new_flame", "drg_phlo_stream_new_flame", "drg_phlo_stream_crit_new_flame",
        "flamethrower_giant_mvm_new_flame", "flamethrower_crit_giant_mvm_new_flame", "flamethrower_rainbow_new_flame",
        "medicgun_invulnstatus_fullcharge_red", "medicgun_invulnstatus_fullcharge_blue",
    ];

    private const int AbsOriginFollow = 1, PointFollow = 4;

    private int? _world, _view;

    /// <summary>Whether one runs.</summary>
    public bool Runs => _world is not null || _view is not null;

    /// <summary>`ParticleProp()->Create( system, PATTACH_POINT_FOLLOW, attachment )`, the one before it stopped.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon.</param>
    /// <param name="system">The system.</param>
    /// <param name="attachment">The attachment, by name; null for `PATTACH_ABSORIGIN_FOLLOW`.</param>
    /// <param name="colours">`CUSTOM_COLOR_CP1` and `CUSTOM_COLOR_CP2`, or null where the code sets neither.</param>
    /// <param name="inHisEyes">The view model's system, where it is another; null for the same.</param>
    /// <param name="reaches">Whether its point 1 is the weapon's <see cref="ClientHeldEffects.BeamEnd"/>.</param>
    internal void Start(
        ClientEntityList list, ClientEntity weapon, string system, string? attachment,
        ((float X, float Y, float Z) One, (float X, float Y, float Z) Two)? colours = null, string? inHisEyes = null, bool reaches = false)
    {
        Stop(list, weapon);

        int attach = attachment is null ? AbsOriginFollow : PointFollow;
        (float, float, float)? moving = reaches ? default((float, float, float)) : null;

        // By name, found as it is placed: the client's own weapon has the view model for its model (`UpdateModelIndex`,
        // `tf_weaponbase.cpp:3462-3484`), where a watcher outside his eyes sees the world's.
        _world = list.Particles.Create(
            weapon.Index, system, attach, -1, list.FrameTick, bearer: weapon.WeaponOwner, colours: colours, named: attachment, laser: moving);

        if (weapon.WeaponOwner is { } owner)
        {
            _view = list.Particles.Create(
                weapon.Index, inHisEyes ?? system, attach, -1, list.FrameTick,
                new ViewModelEffect(owner, weapon.ClassName, weapon.Item?.DefinitionIndex, weapon.Team, attachment),
                colours: colours, laser: moving);
        }
    }

    /// <summary>`StopEmissionAndDestroyImmediately( pEffect )`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon.</param>
    internal void Destroy(ClientEntityList list, ClientEntity weapon)
    {
        if (_world is { } world)
        {
            list.Particles.DestroyCreated(weapon.Index, world, list.FrameTick);
        }

        if (_view is { } view)
        {
            list.Particles.DestroyCreated(weapon.Index, view, list.FrameTick);
        }

        (_world, _view) = (null, null);
    }

    /// <summary>`StopEmission( pEffect )`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon.</param>
    internal void Stop(ClientEntityList list, ClientEntity weapon)
    {
        if (_world is { } world)
        {
            list.Particles.StopCreated(weapon.Index, world, list.FrameTick);
        }

        if (_view is { } view)
        {
            list.Particles.StopCreated(weapon.Index, view, list.FrameTick);
        }

        (_world, _view) = (null, null);
    }
}
