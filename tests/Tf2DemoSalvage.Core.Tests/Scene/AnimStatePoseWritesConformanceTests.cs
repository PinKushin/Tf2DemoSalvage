using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 session 5j: which frames `CTFPlayerAnimState::Update` writes a player's movement and aim pose parameters
/// (`tf_playeranimstate.cpp:325-515`); where it does not, the scene draws their per-frame latch's echo.
/// </summary>
public sealed class AnimStatePoseWritesConformanceTests
{
    /// <remarks>
    /// `bIsImmobilized = bInTaunt || IsControlStunned()` skips `ComputePoseParam_MoveYaw`, but a taunt writes `move_x`/`move_y`
    /// through `Taunt_ComputePoseParam_*` (unconditionally, `:821-860`) and a kart through `Vehicle_ComputePoseParam_MoveYaw`,
    /// and `if ( !bIsImmobilized || bInTaunt || bInKart )` aims. So only a control stun outside both skips them. A movement
    /// stun (flags 1) is not a control stun. Dead: `ShouldUpdateAnimState` is false (`multiplayer_animstate.cpp:1381-1395`).
    /// </remarks>
    [TestCase(0, 0, 0, 0, true, TestName = "AnimStateWritesPose_AnAlivePlayer_IsTrue")]
    [TestCase(1 << PlayerConditions.Stunned, 0, 2, 0, false, TestName = "AnimStateWritesPose_AControlStunnedPlayer_IsFalse")]
    [TestCase(1 << PlayerConditions.Stunned, 0, 1, 0, true, TestName = "AnimStateWritesPose_AMovementStunnedPlayer_IsTrue")]
    [TestCase((1 << PlayerConditions.Stunned) | (1 << PlayerConditions.Taunting), 0, 2, 0, true,
        TestName = "AnimStateWritesPose_AControlStunnedTauntingPlayer_IsTrue")]
    [TestCase(1 << PlayerConditions.Stunned, 1 << (PlayerConditions.HalloweenKart - 64), 2, 0, true,
        TestName = "AnimStateWritesPose_AControlStunnedPlayerInAKart_IsTrue")]
    [TestCase(0, 0, 0, 2, false, TestName = "AnimStateWritesPose_ADeadPlayer_IsFalse")]
    public void AnimStateWritesPose_ByCondition_IsTheAnimStatesBranch(int cond, int ex2, int stunFlags, int lifeState, bool writes)
    {
        ScenePlayer player = new(EntityIndex: 3, X: 0f, Y: 0f, Z: 0f, Team: 2, Health: 125, PlayerClass: 1)
        {
            Conditions = new PlayerConditions(cond, 0, ex2, 0, 0),
            StunFlags = stunFlags,
            StunIndex = 0,
            LifeState = lifeState,
        };

        player.AnimStateWritesPose.ShouldBe(writes);
    }

    /// <remarks>
    /// `ShouldUpdateAnimState` (`multiplayer_animstate.cpp:1381-1395`) is `IsAlive() || m_bDying`, and `m_bDying` is never
    /// set in TF2 (nothing sends `PLAYERANIMEVENT_DIE`). Past it, the weapon's `m_PlayerPoseParams` are written whatever the
    /// stun (`tf_playeranimstate.cpp:414-417`), so a control-stunned player still updates.
    /// </remarks>
    [TestCase(0, 0, 0, true, TestName = "AnimStateUpdates_AnAlivePlayer_IsTrue")]
    [TestCase(1 << PlayerConditions.Stunned, 2, 0, true, TestName = "AnimStateUpdates_AControlStunnedPlayer_IsTrue")]
    [TestCase(0, 0, 1, false, TestName = "AnimStateUpdates_ADyingPlayer_IsFalse")]
    [TestCase(0, 0, 2, false, TestName = "AnimStateUpdates_ADeadPlayer_IsFalse")]
    public void AnimStateUpdates_ByLifeState_IsShouldUpdateAnimState(int cond, int stunFlags, int lifeState, bool updates)
    {
        ScenePlayer player = new(EntityIndex: 3, X: 0f, Y: 0f, Z: 0f, Team: 2, Health: 125, PlayerClass: 1)
        {
            Conditions = new PlayerConditions(cond, 0, 0, 0, 0),
            StunFlags = stunFlags,
            StunIndex = 0,
            LifeState = lifeState,
        };

        player.AnimStateUpdates.ShouldBe(updates);
    }
}
