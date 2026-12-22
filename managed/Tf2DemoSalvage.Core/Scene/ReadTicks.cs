using Tf2DemoSalvage.Core.Container;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The playback tick each command is read on, as `CDemoPlayer::ReadPacket` decides it: the one rule the entity table, the
/// clock, the convar history and the pre-read share (B880 review 12, item 1; D283 group G step 3a).
/// </summary>
internal sealed class ReadTicks
{
    /// <summary>The demo tick of the last packet read, <see cref="int.MinValue"/> before one (B843 review 6, Fable).</summary>
    public int LastPacketTick { get; private set; } = int.MinValue;

    /// <summary>
    /// Whether a full <c>PacketEntities</c> has been read: the engine's signon state 6 (FULL), after which a packet is
    /// held until its own tick (<see cref="ReadAt"/>).
    /// </summary>
    public bool SignonFull { get; private set; }

    /// <summary>Whether the packet being read was read before signon state 6, so on playback frame 0 (<see cref="ReadAt"/>).</summary>
    private bool _packetOnFirstFrame = true;

    /// <summary>A packet starts: its first-frame latch is set before its messages, and never again mid-packet.</summary>
    /// <param name="demoTick">Its tick.</param>
    public void NotePacket(int demoTick)
    {
        _packetOnFirstFrame = !SignonFull;
        LastPacketTick = demoTick;
    }

    /// <summary>A full <c>PacketEntities</c> read: signon state 6 (<c>0x18006ac80</c>: <c>if ( state == 5 ) SetSignonState( 6, … )</c>).</summary>
    public void NoteFullSnapshot() => SignonFull = true;

    /// <summary>
    /// The demo tick a command's messages apply at: a packet's own; a signon's before every packet
    /// (<see cref="int.MinValue"/>), or the tick after the last packet read.
    /// </summary>
    /// <param name="type">The command carrying the messages.</param>
    /// <param name="demoTick">Its block tick.</param>
    /// <returns>The tick.</returns>
    /// <remarks>
    /// A signon's block tick is the server's when recording began, not a playback tick (<c>z1800</c>: 70,718 against a
    /// first packet at 6; <c>tf2-2008-build3420-spec-pov-cp_granary</c>: 3,822 against packets from 0), and the signon
    /// applies before any packet (B843 review 4). A signon after a packet (none is known) is taken to apply when read,
    /// after that packet (<em>interpolated</em>: the demo player's command loop is closed). One rule for the clock and
    /// the convar history (B880 review 12, item 1).
    ///
    /// **The first packet is read at playback start, demo tick 0** (B880 review 12b, item 4). `CDemoPlayer::ReadPacket`
    /// (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1800741e0</c>) holds a command back while its tick is past the
    /// playback tick only once the signon state is 6 (FULL); `dem_synctick` sets the start tick, so the playback tick is 0
    /// on that frame; and the state reaches FULL only on the first full packet entities
    /// (<c>0x18006ac80</c>: <c>if ( state == 5 ) SetSignonState( 6, … )</c>). So every command through the packet carrying
    /// the first full <c>PacketEntities</c> is read on frame 0 (B880 review 13b, item 4), a packet that carries none or
    /// only a delta leaving the state at 5; and a later packet at that packet's own demo tick is held until its tick.
    /// <em>Measured</em> (B880 review 12c, item 3, `tick-offset`'s "first entities" line): on <c>z1800</c> (demo 6, 545
    /// entries), both 2008 granaries (POV demo 0, 227; SourceTV demo 4, 399), the live SourceTV granary (demo 4, 348),
    /// <c>rgl-pug-2026-08-10-pov</c> (demo 0, 214) and <c>tf2-2026-pub-pov-clean</c> (demo 0, 650) the first
    /// <c>PacketEntities</c> read is full (no delta-from) and sits in the first packet, beside its <c>net_Tick</c>.
    /// </remarks>
    public int ReadAt(DemoCommandType type, int demoTick)
    {
        if (type != DemoCommandType.Signon)
        {
            bool onFirstFrame = type == DemoCommandType.Packet ? _packetOnFirstFrame : !SignonFull;
            return onFirstFrame ? System.Math.Min(demoTick, 0) : demoTick;
        }

        return LastPacketTick == int.MinValue ? int.MinValue : LastPacketTick + 1;
    }

    /// <summary>
    /// The tick a command's records are stamped with: a signon keeps its block tick, anything else the tick it is read on
    /// (<see cref="ReadAt"/>). The convar history and the clock place a signon by <see cref="ReadAt"/> instead.
    /// </summary>
    /// <param name="type">The command.</param>
    /// <param name="demoTick">Its block tick.</param>
    /// <returns>The stamp.</returns>
    public int StampAt(DemoCommandType type, int demoTick) => type == DemoCommandType.Signon ? demoTick : ReadAt(type, demoTick);
}
