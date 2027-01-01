using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <content>The corpses: what a `CTFRagdoll` says of the player it was.</content>
internal static partial class ClientReads
{
    /// <summary>Everything the player had equipped at death, for the corpse's body (B395).</summary>
    /// <param name="children">The entities hanging off him, described at the build (<see cref="PlayerChild.Describe"/>).</param>
    /// <param name="player">The dead player's entity index.</param>
    /// <param name="disguised">Whether the player is drawn as his disguise.</param>
    /// <param name="activeWeapon">The entity he was holding, or null if it cannot be read.</param>
    /// <returns>Each equipped item with its kind and whether it was deployed, or null.</returns>
    /// <remarks>
    /// **Deliberately NOT the corpse's own worn list.** That
    /// one answers "what hangs off the corpse", which the engine takes from the econ wearable list
    /// (`c_tf_player.cpp:10178`), so it drops weapons. This answers "what was the player's body",
    /// which `RecalculatePlayerBodygroups` builds from weapons AND wearables
    /// (`tf_player_shared.cpp:13693-13709`). Two questions, two sets; filtering one list to serve
    /// both is wrong in one direction or the other.
    ///
    /// **The kind is taken from the class name**, the same distinction `WornAtDeath` draws —
    /// `CEconWearable` against `CTFWeaponBase` — because a weapon's own carry state is per-tick and
    /// the class is not.
    ///
    /// **`activeWeapon` is the entity the player held at the death tick**, which the deployed-only
    /// pass needs. Null when the recorder never saw it; those items then contribute nothing, which
    /// is what the engine does for a weapon that is not the active one.
    /// </remarks>
    internal static List<SceneCarriedItem>? CarriedAtDeath(
        IEnumerable<PlayerChild> children, int? player, bool disguised, int? activeWeapon)
    {
        if (player is not { } owner)
        {
            return null;
        }

        List<SceneCarriedItem>? carried = null;

        foreach (PlayerChild track in children)
        {
            // Stryker disable all : the guard condition spans several lines, so a mutant that
            // empties the guard body leaves 'definition' unassigned at its use below (CS0165), and
            // Safe Mode then drops every mutation in this method — B410.
            if (track.AttachedTo != owner ||
                !track.BoneMerged ||
                track.OfDisguise != disguised ||
                track.ItemDefinitionIndex is not { } definition)
            {
                continue;
            }

            // Stryker restore all

            bool wearable = IsWearable(track);

            carried ??= [];
            carried.Add(new SceneCarriedItem(
                definition,
                Weapon: !wearable,
                Deployed: activeWeapon is { } held && held == track.EntityIndex));
        }

        return carried;
    }

    /// <summary>Whether a child is a `CEconWearable` rather than a `CTFWeaponBase`: the class name, the one distinction on the track.</summary>
    private static bool IsWearable(PlayerChild child) =>
        child.ClassName.Contains("Wearable", StringComparison.Ordinal) ||
        child.ClassName.Contains("PowerupBottle", StringComparison.Ordinal);

    /// <summary>What a player was wearing, for the corpse being made of them.</summary>
    /// <param name="children">Every entity hanging off the player, described at the corpse's build (<see cref="PlayerChild.Describe"/>).</param>
    /// <param name="player">The dying player's entity index, or null when it is unknown.</param>
    /// <param name="wearerTeam">The team his wearables' `GetSkin()` asks with (<see cref="SceneWornItem.WearerTeam"/>).</param>
    /// <param name="disguised">The corpse's <c>m_bWasDisguised</c>.</param>
    /// <param name="entities">The entity table as the client holds it, for each wearable's creation and a parachute.</param>
    /// <param name="gear">What each wearable's last validation saw, by the caller's frames.</param>
    /// <param name="revalidated">Whether the dead player's `UpdateWearables` validated all of them in the corpse's frame.</param>
    /// <returns>The models to hang on the corpse, or null when there are none.</returns>
    /// <remarks>
    /// **`CreateBoneAttachmentsFromWearables` walks the player and skips four kinds** — a viewmodel
    /// wearable, a disguise mismatch, one hidden with `EF_NODRAW`, and one whose drop type makes it
    /// a falling gib instead (`c_tf_player.cpp:10169-10251`). Two of those are applied here:
    /// bone-merged world wearables only, and the disguise pairing.
    ///
    /// **The disguise rule is a pairing, not a filter.** The engine takes disguise wearables when
    /// the corpse's <c>m_bWasDisguised</c> is set and ordinary ones when it is not — a pair of
    /// mirrored `continue`s on `IsDisguiseWearable()`. The caller asks for no gear when the player is
    /// no longer drawn as his disguise (B1005).
    ///
    /// **Not applied, and stated rather than left to be found:** the `EF_NODRAW` skip (a Razorback
    /// that was inactive), the drop-type skip, and the decapitation rule that drops head and misc
    /// slots. Each needs the item schema or per-tick effect flags at a point that has neither.
    /// </remarks>
    private static List<SceneWornItem>? WornAtDeath(
        IEnumerable<PlayerChild> children, int? player, int? wearerTeam, bool disguised, EntityStateTable entities, GearValidation gear, bool revalidated)
    {
        if (player is not { } owner)
        {
            return null;
        }

        List<SceneWornItem>? worn = null;
        IReadOnlyList<EconAttributeValue>? attributes = entities.TryGet(owner, out EntityState? wearer) && wearer.EconAttributes(EconAttributeList.Local) is { Count: > 0 } own
            ? own
            : null;

        foreach (PlayerChild track in children)
        {
            if (track.AttachedTo != owner ||
                !track.BoneMerged ||
                track.OfDisguise != disguised ||
                string.IsNullOrEmpty(track.ModelPath))
            {
                continue;
            }

            // **A WEAPON is not a wearable, and the first version of this put all four of a
            // demoman's on his corpse.** `CreateBoneAttachmentsFromWearables` walks
            // `GetWearable( wbl )` (`c_tf_player.cpp:10178`) — the econ wearable list — and a
            // weapon is a `CTFWeaponBase`, which is not in it. Every bone-merged child of a player
            // is not the same set: it also holds the grenade launcher, the sticky launcher, the
            // bottle, and whatever else is holstered.
            //
            // The class name is the distinction the engine draws — `CEconWearable` against
            // `CTFWeaponBase` — and it is on the track, where a weapon's per-tick carry state is
            // not.
            if (!IsWearable(track))
            {
                continue;
            }

            // **What its last `ValidateModelIndex` saw** (`c_tf_player.cpp:10219`). An update in any packet of the corpse's
            // frame ran `PostDataUpdate` (`c_baseentity.cpp:2609`) before the frame's `OnDataChanged`s built the corpse: with
            // the creating update's choices when it made the wearable (`VisionModels.AtCreation`), and the owner as that
            // packet left him. Otherwise the last validation was the previous frame's draw (`c_baseanimating.cpp:3195`):
            // every choice, and the owner as that frame drew him. A wearable whose frame event is `DATA_UPDATE_CREATED` keeps
            // `m_nWorldModelIndex` 0 until that event runs (`tf_item_wearable.cpp:796-806`), whichever packets updated it.
            // **A spy whose disguise the death ended** had his own `OnDataChanged` run `UpdateWearables` before the corpse's
            // (`c_tf_player.cpp:4591-4597`): every choice, the owner after every packet — unless the wearable was created this
            // frame and its own event had yet to run, when it still validates with the creation's. The flags are the drawn
            // scene's (B873), either list.
            bool updated = entities.TryGet(track.EntityIndex, out EntityState? wearing) && gear.UpdatedThisFrame(wearing);
            bool atCreation = gear.CreatedThisFrame(track.EntityIndex) && (!revalidated || gear.QueuedBefore(owner, track.EntityIndex));
            VisionModels? vision = track.Vision is { } choices && atCreation ? choices.AtCreation() : track.Vision;

            // **The parachute as that validation saw it** (`tf_item_wearable.cpp:476-494`): the death clears every condition
            // in the tick that makes the ragdoll (`CreateRagdollEntity`, then `m_Shared.RemoveAllCond()`,
            // `tf_player.cpp:12759`, `:12764`), so the corpse's packet carries the pack closed, and only a pack it updates
            // validates with that.
            bool parachute = vision is { ParachuteOwner: not null } chosen
                && gear.PackOpen(track.EntityIndex, chosen, updated || revalidated, revalidated, entities);

            worn ??= [];
            worn.Add(new SceneWornItem(
                track.ModelPath,
                track.ItemDefinitionIndex,
                vision,
                parachute,
                wearing is null ? null : ItemFields.ItemOf(track.EntityIndex, wearing, isWeapon: false),
                wearing?.WeaponAssociatedWith() is { } weapon && entities.TryGet(weapon.Entity, out EntityState? held) && held.SerialNumber == weapon.Serial
                    ? ItemFields.ItemOf(weapon.Entity, held, isWeapon: true)
                    : null)
            {
                WearerTeam = wearerTeam,
                OwnTeam = wearing is null ? null : TeamOf(wearing),
                WearerAttributes = attributes,
            });
        }

        return worn;
    }

    /// <summary>
    /// **Two names for the player, and two encodings** (B319). Newer builds send `m_hPlayer`, a packed ehandle that must be
    /// resolved; older ones send `m_iPlayerIndex`, the entity index itself. Measured: the STV demo carries handles in the
    /// hundreds of thousands, `z1800` carries 2, 3, 4. Reading either as the other gives a plausible number and the wrong
    /// player, so each is decoded as what it is.
    /// </summary>
    /// <param name="corpse">The `CTFRagdoll`.</param>
    /// <param name="entities">The entity table.</param>
    /// <returns>The dead player's entity index, or null.</returns>
    internal static int? CorpseOwner(EntityState corpse, EntityStateTable entities) =>
        CorpseOwner(corpse.RagdollPlayerHandle(), corpse.RagdollPlayerIndex(), entities);

    /// <summary><see cref="CorpseOwner(EntityState, EntityStateTable)"/> from the two fields as sent, for a corpse no longer held.</summary>
    /// <param name="handle">`m_hPlayer`, or null.</param>
    /// <param name="index">`m_iPlayerIndex`, or null.</param>
    /// <param name="entities">The entity table.</param>
    /// <returns>The dead player's entity index, or null.</returns>
    internal static int? CorpseOwner(int? handle, int? index, EntityStateTable entities) => entities.Resolve(handle) ?? index;

    /// <summary>A child's place in the body's walk: its `m_hMyWeapons` element, then its `m_hMyWearables` one after every weapon, then last.</summary>
    private static int GearRank(List<int> weapons, List<int> wearables, int entityIndex)
    {
        int weapon = weapons.IndexOf(entityIndex);

        if (weapon >= 0)
        {
            return weapon;
        }

        int wearable = wearables.IndexOf(entityIndex);
        return wearable >= 0 ? weapons.Count + wearable : int.MaxValue;
    }

    /// <summary>
    /// What a corpse is made of, read once, off the ragdoll and the player as the client holds them when its
    /// `OnDataChanged( DATA_UPDATE_CREATED )` builds it (`CreateTFRagdoll`, `c_tf_player.cpp:681-930`; later updates build
    /// nothing, `:1267-1274`): at the frame's data-change events, by <see cref="CorpseFeed"/> (D283
    /// group F round 5). Its last tick is
    /// <see cref="CorpseFeed.Open"/>, the caller's to close.
    /// </summary>
    /// <param name="corpse">The `CTFRagdoll`.</param>
    /// <param name="entities">The entity table as the client holds it.</param>
    /// <param name="tick">The creating packet's tick: the corpse's first.</param>
    /// <param name="recorderSlot">The local player's slot, or null for none.</param>
    /// <param name="lastHeld">Each player's last held weapon while alive.</param>
    /// <param name="children">The entities hanging off the dead player, described at the build (<see cref="PlayerChild.Describe"/>).</param>
    /// <param name="gear">What the dead player's gear was last validated with, by the caller's frames.</param>
    /// <param name="posed">A player as his last frame posed him (<see cref="SceneRagdoll.Died"/>).</param>
    /// <returns>The corpse.</returns>
    internal static SceneRagdoll DescribeCorpse(
        EntityState corpse,
        EntityStateTable entities,
        int tick,
        int? recorderSlot,
        Dictionary<int, int> lastHeld,
        IEnumerable<PlayerChild> children,
        GearValidation gear,
        Func<int, HostPlayerPose?>? posed = null)
    {
        (int? playerClass, int? team, bool gib, bool burning, bool feign, bool disguised) = corpse.Ragdoll();

        (float x, float y, float z) = corpse.RagdollOrigin() ?? (0f, 0f, 0f);

        // **The corpse faces the way the PLAYER faced**, and only the player entity knows —
        // `SetAbsAngles( pPlayer->GetRenderAngles() )` (`c_tf_player.cpp:766`). Resolved rather
        // than masked, because the low 11 bits of an invalid handle name a real slot (B231). A player with no anim state
        // has no render angles but his eyes'.
        // **Only from a player in the PVS** (`if ( pPlayer && !pPlayer->IsDormant() )`, `:748`): otherwise the ragdoll keeps
        // its own angles, which `DT_TFRagdoll` does not send (`NOBASE`), so none.
        float facing = 0f;
        HostPlayerPose? died = null;
        int? deadIndex = CorpseOwner(corpse, entities);

        if (deadIndex is { } player && entities.TryGet(player, out EntityState? dead) && dead.IsVisible)
        {
            died = posed?.Invoke(player);
            facing = died?.Yaw ?? dead.EyeAngles()?.Yaw ?? 0f;
        }

        // **The cosmetics are captured HERE, at the moment of death, because they are gone
        // afterwards** (B320). That is also exactly when the engine takes them:
        // `CreateBoneAttachmentsFromWearables` runs from inside `CreateTFRagdoll` and walks the
        // PLAYER's wearable list. A corpse lasts seconds and its owner respawns wearing the same
        // hats on a new entity, so reading them later finds either nothing or somebody's living
        // gear.
        //
        // Measured on `serveme-627619-stv-2026-08-07`: 150 of 159 corpses have their player's
        // wearables present on the tick they appear, 531 in total. The nine that do not are
        // players the recorder could not see.
        // **The engine's order**: the dead player's own lists.
        // The body's passes walk `GetWeapon( i )` up `m_hMyWeapons` (`tf_weaponbase.cpp:6202`) and `GetWearable( i )` up
        // `m_hMyWearables` (`econ_wearable.cpp:300`), so weapons in the one, then wearables in the other; the attachments walk
        // `m_hMyWearables` DOWN (`c_tf_player.cpp:10176`). A child in neither list is on neither walk, so it is dropped; only a
        // player whose lists were never sent (an era before them, or one out of the table) is walked by entity index.
        EntityState? listing = deadIndex is { } lister && entities.TryGet(lister, out EntityState? lists) ? lists : null;
        List<int> weapons = [.. listing?.MyWeapons() ?? []];
        List<int> wearables = [.. listing?.MyWearables() ?? []];
        // Each kind on its own list's presence: protocols 11 and 14 send `m_hMyWeapons` without `m_hMyWearables`.
        bool weaponsListed = listing?.SendsMyWeapons() ?? false;
        bool wearablesListed = listing?.SendsMyWearables() ?? false;
        List<PlayerChild> walked =
        [
            .. children
                .Where(child => IsWearable(child)
                    ? !wearablesListed || wearables.Contains(child.EntityIndex)
                    : !weaponsListed || weapons.Contains(child.EntityIndex))
                .OrderBy(child => GearRank(weapons, wearables, child.EntityIndex))
                .ThenBy(child => child.EntityIndex),
        ];
        bool revalidated = deadIndex is { } changed && gear.Revalidates(changed, corpse.EntityIndex, entities);

        // **The body's own set, captured at the same moment and for the same reason** (B395).
        // `m_nBody` is `pPlayer->GetBody()` copied whole (`c_tf_player.cpp:790-793`), and the
        // player's body is built from weapons as well as wearables — so this is a wider walk
        // than `worn`, with the held weapon marked for the deployed-only pass.
        //
        // **The tick's own value first, then the last one seen while he was alive.** Measured
        // on `demostf-cp_process_f12-2026-08-07`: the death tick answers for 15 of 204, so
        // without the fallback the deployed-only pass would almost never run.
        int? held = null;

        if (deadIndex is { } holder)
        {
            held = entities.TryGet(holder, out EntityState? carrying)
                ? entities.Resolve(carrying.ActiveWeaponHandle())
                : null;

            if (held is null && lastHeld.TryGetValue(holder, out int seen))
            {
                held = seen;
            }
        }

        // **The player's custom model and his disguise, captured once, at death, with the cosmetics** (B763).
        // `CreateTFRagdoll` asks the player's class for its model name unless `ShouldDrawSpyAsDisguised()`
        // (`c_tf_player.cpp:688-699`), and that name is the custom model when one is set; `CreatePlayerGibs` breaks the
        // custom model whatever the disguise (`:7453-7476`). So the two are kept apart. Read against the local
        // player's own team as it stands now, `GetLocalPlayer()->GetTeamNumber()`.
        string? customModel = null;
        bool drawnAsDisguise = false;
        int? gibDisguiseClass = null;
        bool gibGhost = false;
        bool gibDispenser = false;
        int? wearerTeam = null;
        int playerSkin = 0;
        int? ownersClass = null;
        bool miniBoss = false;

        if (deadIndex is { } modelled && entities.TryGet(modelled, out EntityState? owning))
        {
            // **The teams by the living players' own route** (`LocalTeam`, `PlayerTeam`), so the corpse is judged an
            // enemy exactly when the player was drawn as one.
            EntityState? resource = entities.OfClass(ResourceClass).FirstOrDefault();
            int? localTeam = LocalTeam(entities, resource, recorderSlot);
            int? deadTeam = PlayerTeam(owning, resource);
            customModel = owning.CustomModel();
            ownersClass = owning.PlayerClass();
            playerSkin = owning.Skin() ?? 0;
            miniBoss = owning.Integer("DT_TFPlayer.m_bIsMiniBoss") is > 0;
            drawnAsDisguise = DrawnAsDisguise(owning, localTeam, deadTeam);

            // **What `ValidateModelIndex` drew him as**, which his pieces break from (B766): the dispenser crouched on a
            // held ground entity to an enemy, then the disguise's class to an enemy, then the ghost
            // (`c_tf_player.cpp:8990-9014`). The ground entity is the one the client holds (B768).
            gibDispenser = ScenePlayer.IsDrawnAsDispenser(
                owning.Conditions(),
                IsEnemyTeam(localTeam, deadTeam),
                owning.Flags(),
                entities.Resolve(owning.GroundEntityHandle()));
            bool disguisedToLocal = DisguisedToLocal(owning, localTeam, deadTeam);
            gibDisguiseClass = disguisedToLocal ? owning.DisguiseClass() ?? 0 : null;
            gibGhost = owning.Conditions().Has(PlayerConditions.HalloweenGhostMode);
            wearerTeam = disguisedToLocal ? owning.DisguiseTeam() ?? 0 : deadTeam;
        }

        // The disguise's body only while he is drawn as it (`C_TFPlayer::GetBody`, `c_tf_player.cpp:10681-10692`).
        IReadOnlyList<SceneCarriedItem>? carried = CarriedAtDeath(walked, deadIndex, drawnAsDisguise, held);

        // `if ( bDisguised && !ShouldDrawSpyAsDisguised() ) return;` (`:10171-10175`). Only a feigned death says the corpse was
        // disguised (`tf_player.cpp:15820`), so only one of those leaves the disguise's hats, and to the enemy alone (B1005).
        // What he throws asks only the flag (`CreatePlayerGibs`, `:7528-7532`, B1008).
        IReadOnlyList<SceneWornItem>? paired = WornAtDeath(
            walked.OrderByDescending(child => wearables.IndexOf(child.EntityIndex)), deadIndex, wearerTeam, disguised, entities, gear, revalidated);
        IReadOnlyList<SceneWornItem>? worn = disguised && !drawnAsDisguise ? null : paired;

        return new SceneRagdoll(
            corpse.EntityIndex, corpse.SerialNumber, playerClass, team, x, y, z,
            SceneRagdoll.Gibbed(corpse.DamageCustom(), gib), burning, feign, disguised, tick, CorpseFeed.Open, facing, corpse.DamageCustom(),
            deadIndex, worn, corpse.RagdollOnGround(),
            corpse.RagdollGold(), corpse.RagdollIce(),

            // **The three initial conditions the simulation needs**, carried as they arrived
            // rather than combined here: the kill's impulse, the player's own motion, and which
            // body took the hit. `CreateTFRagdoll` keeps them apart too — the force goes to
            // `RagdollCreate` and the velocity to `SetAbsVelocity` — and folding them together
            // would lose the one that scales by mass.
            corpse.RagdollForce(), corpse.RagdollVelocity(), corpse.RagdollForceBone(),
            carried, corpse.RagdollCloaked(), customModel, drawnAsDisguise, gibDisguiseClass, gibGhost, gibDispenser, revalidated, Died: died)
        {
            Gear = paired,
            PlayerSkin = playerSkin,
            OwnersClass = ownersClass,
            Electrocuted = corpse.RagdollElectrocuted(),
            Ash = corpse.RagdollAsh(),
            MiniBoss = miniBoss,
        };
    }

    /// <summary>
    /// `C_TFPlayer::ShouldDrawSpyAsDisguised` (`c_tf_player.cpp:10656-10675`): disguised, on the local player's enemy team
    /// (`GetEnemyTeam`, `tf_shareddefs.h:90`), and not disguised as a spy of the local player's own team. A SourceTV
    /// recorder is on the spectator team, which is no one's enemy, so it is false there.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="recorderTeam">The local player's team, or null with none.</param>
    /// <param name="playerTeam">His team (<see cref="PlayerTeam"/>); null reads his own entity's.</param>
    /// <returns>Whether the player is drawn as his disguise.</returns>
    internal static bool DrawnAsDisguise(EntityState player, int? recorderTeam, int? playerTeam = null) =>
        DisguisedToLocal(player, recorderTeam, playerTeam) &&
        !(player.DisguiseClass() == LoserState.Spy && player.DisguiseTeam() == recorderTeam);

    /// <summary>
    /// `InCond( TF_COND_DISGUISED ) &amp;&amp; IsEnemyPlayer()`, the pair `ValidateModelIndex` and `ShouldDrawSpyAsDisguised`
    /// both open with (`c_tf_player.cpp:8999`, `:10656-10675`), against the local player's team (<see cref="LocalTeam(EntityStateTable, EntityState?, int?)"/>,
    /// which takes a coach's student's).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="recorderTeam">The local player's team; null for none.</param>
    /// <param name="playerTeam">His team (<see cref="PlayerTeam"/>); null reads his own entity's.</param>
    /// <returns>Whether he is drawn as his disguise to the local player, before either function's own exceptions.</returns>
    internal static bool DisguisedToLocal(EntityState player, int? recorderTeam, int? playerTeam = null) =>
        recorderTeam is { } local &&
        player.Conditions().Has(PlayerConditions.Disguised) &&
        IsEnemyTeam(local, playerTeam ?? First(player, TeamProperties));
}
