using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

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
/// <param name="Limbs">A corpse's own motion of each body, inches a second and degrees a second about its own axes (B1227); null for none.</param>
public sealed record CorpseSeed(
    RagdollBody Shape,
    (Vector3 Position, Quaternion Orientation)[] Start,
    (float X, float Y, float Z)? Force,
    int? ForceBone,
    (float X, float Y, float Z)? Velocity,
    bool Gib,
    (float X, float Y, float Z)? Spin,
    float RotationDampingScale,
    IReadOnlyList<(Vector3 Velocity, Vector3 Spin)>? Limbs = null);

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

    /// <summary>What each item hides of its wearer.</summary>
    public Func<IPlayerAppearance?>? Appearance { get; init; }

    /// <summary>What each worn item's own `GetSkin()` says.</summary>
    public Func<ItemSkin?>? Skins { get; init; }

    /// <summary>An install's.</summary>
    /// <param name="game">It.</param>
    /// <param name="geometry">A model's frames by its path, asked from any thread.</param>
    /// <param name="world"><see cref="World"/>.</param>
    /// <returns>It.</returns>
    public static CorpseBodies Of(GameContent game, Func<string, PropModels.ModelFrames?> geometry, Func<ShotWorld?>? world = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(geometry);

        ConcurrentDictionary<string, IReadOnlyList<PhysicsBreakPiece>> pieces = new(StringComparer.Ordinal);
        return new CorpseBodies
        {
            Geometry = geometry,
            ClassModels = () => game.Classes is { } classes ? classes.Model : null,
            Items = () => game.Weapons.Items,
            Appearance = () => new GameAppearance(game.Classes, Roles: null, game.Weapons.Items),
            Skins = () => game.Weapons.Skins,
            Gibs = model => pieces.GetOrAdd(model, asked => DemoModels.BreakPiecesOf(asked, game)),
            World = world,
        };
    }

    /// <summary>What a client dresses its dead from; null before the install is open.</summary>
    /// <remarks>
    /// Its body groups by the models' own files (<see cref="ClientEntityList.Install"/>), never by <see cref="Geometry"/>: that answers null for a model still
    /// on its way, and each corpse is dressed once.
    /// </remarks>
    internal CorpseWardrobe? Wardrobe(DemoHost host)
    {
        Func<IModelFacts?>? install = host.Entities?.Install;
        IModelFacts? files = install?.Invoke();

        if (ClassModels() is not { } classes || (install is not null && files is null))
        {
            return null;
        }

        IModelBodygroups parts = files is null ? NoBodygroups.Instance : new FileBodygroups(files);
        return new CorpseWardrobe(classes, Items?.Invoke(), Gibs, Appearance?.Invoke(), parts, Skins?.Invoke(), host.IntervalPerTick);
    }

    /// <summary>The loaded map to ask whether a falling hat would start in a wall; null before one, when none does.</summary>
    public Func<ShotWorld?>? World { get; init; }

    /// <summary>What falls off one of the dead, as it starts, asked of the loaded map (B1008).</summary>
    internal IReadOnlyList<SceneProp> Thrown(DemoHost host, SceneRagdoll dead, int first, ClientClock clock) => Thrown(
        dead, first, host.IntervalPerTick, clock,
        World?.Invoke() is { } at ? (owner, position, mins, maxs) => FlameTraces.InSolid(at, host, owner, position, mins, maxs) : null);

    /// <summary>
    /// What falls off one of the dead: `CreateWearableGibs` (`c_tf_player.cpp:1140-1151`), `CreatePlayerGibs`' second half (`:7508-7536`) and
    /// `DropWearable` (`:7542-7621`), B1008.
    /// </summary>
    /// <param name="dead">The corpse.</param>
    /// <param name="first">The number of the first.</param>
    /// <param name="interval">Seconds a tick.</param>
    /// <param name="clock">The client's clock.</param>
    /// <param name="inSolid">Whether a box stands in something solid, for an owner, a place and the box's corners; null for no map.</param>
    /// <returns>Each, in the order they are made; one whose model has no physics is among them and gets no body.</returns>
    internal IReadOnlyList<SceneProp> Thrown(
        SceneRagdoll dead, int first, float interval, ClientClock clock, Func<int, Vector3, Vector3, Vector3, bool>? inSolid)
    {
        if (dead.Gear is not { Count: > 0 } gear || Items?.Invoke() is not { } items || ClassModels() is not { } classes ||
            !RagdollProps.HasPieces(dead, classes, Gibs))
        {
            return [];
        }

        List<SceneProp> thrown = [];

        // `GetWearable( i )` from the first; the list is kept from the last, as the ones that stay on are walked.
        for (int item = gear.Count - 1; item >= 0; item--)
        {
            SceneWornItem worn = gear[item];
            if (worn.ItemDefinitionIndex is not { } definition || items.DropType(definition) != ItemSchema.DropTypeDrop)
            {
                continue;
            }

            (int vision, int weaponVision) = dead.GearVision ?? (0, 0);
            string model = worn.Vision is { } choices ? choices.Resolve(worn.Model, vision, weaponVision, worn.ParachuteActive) : worn.Model;
            if (Geometry(model) is not { } frames)
            {
                continue;
            }

            Vector3 at = RootOf(dead, model, classes, interval, clock);
            StudioBox box = frames.HeaderBounds;
            if (Reasonable(at) &&
                inSolid?.Invoke(dead.PlayerIndex ?? -1, at, new Vector3(box.MinX, box.MinY, box.MinZ), new Vector3(box.MaxX, box.MaxY, box.MaxZ)) is not true)
            {
                thrown.Add(RagdollProps.ThrownWearable(dead, worn, item, model, first + thrown.Count, at));
            }
        }

        return thrown;
    }

    /// <summary>`IsEntityPositionReasonable` (`baseentity_shared.h:291-298`): within `MAX_COORD_FLOAT` on every axis.</summary>
    private static bool Reasonable(Vector3 at) =>
        MathF.Abs(at.X) < MaximumCoordinate && MathF.Abs(at.Y) < MaximumCoordinate && MathF.Abs(at.Z) < MaximumCoordinate;

    private const float MaximumCoordinate = 16384f;

    /// <summary>How many men have been stood up to see where a hat was, on every thread.</summary>
    private int _standIns;

    /// <summary>
    /// Where a worn model's root bone was as its wearer died, on the model he was drawn as; where it shares no bone with him, his middle, which is a
    /// fast-culled merge's own origin (`c_baseanimating.cpp:5989-5993`). *Interpolated:* a standing man's.
    /// </summary>
    private Vector3 RootOf(SceneRagdoll dead, string model, Func<int, string?> classes, float interval, ClientClock clock)
    {
        // Two slots of the set's own, a new occupant each time: never a hat's own number, which one that was refused leaves for the next.
        const int WearerEntity = 1, ItemEntity = 2;
        int occupant = Interlocked.Increment(ref _standIns);
        string wearing = dead.Died?.ModelPath ?? RagdollAppearance.Of(dead, classes).Model ?? string.Empty;
        SceneProp wearer = new(
            WearerEntity, wearing, SceneModelKind.Studio, RagdollProps.AsHeStood(dead, wearing), ClassName: RagdollProps.RagdollClassName, SerialNumber: occupant);
        SceneProp item = new(
            ItemEntity, model, SceneModelKind.Studio, new ScenePose(), AttachedTo: WearerEntity, BoneMerged: true, SerialNumber: occupant, BoneMergeFastCull: true);

        EntityModelSet poser = Rent(wearer, dead.FirstTick, interval, clock);
        poser.Add([item], Geometry);
        Vector3? root = poser.WornRoot(wearer, item, clock.CurTickAt(dead.FirstTick) * (double)interval);
        _posers.Add(poser);
        return root ?? new Vector3(dead.Start.X, dead.Start.Y, dead.Start.Z + PlayerHull.CenterHeight(flags: null));
    }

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
        EntityModelSet poser = Rent(body, tick, interval, clock);
        CorpseSeed? seed = poser.SeedCorpse(body, clock.CurTickAt(tick) * (double)interval);
        _posers.Add(poser);
        return seed;
    }

    /// <summary>The hitboxes of a body and of what it wears, where they stand (`HitboxToWorldTransforms`), and where each entity does (B1303).</summary>
    /// <param name="body">The body.</param>
    /// <param name="worn">What follows it.</param>
    /// <param name="frame">The frame.</param>
    /// <returns>Those that have any.</returns>
    internal IReadOnlyList<(int Entity, Vector3 Origin, IReadOnlyList<ModelHitbox> Boxes)> Boxes(
        CorpseBody body, IReadOnlyList<SceneProp> worn, PhysicsFrame frame)
    {
        // One whose death animation still plays is no ragdoll, and stands as it plays.
        if ((body.Gib ? body.Standing() : body.Prop ?? body.Waiting) is not { } prop)
        {
            return [];
        }

        List<(int, Vector3, IReadOnlyList<ModelHitbox>)> found = [];
        EntityModelSet poser = Rent(prop, frame.Tick, frame.Interval, frame.Clock);
        List<SceneProp> posed = [prop, .. worn.Where(item => poser.HoldForTrace(item.ModelPath, Geometry))];
        poser.BeginTracePoses();

        // His death animation and how far it is, as the drawn one is given them (B1394).
        poser.Occupy(posed);

        if (poser.PoseForTrace(posed, Geometry, frame.CurTime))
        {
            Vector3 origin = new(prop.Pose.X, prop.Pose.Y, prop.Pose.Z);

            if (body is { Gib: false, Ragdoll: { } ragdoll })
            {
                poser.PoseByRagdoll(prop.EntityIndex, ragdoll);
                origin = ragdoll.State()[0].Position;
            }

            foreach (SceneProp one in posed)
            {
                if (poser.PosedHitboxes(one.EntityIndex) is { } on)
                {
                    found.Add((one.EntityIndex, origin, on.Boxes));
                }
            }
        }

        // Its bones were the ragdoll's: whoever has this one next seeds a corpse from its own pose.
        poser.ForgetEntities();
        _posers.Add(poser);
        return found;
    }

    private EntityModelSet Rent(SceneProp body, int tick, float interval, ClientClock clock)
    {
        EntityModelSet poser = Rent(body);
        poser.IntervalPerTick = interval;
        poser.CurrentTick = tick;
        poser.Corpses.Clock = clock;
        return poser;
    }

    private EntityModelSet Rent(SceneProp body)
    {
        EntityModelSet poser = _posers.TryTake(out EntityModelSet? kept) ? kept : new EntityModelSet { Geometry = Geometry };
        poser.Add([body], Geometry);
        return poser;
    }
}
