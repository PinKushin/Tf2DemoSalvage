using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What kind of thing a model reference names, and therefore how to draw it.
/// </summary>
/// <remarks>
/// **Valve's own <c>modtype_t</c>**, from <c>src/public/model_types.h</c>: <c>mod_bad</c>,
/// <c>mod_brush</c>, <c>mod_sprite</c>, <c>mod_studio</c>. The engine keeps the distinction because
/// the three real kinds come from entirely different places, and
/// <c>C_BaseEntity::IsBrushModel</c> exists to ask which one an entity has.
///
/// **The corpus taught this one rather than the other way round.** A test written to demand
/// <c>models/</c> failed twice: on <c>*3</c> from the 2007 demo, then on
/// <c>sprites/light_glow02_noz.vmt</c> from the 2008 one. One string table carries all three, and a
/// viewer that hands any of them to a <c>.mdl</c> loader draws nothing and reports nothing.
/// </remarks>
public enum SceneModelKind
{
    /// <summary>Nothing recognisable — <c>mod_bad</c>.</summary>
    Unknown = 0,

    /// <summary>An inline BSP submodel, named <c>*N</c>: a door, a lift, a visualiser.</summary>
    Brush,

    /// <summary>A camera-facing sprite, named by its material.</summary>
    Sprite,

    /// <summary>An ordinary <c>.mdl</c> studio model.</summary>
    Studio,
}

/// <summary>Which views draw a model the client made for the player <see cref="SceneProp.OwnedBy"/> names (B963, B1032).</summary>
public enum SeenFrom
{
    /// <summary>His own eyes while they show the view model it came from: a gun's casing.</summary>
    HisViewModel = 0,

    /// <summary>His own eyes, hands shown or not: `!ShouldDrawLocalPlayer()`.</summary>
    HisEyes,

    /// <summary>Every view but his eyes.</summary>
    OutsideHim,
}

/// <summary>What an entity sprite says about itself — <c>DT_Sprite</c> (B378).</summary>
/// <param name="Scale">
/// <c>m_flSpriteScale</c>. A multiple of the material's own extents unless
/// <paramref name="ScaleIsWorldSpace"/> says otherwise.
/// </param>
/// <param name="Brightness">
/// <c>m_nBrightness</c>, which is the sprite's ALPHA — <c>CSprite::DrawModel</c> passes
/// <c>GetRenderBrightness()</c> as <c>DrawSprite</c>'s alpha and the render colour's r/g/b
/// separately (`Sprite.cpp:753`), so a sprite ignores the alpha byte every other entity uses.
/// </param>
/// <param name="Frame">
/// <c>m_flFrame</c>, an index into the material's own animation frames. Networked rather than
/// derived: the SERVER advances it in <c>AnimateThink</c>, so nothing here has to.
/// </param>
/// <param name="Framerate">
/// <c>m_flSpriteFramerate</c>, carried for completeness — the client integrates nothing, since the
/// frame arrives already advanced.
/// </param>
/// <param name="GlowProxySize">
/// <c>m_flGlowProxySize</c> — the quad a glow's VISIBILITY is queried with, not the one it is drawn
/// as. `CSprite::GlowBlend` passes it to <c>params.Init( entorigin, m_flGlowProxySize, aspect )</c>
/// (`c_sprite.cpp:210`), which is the override that makes the field mean anything at all: the base
/// <c>C_SpriteRenderer::GlowBlend</c> uses <c>PIXELVIS_DEFAULT_PROXY_SIZE</c> instead.
/// </param>
/// <param name="HdrColourScale">
/// <c>m_flHDRColorScale</c>, written into the material's <c>$HDRCOLORSCALE</c> before the quad is
/// drawn (`c_sprite.cpp:45`) — a per-entity override of a material variable, the same shape as a
/// material proxy.
/// </param>
/// <param name="ScaleIsWorldSpace">
/// <c>m_bWorldSpaceScale</c>, which changes what <paramref name="Scale"/> MEANS. Set, `DrawModel`
/// divides the scale by <c>MIN( width, height )</c> and it is a size in world units; clear, it is a
/// multiple of the sprite's extents (`Sprite.cpp:753`).
/// </param>
/// <param name="ScaleTime"><c>m_flScaleTime</c>, how long a change of scale ramps.</param>
/// <param name="ScaleRamp">The client's scale ramp, <see cref="SpriteRamp"/>.</param>
/// <param name="BrightnessTime"><c>m_flBrightnessTime</c>, how long a change of brightness ramps.</param>
/// <param name="BrightnessRamp">The client's brightness ramp.</param>
/// <param name="AttachedTo">
/// <c>m_hAttachedToEntity</c>, the handle <c>GetRenderOrigin</c> and <c>DrawSprite</c> place the sprite at
/// (`Sprite.cpp:795-833`), or <see cref="NotAttached"/>. In TF2, <c>env_shooter</c>'s sprite gibs set it
/// (<c>CGibShooter::InitPointGib</c>, `effects.cpp:508-515`).
/// </param>
/// <param name="Attachment"><c>m_nAttachment</c>, the attachment on that entity.</param>
/// <remarks>
/// **One record rather than seven fields on the pose**, because a match carries a great many poses
/// and eleven of them are sprites: `cp_granary` has eleven `CSprite` entities and a 2026
/// `cp_process` has eight. Null for everything that is not one, which is every prop in the scene.
/// </remarks>
public sealed record SceneSprite(
    float Scale,
    int Brightness,
    float Frame,
    float Framerate,
    float GlowProxySize,
    float HdrColourScale,
    bool ScaleIsWorldSpace,
    float ScaleTime = 0f,
    SpriteRamp ScaleRamp = default,
    float BrightnessTime = 0f,
    SpriteRamp BrightnessRamp = default,
    int AttachedTo = SceneSprite.NotAttached,
    int Attachment = 0)
{
    /// <summary>The invalid <c>EHANDLE</c>, which is "attached to nothing" rather than slot 0.</summary>
    public const int NotAttached = (1 << 21) - 1;

    /// <summary><c>CSprite::GetRenderScale</c> at the client's time (`Sprite.cpp:644-655`).</summary>
    /// <param name="now">The client's time, in seconds.</param>
    /// <returns>The scale drawn.</returns>
    public float RenderScale(double now) => ScaleRamp.At(Scale, ScaleTime, now);

    /// <summary><c>CSprite::GetRenderBrightness</c> at the client's time, truncated as its <c>(int)</c> cast is (`Sprite.cpp:690-705`).</summary>
    /// <param name="now">The client's time, in seconds.</param>
    /// <returns>The brightness drawn, the sprite's alpha.</returns>
    public int RenderBrightness(double now) => (int)BrightnessRamp.At(Brightness, BrightnessTime, now);

    /// <summary>What <c>CSprite</c>'s constructor leaves behind, for a field the demo omits.</summary>
    /// <remarks>
    /// **Scale one and brightness 255 are the engine's own defaults**, not neutral-looking guesses:
    /// `DrawSpriteModel` replaces a non-positive scale with 1 outright (<c>if ( fscale &gt; 0 ) scale
    /// = fscale; else scale = 1.0f;</c>), and an entity that never sends a brightness is drawn
    /// opaque. Reading a missing field as zero would make a sprite vanish rather than draw wrong,
    /// which is the harder failure to notice.
    /// </remarks>
    public static SceneSprite Default { get; } = new(1f, 255, 0f, 0f, 0f, 1f, false);
}

/// <summary>
/// Where a model-bearing entity was, and what it was doing, at one moment.
/// </summary>
/// <remarks>
/// A struct because a match produces a great many of these and none of them is shared. Scale
/// defaults to 1 rather than 0 so a pose built from properties the demo never sent is drawn at its
/// authored size instead of vanishing.
/// </remarks>
public readonly record struct ScenePose
{
    /// <summary>World position, east.</summary>
    public float X { get; init; }

    /// <summary>World position, north.</summary>
    public float Y { get; init; }

    /// <summary>World position, up.</summary>
    public float Z { get; init; }

    /// <summary>Rotation about the side axis, in degrees.</summary>
    public float Pitch { get; init; }

    /// <summary>Rotation about the vertical axis, in degrees.</summary>
    public float Yaw { get; init; }

    /// <summary>Rotation about the forward axis, in degrees.</summary>
    public float Roll { get; init; }

    /// <summary>Size relative to the model as authored.</summary>
    public float Scale { get; init; } = 1f;

    /// <summary>TF2's per-BONE head scale — <c>m_flHeadScale</c>.</summary>
    /// <remarks>
    /// **Three separate fields rather than one, because the engine applies three separate passes**
    /// (`c_tf_player.cpp:8815`) and they do different things: the head is scaled where it stands,
    /// the torso is COMPRESSED toward the pelvis without any basis being touched, and the hands are
    /// scaled along with every descendant. Collapsing them would look right only while a demo set
    /// them equal, which is exactly what an ordinary match does by setting all three to 1 (B312).
    /// </remarks>
    public float HeadScale { get; init; } = 1f;

    /// <summary>TF2's per-bone torso scale — <c>m_flTorsoScale</c>.</summary>
    public float TorsoScale { get; init; } = 1f;

    /// <summary>TF2's per-bone hand scale — <c>m_flHandScale</c>.</summary>
    public float HandScale { get; init; } = 1f;

    /// <summary>A decapitated corpse, whose head the bone build takes off (<c>C_TFRagdoll::IsDecapitation</c>, B746).</summary>
    public bool Decapitated { get; init; }

    /// <summary>A guitar-smashed corpse's class, whose neck the bone build compresses (<c>C_TFRagdoll::IsHeadSmash</c>, B762).</summary>
    public int? HeadSmashClass { get; init; }

    /// <summary>The alpha byte of <c>m_clrRender</c>; 255 when the entity never said.</summary>
    /// <remarks>
    /// **Not nullable, because the default IS the answer** — an entity nobody has tinted is opaque,
    /// and a delta-compressed format sends only what changed. Feeds
    /// <c>FxBlend.Compute</c>, which is <c>C_BaseEntity::ComputeFxBlend</c> (B221).
    /// </remarks>
    public byte RenderAlpha { get; init; } = 255;

    /// <summary>The red, green and blue of <c>m_clrRender</c>; white when the entity never said.</summary>
    /// <remarks>
    /// **What a sprite draws with, beside the brightness it uses for alpha** (B391) — see
    /// `EntityState.RenderRgb`. Carried on the pose because only the moment's pose reaches the draw.
    /// </remarks>
    public (byte Red, byte Green, byte Blue) RenderColor { get; init; } = (255, 255, 255);

    /// <summary><c>m_nRenderFX</c>, the effect animating the alpha; <c>kRenderFxNone</c> by default.</summary>
    public int RenderFx { get; init; }

    /// <summary><c>EF_NOSHADOW</c>: the entity casts no shadow (`c_baseentity.cpp:1504`, `c_tf_player.cpp:9264`).</summary>
    public bool NoShadow { get; init; }

    /// <summary><c>EF_NORECEIVESHADOW</c>: the entity takes no shadow (`c_baseentity.cpp:1583`).</summary>
    public bool NoReceiveShadow { get; init; }

    /// <summary>
    /// Whether the marks its model took are gone: a corpse `cl_ragdoll_forcefade` has begun to fade
    /// (`RemoveAllDecals`, `c_tf_player.cpp:1540`).
    /// </summary>
    public bool DropsDecals { get; init; }

    /// <summary><c>m_nRenderMode</c>, the blend mode; <c>kRenderNormal</c> by default.</summary>
    /// <remarks>
    /// **The default is load-bearing.** `ComputeFxBlend`'s last branch answers 255 for
    /// <c>kRenderNormal</c> and the colour's alpha for everything else, so a wrong default here
    /// makes every untouched entity translucent rather than merely mis-tagged. Measured on real
    /// matches: 1,852 of 1,973 entities are <c>kRenderNormal</c>, and 118 are <c>kRenderNone</c> —
    /// which the engine does not draw at all.
    /// </remarks>
    public int RenderMode { get; init; }

    /// <summary>Where this entity starts fading with distance — <c>m_fadeMinDist</c>.</summary>
    /// <remarks>
    /// **Discrete, and not blended between keyframes.** It is a property of the model's placement
    /// rather than a quantity that moves, so a value part-way between two settings names nothing.
    /// Zero with <see cref="FadeMaximumDistance"/> also zero means the entity does not fade, which
    /// is <c>ComputeDistanceFade</c>'s own first branch (B268).
    /// </remarks>
    public float FadeMinimumDistance { get; init; }

    /// <summary>Where this entity becomes invisible — <c>m_fadeMaxDist</c>.</summary>
    public float FadeMaximumDistance { get; init; }

    /// <summary>
    /// What this entity's screen fades divide its projected width by — <c>m_flFadeScale</c>, 0 for none (B717). Discrete,
    /// as the fade band is.
    /// </summary>
    public float FadeScale { get; init; }

    /// <summary>An areaportal window's fade, or null when this is not one (B358).</summary>
    /// <remarks>
    /// **Three values that only travel together**, and null is the test for whether the entity is
    /// a `func_areaportalwindow` at all: `DT_FuncAreaPortalWindow` is the only table that sends
    /// them, so their presence identifies the class without a name comparison.
    ///
    /// **Carried rather than resolved here** because the blend needs the VIEW ORIGIN, which the
    /// demo does not have — the same division that keeps
    /// <see cref="FadeMinimumDistance"/> a decoded number rather than an alpha.
    /// </remarks>
    public (float FadeStart, float FadeEnd, float TranslucencyLimit)? PortalWindow { get; init; }

    /// <summary>What the wire says this entity's pose parameters are, normalised.</summary>
    /// <remarks>
    /// **Empty for a player and populated for everything else animating**, which is the send
    /// table's split rather than a rule invented here: <c>CBaseAnimating</c> networks all 24
    /// (<c>server/baseanimating.cpp:243</c>) and <c>tf_player.cpp:769</c> excludes them, because a
    /// player's are computed by <c>CBasePlayerAnimState</c> on the client.
    ///
    /// **Treated as immutable.** The client's entity hands the same array to every frame
    /// rather than allocating a copy, so a caller that wrote into one would
    /// be writing into the entity.
    /// </remarks>
    public IReadOnlyList<float> PoseParameters { get; init; } = [];

    /// <summary>The counter that re-arms this entity's animation events.</summary>
    /// <remarks>
    /// **Discrete, and compared rather than read** (B275). <c>DoAnimationEvents</c> does not care
    /// what the number IS; it restarts the event walk when it differs from the one it saw last
    /// (<c>c_baseanimating.cpp:3618</c>), which is how a taunt played twice in a row sounds twice
    /// while its sequence number never moves. A value part-way between two counters names nothing,
    /// so it takes the earlier keyframe's like the other discrete fields.
    /// </remarks>
    public int ResetEventsParity { get; init; }

    /// <summary>The counter a new sequence bumps, `m_nNewSequenceParity`, as this update stated it (B878).</summary>
    /// <remarks>
    /// **Zero when never sent, the engine's zeroed member** (`C_BaseEntity::operator new`, `c_baseentity.cpp:3835-3842`).
    /// Compared, never blended, like <see cref="ResetEventsParity"/>: the cycle history is reset on every update whose
    /// parity differs from the one at the entity's last bone setup (`c_baseanimating.cpp:4738-4747`), so each cycle entry
    /// records it.
    /// </remarks>
    public int NewSequenceParity { get; init; }

    /// <summary>How fast the animation advances, as a multiple of its authored rate.</summary>
    /// <remarks>
    /// **The third factor in Valve's cycle advance** (<c>c_baseanimating.cpp:5493</c>):
    ///
    /// <code>
    /// float addcycle = flInterval * cyclerate * m_flPlaybackRate;
    /// </code>
    ///
    /// One when the demo never said, which is the engine's default and not a sentinel — a rate of
    /// zero would freeze the animation, which is the wrong reading of "never mentioned".
    ///
    /// Added 2026-08-16. <c>m_flPlaybackRate</c> had been retained and decoded since the whitelist
    /// was written, and nothing outside a unit test ever read it, so anything not playing at rate 1
    /// animated at the wrong speed.
    /// </remarks>
    public float PlaybackRate { get; init; } = 1f;

    /// <summary>The animation layers this entity sends, in <c>m_nOrder</c>.</summary>
    /// <remarks>
    /// **Off the wire for every animating entity but a player** (B285): <c>tf_player.cpp:774</c> excludes
    /// <c>m_AnimOverlay</c> from the player's send table, so a player's are the host's anim state's gestures
    /// (<see cref="HostPlayerPose.Layers"/>). The engine draws both through the same <c>AccumulateLayers</c>.
    ///
    /// **Empty rather than null**, because this is read for every prop every frame and the empty list costs nothing.
    /// </remarks>
    public IReadOnlyList<SceneAnimationLayer> Layers { get; init; } = [];

    /// <summary>This entity's bone controller values, normalised, by input index.</summary>
    /// <remarks>
    /// **<c>m_flEncodedController</c>, which is networked and therefore recoverable** —
    /// eleven bits each over nought to one (<c>baseanimating.cpp:248</c>). `CalcBoneAdj`
    /// (<c>bone_setup.cpp:2462</c>) reads them to bend a single bone: a sentry's barrel, a door's
    /// hinge, anything an author wired to a controller rather than to an animation (B288).
    ///
    /// **Indexed by INPUT rather than by controller**, because a model's controllers name which
    /// input drives them and are not stored in input order.
    /// </remarks>
    public IReadOnlyList<float> BoneControllers { get; init; } = [];

    /// <summary>Which animation is playing.</summary>
    /// <remarks>
    /// **Zero when the demo never said, because zero is the engine's default** — <c>m_nSequence</c>
    /// is a plain int initialised to 0 (<c>BaseAnimatingOverlay.cpp:104</c>), and a delta format only
    /// sends what changed from the baseline. "Never mentioned" and "sequence 0" are the same
    /// statement about the wire.
    ///
    /// **This was −1 until 2026-08-16, and the sentinel was doing harm.** Every drawing consumer
    /// immediately undid it — <c>Math.Max(0, pose.Sequence)</c> in two places, and
    /// <c>PropModels.Select</c> opening with <c>sequence &lt; 0 ? 0 : sequence</c> under a comment
    /// saying "a sequence the demo never mentioned is sequence zero, not an error". But
    /// <c>InterpolateCycle</c> does not clamp, it COMPARES: a change of sequence is a cut, so
    /// a first keyframe of −1 followed by an explicit 0 registered a change that never happened and
    /// froze the cycle across that span.
    ///
    /// Invented sentinels for absent values are the hazard the owner's rule names: Valve's data is
    /// values rather than pointers, so absence is always a default and never a third state.
    /// </remarks>
    public int Sequence { get; init; }

    /// <summary>How far through that animation, from 0 to 1.</summary>
    public float Cycle { get; init; }

    /// <summary>
    /// `IsNoInterpolationFrame()`: the update this pose was recorded from toggled `m_ubInterpolationFrame` (B880 review 3).
    /// </summary>
    /// <remarks>
    /// **The second half of the guard that clears a sequence transition** (B346): `CheckForSequenceChange` empties the queue
    /// on `(seqdesc.flags &amp; STUDIO_SNAP) || !bInterpolate` (`sequence_Transitioner.cpp:43-47`), `bInterpolate` being
    /// `!IsNoInterpolationFrame()` (`c_baseanimating.cpp:1832`).
    ///
    /// **Update-scoped, as the engine's test is**: `m_ubOldInterpolationFrame != m_ubInterpolationFrame`
    /// (`c_baseentity.h:2164-2167`), the old copied only in `PreDataUpdate` (`c_baseentity.cpp:2198`), so it holds from the
    /// toggling update until the entity's next update, however many frames that is. The entity's own answer
    /// (`EntityState.IsNoInterpolationFrame`) is the newest UPDATE's, whether or not that update moved it (B880 review 5).
    /// It replaced `DiscontinuitySeconds`, a stamp compared between frames, which no production code read after B880
    /// review 3 (deleted in review 4, D180).
    /// </remarks>
    public bool NoInterpolationFrame { get; init; }

    /// <summary>
    /// A player's transitions and duck jump as the host keeps them, for a bullet judged against him (D283 group G); null
    /// where the scene keeps its own, one per bone setup it makes (B880).
    /// </summary>
    public PlayerBoneState? HostBones { get; init; }

    /// <summary>A minigun's `m_flBarrelAngle` as the host turned it (<see cref="MinigunBarrel"/>, B347); null for anything else.</summary>
    /// <remarks>
    /// `CTFMinigun::StandardBlendingRules` overwrites the barrel bone outright (<c>tf_weapon_minigun.cpp:1068</c>),
    /// discarding whatever `fire_loop` put there.
    /// </remarks>
    public float? BarrelAngle { get; init; }

    /// <summary>What the class's own `BuildTransformations` writes over bone 0 (<see cref="ClientVortex"/>, B1399); null for anything else.</summary>
    public RootBone? Root { get; init; }

    /// <summary>The grenade launcher's chamber: where it is, where it is going, and when it set off.</summary>
    /// <remarks>
    /// **All three, because the rotation is an animation rather than a value** (B348). The tubes are
    /// networked and say whether it is turning at all — `if ( m_iGoalTube != m_iCurrentTube )`
    /// (<c>tf_weapon_grenadelauncher.cpp:641</c>) — while the start time is stamped client-side the
    /// frame the two first differ (<c>:626</c>) and indexes Valve's keyframed spline.
    ///
    /// Null for every entity that is not a grenade launcher, which is nearly all of them.
    /// </remarks>
    public (int Current, int Goal, double StartedSeconds)? Chamber { get; init; }

    /// <summary>The <c>move_x</c> pose parameter: how much of the motion is forward.</summary>
    /// <remarks>
    /// **A movement sequence is a blend grid and these are its coordinates.** Without them the
    /// engine's own lookup takes the grid's corner, which is one fixed direction — the legs then
    /// run that way however the body is turned.
    ///
    /// Ported from <c>CMultiPlayerAnimState::ComputePoseParam_MoveYaw</c>
    /// (<c>multiplayer_animstate.cpp:1575</c>):
    ///
    /// <code>
    /// float flYaw = flAngle - m_PoseParameterData.m_flEstimateYaw;
    /// flYaw = AngleNormalize( -flYaw );
    /// flYaw = SnapYawTo( flYaw );
    /// vecCurrentMoveYaw.x =  cos( DEG2RAD( flYaw ) );
    /// vecCurrentMoveYaw.y = -sin( DEG2RAD( flYaw ) );
    /// </code>
    ///
    /// so the pair is the unit vector of travel expressed in the body's own frame — <c>(1, 0)</c>
    /// running straight forward, <c>(-1, 0)</c> backpedalling.
    ///
    /// Zero for a player standing still, which is what the engine leaves them at.
    /// </remarks>
    /// <summary>Which alternative each of the model's body parts shows.</summary>
    /// <remarks>
    /// **A capture point's label and a player's drawn weapon are the same mechanism.** A model's
    /// body parts each offer alternatives and this packs one choice per part; the renderer draws
    /// the selected mesh of each part rather than all of them.
    ///
    /// Zero when the entity never sent one, which selects every part's first alternative — what the
    /// engine shows for an entity that never sets it.
    /// </remarks>
    public int Body { get; init; }

    /// <summary>Which skin family paints this entity, where zero is the model's own.</summary>
    /// <remarks>
    /// **A team colour is a different material rather than a tint.** TF2's player models carry two
    /// skin families and the game picks by team - RED is 0 and BLU is 1. Left at zero for anything
    /// that has no team.
    /// </remarks>
    public int Skin { get; init; }

    /// <summary>Whether the engine was told not to draw this entity at this moment.</summary>
    /// <remarks>
    /// **Part of the pose rather than an end to the track**, because a hidden entity comes back.
    /// A health pack that has been taken sets <c>EF_NODRAW</c> and respawns in the same place a
    /// few seconds later; ending its track would lose everything after the first pickup.
    /// </remarks>
    public bool Hidden { get; init; }

    /// <summary>
    /// The raw <c>m_fEffects</c> the update left: any change runs `SetEffects`'s `UpdateVisibility` during decode
    /// (`baseentity_shared.cpp:219-225`), which a latch sees (B876 item 7c).
    /// </summary>
    public int Effects { get; init; }

    /// <summary>Whether a weapon is the one in its owner's hands at this moment.</summary>
    /// <remarks>
    /// **<c>m_iState</c>, and it belongs to the MOMENT rather than to the entity** (B244). A player
    /// switches weapons, so the same entity is `WEAPON_IS_ACTIVE` and then
    /// `WEAPON_IS_CARRIED_BY_PLAYER` while remaining itself — which makes it unlike the nine other
    /// facts a track keeps as scalars, every one of which is fixed for an entity's lifetime.
    ///
    /// It was a track scalar until it was measured: those are written while the demo is parsed, so
    /// a reader asking about tick 14000 received the state at the demo's LAST tick. Every medic
    /// whose medigun happened to be holstered at the end drew empty-handed throughout.
    ///
    /// Null means "not a weapon", not "state zero". `m_iState` is declared by
    /// <c>DT_BaseCombatWeapon</c> (<c>basecombatweapon_shared.cpp:2871</c>) so a wearable never
    /// sends it, and 0 is <c>WEAPON_NOT_CARRIED</c> — the real state of a weapon lying on the
    /// floor, which draws.
    /// </remarks>
    public int? WeaponState { get; init; }

    /// <summary>What an entity sprite says about itself, or null for everything else (B378).</summary>
    /// <remarks>
    /// **Null is the answer for every prop in the scene but eleven**, which is why this is a nullable
    /// reference rather than seven more floats on a struct copied per prop per tick.
    /// </remarks>
    public SceneSprite? Sprite { get; init; }

    /// <summary>What a beam says about itself, or null for everything that is not a <c>CBeam</c>.</summary>
    /// <remarks>
    /// **State, so it follows arrival like the sprite's fields** — <c>C_Beam</c>'s members are plain networked values
    /// assigned on receipt, with no interpolation history of their own.
    /// </remarks>
    public SceneBeam? Beam { get; init; }

    /// <summary>What a sprite trail says about itself, or null for everything that is not a <c>CSpriteTrail</c>.</summary>
    public SceneSpriteTrail? SpriteTrail { get; init; }

    /// <summary>What a rope says about itself, or null for everything that is not a <c>CRopeKeyframe</c>.</summary>
    public SceneRope? Rope { get; init; }

    /// <summary>Builds a pose at the world origin, unrotated and unanimated.</summary>
    public ScenePose()
    {
    }
}

/// <summary>One model, as it stands at the tick being drawn.</summary>
/// <param name="EntityIndex">Slot in the entity table, so a viewer can label or pick it.</param>
/// <param name="ModelPath">What to draw, as <c>modelprecache</c> named it.</param>
/// <param name="Kind">Which loader the path belongs to.</param>
/// <param name="Pose">
/// Where the wire puts it and what it is doing. **For a move child this is LOCAL to the parent** — the server sends
/// <c>GetLocalOrigin()</c> (<c>server/baseentity.cpp:199</c>) — and world is <c>ParentChain.Absolute</c> in Scene (B551).
/// </param>
/// <param name="AttachedTo">
/// The entity whose skeleton carries this one, or <c>null</c> when it stands on its own origin.
/// </param>
/// <param name="OwnedBy">
/// Which entity OWNS this one, whatever it hangs from, or <c>null</c>. Separate from
/// <paramref name="AttachedTo"/> because they answer different questions: that one says where the
/// prop is DRAWN, and this says who it belongs to. The engine keys a carried weapon's visibility on
/// the second — `C_BaseCombatWeapon::ShouldDraw` hides a weapon owned by the player whose eyes you
/// are in, because the viewmodel draws it instead.
/// </param>
/// <param name="WeaponState">
/// A combat weapon's carry state — 0 on the ground, 1 carried, 2 active (<c>shareddefs.h:296</c>) —
/// or <c>null</c> when this is not a combat weapon at all. Null is the meaningful case as often as
/// not: <c>m_iState</c> comes from <c>DT_BaseCombatWeapon</c>, so a <c>CTFWearable</c> such as the
/// Mantreads or a demoman's shield never sends it, and those are worn whatever is in the player's
/// hands. See <see cref="ScenePose.WeaponState"/>, which is where it is sampled from: it changes
/// while the entity lives, so it belongs to the moment rather than to the track (B244).
/// </param>
/// <param name="BoneMerged">
/// Whether it rides its parent's SKELETON — <c>EF_BONEMERGE</c>, the second branch of
/// <c>CalcAbsolutePosition</c> — rather than concatenating its own transform onto its parent's.
/// </param>
/// <param name="ItemDefinitionIndex">
/// Which econ item this is, when it is one, so a weapon whose model the wire never carried can
/// still be named. <c>CEconEntity::SetModel</c> resolves
/// <c>pItem-&gt;GetPlayerDisplayModel( iClass, team )</c> — <c>model_player</c> from
/// <c>items_game.txt</c>, <c>econ_entity.cpp:1167</c> — so the networked index is a convenience
/// rather than the source of truth. Measured on `cp_fulgur`: every <c>CWeaponMedigun</c> networks
/// neither <c>m_nModelIndex</c> nor <c>m_iWorldModelIndex</c>, and every one states item 211.
/// </param>
/// <param name="OfDisguise">
/// Whether this cosmetic or weapon belongs to the owner's DISGUISE rather than to the owner —
/// <c>m_bDisguiseWearable</c> and <c>m_bDisguiseWeapon</c>, both networked.
/// </param>
/// <param name="ClassName">
/// Its networked class name, the stock fallback for an item that names no model of its own.
/// </param>
/// <param name="OfRecordersTeam">
/// Whether this entity is on the RECORDER's team — <c>C_FuncRespawnRoomVisualizer::DrawModel</c>
/// hides a spawn wall from the team that spawns behind it (<c>c_func_respawnroom.cpp:47</c>).
/// </param>
/// <param name="Econ">
/// The wire's attribute inputs for <c>CEconItemView::IterateAttributes</c>, or <c>null</c> for an
/// entity that carries none — see <see cref="EconAttributeWire"/> (B234).
/// </param>
/// <param name="FirstPerson">
/// Whether this prop is part of the first-person scene, which selects the display-flag mask its
/// attachments are filtered by (B252).
/// </param>
/// <param name="DeathSequence">
/// The death animation a CORPSE plays, by label, or null for everything else (B323).
/// <para>
/// **A name rather than an index, because only the model knows which index a label is.** The
/// decision — which of TF2's two death animations, and whether the coin flip kept it — is made
/// where models cannot be opened; <c>EntityModelSet.Occupy</c> resolves it with
/// <c>SequenceByLabel</c>, which is the engine's own <c>LookupSequence</c>.
/// </para>
/// </param>
/// <param name="MaterialOverride">
/// One VMT path replacing EVERY material this model has, or null for the ordinary case (B325).
/// <para>
/// **This is the engine's <c>ForcedMaterialOverride</c>, not a skin.** A skin picks another entry
/// from the model's own material table; this ignores the table entirely. TF2 sets it from
/// <c>m_bGoldRagdoll</c> and <c>m_bIceRagdoll</c> on a corpse, and — because the override is per
/// renderable rather than per entity — sets it again on each of that corpse's worn items.
/// </para>
/// </param>
/// <param name="FlipViewModel">Whether this viewmodel prop is drawn left-handed — <c>ShouldFlipViewModel</c> (B515).</param>
/// <param name="NoIk">Whether the client gives this entity's class no IK — <c>SchemaClasses.UsesNoIk</c> (B739).</param>
/// <param name="TfWearable">
/// Whether its class is a `CTFWearable` (`DT_TFWearable` or a table built on it), whose `GetWorldModelIndex` draws the
/// networked model (`tf_item_wearable.cpp:453-509`) rather than its item's.
/// </param>
/// <param name="ItemTeam">The item view's <c>m_iTeamNumber</c>, or null for anything not an econ item (B754).</param>
/// <param name="WeaponAssociatedWith">A wearable's controlling weapon, slot and serial, or null (B770).</param>
/// <param name="RepurposedForTaunt">A weapon's <c>m_bBeingRepurposedForTaunt</c> (B770).</param>
/// <param name="BoneMergeFastCull">
/// <c>EF_BONEMERGE_FASTCULL</c> (B69): a bone-merged entity with it stands at its parent's <c>WorldSpaceCenter</c> and
/// render angles, without it at the parent's origin (<c>C_BaseAnimating::GetAimEntOrigin</c>,
/// <c>c_baseanimating.cpp:5986-5999</c>).
/// </param>
/// <param name="Received">
/// An econ item's last update at or before the moment — the tick its <c>OnDataChanged</c> last ran, which is when a weapon
/// re-decides its particle systems (<c>tf_weaponbase.cpp:3525</c>, B69); null for anything that is not an item.
/// </param>
/// <param name="EffectsReceived">
/// The last update at or before the moment that carried <c>m_fEffects</c>, or the entity's creation: when the server's
/// <c>EF_BONEMERGE_FASTCULL</c> was last written back over a client's <c>RemoveEffects</c> (B69 h).
/// </param>
/// <param name="TeamNumber">The entity's own <c>m_iTeamNum</c>, or null: an item's <c>GetTeamNumber()</c> (B69).</param>
/// <param name="ExtraWearable">A weapon's <c>m_hExtraWearable</c>, slot and serial, or null (B69).</param>
/// <param name="ExtraWearableViewModel">A weapon's <c>m_hExtraWearableViewModel</c>, slot and serial, or null (B69).</param>
/// <param name="Vision">What <c>ValidateModelIndex</c> chooses among at every draw, or null (B873 review 6).</param>
/// <param name="Collision">
/// Its collision box (<c>m_vecMins</c>/<c>m_vecMaxs</c>), for a child's <c>WorldSpaceCenter</c> of it (B69); null where the
/// box is not carried, which centres on the origin.
/// </param>
/// <param name="FirstTick">
/// The tick this entity first existed, carried for corpses and null everywhere else (B58).
/// <para>
/// **A ragdoll is the one drawn thing whose pose depends on its own past**, so a viewer that opens
/// a demo at tick N cannot ask where a corpse is — only where a corpse that died at tick M ends up
/// after N − M ticks of physics. Without this the simulation seeds at whatever tick it was first
/// DRAWN at, which after a seek is a corpse standing upright in its death pose.
/// </para>
/// <para>
/// **Valve has no equivalent and could not**, which is why this is one of the few places the engine
/// has nothing to say: it creates a ragdoll at the moment of death and only ever plays forward past
/// it. The owner, on why: *"thats not a valve parity thing since valve doesnt have good seeking, so
/// never runs into opening a demo directly at a certain tick"*.
/// </para>
/// </param>
/// <param name="Force">
/// The killing blow's impulse — <c>m_vecForce</c>, in kg·in/s (B58). Null for anything that is not
/// a corpse, and for a corpse the engine gave a death animation instead.
/// </param>
/// <param name="ForceBone">Which body it landed on — <c>m_nForceBone</c>, negative for none.</param>
/// <param name="RagdollVelocity">
/// What the corpse was already travelling at — <c>m_vecRagdollVelocity</c>.
/// </param>
/// <param name="LightingOrigin">
/// Where the light is sampled, in world space, instead of the model's illumination point (B427).
/// A static prop flagged <c>STATIC_PROP_USE_LIGHTING_ORIGIN</c> is lit at its lump's
/// <c>m_LightingOrigin</c>: <c>CStaticProp::Init</c>, `engine.dll` `0x1802052c0`, stores it as the
/// handle's lighting origin that <c>CStaticPropMgr::PrecacheLighting</c> (`0x180205b20`) builds the
/// light cache from. An entity with an <c>m_hLightingOrigin</c> is lit where that one stands (`c_baseanimating.cpp:3307-3310`, B272).
/// A viewmodel is lit at its owner's middle (`tf_viewmodel.cpp:279-288`, B1389). Null everywhere else.
/// </param>
/// <param name="StaticFade">A static prop's distance fade entry (B430); null everywhere else.</param>
/// <param name="StaticScreen">A static prop's screen-fade inputs (B432); null everywhere else.</param>
/// <param name="CorpseInvisibility">A cloaked corpse's own invisibility; 0 everywhere else.</param>
/// <param name="CorpseBurningFor">Seconds since a corpse that burns caught fire; null everywhere else (B1092).</param>
/// <param name="FaceOf">A corpse's dead player, whose face it draws (B513); null everywhere else.</param>
/// <param name="AttachmentPoint">
/// Which of that entity's named attachment points it hangs from, one-based, or <c>null</c> when it
/// is bone-merged instead.
/// <para>
/// **Read only for a NON-merged child** (<c>c_baseentity.cpp:4330-4342</c>); a bone-merged one is placed by
/// <c>GetAimEntOrigin</c> whatever this says (<c>:4387-4391</c>, RISKS B69).
/// </para>
/// </param>
/// <param name="SerialNumber">
/// Which occupant of the slot this is (B727): the wire's serial. The engine makes
/// a new object for a new serial (<c>C_BaseEntity::Init( entnum, iSerialNum )</c>, <c>c_baseentity.cpp:1088</c>), so state
/// kept per entity index restarts when this changes. Zero for what is not a track — a player, a corpse, a viewmodel.
/// </param>
/// <param name="ShieldFalloff">What <c>ShieldFalloff</c> writes for a resist's bubble (B991); null for everything else.</param>
/// <param name="AssociatedItem">The item of the weapon <paramref name="WeaponAssociatedWith"/> names; null with it (B1002).</param>
/// <param name="GibItem">The item a corpse's copy of a hat was given (`c_tf_player.cpp:10229`), for its tint (B1004); null for everything else.</param>
/// <param name="WearerClass">The class of the dead player a corpse's copy of a hat was on (B1041); null for everything else.</param>
/// <param name="DrawsNoModel">Whether its <c>DrawModel</c> returns 0 this frame, a projectile's first moments (B1024).</param>
public sealed record SceneProp(
    int EntityIndex,
    string ModelPath,
    SceneModelKind Kind,
    ScenePose Pose,
    int? AttachedTo = null,
    int? AttachmentPoint = null,

    // **Who it BELONGS to, which is not who it hangs from.** The engine keys a carried weapon's
    // visibility on ownership (C_BaseCombatWeapon::ShouldDraw), and a weapon that sends its own
    // origin is owned by its carrier while being parented to nobody — so AttachedTo cannot answer
    // the question the first-person view has to ask.
    int? OwnedBy = null,

    // **A combat weapon's carry state, null for anything that is not one.** The engine draws a
    // player's holstered weapons not at all and their wearables always, and the two are told apart
    // by whether `DT_BaseCombatWeapon` was declared — see ScenePose.WeaponState, which is sampled
    // per tick because a weapon is holstered and drawn again while the entity goes on being itself.
    //
    // Appended rather than inserted: every parameter here is positional, so putting it beside the
    // other attachment fields would silently re-map every call site that passes OwnedBy by
    // position.
    int? WeaponState = null,

    // **Which of Valve's two attachment branches this entity takes** (B231). `EF_BONEMERGE` rides
    // the parent's SKELETON — `MoveToAimEnt`, c_baseentity.cpp:4389 — and everything else
    // concatenates its own local transform onto the parent's. `AttachedTo` says what it hangs off
    // and cannot say which mechanism, so treating every parent as a bone merge left a prop hung on
    // brushwork looking for a skeleton that does not exist.
    bool BoneMerged = false,

    // **Which econ item this is**, for its skin, paint, attachments and vision filter. Its model is <c>ModelPath</c>, which
    // the host has already named from it (<c>TfWeaponModels</c>, B957).
    //
    // Appended, like OwnedBy and WeaponState above and for the same reason: every parameter here
    // is positional, so inserting one silently re-maps every call site.
    int? ItemDefinitionIndex = null,
    string ClassName = "",

    // **Whether this belongs to a DISGUISE rather than to its owner.**
    // `m_bDisguiseWearable` (`tf_item_wearable.cpp:36`) and `m_bDisguiseWeapon`
    // (`tf_weaponbase.cpp:198`), both networked. The server sends a disguise's gear as its own
    // entities bone-merged to the spy so an ENEMY sees a convincing soldier; who may see it is
    // `DisguiseVisibility`.
    bool OfDisguise = false,

    // **Whether this entity is on the RECORDER's team**, which some entities are drawn or not drawn
    // by. `C_FuncRespawnRoomVisualizer::DrawModel` (`c_func_respawnroom.cpp:47`) returns without
    // drawing when `pLocalPlayer->GetTeamNumber() == GetTeamNumber()`, so a player standing in
    // their own spawn does not see the team wall across their own doorway.
    //
    // **Computed here rather than in the scene, for the same reason `ScenePlayer.IsEnemy` is**: it
    // compares against the local player, and in a recording that is whoever recorded it — which
    // only the host knows.
    //
    // **Not `IsEnemy`, and the difference matters.** With no local player at all, or SourceTV's own on
    // no team that has a wall, the engine's `pLocalPlayer &&` short-circuits and the visualizer DRAWS. "On the
    // recorder's team" is false there, which is the same answer; "is an enemy" would also be false
    // and would give the opposite one.
    bool OfRecordersTeam = false,

    // **The wire's half of `IterateAttributes`, unresolved** (B234). Null is the honest default
    // for everything that is not an econ entity — a door has no attribute lists, not empty ones —
    // and only the host can fill it, because only the accumulated entity state holds the
    // two lists and the item id. The consumer completes the resolution with the schema's branch 4.
    EconAttributeWire? Econ = null,

    // **Whether this prop is drawn in the first-person view** (B252), which decides the
    // display-flag mask its attachments are filtered by — `kAttachedModelDisplayFlag_ViewModel`
    // against `WorldModel`, the two masks `DrawEconEntityAttachedModels` is called with. False is
    // the true answer everywhere but `ViewmodelScene`'s three construction sites, which are the
    // first-person scene by definition.
    bool FirstPerson = false,

    // **The death animation a CORPSE plays, by label, or null for everything else** (B323). Carried
    // as a NAME rather than an index because only the model knows which index a label is, and the
    // decision is made where models cannot be opened — `RagdollDeath.SequenceFor` reads the damage
    // type and draws the coin, `EntityModelSet.Occupy` resolves it with
    // `SequenceByLabel`, which is the engine's own `LookupSequence`.
    //
    // Appended, like every parameter above and for the same reason: they are positional, so
    // inserting one silently re-maps every call site.
    string? DeathSequence = null,

    // **One material replacing all of the model's own, by VMT path** — `ForcedMaterialOverride`.
    // A gold or iced corpse, and each item it wears, because the engine's override is per
    // renderable rather than per entity. Null everywhere else, which is nearly everywhere.
    string? MaterialOverride = null,

    // **The tick this entity first existed, carried only for corpses** (B58).
    //
    // **A ragdoll is the one drawn thing whose pose depends on its own past**, so a viewer that
    // opens a demo at tick N cannot ask "where is this corpse" — it has to ask "where does a corpse
    // that died at tick M end up after N − M ticks of physics". Without this the simulation is
    // seeded at whatever tick it was first DRAWN at, which for a seek is a corpse standing upright
    // in its death pose.
    //
    // **Valve has no equivalent and cannot**, which is why this is ours to decide: the engine
    // creates a ragdoll at the moment of death and simulates it forward from there, and a demo is
    // only ever played forwards past it. TF2's own demo seeking is poor for exactly this family of
    // reasons — the owner, on why parity has nothing to say here.
    int? FirstTick = null,

    // **The killing blow, as the wire sent it** (B58). `m_vecForce` is an impulse in kg·in/s
    // (`vphysics_interface.h:803`), `m_nForceBone` is which body it landed on, and
    // `m_vecRagdollVelocity` is what the corpse was already carrying. `RagdollCreate` puts the
    // whole force through the struck bone and a mass-weighted share through every other, at the
    // struck bone's position.
    //
    // **Null everywhere but a corpse**, and null on a corpse whose killer sent none — which the
    // engine does deliberately for a death animation, zeroing `m_vecForce` at
    // `c_tf_player.cpp:847`.
    (float X, float Y, float Z)? Force = null,
    int? ForceBone = null,
    (float X, float Y, float Z)? RagdollVelocity = null,

    // Appended, for the reason every parameter above says.
    (float X, float Y, float Z)? LightingOrigin = null,

    // **A static prop's fade entry, built at load as `UnserializeModels` builds it** (B430). Null for
    // every entity, which fades by `m_fadeMinDist`/`m_fadeMaxDist` instead, and for a static prop
    // without `STATIC_PROP_FLAG_FADES`.
    StaticPropFade? StaticFade = null,

    // **A static prop's sphere and forced fade scale, for the screen fades** (B432). Set on every
    // static prop, entry or not, because the level fade applies to all of them; null for every entity.
    StaticPropScreen? StaticScreen = null,

    // **A cloaked corpse's own invisibility, 0 for everything else** — `C_TFRagdoll::GetPercentInvisible`, which
    // both invisibility proxies read off a ragdoll (`PlayerInvisibility.Ragdoll`). Only `RagdollProps` sets it.
    float CorpseInvisibility = 0f,

    // **How long a corpse has burned, in seconds** (B1092): `curtime - C_TFRagdoll::GetBurnStartTime()`, for its fire overlay.
    float? CorpseBurningFor = null,

    // **Whose face a corpse draws** (B513): `C_TFRagdoll::SetupWeights` hands its flex to the dead player's own
    // `SetupWeights` (`c_tf_player.cpp:626`). The player's entity index; null for everything else.
    int? FaceOf = null,

    // **A left-handed viewmodel** (B515): `C_BaseViewModel::ShouldFlipViewModel`, decided by `ViewmodelFlip.ShouldFlip`.
    // True only on `ViewmodelScene`'s props; the bones are mirrored in view space and the cull reversed.
    bool FlipViewModel = false,
    int SerialNumber = 0,
    bool NoIk = false,
    bool TfWearable = false,

    // **The item view's own team** (`m_iTeamNumber`, B754), which a `WeaponSkin` composite is made for. Null for anything
    // that is not an econ item.
    int? ItemTeam = null,

    // **The weapon a wearable draws with** (B770): `m_hWeaponAssociatedWith`, slot and serial, present only while it names
    // a live entity — the host dereferences it as `GetWeaponAssociatedWith` does, drawn or not. Null for everything
    // else, and for a handle naming nothing.
    (int Entity, int Serial)? WeaponAssociatedWith = null,

    // **A weapon that is a taunt's prop** (`m_bBeingRepurposedForTaunt`, B770), whose tied wearables are not drawn.
    bool RepurposedForTaunt = false,
    bool BoneMergeFastCull = false,
    SceneCollision? Collision = null,
    int? Received = null,
    int? EffectsReceived = null,
    int? TeamNumber = null,

    // **A weapon's extra wearables** (B69): `m_hExtraWearable` and `m_hExtraWearableViewModel`, slot and serial, which its
    // attached effects hang from (`econ_entity.cpp:1611-1645`). Undereferenced; null for everything else.
    (int Entity, int Serial)? ExtraWearable = null,
    (int Entity, int Serial)? ExtraWearableViewModel = null,

    // **What `ValidateModelIndex` chooses among at every draw** (B873 review 6, item 2): resolved by the scene with the
    // drawn frame's vision flags; null for an entity whose model no flag can change.
    VisionModels? Vision = null,

    // **What `ShieldFalloff` writes for a resist's bubble** (B991), null for everything else (`ResistShields.Falloff`).
    float? ShieldFalloff = null,

    // **The item of the weapon a wearable draws with** (B1002), which its skin asks first (`tf_item_wearable.cpp:659`): read
    // where the handle resolves, since that weapon may be in no prop list.
    (int? DefinitionIndex, EconAttributeWire? Econ)? AssociatedItem = null,

    // **The item a corpse's copy of a hat holds** (B1004), which only its tint asks. Apart from `ItemDefinitionIndex`, whose
    // readers give an item its forced material, extra models and effects: an entity no update reaches has none of them.
    (int? DefinitionIndex, EconAttributeWire? Econ)? GibItem = null,

    // **The class of a corpse's wearer** (B1041), whose own entity is not on the list: which of an item's models is his.
    int? WearerClass = null,

    // **A projectile whose `DrawModel` returns 0 at this frame** (B1024, `ClientEntity.HidesItsModel`): in the scene, so its
    // trail and lights follow it, with no model drawn and an empty shadow. As `kRenderNone` below, refused where a model is drawn.
    bool DrawsNoModel = false)
{
    /// <summary>Whether its model is refused at the draw: `kRenderNone` (`c_baseentity.cpp:1447`) or <see cref="DrawsNoModel"/>.</summary>
    public bool RefusesItsModel => DrawsNoModel || Pose.RenderMode == RenderModes.None;

    /// <summary>For a model the client made for its owner alone, which views draw it.</summary>
    public SeenFrom Seen { get; init; }

    /// <summary>
    /// <see cref="ClientEntity.IsFollowingEntity"/> as the prop was made (B1206). Not <see cref="BoneMerged"/> with a parent: a map's `prop_dynamic` can
    /// have both and be `MOVETYPE_PUSH` (`props.cpp:228`). A model the client makes and has follow another says so itself.
    /// </summary>
    public bool Follows { get; init; }

    /// <summary>
    /// `GetAbsOrigin()` and `GetAbsAngles()` where the entity is drawn at others: a player's (<see cref="ScenePlayer.AbsAngles"/>, B1265). Null where
    /// <see cref="Pose"/> has them.
    /// </summary>
    public ((float X, float Y, float Z) Origin, (float Pitch, float Yaw, float Roll) Angles)? Stands { get; init; }
}

/// <summary>What a prop track's entity was at one moment — the fields an update can change while it stays itself (B548).</summary>
/// <param name="ModelPath">What <c>m_nModelIndex</c> named.</param>
/// <param name="ItemDefinitionIndex">The econ item, when it is one.</param>
/// <param name="ClassName">The networked class.</param>
/// <param name="OfDisguise">Whether it belongs to its owner's disguise.</param>
/// <param name="TeamNumber">Its team, or null.</param>
/// <param name="AttachedTo">Its move parent, or null.</param>
/// <param name="BoneMerged">Whether it rides the parent's skeleton.</param>
/// <param name="OwnedBy">Its owner, or null.</param>
/// <param name="AttachmentPoint">The wearer's attachment it hangs from, or null.</param>
/// <param name="Econ">The wire's attribute inputs, or null.</param>
/// <param name="ItemTeam">The item view's <c>m_iTeamNumber</c>, or null (B754).</param>
/// <param name="WeaponAssociatedWith">A wearable's controlling weapon, slot and serial, or null (B770).</param>
/// <param name="RepurposedForTaunt">A weapon's <c>m_bBeingRepurposedForTaunt</c> (B770).</param>
/// <param name="BoneMergeFastCull"><c>EF_BONEMERGE_FASTCULL</c>, wire or class (B69).</param>
/// <param name="Received">An econ item's update tick, so every update of one is a stamp; null for anything else (B69).</param>
/// <param name="EffectsReceived">The last update that carried <c>m_fEffects</c>, or the creation (B69 h).</param>
/// <param name="ExtraWearable">A weapon's <c>m_hExtraWearable</c>, slot and serial, or null (B69).</param>
/// <param name="ExtraWearableViewModel">A weapon's <c>m_hExtraWearableViewModel</c>, slot and serial, or null (B69).</param>
/// <param name="Follows"><see cref="ClientEntity.IsFollowingEntity"/>, which the move type decides too (B1206).</param>
/// <param name="Vision">What <c>ValidateModelIndex</c> chooses among at every draw, or null (B873 review 6).</param>
/// <param name="Collision">Its networked solidity and bounds, or null when it states no solid type.</param>
/// <param name="AssociatedItem">The item of the weapon <paramref name="WeaponAssociatedWith"/> names; null with it (B1002).</param>
/// <param name="LightingOrigin">Where the entity its <c>m_hLightingOrigin</c> names stands; null for one lit at itself (B272).</param>
public readonly record struct ScenePropFacts(
    string ModelPath,
    int? ItemDefinitionIndex,
    string ClassName,
    bool OfDisguise,
    int? TeamNumber,
    int? AttachedTo,
    bool BoneMerged,
    int? OwnedBy,
    int? AttachmentPoint,
    EconAttributeWire? Econ,
    int? ItemTeam = null,
    (int Entity, int Serial)? WeaponAssociatedWith = null,
    bool RepurposedForTaunt = false,
    bool BoneMergeFastCull = false,
    int? Received = null,
    int EffectsReceived = 0,
    (int Entity, int Serial)? ExtraWearable = null,
    (int Entity, int Serial)? ExtraWearableViewModel = null,
    bool Follows = false,
    VisionModels? Vision = null,
    SceneCollision? Collision = null,
    (int? DefinitionIndex, EconAttributeWire? Econ)? AssociatedItem = null,
    (float X, float Y, float Z)? LightingOrigin = null)
{
    /// <summary>Which of Valve's model types the path names (<see cref="SceneMath.KindOf"/>).</summary>
    public SceneModelKind Kind => SceneMath.KindOf(ModelPath, ItemDefinitionIndex);
}
