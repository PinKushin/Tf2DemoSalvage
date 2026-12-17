using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_BaseViewModel::Interpolate` (`c_baseviewmodel.cpp:166-221`): the cycle is `elapsed × GetSequenceCycleRate × rate`, looped
/// or held at 0.999 past the end, where elapsed is curtime less `m_flAnimTime`, or for a predicted viewmodel the local
/// player's `GetFinalPredictedTime()` plus `interpolation_amount × TICK_INTERVAL` less it. `UpdateAnimationParity`
/// (`:460-477`) restarts a viewmodel that is not predicted at curtime whenever its parity differs from the parity of its
/// last draw (`DrawModel`, `:364-369`).
/// </summary>
public sealed class ClientViewModelConformanceTests
{
    private const int ViewModel = 40;
    private const float Tick = 0.015f;

    /// <summary>A viewmodel owned by <paramref name="owner"/>, its sequence two cycles a second, entered at <paramref name="animTime"/>.</summary>
    private static (ClientEntityList List, ClientEntity Entity) Held(int owner, float animTime, bool loops = true, bool predicts = true)
    {
        ClientEntityList list = ClientEntityPredictionConformanceTests.Entered(ClientEntityPredictionConformanceTests.Local, predicts).List;
        ClientEntity entity = list.Create(ViewModel, animating: true);
        entity.AlwaysInterpolate = true;
        entity.ViewModelOwner = owner;
        entity.Model = new ModelFacts([], StaticProp: false, SequenceLoops: _ => loops) { SequenceCycleRate = (_, _) => 2f };
        entity.AnimTime = animTime;
        ClientEntityList.PreDataUpdate(entity, created: true);
        list.PostDataUpdate(entity, created: true, new ClientFrameClock(animTime, 0.1f, animTime));
        return (list, entity);
    }

    private static void Frame(ClientEntityList list, float curtime) =>
        list.InterpolateServerEntities(new ClientFrameClock(curtime, 0.1f, curtime), interpolate: true, extrapolate: true);

    [TestCase(1.2f, true, 0.4f)]
    [TestCase(1.8f, true, 0.6f)]
    [TestCase(1.8f, false, 0.999f)]
    public void Interpolate_AViewmodel_RunsItsCycleFromItsAnimTime(float curtime, bool loops, float expected)
    {
        (ClientEntityList list, ClientEntity entity) = Held(ClientEntityPredictionConformanceTests.Other, 1f, loops);

        Frame(list, curtime);

        entity.Cycle[0].ShouldBe(expected, 0.0001f);
    }

    /// <summary>
    /// A parity the server bumped restarts the animation at the frame's curtime, and keeps restarting it every frame until a
    /// draw catches the old parity up: undrawn at 1.1 and 1.2 it restarts both times, drawn after 1.2 it runs on to 0.2 at 1.3.
    /// </summary>
    [Test]
    public void Interpolate_ABumpedParity_RestartsUntilDrawn()
    {
        (ClientEntityList list, ClientEntity entity) = Held(ClientEntityPredictionConformanceTests.Other, 1f);
        entity.AnimationParity = 1;

        Frame(list, 1.1f);
        Frame(list, 1.2f);
        float undrawn = entity.Cycle[0];
        entity.ViewModelDrawn();
        Frame(list, 1.3f);

        new[] { undrawn, entity.AnimTime, entity.Cycle[0] }.ShouldBe([0f, 1.2f, 0.2f], 0.0001f);
    }

    /// <summary>
    /// The local player's viewmodel is predicted, so a bumped parity restarts nothing and the elapsed time is his final predicted
    /// time, 103 ticks, plus half a tick, less the animation's start at 100 ticks: 3.5 ticks at two cycles a second. Paused,
    /// the command ran at a frame time of 0 and left his tick base at 102 (`prediction.cpp:975-978`), and the half tick is
    /// not added (`if ( !engine->IsPaused() )`, `c_baseviewmodel.cpp:184-187`; B949): 2 ticks.
    /// </summary>
    [TestCase(false, 3.5f)]
    [TestCase(true, 2f)]
    public void Interpolate_ThePredictedViewmodel_RunsFromTheFinalPredictedTime(bool paused, float ticks)
    {
        (ClientEntityList list, ClientEntity entity) = Held(ClientEntityPredictionConformanceTests.Local, 100 * Tick);
        list.ProcessOnDataChangedEvents(100 * Tick);
        entity.AnimationParity = 1;
        list.InterpolationFraction = 0.5f;
        list.EnginePaused = paused;
        list.RunPrediction(new PredictedFrame([new PredictedCommand(102 * Tick, (0f, 0f, 0f), Paused: paused)]));

        Frame(list, 2f);

        entity.Predictable.ShouldBeTrue();
        entity.Cycle[0].ShouldBe(ticks * Tick * 2f, 0.000001f);
    }
}
