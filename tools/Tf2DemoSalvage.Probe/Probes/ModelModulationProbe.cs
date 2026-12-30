using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which shipped model materials state a <c>$color</c> or an <c>$alpha</c> a model's draw writes over (B974).</summary>
/// <remarks>
/// studiorender calls <c>AlphaModulate</c> and <c>ColorModulate</c> on the material before it binds it, so neither is read off
/// the file on a model, and what a proxy writes of them is lost too but at <c>mat_queue_mode 0</c> (B1266). The control is the count of materials read.
/// </remarks>
public sealed class ModelModulationProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "model-modulation";

    /// <inheritdoc/>
    public string Summary => "shipped model materials whose $color or $alpha a model's draw writes over, and the proxies that write them: model-modulation";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives })
        {
            output.WriteLine("The game is not installed.");
            return;
        }

        int read = 0;
        SortedDictionary<string, List<string>> kinds = new(StringComparer.Ordinal);

        foreach (string path in archives.Paths()
            .Where(static path => path.StartsWith("materials/models/", StringComparison.OrdinalIgnoreCase) &&
                path.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (archives.Read(path) is not { } bytes || VmtMaterial.Load(bytes, archives.Read) is not { } material)
            {
                continue;
            }

            read++;

            void Is(string kind)
            {
                if (!kinds.TryGetValue(kind, out List<string>? named))
                {
                    kinds[kind] = named = [];
                }

                named.Add($"{material.Shader} {path["materials/models/".Length..]} $color={material.Value("$color") ?? "-"} $alpha={material.Value("$alpha") ?? "-"}");
            }

            if (material.ColourFactor is not (1f, 1f, 1f))
            {
                Is("$color");
            }

            if (material.Modulation.Alpha < 1f)
            {
                Is(material.Value("$translucent") is null && material.Value("$additive") is null ? "$alpha, not $translucent" : "$alpha");
            }

            foreach (MaterialProxy proxy in material.Proxies)
            {
                if (proxy.Argument("resultVar") is { } result &&
                    (result.StartsWith("$alpha", StringComparison.OrdinalIgnoreCase) && !result.StartsWith("$alphat", StringComparison.OrdinalIgnoreCase) ||
                     result.Equals("$color", StringComparison.OrdinalIgnoreCase) || result.StartsWith("$color[", StringComparison.OrdinalIgnoreCase)))
                {
                    Is($"proxy {proxy.Name} writes {result}");
                }
            }
        }

        output.WriteLine($"{read} model materials read");

        foreach ((string kind, List<string> named) in kinds)
        {
            output.WriteLine($"{kind}: {named.Count}");

            foreach (string one in named.Take(arguments.Contains("list") ? int.MaxValue : 12))
            {
                output.WriteLine("    " + one);
            }
        }
    }
}
