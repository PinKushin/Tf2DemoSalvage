using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What one view last knew of an entity's bone setup, which decides its cycle history's resets (B878).</summary>
/// <param name="SetUpAt">The tick its bones were last set up; updates received after it have not been seen by a setup.</param>
/// <param name="ParityThen">
/// <c>m_nPrevNewSequenceParity</c>: the parity its newest update stated at that setup, which
/// <c>MaintainSequenceTransitions</c> stores (<c>c_baseanimating.cpp:1835</c>); −1 before any, the constructor's (<c>:716</c>).
/// </param>
/// <param name="AnchoredAt">
/// The arrival of the newest update that reset the cycle history before that setup — an anchor still in force until a
/// real reset supersedes it or the bracket leaves it behind — or null.
/// </param>
/// <param name="Layers">
/// Per overlay element, the last `CheckForLayerChanges` guard a setup of this view ran in that element's watcher (B876);
/// null when none ever ran.
/// </param>
/// <remarks>
/// **A view-time fact.** The engine sets bones up on demand — drawing, an attachment, a hitbox, a merge
/// (<c>docs/RISKS.md</c> B878) — so which updates reset the cycle depends on what the camera saw. A timeline is shared, so
/// the state lives with the view that drew it (<see cref="BoneSetups"/>), never on the track.
/// </remarks>
public readonly record struct BoneSetup(int SetUpAt, int ParityThen, int? AnchoredAt, IReadOnlyList<LayerGuard?>? Layers = null)
{
    /// <summary>An entity no setup has seen: every update's parity differs from the constructor's −1.</summary>
    public static BoneSetup Never { get; } = new(int.MinValue, -1, null);
}

/// <summary>A `CheckForLayerChanges` guard a view's bone setup ran on one overlay element (B876).</summary>
/// <param name="Life">The arrival that made the element's watcher: a guard in an earlier watcher is not this one's.</param>
/// <param name="Older">The changetime of the pair's older entry, `pPrev1`, which the guard rewrote.</param>
/// <param name="Before">The older entry of the guard before it in the same watcher, or null: still the third sample of the pair after.</param>
/// <param name="Looping">The flag it set, `IsSequenceLooping` of the newer entry's sequence (`c_baseanimatingoverlay.cpp:277`).</param>
/// <param name="At">The setup's own tick, fractional for a frame between ticks (B887): a record from a later setup than the
/// moment drawn — a seek back — is not believed (B876 review 1).</param>
/// <remarks>
/// **Only the rewrites a later pair can read are kept**: a pair reads its older entry and the one before, so the last two
/// guards are all a later sample can see; the flag is the last guard's, since nothing else sets it.
/// </remarks>
public readonly record struct LayerGuard(int Life, int Older, int? Before, bool Looping, double At);
