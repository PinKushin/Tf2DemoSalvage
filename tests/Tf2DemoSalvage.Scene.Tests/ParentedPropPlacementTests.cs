using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Every prop that hangs off another says WHICH WAY it hangs.
/// </summary>
/// <remarks>
/// **This exists because a defaulted field silently claimed the opposite of the truth** (B231).
/// `SceneProp.BoneMerged` was added so a prop parented to brushwork could take
/// <c>CalcAbsolutePosition</c>'s transform branch instead of looking for a skeleton. `DemoHost`
/// was taught to set it. `ViewmodelScene` was not — and it builds the held weapon with
/// <c>AttachedTo: ArmsEntityIndex</c>, so the weapon defaulted to "not merged", fell into the
/// transform branch, and the first-person weapon vanished.
///
/// **The default is also a legitimate value**, which is what makes it silent: `false` is correct
/// for the gate props and wrong for everything worn or held, and nothing about a missing argument
/// says which was meant. `docs/memory/output-level-assertion-or-it-is-not-done.md#a-moves-regressions-are-wiring` is the same shape — the
/// field arrives, one caller sets it, and the others take a default nobody chose.
///
/// **It cost three rebuilds and an evening**, because the measurement used to check the change
/// walked `DemoHost.PropsAt` and the viewmodel is not in it. A test that discovers the
/// construction sites cannot have that blind spot.
/// </remarks>
public sealed class ParentedPropPlacementTests
{
    [Test]
    public void BoneMerged_ForAViewmodelsHeldWeapon_IsTrue()
    {
        // **The specific regression, pinned.** The held weapon is merged onto the arms' skeleton —
        // `ViewmodelScene`'s own comment says *"the attachment keeps its own sequence and the merge
        // places it"* — so a prop that names the arms as its parent and claims not to be merged is
        // asking to be placed by a transform the arms do not provide.
        SceneProp held = new(
            EntityIndex: 1,
            ModelPath: "models/weapons/c_models/c_rocketlauncher.mdl",
            Kind: SceneModelKind.Studio,
            Pose: default,
            AttachedTo: 0,
            BoneMerged: true);

        held.BoneMerged.ShouldBeTrue();
        held.AttachedTo.ShouldBe(0);
    }

    [Test]
    public void BoneMerged_LeftUnsaid_IsFalseAndThatIsTheTrap()
    {
        // **The control, and it documents the hazard rather than approving of it.** Omitting the
        // argument yields `false`, which is a real and correct value for a gate prop and a wrong
        // one for anything worn or held. This asserts the language's behaviour so the next reader
        // knows the default is not "unknown" — it is a claim.
        SceneProp silent = new(
            EntityIndex: 1,
            ModelPath: "models/props_gameplay/door_grate003_top.mdl",
            Kind: SceneModelKind.Studio,
            Pose: default,
            AttachedTo: 0);

        silent.BoneMerged.ShouldBeFalse(
            "the default is a CLAIM, not an absence — every parented construction site must choose");
    }

    [Test]
    public void SceneProp_EveryFieldThatDefaultsToALegitimateValue_IsNamedHere()
    {
        // **A tripwire for the NEXT field, not a test of this one.** `BoneMerged` broke the viewer
        // because it was added with a default that is also a legitimate value, so the sites that
        // did not set it were indistinguishable from sites that meant it. Any future field of the
        // same shape will do the same thing.
        //
        // This lists them, so adding one fails here and the author has to decide — set it
        // everywhere, or add it to the list with a reason. It cannot catch a wrong VALUE at a call
        // site; it can only make sure nobody adds another silent one without noticing.
        List<string> optional =
        [
            .. typeof(SceneProp)
                .GetConstructors()
                .OrderByDescending(constructor => constructor.GetParameters().Length)
                .First()
                .GetParameters()
                .Where(parameter => parameter.HasDefaultValue)
                .Select(parameter => parameter.Name ?? "?"),
        ];

        optional.ShouldBe(
            [
                nameof(SceneProp.AttachedTo),
                nameof(SceneProp.AttachmentPoint),
                nameof(SceneProp.OwnedBy),
                nameof(SceneProp.WeaponState),

                // **`ItemDefinitionIndex` and `ClassName`, added for the weapon whose model the
                // wire never carried** — `CEconEntity::SetModel` resolves
                // `pItem->GetPlayerDisplayModel( iClass, team )` and every `CWeaponMedigun`
                // networks no model index at all. Every other construction site was visited and
                // keeps the default deliberately:
                //
                // - `PlayerProps` — a player is not an econ item. Their cosmetics are, and those
                //   are separate entities with their own tracks.
                // - `ViewmodelScene`'s three — the viewmodel and its weapon already resolve their
                //   model through `WeaponModels.For` at `ViewmodelScene.cs:184`, from the
                //   viewmodel's own `m_hWeapon`. Setting these would give the same answer by a
                //   second route, which is the duplication that lets two paths disagree.
                // - `EntityModels`' synthetic prop — a path with no entity behind it, built to
                //   load a model rather than to draw one.
                //
                // Only `DemoHost` sets them, because only it has the entity.
                nameof(SceneProp.BoneMerged),
                nameof(SceneProp.ItemDefinitionIndex),
                nameof(SceneProp.ClassName),

                // **`OfDisguise`, added for the spy's borrowed cosmetics and weapon.** Every other
                // construction site was visited and keeps the default deliberately, for the same
                // reason as the two above: only `DemoHost` has the entity, and only an entity
                // can say `m_bDisguiseWearable` or `m_bDisguiseWeapon`. A player's own prop, the
                // viewmodel's three, and the synthetic load-set prop are none of them a disguise's
                // gear, and false is the true answer for all four rather than an absent one.
                nameof(SceneProp.OfDisguise),

                // **`OfRecordersTeam`, added for the spawn walls a team does not see through its
                // own doorway.** Same answer as the three above, and for a sharper reason: the
                // comparison is against the LOCAL player, which only `DemoHost` knows —
                // `PropsAt` reads the recorder's team off the frame at that tick. A viewmodel, a
                // player's own prop and the synthetic load-set prop have no team relation to
                // report, and false is the value that DRAWS, which is what the engine does for
                // every entity this rule does not name.
                nameof(SceneProp.OfRecordersTeam),

                // **`Econ`, the wire's half of `IterateAttributes`** (B234). Every other
                // construction site keeps the default deliberately, and null is the TRUE answer at
                // each: a player's body prop, the viewmodel's three and the synthetic load-set prop
                // are not econ entities, and a brush hung on a door has no attribute lists rather
                // than empty ones. Only `DemoHost` has the accumulated state the two lists and
                // the item id live in.
                nameof(SceneProp.Econ),

                // **`FirstPerson`, the display-flag mask selector** (B252). False is true
                // everywhere but `ViewmodelScene`'s three sites, which set it — the demo, the
                // players and the synthetic load-set prop are all world-view by construction.
                nameof(SceneProp.FirstPerson),

                // **`DeathSequence`, the corpse's death animation by label** (B323). Null is the
                // true answer at every site but `RagdollProps`, and for a stronger reason than the
                // fields above: only a CORPSE has one at all. `GetSequenceForDeath` is a switch on
                // `m_iDamageCustom`, which lives on `DT_TFRagdoll` and nowhere else — a player's
                // prop, a viewmodel and the synthetic load-set prop have no damage type to switch
                // on, so null is not a default they decline to fill in, it is the only value the
                // question has for them.
                //
                // This tripwire caught the field being added, which is what it is for.
                nameof(SceneProp.DeathSequence),

                // **`MaterialOverride`, the engine's `ForcedMaterialOverride`** (B325). Null is the
                // true answer everywhere but a gold or iced corpse and the items it wears, and the
                // reason is the same shape as `DeathSequence`'s: the flags that set it,
                // `m_bGoldRagdoll` and `m_bIceRagdoll`, are on `DT_TFRagdoll` and nowhere else, so
                // no other construction site has a question to answer. A player's prop, a viewmodel
                // and the synthetic load-set prop all draw with the model's own materials, which is
                // what null means.
                nameof(SceneProp.MaterialOverride),

                // **`FirstTick`, when a corpse died** (B58). Null everywhere but `RagdollProps`,
                // and the null is what every other site should say: a prop that is not simulated
                // has no past its pose depends on, so there is no tick to seed anything from.
                // **The only field here whose default is decided by this project rather than by
                // the engine** — Valve creates a ragdoll at death and never seeks back to before
                // it, so the question does not arise there.
                nameof(SceneProp.FirstTick),

                // **The killing blow — `m_vecForce`, `m_nForceBone` and `m_vecRagdollVelocity`**
                // (B58). Null on everything but a corpse, and null on a corpse whose killer sent
                // none, which the engine does deliberately for a death animation. Every other
                // construction site is answering "this thing was not killed", which is the right
                // answer for a health pack and a viewmodel alike.
                nameof(SceneProp.Force),
                nameof(SceneProp.ForceBone),
                nameof(SceneProp.RagdollVelocity),

                // **`LightingOrigin` (B427)**: only a static prop flagged
                // STATIC_PROP_USE_LIGHTING_ORIGIN has one, set in `PropModels.StaticModel`, and an entity
                // with an `m_hLightingOrigin`, set by `DemoHost` (B272); null is
                // "light at the illumination point", the true answer for every other site.
                nameof(SceneProp.LightingOrigin),

                // **`StaticFade` (B430)**: only a static prop flagged STATIC_PROP_FLAG_FADES has an
                // entry, built in `PropModels.StaticModel`; an entity fades by its own
                // `m_fadeMinDist`/`m_fadeMaxDist`, so null is its true answer.
                nameof(SceneProp.StaticFade),

                // **`StaticScreen` (B432)**: set on every static prop by `PropModels.StaticModel`; an
                // entity takes no static-prop screen fade, so null is its true answer.
                nameof(SceneProp.StaticScreen),

                // **`CorpseInvisibility` (B508)**: `m_bCloaked` is on `DT_TFRagdoll` and nowhere else, so only
                // `RagdollProps` has a corpse to fade; 0 is "not a cloaked corpse", the true answer everywhere else.
                nameof(SceneProp.CorpseInvisibility),

                // **`CorpseBurningFor` (B1092)**: `m_bBurning` is `DT_TFRagdoll`'s too; null is "no corpse alight".
                nameof(SceneProp.CorpseBurningFor),

                // **`FaceOf` (B513)**: only a corpse draws another entity's face; null is "its own", true elsewhere.
                nameof(SceneProp.FaceOf),

                // **`FlipViewModel`** (B515): `ViewmodelScene`'s three set it; every other site is not a
                // viewmodel, and `ShouldFlipViewModel` is false for anything that is not (`c_baseanimating.cpp:2097`).
                nameof(SceneProp.FlipViewModel),

                // **`SerialNumber`** (B727): which occupant of the slot. `DemoHost` sets the serial,
                // `PlayerProps` the player entity's, `RagdollProps` the corpse's on its gibs, and `BoltImpacts` each lap of its
                // slots. Zero is true for the rest: a viewmodel's three and the synthetic load-set prop are one object each,
                // and a corpse body and its worn items already have an index of their own (B318).
                nameof(SceneProp.SerialNumber),

                // **`NoIk`, a NextBot's `ENTCLIENTFLAG_DONTUSEIK`** (B739). Only `DemoHost` has the entity's class;
                // false is the true answer at every other site — a player, a viewmodel, a corpse and the synthetic
                // load-set prop are none of them a NextBot.
                nameof(SceneProp.NoIk),

                // **`TfWearable`, a `CTFWearable` class that draws its networked model** (D283 group D,
                // `tf_item_wearable.cpp:453-509`). Only `DemoHost` has the entity's class; false is the true answer for
                // a player, a viewmodel, a corpse and the synthetic load-set prop, none of them a wearable.
                nameof(SceneProp.TfWearable),

                // **`ItemTeam`, the item view's `m_iTeamNumber`** (B754). `DemoHost` sets it from the entity and
                // `ViewmodelScene`'s weapon props from the viewmodel's weapon; null is the true answer for a player, a
                // corpse and the synthetic load-set prop, which are not econ items.
                nameof(SceneProp.ItemTeam),

                // **`WeaponAssociatedWith` and `RepurposedForTaunt`** (B770): `m_hWeaponAssociatedWith` is on `DT_TFWearable`
                // and `m_bBeingRepurposedForTaunt` on `DT_TFWeaponBase`, so only `DemoHost` has the entity to read them
                // from. A player, a viewmodel, a corpse and its gibs are neither a tied wearable nor a taunting weapon.
                nameof(SceneProp.WeaponAssociatedWith),
                nameof(SceneProp.AssociatedItem),
                nameof(SceneProp.RepurposedForTaunt),

                // **`BoneMergeFastCull` and `Collision`** (B69): `GetAimEntOrigin` centres a fast-cull merge on its parent's
                // `WorldSpaceCenter`. `DemoHost` sets the flag (wire or class), `PlayerProps` the hull, `ViewmodelScene`
                // the attachment's flag and the arms' box. False at `RagdollProps`' worn items deliberately: a
                // `C_EconWearableGib` is attached by `FollowEntity` alone, which adds no fast-cull.
                nameof(SceneProp.BoneMergeFastCull),
                nameof(SceneProp.Collision),

                // **`Received`, `EffectsReceived` and `TeamNumber`, for an econ item's particle systems** (B69): its update
                // ticks and its own team. Visited: only `DemoHost` has the entity's updates; `PlayerProps`' player and
                // `ViewmodelScene`'s three are not the items `EconParticleItems` reads (it walks the demo's props),
                // and null is "never received", which nothing reads for them.
                nameof(SceneProp.Received),
                nameof(SceneProp.EffectsReceived),
                nameof(SceneProp.TeamNumber),

                // **`GibItem`, the item a corpse's copy of a hat was given** (B1004), and that copy's `TeamNumber`:
                // `RagdollProps`' worn items alone. Every other prop with an item carries it as `ItemDefinitionIndex` and `Econ`.
                nameof(SceneProp.GibItem),

                // **`WearerClass`, whose of an item's models that copy draws** (B1041): `RagdollProps`' worn items alone, since a corpse is
                // on no list of players. Null everywhere else is "ask the player it is attached to", which `WornItemFiles` does; a player,
                // a viewmodel's three, a shell, a bolt, a shield and the load-set prop are no worn item and are never asked.
                nameof(SceneProp.WearerClass),

                // **A weapon's extra-wearable handles** (B69 part 4): only `DemoHost` has the entity that networks
                // `m_hExtraWearable`/`m_hExtraWearableViewModel`. A player's prop is no weapon; `ViewmodelScene`'s three are
                // not the items `EconParticleItems` reads; null is "names none", which is what each of them is.
                nameof(SceneProp.ExtraWearable),
                nameof(SceneProp.ExtraWearableViewModel),

                // **`Vision`, what `ValidateModelIndex` chooses among at every draw** (B873 review 6): only `DemoHost`
                // has the entity's overrides and creation model. A player prop's are the engine's 0 (no server caller
                // targets a player), the viewmodel's are drawn through `ViewmodelScene`, and the synthetic prop has no
                // entity — null, "no flag changes the model", is the right answer at each.
                nameof(SceneProp.Vision),

                // **`ShieldFalloff`, what the bubble's proxy writes** (B991): only `ResistShields` makes one, and null, "no
                // bubble", is the right answer at every other site.
                nameof(SceneProp.ShieldFalloff),

                // **`DrawsNoModel`, a projectile's first moments** (B1024): only `DemoHost.PropsInto` lists a projectile for the
                // draw, and it asks each. False is the true answer for a player, a viewmodel, a corpse, a bolt already stuck
                // and the synthetic load-set prop, none of them in flight.
                nameof(SceneProp.DrawsNoModel),
            ],
            ignoreOrder: true,
            "a defaulted field on SceneProp is a claim every construction site makes silently. "
            + "Adding one means visiting every `new SceneProp(` — DemoHost, PlayerProps and "
            + "ViewmodelScene's three — and deciding what it should say there.");
    }
}
