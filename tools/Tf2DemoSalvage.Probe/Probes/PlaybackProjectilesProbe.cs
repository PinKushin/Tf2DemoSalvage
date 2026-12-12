using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The projectiles on a real demo (D283 step 6, group A): where the demo player draws each one against the old timeline,
/// split by time since its spawn, since the player ports the spawn history and the draw delay and the timeline does neither.
/// </summary>
/// <remarks>
/// **Its controls**: the count of projectiles whose received `m_vInitialVelocity` is not zero, by kind, since a key that
/// reads nothing leaves every seeded history a stationary one and the probe would still report agreement; and the count
/// compared, since agreement over none says nothing. It asserts nothing (D38).
/// </remarks>
public sealed class PlaybackProjectilesProbe : IProbe
{
    /// <summary>The spawn history reaches a second back, so a projectile's first second is where the two may differ.</summary>
    private const float SpawnWindow = 1f;

    /// <inheritdoc/>
    public string Name => "playback-projectiles";

    /// <inheritdoc/>
    public string Summary =>
        "where the demo player draws each TF2 projectile against the old timeline, by time since spawn: playback-projectiles <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("playback-projectiles <demo>");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        using DemoPlayback playback = new(
            DemoCommandReader.ReadFile(path),
            (ushort)header.NetworkProtocol,
            ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf),
            snapshotSeconds: 5d);

        double phase = 0d;
        List<SceneProp> props = [];
        Dictionary<(string Class, ProjectileKind Kind), (int Seen, int Moving)> kinds = [];
        HashSet<ClientEntity> counted = new(ReferenceEqualityComparer.Instance);
        int compared = 0;
        int hidden = 0;
        int pastNewest = 0;
        (int Count, int Differ, double Worst) young = default;
        (int Count, int Differ, double Worst, double Tick, int Entity) old = default;

        for (double tick = 1d; tick < timeline.LastTick && !playback.Host.Stopped; tick += 0.3 + (1.9 * phase))
        {
            phase = (phase + 0.6180339887) % 1d;
            playback.AdvanceTo(tick, jumped: false, ViewGates.Drawn);
            timeline.PropsAt(tick, props);
            foreach (SceneProp prop in props)
            {
                if (playback.Host.Entities?.Get(prop.EntityIndex) is not { Projectile: not ProjectileKind.None } entity ||
                    playback.Host.Table?.TryGet(prop.EntityIndex, out EntityState? state) != true ||
                    !string.Equals(state?.ClassName, prop.ClassName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (counted.Add(entity))
                {
                    (int seen, int moving) = kinds.GetValueOrDefault((prop.ClassName, entity.Projectile));
                    bool hasVelocity = entity.InitialVelocity.Any(component => component != 0f);
                    kinds[(prop.ClassName, entity.Projectile)] = (seen + 1, moving + (hasVelocity ? 1 : 0));
                }

                if (entity.HidesItsModel(playback.Host.CurTime))
                {
                    hidden++;
                    continue;
                }

                ScenePose host = entity.Placed(prop.Pose);
                double delta = Math.Sqrt(
                    Math.Pow(host.X - prop.Pose.X, 2) + Math.Pow(host.Y - prop.Pose.Y, 2) + Math.Pow(host.Z - prop.Pose.Z, 2));
                compared++;

                // The spawn's newest sample is stamped at the creating packet's simulation time; time since it is the age.
                float age = playback.Host.CurTime - (entity.ProjectileSpawnTime ?? float.NegativeInfinity);
                int apart = delta > 0.01 ? 1 : 0;
                if (entity.Projectile is ProjectileKind.Grenade || age < SpawnWindow)
                {
                    young = (young.Count + 1, young.Differ + apart, Math.Max(young.Worst, delta));
                }
                else
                {
                    // As the door trace found (finding 118): past the newest sample the engine extrapolates and holds
                    // (`interpolatedvar.h:997-1025`), where the timeline does not. Counted apart from the rest.
                    double renderTime = ((playback.Host.ClientTick + playback.Host.DrawnTick - playback.Host.PlaybackTick)
                        * playback.Host.IntervalPerTick) - playback.Host.InterpolationAmount;
                    bool extrapolated = apart == 1 && (!entity.IsOnInterpolationList ||
                        (entity.WatcherOf(entity.Origin) is { Count: > 0 } watched && renderTime > watched.ChangeTimeAt(0)));
                    pastNewest += extrapolated ? 1 : 0;
                    old = (old.Count + 1, old.Differ + apart, old.Worst, old.Tick, old.Entity);
                    if (apart == 1 && !extrapolated && delta > old.Worst)
                    {
                        (old.Worst, old.Tick, old.Entity) = (delta, tick, prop.EntityIndex);
                        output.WriteLine(string.Create(
                            CultureInfo.InvariantCulture,
                            $"  inside: {prop.ClassName} {prop.EntityIndex} tick {tick:0.00} delta {delta:0.000} host {host.X:0.0} {host.Y:0.0} {host.Z:0.0} timeline {prop.Pose.X:0.0} {prop.Pose.Y:0.0} {prop.Pose.Z:0.0} age {age:0.00}"));
                    }
                }
            }
        }

        output.WriteLine($"{Path.GetFileName(path)}: {counted.Count} projectiles, {compared} poses compared, {hidden} frames hidden by DrawModel");
        foreach (((string name, ProjectileKind kind), (int seen, int moving)) in kinds.OrderBy(pair => pair.Key.Class, StringComparer.Ordinal))
        {
            output.WriteLine($"  {name} ({kind}): {seen} seen, {moving} with a non-zero m_vInitialVelocity");
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"within a second of spawn (and every plain grenade): {young.Count} poses, {young.Differ} apart by more than a hundredth, worst {young.Worst:0.000}"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"after: {old.Count} poses, {old.Differ} apart, {pastNewest} of them past the newest sample or off the list; worst of the rest {old.Worst:0.000} at tick {old.Tick:0.00} entity {old.Entity}"));
    }
}
