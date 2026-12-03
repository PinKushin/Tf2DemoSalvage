using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Text;

namespace Tf2DemoSalvage.Core.Tests.Text;

/// <summary>
/// Tests for the assembly form — the text a demo can be compiled back out of.
/// </summary>
/// <remarks>
/// The corpus round trip is the real check, but it can only fail on inputs the corpus contains.
/// These cover the grammar's edges: a server name with a space in it, a comment, a float whose
/// shortest decimal form is not its value. Each one is a way a text format loses something while
/// looking fine.
/// </remarks>
public sealed class DemoAssemblyTests
{
    private static DemoHeader Header(
        string server = "serveme.tf", float playbackTime = 1814.0249f) => new()
    {
        DemoProtocol = 3,
        NetworkProtocol = 24,
        ServerName = server,
        ClientName = "SourceTV Demo",
        MapName = "cp_process_final",
        GameDirectory = "tf",
        PlaybackTimeSeconds = playbackTime,
        PlaybackTicks = 120935,
        PlaybackFrames = 120913,
        SignonLengthBytes = 850953,
    };

    private static AssembledDemo RoundTrip(
        DemoHeader header, params DemoCommand[] commands)
    {
        StringWriter text = new() { NewLine = "\n" };
        DemoAssembly.Write(text, header, commands);

        using StringReader reader = new(text.ToString());
        return DemoAssembly.Parse(reader);
    }

    [Test]
    public void RoundTrip_AServerNameWithACarriageReturn_DoesNotSplitTheLine()
    {
        // **Player index 13 broke the round trip on a real demo, and this is the smallest form of
        // it.** TF2's `teamplay_point_captured` carries `cappers` as a string of raw player-index
        // BYTES, so a capture by the player in slot 13 puts 0x0D inside a string. The writer
        // escaped `\n` and not `\r`; TextReader.ReadLine treats a bare carriage return as a line
        // break, so the line split in two and the dangling `"` assembled to a single empty token —
        // "Unknown message ''", against a file of three million lines.
        //
        // **It has to be tested HERE rather than in MessageAssemblyTests**, and that is the
        // instrument lesson. The message-level round trip hands lines to the parser directly and
        // never forms a stream, so it cannot split one: the same two assertions passed there
        // against the broken writer. Only a test that writes to a TextWriter and reads back
        // through a TextReader can see it.
        //
        // Of the ten corpus demos, nine round-trip byte-identical over their whole length and
        // z1800 is the only one where somebody in slot 13 capped a point.
        DemoHeader header = Header(server: "slot\rthirteen");

        RoundTrip(header).Header.ServerName.ShouldBe("slot\rthirteen");
    }

    [Test]
    public void DemoAssembly_ANewlineAndACarriageReturn_AreNotConfused()
    {
        // **The control on the fix.** Mapping `\r` onto the same escape as `\n` would satisfy the
        // test above and silently rewrite every string containing either — a repair that looks
        // like it worked, which is the failure mode this project keeps finding.
        //
        // One string carrying both, so a swap cannot pass.
        DemoHeader parsed = RoundTrip(Header(server: "line\nreturn\rend")).Header;

        parsed.ServerName.ShouldBe("line\nreturn\rend");
        parsed.ServerName.IndexOf('\n', StringComparison.Ordinal).ShouldBe(4);
        parsed.ServerName.IndexOf('\r', StringComparison.Ordinal).ShouldBe(11);
    }

    [Test]
    public void RoundTrip_AServerNameWithSpaces_SurvivesTheRoundTrip()
    {
        // Unquoted, the parser would take "Uncle" as the value and drop the rest. Real server
        // names look like this far more often than they look like a hostname.
        DemoHeader header = Header(server: "Uncle Dane's Dispenser Emporium");

        RoundTrip(header).Header.ServerName.ShouldBe("Uncle Dane's Dispenser Emporium");
    }

    [Test]
    public void RoundTrip_APlaybackTimeThatIsNotExactInDecimal_SurvivesExactly()
    {
        // 1814.0249 has no exact float representation, so a writer rounding to a few places
        // produces a different float and a header byte that does not match. Compared as bits
        // because that is the question - not whether the times are close.
        DemoHeader parsed = RoundTrip(Header()).Header;

        BitConverter.SingleToInt32Bits(parsed.PlaybackTimeSeconds)
            .ShouldBe(BitConverter.SingleToInt32Bits(1814.0249f));
    }

    [Test]
    public void RoundTrip_PayloadAndPrologue_ComeBackAsTheSameBytes()
    {
        byte[] prologue = [0xDE, 0xAD, 0xBE, 0xEF];
        byte[] payload = [0x01, 0x02, 0x03, 0xFF, 0x00, 0x7F];

        IReadOnlyList<DemoCommand> commands = RoundTrip(
            Header(),
            new DemoCommand(DemoCommandType.Packet, 42, payload, prologue)).Commands;

        DemoCommand command = commands.ShouldHaveSingleItem();
        command.Type.ShouldBe(DemoCommandType.Packet);
        command.Tick.ShouldBe(42);
        command.Prologue.ToArray().ShouldBe(prologue);
        command.Payload.ToArray().ShouldBe(payload);
    }

    [Test]
    public void RoundTrip_ACommandWithNoPayload_StaysThatWayRatherThanGainingAnEmptyOne()
    {
        // dem_synctick carries nothing at all, and it is not length-prefixed either - a writer
        // that gave it a zero-length payload would insert four bytes into the demo.
        IReadOnlyList<DemoCommand> commands = RoundTrip(
            Header(), new DemoCommand(DemoCommandType.SyncTick, 7, default)).Commands;

        DemoCommand command = commands.ShouldHaveSingleItem();
        command.Payload.IsEmpty.ShouldBeTrue();
        command.Prologue.IsEmpty.ShouldBeTrue();
    }

    [Test]
    public void Read_CommentsAndBlankLines_AreIgnored()
    {
        const string source = """
            # a demo, annotated
            demo
              demoprotocol 3      # the container version

              networkprotocol 24
              server "local"
              client "c"
              map "m"
              gamedir "tf"
              playbacktime 1
              playbackticks 2
              playbackframes 3
              signonlength 4
            end

            consolecmd 9 data 00FF   # not a packet, so its payload stays whole
            """;

        using StringReader reader = new(source);
        (DemoHeader header, IReadOnlyList<DemoCommand> commands) = DemoAssembly.Parse(reader);

        header.NetworkProtocol.ShouldBe(24);
        commands.ShouldHaveSingleItem().Payload.ToArray().ShouldBe(new byte[] { 0x00, 0xFF });
    }

    [Test]
    public void Read_APacketBlock_AssemblesItsMessageLinesBackIntoThePayload()
    {
        // Packets are the one command whose payload is expanded rather than hex, so this is the
        // grammar's only nested shape. net_nop is six bits and net_tick sixty-five, so the block
        // does not land on a byte boundary - the trailing raw line is what makes the payload a
        // whole number of bytes, and inventing padding instead would change the demo.
        const string source = """
            demo
              demoprotocol 3
              networkprotocol 24
              server "s"
              client "c"
              map "m"
              gamedir "tf"
              playbacktime 1
              playbackticks 2
              playbackframes 3
              signonlength 4
            end
            packet 9 view AABB
              net_nop
              net_tick 1234 7 8
              raw 5 00
            end
            """;

        using StringReader reader = new(source);
        DemoCommand command = DemoAssembly.Parse(reader).Commands.ShouldHaveSingleItem();

        command.Prologue.ToArray().ShouldBe(new byte[] { 0xAA, 0xBB });
        // 6 (net_nop is a type field and nothing else) + 70 (net_tick: type, tick,
        // and two 16-bit counters) + 5 = 81 bits, which is 11 bytes.
        command.Payload.Length.ShouldBe(11);

        // The proof is that it reads back as what was written, through the ordinary reader.
        NetMessageReadResult result = NetMessageReader.Read(
            command.Payload.Span, new NetDecodeState { NetworkProtocol = 24 });

        result.Messages[0].ShouldBeOfType<NetEmptyMessage>();
        NetTickMessage tick = result.Messages[1].ShouldBeOfType<NetTickMessage>();
        tick.Tick.ShouldBe(1234);
        tick.HostFrameTimeRaw.ShouldBe((ushort)7);
    }

    [Test]
    public void Read_AnUnclosedPacketBlock_IsRefused()
    {
        // Silently accepting it would compile a demo whose last packet is short by however many
        // messages the file was truncated after - a file that plays and is wrong.
        const string source = """
            demo
              demoprotocol 3
              networkprotocol 24
              server "s"
              client "c"
              map "m"
              gamedir "tf"
              playbacktime 1
              playbackticks 2
              playbackframes 3
              signonlength 4
            end
            packet 9
              net_nop
            """;

        using StringReader reader = new(source);

        Should.Throw<InvalidDataException>(() => DemoAssembly.Parse(reader));
    }

    [Test]
    public void RoundTrip_AHashInsideAQuotedName_IsNotAComment()
    {
        // The control for the test above. Stripping comments without minding quotes would turn
        // this server into "clan", silently, and only for servers whose names contain a hash.
        DemoHeader header = Header(server: "clan #1 pug server");

        RoundTrip(header).Header.ServerName.ShouldBe("clan #1 pug server");
    }

    [Test]
    public void Read_TextWithNoHeaderBlock_IsRefused()
    {
        using StringReader reader = new("packet 1 data 00\n");

        Should.Throw<InvalidDataException>(() => DemoAssembly.Parse(reader));
    }

    [Test]
    public void Read_AnUnknownCommandKeyword_IsRefusedRatherThanSkipped()
    {
        // Skipping it would compile a demo missing a command, which is a file that plays wrongly
        // rather than one that fails to build.
        using StringReader reader = new(
            "demo\n  demoprotocol 3\n  networkprotocol 24\n  server \"s\"\n  client \"c\"\n" +
            "  map \"m\"\n  gamedir \"tf\"\n  playbacktime 1\n  playbackticks 2\n" +
            "  playbackframes 3\n  signonlength 4\nend\nteleport 5 data 00\n");

        Should.Throw<InvalidDataException>(() => DemoAssembly.Parse(reader));
    }
}
