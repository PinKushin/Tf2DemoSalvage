using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A prop's animation restarts when its sequence parity changes, and its cycle is measured from
/// there.
/// </summary>
/// <remarks>
/// **Owner's report, twice, about the same entity:** the spawn health cabinets first *"stay in a
/// animation loop, it doesnt stop"* and then, after the cycle clamp was corrected, *"animating once
/// to open and not closing"*. Both symptoms, one cause.
///
/// **The demo says everything needed and this project read none of it.** Measured on `cp_fulgur`,
/// cabinet 52 is told <c>seq0</c> (idle) → <c>seq1</c> (open) → <c>seq2</c> (close), and every
/// keyframe carries cycle <c>0.00</c>. `EntityModels` then computes
/// <c>elapsed = seconds - AnimationStartSeconds</c> with `AnimationStartSeconds` left at zero for
/// every prop — so `elapsed` is the WHOLE RECORDING. Before the clamp that wrapped for ever; after
/// it, it pins the last frame for ever. Neither is an animation.
///
/// **`C_BaseAnimating` measures the interval from a stamp, not from the start of time.**
/// <c>c_baseanimating.cpp:5480</c>:
///
/// <code>
///   flInterval = ( curtime - m_flAnimTime );
///   float addcycle = flInterval * cyclerate * m_flPlaybackRate;
///   float flNewCycle = GetCycle() + addcycle;
///   m_flAnimTime = curtime;              // re-stamped on every advance
/// </code>
///
/// and it knows an animation RESTARTED from a parity counter — <c>c_baseanimating.cpp:4737</c>:
///
/// <code>
///   // reset prev cycle if new sequence
///   if (m_nNewSequenceParity != m_nPrevNewSequenceParity)
///   {
///       ...
///       m_iv_flCycle.Reset();
///   }
/// </code>
///
/// **Both fields are on the wire; when this test was written this project asked for neither.**
/// `m_nNewSequenceParity` was then read only through `ViewmodelNewSequenceParity`, whose remarks
/// called it *"Decoded and not yet acted on"* — it reaches the viewmodel's pose since B880. `m_flAnimTime` is cited in seven comments and decoded
/// nowhere; the schema puts it in <c>DT_AnimTimeMustBeFirst</c>, not <c>DT_BaseEntity</c>, so
/// asking under the obvious name is silently no match
/// (`docs/memory/a-property-name-needs-its-declaring-table.md`).
///
/// **This test pins the parity half**, which is what a demo can answer without reconstructing the
/// tick-base encoding `RecvProxy_AnimTime` uses: a sequence restart stamps the moment, and the
/// cycle is measured from it. The seventh half-implemented mechanism found in this session.
///
/// Synthetic (D38): the sequence changes here are ones the test put there.
/// </remarks>
public sealed class SequenceParityConformanceTests
{
    /// <summary>Entity slot the prop occupies.</summary>
    private const int Prop = 9;

    [Test]
    public void Build_APropWhoseSequenceParityChanges_RestartsItsAnimationClock()
    {
        // The measured shape: idle, then told to open. The open must be timed from when it was
        // told, not from tick zero.
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            (Tick: 0, Sequence: 0, Parity: 0),
            (Tick: 660, Sequence: 1, Parity: 1)));

        ScenePropTrack track = Single(timeline);

        Started(track, at: 660).ShouldBeGreaterThan(
            0d,
            "the animation began when the server said it did, not at the start of the recording");
    }

    [Test]
    public void Build_APropWhoseSequenceNeverChanges_KeepsItsOriginalClock()
    {
        // **The control.** A prop that has been idling since the demo opened must not have its
        // clock rewritten every time it is mentioned — a restart on every update would pin every
        // looping animation to its first frame, which is the opposite failure and just as wrong.
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            (Tick: 0, Sequence: 0, Parity: 0),
            (Tick: 660, Sequence: 0, Parity: 0)));

        ScenePropTrack track = Single(timeline);

        // **Read the LAST keyframe rather than one at a chosen tick.** A track records only the
        // moments a pose CHANGED, so an update that restates the same sequence, parity and position
        // is collapsed and no keyframe exists at 660 — which is right, and which the first draft of
        // this test mistook for a failure.
        Last(track).ShouldBe(
            Started(track, at: 0),
            "nothing restarted, so the clock is the one it already had");
    }

    [Test]
    public void Build_APropReplayingTheSameSequence_StillRestarts()
    {
        // **The reason the counter exists at all, and why the sequence NUMBER is not enough.** A
        // cabinet used twice plays `open` twice; the sequence is identical both times and only the
        // parity says it began again. `m_nNewSequenceParity = ( m_nNewSequenceParity + 1 ) &
        // EF_PARITY_MASK` — c_baseanimating.cpp:5574.
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            (Tick: 0, Sequence: 1, Parity: 0),
            (Tick: 660, Sequence: 1, Parity: 1)));

        ScenePropTrack track = Single(timeline);

        Started(track, at: 660).ShouldBeGreaterThan(
            Started(track, at: 0),
            "the same sequence played again is a new animation, which is what the counter is for");
    }

    [Test]
    public void Build_AClientAnimatedPropWhoseFrameResetToggles_RestartsItsClock()
    {
        // **The signal that actually moves `cp_fulgur`'s cabinets, and the one a parity-only fix
        // missed.** They send `m_bClientSideAnimation` 1 and no server cycle whatsoever, and
        // `C_BaseAnimating::OnDataChanged` reads the frame reset ONLY in that mode
        // (`c_baseanimating.cpp:5021`):
        //
        //     if ( m_bClientSideAnimation )
        //         if ( m_bClientSideFrameReset != m_bLastClientSideFrameReset )
        //             ResetClientsideFrame();
        //
        // The parity is held CONSTANT here so the toggle is the only thing that moved — otherwise
        // this test passes on the mechanism the previous one already covers.
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            clientSideAnimation: true,
            (Tick: 0, Sequence: 1, Parity: 4, FrameReset: 0),
            (Tick: 660, Sequence: 1, Parity: 4, FrameReset: 0)));

        ScenePropTrack track = Single(timeline);

        // Parity and sequence are both held still; only the toggle could restart anything, and it
        // has not moved either.
        Last(track).ShouldBe(
            Started(track, at: 0),
            "the toggle did not flip, so nothing restarted");

        // And now one where it does flip, with the parity again unchanged between them.
        DemoTimeline flipped = DemoTimeline.Build(SyntheticProp.Demo(
            clientSideAnimation: true,
            (Tick: 0, Sequence: 1, Parity: 4, FrameReset: 0),
            (Tick: 660, Sequence: 1, Parity: 4, FrameReset: 1)));

        Started(Single(flipped), at: 660).ShouldBeGreaterThan(
            0d,
            "the frame-reset toggle flipped, which is a client-side animation starting over");
    }

    [Test]
    public void Build_AServerAnimatedPropWhoseFrameResetToggles_DoesNotRestart()
    {
        // **The guard Valve puts around the toggle, and the control a first version lacked.**
        // `c_baseanimating.cpp:5021` reads `m_bClientSideFrameReset` ONLY inside
        // `if ( m_bClientSideAnimation )`. A server-animated entity that toggles the field must not
        // restart on it — its signal is the parity.
        //
        // Found by auditing every `EntityState` accessor for a production caller:
        // `ClientSideAnimation` had none, which is this project's recurring failure exactly —
        // a field decoded and never consumed.
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            clientSideAnimation: false,
            (Tick: 0, Sequence: 1, Parity: 4, FrameReset: 0),
            (Tick: 660, Sequence: 1, Parity: 4, FrameReset: 1)));

        ScenePropTrack track = Single(timeline);

        Last(track).ShouldBe(
            Started(track, at: 0),
            "the toggle means nothing to a server-animated entity, so nothing restarted");
    }

    /// <summary>The animation clock as the track's final keyframe is drawn.</summary>
    /// <remarks>
    /// Drawn, not stored (B876 review 6, R10): a client-side frame reset is the drawing clock's, put on the pose where its
    /// start is, so the keyframe the build stores no longer carries it.
    /// </remarks>
    private static double Last(ScenePropTrack track) =>
        track.Held(track.Keyframes[^1].Tick)!.Value.AnimationStartSeconds;

    private static ScenePropTrack Single(DemoTimeline timeline)
    {
        foreach (ScenePropTrack track in timeline.Props)
        {
            if (track.EntityIndex == Prop)
            {
                return track;
            }
        }

        throw new System.InvalidOperationException("the fixture produced no prop track");
    }

    /// <summary>When the animation showing at that tick was stamped as having begun, as drawn there.</summary>
    private static double Started(ScenePropTrack track, int at) =>
        track.Held(at)?.AnimationStartSeconds ?? throw new System.InvalidOperationException($"nothing drawn at tick {at}");
}
