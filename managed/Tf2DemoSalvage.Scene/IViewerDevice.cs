using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene;

/// <summary>The device as the viewer's presenters drive it (D214): declared here, implemented by Render's device.</summary>
/// <remarks>
/// **So a presenter can hand the device what it decided, and the window names neither the decision nor its types**
/// [no engine counterpart: the engine's renderer is reached through `IVRenderView` and `IMaterialSystem`, which game
/// code holds directly]. The settings a new device is given, and the frame: the view's setup beside the camera, what
/// the pose culls against, and the draw.
/// </remarks>
public interface IViewerDevice
{
    /// <summary>`mat_vsync`.</summary>
    public bool VerticalSync { get; set; }

    /// <summary>`mat_phong`.</summary>
    public bool Phong { get; set; }

    /// <summary>`cl_drawmonitors`.</summary>
    public bool DrawMonitors { get; set; }

    /// <summary>`mat_disable_bloom`.</summary>
    public bool DisableBloom { get; set; }

    /// <summary>`mat_picmip`, or null where nobody states it (B1262).</summary>
    public int? PicMip { get; set; }

    /// <summary>`mat_colorcorrection` (B1253).</summary>
    public bool ColorCorrects { get; set; }

    /// <summary>Valve's <c>r_lightmap_bicubic</c>: bicubic lightmap reads (B679).</summary>
    public bool BicubicLightmap { get; set; }

    /// <summary>Valve's <c>mat_filterlightmaps</c>: lightmaps blended between their luxels (B1084).</summary>
    public bool FilterLightmaps { get; set; }

    /// <summary>Valve's <c>r_glint_alwaysdraw</c> and <c>r_glint_procedural</c>: how an eye's glint is made (B725).</summary>
    public GlintSwitches EyeGlint { get; set; }

    /// <summary>Valve's <c>mat_bumpmap</c>: whether bump maps are read at all (B720).</summary>
    public bool BumpMap { get; set; }

    /// <summary>`mat_force_tonemap_scale`; zero is the automatic exposure.</summary>
    public float ForceToneMapScale { get; set; }

    /// <summary>`r_shader_srgb`: 1 makes the height-fog colour `pow 2.2` rather than the sRGB decode.</summary>
    public int ShaderSrgb { get; set; }

    /// <summary>`cl_drawhud`.</summary>
    public bool DrawHud { get; set; }

    /// <summary>`mat_queue_mode`: 0 draws on the game thread, 2 on a render thread, -1 the engine's default for this machine.</summary>
    public int QueueMode { get; set; }

    /// <summary>`r_3dsky`.</summary>
    public int Draw3dSky { get; set; }

    /// <summary>`cl_detaildist`.</summary>
    public float DetailDistance { get; set; }

    /// <summary>`cl_detailfade`.</summary>
    public float DetailFadeWidth { get; set; }

    /// <summary>The local player's `GetFOVDistanceAdjustFactor()`, dividing the detail fade (`detailobjectsystem.cpp:2813-2825`).</summary>
    public float DetailFovFactor { get; set; }

    /// <summary>`gpGlobals->curtime` at the moment drawn, in seconds: the clock every time-driven material proxy reads (B914).</summary>
    public double ProxySeconds { get; set; }

    /// <summary>The shader API's `CurrentTime()`, wall time held while the viewer is paused: water's `$scroll1`/`$scroll2` (B916).</summary>
    public double ShaderSeconds { get; set; }

    /// <summary>Whether a map's world is on the device.</summary>
    public bool HasWorld { get; }

    /// <summary>What the server says of the map's areas (B1214), or null for the whole view; set before the camera, whose cull reads it.</summary>
    public AreaState? AreaState { get; set; }

    /// <summary>What the map's occluders are asked by (B1229); set before the camera too.</summary>
    public Occlusion Occlusion { get; set; }

    /// <summary>The fog in force this frame (B139).</summary>
    public SceneFog? WorldFog { get; set; }

    /// <summary>The fog colour the main view clears to where `ViewDrawScene` clears to fog (`viewrender.cpp:1417-1424`), or null.</summary>
    public (float Red, float Green, float Blue)? ClearFogColor { get; set; }

    /// <summary>The 3D sky's fog this frame.</summary>
    public SceneFog? SkyFog { get; set; }

    /// <summary>The `point_camera`s the monitors render this frame, in `DrawMonitors`' order; the last is left in the target.</summary>
    public IReadOnlyList<ScenePointCamera> MonitorCameras { get; set; }

    /// <summary>The tonemap controller's state this frame.</summary>
    public SceneTonemap Tonemap { get; set; }

    /// <summary>The map's color tables this frame, with their weights (B1253).</summary>
    public ColorCorrectionDraw ColorCorrection { get; set; }

    /// <summary>Whether the bloom amount holds this frame, the viewer being paused, and the landing it is paused on (D279, B915).</summary>
    public BloomHold BloomHold { get; set; }

    /// <summary>Game time the exposure walks by this frame (B514).</summary>
    public float ExposureSeconds { get; set; }

    /// <summary>The followed player, whose change resets the exposure.</summary>
    public int? ObserverTarget { get; set; }

    /// <summary>How this frame's 3D view is drawn: as ever, taken for a freeze frame, or the held frame instead (B738).</summary>
    public FreezeFrameDraw FreezeFrame { get; set; }

    /// <summary>Sets the frame's camera: the projection and the cull volume come from the one thing.</summary>
    /// <param name="camera">The camera.</param>
    /// <param name="surfaceColours">Whether the surface-colour view is on.</param>
    public void SetCamera(FreeCamera camera, bool surfaceColours = false);

    /// <summary>
    /// What the view <see cref="SetCamera"/> last culled decided this frame's render draws: the freeze frame, `cl_drawmonitors`,
    /// the 3D sky's visibility from its eye and the world fog calls its water plan makes (D283 group B).
    /// </summary>
    public ViewGates ViewGates { get; }

    /// <summary>
    /// Culls the monitor views <see cref="MonitorCameras"/> names, riding on the view <see cref="SetCamera"/> last culled: after
    /// the host's render, whose `DrawMonitors` decides them, and before the pose, which collates over them.
    /// </summary>
    public void CullMonitors();

    /// <summary>Waits for the frame in flight, if one is (`mat_queue_mode 2`): called after the pose and before the effects,
    /// because the particles, decals and lightmaps hand the device what the draw reads in place, while
    /// <see cref="SetCamera"/> writes its own view half and the pose its own pose half, so both overlap the draw (B581
    /// rung 3, finding 98 §9). Free in mode 0.</summary>
    public void FinishDrawBeforeEffects();

    /// <summary>Frames handed to the draw so far: the pose writes a new half only after one was handed (B581 rung 3,
    /// `PoseHalves`), as the engine's `EndFrame` flips its queued context once per hand-off (finding 99 §2).</summary>
    public long HandOffs { get; }

    /// <summary>The parts of the last <see cref="SetCamera"/>, in stopwatch ticks, each timed inside it where it ran (B243).</summary>
    public IReadOnlyList<(string Part, long Ticks)> SetCameraParts { get; }

    /// <summary>The frustum of the camera last set: the one the world cull and the draw use.</summary>
    public ViewFrustum Frustum { get; }

    /// <summary>The views' leaf lists the scene collates its renderables over (B254, B262).</summary>
    public RenderableViews Views { get; }

    /// <summary>The eye of the camera last set, or null before one is.</summary>
    public (float X, float Y, float Z)? Eye { get; }

    /// <summary>The view a static prop's screen fade is measured in, or null.</summary>
    public ScreenFadeView? ScreenView { get; }

    /// <summary>
    /// Whether a monitor view can draw this frame — `cl_drawmonitors` on and a world material binding `_rt_Camera` — so the
    /// models only it draws (the first-person player, B511) are worth posing.
    /// </summary>
    public bool DrawsMonitor { get; }

    /// <summary>The recorder's screen overlay this frame, or null.</summary>
    public ScreenOverlayMaterial? ScreenOverlay { get; set; }

    /// <summary>Models a monitor view force-draws though the main view does not (B511).</summary>
    public IReadOnlyList<ModelInstance> MonitorOnlyModels { get; set; }

    /// <summary>
    /// Each water view's renderables, in the order of <see cref="RenderableViews.Water"/> from <see cref="Views"/>: indices
    /// into the models <see cref="DrawScene"/> is handed, at the view's own leaf place and size bucket (B711).
    /// </summary>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> WaterViewEntries { get; set; }

    /// <summary>
    /// Each monitor view's own renderables, in the order of <see cref="RenderableViews.Monitors"/>: indices into the models
    /// <see cref="DrawScene"/> is handed (B711, B715). A monitor past the end was not collated by the scene, and draws the main
    /// view's models.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> MonitorViewEntries { get; set; }

    /// <summary>Draws the frame: the device's `DrawFrame`, with its two retired channels (the flat fill, the flat markers) empty.</summary>
    /// <param name="red">The background's red.</param>
    /// <param name="green">The background's green.</param>
    /// <param name="blue">The background's blue.</param>
    /// <param name="mapLines">World-space debug lines: `mat_leafvis` (D95).</param>
    /// <param name="models">The moment's model instances.</param>
    /// <param name="viewmodels">The viewmodel pass's instances.</param>
    /// <param name="viewmodelCamera">The viewmodel's own camera matrix, or null to draw none.</param>
    /// <param name="vgui">The frame's VGUI, or null.</param>
    public void DrawScene(
        float red,
        float green,
        float blue,
        IReadOnlyList<((float X, float Y, float Z) From, (float X, float Y, float Z) To)> mapLines,
        IReadOnlyList<ModelInstance>? models,
        IReadOnlyList<ModelInstance>? viewmodels,
        float[]? viewmodelCamera,
        VguiDrawList? vgui);
}
