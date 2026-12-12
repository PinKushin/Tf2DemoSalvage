namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What `CViewRender::RenderView` decides before it draws, from state the host does not hold (<see cref="DemoHost.RenderView"/>).
/// </summary>
/// <param name="Frozen">
/// `m_flFreezeFrameUntil &gt; gpGlobals->curtime` (`viewrender.cpp:2059-2067`): only the saved freeze texture is drawn, so no
/// monitor, no main view and no 3D sky.
/// </param>
/// <param name="DrawMonitors">`cl_drawmonitors` (`:168`, default 1), which gates `DrawMonitors` alone (`:2074-2081`).</param>
/// <param name="Skybox3dVisible">
/// `PreRender3dSkyboxWorld`'s first two tests (`:4845-4850`): <c>(visibility == SKYBOX_3DSKYBOX_VISIBLE || r_3dsky == 2) &amp;&amp;
/// r_3dsky != 0</c>, the visibility `IsSkyboxVisibleFromPoint` of the view origin (`:4775`), which only the map answers.
/// The host adds the local player and `m_skybox3d.area != 255` (`:4852-4860`).
/// </param>
public readonly record struct ViewGates(bool Frozen, bool DrawMonitors, bool Skybox3dVisible);
