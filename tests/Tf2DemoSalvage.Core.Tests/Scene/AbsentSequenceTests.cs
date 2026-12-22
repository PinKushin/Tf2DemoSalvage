using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What an entity that never sent a sequence is playing.
/// </summary>
/// <remarks>
/// **Zero, which is the engine's default — not a sentinel of our own.** `m_nSequence` is a plain
/// int on `CBaseAnimating`, initialised to 0 (`BaseAnimatingOverlay.cpp:104`), and a delta format
/// only sends what changed from the baseline. So "never mentioned" and "sequence 0" are the same
/// statement about the wire, and there is nothing for a third value to mean.
///
/// **This project used −1 for it, and every consumer immediately undid that.** `EntityModels` clamps
/// with `Math.Max(0, pose.Sequence)` in two places, and `PropModels.Select` opens with
/// `int wanted = sequence &lt; 0 ? 0 : sequence;` under a comment stating the rule outright: *"A
/// sequence the demo never mentioned is sequence zero, not an error."* Three sites converting the
/// sentinel back into the value it stood for.
///
/// **It was not harmless, because one consumer does not clamp — it compares.**
/// `InterpolateCycle` treats a change of sequence as a cut and stops interpolating the cycle:
///
/// <code>
/// if (from.Sequence != to.Sequence) { return from.Cycle; }
/// </code>
///
/// So an entity whose first keyframe was "absent" (−1) and whose next stated sequence 0 registered a
/// sequence change that never happened, and its animation was cut at that boundary rather than
/// interpolated through. With the engine's default the two keyframes agree and the cycle flows.
///
/// Found by auditing nullable accessors for invented unknowns, on the owner's rule that Valve's data
/// has no nulls — it is values, not pointers, so absence is always a default and never a third
/// state.
/// </remarks>
public sealed class AbsentSequenceTests
{
    [Test]
    public void AbsentSequence_APoseNeverToldASequence_IsPlayingSequenceZero()
    {
        ScenePose pose = new();

        pose.Sequence.ShouldBe(0);
    }
}
