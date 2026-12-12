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
/// <param name="EyeInFogVolume">
/// The main view's `m_fogInfo.m_bEyeInFogVolume` (`DetermineWaterRenderInfo`, `:2672`): the eye in a water fog volume, when
/// `CSimpleWorldView::Draw` sets the volume's fog instead of calling `EnableWorldFog` (`:5766-5781`), as
/// `CUnderWaterView`'s main view does (`:6158-6193`). Only the map's water answers it.
/// </param>
public readonly record struct ViewGates(bool Frozen, bool DrawMonitors, bool Skybox3dVisible, bool EyeInFogVolume = false)
{
    /// <summary>A frame drawn whole: not frozen, monitors drawn, the 3D sky visible, the eye in no fog volume.</summary>
    public static ViewGates Drawn => new(Frozen: false, DrawMonitors: true, Skybox3dVisible: true);
}
