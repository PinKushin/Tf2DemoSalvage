namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What `CViewRender::RenderView` decides before it draws, from state the host does not hold (<see cref="DemoHost.RenderView"/>).
/// </summary>
/// <param name="Frozen">
/// <c>!m_rbTakeFreezeFrame[eye] &amp;&amp; m_flFreezeFrameUntil &gt; gpGlobals->curtime</c> (`viewrender.cpp:2059`): only the
/// saved freeze texture is drawn, so no monitor, no main view and no 3D sky. The frame that takes the freeze
/// (`m_rbTakeFreezeFrame` set at `:2011-2014`, cleared after its draw at `:2220-2239`) is not frozen: it draws everything.
/// </param>
/// <param name="DrawMonitors">
/// The whole `DrawMonitors` test (`:2074-2077`): `cl_drawmonitors` (`:168`, default 1), `GetDXSupportLevel() &gt;= 70` and
/// no `RENDERVIEW_SUPPRESSMONITORRENDERING` in `whatToDraw`, which the presentation folds into one answer.
/// </param>
/// <param name="Skybox3dVisible">
/// `PreRender3dSkyboxWorld`'s first two tests (`:4845-4850`): <c>(visibility == SKYBOX_3DSKYBOX_VISIBLE || r_3dsky == 2) &amp;&amp;
/// r_3dsky != 0</c>, the visibility `IsSkyboxVisibleFromPoint` of the view origin (`:4775`), which only the map answers.
/// The host adds the local player and `m_skybox3d.area != 255` (`:4852-4860`).
/// </param>
/// <param name="WorldFogCalls">
/// How many times the main view's `DrawWorldAndEntities` calls `EnableWorldFog` this frame (<see cref="WorldFogCallsFor"/>),
/// each normalising the blend's `dirPrimary` in place. The last is the main world pass's; under water refracting the only
/// one is `CUnderWaterView::CRefractionView`'s (`:6222-6232`), as the main underwater pass draws with the volume's fog
/// (`SetFogVolumeState`, `:6182`), so <see cref="DemoHost.WorldFog"/> then is the refraction's fog, not the main world's.
/// </param>
public readonly record struct ViewGates(bool Frozen, bool DrawMonitors, bool Skybox3dVisible, int WorldFogCalls)
{
    /// <summary>A frame drawn whole: not frozen, monitors drawn, the 3D sky visible, one world fog call (no water, no glass).</summary>
    public static ViewGates Drawn => new(Frozen: false, DrawMonitors: true, Skybox3dVisible: true, WorldFogCalls: 1);

    /// <summary>
    /// The `EnableWorldFog` calls of `DrawWorldAndEntities` (`viewrender.cpp:2652-2718`), each view drawn at once by
    /// `AddViewToScene` (`:924-929`), in order:
    /// <list type="bullet">
    /// <item>Cheap water (`if ( info.m_bCheapWater )`, `:2674`): with reflective glass in view
    /// (`IsReflectiveGlassInView`, `:2678`) a `CReflectiveGlassView` then a `CRefractiveGlassView` (`:2680-2686`), both
    /// `CSimpleWorldView`s (`:658`, `:675`, their `Draw` calling `BaseClass::Draw`, `:6329`, `:6394`); then the
    /// `CSimpleWorldView` (`:2689-2691`). Each calls `EnableWorldFog` only with the eye out of a fog volume, else sets the
    /// volume's fog (`:5766-5781`): 3 or 1 calls, or 0.</item>
    /// <item>Expensive water, the eye out (`:2704-2709`): `CAboveWaterView` (`:5899-5964`) draws its `CReflectionView` when
    /// `m_bReflect` (`:5908-5912`, `EnableWorldFog` at `:6011`), its `CRefractionView` when `m_bRefract` (volume fog, `:6060`),
    /// then its world (`:5948`), then a `CIntersectionView` (volume fog, `:6096`): 2 calls with reflection, else 1.</item>
    /// <item>Expensive water, the eye in (`:2711-2717`): `CUnderWaterView` (`:6158-6193`), whose own pass uses the volume's
    /// fog (`:6182`) and whose `CRefractionView` calls it when `m_bRefract` (`:6165-6169`, `:6229-6232`): 1 or 0.</item>
    /// </list>
    /// `m_bCheapWater` is <c>!m_bReflect &amp;&amp; !m_bRefract</c> (`:2641`), and every early return of
    /// `DetermineWaterRenderInfo` leaves the defaults cheap, no reflection, no refraction (`:2493-2495`), so cheap water with
    /// reflection or refraction cannot happen: those inputs are don't-care, and the reflection and refraction are not read.
    /// </summary>
    /// <param name="eyeInFogVolume">`m_fogInfo.m_bEyeInFogVolume`, from `render->GetVisibleFogVolume` (`:2668`).</param>
    /// <param name="cheapWater">`WaterRenderInfo_t::m_bCheapWater` (`:2641`, `:2674`).</param>
    /// <param name="reflect">`WaterRenderInfo_t::m_bReflect` (`:2627`).</param>
    /// <param name="refract">`WaterRenderInfo_t::m_bRefract` (`:2611-2618`).</param>
    /// <param name="reflectiveGlassInView">`IsReflectiveGlassInView( viewIn, glassReflectionPlane )` (`:2678`).</param>
    public static int WorldFogCallsFor(bool eyeInFogVolume, bool cheapWater, bool reflect, bool refract, bool reflectiveGlassInView)
    {
        if (cheapWater && eyeInFogVolume)
        {
            return 0;
        }

        if (cheapWater)
        {
            return reflectiveGlassInView ? 3 : 1;
        }

        if (!eyeInFogVolume)
        {
            return reflect ? 2 : 1;
        }

        return refract ? 1 : 0;
    }
}
