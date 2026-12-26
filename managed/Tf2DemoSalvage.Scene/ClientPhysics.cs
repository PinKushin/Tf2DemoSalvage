using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a level gives its clients' physics: the environment, the loose props the map leaves to each, and what a corpse is made of.</summary>
/// <param name="Spawns">The props kept (<see cref="MapClientProps.Read"/>), in the map's order.</param>
/// <param name="Model">A loose prop's model by its path.</param>
/// <param name="Data">`scripts/propdata.txt`.</param>
/// <param name="Environment">Makes `physenv` with the map in it, for a step in seconds (`PhysicsLevelInit`, `physics.cpp:163-187`).</param>
[SharedByCopies]
public sealed record ClientPhysicsLevel(
    ImmutableArray<ClientPropSpawn> Spawns, Func<string, ClientPropModel?> Model, PropData Data, Func<float, IvpRagdollWorld> Environment)
{
    /// <summary>What the bodies of the dead are made of; null where none can be, with no install.</summary>
    public CorpseBodies? Corpses { get; init; }

    /// <summary>A map's, as its level starts.</summary>
    /// <param name="map">The map's bytes.</param>
    /// <param name="collide">Its collide.</param>
    /// <param name="read">Reads a game file, null for one absent.</param>
    /// <param name="surfaces">The game's surfaces.</param>
    /// <param name="conVar">The watcher's cvars; null for their defaults.</param>
    /// <param name="log">Where what is kept, and what is not carried, is reported.</param>
    /// <returns>It.</returns>
    public static ClientPhysicsLevel Of(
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

        // One made for the level and a copy for each client, the walk's and a seek's to the start among them: made afresh it is some 350 ms and 90 MB on
        // cppl_gavle (docs/measurements/2026-12-26-one-physics-environment.md), nearly all of it shapes that copies share.
        Func<float, IvpRagdollWorld> make = IvpMapWorld.Factory(collide, surfaces);
        ConcurrentDictionary<float, Prototype<IvpRagdollWorld>> made = [];

        return new ClientPhysicsLevel(
            kept, Model, data, step => made.GetOrAdd(step, asked => new Prototype<IvpRagdollWorld>(() => make(asked))).Copy());

        ClientPropModel? Model(string path) => models.GetOrAdd(path, asked => ClientPropModel.Read(asked, open, log));
    }

    /// <summary>One with no map: what falls falls for ever.</summary>
    /// <param name="surfaces">The game's surfaces.</param>
    /// <returns>It.</returns>
    public static ClientPhysicsLevel Bare(VphysicsSurfaceProps surfaces) => new(
        [], static _ => null, PropData.Read(static _ => null),
        step => new IvpRagdollWorld(step, new Vector3(0f, 0f, -PhysicsEnvironment.DefaultGravity), surfaces));
}

/// <summary>
/// The client's one physics environment, `physenv` (B1037): the level, the corpses and gibs, and the loose props the map leaves to each client, which
/// meet one another in it.
/// </summary>
/// <remarks>
/// <code>
/// OnRenderStart (cdll_client_int.cpp:2194-2218)   ProcessOnDataChangedEvents, which makes a corpse; SimulateEntities; PhysicsSimulate;
///                                                 engine->FireEvents, the shots; tempents->Update
/// CPhysicsSystem::PhysicsSimulate (physics.cpp:427-479)   Simulate( frametime ); every active object's VPhysicsUpdate; UpdateFrictionSounds; the
///                                                 frame's impact sounds
/// </code>
///
/// **Copied with the host, the environment too** (`StateCopy`), so a seek lands on what the playthrough had (D270). *Until 2026-12-26* the corpses
/// had an environment of the view's own, replayed from the earliest death after a seek or read from a record made in the background (D179, D181),
/// and the loose props would have had another.
/// </remarks>
/// <param name="level">The loaded level's; null before one, when nothing is made.</param>
public sealed class ClientPhysics(Func<ClientPhysicsLevel?> level) : IClientFrameStep
{
    private readonly List<PhysicsImpactSound> _impacts = [];
    private readonly List<CorpseFriction> _frictions = [];

    /// <summary>The level the environment was made for.</summary>
    internal ClientPhysicsLevel? Level { get; private set; }

    /// <summary>`physenv`; null before a level.</summary>
    public IvpRagdollWorld? World { get; private set; }

    /// <summary>The props the map leaves to this client.</summary>
    public ClientProps Props { get; } = new();

    /// <summary>The dead and their pieces, and what an animation throws.</summary>
    public ClientCorpses Corpses { get; } = new();

    /// <summary>`CPhysicsSystem::m_impactSounds`: what this frame heard strike, merged as it came, which `PlayImpactSounds` plays from the back.</summary>
    public IReadOnlyList<PhysicsImpactSound> Impacts => _impacts;

    /// <summary>What this frame heard slide (`IPhysicsCollisionEvent::Friction`).</summary>
    public IReadOnlyList<CorpseFriction> Frictions => _frictions;

    /// <summary>How many frames it has simulated.</summary>
    public int Steps { get; private set; }

    /// <summary>Stopwatch ticks spent simulating.</summary>
    public long SteppingTicks { get; private set; }

    /// <summary>What a host's client holds.</summary>
    /// <param name="host">The host, or null.</param>
    /// <returns>Its physics; null with no host.</returns>
    public static ClientPhysics? Of(DemoHost? host) => host?.Entities?.Physics as ClientPhysics;

    /// <inheritdoc />
    public void Frame(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _impacts.Clear();
        _frictions.Clear();

        if (level() is not { } now)
        {
            return;
        }

        if (!ReferenceEquals(now, Level) || World is not { } world)
        {
            Level = now;
            World = world = now.Environment(host.IntervalPerTick);
            Props.RecreateAll(host, now, world);
            Corpses.Clear();
        }

        PhysicsFrame frame = PhysicsFrame.Of(host);
        Corpses.Arrive(host, now.Corpses, world);
        Corpses.Leave(frame, host.Corpses.All);
        Props.Fade(host);
        Simulate(frame, world);
    }

    /// <summary>`PhysicsSimulate` itself.</summary>
    internal void Simulate(PhysicsFrame frame, IvpRagdollWorld world)
    {
        // `Simulate( frametime )`, 0 while paused; with nothing in it but the map too, so that its clock is where the engine's is when one comes.
        if (frame.FrameTime <= 0f)
        {
            return;
        }

        long from = Stopwatch.GetTimestamp();
        Corpses.BeforeStep();
        world.Simulate(frame.FrameTime);
        Corpses.AfterStep(frame);
        Props.AfterStep();
        Hear(world);
        Steps++;
        SteppingTicks += Stopwatch.GetTimestamp() - from;
    }

    private void Hear(IvpRagdollWorld world)
    {
        foreach (PhysicsImpactSound sound in world.TakeImpactSounds())
        {
            PhysicsImpactSoundList.Add(_impacts, sound);
        }

        foreach (PhysicsFriction friction in world.TakeFrictions())
        {
            if ((Corpses.EntityOf(friction.Ragdoll) ?? Props.EntityOf(friction.Ragdoll)) is { } entity)
            {
                _frictions.Add(new CorpseFriction(entity, friction.Energy, friction.SurfaceProps, friction.SurfacePropsHit));
            }
        }
    }

    /// <summary>Where one of its bodies is now, for a sound that plays from it.</summary>
    /// <param name="entity">Its index.</param>
    /// <param name="tick">The tick now.</param>
    /// <returns>Its place; the world's origin for one that is gone.</returns>
    public (float X, float Y, float Z) PlaceOf(int entity, int tick) =>
        (Corpses.Root(entity) ?? Props.OriginOf(entity)) is { } at ? (at.X, at.Y, at.Z) : default;
}
