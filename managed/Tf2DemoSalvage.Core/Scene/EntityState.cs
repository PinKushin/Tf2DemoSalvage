using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One entity's accumulated properties, as every snapshot so far has left them.
/// </summary>
/// <remarks>
/// **The current state of the world is nowhere in the demo.** A <c>svc_PacketEntities</c> snapshot
/// carries only what changed since the last one, so "where is everybody now" exists only as the
/// sum of every update up to this tick. That is what this type holds, and it is the first place
/// in the project where a bug is invisible in the trace: the trace prints each delta correctly
/// while the accumulated view is wrong.
/// </remarks>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Naming", "CA1720:Identifier contains type name",
    Justification = "The accessors are named for the PropertyValueKind they read, the same " +
                    "reasoning already applied to PropertyValue itself. Renaming only here " +
                    "would break the correspondence with the tagged union they unwrap.")]
public sealed partial class EntityState
{
    /// <summary>Where TF2 sends the recording client's own position.</summary>
    /// <summary>Every networked property this decoder looks for, by the table it lives in.</summary>
    /// <remarks>
    /// **Exposed so the names can be checked against the ones Source actually sends.** A property
    /// name that no send table declares is not an error here — the lookup simply finds nothing and
    /// the value takes its default, which is a legal value for every one of these. That is the same
    /// silence that hid <c>m_nBody</c>, <c>m_nSkin</c> and the player's yaw, one layer further down:
    /// a typo in a string is indistinguishable from an entity that never sent the property.
    ///
    /// Valve declares them in the send tables — <c>SendPropInt( SENDINFO(m_nBody), …)</c> in
    /// <c>server/baseanimating.cpp:237</c> and its neighbours — so a conformance test can read the
    /// engine's list and confirm every name here appears in it.
    /// </remarks>
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> NetworkedProperties =>
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [BaseEntityTable] =
            [
                OriginProperty, OriginZProperty, AnglesProperty, EffectsProperty,
                ModelIndexProperty, OwnerProperty, ParentProperty,

                // The discontinuity parity a teleport bumps, read to CUT a sequence transition
                // rather than fade it (B346). Added here for the same reason as the minigun's
                // state below: it is read in production and nothing else checks the name is real.
                "m_ubInterpolationFrame",
            ],
            [LocalOriginTable] = [OriginProperty, OriginZProperty, EyeAnglesPitch, EyeAnglesYaw],
            [NonLocalOriginTable] = [OriginProperty, OriginZProperty, EyeAnglesPitch, EyeAnglesYaw],
            [AnimatingTable] =
            [
                SequenceProperty, BodyProperty, PlaybackRateProperty,
                ModelScaleProperty, SkinProperty,

                // The model scale's pre-2013 wire name, which four of the six era specimens send
                // INSTEAD of the modern one. Listed because this decoder genuinely looks for it,
                // which is what this dictionary claims to enumerate (B271).
                LegacyModelScaleProperty,

                // Eleven bits each over nought to one, and read by `CalcBoneAdj` to bend an
                // individual bone — a sentry's barrel, a door's hinge (B288). Listed by its bare
                // name because the values arrive as an ARRAY, `m_flEncodedController.000` upward.
                EncodedControllerProperty,
            ],
            [ServerAnimationTable] = [CycleProperty],
            [BasePlayerTable] = [FlagsProperty, LifeStateProperty],
            [CombatCharacterTable] = [ActiveWeaponProperty],
            [TfPlayerTable] = [WaterLevelProperty],

            // **The minigun's wind-up state, which is what spins its barrel** (B347). Listed
            // because this list's whole job is to be checked against Valve's own send tables by
            // `SendPropConformanceTests` — a name read in production and missing from here is a
            // name nothing confirms is real, and a typo in one is indistinguishable from an entity
            // that never sends it.
            ["DT_WeaponMinigun"] = ["m_iWeaponState"],

            // Their own angles, a number each, and a turning brush's own simulation time (B1089).
            ["DT_AmmoPack"] = [$"{AnglesProperty}[0]", $"{AnglesProperty}[1]", $"{AnglesProperty}[2]"],
            ["DT_FuncRotating"] = [$"{AnglesProperty}[0]", $"{AnglesProperty}[1]", $"{AnglesProperty}[2]", SimulationTimeProperty],

            // The chamber's two tube numbers (B348), which say both where it is and whether it is
            // turning. Listed for the same reason as the line above.
            ["DT_WeaponGrenadeLauncher"] = ["m_iCurrentTube", "m_iGoalTube"],

            // **Fog, which is the first entry here that is not about a thing you can see.** A
            // CFogController has no model and no position that matters; it exists to carry the
            // atmosphere, and it changes during a round as triggers fire. Without these the demo
            // records fog and the viewer draws none.
            [FogControllerTable] =
            [
                FogEnableProperty, FogStartProperty, FogEndProperty,
                FogColourProperty, FogMaxDensityProperty,
            ],

            // **The effect entities' own tables** (B474, B475), every scalar `EntityState.Effects` asks for. The beam's
            // two attach arrays arrive as `m_hAttachEntity.000` upward, which `entity-census` shows on viaduct.
            ["DT_Beam"] =
            [
                "m_nBeamType", "m_nBeamFlags", "m_nNumBeamEnts", "m_nHaloIndex", "m_fHaloScale", "m_fWidth",
                "m_fEndWidth", "m_fFadeLength", "m_fAmplitude", "m_fStartFrame", "m_fSpeed", "m_flFrameRate",
                "m_flHDRColorScale", "m_flFrame", "m_vecEndPos", "m_nMinDXLevel", ModelIndexProperty,
                OriginProperty, ParentProperty,
            ],
            ["DT_SpriteTrail"] =
            [
                "m_flLifeTime", "m_flStartWidth", "m_flEndWidth", "m_flStartWidthVariance", "m_flTextureRes",
                "m_flMinFadeLength", "m_vecSkyboxOrigin", "m_flSkyboxScale",
            ],
            ["DT_ParticleSystem"] =
            [
                "m_iEffectIndex", "m_bActive", "m_flStartTime", "m_hControlPointEnts", "m_bWeatherEffect", "m_iParentAttachment",
                OriginProperty, AnglesProperty, ParentProperty,
            ],
            [ClientLightGlow.Table] =
            [
                "m_clrRender", "m_nHorizontalSize", "m_nVerticalSize", "m_nMinDist", "m_nMaxDist", "m_nOuterMaxDist", "m_spawnflags",
                "m_flGlowProxySize", "HDRColorScale", OriginProperty, AnglesProperty, ParentProperty,
            ],
            [ClientFuncDust.Table] =
            [
                "m_Color", "m_SpawnRate", "m_flSizeMin", "m_flSizeMax", "m_SpeedMax", "m_LifetimeMin", "m_LifetimeMax", "m_DistMax",
                "m_FallSpeed", "m_DustFlags", ModelIndexProperty,
            ],
            [ClientPrecipitation.Table] = ["m_nPrecipType"],
            [ClientSmokeStackEntity.Table] =
            [
                "m_SpreadSpeed", "m_Speed", "m_StartSize", "m_EndSize", "m_Rate", "m_JetLength", "m_bEmit", "m_flBaseSpread", "m_flTwist",
                "m_flRollSpeed", "m_iMaterialModel", "m_vWind", "m_AmbientLight.m_vPos", "m_AmbientLight.m_vColor",
                "m_AmbientLight.m_flIntensity", "m_DirLight.m_vPos", "m_DirLight.m_vColor", "m_DirLight.m_flIntensity",
            ],
            [ClientSteamJet.Table] =
            [
                "m_SpreadSpeed", "m_Speed", "m_StartSize", "m_EndSize", "m_Rate", "m_JetLength", "m_bEmit", "m_bFaceLeft", "m_nType",
                "m_spawnflags", "m_flRollSpeed",
            ],
            ["DT_ObjectDispenser"] = ["m_iAmmoMetal"],
            [ClientVguiScreen.Table] = ["m_flWidth", "m_flHeight", "m_fScreenFlags", "m_nAttachmentIndex"],
            [ClientWorldText.Table] =
            [
                "m_szText", "m_colTextColor", "m_flTextSize", "m_flTextSpacingX", "m_flTextSpacingY", "m_nOrientation", "m_nFont", "m_bRainbow",
            ],
            [ClientSmokeVolume.Table] =
            [
                "m_Color1", "m_Color2", "m_MaterialName", "m_ParticleDrawWidth", "m_ParticleSpacingDistance", "m_DensityRampSpeed",
                "m_RotationSpeed", "m_MovementSpeed", "m_Density", "m_spawnflags",
            ],
            [ClientWind.Table] =
            [
                "m_iMinWind", "m_iMaxWind", "m_iMinGust", "m_iMaxGust", "m_flMinGustDelay", "m_flMaxGustDelay", "m_iGustDirChange",
                "m_iWindSeed", "m_iInitialWindDir", "m_flInitialWindSpeed", "m_flStartTime", "m_flGustDuration",
            ],
            [ClientSniperDot.Table] = ["m_flChargeStartTime"],
            ["DT_Sprite"] = ["m_hAttachedToEntity", "m_nAttachment", "m_flScaleTime", "m_flBrightnessTime"],
            ["DT_RopeKeyframe"] =
            [
                "m_hStartPoint", "m_hEndPoint", "m_iStartAttachment", "m_iEndAttachment", "m_Slack", "m_RopeLength",
                "m_fLockedPoints", "m_RopeFlags", "m_nSegments", "m_bConstrainBetweenEndpoints",
                "m_iRopeMaterialModelIndex", "m_Subdiv", "m_TextureScale", "m_Width", "m_flScrollSpeed",
                ParentProperty, "m_iParentAttachment",
            ],

            // The mapmaker's exposure range and bloom scale (B514).
            [TonemapFeed.Table] = TonemapFeed.Properties,

            // A map's color tables and their weights (B1253).
            [ColorCorrectionFeed.Table] = ColorCorrectionFeed.Properties,
            [ColorCorrectionFeed.VolumeTable] = ColorCorrectionFeed.VolumeProperties,

            // What the client shadow manager is told (B702), `c_shadowcontrol.cpp:37-42`.
            [ShadowControlFeed.Table] = ShadowControlFeed.Properties,

            // The monitor camera (B511), `c_point_camera.cpp:18-29`; m_Resolution is not read.
            ["DT_PointCamera"] =
            [
                "m_FOV", "m_bFogEnable", "m_FogColor", "m_flFogStart", "m_flFogEnd", "m_flFogMaxDensity",
                "m_bFogRadial", "m_bActive", "m_bUseScreenAspectRatio",
            ],
        };

    /// <summary>The atmosphere, networked per tick by <c>CFogController</c>.</summary>
    /// <remarks>
    /// <c>fogcontroller.cpp:78</c>. **The property names are struct PATHS, not field names**, because
    /// <c>SENDINFO_STRUCTELEM( m_fog.start )</c> sends under the expression it was given — the same
    /// trap as <c>docs/memory/wire-names-are-strings.md</c>. A decoder looking for <c>start</c>
    /// finds nothing and reports no fog, which is indistinguishable from a map that has none.
    /// </remarks>
    internal const string FogControllerTable = "DT_FogController";

    // Internal rather than private so FogControllerConformanceTests can compare each one against
    // the SENDINFO_STRUCTELEM that declares it in fogcontroller.cpp. A wire name is a claim about
    // somebody else's schema, and this project has been bitten by unchecked ones before —
    // docs/memory/wire-names-are-strings.md.
    internal const string FogEnableProperty = "m_fog.enable";
    internal const string FogStartProperty = "m_fog.start";
    internal const string FogEndProperty = "m_fog.end";
    internal const string FogColourProperty = "m_fog.colorPrimary";
    internal const string FogMaxDensityProperty = "m_fog.maxdensity";
    internal const string FogRadialProperty = "m_fog.radial";

    private const string LocalOriginTable = "DT_TFLocalPlayerExclusive";

    /// <summary>Where TF2 sends every other player's position.</summary>
    private const string NonLocalOriginTable = "DT_TFNonLocalPlayerExclusive";

    /// <summary>Where every non-player entity sends its position.</summary>
    private const string BaseEntityTable = "DT_BaseEntity";

    private const string OriginProperty = "m_vecOrigin";
    private const string OriginZProperty = "m_vecOrigin[2]";

    /// <summary>Everything that can be drawn at all carries these two.</summary>
    private const string ModelIndexProperty = "m_nModelIndex";

    private const string AnglesProperty = "m_angRotation";

    private const string EffectsProperty = "m_fEffects";

    /// <summary><c>EF_NODRAW</c> from <c>src/public/const.h</c>: "don't draw entity".</summary>
    private const int NoDraw = 0x020;

    /// <summary><c>EF_NOSHADOW</c> from <c>src/public/const.h</c>: "Don't cast no shadow".</summary>
    private const int NoShadow = 0x010;

    /// <summary><c>EF_NORECEIVESHADOW</c> from <c>src/public/const.h</c>: "Don't receive no shadow".</summary>
    private const int NoReceiveShadow = 0x040;

    /// <summary>Who an entity hangs off, when it is bone-merged rather than placed.</summary>
    private const string OwnerProperty = "m_hOwnerEntity";

    /// <summary>
    /// <c>EF_BONEMERGE</c> from <c>src/public/const.h</c>: "Performs bone merge on client side".
    /// Set by <c>FollowEntity</c>, which is how <c>CBaseCombatWeapon::Equip</c> attaches a weapon.
    /// </summary>
    private const int BoneMerge = 0x001;

    /// <summary>
    /// <c>EF_BONEMERGE_FASTCULL</c> (<c>const.h:291</c>): a bone-merged entity's origin is placed at its parent's
    /// <c>WorldSpaceCenter</c> (<c>c_baseanimating.cpp:5989-5993</c>, B69).
    /// </summary>
    private const int BoneMergeFastCull = 0x080;

    /// <summary>
    /// The parent handle's WIRE name, which is not its member name. <c>DT_BaseEntity</c> declares
    /// <c>m_hMoveParent</c> with <c>SENDINFO_NAME</c> (<c>server/baseentity.cpp:287</c>), so the
    /// stream carries <c>moveparent</c> and a search for the member finds nothing at all.
    /// </summary>
    private const string ParentProperty = "moveparent";

    /// <summary>The tick offset an entity's simulation time is sent as.</summary>
    /// <remarks>
    /// Named a "time" and sent as eight bits of tick offset — see
    /// <see cref="NoteTickEncodedTimes(int)"/>, which is the only thing entitled to read it.
    /// </remarks>
    private const string SimulationTimeProperty = "m_flSimulationTime";

    /// <summary>The table an entity's animation timestamp arrives in.</summary>
    /// <remarks>
    /// Named for the ordering the engine requires of it, and it has to be spelled out because three
    /// other tables also declare an <c>m_flAnimTime</c> — <c>DT_TFPlayer</c>,
    /// <c>DT_LocalWeaponData</c> and <c>DT_LocalActiveWeaponData</c>. Confirmed against the
    /// flattened <c>CObjectSentrygun</c> on a real demo rather than chosen from the list.
    /// </remarks>
    private const string AnimTimeTable = "DT_AnimTimeMustBeFirst";

    /// <summary>The tick offset an entity's animation time is sent as.</summary>
    private const string AnimTimeProperty = "m_flAnimTime";

    /// <summary><c>MAX_EDICT_BITS</c> — the low bits of a handle are the entity's slot.</summary>
    private const int EdictBits = 11;

    /// <summary>How many low bits of a handle name the slot — <c>MAX_EDICT_BITS</c>.</summary>
    /// <remarks>
    /// Exposed so `EntityStateTable.Resolve` can read the SERIAL above them without keeping its own
    /// copy of the split. Two copies of a bit width are two chances to disagree, and a wrong one
    /// masks a handle to the wrong slot — which resolves to a real, existing, different entity.
    /// </remarks>
    internal const int EdictBitCount = EdictBits;

    /// <summary>
    /// <c>NUM_NETWORKED_EHANDLE_SERIAL_NUMBER_BITS</c> — the high part of a handle, which
    /// distinguishes a slot's current occupant from the one that used to be there.
    /// </summary>
    private const int SerialBits = 10;

    /// <summary>
    /// <c>INVALID_NETWORKED_EHANDLE_VALUE</c>:
    /// <c>(1 &lt;&lt; (MAX_EDICT_BITS + NUM_NETWORKED_EHANDLE_SERIAL_NUMBER_BITS)) - 1</c>. Tested
    /// against the WHOLE value, because its low eleven bits are 2047 and would otherwise read as a
    /// real slot.
    /// </summary>
    private const int InvalidHandle = (1 << (EdictBits + SerialBits)) - 1;

    /// <summary>Only things that animate carry the six below.</summary>
    internal const string AnimatingTable = "DT_BaseAnimating";

    /// <summary>The areaportal window's own send table (B358).</summary>
    private const string AreaPortalWindowTable = "DT_FuncAreaPortalWindow";

    /// <summary>An entity sprite's own send table — <c>CSprite</c> (B378).</summary>
    /// <remarks>
    /// **Nothing in this project read a single field of it until B378.** Eleven `CSprite` entities on
    /// `cp_granary` and eight on a 2026 `cp_process` carry `materials/Sprites/light_glow03.vmt` at
    /// <c>kRenderWorldGlow</c>, and the whole table — scale, brightness, frame, framerate, the glow
    /// proxy, the HDR scale, world-space scale, and the attachment it may hang from — was decoded by
    /// nothing. `CSpriteOriented` and `CSpriteTrail` derive from it and are declared in the same
    /// demos.
    /// </remarks>
    private const string SpriteTable = "DT_Sprite";

    private const string SequenceProperty = "m_nSequence";

    /// <summary>Which alternative each body part shows, packed into one number.</summary>
    private const string BodyProperty = "m_nBody";
    /// <summary>How far through its animation a SERVER-animated entity is.</summary>
    /// <remarks>
    /// **Not on <c>DT_BaseAnimating</c>, which is where this looked for it and found nothing.**
    /// <c>baseanimating.cpp:223</c> puts it in a table of its own, under a comment that explains
    /// exactly who gets it:
    ///
    /// <code>
    /// // Sendtable for fields we don't want to send to clientside animating entities
    /// BEGIN_SEND_TABLE_NOBASE( CBaseAnimating, DT_ServerAnimationData )
    ///     SendPropFloat (SENDINFO(m_flCycle), ANIMATION_CYCLE_BITS, ...)
    /// END_SEND_TABLE()
    /// </code>
    ///
    /// So a door or a moving platform sends its cycle and a player never does — <c>CTFPlayer</c>
    /// calls <c>UseClientSideAnimation()</c> (<c>tf_player.cpp:949</c>) and the client advances the
    /// cycle itself. A trace agrees: 97 <c>DT_ServerAnimationData.m_flCycle</c> and no
    /// <c>DT_BaseAnimating.m_flCycle</c> at all.
    /// </remarks>
    private const string CycleProperty = "m_flCycle";

    /// <summary>The sub-table carrying what client-animated entities must not receive.</summary>
    private const string ServerAnimationTable = "DT_ServerAnimationData";
    private const string PlaybackRateProperty = "m_flPlaybackRate";
    private const string ModelScaleProperty = "m_flModelScale";

    /// <summary>What TF2 called the model scale before 2013.</summary>
    /// <remarks>
    /// Kept by the engine as a second receiver into the same member "for demo compatibility only"
    /// (<c>c_baseanimating.cpp:181</c>) — which makes it this project's business rather than
    /// legacy clutter, since half the corpus predates the rename.
    /// </remarks>
    private const string LegacyModelScaleProperty = "m_flModelWidthScale";

    /// <summary>Which material family the model draws with.</summary>
    /// <remarks>
    /// <c>RecvPropInt(RECVINFO(m_nSkin))</c>, <c>c_baseanimating.cpp:176</c>.
    ///
    /// **TF2 paints teams as two skin families of one model rather than as a tint**, so this is not
    /// decoration — it is which of two authored materials an entity draws with. The capture point
    /// sets it from ownership arithmetic (<c>team_control_point.cpp:569</c>): 0 for RED, 1 for BLU,
    /// 2 for unowned.
    ///
    /// Retained late. Everything downstream existed first — the renderer reads
    /// <c>prop.Pose.Skin</c> — so the value was
    /// structurally zero for every entity, and zero is a legitimate skin, which is why nothing
    /// reported it.
    /// </remarks>
    private const string SkinProperty = "m_nSkin";

    /// <summary>The ordinary player table, sent to everyone.</summary>
    /// <remarks>
    /// **This was <c>DT_LocalPlayerExclusive</c>, and the citation beside it was right while the
    /// claim was invented.** <c>player.cpp:8183</c> really is where <c>m_fFlags</c> is declared, and
    /// what it says there is:
    ///
    /// <code>
    /// IMPLEMENT_SERVERCLASS_ST( CBasePlayer, DT_BasePlayer )
    ///     ...
    ///     SendPropInt ( SENDINFO(m_fFlags), 0, SPROP_UNSIGNED|SPROP_CHANGES_OFTEN ),
    /// </code>
    ///
    /// No exclusivity — it is sent for every player, and marked <c>SPROP_CHANGES_OFTEN</c> because
    /// they all send it constantly. The old comment's "for the recorder alone in a POV one" was a
    /// guess written in the voice of a measurement.
    ///
    /// The cost was total silence: the qualified key never matched, <c>Flags</c> answered null for
    /// every player in every demo, and the activity state machine took its "nothing said" branch
    /// forever. Nobody crouched or jumped in the viewer, ever. A trace settles it — 119
    /// <c>DT_BasePlayer.m_fFlags</c> and not one occurrence of the name being looked for.
    ///
    /// <see cref="LifeState"/> already read from this table, with a comment saying why. Two
    /// accessors on the same entity disagreed about where a player's own state lives, which is what
    /// a constant is for.
    /// </remarks>
    internal const string BasePlayerTable = "DT_BasePlayer";

    /// <summary>Which soundscape this player is standing in, or <c>null</c> when unsent.</summary>
    /// <returns>The index into the client's soundscape list, or <c>null</c>.</returns>
    /// <remarks>
    /// **`m_audio.soundscapeIndex`, and it is deliberately player-exclusive on the wire.** The recv
    /// table is `RecvPropInt( RECVINFO( m_audio.soundscapeIndex ) )`
    /// (<c>c_baseplayer.cpp:212</c>), inside `DT_Local`, which reaches the wire through
    /// `SendPropDataTable( "localdata", 0, DT_LocalPlayerExclusive, SendProxy_SendLocalDataTable )`
    /// — and that proxy is one line, `pRecipients->SetOnly( objectID - 1 )`.
    ///
    /// So only the client who OWNS the entity is sent it. A point-of-view recording therefore
    /// carries the recorder's soundscape; a SourceTV recording owns no player and should carry
    /// nobody's. Null is the ordinary answer rather than a fault, and which demos actually carry it
    /// is measured by `SoundscapeWireProbe` rather than assumed from this reasoning (B173).
    ///
    /// **-1 is the engine's "no soundscape" and is passed through as a value.** `CEnvSoundscape`
    /// initialises `m_soundscapeIndex` to -1 (<c>soundscape.cpp:105</c>), so a player who has not
    /// entered one carries it — which is a different fact from the property never arriving, and
    /// collapsing the two would hide exactly the question this is being asked to answer.
    /// </remarks>
    public int? SoundscapeIndex() => Integer($"{LocalDataTable}.m_audio.soundscapeIndex");

    /// <summary>Where the current soundscape's positioned sounds are, one per slot.</summary>
    /// <param name="slot">0 to 7, the <c>position</c> a soundscape script names.</param>
    /// <returns>The position, or <c>null</c> when that slot was not sent.</returns>
    /// <remarks>
    /// **`NUM_AUDIO_LOCAL_SOUNDS` is 8** (<c>playernet_vars.h:16</c>), and each slot is sent as its
    /// own vector rather than as an array — eight separate `RecvPropVector` entries. A soundscape's
    /// `"position" "3"` means slot three of these, which is how one soundscape scatters its loops
    /// across a whole map: `Gorge.Inside` places seven copies of two machine hums at slots 0 to 6.
    ///
    /// `m_audio.localBits` says which slots are valid; a caller wanting that should read it rather
    /// than inferring from null, since an unsent slot and a slot deliberately at the origin are
    /// different things.
    /// </remarks>
    public (float X, float Y, float Z)? SoundscapePosition(int slot)
    {
        if (slot is < 0 or >= AudioLocalSounds)
        {
            return null;
        }

        return _properties.TryGetValue(LocalSoundKeys[slot], out PropertyValue position) &&
            position.Kind == PropertyValueKind.Vector
            ? position.AsVector
            : null;
    }

    /// <summary><c>NUM_AUDIO_LOCAL_SOUNDS</c>, <c>playernet_vars.h:16</c>.</summary>
    private const int AudioLocalSounds = 8;

    // Built once (B613): the host reads all eight slots of every animating entity, and formatting each key afresh
    // was most of a gigabyte of the f12 decode. A vector array, so its elements are bracketed, not dotted.
    private static readonly string[] LocalSoundKeys =
    [
        .. Enumerable.Range(0, AudioLocalSounds)
            .Select(slot => string.Create(CultureInfo.InvariantCulture, $"{LocalDataTable}.m_audio.localSound[{slot}]")),
    ];

    /// <summary>Which of the eight position slots carry a real value.</summary>
    /// <remarks><c>m_audio.localBits</c> — "if bits 0,1,2,3 are set then position 0,1,2,3 are valid/used".</remarks>
    public int? SoundscapePositionBits() => Integer($"{LocalDataTable}.m_audio.localBits");

    /// <summary>The <c>env_soundscape</c> that set this player's soundscape.</summary>
    /// <remarks><c>m_audio.entIndex</c> — "the entity setting the soundscape".</remarks>
    public int? SoundscapeEntity() => Integer($"{LocalDataTable}.m_audio.entIndex");

    /// <summary>The table a player's own private state arrives under.</summary>
    /// <remarks>
    /// Sent only to the client that IS this player, by `SendProxy_SendLocalDataTable`'s
    /// `SetOnly( objectID - 1 )`. Everything read through it is therefore present in a POV recording
    /// and absent from a SourceTV one.
    /// </remarks>
    private const string LocalDataTable = "DT_Local";

    /// <summary>The engine flag word, carrying the crouch and ground bits.</summary>
    private const string FlagsProperty = "m_fFlags";

    /// <summary>Where anything that can hold a weapon says which one it is holding.</summary>
    /// <remarks>
    /// <c>IMPLEMENT_SERVERCLASS_ST(CBaseCombatCharacter, DT_BaseCombatCharacter)</c>
    /// (<c>basecombatcharacter.cpp:196</c>), not one of the exclusive tables beside it — so it
    /// arrives for every combat character in the PVS rather than for the recorder alone.
    /// </remarks>
    private const string CombatCharacterTable = "DT_BaseCombatCharacter";

    /// <summary>The handle naming the weapon currently in hand.</summary>
    private const string ActiveWeaponProperty = "m_hActiveWeapon";

    /// <summary>TF2's own player table, for what only a TF2 player sends.</summary>
    private const string TfPlayerTable = "DT_TFPlayer";

    /// <summary>How deep in water the player is.</summary>
    /// <remarks>
    /// <c>SendPropInt( SENDINFO( m_nWaterLevel ), 2, SPROP_UNSIGNED )</c>,
    /// <c>tf_player.cpp:792</c> — two bits, so four levels, and Valve documents them in a comment at
    /// <c>player.cpp:1961</c>: 0 not in water, 1 feet, 2 waist, 3 eyes.
    ///
    /// **Sent on <c>DT_TFPlayer</c> rather than the local-player table**, deliberately and with a
    /// note saying why: "This will create a race condition will the local player, but the data will
    /// be the same so.....". <c>DT_BasePlayer</c> carries its own copy for the local player alone;
    /// this is the one that arrives for everybody.
    /// </remarks>
    private const string WaterLevelProperty = "m_nWaterLevel";

    /// <summary>0 alive, 1 dying, 2 dead; see LIFE_ALIVE in const.h.</summary>
    private const string LifeStateProperty = "m_lifeState";

    /// <summary>What the player is watching through; see OBS_MODE_NONE in shareddefs.h.</summary>
    private const string ObserverModeProperty = "m_iObserverMode";

    /// <summary>The entity's colour and alpha, as a packed <c>color32</c>.</summary>
    private const string RenderColorProperty = "m_clrRender";

    /// <summary>Which <c>kRenderFx_*</c> effect animates the alpha.</summary>
    private const string RenderFxProperty = "m_nRenderFX";

    /// <summary>Which <c>kRender*</c> blend mode the entity draws with.</summary>
    private const string RenderModeProperty = "m_nRenderMode";

    private const string EyeAnglesPitch = "m_angEyeAngles[0]";
    private const string EyeAnglesYaw = "m_angEyeAngles[1]";

    private long _sequence;

    // EconAttributes per list (Local, NetworkedForDemos), null until read or after a write under one.
    private readonly IReadOnlyList<EconAttributeValue>?[] _econ = new IReadOnlyList<EconAttributeValue>?[2];

    // Values and the sequence of each one's last write, in one bag a checkpoint can share most of (D217 step 3).
    private readonly PropertyBag _properties = new();

    // The path-shaped key `m_hMyWearables`' size arrived under, once seen.
    private string? _wearableLengthKey;

    internal EntityState(int entityIndex, int classId, int serialNumber, string? className)
    {
        EntityIndex = entityIndex;
        ClassId = classId;
        SerialNumber = serialNumber;
        ClassName = className;
    }

    /// <summary>Slot in the entity table.</summary>
    public int EntityIndex { get; }

    /// <summary>Networked class id.</summary>
    public int ClassId { get; }

    /// <summary>Distinguishes this occupant of the slot from the previous one.</summary>
    public int SerialNumber { get; }

    /// <summary>Whether its demo has <see cref="ObjectNumbers"/>' old numbers.</summary>
    internal bool HasOldObjectNumbers { get; init; }

    /// <summary>Its demo's number of `TF_COND_HEALTH_BUFF` (<see cref="ConditionNumbers"/>).</summary>
    internal int HealedCondition { get; init; } = ConditionNumbers.Healed;

    /// <summary>Whether in its demo roaming is 6 (<see cref="ObserverModes.AreOld"/>).</summary>
    internal bool HasOldObserverModes { get; init; }

    /// <summary>The class's name, or <c>null</c> when no schema resolved it.</summary>
    public string? ClassName
    {
        get => _className;
        internal set
        {
            _className = value;
            Version++;
        }
    }

    private string? _className;

    /// <summary>
    /// Moved by every write, forget, class rename and change of <see cref="IsVisible"/> or
    /// <see cref="OldNoInterpolationParity"/>, and by nothing else: one state at one version answers every read of its
    /// fields the same, so an answer remembered with it may be handed out again while it holds.
    /// </summary>
    internal long Version { get; private set; }

    /// <summary>
    /// Whether the entity is currently in the potentially-visible set.
    /// </summary>
    /// <remarks>
    /// Tracked separately from existence, because <c>Leave</c> and <c>Delete</c> are different
    /// messages meaning different things. An entity that leaves the visible set still exists and
    /// returns with a delta rather than a fresh enter, so its properties must survive — but a
    /// viewer must not draw it while it is gone.
    /// </remarks>
    public bool IsVisible
    {
        get => _isVisible;
        internal set
        {
            Version += _isVisible == value ? 0 : 1;
            _isVisible = value;
        }
    }

    private bool _isVisible = true;

    /// <summary>The atmosphere this entity describes, or null when it is not a fog controller.</summary>
    /// <remarks>
    /// **Null for every entity but one, and that is the point of asking through the state rather
    /// than by class name.** A demo may carry a controller whose <c>m_fog.enable</c> is zero — a map
    /// with fog switched off is a real case, not a missing one — so "no controller" and "a
    /// controller saying no fog" both arrive here as null and draw the same.
    ///
    /// The colour is packed as one 32-bit value, RGBA in the low bytes upward, because
    /// <c>colorPrimary</c> is a <c>color32</c> sent as <c>SendPropInt( …, 32, SPROP_UNSIGNED )</c>.
    /// </remarks>
    public SceneFog? Fog() => FogAt(FogControllerTable, "m_fog");

    /// <summary>The local player's 3D skybox fog, <c>m_skybox3d.fog</c>, or null when off or absent.</summary>
    /// <remarks>
    /// Sent in <c>DT_Local</c> (c_baseplayer.cpp:190–198), so only the recording's own player carries
    /// it; <c>CSkyboxView::Enable3dSkyboxFog</c> reads it (viewrender.cpp:4806). The same
    /// <c>fogparams_t</c> as a controller's, under a different path.
    /// </remarks>
    public SceneFog? SkyboxFog() => FogAt(LocalTable, "m_skybox3d.fog");

    /// <summary>A controller's whole <c>m_fog</c> (<c>c_env_fog_controller.cpp:18-37</c>), for the local player's fog.</summary>
    /// <returns>The fields as received; one never sent keeps <c>C_FogController</c>'s constructor value (<c>:42-48</c>).</returns>
    public FogParams ControllerFog() => FogParamsAt(ControllerFogKeys, unsentMaxDensity: 1f);

    /// <summary>The local player's whole <c>m_skybox3d.fog</c>, which the 3D sky reads as it stands.</summary>
    /// <returns>
    /// The fields as received. An unsent <c>maxdensity</c> is 0: <c>fogparams_t</c> has no constructor
    /// (<c>playernet_vars.h:20-48</c>) and the client entity is zeroed; only <c>C_FogController</c> sets 1
    /// (<c>c_env_fog_controller.cpp:46</c>).
    /// </returns>
    public FogParams SkyboxFogParams() => FogParamsAt(SkyboxFogKeys, unsentMaxDensity: 0f);

    /// <summary>
    /// The local player's `m_skybox3d.area` (`playerlocaldata.cpp:64`, 8 bits unsigned), 255 on a map with no 3D sky
    /// (`:243`); unsent it is 0, as the zeroed entity holds it.
    /// </summary>
    /// <returns>The area.</returns>
    public int Skybox3dArea() => Integer($"{LocalTable}.m_skybox3d.area") ?? 0;

    /// <summary>The local player's area and portal bits (B1214), one not sent 0; or null when none was ever sent him.</summary>
    /// <returns>The state.</returns>
    public AreaState? AreaState()
    {
        bool sent = false;
        AreaState state = Scene.AreaState.Of(at => Byte(AreaBitKeys[at]), at => Byte(AreaPortalBitKeys[at]));

        return sent ? state : null;

        int Byte(string key)
        {
            int? value = Integer(key);
            sent |= value is not null;

            return value ?? 0;
        }
    }

    /// <summary>The elements of a `SendPropArray3`, a table named as the array with a property for each: `m_chAreaBits.000`.</summary>
    private static string[] ElementKeys(string array, int count)
    {
        string[] keys = new string[count];

        for (int at = 0; at < count; at++)
        {
            keys[at] = array + "." + at.ToString("000", System.Globalization.CultureInfo.InvariantCulture);
        }

        return keys;
    }

    private static readonly string[] AreaBitKeys = ElementKeys("m_chAreaBits", Scene.AreaState.AreaBytes);
    private static readonly string[] AreaPortalBitKeys = ElementKeys("m_chAreaPortalBits", Scene.AreaState.PortalBytes);

    /// <summary>`fogparams_t`'s fields as <see cref="FogParamsAt"/> reads them, their keys built once: every frame reads both.</summary>
    private static string[] FogKeys(string path) =>
    [
        $"{path}.dirPrimary", $"{path}.colorPrimary", $"{path}.colorSecondary", $"{path}.colorPrimaryLerpTo",
        $"{path}.colorSecondaryLerpTo", $"{path}.start", $"{path}.end", $"{path}.farz", $"{path}.maxdensity",
        $"{path}.startLerpTo", $"{path}.endLerpTo", $"{path}.lerptime", $"{path}.duration", $"{path}.enable",
        $"{path}.blend", $"{path}.radial",
    ];

    private static readonly string[] ControllerFogKeys = FogKeys($"{FogControllerTable}.m_fog");
    private static readonly string[] SkyboxFogKeys = FogKeys($"{LocalTable}.m_skybox3d.fog");

    private FogParams FogParamsAt(string[] keys, float unsentMaxDensity)
    {
        uint Colour(int field) => (uint)(Integer(keys[field]) ?? 0);
        float Float(int field) => Number(keys[field]) ?? 0f;

        return new FogParams(
            Vector(keys[0]) ?? default,
            Colour(1),
            Colour(2),
            Colour(3),
            Colour(4),
            Float(5),
            Float(6),
            Float(7),
            Number(keys[8]) ?? unsentMaxDensity,
            Float(9),
            Float(10),
            Float(11),
            Float(12),
            Integer(keys[13]) is not (null or 0),
            Integer(keys[14]) is not (null or 0),
            Integer(keys[15]) is not (null or 0));
    }

    /// <summary>The handle of the fog controller this player views through, <c>m_PlayerFog.m_hCtrl</c>.</summary>
    /// <remarks>DT_Local (c_baseplayer.cpp:201); null on every entity but the recording's own player.</remarks>
    public int? FogControllerHandle() => Integer($"{LocalTable}.m_PlayerFog.m_hCtrl");

    /// <summary>`m_hGroundEntity`, raw, from `DT_LocalPlayerExclusive` (player.cpp:8117-8138); resolve it for `GetGroundEntity()`.</summary>
    public int? GroundEntityHandle() => Integer("DT_LocalPlayerExclusive.m_hGroundEntity");

    /// <summary><c>DT_Local</c>, the local player's private table.</summary>
    private const string LocalTable = "DT_Local";

    /// <summary>One <c>fogparams_t</c> as sent under <paramref name="table"/>.<paramref name="path"/>.</summary>
    /// <remarks>
    /// The field names are the controller's own, checked against <c>fogcontroller.cpp</c> by
    /// FogControllerConformanceTests, with its <c>m_fog</c> swapped for <paramref name="path"/>.
    /// </remarks>
    private SceneFog? FogAt(string table, string path)
    {
        string Key(string controllerName) => $"{table}.{path}{controllerName["m_fog".Length..]}";

        if (Integer(Key(FogEnableProperty)) is not 1 ||
            Number(Key(FogStartProperty)) is not { } start ||
            Number(Key(FogEndProperty)) is not { } end ||
            Integer(Key(FogColourProperty)) is not { } packed)
        {
            return null;
        }

        // An end at or before the start is drawn as the engine draws it: `EnableWorldFog` sets any range, and shaderapi's
        // `SetPixelShaderFogParams` takes one over the range, or 1 for an empty one (FogConstants, finding 118).
        return new SceneFog(
            start,
            end,
            FogParams.Scaled((uint)packed, 0),
            FogParams.Scaled((uint)packed, 1),
            FogParams.Scaled((uint)packed, 2),

            // **Absent means 1, not 0.** maxdensity caps the fog; a controller that does not send
            // it wants no cap, and defaulting to zero would switch fog off entirely while
            // reporting that it is on. The host's sky reads 0 instead (SkyboxFogParams).
            Number(Key(FogMaxDensityProperty)) ?? 1f,

            // Absent before the field existed — the 2007 table has no `m_fog.radial` — and absent
            // means the range fog every era before it drew.
            Integer(Key(FogRadialProperty)) is 1);
    }

    /// <summary>Every property this entity has ever been sent, keyed <c>Table.Name</c>.</summary>
    public IReadOnlyDictionary<string, PropertyValue> Properties => _properties;

    /// <summary>The econ attributes this entity carries in one of its two networked lists.</summary>
    /// <param name="list">Which list — local overrides, or the networked-for-demos fallback.</param>
    /// <returns>The attributes, in element order. Empty when the entity carries none.</returns>
    /// <remarks>
    /// **Read from PATH-shaped keys, because the flat <c>Table.Prop</c> key is lossy for exactly
    /// this data** (B234). Every element of <c>m_Attributes</c> references the same
    /// <c>DT_ScriptCreatedAttribute</c>, so twenty elements share one flat name and the two lists
    /// share it too. Properties under a repeated sub-table are therefore stored under their dotted
    /// path — <c>…m_AttributeList.m_Attributes.001.m_iRawValue32</c> — and this walks them.
    ///
    /// **The length prop is honoured per group.** <c>SendPropUtlVectorDataTable</c> networks the
    /// vector's size through <c>lengthproxy.lengthprop20</c>, and the engine resizes to it before
    /// reading elements — an element at or past the length is a stale slot from before the vector
    /// shrank, and reporting it would resurrect a removed attribute.
    ///
    /// **Two value spellings, one field.** Modern demos send the float's raw bits as an int under
    /// <c>m_iRawValue32</c> (<c>SENDINFO_NAME(m_flValue, m_iRawValue32)</c>); era demos send a
    /// genuine float under <c>m_flValue</c> (*"for demo compatibility only"*,
    /// <c>econ_item_view.cpp:74</c>).
    /// </remarks>
    public IReadOnlyList<EconAttributeValue> EconAttributes(EconAttributeList list)
    {
        // Cached until a key under either list is written, or the state is forgotten: the item read
        // asks for every carried item's list on every packet, and walking every property each time
        // was 22 of z1800's 50 profiled seconds.
        int slot = list == EconAttributeList.Local ? 0 : 1;

        return _econ[slot] ??= ReadEconAttributes(list);
    }

    private List<EconAttributeValue> ReadEconAttributes(EconAttributeList list)
    {
        // Matched as a whole path component, so `m_AttributeList` cannot match inside `…ForDemos`.
        string marker = list == EconAttributeList.Local
            ? "m_AttributeList.m_Attributes"
            : "m_NetworkedDynamicAttributesForDemos.m_Attributes";

        // Group by everything before the ordinal, so a player's own list and a carried item's list
        // — both legitimately named `m_AttributeList` — stay separate vectors with separate lengths.
        Dictionary<string, SortedDictionary<int, (int? Definition, int? Bits)>> groups = [];
        Dictionary<string, int> lengths = [];

        // **Looked up by span, so a key is cut into a group string only the first time its group is seen** (B407) — this
        // read allocated 16 GB of strings in one f12 load.
        Dictionary<string, SortedDictionary<int, (int? Definition, int? Bits)>>.AlternateLookup<ReadOnlySpan<char>> groupsBySpan =
            groups.GetAlternateLookup<ReadOnlySpan<char>>();
        Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> lengthsBySpan = lengths.GetAlternateLookup<ReadOnlySpan<char>>();

        foreach ((string key, PropertyValue value) in _properties)
        {
            // Stryker disable once : a mutant that empties the guard body leaves 'tail'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (PathTail(key, marker) is not { } tail)
            {
                continue;
            }

            // The group is the key before the marker and its separating dot — empty for a marker at the start.
            int start = tail - marker.Length - 1;
            ReadOnlySpan<char> group = key.AsSpan(0, Math.Max(0, start - 1));
            ReadOnlySpan<char> rest = key.AsSpan(tail);

            if (rest.StartsWith("lengthproxy.", StringComparison.Ordinal))
            {
                lengthsBySpan[group] = (int)value.AsInt;
                continue;
            }

            int dot = rest.IndexOf('.');

            // Stryker disable all : the guard condition spans several lines, so a mutant that
            // empties the guard body leaves 'element' unassigned at its use below (CS0165), and
            // Safe Mode then drops every mutation in this method — B410.
            if (dot <= 0 ||
                !int.TryParse(rest[..dot], NumberStyles.None, CultureInfo.InvariantCulture,
                    out int element))
            {
                continue;
            }

            // Stryker restore all

            ReadOnlySpan<char> property = rest[(dot + 1)..];

            if (!groupsBySpan.TryGetValue(
                group, out SortedDictionary<int, (int? Definition, int? Bits)>? elements))
            {
                elements = [];
                groupsBySpan[group] = elements;
            }

            (int? definition, int? held) = elements.TryGetValue(
                element, out (int? Definition, int? Bits) existing) ? existing : (null, null);

            if (property.SequenceEqual("m_iAttributeDefinitionIndex"))
            {
                definition = (int)value.AsInt;
            }
            else if (property.SequenceEqual("m_iRawValue32"))
            {
                held = unchecked((int)value.AsInt);
            }
            else if (property.SequenceEqual("m_flValue"))
            {
                // The era spelling is a genuine float; the union it fills is the same 32 bits.
                held = BitConverter.SingleToInt32Bits(value.AsFloat);
            }

            elements[element] = (definition, held);
        }

        List<EconAttributeValue> found = [];

        foreach ((string group, SortedDictionary<int, (int? Definition, int? Bits)> elements)
            in groups)
        {
            int? length = lengths.TryGetValue(group, out int declared) ? declared : null;

            foreach ((int element, (int? definition, int? bits)) in elements)
            {
                // `element >= length` is a LIFTED comparison: with no length ever declared it is
                // false and the element is kept, which is the defensive reading — a vector whose
                // size never arrived is reported whole rather than empty.
                // Stryker disable once : a mutant that empties the guard body leaves 'index' and
                // 'raw' unassigned (CS0165), and Safe Mode then drops every mutation in this
                // method — B410.
                if (element >= length || definition is not { } index || bits is not { } raw)
                {
                    continue;
                }

                found.Add(new EconAttributeValue(index, raw));
            }
        }

        return found;
    }

    /// <summary>Where a path-shaped key continues after a whole <paramref name="segment"/> component, or null when it has none.</summary>
    /// <param name="key">A state key, components joined by dots.</param>
    /// <param name="segment">The component to find — matched whole, at the start or after a dot, and followed by a dot.</param>
    /// <returns>The index just past <c>segment.</c> at its first such occurrence.</returns>
    /// <remarks>What <c>("." + key).IndexOf("." + segment + ".")</c> found, without building either string (B407).</remarks>
    private static int? PathTail(string key, string segment)
    {
        for (int from = 0; ;)
        {
            int at = key.IndexOf(segment, from, StringComparison.Ordinal);

            if (at < 0)
            {
                return null;
            }

            int end = at + segment.Length;

            if ((at == 0 || key[at - 1] == '.') && end < key.Length && key[end] == '.')
            {
                return end + 1;
            }

            from = at + 1;
        }
    }

    /// <summary>The animation layers this entity is playing, from <c>m_AnimOverlay</c>.</summary>
    /// <returns>Its layers in <c>m_nOrder</c>, or empty.</returns>
    /// <remarks>
    /// **A player has none of these and that is not a gap** — <c>tf_player.cpp:774</c> excludes
    /// <c>overlay_vars</c> from the player's send table, so a player's layers arrive as
    /// <c>CTEPlayerAnimEvent</c> temp entities instead (B282). What DOES send them is every other
    /// animating entity: measured on <c>z1800.dem</c>, sentries carry two, three and four layers,
    /// and teleporters, dispensers, sappers and taunt props carry them too.
    ///
    /// **Read from PATH-shaped keys**, for the same reason <see cref="EconAttributes"/> is: fifteen
    /// elements share one flat name, so a value keyed by <c>Table.Prop</c> would be whichever
    /// element arrived last. The vector's own <c>lengthproxy</c> bounds it — an element at or past
    /// the length is a stale slot from before the vector shrank.
    ///
    /// **<c>m_nOrder</c> is the layer's position and its identity.** <c>AccumulateLayers</c> sorts
    /// by it and skips anything at or past <c>MAX_OVERLAYS</c>
    /// (<c>c_baseanimatingoverlay.cpp:307</c>), which is how the engine marks a slot unused — so an
    /// order of fifteen is not layer fifteen, it is no layer at all. Two elements claiming one order: the lower wins
    /// (<see cref="SceneAnimationLayers.Accumulated"/>, B876).
    /// </remarks>
    public IReadOnlyList<SceneAnimationLayer> AnimationLayers() => SceneAnimationLayers.Accumulated(AnimationLayerElements());

    /// <summary>The <c>m_AnimOverlay</c> vector element by element, unused ones included (B876).</summary>
    /// <returns>One per element below the vector's length — or, with no length stated, up to the highest element sent.</returns>
    /// <remarks>
    /// **Element by element because the engine's interpolation is**: one `CInterpolatedVar` per element
    /// (<c>c_baseanimatingoverlay.cpp:103-108</c>), kept whatever the element's order. A field never sent is the
    /// constructor's zero (`C_AnimationLayer::Reset`, `client/animationlayer.h:64-76`) — except the order, which that
    /// constructor leaves unset; read here as `MAX_OVERLAYS`, unused, the value the engine's own note says new layers'
    /// histories should hold (<c>c_baseanimatingoverlay.cpp:109</c>).
    /// </remarks>
    public IReadOnlyList<SceneAnimationLayer> AnimationLayerElements()
    {
        SortedDictionary<int, (int? Sequence, float? Cycle, float? Weight, int? Order, float? PrevCycle)> slots = [];

        int? length = null;

        foreach ((string key, PropertyValue value) in _properties.Matching(OverlayKeys))
        {
            // **Matched in place, never cut into new strings** (B407): this runs for every property of every animating entity
            // on every call, and the concatenation and slices it used to make were 98 GB of garbage in one f12 load.
            // Stryker disable once : a mutant that empties the guard body leaves 'tail'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (PathTail(key, "m_AnimOverlay") is not { } tail)
            {
                continue;
            }

            ReadOnlySpan<char> rest = key.AsSpan(tail);

            if (rest.StartsWith("lengthproxy.", StringComparison.Ordinal))
            {
                length = (int)value.AsInt;
                continue;
            }

            int dot = rest.IndexOf('.');

            // Stryker disable all : the guard condition spans two lines, so a mutant that empties
            // the guard body leaves 'element' unassigned at its use below (CS0165), and Safe Mode
            // then drops every mutation in this method — B410.
            if (dot <= 0 ||
                !int.TryParse(rest[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out int element))
            {
                continue;
            }

            // Stryker restore all

            (int? sequence, float? cycle, float? weight, int? order, float? prevCycle) =
                slots.TryGetValue(
                    element, out (int? Sequence, float? Cycle, float? Weight, int? Order, float? PrevCycle) held)
                    ? held
                    : (null, null, null, null, null);

            ReadOnlySpan<char> field = rest[(dot + 1)..];

            if (field.SequenceEqual("m_nSequence"))
            {
                sequence = (int)value.AsInt;
            }
            else if (field.SequenceEqual("m_flCycle"))
            {
                cycle = value.AsFloat;
            }
            else if (field.SequenceEqual("m_flWeight"))
            {
                weight = value.AsFloat;
            }
            else if (field.SequenceEqual("m_nOrder"))
            {
                order = (int)value.AsInt;
            }
            else if (field.SequenceEqual("m_flPrevCycle"))
            {
                prevCycle = value.AsFloat;
            }

            slots[element] = (sequence, cycle, weight, order, prevCycle);
        }

        // The lifted comparison, as in EconAttributes: with no length declared every element sent is kept, which is the
        // defensive reading; past the length an element is a stale slot from before the vector shrank.
        int count = length ?? (slots.Count > 0 ? slots.Keys.Max() + 1 : 0);
        count = Math.Clamp(count, 0, SceneAnimationLayers.MaximumOverlays);

        if (count == 0)
        {
            return [];
        }

        SceneAnimationLayer[] elements = new SceneAnimationLayer[count];

        for (int element = 0; element < count; element++)
        {
            (int? sequence, float? cycle, float? weight, int? order, float? prevCycle) =
                slots.GetValueOrDefault(element);

            elements[element] = new SceneAnimationLayer(
                order ?? SceneAnimationLayers.MaximumOverlays,
                sequence ?? 0,
                cycle ?? 0f,
                weight ?? 0f,
                element,
                prevCycle ?? 0f);
        }

        return elements;
    }

    /// <summary>Which bone controllers and overlay-layer fields one update carried (B876 review 1, B885).</summary>
    /// <param name="entity">The update as the decoder read it.</param>
    /// <returns>Everything for an <c>Enter</c>, which decodes from a baseline; otherwise the properties the delta named.</returns>
    /// <remarks>
    /// **The decoder's own list, not a compare of two states** (B243): a delta names each property it carries, a re-sent
    /// equal value included, and the unpack writes exactly those over `PreDataUpdate`'s restore
    /// (`c_baseentity.cpp:2164-2167`). An `Enter` forgets and applies a baseline first (<see cref="EntityStateTable"/>), so
    /// every field is written.
    /// </remarks>
    public static AnimationSent AnimationSentBy(DecodedEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);

        return entity.UpdateType == EntityUpdateType.Enter ? AnimationSent.Everything : AnimationSentBy(entity.Properties);
    }

    /// <summary>Which of the fields <see cref="AnimationSent"/> tracks a list of received properties names.</summary>
    /// <param name="properties">What the unpack wrote: a delta's wire, or a re-entry's baseline overlaid by its wire
    /// (<see cref="EntityStateTable.Received"/>), since a kept object takes only what its buffers name
    /// (`CL_CopyNewEntity`, `0x180088f40`; `RecvTable_Decode`, `0x18018b740`).</param>
    /// <returns>The fields named.</returns>
    public static AnimationSent AnimationSentBy(IReadOnlyList<DecodedProperty> properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        AnimationSent sent = default;

        if (properties is DecodedProperties decoded)
        {
            for (int index = 0; index < decoded.Count; index++)
            {
                sent = NoteSent(decoded.KeyAt(index), sent);
            }
        }
        else
        {
            foreach (DecodedProperty property in properties)
            {
                sent = NoteSent(PropertyKeys.Of(property.Definition), sent);
            }
        }

        return sent;
    }

    /// <summary>`m_flAnimTime`'s key: carried means its receive proxy ran (B876 review 2).</summary>
    internal const string AnimTimeKey = $"{AnimTimeTable}.{AnimTimeProperty}";

    /// <summary>`m_flSimulationTime`'s key.</summary>
    internal const string SimulationTimeKey = $"{BaseEntityTable}.{SimulationTimeProperty}";

    /// <summary>The same of a rotating brush, which leaves the base's out and sends its own (`bmodels.cpp:590`, `:597`), B1089.</summary>
    internal const string RotatingSimulationTimeKey = $"DT_FuncRotating.{SimulationTimeProperty}";

    /// <summary>`m_iNextMeleeCrit`'s key (`DT_TFPlayerShared`, `tf_player_shared.cpp:380`).</summary>
    internal const string NextMeleeCritKey = "DT_TFPlayerShared.m_iNextMeleeCrit";

    /// <summary>`m_iConsecutiveShots`' key (`DT_TFWeaponBase`, `tf_weaponbase.cpp:209`).</summary>
    internal const string ConsecutiveShotsKey = "DT_TFWeaponBase.m_iConsecutiveShots";

    /// <summary>`m_flCycle`'s key.</summary>
    private const string CycleKey = $"{ServerAnimationTable}.{CycleProperty}";

    /// <summary>Marks one carried key if it is an animation-latched field or the animation time.</summary>
    private static AnimationSent NoteSent(string key, AnimationSent sent)
    {
        if (IndexOfController(key) is { } input)
        {
            return input < SceneMath.MaxStudioBoneControllers ? sent with { Controllers = sent.Controllers | (1 << input) } : sent;
        }

        if (IndexOfPoseParameter(key) is { } parameter)
        {
            return parameter < SceneMath.MaxStudioPoseParameters
                ? sent with { PoseParameters = sent.PoseParameters | (1 << parameter) }
                : sent;
        }

        if (key.Equals(CycleKey, StringComparison.Ordinal))
        {
            return sent with { Cycle = true };
        }

        if (key.Equals(AnimTimeKey, StringComparison.Ordinal))
        {
            return sent with { AnimationTime = true };
        }

        if (key.Equals(NewSequenceParityKey, StringComparison.Ordinal))
        {
            return sent with { NewSequenceParity = true };
        }

        if (key.Equals(ResetEventsParityKey, StringComparison.Ordinal))
        {
            return sent with { ResetEventsParity = true };
        }

        if (key.Equals($"{AnimatingTable}.{PlaybackRateProperty}", StringComparison.Ordinal))
        {
            return sent with { PlaybackRate = true };
        }

        if (key.Equals(NextMeleeCritKey, StringComparison.Ordinal))
        {
            return sent with { NextMeleeCrit = true };
        }

        if (key.Equals(ConsecutiveShotsKey, StringComparison.Ordinal))
        {
            return sent with { ConsecutiveShots = true };
        }

        switch (key)
        {
            case "DT_WeaponMinigun.m_iWeaponState" or "DT_WeaponFlameThrower.m_iWeaponState":
                return sent with { WeaponState = true };
            case "DT_WeaponMinigun.m_bCritShot" or "DT_WeaponFlameThrower.m_bCritFire":
                return sent with { WeaponCrit = true };
            case "DT_WeaponFlameThrower.m_bHitTarget":
                return sent with { HitTarget = true };
            case "DT_LocalFlameThrower.m_bHasHalloweenSpell":
                return sent with { HalloweenSpell = true };
            case ClientDispenser.HealingArray:
                return sent with { HealingTargets = true };
            case "DT_WeaponCompoundBow.m_bArrowAlight" or "DT_ParticleCannon.m_iChargeEffect":
                return sent with { HeldEffect = true };
            case "DT_ParticleCannon.m_flChargeBeginTime" or "DT_WeaponFlareGun.m_flChargeBeginTime":
                return sent with { ChargeBegan = true };
            default:
                break;
        }

        if (key.Equals(AllowMoveDuringTauntKey, StringComparison.Ordinal))
        {
            return sent with { AllowMoveDuringTaunt = true };
        }

        if (key.Equals($"{AnimatingTable}.{BodyProperty}", StringComparison.Ordinal))
        {
            return sent with { Body = true };
        }

        // A view model's table is its own (`BEGIN_NETWORK_TABLE_NOBASE`), so its number has another name (B1070).
        if (key.Equals($"{AnimatingTable}.{SequenceProperty}", StringComparison.Ordinal) ||
            key.Equals($"{ViewModelTable}.{SequenceProperty}", StringComparison.Ordinal))
        {
            return sent with { Sequence = true };
        }

        // Either table `Effects()` reads: a viewmodel declares its own copy.
        if (key.Equals($"{BaseEntityTable}.{EffectsProperty}", StringComparison.Ordinal) ||
            key.Equals($"{ViewModelTable}.{EffectsProperty}", StringComparison.Ordinal))
        {
            return sent with { Effects = true };
        }

        if (PathTail(key, "m_AnimOverlay") is not { } tail)
        {
            return sent;
        }

        ReadOnlySpan<char> rest = key.AsSpan(tail);
        int dot = rest.IndexOf('.');

        if (dot <= 0 ||
            !int.TryParse(rest[..dot], NumberStyles.None, CultureInfo.InvariantCulture, out int element) ||
            element >= SceneAnimationLayers.MaximumOverlays ||
            LayerField(rest[(dot + 1)..]) is not { } field)
        {
            return sent;
        }

        return sent with { Layers = sent.Layers | (UInt128.One << ((element * AnimationSent.LayerFields) + field)) };
    }

    /// <summary>A layer field's position in <see cref="AnimationSent"/>: sequence, cycle, prev cycle, weight, order.</summary>
    private static int? LayerField(ReadOnlySpan<char> field)
    {
        if (field.SequenceEqual("m_nSequence"))
        {
            return 0;
        }

        if (field.SequenceEqual("m_flCycle"))
        {
            return 1;
        }

        if (field.SequenceEqual("m_flPrevCycle"))
        {
            return 2;
        }

        if (field.SequenceEqual("m_flWeight"))
        {
            return 3;
        }

        return field.SequenceEqual("m_nOrder") ? 4 : null;
    }

    /// <summary>The sub-table an animating entity's pose parameters arrive under.</summary>
    public const string PoseParameterTable = "m_flPoseParameter";

    // **The keys each pattern scan can match**, found once per key map (`PropertyBag.Matching`), so a scan reads those
    // and not the whole bag; each scan keeps its own test inside the loop, so the filter only skips keys it would skip.
    private static readonly PropertyBag.KeyFilter PoseParameterKeys = new(key => IndexOfPoseParameter(key) is not null);

    private static readonly PropertyBag.KeyFilter ControllerKeys = new(key => IndexOfController(key) is not null);

    private static readonly PropertyBag.KeyFilter OverlayKeys = new(key => PathTail(key, "m_AnimOverlay") is not null);

    private static readonly PropertyBag.KeyFilter AnglesKeys = new(key => key.EndsWith($".{AnglesProperty}", StringComparison.Ordinal));

    private static readonly PropertyBag.KeyFilter SplitAnglesKeys = new(key => key.Contains($".{AnglesProperty}[", StringComparison.Ordinal));

    /// <summary>Every pose parameter this entity sent, normalised, in the model's own order.</summary>
    /// <returns>Empty when the entity sends none, which is what a player does.</returns>
    /// <remarks>
    /// **<c>CBaseAnimating</c> networks all 24** (<c>server/baseanimating.cpp:243</c>):
    /// <c>SendPropArray3( SENDINFO_ARRAY3(m_flPoseParameter), SendPropFloat( …,
    /// ANIMATION_POSEPARAMETER_BITS, 0, 0.0f, 1.0f ) )</c> — so the wire value is NORMALISED to
    /// 0..1 and is stored that way, which is the range the blend grid wants
    /// (<c>C_BaseAnimating::GetPoseParameters</c>, <c>c_baseanimating.cpp:1401</c>).
    ///
    /// **Empty for a player, and that is the send table's doing rather than a special case here.**
    /// <c>tf_player.cpp:769</c> is <c>SendPropExclude( "DT_BaseAnimating", "m_flPoseParameter" )</c>,
    /// so a player's flattened class carries none of the elements at all and the client computes
    /// them in <c>CBasePlayerAnimState</c> instead. Returning 24 zeroes would be indistinguishable
    /// from a real entity aimed at the bottom of every range, and would override that computation.
    ///
    /// **The length follows the highest index SENT, not the number of keys present.** A delta names
    /// only what changed, so an entity can reach us having sent element 3 and not element 1 —
    /// packing the present ones would hand element 3's value to the blend grid under element 1's
    /// name. The engine's array is a fixed 24 with every unsent slot holding its last value; an
    /// unsent slot here reads as zero, which is what the engine leaves an unset parameter at
    /// (<c>c_baseanimating.cpp:1134</c>, <c>SetPoseParameter( hdr, i, 0.0 )</c> on a new model).
    /// </remarks>
    public IReadOnlyList<float> PoseParameters()
    {
        int highest = -1;

        foreach ((string key, PropertyValue value) in _properties.Matching(PoseParameterKeys))
        {
            if (IndexOfPoseParameter(key) is { } index && value.Kind == PropertyValueKind.Float)
            {
                highest = Math.Max(highest, index);
            }
        }

        if (highest < 0)
        {
            return [];
        }

        float[] values = new float[highest + 1];

        foreach ((string key, PropertyValue value) in _properties.Matching(PoseParameterKeys))
        {
            if (IndexOfPoseParameter(key) is { } index && value.Kind == PropertyValueKind.Float)
            {
                values[index] = value.AsFloat;
            }
        }

        return values;
    }

    /// <summary>Which element of the pose parameter array a property key names, if any.</summary>
    /// <remarks>
    /// Keys are the demo's own: the array is a sub-table named <c>m_flPoseParameter</c> whose
    /// children are <c>000</c> through <c>023</c>. Matched with a suffix test rather than a prefix
    /// one because the table can arrive qualified or bare depending on where it was declared, and
    /// the ordinal is the part that identifies it either way.
    /// </remarks>
    private static int? IndexOfPoseParameter(string key)
    {
        const int OrdinalLength = 3;

        if (key.Length < PoseParameterTable.Length + 1 + OrdinalLength)
        {
            return null;
        }

        int dot = key.Length - OrdinalLength - 1;

        if (key[dot] != '.' ||
            !key.AsSpan(0, dot).EndsWith(PoseParameterTable, StringComparison.Ordinal))
        {
            return null;
        }

        return int.TryParse(
            key.AsSpan(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            ? index
            : null;
    }

    /// <summary>The property an entity's bone controller values arrive under.</summary>
    /// <remarks>
    /// <c>SendPropArray3( SENDINFO_ARRAY3(m_flEncodedController), SendPropFloat( …, 11,
    /// SPROP_ROUNDDOWN, 0.0f, 1.0f ) )</c> (<c>baseanimating.cpp:248</c>) — eleven bits each over
    /// nought to one, so the decoded value is ALREADY the normalised input <c>CalcBoneAdj</c>
    /// wants and needs no rescaling.
    /// </remarks>
    private const string EncodedControllerProperty = "m_flEncodedController";

    /// <summary>This entity's bone controller values, normalised, by input index.</summary>
    /// <returns>One value per input the demo mentioned, or empty.</returns>
    /// <remarks>
    /// **Networked, and therefore recoverable from a demo** — which is worth saying because most of
    /// what drives a player's animation is not (see <c>tf_player.cpp:774</c>). `CalcBoneAdj`
    /// (<c>bone_setup.cpp:2462</c>) reads these to bend individual bones: a sentry's barrel, a
    /// door's hinge, anything a model author wired to a controller rather than to an animation.
    ///
    /// **Indexed by INPUT, not by controller.** A controller names which input drives it through
    /// <c>inputfield</c>, and the model's controller list is not in input order — so this returns
    /// the raw input array and the model decides which entry it reads.
    /// </remarks>
    public IReadOnlyList<float> BoneControllers()
    {
        int highest = -1;

        foreach ((string key, PropertyValue value) in _properties.Matching(ControllerKeys))
        {
            if (IndexOfController(key) is { } index && value.Kind == PropertyValueKind.Float)
            {
                highest = Math.Max(highest, index);
            }
        }

        if (highest < 0)
        {
            return [];
        }

        float[] values = new float[highest + 1];

        foreach ((string key, PropertyValue value) in _properties.Matching(ControllerKeys))
        {
            if (IndexOfController(key) is { } index && value.Kind == PropertyValueKind.Float)
            {
                values[index] = value.AsFloat;
            }
        }

        return values;
    }

    /// <summary>The input index a controller key names, or null when it is not one.</summary>
    /// <param name="key">The flat property name.</param>
    /// <returns>The index, or null.</returns>
    private static int? IndexOfController(string key)
    {
        const int OrdinalLength = 3;

        if (key.Length < EncodedControllerProperty.Length + 1 + OrdinalLength)
        {
            return null;
        }

        int dot = key.Length - OrdinalLength - 1;

        if (key[dot] != '.' ||
            !key.AsSpan(0, dot).EndsWith(EncodedControllerProperty, StringComparison.Ordinal))
        {
            return null;
        }

        return int.TryParse(
            key.AsSpan(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
            ? index
            : null;
    }

    /// <summary>Where the offset in <c>m_flSimulationTime</c> is measured from.</summary>
    /// <param name="tick">The tick the packet carrying it was sent on.</param>
    /// <param name="entityIndex">The entity's slot, which shifts the base.</param>
    /// <returns>The tick the eight-bit offset counts up from.</returns>
    /// <remarks>
    /// **<c>CGlobalVarsBase::GetNetworkBase</c>, <c>public/globalvars_base.h:95</c>:**
    ///
    /// <code>
    /// int nEntityMod = nEntity % nTimestampRandomizeWindow;          // 32
    /// int nBaseTick  = nTimestampNetworkingBase *                    // 100
    ///                  (int)( ( nTick - nEntityMod ) / nTimestampNetworkingBase );
    /// </code>
    ///
    /// **The entity index is in there on purpose**, and Valve's comment beside the field says why:
    /// it "prevents them from getting lockstepped", so that every entity's eight-bit offset does not
    /// wrap on the same tick. A version using a plain <c>tick / 100</c> agrees for entity 0 and for
    /// every entity most of the time — it goes wrong only within <c>entindex % 32</c> ticks of a
    /// hundred-tick boundary, and then by a whole base.
    /// </remarks>
    public static int NetworkBase(int tick, int entityIndex)
    {
        const int TimestampNetworkingBase = 100;
        const int TimestampRandomizeWindow = 32;

        return TimestampNetworkingBase
            * ((tick - (entityIndex % TimestampRandomizeWindow)) / TimestampNetworkingBase);
    }

    /// <summary>Converts this packet's simulation-time offset into a tick and stores it.</summary>
    /// <param name="tick">The tick the packet carrying the value was sent on.</param>
    /// <remarks>
    /// **<c>m_flSimulationTime</c> is not a time and cannot be read as one.** It is sent as eight
    /// unsigned bits with <c>SPROP_ENCODED_AGAINST_TICKCOUNT</c>
    /// (<c>server/baseentity.cpp:265</c>), holding an offset from
    /// <see cref="NetworkBase(int, int)"/> — so its meaning depends on the tick it arrived on, and
    /// a decoder that stores the raw number has stored a number about nothing.
    ///
    /// This is <c>RecvProxy_SimulationTime</c> (<c>client/c_baseentity.cpp:344</c>):
    ///
    /// <code>
    /// t = tickbase + addt;
    /// while (t &lt; gpGlobals->tickcount - 127) t += 256;
    /// while (t > gpGlobals->tickcount + 127) t -= 256;
    /// pEntity->m_flSimulationTime = ( t * TICK_INTERVAL );
    /// </code>
    ///
    /// **The re-centring is what makes eight bits able to name a tick**, and it is not defensive:
    /// the offset wraps every 256 ticks, so without it a value sent just across a base boundary
    /// decodes 256 ticks — nearly four seconds — away from where it belongs.
    ///
    /// Stored in TICKS rather than seconds because that is what this project indexes keyframes by;
    /// the engine's final multiply by <c>TICK_INTERVAL</c> is for a caller that wants a time.
    ///
    /// **Converted AT RECEIPT and stored, never recomputed later**, which is the whole reason this
    /// is a method that writes rather than a property that reads. The offset only means something
    /// against the tick of the packet that carried it, and this decoder RETAINS properties across
    /// packets — so an offset read three packets later is decoded against the wrong base and gives
    /// a plausible tick that is up to 128 out. Measured while getting this wrong: half the values
    /// landed at each end of a ±8 clamp, which is noise wearing a distribution (B273).
    ///
    /// The engine has no equivalent hazard because <c>RecvProxy_SimulationTime</c> runs during
    /// decode and stores a time; the raw offset never survives the packet.
    ///
    /// **Only a time THIS update wrote is decoded** (B880 review 8, Fable, Sonnet; B876 review 2 found the same rule, and
    /// takes this one at the merge). The proxy runs only for a property the
    /// decoded buffer names (`RecvTable_Decode`, installed engine.dll x64 PE stamp `0x6AC41507`, `FUN_18018b740`, loops
    /// over the indices its buffer carries), so a delta that omits <c>m_flAnimTime</c>, or a re-entry whose baseline and
    /// wire both omit it, leaves the absolute time the entity already held. Re-decoding the retained raw offset against
    /// this packet's tick instead moved it by up to 127 ticks whenever the packet crossed a network base. A forgotten
    /// entity (a new object) holds no time.
    /// </remarks>
    /// <remarks>
    /// **The stamp is the time itself, on the server's axis** (B880 review 10): <see cref="SimulatedAtTick"/>. The engine stamps a history with the time
    /// (<c>GetLastChangeTime</c>, <c>c_baseentity.cpp:5964-5991</c>) and plays on the server's clock (each <c>net_Tick</c>
    /// sets the client tick, <c>CClockDriftMgr::SetServerTick</c>, engine.dll <c>0x180165fa0</c>), so two entries are their
    /// times' difference apart whatever packets carried them. Review 9 placed each at its WRITE packet's offset and review 8
    /// at its LATCH packet's; on a POV recording, whose offset moves a tick or two with most packets, either put
    /// <c>(B − A) + (o_B − o_A)</c> between two entries where the engine has <c>B − A</c>, and two times one tick apart
    /// written one tick of drift apart shared a stamp (Fable L9). The frame's own position on the server clock is the
    /// client entity's (<see cref="ClientClock.CurTickAt"/>).
    /// </remarks>
    public void NoteTickEncodedTimes(int tick)
    {
        SimulationTimeWritten = _simulationTimeWritten;
        AnimationTimeWritten = _animTimeWritten;

        if (_simulationTimeWritten && TickFromOffset(Integer(SimulationTimeKey) ?? Integer(RotatingSimulationTimeKey), tick) is { } simulated)
        {
            SimulatedAtTick = simulated;
        }

        // Every update's server tick, written or not, as `gpGlobals->tickcount` is every packet's: the base a written time
        // is decoded against, and what the B273 lag of a WRITTEN time is measured from.
        SimulationBaseTick = tick;

        if (_animTimeWritten && TickFromOffset(Integer(AnimTimeKey), tick) is { } animated)
        {
            AnimatedAtTick = animated;
        }

        _simulationTimeWritten = _animTimeWritten = false;
    }

    /// <summary>Whether the update just applied wrote <c>m_flSimulationTime</c>.</summary>
    /// <remarks>What the B273 lag histogram counts: a lag is a WRITTEN time's distance from its packet. A kept time's
    /// distance from a later packet grows without bound and only measured how long ago it was written (B880 review 9).</remarks>
    public bool SimulationTimeWritten { get; private set; }

    /// <summary>Whether the update just applied wrote <c>m_flAnimTime</c>.</summary>
    public bool AnimationTimeWritten { get; private set; }

    /// <summary>Whether the update being applied wrote <see cref="SimulationTimeKey"/>, since the last decode.</summary>
    private bool _simulationTimeWritten;

    /// <summary>Whether the update being applied wrote <see cref="AnimTimeKey"/>, since the last decode.</summary>
    private bool _animTimeWritten;

    /// <summary>Turns one eight-bit tick offset into the tick it names.</summary>
    /// <param name="offset">What the wire carried, or null when nothing did.</param>
    /// <param name="tick">The server tick of the packet that carried it.</param>
    /// <returns>The tick, or null when the entity said nothing.</returns>
    /// <remarks>
    /// **One routine for both, because the engine's two receive proxies are byte-identical** —
    /// <c>RecvProxy_AnimTime</c> (<c>c_baseentity.cpp:316</c>) and
    /// <c>RecvProxy_SimulationTime</c> (<c>:344</c>) differ only in which member they assign. The
    /// SEND proxies do differ, in the guard deciding whether a value is encodable at all
    /// (<c>ticknumber >= tickbase - 100</c> for animation against <c>>= tickbase</c> for
    /// simulation), and a decoder never runs those.
    ///
    /// **Null stays null and never falls back to the other clock.** A resting prop simulates
    /// without animating, and a player using client-side animation sends no meaningful animation
    /// time at all — <c>SendProxy_AnimTime</c> asserts <c>!IsUsingClientSideAnimation()</c>.
    /// Substituting one for the other would be a plausible number from the wrong source.
    /// </remarks>
    private int? TickFromOffset(int? offset, int tick)
    {
        if (offset is not { } addt)
        {
            return null;
        }

        const int Window = 256;
        const int Half = 127;

        int stamped = NetworkBase(tick, EntityIndex) + addt;

        while (stamped < tick - Half)
        {
            stamped += Window;
        }

        while (stamped > tick + Half)
        {
            stamped -= Window;
        }

        return stamped;
    }

    /// <summary>The server tick of the newest data update, which a decoded time's distance is measured from.</summary>
    /// <remarks>
    /// **Every update's, not only one that wrote a time** (B880 review 8). Since review 9 nothing places a kept time on
    /// the playback clock against it — the stamps (the time plus the recording's one offset) are placed at the write — so it
    /// serves the decode and the B273 lag of a time written by this update
    /// (<see cref="SimulationTimeWritten"/>).
    ///
    /// **Kept beside the answer rather than recomputed by whoever wants the difference** (B243).
    /// The lag between an entity's simulation and the packet carrying it is only meaningful against
    /// the tick that decoded it, and a caller re-deriving that tick from a demo command would get
    /// the demo's numbering rather than the server's — the exact mistake that made this histogram
    /// noise on its first run.
    /// </remarks>
    public int SimulationBaseTick { get; private set; }

    /// <summary>Whether the update just applied CREATED this entity — the engine's <c>DATA_UPDATE_CREATED</c> (B871).</summary>
    /// <remarks>
    /// Set by <see cref="EntityStateTable"/>: a slot first filled, a new serial in it, or any <c>Enter</c> of a full (non-delta)
    /// packet, on which the engine recreates every entity. An <c>Enter</c> of a delta packet that is a re-entry of the same
    /// serial is not a creation, and the engine does not reset then.
    /// </remarks>
    public bool JustCreated { get; internal set; }

    /// <summary>
    /// The packet (<see cref="EntityStateTable.Packets"/>) of the last update that ran this entity's `PostDataUpdate`: any but
    /// a <c>Leave</c> (D283 group F). <see cref="JustCreated"/> stays set until the next update, so this says whether it is
    /// of a given packet.
    /// </summary>
    public int UpdatedInPacket { get; internal set; }

    /// <summary>The tick this entity last simulated on, or null before any packet said.</summary>
    /// <remarks>
    /// **What the engine timestamps an interpolation history entry with**, for anything latched as
    /// a simulation variable — origin and angles among them.
    /// <c>C_BaseEntity::GetLastChangeTime</c> returns <c>GetSimulationTime()</c> for those, and
    /// <c>OnLatchInterpolatedVariables</c> hands it to every watcher
    /// (<c>c_baseentity.cpp:2806</c>). This project stamps keyframes with the packet tick instead;
    /// whether that diverges is what this exists to measure.
    /// </remarks>
    public int? SimulatedAtTick { get; private set; }

    /// <summary>The tick this entity's animation was last stamped at, or null.</summary>
    /// <remarks>
    /// **The other of the engine's two latch clocks.** <c>GetLastChangeTime</c> returns this for
    /// <c>LATCH_ANIMATION_VAR</c> — the pose parameters, the bone controllers, the flexes and the
    /// animation overlay layers — where <see cref="SimulatedAtTick"/> serves the simulation ones.
    /// Two clocks because a server sets them at different moments: an entity can move without
    /// re-stamping its animation, and animate without moving.
    ///
    /// Null for a player, and that is the send proxy's own rule rather than an accident: TF2's
    /// players use client-side animation and <c>SendProxy_AnimTime</c> asserts they are not
    /// encoding one.
    /// </remarks>
    public int? AnimatedAtTick { get; private set; }

    /// <summary>Reads an integer property.</summary>
    /// <param name="key">Qualified name, e.g. <c>DT_BasePlayer.m_iHealth</c>.</param>
    /// <returns>The value, or <c>null</c> if absent or not an integer.</returns>
    public int? Integer(string key) =>
        _properties.TryGetValue(key, out PropertyValue value) &&
        value.Kind == PropertyValueKind.Int
            ? (int)value.AsInt
            : null;

    /// <summary>Reads an element of an array-valued property — a `SendPropArray` of vectors arrives as one value, not keys.</summary>
    /// <param name="key">Qualified name, e.g. <c>DT_TFPasstimeLogic.m_trackPoints</c>.</param>
    /// <param name="element">The element.</param>
    /// <returns>The element as a vector, or <c>null</c> if absent, out of range or not a vector.</returns>
    public (float X, float Y, float Z)? VectorElement(string key, int element) =>
        _properties.TryGetValue(key, out PropertyValue value)
        && value.Kind == PropertyValueKind.Array
        && element >= 0
        && element < value.AsArray.Count
        && value.AsArray[element].Kind == PropertyValueKind.Vector
            ? value.AsArray[element].AsVector
            : null;

    /// <summary>Whether an array was sent, be it empty.</summary>
    /// <param name="key">Qualified name.</param>
    /// <returns>True where it was.</returns>
    public bool HasElements(string key) => _properties.TryGetValue(key, out PropertyValue value) && value.Kind == PropertyValueKind.Array;

    /// <summary>Reads an array of whole numbers, which arrives as one value like <see cref="VectorElement"/>'s.</summary>
    /// <param name="key">Qualified name.</param>
    /// <returns>Its elements; empty if absent or of another kind.</returns>
    public int[] WholeElements(string key) =>
        _properties.TryGetValue(key, out PropertyValue value) && value.Kind == PropertyValueKind.Array
            ? [.. value.AsArray.Where(static element => element.Kind == PropertyValueKind.Int).Select(static element => (int)element.AsInt)]
            : [];

    /// <summary>Reads an element of an array of strings, which arrives as one value like <see cref="VectorElement"/>'s.</summary>
    /// <param name="key">Qualified name.</param>
    /// <param name="element">The element, from 0.</param>
    /// <returns>The element, or <c>null</c> if absent, out of range or not a string.</returns>
    public string? TextElement(string key, int element) =>
        _properties.TryGetValue(key, out PropertyValue value)
        && value.Kind == PropertyValueKind.Array
        && element < value.AsArray.Count
        && value.AsArray[element].Kind == PropertyValueKind.String
            ? value.AsArray[element].AsString
            : null;

    /// <summary>Reads a float property.</summary>
    /// <param name="key">Qualified name.</param>
    /// <returns>The value, or <c>null</c> if absent or not a float.</returns>
    public float? Number(string key) =>
        _properties.TryGetValue(key, out PropertyValue value) &&
        value.Kind == PropertyValueKind.Float
            ? value.AsFloat
            : null;

    /// <summary>Reads a string property.</summary>
    /// <param name="key">Qualified name, e.g. <c>DT_TFTeam.m_szTeamname</c>.</param>
    /// <returns>The value, or <c>null</c> if absent or not a string.</returns>
    public string? Text(string key) =>
        _properties.TryGetValue(key, out PropertyValue value) &&
        value.Kind == PropertyValueKind.String
            ? value.AsString
            : null;

    /// <summary>Whether the entity should be drawn at all right now.</summary>
    /// <remarks>
    /// **A taken health pack is hidden, not destroyed, because it respawns.**
    /// <c>CTFPowerup::SetDisabled</c> calls <c>AddEffects(EF_NODRAW)</c>, and the entity carries on
    /// existing and updating in place. A viewer that ignores the flag leaves a marker on the floor
    /// at every pickup anyone took for the rest of the match.
    ///
    /// <c>EF_NODRAW</c> is <c>0x020</c> in <c>const.h</c>, and it is one bit of a field carrying a
    /// dozen unrelated flags — bone merging, dim light, no shadow. Testing the field for non-zero
    /// would hide entities for reasons that have nothing to do with visibility.
    ///
    /// The visible set matters too: <see cref="IsVisible"/> is false while an entity has left the
    /// PVS, which is a different thing from being deleted and a different thing again from being
    /// told not to draw.
    ///
    /// **`kRenderNone` is deliberately NOT tested here, and that is the whole of B240's second
    /// half.** It belongs to `ShouldDraw` (`c_baseentity.cpp:1447`) — but this property decides
    /// whether an entity is in the scene AT ALL, and those are different questions. Valve's
    /// `ShouldDraw` stops an entity being DRAWN; `CalcAbsolutePosition` still composes a child onto
    /// its parent's transform without asking whether the parent renders (`:4350`).
    ///
    /// Putting the test here removed the invisible `func_door`s from the scene entirely, and every
    /// setup gate's grate props are PARENTED to one — so they lost the transform they hang off and
    /// the gates vanished completely. That is the same trap `7135d319` recorded one layer down, and
    /// it was walked into one layer up within the hour.
    ///
    /// The render mode is applied where drawing is decided: `EntityModelSet.Instances`.
    /// </remarks>
    public bool IsDrawn => IsVisible && (Effects() & NoDraw) == 0;

    /// <summary>Whether the entity carries <c>EF_NOSHADOW</c>, which makes its <c>ShadowCastType</c> none (`c_baseentity.cpp:1504`).</summary>
    public bool CastsNoShadow => (Effects() & NoShadow) != 0;

    /// <summary>
    /// Whether the entity carries <c>EF_NORECEIVESHADOW</c>, which <c>ShouldReceiveProjectedTextures</c> refuses a shadow's
    /// receiver for (`c_baseentity.cpp:1583`).
    /// </summary>
    public bool ReceivesNoShadow => (Effects() & NoReceiveShadow) != 0;

    /// <summary>The effect flags, from whichever table this entity declares them in.</summary>
    /// <remarks>
    /// **Two tables, because a viewmodel declares its own copy.** <c>DT_BaseViewModel</c> is
    /// <c>BEGIN_NETWORK_TABLE_NOBASE</c> and so inherits no <c>DT_BaseEntity</c> — but NOBASE means
    /// it inherits nothing, not that it can declare nothing, and
    /// <c>baseviewmodel_shared.cpp:565</c> sends <c>m_fEffects</c> at ten bits unsigned.
    ///
    /// **This was written down backwards and cost the off hand.** The comment on
    /// <see cref="ViewModelTable"/> asserted "no origin, no angles, no <c>m_fEffects</c>" — right
    /// about the first two, wrong about the third — and because the lookup was hardcoded to
    /// <c>DT_BaseEntity</c>, a viewmodel answered null, which reads as no flags and therefore as
    /// "draw it". The engine hides the spy's watch with exactly this flag:
    /// <c>CTFWeaponInvis::SetWeaponVisible</c> resolves the viewmodel and calls
    /// <c>vm->AddEffects( EF_NODRAW )</c>. See <c>ViewmodelVisibilityConformanceTests</c>.
    ///
    /// Resolved here rather than at each call site so there is one answer to "is this drawn",
    /// whatever kind of entity is asking. A class declares one of these tables, never both.
    /// </remarks>
    internal int Effects() =>
        Integer($"{BaseEntityTable}.{EffectsProperty}") ??
        Integer($"{ViewModelTable}.{EffectsProperty}") ??
        0;

    /// <summary>Which model the entity is, as an index into <c>modelprecache</c>.</summary>
    /// <returns>The index, or <c>null</c> when the entity never sent one.</returns>
    /// <remarks>
    /// **The number is not the model; the string table is.** Valve's client reads exactly this
    /// property and asks <c>modelinfo</c> for the path — <c>c_baseentity.cpp:449</c>. See
    /// <see cref="ModelPrecache"/>, which also carries the unpacking early protocols need.
    ///
    /// Null rather than zero, because zero is a real index that means "no model". An entity that
    /// never sent the property is a different thing from one that sent zero, and collapsing them
    /// hides a decode that missed a property behind a value that looks deliberate.
    /// </remarks>
    public int? ModelIndex() =>
        Integer($"{BaseEntityTable}.{ModelIndexProperty}") ?? Integer($"{BeamTable}.{ModelIndexProperty}");

    /// <summary>The table a viewmodel's properties arrive under.</summary>
    /// <remarks>
    /// **Its own table and nothing else.** <c>baseviewmodel_shared.cpp:557</c> declares it
    /// <c>BEGIN_NETWORK_TABLE_NOBASE</c>, so a viewmodel inherits no <c>DT_BaseEntity</c> — no
    /// origin, no angles, and an owner handle under a different name. Every other reader on this
    /// class looks in <c>DT_BaseEntity</c> and would answer null for a viewmodel that is perfectly
    /// well described on the wire.
    ///
    /// **It does send <c>m_fEffects</c>, and this comment used to say it did not.** NOBASE stops it
    /// inheriting a property; it does not stop the table declaring one, and line 565 declares this
    /// one. The mistake was invisible because the reader looked in <c>DT_BaseEntity</c> and got
    /// null, which means "draw it" — see <see cref="Effects"/>.
    /// </remarks>
    internal const string ViewModelTable = "DT_BaseViewModel";

    /// <summary>The model a viewmodel is showing, or <c>null</c> when this is not one.</summary>
    /// <remarks>
    /// Separate from <see cref="ModelIndex"/> rather than folded into it, because the two answer
    /// different questions: that one is "where does this entity's own model index live", and
    /// merging them would make every ordinary entity search a table it does not have.
    /// </remarks>
    public int? ViewmodelModelIndex() => Integer($"{ViewModelTable}.{ModelIndexProperty}");

    /// <summary>The model a weapon shows in the world, or <c>null</c> when this is not a weapon.</summary>
    /// <remarks>
    /// **A carried weapon's <c>m_nModelIndex</c> is its VIEW model, not its world model**, and that
    /// is the whole of B160. The two are separate networked properties and always have been:
    ///
    /// <code>
    /// m_iViewModelIndex  = CBaseEntity::PrecacheModel( GetViewModel() );
    /// m_iWorldModelIndex = CBaseEntity::PrecacheModel( GetWorldModel() );
    ///   (basecombatweapon_shared.cpp:290-299)
    ///
    /// SendPropModelIndex( SENDINFO(m_iWorldModelIndex) ),
    ///   (basecombatweapon_shared.cpp:2870)
    /// </code>
    ///
    /// and the client draws the world one from exactly this handle —
    /// <c>modelinfo->GetModel( m_iWorldModelIndex )</c>, <c>tf_weaponbase.cpp:2144</c>.
    ///
    /// **Measured, and the symptom was nothing like the cause.** On
    /// <c>movement-test-pov-cp_process</c>, reading <c>m_nModelIndex</c> gave every one of the
    /// soldier's three weapons the same model:
    ///
    /// <code>
    /// entity 228 CTFRocketLauncher   -> models/weapons/c_models/c_soldier_arms.mdl
    /// entity 376 CTFShotgun_Soldier  -> models/weapons/c_models/c_soldier_arms.mdl
    /// entity 380 CTFShovel           -> models/weapons/c_models/c_soldier_arms.mdl
    /// </code>
    ///
    /// Three different weapons drawing one pair of first-person arms, in the world, at the owner's
    /// hand. That is the "2 sticky launchers overlapping each other" the owner reported, and it is
    /// why it happened in SourceTV recordings as well as point-of-view ones: nothing about it is a
    /// camera or a visibility rule.
    ///
    /// Null rather than falling back here — the caller decides, because "this entity is not a
    /// weapon" and "this weapon sent no world model" want different answers and merging them is how
    /// the wrong index got read in the first place.
    /// </remarks>
    public int? WorldModelIndex() => Integer($"{WeaponTable}.m_iWorldModelIndex");

    /// <summary>A weapon on the ground.</summary>
    /// <remarks><c>#define WEAPON_NOT_CARRIED 0</c>, <c>game/shared/shareddefs.h:296</c>.</remarks>
    public const int WeaponNotCarried = 0;

    /// <summary>A weapon a player is carrying but not holding.</summary>
    /// <remarks><c>#define WEAPON_IS_CARRIED_BY_PLAYER 1</c>, <c>shareddefs.h:297</c>.</remarks>
    public const int WeaponCarried = 1;

    /// <summary>The weapon a player currently has out.</summary>
    /// <remarks>
    /// <c>#define WEAPON_IS_ACTIVE 2</c> — *"This client is carrying this weapon and it's the
    /// currently held weapon"*, <c>shareddefs.h:298</c>.
    /// </remarks>
    public const int WeaponActive = 2;

    /// <summary>Whether a weapon is on the ground, carried, or held — or null if not a weapon.</summary>
    /// <remarks>
    /// **The one property the engine's visibility rule turns on for everybody but you.**
    /// <c>C_BaseCombatWeapon::ShouldDraw</c> (<c>c_basecombatweapon.cpp:399</c>) reduces, for a
    /// weapon owned by another player, to a single line:
    ///
    /// <code>
    /// if ( pOwner->IsPlayer() )
    /// {
    ///     // Show it if it's active...
    ///     return bIsActive;
    /// }
    /// </code>
    ///
    /// where <c>bIsActive = ( m_iState == WEAPON_IS_ACTIVE )</c>. So a player's other two weapons
    /// are carried and not drawn, and without this every player wears all three at once in the same
    /// hand.
    ///
    /// **Sent on the same table and the very next line to the world model index we already read** —
    /// <c>SendPropInt( SENDINFO(m_iState), 8, SPROP_UNSIGNED )</c>,
    /// <c>basecombatweapon_shared.cpp:2871</c>, against <c>m_iWorldModelIndex</c> at 2870. It was
    /// simply never decoded.
    ///
    /// Null rather than a default, because "not a weapon" and "a weapon that sent no state" are
    /// different answers and the caller decides — the same reason
    /// <see cref="WorldModelIndex"/> refuses to fall back.
    /// </remarks>
    public int? WeaponState() => Integer($"{WeaponTable}.m_iState");

    /// <summary>A weapon's `m_hOwner`, the raw handle `C_BaseCombatWeapon::GetOwner` resolves (B873); null when unsent.</summary>
    /// <remarks>
    /// **Not <see cref="Owner"/>**: `GetOwner()` reads `m_hOwner` of `DT_BaseCombatWeapon`, and `CTFWeaponBase::GetWorldModel`
    /// and `UpdateModelIndex` take the owner from it (`tf_weaponbase.cpp:3466`, `:690`). Raw, so the caller resolves it with
    /// its serial (<see cref="EntityStateTable.Resolve"/>) as the client's `EHANDLE` does.
    /// </remarks>
    public int? WeaponOwnerHandle() => Integer($"{WeaponTable}.m_hOwner");

    /// <summary>A weapon's `m_iViewModelIndex`, the model `UpdateModelIndex` sets in first person (B873); null when unsent.</summary>
    public int? ViewModelIndex() => Integer($"{WeaponTable}.m_iViewModelIndex");

    /// <summary>The Ullapool Caber's `m_iDetonated` (`tf_weapon_bottle.cpp:83-89`, B873); null for any other weapon.</summary>
    public int? Detonated() => Integer("DT_TFWeaponStickBomb.m_iDetonated");

    /// <summary>
    /// A breakable melee weapon's or a lunch box's `m_bBroken` (`tf_weapon_bottle.cpp:28-34`, `tf_weapon_lunchbox.cpp:28-34`): a broken bottle, a
    /// bitten Sandvich. False when unsent and for any other weapon. The bottle's own table declares it in demos to 2013 at least (*measured*,
    /// one demo of each year from 2007 to 2013), and no lunch box does there.
    /// </summary>
    public bool Broken() =>
        (Integer("DT_TFWeaponBreakableMelee.m_bBroken") ?? Integer("DT_TFWeaponBottle.m_bBroken") ?? Integer("DT_WeaponLunchBox.m_bBroken") ?? 0) != 0;

    /// <summary>A builder's `m_iObjectType` (`c_tf_weapon_builder.h:86`, B873 review 2); null for any other weapon or unsent.</summary>
    /// <remarks>
    /// In `DT_BuilderLocalData`, which `SendProxy_SendLocalWeaponDataTable` sends to the owner alone
    /// (`tf_weapon_builder.cpp:32-40`): every other builder stays at its constructor's `BUILDER_INVALID_OBJECT`.
    /// </remarks>
    public int? ObjectType()
    {
        int? sent = Integer("DT_BuilderLocalData.m_iObjectType");

        return sent is { } old && HasOldObjectNumbers ? ObjectNumbers.Now(old).Type : sent;
    }

    /// <summary>What a building is, `m_iObjectType` and `m_iObjectMode`, as TF2 numbers them now.</summary>
    /// <returns>Both; 0 for one that is unsent.</returns>
    internal (int Type, int Mode) BuildingType()
    {
        int sent = Integer("DT_BaseObject.m_iObjectType") ?? 0;

        return HasOldObjectNumbers ? ObjectNumbers.Now(sent) : (sent, Integer("DT_BaseObject.m_iObjectMode") ?? 0);
    }

    /// <summary>The table a weapon's own properties arrive under.</summary>
    private const string WeaponTable = "DT_BaseCombatWeapon";

    /// <summary>Where a choreographed scene's playback state arrives (B351).</summary>
    private const string SceneTable = "DT_SceneEntity";

    /// <summary>Which compiled scene this entity plays, as an index into the <c>Scenes</c> table.</summary>
    /// <returns>The index, or null when this is not a scene entity.</returns>
    /// <remarks>
    /// **The only thing on the wire that names a taunt.** `C_SceneEntity::GetSceneFileName` is
    /// exactly this lookup — `g_pStringTableClientSideChoreoScenes->GetString( m_nSceneStringIndex )`
    /// (<c>c_sceneentity.cpp:80</c>) — against the table the server creates as <c>"Scenes"</c>
    /// (<c>gameinterface.cpp:1448</c>). Nothing about the animation itself is networked.
    /// </remarks>
    public int? SceneStringIndex() => Integer($"{SceneTable}.m_nSceneStringIndex");

    /// <summary>Whether the scene is running — <c>m_bIsPlayingBack</c>.</summary>
    /// <returns>Whether it is, or null when this is not a scene entity.</returns>
    /// <remarks>
    /// **The transition is what matters, not the value.** `C_SceneEntity::OnDataChanged` compares it
    /// against `m_bWasPlaying` and only then starts or stops the scene on every actor
    /// (<c>c_sceneentity.cpp:327</c>), so a scene entity sitting at true for a thousand ticks began
    /// once.
    /// </remarks>
    public bool? ScenePlayingBack() =>
        Integer($"{SceneTable}.m_bIsPlayingBack") is { } playing ? playing != 0 : null;

    /// <summary>Whether the scene is held — <c>m_bPaused</c>.</summary>
    /// <returns>Whether it is, or null when this is not a scene entity.</returns>
    /// <remarks>
    /// `DoThink` returns before advancing the clock while this is set (<c>c_sceneentity.cpp:981</c>),
    /// so a paused scene holds its frame rather than ending.
    /// </remarks>
    public bool? ScenePaused() =>
        Integer($"{SceneTable}.m_bPaused") is { } paused ? paused != 0 : null;

    /// <summary>The entities the scene animates — <c>m_hActorList</c>.</summary>
    /// <returns>Their entity indices, in the order the vector holds them.</returns>
    /// <remarks>
    /// **Read from PATH-shaped keys and bounded by the vector's own length**, the same way
    /// <see cref="AnimationLayers"/> is: sixteen slots share one flat name, and an element at or
    /// past the length is a stale handle from before the vector shrank
    /// (<c>MAX_ACTORS_IN_SCENE</c>, <c>c_sceneentity.cpp:52</c>).
    ///
    /// **The actor list is how the engine knows WHO taunted.** The scene's filename names a class —
    /// `scenes/player/scout/low/taunt_hi5_start.vcd` — and never a player;
    /// `C_SceneEntity::OnDataChanged` walks this list and calls `StartChoreoScene` on each actor
    /// (<c>c_sceneentity.cpp:329</c>).
    ///
    /// Each handle is masked through <see cref="Slot"/>, so an unset one is nobody rather than
    /// entity 2047.
    /// </remarks>
    public IReadOnlyList<int> SceneActors()
    {
        const string marker = "m_hActorList";

        SortedDictionary<int, int> handles = [];
        int? length = null;

        foreach ((string key, PropertyValue value) in _properties)
        {
            if (!key.Contains(marker, StringComparison.Ordinal))
            {
                continue;
            }

            // **The two halves of this vector are keyed DIFFERENTLY, and that is not a defect.**
            // `EntityStateTable` keys a property by its path only when the flattener marked it
            // element-scoped, and that mark is set for a DATATABLE member named `lengthproxy` or all
            // digits (`SchemaFlattener.cs:237`) — a plain property never sets it. So the count, which
            // reaches its prop through the `lengthproxy` sub-table, keys as
            // `m_hActorList.lengthproxy.lengthprop16`, while each element is a plain `EHANDLE` and
            // keys flat as `_ST_m_hActorList_16.000`.
            //
            // **Which is correct, because the element's flat name already carries its index** — the
            // collision `ElementScoped` exists to prevent cannot happen here. It is also why a
            // reader written from `AnimationLayers` finds the length and none of the elements: an
            // `m_AnimOverlay` element IS a sub-table, so its key is a path, and the leading-dot match
            // that works there matches nothing on `_ST_m_hActorList_16.000`. Measured: 37 taunts,
            // every one with a populated list on the wire, every one reported as having no actor.
            if (key.Contains("lengthprop", StringComparison.Ordinal))
            {
                length = (int)value.AsInt;
                continue;
            }

            string tail = key[(key.LastIndexOf('.') + 1)..];

            if (int.TryParse(
                tail, NumberStyles.None, CultureInfo.InvariantCulture, out int element))
            {
                handles[element] = (int)value.AsInt;
            }
        }

        List<int> actors = [];

        foreach ((int element, int handle) in handles)
        {
            // The lifted comparison, as in AnimationLayers: with no length declared this is false
            // and the element is kept, which is the defensive reading.
            if (element >= length)
            {
                continue;
            }

            if (Slot(handle) is { } actor)
            {
                actors.Add(actor);
            }
        }

        return actors;
    }

    /// <summary>Where a TF cosmetic declares whether it belongs to a disguise.</summary>
    /// <remarks>
    /// `m_bDisguiseWearable` is on `CTFWearable`'s own table, not on the econ base — a disguise is
    /// a TF concept and the econ layer knows nothing about it.
    /// </remarks>
    private const string WearableTable = "DT_TFWearable";

    /// <summary>Where a TF weapon declares the same.</summary>
    internal const string TfWeaponTable = "DT_TFWeaponBase";

    /// <summary>Which player a viewmodel belongs to, or <c>null</c> when this is not one.</summary>
    /// <remarks>
    /// **<c>m_hOwner</c>, not <c>m_hOwnerEntity</c>** — a different property in a different table
    /// from the one <see cref="Attachment"/> reads, and not gated on <c>EF_BONEMERGE</c>, which a
    /// viewmodel never sets. Masked through <see cref="Slot"/> like every other handle, so an
    /// unset one is nobody rather than entity 2047.
    /// </remarks>
    public int? ViewmodelOwner() => Slot(Integer($"{ViewModelTable}.m_hOwner"));

    /// <summary>Which weapon entity this viewmodel is showing — <c>m_hWeapon</c>.</summary>
    /// <returns>The weapon's entity index, or <c>null</c> when it names none.</returns>
    /// <remarks>
    /// **The viewmodel says which weapon it is, and this project was asking the PLAYER instead**
    /// (B222). `DT_BaseViewModel` networks `SendPropEHandle( SENDINFO( m_hWeapon ) )`
    /// (`baseviewmodel_shared.cpp:567`) — the engine's own answer, sent per viewmodel, for exactly
    /// the question "what is in this hand".
    ///
    /// What replaced it was a reconstruction: read the PLAYER's `m_hActiveWeapon`, take that
    /// entity's item definition index, and look the model up in `items_game.txt`. Three hops and a
    /// schema, to arrive at something the demo states outright — and each hop can fail on its own.
    /// Valve never does this: `C_BaseViewModel::m_hWeapon` is set when the weapon is drawn and the
    /// attachment model is built from it.
    ///
    /// **The weapon entity's own model index is the VIEW model**, which this decoder already knows
    /// and records at <see cref="ModelIndexProperty"/>'s remarks — so the pair
    /// <c>m_hWeapon</c> → that entity's <c>m_nModelIndex</c> resolves the `c_` model with no schema
    /// lookup at all.
    /// </remarks>
    public int? ViewmodelWeapon() => Slot(ViewmodelWeaponHandle());

    /// <summary><see cref="ViewmodelWeapon"/>'s handle as sent, whose serial tells a slot's next weapon from its last.</summary>
    public int? ViewmodelWeaponHandle() => Integer($"{ViewModelTable}.m_hWeapon");

    /// <summary>Which animation a viewmodel is playing.</summary>
    public int? ViewmodelSequence() => Integer($"{ViewModelTable}.m_nSequence");

    /// <summary>The counter that says an animation restarted — <c>m_nAnimationParity</c>.</summary>
    /// <remarks>
    /// **The sequence number cannot say "play that again", so the engine flips this instead.**
    /// <c>SendViewModelMatchingSequence</c> (<c>baseviewmodel_shared.cpp:363</c>) bumps it every time
    /// the server hands the viewmodel an animation, including the one already playing, and
    /// <c>C_BaseViewModel::UpdateAnimationParity</c> (<c>c_baseviewmodel.cpp:467</c>) restarts the
    /// cycle on any difference.
    /// </remarks>
    public int? ViewmodelAnimationParity() =>
        Integer($"{ViewModelTable}.m_nAnimationParity");

    /// <summary>The counter that says a sequence changed — <c>m_nNewSequenceParity</c>.</summary>
    /// <remarks>
    /// **<c>DT_BaseAnimating</c>'s equivalent, and it is not the same field as
    /// <c>m_nAnimationParity</c>.** <c>C_BaseAnimating</c> uses this one to drive sequence
    /// TRANSITIONS — <c>m_SequenceTransitioner.CheckForSequenceChange</c>
    /// (<c>c_baseanimating.cpp:1831</c>) — and to reset cycle interpolation at <c>:4738</c>. The
    /// viewmodel carries both because it is a <c>C_BaseAnimating</c> that also has viewmodel rules.
    ///
    /// Carried to the viewmodel's pose (B880), where the transitioner keys a restart on it at the
    /// viewmodel's bone setup, as it does for any <c>C_BaseAnimating</c>.
    /// </remarks>
    public int? ViewmodelNewSequenceParity() =>
        Integer($"{ViewModelTable}.m_nNewSequenceParity");

    /// <summary>The counter that says THIS entity's animation restarted.</summary>
    /// <remarks>
    /// **The same field on <c>DT_BaseAnimating</c>, which every animated prop has and which nothing
    /// asked for until now.** <c>ViewmodelNewSequenceParity</c> above reads the viewmodel's copy and
    /// its remarks admit it is "decoded and not yet acted on"; this one is acted on, because it is
    /// what tells a spawn cabinet its `open` began.
    ///
    /// <c>C_BaseAnimating::OnDataChanged</c>, <c>c_baseanimating.cpp:4737</c>:
    ///
    /// <code>
    ///   // reset prev cycle if new sequence
    ///   if (m_nNewSequenceParity != m_nPrevNewSequenceParity)
    ///   {
    ///       ...
    ///       m_iv_flCycle.Reset();
    ///   }
    /// </code>
    ///
    /// **A counter rather than a comparison of sequence numbers, and that difference is the point.**
    /// <c>m_nNewSequenceParity = ( m_nNewSequenceParity + 1 ) &amp; EF_PARITY_MASK</c>
    /// (<c>c_baseanimating.cpp:5574</c>) — a cabinet used twice plays the SAME sequence twice, and
    /// only the counter says the second one began.
    /// </remarks>
    public int? NewSequenceParity() =>
        Integer(NewSequenceParityKey);

    /// <summary>`DT_BaseAnimating.m_nNewSequenceParity`'s key.</summary>
    private const string NewSequenceParityKey = $"{AnimatingTable}.m_nNewSequenceParity";

    /// <summary>The counter that says this entity JUMPED — <c>m_ubInterpolationFrame</c>.</summary>
    /// <remarks>
    /// **A discontinuity, and its own declaration says so**: `void IncrementInterpolationFrame();
    /// // Call this to cause a discontinuity (teleport)` (<c>baseentity.h:878</c>). It is on
    /// <c>DT_BaseEntity</c> rather than <c>DT_BaseAnimating</c>, because a teleport is a fact about
    /// the entity and not about its animation.
    ///
    /// **It is the second half of the guard that clears a sequence transition**
    /// (<c>sequence_Transitioner.cpp:41</c>):
    ///
    /// <code>
    ///   if ((seqdesc.flags &amp; STUDIO_SNAP) || !bInterpolate )
    ///       m_animationQueue.RemoveAll();
    /// </code>
    ///
    /// where `bInterpolate` is `!IsNoInterpolationFrame()` (<c>c_baseanimating.cpp:1832</c>) and
    /// that is `m_ubOldInterpolationFrame != m_ubInterpolationFrame` (<c>c_baseentity.h:2166</c>).
    ///
    /// **Like <see cref="NewSequenceParity"/> it is a COUNTER, so the value means nothing and only
    /// the change does.** Two teleports in consecutive snapshots read 1 then 2, and it wraps —
    /// `(m_ubInterpolationFrame + 1) % NOINTERP_PARITY_MAX` (<c>baseentity.cpp:8473</c>) — so zero
    /// is an ordinary value that a reader must not mistake for absence.
    ///
    /// **Measured on the wire** rather than assumed: `tf2-2026-pub-pov-cheater` sends it 13,261
    /// times across all four values — 12,830 zero, then 102, 149 and 180 of one, two and three.
    /// </remarks>
    /// <summary>The minigun's wind-up state — <c>m_iWeaponState</c>.</summary>
    /// <remarks>
    /// **The only networked input to the barrel spin** (B347). `m_flBarrelAngle` is integrated
    /// client-side (<c>tf_weapon_minigun.cpp:1118</c>) and nothing else about the barrel is on the
    /// wire, so a demo has exactly what the client had. Four bits unsigned (<c>:51</c>).
    ///
    /// **`DT_WeaponFlameThrower` declares a field of the same name**, which is why the table is
    /// named rather than the property searched for: they are different state machines and reading
    /// one as the other would spin a flamethrower's non-existent barrel.
    /// </remarks>
    public int? MinigunWeaponState() =>
        Integer("DT_WeaponMinigun.m_iWeaponState");

    /// <summary>The grenade launcher's chamber, as two tube numbers.</summary>
    /// <remarks>
    /// **Both are networked** — `m_iCurrentTube` and `m_iGoalTube`
    /// (<c>tf_weapon_grenadelauncher.cpp:55</c>) — so unlike the minigun the only client-side state
    /// is WHEN the rotation began (B348). The chamber is turning exactly while the two differ,
    /// which is the engine's own test (<c>:641</c>).
    ///
    /// **Returned together because neither answers anything alone.** The current tube gives the base
    /// angle and the goal says whether an animation is running; a caller holding one would have to
    /// ask for the other in the next line, and the pair is the state.
    /// </remarks>
    public (int Current, int Goal)? ChamberTubes() =>
        Integer("DT_WeaponGrenadeLauncher.m_iCurrentTube") is { } current &&
        Integer("DT_WeaponGrenadeLauncher.m_iGoalTube") is { } goal
            ? (current, goal)
            : null;

    public int? NoInterpolationParity() =>
        Integer($"{BaseEntityTable}.m_ubInterpolationFrame");

    /// <summary>
    /// `m_ubOldInterpolationFrame`: the parity this entity held before its newest data update (B880 review 4).
    /// </summary>
    /// <remarks>
    /// **Copied where the engine copies it, once per data update**: `PreDataUpdate` runs
    /// `m_ubOldInterpolationFrame = m_ubInterpolationFrame` (`c_baseentity.cpp:2198`) before the update's values land,
    /// and nothing else writes it. `EntityStateTable.Apply` is this project's one path for every update, so the copy sits
    /// there — every update the engine processes advances it, whatever a later loop skips. A `Leave` carries no data and
    /// runs no `PreDataUpdate` (`NotifyShouldTransmit( SHOULDTRANSMIT_END )` only, `c_baseentity.cpp:2073-2134`), so it
    /// copies nothing. Null on a new object — a new slot or serial, and a full packet's same-serial `Enter`, which the
    /// engine recreates (B877, B880 review 7): the first sighting is not a toggle (B346's rule; the engine compares
    /// against a zeroed old value, B875).
    /// </remarks>
    internal int? OldNoInterpolationParity
    {
        get => _oldNoInterpolationParity;
        set
        {
            Version += _oldNoInterpolationParity == value ? 0 : 1;
            _oldNoInterpolationParity = value;
        }
    }

    private int? _oldNoInterpolationParity;

    /// <summary>
    /// `m_ubInterpolationFrame` as the client entity holds it: the newest value stated, or 0 on an object that never had
    /// one (B880 reviews 5 to 7).
    /// </summary>
    /// <remarks>
    /// **A re-entry keeps a value neither the baseline nor the wire states, as every property does** — *read* in the
    /// installed engine.dll (x64, PE stamp `0x6AC41507`; review 6 read `0x6A0CF620` and found the same): `CL_CopyNewEntity`
    /// (`FUN_180088f40`) keeps the slot's object when the serial matches, and `RecvTable_Decode` (`FUN_18018b740`) writes
    /// only the indices its buffer names. `EntityStateTable.Apply` keeps every property on such a re-entry (B895, review 7),
    /// so the parity needs no carry of its own; review 6's carry across `Forget` is gone. Zero where the object is new
    /// (`C_BaseEntity::operator new` zeroes it, `c_baseentity.cpp:3835-3842`).
    /// </remarks>
    internal int HeldNoInterpolationParity => NoInterpolationParity() ?? 0;

    /// <summary>`IsNoInterpolationFrame()`: the newest data update changed the parity (B880 review 4).</summary>
    /// <remarks>
    /// `m_ubOldInterpolationFrame != m_ubInterpolationFrame` (`c_baseentity.h:2164-2167`), so it holds from the toggling
    /// update until the entity's next data update, however many frames lie between. The value means nothing and it wraps
    /// (`baseentity.cpp:8473`), so only the comparison matters.
    /// </remarks>
    /// <returns>True from a toggling update until the next.</returns>
    public bool IsNoInterpolationFrame() =>
        OldNoInterpolationParity is { } old && old != HeldNoInterpolationParity;

    /// <summary>The five condition bitfields, read as <c>CTFPlayerShared::InCond</c> does.</summary>
    /// <remarks>
    /// **All five, because 31 of `DT_TFPlayerShared`'s 66 fields live past the first.**
    /// `CConditionVars` (`tf_player_shared.cpp:1041`) picks the variable by the condition's range,
    /// so a reader that took only `m_nPlayerCond` would answer correctly for conditions 0..31 and
    /// silently wrongly for every one after — including most of what TF has added since 2007.
    ///
    /// Absent reads as zero rather than null: a player who sends no condition field is in no
    /// condition, which is the same thing the engine's zero-initialised member means.
    ///
    /// **And the condition list's word, for conditions below 32** (B902): `InCond` answers
    /// `eCond &lt; 32 &amp;&amp; m_ConditionList.InCond( eCond )` first (`tf_player_shared.cpp:1214`), and `AddCond` puts
    /// `TF_COND_CRITBOOSTED` there and never in `m_nPlayerCond` (`:1135-1139`, `tf_condition.cpp:72-78`). Its networked
    /// form is one 32-bit word, `_condition_bits` (`tf_condition.cpp:25-33`), so the OR of the two is `InCond` exactly.
    /// </remarks>
    public PlayerConditions Conditions()
    {
        // Asked of each player a dozen times a frame, and six keys looked up each time: 9% of a full match's walk (D292).
        // A write moves the sequence, and a clear the count.
        if (_conditions is not { } held || held.Sequence != _sequence || held.Of != _properties.Count)
        {
            _conditions = held = (_sequence, _properties.Count, new PlayerConditions(
                ConditionNumbers.Now(Integer($"{PlayerSharedTable}.m_nPlayerCond") ?? 0, HealedCondition) | (Integer($"{ConditionListTable}._condition_bits") ?? 0),
                Integer($"{PlayerSharedTable}.m_nPlayerCondEx") ?? 0,
                Integer($"{PlayerSharedTable}.m_nPlayerCondEx2") ?? 0,
                Integer($"{PlayerSharedTable}.m_nPlayerCondEx3") ?? 0,
                Integer($"{PlayerSharedTable}.m_nPlayerCondEx4") ?? 0));
        }

        return held.Conditions;
    }

    /// <summary><see cref="Conditions"/> as last read, and the write and the number of properties it was read at.</summary>
    [StateCopy.NotCopied]
    private (long Sequence, int Of, PlayerConditions Conditions)? _conditions;

    /// <summary>Which class a disguised spy appears to be — `GetDisguiseClass`, over <c>m_nDisguiseClass</c>.</summary>
    /// <remarks>
    /// **The getter, not the field** (B767): `TF_COND_DISGUISED_AS_DISPENSER` answers `TF_CLASS_ENGINEER` whatever the
    /// field holds (`tf_player_shared.h:373`), and every client reader goes through it.
    /// </remarks>
    public int? DisguiseClass() =>
        IsDisguisedAsDispenser() ? EngineerClass : Integer($"{PlayerSharedTable}.m_nDisguiseClass");

    /// <summary>Which team a disguised spy appears to be on — `GetDisguiseTeam`, over <c>m_nDisguiseTeam</c>.</summary>
    /// <remarks>
    /// As a dispenser, the team opposite his own (`tf_player_shared.cpp:8292-8295`): BLU for RED, RED for anything else.
    /// </remarks>
    public int? DisguiseTeam() => IsDisguisedAsDispenser()
        ? SceneTeams.Opposite(Team())
        : Integer($"{PlayerSharedTable}.m_nDisguiseTeam");

    /// <summary>Whose mask a spy disguised AS a spy wears — `GetDisguiseMask`, over <c>m_nMaskClass</c>.</summary>
    /// <remarks>
    /// Supplies `GetSkin`'s enemy mask offset when the disguise class is itself a spy; as a dispenser it answers
    /// `TF_CLASS_ENGINEER` (`tf_player_shared.h:375`).
    /// </remarks>
    public int? DisguiseMaskClass() =>
        IsDisguisedAsDispenser() ? EngineerClass : Integer($"{PlayerSharedTable}.m_nMaskClass");

    /// <summary>The entity's team, `m_iTeamNum`, from whichever table this era declares it in.</summary>
    public int? Team() => TeamProperties.Select(Integer).FirstOrDefault(team => team is not null);

    /// <summary>
    /// The entity's networked solidity, or null when its `m_Collision` states no solid type: what the recorder's movement
    /// trace meets (B450).
    /// </summary>
    public SceneCollision? Collision() =>
        Integer("DT_CollisionProperty.m_nSolidType") is { } solidType
            ? new SceneCollision(
                solidType,
                Integer("DT_CollisionProperty.m_usSolidFlags") ?? 0,
                Integer("DT_BaseEntity.m_CollisionGroup") ?? 0)
            {
                Mins = Vector("DT_CollisionProperty.m_vecMins") ?? default,
                Maxs = Vector("DT_CollisionProperty.m_vecMaxs") ?? default,
                Surrounding = SpecifiedSurrounding(),
            }
            : null;

    /// <summary>`USE_SPECIFIED_BOUNDS` (`SurroundingBoundsType_t`, `collisionproperty.h`).</summary>
    private const int SpecifiedBounds = 3;

    /// <summary>The box the spatial partition finds the entity by, where it states one; null for its collision bounds.</summary>
    private ((float X, float Y, float Z) Mins, (float X, float Y, float Z) Maxs)? SpecifiedSurrounding() =>
        Integer("DT_CollisionProperty.m_nSurroundType") == SpecifiedBounds
            ? (Vector("DT_CollisionProperty.m_vecSpecifiedSurroundingMins") ?? default,
                Vector("DT_CollisionProperty.m_vecSpecifiedSurroundingMaxs") ?? default)
            : null;

    /// <summary>The tables that declare `m_iTeamNum`, newest first.</summary>
    internal static readonly string[] TeamProperties =
    [
        "DT_BaseEntity.m_iTeamNum",
        "DT_BaseCombatCharacter.m_iTeamNum",
    ];

    /// <summary>`TF_CLASS_ENGINEER` (`tf_shareddefs.h`).</summary>
    private const int EngineerClass = 9;

    private bool IsDisguisedAsDispenser() => Conditions().Has(PlayerConditions.DisguisedAsDispenser);

    /// <summary>`m_iStunFlags` (<c>tf_player_shared.cpp:372</c>, sent to everyone): <c>TF_STUN_*</c>.</summary>
    /// <remarks>On the client this is what <c>GetActiveStunInfo()-&gt;iStunFlags</c> reads (<c>:7462-7463</c>).</remarks>
    public int? StunFlags() => Integer($"{PlayerSharedTable}.m_iStunFlags");

    /// <summary>`m_iStunIndex` (<c>:420</c>, sent to everyone): the client's stun is active exactly when it is at least zero.</summary>
    public int? StunIndex() => Integer($"{PlayerSharedTable}.m_iStunIndex");

    /// <summary>Which class the player is: <c>m_iClass</c>, <c>GetPlayerClass()-&gt;GetClassIndex()</c>.</summary>
    /// <remarks>
    /// **The player's OWN field, which is what the animation state asks** — the heavy's air-walk freeze and
    /// <c>IsLoser</c>'s spy test both read <c>m_pOuter-&gt;GetPlayerClass()</c> (B112). The class the scoreboard shows
    /// is the player resource's copy, which is where <c>ScenePlayer.PlayerClass</c> comes from.
    /// </remarks>
    public int? PlayerClass() => Integer($"{PlayerClassTable}.m_iClass");

    /// <summary><c>m_bUseClassAnimations</c>; false when unsent.</summary>
    public bool CustomModelUsesClassAnimations() => Integer($"{PlayerClassTable}.m_bUseClassAnimations") is > 0;

    /// <summary><c>m_iClassModelParity</c>, which <c>CustomModelHasChanged</c> compares (<c>tf_playerclass_shared.cpp:122-130</c>).</summary>
    public int? ClassModelParity() => Integer($"{PlayerClassTable}.m_iClassModelParity");

    /// <summary>
    /// <c>m_iszCustomModel</c>, which <c>GetModelName()</c> returns in place of the class's model when it is not empty
    /// (<c>tf_playerclass_shared.cpp:136</c>, B763); null when empty or unsent.
    /// </summary>
    public string? CustomModel() => Text($"{PlayerClassTable}.m_iszCustomModel") is { Length: > 0 } model ? model : null;

    /// <summary><c>m_vecCustomModelOffset</c>, which <c>GetRenderOrigin</c> adds for a custom model (B765); null when unsent.</summary>
    public (float X, float Y, float Z)? CustomModelOffset() => Vector($"{PlayerClassTable}.m_vecCustomModelOffset");

    /// <summary><c>m_angCustomModelRotation</c>, pitch, yaw and roll (B765); null when unsent.</summary>
    public (float Pitch, float Yaw, float Roll)? CustomModelRotation() =>
        Vector($"{PlayerClassTable}.m_angCustomModelRotation") is { } angles ? (angles.X, angles.Y, angles.Z) : null;

    /// <summary><c>m_bCustomModelRotates</c>; true when unsent, as <c>Reset</c> sets it (<c>tf_playerclass_shared.cpp:84</c>).</summary>
    public bool CustomModelRotates() => Integer($"{PlayerClassTable}.m_bCustomModelRotates") is not 0;

    /// <summary><c>m_bCustomModelRotationSet</c>; false when unsent.</summary>
    public bool CustomModelRotationSet() => Integer($"{PlayerClassTable}.m_bCustomModelRotationSet") is > 0;

    /// <summary><c>m_bCustomModelVisibleToSelf</c>; true when unsent, as <c>Reset</c> sets it.</summary>
    public bool CustomModelVisibleToSelf() => Integer($"{PlayerClassTable}.m_bCustomModelVisibleToSelf") is not 0;

    /// <summary><c>m_hGrapplingHookTarget</c>, the handle as the wire carried it — a live grapple air-walks (B112).</summary>
    /// <remarks>
    /// A handle, not a slot: <see cref="EntityStateTable.Resolve"/> turns it into an entity and checks its serial,
    /// as <c>GetGrapplingHookTarget()</c>'s <c>Get()</c> does, so a slot that changed hands names nothing (B231).
    /// </remarks>
    public int? GrapplingHookTarget() => Integer($"{TfPlayerTable}.m_hGrapplingHookTarget");

    /// <summary><c>m_flTauntYaw</c> (<c>tf_player.cpp:810</c>, sent to everyone): the eye yaw a taunting player's anim state takes.</summary>
    public float? TauntYaw() => Number($"{TfPlayerTable}.m_flTauntYaw");

    /// <summary><c>m_bAllowMoveDuringTaunt</c>, which <c>CanMoveDuringTaunt</c> reads (<c>tf_player_shared.cpp:13097-13125</c>).</summary>
    public bool AllowMoveDuringTaunt() => Integer(AllowMoveDuringTauntKey) is > 0;

    private const string AllowMoveDuringTauntKey = $"{TfPlayerTable}.m_bAllowMoveDuringTaunt";

    /// <summary><c>m_flCurrentTauntMoveSpeed</c>, a moving taunt's speed; null when unsent.</summary>
    public float? CurrentTauntMoveSpeed() => Number($"{TfPlayerTable}.m_flCurrentTauntMoveSpeed");

    /// <summary><c>m_flVehicleReverseTime</c>, when a kart taunt began reversing; null when unsent.</summary>
    public float? VehicleReverseTime() => Number($"{TfPlayerTable}.m_flVehicleReverseTime");

    /// <summary><c>m_hItem</c>, the handle as the wire carried it, for <see cref="EntityStateTable.Resolve"/>.</summary>
    public int? HeldItemHandle() => Integer($"{TfPlayerTable}.m_hItem");

    /// <summary>The slot <c>m_hItem</c> names, the flag or other item the player carries; null for none.</summary>
    public int? HeldItem() => Slot(HeldItemHandle());

    /// <summary><c>m_flGravity</c>, the entity's gravity scale; null when unsent.</summary>
    public float? Gravity() => Number($"{BaseEntityTable}.m_flGravity");

    /// <summary><c>m_Shared.m_flHypeMeter</c>; null when unsent.</summary>
    public float? HypeMeter() => Number($"{PlayerSharedTable}.m_flHypeMeter");

    /// <summary><c>m_Shared.m_nPlayerState</c> (<c>TF_STATE_*</c>); null when unsent.</summary>
    public int? PlayerState() => Integer($"{PlayerSharedTable}.m_nPlayerState");

    /// <summary><c>m_Shared.m_iMovementStunAmount</c>, the slow a movement stun applies; null when unsent.</summary>
    public int? MovementStunAmount() => Integer($"{PlayerSharedTable}.m_iMovementStunAmount");

    /// <summary><c>m_Shared.m_flMovementStunTime</c>, the active movement stun's duration; null when unsent.</summary>
    public float? MovementStunTime() => Number($"{PlayerSharedTable}.m_flMovementStunTime");

    /// <summary><c>m_Shared.m_iMovementStunParity</c>, bumped by each new movement stun; null when unsent.</summary>
    public int? MovementStunParity() => Integer($"{PlayerSharedTable}.m_iMovementStunParity");

    /// <summary>The eye height, <c>m_vecViewOffset[2]</c>, sent only to the player himself; null when unsent.</summary>
    public float? ViewOffsetZ() => Number("DT_LocalPlayerExclusive.m_vecViewOffset[2]");

    /// <summary>
    /// The local player's own movement fields (`DT_Local`, `DT_LocalPlayerExclusive`, the shared air-dash and duck timer),
    /// which only his own recording carries; null when `m_flDucktime` was never sent.
    /// </summary>
    /// <returns>The fields, or null.</returns>
    public SceneLocalMovement? LocalMovement()
    {
        if (Number($"{LocalDataTable}.m_flDucktime") is not { } duckTime)
        {
            return null;
        }

        return new SceneLocalMovement
        {
            Ducked = Integer($"{LocalDataTable}.m_bDucked") is > 0,
            Ducking = Integer($"{LocalDataTable}.m_bDucking") is > 0,
            InDuckJump = Integer($"{LocalDataTable}.m_bInDuckJump") is > 0,
            DuckTime = duckTime,
            DuckJumpTime = Number($"{LocalDataTable}.m_flDuckJumpTime") ?? 0f,
            JumpTime = Number($"{LocalDataTable}.m_flJumpTime") ?? 0f,
            FallVelocity = Number($"{LocalDataTable}.m_flFallVelocity") ?? 0f,
            AllowAutoMovement = Integer($"{LocalDataTable}.m_bAllowAutoMovement") is not 0,
            BaseVelocity = Vector("DT_LocalPlayerExclusive.m_vecBaseVelocity") ?? default,
            TickBase = TickBase(),
            DuckTimer = Number($"{PlayerSharedTable}.m_flDuckTimer") ?? 0f,
            AirDucked = Integer($"{PlayerSharedTable}.m_nAirDucked") ?? 0,
            AirDash = AirDash(),
        };
    }

    /// <summary>`m_Shared.m_iAirDash`, or the older `m_bAirDash`; 0 when neither was sent.</summary>
    public int AirDash() => Integer($"{PlayerSharedTable}.m_iAirDash") ?? Integer($"{PlayerSharedTable}.m_bAirDash") ?? 0;

    /// <summary><c>m_nActiveTauntSlot</c>: <c>LOADOUT_POSITION_INVALID</c> (−1) when the taunt names an item definition.</summary>
    public int? ActiveTauntSlot() => Integer($"{TfPlayerTable}.m_nActiveTauntSlot");

    /// <summary><c>m_iTauntItemDefIndex</c>: the taunt's item definition, 65535 for none.</summary>
    public int? TauntItemDefIndex() => Integer($"{TfPlayerTable}.m_iTauntItemDefIndex");

    /// <summary>Where a TF player's class — and a custom model in its place — lives on the wire.</summary>
    private const string PlayerClassTable = "DT_TFPlayerClassShared";

    /// <summary>Whether this cosmetic or weapon belongs to its owner's DISGUISE.</summary>
    /// <remarks>
    /// **Two fields, one question.** A wearable declares <c>m_bDisguiseWearable</c> on
    /// <c>DT_TFWearable</c> (<c>tf_item_wearable.cpp:36</c>) and a weapon declares
    /// <c>m_bDisguiseWeapon</c> on <c>DT_TFWeaponBase</c> (<c>tf_weaponbase.cpp:198</c>); an entity
    /// declares one or the other, never both, so asking for either and taking what answers is the
    /// same question rather than a guess between two.
    ///
    /// The server creates a disguise's gear as its own entities bone-merged to the spy, so an ENEMY
    /// sees a convincing soldier — and this flag is the only thing that separates them from the
    /// spy's own. Without it, soldier hats and a rocket launcher draw on a spy's skeleton.
    /// </remarks>
    public bool OfDisguise() =>
        (Integer($"{WearableTable}.m_bDisguiseWearable")
            ?? Integer($"{TfWeaponTable}.m_bDisguiseWeapon")) is not (null or 0);

    /// <summary>The weapon that controls this wearable's visibility, as slot and serial; null when none (B770).</summary>
    /// <remarks>
    /// `m_hWeaponAssociatedWith`, a `CNetworkHandle` on `DT_TFWearable` (`tf_item_wearable.h:84`), which
    /// `CTFWeaponBase::UpdateExtraWearables` sets on a weapon's extra wearables (`tf_weaponbase.cpp:993`, `:1021`). Kept
    /// undereferenced: `GetWeaponAssociatedWith` resolves it when the wearable is drawn, so the host does, against
    /// every entity alive at that tick.
    /// </remarks>
    public (int Entity, int Serial)? WeaponAssociatedWith() => Handle($"{WearableTable}.m_hWeaponAssociatedWith");

    /// <summary>The entity it is lit at, <c>m_hLightingOrigin</c> (`c_baseanimating.cpp:197`), undereferenced; null when never sent (B272).</summary>
    public int? LightingOriginHandle() => Integer($"{AnimatingTable}.m_hLightingOrigin");

    /// <summary>A weapon's <c>m_hExtraWearable</c>, slot and serial; null when none (B69).</summary>
    /// <remarks>
    /// A <c>CNetworkHandle</c> on <c>DT_TFWeaponBase</c> (<c>tf_weaponbase.h:757</c>): the world wearable a weapon's attached
    /// effects hang from, on <c>attach_fob</c> (<c>econ_entity.cpp:1611-1645</c>). Undereferenced, as
    /// <see cref="WeaponAssociatedWith"/> is.
    /// </remarks>
    public (int Entity, int Serial)? ExtraWearable() => Handle($"{TfWeaponTable}.m_hExtraWearable");

    /// <summary>A weapon's <c>m_hExtraWearableViewModel</c>, slot and serial; null when none (B69).</summary>
    public (int Entity, int Serial)? ExtraWearableViewModel() => Handle($"{TfWeaponTable}.m_hExtraWearableViewModel");

    /// <summary>A TF player's raw <c>m_hOffHandWeapon</c> (<c>c_tf_player.cpp:3836</c>), as <see cref="WeaponOwnerHandle"/>; null when unsent (B862).</summary>
    public int? OffHandWeaponHandle() => Integer("DT_TFPlayer.m_hOffHandWeapon");

    /// <summary>A networked <c>EHANDLE</c> as slot and serial, or null for none or the invalid handle.</summary>
    private (int Entity, int Serial)? Handle(string property) =>
        Integer(property) is { } raw && Slot(raw) is { } slot ? (slot, raw >> EdictBitCount) : null;

    /// <summary>`m_bBeingRepurposedForTaunt` (`tf_weaponbase.cpp:204`): the weapon is a taunt's prop (B770).</summary>
    public bool RepurposedForTaunt() => Integer($"{TfWeaponTable}.m_bBeingRepurposedForTaunt") is not (null or 0);

    /// <summary>Where a TF player's shared state lives on the wire.</summary>
    /// <remarks>
    /// **A table this project read NOTHING from until now** — `docs/WIRE-COVERAGE.md` reported it
    /// at 0 of 66 declared properties, and it carries conditions, disguises, cloak, charge and
    /// stuns.
    /// </remarks>
    private const string PlayerSharedTable = "DT_TFPlayerShared";

    /// <summary>`CTFConditionList`'s table, linked from <see cref="PlayerSharedTable"/> as `m_ConditionList` (B902).</summary>
    private const string ConditionListTable = "DT_TFPlayerConditionListExclusive";

    /// <summary>Whether the CLIENT advances this entity's cycle rather than the server.</summary>
    /// <remarks>
    /// **<c>m_bClientSideAnimation</c>, and it selects between two different restart signals.**
    /// <c>C_BaseAnimating::OnDataChanged</c> (<c>c_baseanimating.cpp:5021</c>):
    ///
    /// <code>
    ///   // Only need to think if animating client side
    ///   if ( m_bClientSideAnimation )
    ///   {
    ///       // Check to see if we should reset our frame
    ///       if ( m_bClientSideFrameReset != m_bLastClientSideFrameReset )
    ///       {
    ///           ResetClientsideFrame();
    ///       }
    ///   }
    /// </code>
    ///
    /// Measured on `cp_fulgur`: the spawn cabinets send <c>1</c> here and send
    /// <c>DT_ServerAnimationData.m_flCycle</c> NEVER — the server states no cycle for them at all
    /// because the client is expected to run it.
    /// </remarks>
    public int? ClientSideAnimation() =>
        Integer($"{AnimatingTable}.m_bClientSideAnimation");

    /// <summary>The toggle that says a client-side animation should start over.</summary>
    /// <remarks>
    /// **A TOGGLE, not a counter, and that is the whole of how it is read.**
    /// <c>CBaseAnimating::ResetClientsideFrame</c> (<c>server/baseanimating.cpp:3055</c>):
    ///
    /// <code>
    ///   void CBaseAnimating::ResetClientsideFrame( void )
    ///   {
    ///       // (Valve's own to-do marker elided so the analyzer does not read it as ours:
    ///       //  "Once we can chain MSG_ENTITY messages, use one of them")
    ///       m_bClientSideFrameReset = !(bool)m_bClientSideFrameReset;
    ///   }
    /// </code>
    ///
    /// so the VALUE means nothing and only a CHANGE does — the client compares it against
    /// <c>m_bLastClientSideFrameReset</c>. Reading it as a boolean "should reset" would restart the
    /// animation on every update where it happened to be one, and never where it was zero.
    ///
    /// **This is the restart signal for a prop, where <see cref="NewSequenceParity"/> is the one for
    /// a server-animated entity.** Measured on the same cabinets: 274 of these against 300 parities,
    /// and the two do not have to coincide.
    /// </remarks>
    public int? ClientSideFrameReset() =>
        Integer($"{AnimatingTable}.m_bClientSideFrameReset");


    /// <summary>The counter that re-arms an ENTITY's animation events.</summary>
    /// <returns><c>m_nResetEventsParity</c>, or null when the entity never sent one.</returns>
    /// <remarks>
    /// <c>c_baseanimating.cpp:3618</c>: <c>bool resetEvents = m_nResetEventsParity !=
    /// m_nPrevResetEventsParity;</c>, and <c>DoAnimationEvents</c> treats a change exactly as it
    /// treats a sequence change — the walk restarts at cycle zero. It is what lets a taunt played
    /// twice in a row sound twice, since the sequence number never moves between them (B275).
    /// </remarks>
    public int? ResetEventsParity() =>
        Integer(ResetEventsParityKey);

    /// <summary>`DT_BaseAnimating.m_nResetEventsParity`'s key.</summary>
    private const string ResetEventsParityKey = $"{AnimatingTable}.m_nResetEventsParity";

    /// <summary>The counter that re-arms animation events — <c>m_nResetEventsParity</c>.</summary>
    /// <remarks>
    /// <c>c_baseanimating.cpp:3618</c>: <c>bool resetEvents = m_nResetEventsParity !=
    /// m_nPrevResetEventsParity;</c>, which lets an animation's events fire again when it replays.
    /// The viewmodel's own copy; <see cref="ResetEventsParity"/> is the one every other entity
    /// sends.
    /// </remarks>
    public int? ViewmodelResetEventsParity() =>
        Integer($"{ViewModelTable}.m_nResetEventsParity");

    /// <summary>The counter that fires a muzzle flash — <c>m_nMuzzleFlashParity</c>.</summary>
    /// <remarks>
    /// Two bits, <c>EF_MUZZLEFLASH_BITS</c> (<c>const.h:305</c>), bumped by
    /// <c>C_BaseAnimating::DoMuzzleFlash</c> (<c>c_baseanimating.cpp:6284</c>). A change is the first-person
    /// muzzle flash, which <see cref="MuzzleFlashFeed.ObserveViewmodel"/> records (B415).
    /// </remarks>
    public int? ViewmodelMuzzleFlashParity() =>
        Integer($"{ViewModelTable}.m_nMuzzleFlashParity");

    /// <summary>Which of a player's two viewmodels this one is.</summary>
    /// <returns>0 for the weapon in hand, 1 for the off hand, or <c>null</c> when unstated.</returns>
    /// <remarks>
    /// **A player has two of these, and without the slot they are indistinguishable.**
    /// <c>shareddefs.h:325</c> sets <c>MAX_VIEWMODELS 2</c>, and TF2 names the second one outright:
    ///
    /// <code>
    /// CBaseViewModel *CTFPlayer::GetOffHandViewModel()
    /// {
    ///     // off hand model is slot 1
    ///     return GetViewModel( 1 );
    /// }
    /// </code>
    ///
    /// Exactly two things claim it — <c>CTFWeaponInvis::Spawn</c>, the spy's watch, and
    /// <c>tf_weaponbase_grenade</c> — so a recording of a spy carries both at once and a reader
    /// with no slot shows whichever it happened to walk past last.
    ///
    /// **Two values and no more**, because <c>VIEWMODEL_INDEX_BITS</c> is 1 and the property is
    /// <c>SPROP_UNSIGNED</c> (<c>baseviewmodel_shared.h:29</c>, <c>.cpp:563</c>). Measured on the
    /// corpus: every demo back to 2007 declares it at that width, so this is not a modern field.
    /// </remarks>
    public int? ViewmodelSlot() => Integer($"{ViewModelTable}.m_nViewModelIndex");

    /// <summary>Which item in TF2's schema this entity is, when it is an econ item.</summary>
    /// <returns>The definition index, or <c>null</c> for anything that is not one.</returns>
    /// <remarks>
    /// **This is what identifies the weapon a player is holding, and it is the only thing that
    /// can.** The model a player sees in their own hands is a client-side entity the recording
    /// cannot carry (<c>econ_entity.cpp:1153</c>), the held weapon entity sends no model of its
    /// own, and most weapon scripts no longer name one. What the demo does carry is the item's
    /// index into the schema, and <c>items_game.txt</c> turns that into a model.
    ///
    /// **<c>DT_ScriptCreatedItem</c>, which is neither the weapon's table nor the player's.** An
    /// econ item is a <c>CEconItemView</c> held inside the weapon through an attribute manager, so
    /// the property arrives under the item's own table rather than under <c>DT_TFWeaponBase</c> —
    /// a lookup on the weapon's table finds nothing at all.
    ///
    /// **Present from the 2009 build onward**, measured across the corpus: the 2007 and 2008
    /// specimens declare no such property, because the item schema did not exist yet. A demo from
    /// before then answers null here, which is correct — those weapons carry their model in the
    /// weapon script instead.
    /// </remarks>
    public int? ItemDefinitionIndex() => Integer("DT_ScriptCreatedItem.m_iItemDefinitionIndex");

    /// <summary>How fast a viewmodel's animation is playing.</summary>
    /// <remarks>
    /// The third factor in Valve's cycle advance, and the one that was once decoded, retained,
    /// unit-tested and read by nothing — so every animation played at rate 1. Carried here so the
    /// viewmodel cannot repeat that.
    /// </remarks>
    public float? ViewmodelPlaybackRate() => Number($"{ViewModelTable}.m_flPlaybackRate");

    /// <summary>The entity this one hangs off, when it is bone-merged onto another.</summary>
    /// <returns>The owner's entity index, or <c>null</c> when it stands on its own.</returns>
    /// <remarks>
    /// **Bone merging, not parenting, and the difference decides whether there is a position to
    /// find.** A hat or a carried weapon is attached with <c>FollowEntity</c>, which sets
    /// <c>EF_BONEMERGE</c> (<c>0x001</c>, <c>public/const.h:284</c>) and then zeroes local origin
    /// and angles (<c>shared/baseentity_shared.cpp:2360</c>). The client matches the child model's
    /// bones to the parent's **by name** and takes the parent's matrices outright, so the child
    /// never has a transform of its own and the engine sends none.
    ///
    /// Measured on <c>cp_process</c>: all 37 live <c>CTFWearable</c> entities carry an owner, a
    /// model index and a skin, and no origin whatsoever. Looking for a position and giving up when
    /// none arrived is what left every player bare-headed.
    ///
    /// **Ownership is not attachment, and conflating them was measured wrong.** A syringe knows
    /// which medic fired it through the same <c>m_hOwnerEntity</c> a held weapon uses, and it is
    /// emphatically not merged onto him — treating an owner as an attachment claimed 220 syringe
    /// projectiles as worn items on one demo. So the owner handle is read only once something
    /// else has said this entity is attached.
    ///
    /// **What says so differs by entity, so both are read.** A <c>CTFWearable</c> sends
    /// <c>moveparent</c> and no <c>m_fEffects</c> at all; a carried <c>CTFRocketLauncher</c> sends
    /// <c>m_fEffects</c> with <c>EF_BONEMERGE</c> and no parent. Either alone covers half the
    /// problem and looks like it covers all of it, because whichever half is missing simply does
    /// not draw. The wire name for the parent is <c>moveparent</c> rather than the member name,
    /// because <c>DT_BaseEntity</c> declares it with <c>SENDINFO_NAME</c>
    /// (<c>server/baseentity.cpp:287</c>) — searching for <c>m_hMoveParent</c> finds nothing and
    /// reads as "demos do not carry this".
    ///
    /// **A handle is not an entity index.** It is an index in the low bits and a serial number
    /// above it, so that a handle to a slot which has since been reused can be told from one to
    /// its current occupant. <c>RecvProxy_IntToEHandle</c> (<c>client/recvproxy.cpp:90</c>) is
    /// exactly two lines:
    ///
    /// <code>
    /// int iEntity = pData->m_Value.m_Int &amp; ((1 &lt;&lt; MAX_EDICT_BITS) - 1);
    /// int iSerialNum = pData->m_Value.m_Int >> MAX_EDICT_BITS;
    /// </code>
    ///
    /// with the whole value compared against <c>INVALID_NETWORKED_EHANDLE_VALUE</c> FIRST — which
    /// matters, because that constant is 21 bits of ones and its low 11 bits mask to 2047, a
    /// perfectly ordinary-looking slot number. Masking before testing turns "no owner" into
    /// "owned by entity 2047".
    /// </remarks>
    /// <summary>Which entity OWNS this one, whatever it is attached to.</summary>
    /// <returns>The owner's entity slot, or null when it has none.</returns>
    /// <remarks>
    /// **Ownership and attachment are different questions, and <see cref="Attachment"/> answers the
    /// other one.** That method reports where an entity is DRAWN — a parent outright, or an owner
    /// when the entity also asked to be bone-merged — because an owner alone says nothing about
    /// position. This one reports who it BELONGS to, which is what the engine keys visibility on.
    ///
    /// <c>C_BaseCombatWeapon::ShouldDraw</c> is the case that needs it:
    ///
    /// <code>
    /// C_BaseCombatCharacter *pOwner = GetOwner();
    /// if ( !pOwner ) return true;                  // unowned, always drawn
    /// if ( pOwner == pLocalPlayer ) {
    ///     if ( !bIsActive ) return false;          // only ever the active weapon
    ///     ...
    ///     return false;                            // first person: the viewmodel draws it
    /// }
    /// </code>
    ///
    /// A carried weapon that sends its own origin is owned by its carrier and parented to nobody,
    /// so asking `Attachment` whether it belongs to the player answers null and it is drawn in the
    /// first-person view alongside the viewmodel — two sticky launchers overlapping, which is what
    /// this was found as.
    /// </remarks>
    public int? Owner() => Slot(Integer($"{BaseEntityTable}.{OwnerProperty}"));

    /// <summary>Whether the WIRE says this entity rides its parent's skeleton.</summary>
    /// <remarks>
    /// <c>EF_BONEMERGE</c>, the branch <c>C_BaseEntity::CalcAbsolutePosition</c> takes second
    /// (<c>c_baseentity.cpp:4387</c>).
    ///
    /// **This is only half the answer and must not be used alone** (B231). Measured on a real
    /// match: every weapon carries the flag, and **26 of 26 `CTFWearable` entities carry no
    /// <c>m_fEffects</c> at all** — because `CEconWearable::Spawn` adds it on the CLIENT, for every
    /// wearable any client creates, so it never needs to travel. The other half is
    /// <c>SchemaClasses.BoneMergesItself</c>, which derives the same thing from the class the way
    /// the engine does; `ReceivedPose` combines them.
    ///
    /// Using this alone sent every hat, cosmetic and powerup bottle down the transform path and
    /// broke the viewer outright.
    /// </remarks>
    public bool IsBoneMerged =>
        (Effects() & BoneMerge) != 0;

    /// <summary>Whether the WIRE says <c>EF_BONEMERGE_FASTCULL</c> — half the answer, as <see cref="IsBoneMerged"/> is.</summary>
    /// <remarks>
    /// The other half is the class: <c>CEconWearable::Spawn</c> (<c>econ_wearable.cpp:115-116</c>) and
    /// <c>CBaseCombatWeapon::Spawn</c> (<c>basecombatweapon_shared.cpp:229</c>) add it on the client, outside any server
    /// guard; `ReceivedPose` combines them (B69).
    /// </remarks>
    public bool IsBoneMergeFastCull => (Effects() & BoneMergeFastCull) != 0;

    /// <summary>
    /// <c>m_MoveType</c> as the wire states it — <c>movetype</c>, <c>SENDINFO_NAME</c>'d (<c>server/baseentity.cpp:290</c>),
    /// received by <c>RecvProxy_MoveType</c> (<c>c_baseentity.cpp:397-400</c>) — or null while no update has stated one,
    /// where the client holds <c>Clear()</c>'s <c>MOVETYPE_NONE</c> (<c>:1023</c>).
    /// </summary>
    public int? MoveType => Integer($"{BaseEntityTable}.movetype");

    public int? Attachment()
    {
        // The parent is attachment outright - an entity only has one because something set it.
        if (Slot(MoveParent()) is { } parent)
        {
            return parent;
        }

        // The owner is attachment only for something that also asked to be merged.
        return ((Integer($"{BaseEntityTable}.{EffectsProperty}") ?? 0) & BoneMerge) == 0
            ? null
            : Slot(Integer($"{BaseEntityTable}.{OwnerProperty}"));
    }

    /// <summary>The raw handle this entity hangs off, serial and all.</summary>
    /// <returns>The handle as the wire carried it, or <c>null</c> when it names nothing.</returns>
    /// <remarks>
    /// **<see cref="Attachment"/> answers the same question with the serial thrown away**, which is
    /// safe only while no slot is ever reused — and slots are reused constantly (B231). This hands
    /// the whole value to <c>EntityStateTable.Resolve</c>, which compares the serial against the
    /// slot's current occupant exactly as dereferencing a <c>CBaseHandle</c> does.
    ///
    /// The same two sources, in the same order: a move parent outright, or an owner for something
    /// that also asked to be bone-merged.
    /// </remarks>
    public int? AttachmentHandle()
    {
        if (MoveParent() is { } parent &&
            parent != InvalidHandle)
        {
            return parent;
        }

        return ((Integer($"{BaseEntityTable}.{EffectsProperty}") ?? 0) & BoneMerge) == 0
            ? null
            : Integer($"{BaseEntityTable}.{OwnerProperty}");
    }

    /// <summary>Which of its parent's attachment points this entity hangs from.</summary>
    /// <returns>A one-based attachment number, or <c>null</c> when it hangs from none.</returns>
    /// <remarks>
    /// **Read only for a NON-merged child** (<c>GetParentToWorldTransform</c>, <c>c_baseentity.cpp:4330-4342</c>): a
    /// bone-merged entity returns through <c>MoveToAimEnt</c> first (<c>:4387-4391</c>). The one merged class measured
    /// sending one is <c>CObjectSapper</c> on a building with a <c>weapon_bone</c>, which the server both follows and
    /// parents to a build point (<c>tf_obj.cpp:3195-3217</c>); RISKS B69 has the counts.
    ///
    /// **One-based, because the engine stores attachments that way.**
    /// <c>SetupBones_AttachmentHelper</c> ends with <c>PutAttachment( i + 1, world )</c>, so zero
    /// means "not attached" rather than "the first one". Returned as null for zero so a caller
    /// cannot accidentally index a real point with it — the mistake would hang every such item off
    /// a genuine but wrong place, which looks like a placement bug rather than an off-by-one.
    ///
    /// **It names a point on the PARENT, not on the item.** Measured: the spellbook declares no
    /// attachments at all, while a scout declares 29 — <c>head</c>, <c>back_upper</c>,
    /// <c>partyhat</c> and the rest. So this is an index into the wearer's table.
    ///
    /// <c>DT_BaseEntity.m_iParentAttachment</c>, 6 bits unsigned
    /// (<c>NUM_PARENTATTACHMENT_BITS</c>, <c>baseentity_shared.h:41</c>), carried by every demo in
    /// the corpus from the 2007 build onward.
    /// </remarks>
    public int? ParentAttachment() =>
        (Integer($"{BaseEntityTable}.m_iParentAttachment") ?? Integer($"{RopeTable}.m_iParentAttachment") ??
            Integer("DT_ParticleSystem.m_iParentAttachment"))
            is { } attachment && attachment > 0
            ? attachment
            : null;

    /// <summary>The handle of the weapon this one is holding, as the wire carried it.</summary>
    /// <returns>The raw <c>m_hActiveWeapon</c> — slot and serial — or null when it was never sent.</returns>
    /// <remarks>
    /// **This decides how the whole body animates, not just what is in the hands.**
    /// <c>CTFWeaponBase::ActivityList</c> (<c>tf_weaponbase.cpp:4208</c>) selects an
    /// <c>acttable_t</c> from the weapon's role and every entry maps a bare activity to a suffixed
    /// one — <c>{ ACT_MP_RUN, ACT_MP_RUN_SECONDARY }</c>. So a medic holding a medigun runs with a
    /// different animation from a scout holding a scattergun, and drawing both with the primary
    /// suffix is wrong for a large part of the game.
    ///
    /// **A handle, not a slot** (B105): <see cref="EntityStateTable.Resolve"/> turns it into the weapon and
    /// checks its serial, as <c>GetActiveWeapon()</c>'s <c>Get()</c> does — so a slot that changed hands
    /// names no weapon, and no item, rather than whatever moved in (B231).
    /// </remarks>
    public int? ActiveWeaponHandle() => Integer($"{CombatCharacterTable}.{ActiveWeaponProperty}");

    /// <summary>`MAX_WEAPONS`: `m_hMyWeapons`' fixed length.</summary>
    private const int MaxWeapons = 48;

    /// <summary>The most wearables `m_hMyWearables` is read for.</summary>
    private const int MaxWearables = 8;

    // Each element's key built once, not per call (B613, ElementKeys).
    private static readonly ElementKeys MyWeaponKeys = new("m_hMyWeapons", MaxWeapons);

    private static readonly ElementKeys MyWearableKeys = new("_ST_m_hMyWearables_8", MaxWearables);

    /// <summary>`m_aPlayers`: every entity index on this team, in array order.</summary>
    /// <returns>The entity indices; empty when none were sent.</returns>
    /// <remarks>
    /// `RecvPropArray2( "player_array", RecvPropInt( "player_array_element", ... ), MAX_PLAYERS )`
    /// (`c_team.cpp:37-43`) on `DT_Team`. Each element is already a raw entity index —
    /// `GetPlayer` (`:105`) hands it straight to `cl_entitylist->GetEnt` — so unlike `m_hMyWeapons`
    /// this is not an `EHANDLE` array and needs no <see cref="Slot"/> masking. A zero element is an
    /// unfilled slot (`SetSize` grows with zeros, `:27-28`), never a valid entity index.
    ///
    /// **One value, and its name on the wire has quotation marks in it** (B1311): `SendPropArray2` makes text of an argument that
    /// is text already (`#arrayName`, `dt_send.h:795`). Read by an element's key without them, every team was empty.
    /// </remarks>
    public IReadOnlyList<int> TeamPlayers() => [.. WholeElements("DT_Team.\"player_array\"").Where(static player => player > 0)];

    /// <summary>`m_hMyWeapons`: every weapon the player carries, as entity slots, in array order.</summary>
    /// <returns>The slots; empty when none were sent.</returns>
    /// <remarks>`SendPropArray3( m_hMyWeapons )` on `DT_BaseCombatCharacter`, `MAX_WEAPONS` (48) elements.</remarks>
    public IReadOnlyList<int> MyWeapons()
    {
        // A TF2 player carries up to eight, so one array and no growing.
        List<int> weapons = new(8);

        for (int element = 0; element < MaxWeapons; element++)
        {
            if (Slot(Integer(MyWeaponKeys[element])) is { } weapon)
            {
                weapons.Add(weapon);
            }
        }

        return weapons;
    }

    /// <summary>Whether `m_hMyWeapons` has been received at all: false for a player out of the table's data.</summary>
    /// <returns>Whether its first element has a value.</returns>
    public bool SendsMyWeapons() => Integer(MyWeaponKeys[0]) is not null;

    /// <summary>
    /// Whether `m_hMyWearables`' size has been received at all: false in an era before it (measured on the gcor specimens:
    /// protocols 11 and 14 send `m_hMyWeapons` alone, 15 on both).
    /// </summary>
    /// <returns>Whether its size has a value.</returns>
    public bool SendsMyWearables() => WearableLengthKey() is not null;

    /// <summary>The key `m_hMyWearables`' size is stored under, found once; null until received.</summary>
    private string? WearableLengthKey()
    {
        // The size travels under the vector's `lengthproxy` member, so it is stored by PATH (B234), not by flat name.
        if (_wearableLengthKey is null)
        {
            foreach (string key in _properties.Keys)
            {
                if (key.EndsWith("m_hMyWearables.lengthproxy.lengthprop8", StringComparison.Ordinal))
                {
                    _wearableLengthKey = key;
                    break;
                }
            }
        }

        return _wearableLengthKey;
    }

    /// <summary>`m_hMyWearables`: every wearable the player has, as entity slots, up to the vector's length.</summary>
    /// <returns>The slots; empty when none were sent.</returns>
    /// <remarks>
    /// `SendPropUtlVector( m_hMyWearables, 8 )` on `DT_BasePlayer`: its elements under `_ST_m_hMyWearables_8`, its size
    /// under that table's `lengthproxy` member. An element at or past the size is a stale slot. The size's key is found
    /// once per entity and kept, because it carries the path above it.
    /// </remarks>
    public IReadOnlyList<int> MyWearables()
    {
        int length = WearableLengthKey() is { } lengthKey && _properties.TryGetValue(lengthKey, out PropertyValue sent) ? (int)sent.AsInt : 0;
        List<int> wearables = [];

        for (int element = 0; element < Math.Min(length, MaxWearables); element++)
        {
            if (Slot(Integer(MyWearableKeys[element])) is { } wearable)
            {
                wearables.Add(wearable);
            }
        }

        return wearables;
    }

    /// <summary>How deep in water the player is: 0 dry, 1 feet, 2 waist, 3 eyes.</summary>
    /// <returns>The level, or <c>null</c> when the recording never said.</returns>
    /// <remarks>
    /// **Waist deep is where the animation changes.** Both <c>HandleJumping</c> and
    /// <c>HandleSwimming</c> test <c>GetWaterLevel() >= WL_Waist</c> — a player who leaps into water
    /// stops mid-jump and swims rather than falling with their legs tucked.
    /// </remarks>
    public int? WaterLevel() => Integer($"{TfPlayerTable}.{WaterLevelProperty}");

    /// <summary>`m_flMaxspeed`, the player's current top speed — what `GetStepSoundVelocities` scales from.</summary>
    /// <remarks>`SendPropFloat( SENDINFO( m_flMaxspeed ), 12, SPROP_ROUNDDOWN, 0, 2048 )` on `DT_BasePlayer` (`player.cpp:8182`), sent for everyone.</remarks>
    public float? MaxSpeed() => Number($"{BasePlayerTable}.m_flMaxspeed");

    /// <summary>The entity slot a networked handle names, or null when it names nothing.</summary>
    /// <param name="handle">The raw networked value, or null when the property was never sent.</param>
    /// <returns>The entity index, or <c>null</c> for the invalid handle.</returns>
    /// <remarks>
    /// **The invalid test comes BEFORE the mask, which is Valve's order and not an arrangement of
    /// convenience.** <c>RecvProxy_IntToEHandle</c> (<c>client/recvproxy.cpp:90</c>) compares the
    /// whole word against <c>INVALID_NETWORKED_EHANDLE_VALUE</c> first, and only then takes the low
    /// <c>MAX_EDICT_BITS</c>. Masking first turns the invalid handle into 2047 — a legal index that
    /// names whatever entity occupies that slot — which is how 220 syringe projectiles were claimed
    /// as worn items by their owner.
    ///
    /// Internal so the rule can be asserted directly: the order of two operations is exactly the
    /// kind of thing that reads correctly and behaves wrongly.
    /// </remarks>
    internal static int? Slot(int? handle) =>
        handle is not { } raw || raw == InvalidHandle ? null : raw & ((1 << EdictBits) - 1);

    /// <summary>The invalid networked handle, as the engine defines it.</summary>
    /// <remarks>
    /// <c>(1 &lt;&lt; (MAX_EDICT_BITS + NUM_NETWORKED_EHANDLE_SERIAL_NUMBER_BITS)) - 1</c>, which is
    /// 11 + 10 bits. Exposed so a test can state the value rather than assume −1, which is what it
    /// is NOT.
    /// </remarks>
    internal static int NoHandle => InvalidHandle;

    /// <summary>The engine constants this decoder acts on, by their names in the SDK.</summary>
    /// <remarks>
    /// **Exposed so a conformance test can read the values the code uses, not copies of them.** A
    /// test asserting <c>0x020 == 0x020</c> against <c>const.h</c> proves nothing about this class;
    /// asserting <em>this</em> dictionary does. The names are the engine's, so the test needs no
    /// translation table and a rename here fails there.
    ///
    /// Every one of them is a value whose corruption is silent: a wrong <c>EF_NODRAW</c> bit hides
    /// or shows entities, a wrong <c>EF_BONEMERGE</c> parents a weapon to nothing, and a wrong
    /// <c>MAX_EDICT_BITS</c> masks a handle to the wrong slot — which resolves to a real, existing,
    /// different entity.
    /// </remarks>
    internal static IReadOnlyDictionary<string, int> EngineConstants =>
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["EF_NODRAW"] = NoDraw,
            ["EF_NOSHADOW"] = NoShadow,
            ["EF_NORECEIVESHADOW"] = NoReceiveShadow,
            ["EF_BONEMERGE"] = BoneMerge,
            ["EF_BONEMERGE_FASTCULL"] = BoneMergeFastCull,
            ["MAX_EDICT_BITS"] = EdictBits,
            ["NUM_NETWORKED_EHANDLE_SERIAL_NUMBER_BITS"] = SerialBits,
        };

    /// <summary>Which way the entity faces.</summary>
    /// <returns>Pitch, yaw and roll in degrees, or <c>null</c> when never sent.</returns>
    /// <remarks>
    /// **A QAngle is (pitch, yaw, roll)**, which is Valve's order and not the (x, y, z) the three
    /// components look like. Reading it positionally turns every prop in the map to face the wrong
    /// way — a picture that cannot be checked without already knowing the map.
    /// </remarks>
    public (float Pitch, float Yaw, float Roll)? Angles()
    {
        if (_properties.TryGetValue(
                $"{BaseEntityTable}.{AnglesProperty}", out PropertyValue angles) &&
            angles.Kind == PropertyValueKind.Vector)
        {
            return angles.AsVector;
        }

        // **The same rule as `Origin()`, and for the same classes** (B372). `CTFBaseRocket` declares
        // its own rotation beside its own origin — `RecvPropQAngles( RECVINFO_NAME(
        // m_angNetworkAngles, m_angRotation ) )`, `tf_weaponbase_rocket.cpp:44` — so a projectile's
        // facing arrives keyed `DT_TFBaseRocket.m_angRotation` and `DT_BaseEntity` never carries it.
        //
        // **Fixing the origin alone would have drawn every rocket at the identity rotation**: on
        // screen and pointing the wrong way, which is the failure that looks like a modelling fault
        // rather than a decode one ([[a-property-can-be-declared-by-any-table]]).
        string? declaring = null;
        long newest = long.MinValue;

        foreach ((string key, PropertyValue _) in _properties.Matching(AnglesKeys))
        {

            long when = Sequence(key);

            if (when > newest)
            {
                newest = when;
                declaring = key;
            }
        }

        return declaring is not null &&
            _properties.TryGetValue(declaring, out PropertyValue found) &&
            found.Kind == PropertyValueKind.Vector
                ? found.AsVector
                : SplitAngles();
    }

    /// <summary>
    /// The same, sent as `m_angRotation[0]` to `[2]` (B1089): a dropped ammo box and a rotating brush, which leave the base's out
    /// (`tf_ammo_pack.cpp:25-28`, `bmodels.cpp:588-595`), in every schema seen from 2010's build 4231 on; the older ones send one vector.
    /// </summary>
    /// <returns>The rotation, a number not sent yet at the new object's 0; null when none was.</returns>
    private (float Pitch, float Yaw, float Roll)? SplitAngles()
    {
        (float Pitch, float Yaw, float Roll)? angles = null;
        foreach ((string key, PropertyValue value) in _properties.Matching(SplitAnglesKeys))
        {
            if (value.Kind == PropertyValueKind.Float)
            {
                (float pitch, float yaw, float roll) = angles ?? default;
                angles = key[^2] switch
                {
                    '0' => (value.AsFloat, yaw, roll),
                    '1' => (pitch, value.AsFloat, roll),
                    _ => (pitch, yaw, value.AsFloat),
                };
            }
        }

        return angles;
    }

    /// <summary>Which animation the entity is playing.</summary>
    /// <returns>The sequence number, or <c>null</c> when the entity does not animate.</returns>
    /// <remarks>
    /// <c>c_baseanimating.cpp:173</c>. On <c>DT_BaseAnimating</c> rather than
    /// <c>DT_BaseEntity</c>, so only things that animate carry it — and null matters here, because
    /// sequence zero is a real animation, usually the idle one.
    /// </remarks>
    public int? AnimationSequence() => Integer($"{AnimatingTable}.{SequenceProperty}");

    /// <summary>Which alternative each of the model's body parts is showing.</summary>
    /// <returns>The packed body number, or <c>null</c> when the entity never sent one.</returns>
    /// <remarks>
    /// **One number holding a choice per body part.** A model's parts each offer alternatives — a
    /// capture point sign reading A, B or C, a player with a weapon drawn or holstered — and
    /// <c>m_nBody</c> packs one selection per part into a single integer, mixed-radix: part N's
    /// choice is <c>(body / base) % nummodels</c>, where <c>base</c> is that part's place value
    /// (<c>GetBodygroup</c>, <c>shared/animation.cpp:876</c>).
    ///
    /// Null rather than zero when absent, because zero is a real body number meaning "every part
    /// shows its first alternative" and an entity that never sent one is a different thing from an
    /// entity that sent zero — even though both draw the same, which is exactly why collapsing them
    /// would hide a decode that missed the property.
    /// </remarks>
    public int? Body() => Integer($"{AnimatingTable}.{BodyProperty}");

    /// <summary>Which material family the model draws with, when it says.</summary>
    /// <returns><c>m_nSkin</c>, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **Absent means skin 0**, which is the model's first family and a perfectly ordinary value —
    /// so a caller must not treat null as "unknown, leave it alone". That ambiguity is exactly what
    /// hid this field's absence for a month: the default and the common case are the same number.
    /// </remarks>
    public int? Skin() => Integer($"{AnimatingTable}.{SkinProperty}");

    /// <summary>Whether the entity is alive, when it says.</summary>
    /// <returns><c>m_lifeState</c>, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **<c>DT_BasePlayer</c>, not the local-player table**, so it is present for every player in
    /// any recording — unlike <c>m_vecVelocity</c>, which only its owner receives.
    ///
    /// Values from <c>const.h</c>: 0 alive, 1 dying, 2 dead, 3 respawnable, 4 discard body.
    ///
    /// **Absent means ALIVE**, because zero is the default and a delta-compressed format only
    /// sends what changed. Reading absence as "unknown, so do not draw" would hide every player
    /// who had not died yet.
    /// </remarks>
    public int? LifeState() => Integer($"{BasePlayerTable}.{LifeStateProperty}");

    /// <summary>What the player is watching through, when it says.</summary>
    /// <returns><c>m_iObserverMode</c>, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **<c>DT_BasePlayer</c> proper, not <c>DT_LocalPlayerExclusive</c>** — verified in
    /// <c>player.cpp:8184</c>, where it sits between <c>m_fFlags</c> and <c>m_hObserverTarget</c>
    /// and above the <c>"localdata"</c> table. So it arrives for every player in any recording,
    /// which is what makes it usable on a SourceTV demo as well as a point-of-view one.
    ///
    /// Three bits unsigned, which is exactly enough for the eight values <c>shareddefs.h:492</c>
    /// defines — nothing the enum can hold is unrepresentable on the wire.
    ///
    /// **Absent means <c>OBS_MODE_NONE</c>**, because zero is the default and a delta-compressed
    /// format only sends what changed. A recording that never mentions the field is a recording of
    /// someone who never observed, not an unknown — the same rule as <see cref="LifeState"/>, and
    /// the reason a caller must not treat null as "refuse to answer".
    ///
    /// The companion field is <see cref="ObserverTargetHandle"/>.
    /// </remarks>
    public int? ObserverMode()
    {
        int? sent = Integer($"{BasePlayerTable}.{ObserverModeProperty}");

        return HasOldObserverModes && sent == ObserverModes.PointOfInterest ? ObserverModes.Roaming : sent;
    }

    /// <summary>`m_Shared.m_hDisguiseTarget` raw, serial included; null when unsent.</summary>
    public int? DisguiseTargetHandle() => Integer($"{PlayerSharedTable}.m_hDisguiseTarget");

    /// <summary>`m_hObserverTarget` raw, serial included, for <see cref="EntityStateTable.Resolve"/> (B873 review 2).</summary>
    /// <remarks>`GetObserverTarget()` is an `EHANDLE`, which compares the serial against the slot's occupant.</remarks>
    public int? ObserverTargetHandle() => Integer($"{BasePlayerTable}.m_hObserverTarget");

    /// <summary>The entity's render colour and alpha, when it says.</summary>
    /// <returns><c>m_clrRender</c> as a packed <c>color32</c>, or <c>null</c> when never sent.</returns>
    /// <remarks>
    /// **A <c>color32</c> squeezed into a 32-bit int** — <c>SendPropInt(SENDINFO(m_clrRender), 32,
    /// SPROP_UNSIGNED)</c> (<c>baseentity.cpp:279</c>). The struct is <c>byte r, g, b, a</c>
    /// (<c>tier0/basetypes.h:248</c>), so on a little-endian machine the red is the LOW byte and the
    /// alpha the high one. Getting that round the wrong way tints every entity and leaves the alpha
    /// reading as a colour channel, which looks like a lighting fault rather than a decode one.
    ///
    /// **Absent means opaque white**, <c>255,255,255,255</c>, which is what an entity that never
    /// mentions the field is: unmodulated and fully solid. `RenderAlpha` applies that default so a
    /// caller does not have to.
    /// </remarks>
    public int? RenderColor() =>
        Integer($"{BaseEntityTable}.{RenderColorProperty}") ?? Integer($"{BeamTable}.{RenderColorProperty}");

    /// <summary>The alpha byte of <see cref="RenderColor"/>, defaulting to opaque.</summary>
    /// <remarks>
    /// **Not nullable, because the default IS the answer.** A delta-compressed format sends only
    /// what changed, and an entity nobody has tinted is opaque — treating absence as unknown would
    /// make every ordinary entity a special case at the call site
    /// (`docs/memory/sentinels-conflate-unknown-with-answer.md`).
    /// </remarks>
    public byte RenderAlpha() =>
        RenderColor() is { } packed ? (byte)((packed >> 24) & 0xFF) : (byte)255;

    /// <summary>The red, green and blue of <see cref="RenderColor"/>, defaulting to white.</summary>
    /// <returns>The low three bytes of the packed <c>color32</c>, red first.</returns>
    /// <remarks>
    /// **What a SPRITE draws with** (B391). `CSprite::DrawModel` passes <c>m_clrRender-&gt;r/g/b</c> as
    /// the color and its brightness as the alpha (`Sprite.cpp:795-806`), so a sprite reads exactly the
    /// part of this field <see cref="RenderAlpha"/> leaves behind. Red is the LOW byte, as there.
    ///
    /// **Named RGB because <see cref="RenderColor"/> is taken** — it returns the packed field, alpha
    /// included — and the pose's `RenderColor` is these three bytes alone.
    ///
    /// **Absent is white**, for the reason absent alpha is opaque: an untinted entity is the ordinary
    /// case rather than an unknown.
    /// </remarks>
    public (byte Red, byte Green, byte Blue) RenderRgb() =>
        RenderColor() is { } packed
            ? ((byte)(packed & 0xFF), (byte)((packed >> 8) & 0xFF), (byte)((packed >> 16) & 0xFF))
            : ((byte)255, (byte)255, (byte)255);

    /// <summary>Which effect animates the entity's alpha, when it says.</summary>
    /// <returns><c>m_nRenderFX</c>, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// Eight bits unsigned (<c>baseentity.cpp:276</c>). **Absent means <c>kRenderFxNone</c>**, which
    /// is zero and by far the common case — almost nothing in a match pulses or strobes.
    /// </remarks>
    public int? RenderFx() =>
        Integer($"{BaseEntityTable}.{RenderFxProperty}") ?? Integer($"{BeamTable}.{RenderFxProperty}");

    /// <summary>The distance at which this entity starts fading out.</summary>
    /// <returns><c>m_fadeMinDist</c>, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **Absent means no fade, and so does zero** — <c>ComputeDistanceFade</c>'s first branch is
    /// <c>(flMinDist &lt;= 0) &amp;&amp; (flMaxDist &lt;= 0)</c>. A NEGATIVE value is meaningful and
    /// common: it means "start fading 400 units before the maximum", and 28 entities in the 2013
    /// foundry demo send exactly <c>-1</c>.
    /// </remarks>
    public float? FadeMinimumDistance() => Number($"{AnimatingTable}.m_fadeMinDist");

    /// <summary>The distance beyond which this entity is invisible.</summary>
    /// <returns><c>m_fadeMaxDist</c>, or <c>null</c> when it was never sent.</returns>
    public float? FadeMaximumDistance() => Number($"{AnimatingTable}.m_fadeMaxDist");

    /// <summary>The scale this entity's screen fades divide its projected width by (B717).</summary>
    /// <returns><c>m_flFadeScale</c>, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// <c>SendPropFloat( SENDINFO( m_flFadeScale ), 0, SPROP_NOSCALE )</c> (`baseanimating.cpp:265`), the <c>fadescale</c>
    /// keyvalue. <c>CBaseAnimating</c>'s constructor sets 0 (`baseanimating.cpp:334`), so players and wearables send 0; a
    /// breakable prop (`props.cpp:819`) and a ragdoll prop (`physics_prop_ragdoll.cpp:276`) set 1, and <c>DisableAutoFade</c>
    /// zeroes it (`props.cpp:935`). It reaches only the two screen fades of <c>UTIL_ComputeEntityFade</c>
    /// (`cdll_util.cpp:1103-1160`), never the distance fade. **Absent is 0**, which turns both off: the client's constructor
    /// leaves it as the zeroed allocation (`c_baseanimating.cpp:673-748`).
    /// </remarks>
    public float? FadeScale() => Number($"{AnimatingTable}.m_flFadeScale");

    /// <summary>Where an areaportal window starts becoming solid (B358).</summary>
    /// <returns><c>m_flFadeStartDist</c>, or <c>null</c> when this is not one.</returns>
    /// <remarks>
    /// **Its own send table, not <c>DT_BaseAnimating</c>'s fade pair.** `DT_FuncAreaPortalWindow`
    /// (<c>func_areaportalwindow.cpp:22</c>) sends three floats of its own, and they mean the
    /// opposite of `m_fadeMinDist`: a prop fades OUT with distance, a portal window fades IN,
    /// becoming an opaque panel far away so the areaportal can cull the room behind it.
    ///
    /// **Null is the whole test for "is this a portal window".** Only that class sends these, so a
    /// present value identifies the entity as well as configuring it — no class-name match needed.
    /// </remarks>
    public float? PortalFadeStartDistance() =>
        Number($"{AreaPortalWindowTable}.m_flFadeStartDist");

    /// <summary>Where an areaportal window becomes fully solid.</summary>
    /// <returns><c>m_flFadeDist</c>, or <c>null</c> when this is not one.</returns>
    public float? PortalFadeDistance() => Number($"{AreaPortalWindowTable}.m_flFadeDist");

    /// <summary>The most transparent an areaportal window may become.</summary>
    /// <returns><c>m_flTranslucencyLimit</c>, or <c>null</c> when this is not one.</returns>
    /// <remarks>
    /// **Zero on every window `koth_harvest_final` ships**, which is what makes the panel vanish
    /// entirely at close range rather than merely thinning. A value above zero is smoked glass.
    /// </remarks>
    public float? PortalTranslucencyLimit() =>
        Number($"{AreaPortalWindowTable}.m_flTranslucencyLimit");

    /// <summary>How big an entity sprite is drawn — <c>m_flSpriteScale</c> (B378).</summary>
    /// <returns>The scale, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **The multiplier on the sprite's own extents**, which is what `DrawSpriteModel` scales the quad
    /// by: <c>VectorMA( origin, psprite-&gt;GetDown() * scale, up, vec_a )</c> and its three siblings
    /// (`c_sprite.cpp:45`). Whether that is world units or a multiple of the material's size is
    /// <see cref="SpriteScaleIsWorldSpace"/>'s question.
    ///
    /// **Eight bits, rounded UP, between zero and `MAX_SPRITE_SCALE`** outside HL2 —
    /// <c>SendPropFloat( SENDINFO(m_flSpriteScale), 8, SPROP_ROUNDUP, 0.0f, MAX_SPRITE_SCALE )</c>
    /// (`Sprite.cpp:139`) — so a TF2 sprite's scale is quantised on the wire and an exact comparison
    /// against a map's authored value will not hold.
    ///
    /// **Absent means the entity never said**, and the caller decides: `CSprite`'s constructor leaves
    /// it at 1, so one is the value to fall back to rather than zero, which `DrawSpriteModel` treats
    /// as "unset" and replaces with 1 anyway (<c>if ( fscale &gt; 0 ) scale = fscale; else scale =
    /// 1.0f;</c>).
    /// </remarks>
    public float? SpriteScale() => Number($"{SpriteTable}.m_flSpriteScale");

    /// <summary>How bright an entity sprite is drawn — <c>m_nBrightness</c> (B378).</summary>
    /// <returns>Zero to 255, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **This is the sprite's ALPHA, not the render colour's.** `CSprite::DrawModel` passes
    /// `GetRenderBrightness()` into `DrawSprite`'s `alpha` argument while passing
    /// `m_clrRender-&gt;r/g/b` separately (`Sprite.cpp:753`), so a sprite ignores the alpha byte of
    /// `m_clrRender` that every other entity uses. Eight bits unsigned (`Sprite.cpp:152`).
    ///
    /// **`GetRenderBrightness` ramps it** when <c>m_flBrightnessTime</c> is non-zero, interpolating
    /// from `m_nStartBrightness` to `m_nDestBrightness`. Neither endpoint is networked; the client
    /// builds both from the changes it sees, and so does <see cref="SpriteRamp"/>.
    /// </remarks>
    public int? SpriteBrightness() => Integer($"{SpriteTable}.m_nBrightness");

    /// <summary>Which frame of an animated sprite is showing — <c>m_flFrame</c> (B378).</summary>
    /// <returns>The frame, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **A float, and rounded DOWN on the wire** — <c>SendPropFloat( SENDINFO(m_flFrame), 20,
    /// SPROP_ROUNDDOWN, 0.0f, 256.0f )</c> (`Sprite.cpp:150`) — because `CEngineSprite::GetMaterial`
    /// takes it as a frame index into the sprite's own sheet. It is networked rather than derived,
    /// so unlike a `prop_dynamic`'s cycle nothing has to advance it.
    /// </remarks>
    public float? SpriteFrame() => Number($"{SpriteTable}.m_flFrame");

    /// <summary>How fast an animated sprite plays — <c>m_flSpriteFramerate</c> (B378).</summary>
    /// <returns>Frames a second, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// Eight bits, rounded up, zero to 60 (`Sprite.cpp:149`). **Zero is the ordinary case**: a glow
    /// does not animate, and the server advances `m_flFrame` itself through `AnimateThink` for the
    /// ones that do — so this is carried for completeness rather than because the client integrates
    /// it.
    /// </remarks>
    public float? SpriteFramerate() => Number($"{SpriteTable}.m_flSpriteFramerate");

    /// <summary>How big the sprite's occlusion proxy is — <c>m_flGlowProxySize</c> (B378).</summary>
    /// <returns>The proxy size, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **The quad a glow's visibility is QUERIED with, not the quad it is drawn as.**
    /// `CSprite::GlowBlend` passes it to <c>params.Init( entorigin, m_flGlowProxySize, aspect )</c>
    /// and the result scales the whole sprite's colour (`c_sprite.cpp:210`) — where the base
    /// `C_SpriteRenderer::GlowBlend` uses `PIXELVIS_DEFAULT_PROXY_SIZE` instead, which is the
    /// override that makes this field mean anything.
    ///
    /// Six bits, rounded up, zero to `MAX_GLOW_PROXY_SIZE` (`Sprite.cpp:143`).
    /// </remarks>
    public float? SpriteGlowProxySize() => Number($"{SpriteTable}.m_flGlowProxySize");

    /// <summary>Whether the sprite's scale is world units — <c>m_bWorldSpaceScale</c> (B378).</summary>
    /// <returns>The flag, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **It changes what <see cref="SpriteScale"/> MEANS, which is why it is not a detail.** When set,
    /// `CSprite::DrawModel` divides the scale by the material's smaller dimension —
    /// <c>renderscale /= MIN( psprite-&gt;GetWidth(), psprite-&gt;GetHeight() )</c> (`Sprite.cpp:753`) —
    /// so the number is a size in world units; when clear it is a multiple of the sprite's own
    /// extents. `GetRenderBounds` makes the same split from the other side, multiplying by
    /// <c>MAX( width, height )</c> only when the flag is clear.
    /// </remarks>
    public bool? SpriteScaleIsWorldSpace() =>
        Integer($"{SpriteTable}.m_bWorldSpaceScale") is { } set ? set != 0 : null;

    /// <summary>The sprite's HDR colour multiplier — <c>m_flHDRColorScale</c> (B378).</summary>
    /// <returns>The scale, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// Written into the material's <c>$HDRCOLORSCALE</c> before the quad is drawn
    /// (`c_sprite.cpp:45`), so it is a per-entity override of a material variable rather than
    /// anything about geometry — the same shape as a material proxy
    /// (`docs/memory/material-variables-split-three-ways.md#a-proxy-is-per-entity-per-draw`).
    /// Unscaled on the wire, zero to 100 (`Sprite.cpp:145`).
    /// </remarks>
    public float? SpriteHdrColourScale() => Number($"{SpriteTable}.m_flHDRColorScale");

    /// <summary>How long a sprite's change of scale ramps — <c>m_flScaleTime</c>, unscaled (`Sprite.cpp:135`).</summary>
    /// <returns>Seconds, or <c>null</c> when it was never sent.</returns>
    public float? SpriteScaleTime() => Number($"{SpriteTable}.m_flScaleTime");

    /// <summary>How long a sprite's change of brightness ramps — <c>m_flBrightnessTime</c>, unscaled (`Sprite.cpp:152`).</summary>
    /// <returns>Seconds, or <c>null</c> when it was never sent.</returns>
    public float? SpriteBrightnessTime() => Number($"{SpriteTable}.m_flBrightnessTime");

    /// <summary>The entity a sprite is drawn at — <c>m_hAttachedToEntity</c> (`Sprite.cpp:133`).</summary>
    /// <returns>The handle, or <c>null</c> when it was never sent.</returns>
    public int? SpriteAttachedTo() => Integer($"{SpriteTable}.m_hAttachedToEntity");

    /// <summary>The attachment a sprite is drawn at — <c>m_nAttachment</c>, eight bits (`Sprite.cpp:134`).</summary>
    /// <returns>The attachment, or <c>null</c> when it was never sent.</returns>
    public int? SpriteAttachment() => Integer($"{SpriteTable}.m_nAttachment");

    /// <summary>Which blend mode the entity draws with, when it says.</summary>
    /// <returns><c>m_nRenderMode</c>, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// Eight bits unsigned (<c>baseentity.cpp:277</c>). **Absent means <c>kRenderNormal</c>**, and
    /// that default is load-bearing rather than incidental: `ComputeFxBlend`'s default branch
    /// answers 255 for <c>kRenderNormal</c> and the colour's alpha for anything else, so reading
    /// absence as some other mode would make every untouched entity translucent.
    /// </remarks>
    public int? RenderMode() =>
        Integer($"{BaseEntityTable}.{RenderModeProperty}") ?? Integer($"{BeamTable}.{RenderModeProperty}");

    /// <summary>The player's engine flags, when they were sent.</summary>
    /// <returns><c>m_fFlags</c>, or <c>null</c> when it was never sent.</returns>
    /// <remarks>
    /// **What a player's animation has to be computed FROM, because none of it is sent.**
    /// <c>tf_player.cpp:771</c> excludes <c>m_nSequence</c> from a player's send table, along with
    /// <c>m_flCycle</c>, <c>m_flPoseParameter</c>, <c>m_flPlaybackRate</c> and <c>m_nBody</c> — the
    /// client computes the whole lot. Measured on a real match: across 13 player entities,
    /// <c>m_nSequence</c> appears zero times while <c>m_fFlags</c> appears on all thirteen.
    ///
    /// **Which recordings carry it, and this is the part worth knowing.** The send prop lives in
    /// <c>DT_LocalPlayerExclusive</c> (<c>player.cpp:8183</c>), so a live client receives it for
    /// itself alone — and a POV demo therefore carries it only for the recorder. A SourceTV
    /// recording carries it for EVERY player, because an HLTV client is sent the full snapshot
    /// rather than a per-client filtered one; the director has to be able to cut to anybody.
    ///
    /// So a caller must handle absence rather than assume: on a POV demo this is null for every
    /// player but one, and the animation falls back to what speed alone can say.
    ///
    /// Bits from <c>const.h</c>: <c>FL_ONGROUND</c> 1 and <c>FL_DUCKING</c> 2 in every era; the rest depend on which list
    /// the demo was written with — <see cref="PlayerFlagLayout"/>.
    /// </remarks>
    public int? Flags() => Integer($"{BasePlayerTable}.{FlagsProperty}");

    /// <summary>How far through its animation the entity is, from 0 to 1.</summary>
    /// <returns>The cycle, or <c>null</c> when the entity does not animate.</returns>
    /// <remarks><c>c_baseanimating.cpp:152</c>.</remarks>
    public float? Cycle() => Number($"{ServerAnimationTable}.{CycleProperty}");

    /// <summary>How fast the animation runs, where 1 is its authored speed.</summary>
    /// <returns>The rate, or <c>null</c> when never sent.</returns>
    /// <remarks><c>c_baseanimating.cpp:186</c>.</remarks>
    public float? PlaybackRate() => Number($"{AnimatingTable}.{PlaybackRateProperty}");

    /// <summary>How much larger or smaller than authored the model is drawn.</summary>
    /// <returns>The scale, or <c>null</c> when never sent.</returns>
    /// <remarks>
    /// **Null rather than 1, and the caller supplies the default.** Answering zero for an absent
    /// property would draw the model at no size at all, which reads as a renderer that dropped it
    /// rather than as a property that never arrived.
    ///
    /// **Two wire names, one value, and the engine declares both receivers**
    /// (<c>game/client/c_baseanimating.cpp:180</c>):
    ///
    /// <code>
    /// RecvPropFloat(RECVINFO(m_flModelScale)),
    /// RecvPropFloat(RECVINFO_NAME(m_flModelScale, m_flModelWidthScale)), // for demo compatibility only
    /// </code>
    ///
    /// <c>RECVINFO_NAME</c> takes the WIRE name second, so <c>m_flModelWidthScale</c> is what TF2
    /// called this property before 2013 — and Valve's comment names demos as the reason the old
    /// receiver is still there. **The corpus splits exactly on that line**: the 2007, 2008, 2009 and
    /// 2011 era specimens declare only <c>m_flModelWidthScale</c>, while the 2013 build and z1800
    /// declare only <c>m_flModelScale</c>. Reading one name meant every entity in every pre-2013
    /// demo drew at the caller's default of 1 (B271) — including a mini-sentry, which is 0.75.
    ///
    /// The modern name is preferred when both arrive, matching the order the receivers are declared
    /// in. No corpus demo sends both.
    /// </remarks>
    public float? ModelScale() =>
        Number($"{AnimatingTable}.{ModelScaleProperty}")
        ?? Number($"{AnimatingTable}.{LegacyModelScaleProperty}");

    /// <summary>TF2's three per-BONE scales, distinct from the whole-model one above.</summary>
    /// <returns>Head, torso and hand scale; each null when the demo did not send it.</returns>
    /// <remarks>
    /// **`RecvPropFloat` on `DT_TFPlayer`** (`c_tf_player.cpp:539`), and
    /// `C_TFPlayer::BuildTransformations` runs all three unconditionally at its end
    /// (`c_tf_player.cpp:8815`) — the call is not gated, the VALUE is what makes it a no-op.
    ///
    /// **Nothing read these until B312, and no measurement could have found them.** Each defaults
    /// to 1, and a field that multiplies a scale and defaults to one draws an identical picture when
    /// ignored — so every rendering comparison agreed and every count matched. That is exactly what
    /// happened to `m_flPlaybackRate`, decoded and retained and unit-tested while every animation
    /// played at rate 1.
    ///
    /// **On `DT_TFPlayer` rather than a local/non-local exclusive**, so they arrive for every
    /// player rather than only for the recorder — unlike the origin, which splits.
    /// </remarks>
    /// <summary>Everything a corpse says about itself — <c>DT_TFRagdoll</c>.</summary>
    /// <returns>The fields, each null when this entity is not a ragdoll or did not send one.</returns>
    /// <remarks>
    /// **`DT_TFRagdoll` is `NOBASE`** — `IMPLEMENT_CLIENTCLASS_DT_NOBASE( C_TFRagdoll, DT_TFRagdoll,
    /// CTFRagdoll )` — so it inherits nothing and carries no `m_nModelIndex`, no `m_nSkin`, no
    /// `m_nBody` and no `m_angRotation`. **That is why every corpse in every demo is invisible
    /// here**: a prop path asks for a model index, gets none, and correctly draws nothing. 299
    /// `CTFRagdoll` entities in one match, all decoded, none described
    /// (`docs/PARITY-AUDIT.md` #4).
    ///
    /// **The client BUILDS the missing fields in `CreateTFRagdoll`** (`c_tf_player.cpp:691`), which
    /// is why that function is forty branches long — the model from the class, the skin from the
    /// team, the body off the player. Everything it needs is on this table, which is what makes the
    /// gap reproducible rather than lost.
    ///
    /// **Read here rather than resolved here.** Turning a class number into `models/player/spy.mdl`
    /// needs the game install, which is the Scene layer's job and not Core's — the same split a
    /// player already uses.
    /// </remarks>
    public (int? Class, int? Team, bool Gib, bool Burning, bool FeignDeath, bool WasDisguised)
        Ragdoll() =>
        (Integer($"{RagdollTable}.m_iClass"),
         Integer($"{RagdollTable}.m_iTeam"),
         Integer($"{RagdollTable}.m_bGib") is int and not 0,
         Integer($"{RagdollTable}.m_bBurning") is int and not 0,
         Integer($"{RagdollTable}.m_bFeignDeath") is int and not 0,
         Integer($"{RagdollTable}.m_bWasDisguised") is int and not 0);

    /// <summary>Whether a corpse was on the ground when it was made — <c>m_bOnGround</c>.</summary>
    /// <returns>True when the flag is set.</returns>
    /// <remarks>
    /// **It vetoes the death animation, which is its only use in `CreateTFRagdoll`:**
    /// <c>if ( !m_bOnGround &amp;&amp; bPlayDeathAnim &amp;&amp; !bPlayDeathInAir ) bPlayDeathAnim = false;</c>
    /// (`c_tf_player.cpp:838-839`), under Valve's own comment *"Don't play most death anims in the
    /// air (headshot, etc)"* — a body already falling should not stand up to be shot again.
    /// </remarks>
    public bool RagdollOnGround() => Integer($"{RagdollTable}.m_bOnGround") is int and not 0;

    /// <summary>Whether this corpse turned to gold — <c>m_bGoldRagdoll</c>.</summary>
    /// <returns>True when the flag is set.</returns>
    /// <remarks>
    /// A Saxxy or Golden Wrench kill. **Absent from older tables**: the 2014 era specimen's
    /// `DT_TFRagdoll` carries no such property at all, so this reads false there — which is what
    /// that era's client saw too, since the field did not exist to be sent.
    /// </remarks>
    public bool RagdollGold() => Integer($"{RagdollTable}.m_bGoldRagdoll") is int and not 0;

    /// <summary>Whether this corpse fades out, a Your Eternal Reward victim's — <c>m_bCloaked</c> (`c_tf_player.cpp:530`).</summary>
    /// <returns>True when the flag is set.</returns>
    public bool RagdollCloaked() => Integer($"{RagdollTable}.m_bCloaked") is int and not 0;

    /// <summary>Whether this corpse was shocked — <c>m_bElectrocuted</c> (`c_tf_player.cpp:526`).</summary>
    /// <returns>True when the flag is set.</returns>
    public bool RagdollElectrocuted() => Integer($"{RagdollTable}.m_bElectrocuted") is int and not 0;

    /// <summary>Whether this corpse burns to ash — <c>m_bBecomeAsh</c> (`c_tf_player.cpp:531`).</summary>
    /// <returns>True when the flag is set.</returns>
    public bool RagdollAsh() => Integer($"{RagdollTable}.m_bBecomeAsh") is int and not 0;

    /// <summary>Whether this corpse froze — <c>m_bIceRagdoll</c>.</summary>
    /// <returns>True when the flag is set.</returns>
    /// <remarks>A Spy-cicle backstab. Absent from older tables, like the gold flag beside it.</remarks>
    public bool RagdollIce() => Integer($"{RagdollTable}.m_bIceRagdoll") is int and not 0;

    /// <summary>Where a corpse came to rest — <c>m_vecRagdollOrigin</c>.</summary>
    /// <returns>The position, or null when this entity sent none.</returns>
    /// <remarks>
    /// **Its own property, because the table has no <c>m_vecOrigin</c> to inherit.** A reader
    /// falling back to <see cref="Origin"/> for a ragdoll finds nothing and places the corpse at
    /// the world origin, which is the plausible-wrong answer this format specialises in.
    /// </remarks>
    public (float X, float Y, float Z)? RagdollOrigin() => RagdollVector("m_vecRagdollOrigin");

    /// <summary>The impulse the kill put into the corpse — <c>m_vecForce</c>.</summary>
    /// <returns>The force, or null when this entity sent none.</returns>
    /// <remarks>
    /// **One of the three initial conditions a TF2 corpse is simulated from, and the only one that
    /// makes a death look like the weapon that caused it.** `RagdollCreate` applies it at the bone
    /// the damage landed on and then spreads it over every other body by mass share
    /// (`ragdoll_shared.cpp:661-681`):
    ///
    /// <code>
    /// ragdoll.list[forceBone].pObject-&gt;ApplyForceCenter( nudgeForce );
    /// ragdoll.list[forceBone].pObject-&gt;GetPosition( &amp;forcePosition, NULL );
    /// …
    /// float scale = ragdoll.list[i].pObject-&gt;GetMass() / totalMass;
    /// ragdoll.list[i].pObject-&gt;ApplyForceOffset( scale * nudgeForce, forcePosition );
    /// </code>
    ///
    /// **The header says what the units are**: *"force vector is direction &amp; magnitude of impulse
    /// kg in / s"* (`vphysics_interface.h:803`), so it is an impulse rather than a force and the
    /// velocity it produces is it divided by the body's mass.
    ///
    /// **It is also multiplied by 100 for a kart death** — `if ( m_iDamageCustom ==
    /// TF_DMG_CUSTOM_KART ) m_vecForce *= 100.0f;` (`c_tf_player.cpp:873`) — which is applied where
    /// the corpse is built rather than here, because this returns what the wire carried.
    /// </remarks>
    public (float X, float Y, float Z)? RagdollForce() => RagdollVector("m_vecForce");

    /// <summary>How fast the corpse was already travelling — <c>m_vecRagdollVelocity</c>.</summary>
    /// <returns>The velocity, or null when this entity sent none.</returns>
    /// <remarks>
    /// **Separate from the kill's force, and it is the player's own motion.** `CreateTFRagdoll`
    /// slams it onto the corpse — `SetAbsVelocity( m_vecRagdollVelocity )` (`c_tf_player.cpp:774`
    /// and `:800`) — in both the local-player branch and the ordinary one, so it applies to every
    /// corpse in a SourceTV recording.
    ///
    /// **This is not the same thing as `RagdollApplyAnimationAsVelocity`**, which derives a
    /// per-BODY velocity from two poses 0.05 s apart. That one gives a limb its own motion; this
    /// gives the whole corpse the player's.
    /// </remarks>
    public (float X, float Y, float Z)? RagdollVelocity() => RagdollVector("m_vecRagdollVelocity");

    /// <summary>Which body the kill's force landed on — <c>m_nForceBone</c>.</summary>
    /// <returns>The bone index, or null when this entity sent none.</returns>
    /// <remarks>
    /// **It selects an ELEMENT, not a bone, by the time the solver sees it** — `RagdollCreate` uses
    /// it as `ragdoll.list[forceBone]` and guards with `if ( forceBone &gt;= 0 &amp;&amp; forceBone &lt;
    /// ragdoll.listCount )` (`ragdoll_shared.cpp:660`). A value outside that range applies the force
    /// to nobody, and Valve's own `Assert( forceBone &lt; ragdoll.listCount )` above it is compiled
    /// out of a release build.
    ///
    /// **Negative is a real value and means "no bone".** The engine's guard admits it and the
    /// centre-of-mass push is simply skipped, leaving only the offset spread — which is why this
    /// returns the number rather than clamping it.
    /// </remarks>
    public int? RagdollForceBone() => Integer($"{RagdollTable}.m_nForceBone");

    /// <summary>A whole three-component vector property, or null when this entity sent none of that shape.</summary>
    /// <param name="key">The flattened property name.</param>
    /// <returns>The vector.</returns>
    public (float X, float Y, float Z)? Vector(string key) =>
        _properties.TryGetValue(key, out PropertyValue at) && at.Kind == PropertyValueKind.Vector ? at.AsVector : null;

    /// <summary>One of the corpse table's vectors, in whichever shape its era sent.</summary>
    /// <param name="name">The property name on <c>DT_TFRagdoll</c>.</param>
    /// <returns>The vector, or null when this entity sent none.</returns>
    /// <remarks>
    /// **A whole three-component vector, unlike a player's**, whose horizontal pair and height
    /// travel separately in the modern shape. `SendPropVector( SENDINFO( m_vecRagdollOrigin ) )` has
    /// no `[2]` companion, so the split that catches a player reader does not apply — and a reader
    /// that assumed it did would read a height that was never sent.
    ///
    /// **Shared by all three of the corpse's vectors** because they are declared the same way:
    /// `m_vecRagdollOrigin`, `m_vecForce` and `m_vecRagdollVelocity` are consecutive
    /// `RecvPropVector` entries in `DT_TFRagdoll` (`c_tf_player.cpp:518-521`), so one of them
    /// arriving split means all of them do.
    /// </remarks>
    private (float X, float Y, float Z)? RagdollVector(string name)
    {
        if (!_properties.TryGetValue($"{RagdollTable}.{name}", out PropertyValue at))
        {
            return null;
        }

        return at.Kind switch
        {
            PropertyValueKind.Vector => at.AsVector,
            PropertyValueKind.VectorXY =>
                (at.AsVectorXY.X, at.AsVectorXY.Y, Number($"{RagdollTable}.{name}[2]") ?? 0f),
            _ => null,
        };
    }

    /// <summary>How this corpse was made — <c>m_iDamageCustom</c>.</summary>
    /// <returns>A <c>TF_DMG_CUSTOM_*</c> ordinal, or null when this entity sent none.</returns>
    /// <remarks>
    /// **The whole death-animation question turns on this one integer**, and it excludes far more
    /// than it admits. `CTFPlayerShared::GetSequenceForDeath` is a `switch` on it with two cases and
    /// no default (`tf_player_shared.cpp:13425-13456`): headshot, decapitation and their taunt
    /// variants get `primary_death_headshot`, backstab gets `primary_death_backstab`, and **every
    /// other death returns -1** — no animation at all, straight to physics.
    ///
    /// So the "25% of deaths play an animation" reading is wrong by a wide margin: 25% of the
    /// ELIGIBLE deaths do, and eligibility is only these.
    /// </remarks>
    public int? DamageCustom() => Integer($"{RagdollTable}.m_iDamageCustom");

    /// <summary>Which player this corpse was — <c>m_hPlayer</c>.</summary>
    /// <returns>The raw handle, or null when this entity sent none.</returns>
    /// <remarks>
    /// **The corpse's ANGLES come from here and from nowhere else.** `DT_TFRagdoll` is `NOBASE`, so
    /// there is no `m_angRotation` on it; the client turns the corpse to face the way the player was
    /// facing — <c>SetAbsAngles( pPlayer-&gt;GetRenderAngles() )</c> (`c_tf_player.cpp:766`, and again
    /// at `:775` for the local-player branch). Without it every body in a match faces the same way.
    ///
    /// **Raw, because a handle is not an index** (B231). The low 11 bits of
    /// `INVALID_EHANDLE_INDEX` mask to 2047, which is a legitimate slot — so the caller resolves it
    /// through <c>EntityStateTable.Resolve</c> rather than masking, and gets null for a player who
    /// has since left rather than whoever now occupies 2047.
    /// </remarks>
    public int? RagdollPlayerHandle() => Integer($"{RagdollTable}.m_hPlayer");

    /// <summary>
    /// Which player this corpse was, under the name older builds send — <c>m_iPlayerIndex</c>.
    /// </summary>
    /// <returns>The player's entity index directly, or null when this entity sent none.</returns>
    /// <remarks>
    /// **TF2 renamed this field, and the two are not the same KIND of value** (B319). Measured on
    /// the corpus with the CLI's trace:
    ///
    /// | demo | field | values |
    /// |---|---|---|
    /// | `serveme-627619-stv-2026-08-07` | <c>m_hPlayer</c> | 24587, 174093, 311301, … |
    /// | `z1800` | <c>m_iPlayerIndex</c> | 2, 3, 4, 5, … |
    ///
    /// The first is a packed ehandle needing <c>EntityStateTable.Resolve</c>; the second is a player
    /// entity index used as it stands. Reading either one as the other gives a plausible number and
    /// the wrong player — index 24587 does not exist, and handle 3 resolves to whatever occupies
    /// slot 3 with serial 0.
    ///
    /// **`m_iPlayerIndex` is not in the published SDK at all**, not even as a `RECVINFO_NAME`
    /// alias, so nothing but a demo can date it. That is this project's premise working as intended
    /// (`docs/memory/the-demo-dates-its-own-fields.md`): the schema travels with the file, and the
    /// SDK is one build's snapshot.
    /// </remarks>
    public int? RagdollPlayerIndex() => Integer($"{RagdollTable}.m_iPlayerIndex");

    /// <summary>The table a corpse's own fields live on.</summary>
    private const string RagdollTable = "DT_TFRagdoll";

    public (float? Head, float? Torso, float? Hand) BoneScales() =>
        // A skeleton's is its own table's (`c_zombie.cpp:13-15`, B1343).
        (Number($"{TfPlayerTable}.m_flHeadScale") ?? Number("DT_Zombie.m_flHeadScale"),
         Number($"{TfPlayerTable}.m_flTorsoScale"),
         Number($"{TfPlayerTable}.m_flHandScale"));

    /// <summary>The three tables <see cref="Origin"/> reads, in declared order: each one's origin key and height key.</summary>
    private static readonly (string Origin, string Height)[] OriginKeys =
    [
        ($"{LocalOriginTable}.{OriginProperty}", $"{LocalOriginTable}.{OriginZProperty}"),
        ($"{NonLocalOriginTable}.{OriginProperty}", $"{NonLocalOriginTable}.{OriginZProperty}"),
        ($"{BaseEntityTable}.{OriginProperty}", $"{BaseEntityTable}.{OriginZProperty}"),
    ];

    /// <summary>The entity's world position, if it has sent one.</summary>
    /// <returns>The position, or <c>null</c> when no origin has arrived.</returns>
    /// <remarks>
    /// **Two tables carry this and which one is used depends on who is recording.** TF2 sends the
    /// recording client's position through <c>DT_TFLocalPlayerExclusive</c> and everyone else's
    /// through <c>DT_TFNonLocalPlayerExclusive</c>, so a reader that knows only one silently loses
    /// either the recorder or the entire rest of the server — with no error, because the other
    /// players are simply absent rather than wrong.
    ///
    /// **It is not safe to branch on recording mode, and the corpus is emphatic about it.** The
    /// obvious rule — point-of-view demos use the local table, SourceTV demos the non-local one —
    /// is false. Measured over the corpus: the 2013 SourceTV demo is 21 non-local against 2 local,
    /// while a modern demos.tf SourceTV recording is 12 local and 0 non-local. Most recordings are
    /// all-or-nothing one way or the other, and which way is not predictable from the mode. Both
    /// tables are always read.
    ///
    /// **The shape of the value changed between eras.** At protocol 11 <c>m_vecOrigin</c> is a
    /// full three-component vector. By 2013 Valve had split it into a two-component horizontal
    /// vector plus a separate scalar <c>m_vecOrigin[2]</c>, so height can delta independently of
    /// horizontal movement — a player running on flat ground then sends no Z at all. Both shapes
    /// are read, because a reader that knows only the modern one finds *no* position on a
    /// launch-era demo rather than a wrong one, which is invisible until players are counted.
    ///
    /// **Players are the special case, not the rule.** Projectiles, buildings and pickups send
    /// their position through <c>DT_BaseEntity</c>, which is checked last so a player's own
    /// exclusive tables win where both are present.
    ///
    /// Null rather than zero when absent: the world origin is a real place near the middle of
    /// every map, so returning it for "not known" invents a position and calls it data.
    /// </remarks>
    public (float X, float Y, float Z)? Origin()
    {
        // Most recently written first: see Sequence. A fixed order returns whichever table happens
        // to be listed first even when the other one was updated a thousand ticks later.
        //
        // **The keys are built once, not per call** (B407): this ran for every entity every tick and interpolated six strings a
        // time, 2 GB of them in one f12 load. The order is an insertion sort over the three, newest first, which keeps equal
        // sequences in declared order exactly as the `Array.Sort` it replaces did — that sorts arrays this small by insertion too.
        Span<long> written = [Sequence(OriginKeys[0].Origin), Sequence(OriginKeys[1].Origin), Sequence(OriginKeys[2].Origin)];
        Span<int> order = [0, 1, 2];

        for (int at = 1; at < order.Length; at++)
        {
            for (int back = at; back > 0 && written[order[back]] > written[order[back - 1]]; back--)
            {
                (order[back], order[back - 1]) = (order[back - 1], order[back]);
            }
        }

        foreach (int table in order)
        {
            if (!_properties.TryGetValue(OriginKeys[table].Origin, out PropertyValue origin))
            {
                continue;
            }

            // The launch-era shape: one three-component vector, position complete in itself.
            if (origin.Kind == PropertyValueKind.Vector)
            {
                return origin.AsVector;
            }

            // The modern shape: horizontal position here, height in its own property.
            if (origin.Kind == PropertyValueKind.VectorXY)
            {
                (float x, float y) = origin.AsVectorXY;
                return (x, y, Number(OriginKeys[table].Height) ?? 0f);
            }
        }

        // **Any table that DECLARES an origin, because the three above are not the only ones**
        // (B372). A class may declare `m_vecOrigin` in its own table rather than inherit
        // `DT_BaseEntity`'s, and the engine does not care which: `RECVINFO_NAME( m_vecNetworkOrigin,
        // m_vecOrigin )` binds the same proxy wherever it appears, so the property NAME is the
        // contract and the table is not ([[wire-names-are-strings]],
        // [[a-property-name-needs-its-declaring-table]]).
        //
        // **Every projectile in the game arrives this way and every one of them was dropped.**
        // `CTFBaseRocket` declares its own origin and angles (`tf_weaponbase_rocket.cpp:43`), so a
        // rocket's position was invisible to this method, the reader returned before making a
        // prop, and 3,846 rocket updates in `z1800` produced nothing to draw. The named tables are
        // still tried FIRST, because a player's local/non-local pair genuinely has a priority
        // between them that this fallback must not disturb.
        const string suffix = $".{OriginProperty}";
        string? declaring = null;
        long newest = long.MinValue;

        // The keys that end so, found again only when the entity holds another number of properties: none leaves but by `Forget`.
        if (_originDeclarers is not { } declarers || declarers.Of != _properties.Count)
        {
            declarers = (_properties.Count, [.. _properties.Keys.Where(static key => key.EndsWith(suffix, StringComparison.Ordinal))]);
            _originDeclarers = declarers;
        }

        foreach (string key in declarers.Keys)
        {
            long when = Sequence(key);

            if (when > newest)
            {
                newest = when;
                declaring = key;
            }
        }

        if (declaring is not null && _properties.TryGetValue(declaring, out PropertyValue found))
        {
            if (found.Kind == PropertyValueKind.Vector)
            {
                return found.AsVector;
            }

            if (found.Kind == PropertyValueKind.VectorXY)
            {
                (float x, float y) = found.AsVectorXY;

                string owner = declaring[..^suffix.Length];

                return (x, y, Number($"{owner}.{OriginZProperty}") ?? 0f);
            }
        }

        return null;
    }

    /// <summary><see cref="Origin"/>'s keys in tables other than the three it names, and how many properties they were found among.</summary>
    [StateCopy.NotCopied]
    private (int Of, string[] Keys)? _originDeclarers;

    /// <summary>Each eye-angle component's key in the local table and in the non-local one, built once (B407).</summary>
    private static readonly (string Local, string NonLocal) EyePitchKeys =
        ($"{LocalOriginTable}.{EyeAnglesPitch}", $"{NonLocalOriginTable}.{EyeAnglesPitch}");

    private static readonly (string Local, string NonLocal) EyeYawKeys =
        ($"{LocalOriginTable}.{EyeAnglesYaw}", $"{NonLocalOriginTable}.{EyeAnglesYaw}");

    /// <summary>The entity's view angles, if the demo carries them for it.</summary>
    /// <returns>Pitch and yaw, or <c>null</c> when neither table sent them.</returns>
    /// <remarks>
    /// **One member, two writers, and the last write is the value** (B442). The client's
    /// <c>C_TFPlayer</c> has one <c>m_angEyeAngles</c>, and both exclusive tables write it —
    /// <c>RecvPropFloat( RECVINFO( m_angEyeAngles[0] ) )</c> and <c>[1]</c> in
    /// <c>DT_TFLocalPlayerExclusive</c> (<c>c_tf_player.cpp:3745-3746</c>) and again in
    /// <c>DT_TFNonLocalPlayerExclusive</c> (<c>:3764-3765</c>) — so each component holds whichever table
    /// wrote it last. The same rule as <see cref="Origin"/>, for the same reason (c7d65f1b).
    ///
    /// **A fixed order was wrong for exactly one player: a POV demo's recorder.** Every player's ENTER
    /// carries both tables (declared at <c>tf_player.cpp:801</c> and <c>:804</c>; all thirteen players of
    /// <c>demostf-cp_process_f12-2026-08-07</c>), and after it one table speaks — the non-local one for
    /// everybody but the recorder, the local one for him. Reading the non-local table first froze the
    /// recorder at the angles he entered with: 336.4 for the whole of <c>movement-test-pov-cp_process</c>,
    /// where a run at 209.4 drove <c>move_x</c> to -0.674.
    ///
    /// **A POV demo DOES carry the recorder's eye angles** — <c>tf_player.cpp:731-732</c> sends both to the
    /// local player — which this comment used to deny. Pitch and yaw are sent independently, and a player
    /// turning without looking up or down sends only yaw. Roll is never sent for players. A component
    /// neither table wrote reads 0, as the client's zeroed entity does (<c>c_baseentity.cpp:3833-3840</c>).
    /// </remarks>
    public (float Pitch, float Yaw)? EyeAngles()
    {
        float? pitch = LastWritten(EyePitchKeys);
        float? yaw = LastWritten(EyeYawKeys);

        return pitch is null && yaw is null ? null : (pitch ?? 0f, yaw ?? 0f);
    }

    /// <summary>
    /// `m_vecVelocity` (`DT_LocalPlayerExclusive`, `c_baseplayer.cpp:242-244`), which only the local player receives;
    /// null when the x component was never written.
    /// </summary>
    /// <returns>The velocity, an unwritten y or z reading 0.</returns>
    public (float X, float Y, float Z)? LocalVelocity() =>
        Number("DT_LocalPlayerExclusive.m_vecVelocity[0]") is { } x
            ? (x, Number("DT_LocalPlayerExclusive.m_vecVelocity[1]") ?? 0f, Number("DT_LocalPlayerExclusive.m_vecVelocity[2]") ?? 0f)
            : null;

    /// <summary>`m_nTickBase` (`DT_LocalPlayerExclusive`, `c_baseplayer.cpp:236`), which only the local player receives.</summary>
    /// <returns>The tick base, or null when it was never written.</returns>
    public int? TickBase() => Integer("DT_LocalPlayerExclusive.m_nTickBase");

    /// <summary>Whichever of two keys was written last, as one member written by two receive tables holds.</summary>
    private float? LastWritten((string Local, string NonLocal) keys) =>
        Number(Sequence(keys.Local) > Sequence(keys.NonLocal) ? keys.Local : keys.NonLocal);

    internal void Set(string key, PropertyValue value)
    {
        _properties.Set(key, value, ++_sequence);
        Version++;
        _simulationTimeWritten |= string.Equals(key, SimulationTimeKey, StringComparison.Ordinal) ||
            string.Equals(key, RotatingSimulationTimeKey, StringComparison.Ordinal);
        _animTimeWritten |= string.Equals(key, AnimTimeKey, StringComparison.Ordinal);

        // Both lists' keys, and their length props, run through this component.
        if (key.Contains(".m_Attributes.", StringComparison.Ordinal))
        {
            _econ[0] = _econ[1] = null;
        }
    }

    /// <summary>Forgets every networked property, for an entity the engine would hold as a NEW object.</summary>
    /// <remarks>
    /// **Not for every `Enter`** (B880 review 7, B895; B245 called it for all of them). `CL_CopyNewEntity` (installed
    /// engine.dll x64, PE stamp `0x6AC41507`, `FUN_180088f40`) keeps a same-serial object and decodes its baseline and
    /// wire into it, writing only what each names (`RecvTable_Decode`, `FUN_18018b740`), so a re-entry keeps what both
    /// omit. `EntityStateTable.Apply` calls this for a new object and a full packet's restatement (the engine recreates
    /// it, B877) — and for nothing else: review 7 also forgot on a buffer this reader "did not hold" (B896), a case the
    /// full route never meets (B880 review 8). B245's bonesaw is held by its baseline's `m_iState 1`, not by this.
    /// A forgotten entity holds no decoded time either (<see cref="NoteTickEncodedTimes(int)"/>).
    ///
    /// **The sequence counter is deliberately NOT reset.** It orders writes so the most recent
    /// table wins for a value two exclusive tables both carry, and restarting it would make a
    /// later write look older than one that survived in another key.
    /// </remarks>
    internal void Forget()
    {
        _properties.Clear();
        _originDeclarers = null;
        Version++;
        _econ[0] = _econ[1] = null;
        SimulatedAtTick = AnimatedAtTick = null;
    }

    /// <summary>When a key was last written, as a monotonic counter.</summary>
    /// <remarks>
    /// **Which table spoke most recently is the answer, not which table is listed first.** TF2
    /// sends the recording client's position through one exclusive table and everyone else's
    /// through another, and an entity can hold a value in both — one of them stale. A fixed
    /// preference order then returns the stale one forever, and the player stands still while the
    /// demo plays around them.
    ///
    /// This was invisible for as long as every delta wiped the entity: only the table just written
    /// existed, so any order picked it. Fixing the wipe made the stale value permanent and froze
    /// every player on a SourceTV demo — a regression the owner saw in the viewer before the suite
    /// was re-run.
    /// </remarks>
    private long Sequence(string key) => _properties.Sequence(key);
}
