using System.Collections.Generic;
using System.Numerics;
using System.Threading;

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

    private static List<ModelInstance> Draw(EntityModelSet models, int tick)
    {
        List<SceneProp> drawn = [Corpse()];
        List<ModelInstance> instances = [];
        models.Add(drawn, Frames);
        models.CurrentTick = tick;
        models.Occupy(drawn);
        models.Instances(drawn, instances, seconds: tick * (double)models.IntervalPerTick);

        return instances;
    }

    [Test]
    public void Instances_ACorpseInItsDeathAnimation_IsARagdollOnlyOnceItEnds()
    {
        EntityModelSet models = new() { Geometry = Frames };

        Draw(models, Death);
        Draw(models, Limp - 1);
        models.Corpses.Count.ShouldBe(0, "it is animated still");

        Draw(models, Limp);
        models.Corpses.Count.ShouldBe(1);
        models.Corpses.Born[9].ShouldBe(Limp);

        // The blow of 90000 and the velocity of 900 up were zeroed when the animation was chosen (:847-848), so it only falls.
        Draw(models, Limp + 10);
        models.Corpses.Roots[9].Z.ShouldBeInRange(-20f, -1f);
    }

    /// <remarks>D270: a rewind into the animation draws the animation again, and nothing of the ragdoll it had become.</remarks>
    [Test]
    public void Instances_ARewindIntoTheDeathAnimation_GivesTheBodyBackToIt()
    {
        EntityModelSet models = new() { Geometry = Frames };

        Draw(models, Limp + 10);
        models.Corpses.Roots.ShouldContainKey(9, "the control: it had become a ragdoll");

        float[] limp = [.. Draw(models, Limp + 40)[0].Bones![0]];
        float[] rewound = [.. Draw(models, Limp - 10)[0].Bones![0]];
        models.Corpses.Count.ShouldBe(0);
        models.Corpses.Roots.ShouldNotContainKey(9);

        rewound.ShouldBe(Draw(new EntityModelSet { Geometry = Frames }, Limp - 10)[0].Bones![0], "the bones playing to here gives");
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

    /// <remarks>The background pass keeps a body under its death, and has nothing for it until it is a ragdoll.</remarks>
    [Test]
    public void Run_ACorpseWithADeathAnimation_IsRecordedFromItsEndAndShownFromTheRecord()
    {
        CorpseRecord record = new([new RecordedCorpse(Corpse(), Limp + 66)]);
        record.Run(Frames, null, new Tf2DemoSalvage.Animation.Animating.VphysicsSurfaceProps([]), 1f / 66f, CancellationToken.None);

        record.TryGet(9, Death, Limp - 1, out _).ShouldBeFalse();
        record.TryGet(9, Death, Limp + 10, out (Vector3 Position, Quaternion Orientation)[]? state).ShouldBeTrue();

        EntityModelSet models = new() { Geometry = Frames };
        models.Corpses.Record = record;
        Draw(models, Limp + 10);

        models.Corpses.Steps.ShouldBe(0, "read from the record");
        models.Corpses.Roots[9].ShouldBe(state![0].Position);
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
