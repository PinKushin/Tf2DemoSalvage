using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Which demos hold a client-side-animated entity whose overlays or bone controllers the wire changes after holding them
/// for 30 ticks — the case the per-frame `LATCH_ANIMATION_VAR` latch makes visible (B876 session 5j, step 5).
/// </summary>
/// <remarks>
/// **Through `PropsAt`**, the props the scene latches, so the probe sees what the latch sees. **The controls**, printed
/// per demo: how many client-side-animated entities appear at all, and how many carry overlay elements or controllers —
/// an absence of changes means something only when those are nonzero.
///
/// <code>
///   client-side-latch-search z1800 tf2-live-build11138802-spec-stv-cp_granary
/// </code>
/// </remarks>
public sealed class ClientSideLatchSearchProbe : IProbe
{
    private const int SettledTicks = 30;

    /// <inheritdoc/>
    public string Name => "client-side-latch-search";

    /// <inheritdoc/>
    public string Summary =>
        "client-side entities whose overlays or controllers change after settling (B876 5j): client-side-latch-search <demo>...";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1)
        {
            output.WriteLine(Summary);
            return;
        }

        foreach (string name in arguments)
        {
            if (DemoCorpus.Find(name, output) is { } path)
            {
                Search(output, path);
            }
        }
    }

    private static void Search(TextWriter output, string path)
    {
        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        HashSet<int> clientSide = [];
        HashSet<int> withLayers = [];
        HashSet<int> withControllers = [];
        Dictionary<int, (string Layers, int LayersSince, string Controllers, int ControllersSince)> last = [];
        List<string> found = [];
        List<SceneProp> props = [];
        Dictionary<int, string> lastPoses = [];
        int poseChanges = 0;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            props.Clear();
            timeline.PropsAt(tick, props);

            foreach (SceneProp prop in props)
            {
                if (!prop.ClientSideAnimated || prop.Pose.Speed is not null)
                {
                    continue;
                }

                int entity = prop.EntityIndex;
                clientSide.Add(entity);

                if (prop.Pose.LayerElements.Count > 0)
                {
                    withLayers.Add(entity);
                }

                if (prop.Pose.BoneControllers.Count > 0)
                {
                    withControllers.Add(entity);
                }

                string layers = string.Join(';', prop.Pose.LayerElements.Select(
                    layer => string.Create(CultureInfo.InvariantCulture, $"{layer.Sequence},{layer.Cycle:R},{layer.Weight:R},{layer.Order}")));
                string controllers = string.Join(';', prop.Pose.BoneControllers.Select(value => value.ToString("R", CultureInfo.InvariantCulture)));

                // The positive control: the same change test on the pose parameters, which z1800's teleporters change.
                string poses = string.Join(';', prop.Pose.PoseParameters.Select(value => value.ToString("R", CultureInfo.InvariantCulture)));

                if (lastPoses.TryGetValue(entity, out string? posesBefore) && posesBefore != poses)
                {
                    poseChanges++;
                }

                lastPoses[entity] = poses;

                if (last.TryGetValue(entity, out (string Layers, int LayersSince, string Controllers, int ControllersSince) before))
                {
                    if (before.Layers != layers && tick - before.LayersSince >= SettledTicks && layers.Length > 0 && found.Count < 10)
                    {
                        found.Add($"layers {entity} {prop.ClassName} tick {tick}: [{before.Layers}] -> [{layers}]");
                    }

                    if (before.Controllers != controllers && tick - before.ControllersSince >= SettledTicks && controllers.Length > 0 &&
                        found.Count < 10)
                    {
                        found.Add($"controllers {entity} {prop.ClassName} tick {tick}: [{before.Controllers}] -> [{controllers}]");
                    }

                    last[entity] = (
                        layers, before.Layers == layers ? before.LayersSince : tick,
                        controllers, before.Controllers == controllers ? before.ControllersSince : tick);
                }
                else
                {
                    last[entity] = (layers, tick, controllers, tick);
                }
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: ticks {timeline.FirstTick}-{timeline.LastTick}; client-side entities {clientSide.Count}, " +
            $"with overlays {withLayers.Count}, with controllers {withControllers.Count}; changes after {SettledTicks} settled ticks: {found.Count}; " +
            $"control, pose-parameter changes: {poseChanges}"));

        foreach (string line in found)
        {
            output.WriteLine("  " + line);
        }
    }
}
