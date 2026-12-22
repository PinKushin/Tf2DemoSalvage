using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_BaseAnimating::StandardBlendingRules` on a sequence the model lacks (`c_baseanimating.cpp:1967-1970`), on the host
/// (D283 group G):
///
/// <code>
///   if (GetSequence() >= hdr->GetNumSeq() || GetSequence() == -1 )
///       SetSequence( 0 );
/// </code>
///
/// `SetSequence` to a different number runs `ClientSideAnimationChanged` on a client-side animated entity (`:5304-5313`).
/// The barrel half is <see cref="MinigunBarrelConformanceTests"/>'.
/// </summary>
public sealed class StandardBlendingRulesConformanceTests
{
    /// <summary>
    /// The entity's own sequence becomes 0 and stays there. The controls: a sequence the model has, an entity nobody draws,
    /// and one whose model has not said how many sequences it has keep theirs; a view model, which has no render handle, is
    /// reset too.
    /// </summary>
    [TestCase(2, 2, true, false, 0)]
    [TestCase(-1, 2, true, false, 0)]
    [TestCase(1, 2, true, false, 1)]
    [TestCase(2, 2, false, false, 2)]
    [TestCase(2, 0, true, false, 2)]
    [TestCase(2, 2, false, true, 0)]
    public void StandardBlendingRules_ASequenceTheModelLacks_BecomesZeroWhereItIsDrawn(int sequence, int count, bool drawn, bool viewModel, int after)
    {
        ClientEntityList list = new(_ => false);
        ClientEntity entity = list.Create(5, animating: true);
        entity.AlwaysInterpolate = viewModel;
        entity.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceCount = count };
        entity.HasRenderHandle = drawn;
        entity.Sequence = sequence;

        list.StandardBlendingRules(0.015f);

        entity.Sequence.ShouldBe(after);
    }

    /// <summary>A played demo's prop on sequence 1 is at 0 at the end of the frame, and the control, on a model with two, at 1.</summary>
    [TestCase(1, 0)]
    [TestCase(2, 1)]
    public void RunFrame_APropSentASequenceItsModelLacks_LeavesItOnZero(int count, int after)
    {
        ModelFacts facts = new([], StaticProp: false, SequenceLoops: null) { SequenceCount = count };

        using DemoHost host = SyntheticEffects.Played(
            SyntheticProp.Demo(clientSideAnimation: false, (1, 1, 0, 0), (2, 1, 0, 0), (3, 1, 0, 0)),
            list: () => new ClientEntityList(static _ => false, _ => facts));

        host.Entities.ShouldNotBeNull().Get(SyntheticProp.PropEntityIndex).ShouldNotBeNull().Sequence.ShouldBe(after);
    }

    /// <summary>
    /// The flags of a client-side animated dynamic prop are computed again on the new sequence, whose cycle rate is not 0
    /// (`c_props.cpp:104-117`). The control: one the server animates is on no list, and nothing is computed.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void StandardBlendingRules_ResettingAClientSideAnimatedProp_ComputesItsFlagsAgain(bool clientSide, bool advances)
    {
        ClientEntityList list = new(_ => false);
        ClientEntity entity = list.Create(5, animating: true);
        entity.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceCount = 1, SequenceCycleRate = static (sequence, _) => sequence == 0 ? 1f : 0f };
        entity.HasRenderHandle = true;
        entity.HasDynamicPropFlags = true;
        entity.ClientSideAnimation = clientSide;
        entity.Sequence = 4;

        list.StandardBlendingRules(0.015f);

        entity.AdvancesSequenceCycle.ShouldBe(advances);
    }
}
