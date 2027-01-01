using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What `TranslateActivity` reads off the player, at the moment a gesture starts (B619).</summary>
/// <param name="WeaponClass">The active weapon's class, which picks its activity table.</param>
/// <param name="WeaponItem">The active weapon's item definition, whose `anim_slot` and replacements outrank the class.</param>
/// <param name="ActivityOverride">The player's own activity table, walked first.</param>
/// <param name="CompetitiveWinner">`TF_COND_COMPETITIVE_WINNER`.</param>
/// <param name="PlayerClass">The player's class, which the winner's stand and the weapon role read.</param>
/// <param name="Team">The team, which picks the item's replacement rows.</param>
/// <param name="DisguiseClass">`m_Shared.GetDisguiseClass()`, which a Spy's katana reads.</param>
/// <remarks>
/// **`RestartGesture` calls `TranslateActivity( iGestureActivity )` once** (<c>multiplayer_animstate.cpp:603</c>), and
/// `AddToGestureSlot` keeps the sequence it picked (<c>:633</c>), so a weapon switch while a gesture plays does not
/// change it. Core has no game scripts, so it carries the inputs and the install resolves them.
/// </remarks>
public readonly record struct GestureHolder(
    string? WeaponClass,
    int? WeaponItem,
    PlayerActivityOverride ActivityOverride,
    bool CompetitiveWinner,
    int? PlayerClass,
    int? Team,
    int? DisguiseClass = null);

/// <summary>One animation layer an entity sends on the wire.</summary>
/// <param name="Order">
/// Its position, <c>m_nOrder</c> — which is also the order layers accumulate in, and which the
/// engine sets to <c>MAX_OVERLAYS</c> to mark a slot unused.
/// </param>
/// <param name="Sequence">The sequence it plays, in the model's own numbering.</param>
/// <param name="Cycle">How far through, zero to one.</param>
/// <param name="Weight">How strongly it is applied, <c>m_flWeight</c>.</param>
/// <param name="Element">
/// Which element of <c>m_AnimOverlay</c> it is — the engine's one <c>CInterpolatedVar</c> per element
/// (<c>c_baseanimatingoverlay.cpp:103-108</c>), so the history it is interpolated in (B876).
/// </param>
/// <param name="PrevCycle">
/// <c>m_flPrevCycle</c> (<c>c_baseanimatingoverlay.cpp:43</c>), which <c>CheckForLayerChanges</c> starts an older entry from
/// when the sequence changes (<c>:246</c>, B876).
/// </param>
/// <remarks>
/// **A player never has one of these** — <c>tf_player.cpp:774</c> excludes the whole array from the
/// player's send table, and their layers arrive as temp entities instead (B282). Everything else
/// that animates does send them: sentries, dispensers, teleporters, sappers and taunt props, with
/// two to four layers each measured on <c>z1800.dem</c>.
///
/// **The sequence is the ENTITY's own numbering**, not an activity, so unlike a gesture it needs no
/// resolution — the server has already chosen it.
/// </remarks>
public readonly record struct SceneAnimationLayer(
    int Order,
    int Sequence,
    float Cycle,
    float Weight,
    int Element = 0,
    float PrevCycle = 0f);

/// <summary>
/// Reads the <c>CTEPlayerAnimEvent</c> temp entities a demo carries, and keeps each player's jump, air-walk, swim and
/// deployed-hold memory of his <c>CTFPlayerAnimState</c>. His gesture slots are <see cref="PlayerAnimState.Slots"/>.
/// </summary>
/// <remarks>
/// **This exists because TF2 puts a player's animation layers nowhere else.**
/// <c>tf_player.cpp:774</c> excludes the whole array from the player's send table:
///
/// <code>
///   SendPropExclude( "DT_BaseAnimatingOverlay", "overlay_vars" ),
/// </code>
///
/// so <c>m_AnimOverlay</c> is never networked for a player, in any TF2 demo. Sentries, dispensers,
/// teleporters, sappers and taunt props do send it; players do not. The same block excludes
/// <c>m_nSequence</c>, <c>m_flPlaybackRate</c>, <c>m_flPoseParameter</c>,
/// <c>DT_ServerAnimationData.m_flCycle</c> and <c>m_flAnimTime</c> — everything
/// <c>CTFPlayerAnimState</c> rebuilds on the client.
///
/// **What IS sent is the trigger.** <c>CTEPlayerAnimEvent</c> (<c>tf_player.cpp:324</c>) carries
/// the player, a <c>PlayerAnimEvent_t</c> and a data word, and <c>TE_PlayerAnimEvent</c> broadcasts
/// it to everyone who can see that player. Measured in <c>z1800.dem</c>: 40,288 of them, the most
/// common temp entity in the file by an order of magnitude, of which 762 are plain reloads.
///
/// **A POV demo cannot show the recorder's own gestures.** <c>TE_PlayerAnimEvent</c> calls
/// <c>filter.RemoveRecipient( pPlayer )</c> for every event except the custom gestures and
/// <c>SNAP_YAW</c>, because a player predicts their own. So a POV recording carries every other
/// player's gestures and none of its own, and a SourceTV recording carries all of them. That is a
/// fact about the format, not a gap here.
/// </remarks>
public sealed class PlayerGestureFeed
{
    /// <summary>The temp entity class that carries a player animation event.</summary>
    public const string EventClassName = "CTEPlayerAnimEvent";

    /// <summary>The property naming the player, by index rather than by handle.</summary>
    /// <remarks>
    /// **Both spellings are on the wire, by the demo's age**: every one of the 40,288 events in <c>z1800.dem</c> says
    /// <c>m_iPlayerIndex</c>, and a demo of 2026 the SDK's <c>m_hPlayer</c> (<c>tf_player.cpp:335</c>), a handle, decoded to its
    /// entity index by the same mask the rest of the project uses. <see cref="Fields"/> alone reads either.
    /// </remarks>
    public const string PlayerIndexProperty = "m_iPlayerIndex";

    /// <summary>The handle spelling of the same field, as the published SDK declares it.</summary>
    public const string PlayerHandleProperty = "m_hPlayer";

    /// <summary>The event id, a <c>PlayerAnimEvent_t</c>.</summary>
    public const string EventProperty = "m_iEvent";

    /// <summary>The event's data word: an activity index for the two events that carry one.</summary>
    public const string DataProperty = "m_nData";

    /// <summary>Entity index bits in a networked handle, <c>const.h</c>.</summary>
    private const int EntityIndexBits = 11;

    /// <summary>Records one decoded temp entity, ignoring every class but the gesture one.</summary>
    /// <param name="className">The temp entity's class name, from the schema.</param>
    /// <param name="effect">The decoded effect.</param>
    /// <param name="seconds">
    /// `gpGlobals->curtime` when it fires, which the jump timer and the deployed-pose hold are stamped on
    /// (multiplayer_animstate.cpp:288, tf_playeranimstate.cpp:1028).
    /// </param>
    /// <param name="context">What the player was doing, which says whether a shot is a zoomed sniper's.</param>
    /// <returns>Whether this effect was a gesture event.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="effect"/> is null.</exception>
    public bool Record(string className, DecodedTempEntity effect, double seconds, GestureContext context)
    {
        ArgumentNullException.ThrowIfNull(effect);

        if (!string.Equals(className, EventClassName, StringComparison.Ordinal))
        {
            return false;
        }

        (int who, int which, _, _) = Fields(effect);

        if (who <= 0)
        {
            return false;
        }

        DoAnimationEvent(who, (PlayerAnimEvent)which, seconds, context);
        return true;
    }

    /// <summary>A `CTEPlayerAnimEvent`'s player, event and data word, either spelling of the player.</summary>
    /// <param name="effect">The decoded event.</param>
    /// <returns>The player, the event, the data, and the handle's serial; null in the older spelling, which has none.</returns>
    /// <remarks>
    /// **What is not sent is 0**, as an event is written against zero (<see cref="EntityDecoder.DecodeTempEntities"/>): a shot, event 0, comes with its player
    /// alone. Read as "no event" until B1377, which left most shots without their gesture.
    /// </remarks>
    internal static (int Player, int Event, int Data, int? Serial) Fields(DecodedTempEntity effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        int player = 0;
        int? serial = null;
        int anEvent = 0;
        int data = 0;

        foreach (DecodedProperty property in effect.State)
        {
            string name = property.Definition.Property.Name;

            if (string.Equals(name, PlayerIndexProperty, StringComparison.Ordinal))
            {
                player = (int)property.Value.AsInt;
            }
            else if (string.Equals(name, PlayerHandleProperty, StringComparison.Ordinal))
            {
                // A handle packs the entity index in its low bits and a serial above them.
                player = (int)(property.Value.AsInt & ((1 << EntityIndexBits) - 1));
                serial = (int)(property.Value.AsInt >> EntityIndexBits);
            }
            else if (string.Equals(name, EventProperty, StringComparison.Ordinal))
            {
                anEvent = (int)property.Value.AsInt;
            }
            else if (string.Equals(name, DataProperty, StringComparison.Ordinal))
            {
                data = (int)property.Value.AsInt;
            }
        }

        return (player, anEvent, data, serial);
    }

    /// <summary>`DoAnimationEvent( event )` for one player, less its gesture (<see cref="PlayerAnimState.DoAnimationEvent"/>).</summary>
    private void DoAnimationEvent(int who, PlayerAnimEvent which, double seconds, GestureContext posture)
    {
        switch (which)
        {
            // **The jump drives the main sequence, not a layer**: `DoAnimationEvent( PLAYERANIMEVENT_JUMP )` sets
            // `m_bJumping` and `m_flJumpStartTime` (`multiplayer_animstate.cpp:288`), which HandleJumping then reads.
            case PlayerAnimEvent.Jump:
                _jumpStarted[who] = seconds;
                _firstJumpFrame.Add(who);
                RestartMainSequence(who);
                break;

            // **The air dash is a jump when none is in force, and it forces the air walk off**
            // (`tf_playeranimstate.cpp:1184-1193`): `if ( !m_bJumping )` it starts the jump clock, and then
            // `m_bInAirWalk = false` unconditionally — so a scout who walks off a ledge and dashes plays the jump
            // phases, and a reload after the dash stands even while he is still in the air.
            case PlayerAnimEvent.DoubleJump:
                if (_jumpStarted.TryAdd(who, seconds))
                {
                    _firstJumpFrame.Add(who);
                    RestartMainSequence(who);
                }

                _inAirWalk.Remove(who);
                break;

            // **A zoomed sniper's shot holds the deployed pose two seconds** (`tf_playeranimstate.cpp:1013-1028`), the
            // `else if` after the minigun — the same test the gesture's own DEPLOYED activity is chosen by.
            case PlayerAnimEvent.AttackPrimary when posture.IsSniperZoomed && !posture.IsMinigun:
                _holdDeployedUntil[who] = seconds + HoldDeployedSeconds;
                break;

            // **A respawn clears the animation state** (`multiplayer_animstate.cpp:310-313`).
            case PlayerAnimEvent.Spawn:
                ClearAnimationState(who);
                break;

            default:
                break;
        }
    }

    /// <summary>Each player's `m_flHoldDeployedPoseUntilTime`, in demo seconds (B437).</summary>
    /// <remarks>Not cleared by `ClearAnimationState`, which leaves it alone; only moving cancels it.</remarks>
    private readonly Dictionary<int, double> _holdDeployedUntil = [];

    /// <summary>`curtime + 2.0` (`tf_playeranimstate.cpp:1028`).</summary>
    private const double HoldDeployedSeconds = 2d;

    /// <summary>`m_flHoldDeployedPoseUntilTime &gt; gpGlobals-&gt;curtime`.</summary>
    /// <param name="entityIndex">The player.</param>
    /// <param name="seconds">Demo time now.</param>
    /// <returns>Whether the deployed pose is held.</returns>
    public bool HoldsDeployedPose(int entityIndex, double seconds) =>
        _holdDeployedUntil.TryGetValue(entityIndex, out double until) && until > seconds;

    /// <summary>`HandleMoving`'s cancel: `if ( flSpeed &gt; MOVING_MINIMUM_SPEED ) m_flHoldDeployedPoseUntilTime = 0.0;`.</summary>
    /// <param name="entityIndex">The player, whose `HandleMoving` ran this frame.</param>
    /// <param name="horizontalSpeed">`GetOuterXYSpeed()`.</param>
    public void StepMoving(int entityIndex, float horizontalSpeed)
    {
        if (horizontalSpeed > PlayerActivityState.MovingMinimumSpeed)
        {
            _holdDeployedUntil.Remove(entityIndex);
        }
    }

    /// <summary>Each player's `m_bInAirWalk` (`tf_playeranimstate.h`), the latch `HandleJumping` keeps (B112).</summary>
    private readonly HashSet<int> _inAirWalk = [];

    /// <summary>`m_bInAirWalk`: whether the player is air-walking, as the last step or event left it.</summary>
    /// <param name="entityIndex">The player.</param>
    /// <returns>The latch.</returns>
    /// <remarks>
    /// **One latch, read by the body and by the reload**, which is how the engine has it: `HandleJumping` sets it and
    /// returns the air-walking body activity from the same test, and `DoAnimationEvent` reads it for the three reload
    /// cases. A class whose script sets `DontDoAirwalk` never reaches the block, so its latch is never set.
    /// </remarks>
    public bool InAirWalk(int entityIndex) => _inAirWalk.Contains(entityIndex);

    /// <summary>`CTFPlayerAnimState::HandleJumping`, once a frame (`tf_playeranimstate.cpp:1427-1537`).</summary>
    /// <param name="entityIndex">The player.</param>
    /// <param name="risingSpeed">
    /// `vecVelocity.z` — on the client `GetOuterAbsVelocity` is `EstimateAbsVelocity`, from position history — or null
    /// when there is no history yet, which is no rise.
    /// </param>
    /// <param name="flags">`m_fFlags`: `FL_ONGROUND` and `FL_DUCKING`.</param>
    /// <param name="waistDeep">`GetWaterLevel() &gt;= WL_Waist`.</param>
    /// <param name="grappling">`GetGrapplingHookTarget() != NULL`.</param>
    /// <param name="firingHeavy">A heavy under `TF_COND_AIMING`, for whom the function returns first.</param>
    /// <param name="seconds">`gpGlobals->curtime` now, which the jump is timed on.</param>
    /// <param name="script">The player's class script: `bValidAirWalkClass` and `bNewJump`.</param>
    /// <param name="modelCrouchWalks">`SelectWeightedSequence( TranslateActivity( ACT_MP_CROUCHWALK ) ) &gt;= 0`.</param>
    /// <returns>
    /// The activity it leaves in `idealActivity` when it returns true, or null when it returns false and
    /// `CalcMainActivity` goes on to the duck, the swim and the run.
    /// </returns>
    /// <remarks>
    /// <code>
    /// if ( heavy &amp;&amp; InCond( TF_COND_AIMING ) ) return false;                                          // :1439-1440
    /// if ( bValidAirWalkClass &amp;&amp; ( vecVelocity.z &gt; 300.0f || m_bInAirWalk || grapple ) &amp;&amp; !bInDuck )      // :1446
    ///     if ( onGround &amp;&amp; m_bInAirWalk ) { m_bInAirWalk = false; RestartGesture( JUMP, ACT_MP_JUMP_LAND ); } // :1449-1453
    ///     else if ( waist deep )           m_bInAirWalk = false;                                        // :1455-1458
    ///     else if ( !onGround )          { idealActivity = ACT_MP_AIRWALK; m_bInAirWalk = true; }       // :1461-1472
    /// else if ( m_bJumping ) …                                                                          // :1476-1530
    /// return m_bJumping || m_bInAirWalk;                                                                // :1534
    /// </code>
    ///
    /// **The duck shuts the block out, so it neither sets nor clears.** A player who crouches through a rocket jump
    /// never latches, and one who latched and then crouches keeps it — and stands, because the return is true with
    /// `idealActivity` untouched. **The jump's bookkeeping is the block's `else`**, so while the block runs the jump
    /// is neither timed out nor landed, and the step the latch ends with a jump still in force stands too (B437).
    /// `bInDuck` is the flag, dropped when the model has no sequence for the translated crouch walk (`:1429-1433`).
    ///
    /// **Not ported:** `ACT_MP_FALLING_STOMP` (`:1464-1467`), which needs the local-only `m_flFallVelocity`.
    /// </remarks>
    public PlayerActivity? HandleJumping(
        int entityIndex,
        float? risingSpeed,
        int flags,
        bool waistDeep,
        bool grappling,
        bool firingHeavy,
        double seconds,
        ClassAnimationScript script,
        bool modelCrouchWalks = true)
    {
        if (firingHeavy)
        {
            return null;
        }

        bool onGround = (flags & PlayerActivityState.OnGround) != 0;
        bool inDuck = (flags & PlayerActivityState.Ducking) != 0 && modelCrouchWalks;
        PlayerActivity ideal = PlayerActivity.StandIdle;

        if (!script.DontDoAirwalk &&
            (risingSpeed > PlayerActivityState.AirwalkRiseSpeed || InAirWalk(entityIndex) || grappling) &&
            !inDuck)
        {
            // The landing (:1449-1453) and the water (:1455-1460) both clear and restart the main sequence, and both are
            // asked before the air. The water's restart does not ask the latch. Entering the air walk restarts nothing.
            if (onGround && _inAirWalk.Remove(entityIndex))
            {
                RestartMainSequence(entityIndex);
                _landed.Add(entityIndex);
            }
            else if (waistDeep)
            {
                _inAirWalk.Remove(entityIndex);
                RestartMainSequence(entityIndex);
            }
            else if (!onGround)
            {
                ideal = PlayerActivity.Airwalk;
                _inAirWalk.Add(entityIndex);
            }
        }
        else if (Jumping(entityIndex, seconds, onGround, waistDeep, script) is { } jumping)
        {
            ideal = PhaseOf(jumping, script);
        }

        return _jumpStarted.ContainsKey(entityIndex) || InAirWalk(entityIndex) ? ideal : null;
    }

    /// <summary>The jump's activity while `m_bJumping` holds (`:1511-1528`).</summary>
    private static PlayerActivity PhaseOf(double jumping, ClassAnimationScript script)
    {
        if (script.DontDoNewJump)
        {
            return PlayerActivity.LegacyJump;
        }

        return jumping > PlayerActivityState.JumpStartSeconds ? PlayerActivity.Jump : PlayerActivity.JumpStart;
    }

    /// <summary>Players whose last <see cref="HandleJumping"/> asked for the landing.</summary>
    private readonly HashSet<int> _landed = [];

    /// <summary>
    /// Whether the player's <see cref="HandleJumping"/> reached `RestartGesture( GESTURE_SLOT_JUMP, ACT_MP_JUMP_LAND )`
    /// (`tf_playeranimstate.cpp:1453`, `:1507`), which his anim state then does; asked once.
    /// </summary>
    /// <param name="entityIndex">The player.</param>
    /// <returns>Whether he landed.</returns>
    public bool TakeLanding(int entityIndex) => _landed.Remove(entityIndex);

    /// <summary>`ClearAnimationState`, for everything this feed holds of one player.</summary>
    /// <param name="entityIndex">The player.</param>
    /// <remarks>
    /// **The TF override clears `m_bInAirWalk` and chains to the base** (`tf_playeranimstate.cpp:112-117`), which
    /// clears `m_bJumping` and resets every gesture slot (`multiplayer_animstate.cpp:136-146`; <see cref="PlayerAnimState"/>'s). It runs on a respawn
    /// (`:310-313`) and on every frame `Update` does not animate the player: a custom model without the class's
    /// animations (`tf_playeranimstate.cpp:340-366`), `EF_NODRAW`, a dormant player and a dead one
    /// (`multiplayer_animstate.cpp:1381-1395`).
    ///
    /// Not held here and so not cleared here: the specific main sequence, which the base also resets. The base's
    /// `m_bCurrentFeetYawInitialized = false` is vestigial — nothing reads it — so it moves no feet (B437).
    /// </remarks>
    public void ClearAnimationState(int entityIndex)
    {
        _inAirWalk.Remove(entityIndex);
        _jumpStarted.Remove(entityIndex);
        _landed.Remove(entityIndex);
    }

    /// <summary>Everything this feed holds of one slot's player, dropped because a new player has taken the slot (B727).</summary>
    /// <param name="entityIndex">The slot.</param>
    /// <remarks>
    /// **A new serial is a new <c>C_TFPlayer</c>, with an animation state of its own** (`c_baseentity.cpp:1088-1125`;
    /// <c>C_TFPlayer</c>'s constructor makes its <c>CTFPlayerAnimState</c>), so nothing the last occupant's state held
    /// carries over: the jump and the air walk that <see cref="ClearAnimationState"/> clears, and the
    /// deployed-pose hold that it does not.
    ///
    /// **Assumed, not ported:** an event still queued for the last occupant fires onto the newcomer, because the feed is
    /// keyed by slot. The engine's <c>C_TEPlayerAnimEvent::PostDataUpdate</c> resolves an <c>EHANDLE</c> when it fires
    /// (c_tf_player.cpp:458-473), which a changed serial would drop — reachable only if the swap lands inside the
    /// interpolation window after the event, which a reconnect into a slot does not.
    /// </remarks>
    public void Forget(int entityIndex)
    {
        ClearAnimationState(entityIndex);
        _holdDeployedUntil.Remove(entityIndex);

        // A new anim state's `m_bFirstJumpFrame` is false and `m_bFirstSwimFrame` true (`multiplayer_animstate.cpp:70-74`).
        // The restart count runs on: the scene forgets the slot's last count with the occupant.
        _firstJumpFrame.Remove(entityIndex);
        _swimming.Remove(entityIndex);
    }

    /// <summary>How many times the player's anim state has called `RestartMainSequence` (`multiplayer_animstate.cpp:787-795`).</summary>
    /// <param name="entityIndex">The player.</param>
    /// <returns>The count; the scene restarts his main cycle on a frame that sees it move.</returns>
    public int MainRestarts(int entityIndex) => _mainRestarts.GetValueOrDefault(entityIndex);

    /// <summary>Each player's `RestartMainSequence` count.</summary>
    private readonly Dictionary<int, int> _mainRestarts = [];

    /// <summary>Players whose `m_bFirstSwimFrame` is false: in the water since `HandleSwimming` last restarted them.</summary>
    private readonly HashSet<int> _swimming = [];

    /// <summary>`CMultiPlayerAnimState::HandleSwimming`'s restart, on a frame it is reached (`multiplayer_animstate.cpp:869-895`).</summary>
    /// <param name="entityIndex">The player.</param>
    /// <param name="waistDeep">`GetWaterLevel() &gt;= WL_Waist`.</param>
    public void HandleSwimming(int entityIndex, bool waistDeep)
    {
        if (!waistDeep)
        {
            _swimming.Remove(entityIndex);
        }
        else if (_swimming.Add(entityIndex))
        {
            RestartMainSequence(entityIndex);
        }
    }

    /// <summary>`RestartMainSequence`: counted, for the scene to restart the cycle on (B876 part 2).</summary>
    private void RestartMainSequence(int entityIndex) =>
        _mainRestarts[entityIndex] = _mainRestarts.GetValueOrDefault(entityIndex) + 1;

    /// <summary>Players whose `m_bFirstJumpFrame` is set: a jump event since the jump block last ran (`:1484-1488`).</summary>
    private readonly HashSet<int> _firstJumpFrame = [];

    /// <summary>Each player's `m_flJumpStartTime` while `m_bJumping` holds, in demo seconds.</summary>
    private readonly Dictionary<int, double> _jumpStarted = [];

    /// <summary>
    /// How long a player has been jumping, or null when `m_bJumping` is not set — HandleJumping's clear, applied here:
    /// back on the ground more than 0.2 s after the jump began, or waist-deep in water (`tf_playeranimstate.cpp:1491`).
    /// </summary>
    /// <param name="entityIndex">The player.</param>
    /// <param name="seconds">Demo time now.</param>
    /// <param name="onGround">`FL_ONGROUND`.</param>
    /// <param name="waistDeep">`GetWaterLevel() >= WL_Waist`.</param>
    /// <param name="script">The class script, whose `bNewJump` gates the landing gesture; the engine's default when omitted.</param>
    /// <returns>Seconds since the jump event, or null.</returns>
    public double? Jumping(
        int entityIndex,
        double seconds,
        bool onGround,
        bool waistDeep,
        ClassAnimationScript script = default)
    {
        if (!_jumpStarted.TryGetValue(entityIndex, out double started))
        {
            return null;
        }

        // `if ( m_bFirstJumpFrame ) { m_bFirstJumpFrame = false; RestartMainSequence(); }` (:1484-1488), then each clear
        // restarts it again (:1493-1494, :1502-1503).
        if (_firstJumpFrame.Remove(entityIndex))
        {
            RestartMainSequence(entityIndex);
        }

        if (waistDeep)
        {
            _jumpStarted.Remove(entityIndex);
            RestartMainSequence(entityIndex);
            return null;
        }

        // **The landing is made HERE, by the clear, whatever the slot held** (`:1501-1508`, B437). An ordinary jump
        // plays no gesture of its own, so a landing that replaced the slot's double jump never followed one. Without
        // it `ACT_MP_DOUBLEJUMP` — a full-body animation — also goes on playing after the landing (B284).
        if (onGround && seconds - started > GroundBelievedAfterSeconds)
        {
            _jumpStarted.Remove(entityIndex);
            RestartMainSequence(entityIndex);

            if (!script.DontDoNewJump)
            {
                _landed.Add(entityIndex);
            }

            return null;
        }

        return Math.Max(0d, seconds - started);
    }

    /// <summary>The activity a landing replaces the jump gesture with.</summary>
    public const string LandActivity = "ACT_MP_JUMP_LAND";

    /// <summary>
    /// How long after a jump began the ground flag is believed, in seconds.
    /// </summary>
    /// <remarks>
    /// **Valve's own guard, and Valve's own reason** (<c>tf_playeranimstate.cpp:1498</c>):
    /// *"Don't check if he's on the ground for a sec.. sometimes the client still has the on-ground
    /// flag set right when the message comes in."* Without it a jump would be cancelled by the
    /// ground flag of the tick it started on.
    /// </remarks>
    private const double GroundBelievedAfterSeconds = 0.2d;
}
