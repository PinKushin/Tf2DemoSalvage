using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One corpse, as <c>DT_TFRagdoll</c> describes it.</summary>
/// <param name="EntityIndex">Its entity slot.</param>
/// <param name="Serial">
/// The slot's serial, which is what distinguishes one corpse from the next occupant of the same
/// slot. Without it a match's dead are undercounted by more than half, because slots are reused
/// briskly and every reuse collapses into its predecessor (B92's lesson, met again).
/// </param>
/// <param name="PlayerClass">
/// <c>m_iClass</c>, which is what the model is derived from. The class NUMBER rather than a path,
/// because turning it into <c>models/player/spy.mdl</c> needs the game install and that is the
/// Scene layer's job — the same split a player already uses.
/// </param>
/// <param name="Team">
/// <c>m_iTeam</c>. The skin follows from it directly: <c>m_nSkin = (m_iTeam == TF_TEAM_RED) ? 0 : 1</c>
/// (`c_tf_player.cpp:712`).
/// </param>
/// <param name="X">Where it came to rest — <c>m_vecRagdollOrigin</c>.</param>
/// <param name="Y">As above.</param>
/// <param name="Z">As above.</param>
/// <param name="Gib">
/// <c>m_bGib</c>, and it is NETWORKED — `RecvPropBool( RECVINFO( m_bGib ) )`
/// (`c_tf_player.cpp:524`). Whether a death gibbed is recorded rather than guessed, which is worth
/// stating because the animation-versus-physics choice beside it is not (D136).
/// </param>
/// <param name="Burning">
/// <c>m_bBurning</c>, which the client uses to pick a burning corpse material.
/// </param>
/// <param name="FeignDeath">
/// <c>m_bFeignDeath</c>. A dead ringer spy's corpse copies its body group from the player unless
/// this is set without <c>m_bWasDisguised</c>.
/// </param>
/// <param name="WasDisguised">
/// <c>m_bWasDisguised</c>, the other half of that condition.
/// </param>
/// <param name="FirstTick">
/// When the corpse entered. A corpse must not be drawn before the death that made it, and the
/// entity's own arrival is the only record of when that was — nothing on <c>DT_TFRagdoll</c> carries
/// a time.
/// </param>
/// <param name="LastTick">
/// The last tick the corpse was spoken about. **Not when it stops being drawn**, which the engine
/// decides with <c>StartFadeOut( cl_ragdoll_fade_time.GetFloat() )</c> on a client-side timer
/// (`c_tf_player.cpp:869`) rather than by the server removing it.
/// </param>
/// <param name="Yaw">
/// Which way it faces, taken from the player it was — <c>SetAbsAngles( pPlayer-&gt;GetRenderAngles() )</c>
/// (`c_tf_player.cpp:766`). **Not on the corpse's own table**, which being `NOBASE` has no
/// `m_angRotation`; zero when the player could not be resolved, which is what leaves every body in a
/// match facing the same way.
/// </param>
/// <param name="DamageCustom">
/// <c>m_iDamageCustom</c> — how the death happened, and the only thing that decides whether a death
/// ANIMATION is even possible. `GetSequenceForDeath` switches on it and returns -1 for everything
/// but headshots, decapitations and backstabs (`tf_player_shared.cpp:13441-13454`).
/// </param>
/// <param name="PlayerIndex">
/// Which player entity this corpse was, already resolved from whichever of the two fields its era
/// sends (B319). Null when the player could not be found — out of the recorder's PVS, or gone.
/// **The corpse's cosmetics hang off this**, since the engine builds them by walking the PLAYER's
/// wearable list rather than the corpse's own <c>m_hRagWearables</c>, which nothing draws from.
/// </param>
/// <param name="Worn">
/// The models the player was wearing at the moment of death, captured then because they are gone
/// later (B320). The engine does the same and at the same moment:
/// <c>CreateBoneAttachmentsFromWearables</c> runs from inside <c>CreateTFRagdoll</c> and reads
/// <c>GetNumWearables()</c> on the PLAYER (`c_tf_player.cpp:10169`).
/// </param>
/// <param name="OnGround">
/// <c>m_bOnGround</c>, which vetoes the death animation: <c>if ( !m_bOnGround &amp;&amp; bPlayDeathAnim
/// &amp;&amp; !bPlayDeathInAir ) bPlayDeathAnim = false;</c> (`c_tf_player.cpp:838-839`), under Valve's
/// comment *"Don't play most death anims in the air (headshot, etc)"*.
/// </param>
/// <param name="Gold">
/// <c>m_bGoldRagdoll</c> — a Saxxy or Golden Wrench kill, which paints the whole corpse with
/// <c>models/player/shared/gold_player.vmt</c>.
/// </param>
/// <param name="Ice">
/// <c>m_bIceRagdoll</c> — a Spy-cicle backstab, painting it with
/// <c>models/player/shared/ice_player.vmt</c>. **Tested second in the engine and so wins over gold**
/// (`c_tf_player.cpp:962-971`).
/// </param>
/// <param name="Force">
/// <c>m_vecForce</c> — the impulse the kill put in, in kg·in/s
/// (<c>vphysics_interface.h:803</c>). Applied at <paramref name="ForceBone"/>'s body and then
/// spread over every other by mass share (<c>ragdoll_shared.cpp:661-681</c>). **This is what makes
/// a rocket death look different from a bullet death**, and without it every corpse falls straight
/// down however it was killed.
/// </param>
/// <param name="Velocity">
/// <c>m_vecRagdollVelocity</c> — the player's OWN motion at the moment of death, slammed onto the
/// corpse with <c>SetAbsVelocity( m_vecRagdollVelocity )</c> in both branches of
/// <c>CreateTFRagdoll</c> (`c_tf_player.cpp:774`, `:800`). Not the same thing as
/// <c>RagdollApplyAnimationAsVelocity</c>, which gives each LIMB its own velocity from two poses
/// 0.05 s apart; this gives the whole body the player's.
/// </param>
/// <param name="ForceBone">
/// <c>m_nForceBone</c> — which body took the hit. **An ELEMENT index by the time the solver sees
/// it**: `ragdoll.list[forceBone]`, guarded by `if ( forceBone &gt;= 0 &amp;&amp; forceBone &lt;
/// ragdoll.listCount )` (`ragdoll_shared.cpp:660`). Negative is a real value meaning "no bone", and
/// the centre-of-mass push is simply skipped.
/// </param>
/// <param name="Carried">
/// Everything the player had equipped at death — cosmetics AND weapons — with the held one marked,
/// for the corpse's <c>m_nBody</c> (B395). Distinct from <paramref name="Worn"/>, which is the
/// wearables that hang off the body; see <see cref="SceneCarriedItem"/> for why the engine needs
/// both sets.
/// </param>
/// <param name="Cloaked">
/// <c>m_bCloaked</c>: the corpse of a backstab by a knife that disguises its killer — Your Eternal Reward
/// (<c>ShouldDisguiseOnBackstab</c>, `tf_player.cpp:12707-12715`). **Not a feign death's**, whose ragdoll
/// (<c>CreateFeignDeathRagdoll</c>, `:15795`) never sets it. <c>C_TFRagdoll::ClientThink</c> fades it out by
/// <c>m_flPercentInvisible += frametime</c> to 1 (`c_tf_player.cpp:1392-1399`).
/// </param>
/// <param name="CustomModel">
/// The player's <c>m_iszCustomModel</c> at the moment of death, captured then as the cosmetics are (B763): what
/// <c>HasCustomModel()</c> asks. <c>CreateTFRagdoll</c> draws it unless <paramref name="DrawnAsDisguise"/>
/// (`c_tf_player.cpp:688-699`), and <c>CreatePlayerGibs</c> breaks it and throws its robot head either way
/// (`:7453-7476`). Null when empty or when the player could not be found.
/// </param>
/// <param name="DrawnAsDisguise">
/// <c>ShouldDrawSpyAsDisguised()</c> on the player at death, against the local player's team (`:10656-10675`).
/// </param>
/// <param name="GibDisguiseClass">
/// The disguise's class when <c>ValidateModelIndex</c> drew him as it at death — disguised, and an enemy of the local player
/// (`:8999-9003`) — or null (B766). With no custom model, <c>CreatePlayerGibs</c> breaks <c>GetModelIndex()</c> (`:7453-7454`).
/// </param>
/// <param name="GibGhost">Whether he was in <c>TF_COND_HALLOWEEN_GHOST_MODE</c> at death, so drawn as the ghost (`:9004-9014`).</param>
/// <param name="GibDispenser">
/// Whether he was drawn as the dispenser at death (<see cref="ScenePlayer.IsDrawnAsDispenser"/>, `:8990-8998`), the first
/// branch of <c>ValidateModelIndex</c>, so his pieces are the dispenser's.
/// </param>
/// <param name="GearRevalidated">
/// Whether the dead player's own `OnDataChanged` validated every wearable again in the corpse's frame, before the corpse
/// copied them: a spy whose disguise the death ended (`UpdateWearables`, `c_tf_player.cpp:4591-4597`). The drawn scene then
/// resolves <paramref name="Worn"/> with that frame's own render, not the one before (D283 group F round 4).
/// </param>
/// <param name="GearVision">
/// The flags <paramref name="Worn"/> was copied with, baked by the host that built the corpse: its render before the corpse's
/// frame, or that frame's own when <paramref name="GearRevalidated"/>, each with the watcher's cvar as that render read it
/// (`c_tf_player.cpp:10219`, `:10232`: the gib keeps the model name it was given). Null leaves them to the draw.
/// </param>
/// <param name="BuiltTick">
/// The playback tick of the host frame whose `ProcessOnDataChangedEvents` built it, or released it unbuilt — the frame its
/// `OnDataChanged` sounds in (`c_tf_player.cpp:1239-1245`).
/// </param>
/// <param name="Died">
/// The player as his last frame posed him, which `CreateTFRagdoll` copies: his sequence, cycle, layers and render angles
/// (`c_tf_player.cpp:757-766`), whose bones the physics start from (`GetRagdollInitBoneArrays`, `:879-915`). Null for a
/// dormant player (`:748`), or one with no animation state or loaded model (B316).
/// </param>
/// <remarks>
/// **The reason corpses are invisible is that they were never DESCRIBED, not that they were lost.**
/// `DT_TFRagdoll` is `NOBASE`, so it inherits no model index, no skin, no body and no angles; a prop
/// path asks for a model and correctly draws nothing. 299 in one match
/// (`docs/PARITY-AUDIT.md` #4). Everything the client needs to build those fields IS on the table,
/// which is what this carries.
/// </remarks>
public readonly record struct SceneRagdoll(
    int EntityIndex,
    int Serial,
    int? PlayerClass,
    int? Team,
    float X,
    float Y,
    float Z,
    bool Gib,
    bool Burning,
    bool FeignDeath,
    bool WasDisguised,
    int FirstTick,
    int LastTick,
    float Yaw = 0f,
    int? DamageCustom = null,
    int? PlayerIndex = null,
    IReadOnlyList<SceneWornItem>? Worn = null,
    bool OnGround = false,
    bool Gold = false,
    bool Ice = false,
    (float X, float Y, float Z)? Force = null,
    (float X, float Y, float Z)? Velocity = null,
    int? ForceBone = null,
    IReadOnlyList<SceneCarriedItem>? Carried = null,
    bool Cloaked = false,
    string? CustomModel = null,
    bool DrawnAsDisguise = false,
    int? GibDisguiseClass = null,
    bool GibGhost = false,
    bool GibDispenser = false,
    bool GearRevalidated = false,
    (int Vision, int WeaponVision)? GearVision = null,
    int? BuiltTick = null,
    HostPlayerPose? Died = null)
{
    /// <summary>`cl_ragdoll_fade_time`, "15" (`c_tf_player.cpp:514`): the watcher's own.</summary>
    public const string FadeTimeConVar = "cl_ragdoll_fade_time";

    /// <summary>
    /// <see cref="FadeTimeConVar"/> as it stood when the client made this corpse: at 5 or below no head comes off or is smashed
    /// (`IsDecapitation`, `IsHeadSmash`, `c_tf_player.cpp:1300-1316`). *Interpolated:* the engine asks at each call; one changed
    /// while a corpse lies there changes the next.
    /// </summary>
    public float FadeTime { get; init; } = DefaultFadeTime;

    /// <summary>
    /// The player's own class as the corpse is made, whose model it takes rather than <see cref="PlayerClass"/>'s, the one he died as
    /// (`pPlayer->GetPlayerClass()->GetModelName()`, `c_tf_player.cpp:688-691`, B1392); null for a player not found. They differ for a corpse that lies
    /// there as a demo begins, whose player has come back as another.
    /// </summary>
    public int? OwnersClass { get; init; }

    /// <summary>The class whose model it takes, and whose hats: the player's own, or <see cref="PlayerClass"/> drawn as his disguise or not found (B1392).</summary>
    public int? ModelClass => DrawnAsDisguise ? PlayerClass : OwnersClass ?? PlayerClass;

    /// <summary>
    /// Every wearable paired with this corpse's `m_bWasDisguised`, which the droppable ones among are thrown from whoever watches
    /// (`CreatePlayerGibs`, `c_tf_player.cpp:7510-7536`, B1008); <c>Worn</c> is this list, or none where a disguise is not seen through.
    /// </summary>
    public IReadOnlyList<SceneWornItem>? Gear { get; init; }

    /// <summary>
    /// How its player moved as it was made, units a second, which each of its limbs starts with
    /// (<see cref="ClientEntityList.StartOfTheDead"/>, B1093); null for one no client made.
    /// </summary>
    public (float X, float Y, float Z)? Motion { get; init; }

    /// <summary>
    /// Where its player was drawn as it was made, from whose bones a whole corpse starts (`GetRagdollInitBoneArrays`,
    /// `c_tf_player.cpp:911`, B1094); null for a dormant one, whose corpse lies at `m_vecRagdollOrigin` (`:797-799`).
    /// The server writes that one while lag compensation has him moved back, so it is behind him by his killer's ping.
    /// </summary>
    public (float X, float Y, float Z)? Stood { get; init; }

    /// <summary>Where a whole corpse starts; a gib starts at `m_vecRagdollOrigin` (`c_tf_player.cpp:1106`).</summary>
    public (float X, float Y, float Z) Start => Stood ?? (X, Y, Z);

    /// <summary>`m_bElectrocuted`: killed by a medic's charged attack, whose sparks it is made with (`c_tf_player.cpp:934-940`, B1092).</summary>
    public bool Electrocuted { get; init; }

    /// <summary>`m_bBecomeAsh`: half a second after it is made it is gone, and its ash is left (`c_tf_player.cpp:941-945`, `:1435-1465`, B1303).</summary>
    public bool Ash { get; init; }

    /// <summary>Its player's `IsMiniBoss()`: a giant robot, which nothing dissolves.</summary>
    public bool MiniBoss { get; init; }

    /// <summary>Its player's `BRenderAsZombie()` as it is made: its skin is a zombie's and it is never in pieces (`c_tf_player.cpp:723-726`, `:1225-1230`, B1305).</summary>
    public bool Zombie { get; init; }

    /// <summary>
    /// Its player's `HasBombinomiconEffectOnDeath()`: one in pieces is blown there harder and with a blast of its own, and a whole one blows up later
    /// (`c_tf_player.cpp:1092-1100`, <see cref="Fuse"/>, B1305). *Interpolated:* the engine asks at every think, and this once, as it is made.
    /// </summary>
    public bool Bombinomicon { get; init; }

    /// <summary>It with what its player is at Halloween: "Don't gib zombies, always just ragdoll" (`c_tf_player.cpp:1224-1230`), whatever killed him.</summary>
    internal SceneRagdoll AtHalloween(bool zombie, bool bombinomicon) => this with { Gib = Gib && !zombie, Zombie = zombie, Bombinomicon = bombinomicon };

    /// <summary>
    /// The place in the host's list of the corpse whose `CreateTFGibs( true, true )` this is (`c_tf_player.cpp:1427-1492`, B1305): no entity of its own but
    /// what became of that one, in pieces. Null for one the demo sent.
    /// </summary>
    public int? BlownFrom { get; init; }

    /// <summary>
    /// `m_flTimeToDissolve` of one that is to blow up: 1.2 seconds lying whole (`:947-950`, over the 0.5 of one to be ash; `:1407`), 0.3 in pieces that
    /// were to dissolve (`:575`, `:1478-1492`); null for one that will not.
    /// </summary>
    internal float? Fuse => (Bombinomicon && BlownFrom is null, Gib, Dissolves) switch
    {
        (false, _, _) or (_, true, false) => null,
        (_, true, true) => 0.3f,
        _ => 1.2f,
    };

    /// <summary><c>TF_DMG_CUSTOM_PLASMA</c> (`tf_shareddefs.h:1227`): a Cow Mangler's, a Righteous Bison's or a Pomson's kill.</summary>
    public const int PlasmaDamage = 46;

    /// <summary><c>TF_DMG_CUSTOM_PLASMA_CHARGED</c> (`:1228`): the Cow Mangler's charged shot, which blows its victim to pieces that dissolve.</summary>
    public const int ChargedPlasmaDamage = 47;

    /// <summary>`m_bDissolving`, as `C_TFRagdoll::OnDataChanged` sets it (`c_tf_player.cpp:1202-1222`, B1303).</summary>
    public bool Dissolves => DamageCustom is PlasmaDamage or ChargedPlasmaDamage && !Ash && !MiniBoss && BlownFrom is null;

    /// <summary>`m_bGib`, which a plasma kill overrules either way whatever was sent (`c_tf_player.cpp:1202-1222`, B1303).</summary>
    /// <param name="damageCustom">`m_iDamageCustom`.</param>
    /// <param name="sent">The flag as sent.</param>
    /// <returns>Whether it is in pieces.</returns>
    public static bool Gibbed(int? damageCustom, bool sent) => damageCustom switch
    {
        PlasmaDamage => false,
        ChargedPlasmaDamage => true,
        _ => sent,
    };

    /// <summary>The player's own `m_nSkin` then, which his pieces and a thrown hat are given (`:7506`, `:7607`); 0 when unsent.</summary>
    public int PlayerSkin { get; init; }

    /// <summary>The shipped value of <see cref="FadeTimeConVar"/>.</summary>
    public const float DefaultFadeTime = 15f;

    /// <summary><see cref="FadeTimeConVar"/> now.</summary>
    /// <param name="client">The watcher's cvars, null for one never set; null for no watcher.</param>
    /// <returns>Seconds.</returns>
    public static float FadeTimeOf(Func<string, string?>? client) =>
        client?.Invoke(FadeTimeConVar) is { } set ? ConVarNumber.GetFloat(set) : DefaultFadeTime;
}

/// <summary>One thing a corpse was wearing when it died.</summary>
/// <param name="Model">The model to draw, bone-merged onto the corpse, with no vision flag.</param>
/// <param name="Vision">
/// What the wearable's last <c>ValidateModelIndex</c> chose among, as it stood when the corpse was made (the creating
/// update's when the wearable was new with it); null when no vision flag changes it. The drawn scene resolves it with the
/// flags of the render before the corpse (B873).
/// </param>
/// <param name="ParachuteActive">Whether a B.A.S.E. Jumper's owner held <c>TF_COND_PARACHUTE_ACTIVE</c> then.</param>
/// <param name="ItemDefinitionIndex">
/// Its econ item definition, or null when the entity did not say. **The two filters the engine
/// applies that this project could not, before B324, both key on it**: an item whose `drop_type` is
/// `drop` becomes a falling gib instead of staying on the body, and a decapitation drops the head
/// and misc slots. Both need `items_game.txt`, which the decode layer has no access to — so the
/// index travels and the Scene layer, which can open the install, does the filtering.
/// </param>
/// <param name="Item">The wearable as it stood then, for the skin its `GetSkin()` gave the corpse's copy (`c_tf_player.cpp:10239`, B1002).</param>
/// <param name="AssociatedWeapon">The weapon it was associated with, which that skin asks first; null for none.</param>
public readonly record struct SceneWornItem(
    string Model,
    int? ItemDefinitionIndex,
    VisionModels? Vision = null,
    bool ParachuteActive = false,
    SceneItem? Item = null,
    SceneItem? AssociatedWeapon = null)
{
    /// <summary>
    /// The team `CTFWearable::GetSkin` asked with (`tf_item_wearable.cpp:633-653`): the wearer's, or his disguise's to an
    /// enemy; null when no wearer was held.
    /// </summary>
    public int? WearerTeam { get; init; }

    /// <summary>The wearable's own `GetTeamNumber()`, which `CEconWearable::GetSkin` asks with (`econ_wearable.cpp:161`); null when unsent, which it reads as 0.</summary>
    public int? OwnTeam { get; init; }

    /// <summary>The wearer's own `m_AttributeList`, which a canteen's `set_weapon_mode` hook reads too; null for none.</summary>
    public IReadOnlyList<EconAttributeValue>? WearerAttributes { get; init; }
}

/// <summary>One item a player had equipped when he died, for the corpse's body (B395).</summary>
/// <param name="ItemDefinitionIndex">Which item, so the schema can say what it hides.</param>
/// <param name="Weapon">
/// Whether it is a weapon rather than a wearable. **Not cosmetic bookkeeping: it decides WHEN the
/// item applies.** `RecalculatePlayerBodygroups` runs three passes in a fixed order
/// (`tf_player_shared.cpp:13693-13709`) — weapons without the deployed-only flag, then wearables,
/// then deployed-only weapons — so two items touching the same body part resolve by that order.
/// </param>
/// <param name="Deployed">
/// Whether this was the weapon in his hands. Eight shipped items declare
/// <c>bHideBodygroupsDeployedOnly</c> and all eight are weapons, so the flag decides whether their
/// hidden parts apply — `if ( bHideBodygroupsDeployedOnly &amp;&amp; pPlayer-&gt;GetActiveWeapon() != pWpn )
/// continue;` (`tf_weaponbase.cpp:6226`).
/// </param>
/// <remarks>
/// **A second list beside <see cref="SceneWornItem"/>, because the engine asks two questions of two
/// different sets.** What hangs off a corpse is the econ WEARABLE list —
/// `CreateBoneAttachmentsFromWearables` walks `GetWearable( wbl )` (`c_tf_player.cpp:10178`), and a
/// weapon is a `CTFWeaponBase`, not in it. What the corpse's `m_nBody` is came from the PLAYER's
/// whole equipment, weapons included, because it is `pPlayer->GetBody()` copied whole (`:790-793`).
/// Filtering one list to serve both would be wrong in one direction or the other.
/// </remarks>
public readonly record struct SceneCarriedItem(
    int ItemDefinitionIndex, bool Weapon, bool Deployed);
