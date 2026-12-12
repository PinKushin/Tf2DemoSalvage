using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// B876 session 5l, item 3, on a real recording: a control stun's anim-state branch, through `PlayersAt`.
/// </summary>
/// <remarks>
/// **The specimen** (`b876_control_stun.dem`, lcor; recorded 2026-11-29 on build 11191711 with the TF2 MCP, cp_granary,
/// listen server, POV): a RED Heavy bot stunned by `CTFPlayer::StunPlayer( 4, 0.5, TF_STUN_CONTROLS )` from a VScript.
/// Fourteen searched demos held no `TF_STUN_CONTROLS` tick (session 5k), so this one was authored.
///
/// **The prediction** (*read*, `tf_playeranimstate.cpp:414-417` and the stun branch the Core tests hold): while the
/// player is stunned with `TF_STUN_CONTROLS`, its anim state keeps updating but writes neither the movement nor the aim
/// pose parameters; before and after, it writes them. The control is the same player outside the stun, and the count of
/// stunned ticks (309, *measured* with `control-stun-search`, a probe deleted in D283 group H; finding 118 "Group H,
/// probes" says how to restore it): a run over no stunned ticks asserts nothing.
/// </remarks>
public sealed class ControlStunCorpusTests
{
    private const int StunnedPlayer = 2;

    [Test]
    public void PlayersAt_AControlStunnedPlayer_UpdatesItsAnimStateWithoutWritingTheMovementAndAim()
    {
        DemoTimeline timeline = TimelineCache.For(Corpus.Demo("b876_control_stun"));
        List<ScenePlayer> players = [];
        int stunned = 0;
        int free = 0;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            players.Clear();
            timeline.PlayersAt(tick, players);

            if (players.Find(player => player.EntityIndex == StunnedPlayer) is not { AnimStateUpdates: true } player)
            {
                continue;
            }

            bool controls = player.Conditions.Has(PlayerConditions.Stunned) && player.StunFlags == 2;

            player.AnimStateWritesPose.ShouldBe(!controls, $"tick {tick}, stun flags {player.StunFlags}");
            stunned += controls ? 1 : 0;
            free += controls ? 0 : 1;
        }

        (stunned, free > 0).ShouldBe((309, true));
    }
}
