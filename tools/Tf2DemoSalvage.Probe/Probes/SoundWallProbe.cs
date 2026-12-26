using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What a map's walls make of one sound from places around it (B1039): by <see cref="SoundObscurance"/> over the level's own trace.</summary>
/// <remarks>
/// <code>
///   sound-wall &lt;bsp path&gt; &lt;x&gt; &lt;y&gt; &lt;z&gt; [radius] [level] [listener z] [step]
/// </code>
/// **Control:** the count at each share is printed, a clear line's 1 among them; a map where every place is one share asked nothing.
/// </remarks>
public sealed class SoundWallProbe : IProbe
{
    private const float Reach = 1536f;

    /// <inheritdoc/>
    public string Name => "sound-wall";

    /// <inheritdoc/>
    public string Summary =>
        "how far the walls turn a sound down, from a grid of places around it: sound-wall <bsp> <x> <y> <z> [radius=80] [level=94] [listener z] [step=128]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 4)
        {
            output.WriteLine(Summary);
            return;
        }

        float Number(int at, float otherwise) => arguments.Count > at ? float.Parse(arguments[at], CultureInfo.InvariantCulture) : otherwise;

        MapLevel level = MapLevel.Read(File.ReadAllBytes(arguments[0]), NullLogger.Instance);
        (float X, float Y, float Z) source = (Number(1, 0f), Number(2, 0f), Number(3, 0f));
        float radius = Number(4, 80f), height = Number(6, source.Z + 64f), step = Number(7, 128f);
        int soundLevel = (int)Number(5, 94f);
        SoundObscurance walls = new() { Trace = SoundPresenter.WallsOf(level) };

        // A mono sound with a distance, not the view entity's: what an omni or a compatibility-mode sound is not.
        bool applies = SoundObscurance.Applies(soundLevel, mono: 0f, local: false);
        List<(float Gain, float X, float Y, float Distance)> places = [];

        for (float x = source.X - Reach; x <= source.X + Reach; x += step)
        {
            for (float y = source.Y - Reach; y <= source.Y + Reach; y += step)
            {
                // Somewhere a camera can be: outside every wall and inside the map.
                if (level.Leaves?.ClusterAt(x, y, height) is null or < 0)
                {
                    continue;
                }

                float distance = MathF.Sqrt(((x - source.X) * (x - source.X)) + ((y - source.Y) * (y - source.Y)) + ((height - source.Z) * (height - source.Z)));
                places.Add((applies ? walls.First(applies, partway: false, new WallQuestion(source, (x, y, height), soundLevel, radius)).Gain : 1f, x, y, distance));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture, $"{places.Count} places at height {height:0.#} for a mono sound of level {soundLevel}, radius {radius:0.#}"));

        foreach (IGrouping<float, (float Gain, float X, float Y, float Distance)> share in places.GroupBy(static place => place.Gain).OrderBy(static share => share.Key))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"share {share.Key:0.###}: {share.Count()} places"));

            foreach ((_, float x, float y, float distance) in share.OrderBy(static place => place.Distance).Take(12))
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"  {x:0} {y:0} {height:0}  {distance:0} away, {SoundGain.AtDistance(soundLevel, distance):0.###} by distance"));
            }
        }
    }
}
