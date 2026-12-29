using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What the scene gives the taunt camera and does with it (B1042): the view, what stops it, and the compasses that step it again.</summary>
public sealed class TauntCameraViewTests
{
    private static readonly TauntCameraView Behind = new(new Vector3(-150f, 0f, 10f), (5f, 20f, 0f));

    /// <summary>
    /// `CAM_IsThirdPerson` is the last clause of `LocalPlayerInFirstPersonView` (`c_baseplayer.cpp:1942`), which draws his body and hides
    /// his viewmodel: the mode every such question is asked of.
    /// </summary>
    [Test]
    public void Effective_WhileTheRecordersCameraIsOut_IsThirdPerson()
    {
        SpectatorView view = new(new RecordingLogger()) { Eyes = new Eyes(Behind) };

        (view.Effective(0, CameraMode.FirstPerson), Watching(null).Effective(0, CameraMode.FirstPerson))
            .ShouldBe((CameraMode.ThirdPerson, CameraMode.FirstPerson));
    }

    /// <summary>`OverrideView` adds the offset to the eye's own view and takes the camera's angles (`clientmode_shared.cpp:467-472`), in either mode's camera.</summary>
    [Test]
    public void Eye_WhileTheRecordersCameraIsOut_StandsAtItsOffsetWithItsAngles()
    {
        FreeCamera eye = Watching(null).Eye(0d, 1f)!;
        SpectatorView view = Watching(Behind);

        FreeCamera moved = view.Eye(0d, 1f)!;

        moved.Origin.ShouldBe((eye.Origin.X - 150f, eye.Origin.Y, eye.Origin.Z + 10f));
        moved.Angles.ShouldBe((5f, 20f, 0f));
        view.Chase(0d, 1f, 0d)!.Origin.ShouldBe(moved.Origin);
        view.Observer.LastOrigin.ShouldBe(new Vector3(moved.Origin.X, moved.Origin.Y, moved.Origin.Z), "`m_View` is what is drawn");
    }

    /// <summary>
    /// A door stops the camera's hull at its face, 4 out from the middle, less the hull's half side and `DIST_EPSILON`; where it does not stand
    /// nothing does. No other entity is asked: neither trace's mask has `CONTENTS_MONSTER`, without which `StandardFilterRules`
    /// (`util_shared.cpp:252-257`) refuses all but brush models.
    /// </summary>
    [TestCase(9f, true, 187f - 0.03125f)]
    [TestCase(14f, true, 182f - 0.03125f)]
    [TestCase(14f, false, 400f)]
    public void ForCamera_ADoorBehindHim_StopsTheHull(float half, bool door, float gone)
    {
        TauntCameraTrace trace = FlameTraces.ForCamera(
            RotatedBrushTraceConformanceTests.Level(), door ? [RotatedBrushTraceConformanceTests.Slab(0f, 0f, 0f)] : [], []);

        trace(new Vector3(200f, 0f, 0f), new Vector3(-200f, 0f, 0f), half, debris: false).ShouldBe(gone / 400f, 0.00001f);
        trace(new Vector3(200f, 0f, 0f), new Vector3(-200f, 0f, 0f), half, debris: true).ShouldBe(1f, "a door of a group of its own");
    }

    /// <summary>
    /// Each compass with an entity calls `CalcView` as it paints (`tf_hud_flagstatus.cpp:167-180`): one a team's flag, the carrier's
    /// capture zone alone, none without the panel, the HUD or a flag, or in a kart.
    /// </summary>
    [TestCase("rb", 1, true, 0, 0, 2)]
    [TestCase("r", 1, true, 0, 0, 1)]
    [TestCase("n", 1, true, 0, 0, 1)]
    [TestCase("rr", 1, true, 0, 0, 1)]
    [TestCase("nn", 1, true, 0, 0, 2)]
    [TestCase("rrb", 1, true, 0, 0, 2)]
    [TestCase("", 1, true, 0, 0, 0)]
    [TestCase("rb", 1, true, 1, 0, 1)]
    [TestCase("rb", 1, false, 0, 0, 0)]
    [TestCase("rb", 2, true, 0, 0, 0)]
    [TestCase("rb", 1, true, 0, 1 << (PlayerConditions.HalloweenKart - 64), 0)]
    public void PaintedCompasses_ByTheFlagsAndTheHud_CountsTheOnesWithAnEntity(
        string flags, int gameType, bool drawHud, int carrier, int conditions, int painted)
    {
        ArgumentNullException.ThrowIfNull(flags);
        List<SceneFlag> held = [];
        foreach (char team in flags)
        {
            held.Add(new SceneFlag(
                50 + held.Count, team switch { 'r' => 2, 'b' => 3, _ => 0 }, 0, Disabled: false, VisibleWhenDisabled: false, 0, string.Empty, default, held.Count == 1 ? carrier : 0, 0f));
        }

        HostFrame frame = new(0, Rules: new SceneGameRules(false, 0, false) { GameType = gameType }, Flags: new SceneFlags(held, [new SceneCaptureZone(90, 2, false, default)]));
        ClientEntity local = new ClientEntityList(_ => false).Create(1);
        local.Team = 2;
        local.Conditions = new PlayerConditions(0, 0, conditions, 0, 0);

        TfHudFlagObjectives.PaintedCompasses(frame, local, drawHud).ShouldBe(painted);
    }

    /// <summary>In Mann vs. Machine the bomb's compass is painted while a wave runs (B1235).</summary>
    [TestCase(4, 1)]
    [TestCase(10, 0)]
    public void PaintedCompasses_OfTheBomb_AreByTheRound(int round, int painted)
    {
        HostFrame frame = new(
            0, RoundState: round, Rules: new SceneGameRules(true, 0, false),
            Flags: new SceneFlags([new SceneFlag(50, 3, 0, Disabled: false, VisibleWhenDisabled: false, 0, string.Empty, default, 0, 0f)], []));

        TfHudFlagObjectives.PaintedCompasses(frame, new ClientEntityList(_ => false).Create(1), drawHud: true).ShouldBe(painted);
    }

    /// <summary>The carrier's compass points at a capture zone of his own team, awake and enabled; with none he has no compass at all (`:838-862`).</summary>
    [TestCase(2, false, 1)]
    [TestCase(3, false, 0)]
    [TestCase(2, true, 0)]
    [TestCase(null, false, 0)]
    public void PaintedCompasses_ForTheCarrier_IsHisOwnCaptureZones(int? zone, bool disabled, int painted)
    {
        SceneFlag carried = new(50, 3, 0, Disabled: false, VisibleWhenDisabled: false, 0, string.Empty, default, 1, 0f);
        HostFrame frame = new(
            0,
            Rules: new SceneGameRules(false, 0, false) { GameType = 1 },
            Flags: new SceneFlags([carried], zone is { } team ? [new SceneCaptureZone(90, team, disabled, default)] : []));
        ClientEntity local = new ClientEntityList(_ => false).Create(1);
        local.Team = 2;

        TfHudFlagObjectives.PaintedCompasses(frame, local, drawHud: true).ShouldBe(painted);
    }

    private static SpectatorView Watching(TauntCameraView? camera) => new(new RecordingLogger()) { Eyes = new Eyes(camera) };

    /// <summary>A living recorder, his camera out or not.</summary>
    private sealed class Eyes(TauntCameraView? camera) : IEyeSource
    {
        public bool HasRecordedView => true;

        public int? RecorderEntityIndex => 1;

        public TauntCameraView? ThirdPersonView => camera;

        public RecordedView? RecordedViewAt(int tick) => new() { ViewOrigin = (100f, 200f, 64f), ViewAngles = (0f, 90f, 0f) };

        public IReadOnlyList<ScenePlayer> PlayersAt(int tick) =>
            [new ScenePlayer { EntityIndex = 1, X = 100f, Y = 200f, Team = SceneTeams.Red, LifeState = 0 }];
    }
}
