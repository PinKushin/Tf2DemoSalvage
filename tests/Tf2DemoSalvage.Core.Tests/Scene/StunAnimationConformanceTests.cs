using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Core.Tests.Scene.AnimatedPlayer;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `CTFPlayerAnimState::CheckStunAnimation` (`tf_playeranimstate.cpp:662-717`; B961) with the stamps of
/// `CTFPlayerShared::OnDataChanged` (`tf_player_shared.cpp:1440-1450`), on a model whose begin lasts 0.5 s, whose loop lasts 0.3
/// and whose end lasts 0.4.
/// </summary>
public sealed class StunAnimationConformanceTests
{
    private const string Begin = "ACT_MP_STUN_BEGIN";
    private const string Middle = "ACT_MP_STUN_MIDDLE";
    private const string End = "ACT_MP_STUN_END";
    private const int StunControls = 1 << 1;
    private const int Stunned = 1 << PlayerConditions.Stunned;

    private static readonly string[] Activities = [string.Empty, Begin, Middle, End];
    private static readonly float[] Durations = [0.1f, 0.5f, 0.3f, 0.4f];

    private static AnimatedPlayer Player() => new(new ModelFacts([], StaticProp: false, SequenceLoops: null)
    {
        SequenceCount = Activities.Length,
        SequenceActivity = static sequence => sequence >= 0 && sequence < Activities.Length ? Activities[sequence] : string.Empty,
        SelectWeightedSequence = static (activity, _, _) => Math.Max(0, Array.IndexOf(Activities, activity)),
        SequenceDuration = static (sequence, _) => Durations[sequence],

        // Held where they start, so a slot shows what was last put in it.
        SequenceCycleRate = static (_, _) => 0f,
    });

    private static void Stun(AnimatedPlayer player, int parity, float seconds) => player.Receive(
        Property("DT_TFPlayerShared", "m_iMovementStunParity", parity),
        Property("DT_TFPlayerShared", "m_flMovementStunTime", seconds),
        Property("DT_TFPlayerShared", "m_iStunFlags", StunControls),
        Property("DT_TFPlayerShared", "m_iStunIndex", 0),
        Property("DT_TFPlayerShared", "m_nPlayerCond", Stunned));

    private static string? Playing(ClientEntityList list) => Activities.Skip(1).SingleOrDefault(
        activity => list.Get(AnimatedPlayer.Index)!.AnimState!.Slots.IsPlaying(GestureSlot.Custom, activity));

    private static string? FrameAt(AnimatedPlayer player, float curTime)
    {
        player.Frame(curTime);
        return Playing(player.List);
    }

    /// <summary>
    /// A stun of 1 s that lands at 2: the fade is stamped for 3 and the end for 4.5. It begins the frame after, at 2.1, is
    /// looping past 2.6, ends past 3, and the end is moved to 3.05 + 0.4. Past that the state is none again.
    /// </summary>
    [Test]
    public void Update_AControlStun_BeginsLoopsAndEnds()
    {
        AnimatedPlayer player = Player();

        Stun(player, parity: 1, seconds: 1f);
        string? landing = FrameAt(player, 2f);
        float stamped = player.Entity.ActiveStun.ExpireTime;
        List<string?> played =
        [
            landing, FrameAt(player, 2.1f), FrameAt(player, 2.5f), FrameAt(player, 2.7f), FrameAt(player, 2.9f), FrameAt(player, 3.05f),
        ];
        float moved = player.Entity.ActiveStun.ExpireTime;
        StunAnimState ending = player.Entity.StunAnim;
        FrameAt(player, 3.4f);
        StunAnimState before = player.Entity.StunAnim;
        FrameAt(player, 3.5f);

        played.ShouldBe([null, Begin, Begin, Middle, Middle, End]);
        stamped.ShouldBe(4.5f, 0.0001f);
        moved.ShouldBe(3.45f, 0.0001f);
        (ending, before, player.Entity.StunAnim).ShouldBe((StunAnimState.End, StunAnimState.End, StunAnimState.None));
    }

    /// <summary>"Clean up if the condition went away before we finished" (`:673-679`): the end plays and the state is none at once.</summary>
    [Test]
    public void Update_TheConditionGoneInTheLoop_PlaysTheEnd()
    {
        AnimatedPlayer player = Player();
        Stun(player, parity: 1, seconds: 1f);
        FrameAt(player, 2f);
        FrameAt(player, 2.1f);
        player.Receive(Property("DT_TFPlayerShared", "m_nPlayerCond", 0));

        FrameAt(player, 2.2f).ShouldBe(End);

        player.Entity.StunAnim.ShouldBe(StunAnimState.None);
    }

    /// <summary>"do not play stun anims if in kart" (`:668-670`).</summary>
    [Test]
    public void Update_AControlStunInAKart_PlaysNothing()
    {
        AnimatedPlayer player = Player();
        Stun(player, parity: 1, seconds: 1f);
        player.Receive(Property("DT_TFPlayerShared", "m_nPlayerCondEx2", 1 << (PlayerConditions.HalloweenKart - 64)));
        FrameAt(player, 2f);

        FrameAt(player, 2.1f).ShouldBeNull();
    }

    /// <summary>
    /// `CONTROL_STUN_ANIM_TIME` is added only while `m_iStunAnimState == STUN_ANIM_NONE` (`tf_player_shared.cpp:1444-1447`): a
    /// second stun of 1 s that lands at 2.7, in the loop, fades and ends at 3.7.
    /// </summary>
    [Test]
    public void ProcessOnDataChangedEvents_ASecondStunInTheLoop_EndsAtItsFade()
    {
        AnimatedPlayer player = Player();
        Stun(player, parity: 1, seconds: 1f);
        FrameAt(player, 2f);
        FrameAt(player, 2.1f);
        Stun(player, parity: 2, seconds: 1f);

        FrameAt(player, 2.7f);

        player.Entity.ActiveStun.ExpireTime.ShouldBe(3.7f, 0.0001f);
        player.Entity.StunFade.ShouldBe(3.7f, 0.0001f);
    }

    /// <summary>A checkpoint taken in the loop holds the machine: the copy ends where playing on does, and neither moves the other (D270).</summary>
    [Test]
    public void Checkpoint_InTheLoop_EndsAsPlayingDoes()
    {
        AnimatedPlayer player = Player();
        Stun(player, parity: 1, seconds: 1f);
        FrameAt(player, 2f);
        FrameAt(player, 2.1f);
        ClientEntityList copy = StateCopy.Of(player.List, new HashSet<object>(), null, out _);

        FrameAt(player, 3.05f).ShouldBe(End);
        Playing(copy).ShouldBe(Begin, "the control: the copy stands where it was taken");
        player.Animate(copy, 3.05f);

        Playing(copy).ShouldBe(End);
    }
}
