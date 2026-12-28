using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What sends its angles as three numbers, in a real match (B1089).</summary>
public sealed class CorpusSplitAnglesTests
{
    /// <summary>
    /// The ammo boxes the dead of z1800 drop tumble as they fall, so they are drawn at angles of their own. Read as one vector, which such a box
    /// does not send, every one stood at 0, 0, 0.
    /// </summary>
    [Test]
    public void PropsAt_TheAmmoBoxesOfAMatch_StandTurned()
    {
        PlayedDemo played = CorpusPlay.Of(Corpus.Demo("z1800"));
        HashSet<(int Entity, float Pitch, float Yaw, float Roll)> seen = [];

        for (int tick = 200; tick < Math.Min(played.LastTick, 12000) && seen.Count(static box => box is not (_, 0f, 0f, 0f)) < 5; tick += 66)
        {
            seen.UnionWith(played.PropsAt(tick)
                .Where(static prop => prop.ClassName == "CTFAmmoPack")
                .Select(static prop => (prop.EntityIndex, prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll)));
        }

        seen.ShouldNotBeEmpty("the control: somebody died");
        seen.Count(static box => box is not (_, 0f, 0f, 0f)).ShouldBeGreaterThanOrEqualTo(5, $"of {seen.Count} seen");
    }
}
