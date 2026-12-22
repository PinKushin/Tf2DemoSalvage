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
/// **A corpse the client never built is nobody's death camera, sound or gib** (D283 group F, round 6): the readers of
/// <see cref="DemoMoments.Corpses"/>, over a host whose frame was slower than the tick rate.
/// </summary>
/// <remarks>
/// **Read from published source.** `C_TFRagdoll::OnDataChanged` runs once a client frame, for what the entity list holds at
/// its end (`cdll_client_int.cpp:2020-2041`), and is where the ragdoll is made and `TFPlayer.Decapitated` emitted
/// (`c_tf_player.cpp:1239-1245`). A frame slower than the tick rate reads several ticks, so a corpse made and deleted
/// inside one is never made: no body, no death camera on it, no sound. Each control plays the same demo a tick a frame,
/// which makes it.
/// </remarks>
public sealed class HostCorpseReadersTests
{
    private const int Soldier = 3;
    private const int DeadPlayer = 2;
    private const int Decapitation = 20;
    private const int MadeTick = 105;

    /// <summary>The first corpse goes at 104; a second is made at 105 and deleted at 106.</summary>
    private static readonly (int, EntityUpdateType)[] MadeAndDeleted =
        [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter), (MadeTick + 1, EntityUpdateType.Delete)];

    private static readonly Dictionary<string, SoundScriptEntry> Scripts = new()
    {
        [DecapitationSounds.Name] = new SoundScriptEntry(
            DecapitationSounds.Name, 1, new SoundRange(1f, 1f), new SoundRange(100f, 100f), new SoundRange(75f, 75f), ["player/flow.wav"]),
    };

    private static DemoPlayback Playback(byte[] demo, double snapshotSeconds = 0.25) => new(
        SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
        _ => new ClientEntityList(_ => false), snapshotSeconds);

    /// <summary>The corpses of a client that ran the frames given and no other.</summary>
    private static IReadOnlyList<SceneRagdoll> CorpsesOver(byte[] demo, params int[] frames)
    {
        DemoMoments moments = Hosted.On(demo, Playback(demo));

        foreach (int frame in frames)
        {
            moments.Run(frame, playing: true);
        }

        moments.Corpses.ShouldBeSameAs(moments.Playback.Host.Corpses.All);
        return moments.Corpses;
    }

    /// <summary>The corpses of one frame over 105 and 106, and of a frame at each.</summary>
    private static (IReadOnlyList<SceneRagdoll> Slow, IReadOnlyList<SceneRagdoll> EachTick) Both(byte[] demo) =>
        (CorpsesOver(demo, MadeTick - 1, MadeTick + 1), CorpsesOver(demo, MadeTick - 1, MadeTick, MadeTick + 1));

    /// <summary>
    /// **A corpse made and deleted inside one frame is a placeholder**: it keeps its place in the list, and gets no death
    /// camera and no sound. The control: a client that ran 105 alone made it, and both follow.
    /// </summary>
    [Test]
    public void Corpses_ACorpseMadeAndDeletedInsideOneHostFrame_GetsNoDeathCameraAndNoSound()
    {
        (IReadOnlyList<SceneRagdoll> slow, IReadOnlyList<SceneRagdoll> eachTick) =
            Both(SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, damageCustom: Decapitation, corpseLater: MadeAndDeleted));
        Dictionary<int, Vector3> roots = [];

        slow.Select(static corpse => corpse.EntityIndex).ShouldBe(eachTick.Select(static corpse => corpse.EntityIndex), "the placeholder in its place");
        (slow.Count, slow[^1].LastTick < slow[^1].FirstTick, eachTick[^1].LastTick < eachTick[^1].FirstTick).ShouldBe((2, true, false));
        (ObserverRagdolls.Of(eachTick, roots, DeadPlayer, MadeTick) is not null, ObserverRagdolls.Of(slow, roots, DeadPlayer, MadeTick) is not null)
            .ShouldBe((true, false));
        (DecapitationSounds.For(eachTick, Scripts).Count, DecapitationSounds.For(slow, Scripts).Count).ShouldBe((2, 1));
    }

    /// <summary>
    /// **A corpse the client never built is still the player's death** (D283 group F, round 7 review, freeze callouts): the
    /// server killed him, so his respawn purged the first death's spawned gibs (`ClientPlayerRespawn`,
    /// `c_tf_player.cpp:7994`), and the freeze cam's callouts point at none (`tf_hud_freezepanel.cpp:757-758`). The placeholder
    /// carries the ragdoll's networked player and feign death, so the walk finds that death. The control: the first corpse's
    /// head is still simulated, which a walk that skipped the second death would find.
    /// </summary>
    [Test]
    public void SpawnedGibs_AfterADeathTheHostNeverBuilt_AreNone()
    {
        IReadOnlyList<SceneRagdoll> hosted = CorpsesOver(
            SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, damageCustom: Decapitation, corpseLater: MadeAndDeleted), MadeTick - 1, MadeTick + 1);
        Dictionary<int, Vector3> heads = new() { [RagdollProps.GibEntityIndex(0, 0)] = Vector3.One };

        string Gibs(IReadOnlyList<SceneRagdoll> corpses) =>
            string.Join(",", ObserverRagdolls.SpawnedGibs(corpses, DeadPlayer, MadeTick + 2, heads).Select(static gib => gib.Index));

        Gibs([hosted[0]]).ShouldBe("0", "the control: the first death's head is found alone");
        Gibs(hosted).ShouldBeEmpty();
        (hosted[^1].LastTick < hosted[^1].FirstTick, hosted[^1].PlayerIndex, hosted[^1].FeignDeath)
            .ShouldBe((true, (int?)DeadPlayer, false), "the placeholder, as the packet made it");
    }

    /// <summary>
    /// **A corpse's player is resolved at the frame's data-change events** (D283 group F, rounds 7 and 8): `m_hPlayer` is an
    /// `EHANDLE`, looked up when it is used, which a built corpse does in `CreateTFRagdoll` after every packet of the frame
    /// (`c_tf_player.cpp:681-930`, `cdll_client_int.cpp:2194`). The dead player is gone at 104 or 105 and comes back in a
    /// second packet a tick later, and the corpse is deleted at 106. A frame that reads both ticks has him back; one that
    /// reads 105 alone has him only when he returned by then.
    /// </summary>
    /// <param name="returns">The tick he returns at.</param>
    /// <param name="eachTick">His index in the corpse of a client that ran 105 alone.</param>
    [TestCase(MadeTick, DeadPlayer)]
    [TestCase(MadeTick + 1, null)]
    public void Corpses_ACorpseWhosePlayerReturns_ResolvesHimAtTheEndOfItsFrame(int returns, int? eachTick)
    {
        (IReadOnlyList<SceneRagdoll> slow, IReadOnlyList<SceneRagdoll> single) = Both(SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation, playerHandle: true, ownerReturnsAt: returns, corpseLater: MadeAndDeleted));

        (single[^1].LastTick < single[^1].FirstTick, single[^1].PlayerIndex).ShouldBe((false, eachTick), "the control: built");
        (slow[^1].LastTick < slow[^1].FirstTick, slow[^1].PlayerIndex).ShouldBe((true, (int?)DeadPlayer));
    }

    /// <summary>
    /// **A feign death the client never built stays a feign death** (D283 group F, round 8, Fable): the placeholder keeps the
    /// `m_bFeignDeath` its creating packet carried (`CorpseFeed._madeAs`), which the gib walk reads to know whether its
    /// player respawned since (`RagdollProps.ThrowsPieces`, `c_tf_player.cpp:1070`, `:1102`).
    /// </summary>
    [Test]
    public void Corpses_AFeignDeathTheHostNeverBuilt_KeepsItsFeignDeath()
    {
        (IReadOnlyList<SceneRagdoll> slow, IReadOnlyList<SceneRagdoll> eachTick) = Both(SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation, feignDeath: true, corpseLater: MadeAndDeleted));

        (eachTick[^1].LastTick < eachTick[^1].FirstTick, eachTick[^1].FeignDeath).ShouldBe((false, true), "the control: built, a feign death");
        (slow[^1].LastTick < slow[^1].FirstTick, slow[^1].FeignDeath).ShouldBe((true, true));
    }

    /// <summary>
    /// **A jump waiting on the walk waits for the whole host frame** (D283 group F, rounds 8 and 9; D270, D284): the walk runs
    /// on its own thread, so it can reach the target between two readers of one frame. A later run of the same frame must not
    /// land it; the next frame does, and so does the next pre-roll frame of a seek, which poses one playthrough frame per tick
    /// inside one host frame of the viewer's (`MomentPresenter.NextPreRollFrame`).
    /// </summary>
    /// <param name="preRoll">Whether the next frame is a pre-roll's rather than the viewer's.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Run_AJumpTheWalkReachesMidFrame_WaitsForTheNextFrame(bool preRoll)
    {
        const int Target = 125;
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, damageCustom: Decapitation,
            corpseLater: [(104, EntityUpdateType.Delete), (MadeTick, EntityUpdateType.Enter)], turnsLater: [(130, 0f)]);
        using DemoPlayback playback = Playback(demo, snapshotSeconds: 0);
        int jumps = 0;
        DemoMoments moments = Hosted.On(demo, playback);
        moments.Jumps = () => jumps;
        moments.Run(MadeTick - 1, playing: true);
        playback.WalkFrame().ShouldBeTrue("the control: the walk is under way");
        int stood = playback.Host.PlaybackTick;

        // The frames open through the presenter, as `FrameSequence.Run` opens them, so its call to the source is held too.
        MomentPresenter presenter = new(
            new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = moments,
        };
        presenter.HostFrame(open: true);
        jumps++;
        moments.Run(Target, playing: true);
        playback.Host.PlaybackTick.ShouldBe(stood, "the control: it waits");

        while (playback.WalkFrame())
        {
            // The walk, to `dem_stop`: past the target, so a run that asks again lands it.
        }

        moments.Run(Target, playing: true);
        playback.Host.PlaybackTick.ShouldBe(stood, "the host is untouched for the rest of the frame");

        if (preRoll)
        {
            presenter.NextPreRollFrame();
        }
        else
        {
            presenter.HostFrame(open: false);
            presenter.HostFrame(open: true);
        }

        moments.Run(Target, playing: true);
        presenter.HostFrame(open: false);
        playback.Host.PlaybackTick.ShouldBe(Target);
    }

    /// <summary>
    /// **A corpse made, released and made again in one frame sounds once, the second's** (D283 group F, round 7, Fable): the
    /// first serial is released before its `OnDataChanged` (`c_baseentity.cpp:986`), a placeholder in the slot at the frame's
    /// tick, and the second serial is made there and emits `TFPlayer.Decapitated` (`c_tf_player.cpp:1245`). Both start at
    /// the same slot and tick, so a placeholder there must not drop the built one's sound.
    /// </summary>
    [Test]
    public void For_ACorpseRemadeInOneFrame_SoundsTheBuiltOneOnce()
    {
        IReadOnlyList<SceneRagdoll> hosted = CorpsesOver(
            SyntheticPlayer.DemoOfACorpse(
                Soldier, string.Empty, damageCustom: Decapitation, corpseLater: [(104, EntityUpdateType.Delete)], madeTwiceAt: MadeTick),
            MadeTick);

        (hosted.Count(static corpse => corpse.FirstTick == MadeTick), string.Join(",", DecapitationSounds.For(hosted, Scripts).Select(static sound => sound.Tick)))
            .ShouldBe((2, "100,105"), "the control: the placeholder and the built corpse both at 105; the first corpse built at 100");
    }
}
