using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Schema;

/// <summary>A weapon class's baseline, made again where a recording never wrote it (B1320). Above Valve: TF2 ends there, `GetClassBaseline( %d ) failed`.</summary>
/// <remarks>
/// A server takes the first entity it packs of a class for the class's baseline, so that entity is sent as equal to it, with no property at all, and every later one
/// as what differs from it. What it was is therefore not in the recording. **What is made instead**, out of the same recording alone:
/// <list type="bullet">
/// <item>the baseline of the weapon class that shares most of its properties, for what every weapon has;</item>
/// <item>whose it was: the player of the same packet whose `m_hMyWeapons` names it, his team, and whether it was in his hand;</item>
/// <item>the stock item of its class. *A guess*: he may have had another, and then this one and every later one like it are the stock one here;</item>
/// <item>nothing of the sibling's own: its models, clip, attributes, maker and how far it is in its shots. Its clip and ammunition's kind stay unknown until said.</item>
/// </list>
/// </remarks>
internal static class LostBaseline
{
    private const string Owner = "DT_BaseCombatWeapon.m_hOwner", Item = "DT_ScriptCreatedItem.m_iItemDefinitionIndex", State = "DT_BaseCombatWeapon.m_iState";

    /// <summary>`WEAPON_IS_CARRIED_BY_PLAYER` and `WEAPON_IS_ACTIVE` (shareddefs.h:296-298), and `EF_BONEMERGE | EF_BONEMERGE_FASTCULL` with `EF_NODRAW` beside.</summary>
    private const int Carried = 1, InHand = 2, Merged = 129, NotDrawn = 32;

    /// <summary>With `OBJ_ATTACHMENT_SAPPER` (tf_shareddefs.h:1373), which a Spy's builder builds, and `BUILDER_INVALID_OBJECT` (:1561), which another's begins with.</summary>
    private const int EdictBits = 11, Nobody = (1 << 21) - 1, Spy = 8, SpysSapper = 735, Sapper = 3, NothingToBuild = 255;

    /// <summary>The stock item of each weapon class (items_game.txt, `baseitem`), and the one item `CTFShotgun_Revenge` is.</summary>
    private static readonly Dictionary<string, int> Stock = new(StringComparer.Ordinal)
    {
        ["CTFBat"] = 0, ["CTFBottle"] = 1, ["CTFFireAxe"] = 2, ["CTFClub"] = 3, ["CTFKnife"] = 4, ["CTFFists"] = 5, ["CTFShovel"] = 6, ["CTFWrench"] = 7,
        ["CTFBonesaw"] = 8, ["CTFShotgun_Revenge"] = 141, ["CTFShotgun"] = 9, ["CTFShotgun_Soldier"] = 10, ["CTFShotgun_HWG"] = 11, ["CTFShotgun_Pyro"] = 12,
        ["CTFScatterGun"] = 13, ["CTFSniperRifle"] = 14, ["CTFMinigun"] = 15, ["CTFSMG"] = 16, ["CTFSyringeGun"] = 17,
        ["CTFRocketLauncher"] = 18, ["CTFGrenadeLauncher"] = 19, ["CTFPipebombLauncher"] = 20, ["CTFFlameThrower"] = 21, ["CTFPistol"] = 22,
        ["CTFPistol_Scout"] = 23, ["CTFRevolver"] = 24, ["CTFWeaponPDA_Engineer_Build"] = 25, ["CTFWeaponPDA_Engineer_Destroy"] = 26, ["CTFWeaponPDA_Spy"] = 27,
        ["CTFWeaponBuilder"] = 28, ["CWeaponMedigun"] = 29, ["CTFWeaponInvis"] = 30, ["CTFWeaponSapper"] = SpysSapper,
    };

    /// <summary>What of a sibling is its own and no other's.</summary>
    private static readonly HashSet<string> ItsOwn = new(StringComparer.Ordinal)
    {
        "DT_BaseEntity.m_nModelIndex", "DT_BaseCombatWeapon.m_iViewModelIndex", "DT_BaseCombatWeapon.m_iWorldModelIndex",
        "DT_BaseAnimating.m_nSkin", "DT_BaseAnimating.m_nBody", "DT_BaseAnimating.m_nSequence", Item, "DT_ScriptCreatedItem.m_iItemIDHigh",
        "DT_ScriptCreatedItem.m_iItemIDLow", "DT_ScriptCreatedItem.m_iAccountID", "DT_ScriptCreatedItem.m_iEntityQuality", "DT_ScriptCreatedItem.m_iEntityLevel",
    };

    /// <summary>The tables that are its own whole: clips, ammunition, view models, times and shots (basecombatweapon_shared.cpp:2813, :2835; tf_weaponbase.cpp:169, :191).</summary>
    private static readonly HashSet<string> TablesOfItsOwn = new(StringComparer.Ordinal)
    {
        "DT_LocalActiveWeaponData", "DT_LocalWeaponData", "DT_LocalTFWeaponData", "DT_TFWeaponBase", "DT_BuilderLocalData",
    };

    /// <summary>The baseline of an entering weapon's class.</summary>
    /// <param name="decoder">The decoder, for its schema and the baselines it has.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="before">What came before it in the same packet.</param>
    /// <param name="known">The classes with a baseline.</param>
    /// <returns>The properties; null for what is no weapon, and where no weapon has a baseline.</returns>
    internal static IReadOnlyList<DecodedProperty>? Of(
        EntityDecoder decoder, DecodedEntity entity, IReadOnlyList<DecodedEntity> before, IEnumerable<int> known)
    {
        string[] keys = decoder.KeysFor(entity.ClassId);

        if (Array.IndexOf(keys, Owner) < 0 || Sibling(decoder, keys, known) is not { } sibling)
        {
            return null;
        }

        Dictionary<string, PropertyValue> values = [];

        foreach (DecodedProperty property in decoder.Baseline(sibling) ?? [])
        {
            string key = PropertyKeys.Of(property.Definition);

            // An element's is of its attributes or its like, a list each item has of its own.
            if (!property.Definition.ElementScoped && !ItsOwn.Contains(key) && !TablesOfItsOwn.Contains(property.Definition.OwnerTable))
            {
                values[key] = property.Value;
            }
        }

        Describe(values, decoder, entity, before);

        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(entity.ClassId);
        List<DecodedProperty> made = [];

        for (int index = 0; index < keys.Length; index++)
        {
            if (values.TryGetValue(keys[index], out PropertyValue value))
            {
                made.Add(new DecodedProperty(index, flat[index], value));
            }
        }

        return new DecodedProperties(flat, [.. made]);
    }

    /// <summary>The weapon class that has a baseline and most of these properties; the lowest of several.</summary>
    private static int? Sibling(EntityDecoder decoder, string[] keys, IEnumerable<int> known)
    {
        HashSet<string> wanted = new(keys, StringComparer.Ordinal);
        (int? Class, int Shared) best = (null, 0);

        foreach (int candidate in known)
        {
            string[] its = decoder.KeysFor(candidate);

            if (Array.IndexOf(its, Owner) < 0)
            {
                continue;
            }

            int shared = 0;

            foreach (string key in its)
            {
                shared += wanted.Contains(key) ? 1 : 0;
            }

            if (shared > best.Shared)
            {
                best = (candidate, shared);
            }
        }

        return best.Class;
    }

    /// <summary>Whose it is, and which.</summary>
    private static void Describe(Dictionary<string, PropertyValue> values, EntityDecoder decoder, DecodedEntity entity, IReadOnlyList<DecodedEntity> before)
    {
        int self = entity.EntityIndex | (entity.SerialNumber << EdictBits);
        Dictionary<string, PropertyValue>? wearer = null;
        int owner = Nobody;

        foreach (DecodedEntity other in before)
        {
            if (other.UpdateType == EntityUpdateType.Enter && Carries(decoder, other, self) is { } his)
            {
                (wearer, owner) = (his, other.EntityIndex | (other.SerialNumber << EdictBits));
                break;
            }
        }

        // What an entity says of itself differs from the baseline, or it would not say it.
        bool inHand = Whole(entity.Properties, State) is { } said ? said != InHand : Whole(wearer, "DT_BaseCombatCharacter.m_hActiveWeapon") == self;
        string name = decoder.ClassName(entity.ClassId);
        bool sapper = name == "CTFWeaponBuilder" && Whole(wearer, "DT_TFPlayerClassShared.m_iClass") == Spy;

        if (Stock.TryGetValue(name, out int item))
        {
            values[Item] = PropertyValue.FromInt(sapper ? SpysSapper : item);
        }

        // `CTFWeaponInvis` is held in the other hand (tf_weapon_invis.cpp:53).
        values["DT_LocalWeaponData.m_nViewModelIndex"] = PropertyValue.FromInt(name == "CTFWeaponInvis" ? 1 : 0);
        values["DT_BuilderLocalData.m_iObjectType"] = PropertyValue.FromInt(sapper ? Sapper : NothingToBuild);
        values["DT_TFWeaponBase.m_hExtraWearable"] = values["DT_TFWeaponBase.m_hExtraWearableViewModel"] = values["DT_BaseEntity.m_hEffectEntity"] =
            PropertyValue.FromInt(Nobody);
        values[Owner] = values["DT_BaseEntity.m_hOwnerEntity"] = values["DT_BaseEntity.moveparent"] = PropertyValue.FromInt(owner);
        values["DT_AttributeContainer.m_hOuter"] = PropertyValue.FromInt(self);
        values[State] = PropertyValue.FromInt(inHand ? InHand : Carried);
        values["DT_BaseEntity.m_fEffects"] = PropertyValue.FromInt(inHand ? Merged : Merged | NotDrawn);

        if (Whole(wearer, "DT_BaseEntity.m_iTeamNum") is { } team)
        {
            values["DT_BaseEntity.m_iTeamNum"] = values["DT_ScriptCreatedItem.m_iTeamNumber"] = PropertyValue.FromInt(team);
        }
    }

    /// <summary>What an entity is, where its `m_hMyWeapons` names a weapon; else null.</summary>
    private static Dictionary<string, PropertyValue>? Carries(EntityDecoder decoder, DecodedEntity entity, int weapon)
    {
        Dictionary<string, PropertyValue> state = [];
        bool carries = false;

        foreach (DecodedProperty property in decoder.EffectiveProperties(entity))
        {
            state[PropertyKeys.Of(property.Definition)] = property.Value;
            carries |= property.Definition.OwnerTable == "m_hMyWeapons" && property.Value.Kind == PropertyValueKind.Int && property.Value.AsInt == weapon;
        }

        return carries ? state : null;
    }

    private static long? Whole(Dictionary<string, PropertyValue>? state, string key) =>
        state is not null && state.TryGetValue(key, out PropertyValue value) && value.Kind == PropertyValueKind.Int ? value.AsInt : null;

    private static long? Whole(IReadOnlyList<DecodedProperty> stated, string key)
    {
        foreach (DecodedProperty property in stated)
        {
            if (property.Value.Kind == PropertyValueKind.Int && PropertyKeys.Of(property.Definition) == key)
            {
                return property.Value.AsInt;
            }
        }

        return null;
    }
}
