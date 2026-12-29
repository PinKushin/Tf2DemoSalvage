using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// `ViewDrawScene`'s clear of the main view to the fog colour (`viewrender.cpp:1417-1424`), read before the code:
/// <code>
/// if ( !bDrew3dSkybox &amp;&amp; ( nSkyboxVisible == SKYBOX_NOT_VISIBLE ) &amp;&amp;
///      ( visFlags &amp; IVRenderView::VIEW_SETUP_VIS_EX_RETURN_FLAGS_USES_RADIAL_VIS ) )
/// {
///     nClearFlags |= VIEW_CLEAR_COLOR;
///     SetClearColorToFogColor( );
/// }
/// </code>
/// `SetClearColorToFogColor` (`:754-768`) reads `GetFogColor`'s bytes and, under `HDR_TYPE_INTEGER` only, multiplies each by
/// `LinearToGammaFullRange( GetToneMappingScaleLinear().x )` into an `unsigned char` (<see cref="WorldRenderer.WaterClearColour"/>).
/// No device.
/// </summary>
public sealed class RadialVisFogClearConformanceTests
{
    /// <summary>All three conditions, and each one alone turned off.</summary>
    [TestCase(false, SkyboxVisibility.None, true, true)]
    [TestCase(true, SkyboxVisibility.None, true, false)]
    [TestCase(false, SkyboxVisibility.TwoDimensional, true, false)]
    [TestCase(false, SkyboxVisibility.ThreeDimensional, true, false)]
    [TestCase(false, SkyboxVisibility.None, false, false)]
    public void ClearsMainViewToFog_TheSkyAndRadialVis_AreViewDrawScenesThreeTests(
        bool drew3dSkybox, SkyboxVisibility visible, bool radialVis, bool expected)
    {
        WorldRenderer.ClearsMainViewToFog(drew3dSkybox, visible, radialVis).ShouldBe(expected);
    }

    /// <summary>
    /// `if ( enginetrace->GetPointContents( viewRender.origin ) == CONTENTS_SOLID ) nClearFlags |= VIEW_CLEAR_COLOR;` after the 3D sky (`:2108-2115`, B1210):
    /// solid and nothing besides; not where the main view then draws the 2D sky, which would cover it.
    /// </summary>
    [TestCase(1, true, SkyboxVisibility.ThreeDimensional, true)]
    [TestCase(1, false, SkyboxVisibility.None, true)]
    [TestCase(1, false, SkyboxVisibility.TwoDimensional, false)]
    [TestCase(0, true, SkyboxVisibility.ThreeDimensional, false)]
    [TestCase(1 | 2, true, SkyboxVisibility.ThreeDimensional, false)]
    public void ClearsMainViewInSolid_TheEyesContents_AreSolidAlone(int contents, bool drew3dSkybox, SkyboxVisibility visible, bool expected) =>
        WorldRenderer.ClearsMainViewInSolid(contents, drew3dSkybox, visible).ShouldBe(expected);

    /// <summary>
    /// Amber, 200 100 0: stored as the bytes unscaled; under integer HDR at scale 4 (factor 1.8779) red 375.6 wraps to 119 and
    /// green 187.8 truncates to 187. A colour of null (no fog drawn yet) clears nothing.
    /// </summary>
    [TestCase(1f, false, 200, 100, 0)]
    [TestCase(4f, false, 200, 100, 0)]
    [TestCase(4f, true, 119, 187, 0)]
    public void RadialVisFogClear_TheFogColour_IsSetClearColorToFogColorsBytes(float scale, bool integerHdr, int red, int green, int blue)
    {
        (float Red, float Green, float Blue)? clear =
            WorldRenderer.RadialVisFogClear((200f / 255f, 100f / 255f, 0f), scale, integerHdr);

        clear.ShouldNotBeNull();
        (SrgbTarget.Encode(clear.Value.Red), SrgbTarget.Encode(clear.Value.Green), SrgbTarget.Encode(clear.Value.Blue))
            .ShouldBe((red, green, blue));
    }

    [Test]
    public void RadialVisFogClear_NoFogColour_ClearsNothing()
    {
        WorldRenderer.RadialVisFogClear(null, 1f, integerHdr: false).ShouldBeNull();
    }
}
