using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which entities with a brush model a demo networks, by class and solidity (B1068).</summary>
/// <remarks>
/// What a trace meets is decided by the entity and not by its class: `StandardFilterRules` (`util_shared.cpp:252-256`) passes one with a brush model
/// that is `SOLID_BSP` (1) or `SOLID_VPHYSICS` (6). The doors are the control: a map with doors must show `CBaseDoor`. "met" is
/// <see cref="SceneCollision.IsMet"/>, which wants a size too.
/// </remarks>
public sealed class SolidBrushesProbe : IProbe
{
    private const int Step = 100;

    private const int Warm = 20;

    /// <inheritdoc/>
    public string Name => "solid-brushes";

    /// <inheritdoc/>
    public string Summary => "brush model entities a demo networks, by class, solid type, flags and group: solid-brushes <demo> [toTick]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("solid-brushes <demo> [toTick]");
            return;
        }

        int last = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        Dictionary<(string Class, int Solid, int Flags, int Group), (HashSet<int> Entities, int Moved, int Turned, int Hidden, int Met)> seen = [];
        Dictionary<int, (float X, float Y, float Z)> first = [];
        int looks = 0, standing = 0;
        TimeSpan spent = default;

        // Every `*N` resolves: what is asked is which entities stand, not where their brushes are.
        BspModel[] models = new BspModel[4096];

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(File.ReadAllBytes(path), null, new ClientInterp()))
        {
            if (host.PlaybackTick > last)
            {
                break;
            }

            if (host.PlaybackTick % Step != 0 || host.Entities is not { } entities)
            {
                continue;
            }

            looks++;

            // Warm, as a frame that asks more than once has it: the first of each look is mostly the memory.
            standing += SolidBrushEntities.From(entities, models).Standing.Count;
            long started = Stopwatch.GetTimestamp();
            for (int again = 0; again < Warm; again++)
            {
                _ = SolidBrushEntities.From(entities, models);
            }

            spent += Stopwatch.GetElapsedTime(started) / Warm;

            foreach (ClientEntity entity in entities.All)
            {
                if (entity.IsDormant || entity.ModelPath is not ['*', ..])
                {
                    continue;
                }

                SceneCollision solid = entity.Collision ?? default;
                (string, int, int, int) key = (entity.ClassName ?? "?", solid.SolidType, solid.SolidFlags, solid.CollisionGroup);
                (HashSet<int> indices, int moved, int turned, int hidden, int met) = seen.TryGetValue(key, out (HashSet<int>, int, int, int, int) was) ? was : ([], 0, 0, 0, 0);
                indices.Add(entity.Index);

                moved += first.TryAdd(entity.Index, entity.AbsOrigin) || first[entity.Index] == entity.AbsOrigin ? 0 : 1;
                turned += entity.AbsAngles == default ? 0 : 1;
                hidden += entity.ShouldDraw ? 0 : 1;
                met += solid.IsMet ? 1 : 0;
                seen[key] = (indices, moved, turned, hidden, met);
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)}: {looks} looks, one every {Step} ticks; {(double)standing / Math.Max(looks, 1):F1} stop a trace, listed in {spent.TotalMicroseconds / Math.Max(looks, 1):F0} microseconds"));

        foreach (((string name, int type, int flags, int group), (HashSet<int> entities, int moved, int turned, int hidden, int met)) in seen.OrderBy(static pair => pair.Key))
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {name,-34} solid {type} flags {flags,4} group {group,2}: {entities.Count,3} entities, looks moved {moved}, turned {turned}, not drawn {hidden}, met {met}"));
        }
    }
}
