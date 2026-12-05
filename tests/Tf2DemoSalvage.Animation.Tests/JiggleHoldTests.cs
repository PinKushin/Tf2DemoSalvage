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
    /// **A held build after a jump is re-seeded on its goal** (reviews 1-3, Fable and Sonnet): a paused seek's landing, or a
    /// jump with the pause in the same frame, puts the bone at another tick, where the last swing and the world-space tip
    /// would whip it on resuming. Re-seeded, the held build writes the goal itself, and the frame after resuming starts its
    /// fall from there rather than from the old tip five units off. The control is the carry below, the same move with no
    /// jump.
    /// </remarks>
    /// <param name="pausedFirst">Whether the viewer was paused before the jump (a paused seek) or by it (jump and pause).</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Build_HeldAfterAJump_ReseedsOnItsGoal(bool pausedFirst)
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

        if (pausedFirst)
        {
            bones.Build(0, 4 * Step, jiggle, goal, into, flipped: false, held: true);
        }

        bones.Build(0, 5 * Step, jiggle, moved, into, flipped: false, held: true, jumps: 1);
        into.ShouldBe(moved, "held after a jump, the bone is re-seeded on its goal");

        bones.Build(0, 6 * Step, jiggle, moved, into, flipped: false, jumps: 1);

        // A bone new on the moved goal a step before: the re-seed's state, with no whip from the old tip five units off.
        JiggleBones fresh = new();
        float[] expected = new float[12];

        fresh.Build(0, 5 * Step, jiggle, moved, expected, flipped: false);
        fresh.Build(0, 6 * Step, jiggle, moved, expected, flipped: false);

        for (int element = 0; element < 12; element++)
        {
            // 1e-3: the fresh bone's own first build takes a thousandth of a second's step the re-seed does not.
            into[element].ShouldBe(expected[element], 1e-3, $"element {element} steps from the re-seed");
        }
    }

    /// <remarks>
    /// **The pause's first build carries the swing onto its goal, wherever that sits** (review 2, Fable): the first paused
    /// frame samples a moving player un-interpolated or a tick on, so its goal is not the last played one, and taking that
    /// for a landing snapped every moving player's jiggle bones to rest the moment the viewer paused. Moved five units, the
    /// held bone is the swung one moved five units.
    /// </remarks>
    [Test]
    public void Build_PausedWhileItsGoalMoves_CarriesTheSwingOnTheNewGoal()
    {
        JiggleBones bones = new();
        StudioJiggleBone jiggle = JiggleBoneConformanceTests.Spring() with { TipMass = 100f };
        float[] goal = JiggleBoneConformanceTests.Goal();
        float[] into = new float[12];

        for (int build = 0; build < 4; build++)
        {
            bones.Build(0, build * Step, jiggle, goal, into, flipped: false);
        }

        float[] swung = (float[])into.Clone();
        float[] moved = (float[])goal.Clone();

        moved[3] += 5f;
        MathF.Abs(swung[10] - goal[10]).ShouldBeGreaterThan(1e-3f, "the control: the bone had swung off its goal");

        bones.Build(0, 4 * Step, jiggle, moved, into, flipped: false, held: true);

        for (int element = 0; element < 12; element++)
        {
            into[element].ShouldBe(swung[element] + (element == 3 ? 5f : 0f), 1e-4, $"element {element} is the swing carried");
        }
    }

    /// <remarks>
    /// **A gap past `RestartAfter` while held keeps the picture, and the restart waits for the first played build**
    /// (review 2, Sonnet): a stalled frame loop while paused (a window drag, a hitch) re-seeded a bone on screen, so the
    /// frozen picture changed. Held, the bone writes what it wrote; its clock is not taken as read across the gap, so the
    /// next played build is the engine's restart (`jigglebones.cpp`, more than half a second since the last update), which
    /// puts the tip back on the goal. Fable's restart is kept, a frame later.
    /// </remarks>
    [Test]
    public void Build_HeldAcrossAStallPastRestartAfter_WritesTheLastResultThenRestartsWhenPlayed()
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

        bones.Build(0, 4 * Step, jiggle, goal, into, flipped: false, held: true);
        float[] swung = (float[])into.Clone();

        bones.Build(0, 1f, jiggle, goal, into, flipped: false, held: true);
        into.ShouldBe(swung, "held across the stall, the picture is the one before it");

        bones.Build(0, 1f + Step, jiggle, goal, into, flipped: false);

        // The restart is a bone new on the goal at that moment.
        float[] restarted = new float[12];

        new JiggleBones().Build(0, 1f + Step, jiggle, goal, restarted, flipped: false);

        for (int element = 0; element < 12; element++)
        {
            into[element].ShouldBe(restarted[element], 1e-5, $"played again, element {element} is the engine's restart");
        }
    }

    /// <remarks>
    /// **A bone stale before the pause is re-seeded on the pause's first build** (review 3, Fable): unbuilt past
    /// `RestartAfter` while playing, its swing is seconds old, and the engine's next build would re-init it. The control
    /// is the stall above, whose bone went stale only while held and keeps its picture.
    /// </remarks>
    [Test]
    public void Build_FirstHeldAfterBeingStale_ReseedsOnItsGoal()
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

        into.ShouldBe(goal, "stale before the pause, its first held build re-seeds");
    }

    /// <remarks>
    /// **A bone held in one pause and culled while playing starts the next pause afresh** (review 4, Fable): its own flag
    /// still says held, so without the pause number its first build in the next pause took the earlier pause's swing and
    /// kept a clock half a second and more old. Stale, it re-seeds; the control is the stall test above, the same gap
    /// inside one pause.
    /// </remarks>
    [Test]
    public void Build_StaleInALaterPause_ReseedsOnItsGoal()
    {
        JiggleBones bones = new();
        StudioJiggleBone jiggle = JiggleBoneConformanceTests.Spring() with { TipMass = 100f };
        float[] goal = JiggleBoneConformanceTests.Goal();
        float[] into = new float[12];

        for (int build = 0; build < 4; build++)
        {
            bones.Build(0, build * Step, jiggle, goal, into, flipped: false);
        }

        bones.Build(0, 4 * Step, jiggle, goal, into, flipped: false, held: true, pause: 1);
        MathF.Abs(into[10] - goal[10]).ShouldBeGreaterThan(1e-3f, "the control: held, the swing is carried");

        bones.Build(0, 1f, jiggle, goal, into, flipped: false, held: true, pause: 2);

        into.ShouldBe(goal, "stale in a later pause, the bone re-seeds");
    }

    /// <remarks>
    /// **A played build keeps the jump count**, so a pause after playing on past a jump carries the swing rather than
    /// re-seeding (review 4, Sonnet).
    /// </remarks>
    [Test]
    public void Build_HeldAfterPlayingPastAJump_CarriesTheSwing()
    {
        JiggleBones bones = new();
        StudioJiggleBone jiggle = JiggleBoneConformanceTests.Spring() with { TipMass = 100f };
        float[] goal = JiggleBoneConformanceTests.Goal();
        float[] into = new float[12];

        for (int build = 0; build < 4; build++)
        {
            bones.Build(0, build * Step, jiggle, goal, into, flipped: false, jumps: 2);
        }

        float[] swung = (float[])into.Clone();

        MathF.Abs(swung[10] - goal[10]).ShouldBeGreaterThan(1e-3f, "the control: the bone had swung off its goal");

        bones.Build(0, 4 * Step, jiggle, goal, into, flipped: false, held: true, jumps: 2);

        for (int element = 0; element < 12; element++)
        {
            into[element].ShouldBe(swung[element], 1e-5, $"element {element} is the swing carried");
        }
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

        // The jumps reach the spring through the pose too (review 3): held after one, it re-seeds off the held swing.
        pose.JiggleJumps = 1;
        pose.RealTime = 21 * Step;
        pose.Build(boneMask: ~0, currentTime: 5d, into, new BoneBitList(1));

        into.Bone(0).ToArray().ShouldNotBe(first, "held after a jump, the bone is re-seeded");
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
