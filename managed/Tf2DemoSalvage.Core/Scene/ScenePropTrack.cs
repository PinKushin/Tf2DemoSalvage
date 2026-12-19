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
    /// timeline does not have and must not acquire — the same division that keeps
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
    /// **Treated as immutable.** <c>ScenePropTrack.At</c> hands the same array through when two keyframes
    /// agree rather than allocating a copy per sampled frame, so a caller that wrote into one would
    /// be writing into the track's stored keyframe.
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

    /// <summary>The gestures layered over this entity's main sequence, or null for none.</summary>
    /// <remarks>
    /// **For a player these are the only layers there are** (B282). TF2 excludes the whole
    /// <c>m_AnimOverlay</c> array from the player's send table (<c>tf_player.cpp:774</c>), so a
    /// reload, a flinch or an attack reaches a demo as a <c>CTEPlayerAnimEvent</c> temp entity and
    /// nowhere else. <see cref="PlayerGestureFeed"/> turns those into slots and
    /// <c>PlayerProps.Add</c> carries them here.
    ///
    /// **Null rather than empty**, because most entities have none and this is read once per drawn
    /// prop per frame.
    /// </remarks>
    public IReadOnlyList<SceneGesture>? Gestures { get; init; }

    /// <summary>The animation layers this entity sends, in <c>m_nOrder</c>.</summary>
    /// <remarks>
    /// **The other source of layers, and the one a PLAYER never uses** (B285).
    /// <c>tf_player.cpp:774</c> excludes <c>m_AnimOverlay</c> from the player's send table, so
    /// these come from every other animating entity — a sentry's aim, a dispenser, a teleporter.
    /// The engine draws both kinds through the same <c>AccumulateLayers</c>; the difference is
    /// only where they were read from.
    ///
    /// **Empty rather than null**, because unlike <see cref="Gestures"/> this is read for every
    /// prop on every keyframe and the empty list costs nothing.
    /// </remarks>
    public IReadOnlyList<SceneAnimationLayer> Layers { get; init; } = [];

    /// <summary>The <c>m_AnimOverlay</c> vector as the wire states it: one entry per element, unused ones included (B876).</summary>
    /// <remarks>
    /// **What the track's layer histories are latched from**: the engine keeps one interpolated variable per ELEMENT
    /// (<c>c_baseanimatingoverlay.cpp:103-108</c>), whatever its order says, so an element marked unused still has a history
    /// and one that changes order keeps it. <see cref="Layers"/> is these as `AccumulateLayers` walks them
    /// (<see cref="SceneAnimationLayers.Accumulated"/>).
    /// </remarks>
    public IReadOnlyList<SceneAnimationLayer> LayerElements { get; init; } = [];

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

    /// <summary>Demo time this animation started, for a prop whose cycle restarts.</summary>
    /// <remarks>
    /// **Zero means "measure from demo time", which is what everything except a viewmodel wants.**
    /// A player's cycle advances continuously and is corrected by what the wire sends; a viewmodel's
    /// is restarted outright whenever the server hands it an animation, and
    /// <c>C_BaseViewModel::UpdateAnimationParity</c> does that by setting
    /// <c>m_flAnimTime = curtime</c> alongside <c>SetCycle( 0 )</c>. This is that
    /// <c>m_flAnimTime</c>.
    ///
    /// Kept as a default of zero so nothing else in the scene changes behaviour: subtracting zero
    /// from demo time is the free-running clock every other prop already had.
    /// </remarks>
    public double AnimationStartSeconds { get; init; }

    /// <summary>
    /// What <see cref="AnimationStartSeconds"/> was stamped from on the client's clock (B876 review 5, C1): the highest
    /// curtime the frames from <c>From</c> to <c>At</c> drew (<see cref="ClientClock.HighestCurTickBetween"/>); null for a
    /// networked time or none, which no clock moves. The track evaluates it on the frame's own clock at sampling.
    /// </summary>
    internal (int From, int At)? AnimationStartStamp { get; init; }

    /// <summary>
    /// A client-side-animated cycle's clock, rate-weighted: the integral of <c>m_flPlaybackRate</c> from the clock's
    /// start to <see cref="PlayedAtSeconds"/>, in seconds. Null where the closed form's <c>elapsed × PlaybackRate</c> stands.
    /// </summary>
    /// <remarks>
    /// **`FrameAdvance` adds `flInterval * cyclerate * m_flPlaybackRate` each frame** (<c>c_baseanimating.cpp:5492-5493</c>)
    /// with the rate last received, so a rate change mid-sequence bends the cycle at the update that carried it. The closed
    /// form multiplied all the elapsed time by the rate now (B876 review 3, item 8(b)). The scene adds
    /// <c>(seconds − PlayedAtSeconds) × PlaybackRate</c> for the frame drawn and multiplies by <c>cyclerate</c>.
    /// </remarks>
    public double? PlayedSeconds { get; init; }

    /// <summary>
    /// The moment <see cref="PlayedSeconds"/> is measured to: the later of the clock's start and the last rate change the
    /// sampled update had read. Constant between two updates, so a settled pose served unchanged still plays.
    /// </summary>
    /// <remarks>
    /// **The frame's time drives the client's cycle, not the sample's** (B876 review 4, item 1): `FrameAdvance` runs every
    /// frame (`c_baseanimating.cpp:5134-5146`), whether or not the entity is on the interpolation list. Stamping the integral
    /// at the sampled tick froze a settled client-side prop at its last wake, where a cold seek drew it playing.
    /// </remarks>
    public double PlayedAtSeconds { get; init; }

    /// <summary>What started the client-side clock now running: its creation, a frame reset, or a flip (B876 session 5e).</summary>
    /// <remarks>
    /// **Each starts the per-frame `FrameAdvance` differently**, so a stepped viewer must know which it crossed: the first
    /// frame after creation advances nothing and stamps, `m_flAnimTime` never having been sent (`c_baseanimating.cpp:5487-5490`,
    /// `baseentity.cpp:148-157`); a frame reset is `SetCycle( 0 )` alone (`c_baseanimating.h:348`), so the next frame
    /// integrates from the frame before it; a flip's first frame spans back to the last time the server sent.
    /// </remarks>
    public ClientClockStart ClockStart { get; init; }

    /// <summary>When <see cref="ClockStart"/> happened: its stamp on curtime, in seconds (item 5(e)).</summary>
    public double ClockStartSeconds { get; init; }

    /// <summary>
    /// For a flip, the entity's update before it and the cycle that update left in `m_flCycle`; null for any other start.
    /// </summary>
    /// <remarks>
    /// **The flip's seed is `m_flCycle` as its `PreDataUpdate` finds it** (`c_baseanimating.cpp:4648`, `:4689-4692`), and
    /// between two frames only the entity's updates write it: each restores the last networked value and unpacks what it
    /// carried (`c_baseentity.cpp:2164-2167`). So a frame whose read loop took this update before the flip seeds its cycle;
    /// otherwise the seed is the cycle the frame before drew (B876 session 5m, open part (a)).
    /// </remarks>
    public (int Tick, float Cycle)? FlipPrior { get; init; }

    /// <summary>For a flip, `m_flAnimTime` as it found it, in seconds on curtime: what its first `FrameAdvance` spans back to.</summary>
    /// <remarks>
    /// The last time the server sent, or the flip's own curtime where none was (B876 review 4, item 5(a)). **A stepped flip
    /// frame is one `FrameAdvance`**: `( curtime − m_flAnimTime ) × cyclerate × m_flPlaybackRate` at that frame's sequence
    /// and rate (`c_baseanimating.cpp:5480-5493`), however the track split the span (B876 session 5m).
    /// </remarks>
    public double FlipAnimTimeSeconds { get; init; }

    /// <summary>
    /// The demo tick the entity joined the client-side animation list: from there its `FrameAdvance` restamps
    /// `m_flAnimTime` (B880 review 15, item 4); <see cref="int.MinValue"/> for the recording's start.
    /// </summary>
    /// <remarks>
    /// A new entity's `m_flAnimTime` is 0 (`c_baseentity.cpp:1018`), so its first `FrameAdvance` takes an interval of 0 and
    /// stamps its own curtime (`c_baseanimating.cpp:5488-5491, 5525`): its clock is the highest curtime drawn since it
    /// joined, not since the recording began — an entity made inside a slam's back-step advances from its own curtime.
    /// </remarks>
    public int AnimationJoinTick { get; init; } = int.MinValue;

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
    /// (`EntityState.IsNoInterpolationFrame`) is copied onto each pose the timeline records, and onto the track for an
    /// update that records none (`RecordProp`'s early returns), whose `PreDataUpdate` still ends the flag; the track's
    /// `At` reads the newest UPDATE's answer, not the keyframe's (B880 review 5).
    /// It replaced `DiscontinuitySeconds`, a stamp compared between frames, which no production code read after B880
    /// review 3 (deleted in review 4, D180).
    /// </remarks>
    public bool NoInterpolationFrame { get; init; }

    /// <summary>A minigun's wind-up state, when this entity is one — <c>m_iWeaponState</c>.</summary>
    /// <remarks>
    /// **The only networked input to the barrel spin** (B347), which the client computes rather
    /// than the animation: `CTFMinigun::StandardBlendingRules` overwrites the barrel bone outright
    /// (<c>tf_weapon_minigun.cpp:1068</c>), discarding whatever `fire_loop` put there.
    ///
    /// Null for every entity that is not a minigun, which is nearly all of them.
    /// </remarks>
    public int? MinigunState { get; init; }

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

    /// <summary>How fast the entity is moving horizontally, when that was worked out.</summary>
    /// <remarks>
    /// **Only players carry this, and only because nothing else can supply it.** A demo networks
    /// no animation state for a player, so which sequence to play has to be computed - and the
    /// input that decides standing from running is horizontal speed, which the engine reads from
    /// the entity's own velocity. Null for anything whose animation the demo does state.
    /// </remarks>
    public float? Speed { get; init; }

    /// <summary>
    /// A player's <c>m_fFlags</c>, for choosing an activity, or null when nothing said.
    /// </summary>
    /// <remarks>
    /// **Carried on the pose because the choice cannot be made where the flags are known.** A player
    /// becomes a prop before its model has been read, and the activity lookup needs the model — so
    /// the two happen in separate passes and the flags have to travel between them.
    ///
    /// Discrete, like <see cref="Body"/> and <see cref="Hidden"/>: there is no halfway between
    /// crouched and standing, so an interpolated pose takes the earlier keyframe's value rather than
    /// blending toward the next.
    ///
    /// Null when the recording did not say. That used to be documented as "every player but the
    /// recorder in a POV demo, since the send prop is in DT_LocalPlayerExclusive" — which was wrong
    /// in both halves: it is on <c>DT_BasePlayer</c> and reaches every player in the PVS (B103).
    /// </remarks>
    public int? Flags { get; init; }

    /// <summary>
    /// A player's ground entity as the client holds it — `m_hGroundEntity` resolved, slot and serial — or null for none
    /// (B768).
    /// </summary>
    /// <remarks>
    /// **What `GetGroundEntity()` answers, which is not `FL_ONGROUND`.** `m_hGroundEntity` is in `DT_LocalPlayerExclusive`
    /// (player.cpp:8117-8138); no client code sets it for another player (its client callers are prediction and
    /// projectile physics), so the client holds the instance baseline then any delta that carried it. A remote player in a
    /// point-of-view recording keeps the baseline's worldspawn, measured; one watched in his eyes keeps the last value
    /// sent, which may be none. `C_TFPlayer::BuildTransformations` gates the duck-jump offset on it (c_tf_player.cpp:8764).
    /// </remarks>
    public int? GroundEntity { get; init; }

    /// <summary>The activity table the held weapon drives, such as <c>SECONDARY</c> or <c>MELEEALLCLASS</c>.</summary>
    /// <remarks>
    /// **Travels with the flags and for the same reason**: the weapon is known when the player
    /// becomes a prop, and the activity lookup that needs it happens a pass later, once the model
    /// has been read.
    ///
    /// A table's NAME, as <c>WeaponActivityTable</c> keys it, and not a suffix to paste: every activity
    /// the body or a gesture asks for goes through that table's rows, as <c>TranslateActivity</c> sends
    /// it through the weapon's (B105). Null means nothing was resolved, and the lookup then uses the
    /// primary table, which is the engine's own default.
    /// </remarks>
    public string? Slot { get; init; }

    /// <summary><c>HandleJumping</c>'s answer, or null when it returned false (B437).</summary>
    /// <remarks>
    /// Travels with the flags, like <see cref="Slot"/>, and is discrete in the same sense: interpolating between two
    /// keyframes' answers would invent one neither gave.
    /// </remarks>
    public PlayerActivity? JumpActivity { get; init; }

    /// <summary>The anim state's `RestartMainSequence` count, <see cref="ScenePlayer.MainRestarts"/> (B876 part 2).</summary>
    /// <remarks>Discrete, like <see cref="JumpActivity"/>: the scene restarts the cycle on a frame that sees it move.</remarks>
    public int MainRestarts { get; init; }

    /// <summary>The player's own activity table, walked before the weapon's (B437).</summary>
    public PlayerActivityOverride ActivityOverride { get; init; }

    /// <summary>
    /// The player's class while `TF_COND_COMPETITIVE_WINNER` holds, else null: the winner's stand depends on both
    /// (`tf_playeranimstate.cpp:142-151`, B437).
    /// </summary>
    public int? CompetitiveWinnerClass { get; init; }

    /// <summary>
    /// The held item's `animation_replacement` rows for the holder's team — `GetActivityOverride( GetTeamNumber(), … )`,
    /// asked after the weapon's table (`tf_playeranimstate.cpp:135-139`, B437) — or null for none.
    /// </summary>
    public IReadOnlyDictionary<string, string>? ItemActivities { get; init; }

    /// <summary>What TF's `HandleDucking` and `HandleMoving` ask beyond the flags (B437), carried from the player.</summary>
    public TfPosture Posture { get; init; }

    /// <summary>How far up or down the player is looking, in degrees.</summary>
    /// <remarks>
    /// **Not <see cref="Pitch"/>, and the two must not be confused.** That one rotates the whole
    /// model and stays zero for a player, because a player stands upright however far the eyes are
    /// pitched (<c>tf_player.cpp:2689</c>). This one drives the <c>body_pitch</c> pose parameter,
    /// which aims the torso within the standing body.
    ///
    /// Stored as the eye pitch itself. The negation <c>ComputePoseParam_AimPitch</c> applies
    /// belongs where the parameter is bound, not here — a stored value that is already negated
    /// reads as a bug every time someone compares it against the wire.
    /// </remarks>
    public float? EyePitch { get; init; }

    /// <summary>Where the player is LOOKING, when that differs from where the body is drawn.</summary>
    /// <remarks>
    /// **<see cref="Yaw"/> is the feet and this is the eyes**, and the two part company when a
    /// player turns on the spot. The body is rendered at the feet yaw
    /// (<c>m_angRender[YAW] = m_flCurrentFeetYaw</c>) while the torso twists to face the eyes.
    ///
    /// Kept because <c>ComputePoseParam_MoveYaw</c> reads the EYE yaw —
    /// <c>float flAngle = AngleNormalize( m_flEyeYaw )</c> — so the movement blend must not start
    /// using the feet when the drawn yaw became the feet. Null for anything that is not a player,
    /// where the entity's own rotation is the only yaw there is.
    /// </remarks>
    public float? EyeYaw { get; init; }

    /// <summary>The <c>body_yaw</c> pose parameter: how far the torso is twisted.</summary>
    /// <remarks>
    /// Already negated, as <c>SetPoseParameter( m_iAimYaw, -flAimYaw )</c> negates it. See
    /// <see cref="FeetYaw.AimYaw(float)"/>.
    /// </remarks>
    public float? AimYaw { get; init; }

    /// <summary>How deep in water the player is: 0 dry, 1 feet, 2 waist, 3 eyes.</summary>
    /// <remarks>
    /// Travels with the flags, for the same reason. Waist deep is where the activity changes, so a
    /// player who jumps into water swims instead of falling with their legs tucked.
    /// </remarks>
    public int? WaterLevel { get; init; }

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

    public float MoveX { get; init; }

    /// <summary>The <c>move_y</c> pose parameter: how much of the motion is sideways.</summary>
    public float MoveY { get; init; }

    /// <summary>
    /// A player's `ScenePlayer.AnimStateWritesPose`: whether this frame's anim state writes <see cref="MoveX"/>,
    /// <see cref="MoveY"/> and the aim; where it does not, the drawn values echo their per-frame latch (B876).
    /// </summary>
    public bool AnimStateWritesPose { get; init; } = true;

    /// <summary>
    /// A player's `ScenePlayer.AnimStateUpdates`: whether this frame's anim state writes
    /// <see cref="WeaponPoseParameters"/>; where it does not, every parameter echoes its per-frame latch (B876).
    /// </summary>
    public bool AnimStateUpdates { get; init; } = true;

    /// <summary>
    /// The active weapon's `m_PlayerPoseParams` (`tf_playeranimstate.cpp:392-417`): each pose parameter's name and raw
    /// value, from `GetPlayerPoseParamList`, which the anim state sets on the player every update, in order (B876).
    /// </summary>
    public IReadOnlyList<(string Name, float Value)> WeaponPoseParameters { get; init; } = [];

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

    /// <summary>Whether the entity was out of the PVS — dormant on the client — at this moment (B876 review 6, R7).</summary>
    /// <remarks>
    /// Carried apart from <see cref="Hidden"/>, which ORs it with `EF_NODRAW`: a holstered weapon that leaves keeps its flag,
    /// so dormancy read as hidden-without-the-flag missed it (`IsDormant`, `NotifyShouldTransmit`).
    /// </remarks>
    public bool OutOfPvs { get; init; }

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
/// <param name="ClientSideAnimated">
/// Whether the CLIENT advances this entity's cycle — <c>m_bClientSideAnimation</c>, which is
/// membership in the engine's client-side animation list (B259).
/// </param>
/// <param name="DeathSequence">
/// The death animation a CORPSE plays, by label, or null for everything else (B323).
/// <para>
/// **A name rather than an index, because only the model knows which index a label is.** The
/// decision — which of TF2's two death animations, and whether the coin flip kept it — is made
/// where models cannot be opened; <c>EntityModelSet.UpdateClientSideAnimations</c> resolves it with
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
/// light cache from. Null everywhere else.
/// </param>
/// <param name="StaticFade">A static prop's distance fade entry (B430); null everywhere else.</param>
/// <param name="StaticScreen">A static prop's screen-fade inputs (B432); null everywhere else.</param>
/// <param name="CorpseInvisibility">A cloaked corpse's own invisibility; 0 everywhere else.</param>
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
/// Which occupant of the slot this is (B727): the wire's serial, <see cref="ScenePropTrack.SerialNumber"/>. The engine makes
/// a new object for a new serial (<c>C_BaseEntity::Init( entnum, iSerialNum )</c>, <c>c_baseentity.cpp:1088</c>), so state
/// kept per entity index restarts when this changes. Zero for what is not a track — a player, a corpse, a viewmodel.
/// </param>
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

    // **Which econ item this is, and which class it is, so a model-less weapon can still be
    // named.** A weapon's model comes from `items_game.txt` rather than from the wire —
    // `pItem->GetPlayerDisplayModel( iClass, team )`, `econ_entity.cpp:1167` — and measured on
    // `cp_fulgur` every `CWeaponMedigun` networks neither `m_nModelIndex` nor
    // `m_iWorldModelIndex` while stating item 211, the stock Medi Gun. `WeaponPropModels` turns
    // the pair into a path; the item is the answer and the class name is the stock fallback for
    // an item that has no `model_player` of its own.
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
    // only the timeline knows.
    //
    // **Not `IsEnemy`, and the difference matters.** With no local player at all — a SourceTV
    // recording — the engine's `pLocalPlayer &&` short-circuits and the visualizer DRAWS. "On the
    // recorder's team" is false there, which is the same answer; "is an enemy" would also be false
    // and would give the opposite one.
    bool OfRecordersTeam = false,

    // **The wire's half of `IterateAttributes`, unresolved** (B234). Null is the honest default
    // for everything that is not an econ entity — a door has no attribute lists, not empty ones —
    // and only `DemoTimeline` can fill it, because only the accumulated entity state holds the
    // two lists and the item id. The consumer completes the resolution with the schema's branch 4.
    EconAttributeWire? Econ = null,

    // **Whether this prop is drawn in the first-person view** (B252), which decides the
    // display-flag mask its attachments are filtered by — `kAttachedModelDisplayFlag_ViewModel`
    // against `WorldModel`, the two masks `DrawEconEntityAttachedModels` is called with. False is
    // the true answer everywhere but `ViewmodelScene`'s three construction sites, which are the
    // first-person scene by definition.
    bool FirstPerson = false,

    // **Whether the CLIENT advances this entity's cycle** - `m_bClientSideAnimation`, which is
    // membership in the engine's client-side animation list (B259). `UpdateClientSideAnimations`
    // walks that list rather than every entity, so a prop that did not ask takes its cycle off the
    // wire and the client advances nothing for it.
    //
    // Appended for the reason every parameter above says: they are positional, so inserting one
    // silently re-maps every call site.
    bool ClientSideAnimated = false,

    // **The death animation a CORPSE plays, by label, or null for everything else** (B323). Carried
    // as a NAME rather than an index because only the model knows which index a label is, and the
    // decision is made where models cannot be opened — `RagdollDeath.SequenceFor` reads the damage
    // type and draws the coin, `EntityModelSet.UpdateClientSideAnimations` resolves it with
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
    // a live entity — `DemoTimeline` dereferences it as `GetWeaponAssociatedWith` does, drawn or not. Null for everything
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
    VisionModels? Vision = null);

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
/// <param name="ClientSideAnimated"><c>m_bClientSideAnimation</c>, networked per update (<c>c_baseanimating.cpp:190</c>).</param>
/// <param name="ItemTeam">The item view's <c>m_iTeamNumber</c>, or null (B754).</param>
/// <param name="WeaponAssociatedWith">A wearable's controlling weapon, slot and serial, or null (B770).</param>
/// <param name="RepurposedForTaunt">A weapon's <c>m_bBeingRepurposedForTaunt</c> (B770).</param>
/// <param name="BoneMergeFastCull"><c>EF_BONEMERGE_FASTCULL</c>, wire or class (B69).</param>
/// <param name="Received">An econ item's update tick, so every update of one is a stamp; null for anything else (B69).</param>
/// <param name="EffectsReceived">The last update that carried <c>m_fEffects</c>, or the creation (B69 h).</param>
/// <param name="ExtraWearable">A weapon's <c>m_hExtraWearable</c>, slot and serial, or null (B69).</param>
/// <param name="ExtraWearableViewModel">A weapon's <c>m_hExtraWearableViewModel</c>, slot and serial, or null (B69).</param>
/// <param name="MoveType"><c>m_MoveType</c>: the wire's <c>movetype</c>, or <c>MOVETYPE_NONE</c> (0) until one is stated (B876 review 3).</param>
/// <param name="Vision">What <c>ValidateModelIndex</c> chooses among at every draw, or null (B873 review 6).</param>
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
    bool ClientSideAnimated = false,
    int? ItemTeam = null,
    (int Entity, int Serial)? WeaponAssociatedWith = null,
    bool RepurposedForTaunt = false,
    bool BoneMergeFastCull = false,
    int? Received = null,
    int EffectsReceived = 0,
    (int Entity, int Serial)? ExtraWearable = null,
    (int Entity, int Serial)? ExtraWearableViewModel = null,
    int MoveType = 0,
    VisionModels? Vision = null)
{
    /// <summary>Which of Valve's model types the path names — <see cref="ScenePropTrack.Kind"/>'s rule.</summary>
    public SceneModelKind Kind => ScenePropTrack.KindOf(ModelPath, ItemDefinitionIndex);
}

/// <summary>
/// One entity's pose over the whole demo, stored as the moments it changed.
/// </summary>
/// <remarks>
/// **Keyframes rather than a pose per tick, and the arithmetic decided it.** A 1,600-second demo
/// is about 106,000 frames and a match carries a few hundred model-bearing entities, so a pose per
/// entity per frame is tens of millions of records — for a scene in which most of them never move.
/// A health pack that sits still all match costs one keyframe.
///
/// It also matches what a demo is. The stream sends only what changed, so the moments recorded
/// here are exactly the moments the demo spoke. Nothing is interpolated between them: a door that
/// opened at tick 900 was shut at 899, and inventing a position halfway would be this project
/// making up data it was not given.
/// </remarks>
public sealed class ScenePropTrack : InterpolatedHistory.IPruneCuts, IWeaponModelState
{
    /// <summary>
    /// The STATE each update stated, by arrival — everything that is not interpolated (B382).
    /// </summary>
    /// <remarks>
    /// **State is not a history in the engine and does not need one.** `m_fEffects`, `m_nSequence`,
    /// `m_flModelScale`, `m_nBody` and the rest are plain networked members assigned on receipt; only the
    /// variables `AddVar` registers have a changetime at all (<c>c_baseentity.cpp:875</c>). So the right
    /// answer for state is "the latest update at or before the drawn moment", which is a list keyed by
    /// ARRIVAL — and collapsing a repeat is correct here, because a state that did not change states
    /// nothing new.
    ///
    /// **The interpolated values are NOT read from this list.** They live in
    /// <see cref="_simulation"/>, <see cref="_animation"/> and <see cref="_poseParameters"/> — one per
    /// registered variable, as the engine keeps them, which is the whole of B382.
    /// </remarks>
    private readonly PoseKeyframes _keyframes = new();

    /// <summary>The pose last stored, as the caller gave it, for the repeat test in <c>Add</c>.</summary>
    private ScenePose _lastAdded;

    /// <summary>
    /// Origin and angles, stamped with <c>GetSimulationTime()</c> (B382).
    /// </summary>
    /// <remarks>
    /// **Appended when `originChanged || anglesChanged || simTimeChanged`**, which is the condition
    /// `PostDataUpdate` uses to fire the simulation latch group (<c>c_baseentity.cpp:2575</c>). Never
    /// collapsed, because `AddToHead` is unconditional.
    ///
    /// **Origin and angles share one history, and the equivalence is provable.** Both are registered
    /// `LATCH_SIMULATION_VAR` with no further flags (<c>c_baseentity.cpp:905</c>, <c>:906</c>), so they
    /// are appended in the same call with the same changetime and their entry lists are parallel
    /// entry-for-entry. **What would falsify it:** a `LATCH_SIMULATION_VAR` variable also carrying
    /// `EXCLUDE_AUTO_LATCH`, or one latched outside `OnLatchInterpolatedVariables`. Neither exists.
    /// </remarks>
    private readonly InterpolatedHistory _simulation = new(SimulationComponents);

    /// <summary>How many floats a simulation entry carries — an origin and an angle.</summary>
    private const int SimulationComponents = 6;

    /// <summary>How many floats a cycle entry carries — the cycle, and the sequence it belongs to.</summary>
    /// <remarks>
    /// **`m_iv_flCycle` is a <c>CInterpolatedVar&lt;float&gt;</c>, so the engine's width is one.** The
    /// second component is this project's, and it is here because the engine does not need it: it clears
    /// the whole history when a sequence starts (<c>c_baseanimating.cpp:4747</c>), where a viewer that can
    /// scrub cannot clear anything. So each entry records which animation it belongs to and
    /// <see cref="InterpolateCycle"/> refuses to blend across a change. Marked non-looping and never read
    /// from a respaced sample — see <see cref="CycleSequence"/>. B383 is the divergence that remains.
    /// </remarks>
    private const int CycleComponents = 2;

    /// <summary>Which component of a cycle entry holds the sequence.</summary>
    private const int CycleSequence = 1;

    /// <summary>
    /// The cycle, stamped with <c>GetAnimTime()</c> (B382).
    /// </summary>
    /// <remarks>
    /// **Appended when `animTimeChanged`** (<c>c_baseentity.cpp:2584</c>), which is a different moment
    /// from the simulation latch: measured on the 2013 SourceTV foundry recording, the two clocks
    /// disagree by more than eight ticks on 95.5% of the updates carrying both.
    ///
    /// **Not shared with the pose parameters, unlike origin and angles.** The engine registers
    /// `m_flCycle` with `EXCLUDE_AUTO_INTERPOLATE` added when the entity animates client-side
    /// (<c>c_baseanimating.cpp:896</c>) while `m_flPoseParameter` beside it never carries that
    /// (<c>:890</c>) — different flags, so no equivalence argument is available and they are not merged.
    /// <see cref="_poseParameters"/> is that separate history.
    ///
    /// **The cycle component's looping flag is the PLAYING sequence's, per question** (B726, closing the item B382 and
    /// B383 left open): `m_iv_flCycle.SetLooping( IsSequenceLooping( GetSequence() ) )` runs every frame
    /// (<c>c_baseanimating.cpp:4471-4472</c>). A history shared by every frame and every seek cannot hold a per-frame
    /// flag, so <see cref="At(double)"/> passes it to the respacing (<see cref="LoopingCycle"/> or
    /// <see cref="StraightCycle"/>) and to <see cref="InterpolateCycle"/>; the history's own flags stay unset.
    ///
    /// **Only the cycle wraps.** The sequence in component <see cref="CycleSequence"/> is not a value the
    /// engine interpolates at all, so it is never looping and is read only from a stored entry.
    /// </remarks>
    private readonly InterpolatedHistory _animation = new(CycleComponents);

    /// <summary>The cycle history's flags for a looping sequence: the cycle wraps, the sequence does not.</summary>
    private static readonly bool[] LoopingCycle = [true, false];

    /// <summary>The cycle history's flags for a one-shot: nothing wraps.</summary>
    private static readonly bool[] StraightCycle = [false, false];

    /// <summary>
    /// The pose parameters, stamped with <c>GetAnimTime()</c> and reset with the sequence (B382).
    /// </summary>
    /// <remarks>
    /// **Its own history because the engine gives it one** — `AddVar( m_flPoseParameter,
    /// &amp;m_iv_flPoseParameter, LATCH_ANIMATION_VAR )` (<c>c_baseanimating.cpp:890</c>) — and one entry
    /// carries every parameter, because `m_iv_flPoseParameter` is a
    /// <c>CInterpolatedVarArray&lt; float, MAXSTUDIOPOSEPARAM &gt;</c>: the array is the ENTRY's width,
    /// not a list per parameter.
    ///
    /// **Its width starts at <c>MAXSTUDIOPOSEPARAM</c> and becomes the MODEL's parameter count when the
    /// recording sets a model** (B870): `CInterpolatedVarArray`'s constructor calls `SetMaxCount( COUNT )`
    /// (`interpolatedvar.h`, the class at the file's end), and `OnNewModel` calls
    /// `m_iv_flPoseParameter.SetMaxCount( hdr->GetNumPoseParameters() )` (<c>:1124</c>) inside the update that
    /// set the model — <see cref="OnNewModel(ModelFacts, int, IReadOnlyList{float}?)"/>, called by the build at that update. Until B870 it started at
    /// one and was widened at VIEW time, which left every parameter after the first undrawn by the blend.
    ///
    /// **An entry STORES only what the wire stated, up to the width, and reads zeros after it.** The engine's
    /// unsent slots are zero too, so the two are the same array; storing all 24 put a corpus test host at
    /// 11 GB once, because a match has hundreds of tracks and tens of thousands of updates each.
    ///
    /// **The looping flags come from the model with the width**, out of `Pose.loop != 0.0f` (<c>:1130</c>),
    /// so nothing here is set looping by default. That closes the divergence B382 filed as unestablished:
    /// the fixup and <see cref="ArrayBetween"/> now read one table rather than agreeing by construction.
    /// </remarks>
    private readonly InterpolatedHistory _poseParameters = new(MaxStudioPoseParameters, storesPrefix: true);

    /// <summary><c>MAXSTUDIOPOSEPARAM</c> (<c>studio.h</c>), the engine's pose-parameter array length.</summary>
    internal const int MaxStudioPoseParameters = 24;

    /// <summary><c>MAXSTUDIOBONECTRLS</c> (<c>studio.h</c>), the length of <c>m_flEncodedController</c>.</summary>
    internal const int MaxStudioBoneControllers = 4;

    /// <summary>`m_iv_flEncodedController`, stamped with <c>GetAnimTime()</c> (B876).</summary>
    /// <remarks>
    /// **Its own history**: `AddVar( m_flEncodedController, &amp;m_iv_flEncodedController, LATCH_ANIMATION_VAR, true )`
    /// (<c>c_baseanimating.cpp:889</c>), a `CInterpolatedVarArray&lt; float, MAXSTUDIOBONECTRLS &gt;` whose constructor sets
    /// the width to four (<c>interpolatedvar.h:1566-1570</c>) until `OnNewModel` sets the model's count (<c>:1140-1149</c>).
    /// **Its entries are the CLIENT's array, not the wire's**: see <see cref="_controllerLive"/>.
    /// </remarks>
    private readonly InterpolatedHistory _controllers = new(MaxStudioBoneControllers);

    /// <summary>`m_flEncodedController` as the client holds it when an update is latched — the value each entry stores (B876).</summary>
    /// <remarks>
    /// **Not the wire's value**, in two ways the engine has: `OnNewModel` overwrites it with `SetBoneController( i, 0.0 )`
    /// (<c>c_baseanimating.cpp:1148</c>), and every update but a creation first restores it from the last networked value
    /// (`Interp_RestoreToLastNetworked`, <c>c_baseentity.cpp:2164-2167</c>, <c>interpolatedvar.h:682-686</c>) and then
    /// unpacks only the elements the server's delta sent. So on a created entity the overwrite outlives the creation:
    /// `ResetLatched` makes it the last networked value (<c>interpolatedvar.h:750</c>), and an element the server never
    /// changes is never sent again.
    /// </remarks>
    private readonly float[] _controllerLive = new float[MaxStudioBoneControllers];

    /// <summary>`m_LastNetworkedValue` of `m_iv_flEncodedController`: what the next update restores (B876).</summary>
    /// <remarks>
    /// Written by a latch (`NoteChanged( …, bUpdateLastNetworkedValue )`, <c>interpolatedvar.h:651-654</c>,
    /// <c>c_baseentity.cpp:2810-2828</c>) and by `Reset` (<c>interpolatedvar.h:750</c>); an update that latches nothing leaves
    /// it as it was. Zeroed with the width by `SetMaxCount` (<c>:1291-1295</c>) before its `Reset` copies the live value in.
    /// </remarks>
    private readonly float[] _controllerNetworked = new float[MaxStudioBoneControllers];

    /// <summary>Whether each element of the controller history loops, as `OnNewModel` sets them (B876).</summary>
    private bool[] _controllerLoops = new bool[MaxStudioBoneControllers];

    /// <summary>`m_iv_flEncodedController`'s `m_bNeedsToInterpolate` and live writes (B876 reviews 1-2).</summary>
    private readonly LiveValue _controllerWrites = new();

    /// <summary>`m_flPoseParameter` as the client holds it after an update: restored, then what the update carried (B876 review 2).</summary>
    private readonly float[] _poseLive = new float[MaxStudioPoseParameters];

    /// <summary>`m_LastNetworkedValue` of `m_iv_flPoseParameter`, which the next update restores (B876 review 2).</summary>
    private readonly float[] _poseNetworked = new float[MaxStudioPoseParameters];

    /// <summary>`m_iv_flPoseParameter`'s `m_bNeedsToInterpolate` and live writes (B876 review 2).</summary>
    private readonly LiveValue _poseWrites = new();

    /// <summary>`m_flCycle` and the sequence beside it, as the client holds them after an update (B876 review 2).</summary>
    private readonly float[] _cycleLive = new float[CycleComponents];

    /// <summary>`m_LastNetworkedValue` of `m_iv_flCycle` (B876 review 2); the sequence beside it is a plain member, never restored.</summary>
    private float _cycleNetworked;

    /// <summary>`m_iv_flCycle`'s `m_bNeedsToInterpolate` and live writes (B876 review 2).</summary>
    private readonly LiveValue _cycleWrites = new();

    /// <summary>
    /// The last update's arrival and the `m_flCycle` it left (restored, then unpacked), for a flip's seed: the timeline notes
    /// a flip before adding its own update, so this is always the update read before it — one at the flip's own tick
    /// included (B876 review 5, A6).
    /// </summary>
    private (int Tick, float Cycle)? _lastCycleUpdate;

    /// <summary>How many controllers the model declares, or null before the install has said (B876 review 1).</summary>
    /// <remarks>Zero skips the history: nothing reads `m_flEncodedController` on a model with no controller.</remarks>
    private int? _declaredControllers;

    /// <summary>The animation time the wire last stated, or null while it has stated none: `m_flAnimTime` (B876 review 1).</summary>
    /// <remarks>
    /// **Null is the constructor's zero, and it never changes while nothing is sent**: a client-side-animated entity's send
    /// table omits the time (`SendProxy_ClientSideAnimation`), so `animTimeChanged` (<c>c_baseentity.cpp:2570</c>) is false
    /// on every update and `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )` (<c>:2584-2587</c>) never runs.
    /// </remarks>
    private int? _statedAnimationTime;

    /// <summary>One `CInterpolatedVar&lt; C_AnimationLayer &gt;` per element of `m_AnimOverlay`, by element, each life in turn (B876).</summary>
    /// <remarks>
    /// **A life ends when the vector shrinks past the element**: `ResizeAnimationLayerCallback` removes the watchers
    /// (<c>c_baseanimatingoverlay.cpp:91-100</c>), so an element that comes back is a new `CInterpolatedVar` — an empty
    /// history, width one and no looping flag (<c>interpolatedvar.h:1582-1586</c>, <c>:1288-1297</c>).
    /// </remarks>
    private readonly List<LayerLife>?[] _layerLives = new List<LayerLife>?[SceneAnimationLayers.MaximumOverlays];

    /// <summary>How many floats a layer entry carries: sequence, cycle, prev cycle, weight, order (B876).</summary>
    /// <remarks>
    /// The networked members of `C_AnimationLayer` (<c>c_baseanimatingoverlay.cpp:40-46</c>). The rest of the struct is the
    /// client's own and constant for a networked layer, so `NoteChanged`'s `memcmp` of the whole struct
    /// (<c>interpolatedvar.h:636</c>) is a compare of these.
    /// </remarks>
    private const int LayerComponents = ClientEntity.LayerFields;

    private const int LayerSequence = ClientEntity.LayerSequence;

    private const int LayerCycle = ClientEntity.LayerCycle;

    private const int LayerPrevCycle = ClientEntity.LayerPrevCycle;

    private const int LayerWeight = ClientEntity.LayerWeight;

    private const int LayerOrder = ClientEntity.LayerOrder;

    /// <summary>One element's `CInterpolatedVar&lt; C_AnimationLayer &gt;` from the update that made it (B876).</summary>
    private sealed class LayerLife(int from)
    {
        /// <summary>The arrival of the update whose resize made the watcher.</summary>
        public int From { get; } = from;

        /// <summary>The arrival of the update whose resize removed it, or never.</summary>
        public int Until { get; set; } = int.MaxValue;

        /// <summary>The element's history.</summary>
        public InterpolatedHistory History { get; } = new(LayerComponents);

        /// <summary>The element's live `C_AnimationLayer`, which a latch stores — the unpacked fields over the restored ones.</summary>
        /// <remarks>Constructed zero, its order unused (<see cref="ReceiveLayers"/>).</remarks>
        public float[] Live { get; } = [0f, 0f, 0f, 0f, SceneAnimationLayers.MaximumOverlays];

        /// <summary>
        /// `m_LastNetworkedValue`: zeros from the constructor's `SetMaxCount( 1 )` (<c>interpolatedvar.h:1291-1295</c>), then
        /// each latch's and each reset's value.
        /// </summary>
        public float[] Networked { get; } = new float[LayerComponents];

        /// <summary>The arrivals of the latches whose sequence differed from the latch before them, ascending (B876).</summary>
        /// <remarks>Only these can make a pair the guard fires on, so the no-view rule walks the frames after each.</remarks>
        public List<int> SequenceChanges { get; } = [];

        /// <summary>The sequence the last latch stored, or null before any.</summary>
        public float? LatchedSequence { get; set; }

        /// <summary>The element's `m_bNeedsToInterpolate` and live writes (B876 reviews 1-2); armed by the resize that made it.</summary>
        public LiveValue Writes { get; } = new();
    }

    /// <summary>
    /// One interpolated variable's `m_bNeedsToInterpolate` and its live value — what draws while the interpolation is not
    /// writing it (B876 reviews 1-2, including what review 1 filed as B886's widened half).
    /// </summary>
    /// <remarks>
    /// **`m_bNeedsToInterpolate`** is set when the variable is added (`AddVar`, <c>c_baseentity.cpp:6404</c> — at
    /// construction, and for a layer element again at every resize, `ResizeAnimationLayerCallback` removing and re-adding
    /// every surviving watcher, <c>c_baseanimatingoverlay.cpp:84-108</c>) and by a latch whose `NoteChanged` found the value
    /// changed (<c>c_baseentity.cpp:2828-2829</c>, the `memcmp` of <c>interpolatedvar.h:633-639</c>). `Reset` does not set
    /// it (<c>interpolatedvar.h:740-751</c>, <c>c_baseentity.cpp:5865-5875</c>). It is cleared the first frame `Interpolate`
    /// reports no more changes (<c>c_baseentity.cpp:879-887</c>), and from then nothing writes the variable but the
    /// network: each update's `PreDataUpdate` restores the last networked value (<c>:2164-2167</c>,
    /// <c>interpolatedvar.h:682-686</c>) and the unpack writes what it carried, latched or not. That live value draws.
    ///
    /// **Stored only where it can differ from the history**: a latch's live value IS the entry it appended, so a latch is
    /// a marker, and a non-latching write equal to the last value noted is not stored — no allocation for a variable that
    /// latches every update.
    /// </remarks>
    internal sealed class LiveValue
    {
        /// <summary>The arrivals that set `m_bNeedsToInterpolate`, ascending.</summary>
        private readonly List<int> _arms = [];

        /// <summary>From each arrival, the live value an unlatched write left, or null for a latch's (the history's entry).</summary>
        private readonly List<(int From, float[]? Live)> _writes = [];

        /// <summary>The last live value noted, which a write equal to it need not store.</summary>
        private float[] _last = [];

        /// <summary>
        /// The arming a trim kept from before its cut, and when it was first interpolated — itself, a later listing, or not
        /// by the cut (null) — as the untrimmed track answered under its own schedule (review 3, item 5).
        /// </summary>
        public (int Arm, int? Effective)? Carried { get; set; }

        /// <summary>Notes an `AddVar`: the variable interpolates again.</summary>
        /// <param name="at">The arrival.</param>
        public void Armed(int at)
        {
            if (_arms.Count == 0 || _arms[^1] != at)
            {
                _arms.Add(at);
            }
        }

        /// <summary>Notes a latch: its value is the history's newest entry, and it re-arms only when it changed the value.</summary>
        /// <param name="at">The arrival.</param>
        /// <param name="live">The value latched.</param>
        /// <param name="changed">`NoteChanged`'s answer.</param>
        public void Latched(int at, ReadOnlySpan<float> live, bool changed)
        {
            if (changed)
            {
                Armed(at);
            }

            Remember(live);

            if (_writes.Count == 0 || _writes[^1].Live is not null)
            {
                _writes.Add((at, null));
            }
        }

        /// <summary>Notes the live value an update that latched nothing left.</summary>
        /// <param name="at">The arrival.</param>
        /// <param name="live">The value.</param>
        public void Wrote(int at, ReadOnlySpan<float> live)
        {
            // Bits, not floats (review 3): a −0 written over a +0 is a different value to the engine's `memcpy`ed live value,
            // and `SequenceEqual` on floats called them equal and dropped it.
            if (MemoryMarshal.AsBytes(live).SequenceEqual(MemoryMarshal.AsBytes(_last.AsSpan())))
            {
                return;
            }

            Remember(live);
            _writes.Add((at, live.ToArray()));
        }

        /// <summary>The newest arming at or before a tick, or null.</summary>
        public int? ArmedBy(int now)
        {
            for (int index = _arms.Count - 1; index >= 0; index--)
            {
                if (_arms[index] <= now)
                {
                    return _arms[index];
                }
            }

            return null;
        }

        /// <summary>
        /// Notes the var-map removal of a predicted entity's variable (review 3): its live value from here persists across
        /// updates, so it is stored whole — a latch's marker would leave it to a history nothing reads while removed.
        /// </summary>
        /// <param name="at">The arrival of the update that made the entity predictable.</param>
        /// <param name="live">The live value then.</param>
        public void Removed(int at, ReadOnlySpan<float> live)
        {
            Remember(live);

            if (_writes.Count > 0 && _writes[^1].From == at)
            {
                _writes[^1] = (at, live.ToArray());
                return;
            }

            _writes.Add((at, live.ToArray()));
        }

        /// <summary>Whether any update at or before a tick noted a live value: a latch's marker counts (review 3).</summary>
        public bool NotedBy(int update) => IndexAtOrBefore(update) >= 0;

        /// <summary>The live value an update left when it differs from the history's newest entry, else null.</summary>
        public float[]? LiveAt(int update) => IndexAtOrBefore(update) is int index and >= 0 ? _writes[index].Live : null;

        /// <summary>The first record after a tick, or null (a wake for <see cref="Motion"/>; a latch's is an arrival anyway).</summary>
        /// <remarks>A binary search (review 3): the records ascend by arrival, and this ran from the first per track per wake.</remarks>
        public int? WriteAfter(int now) =>
            IndexAtOrBefore(now) + 1 is int next && next < _writes.Count ? _writes[next].From : null;

        /// <summary>The newest record at or before a tick, or −1.</summary>
        private int IndexAtOrBefore(int tick)
        {
            int low = 0;
            int high = _writes.Count - 1;
            int found = -1;

            while (low <= high)
            {
                int middle = low + ((high - low) / 2);

                if (_writes[middle].From <= tick)
                {
                    found = middle;
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            return found;
        }

        /// <summary>Drops what no question at or after a cut can reach: everything but the last before it.</summary>
        public void DropBefore(int cut)
        {
            int keep = 0;

            while (keep + 1 < _arms.Count && _arms[keep + 1] <= cut)
            {
                keep++;
            }

            _arms.RemoveRange(0, keep);
            keep = 0;

            while (keep + 1 < _writes.Count && _writes[keep + 1].From <= cut)
            {
                keep++;
            }

            _writes.RemoveRange(0, keep);

            // A copy copies a list's capacity, not its count; this runs before every checkpoint (D217 step 4).
            _arms.TrimIfSparse();
            _writes.TrimIfSparse();
        }

        private void Remember(ReadOnlySpan<float> live)
        {
            if (_last.Length != live.Length)
            {
                _last = new float[live.Length];
            }

            live.CopyTo(_last);
        }
    }


    /// <summary>The last values received, for the engine's three changed-tests.</summary>
    /// <remarks>
    /// **`PostDataUpdate` compares against the previous NETWORKED values** — `m_vecOldOrigin`,
    /// `m_vecOldAngRotation`, `m_flOldSimulationTime`, `m_flOldAnimTime` — not against the history head.
    /// Comparing against the head would be a different test whenever an update arrives that restates a
    /// value the head does not hold.
    /// </remarks>
    private (float X, float Y, float Z, float Pitch, float Yaw, float Roll)? _lastReceived;

    private int? _lastSimulationTime;

    /// <summary>
    /// For each keyframe, the last tick the demo restated that same pose.
    /// </summary>
    /// <remarks>
    /// **Parallel to <see cref="_keyframes"/> rather than folded into it**, so the public
    /// <see cref="Keyframes"/> shape and everything reading it are untouched. Equal to the
    /// keyframe's own tick for a pose stated once, and later for one held.
    ///
    /// This is the interval an interpolation may legitimately run over. A demo states a stationary
    /// entity's pose repeatedly and those repeats are collapsed, so without this the gap between two
    /// stored keyframes reads as the duration of the movement between them — which for a door is
    /// ten seconds of drift instead of a tenth of a second of travel.
    /// </remarks>
    private readonly List<int> _heldUntil = [];

    /// <summary>
    /// For each keyframe, when the entity said the value applied.
    /// </summary>
    /// <remarks>
    /// **The engine's <c>changetime</c>, which is not the packet's tick** (B273).
    /// <c>OnLatchInterpolatedVariables</c> stamps every simulation-latched variable with the
    /// entity's own <c>GetSimulationTime()</c> (<c>c_baseentity.cpp:2806</c>), and this project
    /// used the packet tick for both purposes.
    ///
    /// Carried alongside rather than replacing the keyframe's tick, because the two answer
    /// different questions: the tick orders the list and dates the state changes a pose carries,
    /// while this dates the interpolated quantities inside it. Measured on the 2013 SourceTV
    /// foundry recording, `CTFPlayer` splits exactly 50/50 between a lag of 0 and 4 ticks — so the
    /// players, the fastest things on screen, were sampled with 60 ms of jitter that no other
    /// entity shared.
    /// </remarks>
    private readonly List<int> _appliedAt = [];

    /// <summary>
    /// Every update received, as strided runs stating one parity, each carrying the newest update of a different parity
    /// before its stretch (B878).
    /// </summary>
    /// <remarks>
    /// **Not the keyframes**: `Add` collapses a restatement into the keyframe before it, and the engine resets the cycle
    /// history at a restatement too when its parity differs from the last bone setup's. **Runs, because an animating prop
    /// updates every tick or every few**: one record per update was twelve bytes an update for the whole recording.
    /// **`Before`**, so a parity back at the setup's — eight starts unseen, or a recreated counter — still leaves the
    /// newest update that differed as the reset, however many runs back it lies.
    /// </remarks>
    private readonly List<UpdateRun> _updates = [];

    /// <summary>How many runs of updates this track holds — what a trim bounds (B878 review 5).</summary>
    internal int UpdateRunCount => _updates.Count;

    /// <summary>
    /// Updates every <c>Stride</c> ticks from <c>First</c> to <c>Last</c> (0 for a single update), stating one parity, and
    /// <c>Before</c>, the newest update stating a different parity before this run's stretch of it — null for none (B878).
    /// </summary>
    /// <remarks>
    /// **A stride, not consecutive ticks**: a SourceTV demo's snapshots, or a POV demo at a low update rate, arrive a
    /// fixed number of ticks apart, and runs of consecutive ticks would make every update its own run (review 4, Fable).
    /// **`Before` carried, not searched**: it is what eight wrapped starts look back to, and a search for it kept every
    /// run since the last parity change from a trim — every run of a prop that never changed one (review 5, Sonnet, the
    /// cavecrew reviewer).
    /// </remarks>
    private readonly record struct UpdateRun(int First, int Last, int Stride, int Parity, int? Before)
    {
        /// <summary>
        /// The newest update of this run at or before a tick at or after its first — the run <c>NewestRunAtOrBefore</c>
        /// finds for that tick, its only caller's (review 5: a "none" here would read as a reset tick).
        /// </summary>
        public int NewestAtOrBefore(int tick) =>
            tick >= Last || Stride == 0 ? Last : First + ((tick - First) / Stride * Stride);
    }


    /// <summary>
    /// For each keyframe, when the entity said its ANIMATION applied.
    /// </summary>
    /// <remarks>
    /// **The engine's second latch clock, and it is a second history rather than a second stamp**
    /// (B274). <c>GetLastChangeTime</c> returns <c>GetAnimTime()</c> for <c>LATCH_ANIMATION_VAR</c>
    /// — which for this project is exactly <see cref="ScenePose.Cycle"/> and
    /// <see cref="ScenePose.PoseParameters"/> — where <see cref="_appliedAt"/> serves origin and
    /// angles. Measured on the 2013 SourceTV foundry recording, the two disagree by more than eight
    /// ticks on 95.5% of the updates carrying both, so neither can stand in for the other: an
    /// entity that animates without moving keeps one simulation time while its animation time runs
    /// on.
    ///
    /// **One list, two search keys, and both are non-decreasing** — which is what makes this cheap.
    /// A server stamps both clocks monotonically, so the keyframes are ordered by animation time as
    /// well as by arrival, and the second lookup is another binary search over the same array
    /// rather than a second list to maintain.
    /// </remarks>
    private readonly List<int> _animationAppliedAt = [];

    /// <summary>
    /// How far behind the requested tick a pose is sampled — the engine's <c>cl_interp</c>.
    /// </summary>
    /// <remarks>
    /// **This is the delay a client renders at, not a smoothing fudge.** Drawing the recent past
    /// is what lets a client interpolate at all — at the present moment there is nothing yet to
    /// interpolate toward.
    ///
    /// **It was seven and the engine's answer is eight** (B267). The old derivation was right as
    /// far as it went — 0.1 seconds at 66.67 ticks is 6.67, rounded to seven — and stopped one
    /// term early. <c>C_BaseEntity::GetInterpolationAmount</c> (`c_baseentity.cpp:5920`) returns
    /// <c>TICKS_TO_TIME( TIME_TO_TICKS( GetClientInterpAmount() ) + serverTickMultiple )</c> on the
    /// branch that names demo playback, so the rounding is followed by a whole extra tick. Every
    /// interpolated entity was drawn one tick nearer the present than the engine draws it.
    ///
    /// Derived through <see cref="DelayTicksFor"/> rather than stated, so the reasoning is code
    /// and the tick interval is an input.
    ///
    /// **By tick, not one number** (B849): `GetClientInterpAmount` is computed when asked, under the server's bounds as
    /// they stand, so the delay at a tick is <see cref="InterpolationSchedule.TicksAt"/> that tick.
    /// </remarks>
    internal InterpolationSchedule Interpolation { get; set; } = InterpolationSchedule.Tf2Default;

    /// <summary>The engine's playback clock against the demo's (B880 review 10): every target is moved back by its lag.</summary>
    /// <remarks>
    /// The stamps in the histories sit on the server's axis carried at one fixed offset (<see cref="ClientClock"/>); the
    /// frame at demo tick <c>d</c> draws at the server time its newest packet set, which on that axis is
    /// <c>d − <see cref="ClientClock.LagAt"/>(d)</c>. Each <c>Reset()</c>'s <c>curtime</c> is that same clock. The
    /// recording's playthrough clock on every path: a seek draws what playing there draws (D270).
    /// </remarks>
    internal ClientClock Clock { get; set; } = ClientClock.None;

    /// <summary>The engine's <c>curtime</c> at a whole demo tick, on the stamp axis: the client clock's, between packets.</summary>
    private int Curtime(int tick) => tick - Clock.LagAt(tick);

    /// <summary>
    /// Each update's packet <c>curtime</c> less its arrival, held by arrival (B880 review 12b, item 5): what a reset at that
    /// update seeds with, read whenever it is asked — an unseen cycle reset is read frames after its update.
    /// </summary>
    /// <remarks>
    /// Held, so only a change of the difference costs an entry: it moves where the packet's server tick and the demo tick
    /// drift apart, not with every packet.
    /// </remarks>
    private readonly HeldValues<int> _packetCurtimes = new();

    /// <summary>The creating packet's <c>curtime</c> on the stamp axis: the creation <c>Reset()</c>'s (B880 review 11, item 9).</summary>
    private int? _bornCurtime;

    /// <summary>Birth on the stamp axis: carried from the creating packet, not the clock's lag read later at its demo tick.</summary>
    /// <remarks>The first keyframe's <c>Add</c> sets it, and nothing reads birth before a keyframe exists.</remarks>
    private int Born => _bornCurtime.GetValueOrDefault();

    /// <summary>
    /// The packet <c>curtime</c> of the update that arrived at a tick: <c>CClientState::ProcessTick</c> (engine.dll x64 PE stamp
    /// <c>0x6AC41507</c>, <c>0x1801fb8c0</c>) sets it from the packet's <c>net_Tick</c>, not the client clock. What a reset
    /// at an update's arrival seeds with (B880 review 11, review 12b item 5).
    /// </summary>
    /// <remarks>
    /// With no update yet — a hand-built track reset before anything was added — there is no packet, and the client clock
    /// at the tick is the only <c>curtime</c> there is.
    /// </remarks>
    internal int PacketCurtime(int at) => _packetCurtimes.TryAt(at, out int behind) ? at + behind : Curtime(at);

    /// <summary>TF2's tick interval, and the fallback when a demo states none.</summary>
    /// <remarks>
    /// Every demo in the corpus measures 66.67 ticks a second, era specimens included, so this is
    /// the observed rate rather than an assumed one — and a header that states nothing is a real
    /// case (`docs/memory/a-header-written-last-is-absent.md`).
    /// </remarks>
    public const double Tf2TickInterval = 0.015d;

    /// <summary>TF2's <c>cl_interp</c> default, which is what a demo is replayed at.</summary>
    /// <remarks>
    /// <c>GetClientInterpAmount</c> (`cdll_bounded_cvars.cpp:127`) takes
    /// <c>MAX( cl_interp, cl_interp_ratio / cl_updaterate )</c>; at TF2's defaults that is
    /// <c>MAX( 0.1, 2/66 )</c> = 0.1. A recording does not carry the recorder's own cvars, so this
    /// is the setting a viewer has to assume.
    /// </remarks>
    public const double DefaultInterpolation = 0.1d;

    /// <summary>How many ticks behind the present an entity is drawn.</summary>
    /// <param name="intervalPerTick">The demo's seconds per tick; non-positive falls back to TF2's.</param>
    /// <param name="interpolation">The client's interp amount in seconds.</param>
    /// <returns>The delay in ticks.</returns>
    /// <remarks>
    /// **Valve's arithmetic, term for term** — <c>TIME_TO_TICKS( dt )</c> is
    /// <c>(int)( 0.5f + dt / TICK_INTERVAL )</c> (`shareddefs.h:17`), which rounds to NEAREST
    /// rather than truncating, and <c>GetInterpolationAmount</c> adds <c>serverTickMultiple</c>
    /// afterwards — one, except on a server simulating alternate ticks.
    ///
    /// Kept in TICKS rather than converted back to time because this class indexes keyframes by
    /// tick; the engine's `TICKS_TO_TIME` on the way out is for a caller that wants seconds.
    /// </remarks>
    public static int DelayTicksFor(
        double intervalPerTick, double interpolation = DefaultInterpolation)
    {
        double interval = intervalPerTick > 0d ? intervalPerTick : Tf2TickInterval;

        return (int)(0.5d + (interpolation / interval)) + 1;
    }

    private int _endTick = int.MaxValue;

    /// <summary>Starts a track for one entity.</summary>
    /// <param name="entityIndex">Slot in the entity table.</param>
    /// <param name="modelPath">The model this entity draws as.</param>
    /// <param name="serialNumber">The engine's serial for this occupant of the slot.</param>
    public ScenePropTrack(int entityIndex, string modelPath, int serialNumber = 0)
    {
        EntityIndex = entityIndex;
        ModelPath = modelPath;
        SerialNumber = serialNumber;
    }

    /// <summary>Slot in the entity table.</summary>
    public int EntityIndex { get; }

    /// <summary>The model this entity draws as.</summary>
    /// <remarks>
    /// **Kept current, because the engine re-applies the model on every update** — the same reason
    /// <see cref="AttachedTo"/> is, and the two are set on adjacent lines in
    /// <c>C_BaseEntity::PostDataUpdate</c> (<c>client/c_baseentity.cpp:2603</c>):
    ///
    /// <code>
    ///   HierarchySetParent(m_hNetworkMoveParent);
    ///   MarkMessageReceived();
    ///   // Make sure that the correct model is referenced for this entity
    ///   ValidateModelIndex();
    ///   if ( updateType == DATA_UPDATE_CREATED ) { ... }
    /// </code>
    ///
    /// Both calls sit ABOVE the <c>DATA_UPDATE_CREATED</c> test, so both run every update, and
    /// <c>ValidateModelIndex</c> ends in <c>SetModelByIndex( m_nModelIndex )</c>
    /// (<c>c_baseentity.cpp:2531</c>). This project followed the parent and fixed the model at
    /// construction — half the mechanism.
    ///
    /// **What that cost is not a corner case, because a creating update rarely carries the model.**
    /// An entity is created as a delta against its class's INSTANCE BASELINE, which is one
    /// representative entity's state, so everything the creating update does not mention comes from
    /// whatever entity happened to supply the baseline. Measured on `cp_fulgur`, slot 432 — the BLU
    /// spawn's windowed door:
    ///
    /// <code>
    ///   Enter 432 serial 998 props 2  modelindex 1154 origin (3440 -2096 240)   &lt;- baseline
    ///   Enter 432 serial 998 props 11 modelindex 1177 origin (2 0 -59)          &lt;- the real values
    /// </code>
    ///
    /// 1154 is `resupply_locker.mdl` and `(3440 -2096 240)` is `prop_locker_blu_5`'s world origin
    /// out of the map's entity lump. The door was a resupply cabinet for the rest of the recording,
    /// and nine other entities took that same baseline's identity the same way. The owner's report
    /// was that the spawn gates and the health cabinet do not draw.
    ///
    /// **Not a reason to stop merging the baseline** — `CL_CopyNewEntity` does exactly that, and
    /// the engine simply overwrites the guess on the next update because it re-reads the index.
    /// Removing the merge would trade this defect for B132's.
    ///
    /// Set through <see cref="Follow"/> rather than by a bare setter, so an empty path — an entity
    /// whose model has not arrived yet — cannot erase a name the track already has.
    /// </remarks>
    public string ModelPath { get; private set; }

    /// <summary>Re-applies the entity's model, as <c>ValidateModelIndex</c> does each update.</summary>
    /// <param name="modelPath">What <c>m_nModelIndex</c> now names, or empty when it names nothing.</param>
    /// <remarks>
    /// **An empty path is ignored, and that is the engine's behaviour rather than a convenience.**
    /// <c>SetModelByIndex</c> resolves through <c>modelinfo->GetModel</c>
    /// (<c>c_baseentity.cpp:1778</c>) and a model index of zero is the "no model" placeholder, which
    /// leaves the entity drawing what it already had. Treating it as a change would blank the name
    /// of every entity whose update happened not to mention its model.
    /// </remarks>
    internal void Follow(string? modelPath)
    {
        if (!string.IsNullOrEmpty(modelPath))
        {
            ModelPath = modelPath;
        }
    }

    /// <summary>The model the client HOLDS — `C_BaseEntity::model` — which `SetModelPointer` compares against (B873).</summary>
    /// <remarks>
    /// **Not <see cref="ModelPath"/> for a TF weapon**: the wire's is the viewmodel `CBaseCombatWeapon::Equip` sets on the
    /// server (`basecombatweapon_shared.cpp:1012-1015`), or none, and the client's `UpdateModelIndex` sets its own over it
    /// before anything else in the update (`tf_weaponbase.cpp:3455-3484`), so the wire's never becomes the pointer. For
    /// anything else it is the wire's last model. Empty or null is the NULL pointer.
    /// </remarks>
    internal string? HeldModel { get; set; }

    /// <summary>
    /// A TF weapon's client `m_nModelIndex` as a model, which `UpdateModelIndex` and `OnDataChanged` compare before a
    /// `SetModelIndex`; null until one is set (B873 review 5, item 5).
    /// </summary>
    /// <remarks>
    /// **Apart from <see cref="HeldModel"/>, the pointer**: `ValidateModelIndex` sets an `m_nModelIndexOverrides` model with
    /// `SetModelByIndex`, which changes the pointer and leaves `m_nModelIndex` (`c_baseentity.cpp:2494-2532`, `:1775-1792`).
    /// </remarks>
    internal string? ClientModelIndex { get; set; }

    /// <summary>
    /// A TF weapon's `m_iCachedModelIndex` as a model (`tf_weaponbase.cpp:3597-3601`, B873): null while it is 0 — the
    /// constructor's, an empty name's (the precache's entry 0), or the build's own "nothing could answer" — so the next
    /// `GetWorldModelIndex` asks again; "" for -1, kept for good; else the path.
    /// </summary>
    internal string? CachedWorldModel { get; set; }

    /// <summary>
    /// The `m_iViewModelIndex` `C_TFWeaponBuilder::PostDataUpdate` set at creation (`c_tf_weapon_builder.cpp:175-190`, B873
    /// reviews 2-3), "" for -1; null when it set none or a later update restated the field.
    /// </summary>
    internal string? CreatedViewModel { get; set; }

    string? IWeaponModelState.HeldModel { get => HeldModel; set => HeldModel = value; }

    string? IWeaponModelState.ClientModelIndex { get => ClientModelIndex; set => ClientModelIndex = value; }

    string? IWeaponModelState.CachedWorldModel { get => CachedWorldModel; set => CachedWorldModel = value; }

    string? IWeaponModelState.CreatedViewModel { get => CreatedViewModel; set => CreatedViewModel = value; }

    /// <summary>A TF weapon's client `m_nSequence`, which `SetSequence( 0 )` writes and only a received one replaces (B873 review 3).</summary>
    internal int ClientSequence { get; set; }

    /// <summary>Whether the build has put this track in its props or players yet (B873): a bare TF weapon waits.</summary>
    internal bool InOutput { get; set; }

    /// <summary>Which econ item this entity is, when it is one.</summary>
    /// <remarks>
    /// **A weapon's model comes from its ITEM, not from the wire, and for some weapons the wire
    /// carries no model at all.** `CEconEntity::SetModel` resolves
    /// <c>pItem-&gt;GetPlayerDisplayModel( iClass, team )</c> — <c>model_player</c> from
    /// <c>items_game.txt</c> (<c>econ_entity.cpp:1167</c>) — so <c>m_nModelIndex</c> is a
    /// convenience the server sends when it happens to, not the source of truth.
    ///
    /// Measured on `cp_fulgur`, every weapon with an owner. A rocket launcher sends both indices, a
    /// flamethrower sends the world model, and every `CWeaponMedigun` sends NEITHER — while all of
    /// them state their item:
    ///
    /// <code>
    ///   CTFRocketLauncher model  996 worldmodel  426 item   513
    ///   CTFFlameThrower   model none worldmodel  225 item    40
    ///   CWeaponMedigun    model none worldmodel none item   211
    ///   CTFMinigun        model none worldmodel none item 15123
    /// </code>
    ///
    /// **211 is the stock Medi Gun**, so the information was never missing — only unread, and every
    /// medigun on every other player went undrawn for it.
    ///
    /// **Carried rather than resolved here**, because `items_game.txt` belongs to the content layer
    /// and Core must not read it. This is the number; `WeaponModels.For` turns it into a model, and
    /// already did so for the viewmodel and the followed player.
    /// </remarks>
    public int? ItemDefinitionIndex { get; internal set; }

    /// <summary>The entity's networked class name, for the stock-weapon fallback.</summary>
    /// <remarks>
    /// **The item is the answer and this is the backstop.** `WeaponModels.For` prefers the item
    /// because that is what the player actually equipped — preferring the class would draw a stock
    /// rocket launcher for every reskin in the game — and falls back to the class only when the
    /// item names no model. A decorated weapon whose definition inherits its model through a
    /// prefab is the case that needs it.
    ///
    /// **Safe to read without a tick, unlike its siblings (B548).** A track is one serial, and
    /// `EntityStateTable.Apply` keeps one `EntityState` — one class id — per serial: an enter with the same serial
    /// merges into the existing state whatever class it names. A class id's NAME is fixed by the class table at
    /// signon (`SetClassName`). So the only change a track's class can make is unnamed to named, which
    /// `state.ClassName ?? track.ClassName` makes once, early. Readers that hold no tick (`MovementWorld`,
    /// `EffectEntities`) rely on this.
    /// </remarks>
    public string ClassName { get; internal set; } = string.Empty;

    /// <summary>Whether this belongs to its owner's DISGUISE rather than to its owner.</summary>
    /// <remarks>
    /// `m_bDisguiseWearable` / `m_bDisguiseWeapon`. Kept current rather than set once: the server
    /// creates a disguise's gear when the disguise goes up and the flag arrives with it.
    /// </remarks>
    public bool OfDisguise { get; internal set; }

    /// <summary>Which team this entity belongs to, or null when it declares none.</summary>
    /// <remarks>
    /// **The entity's own team, not a relation to anybody.** Whether it is the RECORDER's team is a
    /// question about a moment — a player can switch sides mid-demo — so the comparison happens in
    /// <c>DemoTimeline.PropsAt</c> against the frame's recorder team rather than being baked in
    /// here.
    ///
    /// Read for the spawn walls, which the team that spawns behind them does not see
    /// (<c>C_FuncRespawnRoomVisualizer::DrawModel</c>, <c>c_func_respawnroom.cpp:47</c>).
    /// </remarks>
    public int? TeamNumber { get; internal set; }

    /// <summary>`IsNoInterpolationFrame()` as each data update left it, a pose recorded or not (B880 review 5).</summary>
    /// <remarks>
    /// **Not the keyframes**: `RecordProp` returns before recording a pose for an update with no origin and no parent, or
    /// no model and no item, and the engine's `PreDataUpdate` still ran for it (`c_baseentity.cpp:2198`), ending the
    /// previous update's flag. A flag read off the keyframe held a toggle past such an update.
    /// </remarks>
    private readonly HeldValues<bool> _noInterpolationFrames = new();

    /// <summary>The newest arrival any data update of this track was keyed at, pose or not (B880 review 6, B881).</summary>
    private int _updateArrival = int.MinValue;

    /// <summary>Whether any update ever toggled the parity: false lets <see cref="NoInterpolationFrameAt"/> skip its search.</summary>
    private bool _everNoInterpolationFrame;

    /// <summary>Records whether the data update received at a tick toggled the interpolation parity.</summary>
    /// <param name="tick">The tick it was stamped with.</param>
    /// <param name="noInterpolationFrame">The entity's `IsNoInterpolationFrame()` after it.</param>
    /// <remarks>
    /// **Keyed by ARRIVAL, the running maximum of this track's own update ticks, as `_updates` is** (B880 reviews 6 and 7,
    /// B878's rule): `PreDataUpdate` runs when the packet is read, and the player reads up to the running maximum of packet
    /// ticks. The update runs' maximum alone misses a pose-less update, which adds no run, so this maximum spans both and
    /// `Add` keys the runs by it too.
    /// </remarks>
    internal void NoInterpolationUpdate(int tick, bool noInterpolationFrame)
    {
        _updateArrival = ArrivalOf(tick);
        _everNoInterpolationFrame |= noInterpolationFrame;
        _noInterpolationFrames.Set(_updateArrival, noInterpolationFrame);
    }

    /// <summary>
    /// When an update stamped <paramref name="tick"/> arrives: the tick playback reads its packet at, the running
    /// maximum of every packet's tick (<see cref="LocalVisionHistory.NoteRead"/>, `DemoPlayer.FirstPacketPast`), never
    /// below this track's own newest arrival.
    /// </summary>
    /// <remarks>
    /// **The grid's tick, not only this track's maximum** (B891, the lead's review of round 25): where packet ticks
    /// regress, a track not updated in the higher packet held a lower maximum than the tick its next packet is read at,
    /// so its arrival and the grid's read disagreed and a parent's latch looked its children up in the wrong packet.
    /// Without a grid the track's own maximum is all there is.
    /// </remarks>
    private int ArrivalOf(int tick)
    {
        int read = Grid is { Reads: > 0 } grid ? (int)grid.TickOfRead(grid.Reads) : int.MinValue;

        return Math.Max(Math.Max(tick, _updateArrival), read);
    }

    /// <summary>How many flag changes the track holds — for the trim's test (B880 review 6).</summary>
    internal int NoInterpolationFlagsHeld => _noInterpolationFrames.Count;

    /// <summary>The flag the newest data update at or before a tick left; false before the first.</summary>
    private bool NoInterpolationFrameAt(int tick) =>
        _everNoInterpolationFrame && _noInterpolationFrames.TryAt(tick, out bool flagged) && flagged;

    private readonly HeldValues<SceneCollision> _collisions = new();

    /// <summary>Records the solidity the entity states at a tick; only a change is kept.</summary>
    /// <param name="tick">The tick it was received.</param>
    /// <param name="collision">Its solidity then.</param>
    internal void Collide(int tick, SceneCollision collision) => _collisions.Set(tick, collision);

    /// <summary>The solidity last stated at or before a tick, or null before the first.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The solidity.</returns>
    public SceneCollision? CollisionAt(int tick) =>
        _collisions.TryAt(tick, out SceneCollision collision) ? collision : null;

    /// <summary>The identity fields as each update left them (B548).</summary>
    /// <remarks>
    /// **The scalars below are the BUILDER's working state, and reading them at a tick answered with the
    /// demo's end.** Each is a plain networked member the engine assigns on receipt — `ValidateModelIndex`
    /// re-applies `m_nModelIndex` every `PostDataUpdate` (<c>c_baseentity.cpp:2531</c>), and
    /// `CEconEntity::OnDataChanged` hands every update to the attribute container
    /// (<c>econ_entity.cpp:1032</c>) — so the client holds the value as of the latest update, never a
    /// later one. <see cref="Stamp"/> snapshots them once per update; <see cref="FactsAt"/> reads them back.
    /// </remarks>
    private readonly HeldValues<ScenePropFacts> _facts = new();

    /// <summary>Records the identity fields as this update left them; only a change is kept.</summary>
    /// <param name="tick">The tick the update was received.</param>
    internal void Stamp(int tick)
    {
        // The cycle's membership, which the kept targets read, may change here (review 13).
        _frameTargets = null;
        _facts.Set(tick, Current());
    }

    /// <summary>
    /// The arrivals of the updates that changed `m_bClientSideAnimation`, ascending (B891 review 13): each re-adds the cycle's
    /// variable, armed (`AddVar`, <c>c_baseentity.cpp:6380-6404</c>, from `PostDataUpdate`'s list membership change,
    /// <c>c_baseanimating.cpp:4689-4697</c>, <c>:6326</c>, <c>:6362</c>). Filled in the build's `Add` where
    /// <see cref="ClientSideFlipReArms"/> answers true — the one owner of the rule, which skips an update while prediction
    /// holds the cycle out (B876 item 12) — at the update's arrival, which only rises.
    /// </summary>
    private readonly List<int> _clientSideFlips = [];

    /// <summary>
    /// The packets of the updates that took the entity out of the PVS, each as the grid's tick of its read and the read
    /// (round 16), ascending, or null while it never left (B891
    /// merge forward, round 10): each is a `SHOULDTRANSMIT_END`, whose `UnlinkFromHierarchy` unlinked every move child
    /// (<c>c_baseentity.cpp:2116-2122</c>, <c>:2460-2486</c>) until the child's own `PostDataUpdate` relinks it
    /// (<c>:2604</c>). Filled in the build's `Add`, once per leave, each with its packet's read (<see cref="Grid"/>'s
    /// <see cref="LocalVisionHistory.Reads"/>, 0 with no grid), since a tick can hold several packets (B891 round 12).
    /// </summary>
    private List<(int Tick, int Read)>? _leaves;

    /// <summary>
    /// The packets of the updates that brought the entity back into the PVS, as <see cref="_leaves"/> files them,
    /// ascending (B891 round 13).
    /// </summary>
    private List<(int Tick, int Read)>? _entries;

    /// <summary>Whether the newest update added left the entity out of the PVS.</summary>
    private bool _outOfPvs;

    /// <summary>
    /// The newest leave from the PVS before read <paramref name="read"/> of tick <paramref name="tick"/>, or null:
    /// <c>int.MaxValue</c> for every packet of the tick.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <param name="read">The read, exclusive.</param>
    /// <returns>Its packet's grid tick and read.</returns>
    internal (int Tick, int Read)? LastLeaveBefore(int tick, int read) =>
        LastBefore(_leaves, (tick, read), inclusive: false);

    /// <summary>The grid tick of the first leave from the PVS after a tick, or null.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>That tick.</returns>
    internal int? FirstLeaveAfter(int tick)
    {
        if (_leaves is null)
        {
            return null;
        }

        int found = _leaves.BinarySearch((tick, int.MaxValue));
        int after = found >= 0 ? found + 1 : ~found;
        return after < _leaves.Count ? _leaves[after].Tick : null;
    }

    /// <summary>
    /// Whether the entity was out of the PVS, so unlinked from its move parent, when another entity left in read
    /// <paramref name="read"/> of tick <paramref name="tick"/> (B891 round 13, Fable): `UnlinkFromHierarchy` recurses
    /// through linked move children only (<c>c_baseentity.cpp:2474-2486</c>), so a leave does not reach below an entity
    /// out of the PVS. `CL_ProcessPacketEntities` (engine.dll x64 <c>0x180089550</c>) runs every `PostDataUpdate` of a
    /// packet before any `SHOULDTRANSMIT_END` (round 14, Gemini), so a re-entry in that packet has relinked it
    /// (<c>:2604</c>), and a leave in that packet has not yet unlinked it.
    /// </summary>
    /// <param name="tick">The other leave's tick.</param>
    /// <param name="read">The other leave's read.</param>
    /// <returns>True when its newest leave before that packet has no re-entry after it up to that packet.</returns>
    internal bool OutOfPvsAtALeave(int tick, int read) =>
        LastBefore(_leaves, (tick, read), inclusive: false) is { } leave
        && (LastBefore(_entries, (tick, read), inclusive: true) is not { } entry || entry.CompareTo(leave) < 0);

    /// <summary>The newest of an ascending list's entries before <paramref name="key"/> (or at it), or null.</summary>
    private static (int Tick, int Read)? LastBefore(
        List<(int Tick, int Read)>? list, (int Tick, int Read) key, bool inclusive)
    {
        if (list is null)
        {
            return null;
        }

        // A hand-rolled bound rather than `BinarySearch`, which lands on any one of several equal entries (Gemini):
        // a gridless test files its reads as 0.
        int low = 0;

        for (int high = list.Count; low < high;)
        {
            int middle = (low + high) >>> 1;
            int order = list[middle].CompareTo(key);

            if (order < 0 || (inclusive && order == 0))
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low > 0 ? list[low - 1] : null;
    }

    /// <summary>The flips as recorded, for a test that a regressing arrival is clamped (B891 review 14).</summary>
    internal IReadOnlyList<int> ClientSideFlips => _clientSideFlips;

    /// <summary>The latest update at or before a frame that changed `m_bClientSideAnimation`, or null.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>Its arrival.</returns>
    private int? ClientSideFlipAtOrBefore(int frame)
    {
        int at = _clientSideFlips.BinarySearch(frame);
        int index = at >= 0 ? LastOf(_clientSideFlips, at) : ~at - 1;

        return index >= 0 ? _clientSideFlips[index] : null;

        static int LastOf(List<int> flips, int found)
        {
            while (found + 1 < flips.Count && flips[found + 1] == flips[found])
            {
                found++;
            }

            return found;
        }
    }

    /// <summary>
    /// The arrivals where a later update, not the first, made the tick's first cycle latch (B891 review 14): an unseen reset
    /// at such a tick ran before any latch of it (<see cref="HistoryAnchor.FirstLatched"/>). Rare, so a list scanned whole.
    /// </summary>
    private readonly List<int> _laterUpdateLatchedFirst = [];

    /// <summary>The arrival of the last update that latched the cycle, or <see cref="int.MinValue"/>.</summary>
    private int _lastLatchedAt = int.MinValue;


    /// <summary>How many stamps arrived with a tick before the last one (B548) — surfaced by <c>model-changes</c>.</summary>
    internal int FactsClamped => _facts.Clamped;

    /// <summary>The identity fields as they stand now.</summary>
    private ScenePropFacts Current() => new(
        ModelPath, ItemDefinitionIndex, ClassName, OfDisguise, TeamNumber,
        AttachedTo, BoneMerged, OwnedBy, AttachmentPoint, Econ, ClientSideAnimated, ItemTeam,
        WeaponAssociatedWith, RepurposedForTaunt, BoneMergeFastCull, Received, EffectsReceived, ExtraWearable, ExtraWearableViewModel,
        MoveType, Vision);

    /// <summary>What `ValidateModelIndex` chooses among at every draw, as this update left it (B873 review 6); null for none.</summary>
    public VisionModels? Vision { get; internal set; }

    /// <summary>An econ item's last update tick, which makes every update of one a stamp of its own (B69); null otherwise.</summary>
    /// <remarks>
    /// **Only an item's**: <see cref="_facts"/> keeps a change, and a tick that moves on every update would make one of every
    /// player's and projectile's updates, where only an item reads it.
    /// </remarks>
    public int? Received { get; internal set; }

    /// <summary>The last update that carried <c>m_fEffects</c>, or the entity's creation (B69 h).</summary>
    /// <remarks>
    /// <c>RecvPropInt( RECVINFO( m_fEffects ) )</c> writes the server's flags back whenever the property arrives, the server's
    /// own <c>Spawn</c> having set <c>EF_BONEMERGE_FASTCULL</c> too (<c>econ_wearable.cpp:115-116</c>,
    /// <c>basecombatweapon_shared.cpp:229</c>, both shared); so a client's <c>RemoveEffects( EF_BONEMERGE_FASTCULL )</c>
    /// (<c>econ_entity.cpp:1739</c>) lasts until the next such update. **A receive, not a change**: the same value sent
    /// again restores the bit as surely.
    /// </remarks>
    public int EffectsReceived { get; internal set; }

    /// <summary>The item view's `m_iTeamNumber` (econ_item_view.cpp:205), or null for an entity that sends none (B754).</summary>
    public int? ItemTeam { get; internal set; }

    /// <summary>`m_hWeaponAssociatedWith` as slot and serial, or null (B770).</summary>
    public (int Entity, int Serial)? WeaponAssociatedWith { get; internal set; }

    /// <summary>`m_bBeingRepurposedForTaunt` (B770).</summary>
    public bool RepurposedForTaunt { get; internal set; }

    /// <summary>A weapon's `m_hExtraWearable` as slot and serial, or null (B69).</summary>
    public (int Entity, int Serial)? ExtraWearable { get; internal set; }

    /// <summary>A weapon's `m_hExtraWearableViewModel` as slot and serial, or null (B69).</summary>
    public (int Entity, int Serial)? ExtraWearableViewModel { get; internal set; }

    /// <summary>The identity fields as the entity held them at a tick (B548).</summary>
    /// <param name="tick">The moment.</param>
    /// <returns>The latest stamp at or before it; the first before the first, and the current when never stamped.</returns>
    public ScenePropFacts FactsAt(double tick)
    {
        if (_facts.TryAt(tick, out ScenePropFacts facts))
        {
            return facts;
        }

        return _facts.Count > 0 ? _facts.Values[0] : Current();
    }

    /// <summary>Every identity this entity held, with the tick it took effect (B548).</summary>
    /// <remarks>A track never stamped answers its current fields once, at its first tick.</remarks>
    public IEnumerable<(int Tick, ScenePropFacts Facts)> FactsHistory
    {
        get
        {
            if (_facts.Count == 0)
            {
                yield return (FirstTick, Current());

                yield break;
            }

            for (int index = 0; index < _facts.Count; index++)
            {
                yield return (_facts.Ticks[index], _facts.Values[index]);
            }
        }
    }

    /// <summary>Every model this entity named in its life, for precaching (B548).</summary>
    public IEnumerable<string> ModelPaths =>
        FactsHistory.Select(entry => entry.Facts.ModelPath).Distinct(StringComparer.Ordinal);

    /// <summary>The parity counter last seen, so a change can be noticed.</summary>
    /// <remarks>
    /// Null until the entity states one. An entity that never sends the field keeps its clock from
    /// creation, which is what a prop that never restarts an animation should do.
    /// </remarks>
    internal int? LastSequenceParity { get; set; }

    /// <summary>The frame-reset toggle last seen, so a flip can be noticed.</summary>
    /// <remarks>
    /// **The restart signal for a CLIENT-side animated entity**, which is what an animated prop is:
    /// measured on `cp_fulgur`, the spawn cabinets send `m_bClientSideAnimation` 1 and no server
    /// cycle whatsoever. `C_BaseAnimating::OnDataChanged` reads this one only in that mode
    /// (`c_baseanimating.cpp:5021`) and `m_nNewSequenceParity` in either.
    /// </remarks>
    internal int? LastFrameReset { get; set; }

    /// <summary>
    /// Every update that changed the frame-reset toggle or `m_bClientSideAnimation`, with the join in force: what a frame's
    /// `OnDataChanged` compares (B876 review 6, R10). The first is the entity's creation.
    /// </summary>
    private readonly List<(int Tick, int? Toggle, bool ClientSide, int Join)> _toggles = [];

    /// <summary>Records the toggle and the animation mode an update left, where either changed.</summary>
    /// <param name="tick">The update's tick.</param>
    internal void NoteToggle(int tick)
    {
        if (_toggles.Count > 0 && _toggles[^1].Toggle == LastFrameReset && _toggles[^1].ClientSide == ClientSideAnimated)
        {
            return;
        }

        _toggles.Add((tick, LastFrameReset, ClientSideAnimated, AnimationJoinTick));
        Volatile.Write(ref _clockResets, null);
    }

    /// <summary>A frame reset: the played frame's tick and the join it stamps from.</summary>
    private readonly record struct ClockReset(int At, int Join);

    /// <summary>The resets, published whole with the toggle count they cover (two samplers may ask at once).</summary>
    private StrongBox<(int Toggles, List<ClockReset> Resets)>? _clockResets;

    /// <summary>
    /// The frame resets playback runs (B876 review 6, R10): `OnPreDataChanged` saves the toggle at a frame's first update
    /// (<c>c_baseentity.cpp:2153-2157</c>, <c>c_baseanimating.cpp:4760</c>) and the deferred `OnDataChanged`
    /// (`ProcessOnDataChangedEvents`, <c>cdll_client_int.cpp:2052-2067</c>) resets when the frame's last value differs
    /// under the frame-end `m_bClientSideAnimation` (<c>c_baseanimating.cpp:5022-5028</c>). A frame is a played tick, every
    /// packet of the tick read in it — on every path, since a seek draws the playthrough (D270). A first sighting is no reset.
    /// </summary>
    private List<ClockReset> ResetsOnClock()
    {
        if (Volatile.Read(ref _clockResets) is { } kept && kept.Value.Toggles == _toggles.Count)
        {
            return kept.Value.Resets;
        }

        List<ClockReset> resets = [];

        for (int index = 0; index < _toggles.Count;)
        {
            int at = _toggles[index].Tick;
            int last = index;

            while (last + 1 < _toggles.Count && _toggles[last + 1].Tick <= at)
            {
                last++;
            }

            // The toggle before the frame is the last change before its first; the frame's end, its last change.
            if (index > 0 && _toggles[index - 1].Toggle is { } before && _toggles[last].Toggle != before && _toggles[last].ClientSide)
            {
                resets.Add(new ClockReset(at, _toggles[last].Join));
            }

            index = last + 1;
        }

        Volatile.Write(ref _clockResets, new StrongBox<(int, List<ClockReset>)>((_toggles.Count, resets)));
        return resets;
    }

    /// <summary>The latest frame reset the frame's clock ran by tick <paramref name="now"/>, or null.</summary>
    private ClockReset? ResetBy(int now)
    {
        List<ClockReset> resets = ResetsOnClock();

        for (int index = resets.Count - 1; index >= 0; index--)
        {
            if (resets[index].At <= now)
            {
                return resets[index];
            }
        }

        return null;
    }

    /// <summary>
    /// The reset that owns <paramref name="pose"/>'s clock start by <paramref name="now"/> on the frame's clock: the latest
    /// at or after the start the pose was built with (a join or a server-side restart); null for none.
    /// </summary>
    private ClockReset? StartResetAt(in ScenePose pose, int now) =>
        ResetBy(now) is { } reset && reset.At >= (pose.AnimationStartStamp?.At ?? pose.AnimationJoinTick) ? reset : null;

    /// <summary>A reset's `m_flAnimTime` stamp: its frame's curtime, the highest since the join.</summary>
    private double ResetSeconds(ClockReset reset, double interval) => Clock.HighestCurTickBetween(reset.Join, reset.At) * interval;

    /// <summary>Whether an update has written an animation field into this entity while it animated client-side.</summary>
    private bool _clientSideWritten;

    /// <summary>Whether the CLIENT advances this entity's cycle — <c>m_bClientSideAnimation</c>.</summary>
    /// <remarks>
    /// **Membership in the engine's client-side animation list, which is what it decides** (B259).
    /// `C_BaseAnimating::PostDataUpdate` (`c_baseanimating.cpp:4689`) is the whole rule:
    ///
    /// <code>
    /// if ( m_bClientSideAnimation )
    /// {
    ///     SetCycle( m_flOldCycle );
    ///     AddToClientSideAnimationList();
    /// }
    /// else
    /// {
    ///     RemoveFromClientSideAnimationList();
    /// }
    /// </code>
    ///
    /// and `UpdateClientSideAnimations` then walks that list rather than the entity array. So an
    /// entity that did not ask for it takes its cycle off the wire as an ordinary interpolated
    /// value, and the client advances nothing for it at all.
    ///
    /// **It is networked**, `RecvPropInt( RECVINFO( m_bClientSideAnimation ) )` at
    /// `c_baseanimating.cpp:190`, and a real demo is full of it: 3,319 occurrences in one SourceTV
    /// recording. Kept on the track because it is a fact about the entity rather than about a
    /// moment, and read once per rebuild instead of per prop.
    /// </remarks>
    public bool ClientSideAnimated { get; internal set; }

    /// <summary>Whether the client gives this entity's class no IK — a NextBot's `ENTCLIENTFLAG_DONTUSEIK` (B739).</summary>
    public bool NoIk { get; internal set; }

    /// <summary>Whether its class is a `CTFWearable`, which draws its networked model (`tf_item_wearable.cpp:453-509`).</summary>
    public bool TfWearable { get; internal set; }

    /// <summary>When the animation now playing was stamped as having begun, in seconds.</summary>
    /// <remarks>
    /// **`C_BaseAnimating` measures its interval from a stamp, never from the start of time** —
    /// <c>flInterval = ( curtime - m_flAnimTime )</c>, <c>c_baseanimating.cpp:5480</c> (the read), re-stamped
    /// <c>m_flAnimTime = curtime</c> on every advance at <c>:5525</c> (the stamp). This project left the equivalent at zero for every prop, so `elapsed` was
    /// the whole recording: a one-shot animation was finished before its first frame drew, and a
    /// looping one had wrapped an arbitrary number of times.
    ///
    /// Measured on `cp_fulgur`: the spawn cabinets are told <c>seq0</c> idle → <c>seq1</c> open →
    /// <c>seq2</c> close, every keyframe carrying cycle <c>0.00</c>. The owner saw them loop for
    /// ever, and after the cycle clamp was corrected, hold open for ever. One cause, two symptoms.
    /// </remarks>
    internal double AnimationStartSeconds { get; set; }

    /// <summary>What <see cref="AnimationStartSeconds"/> was stamped from (<see cref="ScenePose.AnimationStartStamp"/>).</summary>
    internal (int From, int At)? AnimationStartStamp { get; set; }

    /// <summary>
    /// The pose's clock start: the latest frame reset run by <paramref name="now"/> where it is at or after the start the
    /// pose was built with (<see cref="StartResetAt"/>, R10), else that start.
    /// </summary>
    private ScenePose StartOnClock(in ScenePose pose, int now) =>
        StartResetAt(pose, now) is { } reset
            ? pose with { AnimationStartSeconds = ResetSeconds(reset, Interpolation.IntervalPerTick), AnimationStartStamp = (reset.Join, reset.At) }
            : pose;

    /// <summary>
    /// Each update whose playback rate or sequence differed from the one before: its tick, the stamp of the frame from
    /// which `FrameAdvance` applies it, the rate, the integral of the rate from 0 to that frame, and the sequence with the
    /// pose parameters its cycle rate is read at.
    /// </summary>
    private readonly List<(int Tick, double Seconds, float Rate, double Played, int Sequence, IReadOnlyList<float> Pose)> _rates = [];

    /// <summary>The change at <paramref name="index"/>: its seconds and the integral of the rate to them.</summary>
    private (double Seconds, double Played) RateOnClock(int index) => (_rates[index].Seconds, _rates[index].Played);

    /// <summary>
    /// The recording's read grid (B873's, <see cref="LocalVisionHistory"/>): which packet of a several-packet tick each update
    /// came in (R9). Null, or empty, for a track built without a recording's commands.
    /// </summary>
    internal LocalVisionHistory? Grid { get; set; }

    /// <summary>Each update that flipped the entity to client-side animation without restarting it, and its seed once read.</summary>
    private readonly List<ClientSideFlip> _flips = [];

    /// <summary>A flip to client-side animation (B876 review 3, item 8(a)).</summary>
    /// <param name="Tick">The update that carried it.</param>
    /// <param name="ClockFrom">`m_flAnimTime` as the flip found it (B876 review 4, item 5(a)): the last time the server sent,
    /// or the flip's own time where none was ever sent.</param>
    /// <param name="Prior">The entity's update before the flip and the `m_flCycle` it left (<see cref="ScenePose.FlipPrior"/>).</param>
    /// <remarks>Its own time is <see cref="FlipSeconds"/>, evaluated on the frame's clock (R8); none is kept.</remarks>
    private sealed record ClientSideFlip(int Tick, double ClockFrom, (int Tick, float Cycle)? Prior)
    {
        /// <summary>The cycle drawn the frame before the flip, once sampled.</summary>
        /// <remarks>
        /// **Published through one reference, never a <c>float?</c> field** (B876 review 4, item 9): two readers on two
        /// threads may sample it at once, and an eight-byte nullable can be read torn. A boxed value is written whole by
        /// <see cref="Volatile.Write{T}(ref T, T)"/>; two racing samplers compute the same value, so either write stands.
        /// </remarks>
        private StrongBox<float>? _seed;

        /// <summary>The seed once sampled, or null.</summary>
        public float? Seed => Volatile.Read(ref _seed)?.Value;

        /// <summary>Publishes a sampled seed.</summary>
        public void Publish(float seed) => Volatile.Write(ref _seed, new StrongBox<float>(seed));

        /// <summary>The seed a trim read from the untrimmed track because the frame it samples is gone (A3).</summary>
        public float? Primed { get; set; }

        /// <summary>The join its stamp counts from: <see cref="FlipSeconds"/>'s input (C1).</summary>
        public int Join { get; init; }

        /// <summary><see cref="ClockFrom"/>'s inputs when it is the client's own stamp (<see cref="AnimationStartStamp"/>); null if networked.</summary>
        public (int From, int At)? StartStamp { get; init; }

        /// <summary>Whether the flip's own update carried `m_flAnimTime`, so <see cref="ClockFrom"/> is the flip's own stamp.</summary>
        public bool CarriedItsOwn { get; init; }
    }

    /// <summary>Records the playback rate an update left in force (B876 review 3, item 8(b)).</summary>
    /// <param name="tick">The update's tick.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <param name="rate">The entity's <c>m_flPlaybackRate</c> after it.</param>
    /// <param name="sequence">The sequence it holds after it, whose cycle rate `FrameAdvance` reads (item 5(d)).</param>
    /// <param name="pose">Its pose parameters after it, which that cycle rate blends by.</param>
    /// <remarks>
    /// `m_flPlaybackRate` is not an interpolated variable, so the rate a frame's `FrameAdvance` multiplies by is the last
    /// received (<c>c_baseanimating.cpp:5493</c>); kept only where it or the sequence changes, piecewise constant between.
    /// The played frame that reads the change counts it from its own tick (D270: every path is the playthrough's frames).
    /// **On curtime** (item 5(e)): that frame's `m_flAnimTime` stamp (<see cref="StampAt"/>), as every clock stamp is.
    /// </remarks>
    internal void NoteRate(int tick, double interval, float rate, int sequence = 0, IReadOnlyList<float>? pose = null)
    {
        // **In double** (B876 review 4, item 6): a float `tick * interval` rounds either side of the clock's double reads.
        double seconds = StampAt(tick, AnimationJoinTick, interval);

        if (_rates.Count == 0)
        {
            _rates.Add((tick, seconds, rate, 0d, sequence, pose ?? []));
            return;
        }

        (_, double lastSeconds, float lastRate, double lastPlayed, int lastSequence, _) = _rates[^1];

        // Never below the change before: a rejoin restarts the stamp's peak, which must not reorder the list.
        seconds = Math.Max(seconds, lastSeconds);

        if (BitConverter.SingleToInt32Bits(lastRate) != BitConverter.SingleToInt32Bits(rate) || lastSequence != sequence)
        {
            _rates.Add((tick, seconds, rate, lastPlayed + (lastRate * (seconds - lastSeconds)), sequence, pose ?? []));
        }
    }

    /// <summary>
    /// The `m_flAnimTime` a `FrameAdvance` at frame <paramref name="frame"/> stamps, in seconds: the highest curtime drawn
    /// since the entity joined the client-side list (<see cref="ClientClock.HighestCurTickBetween"/>, B880 review 15 item 4),
    /// the axis every stamp of the client's clock is on (item 5(e)).
    /// </summary>
    internal double StampAt(double frame, int joined, double interval) => Clock.HighestCurTickBetween(joined, frame) * interval;

    /// <summary>The integral of the received playback rate from 0 to <paramref name="seconds"/>, from the changes read by <paramref name="now"/>.</summary>
    private double PlayedTo(double seconds, int now)
    {
        if (_rates.Count == 0)
        {
            return seconds;
        }

        int index = RateIndexAt(seconds, now);
        (double at, double played) = RateOnClock(index);
        return played + (_rates[index].Rate * (seconds - at));
    }

    /// <summary>
    /// The last change at or before <paramref name="seconds"/> among those read by <paramref name="now"/>; before the first,
    /// the first, which extends backwards. **Read by `now` first**: on the grid a later update's change can be placed at or
    /// before a moment an earlier frame draws, and that frame has not read it.
    /// </summary>
    private int RateIndexAt(double seconds, int now)
    {
        int low = 0;
        int high = _rates.Count - 1;

        while (low < high)
        {
            int middle = (low + high + 1) / 2;

            if (RateOnClock(middle).Seconds <= seconds && _rates[middle].Tick <= now)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    /// <summary>
    /// The client's own cycle for a client-side-animated pose whose state is <paramref name="stated"/>, as the update at
    /// <paramref name="now"/> left it: the seed, and the rate-weighted clock measured to a moment fixed until the next update.
    /// </summary>
    /// <param name="stated">The pose the latest update at or before <paramref name="now"/> stated.</param>
    /// <param name="now">The whole tick whose updates have been read.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <param name="setup">The view's bone setups, which a flip's seed is drawn under (B878; null for none).</param>
    /// <remarks>
    /// **One rule for every sampler** (B876 review 4, item 1): `At`, its first-pose answer and `Held` all hand this, so a
    /// pose served from a wake, a cold seek and a paused frame carry the same clock, and the scene extends it to the frame
    /// drawn. `PreDataUpdate` saves the client's cycle (`c_baseanimating.cpp:4648`) and `PostDataUpdate` puts it back
    /// (`:4689-4692`), from 0 at construction (`:746-747`); a flip seeds what was drawn before it and runs from the flip
    /// (review 3, item 8(a)); a restart stamped since owns the clock.
    /// </remarks>
    private ScenePose WithClientClock(ScenePose stated, int now, double interval, BoneSetup? setup = null)
    {
        (int Tick, float Cycle)? prior = null;
        float cycle = 0f;
        // Every stamp on the frame's own clock (B876 review 5, C1): the creation test below compares two of them. A frame
        // reset is the clock's own (R10): the frames that ran it are that clock's.
        ClockReset? reset = StartResetAt(stated, now);
        stated = StartOnClock(stated, now);
        double clock = stated.AnimationStartSeconds;
        double lead = 0d;
        double flipFrom = 0d;

        // The timeline stamps the start at the creating update (the track's first: its join, curtime there); a frame reset
        // on this clock stamps its frame (session 5e).
        ClientClockStart start = reset is null && _keyframes.Count > 0 &&
            BitConverter.DoubleToInt64Bits(clock) == BitConverter.DoubleToInt64Bits(Clock.CurTickAt(_keyframes.FirstTick) * interval)
            ? ClientClockStart.Creation
            : ClientClockStart.FrameReset;

        // **`m_flAnimTime` as the clock's first `FrameAdvance` finds it** (session 5d, item (2)): a creation is never sent one
        // (`baseentity.cpp:148-157`), so the played frame that creates it advances nothing and stamps
        // (`c_baseanimating.cpp:5487-5490`); a frame reset is `SetCycle( 0 )` alone (`c_baseanimating.h:348`). Both are the
        // update's own played frame (D270: every path is the playthrough's frames). Each frame's stamp is its curtime
        // (item 5(e), `StampAt`).
        double from = start switch
        {
            ClientClockStart.Creation => StampAt(_keyframes.FirstTick, stated.AnimationJoinTick, interval),
            _ when _keyframes.Count > 0 => Math.Max(
                reset is { } own ? ResetFrom(own, interval) : clock,
                StampAt(_keyframes.FirstTick, stated.AnimationJoinTick, interval)),
            _ => clock,
        };

        // **The newer of the flip and the start owns the clock, by the update that made it** (C1): a networked `m_flAnimTime`
        // may stand ahead of the flip frame's curtime on a lagging clock, and the flip still seeds (`c_baseanimating.cpp:
        // 4689-4692`); its first `FrameAdvance` then waits for curtime to pass it (`:5480-5485`), which the negative lead
        // below is. **A frame reset in the flip's own frame owns it** (R10): `OnDataChanged` runs after every
        // `PostDataUpdate` of the frame, so `ResetClientsideFrame` zeroes the cycle the flip put back.
        if (FlipAtOrBefore(now) is { } flip && FlipOwns(flip, reset, stated)
            && FlipSeconds(flip, interval) is double flipSeconds)
        {
            cycle = FlipSeed(flip, setup);
            prior = flip.Prior;
            clock = flipSeconds;
            start = ClientClockStart.Flip;
            flipFrom = FlipClockFrom(flip, interval);

            // The flip frame's one advance spans back to `m_flAnimTime` at the rate then in force (item 5(a), `:5492-5493`).
            // **A networked `m_flAnimTime` ahead of the flip frame holds the seed** (B876 review 6, R2): `FrameAdvance`
            // returns without advancing or restamping while `curtime − m_flAnimTime <= 0.001` (`:5480-5485`), so the clock
            // runs from that time, at whatever rate the first frame past it reads — never a negative lead.
            from = Math.Max(clock, flipFrom);
            lead = Math.Max(0d, flipSeconds - flipFrom) * RateAt(flipSeconds, now);
        }

        // The rate the update left in force runs from the frame that read it, or from the clock where that is later (item 8(b)).
        double since = from;

        if (_rates.Count > 0 && RateIndexAt(double.PositiveInfinity, now) is int changed && _rates[changed].Tick <= now)
        {
            since = Math.Max(from, RateOnClock(changed).Seconds);
        }

        double played = lead + PlayedTo(since, now) - PlayedTo(from, now);

        // **An interval played on another sequence is that sequence's cycles** (item 5(d)): `FrameAdvance` multiplies each
        // frame's interval by `GetSequenceCycleRate( GetSequence() )` as that frame reads it (`:5492-5493`). The scene
        // multiplies the clock by the current sequence's rate, so what ran on another leaves the clock for the seed, at
        // `ModelFacts`' rate with the pose parameters then stated.
        // **In order, each run clamped or wrapped by its sequence** (`:5533-5544`): every frame ends with `FrameAdvance`'s loop
        // or clamp for the sequence it played, so a non-looping one stops at 1 before the next adds. Everything before the
        // trailing run of the current sequence goes to the seed in order, a flip's first advance with the run it fell in;
        // with the model's looping unknown nothing is clamped, as before.
        // **Each stretch at the model it played under** (D294 reviews 1-2): a frame's `FrameAdvance` reads its own model's rate
        // and looping, so a run is split where the build set another model inside it, each piece read at the model from its
        // own start, a change counted from its tick as a rate change is (`NoteRate`). The trailing run is the clock's only
        // from the last model change on (review 3): the scene multiplies the clock by the model it has now, so what the
        // trailing sequence played under an earlier model goes to the seed too. A piece whose model has no facts stays on
        // the clock.
        if (_rates.Count > 0)
        {
            int first = RateIndexAt(from, now);
            int last = RateIndexAt(since, now);
            int trailing = last + 1;

            while (trailing > first && _rates[trailing - 1].Sequence == stated.Sequence)
            {
                trailing--;
            }

            double current = double.NegativeInfinity;

            for (int change = _described.Count - 1; change > 0; change--)
            {
                if (_described[change].At <= now)
                {
                    current = StampAt(_described[change].At, stated.AnimationJoinTick, interval);
                    break;
                }
            }

            for (int index = first; index <= last; index++)
            {
                (int modelAt, _, float rate, _, int sequence, IReadOnlyList<float> pose) = _rates[index];
                double begin = Math.Max(RateOnClock(index).Seconds, from);
                double end = index < last ? RateOnClock(index + 1).Seconds : since;
                double carried = index == first ? lead : 0d;

                // A trailing run seeds up to the last model change: the last run's own reach, since onwards, is the clock's.
                if (index >= trailing)
                {
                    if (current <= begin)
                    {
                        break;
                    }

                    end = index < last ? Math.Min(end, current) : current;
                }

                // An index walk: the build appends while no reader reads, and a `foreach` would throw were that broken.
                for (int change = 0; change < _described.Count; change++)
                {
                    int modelChange = _described[change].At;

                    if (modelChange <= modelAt)
                    {
                        continue;
                    }

                    double at = StampAt(modelChange, stated.AnimationJoinTick, interval);

                    if (at >= end || modelChange > now)
                    {
                        break;
                    }

                    if (at > begin)
                    {
                        cycle = Seed(cycle, (rate * (at - begin)) + carried, modelAt, sequence, pose, ref played);
                        carried = 0d;
                        begin = at;
                    }

                    modelAt = modelChange;
                }

                cycle = Seed(cycle, (end > begin ? rate * (end - begin) : 0d) + carried, modelAt, sequence, pose, ref played);
            }
        }

        // One stretch's `FrameAdvance`s at the model built at `modelAt`: its rate turns the played seconds into cycles, its
        // looping wraps or clamps them; with no facts the seconds stay on the clock.
        float Seed(float seeded, double span, int modelAt, int sequence, IReadOnlyList<float> pose, ref double clockPlayed)
        {
            ModelDescription model = BuiltAt(modelAt);

            if (model.CycleRate is not { } cycleRate)
            {
                return seeded;
            }

            clockPlayed -= span;
            seeded += (float)(span * cycleRate(sequence, pose));
            return model.SequenceLooping is { } looping ? FrameAdvanceCycle(seeded, looping(sequence)) : seeded;
        }

        return stated with
        {
            Cycle = cycle,
            PlayedSeconds = played,
            PlayedAtSeconds = since,
            ClockStart = start,
            ClockStartSeconds = clock,
            FlipPrior = prior,
            FlipAnimTimeSeconds = flipFrom,
        };
    }

    /// <summary>
    /// `FrameAdvance`'s end (`c_baseanimating.cpp:5533-5544`): out of [0, 1) a looping cycle loses its whole part, any other
    /// clamps to 0 or 1 (B726). The one implementation (review 5, Fable). A finished one-shot ends at ONE and a loop played
    /// backwards stays NEGATIVE — truncation toward zero with no `+1`, not `StudioSequences.ClampCycle`; the bones bring it
    /// into range themselves (`StudioSequences.FrameAt`).
    /// </summary>
    /// <param name="cycle">The advanced cycle.</param>
    /// <param name="loops">Whether the sequence loops.</param>
    /// <returns>The cycle `SetCycle` stores.</returns>
    public static float FrameAdvanceCycle(float cycle, bool loops)
    {
        if (cycle is >= 0f and < 1f)
        {
            return cycle;
        }

        if (loops)
        {
            return cycle - (int)cycle;
        }

        return cycle < 0f ? 0f : 1f;
    }

    /// <summary>The received playback rate in force at <paramref name="seconds"/>, among the changes read by <paramref name="now"/>; 1 before any.</summary>
    private float RateAt(double seconds, int now) => _rates.Count == 0 ? 1f : _rates[RateIndexAt(seconds, now)].Rate;

    /// <summary>
    /// The `m_flAnimTime` a frame reset's frame integrates from: `SetCycle( 0 )` alone (`c_baseanimating.h:348`), so the
    /// played frame reading it stamps its own tick, not before the join.
    /// </summary>
    private double ResetFrom(ClockReset reset, double interval) =>
        StampAt(Math.Max(reset.Join, reset.At), reset.Join, interval);

    /// <summary>
    /// Whether <paramref name="flip"/> owns the clock over the start: by the update that made each (C1); a frame reset owns
    /// a flip its frame read (`OnDataChanged` after every `PostDataUpdate`, R10).
    /// </summary>
    private static bool FlipOwns(ClientSideFlip flip, ClockReset? reset, in ScenePose stated) => reset switch
    {
        { } own => flip.Tick > own.At,
        _ => flip.Tick >= (stated.AnimationStartStamp?.At ?? stated.AnimationJoinTick),
    };

    /// <summary>Records an update that flipped the entity to client-side animation without restarting its cycle.</summary>
    /// <param name="tick">The update.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <remarks>
    /// **The first `FrameAdvance` after a flip measures from `m_flAnimTime` as the server last sent it** (B876 review 4,
    /// item 5(a)): `flInterval = curtime - m_flAnimTime` (<c>c_baseanimating.cpp:5480-5481</c>), and nothing on the client
    /// stamps `m_flAnimTime` while the entity is server-animated — `FrameAdvance` runs only for the client-side animation
    /// list (<c>:5134-5146</c>, <c>:6368-6380</c>), and the flip's own update carries no time
    /// (`SendProxy_ClientSideAnimation` sends none for a client-side-animated entity, <c>baseentity.cpp:148-157</c>). With
    /// no time ever sent `m_flAnimTime` is 0 and that advance is 0 (<c>:5487-5490</c>), so the clock starts at the flip.
    /// **On curtime** (item 5(e)): the flip's frame stamps the highest curtime since the join (<see cref="StampAt"/>), and
    /// `m_flAnimTime` before it is the join's stamp, <see cref="AnimationStartSeconds"/> — the last networked time, or the
    /// flip's own curtime where none was sent (B880 review 16, item 7). Called after the timeline's join.
    /// </remarks>
    internal void NoteFlip(int tick, double interval) =>
        _flips.Add(new ClientSideFlip(
            tick,
            AnimationStartSeconds,
            _lastCycleUpdate)
        {
            Join = AnimationJoinTick,
            StartStamp = AnimationStartStamp,
        });

    /// <summary>
    /// A flip's stamp (C1), its inputs evaluated with every command at its tick read (B876 review 6, R8): noted mid-tick, a
    /// build-time stamp saw only the reads so far. A frame draws a tick once all its commands are read.
    /// </summary>
    private double FlipSeconds(ClientSideFlip flip, double interval) => StampAt(flip.Tick, flip.Join, interval);

    /// <summary>`m_flAnimTime` as a flip found it (C1): its own stamp where its update carried a time.</summary>
    /// <remarks>A frame reset since the client's own stamp stamped it last (R10).</remarks>
    private double FlipClockFrom(ClientSideFlip flip, double interval)
    {
        if (flip.CarriedItsOwn)
        {
            return FlipSeconds(flip, interval);
        }

        return flip.StartStamp is { } own && ResetBy(flip.Tick - 1) is { } reset && reset.At >= own.At
            ? ResetSeconds(reset, interval)
            : flip.ClockFrom;
    }

    /// <summary>The newest flip at or before <paramref name="now"/>, or null.</summary>
    private ClientSideFlip? FlipAtOrBefore(int now)
    {
        for (int index = _flips.Count - 1; index >= 0; index--)
        {
            if (_flips[index].Tick <= now)
            {
                return _flips[index];
            }
        }

        return null;
    }

    /// <summary>
    /// `m_flOldCycle` at a flip, as the played frame reading it finds `m_flCycle` (<c>c_baseanimating.cpp:4648</c>,
    /// <c>:4689-4692</c>; B876 session 5m, open part (a)): the cycle drawn the moment before the flip's tick.
    /// </summary>
    /// <param name="flip">The flip.</param>
    /// <param name="setup">The view's bone setups, null for none (B878).</param>
    /// <remarks>
    /// **The drawn cycle is the view's** (item 8): a B878 reset the view's setups had not seen holds the reset's value at that
    /// frame, so a view with one samples under its setup, uncached; every other answer is kept, and a trim reads it first.
    /// *Ceiling*: a view's sample after a trim dropped the frame before reads what the trim kept.
    /// </remarks>
    private float FlipSeed(ClientSideFlip flip, BoneSetup? setup = null)
    {
        double before = FlipSampleAt(flip);

        // **A packet of the flip's own tick, read before it, leaves the seed** (B876 review 5, A6): between two packets of one
        // frame only the entity's updates write `m_flCycle` — each restores the last networked value and unpacks what it
        // carried (<c>c_baseentity.cpp:2164-2167</c>) — and `InterpolateServerEntities` runs after the frame's packets.
        if (flip.Prior is { } prior && prior.Tick > before)
        {
            return prior.Cycle;
        }

        if (setup is { } seen && UnseenResetAt((int)Math.Floor(before), seen) is not null)
        {
            return CycleDrawnAt(before, setup);
        }

        if ((flip.Seed ?? flip.Primed) is { } seed)
        {
            return seed;
        }

        float sampled = CycleDrawnAt(before, null);
        flip.Publish(sampled);
        return sampled;
    }

    /// <summary>The moment a flip seeds from: the moment before its tick, the frame played before it.</summary>
    private static double FlipSampleAt(ClientSideFlip flip) => Math.BitDecrement((double)flip.Tick);

    /// <summary>The cycle drawn at a moment, under the schedule a frame there ran (null when nothing is drawn: 0).</summary>
    private float CycleDrawnAt(double moment, BoneSetup? setup) =>
        At(moment, Interpolation.AsOf(UnannouncedRead(moment)), setup)?.Cycle ?? 0f;

    /// <summary>Whether a trim at <paramref name="cut"/> drops history a sample at <paramref name="frame"/> reads: its target is behind the cut.</summary>
    private bool SampleReachedBy(double frame, int cut) => frame - Interpolation.TicksAt(frame) < cut;

    /// <summary>The demo tick the entity joined the client-side animation list (<see cref="ScenePose.AnimationJoinTick"/>).</summary>
    internal int AnimationJoinTick { get; set; } = int.MinValue;

    /// <summary>
    /// The last `m_flAnimTime` the server networked while it animated the entity, on the stamp axis, in ticks; null for none
    /// (B880 review 16, item 7): kept when the client takes the animation over, as nothing then sends another.
    /// </summary>
    internal int? NetworkedAnimationStamp { get; set; }

    /// <summary>The chamber's goal tube last seen, so a NEW rotation can be told from a continuing one.</summary>
    /// <remarks>
    /// **`OnDataChanged` stamps the time only on the frame the two first differ**
    /// (<c>tf_weapon_grenadelauncher.cpp:626</c>): `if ( m_bCurrentAndGoalTubeEqual &amp;&amp;
    /// m_iCurrentTube != m_iGoalTube ) m_flBarrelRotateBeginTime = gpGlobals->curtime;`. Restamping
    /// on every update while they still differ would restart the animation each packet and freeze
    /// the chamber near its first frame.
    /// </remarks>
    internal bool ChamberWasSettled { get; set; } = true;

    /// <summary>When the chamber's current rotation began.</summary>
    internal double ChamberStartedSeconds { get; set; }

    /// <summary>A sprite's scale ramp as the client keeps it, null until the entity sent a scale (<see cref="SpriteRamp"/>).</summary>
    internal SpriteRamp? SpriteScaleRamp { get; set; }

    /// <summary>A sprite's brightness ramp as the client keeps it, null until the entity sent a brightness.</summary>
    internal SpriteRamp? SpriteBrightnessRamp { get; set; }

    /// <summary>
    /// A sprite's scale and brightness ramps after an update, as the client's <c>C_Sprite</c> keeps them
    /// (`Sprite.cpp:710-743`): created at the first value, then each change starts a ramp from the old destination.
    /// </summary>
    /// <param name="state">The entity after the update.</param>
    /// <param name="seconds">The update's time.</param>
    /// <remarks>
    /// **Created at the first value the entity holds**, which is its creation: a creating update is a delta against the
    /// class's instance baseline, which carries every <c>DT_Sprite</c> property, so the first update already holds both.
    /// *Interpolated:* the client stamps <c>gpGlobals-&gt;curtime</c> in the frame's <c>ClientThink</c>, once a FRAME; the
    /// packet's time is taken for it, once a packet. Two changes inside one drawn frame (fast playback, or a frame rate below
    /// the update rate) would ramp from the middle value here and from the older one in the engine.
    /// </remarks>
    internal void ThinkSprite(EntityState state, double seconds)
    {
        if (state.SpriteScale() is { } scale)
        {
            SpriteScaleRamp = SpriteScaleRamp is { } ramp ? ramp.Think(scale, seconds) : SpriteRamp.Created(scale);
        }

        if (state.SpriteBrightness() is { } brightness)
        {
            SpriteBrightnessRamp = SpriteBrightnessRamp is { } ramp
                ? ramp.Think(brightness, seconds)
                : SpriteRamp.Created(brightness);
        }
    }

    /// <summary>The engine's serial for this occupant of the slot.</summary>
    /// <remarks>
    /// **An entity is its index AND its serial.** The index is a slot the engine reissues; the
    /// serial is what distinguishes one occupant from the next.
    /// </remarks>
    public int SerialNumber { get; }

    /// <summary>Whether an update in this slot continues this track or starts a new object.</summary>
    /// <param name="serialNumber">The serial of the entity now occupying the slot.</param>
    /// <returns><c>true</c> to keep appending to this track.</returns>
    /// <remarks>
    /// **Identity is the serial number, which is the engine's own rule** — the same one
    /// <c>EntityStateTable</c> applies to entity state.
    ///
    /// **The model path used to decide this, and it was wrong in both directions.** It could not see
    /// two consecutive rockets in one slot, which share a model, so their positions merged into one
    /// track that drew as an object teleporting. And it reported changes that never happened: a
    /// capture point calls <c>SetModel</c> on every capture (<c>team_control_point.cpp:569</c>), so
    /// changing hands ended its track and split one object into several.
    ///
    /// **No fallback, because there is nothing to fall back from.** The serial reaching here comes
    /// from an <c>EntityState</c>, and the state table has already applied the engine's create rule
    /// — a serial is compared only on an enter, and a new occupant gets a new state — so by the time
    /// a track sees it, identity is settled and the value is authoritative. An earlier draft of this
    /// took a nullable serial and treated null as "continue"; that path could never execute, which
    /// makes it dead code wearing the costume of a safety net.
    /// </remarks>
    public bool Continues(int serialNumber) => SerialNumber == serialNumber;

    /// <summary>The entity whose skeleton carries this one, when it has no place of its own.</summary>
    /// <remarks>
    /// **A bone-merged entity has no transform, by design.** A hat, a badge and a carried weapon
    /// are attached with <c>FollowEntity</c>, which sets <c>EF_BONEMERGE</c> and then zeroes local
    /// origin and angles (<c>shared/baseentity_shared.cpp:2360</c>) — the client matches the child
    /// model's bones to the parent's **by name** and uses the parent's matrices outright, so a
    /// position would never be read and is not sent.
    ///
    /// Which is why this is a property of the track rather than of the pose: it does not change
    /// tick to tick, and there is no pose to put it in. A track with an owner keeps its keyframes
    /// for the sequence and skin it does carry, and its position stays at zero because zero is
    /// literally what the engine set.
    ///
    /// Settable rather than fixed at construction: the owner arrives on a later delta than the
    /// model on some entities, and refusing the track until both have landed would lose the
    /// cosmetic for however long that takes.
    /// </remarks>
    public int? AttachedTo { get; internal set; }

    /// <summary>Whether it rides its parent's SKELETON rather than its parent's transform.</summary>
    /// <remarks>
    /// **This is the branch <c>CalcAbsolutePosition</c> takes second, and it is the only thing that
    /// separates the two ways of hanging off something** (<c>c_baseentity.cpp:4387</c>):
    ///
    /// <code>
    ///   if (!m_pMoveParent)                 { abs = local;    return; }
    ///   if ( IsEffectActive(EF_BONEMERGE) ) { MoveToAimEnt(); return; }
    ///   // otherwise concatenate the parent's transform with this entity's local one
    /// </code>
    ///
    /// **This project had only the bone-merged branch and used it for everything with a parent**,
    /// which is right for a hat and wrong for anything hung off brushwork: a `prop_dynamic`
    /// parented to a `func_door` has no skeleton to ride, so it was given origin (0,0,0) and then
    /// dropped for want of one. Measured on `cp_fulgur`, where every gate is an invisible
    /// `func_door` plus a parented grate prop and all six grates sat at the world origin (B231).
    ///
    /// False is the safe default: an entity that never said `EF_BONEMERGE` is placed by the
    /// transform path, which is what the engine does for it.
    /// </remarks>
    public bool BoneMerged { get; internal set; }

    /// <summary>
    /// <c>EF_BONEMERGE_FASTCULL</c>: whether, when bone-merged, its origin is its parent's <c>WorldSpaceCenter</c> rather
    /// than the parent's origin (<c>C_BaseAnimating::GetAimEntOrigin</c>, <c>c_baseanimating.cpp:5986-5999</c>, B69).
    /// </summary>
    public bool BoneMergeFastCull { get; internal set; }

    /// <summary>
    /// <c>m_MoveType</c> as the client holds it: the wire's <c>movetype</c> (<c>RecvProxy_MoveType</c>,
    /// <c>c_baseentity.cpp:397-400</c>), else <c>Clear()</c>'s <c>MOVETYPE_NONE</c>, 0 (<c>:1023</c>) — which
    /// `IsFollowingEntity` reads (B876 review 3, item 5).
    /// </summary>
    public int MoveType { get; internal set; }

    /// <summary>Which entity owns this one, whatever it hangs from.</summary>
    /// <remarks>
    /// Kept apart from <see cref="AttachedTo"/> deliberately: that says where the prop is DRAWN and
    /// this says who it belongs to. The engine keys a carried weapon's visibility on the second.
    /// </remarks>
    public int? OwnedBy { get; internal set; }

    /// <summary>
    /// Whether its class predicts while its owner is the local player — <c>CTFWeaponBase::ShouldPredict</c>
    /// (<c>tf_weaponbase.cpp:3433-3441</c>), any class reaching <c>DT_TFWeaponBase</c> (B860).
    /// </summary>
    public bool PredictsForItsOwner { get; internal set; }

    /// <summary>The wire's attribute inputs, or null for an entity that carries none.</summary>
    /// <remarks>
    /// **A track scalar by the B244 test — can it change while the entity stays itself?** — and it
    /// passes where the weapon state failed: an item's applied attributes are fixed at creation.
    /// Recomputed anyway on any update that touches an element-scoped property, because a rule
    /// argued from "it never changes" is one stale delta away from being B244 again.
    /// </remarks>
    public EconAttributeWire? Econ { get; internal set; }

    // **The weapon's carry state used to be a track scalar here, and that was the defect** (B244).
    // It now lives on `ScenePose`, because it is the only one of these that CHANGES while an entity
    // lives: a player switches weapons, so the same entity is active and then merely carried. A
    // scalar is written as the demo is parsed and therefore answers with the recording's LAST tick,
    // so every medic whose medigun happened to be holstered at the end drew empty-handed at every
    // tick of the demo.
    //
    // The rest of the fields on this track are scalars legitimately: a weapon belongs to one
    // player, is one item, is one class, and hangs from one parent. The test for whether a new
    // field belongs here or in the pose is exactly that — can it change without the entity ceasing
    // to be itself?

    /// <summary>Which named point on its wearer this hangs from, one-based, or null.</summary>
    /// <remarks>
    /// `m_iParentAttachment`, which only a NON-merged child reads (<c>c_baseentity.cpp:4330-4342</c>, RISKS B69). Settable
    /// for the same reason as <see cref="AttachedTo"/>: it can arrive on a later delta than the model.
    /// </remarks>
    public int? AttachmentPoint { get; internal set; }

    /// <summary>Which of Valve's model types this reference names.</summary>
    /// <remarks>
    /// Decided by the reference itself, which is all the string table gives. A leading asterisk is
    /// an inline BSP submodel numbered within the map — <c>*3</c> is the map's fourth. Everything
    /// else is told apart by extension, the way the engine's own loader does.
    /// </remarks>
    /// <remarks>
    /// **An econ item is always a studio model, so a weapon awaiting its item lookup is not of
    /// UNKNOWN kind.** `CEconEntity::SetModel` resolves `model_player` from `items_game.txt`
    /// (`econ_entity.cpp:1167`) and every value it can return is a `.mdl` — so the kind is known
    /// even while the path is not.
    ///
    /// **In the engine this state does not exist at all**: the client has `items_game.txt` and
    /// resolves the model when the entity is created, so a weapon is never model-less. The gap is
    /// this project's layering — Core decodes and must not read game content — and answering
    /// `Unknown` here would export that layering as a fact about the entity. It is not one.
    /// </remarks>
    public SceneModelKind Kind => KindOf(ModelPath, ItemDefinitionIndex);

    /// <summary>The rule <see cref="Kind"/> states, for a path and item at any moment.</summary>
    internal static SceneModelKind KindOf(string modelPath, int? itemDefinitionIndex) =>
        modelPath.Length == 0 && itemDefinitionIndex is not null
            ? SceneModelKind.Studio
            : Classify(modelPath);

    /// <summary>How many moments the entity actually changed at, EVER — trimmed keyframes included.</summary>
    /// <remarks>
    /// **Not <c>Keyframes.Count</c> on a window** (D217 step 3): that is the keyframes still held, and this counts every
    /// one the track was given. On a whole build the two are equal. Its readers are whole-build counts (tests, corpus
    /// tallies) and the trim test that compares the two on purpose.
    /// </remarks>
    public int KeyframeCount => _keyframes.Count;

    /// <summary>How many keyframes this track still holds — fewer than <see cref="KeyframeCount"/> once trimmed (D217 step 3).</summary>
    internal int HeldKeyframeCount => _keyframes.Count - _keyframes.Dropped;

    /// <summary>Whether this track can ever answer a different pose — B259 fix 3, stage A.</summary>
    /// <remarks>
    /// **A track holds every keyframe the demo ever stated for it.** Nothing is added during
    /// playback: the whole recording is decoded before a frame is drawn, which is the design
    /// decision that lets this project seek where the engine cannot. So a track with a single
    /// keyframe answers that one pose at every tick between its first and its last, and both `At`
    /// and `Held` are a binary search returning a constant.
    ///
    /// **Measured on `tf2-2026-pub-pov-clean`: 677 of 1,165 tracks.** Fifty-eight per cent of the
    /// per-track work of every frame is re-deriving something that was decided when the demo was
    /// read — the map's crates, lights, doors and signs, which are most of what a level contains.
    ///
    /// **This is the engine's dirty flag with the polarity our architecture allows.**
    /// `CClientLeafSystem` is TOLD an entity changed, through `RenderableChanged`, because it
    /// streams and cannot know the future. We can ASK, because the future is already on disk.
    /// </remarks>
    public bool NeverChanges => _keyframes.Count <= 1;

    /// <summary>Whether a tick falls inside this track's life.</summary>
    /// <remarks>
    /// The two ends `IndexAt` already tests, exposed so a caller reusing a cached answer applies the
    /// same bounds rather than a second reading of them. Before the first keyframe an entity does
    /// not exist yet; from `End` it is gone, and a cache that ignored either would keep drawing a
    /// prop the demo had removed — which is exactly the defect the interpolation list shipped with
    /// (`selected` 566 to 850) before its lifetime guard was restored.
    /// </remarks>
    /// <param name="tick">The moment being sampled.</param>
    /// <returns>Whether the track answers a pose at that tick.</returns>
    public bool Alive(double tick) =>
        _keyframes.Count > 0 && tick < _endTick && tick >= _keyframes.FirstTick;


    /// <summary>Whether the pose is mid-lerp at this tick, and when its answer next changes.</summary>
    /// <param name="tick">The moment being sampled.</param>
    /// <param name="blend">Whether this track samples through <see cref="At(double)"/> rather than <see cref="Held"/>.</param>
    /// <returns>
    /// <c>Changing</c>: the sampled pose varies continuously right now, so it must be re-sampled
    /// every rebuild until the next wake. <c>NextWake</c>: the next tick at which the answer can
    /// change shape — the tick to re-derive at — or infinity when nothing is left to happen.
    /// </returns>
    /// <remarks>
    /// **This is <c>NoteChanged</c> computed ahead of time.** The engine is told when an update
    /// changes a variable and marks the entity for interpolation; a demo's future is on disk, so a
    /// track can name every tick where its own <see cref="At(double)"/> changes behaviour: a keyframe
    /// arriving (the causality gate at <c>toTick &gt; tick</c> opening), a lerp window opening
    /// (`heldUntil + delay`) or closing (`keyframe + delay`), and the track's own birth and death.
    ///
    /// **The set is a deliberate SUPERSET, padded one tick past each boundary.** `At` mixes
    /// closed and open comparisons and floors its target, and deriving each edge's exact side is
    /// precisely the arithmetic that would silently drift from the sampler it describes. A wake
    /// that fires a tick early re-derives, finds nothing changed, and schedules the next
    /// candidate — a wasted lookup. A wake that fires a tick late serves a stale pose. The two
    /// costs are not comparable, so every boundary appears at its tick and one past it.
    ///
    /// **<c>Changing</c> errs the same way**: true means only "re-sample every frame", so a
    /// window judged slightly wide re-samples a constant answer, while one judged narrow freezes
    /// a moving prop. It is true from the gate opening to a tick past the window closing.
    ///
    /// Under the delay schedule a frame knows (B860); the overload without one, read by no caller, went in review 14.
    ///
    /// **One boundary has no wake of its own** (B860 review 17, Sonnet): the first-pose clause of `settled` also asks
    /// <see cref="MaxFrameTargetBefore"/>, which moves with the frame, and nothing wakes the track when it
    /// crosses birth. Safe because what the first pose answers there is the settled value either way, so `At`'s answer
    /// does not change at that tick; a change that made the two differ would need a wake added here.
    /// </remarks>
    /// <param name="schedule">The schedule as the frame's <c>FRAME_START</c> left it (<see cref="InterpolationSchedule.AsOf"/>).</param>
    /// <param name="setup">
    /// What a view last knew of this track's bone setup (B878), or null: while a view's unseen reset is within the cycle's
    /// reach the answer moves as the target passes it, so the track stays on the lerp list.
    /// </param>
    internal (bool Changing, double NextWake) Motion(
        double tick, bool blend, InterpolationSchedule schedule, BoneSetup? setup = null)
    {
        // **The state fields, the track's birth and its death are `Held`'s boundaries**, and a settled
        // interpolation says nothing about any of them — so they are wakes whatever else is true.
        double next = HeldChangesAfter(tick);

        if (_keyframes.Count == 0 || tick < _keyframes.FirstTick || tick >= _endTick)
        {
            return (false, next);
        }

        int now = (int)Math.Floor(tick);

        // The same targets `At` samples at, per engine variable (B860), the cycle's under the view's reset (B878, B879) —
        // computed once for the frame and shared with `At` (B891 review 12).
        FrameTargets targets = TargetsAt(tick, schedule, setup);
        double target = targets.Origin;
        int? originFloor = targets.OriginFloor;
        bool originHeld = targets.OriginHeld;
        double anglesTarget = targets.Angles;
        int? anglesFloor = targets.AnglesFloor;
        bool anglesHeld = targets.AnglesHeld;
        HistoryAnchor? anchor = targets.Anchor;
        bool looked = targets.Looked;
        double animationTarget = targets.Animation;
        int? animationFloor = targets.AnimationFloor;
        bool animationHeld = targets.AnimationHeld;
        double poseTarget = targets.Pose;
        int? poseFloor = targets.PoseFloor;
        bool poseHeld = targets.PoseHeld;

        // **A target below every entry held is never settled** (B891): `GetInterpolationInfo` finds no entry at or before
        // it, so neither `pNoMoreChanges` site is reached (`interpolatedvar.h:816-838`, `:865-882`) and the variable stays
        // listed. `TargetFor` draws that case at the oldest entry, which answers the same value but would judge the settle
        // at a pair the engine never brackets. Every variable with a floor is one the frame interpolates (B891 review 12,
        // `BelowEveryEntry`); a client-side-animated cycle never is (`EXCLUDE_AUTO_INTERPOLATE`, `c_baseanimating.cpp:893-894`).
        // On the engine's clock, as every target is (B880 review 10).
        // A changetime is on the stamp axis and the schedule's target on the demo's: the clock's lag carries one to the other,
        // and holds until the next packet, which is a wake of its own (B880 review 10).
        int lag = Clock.LagAt(tick);
        double delayed = DelayedTarget(tick, schedule);
        bool clientSideCycle = CycleExcludedAt(tick);

        // The controllers are an engine variable like the pose parameters (`m_iv_flEncodedController`), so a held one
        // is settled and a floor below its target is theirs too (B891's rules, given them at the merge forward).
        bool controllers = _declaredControllers is not 0;
        int? controllerFloor = targets.ControllersFloor;
        bool controllersHeld = targets.ControllersHeld;
        double controllerTarget = targets.Controllers;
        // **Listed, since B920's floors** (the B920 port onto B891): a latch prunes on the packet's clock, which a stamp ahead
        // of the client puts above the frame's target, and it prunes a variable it did not re-arm (`NoteChanged`,
        // `interpolatedvar.h:667`), which `Interp_Interpolate` then skips (`c_baseentity.cpp:879-880`) — so a variable can
        // lie below every entry and still not keep the entity listed (<see cref="BelowEveryEntry"/>).
        bool belowAHistory =
            BelowAListedHistory(delayed, originFloor, _simulation, OriginVariable, now, schedule) ||
            BelowAListedHistory(delayed, anglesFloor, _simulation, AnglesVariable, now, schedule) ||
            (!clientSideCycle && BelowEveryEntry(delayed, animationFloor) &&
                Listed(CycleListAt(anchor, now), now, schedule, CycleVariable)) ||
            BelowAListedHistory(delayed, poseFloor, _poseParameters, WholeVariable, now, schedule) ||
            BelowAListedHistory(delayed, controllerFloor, _controllers, WholeVariable, now, schedule);

        // **The engine's rule, and it does not predict anything** (B370). `Interpolate()` runs every frame
        // for everything on `g_InterpolationList`, and an entity leaves only when its own history says a
        // rising clock cannot change the answer — `if ( bNoMoreChanges ) RemoveFromInterpolationList()`
        // (`c_baseanimating.cpp:4478`), out of `GetInterpolationInfo`'s `pNoMoreChanges`
        // (`interpolatedvar.h:832`, `:865`). A later update puts it back through `PostDataUpdate`.
        //
        // **What this replaces was a divergence and the owner named it.** This method used to enumerate the
        // ticks at which `At` might change shape — the first pose's exit, each history arrival, the state
        // boundary, the lerp window's two ends — and every one of those was an arithmetic RESTATEMENT of a
        // decision the sampler makes for itself. Two expressions that had to agree, with nothing making
        // them: measured on granary, `PropsAt` handed the renderer a pose disagreeing with the track on
        // 2.9% of ticks, by up to 12.47 units. That is what "the spawn doors just stay open" was.
        //
        // **`blend` still gates it**, because a track sampled through `Held` is not interpolating at all
        // and has nothing to settle.
        //
        // **Every history `At` reads, not the simulation's alone** (B438). `Interp_Interpolate` ANDs
        // `bNoMoreChanges` over the whole var map (`c_baseentity.cpp:861-893`), so an entity leaves the
        // list only once its cycle and pose parameters have stopped too (`c_baseentity.cpp:2925-2928`). Asking
        // the origin alone parked a sentry whose origin never moves: z1800's scanned at the packet rate
        // while playing, and a scrub to the same tick showed it elsewhere — 84% of samples in one window.
        //
        // **And not while the target has yet to pass the first keyframe**, because `At` answers the first
        // stated pose there without asking any history. A history whose changetimes precede the entity's
        // arrival settles before that answer changes: a sticky bomb on the 2026 pub POV was held 352 units
        // from where a scrub drew it, for the three ticks between its origin settling and `born + delay`.
        //
        // **A held variable is settled** (B891 review 11): `TargetFor` holds one that settled on or before the rise's frame
        // with no latch re-arming it since, so `Interp_Interpolate` skips it (`c_baseentity.cpp:879-880`) — asking whether
        // its held changetime brackets a settled pair judged a variable the engine does not interpolate, and an unchanging
        // pose-parameter history held a client-side-animated entity on the list.
        // **A client-side-animated cycle is never asked** (B891 review 12): `Interp_Interpolate` never reaches it
        // (`EXCLUDE_AUTO_INTERPOLATE`, `c_baseanimating.cpp:893-894`, `c_baseentity.cpp:6405-6413`), so its history says
        // nothing about `bNoMoreChanges`, rise or not — as `belowAHistory` above and `At` below.
        // **A follower is off the list at its first interpolate** (B891 review 13, Haiku): `BaseInterpolatePart1` stops it
        // before any variable is read (`c_baseentity.cpp:2845-2850`, <see cref="FollowingAt"/>). What it draws is B863's.
        bool settled = FollowingAt(now) || !FirstPoseAnswers(tick, schedule, target, anglesTarget, animationTarget, poseTarget)
            && !belowAHistory
            && (originHeld || Settled(_simulation, target, now, OriginVariable, originFloor))
            && (anglesHeld || Settled(_simulation, anglesTarget, now, AnglesVariable, anglesFloor))
            && (clientSideCycle || animationHeld || CycleSettled())
            && (poseHeld || Settled(_poseParameters, poseTarget, now, WholeVariable, poseFloor))
            // The controllers and the layers too (B876); they latch in the animation's statement, so its arrivals and
            // changetimes below are theirs. The layers on their entries as the guards left them (B887).
            && (!controllers || controllersHeld || Settled(_controllers, controllerTarget, now, WholeVariable, controllerFloor))
            && LayersSettled(tick, schedule, now, setup);

        // The view's reset is looked up at most once per call, and only when the clauses before it hold (B879 review 3).
        bool CycleSettled()
        {
            HistoryAnchor? found = looked ? anchor : CycleAnchor(tick, setup);

            return found is { } reset
                ? _animation.BracketAnchored(animationTarget, now, reset, CycleVariable.First, CycleVariable.Count)
                    is not { NoMoreChanges: false }
                : Settled(_animation, animationTarget, now, CycleVariable, animationFloor);
        }

        // **The one wake that is a real event rather than a prediction: the next packet.** The engine needs
        // none because the packet arriving IS the notification; a reader holding the whole recording has to
        // ask when that will be. Taken across every history, since any can re-latch the entity.
        // **Computed whether or not the interpolation is settled, and the exception was a defect.** A track
        // sampled through `Held` is never on the lerp list, so an unsettled one with no wake is never
        // looked at again — `PropsAt_SteppedForward...MatchesAFreshTimelineEverywhere` read a barrel that
        // had died at tick 90 still being drawn, because its target sat before its first entry (so: not
        // settled) and it was outside the blending set (so: not lerping).
        //
        // **Two moments per history, and missing the second cost four stale ticks.** An entry ARRIVING
        // changes what the search can reach; the delayed target reaching its CHANGETIME is when the pair
        // actually starts moving toward it, and those are `delay` ticks apart. Scheduling only arrivals
        // left entity 328 drawn at -339.50 where its track said -351.97 — 12.47 units, about three ticks
        // of a granary shutter — because the wake fired eight ticks before the answer moved.
        //
        // **The pose parameters need no moments of their own**: `Add` appends them in the same statement as
        // the cycle, with the same two stamps, so the animation history's arrivals and changetimes are
        // theirs. Only `OnNewModel` stamps them apart, at a tick already played.
        //
        // **The last is the first-pose answer's end, one tick past it**: at exactly `born + delay` the target
        // is still ON the first keyframe, so a wake there would find the track unchanged and schedule nothing
        // further. One past is the first tick the answer comes from a history.
        // **The delay by tick** (B849): a changetime is reached where the delayed target first passes it, and the delay's
        // own change moves the target, so it is a moment too.
        foreach (double? moment in (double?[])
            [
                _simulation.ArrivesAfter(now),
                _animation.ArrivesAfter(now),
                _simulation.HeadChangeTime(now) is { } simulated ? schedule.Reaches(simulated + lag, tick) : null,
                _animation.HeadChangeTime(now) is { } animated ? schedule.Reaches(animated + lag, tick) : null,
                // One past `born`: at a target of exactly `born` the answer is still the first keyframe.
                schedule.Reaches(Born + 1 + lag, tick),
                // A frame's schedule ends at its frame start; the step after is the timeline's to notice (B860).
                schedule.NextChangeAfter(tick),
                // **An unlatched write is drawn at its arrival once the variable has settled** (B876 review 2): it latches
                // nothing and may restate a pose the keyframes collapsed, so no other moment names it (B438: stepped must
                // equal cold).
                LiveWriteAfter(now),

                // **No clock step** (B880 review 11 item 3): a slam moves the target, but only a track that blends and is
                // settled is not re-sampled every frame, and its answer does not move — forward, the target stays past the
                // head (settled is `bNoMoreChanges` for every later target); back, `TargetFor` holds it as a rise (B897), the
                // engine's entity off `g_InterpolationList` until a latch (an arrival, a wake above) lists it again and, with
                // curtime still below its last frame's, re-arms it (`ReArmFrameAfter`). Every clock-carried moment above is behind a settled track.
            ])
        {
            if (moment is { } at && at > tick && at < next)
            {
                next = at;
            }
        }

        return (blend && !settled, next);
    }

    /// <summary>The first unlatched write after a tick to any animation variable, or null (B876 review 2).</summary>
    private double? LiveWriteAfter(int now)
    {
        int? next = Earliest(Earliest(_cycleWrites.WriteAfter(now), _poseWrites.WriteAfter(now)), _controllerWrites.WriteAfter(now));

        foreach (List<LayerLife>? lives in _layerLives)
        {
            for (int index = 0; lives is not null && index < lives.Count; index++)
            {
                next = Earliest(next, lives[index].Writes.WriteAfter(now));
            }
        }

        return next;

        static int? Earliest(int? first, int? second) =>
            first is { } a && second is { } b ? Math.Min(a, b) : first ?? second;
    }

    /// <summary>Whether a rising clock can no longer change what one history answers.</summary>
    /// <param name="history">The history.</param>
    /// <param name="target">The moment drawn, one interpolation delay behind the tick.</param>
    /// <param name="now">The tick being played, which bounds what has arrived.</param>
    /// <returns><c>true</c> when settled, or when nothing has arrived for it to answer with.</returns>
    /// <remarks>
    /// **Nothing arrived counts as settled**, because `At` does not read a history that cannot bracket: the
    /// simulation falls back to the stated keyframe, the cycle to the simulation pair, the pose parameters
    /// to the stated list. Each of those changes only at a keyframe or an arrival, both of them wakes.
    /// </remarks>
    /// <param name="variable">Which of the history's engine variables (B860 review 2).</param>
    /// <param name="floor">The variable's oldest held entry when a rise's pruning is in reach (<see cref="Unpruned"/>).</param>
    private static bool Settled(InterpolatedHistory history, double target, int now, HistoryVariable variable, int? floor) =>
        history.BracketVariable(target, now, variable.First, variable.Count) is not { NoMoreChanges: false } pair ||
        !Unpruned(history, pair, floor) && history.SettledWithoutOldest(pair, now, variable.First, variable.Count);

    /// <summary>
    /// Whether the engine still held the third sample of a pair: false when `older` is the oldest entry a prune left
    /// (B891 review 14, Fable), which only a rise's reach can make so (out of it, `Truncate( i + 3 )` keeps two entries
    /// below any `older`). The settle then compares the pair alone (<see cref="InterpolatedHistory.SettledWithoutOldest"/>).
    /// </summary>
    private static bool Unpruned(InterpolatedHistory history, Bracketing pair, int? floor) =>
        floor is not { } oldest || history.ChangeTimeAt(pair.Older) > oldest;

    /// <summary>
    /// Whether the delayed moment lies below the oldest entry a variable still holds (B891).
    /// </summary>
    /// <param name="delayed">The frame's own target, before <see cref="TargetFor(InterpolatedHistory, double, InterpolationSchedule, HistoryVariable, out int?, out bool, bool)"/> clamps it.</param>
    /// <param name="floor">That variable's oldest held entry, when a rise's pruning is in reach.</param>
    /// <remarks>
    /// **Whether the frame interpolates the variable is not asked, because the answer is always yes here** (B891 reviews 11
    /// and 12, *reasoned*): `Interp_Interpolate` skips a settled, un-re-armed variable (`c_baseentity.cpp:879-880`), but a
    /// floor exists only for a variable `TargetFor` did not hold, i.e. re-armed after the last rise or never settled before
    /// it; one that settled after the rise keeps, at every later frame of that window, an entry at or below its settle
    /// frame's target (a flush leaves the flusher, itself below it, `interpolatedvar.h:707-718`; a prune keeps the newest
    /// entry below its cut, `:791`), and the target only rises until another rise, which holds it. So no target below
    /// every entry belongs to an unlisted variable. The gate was deleted (D180): sabotaged to always-listed it left all
    /// 1833 Scene tests green.
    /// **Measured in review 13, and the argument held only once `Settles` was right**:
    /// <c>BelowEveryEntry_WithAndWithoutTheListedGate_Agree</c> asks <see cref="BelowEveryEntryListing"/> at every half tick
    /// of 200 random tracks (41,408 below-every-entry cases, its control) and found one unlisted (seed 100, tick 60, the pose
    /// parameters) — not a flaw in the argument but in `Listed`: `Settles` judged a frame whose target lay below every
    /// entry left as settled, reading the stored bracket past entries a prune had removed. With `Settles` asking the
    /// frame's floor, no case remains.
    /// </remarks>
    /// <remarks>
    /// **The gate is back since B920's floors** (the B920 port onto B891): the argument above covers a floor a rise's reach
    /// gives a variable `TargetFor` did not hold. B920 gives floors outside it — a latch cut on the packet's clock above
    /// the target, an entry stamped below an earlier cut, a held variable's velocity — and a latch prunes a variable it
    /// did not re-arm, so those can belong to a variable the frame does not interpolate. <see cref="BelowAListedHistory"/>
    /// asks; <c>BelowEveryEntry_AnUnlistedVariable_HasAFloorOutsideTheRisesReach</c> holds that only those do.
    /// </remarks>
    private static bool BelowEveryEntry(double delayed, int? floor) => floor is { } oldest && delayed < oldest;

    /// <summary>
    /// <see cref="BelowEveryEntry"/> for a variable the frame interpolates: only those keep the entity listed
    /// (`Interp_Interpolate` skips the rest, <c>c_baseentity.cpp:879-880</c>).
    /// </summary>
    private bool BelowAListedHistory(
        double delayed, int? floor, InterpolatedHistory history, HistoryVariable variable, int now,
        InterpolationSchedule schedule) =>
        BelowEveryEntry(delayed, floor) && Listed(history, now, schedule, variable);

    /// <summary>The cycle's list at a frame: the view's unseen reset's copy when one is in force, else the stored history.</summary>
    private InterpolatedHistory CycleListAt(HistoryAnchor? anchor, int now) =>
        anchor is { } reset && _animation.AnchoredCopy(reset, now) is { } copy ? copy : _animation;

    /// <summary>
    /// Every interpolated variable whose delayed target lies below its floor, and whether the frame lists it — an unlisted
    /// one is where the deleted `Listed` gate in <see cref="BelowEveryEntry"/> would have answered differently (B891
    /// review 13).
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <param name="schedule">The schedule as the frame knew it.</param>
    /// <param name="setup">The view's setup, or null.</param>
    /// <returns>
    /// Each such variable's name, whether it is listed, and whether its floor came from outside a rise's reach for a
    /// variable `TargetFor` did not hold — B920's sources (<see cref="BelowEveryEntry"/>).
    /// </returns>
    /// <remarks>
    /// An instrument for the remark's claim, so the claim is measured rather than argued; it reads the same targets,
    /// floors and history (the anchored copy for the cycle when `TargetsAt` used one) as `Motion`.
    /// </remarks>
    internal IEnumerable<(string Name, bool Listed, bool OutsideTheRisesReach)> BelowEveryEntryListing(
        double tick, InterpolationSchedule schedule, BoneSetup? setup)
    {
        FrameTargets targets = TargetsAt(tick, schedule, setup);
        double delayed = DelayedTarget(tick, schedule);
        int now = (int)Math.Floor(tick);
        bool inReach = InRiseReach(tick, schedule);
        InterpolatedHistory cycle = CycleListAt(targets.Anchor, now);

        (string Name, InterpolatedHistory History, HistoryVariable Variable, int? Floor, bool Held)[] variables =
        [
            ("origin", _simulation, OriginVariable, targets.OriginFloor, targets.OriginHeld),
            ("angles", _simulation, AnglesVariable, targets.AnglesFloor, targets.AnglesHeld),
            ("cycle", cycle, CycleVariable, targets.AnimationFloor, targets.AnimationHeld),
            ("pose", _poseParameters, WholeVariable, targets.PoseFloor, targets.PoseHeld),
            ("controllers", _controllers, WholeVariable, targets.ControllersFloor, targets.ControllersHeld),
        ];

        foreach ((string name, InterpolatedHistory history, HistoryVariable variable, int? floor, bool held) in variables)
        {
            if (BelowEveryEntry(delayed, floor) && !(IsCycle(variable) && CycleExcludedAt(now)))
            {
                yield return (name, Listed(history, now, schedule, variable), held || !inReach);
            }
        }
    }

    /// <summary>Whether <see cref="At(double)"/> answers the first stated pose whole: nothing drawn yet has passed birth.</summary>
    /// <remarks>
    /// The delayed moment and every variable's target at or before birth (B860 reviews 3 and 4), and **no earlier frame aimed
    /// past it** (review 5, Fable): once a frame was drawn from the history, a rise that sends the target back before birth
    /// must not bring back the skin and visibility the entity was born with, which are plain networked members, live from
    /// the latest update. With no rise the last clause follows from the first. That the first pose carries birth state for
    /// the delay's length after birth at all is B865.
    /// </remarks>
    private bool FirstPoseAnswers(
        double tick, InterpolationSchedule schedule, double target, double anglesTarget, double animationTarget, double poseTarget)
    {
        // Birth on the stamp axis — the creation `Reset()`'s `curtime` — and the delayed moment on the engine's clock
        // (B880 review 10).
        int born = Born;

        return DelayedTarget(tick, schedule) <= born
            && Math.Max(Math.Max(target, anglesTarget), Math.Max(animationTarget, poseTarget)) <= born
            && MaxFrameTargetBefore(tick, schedule) <= born;
    }

    /// <summary>
    /// One engine variable's components inside a history entry (B860 review 2, Fable): `m_iv_vecOrigin` and
    /// `m_iv_angRotation` are separate `CInterpolatedVar`s with their own `m_bNeedsToInterpolate`, which share this
    /// project's simulation entries.
    /// </summary>
    /// <param name="First">The first component.</param>
    /// <param name="Count">How many; negative for the whole entry.</param>
    internal readonly record struct HistoryVariable(int First, int Count);

    /// <summary>`m_iv_vecOrigin`: the simulation entry's first three components.</summary>
    internal static readonly HistoryVariable OriginVariable = new(0, 3);

    /// <summary>`m_iv_angRotation`: the simulation entry's last three.</summary>
    internal static readonly HistoryVariable AnglesVariable = new(3, 3);

    /// <summary>A history that is one engine variable: the pose parameters'.</summary>
    internal static readonly HistoryVariable WholeVariable = new(0, -1);

    /// <summary>
    /// `m_iv_flCycle`: the animation entry's first component (B860 review 15, Fable). The sequence beside it is this
    /// project's, and a latch that changes only the sequence changes nothing `NoteChanged` compares.
    /// </summary>
    internal static readonly HistoryVariable CycleVariable = new(0, 1);

    /// <summary>The cycle's history, `m_iv_flCycle`: an instrument for a test of its target (B920 round 6).</summary>
    internal InterpolatedHistory AnimationHistory => _animation;

    /// <summary>The bone controllers' history, for a test asking its target (B920 round 9).</summary>
    internal InterpolatedHistory ControllerHistory => _controllers;

    /// <summary>
    /// An overlay element's history at a tick, or null when no life covers it (B920 round 9's sweep).
    /// </summary>
    internal InterpolatedHistory? LayerHistoryAt(int element, int now) => LifeAt(element, now)?.History;

    /// <summary>A layer element's current history: an instrument for a test of its target (B920 round 7).</summary>
    internal InterpolatedHistory? LayerHistory(int element) => CurrentLife(element)?.History;

    /// <summary>The next tick at which <see cref="Held"/> can answer differently, or infinity when never.</summary>
    /// <param name="tick">The moment being sampled.</param>
    /// <returns>
    /// The track's birth, its next keyframe, its next identity fact, its next no-interpolation flag, or its end — whichever
    /// comes first after the tick.
    /// </returns>
    /// <remarks>
    /// **Everything a track's state fields and its visibility can do between two samples.** `Held` is the
    /// keyframe at or before the tick with the newest update's flag (B880 review 6), and `Alive` bounds it, so its answer
    /// moves only at those.
    /// Shared by <see cref="Motion(double, bool, InterpolationSchedule, BoneSetup?)"/>, whose own state wakes these are, and by a move PARENT whose
    /// interpolation turns on this track's visibility (B438): `ShouldInterpolate`'s fourth clause asks a
    /// child, so the parent has to be looked at again when the child's answer can change.
    /// </remarks>
    internal double HeldChangesAfter(double tick)
    {
        if (_keyframes.Count == 0 || tick >= _endTick)
        {
            return double.PositiveInfinity;
        }

        if (tick < _keyframes.FirstTick)
        {
            return _keyframes.FirstTick;
        }

        int state = IndexAt((int)Math.Floor(tick));

        double next = state + 1 < _keyframes.Count ? _keyframes.TickAt(state + 1) : double.PositiveInfinity;

        // **An identity change is a state boundary too** (B548): a model swap with an unchanged pose adds no keyframe.
        next = Math.Min(next, _facts.ChangesAfter(tick));

        // **So is a data update's no-interpolation flag** (B880 review 6): an update that records no pose adds no keyframe
        // and no history entry, yet `Held` and `At` answer its flag from its tick.
        next = Math.Min(next, _noInterpolationFrames.ChangesAfter(tick));

        // **The track's own death, which is an EVENT and not a prediction.** `Alive` stops answering at
        // `_endTick`, so a track still has to be looked at once more to be dropped. Leaving it out kept a
        // prop alive past its end: the stepped-against-fresh test read five props at tick 90 where a cold
        // timeline reads four.
        return _endTick < next ? _endTick : next;
    }

    /// <summary>The simulation history the sampler reads, for a diagnostic that must not rebuild it.</summary>
    /// <remarks>
    /// **Exposed so a probe can report the entries <see cref="At(double)"/> actually bracketed** (B243).
    /// The keyframe list is NOT the same thing after B382 and B384 — it keeps entries the history flushed
    /// and collapses repeats the history keeps — so a probe reading `Keyframes` and calling it "the
    /// history" would be measuring a different structure and agreeing with itself about it.
    /// </remarks>
    public InterpolatedHistory Simulation => _simulation;

    /// <summary>
    /// The cycle history, for a diagnostic that counts animation latches (B880 review 9) and a test asking whether a view's
    /// reset was copied (B879 review 8).
    /// </summary>
    public InterpolatedHistory Animation => _animation;

    /// <summary>The moments the demo stated, in order, with nothing added.</summary>
    /// <remarks>
    /// **What the recording said, as opposed to what gets drawn.** Anything reasoning about the
    /// demo itself — a report, an export, a test asking whether a property ever arrived — wants
    /// these rather than <see cref="At(double)"/>, which interpolates.
    ///
    /// It is also the difference between a cheap question and an expensive one: asking a track
    /// about every tick of a long demo is hundreds of thousands of lookups for a few dozen stored
    /// poses.
    ///
    /// **After a trim (D217 step 3) these are the keyframes still held, indexed from 0** — the birth is
    /// <see cref="FirstTick"/> and <see cref="FirstPose"/>, and <see cref="AppliedAt(int)"/> and its siblings are
    /// indexed the same way.
    /// </remarks>
    public IReadOnlyList<(int Tick, ScenePose Pose)> Keyframes => _keyframes.Held;

    /// <summary>When the value in a keyframe applied, which may precede its arrival.</summary>
    /// <param name="index">Which keyframe, indexed as <see cref="Keyframes"/> is.</param>
    /// <returns>The applied tick, or the keyframe's own when nothing said otherwise.</returns>
    /// <remarks>
    /// **Exposed so the correction can be asserted on real bytes, carried rather than recomputed**
    /// (B243). A test that re-derived this from the demo would be checking its own arithmetic
    /// twice; this is the number the interpolation used.
    /// </remarks>
    public int AppliedAt(int index) =>
        _appliedAt.Count > index ? _appliedAt[index] : _keyframes.TickAt(_keyframes.Dropped + index);

    /// <summary>The last tick the demo restated a keyframe's pose, which is where movement begins.</summary>
    /// <param name="index">Which keyframe, indexed as <see cref="Keyframes"/> is.</param>
    /// <returns>The tick of the last restatement, or the keyframe's own when it was stated once.</returns>
    /// <remarks>
    /// **Exposed for the same reason as <see cref="AppliedAt(int)"/>: it is the number the
    /// interpolation used**, and a diagnostic that re-derived it would be checking its own arithmetic.
    /// A stationary entity's repeats are collapsed, so this is what separates the duration of a
    /// movement from the duration of a hold.
    /// </remarks>
    public int HeldUntil(int index) =>
        _heldUntil.Count > index ? _heldUntil[index] : _keyframes.TickAt(_keyframes.Dropped + index);

    /// <summary>When the ANIMATION in a keyframe applied, which is the engine's other clock.</summary>
    /// <param name="index">Which keyframe, indexed as <see cref="Keyframes"/> is.</param>
    /// <returns>The applied tick, or the keyframe's own when the entity sent no animation time.</returns>
    /// <remarks>
    /// Carried out for the same reason as <see cref="AppliedAt(int)"/>: so the correction can be
    /// asserted on real bytes without a test re-deriving it and checking its own arithmetic twice.
    /// </remarks>
    public int AnimationAppliedAt(int index) =>
        _animationAppliedAt.Count > index
            ? _animationAppliedAt[index]
            : _keyframes.TickAt(_keyframes.Dropped + index);

    /// <summary>The first tick this entity was seen at.</summary>
    public int FirstTick => _keyframes.Count > 0 ? _keyframes.FirstTick : int.MaxValue;

    /// <summary>The pose this entity was first seen in, kept when a trim drops its keyframe (D217 step 3).</summary>
    /// <remarks>Read this, not <c>Keyframes[0]</c>, which throws on a trimmed track.</remarks>
    public ScenePose FirstPose => _keyframes.FirstPose;

    /// <summary>Works out what a model reference names.</summary>
    /// <param name="modelPath">The reference, as <c>modelprecache</c> carried it.</param>
    /// <returns>The kind, or <see cref="SceneModelKind.Unknown"/> for anything unrecognised.</returns>
    /// <remarks>
    /// **Unknown rather than a default of Studio.** A reference this does not recognise is a fact
    /// about the corpus worth surfacing — both kinds beyond <c>.mdl</c> were found exactly this
    /// way, by something refusing to classify them. Defaulting would have hidden both.
    /// </remarks>
    public static SceneModelKind Classify(string modelPath)
    {
        if (string.IsNullOrEmpty(modelPath))
        {
            return SceneModelKind.Unknown;
        }

        // **Two spellings of one kind.** `*N` is an inline submodel and `maps/<name>.bsp` is
        // submodel zero, the world itself; both are mod_brush and the engine tells them apart by
        // which submodel they name, not by type. The world reference only started arriving here
        // once instance baselines were applied (B132) — CWorld sends its model index once, in its
        // class baseline, and never again — so this looked for a long time like a kind that did
        // not exist. What keeps the world off the screen is C_BaseEntity::ShouldDraw's
        // `index != 0`, at c_baseentity.cpp:1450, not anything about its model.
        if (modelPath.StartsWith('*') ||
            modelPath.EndsWith(".bsp", StringComparison.OrdinalIgnoreCase))
        {
            return SceneModelKind.Brush;
        }

        if (modelPath.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase))
        {
            return SceneModelKind.Studio;
        }

        // **Two extensions for one kind.** ".spr" is the Quake-descended sprite format Source
        // inherited; ".vmt" is a material used as one. Both are mod_sprite to the engine, and the
        // corpus carries both - .vmt on the 2008 demo, .spr on a 2026 one, so this is not an era
        // split and neither can be treated as legacy.
        return modelPath.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase) ||
               modelPath.EndsWith(".spr", StringComparison.OrdinalIgnoreCase)
            ? SceneModelKind.Sprite
            : SceneModelKind.Unknown;
    }

    /// <summary>Records a pose, if it differs from the one before it.</summary>
    /// <param name="tick">When the demo stated it — the packet's own tick.</param>
    /// <param name="pose">The pose.</param>
    /// <param name="appliedAt">When the entity says the value applied, on the same axis.</param>
    /// <remarks>
    /// **Identical means the whole pose, not just the position.** An entity animating on the spot
    /// changes every frame while standing still, and comparing only position would freeze it.
    ///
    /// **Two ticks, and which one is the LIST KEY matters more than it looks** (B273).
    /// <paramref name="tick"/> orders the list, because it is the only one that is monotonic and
    /// because a pose carries more than the interpolated quantities: visibility, render mode, skin
    /// and body all change on their own schedule and must stay in the order the demo stated them.
    /// <paramref name="appliedAt"/> is the entity's own simulation time carried onto the demo's
    /// axis, and it is what the interpolation arithmetic uses — the engine's
    /// <c>GetLastChangeTime</c>, which is what a history entry is stamped with
    /// (<c>c_baseentity.cpp:2806</c>).
    ///
    /// **Keying the list by the applied time was tried first and a corpus test caught it.** An
    /// entity that does not simulate — a prop at rest — keeps one simulation time for minutes, so
    /// every state change it made collapsed onto a single tick and an entity that was hidden and
    /// later shown was never handed back: *"hiding that never ends is deletion wearing a flag"*.
    /// </remarks>
    public void Add(int tick, ScenePose pose, int appliedAt) =>
        Add(tick, pose, appliedAt, animationAppliedAt: tick);

    /// <summary>Adds a keyframe stated and applying at the same tick.</summary>
    /// <param name="tick">When the demo stated it, and when it applied.</param>
    /// <param name="pose">The pose.</param>
    /// <remarks>
    /// For callers with no lag to account for — every test that builds a track by hand, and any
    /// entity whose recording never said when it simulated.
    /// </remarks>
    public void Add(int tick, ScenePose pose) => Add(tick, pose, tick);

    /// <summary>Records a pose, with an applied time for each of the engine's two latch clocks.</summary>
    /// <param name="tick">When the demo stated it — the packet's own tick.</param>
    /// <param name="pose">The pose.</param>
    /// <param name="appliedAt">When the entity said its POSITION applied, on the demo's axis.</param>
    /// <param name="animationAppliedAt">When it said its ANIMATION applied, on the same axis.</param>
    /// <remarks>
    /// **Two clocks because the engine has two** (B274). <c>OnLatchInterpolatedVariables</c> is
    /// called once per latch group and takes <c>GetLastChangeTime( flags )</c> for each —
    /// <c>GetSimulationTime()</c> for origin and angles, <c>GetAnimTime()</c> for the cycle and the
    /// pose parameters (<c>c_baseentity.cpp:2806</c>). A server sets them at different moments, so
    /// an entity can move without re-stamping its animation and animate without moving.
    ///
    /// The stamps stand for the times here, which is right for a caller whose stamp moves exactly when its time does. **For a
    /// hand-built track**: with no packet, its <c>curtime</c> is the client clock's at the tick; production passes the
    /// packet's (B880 review 12b, item 5).
    /// </remarks>
    public void Add(int tick, ScenePose pose, int appliedAt, int animationAppliedAt) =>
        Add(
            tick, pose, appliedAt, animationAppliedAt, appliedAt, animationAppliedAt, Curtime(tick), AnimationSent.Everything,
            predictable: false);

    /// <summary>A hand-built track's update with each time and the packet's <c>curtime</c>, every field carried (B880).</summary>
    /// <param name="tick">When the demo stated it.</param>
    /// <param name="pose">The pose.</param>
    /// <param name="appliedAt">The simulation stamp.</param>
    /// <param name="animationAppliedAt">The animation stamp.</param>
    /// <param name="simulationTime">The simulation time, or null for the zeroed 0.</param>
    /// <param name="animationTime">The animation time, or null for the zeroed 0.</param>
    /// <param name="curtime">The packet's <c>curtime</c> on the stamp axis.</param>
    public void Add(
        int tick, ScenePose pose, int appliedAt, int animationAppliedAt, int? simulationTime, int? animationTime, int curtime) =>
        Add(tick, pose, appliedAt, animationAppliedAt, simulationTime, animationTime, curtime, AnimationSent.Everything, predictable: false);

    /// <summary>A hand-built track's update with what it carried, its simulation time its stamp (B876).</summary>
    /// <param name="tick">When the demo stated it.</param>
    /// <param name="pose">The pose.</param>
    /// <param name="appliedAt">The simulation stamp, and the time.</param>
    /// <param name="animationAppliedAt">The animation stamp.</param>
    /// <param name="animationTime">The animation time on the wire's axis, or null while none is stated.</param>
    /// <param name="sent">Which animation fields the update carried.</param>
    /// <param name="predictable">Whether the client predicts the entity.</param>
    /// <returns>What the gate decided.</returns>
    public AnimationLatch Add(
        int tick, ScenePose pose, int appliedAt, int animationAppliedAt, int? animationTime, AnimationSent sent, bool predictable) =>
        Add(tick, pose, appliedAt, animationAppliedAt, appliedAt, animationTime, Curtime(tick), sent, predictable);

    /// <summary>
    /// Records a pose as the build reads it from the wire: each clock's stamp, the time the engine's changed-test compares,
    /// the packet's <c>curtime</c> on the stamp axis (what a reset during this update seeds with, B880 review 11, item 9),
    /// and which animation fields it carried.
    /// </summary>
    /// <param name="tick">When the demo stated it — the packet's own tick.</param>
    /// <param name="pose">The pose.</param>
    /// <param name="appliedAt">Where the simulation time sits on the demo's axis: a latch's history stamp.</param>
    /// <param name="animationAppliedAt">Where the animation time sits on the same axis.</param>
    /// <param name="simulationTime">The simulation time itself, or null for the zeroed 0 of a new object.</param>
    /// <param name="animationTime">
    /// `m_flAnimTime` as the client holds it after the unpack, on the network's own tick axis — the value the engine's
    /// `animTimeChanged` compares — or null while the entity has stated none, the zeroed 0 (B876 review 1; review 3).
    /// </param>
    /// <param name="curtime">
    /// <c>gpGlobals->curtime</c> while this packet is read: its SERVER tick — <c>CClientState::ProcessTick</c> (engine.dll
    /// x64 PE stamp <c>0x6AC41507</c>, <c>0x1801fb8c0</c>) sets <c>tickcount</c> and <c>curtime</c> from the <c>net_Tick</c>
    /// after <c>SetServerTick</c>, whatever the client clock does — carried by the one stamp offset. Stored when the update
    /// arrives: the clock's lag at this demo tick, read later, is the LAST packet's of the tick.
    /// </param>
    /// <param name="sent">Which animation fields the update carried (B876 reviews 1-2, B885).</param>
    /// <param name="predictable">Whether the client predicts the entity at this update — `GetPredictable()` (review 2).</param>
    /// <returns>What the gate decided, and the carried term it used: for a measurement (B243, review 3).</returns>
    /// <remarks>
    /// **One latch for the four animation variables, as the engine has one call** (review 2):
    /// `if ( !bPredictable &amp;&amp; !IsClientCreated() ) { if ( animTimeChanged ) OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR ); }`
    /// (<c>c_baseentity.cpp:2570</c>, <c>:2579-2587</c>), which latches the cycle, the pose parameters, the controllers and
    /// every layer together. An entity that states no time never latches them, whatever the packet tick, and a predicted one
    /// never does at all. Until review 2 the cycle and the pose parameters latched on the packet tick instead (B876 review 2).
    ///
    /// **`animTimeChanged` is `m_flAnimTime != m_flOldAnimTime`** (<c>:2570</c>), the old saved in `PreDataUpdate`
    /// (<c>:2188</c>), so it can change only when the update carried the time and its receive proxy ran (review 3, item 6):
    /// compared on the network's axis, where the demo-axis changetime drifts with the packet's offset. **A client-side-animated
    /// entity's client writes `m_flAnimTime = curtime` every frame it advances** (`FrameAdvance`, <c>c_baseanimating.cpp:5525</c>,
    /// called from `UpdateClientSideAnimation`, <c>:5134-5146</c>; `StudioFrameAdvance` returns at once for a client-side-animated
    /// entity, <c>:5321-5322</c>, so its own stamp at <c>:5353</c> is never reached), so a carried time differs from what the client holds: it latches on
    /// any carried time (review 3, item 8, the cavecrew reviewer).
    ///
    /// **The changed-test reads the time, the history the stamp** (B880 review 9, Fable L2, Sonnet M1):
    /// <c>simTimeChanged = m_flSimulationTime != m_flOldSimulationTime</c> and
    /// <c>animTimeChanged = m_flAnimTime != m_flOldAnimTime</c> (<c>c_baseentity.cpp:2570-2573</c>) compare the decoded
    /// values; a stamp derived from them can coincide for two different times, or differ for one.
    /// </remarks>
    public AnimationLatch Add(
        int tick,
        ScenePose pose,
        int appliedAt,
        int animationAppliedAt,
        int? simulationTime,
        int? animationTime,
        int curtime,
        AnimationSent sent,
        bool predictable)
    {
        // A kept frame's targets read the histories this extends (B891 review 13, Sonnet F3).
        _frameTargets = null;
        int arrived = ArrivalOf(tick);
        _packetCurtimes.Set(arrived, curtime - arrived);

        // **Every update, before any of it is collapsed** (B878): the parity test runs in each update's `PostDataUpdate`
        // (`c_baseanimating.cpp:4738`), a restatement included.
        // **At its arrival, not its stamp**: packet ticks do not always rise — a signon carries the server's tick, and a
        // file's packets can run backwards — and the player delivers a packet once the running maximum of their ticks is
        // reached (`DemoPlayer.FirstPacketPast`), where `PostDataUpdate` runs. So an update stamped below the newest counts
        // at the newest's tick, the runs stay ordered for their searches, and nothing ends a build (as `HeldValues.Set`,
        // B878 review 7 — reversing review 6's assert). The keyframes keep the raw stamp, and a signon's update is stamped
        // with the server's tick where it arrived before every packet — both for every store of the track at once: B881.
        // **One arrival for the runs and the flag store** (B880 review 7): `_updateArrival` spans every update of the
        // track, a pose-less one included, which adds no run — so a pose update stamped behind a pose-less one counts at
        // the pose-less one's arrival in both stores, not behind it in the runs alone.
        UpdateRun? previous = _updates.Count > 0 ? _updates[^1] : null;
        bool firstAtItsTick = previous is not { } earlier || arrived > earlier.Last;

        // **Filed at the grid's tick of the read, not the track's own running maximum** (B891 round 16, Fable): leaves
        // and re-entries are compared across tracks, and two tracks of one packet can hold different maxima where
        // packet ticks regress; the grid's tick is every track's for a read, the tick playback reads it at
        // (`LocalVisionHistory.NoteRead`).
        (int Tick, int Read) packet = Grid is { Reads: > 0 } grid
            ? ((int)grid.TickOfRead(grid.Reads), grid.Reads)
            : (arrived, 0);

        if (pose.OutOfPvs && !_outOfPvs)
        {
            (_leaves ??= []).Add(packet);
        }
        else if (!pose.OutOfPvs && _outOfPvs)
        {
            (_entries ??= []).Add(packet);
        }

        _outOfPvs = pose.OutOfPvs;

        // Every update's flag, a restatement's included, which `At` reads rather than the keyframe's (B880 review 5).
        NoInterpolationUpdate(arrived, pose.NoInterpolationFrame);

        // **`PreDataUpdate` restores, then the unpack writes what was sent** (B876): before the latch below.
        bool created = previous is null;

        // The state this update's latch asks `ShouldInterpolate` under, and whether it listed (B876 review 5, A5).
        int stateBefore = _keyframes.Count - 1;
        bool listed = false;

        // A track's first update is a creation, which writes every field — or a track begun on an entity the client already
        // held, whose fields are all the state's.
        sent = created ? AnimationSent.Everything : sent;

        // A predicted entity's animation variables are already out of the var map before this update (review 3): normally
        // `SetPredictable` said so after the update before; a caller that only passes the flag removes them here.
        if (predictable)
        {
            Predict(predictable: true, arrived);
        }

        ReceiveControllers(pose.BoneControllers, created, sent);
        ReceiveLayers(pose.LayerElements, arrived, created, sent);
        ReceiveAnimation(pose, created, sent);
        _lastCycleUpdate = (arrived, _cycleLive[0]);

        // **`AddVar` at construction arms every variable** (`c_baseentity.cpp:6404`), and `Reset` never does.
        if (created)
        {
            _controllerWrites.Armed(arrived);
            _poseWrites.Armed(arrived);
            _cycleWrites.Armed(arrived);
        }

        // **`m_bClientSideAnimation` flipping re-adds `m_iv_flCycle` armed** (review 3): `PostDataUpdate`'s
        // `Add`/`RemoveFromClientSideAnimationList` (`c_baseanimating.cpp:4690-4697`) call `UpdateRelevantInterpolatedVars`
        // (`:6326`, `:6362`), whose `AddVar` of the cycle with a changed `EXCLUDE_AUTO_INTERPOLATE` removes and re-adds it
        // (`c_baseentity.cpp:6378-6382`); the controllers and pose parameters are already there and stay as they are.
        bool clientSide = ClientSideAnimated;

        if (ClientSideFlipReArms(created, clientSide))
        {
            // Holding no model pointer, `UpdateRelevantInterpolatedVars` removes the variables instead (`:872-884`, item 8).
            if (HoldsNoModel)
            {
                Relevant(removed: true, arrived);
            }
            else
            {
                _cycleWrites.Armed(arrived);

                // The flip itself, apart from the latches the cycle's arms also hold: B891's walks compare it with the
                // latch the (possibly anchored) history re-armed at, and jump back to it (review 13; B876 item 12's rule).
                _clientSideFlips.Add(arrived);
            }
        }

        // `animTimeChanged` (`c_baseentity.cpp:2570`) under `!bPredictable` (`:2579`): the one animation latch (review 2),
        // only on a carried time (review 3), compared on the wire's axis; any carried time for a client-side-animated entity
        // the frames before have re-stamped.
        bool carried = sent.AnimationTime && animationTime is not null;
        bool animationTimeChanged = !predictable && carried &&
            (LatchedEachFrameBefore(created) || _statedAnimationTime != animationTime);

        // **The measurement B876 review 4 item 4 asked for** (B243, the unpack's own sent set): an update that wrote a pose
        // parameter, controller or layer field into an entity animating client-side before and after it. Those are the
        // writes `UpdateClientSideAnimation`'s per-frame latch (`c_baseanimating.cpp:5134-5146`) would see next frame.
        bool clientSideWrite = LatchedEachFrameBefore(created) && clientSide &&
            (sent.PoseParameters != 0 || sent.Controllers != 0 || sent.Layers != UInt128.Zero);
        int ticksAfterWrite = _clientSideWritten && previous is { } prior ? arrived - prior.Last : 0;
        bool firstClientSideWrite = clientSideWrite && !_clientSideWritten;

        // Item 5(b)'s measurement: a carried `m_flAnimTime` on an entity animating client-side before and after it, whose
        // receive proxy rewinds the client's clock (`RecvProxy_AnimTime`, `c_baseentity.cpp:316-341`).
        bool clientSideCarried = LatchedEachFrameBefore(created) && clientSide && carried;

        // The unpack's receive proxy runs before `PostDataUpdate` (`c_baseentity.cpp:316-341`): a flip noted for this
        // update before its `Add` starts from the time the update itself carried.
        if (carried && _flips.Count > 0 && _flips[^1].Tick == tick)
        {
            _flips[^1] = _flips[^1] with { CarriedItsOwn = true };
        }

        _clientSideWritten |= clientSideWrite;

        _clientSideAnimated = clientSide;

        if (animationTime is { } stated)
        {
            _statedAnimationTime = stated;
        }

        if (previous is { } same && same.Parity == pose.NewSequenceParity && arrived == same.Last)
        {
            // A second update at one tick: the run already names it.
        }
        else if (previous is { } run && run.Parity == pose.NewSequenceParity &&
            (run.Stride == 0 || arrived - run.Last == run.Stride))
        {
            // A single update's run takes the first gap as its stride; a longer one extends only by it.
            _updates[^1] = run with { Last = arrived, Stride = arrived - run.Last };
        }
        else
        {
            // A gap off the stride continues the stretch, and keeps its `Before`; a new parity's begins after this one.
            int? differed = previous is { } last && last.Parity == pose.NewSequenceParity ? last.Before : previous?.Last;

            _updates.Add(new UpdateRun(arrived, arrived, 0, pose.NewSequenceParity, differed));
        }

        // **The engine's three changed-tests, against the previous NETWORKED values** (B382).
        // `PostDataUpdate` (`c_baseentity.cpp:2570`):
        //
        //     bool originChanged   = ( m_vecOldOrigin      != GetLocalOrigin() );
        //     bool anglesChanged   = ( m_vecOldAngRotation != GetLocalAngles() );
        //     bool simTimeChanged  = ( m_flSimulationTime  != m_flOldSimulationTime );
        //     bool simulationChanged = originChanged || anglesChanged || simTimeChanged;
        //
        // **`simTimeChanged` is the term that keeps a stationary entity's history fresh**, and it is why
        // an entry must be appended for an update that moved nothing: a door held shut still simulates,
        // so the engine has a recent entry carrying the shut position, and the next real movement
        // interpolates over a few ticks rather than over the whole hold.
        (float X, float Y, float Z, float Pitch, float Yaw, float Roll) received =
            (pose.X, pose.Y, pose.Z, pose.Pitch, pose.Yaw, pose.Roll);

        // **Exact comparison, because Valve's is exact.** `m_vecOldOrigin != GetLocalOrigin()` is
        // `Vector::operator!=`, a component-wise float compare with no tolerance — a position that
        // differs in its last bit IS a change to the engine, and a tolerance here would drop an entry
        // the engine appends. `DiffersFrom` spells the float `!=` in a form S1244 accepts.
        //
        // **A new track compares against the zeroed object** (B880 review 10, Fable L8, Sonnet): `operator new` zeroes the
        // allocation (`c_baseentity.cpp:3835-3842`), so the first update's `m_vecOldOrigin`, `m_vecOldAngRotation`,
        // `m_flOldSimulationTime` and `m_flOldAnimTime` are 0 — an update at a nonzero place or with a nonzero time
        // latches, one restating the zeroed values does not. Null times stand for that 0, as do the defaults below.
        (float X, float Y, float Z, float Pitch, float Yaw, float Roll) before = _lastReceived ?? default;
        bool movedOrTurned =
            DiffersFrom(before.X, received.X) || DiffersFrom(before.Y, received.Y) ||
            DiffersFrom(before.Z, received.Z) || DiffersFrom(before.Pitch, received.Pitch) ||
            DiffersFrom(before.Yaw, received.Yaw) || DiffersFrom(before.Roll, received.Roll);

        bool latches = movedOrTurned || _lastSimulationTime != simulationTime;

        if (latches)
        {
            // `AddToHead` is unconditional — an identical value still gets an entry, and those identical
            // entries are what give a restated pose a third spline sample equal to its second.
            //
            // **One generation, because origin and angles are never `Reset()`.** Only the animating
            // variables are, and only on a new sequence.
            Span<float> values =
            [
                received.X, received.Y, received.Z,
                received.Pitch, received.Yaw, received.Roll,
            ];

            _simulation.Add(appliedAt, tick, values);

            // The simulation latch lists the entity, under the same `!bPredictable` (`c_baseentity.cpp:2579-2591`, review 3).
            if (!predictable)
            {
                List(arrived);
                listed = true;
            }
        }

        // **The animation latch: every `LATCH_ANIMATION_VAR` in one `OnLatchInterpolatedVariables` call** (B876 review 2):
        // the client's values, each latch becoming the last networked one (`interpolatedvar.h:651-654`). An update that
        // does not latch leaves its live write, which draws once the variable has stopped interpolating (`LiveValue`).
        if (animationTimeChanged)
        {
            List(arrived);
            listed = true;
            LatchAnimation(animationAppliedAt, tick, arrived);
            LatchControllers(animationAppliedAt, tick, arrived);
            LatchLayers(animationAppliedAt, tick, arrived);

            // A later update than the tick's first made its first cycle latch (B891 review 14): an unseen reset there ran
            // before any latch of the tick (`HistoryAnchor.FirstLatched`).
            if (!firstAtItsTick && _lastLatchedAt != arrived)
            {
                _laterUpdateLatchedFirst.Add(arrived);
            }

            _lastLatchedAt = arrived;
        }
        else
        {
            NoteUnlatched(arrived);

            // **`OnStoreLastNetworkedValue`** for a predicted entity (`c_baseentity.cpp:2593-2597`, `:2768-2797`): every
            // var-map entry's last networked value becomes the live one — the layers, which prediction leaves in the map.
            if (predictable)
            {
                StoreLayersNetworked();
            }
        }

        _lastReceived = received;
        _lastSimulationTime = simulationTime;

        // Against the pose the caller last GAVE, not the stored one: a stored keyframe may share a value-equal list
        // from an earlier keyframe (D217), and this test has always compared lists by reference.
        if (_keyframes.Count > 0 && _lastAdded == pose)
        {
            // **Dropped from the list but not from the record.** Collapsing a repeat saves the
            // memory it is there to save; forgetting WHEN it was last repeated throws away the only
            // evidence of when the entity started moving, and the interpolation then smears the
            // motion backwards across the whole stationary stretch.
            //
            // Measured: a shutter on cp_process holds at Z 640 and steps to 785. With the repeat
            // simply discarded, tick 100 of a 610-tick hold reported 663.771 — the straight line
            // from the first keyframe to the step. On screen that is a door drifting upward for no
            // reason for ten seconds, and then, on the way back, sinking below its own frame into
            // the floor.
            _heldUntil[^1] = appliedAt;
            NoteUpdateLatch(arrived, stateBefore, stateBefore, listed);
            return new AnimationLatch(
                animationTimeChanged, carried, clientSideWrite, firstClientSideWrite, ticksAfterWrite, clientSideCarried);
        }

        // Birth: the creating packet's `curtime`, carried (B880 review 11, item 9).
        _bornCurtime ??= curtime;
        _keyframes.Add(tick, pose);
        _lastAdded = pose;
        _heldUntil.Add(appliedAt);
        _appliedAt.Add(appliedAt);
        _animationAppliedAt.Add(animationAppliedAt);
        NoteUpdateLatch(arrived, stateBefore, _keyframes.Count - 1, listed);

        return new AnimationLatch(
            animationTimeChanged, carried, clientSideWrite, firstClientSideWrite, ticksAfterWrite, clientSideCarried);
    }

    /// <summary>`m_bClientSideAnimation` as the last update left it, for the flip's re-arm and the latch (review 3).</summary>
    private bool _clientSideAnimated;

    /// <summary>
    /// **The client-side flip re-arm** (B876 item 12, the one owner): whether this update's `m_bClientSideAnimation` change
    /// re-adds `m_iv_flCycle` armed — `PostDataUpdate`'s `Add`/`RemoveFromClientSideAnimationList`
    /// (<c>c_baseanimating.cpp:4690-4697</c>) call `UpdateRelevantInterpolatedVars` (<c>:6326</c>, <c>:6362</c>), whose `AddVar`
    /// re-adds a variable whose `EXCLUDE_AUTO_INTERPOLATE` differs (<c>c_baseentity.cpp:6378-6382</c>). Not on the creating
    /// update (construction's `AddVar` arms everything), nor while prediction holds the variable out of the map.
    /// </summary>
    /// <param name="created">Whether the update created the entity.</param>
    /// <param name="clientSide">`m_bClientSideAnimation` as the update leaves it.</param>
    internal bool ClientSideFlipReArms(bool created, bool clientSide) => !created && clientSide != _clientSideAnimated && !Removed;

    /// <summary>
    /// **The per-frame client-side latch** (B876 item 12, the one owner): whether the frames before this update ran
    /// `UpdateClientSideAnimation`'s `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )` and `FrameAdvance`'s
    /// `m_flAnimTime = curtime` (<c>c_baseanimating.cpp:5134-5146</c>, <c>:5525</c>) — the entity was on the client-side
    /// animation list before it, and existed.
    /// </summary>
    /// <param name="created">Whether the update created the entity.</param>
    internal bool LatchedEachFrameBefore(bool created) => !created && _clientSideAnimated;

    /// <summary>
    /// **The client-side exclusion** (B876 item 12, the one owner): whether the cycle at a tick is `EXCLUDE_AUTO_INTERPOLATE`
    /// — `AddBaseAnimatingInterpolatedVars` adds it for `m_bClientSideAnimation` (<c>c_baseanimating.cpp:892-896</c>) and
    /// `AddVar` puts it past `m_nInterpolatedEntries` (<c>c_baseentity.cpp:6405-6413</c>), so `Interp_Interpolate` neither
    /// reads nor settles it and the client's own `FrameAdvance` owns the cycle. Asked at the tick: the flag is networked per
    /// update (B548).
    /// </summary>
    /// <param name="tick">The moment.</param>
    internal bool CycleExcludedAt(double tick) => FactsAt(tick).ClientSideAnimated;

    /// <summary>Every live layer element's last networked value becomes its live value (`NoteLastNetworkedValue`).</summary>
    private void StoreLayersNetworked()
    {
        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            if (CurrentLife(element) is { } life)
            {
                life.Live.CopyTo(life.Networked, 0);
            }
        }
    }

    /// <summary>A pose-parameter entry: the stated values, cut at the history's width, without trailing +0s.</summary>
    /// <param name="stated">What the wire stated.</param>
    /// <param name="buffer">At least the history's width of space.</param>
    /// <returns>The values to store.</returns>
    /// <remarks>
    /// **Trailing +0s are not stored, because they read back as +0** (B870): a baseline states all 24 elements, and storing
    /// them on every animation update of every animating prop is the 11 GB that a fixed width once cost. A −0 is kept.
    /// </remarks>
    private static ReadOnlySpan<float> PoseEntry(ReadOnlySpan<float> stated, Span<float> buffer)
    {
        int count = Math.Min(stated.Length, buffer.Length);

        for (int index = 0; index < count; index++)
        {
            buffer[index] = stated[index];
        }

        while (count > 0 && BitConverter.SingleToInt32Bits(buffer[count - 1]) == 0)
        {
            count--;
        }

        return buffer[..count];
    }

    /// <summary>Whether two received floats differ as the engine's float <c>!=</c> says.</summary>
    /// <remarks>
    /// **Two engine sites, one semantics**: the append gate's `Vector`/`QAngle` `!=` (`c_baseentity.cpp:2571-2572`), and,
    /// negated, the angle lerp's `if ( q1 == q2 ) return q1;` (`mathlib.h:663-665`, `QAngle::operator==`,
    /// `vector.h:2035-2040`) in <see cref="SlerpAngles(in HistoryEntry, in HistoryEntry, float, bool)"/>. Both are float
    /// compares; the history's own compare is the other kind, a <c>memcmp</c> (<c>InterpolatedHistory.Same</c>).
    ///
    /// **The engine's test is exact and this has to be too.** `m_vecOldOrigin != GetLocalOrigin()` is
    /// `Vector::operator!=`, a component-wise float compare with no tolerance (`c_baseentity.cpp:2571`), so
    /// a position differing in its last bit IS a change and gets a history entry. A tolerance here would
    /// drop an entry the engine appends, which is the collapse B382 is about, one step smaller.
    ///
    /// **A float compare, not a bit compare**: +0 and −0 are equal and a NaN differs from everything,
    /// itself included. Until B860 review 29 this compared bits, which said the opposite on both; it hid
    /// behind a float-equal history compare, and showed once that compare became the engine's `memcmp`
    /// (`interpolatedvar.h:636`), which is bitwise where this gate is not.
    ///
    /// **Written with `CompareTo` because S1244 refuses `!=`, `.Equals` and a `&lt;`/`&gt;` pair**, and the
    /// rule it enforces is a good one — an exact float compare is nearly always a defect. This is the
    /// exception, spelled rather than suppressed: `CompareTo` orders −0 with +0, and orders a NaN equal to a
    /// NaN, which the NaN tests ahead of it overrule.
    /// </remarks>
    private static bool DiffersFrom(float first, float second) =>
        float.IsNaN(first) || float.IsNaN(second) || first.CompareTo(second) != 0;


    /// <summary>Records that the entity ceased to exist.</summary>
    /// <param name="tick">The first tick it was gone.</param>
    /// <remarks>
    /// Without this a picked-up health pack stays on the floor for the rest of the demo, and a
    /// rocket that hit a wall hangs there — a scene that gradually fills with rubbish, which reads
    /// as clutter rather than as a defect.
    /// </remarks>
    public void End(int tick) => _endTick = tick;

    /// <summary>
    /// Drops what no question at or after <paramref name="cut"/> can read, keeping indices absolute (D217 step 3).
    /// </summary>
    /// <param name="cut">The earliest tick still to be answered, already moved back by the caller's lookback.</param>
    /// <remarks>
    /// **What survives**: the keyframe at or before the cut and one before it (the spline's third sample), every
    /// history entry received from the cut on and <see cref="HistoryTail"/> before it, every older one the engine's list
    /// still held at the cut (<see cref="InterpolatedHistory.HoldFrom"/>), the networked cycle and sequence of the dropped
    /// updates a view's unseen reset can still seed from (<see cref="CycleAnchor"/>), the collision in force at the cut,
    /// and every scalar — the birth tick, the end tick and the last-received values <see cref="Add(int, ScenePose, int, int)"/>
    /// compares against. The builder writes only the LAST keyframe's held-until, which is always kept.
    /// </remarks>
    internal void TrimBefore(int cut)
    {
        // The kept frame's targets were read off the histories this trims, as their memos were (B891 review 13, Sonnet F3).
        _frameTargets = null;

        if (_keyframes.Count == 0)
        {
            return;
        }

        // **What the kept arms answer, from the untrimmed track** (review 3, item 5, B438): an arm older than the entries
        // kept would otherwise be rescanned against a history missing them, and settle — or list — on another frame.
        List<SettleCarry> carries = CarriesAt(cut);

        // The same for the simulation variables, which have no writes record: their arm is the latest change (B920
        // round 4, item 1), and a settle inside the dropped span would otherwise be found later, or not at all.
        // Only a scan that would start before the oldest entry kept needs its cursor: one from a kept change brackets
        // what it always did (round 4, item 5: scanning and priming every track cost the z1800 walk 90 MB and about
        // 6 s).
        List<(InterpolatedHistory History, HistoryVariable Variable, int Changed, int? Settled)> primes = [];
        List<((int Slot, int From) History, HistoryVariable Variable, int Settled, int Rearm)> holds = [];

        // The pruned floor at the cut, from the untrimmed track (B920 round 12): every frame before the cut that
        // pruned, as `TargetFor` asks it of each variable.
        Dictionary<((int Slot, int From) History, HistoryVariable Variable), InterpolatedHistory.TrimCarry> floors = [];

        // Per history, the lowest of its variables' floors: the drop keeps every entry the engine's list still holds.
        Dictionary<InterpolatedHistory, double> held = [];

        foreach ((InterpolatedHistory history, HistoryVariable variable) in VarMap)
        {
            CarryFloor(history, variable);
        }

        CarryFloor(_controllers, WholeVariable);

        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            for (int index = 0; _layerLives[element] is { } lives && index < lives.Count; index++)
            {
                if (lives[index].Until > cut)
                {
                    CarryFloor(lives[index].History, WholeVariable);
                }
            }
        }

        _floorCarries = floors;

        // Before anything asks where the drop falls (B920 lead's review, seed 65): every entry the list still holds is kept.
        foreach ((InterpolatedHistory history, double floor) in held)
        {
            history.HoldFrom(cut, floor);
        }

        CarryHeldVelocity(cut);

        // Each var-map variable's latest change at the cut is still asked when it was first listed (`Listed`, the
        // re-arm walk's frames after the cut), and the listings that answer it are dropped below (round 8, item 3).
        // Only an arm before the first listing kept needs it, and only the current arms are kept: a carry is asked only
        // of a latest change, and a key per trim cost the z1800 walk 3.5 million dictionary entries.
        int listingAt = _listings.BinarySearch(cut);
        listingAt = listingAt >= 0 ? listingAt : ~listingAt - 1;
        int keptListing = listingAt >= 0 ? _listings[listingAt] : int.MinValue;
        // The controllers and the layers too (B920 round 12): `TargetFor`'s held answer asks every history's arm when
        // it was first listed.
        Span<int> arms = stackalloc int[VarMap.Length + 1 + SceneAnimationLayers.MaximumOverlays];
        int armCount = 0;

        foreach ((InterpolatedHistory history, HistoryVariable variable) in VarMap)
        {
            CarryArm(history, variable, arms, ref armCount);
        }

        CarryArm(_controllers, WholeVariable, arms, ref armCount);

        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            if (_layerLives[element] is { Count: > 0 } lives && lives[^1].Until > cut)
            {
                CarryArm(lives[^1].History, WholeVariable, arms, ref armCount);
            }
        }

        if (_carriedArms is { } carriedArms)
        {
            foreach (int key in carriedArms.Keys)
            {
                if (!arms[..armCount].Contains(key))
                {
                    carriedArms.Remove(key);
                }
            }
        }

        foreach (HistoryVariable variable in (ReadOnlySpan<HistoryVariable>)[OriginVariable, AnglesVariable])
        {
            // `Listed` scans from the arm's first listing, which a refused latch moves later.
            if (CarryHeld(_simulation, variable) is { } changed &&
                EffectiveArm(null, changed, cut, Interpolation) is { } from && from != changed)
            {
                primes.Add((_simulation, variable, from, SettleFrame(_simulation, from, cut, Interpolation, variable)));
            }
        }

        // The animation variables as `TargetFor` asks them (round 7): from the latest change under the generic settle,
        // a layer element by its whole entry, as every layer `TargetFor` asks.
        CarryHeld(_animation, CycleVariable);
        CarryHeld(_poseParameters, WholeVariable);
        CarryHeld(_controllers, WholeVariable);

        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            // A life removed by the cut answers nothing from it on (round 8, item 4).
            for (int index = 0; _layerLives[element] is { } lives && index < lives.Count; index++)
            {
                if (lives[index].Until > cut)
                {
                    CarryHeld(lives[index].History, WholeVariable);
                }
            }
        }

        // A flip's seed reads the frame before it, which the trim may drop: read from the untrimmed track (item 8(a)) for every
        // flip whose sample the cut reaches (B876 review 5, A3; review 6, R1) — its target, the interpolation delay behind it,
        // behind the cut (`c_baseanimating.cpp:4648`, the target `curtime − lerp`).
        foreach (ClientSideFlip flip in _flips)
        {
            if (SampleReachedBy(FlipSampleAt(flip), cut))
            {
                flip.Primed ??= FlipSeed(flip);
            }
        }

        int keep = Math.Max(_keyframes.Dropped, KeyframeAtOrBefore(cut) - 1);

        // **The networked cycle and sequence of every dropped update from the oldest cycle entry kept** (B920 lead's review,
        // the trim property test's seeds 113 and 184): a view's unseen reset at an update seeds `Reset()` with them
        // (`CycleAnchor`, `interpolatedvar.h:745`), and the anchored walk differs from the plain one only while a kept entry
        // arrived by the reset (`BracketAnchored`'s guard), so a reset older than every kept entry is never asked for.
        // Stored where they change only (a held cycle under a stream of position updates would otherwise carry one per
        // update), each answering every update from its tick to the next; the last before the oldest kept entry stays.
        int seedsFrom = _animation.OldestKeptBy(cut, HistoryTail) ?? cut;
        int stale = 0;

        while (_resetSeeds is { } old && stale + 1 < old.Count && old[stale + 1].Tick <= seedsFrom)
        {
            stale++;
        }

        _resetSeeds?.RemoveRange(0, stale);

        for (int index = _keyframes.Dropped; index < keep; index++)
        {
            ScenePose seeded = _keyframes[index].Pose;
            int tick = _keyframes.TickAt(index);

            if ((tick >= seedsFrom || _keyframes.TickAt(index + 1) > seedsFrom) &&
                (_resetSeeds is not { Count: > 0 } seeds ||
                 BitConverter.SingleToInt32Bits(seeds[^1].Cycle) != BitConverter.SingleToInt32Bits(seeded.Cycle) ||
                 seeds[^1].Sequence != seeded.Sequence))
            {
                (_resetSeeds ??= []).Add((tick, seeded.Cycle, seeded.Sequence));
            }
        }

        _resetSeeds?.TrimIfSparse();
        int before = _keyframes.Dropped;
        _keyframes.DropBefore(keep);
        int dropped = _keyframes.Dropped - before;

        if (dropped > 0)
        {
            _heldUntil.RemoveRange(0, Math.Min(dropped, _heldUntil.Count));
            _appliedAt.RemoveRange(0, Math.Min(dropped, _appliedAt.Count));
            _animationAppliedAt.RemoveRange(0, Math.Min(dropped, _animationAppliedAt.Count));

            // A copy copies a list's capacity, not its count; this runs before every checkpoint (D217 step 4).
            _heldUntil.TrimIfSparse();
            _appliedAt.TrimIfSparse();
            _animationAppliedAt.TrimIfSparse();
        }

        // The update runs from the cut on and a tail before it: a reset older than that is out of every bracket's reach (B878).
        // What a wrapped parity looks back to travels in each run's `Before`, so no run is kept for it (review 5).
        int firstKept = Math.Max(0, NewestRunAtOrBefore(cut) - HistoryTail);
        _updates.RemoveRange(0, firstKept);
        _updates.TrimIfSparse();

        _simulation.DropReceivedBefore(cut, HistoryTail);
        _animation.DropReceivedBefore(cut, HistoryTail);
        _poseParameters.DropReceivedBefore(cut, HistoryTail);
        _controllers.DropReceivedBefore(cut, HistoryTail);
        _controllerWrites.DropBefore(cut);
        _poseWrites.DropBefore(cut);
        _cycleWrites.DropBefore(cut);

        // The var-map state in force at the cut is the last change before it (review 3).
        int removalsBefore = 0;

        while (removalsBefore + 1 < _removals.Count && _removals[removalsBefore + 1].At <= cut)
        {
            removalsBefore++;
        }

        _removals.RemoveRange(0, removalsBefore);
        _removals.TrimIfSparse();

        // The listings from the last at or before the cut on: an arm before the cut asks only whether it was listed then —
        // answered now, as its question reads states the keyframe drop above removed (A4; `Builder.Trim` asks first).
        int listingIndex = _listings.BinarySearch(cut);
        int listingsBefore = listingIndex >= 0 ? listingIndex : Math.Max(0, ~listingIndex - 1);

        if (listingsBefore < _listings.Count)
        {
            int oldestKept = _listings[listingsBefore];

            DropKeysBefore(_carriedListings, oldestKept);
            DropKeysBefore(_latchesAtOneTick, oldestKept);
            DropKeysBefore(_newModelListings, oldestKept);

            // A model set before a latch is asked only at a latch the kept listings still answer (B876 review 6, lead).
            int setIndex = _modelsSetBeforeLatch.BinarySearch(oldestKept);
            _modelsSetBeforeLatch.RemoveRange(0, setIndex >= 0 ? setIndex : ~setIndex);
            _modelsSetBeforeLatch.TrimIfSparse();
        }

        _listings.RemoveRange(0, listingsBefore);
        _listings.TrimIfSparse();
        ForgetListedAnswers();

        // A parent's latch after the cut walks this track's packets at its tick (R9); the one at or before is carried.
        DropKeysBefore(_updatesInBursts, cut);

        // A layer watcher removed before the cut answers nothing from it on (B876). No lambda and no empty list per slot
        // (review 1): this runs before every checkpoint for every track.
        foreach (List<LayerLife>? lives in _layerLives)
        {
            if (lives is null)
            {
                continue;
            }

            for (int index = lives.Count - 1; index >= 0; index--)
            {
                if (lives[index].Until <= cut)
                {
                    lives.RemoveAt(index);
                    continue;
                }

                lives[index].History.DropReceivedBefore(cut, HistoryTail);
                lives[index].Writes.DropBefore(cut);
            }
        }

        _collisions.DropBefore(cut);
        _facts.DropBefore(cut);
        _noInterpolationFrames.DropBefore(cut);
        // **The packet clock from the oldest entry any history kept** (B920 lead's review, item 5): a kept latch's floor
        // cut reads its arrival's packet `curtime` (round 14), and an offset in force only before the cut is not the
        // one at it.
        int packetsFrom = cut;

        foreach (InterpolatedHistory history in (ReadOnlySpan<InterpolatedHistory>)[_simulation, _animation, _poseParameters, _controllers])
        {
            packetsFrom = history.Count > 0 ? Math.Min(packetsFrom, history.ArrivalAt(0).Received) : packetsFrom;
        }

        foreach (List<LayerLife>? lives in _layerLives)
        {
            for (int index = 0; lives is not null && index < lives.Count; index++)
            {
                InterpolatedHistory life = lives[index].History;
                packetsFrom = life.Count > 0 ? Math.Min(packetsFrom, life.ArrivalAt(0).Received) : packetsFrom;
            }
        }

        _packetCurtimes.DropBefore(packetsFrom);

        foreach (SettleCarry carry in carries)
        {
            carry.Writes.Carried = (carry.Arm, carry.Effective);

            if (carry.Effective is { } from)
            {
                carry.History.PrimeSettle(carry.Variable.First, carry.Variable.Count, from, cut, carry.SettledAt);
            }
        }

        foreach ((InterpolatedHistory history, HistoryVariable variable, int changed, int? settled) in primes)
        {
            history.PrimeSettle(variable.First, variable.Count, changed, cut, settled);
        }

        foreach (((int Slot, int From) history, HistoryVariable variable, int settled, int rearm) in holds)
        {
            (_heldCarries ??= [])[(history, variable, settled)] = rearm;
        }

        // A dropped change's settle, and the last re-arm since with its re-settle, as `TargetFor` and `HeldThrough`
        // walk them (round 5, item 2): a back-step inside the dropped span re-arms a variable whose re-settle reads
        // entries the trim drops, and the listings that find the re-arm are dropped too. Only a scan that would start
        // before the oldest entry kept needs its cursor (round 4, item 5: scanning and priming every track cost the
        // z1800 walk 90 MB and about 6 s). Returns the change carried, or null.
        void CarryArm(InterpolatedHistory history, HistoryVariable variable, Span<int> arms, ref int armCount)
        {
            if (history.LatestChange(cut, variable.First, variable.Count) is { } armed && armed < keptListing)
            {
                arms[armCount++] = armed;

                // A carry that found no listing yet is asked again (B920 lead's review, item 1): the walk had read only
                // to the checkpoint, and the listing that answers it may come after.
                if (_carriedArms?.TryGetValue(armed, out (int? First, bool Listed, int Cut) kept) != true || kept.First is null)
                {
                    (_carriedArms ??= [])[armed] =
                        (EffectiveArm(null, armed, int.MaxValue, Interpolation), ListedAt(armed), cut);
                }
            }
        }

        // The engine's list at the cut, from the untrimmed history: its oldest entry. The drop keeps every entry the list
        // still holds from there (B920 lead's review, seed 65), so no dropped one is carried.
        void CarryFloor(InterpolatedHistory history, HistoryVariable variable)
        {
            FloorQuery query = FloorQueryAt(history, Interpolation, variable, cut);
            double floor = history.PrunedFloor(query.Variable, query.LastFrame, query.Now, query.Rule, query.Carried, query.Seed) ??
                double.NegativeInfinity;

            floors[(HistorySlot(history), variable)] = new InterpolatedHistory.TrimCarry(cut, floor);
            held[history] = held.TryGetValue(history, out double lowest) ? Math.Min(lowest, floor) : floor;
        }

        int? CarryHeld(InterpolatedHistory history, HistoryVariable variable)
        {
            // A kept change is walked too when the clock changed after it by the cut (round 8, item 3): a re-arm is
            // found only at a clock change (`ReArmFrameAfter`), and the walk reads listings and every var-map history's
            // arrivals around it, which the trim drops whichever history keeps the change.
            if (history.LatestChange(cut, variable.First, variable.Count) is not { } changed ||
                (changed >= (history.OldestKeptBy(cut, HistoryTail) ?? int.MinValue) &&
                 !(Clock.NextChangeAfter(changed) is { } step && step <= cut)))
            {
                return null;
            }

            int? settled = SettleFrame(history, changed, cut, Interpolation, variable);
            primes.Add((history, variable, changed, settled));

            if (settled is { } first &&
                HeldChain(history, first, cut, Interpolation, variable) is { Rearm: { } rearm } chain)
            {
                primes.Add((history, variable, rearm, chain.Held));
                holds.Add((HistorySlot(history), variable, first, rearm));
            }

            return changed;
        }
    }

    /// <summary>
    /// Per history, variable and settle frame, the last re-arm a trim found after it through its cut (B920 round 5,
    /// item 2; the animation variables, round 6, item 3), for <see cref="HeldChain"/> to start from under the track's
    /// own schedule.
    /// </summary>
    // ponytail: never pruned; one entry per back-step that re-armed a dropped change, a few per match. A removed
    // layer life's entries stay, and no later life can match them: its arrival differs.
    private Dictionary<((int Slot, int From) History, HistoryVariable Variable, int Settled), int>? _heldCarries;

    /// <summary>
    /// Per history and variable, the last trim's cut and the oldest entry the engine still held then (B920 round 12): the
    /// frames before the cut deleted what they deleted, and the trim drops the listings that answer it. Every entry the
    /// list still held is kept (B920 lead's review). Replaced at each trim; one entry per interpolated variable.
    /// </summary>
    private Dictionary<((int Slot, int From) History, HistoryVariable Variable), InterpolatedHistory.TrimCarry>?
        _floorCarries;

    /// <summary>
    /// A history's identity in the track, the same in a resumed copy, whose histories are new objects (B920 round 7):
    /// the four fixed histories by place, each layer life by its element and the arrival that made it, which no
    /// removal or later life changes.
    /// </summary>
    private (int Slot, int From) HistorySlot(InterpolatedHistory history)
    {
        ReadOnlySpan<InterpolatedHistory> fixedHistories = [_simulation, _animation, _poseParameters, _controllers];

        for (int slot = 0; slot < fixedHistories.Length; slot++)
        {
            if (ReferenceEquals(fixedHistories[slot], history))
            {
                return (slot, 0);
            }
        }

        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            for (int index = 0; _layerLives[element] is { } lives && index < lives.Count; index++)
            {
                if (ReferenceEquals(lives[index].History, history))
                {
                    return (fixedHistories.Length + element, lives[index].From);
                }
            }
        }

        return (-1, 0);
    }

    /// <summary>
    /// Before a trim drops entries: the origin's velocity at its held target, the latest change's changetime, as the
    /// history before the trim answers it (B920 round 5, item 3), and the entry before the oldest kept (round 7).
    /// </summary>
    /// <remarks>
    /// A target the history before the trim already held before every entry keeps the carry an earlier trim took for
    /// it: the entries its bracket read are gone from both.
    /// </remarks>
    private void CarryHeldVelocity(int cut)
    {
        if (!_simulation.DropsBefore(cut, HistoryTail, _beforeKept, out HistoryAnchor? before))
        {
            return;
        }

        if (_simulation.LatestChangeTime(cut, OriginVariable.First, OriginVariable.Count) is not { } heldAt ||
            _simulation.Bracket(heldAt, cut) is not { } pair)
        {
            _heldVelocity = null;
        }
        else if (!BeforeEveryEntryKept(pair))
        {
            _heldVelocity = (
                heldAt,
                _simulation.ChangeTimeAt(pair.Older),
                SmoothVelocityAt(heldAt, null, cut, Interpolation),
                SmoothVelocityAt(heldAt, int.MaxValue, cut, Interpolation));
        }
        else if (_heldVelocity is { } carried &&
                 BitConverter.DoubleToInt64Bits(carried.Target) != BitConverter.DoubleToInt64Bits(heldAt))
        {
            _heldVelocity = null;
        }

        _beforeKept = before;
    }

    /// <summary>
    /// Whether a bracket is `GetInterpolationInfo`'s "didn't find any" for a target before every live entry of the run
    /// that reaches the oldest entry kept (round 8, item 1): the only answer with one entry and no `bNoMoreChanges`
    /// (<see cref="InterpolatedHistory.BracketVariable"/>), at the run's oldest LIVE entry, which a flushed entry kept
    /// before it does not move.
    /// </summary>
    private bool BeforeEveryEntryKept(Bracketing pair) =>
        pair.Older == pair.Newer && !pair.NoMoreChanges && _simulation.RunStartOf(pair.Older) == 0;

    /// <summary>Removes every tick key below <paramref name="tick"/> (removal while enumerating a dictionary is allowed).</summary>
    private static void DropKeysBefore<T>(Dictionary<int, T>? byTick, int tick)
    {
        if (byTick is null)
        {
            return;
        }

        foreach (int key in byTick.Keys)
        {
            if (key < tick)
            {
                byTick.Remove(key);
            }
        }
    }

    /// <summary>One variable's kept arm and what it answered at a trim's cut (review 3, item 5).</summary>
    private readonly record struct SettleCarry(
        InterpolatedHistory History, LiveValue Writes, HistoryVariable Variable, int Arm, int? Effective,
        int? SettledAt);

    /// <summary>For every animation variable armed by the cut: its arm, when it was first interpolated, and its settle frame.</summary>
    private List<SettleCarry> CarriesAt(int cut)
    {
        List<SettleCarry> carries = [];

        Collect(_animation, _cycleWrites, CycleVariable);
        Collect(_poseParameters, _poseWrites, WholeVariable);
        Collect(_controllers, _controllerWrites, WholeVariable);

        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            for (int index = 0; _layerLives[element] is { } lives && index < lives.Count; index++)
            {
                Collect(lives[index].History, lives[index].Writes, LayerVariable, lives[index], element);
            }
        }

        return carries;

        void Collect(InterpolatedHistory history, LiveValue writes, HistoryVariable variable, LayerLife? layer = null, int element = -1)
        {
            if (writes.ArmedBy(cut) is not { } armed)
            {
                return;
            }

            int? effective = EffectiveArm(writes, armed, cut, Interpolation);
            int? settled = effective is { } from
                ? SettleFrameOf(history, variable, layer, element, from, cut, Interpolation)
                : null;

            carries.Add(new SettleCarry(history, writes, variable, armed, effective, settled));
        }
    }

    /// <summary>History entries kept from before a trim's cut: the spline's older samples and a flushed run's.</summary>
    private const int HistoryTail = 8;

    /// <summary>The last keyframe at or before a tick by tick alone, ignoring life; the first kept when none is.</summary>
    private int KeyframeAtOrBefore(int tick)
    {
        int low = _keyframes.Dropped;
        int high = _keyframes.Count - 1;

        while (low < high)
        {
            int middle = low + ((high - low + 1) / 2);

            if (_keyframes.TickAt(middle) <= tick)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    /// <summary>The first tick the entity was gone; <see cref="int.MaxValue"/> while it never was.</summary>
    /// <remarks>
    /// **Exposed so a report of this track's window prints the bound <see cref="Alive"/> tests**, not
    /// a second reading of it. The last keyframe is a different number — a track ended at tick 900
    /// whose last update landed at 880 is alive through 899 — so a diagnostic printing
    /// <c>[first..lastKeyframe]</c> beside a selection made with <see cref="Alive"/> can say a tick
    /// is outside the window that the selection accepted (B243).
    /// </remarks>
    public int EndTick => _endTick;

    /// <summary>The five variables' targets, floors and holds for one frame, and the view's reset.</summary>
    internal readonly record struct FrameTargets(
        double Tick,
        InterpolationSchedule Schedule,
        BoneSetup? Setup,
        double Origin,
        int? OriginFloor,
        bool OriginHeld,
        double Angles,
        int? AnglesFloor,
        bool AnglesHeld,
        double Animation,
        int? AnimationFloor,
        bool AnimationHeld,
        double Pose,
        int? PoseFloor,
        bool PoseHeld,
        double Controllers,
        int? ControllersFloor,
        bool ControllersHeld,
        HistoryAnchor? Anchor,
        bool Looked);

    /// <summary>
    /// The last frame's targets inside a rise's reach, boxed, kept for the other of `Motion` and `At` (B891 review 12): one
    /// reference, so a concurrent reader sees a whole value or the one before — whole because nothing it holds is shared:
    /// each anchor `CycleAnchor` returns owns its values (review 14; they wrapped a track-wide scratch the next lookup rewrote).
    /// </summary>
    private object? _frameTargets;

    /// <summary>Whether a frame's targets are kept, for a test that a trim or an append drops them (B891 review 13).</summary>
    internal bool KeepsFrameTargets => _frameTargets is not null;

    /// <summary>The targets of every variable at a tick, computed once a frame for both `Motion` and `At` (B891 review 12).</summary>
    /// <param name="tick">The tick asked for.</param>
    /// <param name="schedule">The delay schedule the frame interpolates under.</param>
    /// <param name="setup">What the view last knew of this track's setup, or null.</param>
    /// <returns>The targets.</returns>
    /// <remarks>
    /// **The same answer whichever asks first**: every target is a function of the track, built before sampling, and of
    /// the three keys, so a second call with equal keys reads what the first computed (`SharedTargetsTests` compares each
    /// path's answer bitwise with its answer alone over 200 random tracks). The view's reset, if the cycle looked it up, is
    /// the same anchor either way; a reader that needs it and finds it not looked up looks it up itself, as before.
    /// **Kept only inside a rise's reach**, the one case where the targets walk frames and replay prunes (`TargetFor`'s early
    /// return): outside it each target is one subtraction, and nothing is allocated. Published by one reference write, so a
    /// concurrent reader sees a whole value or none (B860 review 19's build-before-sample order holds the rest).
    /// </remarks>
    internal FrameTargets TargetsAt(double tick, InterpolationSchedule schedule, BoneSetup? setup)
    {
        bool inReach = InRiseReach(tick, schedule);

        // The tick compared by its bits: the same frame asks with the same double, and a near one is another frame.
        if (inReach && _frameTargets is FrameTargets known &&
            BitConverter.DoubleToInt64Bits(known.Tick) == BitConverter.DoubleToInt64Bits(tick) &&
            ReferenceEquals(known.Schedule, schedule) && known.Setup == setup)
        {
            return known;
        }

        HistoryAnchor? anchor = null;
        bool looked = false;
        double origin = TargetFor(_simulation, tick, schedule, OriginVariable, out int? originFloor, out bool originHeld);
        double angles = TargetFor(_simulation, tick, schedule, AnglesVariable, out int? anglesFloor, out bool anglesHeld);
        double animation = CycleTargetFor(
            tick, schedule, setup, ref anchor, ref looked, out int? animationFloor, out bool animationHeld);
        double pose = TargetFor(_poseParameters, tick, schedule, WholeVariable, out int? poseFloor, out bool poseHeld);
        int? controllersFloor = null;
        bool controllersHeld = false;

        // A model that declares no controllers has no `m_iv_flEncodedController` to walk (B876 review 1).
        double controllers = _declaredControllers is not 0
            ? TargetFor(_controllers, tick, schedule, WholeVariable, out controllersFloor, out controllersHeld)
            : DelayedTarget(tick, schedule);
        FrameTargets computed = new(
            tick, schedule, setup, origin, originFloor, originHeld, angles, anglesFloor, anglesHeld, animation, animationFloor,
            animationHeld, pose, poseFloor, poseHeld, controllers, controllersFloor, controllersHeld, anchor, looked);

        if (inReach)
        {
            _frameTargets = computed;
        }

        return computed;
    }

    /// <summary>The target a history is sampled at for a tick: the delayed moment, as the engine has it after a rise (B860).</summary>
    /// <param name="history">The variable's history.</param>
    /// <param name="tick">The tick asked for.</param>
    /// <returns>The target.</returns>
    /// <remarks>
    /// With the delay never having risen this is <c>tick − <see cref="InterpolationSchedule.TicksAt"/>(tick)</c>. After a
    /// rise the engine differs in two ways, both because `CheckCLInterpChanged` only sets each variable's amount
    /// (<c>c_baseentity.cpp:6443-6465</c>):
    ///
    /// - **A variable that had settled holds.** Once its target passed the newest entry it stopped being interpolated
    ///   (`m_bNeedsToInterpolate`, <c>c_baseentity.cpp:887</c>) and nothing but an update's latch starts it again
    ///   (<c>:2806-2836</c>), so with no arrival since the rise it keeps the value it had just before.
    /// - **A variable still interpolating reaches no further back than its pruned history.** Every earlier frame cut
    ///   its history at <c>currentTime − amount − EXTRA_INTERPOLATION_HISTORY_STORED</c> (<c>interpolatedvar.h:1057</c>),
    ///   and a target older than every entry it kept answers the oldest (<c>:877-882</c>).
    ///
    /// The amount takes effect at the next `FRAME_START` (<c>cdll_client_int.cpp:2344</c>), which comes before that
    /// frame's packets are read: <paramref name="schedule"/> is the schedule as that frame start knew it
    /// (<see cref="InterpolationSchedule.AsOf"/>).
    /// </remarks>
    /// <param name="schedule">The delay schedule the frame interpolates under.</param>
    /// <param name="variable">
    /// Which engine variable of the history (B860 review 2, Fable): each has its own `m_bNeedsToInterpolate`, set at a
    /// latch only where that variable's value changed (<c>c_baseentity.cpp:2828-2829</c>).
    /// </param>
    internal double TargetFor(
        InterpolatedHistory history, double tick, InterpolationSchedule schedule, HistoryVariable variable) =>
        TargetFor(history, tick, schedule, variable, out _, out bool _, out _, settling: false);

    /// <summary>
    /// <see cref="TargetFor(InterpolatedHistory, double, InterpolationSchedule, HistoryVariable)"/>, and the oldest entry
    /// still held.
    /// </summary>
    /// <param name="history">The variable's history.</param>
    /// <param name="tick">The tick asked for.</param>
    /// <param name="schedule">The delay schedule the frame interpolates under.</param>
    /// <param name="variable">Which engine variable of the history.</param>
    /// <param name="floor">The oldest entry every frame's pruning left, or null.</param>
    /// <returns>The target.</returns>
    internal double TargetFor(
        InterpolatedHistory history, double tick, InterpolationSchedule schedule, HistoryVariable variable,
        out int? floor) =>
        TargetFor(history, tick, schedule, variable, out floor, out bool _, out _, settling: false);

    /// <summary>
    /// <see cref="TargetFor(InterpolatedHistory, double, InterpolationSchedule, HistoryVariable, out int?)"/>, and the
    /// plain target it started from, carried for a test that asks whether a rise moved it (B243, B920 round 10).
    /// </summary>
    /// <param name="history">The variable's history.</param>
    /// <param name="tick">The tick asked for.</param>
    /// <param name="schedule">The delay schedule the frame interpolates under.</param>
    /// <param name="variable">Which engine variable of the history.</param>
    /// <param name="floor">As the overload's.</param>
    /// <param name="plain">The frame less its delay and the clock's lag.</param>
    /// <returns>The target.</returns>
    internal double TargetFor(
        InterpolatedHistory history, double tick, InterpolationSchedule schedule, HistoryVariable variable,
        out int? floor, out double plain) =>
        TargetFor(history, tick, schedule, variable, out floor, out bool _, out plain, settling: false);

    /// <summary>The target, the oldest entry held, and whether the variable is held off the frame's interpolation.</summary>
    /// <param name="history">The variable's history.</param>
    /// <param name="tick">The tick asked for.</param>
    /// <param name="schedule">The delay schedule the frame interpolates under.</param>
    /// <param name="variable">Which engine variable of the history.</param>
    /// <param name="floor">As the core overload's.</param>
    /// <param name="held">As the core overload's.</param>
    /// <param name="settling">True when <see cref="Settles"/> asks for the frame at <paramref name="tick"/> itself.</param>
    /// <returns>The target.</returns>
    private double TargetFor(
        InterpolatedHistory history, double tick, InterpolationSchedule schedule, HistoryVariable variable, out int? floor,
        out bool held, bool settling = false) =>
        TargetFor(history, tick, schedule, variable, out floor, out held, out _, settling);

    /// <summary><see cref="TargetFor(InterpolatedHistory, double, InterpolationSchedule, HistoryVariable)"/>, the oldest entry still held, and whether it is held.</summary>
    /// <param name="history">The variable's history.</param>
    /// <param name="tick">The tick asked for.</param>
    /// <param name="schedule">The delay schedule the frame interpolates under.</param>
    /// <param name="variable">Which engine variable of the history.</param>
    /// <param name="floor">
    /// The changetime of the oldest entry every frame's pruning left (B891), or null when no rise is in reach: nothing older
    /// is held, so a pair starting there has no third sample (B860 review 7, Fable).
    /// </param>
    /// <param name="held">
    /// True when the target returned is the held value's changetime: settled before the rise with no latch re-arming it
    /// since, so off the frame's interpolation.
    /// </param>
    /// <returns>The target.</returns>
    /// <remarks>
    /// The cycle's (<see cref="IsCycle"/>): a client-side flip re-arms it, and a client-side frame neither interpolates nor
    /// prunes it (<see cref="ArmedAt"/>, <see cref="CycleExcludedAt"/>; B891 review 13).
    /// </remarks>
    /// <param name="plain">The frame less its delay and the clock's lag (B920 round 10).</param>
    /// <param name="settling">True when <see cref="Settles"/> asks for the frame at <paramref name="tick"/> itself.</param>
    private double TargetFor(
        InterpolatedHistory history, double tick, InterpolationSchedule schedule, HistoryVariable variable, out int? floor,
        out bool held, out double plain, bool settling)
    {
        floor = null;
        held = false;

        // **On the engine's clock** (B880 review 10): the frame draws at the server time its newest packet set, the demo
        // tick less the clock's lag (`ClientClock`).
        double target = DelayedTarget(tick, schedule);
        plain = target;

        // **A target at or past every earlier frame's ends the rise's effect**: nothing pruned is that recent, and from here
        // a held variable is sampled as one that never saw a rise is. That a latch which changed nothing does not re-arm a
        // variable at any tick, rise or not, is B864; this keeps the walks below to the few frames after a rise.
        // A rise is the delay's or the clock's (B897, B880 review 11): a packet that sets the client clock back drops the
        // target below what earlier frames pruned to, as a longer delay does, and each earlier frame reached as far as its
        // OWN delay and lag let it.
        int now = (int)Math.Floor(tick);

        if (LastRiseAtOrBefore(tick, schedule) is not { } rise || target >= MaxFrameTargetBefore(tick, schedule))
        {
            // **Unless an entry stamped below an earlier cut flushed what that cut kept** (B920 round 10, the sweep's
            // deep re-stamp): the bracket then reaches entries the engine's pruning had deleted, the third sample among
            // them, which the floor removes as after a rise.
            // **Or a latch cut above the target** (B920 round 14, item 4): a latch prunes on the packet's clock, which runs
            // ahead of the frame's while the server is ahead of the client, so it can delete a third sample the frame's
            // bracket still reads.
            if (LatchCutAbove(history, now, target, schedule) || ExposedBelowACut(history, now, target, schedule))
            {
                floor = PrunedFloor(history, schedule, variable, tick);
                return floor is { } kept && target < kept ? kept : target;
            }

            return target;
        }

        if (ArmedAt(history, now, variable, schedule) is not { } changed)
        {
            return target;
        }

        // **A client-side cycle never reaches here** (B891 review 14, Gemini; the merge forward's review, item 2, and
        // round 2, item 1): `Interp_Interpolate` never reaches an `EXCLUDE_AUTO_INTERPOLATE` variable
        // (`c_baseentity.cpp:875-890`, `:6405-6413`; `c_baseanimating.cpp:892-896`), so it neither settles nor holds.
        // `CycleTargetFor` returns the plain target on an excluded frame; `Settles` answers one before calling this.

        // **A cycle a flip armed off the list holds its networked value** (B891 review 14, Fable): nothing interpolated it
        // since the flip (<see cref="EffectiveArm"/>), so it shows what the last update wrote — the latest change's value.
        if (changed == Unlisted)
        {
            int? networked = history.LatestChangeTime(now, variable.First, variable.Count);
            held = networked is not null;

            return networked ?? target;
        }

        // **Held when no latch has re-armed it since it settled, on or before the frame that read the rise** — that frame
        // still ran under the old delay. It holds what its settle frame drew. Asking whether it is settled AT the rise
        // instead would ask a variable nobody interpolates, and a latch that changed only another variable sharing its
        // entries would make the answer no (B860 review 2, Fable).
        // Its value is the entry that last changed it, which the settle frame reached: sampled at exactly that entry's
        // changetime, a fraction of zero, so no later latch that left it alone can bend a spline through it (review 3).
        // A latch read on the rise's own frame counts too (B860 review 12, Fable): that frame still runs under the old delay,
        // and if its target passed the latch it settled there.
        // **Unless a back-step re-armed it since** (B897, B880 review 12 item 2): `Interp_Interpolate` sets every entry's
        // `m_bNeedsToInterpolate` on a listed frame whose curtime fell below the entity's last (`c_baseentity.cpp:861-873`).
        // **Asked for a frame's own settle, the re-settles counted are the frames before it** (the B891 merge forward):
        // whether frame `now` interpolates the variable is decided entering it, so its own `bNoMoreChanges` is not a
        // premise — and `Settles` asking it here would ask itself (B891's floor check meeting B897's `HeldThrough`).
        // **From the first listing at or after the change** (B920 round 12, seed 301; B876 review 5, B1): a latch
        // `ShouldInterpolate` refused arms without listing, and nothing settles a variable no frame interpolates. A
        // flip's arm is already its listing (<see cref="ArmedAt"/>).
        // **And a change no frame has listed since holds its networked value** (the B920 port onto B891, the model-less
        // ragdoll of `At_AModelLessTrackAfterAnUpdate_IsListedPerFrameAsItsClassAnswers`): `NoteChanged` armed it, but
        // every latch since was refused (`ShouldInterpolate`, `c_baseentity.cpp:3029-3053`), so `Interp_Interpolate`
        // never reached it and it shows what the update wrote, as a flip's unlisted cycle does above.
        int? listedFrom = changed <= rise ? ArmedAt(history, now, variable, schedule, listing: true) : null;

        if (changed <= rise && listedFrom is null)
        {

            int? networked = history.LatestChangeTime(now, variable.First, variable.Count);
            held = networked is not null;

            return networked ?? target;
        }

        if (listedFrom is { } armed && armed <= rise &&
            SettleFrame(history, armed, rise, schedule, variable) is { } settle &&
            HeldThrough(history, settle, settling ? now - 1 : now, schedule, variable) &&
            history.LatestChangeTime(now, variable.First, variable.Count) is { } heldAt)
        {
            held = true;

            // An exposed bracket's third sample is gone here too (B920 round 10, seed 353): the held value is the
            // change's entry, but the velocity reads the entries around it.
            if (ExposedBelowACut(history, now, heldAt, schedule))
            {
                floor = PrunedFloor(history, schedule, variable, tick);
            }

            return heldAt;
        }

        floor = PrunedFloor(history, schedule, variable, tick);

        return floor is { } oldest && target < oldest ? oldest : target;
    }

    /// <summary>The oldest entry a rise's pruning left (B860 review 7, Fable), in its own method (B876 review 2).</summary>
    /// <remarks>
    /// **Apart from <see cref="TargetFor(InterpolatedHistory, double, InterpolationSchedule, HistoryVariable, out int?, out bool, bool)"/>
    /// because its lambdas capture**: a capturing closure's display class is made on entry to the method that declares it,
    /// so in `TargetFor` it was allocated on every call, the early returns included — several per track per sample.
    /// </remarks>
    /// <remarks>
    /// **Every frame before now that pruned, each in the engine's order** (B891; B920 round 14 on it): each latch's
    /// `NoteChanged` prune after its own flush (`interpolatedvar.h:649`, then <c>:667</c>), then the frame's
    /// `Interpolate` prune if it interpolated the variable (<c>:1057</c>); the frame being drawn has read its packet, so
    /// its latches have pruned and its listing has not (<see cref="InterpolatedHistory.PrunedFloor"/>).
    /// **A latch prunes on the packet's clock** (B920 round 14, item 4): `NoteChanged` cuts at `gpGlobals->curtime −
    /// amount − EXTRA`, and during the packet's entity read `CClientState::ProcessTick` has set `curtime` to the packet's
    /// `net_Tick` (engine.dll x64 PE stamp `0x6AC41507`, `0x1801fb8c0`), not the frame's client clock.
    /// **A paused frame interpolates nothing, and the entity stays off the list until a latch** (B920 round 12, seed
    /// 183): `BaseInterpolatePart1` answers `INTERPOLATE_STOP` before `Interp_Interpolate` (<c>c_baseentity.cpp:2841-2849</c>)
    /// and the entity leaves the list (<see cref="OffTheListAfterAPause"/>), so its listing prunes nothing.
    /// **A trim's carry answers the frames before its cut** (B920 round 12; <see cref="_floorCarries"/>).
    /// Memoized per schedule step and variable, so a sample replays only the frames since the last (B891 review 12).
    /// </remarks>
    private int? PrunedFloor(
        InterpolatedHistory history, InterpolationSchedule schedule, HistoryVariable variable, double tick)
    {
        FloorQuery query = FloorQueryAt(history, schedule, variable, tick);

        return history.PrunedFloor(query.Variable, query.LastFrame, query.Now, query.Rule, query.Carried, query.Seed);
    }

    /// <summary>What <see cref="InterpolatedHistory.PrunedFloor"/> is asked with, and a trim's carry asks too.</summary>
    private readonly record struct FloorQuery(
        (object Schedule, int First, int Count) Variable, InterpolatedHistory.FloorSeed Seed, int LastFrame, int Now,
        InterpolatedHistory.PruneRule Rule, InterpolatedHistory.TrimCarry? Carried);

    /// <summary>The arguments of <see cref="PrunedFloor"/>'s question at <paramref name="tick"/>.</summary>
    private FloorQuery FloorQueryAt(
        InterpolatedHistory history, InterpolationSchedule schedule, HistoryVariable variable, double tick)
    {
        int now = (int)Math.Floor(tick);
        int lastFrame = (int)Math.Ceiling(tick) - 1;
        InterpolatedHistory.TrimCarry? carried = IsOwn(schedule) && _floorCarries is { } carries &&
            carries.TryGetValue((HistorySlot(history), variable), out InterpolatedHistory.TrimCarry kept)
            ? kept
            : null;

        // `EXTRA_INTERPOLATION_HISTORY_STORED` is 0.05 s (`interpolatedvar.h:41`).
        double interval = schedule.IntervalPerTick > 0d ? schedule.IntervalPerTick : Tf2TickInterval;
        double extra = 0.05d / interval;

        // A cold memo's seed (B920 port, part 6): the furthest-aiming pruning frame; with none before the drawn one, the
        // drawn frame, whose latches alone prune. The threshold bounds every earlier cut, a latch's on the packet clock too.
        int cutAt = lastFrame + 1;
        double threshold = double.NegativeInfinity;

        if (LastListedTarget(history, tick, schedule, variable) is { } pruned)
        {
            cutAt = pruned.Frame;
            threshold = pruned.Target - extra;
        }

        threshold = Math.Max(threshold, HighestLatchCutBefore(history, now, cutAt, schedule, extra));

        return new FloorQuery(
            (schedule, variable.First, variable.Count),
            new InterpolatedHistory.FloorSeed(threshold, cutAt),
            lastFrame,
            now,
            new InterpolatedHistory.PruneRule(this, history, schedule, variable, extra),
            carried);
    }

    /// <inheritdoc/>
    /// <remarks>On the packet's clock (B920 round 14).</remarks>
    double InterpolatedHistory.IPruneCuts.LatchCut(in InterpolatedHistory.PruneRule rule, int frame) =>
        PacketCurtime(frame) - rule.Schedule!.AsOf(frame - 1).TicksAt(frame) - rule.Extra;

    /// <inheritdoc/>
    double InterpolatedHistory.IPruneCuts.ListedCut(in InterpolatedHistory.PruneRule rule, int frame) =>
        FrameTarget(frame, rule.Schedule!) - rule.Extra;

    /// <inheritdoc/>
    /// <remarks>Unpaused, on the list, and listing the variable.</remarks>
    bool InterpolatedHistory.IPruneCuts.Listed(in InterpolatedHistory.PruneRule rule, int frame) =>
        Clock.LastUnpausedAtOrBefore(frame) == frame && !OffTheListAfterAPause(frame) &&
        Listed(rule.History!, frame, rule.Schedule!, rule.Variable);

    /// <summary>
    /// The highest cut any latch of the current generation received before <paramref name="cutAt"/> pruned at, on the
    /// packet's clock (B920 round 14), or negative infinity for none.
    /// </summary>
    /// <remarks>
    /// Walked newest first, stopping once no older latch can cut higher: a latch at <c>r</c> cuts at most at
    /// <c>r + most lead − least lag − extra</c> (<see cref="LatchCutAbove"/>'s bound, B920 round 16, item 7).
    /// </remarks>
    private double HighestLatchCutBefore(
        InterpolatedHistory history, int now, int cutAt, InterpolationSchedule schedule, double extra)
    {
        int newest = history.NewestReceivedBy(Math.Min(now, cutAt - 1));
        int generation = newest >= 0 ? history.GenerationStartAt(newest) : 0;
        double reach = Clock.MostLead - Clock.LeastLagThrough(cutAt) - extra;
        double most = double.NegativeInfinity;

        for (int index = newest; index >= generation; index--)
        {
            int received = history.ArrivalAt(index).Received;

            if (received + reach <= most)
            {
                break;
            }

            most = Math.Max(most, PacketCurtime(received) - schedule.AsOf(received - 1).TicksAt(received) - extra);
        }

        return most;
    }

    /// <summary>The cycle's target, read off the engine's list when a view's reset is in force and a rise is in reach (B879).</summary>
    /// <param name="tick">The tick asked for.</param>
    /// <param name="schedule">The delay schedule the frame interpolates under.</param>
    /// <param name="setup">What the view last knew of this track's setup, or null.</param>
    /// <param name="anchor">The view's unseen reset, once looked up; looked up here if not yet.</param>
    /// <param name="looked">Whether <paramref name="anchor"/> has been looked up, by the caller or here.</param>
    /// <param name="floor">The oldest entry held, as for every variable.</param>
    /// <returns>The target.</returns>
    /// <remarks>
    /// **The rise's held target and pruned floor are the engine list's** (B879): after an unseen `Reset()` the engine's
    /// variable holds the reset's three entries and the later latches, and both its re-arm (`NoteChanged` against the
    /// head, `interpolatedvar.h:636`) and its prune (`:1057`, `:667`) read that list, not the one the stored history kept.
    /// The plain target is that list's too when no rise is in reach, so the copy is built only then. The reset is looked
    /// up at most once per sample: a caller that found none passes that answer rather than null (review 3).
    /// </remarks>
    /// <param name="held">Whether the cycle is held off the frame's interpolation.</param>
    private double CycleTargetFor(
        double tick, InterpolationSchedule schedule, BoneSetup? setup, ref HistoryAnchor? anchor, ref bool looked,
        out int? floor, out bool held)
    {
        // **An excluded cycle walks nothing** (the merge forward's review, item 2): `Interp_Interpolate` never reaches
        // an `EXCLUDE_AUTO_INTERPOLATE` variable (`c_baseentity.cpp:875-890`, `:6405-6413`), so it is neither held nor
        // clamped.
        if (CycleExcludedAt(tick))
        {
            floor = null;
            held = false;

            return DelayedTarget(tick, schedule);
        }

        InterpolatedHistory read = _animation;

        if (setup is not null && InRiseReach(tick, schedule))
        {
            if (!looked)
            {
                anchor = CycleAnchor(tick, setup);
                looked = true;
            }

            if (anchor is { } reset && _animation.AnchoredCopy(reset, (int)Math.Floor(tick)) is { } engines)
            {
                read = engines;
            }
        }

        return TargetFor(read, tick, schedule, CycleVariable, out floor, out held);
    }

    /// <summary>
    /// Whether a rise's pruning can reach a tick's target: `TargetFor`'s early return, on the engine's clock (B897, B880
    /// review 11) — a delay that rose or a client clock set back, with the target below what an earlier frame aimed at.
    /// </summary>
    private bool InRiseReach(double tick, InterpolationSchedule schedule) =>
        LastRiseAtOrBefore(tick, schedule) is not null && DelayedTarget(tick, schedule) < MaxFrameTargetBefore(tick, schedule);

    /// <summary>
    /// A tick's target before any rise's rule: the demo tick less the delay and the client clock's lag, on the engine's
    /// clock (B880 review 10).
    /// </summary>
    private double DelayedTarget(double tick, InterpolationSchedule schedule) =>
        tick - schedule.TicksAt(tick) - Clock.LagAt(tick);

    /// <summary>
    /// The furthest target any earlier frame pruned this history at, frames a tick apart (B860 review 1, Fable): only a
    /// frame the variable was LISTED in prunes it.
    /// </summary>
    /// <remarks>
    /// The engine prunes a history in two places, `Interpolate` (<c>interpolatedvar.h:1057</c>), which a settled variable
    /// skips (<c>c_baseentity.cpp:879-887</c>), and `NoteChanged` at a latch (<c>interpolatedvar.h:667</c>), which lists the
    /// entity on the frame that reads it. So a variable that settled before the rise last pruned on its settle frame, not
    /// on every frame since. Targets rise with the frame inside one delay step, so the latest listed frame on each side of
    /// the rise is the furthest on that side; the frame that reads the rise still runs under the old delay.
    /// </remarks>
    /// <remarks>
    /// A latch prunes whether or not it re-armed the variable (`NoteChanged` always calls `RemoveEntriesPreviousTo`), but
    /// on the frame that reads it, so its cut is that frame's target, which a listed frame no older already covers — except
    /// a latch that did not re-arm, which prunes on a frame the variable is not listed in. Those are counted too. A latch's
    /// own cut is on the packet's clock (B920 round 14), which can lie above every frame target: <see cref="PrunedFloor"/>
    /// replays each latch at it.
    /// </remarks>
    /// <remarks>
    /// **Every step, not only the last rise's** (B860 review 9, Fable): two rises inside one window leave the furthest cut
    /// on the frame before the first. So the walk goes back frame by frame, taking every frame that pruned — listed, or
    /// reading a latch — and stops once no earlier frame aimed further (<see cref="MaxFrameTargetBefore"/>
    /// is the furthest any frame up to there reached), or nothing had arrived.
    /// </remarks>
    /// <remarks>
    /// **This frame is where the floor's replay starts, not the floor** (B891): `PrunedFloor` takes the list this frame
    /// left and prunes it again at every later pruning frame. The early exit is sound for that use because the replay
    /// needs only two things of the frame it is given: that it pruned, and that no earlier frame of the generation cut
    /// higher — so a cut that found nothing below it to keep means every older live entry was already gone. Both hold of
    /// the furthest-aiming pruning frame, which is what the walk returns: it stops only once no frame at or before the one
    /// it has reached aimed further than the best it holds.
    /// </remarks>
    /// <remarks>
    /// **Extended frame by frame from the last answer** (B891 review 12, the profile: this walk was most of a replaying
    /// sample once the replay was memoized). The walk returns the latest pruning frame with the greatest target among the
    /// generation's frames through the one before the tick — its early exit stops only where no earlier frame could aim
    /// further, and walking back it keeps the first, i.e. latest, of equals. So the answer through frame F is the answer
    /// through F − 1, replaced by F's own when F pruned and aimed at least as far; which frames prune and where each aims are
    /// fixed once the history is built. A scrub back walks afresh. Proved equal to the walk by
    /// <c>SharedTargetsTests</c>' reverse-order sampling.
    /// </remarks>
    internal (double Target, int Frame)? LastListedTarget(
        InterpolatedHistory history, double tick, InterpolationSchedule schedule, HistoryVariable variable)
    {
        int last = (int)Math.Ceiling(tick) - 1;

        // **No frame before the list's `ClearHistory` pruned it** (B879 review 8, Fable): `Reset()` empties the variable's
        // list (`interpolatedvar.h:742`) at its update's arrival, and the frame at that tick interpolates after it; earlier
        // frames pruned the list the reset threw away. Walking past it let a frame before the reset set the cut: a reset
        // after a rise then settled where the engine's target lies below every entry, and a second rise inside the first's
        // window floored below the engine's cut (0.53 where the engine draws 0.55).
        int cleared = history.GenerationArrival((int)Math.Floor(tick)) ?? int.MinValue;
        (object, int, int, int) key = (schedule, variable.First, variable.Count, cleared);

        InterpolatedHistory.FurthestPruning answer;

        if (history.TryFurthest(key, out InterpolatedHistory.FurthestPruning known) && known.Through <= last)
        {
            answer = known;

            for (int frame = known.Through + 1; frame <= last; frame++)
            {
                if (frame >= cleared && history.LatestArrival(frame) is { } arrived &&
                    (arrived == frame || Listed(history, frame, schedule, variable)) &&
                    FrameTarget(frame, schedule) is double target && (!answer.Found || target >= answer.Target))
                {
                    answer = new(frame, target, frame, Found: true);
                }
            }

            answer = answer with { Through = last };
        }
        else
        {
            answer = WalkBack(history, last, cleared, schedule, variable) is { } walked
                ? new(last, walked.Target, walked.Frame, Found: true)
                : new(last, 0d, 0, Found: false);
        }

        history.KeepFurthest(key, answer);

        return answer.Found ? (answer.Target, answer.Frame) : null;
    }

    /// <summary><see cref="LastListedTarget"/> walked back from <paramref name="frame"/>, as it always was.</summary>
    internal (double Target, int Frame)? WalkBack(
        InterpolatedHistory history, int frame, int cleared, InterpolationSchedule schedule, HistoryVariable variable)
    {
        bool cycle = IsCycle(variable);
        (double Target, int Frame)? most = null;

        while (frame >= cleared && history.LatestArrival(frame) is { } arrived)
        {
            if (most is { } best && MaxFrameTargetBefore(frame + 1, schedule) <= best.Target)
            {
                break;
            }

            if (arrived == frame || Listed(history, frame, schedule, variable))
            {
                double target = FrameTarget(frame, schedule);

                if (most is not { } so || target > so.Target)
                {
                    most = (target, frame);
                }

                frame--;
                continue;
            }

            // **Nothing prunes between here and the frame that settled it or the last arrival** (B860 review 10, Fable): a
            // variable is listed from a re-arming latch to its settle frame and an arrival is a latch, so the walk jumps to
            // the later of the two rather than stepping back over every frame of a long rest. A client-side cycle is listed
            // on no frame since its last flip (B891 review 13), which need not be an arrival: the walk jumps to the frame
            // before it, the last that may have been listed.
            // A flip back that listed nothing yet is the same (review 14): nothing interpolated it since the flip.
            int? settled = null;
            int? armed = cycle && CycleExcludedAt(frame) ? Unlisted : ArmedAt(history, frame, variable, schedule);

            if (armed == Unlisted)
            {
                settled = ClientSideFlipAtOrBefore(frame) - 1;
            }
            else if (armed is { } latched)
            {
                settled = SettleFrame(history, latched, frame - 1, schedule, variable);
            }

            frame = Math.Max(arrived, settled ?? arrived);
        }

        return most;
    }

    /// <summary>
    /// Whether a latch read by <paramref name="now"/> cut above a target (B920 round 14, item 4): its cut is on the packet's
    /// clock (<see cref="PrunedFloor"/>), which a server ahead of the client puts above every frame's target.
    /// </summary>
    /// <remarks>
    /// The arrivals are walked newest first while one could still cut above the target. **On the packet clock's axis**
    /// (B920 round 16, item 7, Fable): a latch at <c>r</c> cuts at its `net_Tick` less its delay and the extra, and its
    /// `net_Tick` leads <c>r − lag(r)</c> by at most the drift limit (<see cref="ClientClock.MostLead"/>), so no latch
    /// with <c>r − least lag + most lead − extra</c> at or below the target can. Round 14 stopped at the first arrival
    /// below the target on the demo-tick axis, which with the clock ahead past the delay is every arrival.
    /// </remarks>
    private bool LatchCutAbove(InterpolatedHistory history, int now, double target, InterpolationSchedule schedule)
    {
        double interval = schedule.IntervalPerTick > 0d ? schedule.IntervalPerTick : Tf2TickInterval;
        double extra = 0.05d / interval;
        double reach = Clock.MostLead - Clock.LeastLagThrough(now) - extra;
        int newest = history.NewestReceivedBy(now);

        // A latch before the generation's `ClearHistory` cut a list that no longer exists (`interpolatedvar.h:740-751`).
        for (int index = newest, start = newest < 0 ? 0 : history.GenerationStartAt(newest); index >= start; index--)
        {
            int received = history.ArrivalAt(index).Received;

            if (received + reach <= target)
            {
                return false;
            }

            if (PacketCurtime(received) - schedule.AsOf(received - 1).TicksAt(received) - extra > target)
            {
                if (InterpolatedHistory.CountingCosts)
                {
                    System.Threading.Interlocked.Increment(ref s_latchCutsAbove);
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether an entry the history holds by <paramref name="now"/> flushed others and is stamped below the cut an
    /// earlier frame pruned at (B920 round 10, the sweep's deep re-stamp).
    /// </summary>
    /// <remarks>
    /// `RemoveEntriesPreviousTo` keeps the first entry below a cut and two more (`interpolatedvar.h:782-795`); an
    /// append flushes newest-first every entry above its own changetime (`:709-714`). One stamped below the cut
    /// flushes some of the three kept, and the bracket after it reaches entries older than them, which the engine had
    /// deleted and this history keeps. The live entries rise in changetime, so they are asked newest first down to
    /// the bracket's older entry: one below that exposes nothing the bracket reads. The cut is taken as the furthest
    /// frame target before the arrival (<see cref="MaxFrameTargetBefore"/>) whether or not that frame pruned, so this
    /// can answer yes where no frame cut that high; it only picks the frames to ask, and the floor is then the one
    /// every pruning frame left (<see cref="PrunedFloor"/>, from <see cref="InterpolatedHistory.PrunedFloor"/>), which
    /// moves no target the engine's pruning did not (B920 round 12, correcting round 10's "exact"). It runs on every
    /// frame a target does not rise, and walks the entries received by then newest first, from the newest's
    /// generation on.
    /// </remarks>
    private bool ExposedBelowACut(InterpolatedHistory history, int now, double target, InterpolationSchedule schedule)
    {
        double interval = schedule.IntervalPerTick > 0d ? schedule.IntervalPerTick : Tf2TickInterval;
        double extra = 0.05d / interval;

        int newest = history.NewestReceivedBy(now);

        // A `Reset` starts the history again (`ClearHistory`), so nothing before the newest entry's generation is a
        // head it met (round 11, Fable's low).
        int generation = newest >= 0 ? history.GenerationStartAt(newest) : 0;

        for (int index = newest; index > generation; index--)
        {
            (int received, int flushedAt) = history.ArrivalAt(index);

            if (flushedAt <= now)
            {
                continue;
            }

            // The entry it met as its head: the newest one still live when it arrived.
            int head = index - 1;

            while (head >= generation && history.ArrivalAt(head).FlushedAt < received)
            {
                head--;
            }

            if (head >= generation && history.ArrivalAt(head).FlushedAt == received &&
                history.ChangeTimeAt(index) < MaxFrameTargetBefore(received, schedule) - extra)
            {
                return true;
            }

            if (history.ChangeTimeAt(index) <= target)
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether the frame at a tick interpolated a variable: a latch that changed it re-armed it, and no frame since settled it.
    /// </summary>
    /// <param name="history">The variable's history.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="schedule">The delay schedule.</param>
    /// <param name="variable">Which variable of the history.</param>
    /// <returns>Whether `Interp_Interpolate` reached it on that frame.</returns>
    /// <remarks>
    /// **From the first listing at or after the latch** (B876 review 5, B1): a latch `ShouldInterpolate` refused arms the
    /// variable without listing the entity, and nothing interpolates — or prunes — it until something lists it. The cycle
    /// (<see cref="IsCycle"/>) is armed by a flip too (<see cref="ArmedAt"/>) and never on a client-side frame
    /// (<see cref="CycleExcludedAt"/>).
    /// </remarks>
    internal bool Listed(InterpolatedHistory history, int frame, InterpolationSchedule schedule, HistoryVariable variable)
    {
        return !(IsCycle(variable) && CycleExcludedAt(frame)) &&
            ArmedAt(history, frame, variable, schedule, listing: true) is { } from && from != Unlisted &&
            SettleFrame(history, from, frame - 1, schedule, variable) is null;
    }

    /// <summary>
    /// Whether a variable is this track's cycle, `m_iv_flCycle` — the only one of <see cref="CycleVariable"/>'s shape, in
    /// <see cref="_animation"/> or an anchored copy of it. Asked of the variable rather than passed, so every walk of the
    /// cycle answers under the cycle's rules and the history's settle memo, keyed without it, never mixes the two.
    /// </summary>
    private static bool IsCycle(HistoryVariable variable) => variable == CycleVariable;

    /// <summary>
    /// The arrival of the last thing that set a variable's `m_bNeedsToInterpolate` at or before a frame: a latch that
    /// changed it (`NoteChanged`, <c>c_baseentity.cpp:2828-2829</c>), or for the cycle an update that changed
    /// `m_bClientSideAnimation` (B891 review 13, Fable F1).
    /// </summary>
    /// <remarks>
    /// **The flip re-arms whatever the value did**: `PostDataUpdate` adds to or removes from the client-side animation list
    /// on a membership change only (<c>c_baseanimating.cpp:4689-4697</c>; both return early otherwise), each calls
    /// `UpdateRelevantInterpolatedVars` (<c>:6326</c>, <c>:6362</c>), and `AddVar` removes and re-adds a variable whose
    /// `EXCLUDE_AUTO_INTERPOLATE` differs with `m_bNeedsToInterpolate = true` (<c>c_baseentity.cpp:6380-6404</c>); the pose
    /// parameters and controllers are already there with the same type and are not re-added. It runs after the update's
    /// latch (`BaseClass::PostDataUpdate`, <c>c_baseanimating.cpp:4686</c>), so the flip is the later of the two.
    /// </remarks>
    /// <remarks>
    /// **And a flip lists nothing** (B891 review 14, Fable): the flip's arming counts from the frame
    /// <see cref="EffectiveArm"/> names — B876's one rule for an `AddVar` arm, the flip's own or a later listing — and
    /// until then the answer is <see cref="Unlisted"/>. A client-side frame answers its latch, which its callers do not
    /// interpolate (<see cref="CycleExcludedAt"/>).
    /// </remarks>
    /// <param name="history">The variable's history.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="variable">Which variable of the history.</param>
    /// <param name="schedule">The delay schedule.</param>
    /// <param name="listing">
    /// True for the frame the arm is first interpolated from: a latch's own `EffectiveArm` too, so the flip's,
    /// already resolved with its carry across a trim, is never resolved a second time without it (the merge
    /// forward's review, item 3).
    /// </param>
    private int? ArmedAt(
        InterpolatedHistory history, int frame, HistoryVariable variable, InterpolationSchedule schedule, bool listing = false)
    {
        int? changed = history.LatestChange(frame, variable.First, variable.Count);

        if (!IsCycle(variable) || ClientSideFlipAtOrBefore(frame) is not { } flip || changed >= flip || CycleExcludedAt(frame))
        {
            return listing && changed is { } latched ? EffectiveArm(null, latched, frame, schedule) : changed;
        }

        return EffectiveArm(_cycleWrites, flip, frame, schedule) ?? Unlisted;
    }

    /// <summary>
    /// <see cref="ArmedAt"/>'s answer for a cycle a flip armed while the entity stayed off the interpolation list through
    /// the frame: no frame since the flip interpolated or pruned it, and it holds its networked value (B891 review 14).
    /// </summary>
    private const int Unlisted = int.MaxValue;

    /// <summary>
    /// The first frame from a re-arming latch through <paramref name="last"/> that settled a variable, or null when it was
    /// still being interpolated after <paramref name="last"/>.
    /// </summary>
    /// <remarks>
    /// A client-side frame never interpolates the cycle (<see cref="CycleExcludedAt"/>, B876 item 12's one owner): a latch
    /// still does (`OnLatchInterpolatedVariables` skips only `EXCLUDE_AUTO_LATCH`, <c>c_baseentity.cpp:2822-2826</c>) — that
    /// is the arrival clause beside every use (B891 review 13, the cavecrew reviewer).
    /// **From the oldest entry kept** (B920 round 1, item 2): a change a trim dropped is answered as before it, but a
    /// frame before the oldest kept arrival brackets nothing, so <see cref="Settles"/> cannot answer yes there; the
    /// scan starts at that arrival rather than walking every dropped frame of the rest again.
    /// </remarks>
    private int? SettleFrame(
        InterpolatedHistory history, int changed, int last, InterpolationSchedule schedule, HistoryVariable variable)
        // Memoized on the history, since a variable that never settles would otherwise be scanned from its last change on
        // every call (B860 merge review).
        => history.SettleFrame(
            schedule,
            variable.First,
            variable.Count,
            changed,
            last,
            (Track: this, History: history, Schedule: schedule, Variable: variable),
            static (frame, state) => state.Track.Settles(state.History, frame, state.Schedule, state.Variable),
            OldestArrival(history.ListAt(int.MinValue)),
            IsOwn(schedule));

    /// <summary>
    /// The oldest arrival a history keeps, or <see cref="int.MinValue"/> when it keeps none: <see cref="SettleFrame"/>'s
    /// first frame worth asking. Asked of the list a frame before a copy's reset brackets, its source's (the B920 port onto
    /// B891's anchored copies): the copy's own first arrival is its reset, and every frame before it is the source's.
    /// </summary>
    private static int OldestArrival(InterpolatedHistory list) => list.Count > 0 ? list.ArrivalAt(0).Received : int.MinValue;

    /// <summary>
    /// Whether a schedule is a prefix of the track's own, which a trim's carry was primed under (B920 round 5).
    /// </summary>
    private bool IsOwn(InterpolationSchedule schedule) => ReferenceEquals(schedule.Family, Interpolation.Family);

    /// <summary>Whether the frame at a tick found nothing more to interpolate (`bNoMoreChanges`) and left the list.</summary>
    /// <remarks>
    /// A copy's frames before its reset bracketed the list the reset cleared, its source's (B891 review 13).
    /// **And a frame whose target lies below every entry its list still held never settles** (B891 review 13, found by
    /// <c>BelowEveryEntry_WithAndWithoutTheListedGate_Agree</c>, seed 100): `GetInterpolationInfo` then reaches neither
    /// `pNoMoreChanges` site (`interpolatedvar.h:816-838`, `:877-882`). The stored history's bracket cannot see that: an
    /// earlier frame's prune removed entries it still brackets with — there, frame 50's cut at 38.67 removed changetimes 8,
    /// 20 and 21, a latch at 59 stamped 36 flushed every later one, and frame 59's target 25 lies below the one entry left,
    /// where the stored bracket (21, 36) read settled. So inside a rise's reach the frame's own floor is asked, as `Motion`
    /// asks it of the frame drawn: <see cref="TargetFor(InterpolatedHistory, double, InterpolationSchedule, HistoryVariable, out int?, out bool, bool)"/>
    /// at the frame, whose prunes are all of earlier frames.
    /// </remarks>
    internal bool Settles(InterpolatedHistory history, int frame, InterpolationSchedule schedule, HistoryVariable variable)
    {
        // **A client-side cycle holds nothing on the list** (the merge forward's review round 2, item 1): it sits past
        // `m_nInterpolatedEntries`, the bound `Interp_Interpolate` loops to and ANDs `bNoMoreChanges` over
        // (`c_baseentity.cpp:861-893`, `:6405-6413`). Every walk asks this, so none reaches `TargetFor` on such a
        // frame.
        if (IsCycle(variable) && CycleExcludedAt(frame))
        {
            return true;
        }

        InterpolatedHistory list = history.ListAt(frame);
        double target = FrameTarget(frame, schedule);

        // **Or the pair alone, when the frame's prunes took the third sample** (B891 review 14, Fable; <see cref="Unpruned"/>).
        if (list.BracketVariable(target, frame, variable.First, variable.Count) is not { } pair ||
            !pair.NoMoreChanges && !list.SettledWithoutOldest(pair, frame, variable.First, variable.Count))
        {
            return false;
        }

        if (InterpolatedHistory.CountingCosts)
        {
            System.Threading.Interlocked.Increment(ref s_settleFloorChecks);
        }

        TargetFor(list, frame, schedule.AsOf(frame - 1), variable, out int? floor, out _, settling: true);

        return !BelowEveryEntry(target, floor) && (pair.NoMoreChanges || !Unpruned(list, pair, floor));
    }

    /// <summary>How many times <see cref="Settles"/> asked a frame's pruned floor, across every track: carried for the cost probe (B891 review 14).</summary>
    internal static long SettleFloorChecks => System.Threading.Interlocked.Read(ref s_settleFloorChecks);

    private static long s_settleFloorChecks;

    /// <summary>
    /// How many times <see cref="LatchCutAbove"/> found a latch cut above a frame's target, across every track: carried
    /// from the code that answered, the control of the B920 measurement (a run that counts none never took the path).
    /// </summary>
    internal static long LatchCutsAbove => System.Threading.Interlocked.Read(ref s_latchCutsAbove);

    private static long s_latchCutsAbove;

    /// <summary>The target of the frame at a whole tick, which started knowing the schedule through the tick before.</summary>
    /// <remarks>On the engine's clock: the frame's <see cref="ClientClock"/> lag is the packets it read (B880 review 10).</remarks>
    internal double FrameTarget(int frame, InterpolationSchedule schedule) =>
        frame - schedule.AsOf(frame - 1).TicksAt(frame) - Clock.LagAt(frame);

    /// <summary>
    /// The furthest any whole frame before this tick aimed: what every earlier frame pruned against (B860), with the
    /// client clock's steps as well as the delay's (B897, B880 review 11).
    /// </summary>
    /// <remarks>
    /// A frame's target is <c>f − delay(f) − lag(f)</c> (<see cref="FrameTarget"/>), which rises with the frame while
    /// neither changes, so the furthest is the last frame of some stretch: the frame before a delay step takes effect
    /// (step from s, first used by s + 1), the frame before a clock change (read at c, used by c), or the last frame.
    /// **It counts frames before the track's birth** (B880 review 12, item 9), which pruned nothing, and that can change no
    /// drawn value — <em>arithmetic</em>, B880 review 13 item 8, which deleted the test that asserted it because no
    /// fixture can make it fail. A pre-birth frame aiming further only opens `TargetFor`'s rise branch. There the held
    /// answer needs a change at or before the rise and a frame that settled it; and the pruned floor comes from listed
    /// frames from birth on, whose targets fall only at a rise after birth. Without one, every such frame aimed no further
    /// than this one, so the floor is at most the cut, below the target, and the plain target is drawn. With one, the
    /// branch would open anyway.
    /// </remarks>
    // ponytail: walks every delay step and clock change on each call. A running maximum per change index, built once in ClientClock, if a profile ever shows it.
    private double MaxFrameTargetBefore(double tick, InterpolationSchedule schedule)
    {
        int last = (int)Math.Ceiling(tick) - 1;
        double most = FrameTarget(last, schedule);

        foreach (int start in schedule.StepStarts)
        {
            if (start < last)
            {
                most = Math.Max(most, FrameTarget(start, schedule));
            }
        }

        for (int? change = Clock.NextChangeAfter(int.MinValue); change is { } at && at <= last; change = Clock.NextChangeAfter(at))
        {
            most = Math.Max(most, FrameTarget(at - 1, schedule));
        }

        return most;
    }

    /// <summary>
    /// The last frame at or before a tick still drawn before a fall of the target: a delay that rose (its step's start,
    /// <see cref="InterpolationSchedule.LastRiseAtOrBefore"/>) or a client clock set back (the frame before the packet that
    /// set it), B897.
    /// </summary>
    // ponytail: walks every clock change on each call; a precomputed rise list in
    // ClientClock if a profile ever shows it.
    private int? LastRiseAtOrBefore(double tick, InterpolationSchedule schedule)
    {
        int? rise = schedule.LastRiseAtOrBefore(tick);

        for (int? change = Clock.NextChangeAfter(int.MinValue); change is { } at && at <= tick; change = Clock.NextChangeAfter(at))
        {
            // Against the frame before, which carries the lag a signon left (`ClientClock.Note`) and any pause's frames
            // since (`ClientClock.Pause`, B880 review 12b item 3). A slam moves the lag past the drift limit, so the pause's
            // one tick a frame never turns its sign. **The frame drawn before the fall is the last interpolated one**
            // (B880 review 13, item 6): a slam inside a server pause falls after the frame before the pause, as paused
            // frames prune and settle nothing.
            if (Clock.LagAt(at) > Clock.LagAt(at - 1) && Clock.LastUnpausedAtOrBefore(at - 1) is int before &&
                (rise is not { } so || before > so))
            {
                rise = before;
            }
        }

        return rise;
    }

    /// <summary>
    /// Whether a frame after <paramref name="settled"/> and through <paramref name="now"/> re-armed every variable: the
    /// entity on the interpolation list with curtime below the curtime of the last frame it was on it (B897).
    /// </summary>
    /// <remarks>
    /// `C_BaseEntity::Interp_Interpolate` (<c>c_baseentity.cpp:861-873</c>): <c>if ( currentTime &lt;
    /// map-&gt;m_lastInterpolationTime )</c> sets every entry's `m_bNeedsToInterpolate`, then stores `currentTime`. It runs
    /// only for an entity on `g_InterpolationList`, so `m_lastInterpolationTime` is the curtime of the last listed frame.
    /// A frame's curtime is <c>f − lag(f)</c> in ticks (<see cref="ClientClock"/>), which falls only where the clock
    /// changes, so only frames from each change on are asked: the first listed one, against the last listed before it.
    /// </remarks>
    /// <returns>The first frame that re-armed it, or null.</returns>
    // ponytail: `Listed` does not see a re-arm itself, so frames a re-armed variable stays listed for are not counted as
    // the entity's last listed frame; exact only while a back-step's re-arm settles before the entity's next listed frame.
    private int? ReArmFrameAfter(int settled, int now, InterpolationSchedule schedule)
    {
        for (int? change = Clock.NextChangeAfter(settled); change is { } at && at <= now;)
        {
            if (NextEntityListedFrame(at, now, schedule) is not { } frame || frame > now)
            {
                return null;
            }

            if (LastEntityListedFrameBefore(frame, schedule) is { } previous &&
                frame - Clock.LagAt(frame) < previous - Clock.LagAt(previous))
            {
                return frame;
            }

            change = Clock.NextChangeAfter(frame);
        }

        return null;
    }

    /// <summary>
    /// Whether a variable that settled is held at a frame: every re-arm since settled again before it, and the last
    /// settle saw no re-arm after it (B880 review 13, item 5, Gemini: a re-arm, a re-settle, then a back-step with the
    /// entity off the list holds it).
    /// </summary>
    /// <remarks>
    /// Each re-settle is the first frame from the re-arm whose target passes the newest entry (`bNoMoreChanges`), the
    /// scan <see cref="SettleFrame"/> makes from a change, so it is memoized and a trim carries it (B920 round 5,
    /// item 2): a re-arm inside the dropped span would otherwise be scanned against a history missing the entries it
    /// settled on.
    /// </remarks>
    private bool HeldThrough(
        InterpolatedHistory history, int settled, int now, InterpolationSchedule schedule, HistoryVariable variable) =>
        HeldChain(history, settled, now, schedule, variable).Held is not null;

    /// <summary>
    /// <see cref="HeldThrough"/>'s walk: the last re-arm after <paramref name="settled"/> through
    /// <paramref name="now"/>, or null for none, and the frame it settled again at, or null while still interpolated.
    /// Under the track's own schedule it starts from the re-arm a trim carried (<see cref="_heldCarries"/>).
    /// </summary>
    private (int? Rearm, int? Held) HeldChain(
        InterpolatedHistory history, int settled, int now, InterpolationSchedule schedule, HistoryVariable variable)
    {
        int? rearm = null;
        int? held = settled;

        if (IsOwn(schedule) && _heldCarries is { } carries &&
            carries.TryGetValue((HistorySlot(history), variable, settled), out int carried))
        {
            rearm = carried;
            held = SettleFrame(history, carried, now, schedule, variable);
        }

        while (held is { } at && ReArmFrameAfter(at, now, schedule) is { } next)
        {
            rearm = next;
            held = SettleFrame(history, next, now, schedule, variable);
        }

        return (rearm, held);
    }

    /// <summary>Every engine variable of the track's var map, with the history holding it; built once.</summary>
    /// <remarks>
    /// The controllers too (round 5, item 4): `AddBaseAnimatingInterpolatedVars` adds `m_iv_flEncodedController` with
    /// the pose parameters and the cycle (<c>c_baseanimating.cpp:887-897</c>), whatever the model declares.
    /// </remarks>
    private (InterpolatedHistory History, HistoryVariable Variable)[] VarMap => _varMap ??=
    [
        (_simulation, OriginVariable),
        (_simulation, AnglesVariable),
        (_animation, CycleVariable),
        (_poseParameters, WholeVariable),
        (_controllers, WholeVariable),
    ];

    private (InterpolatedHistory History, HistoryVariable Variable)[]? _varMap;

    /// <summary>
    /// Whether a server pause took the entity off the interpolation list and no latch has put it back by a moment: it is
    /// drawn at its last received values until then (B880 review 14, item 4).
    /// </summary>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>True when a pause has ended at or before it and nothing of the entity arrived from that frame on.</returns>
    /// <remarks>
    /// A paused frame's `BaseInterpolatePart1` calls `MoveToLastReceivedPosition` and answers `INTERPOLATE_STOP` with
    /// `bNoMoreChanges` 1 (<c>c_baseentity.cpp:2841-2849</c>), so `Interpolate` calls `RemoveFromInterpolationList`
    /// (<c>:2927</c>; `C_BaseAnimating::Interpolate`, <c>c_baseanimating.cpp:4476-4479</c>); only
    /// `OnLatchInterpolatedVariables` adds it again (<c>:2832-2834</c>). A latch inside the pause is undone by the next
    /// paused frame, so only one from the frame that read the unpause on counts. **The viewer's own pause does the same**
    /// (B880 review 15, item 7): `IsPaused` (<c>0x1800a47c0</c>) is true under `demo_pause` too, so `s_bInterpolate` is
    /// cleared then as well, and the frame the viewer resumed on is a pause's end like the server's.
    /// </remarks>
    /// <param name="viewerResumedAt">The frame the viewer last resumed playing on, or null.</param>
    public bool OffTheListAfterAPause(double tick, int? viewerResumedAt = null)
    {
        int frame = (int)Math.Floor(tick);

        // Only a latch `ShouldInterpolate` let list it puts it back (B920 round 16, seed 1085): a PVS entry's latch after
        // the pause refuses, and the timeline blended from it where the engine drew the update's members. **The per-frame
        // client-side latch too** (B920 lead's review, item 10): `UpdateClientSideAnimations` runs on a paused frame as on
        // any (`cdll_client_int.cpp:2189`, `c_baseanimating.cpp:5137-5145`), so the last paused frame lists it for the next.
        return Clock.LastPauseEndAtOrBefore(frame, viewerResumedAt) is { } end &&
            (LastListingFrameAtOrBefore(frame) is not { } listed || listed < end);
    }

    /// <summary>
    /// The last frame that interpolated an entity a pause has taken off the list (B876 review 5, B2): the frame before the
    /// pause's first paused one; null when <see cref="OffTheListAfterAPause"/> does not hold.
    /// </summary>
    /// <remarks>
    /// A paused frame's `BaseInterpolatePart1` moves only the origin and angles (`MoveToLastReceivedPosition`) before
    /// `INTERPOLATE_STOP` (<c>c_baseentity.cpp:2841-2849</c>), so every other interpolated member keeps what that frame set
    /// until a latch lists the entity again. *Ceiling*: the viewer's own pause is taken as held from its whole tick.
    /// **Null after an update on a paused frame** (B876 review 6, R5): its `PreDataUpdate` restored every member to the last
    /// networked value and the update unpacked over it (`Interp_RestoreToLastNetworked`, <c>c_baseentity.cpp:2164-2167</c>),
    /// so the members are the wire's — the stated pose.
    /// </remarks>
    internal int? LastInterpolatedBeforeAPause(double tick, int? viewerResumedAt)
    {
        if (!OffTheListAfterAPause(tick, viewerResumedAt) || Clock.LastPauseEndAtOrBefore((int)Math.Floor(tick), viewerResumedAt) is not { } end)
        {
            return null;
        }

        // An update after the pause that no listing took (a PVS entry's refused latch, round 16) restored the members too.
        return LastInterpolatedBy(end - 1, (int)Math.Floor(tick));
    }

    /// <summary>
    /// The last frame that interpolated an entity, asked on a frame a server pause holds (B920 round 14): the members
    /// that frame set are drawn through the pause, as after it (<see cref="LastInterpolatedBeforeAPause"/>).
    /// </summary>
    /// <remarks>
    /// `IsPaused` clears `s_bInterpolate` (<c>c_baseentity.cpp:3226</c>), so `BaseInterpolatePart1` moves only the
    /// origin and angles (`MoveToLastReceivedPosition`, <c>:2845-2849</c>) and the cycle, controllers, pose parameters and
    /// layers keep what the last interpolated frame wrote. B399 drew the whole stated pose there. Null after an update
    /// inside the pause, as there.
    /// </remarks>
    internal int? LastInterpolatedInAPause(double tick) =>
        LastInterpolatedBy((int)Math.Floor(tick), (int)Math.Floor(tick));

    /// <summary>
    /// The last unpaused frame at or before <paramref name="paused"/>, or null when an update arrived after it by
    /// <paramref name="now"/>.
    /// </summary>
    private int? LastInterpolatedBy(int paused, int now)
    {
        int last = Clock.LastUnpausedAtOrBefore(paused);

        // **An unpaused frame an earlier pause had taken the entity off the list for interpolated nothing** (B920 round
        // 16, item 3, Fable): with no listing latch between two pauses, the members are the frame before the first's.
        while (OffTheListAfterAPause(last) && Clock.LastPauseEndAtOrBefore(last) is { } end)
        {
            last = Clock.LastUnpausedAtOrBefore(end - 1);
        }

        foreach ((InterpolatedHistory history, HistoryVariable _) in VarMap)
        {
            if (history.LatestArrival(now) is { } arrived && arrived > last)
            {
                return null;
            }
        }

        return last;
    }

    /// <summary>
    /// <paramref name="stated"/> with the animation members the newest update left live (B920 round 16, item 2): what an
    /// entity draws when no frame interpolates it after that update — off the list on a paused frame, or after a pause
    /// with no latch that listed it since.
    /// </summary>
    /// <remarks>
    /// `PreDataUpdate` restores every member to its last networked value and the unpack writes what it carried
    /// (`Interp_RestoreToLastNetworked`, <c>c_baseentity.cpp:2164-2167</c>), so the members are the live values
    /// (<see cref="LiveValue"/>), not the wire's: **the controllers stay at the encoded zero `OnNewModel` wrote**
    /// (`SetBoneController( i, 0.0 )`, <c>c_baseanimating.cpp:1148</c>, encoded by `Studio_SetController`,
    /// <c>bone_setup.cpp:5030-5032</c>) until the wire changes them. A client-side cycle is the client's own.
    /// </remarks>
    internal ScenePose WithLiveMembers(in ScenePose stated, double tick)
    {
        int now = (int)Math.Floor(tick);

        return stated with
        {
            Cycle = CycleExcludedAt(tick) || _animation.NewestReceivedBy(now) < 0
                ? stated.Cycle
                : LiveValues(_animation, _cycleWrites, now)[CycleVariable.First],
            PoseParameters = stated.PoseParameters.Count == 0 || _poseParameters.NewestReceivedBy(now) < 0
                ? stated.PoseParameters
                : _drawnPose.Merge(
                    now, LiveValues(_poseParameters, _poseWrites, now), _poseParameters.Width, stated.PoseParameters),
            BoneControllers = _declaredControllers is 0 || stated.BoneControllers.Count == 0 ||
                _controllers.NewestReceivedBy(now) < 0
                ? stated.BoneControllers
                : _drawnControllers.Merge(
                    now, LiveValues(_controllers, _controllerWrites, now), _controllers.Width, stated.BoneControllers),
        };
    }

    /// <summary>
    /// <paramref name="stated"/> with the interpolated animation members <paramref name="interpolated"/> left (B2): a
    /// client-side cycle is the client's own, which `FrameAdvance` runs every frame, so it stays.
    /// </summary>
    internal ScenePose WithMembersOf(in ScenePose stated, in ScenePose interpolated, double tick) => stated with
    {
        Cycle = CycleExcludedAt(tick) ? stated.Cycle : interpolated.Cycle,
        PoseParameters = interpolated.PoseParameters,
        Layers = interpolated.Layers,
        LayerElements = interpolated.LayerElements,
        BoneControllers = interpolated.BoneControllers,
    };

    /// <summary>
    /// Whether the previous frame's client-side animation latch put the entity on the interpolation list for this one
    /// (B891 merge forward, review round 5).
    /// </summary>
    /// <remarks>
    /// `UpdateClientSideAnimations` runs after `InterpolateServerEntities` each frame (<c>cdll_client_int.cpp:2156</c>,
    /// <c>:2189</c>) and, for an entity with `m_bClientSideAnimation` and `GetSequence() != -1`, latches the
    /// animation variables (<c>c_baseanimating.cpp:5137-5143</c>); `OnLatchInterpolatedVariables` then adds the entity
    /// to the list under `ShouldInterpolate()` (<c>c_baseentity.cpp:2832-2835</c>, round 6, item 2), whatever
    /// `NoteChanged` answered, and the next frame's `Interp_Interpolate` stores its curtime (<c>:873</c>).
    /// `UpdateClientSideAnimations` skips an entry whose list flags lack `FCLIENTANIM_SEQUENCE_CYCLE`
    /// (<c>c_baseanimating.cpp:6376-6377</c>): a `C_DynamicProp` with no cycle rate (round 6, the HIGH;
    /// <see cref="HasDynamicPropFlags"/>).
    /// </remarks>
    private bool ListedByClientSideLatch(int frame) =>
        CycleExcludedAt(frame - 1) && StatedAt(frame - 1) is { Sequence: not -1 } stated && AnimatesPerFrame(stated, frame - 1) &&
        (ShouldInterpolateAfterFrameAt is { } settled
            ? settled(frame - 1)
            : ShouldInterpolateAt?.Invoke(frame - 1, null) ?? true);

    /// <summary>
    /// Whether the classes' `ComputeClientSideAnimationFlags` is `C_DynamicProp`'s (<c>c_props.cpp:104-117</c>):
    /// `C_BasePropDoor` inherits it (<c>:121</c>), and so does the choreo vehicle.
    /// </summary>
    /// <param name="className">The networked class.</param>
    /// <returns>True for those classes; every other `C_BaseAnimating` always has the flag (<c>c_baseanimating.cpp:5129-5132</c>).</returns>
    public static bool HasDynamicPropFlags(string className) =>
        className is "CDynamicProp" or "CBasePropDoor" or "CPropVehicleChoreoGeneric";

    /// <summary>Whether the list flags hold `FCLIENTANIM_SEQUENCE_CYCLE` for a pose; true when the model cannot say.</summary>
    // ponytail: on the stated sequence and pose parameters; the engine reads the live ones as of the last
    // `ClientSideAnimationChanged` (`EntityModelSet.LatchesEveryFrame` does), which differs only where the client's
    // own pose differs from the wire's.
    private bool AnimatesPerFrame(ScenePose stated, int frame) =>
        !HasDynamicPropFlags(ClassName) || BuiltAt(frame).CycleRate is not { } rate ||
        DiffersFrom(rate(stated.Sequence, stated.PoseParameters), 0f);

    /// <summary>
    /// Whether a latch put the entity on the interpolation list for the frame at a tick (round 6, item 3): an arrival
    /// that listed, or the frame before's client-side latch. The one owner every "listed" reader composes.
    /// </summary>
    private bool ListingAt(int frame) => ListedAt(frame) || ListedByClientSideLatch(frame);

    /// <summary>
    /// Marks the track finished (<see cref="DemoTimeline"/>, once built and bound): from now on
    /// <see cref="LastListingFrameAtOrBefore"/> reads the per-frame latch's listings from <see cref="ListingRuns"/>,
    /// classified once, rather than walking back to the last arrival listing at every call.
    /// </summary>
    /// <remarks>Sealing again starts the classification and the listed answers over, for a rule bound late.</remarks>
    internal void SealListingWalk()
    {
        _listingRuns = new ListingRuns();
        ForgetListedAnswers();
    }

    /// <summary>
    /// The per-frame latch's listings of a sealed track, made as far as asked; null until sealed. Set once, before the
    /// timeline is handed out, so the plain write is published with it; nothing adds to a track after that (the
    /// builder's lease refuses a snapshot, resume or trim, D217), and a mutation after sealing would leave these stale.
    /// </summary>
    private ListingRuns? _listingRuns;

    /// <summary>
    /// The frames the per-frame client-side latch listed the entity for, as runs of frames that answer alike,
    /// classified forward through <see cref="Next"/> (B891 merge blocker, 2026-12-06). Locked on itself: samplers
    /// share a track.
    /// </summary>
    private sealed class ListingRuns
    {
        /// <summary>Each run of listed frames, first to last, in order.</summary>
        public List<(int From, int Through)> Listed { get; } = [];

        /// <summary>The first frame not yet classified.</summary>
        public int Next { get; set; } = int.MinValue + 1;
    }

    /// <summary>The last frame at or before a tick a latch listed the entity for, or null.</summary>
    /// <remarks>
    /// **Sealed, the per-frame latch's listings come from <see cref="ListingRuns"/>** (B891 merge blocker, 2026-12-06):
    /// unsealed, the walk below steps back to the last arrival listing a stretch at a time, and on f12 every frame
    /// asked it of thousands of earlier frames, 4 to 8 s a frame
    /// (<c>docs/measurements/2026-12-06-b891-advance-regression.md</c>).
    /// Both read the same stretches: the latest of the last arrival listing and the last latch listing.
    /// </remarks>
    private int? LastListingFrameAtOrBefore(int frame)
    {
        int? arrival = LastListingAtOrBefore(frame);

        if (_listingRuns is { } runs)
        {
            return LatchListingAtOrBefore(runs, frame) is { } latched && (arrival is not { } listed || latched > listed)
                ? latched
                : arrival;
        }

        int floor = arrival ?? int.MinValue + 1;
        int at = frame;

        // Jumps over a stretch whose own state holds: client-side, by the last change of the stated pose, facts or life.
        while (at > floor)
        {
            if (CycleExcludedAt(at - 1))
            {
                if (ListedByClientSideLatch(at))
                {
                    return at;
                }

                // The latch ending a frame reads the state that frame's updates left, so every frame after a change
                // answers alike as this one. The frame numbered as the change's tick reads the tick before the change
                // (its latch ended the tick before), so it is the next asked.
                at = Math.Max(ListingStateSetAt(at - 1), floor);
            }
            else if (_facts.SetAt(at - 1) is { } since && since > floor)
            {
                at = since;
            }
            else
            {
                break;
            }
        }

        return arrival;
    }

    /// <summary>
    /// Classifies a sealed track's listings this many frames further, at least one stretch, so no later ask classifies
    /// them (B932): lazily, the first jump far ahead classified every track on the window thread. In chunks because the
    /// caller holds the sampling lock, and one z1800 track whole held a frame 1.9 s (B933).
    /// </summary>
    /// <param name="frames">How many frames past the first unclassified one to classify through.</param>
    /// <returns>Whether the track is classified to the end, or unsealed, which has nothing to classify.</returns>
    internal bool ClassifyListingsFor(int frames)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frames);

        if (_listingRuns is not { } runs)
        {
            return true;
        }

        lock (runs)
        {
            ClassifyListingsThrough(runs, (int)Math.Min((long)runs.Next + frames - 1, int.MaxValue));
            return runs.Next == int.MaxValue;
        }
    }

    /// <summary>The first frame a sealed track's listings are not classified for; <c>int.MaxValue</c> for an unsealed track.</summary>
    internal int ListingsUnclassifiedFrom
    {
        get
        {
            if (_listingRuns is not { } runs)
            {
                return int.MaxValue;
            }

            lock (runs)
            {
                return runs.Next;
            }
        }
    }

    /// <summary>Whether a sealed track's listings are classified to the end, as <see cref="ClassifyListingsFor"/> leaves them once it returns true.</summary>
    internal bool ListingsClassified
    {
        get
        {
            if (_listingRuns is not { } runs)
            {
                return false;
            }

            lock (runs)
            {
                return runs.Next == int.MaxValue;
            }
        }
    }

    /// <summary>The last frame at or before this one the per-frame latch listed a sealed track for, or null.</summary>
    private int? LatchListingAtOrBefore(ListingRuns runs, int frame)
    {
        lock (runs)
        {
            ClassifyListingsThrough(runs, frame);
            List<(int From, int Through)> listed = runs.Listed;
            int low = 0;
            int high = listed.Count - 1;
            int? found = null;

            while (low <= high)
            {
                int middle = (low + high) >>> 1;

                if (listed[middle].From <= frame)
                {
                    found = Math.Min(listed[middle].Through, frame);
                    low = middle + 1;
                }
                else
                {
                    high = middle - 1;
                }
            }

            return found;
        }
    }

    /// <summary>
    /// The first frame after a tick and before <paramref name="last"/> the per-frame latch listed a sealed track for,
    /// else <paramref name="last"/>.
    /// </summary>
    private int LatchListingAfter(ListingRuns runs, int tick, int last)
    {
        lock (runs)
        {
            ClassifyListingsThrough(runs, last - 1);
            List<(int From, int Through)> listed = runs.Listed;
            int low = 0;
            int high = listed.Count - 1;
            int found = last;

            while (low <= high)
            {
                int middle = (low + high) >>> 1;

                if (listed[middle].Through > tick)
                {
                    found = Math.Min(Math.Max(listed[middle].From, tick + 1), last);
                    high = middle - 1;
                }
                else
                {
                    low = middle + 1;
                }
            }

            return found;
        }
    }

    /// <summary>
    /// Classifies frames forward through <paramref name="through"/>, a stretch at a time: the same stretches the
    /// unsealed walk steps back over, so every frame in one answers as its first. Client-side, a stretch runs to the
    /// next change of the state the latch reads (<see cref="ListingStateChangesAfter"/>); otherwise, to the next change
    /// of the facts, and nothing in it is listed (<see cref="ListedByClientSideLatch"/> needs
    /// `m_bClientSideAnimation`).
    /// </summary>
    private void ClassifyListingsThrough(ListingRuns runs, int through)
    {
        int at = runs.Next;

        // `int.MaxValue` is "classified to the end": a stretch never ends, so nothing past it is asked again (round 26,
        // Fable: asked through `int.MaxValue`, the loop re-entered and appended the last run twice; without this check
        // it would now never leave).
        while (at <= through && at != int.MaxValue)
        {
            bool clientSide = CycleExcludedAt(at - 1);
            bool listed = clientSide && ListedByClientSideLatch(at);
            double changes = _facts.ChangesAfter(at - 1);
            int factsEnd = double.IsPositiveInfinity(changes) ? int.MaxValue : (int)Math.Ceiling(changes);

            // The frame numbered as the change's tick still reads the tick before it, so it ends the stretch.
            int end = clientSide ? ListingStateChangesAfter(at - 1) ?? int.MaxValue : factsEnd;

            // Both answer a change after `at - 1`, so never before `at`; a failure here is a defect in them, not a run
            // to record (round 27, Gemini, GLM, Sonnet: the step guard below alone would hide it).
            System.Diagnostics.Debug.Assert(end >= at, $"a stretch from {at} ends at {end}");

            // Past the assert, a stretch is at least its first frame: no inverted run is stored, no run shrinks, and
            // the walk never steps backward (round 27, Fable).
            end = Math.Max(end, at);

            // Adjacent listed stretches are one run, so the searches stay over as few as the latch's answer changes.
            if (listed && runs.Listed.Count > 0 && runs.Listed[^1].Through == at - 1)
            {
                runs.Listed[^1] = (runs.Listed[^1].From, end);
            }
            else if (listed)
            {
                runs.Listed.Add((at, end));
            }

            at = end == int.MaxValue ? int.MaxValue : end + 1;
        }

        runs.Next = at;
    }

    /// <summary>
    /// The last tick at or before this one the per-frame latch's answer can have changed at: the entity's own state, or
    /// a move child's, which `ShouldInterpolate()` walks (<c>c_baseentity.cpp:3029-3053</c>; round 7).
    /// </summary>
    private int ListingStateSetAt(int tick) =>
        Math.Max(OwnStateSetAt(tick), MoveChildrenStateSetAt?.Invoke(tick) ?? int.MinValue);

    /// <summary>The first tick after this one the per-frame latch's answer can change at, or null.</summary>
    private int? ListingStateChangesAfter(int tick) =>
        (OwnStateChangesAfter(tick), MoveChildrenStateChangesAfter?.Invoke(tick)) switch
        {
            ({ } own, { } children) => Math.Min(own, children),
            (int own, null) => own,
            (null, int children) => children,
            _ => null,
        };

    /// <summary>The last tick at or before a tick any move child's state was set at; bound by the timeline.</summary>
    internal Func<int, int>? MoveChildrenStateSetAt { get; set; }

    /// <summary>The first tick after a tick any move child's state changes at, or null; bound by the timeline.</summary>
    internal Func<int, int?>? MoveChildrenStateChangesAfter { get; set; }

    /// <summary>
    /// The tick the entity's own stated pose, facts and life at a tick were all set at: a per-frame latch asked at any
    /// later tick through this one answers the same, its move children aside.
    /// </summary>
    internal int OwnStateSetAt(int tick)
    {
        int since = _facts.SetAt(tick) ?? int.MinValue;

        if (_keyframes.Count > _keyframes.Dropped && _keyframes.TickAt(KeyframeAtOrBefore(tick)) is int keyframe &&
            keyframe <= tick)
        {
            since = Math.Max(since, keyframe);
        }

        return tick >= _endTick ? Math.Max(since, _endTick) : since;
    }

    /// <summary>
    /// The lowest and highest tick <see cref="OwnStateChangesAfter"/> reads: below the first it answers one constant, and at
    /// or past the last it answers null (B933 round 8, `TrackSlots`' index). The keyframes' raw stamps may regress, so
    /// both are the extremes of every held stamp, not its ends: a search answers the first held keyframe below every
    /// stamp and the last above every stamp. <see cref="int.MaxValue"/> for the last while the entity never ended.
    /// </summary>
    internal (int First, int Last) OwnStateSpan()
    {
        int first = _endTick;
        int last = _endTick;
        IReadOnlyList<int> facts = _facts.Ticks;

        if (facts.Count > 0)
        {
            first = Math.Min(first, facts[0]);
            last = Math.Max(last, facts[^1]);
        }

        for (int index = _keyframes.Dropped; index < _keyframes.Count; index++)
        {
            int stamp = _keyframes.TickAt(index);
            first = Math.Min(first, stamp);
            last = Math.Max(last, stamp);
        }

        return (first, last);
    }

    /// <summary>The first tick after this one the entity's own stated pose, facts or life change at, or null.</summary>
    internal int? OwnStateChangesAfter(int tick)
    {
        double next = _facts.ChangesAfter(tick);

        if (_keyframes.Count > _keyframes.Dropped)
        {
            int index = KeyframeAtOrBefore(tick);
            index = _keyframes.TickAt(index) <= tick ? index + 1 : index;

            if (index < _keyframes.Count)
            {
                next = Math.Min(next, _keyframes.TickAt(index));
            }
        }

        if (_endTick > tick)
        {
            next = Math.Min(next, _endTick);
        }

        // Rounded up: a change between ticks is first held by the tick after it, and a truncated answer at or before
        // the asked tick would hand the forward walk the frame it is on.
        return double.IsPositiveInfinity(next) ? null : (int)Math.Ceiling(next);
    }

    /// <summary>The first frame after a tick and through another a latch listed the entity for, or null.</summary>
    internal int? NextListingFrameAfter(int tick, int through)
    {
        // `through + 1` below means "none"; no frame is `int.MaxValue`, so it must not wrap (lead's review).
        through = Math.Min(through, int.MaxValue - 1);
        int last = NextListingAfter(tick) is { } arrival && arrival <= through ? arrival : through + 1;

        // Sealed, from the classified runs (B891 merge blocker): the first listed frame after the tick, before `last`.
        if (_listingRuns is { } runs)
        {
            int first = LatchListingAfter(runs, tick, last);

            return first <= through ? first : null;
        }

        int at = tick + 1;

        while (at < last)
        {
            if (CycleExcludedAt(at - 1))
            {
                if (ListedByClientSideLatch(at))
                {
                    return at;
                }

                // The latch ending a frame reads the state that frame's updates left: the frame after the next change
                // is the first that can answer otherwise.
                at = ListingStateChangesAfter(at - 1) is { } next && next < last - 1 ? next + 1 : last;
            }
            else if (_facts.ChangesAfter(at - 1) is double changes && changes < last)
            {
                // A change between ticks is first read by the latch ending the tick after it.
                at = (int)Math.Ceiling(changes) + 1;
            }
            else
            {
                break;
            }
        }

        return last <= through ? last : null;
    }

    /// <summary>The first frame from a tick on the entity is on the interpolation list: a latch, or a variable still listed.</summary>
    private int? NextEntityListedFrame(int from, int through, InterpolationSchedule schedule)
    {
        // **A latch lists the entity only where `ShouldInterpolate` let it** (B920 round 16, the oracle's refused
        // frames): a creation's latch runs before `ValidateModelIndex` and a PVS entry's before `UpdateVisibility`
        // (`c_baseentity.cpp:2583-2609`), so both refuse, and the frames after one are not listed until a latch that
        // `AddToInterpolationList` takes. Counted as listed, a refused PVS entry after a back-step re-armed every variable
        // four frames early (seed 11, frames 96-99). An arrival's latch, or the per-frame client-side one (round 6, item 3).
        if (ListingAt(from))
        {
            return from;
        }

        foreach ((InterpolatedHistory history, HistoryVariable variable) in VarMap)
        {
            if (Listed(history, from, schedule, variable))
            {
                return from;
            }
        }

        // Nothing listed at `from` stays off the list until a latch adds it (`OnLatchInterpolatedVariables`): an
        // arrival's that listed, or a client-side one, which a flip-on update without a new animation time starts with no
        // arrival (round 6, item 5).
        return NextListingFrameAfter(from, through);
    }

    /// <summary>The last frame before a tick the entity was on the list: its last latch or a variable's settle frame.</summary>
    /// <remarks>
    /// **No stop at a recreation is needed** (B880 review 13, item 5, Sonnet; <em>arithmetic</em>). A full packet's new
    /// object starts `m_lastInterpolationTime` at 0, so an earlier generation's frames cannot re-arm it. But the creating
    /// frame is a latch, so for any later frame the last listed one is in the new generation; only the creating frame
    /// itself could be judged against the old one, and there every history was just reset (`ResetLatched`) with its
    /// change at that frame, after any rise, so `TargetFor`'s held branch, the only reader of a re-arm, is not taken.
    /// </remarks>
    internal int? LastEntityListedFrameBefore(int frame, InterpolationSchedule schedule)
    {
        // A latch lists only under `ShouldInterpolate()` (round 5, item 3; <c>c_baseentity.cpp:2832-2835</c>); the last
        // per-frame latch counts however far back its client-side stretch ended (round 6, item 4).
        int? last = LastListingFrameAtOrBefore(frame - 1);

        // Nothing settles after the frame before (round 6, item 7).
        if (last == frame - 1)
        {
            return last;
        }

        foreach ((InterpolatedHistory history, HistoryVariable variable) in VarMap)
        {
            // From the arm `Listed` names (round 5, item 3): a flip's re-add arms the cycle whatever its value did,
            // and a refused latch's arm counts from the next listing.
            if (ArmedAt(history, frame - 1, variable, schedule, listing: true) is { } from && from != Unlisted)
            {
                // Listed from its latch through the frame that settled it, which ran `Interp_Interpolate` too.
                int through = SettleFrame(history, from, frame - 1, schedule, variable) ?? frame - 1;

                if (last is not { } so || through > so)
                {
                    last = through;
                }
            }
        }

        return last;
    }

    /// <summary>The pose to draw at a moment, interpolated between keyframes.</summary>
    /// <param name="tick">The moment, which may fall between ticks.</param>
    /// <returns>The pose, or <c>null</c> when the entity did not exist then.</returns>
    /// <remarks>
    /// **Parity with the client, which never draws a stored value directly.** Valve's
    /// <c>CInterpolatedVar</c> keeps a history of value-and-changetime entries and calls
    /// <c>Interpolate()</c> for the moment being rendered. Snapping to the last keyframe instead
    /// makes a rocket jump between updates rather than fly — worst on a 33-tick server, where the
    /// updates are twice as far apart.
    ///
    /// **Three quantities, three rules, all Valve's:**
    ///
    /// - Position and scale interpolate linearly.
    /// - Angles interpolate through <em>quaternions</em>, not per component:
    ///   <c>Lerp&lt;QAngle&gt;</c> in <c>mathlib.h</c> converts both to quaternions and slerps.
    ///   That is also what makes 350° to 10° a twenty-degree turn rather than a 340° one.
    /// - The animation cycle uses <c>LoopingLerp</c> from <c>lerp_functions.h</c>: a gap of half a
    ///   cycle or more means the animation wrapped past 1.0, so the lower value is raised by one
    ///   before interpolating and the fractional part taken. Without it a looping model rewinds
    ///   through its whole animation at every loop point.
    ///
    /// **Hermite is deliberately not implemented.** The engine's default is
    /// <c>Lerp_Hermite</c>, which needs three points and the tuning that goes with it; Valve
    /// itself falls back to linear for angles ("Can't do hermite with QAngles, get
    /// discontinuities") and exposes <c>INTERPOLATE_LINEAR_ONLY</c> for the rest. Linear is
    /// therefore a shape the engine also produces, rather than an invention. Recorded as an open
    /// gap rather than quietly called parity.
    ///
    /// Nothing is extrapolated. Before the first keyframe there is nothing, and after the last
    /// the pose holds — a rocket that flew on forever after its final update would be a plausible
    /// trajectory that no part of the demo ever stated.
    ///
    /// **The interpolation is CAUSAL, and getting that wrong put doors through the floor.** A client
    /// draws <c>targettime = now - interp</c> and can only interpolate between entries it has already
    /// received; an update that has not arrived cannot pull anything toward it. This reader holds the
    /// whole demo, so without the delay it could see a keyframe seconds in the future and slide
    /// toward it the entire time — a shutter drifting open on its own for ten seconds, and sinking
    /// below its own frame on the way back (B94). Two rules restore it:
    ///
    /// - the pose is sampled <see cref="Interpolation"/>'s delay behind the requested tick, which
    ///   is what <c>cl_interp</c> does;
    /// - a keyframe later than the requested tick is not used, because it has not arrived yet.
    ///
    /// Together those turn a long gap into exactly what a client shows: the old pose held, then the
    /// movement rendered over the interpolation window once the update lands.
    /// </remarks>
    public ScenePose? At(double tick) => At(tick, Interpolation.AsOf(UnannouncedRead(tick)));

    /// <summary>
    /// What a frame drawing <paramref name="tick"/> had read when it started, when no frame start says (B860 reviews 12,
    /// 13): the last whole tick below it. A frame at a whole tick follows the one a tick before; a frame between ticks
    /// follows one at or after the tick below it, which had read that tick's packets.
    /// </summary>
    /// <remarks>
    /// **Wrong for the first frame past each tick, at any frame rate** (*interpolated*; reviews 14 and 15, Fable, Sonnet):
    /// that frame follows one below the tick, so a frame at 50.2 after one at 49.9 had read only 49, where this says 50 —
    /// one unannounced fractional sample in N at N frames a tick, and every one at or below the tick rate. Which frame is
    /// first past a tick is not knowable without the previous frame, which is what the presenter's frame start carries; it
    /// announces its frames and never reaches this, only readers that name no frame do.
    /// </remarks>
    /// <param name="tick">The moment drawn.</param>
    /// <returns>The tick read through.</returns>
    public static double UnannouncedRead(double tick) => Math.Ceiling(tick) - 1d;

    /// <summary><see cref="At(double)"/> under the delay schedule a frame knows (B860).</summary>
    /// <param name="tick">The moment, which may fall between ticks.</param>
    /// <param name="schedule">The schedule as the frame's <c>FRAME_START</c> left it (<see cref="InterpolationSchedule.AsOf"/>).</param>
    /// <returns>As <see cref="At(double)"/>.</returns>
    internal ScenePose? At(double tick, InterpolationSchedule schedule) => At(tick, schedule, null);

    /// <summary>
    /// <see cref="At(double, InterpolationSchedule)"/> as one view sees it: the cycle history reset at the newest update a
    /// bone setup did not see whose parity differs from the setup's (B878).
    /// </summary>
    /// <param name="tick">The moment.</param>
    /// <param name="schedule">The schedule.</param>
    /// <param name="setup">What the view last knew of this track's setup; null for no view (every update seen).</param>
    /// <returns>The pose.</returns>
    internal ScenePose? At(double tick, InterpolationSchedule schedule, BoneSetup? setup) =>
        // **The newest data update's flag, not the keyframe's, on every path out** (B880 review 5): an update that
        // recorded no pose still ended the previous update's flag, and only `_noInterpolationFrames` saw it. Not
        // interpolated or delayed (review 3): the engine's test is the newest update's.
        Sample(tick, schedule, setup) is { } pose ? WithUpdateFlag(pose, (int)Math.Floor(tick)) : null;

    /// <summary>A pose carrying the flag the newest data update at or before a tick left (B880 reviews 5 and 6).</summary>
    /// <remarks>
    /// **Shared by <see cref="At(double, InterpolationSchedule, BoneSetup?)"/> and <see cref="Held"/>**, the two samplers the
    /// timeline draws from: a track off the interpolation set (paused, the view entity's, not visible) is drawn from
    /// <see cref="Held"/>, which answered the keyframe's flag until review 6. **The pose is a record struct, so a call
    /// copies it** — review 6 said it did not (review 7). Taken by `in`, so the argument is not copied; the return is,
    /// once, as every sampler that hands back a <see cref="ScenePose"/> copies it; and a `with` builds a second copy
    /// only when the flag differs, which is almost never.
    /// </remarks>
    private ScenePose WithUpdateFlag(in ScenePose pose, int tick)
    {
        bool flagged = NoInterpolationFrameAt(tick);
        ScenePose clocked = StartOnClock(pose, tick);

        return clocked.NoInterpolationFrame == flagged ? clocked : clocked with { NoInterpolationFrame = flagged };
    }

    /// <summary>
    /// The origin's sample at a tick as <see cref="At(double)"/> takes it, for the per-place probe (B880 review 12c, item
    /// 4): the client clock's lag, the delay, the target, the pruned floor and the bracketing pair — the values
    /// <see cref="Sample"/> uses, from the same calls with the same inputs (B243), not a recomputation.
    /// </summary>
    /// <param name="tick">The moment drawn.</param>
    /// <returns>The values.</returns>
    internal (int Lag, int Delay, double Target, int? Floor, Bracketing? Pair) OriginSampleAt(double tick)
    {
        InterpolationSchedule schedule = Interpolation.AsOf(UnannouncedRead(tick));
        double target = TargetFor(_simulation, tick, schedule, OriginVariable, out int? floor, out _);

        return (Clock.LagAt(tick), schedule.TicksAt(tick), target, floor, _simulation.Bracket(target, (int)Math.Floor(tick)));
    }

    /// <summary>
    /// `C_BaseEntity::EstimateAbsVelocity` for an entity that is not the local player (B876 part 2): the origin history's
    /// `GetDerivative_SmoothVelocity` at the frame's target, in units a second.
    /// </summary>
    /// <param name="tick">The moment drawn.</param>
    /// <param name="schedule">The delay schedule the frame interpolates under, as <see cref="At(double, InterpolationSchedule)"/> takes it.</param>
    /// <returns>The velocity; zero where the history holds one entry, or the target precedes every entry.</returns>
    /// <remarks>
    /// `EstimateAbsVelocity` opens a context with extrapolation on and asks `m_iv_vecOrigin.GetDerivative_SmoothVelocity(
    /// &amp;vel, gpGlobals->curtime )` (`c_baseentity.cpp:5852-5864`), which brackets `curtime − m_InterpolationAmount` as
    /// `GetInterpolationInfo` does (`interpolatedvar.h:1080-1147`, `:798-888`):
    /// - **a spline pair** (`m_bHermite`: a third entry older by more than 0.0001) lerps the two segments' velocities by the
    ///   fraction, the older segment's from the third sample as `TimeFixup_Hermite` respaced it
    ///   (`_Derivative_Hermite_SmoothVelocity`, `:1490-1507`; `TimeFixup2_Hermite` points `prev` at the fixup, `:1404`);
    /// - **a target past every entry** extrapolates the last segment when the server is "choking": `GetLastTimeStamp() &lt;=
    ///   curtime − amount` (`:1116-1120`). The anim update runs in `OnRenderStart` after `InterpolateServerEntities` closed
    ///   its context (`cdll_client_int.cpp:2156`, `:2189`), so the stamp is the static's own 0 (`interpolatedvar.cpp:24`;
    ///   only that context sets it, `c_baseentity.cpp:3256`) and the test always holds. The velocity ramps to zero over
    ///   the second `cl_extrapolate_amount` (0.25 s) past the newest entry (`:1129-1140`);
    /// - **anything else** is the pair's linear derivative, zero across a span under 0.0001 (`_Derivative_Linear`, `:1510-1531`).
    ///
    /// The target and the pruned floor are <see cref="At(double, InterpolationSchedule)"/>'s, so the two read one history
    /// the same way. *Interpolated*: after a delay rise the target is the held one where the engine's derivative reads
    /// `curtime − amount` regardless of `m_bNeedsToInterpolate`.
    /// </remarks>
    internal (float X, float Y, float Z) SmoothVelocityAt(double tick, InterpolationSchedule schedule)
    {
        double target = TargetFor(_simulation, tick, schedule, OriginVariable, out int? floor, out _);

        // A held target before every entry kept answers what the untrimmed history did (B920 round 5, item 3): its
        // bracket there is dropped entries, and no later arrival with a changetime above the target moves it (round 7).
        // One at or below it ends the case, and the window's own bracket answers.
        if (_heldVelocity is { } carried && IsOwn(schedule) &&
            BitConverter.DoubleToInt64Bits(carried.Target) == BitConverter.DoubleToInt64Bits(target) &&
            _simulation.Bracket(target, (int)Math.Floor(tick)) is { } pair && BeforeEveryEntryKept(pair))
        {
            // `oldestindex` exists only above the pruned floor, as the private overload reads it.
            return floor is { } held && !(carried.Older > held) ? carried.Linear : carried.Spline;
        }

        return SmoothVelocityAt(target, floor, tick, schedule);
    }

    /// <summary>
    /// The origin's velocity at the held target, as the history before a trim answered it (B920 round 5, item 3): the
    /// target, the changetime of the older entry bracketing it, and the velocity with and without its third sample.
    /// </summary>
    private (double Target, double Older, (float X, float Y, float Z) Spline, (float X, float Y, float Z) Linear)?
        _heldVelocity;

    /// <summary>
    /// The entry before the oldest the last trim kept, as an anchor (B920 round 7): the untrimmed history's third
    /// sample for a pair whose older entry is the oldest kept.
    /// </summary>
    private HistoryAnchor? _beforeKept;

    /// <summary><see cref="SmoothVelocityAt(double, InterpolationSchedule)"/> at a target already taken.</summary>
    private (float X, float Y, float Z) SmoothVelocityAt(
        double target, int? floor, double tick, InterpolationSchedule schedule)
    {
        if (_simulation.Bracket(target, (int)Math.Floor(tick)) is not { } pair)
        {
            return default;
        }

        const double Epsilon = 0.0001d;
        double older = _simulation.ChangeTimeAt(pair.Older);
        double newer = _simulation.ChangeTimeAt(pair.Newer);
        HistoryAnchor? anchor = null;

        // **The entry before the oldest kept is the untrimmed history's third sample** (B920 round 7): a trim dropped
        // it, so it is carried (`_beforeKept`). The older entry is the run's oldest LIVE one, which a flushed entry
        // kept before it does not move (round 8, item 1). An append at or below the anchor, which flushed it in the
        // untrimmed history, is stamped below the cut that kept it and so sets the floor, which drops the third sample
        // (round 10: the `before.Time < older` guard here reddened nothing without it, D180). Not for a target before
        // every entry, whose untrimmed bracket is dropped entries (`_heldVelocity`).
        if (pair.Oldest == pair.Older && !BeforeEveryEntryKept(pair) && _simulation.RunStartOf(pair.Older) == 0 &&
            _beforeKept is { } before)
        {
            anchor = before;
            pair = pair with { Oldest = InterpolatedHistory.AnchorSlot };
        }

        // `oldestindex = i+1` exists only above the pruned floor (`Truncate( i + 3 )`, as `Sample` reads it).
        bool hasOldest = pair.Oldest != pair.Older && (floor is not { } held || older > held);
        ReadOnlySpan<float> start = _simulation.ValuesAt(pair.Older);
        ReadOnlySpan<float> end = _simulation.ValuesAt(pair.Newer);
        float perSecond = (float)(1d / schedule.IntervalPerTick);

        if (pair.Older != pair.Newer)
        {
            Span<float> fixup = stackalloc float[SimulationComponents];

            // `m_bHermite`: `dt > 0.0001` and `dt2 > 0.0001` (`:844`, `:856`), the second also `TimeFixup`'s refusal.
            if (newer - older > Epsilon && hasOldest && _simulation.TimeFixup(pair, fixup, anchor))
            {
                double span = newer - older;
                double oldestSpan = older - _simulation.ChangeTimeAt(pair.Oldest, anchor);

                // The fixup sits `dt1` before `start` when it was respaced, else the third sample stands where it was.
                double previousSpan = Math.Abs(span - oldestSpan) > Epsilon ? span : oldestSpan;
                float fraction = (float)Math.Min((target - older) / span, 2d);

                return (
                    Smoothed(fixup[0], start[0], end[0], previousSpan, span, fraction) * perSecond,
                    Smoothed(fixup[1], start[1], end[1], previousSpan, span, fraction) * perSecond,
                    Smoothed(fixup[2], start[2], end[2], previousSpan, span, fraction) * perSecond);
            }

            return Linear(start, end, newer - older, perSecond);
        }

        // Past every entry (`newer == older`), with an older one to take the last segment from (`:1096-1122`).
        if (!hasOldest || schedule.TicksAt(tick) <= 0)
        {
            return default;
        }

        (float X, float Y, float Z) last = Linear(
            _simulation.ValuesAt(pair.Oldest, anchor),
            start,
            older - _simulation.ChangeTimeAt(pair.Oldest, anchor),
            perSecond);
        double past = Math.Clamp((target - older) * schedule.IntervalPerTick, 0d, 2d * ExtrapolateAmountSeconds);
        float scale = past > ExtrapolateAmountSeconds ?(float)(1d - ((past - ExtrapolateAmountSeconds) / ExtrapolateAmountSeconds)) : 1f;

        return (last.X * scale, last.Y * scale, last.Z * scale);

        static float Smoothed(float previous, float start, float end, double previousSpan, double span, float fraction)
        {
            float before = (float)((start - previous) / previousSpan);
            float after = (float)((end - start) / span);

            // `Lerp( frac, prevVel, curVel )`: `A + (B - A) * t` (`mathlib.h:629-635`).
            return before + ((after - before) * fraction);
        }

        static (float X, float Y, float Z) Linear(ReadOnlySpan<float> from, ReadOnlySpan<float> to, double span, float perSecond) =>
            Math.Abs(span) < Epsilon
                ? default
                : ((float)((to[0] - from[0]) / span) * perSecond,
                    (float)((to[1] - from[1]) / span) * perSecond,
                    (float)((to[2] - from[2]) / span) * perSecond);
    }

    /// <summary>`cl_extrapolate_amount`'s default, 0.25 seconds (`interpolatedvar.cpp:29`; `FCVAR_CHEAT`).</summary>
    private const double ExtrapolateAmountSeconds = 0.25d;

    /// <summary><see cref="At(double, InterpolationSchedule, BoneSetup?)"/> before the update-scoped flag is applied.</summary>
    private ScenePose? Sample(double tick, InterpolationSchedule schedule, BoneSetup? setup)
    {
        if (AtKeyframe((int)Math.Floor(tick)) is not { } earlier)
        {
            return null;
        }

        // **The view's reset, for a server-animated studio model only** (B878): a client-side-animated cycle is never
        // interpolated (below), and `PostDataUpdate` resets only a non-static-prop model's (`c_baseanimating.cpp:4747`).
        // Looked up only once a clause needs it, at most once, as `Motion` does (B879 review 3; review 10, Fable).
        // The moment being drawn, one interpolation window behind the moment being asked for, per engine variable (B860),
        // shared with `Motion` for the frame (B891 review 12).
        FrameTargets targets = TargetsAt(tick, schedule, setup);
        double target = targets.Origin;
        int? originFloor = targets.OriginFloor;
        double anglesTarget = targets.Angles;
        HistoryAnchor? anchor = targets.Anchor;
        bool looked = targets.Looked;
        double animationTarget = targets.Animation;
        int? animationFloor = targets.AnimationFloor;
        double poseTarget = targets.Pose;
        int? poseFloor = targets.PoseFloor;

        if (FirstPoseAnswers(tick, schedule, target, anglesTarget, animationTarget, poseTarget))
        {
            // Nothing had been received yet, so the first stated pose is all a client would have — its cycle the client's
            // own 0 when it animates itself (review 3, item 8). **But not its controllers** (B920 round 14): `OnNewModel`
            // writes each one's encoded zero after the creation's unpack (`SetBoneController( i, 0.0 )`,
            // `c_baseanimating.cpp:1148`, encoded over the controller's range by `bone_setup.cpp:5030-5032`, reached from
            // `ValidateModelIndex`, `c_baseentity.cpp:2609`; round 16, item 17: this said "zeroes") and `ResetLatched`
            // then seeds the history with that value (`:2617`), so the client draws the history's seed, not the wire's value, until its target reaches an entry.
            ScenePose first = CycleExcludedAt(tick)
                ? WithClientClock(_keyframes.FirstPose, (int)Math.Floor(tick), schedule.IntervalPerTick)
                : _keyframes.FirstPose;
            IReadOnlyList<float> controllers = ControllersAt(tick, schedule, targets, first.BoneControllers);

            return ReferenceEquals(controllers, first.BoneControllers) ? first : first with { BoneControllers = controllers };
        }

        // **The pair comes from the SIMULATION HISTORY, chosen by changetime** (B382, B377). The history
        // holds an entry per update, uncollapsed, so a restated pose leaves identical entries at
        // different changetimes — and that is what gives the spline below a third sample equal to its
        // second, which is what stops a closing door rising before it drops.
        // **`arrivedBy` is the requested tick, not the delayed target** (B94). The client's history holds
        // what has ARRIVED by now and interpolates within it towards a moment already past; bounding the
        // reach at the target instead would hide an update the client had genuinely received.
        if (_simulation.Bracket(target, (int)Math.Floor(tick)) is not { } pair)
        {
            return earlier;
        }

        ReadOnlySpan<float> olderEntry = _simulation.ValuesAt(pair.Older);
        ReadOnlySpan<float> newerEntry = _simulation.ValuesAt(pair.Newer);

        // **The STATE fields follow ARRIVAL and only the interpolated numbers follow the changetime
        // pair, because in the engine they are not the same mechanism.** `m_fEffects`, `m_nSequence`,
        // `m_flModelScale` and the rest are plain networked members assigned on receipt; only the
        // variables `AddVar` registers have a history and a changetime at all
        // (`c_baseentity.cpp:875`).
        //
        // **Selecting state on the simulation clock is a known trap, and moving the pair moved the
        // state with it.** `AppliedTimeTests` records the first time: an entity that does not simulate
        // keeps one simulation time for minutes, so every state change it made collapses onto a single
        // tick. `NoDrawTrackTests` then caught the very same entity it caught before — 648 on
        // `tf2-2007-build3258-pov-cp_granary` at tick 5261, hidden and never handed back.
        //
        // **And it is the latest update at or before the tick ASKED FOR, not the delayed target** (B383).
        // This selected at `target` and so lagged every state change by the interpolation window, which is
        // a delay the engine does not have: `ShouldDraw` reads `m_fEffects` live, `BuildTransformations`
        // reads `m_nSequence` live, and `C_BaseEntity::Interpolate` touches nothing but the var map
        // (`c_baseentity.cpp:6405`). So a client draws the CURRENT sequence with a cycle eight ticks old,
        // and reproducing that is what lets a sequence change reset the cycle history without pairing the
        // new animation's cycle with the old sequence.
        ScenePose from = earlier;

        // **The changetimes come from the history entries themselves**, which is the point of B382: no
        // side-table reconstructs when a value applied, because the entry that carries the value carries
        // its own changetime, exactly as `CInterpolatedVarEntry` does.
        double fromTick = _simulation.ChangeTimeAt(pair.Older);
        double toTick = _simulation.ChangeTimeAt(pair.Newer);

        // **A span of zero gives a fraction of zero and the walk CONTINUES, which is the engine's
        // shape.** `GetInterpolationInfo` guards the division with `if ( dt > 0.0001f )` and leaves
        // `frac` at its initial zero otherwise, then returns true — so the simulation fields hold at the
        // older sample while every other clock still answers for itself.
        float fraction = toTick > fromTick
            ? (float)Math.Clamp((target - fromTick) / (toTick - fromTick), 0.0, 1.0)
            : 0f;

        // The pose pair the angle slerp and the position curve read, built from the history rather than
        // from a keyframe: a history entry is the six interpolated floats and nothing else. **Six floats,
        // not a pose**: each `with` here copied the whole reference-holding pose for readers that take
        // three numbers each (B593).
        HistoryEntry moving = new(olderEntry);
        HistoryEntry toward = new(newerEntry);

        (float pitch, float yaw, float roll) = SlerpAngles(moving, toward, fraction, pair.Older == pair.Newer);

        // **`m_iv_angRotation` is its own variable** (B860 review 2, Fable): after a rise it can hold while the origin
        // sharing its entries moves on, or the reverse. Linear either way — "Can't do hermite with QAngles".
        // The targets can differ by any amount — a held or floored one is a whole changetime, the other `tick − delay` at a
        // fractional tick — so this is a real comparison; the tolerance is the analyzer's (B860 merge review).
        if (Math.Abs(anglesTarget - target) > 1e-9d &&
            _simulation.Bracket(anglesTarget, (int)Math.Floor(tick)) is { } anglesPair)
        {
            double anglesFrom = _simulation.ChangeTimeAt(anglesPair.Older);
            double anglesTo = _simulation.ChangeTimeAt(anglesPair.Newer);
            float anglesFraction = anglesTo > anglesFrom
                ? (float)Math.Clamp((anglesTarget - anglesFrom) / (anglesTo - anglesFrom), 0.0, 1.0)
                : 0f;

            (pitch, yaw, roll) = SlerpAngles(
                new HistoryEntry(_simulation.ValuesAt(anglesPair.Older)),
                new HistoryEntry(_simulation.ValuesAt(anglesPair.Newer)),
                anglesFraction,
                anglesPair.Older == anglesPair.Newer);
        }

        // Hermite when a third sample exists, which is the engine's default rather than an extra:
        // the client splines whenever there is an older entry, and falls back to linear only when
        // there is not, or when INTERPOLATE_LINEAR_ONLY is set on the variable.
        //
        // **The third sample is the entry BEFORE the older one, taken from the history** — `int
        // oldestindex = i+1;` (`interpolatedvar.h:851`). Hermite applies only when the two older
        // changetimes differ: `dt2 = older_change_time - oldest_change_time > 0.0001f`.
        //
        // **This is what B382 was for.** A door held open leaves several entries carrying the same open
        // position at different changetimes, because `AddToHead` is unconditional — so `oldest` is open
        // as well and the curve leaves that position with zero incoming velocity. The old collapsed list
        // made this the previous DISTINCT pose, a mid-opening height, and the spline carried the
        // opening's velocity into the close: the door rose before it dropped.
        //
        // **Respaced by `TimeFixup_Hermite` before the curve sees it** (`interpolatedvar.h:1410`),
        // which is where the engine does it — inside `_Interpolate_Hermite`, on the history, before the
        // per-component loop. `null` is its empty-older-interval case and means linear.
        Span<float> oldestEntry = stackalloc float[SimulationComponents];

        // **No third sample older than the pruned floor** (B860 review 7, Fable): `Truncate( i + 3 )` left nothing before it
        // (`interpolatedvar.h:782-795`), so a pair starting on it has no valid `oldestindex` and runs linear (`:851`).
        HistoryEntry? previous =
            (originFloor is not { } oldestHeld || _simulation.ChangeTimeAt(pair.Older) > oldestHeld) &&
            _simulation.TimeFixup(pair, oldestEntry)
                ? new HistoryEntry(oldestEntry)
                : null;

        // **The animation-latched pair take the OTHER clock, which is a second lookup** (B274).
        // `OnLatchInterpolatedVariables` is called once per latch group and stamps each with its own
        // `GetLastChangeTime` — `GetAnimTime()` here, `GetSimulationTime()` above. Measured on the
        // 2013 SourceTV foundry recording, the two disagree by more than eight ticks on 95.5% of the
        // updates carrying both, so sharing one set of neighbours between them is not an
        // approximation of the engine, it is a different answer.
        //
        // **Not skipped for a track whose two clocks happen to agree, and that was a real defect**
        // (B382). This used to be gated on `animationAppliedAt != tick` having been seen at least once,
        // on the reasoning that a track without a separate clock could share the simulation pair. It
        // cannot: the simulation pair carries only the six position and angle components, so a shared
        // pair gave both ends the SAME cycle and the cycle stopped interpolating entirely. The engine
        // registers `m_flCycle` unconditionally (`c_baseanimating.cpp:896`), so the history always
        // exists — and when the clocks agree its changetimes are the arrival ticks, which is the answer
        // the shared path was trying to reach.
        //
        // **Looping or not by the sequence being played NOW** (B726): `m_iv_flCycle.SetLooping( IsSequenceLooping(
        // GetSequence() ) )` every frame (`c_baseanimating.cpp:4471-4472`), and `from` is the live state.
        // Found in the server-animated branch below only: a client-side-animated cycle reads no neighbours (the merge
        // forward's review, item 2).
        //
        // **A client-side-animated entity's cycle is NOT interpolated, and the engine enforces that
        // structurally rather than with a test** (B276).
        // `C_BaseAnimating::AddBaseAnimatingInterpolatedVars` (`c_baseanimating.cpp:887`):
        //
        //     int flags = LATCH_ANIMATION_VAR;
        //     if ( m_bClientSideAnimation )
        //         flags |= EXCLUDE_AUTO_INTERPOLATE;
        //     AddVar( &m_flCycle, &m_iv_flCycle, flags, true );
        //
        // and `AddVar` appends an EXCLUDE_AUTO_INTERPOLATE variable to the TAIL of the var map,
        // past `m_nInterpolatedEntries` — which is the bound `Interp_Interpolate` loops to, with
        // `Assert( !( watcher->GetType() & EXCLUDE_AUTO_INTERPOLATE ) )` inside the loop
        // (`c_baseentity.cpp:6405` and `:875`). The variable is registered and then deliberately
        // placed where the interpolator cannot reach it.
        //
        // **The client owns that cycle.** It advances it every frame in `FrameAdvance` and treats
        // what the wire says as a correction; blending two corrections produces a third value the
        // engine never held. `EntityModelSet.Simulate` already runs that advance for exactly these
        // entities, so the value this hands it must be the stated one.
        //
        // **This deviation predates the two clocks and was invisible until they arrived.** The
        // cycle used to be blended on the same pair as the position — wrong, but smooth, and the
        // advance on top dominated it. B274 gave it its own clock, its own neighbours and its own
        // fraction, which for a viewmodel is a different pair again, and the error stopped being
        // smooth.
        // Asked AT the tick: the flag is networked per update, so the end value would decide every earlier frame (B548).
        // `m_iv_flPoseParameter` is its own variable (B860 review 2, Fable), so its fraction is its own pair's, always
        // (B870 part 4): `GetInterpolationInfo` computes `frac` per variable from that variable's entries
        // (`interpolatedvar.h:842-847`), and a sequence restart resets the cycle's history and not this one.
        int now = (int)Math.Floor(tick);
        Bracketing? posePair = _poseParameters.Bracket(poseTarget, now);
        float poseFraction = Fraction(_poseParameters, posePair, poseTarget);

        // A server-animated entity's cycle is the interpolated one, or the live value once `m_iv_flCycle` has stopped
        // interpolating (`LiveValue`). Until review 3 a client-side-animated one handed over the history's sample — the
        // wire's cycle, which the engine never draws for it.
        // **A client-side-animated cycle never takes the wire's** (B876 review 3, item 8): `PreDataUpdate` saves the client's
        // own cycle (`c_baseanimating.cpp:4648`) and `PostDataUpdate` puts it back over whatever arrived (`:4689-4692`), from 0
        // at construction (`:746-747`); `FrameAdvance` then advances it from there (`:5476-5546`). So the seed handed to the
        // client's advance is 0, counted from the clock the timeline stamps at creation and at each frame reset.
        float cycle;
        double? played = from.PlayedSeconds;
        double playedAt = from.PlayedAtSeconds;
        ClientClockStart clockStart = from.ClockStart;
        double clockStartSeconds = from.ClockStartSeconds;
        (int Tick, float Cycle)? flipPrior = from.FlipPrior;
        double flipAnimTime = from.FlipAnimTimeSeconds;

        if (CycleExcludedAt(tick))
        {
            // **The client's own cycle and clock** (items 8(a), 8(b); review 4, item 1), one rule with `Held`'s.
            ScenePose clocked = WithClientClock(from, now, schedule.IntervalPerTick, setup);
            cycle = clocked.Cycle;
            played = clocked.PlayedSeconds;
            playedAt = clocked.PlayedAtSeconds;
            clockStart = clocked.ClockStart;
            clockStartSeconds = clocked.ClockStartSeconds;
            flipPrior = clocked.FlipPrior;
            flipAnimTime = clocked.FlipAnimTimeSeconds;
        }
        else
        {
            bool cycleLoops = DescribedAt(now).SequenceLoops?.Invoke(from.Sequence) ?? false;

            if (!looked)
            {
                anchor = CycleAnchor(tick, setup);
            }

            (CycleSample animationFrom, CycleSample animationTo, CycleSample? animationPrevious,
                float animationFraction) =
                AnimationNeighbours(animationTarget, now, from, previous is not null, fraction, cycleLoops, animationFloor, anchor);
            cycle = LiveDrawn(_animation, _cycleWrites, _animation.Bracket(animationTarget, now), now, schedule, CycleVariable)
                is { } cycleUpdate
                ? LiveValues(_animation, _cycleWrites, cycleUpdate)[0]
                : InterpolateCycle(animationPrevious, animationFrom, animationTo, animationFraction, cycleLoops);
        }

        return new ScenePose
        {
            X = Curve(previous?.X, moving.X, toward.X, fraction),
            Y = Curve(previous?.Y, moving.Y, toward.Y, fraction),
            Z = Curve(previous?.Z, moving.Z, toward.Z, fraction),
            Pitch = pitch,
            Yaw = yaw,
            Roll = roll,
            // **Not interpolated, because the engine does not interpolate it** (B277). The whole
            // interpolated list is what `AddVar` registers on the client — origin, angles, eye
            // angles, velocity, view offset, punch, cycle, pose parameters, encoded controllers,
            // flex weights, lean, shift, ragdoll position, the overlay layers — and
            // `m_flModelScale` is not among them. A networked scale change SNAPS.
            //
            // The client does ramp it, by a different mechanism that no recording can trigger:
            // `SetModelScale( scale, change_duration )` (`c_baseanimating.cpp:6140`) creates a
            // `MODELSCALE` data object with a start, a goal and two times, and `UpdateModelScale`
            // lerps between them. That object exists only when game code asks for a duration;
            // receiving a value over the wire assigns the member directly. Blending here would
            // invent a ramp the demo never contained.
            Scale = from.Scale,

            // **Carried, because this rebuilds the pose field by field** (B312) — the second hop
            // these three had to survive, and the completeness test is what found it. Silent in
            // production, since the default of 1 they would fall back to is also a legitimate value.
            HeadScale = from.HeadScale,
            TorsoScale = from.TorsoScale,
            HandScale = from.HandScale,
            Decapitated = from.Decapitated,
            HeadSmashClass = from.HeadSmashClass,

            Sequence = from.Sequence,
            Cycle = cycle,

            // **Discrete, and blending it would be meaningless.** It is the instant an animation
            // restarted, not a quantity — a value part-way between two restarts names a moment
            // neither animation began at. Taking the earlier keyframe's is the same rule the
            // sequence itself follows two lines up.
            AnimationStartSeconds = from.AnimationStartSeconds,
            AnimationStartStamp = from.AnimationStartStamp,
            PlayedSeconds = played,
            PlayedAtSeconds = playedAt,
            ClockStart = clockStart,
            ClockStartSeconds = clockStartSeconds,
            FlipPrior = flipPrior,
            FlipAnimTimeSeconds = flipAnimTime,

            // Discrete as the stamp is: the tick it joined the animation list (B880 review 15, item 4).
            AnimationJoinTick = from.AnimationJoinTick,

            // Replaced by the newest update's in `At` (B880 review 5); `from`'s meanwhile.
            NoInterpolationFrame = from.NoInterpolationFrame,

            // **A sprite's own state takes the earlier keyframe's, because the engine interpolates
            // none of it** (B378). `AddVar` registers origin, angles, cycle, pose parameters and the
            // rest on `C_BaseEntity`/`C_BaseAnimating`; `CSprite` adds nothing to that list, so
            // `m_flSpriteScale`, `m_nBrightness` and `m_flFrame` SNAP on an update exactly as
            // `m_flModelScale` does two fields down. Blending them would produce values the engine
            // never held — and a frame index especially, where half of frame three is not a frame.
            Sprite = from.Sprite,

            // A beam's fields, held for the same reason: `C_Beam` registers none of them with the
            // interpolator, and its origin does not interpolate either (B474) — the timeline snaps a beam's
            // pose before it reaches here, so this is the general rebuild keeping what it was handed.
            Beam = from.Beam,

            // A trail's sampling parameters, held for the same reason: `C_SpriteTrail` registers none of them.
            SpriteTrail = from.SpriteTrail,

            // And a rope's: `C_RopeKeyframe` interpolates none of its own fields either.
            Rope = from.Rope,

            // Discrete, so it takes the earlier keyframe's value rather than being blended — half
            // of "spinning" is not a state (B347).
            MinigunState = from.MinigunState,

            // Held rather than blended, for the reason the minigun's state is: half a tube number
            // is not a chamber position (B348).
            Chamber = from.Chamber,

            // Discrete, so it takes the earlier keyframe's value rather than being blended.
            // Half-hidden is not a state the engine has.
            Hidden = from.Hidden,
            OutOfPvs = from.OutOfPvs,
            Effects = from.Effects,

            // **Discrete for the same reason, and missing for a whole session.** m_nBody selects
            // which alternative of a body part to draw, so there is no halfway between a capture
            // point's "?" sign and its RED one — and being absent from this list meant the
            // interpolated pose carried the record's default of zero. Every capture point drew "?"
            // while the demo, the model and the packer all measured correct, because the number
            // was rebuilt without it at the last hop before the draw.
            //
            // Second time this exact shape has appeared: a record constructed field by field, one
            // field forgotten, and a default that is also a legitimate value so nothing can report
            // it. ScenePlayer.Yaw was the other.
            Body = from.Body,

            // **And the skin, which is how a team colour is carried.** TF2 paints RED and BLU as
            // two skin families of one model rather than as a tint, so losing this draws every
            // entity in family zero — the RED one — however the demo set it. Discrete like the
            // others: there is no halfway between two materials.
            //
            // Found immediately after Body, in the same list, by asking what ELSE this rebuild
            // forgets rather than waiting for the next symptom to arrive.
            Skin = from.Skin,

            // Fourth field added to this list after being forgotten from it by default — Yaw, Body
            // and Skin were the others. Carried rather than recomputed: a rate that reverted to 1
            // between keyframes would look like an animation that speeds up whenever the viewer
            // scrubs, which is a symptom nobody would trace back to here.
            PlaybackRate = from.PlaybackRate,

            // **Taken from the earlier keyframe, because a gesture is an EVENT with a start rather
            // than a value with a curve** (B282). Interpolating between two slot maps has no
            // meaning: the layer's own cycle comes from how long ago it began, which is already
            // absolute time, so the moment between two keyframes is exactly the moment the earlier
            // one describes.
            //
            // **Empty on every track today**, because a player's gestures reach the renderer
            // through `PlayerProps.Add` rather than through a keyframe. Carried anyway: the pose
            // completeness test is right that a field dropped by this rebuild is invisible in
            // production, and a future entity whose gestures DO come off the wire would lose them
            // here with nothing to say so.
            Gestures = from.Gestures,

            // **Interpolated per element, as the bone setup leaves them** (B876): one `CInterpolatedVar` per
            // `m_AnimOverlay` element, `CheckForLayerChanges` run at the setup, then `AccumulateLayers`' order.
            Layers = LayersAt(tick, schedule, from, setup),
            LayerElements = from.LayerElements,

            // **Interpolated from `m_iv_flEncodedController`** (B876, `c_baseanimating.cpp:889`), the client's array.
            BoneControllers = ControllersAt(tick, schedule, targets, from.BoneControllers),

            // **Discrete, and the newest arrival on this list** (B244). A weapon is in a player's
            // hands or it is not; there is no state part-way between holstered and drawn, and the
            // earlier keyframe's is what a client holds until the next update contradicts it.
            //
            // Unlike the four above, this one was not forgotten here — it was never in the pose at
            // all, and lived on the track as a scalar that answered with the end of the demo.
            WeaponState = from.WeaponState,

            // **Fifth field on this list, and added deliberately rather than after a symptom.** Yaw,
            // Body, Skin and PlaybackRate were each forgotten here first and each defaulted to a
            // legitimate value, so nothing could report the loss. Flags defaulting to null would
            // read as "the recording never said" and quietly stand every crouching player up.
            //
            // Discrete: there is no halfway between crouched and standing.
            Flags = from.Flags,

            // Discrete too: a handle names one entity or none (B768).
            GroundEntity = from.GroundEntity,

            // **Sixth, seventh and eighth on this list, and caught by the completeness test rather
            // than by a symptom** (B221). Every one of the five before them was forgotten here
            // first, and every one defaulted to a legitimate value so nothing could report the loss;
            // these three do too — 255 is opaque, 0 is `kRenderFxNone`, 0 is `kRenderNormal`. A
            // rebuild that dropped them would draw every faded entity solid and look correct on all
            // the others.
            //
            // Discrete like the rest: an entity's render mode does not interpolate between
            // keyframes, and neither does the effect driving its alpha. The alpha itself is a byte
            // the demo states, not a curve this project may invent between statements.
            RenderAlpha = from.RenderAlpha,
            RenderColor = from.RenderColor,
            RenderFx = from.RenderFx,
            RenderMode = from.RenderMode,

            // Discrete flag bits, like the render state: there is no halfway between casting and not.
            NoShadow = from.NoShadow,
            NoReceiveShadow = from.NoReceiveShadow,

            // Discrete, like the render fields above: a fade band is a property of the placement,
            // and a value part-way between two settings names nothing (B268).
            FadeMinimumDistance = from.FadeMinimumDistance,
            FadeMaximumDistance = from.FadeMaximumDistance,
            FadeScale = from.FadeScale,

            // Discrete like the two above: a window's configured distances do not interpolate, and
            // a rebuild that dropped this would draw the black panel solid again (B358).
            PortalWindow = from.PortalWindow,

            // **Interpolated, because the engine puts them in the interpolation list**:
            // `AddVar( m_flPoseParameter, &m_iv_flPoseParameter, LATCH_ANIMATION_VAR, true )`
            // (`c_baseanimating.cpp:890`). A sentry's barrel would otherwise step between updates.
            //
            // **From their OWN history, bracketed on their own changetimes** (B382). One `AddVar` means
            // one `CInterpolatedVar`, and asking the cycle's pair for them was the merge B382 undoes.
            // The live value once `m_iv_flPoseParameter` has stopped interpolating (B876 review 2, `LiveValue`).
            PoseParameters = from.PoseParameters.Count > 0 &&
                LiveDrawn(_poseParameters, _poseWrites, posePair, now, schedule, WholeVariable) is { } poseUpdate
                ? _drawnPose.Merge(
                    poseUpdate, LiveValues(_poseParameters, _poseWrites, poseUpdate), _poseParameters.Width, from.PoseParameters)
                : ArrayBetween(
                    _poseParameters,
                    DescribedAt(now).PoseParameterLoops,
                    from.PoseParameters,
                    posePair,
                    poseFraction,
                    poseFloor),

            // Discrete: a counter part-way between two values names neither.
            ResetEventsParity = from.ResetEventsParity,
            NewSequenceParity = from.NewSequenceParity,

            Slot = from.Slot,
            JumpActivity = from.JumpActivity,
            MainRestarts = from.MainRestarts,
            ActivityOverride = from.ActivityOverride,
            CompetitiveWinnerClass = from.CompetitiveWinnerClass,
            ItemActivities = from.ItemActivities,
            Posture = from.Posture,
            // **Interpolated: they ARE the angles just slerped** (B749). A player's `m_angRotation` is not networked, so
            // `RecordProp` puts `m_angEyeAngles` in the pose's angles, and the simulation history interpolates them as
            // `m_iv_angEyeAngles` does (`c_tf_player.cpp:3874`) — same latch, same changetime, a `QAngle` slerp. Taking
            // the latest stated pose's held them a tick at a time and `cl_interp` ahead of the body. Normalised as the
            // stated ones are, since a held pair returns the wire's 0..360.
            EyePitch = from.EyePitch is null ? null : DemoTimeline.NormalizeAngle(pitch),
            EyeYaw = from.EyeYaw is null ? null : DemoTimeline.NormalizeAngle(yaw),
            AimYaw = from.AimYaw,
            WaterLevel = from.WaterLevel,
            AnimStateWritesPose = from.AnimStateWritesPose,
            AnimStateUpdates = from.AnimStateUpdates,
            WeaponPoseParameters = from.WeaponPoseParameters,
        };
    }

    /// <summary>The last pose stated at or before the sampled moment, with no blending.</summary>
    /// <param name="tick">The tick being drawn, before the interpolation delay is applied.</param>
    /// <returns>That pose, or <c>null</c> when the track has not started.</returns>
    /// <remarks>
    /// **What the engine leaves an entity that is not on `g_InterpolationList`** (B259): its
    /// variables keep whatever they last held, so it stands at its last stated position rather than
    /// being blended toward the next one. Not an extrapolation and not a guess - a pose the demo
    /// really stated.
    ///
    /// **The interpolation DELAY still applies**, which is the part that is easy to drop. `At`
    /// samples `cl_interp` behind the requested tick, so holding the pose at the raw tick instead
    /// would put an ungated entity a tenth of a second AHEAD of every gated one - and the two swap
    /// as things come in and out of view, which reads as jitter rather than as a missing blend.
    /// </remarks>
    public ScenePose? Held(double tick)
    {
        // **The lifetime guard first, and it is `At`'s own** — asked at the RAW tick, because that
        // is when the entity exists rather than when its pose is sampled. Leaving it out was a
        // regression that shipped for one measurement: the prop count went 566 to 850, because
        // tracks that had already ended came back holding their last pose for ever. An entity that
        // is gone is not an entity that stopped interpolating.
        // **Undelayed, because an entity the engine is not interpolating has no delay** (B370). Its
        // `m_vecOrigin` is whatever the last update assigned, read live — `cl_interp` is a property of
        // `CInterpolatedVar`, and an entity off `g_InterpolationList` never reaches one. This subtracted
        // the interpolation delay, which is the same divergence B383 fixed for `At`'s state fields, and it
        // put the two samplers' boundaries a window apart: the wake scheduler named the keyframe's own
        // tick while `Held` changed answer `delay` ticks later. Measured on
        // `PropsAt_SteppedForward...MatchesAFreshTimelineEverywhere`, the door read 0 where a cold
        // timeline read 64 — at tick 158, which is its keyframe at 150 plus the eight-tick delay.
        // **A client-side-animated cycle is the client's, held or not** (B876 review 4, item 1): `FrameAdvance` runs for
        // every entity on the client-side animation list (`c_baseanimating.cpp:5134-5146`), so the held pose hands the same
        // seed and clock `At` does, never the wire's cycle — a pause does not change the cycle drawn.
        int now = (int)Math.Floor(tick);

        // The newest update's flag, as `At` carries it (B880 review 6): a held track is drawn from this, not from `At`.
        if (AtKeyframe(now) is not { } stated)
        {
            return null;
        }

        ScenePose held = WithUpdateFlag(stated, now);
        return CycleExcludedAt(tick) ? WithClientClock(held, now, Interpolation.IntervalPerTick) : held;
    }

    /// <summary>The pose the latest update at or before a tick stated, its cycle the wire's: the state fields a gate reads.</summary>
    /// <param name="tick">The moment.</param>
    /// <returns>That pose, or null outside the track's life.</returns>
    internal ScenePose? StatedAt(double tick) => AtKeyframe((int)Math.Floor(tick));

    /// <summary>
    /// The arrivals at which a TF weapon's `UpdateModelIndex` set a new model pointer before the update's latch
    /// (`CTFWeaponBase::PostDataUpdate`, `tf_weaponbase.cpp:3455-3484`): only where the wanted index differed from the
    /// client's `m_nModelIndex` and the pointer changed — so its `UpdateVisibility` ran before `ShouldInterpolate` was asked
    /// (B876 review 5).
    /// </summary>
    private readonly List<int> _modelsSetBeforeLatch = [];

    /// <summary>Notes that the update arriving at <paramref name="at"/> set the model pointer before its latch.</summary>
    internal void ModelSetBeforeLatch(int at)
    {
        if (_modelsSetBeforeLatch.Count == 0 || _modelsSetBeforeLatch[^1] != at)
        {
            _modelsSetBeforeLatch.Add(at);
        }
    }

    /// <summary>Whether the update arriving at <paramref name="at"/> set the model pointer before its latch.</summary>
    internal bool ModelWasSetBeforeLatchAt(int at) => _modelsSetBeforeLatch.BinarySearch(at) >= 0;

    /// <summary>
    /// The pose as it stood before an update at <paramref name="at"/> — the previous keyframe, a second packet at one tick
    /// included — or the newest when nothing arrived at <paramref name="at"/>; null before the first update (B876 item 7).
    /// </summary>
    internal (int Tick, ScenePose Pose)? StatedBeforeUpdateAt(int at)
    {
        int index = IndexAt(at);

        if (index >= 0 && _keyframes[index].Tick < at)
        {
            return (_keyframes[index].Tick, _keyframes[index].Pose);
        }

        // A trimmed track keeps the keyframe at its cut and drops the ones before; the arrivals there were answered before
        // the cut (`Builder.Trim` binds them first), so a dropped predecessor is never the question.
        return index < 1 || index - 1 < _keyframes.Dropped ? null : (_keyframes[index - 1].Tick, _keyframes[index - 1].Pose);
    }

    /// <summary>Advances the animation cycle, allowing for both wrapping and sequence changes.</summary>
    /// <remarks>
    /// **A sequence change is a cut, not a blend.** Two animations share no timeline, so a cycle
    /// of 0.9 in one and 0.1 in the next are not two points on one curve — and it is exactly the
    /// wrap rule that would otherwise fire on those unrelated numbers. The engine restarts the
    /// variable instead: <c>c_baseanimating.cpp</c> calls <c>m_iv_flCycle.Reset()</c>.
    ///
    /// The same applies one sample further back: a third point from a different animation is not
    /// a tangent, so the spline drops to the two-point form rather than curving through it.
    ///
    /// **Wrapping only for a looping sequence** (B726): `_Interpolate` and `_Interpolate_Hermite` pick `LoopingLerp` or
    /// `Lerp` per component from `m_bLooping` (`interpolatedvar.h:1331-1338`, `:1443-1450`), and `Lerp_Clamp( float )`
    /// is empty, so a one-shot's spline may leave [0, 1] and is kept (`:1452-1456`).
    /// </remarks>
    private static float InterpolateCycle(
        CycleSample? previous, CycleSample from, CycleSample to, float fraction, bool loops)
    {
        if (from.Sequence != to.Sequence)
        {
            return from.Cycle;
        }

        float? older = previous is { } third && third.Sequence == from.Sequence ? third.Cycle : null;

        if (!loops)
        {
            return Curve(older, from.Cycle, to.Cycle, fraction);
        }

        return older is { } p0
            ? LoopingCurve(p0, from.Cycle, to.Cycle, fraction)
            : LoopingLerp(from.Cycle, to.Cycle, fraction);
    }

    /// <summary>Hermite through three samples, or linear when there is no third.</summary>
    /// <remarks>
    /// **<c>Lerp_Hermite</c> from <c>lerp_functions.h</c>**, transcribed:
    ///
    /// <code>
    /// T d1 = p1 - p0;
    /// T d2 = p2 - p1;
    /// output  = p1 * (2*tCube-3*tSqr+1);
    /// output += p2 * (-2*tCube+3*tSqr);
    /// output += d1 * (tCube-2*tSqr+t);
    /// output += d2 * (tCube-tSqr);
    /// </code>
    ///
    /// The tangents come from the differences either side, so a curving path bends through its
    /// updates rather than turning a corner at each one.
    /// </remarks>
    public static float Curve(float? p0, float p1, float p2, float t)
    {
        if (p0 is not { } previous)
        {
            // `Lerp` is `A + (B - A) * flPercent` (`mathlib.h:629-635`); `float.Lerp` rounds differently (B870 review 2).
            return p1 + ((p2 - p1) * t);
        }

        float d1 = p1 - previous;
        float d2 = p2 - p1;

        float tSqr = t * t;
        float tCube = t * tSqr;

        return (p1 * ((2f * tCube) - (3f * tSqr) + 1f)) +
               (p2 * ((-2f * tCube) + (3f * tSqr))) +
               (d1 * (tCube - (2f * tSqr) + t)) +
               (d2 * (tCube - tSqr));
    }

    /// <summary>Hermite for a value that wraps at 1, such as an animation cycle.</summary>
    /// <remarks>
    /// **<c>LoopingLerp_Hermite</c>**, and the second half of it is the interesting part. Raising
    /// <c>p1</c> to reach <c>p2</c> can leave it more than half a cycle from <c>p0</c>, so Valve
    /// re-checks that pair afterwards — its own comment gives the case it was written for:
    /// "important for vars that are decreasing from p0-&gt;p1-&gt;p2 where p1 is fixed up relative
    /// to p2, eg p0 = 0.2, p1 = 0.1, p2 = 0.9".
    ///
    /// Note the threshold here is <c>&gt;</c> where <c>LoopingLerp</c> uses <c>&gt;=</c>. That is
    /// Valve's, kept rather than tidied: an exactly-half-cycle step is treated as a wrap by one
    /// and not by the other, and choosing which is right is not this project's call to make.
    ///
    /// **The re-check's <c>else</c> arm is unreachable, and the arithmetic says so rather than the
    /// corpus.** It is reached only after <c>p1</c> has been raised, which puts it in
    /// <c>[1, 2)</c>; it then asks whether <c>p0 &lt; p1</c>. Two cases, and both answer yes:
    ///
    /// * <c>p0</c> was not raised, so it is still in <c>[0, 1)</c> and below <c>p1</c>;
    /// * <c>p0</c> was raised by the first pass, which happens only when <c>p0 &lt; p1</c> — and
    ///   raising both by one preserves that.
    ///
    /// A third case would need the first pass to have raised <c>p1</c>, but then <c>p1 &gt;= 1</c>
    /// and the <c>p1 &lt; p2</c> test guarding this block cannot hold against a <c>p2</c> in
    /// <c>[0, 1)</c>.
    ///
    /// Kept anyway, because this is a transcription: the arm is in Valve's own
    /// <c>LoopingLerp_Hermite</c> and deleting it would make the two harder to compare for no gain
    /// beyond a coverage line. Noted here so the gap is a recorded conclusion rather than an
    /// oversight — <c>docs/memory/the-denominator-decides-what-can-be-lost.md#an-uncoverable-gap-is-usually-your-reader</c> is the warning
    /// this is answering, and the answer survived it.
    /// </remarks>
    public static float LoopingCurve(float p0, float p1, float p2, float t)
    {
        if (Math.Abs(p1 - p0) > 0.5f)
        {
            if (p0 < p1)
            {
                p0 += 1f;
            }
            else
            {
                p1 += 1f;
            }
        }

        if (Math.Abs(p2 - p1) > 0.5f)
        {
            if (p1 < p2)
            {
                p1 += 1f;

                // Valve's re-check: p1 has moved, so it may now be more than half a cycle from p0.
                if (Math.Abs(p1 - p0) > 0.5f)
                {
                    if (p0 < p1)
                    {
                        p0 += 1f;
                    }
                    else
                    {
                        p1 += 1f;
                    }
                }
            }
            else
            {
                p2 += 1f;
            }
        }

        float value = Curve(p0, p1, p2, t);

        value -= (int)value;

        return value < 0f ? value + 1f : value;
    }

    /// <summary>The pose the demo actually stated at or before a tick, with nothing added.</summary>
    /// <param name="tick">The tick to ask about.</param>
    /// <returns>The pose, or <c>null</c> when the entity did not exist then.</returns>
    /// <remarks>
    /// Separate from <see cref="At(double)"/> because "what did the demo say" and "what should be
    /// drawn" are different questions and only one of them is evidence. Anything reasoning about
    /// the recording — a report, a test, an export — wants this one.
    ///
    /// Binary search rather than a scan: a viewer asks for every tracked entity on every frame, so
    /// a linear walk would be the whole cost of drawing.
    /// </remarks>
    public ScenePose? AtKeyframe(int tick)
    {
        int index = IndexAt(tick);

        return index < 0 ? null : _keyframes[index].Pose;
    }

    /// <summary>Position of the last keyframe at or before a tick, or −1 when there is none.</summary>
    /// <remarks>
    /// **The lifetime test is <see cref="Alive"/>, not a second copy of it.** This guard spelled
    /// out the empty, ended and not-yet-born cases inline, which is exactly
    /// <c>!Alive(tick)</c> — two expressions that had to agree and nothing making them.
    ///
    /// **They can drift, and a sabotage run showed what it costs.** Loosening this one alone to
    /// `tick > _endTick` did not merely misjudge the end tick: `Motion` carries its own
    /// end-of-life check, so the two disagreed about whether a track was finished, no further
    /// wake was scheduled, and the stepped sampler froze on a stale pose while a cold timeline
    /// answered correctly. The failure was in the DISAGREEMENT, not in either value.
    ///
    /// `Alive` was written for stage A's constant-track cache and orphaned by stage C, which
    /// routed everything through `At`/`Held` and therefore through this guard — it had a test and
    /// no production caller, which is `docs/memory/output-level-assertion-or-it-is-not-done.md#a-superseded-type-keeps-its-tests`. Making
    /// it the one definition gives it a caller and removes the pair that could disagree.
    /// </remarks>
    private int IndexAt(int tick)
    {
        if (!Alive(tick))
        {
            return -1;
        }

        int low = _keyframes.Dropped;
        int high = _keyframes.Count - 1;

        while (low < high)
        {
            // Rounded up, so the search moves towards the later keyframe and cannot stall on low.
            // Rounding down hangs rather than answering wrongly: with the two adjacent, the
            // midpoint is low, the branch assigns low to itself and the loop never ends.
            int middle = low + ((high - low + 1) / 2);

            if (_keyframes.TickAt(middle) <= tick)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    /// <summary>The pair the ANIMATION history puts either side of a moment.</summary>
    /// <param name="target">The moment being drawn.</param>
    /// <param name="arrivedBy">The tick being played, bounding the reach as <see cref="At(double)"/> does.</param>
    /// <param name="shape">The arrival pose, whose cycle and sequence every end holds when the animation clock cannot answer.</param>
    /// <param name="simulationHasPrevious">Whether the simulation clock found a third sample.</param>
    /// <param name="fraction">How far between the simulation pair.</param>
    /// <param name="cycleLoops">Whether the playing sequence loops, for the respacing's blend (B726).</param>
    /// <returns>The animation pair, its older sample, and how far between them the moment is.</returns>
    /// <remarks>
    /// **Its own history, chosen by its own changetimes, which is the second half of B382.** The engine
    /// keeps one `CInterpolatedVar` per registered variable and `OnLatchInterpolatedVariables` appends to
    /// each whose latch group fired (<c>c_baseentity.cpp:2814</c>), so the cycle's neighbours are found
    /// among animation stamps and never among the position's. This walked the shared keyframe list with a
    /// side-table of animation times — the same divergence the simulation pair had, one clock over, and
    /// the sibling the structural fix had to reach.
    ///
    /// **Falls back to the simulation pair rather than to nothing**, in the two cases where the
    /// animation clock has no answer: the moment is before the first animation stamp, or past the
    /// last. Holding the caller's pair there gives the behaviour this had before the second clock
    /// existed, which is the right thing for an entity whose animation is not moving.
    /// </remarks>
    /// <param name="oldestHeld">
    /// The changetime of the oldest cycle entry a rise's pruning left, or null: a pair starting on it has no third sample
    /// (B860 review 8, Fable).
    /// </param>
    /// <param name="anchor">A view's unseen reset of the cycle history (B878), or null.</param>
    private (CycleSample From, CycleSample To, CycleSample? Previous, float Fraction) AnimationNeighbours(
        double target, int arrivedBy, ScenePose shape, bool simulationHasPrevious, float fraction, bool cycleLoops,
        int? oldestHeld = null, HistoryAnchor? anchor = null)
    {
        Bracketing? found = anchor is { } reset
            ? _animation.BracketAnchored(target, arrivedBy, reset)
            : _animation.Bracket(target, arrivedBy);

        if (found is not { } pair)
        {
            // Every end carries the arrival pose's cycle and sequence, and the third sample is KEPT exactly
            // where the simulation clock had one: Hermite through three equal values is not the lerp of two
            // bit for bit, and dropping it was the drift that reverted the first cut (B593).
            CycleSample held = new(shape.Cycle, shape.Sequence);

            return (held, held, simulationHasPrevious ? held : null, fraction);
        }

        double fromTick = _animation.ChangeTimeAt(pair.Older, anchor);
        double toTick = _animation.ChangeTimeAt(pair.Newer, anchor);

        // **A span of zero gives a fraction of zero and the walk CONTINUES, exactly as on the simulation
        // clock.** `GetInterpolationInfo` guards its division with `if ( dt > 0.0001f )` and returns true
        // regardless (`interpolatedvar.h:831`), so the cycle HOLDS at the older entry. Handing the
        // simulation pair back here instead was a real defect, and the test that names it is
        // `At_WhenTheTwoClocksAgree_TheCycleFollowsThePosition`: it read a cycle of 0 where the entry that
        // should have been held says 0.4, because the fallback pair carries the arrival keyframe's cycle
        // rather than the history's.
        float animationFraction = toTick > fromTick
            ? (float)Math.Clamp((target - fromTick) / (toTick - fromTick), 0.0, 1.0)
            : 0f;

        // **The spline's third sample needs a non-zero older interval on THIS clock too** (B278), and
        // `TimeFixup` is what says so — it refuses when `dt2` is empty, exactly as `GetInterpolationInfo`
        // declines to set `m_bHermite` (`interpolatedvar.h:851`). An entity that animated at one moment
        // across two packets — the ordinary case for anything holding a pose — therefore blends linearly
        // rather than splining through nothing.
        Span<float> oldestCycle = stackalloc float[CycleComponents];

        // The respacing's blend follows the same flag (`TimeFixup2_Hermite`, `interpolatedvar.h:1393-1400`); the
        // sequence component never wraps.
        bool[] flags = cycleLoops ? LoopingCycle : StraightCycle;
        CycleSample? older =
            (oldestHeld is not { } floor || fromTick > floor) && _animation.TimeFixup(pair, oldestCycle, flags, anchor)
                ? Animated(pair.Oldest, oldestCycle[0], anchor)
                : null;

        return (
            Animated(pair.Older, _animation.ValuesAt(pair.Older, anchor)[0], anchor),
            Animated(pair.Newer, _animation.ValuesAt(pair.Newer, anchor)[0], anchor),
            older,
            animationFraction);
    }

    /// <summary>
    /// The networked cycle and sequence a view's unseen reset at an update a trim dropped seeds (<see cref="CycleAnchor"/>,
    /// B920 lead's review), oldest first, one where they changed: each answers the updates from its tick to the next.
    /// </summary>
    private List<(int Tick, float Cycle, int Sequence)>? _resetSeeds;

    /// <summary>The carried seed in force at a dropped update, or null where none is carried.</summary>
    private (float Cycle, int Sequence)? SeedAtOrBefore(int at)
    {
        if (_resetSeeds is not { Count: > 0 } seeds || seeds[0].Tick > at)
        {
            return null;
        }

        int low = 0;
        int high = seeds.Count - 1;

        while (low < high)
        {
            int middle = low + ((high - low + 1) / 2);

            if (seeds[middle].Tick <= at)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return (seeds[low].Cycle, seeds[low].Sequence);
    }

    /// <summary>A view's unseen reset of the cycle history at a moment (B878), or null — none, or a model it cannot apply to.</summary>
    /// <param name="tick">The moment.</param>
    /// <param name="setup">What the view last knew of this track's setup; null for no view.</param>
    /// <returns>The reset as the history reads it.</returns>
    /// <remarks>
    /// **For a server-animated studio model only**: a client-side-animated cycle is never interpolated
    /// (`c_baseanimating.cpp:892-896`), and `PostDataUpdate` resets only a non-static-prop model's (`:4745`).
    /// </remarks>
    internal HistoryAnchor? CycleAnchor(double tick, BoneSetup? setup)
    {
        int now = (int)Math.Floor(tick);

        if (setup is not { } seen || CycleExcludedAt(tick) || DescribedAt(now) is { StaticProp: true } or { NoStudioHeader: true } ||
            UnseenResetAt(now, seen) is not { } at)
        {
            return null;
        }

        // `m_pValue` at the reset: the update's networked cycle and sequence, which latched an entry only if its animation
        // time changed (B878 review 2) — the keyframe holds them either way, a restatement included. Where a trim dropped
        // that keyframe, its carried seed (B920 lead's review); none where no kept entry arrived by it.
        int keyframe = KeyframeAtOrBefore(at);
        (float Cycle, int Sequence) stated;

        if (_keyframes.TickAt(keyframe) <= at)
        {
            ScenePose pose = _keyframes[keyframe].Pose;
            stated = (pose.Cycle, pose.Sequence);
        }
        else if (SeedAtOrBefore(at) is { } carried)
        {
            stated = carried;
        }
        else
        {
            return null;
        }

        // **Its own array** (B891 review 14): the anchor is handed to `CycleSettled`, `CycleTargetFor`, `At` and kept frame
        // targets, and `AnchoredCopy` memoizes the copy it builds under the anchor's values; a track-wide scratch shared by
        // two samplers tore the seed, and the memo key named values the copy was not built from. One allocation per lookup
        // that finds an unseen reset — a view with a stale setup across a parity change.
        float[] seeded = new float[CycleComponents];
        seeded[0] = stated.Cycle;
        seeded[CycleSequence] = stated.Sequence;

        // Seeded as `Reset()` did, with that update's packet `curtime`, not the client clock's at its demo tick (B880 review
        // 12b, item 5): the client can run behind the packets it reads.
        return _animation.AnchorAt(at, seeded, PacketCurtime(at), firstLatched: !_laterUpdateLatchedFirst.Contains(at));
    }

    /// <summary>
    /// The arrival of the newest update a view's bone setups did not see whose parity differs from the last one's (B878),
    /// else the one the view kept; null when neither.
    /// </summary>
    /// <param name="arrivedBy">The tick being played.</param>
    /// <param name="setup">What the view last knew.</param>
    /// <returns>The tick the engine's cycle history was last reset at by an update the view did not set up after.</returns>
    /// <remarks>
    /// **Every update whose parity differs from `m_nPrevNewSequenceParity` resets** (`c_baseanimating.cpp:4738-4747`), and
    /// that member is written only at a setup (`:1835`). So the newest update after the setup resets if its parity differs
    /// from the setup's; if it equals it — eight starts wrapped the 3-bit counter (`:5574`), or a recreated entity's
    /// counter went back — the newest update that differed (the run's <c>Before</c>) is the reset, unless the setup saw
    /// it. Every update counts, a restatement included, not only those that latch the cycle: the test runs in each
    /// update's `PostDataUpdate` (<see cref="_updates"/>).
    /// </remarks>
    internal int? UnseenResetAt(int arrivedBy, BoneSetup setup)
    {
        int? kept = setup.AnchoredAt is { } anchored && anchored <= arrivedBy ? anchored : null;
        int newest = NewestRunAtOrBefore(arrivedBy);

        if (newest < 0 || _updates[newest].NewestAtOrBefore(arrivedBy) is int tick && tick <= setup.SetUpAt)
        {
            return kept;
        }

        UpdateRun last = _updates[newest];

        if (last.Parity != setup.ParityThen)
        {
            return tick;
        }

        // The parity is back at the setup's: either nothing started since, or eight starts wrapped it. The newest update
        // before this stretch of the parity is then the newest that differed, so it reset — unless the setup saw it.
        return last.Before is { } before && before > setup.SetUpAt ? before : kept;
    }

    /// <summary>The parity this track's newest update by a tick stated — what a bone setup then stores (B878).</summary>
    /// <param name="arrivedBy">The tick of the setup.</param>
    /// <returns>The parity, or the constructor's −1 when nothing has arrived.</returns>
    internal int SequenceParityAt(int arrivedBy) =>
        NewestRunAtOrBefore(arrivedBy) is int newest && newest >= 0 ? _updates[newest].Parity : -1;

    /// <summary>The newest run of updates begun by a tick, or −1.</summary>
    private int NewestRunAtOrBefore(int tick)
    {
        int low = 0;
        int high = _updates.Count - 1;
        int found = -1;

        while (low <= high)
        {
            int middle = low + ((high - low) / 2);

            if (_updates[middle].First <= tick)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    /// <summary>One end of the cycle blend: its cycle and the sequence it was recorded under.</summary>
    /// <param name="index">Which animation entry, for the sequence it was recorded under.</param>
    /// <param name="cycle">The cycle, which may be a respaced sample rather than a stored one.</param>
    /// <param name="anchor">The anchor the index was bracketed with (B878), so a reset entry reads as the anchor's.</param>
    /// <returns>The two numbers the cycle blend reads.</returns>
    /// <remarks>
    /// **The sequence comes from the STORED entry, never from a respaced one.** It is not a component the
    /// engine interpolates — a value between two sequence numbers names an animation neither end was
    /// playing — so it is read here by index while the cycle is passed in, because the cycle may be the
    /// synthetic sample <c>TimeFixup_Hermite</c> built and the sequence never is.
    ///
    /// **The pose parameters are NOT carried here**, though they share this clock: they are their own
    /// history and their own width, so putting them on a pose per end would allocate an array per end per
    /// entity per frame. <see cref="ArrayBetween"/> reads them from that history directly.
    /// </remarks>
    private CycleSample Animated(int index, float cycle, HistoryAnchor? anchor = null) =>
        new(cycle, (int)_animation.ValuesAt(index, anchor)[CycleSequence]);

    /// <summary>One end of the cycle blend (B593): all <see cref="InterpolateCycle"/> reads of a pose.</summary>
    private readonly record struct CycleSample(float Cycle, int Sequence);

    /// <summary>One simulation history entry (B593): all the angle slerp and the position curve read of a pose.</summary>
    private readonly struct HistoryEntry
    {
        public HistoryEntry(ReadOnlySpan<float> entry)
        {
            X = entry[0];
            Y = entry[1];
            Z = entry[2];
            Pitch = entry[3];
            Yaw = entry[4];
            Roll = entry[5];
        }

        public float X { get; }

        public float Y { get; }

        public float Z { get; }

        public float Pitch { get; }

        public float Yaw { get; }

        public float Roll { get; }
    }


    /// <summary>Which pose parameters of this entity's model wrap, by index.</summary>
    /// <remarks>
    /// **The model supplies these, exactly as it does in the engine.**
    /// <c>C_BaseAnimating::OnNewModel</c> (<c>c_baseanimating.cpp:1130</c>) walks the studio header
    /// and calls <c>m_iv_flPoseParameter.SetLooping( Pose.loop != 0.0f, i )</c> — so the flags live
    /// on the interpolator, set once when the model becomes known, and this is that.
    ///
    /// **Empty until somebody sets it, and empty means nothing loops**, which is the right answer
    /// for the overwhelming majority: of a sentry's two parameters only <c>aim_yaw</c> loops. This
    /// layer cannot open a model, so the build sets it from the install's facts at the update that set
    /// the model (B870), and the view states it when it draws one the build could not name. The last
    /// model's, as an instrument; a sample reads the model of its own tick (<see cref="DescribedAt"/>).
    /// </remarks>
    public IReadOnlyList<bool> PoseParameterLoops => DescribedAt(int.MaxValue).PoseParameterLoops;

    /// <summary>What a model says that a frame reads when it interpolates (B726, B870, D294).</summary>
    /// <param name="PoseParameterLoops">Whether each pose parameter wraps, in the model's order.</param>
    /// <param name="StaticProp">Whether the model carries <c>STUDIOHDR_FLAGS_STATIC_PROP</c>.</param>
    /// <param name="SequenceLoops">Whether each sequence loops as the model plays it; null for nothing.</param>
    /// <param name="NoStudioHeader">Whether the model has no studio header, a brush model or a sprite.</param>
    /// <param name="Named">Whether a model with a studio header said it, rather than no model or one the install lacks.</param>
    /// <param name="SequenceLooping">The model's `IsSequenceLooping( hdr, sequence )` as written, for the layers' guard (B876); the build's alone.</param>
    /// <param name="CycleRate">`GetSequenceCycleRate` from the model's facts (`ModelFacts.SequenceCycleRate`); the build's alone.</param>
    /// <param name="Unknown">The `.mdl` the build set but the install could not answer for; null for any other.</param>
    private sealed record ModelDescription(
        IReadOnlyList<bool> PoseParameterLoops,
        bool StaticProp,
        Func<int, bool>? SequenceLoops,
        bool NoStudioHeader,
        bool Named,
        Func<int, bool>? SequenceLooping = null,
        Func<int, IReadOnlyList<float>, float>? CycleRate = null,
        string? Unknown = null)
    {
        /// <summary>The engine's answer with no model: nothing loops, nothing is a static prop.</summary>
        public static ModelDescription None { get; } = new([], false, null, false, false);
    }

    /// <summary>
    /// **What the build said at each model change, in arrival order** (D294): a sentry upgrading is one entity changing its
    /// model, so a track holds several models' facts and a sample reads the one of its own tick. Written by the build alone;
    /// read by any number of readers after it.
    /// </summary>
    private readonly List<(int At, ModelDescription Said)> _described = [];

    /// <summary>
    /// What views said of the models they drew (<see cref="Describe"/>), by model, the last said last: a weapon drawn from
    /// its item, whose wire sends none, or a `.mdl` the install lacks. One array, replaced whole under
    /// <see cref="_drawnLock"/>, since every reader of the track may say it.
    /// </summary>
    private volatile (string Model, ModelDescription Said)[] _drawn = [];

    /// <summary>Serialises <see cref="Describe"/>'s copy-on-write of <see cref="_drawn"/>; reads take no lock.</summary>
    private readonly Lock _drawnLock = new();

    /// <summary>The model's facts a frame at a tick reads: the build's at that tick, else what a view said of it.</summary>
    /// <param name="tick">The tick sampled; before the first change, the first model's (the track begins with it).</param>
    /// <returns>The description.</returns>
    private ModelDescription DescribedAt(int tick)
    {
        ModelDescription built = BuiltAt(tick);

        // **Where the build could not name the model** (D294 reviews 1-3): a `.mdl` the install lacks, answered by what a view
        // said of THAT model, or no model on a track never named one (a weapon drawn from its item), answered by the last a
        // view drew. A headerless span on a track that had a `.mdl` is a brush model or a sprite, which is an answer.
        if (built.Named || (built.NoStudioHeader && _everNamed))
        {
            return built;
        }

        (string Model, ModelDescription Said)[] drawn = _drawn;

        if (built.Unknown is not { } model)
        {
            return drawn.Length > 0 ? drawn[^1].Said : built;
        }

        foreach ((string told, ModelDescription said) in drawn)
        {
            if (string.Equals(told, model, StringComparison.Ordinal))
            {
                return said;
            }
        }

        return built;
    }

    /// <summary>
    /// Whether the build set a `.mdl` on this track at any tick, one the install answered for or not (D294 review 4); written
    /// by the build only.
    /// </summary>
    /// <remarks>
    /// **The whole track, not up to a tick** (review 5): a headerless span's own answer, nothing loops
    /// (`game/shared/animation.cpp:572-580`), is the engine's whenever it falls. A view's description stands in for a
    /// headerless span only on a track the build never set a model on at all, a weapon whose model it could not resolve;
    /// once it sets one, its headerless spans are real ones, before that model as after. (A `.mdl` the install lacks is
    /// answered by a view's description of that model, `DescribedAt`.) Whole-track, so on a track still being built an
    /// early span's answer turns when a later `.mdl` arrives; group G step 3 builds ahead of every reader.
    /// </remarks>
    private bool _everNamed;

    /// <summary>What the build said of the model at a tick, ignoring any view: the first model's before its first change.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The description, or the no-model answer for a track the build said nothing of.</returns>
    private ModelDescription BuiltAt(int tick)
    {
        if (_described.Count == 0)
        {
            return ModelDescription.None;
        }

        // ponytail: a backward scan; a track changes model a handful of times at most (a sentry's two upgrades).
        int at = _described.Count - 1;

        while (at > 0 && _described[at].At > tick)
        {
            at--;
        }

        return _described[at].Said;
    }

    /// <summary>Records what the build says of the model at an arrival, replacing anything said at the same arrival.</summary>
    private void Said(int at, ModelDescription said)
    {
        _everNamed |= said.Named || said.Unknown is not null;

        // `BuiltAt`'s backward scan needs arrival order. The build's stream order gives it, so this is the last entry; an
        // earlier arrival is placed by its tick rather than refused, since decode is total (D294 review 2).
        int index = _described.Count;

        while (index > 0 && _described[index - 1].At > at)
        {
            index--;
        }

        if (index > 0 && _described[index - 1].At == at)
        {
            _described[index - 1] = (at, said);
        }
        else
        {
            _described.Insert(index, (at, said));
        }

        _frameTargets = null;
    }

    /// <summary>Tells the track what its model says, which is Valve's <c>OnNewModel</c> (B383).</summary>
    /// <param name="looping">Whether each of the model's pose parameters wraps, in the model's order.</param>
    /// <param name="at">The tick the model became known, which stamps a wipe's replacement entries.</param>
    /// <param name="staticPropModel">
    /// Whether the model carries <c>STUDIOHDR_FLAGS_STATIC_PROP</c>, which exempts it from the cycle
    /// history's reset — see <see cref="SequenceRestarted"/>.
    /// </param>
    /// <param name="sequenceLoops">
    /// Whether each of the model's sequences loops, <c>IsSequenceLooping</c>, which the cycle interpolator's flag is set from
    /// (B726); null is the engine's no-model answer, nothing loops.
    /// </param>
    /// <param name="arriving">
    /// The pose parameters the update unpacked, for a model set before that update's latch; null for one set after it,
    /// whose latch has already added them as the last keyframe.
    /// </param>
    /// <remarks>
    /// **Three lines of `C_BaseAnimating::OnNewModel`, in the engine's order** — the resize first, then
    /// the flags, because the resize WIPES the flags (<c>c_baseanimating.cpp:1124</c>):
    ///
    /// <code>
    /// m_iv_flPoseParameter.SetMaxCount( hdr->GetNumPoseParameters() );
    /// for ( i = 0; i &lt; hdr->GetNumPoseParameters() ; i++ )
    /// {
    ///     const mstudioposeparamdesc_t &amp;Pose = hdr->pPoseParameter( i );
    ///     m_iv_flPoseParameter.SetLooping( Pose.loop != 0.0f, i );
    /// }
    /// </code>
    ///
    /// **The WIDTH is the model's parameter count, and getting that from a constant was measurable.**
    /// Sizing every track's history at <c>MAXSTUDIOPOSEPARAM</c> put a corpus test host at 11 GB; a
    /// sentry has two parameters, and most props have none.
    ///
    /// **A method rather than a settable property, because the assignment has to do work.** The property
    /// version could be set without resizing the history, which is how the two came apart in the first
    /// place.
    ///
    /// **Called by the build, inside the update that set the model, after its latch** (B870) — the engine's
    /// order (`c_baseentity.cpp:2583-2609`) — so the reset is stamped with that arrival and seeded from the
    /// keyframe that update just added, which is <c>_keyframes[^1]</c> then and only then. Until B870 the
    /// viewer called it when a track was first DRAWN, which seeded the end of the recording and appended it
    /// after entries that arrived later. A drawn model now only <see cref="Describe"/>s.
    /// </remarks>
    public void OnNewModel(
        IReadOnlyList<bool> looping,
        int at,
        bool staticPropModel,
        Func<int, bool>? sequenceLoops = null,
        IReadOnlyList<float>? arriving = null)
    {
        ArgumentNullException.ThrowIfNull(looping);

        // The layers' looping and the cycle rate are the install's facts, which only the overload taking them states; told
        // only the flags, a model keeps what was said of them before (B876).
        Said(at, SaidBy(at) with
        {
            PoseParameterLoops = looping, StaticProp = staticPropModel, SequenceLoops = sequenceLoops, NoStudioHeader = false, Named = true,
            Unknown = null,
        });

        // A kept frame read what this changes: the listing below lists a cycle a flip armed (B891 review 14,
        // <see cref="EffectiveArm"/>).
        _frameTargets = null;

        // "If we didn't have a model before, then we might need to go in the interpolation list now" (`:1156-1157`): its own
        // question, under the update's latch states with the new model (C5), whether or not that latch listed.
        bool latchListed = _lastUpdate.At == at
            && (_lastUpdate.Listed || (_latchesAtOneTick?.TryGetValue(at, out List<ListingLatch>? split) == true && split.Count > 0));
        _newModelListings ??= [];

        if (_newModelListings.TryGetValue(at, out (ListingLatch? Latch, bool LatchListed) earlier))
        {
            latchListed |= earlier.LatchListed;
        }

        _newModelListings[at] = (_lastUpdate.At == at ? _lastUpdate.Latch with { NewModel = true } : null, latchListed);
        List(at);
        ForgetListedAnswers();

        // `UpdateRelevantInterpolatedVars` ends `OnNewModel` for a model with a header (`:1186`): back in the map, armed, if a
        // NULL pointer had taken them out and nothing predicts the entity (B876 item 8).
        Relevant(_predicted, at);

        // A TF weapon's model is set BEFORE its update's latch (`CTFWeaponBase::PostDataUpdate`, `tf_weaponbase.cpp:3455-3460`,
        // B873), when the unpack has already written `m_pValue`: the values just unpacked, `arriving`, are the live array
        // the resize seeds from, ahead of the keyframe that latch adds.
        for (int index = 0; arriving is not null && index < Math.Min(arriving.Count, _poseLive.Length); index++)
        {
            _poseLive[index] = arriving[index];
        }

        // **No wider than the engine's array**: `Assert( hdr->GetNumPoseParameters() <= ARRAYSIZE( m_flPoseParameter ) )`
        // (`c_baseanimating.cpp:1122`). A model declaring more is malformed, and a downloaded one is untrusted input (D32).
        int width = Math.Min(looping.Count, MaxStudioPoseParameters);
        int was = _poseParameters.Width;

        // Reset from `m_pValue`, the live array this update left (`interpolatedvar.h:1279-1299`, B876 review 2), stamped with
        // the packet's curtime (B880 review 11, item 9).
        _poseParameters.SetMaxCount(width, at, PoseEntry(_poseLive, stackalloc float[Math.Max(1, width)]), PacketCurtime(at));

        // A changed width zeroes `m_LastNetworkedValue` and its `Reset` copies the live value in (`:1291-1295`, `:750`). Only
        // the copy is kept (B876 review 3, item 11): every reader of `_poseNetworked` reads it below the width, which the
        // copy covers, so the zeroing past it was unread here.
        if (_poseParameters.Width != was)
        {
            _poseLive.AsSpan(0, _poseParameters.Width).CopyTo(_poseNetworked);
        }

        for (int index = 0; index < width; index++)
        {
            _poseParameters.SetLooping(looping[index], index);
        }
    }

    /// <summary>
    /// <see cref="OnNewModel(IReadOnlyList{bool}, int, bool, Func{int, bool}?, IReadOnlyList{float}?)"/> from the install's
    /// facts (B876).
    /// </summary>
    /// <param name="facts">The model's facts.</param>
    /// <param name="at">The tick the model became known.</param>
    /// <param name="arriving">The pose parameters the update unpacked, for a model set before its latch (B873); else null.</param>
    public void OnNewModel(ModelFacts facts, int at, IReadOnlyList<float>? arriving = null)
    {
        ArgumentNullException.ThrowIfNull(facts);

        OnNewModel(facts.PoseParameterLoops, at, facts.StaticProp, facts.SequenceLoops, arriving);

        Said(at, SaidBy(at) with { SequenceLooping = facts.SequenceLooping, CycleRate = facts.SequenceCycleRate });

        // **`m_iv_flEncodedController`, after the pose parameters, in the engine's order** (`c_baseanimating.cpp:1140-1149`):
        //
        //     int boneControllerCount = MIN( hdr->numbonecontrollers(), ARRAYSIZE( m_flEncodedController ) );
        //     m_iv_flEncodedController.SetMaxCount( boneControllerCount );
        //     for ( i = 0; i < boneControllerCount ; i++ )
        //     {
        //         bool loop = (hdr->pBonecontroller( i )->type & (STUDIO_XR | STUDIO_YR | STUDIO_ZR)) != 0;
        //         m_iv_flEncodedController.SetLooping( loop, i );
        //         SetBoneController( i, 0.0 );
        //     }
        //
        // A changed width wipes the flags and the last networked value and resets from the live one — the wire's, before
        // the overwrite (`interpolatedvar.h:1279-1299`); a model with none asks for 0 and gets 1, the engine's own
        // `MAX( 1, … )` after the compare. The overwrite is of the live value alone: what it leaves is `ResetLatched`'s
        // and the next update's restore to decide.
        IReadOnlyList<ModelBoneController> controllers = facts.BoneControllers;
        int count = Math.Min(controllers.Count, MaxStudioBoneControllers);

        _declaredControllers = count;

        if (count != _controllers.Width)
        {
            _controllerLoops = new bool[MaxStudioBoneControllers];
            Array.Clear(_controllerNetworked);
            _controllers.SetMaxCount(count, at, _controllerLive.AsSpan(0, Math.Max(1, count)), PacketCurtime(at));
            _controllerLive.AsSpan(0, _controllers.Width).CopyTo(_controllerNetworked);
        }

        for (int element = 0; element < count; element++)
        {
            _controllerLoops[element] = controllers[element].Rotates;
            _controllerLive[element] = ModelBoneController.EncodedZero(controllers, element);
        }
    }

    /// <summary>
    /// How many floats a pose-parameter history entry holds — `m_iv_flPoseParameter`'s `m_nMaxCount`, which the last
    /// `OnNewModel` set (B873): an instrument, so a test reads the width the build used rather than recomputing it.
    /// </summary>
    public int PoseParameterWidth => _poseParameters.Width;

    /// <summary>
    /// The pose-parameter history, `m_iv_flPoseParameter`: an instrument, so a test reads what `OnNewModel` and the latch
    /// left in it rather than what a draw blends from it (B873 review 16).
    /// </summary>
    internal InterpolatedHistory PoseParameterHistory => _poseParameters;

    /// <summary>Tells the track what a DRAWN model says, without touching its histories (B870).</summary>
    /// <param name="model">The model drawn.</param>
    /// <param name="looping">Whether each of the model's pose parameters wraps, in the model's order.</param>
    /// <param name="staticPropModel">Whether the model carries <c>STUDIOHDR_FLAGS_STATIC_PROP</c>.</param>
    /// <param name="sequenceLoops">Whether each sequence loops as the model plays it; null for nothing.</param>
    /// <remarks>
    /// **For a model the build could not name** — a weapon drawn from its item, whose wire sends no model
    /// (<see cref="ItemDefinitionIndex"/>), or a `.mdl` the build's install lacked. The engine reads these flags when it
    /// interpolates, from the model it has then; the history's shape is `OnNewModel`'s, at the update. **Kept by model**
    /// (D294 review 3): a span the build named reads what the build said, and a `.mdl` it could not answer for reads only
    /// what a view said of that same `.mdl`, so a view that drew the track's other model, and could say nothing of this
    /// one, leaves it untold, as a seek straight to it would (D270).
    /// </remarks>
    public void Describe(string model, IReadOnlyList<bool> looping, bool staticPropModel, Func<int, bool>? sequenceLoops = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(looping);

        ModelDescription said = new(looping, staticPropModel, sequenceLoops, NoStudioHeader: false, Named: true);

        lock (_drawnLock)
        {
            // The one told last goes last, which a track the build never named a model for reads.
            _drawn = [.. _drawn.Where(entry => !string.Equals(entry.Model, model, StringComparison.Ordinal)), (model, said)];
        }

        // A kept frame's targets may have read the description this replaces (B891 review 14's rule for `OnNewModel`).
        _frameTargets = null;
    }

    /// <summary>The recording set a model with no studio header — a brush model or a sprite (B870).</summary>
    /// <param name="at">The update that set it.</param>
    /// <remarks>
    /// **The engine's answers then**: `OnNewModel` returns before `SetMaxCount` (`c_baseanimating.cpp:1042-1043`), so the
    /// pose history and its looping flags stand; `IsSequenceLooping` reads no header and says no
    /// (`game/shared/animation.cpp:572-580`); and the parity block's `if ( hdr &amp;&amp; … ) m_iv_flCycle.Reset()`
    /// (`c_baseanimating.cpp:4744-4748`) resets nothing. The earlier model's looping and cycle rate are not this one's:
    /// with no header `FrameAdvance` returns before the rate (`:5466-5468`), and the rate a dynamic prop's listing reads,
    /// `1 / SequenceDuration`, is 10 (`:5594-5596`), non-zero, which is what no rate answers too.
    /// </remarks>
    public void NoStudioHeader(int at) =>
        Said(at, SaidBy(at) with
        {
            StaticProp = false, SequenceLoops = null, NoStudioHeader = true, Named = false, SequenceLooping = null, CycleRate = null,
            Unknown = null,
        });

    /// <summary>The recording set a `.mdl` the install could not answer for (B873): no longer a headerless model.</summary>
    /// <param name="at">The update that set it.</param>
    /// <param name="model">The `.mdl` set, which a view that draws it may describe.</param>
    /// <remarks>
    /// Its looping, static-prop flag and cycle rate are unknown, as a track never told any; the earlier model's are not this
    /// one's, and a view that draws it may say them (<see cref="Describe"/>). The pose parameters' looping stays with the
    /// history's shape, which only a model's facts resize.
    /// </remarks>
    public void FactsUnknown(int at, string model) =>
        Said(at, SaidBy(at) with
        {
            StaticProp = false, SequenceLoops = null, NoStudioHeader = false, Named = false, SequenceLooping = null, CycleRate = null,
            Unknown = model,
        });

    /// <summary>
    /// What the build had said by an arrival, its own included: the model in force there, which a change at it amends
    /// (D294 review 3: not the newest said, which an arrival out of order would copy from a later model); none before any.
    /// </summary>
    private ModelDescription SaidBy(int at) =>
        _described.Count > 0 && _described[0].At <= at ? BuiltAt(at) : ModelDescription.None;

    /// <summary>Whether the last model's <c>STUDIOHDR_FLAGS_STATIC_PROP</c> is set, as an instrument (<see cref="DescribedAt"/>).</summary>
    /// <remarks>
    /// **It exempts the model from the cycle history's reset, and the reason Valve gives is CPU rather
    /// than behaviour** (<c>c_baseanimating.cpp:4740</c>): *"It's important not to call Reset() on a
    /// static prop, because if we call Reset(), then the entity will stay in the interpolated entities
    /// list forever, wasting CPU."* Reproduced anyway, because the exemption's EFFECT is behavioural
    /// whatever its motive — a static-prop model keeps its older cycles across a sequence change.
    /// </remarks>
    public bool StaticPropModel => DescribedAt(int.MaxValue).StaticProp;

    /// <summary>Resets every interpolated history at an arrival, as `ResetLatched` does for a created entity (B871).</summary>
    /// <param name="at">The arrival tick, which is `Reset()`'s `gpGlobals->curtime`.</param>
    /// <remarks>
    /// **`C_BaseEntity::ResetLatched` is `Interp_Reset`: `Reset()` on every variable in the map** (`c_baseentity.cpp:5866-5884`),
    /// each `ClearHistory()` and three entries at `curtime` holding the values just unpacked (`interpolatedvar.h:740-751`).
    /// `PostDataUpdate` calls it for a created entity after the latch and the model (`c_baseentity.cpp:2612-2617`), so the
    /// latch's own stamp is discarded. The values are the last update's: what the latch just appended to each history.
    /// `C_BaseAnimating::ResetLatched` frees the IK state first (`c_baseanimating.cpp:4440-4449`), which a track holds none of.
    /// </remarks>
    public void ResetLatched(int at)
    {
        // A kept frame's targets read the histories this resets (B891 review 14, Sonnet).
        _frameTargets = null;

        // A trim's carries stay (B920 round 7): the velocity is read only while the bracket is still before every entry
        // kept, which a reset's new run never is, and a re-arm carried is the walk's own prefix up to the cut.
        if (_lastReceived is { } received)
        {
            _simulation.Reset(at, [received.X, received.Y, received.Z, received.Pitch, received.Yaw, received.Roll], PacketCurtime(at));
        }

        if (_keyframes.Count == 0)
        {
            return;
        }

        // **Every variable from the client's own value, `m_pValue`** (B876, B876 review 2): `Reset` makes it the last networked
        // value (`interpolatedvar.h:750`); for the controllers it carries `OnNewModel`'s overwrite. `Reset` does not arm a
        // variable (`m_bNeedsToInterpolate` is untouched, review 2). `Interp_Reset` walks the var map, so a predicted
        // entity's removed variables are not reset (review 3); the layers are.
        if (!Removed)
        {
            ResetAnimationVariables(at);
        }

        // Each stamped with the packet's curtime (B880 review 11, item 9).
        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            if (CurrentLife(element) is { } life)
            {
                life.History.Reset(at, life.Live, PacketCurtime(at));
                life.Live.CopyTo(life.Networked, 0);
            }
        }
    }

    /// <summary>`ResetLatched`'s reset of the cycle, pose parameters and controllers.</summary>
    private void ResetAnimationVariables(int at)
    {
        _animation.Reset(at, _cycleLive, PacketCurtime(at));
        _cycleNetworked = _cycleLive[0];

        ReadOnlySpan<float> pose = _poseLive.AsSpan(0, _poseParameters.Width);

        _poseParameters.Reset(at, PoseEntry(_poseLive, stackalloc float[_poseParameters.Width]), PacketCurtime(at));
        pose.CopyTo(_poseNetworked);

        ReadOnlySpan<float> controllers = _controllerLive.AsSpan(0, _controllers.Width);

        _controllers.Reset(at, controllers, PacketCurtime(at));
        controllers.CopyTo(_controllerNetworked);
    }

    /// <summary>Restarts the animating histories, as a new sequence does in the engine (B383).</summary>
    /// <param name="at">The tick the parity change arrived.</param>
    /// <remarks>
    /// **`C_BaseAnimating::PostDataUpdate`, and the trigger is a PARITY COUNTER**
    /// (<c>c_baseanimating.cpp:4738</c>):
    ///
    /// <code>
    /// // reset prev cycle if new sequence
    /// if (m_nNewSequenceParity != m_nPrevNewSequenceParity)
    /// {
    ///     MDLCACHE_CRITICAL_SECTION();
    ///     CStudioHdr *hdr = GetModelPtr();
    ///     if ( hdr &amp;&amp; !( hdr->flags() &amp; STUDIOHDR_FLAGS_STATIC_PROP ) )
    ///         m_iv_flCycle.Reset();
    /// }
    /// </code>
    ///
    /// **A counter, not a comparison of sequence numbers**, so it fires when the SAME animation is started
    /// again — `m_nNewSequenceParity = ( m_nNewSequenceParity + 1 ) &amp; EF_PARITY_MASK` in
    /// `ResetSequenceInfo` (<c>:5574</c>) — and does not fire on a renumber the server did not announce.
    /// A sequence comparison gets both of those wrong, and that comparison is what this project used.
    ///
    /// **Only the CYCLE is reset, not the pose parameters.** The engine names `m_iv_flCycle` alone, and the
    /// pose parameters keep interpolating across a sequence change.
    /// </remarks>
    public void SequenceRestarted(int at)
    {
        // A kept frame's targets read the cycle history this resets (B891 review 14, Sonnet).
        _frameTargets = null;

        if (DescribedAt(at) is { StaticProp: true } or { NoStudioHeader: true })
        {
            return;
        }

        // `m_pValue`, which `Reset` also makes the last networked value (`interpolatedvar.h:740-751`, B876 review 2), stamped
        // with the packet's curtime (B880 review 11, item 9).
        _animation.Reset(at, _cycleLive, PacketCurtime(at));
        _cycleNetworked = _cycleLive[0];
    }

    /// <summary>An update's controllers, as `PreDataUpdate` and the unpack leave `m_flEncodedController` (B876).</summary>
    /// <param name="stated">What the wire states now.</param>
    /// <param name="created">Whether this is the entity's first update, which restores nothing.</param>
    /// <param name="sent">Which elements the update carried.</param>
    /// <remarks>
    /// `Interp_RestoreToLastNetworked` on every update but a creation (<c>c_baseentity.cpp:2164-2167</c>) copies the last
    /// networked value back over the width (<c>interpolatedvar.h:682-686</c>); then the elements the update carried are
    /// written, a re-sent equal value as much as a changed one (review 1, B885).
    /// </remarks>
    private void ReceiveControllers(IReadOnlyList<float> stated, bool created, AnimationSent sent)
    {
        // Out of the var map, nothing restores it (review 3, `SetPredictable`).
        if (!created && !Removed)
        {
            _controllerNetworked.AsSpan(0, _controllers.Width).CopyTo(_controllerLive);
        }

        for (int element = 0; element < MaxStudioBoneControllers && element < stated.Count; element++)
        {
            if (sent.Controller(element))
            {
                _controllerLive[element] = stated[element];
            }
        }

        // **A track's first update seeds the last networked value with the whole state** (review 2): an entity the client
        // already held restores `m_LastNetworkedValue`, the last full value it received, baseline included — not zeros. A
        // creation's `ResetLatched` copies the same value right after.
        if (created)
        {
            _controllerLive.CopyTo(_controllerNetworked, 0);
        }
    }

    /// <summary>The cycle and the pose parameters, as `PreDataUpdate` and the unpack leave them (B876 review 2).</summary>
    /// <param name="pose">What the wire states now.</param>
    /// <param name="created">The track's first update, which restores nothing and seeds the last networked value.</param>
    /// <param name="sent">Which fields the update carried.</param>
    private void ReceiveAnimation(ScenePose pose, bool created, AnimationSent sent)
    {
        // Out of the var map, nothing restores them (review 3, `SetPredictable`).
        if (!created && !Removed)
        {
            _cycleLive[0] = _cycleNetworked;
            _poseNetworked.AsSpan(0, _poseParameters.Width).CopyTo(_poseLive);
        }

        if (sent.Cycle)
        {
            _cycleLive[0] = pose.Cycle;
        }

        // `m_nSequence` is a plain member, never restored: the entry's sequence is the state's (this project's component).
        _cycleLive[CycleSequence] = pose.Sequence;

        IReadOnlyList<float> stated = pose.PoseParameters;

        for (int element = 0; element < MaxStudioPoseParameters && element < stated.Count; element++)
        {
            if (sent.PoseParameter(element))
            {
                _poseLive[element] = stated[element];
            }
        }

        if (created)
        {
            _cycleNetworked = _cycleLive[0];
            _poseLive.CopyTo(_poseNetworked, 0);
        }
    }

    /// <summary>The latch of `m_iv_flCycle` and `m_iv_flPoseParameter` (B876 review 2): entries of the live values.</summary>
    /// <remarks>
    /// **The sequence rides beside the cycle, and it is this project's rather than Valve's.** The engine's cycle history is
    /// floats alone because it CLEARS the history when a sequence starts — `m_iv_flCycle.Reset()`
    /// (`c_baseanimating.cpp:4747`) — and a viewer that can scrub backwards cannot clear anything. So the entry records what
    /// was playing and `InterpolateCycle` refuses to blend across a change; B383 is what remains. `NoteChanged` compares the
    /// cycle alone, the engine's whole value.
    ///
    /// **The pose entry is what the client holds, up to the history's width**; the slots past it are zero there and read as
    /// zero here (B870), so they are not stored.
    /// </remarks>
    private void LatchAnimation(int changeTime, int received, int arrived)
    {
        bool cycleChanged = HeadDiffers(_animation, _cycleLive.AsSpan(0, 1));

        _animation.Add(changeTime, received, _cycleLive);
        _cycleNetworked = _cycleLive[0];
        _cycleWrites.Latched(arrived, _cycleLive.AsSpan(0, 1), cycleChanged);

        ReadOnlySpan<float> pose = _poseLive.AsSpan(0, _poseParameters.Width);
        bool poseChanged = HeadDiffers(_poseParameters, pose);

        _poseParameters.Add(changeTime, received, PoseEntry(_poseLive, stackalloc float[_poseParameters.Width]));
        pose.CopyTo(_poseNetworked);
        _poseWrites.Latched(arrived, pose, poseChanged);
    }

    /// <summary>`NoteChanged`'s test: an empty history, or a head whose bits differ (`interpolatedvar.h:633-639`).</summary>
    /// <remarks>Compared over the value's own width, an unstored trailing slot reading +0 as the history stores it.</remarks>
    private static bool HeadDiffers(InterpolatedHistory history, ReadOnlySpan<float> value)
    {
        int head = history.NewestReceivedBy(int.MaxValue);

        if (head < 0)
        {
            return true;
        }

        ReadOnlySpan<float> stored = history.ValuesAt(head);

        for (int index = 0; index < value.Length; index++)
        {
            int held = index < stored.Length ? BitConverter.SingleToInt32Bits(stored[index]) : 0;

            if (held != BitConverter.SingleToInt32Bits(value[index]))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The latch of `m_iv_flEncodedController`: an entry of the live value, which becomes the last networked one.</summary>
    /// <remarks>
    /// **No entry for a model that declares no controllers** (review 1): nothing reads the array then, so the history would
    /// be paid for and never drawn. The last networked value is kept all the same, which a later model's resize resets from.
    /// </remarks>
    private void LatchControllers(int changeTime, int received, int arrived)
    {
        ReadOnlySpan<float> live = _controllerLive.AsSpan(0, _controllers.Width);

        if (_declaredControllers is not 0)
        {
            bool changed = HeadDiffers(_controllers, live);

            _controllers.Add(changeTime, received, live);
            _controllerWrites.Latched(arrived, live, changed);
        }

        live.CopyTo(_controllerNetworked);
    }

    /// <summary>The arrivals that put the entity on `g_InterpolationList`, ascending (review 3, item 7).</summary>
    /// <remarks>
    /// `AddToInterpolationList` is called by a latch (`OnLatchInterpolatedVariables`, <c>c_baseentity.cpp:2832-2835</c>)
    /// and by `OnNewModel` (<c>c_baseanimating.cpp:1156-1157</c>), each under `ShouldInterpolate()`; the watcher's
    /// `cl_interp_all` keeps a listed entity listed (<see cref="StillListed"/>, item 5).
    /// </remarks>
    private readonly List<int> _listings = [];

    /// <summary>Notes an `AddToInterpolationList` at an arrival.</summary>
    private void List(int at)
    {
        int index = _listings.BinarySearch(at);

        if (index < 0)
        {
            _listings.Insert(~index, at);
            ForgetListedAnswers();
        }
    }

    /// <summary>
    /// When a variable armed at <paramref name="armed"/> is first interpolated (review 3, item 7): at once when the entity is
    /// on the interpolation list then, else at the next listing — or null when none has come by <paramref name="now"/>.
    /// </summary>
    /// <remarks>
    /// **An arm is not a listing.** `Interp_Interpolate` runs only for a listed entity (`C_BaseEntity::Interpolate` from
    /// `ProcessInterpolatedList`), and the entity leaves the list on the first frame every armed variable reports no more
    /// changes (<c>c_baseentity.cpp:2925-2928</c>). An `AddVar` re-arm — a layer resize, prediction ending, a client-side
    /// animation flip — on an entity that had left writes nothing until something lists it again: the live value draws.
    /// A latch always lists, so its arm is its own.
    /// </remarks>
    /// <param name="writes">The variable's record, which may carry the answer across a trim (item 5).</param>
    /// <param name="armed">The arming.</param>
    /// <param name="now">The tick being played.</param>
    /// <param name="schedule">The schedule the frames run under.</param>
    private int? EffectiveArm(LiveValue? writes, int armed, int now, InterpolationSchedule schedule)
    {
        // The carry holds for every prefix of the track's own schedule, which is what `At` samples under (review 4, item 2).
        if (writes?.Carried is { } carried && carried.Arm == armed && IsOwn(schedule))
        {
            if (carried.Effective is { } before)
            {
                return before;
            }
        }
        else if (writes is null && _carriedArms?.TryGetValue(armed, out (int? First, bool Listed, int Cut) kept) == true &&
            (IsOwn(schedule) || kept.Listed))
        {
            // A latch that listed is its own arm under any schedule (B920 round 12, the foreign schedule): only the
            // still-listed question asks one. With none by the walk's checkpoint, the first listing after the cut, which
            // the trim kept (B920 lead's review, item 1); the untrimmed walk found none through the cut itself.
            if (kept.First is not { } first)
            {
                return NextListingFrameAfter(kept.Cut, now);
            }

            return first <= now ? first : null;
        }
        else if (ListingAt(armed) || StillListed(armed, schedule))
        {
            return armed;
        }

        return NextListingFrameAfter(armed, now);
    }

    /// <summary>
    /// A var-map variable's latest change at a trim's cut, and its <see cref="EffectiveArm"/> under the track's own
    /// schedule then, with no bound (B920 round 8, item 3): the listings that answer it are dropped. And whether its
    /// own latch listed, which no schedule changes.
    /// </summary>
    private Dictionary<int, (int? First, bool Listed, int Cut)>? _carriedArms;

    /// <summary>
    /// Whether the entity is still on `g_InterpolationList` when a variable is armed at <paramref name="armed"/>: under the
    /// watcher's `cl_interp_all` any earlier listing keeps it there (`bNoMoreChanges = 0`, <c>c_baseentity.cpp:2869-2870</c>),
    /// else only while something in the var map was still interpolating on the frame before (B876 review 3, item 5).
    /// </summary>
    /// <remarks>
    /// **Not across a pause** (B920 round 16): a paused frame takes the entity off the list whatever is armed
    /// (<see cref="OffTheListAfterAPause"/>), and only a listing latch puts it back.
    /// </remarks>
    private bool StillListed(int armed, InterpolationSchedule schedule) =>
        Clock.LastUnpausedAtOrBefore(armed - 1) == armed - 1 && !OffTheListAfterAPause(armed - 1) &&
        (schedule.InterpolateAll
            ? LastListingFrameAtOrBefore(armed - 1) is not null
            : InterpolatingThrough(armed - 1, schedule));

    /// <summary>
    /// `ShouldInterpolate()` at the per-frame client-side latch that ends a frame, under the state the frame's updates
    /// left (B891 merge forward; bound by the timeline). Null asks <see cref="ShouldInterpolateAt"/> of the tick.
    /// </summary>
    internal Func<int, bool>? ShouldInterpolateAfterFrameAt { get; set; }

    /// <summary>
    /// `ShouldInterpolate()` at an arrival, which the timeline answers once every track is built (B876 review 3,
    /// item 5); null — a track sampled on its own — takes it as true. **Per latch where one tick has several updates**
    /// (B876 review 5, A5): each `PostDataUpdate` asks under the state the update before it left, so the second
    /// argument names the latch's states (<see cref="ListingLatch"/>); null asks of the tick's newest update, as one
    /// update a tick is.
    /// </summary>
    internal Func<int, ListingLatch?, bool>? ShouldInterpolateAt
    {
        get => Volatile.Read(ref _listingAnswers)?.Asked;
        set => Volatile.Write(ref _listingAnswers, value is null ? null : new ListingAnswers(value));
    }

    /// <summary>
    /// The predicate and its answers as ONE object (B876 review 5, B7, Sonnet 8): a rebind or a forget replaces both at
    /// once, so a sampler that read one never pairs it with the other's — an old predicate's answer under a new binding.
    /// </summary>
    private ListingAnswers? _listingAnswers;

    /// <summary>`ShouldInterpolate()` and its answers by arrival, made on first use (a track never asked carries none).</summary>
    private sealed class ListingAnswers(Func<int, ListingLatch?, bool> asked)
    {
        private ConcurrentDictionary<int, bool>? _answers;

        public Func<int, ListingLatch?, bool> Asked { get; } = asked;

        public ConcurrentDictionary<int, bool> Answers
        {
            get
            {
                if (Volatile.Read(ref _answers) is { } answers)
                {
                    return answers;
                }

                ConcurrentDictionary<int, bool> made = new();
                return Interlocked.CompareExchange(ref _answers, made, null) ?? made;
            }
        }
    }

    /// <summary>One latch's states, by absolute keyframe index: the one it asks under, and its own (B876 review 5, A5).</summary>
    /// <param name="Before">The keyframe the update before left, or −1 for none.</param>
    /// <param name="After">The keyframe holding this update's state (<paramref name="Before"/> when it restated it).</param>
    /// <param name="BeforeFacts">
    /// The identity the update before left — the model and parent the latch's question reads — or null for none (C5): kept
    /// per update, since a second packet at one tick restamps the tick's facts.
    /// </param>
    /// <param name="AfterFacts">The identity this update left.</param>
    /// <param name="NewModel">
    /// Whether this is `OnNewModel`'s question rather than the latch's (C5; <c>c_baseanimating.cpp:1156-1158</c>): asked
    /// inside `SetModelPointer` after the new model is set and before its `UpdateVisibility` (<c>c_baseentity.cpp:1782-1791</c>),
    /// so the model clause reads <paramref name="AfterFacts"/> and `IsVisible()` still the state before.
    /// </param>
    /// <param name="Read">
    /// The commands read through the update's packet (<see cref="LocalVisionHistory.Reads"/>), 0 with no grid: which packet
    /// of a tick it came in, so a parent's latch walks a child as of that packet (B876 review 6, R9).
    /// </param>
    internal readonly record struct ListingLatch(
        int Before, int After, ScenePropFacts? BeforeFacts = null, ScenePropFacts? AfterFacts = null, bool NewModel = false, int Read = 0);

    /// <summary>The track's last update: its arrival, its latch's states, and whether it listed.</summary>
    private (int At, ListingLatch Latch, bool Listed) _lastUpdate = (int.MinValue, default, false);

    /// <summary>
    /// Each `OnNewModel` listing's own question (C5): the update's latch states it was asked under, null where no update
    /// came at that tick, and whether that update's latch listed too — the two are asked separately.
    /// </summary>
    private Dictionary<int, (ListingLatch? Latch, bool LatchListed)>? _newModelListings;

    /// <summary>
    /// The listing latches of each arrival that held more than one update (A5), made on the first such tick: two
    /// `AddToInterpolationList` questions there, each under its own previous state, and a refusal removes nothing.
    /// </summary>
    private Dictionary<int, List<ListingLatch>>? _latchesAtOneTick;

    /// <summary>Records an update's latch, splitting a tick that holds a second update into its latches.</summary>
    private void NoteUpdateLatch(int arrived, int before, int after, bool listed)
    {
        // The timeline stamps the facts before the update's `Add`, so the tick's newest are this update's (C5).
        ListingLatch latch = new(
            before, after, _lastUpdate.At == int.MinValue ? null : _lastUpdate.Latch.AfterFacts, _facts.Count > 0 ? FactsAt(arrived) : null,
            Read: Grid?.Reads ?? 0);

        // **Each update's packet, where a tick has several** (R9): kept for a second update of the track at the tick, or for
        // one not in the tick's first packet; an update with none kept came in the first (<see cref="UpdatesAt"/>).
        if (_lastUpdate.At == arrived || (Grid is { } grid && latch.Read > FirstReadAt(grid, arrived)))
        {
            Dictionary<int, List<ListingLatch>> bursts = _updatesInBursts ??= [];

            if (!bursts.TryGetValue(arrived, out List<ListingLatch>? updates))
            {
                updates = _lastUpdate.At == arrived ? [_lastUpdate.Latch] : [];
                bursts[arrived] = updates;
            }

            updates.Add(latch);
        }

        if (_lastUpdate.At == arrived)
        {
            Dictionary<int, List<ListingLatch>> ticks = _latchesAtOneTick ??= [];

            if (!ticks.TryGetValue(arrived, out List<ListingLatch>? latches))
            {
                latches = _lastUpdate.Listed ? [_lastUpdate.Latch] : [];
                ticks[arrived] = latches;
            }

            if (listed)
            {
                latches.Add(latch);
            }

            ForgetListedAnswers();
        }

        // A model set before this update's latch (a TF weapon's, B876 item 7) asked its `OnNewModel` question first — under
        // this update's states, the one before for `IsVisible()` (B876 review 6, R9; C5), which only now are known.
        if (_newModelListings is { } models && models.TryGetValue(arrived, out (ListingLatch? Latch, bool LatchListed) asked)
            && (listed || asked.Latch is null))
        {
            models[arrived] = (asked.Latch ?? latch with { NewModel = true }, asked.LatchListed || listed);
            ForgetListedAnswers();
        }

        _lastUpdate = (arrived, latch, listed);
    }

    /// <summary>Every update of a tick that held more than one packet's, by arrival, in packet order (R9); made on the first.</summary>
    private Dictionary<int, List<ListingLatch>>? _updatesInBursts;

    /// <summary>The read of a tick's first command on <paramref name="grid"/>.</summary>
    internal static int FirstReadAt(LocalVisionHistory grid, int tick) => grid.ReadsThrough(tick - 1) + 1;

    /// <summary>
    /// This track's updates at <paramref name="at"/> in packet order, each with its packet's read (R9): the kept ones, or
    /// the one update of the tick, which came in its first packet (<paramref name="first"/>) — its latch null, the
    /// tick's newest. Empty with no update there.
    /// </summary>
    internal IEnumerable<(int Read, ListingLatch? Latch)> UpdatesAt(int at, int first)
    {
        if (_updatesInBursts?.TryGetValue(at, out List<ListingLatch>? updates) == true)
        {
            foreach (ListingLatch update in updates)
            {
                yield return (update.Read, update);
            }
        }
        else if (UpdatedAt(at))
        {
            yield return (first, null);
        }
    }

    /// <summary>A keyframe's tick and pose by absolute index, or null for one dropped or none (A5).</summary>
    internal (int Tick, ScenePose Pose)? KeyframeAt(int index) =>
        index >= _keyframes.Dropped && index < _keyframes.Count ? _keyframes[index] : null;

    /// <summary>
    /// The answers a trim carried for the listing at or before its cut (A4, Gemini 1), whose question reads states the trim
    /// drops; never forgotten by a rebind, since nothing after the trim can ask it again.
    /// </summary>
    private Dictionary<int, bool>? _carriedListings;

    /// <summary>
    /// Answers the newest listing at or before <paramref name="cut"/> while every track still holds what it reads (A4):
    /// `Builder.Trim` calls this for every track before trimming any, since the question walks the move children.
    /// </summary>
    internal void CarryListingAt(int cut)
    {
        int index = _listings.BinarySearch(cut);
        index = index >= 0 ? index : ~index - 1;

        if (index >= 0 && ShouldInterpolateAt is not null && _carriedListings?.ContainsKey(_listings[index]) != true)
        {
            (_carriedListings ??= [])[_listings[index]] = ListingCounts(_listings[index]);
        }
    }

    /// <summary>
    /// `ShouldInterpolate()` at each listing arrival, asked once (B876 item 10): the timeline's answer walks the move
    /// children, and a chain of unlisted arms asks it again at every level. Fixed once bound; forgotten when the predicate,
    /// the listings or a trim change. Concurrent because two threads may sample one track; made on first use and dropped
    /// to forget, so a track never asked — and every checkpoint copy taken after a trim — carries none.
    /// </summary>
    private void ForgetListedAnswers()
    {
        if (Volatile.Read(ref _listingAnswers) is { } bound)
        {
            Volatile.Write(ref _listingAnswers, new ListingAnswers(bound.Asked));
        }
    }

    /// <summary>
    /// `ShouldInterpolate()` at a listing arrival, memoised; unbound, true. At a tick of several updates, any latch that
    /// listed lists (A5); a trim's carried answer stands (A4).
    /// </summary>
    private bool ListingCounts(int at)
    {
        // One read: the predicate and the answers it made (B7).
        if (Volatile.Read(ref _listingAnswers) is not { } bound)
        {
            return true;
        }

        if (_carriedListings is { } carried && carried.TryGetValue(at, out bool kept))
        {
            return kept;
        }

        return bound.Answers.GetOrAdd(at, AskedAt, (bound.Asked, _latchesAtOneTick, _newModelListings));

        static bool AskedAt(
            int tick,
            (Func<int, ListingLatch?, bool> Asked, Dictionary<int, List<ListingLatch>>? Split,
                Dictionary<int, (ListingLatch? Latch, bool LatchListed)>? Models) state)
        {
            (ListingLatch? Latch, bool LatchListed)? model = state.Models is { } models
                && models.TryGetValue(tick, out (ListingLatch? Latch, bool LatchListed) found) ? found : null;

            // **`OnNewModel`'s question is its own** (C5): asked after the latch's, under the new model.
            if (model is { } own && (own.Latch is { } newModel ? state.Asked(tick, newModel) : state.Asked(tick, null)))
            {
                return true;
            }

            if (model is { LatchListed: false })
            {
                return false;
            }

            if (state.Split is null || !state.Split.TryGetValue(tick, out List<ListingLatch>? latches))
            {
                return state.Asked(tick, null);
            }

            foreach (ListingLatch latch in latches)
            {
                if (state.Asked(tick, latch))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>Whether an `AddToInterpolationList` call at an arrival listed the entity: it was made, under `ShouldInterpolate`.</summary>
    internal bool ListedAt(int at) => _listings.BinarySearch(at) >= 0 && ListingCounts(at);

    /// <summary>
    /// Whether the entity is on `g_InterpolationList` on the frame at a tick (B876 item 7): the newest latch at or before
    /// it listed it, or it was still on the list when that latch came. Nothing else asks `ShouldInterpolate` between
    /// latches — `ProcessInterpolatedList` walks the list as it stands (<c>c_baseentity.cpp:3123-3137</c>) — and an entity
    /// off it by the frame has stopped on its newest values, which holding draws the same.
    /// </summary>
    internal bool OnTheListAt(double tick, InterpolationSchedule schedule)
    {
        int frame = (int)Math.Floor(tick);
        int index = _listings.BinarySearch(frame);
        index = index < 0 ? ~index - 1 : index;
        int newest = index >= 0 ? _listings[index] : int.MinValue;

        // A latch at or after the newest arrival listed it, a client-side one included (round 6, item 3); else it was
        // still on the list when a refused arrival came.
        return LastListingFrameAtOrBefore(frame) is { } listed && (listed >= newest || StillListed(newest, schedule));
    }

    /// <summary>The last listing at or before a tick, or null.</summary>
    private int? LastListingAtOrBefore(int tick)
    {
        int index = _listings.BinarySearch(tick);

        for (index = index < 0 ? ~index - 1 : index; index >= 0; index--)
        {
            if (ListingCounts(_listings[index]))
            {
                return _listings[index];
            }
        }

        return null;
    }

    /// <summary>The first listing after a tick, or null.</summary>
    private int? NextListingAfter(int tick)
    {
        int index = _listings.BinarySearch(tick == int.MinValue ? tick : tick + 1);

        for (index = index < 0 ? ~index : index; index < _listings.Count; index++)
        {
            if (ListingCounts(_listings[index]))
            {
                return _listings[index];
            }
        }

        return null;
    }

    /// <summary>
    /// Whether any variable in the var map was still being interpolated on the frame at <paramref name="frame"/> — so the
    /// entity was still on the list after it (review 3, item 7).
    /// </summary>
    /// <remarks>
    /// **Each frame answered once per question** (B876 item 10): every variable an unlisted arm re-armed asks the same
    /// of the frame before it, so a chain of unlisted resizes branched once per element per level. Kept per thread for one
    /// outermost call, so nothing it holds outlives a change to the track. The frames strictly fall, so the depth is the
    /// chain's length. ponytail: recursion depth = unlisted chain length; an explicit stack if a real chain ever nears it.
    /// </remarks>
    private bool InterpolatingThrough(int frame, InterpolationSchedule schedule) => ThroughMemo.Answer(this, frame, schedule);

    /// <summary><see cref="InterpolatingThrough"/>'s per-thread memo, cleared at each outermost call.</summary>
    private static class ThroughMemo
    {
        [ThreadStatic]
        private static Dictionary<(ScenePropTrack, int, InterpolationSchedule), bool>? t_answers;

        [ThreadStatic]
        private static int t_depth;

        public static bool Answer(ScenePropTrack track, int frame, InterpolationSchedule schedule)
        {
            Dictionary<(ScenePropTrack, int, InterpolationSchedule), bool> memo = t_answers ??= [];

            if (t_depth == 0)
            {
                memo.Clear();
            }

            if (memo.TryGetValue((track, frame, schedule), out bool known))
            {
                return known;
            }

            t_depth++;

            try
            {
                known = track.InterpolatingThroughOnce(frame, schedule);
            }
            finally
            {
                t_depth--;
            }

            // Cleared as the outermost call returns, not at the next one (review 5, Fable 4): a sampling thread kept every
            // track of a closed demo alive through its last memo.
            if (t_depth == 0)
            {
                memo.Clear();
            }
            else
            {
                memo[(track, frame, schedule)] = known;
            }

            return known;
        }
    }

    private bool InterpolatingThroughOnce(int frame, InterpolationSchedule schedule)
    {
        if (LastListingFrameAtOrBefore(frame) is null)
        {
            return false;
        }

        // `m_iv_vecOrigin` and `m_iv_angRotation`: armed only by a latch that changed them — interpolated from the first
        // listing at or after it (B876 review 5, B1: a refused latch arms without listing, item 7).
        foreach (HistoryVariable variable in (ReadOnlySpan<HistoryVariable>)[OriginVariable, AnglesVariable])
        {
            if (_simulation.LatestChange(frame, variable.First, variable.Count) is { } changed &&
                EffectiveArm(null, changed, frame, schedule) is { } from &&
                SettleFrame(_simulation, from, frame, schedule, variable) is null)
            {
                return true;
            }
        }

        // A client-side-animated cycle is `EXCLUDE_AUTO_INTERPOLATE`, past `m_nInterpolatedEntries`; a predicted entity's
        // animation variables are out of the map.
        bool removed = RemovedAt(frame);

        return (!removed && !CycleExcludedAt(frame) && Unsettled(_animation, _cycleWrites, CycleVariable)) ||
            (!removed && Unsettled(_poseParameters, _poseWrites, WholeVariable)) ||
            (!removed && _declaredControllers is not 0 && Unsettled(_controllers, _controllerWrites, WholeVariable)) ||
            LayersUnsettled();

        bool Unsettled(InterpolatedHistory history, LiveValue writes, HistoryVariable variable, LayerLife? layer = null, int element = -1) =>
            writes.ArmedBy(frame) is { } armed && EffectiveArm(writes, armed, frame, schedule) is { } from &&
            SettleFrameOf(history, variable, layer, element, from, frame, schedule) is null;

        bool LayersUnsettled()
        {
            for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
            {
                if (LifeAt(element, frame) is { } life && Unsettled(life.History, life.Writes, WholeVariable, life, element))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Whether the entity follows another at a tick: `BaseInterpolatePart1` returns `INTERPOLATE_STOP` for
    /// `IsFollowingEntity() || !IsInterpolationEnabled()` before `Interp_Interpolate` (<c>c_baseentity.cpp:2845-2850</c>),
    /// so none of its variables is ever interpolated (review 3, item 7; B863 for the origin).
    /// </summary>
    /// <remarks>
    /// `IsFollowingEntity` is `IsEffectActive( EF_BONEMERGE ) &amp;&amp; GetMoveType() == MOVETYPE_NONE &amp;&amp; GetMoveParent()`
    /// (<c>c_baseentity.cpp:3176-3179</c>): all three terms, the move type the wire's (item 5, <see cref="MoveType"/>).
    /// `IsInterpolationEnabled` is the client's `cl_interpolate`, on for a viewer.
    /// </remarks>
    internal bool FollowingAt(int now) => FactsAt(now) is { BoneMerged: true, AttachedTo: not null, MoveType: MoveTypeNone };

    /// <summary><c>MOVETYPE_NONE</c> (<c>const.h</c>).</summary>
    private const int MoveTypeNone = 0;

    /// <summary>
    /// The arrivals at which the cycle, pose parameters and controllers left the var map (true) or came back (false),
    /// ascending (review 3).
    /// </summary>
    private readonly List<(int At, bool Removed)> _removals = [];

    /// <summary>Whether the animation variables are out of the var map now: the last <see cref="SetPredictable"/>'s.</summary>
    private bool Removed => _removals.Count > 0 && _removals[^1].Removed;

    /// <summary>Whether the animation variables were out of the var map at a tick (review 3).</summary>
    private bool RemovedAt(int now)
    {
        for (int index = _removals.Count - 1; index >= 0; index--)
        {
            if (_removals[index].At <= now)
            {
                return _removals[index].Removed;
            }
        }

        return false;
    }

    /// <summary>
    /// `C_BaseAnimating::SetPredictable` → `UpdateRelevantInterpolatedVars` (review 3, item 1), after the update the build
    /// last added: what `CheckInitPredictable` (<c>c_baseentity.cpp:2622</c>) and a TF weapon's `ShutdownPredictable`
    /// (<c>tf_weaponbase.cpp:3509-3512</c>) left `GetPredictable()`.
    /// </summary>
    /// <param name="predictable">Whether the entity is predicted after the update.</param>
    /// <remarks>
    /// **Predicted, the cycle, pose parameters and controllers leave the var map** (`RemoveBaseAnimatingInterpolatedVars`,
    /// <c>c_baseanimating.cpp:898-912</c>): nothing restores them before an update (`Interp_RestoreToLastNetworked` walks the
    /// map, <c>c_baseentity.cpp:816-835</c>), nothing resets or interpolates them, and the latch never runs for a predicted
    /// entity (<c>:2579</c>) — so the live value persists across updates and draws. **No longer predicted, they come back**
    /// through `AddVar` (<c>:6370-6417</c>), armed (`m_bNeedsToInterpolate = true`), with the histories and the last
    /// networked values they had. The layers are never removed: their watchers are not in that list.
    /// </remarks>
    internal void SetPredictable(bool predictable)
    {
        // The engine's `SetPredictable` is reached only through these two (review 3); an unchanged state is no call.
        if (_updates.Count > 0)
        {
            Predict(predictable, _updates[^1].Last);
        }
    }

    /// <summary><see cref="SetPredictable"/> at an arrival: `UpdateRelevantInterpolatedVars` under the new prediction.</summary>
    private void Predict(bool predictable, int at)
    {
        // An unchanged prediction is no `SetPredictable` call (review 3), so nothing re-asks the model either.
        if (predictable == _predicted)
        {
            return;
        }

        _predicted = predictable;
        Relevant(predictable || HoldsNoModel, at);
    }

    /// <summary>`GetPredictable()` as the last <see cref="Predict"/> left it.</summary>
    private bool _predicted;

    /// <summary>
    /// Whether the client holds the NULL model pointer: <see cref="HeldModel"/> set empty by the build. Null — never set, a
    /// track sampled on its own — is a model held (B876 item 8).
    /// </summary>
    private bool HoldsNoModel => HeldModel is { Length: 0 };

    /// <summary>
    /// `UpdateRelevantInterpolatedVars` (`c_baseanimating.cpp:872-884`): the cycle, pose parameters and controllers out of
    /// the var map when predicted or holding no model, else in it — re-added armed by `AddVar` when they were out.
    /// </summary>
    private void Relevant(bool removed, int at)
    {
        if (removed == Removed)
        {
            return;
        }

        bool predictable = removed;
        _removals.Add((at, predictable));

        if (predictable)
        {
            _cycleWrites.Removed(at, _cycleLive.AsSpan(0, 1));
            _poseWrites.Removed(at, _poseLive.AsSpan(0, _poseParameters.Width));
            _controllerWrites.Removed(at, _controllerLive.AsSpan(0, _controllers.Width));
            return;
        }

        _cycleWrites.Armed(at);
        _poseWrites.Armed(at);
        _controllerWrites.Armed(at);
    }

    /// <summary>
    /// `GetPredictable()` from the owner this track holds: a TF weapon is predicted while the local player owns it
    /// (`CTFWeaponBase::ShouldPredict`, `tf_weaponbase.cpp:3433-3441`) and `cl_predict` is on (`CheckInitPredictable`,
    /// `c_baseentity.cpp:2674-2713`). Asked before an update's owner is taken, for its latch, and after, for the var map
    /// (B876 reviews 2-3).
    /// </summary>
    /// <param name="clientPredicts">Whether the recording's client predicts at all.</param>
    /// <param name="recorderSlot">The recorder's player slot, or null for none.</param>
    internal bool PredictedFor(bool clientPredicts, int? recorderSlot) =>
        PredictsForItsOwner && clientPredicts && recorderSlot is { } slot && OwnedBy == slot + 1;

    /// <summary>The live values an update left that latched none of them (B876 reviews 1-2, B876 review 2).</summary>
    private void NoteUnlatched(int arrived)
    {
        _cycleWrites.Wrote(arrived, _cycleLive.AsSpan(0, 1));
        _poseWrites.Wrote(arrived, _poseLive.AsSpan(0, _poseParameters.Width));

        if (_declaredControllers is not 0)
        {
            _controllerWrites.Wrote(arrived, _controllerLive.AsSpan(0, _controllers.Width));
        }

        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            if (CurrentLife(element) is { } life)
            {
                life.Writes.Wrote(arrived, life.Live);
            }
        }
    }

    /// <summary>An update's overlay vector: the resize, the restore and the fields the update carried (B876).</summary>
    /// <param name="stated">The elements the wire states now.</param>
    /// <param name="arrived">The arrival.</param>
    /// <param name="created">The track's first update, which seeds the last networked value with the whole state (review 2).</param>
    /// <param name="sent">Which fields the update carried.</param>
    /// <remarks>
    /// The restore runs in `PreDataUpdate`, before the unpack (<c>c_baseentity.cpp:2164-2167</c>); the resize runs in the
    /// unpack, from the vector's length proxy, before the elements' fields (`ResizeAnimationLayerCallback`,
    /// <c>c_baseanimatingoverlay.cpp:67-111</c>) — so a new element is restored from nothing, holds the constructor's zeros
    /// (`C_AnimationLayer::Reset`, `client/animationlayer.h:64-76`; the order as <see cref="EntityState.AnimationLayerElements"/>
    /// reads an unset one), and takes the fields the update carried. A creation's elements are all new.
    /// </remarks>
    private void ReceiveLayers(IReadOnlyList<SceneAnimationLayer> stated, int arrived, bool created, AnimationSent sent)
    {
        int count = Math.Min(stated.Count, SceneAnimationLayers.MaximumOverlays);
        Span<float> now = stackalloc float[LayerComponents];

        // **A resize removes and re-adds every surviving watcher** (`c_baseanimatingoverlay.cpp:84-108`): `RemoveVar` drops
        // the map entry and `AddVar` makes a new one with `m_bNeedsToInterpolate = true` (`c_baseentity.cpp:6404`), so
        // every element interpolates again; the histories themselves survive (review 2).
        bool resized = count != _layerCount;

        _layerCount = count;

        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            LayerLife? life = CurrentLife(element);

            if (element >= count)
            {
                if (life is not null)
                {
                    life.Until = arrived;
                }

                continue;
            }

            if (life is null)
            {
                life = new LayerLife(arrived);
                (_layerLives[element] ??= []).Add(life);
            }
            else
            {
                life.Networked.CopyTo(life.Live, 0);
            }

            if (resized)
            {
                life.Writes.Armed(arrived);
            }

            LayerEntry(stated[element], now);

            for (int field = 0; field < LayerComponents; field++)
            {
                if (sent.Layer(element, field))
                {
                    life.Live[field] = now[field];
                }
            }

            // The track's first update: the client's last networked value is the whole state (review 2, as the controllers).
            if (created)
            {
                life.Live.CopyTo(life.Networked, 0);
            }
        }
    }

    /// <summary>How many `m_AnimOverlay` elements the last update stated, for the resize test (review 2).</summary>
    private int _layerCount;

    /// <summary>The latch of every live element's `CInterpolatedVar&lt; C_AnimationLayer &gt;` (B876).</summary>
    private void LatchLayers(int changeTime, int received, int arrived)
    {
        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            if (CurrentLife(element) is not { } life)
            {
                continue;
            }

            bool changed = HeadDiffers(life.History, life.Live);

            life.History.Add(changeTime, received, life.Live);
            life.Live.CopyTo(life.Networked, 0);
            life.Writes.Latched(arrived, life.Live, changed);

            float sequence = life.Live[LayerSequence];

            if (life.LatchedSequence is { } last && (int)last != (int)sequence)
            {
                life.SequenceChanges.Add(received);
            }

            life.LatchedSequence = sequence;
        }
    }

    /// <summary>The element's watcher now, or null when the vector does not reach it.</summary>
    private LayerLife? CurrentLife(int element) =>
        _layerLives[element] is { Count: > 0 } lives && lives[^1].Until == int.MaxValue ? lives[^1] : null;

    /// <summary>The element's watcher at a tick, or null when the vector did not reach it then.</summary>
    private LayerLife? LifeAt(int element, int now)
    {
        if (_layerLives[element] is not { } lives)
        {
            return null;
        }

        for (int index = lives.Count - 1; index >= 0; index--)
        {
            if (lives[index].From <= now)
            {
                return now < lives[index].Until ? lives[index] : null;
            }
        }

        return null;
    }

    /// <summary>A layer as a history entry: sequence, cycle, prev cycle, weight, order.</summary>
    private static void LayerEntry(SceneAnimationLayer layer, Span<float> into)
    {
        into[LayerSequence] = layer.Sequence;
        into[LayerCycle] = layer.Cycle;
        into[LayerPrevCycle] = layer.PrevCycle;
        into[LayerWeight] = layer.Weight;
        into[LayerOrder] = layer.Order;
    }

    /// <summary>The controllers drawn at a moment: `m_iv_flEncodedController` interpolated (B876).</summary>
    /// <remarks>
    /// **Not for a model that declares none**, which nothing reads (review 1): the wire's value is returned untouched. And
    /// **the live value once the history has stopped** (<see cref="LiveValue"/>).
    /// </remarks>
    private IReadOnlyList<float> ControllersAt(
        double tick, InterpolationSchedule schedule, FrameTargets targets, IReadOnlyList<float> stated)
    {
        if (_declaredControllers is 0 || stated.Count == 0)
        {
            return stated;
        }

        // The frame's target, computed once with the other variables' (`TargetsAt`).
        double target = targets.Controllers;
        int? floor = targets.ControllersFloor;
        int now = (int)Math.Floor(tick);
        Bracketing? pair = _controllers.Bracket(target, now);

        if (LiveDrawn(_controllers, _controllerWrites, pair, now, schedule, WholeVariable) is { } update)
        {
            // Merged once per update drawn, not per frame (review 2): the model's width from the live value, the rest stated.
            return _drawnControllers.Merge(
                update, LiveValues(_controllers, _controllerWrites, update), _controllers.Width, stated);
        }

        return ArrayBetween(_controllers, _controllerLoops, stated, pair, Fraction(_controllers, pair, target), floor);
    }

    /// <summary>The live value a variable draws when its interpolation is not writing it, or null when it is (B876 reviews 1-2).</summary>
    /// <param name="history">The variable's history.</param>
    /// <param name="writes">Its arming and live writes.</param>
    /// <param name="pair">Its bracket at the frame's target.</param>
    /// <param name="now">The tick being played.</param>
    /// <param name="schedule">The schedule, whose frame-by-frame targets decide when the variable settled.</param>
    /// <param name="variable">The history's components that are this variable.</param>
    /// <returns>
    /// The arrival of the newest update, whose live value (<see cref="LiveValues"/>) draws, when the interpolation is not
    /// writing the variable and that update came after it stopped; else null.
    /// </returns>
    /// <remarks>
    /// **An empty history never writes** (`if (!GetInterpolationInfo( … )) return`, <c>interpolatedvar.h:973-974</c>), so
    /// the live value draws from the first update. Otherwise the variable is interpolated from its latest arming
    /// (<see cref="LiveValue"/>) until the first frame that finds no more changes — each frame under its own schedule, as
    /// <see cref="SettleFrame"/> walks and memoizes them — and that frame writes the history's value once more; an update
    /// arriving after it is drawn live until the next arming. **Latched or not** (review 3, Fable): a latch that changed
    /// nothing arms nothing (`interpolatedvar.h:633-639`, `c_baseentity.cpp:2828-2829`), so its value — the history's head —
    /// draws as an unlatched write's does, where sampling the history bent a spline through an older entry (B864's case).
    /// **A predicted entity's** cycle, pose parameters and controllers are out of the var map altogether
    /// (`RemoveBaseAnimatingInterpolatedVars`, <c>c_baseanimating.cpp:898-912</c>): the live value draws, from the update
    /// that made it predictable (<see cref="SetPredictable"/>). The layers stay in the map.
    /// </remarks>
    /// <param name="layer">A layer element's watcher, which prediction leaves in the map and settles by its own rule; else null.</param>
    /// <param name="element">The layer element.</param>
    private int? LiveDrawn(
        InterpolatedHistory history, LiveValue writes, Bracketing? pair, int now, InterpolationSchedule schedule, HistoryVariable variable,
        LayerLife? layer = null, int element = -1)
    {
        bool removable = layer is null;

        // A latch's value is its history entry; before a trim's cut that entry may be gone, and nothing asked there is drawn.
        if (NewestUpdateAtOrBefore(now) is not { } update || !writes.NotedBy(update) ||
            (writes.LiveAt(update) is null && history.NewestReceivedBy(update) < 0))
        {
            return null;
        }

        // Not interpolated at all: removed by prediction, following another entity, nothing to bracket, never armed, or armed
        // while the entity was off the interpolation list and not listed since (review 3, item 7).
        if ((removable && RemovedAt(now)) || FollowingAt(now) || pair is null || writes.ArmedBy(now) is not { } armed ||
            EffectiveArm(writes, armed, now, schedule) is not { } from)
        {
            return update;
        }

        int? settled = SettleFrameOf(history, variable, layer, element, from, now, schedule);

        // **A back-step re-arms a settled variable** (B920 round 12, the engine model's seed 11; B897):
        // `Interp_Interpolate` sets every watcher's `m_bNeedsToInterpolate` on a listed frame whose curtime fell below
        // the last (`c_baseentity.cpp:861-873`), and it is interpolated until it settles again.
        while (settled is { } at && ReArmFrameAfter(at, now, schedule) is { } rearm)
        {
            settled = SettleFrameOf(history, variable, layer, element, rearm, now, schedule);
        }

        return settled is { } last && update > last ? update : null;
    }

    /// <summary>The live value an update left: its stored write, or a latch's entry — the history's newest by then (review 3).</summary>
    private static ReadOnlySpan<float> LiveValues(InterpolatedHistory history, LiveValue writes, int update) =>
        writes.LiveAt(update) is { } live ? live : history.ValuesAt(history.NewestReceivedBy(update));

    /// <summary>The controllers a live value draws, merged into the stated list once per stored write (review 2).</summary>
    private readonly MergedArray _drawnControllers = new();

    /// <summary>The pose parameters a live value draws, likewise (B876 review 2).</summary>
    private readonly MergedArray _drawnPose = new();

    /// <summary>
    /// A live write laid over the stated list, kept for as long as both are the same — so a frame that draws a live value
    /// allocates nothing (review 2).
    /// </summary>
    /// <remarks>
    /// **The answer is the cached array, handed out as <see cref="IReadOnlyList{T}"/> and never written after it is made**:
    /// every pose reading it reads, none writes, so the aliasing is safe while that holds. Swapped as one reference, so a
    /// sampler on another thread sees either the old pair or the new.
    /// </remarks>
    /// <remarks>
    /// **Keyed on the update whose live value it is** (review 3): one variable's live value at one update is fixed once the
    /// track is built, and a latch's comes from the history as a span, not an array to compare by reference.
    /// </remarks>
    private sealed class MergedArray
    {
        private Entry? _last;

        /// <param name="update">The arrival whose live value this is.</param>
        /// <param name="live">That value; a stored entry may stop short of the width, and reads +0 past its end (B870).</param>
        /// <param name="width">The history's width: elements past it keep what the wire stated.</param>
        /// <param name="stated">The stated list.</param>
        public IReadOnlyList<float> Merge(int update, ReadOnlySpan<float> live, int width, IReadOnlyList<float> stated)
        {
            if (_last is { } last && last.Update == update && last.Width == width && ReferenceEquals(last.Stated, stated))
            {
                return last.Drawn;
            }

            float[] drawn = new float[stated.Count];
            bool same = true;

            for (int index = 0; index < drawn.Length; index++)
            {
                float within = index < live.Length ? live[index] : 0f;

                drawn[index] = index < width ? within : stated[index];
                same &= BitConverter.SingleToInt32Bits(drawn[index]) == BitConverter.SingleToInt32Bits(stated[index]);
            }

            // **The stated list itself when bit-equal** (review 3), as `ArrayBetween` returns it: a settled prop now draws
            // its live value on every frame, and the list it was stated in is what the rest of the pipeline shares (D217).
            IReadOnlyList<float> answer = same ? stated : drawn;

            _last = new Entry(update, width, stated, answer);

            return answer;
        }

        private sealed record Entry(int Update, int Width, IReadOnlyList<float> Stated, IReadOnlyList<float> Drawn);
    }

    /// <summary>Whether an update arrived at <paramref name="at"/> (B5: a dormant child relinks only in its own update).</summary>
    internal bool UpdatedAt(int at) => NewestUpdateAtOrBefore(at) == at;

    /// <summary>The arrival of the newest update by a tick, or null before any.</summary>
    internal int? NewestUpdateAtOrBefore(int tick) =>
        NewestRunAtOrBefore(tick) is int run && run >= 0 ? _updates[run].NewestAtOrBefore(tick) : null;

    /// <summary>A pair's fraction on its own changetimes, zero across an empty span (`interpolatedvar.h:842-847`).</summary>
    private static float Fraction(InterpolatedHistory history, Bracketing? pair, double target)
    {
        if (pair is not { } held)
        {
            return 0f;
        }

        double from = history.ChangeTimeAt(held.Older);
        double to = history.ChangeTimeAt(held.Newer);

        return to > from ? (float)Math.Clamp((target - from) / (to - from), 0.0, 1.0) : 0f;
    }

    /// <summary>The layers drawn at a moment: each element interpolated as its bone setup leaves it, then accumulated (B876).</summary>
    /// <param name="tick">The moment.</param>
    /// <param name="schedule">The schedule.</param>
    /// <param name="from">The live state, whose elements say how long the vector is.</param>
    /// <param name="setup">The view's record; null for no view, which sets bones up every frame.</param>
    /// <remarks>
    /// **The sample is a bone setup**: the engine interpolates at frame start and again inside `CheckForLayerChanges` when
    /// it sets the bones up (`AccumulateLayers`, <c>c_baseanimatingoverlay.cpp:325</c>), and what it draws is the second.
    /// An entity the frame does not set up is not drawn, so what this answers for it is not seen.
    /// </remarks>
    private IReadOnlyList<SceneAnimationLayer> LayersAt(double tick, InterpolationSchedule schedule, ScenePose from, BoneSetup? setup)
    {
        IReadOnlyList<SceneAnimationLayer> stated = from.LayerElements;
        int count = Math.Min(stated.Count, SceneAnimationLayers.MaximumOverlays);

        // **One allocation, the answer** (review 1): the elements are assembled on the stack.
        Span<SceneAnimationLayer> drawn = stackalloc SceneAnimationLayer[SceneAnimationLayers.MaximumOverlays];
        bool changed = false;
        bool allLive = true;
        int now = (int)Math.Floor(tick);

        for (int element = 0; element < count; element++)
        {
            drawn[element] = stated[element];

            if (LifeAt(element, now) is not { } life)
            {
                continue;
            }

            SceneAnimationLayer value = LayerAt(life, element, tick, schedule, stated[element], setup, out bool live);

            allLive &= live;

            if (!SameLayerBits(value, stated[element]))
            {
                drawn[element] = value;
                changed = true;
            }
        }

        if (!changed)
        {
            return from.Layers;
        }

        // **The last answer, while the elements are the same bits** (reviews 2-3): a settled entity drawing live values asks
        // the same elements every frame, and accumulating them allocated a list each time. **Kept only when every element
        // drew live** (review 3): an interpolating element changes every frame, so a kept answer would never be hit and its
        // copy is paid on every miss. Compared bitwise, the `memcmp` sense (a −0 is not a +0). Swapped as one reference.
        if (!allLive)
        {
            return SceneAnimationLayers.AccumulatedOnStack(drawn[..count]);
        }

        if (_drawnLayers is { } last && SameLayerBits(drawn[..count], last.Elements))
        {
            return last.Answer;
        }

        IReadOnlyList<SceneAnimationLayer> answer = SceneAnimationLayers.AccumulatedOnStack(drawn[..count]);

        _drawnLayers = new DrawnLayers(drawn[..count].ToArray(), answer);

        return answer;
    }

    /// <summary>Whether two element lists hold the same bits (review 3): the floats compared as integers.</summary>
    private static bool SameLayerBits(ReadOnlySpan<SceneAnimationLayer> first, SceneAnimationLayer[] second)
    {
        if (first.Length != second.Length)
        {
            return false;
        }

        for (int index = 0; index < first.Length; index++)
        {
            if (!SameLayerBits(first[index], second[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Whether two layers hold the same bits: the floats compared as integers (review 3).</summary>
    private static bool SameLayerBits(in SceneAnimationLayer a, in SceneAnimationLayer b) =>
        a.Order == b.Order && a.Sequence == b.Sequence && a.Element == b.Element &&
        BitConverter.SingleToInt32Bits(a.Cycle) == BitConverter.SingleToInt32Bits(b.Cycle) &&
        BitConverter.SingleToInt32Bits(a.Weight) == BitConverter.SingleToInt32Bits(b.Weight) &&
        BitConverter.SingleToInt32Bits(a.PrevCycle) == BitConverter.SingleToInt32Bits(b.PrevCycle);

    /// <summary>The layers <see cref="LayersAt"/> last assembled, and the elements they came from (review 2).</summary>
    private DrawnLayers? _drawnLayers;

    private sealed record DrawnLayers(SceneAnimationLayer[] Elements, IReadOnlyList<SceneAnimationLayer> Answer);

    /// <summary>One element interpolated after `CheckForLayerChanges` (B876).</summary>
    /// <remarks>
    /// **`CheckForLayerChanges`** (<c>c_baseanimatingoverlay.cpp:207-290</c>): with the pair's `newer` (`pHead`) and
    /// `older` (`pPrev1`) playing different sequences, the older takes the newer's sequence, its `m_flPrevCycle` as its
    /// cycle and its weight (<c>:243-248</c>); the entry before (`pPrev2`, the spline's third sample) takes the sequence, the
    /// weight and a cycle extrapolated between the newer's prev cycle and cycle by `(t2 − t1) / (t0 − t1)`, looping if the
    /// sequence loops (<c>:250-268</c>); the element's looping flag becomes the sequence's (<c>:277</c>); and it interpolates
    /// again (<c>:278</c>). The rewrites are of the history's entries, so they stay: the older entry is the third sample of
    /// the next pair, and the flag, which starts false and is set nowhere else, holds for every later blend.
    ///
    /// **Then `_Interpolate` or `_Interpolate_Hermite` of a `C_AnimationLayer`** (<c>interpolatedvar.h:1310-1341</c>,
    /// <c>:1420-1458</c>; `animationlayer.h:111-170`): one entry is copied; otherwise the sequence, prev cycle and order are
    /// the newer's, the weight is lerped between the pair, and the cycle is lerped — or splined through the respaced third
    /// sample — looping if the flag says so.
    /// </remarks>
    private SceneAnimationLayer LayerAt(
        LayerLife life, int element, double tick, InterpolationSchedule schedule, SceneAnimationLayer stated, BoneSetup? setup,
        out bool drawnLive)
    {
        InterpolatedHistory history = life.History;
        double target = TargetFor(history, tick, schedule, WholeVariable, out int? floor, out _);
        int now = (int)Math.Floor(tick);
        Bracketing? bracket = history.Bracket(target, now);

        // An empty history writes nothing (`if (!GetInterpolationInfo( … )) return`, `interpolatedvar.h:973-974`), and a
        // settled one stops writing: the live value draws (reviews 1-2).
        drawnLive = false;

        if (LiveDrawn(history, life.Writes, bracket, now, schedule, WholeVariable, life, element) is { } update)
        {
            ReadOnlySpan<float> live = LiveValues(history, life.Writes, update);

            drawnLive = true;

            return Layer(live, live[LayerCycle], live[LayerWeight], element);
        }

        if (bracket is not { } pair)
        {
            return stated;
        }

        ReadOnlySpan<float> newer = history.ValuesAt(pair.Newer);

        if (pair.Older == pair.Newer)
        {
            return Layer(newer, newer[LayerCycle], newer[LayerWeight], element);
        }

        Span<float> older = stackalloc float[LayerComponents];
        Span<float> oldest = stackalloc float[LayerComponents];
        bool hasOldest = Guarded(life, element, pair, floor, tick, schedule, setup, guardRunsNow: true, older, oldest, out bool looping);

        double t0 = history.ChangeTimeAt(pair.Newer);
        double t1 = history.ChangeTimeAt(pair.Older);
        double t2 = hasOldest ? history.ChangeTimeAt(pair.Oldest) : t1;
        float fraction = Fraction(history, pair, target);

        // `m_bHermite` on `dt2 > 0.0001f` (`interpolatedvar.h:855-859`); the third sample respaced (`:1379-1405`).
        float cycle = (hasOldest && t1 > t2, looping) switch
        {
            (true, true) => LoopingCurve(
                InterpolatedHistory.Respace(oldest[LayerCycle], older[LayerCycle], t0 - t1, t1 - t2, looping: true),
                older[LayerCycle], newer[LayerCycle], fraction),
            (true, false) => Curve(
                InterpolatedHistory.Respace(oldest[LayerCycle], older[LayerCycle], t0 - t1, t1 - t2, looping: false),
                older[LayerCycle], newer[LayerCycle], fraction),
            (false, true) => LoopingLerp(older[LayerCycle], newer[LayerCycle], fraction),
            (false, false) => older[LayerCycle] + ((newer[LayerCycle] - older[LayerCycle]) * fraction),
        };

        return Layer(newer, cycle, older[LayerWeight] + ((newer[LayerWeight] - older[LayerWeight]) * fraction), element);
    }

    /// <summary>A drawn layer: the newer entry's sequence, prev cycle and order with an interpolated cycle and weight.</summary>
    private static SceneAnimationLayer Layer(ReadOnlySpan<float> newer, float cycle, float weight, int element) =>
        new((int)newer[LayerOrder], (int)newer[LayerSequence], cycle, weight, element, newer[LayerPrevCycle]);

    /// <summary>
    /// A pair's older entry and third sample as `CheckForLayerChanges` leaves them, and the element's looping flag (B876).
    /// </summary>
    /// <param name="life">The element's watcher.</param>
    /// <param name="element">The element.</param>
    /// <param name="pair">The bracket.</param>
    /// <param name="floor">The oldest entry a rise's prune kept, or null.</param>
    /// <param name="tick">The moment drawn.</param>
    /// <param name="schedule">The schedule the frame drawn samples under, for the no-view frame walk (review 2).</param>
    /// <param name="setup">The view's record; null for no view, which sets bones up every frame.</param>
    /// <param name="guardRunsNow">
    /// True at a bone setup, where this pair's guard runs; false at a frame start, which reads only what earlier setups
    /// rewrote (`Interp_Interpolate`'s settle test, B887).
    /// </param>
    /// <param name="older">Receives `pPrev1`.</param>
    /// <param name="oldest">Receives `pPrev2` when there is one.</param>
    /// <param name="looping">The element's flag after this.</param>
    /// <returns>Whether there is a third sample.</returns>
    /// <remarks>
    /// **`CheckForLayerChanges`** (<c>c_baseanimatingoverlay.cpp:207-290</c>): with the pair's `newer` (`pHead`) and
    /// `older` (`pPrev1`) playing different sequences, the older takes the newer's sequence, its `m_flPrevCycle` as its
    /// cycle and its weight (<c>:243-248</c>); the entry before (`pPrev2`) takes the sequence, the weight and a cycle
    /// extrapolated between the newer's prev cycle and cycle by `(t2 − t1) / (t0 − t1)`, or the prev cycle itself when
    /// `fabs( t0 - t1 )` is not above 0.001 (<c>:250-268</c>); the flag becomes the sequence's (<c>:277</c>). The rewrites are
    /// of the history's entries, so they stay: the older entry is the third sample of the next pair, and the flag, which
    /// starts false and is set nowhere else, holds for every later blend.
    /// </remarks>
    private bool Guarded(
        LayerLife life, int element, Bracketing pair, int? floor, double tick, InterpolationSchedule schedule, BoneSetup? setup,
        bool guardRunsNow, Span<float> older, Span<float> oldest, out bool looping)
    {
        InterpolatedHistory history = life.History;
        ReadOnlySpan<float> newer = history.ValuesAt(pair.Newer);

        history.ValuesAt(pair.Older).CopyTo(older);

        double t0 = history.ChangeTimeAt(pair.Newer);
        double t1 = history.ChangeTimeAt(pair.Older);

        // `pPrev2` exists when the engine's list holds an entry past `older` (`interpolatedvar.h:849-853`) — not past a
        // rise's prune (`:782-795`, B860 review 7).
        bool hasOldest = pair.Oldest != pair.Older && (floor is not { } held || t1 > held);
        double t2 = t1;

        if (hasOldest)
        {
            history.ValuesAt(pair.Oldest).CopyTo(oldest);
            t2 = history.ChangeTimeAt(pair.Oldest);
        }

        if ((int)older[LayerSequence] != (int)newer[LayerSequence])
        {
            if (!guardRunsNow && !PairGuarded(life, element, pair.Older, pair.Newer, tick, schedule, setup))
            {
                // Not yet run: the entries as stored, and the flag the last guard before left.
                looping = LastGuardLooping(life, element, tick, schedule, setup);
                return hasOldest;
            }

            int sequence = (int)newer[LayerSequence];

            // The guard runs once per pair, at the first setup that brackets it, since it rewrites the older entry to the
            // newer's sequence (`:243-248`): first run now, the flag is this frame's model's; run earlier, that frame's
            // (D294 review 2).
            looping = guardRunsNow && !PairGuarded(life, element, pair.Older, pair.Newer, tick, schedule, setup)
                ? BuiltAt((int)Math.Floor(tick)).SequenceLooping?.Invoke(sequence) ?? false
                : LastGuardLooping(life, element, tick, schedule, setup);

            older[LayerSequence] = newer[LayerSequence];
            older[LayerCycle] = newer[LayerPrevCycle];
            older[LayerWeight] = newer[LayerWeight];

            if (hasOldest)
            {
                // `float num = 0; if ( fabs( t0 - t1 ) > 0.001f ) num = (t2 - t1) / (t0 - t1);` — on whole ticks the
                // test is `t0 != t1`, which a bracket of two entries always passes; kept as the engine wrote it.
                float num = Math.Abs(t0 - t1) > 0.001f ? (float)(t2 - t1) / (float)(t0 - t1) : 0f;

                oldest[LayerSequence] = newer[LayerSequence];
                oldest[LayerCycle] = looping
                    ? LoopingLerp(newer[LayerPrevCycle], newer[LayerCycle], num)
                    : newer[LayerPrevCycle] + ((newer[LayerCycle] - newer[LayerPrevCycle]) * num);
                oldest[LayerWeight] = newer[LayerWeight];
            }

            return hasOldest;
        }

        // The third sample as the guard of ITS pair left it, if that guard ran: `pPrev1` then, with this pair's older as its
        // head, unrewritten until now.
        if (hasOldest && (int)oldest[LayerSequence] != (int)older[LayerSequence] &&
            PairGuarded(life, element, pair.Oldest, pair.Older, tick, schedule, setup))
        {
            oldest[LayerSequence] = older[LayerSequence];
            oldest[LayerCycle] = older[LayerPrevCycle];
            oldest[LayerWeight] = older[LayerWeight];
        }

        looping = LastGuardLooping(life, element, tick, schedule, setup);

        return hasOldest;
    }

    /// <summary>The view's last guard for an element, when it belongs to the watcher and to a setup by the moment drawn.</summary>
    /// <returns>The guard; null when the view ran none in this watcher.</returns>
    /// <remarks>
    /// <paramref name="future"/> is set for a record from a setup AFTER the moment drawn, which a seek back leaves (review 1):
    /// the view's history before it is not kept, so the no-view rule answers in its place.
    /// </remarks>
    private static LayerGuard? ViewGuard(LayerLife life, int element, double tick, BoneSetup seen, out bool future)
    {
        future = false;

        if (seen.Layers is not { } guards || guards[element] is not { } guard || guard.Life != life.From)
        {
            return null;
        }

        future = guard.At > tick;

        return future ? null : guard;
    }

    /// <summary>Whether a bone setup before the moment drawn ran the guard on the pair (older, newer) (B876, B887).</summary>
    /// <remarks>
    /// **A view's setups say** — the pairs whose guard it ran are recorded at each setup (<see cref="LayerGuardsAt"/>).
    /// **No view sets bones up every frame**, so the guard ran if a frame before this one bracketed that pair
    /// (<see cref="FramesBracket"/>).
    /// </remarks>
    private bool PairGuarded(
        LayerLife life, int element, int olderIndex, int newerIndex, double tick, InterpolationSchedule schedule, BoneSetup? setup)
    {
        int older = (int)life.History.ChangeTimeAt(olderIndex);

        if (setup is { } seen)
        {
            if (ViewGuard(life, element, tick, seen, out bool future) is { } guard)
            {
                return guard.Older == older || guard.Before == older;
            }

            if (!future)
            {
                return false;
            }
        }

        return FramesBracket(life.History, life.History.ArrivalAt(newerIndex).Received, tick, newerIndex, olderIndex, schedule) is not null;
    }

    /// <summary>The element's flag at a frame start: the last guard's before the moment drawn, or false (B876, B887).</summary>
    private bool LastGuardLooping(LayerLife life, int element, double tick, InterpolationSchedule schedule, BoneSetup? setup)
    {
        if (setup is { } seen)
        {
            if (ViewGuard(life, element, tick, seen, out bool future) is { } guard)
            {
                return guard.Looping;
            }

            if (!future)
            {
                return false;
            }
        }

        // **Every frame set up: the last frame before this one whose pair played two sequences** set the flag. Such a pair
        // straddles a latch that changed the sequence, so the frames after each change are walked, newest change first.
        List<int> changes = life.SequenceChanges;

        for (int index = changes.Count - 1; index >= 0; index--)
        {
            if (changes[index] >= tick)
            {
                continue;
            }

            if (life.History.NewestReceivedBy(changes[index]) is int changed && changed >= 0 &&
                FramesBracket(life.History, changes[index], tick, changed, older: null, schedule) is { } guard)
            {
                // The flag that guard's frame set, from the model it had then (`IsSequenceLooping`, D294): the pair's first
                // frame, as `FramesBracket` skips a pair bracketed before (review 4: a re-walk here returned the same frame).
                return BuiltAt(guard.Frame).SequenceLooping?.Invoke(guard.Sequence) ?? false;
            }
        }

        return false;
    }

    /// <summary>
    /// Walks the frames from an arrival up to the moment drawn, a tick apart (B860), for the last whose bracket played two
    /// sequences — a given pair, or any (B887).
    /// </summary>
    /// <param name="history">The element's history.</param>
    /// <param name="from">The first frame: the arrival of the entry that ends the pair.</param>
    /// <param name="before">The moment drawn; only frames before it count.</param>
    /// <param name="newer">The entry that ends the pair, which bounds the walk.</param>
    /// <param name="older">The pair's older index, or null for any pair playing two sequences.</param>
    /// <returns>
    /// The newer entry's sequence for the last pair this walk guarded and the first frame that bracketed it; null when none.
    /// </returns>
    /// <remarks>
    /// **Each frame under its own frame start, read from the CALLER's schedule** (review 2): the schedule the frame being
    /// drawn samples under — a predicted entity's, or the one a test passes — as each earlier frame started knowing it
    /// (<see cref="InterpolationSchedule.AsOf"/>, <see cref="UnannouncedRead"/>). **Once the delayed target has passed the
    /// newer entry the walk skips to the next delay step** (review 3): only a step can bring the target back before it, and
    /// the engine's guard runs again for whichever pair the target then brackets.
    /// </remarks>
    /// <param name="schedule">The schedule the frame drawn samples under.</param>
    private (int Sequence, int Frame)? FramesBracket(
        InterpolatedHistory history, int from, double before, int newer, int? older, InterpolationSchedule schedule)
    {
        (int Sequence, int Frame)? found = null;
        int last = (int)Math.Ceiling(before) - 1;
        int ends = (int)history.ChangeTimeAt(newer);

        int frame = from;

        while (frame <= last)
        {
            double target = TargetFor(history, frame, schedule.AsOf(UnannouncedRead(frame)), WholeVariable);

            if (history.Bracket(target, frame) is { } pair && pair.Older != pair.Newer &&
                (older is null || (pair.Older == older && pair.Newer == newer)) &&
                (int)history.ValuesAt(pair.Older)[LayerSequence] is int was &&
                (int)history.ValuesAt(pair.Newer)[LayerSequence] is int playing && was != playing &&
                (older is not null || !BracketedBefore(history, pair, frame, schedule)))
            {
                // A pair's guard runs at the FIRST frame bracketing it (`c_baseanimatingoverlay.cpp:243-277`): the rewrite
                // leaves its two entries one sequence, so later frames on it run none, nor do frames a delay step brings
                // back to it after another pair (D294 reviews 2-3). Asked of one pair, that first frame is the answer.
                found = (playing, frame);

                if (older is not null)
                {
                    return found;
                }
            }

            // **Past the newer entry, only a delay change can bring the target back before it** (review 3): within one step
            // the target rises with the frame, so the walk jumps to the frame that first runs under the next step — the step
            // starting at s is first read by the frame at s + 1 (`AsOf`) — and stops when there is none. The engine runs the
            // guard in every bone setup whose target brackets the pair, a rise's included.
            if (target >= ends)
            {
                if (schedule.NextChangeAfter(frame) is not { } step)
                {
                    break;
                }

                frame = Math.Max(frame, step);
            }

            frame++;
        }

        return found;
    }

    /// <summary>
    /// Whether a frame before this one bracketed a pair (D294 review 3): its guard ran then and rewrote it, so neither a later
    /// frame on it nor a delay step bringing the target back to it after another pair runs one.
    /// </summary>
    private bool BracketedBefore(InterpolatedHistory history, Bracketing pair, int frame, InterpolationSchedule schedule)
    {
        int arrived = history.ArrivalAt(pair.Newer).Received;

        return arrived < frame && FramesBracket(history, arrived, frame, pair.Newer, pair.Older, schedule) is not null;
    }

    /// <summary>What a view's bone setup leaves of the layers' guards, after the record it had (B876).</summary>
    /// <param name="at">The setup's own tick, fractional between ticks (B887).</param>
    /// <param name="was">The view's record before it.</param>
    /// <param name="schedule">The schedule the frame sampled the track under (review 1).</param>
    /// <returns>Per element, the last guard that ran in its watcher's life; null when none ever ran.</returns>
    /// <remarks>
    /// **Copied only when a guard is written or a later setup's dropped** (review 1): most setups run none. A record from a
    /// setup after this one — a seek back — is dropped for the element, as the view's history before it is not kept.
    /// </remarks>
    internal IReadOnlyList<LayerGuard?>? LayerGuardsAt(double at, BoneSetup was, InterpolationSchedule schedule)
    {
        IReadOnlyList<LayerGuard?>? prior = was.Layers;
        LayerGuard?[]? guards = null;
        int now = (int)Math.Floor(at);

        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            LayerGuard? kept = prior?[element] is { } recorded && recorded.At <= at ? recorded : null;

            if (prior?[element] is not null && kept is null)
            {
                guards ??= [.. prior];
                guards[element] = null;
            }

            if (LifeAt(element, now) is not { } life)
            {
                continue;
            }

            InterpolatedHistory history = life.History;

            if (history.Bracket(TargetFor(history, at, schedule, WholeVariable), now) is not { } pair ||
                pair.Older == pair.Newer ||
                (int)history.ValuesAt(pair.Older)[LayerSequence] == (int)history.ValuesAt(pair.Newer)[LayerSequence])
            {
                continue;
            }

            int older = (int)history.ChangeTimeAt(pair.Older);
            int sequence = (int)history.ValuesAt(pair.Newer)[LayerSequence];
            // The guard before this one in the same watcher stays readable as the next pair's third sample.
            int? before = null;

            if (kept is { } last && last.Life == life.From)
            {
                before = last.Older == older ? last.Before : last.Older;
            }

            // **A pair the view guarded before the last one is not guarded again** (D294 review 3): its entries were
            // rewritten to one sequence then (`c_baseanimatingoverlay.cpp:243-248`), so the flag stays the later pair's.
            if (kept is { } earlier && earlier.Life == life.From && earlier.Before == older && earlier.Older != older)
            {
                continue;
            }

            // The guard ran at the first setup on this pair and set the flag from that setup's model (review 2). With the
            // view's record dropped by a seek back, the no-view rule answers, as it does for the frame drawn (review 3).
            bool dropped = prior?[element] is not null && kept is null;
            int guardFrame = dropped
                && FramesBracket(history, history.ArrivalAt(pair.Newer).Received, at, pair.Newer, pair.Older, schedule) is { } walked
                ? walked.Frame
                : now;
            bool looping = kept is { } same && same.Life == life.From && same.Older == older
                ? same.Looping
                : BuiltAt(guardFrame).SequenceLooping?.Invoke(sequence) ?? false;

            guards ??= prior is null ? new LayerGuard?[SceneAnimationLayers.MaximumOverlays] : [.. prior];
            guards[element] = new LayerGuard(life.From, older, before, looping, at);
        }

        return guards ?? prior;
    }

    /// <summary>Whether every live layer history is settled at a moment (B876, B887).</summary>
    /// <remarks>
    /// **`COMPARE_HISTORY` reads the entries as the guards left them** (<c>interpolatedvar.h:862-870</c>): a frame start
    /// compares what earlier setups rewrote, so a pair the guard ran on settles when its rewritten older entry — and third
    /// sample, under a spline — match the newer, and one it has not yet run on is compared as stored.
    /// </remarks>
    private bool LayersSettled(double tick, InterpolationSchedule schedule, int now, BoneSetup? setup)
    {
        for (int element = 0; element < SceneAnimationLayers.MaximumOverlays; element++)
        {
            if (LifeAt(element, now) is { } life && !LayerSettles(life, element, tick, now, schedule, setup))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Whether one element's `Interpolate` finds no more changes at a moment: the one rule, for `Motion` and for the walk
    /// that finds the frame a layer settled (review 3, item 3).
    /// </summary>
    /// <remarks>
    /// **`COMPARE_HISTORY` on the entries the guards left** (<c>interpolatedvar.h:862-870</c>): the newer entry must be the
    /// head and equal the older — and the third sample under a spline — as `CheckForLayerChanges` rewrote them, not as
    /// stored. Nothing to bracket counts as settled, as <see cref="Settled"/> has it.
    /// </remarks>
    private bool LayerSettles(LayerLife life, int element, double tick, int now, InterpolationSchedule schedule, BoneSetup? setup)
    {
        InterpolatedHistory history = life.History;
        double target = TargetFor(history, tick, schedule, WholeVariable, out int? floor, out _);

        if (history.Bracket(target, now) is not { NoMoreChanges: false } pair)
        {
            return true;
        }

        // Not the head, or a single entry still ahead of the target: time is rising toward a change.
        if (pair.Older == pair.Newer || !history.IsHead(pair.Newer, now))
        {
            return false;
        }

        Span<float> older = stackalloc float[LayerComponents];
        Span<float> oldest = stackalloc float[LayerComponents];
        bool hasOldest = Guarded(life, element, pair, floor, tick, schedule, setup, guardRunsNow: false, older, oldest, out _);
        ReadOnlySpan<float> newer = history.ValuesAt(pair.Newer);
        bool spline = hasOldest && history.ChangeTimeAt(pair.Older) > history.ChangeTimeAt(pair.Oldest);

        return SameBits(newer, older) && (!spline || SameBits(newer, oldest));
    }

    /// <summary>The memo key of a layer element's settle walk, apart from the stored-entry rule's (review 3, item 3).</summary>
    private static readonly HistoryVariable LayerVariable = new(-2, -1);

    /// <summary>
    /// The first frame from an arming through <paramref name="last"/> that settled a variable — a layer element by
    /// <see cref="LayerSettles"/>, every other by its stored entries — memoized on its history.
    /// </summary>
    private int? SettleFrameOf(
        InterpolatedHistory history, HistoryVariable variable, LayerLife? layer, int element, int changed, int last,
        InterpolationSchedule schedule)
    {
        if (layer is null)
        {
            return SettleFrame(history, changed, last, schedule, variable);
        }

        // Each frame at its own frame start, with no view: every frame sets the bones up (B887).
        return history.SettleFrame(
            schedule,
            LayerVariable.First,
            LayerVariable.Count,
            changed,
            last,
            (Track: this, Life: layer, Element: element, Schedule: schedule),
            static (frame, state) => state.Track.LayerSettles(
                state.Life, state.Element, frame, frame, state.Schedule.AsOf(UnannouncedRead(frame)), setup: null),
            own: IsOwn(schedule));
    }

    /// <summary>`memcmp` of two entries (`COMPARE_HISTORY`, <c>interpolatedvar.h:865</c>).</summary>
    private static bool SameBits(ReadOnlySpan<float> first, ReadOnlySpan<float> second) =>
        MemoryMarshal.AsBytes(first).SequenceEqual(MemoryMarshal.AsBytes(second));

    /// <summary>Interpolates each pose parameter from its own history, wrapping what the model wraps.</summary>
    /// <param name="stated">The arrival keyframe's parameters, which set how many the model has.</param>
    /// <param name="pair">The pose-parameter history's own bracketing indices, or null when it cannot.</param>
    /// <param name="fraction">How far between them the moment is.</param>
    /// <returns>The blended parameters, or <paramref name="stated"/> when there is nothing to blend.</returns>
    /// <remarks>
    /// **The COUNT comes from the keyframe and the VALUES from the history** (B382). The history's entry
    /// is <c>MAXSTUDIOPOSEPARAM</c> wide because `m_iv_flPoseParameter` is
    /// <c>CInterpolatedVarArray&lt; float, MAXSTUDIOPOSEPARAM &gt;</c> and the engine's is too; how many
    /// of those the model actually declares is a property of the model, and handing back a
    /// twenty-four-long list for a two-parameter sentry would make every consumer's `Count` a lie.
    ///
    /// **`_Interpolate`, both branches** (<c>interpolatedvar.h:1310-1341</c>): a pair that is ONE entry is
    /// copied (the `start == end` quick exit, `:1315`), and a pair of two is lerped per component —
    /// `LoopingLerp` for a looping one — with no compare of the values (B870 part 1). Over the entry's width
    /// only, the engine's <c>m_nMaxCount</c>; a component past it is not interpolated and keeps what the
    /// wire last stated, which is the arrival keyframe's. A stored entry shorter than its width reads zeros
    /// (B870 part 5).
    ///
    /// **Returns the stated list when the result is bit-equal to it, rather than allocating a copy.**
    /// Interpolation runs per sampled entity per frame, and the common case by far is a held value — a
    /// sentry that has not moved, or an entity whose parameters never change. The arrays are treated as
    /// immutable throughout, which is what makes handing one out safe. Until B870 this returned the stated
    /// list whenever the two ENDS agreed, which is the arrival keyframe a delay early when it differs.
    ///
    /// **Splined when the engine splines** (B870 review, Fable): with a third sample spaced from the pair,
    /// `_Interpolate_Hermite` runs over the array like any other variable (<c>interpolatedvar.h:1420-1458</c>), after
    /// `TimeFixup_Hermite` respaces that sample. Linear until then, which B382 named and left.
    /// </remarks>
    /// <param name="floor">The oldest entry the client still held after a delay rise's prune, or null; no spline older.</param>
    /// <param name="history">The array variable's history: the pose parameters, or the bone controllers (B876).</param>
    /// <param name="looping">Whether each element wraps, as `OnNewModel` set them.</param>
    private static IReadOnlyList<float> ArrayBetween(
        InterpolatedHistory history, IReadOnlyList<bool> looping, IReadOnlyList<float> stated, Bracketing? pair, float fraction,
        int? floor)
    {
        if (stated.Count == 0 || pair is not { } at)
        {
            return stated;
        }

        ReadOnlySpan<float> from = history.ValuesAt(at.Older);
        ReadOnlySpan<float> to = history.ValuesAt(at.Newer);
        int entryWidth = history.WidthOf(at.Newer);
        int width = Math.Min(stated.Count, entryWidth);
        bool one = at.Older == at.Newer;

        // **`_Interpolate_Hermite` when there is a third, spaced sample** (`interpolatedvar.h:992-995`, `:1420-1458`):
        // `m_bHermite` is `dt > 0.0001f` and `dt2 > 0.0001f` (`:844-858`), and the pose parameters are not
        // `INTERPOLATE_LINEAR_ONLY` (`c_baseanimating.cpp:890`). The third sample is respaced by `TimeFixup_Hermite`.
        Span<bool> loops = stackalloc bool[entryWidth];

        for (int index = 0; index < loops.Length && index < looping.Count; index++)
        {
            loops[index] = looping[index];
        }

        Span<float> fixup = stackalloc float[entryWidth];
        // **No third sample older than the pruned floor**, as for the origin and the cycle (B860 review 7):
        // `Truncate( i + 3 )` left nothing before it (`interpolatedvar.h:782-795`), so no valid `oldestindex` (`:851`).
        bool hermite = !one
            && history.ChangeTimeAt(at.Newer) > history.ChangeTimeAt(at.Older)
            && (floor is not { } oldestHeld || history.ChangeTimeAt(at.Older) > oldestHeld)
            && history.TimeFixup(at, fixup, loops);

        Span<float> blended = stackalloc float[stated.Count];

        for (int index = 0; index < blended.Length; index++)
        {
            if (index >= width)
            {
                blended[index] = stated[index];
                continue;
            }

            float end = index < to.Length ? to[index] : 0f;

            if (one)
            {
                blended[index] = end;
                continue;
            }

            float start = index < from.Length ? from[index] : 0f;

            blended[index] = (loops[index], hermite) switch
            {
                (true, true) => LoopingCurve(fixup[index], start, end, fraction),
                (true, false) => LoopingLerp(start, end, fraction),
                (false, true) => Curve(fixup[index], start, end, fraction),
                (false, false) => start + ((end - start) * fraction),
            };
        }

        for (int index = 0; index < blended.Length; index++)
        {
            if (BitConverter.SingleToInt32Bits(blended[index]) != BitConverter.SingleToInt32Bits(stated[index]))
            {
                return blended.ToArray();
            }
        }

        return stated;
    }


    /// <summary>Interpolates a normalised value that wraps, allowing for it having passed 1.</summary>
    /// <param name="from">The earlier value, 0..1.</param>
    /// <param name="to">The later one.</param>
    /// <param name="fraction">How far between them.</param>
    /// <returns>The blend, back inside 0..1.</returns>
    /// <remarks>
    /// **Valve's <c>LoopingLerp&lt;float&gt;</c>**, from <c>src/game/client/lerp_functions.h</c>:
    ///
    /// <code>
    /// if ( fabs( flTo - flFrom ) >= 0.5f )
    /// {
    ///     if (flFrom &lt; flTo) flFrom += 1.0f; else flTo += 1.0f;
    /// }
    /// float s = flTo * flPercent + flFrom * (1.0f - flPercent);
    /// s = s - (int)(s);
    /// if (s &lt; 0.0f) s = s + 1.0f;
    /// </code>
    ///
    /// The half-cycle threshold is the whole trick: a large gap means the animation looped rather
    /// than jumped, so the smaller value belongs to the next repetition.
    ///
    /// **The same function serves a looping POSE PARAMETER**, which is the other place the engine
    /// reaches for it: <c>CInterpolatedVarArray::_Interpolate</c> (<c>interpolatedvar.h:1333</c>)
    /// picks it per element from the model's <c>Pose.loop</c> flag. There the 0.5 is half the
    /// parameter's whole range rather than half a cycle — 180 degrees for a sentry's
    /// <c>aim_yaw</c>, crossed every time one tracks a target past due south.
    ///
    /// The comparison is <c>&gt;=</c>, so a gap of exactly half wraps. Both directions are the same
    /// distance there and the engine picks this one, which makes it arbitrary and worth pinning
    /// rather than tidying.
    /// </remarks>
    public static float LoopingLerp(float from, float to, float fraction)
    {
        if (Math.Abs(to - from) >= 0.5f)
        {
            if (from < to)
            {
                from += 1f;
            }
            else
            {
                to += 1f;
            }
        }

        float value = (to * fraction) + (from * (1f - fraction));

        value -= (int)value;

        return value < 0f ? value + 1f : value;
    }

    /// <summary>Interpolates a rotation the way the engine does — through quaternions.</summary>
    /// <remarks>
    /// **Not component-wise, and Valve is explicit about why.** <c>Lerp&lt;QAngle&gt;</c> in
    /// <c>mathlib.h</c> is specialised to convert both angles to quaternions and slerp between
    /// them, and <c>Lerp_Hermite&lt;QAngle&gt;</c> refuses hermite entirely with the comment
    /// "Can't do hermite with QAngles, get discontinuities".
    ///
    /// The conversion is <c>AngleQuaternion</c> from <c>mathlib_base.cpp</c>, transcribed rather
    /// than rederived: a QAngle is (pitch, yaw, roll) about three different axes in a specific
    /// order, and a plausible-looking reconstruction produces rotations that are wrong only for
    /// some inputs.
    ///
    /// Taking the short way round falls out of this rather than being added: slerp follows the
    /// shorter arc, which is why 350° to 10° passes through zero instead of turning 340° the
    /// other way.
    /// </remarks>
    private static (float Pitch, float Yaw, float Roll) SlerpAngles(
        in HistoryEntry from, in HistoryEntry to, float fraction, bool oneEntry)
    {
        // **One entry is copied before any compare** (B870 part 3): `_Interpolate`'s `start == end` quick exit
        // (`interpolatedvar.h:1313-1321`) runs ahead of `Lerp<QAngle>`, so an entry holding a NaN — which fails the
        // `==` below — still draws as itself rather than slerping to NaN in every component.
        if (oneEntry)
        {
            return (to.Pitch, to.Yaw, to.Roll);
        }

        if (!DiffersFrom(from.Pitch, to.Pitch) &&
            !DiffersFrom(from.Yaw, to.Yaw) &&
            !DiffersFrom(from.Roll, to.Roll))
        {
            // Valve's own first line ("Avoid precision errors", `if ( q1 == q2 ) return q1;`,
            // `mathlib.h:663-665`), and not only a shortcut: a round trip through quaternions and back
            // perturbs the angles slightly, so a still prop would jitter.
            //
            // `QAngle::operator==` is a float compare with no tolerance (`vector.h:2035-2040`): +0
            // equals −0, a NaN equals nothing. A tolerance here would freeze genuinely slow rotations;
            // a bit compare, used until B860 review 30, sent +0 and −0 through the round trip.
            return (from.Pitch, from.Yaw, from.Roll);
        }

        return SlerpAngles((from.Pitch, from.Yaw, from.Roll), (to.Pitch, to.Yaw, to.Roll), fraction);
    }

    /// <summary>
    /// <c>AngleQuaternion</c> both, <c>QuaternionSlerp</c>, <c>QuaternionAngles</c> — with no equality shortcut, which
    /// is how <c>CDemoPlayer::InterpolateViewpoint</c> writes it out (<c>0x18007266f..0x180072703</c>).
    /// </summary>
    /// <remarks>
    /// <c>QuaternionSlerp</c> (<c>mathlib_base.cpp:1605-1658</c>, <c>0x180278c60</c>) as written,
    /// <see cref="ValveQuaternion.Slerp(Quaternion, Quaternion, float)"/>. <c>System.Numerics.Quaternion.Slerp</c>, used here
    /// before B629, aligns by the dot's sign and weighs by a reciprocal, and misses the exact ends by an ulp.
    /// </remarks>
    internal static (float Pitch, float Yaw, float Roll) SlerpAngles(
        (float Pitch, float Yaw, float Roll) from, (float Pitch, float Yaw, float Roll) to, float fraction) =>
        ValveQuaternion.InterpolateAngles(from, to, fraction);
}
