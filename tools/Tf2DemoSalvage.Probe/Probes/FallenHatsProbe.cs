using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which hats fall off the dead of a demo, from where, and where each is a second later (B1008).</summary>
/// <remarks>
/// **The control** is the worn items that should fall, counted from the corpses and the item schema by themselves: fewer hats than those is one
/// refused, in a wall or without physics or on a man whose model has no pieces.
/// </remarks>
public sealed class FallenHatsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "fallen-hats";

    /// <inheritdoc/>
    public string Summary => "the hats that fall off the dead, where each starts and is a second later: fallen-hats <demo> [toTick]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path || File.ReadAllBytes(path) is not { } file ||
            OwnShotsRig.Open(file, output) is not { } rig || ProbeInstall.Game(output)?.Weapons.Items is not { } items)
        {
            output.WriteLine(Summary);
            return;
        }

        int last = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        DemoPreRead read = DemoPreRead.Read(file);
        DemoPlayer view = new(read, read.Interpolation(ProbeInstall.Interp()));
        HashSet<(int, int)> corpses = [];
        HashSet<(int, int, int)> hats = [];
        int should = 0, bodies = 0;

        foreach ((DemoHost host, HostFrame _) in rig.Frames().TakeWhile(at => at.Host.PlaybackTick <= last))
        {
            RecordedView? eye = view.InterpolateViewpoint(host.PlaybackTick);
            foreach (SceneRagdoll dead in host.Corpses.All.Where(dead => corpses.Add((dead.EntityIndex, dead.Serial))))
            {
                foreach (SceneWornItem worn in (dead.Gear ?? []).Where(
                    worn => worn.ItemDefinitionIndex is { } definition && items.DropType(definition) == ItemSchema.DropTypeDrop))
                {
                    should++;
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"tick {host.PlaybackTick}: class {dead.PlayerClass} team {dead.Team}{(dead.Gib ? " gibbed" : string.Empty)} died at {dead.X:F0} {dead.Y:F0} {dead.Z:F0} in item {worn.ItemDefinitionIndex} {worn.Model}{Seen(eye, dead)}"));
                }

                if (rig.PhysicsLevel.Corpses is { World: { } world } made && world() is { } at)
                {
                    // Asked a second time, for the reason alone: which box stood in what.
                    _ = made.Thrown(dead, 0, host.IntervalPerTick, PhysicsFrame.Of(host).Clock, (owner, place, mins, maxs) =>
                    {
                        if (FlameTraces.InSolid(at, host, owner, place, mins, maxs))
                        {
                            string what = FlameTraces.InSolid(at, [], [], place, mins, maxs) ? "the map" : "a door, a static prop or an entity";
                            output.WriteLine(string.Create(
                                CultureInfo.InvariantCulture, $"  refused at {place.X:F1} {place.Y:F1} {place.Z:F1}, box {mins.X:F0} {mins.Y:F0} {mins.Z:F0} to {maxs.X:F0} {maxs.Y:F0} {maxs.Z:F0}, in {what}"));
                        }

                        return false;
                    });
                }
            }

            List<SceneProp> drawn = [];
            rig.Physics.Corpses.Fill(drawn, host);
            foreach (SceneProp hat in drawn)
            {
                bool made = hats.Add((hat.EntityIndex, hat.SerialNumber, 0));
                if (made || (host.PlaybackTick - hat.FirstTick >= 66 && hats.Add((hat.EntityIndex, hat.SerialNumber, 1))))
                {
                    bodies += made ? 1 : 0;
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"  +{host.PlaybackTick - hat.FirstTick}: {Path.GetFileName(hat.ModelPath)} at {hat.Pose.X:F0} {hat.Pose.Y:F0} {hat.Pose.Z:F0} skin {hat.Pose.Skin}"));
                }
            }
        }

        output.WriteLine($"{corpses.Count} corpses, {should} worn items that should fall, {bodies} that did");
    }

    /// <summary>How far off a corpse is and how far from the middle of the view, for whoever wants to film it; walls are not asked about.</summary>
    private static string Seen(RecordedView? view, SceneRagdoll dead) => InView(view, dead.X, dead.Y, dead.Z) is { } seen
        ? string.Create(CultureInfo.InvariantCulture, $", {seen.Distance:F0} units off and {seen.Off:F0} degrees from the middle of the view")
        : string.Empty;

    /// <summary>The same in numbers, for whoever stands at a place.</summary>
    internal static (float Distance, float Off)? InView(RecordedView? view, float x, float y, float z)
    {
        if (view is not { } eye)
        {
            return null;
        }

        Vector3 to = new Vector3(x, y, z + 40f) - new Vector3(eye.Origin.X, eye.Origin.Y, eye.Origin.Z);
        float pitch = float.DegreesToRadians(eye.Angles.Pitch), yaw = float.DegreesToRadians(eye.Angles.Yaw);
        Vector3 ahead = new(MathF.Cos(pitch) * MathF.Cos(yaw), MathF.Cos(pitch) * MathF.Sin(yaw), -MathF.Sin(pitch));
        float off = float.RadiansToDegrees(MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(to), ahead), -1f, 1f)));
        return (to.Length(), off);
    }
}
