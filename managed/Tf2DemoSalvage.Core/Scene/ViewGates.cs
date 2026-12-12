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
/// <param name="WorldFogDrawn">
/// Whether the main view's frame calls `EnableWorldFog`: <see cref="WorldFogDrawnFor"/> of the map's water at the eye. Under
/// water refracting, that call is `CUnderWaterView::CRefractionView`'s (`:6222-6232`); the main underwater pass itself draws
/// with the volume's fog (`SetFogVolumeState`, `:6182`), so a <see cref="DemoHost.WorldFog"/> then is the refraction's fog,
/// not the main world's.
/// </param>
public readonly record struct ViewGates(bool Frozen, bool DrawMonitors, bool Skybox3dVisible, bool WorldFogDrawn)
{
    /// <summary>A frame drawn whole: not frozen, monitors drawn, the 3D sky visible, the world fog drawn.</summary>
    public static ViewGates Drawn => new(Frozen: false, DrawMonitors: true, Skybox3dVisible: true, WorldFogDrawn: true);

    /// <summary>
    /// `DrawWorldAndEntities`' choice of view (`viewrender.cpp:2652-2718`) as whether it calls `EnableWorldFog`. With the eye
    /// out of any fog volume, the world view does. With cheap water (`if ( info.m_bCheapWater )`, `:2674`) the eye in a volume
    /// is `CSimpleWorldView`, which sets the volume's fog instead (`:5766-5781`), refraction or not. With expensive water it
    /// is `CUnderWaterView` (`:6158-6193`), whose `CRefractionView` calls it (`:6222-6232`) only when `m_bRefract`
    /// (`:2610-2617`).
    /// </summary>
    /// <param name="eyeInFogVolume">`m_fogInfo.m_bEyeInFogVolume`, from `render->GetVisibleFogVolume` (`:2668`).</param>
    /// <param name="cheapWater">`WaterRenderInfo_t::m_bCheapWater`.</param>
    /// <param name="refract">`WaterRenderInfo_t::m_bRefract`.</param>
    public static bool WorldFogDrawnFor(bool eyeInFogVolume, bool cheapWater, bool refract) =>
        !eyeInFogVolume || (!cheapWater && refract);
}
