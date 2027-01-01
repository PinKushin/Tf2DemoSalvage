using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Probe;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>Halloween's dead in recordings TF2 made for it on `koth_lakeside_event` (B1305), played with the installed game: what its own map, attributes and items make of them.</summary>
/// <remarks>Six bots die two seconds apart: with the Bombinomicon, as a zombie, in pieces with it, by plasma with it, by a charged shot with it, and as a zombie. lcor and the game; skips without either.</remarks>
public sealed class CorpusHalloweenDeadTests
{
    /// <summary>The server sent the first zombie in pieces, and both are whole.</summary>
    [Test]
    public void Frames_AZombieSentInPieces_IsWhole() =>
        Dead("b1305hlw").Where(static corpse => corpse.Zombie).Select(static corpse => corpse.Gib).ShouldBe([false, false]);

    /// <summary>The item worn blows up the one shot and the one killed by plasma where they lie, and the charged shot's pieces a second time; the one in pieces at once, once.</summary>
    [Test]
    public void Frames_WearersOfTheBombinomicon_BlowUp()
    {
        List<SceneRagdoll> dead = Dead("b1305bom");

        dead.Count(static corpse => corpse is { Bombinomicon: true, BlownFrom: null }).ShouldBe(4);
        dead.Where(static corpse => corpse.BlownFrom is not null).Select(corpse => (dead[corpse.BlownFrom!.Value].DamageCustom, dead[corpse.BlownFrom.Value].Gib))
            .ShouldBe([(0, false), (SceneRagdoll.PlasmaDamage, false), (SceneRagdoll.ChargedPlasmaDamage, true)]);
    }

    private static List<SceneRagdoll> Dead(string demo)
    {
        string path = Corpus.Demo(demo);
        GameContent game = GameContent.Open(GameInstall.Require(), NullLoggerFactory.Instance);
        List<SceneRagdoll> dead = [];

        foreach ((DemoHost host, _) in HostTicks.Frames(path, game))
        {
            if (host.PlaybackTick >= 900)
            {
                dead = [.. host.Corpses.All];
                break;
            }
        }

        return dead;
    }
}
