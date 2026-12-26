using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which shipped particle systems use a function, across every file the manifest names (B1023).</summary>
/// <remarks>
/// The control is the count of systems read: a function nobody uses beside 0 systems means the reader came back empty. A system a file
/// declares twice counts once.
/// </remarks>
public sealed class ParticleFunctionProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "particle-functions";

    /// <inheritdoc/>
    public string Summary =>
        "shipped particle systems that use each function named, state a parameter, or draw with a material: particle-functions \"<function>\"|\"<parameter>=<number>\"|\"material=<end of its name>\"...";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is null)
        {
            output.WriteLine("The game is not installed.");
            return;
        }

        GameContent game = ProbeInstall.Game(output);
        List<(string File, ParticleSystem System)> all =
            [.. ParticleManifest.Files(game.Archives.Read).SelectMany(file => Read(game, file).Select(system => (file, system)))];

        foreach (string named in arguments)
        {
            List<(string File, string System, string Function)> uses =
                [.. all.SelectMany(one => Matching(one.System, named).Select(function => (one.File, one.System.Name, function.Function)))];
            output.WriteLine($"{named}: {uses.Count} functions in {uses.DistinctBy(static one => (one.File, one.System)).Count()} systems");

            foreach (IGrouping<(string File, string Function), (string File, string System, string Function)> group in uses.GroupBy(static one => (one.File, one.Function)))
            {
                output.WriteLine($"  {group.Key.File}, {group.Key.Function}: {string.Join(", ", group.Select(static one => one.System))}");
            }
        }

        output.WriteLine($"{all.Count} systems read");
    }

    private static IEnumerable<ParticleSystem> Read(GameContent game, string file) =>
        game.Archives.Read(file) is { } bytes ? ParticleSystems.Read(bytes).Values : [];

    /// <summary>A system's functions of a name, for `parameter=number` those that state that, or for `material=name` its renderers when it draws with it.</summary>
    private static IEnumerable<ParticleFunction> Matching(ParticleSystem system, string named)
    {
        string[] parts = named.Split('=');

        if (parts is ["material", { } material])
        {
            return ParticleEffects.MaterialOf(system).EndsWith(material, StringComparison.OrdinalIgnoreCase) ? system.Renderers : [];
        }

        double? wanted = parts.Length == 2 && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : null;

        // The definition's own parameter: its renderers stand for it.
        if (wanted is { } asked && system.Parameters.TryGetValue(parts[0], out DmxValue stated))
        {
            return stated.Number.CompareTo(asked) == 0 ? system.Renderers : [];
        }

        return ((IReadOnlyList<ParticleFunction>[])
            [system.Emitters, system.Initializers, system.Operators, system.Renderers, system.Constraints, system.Forces])
            .SelectMany(static list => list)
            .Where(one => wanted is { } value
                ? one.Number(parts[0], double.NaN).CompareTo(value) == 0
                : string.Equals(one.Function, named, StringComparison.OrdinalIgnoreCase));
    }
}
