using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Samples each speaker's packets write into the voice rings, with the native decoders, against what they frame.</summary>
/// <remarks>
/// Every heard packet goes through <see cref="VoiceChannels.Add"/> under the init in force when it arrived. "Framed" is the
/// packet's own sample count at its codec's rate (what the ring took before the engine's write loop was ported);
/// "written" is <see cref="VoiceChannels.SamplesWritten"/>'s rise across the packet, as the write counted it.
///
/// <code>
///   voice-written [demo]     — default z1800
/// </code>
/// </remarks>
public sealed class VoiceWrittenProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "voice-written";

    /// <inheritdoc/>
    public string Summary => "samples each speaker's voice writes into the rings, against what it frames: voice-written [demo]";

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
        using VoiceChannels channels = new();
        SortedDictionary<int, (int Packets, long Framed, long Written)> speakers = [];
        int init = -1;
        int dropped = 0;

        foreach (SceneVoice packet in heard.Voice)
        {
            if (packet.Init != init && packet.Init >= 0)
            {
                init = packet.Init;
                channels.Init(heard.VoiceInits[init]);
            }

            long before = channels.SamplesWritten;
            VoiceFraming framing = VoiceDecoding.Frame(VoiceRateProbe.CodecInForce(heard, init), packet.Body.Span);
            // Never freed between packets, so each speaker's carry runs on as it does on a channel; nothing drives the mixer,
            // so a channel is freed only by the next init. A packet given no channel (all five held, or no init in force)
            // is counted as unassigned.
            dropped += channels.Add(packet.Entity, packet.Proximity, packet.Body, scale: 1f).Channel < 0 ? 1 : 0;
            (int packets, long framed, long written) = speakers.GetValueOrDefault(packet.Entity);
            speakers[packet.Entity] = (packets + 1, framed + framing.Samples, written + channels.SamplesWritten - before);
        }

        string inits = string.Join(", ", heard.VoiceInits.Select(i => $"{i.Codec} {i.SampleRate?.ToString(CultureInfo.InvariantCulture) ?? "no rate"}"));
        output.WriteLine($"{Path.GetFileName(path)}: {heard.Voice.Count} voice packets, {dropped} unassigned (no channel free, or no init in force); inits {inits}; refusal {channels.Refusal ?? "none"}");

        foreach ((int entity, (int packets, long framed, long written)) in speakers)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  entity {entity}: {packets} packets, framed {framed}, written {written}"));
        }
    }
}
