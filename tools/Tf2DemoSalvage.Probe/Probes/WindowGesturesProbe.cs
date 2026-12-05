using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// One entity's sampled gestures, tick by tick, from a whole timeline and from the viewer's window over the same span (B876):
/// which ticks differ, and how.
/// </summary>
/// <remarks>
/// The window is the viewer's own (`WindowCache.SpacingTicks`, the watcher's interp, the install's facts). The control: the
/// count of ticks where the entity has a sample in each, printed beside the differences — a window that answers nothing
/// differs nowhere.
/// <code>
///   window-gestures z1800 17 1198 1340
/// </code>
/// </remarks>
public sealed class WindowGesturesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "window-gestures";

    /// <inheritdoc/>
    public string Summary => "B876: an entity's gestures from a whole timeline against the viewer's window: window-gestures <demo> <entity> <from> <through>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 4 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        int entity = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int from = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        int through = int.Parse(arguments[3], CultureInfo.InvariantCulture);
        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline whole = ProbeInstall.Timeline(file, game);
        TimelineWindows walk = TimelineWindows.Walk(file, WindowCache.SpacingTicks(whole.IntervalPerTick),new WindowSettings(ProbeInstall.Interp()), game.ClassAnimation, ProbeInstall.LevelFacts(file, game))
            ?? throw new InvalidDataException("no data tables");
        DemoTimeline window = walk.Window(from, through);
        List<ScenePlayer> players = [];
        int sampled = 0;
        int differ = 0;

        string? Gestures(DemoTimeline timeline, int tick)
        {
            timeline.PlayersAt(tick, players);

            return players.FirstOrDefault(player => player.EntityIndex == entity) is { EntityIndex: > 0 } found
                ? string.Join("; ", (found.Gestures ?? []).Select(static gesture => gesture.ToString()))
                : null;
        }

        for (int tick = from; tick <= through; tick++)
        {
            string? expected = Gestures(whole, tick);
            string? got = Gestures(window, tick);

            sampled += expected is not null && got is not null ? 1 : 0;

            if (expected != got)
            {
                differ++;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{tick}: whole [{expected}]{Environment.NewLine}{tick}: window [{got}]"));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"entity {entity}, ticks {from}-{through}: sampled in both at {sampled}, differing at {differ}; walk checkpoints {string.Join(' ', walk.Ticks.Take(4))}"));
    }
}
