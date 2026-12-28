using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Which drawn things <c>MomentScene</c> has burn and turn yellow (B336, B1092): `CProxyBurnLevel` and `CProxyUrineLevel`,
/// `c_tf_player.cpp:1825-1978`.
/// </summary>
/// <remarks>
/// The first asks the entity drawn alone, a player or his ragdoll; the second also the player who owns it.
/// `ConditionProxyConformanceTests` has the arithmetic. This proves the delegates are assigned and arrive on the instance: until B1092 a hat burned
/// and the man under it did not, which this file asserted.
/// </remarks>
public sealed class BurnSceneWiringTests
{
    /// <summary>Entity index of the player these fixtures burn.</summary>
    private const int Burning = 3;

    /// <summary>At 0.3 seconds the ramp is at its peak, and past the flame's ten it is out, though the condition holds: clocks do run to 12.27 on `pl_upward_f12`.</summary>
    [TestCase(0.3f, 1f)]
    [TestCase(12.27f, 0f)]
    [TestCase(null, 0f)]
    public void Build_ABurningPlayer_BurnsHisBodyAndNothingHeHas(float? burningFor, float burn)
    {
        ScenePlayer player = Player() with { BurningFor = burningFor };

        Drawn(player, Body()).Burn.ShouldBe(burn, 1e-4f);
        Drawn(player, Carried()).Burn.ShouldBe(0f);
    }

    /// <summary>`C_TFRagdoll::GetBurnStartTime()`: a corpse's own clock, whoever is alive.</summary>
    [Test]
    public void Build_ACorpseThatDiedAlight_Burns()
    {
        SceneProp corpse = Body() with { EntityIndex = RagdollProps.FirstCorpseEntityIndex, CorpseBurningFor = 0.15f };

        Drawn(Player(), corpse).Burn.ShouldBe(0.5f, 1e-4f, "half way up the ramp");
        Drawn(Player(), corpse with { CorpseBurningFor = null }).Burn.ShouldBe(0f);
    }

    /// <summary>
    /// His body and what he owns, in the color of the team he is seen as: a RED spy disguised as BLU is BLU's to everybody but his team and himself,
    /// SourceTV's watcher included, who is on none.
    /// </summary>
    [TestCase(false, SceneTeams.Blu, 6f)]
    [TestCase(true, SceneTeams.Red, 6f)]
    [TestCase(true, SceneTeams.Blu, 7f)]
    [TestCase(true, null, 7f)]
    public void Build_APlayerInJarate_IsYellowWithAllHeHas(bool disguised, int? watcher, float red)
    {
        int worn = (1 << PlayerConditions.Urine) | (disguised ? 1 << PlayerConditions.Disguised : 0);
        ScenePlayer player = Player() with { Conditions = new PlayerConditions(worn, 0, 0, 0, 0), DisguiseTeam = SceneTeams.Blu };

        Drawn(player, Body(), watcher).Urine.ShouldNotBeNull().Red.ShouldBe(red);
        Drawn(player, Carried(), watcher).Urine.ShouldNotBeNull().Red.ShouldBe(red);
        Drawn(Player(), Body(), watcher).Urine.ShouldBe((1f, 1f, 1f), "the control");
    }

    private static ModelInstance Drawn(ScenePlayer player, SceneProp prop, int? watcher = null)
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger());
        ScenePlayer[] players = watcher is { } team ? [player, Player() with { EntityIndex = 5, Team = team }] : [player];
        scene.Build(players, [], default(MomentInfo) with { Recorder = watcher is null ? null : 5 });

        List<ModelInstance> instances = [];
        models.Add([prop], _ => Frames());
        models.Instances([prop], instances);
        return instances.ShouldHaveSingleItem();
    }

    private static ScenePlayer Player() => new(Burning, 0f, 0f, 0f, Team: SceneTeams.Red, Health: 100, PlayerClass: 3);

    private static SceneProp Body() => new(Burning, "models/player/soldier.mdl", SceneModelKind.Studio, new ScenePose { X = 100f, Scale = 1f });

    /// <summary>What he owns and is not hung on him: a bone-merged one draws nothing without his body in the scene.</summary>
    private static SceneProp Carried() =>
        new(1, "models/weapons/w_models/w_scattergun.mdl", SceneModelKind.Studio, new ScenePose { X = 100f, Scale = 1f }, OwnedBy: Burning);

    private static PropModels.ModelFrames Frames() =>
        new(
            [[
                new PropVertex(0f, 0f, 0f, 0f, 0f, 0),
                new PropVertex(1f, 0f, 0f, 1f, 0f, 0),
                new PropVertex(1f, 1f, 0f, 1f, 1f, 0),
            ]],
            new Dictionary<int, (int, int, float)>(),
            [0, 1],
            [false, false]);
}
