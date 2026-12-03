using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>That <c>MomentScene</c> supplies the <c>ModelGlowColor</c> bind and that it reaches the instance (B903).</summary>
/// <remarks>
/// The last hop, the same shape as `BurnSceneWiringTests`: `ModelGlowColorConformanceTests` proves the values against the
/// engine; this proves production binds a crit-boosted owner's weapon, and only a weapon — `IHasOwner` — since a player
/// or a wearable is never bound and keeps white.
/// </remarks>
public sealed class GlowSceneWiringTests
{
    private const int Owner = 3;

    [TestCase(11, 2, true)]
    [TestCase(11, null, false)]
    [TestCase(12, 2, false)]
    public void Build_APropOwnedByACritBoostedPlayer_ReachesTheInstanceTintedOnlyWhenAWeapon(
        int condition, int? weaponState, bool tinted)
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };
        MomentScene scene = new(models, new ViewmodelScene(), new RecordingLogger());
        SceneProp gun = Gun() with { WeaponState = weaponState };

        scene.Build([Player(condition)], [], default);

        List<ModelInstance> instances = [];

        models.Add([gun], _ => Frames());
        models.Instances([gun], instances);

        instances.ShouldHaveSingleItem().Glow.ShouldBe(tinted ? GlowTint.CritBlue : null);
    }

    private static ScenePlayer Player(int condition) =>
        new(Owner, 0f, 0f, 0f, Team: 3, Health: 300, PlayerClass: 6)
        {
            Conditions = new PlayerConditions(1 << condition, 0, 0, 0, 0),
        };

    /// <summary>A carried weapon with an origin of its own (`OwnedBy`, see `BurnSceneWiringTests.Hat`).</summary>
    private static SceneProp Gun() =>
        new(
            1,
            "models/weapons/w_models/w_minigun.mdl",
            SceneModelKind.Studio,
            new ScenePose { X = 100f, Y = 0f, Z = 0f, Scale = 1f },
            OwnedBy: Owner);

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
