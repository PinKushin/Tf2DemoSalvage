using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What light a rope's nodes would take along a line, with the world lights nearest each (B1211).</summary>
/// <remarks>`LevelLighting.ComputeLighting`, the production path, its cube's faces averaged as `rope_averagelight 1` has them.</remarks>
public sealed class PointLightProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "point-light";

    /// <inheritdoc/>
    public string Summary => "the light at points along a line, and the nearest lights: point-light <map> <x y z> <x y z> [points]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 7 || ProbeInstall.Map(arguments[0]) is not { } path || ProbeInstall.Folder(output) is not { } folder)
        {
            output.WriteLine(Summary);
            return;
        }

        byte[] bytes = File.ReadAllBytes(path);
        MapLevel level = MapLevel.Read(bytes, NullLogger.Instance);
        LevelLighting lighting = LevelLighting.From(level, NullLogger.Instance, PakFile.ReadFrom(bytes).AheadOf(GameArchives.Open(folder).Read));
        Vector3 from = At(arguments, 1);
        Vector3 to = At(arguments, 4);
        int points = arguments.Count > 7 ? int.Parse(arguments[7], CultureInfo.InvariantCulture) : 5;

        for (int point = 0; point < points; point++)
        {
            Vector3 at = Vector3.Lerp(from, to, points > 1 ? point / (points - 1f) : 0f);
            AmbientCube cube = lighting.ComputeLighting(at.X, at.Y, at.Z);
            (float Red, float Green, float Blue)[] faces = [cube.PositiveX, cube.NegativeX, cube.PositiveY, cube.NegativeY, cube.PositiveZ, cube.NegativeZ];

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{at.X:0} {at.Y:0} {at.Z:0}: {faces.Average(static face => face.Red):0.0000} {faces.Average(static face => face.Green):0.0000} {faces.Average(static face => face.Blue):0.0000}"));

            foreach (BspWorldLight light in level.WorldLights
                         .Where(static light => light.Kind is WorldLightKind.Point or WorldLightKind.Spotlight or WorldLightKind.Surface)
                         .OrderBy(light => Vector3.Distance(at, new Vector3(light.Origin.X, light.Origin.Y, light.Origin.Z))).Take(3))
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"    {light.Kind} at{light.Origin.X:0} {light.Origin.Y:0} {light.Origin.Z:0}, {Vector3.Distance(at, new Vector3(light.Origin.X, light.Origin.Y, light.Origin.Z)):0} away, {light.Intensity.Red:0.###} {light.Intensity.Green:0.###} {light.Intensity.Blue:0.###}"));
            }
        }
    }

    private static Vector3 At(IReadOnlyList<string> arguments, int first) => new(
        float.Parse(arguments[first], CultureInfo.InvariantCulture),
        float.Parse(arguments[first + 1], CultureInfo.InvariantCulture),
        float.Parse(arguments[first + 2], CultureInfo.InvariantCulture));
}
