using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>Makes `physenv` with the map in it (`PhysicsLevelInit`, `physics.cpp:163-187`).</summary>
/// <param name="step">`interval_per_tick`, seconds.</param>
/// <param name="gravity">`GetCurrentGravity()`: `sv_gravity` as the server had it when the level began.</param>
/// <returns>It.</returns>
public delegate IvpRagdollWorld PhysicsEnvironmentMaker(float step, float gravity = PhysicsEnvironment.DefaultGravity);

/// <summary>What a level gives its clients' physics: the environment, the loose props the map leaves to each, and what a corpse is made of.</summary>
/// <param name="Spawns">
/// The props the client's own by anything but the server's word on their size (<see cref="MapClientProps.Read"/>), in the map's order.
/// </param>
/// <param name="Model">A loose prop's model by its path.</param>
/// <param name="Data">`scripts/propdata.txt`.</param>
/// <param name="Environment">Makes the environment.</param>
[SharedByCopies]
public sealed record ClientPhysicsLevel(
    ImmutableArray<ClientPropSpawn> Spawns, Func<string, ClientPropModel?> Model, PropData Data, PhysicsEnvironmentMaker Environment)
{
    /// <summary>What the bodies of the dead are made of; null where none can be, with no install.</summary>
    public CorpseBodies? Corpses { get; init; }

    /// <summary>Whether a piece of this model splashes blood where it touches: `PROPINTER_WORLD_BLOODSPLAT` in its own `prop_data`.</summary>
    /// <param name="model">The model.</param>
    /// <returns>Whether it does; false for a model that is not there.</returns>
    public bool Bleeds(string model)
    {
        if (Model(model) is not { } made)
        {
            return false;
        }

        PropSettings own = new();
        _ = Data.Parse(made.KeyValues.Span, ref own, made.Size);
        return (own.Interactions & (1 << PropData.WorldBloodsplat)) != 0;
    }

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
        ImmutableArray<ClientPropSpawn> kept = all.RemoveAll(static prop => prop.Refusal != ClientPropRefusal.None && !prop.SortedByItsBox);
        int zones = MapClientProps.Zones(entities);
        int own = kept.Count(static prop => prop.Refusal == ClientPropRefusal.None);

        log.LogInformation("{Message}", string.Create(CultureInfo.InvariantCulture, $"{own} of the map's {all.Length} loose props are the client's"));
        if (all.Count(static prop => prop.Refusal == ClientPropRefusal.Unplaceable) is > 0 and int nowhere)
        {
            log.LogWarning("{Message}", string.Create(CultureInfo.InvariantCulture, $"{nowhere} loose props have no place in the world and are not made"));
        }

        if (zones > 0)
        {
            log.LogWarning("{Message}", string.Create(CultureInfo.InvariantCulture, $"{zones} func_proprrespawnzone: props they would put back stay where they are"));
        }

        // One made for the level and a copy for each client, the walk's and a seek's to the start among them: made afresh it is some 350 ms and 90 MB on
        // cppl_gavle (docs/measurements/2026-12-26-one-physics-environment.md), nearly all of it shapes that copies share.
        PhysicsEnvironmentMaker make = IvpMapWorld.Factory(collide, surfaces);
        ConcurrentDictionary<(float Step, float Gravity), Prototype<IvpRagdollWorld>> made = [];

        return new ClientPhysicsLevel(
            kept, Model, data,
            (step, gravity) => made.GetOrAdd((step, gravity), asked => new Prototype<IvpRagdollWorld>(() => make(asked.Step, asked.Gravity))).Copy());

        // A piece's model is first asked for in the frame that breaks the prop, where nothing above would catch what a map's own broken file throws.
        ClientPropModel? Model(string path) => models.GetOrAdd(path, asked =>
        {
            try
            {
                return ClientPropModel.Read(asked, open, log);
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                log.LogWarning(failure, "reading {Path}", asked);
                return null;
            }
        });
    }

    /// <summary>One with no map: what falls falls for ever.</summary>
    /// <param name="surfaces">The game's surfaces.</param>
    /// <returns>It.</returns>
    public static ClientPhysicsLevel Bare(VphysicsSurfaceProps surfaces) => new(
        [], static _ => null, PropData.Read(static _ => null),
        (step, gravity) => new IvpRagdollWorld(step, new Vector3(0f, 0f, -gravity), surfaces));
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

    /// <summary>Stopwatch ticks this one, and none it was copied from, spent simulating: how fast the machine was, which is no part of the client.</summary>
    [field: LeftOutOfCopies]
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
        _splats.Clear();
        Splashes.Begin();
        Dissolves.Begin();

        if (level() is not { } now)
        {
            return;
        }

        if (!ReferenceEquals(now, Level) || World is not { } world)
        {
            Level = now;
            World = world = now.Environment(host.IntervalPerTick, GravityOf(host));
            Props.RecreateAll(host, now, world);
            Corpses.Clear();
            Splashes.Forget();
            Dissolves.Clear();
        }

        PhysicsFrame frame = PhysicsFrame.Of(host);
        _broken = 0;
        Corpses.Arrive(host, now.Corpses, world, this);
        Listen(now);
        Corpses.Leave(frame, host.Corpses.All);
        Props.Fade(host);
        Dissolves.Think(frame, host.Corpses.All, Corpses, GravityOf(host));

        for (int index = 0; index < Dissolves.Pieces.Count; index++)
        {
            EndEffects(host, Dissolves.Pieces[index]);
        }

        // `Simulate( frametime * cl_phys_timescale.GetFloat() )`.
        Simulate(frame with { FrameTime = frame.FrameTime * MapClientProps.Number("cl_phys_timescale", host.Entities?.ClientConVars) }, world);
        Splash(host, frame, world);
        StartEffects(host);
        Dissolves.Draw(frame, Corpses, now.Corpses);
    }

    /// <summary>`GetCurrentGravity()`.</summary>
    private static float GravityOf(DemoHost host)
    {
        float gravity = host.ConVars.Number("sv_gravity");
        return float.IsFinite(gravity) ? gravity : PhysicsEnvironment.DefaultGravity;
    }

    /// <summary>Those a plasma weapon killed, and those who burn to ash (B1303).</summary>
    public ClientDissolves Dissolves { get; } = new();

    /// <summary>What its dead splash as they fall into water (`CCollisionEvent::FluidStartTouch`, B1074).</summary>
    public BodySplashes Splashes { get; } = new();

    private void Splash(DemoHost host, PhysicsFrame frame, IvpRagdollWorld world)
    {
        if (!world.HasWater)
        {
            return;
        }

        foreach (PhysicsFluidTouch touch in world.TakeFluidTouches())
        {
            if (Corpses.EntityOf(touch.Ragdoll) is { } entity && Corpses.Bodies.GetValueOrDefault(entity) is { } body)
            {
                Splashes.Touch(body, touch, frame.Tick, frame.CurTime, host.Entities is { } entities ? entities.PointContents?.Invoke(entities) : null);
            }
        }

        Splashes.End(frame.CurTime);
        Corpses.Moved();
    }

    /// <summary>The pieces and loose props whose own model lists effects, by index, each with what follows it (B1026).</summary>
    /// <remarks>The dictionary itself: walked every frame, and an interface's enumerator is boxed.</remarks>
    public Dictionary<int, ClientEntity> Effecting { get; } = [];

    /// <summary>Every one of them, by index, and which it is of all ever made there.</summary>
    private readonly Dictionary<int, int> _known = [];

    /// <summary>What there was of them the last time they were looked through.</summary>
    private (int Pieces, int Made, int Props) _looked;

    /// <summary>
    /// Each is a client entity of its own (`BreakModelCreateSingle`, `physpropclientside.cpp:707-805`; `InitializeAsClientEntity`), so its new model
    /// starts the effects its file lists: a gib's trail of blood. They end with it.
    /// </summary>
    private void StartEffects(DemoHost host)
    {
        if (host.Entities is not { } entities || _looked == (Corpses.Changes, Props.EverMade, Props.Count))
        {
            return;
        }

        _looked = (Corpses.Changes, Props.EverMade, Props.Count);
        HashSet<int> gone = [.. _known.Keys];

        foreach (CorpseBody body in Corpses.Bodies.Values)
        {
            if (body is { Gib: true, Prop: not null })
            {
                Look(body.Entity, body.Made);
            }
        }

        foreach (LooseProp prop in Props.Props)
        {
            Look(prop.Entity, prop.Number);
        }

        foreach (int entity in gone)
        {
            _known.Remove(entity);
            EndEffects(host, entity);
        }

        void Look(int entity, int which)
        {
            gone.Remove(entity);
            if ((_known.TryGetValue(entity, out int known) && known == which) || Standing(entity) is not { } stands)
            {
                return;
            }

            _known[entity] = which;
            EndEffects(host, entity);
            ScenePose at = stands.Pose;
            if (entities.StartPiece(entity, stands.ModelPath, (host.CurTime, at.X, at.Y, at.Z), (at.Pitch, at.Yaw, at.Roll)) is { } piece)
            {
                Effecting[entity] = piece;
            }
        }

    }

    /// <summary>Ends the effects of one of them, which go out by themselves.</summary>
    private void EndEffects(DemoHost host, int entity)
    {
        if (Effecting.Remove(entity, out ClientEntity? piece))
        {
            host.Entities?.EndPiece(piece);
        }
    }

    /// <summary>Where one of them stands now; null for one that is gone.</summary>
    /// <param name="entity">Its index.</param>
    /// <returns>It, as it would be drawn.</returns>
    public SceneProp? Standing(int entity) => Corpses.Bodies.GetValueOrDefault(entity)?.Standing() ?? Props.PropAt(entity);

    /// <summary>
    /// How many more `C_PhysPropClientside::CreateNew` makes (`physpropclientside.cpp:44-53`): `cl_phys_props_max` less every one there is, the map's own,
    /// which it did not ask, and the pieces of the dead.
    /// </summary>
    /// <param name="host">The host.</param>
    internal int RoomFor(DemoHost host) =>
        (int)MapClientProps.Number(ClientProps.MostCVar, host.Entities?.ClientConVars) - Props.Count - Corpses.Pieces;

    /// <summary>`nPropBreakablesPerFrameCount`: the pieces of this frame, a corpse's and a prop's.</summary>
    private int _broken;

    /// <summary>One more thing's pieces, counted against what the watcher and the server allow.</summary>
    internal PieceCount Breaks(DemoHost host) => new(
        this, host.ConVars.GetInt("props_break_max_pieces_perframe"),
        (int)MapClientProps.Number("props_break_max_pieces", host.Entities?.ClientConVars));

    /// <summary>
    /// The two limits of `PropBreakableCreateAll` and `CreateGibsFromList` (`props_shared.cpp:908-934`, `:1013-1017`, `:1301-1330`, `:1403-1407`):
    /// `props_break_max_pieces_perframe`, which stops one short of beginning and lets one past it finish, and `props_break_max_pieces`; −1 is none.
    /// </summary>
    internal struct PieceCount(ClientPhysics physics, int inAFrame, int inAll)
    {
        private readonly bool _begins = inAFrame == -1 || physics._broken < inAFrame;
        private int _next;

        /// <summary>Whether the next piece of the list is made, and counts it.</summary>
        public bool Next()
        {
            if (!_begins || (inAFrame != -1 && physics._broken > inAFrame) || !InAll())
            {
                return false;
            }

            physics._broken++;
            return true;
        }

        /// <summary>The second limit alone, which is all a generic piece is held to (`:1106-1107`).</summary>
        public bool InAll() => inAll == -1 || _next++ < inAll;

        /// <summary>Whether the whole list may begin.</summary>
        public readonly bool Begins => _begins;
    }

    /// <summary>`PhysicsSimulate` itself.</summary>
    internal void Simulate(PhysicsFrame frame, IvpRagdollWorld world)
    {
        // `Simulate( frametime )`, 0 while paused; with nothing in it but the map too, so that its clock is where the engine's is when one comes.
        // A scale that is no number makes no step either: the environment refuses it, so nothing of a step is done round it.
        if (!float.IsFinite(frame.FrameTime) || frame.FrameTime <= 0f)
        {
            return;
        }

        long from = Stopwatch.GetTimestamp();
        Corpses.BeforeStep();
        world.Simulate(frame.FrameTime);
        Corpses.AfterStep(frame);
        Props.AfterStep();
        Hear(world);
        Bleed(world, frame.CurTime);
        Steps++;
        SteppingTicks += Stopwatch.GetTimestamp() - from;
    }

    /// <summary>Where a piece of the dead splashed blood on the map this frame, in order (`UTIL_BloodDecalTrace`, B1230).</summary>
    public IReadOnlyList<Vector3> Splats => _splats;

    private readonly List<Vector3> _splats = [];

    /// <summary><see cref="ClientCorpses.Changes"/> as the pieces were last looked through for one that bleeds.</summary>
    private int _bled = -1;

    /// <summary>`HasInteraction( PROPINTER_WORLD_BLOODSPLAT )`, of each new piece's own model; a hat's is no `C_PhysPropClientside` (B1008).</summary>
    private void Listen(ClientPhysicsLevel now)
    {
        if (_bled == Corpses.Changes)
        {
            return;
        }

        _bled = Corpses.Changes;

        foreach (CorpseBody body in Corpses.Bodies.Values)
        {
            if (body is { Gib: true, Wearable: false, Bleeds: null, Prop: { } prop, Ragdoll: { } ragdoll })
            {
                bool bleeds = now.Bleeds(prop.ModelPath);
                body.Bleeds = bleeds;
                ragdoll.HearsTouch = bleeds;
            }
        }
    }

    /// <summary>
    /// `CCollisionEvent::UpdateTouchEvents` for the pieces that bleed (B1230).
    /// </summary>
    /// <remarks>
    /// Every contact point tells of itself (<see cref="IvpRagdollWorld.TakeTouches"/>), so a piece that rolls bleeds again and again. On another
    /// client entity the decal finds nobody: `TE_Decal` asks for entity −1. *Not kept*: on a corpse, whose entity is the server's, it would find
    /// him.
    /// </remarks>
    private void Bleed(IvpRagdollWorld world, float curTime)
    {
        foreach (PhysicsTouch touch in world.TakeTouches())
        {
            // One taken out of the environment tells of its last contacts too.
            if (Corpses.EntityOf(touch.Ragdoll) is { } entity && Corpses.Bodies.GetValueOrDefault(entity) is { } piece &&
                piece.Touch(touch, curTime) && touch.Other is null)
            {
                _splats.Add(touch.At);
            }
        }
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
