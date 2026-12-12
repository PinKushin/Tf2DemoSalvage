using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>How many `CHAN_STATIC` sounds a demo starts, one-shots against loops, and what a skip from its start would hand 64 static channels (B550).</summary>
/// <remarks>
/// A skip dispatches only static sounds and stops (`CL_DispatchSound`, engine.dll FUN_18008caf0), and `S_StartStaticSound` has 64
/// channels. This asks whether a skip to the end from the start could fill them. The control is the count of waves read at all:
/// none read means the install was not found, not that the demo has no sound.
/// </remarks>
public sealed class StaticSoundsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "static-sounds";

    /// <inheritdoc/>
    public string Summary => "a demo's CHAN_STATIC starts, one-shots and loops, and the loops still live at its end: static-sounds <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game)
        {
            output.WriteLine("usage: static-sounds <demo>, with TF2 installed");
            return;
        }

        List<SceneSound> sounds = Heard(arguments[0], game, output, out int ticks);
        Dictionary<string, SoundSample?> read = new(StringComparer.OrdinalIgnoreCase);
        HashSet<(int Entity, string Name)> live = [];
        int oneShots = 0;
        int loops = 0;
        int stops = 0;
        int unread = 0;
        double oneShotSeconds = 0d;

        foreach (SceneSound sound in sounds.Where(static sound => sound.Channel == SoundScript.StaticChannel))
        {
            if (sound.IsStop)
            {
                stops++;
                live.Remove((sound.EntityIndex, sound.Name));
                continue;
            }

            if (!read.TryGetValue(sound.Name, out SoundSample? sample))
            {
                sample = SoundFile.Open("sound/" + SoundName.Parse(sound.Name).Path, archives.Read) is { } file &&
                    SoundSampleReader.Read(file.Bytes) is { Sample: { } decoded }
                    ? decoded
                    : null;
                read[sound.Name] = sample;
            }

            if (sample is not { } opened)
            {
                unread++;
                continue;
            }

            if (opened.Loops)
            {
                loops++;
                live.Add((sound.EntityIndex, sound.Name));
            }
            else
            {
                oneShots++;
                oneShotSeconds += opened.FrameCount / (double)opened.SampleRate;
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(arguments[0])}: {sounds.Count} sounds heard over {ticks} landed ticks; static: {oneShots} one-shots ({oneShotSeconds:0.0} s of sound), " +
            $"{loops} loop starts, {stops} stops, {unread} unread; {live.Count} loops live at the end; waves read {read.Values.Count(static s => s is not null)} of {read.Count}"));
    }

    /// <summary>
    /// Every sound the demo player's host heard (D283 group C, <see cref="HudHeard.Sounds"/>), played one tick a frame, taken
    /// as the sound presenter takes a played frame's: the span (last tick taken, tick now played], <see cref="HudHeard.SoundSpan"/>.
    /// Every frame is taken, the last one included, where the demo stops without the tick moving.
    /// </summary>
    /// <remarks>
    /// **The control is the host's own count of sounds added** (<see cref="HudHeard.SoundsAdded"/>), carried rather than
    /// recounted: a take that misses any — a late signon sound placed at a tick already taken or forgotten, a sound appended
    /// out of tick order below the span, one read on the stopping frame at a tick already taken — leaves the total short,
    /// and the probe exits 1. A frame whose span the host already forgot (`CoveredAfter` past the last tick taken) is counted.
    /// </remarks>
    private static List<SceneSound> Heard(string path, GameContent game, TextWriter output, out int ticks)
    {
        List<SceneSound> heard = [];
        ticks = 0;
        int after = int.MinValue;
        long added = 0;
        int forgotten = 0;

        foreach ((DemoHost host, TimelineFrame _, bool landed) in HostTicks.Frames(path, game))
        {
            ticks += landed ? 1 : 0;
            HudHeard held = host.HudHeard;
            // The first take has taken nothing before it, so a prune already made is no span lost; the count catches any that is.
            forgotten += after != int.MinValue && after < held.CoveredAfter ? 1 : 0;
            int tick = host.PlaybackTick;
            (int start, int end) = held.SoundSpan(after, tick);
            for (int index = start; index < end; index++)
            {
                heard.Add(held.Sounds[index]);
            }

            after = tick;
            added = held.SoundsAdded;
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"control: {heard.Count} sounds taken of {added} the host added; {forgotten} frames whose span the host had forgotten"));
        if (heard.Count != added || forgotten > 0)
        {
            output.WriteLine("error: control failed: the frame-by-frame take missed sounds the host read.");
            Environment.ExitCode = 1;
        }

        return heard;
    }
}
