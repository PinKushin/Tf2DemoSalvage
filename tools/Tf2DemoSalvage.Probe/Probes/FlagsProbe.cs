using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Every capture flag as the HUD reads it, each time one changes: its state and who carries it.</summary>
/// <remarks>Its control is the count of flags: a map of intelligence with none read is a broken read. Off the demo player's host, one tick a frame.</remarks>
public sealed class FlagsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "flags";

    /// <inheritdoc/>
    public string Summary => "each capture flag as the HUD reads it, as it changes: flags <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        string last = string.Empty;
        int read = int.MinValue;

        foreach ((DemoHost host, HostFrame frame) in HostTicks.Frames(path, ProbeInstall.Game(output)))
        {
            string now = string.Join("; ", (frame.Flags?.Flags ?? []).Select(static flag => string.Create(
                CultureInfo.InvariantCulture, $"flag {flag.EntityIndex} team {flag.Team} status {flag.Status} disabled {flag.Disabled} carrier {flag.Carrier}")));

            foreach (SceneGameEvent fired in host.HudHeard.Events.Where(fired => fired.Name == "flagstatus_update" && fired.Read > read))
            {
                read = fired.Read;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"tick {host.PlaybackTick} event of {fired.Tick}: user {fired.GetInt("userid")} is slot {fired.PlayerForUserId(fired.GetInt("userid"))}, entity {fired.GetInt("entindex")}, players {string.Join(' ', (fired.World?.Players ?? []).Select(static player => player.EntityIndex))}"));
            }

            if (now != last)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"tick {host.PlaybackTick} local {host.LocalPlayer}: {now}"));
                last = now;
            }
        }
    }
}
