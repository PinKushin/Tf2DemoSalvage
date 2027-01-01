using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// One usercmd through <c>CTFGameMovement::ProcessMovement</c>, each expectation computed from the SDK by hand.
/// </summary>
/// <remarks>
/// <c>src/game/shared/gamemovement.cpp</c> and <c>src/game/shared/tf/tf_gamemovement.cpp</c>, with the default
/// <c>sv_*</c> values of <c>movevars_shared.cpp:37-100</c>: gravity 800, friction 4, stopspeed 100, accelerate and
/// airaccelerate 10. A tick is 0.015 s, so half a tick of gravity (<c>StartGravity</c>, <c>FinishGravity</c>) is 6.
/// The world is one half-space; a player resting on a floor sits <c>DIST_EPSILON</c> above it, where a trace leaves him.
/// </remarks>
public sealed class TfGameMovementConformanceTests
{
    private const float Tick = 0.015f;
    private const uint InJump = 1 << 1;
    private const uint InDuck = 1 << 2;

    [Test]
    public void ProcessMovement_OnTheGroundWithNoInput_LosesOneTickOfFriction()
    {
        // Friction (gamemovement.cpp:1610): drop = max(speed, stopspeed) · friction · dt = 300 · 4 · 0.015 = 18.
        PredictedPlayer player = Standing() with { Velocity = new Vector3(300f, 0f, 0f) };

        Run(Floor(), ref player, Command()).ShouldBeTrue();

        player.Velocity.X.ShouldBe(282f, 1e-3f);
        player.Velocity.Z.ShouldBe(0f);
    }

    [Test]
    public void ProcessMovement_FromRestHoldingForward_AcceleratesByAccelTimesWishSpeed()
    {
        // CheckParameters clamps forwardmove 450 to the 300 max; Accelerate adds 10 · 0.015 · 300 = 45.
        PredictedPlayer player = Standing();

        Run(Floor(), ref player, Command(forward: 450f));

        player.Velocity.X.ShouldBe(45f, 1e-3f);
    }

    [Test]
    public void ProcessMovement_JumpingFromTheGround_Leaves289LessTwoHalfTicksOfGravity()
    {
        // StartGravity −6, CheckJumpButton +289 and FinishGravity −6, then the end-of-move FinishGravity −6: 271.
        PredictedPlayer player = Standing();

        Run(Floor(), ref player, Command(buttons: InJump));

        player.Velocity.Z.ShouldBe(271f, 1e-3f);
        player.OnGround.ShouldBeFalse();
    }

    [Test]
    public void ProcessMovement_FallingInTheOpen_GainsOneTickOfGravity()
    {
        PredictedPlayer player = Standing() with { Origin = new Vector3(0f, 0f, 500f), OnGround = false };

        Run(Floor(), ref player, Command());

        player.Velocity.Z.ShouldBe(-12f, 1e-3f);
    }

    [Test]
    public void ProcessMovement_InTheAirHoldingForward_IsCappedAtThirtyUnitsOfAirSpeed()
    {
        // GetAirSpeedCap is 30 (gamemovement.h:104): AirAccelerate adds min(45, 30 − 0).
        PredictedPlayer player = Standing() with { Origin = new Vector3(0f, 0f, 500f), OnGround = false };

        Run(Floor(), ref player, Command(forward: 450f));

        player.Velocity.X.ShouldBe(30f, 1e-3f);
    }

    /// <remarks>
    /// TryPlayerMove's first plane in the air clips with an overbounce of 1 + sv_bounce · (1 − friction) = 1, and leaves him moving off it
    /// by `DIST_EPSILON` unless `sv_wallbug` (gamemovement.cpp:3232-3240, 2026-12 SDK).
    /// </remarks>
    [TestCase(false, -0.03125f)]
    [TestCase(true, 0f)]
    public void ProcessMovement_FlyingIntoAWall_LosesTheComponentIntoIt(bool wallbug, float across)
    {
        PredictedPlayer player = Standing() with
        {
            Origin = new Vector3(50f, 0f, 500f),
            Velocity = new Vector3(2000f, 0f, 0f),
            OnGround = false,
        };

        Run(Wall(), ref player, Command(), wallbug: wallbug);

        player.Velocity.X.ShouldBe(across, 1e-4f);
        player.Velocity.Z.ShouldBe(-12f, 1e-3f);
        player.Origin.X.ShouldBeLessThan(100f - 24f);
    }

    /// <remarks>
    /// "we made a very short move so just collect the contact plane and don't move" (gamemovement.cpp:2635-2648, 2026-12 SDK): 0.04 from the wall he could go
    /// 0.00875, less than `DIST_EPSILON`. He stays, and the next try is moved off the wall by one; with `sv_wallbug` he goes up to it.
    /// </remarks>
    [TestCase(false, 75.96f - 0.03125f - (0.03125f * 0.015f))]
    [TestCase(true, 75.96875f)]
    public void ProcessMovement_AHairFromAWall_TakesNoStepTowardIt(bool wallbug, float expected)
    {
        PredictedPlayer player = Standing() with
        {
            Origin = new Vector3(75.96f, 0f, 500f),
            Velocity = new Vector3(100f, 0f, 0f),
            OnGround = false,
        };

        Run(Wall(), ref player, Command(), wallbug: wallbug);

        player.Origin.X.ShouldBe(expected, 1e-4f);
    }

    /// <remarks>
    /// "if we landed on a standable surface with a very small horizontal velocity, zero it" (gamemovement.cpp:2738-2751, 2026-12 SDK): under
    /// 1 unit a second, and not with `sv_wallbug`. He falls at 206 units a second from 2.5 up, more than the 2 that count as
    /// standing, so meets the floor at 0.799 of the tick's 3.09 units, and slides on for the rest of it or not.
    /// </remarks>
    [TestCase(false, 0.9f, 0.9f * 0.015f * 0.799f)]
    [TestCase(false, 1.1f, 1.1f * 0.015f)]
    [TestCase(true, 0.9f, 0.9f * 0.015f)]
    public void ProcessMovement_LandingAlmostStill_StopsHim(bool wallbug, float across, float expected)
    {
        PredictedPlayer player = Standing() with
        {
            Origin = new Vector3(0f, 0f, 2.5f),
            Velocity = new Vector3(across, 0f, -200f),
            OnGround = false,
        };

        Run(Floor(), ref player, Command(), wallbug: wallbug);

        player.OnGround.ShouldBeTrue("the control: he landed");
        player.Origin.X.ShouldBe(expected, 1e-4f);
    }

    [Test]
    public void ProcessMovement_AScoutJumpingInTheAir_AirDashesAlongHisWish()
    {
        // AirDash (tf_gamemovement.cpp:992): velocity = wish (forward · 400) plus 268.33 up, then FinishGravity −6.
        PredictedPlayer player = Standing() with
        {
            Origin = new Vector3(0f, 0f, 500f),
            OnGround = false,
            PlayerClass = 1,
            MaxSpeed = 400f,
        };

        Run(Floor(), ref player, Command(forward: 450f, buttons: InJump));

        player.Velocity.X.ShouldBe(400f, 1e-3f);
        player.Velocity.Z.ShouldBe(268.3281572999747f - 6f, 1e-3f);
        player.AirDash.ShouldBe(1);
    }

    [Test]
    public void ProcessMovement_ASecondAirJumpForANonScout_IsIgnored()
    {
        PredictedPlayer player = Standing() with { Origin = new Vector3(0f, 0f, 500f), OnGround = false };

        Run(Floor(), ref player, Command(buttons: InJump));

        player.Velocity.Z.ShouldBe(-12f, 1e-3f);
    }

    [Test]
    public void ProcessMovement_DuckedOnTheGround_CropsTheMoveToAThird()
    {
        // HandleDuckingSpeedCrop (gamemovement.cpp:4306): 300 · 0.333 = 100; Accelerate adds 10 · 0.015 · 100.
        PredictedPlayer player = Standing() with { Ducked = true, FlDucking = true };

        Run(Floor(), ref player, Command(forward: 450f, buttons: InDuck));

        player.Velocity.X.ShouldBe(15f, 1e-2f);
    }

    [Test]
    public void ProcessMovement_ShieldCharging_DrivesForwardAtTheChargeSpeed()
    {
        // ChargeMove (tf_gamemovement.cpp:484): forwardmove 750 whatever was pressed; Accelerate adds 10 · 0.015 · 750.
        PredictedPlayer player = Standing() with { MaxSpeed = 750f, Conditions = new Core.Scene.PlayerConditions(1 << 17, 0, 0, 0, 0) };

        Run(Floor(), ref player, Command());

        player.Velocity.X.ShouldBe(112.5f, 1e-3f);
    }

    [Test]
    public void ProcessMovement_WithNoWorld_DeclinesToPredict()
    {
        PredictedPlayer player = Standing();

        Run((_, _, _, _, _) => null, ref player, Command()).ShouldBeFalse();
    }

    [Test]
    public void ProcessMovement_HoldingDuckWithTheNetworkedDucktimeAt190MsIn_FinishesTheDuck()
    {
        // OnDuck (tf_gamemovement.cpp:3261-3270): ReduceTimers takes 15 ms off m_flDucktime, so 1000 − 810 + 15 = 205 ms
        // have elapsed, past TIME_TO_DUCK's 200 — FinishDuck sets FL_DUCKING.
        PredictedPlayer player = Standing() with { Ducking = true, DuckTime = 810f };

        Run(Floor(), ref player, Command(buttons: InDuck), button: InDuck);

        player.FlDucking.ShouldBeTrue();
        player.Ducked.ShouldBeTrue();
    }

    [Test]
    public void ProcessMovement_HoldingDuckWithTheNetworkedDucktimeAt150MsIn_IsStillInTransition()
    {
        // The control: 1000 − 850 + 15 = 165 ms is under 200, so the duck is still a transition.
        PredictedPlayer player = Standing() with { Ducking = true, DuckTime = 850f };

        Run(Floor(), ref player, Command(buttons: InDuck), button: InDuck);

        player.FlDucking.ShouldBeFalse();
        player.Ducking.ShouldBeTrue();
        player.DuckTime.ShouldBe(835f, 1e-3f);
    }

    [Test]
    public void ProcessMovement_PressingDuckInTheAirAtFeetDeep_IsRefused()
    {
        // DuckOverrides (tf_gamemovement.cpp:3184-3188): water at the feet (WL_Feet 1) while not on the ground clears IN_DUCK.
        PredictedPlayer player = Standing() with { Origin = new Vector3(0f, 0f, 500f), OnGround = false, WaterLevel = 1 };

        Run(Floor(), ref player, Command(buttons: InDuck));

        player.FlDucking.ShouldBeFalse();
        player.Ducking.ShouldBeFalse();
    }

    [Test]
    public void ProcessMovement_PressingDuckInTheAirDry_DucksAtOnce()
    {
        // The control: out of the water, a duck pressed in the air finishes at once (OnDuck, :3267, bInAir).
        PredictedPlayer player = Standing() with { Origin = new Vector3(0f, 0f, 500f), OnGround = false };

        Run(Floor(), ref player, Command(buttons: InDuck));

        player.FlDucking.ShouldBeTrue();
    }

    [Test]
    public void ProcessMovement_ReleasingDuckOnTheGroundWithoutAutoMovement_StaysDucked()
    {
        // OnUnDuck (tf_gamemovement.cpp:3306): m_bAllowAutoMovement false, on the ground and not mid-transition, so the
        // unduck branch is skipped entirely.
        PredictedPlayer player = Standing() with { Ducked = true, FlDucking = true, AllowAutoMovement = false };

        Run(Floor(), ref player, Command(), button: InDuck);

        player.FlDucking.ShouldBeTrue();
        player.Ducking.ShouldBeFalse();
    }

    [Test]
    public void ProcessMovement_ReleasingDuckOnTheGroundWithAutoMovement_StartsTheUnduck()
    {
        // The control: allowed, the release resets m_flDucktime to 1000 (:3313) and a 0 ms unduck is a transition (:3348).
        PredictedPlayer player = Standing() with { Ducked = true, FlDucking = true };

        Run(Floor(), ref player, Command(), button: InDuck);

        player.Ducking.ShouldBeTrue();
        player.DuckTime.ShouldBe(1000f);
    }

    [Test]
    public void ProcessMovement_LeavingTheGroundWithABaseVelocity_TakesTheGroundsZeroVerticalVelocity()
    {
        // CGameMovement::SetGroundEntity (gamemovement.cpp:3624-3629): leaving the ground sets the base velocity's z to the
        // ground's, and the client knows no brush entity's m_vecVelocity (DT_BaseEntity carries none,
        // c_baseentity.cpp:438-485), so z becomes 0. StartGravity then adds no 100 · 0.015: −6 and −6 is −12.
        PredictedPlayer player = Standing() with { Origin = new Vector3(0f, 0f, 100f), BaseVelocity = new Vector3(0f, 0f, 100f) };

        Run(Floor(), ref player, Command());

        player.OnGround.ShouldBeFalse();
        player.Velocity.Z.ShouldBe(-12f, 1e-3f);
        player.BaseVelocity.Z.ShouldBe(0f);
    }

    [Test]
    public void ProcessMovement_StuckAnEighthIntoTheFloorOnACheckTick_IsNudgedToTheFirstFreeTableOffset()
    {
        // CGameMovement::CheckStuck (gamemovement.cpp:3420-3439): stuck in the world, the client walks rgv3tStuckTable —
        // (0,0,−0.125), (0,0,0), (0,0,0.125) (:3252) — and keeps the first clear one: z −0.1 + 0.125 = 0.025.
        PredictedPlayer player = Standing() with { Origin = new Vector3(0f, 0f, -0.1f) };

        Run(Floor(), ref player, Command(), commandNumber: 66);

        player.Origin.Z.ShouldBe(0.025f, 1e-4f);
    }

    [Test]
    public void ProcessMovement_StuckOffACheckTick_IsLeftWhereHeIs()
    {
        // The control: CheckInterval (gamemovement.cpp:689-701) runs CheckStuck when (command + entindex) % 66 is 0 —
        // (int)(CHECK_STUCK_INTERVAL 1.0 / 0.015) — so command 67 does not, and nothing moves him out.
        PredictedPlayer player = Standing() with { Origin = new Vector3(0f, 0f, -0.1f) };

        Run(Floor(), ref player, Command(), commandNumber: 67);

        player.Origin.Z.ShouldBe(-0.1f, 1e-4f);
    }

    [Test]
    public void ProcessMovement_StartingInsideAnEnemyOnACheckTick_PassesThroughEnemiesAndKeepsHisSpeed()
    {
        // CTFGameMovement::CheckStuck (tf_gamemovement.cpp:1399-1415): stuck in a player, m_isPassingThroughEnemies drops
        // the enemy team's contents from PlayerSolidMask (:269-283), the re-trace is clear, and he moves on: 300 less a tick
        // of friction is 282.
        PredictedPlayer player = Standing() with { Velocity = new Vector3(300f, 0f, 0f), Team = 2, EntityIndex = 1 };

        Run(EnemyAround(Floor(), entity: 5), ref player, Command(), commandNumber: 65);

        player.PassingThroughEnemies.ShouldBeTrue();
        player.Velocity.X.ShouldBe(282f, 1e-3f);
    }

    [Test]
    public void ProcessMovement_StartingInsideAnEnemyOffACheckTick_IsHeldByHim()
    {
        // The control: no CheckStuck this command, so the enemy's box, which he starts in and stays in, holds him.
        PredictedPlayer player = Standing() with { Velocity = new Vector3(300f, 0f, 0f), Team = 2, EntityIndex = 1 };

        Run(EnemyAround(Floor(), entity: 5), ref player, Command(), commandNumber: 66);

        player.PassingThroughEnemies.ShouldBeFalse();
        player.Velocity.X.ShouldBe(0f);
    }

    [Test]
    public void ProcessMovement_StartingInsideABuildingOnACheckTick_IsNotLetThrough()
    {
        // Only a PLAYER sets m_isPassingThroughEnemies (:1401); a non-world entity that is not one goes to the base
        // CheckStuck, which tries one table offset (:3462) and, still stuck, skips the move: the velocity is untouched.
        PredictedPlayer player = Standing() with { Velocity = new Vector3(300f, 0f, 0f), Team = 2, EntityIndex = 1 };

        Run(EnemyAround(Floor(), entity: 40), ref player, Command(), commandNumber: 65);

        player.PassingThroughEnemies.ShouldBeFalse();
        player.Velocity.X.ShouldBe(300f);
    }

    private static bool Run(
        PlayerTraceRay trace, ref PredictedPlayer player, UserCommand command, uint button = 0, int commandNumber = 1, bool wallbug = false)
    {
        player.OldButtons = button;

        return new TfGameMovement(trace, MovementConVars.Defaults with { Wallbug = wallbug }, maxClients: 24)
            .ProcessMovement(ref player, command, Tick, first: true, commandNumber);
    }

    /// <summary>
    /// The world, and a box around the origin that only a mask with <c>CONTENTS_BLUETEAM</c> (0x1000) sees — a BLU player
    /// as a RED one's movement meets him, or (above 24) any entity that is not a player — which he starts in and cannot
    /// leave in a tick.
    /// </summary>
    internal static PlayerTraceRay EnemyAround(PlayerTraceRay world, int entity) => (start, end, mins, maxs, mask) =>
    {
        bool sees = entity > 24 || (mask & 0x1000) != 0;

        return sees && start.Length() < 100f
            ? new BspTrace(0f, -1, default, AllSolid: true, BrushEntity: entity, StartSolid: true)
            : world(start, end, mins, maxs, mask);
    };

    internal static PredictedPlayer Standing() => new()
    {
        Origin = new Vector3(0f, 0f, 0.03125f),
        OnGround = true,
        MaxSpeed = 300f,
        PlayerClass = 3,
    };

    internal static UserCommand Command(float forward = 0f, uint buttons = 0) =>
        new(1, 1, 0f, 0f, 0f, forward, 0f, 0f, buttons, 0, 0, 0, 0, 0, 0);

    /// <summary>A floor: everything below z = 0 is solid.</summary>
    internal static PlayerTraceRay Floor() => Through(HalfSpace(0f, 0f, 1f, 0f));

    /// <summary>A wall with no floor: everything at x ≥ 100 is solid.</summary>
    internal static PlayerTraceRay Wall() => Through(HalfSpace(-1f, 0f, 0f, -100f));

    internal static PlayerTraceRay Through(BspLeafTree tree) => (start, end, mins, maxs, mask) =>
    {
        Vector3 centre = (mins + maxs) * 0.5f;
        Vector3 extents = (maxs - mins) * 0.5f;
        Vector3 from = start + centre;
        Vector3 to = end + centre;

        return tree.Trace(from.X, from.Y, from.Z, to.X, to.Y, to.Z, (extents.X, extents.Y, extents.Z), 0, mask);
    };

    internal static BspLeafTree HalfSpace(float nx, float ny, float nz, float distance, int contents = 0x1)
    {
        // Plane 0 is the node's, plane 1 the brush side's. **vbsp gives a node an axial plane facing positive** (planes come in pairs,
        // and the node takes the even one), and the engine's walk reads that axis's coordinate as the distance (`FUN_180169100`, B681);
        // so a negative axial side splits on the flipped plane with its children swapped.
        bool flip = PlaneType(nx, ny, nz) < 3 && nx + ny + nz < 0f;
        byte[] plane = new byte[40];

        WritePlane(plane.AsSpan(0), flip ? -nx : nx, flip ? -ny : ny, flip ? -nz : nz, flip ? -distance : distance);
        WritePlane(plane.AsSpan(20), nx, ny, nz, distance);

        byte[] node = new byte[32];

        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(4), flip ? -2 : -1);
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(8), flip ? -1 : -2);

        byte[] leaves = new byte[64];

        BinaryPrimitives.WriteUInt16LittleEndian(leaves.AsSpan(32 + 26), 1);

        byte[] brushes = new byte[12];

        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(4), 1);
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(8), contents);

        byte[] side = new byte[8];

        BinaryPrimitives.WriteUInt16LittleEndian(side, 1);

        return BspLeafTree.FromCollisionLumps(node, plane, leaves, new byte[2], brushes, side);
    }

    /// <summary>One `dplane_t` with its `type` as vbsp writes it.</summary>
    private static void WritePlane(Span<byte> at, float nx, float ny, float nz, float distance)
    {
        BinaryPrimitives.WriteSingleLittleEndian(at, nx);
        BinaryPrimitives.WriteSingleLittleEndian(at[4..], ny);
        BinaryPrimitives.WriteSingleLittleEndian(at[8..], nz);
        BinaryPrimitives.WriteSingleLittleEndian(at[12..], distance);
        BinaryPrimitives.WriteInt32LittleEndian(at[16..], PlaneType(nx, ny, nz));
    }

    /// <summary>`dplane_t.type` as vbsp's `PlaneTypeForNormal` writes it.</summary>
    internal static int PlaneType(float nx, float ny, float nz)
    {
        if (MathF.Abs(nx) is 1f)
        {
            return 0;
        }

        if (MathF.Abs(ny) is 1f)
        {
            return 1;
        }

        if (MathF.Abs(nz) is 1f)
        {
            return 2;
        }

        float x = MathF.Abs(nx);
        float y = MathF.Abs(ny);

        if (x >= y && x >= MathF.Abs(nz))
        {
            return 3;
        }

        return y >= MathF.Abs(nz) ? 4 : 5;
    }
}

/// <summary>Which recorded usercmds prediction re-runs at a moment of playback (<c>CPrediction::PerformPrediction</c>).</summary>
public sealed class RecorderPredictionPendingTests
{
    [Test]
    public void Pending_AfterAPacket_IsEveryCommandPastItsAcknowledgement()
    {
        // prediction.cpp:1611-1679: from incoming_acknowledged + 1 to the last command made, in order.
        CommandBuffer ring = Ring(Recorded(100, 10), Recorded(101, 11), Recorded(102, 12));

        RecorderPrediction.Pending(ring, acknowledged: 10).Select(command => command.Sequence).ShouldBe([11, 12]);
    }

    [Test]
    public void Pending_WhenThePacketAcknowledgesEverything_IsEmpty() =>
        RecorderPrediction.Pending(Ring(Recorded(100, 10)), acknowledged: 10).ShouldBeEmpty();

    /// <summary>`GetUserCmd` answers NULL for a sequence the client does not hold, and the loop breaks (`prediction.cpp:1623-1628`).</summary>
    [Test]
    public void Pending_AMissingSequence_StopsBeforeIt()
    {
        CommandBuffer ring = Ring(Recorded(100, 11), Recorded(101, 12), Recorded(102, 14));

        RecorderPrediction.Pending(ring, acknowledged: 10).Select(command => command.Sequence).ShouldBe([11, 12]);
    }

    /// <summary>
    /// `GetUserCmd` answers NULL for a command whose decoded number is not its sequence (`in_main.cpp:1405`): one the
    /// writer left unnumbered decodes as 1 (`usercmd.cpp:211`), and the loop breaks before it.
    /// </summary>
    [Test]
    public void Pending_AnUnnumberedCommand_StopsBeforeIt()
    {
        RecordedUserCommand unnumbered = Recorded(101, 12);
        CommandBuffer ring = Ring(Recorded(100, 11), unnumbered with { Command = unnumbered.Command with { RawCommandNumber = null } }, Recorded(102, 13));

        RecorderPrediction.Pending(ring, acknowledged: 10).Select(command => command.Sequence).ShouldBe([11]);
    }

    private static CommandBuffer Ring(params RecordedUserCommand[] commands)
    {
        CommandBuffer ring = new();
        foreach (RecordedUserCommand command in commands)
        {
            ring.ReadUserCmd(command);
        }

        return ring;
    }

    /// <summary>
    /// `if ( current_command > outgoing_command ) break;` (`prediction.cpp:1617`): the ring holds 11 to 13, but the last
    /// command sent was 12, read last, so 13 is past it. The control: read in order, 13 is the last sent and all three run.
    /// </summary>
    /// <param name="last">The sequence read last, `lastoutgoingcommand`.</param>
    /// <param name="expected">The sequences run.</param>
    [TestCase(12, new[] { 11, 12 })]
    [TestCase(13, new[] { 11, 12, 13 })]
    public void Pending_PastTheOutgoingCommand_StopsThere(int last, int[] expected)
    {
        CommandBuffer ring = new();
        foreach (int sequence in new[] { 11, 12, 13 }.Where(sequence => sequence != last).Append(last))
        {
            ring.ReadUserCmd(Recorded(100, sequence));
        }

        RecorderPrediction.Pending(ring, acknowledged: 10).Select(command => command.Sequence).ShouldBe(expected);
    }

    /// <summary>
    /// `GetUserCmd` answers by slot and decoded number (`in_main.cpp:1401-1405`): a command read as 101 sits in 11's slot,
    /// and numbered 11 it is run as 11, `current_command` (`prediction.cpp:1614`), whatever sequence it was read as. The
    /// control: numbered 101, the loop stops before it.
    /// </summary>
    /// <param name="number">Its decoded number.</param>
    /// <param name="expected">The sequences run.</param>
    [TestCase(11, new[] { 11 })]
    [TestCase(101, new int[0])]
    public void Pending_TheRingsSlotNumberedAsAsked_IsRunAsTheCommandAsked(int number, int[] expected)
    {
        CommandBuffer ring = new();
        RecordedUserCommand read = Recorded(100, 11 + CommandBuffer.MultiplayerBackup);
        ring.ReadUserCmd(read with { Command = read.Command with { RawCommandNumber = number } });

        RecorderPrediction.Pending(ring, acknowledged: 10).Select(command => command.Sequence).ShouldBe(expected);
    }

    /// <summary>
    /// An acknowledgement of -1 asks for command 0 first, which the engine's never-written slot answers with its zeroed
    /// command (`in_main.cpp:1652`, `prediction.cpp:1623`), so it runs before 1. The control: acknowledged 0, only 1.
    /// </summary>
    /// <param name="acknowledged">The packet's acknowledgement.</param>
    /// <param name="expected">The sequences run.</param>
    [TestCase(-1, new[] { 0, 1 })]
    [TestCase(0, new[] { 1 })]
    public void Pending_AnAcknowledgementBeforeEveryCommand_RunsTheUnwrittenSlotsCommandZero(int acknowledged, int[] expected)
    {
        CommandBuffer ring = new();
        ring.ReadUserCmd(Recorded(100, 1));

        RecorderPrediction.Pending(ring, acknowledged).Select(command => command.Sequence).ShouldBe(expected);
    }

    /// <summary>
    /// `if ( i >= MULTIPLAYER_BACKUP ) break;` with `i` from 1 (`prediction.cpp:1620-1621`): the ring holds 11 to 100, a
    /// full ring, and 100 is the last sent, so only the backup stops the walk, at 99.
    /// </summary>
    [Test]
    public void Pending_AFullRingPastTheAcknowledgement_Is89Commands()
    {
        CommandBuffer ring = new();
        foreach (int sequence in Enumerable.Range(11, CommandBuffer.MultiplayerBackup))
        {
            ring.ReadUserCmd(Recorded(sequence, sequence));
        }

        RecorderPrediction.Pending(ring, acknowledged: 10).Select(command => command.Sequence).ShouldBe(Enumerable.Range(11, 89));
    }

    private static RecordedUserCommand Recorded(int tick, int sequence) =>
        new(tick, sequence, new UserCommand(sequence, tick, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0));
}
