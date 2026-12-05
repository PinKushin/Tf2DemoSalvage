using System.Collections.Generic;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What a map load resolves for the demo it is read with.</summary>
public sealed class LoadedMapTests
{
    /// <summary>
    /// **Both teams' crit-boost glows are loaded for any demo** (B903 part 5): <c>CTFPlayer::Precache</c> precaches
    /// <c>critgun_weaponmodel_red</c> and <c>_blu</c> for every player (tf_player.cpp:3034-3035), and nothing else in a demo
    /// names them — the glow is made on the client (tf_player_shared.cpp:7578-7584). Left out, their materials resolved
    /// only when another effect shared them, and a demo with none drew the glow as nothing. The control: the map viewer, with
    /// no demo, wants no system at all.
    /// </summary>
    [Test]
    public void ParticleSystemsUsed_AnyDemo_HasBothTeamsCritGlows()
    {
        GameContent game = GameContent.Open(folder: null, NullLoggerFactory.Instance);
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoWithResource(66, (1, 2, 3)));

        List<string> used = LoadedMap.ParticleSystemsUsed(game, timeline, []);

        (used.Contains("critgun_weaponmodel_red"), used.Contains("critgun_weaponmodel_blu")).ShouldBe((true, true));
        LoadedMap.ParticleSystemsUsed(game, null, []).ShouldBeEmpty();
    }
}
