using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CSequenceTransitioner` (`sequence_Transitioner.cpp:17-103`) as `MaintainSequenceTransitions` runs it.</summary>
public sealed class SequenceTransitionerConformanceTests
{
    /// <summary>Every sequence fades in over 0.2 s and out over 0.3 s; sequence 9 snaps.</summary>
    private static SequenceFade Fades(int model, int sequence) => new(0.2f + model, 0.3f, sequence == 9);

    private static SequenceSetup At(int sequence, double seconds, float cycle = 0.5f, int parity = 0, float rate = 1f) =>
        new(sequence, cycle, seconds, parity, rate);

    private static (SequenceTransitioner Transitioner, SequenceTransition Happened) Entered(
        int sequence, int parity = 0, bool noInterpolation = false)
    {
        SequenceTransitioner transitioner = new();
        transitioner.Maintain(At(1, 1d, cycle: 0.25f, rate: 2f), noInterpolation: false, 0, Fades).ShouldBe(SequenceTransition.None);
        return (transitioner, transitioner.Maintain(At(sequence, 1.1d, parity: parity), noInterpolation, 0, Fades));
    }

    /// <remarks>
    /// `MIN( prevseqdesc.fadeouttime, seqdesc.fadeintime )` is 0.2, and everything else about the entry is what
    /// `UpdateCurrent` last stored: its cycle, time and rate, not this setup's.
    /// </remarks>
    [Test]
    public void Maintain_ASequenceChange_PushesTheOldAsItsLastSetupLeftIt()
    {
        (SequenceTransitioner transitioner, SequenceTransition happened) = Entered(2);

        happened.ShouldBe(SequenceTransition.Faded);
        transitioner.Fading.ShouldBe([new FadingSequence(1, 0.25f, 1d, 0.2f, 2f)]);
    }

    /// <summary>`bForceNewSequence`: the same number under a new parity is a new sequence.</summary>
    [TestCase(0, SequenceTransition.None)]
    [TestCase(1, SequenceTransition.Faded)]
    public void Maintain_TheSameSequence_FadesOnlyWhenItsParityMoved(int parity, SequenceTransition expected) =>
        Entered(1, parity).Happened.ShouldBe(expected);

    /// <summary>`(seqdesc.flags &amp; STUDIO_SNAP) || !bInterpolate` empties the queue, what was fading included.</summary>
    [TestCase(9, false, SequenceTransition.Snapped)]
    [TestCase(3, true, SequenceTransition.Jumped)]
    public void Maintain_ASnapOrANoInterpolationFrame_EmptiesTheQueue(int sequence, bool noInterpolation, SequenceTransition expected)
    {
        (SequenceTransitioner transitioner, _) = Entered(2);

        transitioner.Maintain(At(sequence, 1.11d), noInterpolation, 0, Fades).ShouldBe(expected);

        transitioner.Fading.ShouldBeEmpty();
    }

    /// <summary>Two changes inside one window fade together, and each leaves when its own window closes.</summary>
    [Test]
    public void Maintain_TwoChangesInsideOneWindow_KeepBothUntilEachFinishes()
    {
        (SequenceTransitioner transitioner, _) = Entered(2);

        transitioner.Maintain(At(3, 1.15d), noInterpolation: false, 0, Fades);
        transitioner.Fading.Count.ShouldBe(2);

        // Sequence 1 left at 1.0 and sequence 2 at 1.1, each with 0.2 s.
        transitioner.Maintain(At(3, 1.25d), noInterpolation: false, 0, Fades);
        transitioner.Fading.ShouldHaveSingleItem().Sequence.ShouldBe(2);
    }

    /// <summary>`OnNewModel`'s `RemoveAll()` takes the current blend too, so the next setup pushes nothing.</summary>
    [Test]
    public void Clear_BeforeAChange_LeavesNothingToFade()
    {
        (SequenceTransitioner transitioner, _) = Entered(2);

        transitioner.Clear();

        transitioner.Maintain(At(5, 1.12d), noInterpolation: false, 0, Fades).ShouldBe(SequenceTransition.None);
        transitioner.Fading.ShouldBeEmpty();
    }

    /// <remarks>
    /// **The curve, checked at the points that matter.** `GetFadeout` is `3s² − 2s³` over `s = 1 − elapsed / fade`
    /// (`animationlayer.h:84`): one half at the midpoint, where a LINEAR fade would also be, so the quarter point (0.844
    /// against 0.75) is the one that tells them apart. No window is no weight, and a clock behind the entry is clamped to
    /// one, Valve's own "maybe curtime is behind animtime".
    /// </remarks>
    [TestCase(0d, 0.2f, 1f)]
    [TestCase(0.05d, 0.2f, 0.84375f)]
    [TestCase(0.1d, 0.2f, 0.5f)]
    [TestCase(0.2d, 0.2f, 0f)]
    [TestCase(0.1d, 0f, 0f)]
    [TestCase(-1d, 0.2f, 1f)]
    public void Fadeout_AcrossItsWindow_FollowsValvesSpline(double elapsed, float window, float expected) =>
        FadingSequence.Fadeout(elapsed, window).ShouldBe(expected, 0.001d);
}
