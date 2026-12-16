using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One usercmd <c>CPrediction::RunSimulation</c> ran on the local player (<c>prediction.cpp:1195-1282</c>).</summary>
/// <param name="ChangeTime">
/// <c>gpGlobals-&gt;curtime</c> as the command ran: <c>m_nTickBase · TICK_INTERVAL</c> before it (<c>:1635</c>), the time
/// <c>GetLastChangeTime</c> gives a predictable (<c>c_baseentity.cpp:5966-5968</c>) and so the time its latch is noted at.
/// </param>
/// <param name="Origin">His <c>m_vecOrigin</c> after the command, which <c>OnLatchInterpolatedVariables</c> latches (<c>:1276</c>).</param>
/// <param name="Sequence">
/// The command's number, which a later packet's <c>command_ack</c> names when its state includes it; null where unknown, which
/// no packet checks (B862).
/// </param>
/// <param name="Velocity">His <c>m_vecVelocity</c> after the command, checked against that packet's (B862).</param>
/// <param name="Command">The usercmd itself, whose buttons and weapon selection <c>RunCommand</c> reads (B862); null where unknown.</param>
public readonly record struct PredictedCommand(
    float ChangeTime,
    (float X, float Y, float Z) Origin,
    int? Sequence = null,
    (float X, float Y, float Z) Velocity = default,
    Tf2DemoSalvage.Core.Container.UserCommand? Command = null);

/// <summary>What <c>CPrediction::Update</c> left on the local player in one frame (D205, B862).</summary>
/// <param name="Commands">The commands it ran, oldest first; empty when every command read is already acknowledged.</param>
/// <param name="FinalPredictedTime">
/// <c>GetFinalPredictedTime()</c>: <c>m_nFinalPredictedTick · TICK_INTERVAL</c>, his tick base after the last command
/// (<c>prediction.cpp:1650-1653</c>, <c>c_baseplayer.cpp:2636-2639</c>). Read only when the loop runs the outgoing command,
/// the <paramref name="Outstanding"/>th.
/// </param>
/// <param name="Velocity">His <c>m_vecVelocity</c> after the last command (<c>CPrediction::FinishMove</c>).</param>
/// <param name="Outstanding">
/// <c>outgoing_command − incoming_acknowledged</c>, which <c>ComputeFirstCommandToExecute</c>'s <c>skipahead</c> is counted
/// from (<c>prediction.cpp:1448-1450</c>): more than <paramref name="Commands"/> where the loop stops early, at
/// <c>MULTIPLAYER_BACKUP</c> or a command the ring lacks (<c>:1620-1628</c>).
/// </param>
public sealed record PredictedFrame(
    IReadOnlyList<PredictedCommand> Commands, float FinalPredictedTime, (float X, float Y, float Z) Velocity, int Outstanding)
{
    /// <summary>A frame whose loop reached every outstanding command.</summary>
    public PredictedFrame(IReadOnlyList<PredictedCommand> commands, float finalPredictedTime, (float X, float Y, float Z) velocity)
        : this(commands, finalPredictedTime, velocity, CountOf(commands))
    {
    }

    private static int CountOf(IReadOnlyList<PredictedCommand> commands)
    {
        System.ArgumentNullException.ThrowIfNull(commands);
        return commands.Count;
    }
}
