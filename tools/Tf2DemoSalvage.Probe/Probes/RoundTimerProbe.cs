using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The rules the time panel reads and every `team_round_timer`, each time they change, with the time shown.</summary>
/// <remarks>
/// The control is `m_iTimerToShowInHUD`: a round-based map names a timer for the HUD, and that timer must be among those
/// read. A named timer missing from the list means the read is broken, not the demo. A map that names none (KOTH) makes
/// that control 0 of 0, so the ticks holding any timer are counted beside it: a timer entity every round map carries.
/// Either failing exits 1. Read off the demo player's host, one tick a frame (<see cref="HostTicks.Frames(string, Tf2DemoSalvage.Scene.GameContent)"/>, D283 group
/// B); before group H it read the timeline over every tick.
/// </remarks>
public sealed class RoundTimerProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "round-timer";

    /// <inheritdoc/>
    public string Summary => "the time panel's rules and each team_round_timer as they change, with the time shown: round-timer <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("round-timer <demo>");
            return;
        }

        string last = string.Empty;
        int named = 0;
        int found = 0;
        int ticks = 0;
        int withTimers = 0;

        foreach ((DemoHost host, TimelineFrame frame, bool landed) in HostTicks.Frames(path, ProbeInstall.Game(output)))
        {
            if (!landed)
            {
                continue;
            }

            int tick = host.PlaybackTick;
            SceneGameRules rules = frame.Rules;
            IReadOnlyList<SceneRoundTimer> timers = frame.RoundTimers ?? [];

            // The HUD's own server clock (`HudStates.For`'s `ServerTime`), on the recording server's interval.
            float curTime = (frame.ServerTick ?? tick) * HudStates.Interval(host.IntervalPerTick);
            ticks++;
            withTimers += timers.Count > 0 ? 1 : 0;

            if (rules.TimerToShowInHud != 0)
            {
                named++;
                found += timers.Any(timer => timer.EntityIndex == rules.TimerToShowInHud) ? 1 : 0;
            }

            string state = string.Create(
                CultureInfo.InvariantCulture,
                $"rules waiting {rules.WaitingForPlayers} setup {rules.Setup} overtime {rules.Overtime} stopwatch {rules.StopWatch} type {rules.GameType} koth {rules.Koth} summary {rules.ShowMatchSummary} hud timer {rules.TimerToShowInHud}; ")
                + string.Join("; ", timers.Select(timer => string.Create(
                    CultureInfo.InvariantCulture,
                    $"timer {timer.EntityIndex} state {timer.State} paused {timer.Paused} end {timer.EndTime} left {timer.TimeRemaining} max {timer.TimerMaxLength} hud {timer.ShowInHud} disabled {timer.Disabled}")));

            if (state == last)
            {
                continue;
            }

            last = state;
            SceneRoundTimer? shown = timers.FirstOrDefault(timer => timer.EntityIndex == rules.TimerToShowInHud) is { EntityIndex: > 0 } hud ? hud : null;
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"tick {tick,7} curtime {curTime:0.##} shows {(shown is { } s ? s.TimeRemainingAt(curTime).ToString("0.#", CultureInfo.InvariantCulture) : "-")}: {state}"));
        }

        output.WriteLine($"control: the named HUD timer was present on {found} of {named} ticks that named one; a timer was read on {withTimers} of {ticks} landed ticks");

        if (withTimers == 0 || found != named)
        {
            output.WriteLine("error: control failed: no timer read, or a named HUD timer missing.");
            Environment.ExitCode = 1;
        }
    }
}
