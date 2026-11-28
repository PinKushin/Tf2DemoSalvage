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

        MomentScene.ValidateModels(drawn, [], new VisionFrame(vision, vision, new ConVarPlayback()));

        drawn.ShouldSatisfyAllConditions(
            () => drawn[0].ModelPath.ShouldBe(expected),
            () => drawn[0].Kind.ShouldBe(SceneModelKind.Studio),
            () => drawn[1].ModelPath.ShouldBe(Wire, "the control: no choices"));
    }

    /// <summary>
    /// **An override whose index the precache lacks is the NULL pointer** (`SetModelByIndex` of an unknown index; B873
    /// review 7, item 7): drawn as "" under the flag, the wire without it.
    /// </summary>
    /// <param name="vision">The frame's flags.</param>
    /// <param name="expected">The model drawn.</param>
    [TestCase(VisionModels.PyroFlag, "")]
    [TestCase(0, Wire)]
    public void ValidateModels_APickupWithAnUnprecachedOverride_IsTheNullPointerUnderTheFlag(int vision, string expected)
    {
        List<SceneProp> drawn = [new(1, Wire, SceneModelKind.Studio, default, Vision: new VisionModels(null, string.Empty, null, null, null, null))];

        MomentScene.ValidateModels(drawn, [], new VisionFrame(vision, vision, new ConVarPlayback()));

        drawn[0].ModelPath.ShouldBe(expected);
    }

    /// <summary>
    /// **An unchanged sample validated to the same model is handed last frame's copy** (B873 review 7, S5): the sample is
    /// cached by its track, so a second frame allocates nothing for it. The control: the next frame without Pyrovision
    /// draws the wire again, and the frame after with Pyro makes a new copy, the old one dropped.
    /// </summary>
    [Test]
    public void ValidateModels_AnUnchangedSampleNextFrame_ReusesItsCopy()
    {
        SceneProp sample = new(1, Wire, SceneModelKind.Studio, default, Vision: new VisionModels(null, PyroModel, null, null, null, null));
        ValidatedProps validated = new();
        VisionFrame pyro = new(VisionModels.PyroFlag, VisionModels.PyroFlag, new ConVarPlayback());

        SceneProp first = Validated(sample, pyro, validated);
        SceneProp second = Validated(sample, pyro, validated);
        SceneProp plain = Validated(sample, new VisionFrame(0, 0, new ConVarPlayback()), validated);
        SceneProp third = Validated(sample, pyro, validated);

        first.ShouldSatisfyAllConditions(
            () => first.ModelPath.ShouldBe(PyroModel),
            () => second.ShouldBeSameAs(first),
            () => plain.ShouldBeSameAs(sample),
            () => third.ShouldNotBeSameAs(first));
    }

    private static SceneProp Validated(SceneProp sample, VisionFrame frame, ValidatedProps validated)
    {
        List<SceneProp> drawn = [sample];
        MomentScene.ValidateModels(drawn, [], frame, validated);
        return drawn[0];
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

        int before = moments.VisionFrameAt(4d, 5d).ShouldNotBeNull().Vision;
        store = "1";
        int after = moments.VisionFrameAt(5d, 6d).ShouldNotBeNull().Vision;
        store = "0";
        int again = moments.VisionFrameAt(6d, 7d).ShouldNotBeNull().Vision;

        (before, after, again).ShouldBe((0, VisionModels.PyroFlag, 0));
    }

    /// <summary>
    /// **An event in a skip's first read loop finds the render before the skip, which the recording does not hold** (B873
    /// review 11, item 9, superseding review 10's 0): a reload's loading plaque renders twice with the old local player
    /// before rendering stops (`SCR_BeginLoadingPlaque`, engine.dll `0x1800e9ba0`), so the moment source answers none and
    /// the caller takes the flags it held — even where the frame drawn at the same tick has Pyro. A timeline with no facts
    /// answers none too.
    /// </summary>
    [Test]
    public void VisionHeardInSkip_AnEventInTheFirstReadLoop_IsLeftToTheCaller()
    {
        byte[] demo = SyntheticAnimatingProp.Weapon(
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
                (10, 1, new[] { 0.5f, 0.5f }, (float?)null, (int?)null));
        TimelineMoments moments = new(DemoTimeline.Build(demo, models: new StudioModelFacts(_ => null)))
        {
            WatcherConVar = name => name == "tf_spectate_pyrovision" ? "1" : null,
        };

        SceneGameEvent fired = new(5, "player_death", new Dictionary<string, object?>(), new Dictionary<int, Tf2DemoSalvage.Core.Net.PlayerInfo>()) { Read = 0 };

        (moments.VisionHeardInSkip(fired, null), moments.VisionFrameAt(4d, 5d)?.Vision, new TimelineMoments(DemoTimeline.Build(demo)).VisionHeardInSkip(fired, null))
            .ShouldBe(((int?)null, VisionModels.PyroFlag, (int?)null));
    }
}
