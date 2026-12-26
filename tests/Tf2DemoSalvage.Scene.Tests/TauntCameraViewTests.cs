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
    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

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
    /// The taunt's own trace is of `COLLISION_GROUP_DEBRIS` and passes a building (group 21) and debris; `PositionCamera`'s of
    /// `COLLISION_GROUP_NONE` meets the building (`c_tf_player.cpp:5772`, `cam_thirdperson.cpp:165`). The box stands 270 off, less the hull.
    /// </summary>
    [TestCase(0, true, true)]
    [TestCase(21, true, false)]
    [TestCase(21, false, true)]
    [TestCase(1, false, false)]
    public void ForCamera_AnEntityOfAGroup_StopsTheTraceOfItsGroup(int group, bool debris, bool stops)
    {
        SceneProp prop = new(50, "models/solid.mdl", SceneModelKind.Studio, new ScenePose { X = 300f }, ClassName: "CObjectSentrygun")
        {
            Collision = new SceneCollision(2, 0, group) { Mins = (-30f, -30f, -30f), Maxs = (30f, 30f, 30f) },
        };
        TauntCameraTrace trace = FlameTraces.ForCamera(new ShotWorld(Empty, new HitscanTracers(static _ => null), []), [], [prop]);

        trace(Vector3.Zero, new Vector3(1000f, 0f, 0f), 14f, debris).ShouldBe(stops ? 0.255f : 1f, 0.002f);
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
