using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The particle systems the client makes itself, on its entities and on the recorder's view model, by the tick they begin (B1073).</summary>
/// <remarks>Runs the viewer's own prediction, shots and sounds, a tick a frame. The control is a system every fight has, such as a flamethrower's `new_flame`.</remarks>
public sealed class MadeEffectsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "made-effects";

    /// <inheritdoc/>
    public string Summary => "the particle systems a client makes itself, by tick: made-effects <demo> [part of a system's name] [toTick]";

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

        if (OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            return;
        }

        string part = arguments.Count > 1 ? arguments[1] : string.Empty;
        int to = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : int.MaxValue;
        int seen = 0, shown = 0;

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            if (host.Entities?.Particles.Created is not { } made)
            {
                continue;
            }

            for (; seen < made.Count; seen++)
            {
                SceneEffectDispatch one = made[seen];

                if (one.System?.Contains(part, StringComparison.OrdinalIgnoreCase) is true)
                {
                    shown++;
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"tick {host.PlaybackTick} {one.System} on {one.Entity} at {one.AttachmentName ?? one.OnViewModel?.Attachment ?? "its origin"}{(one.OnViewModel is null ? string.Empty : " of the view model")}{(one.HasControlPoint1 ? $", control point 1 {one.ControlPoint1}" : string.Empty)}, attachment {one.Attachment} of {host.Entities.Get(one.Entity)?.LoadedModelPath}"));
                }
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{shown} of {seen} effects made"));
    }
}
