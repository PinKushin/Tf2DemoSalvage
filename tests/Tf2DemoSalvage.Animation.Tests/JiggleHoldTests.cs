using System;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Animation.Tests;

/// <summary>A held jiggle bone does not integrate: the viewer's own pause freezes it (D279, above Valve; B912).</summary>
/// <remarks>
/// TF2 steps its springs on `gpGlobals->realtime` through a pause (<c>c_baseanimating.cpp:1586</c>), so they settle while
/// the demo stands; the owner's rule is that nothing drawn moves while the viewer is paused. Held, a bone keeps the swing it
/// had relative to its goal, and the clock it would have stepped is taken as read, so playing again steps one frame.
/// </remarks>
public sealed class JiggleHoldTests
{
    private const float Step = 0.01f;

    /// <remarks>The control is the same bone not held from the fourth build on, whose tip keeps falling.</remarks>
    [Test]
    public void Build_HeldWhileTheClockRuns_WritesTheLastMatrixEveryTime()
    {
        float[] last = Falling(builds: 4);
        (float[] heldFirst, float[] heldLast) = Held(4, 10);
        float[] running = Falling(builds: 14);

        running[10].ShouldBeLessThan(last[10] - 1e-3f, "the control: unheld, the tip keeps falling");

        for (int element = 0; element < 12; element++)
        {
            heldFirst[element].ShouldBe(last[element], 1e-5, $"held, element {element} stays where the last step left it");
            heldLast[element].ShouldBe(heldFirst[element], $"held, element {element} is identical on every build");
        }
    }

    /// <remarks>
    /// **A goal moved while held is a paused seek's landing, and the bone is re-seeded on it** (review, Fable and Sonnet): the
    /// last swing and the world-space tip belong to another tick, and playing on from them whipped the bone. Re-seeded, the
    /// held build writes the moved goal itself, and the frame after resuming starts its fall from there, a step's worth
    /// from the goal rather than from the old tip five units off. The control is the unmoved hold above, which keeps the swing.
    /// </remarks>
    [Test]
    public void Build_HeldWithItsGoalMoved_ReseedsOnTheNewGoal()
    {
        JiggleBones bones = new();
        StudioJiggleBone jiggle = JiggleBoneConformanceTests.Spring() with { TipMass = 100f };
        float[] goal = JiggleBoneConformanceTests.Goal();
        float[] into = new float[12];

        for (int build = 0; build < 4; build++)
        {
            bones.Build(0, build * Step, jiggle, goal, into, flipped: false);
        }

        MathF.Abs(into[10] - goal[10]).ShouldBeGreaterThan(1e-3f, "the control: the bone had swung off its goal");
        float[] moved = (float[])goal.Clone();
        moved[3] += 5f;

        bones.Build(0, 4 * Step, jiggle, moved, into, flipped: false, held: true);
        into.ShouldBe(moved, "held on a moved goal, the bone is re-seeded on it");

        bones.Build(0, 5 * Step, jiggle, moved, into, flipped: false);
        into[3].ShouldBe(moved[3], 1e-3, "the base stays on the new goal: no whip from the old tip");
    }

    /// <remarks>
    /// **A bone stale past `RestartAfter` and first built again while paused is re-seeded**, as the engine's next build would
    /// (review, Fable): taking the clock as read would otherwise skip the restart and resume from a tip seconds old.
    /// </remarks>
    [Test]
    public void Build_HeldAfterNotBeingBuiltForASecond_ReseedsOnItsGoal()
    {
        JiggleBones bones = new();
        StudioJiggleBone jiggle = JiggleBoneConformanceTests.Spring() with { TipMass = 100f };
        float[] goal = JiggleBoneConformanceTests.Goal();
        float[] into = new float[12];

        for (int build = 0; build < 4; build++)
        {
            bones.Build(0, build * Step, jiggle, goal, into, flipped: false);
        }

        MathF.Abs(into[10] - goal[10]).ShouldBeGreaterThan(1e-3f, "the control: the bone had swung off its goal");

        bones.Build(0, 1f, jiggle, goal, into, flipped: false, held: true);

        into.ShouldBe(goal, "stale past RestartAfter, the held build re-seeds");
    }

    /// <summary>Playing again after a hold, built every frame, steps one frame, not the time held: the hold takes the clock as read.</summary>
    [Test]
    public void Build_UnheldAfterALongHold_StepsOneFrame()
    {
        JiggleBones bones = new();
        StudioJiggleBone jiggle = JiggleBoneConformanceTests.Spring() with { TipMass = 100f };
        float[] goal = JiggleBoneConformanceTests.Goal();
        float[] into = new float[12];

        for (int build = 0; build < 4; build++)
        {
            bones.Build(0, build * Step, jiggle, goal, into, flipped: false);
        }

        float[] before = (float[])into.Clone();

        // Two seconds paused, built every frame as the viewer re-poses each one.
        for (int build = 4; build <= 200; build++)
        {
            bones.Build(0, build * Step, jiggle, goal, into, flipped: false, held: true);
        }

        bones.Build(0, 201 * Step, jiggle, goal, into, flipped: false);

        // A restart (more than half a second since the last step) would put the tip back on the goal: Z exactly 0.
        into[10].ShouldBeLessThan(before[10], "one more step of the fall, not a re-seed onto the goal");
    }

    /// <summary>The flag reaches the spring through the pose: twenty held builds with real time running pose one matrix.</summary>
    [Test]
    public void Build_APoseHoldingItsJiggle_PosesTheSameBoneAsRealTimeRuns()
    {
        SkeletonPose pose = new(JiggleClockConformanceTests.Bones(), (_, _, _) => []) { JiggleSource = JiggleClockConformanceTests.Model() };
        BoneAccessor into = new(1);

        for (int frame = 0; frame <= 5; frame++)
        {
            pose.RealTime = frame * Step;
            pose.Build(boneMask: ~0, currentTime: 5d, into, new BoneBitList(1));
        }

        pose.HoldsJiggle = true;
        pose.RealTime = 6 * Step;
        pose.Build(boneMask: ~0, currentTime: 5d, into, new BoneBitList(1));
        float[] first = [.. into.Bone(0)];

        for (int frame = 7; frame <= 20; frame++)
        {
            pose.RealTime = frame * Step;
            pose.Build(boneMask: ~0, currentTime: 5d, into, new BoneBitList(1));
        }

        into.Bone(0).ToArray().ShouldBe(first, "held, the spring did not move as real time ran");
    }

    /// <summary>The bone after unheld builds a step apart.</summary>
    private static float[] Falling(int builds) => Held(builds, 0).Last;

    /// <summary>Unheld builds, then held ones with the clock still running; the first and last held outputs.</summary>
    private static (float[] First, float[] Last) Held(int unheld, int heldBuilds)
    {
        JiggleBones bones = new();
        StudioJiggleBone jiggle = JiggleBoneConformanceTests.Spring() with { TipMass = 100f };
        float[] goal = JiggleBoneConformanceTests.Goal();
        float[] into = new float[12];
        float[]? first = null;

        for (int build = 0; build < unheld + heldBuilds; build++)
        {
            bool held = build >= unheld;

            bones.Build(0, build * Step, jiggle, goal, into, flipped: false, held: held);

            if (held)
            {
                first ??= (float[])into.Clone();
            }
        }

        return (first ?? [], into);
    }
}
