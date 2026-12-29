using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Core.Tests.Scene.AnimatedPlayer;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `CTFPlayerAnimState::CheckPasstimeThrowAnimation` (`tf_playeranimstate.cpp:521-571`; B1079), on a model whose begin lasts 0.5 s, whose loop lasts 0.3
/// and whose end lasts 0.4.
/// </summary>
public sealed class PasstimeThrowAnimationConformanceTests
{
    private const string Begin = "ACT_MP_PASSTIME_THROW_BEGIN";
    private const string Middle = "ACT_MP_PASSTIME_THROW_MIDDLE";
    private const string End = "ACT_MP_PASSTIME_THROW_END";
    private const int Idle = 0, Charging = 1, Charged = 2, Thrown = 3;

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

    private static void Gun(AnimatedPlayer player, int state, float since = 2f) => player.Hold(
        Property("DT_PasstimeGun", "m_eThrowState", state), Property("DT_PasstimeGun", "m_fChargeBeginTime", since));

    private static string? FrameAt(AnimatedPlayer player, float curTime)
    {
        player.Frame(curTime);
        return Activities.Skip(1).SingleOrDefault(activity => player.Entity.AnimState!.Slots.IsPlaying(GestureSlot.Custom, activity));
    }

    /// <summary>He winds up from 2, begins once the clock is past it, loops past 2.6 as charged, and ends when the ball is gone; past the end the state is none.</summary>
    [Test]
    public void Update_AThrow_BeginsLoopsAndEnds()
    {
        AnimatedPlayer player = Player();
        List<string?> played = [];

        Gun(player, Idle);
        played.Add(FrameAt(player, 1.9f));
        Gun(player, Charging);
        played.AddRange([FrameAt(player, 2f), FrameAt(player, 2.1f), FrameAt(player, 2.5f)]);
        Gun(player, Charged);
        played.AddRange([FrameAt(player, 2.7f), FrameAt(player, 2.9f)]);
        Gun(player, Thrown);
        played.Add(FrameAt(player, 3f));
        ThrowAnimState ending = player.Entity.ThrowAnim.State;
        FrameAt(player, 3.5f);

        played.ShouldBe([null, null, Begin, Begin, Middle, Middle, End]);
        (ending, player.Entity.ThrowAnim.State).ShouldBe((ThrowAnimState.End, ThrowAnimState.None));
    }

    /// <summary>
    /// `GetEntityForLoadoutSlot` finds the gun he carries, in his hands or not (`tf_player_shared.cpp:11944-11959`); with none the state stays as it is
    /// (`tf_playeranimstate.cpp:531-534`).
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Update_AThrowWithAnotherWeaponInHand_AsksTheGunHeCarries(bool carried)
    {
        const int Nothing = (1 << 21) - 1, GunHandle = 9 | (4 << 11);
        AnimatedPlayer player = Player();
        Gun(player, Charging);
        FrameAt(player, 2.1f).ShouldBe(Begin);

        player.Receive(Property("m_hMyWeapons", "000", carried ? GunHandle : Nothing), Property("DT_BaseCombatCharacter", "m_hActiveWeapon", Nothing));

        FrameAt(player, 2.7f).ShouldBe(carried ? Middle : Begin);
        player.Entity.ThrowAnim.State.ShouldBe(ThrowAnimState.Loop);
    }

    /// <summary>The end is left only by one who does not wind up (`:564-570`), so a second throw begun in it waits until he lets go.</summary>
    [Test]
    public void Update_AThrowBegunInTheEndOfTheLast_WaitsUntilHeLetsGo()
    {
        AnimatedPlayer player = Player();
        Gun(player, Charging);
        FrameAt(player, 2.1f);
        Gun(player, Thrown);
        FrameAt(player, 2.2f);
        Gun(player, Charging, since: 2.3f);

        FrameAt(player, 3f).ShouldBe(End);
        player.Entity.ThrowAnim.State.ShouldBe(ThrowAnimState.End);

        Gun(player, Idle);
        FrameAt(player, 3.1f);
        Gun(player, Charging, since: 3.2f);

        FrameAt(player, 3.3f).ShouldBe(Begin);
    }
}
