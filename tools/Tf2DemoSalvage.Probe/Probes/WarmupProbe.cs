using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which recordings begin before their match does, for the panel of that time (`CHudTournament`, B1309).</summary>
public sealed class WarmupProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "warmup";

    /// <inheritdoc/>
    public string Summary => "how each demo stands at its start and after n more frames - tournament, waiting, ready, the recorder: warmup <n> <demo>...";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Game(output) is not { } game)
        {
            return;
        }

        int most = int.Parse(arguments[0], CultureInfo.InvariantCulture);

        for (int at = 1; at < arguments.Count; at++)
        {
            int frames = 0;

            foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(arguments[at], game))
            {
                if (frames++ is int frame && (frame == 60 || frame == most))
                {
                    HudState state = HudStates.For(host);

                    // `rules` is the control: a demo without them says nothing of its match.
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{Path.GetFileName(arguments[at])}  tick {host.PlaybackTick}  rules {state.Rules.Present}  sourcetv {state.IsHltv}  alive {state.Alive}  tournament {state.ConVars.GetBool("mp_tournament")}  readymode {state.ConVars.GetBool("mp_tournament_readymode")}  waiting {state.Rules.WaitingForPlayers}  awaits {state.Rules.AwaitingReadyRestart}  restart {state.Rules.RestartRoundTime:F1} of {state.CurTime:F1}  teams {state.Rules.TeamReady}"));
                }

                if (frames > most)
                {
                    break;
                }
            }
        }
    }
}
