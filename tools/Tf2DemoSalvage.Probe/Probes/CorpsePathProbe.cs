using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>One corpse of a demo from its death on: when it becomes a ragdoll, and where its bodies are each tick (B978).</summary>
/// <remarks>
/// Through <see cref="EntityModelSet"/>, map loaded, the corpse alone. **The control** is a corpse with no death animation: a
/// ragdoll at its own death tick.
/// </remarks>
public sealed class CorpsePathProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "corpse-path";

    /// <inheritdoc/>
    public string Summary => "one corpse's cycle, bodies and contacts tick by tick through the production path: corpse-path <demo> <deathTick> [ticks] [every]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } demo)
        {
            output.WriteLine(Summary);
            return;
        }

        int died = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int ticks = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : 300;
        int every = arguments.Count > 3 ? int.Parse(arguments[3], CultureInfo.InvariantCulture) : 10;
        byte[] bytes = File.ReadAllBytes(demo);
        PlayedDemo played = ProbeInstall.Play(bytes, output);
        string mapName = Tf2DemoSalvage.Core.Container.DemoHeader.Parse(bytes).MapName;

        if (ProbeInstall.Map(mapName) is not { } mapPath || ProbeInstall.Game(output) is not { Archives.IsEmpty: false } game)
        {
            output.WriteLine("The demo's map or the game could not be found.");
            return;
        }

        byte[] map = File.ReadAllBytes(mapPath);
        LoadedMap loaded = LoadedMap.Read(map, game, played.Precached, ItemLookAhead.Collect(bytes), 0, NullLoggerFactory.Instance, mapPath);

        if (loaded.Assets is not { } assets)
        {
            output.WriteLine("The map loaded with no assets.");
            return;
        }

        List<SceneProp> corpses =
        [
            .. RagdollProps.Recorded(played.Corpses, playerClass => game.Classes?.Model(playerClass))
                .Select(static recorded => recorded.Corpse)
                .Where(static prop => prop.ClassName == RagdollProps.RagdollClassName),
        ];

        if (corpses.Find(prop => prop.FirstTick == died) is not { } corpse)
        {
            output.WriteLine($"No corpse died at tick {died}, of {corpses.Count}.");
            return;
        }

        EntityModelSet models = new() { Geometry = assets.Geometry, IntervalPerTick = played.IntervalPerTick };
        models.Corpses.Surfaces = game.Surfaces;
        models.Corpses.CreateWorld = IvpMapWorld.Factory(map, game, game.Surfaces, NullLogger.Instance);
        List<SceneProp> drawn = [corpse];
        models.Add(drawn, assets.Geometry);
        output.WriteLine($"{corpse.ModelPath} at ({corpse.Pose.X:0.#} {corpse.Pose.Y:0.#} {corpse.Pose.Z:0.#}), death animation '{corpse.DeathSequence}'");
        bool was = false;

        for (int tick = died; tick <= died + ticks; tick++)
        {
            models.CurrentTick = tick;
            models.Occupy(drawn);
            models.Instances(drawn, [], seconds: tick * (double)played.IntervalPerTick);
            (Vector3 Position, Quaternion Orientation)[]? state = models.Corpses.StateOf(corpse.EntityIndex);
            bool now = state is not null;

            if (now != was || (tick - died) % every == 0)
            {
                string where = state is null
                    ? "animated"
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"root ({state[0].Position.X:0.0} {state[0].Position.Y:0.0} {state[0].Position.Z:0.0}), contacts {models.Corpses.Contacts[corpse.EntityIndex]}, body heights {string.Join(" ", state.Select(static one => one.Position.Z.ToString("0", CultureInfo.InvariantCulture)))}");
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"  +{tick - died}: sequence {drawn[0].Pose.Sequence} cycle {drawn[0].Pose.Cycle:0.000} {where}"));
            }

            was = now;
        }
    }
}
