using System;
using System.Collections.Generic;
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
    public string Summary => "shipped particle systems that use each function named: particle-functions \"<function>\"...";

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
            List<(string File, ParticleSystem System)> users = [.. all.Where(one => Uses(one.System, named))];
            output.WriteLine($"{named}: {users.Count} systems");

            foreach (IGrouping<string, (string File, ParticleSystem System)> file in users.GroupBy(static one => one.File))
            {
                output.WriteLine($"  {file.Key}: {string.Join(", ", file.Select(static one => one.System.Name))}");
            }
        }

        output.WriteLine($"{all.Count} systems read");
    }

    private static IEnumerable<ParticleSystem> Read(GameContent game, string file) =>
        game.Archives.Read(file) is { } bytes ? ParticleSystems.Read(bytes).Values : [];

    private static bool Uses(ParticleSystem system, string named) =>
        ((IReadOnlyList<ParticleFunction>[])
            [system.Emitters, system.Initializers, system.Operators, system.Renderers, system.Constraints, system.Forces])
        .Any(list => list.Any(one => string.Equals(one.Function, named, StringComparison.OrdinalIgnoreCase)));
}
