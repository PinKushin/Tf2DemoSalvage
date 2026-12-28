using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Every field of the props and players a tick holds under the given entity indices, as the demo hands them over.</summary>
/// <remarks>
/// **For writing a specimen down** (D213): a unit test builds its entity from measured constants rather than opening the
/// recording, and this is where the constants come from. The records print themselves, so nothing is chosen or renamed
/// here. With no entity it lists every index the tick holds, which is also the control: a tick inside a match lists
/// players.
///
/// <code>
///   moment-dump z1800 17318 573
/// </code>
/// </remarks>
public sealed class MomentDumpProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "moment-dump";

    /// <inheritdoc/>
    public string Summary => "every field of a tick's props and players by entity index: moment-dump <demo> <tick> [entity...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        PlayedDemo played = ProbeInstall.Play(File.ReadAllBytes(path), output);
        double tick = double.Parse(arguments[1], CultureInfo.InvariantCulture);
        HashSet<int> wanted = [.. arguments.Skip(2).Select(text => int.Parse(text, CultureInfo.InvariantCulture))];

        List<SceneProp> props = [];
        List<ScenePlayer> players = [];
        played.PropsAt(tick, props);
        played.PlayersAt(tick, players);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"tick {tick}: interval {played.IntervalPerTick}, recorder {played.RecorderEntityIndex}, " +
            $"{props.Count} props, {players.Count} players, server time " +
            $"{played.At((int)tick).CurTime:R}"));

        if (wanted.Count == 0)
        {
            output.WriteLine("players: " + string.Join(' ', players.Select(player => player.EntityIndex)));
            output.WriteLine("props: " + string.Join(' ', props.Select(prop => $"{prop.EntityIndex}:{prop.ClassName}")));
            return;
        }

        foreach (ScenePlayer player in players.Where(player => wanted.Contains(player.EntityIndex)))
        {
            output.WriteLine(player);
            output.WriteLine("  items: " + string.Join(" | ", player.Items ?? []));
            output.WriteLine("  gestures: " + string.Join(" | ", player.HostPose?.Layers ?? []));
        }

        // What drives a face: the scenes an entity acts in around this tick, and the sounds on it or spoken by it.
        foreach (ClientEntity entity in played.At((int)tick).Entities?.All ?? System.Linq.Enumerable.Empty<ClientEntity>())
        {
            if (entity.Scene is { IsPlayingBack: true } scene && scene.Actors.Any(wanted.Contains))
            {
                output.WriteLine(
                    $"scene {entity.Index} '{scene.FileName}' at {scene.Time:0.###} s of {scene.Plan?.Events.Count.ToString(CultureInfo.InvariantCulture) ?? "no file's"} events, "
                    + $"actors [{string.Join(", ", scene.Actors)}]");
                foreach (SceneChoreoEvent staged in scene.Plan?.Events ?? [])
                {
                    output.WriteLine($"  {staged}");
                }
            }
        }

        foreach (SceneSound sound in played.Sounds.Where(sound =>
            (wanted.Contains(sound.EntityIndex) || wanted.Contains(sound.SpeakerEntity)) && Math.Abs(sound.Tick - tick) <= 200))
        {
            output.WriteLine(sound);
        }

        for (int at = 0; at < played.Corpses.Count; at++)
        {
            if (played.Corpses[at] is { PlayerIndex: { } owner } corpse && wanted.Contains(owner) &&
                corpse.FirstTick <= tick && corpse.LastTick >= tick)
            {
                output.WriteLine($"corpse {at}: {corpse}");
            }
        }

        foreach (SceneProp prop in props.Where(prop => wanted.Contains(prop.EntityIndex)))
        {
            output.WriteLine(prop);

            if (prop.Pose.Beam is { } beam)
            {
                output.WriteLine("  beam ends: " + string.Join(' ', beam.Ends));
            }
        }
    }
}
