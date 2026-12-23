using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>How many of the installed maps' brush doors are drawn, and so can show a decal (B964).</summary>
/// <remarks>
/// Three ways not to be: `rendermode` 10, `kRenderNone`; no faces, since vbsp leaves out those of a nodraw texture; faces that
/// are all `SURF_NODRAW`. **The control** is the count beside them of doors that are drawn, and the maps that have any door.
/// </remarks>
public sealed class DoorCensusProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "doors";

    /// <inheritdoc/>
    public string Summary => "how many of the installed maps' func_doors are drawn, and why the rest are not: doors [map substring]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is not { } folder)
        {
            output.WriteLine("No game folder.");
            return;
        }

        string filter = arguments.Count > 0 ? arguments[0] : string.Empty;
        (int Maps, int WithDoors, int Unseen, int Faceless, int NoDraw, int Drawn) total = default;

        foreach (string path in Directory.EnumerateFiles(Path.Combine(folder, "maps"), "*.bsp").Order(StringComparer.Ordinal))
        {
            if (!Path.GetFileName(path).Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            byte[] map = File.ReadAllBytes(path);
            IReadOnlyList<BspModel> models = BspModels.Read(map);
            Dictionary<int, SurfaceProperties> faces = [];

            foreach (BspSurface surface in BspSurfaces.Read(map))
            {
                faces[surface.FaceIndex] = surface.Flags;
            }

            int before = total.Unseen + total.Faceless + total.NoDraw + total.Drawn;
            total.Maps++;

            foreach (BspEntity door in BspEntities.ReadFrom(map).Where(static one => one.ClassName == "func_door"))
            {
                if (!door.TryGetValue("model", out string name) || !name.StartsWith('*') ||
                    !int.TryParse(name.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int index) || index >= models.Count)
                {
                    continue;
                }

                BspModel model = models[index];
                List<int> own = [.. Enumerable.Range(model.FirstFace, model.FaceCount).Where(faces.ContainsKey)];

                if (door.TryGetValue("rendermode", out string mode) && mode == "10")
                {
                    total.Unseen++;
                }
                else if (own.Count == 0)
                {
                    total.Faceless++;
                }
                else if (own.TrueForAll(face => (faces[face] & SurfaceProperties.NoDraw) != 0))
                {
                    total.NoDraw++;
                }
                else
                {
                    total.Drawn++;
                }
            }

            total.WithDoors += total.Unseen + total.Faceless + total.NoDraw + total.Drawn > before ? 1 : 0;
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{total.Maps} maps, {total.WithDoors} with a func_door: {total.Drawn} doors drawn; not drawn: {total.Unseen} kRenderNone, {total.Faceless} with no faces, {total.NoDraw} all nodraw"));
    }
}
