using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Every Engineer building, each time it changes, as the demo player's host holds it (D283 group B).</summary>
/// <remarks>
/// The control: on every tick a building exists, its builder must resolve to a `CTFPlayer` the host's entity table
/// holds on that tick. A builder that never resolves means the read is broken, not the demo; so does no building at all,
/// and either exits 1. The host's frame lists no players (`DemoHost` reads its frame state with none), so the builder is
/// checked against the entity table rather than the frame. Played one tick a frame (<see cref="HostTicks.Frames(string, Tf2DemoSalvage.Scene.GameContent)"/>);
/// before D283 group H it read the timeline's `BuildingsAt` over every tick.
/// </remarks>
public sealed class BuildingProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "buildings";

    /// <inheritdoc/>
    public string Summary => "every Engineer building as it changes, with the builder resolved: buildings <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("buildings <demo>");
            return;
        }

        Dictionary<int, string> last = [];
        int withBuilder = 0;
        int resolved = 0;
        int ticks = 0;
        int withBuildings = 0;

        foreach ((DemoHost host, TimelineFrame frame, bool landed) in HostTicks.Frames(path, ProbeInstall.Game(output)))
        {
            if (!landed)
            {
                continue;
            }

            int tick = host.PlaybackTick;
            ticks++;
            withBuildings += frame.Buildings is { Count: > 0 } ? 1 : 0;

            foreach (SceneBuilding building in frame.Buildings ?? [])
            {
                if (building.BuilderEntityIndex is { } builder)
                {
                    withBuilder++;
                    resolved += host.Table?.TryGet(builder, out EntityState? owner) == true &&
                        string.Equals(owner.ClassName, "CTFPlayer", StringComparison.Ordinal) ? 1 : 0;
                }

                string state = string.Create(
                    CultureInfo.InvariantCulture,
                    $"type {building.ObjectType} mode {building.ObjectMode} team {building.Team} builder {building.BuilderEntityIndex} " +
                    $"health {building.Health}/{building.MaxHealth} level {building.UpgradeLevel} metal {building.UpgradeMetal}/{building.UpgradeMetalRequired} " +
                    $"building {building.Building} placing {building.Placing} carried {building.Carried} mini {building.MiniBuilding} " +
                    $"sapped {building.Sapped} disabled {building.Disabled} pct {building.PercentageConstructed:0.##} " +
                    $"shells {building.SentryAmmoShells} rockets {building.SentryAmmoRockets} metalammo {building.DispenserAmmoMetal} teleport {building.TeleporterState} " +
                    $"recharge {building.TeleporterRechargeTime:0.##}/{building.TeleporterRechargeDuration:0.##} box {building.Mins}..{building.Maxs} " +
                    $"solid {building.SolidType}/{building.SolidFlags}");

                if (last.TryGetValue(building.EntityIndex, out string? previous) && previous == state)
                {
                    continue;
                }

                last[building.EntityIndex] = state;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"tick {tick,7} building {building.EntityIndex}: {state}"));
            }
        }

        output.WriteLine($"control: the builder resolved to a player the host holds on {resolved} of {withBuilder} building-ticks with a builder; buildings on {withBuildings} of {ticks} landed ticks");

        // A demo with no building measures nothing, and neither does a read that drops every builder: say so in the exit code.
        if (withBuildings == 0 || withBuilder == 0 || resolved != withBuilder)
        {
            output.WriteLine("error: control failed: no building, no builder, or a builder the host does not hold.");
            Environment.ExitCode = 1;
        }
    }
}
