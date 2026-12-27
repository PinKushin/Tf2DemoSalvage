using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The effects shipped models list in their own `Particles` block, as `DelayedInitModelEffects` would start them (B1026).</summary>
/// <remarks>
/// Each through the facts the viewer reads. The control is `w_rocket.mdl`, which lists none and has a `trail` attachment.
/// </remarks>
public sealed class ModelEffectsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "model-effects";

    /// <inheritdoc/>
    public string Summary => "every shipped model's own Particles block, effect by effect, with the attachment found: model-effects [path part]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is not { } game)
        {
            return;
        }

        GameArchives archives = GameArchives.Open(game).WithoutCustom();
        StudioModelFacts facts = new(archives.Read);
        string part = arguments.Count > 0 ? arguments[0] : string.Empty;
        int read = 0, listing = 0;

        foreach (string path in archives.Paths()
            .Where(path => path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) && path.Contains(part, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal))
        {
            // The key values alone first: the facts of every shipped model take minutes.
            if (archives.Read(path) is not { } bytes)
            {
                continue;
            }

            read++;

            if (StudioModelEffects.Read(StudioModel.KeyValueText(bytes).Span) is not { Count: > 0 } effects)
            {
                continue;
            }

            listing++;
            ModelFacts? model = facts.FactsOf(path);
            output.WriteLine(path);

            foreach (ModelEffect effect in effects)
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    {effect.System} {effect.AttachType} \"{effect.Attachment}\" attachment {model?.LookupAttachment?.Invoke(effect.Attachment)}"));
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{read} models read, {listing} list effects"));
    }
}
