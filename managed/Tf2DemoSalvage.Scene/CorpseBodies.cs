using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a corpse, a gib or a thrown prop starts its physics as.</summary>
/// <param name="Shape">Its bodies and joints.</param>
/// <param name="Start">Where each stands, from the pose of the dead (`GetRagdollInitBoneArrays`), or where the piece was made.</param>
/// <param name="Force">The killing blow, `m_vecForce`, an impulse in kg·in/s.</param>
/// <param name="ForceBone">Which body it landed on, `m_nForceBone`.</param>
/// <param name="Velocity">What a corpse carried, `m_vecRagdollVelocity`; for a piece, its throw.</param>
/// <param name="Gib">Whether it is a physics prop of `BreakModelCreateSingle`'s, thrown with `AddVelocity`, and no corpse (B409).</param>
/// <param name="Spin">A piece's turn, degrees a second about its own axes.</param>
/// <param name="RotationDampingScale">A decapitated head's extra rotational damping, 6, or 1 (B746).</param>
public sealed record CorpseSeed(
    RagdollBody Shape,
    (Vector3 Position, Quaternion Orientation)[] Start,
    (float X, float Y, float Z)? Force,
    int? ForceBone,
    (float X, float Y, float Z)? Velocity,
    bool Gib,
    (float X, float Y, float Z)? Spin,
    float RotationDampingScale);

/// <summary>What the bodies of the dead are made of, from the install and the map's models: read by every client's host, on whichever thread it runs.</summary>
[SharedByCopies]
public sealed class CorpseBodies
{
    /// <summary>The models that pose a corpse as it falls, one to a thread at a time; what each holds of an earlier corpse is that corpse's.</summary>
    private readonly ConcurrentBag<EntityModelSet> _posers = [];

    /// <summary>A model's frames by its path, read only.</summary>
    public required Func<string, PropModels.ModelFrames?> Geometry { get; init; }

    /// <summary>The class table; null before the install is open.</summary>
    public required Func<Func<int, string?>?> ClassModels { get; init; }

    /// <summary>The item schema.</summary>
    public Func<ItemSchema?>? Items { get; init; }

    /// <summary>A class model's break list.</summary>
    public Func<string, IReadOnlyList<PhysicsBreakPiece>>? Gibs { get; init; }

    /// <summary>An install's.</summary>
    /// <param name="game">It.</param>
    /// <param name="geometry">A model's frames by its path, asked from any thread.</param>
    /// <returns>It.</returns>
    public static CorpseBodies Of(GameContent game, Func<string, PropModels.ModelFrames?> geometry)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(geometry);

        ConcurrentDictionary<string, IReadOnlyList<PhysicsBreakPiece>> pieces = new(StringComparer.Ordinal);
        return new CorpseBodies
        {
            Geometry = geometry,
            ClassModels = () => game.Classes is { } classes ? classes.Model : null,
            Items = () => game.Weapons.Items,
            Gibs = model => pieces.GetOrAdd(model, asked => DemoModels.BreakPiecesOf(asked, game)),
        };
    }

    /// <summary>One corpse's bodies as they start: its own, or each of its pieces with its `fadetime`.</summary>
    internal IReadOnlyList<(SceneProp Body, float FadeTime)> Of(DemoHost host, int corpse, ClientClock clock) =>
        ClassModels() is { } classes
            ? RagdollProps.BodiesOf(host.Corpses.All, corpse, classes, Items?.Invoke(), Gibs, host.IntervalPerTick, clock)
            : [];

    /// <summary>How long a corpse plays its death animation before it is a ragdoll, in seconds; null for one that plays none.</summary>
    internal float? DeathSeconds(SceneProp body)
    {
        if (body.DeathSequence is not { Length: > 0 } death)
        {
            return null;
        }

        EntityModelSet poser = Rent(body);
        float? lasts = poser.SequenceSeconds(body.ModelPath, death);
        _posers.Add(poser);
        return lasts;
    }

    /// <summary>What a body starts as; null for one whose model has no ragdoll, or is not loaded.</summary>
    /// <param name="body">It.</param>
    /// <param name="tick">The tick it starts at.</param>
    /// <param name="interval">Seconds a tick.</param>
    /// <param name="clock">The client's clock.</param>
    internal CorpseSeed? Seed(SceneProp body, int tick, float interval, ClientClock clock)
    {
        EntityModelSet poser = Rent(body);
        poser.IntervalPerTick = interval;
        poser.CurrentTick = tick;
        poser.Corpses.Clock = clock;
        CorpseSeed? seed = poser.SeedCorpse(body, clock.CurTickAt(tick) * (double)interval);
        _posers.Add(poser);
        return seed;
    }

    private EntityModelSet Rent(SceneProp body)
    {
        EntityModelSet poser = _posers.TryTake(out EntityModelSet? kept) ? kept : new EntityModelSet { Geometry = Geometry };
        poser.Add([body], Geometry);
        return poser;
    }
}
