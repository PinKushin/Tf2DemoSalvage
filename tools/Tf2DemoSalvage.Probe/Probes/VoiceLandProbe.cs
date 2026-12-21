using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What a voice landing costs the frame thread: one jump's replay of the heard packets, with the native decoders.</summary>
/// <remarks>
/// <see cref="VoicePresenter"/>'s landing replays the played steps from the first packet the host holds to the tick,
/// decoding each. The whole-file column's host holds everything (<see cref="VoiceHeard"/>): an upper bound. The window
/// column's holds the viewer's HUD reach. Each jump is a fresh presenter, timed warm around one
/// <see cref="VoicePresenter.Update"/>, and reported with the packets and the replay time the presenter reports.
///
/// <code>
///   voice-land [demo] [jumps]     — default z1800, 10 jumps spread over the file
/// </code>
/// </remarks>
public sealed class VoiceLandProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "voice-land";

    /// <inheritdoc/>
    public string Summary => "the frame-thread cost of a voice landing (a jump's replay): voice-land [demo] [jumps]";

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

        int jumps = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 10;
        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(path), output);
        HudHeard heard = VoiceHeard.From(timeline);
        int first = timeline.FirstTick;
        int last = timeline.Frames[^1].Tick;
        int view = timeline.RecorderEntityIndex ?? 0;
        double worst = 0;

        output.WriteLine($"{Path.GetFileName(path)}: {heard.Voice.Count} voice packets, ticks {first}..{last}");

        int reach = WindowReach.HudTicks(new WindowSettings(), timeline.IntervalPerTick);
        double worstWindowed = 0;
        output.WriteLine($"  the viewer's host holds {reach} ticks (DemoHost's HUD reach)");

        for (int jump = 1; jump <= jumps; jump++)
        {
            int tick = first + (int)((long)(last - first) * jump / jumps);
            HudHeard windowed = VoiceHeard.From(timeline);
            windowed.Forget(tick - reach);

            // Timed warm, both: the first landing on a path pays its JIT, which no later jump does.
            _ = Land(heard, tick, timeline.IntervalPerTick, first, timeline.Protocol, view);
            (int replayed, double ms, double replay) = Land(heard, tick, timeline.IntervalPerTick, first, timeline.Protocol, view);
            _ = Land(windowed, tick, timeline.IntervalPerTick, first, timeline.Protocol, view);
            (int windowReplayed, double windowMs, double windowReplay) = Land(windowed, tick, timeline.IntervalPerTick, first, timeline.Protocol, view);
            worst = Math.Max(worst, ms);
            worstWindowed = Math.Max(worstWindowed, windowMs);

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  jump to {tick}: whole file {replayed} packets {ms:F2} ms (replay {replay:F2}); host's window {windowReplayed} packets {windowMs:F2} ms (replay {windowReplay:F2})"));
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"worst: whole file {worst:F2} ms; host's window {worstWindowed:F2} ms"));
    }

    /// <summary>One fresh presenter's landing: the packets its replay handed on and its replay's time, both as it reports them.</summary>
    private static (int Replayed, double Milliseconds, double Replay) Land(HudHeard heard, int tick, float interval, int first, int protocol, int view)
    {
        using VoicePresenter voice = new() { Interval = interval, FirstTick = first, OldClient = VoicePresenter.IsOldClientsDemo(protocol, heard.VoiceInits) };
        long start = Stopwatch.GetTimestamp();
        voice.Update(Quiet.Instance, tick, jumped: true, (0f, 0f, 0f), (0f, -1f, 0f), 0d, view, _ => null, heard);
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return (voice.LastLanding.Packets, ms, voice.LastLanding.Replay.TotalMilliseconds);
    }

    /// <summary>A sink that plays nothing, so only the landing is timed.</summary>
    private sealed class Quiet : IAudioSink
    {
        public static readonly Quiet Instance = new();

        public float MasterGain { get; set; } = 1f;

        public int Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel) => 1;

        public bool SetGain(int entity, int channel, float gain) => false;

        public bool SetVoiceGain(int voice, float gain) => false;

        public bool SetVoicePitch(int voice, float pitch) => false;

        public bool SetPitch(int entity, int channel, float pitch) => false;

        public void SilenceAll()
        {
            // Nothing plays, so there is nothing to silence.
        }

        public int Reclaim() => 0;

        public void Silence(int entity, int channel)
        {
            // Nothing plays, so there is nothing to silence.
        }

        public int Silence(int entity, int channel, SoundSample sample) => 0;
    }
}
