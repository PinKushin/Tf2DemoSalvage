using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The point-of-view camera is <c>InterpolateViewpoint</c>'s view at the drawn frame's fractional tick (B56).
/// </summary>
/// <remarks>
/// <c>CViewRender</c> builds the view from the local player that <c>InterpolateViewpoint</c> set this frame, so the
/// camera asks the eye source for its viewpoint at the moment being drawn — never for the packet at the whole tick.
/// The stand-in answers the two questions differently so a camera reading the wrong one cannot pass.
/// </remarks>
public sealed class SpectatorViewpointTests
{
    /// <summary>
    /// The angles are his `pl.v_angle`, the recording's local ones (`CalcPlayerView`, `baseplayer_shared.cpp:1592-1604`), and not the view's beside
    /// them, which a taunt that turned him leaves apart (B899).
    /// </summary>
    [Test]
    public void Eye_BetweenTwoPackets_IsTheViewpointAtTheFractionalTick()
    {
        FreeCamera camera = View().Eye(105.5, 1f).ShouldNotBeNull();

        camera.Origin.X.ShouldBe(1055f, 1e-3f);
        camera.Angles.Yaw.ShouldBe(52.75f, 1e-3f);
    }

    [Test]
    public void Chase_OnAPointOfViewDemo_IsTheSameViewpoint()
    {
        // A POV demo's camera is the recorded one whatever the mode (D128, B417), so the chase asks the same question.
        View().Chase(105.5, 1f).ShouldNotBeNull().Origin.X.ShouldBe(1055f, 1e-3f);
    }

    [Test]
    public void Eye_TheSameTickWithANewViewpoint_IsTheNewView()
    {
        // A jump the walk has yet to reach draws another source's view of the target tick, and the walk later lands on
        // that same tick (D284): the frame is a new moment, so the view is computed again rather than handed back.
        Interpolating eyes = new();
        SpectatorView view = new(new RecordingLogger()) { Eyes = eyes };

        view.Eye(105.5, 1f).ShouldNotBeNull().Origin.X.ShouldBe(1055f, 1e-3f);
        eyes.Offset = 300f;

        view.Eye(105.5, 1f).ShouldNotBeNull().Origin.X.ShouldBe(1355f, 1e-3f);
    }

    /// <summary>
    /// The view asks for its viewpoint paused or playing as the frame is, so a host source draws one frame, not a paused
    /// frame released by the camera partway through (Fable, lead, B944 review 1).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Eye_OnAFrame_AsksForTheViewpointPausedOrPlayingAsTheFrameIs(bool interpolating)
    {
        Interpolating eyes = new();
        SpectatorView view = new(new RecordingLogger()) { Eyes = eyes, Interpolating = () => interpolating };

        view.Eye(105.5, 1f);

        eyes.AskedInterpolating.ShouldBe(interpolating);
    }

    /// <summary>
    /// The same tick and viewpoint asked paused after playing is computed again, not handed back (the lead, B944 review 5):
    /// a seek's window asks its last tick playing and the paused landing asks it again, whose observer eyes turn with the
    /// held parent (`RecorderEyeAngles`). Counted by the recorder lookup only a computed view makes; the control is the same
    /// question asked twice playing, which the cache answers.
    /// </summary>
    /// <param name="pausedSecond">Whether the second ask is paused.</param>
    /// <param name="computed">How many views are computed.</param>
    [TestCase(false, 1)]
    [TestCase(true, 2)]
    public void Eye_TheSameTickAskedPausedAfterPlaying_IsComputedAgain(bool pausedSecond, int computed)
    {
        bool interpolating = true;
        Interpolating eyes = new();
        SpectatorView view = new(new RecordingLogger()) { Eyes = eyes, Interpolating = () => interpolating };

        view.Eye(105.5, 1f);
        interpolating = !pausedSecond;
        view.Eye(105.5, 1f);

        eyes.PlayerLookups.ShouldBe(computed);
    }

    private static SpectatorView View() => new(new RecordingLogger()) { Eyes = new Interpolating() };

    /// <summary>A point-of-view demo whose interpolated view moves ten units a tick and whose packets do not.</summary>
    private sealed class Interpolating : IEyeSource
    {
        public bool HasRecordedView => true;

        public int? RecorderEntityIndex => 1;

        public RecordedView? RecordedViewAt(int tick) => new RecordedView { ViewOrigin = (0f, 0f, 0f) };

        /// <summary>Added to every viewpoint's x, so one tick can answer two moments.</summary>
        public float Offset { get; set; }

        /// <summary>What the last viewpoint asked for was paused or playing; null before one was asked.</summary>
        public bool? AskedInterpolating { get; private set; }

        public RecordedView? ViewpointAt(double tick, bool interpolating = true)
        {
            AskedInterpolating = interpolating;
            return new RecordedView { ViewOrigin = (((float)tick * 10f) + Offset, 0f, 0f), ViewAngles = (0f, 7f, 0f), LocalViewAngles = (0f, (float)tick / 2f, 0f) };
        }

        /// <summary>How many times the players of a whole tick were asked for.</summary>
        public int PlayerLookups { get; private set; }

        public IReadOnlyList<ScenePlayer> PlayersAt(int tick)
        {
            PlayerLookups++;
            return [new ScenePlayer(1, 0f, 0f, 0f, SceneTeams.Red, 125, 3)];
        }
    }
}
