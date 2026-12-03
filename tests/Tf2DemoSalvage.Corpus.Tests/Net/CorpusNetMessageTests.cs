using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Probe;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>
/// Runs the message reader over real packets, and reports how far into them it gets.
/// </summary>
/// <remarks>
/// Because messages carry no length prefix, "how far we get" is the honest measure of layer 2
/// progress — and it only goes up as message types are implemented. These tests assert the
/// floor rather than the ceiling, so they keep passing as coverage improves rather than
/// needing an edit every time.
/// </remarks>
public sealed class CorpusNetMessageTests
{
    private const int PacketsToSample = 200;


    [Test]
    public void NetTick_EveryDemo_RunsOnTheServerClockAtAConstantOffsetFromTheDemoClock()
    {
        // This began as "the two ticks are equal". They are not, and the difference is the
        // finding: the container's command header counts from the start of the recording,
        // while net_Tick carries the server's own absolute tick. The same reason a demo's
        // dem_signon commands sit at an implausible tick.
        //
        // Constancy is the stronger assertion anyway. Equality would only prove the two
        // agree; a fixed offset across hundreds of packets proves both decoders advance in
        // lockstep, and they are encoded completely differently - a 32-bit little-endian
        // field in the container versus 32 bits read from a bit stream at an arbitrary
        // offset. Any desynchronisation in either shows up immediately.
        foreach (string path in Corpus.Files())
        {
            ushort protocol = ProtocolOf(path);
            int typeBits = TypeBitsOf(path, protocol);
            List<int> offsets =
            [
                .. ReadPackets(path)
                    .Take(PacketsToSample)
                    .Select(packet => (packet, first: FirstMessage(packet, protocol, typeBits)))
                    .Where(pair => pair.first is NetTickMessage)
                    .Select(pair => ((NetTickMessage)pair.first!).Tick - pair.packet.Tick)
            ];

            offsets.ShouldNotBeEmpty($"{Path.GetFileName(path)}: no net_Tick found at all");

            // Not exactly constant. The band is small and does not grow, which is jitter
            // rather than desynchronisation - a bit-level misread would yield garbage 32-bit
            // values, not a wobble of a few ticks.
            //
            // **Measured across an unbroken stretch, not across the whole sample**, and the
            // difference is a real distinction rather than a tolerance. A recording can contain
            // gaps: the client stalls, records nothing for a while, and resumes. That moves the
            // offset permanently, because server time passed and demo time did not.
            //
            // A stall and a desynchronisation look identical if you only measure min-to-max, and
            // they are trivially separable if you look at the demo clock as well:
            //
            //   stall  - BOTH clocks gap. Consecutive packets sit seconds apart on the demo
            //            clock too, and the offset is rock stable either side of the step.
            //   desync - only the server tick misbehaves. The demo clock keeps advancing one to
            //            three ticks per packet while the decoded value goes wrong.
            //
            // So the sample is split at demo-clock gaps and each unbroken run is measured on its
            // own. Found the hard way: a pub demo recorded while this repo's own mutation suite
            // was saturating the machine froze the game for about 36 seconds mid-match, stepping
            // the offset by 3,500 ticks. The old assertion called that "the decoder lost the
            // stream". It had not - the same file decodes every entity snapshot it is offered.
            //
            // **A long host frame is the other legitimate step** (finding 106, 2026-10-29): a POV
            // stamp is wall time and the server simulates at most ~100 ms a frame, so a client at
            // ~17 fps — the 2007 scripted specimen — drifted 73 ticks in 200 packets with no stamp
            // gap. A packet whose own net_Tick reports such a frame AND whose stamp outran the server
            // starts a run too; the rule is NetTickRuns, shared with the specimen-triage probe.
            List<List<int>> runs = [[]];
            int previousTick = int.MinValue;
            int previousServerTick = int.MinValue;

            foreach ((DemoCommand packet, INetMessage? first) in Sampled(path, protocol, typeBits))
            {
                if (first is not NetTickMessage tick)
                {
                    continue;
                }

                if (previousTick != int.MinValue && NetTickRuns.Breaks(
                    packet.Tick - previousTick, tick.Tick - previousServerTick, tick.HostFrameTimeSeconds))
                {
                    runs.Add([]);
                }

                runs[^1].Add(tick.Tick - packet.Tick);
                previousTick = packet.Tick;
                previousServerTick = tick.Tick;
            }

            List<int> longest = runs.OrderByDescending(run => run.Count).First();
            int gaps = runs.Count - 1;
            int spread = longest.Count == 0 ? 0 : longest.Max() - longest.Min();

            TestContext.Out.WriteLine(
                $"{Path.GetFileName(path)}: tick offset {offsets.Min()}..{offsets.Max()} over " +
                $"{offsets.Count} packets; longest unbroken run {longest.Count} packets, " +
                $"spread {spread}, recording gaps {gaps}");

            // A garbage 32-bit read lands here whatever the gaps did. Server ticks are bounded by
            // how long a server has been up, so an offset in the millions is a misread and not a
            // recording that paused - no stall can manufacture one.
            offsets.Max(Math.Abs).ShouldBeLessThan(
                ImplausibleOffset,
                $"{Path.GetFileName(path)}: offset {offsets.Min()}..{offsets.Max()} is outside " +
                $"anything a server clock produces, so the field was misread");

            spread.ShouldBeLessThanOrEqualTo(
                64,
                $"{Path.GetFileName(path)}: within an unbroken run of {longest.Count} packets " +
                $"the server-to-demo offset still spreads {spread}. Gaps are excluded, so this " +
                $"is the decoder losing the stream rather than the recording pausing");

            // **A floor on the run, so splitting cannot pass the spread by itself.** A classifier
            // that broke at every packet would leave runs of one with a spread of zero. The
            // shortest longest-run is 61 packets across gcor and 47 across gcor plus lcor
            // (golden_cp_granary2.dem: spread 1, 11 recording gaps; 2026-10-29, this test's own output).
            longest.Count.ShouldBeGreaterThanOrEqualTo(
                ShortestLongestRun,
                $"{Path.GetFileName(path)}: the longest unbroken run is {longest.Count} packets, so " +
                $"the run splitting, not the decoder, decided the spread");
        }
    }

    /// <summary>
    /// A tenth of the 200-packet sample, under the 47 the shortest longest-run measured across gcor plus lcor
    /// (2026-10-29). A first floor of 50 sat inside 3 packets of that minimum and failed a healthy lcor demo (Fable's
    /// review of the swap branch); a splitter that breaks everywhere still leaves runs of 1 to 3, far under 20.
    /// </summary>
    private const int ShortestLongestRun = 20;

    /// <summary>Beyond any real server uptime, so only a misread reaches it.</summary>
    private const int ImplausibleOffset = 100_000_000;

    private static IEnumerable<(DemoCommand Packet, INetMessage? First)> Sampled(
        string path, ushort protocol, int typeBits) =>
        ReadPackets(path)
            .Take(PacketsToSample)
            .Select(packet => (packet, FirstMessage(packet, protocol, typeBits)));


    /// <summary>First decoded message of a packet, or <c>null</c> if none could be read.</summary>
    /// <remarks>
    /// The protocol is not optional. The message type field is five bits at protocol 15 and below
    /// and six above (RISKS B17), so decoding an old demo with the default state reads one bit too
    /// many and everything after it is noise.
    ///
    /// This silently passed for a long time. Reading six bits where five were written yields the
    /// SAME value whenever the sixth bit happens to be zero, which for the 2009 demo's first
    /// message it usually was - so the omission looked correct until a protocol-14 demo arrived
    /// and the coincidence stopped holding.
    ///
    /// **Nor is the protocol enough at 15**, which two builds wrote at two widths (B440). A packet
    /// read on its own cannot say which — only a demo's first packet carries the ServerInfo that
    /// decides it — so the width comes from <see cref="TypeBitsOf"/>, once per demo.
    /// </remarks>
    private static INetMessage? FirstMessage(DemoCommand packet, ushort networkProtocol, int typeBits)
    {
        NetDecodeState state = new() { NetworkProtocol = networkProtocol, MessageTypeBits = typeBits };
        IReadOnlyList<INetMessage> messages =
            NetMessageReader.Read(packet.Payload.Span, state).Messages;
        return messages.Count > 0 ? messages[0] : null;
    }

    /// <summary>The width the demo's first packet settles for every packet after it.</summary>
    private static int TypeBitsOf(string path, ushort networkProtocol)
    {
        byte[] bytes = File.ReadAllBytes(path);
        NetDecodeState state = new() { NetworkProtocol = networkProtocol };

        _ = NetMessageReader.Read(
            DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)).First().Payload.Span, state);

        return state.MessageTypeBits;
    }

    /// <summary>The demo's network protocol, from its header.</summary>
    private static ushort ProtocolOf(string path) => Corpus.ProtocolOf(path);

    private static DemoCommand[] ReadPackets(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return [.. DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes))
            .Where(c => c.Type == DemoCommandType.Packet)];
    }
}
