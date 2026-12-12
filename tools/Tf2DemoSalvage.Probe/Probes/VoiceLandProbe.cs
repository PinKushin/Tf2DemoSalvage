using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What a voice landing costs the frame thread: one jump's replay of the heard packets, with the native decoders.</summary>
/// <remarks>
/// <see cref="VoicePresenter"/>'s landing replays every heard packet from the first the host holds to the tick, decoding
/// each. The host here holds the whole file (<see cref="VoiceHeard"/>), so the jump to a tick replays everything before
/// it: an upper bound on what the viewer's pruned host replays. Each jump is a fresh presenter, timed around one
/// <see cref="VoicePresenter.Update"/>, and reported with the packets it replayed.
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
        int first = timeline.Frames[0].Tick;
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
            (int replayed, double ms, double settle) = Land(heard, tick, timeline.IntervalPerTick, view);
            HudHeard windowed = VoiceHeard.From(timeline);
            windowed.Forget(tick - reach);
            _ = Land(windowed, tick, timeline.IntervalPerTick, view);

            // Timed warm: the first landing on a path pays its JIT, which no later jump does.
            (int windowReplayed, double windowMs, double windowSettle) = Land(windowed, tick, timeline.IntervalPerTick, view);
            worst = Math.Max(worst, ms);
            worstWindowed = Math.Max(worstWindowed, windowMs);

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  jump to {tick}: whole file {replayed} packets {ms:F2} ms (settle {settle:F2}); host's window {windowReplayed} packets {windowMs:F2} ms (settle {windowSettle:F2})"));
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"worst: whole file {worst:F2} ms; host's window {worstWindowed:F2} ms"));
    }

    private static (int Replayed, double Milliseconds, double Settle) Land(HudHeard heard, int tick, float interval, int view)
    {
        int replayed = 0;
        foreach (SceneVoice packet in heard.Voice)
        {
            replayed += packet.Tick <= tick ? 1 : 0;
        }

        using VoicePresenter voice = new() { Interval = interval };
        long start = Stopwatch.GetTimestamp();
        voice.Update(Quiet.Instance, tick, jumped: true, (0f, 0f, 0f), (0f, -1f, 0f), 0d, view, _ => null, heard);
        return (replayed, Stopwatch.GetElapsedTime(start).TotalMilliseconds, voice.LastSettle.TotalMilliseconds);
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
