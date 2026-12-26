using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a map gives the client's loose props: which there are, and what they lie on.</summary>
/// <param name="Spawns">Those kept (<see cref="MapClientProps.Read"/>), in the map's order.</param>
/// <param name="Model">A model by its path.</param>
/// <param name="Data">`scripts/propdata.txt`.</param>
/// <param name="Worlds">Environments with the map in them.</param>
public sealed record ClientPropWorld(
    ImmutableArray<ClientPropSpawn> Spawns, Func<string, ClientPropModel?> Model, PropData Data, FreshWorlds Worlds)
{
    /// <summary>A map's, as its level starts.</summary>
    /// <param name="map">The map's bytes.</param>
    /// <param name="collide">Its collide.</param>
    /// <param name="read">Reads a game file, null for one absent.</param>
    /// <param name="surfaces">The game's surfaces.</param>
    /// <param name="conVar">The watcher's cvars; null for their defaults.</param>
    /// <param name="log">Where what is kept, and what is not carried, is reported.</param>
    /// <returns>It.</returns>
    /// <remarks>
    /// Its brush entities are left out of the environment: the client makes a physics object of the world, the terrain and the static props
    /// (`PhysicsLevelInit`, `physics.cpp:163-187`), and of a brush entity none, so a prop on a `func_brush` falls through it.
    /// </remarks>
    public static ClientPropWorld Of(
        ReadOnlyMemory<byte> map, IvpMapWorld.Collide collide, Func<string, byte[]?> read, VphysicsSurfaceProps surfaces,
        Func<string, string?>? conVar, ILogger log)
    {
        ArgumentNullException.ThrowIfNull(collide);
        ArgumentNullException.ThrowIfNull(read);

        Func<string, byte[]?> open = PakFile.ReadFrom(map).AheadOf(read);
        ConcurrentDictionary<string, ClientPropModel?> models = new(StringComparer.OrdinalIgnoreCase);
        PropData data = PropData.Read(open);
        IReadOnlyList<BspEntity> entities = BspEntities.ReadFrom(map);
        ImmutableArray<ClientPropSpawn> all = MapClientProps.Read(entities, Model, data, conVar);
        ImmutableArray<ClientPropSpawn> kept = all.RemoveAll(static prop => prop.Refusal != ClientPropRefusal.None);
        int zones = MapClientProps.Zones(entities);

        log.LogInformation("{Message}", string.Create(CultureInfo.InvariantCulture, $"{kept.Length} of the map's {all.Length} loose props are the client's"));
        if (zones > 0)
        {
            log.LogWarning("{Message}", string.Create(CultureInfo.InvariantCulture, $"{zones} func_proprrespawnzone: props they would put back stay where they are"));
        }

        return new ClientPropWorld(kept, Model, data, new FreshWorlds(IvpMapWorld.Factory(collide with { BrushEntities = [] }, surfaces)));

        ClientPropModel? Model(string path) => models.GetOrAdd(path, asked => ClientPropModel.Read(asked, open, log));
    }
}

/// <summary>Environments with nothing in them but the map, one kept made ahead of the next to need it: making one is a stutter.</summary>
/// <param name="make">Makes one, for a step in seconds.</param>
public sealed class FreshWorlds(Func<float, IvpRagdollWorld> make)
{
    private readonly Lock _gate = new();
    private Task<IvpRagdollWorld>? _next;
    private float _step;

    /// <summary>Takes one, which nobody else has.</summary>
    /// <param name="step">`gpGlobals->interval_per_tick`.</param>
    /// <returns>It.</returns>
    public IvpRagdollWorld Take(float step)
    {
        Task<IvpRagdollWorld>? ready;

        lock (_gate)
        {
#pragma warning disable S1244 // One made for another step is no use, and the step is the demo's own number.
            ready = _step == step ? _next : null;
#pragma warning restore S1244
            _step = step;
            _next = Task.Run(() => make(step));
        }

        return ready?.GetAwaiter().GetResult() ?? make(step);
    }
}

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

    /// <summary>`IsAsleep()`, as the environment it is next put in finds it.</summary>
    public bool Asleep { get; init; }

    /// <summary>How fast it goes and turns as the environment it is next put in finds it (<see cref="ClientProps"/>).</summary>
    public (Vector3 Velocity, Vector3 Spin) Going { get; init; }

    /// <summary>`EnableMotion( false )`: nothing moves it.</summary>
    public bool Fixed { get; init; }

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
/// client's own physics, and moved and broken by what the client sees strike them.
/// </summary>
/// <remarks>
/// <code>
/// OnRenderStart (cdll_client_int.cpp:2206-2218)   SimulateEntities; PhysicsSimulate; engine->FireEvents, the shots; tempents->Update
/// CPhysicsSystem::PhysicsSimulate (physics.cpp:427-479)   Simulate( frametime ); every active object's VPhysicsUpdate: its place is the object's
/// ImpactTrace (physpropclientside.cpp:537-601)    a blast: 500 times its trace through the middle; else 4000 along the shot where it struck, and
///                                                 "Impact" on it; then damage, a guess: 30 for DMG_BULLET alone, 50 for all else
/// PerformObstaclePushaway (obstacle_pushaway.cpp:283-334)   nothing in TF2 calls it, and sv_pushaway_clientside is 0: a player walks through one
/// </code>
///
/// **What it holds is small and copied with the host; the physics environment is not.** An environment is the map and thousands of pair
/// records, so a copy of the host carries how everything was when the environment started and every frame and blow since, and the first to need
/// the environment plays those again. The environment is deterministic, so that lands where the playthrough's did, to the bit (D270). *Above
/// Valve*: once all lie still, or after <see cref="Longest"/>, the environment is let go and a fresh one takes them as they are, which is what
/// lets a seek start there too; TF2 keeps one for the level (`docs/ABOVE-VALVE.md`).
///
/// *Not here:* a corpse or a gib against one of these, which TF2 lets collide (`gamerules.cpp:692-696`): corpses live in an environment of their
/// own (<see cref="CorpsePhysics"/>). `func_proprrespawnzone`, which none of the 244 maps installed has. The blood of
/// `PROPINTER_WORLD_BLOODSPLAT`, which none of their props has.
/// </remarks>
/// <param name="world">The loaded map's; null before a map, when there is nothing.</param>
public sealed class ClientProps(Func<ClientPropWorld?> world) : IClientFrameStep
{
    /// <summary>Where their entity indices start, past everything a <see cref="ClientShells"/> throws.</summary>
    public const int FirstEntityIndex = ClientShells.FirstPropEntityIndex + ClientShells.Slots;

    /// <summary>`COLLISION_GROUP_DEBRIS` and `COLLISION_GROUP_PUSHAWAY` (`const.h`).</summary>
    private const int DebrisGroup = 1, PushAwayGroup = 17;

    /// <summary>`SOLID_VPHYSICS`.</summary>
    private const int Vphysics = 6;

    /// <summary>`DMG_BULLET`.</summary>
    private const int DamageBullet = 1 << 1;

    /// <summary>`FADEOUT_TIME`.</summary>
    private const float FadeOut = 1f;

    /// <summary>The environment each client plays now, which no copy of it takes along.</summary>
    private static readonly ConditionalWeakTable<ClientProps, Playing> Environments = [];

    /// <summary>`random`, the client's own stream.</summary>
    private readonly UniformRandomStream _random = new();

    private bool _made;
    private int _numbered;

    /// <summary>Every one there is, oldest first, where it is now.</summary>
    private ImmutableArray<LooseProp> _props = [];

    /// <summary>Those of them the environment started with, as they were then.</summary>
    private ImmutableArray<LooseProp> _rest = [];

    /// <summary>What has happened since it started, the newest first; null while they lie still.</summary>
    private Since? _since;

    /// <summary>How long it has run, in seconds.</summary>
    private float _ran;

    /// <summary>Whether it is another than the level's first.</summary>
    private bool _again;

    /// <summary>
    /// How long one runs before the next takes over from it, in seconds: something wedged may never lie still, and a seek plays again all that has
    /// happened since its start.
    /// </summary>
    private const float Longest = 30f;

    /// <summary>Whether anything may still move.</summary>
    private bool _moving;

    /// <summary>The client's loose props now, oldest first.</summary>
    public IReadOnlyList<LooseProp> Props => _props;

    /// <summary>Whether any may still move.</summary>
    public bool Moving => _moving;

    /// <summary>`CPhysicsSystem::m_impactSounds`: what this frame heard strike, merged as it came (`physics.cpp:421-424`).</summary>
    private readonly List<PhysicsImpactSound> _struck = [];

    /// <summary>`IPhysicsCollisionEvent::Friction` of this frame.</summary>
    private readonly List<CorpseFriction> _scraped = [];

    /// <summary>What this frame heard strike, which `PlayImpactSounds` plays from the back.</summary>
    public IReadOnlyList<PhysicsImpactSound> Impacts => _struck;

    /// <summary>What this frame heard slide.</summary>
    public IReadOnlyList<CorpseFriction> Frictions => _scraped;

    /// <summary>What a host's client holds.</summary>
    /// <param name="host">The host, or null.</param>
    /// <returns>Its props; null with no host.</returns>
    public static ClientProps? Of(DemoHost? host) => host?.Entities?.LooseProps as ClientProps;

    /// <summary>Whether an entity index is one of theirs.</summary>
    /// <param name="entity">The index.</param>
    /// <returns>True for one.</returns>
    public static bool Is(int entity) => entity is >= FirstEntityIndex and < FirstEntityIndex + ClientShells.Slots;

    /// <summary>One thing that happened to the environment: a frame, or a blow, or a prop's coming or going.</summary>
    /// <param name="Seconds">A frame's length; 0 for the others.</param>
    /// <param name="Prop">Whom; −1 for a frame.</param>
    /// <param name="Force">The blow, kg·in/s.</param>
    /// <param name="At">Where; null for its middle.</param>
    private readonly record struct Happened(float Seconds, int Prop, Vector3 Force, Vector3? At)
    {
        /// <summary>A piece made, thrown and turning; null for the others.</summary>
        public (LooseProp Prop, Vector3 Velocity, Vector3 Spin)? Thrown { get; init; }

        /// <summary>Whether it was taken away.</summary>
        public bool Gone { get; init; }
    }

    /// <summary>What happened, and all before it: a chain, so a copy of the client shares it.</summary>
    [SharedByCopies]
    private sealed record Since(Since? Before, Happened What);

    /// <summary>An environment, and who is who in it.</summary>
    private sealed record Playing(IvpRagdollWorld World, Dictionary<int, IvpRagdoll> Bodies);

    /// <inheritdoc />
    public void Frame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _struck.Clear();
        _scraped.Clear();

        if (!_made)
        {
            if (world() is not { } level)
            {
                return;
            }

            RecreateAll(host, level);
        }

        Fade(host);

        // `Simulate( frametime )`, which nothing asleep needs; none while paused, whose frame time is 0.
        if (_moving && host.FrameTime > 0f && world() is { } at)
        {
            Simulate(at, host.IntervalPerTick, host.FrameTime);
        }
    }

    /// <summary>`RecreateAll` (`physpropclientside.cpp:178-186`), after the environment is made and before anything has moved in it.</summary>
    private void RecreateAll(DemoHost host, ClientPropWorld level)
    {
        _made = true;
        _props =
        [
            .. level.Spawns.Select(spawn => new LooseProp
            {
                Number = _numbered++,
                Model = spawn.Model,
                Origin = spawn.Origin,
                Orientation = Turned(spawn.Angles),
                Spawn = spawn,
                Skin = spawn.Skin,
                Health = spawn.Settings.Health,
                TakesDamage = spawn.Settings.Health != 0,
                Asleep = (spawn.SpawnFlags & MapClientProps.StartAsleep) != 0,
                Fixed = (spawn.SpawnFlags & MapClientProps.MotionDisabled) != 0,
                Tick = host.PlaybackTick,
            }),
        ];
        _rest = _props;
        _moving = _props.Any(static prop => !prop.Asleep && !prop.Fixed);
    }

    /// <summary>`Simulate( frametime )`, then each moved one's `VPhysicsUpdate`.</summary>
    private void Simulate(ClientPropWorld level, float step, float seconds)
    {
        Playing playing = Play(level, step);
        Happened frame = new(seconds, -1, default, null);
        _since = new Since(_since, frame);
        _ran += seconds;
        Do(playing, level, frame);
        Hear(playing);

        ImmutableArray<LooseProp>.Builder moved = _props.ToBuilder();
        bool moving = false;

        for (int index = 0; index < moved.Count; index++)
        {
            if (!playing.Bodies.TryGetValue(moved[index].Number, out IvpRagdoll? body))
            {
                continue;
            }

            moving |= !body.AllAsleep;
            (Vector3 position, Quaternion orientation) = body.State()[0];
            if (position != moved[index].Origin || orientation != moved[index].Orientation)
            {
                moved[index] = moved[index] with { Origin = position, Orientation = orientation };
            }
        }

        _props = moved.ToImmutable();
        _moving = moving;
        if (!moving || _ran >= Longest)
        {
            StartAgain(playing);
        }
    }

    /// <summary>What the environment heard as it was last moved on.</summary>
    private void Hear(Playing playing)
    {
        foreach (PhysicsImpactSound sound in playing.World.TakeImpactSounds())
        {
            PhysicsImpactSoundList.Add(_struck, sound);
        }

        foreach (PhysicsFriction friction in playing.World.TakeFrictions())
        {
            foreach ((int number, IvpRagdoll body) in playing.Bodies)
            {
                if (ReferenceEquals(body, friction.Ragdoll))
                {
                    _scraped.Add(new CorpseFriction(FirstEntityIndex + (number % ClientShells.Slots), friction.Energy, friction.SurfaceProps, friction.SurfacePropsHit));
                }
            }
        }
    }

    /// <summary>Lets the environment go: the next, made when something next moves, takes them as they are now.</summary>
    private void StartAgain(Playing playing)
    {
        _props = [.. _props.Select(AsItGoes)];
        _rest = _props;
        _since = null;
        _ran = 0f;
        _again = true;
        Environments.Remove(this);

        LooseProp AsItGoes(LooseProp prop)
        {
            if (!playing.Bodies.TryGetValue(prop.Number, out IvpRagdoll? body))
            {
                return prop;
            }

            return body.AllAsleep ? prop with { Asleep = true, Going = default } : prop with { Asleep = false, Going = (body.Velocity, body.Spin) };
        }
    }

    /// <summary>The environment as it stands now, played up to here when this copy of the client has none.</summary>
    private Playing Play(ClientPropWorld level, float step)
    {
        if (Environments.TryGetValue(this, out Playing? playing))
        {
            return playing;
        }

        playing = new Playing(level.Worlds.Take(step), []);

        // An environment's first `Simulate` runs one step more than its time. TF2's ran that one at the level's start, long before a blow.
        if (_again || _rest.All(static prop => prop.Asleep || prop.Fixed))
        {
            playing.World.Simulate(step);
        }

        foreach (LooseProp prop in _rest)
        {
            if (Put(playing, level, prop) is { } made && prop.Going != default)
            {
                made.AddVelocity(prop.Going.Velocity, prop.Going.Spin);
            }
        }

        Stack<Happened> since = [];
        for (Since? one = _since; one is not null; one = one.Before)
        {
            since.Push(one.What);
        }

        while (since.TryPop(out Happened happened))
        {
            Do(playing, level, happened);
        }

        // Heard already, by the client this is a copy of.
        _ = playing.World.TakeImpactSounds();
        _ = playing.World.TakeFrictions();
        Environments.Add(this, playing);
        return playing;
    }

    /// <summary>Makes one's physics object where it stands.</summary>
    private static IvpRagdoll? Put(Playing playing, ClientPropWorld level, LooseProp prop)
    {
        if (level.Model(prop.Model)?.Body is not { } body)
        {
            return null;
        }

        if (prop.Fixed)
        {
            playing.World.AddFixed(body, prop.Origin, prop.Orientation);
            return null;
        }

        IvpRagdoll made = prop.Debris
            ? IvpRagdoll.CreateProp(playing.World, body, [(prop.Origin, prop.Orientation)])
            : IvpRagdoll.CreateLoose(playing.World, body, prop.Origin, prop.Orientation);
        if (prop.Asleep)
        {
            made.LeaveAsleep();
        }

        playing.Bodies[prop.Number] = made;
        return made;
    }

    /// <summary>Does one thing to an environment, as it happens and again as a copy catches up.</summary>
    private static void Do(Playing playing, ClientPropWorld level, Happened happened)
    {
        if (happened.Prop < 0)
        {
            playing.World.Simulate(happened.Seconds);
            return;
        }

        if (happened.Thrown is { } thrown)
        {
            Put(playing, level, thrown.Prop)?.AddVelocity(thrown.Velocity, thrown.Spin);
            return;
        }

        if (!playing.Bodies.TryGetValue(happened.Prop, out IvpRagdoll? body))
        {
            return;
        }

        if (happened.Gone)
        {
            body.Destroy();
            playing.Bodies.Remove(happened.Prop);
        }
        else if (happened.At is { } at)
        {
            body.ApplyForceOffset(happened.Force, at);
        }
        else
        {
            body.ApplyForceCenter(happened.Force);
        }
    }

    /// <summary>Does one thing now, and keeps it for a copy to catch up with.</summary>
    private void Happen(ClientPropWorld level, float step, Happened happened)
    {
        Playing playing = Play(level, step);
        _since = new Since(_since, happened);
        _moving = true;
        Do(playing, level, happened);
    }

    /// <summary>`UTIL_ImpactTrace`, for a shot or a swing that struck one of these: `C_PhysPropClientside::ImpactTrace` for all but a blast.</summary>
    /// <param name="host">The host firing it.</param>
    /// <param name="impact">The impact, whose effect `ImpactTrace` dispatches and is made already.</param>
    /// <remarks>
    /// The engine puts the force where `VectorMA( startpos, fraction, endpos - startpos )` says, short of what was struck: a point of the same
    /// line, so the same push and the same turn as the struck point's. A bullet that splashes makes no impact (`tf_player_shared.cpp:10513`).
    /// </remarks>
    internal void Struck(DemoHost host, ShotImpact impact)
    {
        if (impact is { Solid: { } solid, WaterEntry: null } && Is(solid.Entity) && Find(solid.Entity) is { } prop && world() is { } level)
        {
            Vector3 end = Vector(impact.End);
            Vector3 along = end - Vector(impact.Start);

            if (!prop.Fixed && along != Vector3.Zero)
            {
                Happen(level, host.IntervalPerTick, new Happened(0f, prop.Number, Vector3.Normalize(along) * 4000f, end));
            }

            TakeDamage(host, level, prop, impact.DamageType == DamageBullet ? 30 : 50);
        }
    }

    /// <summary>
    /// `C_TEExplosion::AffectRagdolls` (`c_te_explosion.cpp:166-174`, `:56-90`): each within the radius that the blast can see is thrown from it,
    /// from 32 below. A rocket's or a pipe's is another temp entity, `C_TETFExplosion`, which moves none.
    /// </summary>
    /// <param name="host">The host firing it.</param>
    /// <param name="center">`m_vecOrigin`.</param>
    /// <param name="radius">`m_nRadius`.</param>
    /// <param name="magnitude">`m_nMagnitude`.</param>
    /// <param name="sees">Whether nothing stops a line from the first point to the second but the entity named.</param>
    internal void Blast(DemoHost host, Vector3 center, int radius, int magnitude, Func<Vector3, Vector3, int, bool> sees)
    {
        if (radius == 0 || magnitude == 0 || world() is not { } level)
        {
            return;
        }

        // The enumerator gathers, and its destructor throws: one broken by an earlier throw is gone by its own turn.
        foreach (LooseProp prop in _props.Where(prop => Vector3.Distance(prop.Origin, center) <= radius + Reach(level, prop)))
        {
            Vector3 away = prop.Origin - center;
            float distance = away.Length();
            float force = magnitude - ((float)magnitude / radius * distance);

            if (force <= 1f || !sees(center, prop.Origin, prop.Entity))
            {
                continue;
            }

            Vector3 thrown = ((distance > 0f ? away / distance : Vector3.Zero) * force) + new Vector3(0f, 0f, 32f);
            if (!prop.Fixed)
            {
                Happen(level, host.IntervalPerTick, new Happened(0f, prop.Number, thrown * 500f, null));
            }

            TakeDamage(host, level, prop, (int)thrown.Length());
        }
    }

    /// <summary>How far one's box reaches from its origin: the partition finds it by its box.</summary>
    private static float Reach(ClientPropWorld level, LooseProp prop) =>
        level.Model(prop.Model) is { } model ? Vector3.Max(Vector3.Abs(model.Mins), Vector3.Abs(model.Maxs)).Length() : 0f;

    /// <summary>`OnTakeDamage`: "very simple version" (`physpropclientside.cpp:368-379`).</summary>
    private void TakeDamage(DemoHost host, ClientPropWorld level, LooseProp prop, int damage)
    {
        if (!prop.TakesDamage || Find(prop.Entity) is not { } now)
        {
            return;
        }

        now = now with { Health = now.Health - damage };
        Replace(now);

        if (now.Health <= 0)
        {
            Break(host, level, now);
        }
    }

    /// <summary>`Break` (`physpropclientside.cpp:437-480`), its pieces by `PropBreakableCreateAll` (`props_shared.cpp:882-1200`), then `Release`.</summary>
    private void Break(DemoHost host, ClientPropWorld level, LooseProp prop)
    {
        ClientPropModel? model = level.Model(prop.Model);
        IvpRagdoll? body = Play(level, host.IntervalPerTick).Bodies.GetValueOrDefault(prop.Number);
        Release(level, host.IntervalPerTick, prop);

        foreach (PhysicsBreakPiece piece in model?.Pieces ?? [])
        {
            // "Skip multiplayer pieces that should be spawning on the other dll".
            if (piece.ServersOwn)
            {
                continue;
            }

            Vector3 position = prop.Origin + Vector3.Transform(new Vector3(piece.Offset.X, piece.Offset.Y, piece.Offset.Z), prop.Orientation);
            Throw(
                host, level, prop, PhysicsModel.GibPath(piece.Model), piece.Health, piece.FadeTime, position, prop.Orientation, prop.Skin,
                body?.VelocityAt(position) ?? Vector3.Zero, body?.Spin ?? Vector3.Zero, piece.Burst ?? DefaultBurst);
        }

        if (model is { Pieces.Count: 0 } && prop.Spawn.Settings is { BreakableModel: { } section, BreakableCount: > 0 and int count } settings)
        {
            Scatter(host, level, prop, model, level.Data.Pieces(section, settings.MaxBreakableSize), count);
        }
    }

    /// <summary>`params.defBurstScale`: "set a burst of 100 for some movement".</summary>
    private const float DefaultBurst = 100f;

    /// <summary>"Then see if the propdata specifies any breakable pieces" (`props_shared.cpp:1096-1200`).</summary>
    /// <remarks>*Not here:* `AlignBoxes`, which turns each by quarters until its longest side lies along the prop's.</remarks>
    private void Scatter(DemoHost host, ClientPropWorld level, LooseProp prop, ClientPropModel model, IReadOnlyList<string> pieces, int count)
    {
        for (int index = 0; index < count && pieces.Count > 0; index++)
        {
            string piece = pieces[_random.RandomInt(0, pieces.Count - 1)];
            float fade = _random.RandomFloat(5f, 10f);

            // "Find a random point on the plane of the original's two largest axis".
            int flat = PropData.SmallestAxis(model.Size);
            Vector3 share = default;
            for (int axis = 0; axis < 3; axis++)
            {
                share[axis] = axis == flat ? 0.5f : _random.RandomFloat(0f, 1f);
            }

            Vector3 position = prop.Origin + Vector3.Transform(model.Mins + (share * model.Size), prop.Orientation);
            Vector3 away = position - prop.Origin;
            Throw(
                host, level, prop, piece, health: 1f, fade, position, prop.Orientation, prop.Spawn.Settings.BreakableSkin,
                away == Vector3.Zero ? away : Vector3.Normalize(away) * DefaultBurst, Vector3.Zero, burst: 0f);
        }
    }

    /// <summary>`BreakModelCreateSingle` (`physpropclientside.cpp:707-805`), and the burst its caller adds.</summary>
    private void Throw(
        DemoHost host, ClientPropWorld level, LooseProp from, string model, float health, float fade, Vector3 position, Quaternion orientation, int skin,
        Vector3 velocity, Vector3 spin, float burst)
    {
        // `CreateNew`, whose pool only the map's own overrun.
        if (_props.Length >= (int)MapClientProps.Number("cl_phys_props_max", host.Entities?.ClientConVars) || level.Model(model) is not { Body: not null } made)
        {
            return;
        }

        // `Initialize` reads the piece's own `prop_data`, whose health says whether it can be hurt; the piece's then stands.
        PropSettings own = new() { PhysicsMode = MapClientProps.Clientside };
        _ = level.Data.Parse(made.KeyValues.Span, ref own, made.Size);

        LooseProp piece = new()
        {
            Number = _numbered++,
            Model = model,
            Origin = position,
            Orientation = orientation,
            Spawn = from.Spawn with { Settings = own, FadeMinDist = 0f, FadeMaxDist = 0f, Color = (255, 255, 255, 255) },
            Skin = skin,
            Health = (int)health,
            TakesDamage = own.Health != 0 && (int)health != 0,
            Debris = true,
            Dies = fade > 0f ? host.CurTime + fade + FadeOut : null,
            Tick = host.PlaybackTick,
        };

        // "randomize velocity by 5%".
        Vector3 thrown = velocity * (1f + _random.RandomFloat(-0.025f, 0.025f));
        Vector3 away = position - from.Origin;
        if (away == Vector3.Zero)
        {
            away = Vector3.Transform((made.Mins + made.Maxs) / 2f, orientation);
        }

        if (burst.CompareTo(0f) != 0 && away != Vector3.Zero)
        {
            thrown += Vector3.Normalize(away) * burst;
        }

        _props = _props.Add(piece);
        Happen(level, host.IntervalPerTick, new Happened(0f, piece.Number, default, null) { Thrown = (piece, thrown, spin) });
    }

    /// <summary>`ClientThink` (`physpropclientside.cpp:404-427`): one whose time is up is gone.</summary>
    private void Fade(DemoHost host)
    {
        foreach (LooseProp prop in _props)
        {
            if (prop.Dies <= host.CurTime && world() is { } level)
            {
                Release(level, host.IntervalPerTick, prop);
            }
        }
    }

    private void Release(ClientPropWorld level, float step, LooseProp prop)
    {
        _props = _props.RemoveAll(one => one.Number == prop.Number);
        Happen(level, step, new Happened(0f, prop.Number, default, null) { Gone = true });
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

    private void Replace(LooseProp prop) => _props = [.. _props.Select(one => one.Number == prop.Number ? prop : one)];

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

    /// <summary>Where one is now, for a sound that plays from it.</summary>
    /// <param name="entity">Its index.</param>
    /// <param name="tick">The tick now.</param>
    /// <returns>Its origin; the world's for one that is gone.</returns>
    public (float X, float Y, float Z) PlaceOf(int entity, int tick) =>
        Find(entity) is { } prop ? (prop.Origin.X, prop.Origin.Y, prop.Origin.Z) : default;

    /// <summary>What a trace can meet of them.</summary>
    /// <param name="into">The solids of the frame.</param>
    public void SolidsInto(ICollection<SceneProp> into)
    {
        ArgumentNullException.ThrowIfNull(into);

        foreach (LooseProp prop in _props)
        {
            into.Add(Drawn(prop, float.NegativeInfinity));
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
        ClientPropModel? model = world()?.Model(prop.Model);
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
