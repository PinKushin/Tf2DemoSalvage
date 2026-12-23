using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which shipped <c>$additive</c> materials <c>EvaluateBlendRequirements</c> also calls translucent (B976).</summary>
/// <remarks>
/// Those are <c>BT_BLENDADD</c>, <c>src * srcAlpha + dst</c>; the rest are <c>BT_ADD</c>. The control is the count beside them of
/// every additive material, and of the ones whose texture could not be read.
/// </remarks>
public sealed class AdditiveCensusProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "additive-census";

    /// <inheritdoc/>
    public string Summary => "every shipped $additive material that is translucent as well, by shader: additive-census [two-texture] [list]";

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

        bool list = arguments.Contains("list");

        // UnlitTwoTexture writes an alpha of 1 whatever its textures hold, so its translucent materials are drawn whole.
        bool twoTexture = arguments.Contains("two-texture");
        string kind = twoTexture ? "two-texture, not additive" : "additive";
        SortedDictionary<string, (int Additive, int Translucent, int Unread)> shaders = new(StringComparer.OrdinalIgnoreCase);

        foreach (string path in archives.Paths()
            .Where(static path => path.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (archives.Read(path) is not { } bytes || VmtMaterial.Load(bytes, archives.Read) is not { } material ||
                !(twoTexture ? material.IsTwoTexture && !material.IsAdditive : material.IsAdditive))
            {
                continue;
            }

            bool? alpha = null;

            if (material.BaseTexture is { } name)
            {
                try
                {
                    alpha = archives.Read("materials/" + name.Replace('\\', '/') + ".vtf") is { } vtf ? VtfTexture.Read(vtf, 1).HasAlpha : null;
                }
                catch (InvalidDataException failure)
                {
                    output.WriteLine($"unreadable {name}: {failure.Message}");
                }
            }

            (int additive, int translucent, int unread) = shaders.GetValueOrDefault(material.Shader);
            bool both = material.IsTranslucentOver(alpha ?? false);
            shaders[material.Shader] = (additive + 1, translucent + (both ? 1 : 0), unread + (alpha is null ? 1 : 0));

            if (list && both)
            {
                output.WriteLine($"{material.Shader} {path}");
            }
        }

        foreach ((string shader, (int additive, int translucent, int unread)) in shaders)
        {
            output.WriteLine($"{shader}: {additive} {kind}, {translucent} of them translucent, {unread} with no texture read");
        }
    }
}
