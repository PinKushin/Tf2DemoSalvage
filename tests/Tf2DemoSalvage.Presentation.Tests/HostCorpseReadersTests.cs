using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **Every per-frame corpse reader takes the host's list once it has a frame** (D283 group F, round 6): the death camera and
/// the freeze cam read <see cref="TimelineMoments.CorpsesAt"/>, and a corpse the host never built makes no sound
/// (<see cref="DecapitationSounds.Between"/>).
/// </summary>
/// <remarks>
/// **Read from published source.** `C_TFRagdoll::OnDataChanged` runs once a client frame, for what the entity list holds at
/// its end (`cdll_client_int.cpp:2020-2041`), and is where the ragdoll is made and `TFPlayer.Decapitated` emitted
/// (`c_tf_player.cpp:1239-1245`). A frame slower than the tick rate reads several ticks, so a corpse made and deleted
/// inside one is never made: no body, no death camera on it, no sound. The timeline reads one tick a frame and makes it.
/// </remarks>
public sealed class HostCorpseReadersTests
{
    private const int Soldier = 3;
    private const int DeadPlayer = 2;
    private const int Decapitation = 20;
    private const int MadeTick = 105;

    private static readonly Dictionary<string, SoundScriptEntry> Scripts = new()
    {
        [DecapitationSounds.Name] = new SoundScriptEntry(
            DecapitationSounds.Name, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["player/flow.wav"]),
    };

    /// <summary>
    /// A decapitated corpse at the first packet, deleted at 104; a second made at 105 and deleted at 106, both read by one
    /// host frame. The control: the timeline, which reads 105 alone, builds the second and schedules its sound.
    /// </summary>
    [Test]
    public void CorpsesAt_ACorpseMadeAndDeletedInsideOneHostFrame_GetsNoDeathCameraAndNoSound()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation,
            corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter), (MadeTick + 1, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments moments = new(timeline) { Playback = playback };
        List<SceneProp> props = [];
        moments.VisionFrameAt(double.NegativeInfinity, MadeTick - 1);
        moments.PropsAt(MadeTick - 1, props);
        moments.VisionFrameAt(MadeTick - 1, MadeTick + 1);
        moments.PropsAt(MadeTick + 1, props);
        IReadOnlyList<SceneRagdoll> hosted = moments.CorpsesAt();
        Dictionary<int, Vector3> roots = [];

        hosted.ShouldBeSameAs(playback.Host.Corpses.All);

        // Each host corpse stands in the timeline's place for the same creation, the placeholder included, which draws
        // nothing and so bleeds nothing.
        string.Join(",", hosted.Select(static corpse => (corpse.EntityIndex, corpse.FirstTick)))
            .ShouldBe(string.Join(",", timeline.Corpses.Take(hosted.Count).Select(static corpse => (corpse.EntityIndex, corpse.FirstTick))));
        (hosted.Count, hosted[^1].LastTick < hosted[^1].FirstTick).ShouldBe((timeline.Corpses.Count, true), "the placeholder in the timeline's place");
        (ObserverRagdolls.Of(timeline.Corpses, roots, DeadPlayer, MadeTick) is not null,
            ObserverRagdolls.Of(hosted, roots, DeadPlayer, MadeTick) is not null).ShouldBe((true, false));
        (string.Join(",", timeline.Corpses.Select(static corpse => corpse.FirstTick)),
            string.Join(",", DecapitationSounds.Between(hosted, int.MinValue, int.MaxValue, Scripts).Select(static sound => sound.Tick)))
            .ShouldBe(("100,105", "0"), "the control: the timeline holds both; the first built in the host's first frame, playback tick 0");
    }

    /// <summary>
    /// **A corpse the host never built is still the player's death** (D283 group F, round 7 review, freeze callouts): the
    /// server killed him, so his respawn purged the first death's spawned gibs (`ClientPlayerRespawn`,
    /// `c_tf_player.cpp:7994`), and the freeze cam's callouts point at none (`tf_hud_freezepanel.cpp:757-758`). The placeholder
    /// carries the ragdoll's networked player and feign death, so the host's walk finds that death as the timeline's does.
    /// The control: the first corpse's head is still simulated, which a walk that skipped the second death would find.
    /// </summary>
    [Test]
    public void SpawnedGibs_AfterADeathTheHostNeverBuilt_AreTheTimelinesNone()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation,
            corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter), (MadeTick + 1, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments moments = new(timeline) { Playback = playback };
        List<SceneProp> props = [];
        moments.VisionFrameAt(double.NegativeInfinity, MadeTick - 1);
        moments.PropsAt(MadeTick - 1, props);
        moments.VisionFrameAt(MadeTick - 1, MadeTick + 1);
        moments.PropsAt(MadeTick + 1, props);
        IReadOnlyList<SceneRagdoll> hosted = moments.CorpsesAt();
        Dictionary<int, Vector3> heads = new() { [RagdollProps.GibEntityIndex(0, 0)] = Vector3.One };

        static string Gibs(IReadOnlyList<SceneRagdoll> corpses, IReadOnlyDictionary<int, Vector3> centres) =>
            string.Join(",", ObserverRagdolls.SpawnedGibs(corpses, DeadPlayer, MadeTick + 2, centres).Select(static gib => gib.Index));

        Gibs([hosted[0]], heads).ShouldBe("0", "the control: the first death's head is found alone");
        (Gibs(timeline.Corpses, heads), Gibs(hosted, heads)).ShouldBe((string.Empty, string.Empty));
        (hosted[^1].LastTick < hosted[^1].FirstTick, hosted[^1].PlayerIndex, hosted[^1].FeignDeath)
            .ShouldBe((true, timeline.Corpses[^1].PlayerIndex, timeline.Corpses[^1].FeignDeath), "the placeholder, as the packet made it");
    }

    /// <summary>
    /// **A never-built corpse's player is resolved when a built one's is, at the frame's data-change events** (D283 group F,
    /// round 7 follow-up): `m_hPlayer` is an `EHANDLE`, looked up when it is used, which a built corpse does in
    /// `CreateTFRagdoll` after every packet of the frame (`c_tf_player.cpp:681-930`, `cdll_client_int.cpp:2194`). Here the
    /// dead player is gone at 104 and comes back in a second packet at 105, after the corpse's, and the corpse is deleted at
    /// 106, all read by one host frame. The control: the timeline, reading 105 alone, builds the corpse and resolves him.
    /// </summary>
    [Test]
    public void CorpsesAt_ANeverBuiltCorpseWhosePlayerArrivesLaterInTheFrame_KeepsHisIndex()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation, playerHandle: true, ownerReturnsAt: MadeTick,
            corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter), (MadeTick + 1, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments moments = new(timeline) { Playback = playback };
        List<SceneProp> props = [];
        moments.VisionFrameAt(double.NegativeInfinity, MadeTick - 1);
        moments.PropsAt(MadeTick - 1, props);
        moments.VisionFrameAt(MadeTick - 1, MadeTick + 1);
        moments.PropsAt(MadeTick + 1, props);
        IReadOnlyList<SceneRagdoll> hosted = moments.CorpsesAt();

        (timeline.Corpses[^1].FirstTick, timeline.Corpses[^1].PlayerIndex).ShouldBe((MadeTick, (int?)DeadPlayer), "the control: built, and resolved");
        (hosted[^1].LastTick < hosted[^1].FirstTick, hosted[^1].PlayerIndex).ShouldBe((true, (int?)DeadPlayer));
    }

    /// <summary>
    /// **A feign death the host never built stays a feign death** (D283 group F, round 8, Fable): the placeholder keeps the
    /// `m_bFeignDeath` its creating packet carried (`CorpseFeed._madeAs`), which the gib walk reads to know whether its
    /// player respawned since (`RagdollProps.ThrowsPieces`, `c_tf_player.cpp:1070`, `:1102`). The control: the timeline built
    /// it, a feign death.
    /// </summary>
    [Test]
    public void CorpsesAt_AFeignDeathTheHostNeverBuilt_KeepsItsFeignDeath()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation, feignDeath: true,
            corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter), (MadeTick + 1, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments moments = new(timeline) { Playback = playback };
        List<SceneProp> props = [];
        moments.VisionFrameAt(double.NegativeInfinity, MadeTick - 1);
        moments.PropsAt(MadeTick - 1, props);
        moments.VisionFrameAt(MadeTick - 1, MadeTick + 1);
        moments.PropsAt(MadeTick + 1, props);
        IReadOnlyList<SceneRagdoll> hosted = moments.CorpsesAt();

        (timeline.Corpses[^1].FirstTick, timeline.Corpses[^1].FeignDeath).ShouldBe((MadeTick, true), "the control: built, a feign death");
        (hosted[^1].LastTick < hosted[^1].FirstTick, hosted[^1].FeignDeath).ShouldBe((true, true));
    }

    /// <summary>
    /// **Each list resolves the player at the end of its own frame** (D283 group F, round 8, Fable): the dead player leaves
    /// at 105 and comes back at 106; the corpse is made at 105 and deleted at 106. The host's frame reads both ticks, so at
    /// its data-change events (`cdll_client_int.cpp:2194`) he is back and the placeholder keeps him. The timeline's frame is
    /// one read tick, so its corpse is built at 105's end, where `m_hPlayer.Get()` finds nobody (`c_tf_player.cpp:681-930`),
    /// as a client reading one tick a frame would. One rule, two frames: the answers differ because the frames do.
    /// </summary>
    [Test]
    public void CorpsesAt_APlayerReturningInALaterTickOfTheHostFrame_IsTheHostsAndNotTheTimelines()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation, playerHandle: true, ownerReturnsAt: MadeTick + 1,
            corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter), (MadeTick + 1, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments moments = new(timeline) { Playback = playback };
        List<SceneProp> props = [];
        moments.VisionFrameAt(double.NegativeInfinity, MadeTick - 1);
        moments.PropsAt(MadeTick - 1, props);
        moments.VisionFrameAt(MadeTick - 1, MadeTick + 1);
        moments.PropsAt(MadeTick + 1, props);
        IReadOnlyList<SceneRagdoll> hosted = moments.CorpsesAt();

        timeline.Corpses[^1].FirstTick.ShouldBe(MadeTick, "the control: the timeline built it");
        (timeline.Corpses[^1].PlayerIndex, hosted[^1].LastTick < hosted[^1].FirstTick, hosted[^1].PlayerIndex)
            .ShouldBe((null, true, (int?)DeadPlayer));
    }

    /// <summary>
    /// **A jump the host has yet to land keeps the timeline's corpses** (D283 group F, round 7, Fable; D270, D284): the host
    /// stands at 104, where the first corpse is gone, and the viewer jumps to 105, where the second is made. Until the host
    /// lands, the props are the timeline's, so the corpses are too, and the death camera finds the second. The control: the
    /// same frame without the jump reads the host's list, which holds no corpse at 105. Once the props' frame lands the
    /// jump, the corpses are the host's again: a jump counted landed only by that frame, never by the reader.
    /// </summary>
    [Test]
    public void CorpsesAt_AJumpNotYetLanded_IsTheTimelinesAndFindsTheDeathCamera()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation,
            corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        int jumps = 0;
        TimelineMoments moments = new(timeline) { Playback = playback, Jumps = () => jumps };
        moments.VisionFrameAt(double.NegativeInfinity, MadeTick - 1);
        moments.PropsAt(MadeTick - 1, new List<SceneProp>());
        Dictionary<int, Vector3> roots = [];

        IReadOnlyList<SceneRagdoll> landed = moments.CorpsesAt();
        jumps++;
        IReadOnlyList<SceneRagdoll> jumping = moments.CorpsesAt();

        landed.ShouldBeSameAs(playback.Host.Corpses.All);
        jumping.ShouldBeSameAs(timeline.Corpses);
        (ObserverRagdolls.Of(landed, roots, DeadPlayer, MadeTick) is not null,
            ObserverRagdolls.Of(jumping, roots, DeadPlayer, MadeTick) is not null).ShouldBe((false, true));

        // The host's list is live, so it is read above, before the landing changes it.
        moments.VisionFrameAt(MadeTick - 1, MadeTick);
        moments.PropsAt(MadeTick, new List<SceneProp>());
        IReadOnlyList<SceneRagdoll> arrived = moments.CorpsesAt();

        playback.Host.PlaybackTick.ShouldBe(MadeTick, "the control: the props' frame landed the jump");
        arrived.ShouldBeSameAs(playback.Host.Corpses.All, "a landed jump is the host's again (round 8, Sonnet)");
    }

    /// <summary>
    /// **A jump waiting on the walk waits for the whole host frame** (D283 group F, round 8, Fable; D270, D284): the walk
    /// runs on its own thread, so it can reach the target between two readers of one frame. The frame's first reader, the
    /// props, found the jump waiting and drew the timeline's bodies; a later one, the camera's players, would have landed it
    /// and turned the corpses to the host's for the rest of the frame. The walk is stepped by hand between the two. The
    /// control: the next host frame lands it.
    /// </summary>
    [Test]
    public void CorpsesAt_AJumpTheWalkReachesMidFrame_StaysTheTimelinesUntilTheNextFrame()
    {
        using WaitingJump rig = new();
        TimelineMoments moments = rig.Moments;

        // The frames open through the presenter, as `FrameSequence.Run` opens them, so its call to the source is held too.
        rig.Presenter.Source = moments;
        rig.Presenter.HostFrame(open: true);
        rig.JumpAndWait();
        IReadOnlyList<SceneRagdoll> first = moments.CorpsesAt();
        rig.Walk();

        moments.PlayersAt(WaitingJump.Target, new List<ScenePlayer>());
        IReadOnlyList<SceneRagdoll> later = moments.CorpsesAt();
        int laterTick = rig.Playback.Host.PlaybackTick;
        rig.Presenter.HostFrame(open: false);
        rig.Presenter.HostFrame(open: true);
        moments.PropsAt(WaitingJump.Target, new List<SceneProp>());
        rig.Presenter.HostFrame(open: false);

        first.ShouldBeSameAs(rig.Timeline.Corpses);
        later.ShouldBeSameAs(rig.Timeline.Corpses);
        laterTick.ShouldBe(rig.Stood, "the host is untouched for the rest of the frame");
        rig.Playback.Host.PlaybackTick.ShouldBe(WaitingJump.Target, "the control: the next frame lands it");
        moments.CorpsesAt().ShouldBeSameAs(rig.Playback.Host.Corpses.All);
    }

    /// <summary>A playback standing at 104 with its walk under way, and a source whose jump count a test bumps.</summary>
    private sealed class WaitingJump : IDisposable
    {
        public const int Target = 125;

        private int _jumps;

        public WaitingJump()
        {
            byte[] demo = SyntheticPlayer.DemoOfACorpse(
                Soldier, string.Empty, damageCustom: Decapitation,
                corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter)], turnsLater: [(130, 0f)]);
            Timeline = DemoTimeline.Build(demo);
            Playback = new(
                SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
                _ => new ClientEntityList(_ => false), 0);
            Moments = new(Timeline) { Playback = Playback, Jumps = () => _jumps };
            Moments.VisionFrameAt(double.NegativeInfinity, MadeTick - 1);
            Moments.PropsAt(MadeTick - 1, new List<SceneProp>());
            Playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");
            Stood = Playback.Host.PlaybackTick;
            Presenter = new(
                new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance);
        }

        public DemoTimeline Timeline { get; }

        public DemoPlayback Playback { get; }

        public TimelineMoments Moments { get; }

        public MomentPresenter Presenter { get; }

        public int Stood { get; }

        /// <summary>Jumps to <see cref="Target"/>, which the walk has yet to reach, so the props' reader finds it waiting.</summary>
        public void JumpAndWait()
        {
            _jumps++;
            Moments.PropsAt(Target, new List<SceneProp>());
            Playback.Host.PlaybackTick.ShouldBe(Stood, "the control: it waits");
        }

        /// <summary>The walk, to `dem_stop`: past the target, so a reader that asks again lands it.</summary>
        public void Walk()
        {
            while (Playback.WalkFrame())
            {
                // One frame of the walk a call.
            }
        }

        public void Dispose() => Playback.Dispose();
    }

    /// <summary>
    /// **Each pre-roll frame of a seek asks a waiting jump again** (D283 group F, round 9, Sonnet): a seek's pre-roll poses
    /// one playthrough frame per tick inside one host frame of the viewer's (`MomentPresenter.NextPreRollFrame`), so the
    /// source's frame latch is reset with each. The control: inside the same frame, the jump still waits.
    /// </summary>
    [Test]
    public void NextPreRollFrame_AfterAJumpWaited_AsksItAgain()
    {
        using WaitingJump rig = new();
        rig.Presenter.Source = rig.Moments;
        rig.Presenter.HostFrame(open: true);
        rig.JumpAndWait();
        rig.Walk();

        rig.Moments.PlayersAt(WaitingJump.Target, new List<ScenePlayer>());
        rig.Playback.Host.PlaybackTick.ShouldBe(rig.Stood, "the control: the same frame still waits");
        rig.Presenter.NextPreRollFrame();
        rig.Moments.PlayersAt(WaitingJump.Target, new List<ScenePlayer>());
        rig.Presenter.HostFrame(open: false);

        rig.Playback.Host.PlaybackTick.ShouldBe(WaitingJump.Target);
    }

    /// <summary>
    /// **A jump while paused keeps the timeline's corpses, as the props, until play resumes** (D283 group F, round 9; B399,
    /// D270): a paused frame does not advance the host, so the bodies are drawn from the same `CorpsesAt` the readers take,
    /// the timeline's while the jump is not landed. The control: the first played frame lands it, and both are the host's.
    /// </summary>
    [Test]
    public void CorpsesAt_AJumpWhilePaused_IsTheTimelinesUntilPlayResumes()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation, corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        int jumps = 0;
        TimelineMoments moments = new(timeline) { Playback = playback, Jumps = () => jumps };
        moments.VisionFrameAt(double.NegativeInfinity, MadeTick - 1);
        moments.PropsAt(MadeTick - 1, new List<SceneProp>());
        moments.CorpsesAt().ShouldBeSameAs(playback.Host.Corpses.All, "the control: the host's while landed");

        jumps++;
        moments.PropsAt(MadeTick, new List<SceneProp>(), interpolating: false);
        IReadOnlyList<SceneRagdoll> paused = moments.CorpsesAt();
        int pausedTick = playback.Host.PlaybackTick;
        moments.PropsAt(MadeTick, new List<SceneProp>());

        paused.ShouldBeSameAs(timeline.Corpses);
        pausedTick.ShouldBe(MadeTick - 1);
        moments.CorpsesAt().ShouldBeSameAs(playback.Host.Corpses.All);
    }

    /// <summary>
    /// **A corpse made, released and made again in one frame sounds once, the second's** (D283 group F, round 7, Fable): the
    /// first serial is released before its `OnDataChanged` (`c_baseentity.cpp:986`), a placeholder in the slot at the frame's
    /// tick, and the second serial is made there and emits `TFPlayer.Decapitated` (`c_tf_player.cpp:1245`). Both start at
    /// the same slot and tick, so a placeholder there must not drop the built one's sound.
    /// </summary>
    [Test]
    public void Between_ACorpseRemadeInOneFrame_SoundsTheBuiltOneOnce()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation, corpseLater: [(104, EntityUpdateType.Delete)], madeTwiceAt: MadeTick);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false), 0.25);
        TimelineMoments moments = new(timeline) { Playback = playback };
        List<SceneProp> props = [];
        moments.VisionFrameAt(double.NegativeInfinity, MadeTick);
        moments.PropsAt(MadeTick, props);
        IReadOnlyList<SceneRagdoll> hosted = moments.CorpsesAt();

        IReadOnlyList<SceneSound> sounds = DecapitationSounds.Between(hosted, int.MinValue, int.MaxValue, Scripts);

        (hosted.Count(static corpse => corpse.FirstTick == MadeTick), string.Join(",", sounds.Select(static sound => sound.Tick)))
            .ShouldBe((2, "0,105"), "the control: the placeholder and the built corpse both at 105; the first corpse built in the host's first frame, playback tick 0");
    }
}
