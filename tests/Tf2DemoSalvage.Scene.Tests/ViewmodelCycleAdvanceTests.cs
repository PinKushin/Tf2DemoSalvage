using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A viewmodel is drawn at the cycle <c>C_BaseViewModel::Interpolate</c> gave it (<c>c_baseviewmodel.cpp:166-221</c>), which
/// the demo player runs, so the prop carries that cycle and the renderer advances nothing.
/// </summary>
public sealed class ViewmodelCycleAdvanceTests
{
    private const int Player = 3;

    /// <remarks>
    /// **Both hands, because the off hand is a second construction site** (a spy's watch, a medic's shield): each prop
    /// carries its own viewmodel's cycle.
    /// </remarks>
    [Test]
    public void Build_TwoHands_DrawEachViewmodelsOwnCycle()
    {
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels
            {
                MainHand = Weapon("models/weapons/v_rocketlauncher.mdl") with { OwnerEntityIndex = Player, Cycle = 0.25f },
                OffHand = Weapon("models/weapons/v_watch_pocket_spy.mdl") with { OwnerEntityIndex = Player, Cycle = 0.75f },
            },
            Player,
            At,
            hands: null,
            heldWeapon: null);

        scene.Props.Select(prop => prop.Pose.Cycle).ShouldBe([0.25f, 0.75f]);
    }

    /// <remarks>
    /// The sequence the demo said arrives at the prop.
    /// </remarks>
    [Test]
    public void Build_AViewmodel_KeepsTheSequenceTheDemoSaid()
    {
        ViewmodelSceneResult scene = new ViewmodelScene().Build(
            new FakeViewmodels
            {
                MainHand = Weapon("models/weapons/v_rocketlauncher.mdl", sequence: 12) with
                {
                    OwnerEntityIndex = Player,
                },
            },
            Player,
            At,
            hands: null,
            heldWeapon: null);

        scene.Props[0].Pose.Sequence.ShouldBe(
            12, "the sequence the wire named, not a substitute");
    }

    private static ViewmodelPlacement At => new(0f, 0f, 0f, 0f, 0f, 0f);

    private static SceneViewmodel Weapon(string path, int sequence = 0) =>
        new(path, sequence, 1f, null, null);

    /// <summary>A viewmodel source that answers with whatever the test set.</summary>
    private sealed class FakeViewmodels : IViewmodelSource
    {
        public SceneViewmodel? MainHand { get; init; }

        public SceneViewmodel? OffHand { get; init; }

        /// <inheritdoc/>
        public SceneViewmodel? MainHandAt(int player) => MainHand;

        /// <inheritdoc/>
        public SceneViewmodel? OffHandAt(int player) => OffHand;
    }
}
