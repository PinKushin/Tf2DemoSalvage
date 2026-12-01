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

    private readonly SortedList<int, (SavedEntityState Models, SavedFeet? Feet)> _kept = [];

    /// <summary>How many checkpoints are kept.</summary>
    public int Count => _kept.Count;

    /// <summary>
    /// Keeps the state after a pass's frame at <paramref name="tick"/>, if it is a checkpoint tick not yet kept. Only for a
    /// frame of a one-frame-a-tick pass (the class's remarks).
    /// </summary>
    /// <param name="tick">The frame's whole tick, posed.</param>
    /// <param name="models">The models it posed.</param>
    /// <param name="source">Where its players came from, whose feet it turned; null for none.</param>
    public void Keep(int tick, EntityModelSet models, IMomentSource? source)
    {
        System.ArgumentNullException.ThrowIfNull(models);

        if (tick % SpacingTicks != 0 || _kept.ContainsKey(tick))
        {
            return;
        }

        _kept[tick] = (models.Save(), source?.SaveFeet());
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
    public int Restore(int target, int firstTick, EntityModelSet models, IMomentSource? source)
    {
        System.ArgumentNullException.ThrowIfNull(models);

        int? found = null;

        foreach (int tick in _kept.Keys)
        {
            if (tick > target - PreRollTicks)
            {
                break;
            }

            found = tick >= firstTick ? tick : found;
        }

        if (found is { } at)
        {
            (SavedEntityState saved, SavedFeet? feet) = _kept[at];
            models.Restore(saved);
            source?.RestoreFeet(feet);

            return at + 1;
        }

        models.Restore(null);
        source?.RestoreFeet(null);

        return firstTick;
    }

    /// <summary>Forgets every checkpoint: another demo, or another level.</summary>
    public void Clear() => _kept.Clear();
}
