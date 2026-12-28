using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>A `C_PhysPropClientside` of the map's, or a piece of one, at one moment.</summary>
[SharedByCopies]
public sealed record LooseProp
{
    /// <summary>Its number among all this client ever made, which it is drawn and struck under.</summary>
    public required int Number { get; init; }

    /// <summary>Its model.</summary>
    public required string Model { get; init; }

    /// <summary>`GetAbsOrigin()`.</summary>
    public required Vector3 Origin { get; init; }

    /// <summary>`GetAbsAngles()`, as the physics object has them.</summary>
    public required Quaternion Orientation { get; init; }

    /// <summary>What the map said of it; for a piece, of what it came from.</summary>
    public required ClientPropSpawn Spawn { get; init; }

    /// <summary>`m_nSkin`.</summary>
    public int Skin { get; init; }

    /// <summary>`m_iHealth`.</summary>
    public int Health { get; init; }

    /// <summary>`m_takedamage`: false for one with no health (`physpropclientside.cpp:358-365`).</summary>
    public bool TakesDamage { get; init; }

    /// <summary>`COLLISION_GROUP_DEBRIS`, a piece's, and not `COLLISION_GROUP_PUSHAWAY`.</summary>
    public bool Debris { get; init; }

    /// <summary>`m_fDeathTime`, on curtime; null for one that stays.</summary>
    public float? Dies { get; init; }

    /// <summary>The tick it was made.</summary>
    public int Tick { get; init; }

    /// <summary>The entity index it is drawn and struck under.</summary>
    public int Entity => ClientProps.FirstEntityIndex + (Number % ClientShells.Slots);
}

/// <summary>
/// The props a map leaves to each client (B1037): `C_PhysPropClientside` (`physpropclientside.cpp`), made at the level's start, settled by the
/// client's own physics (<see cref="ClientPhysics"/>), and moved and broken by what the client sees strike them.
/// </summary>
/// <remarks>
/// <code>
/// ImpactTrace (physpropclientside.cpp:537-601)    a blast: 500 times its trace through the middle; else 4000 along the shot where it struck, and
///                                                 "Impact" on it; then damage, a guess: 30 for DMG_BULLET alone, 50 for all else
/// PerformObstaclePushaway (obstacle_pushaway.cpp:283-334)   nothing in TF2 calls it, and sv_pushaway_clientside is 0: a player walks through one
/// </code>
///
/// *Not here:* `func_proprrespawnzone`, which none of the 244 maps installed has. The blood of `PROPINTER_WORLD_BLOODSPLAT`, which none of their
/// props has. One whose motion is off would leave what others strike behind as it broke: none installed can break.
/// </remarks>
public sealed class ClientProps
{
    /// <summary>Where their entity indices start, past everything a <see cref="ClientShells"/> throws.</summary>
    public const int FirstEntityIndex = ClientShells.FirstPropEntityIndex + ClientShells.Slots;

    /// <summary>`COLLISION_GROUP_DEBRIS` and `COLLISION_GROUP_PUSHAWAY` (`const.h`).</summary>
    private const int DebrisGroup = 1, PushAwayGroup = 17;

    /// <summary>`SOLID_VPHYSICS`.</summary>
    private const int Vphysics = 6;

    /// <summary>`DMG_BULLET`.</summary>
    internal const int DamageBullet = 1 << 1;

    /// <summary>`FADEOUT_TIME`.</summary>
    private const float FadeOut = 1f;

    /// <summary>`random`: in TF2 the one stream everything on the client draws from, here this class's own, as <see cref="ClientShells"/> has one.</summary>
    private readonly UniformRandomStream _random = new();

    /// <summary>Each one's physics object, by its number; none for one whose motion is off.</summary>
    private readonly Dictionary<int, IvpRagdoll> _bodies = [];

    private ClientPhysicsLevel? _level;
    private IvpRagdollWorld? _world;
    private int _numbered;

    /// <summary>Every one there is, oldest first, where it is now.</summary>
    private ImmutableArray<LooseProp> _props = [];

    /// <summary>The client's loose props now, oldest first.</summary>
    public IReadOnlyList<LooseProp> Props => _props;

    /// <summary>How many there are.</summary>
    public int Count => _props.Length;

    /// <summary>How many this client ever made.</summary>
    internal int EverMade => _numbered;

    /// <summary>Whether any is awake.</summary>
    public bool Moving => _bodies.Values.Any(static body => body.AnyAwake);

    /// <summary>What a host's client holds.</summary>
    /// <param name="host">The host, or null.</param>
    /// <returns>Its props; null with no host.</returns>
    public static ClientProps? Of(DemoHost? host) => ClientPhysics.Of(host)?.Props;

    /// <summary>Whether an entity index is one of theirs.</summary>
    /// <param name="entity">The index.</param>
    /// <returns>True for one.</returns>
    public static bool Is(int entity) => entity is >= FirstEntityIndex and < FirstEntityIndex + ClientShells.Slots;

    /// <summary>`RecreateAll` (`physpropclientside.cpp:178-186`), after the environment is made and before anything has moved in it.</summary>
    internal void RecreateAll(DemoHost host, ClientPhysicsLevel level, IvpRagdollWorld world)
    {
        (_level, _world) = (level, world);
        _bodies.Clear();
        _awake.Clear();
        _props =
        [
            .. level.Spawns.Where(spawn => level.Model(spawn.Model) is { } model && MapClientProps.Stays(spawn, model, host.ConVars) &&
                host.Precached(spawn.ModelName ?? spawn.Model)).Select(spawn => new LooseProp
            {
                Number = _numbered++,
                Model = spawn.Model,
                Origin = spawn.Origin,
                Orientation = Turned(spawn.Angles),
                Spawn = spawn,
                Skin = spawn.Skin,
                Health = spawn.Settings.Health,
                TakesDamage = spawn.Settings.Health != 0,
                Tick = host.PlaybackTick,
            }),
        ];

        foreach (LooseProp prop in _props)
        {
            if (level.Model(prop.Model)?.Body is not { } body)
            {
                continue;
            }

            if ((prop.Spawn.SpawnFlags & MapClientProps.MotionDisabled) != 0)
            {
                world.AddFixed(body, prop.Origin, prop.Orientation);
                continue;
            }

            IvpRagdoll made = IvpRagdoll.CreateLoose(world, body, prop.Origin, prop.Orientation);
            _bodies[prop.Number] = made;
            if ((prop.Spawn.SpawnFlags & MapClientProps.StartAsleep) != 0)
            {
                made.LeaveAsleep();
            }
        }
    }

    /// <summary>Those the last step left awake, by number.</summary>
    private readonly HashSet<int> _awake = [];

    /// <summary>
    /// Each active one's `VPhysicsUpdate` (`physics.cpp:449-468`): its place is its object's. One that lies still is where it was, so one a map puts to sleep
    /// is where the map says, and one that fell asleep in this step is asked once more.
    /// </summary>
    internal void AfterStep()
    {
        ImmutableArray<LooseProp>.Builder? moved = null;

        for (int index = 0; index < _props.Length; index++)
        {
            LooseProp prop = _props[index];
            if (!_bodies.TryGetValue(prop.Number, out IvpRagdoll? body))
            {
                continue;
            }

            if (body.AnyAwake)
            {
                _awake.Add(prop.Number);
            }
            else if (!_awake.Remove(prop.Number))
            {
                continue;
            }

            (Vector3 position, Quaternion orientation) = body.State()[0];
            if (position != prop.Origin || orientation != prop.Orientation)
            {
                moved ??= _props.ToBuilder();
                moved[index] = prop with { Origin = position, Orientation = orientation };
            }
        }

        _props = moved?.ToImmutable() ?? _props;
    }

    /// <summary>A shot or a swing that struck one: `C_PhysPropClientside::ImpactTrace` for all but a blast.</summary>
    /// <param name="host">The host firing it.</param>
    /// <param name="impact">The impact on it, whose effect `ImpactTrace` dispatches and is made already.</param>
    /// <remarks>
    /// The engine puts the force where `VectorMA( startpos, fraction, endpos - startpos )` says, short of what was struck: a point of the same
    /// line, so the same push and the same turn as the struck point's.
    /// </remarks>
    internal void Struck(DemoHost host, ShotImpact impact)
    {
        if (impact.Solid is { } solid && Is(solid.Entity) && Find(solid.Entity) is { } prop)
        {
            Vector3 end = Vector(impact.End);
            Vector3 along = end - Vector(impact.Start);

            if (along != Vector3.Zero && _bodies.TryGetValue(prop.Number, out IvpRagdoll? body))
            {
                body.ApplyForceOffset(Vector3.Normalize(along) * 4000f, end);
            }

            TakeDamage(host, prop, impact.DamageType == DamageBullet ? 30 : 50);
        }
    }

    /// <summary>Throws each a blast reaches (<see cref="Thrown"/>), 500 times its trace.</summary>
    /// <param name="host">The host firing it.</param>
    /// <param name="center">`m_vecOrigin`.</param>
    /// <param name="radius">`m_nRadius`.</param>
    /// <param name="magnitude">`m_nMagnitude`.</param>
    /// <param name="sees">Whether nothing stops a line from the first point to the second.</param>
    internal void Blast(DemoHost host, Vector3 center, int radius, int magnitude, Func<Vector3, Vector3, bool> sees)
    {
        // The enumerator gathers, and its destructor throws: one broken by an earlier throw is gone by its own turn, and its pieces are not thrown.
        foreach (LooseProp prop in _props)
        {
            if (Thrown(center, radius, magnitude, prop.Origin, sees) is { } thrown)
            {
                _bodies.GetValueOrDefault(prop.Number)?.ApplyForceCenter(thrown * 500f);
                TakeDamage(host, prop, (int)thrown.Length());
            }
        }
    }

    /// <summary>
    /// `C_TEExplosion::AffectRagdolls` (`c_te_explosion.cpp:166-174`, `:56-90`): what the blast's trace is for something at a place, `endpos` less
    /// `startpos`. Away from the blast by what is left of its force there, and from 32 below. A rocket's or a pipe's is another temp entity,
    /// `C_TETFExplosion`, which moves none.
    /// </summary>
    /// <param name="center">`m_vecOrigin`.</param>
    /// <param name="radius">`m_nRadius`.</param>
    /// <param name="magnitude">`m_nMagnitude`.</param>
    /// <param name="at">Where it stands.</param>
    /// <param name="sees">Whether nothing stops a line from the first point to the second.</param>
    /// <returns>It; null for one out of reach, or out of sight. Past the radius the force is below 0, so no box needs asking.</returns>
    internal static Vector3? Thrown(Vector3 center, int radius, int magnitude, Vector3 at, Func<Vector3, Vector3, bool> sees)
    {
        if (radius == 0 || magnitude == 0)
        {
            return null;
        }

        Vector3 away = at - center;
        float distance = away.Length();
        float force = magnitude - ((float)magnitude / radius * distance);
        if (force <= 1f || !sees(center, at))
        {
            return null;
        }

        return ((distance > 0f ? away / distance : Vector3.Zero) * force) + new Vector3(0f, 0f, 32f);
    }

    /// <summary>`OnTakeDamage`: "very simple version" (`physpropclientside.cpp:368-379`).</summary>
    private void TakeDamage(DemoHost host, LooseProp prop, int damage)
    {
        if (!prop.TakesDamage || Find(prop.Entity) is not { } now)
        {
            return;
        }

        now = now with { Health = now.Health - damage };
        _props = [.. _props.Select(one => one.Number == now.Number ? now : one)];

        if (now.Health <= 0)
        {
            Break(host, now);
        }
    }

    /// <summary>`Break` (`physpropclientside.cpp:437-480`), its pieces by `PropBreakableCreateAll` (`props_shared.cpp:882-1200`), then `Release`.</summary>
    private void Break(DemoHost host, LooseProp prop)
    {
        if (_level is not { } level)
        {
            return;
        }

        if (level.Model(prop.Model) is { } model && ClientPhysics.Of(host) is { } physics && physics.Breaks(host) is { Begins: true } count)
        {
            if (model.Pieces.Count > 0)
            {
                Burst(host, level, prop, model, count);
            }
            else if (prop.Spawn.Settings is { BreakableModel: { } section } settings)
            {
                Scatter(host, level, prop, model, level.Data.Pieces(section, settings.MaxBreakableSize), count);
            }
        }

        // Last, so that it is counted while its pieces are made.
        Release(prop);
    }

    /// <summary>`params.defBurstScale`: "set a burst of 100 for some movement".</summary>
    private const float DefaultBurst = 100f;

    /// <summary>The pieces its own model names (`props_shared.cpp:989-1094`).</summary>
    /// <remarks>
    /// *Not here:* `placementbone` and `motiondisabled`. Of the models TF2 installs, only Half-Life 2's gunship, strider and antlion name a bone, and
    /// only `shelf_props01`'s pieces are to stand still; no map has the client make one of those.
    /// </remarks>
    private void Burst(DemoHost host, ClientPhysicsLevel level, LooseProp prop, ClientPropModel model, ClientPhysics.PieceCount count)
    {
        IvpRagdoll? body = _bodies.GetValueOrDefault(prop.Number);
        Vector3 ours = model.PlacementOrigin ?? Vector3.Zero;

        foreach (PhysicsBreakPiece piece in model.Pieces)
        {
            string path = PhysicsModel.GibPath(piece.Model);

            // "Skip multiplayer pieces that should be spawning on the other dll", after those the server has not precached.
            if (piece.ServersOwn || !host.Precached(PhysicsModel.GibName(piece.Model)) || level.Model(path) is not { } made)
            {
                count.InAll();
                continue;
            }

            if (!count.Next())
            {
                break;
            }

            // A piece with a `placementOrigin` of its own is set down by the two together, and one with none by its maker's.
            Vector3 placed = made.PlacementOrigin is { } own ? own - ours : ours;
            Vector3 position = prop.Origin + Vector3.Transform(new Vector3(piece.Offset.X, piece.Offset.Y, piece.Offset.Z) - placed, prop.Orientation);
            Throw(
                host, prop, path, made, piece, position, prop.Orientation, prop.Skin > made.SkinFamilies ? 0 : prop.Skin,
                body?.VelocityAt(position) ?? Vector3.Zero, body?.Spin ?? Vector3.Zero, piece.Burst ?? DefaultBurst);
        }
    }

    /// <summary>"Then see if the propdata specifies any breakable pieces" (`props_shared.cpp:1096-1217`).</summary>
    /// <remarks>
    /// *Not the engine's:* no more turns than `cl_phys_props_max`, past which every one is refused. A stranger's `breakable_count` can be two thousand
    /// million, and TF2 would go through them all.
    /// </remarks>
    private void Scatter(
        DemoHost host, ClientPhysicsLevel level, LooseProp prop, ClientPropModel model, IReadOnlyList<string> pieces, ClientPhysics.PieceCount count)
    {
        int turns = Math.Min(prop.Spawn.Settings.BreakableCount, (int)MapClientProps.Number(MostCVar, host.Entities?.ClientConVars));
        for (int index = 0; index < turns && pieces.Count > 0 && count.InAll(); index++)
        {
            string piece = pieces[_random.RandomInt(0, pieces.Count - 1)];
            float fade = _random.RandomFloat(5f, 10f);

            // "Find a random point on the plane of the original's two largest axis"; the third is drawn too, between a half and a half.
            int flat = PropData.SmallestAxis(model.Size);
            Vector3 share = default;
            for (int axis = 0; axis < 3; axis++)
            {
                (float from, float to) = axis == flat ? (0.5f, 0.5f) : (0f, 1f);
                share[axis] = _random.RandomFloat(from, to);
            }

            Vector3 position = prop.Origin + Vector3.Transform(model.Mins + (share * model.Size), prop.Orientation);
            Vector3 away = position - prop.Origin;
            if (host.Precached(piece) && level.Model(piece) is { } made)
            {
                Throw(
                    host, prop, piece, made, new PhysicsBreakPiece(piece, Health: 1f, fade), position,
                    AlignBoxes(prop.Orientation, model.Size, made.Size), prop.Spawn.Settings.BreakableSkin,
                    away == Vector3.Zero ? away : Vector3.Normalize(away) * DefaultBurst, Vector3.Zero, burst: 0f);
            }
        }
    }

    internal const string MostCVar = "cl_phys_props_max";

    /// <summary>`AlignBoxes` (`props_shared.cpp:102-139`): a piece turned by quarters so that its longest sides lie along what it came from.</summary>
    /// <param name="turn">How that stands.</param>
    /// <param name="whole">Its box.</param>
    /// <param name="piece">The piece's.</param>
    /// <returns>How the piece does.</returns>
    internal static Quaternion AlignBoxes(Quaternion turn, Vector3 whole, Vector3 piece)
    {
        (int, int)? first = Quarter(ref whole, ref piece), second = Quarter(ref whole, ref piece);
        return Rotated(Rotated(turn, second), first);

        static (int, int)? Quarter(ref Vector3 whole, ref Vector3 piece)
        {
            (int along, int own) = (GreatestAxis(whole), GreatestAxis(piece));
            piece[own] = piece[along];
            whole[along] = piece[along] = 0f;
            return along == own ? null : (along, own);
        }

        // `MatrixRot90`: the second axis takes the first's place, and the first the second's the other way round.
        static Quaternion Rotated(Quaternion turn, (int To, int From)? quarter)
        {
            if (quarter is not { } by)
            {
                return turn;
            }

            Vector3[] axes = [Vector3.Transform(Vector3.UnitX, turn), Vector3.Transform(Vector3.UnitY, turn), Vector3.Transform(Vector3.UnitZ, turn)];
            (axes[by.To], axes[by.From]) = (axes[by.From], -axes[by.To]);
            return Quaternion.CreateFromRotationMatrix(new Matrix4x4(
                axes[0].X, axes[0].Y, axes[0].Z, 0f, axes[1].X, axes[1].Y, axes[1].Z, 0f, axes[2].X, axes[2].Y, axes[2].Z, 0f, 0f, 0f, 0f, 1f));
        }

        static int GreatestAxis(Vector3 of)
        {
            int greater = of.X > of.Y ? 0 : 1;
            return of[greater] > of.Z ? greater : 2;
        }
    }

    /// <summary>`BreakModelCreateSingle` (`physpropclientside.cpp:707-805`), and the burst its caller adds.</summary>
    private void Throw(
        DemoHost host, LooseProp from, string model, ClientPropModel made, PhysicsBreakPiece declared, Vector3 position, Quaternion turn, int skin,
        Vector3 velocity, Vector3 spin, float burst)
    {
        if (_level is not { } level || _world is not { } world || made.Body is not { } shape || ClientPhysics.Of(host)?.RoomFor(host) is not > 0)
        {
            return;
        }

        // `Initialize` reads the piece's own `prop_data`, whose health says whether it can be hurt; the piece's then stands.
        PropSettings own = new() { PhysicsMode = MapClientProps.Clientside };
        _ = level.Data.Parse(made.KeyValues.Span, ref own, made.Size);

        // `CopyFadeFrom`, then the piece's own where it is a range (`:734-746`, `:776-779`).
        (float Min, float Max) fades = declared.FadeDistances is (> 0f, _) && declared.FadeDistances.Max >= declared.FadeDistances.Min
            ? declared.FadeDistances
            : (from.Spawn.FadeMinDist, from.Spawn.FadeMaxDist);

        LooseProp piece = new()
        {
            Number = _numbered++,
            Model = model,
            Origin = position,
            Orientation = turn,

            // Its maker's effects too, and not its color.
            Spawn = from.Spawn with { Settings = own, FadeMinDist = fades.Min, FadeMaxDist = fades.Max, Color = (255, 255, 255, 255) },
            Skin = skin,

            // The health it has is a whole number, and whether it has one is asked of the file's (`:748-764`): one of a half is broken by the first blow.
            Health = (int)declared.Health,
            TakesDamage = own.Health != 0 && declared.Health.CompareTo(0f) != 0,
            Debris = true,
            Dies = declared.FadeTime > 0f ? host.CurTime + declared.FadeTime + FadeOut : null,
            Tick = host.PlaybackTick,
        };

        // "randomize velocity by 5%".
        Vector3 thrown = velocity * (1f + _random.RandomFloat(-0.025f, 0.025f));
        Vector3 away = position - from.Origin;
        if (away == Vector3.Zero)
        {
            away = Vector3.Transform((made.Mins + made.Maxs) / 2f, turn);
        }

        if (burst.CompareTo(0f) != 0 && away != Vector3.Zero)
        {
            thrown += Vector3.Normalize(away) * burst;
        }

        IvpRagdoll body = IvpRagdoll.CreateProp(world, shape, [(position, turn)]);
        body.AddVelocity(thrown, spin);
        _bodies[piece.Number] = body;
        _props = _props.Add(piece);
    }

    /// <summary>`ClientThink` (`physpropclientside.cpp:404-427`): one whose time is up is gone.</summary>
    internal void Fade(DemoHost host)
    {
        foreach (LooseProp prop in _props)
        {
            if (prop.Dies <= host.CurTime)
            {
                Release(prop);
            }
        }
    }

    private void Release(LooseProp prop)
    {
        _props = _props.RemoveAll(one => one.Number == prop.Number);
        _awake.Remove(prop.Number);
        if (_bodies.Remove(prop.Number, out IvpRagdoll? body))
        {
            body.Destroy();
        }
    }

    private LooseProp? Find(int entity)
    {
        foreach (LooseProp prop in _props)
        {
            if (prop.Entity == entity)
            {
                return prop;
            }
        }

        return null;
    }

    /// <summary>The index a physics object is drawn under.</summary>
    internal int? EntityOf(IvpRagdoll ragdoll)
    {
        foreach ((int number, IvpRagdoll body) in _bodies)
        {
            if (ReferenceEquals(body, ragdoll))
            {
                return FirstEntityIndex + (number % ClientShells.Slots);
            }
        }

        return null;
    }

    /// <summary>Where one is; null for an index that is none of theirs.</summary>
    internal Vector3? OriginOf(int entity) => Find(entity)?.Origin;

    private static Vector3 Vector((float X, float Y, float Z) point) => new(point.X, point.Y, point.Z);

    private static Quaternion Turned(Vector3 angles)
    {
        (float x, float y, float z, float w) = StudioBones.FromAngles(angles.X, angles.Y, angles.Z);
        return new Quaternion(x, y, z, w);
    }

    /// <summary>Adds them to a frame's props.</summary>
    /// <param name="into">The props.</param>
    /// <param name="seconds">The frame's `gpGlobals->curtime`, which a piece fades on.</param>
    public void Fill(ICollection<SceneProp> into, float seconds)
    {
        ArgumentNullException.ThrowIfNull(into);

        foreach (LooseProp prop in _props)
        {
            into.Add(Drawn(prop, seconds));
        }
    }

    /// <summary>One of them as the client's traces and its decals find it; null for an index that is none of theirs.</summary>
    /// <param name="entity">The index.</param>
    /// <returns>It.</returns>
    public SceneProp? PropAt(int entity) => Is(entity) && Find(entity) is { } prop ? Drawn(prop, float.NegativeInfinity) : null;

    /// <summary>What a trace can meet of them.</summary>
    /// <param name="into">The solids of the frame.</param>
    public void SolidsInto(ICollection<SceneProp> into) => Fill(into, float.NegativeInfinity);

    /// <summary>What a line can meet of them: those whose box, however it is turned, comes near it.</summary>
    /// <param name="from">The line's start.</param>
    /// <param name="to">Its end.</param>
    /// <param name="into">The solids.</param>
    internal void SolidsAlong(Vector3 from, Vector3 to, ICollection<SceneProp> into)
    {
        Vector3 along = to - from;
        float length = along.LengthSquared();

        foreach (LooseProp prop in _props)
        {
            float share = length > 0f ? Math.Clamp(Vector3.Dot(prop.Origin - from, along) / length, 0f, 1f) : 0f;
            if (_level?.Model(prop.Model) is { } model &&
                Vector3.DistanceSquared(prop.Origin, from + (along * share)) <= Vector3.Max(Vector3.Abs(model.Mins), Vector3.Abs(model.Maxs)).LengthSquared())
            {
                into.Add(Drawn(prop, float.NegativeInfinity));
            }
        }
    }

    /// <summary>`kRenderTransTexture`.</summary>
    private const int TransTexture = 2;

    /// <summary>Each as it was last handed over: one that lies still is the same thing every frame.</summary>
    private static readonly ConditionalWeakTable<LooseProp, SceneProp> Still = [];

    private SceneProp Drawn(LooseProp prop, float seconds)
    {
        if (prop.Dies - seconds < FadeOut)
        {
            return Made(prop, seconds);
        }

        if (!Still.TryGetValue(prop, out SceneProp? drawn))
        {
            drawn = Made(prop, seconds);
            Still.AddOrUpdate(prop, drawn);
        }

        return drawn;
    }

    private SceneProp Made(LooseProp prop, float seconds)
    {
        ClientPropModel? model = _level?.Model(prop.Model);
        Quaternion turn = prop.Orientation;
        (float pitch, float yaw, float roll) = ValveMatrix.MatrixAngles(StudioBones.FromQuaternion(
            (turn.X, turn.Y, turn.Z, turn.W), (prop.Origin.X, prop.Origin.Y, prop.Origin.Z)));
        bool fading = prop.Dies is { } dies && dies - seconds < FadeOut;
        int group = prop.Debris ? DebrisGroup : PushAwayGroup;

        return new SceneProp(
            prop.Entity,
            prop.Model,
            SceneModelKind.Studio,
            new ScenePose
            {
                X = prop.Origin.X,
                Y = prop.Origin.Y,
                Z = prop.Origin.Z,
                Pitch = pitch,
                Yaw = yaw,
                Roll = roll,
                Skin = prop.Skin,
                RenderColor = (prop.Spawn.Color.R, prop.Spawn.Color.G, prop.Spawn.Color.B),
                RenderAlpha = fading ? (byte)Math.Clamp((prop.Dies!.Value - seconds) / FadeOut * 256f, 0f, 255f) : prop.Spawn.Color.A,
                RenderMode = fading ? TransTexture : 0,
                FadeMinimumDistance = prop.Spawn.FadeMinDist,
                FadeMaximumDistance = prop.Spawn.FadeMaxDist,
                FadeScale = prop.Spawn.FadeScale,
                NoShadow = prop.Spawn.CastsNoShadow,
                NoReceiveShadow = prop.Spawn.TakesNoShadow,
            },
            ClassName: "C_PhysPropClientside",
            FirstTick: prop.Tick,
            SerialNumber: prop.Number / ClientShells.Slots)
        {
            Collision = model is null
                ? null
                : new SceneCollision(Vphysics, 0, group)
                {
                    Mins = (model.Mins.X, model.Mins.Y, model.Mins.Z),
                    Maxs = (model.Maxs.X, model.Maxs.Y, model.Maxs.Z),
                },
        };
    }
}
