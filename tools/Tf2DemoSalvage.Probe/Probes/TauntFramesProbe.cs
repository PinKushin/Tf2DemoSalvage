using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The recorder frame by frame round a taunt: his camera, his sequences, the events they fire and whether his weapon is drawn (B1042).</summary>
/// <remarks>
/// **The question** is in which frame of a film each of them changes. The frames are a movie's, 1/30 s long unless told otherwise. **The control**: a run
/// over a whole taunt must fire events and hide the weapon, or its silence says nothing.
/// <code>
///   taunt-frames F:/Tf2DemoSalvage-lcor/b1042_soldier_taunt_2fort_pov.dem 312 340
/// </code>
/// </remarks>
public sealed class TauntFramesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "taunt-frames";

    /// <inheritdoc/>
    public string Summary => "the recorder's camera, sequences, events and weapon frame by frame: taunt-frames <demo> <fromTick> <toTick> [framesASecond]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 || DemoCorpus.Find(arguments[0], output) is not { } path || ProbeInstall.Game(output) is not { } game)
        {
            output.WriteLine("taunt-frames <demo> <fromTick> <toTick> [framesASecond], with the game installed");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        int from = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int to = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        float rate = arguments.Count > 3 ? float.Parse(arguments[3], CultureInfo.InvariantCulture) : 30f;
        IPlayerAppearance appearance = DemoAppearance.Ensure(DemoAppearance.None, demo: null, game, NullLogger.Instance);

        SceneImage? image = game.Archives.Read("scenes/scenes.image") is { Length: > 0 } bytes ? SceneImage.Read(bytes) : null;

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(
            file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp(), players: (game, appearance), ticksPerFrame: _ => 1f / (rate * 0.015f),
            scenes: name => image?.TauntFor(name, static _ => null)))
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            if (host.PlaybackTick < from || host.Entities is not { } list || list.Get(list.LocalPlayer) is not { } player)
            {
                continue;
            }

            string layers = string.Join(' ', (player.AnimState?.Slots.Layers ?? []).Where(static layer => layer.Sequence > 0)
                .Select(static layer => string.Create(CultureInfo.InvariantCulture, $"{layer.Sequence}@{layer.Cycle:0.000} by {layer.Weight:0.00}")));
            string scenes = string.Join(' ', list.All.Where(static entity => entity.Scene is not null)
                .Select(static entity => $"{Path.GetFileName(entity.Scene!.FileName)} playing {entity.Scene.IsPlayingBack}"));
            string fired = string.Join(' ', list.FiredEvents.Where(one => ReferenceEquals(one.Entity, player))
                .Select(static one => string.Create(CultureInfo.InvariantCulture, $"{one.Event.Id}@{one.Event.Cycle:0.000}")));
            ClientEntity? weapon = player.ActiveWeapon is { } held ? list.Get(held) : null;
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"tick {host.DrawnTick:0.00}\ttaunting {player.Conditions.Has(PlayerConditions.Taunting)}\tcamera {host.ThirdPersonView?.Offset.Length() ?? -1f:0.0}\t" +
                $"sequence {player.Sequence}@{player.Cycle[0]:0.000}\tscenes [{scenes}]\tgestures [{layers}]\tfired [{fired}]\tweapon {weapon?.ModelPath} drawn {weapon?.HasRenderHandle}"));
        }
    }
}
