using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The brush models a demo's client draws that have faces marked trigger and not nodraw, with their materials (B1099).</summary>
/// <remarks>
/// `vbsp` marks a `%compileTrigger` material's faces `SURF_TRIGGER` and adds `SURF_NODRAW` only with `-nodrawtriggers` (`textures.cpp:139-150`), so what keeps a
/// trigger out of the picture is its entity's `EF_NODRAW`. **The control** is a map's no-entry signs, which are such faces and are drawn.
/// </remarks>
public sealed class TriggerFacesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "trigger-faces";

    /// <inheritdoc/>
    public string Summary => "drawn brush entities with faces marked trigger, by material: trigger-faces <demo> [...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        foreach (string demo in arguments.Select(named => DemoCorpus.Find(named, output)).OfType<string>())
        {
            byte[] file = File.ReadAllBytes(demo);
            string mapName = DemoHeader.Parse(file).MapName;
            if (ProbeInstall.Map(mapName) is not { } path)
            {
                output.WriteLine($"{Path.GetFileName(demo)}: no map {mapName}");
                continue;
            }

            byte[] map = File.ReadAllBytes(path);
            IReadOnlyList<BspModel> models = BspModels.Read(map);
            ILookup<int, BspSurface> marked = BspSurfaces.Read(map)
                .Where(static face => (face.Flags & (SurfaceProperties.Trigger | SurfaceProperties.NoDraw)) == SurfaceProperties.Trigger)
                .ToLookup(face => Enumerable.Range(0, models.Count).FirstOrDefault(at =>
                    face.FaceIndex >= models[at].FirstFace && face.FaceIndex < models[at].FirstFace + models[at].FaceCount));
            string[] materials = BspMaterials.ReadNames(map);
            SortedDictionary<string, int> seen = new(StringComparer.Ordinal);
            int drawn = 0;

            if (marked.Contains(0))
            {
                output.WriteLine($"  the world itself has {marked[0].Count()} such faces");
            }

            foreach ((DemoHost host, HostFrame frame) in HostTicks.Frames(file, null, ProbeInstall.Interp()).TakeWhile(static at => at.Frame.Tick < 40_000))
            {
                if (frame.Tick % 1000 != 0)
                {
                    continue;
                }

                foreach (ClientEntity entity in host.Entities?.All.Where(static one => one is { IsDormant: false, ShouldDraw: true }) ?? [])
                {
                    if (entity.ModelPath is not ['*', .. string number] || !int.TryParse(number, CultureInfo.InvariantCulture, out int index))
                    {
                        continue;
                    }

                    drawn++;
                    foreach (BspSurface face in marked[index])
                    {
                        string key = $"{entity.ClassName} {entity.ModelPath} {materials[face.MaterialIndex]} flags {face.Flags} mode {entity.RenderMode} alpha {entity.RenderAlpha} at {entity.AbsOrigin}";
                        seen[key] = seen.GetValueOrDefault(key) + 1;
                    }
                }
            }

            output.WriteLine($"{Path.GetFileName(demo)} on {mapName}: {drawn} brush entities drawn at the ticks looked at");
            foreach ((string what, int times) in seen)
            {
                output.WriteLine($"  {times,6}  {what}");
            }
        }
    }
}
