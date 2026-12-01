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
            new(_sequenceResets),
            _slotChecks.ToDictionary(static pair => pair.Key, static pair => pair.Value.ToList()),
            new(_barrelSpin),
            (_barrelSeconds, _previousFrameSeconds));

    /// <summary>
    /// Every entity forgotten (<see cref="ForgetEntities"/>), then what <paramref name="saved"/> kept put back; null keeps
    /// nothing, as a pre-roll from the demo's first tick (D270).
    /// </summary>
    /// <param name="saved">What <see cref="Save"/> copied at the tick the pre-roll starts after, or null.</param>
    public void Restore(SavedEntityState? saved)
    {
        // Every kept map emptied whole, not only the occupants' entries `ForgetEntities` walks: what is restored is the set.
        ForgetEntities();
        _clientCycles.Clear();
        _propClocks.Clear();
        _restartCycles.Clear();
        _mainSequences.Clear();
        _gestureClocks.Clear();
        _sequenceResets.Clear();
        _slotChecks.Clear();
        _barrelSpin.Clear();

        if (saved is null)
        {
            return;
        }

        Fill(_clientCycles, saved.ClientCycles);
        Fill(_propClocks, saved.PropClocks);
        _restartCycles.UnionWith(saved.RestartCycles);
        Fill(_mainSequences, saved.MainSequences);
        Fill(_gestureClocks, saved.GestureClocks);
        Fill(_sequenceResets, saved.SequenceResets);

        foreach ((int entity, List<(long Command, bool Active)> answers) in saved.SlotChecks)
        {
            _slotChecks[entity] = [.. answers];
        }

        Fill(_barrelSpin, saved.BarrelSpin);
        (_barrelSeconds, _previousFrameSeconds) = saved.BarrelClock;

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
/// frame since its last restart (`FrameAdvance`), the restart count each compares with, a barrel's angle and the frame clock
/// that turns it, the out-of-range sequences a bone setup reset, and the voice commands already answered. What forgets its
/// past within <see cref="SceneCheckpoints.PreRollTicks"/> — transitions, the event walk, the per-frame latches, faces, duck
/// jumps — is forgotten and posed again by the pre-roll, as a rewind always did (B527), so it is not kept. Value copies:
/// nothing here is shared with the live set.
/// </remarks>
public sealed class SavedEntityState
{
    internal SavedEntityState(
        Dictionary<int, (double Seconds, double Cycle, double Ran)> clientCycles,
        Dictionary<int, (double Seconds, float Cycle, double Start)> propClocks,
        HashSet<int> restartCycles,
        Dictionary<int, (int Sequence, double Tick, string Model, bool Recovered, int Restarts)> mainSequences,
        Dictionary<(int Entity, GestureSlot Slot), (long Started, double Behind, double Run, long Frame)> gestureClocks,
        Dictionary<int, (int Networked, double Seconds)> sequenceResets,
        Dictionary<int, List<(long Command, bool Active)>> slotChecks,
        Dictionary<int, (float Velocity, float Angle)> barrelSpin,
        (double Seconds, double Previous) barrelClock)
    {
        ClientCycles = clientCycles;
        PropClocks = propClocks;
        RestartCycles = restartCycles;
        MainSequences = mainSequences;
        GestureClocks = gestureClocks;
        SequenceResets = sequenceResets;
        SlotChecks = slotChecks;
        BarrelSpin = barrelSpin;
        BarrelClock = barrelClock;
    }

    internal Dictionary<int, (double Seconds, double Cycle, double Ran)> ClientCycles { get; }

    internal Dictionary<int, (double Seconds, float Cycle, double Start)> PropClocks { get; }

    internal HashSet<int> RestartCycles { get; }

    internal Dictionary<int, (int Sequence, double Tick, string Model, bool Recovered, int Restarts)> MainSequences { get; }

    internal Dictionary<(int Entity, GestureSlot Slot), (long Started, double Behind, double Run, long Frame)> GestureClocks { get; }

    internal Dictionary<int, (int Networked, double Seconds)> SequenceResets { get; }

    internal Dictionary<int, List<(long Command, bool Active)>> SlotChecks { get; }

    internal Dictionary<int, (float Velocity, float Angle)> BarrelSpin { get; }

    internal (double Seconds, double Previous) BarrelClock { get; }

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
            Line("resets", SequenceResets),
            Line("slots", SlotChecks.ToDictionary(static pair => pair.Key, static pair => string.Join(',', pair.Value))),
            Line("barrels", BarrelSpin),
            "barrel clock " + BarrelClock);

    private static string Line<TKey, TValue>(string name, Dictionary<TKey, TValue> values)
        where TKey : notnull =>
        name + " " + string.Join(' ', values.OrderBy(static pair => pair.Key).Select(static pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key}={pair.Value}")));
}
