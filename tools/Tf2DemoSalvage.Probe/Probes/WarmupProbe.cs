using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which recordings have the time before a match, and its countdown (`CHudTournament`, B1309).</summary>
public sealed class WarmupProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "warmup";

    /// <inheritdoc/>
    public string Summary => "how each demo stands before its match in its first n frames, at frame 60 and as the countdown changes - warmup <n> <demo>...";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || !int.TryParse(arguments[0], CultureInfo.InvariantCulture, out int most) || ProbeInstall.Game(output) is not { } game)
        {
            output.WriteLine(Summary);
            return;
        }

        for (int at = 1; at < arguments.Count; at++)
        {
            int frames = 0, seconds = 0;

            foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(arguments[at], game))
            {
                HudState state = HudStates.For(host);
                int left = TfHudTournament.SecondsToStart(state);

                if (frames++ == 60 || left != seconds)
                {
                    seconds = left;

                    // `rules` is the control: a demo without them says nothing of its match.
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Path.GetFileName(arguments[at])}  tick {host.PlaybackTick}  rules {state.Rules.Present}  sourcetv {state.IsHltv}  alive {state.Alive}  tournament {state.ConVars.GetBool("mp_tournament")}  readymode {state.ConVars.GetBool("mp_tournament_readymode")}  waiting {state.Rules.WaitingForPlayers}  awaits {state.Rules.AwaitingReadyRestart}  seconds {left}  teams {state.Rules.TeamReady}"));
                }

                if (frames > most)
                {
                    break;
                }
            }
        }
    }
}
