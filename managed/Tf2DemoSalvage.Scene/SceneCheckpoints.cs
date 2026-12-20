using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// **A seek draws what playing there draws** (D270, above Valve): what the scene carries from frame to frame, kept at
/// checkpoint ticks of a one-frame-a-tick pass, so a seek restores the nearest and poses on from it to its target.
/// </summary>
/// <remarks>
/// **The oracle is playing through one frame a tick from the demo's first tick.** Only such a pass may keep a checkpoint
/// — a seek's own pre-roll, which starts at the first tick or at a checkpoint and poses every tick — never a played frame,
/// whose frame rate is the viewer's. **One mechanism for every state**: <see cref="EntityModelSet.Save"/> keeps what has no
/// bound on its memory (<see cref="SavedEntityState"/>), and the rest is forgotten and posed again over the <see cref="PreRollTicks"/> before the target,
/// as a rewind's window always was (B527). So a restore is the newest checkpoint at least that far before the target.
/// </remarks>
public sealed class SceneCheckpoints
{
    /// <summary>The ticks between two checkpoints: D217's two seconds at 66 ticks a second.</summary>
    public const int SpacingTicks = 133;

    /// <summary>How many ticks a restore poses at least before its target, so every short-lived state is built again (B527).</summary>
    public const int PreRollTicks = 133;

    /// <remarks>
    /// `Sounds` is the sound deck's flags as its presenter copied them (B876; a Presentation type, which Scene cannot name):
    /// opaque here, handed back by <see cref="Restore(int, int, EntityModelSet, IMomentSource?, out object?)"/>.
    /// </remarks>
    /// `Drawn` says the state was kept under the demo's own camera (D272), so its draw-dependent half is that camera's.
    private readonly SortedList<int, (SavedEntityState Models, SavedFeet? Feet, object? Sounds, bool Drawn)> _kept = [];

    /// <summary>
    /// The decals as the presenter copied them at each kept tick (D270; a Presentation type, opaque here): read by tick
    /// (<see cref="DecalsAt"/>), since a restore says which tick it put back.
    /// </summary>
    private readonly Dictionary<int, object?> _decals = [];

    /// <summary>
    /// **One lock over the list** (D271): the background pass keeps from its own thread while the window's seeks keep and
    /// restore from theirs. A `System.Threading.Lock`, held only for a lookup or an insert — the copies are made and put back
    /// outside it — so neither thread waits on the other's posing; a kept state is never written again, so reading it
    /// unlocked after the lookup is safe.
    /// </summary>
    private readonly System.Threading.Lock _gate = new();

    /// <summary>How many checkpoints are kept.</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _kept.Count;
            }
        }
    }

    /// <summary>
    /// Keeps the state after a pass's frame at <paramref name="tick"/>, if it is a checkpoint tick not yet kept. Only for a
    /// frame of a one-frame-a-tick pass (the class's remarks).
    /// </summary>
    /// <param name="tick">The frame's whole tick, posed.</param>
    /// <param name="models">The models it posed.</param>
    /// <param name="source">Where its players came from, whose feet it turned; null for none.</param>
    /// <param name="sounds">Copies the sound deck's flags (B876); null keeps none.</param>
    /// <param name="drawn">Whether the frame was posed under the demo's own camera (D272): its draw-dependent state is then that camera's.</param>
    /// <param name="decals">Copies the decals (D270); null keeps none.</param>
    /// <returns>Whether this call kept one.</returns>
    public bool Keep(
        int tick, EntityModelSet models, IMomentSource? source, System.Func<object?>? sounds = null, bool drawn = false, System.Func<object?>? decals = null)
    {
        System.ArgumentNullException.ThrowIfNull(models);

        if (tick % SpacingTicks != 0 || Has(tick))
        {
            return false;
        }

        (SavedEntityState, SavedFeet?, object?, bool) saved = (models.Save(), source?.SaveFeet(), sounds?.Invoke(), drawn);
        object? placed = decals?.Invoke();

        lock (_gate)
        {
            if (!_kept.TryAdd(tick, saved))
            {
                return false;
            }

            _decals[tick] = placed;

            return true;
        }
    }

    /// <summary>The decals kept at <paramref name="tick"/>, or null: none kept there, or a keeper that copied none.</summary>
    /// <param name="tick">The checkpoint's tick — the one before what <see cref="Restore(int, int, EntityModelSet, IMomentSource?)"/> returns.</param>
    /// <returns>What the keeper's copy made, or null.</returns>
    public object? DecalsAt(int tick)
    {
        lock (_gate)
        {
            return _decals.GetValueOrDefault(tick);
        }
    }

    /// <summary>Whether a checkpoint is kept at <paramref name="tick"/>.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>True when one is.</returns>
    public bool Has(int tick)
    {
        lock (_gate)
        {
            return _kept.ContainsKey(tick);
        }
    }

    /// <summary>What is kept at <paramref name="tick"/>, or null: for a test comparing two passes' state.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The kept state's fingerprint and the feet's, or null.</returns>
    public (string Models, string? Feet)? FingerprintAt(int tick)
    {
        lock (_gate)
        {
            return _kept.TryGetValue(tick, out (SavedEntityState Models, SavedFeet? Feet, object? Sounds, bool Drawn) kept)
                ? (kept.Models.Fingerprint(), kept.Feet?.Fingerprint())
                : null;
        }
    }

    /// <summary>The sound deck kept at <paramref name="tick"/>, or null: for a test comparing it with a playthrough's.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>What the keeper's copy made, or null.</returns>
    public object? SoundsAt(int tick)
    {
        lock (_gate)
        {
            return _kept.TryGetValue(tick, out (SavedEntityState Models, SavedFeet? Feet, object? Sounds, bool Drawn) kept) ? kept.Sounds : null;
        }
    }

    /// <summary>
    /// Puts back the newest checkpoint at least <see cref="PreRollTicks"/> before <paramref name="target"/>, or forgets
    /// everything when there is none, and says where the pre-roll starts.
    /// </summary>
    /// <param name="target">The tick the seek shows.</param>
    /// <param name="firstTick">The demo's first tick, where a pass with no checkpoint starts.</param>
    /// <param name="models">The models, restored.</param>
    /// <param name="source">The source, whose feet are restored; null for none.</param>
    /// <returns>The first tick to pose: the one after the checkpoint, or <paramref name="firstTick"/>.</returns>
    public int Restore(int target, int firstTick, EntityModelSet models, IMomentSource? source) =>
        Restore(target, firstTick, models, source, out _);

    /// <summary>The same, handing back the sound deck the checkpoint kept, or null with none restored.</summary>
    /// <param name="target">The tick the seek shows.</param>
    /// <param name="firstTick">The demo's first tick.</param>
    /// <param name="models">The models, restored.</param>
    /// <param name="source">The source, whose feet are restored; null for none.</param>
    /// <param name="sounds">The deck it kept (B876), or null.</param>
    /// <returns>The first tick to pose.</returns>
    /// <remarks>
    /// A checkpoint kept under the demo's own camera gives its draw-dependent state too (D272), whoever watches: the seek's
    /// window forgets it for another camera (`EntityModelSet.ForgetDrawn`; B876 review 9, Fable L1), one forget in one place.
    /// </remarks>
    public int Restore(int target, int firstTick, EntityModelSet models, IMomentSource? source, out object? sounds)
    {
        System.ArgumentNullException.ThrowIfNull(models);

        int? found = null;
        (SavedEntityState Models, SavedFeet? Feet, object? Sounds, bool Drawn)? kept = null;
        sounds = null;

        lock (_gate)
        {
            foreach (int tick in _kept.Keys)
            {
                if (tick > target - PreRollTicks)
                {
                    break;
                }

                found = tick >= firstTick ? tick : found;
            }

            if (found is { } newest)
            {
                kept = _kept[newest];
            }
        }

        if (found is { } at && kept is { } restored)
        {
            models.Restore(restored.Models, drawn: restored.Drawn);
            source?.RestoreFeet(restored.Feet);
            sounds = restored.Sounds;

            return at + 1;
        }

        models.Restore(null);
        source?.RestoreFeet(null);

        return firstTick;
    }

    /// <summary>
    /// Puts the checkpoint kept at exactly <paramref name="tick"/> in place of the live state, **forgetting no entity**
    /// (B876 review 8 item 2): the snap of an approximate seek that has played on past it, whose bounded state playing rebuilt.
    /// </summary>
    /// <param name="tick">The checkpoint's tick.</param>
    /// <param name="models">The live models.</param>
    /// <param name="source">The live source, whose feet are the checkpoint's; null for none.</param>
    /// <param name="sounds">The deck it kept, or null.</param>
    /// <param name="demoCamera">Whether the frame is watched with the demo's own camera (D272): its draw-dependent state too.</param>
    /// <returns>Whether one was kept there.</returns>
    public bool Adopt(int tick, EntityModelSet models, IMomentSource? source, out object? sounds, bool demoCamera)
    {
        System.ArgumentNullException.ThrowIfNull(models);

        (SavedEntityState Models, SavedFeet? Feet, object? Sounds, bool Drawn) kept;
        sounds = null;

        lock (_gate)
        {
            if (!_kept.TryGetValue(tick, out kept))
            {
                return false;
            }
        }

        models.Adopt(kept.Models, drawn: demoCamera && kept.Drawn);
        source?.RestoreFeet(kept.Feet);
        sounds = kept.Sounds;

        return true;
    }

    /// <summary>Forgets every checkpoint: another demo, or another level.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _kept.Clear();
            _decals.Clear();
        }
    }
}
