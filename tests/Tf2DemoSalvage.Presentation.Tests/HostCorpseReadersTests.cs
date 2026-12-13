using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **Every per-frame corpse reader takes the host's list once it has a frame** (D283 group F, round 6): the death camera and
/// the freeze cam read <see cref="TimelineMoments.CorpsesAt"/>, and a scheduled sound from a corpse the host never built
/// does not play (<see cref="DecapitationSounds.Made"/>).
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

        IReadOnlyList<SceneSound> scheduled = DecapitationSounds.For(timeline.Corpses, Scripts);

        (hosted == playback.Host.Corpses.All).ShouldBeTrue();

        // **The alignment `BurstEffects.AddDecapitationBlood` relies on**: it walks the timeline's corpses by place and
        // spurts only at the drawn body under that place, and the drawn bodies are the host's. So each host corpse stands in
        // the timeline's place for the same creation, the placeholder included, which draws nothing and so bleeds nothing.
        string.Join(",", hosted.Select(static corpse => (corpse.EntityIndex, corpse.FirstTick)))
            .ShouldBe(string.Join(",", timeline.Corpses.Take(hosted.Count).Select(static corpse => (corpse.EntityIndex, corpse.FirstTick))));
        (hosted.Count, hosted[^1].LastTick < hosted[^1].FirstTick).ShouldBe((timeline.Corpses.Count, true), "the placeholder in the timeline's place");
        (ObserverRagdolls.Of(timeline.Corpses, roots, DeadPlayer, MadeTick) is not null,
            ObserverRagdolls.Of(hosted, roots, DeadPlayer, MadeTick) is not null).ShouldBe((true, false));
        (string.Join(",", scheduled.Select(sound => sound.Tick)),
            string.Join(",", scheduled.Where(sound => DecapitationSounds.Made(hosted, sound)).Select(sound => sound.Tick)))
            .ShouldBe(("100,105", "100"));
    }
}
