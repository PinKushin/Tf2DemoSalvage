using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The skies the View menu offers, or the sky each demo's server names beside its map's own (B1066, D307).</summary>
/// <remarks>
/// The engine draws `sv_skyname`, which a demo carries, and this viewer drew worldspawn's key. The control for a demo that
/// sent none is the count of ConVars it did send.
/// </remarks>
public sealed class SkiesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "skies";

    /// <inheritdoc/>
    public string Summary => "the skies the View menu offers, or sv_skyname as each demo sent it beside its map's own: skies [demo or folder]...";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            IReadOnlyList<string> skies = SkySwitch.Installed(ProbeInstall.Game(output).Archives);

            output.WriteLine($"{skies.Count} skies: {string.Join(' ', skies)}");
            return;
        }

        foreach (string path in arguments.SelectMany<string, string>(static path =>
            Directory.Exists(path) ? Directory.EnumerateFiles(path, "*.dem").Order(StringComparer.OrdinalIgnoreCase) : [path]))
        {
            byte[] file = File.ReadAllBytes(path);
            string map = DemoHeader.Parse(file).MapName;
            string own = ProbeInstall.Map(map) is { } bsp ? BspEntities.SkyName(BspEntities.ReadFrom(File.ReadAllBytes(bsp))) : "(no map)";
            List<string> sent = [];
            int sentAtAll = 0;

            foreach ((int tick, ServerConVars conVars) in DemoPreRead.Read(file).ConVarChanges)
            {
                sentAtAll++;

                if (conVars.Value("sv_skyname") is { } name && (sent.Count == 0 || !sent[^1].EndsWith(" " + name, StringComparison.Ordinal)))
                {
                    sent.Add(string.Create(CultureInfo.InvariantCulture, $"{tick}: {name}"));
                }
            }

            string agreement = sent.TrueForAll(one => one.EndsWith(" " + own, StringComparison.OrdinalIgnoreCase)) ? "same  " : "DIFFER";
            string verdict = sent.Count == 0 ? "unsent" : agreement;

            output.WriteLine(
                $"{verdict} {Path.GetFileName(path)}  {map}: map {own}; sent {(sent.Count == 0 ? "none" : string.Join(", ", sent))}" +
                $" ({sentAtAll.ToString(CultureInfo.InvariantCulture)} net_SetConVar)");
        }
    }
}
