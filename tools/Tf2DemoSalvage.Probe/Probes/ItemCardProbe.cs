using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>A recorder's item card tick by tick: whom he watches, what the watched carries, what the card shows (B1358). Not for SourceTV, whose camera chooses whom.</summary>
public sealed class ItemCardProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "item-card";

    /// <inheritdoc/>
    public string Summary => "each change of the spectator's \"X is carrying\" card and of whom he watches: item-card <demo> <from> <to>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("item-card <demo> <from> <to>");
            return;
        }

        int from = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int to = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        GameContent game = ProbeInstall.Game(output);
        Dictionary<int, int> seen = [];
        TfItemWalk walk = default;
        string before = string.Empty;

        foreach ((DemoHost host, _) in HostTicks.Frames(path, game))
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            // From the demo's start, as the GUI walks: what it showed before `from` decides what comes next.
            HudState state = HudStates.For(host);

            walk.Step(state, state.ObserverTarget, TfItemWalk.TargetsChanged(seen, state.Players), game.Weapons.Items);

            string carried = string.Join(" ", (state.Player(state.ObserverTarget)?.Items ?? []).Select(item => $"{item.ClassName}:{item.DefinitionIndex}"));
            string now = $"gui {walk.GuiShown} mode {state.ObserverMode} watches {state.ObserverTarget} carrying [{carried}] card {(walk.Reloaded ? null : walk.Item?.Item.DefinitionIndex)}";

            if (now != before && host.PlaybackTick >= from)
            {
                output.WriteLine($"{host.PlaybackTick,7} {state.CurTime,9:F3} {now}");
            }

            before = now;
        }
    }
}
