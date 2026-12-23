using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One corpse to bring up to a tick — what <see cref="CorpsePhysics.Advance"/> is handed for each corpse in the moment.</summary>
/// <param name="EntityIndex">The index the corpse is drawn under.</param>
/// <param name="Ragdoll">The model's bodies and joints.</param>
/// <param name="Entity">The animating entity whose bones the simulation will drive.</param>
/// <param name="BornAt">The tick this corpse died, or null when unknown.</param>
/// <param name="Force">The killing blow — <c>m_vecForce</c>, an impulse in kg·in/s.</param>
/// <param name="ForceBone">Which body it landed on — <c>m_nForceBone</c>.</param>
/// <param name="Velocity">What the corpse was already carrying — <c>m_vecRagdollVelocity</c>; for a gib, its own throw.</param>
/// <param name="Gib">
/// Whether this is a gib — a physics prop made by <c>BreakModelCreateSingle</c> and thrown with <c>AddVelocity</c> — rather than a
/// corpse (B409).
/// </param>
/// <param name="Spin">A gib's angular impulse, degrees a second about its own axes; unused for a corpse.</param>
/// <param name="Spawn">
/// Where a gib is created — <c>CreateGibsFromList</c>'s position and angles, the corpse's origin and render yaw. A gib is a BAKED
/// model with no skeleton to seed from, so it starts here; unused for a corpse.
/// </param>
/// <param name="RotationDampingScale">A decapitated head's extra rotational damping, 6, or 1 (B746).</param>
/// <param name="Died">The corpse's death when its simulation begins after it, at the end of a death animation (B978); else null.</param>
/// <remarks><paramref name="Entity"/> is null for a gib drawn as a baked model — it has no animating entity to hook a pose to.</remarks>
public readonly record struct CorpseRequest(
    int EntityIndex,
    RagdollBody Ragdoll,
    AnimatingEntity? Entity,
    int? BornAt,
    (float X, float Y, float Z)? Force,
    int? ForceBone,
    (float X, float Y, float Z)? Velocity,
    bool Gib = false,
    (float X, float Y, float Z)? Spin = null,
    (Vector3 Origin, float Yaw)? Spawn = null,
    float RotationDampingScale = 1f,
    int? Died = null)
{
    /// <summary>The tick a record keeps this body under: its death, whenever its simulation began.</summary>
    internal int? RecordedUnder => Died ?? BornAt;
}

/// <summary>One `IPhysicsCollisionEvent::Friction` for a corpse: which one, how hard, and the two surfaces.</summary>
/// <param name="Entity">The corpse's entity index.</param>
/// <param name="Energy">The energy lost to friction a second, in the game's units.</param>
/// <param name="SurfaceProps">The sliding part's surface property.</param>
/// <param name="SurfacePropsHit">What it slides on.</param>
public readonly record struct CorpseFriction(int Entity, float Energy, int SurfaceProps, int SurfacePropsHit);

/// <summary>A corpse's last <c>CRagdoll::VPhysicsUpdate</c>: how many it has had, and the bounds it left (`ragdoll.cpp:189-215`).</summary>
/// <param name="Count">The physics updates so far — each one is <c>RagdollMoved</c>'s <c>ANIMATION_CHANGED</c>, a dirty shadow.</param>
/// <param name="AsleepBounds">
/// The exact physics box about the origin when that update found every body asleep (<see cref="IvpRagdoll.ExactBounds"/>); null
/// when it did not, and the bounds are the <c>±m_radius</c> cube.
/// </param>
/// <remarks>A reference, so a record holding one per tick shares it while no update comes.</remarks>
public sealed record CorpseUpdate(int Count, (Vector3 Min, Vector3 Max)? AsleepBounds);

/// <summary>
/// The client's physics environment for corpses — one <see cref="IvpRagdollWorld"/> holding the map and every corpse, stepped by the
/// demo's clock (B58, D146, D172, D179).
/// </summary>
/// <remarks>
/// **One environment, as the engine keeps one** (`physenv`, `game/client/physics.cpp`): the map's collide and every client ragdoll in
/// it, stepped once per tick. Some of its state is environment-wide — the margin-decay look counter at `env+0x13c`, the random
/// stream, the time code — so a corpse's path depends on the others that shared the world with it, as the engine's does.
///
/// **A corpse is the one drawn thing whose pose depends on its own past**, so a play and a fresh seek cannot agree
/// exactly. **The rule (D179, the owner's choice):** the world steps forward with the demo, and anything it cannot reach by stepping
/// forward — a seek backwards, or a corpse whose death is behind the world's tick — rebuilds the world and replays it from the
/// earliest death among the corpses in the moment. A corpse that has already gone is not replayed, so a rewind can differ from
/// straight-through play by what a departed corpse did to the shared state.
///
/// **Seeded from the ANIMATED pose, which is what the engine does.** `InitAsClientRagdoll` poses the entity from its death animation
/// and hands those bone matrices to the physics — `c_baseanimating.cpp:4931` copies the sequence and then zeroes the playback rate.
/// </remarks>
public sealed class CorpsePhysics
{
    private readonly Dictionary<int, (IvpRagdoll Ragdoll, int Born)> _running = [];
    private readonly Dictionary<int, Vector3> _roots = [];
    private readonly Dictionary<int, CorpseUpdate> _updates = [];
    private readonly HashSet<int> _awakeBefore = [];
    private readonly Dictionary<int, int> _contacts = [];
    private readonly Dictionary<int, int> _born = [];
    private readonly Dictionary<int, Vector3> _seeded = [];
    private readonly Dictionary<int, double> _seedSeconds = [];

    /// <summary><see cref="Advance"/>'s and <see cref="Retire"/>'s working sets, owned so a step allocates none of them.</summary>
    private readonly HashSet<int> _seededNow = [];
    private readonly HashSet<int> _asked = [];
    private readonly List<int> _retiring = [];
    private int[] _births = [];
    private readonly Dictionary<int, (float X, float Y, float Z)> _blows = [];
    private readonly Dictionary<int, (int Tick, int Contacts, (double X, double Y, double Z) At)> _fell = [];
    private readonly Dictionary<int, (double X, double Y, double Z)> _touched = [];
    private IvpRagdollWorld? _world;
    private int _worldTick;

    /// <summary>How far below the highest place it touched a corpse's root must be to have left the world, in Source units.</summary>
    /// <remarks>
    /// **Relative to what the corpse stood on, not a world height** (B306): a fixed height asks about the map. A body sixty-four units
    /// below the highest surface it touched has passed through it and is not coming back.
    /// </remarks>
    private const double FallenThrough = -64d;

    /// <summary>Builds the world a corpse falls onto, for a tick interval — the map's collide loaded into a fresh environment.</summary>
    /// <remarks>
    /// **Called on every rebuild**, so it must build the whole environment, map included. Null gives an empty world with
    /// <see cref="Surfaces"/> and <c>sv_gravity</c>'s default — no map, which is a working state for a viewer without one.
    /// </remarks>
    public Func<float, IvpRagdollWorld>? CreateWorld { get; set; }

    /// <summary>Told each physics impact sound a step played, with the tick the step reached; null for none (B172).</summary>
    public Action<int, PhysicsImpactSound>? ImpactHeard { get; set; }

    /// <summary>Told each `IPhysicsCollisionEvent::Friction` a step reported, with the tick the step reached; null for none.</summary>
    public Action<int, CorpseFriction>? FrictionHeard { get; set; }

    /// <summary>The game's surfaces, for the friction a corpse collides with, when <see cref="CreateWorld"/> is not set.</summary>
    public VphysicsSurfaceProps Surfaces { get; set; } = new([]);

    /// <summary>
    /// The demo's client clock (B880 reviews 13d and 14): which frames ran paused, and `gpGlobals->curtime` at each.
    /// </summary>
    /// <remarks>
    /// **A paused frame steps nothing.** `PhysicsSimulate` hands `physenv->Simulate` `gpGlobals->frametime` (`physics.cpp:435-446`),
    /// which `GetFrameTime` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1800a4040</c>) answers 0 while `cl.IsPaused()` — the
    /// frames <see cref="ClientClock.ServerPausedAt"/> names, the same rule as every client-side frame time
    /// (`ClientFrameTime`). So the world stays on the demo's ticks — births, the record and the sounds keyed by them — and a
    /// step whose interval [t − 1, t) the paused frames draw (t − 1 paused: t from s + 1 through e) is passed over whole, the
    /// ticks at which <see cref="ClientClock.ClientTickAt"/> holds (B880 review 16, item 1); the settle check, the ragdoll's clock and the seed read curtime,
    /// <see cref="ClientClock.CurTickAt"/>, which a slam also moves (B880 review 14, item 5).
    /// </remarks>
    public ClientClock Clock { get; set; } = ClientClock.None;

    /// <summary>Every corpse simulated once in the background (D181), or null for none — read first, and the world runs only past it.</summary>
    public CorpseRecord? Record { get; set; }

    /// <summary>The environment, or null before a corpse needed one — for instruments.</summary>
    public IvpRagdollWorld? Physics => _world;

    /// <summary>How many corpses the environment holds.</summary>
    public int Count => _running.Count;

    /// <summary>How many times the environment was rebuilt because a tick could not be reached forwards.</summary>
    public int Rebuilds { get; private set; }

    /// <summary>How many ticks the environment has been stepped, across rebuilds.</summary>
    public int Steps { get; private set; }

    /// <summary>Stopwatch ticks spent stepping — the one unbounded cost here, since a rebuild replays every tick since a death.</summary>
    public long SteppingTicks { get; private set; }

    /// <summary>The same, in seconds.</summary>
    public double SteppingSeconds => SteppingTicks / (double)System.Diagnostics.Stopwatch.Frequency;

    /// <summary>Stopwatch ticks spent rebuilding — creating the world with its map and seeding the corpses born at its first tick.</summary>
    public long BuildingTicks { get; private set; }

    /// <summary>Where the simulation has put each corpse's root body, by entity index — carried out of the solver (B243).</summary>
    public IReadOnlyDictionary<int, Vector3> Roots => _roots;

    /// <summary>Each corpse's last physics update, by entity index — absent before its first; gibs have none.</summary>
    public IReadOnlyDictionary<int, CorpseUpdate> Updates => _updates;

    /// <summary>How many friction contacts hold each corpse, by entity index.</summary>
    public IReadOnlyDictionary<int, int> Contacts => _contacts;

    /// <summary>The tick each corpse was seeded at — its death, when known.</summary>
    public IReadOnlyDictionary<int, int> Born => _born;

    /// <summary>Told each corpse's request and the pose its bodies were made at — for instruments, which replay it in the shipped vphysics.</summary>
    internal Action<CorpseRequest, (Vector3 Position, Quaternion Orientation)[]>? Placed { get; set; }

    /// <summary>Where each corpse's root body was placed when it was seeded.</summary>
    public IReadOnlyDictionary<int, Vector3> Seeded => _seeded;

    /// <summary>The client time each corpse's death pose was set up at — the value the seed used (B243, B880 review 14).</summary>
    public IReadOnlyDictionary<int, double> SeedSeconds => _seedSeconds;

    /// <summary>How hard each corpse was hit — <c>m_vecForce</c>, the vector the seed used.</summary>
    public IReadOnlyDictionary<int, (float X, float Y, float Z)> Blows => _blows;

    /// <summary>For each corpse that left the world, when, with how many contacts, and the highest place it had touched.</summary>
    public IReadOnlyDictionary<int, (int Tick, int Contacts, (double X, double Y, double Z) At)> Fell => _fell;

    /// <summary>The most recent ticks a recorded frame's impacts are raised across; older ones were a seek, and are not heard.</summary>
    public const int HearingCatchUp = 16;

    /// <summary>The last tick whose impacts were raised, from the record or the live world.</summary>
    private int _heardTick = int.MinValue;

    /// <summary>
    /// Raises the record's impacts for the ticks shown since the last — **one listener whichever path posed the corpse**, since a
    /// seek puts playback ahead of the record and the viewer then crosses from the live replay to the record mid-death.
    /// </summary>
    private void HearRecorded(CorpseRecord record, int tick)
    {
        long from = Math.Max((long)_heardTick, (long)tick - HearingCatchUp);
        _heardTick = tick;

        for (long at = from + 1; at <= tick; at++)
        {
            foreach (CorpseFriction friction in FrictionHeard is null ? [] : record.FrictionsAt((int)at))
            {
                FrictionHeard!((int)at, friction);
            }

            foreach (PhysicsImpactSound sound in ImpactHeard is null ? [] : record.ImpactSoundsAt((int)at))
            {
                ImpactHeard!((int)at, sound);
            }
        }
    }

    /// <summary>The entity a running ragdoll is — the game data `Friction` reaches the entity through.</summary>
    private int? EntityOf(IvpRagdoll ragdoll)
    {
        foreach ((int entity, (IvpRagdoll running, _)) in _running)
        {
            if (running == ragdoll)
            {
                return entity;
            }
        }

        return null;
    }

    /// <summary>Forgets the environment — a new demo, or a map change.</summary>
    public void Clear()
    {
        // A record was made against the old map and the old demo's corpses; kept, it would pose this one's from them.
        Record = null;
        _world = null;
        _running.Clear();
        _roots.Clear();
        _updates.Clear();
        _placements.Clear();
        _massCentres.Clear();
    }

    /// <summary>Brings the environment up to a tick, with every corpse in the moment in it, and attaches each one's pose.</summary>
    /// <param name="corpses">Every corpse the moment carries, seen or not.</param>
    /// <param name="tick">The tick being drawn.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <param name="seconds">Playback time, for the pose that seeds a new corpse.</param>
    /// <exception cref="ArgumentNullException"><paramref name="corpses"/> is null.</exception>
    /// <remarks>
    /// **The step count comes from the TICK, never from how many times this was called** — `PhysicsLevelInit` sets the timestep to
    /// `gpGlobals->interval_per_tick`, and a frame rate is not a clock.
    /// </remarks>
    public void Advance(IReadOnlyList<CorpseRequest> corpses, int tick, float interval, double seconds)
    {
        ArgumentNullException.ThrowIfNull(corpses);

        // **Before either early return, because the emptiest moment is the one that retires the most.** A moment carrying no
        // corpses at all is the case where every one of them has faded, and returning first would leave the whole set sleeping
        // in the environment forever — the exact defect this is here to fix.
        Retire(corpses);

        if (corpses.Count == 0)
        {
            return;
        }

        if (Record is { } record && tick <= record.Reached && ShowRecorded(record, corpses, tick, seconds))
        {
            HearRecorded(record, tick);
            return;
        }

        bool unreachable = _world is null || tick < _worldTick;

        for (int index = 0; index < corpses.Count; index++)
        {
            CorpseRequest corpse = corpses[index];
            int birth = BirthOf(corpse, tick);
            unreachable |= birth < _worldTick && !IsRunning(corpse, birth);
        }

        if (unreachable)
        {
            _running.Clear();

            // A replayed corpse is a new `CRagdoll`, its bounds the cube and no update yet. Its count starts again with the replay,
            // numbered as the record numbers it, and a landing on its death tick, with no step, still changes the count from the
            // last one shown, so its shadow is redrawn for the reset pose (B702).
            _updates.Clear();

            // A gib's placement and mass centre are its running body's; each replayed one is placed again as it runs, and one
            // shown from the record again is placed again rather than skipped as unchanged (B746).
            _placements.Clear();
            _massCentres.Clear();
            _shown.Clear();
        }

        // **Each birth decided once, after the rebuild is**: a corpse with no recorded death keeps its seed tick only while it is in the
        // world, so a rebuild seeds it now — the replay must start from the births the corpses will actually be given.
        // Owned and refilled, made again only when the count changes (finding 83): one writer, nothing kept past this call.
        if (_births.Length != corpses.Count)
        {
            _births = new int[corpses.Count];
        }

        int[] births = _births;
        int earliest = int.MaxValue;

        for (int index = 0; index < births.Length; index++)
        {
            births[index] = BirthOf(corpses[index], tick);
            earliest = Math.Min(earliest, births[index]);
        }

        HashSet<int> seeded = _seededNow;
        seeded.Clear();

        if (unreachable)
        {
            long buildingFrom = System.Diagnostics.Stopwatch.GetTimestamp();

            _world = CreateWorld?.Invoke(interval) ??
                new IvpRagdollWorld(interval, new Vector3(0f, 0f, -PhysicsEnvironment.DefaultGravity), Surfaces);
            _touched.Clear();
            _worldTick = earliest;
            Rebuilds++;
            AddBornAt(corpses, births, _worldTick, tick, interval, seconds, seeded);
            BuildingTicks += System.Diagnostics.Stopwatch.GetTimestamp() - buildingFrom;
        }

        IvpRagdollWorld world = _world!;
        bool stepped = _worldTick < tick;
        long steppingFrom = System.Diagnostics.Stopwatch.GetTimestamp();

        while (_worldTick < tick)
        {
            if (Clock.ServerPausedAt(_worldTick))
            {
                // A step simulates [t − 1, t): the frames drawing those moments render paused, `Simulate( frametime )` with a
                // frame time of 0 (`Clock`), when t − 1 is a paused frame — t from s + 1 through e, where the run clock holds.
                _worldTick++;
                _heardTick = _worldTick;
                AddBornAt(corpses, births, _worldTick, tick, interval, seconds, seeded);
                continue;
            }

            _awakeBefore.Clear();

            foreach ((int entity, (IvpRagdoll ragdoll, _)) in _running)
            {
                if (ragdoll.AnyAwake)
                {
                    _awakeBefore.Add(entity);
                }
            }

            world.Simulate(interval);
            _worldTick++;
            Steps++;

            // `PlayImpactSounds` at the frame's end: drained always, so a world nobody listens to holds no list.
            foreach (PhysicsImpactSound sound in world.TakeImpactSounds())
            {
                ImpactHeard?.Invoke(_worldTick, sound);
            }

            foreach (PhysicsFriction friction in world.TakeFrictions())
            {
                if (FrictionHeard is not null && EntityOf(friction.Ragdoll) is { } entity)
                {
                    FrictionHeard(_worldTick, new CorpseFriction(entity, friction.Energy, friction.SurfaceProps, friction.SurfacePropsHit));
                }
            }

            _heardTick = _worldTick;

            foreach ((int entity, (IvpRagdoll ragdoll, _)) in _running)
            {
                // `CRagdoll::VPhysicsUpdate` is a CORPSE's (a gib is a prop, and IVP's own rest check sleeps it), for a corpse the
                // client's active-list walk reaches (`physics.cpp:449-466`): its bounds first (`ragdoll.cpp:194-215`), then the
                // settle check (`:218`) — and neither for a corpse off the list.
                if (!ragdoll.IsDebris && (_awakeBefore.Contains(entity) || ragdoll.AnyAwake))
                {
                    _updates[entity] = new CorpseUpdate(
                        (_updates.TryGetValue(entity, out CorpseUpdate? last) ? last.Count : 0) + 1,
                        ragdoll.AllAsleep ? ragdoll.ExactBounds() : null);

                    // `CheckSettleStationaryRagdoll` measures on `gpGlobals->curtime`, the client tick a pause held and a slam
                    // moves (B880 review 14, item 5).
                    ragdoll.CheckSettle(Clock.CurTickAt(_worldTick) * (double)interval);
                }

                WatchForAFall(entity, ragdoll);
            }

            AddBornAt(corpses, births, _worldTick, tick, interval, seconds, seeded);
        }

        SteppingTicks += System.Diagnostics.Stopwatch.GetTimestamp() - steppingFrom;

        for (int index = 0; index < births.Length; index++)
        {
            CorpseRequest corpse = corpses[index];

            if (!IsRunning(corpse, births[index]))
            {
                continue;
            }

            IvpRagdoll ragdoll = _running[corpse.EntityIndex].Ragdoll;
            // Read, never kept: `Place` copies the one body it needs and the root is a value (finding 82).
            (Vector3 Position, Quaternion Orientation)[] state = ragdoll.State();

            _roots[corpse.EntityIndex] = state[0].Position;
            _contacts[corpse.EntityIndex] = ragdoll.Contacts;
            Place(corpse, state);

            // Stryker disable once : a mutant that empties the guard body leaves 'entity'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (corpse.Entity is not { } entity)
            {
                continue;
            }

            entity.Ragdoll = ragdoll.PoseHook;

            // `RagdollMoved`'s `SetAbsOrigin( GetRagdollOrigin() )`, the first element (`c_baseanimating.cpp:4608`, B69).
            entity.RagdollOrigin = state[0].Position;

            // **`C_ClientRagdoll::LastBoneChangedTime()` returns the physics update time** (`c_baseanimating.cpp:587`), which
            // `CRagdoll::VPhysicsUpdate` advances only while the body moves — so a stepped corpse's pose is rebuilt, and one asked
            // for the same tick again is a cache hit, which is how the engine draws a pile of settled corpses for free.
            if (stepped)
            {
                entity.LastBoneChangedTime = seconds;
            }

            // **Seeding poses the entity out of band with the ragdoll detached**, which marks the frame built — so this frame's own
            // `SetupBones` would be a cache hit and the hook just attached would never run.
            if (seeded.Contains(corpse.EntityIndex))
            {
                entity.InvalidateBoneCache();
            }
        }
    }

    /// <summary>Takes every corpse the moment no longer asks for out of the world — <c>EndFadeOut</c> → <c>ClearRagdoll</c>.</summary>
    /// <param name="corpses">Every corpse the moment carries, seen or not.</param>
    /// <remarks>
    /// **A faded corpse leaves the physics world, which is what makes a seek cheap** (owner, 2026-09-19). The fade is already
    /// what bounds a rebuild — after a seek `RagdollFade.Rewound` treats every corpse as unseen, so only deaths in the last
    /// fifteen seconds are replayed — but until now nothing ever removed one, so a body that had faded from the screen went on
    /// sleeping in the environment and every later rebuild carried it again.
    ///
    /// **Absence from <paramref name="corpses"/> is the signal**: the moment carries every corpse it still holds, seen or not,
    /// so one that is gone from the list has faded rather than merely been culled.
    ///
    /// **A gib's placement and mass centre go with it whether it ran or was shown from the record** (B746): a faded piece's
    /// handle is null, and one shown again from the record must be placed again rather than skipped as unchanged.
    /// </remarks>
    private void Retire(IReadOnlyList<CorpseRequest> corpses)
    {
        if (_running.Count == 0 && _placements.Count == 0 && _shown.Count == 0)
        {
            return;
        }

        // Both owned and cleared rather than made per call (finding 83: 54 MB per 20 s of f12's corpse record).
        HashSet<int> asked = _asked;
        asked.Clear();

        for (int index = 0; index < corpses.Count; index++)
        {
            asked.Add(corpses[index].EntityIndex);
        }

        List<int> retiring = _retiring;
        retiring.Clear();

        foreach ((int entity, _) in _running)
        {
            if (!asked.Contains(entity))
            {
                retiring.Add(entity);
            }
        }

        foreach (int entity in retiring)
        {
            _running[entity].Ragdoll.Destroy();
            _running.Remove(entity);
            _roots.Remove(entity);
            _updates.Remove(entity);
            _contacts.Remove(entity);
        }

        // A corpse shown from the record has a root and no running body: one a rewind takes back into its death animation has none.
        Forget(_roots, asked);
        Forget(_placements, asked);
        Forget(_massCentres, asked);
        Forget(_shown, asked);
    }

    /// <summary>Removes every entry the moment no longer asks for.</summary>
    private void Forget<T>(Dictionary<int, T> byEntity, HashSet<int> asked)
    {
        List<int> gone = _retiring;
        gone.Clear();

        foreach (int entity in byEntity.Keys)
        {
            if (!asked.Contains(entity))
            {
                gone.Add(entity);
            }
        }

        foreach (int entity in gone)
        {
            byEntity.Remove(entity);
        }
    }

    /// <summary>Where each gib is, as its entity's origin and angles — what a baked gib is drawn at (B409).</summary>
    /// <remarks>
    /// **`C_PhysPropClientside`'s origin and angles follow its physics object**: vphysics' `GetPosition( &amp;origin, &amp;angles )`
    /// makes a matrix from the core and reads the angles back with `MatrixAngles`. A gib has no skeleton — every TF2 gib model is
    /// baked — so this, not a bone pose, is what places it.
    /// </remarks>
    public IReadOnlyDictionary<int, (Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles)> Placements => _placements;

    private readonly Dictionary<int, (Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles)> _placements = [];

    /// <summary>Records a gib's placement from its one body's state; a corpse is posed through its bones instead.</summary>
    private void Place(CorpseRequest corpse, (Vector3 Position, Quaternion Orientation)[] state)
    {
        if (!corpse.Gib || state.Length == 0)
        {
            return;
        }

        (Vector3 position, Quaternion orientation) = state[0];
        float[] matrix = StudioBones.FromQuaternion(
            (orientation.X, orientation.Y, orientation.Z, orientation.W), (position.X, position.Y, position.Z));

        _placements[corpse.EntityIndex] = (position, ValveMatrix.MatrixAngles(matrix));

        // `GetMassCenterLocalSpace()` carried to the world by `CollisionToWorldSpace`, the prop's own transform (B746).
        if (corpse.Ragdoll.Elements.Count > 0)
        {
            _massCentres[corpse.EntityIndex] = position + Vector3.Transform(corpse.Ragdoll.Elements[0].MassCenter, orientation);
        }
    }

    /// <summary>
    /// Each gib's world mass centre, by entity index: <c>GetMassCenterLocalSpace()</c> through <c>CollisionToWorldSpace</c>, what
    /// the observer views stand on (<c>c_tf_player.cpp:6826-6829</c>, <c>:7209-7211</c>, B746). Only gibs in the moment.
    /// </summary>
    public IReadOnlyDictionary<int, Vector3> MassCentres => _massCentres;

    private readonly Dictionary<int, Vector3> _massCentres = [];

    /// <summary>Each corpse's pose as the record holds it at this tick, or false — changing nothing — when any corpse is missing from it.</summary>
    /// <remarks>
    /// **All or none**, so a moment never mixes a recorded corpse with a live one in two different environments. A pose that is a
    /// new array marks the bones changed, as a stepped corpse's are; the same array again is the settled corpse's cache hit.
    /// </remarks>
    private bool ShowRecorded(CorpseRecord record, IReadOnlyList<CorpseRequest> corpses, int tick, double seconds)
    {
        (Vector3 Position, Quaternion Orientation)[][] states = new (Vector3, Quaternion)[corpses.Count][];

        for (int index = 0; index < corpses.Count; index++)
        {
            CorpseRequest corpse = corpses[index];

            if (corpse.RecordedUnder is not { } born || !record.TryGet(corpse.EntityIndex, born, tick, out (Vector3 Position, Quaternion Orientation)[]? state))
            {
                return false;
            }

            states[index] = state!;
        }

        for (int index = 0; index < corpses.Count; index++)
        {
            CorpseRequest corpse = corpses[index];
            (Vector3 Position, Quaternion Orientation)[] state = states[index];

            // The record's update at that tick, or none — a corpse at its death tick has had no update, and a stale one would
            // keep the last seek's box and count (B702).
            if (record.UpdateAt(corpse.EntityIndex, corpse.RecordedUnder!.Value, tick) is { } update)
            {
                _updates[corpse.EntityIndex] = update;
            }
            else
            {
                _updates.Remove(corpse.EntityIndex);
            }

            if (_shown.TryGetValue(corpse.EntityIndex, out (Vector3, Quaternion)[]? was) && ReferenceEquals(was, state) &&
                (corpse.Entity is null || corpse.Entity.Ragdoll is not null))
            {
                continue;
            }

            _shown[corpse.EntityIndex] = state;
            _roots[corpse.EntityIndex] = state.Length > 0 ? state[0].Position : Vector3.Zero;
            Place(corpse, state);

            if (corpse.Entity is { } entity)
            {
                RagdollBody body = corpse.Ragdoll;
                entity.Ragdoll = (into, written) => body.PoseInto(state, into, written);
                entity.RagdollOrigin = state.Length > 0 ? state[0].Position : null;
                entity.LastBoneChangedTime = seconds;
            }
        }

        return true;
    }

    /// <summary>The pose each corpse was last shown from the record with, by entity index.</summary>
    private readonly Dictionary<int, (Vector3, Quaternion)[]> _shown = [];

    /// <summary>A running corpse's pose now, in the ragdoll's own buffer — what <see cref="CorpseRecord"/> compares and copies.</summary>
    /// <param name="entity">The index the corpse is drawn under.</param>
    /// <returns>The pose, valid until the ragdoll is read again; null when that corpse is not in the world.</returns>
    internal (Vector3 Position, Quaternion Orientation)[]? StateOf(int entity) =>
        _running.TryGetValue(entity, out (IvpRagdoll Ragdoll, int) live) ? live.Ragdoll.State() : null;

    /// <summary>A corpse's last physics update, or null before its first — what <see cref="CorpseRecord"/> keeps beside the pose.</summary>
    internal CorpseUpdate? UpdateOf(int entity) => _updates.GetValueOrDefault(entity);

    /// <summary>
    /// The tick a corpse is seeded at: its death when known and no later than now; else, for a corpse already in the
    /// world, the tick it was seeded at; else now.
    /// </summary>
    /// <remarks>
    /// **A corpse with no recorded death keeps the birth it was given**, or every tick would make it a new corpse: the first draw's
    /// tick is its birth from then on, as it was when each corpse had its own simulation.
    /// </remarks>
    private int BirthOf(CorpseRequest corpse, int tick)
    {
        if (corpse.BornAt is { } known && known <= tick)
        {
            return known;
        }

        return _running.TryGetValue(corpse.EntityIndex, out (IvpRagdoll, int Born) live) && corpse.BornAt is null ? live.Born : tick;
    }

    /// <summary>Whether this corpse — its entity at this birth — is the one in the world, rather than an earlier corpse whose index it reuses.</summary>
    private bool IsRunning(CorpseRequest corpse, int birth) =>
        _running.TryGetValue(corpse.EntityIndex, out (IvpRagdoll, int Born) live) && live.Born == birth;

    /// <summary>Puts every corpse that died at a tick into the world, seeded from its death pose.</summary>
    private void AddBornAt(
        IReadOnlyList<CorpseRequest> corpses, int[] births, int at, int tick, float interval, double seconds, HashSet<int> seeded)
    {
        for (int index = 0; index < births.Length; index++)
        {
            CorpseRequest corpse = corpses[index];
            int birth = births[index];

            if (birth != at || IsRunning(corpse, birth))
            {
                continue;
            }

            // The one this index had before is not this one's.
            _blows.Remove(corpse.EntityIndex);

            // Stryker disable once : a mutant that empties the guard body leaves 'start'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            // Seeded at the birth's `curtime`: the span back to it is on the client's clock, as `seconds` is (B880 review 14).
            double seedSeconds = seconds - ((Clock.CurTickAt(tick) - Clock.CurTickAt(birth)) * interval);

            if (Seed(corpse, seedSeconds) is not { } start)
            {
                continue;
            }

            IvpRagdoll ragdoll;

            if (corpse.Gib)
            {
                // **A gib is a physics prop, thrown with `AddVelocity( rndVel, angVelocity )`** (`BreakModelCreateSingle`,
                // `physpropclientside.cpp:787-796`, B409) — not a ragdoll with a killing blow.
                ragdoll = IvpRagdoll.CreateProp(_world!, corpse.Ragdoll, start);
                (float X, float Y, float Z) throwAt = corpse.Velocity ?? (0f, 0f, 0f);
                (float X, float Y, float Z) spin = corpse.Spin ?? (0f, 0f, 0f);
                ragdoll.AddVelocity(new Vector3(throwAt.X, throwAt.Y, throwAt.Z), new Vector3(spin.X, spin.Y, spin.Z));

                // A decapitated head's "rotational damping so it doesn't roll so much" (`CreatePlayerGibs`, :7492-7499), B746.
                if (corpse.RotationDampingScale.CompareTo(1f) != 0)
                {
                    ragdoll.ScaleRotationDamping(corpse.RotationDampingScale);
                }
            }
            else
            {
                ragdoll = IvpRagdoll.Create(_world!, corpse.Ragdoll, start);

                // **The killing blow, applied at creation exactly as `RagdollCreate` does** (B58), staged so it lands on the first
                // step — and before the inherited velocity, `CRagdoll::Init`'s order (`ragdoll.cpp:115`, `:121`): each push ends in a limit.
                if (corpse.Force is { } blow)
                {
                    ragdoll.Kill(new Vector3(blow.X, blow.Y, blow.Z), corpse.ForceBone ?? -1);
                    _blows[corpse.EntityIndex] = blow;
                }

                if (corpse.Velocity is { } inherited)
                {
                    ragdoll.Inherit(new Vector3(inherited.X, inherited.Y, inherited.Z));
                }
            }

            // `CRagdoll::Init`: "It's moving now..." — the clock at creation (`ragdoll.cpp:124-125`).
            ragdoll.LastOriginChange = Clock.CurTickAt(at) * (double)interval;
            _running[corpse.EntityIndex] = (ragdoll, birth);
            _born[corpse.EntityIndex] = birth;
            _seeded[corpse.EntityIndex] = start.Length > 0 ? start[0].Position : Vector3.Zero;
            Placed?.Invoke(corpse, start);
            _seedSeconds[corpse.EntityIndex] = seedSeconds;
            seeded.Add(corpse.EntityIndex);
        }
    }

    /// <summary>Each element's starting state, read from the entity posed at its death with the ragdoll detached.</summary>
    /// <remarks>
    /// **Detached, and the cache blown first** — `ForceSetupBonesAtTime` opens with `InvalidateBoneCache(); // blow the cached prev
    /// bones` (`c_baseanimating.cpp:4763`). Attached, the seed would read the simulation's own previous output.
    /// </remarks>
    private static (Vector3 Position, Quaternion Orientation)[]? Seed(CorpseRequest corpse, double seconds)
    {
        // **A gib is created at its spawn transform, not from a pose**: `CreateGibsFromList` hands `BreakModelCreateSingle` a
        // position and `params.angles` — the player's render angles — and a gib's one body is its model's own transform (B409).
        if (corpse.Gib && corpse.Spawn is { } spawn)
        {
            (float x, float y, float z, float w) = StudioBones.FromAngles(0f, spawn.Yaw, 0f);
            return [.. System.Linq.Enumerable.Repeat((spawn.Origin, new Quaternion(x, y, z, w)), corpse.Ragdoll.Elements.Count)];
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'entity'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (corpse.Entity is not { } entity)
        {
            return null;
        }

        entity.Ragdoll = null;
        entity.InvalidateBoneCache();

        // **With the head on** (B746): the engine seeds from the player's own bones (`GetRagdollInitBoneArrays`), which no
        // decapitation touched; a zeroed head basis would hand the head element no orientation. Rebuilt for the draw after.
        bool posedForSeed;
        entity.BaseTransform = true;

        try
        {
            posedForSeed = entity.SetupBones(StudioBoneFlags.UsedByAnything, seconds);
        }
        finally
        {
            entity.BaseTransform = false;
        }

        if (!posedForSeed)
        {
            entity.InvalidateBoneCache();
            return null;
        }

        BoneAccessor posed = entity.Bones;
        (Vector3 Position, Quaternion Orientation)[] start = new (Vector3, Quaternion)[corpse.Ragdoll.Elements.Count];

        for (int element = 0; element < start.Length; element++)
        {
            int bone = corpse.Ragdoll.Elements[element].BoneIndex;

            if (bone < 0 || bone >= posed.Count)
            {
                start[element] = (Vector3.Zero, Quaternion.Identity);
                continue;
            }

            ReadOnlySpan<float> matrix = posed.Bone(bone);
            (float x, float y, float z, float w) = StudioBones.ToQuaternion(matrix);

            start[element] = (new Vector3(matrix[3], matrix[7], matrix[11]), new Quaternion(x, y, z, w));
        }

        // The seed's head-on bones must not be the ones drawn.
        entity.InvalidateBoneCache();

        return start;
    }

    /// <summary>Records the tick a corpse first drops out of the world, and the highest place it had touched (B58, B306).</summary>
    /// <remarks>
    /// **The highest place, not the most recent**: a body sinking through a surface keeps finding contacts the whole way down, so a
    /// most-recent reference follows it and the gap never grows.
    /// </remarks>
    private void WatchForAFall(int entity, IvpRagdoll ragdoll)
    {
        Vector3 root = ragdoll.State()[0].Position;
        (double X, double Y, double Z) at = (root.X, root.Y, root.Z);
        int contacts = ragdoll.Contacts;

        if (contacts > 0 && (!_touched.TryGetValue(entity, out (double X, double Y, double Z) touched) || at.Z > touched.Z))
        {
            _touched[entity] = at;
        }

        if (!_fell.ContainsKey(entity) && _touched.TryGetValue(entity, out (double X, double Y, double Z) last) && at.Z - last.Z < FallenThrough)
        {
            _fell[entity] = (_worldTick, contacts, last);
        }
    }
}
