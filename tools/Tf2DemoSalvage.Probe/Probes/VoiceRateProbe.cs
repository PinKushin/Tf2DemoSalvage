using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Samples per second of demo time in each continuous voice spurt: the rate the speaker's client captured at.</summary>
/// <remarks>
/// A client sends voice as it captures it. So a spurt's framed samples, divided by the demo time the spurt covers, give the
/// capture rate, whatever the codec calls its own rate. A spurt is one speaker's packets with no gap over
/// <see cref="GapSeconds"/>. Its time is <c>(last tick - first tick + one packet's span) × interval</c>, where one packet's
/// span is the spurt's median gap between packets. Spurts of fewer than <see cref="MinimumPackets"/> packets are skipped.
///
/// <code>
///   voice-rate [demo]     — default z1800
/// </code>
/// </remarks>
public sealed class VoiceRateProbe : IProbe
{
    private const float GapSeconds = 0.25f;
    private const int MinimumPackets = 5;

    /// <inheritdoc/>
    public string Name => "voice-rate";

    /// <inheritdoc/>
    public string Summary => "framed voice samples per second of demo time, per spurt and their mean: voice-rate [demo]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (DemoCorpus.Find(arguments.Count > 0 ? arguments[0] : "z1800", output) is not { } path)
        {
            output.WriteLine("demo not found");
            return;
        }

        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(path), output);
        HudHeard heard = VoiceHeard.From(timeline);
        float interval = timeline.IntervalPerTick;
        Dictionary<int, List<(int Tick, int Samples)>> open = [];
        List<(int Entity, List<(int Tick, int Samples)> Packets)> spurts = [];

        foreach (SceneVoice packet in heard.Voice)
        {
            string? codec = CodecInForce(heard, packet.Init);
            int samples = VoiceDecoding.Frame(codec, packet.Body.Span).Samples;

            if (open.TryGetValue(packet.Entity, out List<(int Tick, int Samples)>? run) && (packet.Tick - run[^1].Tick) * interval > GapSeconds)
            {
                spurts.Add((packet.Entity, run));
                run = null;
            }

            if (run is null)
            {
                run = [];
                open[packet.Entity] = run;
            }

            run.Add((packet.Tick, samples));
        }

        spurts.AddRange(open.Select(pair => (pair.Key, pair.Value)));

        string inits = string.Join(", ", heard.VoiceInits.Select(i => $"{i.Codec} {i.SampleRate?.ToString(CultureInfo.InvariantCulture) ?? "no rate"}"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)}: {heard.Voice.Count} packets; inits {inits}; interval {interval}"));

        List<double> rates = [];

        foreach ((int entity, List<(int Tick, int Samples)> packets) in spurts.Where(s => s.Packets.Count >= MinimumPackets).OrderBy(s => s.Packets[0].Tick))
        {
            int[] gaps = [.. packets.Zip(packets.Skip(1), (a, b) => b.Tick - a.Tick).Order()];
            int span = gaps[gaps.Length / 2];
            long samples = packets.Sum(p => (long)p.Samples);
            double seconds = (packets[^1].Tick - packets[0].Tick + span) * (double)interval;
            double rate = samples / seconds;
            rates.Add(rate);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  entity {entity}: ticks {packets[0].Tick}-{packets[^1].Tick}, {packets.Count} packets, {samples} samples, span {span} ticks, {seconds:F3} s, {rate:F0}/s"));
        }

        output.WriteLine(rates.Count == 0
            ? "  no spurt long enough"
            : string.Create(CultureInfo.InvariantCulture, $"  mean {rates.Average():F0}/s over {rates.Count} spurts, min {rates.Min():F0}, max {rates.Max():F0}"));
    }

    /// <summary>
    /// The codec of the init in force for a packet that arrived under init <paramref name="ordinal"/>: the last at or before
    /// it that `Voice_Init` took (<see cref="VoiceChannels.TakesEffect"/>), as <c>VoicePlan.From</c> reads it; null for none or a deinit,
    /// and for an ordinal outside the inits, which <c>VoicePlan.From</c> reads as under none.
    /// </summary>
    internal static string? CodecInForce(HudHeard heard, int ordinal)
    {
        if (ordinal < 0 || ordinal >= heard.VoiceInits.Count)
        {
            return null;
        }

        // Forward, as each init's effect depends on the client the one before it names (`VoiceChannels.After`).
        SceneVoiceInit? inForce = null;

        for (int at = 0; at <= ordinal; at++)
        {
            SceneVoiceInit init = heard.VoiceInits[at];

            if (VoiceChannels.TakesEffect(inForce, init.Codec))
            {
                inForce = VoiceChannels.After(init);
            }
        }

        return inForce?.Codec;
    }
}
