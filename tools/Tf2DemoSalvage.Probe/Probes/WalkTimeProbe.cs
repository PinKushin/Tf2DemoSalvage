using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How long D284's walk ahead takes to play a whole demo, alone: the cost a seek far ahead waits on (D292), and what the
/// scene's checkpoint pass would add to if it posed on the walk's frames (D293, group G step 2b).
/// </summary>
public sealed class WalkTimeProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "walk-time";

    /// <inheritdoc/>
    public string Summary => "seconds D284's walk ahead takes to play a whole demo, its ticks, and the HUD carry's share: walk-time <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("walk-time <demo>");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        TimeSpan heard = TimeSpan.Zero;
        int frames = 0;

        using DemoPlayback playback = new(
            DemoCommandReader.ReadFile(path),
            (ushort)header.NetworkProtocol,
            ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf),
            5d,
            hud: () => new TimedHud(new HudCarry(() => game.Weapons.Items), took =>
            {
                heard += took;
                frames++;
            }));

        Stopwatch walked = Stopwatch.StartNew();
        playback.WalkAhead().Wait();
        walked.Stop();

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"walk: {walked.Elapsed.TotalSeconds:F1} s for a demo of {header.PlaybackTicks} ticks; of it the HUD's carry {heard.TotalSeconds:F2} s over {frames} frames, {heard.TotalMicroseconds / Math.Max(frames, 1):F1} microseconds each"));
    }

    /// <summary>The HUD's carry with the time it takes, as the walk calls it.</summary>
    /// <param name="carry">The carry production gives a host.</param>
    /// <param name="heard">Told each call's time: a delegate, which a checkpoint's copy of the host shares.</param>
    private sealed class TimedHud(HudCarry carry, Action<TimeSpan> heard) : IHostHud
    {
        /// <inheritdoc/>
        public void HearFrame(DemoHost host)
        {
            long began = Stopwatch.GetTimestamp();

            carry.HearFrame(host);
            heard(Stopwatch.GetElapsedTime(began));
        }
    }
}
