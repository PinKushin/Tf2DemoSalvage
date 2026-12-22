using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The shared animation events: `Animevent` (`shared/eventlist.h:26-104`), whose order is each one's id, with the type
/// `EventList_RegisterSharedEvents` gives it (`shared/eventlist.cpp:188-261`).
/// </summary>
/// <remarks>
/// A model names a new-system event, and the game resolves the name as the model loads (`SetEventIndexForSequence`,
/// `shared/animation.cpp:60-100`). TF2's models name hundreds that way, most of them taunt and weapon sounds.
/// </remarks>
public static class AnimationEventList
{
    /// <summary>`AE_INVALID`: what no shared event has.</summary>
    public const int Invalid = -1;

    /// <summary>`AE_CL_PLAYSOUND`.</summary>
    public const int PlaySound = 15;

    /// <summary>`AE_CL_CREATE_PARTICLE_EFFECT`: "effect attachtype [attachment]".</summary>
    public const int CreateParticleEffect = 32;

    /// <summary>`AE_CL_REMOVE_PARTICLE_EFFECT`: "effect [attachment]".</summary>
    public const int RemoveParticleEffect = 46;

    /// <summary>`AE_CL_ENABLE_BODYGROUP`: the group its options name, to 1.</summary>
    public const int EnableBodygroup = 34;

    /// <summary>`AE_CL_DISABLE_BODYGROUP`: to 0.</summary>
    public const int DisableBodygroup = 35;

    /// <summary>`AE_CL_BODYGROUP_SET_VALUE`: a group and its value, as a soldier's reload puts a rocket in his hand.</summary>
    public const int BodygroupSetValue = 36;

    /// <summary>`AE_CL_BODYGROUP_SET_VALUE_CMODEL_WPN`: the same on the held weapon's model, as a grenade launcher's reload shows its shell.</summary>
    public const int WeaponBodygroupSetValue = 37;

    /// <summary>`AE_WPN_HIDE`: the player's weapon out of sight, as a taunt puts a prop in his hands.</summary>
    public const int HideWeapon = 40;

    /// <summary>`AE_WPN_UNHIDE`.</summary>
    public const int UnhideWeapon = 41;

    /// <summary>`AE_TAUNT_ENABLE_MOVE`.</summary>
    public const int TauntEnableMove = 44;

    /// <summary>`AE_TAUNT_DISABLE_MOVE`.</summary>
    public const int TauntDisableMove = 45;

    /// <summary>`AE_CL_EXCLUDE_PLAYER_SOUND`: a sound for everyone but the player making the animation.</summary>
    public const int ExcludePlayerSound = 49;

    /// <summary>`AE_WPN_PLAYWPNSOUND`: a sound of the weapon he holds, by its slot's name.</summary>
    public const int PlayWeaponSound = 42;

    /// <summary>`AE_RD_ROBOT_POP_PANELS_OFF`: a Robot Destruction robot's `spawn` pieces whose model's name holds the option.</summary>
    public const int PopPanelsOff = 43;

    /// <summary>`TF_AE_CIGARETTE_THROW` (`tf_shareddefs.h:1604`), by number: the attachment it leaves from.</summary>
    public const int ThrowCigarette = 7000;

    /// <summary>`TF_AE_HEAD_THROW` (`tf_shareddefs.h:1607`), by number: the attachment it leaves from.</summary>
    public const int ThrowHead = 7003;

    private const int Server = 1 << 0;
    private const int Weapon = 1 << 3;
    private const int Client = StudioEvent.ClientType;

    /// <summary>Every shared event in enum order, so its place is its id.</summary>
    private static readonly (string Name, int Type)[] Shared =
    [
        ("AE_EMPTY", Server),
        ("AE_NPC_LEFTFOOT", Server),
        ("AE_NPC_RIGHTFOOT", Server),
        ("AE_NPC_BODYDROP_LIGHT", Server),
        ("AE_NPC_BODYDROP_HEAVY", Server),
        ("AE_NPC_SWISHSOUND", Server),
        ("AE_NPC_180TURN", Server),
        ("AE_NPC_ITEM_PICKUP", Server),
        ("AE_NPC_WEAPON_DROP", Server),
        ("AE_NPC_WEAPON_SET_SEQUENCE_NAME", Server),
        ("AE_NPC_WEAPON_SET_SEQUENCE_NUMBER", Server),
        ("AE_NPC_WEAPON_SET_ACTIVITY", Server),
        ("AE_NPC_HOLSTER", Server),
        ("AE_NPC_DRAW", Server),
        ("AE_NPC_WEAPON_FIRE", Server | Weapon),
        ("AE_CL_PLAYSOUND", Client),
        ("AE_SV_PLAYSOUND", Server),
        ("AE_CL_STOPSOUND", Client),
        ("AE_START_SCRIPTED_EFFECT", Server),
        ("AE_STOP_SCRIPTED_EFFECT", Server),
        ("AE_CLIENT_EFFECT_ATTACH", Client),
        ("AE_MUZZLEFLASH", Client),
        ("AE_NPC_MUZZLEFLASH", Client),
        ("AE_THUMPER_THUMP", Server),
        ("AE_AMMOCRATE_PICKUP_AMMO", Server),
        ("AE_NPC_RAGDOLL", Server),
        ("AE_NPC_ADDGESTURE", Server),
        ("AE_NPC_RESTARTGESTURE", Server),
        ("AE_NPC_ATTACK_BROADCAST", Server),
        ("AE_NPC_HURT_INTERACTION_PARTNER", Server),
        ("AE_NPC_SET_INTERACTION_CANTDIE", Server),
        ("AE_SV_DUSTTRAIL", Server),
        ("AE_CL_CREATE_PARTICLE_EFFECT", Client),
        ("AE_RAGDOLL", Server),
        ("AE_CL_ENABLE_BODYGROUP", Client),
        ("AE_CL_DISABLE_BODYGROUP", Client),
        ("AE_CL_BODYGROUP_SET_VALUE", Client),
        ("AE_CL_BODYGROUP_SET_VALUE_CMODEL_WPN", Client),
        ("AE_WPN_PRIMARYATTACK", Client | Server),
        ("AE_WPN_INCREMENTAMMO", Client | Server),
        ("AE_WPN_HIDE", Client | Server),
        ("AE_WPN_UNHIDE", Client | Server),
        ("AE_WPN_PLAYWPNSOUND", Client | Server),
        ("AE_RD_ROBOT_POP_PANELS_OFF", Client | Server),
        ("AE_TAUNT_ENABLE_MOVE", Client | Server),
        ("AE_TAUNT_DISABLE_MOVE", Client | Server),
        ("AE_CL_REMOVE_PARTICLE_EFFECT", Client),
        ("AE_TAUNT_ADD_ATTRIBUTE", Server),
        ("AE_SV_EXCLUDE_PLAYER_SOUND", Server),
        ("AE_CL_EXCLUDE_PLAYER_SOUND", Client),
    ];

    /// <summary>`g_EventStrings`: a `CUtlDict`, whose default compare ignores case (`utldict.h:51`, `stringregistry.cpp:33`).</summary>
    private static readonly Dictionary<string, int> Ids = IdsByName();

    /// <summary>
    /// A new-system event's id and type as `SetEventIndexForSequence` leaves them: the shared event's index, its type added to
    /// the file's. A name nobody shares is registered as a private event of the server's, so it is never the client's.
    /// </summary>
    /// <param name="name">`pszEventName()`.</param>
    /// <param name="type">The file's type.</param>
    /// <returns>The id, <see cref="Invalid"/> for a private event, and the type.</returns>
    public static (int Id, int Type) Resolve(string name, int type)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Ids.TryGetValue(name, out int id) ? (id, type | Shared[id].Type) : (Invalid, type);
    }

    private static Dictionary<string, int> IdsByName()
    {
        Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase);
        for (int id = 0; id < Shared.Length; id++)
        {
            ids.Add(Shared[id].Name, id);
        }

        return ids;
    }
}
