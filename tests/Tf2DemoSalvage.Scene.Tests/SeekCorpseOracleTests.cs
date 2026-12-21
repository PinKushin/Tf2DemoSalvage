using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// **A seek draws the corpse playing there drew** (D270): a ragdoll's bodies, simulated client-side from its death
/// (`C_TFRagdoll`, no network state), must stand where a playthrough one frame a tick left them, whatever tick the seek
/// first meets it.
/// </summary>
public sealed class SeekCorpseOracleTests
{
    private const int Death = 90;

    /// <summary>A seek's pre-roll, `FramePresenter.PreRollTicks`.</summary>
    private const int PreRollTicks = 133;

    /// <summary>
    /// A corpse dying at 90, played one frame a tick to each target, against a fresh set meeting it at the target after a
    /// pre-roll of <see cref="PreRollTicks"/> one frame a tick (a seek's), or at the target alone.
    /// </summary>
    [TestCase(150, true)]
    [TestCase(300, true)]
    [TestCase(300, false)]
    public void Seek_ACorpseAliveAtTheTarget_StandsWhereThePlaythroughLeftIt(int target, bool preRoll)
    {
        EntityModelSet played = new() { Geometry = _ => CorpseFixture.Frames() };

        for (int tick = Death; tick <= target; tick++)
        {
            Frame(played, tick);
        }

        EntityModelSet sought = new() { Geometry = _ => CorpseFixture.Frames() };

        for (int tick = preRoll ? System.Math.Max(Death, target - PreRollTicks) : target; tick <= target; tick++)
        {
            Frame(sought, tick);
        }

        int entity = CorpseFixture.Corpse().EntityIndex;
        Vector3 expected = played.Corpses.Roots[entity];
        Vector3 actual = sought.Corpses.Roots[entity];

        played.Corpses.Steps.ShouldBeGreaterThan(0, "the instrument: the playthrough stepped the ragdoll");
        (actual.X, actual.Y, actual.Z).ShouldBe((expected.X, expected.Y, expected.Z));

        // The control: a corpse seeded where the seek met it, not at its death, stands elsewhere.
        EntityModelSet late = new() { Geometry = _ => CorpseFixture.Frames() };
        int met = target - PreRollTicks;

        for (int tick = met; tick <= target; tick++)
        {
            Frame(late, tick, death: met);
        }

        late.Corpses.Roots[entity].ShouldNotBe(expected, "the control: the death moment decides the pose");
    }

    private static void Frame(EntityModelSet models, int tick, int death = Death)
    {
        List<SceneProp> drawn = [CorpseFixture.Corpse() with { FirstTick = death }];
        models.Add(drawn, _ => CorpseFixture.Frames());
        models.CurrentTick = tick;
        models.Instances(drawn, [], seconds: tick * (double)models.IntervalPerTick);
    }
}
