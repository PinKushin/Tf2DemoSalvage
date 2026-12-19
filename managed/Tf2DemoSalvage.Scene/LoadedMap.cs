using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Logging;

namespace Tf2DemoSalvage.Scene;

/// <summary>A map, read and ready to draw.</summary>
/// <remarks>
/// **This is the domain half of <c>MainForm.ReadMap</c> and <c>ProjectMap</c>** (B188, D90). What
/// stayed behind is what genuinely needs a window: uploading to a device, and saying so in a status
/// line.
///
/// **Textures failing costs the textures, not the map**, which is why <see cref="Assets"/> is
/// nullable and <see cref="Problem"/> exists. A map whose content will not load still draws its
/// outline, still reports where every player stood, and says what went wrong — the salvage case this
/// project is for (D5). A map whose FACES will not read is a different thing and throws, because
/// continuing past that produces a black world rather than an error.
/// </remarks>
public sealed class LoadedMap
{
    private LoadedMap(
        MapOutline outline,
        MapLevel level,
        MapAssets? assets,
        LevelLighting lighting,
        GameContent game,
        string? problem)
    {
        Outline = outline;
        Level = level;
        Assets = assets;
        Lighting = lighting;
        Problem = problem;
        _game = game;
    }

    private readonly GameContent _game;

    // **`_colourByClass` went on 2026-08-27** (B219). It survived only to reach `MapWorldBuilder`,
    // which baked a flat colour per surface kind into every vertex — so the category view could not
    // be switched without rebuilding the map. The batch carries its category now and the renderer
    // picks the colour, so the world build no longer cares which view is on.
    //
    // `Read` still takes the flag, because brush ENTITY tints are baked separately and have not
    // moved yet.

    /// <summary>The play area's shape, for framing a camera on it.</summary>
    public MapOutline Outline { get; }

    /// <summary>Every lump the map carries.</summary>
    public MapLevel Level { get; }

    /// <summary>The textures and baked lighting, or null when the content would not load.</summary>
    public MapAssets? Assets { get; }

    /// <summary>What light this map casts, which the models and the asset loader both ask.</summary>
    public LevelLighting Lighting { get; }

    /// <summary>Every tracer the demo's shots draw on this map, in fire order (B415).</summary>
    public IReadOnlyList<ShotTracer> Tracers { get; private init; } = [];

    /// <summary>Every bullet the world stopped, in fire order — each a candidate for a decal (B415).</summary>
    public IReadOnlyList<ShotImpact> Impacts { get; private init; } = [];

    /// <summary>Every arrow a bolt left standing on this map, in tick order (B415).</summary>
    public IReadOnlyList<StuckArrow> Arrows { get; private init; } = [];

    /// <summary>What decal each impact leaves, or null for a map read without a demo.</summary>
    public ImpactDecals? ImpactDecals { get; private init; }

    /// <summary>The map's raw lightmap data, which impact debris is tinted by; null for a map read without a demo.</summary>
    public BspLightSamples? LightSamples { get; private init; }

    /// <summary>The demo's solid brush entities, for traces that meet them where they stand; none without a demo.</summary>
    public SolidBrushEntities Doors { get; private init; } = SolidBrushEntities.None;

    /// <summary>What went wrong loading the content, or null when nothing did.</summary>
    public string? Problem { get; }

    /// <summary>How high and how low the map goes, once the world has been built.</summary>
    /// <remarks>
    /// **Recorded during the build rather than after it**, because the camera projects height on the
    /// very first frame; taking it afterwards leaves one frame drawn with a pass-through depth.
    /// </remarks>
    public (float Lowest, float Highest)? HeightRange { get; private set; }

    /// <summary>
    /// Every medigun beam variant for both teams, each carried medigun's custom system, and both teams' overheal pluses,
    /// which any overhealed player shows (B538).
    /// </summary>
    /// <remarks>
    /// **The variants are <c>CWeaponMedigun::Precache</c>'s** (tf_weapon_medigun.cpp:349-363), the targeted pair
    /// included: a 2008 server precached no targeted beam, which this client draws, so the table alone would leave it
    /// without textures. The custom system is the item's <c>custom_particlesystem</c> (econ_item_schema.cpp:2533), for each
    /// medigun item the look-ahead saw (D287): no SDK code precaches it, and the client makes it beside the beam.
    /// </remarks>
    private static HashSet<string> HealBeamSystems(GameContent game, CarriedItems items)
    {
        HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);

        foreach (int team in (ReadOnlySpan<int>)[2, 3])
        {
            if (OverhealEffects.EffectName(team) is { } pluses)
            {
                used.Add(pluses);
            }

            foreach (bool chargeRelease in (ReadOnlySpan<bool>)[false, true])
            {
                used.Add(HealBeamFeed.EffectName(team, chargeRelease, targeted: false));
                used.Add(HealBeamFeed.EffectName(team, chargeRelease, targeted: true));
            }

            foreach ((string className, int item) in items)
            {
                if (className == HealBeamFeed.MedigunClassName && game.Weapons.Items?.CustomParticle(item, team) is { } custom)
                {
                    used.Add(custom);
                }
            }
        }

        return used;
    }

    /// <summary>
    /// **The particle systems this demo precaches** (B415, B905), whose materials a map load resolves. Definitions for all
    /// 9,050 are read regardless; this is the set whose TEXTURES get uploaded: every name in the demo's
    /// <c>ParticleEffectNames</c> table, whose every name the client precaches — that it uploads their textures
    /// then is interpolated from <c>particles.h:405-406</c>, as RISKS B905 says (the count and cost on
    /// <c>b903_local</c>: <c>docs/measurements/2026-12-05-b905-precache-every-particle-name.md</c>) — plus the
    /// systems our own effects name outside that table. A map read with no demo — the map viewer — wants none.
    /// </summary>
    /// <param name="game">What the install provides.</param>
    /// <param name="precached">The open demo's precache table arrivals (<see cref="DemoPreRead.Precached"/>), or null.</param>
    /// <param name="items">D287's look-ahead over the open demo's entities.</param>
    /// <param name="tracers">Every tracer the demo's shots draw.</param>
    /// <returns>The systems, children not expanded.</returns>
    /// <remarks>
    /// **No walk of the recorded explosions or muzzle flashes** (D283 group G 3c): their systems are the weapon scripts'
    /// (`CTFWeaponBase::Precache`, tf_weaponbase.cpp:475-493), which the server precaches into the table for every weapon
    /// it registers. *Measured* (`particle-walks-vs-table`): the walks named nothing beyond the table on a 2017 match
    /// (2,610 names) and only the two targeted beams on a 2008 SourceTV demo (296 names).
    /// </remarks>
    internal static List<string> ParticleSystemsUsed(
        GameContent game, IReadOnlyList<PrecacheArrival>? precached, CarriedItems items, IReadOnlyList<ShotTracer> tracers) =>
        precached is null
            ? []
            : [
                ExplosionEffects.DefaultEffect,
                .. tracers.Select(static tracer => tracer.Effect).Distinct(StringComparer.OrdinalIgnoreCase),
                .. BloodEffects.Systems,
                .. SentryMuzzleFlash.Systems,
                .. HealBeamSystems(game, items),
                // Every name in `ParticleEffectNames`, which the client precaches as each arrives (`OnParticleSystemStringTable
                // Changed`, cdll_client_int.cpp:1854-1858) — every dispatch and `TFParticleEffect` names its system by an
                // index into it, and the server's precaches (`CTFPlayer::Precache`, tf_player.cpp:3003-3065) put there the
                // systems the client makes with no message naming them (B905).
                .. TableNames(precached, PrecacheArrivals.ParticleTableName),
                .. BulletWater.Systems,

                // Both teams' crit-boost glows (B903 part 5), which the server precaches (tf_player.cpp:3034-3035) and so are in
                // the table above for any demo recorded with them. Kept for a table that lacks them, since the client makes
                // the glow whether or not the server listed it.
                CritBoostEffects.EffectName(2),
                CritBoostEffects.EffectName(3),
            ];

    /// <summary>Every distinct name one precache table's callback fired on.</summary>
    private static IEnumerable<string> TableNames(IReadOnlyList<PrecacheArrival> precached, string table) =>
        precached.Where(arrival => arrival.Table == table && arrival.Name.Length > 0)
            .Select(static arrival => arrival.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads a map and everything drawing it needs.</summary>
    /// <param name="bytes">The whole BSP.</param>
    /// <param name="game">What the install provides.</param>
    /// <param name="timeline">The open demo, whose models are loaded with the map.</param>
    /// <param name="items">D287's look-ahead over the open demo's entities (<see cref="DecodedDemo.Items"/>); empty with none.</param>
    /// <param name="textureQuality">The largest texture edge to decode to.</param>
    /// <param name="loggers">Where each stage reports itself, by category (D83).</param>
    /// <param name="mapName">
    /// The level, as the demo names it or as its <c>.bsp</c> path, for its own particle manifest (B554).
    /// <c>ParticleManifest.MapNames</c> cuts it the way each engine pass does. Required, so no caller (a probe included,
    /// D126) reads a map without the manifest the viewer reads.
    /// </param>
    /// <returns>The map.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="InvalidDataException">The map's faces or lighting would not read.</exception>
    public static LoadedMap Read(
        ReadOnlyMemory<byte> bytes,
        GameContent game,
        DemoTimeline? timeline,
        CarriedItems items,
        int textureQuality,
        ILoggerFactory loggers,
        string mapName)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(loggers);

        ILogger assetLog = loggers.CreateLogger("assets");
        ILogger mapLog = loggers.CreateLogger("map");
        ILogger renderLog = loggers.CreateLogger("render");

        BspGeometry geometry = BspGeometry.Read(bytes);
        MapOutline outline = MapOutline.FromFaces(geometry.OverheadFaces);

        mapLog.LogInformation(
            "{Message}",
            $"{geometry.Faces.Count.ToString(CultureInfo.InvariantCulture)} faces, " +
            $"{geometry.OverheadFaces.Count.ToString(CultureInfo.InvariantCulture)} overhead, " +
            $"{outline.Segments.Count.ToString(CultureInfo.InvariantCulture)} outline segments");

        // **Every lump this viewer keeps, read by one type that knows how.** The engine's own
        // arrangement is that each system initialises itself from the level
        // (`IGameSystem::LevelInitPreEntity`, `igamesystem.h:39`) rather than the caller unpacking
        // lumps into fields for everybody.
        MapLevel level;

        using (assetLog.Time("reading the map's lumps"))
        {
            level = MapLevel.Read(bytes, assetLog);
        }

        // **Before the shots are traced**, since a bullet stops on a solid static prop as it stops on a brush.
        using (assetLog.Time("reading the static props' collision"))
        {
            level = level with { StaticProps = IvpMapWorld.StaticProps(bytes, game, game.Surfaces, assetLog) };
        }

        assetLog.LogInformation("{Message}", $"{level.StaticProps.Count.ToString(CultureInfo.InvariantCulture)} solid static props for traces");

        // The pakfile ahead of the archives, as the material system finds a material (B683: each one's reflectivity).
        LevelLighting lighting = LevelLighting.From(level, renderLog, PakFile.ReadFrom(bytes).AheadOf(game.Archives.Read));

        // **Every tracer the demo's shots draw, traced once against this map** (B415). The client-wide tracer counter
        // makes each shot depend on every one before it, so they are answered together, in fire order, here where
        // both the level and the timeline are to hand — and before the textures, which need the effects' names.
        IReadOnlyList<ShotTracer> tracers = [];
        List<ShotImpact> impacts = [];
        IReadOnlyList<StuckArrow> arrows = [];
        ImpactDecals? impactDecals = null;
        BspLightSamples? lightSamples = null;
        HashSet<string> decalMaterials = new(StringComparer.OrdinalIgnoreCase);

        // The doors a trace meets, where each stood at its tick — a bullet, and the ground under a footstep.
        SolidBrushEntities doors = timeline is not null && level.BrushModels is { } models
            ? SolidBrushEntities.From(timeline.Props, models)
            : SolidBrushEntities.None;

        if (timeline is not null)
        {
            using (renderLog.Time("tracing every shot"))
            {
                tracers = new HitscanTracers(game.Archives.Read).Trace(
                    timeline.Shots.All,
                    (tick, from, to) => level.Trace(from, to, 0f, doors.At(tick)),
                    tick => TimelineMoments.FixedWeaponSpreadAt(timeline, tick),
                    impacts);
            }

            // **A bullet into water splashes and does nothing else** (`FireBullet`, `tf_player_shared.cpp:10513`).
            IReadOnlyList<SceneShot> shots = timeline.Shots.All;
            IReadOnlyList<ShotImpact> wetted = BulletWater.Mark(
                impacts,
                impact => impact.Shot < shots.Count ? shots[impact.Shot].WeaponId : 0,
                (x, y, z) => level.Leaves?.ContentsAt(x, y, z) ?? 0);

            impacts = [.. wetted];

            renderLog.LogInformation(
                "{Message}",
                $"{impacts.Count(static impact => impact.WaterEntry is not null).ToString(CultureInfo.InvariantCulture)} client bullets entered water; {WaterLeaves(level).ToString(CultureInfo.InvariantCulture)} of {(level.Leaves?.LeafCount ?? 0).ToString(CultureInfo.InvariantCulture)} leaves are water or slime");

            renderLog.LogInformation(
                "{Message}",
                $"{impacts.Count(static impact => impact.StaticProp >= 0).ToString(CultureInfo.InvariantCulture)} of {impacts.Count.ToString(CultureInfo.InvariantCulture)} client bullets stopped on a static prop, {impacts.Count(static impact => impact.BrushEntity >= 0).ToString(CultureInfo.InvariantCulture)} on a door; {doors.Count.ToString(CultureInfo.InvariantCulture)} door tracks traced");

            if (impacts.FirstOrDefault(static impact => impact.DisplacementTexdata >= 0) is { Shot: >= 0 } onTerrain)
            {
                renderLog.LogInformation(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{impacts.Count(static impact => impact.DisplacementTexdata >= 0)} client bullets stopped on terrain; the first at tick {onTerrain.Tick}: ({onTerrain.End.X:0} {onTerrain.End.Y:0} {onTerrain.End.Z:0})"));
            }

            foreach (ShotImpact onDoor in impacts.Where(static impact => impact.BrushEntity >= 0).Take(3))
            {
                renderLog.LogDebug(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"bullet on door {onDoor.BrushEntity} at tick {onDoor.Tick}: ({onDoor.End.X:0} {onDoor.End.Y:0} {onDoor.End.Z:0}) from ({onDoor.Start.X:0} {onDoor.Start.Y:0} {onDoor.Start.Z:0})"));
            }

            // **Every decal the demo can place, resolved now so their materials load with the map's** (B415): the
            // impact groups a bullet can draw from, and the names the decalprecache table carries for decal events.
            using (renderLog.Time("reading the decal system"))
            {
                impactDecals = ImpactDecals.Load(bytes, game.Archives, game.Surfaces);
                lightSamples = BspLightmaps.ReadSamples(bytes);

                // **The server's own impacts join the client's**, in tick order, because the decal pool is one ring
                // whichever side traced the bullet (a sentry's are the server's).
                ServerImpacts.From(
                    timeline.Dispatches.All,
                    timeline.Dispatches.Names.Name,
                    (from, to) => level.Trace(from, to, 0f),
                    impacts);

                // A crossbow bolt's `UTIL_ImpactTrace`, which the client traces itself.
                BoltImpacts.From(
                    timeline.Dispatches.All,
                    timeline.Dispatches.Names.Name,
                    (from, to) => level.Trace(from, to, 0f),
                    impacts);

                // The arrow each bolt leaves standing, unless its trace met sky.
                IReadOnlyList<BspTexinfo> texinfo = BspMaterials.ReadTexinfo(bytes);

                arrows = BoltImpacts.Stuck(
                    timeline.Dispatches.All,
                    timeline.Dispatches.Names.Name,
                    (from, to) => level.Trace(from, to, 0f) is { Fraction: < 1f, Texinfo: >= 0 } hit &&
                                  hit.Texinfo < texinfo.Count &&
                                  (texinfo[hit.Texinfo].Flags & SurfaceProperties.Sky) != 0);

                // Stable, so bullets of one tick keep their fire order.
                impacts = [.. impacts.OrderBy(static impact => impact.Tick)];
                decalMaterials.UnionWith(impactDecals.Drawn());

                // Every `decalprecache` entry, as `SetDecal` (`0x1800a3bf0`) takes each on arrival (finding 118, "Group D,
                // precache"), from the pre-read's arrivals the timeline hands on: not only the decals a recorded event placed.
                foreach (string name in TableNames(timeline.Precached, PrecacheArrivals.DecalTableName))
                {
                    if (impactDecals.Materials.Resolve(name)?.Draws is { } drawn)
                    {
                        decalMaterials.Add(drawn);
                    }
                }
            }

            renderLog.LogInformation(
                "{Message}",
                $"{tracers.Count.ToString(CultureInfo.InvariantCulture)} tracers and " +
                $"{impacts.Count.ToString(CultureInfo.InvariantCulture)} impacts from " +
                $"{timeline.Shots.All.Count.ToString(CultureInfo.InvariantCulture)} shots; " +
                $"{decalMaterials.Count.ToString(CultureInfo.InvariantCulture)} decal materials to load");
        }

        // **The early `LoadedMap` went with the baked tint** (B219). It existed only so
        // `BrushModels.Build` could call `map.EntityTint` while the geometry was being built —
        // a map constructed purely to answer a question during its own construction. The colours
        // are per-instance now, so nothing needs an answer this early.

        // **The textured world is its own failure, and losing it costs the textures rather than the
        // map.** The outline still draws and the demo still plays.
        // The map's texture names, so the brush-model census below can say what a door is painted
        // with rather than which index it holds.
        string[] brushMaterialNames = BspMaterials.ReadNames(bytes);

        try
        {
            MapAssets assets;
            List<string> precached;

            // Timed on its own, as it was inside "reading textures" before the warm-up needed the list too.
            using (assetLog.Time("listing the particle systems used"))
            {
                precached = ParticleSystemsUsed(game, timeline?.Precached, items, tracers);
            }

            using (assetLog.Time("reading textures"))
            {
                // **Every model the demo will ever show, loaded WITH the map.** The timeline is
                // already built, so the whole set is known before anything is drawn — and loading
                // them here means their materials join the map's table and the textures upload once.
                // Loading during playback would grow that table and force a re-upload mid-match.
                assets = MapAssets.Load(
                    bytes,
                    game.Archives,
                    textureQuality,
                    // The tables are the pre-read's (D283 group G 3c); the timeline only hands its list on, until the map
                    // read takes the pre-read itself.
                    DemoModels.Needed(timeline?.Precached, items, game),
                    DemoModels.Worn(timeline, items, game),

                    // **Named, because everything after it is positional and a sprite list is not a
                    // model list.** Adding a parameter in the middle of a positional call is how the
                    // brush-model factory and the logger factory silently became each other's
                    // argument for one build.
                    spriteMaterials: DemoModels.Sprites(timeline?.Precached, items),

                    particleSystemsUsed: precached,

                    // **A factory rather than finished geometry, because the atlas is packed inside
                    // Load.** A door's faces carry baked lightmap samples in the same atlas as the
                    // wall's, so the geometry cannot be built before it exists (B131).
                    //
                    // Built from the surfaces just read rather than from a second pass over the
                    // file: the models lump names face RANGES, so it needs the same surface list the
                    // world was built from and nothing else.
                    // **Named from here on, because everything before this was positional and a parameter
                    // inserted above silently shifted these two into each other's slot.** That is the exact
                    // failure the sprite-list comment predicted; it happened, and naming ends it.
                    brushModels: atlas => BrushModels.Build(
                        level.BrushModels ?? [],
                        level.Surfaces,
                        atlas,
                        // **No tint baked in any more** (B219). Valve's per-class brush entity
                        // colours travel on the instance now, so the geometry is the same whichever
                        // view is on and switching costs a constant write instead of a rebuild.
                        null,
                        renderLog,

                        // The map's own texture names, read once here, so the log says
                        // "metal/grate" rather than "47".
                        at => at >= 0 && at < brushMaterialNames.Length
                            ? brushMaterialNames[at]
                            : at.ToString(CultureInfo.InvariantCulture)),

                    // **Passed explicitly, and forgetting it is silent (D83).** The parameter
                    // defaults to a null logger so tests need not supply one, which means an
                    // omission here costs every asset line in the run and nothing reports it.
                    loggers: loggers,

                    // The level's name, for its own particle manifest (B554).
                    mapName: mapName,
                    dynamicModels: DemoModels.Dynamic(timeline?.Precached),
                    decalMaterials: decalMaterials,
                    effectMaterials: timeline is null ? [] : ImpactEffects.Materials,

                    // The demo's war painted items' forced materials and composite textures (B754).
                    painted: timeline is null ? null : game.Weapons.PaintedIn(items.ItemWires));
            }

            Report(level, assets, textureQuality, assetLog);

            // The precached systems run once here, so the first one born in playback compiles none of the particle code in
            // its frame (B909: the crit glow's first two frames held 28 and 18 ms of JIT). TF2's is native and ready at
            // precache (`PrecacheParticleSystem`, cdll_client_int.cpp:806-810). A system that throws is logged and skipped.
            using (assetLog.Time("warming the particle systems"))
            {
                _ = ParticleEffects.WarmUp(precached, assets.ParticleSystemsByName, assets.ParticleMaterials, assetLog);
            }

            // What a static prop's decal keeps alive (B421): each placed model's own corners, once per model.
            HashSet<PropShape> kept = new(ReferenceEqualityComparer.Instance);

            foreach (PlacedProp placed in assets.PlacedProps.Values)
            {
                kept.Add(placed.Shape);
            }

            assetLog.LogInformation(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"static prop decals keep {kept.Count} models' shapes, {kept.Sum(static shape => shape.Positions.Length)} corners, for {assets.PlacedProps.Count} placements"));

            return new LoadedMap(outline, level, assets, lighting, game, null)
            {
                Tracers = tracers,
                Impacts = impacts,
                Arrows = arrows,
                ImpactDecals = impactDecals,
                LightSamples = lightSamples,
                Doors = doors,
            };
        }
        catch (Exception failure) when (failure is IOException or InvalidDataException)
        {
            assetLog.LogWarning(failure, "{Message}", "reading the map's content");

            return new LoadedMap(
                outline,
                level,
                null,
                lighting,
                game,
                "Map content unavailable: " + failure.Message)
            {
                Tracers = tracers,
                Impacts = impacts,
                Arrows = arrows,
                ImpactDecals = impactDecals,
                LightSamples = lightSamples,
                Doors = doors,
            };
        }
    }

    /// <summary>How many of the map's leaves hold water or slime — the control that a water count of zero is an answer.</summary>
    private static int WaterLeaves(MapLevel level)
    {
        if (level.Leaves is not { } tree)
        {
            return 0;
        }

        int wet = 0;

        for (int leaf = 0; leaf < tree.LeafCount; leaf++)
        {
            wet += (tree.Contents(leaf) & (BspLeafTree.ContentsWater | BspLeafTree.ContentsSlime)) != 0 ? 1 : 0;
        }

        return wet;
    }

    /// <summary>Builds the drawable world, in world space.</summary>
    /// <param name="loggers">Where the build reports itself.</param>
    /// <returns>The world, ready to upload.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="loggers"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The content did not load, so there is none.</exception>
    /// <remarks>
    /// **Rebuilt on a resize because the projection is baked into the vertices**, which is what keeps
    /// the shader a sample and a multiply. Moving the CAMERA does not need this — that is a
    /// sixty-four byte upload — and the difference is what took a viewport change from a third of a
    /// second to nothing.
    ///
    /// **No play-area cull, and the 3D skybox stays** (owner's direction). Passing the main bounds
    /// discarded every surface and prop outside the map's main cluster — the miniature scenery room
    /// a TF2 map keeps far outside the level. That was right for a camera framed to the play area
    /// and wrong for one that can go anywhere: "you cannot see it from here" stopped being true when
    /// the free camera arrived. Drawing it raw puts a miniature copy of the surroundings far outside
    /// the level; the `sky_camera` transform that makes it read correctly is separate work, and a
    /// visible wrong-looking skybox is a better starting point than an invisible one.
    ///
    /// **No decal bias is set here, and its removal is the point (B135).** This once called
    /// `SetDecalBias` with the map's height range, which DISPOSED the rasteriser state built at load
    /// and replaced it with one computed from 2^24 / range — so every experiment that edited the
    /// constant measured nothing, and zero and Valve's -262144 produced identical pictures because
    /// neither was ever in effect.
    /// </remarks>
    public MapWorld BuildWorld(ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(loggers);

        // Stryker disable once : a mutant that empties the guard body leaves 'assets'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Assets is not { } assets)
        {
            throw new InvalidOperationException(
                "the map's content did not load, so there is no world to build");
        }

        // Recorded before the build so a camera can project height on the very first frame; taking
        // it afterwards leaves one frame drawn with a pass-through depth.
        HeightRange = MapWorldBuilder.HeightRange(Level.Surfaces, Outline.MainBounds);

        // **A `TopDownCamera` was threaded through here into `Build` until 2026-08-26** (D98), and
        // `Build` never read it. The world is built in world space; what points it is the view
        // matrix, set separately and per frame.
        return MapWorldBuilder.Build(
            Level.Terrain,
            Level.Surfaces,
            assets.Materials,
            assets.Lightmaps,
            area: null,
            Level.Overlays,
            Level.BrushModels,
            loggers);
    }

    /// <summary>Valve's colour for a brush entity's class, or null for ordinary brushwork.</summary>
    /// <param name="model">The submodel index a <c>*N</c> reference names.</param>
    /// <returns>The colour, or null.</returns>
    /// <remarks>
    /// **Only in the category view.** A brush entity is a door, a lift, an areaportal or a trigger,
    /// and drawn as plain brushwork none of that is visible — the one view whose whole job is "what
    /// is this" was the one view that could not say. The numbers are Valve's, out of the FGDs the
    /// game ships, so a capture reads the same way as Hammer's own colouring rather than needing a
    /// second legend (B156).
    ///
    /// **Null rather than a default at every step**, and each null means something different: the
    /// map may not name this model, the class may state no colour and inherit none, or the FGDs may
    /// not be readable at all. A fallback colour at any of those points would report "Valve says
    /// grey" where the truth is "nobody said", which is the sentinel-shaped mistake this project has
    /// made before.
    /// </remarks>
    public (float Red, float Green, float Blue)? EntityTint(int model)
    {
        if (_game.EntityClasses is not { } classes ||
            !Level.BrushModelClasses.TryGetValue(model, out string? classname))
        {
            // Not an entity at all, or the map named no class for it. Ordinary brushwork.
            return null;
        }

        return classes.Colour(classname) is { } colour
            ? (colour.Red / 255f, colour.Green / 255f, colour.Blue / 255f)
            : HammerDefaultEntityColour;
    }

    /// <summary>Valve's colour for the brush entity a <c>*N</c> path names, or null (B219).</summary>
    /// <param name="modelPath">A scene prop's model path.</param>
    /// <returns>The colour, or null for anything that is not a brush entity.</returns>
    /// <remarks>
    /// **The path form, because that is what the scene has.** A <c>SceneProp</c> carries <c>*N</c>
    /// and the colour is keyed by submodel index, so the parse belongs beside the table it feeds
    /// rather than in whatever holds the props. Anything not shaped like <c>*N</c> is an ordinary
    /// model and has no class colour.
    /// </remarks>
    public (float Red, float Green, float Blue)? EntityTintFor(string modelPath) =>
        modelPath is { Length: > 1 } &&
        modelPath[0] == '*' &&
        int.TryParse(modelPath.AsSpan(1), CultureInfo.InvariantCulture, out int model)
            ? EntityTint(model)
            : null;

    /// <summary>What Hammer draws an entity with no colour of its own in, which is magenta.</summary>
    /// <remarks>
    /// 58 of the 598 classes in the shipped FGDs state no colour and inherit none, and Hammer draws
    /// every one of them magenta. Reporting that rather than inventing a grey is the honest answer.
    /// </remarks>
    private static (float Red, float Green, float Blue) HammerDefaultEntityColour => (1f, 0f, 1f);

    /// <summary>Says what the map turned out to hold, once per read.</summary>
    private static void Report(
        MapLevel level, MapAssets assets, int textureQuality, ILogger assetLog)
    {
        int displacements = 0;

        foreach (BspSurface surface in level.Surfaces)
        {
            displacements += surface.IsDisplacement ? 1 : 0;
        }

        assetLog.LogInformation(
            "{Message}",
            $"{level.Surfaces.Count.ToString(CultureInfo.InvariantCulture)} surfaces " +
            $"({displacements.ToString(CultureInfo.InvariantCulture)} displacements), " +
            $"{assets.Resolved.ToString(CultureInfo.InvariantCulture)} materials resolved, " +
            $"{assets.Missing.ToString(CultureInfo.InvariantCulture)} missing, " +
            $"lightmap atlas {assets.Lightmaps.Width.ToString(CultureInfo.InvariantCulture)}x" +
            $"{assets.Lightmaps.Height.ToString(CultureInfo.InvariantCulture)}, " +
            $"texture quality {textureQuality.ToString(CultureInfo.InvariantCulture)}");

        (double seconds, long count) = Tf2DemoSalvage.Content.Assets.VtfTexture.DecodeCost;

        // Stryker disable all : the String mutator wraps the interpolated literal in a
        // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
        // and Safe Mode then drops every mutation in this method — B410.
        assetLog.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"VTF decode so far: {seconds:F2}s CPU over {count} textures " +
                $"(decoded in parallel, so wall clock is less); " +
                $"baking {PropModels.BakeSeconds:F2}s"));

        // Stryker restore all
    }
}
