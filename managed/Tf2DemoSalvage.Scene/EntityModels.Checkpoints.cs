using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>What this set carries that a pre-roll cannot rebuild, copied (D270).</summary>
    /// <returns>The copy, which <see cref="Restore"/> puts back.</returns>
    public SavedEntityState Save() =>
        new(
            new(_clientCycles),
            new(_propClocks),
            [.. _restartCycles],
            new(_mainSequences),
            new(_gestureClocks),
            _slotChecks.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToList()),
            (_barrelSeconds, _previousFrameSeconds))
        {
            BarrelSpin = new(_barrelSpin),
            SequenceResets = new(_sequenceResets),
            Loader = Loader?.Save(),
        };

    /// <summary>
    /// The level's model lookup (D283 group D), set with <see cref="Geometry"/>; null before a level with assets is bound.
    /// **Its state rides the set's checkpoints** (D270, B928): which dynamic models are loaded, queued and referenced, and the
    /// unload clock, as the playthrough left them.
    /// </summary>
    public ModelLoader? Loader { get; set; }

    /// <summary>
    /// Every entity forgotten (<see cref="ForgetEntities"/>), then what <paramref name="saved"/> kept put back; null keeps
    /// nothing, as a pre-roll from the demo's first tick (D270).
    /// </summary>
    /// <param name="saved">What <see cref="Save"/> copied at the tick the pre-roll starts after, or null.</param>
    /// <param name="drawn">
    /// Whether the draw-dependent state is put back too (D272): whenever it was kept under the demo's camera; a seek watched
    /// with another forgets it at its window (<see cref="ForgetDrawn"/>) and rebuilds it there with the watcher's camera.
    /// </param>
    public void Restore(SavedEntityState? saved, bool drawn = false)
    {
        // Every kept map emptied whole, not only the occupants' entries `ForgetEntities` walks: what is restored is the set.
        // **The draw-dependent state is forgotten unless the seek's camera is the one it was kept under** (B876 review 7 A,
        // D272): a barrel's spin and a bone setup's sequence reset happen only where bones are set up, so they are a camera's.
        ForgetEntities();
        ForgetDrawn();
        Adopt(saved, drawn);
    }

    /// <summary>
    /// Forgets what only a bone setup writes — a barrel's spin, a missing sequence's reset (B876 review 7 A): a seek watched
    /// with another camera than its checkpoint's rebuilds it over the window with its own (D272).
    /// </summary>
    public void ForgetDrawn()
    {
        _sequenceResets.Clear();
        _barrelSpin.Clear();
    }

    /// <summary>
    /// What <paramref name="saved"/> kept put in place of the set's own, **every entity's bounded state left as it is**
    /// (B876 review 8 item 2, the lead's design): an approximate seek that has played on past a checkpoint has rebuilt every
    /// bounded state, so only what has no bound on its memory is the checkpoint's to give.
    /// </summary>
    /// <param name="saved">What <see cref="Save"/> copied, or null for nothing kept.</param>
    /// <param name="drawn">Whether the draw-dependent state is the checkpoint's too (D272); false keeps the set's own.</param>
    public void Adopt(SavedEntityState? saved, bool drawn)
    {
        _clientCycles.Clear();
        _propClocks.Clear();
        _restartCycles.Clear();
        _mainSequences.Clear();
        _replaySequences.Clear();
        _gestureClocks.Clear();
        _slotChecks.Clear();

        // The loader is unbounded state too: a model released 149 s before the checkpoint unloads a second after it.
        // The packed models follow it, as its own step's unloads and finishes do.
        if (Loader?.Restore(saved?.Loader) is ({ } lost, { } gained))
        {
            Unpack(lost);
            Precache(gained);
        }

        if (saved is null)
        {
            return;
        }

        if (drawn)
        {
            ForgetDrawn();
            Fill(_barrelSpin, saved.BarrelSpin);
            Fill(_sequenceResets, saved.SequenceResets);
        }

        Fill(_clientCycles, saved.ClientCycles);
        Fill(_propClocks, saved.PropClocks);
        _restartCycles.UnionWith(saved.RestartCycles);
        Fill(_mainSequences, saved.MainSequences);
        Fill(_gestureClocks, saved.GestureClocks);

        foreach ((int entity, List<(long Command, bool Active)> answers) in saved.SlotChecks)
        {
            _slotChecks[entity] = [.. answers];
        }

        (_barrelSeconds, _previousFrameSeconds) = saved.FrameClock;

        static void Fill<TKey, TValue>(Dictionary<TKey, TValue> into, Dictionary<TKey, TValue> from)
            where TKey : notnull
        {
            foreach (KeyValuePair<TKey, TValue> pair in from)
            {
                into[pair.Key] = pair.Value;
            }
        }
    }
}

/// <summary>
/// The state an <see cref="EntityModelSet"/> carries from frame to frame that a seek's pre-roll cannot rebuild, at one tick
/// (D270, above Valve).
/// </summary>
/// <remarks>
/// **Only the state with no bound on its memory**: a player's main cycle and a client-side prop's, each integrated frame by
/// frame since its last restart (`FrameAdvance`), the restart count each compares with, the frame clock, and the voice
/// commands already answered — all camera-free. What forgets its past within <see cref="SceneCheckpoints.PreRollTicks"/> —
/// transitions, the event walk, the per-frame latches, faces, duck jumps — is forgotten and posed again by the pre-roll, as a
/// rewind always did (B527), so it is not kept. **What only a bone setup writes** (B876 review 7 A: a minigun's barrel spin, a
/// missing sequence's reset) is a camera's: kept as the pass drew it with the demo's own camera (D272), and put back only for
/// a seek watched with that camera; any other rebuilds it over the window with its own. Value copies: nothing here is shared
/// with the live set.
/// </remarks>
public sealed class SavedEntityState
{
    internal SavedEntityState(
        Dictionary<int, (double Seconds, double Cycle, double Ran)> clientCycles,
        Dictionary<int, (double Seconds, float Cycle, double Start)> propClocks,
        HashSet<int> restartCycles,
        Dictionary<int, (int Sequence, double Tick, string Model, int Restarts)> mainSequences,
        Dictionary<(int Entity, GestureSlot Slot), (long Started, double Behind, double Run, long Frame)> gestureClocks,
        Dictionary<int, List<(long Command, bool Active)>> slotChecks,
        (double Seconds, double Previous) frameClock)
    {
        ClientCycles = clientCycles;
        PropClocks = propClocks;
        RestartCycles = restartCycles;
        MainSequences = mainSequences;
        GestureClocks = gestureClocks;
        SlotChecks = slotChecks;
        FrameClock = frameClock;
    }

    internal Dictionary<int, (double Seconds, double Cycle, double Ran)> ClientCycles { get; }

    internal Dictionary<int, (double Seconds, float Cycle, double Start)> PropClocks { get; }

    internal HashSet<int> RestartCycles { get; }

    internal Dictionary<int, (int Sequence, double Tick, string Model, int Restarts)> MainSequences { get; }

    internal Dictionary<(int Entity, GestureSlot Slot), (long Started, double Behind, double Run, long Frame)> GestureClocks { get; }

    internal Dictionary<int, List<(long Command, bool Active)>> SlotChecks { get; }

    /// <summary>The frame clock and the frame's before it: the flip seeds' and creations' clock, and the barrel's.</summary>
    internal (double Seconds, double Previous) FrameClock { get; }

    /// <summary>Each minigun's barrel velocity and angle: draw-dependent, put back only under the camera it was kept with (D272).</summary>
    internal Dictionary<int, (float Velocity, float Angle)> BarrelSpin { get; init; } = [];

    /// <summary>Each missing sequence's reset (`c_baseanimating.cpp:1967-1970`): draw-dependent, as <see cref="BarrelSpin"/>.</summary>
    internal Dictionary<int, (int Networked, double Seconds)> SequenceResets { get; init; } = [];

    /// <summary>The model loader's state (D283 group D), or null for a set with none bound.</summary>
    internal SavedLoader? Loader { get; init; }

    /// <summary>Every value held, in key order, as text that round-trips each number: two equal fingerprints are two equal states.</summary>
    /// <returns>One line per map, named.</returns>
    /// <remarks>For the light step's and the background pass's tests (D271), which compare a checkpoint with a full step's.</remarks>
    public string Fingerprint() =>
        string.Join(
            '\n',
            Line("cycles", ClientCycles),
            Line("props", PropClocks),
            "restarts " + string.Join(' ', RestartCycles.Order()),
            Line("sequences", MainSequences),
            Line("gestures", GestureClocks.ToDictionary(static pair => pair.Key.ToString(), static pair => pair.Value)),
            Line("slots", SlotChecks.ToDictionary(static pair => pair.Key, static pair => string.Join(',', pair.Value))),
            "frame clock " + FrameClock,
            Line("barrels", BarrelSpin),
            Line("resets", SequenceResets),
            Loader?.Fingerprint() ?? "loader none");

    private static string Line<TKey, TValue>(string name, Dictionary<TKey, TValue> values)
        where TKey : notnull =>
        name + " " + string.Join(' ', values.OrderBy(static pair => pair.Key).Select(static pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key}={pair.Value}")));
}
