using System;
using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A scene on an actor of a <see cref="StagedMatch"/>.</summary>
/// <param name="StartTick">The tick it starts.</param>
/// <param name="File">The scene file.</param>
/// <param name="Actor">The actor's entity.</param>
/// <param name="StoppedTick">The tick it stops, or null for one that plays on.</param>
internal sealed record StagedScene(int StartTick, string File, int Actor, int? StoppedTick = null);

/// <summary>The scenes and sounds a test states, answered at the tick the moment stands at as an open demo's client answers them.</summary>
internal sealed class StagedMatch(IReadOnlyList<StagedScene> scenes, IReadOnlyList<SceneSound> sounds)
{
    /// <summary>The sounds stated.</summary>
    public IReadOnlyList<SceneSound> Sounds => sounds;

    /// <summary>The tick the moment stands at (<see cref="SyntheticMatch.Info"/>).</summary>
    public int Tick { get; set; }

    /// <summary>The client's clock over the recording.</summary>
    public ClientClock Clock { get; init; } = ClientClock.None;

    /// <summary>What the faces are given (<see cref="FaceFeed.Of"/> for a demo).</summary>
    /// <param name="plans">Resolves a scene file.</param>
    /// <returns>The feed.</returns>
    public FaceFeed Feed(Func<string, SceneTaunt?> plans)
    {
        IReadOnlyList<FaceScene> Scenes(int actor) =>
        [
            .. from scene in scenes
               where scene.Actor == actor && scene.StartTick <= Tick && !(scene.StoppedTick <= Tick)
               let plan = plans(scene.File)
               where plan is not null
               let now = (Tick - scene.StartTick) * SyntheticMatch.IntervalPerTick
               select new FaceScene(plan, now, Math.Max(0f, now - SyntheticMatch.IntervalPerTick)),
        ];

        return new FaceFeed(Scenes, () => (sounds, Clock), SyntheticMatch.IntervalPerTick);
    }
}

/// <summary>
/// A moment of a match stated by a test — these players, these scenes, these sounds — wired to the scene as the
/// presenter wires a recording (D213).
/// </summary>
/// <remarks>
/// **What a real demo was being opened for, without the demo.** The face and cloak tests need one player in one state
/// and the two or three list entries that drive it; a thirty-minute match supplied those at a minute's decode each.
/// Here the test writes them down — from `moment-dump`, with the recording and tick named beside them — and everything
/// AFTER the demo's client is production's: <see cref="PlayerAppearances"/> resolving the scenes from the install's
/// <c>scenes.image</c> and the sentences from its sound caches, <see cref="MomentScene"/> building and posing.
///
/// **What this cannot say** is that the client produces those entries from the wire. That is the decode's own
/// suites' claim (`Core.Tests`, on <c>SyntheticDemo</c>) and the corpus suite's.
/// </remarks>
internal static class SyntheticMatch
{
    /// <summary>Every specimen here was recorded at 66.67 ticks a second.</summary>
    public const float IntervalPerTick = 0.015f;

    /// <summary>The appearance the presenter builds for a recording, from the shared install.</summary>
    /// <param name="match">What the test states; null for a match with no scene and no sound.</param>
    public static GameAppearance Appearance(StagedMatch? match = null)
    {
        GameAppearance? built = null;

        // The feed resolves its scenes through the appearance it is given to, as the host's plans are the install's.
        FaceFeed feed = (match ?? new StagedMatch([], [])).Feed(scene => built?.TauntForScene(scene));

        return built = (GameAppearance)new PlayerAppearances(NullLogger.Instance) { Demo = feed, Game = SharedGame.Content }
            .Ensure(NoAppearance.Instance);
    }

    /// <summary>A scene over a test's own model set, with the install's weapons and the given appearance.</summary>
    public static MomentScene Scene(EntityModelSet models, IPlayerAppearance appearance) =>
        new(models, new ViewmodelScene(), NullLogger.Instance)
        {
            Weapons = SharedGame.Content.Weapons,
            Appearance = appearance,
        };

    /// <summary>A third-person moment at a tick, as the viewer describes one to the scene.</summary>
    /// <param name="match">The match the moment is of, whose scenes then stand at the tick; null for one with none.</param>
    /// <param name="tick">The tick.</param>
    /// <param name="recorder">The recording's own player, for a specimen taken from a point-of-view demo; else none.</param>
    /// <param name="serverTime">
    /// The server's clock at that tick where the recording's differs from tick times interval — a server that had been
    /// up before the recording began — which is what a networked time such as a cloak's end is measured against.
    /// </param>
    public static MomentInfo Info(StagedMatch? match, int tick, int? recorder = null, float? serverTime = null)
    {
        if (match is not null)
        {
            match.Tick = tick;
        }

        return new(
            Tick: tick,
            CurrentTick: tick,
            FirstPerson: false,
            Followed: -1,
            EyeCamera: null,
            IntervalPerTick: IntervalPerTick,
            ViewmodelFieldOfView: 54f,
            Recorder: recorder)
        {
            ServerTime = serverTime ?? (tick * IntervalPerTick),
            Clock = match?.Clock ?? ClientClock.None,
        };
    }
}
