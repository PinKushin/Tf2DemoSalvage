using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What binding player tracks' `ShouldInterpolate()` changes on screen (B891 merge forward, lead review item 4): every
/// player drawn over a window, once as built and once with each `CTFPlayer` track unbound — the predicate answering true,
/// as before the binding — with the per-frame refusals the bound one made counted as the control.
/// </summary>
/// <remarks>
/// Two timelines, so no cache of one reading reaches the other. The drawn values compared are the player output's own:
/// origin, eyes, speed and the move parameters. A refusal count of zero would mean the instrument never asked about a
/// player the binding refuses, and an unchanged output would then say nothing.
/// </remarks>
public sealed class PlayerListingProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "player-listing";

    /// <inheritdoc/>
    public string Summary =>
        "players drawn with player tracks' ShouldInterpolate bound vs unbound, and the bound refusals: player-listing <demo> <fromTick> <toTick> [framesPerTick]";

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
        int refusals = 0;
        int asked = 0;
        int dormantPoses = 0;
        int hiddenPoses = 0;
        int dormantPlayers = 0;

        foreach (ScenePropTrack track in bound.PlayerTracks)
        {
            if (track.ClassName != "CTFPlayer" || track.ShouldInterpolateAfterFrameAt is not { } settled)
            {
                continue;
            }

            for (int tick = Math.Max(from, track.FirstTick); tick <= Math.Min(to, track.EndTick); tick++)
            {
                asked++;
                refusals += settled(tick) ? 0 : 1;
                dormantPoses += track.StatedAt(tick) is { OutOfPvs: true } ? 1 : 0;
                hiddenPoses += track.StatedAt(tick) is { Hidden: true } ? 1 : 0;
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"entity {track.EntityIndex} ticks {track.FirstTick}-{track.EndTick} hidden at {from}: {track.StatedAt(from)?.Hidden} listed at {from}: {settled(from)}"));
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"recorder {bound.RecorderEntityIndex}, SourceTV {bound.IsSourceTv}"));

        for (int tick = from; tick <= to; tick++)
        {
            dormantPlayers += bound.DormantPlayersAt(tick).Count;
        }

        foreach (ScenePropTrack track in unbound.PlayerTracks)
        {
            if (track.ClassName == "CTFPlayer")
            {
                track.ShouldInterpolateAt = null;
                track.ShouldInterpolateAfterFrameAt = null;
            }
        }

        List<ScenePlayer> one = [];
        List<ScenePlayer> other = [];
        int compared = 0;
        int differing = 0;
        float largest = 0f;
        string? first = null;

        for (int frame = from * perTick; frame <= to * perTick; frame++)
        {
            double tick = frame / (double)perTick;
            one.Clear();
            other.Clear();
            bound.PlayersAt(tick, one);
            unbound.PlayersAt(tick, other);

            foreach (ScenePlayer a in one)
            {
                int found = other.FindIndex(candidate => candidate.EntityIndex == a.EntityIndex);

                if (found < 0)
                {
                    continue;
                }

                ScenePlayer b = other[found];
                compared++;
                float delta = Math.Max(
                    Math.Max(Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)), Math.Abs(a.Z - b.Z)),
                    Math.Max(
                        Math.Max(Math.Abs((a.EyePitch ?? 0f) - (b.EyePitch ?? 0f)), Math.Abs((a.EyeYaw ?? 0f) - (b.EyeYaw ?? 0f))),
                        Math.Max(Math.Abs(a.Speed - b.Speed), Math.Max(Math.Abs(a.MoveX - b.MoveX), Math.Abs(a.MoveY - b.MoveY)))));

                if (delta > 0f)
                {
                    differing++;
                    largest = Math.Max(largest, delta);
                    first ??= string.Create(CultureInfo.InvariantCulture, $"{tick} entity {a.EntityIndex} delta {delta}");
                }
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"per-frame asks {asked}, bound refusals {refusals}, dormant poses {dormantPoses}, hidden poses {hiddenPoses}, DormantPlayersAt rows {dormantPlayers}; players compared {compared}, differing {differing}, largest {largest}, first {first ?? "-"}"));
    }
}
