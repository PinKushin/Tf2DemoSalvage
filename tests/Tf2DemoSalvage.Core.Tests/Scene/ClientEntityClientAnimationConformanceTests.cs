using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_BaseAnimating::UpdateClientSideAnimations` (`c_baseanimating.cpp:6368-6381`), which `OnRenderStart` runs after
/// `InterpolateServerEntities` and before `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2156`, `:2189`, `:2194`): each
/// entity on `g_ClientSideAnimationList` whose flags hold `FCLIENTANIM_SEQUENCE_CYCLE` and whose sequence is not −1 latches
/// its animation variables and runs `FrameAdvance( 0.0f )` (`:5134-5146`). `FrameAdvance` (`:5464-5549`): no header returns;
/// `curtime − m_flAnimTime` at or below 0.001 returns; a zero `m_flAnimTime` advances nothing; else `addcycle = interval ×
/// GetSequenceCycleRate × m_flPlaybackRate`, `m_flAnimTime = curtime`, and a cycle out of [0, 1) wraps by `−= (int)` when the
/// sequence loops and clamps to 0 or 1 when not. `C_DynamicProp::ComputeClientSideAnimationFlags` drops the flag for no
/// sequence or a zero cycle rate (`c_props.cpp:104-117`); the flags are computed at `AddToClientSideAnimationList` (`:6324`)
/// and again at `PostDataUpdate` when the sequence, a pose parameter or a controller changed (`:4721-4734`).
/// </summary>
public sealed class ClientEntityClientAnimationConformanceTests
{
    private const string Path = "models/test.mdl";
    private const int Index = 5;
    private const float CyclesPerSecond = 2f;
    private const float Created = 1f;

    /// <summary>A model whose sequence 0 runs <see cref="CyclesPerSecond"/>, 1 runs at its first pose parameter, and 2 loops.</summary>
    private static ModelFacts Facts() =>
        new([false], StaticProp: false, SequenceLoops: null)
        {
            SequenceLooping = sequence => sequence == 2,
            SequenceCycleRate = (sequence, pose) => sequence == 1 ? pose[0] : CyclesPerSecond,
        };

    private static ClientFrameClock At(float curtime) => new(curtime, 0.1f, curtime);

    /// <summary>A client-side-animated entity the wire has just created, at <see cref="Created"/>.</summary>
    private static (ClientEntityList List, ClientEntity Entity) Animated(
        int sequence = 0, float cycle = 0f, bool dynamicProp = false, float pose = 0f, ModelFacts? facts = null)
    {
        ModelFacts model = facts ?? Facts();
        ClientEntityList list = new(_ => true, path => path == Path ? model : null);
        ClientEntity entity = list.Create(Index, animating: true);
        entity.HasDynamicPropFlags = dynamicProp;
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = Path;
        entity.Sequence = sequence;
        entity.ReceivedSequence = true;
        entity.Cycle[0] = cycle;
        entity.PoseParameters[0] = pose;
        entity.ClientSideAnimation = true;
        entity.SimulationTime = Created;
        list.PostDataUpdate(entity, created: true, At(Created));
        entity.Cycle[0] = cycle;
        return (list, entity);
    }

    /// <summary>Frames at each curtime in turn.</summary>
    private static void Frames(ClientEntityList list, params float[] curtimes)
    {
        foreach (float curtime in curtimes)
        {
            list.UpdateClientSideAnimations(At(curtime), frameTime: 0f);
        }
    }

    /// <summary>The server never sends `m_flAnimTime` for a client-side entity (`baseentity.cpp:148-157`), so it is 0.</summary>
    [Test]
    public void UpdateClientSideAnimations_TheFirstFrameWithNoAnimTime_AdvancesNothingAndStamps()
    {
        (ClientEntityList list, ClientEntity entity) = Animated(cycle: 0.25f);

        Frames(list, 1.5f);

        (entity.Cycle[0], entity.AnimTime).ShouldBe((0.25f, 1.5f));
    }

    [Test]
    public void UpdateClientSideAnimations_ALaterFrame_AdvancesByIntervalTimesCycleRateTimesPlaybackRate()
    {
        (ClientEntityList list, ClientEntity entity) = Animated(cycle: 0.25f);
        entity.PlaybackRate = 0.5f;

        Frames(list, 1.5f, 1.7f);

        entity.Cycle[0].ShouldBe(0.25f + (0.2f * CyclesPerSecond * 0.5f), 0.00001f);
        entity.AnimTime.ShouldBe(1.7f);
    }

    /// <summary>`if (flInterval &lt;= 0.001f) return 0.0f;` before the stamp (`:5480-5485`).</summary>
    [Test]
    public void UpdateClientSideAnimations_AFrameAMillisecondOrLessLater_NeitherAdvancesNorStamps()
    {
        (ClientEntityList list, ClientEntity entity) = Animated(cycle: 0.25f);

        Frames(list, 1.5f, 1.5005f);

        (entity.Cycle[0], entity.AnimTime).ShouldBe((0.25f, 1.5f));
    }

    [TestCase(2, 0.1f)]
    [TestCase(0, 1f)]
    public void UpdateClientSideAnimations_PastTheEnd_WrapsALoopAndClampsTheRest(int sequence, float expected)
    {
        (ClientEntityList list, ClientEntity entity) = Animated(sequence, cycle: 0.9f);

        Frames(list, 1.5f, 1.6f);

        entity.Cycle[0].ShouldBe(expected, 0.00001f);
    }

    [Test]
    public void UpdateClientSideAnimations_AServerAnimatedEntity_IsNotAdvanced()
    {
        (ClientEntityList list, ClientEntity entity) = Animated(cycle: 0.25f);
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.ClientSideAnimation = false;
        list.PostDataUpdate(entity, created: false, At(1.2f));

        Frames(list, 1.5f, 1.7f);

        entity.AnimTime.ShouldBe(0f);
    }

    [Test]
    public void UpdateClientSideAnimations_NoSequence_IsNotAdvanced()
    {
        (ClientEntityList list, ClientEntity entity) = Animated(sequence: -1);

        Frames(list, 1.5f);

        entity.AnimTime.ShouldBe(0f);
    }

    /// <summary>A plain `C_BaseAnimating` always holds the flag (`:5129-5132`); a `C_DynamicProp` drops it at zero rate.</summary>
    [TestCase(false, 1.5f)]
    [TestCase(true, 0f)]
    public void UpdateClientSideAnimations_AZeroCycleRate_SkipsOnlyADynamicProp(bool dynamicProp, float expectedAnimTime)
    {
        (ClientEntityList list, ClientEntity entity) = Animated(sequence: 1, dynamicProp: dynamicProp, pose: 0f);

        Frames(list, 1.5f);

        entity.AnimTime.ShouldBe(expectedAnimTime);
    }

    /// <summary>A changed pose parameter recomputes the flags at `PostDataUpdate` (`:4721-4734`).</summary>
    [Test]
    public void UpdateClientSideAnimations_ADynamicPropWhosePoseGivesItARate_IsAdvancedFromThen()
    {
        (ClientEntityList list, ClientEntity entity) = Animated(sequence: 1, dynamicProp: true, pose: 0f);
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.PoseParameters[0] = 1f;
        list.PostDataUpdate(entity, created: false, At(1.2f));

        Frames(list, 1.5f);

        entity.AnimTime.ShouldBe(1.5f);
    }

    /// <summary>No studio header: `FrameAdvance` returns first (`:5466-5468`), so nothing is stamped.</summary>
    [Test]
    public void UpdateClientSideAnimations_NoHeader_StampsNothing()
    {
        ClientEntityList list = new(_ => true, _ => null);
        ClientEntity entity = list.Create(Index, animating: true);
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = Path;
        entity.ClientSideAnimation = true;
        list.PostDataUpdate(entity, created: true, At(Created));

        Frames(list, 1.5f);

        entity.AnimTime.ShouldBe(0f);
    }

    /// <summary>The latch comes before the advance (`:5141-5143`), so the head entry holds the cycle before this frame's add.</summary>
    [Test]
    public void UpdateClientSideAnimations_EachFrame_LatchesTheCycleBeforeAdvancingIt()
    {
        (ClientEntityList list, ClientEntity entity) = Animated(cycle: 0.25f);

        Frames(list, 1.5f, 1.7f);

        InterpolatedVar cycle = entity.WatcherOf(entity.Cycle)!;
        (cycle.ChangeTimeAt(0), cycle.ValuesAt(0)[0]).ShouldBe((1.5f, 0.25f));
        entity.Cycle[0].ShouldBe(0.65f, 0.00001f);
    }

    /// <summary>
    /// `C_BaseAnimating::OnDataChanged`: a client-side entity whose `m_bClientSideFrameReset` differs from the value
    /// `OnPreDataChanged` kept runs `ResetClientsideFrame`, `SetCycle( 0 )` (`c_baseanimating.cpp:4760`, `:5022-5029`,
    /// `c_baseanimating.h:348`).
    /// </summary>
    [TestCase(true, true, 0f)]
    [TestCase(false, true, 0.25f)]
    [TestCase(true, false, 0.25f)]
    public void ProcessOnDataChangedEvents_AFrameResetThatFlipped_ZeroesAClientSideCycle(bool flipped, bool clientSide, float expected)
    {
        (ClientEntityList list, ClientEntity entity) = Animated(cycle: 0.25f);
        list.ProcessOnDataChangedEvents(Created);

        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.ClientSideFrameReset = flipped;
        entity.ClientSideAnimation = clientSide;
        entity.Cycle[0] = 0.25f;
        list.PostDataUpdate(entity, created: false, At(1.2f));
        list.ProcessOnDataChangedEvents(1.2f);

        entity.Cycle[0].ShouldBe(expected);
    }

    /// <summary>What the renderer draws: the entity's sequence, cycle, pose parameters, controllers and rate, at the pose's counts.</summary>
    [Test]
    public void Placed_AnAnimatingEntity_CarriesItsAnimation()
    {
        (ClientEntityList list, ClientEntity entity) = Animated(cycle: 0.25f, pose: 0.75f);
        entity.EncodedControllers[0] = 0.5f;
        entity.PlaybackRate = 2f;
        Frames(list, 1.5f, 1.6f);

        ScenePose placed = entity.Placed(new ScenePose { Sequence = 9, PoseParameters = [0f], BoneControllers = [0f] });

        (placed.Sequence, placed.Cycle, placed.PlaybackRate).ShouldBe((0, entity.Cycle[0], 2f));
        placed.PoseParameters.ShouldBe([0.75f]);
        placed.BoneControllers.ShouldBe([0.5f]);
    }

    /// <summary>
    /// The latch takes `m_flAnimTime` for its change time (`c_baseentity.cpp:2813-2816`): 0 before the first stamp, then the
    /// frame before's curtime.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_ASecondFrame_LatchesAtTheFirstFramesStamp()
    {
        (ClientEntityList list, ClientEntity entity) = Animated();
        entity.PoseParameters[0] = 0.75f;
        Frames(list, 1.5f);
        entity.PoseParameters[0] = 0.5f;

        Frames(list, 1.7f);

        InterpolatedVar poses = entity.WatcherOf(entity.PoseParameters)!;
        (poses.ChangeTimeAt(0), poses.ValuesAt(0)[0]).ShouldBe((1.5f, 0.5f));
    }
}
