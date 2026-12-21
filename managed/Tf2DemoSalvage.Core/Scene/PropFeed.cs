using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The TF weapons' client state, the frame's queued `OnDataChanged`s, and the per-class facts the schema decides (D283
/// group G, step 2b).
/// </summary>
internal sealed class PropFeed
{
    /// <summary>A feed for a schema's classes.</summary>
    /// <param name="schema">The recording's send tables.</param>
    public PropFeed(DemoSchema schema)
    {
        // Per class, because the answer cannot vary between two instances of one class and the walk is over send tables
        // rather than over anything cheap (B231, B245, B739, B860, B873 review 6 item 4).
        foreach (ServerClass serverClass in schema.ServerClasses)
        {
            // `CEconWearable::Spawn` calls `AddEffects( EF_BONEMERGE )` outside its server-only guard
            // (`econ_wearable.cpp:112`), so every client sets it for every wearable it creates and the flag never travels —
            // measured, 26 of 26 `CTFWearable` entities send no `m_fEffects` at all. This viewer never runs `Spawn`, so it
            // derives the same answer from the class, which `dem_datatables` does carry.
            if (SchemaClasses.BoneMergesItself(schema, serverClass.TableName))
            {
                MergesItself.Add(serverClass.Id);
            }

            // **Which classes ARE combat weapons, so an absent `m_iState` can mean its default rather than "not a weapon"**
            // (B245). A `CTFWearable` never sends the property and must always draw, while a weapon that has not restated
            // it since re-entering the visible set is at `WEAPON_NOT_CARRIED` and must not. `m_iState` is declared by
            // `DT_BaseCombatWeapon` (`basecombatweapon_shared.cpp:2871`), so a class whose table chain reaches that table
            // has the field and a class that does not never had it.
            if (SchemaClasses.Inherits(schema, serverClass.TableName, ClientReads.CombatWeaponTable))
            {
                CombatWeapons.Add(serverClass.Id);
            }

            // A NextBot class sets `ENTCLIENTFLAG_DONTUSEIK`, which never travels.
            if (SchemaClasses.UsesNoIk(schema, serverClass.TableName))
            {
                NoIk.Add(serverClass.Id);
            }

            // `CTFWeaponBase::ShouldPredict`: predicted while its owner is the local player (`tf_weaponbase.cpp:3433-3441`).
            if (SchemaClasses.Inherits(schema, serverClass.TableName, EntityState.TfWeaponTable))
            {
                PredictsForOwner.Add(serverClass.Id);
            }

            // `CTFWearable` and `C_TFAmmoPack` set `m_nModelIndex = GetWorldModelIndex()` before the base's
            // `ValidateModelIndex` (`tf_item_wearable.cpp:510-516`, `c_tf_ammo_pack.cpp:112-118`). Only a wearable has the
            // parachute branch (`tf_item_wearable.cpp:478-495`; `c_tf_ammo_pack.cpp:94-111` has none).
            bool wearable = SchemaClasses.Inherits(schema, serverClass.TableName, "DT_TFWearable");

            if (wearable || string.Equals(serverClass.TableName, "DT_AmmoPack", StringComparison.Ordinal))
            {
                Weapons.TranslatesEachDraw.Add(serverClass.Id);
            }

            if (wearable)
            {
                Weapons.Wearables.Add(serverClass.Id);
            }
        }
    }

    /// <summary>What a TF weapon's client reads beside its own update (B873 review 3).</summary>
    public TfWeaponModels Weapons { get; } = new();

    /// <summary>This packet's TF weapon updates awaiting their `OnDataChanged`, by entity index (B873 reviews 4-5).</summary>
    public Dictionary<int, WeaponCall> WeaponCalls { get; } = [];

    /// <summary>The classes that bone-merge themselves on the client.</summary>
    public HashSet<int> MergesItself { get; } = [];

    /// <summary>The classes that declare `m_iState`.</summary>
    public HashSet<int> CombatWeapons { get; } = [];

    /// <summary>The classes the client gives no IK.</summary>
    public HashSet<int> NoIk { get; } = [];

    /// <summary>The TF weapon classes, predicted while their owner is the local player.</summary>
    public HashSet<int> PredictsForOwner { get; } = [];
}

