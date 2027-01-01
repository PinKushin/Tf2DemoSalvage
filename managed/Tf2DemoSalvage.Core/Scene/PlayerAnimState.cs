using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// `CTFPlayerAnimState` on the client, stepped once per drawn frame (D283 step 6, group A players, step 2): held by the
/// player's <see cref="ClientEntity"/>, so a checkpoint copies it, and run by
/// <see cref="ClientEntityList.UpdateClientSideAnimations"/> before the base's latch and `FrameAdvance`, as
/// `C_TFPlayer::UpdateClientSideAnimation` runs it (`c_tf_player.cpp:4275-4303`).
/// </summary>
/// <remarks>
/// **Ported so far**: `CTFPlayerAnimState::Update` (`tf_playeranimstate.cpp:325-501`) with `ComputeSequences`, the weapon's
/// player pose parameters, the feet, aim and movement pose parameters, the taunt's and the kart's forced aim yaw,
/// `move_x`/`move_y` and render angles, the stun animation, and `ShouldUpdateAnimState`.
/// **Not yet**: the match-summary stage's forced yaw (`:487-491`), the pass-time and ConTracker animations (B1079), and the
/// "robot2" sequence key that makes the legs eight-way (`multiplayer_animstate.cpp:1537-1551`).
/// </remarks>
public sealed class PlayerAnimState
{
    /// <summary>`EF_NODRAW`.</summary>
    private const int NoDraw = 0x020;

    /// <summary>`MOVING_MINIMUM_SPEED` (`multiplayer_animstate.cpp:33`).</summary>
    private const float MovingMinimumSpeed = 0.5f;

    /// <summary>`m_flEyeYaw`.</summary>
    public float EyeYaw { get; private set; }

    /// <summary>`m_flEyePitch`.</summary>
    public float EyePitch { get; private set; }

    /// <summary>`m_flGoalFeetYaw` and `m_flCurrentFeetYaw` (<see cref="FeetYaw"/>).</summary>
    public FeetYaw Feet { get; private set; }

    /// <summary>`m_PoseParameterData.m_flEstimateYaw`.</summary>
    public float EstimateYaw { get; private set; }

    /// <summary>The `GetOuterAbsVelocity` the last update was handed, kept for the instruments (B243).</summary>
    public (float X, float Y, float Z) Velocity { get; private set; }

    /// <summary>Whether the last update reached `ComputeMainSequence`, kept for the instruments (B243).</summary>
    public bool MainSequenceComputed { get; private set; }

    /// <summary>`HandleJumping`'s answer in the last `ComputeMainSequence`, or null when it returned false; for the instruments.</summary>
    public PlayerActivity? JumpAnswer { get; private set; }

    /// <summary>`m_angRender`: zero when the anim state is made (`multiplayer_animstate.cpp:56`).</summary>
    public (float Pitch, float Yaw, float Roll) RenderAngles { get; private set; }

    /// <summary>`m_angRender[YAW]`: the yaw the body is drawn at.</summary>
    public float RenderYaw => RenderAngles.Yaw;

    /// <summary>`m_bForceAimYaw`.</summary>
    private bool _forceAimYaw;

    /// <summary>
    /// `m_bForceAimYaw = true` from outside, as `TurnOffTauntCam_Finish` sets it (`c_tf_player.cpp:5657`): the next aim puts the
    /// feet under the eyes in one step and clears it (`multiplayer_animstate.cpp:1716-1720`, `:1753-1756`, `:1776`).
    /// </summary>
    internal void ForceAimYaw() => _forceAimYaw = true;

    /// <summary>`m_flTauntMoveX`, which like the four below only `InitTF` sets (`tf_playeranimstate.cpp:96-107`): no clear, no new model.</summary>
    private float _tauntMoveX;

    /// <summary>`m_flTauntMoveY`.</summary>
    private float _tauntMoveY;

    /// <summary>`m_flVehicleLeanVel`.</summary>
    private float _vehicleLeanVelocity;

    /// <summary>`m_flVehicleLeanPos`, which <see cref="VehicleLeanAccel"/> alone moves.</summary>
    public float VehicleLean { get; private set; }

    /// <summary>`m_vecSmoothedUp`.</summary>
    private Vector3 _smoothedUp = Vector3.UnitZ;

    /// <summary>`IN_FORWARD` and `IN_BACK` (`in_buttons.h:17-18`).</summary>
    private const int InForward = 1 << 3, InBack = 1 << 4;

    /// <summary>`m_PoseParameterData`'s indices, looked up once (`SetupPoseParameters`, `multiplayer_animstate.cpp:1400-1442`).</summary>
    private (int MoveX, int MoveY, int AimPitch, int AimYaw)? _indices;

    /// <summary>`m_eCurrentMainSequenceActivity`: what `CalcMainActivity` last answered.</summary>
    public PlayerActivity CurrentMainSequenceActivity { get; private set; }

    /// <summary>`m_aGestureSlots` over the player's overlays.</summary>
    public GestureSlots Slots { get; } = new();

    /// <summary>`ACT_MP_GESTURE_FLINCH_CHEST`, which `PlayFlinchGesture` falls back to.</summary>
    private const string FlinchChest = "ACT_MP_GESTURE_FLINCH_CHEST";

    /// <summary>
    /// `CTFPlayerAnimState::DoAnimationEvent`'s gestures (`tf_playeranimstate.cpp:968-1259`) over the base's
    /// (`multiplayer_animstate.cpp:152-385`): the activity <see cref="PlayerGestureEvent.Map"/> picks, restarted under the
    /// event's own guard — a minigun's fire only when its slot is not already playing it, a voice command only into an idle
    /// slot, a flinch only into an idle slot and as the chest when the model lacks the part's.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="anEvent">The event.</param>
    /// <param name="context">The posture the event reads, its air walk the anim state's.</param>
    /// <param name="translate">`TranslateActivity`.</param>
    /// <param name="tick">The tick the event fires on, which keys the variant roll (D233).</param>
    /// <remarks>
    /// A reload's rate is the caller's, which knows the weapon (<see cref="ClientEntityList.ReloadRate"/>).
    /// **Not ported:** an activity carried as a private number (the custom and voice gestures' unnamed ordinals); the base reload's raw `FL_DUCKING`,
    /// which differs from TF's `bInDuck` only on a model without the crouch walk; and `m_bInSwim`, read here as the water
    /// level `HandleSwimming` stores it from.
    /// </remarks>
    public void DoAnimationEvent(ClientEntity player, PlayerAnimEvent anEvent, GestureContext context, Func<string, string> translate, long tick)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(translate);

        // "Player has respawned. Clear flags." (`multiplayer_animstate.cpp:310-313`); the feed clears its half as it records.
        if (anEvent == PlayerAnimEvent.Spawn)
        {
            Slots.ResetAll();
            return;
        }

        if (PlayerGestureEvent.Map(anEvent, context) is not { ActivityName: { Length: > 0 } activity } trigger)
        {
            return;
        }

        int Select(string name) => SelectGesture(player, name, tick);

        switch (anEvent)
        {
            case PlayerAnimEvent.AttackPrimary when context.IsMinigun:
                if (Slots.IsPlaying(trigger.Slot, translate(activity)))
                {
                    return;
                }

                break;

            case PlayerAnimEvent.VoiceCommandGesture when Slots.IsActive(GestureSlot.AttackAndReload):
                return;

            case >= PlayerAnimEvent.FlinchChest and <= PlayerAnimEvent.FlinchRightLeg:
                if (Slots.IsActive(GestureSlot.Flinch))
                {
                    return;
                }

                if (!string.Equals(activity, FlinchChest, StringComparison.Ordinal) && Select(activity) == -1)
                {
                    activity = FlinchChest;
                }

                break;

            default:
                break;
        }

        Slots.Restart(trigger.Slot, activity, trigger.AutoKill, translate, Select);
    }

    /// <summary>`C_BaseAnimating::SelectWeightedSequence`, with the main sequence as the current one; 0 with no header.</summary>
    private static int SelectGesture(ClientEntity player, string activity, long tick) =>
        player.Model?.SelectWeightedSequence?.Invoke(activity, player.Sequence, ActivityPickSeed(player.Index, activity, tick)) ?? 0;

    /// <summary>
    /// `C_TFPlayer::OnNewModel`'s player half, after the base (`c_tf_player.cpp:5343-5361`): `InitializePoseParams` sets each
    /// of the model's pose parameters to 0.0 (`:8947-8966`), then the anim state's `OnNewModel`
    /// (`multiplayer_animstate.cpp:2146-2151`): `m_PoseParameterData.Init()` (`multiplayer_animstate.h:122-133`) forgets the
    /// indices, the estimate yaw and the last aim turn time, and `ClearAnimationState` runs.
    /// </summary>
    /// <param name="player">The player, holding his new model.</param>
    /// <param name="gestures">The anim states' shared jump and gesture memory.</param>
    public void OnNewModel(ClientEntity player, PlayerGestureFeed? gestures)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.Model is { } model)
        {
            for (int i = 0; i < model.PoseParameters.Count; i++)
            {
                SetPoseParameter(player, model, i, 0f);
            }
        }

        _indices = null;
        EstimateYaw = 0f;
        Feet = Feet.Unstarted();
        ClearAnimationState(player, gestures);
    }

    /// <summary>`ClearAnimationState` (`tf_playeranimstate.cpp:112-117` over `multiplayer_animstate.cpp:136-146`).</summary>
    private void ClearAnimationState(ClientEntity player, PlayerGestureFeed? gestures)
    {
        gestures?.ClearAnimationState(player.Index);
        Slots.ResetAll();
    }

    /// <summary>`CTFPlayerAnimState::Update( eyeYaw, eyePitch )` as far as it is ported.</summary>
    /// <param name="player">The player, received and interpolated this frame.</param>
    /// <param name="velocity">`EstimateAbsVelocity`, which `GetOuterAbsVelocity` reads on the client (`:1837-1844`).</param>
    /// <param name="globals">`gpGlobals->frametime` and `gpGlobals->curtime`.</param>
    /// <param name="eyes">The eye angles the caller hands it: the received ones for everyone but the local player.</param>
    /// <param name="frame">What the main sequence reads beyond the player; null runs the pose parameters alone.</param>
    public void Update(
        ClientEntity player,
        (float X, float Y, float Z) velocity,
        (float FrameTime, float CurTime) globals,
        (float Pitch, float Yaw) eyes,
        AnimStateFrame? frame = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        float frameTime = globals.FrameTime;
        Velocity = velocity;
        MainSequenceComputed = false;

        // `GetModelPtr()`: no studio header, no update (`tf_playeranimstate.cpp:336-338`).
        if (player.Model is not { } model)
        {
            return;
        }

        // A custom model without the class's animations turns `m_angRender`, restarts the main sequence on a changed model,
        // clears the state and returns (`:340-366`). `HasCustomModel` is a non-empty `m_iszCustomModel`
        // (`tf_playerclass_shared.h:46`).
        if (player.CustomModel is not null && !player.CustomModelUsesClassAnimations)
        {
            if (player.CustomModelRotates)
            {
                RenderAngles = player.CustomModelRotationSet ? player.CustomModelRotation : (0f, AngleNormalize(eyes.Yaw), 0f);
            }

            // `CustomModelHasChanged` (`tf_playerclass_shared.cpp:122-130`), then `RestartMainSequence` (`:787-795`).
            if (player.ClassModelParity != player.OldClassModelParity)
            {
                player.OldClassModelParity = player.ClassModelParity;
                player.AnimTime = globals.CurTime;
                player.Cycle[0] = 0f;
            }

            ClearAnimationState(player, frame?.Gestures);
            return;
        }

        if (!ShouldUpdateAnimState(player))
        {
            ClearAnimationState(player, frame?.Gestures);
            return;
        }

        EyeYaw = AngleNormalize(eyes.Yaw);
        EyePitch = AngleNormalize(eyes.Pitch);

        // `ComputeSequences` (`multiplayer_animstate.cpp:1107-1117`): the main sequence, then the gestures. Not ported:
        // `UpdateInterpolators`, whose ground speed TF does not read.
        if (frame is { } inputs)
        {
            ComputeMainSequence(player, model, velocity, inputs);
        }

        // `GetGesturePlaybackRate()`, asked only when a gesture is there to play at it.
        Slots.Update(
            frameTime, Slots.AnyActive ? frame?.GestureRate?.Invoke(player) ?? 1f : 1f, sequence => model.SequenceCycleRate?.Invoke(sequence, player.PoseParameters) ?? 0f);

        _indices ??= (
            LookupPoseParameter(model, "move_x"),
            LookupPoseParameter(model, "move_y"),
            LookupPoseParameter(model, "body_pitch"),
            LookupPoseParameter(model, "body_yaw"));
        (int moveX, int moveY, int aimPitch, int aimYaw) = _indices.Value;

        // The active weapon's `m_PlayerPoseParams`, whatever the stun (`tf_playeranimstate.cpp:392-417`). Not ported: the
        // engine looks the indices up when the weapon changes, so a model changed under the same weapon keeps the old ones.
        if (frame is { WeaponPoseParameters: { } weaponPoses, Body.Context.Holder: { } holding })
        {
            foreach ((string name, float value) in weaponPoses(holding))
            {
                SetPoseParameter(player, model, LookupPoseParameter(model, name), value);
            }
        }

        bool taunting = player.Conditions.Has(PlayerConditions.Taunting);
        bool inKart = player.Conditions.Has(PlayerConditions.HalloweenKart);
        bool immobilized = taunting || ClientEntityList.IsControlStunned(player, player.Conditions);

        if (!immobilized)
        {
            ComputePoseParamMoveYaw(player, model, velocity, frameTime, moveX, moveY);
        }

        // `:425-491`. Not ported: the match-summary stage's forced yaw.
        if (taunting)
        {
            _forceAimYaw = true;
            EyeYaw = player.TauntYaw;

            TauntComputePoseParamMove(player, model, frameTime, moveX, moveY, inKart);
        }
        else if (inKart)
        {
            _forceAimYaw = true;

            // `Vehicle_ComputePoseParam_MoveYaw` (`:904-924`) reads `m_flCurrentTauntTurnSpeed`, which only the driver's own
            // `CreateMove` writes (`tf_player_shared.cpp:13475-13519`) and nothing networks: 0 for everyone in a demo (B899).
            SetPoseParameter(player, model, moveY, 0f);
            SetPoseParameter(player, model, moveX, VehicleLean);
            TiltToGround(player, frameTime, frame?.KartGround ?? Vector3.UnitZ);
        }

        if (!immobilized || taunting || inKart)
        {
            SetPoseParameter(player, model, aimPitch, -EyePitch);
            ComputePoseParamAimYaw(player, model, velocity, frameTime, aimYaw);
        }
    }

    /// <summary>`CMultiPlayerAnimState::ComputeMainSequence` (`multiplayer_animstate.cpp:1124-1203`).</summary>
    /// <remarks>
    /// `CalcMainActivity` is `PlayerActivityState.For` with the feed's `HandleJumping`, `HandleSwimming` and
    /// `HandleMoving`'s cancel, stepped here once a frame as the engine steps it. Its `RestartMainSequence` calls
    /// (`:787-795`) set the cycle at once (<see cref="ClientEntityList.ApplyMainRestarts"/>).
    /// **`CheckCYOAPDAAnimtion` before the base (`tf_playeranimstate.cpp:726`) is left out** (B1079): it asks the player's Steam inventory for the
    /// ConTracker (`:600-622`), and one Steam has not filled answers an item that is not it (`tf_item_inventory.cpp:705-706`). That Steam fills the
    /// watcher's own alone is not read. **Not ported:** `m_nSpecificMainSequence`, and `ResetGroundSpeed` (`:1206`), whose interpolators are not ported.
    /// **Above Valve (D233):** the engine's `RandomInt` is keyed on (entity, activity, tick) so a seek shows what playing
    /// through showed; it decides which variant comes up, never how often.
    /// </remarks>
    private void ComputeMainSequence(ClientEntity player, ModelFacts model, (float X, float Y, float Z) velocity, AnimStateFrame frame)
    {
        PlayerGestureFeed gestures = frame.Gestures;
        PlayerBody body = frame.Body;
        int index = player.Index;
        int restarts = gestures.MainRestarts(index);

        CheckStunAnimation(player, model, frame);
        CheckPasstimeThrowAnimation(player, model, frame);

        // `GetOuterXYSpeed()` and `GetOuterAbsVelocity().z`, both `EstimateAbsVelocity` on the client.
        float speed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y));
        bool waistDeep = player.WaterLevel >= PlayerActivityState.WaistDeepWaterLevel;

        PlayerActivity? jumping = gestures.HandleJumping(
            index, velocity.Z, player.Flags, waistDeep, body.Grappling, body.FiringHeavy, frame.CurTime, body.Script, body.CrouchWalks);

        // `RestartGesture( GESTURE_SLOT_JUMP, ACT_MP_JUMP_LAND )` (`tf_playeranimstate.cpp:1453`, `:1507`).
        if (gestures.TakeLanding(index))
        {
            RestartLanding(player, model, frame);
        }

        MainSequenceComputed = true;
        JumpAnswer = jumping;
        PlayerActivity reached = PlayerActivityState.For(player.Flags, speed, waistDeep, alive: true, jumping, body.Posture);

        // `HandleSwimming` only when the jump and the duck did not answer (`multiplayer_animstate.cpp:955-958`), and moving
        // cancels the deployed hold only when `HandleMoving` is reached (`tf_playeranimstate.cpp:1301-1305`).
        if (jumping is null && !PlayerActivityState.Ducks(player.Flags, speed, body.Posture))
        {
            gestures.HandleSwimming(index, waistDeep);
        }

        if (jumping is null && PlayerActivityState.IsMoving(reached))
        {
            gestures.StepMoving(index, speed);
        }

        PlayerActivity ideal = PlayerActivityState.For(
            player.Flags,
            speed,
            waistDeep,
            alive: true,
            jumping,
            body.Posture with { HoldsDeployedPose = gestures.HoldsDeployedPose(index, frame.CurTime) });
        ClientEntityList.ApplyMainRestarts(player, gestures, restarts, frame.CurTime);
        CurrentMainSequenceActivity = ideal;

        string activity = frame.Translate is { } translate && body.Context.Holder is { } holder
            ? translate(holder, PlayerActivityState.IdealName(ideal), model.DeclaresActivity)
            : PlayerActivityState.IdealName(ideal);
        int desired = model.SelectWeightedSequence?.Invoke(activity, player.Sequence, ActivityPickSeed(index, activity, frame.Tick)) ?? -1;

        // `GetSequenceActivity( GetSequence() ) == GetSequenceActivity( animDesired )`: activity-less and out-of-range
        // sequences are all `ACT_INVALID`, so equal to one another.
        if (string.Equals(SequenceActivity(model, player.Sequence), SequenceActivity(model, desired), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        player.ResetSequence(Math.Max(0, desired));
    }

    /// <summary>The landing's gesture. Apart from <see cref="ComputeMainSequence"/>, whose every call would make its closures.</summary>
    private void RestartLanding(ClientEntity player, ModelFacts model, AnimStateFrame frame) =>
        Slots.Restart(
            GestureSlot.Jump,
            PlayerGestureFeed.LandActivity,
            autoKill: true,
            Translator(model, frame),
            name => SelectGesture(player, name, frame.Tick));

    /// <summary>`TranslateActivity` for a gesture this frame starts.</summary>
    private static Func<string, string> Translator(ModelFacts model, AnimStateFrame frame) =>
        name => frame.Translate is { } translate && frame.Body.Context.Holder is { } holder
            ? translate(holder, name, model.DeclaresActivity)
            : name;

    /// <summary>
    /// `CTFPlayerAnimState::CheckStunAnimation` (`tf_playeranimstate.cpp:662-717`): begin, loop and end of a stun that takes
    /// the controls. The client runs it for every player and drops the server's events (`c_tf_player.cpp:466-483`).
    /// </summary>
    private void CheckStunAnimation(ClientEntity player, ModelFacts model, AnimStateFrame frame)
    {
        if (player.Conditions.Has(PlayerConditions.HalloweenKart))
        {
            return;
        }

        float now = frame.CurTime;
        bool stunned = ClientEntityList.IsControlStunned(player, player.Conditions);

        // `GetStunExpireTime()`: 0 with no active stun (`tf_player_shared.h:571`).
        float expires = player.StunIndex >= 0 ? player.ActiveStun.ExpireTime : 0f;

        switch (player.StunAnim)
        {
            // "Clean up if the condition went away before we finished."
            case StunAnimState.Loop when !stunned:
                PlayStun(player, model, frame, PlayerAnimEvent.StunEnd);
                player.StunAnim = StunAnimState.None;
                break;

            case StunAnimState.None when stunned && now < expires:
                player.StunMid = now + DurationOf(player, model, "ACT_MP_STUN_BEGIN", frame.Tick);
                PlayStun(player, model, frame, PlayerAnimEvent.StunBegin);
                player.StunAnim = StunAnimState.Loop;
                break;

            // "Gameplay is telling us to fade out." `SetStunExpireTime` mirrors the networked amount and flags with the end
            // (`tf_player_shared.cpp:7424-7466`).
            case StunAnimState.Loop when now > player.StunFade:
                player.ActiveStun = (
                    now + DurationOf(player, model, "ACT_MP_STUN_END", frame.Tick), player.MovementStunAmount ?? 0, player.StunFlags);
                PlayStun(player, model, frame, PlayerAnimEvent.StunEnd);
                player.StunAnim = StunAnimState.End;
                break;

            case StunAnimState.Loop when now > player.StunMid:
                player.StunMid = now + DurationOf(player, model, "ACT_MP_STUN_MIDDLE", frame.Tick);
                PlayStun(player, model, frame, PlayerAnimEvent.StunMiddle);
                break;

            case StunAnimState.End when now > expires:
                player.StunAnim = StunAnimState.None;
                break;

            default:
                break;
        }
    }

    private void PlayStun(ClientEntity player, ModelFacts model, AnimStateFrame frame, PlayerAnimEvent stun) =>
        DoAnimationEvent(player, stun, frame.Body.Context, Translator(model, frame), frame.Tick);

    /// <summary>
    /// `CTFPlayerAnimState::CheckPasstimeThrowAnimation` (`tf_playeranimstate.cpp:521-571`): begin and loop while he winds up to throw the ball, and an
    /// end. Its server's events are dropped as the stun's are (B1079).
    /// </summary>
    private void CheckPasstimeThrowAnimation(ClientEntity player, ModelFacts model, AnimStateFrame frame)
    {
        if (frame.ChargesThrow is not { } charges)
        {
            return;
        }

        float now = frame.CurTime;
        (ThrowAnimState state, float until) = player.ThrowAnim;

        switch (state)
        {
            case ThrowAnimState.None when charges:
                Play(PlayerAnimEvent.PasstimeThrowBegin, "ACT_MP_PASSTIME_THROW_BEGIN", ThrowAnimState.Loop);
                break;

            case ThrowAnimState.Loop when !charges:
                Play(PlayerAnimEvent.PasstimeThrowEnd, "ACT_MP_PASSTIME_THROW_END", ThrowAnimState.End);
                break;

            case ThrowAnimState.Loop when now > until:
                Play(PlayerAnimEvent.PasstimeThrowMiddle, "ACT_MP_PASSTIME_THROW_MIDDLE", ThrowAnimState.Loop);
                break;

            // One who winds up again in the end waits: `PASSTIME_THROW_ANIM_END` is left only by one who does not.
            case ThrowAnimState.End when !charges && now > until:
                player.ThrowAnim = default;
                break;

            default:
                break;
        }

        void Play(PlayerAnimEvent part, string activity, ThrowAnimState next)
        {
            player.ThrowAnim = (next, now + DurationOf(player, model, activity, frame.Tick));
            DoAnimationEvent(player, part, frame.Body.Context, Translator(model, frame), frame.Tick);
        }
    }

    /// <summary>`SequenceDuration( SelectWeightedSequence( activity ) )`, untranslated as the stun asks it; 0.1 for none (`c_baseanimating.cpp:5588-5610`).</summary>
    private static float DurationOf(ClientEntity player, ModelFacts model, string activity, long tick) =>
        model.SequenceDuration?.Invoke(SelectGesture(player, activity, tick), player.PoseParameters) ?? 0.1f;

    /// <summary>`GetSequenceActivity`'s name, empty for `ACT_INVALID`.</summary>
    private static string SequenceActivity(ModelFacts model, int sequence) => model.SequenceActivity?.Invoke(sequence) ?? string.Empty;

    /// <summary>The roll for a player entering an activity: the engine's `RandomInt`, reproducible per demo (D233).</summary>
    /// <param name="entity">The player's entity index.</param>
    /// <param name="activity">The activity entered, compared ignoring case as the activity map does.</param>
    /// <param name="tick">The tick the activity began.</param>
    /// <returns>A 64-bit value; `SelectWeightedSequence` reduces it by the total weight.</returns>
    /// <remarks>
    /// **The one addition over the engine**, whose `RandomInt` differs every client run. A viewer seeks and replays, and an
    /// unseeded roll would re-pick on every seek. SplitMix64's finaliser over an FNV-1a of the upper-cased name:
    /// allocation-free and stable across runs, which `HashCode` is not.
    /// </remarks>
    public static ulong ActivityPickSeed(int entity, string activity, long tick)
    {
        ArgumentNullException.ThrowIfNull(activity);
        ulong name = 14695981039346656037UL;

        foreach (char c in activity)
        {
            name = (name ^ char.ToUpperInvariant(c)) * 1099511628211UL;
        }

        ulong z = name ^ ((ulong)(uint)entity << 32) ^ (ulong)tick;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return z;
    }

    /// <summary>`CTFPlayerAnimState::ShouldUpdateAnimState` with its base (`tf_playeranimstate.cpp:274-285`, `multiplayer_animstate.cpp:1381-1395`).</summary>
    /// <remarks>`m_bDying` is set by no client path ported yet, so a dead player is not updated.</remarks>
    private static bool ShouldUpdateAnimState(ClientEntity player) =>
        (player.Effects & NoDraw) == 0 && !player.IsDormant && player.LifeState == 0;

    /// <summary>`ComputePoseParam_MoveYaw` for nine-way legs (`multiplayer_animstate.cpp:1566-1644`).</summary>
    private void ComputePoseParamMoveYaw(
        ClientEntity player, ModelFacts model, (float X, float Y, float Z) velocity, float frameTime, int moveX, int moveY)
    {
        ComputeEstimateYaw(player, velocity, frameTime);

        float yaw = AngleNormalize(-(AngleNormalize(EyeYaw) - EstimateYaw));

        // `CalcMovementSpeed` (`:1048-1063`).
        float speed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y));
        if (speed <= MovingMinimumSpeed)
        {
            SetPoseParameter(player, model, moveX, 0f);
            SetPoseParameter(player, model, moveY, 0f);
            return;
        }

        // "convert YAW back into vector", then "push edges out to -1 to 1 box".
        float radians = yaw * (MathF.PI / 180f);
        float x = MathF.Cos(radians);
        float y = -MathF.Sin(radians);
        float invScale = MathF.Max(MathF.Abs(x), MathF.Abs(y));
        if (invScale != 0f)
        {
            x /= invScale;
            y /= invScale;
        }

        // "find what speed was actually authored", with the parameters just set.
        SetPoseParameter(player, model, moveX, x);
        SetPoseParameter(player, model, moveY, y);
        float maxSpeed = model.SequenceGroundSpeed?.Invoke(player.Sequence, player.PoseParameters) ?? 0f;

        if (maxSpeed > speed)
        {
            x *= speed / maxSpeed;
            y *= speed / maxSpeed;
        }

        SetPoseParameter(player, model, moveX, x);
        SetPoseParameter(player, model, moveY, y);
    }

    /// <summary>`EstimateYaw` (`multiplayer_animstate.cpp:1649-1684`).</summary>
    /// <remarks>
    /// `GetLocalAngles()` is the player's `m_angRotation`, which his table excludes (`tf_player.cpp:774`) and
    /// `C_TFPlayer::OnDataChanged` echoes into the network angles (`c_tf_player.cpp:4415`).
    /// </remarks>
    private void ComputeEstimateYaw(ClientEntity player, (float X, float Y, float Z) velocity, float frameTime)
    {
        if (frameTime == 0f)
        {
            return;
        }

        if (velocity.X == 0f && velocity.Y == 0f)
        {
            float delta = AngleNormalize(player.Angles[1] - EstimateYaw);
            delta *= frameTime < 0.25f ? frameTime * 4f : frameTime;

            // `AngleNormalize( m_flEstimateYaw )` discards its result (`:1677`).
            EstimateYaw += delta;
        }
        else
        {
            EstimateYaw = Math.Clamp((float)(Math.Atan2(velocity.Y, velocity.X) * 180f / Math.PI), -180f, 180f);
        }
    }

    /// <summary>`ComputePoseParam_AimYaw` (`multiplayer_animstate.cpp:1702-1784`), with <see cref="FeetYaw"/>'s feet.</summary>
    private void ComputePoseParamAimYaw(
        ClientEntity player, ModelFacts model, (float X, float Y, float Z) velocity, float frameTime, int aimYaw)
    {
        float speed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y) + (velocity.Z * velocity.Z));
        FeetYaw feet = Feet;
        feet.Advance(EyeYaw, speed, frameTime, _forceAimYaw);
        Feet = feet;
        RenderAngles = (RenderAngles.Pitch, feet.Current, RenderAngles.Roll);
        SetPoseParameter(player, model, aimYaw, feet.AimYaw(EyeYaw));
        _forceAimYaw = false;
    }

    /// <summary>
    /// `Taunt_ComputePoseParam_MoveX` and `MoveY` (`tf_playeranimstate.cpp:821-901`), inside a taunt. `CanMoveDuringTaunt`
    /// (`tf_player_shared.cpp:13097-13125`) is a kart or `m_bAllowMoveDuringTaunt`; its competitive-mode refusals read the
    /// game rules, which the host does not hold. `move_x` steps on `m_nButtons`' forward and back, which only prediction
    /// fills: the recorder's (D205), and 0 for everyone else.
    /// </summary>
    private void TauntComputePoseParamMove(ClientEntity player, ModelFacts model, float frameTime, int moveX, int moveY, bool inKart)
    {
        if (inKart || player.AllowMoveDuringTaunt)
        {
            int buttons = player.PlayerLocal.Buttons;
            int walk = ((buttons & InForward) != 0 ? 1 : 0) - ((buttons & InBack) != 0 ? 1 : 0);
            _tauntMoveX = TauntMove(_tauntMoveX, walk, frameTime, player.TauntMoveAccelerationTime);
            _tauntMoveY = TauntMove(_tauntMoveY, player.TauntYaw - player.PrevTauntYaw, frameTime, player.TauntTurnAccelerationTime);
        }
        else
        {
            _tauntMoveX = 0f;
            _tauntMoveY = 0f;
        }

        SetPoseParameter(player, model, moveX, SignedSpline(_tauntMoveX));
        SetPoseParameter(player, model, moveY, SignedSpline(_tauntMoveY));
    }

    /// <summary>
    /// One frame of either integrator (`:830-852`, `:872-893`): toward the direction's sign over the acceleration time, back to
    /// 0 with no direction. With no acceleration time the step is +1 whatever the direction, as the engine has it.
    /// </summary>
    private static float TauntMove(float held, float direction, float frameTime, float accelerationTime)
    {
        float step = accelerationTime > 0f ? Sign(direction) * (frameTime / accelerationTime) : 1f;
        if (direction != 0f)
        {
            return Math.Clamp(held + step, -1f, 1f);
        }

        return held < 0f
            ? Math.Clamp(held + MathF.Abs(step), -1f, 0f)
            : Math.Clamp(held - MathF.Abs(step), 0f, 1f);
    }

    /// <summary>`Sign( x ) * SimpleSpline( fabs( x ) )`.</summary>
    private static float SignedSpline(float x)
    {
        float magnitude = MathF.Abs(x);
        return Sign(x) * magnitude * magnitude * (3f - (2f * magnitude));
    }

    /// <summary>
    /// `Vehicle_LeanAccel` (`tf_playeranimstate.cpp:933-944`), which `CTFGameMovement::VehicleMove` calls as it runs a command
    /// (`tf_gamemovement.cpp:865-867`): on a demo's client, the recorder's predicted ones alone. No slot restores it, so a
    /// command run again leans him again.
    /// </summary>
    /// <param name="acceleration">`flInAccel`.</param>
    /// <param name="frameTime">`gpGlobals->frametime` as the command runs.</param>
    internal void VehicleLeanAccel(float acceleration, float frameTime)
    {
        float leanAcceleration = (0.1f * (acceleration - VehicleLean)) - (1.5f * _vehicleLeanVelocity);
        _vehicleLeanVelocity += leanAcceleration * frameTime;

        float lean = VehicleLean + (_vehicleLeanVelocity * frameTime);
        VehicleLean = Math.Clamp(lean - (lean * 0.1f), -1f, 1f);
    }

    /// <summary>
    /// A kart's render angles (`tf_playeranimstate.cpp:447-470`): the smoothed up steps toward the ground's normal, and the
    /// body stands on it facing `m_flTauntYaw`. The aim writes the yaw over next.
    /// </summary>
    private void TiltToGround(ClientEntity player, float frameTime, Vector3 normal)
    {
        float step = 0.2f * frameTime;
        _smoothedUp = new Vector3(
            MinigunBarrel.Approach(normal.X, _smoothedUp.X, step),
            MinigunBarrel.Approach(normal.Y, _smoothedUp.Y, step),
            MinigunBarrel.Approach(normal.Z, _smoothedUp.Z, step));

        // `AngleVectors`' forward (`mathlib_base.cpp`): (cp·cy, cp·sy, −sp).
        (float sinPitch, float cosPitch) = MathF.SinCos(player.AbsAngles.Pitch * (MathF.PI / 180f));
        (float sinYaw, float cosYaw) = MathF.SinCos(player.TauntYaw * (MathF.PI / 180f));
        Vector3 right = Vector3.Cross(new Vector3(cosPitch * cosYaw, cosPitch * sinYaw, -sinPitch), _smoothedUp);
        RenderAngles = VectorAngles(Vector3.Cross(_smoothedUp, right), _smoothedUp);
    }

    /// <summary>`VectorAngles( forward, pseudoup, angles )` (`mathlib_base.cpp:1034-1074`).</summary>
    private static (float Pitch, float Yaw, float Roll) VectorAngles(Vector3 forward, Vector3 up)
    {
        const float Degrees = 180f / MathF.PI;

        // `VectorNormalizeFast` leaves a zero vector zero (`vector.h:2299-2306`): a kart long inside something solid has no up left.
        Vector3 across = Vector3.Cross(up, forward);
        Vector3 left = across == Vector3.Zero ? across : Vector3.Normalize(across);
        float flat = MathF.Sqrt((forward.X * forward.X) + (forward.Y * forward.Y));
        float pitch = MathF.Atan2(-forward.Z, flat) * Degrees;

        // "forward is mostly Z, gimbal lock".
        return flat > 0.001f
            ? (pitch, MathF.Atan2(forward.Y, forward.X) * Degrees, MathF.Atan2(left.Z, (left.Y * forward.X) - (left.X * forward.Y)) * Degrees)
            : (pitch, MathF.Atan2(-left.X, left.Y) * Degrees, 0f);
    }

    /// <summary>`OnRemoveHalloweenKart`: "Reset any tilting now that we're out of the karts" (`tf_player_shared.cpp:5560-5567`).</summary>
    internal void ResetTilt() => RenderAngles = (0f, RenderAngles.Yaw, 0f);

    /// <summary>`Sign` (`mathlib.h:736-739`): 1 at zero, unlike <see cref="MathF.Sign(float)"/>.</summary>
    private static float Sign(float x) => x < 0f ? -1f : 1f;

    /// <summary>`C_BaseAnimating::SetPoseParameter( hdr, index, value )` (`c_baseanimating.cpp:5849-5865`).</summary>
    internal static void SetPoseParameter(ClientEntity player, ModelFacts model, int index, float value)
    {
        if (index < 0 || index >= model.PoseParameters.Count || index >= player.PoseParameters.Length)
        {
            return;
        }

        player.PoseParameters[index] = Normalized(model.PoseParameters[index], value);
    }

    /// <summary>`Studio_SetPoseParameter`'s stored value (`bone_setup.cpp:5099-5126`).</summary>
    internal static float Normalized(ModelPoseParameter parameter, float value)
    {
        if (parameter.Loop != 0f)
        {
            float wrap = (float)(((parameter.Start + parameter.End) / 2.0) + (parameter.Loop / 2.0));
            float shift = parameter.Loop - wrap;
            value -= parameter.Loop * MathF.Floor((value + shift) / parameter.Loop);
        }

        float normalized = (value - parameter.Start) / (parameter.End - parameter.Start);
        return Math.Clamp(normalized, 0f, 1f);
    }

    /// <summary>`C_BaseAnimating::LookupPoseParameter` (`c_baseanimating.cpp:5825-5840`): −1 when the model lacks it.</summary>
    internal static int LookupPoseParameter(ModelFacts model, string name)
    {
        IReadOnlyList<ModelPoseParameter> parameters = model.PoseParameters;
        for (int i = 0; i < parameters.Count; i++)
        {
            if (string.Equals(parameters[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>`AngleNormalize` (`mathlib_base.cpp`): into (−180, 180].</summary>
    private static float AngleNormalize(float angle)
    {
        angle %= 360f;
        if (angle > 180f)
        {
            angle -= 360f;
        }

        if (angle < -180f)
        {
            angle += 360f;
        }

        return angle;
    }
}

/// <summary>What one frame hands one player's anim state beyond the player (D283 step 6).</summary>
/// <param name="Body">What `CalcMainActivity` reads off the player and his weapon (<see cref="ClientReads.PlayerBodyOf"/>).</param>
/// <param name="Gestures">The anim states' jump, swim, deployed-hold and gesture memory, shared with `DoAnimationEvent`.</param>
/// <param name="CurTime">`gpGlobals->curtime`.</param>
/// <param name="Tick">The whole tick the frame is on, which keys the variant roll (D233).</param>
/// <param name="Translate">
/// `CTFPlayerAnimState::TranslateActivity` (`tf_playeranimstate.cpp:124-153`), answered by the install: the holder, the
/// activity, and whether the model declares a name; null asks the model for the untranslated activity.
/// </param>
/// <param name="WeaponPoseParameters">The active weapon's `GetPlayerPoseParamList`, answered by the install; null for none.</param>
/// <param name="KartGround">The ground's normal under a player in a kart (<see cref="ClientEntityList.KartGround"/>); null for none met, or no kart.</param>
/// <param name="ChargesThrow">Whether his Pass Time gun's `GetCurrentCharge()` is above 0 (<see cref="ClientReads.ChargesPasstimeThrow"/>); null for no gun.</param>
/// <param name="GestureRate">A player's `GetGesturePlaybackRate()` (`tf_playeranimstate.cpp:1414-1422`); null for 1.</param>
public readonly record struct AnimStateFrame(
    PlayerBody Body,
    PlayerGestureFeed Gestures,
    float CurTime,
    long Tick,
    Func<GestureHolder, string, Func<string, bool>?, string>? Translate,
    Func<GestureHolder, IReadOnlyList<(string Name, float Value)>>? WeaponPoseParameters = null,
    Vector3? KartGround = null,
    bool? ChargesThrow = false,
    Func<ClientEntity, float>? GestureRate = null);

/// <summary>`TFPassTimeThrowAnimState_t` (`tf_player_shared.h:212-217`).</summary>
internal enum ThrowAnimState
{
    /// <summary>`PASSTIME_THROW_ANIM_NONE`.</summary>
    None,

    /// <summary>`PASSTIME_THROW_ANIM_LOOP`.</summary>
    Loop,

    /// <summary>`PASSTIME_THROW_ANIM_END`.</summary>
    End,
}

/// <summary>`TFStunAnimState_t` (`tf_player_shared.h:205-210`).</summary>
internal enum StunAnimState
{
    /// <summary>`STUN_ANIM_NONE`.</summary>
    None,

    /// <summary>`STUN_ANIM_LOOP`.</summary>
    Loop,

    /// <summary>`STUN_ANIM_END`.</summary>
    End,
}

/// <summary>What `CalcMainActivity` and `HandleJumping` read off a player beyond his flags, speed and water (B437).</summary>
/// <param name="Context">The gesture context: the duck, the swim, `IsLoser`, the weapon, the holder.</param>
/// <param name="Posture">TF's `HandleDucking` and `HandleMoving` inputs, the deployed hold not yet stepped.</param>
/// <param name="FiringHeavy">A heavy under `TF_COND_AIMING`, for whom `HandleJumping` returns first.</param>
/// <param name="Grappling">`GetGrapplingHookTarget() != NULL`.</param>
/// <param name="Script">The player's class script.</param>
/// <param name="CrouchWalks">Whether his class model has the translated crouch walk.</param>
public readonly record struct PlayerBody(
    GestureContext Context,
    TfPosture Posture,
    bool FiringHeavy,
    bool Grappling,
    ClassAnimationScript Script,
    bool CrouchWalks);
