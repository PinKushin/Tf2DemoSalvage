using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Logging;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a world upload did, or why it did nothing.</summary>
/// <param name="Uploaded">Whether geometry reached the device this time.</param>
/// <param name="Problem">What went wrong, or null when nothing did.</param>
/// <param name="NeedsReload">The textures must go up again and their pixels were released, so the map has to be read again.</param>
public readonly record struct WorldUpload(bool Uploaded, string? Problem, bool NeedsReload = false);

/// <summary>Gets a level's world onto the device, and points it at a camera.</summary>
/// <remarks>
/// **This was <c>MainForm.ProjectMap</c>** (B188, D90). It reads as a map member and is really an
/// orchestration: decide whether textures are resident, decide whether geometry is, build it if not,
/// and set the camera. None of those decisions needs a window; only the uploads need a device, and
/// they arrive through <see cref="IWorldUpload"/>.
///
/// **Valve does this at level load, in the engine.** `modelloader` uploads world geometry when a map
/// is loaded; `CViewRender::DrawWorldAndEntities` then draws what is already resident rather than
/// checking whether it exists. This viewer has to do the engine's half as well as the client's, so
/// the check exists — but keeping it OUT of the draw path is what stops it becoming a per-frame
/// question about state that only changes per map.
///
/// **The order is load-bearing and is Valve's.** Textures before geometry, because a batch names a
/// material index into the table the texture upload builds; a geometry upload against an empty table
/// draws every surface with the missing-material chequer.
/// </remarks>
public sealed class WorldPresenter(ILogger render)
{
    /// <summary>Whether the resident textures belong to the level currently loaded.</summary>
    /// <remarks>
    /// **The one piece of state a caller must keep, because the device cannot know it.**
    /// <see cref="IWorldUpload.HasWorldTextures"/> answers "are textures resident", which stays true
    /// across a map change — the textures are simply the wrong ones. So this records "resident AND
    /// for THIS level", and a level load clears it.
    ///
    /// That distinction is the shape of B196 from the other side: two pieces of state describing one
    /// fact, where only one of them knows about maps.
    /// </remarks>
    public bool TexturesAreCurrent { get; set; }

    /// <summary>Whether the projection is out of date and the world must be re-aimed.</summary>
    /// <remarks>
    /// **Was `MainForm._worldIsStale`** (B188, D90), set from nine places — a resize, a camera mode
    /// change, a mouse dolly, a drag, a spectator switch, a map load. The window is right to report
    /// those; whether the projection they invalidate is out of date is the projector's own state,
    /// and it sat next to `TexturesAreCurrent` in every respect except where it lived.
    ///
    /// **True on a fresh presenter**, because nothing has been drawn yet. Starting false leaves the
    /// first frame unprojected until something happens to invalidate it — a window that opens blank
    /// and fixes itself when the mouse moves.
    ///
    /// **Read-then-clear is the CALLER's, deliberately.** The stale flag governs two actions — the
    /// map's projection and the moment's rebuild — and only one of them is here. Folding the clear
    /// into <see cref="Project"/> would silently skip the other.
    /// </remarks>
    public bool NeedsProjecting { get; private set; } = true;

    /// <summary>Marks the projection out of date.</summary>
    public void Invalidate() => NeedsProjecting = true;

    /// <summary>Marks the projection current.</summary>
    public void Projected() => NeedsProjecting = false;

    private readonly SkySwitch _sky = new();

    /// <summary>Loads the sky asked for now, when it is another than the one up (B1066, D307). Asked before each frame is drawn.</summary>
    /// <param name="map">The loaded level, or null when none is open.</param>
    /// <param name="upload">The device, or null before one exists.</param>
    /// <param name="chosen">The watcher's choice, or null for none.</param>
    /// <param name="server">The demo's `sv_skyname` as it stands, from its `svc_ServerInfo` on; null before that and with no demo: the map's own name then.</param>
    /// <param name="read">Reads a sky's six faces, or none.</param>
    /// <returns>What to tell the watcher, or null.</returns>
    /// <remarks>With no world up nothing is asked, and what goes up brings the map's own sky with it.</remarks>
    public string? FollowSky(
        LoadedMap? map, IWorldUpload? upload, string? chosen, string? server, Func<string, IReadOnlyList<MapTexture?>> read) =>
        map?.Assets is { } assets && upload is { HasWorld: true } device && !_sky.IsAsked(chosen, server ?? assets.SkyName)
            ? _sky.Follow(chosen, server ?? assets.SkyName, read, device.SetSkyFaces)
            : null;

    /// <summary>Ensures the level is on the device and aimed at a camera.</summary>
    /// <param name="map">The loaded level, or null when none is open.</param>
    /// <param name="upload">The device, or null before one exists.</param>
    /// <param name="view">The view-projection to draw with, row major.</param>
    /// <param name="surfaceColours">Whether to draw the surface-category view.</param>
    /// <param name="viewport">The viewport's size, which the world is BUILT for and so is reported.</param>
    /// <param name="loggers">Where the world build reports what it built.</param>
    /// <returns>What happened, and what to tell the user if it failed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="loggers"/> is null.</exception>
    /// <remarks>
    /// **A `TopDownCamera camera` parameter sat between `upload` and `view` until 2026-08-26**
    /// (D98), documented as "the overhead camera the world is built for". It was passed down to
    /// `LoadedMap.BuildWorld` and from there to `MapWorld.Build`, which **never read it** — a
    /// leftover of the top-down culling that broke the free camera once already. The world is built
    /// in world space; what points it is <paramref name="view"/>, set per frame.
    /// </remarks>
    /// <remarks>
    /// **Nothing to do is a normal answer, not a guard clause worth logging.** A viewer with no map,
    /// no device or a map whose outline is empty is in an ordinary state — the same one it is in
    /// before anything is opened — so it reports neither an upload nor a problem.
    /// </remarks>
    public WorldUpload Project(
        LoadedMap? map,
        IWorldUpload? upload,
        float[] view,
        bool surfaceColours,
        (int Width, int Height) viewport,
        ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(loggers);

        // Stryker disable all : a mutant that empties the guard body leaves 'level' and 'assets'
        // unassigned below (CS0165), and Safe Mode then drops every mutation in this method —
        // B410.
        if (map is not { } level || level.Outline.IsEmpty || upload is null ||
            level.Assets is not { } assets || level.Level.Surfaces.Count == 0)
        {
            return new WorldUpload(Uploaded: false, Problem: null);
        }

        // Stryker restore all

        try
        {
            // **Textures first, and only once per map.** They do not depend on the camera, so a
            // resize needs new vertices and nothing else.
            //
            // **Asks the device as well as the flag.** `TexturesAreCurrent` knows about maps and
            // `HasWorldTextures` knows about the GPU; either can be false on its own — a new level,
            // or a device that lost them — and both have to be true to skip the work.
            // **What was released cannot go up again** (B407): only a failed upload asks twice for one map's textures or
            // world, and the answer then is to read the map again, as the engine rebuilds a texture from its file.
            if (assets.Released && (!TexturesAreCurrent || !upload.HasWorldTextures || !upload.HasWorld))
            {
                return new WorldUpload(Uploaded: false, Problem: "Reloading the map…", NeedsReload: true);
            }

            if (!TexturesAreCurrent || !upload.HasWorldTextures)
            {
                using (render.Time("uploading textures"))
                {
                    upload.UploadWorldTextures(assets);
                }

                TexturesAreCurrent = true;
            }

            // **The camera is a matrix, so a resize is not a rebuild.** The world's vertices are in
            // map coordinates and never move; only the view does. That is what took a viewport
            // change from 0.33 seconds to a 64-byte upload, and it is the reason a free camera or a
            // per-player view can exist at all.
            upload.SetCamera(view, surfaceColours);

            // **Logged because this is the whole cost of a resize**, and a rebuild is not. Counting
            // these against "building the world" lines is what PROVES the geometry survived a
            // viewport change rather than being quietly rebuilt: many camera lines and one build
            // line is the fix working, one of each per resize is not. The viewport size is in both
            // for the same reason — a world built at one size and drawn at another is the defect,
            // and a line naming only the vertex count cannot show it.
            // Stryker disable all : the String mutator wraps the interpolated literal in a
            // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
            // and Safe Mode then drops every mutation in this method — B410.
            render.LogInformation(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"camera set for a {viewport.Width}x{viewport.Height} viewport"));

            // Stryker restore all

            if (upload.HasWorld)
            {
                return new WorldUpload(Uploaded: false, Problem: null);
            }

            MapWorld built;

            using (render.Time("building the world"))
            {
                built = level.BuildWorld(loggers);
            }

            // Stryker disable all : the String mutator wraps the interpolated literal in a
            // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
            // and Safe Mode then drops every mutation in this method — B410.
            render.LogInformation(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"world: {built.Vertices.Count} vertices in {built.Batches.Count} material " +
                    $"batches for a {viewport.Width}x{viewport.Height} viewport"));

            // Stryker restore all

            upload.UploadWorldGeometry(built);

            // **Set from the same `built`, in the same breath as the upload.** The spans describe
            // offsets into the vertex buffer that was just handed over; taking them from anywhere
            // else — an earlier build, another map — would name runs at plausible positions in the
            // wrong geometry.
            WorldCulling? culling = level.Level.Culling(built.FaceSpans);

            upload.SetWorldCulling(culling);

            // **Beside the cull, because the two are halves of one thing** (B152): the cull says
            // WHICH leaves are the sky room and this says where to stand to draw them. Handing
            // over one without the other gives either a room nothing draws or a view of nothing.
            upload.SetSkyCamera(BspEntities.SkyCamera(level.Level.Entities));

            // The 2D sky, loaded with the map's other textures and handed over with them. Empty
            // when any of the six would not resolve, which draws no sky rather than a holed box.
            upload.SetSkyFaces(assets.SkyFaces);
            _sky.LevelInit(assets.SkyName);

            // The grass, handed over as the lump's own data: the quads it becomes depend on where
            // the eye is, so there is nothing to build here (B361).
            upload.SetDetailProps(
                level.Assets?.DetailProps ?? [],
                level.Assets?.DetailSpriteRectangles ?? [],
                level.Assets?.DetailSpriteSheet,
                BspEntities.DetailController(level.Level.Entities),
                level.Assets?.DetailModelNames ?? []);

            // Stryker disable all : the String mutator wraps the interpolated literal in a
            // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
            // and Safe Mode then drops every mutation in this method — B410.
            render.LogInformation(
                "{Message}",
                culling is null
                    ? "world culling unavailable: this map carries no leaf faces or no tree"
                    : string.Create(
                        CultureInfo.InvariantCulture,
                        $"world culling ready over {built.FaceSpans.Count} face spans"));

            // Stryker restore all

            // **Both are on the device now, so their CPU copies have no reader** (B407): a late model's texture pixels, the
            // level's own never having been held (B968). Last, so a failure anywhere above leaves them for the retry. **A late model's tail
            // goes up first, in the same hold of the late load's gate** (review 5, Sonnet, Fable): the walk ahead's client loads on its
            // own thread (B1037), so a tail appended since the textures went up is not on the device, and released bare it would
            // never go up; and with the release made here, at once, the entity models' copies follow it this frame.
            // Not parity: the engine keeps no CPU copy to release, and has no background load to gate against.
            assets.UnderLateGate(() =>
            {
                upload.UploadAppendedWorldTextures(assets);
                assets.ReleaseUploaded();
            });

            return new WorldUpload(Uploaded: true, Problem: null);
        }
        catch (Exception failure) when (
            failure is InvalidOperationException or InvalidDataException or IOException)
        {
            // **The world is released rather than left half-built.** A partial upload draws worse
            // than none: the batches reference a material table the failure interrupted, so every
            // surface lands on the chequer and reads as a texture bug rather than a load failure.
            upload.ClearWorld();
            TexturesAreCurrent = false;

            render.LogWarning(failure, "{Message}", "uploading the textured world");

            return new WorldUpload(Uploaded: false, Problem: "Textures unavailable: " + failure.Message);
        }
    }
}
