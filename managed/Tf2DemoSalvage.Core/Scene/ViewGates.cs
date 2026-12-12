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
/// Whether the main view calls `EnableWorldFog`, which the presentation folds from the map's water as
/// <c>!eyeInVolume || (expensiveWater &amp;&amp; refract)</c>. `eyeInVolume` is `m_fogInfo.m_bEyeInFogVolume`, set from
/// `render->GetVisibleFogVolume` (`:2668`); `expensiveWater` is the `m_bCheapWater` test that picks the view (`:2704`); `refract`
/// is `m_waterInfo.m_bRefract` (`:2611-2616`). With cheap water the eye in a volume is `CSimpleWorldView`, which sets the volume's
/// fog instead (`:5766-5781`). With expensive water it is `CUnderWaterView`, whose own pass makes no world fog (`:6158-6193`) but
/// whose `CRefractionView` does when it refracts (`:6165-6169`, `:6222-6232`), drawn at once by `AddViewToScene`.
/// </param>
public readonly record struct ViewGates(bool Frozen, bool DrawMonitors, bool Skybox3dVisible, bool WorldFogDrawn)
{
    /// <summary>A frame drawn whole: not frozen, monitors drawn, the 3D sky visible, the world fog drawn.</summary>
    public static ViewGates Drawn => new(Frozen: false, DrawMonitors: true, Skybox3dVisible: true, WorldFogDrawn: true);
}
