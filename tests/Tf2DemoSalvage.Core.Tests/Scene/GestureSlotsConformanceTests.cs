using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `CMultiPlayerAnimState`'s gesture slots on the client (D283 step 6): `InitGestureSlots`, `ResetGestureSlot`,
/// `RestartGesture` (TF's over the base), `AddToGestureSlot`, `UpdateGestureLayer` (`multiplayer_animstate.cpp:395-688`,
/// `:1257-1317`, `tf_playeranimstate.cpp:958-963`), and the guards `DoAnimationEvent` puts around them
/// (`tf_playeranimstate.cpp:968-1259`, `multiplayer_animstate.cpp:152-385`).
/// </summary>
public sealed class GestureSlotsConformanceTests
{
    private static string Same(string activity) => activity;

    /// <summary>`InitGestureSlots` resets each new layer: constructed zeros, `m_nOrder = MAX_OVERLAYS`, no slot active.</summary>
    [Test]
    public void Construct_SevenSlots_AreUnusedAndIdle()
    {
        GestureSlots slots = new();

        (slots.Layers.Count,
            slots.Layers.All(l => l is { Order: 15, Sequence: 0, Cycle: 0f, Weight: 0f, PlaybackRate: 0f }),
            Enumerable.Range(0, GestureSlots.Count).Any(s => slots.IsActive((GestureSlot)s)))
            .ShouldBe((7, true, false));
    }

    /// <summary>
    /// TF translates, the base translates again before `AddToGestureSlot`, which stores that activity and sets the layer:
    /// order = slot, weight 1, playback rate 1, cycle 0.
    /// </summary>
    [Test]
    public void Restart_AnIdleSlot_AddsTheTwiceTranslatedActivity()
    {
        GestureSlots slots = new();

        slots.Restart(GestureSlot.Flinch, "A", autoKill: true, a => a + "+", a => a == "A++" ? 4 : -1);

        AnimationLayer layer = slots.Layers[(int)GestureSlot.Flinch];
        (slots.IsPlaying(GestureSlot.Flinch, "A++"), layer.Sequence, layer.Order, layer.Weight, layer.PlaybackRate, layer.Cycle)
            .ShouldBe((true, 4, 4, 1f, 1f, 0f));
    }

    /// <summary>`if ( iGestureSequence &lt;= 0 ) return;` — sequence zero is abandoned too (`:633-634`).</summary>
    [TestCase(0)]
    [TestCase(-1)]
    public void Restart_AnActivityPickingZeroOrNone_LeavesTheSlotIdle(int picked)
    {
        GestureSlots slots = new();

        slots.Restart(GestureSlot.Jump, "A", autoKill: true, Same, _ => picked);

        (slots.IsActive(GestureSlot.Jump), slots.Layers[(int)GestureSlot.Jump].Order).ShouldBe((false, 15));
    }

    /// <summary>The slot already plays the translation: the cycle rewinds and nothing is picked again (`:608-610`).</summary>
    [Test]
    public void Restart_TheActivityItPlays_RewindsAndKeepsTheSequence()
    {
        GestureSlots slots = new();
        slots.Restart(GestureSlot.AttackAndReload, "A", autoKill: true, Same, _ => 3);
        slots.Update(0.25f, 1f, _ => 1f);

        slots.Restart(GestureSlot.AttackAndReload, "A", autoKill: true, Same, _ => 9);

        AnimationLayer layer = slots.Layers[0];
        (layer.Sequence, layer.Cycle, layer.PrevCycle).ShouldBe((3, 0f, 0f));
    }

    /// <summary>`cycle += rate · frametime · GetGesturePlaybackRate() · m_flPlaybackRate`, the old cycle kept as the previous.</summary>
    [Test]
    public void Update_AnActiveSlot_StepsByEveryFactor()
    {
        GestureSlots slots = new();
        slots.Restart(GestureSlot.Grenade, "A", autoKill: true, Same, _ => 2);

        slots.Update(0.25f, 0.5f, sequence => sequence == 2 ? 2f : 0f);
        slots.Update(0.25f, 0.5f, sequence => sequence == 2 ? 2f : 0f);

        AnimationLayer layer = slots.Layers[(int)GestureSlot.Grenade];
        (layer.PrevCycle, layer.Cycle).ShouldBe((0.25f, 0.5f));
    }

    /// <summary>Past one, an auto-kill slot is reset and any other held at one, its previous cycle the last step's.</summary>
    [TestCase(true, false, 0f, 15)]
    [TestCase(false, true, 1f, 6)]
    public void Update_PastTheEnd_ResetsAnAutoKillAndHoldsTheRest(bool autoKill, bool active, float cycle, int order)
    {
        GestureSlots slots = new();
        slots.Restart(GestureSlot.Custom, "A", autoKill, Same, _ => 5);

        slots.Update(0.3f, 1f, _ => 2f);
        slots.Update(0.3f, 1f, _ => 2f);

        AnimationLayer layer = slots.Layers[(int)GestureSlot.Custom];
        (slots.IsActive(GestureSlot.Custom), layer.Cycle, layer.Order).ShouldBe((active, cycle, order));
    }

    /// <summary>A cycle of exactly one has not passed the end: `flCycle &gt; 1.0f` is strict.</summary>
    [Test]
    public void Update_ToExactlyOne_KeepsAnAutoKillSlot()
    {
        GestureSlots slots = new();
        slots.Restart(GestureSlot.Swim, "A", autoKill: true, Same, _ => 5);

        slots.Update(0.5f, 1f, _ => 2f);

        (slots.IsActive(GestureSlot.Swim), slots.Layers[(int)GestureSlot.Swim].Cycle).ShouldBe((true, 1f));
    }

    private static readonly Dictionary<string, int> Sequences = new()
    {
        ["ACT_MP_GESTURE_FLINCH_CHEST"] = 7,
        ["ACT_MP_ATTACK_STAND_PRIMARYFIRE"] = 8,
        [SharedActivities.NameOf(1234)!] = 9,
    };

    private static (PlayerAnimState State, ClientEntity Player) Player()
    {
        ModelFacts facts = new([], StaticProp: false, SequenceLoops: null)
        {
            SelectWeightedSequence = (activity, _, _) => Sequences.GetValueOrDefault(activity, -1),
        };
        return (new PlayerAnimState(), new ClientEntity(3, animating: true) { Model = facts });
    }

    /// <summary>
    /// `PlayFlinchGesture` (`multiplayer_animstate.cpp:371-385`): a part the model lacks (`== -1`) plays the chest, and a
    /// flinch over an active flinch is ignored.
    /// </summary>
    [Test]
    public void DoAnimationEvent_AFlinchTheModelLacks_PlaysTheChestUnlessFlinching()
    {
        (PlayerAnimState state, ClientEntity player) = Player();

        state.DoAnimationEvent(player, PlayerAnimEvent.FlinchHead, default, Same, tick: 1);
        state.Slots.Update(0.1f, 1f, _ => 1f);
        state.DoAnimationEvent(player, PlayerAnimEvent.FlinchChest, default, Same, tick: 2);

        AnimationLayer layer = state.Slots.Layers[(int)GestureSlot.Flinch];
        (layer.Sequence, layer.Cycle).ShouldBe((7, 0.1f));
    }

    /// <summary>
    /// A minigun's fire restarts only when its slot is not already playing it (`tf_playeranimstate.cpp:1008-1011`); any
    /// other primary fire rewinds the slot it plays.
    /// </summary>
    [TestCase(true, 0.1f)]
    [TestCase(false, 0f)]
    public void DoAnimationEvent_PrimaryFireOverItself_RewindsUnlessAMinigun(bool minigun, float cycle)
    {
        (PlayerAnimState state, ClientEntity player) = Player();
        GestureContext context = new(IsMinigun: minigun);

        state.DoAnimationEvent(player, PlayerAnimEvent.AttackPrimary, context, Same, tick: 1);
        state.Slots.Update(0.1f, 1f, _ => 1f);
        state.DoAnimationEvent(player, PlayerAnimEvent.AttackPrimary, context, Same, tick: 2);

        (state.Slots.Layers[0].Sequence, state.Slots.Layers[0].Cycle).ShouldBe((8, cycle));
    }

    /// <summary>
    /// A voice command plays only in an idle attack slot: `if ( !IsGestureSlotActive( GESTURE_SLOT_ATTACK_AND_RELOAD ) )`
    /// (`tf_playeranimstate.cpp:1053-1058`).
    /// </summary>
    [TestCase(false, 9)]
    [TestCase(true, 8)]
    public void DoAnimationEvent_AVoiceCommand_PlaysOnlyInAnIdleSlot(bool attacking, int sequence)
    {
        (PlayerAnimState state, ClientEntity player) = Player();

        if (attacking)
        {
            state.DoAnimationEvent(player, PlayerAnimEvent.AttackPrimary, default, Same, tick: 1);
        }

        state.DoAnimationEvent(player, PlayerAnimEvent.VoiceCommandGesture, new GestureContext(NData: 1234), Same, tick: 2);

        state.Slots.Layers[0].Sequence.ShouldBe(sequence);
    }

    /// <summary>A gesture plays at its player's `mult_gesture_time` (`tf_playeranimstate.cpp:1414-1422`), 1 for one who has none (B1379).</summary>
    [TestCase("mult_gesture_time", 0.2f)]
    [TestCase(null, 0.1f)]
    public void UpdateClientSideAnimations_AGesture_PlaysAtItsPlayersRate(string? hooked, float cycle)
    {
        AnimatedPlayer player = new(
            new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = static (_, _) => 1f },
            install: new FixedFacts(new Dictionary<string, ModelFacts>()) { Hooked = hooked, Answer = 2f });
        player.Frame(1f);
        GestureSlots slots = player.Entity.AnimState!.Slots;
        slots.AddVcd(GestureSlot.Vcd, sequence: 1, cycle: 0f, autoKill: false);

        player.Frame(1.1f, frameTime: 0.1f);

        slots.Layers[(int)GestureSlot.Vcd].Cycle.ShouldBe(cycle, 0.0001f);
    }

    /// <summary>A respawn clears the slots (`multiplayer_animstate.cpp:310-313`).</summary>
    [Test]
    public void DoAnimationEvent_Spawn_ResetsEverySlot()
    {
        (PlayerAnimState state, ClientEntity player) = Player();
        state.DoAnimationEvent(player, PlayerAnimEvent.FlinchChest, default, Same, tick: 1);

        state.DoAnimationEvent(player, PlayerAnimEvent.Spawn, default, Same, tick: 2);

        (state.Slots.IsActive(GestureSlot.Flinch), state.Slots.Layers[(int)GestureSlot.Flinch].Order).ShouldBe((false, 15));
    }
}
