using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What binding player tracks' `ShouldInterpolate()` changes on screen (B891 merge forward, lead review item 4):
/// every player drawn over a window three times — as built, with every player-list track unbound (all four delegates
/// null, the state before the binding), and with every `CTFPlayer` refused outright as the positive control.
/// </summary>
/// <remarks>
/// Three timelines, so no cache of one reading reaches another. The drawn values compared are the player output's own:
/// origin, eyes, speed and the move parameters; a player drawn by one side only counts as differing. The control must
/// differ: if refusing every player changes nothing drawn, the comparison cannot see the binding and its zero says
/// nothing, and the probe prints CONTROL FAILED. The control overrides only the two listing delegates; the unbound
/// timeline nulls all four. Also printed: which classes the player list holds (it keeps every track with no model and
/// no item at its creation, not only players), whether the local slot holds a track, and that player's team and class.
/// </remarks>
public sealed class PlayerListingProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "player-listing";

    /// <inheritdoc/>
    public string Summary =>
        "players drawn with player tracks' ShouldInterpolate bound, unbound and refused (control): "
        + "player-listing <demo> <fromTick> <toTick> [framesPerTick]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("Usage: player-listing <demo> <fromTick> <toTick> [framesPerTick]");
            return;
        }

        byte[] bytes = File.ReadAllBytes(path);
        int from = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int to = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        int perTick = arguments.Count > 3 ? Math.Max(1, int.Parse(arguments[3], CultureInfo.InvariantCulture)) : 2;

        DemoTimeline bound = ProbeInstall.Timeline(bytes, output);
        DemoTimeline unbound = ProbeInstall.Timeline(bytes, output);
        DemoTimeline refused = ProbeInstall.Timeline(bytes, output);

        foreach (IGrouping<string, ScenePropTrack> group in bound.PlayerTracks
            .GroupBy(track => track.ClassName ?? "(none)")
            .OrderByDescending(group => group.Count()))
        {
            output.WriteLine(
                string.Create(CultureInfo.InvariantCulture, $"player list class {group.Key}: {group.Count()}"));
        }

        int? local = bound.RecorderEntityIndex;
        string localTracks = string.Join(
            ", ",
            bound.PlayerTracks.Where(track => track.EntityIndex == local).Select(track => track.ClassName ?? "(none)"));
        string held = localTracks.Length > 0 ? localTracks : "none";
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"local slot {local}, SourceTV {bound.IsSourceTv}, its player-list tracks: {held}"));

        List<ScenePlayer> atFrom = [];
        bound.PlayersAt(from, atFrom);
        string localPlayer = atFrom.Find(player => player.EntityIndex == local) is { } drawn
            ? string.Create(CultureInfo.InvariantCulture, $"team {drawn.Team}, drawn class {drawn.PlayerClass}")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"not drawn (dormant, hidden or no origin); recorder team {bound.RecorderTeamAt(from)}");
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"local player at {from}: {localPlayer}"));

        int asked = 0;
        int refusals = 0;

        foreach (ScenePropTrack track in bound.PlayerTracks)
        {
            if (track.ClassName != "CTFPlayer" || track.ShouldInterpolateAfterFrameAt is not { } settled)
            {
                continue;
            }

            // Per TICK, not per frame, and the predicate itself: production asks it only behind its own gate
            // (`CycleExcludedAt`, a sequence, `AnimatesPerFrame`), so this counts answers, not production's asks.
            for (int tick = Math.Max(from, track.FirstTick); tick <= Math.Min(to, track.EndTick); tick++)
            {
                asked++;
                refusals += settled(tick) ? 0 : 1;
            }
        }

        int dormantRows = 0;

        for (int tick = from; tick <= to; tick++)
        {
            dormantRows += bound.DormantPlayersAt(tick).Count;
        }

        foreach (ScenePropTrack track in unbound.PlayerTracks)
        {
            track.ShouldInterpolateAt = null;
            track.ShouldInterpolateAfterFrameAt = null;
            track.MoveChildrenStateSetAt = null;
            track.MoveChildrenStateChangesAfter = null;
        }

        foreach (ScenePropTrack track in refused.PlayerTracks.Where(track => track.ClassName == "CTFPlayer"))
        {
            track.ShouldInterpolateAt = static (_, _) => false;
            track.ShouldInterpolateAfterFrameAt = static _ => false;
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"per-tick predicate answers {asked}, refusals {refusals}, DormantPlayersAt rows {dormantRows}"));
        output.WriteLine("bound vs unbound: " + Compare(bound, unbound, from, to, perTick, out _));
        output.WriteLine(
            "bound vs refused (control, must differ): " + Compare(bound, refused, from, to, perTick, out bool seen));

        if (!seen)
        {
            output.WriteLine("CONTROL FAILED: comparison blind, the zero above says nothing");
        }
    }

    /// <summary>
    /// Every player drawn by two timelines over a window, compared; one drawn by one side only differs.
    /// </summary>
    private static string Compare(
        DemoTimeline left, DemoTimeline right, int from, int to, int perTick, out bool differs)
    {
        List<ScenePlayer> one = [];
        List<ScenePlayer> other = [];
        int compared = 0;
        int differing = 0;
        int oneSided = 0;
        float largest = 0f;
        string? first = null;

        for (int frame = from * perTick; frame <= to * perTick; frame++)
        {
            double tick = frame / (double)perTick;
            one.Clear();
            other.Clear();
            left.PlayersAt(tick, one);
            right.PlayersAt(tick, other);

            foreach (ScenePlayer a in one)
            {
                int found = other.FindIndex(candidate => candidate.EntityIndex == a.EntityIndex);

                if (found < 0)
                {
                    oneSided++;
                    first ??= string.Create(CultureInfo.InvariantCulture, $"{tick} entity {a.EntityIndex} left only");
                    continue;
                }

                compared++;
                float delta = Delta(a, other[found]);

                if (delta > 0f || float.IsNaN(delta))
                {
                    differing++;
                    // A NaN is counted but kept out of the largest, which Math.Max would otherwise make NaN for good.
                    largest = float.IsNaN(delta) ? largest : Math.Max(largest, delta);
                    first ??= string.Create(
                        CultureInfo.InvariantCulture, $"{tick} entity {a.EntityIndex} delta {delta}");
                }
            }

            foreach (ScenePlayer b in other.Where(
                b => !one.Exists(candidate => candidate.EntityIndex == b.EntityIndex)))
            {
                oneSided++;
                first ??= string.Create(CultureInfo.InvariantCulture, $"{tick} entity {b.EntityIndex} right only");
            }
        }

        differs = differing + oneSided > 0;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"compared {compared}, differing {differing}, one-sided {oneSided}, largest {largest}, "
            + $"first {first ?? "-"}");
    }

    /// <summary>The largest difference between two drawings of one player.</summary>
    private static float Delta(ScenePlayer a, ScenePlayer b)
    {
        float place = Math.Max(Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)), Math.Abs(a.Z - b.Z));
        float eyes = Math.Max(
            Math.Abs((a.EyePitch ?? 0f) - (b.EyePitch ?? 0f)),
            Math.Abs((a.EyeYaw ?? 0f) - (b.EyeYaw ?? 0f)));
        float motion = Math.Max(
            Math.Abs(a.Speed - b.Speed),
            Math.Max(Math.Abs(a.MoveX - b.MoveX), Math.Abs(a.MoveY - b.MoveY)));
        return Math.Max(place, Math.Max(eyes, motion));
    }
}
