using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The particle effects a scene is running, one per live projectile (B373).
/// </summary>
/// <remarks>
/// **A rocket's trail follows the rocket**, so an effect is owned per ENTITY and stepped with it —
/// `ParticleProp()->Create( "rockettrail", PATTACH_POINT_FOLLOW, "trail" )`
/// (`c_tf_projectile_rocket.cpp:67`) attaches to the projectile and moves with it, rather than
/// being a one-shot at the spawn point.
///
/// **An effect outlives its projectile by design.** A rocket explodes and its trail hangs in the
/// air for the particles' remaining lifetime; removing the effect with the entity would cut the
/// trail off at the blast, which is the opposite of what an explosion looks like. So an effect
/// whose entity is gone stops EMITTING and keeps stepping until it is empty.
///
/// **Which system a projectile uses is the engine's own choice** and is read from
/// `CreateTrails`: `rockettrail` normally, `rockettrail_underwater` when the origin is in
/// `MASK_WATER`, `rockettrail_airstrike` for a launcher with the `mini_rockets` attribute. Only the
/// first is resolved here — the other two need the water volume and the launcher's attributes, and
/// picking one without them would be a guess wearing a citation.
/// </remarks>
public sealed class ParticleEffects
{
    /// <summary>The class whose trail this draws.</summary>
    /// <remarks>
    /// **Only the rocket for now, and stated rather than implied.** Pipebombs, arrows and flares
    /// each name their own system, and adding one is adding a row here once its definition has been
    /// read — not a change to this class.
    /// </remarks>
    public const string RocketClass = "CTFProjectile_Rocket";

    /// <summary>The system a rocket's trail uses.</summary>
    public const string RocketTrail = "rockettrail";

    /// <summary>
    /// The renderer whose parameters clock the sheet — the most-used one TF2 ships, by the census.
    /// </summary>
    private const string AnimatedSprites = "render_animated_sprites";

    /// <summary>The shader that turns a card itself (<see cref="SpriteFacing"/>).</summary>
    private const string SpriteCard = "SpriteCard";

    /// <summary>The demo tick this last advanced to, so a still advances nothing.</summary>
    private double _tick = double.NaN;

    /// <summary>The live effects, by the entity they follow.</summary>
    private readonly Dictionary<int, ParticleEffect> _running = [];

    /// <summary>The trails made on a played frame, which are never replayed from their rocket's start.</summary>
    private readonly HashSet<int> _playedFrom = [];

    /// <summary>The entities that still exist this tick, reused to avoid allocating per frame.</summary>
    private readonly HashSet<int> _alive = [];

    /// <summary>The one-shots, by their caller's key. See <see cref="Bursts"/>.</summary>
    private readonly Dictionary<long, RunningBurst> _bursts = [];

    /// <summary>The moment <see cref="Bursts"/> last showed; NaN before the first call, which no burst fired after.</summary>
    private double _burstShown = double.NaN;

    /// <summary>The tick <see cref="Bursts"/> last advanced to, so a backward seek can be recognised.</summary>
    private int _burstTick;

    /// <summary>How many effects are running.</summary>
    public int Count => _running.Count;

    /// <summary>
    /// The client's clock the effects simulate on (B880 review 14, item 1): `ParticleMgr()->Simulate( gpGlobals->frametime )`
    /// (cdll_client_int.cpp:2234), and `frametime` is 0 on a frame a server pause holds (`GetFrameTime`,
    /// engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1800a4040</c>), so every age, step, stop and sleep time is counted on
    /// <see cref="ClientClock.ClientTickAt"/>; only a past tick's points and dormancy are asked of the recording, at
    /// <see cref="ClientClock.DemoTickAt"/>.
    /// </summary>
    public ClientClock Clock { get; set; } = ClientClock.None;

    /// <summary>The sheet each system's material carries, for `Lifetime From Sequence`; null before a map's materials load.</summary>
    public Func<ParticleSystem, IReadOnlyList<SheetSequence>?>? Sheets { get; set; }

    /// <summary>How many one-shots are running.</summary>
    public int BurstCount => _bursts.Count;

    /// <summary>Stopwatch ticks spent replaying rebuilt bursts, ever — a seek's cost, which D217's checkpoints are to carry.</summary>
    /// <remarks>
    /// **Summed thread time, not wall time**: each replay's asking (frame thread) and simulation (whichever worker took it)
    /// added up, so on the workers it can exceed the frame it ran in. The frame's own span is `camera particles/bursts/step`.
    /// </remarks>
    public long ReplayTicks { get; private set; }

    /// <summary>Whether the last <see cref="Bursts"/> call landed — a seek, or a clock that went backwards — and so rebuilt.</summary>
    public bool Landed { get; private set; }

    /// <summary>Steps taken replaying rebuilt bursts, ever.</summary>
    public long ReplaySteps { get; private set; }

    /// <summary>The most one frame simulates — `if( flTimeDelta &gt; 0.1f ) flTimeDelta = 0.1f;` (particlemgr.cpp:1947).</summary>
    private const float FrameStepLimit = 0.1f;

    /// <summary>Effects held, summed over every call of <see cref="Bursts"/> and <see cref="Update"/> — alive per frame.</summary>
    public long Alive { get; private set; }

    /// <summary>Steps taken on played frames, bursts and trails, counted at each step; a replay's are <see cref="ReplaySteps"/>.</summary>
    public long Steps { get; private set; }

    /// <summary>Played frames on which a burst stood asleep, once per burst per frame (`BuildParticleSimList`'s skip).</summary>
    public long Slept { get; private set; }

    /// <summary>Effects with particles handed to the draw by the scene's <see cref="Build(Vector3, Vector3, Vector3, IReadOnlyDictionary{string, ParticleMaterial}, CollationView)"/>.</summary>
    public long Gathered { get; private set; }

    /// <summary>What every effect asks of the game (B984); set by the caller before each frame's steps.</summary>
    /// <remarks>*Interpolated*: a replay's earlier ticks are answered as the frame stands, the local player and the doors where they are now.</remarks>
    public ParticleQuery Query { get; } = new();

    /// <summary>What a finished burst keeps in place of its effect: nothing to draw, nothing to hold.</summary>
    private static readonly ParticleEffect Spent = SpentMarker();

    /// <summary>The marker, simulated once so `IsFinished`'s first-frame flag is clear and it reads finished.</summary>
    private static ParticleEffect SpentMarker()
    {
        ParticleEffect spent = new(
            new ParticleSystem("spent", [], [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal)), null, null, 0);

        spent.Step(ParticleControlPoint.Unoriented(Vector3.Zero), 0f);

        return spent;
    }

    /// <summary>How many times a burst was built from its start, ever — counted where it is built.</summary>
    public int BurstBuilds { get; private set; }

    /// <summary>How many times one burst has been stepped, for a test or a diagnostic.</summary>
    /// <param name="key">The caller's key for it.</param>
    /// <returns>The step count, or −1 when no burst has that key.</returns>
    /// <remarks>
    /// **The value the code USED, carried out, not recomputed from the tick** (B243). A count derived here as
    /// `tick − burst.Tick` would agree with the arithmetic rather than with what was done, and the whole question
    /// is whether the stepping matches that arithmetic.
    /// </remarks>
    // Stryker disable once : removing TryGetValue leaves 'running' undeclared in ternary, CS0165 — B410.
    public int BurstSteps(long key) => _bursts.TryGetValue(key, out RunningBurst running) ? running.Stepped : -1;

    /// <summary>One running burst's own particles, for a test or a diagnostic.</summary>
    /// <param name="key">The caller's key for it.</param>
    /// <returns>The store, or null when no burst has that key.</returns>
    // Stryker disable once : removing TryGetValue leaves 'running' undeclared in ternary, CS0165 — B410.
    public ParticleStore? BurstParticles(long key) =>
        _bursts.TryGetValue(key, out RunningBurst running) ? running.Effect.Particles : null;

    /// <summary>One running burst's effect, children included, for the viewer's pixel pick.</summary>
    /// <param name="key">The caller's key for it.</param>
    /// <returns>The effect, or null when no burst has that key.</returns>
    // Stryker disable once : removing TryGetValue leaves 'running' undeclared in ternary, CS0165 — B410.
    public ParticleEffect? BurstEffect(long key) =>
        _bursts.TryGetValue(key, out RunningBurst running) ? running.Effect : null;

    /// <summary>One projectile's trail, children included, for a test or a diagnostic.</summary>
    /// <param name="entity">The projectile's entity index.</param>
    /// <returns>The effect, or null when that entity has none.</returns>
    public ParticleEffect? TrailEffect(int entity) => _running.GetValueOrDefault(entity);

    /// <summary>The seed an effect's identity fixes — the engine's seeded collection, for an effect a seek must reproduce (B469).</summary>
    /// <param name="identity">What tells this effect from every other: a burst's key, a trail's entity and spawn tick.</param>
    /// <returns>A non-zero seed.</returns>
    /// <remarks>
    /// **The TF2 client seeds every collection with <c>(int)this + Plat_MSTime()</c>** — a pointer and a clock, which no
    /// demo carries and no replay could repeat. D136's rule is to reproduce the mechanism and fix the input the way a
    /// replay needs, and the engine has a path for exactly that: a non-zero seed passed to `Init` is kept as is
    /// (<c>m_bIsScrubbable</c>, read in `particles.lib`). **Hashed rather than used raw** because the seed is added to
    /// every table index, so two keys one apart would draw the same numbers one particle apart; the Fibonacci hash puts
    /// neighbours far apart, as the engine's pointers, a whole collection apart, are. **Never 0**, which `Init` would
    /// take for "unseeded".
    /// </remarks>
    public static int SeedFor(long identity)
    {
        int seed = (int)(((ulong)identity * 0x9E3779B97F4A7C15UL) >> 32);

        return seed != 0 ? seed : 1;
    }

    /// <summary>How many collections <see cref="NextCreatedSeed"/> has seeded in this process.</summary>
    private static long _created;

    /// <summary>A seed for a collection with no identity a seek could fix — a HUD particle panel's, a model panel's (B490).</summary>
    /// <returns>A non-zero seed, different for every call.</returns>
    /// <remarks>
    /// **The engine's own input here is <c>(int)this + Plat_MSTime()</c>**, distinct per collection because two live
    /// collections never share an address. The stand-in keeps that distinctness and drops the clock: the creation count,
    /// through <see cref="SeedFor"/>. A panel runs on wall-clock time, so nothing seeks it; the count makes a run repeat
    /// itself given the same order of creation, which is the most a wall-clock panel can promise.
    /// </remarks>
    public static int NextCreatedSeed() => SeedFor(global::System.Threading.Interlocked.Increment(ref _created));

    /// <summary>The played steps <see cref="WarmUp"/> takes each system through after its creation frame.</summary>
    public const int WarmUpTicks = 3;

    /// <summary>Runs every precached system off the frame, so the first one born compiles nothing in it (B909).</summary>
    /// <param name="names">The systems precached at load (<c>LoadedMap.ParticleSystemsUsed</c>); a repeat is run once.</param>
    /// <param name="systems">Every loaded system, by name; a name with none is skipped.</param>
    /// <param name="materials">Every particle material, for the gather.</param>
    /// <param name="log">Where a system that throws is named.</param>
    /// <param name="stepped">
    /// Handed each scratch scene once it has run, for a test to read; null for the load, which keeps none, so the load holds
    /// one scene at a time.
    /// </param>
    /// <returns>How many systems were warmed.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Parity of readiness, not of mechanism.** The engine's particle code is native, so a system precached at level load
    /// (`PrecacheParticleSystem`, cdll_client_int.cpp:806-810; `CParticleSystemMgr::PrecacheParticleSystem` caches its
    /// materials, particles.h:405-406) has nothing left to compile when the first one is born. Ours is compiled on first
    /// call, which put 28.2 and 18.4 ms of main-thread JIT in the crit glow's first two frames on `b903_local.dem` (B909).
    ///
    /// **What is warmed:** each system is offered as a burst on one hitbox, so its model initializers and operators run; met
    /// on a played frame after it fired, so the creation frame's zero step is taken; then <see cref="WarmUpTicks"/> played
    /// steps, each followed by the main view's gather with no <see cref="CollationView"/>. Then one more scene offers the
    /// first warmed system <see cref="DefaultWorkerThreshold"/> + 1 times on a threaded lane, so the forked step
    /// (<see cref="WorkerLane.For"/> over <see cref="GameWorkers"/>, as playback's lane is) runs too; every other scene's
    /// lane is serial. **Not warmed:** sheets (<see cref="Sheets"/> is null here), a collated view's sleep and water passes,
    /// replays and the model panels' build.
    ///
    /// Each system runs in its own scene, so one that throws — a bad or custom `.pcf` system, which before failed only at its
    /// first birth — is logged and passed over without failing the map load. Its births are left out of
    /// <see cref="ParticleEffect.BirthsBySystem"/> (<see cref="ParticleEffect.Uncounted"/>), so `--measure` still counts
    /// playback's first. Seeded by its key, as every burst is, so nothing shared with playback changes.
    /// </remarks>
    public static int WarmUp(
        IReadOnlyList<string> names,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        IReadOnlyDictionary<string, ParticleMaterial> materials,
        ILogger log,
        Action<ParticleEffects>? stepped = null)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(systems);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(log);

        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        ParticleSystem? first = null;
        int found = 0;
        int warmed = 0;

        using IDisposable uncounted = ParticleEffect.Uncounted();

        foreach (string? name in names)
        {
            // A null name is skipped here, where a throw would fail the map load, not inside one system's scene.
            if (name is null || !seen.Add(name) || !systems.TryGetValue(name, out ParticleSystem? system))
            {
                continue;
            }

            found++;

            if (WarmedOrLogged(new ParticleEffects(), Offers(system, 1), systems, materials, log) is { } effects)
            {
                warmed++;
                first ??= system;
                stepped?.Invoke(effects);
            }
        }

        // Playback's lane forks a list longer than its threshold (`FramePresenter`'s `WorkerLane` over `GameWorkers`).
        if (first is not null)
        {
            ParticleEffects forking = new()
            {
                Workers = new WorkerLane(new GameWorkers { Degree = 2 }) { Threshold = DefaultWorkerThreshold },
            };

            if (WarmedOrLogged(forking, Offers(first, DefaultWorkerThreshold + 1), systems, materials, log) is { } forked)
            {
                stepped?.Invoke(forked);
            }
        }

        // Each count is the one taken where it happened: listed is the input, found a loaded system, warmed one that
        // ran.
        log.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"warmed {warmed} of {found} loaded particle systems among {names.Count} listed names"));

        return warmed;
    }

    /// <summary>A system offered as this many bursts, each on one hitbox.</summary>
    /// <remarks>Fired at tick 1 and met first at tick 0, so tick 1 is its creation frame and ticks 2 on are played steps.</remarks>
    private static ParticleBurst[] Offers(ParticleSystem system, int count)
    {
        ParticleControlPoint origin = new(Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
        (IReadOnlyList<ModelHitbox>, Vector3) posed = ([ModelHitbox.At(-Vector3.One, Vector3.One, Vector3.Zero)], Vector3.Zero);
        ParticleBurst[] offered = new ParticleBurst[count];

        for (int key = 0; key < count; key++)
        {
            offered[key] = new ParticleBurst(key, system, origin, 1) { Model = () => posed };
        }

        return offered;
    }

    /// <summary>One warm-up scene run, or null when it threw, named in the log.</summary>
#pragma warning disable CA1031 // A system's failure is any exception its own functions throw; it must not fail the map load (above).
    private static ParticleEffects? WarmedOrLogged(
        ParticleEffects effects,
        ParticleBurst[] offered,
        IReadOnlyDictionary<string, ParticleSystem> systems,
        IReadOnlyDictionary<string, ParticleMaterial> materials,
        ILogger log)
    {
        try
        {
            for (int tick = 0; tick <= WarmUpTicks + 1; tick++)
            {
                effects.Bursts(offered, PlaybackClock.DefaultIntervalPerTick, systems, tick);
                _ = effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials);
            }

            return effects;
        }
        catch (Exception failure)
        {
            log.LogWarning(failure, "{Message}", $"warming particle system '{offered[0].Definition.Name}' failed; it is not warmed");

            return null;
        }
    }
#pragma warning restore CA1031

    /// <summary>Steps every effect, starting one for each projectile that has none.</summary>
    /// <param name="projectiles">
    /// The live projectiles this tick: where each is, where it STARTED, and how many ticks ago
    /// that was. The last two are what let a trail met mid-flight be replayed along its path
    /// instead of appearing as a single puff at the rocket (B375); pass a null start for a
    /// projectile whose history is unknown, and it simply begins empty.
    /// </param>
    /// <param name="definition">The system to run, or null when it could not be read.</param>
    /// <param name="seconds">How long this step is.</param>
    /// <param name="others">
    /// Every system that could be a CHILD, by name — `rockettrail` names two, and a child reference
    /// is by name rather than by value. Null runs the trail alone, which is a rocket with smoke and
    /// no glow.
    /// </param>
    /// <param name="tick">
    /// The demo tick being shown. The simulation advances by how far this MOVED since the last
    /// call, so a viewer parked on one tick advances it not at all — which is what a paused engine
    /// does, and what stops a still from piling every particle on one spot (B375).
    /// </param>
    /// <param name="shown">The moment shown, fraction included, which the trails are stepped to (D221); null for <paramref name="tick"/>.</param>
    /// <param name="seeked">Whether this frame landed by a seek; every trail is then dropped and replayed from its rocket's start.</param>
    /// <param name="serials">
    /// Each projectile's serial, parallel to <paramref name="projectiles"/>, or null for all zero: a new projectile in an
    /// index is a new entity, whose trail is its own (B727).
    /// </param>
    /// <param name="frameRuns">
    /// Whether the frame runs — `gpGlobals->frametime` is not 0. One at the pause's floor steps nothing and keeps the last
    /// moment (<see cref="ClientClock.HeldAtThePauseFloor"/>; B880 review 16, item 2; review 17, item 2).
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="projectiles"/> is null.</exception>
    /// <remarks>
    /// **Stepped on the demo's own interval**, which is the same clock `RagdollProps` receives —
    /// a trail that advanced on wall-clock time would stretch when the viewer stutters and compress
    /// when it scrubs.
    /// </remarks>
    public void Update(
        IReadOnlyList<(int Entity, ParticleControlPoint At, ParticleControlPoint? From, int Ticks)>
            projectiles,
        ParticleSystem? definition,
        float seconds,
        IReadOnlyDictionary<string, ParticleSystem>? others = null,
        int tick = 0,
        double? shown = null,
        bool seeked = false,
        IReadOnlyList<int>? serials = null,
        bool frameRuns = true)
    {
        ArgumentNullException.ThrowIfNull(projectiles);

        if (definition is null)
        {
            return;
        }

        double now = shown ?? tick;

        // A frame that does not run takes no step back: the viewer's own pause draws the whole tick, and its frame time is 0.
        if (!seeked && ClientClock.HeldAtThePauseFloor(frameRuns, now, _tick, 1d))
        {
            now = _tick;
        }

        // **The simulation runs on DEMO time, not on frames.** This used to step once per rendered
        // frame, so a viewer sitting on one tick at 294 fps advanced the trail three hundred times
        // a second with the emitter frozen in place — every particle born at the same point, which
        // is exactly the dense puff the comparison against real TF2 showed where the engine has a
        // trail stretching back down the flight path (B375).
        //
        // **A paused demo advances nothing**, which is also what the engine does: particles are
        // stepped by the game clock, and a paused clock steps them not at all.
        //
        // **Once a FRAME, by the frame's demo time** (D221): `ParticleMgr()->Simulate( gpGlobals->frametime )`
        // (cdll_client_int.cpp:2234), however long the frame. **A seek replays a trail along its rocket's path** — the
        // replay below, from the projectile's start — rather than stepping it on today's point: every trail is dropped
        // and rebuilt, our addition as the bursts' is (D221).
        double advanced = now - _tick;
        double previous = _tick;

        _tick = now;
        _seconds = seconds;

        // NaN before the first call: the opening is not a played frame, whatever tick it opens on.
        bool played = !(seeked || double.IsNaN(advanced) || advanced < 0d || advanced > 200d);

        if (!played)
        {
            // **A seek throws every trail away, as `Bursts` does** (B420): backwards, or too far forwards to replay.
            // A trail whose rocket is gone fades only by ticks played forward, and a seek plays none — so kept, it
            // stayed for good and was gathered on every paused frame, and a later rocket reusing its entity index
            // inherited its particles. The rockets still flying replay their own from where they started, below.
            _running.Clear();
            _playedFrom.Clear();
            _trailSleep.Clear();
            _orphans.Clear();
            _serialOf.Clear();
        }

        // A played frame is one step, of at most 0.1 s (`UpdateAllEffects`, particlemgr.cpp:1947).
        // `gpGlobals->frametime` on the client's clock: 0 through a server pause (B880 review 14, item 1). Births stay on
        // the demo's ticks below, compared with the demo's ticks; only the time stepped is the client's.
        float last = MathF.Min(
            (float)((played ? Clock.ClientTickAt(now) - Clock.ClientTickAt(previous) : 0d) * seconds), FrameStepLimit);

        _alive.Clear();

        for (int p = 0; p < projectiles.Count; p++)
        {
            (int entity, ParticleControlPoint at, ParticleControlPoint? from, int ticks) = projectiles[p];
            int serial = serials is null ? 0 : serials[p];

            _alive.Add(entity);

            // **A projectile on an index whose last one is gone is a new projectile** (Fable review, item 3): the orphan
            // trail is dropped rather than inherited, which one asleep with live particles would otherwise be for good
            // (B420). The engine deletes the entity and its effect stops; the new one gets its own. **So is one under a new
            // serial with no frame between** (B727) — the old rocket deleted and the new one created in one packet.
            // ponytail: drops that old trail's remaining particles; key trails by (entity, serial) if a fading tail must
            // outlive its index's reuse.
            bool replaced = _serialOf.TryGetValue(entity, out int was) && was != serial;

            _serialOf[entity] = serial;

            bool orphaned = _orphans.Remove(entity);

            if (orphaned || replaced)
            {
                _running.Remove(entity);
                _playedFrom.Remove(entity);
                _trailSleep.Remove(entity);
            }

            if (!_running.TryGetValue(entity, out ParticleEffect? effect))
            {
                // Entity indices are reused, so the trail is identified by its entity AND the tick its track began.
                effect = new ParticleEffect(definition, others, Sheets, SeedFor(((long)(tick - ticks) << 32) | (uint)entity), Query);
                _running[entity] = effect;

                // `StartEmission` at creation: asleep at now plus the no-draw time unless a draw pushes it on (finding 84).
                _trailSleep[entity] = Clock.CurTickAt(now) + (ParticleEffect.SleepAfter(definition) / seconds);

                // **Made in the frame its rocket appeared, it simulates nothing of that frame** (B557 row 6):
                // `Simulate( 0.0f )` on the first frame (particlemgr.cpp:1572-1575), and it is never replayed. A rocket that
                // started before the last frame was met mid-flight — a seek, or the opening — and replays below (B375).
                if (played && tick - ticks > previous)
                {
                    _playedFrom.Add(entity);
                    effect.Step(at, 0f);
                    continue;
                }
            }

            // **Replay when the trail is EMPTY, not only on the frame it was created.** Keying it
            // to creation meant a projectile that appeared during a seek — before the tick settled,
            // when its history was not yet what it would be — got its one chance and missed, and
            // the trail stayed empty for as long as the viewer sat on that tick.
            // **A trail has a HISTORY, and a seek does not create one.** Measured against real TF2
            // at `cp_process_f12`: the engine's smoke stretches back along the rocket's whole flight
            // while ours was a single puff at the rocket. An effect met mid-flight has emitted
            // nothing, so it is replayed from where the projectile started — which is what TF2 does
            // the long way round, by restarting the demo and fast-forwarding through it (B375).
            //
            // **Straight-line replay is faithful for a rocket**: `DT_TFBaseRocket` networks
            // `m_vInitialVelocity` and nothing accelerates it, so interpolating spawn to now is the
            // path rather than an approximation of it. It would NOT be for anything that arcs,
            // which is why this takes the two ends rather than assuming them.
            if (effect.Empty && from is { } start && ticks > 0 && !_playedFrom.Contains(entity))
            {
                for (int step = 1; step <= ticks; step++)
                {
                    float along = (float)step / ticks;
                    int into = tick - ticks + step;

                    // Each replayed frame's `frametime` on the client's clock: 0 for one a server pause held.
                    effect.Step(
                        new ParticleControlPoint(
                            Vector3.Lerp(start.At, at.At, along),
                            at.Forward,
                            at.Right,
                            at.Up),
                        (float)((Clock.ClientTickAt(into) - Clock.ClientTickAt(into - 1)) * seconds));
                }

                continue;
            }

            if (last > 0f && TrailAsleep(entity, effect, now))
            {
                // Asleep, it is not simulated and its clock stands; its point is still read (particlemgr.cpp:1841-1853),
                // and one that moved simulates its bounds only (particlemgr.cpp:1785-1789), as a burst's does (B557 row 9).
                effect.SetControlPoint(0, at);

                if (effect.HasMoved())
                {
                    effect.SimulateBoundsOnly(last);
                }

                Slept++;
            }
            else if (last > 0f)
            {
                effect.Step(at, last);
                Steps++;
            }
            else
            {
                // A still frame reads the point all the same (particlemgr.cpp:1841-1853), as a burst's does.
                effect.SetControlPoint(0, at);
            }
        }

        // **An effect whose rocket is gone keeps stepping without emitting**, so the trail it
        // already laid fades on its own schedule rather than vanishing with the explosion.
        List<int>? finished = null;

        foreach ((int entity, ParticleEffect effect) in _running)
        {
            if (_alive.Contains(entity))
            {
                continue;
            }

            _orphans.Add(entity);

            if (last > 0f && TrailAsleep(entity, effect, now))
            {
                Slept++;
            }
            else if (last > 0f)
            {
                effect.Fade(last);
                Steps++;
            }

            // **`Empty` and not `Particles.Count`**, because a parent is not finished while a child
            // still has particles — *"make sure all children are finished"* (`particles.h:1630`).
            // Dropping on the parent's own count alone cuts a rocket's fire off the moment its
            // smoke runs out.
            if (effect.Empty)
            {
                (finished ??= []).Add(entity);
            }
        }

        foreach (int entity in finished ?? [])
        {
            _running.Remove(entity);
            _playedFrom.Remove(entity);
            _trailSleep.Remove(entity);
            _orphans.Remove(entity);
            _serialOf.Remove(entity);
        }

        Alive += _running.Count;
    }

    /// <summary>
    /// Whether a trail sits out this frame: collated by a view, at or past its sleep time with live particles of its own —
    /// `BuildParticleSimList`'s skip, `flNow` against `m_flNextSleepTime` (particlemgr.cpp:1775).
    /// </summary>
    private bool TrailAsleep(int entity, ParticleEffect effect, double now) =>
        _collating && _trailSleep.TryGetValue(entity, out double sleepAt) && Clock.CurTickAt(now) >= sleepAt && effect.Particles.Count > 0;

    /// <summary>Steps every one-shot, starting one for each that is offered and not already running.</summary>
    /// <param name="live">
    /// The bursts whose effects should be running at this tick — for explosions, everything that fired inside the
    /// caller's window. A burst already running stays running whether or not it is still offered.
    /// </param>
    /// <param name="seconds">How long one tick is.</param>
    /// <param name="others">Every system that could be a CHILD, by name, as <see cref="Update"/> takes it.</param>
    /// <param name="tick">The demo tick being shown.</param>
    /// <param name="shown">The moment shown, fraction included, which the bursts are stepped to; null for <paramref name="tick"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="live"/> is null.</exception>
    /// <remarks>
    /// **A burst's state is a function of how many TICKS have passed since it fired, never of how many times this
    /// was called.** A viewer drawing three hundred frames a second calls this five times a tick, and a burst
    /// stepped per call would run five times too fast — the fault B375 found in the rocket trail, where a paused
    /// viewer piled every particle of a flight onto one point.
    ///
    /// **So a burst met part way through catches up**, which is what a viewer seeking into the middle of an
    /// explosion must see: half-finished, not beginning.
    ///
    /// **And a backward seek rebuilds, because stepping is one-way.** An effect that has run forty ticks cannot be
    /// asked for its state at ten; it is thrown away and replayed from its own tick. `CorpsePhysics` does exactly
    /// this with the physics world (D179) and for the same reason. The cost is bounded by the caller's window:
    /// nothing is replayed further than the oldest burst it still offers.
    ///
    /// **A burst no longer offered keeps running until it is empty.** Cutting an explosion off because the
    /// window moved past its start is the same mistake as removing a rocket's trail with the rocket.
    ///
    /// **Played, a burst is stepped once a FRAME by the frame's demo time, on the frame's control points** (D221):
    /// `ParticleMgr()->Simulate( gpGlobals->frametime )` (cdll_client_int.cpp:2234) runs every frame after the view
    /// models are placed (`:2184`), and `UpdateControlPoint` re-reads each followed point (particle_property.cpp:427-446,
    /// 527-640). **However long the frame**: a played frame is one `Simulate( frametime )`, which cuts itself into
    /// sub-steps. A frame that does not move the clock — a paused one — steps nothing and still reads its points.
    ///
    /// **A seek rebuilds, and that is OUR addition, not the engine's** (D221): on <paramref name="seeked"/>, or a clock
    /// that went backwards, the effect is replayed from its start a tick at a time, each at that tick's points, then the
    /// fraction — so an effect met mid-life is shown mid-life, and the same after any seek to that moment.
    /// </remarks>
    /// <param name="seeked">Whether this frame landed by a transport jump rather than by playing; false for a played
    /// frame of any length.</param>
    /// <param name="frameRuns">
    /// Whether the frame runs. One that does not, drawn at the pause's whole-tick floor, keeps the last moment: no burst
    /// steps back and none is rebuilt (B880 review 17, item 2; <see cref="ClientClock.HeldAtThePauseFloor"/>).
    /// </param>
    public void Bursts(
        IReadOnlyList<ParticleBurst> live,
        float seconds,
        IReadOnlyDictionary<string, ParticleSystem>? others,
        int tick,
        double? shown = null,
        bool seeked = false,
        bool frameRuns = true)
    {
        ArgumentNullException.ThrowIfNull(live);

        double now = shown ?? tick;

        if (!seeked && ClientClock.HeldAtThePauseFloor(frameRuns, now, _burstShown, 1d))
        {
            now = _burstShown;
        }

        // The frame's simulation time and tick, which a draw in `Build` pushes the sleep time from.
        _burstNow = now;
        _seconds = seconds;

        // **A seek backwards throws every burst away rather than trying to unwind one.** Each is then rebuilt
        // below from whatever the caller still offers, so the answer at this tick does not depend on how the
        // viewer arrived at it — which is the property a scrub needs and a live client never does.
        //
        // **This is NOT redundant with the per-burst rebuild below**, which was the first thing sabotage said
        // about it: for a burst the caller still offers, `Stepped > wanted` rebuilds it anyway and removing this
        // line reddened nothing. What it alone handles is a burst the caller has stopped offering — one that
        // fired AFTER the tick now being shown. Without it that effect keeps running and keeps drawing, so
        // scrubbing back before an explosion leaves the explosion on screen.
        if (tick < _burstTick)
        {
            _bursts.Clear();
        }

        // A clock that went backwards landed as surely as a flagged seek did.
        bool landedHere = seeked || tick < _burstTick;

        Landed = landedHere;

        if (landedHere)
        {
            _spent.Clear();
        }

        _burstTick = tick;
        _offered.Clear();
        _longest.Clear();

        double previousShown = _burstShown;

        _burstShown = now;

        // By reference, not `foreach`: a by-value walk copied the whole reference-holding struct per element through a
        // write barrier (B592, profile 2026-10-24). The caller's list is not changed while this runs.
        // Held for the frame so a slot can name its offer by index and a worker read it by reference.
        _offerList = live as List<ParticleBurst>;
        _offerArray = _offerList is null ? live as ParticleBurst[] ?? [.. live] : null;

        ReadOnlySpan<ParticleBurst> offered = Offered;

        // **Three passes, as `UpdateNewEffects` makes them** (particlemgr.cpp:1841-1904, finding 103): everything that reads
        // or writes this collection or asks a caller's callback, serially and in offer order — the engine's `Update` and
        // `BuildParticleSimList`; the played steps, one effect each, on `r_threaded_particles`' fork-join — its
        // `ProcessPSystem`; then every write, in offer order again, so `_bursts` is mutated in exactly the serial sequence
        // and enumerates in the serial order — as `DetectChanges` runs after the join.
        _slotsUsed = 0;
        _slotsFlushed = 0;

        for (int each = 0; each < offered.Length; each++)
        {
            ref readonly ParticleBurst burst = ref offered[each];

            // **A key offered twice sees its first offer's write**, as the serial loop did: what is pending lands first.
            if (!_offered.Add(burst.Key))
            {
                FlushBursts(seconds);
            }

            // Its age on the client's clock (B880 review 14, item 1): a server pause between its dispatch and now ages it
            // not at all. Whether it fired yet is the demo's question, since a pause holds every tick inside it at one time.
            double fired = Clock.ClientTickAt(burst.Tick);
            double wanted = Clock.ClientTickAt(now) - fired;

            if (now < burst.Tick)
            {
                // Offered before it fires. Nothing to show yet, and starting it would run it early.
                continue;
            }

            // **Finished while playing, it is gone** — `CParticleMgr` removes an effect once `IsFinished` (particles.h:1119)
            // and only a new dispatch makes another. An entity's stopless dispatch is offered for the rest of the demo, so
            // an owner unposed for a frame dropped them all, and posed again replayed each from its own tick: 90 rocket-jump
            // smokes, a 248 ms frame on f12 every few seconds (finding 84).
            //
            // **And one past its definition's whole life is not built by playing**: it would have finished. Out of view is
            // not dormant, so the engine made it at its dispatch, and one inside its life IS built, replayed from its own
            // tick. A held one is never skipped: asleep, its clock stands. Built anyway, a player out of view at the seek had
            // every past rocket-jump smoke, all long finished, replayed in one frame (finding 84).
            if (_spent.Contains(burst.Key))
            {
                continue;
            }

            if (!landedHere && !_bursts.ContainsKey(burst.Key) && wanted * seconds > LifeOf(burst.Definition, others))
            {
                _spent.Add(burst.Key);
                continue;
            }

            double noDraw = ParticleEffect.SleepAfter(burst.Definition) / seconds;

            // Stryker disable all : 'running' is declared by the TryGetValue before a '||' and read after it, so the
            // Logical mutator's switch leaves it unassigned (CS0165) and Safe Mode drops the method — B410.
            bool rebuild = !_bursts.TryGetValue(burst.Key, out RunningBurst running) ||
                seeked ||
                running.SimulatedTo > wanted;

            // **A release removes an asleep effect at once** (`StopEmission( NULL, false, true )`, particle_property.cpp:
            // 267-278): `flNow`, the last simulation's time, at or past `m_flNextSleepTime` (B69).
            if (burst.Released && !rebuild && CurAge(Clock, running.Tick, running.SimulatedTo) >= running.NextSleep)
            {
                NextSlot(each).Remove = true;
                continue;
            }

            if (rebuild)
            {
                // **None is made on a dormant owner** (`!pEnt->IsDormant()`, c_particle_system.cpp:194): replayed or played, the same answer.
                // **Nor one the caller cannot place**: with no point to replay on it waits, and is built — replayed from its
                // own tick — once it can be placed. Only one already running sleeps.
                if (burst.DormantAt?.Invoke(burst.Tick) == true || burst.Undrawn)
                {
                    // Removed in the write pass, in offer order: a remove frees a slot a later insert reuses.
                    NextSlot(each).Remove = true;
                    continue;
                }

                // **Replayed from its own tick, whatever its age** — a seek answers what playing through shows, so it walks
                // the same ticks under the same rules; the replay stops early only once the effect can change no more.
                // `StartEmission` at creation sets the sleep time to now plus the no-draw time (particles.obj, Ghidra).
                // Its fire tick from creation: `Advance` asks curtime's age from it before `Commit` (B880 review 17, item 1).
                running = new RunningBurst(new ParticleEffect(burst.Definition, others, Sheets, SeedFor(burst.Key), Query), 0, 0d, false)
                {
                    NextSleep = noDraw, LastAt = burst.At, Tick = burst.Tick,
                };
                BurstBuilds++;
            }
            else if (running.Effect.Finished)
            {
                // **Finished and still offered: kept, and not stepped** — `IsFinished` has no particles and will make none
                // (particles.h:1119); stepping it is work with nothing to show. Kept so the offer does not rebuild it (B415).
                continue;
            }

            // Stryker restore all

            if (burst.End is { } end)
            {
                running.Effect.SetControlPoint(1, end);
            }

            // Once per offer: every step this frame — a replay's too — takes them as they are now.
            SetPoints(running.Effect, burst.Points);
            running.Effect.MarkedViewModel = burst.ViewModel;

            if (rebuild && burst.Standing)
            {
                running = Stood(running, burst, wanted, noDraw, seconds, now: burst.Tick > previousShown && !seeked, others);
            }

            BurstSlot slot = NextSlot(each);

            slot.Running = running;
            slot.Rebuild = rebuild;
            slot.Wanted = wanted;
            slot.Drawn = (int)Math.Floor(now);
            slot.NoDraw = noDraw;

            // **Counted by the loop, not assigned from `wanted`** (B243): the count says what was stepped.
            slot.Taken = running.Stepped;
            slot.ReachedTo = running.SimulatedTo;

            // **The creation frame simulates nothing of its own time** (B557 row 6): `ProcessPSystem` gives a new effect
            // `Simulate( 0.0f )` and clears its first-frame flag (particlemgr.cpp:1572-1575), and the next frame simulates
            // its whole frame time. Only for a burst that fired since the last frame, offered on a played one: one met
            // later than that — a seek, the opening, a window that moved — is replayed from its tick as before (D221).
            if (rebuild && !seeked && burst.Tick > previousShown)
            {
                running.Effect.Step(burst.At, 0f);
                slot.ReachedTo = wanted;
            }

            slot.NextSleep = running.NextSleep;
            slot.WasDormant = running.Dormant;
            slot.StopCleared = running.StopCleared;

            // **Undrawn, it follows the points it last had** — the caller could not place it this frame.
            slot.Current = burst.Undrawn ? running.LastAt : burst.At;

            // Asked once, and only when there is a step to take: posing a model is not free. Caller code, so asked here.
            slot.Posed = slot.ReachedTo < wanted && !burst.Undrawn ? burst.Model?.Invoke() : null;

            // A rebuild replays whole ticks first, each where its points were then (B527); the last step — the only one a
            // played frame takes — runs to this frame's moment on this frame's points.
            // `StopEmission` lands before the frame's `Simulate`, so a step that crosses the stop is split there.
            slot.StopAt = burst.StopTick is { } stopping ? Clock.ClientTickAt(stopping) - fired : double.MaxValue;
            slot.Fired = fired;
            slot.Clock = Clock;

            // **Every step is asked of the caller here, serially, and simulated on the workers** — the ends, the dormancy and,
            // for a replay, each tick's points (`History`) are caller code, asked as `Update` runs `UpdateControlPoint` before
            // the parallel simulation (particlemgr.cpp:1847). A played frame's steps are asked whole; a replay's in chunks
            // (`FlushBursts` asks the next when one is spent), since one that finishes early steps no more: at most one chunk
            // past where it finishes is asked, where the whole rest of its ticks would be. The replay itself is our addition (D221), and its simulation is most of a seek's landing
            // (docs/measurements/2026-11-08-landing-particle-rebuild.md), so it runs where a played step's does.
            Plan(slot, burst, ReplayChunk);
        }

        FlushBursts(seconds);

        // Nothing past the join holds the caller's list.
        _offerList = null;
        _offerArray = null;

        FadeUnoffered(now, seconds, seeked);
        Retire();
        Alive += _bursts.Count;
    }

    /// <summary>A map's own effect, moved on as `C_ParticleSystem::ClientThink` moves it (`c_particle_system.cpp:157-172`, B986).</summary>
    /// <remarks>
    /// Its points set, then `SkipToTime`, which moves the collection's clock and not the game's, which the sleep time is on.
    ///
    /// **Met later than it was made, one that never ends is as a client has it that came to the server a while ago**, which is this same
    /// skip to how long it had run by then: a map holds hundreds from its start, and a landing would replay each from there. The while is
    /// its longest particle's life, so everything it shows was born since, or its no-draw time if that is longer. What playing through
    /// shows differs in the draw of each particle alone.
    /// </remarks>
    private RunningBurst Stood(
        RunningBurst made, in ParticleBurst burst, double wanted, double noDraw, float seconds, bool now, IReadOnlyDictionary<string, ParticleSystem>? others)
    {
        double late = 0d;

        if (!now && burst.StopTick is null && double.IsPositiveInfinity(LifeOf(burst.Definition, others)))
        {
            double longest = ParticleEffect.LongestParticle(burst.Definition, others, Sheets) / seconds;

            // 0 for one whose particles never die: all it ever made is still there to see.
            late = Math.Max(0d, wanted - Math.Max(noDraw, longest));
        }

        made.Effect.SetControlPoint(0, burst.At);
        made.Effect.SkipToTime(burst.Skip + (float)(late * seconds));

        return made with { SimulatedTo = late, NextSleep = CurAge(Clock, made.Tick, late) + noDraw };
    }

    /// <summary>This frame's offers, by reference: the caller's own list or array, or a copy of anything else.</summary>
    private ReadOnlySpan<ParticleBurst> Offered =>
        _offerList is { } list ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list) : _offerArray;

    /// <summary>The caller's list for the frame, when it is one; the caller does not change it while <see cref="Bursts"/> runs.</summary>
    private List<ParticleBurst>? _offerList;

    /// <summary>The caller's array, or a copy of a list of another kind, for the frame.</summary>
    private ParticleBurst[]? _offerArray;

    /// <summary>The fork the played steps run on — `r_threaded_particles`' lane over the shared pool, which the viewer sets.</summary>
    public WorkerLane Workers { get; set; } = new() { Threshold = DefaultWorkerThreshold };

    /// <summary>The particle lane's threshold: a list of this many played steps or fewer runs serially.</summary>
    /// <remarks>0, 4 and 16 measured the same on f12 (docs/measurements/2026-10-26-threaded-particles-and-sun.md); kept as a guard for tiny lists.</remarks>
    public const int DefaultWorkerThreshold = 4;

    /// <summary>The next unit of this frame's burst work, reused between frames.</summary>
    private BurstSlot NextSlot(int offer)
    {
        if (_slotsUsed == _slots.Count)
        {
            _slots.Add(new BurstSlot());
        }

        BurstSlot slot = _slots[_slotsUsed++];

        slot.Offer = offer;
        slot.Remove = false;
        slot.Done = false;
        slot.SleptHere = false;
        slot.ReplayTicks = 0L;
        slot.Ends.Clear();
        return slot;
    }

    /// <summary>
    /// The last <see cref="Bursts"/> call's longest replays, longest first: the effect's name, the steps it replayed and the
    /// stopwatch ticks its asking and simulation took — each the value the replay itself used and counted (B243).
    /// </summary>
    /// <remarks>An instrument for a seek's landing (docs/measurements/2026-11-08-landing-replay-on-workers.md): one effect's
    /// replay runs tick after tick, so the longest bound the frame whatever the threads.</remarks>
    public IReadOnlyList<(string Name, int Steps, long Ticks)> LongestReplays => _longest;

    private readonly List<(string Name, int Steps, long Ticks)> _longest = [];

    /// <summary>How many replays <see cref="LongestReplays"/> keeps.</summary>
    public const int LongestReplaysKept = 3;

    /// <summary>Files one replay among the longest, if it is.</summary>
    private void KeepLongest(string name, int steps, long ticks)
    {
        int at = 0;

        while (at < _longest.Count && _longest[at].Ticks >= ticks)
        {
            at++;
        }

        if (at >= LongestReplaysKept)
        {
            return;
        }

        _longest.Insert(at, (name, steps, ticks));

        if (_longest.Count > LongestReplaysKept)
        {
            _longest.RemoveAt(_longest.Count - 1);
        }
    }

    /// <summary>How many of a replay's steps are asked of the caller at a time: one second of ticks.</summary>
    /// <remarks>
    /// A replay that finishes part way through a chunk leaves the rest of it unread; a played frame is asked whole. Set only
    /// by a test, to show the chunk's size changes no answer.
    /// </remarks>
    internal int ReplayChunk { get; init; } = 66;

    /// <summary>Steps every pending burst on the workers, then writes every pending burst in offer order.</summary>
    /// <remarks>
    /// **The join is here**, before any write, as `ParallelProcess` returns before `DetectChanges` (particlemgr.cpp:1869-1904).
    /// Only the slots with a step to take are handed out, so <see cref="WorkerLane.Threshold"/> counts real work. **A replay
    /// runs in rounds**: each round simulates the steps asked so far, then asks the next chunk of every replay not yet at its
    /// moment, serially, until none is left.
    /// </remarks>
    private void FlushBursts(float seconds)
    {
        _flushSeconds = seconds;

        while (true)
        {
            _toAdvance.Clear();

            for (int at = _slotsFlushed; at < _slotsUsed; at++)
            {
                if (!_slots[at].Remove && !_slots[at].Done)
                {
                    _toAdvance.Add(at);
                }
            }

            if (_toAdvance.Count == 0)
            {
                break;
            }

            Workers.For(_toAdvance.Count, _advanceSlot ??= AdvanceSlot);

            foreach (int at in _toAdvance)
            {
                BurstSlot slot = _slots[at];

                if (!slot.Done)
                {
                    Plan(slot, Offered[slot.Offer], ReplayChunk);
                }
            }
        }

        for (int at = _slotsFlushed; at < _slotsUsed; at++)
        {
            Commit(_slots[at]);
        }

        _slotsFlushed = _slotsUsed;
    }

    /// <summary>One worker's unit: a burst's asked steps, which touch its own effect and slot and nothing else.</summary>
    /// <remarks>
    /// **`Advance` is static** so it cannot reach this collection, its counters or a caller's callback: everything it
    /// reads was asked serially into the slot, which is what makes the job `ProcessPSystem`'s and nothing more.
    /// </remarks>
    private void AdvanceSlot(int index)
    {
        BurstSlot slot = _slots[_toAdvance[index]];

        if (slot.Rebuild)
        {
            // **Counted where it ran** (B243): each round's simulation, on whichever worker took it, beside the asking.
            long from = System.Diagnostics.Stopwatch.GetTimestamp();

            Advance(slot, Offered[slot.Offer], _flushSeconds, Clock);
            slot.ReplayTicks += System.Diagnostics.Stopwatch.GetTimestamp() - from;
            return;
        }

        Advance(slot, Offered[slot.Offer], _flushSeconds, Clock);
    }

    /// <summary>
    /// Curtime's age in ticks of a burst fired at a tick once some ticks of its run time have passed: the clock its sleep is
    /// stamped and asked on (B880 review 15, item 5).
    /// </summary>
    /// <remarks>
    /// `m_flNextSleepTime` is `Max( m_flNextSleepTime, GetLastSimulationTime() + m_flNoDrawTimeToGoToSleep )`
    /// (`particles_new.cpp:536`) and `BuildParticleSimList` compares it with `GetLastSimulationTime()` (`particlemgr.cpp:
    /// 1768-1775`), which `UpdateNewEffects` sets to `gpGlobals->curtime` (`:1833`) — curtime, which a slam moves; the step
    /// itself is the frame time, the run clock.
    /// </remarks>
    internal static double CurAge(ClientClock clock, int fired, double runAge) =>
        clock.CurTickAt(clock.DemoTickAt(clock.ClientTickAt(fired) + runAge)) - clock.CurTickAt(fired);

    /// <summary>
    /// A burst's next step ends, the owner's dormancy for each and, for a replay, each tick's points, asked of the caller on
    /// this thread: `Advance` walks the same ends, so a worker never calls caller code.
    /// </summary>
    /// <remarks>
    /// **The ends do not depend on the effect**: a sleeping step and a stepped one both move to the same end, and a
    /// finished one stops early, so this list is the steps `Advance` takes or a longer one. A played frame is asked to its
    /// moment; a replay <paramref name="chunk"/> steps at a time from where it reached.
    /// </remarks>
    private static void Plan(BurstSlot slot, in ParticleBurst burst, int chunk)
    {
        long from = slot.Rebuild ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        double reachedTo = slot.ReachedTo;

        slot.Ends.Clear();

        while (reachedTo < slot.Wanted && (!slot.Rebuild || slot.Ends.Count < chunk))
        {
            double next = NextEnd(slot, burst, reachedTo);
            // The frame drawn at the step's end (B880 review 18, item 5): the frame's own tick for the step ending at its moment
            // — a held client time maps to the pause's first frame, so a long frame across an unpause read 102 for a frame
            // drawn at 106 (review 19, item 1) — and a replayed tick's age mapped, then floored, before it.
            bool dormant = burst.DormantAt?.Invoke(FrameOf(slot, next)) == true;

            // A replayed tick before the moment is stepped on that tick's points; the last step on the frame's (B527).
            bool past = slot.Rebuild && next < slot.Wanted && burst.History is not null;
            (ParticleControlPoint at, ParticleControlPoint? second) =
                past ? burst.History!(DemoOf(slot, next)) : (default, null);

            // The points its maker sets each frame, a replayed tick's its own (B1023).
            ParticlePoints? set = burst.PointsAt?.Invoke(next < slot.Wanted ? DemoOf(slot, next) : null);

            slot.Ends.Add(new PlannedStep(next, dormant, past, at, second, set));
            reachedTo = next;
        }

        if (slot.Rebuild)
        {
            slot.ReplayTicks += System.Diagnostics.Stopwatch.GetTimestamp() - from;
        }
    }

    /// <summary>One step a burst will take, asked of the caller before the workers run.</summary>
    /// <param name="Next">Where the step ends, in ticks since the burst fired.</param>
    /// <param name="Dormant">Whether the owner is dormant at that tick.</param>
    /// <param name="Past">Whether the step is a replayed tick before the moment, on <paramref name="At"/>.</param>
    /// <param name="At">Control point 0 at that tick, for a past step.</param>
    /// <param name="Second">Control point 1 at that tick, if the history gives one.</param>
    /// <param name="Set">Its maker's further points at that tick (<see cref="ParticleBurst.PointsAt"/>), or null to leave them.</param>
    private readonly record struct PlannedStep(
        double Next, bool Dormant, bool Past, ParticleControlPoint At, ParticleControlPoint? Second, ParticlePoints? Set);

    /// <summary>Where the step from <paramref name="reachedTo"/> ends.</summary>
    private static double NextEnd(BurstSlot slot, in ParticleBurst burst, double reachedTo)
    {
        double wanted = slot.Wanted;
        double next = slot.Rebuild && Math.Floor(reachedTo) + 1d <= wanted ? Math.Floor(reachedTo) + 1d : wanted;

        // **A played frame stays one step (D221) unless the owner's dormancy changes inside it**: then it is cut at
        // the tick of the change, so a gap shorter than the frame is not stepped over. Dormancy changes on a
        // snapshot, which lands on a tick.
        if (!slot.Rebuild && burst.DormantAt is { } asked)
        {
            next = DormancyChange(asked, slot, reachedTo, wanted);
        }

        if (reachedTo < slot.StopAt && next > slot.StopAt)
        {
            next = slot.StopAt;
        }

        return next;
    }

    /// <summary>Steps one burst's effect through the steps <see cref="Plan"/> asked, toward the frame's moment.</summary>
    /// <remarks>
    /// Resumable: everything it carries lives in the slot, so a replay's next round goes on from where this one stopped.
    /// The slot is done once it reaches the moment, or its effect has finished and can change no more.
    /// </remarks>
    private static void Advance(BurstSlot slot, in ParticleBurst burst, float seconds, ClientClock clock)
    {
        RunningBurst running = slot.Running;
        bool rebuild = slot.Rebuild;
        double wanted = slot.Wanted;
        double noDraw = slot.NoDraw;
        int taken = slot.Taken;
        double reachedTo = slot.ReachedTo;
        double nextSleep = slot.NextSleep;
        bool wasDormant = slot.WasDormant;
        bool stopCleared = slot.StopCleared;
        ParticleControlPoint current = slot.Current;
        (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)? posed = slot.Posed;
        bool sleptHere = false;
        int planned = 0;

        // **A played frame simulates at most 0.1 s**, its pieces together: `UpdateAllEffects` clamps the frame time
        // (particlemgr.cpp:1947) and hands it to `UpdateNewEffects` (:1995). A replay is not a frame.
        float budget = rebuild ? float.MaxValue : FrameStepLimit;

        while (reachedTo < wanted && planned < slot.Ends.Count)
        {
            // **A dormant tick stops emission and still simulates**: `CParticleCollection::SetDormant(true)` is
            // `StopEmission(false, false, false)`, `SetDormant(false)` is `StartEmission(false)`, and `Simulate` never
            // asks (particles.obj, Ghidra). The tick asked is the one the step simulates INTO — the frame drawn at it.
            PlannedStep planStep = slot.Ends[planned++];
            double next = planStep.Next;
            bool dormant = planStep.Dormant;

            // **Waking is `StartEmission`**: the emitters' `SkipToTime`, and the sleep time set to now plus the no-draw
            // time. `SetDormant` (`0x000e5c60`) checks emission-stopped (`+0x69`) only on ENTERING dormancy, so an
            // effect already stopped never goes dormant; once dormant, the wake calls `StartEmission` whatever stopped
            // since, and that clears the stop.
            bool stoppedHere = !stopCleared && reachedTo >= slot.StopAt;

            if (wasDormant && !dormant)
            {
                running.Effect.StartEmission();

                // Stamped on curtime, as every `m_flNextSleepTime` is (B880 review 16, item 4).
                nextSleep = CurAge(clock, running.Tick, reachedTo) + noDraw;
                // Only a stop already landed is cleared; one still to come stops the effect when it arrives. Same basis
                // as `stoppedHere`: the time the step starts from, which is where the wake runs.
                stopCleared = reachedTo >= slot.StopAt;
                stoppedHere = false;
            }

            wasDormant = dormant && (wasDormant || !stoppedHere);

            // **`SetDormant` writes the flag `IsFinished` reads** (`0xe5c60`, `0xe3c60`): a dormant effect is never
            // finished, so an empty one waits for its owner rather than being let go (finding 86, review item 1).
            running.Effect.Dormant = wasDormant;

            // **Asleep, its clock stands**: `BuildParticleSimList` skips an effect at or past `m_flNextSleepTime` while
            // `m_nActiveParticles > 0` (particlemgr.cpp:1775-1776) — the root collection's own count; its children
            // are simulated with it and never sleep apart. Only a draw pushes the time on. `flNow` is the last simulation's
            // time, curtime (`:1833`), so the step's start is asked as curtime's age (B880 review 16, item 4).
            if (running.Effect.Particles.Count > 0 && CurAge(clock, running.Tick, reachedTo) >= nextSleep)
            {
                // **Unless it moved** (B557 row 9): then `Simulate( dt, true )`, bounds only — the frame's time and
                // the previous points kept, nothing simulated (particlemgr.cpp:1785-1789). The points are read first,
                // as `Update` reads them before `BuildParticleSimList` (:1841-1853).
                running.Effect.SetControlPoint(0, current);

                if (running.Effect.HasMoved())
                {
                    running.Effect.SimulateBoundsOnly((float)((next - reachedTo) * seconds));
                }

                reachedTo = next;
                sleptHere = true;
                continue;
            }

            // **Finished can change no more** — no particles and none to come (particles.h:1119) — so the rest of a
            // replay would step nothing.
            if (taken > 0 && running.Effect.Finished)
            {
                reachedTo = wanted;
                break;
            }

            (ParticleControlPoint at, ParticleControlPoint? second) =
                planStep.Past ? (planStep.At, planStep.Second) : (current, burst.End);

            if (second is { } then)
            {
                running.Effect.SetControlPoint(1, then);
            }

            planStep.Set?.On(running.Effect);

            // The entity's hitboxes, where control point 0 is on this step (B538).
            if (posed is { } model)
            {
                running.Effect.SetHitboxes(0, Carried(model.Boxes, at.At - model.PosedAt));
            }

            float step = MathF.Min((float)((next - reachedTo) * seconds), budget);
            budget -= step;

            // A stopped effect only fades: its particles live out their lives and no more are born. **Its points
            // still follow** — `StopEmission` leaves the effect in the property's list (particle_property.cpp:251).
            if (dormant || (!stopCleared && reachedTo >= slot.StopAt))
            {
                running.Effect.SetControlPoint(0, at);
                running.Effect.Fade(step);
            }
            else
            {
                running.Effect.Step(at, step);
            }

            // A replayed tick is a frame that was drawn: `Render` pushes the sleep time on.
            if (rebuild && next < wanted)
            {
                nextSleep = Math.Max(nextSleep, CurAge(clock, running.Tick, next) + noDraw);
            }

            reachedTo = next;
            taken++;
        }

        slot.Taken = taken;
        slot.ReachedTo = reachedTo;
        slot.NextSleep = nextSleep;
        slot.WasDormant = wasDormant;
        slot.StopCleared = stopCleared;
        slot.SleptHere |= sleptHere;
        slot.Done = reachedTo >= wanted;
    }

    /// <summary>Writes one burst's frame back, in offer order: the counters, a still frame's points, and its entry.</summary>
    private void Commit(BurstSlot slot)
    {
        ref readonly ParticleBurst burst = ref Offered[slot.Offer];

        if (slot.Remove)
        {
            _bursts.Remove(burst.Key);
            return;
        }

        RunningBurst running = slot.Running;
        int taken = slot.Taken;
        double nextSleep = slot.NextSleep;
        ParticleControlPoint current = slot.Current;

        // **This frame's draw** — `CParticleCollection::Render` sets `m_flNextSleepTime` to at least the last simulation
        // time plus the no-draw time (particles.obj, Ghidra); a frame the caller could not place draws nothing. **Only
        // with no view to collate by**: given one, `Build` pushes it for what the view collated (finding 84, D1).
        if (!_collating && !burst.Undrawn)
        {
            nextSleep = Math.Max(nextSleep, CurAge(Clock, slot.Running.Tick, slot.Wanted) + slot.NoDraw);
        }

        if (slot.Rebuild)
        {
            ReplayTicks += slot.ReplayTicks;
            ReplaySteps += taken;

            // A creation frame's build steps nothing of its own and is no replay.
            if (taken > 0)
            {
                KeepLongest(burst.Definition.Name, taken, slot.ReplayTicks);
            }
        }
        else
        {
            // A played frame's work, counted where it was written back (B243); a rebuild's is the replay counter's.
            Steps += taken - running.Stepped;
            Slept += slot.SleptHere ? 1 : 0;
        }

        // **A frame that steps nothing still reads its points**: `UpdateNewEffects` calls every effect's `Update`
        // — `UpdateControlPoint` — before it decides what to simulate (particlemgr.cpp:1841-1853), at any frame time.
        bool stillRead = running.StillRead;

        if (taken == running.Stepped)
        {
            running.Effect.SetControlPoint(0, current);

            // **The hitboxes once per still, not once per frame**: a still frame's pose is the last one's, so the
            // first still frame after a step reads them and the rest of the pause has nothing new to read.
            if (!stillRead && !burst.Undrawn && burst.Model?.Invoke() is { } still)
            {
                running.Effect.SetHitboxes(0, Carried(still.Boxes, current.At - still.PosedAt));
            }

            stillRead = true;
        }
        else
        {
            stillRead = false;
        }

        bool stopped = !slot.StopCleared && burst.StopTick is { } stopTick && _burstShown >= stopTick;

        // **A finished effect keeps only a marker**: its store is let go, its name and place in the census kept, so the
        // owner's continued offer neither rebuilds it nor holds its buffers.
        bool spent = running.Effect.Finished;

        _bursts[burst.Key] = running with
        {
            Effect = spent ? Spent : running.Effect,
            Stepped = taken, SimulatedTo = slot.ReachedTo, Stopped = stopped, StillRead = stillRead, Tick = burst.Tick,
            Name = burst.Definition.Name, Unoffered = false, CutShort = false,
            NextSleep = nextSleep, Dormant = slot.WasDormant, LastAt = current, StopCleared = slot.StopCleared,
            RemovedWhenUnoffered = burst.RemovedWhenUnoffered,
        };
    }

    /// <summary>One burst's work for a frame: what the serial pass decided, and what its steps reached.</summary>
    /// <remarks>The offer is named by its index, not copied: a copy of the reference-holding struct is B592's write barrier.</remarks>
    private sealed class BurstSlot
    {
        public int Offer;
        public RunningBurst Running;
        public bool Remove;
        public bool Rebuild;

        /// <summary>Whether its steps reached the frame's moment, or its effect finished; until then the flush asks more.</summary>
        public bool Done;
        public double Wanted;

        /// <summary>The demo tick of the frame this offer is stepped for: what the step ending at its moment reads.</summary>
        public int Drawn;
        public double NoDraw;
        public double StopAt;

        /// <summary>The client's clock and the time on it the burst fired at: every tick count here is since then.</summary>
        public double Fired;
        public ClientClock Clock = ClientClock.None;
        public int Taken;
        public double ReachedTo;
        public double NextSleep;
        public bool WasDormant;
        public bool StopCleared;
        public bool SleptHere;
        public long ReplayTicks;
        public ParticleControlPoint Current;
        public (IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)? Posed;

        /// <summary>The burst's next steps, asked serially before the workers run (<see cref="Plan"/>).</summary>
        public readonly List<PlannedStep> Ends = [];
    }

    /// <summary>This frame's burst units, reused; <see cref="_slotsUsed"/> are live and <see cref="_slotsFlushed"/> written.</summary>
    private readonly List<BurstSlot> _slots = [];

    /// <summary>The slots a flush hands the workers, reused.</summary>
    private readonly List<int> _toAdvance = [];

    private int _slotsUsed;
    private int _slotsFlushed;
    private float _flushSeconds;
    private Action<int>? _advanceSlot;

    /// <summary>
    /// An effect its caller no longer offers is its owner's emission stopping — `StopEmission`: no particle is born, the
    /// live ones age out where they are, and <see cref="Retire"/> takes it when it is empty.
    /// </summary>
    /// <remarks>
    /// **It was held frozen instead** — never stepped, never retired, and drawn — so a heal beam whose patient died, or
    /// any effect whose offer simply ended, stood in the air where its last particles were (owner, 2026-10-17: "drawing
    /// old beams in the air"). `CWeaponMedigun::UpdateEffects` stops the beam with `StopEmission` when the target changes
    /// or is gone (`tf_weapon_medigun.cpp:2369-2397`); every other owner that stops offering one does the same here.
    /// </remarks>
    /// <param name="now">The tick being shown, fraction included.</param>
    /// <param name="seconds">Seconds per tick.</param>
    /// <param name="seeked">Whether this frame is a seek's: what the target tick does not offer is history, not a fade.</param>
    /// <remarks>
    /// **A tick at a time**, as `CParticleMgr::UpdateNewEffects` simulates a frame, **on the points it was last offered**,
    /// which its last step already set: `StopEmission` leaves the effect in its owner's list so its points follow
    /// (`particle_property.cpp:251`), and an effect no longer offered has nothing newer to follow. A feed whose owner still
    /// moves keeps offering it, with a stop tick — the dispatches do. **A seek drops them**: arriving at a tick fresh, only
    /// what that tick offers is built, so a feed must offer a fading effect for as long as it shows (BurstEffects does).
    /// </remarks>
    private void FadeUnoffered(double now, float seconds, bool seeked)
    {
        _unoffered.Clear();

        foreach (long key in _bursts.Keys)
        {
            if (!_offered.Contains(key))
            {
                _unoffered.Add(key);
            }
        }

        foreach (long key in _unoffered)
        {
            RunningBurst running = _bursts[key];

            // An econ item's stop removes the effect instantly (B69): nothing fades.
            if (seeked || running.RemovedWhenUnoffered)
            {
                _bursts.Remove(key);
                continue;
            }

            double wanted = Clock.ClientTickAt(now) - Clock.ClientTickAt(running.Tick);
            double reached = running.SimulatedTo;

            // Nothing left to fade: the rest of the gap changes nothing, and Retire takes it.
            while (reached < wanted && !running.Effect.Empty)
            {
                double next = Math.Min(Math.Floor(reached) + 1d, wanted);

                running.Effect.Fade((float)((next - reached) * seconds));
                reached = next;
            }

            // Cut short when the offer ended before its own stop or its end: the first unoffered frame decides.
            bool cutShort = running.Unoffered ? running.CutShort : !running.Stopped && !running.Effect.Finished;

            _bursts[key] = running with { SimulatedTo = reached, Stopped = true, Unoffered = true, CutShort = cutShort };
        }
    }

    /// <summary>How many bursts run, by effect name, and how many of those their caller no longer offers.</summary>
    /// <remarks>An instrument for leaks: a name whose count climbs, or whose unoffered count never drains, outlives its owner.</remarks>
    /// <returns>One row per effect name: running, of those no longer offered, and finished markers still held.</returns>
    public IReadOnlyList<(string Name, int Live, int Unoffered, int Spent)> Census()
    {
        Dictionary<string, (int Live, int Unoffered, int Spent)> rows = new(StringComparer.Ordinal);

        foreach (RunningBurst running in _bursts.Values)
        {
            (int live, int unoffered, int spent) = rows.GetValueOrDefault(running.Name);

            // A finished effect its owner still offers is a marker: counted apart, since it holds nothing.
            int orphan = running.Unoffered ? 1 : 0;
            rows[running.Name] = running.Effect.Finished
                ? (live, unoffered, spent + 1)
                : (live + 1, unoffered + orphan, spent);
        }

        List<(string Name, int Live, int Unoffered, int Spent)> census = new(rows.Count);

        foreach ((string name, (int live, int unoffered, int spent)) in rows)
        {
            census.Add((name, live, unoffered, spent));
        }

        return census;
    }

    /// <summary>
    /// Where a played step from <paramref name="from"/> must end so its owner's dormancy is one state throughout: the
    /// step is asked at the tick it simulates into, so it ends at the last whole tick still in the first tick's state, at
    /// the last whole tick when the frame drawn at a fractional end differs from it (B880 review 21), or at
    /// <paramref name="to"/> when every tick of the span and the end agree.
    /// </summary>
    private static double DormancyChange(Func<int, bool> dormantAt, BurstSlot slot, double from, double to)
    {
        int first = (int)Math.Floor(from) + 1;
        int last = (int)Math.Floor(to);

        // A step inside one tick crosses no change: asking `first` would read a frame not yet drawn (B880 review 18, item 5).
        if (first > last)
        {
            return to;
        }

        bool state = dormantAt(FrameOf(slot, first));

        for (int at = first + 1; at <= last; at++)
        {
            if (dormantAt(FrameOf(slot, at)) != state)
            {
                return at - 1;
            }
        }

        // The step's own end when it is not a whole tick: the frame it is drawn at (B880 review 21, item 1). Compared only
        // at whole ticks, a frame at 106.5 after one at 100.5, paused 102 to 106, asked 101 and 102 for the cut and 106 for
        // the step. Outside a pause the frame drawn is the last whole tick's own, so this repeats that ask.
        if (to > last && dormantAt(FrameOf(slot, to)) != state)
        {
            return last;
        }

        return to;
    }

    /// <summary>
    /// The demo tick whose state a step ending at an age reads: the frame's own for the step ending at its moment, else the
    /// age mapped (<see cref="DemoOf"/>) — one rule for the dormancy cut and the step (B880 review 20, item 1).
    /// </summary>
    /// <remarks>
    /// A played frame reads every packet it covers — an owner's dormancy change reaching its effects there
    /// (`CParticleProperty::OwnerSetDormantTo`, `particle_property.cpp:465-475`) — then runs one `Simulate( frametime )` with
    /// that state (`cdll_client_int.cpp:2234`, D221): a long frame across an unpause steps on the unpause frame's state. A held
    /// client time maps back to the pause's first frame, which is not the frame drawn (review 19, item 1).
    /// </remarks>
    private static int FrameOf(BurstSlot slot, double age) => age >= slot.Wanted ? slot.Drawn : DemoOf(slot, age);

    /// <summary>The demo tick of the frame drawing a burst's age, for asking the recording: mapped, then floored.</summary>
    /// <remarks>
    /// Mapped first, a positive age is never before the fire tick (review 19 cut review 17 item 7's clamp: dead once the age
    /// stopped being floored before mapping). The order matters only for a fractional age — a replay step cut at a
    /// fractional stop; every other age asked is whole (review 20).
    /// </remarks>
    private static int DemoOf(BurstSlot slot, double since) => (int)slot.Clock.DemoTickAt(slot.Fired + since);

    /// <summary>Sets a burst's <see cref="ParticleBurst.Points"/>.</summary>
    private static void SetPoints(ParticleEffect effect, IReadOnlyList<(int Point, ParticleControlPoint At)>? points)
    {
        if (points is null)
        {
            return;
        }

        foreach ((int point, ParticleControlPoint at) in points)
        {
            effect.SetControlPoint(point, at);
        }
    }

    /// <summary>The keys no longer offered on the last call, reused.</summary>
    private readonly List<long> _unoffered = [];

    /// <summary>A model's boxes moved rigidly; the same list when they have not moved.</summary>
    private static IReadOnlyList<ModelHitbox> Carried(IReadOnlyList<ModelHitbox> boxes, Vector3 by)
    {
        if (by == Vector3.Zero)
        {
            return boxes;
        }

        ModelHitbox[] moved = new ModelHitbox[boxes.Count];

        for (int index = 0; index < moved.Length; index++)
        {
            moved[index] = boxes[index].Moved(by);
        }

        return moved;
    }

    /// <summary>Drops every burst that has run out of particles and will make no more, once it is no longer offered.</summary>
    /// <remarks>
    /// **`Finished` and not `Empty`, which is the difference between the two halves of the engine's own
    /// sentence**: *"IsFinished returns true when a system has no particles and won't be creating any more"*
    /// (`particles.h:1119`). A trail can be dropped on emptiness because `Update` has already stopped its
    /// emission by then; a burst has nothing stopping it from outside, so a system whose emitter has a start
    /// time is empty on its first step and must not be thrown away before it emits.
    ///
    /// **And not while the caller still offers it.** Dropped then, the next call finds it missing, builds it again
    /// and replays it from its own tick — every frame, for every finished tracer and explosion in the window (B415).
    /// </remarks>
    private void Retire()
    {
        _finished.Clear();

        foreach ((long key, RunningBurst running) in _bursts)
        {
            // A stopped effect whose emitter runs for ever is never FINISHED; stopped and empty lets it go.
            if ((running.Effect.Finished || (running.Stopped && running.Effect.Empty)) && !_offered.Contains(key))
            {
                _finished.Add(key);
            }
        }

        foreach (long key in _finished)
        {
            // **Only one that ended on its own definition is spent** (Fable review, item 1): one the offer cut short was
            // faded by us, not stopped by the engine, so offered again inside its life it is built — and past it, the age
            // skip in `Bursts` declines it.
            if (!_bursts[key].CutShort)
            {
                _spent.Add(key);
            }

            _bursts.Remove(key);
        }
    }

    /// <summary>Whether a played frame will do nothing more with this burst: finished, or retired as spent (finding 86).</summary>
    /// <param name="key">The burst's key.</param>
    /// <returns>True when offering it again on a played frame would only be skipped; a seek can still rebuild it.</returns>
    /// <remarks>`ProcessPSystem` sets the remove flag once `IsFinished` (particlemgr.cpp:1581-1584), and the engine spends
    /// nothing more on the effect; the caller asks this before building an offer.</remarks>
    public bool IsGone(long key) =>
        _spent.Contains(key) || (_bursts.TryGetValue(key, out RunningBurst running) && running.Effect.Finished);

    /// <summary>Whether an effect of a system is over by an age: past the longest its definition can last.</summary>
    /// <param name="system">The system.</param>
    /// <param name="others">Its possible children.</param>
    /// <param name="seconds">Its age, less what its owner slept, when its clock stands.</param>
    /// <returns>True when building it would only run it to its end; false for one no operator ever kills a particle of.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="system"/> is null.</exception>
    public bool IsOver(ParticleSystem system, IReadOnlyDictionary<string, ParticleSystem>? others, double seconds)
    {
        ArgumentNullException.ThrowIfNull(system);
        return seconds > LifeOf(system, others);
    }

    /// <summary>
    /// The bursts retired finished since the last seek: playing never builds one again, as the engine never re-creates an effect
    /// it removed (finding 84). A seek forgets them, since it rebuilds from the offer.
    /// </summary>
    private readonly HashSet<long> _spent = [];

    /// <summary>Each definition's <see cref="ParticleEffect.MaximumLife"/>, asked once: 470 bursts are offered a frame on f12.</summary>
    private readonly Dictionary<ParticleSystem, double> _lives = new(ReferenceEqualityComparer.Instance);

    /// <summary>The children <see cref="_lives"/> were bounded with: they are an input, so another set asks again.</summary>
    private IReadOnlyDictionary<string, ParticleSystem>? _livesOthers;

    private double LifeOf(ParticleSystem system, IReadOnlyDictionary<string, ParticleSystem>? others)
    {
        if (!ReferenceEquals(others, _livesOthers))
        {
            _lives.Clear();
            _livesOthers = others;
        }

        if (!_lives.TryGetValue(system, out double life))
        {
            // The same sheets the effect itself reads: `Lifetime From Sequence` is bounded by them (rocketjump_flame).
            _lives[system] = life = ParticleEffect.MaximumLife(system, others, Sheets);
        }

        return life;
    }

    /// <summary>The keys offered on the last call, reused.</summary>
    private readonly HashSet<long> _offered = [];

    /// <summary>The keys being retired, reused.</summary>
    private readonly List<long> _finished = [];

    /// <summary>One running one-shot: how many steps it took, and to how many ticks after it fired, fraction included.</summary>
    private readonly record struct RunningBurst(
        ParticleEffect Effect,
        int Stepped,
        double SimulatedTo,
        bool Stopped,
        bool StillRead = false,
        int Tick = 0,
        string Name = "",
        bool Unoffered = false)
    {
        /// <summary>`m_flNextSleepTime`, in ticks after the burst fired.</summary>
        public double NextSleep { get; init; }

        /// <summary>Whether the last step taken was on a dormant tick.</summary>
        public bool Dormant { get; init; }

        /// <summary>Whether a wake's `StartEmission` has cleared the stop that landed while it was dormant.</summary>
        public bool StopCleared { get; init; }

        /// <summary>The control point it was last placed at.</summary>
        public ParticleControlPoint LastAt { get; init; }

        /// <summary>
        /// Whether the offer ended while it was still running on its own definition, so its fade is ours and not its end:
        /// retired, it may be offered again and built (Fable review, item 1).
        /// </summary>
        public bool CutShort { get; init; }

        /// <summary><see cref="ParticleBurst.RemovedWhenUnoffered"/>, as last offered.</summary>
        public bool RemovedWhenUnoffered { get; init; }
    }

    /// <summary>Builds every live effect's quads for this frame's camera.</summary>
    /// <param name="eye">Where the camera is — a sprite trail turns about its own length to face it.</param>
    /// <param name="right">The camera's right vector.</param>
    /// <param name="up">The camera's up vector.</param>
    /// <param name="materials">Every particle material this map loaded, by its normalised name.</param>
    /// <returns>One batch per material that has quads this frame, reused between frames.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The frame clock is read from each effect's OWN renderer**, not from a constant here. Two
    /// systems drawn in the same frame can animate at different rates, and `rockettrail`'s three is
    /// its own number rather than a property of sprite sheets.
    ///
    /// **Batches rather than one corner list, because a rocket is three systems on three
    /// materials** — smoke, burst and fire — and an additive glow cannot share a draw call with
    /// translucent smoke. The returned list and its corner lists are REUSED between frames, so a
    /// caller that needs them after the next `Build` must copy.
    ///
    /// **Given the views, only what they collate is drawn, and only drawing keeps an effect awake** (finding 84, D1): each
    /// effect is filed by its box in a leaf system over the same tree and collated with the same leaf lists and frustums as
    /// the entities; a collated one is drawn and has its sleep time pushed on, as `CParticleCollection::Render` does; the
    /// rest sleep once past it. With no view (no device, a test) every effect is drawn, as before.
    /// </remarks>
    /// <param name="view">The views this frame collated by; null to draw every effect.</param>
    public IReadOnlyList<ParticleBatch> Build(
        Vector3 eye,
        Vector3 right,
        Vector3 up,
        IReadOnlyDictionary<string, ParticleMaterial> materials,
        CollationView? view = null)
    {
        ArgumentNullException.ThrowIfNull(materials);

        _mainGather.Begin();
        _mainGather.Place.Clear();

        // **The frame's, not the instance's** (lead's review): whether a view decided this frame's draw, which the next
        // frame's simulation reads, as the engine's simulate reads what the last frame's render pushed.
        _collating = view is not null;

        if (view is not null)
        {
            CollateEffects(view);
        }
        else
        {
            _waterViews = 0;
            _monitorViews = 0;
        }

        // A drawn effect is any view's (its sleep pushed); the main view gathers only what it collated, the sky view its own
        // (`BuildSky`) and each water view its own (B711, `BuildWater`).
        foreach ((int entity, ParticleEffect effect) in _running)
        {
            if (view is not null && !_drawnKeys.Contains(TrailKey(entity)))
            {
                continue;
            }

            if (view is not null)
            {
                // `Render`: the sleep time at least this frame's simulation time plus the no-draw time.
                _trailSleep[entity] = Math.Max(
                    _trailSleep.GetValueOrDefault(entity), Clock.CurTickAt(_tick) + (ParticleEffect.SleepAfter(effect.System) / _seconds));
            }

            if (view is null || _mainKeys.Contains(TrailKey(entity)))
            {
                Gathered += effect.Empty ? 0 : 1;
                GatherRenderable(TrailKey(entity), effect, eye, right, up, materials, _mainGather);
            }
        }

        _pushed.Clear();

        foreach ((long key, RunningBurst running) in _bursts)
        {
            if (view is not null && !_drawnKeys.Contains(key))
            {
                continue;
            }

            if (view is not null)
            {
                _pushed.Add(key);
            }

            if (view is null || _mainKeys.Contains(key))
            {
                Gathered += running.Effect.Empty ? 0 : 1;
                GatherRenderable(key, running.Effect, eye, right, up, materials, _mainGather);
            }
        }

        foreach (long key in _pushed)
        {
            RunningBurst running = _bursts[key];
            double noDraw = ParticleEffect.SleepAfter(running.Effect.System) / _seconds;

            // The age the frame's simulation reached, as curtime: one route with every other sleep stamp (B880 review 16, 4).
            double ran = Clock.ClientTickAt(_burstNow) - Clock.ClientTickAt(running.Tick);

            _bursts[key] = running with { NextSleep = Math.Max(running.NextSleep, CurAge(Clock, running.Tick, ran) + noDraw) };
        }

        return _mainGather.Handed;
    }

    /// <summary>
    /// Builds the quads of effects someone else owns — a model panel's `m_particleList`, rendered by
    /// `CBaseModelPanel::PostPaint3D` (basemodel_panel.cpp:904-912) — the way <see cref="Build(Vector3, Vector3, Vector3, IReadOnlyDictionary{string, ParticleMaterial}, CollationView)"/>
    /// builds this scene's.
    /// </summary>
    /// <param name="effects">The effects to draw.</param>
    /// <param name="eye">Where that camera is.</param>
    /// <param name="right">That camera's right vector.</param>
    /// <param name="up">That camera's up vector.</param>
    /// <param name="materials">Every particle material, by its normalised name.</param>
    /// <returns>One batch per material, reused between frames.</returns>
    public IReadOnlyList<ParticleBatch> Build(
        IEnumerable<ParticleEffect> effects,
        Vector3 eye,
        Vector3 right,
        Vector3 up,
        IReadOnlyDictionary<string, ParticleMaterial> materials)
    {
        ArgumentNullException.ThrowIfNull(effects);
        ArgumentNullException.ThrowIfNull(materials);

        // **Each effect whole, in the list's order** (B734): `PostPaint3D` renders `m_particleList` one effect after another
        // (`basemodel_panel.cpp:904-912`), so two effects on one material are two draws, not one merged batch.
        _panelGather.Begin();
        _panelGather.Place.Clear();

        long key = 0;

        foreach (ParticleEffect effect in effects)
        {
            GatherRenderable(key++, effect, eye, right, up, materials, _panelGather);
        }

        return _panelGather.Handed;
    }

    /// <summary>A model panel's effects, each its own batches (B734).</summary>
    private readonly ViewGather _panelGather = new();

    /// <summary>
    /// One main-view effect's quads as a translucent renderable of their own (B734): its batches, one per material it draws
    /// with, each carrying the effect's collated place, its box centre and its ordinal this frame.
    /// </summary>
    /// <remarks>
    /// `CreateRenderableHandle` files every `CNewParticleEffect` as its own renderable (`clientleafsystem.cpp:651`), and
    /// `DrawTranslucentRenderables` draws it whole in its leaf's sorted run (`viewrender.cpp:4465-4702`). Merging every
    /// effect's quads by material, as this used to, drew them all in one place after the walk.
    /// </remarks>
    private void GatherRenderable(
        long key,
        ParticleEffect effect,
        Vector3 eye,
        Vector3 right,
        Vector3 up,
        IReadOnlyDictionary<string, ParticleMaterial> materials,
        ViewGather view,
        bool waterTarget = false)
    {
        int renderable = view.Used++;

        if (view.Targets.Count == renderable)
        {
            view.Targets.Add(new GatherTarget());
        }

        GatherTarget target = view.Targets[renderable];
        target.Clear();

        // **In a water target a renderable that reads the frame buffer is skipped whole** (`viewrender.cpp:4614-4617`):
        // `CNewParticleEffect::UsesPowerOfTwoFrameBufferTexture` answers for the whole effect — this collection's own material,
        // with live particles, or any child's (client.dll build 11191711, `0x1808e7420`, `FUN_1808e7060`; B734).
        if (waterTarget && UsesFrameBuffer(effect, materials))
        {
            return;
        }

        Gather(effect, eye, right, up, materials, target);

        (Vector3 min, Vector3 max) = _collating && _boxOfKey.TryGetValue(key, out (Vector3, Vector3) filed) ? filed : effect.Bounds();
        Vector3 centre = (min + max) * 0.5f;
        // `SetSortOrigin` follows each control point `UpdateControlPoint` sets (`particle_property.cpp:665`); point 0 is
        // the one every effect has. *Interpolated:* an effect with several points takes the last one updated.
        Vector3 origin = effect.ControlPoint(0).At;
        TranslucentPlacement placement = new(
            view.Place.GetValueOrDefault(key), (centre.X, centre.Y, centre.Z), renderable, (origin.X, origin.Y, origin.Z));
        ParticlePass pass = PassOf(effect, materials);

        for (int at = 0; at < target.Used; at++)
        {
            (string named, List<DetailSpriteVertex> corners) = target.Draw(at);

            if (corners.Count > 0 && materials.TryGetValue(named, out ParticleMaterial material))
            {
                view.Handed.Add(new ParticleBatch(corners, material, placement, pass));
            }
        }
    }

    /// <summary>
    /// One view's effects as translucent renderables of their own (B734): a gather target per effect, reused across frames,
    /// the batches handed, and each effect's place in the view's own collation.
    /// </summary>
    private sealed class ViewGather
    {
        public List<GatherTarget> Targets { get; } = [];

        /// <summary>How many of <see cref="Targets"/> this frame's effects have taken.</summary>
        public int Used { get; set; }

        public List<ParticleBatch> Handed { get; } = [];

        /// <summary>Each effect's leaf place in this view's list, by key, from its collation.</summary>
        public Dictionary<long, int> Place { get; } = [];

        public void Begin()
        {
            Used = 0;
            Handed.Clear();
        }
    }

    /// <summary>
    /// The 3D skybox view's quads, for the effects its own collation listed in the last build, billboarded to the sky camera
    /// (B711): <c>DrawTranslucentRenderables</c> in <c>CSkyboxView::DrawInternal</c> (`viewrender.cpp:4929-4932`).
    /// </summary>
    /// <param name="eye">The sky camera's origin.</param>
    /// <param name="right">Its right vector.</param>
    /// <param name="up">Its up vector.</param>
    /// <param name="materials">Every particle material, by its normalised name.</param>
    /// <returns>One batch per material, reused between frames.</returns>
    public IReadOnlyList<ParticleBatch> BuildSky(
        Vector3 eye, Vector3 right, Vector3 up, IReadOnlyDictionary<string, ParticleMaterial> materials) =>
        BuildOwn(_skyKeys, _skyGather, eye, right, up, materials);

    /// <summary>
    /// One monitor view's quads, for the effects its own collation listed in the last build, billboarded to its point camera
    /// (B711, B715): each <c>DrawOneMonitor</c>'s world view draws its own renderables (`viewrender.cpp:3168-3238`).
    /// </summary>
    /// <param name="monitor">The monitor view's index in <see cref="RenderableViews.Monitors"/>.</param>
    /// <param name="eye">The monitor camera's origin.</param>
    /// <param name="right">Its right vector.</param>
    /// <param name="up">Its up vector.</param>
    /// <param name="materials">Every particle material, by its normalised name.</param>
    /// <returns>One batch per material, reused between frames.</returns>
    public IReadOnlyList<ParticleBatch> BuildMonitor(
        int monitor, Vector3 eye, Vector3 right, Vector3 up, IReadOnlyDictionary<string, ParticleMaterial> materials) =>
        monitor >= 0 && monitor < _monitorViews
            ? BuildOwn(_monitorKeys[monitor], _monitorGathers[monitor], eye, right, up, materials)
            : [];

    /// <summary>
    /// One view's quads, for the effects its collation listed, billboarded to its camera: each effect a translucent renderable
    /// placed in that view's own walk (B734).
    /// </summary>
    private List<ParticleBatch> BuildOwn(
        HashSet<long> keys,
        ViewGather view,
        Vector3 eye,
        Vector3 right,
        Vector3 up,
        IReadOnlyDictionary<string, ParticleMaterial> materials,
        bool waterTarget = false)
    {
        ArgumentNullException.ThrowIfNull(materials);

        view.Begin();

        foreach ((int entity, ParticleEffect effect) in _running)
        {
            if (keys.Contains(TrailKey(entity)))
            {
                GatherRenderable(TrailKey(entity), effect, eye, right, up, materials, view, waterTarget);
            }
        }

        foreach ((long key, RunningBurst running) in _bursts)
        {
            if (keys.Contains(key))
            {
                GatherRenderable(key, running.Effect, eye, right, up, materials, view, waterTarget);
            }
        }

        return view.Handed;
    }

    /// <summary>How many water views the last scene build collated.</summary>
    public int WaterViews => _waterViews;

    private int _waterViews;

    /// <summary>
    /// One water view's quads, for the effects its own collation listed in the last build, billboarded to its own camera
    /// (B711): <c>DrawTranslucentRenderables</c> in that view, which skips a renderable that reads the frame buffer.
    /// </summary>
    /// <param name="view">The water view's index in <see cref="RenderableViews.Water"/>.</param>
    /// <param name="eye">That view's origin.</param>
    /// <param name="right">That view's right vector.</param>
    /// <param name="up">That view's up vector.</param>
    /// <param name="materials">Every particle material, by its normalised name.</param>
    /// <returns>One batch per material, reused between frames.</returns>
    public IReadOnlyList<ParticleBatch> BuildWater(
        int view, Vector3 eye, Vector3 right, Vector3 up, IReadOnlyDictionary<string, ParticleMaterial> materials)
    {
        ArgumentNullException.ThrowIfNull(materials);

        return view < 0 || view >= _waterViews
            ? []
            : BuildOwn(_waterKeys[view], _waterGathers[view], eye, right, up, materials, waterTarget: true);
    }

    /// <summary>Files every live effect by its box and collates the views' leaves — what the scene's `Build` draws.</summary>
    /// <remarks>
    /// `CNewParticleEffect` is a renderable of the one leaf system (`DetectChanges` re-links it when its box moves,
    /// particles_new.cpp:370-404), collated as the entities are (clientleafsystem.cpp:1574-1716): a listed leaf, then the
    /// frustum. Ours files it by its box every frame and re-links only on a change, as the entities' does.
    /// </remarks>
    private void CollateEffects(CollationView view)
    {
        if (_effectLeaves is null || !ReferenceEquals(_effectTree, view.Tree))
        {
            _effectTree = view.Tree;
            _effectLeaves = view.Tree is { IsEmpty: false } tree
                ? new ClientLeafSystem(tree.LeafCount, tree.EnumerateLeavesInBox)
                : new ClientLeafSystem(1, static (_, _, into) => into.Add(0));
            _everyEffectLeaf = new int[view.Tree is { IsEmpty: false } listed ? listed.LeafCount : 1];

            for (int leaf = 0; leaf < _everyEffectLeaf.Length; leaf++)
            {
                _everyEffectLeaf[leaf] = leaf;
            }

            _handleOfEffect.Clear();
            _boxOfKey.Clear();
        }

        _filedKeys.Clear();
        _viewModelKeys.Clear();

        foreach ((int entity, ParticleEffect effect) in _running)
        {
            FileOrHold(TrailKey(entity), effect);
        }

        foreach ((long key, RunningBurst running) in _bursts)
        {
            if (!ReferenceEquals(running.Effect, Spent))
            {
                FileOrHold(key, running.Effect);
            }
        }

        _staleKeys.Clear();

        foreach (long key in _handleOfEffect.Keys)
        {
            if (!_filedKeys.Contains(key))
            {
                _staleKeys.Add(key);
            }
        }

        foreach (long key in _staleKeys)
        {
            _effectLeaves.RemoveRenderable(_handleOfEffect[key]);
            _handleOfEffect.Remove(key);
            _boxOfKey.Remove(key);
        }

        _effectLeaves.PreRender();
        _effectLeaves.BuildRenderablesList(view.Views.MainLeaves ?? _everyEffectLeaf, view.Frustum, OpaqueEffect, _effectsMain);

        _drawnKeys.Clear();
        _mainKeys.Clear();
        AddDrawn(_effectsMain, _mainKeys, _mainGather);

        // **A view-model effect is the main view's alone, with no leaf or frustum** (B734): `AddEffect` files it
        // `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT` (`particlemgr.cpp:1277-1280`), which `CollateViewModelRenderables` lists
        // whole for `DrawViewModels` (`viewrender.cpp:1117-1150`) and no view's world draw reads.
        foreach (long key in _viewModelKeys)
        {
            _drawnKeys.Add(key);
            _mainKeys.Add(key);
        }

        // **The 3D skybox view's own** (B711): it collates and draws its renderables from the sky camera
        // (`CSkyboxView::DrawInternal`, `viewrender.cpp:4869-5030`).
        _skyKeys.Clear();

        if (view.Views.SkyLeaves is { Count: > 0 } sky)
        {
            _effectLeaves.BuildRenderablesList(sky, view.Views.SkyFrustum, OpaqueEffect, _effectsSky, includeUnplaced: false);
            AddDrawn(_effectsSky, _skyKeys, _skyGather);
        }

        // **Each monitor's own** (B711, B715): every `DrawOneMonitor`'s world view collates over its own list
        // (`viewrender.cpp:3168-3238`).
        IReadOnlyList<MonitorRenderableView> monitors = view.Views.Monitors ?? [];
        _monitorViews = monitors.Count;

        for (int at = 0; at < monitors.Count; at++)
        {
            if (_effectsMonitor.Count == at)
            {
                _effectsMonitor.Add(new CollatedRenderables());
                _monitorKeys.Add([]);
                _monitorGathers.Add(new ViewGather());
            }

            RenderableView monitor = monitors[at].World;

            _monitorKeys[at].Clear();
            _effectLeaves.BuildRenderablesList(monitor.Leaves, monitor.Frustum, OpaqueEffect, _effectsMonitor[at], includeUnplaced: false);
            AddDrawn(_effectsMonitor[at], _monitorKeys[at], _monitorGathers[at]);
        }

        // **Each water view's own collation** (B711): an effect is a renderable of every view that lists its leaf, under
        // that view's frustum (clientleafsystem.cpp:1574-1716).
        IReadOnlyList<RenderableView> water = view.Views.Water ?? [];
        _waterViews = water.Count;

        for (int at = 0; at < water.Count; at++)
        {
            if (_effectsWater.Count == at)
            {
                _effectsWater.Add(new CollatedRenderables());
                _waterKeys.Add([]);
                _waterGathers.Add(new ViewGather());
            }

            _waterKeys[at].Clear();
            _effectLeaves.BuildRenderablesList(water[at].Leaves, water[at].Frustum, OpaqueEffect, _effectsWater[at], includeUnplaced: false);
            AddDrawn(_effectsWater[at], _waterKeys[at], _waterGathers[at]);
        }
    }

    private readonly HashSet<long> _mainKeys = [];

    /// <summary>Each filed effect's box this frame, by key, as <see cref="FileEffect"/> read it (B734).</summary>
    private readonly Dictionary<long, (Vector3 Min, Vector3 Max)> _boxOfKey = [];

    /// <summary>Each view's effects as its own translucent renderables (B734): the main view's, the sky's, each monitor's.</summary>
    private readonly ViewGather _mainGather = new();
    private readonly ViewGather _skyGather = new();
    private readonly List<ViewGather> _monitorGathers = [];
    private readonly HashSet<long> _skyKeys = [];
    private readonly List<HashSet<long>> _monitorKeys = [];
    private readonly List<CollatedRenderables> _effectsMonitor = [];
    private int _monitorViews;
    private readonly List<CollatedRenderables> _effectsWater = [];
    private readonly List<HashSet<long>> _waterKeys = [];

    /// <summary>A view-model effect held for the main view's view-model pass; any other filed in the leaf system.</summary>
    private void FileOrHold(long key, ParticleEffect effect)
    {
        if (effect.MarkedViewModel || IsViewModelEffect(effect.System))
        {
            _viewModelKeys.Add(key);
            return;
        }

        FileEffect(key, effect);
    }

    /// <summary>The live effects whose definition is a <c>view model effect</c> (B734).</summary>
    private readonly List<long> _viewModelKeys = [];

    /// <summary>A definition's <c>view model effect</c> (+0x214, <c>FUN_1808dcab0</c>; default 0).</summary>
    /// <param name="system">The definition.</param>
    /// <returns>Whether an effect of it starts as a view-model effect (particles_new.cpp:68).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="system"/> is null.</exception>
    public static bool IsViewModelEffect(ParticleSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);

        return system.Parameters.TryGetValue("view model effect", out DmxValue flag) && flag.Number != 0d;
    }

    /// <summary>
    /// Which of a view's passes draws an effect (B734): <c>AddEffect</c> files a view-model effect
    /// <c>RENDER_GROUP_VIEW_MODEL_TRANSLUCENT</c> (`particlemgr.cpp:1277-1280`), and <c>CreateRenderableHandle</c> any other
    /// translucent or opaque by <c>IsTransparent</c> (`clientleafsystem.cpp:651`) — <c>CParticleCollection::IsTranslucent</c>.
    /// </summary>
    private static ParticlePass PassOf(ParticleEffect effect, IReadOnlyDictionary<string, ParticleMaterial> materials)
    {
        if (effect.MarkedViewModel || IsViewModelEffect(effect.System))
        {
            return ParticlePass.ViewModel;
        }

        return IsTranslucent(effect, materials) ? ParticlePass.Translucent : ParticlePass.Opaque;
    }

    /// <summary>
    /// <c>CParticleCollection::IsTranslucent</c> (client.dll build 11191711, bit 3 of +0x2724, set in <c>FUN_1808e2a50</c>):
    /// its definition's material's <c>IMaterial::IsTranslucent()</c>, or any child's.
    /// </summary>
    /// <remarks>A material this project could not resolve keeps the translucent default (<see cref="ParticleMaterial.IsTranslucent"/>).</remarks>
    private static bool IsTranslucent(ParticleEffect effect, IReadOnlyDictionary<string, ParticleMaterial> materials)
    {
        if (!materials.TryGetValue(MaterialOf(effect.System), out ParticleMaterial material) || material.IsTranslucent)
        {
            return true;
        }

        foreach (ParticleEffect child in effect.Children)
        {
            if (IsTranslucent(child, materials))
            {
                return true;
            }
        }

        return false;
    }

    private void FileEffect(long key, ParticleEffect effect)
    {
        (Vector3 min, Vector3 max) = effect.Bounds();

        // The box the main view's gather sorts by, so it walks the particles once a frame, not twice (B734).
        _boxOfKey[key] = (min, max);

        // **An empty effect's box is control point 0 alone, a point, and the engine culls it** (Fable review, item 4). This
        // leaf system holds a box with no volume as unplaced — never culled — so the point is padded to one that links.
        min = Vector3.Min(min, max - PointPad);
        max = Vector3.Max(max, min + (2f * PointPad));

        (float, float, float, float, float, float) box = (min.X, min.Y, min.Z, max.X, max.Y, max.Z);

        if (_handleOfEffect.TryGetValue(key, out int handle))
        {
            _effectLeaves!.RenderableChanged(handle, box);
        }
        else
        {
            handle = _effectLeaves!.AddRenderable(box);
            _handleOfEffect[key] = handle;
        }

        // A freed handle is reused, so the key it answers for is written every time.
        _keyOfHandle[handle] = key;
        _filedKeys.Add(key);
    }

    /// <summary>A view's collated effects: drawn, the view's, and each at the place it was collated, its nearest listed leaf (B734).</summary>
    private void AddDrawn(CollatedRenderables collated, HashSet<long> view, ViewGather gather)
    {
        gather.Place.Clear();

        foreach ((int handle, int place, _) in collated.Entries)
        {
            long key = _keyOfHandle[handle];

            _drawnKeys.Add(key);
            view.Add(key);
            gather.Place[key] = place;
        }
    }

    /// <summary>Half the least extent an effect's filed box has on each axis, in world units.</summary>
    private static readonly Vector3 PointPad = new(0.5f);

    /// <summary>A trail's key among the bursts': its entity in the top half, which no burst key reaches.</summary>
    private static long TrailKey(int entity) => (1L << 62) | (uint)entity;

    private static readonly Func<int, LeafRenderGroup> OpaqueEffect = static _ => LeafRenderGroup.Opaque;

    /// <summary>Whether the last frame's draw was decided by a view: then only that draw pushed an effect's sleep time.</summary>
    private bool _collating;

    /// <summary>The last frame's simulation time, in ticks, and a tick's length — what a draw pushes the sleep time from.</summary>
    private double _burstNow;

    private float _seconds = 1f / 66f;

    /// <summary>
    /// Each trail's sleep time, curtime in ticks (<see cref="ClientClock.CurTickAt"/>): the clock `m_flNextSleepTime` is
    /// stamped and asked on (`particles_new.cpp:536`, `particlemgr.cpp:1768-1775, 1833`; B880 review 15, item 5).
    /// </summary>
    private readonly Dictionary<int, double> _trailSleep = [];

    /// <summary>The trails whose projectile is gone: a projectile that appears on one of these indices is a new one.</summary>
    private readonly HashSet<int> _orphans = [];

    /// <summary>The serial of the projectile each trail belongs to (B727).</summary>
    private readonly Dictionary<int, int> _serialOf = [];

    private ClientLeafSystem? _effectLeaves;
    private BspLeafTree? _effectTree;
    private int[] _everyEffectLeaf = [0];
    private readonly Dictionary<long, int> _handleOfEffect = [];
    private readonly Dictionary<int, long> _keyOfHandle = [];
    private readonly HashSet<long> _filedKeys = [];
    private readonly List<long> _staleKeys = [];
    private readonly HashSet<long> _drawnKeys = [];
    private readonly List<long> _pushed = [];
    private readonly CollatedRenderables _effectsMain = new();
    private readonly CollatedRenderables _effectsSky = new();

    /// <summary>One view's corners by material name and the batches handed back, reused so a frame costs no allocation.</summary>
    /// <remarks>
    /// **One draw per collection, in `Render`'s order** (B734): `CParticleCollection::Render` runs a collection's own
    /// renderers, then each child's in turn (client.dll build 11191711, <c>FUN_1808e5bd0</c>), each its own draw. Merging
    /// every collection on one material into one batch drew a later child's quads with the parent's, before an earlier child.
    /// </remarks>
    private sealed class GatherTarget
    {
        private readonly List<(string Material, List<DetailSpriteVertex> Corners)> _draws = [];

        public List<ParticleBatch> Handed { get; } = [];

        /// <summary>How many of the draws this frame's gather took.</summary>
        public int Used { get; private set; }

        /// <summary>The draw at <paramref name="at"/>, in gather order.</summary>
        public (string Material, List<DetailSpriteVertex> Corners) Draw(int at) => _draws[at];

        /// <summary>The next collection's own draw on a material, emptied.</summary>
        public List<DetailSpriteVertex> Next(string named)
        {
            if (_draws.Count == Used)
            {
                _draws.Add((named, []));
            }

            List<DetailSpriteVertex> corners = _draws[Used].Corners;

            corners.Clear();
            _draws[Used] = (named, corners);
            Used++;

            return corners;
        }

        public void Clear() => Used = 0;
    }

    /// <summary>Builds one effect's quads, then every child's, each collection its own draw.</summary>
    /// <remarks>
    /// **The collection first, then its children, in `Render`'s order** (B734): `CParticleCollection::Render` runs its own
    /// renderers and then recurses into each child in turn (client.dll build 11191711, <c>FUN_1808e5bd0</c>). This gathered
    /// the children first, so a parent's quads drew over its children's.
    /// </remarks>
    private static void Gather(
        ParticleEffect effect,
        Vector3 eye,
        Vector3 right,
        Vector3 up,
        IReadOnlyDictionary<string, ParticleMaterial> materials,
        GatherTarget into)
    {
        GatherOwn(effect, eye, right, up, materials, into);

        foreach (ParticleEffect child in effect.Children)
        {
            Gather(child, eye, right, up, materials, into);
        }
    }

    /// <summary>
    /// <c>UsesPowerOfTwoFrameBufferTexture( true )</c> over an effect (client.dll <c>0x1808e7420</c>, <c>FUN_1808e7060</c>):
    /// a collection with live particles whose own material reads the frame buffer — a <c>Refract</c> — or any child that is.
    /// </summary>
    private static bool UsesFrameBuffer(ParticleEffect effect, IReadOnlyDictionary<string, ParticleMaterial> materials)
    {
        if (effect.Particles.Count > 0 &&
            materials.TryGetValue(MaterialOf(effect.System), out ParticleMaterial material) && material.Refract is not null)
        {
            return true;
        }

        foreach (ParticleEffect child in effect.Children)
        {
            if (UsesFrameBuffer(child, materials))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>One collection's own renderers, into its own draw.</summary>
    private static void GatherOwn(
        ParticleEffect effect,
        Vector3 eye,
        Vector3 right,
        Vector3 up,
        IReadOnlyDictionary<string, ParticleMaterial> materials,
        GatherTarget into)
    {
        string named = MaterialOf(effect.System);

        if (!materials.TryGetValue(named, out ParticleMaterial material))
        {
            // A material this project could not resolve draws nothing rather than drawing the
            // chequer: an unreadable particle texture is a missing effect, not a missing surface.
            return;
        }

        List<DetailSpriteVertex> corners = into.Next(named);

        // **EVERY renderer the system declares runs, in its own order** — the engine walks the definition's
        // renderer list and calls each one's `Render`. `Explosion_FlyingEmbers` declares two, a sprite trail and an
        // animated sprite, so an ember is a streak with a glowing head; taking the first match drew half of it.
        //
        // **A renderer this project does not implement draws NOTHING, rather than being drawn as one it does.**
        // The fallback used to be a null renderer handed to `ParticleSprites.Build`, which does not skip — it draws
        // whole-texture billboards. **Seen, not reasoned about**: an explosion at `cp_process_f12` tick 21880 came
        // out as fifteen hard orange quads, which were the `render_sprite_trail` children drawn as sprites (B415).
        //
        // **A system with no renderer at all draws nothing**, which is what `ExplosionCore_Wall` is: a pure parent
        // whose children do the work, carrying a `material` nothing draws with.
        foreach (ParticleFunction renderer in effect.System.Renderers)
        {
            switch (renderer.Function)
            {
                case AnimatedSprites:
                    ParticleSprites.Build(
                        effect.Particles,
                        right,
                        up,
                        corners,
                        material.Sequences,
                        (float)renderer.Number("animation rate", 1d),
                        renderer.Number("use animation rate as FPS", 0d) != 0d,
                        renderer.Number("animation_fit_lifetime", 0d) != 0d,
                        eye,
                        material.Size,
                        material.TintIsGamma,
                        SpriteFacing.Of(renderer, string.Equals(material.Shader, SpriteCard, StringComparison.OrdinalIgnoreCase), effect.ControlPoint),
                        material.SecondSequenceZoom is { } zoom
                            ? ((float)renderer.Number("second sequence animation rate", 0d), zoom)
                            : null);
                    break;

                // `C_OP_RenderSpriteTrail`, read out of `client.dll` — see `ParticleSpriteTrails`. Its defaults are
                // the unpack table's: `animation rate` 0.1, `min length` 0, `max length` 2000, `length fade in
                // time` 0.
                case SpriteTrail:
                    ParticleSpriteTrails.Build(
                        effect.Particles,
                        eye,
                        corners,
                        material.Sequences,
                        (float)renderer.Number("animation rate", 0.1d),
                        (float)renderer.Number("min length", 0d),
                        (float)renderer.Number("max length", 2000d),
                        (float)renderer.Number("length fade in time", 0d));
                    break;

                case Rope:
                    ParticleRopes.Build(
                        effect.Particles,
                        renderer,
                        string.Equals(material.Shader, SpriteCard, StringComparison.OrdinalIgnoreCase),
                        material.Sheet?.MappingHeight ?? 1,
                        eye,
                        corners);
                    break;

                // `C_OP_RenderScreenVelocityRotate` draws nothing: it turns every card the way it crosses the screen, for the renderers after it.
                case VelocityRotate:
                    effect.Particles.TurnAcrossTheScreen(right, up, float.DegreesToRadians((float)renderer.Number("forward_angle", -90d)));
                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>The velocity-stretched renderer — <c>C_OP_RenderSpriteTrail</c>'s own name.</summary>
    private const string SpriteTrail = "render_sprite_trail";

    /// <summary>`C_OP_RenderRope` and `C_OP_RenderScreenVelocityRotate` (B984).</summary>
    private const string Rope = "render_rope", VelocityRotate = "render_screen_velocity_rotate";

    /// <summary>The material a definition names, normalised the way a lookup key must be.</summary>
    /// <remarks>
    /// **A `.pcf` writes `effects\rocketrailsmoke.vmt` with a BACKSLASH and an extension**, and the
    /// archives are keyed with forward slashes and none. Normalising in one place is the whole of
    /// `docs/memory/key-a-lookup-on-the-question.md#lookups-must-match-exactly`: two spellings of one path is a lookup that
    /// misses silently and draws nothing.
    /// </remarks>
    public static string MaterialOf(ParticleSystem system)
    {
        ArgumentNullException.ThrowIfNull(system);

        // Worked out once per definition: two `Replace`s per effect per frame were garbage every frame (alloc-trace, f12).
        // **A definition naming none draws with `vgui/white`**, the unpack default of `material` (client.dll build 11191711,
        // `FUN_1808dcab0`, B734); every shipped definition names one (`particles translucency`).
        return MaterialNames.GetValue(system, static one =>
            one.Parameters.TryGetValue("material", out DmxValue value) && value.Text is { Length: > 0 } declared
                ? declared.Replace('\\', '/').Replace(".vmt", string.Empty, StringComparison.OrdinalIgnoreCase)
                : DefaultMaterial);
    }

    /// <summary>The material a definition draws with when it names none — <c>vgui/white</c>.</summary>
    public const string DefaultMaterial = "vgui/white";

    /// <summary>Each definition's material name, held as long as the definition is.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ParticleSystem, string> MaterialNames = [];

    /// <summary>Each water view's, in <see cref="RenderableViews.Water"/>'s order (B711).</summary>
    private readonly List<ViewGather> _waterGathers = [];

    /// <summary>Forgets every effect, for a demo change.</summary>
    /// <remarks>
    /// **A new demo must not inherit the last one's trails**, which is the stale-pairing fault the
    /// map's own collision and detail props each document.
    /// </remarks>
    public void Clear()
    {
        _running.Clear();
        _bursts.Clear();
        _spent.Clear();
        _lives.Clear();
        _burstTick = 0;

        // And the clocks the creation-frame rule reads (B557 row 6): a new demo's first frame is an opening, not a played one.
        _tick = double.NaN;
        _burstShown = double.NaN;
        _playedFrom.Clear();

        // And the effects' sleep and filing (finding 84, D1): a new map's tree files them afresh.
        _trailSleep.Clear();
        _orphans.Clear();
        _serialOf.Clear();
        _handleOfEffect.Clear();
        _keyOfHandle.Clear();
        _boxOfKey.Clear();
        _effectLeaves = null;
        _effectTree = null;
        _collating = false;
    }
}

/// <summary>One one-shot effect to run at a fixed point — an explosion, an impact, a decal puff (B415).</summary>
/// <param name="Key">
/// What identifies this burst between frames. It must be stable for one event and distinct between events: two
/// rockets landing on the same tick are two bursts, and a key that collapsed them would draw one explosion.
/// </param>
/// <param name="Definition">
/// The system to run. **Per burst rather than per call**, because two explosions in one frame genuinely differ —
/// a rocket against a wall is `ExplosionCore_Wall` and one in mid air is `ExplosionCore_MidAir`.
/// </param>
/// <param name="At">Where it is and which way up, which is control point 0 and its orientation.</param>
/// <param name="Tick">The demo tick it fired on, which is what its age is measured from.</param>
/// <param name="End">
/// Control point 1, or null when the effect has none. A tracer's is where its bullet stopped: `ParticleEffectCallback`
/// sets control point 0 to the muzzle and 1 to the end before the effect first simulates. It is set again on every
/// call, so a point that follows an entity — a medigun beam's target — follows it.
/// </param>
/// <param name="StopTick">
/// The tick emission stops — `ParticleProp()->StopEmission` — or null for none: from then on the effect only fades.
/// </param>
/// <param name="History">
/// Where both points were on an earlier tick, for an effect that follows entities; null for one that stays put. Asked
/// only for the ticks a catch-up steps before the one being shown (B527).
/// </param>
public readonly record struct ParticleBurst(
    long Key,
    ParticleSystem Definition,
    ParticleControlPoint At,
    int Tick,
    ParticleControlPoint? End = null,
    int? StopTick = null,
    Func<int, (ParticleControlPoint At, ParticleControlPoint? End)>? History = null)
{
    /// <summary>
    /// The posed hitboxes of the entity control point 0 follows, with where that point stood when they were posed; null
    /// for an effect on no model, and asked only when the effect is about to be stepped (B538).
    /// </summary>
    /// <remarks>
    /// `UpdateHitBoxInfo` reads the entity's bones before a simulation. A step to another place — an earlier tick of a
    /// catch-up — takes the same boxes there, carried rigidly: *interpolated*, as <see cref="FollowedPoint"/> is, since
    /// posing a player for every tick of a replay costs a skeleton each.
    /// </remarks>
    public Func<(IReadOnlyList<ModelHitbox> Boxes, Vector3 PosedAt)?>? Model { get; init; }

    /// <summary>
    /// Whether the owner was dormant at a tick, or null for an effect with no owner. `CParticleProperty::OwnerSetDormantTo`
    /// sets `SetDormant` on every effect it owns (particle_property.cpp:465-475), and in the particles library
    /// `CParticleCollection::SetDormant(true)` is `StopEmission(false, false, false)` and `SetDormant(false)` is
    /// `StartEmission(false)`; `Simulate` never reads the flag (particles.obj, Ghidra, 2026-10-18). So a dormant tick is
    /// simulated and drawn with no births, and the wake emits again. Asked for every tick a replay steps.
    /// </summary>
    public Func<int, bool>? DormantAt { get; init; }

    /// <summary>
    /// Whether nothing draws the effect this frame — its owner is not posed, so it cannot be placed. An undrawn frame
    /// does not push `m_flNextSleepTime` on (`CParticleCollection::Render` does, particles.obj, Ghidra), so after the
    /// definition's `time to sleep when not drawn` the effect sleeps while it has live particles
    /// (`BuildParticleSimList`, particlemgr.cpp:1775-1776). Until then it simulates on the points it last had. One
    /// never built is not built undrawn: there is no point to replay it on.
    /// </summary>
    public bool Undrawn { get; init; }

    /// <summary>
    /// Whether the effect is removed, particles and all, the first frame it is no longer offered, rather than faded: an econ
    /// item's, whose every stop is <c>bForceRemoveInstantly</c> (econ_entity.cpp:946-1001, :1695-1720; B69).
    /// </summary>
    public bool RemovedWhenUnoffered { get; init; }

    /// <summary>
    /// Further control points, by number, set on the effect each frame it is offered; null for none.
    /// An econ item's 1..6 follow its named attachments (<c>AddControlPoint</c>, econ_entity.cpp:1762-1770; B69).
    /// </summary>
    /// <remarks>*Interpolated:* a replay's earlier ticks take these as they are now; <see cref="History"/> carries only 0 and 1.</remarks>
    public IReadOnlyList<(int Point, ParticleControlPoint At)>? Points { get; init; }

    /// <summary>
    /// What its maker sets on it besides, at a replayed tick, or now for null; it answers null to leave them as they are, and is null for an
    /// effect without (B1023).
    /// </summary>
    public Func<int?, ParticlePoints?>? PointsAt { get; init; }

    /// <summary>Whether a map's `info_particle_system` made it, which moves it on by <see cref="Skip"/> as it does (B986).</summary>
    public bool Standing { get; init; }

    /// <summary>How many seconds its maker's `SkipToTime` moves it on; 0 for none.</summary>
    public float Skip { get; init; }

    /// <summary>
    /// Whether its creator marked it a view-model effect — <c>SetIsViewModelEffect( true )</c> and
    /// <c>RENDER_GROUP_VIEW_MODEL_TRANSLUCENT</c> (econ_entity.cpp:1771-1775; B69) — so it is drawn in the view-model pass
    /// whatever its definition says. Its point-attached control points are the caller's to give in that projection.
    /// </summary>
    public bool ViewModel { get; init; }

    /// <summary>
    /// Whether its owner released it this frame — <c>StopEmission( NULL, false, true )</c>, an entity's <c>Release</c> or its
    /// particle property's destructor (econ_entity.cpp:946-989, particle_property.cpp:69-74, :251-281; B69): removed at once
    /// when asleep (<c>flNow &gt;= m_flNextSleepTime</c>), else it stops emitting at <see cref="StopTick"/> and fades,
    /// unoffered, on its last points.
    /// </summary>
    public bool Released { get; init; }
}
