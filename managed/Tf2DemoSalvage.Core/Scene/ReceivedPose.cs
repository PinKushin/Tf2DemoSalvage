using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// An entity's pose as its networked fields stand: the one builder of what the wire says about how it is drawn, for the
/// timeline's tracks and the host's entities both (D283, D293).
/// </summary>
/// <remarks>
/// What the client computes for itself is not here: the animation clock (`m_flAnimTime` and the start it implies), a TF
/// weapon's own `m_nSequence`, the chamber's clock and the sprite ramps are each the holder's, and the holder puts them on
/// with <c>with</c>. The origin and angles are the received ones; an attached entity's are the caller's to replace.
/// </remarks>
internal static class ReceivedPose
{
    /// <summary>The pose an entity's received fields describe.</summary>
    /// <param name="state">The entity as received.</param>
    /// <param name="precache">The model precache, which names a beam's halo.</param>
    /// <param name="protocol">The network protocol, which packs a model index.</param>
    /// <param name="combatWeapon">Whether the class declares `DT_BaseCombatWeapon`, so an unsent `m_iState` is its default.</param>
    /// <param name="chamberStartedSeconds">The chamber's clock, the holder's (B348).</param>
    /// <param name="scaleRamp">The sprite's scale ramp as the holder's think left it, or null for a new one.</param>
    /// <param name="brightnessRamp">The sprite's brightness ramp as the holder's think left it, or null for a new one.</param>
    /// <returns>The pose.</returns>
    internal static ScenePose Of(
        EntityState state,
        ModelPrecache precache,
        int protocol,
        bool combatWeapon,
        double chamberStartedSeconds = 0,
        SpriteRamp? scaleRamp = null,
        SpriteRamp? brightnessRamp = null)
    {
        (float X, float Y, float Z) origin = state.Origin() ?? (0f, 0f, 0f);
        (float pitch, float yaw, float roll) = state.Angles() ?? (0f, 0f, 0f);
        (float Pitch, float Yaw)? eyeAngles = state.EyeAngles();

        if (eyeAngles is { } eyes)
        {
            (pitch, yaw) = (eyes.Pitch, eyes.Yaw);
        }

        IReadOnlyList<SceneAnimationLayer> layerElements = state.AnimationLayerElements();

        return new ScenePose
        {
            // **Whether this update toggled the parity**, which the transitioner reads until the next update — the
            // cut B346 wired (B880 reviews 3 and 4).
            NoInterpolationFrame = state.IsNoInterpolationFrame(),

            // **A minigun's wind-up state, which is what spins its barrel** (B347).
            MinigunState = state.MinigunWeaponState(),

            // **The chamber's two tubes and its clock** (B348), carried together because
            // neither answers anything alone.
            Chamber = state.ChamberTubes() is { } tubes
                ? (tubes.Current, tubes.Goal, chamberStartedSeconds)
                : null,
            X = origin.X,
            Y = origin.Y,
            Z = origin.Z,
            Pitch = pitch,
            Yaw = yaw,
            Roll = roll,

            // **A player's `m_angEyeAngles`, which the track interpolates** (B749): `C_TFPlayer` registers it
            // `LATCH_SIMULATION_VAR` (`c_tf_player.cpp:3874`). Normalised as the frame's own eye angles are.
            EyePitch = eyeAngles is { } statedEyes ? DemoTimeline.NormalizeAngle(statedEyes.Pitch) : null,
            EyeYaw = eyeAngles is { } statedLook ? DemoTimeline.NormalizeAngle(statedLook.Yaw) : null,

            // **Scale defaults to 1, sequence to 0, and both are the engine's own defaults
            // rather than sentinels of ours.** An absent scale is authored size; an absent
            // sequence is sequence 0, which m_nSequence is initialised to
            // (BaseAnimatingOverlay.cpp:104).
            //
            // Sequence was -1 until 2026-08-16, meaning "does not animate". Every drawing
            // consumer clamped it straight back to 0, and the one that compares rather than
            // clamps — InterpolateCycle, where a sequence change is a cut — saw a change that
            // never happened and froze the cycle at that boundary.
            Scale = state.ModelScale() ?? 1f,

            // **The three per-BONE scales, defaulting to 1 like the engine's own members do**
            // (`c_tf_player.cpp:577`). A demo that never sends them is a demo where TF2 would
            // also have used 1, so the default is the engine's rather than a fallback (B312).
            HeadScale = state.BoneScales().Head ?? 1f,
            TorsoScale = state.BoneScales().Torso ?? 1f,
            HandScale = state.BoneScales().Hand ?? 1f,
            Sequence = state.AnimationSequence() ?? 0,

            // The third factor in Valve's advance, c_baseanimating.cpp:5493.
            PlaybackRate = state.PlaybackRate() ?? 1f,
            Body = state.Body() ?? 0,

            // **The layers this entity sends, which a player never has** (B285).
            // `tf_player.cpp:774` excludes the array from the player's send table, so these
            // belong to everything else that animates — sentries carry two to four, measured
            // on `z1800.dem`, and teleporters, dispensers, sappers and taunt props carry them
            // too. `AccumulateLayers` walks them in `m_nOrder` over the main sequence.
            Layers = SceneAnimationLayers.Accumulated(layerElements),

            // **Every element, which the track's per-element histories latch** (B876).
            LayerElements = layerElements,

            // **Networked, and read by `CalcBoneAdj` to bend one bone** (B288). A sentry's barrel
            // and a door's hinge are wired to these rather than to an animation.
            BoneControllers = state.BoneControllers(),

            // **The render state, which is what lets anything fade** (B221). All three are on
            // `DT_BaseEntity`, so they arrive for props, brush entities and players alike.
            // Defaults applied HERE rather than left null, because `ScenePose` carries values
            // rather than answers: absent alpha is opaque, absent effect is `kRenderFxNone` and
            // absent mode is `kRenderNormal`.
            RenderAlpha = state.RenderAlpha(),
            RenderColor = state.RenderRgb(),
            RenderFx = state.RenderFx() ?? 0,
            RenderMode = state.RenderMode() ?? 0,

            // `EF_NOSHADOW` and `EF_NORECEIVESHADOW`, which the shadow manager reads (B702, finding 107).
            NoShadow = state.CastsNoShadow,
            NoReceiveShadow = state.ReceivesNoShadow,

            // **The distance fade's two bounds** (B268). Zero for both is "does not fade",
            // which is the common case and the engine's own first branch.
            FadeMinimumDistance = state.FadeMinimumDistance() ?? 0f,
            FadeMaximumDistance = state.FadeMaximumDistance() ?? 0f,

            // **The screen fades' scale** (B717): absent is the client's zeroed field, which turns them off.
            FadeScale = state.FadeScale() ?? 0f,

            // **`DT_Sprite`** (B378). The SCALE identifies the class: no other table sends `m_flSpriteScale`, so a
            // present one means this entity is a `CSprite`. **Each fallback is `CSprite`'s own constructor default**:
            // `DrawSpriteModel` replaces a non-positive scale with 1, and a missing brightness draws opaque.
            Sprite = state.SpriteScale() is { } spriteScale
                ? new SceneSprite(
                    spriteScale,
                    state.SpriteBrightness() ?? SceneSprite.Default.Brightness,
                    state.SpriteFrame() ?? 0f,
                    state.SpriteFramerate() ?? 0f,
                    state.SpriteGlowProxySize() ?? 0f,
                    state.SpriteHdrColourScale() ?? SceneSprite.Default.HdrColourScale,
                    state.SpriteScaleIsWorldSpace() ?? false,
                    state.SpriteScaleTime() ?? 0f,
                    scaleRamp ?? SpriteRamp.Created(spriteScale),
                    state.SpriteBrightnessTime() ?? 0f,
                    brightnessRamp ?? SpriteRamp.Created(SceneSprite.Default.Brightness),
                    state.SpriteAttachedTo() ?? SceneSprite.NotAttached,
                    state.SpriteAttachment() ?? 0)
                : null,

            // **`DT_Beam`.** The halo is a model index like the beam's own, so it is named here, where the precache is.
            Beam = state.Beam() is { } beam
                ? beam with { HaloPath = precache.Path(ModelPrecache.Unpack(beam.HaloIndex, protocol)) }
                : null,

            // **`DT_SpriteTrail`** (B475).
            SpriteTrail = state.SpriteTrail(),

            // **`DT_RopeKeyframe`, a NOBASE table** (B477).
            Rope = state.Rope(),

            // **An areaportal window's three, which travel together or not at all** (B358). Only
            // `DT_FuncAreaPortalWindow` sends them, so a present start distance identifies the class.
            PortalWindow = state.PortalFadeStartDistance() is { } portalStart
                ? (portalStart,
                    state.PortalFadeDistance() ?? portalStart,
                    state.PortalTranslucencyLimit() ?? 0f)
                : null,

            // **What the entity says its pose parameters are.** Empty for a player, because
            // `tf_player.cpp:769` excludes the array from their send table and the client computes theirs.
            PoseParameters = state.PoseParameters(),

            // **Compared, not read** (B275). `DoAnimationEvents` restarts its walk when this differs from the value it saw
            // last, which is how a taunt played twice sounds twice while its sequence number never moves.
            ResetEventsParity = state.ResetEventsParity() ?? 0,

            // The engine's zeroed member when never sent (B878): compared at the next bone setup.
            NewSequenceParity = state.NewSequenceParity() ?? 0,

            // **Skin defaults to 0 because 0 is a real skin**, the model's first family.
            Skin = state.Skin() ?? 0,
            Cycle = state.Cycle() ?? 0f,

            // **In the POSE because it changes while the entity lives** (B244): a weapon is holstered and drawn again as
            // its owner switches. **Absent means the DEFAULT for a weapon, and "not a weapon" for anything else** (B245):
            // `CL_CopyNewEntity` decodes an entering entity from its baseline, so a weapon that has not restated `m_iState`
            // is at `WEAPON_NOT_CARRIED`, while a `CTFWearable` never declares it and draws whatever is in the hands.
            WeaponState = state.WeaponState() ?? (combatWeapon ? EntityState.WeaponNotCarried : null),

            // EF_NODRAW, or gone from the visible set. A taken health pack is hidden rather
            // than deleted because it respawns, so this is a property of the moment.
            Hidden = !state.IsDrawn,
            OutOfPvs = !state.IsVisible,
            Effects = state.Effects(),
        };
    }
}
