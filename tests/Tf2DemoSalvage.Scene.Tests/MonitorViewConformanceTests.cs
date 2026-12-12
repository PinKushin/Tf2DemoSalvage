using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary><c>CViewRender::DrawOneMonitor</c>'s view setup (`viewrender.cpp:3168-3238`, B511).</summary>
/// <remarks>
/// <c>monitorView = cameraView</c>, then origin, angles and <c>fov</c> from the camera, <c>m_flAspectRatio</c> 1 unless
/// <c>UseScreenAspectRatio()</c>, and with the camera's fog on <c>zFar = GetFogEnd()</c>.
/// </remarks>
public sealed class MonitorViewConformanceTests
{
    private static readonly FreeCamera Main = new()
    {
        Origin = (1f, 2f, 3f), Angles = (10f, 20f, 0f), FieldOfView = 90f, NearZ = 7f, FarZ = 28_000f, Aspect = 16f / 9f,
    };

    private static ScenePointCamera Mirror(bool screenAspect, SceneFog? fog) =>
        new(747, (-1168f, 900f, 78f), (0f, 270f, 0f), 45f, screenAspect, fog);

    [Test]
    public void Camera_BoardwalksMirrorWithItsFog_IsTheCameraSquareAndFarAtTheFogEnd()
    {
        FreeCamera view = MonitorView.Camera(Mirror(false, new SceneFog(192f, 1024f, 0f, 0f, 0f, 1f)), Main);

        (view.Origin, view.Angles, view.FieldOfView, view.Aspect, view.NearZ, view.FarZ)
            .ShouldBe(((-1168f, 900f, 78f), (0f, 270f, 0f), 45f, 1f, 7f, 1024f));
    }

    [Test]
    public void Camera_WithoutFogAndWithTheScreensAspect_KeepsTheMainViewsFarAndAspect()
    {
        FreeCamera view = MonitorView.Camera(Mirror(true, null), Main);

        (view.Aspect, view.FarZ).ShouldBe((16f / 9f, 28_000f));
    }

    private static readonly SceneFog Own = new(192f, 1024f, 0.1f, 0.2f, 0.3f, 1f);

    private static readonly SceneFog World = new(100f, 1100f, 0.4f, 0.5f, 0.6f, 1f);

    private static readonly SceneFog Drawn = new(50f, 500f, 0.7f, 0.8f, 0.9f, 0.5f, Radial: true);

    /// <summary>
    /// The fog the monitor draws through: what the host's walk drew (`DrawOneMonitor`, `viewrender.cpp:3168-3238`), where it
    /// walked, a null there being no fog and not the view's; otherwise, on the timeline, the camera's own or the view's.
    /// The far plane stays the camera's own fog end (`:3207`).
    /// </summary>
    [Test]
    public void Fog_DrawnByTheHostOrNot_IsTheHostsElseTheCamerasElseTheWorlds()
    {
        (MonitorView.Fog(Mirror(false, Own) with { HasDrawnFog = true, DrawnFog = Drawn }, World),
         MonitorView.Fog(Mirror(false, null) with { HasDrawnFog = true }, World),
         MonitorView.Fog(Mirror(false, Own), World),
         MonitorView.Fog(Mirror(false, null), World),
         MonitorView.Camera(Mirror(false, Own) with { HasDrawnFog = true, DrawnFog = Drawn }, Main).FarZ)
            .ShouldBe(((SceneFog?)Drawn, (SceneFog?)null, (SceneFog?)Own, (SceneFog?)World, 1024f));
    }
}
