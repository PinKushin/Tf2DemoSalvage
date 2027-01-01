using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One player, at one moment.</summary>
/// <param name="EntityIndex">The entity's slot, stable for as long as it lives.</param>
/// <param name="X">World position across.</param>
/// <param name="Y">World position along.</param>
/// <param name="Z">World height.</param>
/// <param name="Team">Which team, when the demo has said; 2 is RED and 3 is BLU.</param>
/// <param name="Health">Current health, when known.</param>
/// <param name="PlayerClass">Which of the nine classes, when known; 1 is Scout through 9 Engineer.</param>
/// <param name="Yaw">Which way the body faces, in degrees, interpolated with the position.</param>
/// <param name="Speed">How fast the player is moving horizontally, in units a second.</param>
/// <param name="LifeState">0 alive, 1 dying, 2 dead; absent means alive.</param>
/// <param name="Flags">
/// The player's <c>m_fFlags</c>, carrying the crouch and ground bits, or <c>null</c> when the
/// recording did not say. Declared in <c>DT_LocalPlayerExclusive</c>, so a POV demo carries it for
/// the recorder alone while a SourceTV recording carries it for every player.
/// </param>
/// <param name="Conditions">
/// The five <c>m_nPlayerCond</c> bitfields and the condition list's word, read as <c>CTFPlayerShared::InCond</c> does (B902).
/// </param>
/// <param name="BurningFor">
/// Seconds since this player caught fire, or null when they are not alight (B336). The engine reads
/// <c>m_flBurnEffectStartTime</c>, which is set CLIENT-SIDE when <c>TF_COND_BURNING</c> is added
/// (<c>tf_player_shared.cpp:7306</c>) and networked nowhere — so this watches the same transition
/// the client watches rather than reading a field the demo does not carry. It drives
/// <c>CProxyBurnLevel</c>, and through it <c>$detailblendfactor</c> on the fire overlay.
/// </param>
/// <param name="DisguiseClass">
/// Which class a disguised spy appears to be: `GetDisguiseClass()`, the engineer as a dispenser (B767), else
/// <c>m_nDisguiseClass</c>.
/// </param>
/// <param name="DisguiseTeam">Which team they appear to be on: `GetDisguiseTeam()`, over <c>m_nDisguiseTeam</c>.</param>
/// <param name="DisguiseMaskClass">
/// `GetDisguiseMask()` over <c>m_nMaskClass</c>, read only when an enemy spy is disguised AS a spy — the one case where the
/// mask offset comes from somewhere other than the disguise class (<c>tf_player_shared.h:375</c>).
/// </param>
/// <param name="IsEnemy">
/// Whether this player is an enemy of the RECORDER, which is what <c>IsEnemyPlayer</c> asks of the
/// local player (<c>c_tf_player.cpp:5384</c>). A disguise only fools the other team.
/// </param>
/// <param name="EyePitch">
/// How far up or down the player is looking, in degrees, or <c>null</c> when the recording did not
/// send eye angles. Drives the <c>body_pitch</c> pose parameter, which aims the torso —
/// <c>ComputePoseParam_AimPitch</c> sets it to the NEGATED eye pitch.
/// </param>
/// <param name="EyeYaw">
/// Where the player is LOOKING, which is not where their body is drawn once they turn on the spot.
/// <paramref name="Yaw"/> is the feet.
/// </param>
/// <param name="WaterLevel">
/// How deep in water they are — 0 dry, 1 feet, 2 waist, 3 eyes (<c>player.cpp:1961</c>). Waist deep
/// is where the animation changes: both <c>HandleJumping</c> and <c>HandleSwimming</c> test
/// <c>&gt;= WL_Waist</c>, so a player who leaps into water swims rather than falling with their
/// legs tucked.
/// </param>
/// <param name="ActiveWeapon">
/// Which entity is the weapon in hand, or <c>null</c> when none is held. Decoded from
/// <c>m_hActiveWeapon</c> on <c>DT_BaseCombatCharacter</c>, so it arrives for every player in the
/// PVS rather than for the recorder alone.
/// </param>
/// <param name="WeaponClass">
/// That weapon's server class, such as <c>CTFRevolver</c>. It is what decides the suffix on every
/// body activity — <c>CTFWeaponBase::ActivityList</c> picks an <c>acttable_t</c> from the weapon's
/// role, so a medic's medigun drives <c>ACT_MP_RUN_SECONDARY</c> where a scattergun drives
/// <c>ACT_MP_RUN_PRIMARY</c>.
/// </param>
/// <param name="WeaponItem">
/// Which item in TF2's schema that weapon is, or <c>null</c> when the demo predates the item system
/// or nothing is held. It is what turns "a scattergun" into a model path: the weapon a player sees
/// in their own hands is a client-side entity a recording cannot carry, so the index into
/// <c>items_game.txt</c> is the only route to it. See <c>EntityState.ItemDefinitionIndex</c>.
/// </param>
/// <param name="Drawn">
/// Whether the engine would draw this player's model, which is <c>EF_NODRAW</c> rather than
/// anything about life state. TF2 turns the player off on death — <c>AddEffects( EF_NODRAW |
/// EF_NOSHADOW )</c> at the end of <c>CreateRagdollEntity</c>, <c>tf_player.cpp:15637</c> — and
/// spawns a separate <c>CTFRagdoll</c> to be the corpse. A dead player stays in this list as data
/// for the scoreboard and the kill feed with this false.
/// </param>
/// <param name="ObserverMode">
/// What the player is watching through — <c>m_iObserverMode</c>, <c>shareddefs.h:492</c> — or
/// <c>null</c> when the recording never said, which means <see cref="ObserverModes.None"/>. It is
/// the engine's own answer to "is this a first-person view", and the reason it matters here is that
/// a player who goes to spectator is still ALIVE: liveness cannot distinguish them, and this can.
/// See <see cref="ScenePlayer.InFirstPersonView"/>.
/// </param>
/// <param name="ObserverTarget">
/// Who the player is observing — <c>m_hObserverTarget</c> — or <c>null</c> for nobody. In-eye, it is whose eyes a POV
/// recorder is seeing through (B417).
/// </param>
/// <param name="HeadScale">
/// TF2's per-BONE head scale, <c>m_flHeadScale</c> — distinct from the whole-model scale, and 1 for
/// everything but a Halloween or MvM effect (B312). Carried on the PLAYER rather than read from the
/// pose because `PlayerProps.Add` builds a player's pose field by field: a value that is not a
/// parameter here is one the renderer never sees, which is how three fields have been lost before.
/// </param>
/// <param name="TorsoScale">
/// <c>m_flTorsoScale</c>. Compresses the spine toward the pelvis rather than scaling anything.
/// </param>
/// <param name="HandScale">
/// <c>m_flHandScale</c>. Scales each hand and every bone below it.
/// </param>
/// <param name="MaxSpeed">
/// <c>m_flMaxspeed</c>, the player's top speed now — what <c>GetStepSoundVelocities</c> scales a walk and a run
/// from. Null when not sent.
/// </param>
/// <param name="SerialNumber">
/// The player entity's serial: a player who leaves and a newcomer in the slot are two <c>C_TFPlayer</c> objects, told apart by
/// it as every entity is (B727).
/// </param>
/// <remarks>
/// **Not everything here is playing.** A spectator and a SourceTV camera are <c>CTFPlayer</c>
/// entities with real positions that fly around the map, and drawing them puts dots where nobody
/// is standing. The team number separates them, and it is the engine's own:
/// <c>TEAM_UNASSIGNED</c> is 0, <c>TEAM_SPECTATOR</c> is 1, and TF2's own
/// <c>TF_TEAM_RED = LAST_SHARED_TEAM + 1</c> makes RED 2 and BLU 3.
/// </remarks>
public readonly record struct ScenePlayer(
    int EntityIndex,
    float X,
    float Y,
    float Z,
    int? Team,
    int? Health,
    int? PlayerClass,
    float Yaw = 0f,
    float Speed = 0f,
    int? LifeState = null,
    int? Flags = null,
    bool Drawn = true,

    // **The spy disguise, and the side we are on.** `C_TFPlayer::ValidateModelIndex` and `GetSkin`
    // both branch on `InCond( TF_COND_DISGUISED ) && IsEnemyPlayer()`, so all three travel
    // together: the conditions say whether a disguise is up, the disguise fields say what it is,
    // and `IsEnemy` says whether we are the one meant to be fooled.
    //
    // `IsEnemy` is computed HERE rather than in the scene, because `IsEnemyPlayer` compares against
    // the LOCAL player (`c_tf_player.cpp:5384`) and in a recording that is the recorder — which
    // only the host knows.
    PlayerConditions Conditions = default,
    float? BurningFor = null,
    int? DisguiseClass = null,
    int? DisguiseTeam = null,
    int? DisguiseMaskClass = null,
    bool IsEnemy = false,
    float? EyePitch = null,
    float? EyeYaw = null,
    int? WaterLevel = null,
    int? ActiveWeapon = null,
    string? WeaponClass = null,
    int? WeaponItem = null,
    int? ObserverMode = null,
    int? ObserverTarget = null,
    float HeadScale = 1f,
    float TorsoScale = 1f,
    float HandScale = 1f,
    float? MaxSpeed = null,
    int SerialNumber = 0)
{
    /// <summary>
    /// How the host's anim state posed him this frame, which is what the scene draws; null for a player whose model is not
    /// loaded.
    /// </summary>
    public HostPlayerPose? HostPose { get => D.HostPose; init => _detail = ScenePlayerDetail.Normal(D with { HostPose = value }); }

    /// <summary>
    /// `GetAbsAngles()`, which what hangs from him turns by and he himself is not drawn at (`GetRenderAngles` is his anim state's, B1265). His send table
    /// leaves `m_angRotation` out (`tf_player.cpp:773`), so they are zero for everyone but the local player, whose own are the view's
    /// (`c_baseplayer.cpp:867-883`).
    /// </summary>
    public (float Pitch, float Yaw, float Roll) AbsAngles { get => D.AbsAngles; init => _detail = ScenePlayerDetail.Normal(D with { AbsAngles = value }); }

    /// <summary>`GetMaxHealth()` — the player resource's `m_iMaxHealth`, which `C_TFPlayer` reads; null when not sent.</summary>
    /// <remarks>A full heal to it clears the player's model decals (`C_TFPlayer::OnDataChanged`, B415).</remarks>
    public int? MaxHealth { get => D.MaxHealth; init => _detail = ScenePlayerDetail.Normal(D with { MaxHealth = value }); }

    /// <summary>`GetMaxHealthForBuffing()` — the resource's `m_iMaxBuffedHealth`, misnamed ("we can't fix it now because of demos").</summary>
    public int? MaxHealthForBuffing { get => D.MaxHealthForBuffing; init => _detail = ScenePlayerDetail.Normal(D with { MaxHealthForBuffing = value }); }

    /// <summary>`GetHealth()` — the player's own `m_iHealth`, which the HUD reads; <see cref="Health"/> prefers the resource's.</summary>
    public int? EntityHealth { get => D.EntityHealth; init => _detail = ScenePlayerDetail.Normal(D with { EntityHealth = value }); }

    /// <summary>`m_Local.m_iHideHUD` — sent to the player it belongs to, so the recorder's alone; an observer's is `HIDEHUD_HEALTH`.</summary>
    public int? HideHud { get => D.HideHud; init => _detail = ScenePlayerDetail.Normal(D with { HideHud = value }); }

    /// <summary>The active weapon's `m_iClip1` — `DT_LocalWeaponData`, so the recorder's alone; -1 for a weapon with no clip.</summary>
    public int? WeaponClip1 { get => D.WeaponClip1; init => _detail = ScenePlayerDetail.Normal(D with { WeaponClip1 = value }); }

    /// <summary>The active weapon's `m_iPrimaryAmmoType` — `DT_LocalWeaponData`; -1 for none.</summary>
    public int? WeaponPrimaryAmmoType { get => D.WeaponPrimaryAmmoType; init => _detail = ScenePlayerDetail.Normal(D with { WeaponPrimaryAmmoType = value }); }

    /// <summary>`m_iAmmo` by ammo type, or null when never sent.</summary>
    public IReadOnlyList<int>? Ammo { get => D.Ammo; init => _detail = ScenePlayerDetail.Normal(D with { Ammo = value }); }

    /// <summary>
    /// What the player carries and wears, with each item's attributes, for every player: `m_hMyWeapons` is sent to all
    /// (`basecombatcharacter.cpp:204`); null when none arrived.
    /// </summary>
    public IReadOnlyList<SceneItem>? Items { get => D.Items; init => _detail = ScenePlayerDetail.Normal(D with { Items = value }); }

    /// <summary>The player's own `m_AttributeList` — what `CAttributeContainerPlayer` applies first; null when empty.</summary>
    public IReadOnlyList<EconAttributeValue>? OwnAttributes { get => D.OwnAttributes; init => _detail = ScenePlayerDetail.Normal(D with { OwnAttributes = value }); }

    /// <summary>`m_Shared.m_hDisguiseTarget` (tf_player_shared.cpp:581, sent to everyone): whom a spy is disguised as, or null.</summary>
    public int? DisguiseTarget { get => D.DisguiseTarget; init => _detail = ScenePlayerDetail.Normal(D with { DisguiseTarget = value }); }

    /// <summary>`m_Shared.m_iDisguiseHealth` (:582): the health a disguise shows.</summary>
    public int? DisguiseHealth { get => D.DisguiseHealth; init => _detail = ScenePlayerDetail.Normal(D with { DisguiseHealth = value }); }

    /// <summary>`m_Shared.m_nPlayerState` (tf_player_shared.cpp:543, sent to everyone): `TF_STATE_ACTIVE` 0 … `TF_STATE_DYING` 3.</summary>
    public int? PlayerState { get => D.PlayerState; init => _detail = ScenePlayerDetail.Normal(D with { PlayerState = value }); }

    /// <summary>`pl.deadflag` (`DT_PlayerState`, sent to everyone): what `C_BasePlayer::IsPlayerDead` returns (c_baseplayer.cpp:765).</summary>
    public bool DeadFlag { get => D.DeadFlag; init => _detail = ScenePlayerDetail.Normal(D with { DeadFlag = value }); }

    /// <summary>`GetModelScale()`: `m_flModelScale`, or null when never sent, which is 1.</summary>
    public float? ModelScale { get => D.ModelScale; init => _detail = ScenePlayerDetail.Normal(D with { ModelScale = value }); }

    /// <summary>
    /// `m_Shared.m_bCarryingObject` (tf_player_shared.cpp:562, sent to everyone): `IsCarryingObject()`
    /// (tf_player_shared.h:601) — set while a building is on the Engineer's back.
    /// </summary>
    public bool CarryingObject { get => D.CarryingObject; init => _detail = ScenePlayerDetail.Normal(D with { CarryingObject = value }); }

    /// <summary>
    /// `m_iStunFlags` (tf_player_shared.cpp:372, sent to everyone): `TF_STUN_CONTROLS`/`TF_STUN_LOSER_STATE` etc
    /// (tf_shareddefs.h:1333-1342). On the client this is what `GetActiveStunInfo()->iStunFlags` reads
    /// (tf_player_shared.cpp:7462-7463) — the client keeps no separate stun list.
    /// </summary>
    public int? StunFlags { get => D.StunFlags; init => _detail = ScenePlayerDetail.Normal(D with { StunFlags = value }); }

    /// <summary>
    /// `m_Shared.m_iDesiredPlayerClass` (tf_player_shared.cpp:367, `DT_TFPlayerShared`, sent to everyone):
    /// `GetDesiredPlayerClassIndex()`, the class the player asked for — what the spectator bar's tip is chosen by
    /// (tf_spectatorgui.cpp:466, B733). Null when unsent.
    /// </summary>
    public int? DesiredPlayerClass
    {
        get => D.DesiredPlayerClass;
        init => _detail = ScenePlayerDetail.Normal(D with { DesiredPlayerClass = value });
    }

    /// <summary>
    /// `m_bIsCoaching` (`DT_TFLocalPlayerExclusive`, so only the recorder's arrives): the spectator GUI's `m_bCoaching`
    /// follows it (tf_spectatorgui.cpp:314, B733).
    /// </summary>
    public bool IsCoaching { get => D.IsCoaching; init => _detail = ScenePlayerDetail.Normal(D with { IsCoaching = value }); }

    /// <summary>`m_hStudent` resolved to an entity index (local-exclusive, as above), or null for none.</summary>
    public int? Student { get => D.Student; init => _detail = ScenePlayerDetail.Normal(D with { Student = value }); }

    /// <summary>`GetCurrency()`: `m_nCurrency`, his credits (local-exclusive, as above); null when unsent (B1235).</summary>
    public int? Currency { get => D.Currency; init => _detail = ScenePlayerDetail.Normal(D with { Currency = value }); }

    /// <summary>
    /// `m_iStunIndex` (:420, sent to everyone): `GetActiveStunInfo()` on the client is non-null exactly when this is
    /// `&gt;= 0` (:7474-7475).
    /// </summary>
    public int? StunIndex { get => D.StunIndex; init => _detail = ScenePlayerDetail.Normal(D with { StunIndex = value }); }

    /// <summary>
    /// `CTFPlayerShared::IsControlStunned` on the client (tf_player_shared.cpp:9952-9961): an active stun
    /// (`m_iStunIndex &gt;= 0`, :7474-7475), `TF_COND_STUNNED`, and `TF_STUN_CONTROLS` in `m_iStunFlags`.
    /// </summary>
    public bool IsControlStunned =>
        StunIndex is >= 0 && Conditions.Has(PlayerConditions.Stunned) && ((StunFlags ?? 0) & StunControls) != 0;

    /// <summary>`TF_STUN_CONTROLS` (tf_shareddefs.h:1334).</summary>
    private const int StunControls = 1 << 1;

    /// <summary>`m_bIsMiniBoss` (c_tf_player.cpp:3779): what `C_TFPlayer::IsHealthBarVisible` returns outside MvM's regen case.</summary>
    public bool IsMiniBoss { get => D.IsMiniBoss; init => _detail = ScenePlayerDetail.Normal(D with { IsMiniBoss = value }); }

    /// <summary>
    /// `m_nActiveWpnClip` (tf_player.cpp:760): the active weapon's clip, sent only to the medics healing this player
    /// (`SendProxy_SendHealersDataTable`, :505) — so a medic's recording carries his heal target's; null otherwise.
    /// </summary>
    public int? ActiveWeaponClip { get => D.ActiveWeaponClip; init => _detail = ScenePlayerDetail.Normal(D with { ActiveWeaponClip = value }); }

    /// <summary>
    /// `DT_BaseEntity.m_flGravity`, `GetGravity()` — what StartGravity and FinishGravity scale gravity by when nonzero
    /// (gamemovement.cpp:1250, :1689). 0 when unsent: on the wire in a 2026 demo, absent from the 2009, 2013 and ESEA ones
    /// (*measured*, probe `schema`).
    /// </summary>
    public float Gravity { get => D.Gravity; init => _detail = ScenePlayerDetail.Normal(D with { Gravity = value }); }

    /// <summary>`m_Shared.m_nStreaks[ kTFStreak_Kills ]` (:604): the kill streak.</summary>
    public int? KillStreak { get => D.KillStreak; init => _detail = ScenePlayerDetail.Normal(D with { KillStreak = value }); }

    /// <summary>
    /// `m_Shared.m_flInvisChangeCompleteTime` (tf_player_shared.cpp:576, `SendPropTime`, sent to everyone): when a cloak or
    /// decloak finishes, on the server's clock — what `InvisibilityThink` (:7977) ramps `GetPercentInvisible` by. Null unsent.
    /// </summary>
    public float? InvisChangeCompleteTime { get => D.InvisChangeCompleteTime; init => _detail = ScenePlayerDetail.Normal(D with { InvisChangeCompleteTime = value }); }

    /// <summary>
    /// The screen overlay the LOCAL player's condition hooks have left in `view-&gt;SetScreenOverlayMaterial`, as
    /// <see cref="ScreenOverlay"/> steps it; null for nobody's, and for every player but the recorder.
    /// </summary>
    public string? ScreenOverlayMaterial { get => D.ScreenOverlayMaterial; init => _detail = ScenePlayerDetail.Normal(D with { ScreenOverlayMaterial = value }); }

    /// <summary>`m_Shared.m_flCloakMeter` (:586): 0..100 — a motion cloak at 0 fades by speed (`InvisibilityThink`, :8019).</summary>
    public float? CloakMeter { get => D.CloakMeter; init => _detail = ScenePlayerDetail.Normal(D with { CloakMeter = value }); }

    /// <summary>`m_Shared.m_hDisguiseWeapon` (:584) as its entity slot, or null for none.</summary>
    public int? DisguiseWeapon { get => D.DisguiseWeapon; init => _detail = ScenePlayerDetail.Normal(D with { DisguiseWeapon = value }); }

    /// <summary>The item <see cref="DisguiseWeapon"/> is, or null for none or unsent.</summary>
    public SceneItem? DisguiseWeaponItem { get => D.DisguiseWeaponItem; init => _detail = ScenePlayerDetail.Normal(D with { DisguiseWeaponItem = value }); }

    /// <summary>
    /// `GetActiveTFWeapon()`'s item: the weapon among <see cref="Items"/> at <see cref="ActiveWeapon"/>'s slot, or null.
    /// Not <see cref="WeaponItem"/>, which is that weapon's definition index.
    /// </summary>
    /// <returns>The item, or null.</returns>
    public SceneItem? ActiveWeaponItem() => ActiveOf(Items, ActiveWeapon);

    /// <summary>The weapon among <paramref name="items"/> at <paramref name="activeWeapon"/>'s slot, or null.</summary>
    /// <param name="items">The items carried.</param>
    /// <param name="activeWeapon">`m_hActiveWeapon`'s entity.</param>
    /// <returns>The item, or null.</returns>
    internal static SceneItem? ActiveOf(IReadOnlyList<SceneItem>? items, int? activeWeapon)
    {
        foreach (SceneItem item in items ?? [])
        {
            if (item.IsWeapon && item.EntityIndex == activeWeapon)
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>
    /// <see cref="Medigun"/>'s item: the first `CWeaponMedigun` among the weapons in <see cref="Items"/>, which lists them in
    /// `m_hMyWeapons` order — the walk `Weapon_OwnsThisID( TF_WEAPON_MEDIGUN )` makes; null when none arrived.
    /// </summary>
    /// <returns>The item, or null.</returns>
    public SceneItem? MedigunItem()
    {
        foreach (SceneItem item in Items ?? [])
        {
            if (item.IsWeapon && item.ClassName == HealBeamFeed.MedigunClassName)
            {
                return item;
            }
        }

        return null;
    }

    /// <summary>`GetSkinOverride()`: `m_iPlayerSkinOverride` (c_tf_player.cpp:3833), 1 for a zombie; null when unsent.</summary>
    public int? PlayerSkinOverride { get => D.PlayerSkinOverride; init => _detail = ScenePlayerDetail.Normal(D with { PlayerSkinOverride = value }); }

    /// <summary>`C_TFPlayer::BRenderAsZombie` (c_tf_player.cpp:7751-7779).</summary>
    /// <param name="viewerHalloweenVision">Whether the local player — the recorder — has Halloween vision.</param>
    /// <returns>Whether the player draws in a zombie skin.</returns>
    public bool RendersAsZombie(bool viewerHalloweenVision)
    {
        if (!viewerHalloweenVision)
        {
            return false;
        }

        if (Conditions.Has(PlayerConditions.Disguised))
        {
            // Teammates see the mask, and so does anyone looking at an enemy disguised as a spy (:7765-7771).
            return IsEnemy && DisguiseClass != LoserState.Spy && DisguiseSkinOverride == 1;
        }

        return PlayerSkinOverride == 1;
    }

    /// <summary>`IsUsingVRHeadset()`: `m_bUsingVRHeadset` (c_tf_player.cpp:3816), which the TF2VRH's draw reads.</summary>
    public bool UsingVRHeadset { get => D.UsingVRHeadset; init => _detail = ScenePlayerDetail.Normal(D with { UsingVRHeadset = value }); }

    /// <summary>
    /// `m_PlayerClass.m_iszCustomModel`: the model `GetModelName()` returns in place of the class's when set
    /// (`tf_playerclass_shared.cpp:136`), as a Mann vs. Machine robot's is (B763); null when empty or unsent.
    /// </summary>
    public string? CustomModel { get => D.CustomModel; init => _detail = ScenePlayerDetail.Normal(D with { CustomModel = value }); }

    /// <summary>`m_vecCustomModelOffset`, which `GetRenderOrigin` adds for a custom model (`c_tf_player.cpp:10697-10703`, B765).</summary>
    public (float X, float Y, float Z)? CustomModelOffset { get => D.CustomModelOffset; init => _detail = ScenePlayerDetail.Normal(D with { CustomModelOffset = value }); }

    /// <summary>A custom model not `m_bCustomModelVisibleToSelf`, which `ShouldDraw` hides from its own player (`:8008-8012`, B765).</summary>
    public bool CustomModelHiddenFromSelf { get => D.CustomModelHiddenFromSelf; init => _detail = ScenePlayerDetail.Normal(D with { CustomModelHiddenFromSelf = value }); }

    /// <summary>
    /// The icons over his head in `UpdateOverheadEffects`' order, or null for none (B765): <see cref="Scene.OverheadEffects"/>.
    /// The same list from tick to tick while it does not change.
    /// </summary>
    public IReadOnlyList<OverheadIcon>? OverheadEffects { get => D.OverheadEffects; init => _detail = ScenePlayerDetail.Normal(D with { OverheadEffects = value }); }

    /// <summary>`GetDisguisedSkinOverride()`: `m_Shared.m_nDisguiseSkinOverride` (tf_player_shared.cpp:579).</summary>
    public int? DisguiseSkinOverride { get => D.DisguiseSkinOverride; init => _detail = ScenePlayerDetail.Normal(D with { DisguiseSkinOverride = value }); }

    /// <summary>`m_Shared.m_iDecapitations` (tf_player_shared.cpp:558, sent to everyone): the Eyelander's heads, or null.</summary>
    public int? Decapitations { get => D.Decapitations; init => _detail = ScenePlayerDetail.Normal(D with { Decapitations = value }); }

    /// <summary>`m_Shared.m_flRageMeter` (tf_player_shared.cpp:517, `DT_TFPlayerSharedLocal`): 0..100, the recorder's alone.</summary>
    public float? RageMeter { get => D.RageMeter; init => _detail = ScenePlayerDetail.Normal(D with { RageMeter = value }); }

    /// <summary>`m_Shared.m_bRageDraining` (:518, `DT_TFPlayerSharedLocal`): `IsRageDraining()`.</summary>
    public bool RageDraining { get => D.RageDraining; init => _detail = ScenePlayerDetail.Normal(D with { RageDraining = value }); }

    /// <summary>`m_Shared.m_flItemChargeMeter[ slot ]` (:521, `DT_TFPlayerSharedLocal`): per loadout slot through `MISC2`, 0..100.</summary>
    public IReadOnlyList<float>? ItemChargeMeter { get => D.ItemChargeMeter; init => _detail = ScenePlayerDetail.Normal(D with { ItemChargeMeter = value }); }

    /// <summary>`m_Shared.m_bPlayerDominatingMe[ i ]` (:523, `DT_TFPlayerSharedLocal`) as bits by entity index; null unsent (B748).</summary>
    /// <remarks>Local data, so only the recorder's arrives, and only in a point-of-view demo.</remarks>
    public UInt128? DominatingMe { get => D.DominatingMe; init => _detail = ScenePlayerDetail.Normal(D with { DominatingMe = value }); }

    /// <summary>
    /// `IsPlayerDominatingMe( index )`, which is what the client answers for another player's `IsPlayerDominated( local )`
    /// (tf_player_shared.cpp:7737-7751): whether that player dominates this one. False where unsent.
    /// </summary>
    /// <param name="index">The other player's entity index.</param>
    /// <returns>Whether he dominates this player.</returns>
    public readonly bool IsDominatedBy(int index) => HasBit(DominatingMe, index);

    /// <summary>`m_Shared.m_bPlayerDominated[ i ]` (:522) as bits, likewise the recorder's alone (B1319).</summary>
    public UInt128? Dominated { get => D.Dominated; init => _detail = ScenePlayerDetail.Normal(D with { Dominated = value }); }

    /// <summary>The recorder's own `IsPlayerDominated( index )` (tf_player_shared.cpp:7748): whether he dominates that player.</summary>
    /// <param name="index">The other player's entity index.</param>
    /// <returns>Whether this player dominates him.</returns>
    public readonly bool Dominates(int index) => HasBit(Dominated, index);

    private static bool HasBit(UInt128? of, int index) =>
        index is >= 0 and < 128 && of is { } bits && ((bits >> index) & UInt128.One) != UInt128.Zero;

    /// <summary>`m_Shared.m_flHypeMeter` (:570): `GetScoutHypeMeter()`, 0..100.</summary>
    public float? HypeMeter { get => D.HypeMeter; init => _detail = ScenePlayerDetail.Normal(D with { HypeMeter = value }); }

    /// <summary>`m_Shared.m_flChargeMeter` (:573, `DT_TFPlayerShared`, every player): `GetDemomanChargeMeter()`, 0..100.</summary>
    public float? ChargeMeter { get => D.ChargeMeter; init => _detail = ScenePlayerDetail.Normal(D with { ChargeMeter = value }); }

    /// <summary>`m_Shared.m_iNextMeleeCrit` (:557, `DT_TFPlayerShared`): `GetNextMeleeCrit()`, `MELEE_NOCRIT` (0) when none.</summary>
    public int? NextMeleeCrit { get => D.NextMeleeCrit; init => _detail = ScenePlayerDetail.Normal(D with { NextMeleeCrit = value }); }

    /// <summary>
    /// `m_Shared.m_flHolsterAnimTime` (`tf_player_shared.cpp:440`, `DT_TFPlayerShared`, every player): the curtime a delayed
    /// weapon switch completes, 0 when none is pending.
    /// </summary>
    public float? HolsterAnimTime { get => D.HolsterAnimTime; init => _detail = ScenePlayerDetail.Normal(D with { HolsterAnimTime = value }); }

    /// <summary>
    /// `m_Shared.m_hSwitchTo` (`tf_player_shared.cpp:441`, `DT_TFPlayerShared`): the weapon a delayed switch goes to, resolved
    /// as <see cref="ActiveWeapon"/> is, or null.
    /// </summary>
    public int? SwitchTo { get => D.SwitchTo; init => _detail = ScenePlayerDetail.Normal(D with { SwitchTo = value }); }

    /// <summary>`m_Shared.m_iRevengeCrits` (:559): `GetRevengeCrits()`.</summary>
    public int? RevengeCrits { get => D.RevengeCrits; init => _detail = ScenePlayerDetail.Normal(D with { RevengeCrits = value }); }

    /// <summary>`m_Shared.m_flRuneCharge` (:607): `GetRuneCharge()`, 0..100 in 8 bits.</summary>
    public float? RuneCharge { get => D.RuneCharge; init => _detail = ScenePlayerDetail.Normal(D with { RuneCharge = value }); }

    /// <summary>`m_flKartNextAvailableBoost` (c_tf_player.cpp:3824): when a kart's boost is ready again, server clock.</summary>
    public float? KartNextAvailableBoost { get => D.KartNextAvailableBoost; init => _detail = ScenePlayerDetail.Normal(D with { KartNextAvailableBoost = value }); }

    /// <summary>`m_iKartHealth` (c_tf_player.cpp:3825): `GetKartHealth()`, the kart's damage percent.</summary>
    public int? KartHealth { get => D.KartHealth; init => _detail = ScenePlayerDetail.Normal(D with { KartHealth = value }); }

    /// <summary>`m_iSpawnCounter` (tf_player.cpp:817): toggled at each spawn; a change runs `ClientPlayerRespawn` (c_tf_player.cpp:4543).</summary>
    public int? SpawnCounter { get => D.SpawnCounter; init => _detail = ScenePlayerDetail.Normal(D with { SpawnCounter = value }); }

    /// <summary>
    /// `m_vecVelocity` (player.cpp:8140-8142, `DT_LocalPlayerExclusive`): the recorder's own velocity, which is its
    /// `GetAbsVelocity` on the client; null for anyone else.
    /// </summary>
    /// <remarks>Inline rather than in the shared half: it changes on 75% of f12's player-frames (D217).</remarks>
    public (float X, float Y, float Z)? Velocity { get; init; }

    /// <summary>
    /// `GetGroundEntity()`: `m_hGroundEntity` as the client holds it, resolved through its serial, or null for none (B768).
    /// </summary>
    /// <remarks>
    /// The baseline and every delta that carried it, never re-derived — no client code sets it for another player. Inline
    /// rather than in the shared half: on a SourceTV demo it changes with every landing and jump.
    /// </remarks>
    public int? GroundEntity { get; init; }

    /// <summary>
    /// `engine->GetViewAngles()`, pitch and yaw: the recorded view's `viewAngles`, which the writer copies from `cl.viewangles`
    /// (finding 106), and which `C_BasePlayer::PostDataUpdate` makes the local player's local angles (`c_baseplayer.cpp:883`).
    /// Null for anyone but a recorder placed from the viewpoint. Not <see cref="EyePitch"/>/<see cref="EyeYaw"/>, which are
    /// `pl.v_angle` for him (B56).
    /// </summary>
    public (float Pitch, float Yaw)? ViewAngles { get; init; }

    /// <summary>The movement state prediction restores (D205, B450); null for anyone but the recorder.</summary>
    /// <remarks>Inline rather than in the shared half: it changes on 92% of f12's player-frames (D217).</remarks>
    public SceneLocalMovement? Movement { get; init; }

    /// <summary>The active weapon's `m_iAccountID` (econ_item_view.cpp:187): whose item it is; null with none held or unsent.</summary>
    public uint? WeaponAccountId { get => D.WeaponAccountId; init => _detail = ScenePlayerDetail.Normal(D with { WeaponAccountId = value }); }

    /// <summary>
    /// `GetDeathTime()`: `m_flDeathTime`, `DT_LocalPlayerExclusive` (c_baseplayer.cpp:254) — so 0 for anyone but the recorder,
    /// whose client entity is zeroed when allocated (c_baseentity.cpp:3840) and never receives it.
    /// </summary>
    public float DeathTime { get => D.DeathTime; init => _detail = ScenePlayerDetail.Normal(D with { DeathTime = value }); }

    /// <summary>The active weapon's `m_iEntityQuality` (econ_item_view.cpp:188).</summary>
    public int? WeaponQuality { get => D.WeaponQuality; init => _detail = ScenePlayerDetail.Normal(D with { WeaponQuality = value }); }

    /// <summary>
    /// `HasTheFlag()` (tf_player_shared.cpp:11223) with no exceptions: `m_hItem` (tf_player.cpp:798, sent to everyone) names
    /// an item whose `GetItemID()` is `TF_ITEM_CAPTURE_FLAG` — a `CCaptureFlag`, the only `C_TFItem` there is.
    /// </summary>
    public bool HasTheFlag { get => D.HasTheFlag; init => _detail = ScenePlayerDetail.Normal(D with { HasTheFlag = value }); }

    /// <summary>
    /// The medigun among the weapons that arrived — `Weapon_OwnsThisID( TF_WEAPON_MEDIGUN )` over `m_hMyWeapons` — as its
    /// `m_flChargeLevel`, `m_iEntityQuality` and definition; null when none arrived, which for anyone but the recorder is
    /// every point-of-view demo.
    /// </summary>
    public (float Charge, int Quality, int? Definition)? Medigun { get => D.Medigun; init => _detail = ScenePlayerDetail.Normal(D with { Medigun = value }); }

    /// <summary>
    /// The medigun in hand, when the active weapon is one: its `m_hHealingTarget` (`GetHealTarget`, what `MedicGetHealTarget`
    /// returns — tf_player_shared.cpp:13021) and its `m_flChargeLevel`, which `CWeaponMedigun::ClientThink` hands the heal
    /// target's `SetHealer` (tf_weapon_medigun.cpp:2299). Both are sent to everyone, so every medic in view has one.
    /// </summary>
    public (int? HealTarget, float Charge)? ActiveMedigun { get => D.ActiveMedigun; init => _detail = ScenePlayerDetail.Normal(D with { ActiveMedigun = value }); }

    /// <summary>`m_iFOV` (player.cpp:8186, sent to everyone): the zoomed field of view, 0 for none.</summary>
    public int? Fov { get => D.Fov; init => _detail = ScenePlayerDetail.Normal(D with { Fov = value }); }

    /// <summary>`m_iFOVStart` (:8187): where a zoom lerps from.</summary>
    public int? FovStart { get => D.FovStart; init => _detail = ScenePlayerDetail.Normal(D with { FovStart = value }); }

    /// <summary>`m_flFOVTime` (:8188): when the zoom began.</summary>
    public float? FovTime { get => D.FovTime; init => _detail = ScenePlayerDetail.Normal(D with { FovTime = value }); }

    /// <summary>`m_Local.m_flFOVRate`: how long the zoom takes — `DT_Local`, so the recorder's alone.</summary>
    public float? FovRate { get => D.FovRate; init => _detail = ScenePlayerDetail.Normal(D with { FovRate = value }); }

    /// <summary>`m_iDefaultFOV` (:8189): the player's `fov_desired`, clamped to 75..90 by the server (tf_gamerules.cpp:10275).</summary>
    public int? DefaultFov { get => D.DefaultFov; init => _detail = ScenePlayerDetail.Normal(D with { DefaultFov = value }); }

    /// <summary>`m_vecViewOffset[2]` (c_baseplayer.cpp:229, `DT_LocalPlayerExclusive`): the recorder's eye height, `CheckWater`'s eye point.</summary>
    public float? ViewOffsetZ { get => D.ViewOffsetZ; init => _detail = ScenePlayerDetail.Normal(D with { ViewOffsetZ = value }); }

    /// <summary>`m_Shared.m_flMovementStunTime` (tf_player_shared.cpp:368): the active stun's duration.</summary>
    public float? MovementStunTime { get => D.MovementStunTime; init => _detail = ScenePlayerDetail.Normal(D with { MovementStunTime = value }); }

    /// <summary>`m_Shared.m_iMovementStunAmount` (:369): the active stun's amount, 0..255.</summary>
    public int? MovementStunAmount { get => D.MovementStunAmount; init => _detail = ScenePlayerDetail.Normal(D with { MovementStunAmount = value }); }

    /// <summary>`m_Shared.m_iMovementStunParity` (:370): changes with each new stun; the client restarts its stun clock then (:1440).</summary>
    public int? MovementStunParity { get => D.MovementStunParity; init => _detail = ScenePlayerDetail.Normal(D with { MovementStunParity = value }); }

    /// <summary>`m_bAllowMoveDuringTaunt` (c_tf_player.cpp:3793).</summary>
    public bool AllowMoveDuringTaunt { get => D.AllowMoveDuringTaunt; init => _detail = ScenePlayerDetail.Normal(D with { AllowMoveDuringTaunt = value }); }

    /// <summary>`m_flCurrentTauntMoveSpeed` (c_tf_player.cpp:3800): a moving taunt's or a kart's current speed.</summary>
    public float? CurrentTauntMoveSpeed { get => D.CurrentTauntMoveSpeed; init => _detail = ScenePlayerDetail.Normal(D with { CurrentTauntMoveSpeed = value }); }

    /// <summary>`m_flVehicleReverseTime` (c_tf_player.cpp:3801): when a stopped kart starts reversing.</summary>
    public float? VehicleReverseTime { get => D.VehicleReverseTime; init => _detail = ScenePlayerDetail.Normal(D with { VehicleReverseTime = value }); }

    /// <summary>`m_hGrapplingHookTarget` (c_tf_player.cpp:3827) as its entity slot, or null for none.</summary>
    public int? GrapplingHookTarget { get => D.GrapplingHookTarget; init => _detail = ScenePlayerDetail.Normal(D with { GrapplingHookTarget = value }); }

    /// <summary>`m_iTauntItemDefIndex` (c_tf_player.cpp:3799): the taunt item when no loadout slot names it.</summary>
    public int? TauntItemDefIndex { get => D.TauntItemDefIndex; init => _detail = ScenePlayerDetail.Normal(D with { TauntItemDefIndex = value }); }

    /// <summary>`m_nActiveTauntSlot` (c_tf_player.cpp:3798): the taunt's loadout slot, −1 (`LOADOUT_POSITION_INVALID`) for none.</summary>
    public int? ActiveTauntSlot { get => D.ActiveTauntSlot; init => _detail = ScenePlayerDetail.Normal(D with { ActiveTauntSlot = value }); }

    /// <summary>
    /// `GetLastDamageTimeMvMOnly()` (c_tf_player.h:378): `m_flMvMLastDamageTime`, received under that name and its older
    /// `m_flLastDamageTime` (c_tf_player.cpp:3803-3804), on the server clock; null when not sent, which the client holds as 0.
    /// </summary>
    public float? LastDamageTimeMvMOnly { get => D.LastDamageTimeMvMOnly; init => _detail = ScenePlayerDetail.Normal(D with { LastDamageTimeMvMOnly = value }); }

    /// <summary>
    /// `m_nForcedSkin` while `m_bForcedSkin` is set (c_tf_player.cpp:3818-3819), which `GetSkin` returns before every
    /// other step (:7791-7792); null when the server forces none.
    /// </summary>
    public int? ForcedSkin { get => D.ForcedSkin; init => _detail = ScenePlayerDetail.Normal(D with { ForcedSkin = value }); }

    /// <summary>The rarely-changing half, shared between frames by reference (D217); null reads as every default.</summary>
    private readonly ScenePlayerDetail? _detail;

    private ScenePlayerDetail D => _detail ?? ScenePlayerDetail.Empty;

    /// <summary>The detail as a whole: set in one assignment, and handed between frames to share it.</summary>
    internal ScenePlayerDetail Detail { get => _detail ?? ScenePlayerDetail.Empty; init => _detail = ScenePlayerDetail.Normal(value); }

    /// <summary>Whether the player is crouched, when the recording says.</summary>
    /// <remarks>
    /// <c>FL_DUCKING</c>. Null flags mean the recording never said, which is every player but the
    /// recorder in a POV demo — a SourceTV recording carries them for all of them. So this answers
    /// false for "not crouched" and for "not known" alike, and a caller that needs to tell them
    /// apart must look at <see cref="Flags"/> itself.
    ///
    /// **Written as a null check rather than as a masked comparison, because the obvious form is
    /// wrong.** <c>(Flags &amp; Ducking) != 0</c> lifts to a nullable comparison, and in C# a null
    /// compared with <c>!=</c> to zero is TRUE — so every player whose flags never arrived read as
    /// permanently crouched. Caught by the completeness test that checks each property differs from
    /// its default, which is the one place that shape shows up as a value rather than as a crash.
    /// </remarks>
    public bool IsCrouched => IsDucking(Flags);

    /// <summary>`GetFlags() &amp; FL_DUCKING`, false when the flags never arrived (see <see cref="IsCrouched"/>).</summary>
    /// <param name="flags">`m_fFlags`, or null.</param>
    /// <returns>Whether `FL_DUCKING` is set.</returns>
    public static bool IsDucking(int? flags) => flags is { } ducking && (ducking & PlayerActivityState.Ducking) != 0;

    /// <summary>The model a dispenser-disguised enemy is drawn as (`c_tf_player.cpp:8992`).</summary>
    public const string DispenserModel = "models/buildables/dispenser_light.mdl";

    /// <summary>A BLU ghost's model (`c_tf_player.cpp:9008`).</summary>
    public const string GhostBlu = "models/props_halloween/ghost_no_hat.mdl";

    /// <summary>Every other team's ghost (`:9012`).</summary>
    public const string GhostRed = "models/props_halloween/ghost_no_hat_red.mdl";

    /// <summary>`ValidateModelIndex`'s and `GetSkin`'s first branch: whether he is drawn as a dispenser (B767).</summary>
    /// <param name="conditions">His conditions.</param>
    /// <param name="enemy">`IsEnemyPlayer()`, against the local player.</param>
    /// <param name="flags">`GetFlags()`, or null when never sent.</param>
    /// <param name="groundEntity">`GetGroundEntity()` as the client holds it (B768), or null for none.</param>
    /// <returns>Whether the branch is taken.</returns>
    /// <remarks>
    /// <c>InCond( TF_COND_DISGUISED_AS_DISPENSER ) &amp;&amp; IsEnemyPlayer() &amp;&amp; ( GetFlags() &amp; FL_DUCKING ) &amp;&amp;
    /// ( GetGroundEntity() != NULL )</c>, the same in both (`c_tf_player.cpp:8990`, `:7798`). The one copy: the living
    /// player's model and skin read it, and so does the corpse's break list, captured at death (B766).
    /// </remarks>
    public static bool IsDrawnAsDispenser(PlayerConditions conditions, bool enemy, int? flags, int? groundEntity) =>
        conditions.Has(PlayerConditions.DisguisedAsDispenser)
        && enemy
        && IsDucking(flags)
        && groundEntity is not null;

    /// <summary>Whether this is someone actually playing, rather than watching.</summary>
    /// <remarks>
    /// **The distinction a map view has to make.** Team 0 is unassigned and team 1 is spectator;
    /// only 2 and 3 are playing. A viewer that draws everything shows the SourceTV camera as a
    /// player, and it moves convincingly - it follows the action, because that is its job.
    /// </remarks>
    public bool IsPlaying => Team is SceneTeams.Red or SceneTeams.Blu;

    /// <summary>Whether this player is alive and standing in the world.</summary>
    /// <remarks>
    /// **A dead player is still on a team and still has a position — the position of whoever they
    /// are spectating.** So a corpse drawn as a player appears standing inside the living player
    /// it is watching, and several of them stack into one heap. That is what "two soldiers in a
    /// ball" was.
    ///
    /// **Absent means alive**, because <c>LIFE_ALIVE</c> is zero and a delta-compressed format
    /// only sends what changed. Reading absence as unknown would hide everyone who has not died.
    /// </remarks>
    public bool IsAlive => LifeState is null or 0;

    /// <summary>Whether the engine would consider this player's view first person.</summary>
    /// <remarks>
    /// **<c>C_BasePlayer::LocalPlayerInFirstPersonView</c>, <c>c_baseplayer.cpp:1919</c>:**
    ///
    /// <code>
    ///   int ObserverMode = pLocalPlayer->GetObserverMode();
    ///   if ( ( ObserverMode == OBS_MODE_NONE ) || ( ObserverMode == OBS_MODE_IN_EYE ) )
    ///   {
    ///       return !input->CAM_IsThirdPerson() &amp;&amp; ...;
    ///   }
    ///
    ///   // Not looking at the local player, e.g. in a replay in third person mode or freelook.
    ///   return false;
    /// </code>
    ///
    /// An allowlist of two, and the SDK's own comment warns against treating the enum as ordered:
    /// <c>OBS_MODE_POI</c> was inserted at 6 *"due to tons of hard-coded '&lt;ROAMING' enum
    /// compares"*. So this compares against the two values rather than against a threshold.
    ///
    /// **Absent means <see cref="ObserverModes.None"/>**, because zero is the default and a
    /// delta-compressed format sends only what changed — the same rule as
    /// <see cref="IsAlive"/>. A recording that never mentions the field is a recording of someone
    /// who never observed, not an unknown.
    /// </remarks>
    public bool InFirstPersonView =>
        ObserverMode is null or ObserverModes.None or ObserverModes.InEye;
}

/// <summary>The engine's observer modes, <c>shareddefs.h:492</c>.</summary>
/// <remarks>
/// Sent as three bits unsigned (<c>player.cpp:8184</c>), which is exactly enough for 0..7 — every
/// value the enum defines fits and none is unrepresentable.
///
/// **In <c>DT_BasePlayer</c> proper rather than <c>DT_LocalPlayerExclusive</c>**, so it arrives for
/// every player in any recording, not only for the one holding the camera.
/// </remarks>
public static class ObserverModes
{
    /// <summary>Not in spectator mode — playing.</summary>
    public const int None = 0;

    /// <summary>The death cam animation.</summary>
    public const int DeathCam = 1;

    /// <summary>Zooms to a target and freeze-frames on them.</summary>
    public const int FreezeCam = 2;

    /// <summary>A fixed camera position.</summary>
    public const int Fixed = 3;

    /// <summary>Following a player in first person.</summary>
    public const int InEye = 4;

    /// <summary>Following a player in third person.</summary>
    public const int Chase = 5;

    /// <summary>A PASSTIME point of interest.</summary>
    /// <remarks>
    /// **Inserted in the MIDDLE of the enum**, and the SDK says why: *"added in the middle of the
    /// enum due to tons of hard-coded '&lt;ROAMING' enum compares"*. Anything here comparing modes
    /// by ordering rather than by value would be wrong for a reason Valve documented in advance.
    /// </remarks>
    public const int PointOfInterest = 6;

    /// <summary>Free roaming — where TF2 puts a player who goes to spectator.</summary>
    public const int Roaming = 7;

    /// <summary>
    /// Whether a demo is older than Pass Time, whose point of interest took the 6 that roaming had (B1301): its schema has no `CPasstimeBall`.
    /// </summary>
    /// <remarks>*Measured*: demos of 2009 and 2010 have a 6 and never a 7. *Interpolated*: that both came with one update.</remarks>
    /// <param name="schema">Its schema.</param>
    /// <returns>Whether 6 is roaming in it.</returns>
    public static bool AreOld(DemoSchema schema)
    {
        ArgumentNullException.ThrowIfNull(schema);

        return !schema.ServerClasses.Any(static serverClass => serverClass.ClassName == "CPasstimeBall");
    }
}

/// <summary>What prediction moved the local player to this frame (D205): `m_vecVelocity`, and whether `m_hGroundEntity` is set (B768).</summary>
/// <param name="Velocity">The predicted velocity.</param>
/// <param name="OnGround">Whether movement left him on a ground entity.</param>
public readonly record struct PredictedMotion((float X, float Y, float Z) Velocity, bool OnGround);

/// <summary>The engine's team numbers.</summary>
/// <remarks>
/// From <c>shareddefs.h</c> and <c>tf_shareddefs.h</c>: the first two are shared by every Source
/// game, and TF2 numbers its own from <c>LAST_SHARED_TEAM + 1</c>.
/// </remarks>
public static class SceneTeams
{
    /// <summary>Connected but not yet on a team.</summary>
    public const int Unassigned = 0;

    /// <summary>Watching rather than playing; includes a SourceTV camera.</summary>
    public const int Spectator = 1;

    /// <summary>RED.</summary>
    public const int Red = 2;

    /// <summary>BLU.</summary>
    public const int Blu = 3;

    /// <summary>`( team == TF_TEAM_RED ? TF_TEAM_BLUE : TF_TEAM_RED )`, the dispenser disguise's team (B767).</summary>
    /// <param name="team">The player's own team.</param>
    /// <returns>BLU for RED, RED for anything else.</returns>
    public static int Opposite(int? team) => team == Red ? Blu : Red;
}

/// <summary>
/// A player out of the PVS, as the client still holds him: `UTIL_PlayerByIndex` returns a dormant player (B725), with the
/// origin and life state last received. Drawn by nothing (`ShouldDraw() &amp;&amp; !IsDormant()`); asked by `UpdateLookAt`.
/// </summary>
/// <param name="EntityIndex">His entity index.</param>
/// <param name="X">His last received origin's X.</param>
/// <param name="Y">Its Y.</param>
/// <param name="Z">Its Z.</param>
/// <param name="IsAlive">`IsAlive()` on his last received `m_lifeState`: absent or 0.</param>
public readonly record struct SceneDormantPlayer(int EntityIndex, float X, float Y, float Z, bool IsAlive)
{
    /// <summary>The icons over his head, which his think keeps while he is dormant, or null for none (B765).</summary>
    public IReadOnlyList<OverheadIcon>? OverheadEffects { get; init; }

    /// <summary>His own `m_iClass` as last received, for `GetClassEyeHeight`.</summary>
    public int? PlayerClass { get; init; }

    /// <summary>`GetModelScale()` as last received, or null when never sent.</summary>
    public float? ModelScale { get; init; }
}

/// <summary>The overhead icons' frame-wide inputs (B765).</summary>
/// <param name="Nemeses">The local player's `m_bPlayerDominatingMe`, by entity index; null when there is none.</param>
/// <param name="It">Whom the game rules' `m_itHandle` names.</param>
/// <param name="HideDominationIcons">A tournament with `tf_tournament_hide_domination_icons`.</param>
internal readonly record struct OverheadFrame(UInt128? Nemeses, int? It, bool HideDominationIcons);
