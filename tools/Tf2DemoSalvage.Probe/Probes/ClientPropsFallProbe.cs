using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which loose props of the installed maps fall from where the map puts them: those it stands on a door or a `func_brush`, which no client has physics for.</summary>
/// <remarks>**The control** is one more of each map's first prop, far under it, which must fall for the whole time.</remarks>
public sealed class ClientPropsFallProbe : IProbe
{
    /// <summary>Six seconds.</summary>
    private const int Ticks = 400;

    /// <summary>More than one that rests on something settles by, and what one in the open passes.</summary>
    private const float Far = 24f, Out = 4000f;

    /// <inheritdoc/>
    public string Name => "client-props-fall";

    /// <inheritdoc/>
    public string Summary => "loose props that fall out of the world, map by map: client-props-fall [map substring]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is not { } folder)
        {
            return;
        }

        string filter = arguments.Count > 0 ? arguments[0] : string.Empty;
        GameContent game = GameContent.Open(folder, NullLoggerFactory.Instance);
        (int Maps, int Props, int Asleep, int Fallen, int Out, int Controls) sum = default;

        foreach (string map in Directory.EnumerateFiles(Path.Combine(folder, "maps"), "*.bsp").Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(map);
            if (!name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            byte[] bytes = File.ReadAllBytes(map);
            ClientPhysicsLevel level = ClientPhysicsLevel.Of(
                bytes, IvpMapWorld.CollideOf(bytes, game, NullLogger.Instance), game.Archives.Read, game.Surfaces, conVar: null, NullLogger.Instance);
            List<ClientPropSpawn> kept = [.. level.Spawns.Where(static prop => prop.Refusal == ClientPropRefusal.None && (prop.SpawnFlags & MapClientProps.MotionDisabled) == 0)];
            if (kept.Count == 0)
            {
                continue;
            }

            IvpRagdollWorld world = level.Environment((float)SceneMath.Tf2TickInterval);
            List<IvpRagdoll> bodies = [];
            foreach (ClientPropSpawn prop in kept)
            {
                (float x, float y, float z, float w) = StudioBones.FromAngles(prop.Angles.X, prop.Angles.Y, prop.Angles.Z);
                IvpRagdoll made = IvpRagdoll.CreateLoose(world, level.Model(prop.Model)!.Body!, prop.Origin, new Quaternion(x, y, z, w));
                bodies.Add(made);
                if ((prop.SpawnFlags & MapClientProps.StartAsleep) != 0)
                {
                    made.LeaveAsleep();
                }
            }

            Vector3 under = kept[0].Origin with { Z = -15000f };
            IvpRagdoll control = IvpRagdoll.CreateLoose(world, level.Model(kept[0].Model)!.Body!, under, Quaternion.Identity);
            Stopwatch stepping = Stopwatch.StartNew();
            for (int tick = 0; tick < Ticks; tick++)
            {
                world.Simulate((float)SceneMath.Tf2TickInterval);
            }

            int asleep = bodies.Count(static body => !body.AnyAwake), fallen = 0, gone = 0;
            for (int index = 0; index < kept.Count; index++)
            {
                float fell = kept[index].Origin.Z - bodies[index].State()[0].Position.Z;
                fallen += fell > Far ? 1 : 0;
                gone += fell > Out ? 1 : 0;
                if (fell > Far || bodies[index].AnyAwake)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture, $"    {kept[index].Model} at {kept[index].Origin} fell {fell:F0}{(bodies[index].AnyAwake ? ", still moving" : string.Empty)}"));
                }
            }

            bool fallsOut = under.Z - control.State()[0].Position.Z > Out;
            sum = (sum.Maps + 1, sum.Props + kept.Count, sum.Asleep + asleep, sum.Fallen + fallen, sum.Out + gone, sum.Controls + (fallsOut ? 1 : 0));
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"{name}: {kept.Count} props, {asleep} lie still, {fallen} fell; {stepping.Elapsed.TotalMilliseconds / Ticks:F2} ms a step"));
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{sum.Maps} maps with any, {sum.Props} props: after {Ticks} ticks {sum.Asleep} lie still, {sum.Fallen} fell by more than {Far} and {sum.Out} by more than {Out}; the control fell on {sum.Controls} of {sum.Maps}"));
    }
}
