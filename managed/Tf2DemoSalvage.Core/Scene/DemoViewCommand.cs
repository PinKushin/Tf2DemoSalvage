using System.IO;

using Tf2DemoSalvage.Core.Container;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One command as <c>CDemoPlayer</c>'s view half reads it (B56).</summary>
/// <param name="Type">A signon or packet, or the <c>dem_synctick</c> / <c>dem_stop</c> that ends a parse-ahead.</param>
/// <param name="Tick">The command's tick: for a <c>dem_packet</c>, the recording client's stamp (finding 106).</param>
/// <param name="View">A packet's <c>democmdinfo_t</c>; default for the two markers.</param>
/// <param name="ServerTick">
/// The last <c>net_Tick</c> inside a packet — the server's own tick for its snapshot — or null where it carries none.
/// Read by <c>demo_retimeview</c> only; the engine's reader never looks at it (D238).
/// </param>
/// <param name="Acknowledged">
/// The last of the recorder's commands the server had run for the packet (<see cref="RecordedUserCommand.Acknowledged"/>), which is what its
/// origin follows; null for none. Read by <c>demo_retimeview</c> only (B1401).
/// </param>
/// <param name="NewestInput">The place in <see cref="DemoPreRead.Inputs"/> of the last one recorded before it, -1 for none (B1401).</param>
internal readonly record struct DemoViewCommand(
    DemoCommandType Type, int Tick, RecordedView View, int? ServerTick = null, int? Acknowledged = null, int NewestInput = -1)
{
    /// <summary>Whether ReadPacket's default case reads it: a signon or a packet.</summary>
    public bool IsPacket => Type is DemoCommandType.Signon or DemoCommandType.Packet;
}

/// <summary>A <c>dem_usercmd</c> as the view's smoothing reads it (B1401).</summary>
/// <param name="Tick">The tick it was recorded at.</param>
/// <param name="Command">Its number (<see cref="RecordedUserCommand.Sequence"/>).</param>
/// <param name="Aim">Its <c>viewangles</c>.</param>
internal readonly record struct RecordedInput(int Tick, int Command, (float Pitch, float Yaw, float Roll) Aim)
{
    /// <summary>A usercmd command's, or null for one that does not read.</summary>
    /// <param name="command">A <see cref="DemoCommandType.UserCmd"/> command.</param>
    /// <returns>The input.</returns>
    public static RecordedInput? Of(DemoCommand command)
    {
        if (command.Prologue.Length < sizeof(int))
        {
            return null;
        }

        try
        {
            RecordedUserCommand read = RecordedUserCommand.From(command);
            (float Pitch, float Yaw, float Roll) aim = (read.Command.Pitch, read.Command.Yaw, read.Command.Roll);
            return float.IsFinite(aim.Pitch) && float.IsFinite(aim.Yaw) && float.IsFinite(aim.Roll) ? new RecordedInput(read.Tick, read.Sequence, aim) : null;
        }
        catch (InvalidDataException)
        {
            // A damaged one costs its own aim (D224); the host says so as it plays it.
            return null;
        }
    }
}
