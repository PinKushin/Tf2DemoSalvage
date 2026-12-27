using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A corpse that plays a death animation, and is a ragdoll only once it is over (B978).</summary>
/// <remarks>
/// <code>
/// if ( cl_ragdoll_physics_enable.GetBool() &amp;&amp; !m_bDeathAnim ) … InitAsClientRagdoll        c_tf_player.cpp:882-921
/// if ( !m_bRagdollOn &amp;&amp; IsSequenceFinished() &amp;&amp; m_bDeathAnim )                     C_TFRagdoll::FrameAdvance, :1035-1058
/// {
///     GetRagdollInitBoneArrays( … ); InitAsClientRagdoll( … );
///     SetAbsVelocity( Vector( 0,0,0 ) );
///     m_bRagdollOn = true;
///     StartFadeOut( cl_ragdoll_fade_time.GetFloat() );
/// }
/// </code>
/// **Synthetic** (D38): one body on one bone, and a death animation of one second, 66 ticks.
/// </remarks>
public sealed class CorpseDeathAnimationTests
{
    private const int Death = 66;

    private const int Limp = Death + 66;

    private static SceneProp Corpse() => CorpseFixture.Corpse() with
    {
        FirstTick = Death,
        DeathSequence = RagdollDeath.HeadshotSequence,
        Force = (0f, 0f, 90000f),
        RagdollVelocity = (0f, 0f, 900f),
    };

    private static PropModels.ModelFrames Frames(string path)
    {
        PropModels.ModelFrames frames = CorpseFixture.Frames();
        PropModels.SkinnedModel skinned = frames.Skinned!;
        (int group, IReadOnlyList<StudioSequence> sequences) = skinned.Groups[0];
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups =
            [(group, [.. sequences, sequences[0] with { Label = RagdollDeath.HeadshotSequence, Activity = string.Empty }])];

        return frames with
        {
            Skinned = skinned with
            {
                Models = [AnimatedStudioBytes.OneSecondLoop()],
                Groups = groups,
                Sequences = StudioSequenceTable.Merge(groups),
            },
        };
    }

    [Test]
    public void Show_ACorpseInItsDeathAnimation_IsARagdollOnlyOnceItEnds()
    {
        CorpseStage stage = new(Frames, Corpse());

        stage.Show(Limp - 1);
        stage.HeldUnits.ShouldBe(0, "it is animated still");
        stage.Body.Ragdoll.ShouldBeNull();

        stage.Show(Limp);
        stage.HeldUnits.ShouldBeGreaterThan(0);
        stage.Body.Born.ShouldBe(Limp);

        // The blow of 90000 and the velocity of 900 up were zeroed when the animation was chosen (:847-848), so it only falls.
        stage.Show(Limp + 10);
        stage.Models.Corpses.Roots[9].Z.ShouldBeInRange(-20f, -1f);
    }

    /// <summary>
    /// A stranger's model whose death runs at a rate of 0, or at none that is a number, never passes an end of its cycle and stays animated
    /// (`GetSequenceCycleRate`, `c_baseanimating.cpp:5258-5267`). *Not the engine's:* so does one that runs backward, as `StudioAnimation.CyclesPerSecond`
    /// reads every rate below 0 as 0. TF2's would pass the first end as it starts, and be limp (`FrameAdvance`, `:5533-5544`).
    /// </summary>
    [TestCase(0f)]
    [TestCase(float.NaN)]
    [TestCase(-30f)]
    public void Show_ADeathAtARateThatIsNoRate_StaysAnimated(float framesASecond)
    {
        byte[] file = AnimatedStudioBytes.OneSecondLoop();
        const int FirstAnimation = 256, Rate = 8;
        System.BitConverter.ToSingle(file, FirstAnimation + Rate).ShouldBeGreaterThan(0f, "the control: its rate is there");
        System.BitConverter.TryWriteBytes(System.MemoryExtensions.AsSpan(file, FirstAnimation + Rate), framesASecond);
        CorpseStage stage = new(path => Frames(path) is { Skinned: { } skinned } frames ? frames with { Skinned = skinned with { Models = [file] } } : null, Corpse());

        stage.Show(Limp + 200);

        stage.Body.Ragdoll.ShouldBeNull();
        stage.HeldUnits.ShouldBe(0);
    }

    /// <remarks>D270: a rewind into the animation draws the animation again, and nothing of the ragdoll it had become.</remarks>
    [Test]
    public void Show_ARewindIntoTheDeathAnimation_GivesTheBodyBackToIt()
    {
        CorpseStage stage = new(Frames, Corpse());

        stage.Show(Limp + 10);
        stage.Models.Corpses.Roots.ShouldContainKey(9, "the control: it had become a ragdoll");

        float[] limp = [.. stage.Show(Limp + 40)[0].Bones![0]];
        float[] rewound = [.. stage.Show(Limp - 10)[0].Bones![0]];
        stage.Models.Corpses.Roots.ShouldNotContainKey(9);

        rewound.ShouldBe(new CorpseStage(Frames, Corpse()).Show(Limp - 10)[0].Bones![0], "the bones playing to here gives");
        rewound.ShouldNotBe(limp, "the control: the ragdoll's were elsewhere");
    }

    /// <summary>The first `net_Tick` at 100 and a slam of 25 ticks back at a tick after it.</summary>
    private static ClientClock SlammedBackAt(int tick)
    {
        ClientClock clock = new();
        clock.Note(100, 1100);
        clock.Note(tick, 1000 + tick - 25);

        return clock;
    }

    /// <remarks>
    /// **A slam back holds the animation and does not turn it back** (`FrameAdvance` returns without restamping while curtime is behind
    /// its stamp, `c_baseanimating.cpp:5480-5485`): slammed 25 back at age 20, it stands at 20 until curtime passes it and ends 25 ticks
    /// late. **And a corpse gone limp stays limp**: a slam after the end leaves the end where it was.
    /// </remarks>
    [TestCase(120, 130d, null)]
    [TestCase(120, 190d, null)]
    [TestCase(120, 191d, 191)]
    [TestCase(170, 171d, 166)]
    public void EndsAt_AcrossASlamBack_CountsFromTheHighestTheClockReached(int slam, double tick, int? ends) =>
        RagdollDeath.EndsAt(100, 1f, 1f / 66f, SlammedBackAt(slam), tick).ShouldBe(ends);

    [TestCase(130, 20f)]
    [TestCase(150, 25f)]
    public void Occupy_AcrossASlamBack_HoldsTheAnimationUntilTheClockPassesIt(int tick, float age)
    {
        EntityModelSet models = new() { Geometry = Frames, CurrentTick = tick };
        models.Corpses.Clock = SlammedBackAt(120);
        List<SceneProp> drawn = [Corpse() with { FirstTick = 100 }];
        models.Add(drawn, Frames);

        models.Occupy(drawn);

        drawn[0].Pose.Cycle.ShouldBe(age / 66f, 1e-4f);
    }

    [TestCase(Death, 0f)]
    [TestCase(Death + 33, 0.5f)]
    [TestCase(Limp + 100, 1f)]
    public void Occupy_ACorpseWithADeathAnimation_PlaysItAtItsOwnRate(int tick, float cycle)
    {
        EntityModelSet models = new() { Geometry = Frames, CurrentTick = tick };
        List<SceneProp> drawn = [Corpse()];
        models.Add(drawn, Frames);

        models.Occupy(drawn);

        drawn[0].Pose.Sequence.ShouldBe(1);
        drawn[0].Pose.Cycle.ShouldBe(cycle, 1e-4f);
    }

    [TestCase(65d, null)]
    [TestCase(165.5d, null)]
    [TestCase(166d, 166)]
    [TestCase(900d, 166)]
    public void EndsAt_AnAnimationOfOneSecond_IsItsFirstTickAtThatAge(double tick, int? ends) =>
        RagdollDeath.EndsAt(100, 1f, 1f / 66f, ClientClock.None, tick).ShouldBe(ends);

    /// <remarks>An animation of 65.5 ticks, asked between the two: the body is made on the tick after its end and not before it is reached.</remarks>
    [TestCase(165.7d, null)]
    [TestCase(166d, 166)]
    public void EndsAt_AnEndBetweenTwoTicks_IsTheNextWholeTickOnceReached(double tick, int? ends) =>
        RagdollDeath.EndsAt(100, 65.5f / 66f, 1f / 66f, ClientClock.None, tick).ShouldBe(ends);

    [Test]
    public void EndsAt_AnAnimationThatNeverAdvances_NeverEnds() =>
        RagdollDeath.EndsAt(100, float.PositiveInfinity, 1f / 66f, ClientClock.None, 1e9d).ShouldBeNull();
}
