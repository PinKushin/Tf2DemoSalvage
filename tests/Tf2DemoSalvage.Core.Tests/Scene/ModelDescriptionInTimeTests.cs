using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **What a model says is read at the tick sampled, not as the last update or the last view left it** (D294).
/// </summary>
/// <remarks>
/// The engine reads a variable's looping flags when it interpolates, from the model the entity has then
/// (`C_BaseAnimating::Interpolate`, `c_baseanimating.cpp:4471-4472`, which sets the cycle's flag from `IsSequenceLooping`),
/// and `OnNewModel` sets them when the model changes (`:1124-1178`). A sentry upgrading is one entity changing its model, so
/// one track holds two models' facts. The track kept only the last told: the build's last `OnNewModel` answered for every
/// tick before it, and once two readers shared a timeline (D294) each one's drawn model overwrote the other's.
///
/// The cast is B726's locker cycle: 0.9 at 300 and 0.1 at 310, halfway between them at <c>305 + delay</c>. Under a model
/// whose sequence 4 loops that is the loop's 0; under one that says nothing loops it is `Lerp`'s 0.5.
/// </remarks>
public sealed class ModelDescriptionInTimeTests
{
    private static readonly int Delay = ScenePropTrack.DelayTicksFor(ScenePropTrack.Tf2TickInterval);

    /// <summary>A sentry whose first model loops sequence 4 and whose model changes at 400 to one that loops nothing.</summary>
    private static ScenePropTrack Upgrading()
    {
        ScenePropTrack sentry = new(entityIndex: 7, "models/buildables/sentry1.mdl");

        sentry.Add(300, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        sentry.OnNewModel([], 300, staticPropModel: false, sequenceLoops: sequence => sequence == 4);
        sentry.Add(310, new ScenePose { Cycle = 0.1f, Sequence = 4 });
        sentry.Add(400, new ScenePose { Cycle = 0.1f, Sequence = 4 });
        sentry.OnNewModel([], 400, staticPropModel: false, sequenceLoops: null);

        return sentry;
    }

    [Test]
    public void At_BeforeALaterModelChange_ReadsTheModelOfThatTick()
    {
        Upgrading().At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0f, 1e-4f, "the first model loops sequence 4");
    }

    /// <summary>The control: the same cycle under the second model alone is the no-loop answer, so the two can be told apart.</summary>
    [Test]
    public void At_UnderAModelThatLoopsNothing_IsTheLerp()
    {
        ScenePropTrack sentry = new(entityIndex: 7, "models/buildables/sentry2.mdl");

        sentry.Add(300, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        sentry.OnNewModel([], 300, staticPropModel: false, sequenceLoops: null);
        sentry.Add(310, new ScenePose { Cycle = 0.1f, Sequence = 4 });

        sentry.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0.5f, 1e-4f);
    }

    /// <summary>
    /// **A view drawing the later model does not change an earlier tick** (D294): the pass's reader draws the upgraded
    /// sentry while the window draws the first; the build named both models, so a drawn description restates nothing.
    /// </summary>
    [Test]
    public void Describe_ByAViewDrawingTheLaterModel_LeavesAnEarlierTickItsOwnModel()
    {
        ScenePropTrack sentry = Upgrading();

        sentry.Describe([], staticPropModel: false, sequenceLoops: null);

        sentry.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0f, 1e-4f);
    }

    /// <summary>
    /// **Where the build named no model, the view's description stands** (B870): a weapon drawn from its item, whose wire
    /// sends none. The control is the no-model answer before it is told.
    /// </summary>
    [Test]
    public void Describe_OnATrackTheBuildNamedNoModelFor_IsWhatItSamples()
    {
        ScenePropTrack weapon = new(entityIndex: 9, string.Empty);

        weapon.Add(300, new ScenePose { Cycle = 0.9f, Sequence = 4 });
        weapon.NoStudioHeader(300);
        weapon.Add(310, new ScenePose { Cycle = 0.1f, Sequence = 4 });

        weapon.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0.5f, 1e-4f, "the control: untold, nothing loops");

        weapon.Describe([], staticPropModel: false, sequenceLoops: sequence => sequence == 4);

        weapon.At(305d + Delay).ShouldNotBeNull().Cycle.ShouldBe(0f, 1e-4f);
    }
}
