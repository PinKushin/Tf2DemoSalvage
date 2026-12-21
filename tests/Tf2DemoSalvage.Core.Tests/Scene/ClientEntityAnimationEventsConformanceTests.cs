using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `DoAnimationEvents` on the host's entities (D283 group G): the root walk's guards and its state's owner
/// (`c_baseanimating.cpp:3550-3735`, `:4664-4679`, `:5552-5582`), the overlays' walk (`c_baseanimatingoverlay.cpp:428-549`),
/// and a gesture's events as it is cut off or finishes (`multiplayer_animstate.cpp:447-521`, `:581-653`, `:1275-1305`).
/// The walk's own rules are <see cref="AnimationEventFiringConformanceTests"/>'.
/// </summary>
public sealed class ClientEntityAnimationEventsConformanceTests
{
    private const int Run = 1;
    private const int Gesture = 2;
    private const int Loop = 3;

    private static StudioEvent At(float cycle, string options) => new(cycle, StudioEvent.ObsoleteSoundId, 0, options);

    /// <summary>Sequence 0 has no event; the run has one at its start and one half way; the gesture one early, one late.</summary>
    private static readonly ModelFacts Facts = new([], StaticProp: false, SequenceLoops: null)
    {
        SequenceCount = 4,
        SequenceLooping = sequence => sequence == Loop,
        SequenceCycleRate = (_, _) => 1f,
        SequenceEvents = sequence => sequence switch
        {
            Run => [At(0f, "start"), At(0.5f, "half")],
            Gesture => [At(0.2f, "early"), At(0.9f, "late")],
            Loop => [At(0.1f, "head"), At(0.95f, "tail")],
            _ => [],
        },
    };

    /// <summary>An entity of that model, updated once and in the PVS, on a sequence.</summary>
    private static (ClientEntityList List, ClientEntity Entity) Held(int sequence)
    {
        ClientEntityList list = new(_ => true, _ => Facts);
        ClientEntity entity = list.Create(5, animating: true);
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.ModelPath = "model.mdl";
        entity.Sequence = sequence;

        // Else the new model sets sequence 0 (`ShouldResetSequenceOnNewModel`, `c_baseanimating.cpp:6548-6551`).
        entity.ReceivedSequence = true;
        list.PostDataUpdate(entity, created: true, new ClientFrameClock(1f, 0.1f, 1f));
        ClientEntityList.NotifyShouldTransmit(entity, transmit: true);
        return (list, entity);
    }

    /// <summary>One frame at a cycle: what it fired.</summary>
    private static string[] Frame(ClientEntityList list, ClientEntity entity, float cycle, float frameTime = 0.01f)
    {
        list.ForgetFiredEvents();
        entity.Cycle[0] = cycle;
        list.Simulate(new ClientFrameClock(1f, 0.1f, 1f), frameTime);
        return Options(list);
    }

    private static string[] Options(ClientEntityList list) => [.. list.FiredEvents.Select(fired => fired.Event.Options)];

    [Test]
    public void Simulate_ACycleCrossingAnEvent_FiresItOnceOnThatEntity()
    {
        (ClientEntityList list, ClientEntity entity) = Held(Run);

        string[] first = Frame(list, entity, 0.6f);
        ClientEntity fired = list.FiredEvents[0].Entity;
        string[] second = Frame(list, entity, 0.7f);

        // `SHOULDTRANSMIT_START` takes the sequence as walked, from cycle 0: its event at 0 was before he came in.
        first.ShouldBe(["half"]);
        fired.ShouldBeSameAs(entity);
        second.ShouldBeEmpty();
    }

    [Test]
    public void Simulate_ASequenceBegunInThePvs_FiresTheEventAtItsStart()
    {
        (ClientEntityList list, ClientEntity entity) = Held(0);
        Frame(list, entity, 0.3f).ShouldBeEmpty();

        entity.Sequence = Run;

        // The restart frame walks from -0.01 to 0 whatever the cycle, and the next from there.
        Frame(list, entity, 0.55f).ShouldBe(["start"]);
        Frame(list, entity, 0.56f).ShouldBe(["half"]);
    }

    [Test]
    public void Simulate_ASteppedResetParity_WalksTheSameSequenceAgain()
    {
        (ClientEntityList list, ClientEntity entity) = Held(Run);
        Frame(list, entity, 0.6f);

        entity.ResetSequence(Run);

        Frame(list, entity, 0.6f).ShouldBe(["start"]);
        entity.ResetEventsParity.ShouldBe(1);
    }

    [Test]
    public void ResetSequence_AtTheParityMask_WrapsToZero()
    {
        ClientEntity entity = Held(Run).Entity;
        entity.ResetEventsParity = 7;

        entity.ResetSequence(Run);

        entity.ResetEventsParity.ShouldBe(0);
    }

    [Test]
    public void Simulate_AStoppedFrame_WalksNothing()
    {
        (ClientEntityList list, ClientEntity entity) = Held(Run);

        Frame(list, entity, 0.6f, frameTime: 0f).ShouldBeEmpty();
        Frame(list, entity, 0.6f).ShouldBe(["half"]);
    }

    /// <summary>`bIsInvisible` returns before the parity is taken (`:3585-3587`, `:3618-3619`), so the reset is still owed.</summary>
    [Test]
    public void Simulate_AnUndrawnEntity_WalksNothingAndKeepsTheResetOwed()
    {
        (ClientEntityList list, ClientEntity entity) = Held(Run);
        Frame(list, entity, 0.6f);
        entity.HasRenderHandle = false;
        entity.ResetEventsParity = 1;

        Frame(list, entity, 0.7f).ShouldBeEmpty();
        entity.HasRenderHandle = true;

        Frame(list, entity, 0.8f).ShouldBe(["start"]);
    }

    /// <summary>`!IsVisible() &amp;&amp; !IsViewModel()` (`:3571`): a view model's events fire though nothing draws it.</summary>
    [Test]
    public void Simulate_AnUndrawnViewModel_Fires()
    {
        (ClientEntityList list, ClientEntity entity) = Held(Run);
        entity.HasRenderHandle = false;
        entity.AlwaysInterpolate = true;

        Frame(list, entity, 0.6f).ShouldBe(["half"]);
    }

    [Test]
    public void Simulate_ASequenceTheModelLacks_FiresNothing()
    {
        (ClientEntityList list, ClientEntity entity) = Held(4);

        Frame(list, entity, 0.6f).ShouldBeEmpty();
        entity.Sequence = -1;
        Frame(list, entity, 0.7f).ShouldBeEmpty();
    }

    /// <summary>`m_flPrevEventCycle` is not in `NotifyShouldTransmit`: he comes back where the walk left him.</summary>
    [Test]
    public void NotifyShouldTransmit_ComingBackPastAnEvent_FiresIt()
    {
        (ClientEntityList list, ClientEntity entity) = Held(Run);
        Frame(list, entity, 0.3f);
        ClientEntityList.NotifyShouldTransmit(entity, transmit: false);
        entity.ResetEventsParity = 5;

        ClientEntityList.NotifyShouldTransmit(entity, transmit: true);

        // Neither the parity nor the sequence moved while he was in view, so no restart: "start" is not fired again.
        Frame(list, entity, 0.6f).ShouldBe(["half"]);
    }

    /// <summary>One networked overlay holding values, its events walked by <see cref="ClientEntityList.Simulate"/>.</summary>
    private static string[] OverlayFrame(ClientEntityList list, ClientEntity entity, int layer, int sequence, float cycle)
    {
        entity.Layers[layer].Data[ClientEntity.LayerSequence] = sequence;
        entity.Layers[layer].Data[ClientEntity.LayerCycle] = cycle;
        return Frame(list, entity, entity.Cycle[0]);
    }

    [Test]
    public void Simulate_AnOverlaysEvents_FireAfterTheRootsVisibleOrNot()
    {
        (ClientEntityList list, ClientEntity entity) = Held(Run);
        ClientEntityList.ResizeLayers(entity, 1);
        entity.Cycle[0] = 0.6f;

        OverlayFrame(list, entity, 0, Gesture, 0.3f).ShouldBe(["half", "early"]);

        entity.HasRenderHandle = false;
        OverlayFrame(list, entity, 0, Gesture, 0.95f).ShouldBe(["late"]);
    }

    [Test]
    public void Simulate_ALoopingOverlay_FiresTheTailThenTheHead()
    {
        (ClientEntityList list, ClientEntity entity) = Held(0);
        ClientEntityList.ResizeLayers(entity, 1);
        OverlayFrame(list, entity, 0, Loop, 0.9f).ShouldBe(["head"]);

        OverlayFrame(list, entity, 0, Loop, 0.2f).ShouldBe(["tail", "head"]);
    }

    /// <summary>"things have backed up": the engine returns out of the function, so the overlays after it are not walked.</summary>
    [Test]
    public void Simulate_ALoopingOverlayBackedUp_StopsTheOverlaysAfterIt()
    {
        (ClientEntityList list, ClientEntity entity) = Held(0);
        ClientEntityList.ResizeLayers(entity, 2);
        OverlayFrame(list, entity, 0, Loop, 0.6f);
        entity.Layers[1].Data[ClientEntity.LayerSequence] = Gesture;
        entity.Layers[1].Data[ClientEntity.LayerCycle] = 0.3f;

        OverlayFrame(list, entity, 0, Loop, 0.4f).ShouldBeEmpty();

        // The control: with the first moving on, the second is walked.
        OverlayFrame(list, entity, 0, Loop, 0.7f).ShouldBe(["early"]);
    }

    /// <summary>`(int)m_nSequence >= nSequences` (`:445-448`): skipped, and the rest still walked.</summary>
    [Test]
    public void Simulate_AnOverlayPastTheModelsSequences_IsSkipped()
    {
        (ClientEntityList list, ClientEntity entity) = Held(0);
        ClientEntityList.ResizeLayers(entity, 2);
        entity.Layers[1].Data[ClientEntity.LayerSequence] = Gesture;
        entity.Layers[1].Data[ClientEntity.LayerCycle] = 0.3f;

        OverlayFrame(list, entity, 0, 4, 0.5f).ShouldBe(["early"]);
    }

    /// <summary>A player on the model, whose gestures its anim state's slots hold.</summary>
    private static (ClientEntityList List, ClientEntity Player, GestureSlots Slots) Player()
    {
        (ClientEntityList list, ClientEntity player) = Held(0);
        player.AddPlayerVars();
        return (list, player, player.AnimState!.Slots);
    }

    private static void Play(GestureSlots slots, string activity, int sequence = Gesture, bool autoKill = true) =>
        slots.Restart(GestureSlot.Custom, activity, autoKill, name => name, _ => sequence);

    [Test]
    public void Simulate_APlayersGesture_FiresAsItsCycleCrosses()
    {
        (ClientEntityList list, ClientEntity player, GestureSlots slots) = Player();
        Play(slots, "A");
        slots.Update(0.3f, 1f, _ => 1f);

        Frame(list, player, 0f).ShouldBe(["early"]);
        Frame(list, player, 0f).ShouldBeEmpty();
    }

    /// <summary>`m_flCycle = 1.0; // run until the end` from the previous cycle, before the new gesture takes the slot.</summary>
    [Test]
    public void Restart_OverAnotherGesture_FiresWhatTheFirstHadLeft()
    {
        (ClientEntityList list, _, GestureSlots slots) = Player();
        Play(slots, "A");
        slots.Update(0.3f, 1f, _ => 1f);
        slots.Update(0.1f, 1f, _ => 1f);

        Play(slots, "B", Run);

        Options(list).ShouldBe(["late"]);
    }

    /// <summary>`UpdateGestureLayer` runs the end's events, then the auto-kill's `ResetGestureSlot` runs them again.</summary>
    [TestCase(true, new[] { "late", "late" })]
    [TestCase(false, new[] { "late" })]
    public void Update_PastTheEnd_FiresTheLastEventsAndTwiceForAnAutoKill(bool autoKill, string[] fired)
    {
        (ClientEntityList list, _, GestureSlots slots) = Player();
        Play(slots, "A", autoKill: autoKill);
        slots.Update(0.8f, 1f, _ => 1f);

        slots.Update(0.3f, 1f, _ => 1f);

        Options(list).ShouldBe(fired);
    }

    /// <summary>`flCycle == 0.f ? -1.0 : flCycle` (`:728`): a scene joined late fires nothing it is past.</summary>
    [TestCase(0f, 0.3f, new[] { "early" })]
    [TestCase(0.25f, 0.05f, new string[0])]
    public void AddVcd_AtACycle_WalksFromThatCycle(float start, float step, string[] fired)
    {
        (ClientEntityList list, ClientEntity player, GestureSlots slots) = Player();
        slots.AddVcd(GestureSlot.Vcd, Gesture, start, autoKill: true);
        slots.Update(step, 1f, _ => 1f);

        Frame(list, player, 0f).ShouldBe(fired);
    }

    /// <summary>A copied list's entities fire into the copy, never into the list they were copied from.</summary>
    [Test]
    public void Copy_OfAList_FiresIntoItsOwnEvents()
    {
        (ClientEntityList list, ClientEntity entity) = Held(Run);
        ClientEntityList copy = StateCopy.Of(list, new HashSet<object>(), null, out _);

        Frame(copy, copy.Get(entity.Index)!, 0.6f).ShouldBe(["half"]);

        list.FiredEvents.ShouldBeEmpty();
    }
}
