namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The main view's far plane, `CViewRender::GetZFar` (`view.cpp:598-622`), which `SetUpViews` puts in `m_View.zFar`
/// (`:633-638`):
/// <code>
/// if ( r_farz.GetFloat() &lt; 1 )
/// {
///     farZ = r_mapextents.GetFloat() * 1.73205080757f;
///     if ( pPlayer &amp;&amp; pPlayer->GetFogParams() &amp;&amp; pPlayer->GetFogParams()->farz &gt; 0 )
///         farZ = pPlayer->GetFogParams()->farz;
/// }
/// else
///     farZ = r_farz.GetFloat();
/// </code>
/// `r_farz` ships -1 and `r_mapextents` 16384 (`:119`, `:126`).
/// </summary>
public sealed class ZFarConformanceTests
{
    /// <summary>16384 · 1.73205080757f in float, as the engine multiplies.</summary>
    private const float MapExtentsFarZ = 16384f * 1.73205080757f;

    [TestCase(-1f, 16384f, null, MapExtentsFarZ)]
    [TestCase(-1f, 16384f, 3000f, 3000f)]
    [TestCase(-1f, 16384f, 0f, MapExtentsFarZ)]
    [TestCase(-1f, 16384f, -1f, MapExtentsFarZ)]
    [TestCase(0.5f, 16384f, 3000f, 3000f)]
    [TestCase(-1f, 1000f, null, 1000f * 1.73205080757f)]
    [TestCase(1f, 16384f, 3000f, 1f)]
    [TestCase(5000f, 16384f, null, 5000f)]
    public void GetZFar_TheConVarsAndTheFogsFarZ_AreTakenInTheEnginesOrder(float farZ, float mapExtents, float? fogFarZ, float expected)
    {
        FreeCamera.GetZFar(farZ, mapExtents, fogFarZ).ShouldBe(expected);
    }

    /// <summary>The shipped convars: the fog's far Z when the host has one, else the map extents' diagonal.</summary>
    [TestCase(null, MapExtentsFarZ)]
    [TestCase(2500f, 2500f)]
    public void MainViewFarZ_AtTheShippedConVars_IsTheFogsElseTheMapExtents(float? fogFarZ, float expected)
    {
        FreeCamera.MainViewFarZ(fogFarZ).ShouldBe(expected);
    }
}
