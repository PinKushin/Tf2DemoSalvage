using System.Collections.Generic;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_SceneEntity` on the host (D283): the client plays a taunt's scene on its own clock (`DoThink`, `c_sceneentity.cpp:969-993`),
/// `CChoreoScene::Think` starts an event when the scene's PREVIOUS time is inside it (`choreoscene.cpp:2417-2557`), and
/// `C_TFPlayer::StartGestureSceneEvent` puts the sequence into `GESTURE_SLOT_VCD` at the scene's time into the event over the
/// sequence's duration (`c_tf_player.cpp:9459-9490`). A loop folds the clock back and re-adds the gesture
/// (`DispatchProcessLoop`, `ProcessEvent`), and a stop clears the slot only when the scene holds a loop (`:9496-9508`).
/// </summary>
public sealed class ClientSceneConformanceTests
{
    private const int Player = 3;
    private const int SceneEntity = 40;
    private const int SceneClass = 9;
    private const int TauntSequence = 5;
    private const float Duration = 2f;
    private const float Frame = 0.125f;
    private const string File = "scenes/player/spy/low/taunt.vcd";
    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    private static DecodedProperty Property(int index, string table, string name, PropertyValue value, SendPropType type = SendPropType.Int) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);

    private static SceneChoreoEvent Gesture(float start, float end) =>
        new(SceneChoreoEvent.Gesture, "taunt", start, end, "taunt_seq", Actor: 0, Channel: 0, LoopCount: -1);

    private static SceneChoreoEvent Loop(float at, string back) =>
        new(SceneChoreoEvent.Loop, "loop", at, -1f, back, Actor: -1, Channel: -1, LoopCount: -1);

    /// <summary>A spy whose model plays `taunt_seq` for two seconds, and a scene entity naming him, playing <paramref name="events"/>.</summary>
    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Taunting(params SceneChoreoEvent[] events)
    {
        ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
        {
            PoseParameters = [new("body_pitch", -90f, 90f, 0f)],
            LookupSequence = name => name == "taunt_seq" ? TauntSequence : -1,
            SequenceLooping = _ => false,
            SequenceDuration = (_, _) => Duration,
        };
        SceneTaunt plan = new([], -1f, -1f) { Events = events };
        ClientEntityList list = new(_ => true, path => path == "class8.mdl" ? facts : null)
        {
            ClassModel = c => $"class{c}.mdl",
            ScenePlans = name => name == File ? plan : null,
        };
        ScenePrecache scenes = new();
        scenes.Replace([new StringTableEntry(0, File, [])]);
        ClientEntityPackets packets = new(list, _ => false, animating: state => state.ClassId != SceneClass, player: state => state.ClassId != SceneClass, scenes: scenes);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(SceneClass, "CSceneEntity");
        Send(
            packets,
            table,
            new DecodedEntity(
                Player,
                1,
                1,
                EntityUpdateType.Enter,
                [
                    Property(11, "DT_TFPlayerClassShared", "m_iClass", PropertyValue.FromInt(8)),
                    Property(1, "DT_BaseAnimating", "m_bClientSideAnimation", PropertyValue.FromInt(1)),
                ]),
            new DecodedEntity(
                SceneEntity,
                SceneClass,
                1,
                EntityUpdateType.Enter,
                [
                    Property(0, "DT_SceneEntity", "m_nSceneStringIndex", PropertyValue.FromInt(0)),
                    Property(1, "DT_SceneEntity", "m_bIsPlayingBack", PropertyValue.FromInt(1)),
                    Property(2, "_ST_m_hActorList_16", "000", PropertyValue.FromInt((1 << 11) | Player)),
                ]));
        return (list, packets, table);
    }

    private static void Send(ClientEntityPackets packets, EntityStateTable table, params DecodedEntity[] entities)
    {
        foreach (DecodedEntity entity in entities)
        {
            table.Apply(entity);
        }

        packets.Apply(entities, table, Clock);
    }

    /// <summary>Runs <paramref name="frames"/> client thinks of <see cref="Frame"/> seconds.</summary>
    private static void Think(ClientEntityList list, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            list.PerformThinkFunctions(Clock.CurTime, Frame);
        }
    }

    private static AnimationLayer Vcd(ClientEntityList list) => list.Get(Player)!.AnimState!.Slots.Layers[(int)GestureSlot.Vcd];

    /// <summary>
    /// The thinks run at scene times 0, 0.125, 0.25, 0.375: the event starting at 0.3 starts on the fifth, whose previous
    /// time 0.375 is inside it, at a cycle of (0.375 − 0.3) / 2. The fourth think leaves the slot empty.
    /// </summary>
    [Test]
    public void DoThink_AGestureEvent_StartsTheVcdLayerAtTheScenesTimeIntoIt()
    {
        (ClientEntityList list, _, _) = Taunting(Gesture(0.3f, 1.5f));
        GestureSlots slots = list.Get(Player)!.AnimState!.Slots;

        Think(list, 4);
        bool activeAfterFour = slots.IsActive(GestureSlot.Vcd);
        Think(list, 1);

        AnimationLayer layer = Vcd(list);
        (activeAfterFour, layer.Sequence, layer.Cycle, layer.Weight, layer.Order)
            .ShouldBe((false, TauntSequence, (0.375f - 0.3f) / Duration, 1f, (int)GestureSlot.Vcd));
    }

    /// <summary>
    /// The loop at 0.5 is crossed on the fifth think (0.375 → 0.5): the scene's time goes back to 0.125, and the running
    /// gesture's process — last run at the fourth think's previous time, 0.25 — sees time move back and re-adds it at
    /// 0.125 / 2. Before the loop the layer still held its start's cycle 0. A fold to 0.25 would re-add nothing: events run
    /// at the scene's previous time, so 0.25 is not earlier than the last process.
    /// </summary>
    [TestCase("0.125", 0.125f / Duration)]
    [TestCase("0.25", 0f)]
    public void DoThink_ALoopCrossed_ReaddsTheGestureOnlyWhenTimeWentBack(string back, float expected)
    {
        (ClientEntityList list, _, _) = Taunting(Gesture(0f, 1f), Loop(0.5f, back));

        Think(list, 4);
        float before = Vcd(list).Cycle;
        Think(list, 1);

        (before, Vcd(list).Cycle).ShouldBe((0f, expected));
    }

    /// <summary>`StopGestureSceneEvent` resets the VCD slot only when the scene holds a loop: a running taunt plays out.</summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void PostDataUpdate_PlaybackStopping_ClearsTheSlotOnlyForALoopingScene(bool loops, bool stillActive)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = loops
            ? Taunting(Gesture(0f, 1f), Loop(0.9f, "0.25"))
            : Taunting(Gesture(0f, 1f));
        Think(list, 2);

        Send(
            packets,
            table,
            new DecodedEntity(
                SceneEntity,
                SceneClass,
                0,
                EntityUpdateType.Delta,
                [Property(1, "DT_SceneEntity", "m_bIsPlayingBack", PropertyValue.FromInt(0))]));

        list.Get(Player)!.AnimState!.Slots.IsActive(GestureSlot.Vcd).ShouldBe(stillActive);
    }
}
