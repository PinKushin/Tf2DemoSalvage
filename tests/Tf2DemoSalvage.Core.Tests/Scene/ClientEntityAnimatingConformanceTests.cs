using System;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_BaseAnimating`'s interpolation half (`c_baseanimating.cpp`): `OnNewModel` sizes the pose and controller histories to
/// the model and sets each one's loop (`:1124-1149`), writes each controller's encoded zero (`:1148`), and resets an
/// unreceived sequence (`:1170-1178`); `PostDataUpdate` puts a client-side cycle back (`:4709-4716`) and resets the cycle's
/// history on a new sequence parity unless the model is a static prop (`:4737-4749`); `Interpolate` loops the cycle as
/// its sequence does (`:4469-4473`).
/// </summary>
public sealed class ClientEntityAnimatingConformanceTests
{
    private const string Path = "models/test.mdl";

    private static readonly ClientFrameClock Start = new(1f, 0.1f, 1f);

    /// <summary>A yaw controller over −90..90 on input 0, whose encoded zero is a half.</summary>
    private static readonly ModelBoneController Yaw = new(0x0010, -90f, 90f, 0);

    private static ModelFacts Facts(bool staticProp = false, Func<int, bool>? sequenceLoops = null) =>
        new([true, false], staticProp, sequenceLoops) { BoneControllers = [Yaw] };

    private static (ClientEntityList List, ClientEntity Entity) Created(ModelFacts? facts, int sequence = 0, bool received = false)
    {
        ClientEntityList list = new(_ => true, path => path == Path ? facts : null);
        ClientEntity entity = list.Create(5, animating: true);
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = Path;
        entity.Sequence = sequence;
        entity.ReceivedSequence = received;
        entity.SimulationTime = 1f;
        list.PostDataUpdate(entity, created: true, Start);
        return (list, entity);
    }

    [Test]
    public void PostDataUpdate_ANewModel_SizesThePoseHistoryAndSetsEachLoop()
    {
        (_, ClientEntity entity) = Created(Facts());

        InterpolatedVar poses = entity.WatcherOf(entity.PoseParameters)!;
        poses.MaxCount.ShouldBe(2);
        poses.Looping.ToArray().ShouldBe([true, false]);
    }

    [Test]
    public void PostDataUpdate_ANewModel_SizesTheControllersAndWritesTheirEncodedZero()
    {
        (_, ClientEntity entity) = Created(Facts());

        InterpolatedVar controllers = entity.WatcherOf(entity.EncodedControllers)!;
        controllers.MaxCount.ShouldBe(1);
        controllers.Looping[0].ShouldBeTrue();
        entity.EncodedControllers[0].ShouldBe(0.5f);
    }

    [Test]
    public void PostDataUpdate_AModelWithNoHeader_LeavesTheTemplateCounts()
    {
        (_, ClientEntity entity) = Created(facts: null);

        entity.WatcherOf(entity.PoseParameters)!.MaxCount.ShouldBe(ClientEntity.MaxPoseParameters);
        entity.WatcherOf(entity.EncodedControllers)!.MaxCount.ShouldBe(ClientEntity.MaxBoneControllers);
        entity.EncodedControllers[0].ShouldBe(0f);
    }

    [TestCase(false, 0)]
    [TestCase(true, 7)]
    public void PostDataUpdate_ANewModel_KeepsTheSequenceOnlyWhenReceived(bool received, int expected)
    {
        (_, ClientEntity entity) = Created(Facts(), sequence: 7, received: received);

        entity.Sequence.ShouldBe(expected);
    }

    /// <remarks>
    /// **A view model keeps its number whatever was received** (`C_BaseViewModel::ShouldResetSequenceOnNewModel`,
    /// `baseviewmodel_shared.h:166`; B1070), unless its new model has not that many (`c_baseanimating.cpp:1172-1175`). A 2008 sniper's
    /// rifle was on 2 and his machete's draw is 2, so the demo sends none, and the machete stood in its reference pose across the view. The
    /// controls: any other entity, which loses it unless it was received and the model has that many, and a model whose count is not known.
    /// </remarks>
    [TestCase(true, false, 5, 2)]
    [TestCase(true, false, 2, 0)]
    [TestCase(true, false, 0, 2)]
    [TestCase(false, false, 5, 0)]
    [TestCase(false, true, 5, 2)]
    [TestCase(false, true, 2, 0)]
    public void PostDataUpdate_AViewModelsNewModelWithNoNumberSent_KeepsTheOneItHas(bool viewModel, bool received, int count, int expected)
    {
        ClientEntityList list = new(_ => true, _ => Facts() with { SequenceCount = count });
        ClientEntity entity = list.Create(5, animating: true);
        entity.AlwaysInterpolate = viewModel;
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = Path;
        entity.Sequence = 2;
        entity.ReceivedSequence = received;
        entity.SimulationTime = 1f;

        list.PostDataUpdate(entity, created: true, Start);

        entity.Sequence.ShouldBe(expected);
    }

    [TestCase(true, false, 2f)]
    [TestCase(false, false, 1f)]
    [TestCase(true, true, 1f)]
    public void PostDataUpdate_ANewSequenceParity_ResetsTheCycleHistoryUnlessAStaticProp(
        bool parityChanged, bool staticProp, float expectedChangeTime)
    {
        (ClientEntityList list, ClientEntity entity) = Created(Facts(staticProp));
        entity.MaintainSequenceTransitions();

        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.Cycle[0] = 0.5f;
        entity.NewSequenceParity += parityChanged ? 1 : 0;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(2f, 0.1f, 2f));

        InterpolatedVar cycle = entity.WatcherOf(entity.Cycle)!;
        cycle.Count.ShouldBe(3);
        cycle.ChangeTimeAt(0).ShouldBe(expectedChangeTime);
    }

    [TestCase(true, 0.3f)]
    [TestCase(false, 0.9f)]
    public void PostDataUpdate_ClientSideAnimation_PutsBackTheCycleFromBeforeTheUpdate(bool clientSide, float expected)
    {
        (ClientEntityList list, ClientEntity entity) = Created(Facts());
        entity.Cycle[0] = 0.3f;

        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.Cycle[0] = 0.9f;
        entity.ClientSideAnimation = clientSide;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(2f, 0.1f, 2f));

        entity.Cycle[0].ShouldBe(expected);
    }

    /// <summary>
    /// `PostDataUpdate` puts a client-side entity on the client-side animation list, whose `UpdateRelevantInterpolatedVars`
    /// re-adds the cycle with `EXCLUDE_AUTO_INTERPOLATE` (`c_baseanimating.cpp:4689-4692`, `:6316-6327`, `:887-897`).
    /// `AddVar` moves it to the tail, past the interpolated entries (`c_baseentity.cpp:6371-6412`), which
    /// `Interp_Interpolate` alone walks (`:861-893`): the cycle put back stays, though its history holds the update's.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void InterpolateServerEntities_ClientSideAnimation_LeavesThePutBackCycle(bool clientSide, bool expectedExcluded)
    {
        (ClientEntityList list, ClientEntity entity) = Created(Facts());
        entity.Cycle[0] = 0.3f;
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.Cycle[0] = 0.9f;
        entity.ClientSideAnimation = clientSide;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(2f, 0.1f, 2f));

        list.InterpolateServerEntities(new ClientFrameClock(2.05f, 0.1f, 2f), interpolate: true, extrapolate: false);

        int cycle = entity.Vars.FindIndex(entry => ReferenceEquals(entry.Data, entity.Cycle));
        bool putBack = BitConverter.SingleToInt32Bits(entity.Cycle[0]) == BitConverter.SingleToInt32Bits(0.3f);
        (cycle >= entity.InterpolatedEntries, putBack).ShouldBe((expectedExcluded, expectedExcluded));
    }

    /// <summary>
    /// With no studio header, `UpdateRelevantInterpolatedVars` removes the three animating variables instead
    /// (`c_baseanimating.cpp:872-884`, `:898-913`), leaving the base two.
    /// </summary>
    [Test]
    public void PostDataUpdate_ClientSideAnimationWithNoHeader_RemovesTheAnimatingVars()
    {
        (ClientEntityList list, ClientEntity entity) = Created(facts: null);
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.ClientSideAnimation = true;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(2f, 0.1f, 2f));

        (entity.Vars.Count, entity.InterpolatedEntries).ShouldBe((2, 2));
        entity.Vars.ShouldAllBe(entry => entry.Data == entity.Origin || entry.Data == entity.Angles);
    }

    [TestCase(3, true)]
    [TestCase(4, false)]
    public void InterpolateServerEntities_AnAnimatingEntity_LoopsTheCycleAsItsSequence(int sequence, bool expected)
    {
        (ClientEntityList list, ClientEntity entity) = Created(Facts(sequenceLoops: s => s == 3), sequence, received: true);

        list.InterpolateServerEntities(new ClientFrameClock(1.05f, 0.1f, 1f), interpolate: true, extrapolate: false);

        entity.WatcherOf(entity.Cycle)!.Looping[0].ShouldBe(expected);
    }
}
