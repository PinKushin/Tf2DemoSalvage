using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One corpse for the record: the prop the viewer draws it as, and the last tick the demo describes it.</summary>
/// <param name="Corpse">The corpse as <see cref="RagdollProps.Fill"/> makes it, <see cref="SceneProp.FirstTick"/> its death.</param>
/// <param name="LastTick">The last tick its entity exists — the window fade can only shorten.</param>
public readonly record struct RecordedCorpse(SceneProp Corpse, int LastTick);

/// <summary>
/// Every corpse in a demo simulated once, straight through, in one environment — and each one's pose per tick, for a seek to read
/// (D181).
/// </summary>
/// <remarks>
/// **Through the production path, not beside it.** <see cref="Run"/> drives a PRIVATE <see cref="EntityModelSet"/> — its own
/// entities, bone clock and <see cref="CorpsePhysics"/>, sharing only the map's read-only model frames — over the corpses alone,
/// tick by tick from the first death to the last corpse's end, through <see cref="EntityModelSet.AdvanceCorpsesAlone"/>. So a
/// corpse is seeded and stepped by the same code the live viewer runs, and a record that disagreed with straight-through play
/// would be a defect in the one path both use.
///
/// **One writer, many readers.** Each corpse's track is sized to its window when the record is made, a tick's poses are written
/// before <see cref="Reached"/> moves past it, and a reader asks only below <see cref="Reached"/> — so the render thread never
/// reads a slot the pass is writing.
///
/// **A pose is stored once while it holds**: a tick whose pose equals the one before shares its array, so a settled corpse costs
/// a reference a tick.
/// </remarks>
public sealed class CorpseRecord
{
    private readonly RecordedCorpse[] _corpses;
    private readonly Dictionary<(int Entity, int Born), (Vector3 Position, Quaternion Orientation)[]?[]> _tracks = [];
    private readonly Dictionary<(int Entity, int Born), CorpseUpdate?[]> _updates = [];
    private int _reached = int.MinValue;

    /// <summary>Makes an empty record for these corpses.</summary>
    /// <param name="corpses">Every corpse in the demo.</param>
    /// <exception cref="ArgumentNullException"><paramref name="corpses"/> is null.</exception>
    /// <exception cref="ArgumentException">A corpse has no death tick, or ends before it dies.</exception>
    public CorpseRecord(IReadOnlyList<RecordedCorpse> corpses)
    {
        ArgumentNullException.ThrowIfNull(corpses);

        _corpses = [.. corpses];

        foreach (RecordedCorpse recorded in _corpses)
        {
            // Stryker disable once : a mutant that empties the guard body leaves 'born'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (recorded.Corpse.FirstTick is not { } born || recorded.LastTick < born)
            {
                throw new ArgumentException("A recorded corpse needs its death tick, and must end after it.", nameof(corpses));
            }

            _tracks[(recorded.Corpse.EntityIndex, born)] = new (Vector3, Quaternion)[]?[recorded.LastTick - born + 1];
            _updates[(recorded.Corpse.EntityIndex, born)] = new CorpseUpdate?[recorded.LastTick - born + 1];
        }
    }

    /// <summary>Each tick's physics impact sounds, as the corpses' frames played them (B172); written by the pass, read by the renderer.</summary>
    private readonly ConcurrentDictionary<int, PhysicsImpactSound[]> _impactSounds = [];

    /// <summary>The impact sounds the corpses' physics frame at a tick played — `PlayImpactSounds`' list for that frame.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The sounds, empty past <see cref="Reached"/> or for a quiet tick.</returns>
    public IReadOnlyList<PhysicsImpactSound> ImpactSoundsAt(int tick) =>
        tick <= Reached && _impactSounds.TryGetValue(tick, out PhysicsImpactSound[]? heard) ? heard : [];

    /// <summary>Each tick's `Friction` reports, written by the pass and read by the renderer.</summary>
    private readonly ConcurrentDictionary<int, CorpseFriction[]> _frictions = [];

    /// <summary>The `Friction` reports the corpses' physics made at a tick.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The reports, empty past <see cref="Reached"/> or for a still tick.</returns>
    public IReadOnlyList<CorpseFriction> FrictionsAt(int tick) =>
        tick <= Reached && _frictions.TryGetValue(tick, out CorpseFriction[]? heard) ? heard : [];

    /// <summary>Every corpse the record holds.</summary>
    public IReadOnlyList<RecordedCorpse> Corpses => _corpses;

    /// <summary>The last tick every corpse's pose has been recorded for, or <see cref="int.MinValue"/> before the first.</summary>
    public int Reached => Volatile.Read(ref _reached);

    /// <summary>Whether <see cref="Run"/> has ended — finished, cancelled or failed — so <see cref="Reached"/> moves no further.</summary>
    public bool Ended => Volatile.Read(ref _ended);

    /// <summary>How many readers <see cref="WaitFor"/> holds now, for a test that orders a race on it.</summary>
    internal int Waiters => Volatile.Read(ref _waiters);

    private readonly object _gate = new();
    private bool _ended;
    private int _waiters;

    /// <summary>
    /// Blocks until the record has reached <paramref name="tick"/> (or the last tick it records, for a later one), its run has
    /// ended, or <paramref name="token"/> is cancelled: for a reader on another thread that must not run ahead of it (B876
    /// fix 8d item 4, the checkpoint pass's death cam).
    /// </summary>
    /// <param name="tick">The tick wanted.</param>
    /// <param name="token">Ends the wait.</param>
    /// <returns>Whether the record has reached the tick.</returns>
    public bool WaitFor(int tick, CancellationToken token)
    {
        int last = int.MinValue;

        foreach (RecordedCorpse recorded in _corpses)
        {
            last = Math.Max(last, recorded.LastTick);
        }

        int wanted = Math.Min(tick, last);

        if (Reached >= wanted)
        {
            return Reached >= tick;
        }

        using CancellationTokenRegistration woken = token.Register(Wake);

        lock (_gate)
        {
            _waiters++;

            try
            {
                while (Reached < wanted && !_ended && !token.IsCancellationRequested)
                {
                    Monitor.Wait(_gate);
                }
            }
            finally
            {
                _waiters--;
            }
        }

        return Reached >= tick;
    }

    /// <summary>Wakes every <see cref="WaitFor"/> to look again.</summary>
    private void Wake()
    {
        lock (_gate)
        {
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Publishes a recorded tick to readers and waiters.</summary>
    private void Publish(int tick)
    {
        Volatile.Write(ref _reached, tick);
        Wake();
    }

    /// <summary>A corpse's recorded pose at a tick.</summary>
    /// <param name="entity">The index the corpse is drawn under.</param>
    /// <param name="born">Its death tick.</param>
    /// <param name="tick">The tick asked for.</param>
    /// <param name="state">Each element's position and orientation, as <see cref="IvpRagdoll.State"/> reported it.</param>
    /// <returns>Whether the record holds it — false past <see cref="Reached"/>, outside the corpse's window, or for a stranger.</returns>
    public bool TryGet(int entity, int born, int tick, out (Vector3 Position, Quaternion Orientation)[]? state)
    {
        state = null;

        if (tick > Reached || tick < born || !_tracks.TryGetValue((entity, born), out (Vector3, Quaternion)[]?[]? track) ||
            tick - born >= track.Length)
        {
            return false;
        }

        state = track[tick - born];
        return state is not null;
    }

    /// <summary>A corpse's last physics update as of a tick, or null — past <see cref="Reached"/>, before its first, or for a stranger.</summary>
    /// <param name="entity">The index the corpse is drawn under.</param>
    /// <param name="born">Its death tick.</param>
    /// <param name="tick">The tick asked for.</param>
    /// <returns>The update, the same instance across every tick no update came in.</returns>
    public CorpseUpdate? UpdateAt(int entity, int born, int tick) =>
        tick <= Reached && tick >= born && _updates.TryGetValue((entity, born), out CorpseUpdate?[]? track) && tick - born < track.Length
            ? track[tick - born]
            : null;

    /// <summary>Runs <see cref="Run"/> on the pool: the background pass the viewer starts.</summary>
    /// <param name="geometry">The map's loaded model frames, by path — read only.</param>
    /// <param name="createWorld">The environment with the map loaded; null for none.</param>
    /// <param name="surfaces">The game's surfaces.</param>
    /// <param name="intervalPerTick">The demo's seconds per tick.</param>
    /// <param name="token">Stops the pass between ticks.</param>
    /// <param name="clock">The demo's client clock; null for none.</param>
    /// <returns>The pass: cancelled, failed or finished, it has ended (<see cref="Ended"/>) by the time this completes.</returns>
    /// <remarks>
    /// **The token is not the task's** (B876 review 9, Sonnet 2): a task cancelled before its body runs never runs it, so
    /// <see cref="Ended"/> stayed false and a <see cref="WaitFor"/> with no token of its own waited forever. The body always
    /// runs, and <see cref="Run"/> ends at once on a cancelled token.
    /// </remarks>
    public Task Start(
        Func<string, PropModels.ModelFrames?> geometry,
        Func<float, IvpRagdollWorld>? createWorld,
        VphysicsSurfaceProps surfaces,
        float intervalPerTick,
        CancellationToken token,
        ClientClock? clock = null) =>
        Task.Run(() => Run(geometry, createWorld, surfaces, intervalPerTick, token, clock), CancellationToken.None);

    /// <summary>Simulates every corpse straight through, recording as it goes — the background pass.</summary>
    /// <param name="geometry">The map's loaded model frames, by path — read only.</param>
    /// <param name="createWorld">The environment with the map loaded, as the live viewer builds it; null for none.</param>
    /// <param name="surfaces">The game's surfaces, when <paramref name="createWorld"/> is null.</param>
    /// <param name="intervalPerTick">The demo's seconds per tick.</param>
    /// <param name="token">Stops the pass between ticks.</param>
    /// <param name="clock">The demo's client clock (<see cref="CorpsePhysics.Clock"/>), the live path's own; null for none.</param>
    /// <exception cref="OperationCanceledException"><paramref name="token"/> was cancelled.</exception>
    public void Run(
        Func<string, PropModels.ModelFrames?> geometry,
        Func<float, IvpRagdollWorld>? createWorld,
        VphysicsSurfaceProps surfaces,
        float intervalPerTick,
        CancellationToken token,
        ClientClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(surfaces);

        try
        {
            Record(geometry, createWorld, surfaces, intervalPerTick, clock, token);
        }
        finally
        {
            // A waiter whose tick will never be recorded is let go, whatever ended the run.
            Volatile.Write(ref _ended, true);
            Wake();
        }
    }

    private void Record(
        Func<string, PropModels.ModelFrames?> geometry,
        Func<float, IvpRagdollWorld>? createWorld,
        VphysicsSurfaceProps surfaces,
        float intervalPerTick,
        ClientClock? clock,
        CancellationToken token)
    {
        if (_corpses.Length == 0)
        {
            return;
        }

        EntityModelSet models = new() { Geometry = geometry, IntervalPerTick = intervalPerTick };
        models.Corpses.CreateWorld = createWorld;
        models.Corpses.Surfaces = surfaces;
        models.Corpses.Clock = clock ?? ClientClock.None;

        // Gathered per tick and published whole, before `Reached` passes it, like the poses.
        Dictionary<int, List<PhysicsImpactSound>> pending = [];

        models.Corpses.ImpactHeard = (tick, sound) =>
        {
            if (!pending.TryGetValue(tick, out List<PhysicsImpactSound>? heard))
            {
                pending[tick] = heard = [];
            }

            heard.Add(sound);
        };

        Dictionary<int, List<CorpseFriction>> pendingFrictions = [];

        models.Corpses.FrictionHeard = (tick, friction) =>
        {
            if (!pendingFrictions.TryGetValue(tick, out List<CorpseFriction>? heard))
            {
                pendingFrictions[tick] = heard = [];
            }

            heard.Add(friction);
        };

        int first = int.MaxValue;
        int last = int.MinValue;
        List<SceneProp> all = [];

        foreach (RecordedCorpse recorded in _corpses)
        {
            all.Add(recorded.Corpse);
            first = Math.Min(first, recorded.Corpse.FirstTick!.Value);
            last = Math.Max(last, recorded.LastTick);
        }

        models.Add(all, geometry);

        List<SceneProp> alive = [];
        List<int> aliveIndex = [];

        // **Each corpse as the last tick resolved it** (B574): its sequence is resolved in place, and a corpse handed in
        // fresh from its record every tick was copied whole every tick to write the same sequence again.
        SceneProp[] resolved = new SceneProp[_corpses.Length];

        for (int index = 0; index < _corpses.Length; index++)
        {
            resolved[index] = _corpses[index].Corpse;
        }

        for (int tick = first; tick <= last; tick++)
        {
            token.ThrowIfCancellationRequested();

            alive.Clear();
            aliveIndex.Clear();

            for (int index = 0; index < _corpses.Length; index++)
            {
                RecordedCorpse recorded = _corpses[index];

                if (recorded.Corpse.FirstTick <= tick && tick <= recorded.LastTick)
                {
                    alive.Add(resolved[index]);
                    aliveIndex.Add(index);
                }
            }

            // **The live path's own clock**: a moment's seconds are the client's clock at its tick (`MomentInfo.Seconds`).
            models.CurrentTick = tick;

            // An offline recording has no wall clock: its jiggle bones step on demo time, as a moment with none does (B615).
            models.RealTime = tick * (double)intervalPerTick;
            models.AdvanceCorpsesAlone(alive, models.Corpses.Clock.CurTickAt(tick) * (double)intervalPerTick);

            for (int at = 0; at < alive.Count; at++)
            {
                resolved[aliveIndex[at]] = alive[at];
            }

            foreach (SceneProp corpse in alive)
            {
                Store(models.Corpses, corpse, tick);
            }

            foreach ((int heardAt, List<PhysicsImpactSound> heard) in pending)
            {
                _impactSounds[heardAt] = [.. heard];
            }

            pending.Clear();

            foreach ((int heardAt, List<CorpseFriction> heard) in pendingFrictions)
            {
                _frictions[heardAt] = [.. heard];
            }

            pendingFrictions.Clear();
            Publish(tick);
        }
    }

    /// <summary>Writes one corpse's pose at a tick into its track, sharing the previous tick's array when nothing moved.</summary>
    private void Store(CorpsePhysics corpses, SceneProp corpse, int tick)
    {
        int born = corpse.FirstTick!.Value;

        // Stryker disable once : a mutant that empties the guard body leaves 'state' and 'track'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (corpses.StateOf(corpse.EntityIndex) is not { } state || !_tracks.TryGetValue((corpse.EntityIndex, born), out (Vector3 Position, Quaternion Orientation)[]?[]? track))
        {
            return;
        }

        int at = tick - born;

        // At the death tick no update has run; what the recorder holds then is an earlier corpse's in the same index.
        _updates[(corpse.EntityIndex, born)][at] = at == 0 ? null : corpses.UpdateOf(corpse.EntityIndex);

        // The state is the ragdoll's own buffer, so a pose that moved is copied out; one that held shares the tick before's (finding 82).
        track[at] = at > 0 && track[at - 1] is { } before && before.AsSpan().SequenceEqual(state) ? before : [.. state];
    }
}
