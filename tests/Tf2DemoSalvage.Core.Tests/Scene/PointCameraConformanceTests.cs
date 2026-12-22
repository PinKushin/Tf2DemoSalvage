using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary><c>C_PointCamera</c> and the camera <c>CViewRender::DrawMonitors</c> renders into <c>_rt_Camera</c> (B511).</summary>
/// <remarks>
/// **The receive table, `c_point_camera.cpp:18-29`**: FOV, resolution, the fog enable, colour (a <c>color32</c>, RGBA low
/// byte up), start, end, max density and radial flag, <c>m_bActive</c> and <c>m_bUseScreenAspectRatio</c>. The values are
/// <c>koth_boardwalk</c>'s <c>mirror_camera</c> as <c>b511_boardwalk_mirror.dem</c> sends it (`entity-census`): FOV 45,
/// fog on, black, 192 to 1024, max density 1, active, at (-1168 900 78) facing yaw 270.
/// <c>DrawMonitors</c> (`viewrender.cpp:3240-3293`) skips <c>!IsActive() || IsDormant()</c> and draws every other camera
/// into the one target, in list order; <c>C_EntityClassList::Insert</c> prepends (`cliententitylist.h:54-58`), so the
/// earliest-constructed active camera is drawn last and is the one left in the target.
/// </remarks>
public sealed class PointCameraConformanceTests
{
    private const string Camera = "DT_PointCamera";

    private static EntityState Mirror(int index = 747, bool active = true, bool fog = true, float end = 1024f, float? maxDensity = 1f)
    {
        EntityState camera = new(index, 0, 0, PointCameraFeed.ClassName);

        camera.Set("DT_BaseEntity.m_vecOrigin", PropertyValue.FromVector(-1168f, 900f, 78f));
        camera.Set("DT_BaseEntity.m_angRotation", PropertyValue.FromVector(0f, 270f, 0f));
        camera.Set($"{Camera}.m_FOV", PropertyValue.FromFloat(45f));
        camera.Set($"{Camera}.m_bFogEnable", PropertyValue.FromInt(fog ? 1 : 0));
        camera.Set($"{Camera}.m_FogColor", PropertyValue.FromInt(0x00402010));
        camera.Set($"{Camera}.m_flFogStart", PropertyValue.FromFloat(192f));
        camera.Set($"{Camera}.m_flFogEnd", PropertyValue.FromFloat(end));
        if (maxDensity is { } density)
        {
            camera.Set($"{Camera}.m_flFogMaxDensity", PropertyValue.FromFloat(density));
        }
        camera.Set($"{Camera}.m_bFogRadial", PropertyValue.FromInt(0));
        camera.Set($"{Camera}.m_bActive", PropertyValue.FromInt(active ? 1 : 0));
        camera.Set($"{Camera}.m_bUseScreenAspectRatio", PropertyValue.FromInt(0));

        return camera;
    }

    /// <remarks>**Every field <c>DrawOneMonitor</c> reads** (`viewrender.cpp:3168-3238`), the fog colour unpacked as a fog controller's.</remarks>
    [Test]
    public void PointCamera_ForBoardwalksMirrorCamera_ReadsItsOwnTable()
    {
        Mirror().PointCamera().ShouldBe(new ScenePointCamera(
            747, (-1168f, 900f, 78f), (0f, 270f, 0f), 45f, UseScreenAspectRatio: false,
            new SceneFog(192f, 1024f, 0x10 / 255f, 0x20 / 255f, 0x40 / 255f, 1f)));
    }

    /// <remarks>**Fog off means the view's own fog** — <c>DrawOneMonitor</c> touches the fog params only when enabled.</remarks>
    [Test]
    public void PointCamera_WithFogOff_CarriesNoFog()
    {
        Mirror(fog: false).PointCamera().ShouldNotBeNull().Fog.ShouldBeNull();
    }

    /// <remarks>
    /// **Any range is the camera's fog**: <c>DrawOneMonitor</c> copies <c>m_flFogEnd</c> whatever it is
    /// (`viewrender.cpp:3196-3197`), and shaderapi handles an end at or before the start (<c>FogConstants</c>).
    /// </remarks>
    [TestCase(192f)]
    [TestCase(100f)]
    public void PointCamera_AFogEndAtOrBeforeItsStart_IsStillItsFog(float end)
    {
        Mirror(end: end).PointCamera().ShouldNotBeNull().Fog.ShouldNotBeNull().End.ShouldBe(end);
    }

    /// <remarks>
    /// **An unsent <c>m_flFogMaxDensity</c> is 0**: <c>C_PointCamera</c>'s constructor sets only <c>m_bActive</c>,
    /// <c>m_bFogEnable</c> and <c>m_bFogRadial</c> (`c_point_camera.cpp:39-46`), so the density is the zeroed allocation's.
    /// </remarks>
    [Test]
    public void PointCameraFog_WithoutAMaxDensity_IsTheConstructorsZero()
    {
        Mirror(maxDensity: null).PointCameraFog().ShouldNotBeNull().MaxDensity.ShouldBe(0f);
    }

    /// <remarks><c>!IsActive()</c> is skipped; and anything that is not a camera is not one.</remarks>
    [Test]
    public void PointCamera_InactiveOrNotACamera_IsNull()
    {
        Mirror(active: false).PointCamera().ShouldBeNull();
        new EntityState(40, 0, 0, "CBaseDoor").PointCamera().ShouldBeNull();
    }

    /// <remarks>
    /// **Every active, non-dormant camera, newest-constructed first** (`viewrender.cpp:3274-3290`): the walk follows
    /// <c>m_pNext</c> from the head, and <c>Insert</c> put the newest there. So the earliest-constructed is drawn last
    /// and is the one left in the target.
    /// </remarks>
    [Test]
    public void Walk_SeveralCameras_IsEveryActiveNonDormantOneNewestFirst()
    {
        Dictionary<int, EntityState> held = new()
        {
            [10] = Mirror(10),
            [11] = Mirror(11, active: false),
            [12] = Mirror(12),
            [13] = Mirror(13),
        };

        Indices(PointCameraFeed.Walk([11, 13, 12], i => held.GetValueOrDefault(i), _ => false)).ShouldBe([12, 13]);
        Indices(PointCameraFeed.Walk([11, 13, 12], i => held.GetValueOrDefault(i), i => i == 13)).ShouldBe([12]);
        PointCameraFeed.Walk([11], i => held.GetValueOrDefault(i), _ => false).ShouldBeEmpty();
    }

    private static int[] Indices(IReadOnlyList<ScenePointCamera> cameras)
    {
        int[] indices = new int[cameras.Count];

        for (int i = 0; i < indices.Length; i++)
        {
            indices[i] = cameras[i].EntityIndex;
        }

        return indices;
    }

    /// <remarks>
    /// **Construction order is creation, not PVS entry**: a dormant camera re-entering is the same client entity; a
    /// delete then an enter is a new one, at the head of the list.
    /// </remarks>
    [Test]
    public void Sample_AReEnterKeepsOrderAndADeleteRequeues_RecordsOnChange()
    {
        Dictionary<int, EntityState> held = new() { [10] = Mirror(10), [12] = Mirror(12) };
        PointCameraFeed feed = new();

        feed.Observe(10, PointCameraFeed.ClassName, EntityUpdateType.Enter);
        feed.Observe(12, PointCameraFeed.ClassName, EntityUpdateType.Enter);
        feed.Sample(100, i => held.GetValueOrDefault(i), _ => false);
        feed.Observe(10, PointCameraFeed.ClassName, EntityUpdateType.Enter);
        feed.Sample(101, i => held.GetValueOrDefault(i), _ => false);
        feed.Observe(10, PointCameraFeed.ClassName, EntityUpdateType.Delete);
        feed.Observe(10, PointCameraFeed.ClassName, EntityUpdateType.Enter);
        feed.Sample(102, i => held.GetValueOrDefault(i), _ => false);

        feed.Samples.Count.ShouldBe(2);
        Indices(feed.At(101)).ShouldBe([12, 10]);
        Indices(feed.At(102)).ShouldBe([10, 12]);
        feed.At(99).ShouldBeEmpty();
    }
}
