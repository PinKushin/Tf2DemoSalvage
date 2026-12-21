using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The period of a recorded tone, in decoded samples: the rate the engine fed the codec, read from pitch.</summary>
/// <remarks>
/// Every packet is decoded with the native decoder, one per speaker as a channel holds one, with no gain and no write.
/// The probe cuts each speaker's joined stream into 1024-sample windows and takes, per window, the lag of the
/// normalised autocorrelation's first peak within 90% of its highest, refined by a parabola. It prints the lags of the
/// windows scoring above 0.3 as a histogram in half-sample bins, and the windows' RMS. Check the RMS first: a fed tone
/// of amplitude 16383 has an RMS of 11585, and a window far below that carries no tone to measure. A tone of <c>f</c> Hz that the engine fed the codec
/// at <c>R</c> samples a second has a period of <c>R / f</c> samples, whatever the demo's timing. The era specimens
/// carry <c>tools/specimen/make-voice-wav.ps1</c>'s tone: 440 Hz and 660 Hz, alternating each half second.
///
/// <code>
///   voice-pitch [demo]     — default z1800
/// </code>
/// </remarks>
public sealed class VoicePitchProbe : IProbe
{
    private const double ShortestPeriod = 4;
    private const double LongestPeriod = 200;

    /// <inheritdoc/>
    public string Name => "voice-pitch";

    /// <inheritdoc/>
    public string Summary => "a recorded tone's period in decoded voice samples, by autocorrelation, with each window's RMS: voice-pitch [demo]";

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
        Dictionary<(int Entity, VoiceKind Kind), VoiceStreamDecoder> decoders = [];
        Dictionary<int, List<short>> streams = [];
        Dictionary<int, SortedSet<int>> rates = [];

        try
        {
            foreach (SceneVoice packet in heard.Voice)
            {
                string? codec = VoiceRateProbe.CodecInForce(heard, packet.Init);
                VoiceFraming framing = VoiceDecoding.Frame(codec, packet.Body.Span);

                if (framing.Kind == VoiceKind.None || framing.Samples <= 0)
                {
                    continue;
                }

                if (!decoders.TryGetValue((packet.Entity, framing.Kind), out VoiceStreamDecoder? decoder))
                {
                    decoder = new VoiceStreamDecoder(framing.Kind);
                    decoders[(packet.Entity, framing.Kind)] = decoder;
                }

                short[] pcm = new short[framing.Samples];
                decoder.Decode(packet.Body.Span, pcm);
                if (!rates.TryGetValue(packet.Entity, out SortedSet<int>? seen))
                {
                    seen = [];
                    rates[packet.Entity] = seen;
                }

                seen.Add(framing.SampleRate);

                if (!streams.TryGetValue(packet.Entity, out List<short>? stream))
                {
                    stream = [];
                    streams[packet.Entity] = stream;
                }

                stream.AddRange(pcm);
            }
        }
        finally
        {
            foreach (VoiceStreamDecoder decoder in decoders.Values)
            {
                decoder.Dispose();
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {heard.Voice.Count} packets"));

        foreach ((int entity, List<short> stream) in streams.OrderBy(pair => pair.Key))
        {
            short[] samples = [.. stream];
            List<(double Rms, double Lag, double Score)> windows = [];

            for (int start = 0; start + Window <= samples.Length; start += Window)
            {
                windows.Add(Pitch(samples.AsSpan(start, Window)));
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  entity {entity}: {samples.Length} samples, {windows.Count} windows of {Window}, codec rate {string.Join('/', rates[entity])}"));

            foreach (IGrouping<double, (double Rms, double Lag, double Score)> bin in windows
                .Where(w => w.Score > 0.3)
                .GroupBy(w => Math.Round(w.Lag * 2) / 2)
                .OrderByDescending(bin => bin.Count())
                .Take(6))
            {
                double median = bin.Select(w => w.Lag).Order().ElementAt(bin.Count() / 2);
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"    period {bin.Key,6:F1}: {bin.Count(),4} windows, median {median:F3}; as 440 Hz {median * 440:F0}/s, as 660 Hz {median * 660:F0}/s"));
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"    rms of windows: median {windows.Select(w => w.Rms).Order().ElementAtOrDefault(windows.Count / 2):F0}, max {windows.Select(w => w.Rms).DefaultIfEmpty().Max():F0}"));
        }
    }

    private const int Window = 1024;

    /// <summary>The window's RMS, and the lag of its normalised autocorrelation's peak, refined by a parabola.</summary>
    private static (double Rms, double Lag, double Score) Pitch(ReadOnlySpan<short> window)
    {
        double mean = 0;
        foreach (short sample in window)
        {
            mean += sample;
        }

        mean /= window.Length;
        double energy = 0;
        foreach (short sample in window)
        {
            energy += (sample - mean) * (sample - mean);
        }

        int longest = (int)LongestPeriod;
        double[] score = new double[longest + 2];

        for (int lag = (int)ShortestPeriod - 1; lag <= longest + 1; lag++)
        {
            double sum = 0;
            for (int i = 0; i + lag < window.Length; i++)
            {
                sum += (window[i] - mean) * (window[i + lag] - mean);
            }

            score[lag] = energy > 0 ? sum / energy * window.Length / (window.Length - lag) : 0;
        }

        // The first peak above most of the highest: the fundamental, not a multiple of it.
        double best = score.Skip((int)ShortestPeriod).Take(longest - (int)ShortestPeriod).Max();
        int at = (int)ShortestPeriod;
        while (at < longest && !(score[at] >= 0.9 * best && score[at] >= score[at - 1] && score[at] >= score[at + 1]))
        {
            at++;
        }

        double a = score[at - 1], b = score[at], c = score[at + 1];
        double offset = a - (2 * b) + c == 0 ? 0 : 0.5 * (a - c) / (a - (2 * b) + c);
        return (Math.Sqrt(energy / window.Length), at + offset, b);
    }
}
