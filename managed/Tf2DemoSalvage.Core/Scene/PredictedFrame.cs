using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One usercmd <c>CPrediction::RunSimulation</c> ran on the local player (<c>prediction.cpp:1195-1282</c>).</summary>
/// <param name="TickBase">
/// His <c>m_nTickBase</c> as the command ran, before it advanced (B949): carried as the integer the engine keeps, because
/// the acknowledgement compares it exactly (<c>c_baseplayer.cpp:403</c>) and a float time cannot hold a large one.
/// </param>
/// <param name="Origin">His <c>m_vecOrigin</c> after the command, which <c>OnLatchInterpolatedVariables</c> latches (<c>:1276</c>).</param>
/// <param name="Sequence">
/// The command's number, which a later packet's <c>command_ack</c> names when its state includes it; null where unknown, which
/// no packet checks (B862).
/// </param>
/// <param name="Velocity">His <c>m_vecVelocity</c> after the command, checked against that packet's (B862).</param>
/// <param name="Command">The usercmd itself, whose buttons and weapon selection <c>RunCommand</c> reads (B862); null where unknown.</param>
/// <param name="Paused">
/// <c>m_bEnginePaused</c> as it ran (B949): its <c>gpGlobals-&gt;frametime</c> was 0 (<c>prediction.cpp:895</c>), so his tick
/// base did not advance past it (<c>:975-978</c>).
/// </param>
/// <param name="CurTime">
/// A curtime stated apart from <paramref name="TickBase"/>, for a test whose times no whole tick reaches; null, the tick
/// base's, everywhere in production. The engine has no such state (<c>prediction.cpp:894</c>, <c>:1635</c>).
/// </param>
public readonly record struct PredictedCommand(
    int TickBase,
    (float X, float Y, float Z) Origin,
    int? Sequence = null,
    (float X, float Y, float Z) Velocity = default,
    Tf2DemoSalvage.Core.Container.UserCommand? Command = null,
    bool Paused = false,
    float? CurTime = null)
{
    /// <summary>
    /// <c>gpGlobals-&gt;curtime</c> as the command ran, <c>m_nTickBase · TICK_INTERVAL</c> (<c>prediction.cpp:894</c>,
    /// <c>:1635</c>): the time <c>GetLastChangeTime</c> gives a predictable (<c>c_baseentity.cpp:5966-5968</c>), so the time
    /// its latch is noted at. <see cref="CurTime"/> where a test states one.
    /// </summary>
    /// <param name="intervalPerTick">The tick interval.</param>
    /// <returns>The time.</returns>
    public float ChangeTime(float intervalPerTick) => CurTime ?? TickBase * intervalPerTick;

    /// <summary>His tick base after it: <c>m_nTickBase++</c> only <c>if ( gpGlobals-&gt;frametime &gt; 0 )</c> (<c>:975-978</c>).</summary>
    public int TickBaseAfter => TickBase + (Paused ? 0 : 1);

    /// <summary>
    /// The landing its movement made, or the jump (B1203), at <see cref="Origin"/>: `PlayerRoughLandingEffects`' `PlayStepSound` volume and the
    /// ground's surfaceprop name, `m_pSurfaceData` (`gamemovement.cpp:3996`); null for none. The host sounds it only the
    /// first time the command is predicted (<see cref="ClientEntityList.Landings"/>).
    /// </summary>
    public (float Volume, string? Surface)? Landing { get; init; }

    /// <summary>
    /// Whether its move left him on the ground: `SetGroundEntity` from `CategorizePosition` (`gamemovement.cpp`), into
    /// the predicted `m_hGroundEntity` (`c_baseplayer.cpp:405`). Null where a test states no move, which leaves it.
    /// </summary>
    public bool? OnGround { get; init; }

    /// <summary>
    /// `GetViewOffset().z` as its move left it, ducking included: his `Weapon_ShootPosition` is this above <see cref="Origin"/> (B945), and
    /// his eyes, once interpolated (B1106). Null where a test states none.
    /// </summary>
    public float? EyeHeight { get; init; }

    /// <summary>
    /// The roll its landing set the punch angle to, `m_flFallVelocity * 0.013` (`PlayerRoughLandingEffects`,
    /// `gamemovement.cpp:4001`); null for no <see cref="Landing"/>.
    /// </summary>
    public float? LandingPunchRoll { get; init; }

    /// <summary>His conditions as its move left them, of which it takes one (`tf_gamemovement.cpp`'s lost footing); null where a test states none.</summary>
    public PlayerConditions? Conditions { get; init; }

    /// <summary>`m_Shared.m_bJumping` as its move left it, set by a jump and cleared by the ground and by water; null where a test states none.</summary>
    public bool? Jumping { get; init; }

    /// <summary>
    /// The yaw its `TauntMove` gave `SetTauntYaw` (`tf_gamemovement.cpp:641`, `:742`); null for a command neither in a kart nor in
    /// a taunt that moves.
    /// </summary>
    public float? TauntYaw { get; init; }

    /// <summary>`m_flCurrentTauntMoveSpeed` as its move left it, which the next command's `SharedThink` reads (B1097); null where a test states no move.</summary>
    public float? TauntMoveSpeed { get; init; }

    /// <summary>The scripts its move of a kart played, in order (`tf_gamemovement.cpp:1271`, `:2017`, `:2022`, `:2943`; B1097); null for none.</summary>
    public IReadOnlyList<string>? KartSounds { get; init; }

    /// <summary>Where sparks fly from its kart against a wall (`:2018`): a unit toward it from where he stood before the move; null for none.</summary>
    public System.Numerics.Vector3? KartImpact { get; init; }

    /// <summary>What its `VehicleMove` gave `Vehicle_LeanAccel` (`tf_gamemovement.cpp:865-867`); null out of a kart.</summary>
    public float? VehicleLeanAccel { get; init; }
}

/// <summary>What the local player is once a command's weapons have run after its move (<see cref="ClientEntityList.LocalAfter"/>).</summary>
/// <param name="Origin">`m_vecOrigin`.</param>
/// <param name="Velocity">`m_vecVelocity`.</param>
/// <param name="OnGround">Whether `m_hGroundEntity` holds one.</param>
/// <param name="Conditions">`m_Shared`'s conditions.</param>
/// <param name="Stunned">`GetActiveStunInfo() != NULL`: `m_iStunIndex` at zero or above.</param>
public readonly record struct PredictedAfter(
    (float X, float Y, float Z) Origin, (float X, float Y, float Z) Velocity, bool OnGround, PlayerConditions Conditions, bool Stunned);

/// <summary>What <c>CPrediction::Update</c> left on the local player in one frame (D205, B862).</summary>
/// <param name="Commands">
/// The commands it ran, oldest first, in production each made as the loop comes to it (<see cref="PredictedMoves"/>); empty when every
/// command read is already acknowledged. Each carries what it left —
/// his origin, velocity and, from its time, his tick base after it — so the loop reads the command it ran and nothing
/// describes a command it did not (B862 review, round 4).
/// </param>
/// <param name="Outstanding">
/// <c>outgoing_command − incoming_acknowledged</c>, which <c>ComputeFirstCommandToExecute</c>'s <c>skipahead</c> is counted
/// from (<c>prediction.cpp:1448-1450</c>): more than <paramref name="Commands"/> where the loop stops early, at
/// <c>MULTIPLAYER_BACKUP</c> or a command the ring lacks (<c>:1620-1628</c>).
/// </param>
public sealed record PredictedFrame(IReadOnlyList<PredictedCommand> Commands, int Outstanding)
{
    /// <summary>A frame whose loop reached every outstanding command.</summary>
    public PredictedFrame(IReadOnlyList<PredictedCommand> commands)
        : this(commands, CountOf(commands))
    {
    }

    private static int CountOf(IReadOnlyList<PredictedCommand> commands)
    {
        System.ArgumentNullException.ThrowIfNull(commands);
        return commands.Count;
    }
}
