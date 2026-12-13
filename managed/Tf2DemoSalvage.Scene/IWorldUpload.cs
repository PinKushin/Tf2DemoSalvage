using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>Somewhere to put a level's world geometry and its textures.</summary>
/// <remarks>
/// **The same seam as <see cref="IModelUpload"/>, for the same reason** (B188, D90). Deciding
/// whether the world needs uploading is not window work — it is a question about a level and what
/// already reached the GPU — but performing the upload needs a device. So the decision moves and the
/// device arrives through an interface, which is what lets the decision be tested with a fake.
///
/// **Every member is something the engine's own renderer owns rather than the client.** Source
/// uploads world geometry at level load through `modelloader`; a game DLL never does it. Ours has to
/// because this viewer IS the engine for that purpose — but the split is kept, so the code that
/// decides is not the code that talks to Direct3D.
///
/// **`HasWorld` and `HasWorldTextures` are questions, not flags to mirror.** A caller keeping its own
/// copy of "did I upload this" is how the same state comes to disagree with the device — which is
/// the whole shape of B196, and the reason `_texturesUploaded` was the ONE piece of this that had to
/// stay a caller's business (a map change invalidates it, and the device cannot know that).
/// </remarks>
public interface IWorldUpload
{
    /// <summary>Whether world geometry is currently resident.</summary>
    public bool HasWorld { get; }

    /// <summary>Whether the world's textures are currently resident.</summary>
    public bool HasWorldTextures { get; }

    /// <summary>Uploads the level's materials and lightmaps.</summary>
    /// <param name="assets">What the map read decoded.</param>
    public void UploadWorldTextures(MapAssets assets);

    /// <summary>Uploads the materials a model loaded after the level appended to the table (D283 group D).</summary>
    /// <param name="assets">The level's assets, grown by <see cref="MapAssets.LoadModel"/> since the last upload.</param>
    public void UploadAppendedWorldTextures(MapAssets assets);

    /// <summary>Uploads the built world geometry.</summary>
    /// <param name="world">The batched vertices.</param>
    public void UploadWorldGeometry(MapWorld world);

    /// <summary>Gives the renderer this map's visibility, or takes it away.</summary>
    /// <param name="culling">The map's culling, or null for a map that cannot be culled.</param>
    /// <remarks>
    /// **Beside the geometry rather than beside the camera, because it belongs to the MAP.** Pairing
    /// one map's face spans with another map's vertex buffer produces runs at plausible offsets into
    /// the wrong geometry — a scrambled map rather than an error — so this is set and cleared in the
    /// same breath as the upload it describes.
    /// </remarks>
    public void SetWorldCulling(WorldCulling? culling);

    /// <summary>Where the map's 3D skybox is anchored, or null when it declares none.</summary>
    /// <param name="skyCamera">The <c>sky_camera</c>'s origin and scale.</param>
    /// <remarks>
    /// **The other half of <see cref="SetWorldCulling"/>** (B152). The cull says which leaves are
    /// the sky room; this says where the camera stands to draw them. One without the other is
    /// either a room nothing draws or a view of nothing.
    /// </remarks>
    public void SetSkyCamera(((float X, float Y, float Z) Origin, float Scale)? skyCamera);

    /// <summary>The map's 2D skybox faces, or empty when its sky would not load.</summary>
    /// <param name="faces">Six textures in <c>SkyboxGeometry</c>'s order.</param>
    /// <remarks>
    /// **All six or none** (B303). A box missing a face shows the clear colour through a hole,
    /// which reads as a rendering fault rather than as a missing asset.
    /// </remarks>
    public void SetSkyFaces(IReadOnlyList<MapTexture?> faces);

    /// <summary>The map's detail props — the grass (B361).</summary>
    /// <param name="props">The detail props, from the <c>dprp</c> game lump.</param>
    /// <param name="rectangles">The sprite dictionary they index.</param>
    /// <param name="sheet">The one material they are all drawn from, or null.</param>
    /// <param name="controller">
    /// The map's <c>env_detail_controller</c> distances, or null when it carries none.
    /// </param>
    /// <param name="models">
    /// The detail model dictionary, one path per entry (B363). Empty for a map whose detail props
    /// are all sprites, which is most of them.
    /// </param>
    /// <remarks>
    /// **Handed over as DATA rather than as geometry**, unlike everything else on this interface. A
    /// detail sprite's quad depends on where the eye is — its alpha is a distance fade and two of
    /// the three orientations turn toward the view — so there is nothing to upload at map load and
    /// the quads are rebuilt when the camera moves.
    ///
    /// **The controller rides with them for the reason <see cref="SetSkyCamera"/> rides with
    /// <see cref="SetWorldCulling"/>**: it is the same map at the same moment, and setting one
    /// without the other draws the new map's grass at the old map's distance. `null` is the
    /// engine's <c>else</c> branch — revert to what the config said — and not "leave it alone".
    /// </remarks>
    public void SetDetailProps(
        IReadOnlyList<BspDetailProp> props,
        IReadOnlyList<BspDetailSprite> rectangles,
        MapTexture? sheet,
        (float FadeStart, float FadeEnd)? controller,
        IReadOnlyList<string> models);

    /// <summary>Points the world at a camera.</summary>
    /// <param name="matrix">The view-projection, row major, sixteen floats.</param>
    /// <param name="surfaceColours">Whether to draw the surface-category view.</param>
    // `heightCut` was a third parameter here until 2026-08-26 (B213). It cut on DEPTH, which is
    // height only under the orthographic projection D98 deleted.
    public void SetCamera(float[] matrix, bool surfaceColours = false);

    /// <summary>Releases the resident world.</summary>
    public void ClearWorld();
}
