using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `ValidateModelIndex` at the DRAW (B873 review 6, items 2-3): the scene rewrites a drawn prop's model with the frame's
/// vision flags, and the moment source reads the watcher's `tf_spectate_pyrovision` every frame — no decode.
/// </summary>
public sealed class ValidateModelsWiringTests
{
    private const string Wire = "models/items/ammopack_large.mdl";

    private const string PyroModel = "models/items/ammopack_large_bday.mdl";

    /// <summary>
    /// **The drawn prop takes the override of the frame's flags** (`c_baseanimating.cpp:3194-3196`): its model and its kind
    /// both. The control: the same prop under a frame without Pyrovision keeps its own, and a prop with no choices is left
    /// as it was.
    /// </summary>
    /// <param name="vision">The frame's `g_nLocalPlayerVisionFlags`.</param>
    /// <param name="expected">The model drawn.</param>
    [TestCase(VisionModels.PyroFlag, PyroModel)]
    [TestCase(0, Wire)]
    public void ValidateModels_APickupWithAPyroOverride_IsDrawnByTheFramesFlags(int vision, string expected)
    {
        List<SceneProp> drawn =
        [
            new(1, Wire, SceneModelKind.Studio, default, Vision: new VisionModels(null, PyroModel, null, null, null, null)),
            new(2, Wire, SceneModelKind.Studio, default),
        ];

        MomentScene.ValidateModels(drawn, [], new VisionFrame(vision, vision, new LocalVisionHistory(), new ConVarPlayback()));

        drawn.ShouldSatisfyAllConditions(
            () => drawn[0].ModelPath.ShouldBe(expected),
            () => drawn[0].Kind.ShouldBe(SceneModelKind.Studio),
            () => drawn[1].ModelPath.ShouldBe(Wire, "the control: no choices"));
    }

    /// <summary>
    /// **The moment source reads the watcher's cvar every frame** (`c_tf_player.cpp:8083`; review 6, item 3): a SourceTV
    /// recording's local player is its spectator, so turning `tf_spectate_pyrovision` on between two frames gives the next
    /// frame Pyrovision with no decode, and off takes it away. Review 5 re-decoded the demo instead.
    /// </summary>
    [Test]
    public void VisionFrameAt_TheWatchersCvarChangedBetweenFrames_IsTheNextFramesFlags()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.Weapon(
                ["", Wire],
                new TfWeaponSpec
                {
                    ClassName = SyntheticAnimatingProp.DynamicPropClass,
                    GameRules = true,
                    SourceTv = true,
                    RecorderSlot = SyntheticAnimatingProp.WatcherSlot - 1,
                    WatcherFrames = frame => frame == 0 ? new Dictionary<string, int> { ["m_iTeamNum"] = 1 } : null,
                },
                (0, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null),
                (10, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null)),
            models: new StudioModelFacts(_ => null));
        string? store = "0";
        TimelineMoments moments = new(timeline) { WatcherConVar = name => name == "tf_spectate_pyrovision" ? store : null };

        int before = moments.VisionFrameAt(5d).ShouldNotBeNull().Vision;
        store = "1";
        int after = moments.VisionFrameAt(6d).ShouldNotBeNull().Vision;
        store = "0";
        int again = moments.VisionFrameAt(7d).ShouldNotBeNull().Vision;

        (before, after, again).ShouldBe((0, VisionModels.PyroFlag, 0));
    }
}
