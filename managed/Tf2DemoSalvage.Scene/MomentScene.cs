using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.GameSystems;

namespace Tf2DemoSalvage.Scene;

/// <summary>The viewmodel's time by step, in stopwatch ticks (B595).</summary>
/// <param name="Resolve">From entry to the scene build: the holder, the weapon lookups, the bob.</param>
/// <param name="Build">`ViewmodelScene.Build`.</param>
/// <param name="Add">Packing and uploading new models.</param>
/// <param name="Instances">`EntityModelSet.Instances` on the viewmodel pass.</param>
/// <param name="Rest">The rest after the add — the debug lines, the projection, the camera — by subtraction.</param>
/// <param name="SkinLog">The `viewmodel skin` information line alone, stamped around its call.</param>
public readonly record struct ViewmodelSplit(long Resolve, long Build, long Add, long Instances, long Rest, long SkinLog);

/// <summary>Where one scene rebuild spent its time, so a slow moment names a phase.</summary>
/// <param name="Total">The whole rebuild.</param>
/// <param name="DrawList">Building the draw list and applying every visibility rule.</param>
/// <param name="Models">Reading models and uploading the vertex buffer.</param>
/// <param name="Pose">Posing, bones and the viewmodel.</param>
/// <param name="Weapons">The weapon report.</param>
/// <param name="Viewmodel">What the viewmodel cost, inside <paramref name="Pose"/> but outside the counters.</param>
/// <param name="Counters">Every pose-phase counter for THIS moment, already differenced.</param>
/// <param name="Drawn">How many props were posed, the control for <c>Counters.Built</c>.</param>
/// <param name="LightAveraged">Models blended with their history this moment (B676), counted in the blend.</param>
/// <param name="Unjudgeable">How many the cull could not judge, for want of render bounds.</param>
/// <param name="Hidden">How many the visibility half rejected, of those the frustum kept.</param>
/// <param name="Undrawn">The pass over props posed for a decal but never drawn, whole — its counters are not differenced.</param>
/// <param name="DrawListParts">The four parts of <paramref name="DrawList"/> (B578).</param>
/// <param name="ViewmodelCounters">The pose counters across the viewmodel alone (B595).</param>
/// <param name="ViewmodelSplit">The viewmodel's time by step, stamped where each runs (B595).</param>
/// <param name="UndrawnCensus">Sun calls per pass and the undrawn pass's props and instances (B594).</param>
/// <param name="Selected">
/// How many props <c>Build</c> chose, before the frustum rejected any (B254). The ratio against
/// <paramref name="Drawn"/> is the measurement; either number alone says nothing about the cull.
/// </param>
/// <remarks>
/// **Durations, not timestamps.** The version this replaced mixed the two — a total in ticks beside
/// five absolute marks — and every consumer had to subtract them back into what it wanted. Naming
/// the phases is the whole point of the record.
///
/// **A ledger with a residual, not a threshold on one event** (B163, B191). Every direct column
/// being small while the remainder is large is what says the cost is in something still unmeasured —
/// the pattern that found B191, where `reports` held 129 ms of a 133 ms pose and its `sink` half
/// held all of that.
///
/// Stopwatch ticks throughout, so a consumer divides by <c>Stopwatch.Frequency</c> once.
/// </remarks>
public readonly record struct MomentPhases(
    long Total,
    long DrawList,
    long Models,
    long Pose,
    long Weapons,
    long Viewmodel,
    EntityModelSet.PoseCounters Counters,
    int Drawn,

    // **What Build selected, before the frustum saw any of it** (B254). Reported beside `Drawn`
    // rather than instead of it, because the RATIO is the measurement: the two numbers together say
    // whether the cull is doing anything, and either alone says nothing.
    int Selected = 0,

    // How many of the culled were rejected by VISIBILITY rather than by the frustum (B254).
    int Hidden = 0,

    // How many the cull could not judge for want of render bounds (B254).
    int Unjudgeable = 0,
    long Undrawn = 0,

    // The parts of `DrawList` (B578), stamped where each runs; they partition it.
    DrawListParts DrawListParts = default,

    // The pose counters differenced across the viewmodel alone (B595), so a `viewmodel` stall names its part.
    EntityModelSet.PoseCounters ViewmodelCounters = default,

    // Where the viewmodel's own time went, stamped in `AddViewmodel` (B595).
    ViewmodelSplit ViewmodelSplit = default,

    // The sun traces and the undrawn pass's output this moment (B594), counted where each runs.
    UndrawnCensus UndrawnCensus = default,

    // Models blended with their history this moment (B676), counted in the blend: zero is `r_lightaverage 0` having arrived.
    int LightAveraged = 0)
{
    /// <summary>The part of <see cref="Pose"/> no timer covers, by subtraction — the one formula every report reads.</summary>
    /// <remarks>
    /// **`Animation` is not subtracted**: it is time inside `Setup`, and an earlier version that took it out read `rest -0.4`.
    /// `Advance` holds `Corpses` (the step) and is subtracted in its place, for the same reason. One formula, read by both
    /// `MomentCostLog` and `StallReport.Moment`, which each carried a copy until the copies had to change together.
    /// </remarks>
    public long PoseRest =>
        Pose - Viewmodel - Undrawn - Counters.Lighting - Counters.Simulate - Counters.WornLight - Counters.Report
        - Counters.Setup - Counters.Skin - Counters.Advance - Counters.Collate - Counters.Baked - Counters.Place;

    /// <summary>What the ledger measured but did not name, which is the column that matters.</summary>
    /// <remarks>
    /// **Arrived at by subtraction on purpose.** A derived column inherits every error of the ones
    /// it is derived from, which is exactly why it is worth reading: when every direct column is
    /// small and this is large, the cost is in something no timer covers yet.
    /// </remarks>
    public long Unaccounted => Total - DrawList - Models - Pose - Weapons;
}

/// <summary>The four contiguous parts of <see cref="MomentPhases.DrawList"/> (B578), in Stopwatch ticks.</summary>
/// <param name="Prepare">Dynamic lights, weapon models, the per-prop delegates, canteen skins.</param>
/// <param name="Players">The vision flags and <c>PlayerProps.Add</c>.</param>
/// <param name="Place">`PlaceFrame` over every prop.</param>
/// <param name="Filters">The first-person, weapon, disguise, respawn-room and vision filters.</param>
/// <param name="FirstPerson">The first-person block inside <paramref name="Filters"/>, nested, not a fifth addend.</param>
/// <remarks>Each part is the difference of two stamps taken in sequence, so the four sum to <c>DrawList</c> exactly; they
/// are carried from where they ran, never recomputed (B243).</remarks>
public readonly record struct DrawListParts(long Prepare, long Players, long Place, long Filters, long FirstPerson = 0);

/// <summary>B594's census: `LevelLighting.SunCalls` differenced across each pass, and what the undrawn pass produced.</summary>
/// <param name="SunWorld">Sun calls during the world pass (through the light cache).</param>
/// <param name="SunUndrawn">Sun calls during the first-person undrawn pass.</param>
/// <param name="Props">Props handed to the undrawn pass.</param>
/// <param name="Instances">Instances it built, which only a monitor view draws (B511).</param>
public readonly record struct UndrawnCensus(long SunWorld, long SunUndrawn, int Props, int Instances);

/// <summary>Assembles what one moment of a demo draws.</summary>
/// <remarks>
/// **This was <c>MainForm.ShowMoment</c> and the members it drove** — <c>AddViewmodel</c>,
/// <c>ReportWeapons</c> and the instance report — about four hundred lines, none of which was window
/// work (B188, D90). The single thing in it that needed a window was one call to upload a vertex
/// buffer, and that is now <see cref="IModelUpload"/>.
///
/// **The order is Valve's, and it is the part most worth keeping right**, because getting it wrong
/// does not fail — it draws the previous frame's pose. <c>cdll_client_int.cpp:2188-2210</c>:
///
/// <code>
/// C_BaseAnimating::UpdateClientSideAnimations();
/// ...
/// SimulateEntities();
/// C_BaseAnimating::ThreadedBoneSetup();
/// </code>
///
/// Sequence selection happens BEFORE simulation and before any bone is built. Ours is the same:
/// <see cref="EntityModelSet.UpdateClientSideAnimations"/>, then <see cref="EntityModelSet.Instances"/>,
/// which simulates and then builds bones.
///
/// **It is TOLD what it needs** through <see cref="MomentInfo"/>, which is <c>SetupRenderInfo_t</c>'s
/// arrangement (<c>clientleafsystem.h:75</c>) rather than reaching back into a form for the camera
/// mode, the followed entity and the tick.
/// </remarks>
public sealed class MomentScene : IGameSystemPerFrame
{
    /// <inheritdoc/>
    public string Name => "clientleafsystem";

    /// <summary>Forgets the level: its lighting, and the fact that its geometry was uploaded.</summary>
    /// <remarks>
    /// **This is a game system because Valve's equivalent is one.** `IClientLeafSystem` derives from
    /// `IClientLeafSystemEngine` AND `IGameSystemPerFrame` (`clientleafsystem.h:135`), so the thing
    /// that builds the renderables list is told about levels by the same walk that tells everything
    /// else. Ours already took `SetupRenderInfo_t`'s shape; this is the other half of it.
    ///
    /// **`Uploaded` used to be reset here and no longer exists** (B219). It recorded that THIS
    /// level's geometry had reached the GPU, which is a belief about the other side of the boundary
    /// — carried into the next map it said the new one was already uploaded and nothing drew (B148).
    /// The device answers `HasModels` from its own packed set now, so there is nothing to carry and
    /// nothing to reset.
    ///
    /// The lighting goes back to <see cref="LevelLighting.Unlit"/> rather than null for the reason
    /// D83 gives — a null object that reports itself beats a null that throws somewhere later.
    /// </remarks>
    public void LevelShutdownPreEntity()
    {
        Lighting = LevelLighting.Unlit(_render);
        _dynamic.Clear();
        _decayedAt = null;

        foreach (List<SceneProp> list in _drawnBy)
        {
            list.Clear();
        }

        foreach (List<SceneProp> list in _viewmodelWearablesBy)
        {
            list.Clear();
        }

        _econOwners.Clear();
        _econAwake.Clear();
        _econTick = null;
        foreach (List<ModelInstance> instances in _instancesByHalf)
        {
            instances.Clear();
        }

        // **The model set forgets the level with the level** (the outside audit's finding 1). Its
        // caches are path-keyed and a path is a map-scoped name — `*3` is a different door on the
        // next map, and the loader reads the map's own pak first, so ANY path can be a per-map
        // override. The engine frees the world's models with the map and unloads what nothing
        // references at transition; here, at shutdown, that is everything.
        _models.LevelShutdown();
    }

    private readonly EntityModelSet _models;

    /// <summary>The entities the last frame set bones up for (B878).</summary>
    /// <param name="into">Filled with their indices; cleared first.</param>
    public void BonesSetUp(ISet<int> into) => _models.BonesSetUpSinceWorldPass(into);

    /// <summary>The client's dlights and elights (B425), handed to every <see cref="Lighting"/> this scene is given.</summary>
    private readonly DynamicLights _dynamic = new();

    /// <summary>The dlights as the last posed frame drew them, before its decay: what the world's lightmaps are built from.</summary>
    public DynamicLights WorldLights { get; } = new();

    /// <summary>
    /// The last `CL_DecayLights`' demo tick, which tells a seek and the pause's floor, and its run time, which the next one's
    /// frame time is measured from.
    /// </summary>
    private (double Tick, double Run)? _decayedAt;

    /// <summary>`IMPLEMENT_CLIENTCLASS` name of the Dragon's Fury fireball (`tf_projectile_dragons_fury.cpp`).</summary>
    private const string FireballClass = "CTFProjectile_BallOfFire";

    /// <summary>The tag a ghost's wearable must carry to be drawn (`tf_item_wearable.cpp:330`, B767).</summary>
    private const string GhostWearableTag = "ghost_wearable";

    /// <summary>`HasEconTag( "ghost_wearable" )` over the open schema, made once per schema; null with none.</summary>
    private Func<int, bool>? GhostWearable()
    {
        if (!ReferenceEquals(_ghostWearableOf, Weapons.Items))
        {
            _ghostWearableOf = Weapons.Items;
            _ghostWearable = Weapons.Items is { } schema ? item => schema.HasTag(item, GhostWearableTag) : null;
        }

        return _ghostWearable;
    }

    private Content.Assets.ItemSchema? _ghostWearableOf;

    private Func<int, bool>? _ghostWearable;

    private readonly ViewmodelScene _viewmodels;
    private readonly ILogger _render;

    /// <summary>The corpse falls already reported, so each is logged once rather than every rebuild.</summary>
    private readonly HashSet<(int Entity, int Tick)> _reportedFalls = [];

    /// <summary>Names weapons whose model the wire never carried, and remembers the answers.</summary>
    /// <remarks>
    /// An instance rather than a static call, because the cache inside it is the whole point: the
    /// lookup runs every frame over every prop awaiting one, and re-asking cost 44 ms of a frame.
    /// </remarks>
    private readonly WeaponPropModels _weaponModels = new();

    /// <summary>What the last build drew: the full build's list or the entities-only one's (<see cref="Build"/>).</summary>
    private List<SceneProp> _drawn;

    /// <summary>
    /// <see cref="_drawn"/>, <see cref="_undrawn"/>, <see cref="_hidden"/>, <see cref="_hiddenInstances"/> and
    /// <see cref="_viewmodelWearables"/> for a full build (0) and an entities-only one (1): **a seek's batch builds into its
    /// own** (B876 review 9, Fable M3, Gemini, GLM), so a frame drawn between batches reads — its shadows, labels, effects and
    /// monitor models — the build of the instances it draws (<see cref="_drawnHalf"/>), never a batch's.
    /// </summary>
    private readonly List<SceneProp>[] _drawnBy = [[], []];

    private readonly List<SceneProp>[] _undrawnBy = [[], []];

    private readonly List<SceneProp>[] _hiddenBy = [[], []];

    private readonly List<ModelInstance>[] _hiddenInstancesBy = [[], []];

    private readonly List<SceneProp>[] _viewmodelWearablesBy = [[], []];

    /// <summary>The lists a reader outside a build reads: the entities-only build's while one is posing, else the full one's.</summary>
    private int Built => EntitiesOnly ? 1 : 0;

    /// <summary>The players <see cref="Build"/> was given, held for <see cref="Pose"/>.</summary>
    /// <remarks>
    /// Copied rather than kept by reference: the caller reuses its list every rebuild, so holding it
    /// would make this the same list and the pose would read whatever the NEXT sample wrote.
    ///
    /// **Covered by `Pose_AfterBuild_StillKnowsThePlayersBuildWasGiven`, and it took three attempts
    /// to make one that could fail** (B257). Emptying this list left all 290 tests green, because
    /// what it feeds — `Appearance.Hands` for the class arms and `Weapons.For` for the weapon —
    /// needs a viewmodel whose own model path equals the hands path AND an item schema before either
    /// becomes visible. The test now supplies both, and losing this list reddens it alone.
    /// </remarks>
    private readonly List<ScenePlayer> _posing = [];

    /// <summary>Which half of each drawn list the pose writes (B581 rung 3): the frame in flight draws the other.</summary>
    private readonly PoseHalves _halves = new();

    /// <summary>Frames handed to the draw so far (<see cref="IViewerDevice.HandOffs"/>), read at every pose to pick its half
    /// (<see cref="PoseHalves"/>, B581 rung 3); null without a device, where nothing is ever in flight and one half serves.</summary>
    /// <remarks>
    /// **The scene's own source, set once by whoever owns the device, and never a per-call argument** (review of rung 3):
    /// every pose, a seek's and a replay's included, reads the same count, so no caller can omit it and flip onto the half
    /// in flight. `ViewerPresenter` points it at the device its frame poses over.
    /// </remarks>
    public Func<long>? HandOffs { get; set; }

    /// <summary>The world pass's list, one per pose half and <see cref="PoseHalves.Undrawn"/>; <see cref="_instances"/> is the one last posed.</summary>
    private readonly List<ModelInstance>[] _instancesByHalf = [[], [], []];

    /// <summary>The undrawn pass's, likewise: a monitor draws it, so it is read by the frame in flight too.</summary>
    private readonly List<ModelInstance>[] _undrawnByHalf = [[], [], []];

    /// <summary>The viewmodel pass's, likewise.</summary>
    private readonly List<ModelInstance>[] _viewmodelByHalf = [[], [], []];

    /// <summary>The viewmodel pass's camera, likewise.</summary>
    private readonly FreeCamera?[] _viewmodelCameraByHalf = new FreeCamera?[PoseHalves.Count];

    /// <summary>
    /// The half the draw reads: the last pose's, unless that pose was entities only (B876). **A seek's pre-roll batch poses
    /// into <see cref="PoseHalves.Undrawn"/>**, so a frame drawn between its batches — which poses nothing of its own (review 8
    /// item 3) — draws the last full frame's lists, its static props included, and not a batch's entities-only collation.
    /// </summary>
    private int _drawnHalf;

    /// <summary>The half the pose in progress writes.</summary>
    private int _posingHalf;

    private List<ModelInstance> _instances;
    /// <summary>The followed player's own model in first person: posed so it can take a decal, never drawn.</summary>
    private List<SceneProp> _undrawn;

    /// <summary>The moment's viewmodel wearables that pass their own rules, for the first-person pass (B771).</summary>
    private List<SceneProp> _viewmodelWearables;

    /// <summary>The frame's econ entities with particle systems, as it decided them (B69 g).</summary>
    private readonly List<EconParticleItem> _econItems = [];

    /// <summary>Each econ item's owner as the last frame held him, which decides an item whose owner went dormant (B69 review B).</summary>
    private readonly EconParticleOwners _econOwners = new();

    /// <summary>The tick the econ items were last decided at; one before it is a clock gone back, which forgets the owners.</summary>
    private int? _econTick;

    /// <summary>This frame's <see cref="MomentInfo.DormantSince"/>, which <see cref="_econLastAwake"/> reads.</summary>
    private Func<int, int?>? _econSince;

    /// <summary>A dormant owner as last received before his spell (B69 review 6); made once over <see cref="_econSince"/>.</summary>
    private Func<int, ScenePlayer?>? _econLastAwake;

    /// <summary>
    /// Each dormant owner's record as last received, keyed on his spell's start: the timeline builds a player per
    /// <see cref="EarlierPlayer"/> call, so a spell asks once, not once a frame per item (B69 fourth round, item 1).
    /// </summary>
    private readonly Dictionary<int, (int Since, ScenePlayer Player)> _econAwake = [];

    /// <summary><see cref="_econLastAwake"/>: the owner the tick before his spell began, or null.</summary>
    private ScenePlayer? LastAwake(int owner)
    {
        if (_econSince?.Invoke(owner) is not { } since)
        {
            return null;
        }

        if (_econAwake.TryGetValue(owner, out (int Since, ScenePlayer Player) held) && held.Since == since)
        {
            return held.Player;
        }

        // No record is not kept (fifth round, item 2): the next frame asks again.
        if (EarlierPlayer?.Invoke(since - 1, owner) is not { } player)
        {
            return null;
        }

        _econAwake[owner] = (since, player);
        return player;
    }

    /// <summary>The props this frame draws, for the econ items' <c>ShouldDraw</c>; reused.</summary>
    private readonly HashSet<SceneProp> _econShown = new(ReferenceEqualityComparer.Instance);

    /// <summary><see cref="_econShown"/>'s question, made once.</summary>
    private Func<SceneProp, bool>? _econShownContains;

    /// <summary>The tick an item's fast-cull bit was last cleared by a created effect, or null (B69 h); null reads none.</summary>
    public Func<int, int?>? FastCullClearedAt { get; set; }

    /// <summary>
    /// Decides the frame's econ effects — and so their fast-cull clears — at the start of <see cref="Pose"/>, before any
    /// bone (B69 g): the engine's <c>OnDataChanged</c> and <c>ClientThink</c> run before <c>ThreadedBoneSetup</c>
    /// (cdll_client_int.cpp:2193-2239). Handed this moment; reads <see cref="EconItems"/>. Null decides nothing.
    /// </summary>
    public Action<MomentInfo>? DecideEconParticles { get; set; }

    /// <summary>The frame's econ entities with particle systems, for the effects that follow them (B69 g); valid until the next <see cref="Build"/>.</summary>
    public IReadOnlyList<EconParticleItem> EconItems => _econItems;

    /// <summary>The viewmodel wearables the last <see cref="Build"/> handed the first-person pass (B771).</summary>
    public IReadOnlyList<SceneProp> ViewmodelWearables => _viewmodelWearablesBy[Built];

    /// <summary>The followed player in first person, posed but not in the main view: what a monitor view adds (B511).</summary>
    /// <remarks>Never the zoomed recorder, whom a monitor does not bring back (B598); a followed other player, yes.</remarks>
    public IReadOnlyList<ModelInstance> UndrawnInstances => _undrawnBy[Built].Count > 0 ? _undrawnByHalf[_drawnHalf] : [];

    /// <summary>
    /// What no view draws, a monitor's included, but whose bones a query may ask for: the zoomed recorder and what goes with
    /// him, for a decal (B598), and every carried weapon not drawn, for a crit glow (B903).
    /// </summary>
    private List<SceneProp> _hidden;

    /// <summary>Where the hidden pass writes, which it never does: it is posed for no view.</summary>
    private List<ModelInstance> _hiddenInstances;

    private List<ModelInstance> _viewmodelInstances;

    private int _lastInstanceCount = -1;
    private int? _lastFirstPersonReport;
    private long _weaponReportedAt;

    /// <summary>Creates a scene over a packed model set.</summary>
    /// <param name="models">The packed geometry, which lives across frames.</param>
    /// <param name="viewmodels">Decides what the first-person view contains.</param>
    /// <param name="render">Where the rebuild reports what it drew.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public MomentScene(EntityModelSet models, ViewmodelScene viewmodels, ILogger render)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(viewmodels);
        ArgumentNullException.ThrowIfNull(render);

        _models = models;
        _viewmodels = viewmodels;
        _render = render;
        _models.PlayerPropAt = EarlierPlayerProp;
        _instances = _instancesByHalf[0];
        _viewmodelInstances = _viewmodelByHalf[0];
        (_drawn, _undrawn, _hidden, _hiddenInstances, _viewmodelWearables) =
            (_drawnBy[0], _undrawnBy[0], _hiddenBy[0], _hiddenInstancesBy[0], _viewmodelWearablesBy[0]);
    }

    /// <summary>One player at an earlier moment, side-effect free (<see cref="IMomentSource.ActivityPlayerAt"/>); null for none.</summary>
    /// <remarks>
    /// Set beside the moment source; read by the seek scan that recovers when an activity began (D233). **A new source forgets
    /// the dormant owners' answers and every owner's last record held from the old one** (B69 fifth round, item 2 and its
    /// review), as <see cref="LevelShutdownPreEntity"/> does: another demo's entity is not this one.
    /// </remarks>
    public Func<double, int, ScenePlayer?>? EarlierPlayer
    {
        get => _earlierPlayerOf;
        set
        {
            _earlierPlayerOf = value;
            _econOwners.Clear();
            _econAwake.Clear();
            _econTick = null;
        }
    }

    private Func<double, int, ScenePlayer?>? _earlierPlayerOf;

    private readonly ScenePlayer[] _earlierPlayer = new ScenePlayer[1];
    private readonly List<SceneProp> _earlierProps = [];

    /// <summary>The player's prop at an earlier moment, built by the same <see cref="PlayerProps.Add"/> the frame uses.</summary>
    /// <remarks>
    /// No equipment beside him, so his body number is not the frame's; nothing the activity is chosen from reads it.
    /// </remarks>
    private SceneProp? EarlierPlayerProp(double tick, int entityIndex)
    {
        if (EarlierPlayer?.Invoke(tick, entityIndex) is not { } player)
        {
            return null;
        }

        _earlierPlayer[0] = player;
        _earlierProps.Clear();
        PlayerProps.Add(_earlierPlayer, _earlierProps, Appearance, _models);
        return _earlierProps.Count > 0 ? _earlierProps[0] : null;
    }

    /// <summary>What light the map casts, set when a map is read.</summary>
    public LevelLighting Lighting
    {
        get;
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            field = value;
            value.Dynamic = _dynamic;
            _models.StaticPlusDynamicLights = value.StaticPlusDynamicLights;
            _models.StaticPropLighting = value.StaticPropLightingAt;
            _models.StaticPropFullLighting = value.StaticPropFullLightingAt;
            _models.StaticPropHandle = value.PrecacheStaticProp;
            _models.StaticLightingPrecached = ReportStaticPropLightingAtLoad;
            _models.LightAverage.Seen = value.FoldSees;
            _models.LightAverage.DynamicSlots = value.ConvertedDlights;
            _models.AmbientBoost.Sky = value.Sky;

            // A new lighting object counts from zero; the model set's colour meshes keep counting.
            _loadReported = (value.StaticStateBuilds, value.StaticStateBuildTicks, _models.BakedBuilds, value.StyledListsBuilt);
        }
    } = LevelLighting.Unlit(NullLogger.Instance);

    /// <summary>The map's static props drawn as models, set when a map is read (B426).</summary>
    /// <remarks>
    /// **Handed to the model set once, never put on the draw list** (finding 83 item 1): the engine registers a
    /// static prop with the leaf system at level load and reaches it only through the in-view gather, so none of
    /// this class's per-entity passes — the visibility filters, `PlaceFrame`, `UpdateClientSideAnimations` — visits one.
    /// </remarks>
    public IReadOnlyList<SceneProp> StaticProps
    {
        get => _models.StaticProps;
        set => _models.StaticProps = value;
    }

    /// <summary>Whether a moment is built for simulation alone — a skip's frame (B504) — and so holds entities only.</summary>
    public bool EntitiesOnly { get; set; }

    /// <summary>
    /// Whether a moment is built and posed for a checkpoint's state alone — a pre-roll's light step (D271, above Valve): no
    /// econ particle inputs, no dynamic lights, and the models' own light step (<see cref="EntityModelSet.LightStep"/>).
    /// </summary>
    public bool LightStep
    {
        get => _models.LightStep;
        set => _models.LightStep = value;
    }

    /// <summary>How a player is dressed, set once the game's archives are open.</summary>
    public IPlayerAppearance Appearance { get; set; } = NoAppearance.Instance;

    /// <summary>Where packed geometry goes, set when a device exists.</summary>
    /// <remarks>Null before one does, which is every frame until the viewport has a handle.</remarks>
    public IModelUpload? Upload { get; set; }

    /// <summary>The level's model lookup, set with its geometry (D283 group D); null before a level with assets is bound.</summary>
    /// <remarks>The set's (<see cref="EntityModelSet.Loader"/>), whose checkpoints carry its state.</remarks>
    public ModelLoader? Loader
    {
        get => _models.Loader;
        set => _models.Loader = value;
    }

    /// <summary>
    /// Whether the moment is the viewer's paused frame (D279), so a loader step its build takes holds back what it finishes,
    /// as a render frame's does: a paused seek's landing is one (review 4, Fable F2, Gemini).
    /// </summary>
    public bool LoadsFrozen { get; set; }

    /// <summary>
    /// `UpdateDynamicModels`, once a render frame, paused or not (D283 group D): the engine's host frame runs it whatever the
    /// demo does (<c>0x1800ff260</c>). **A paused frame is frozen** (D279, above Valve): a load finishing while the viewer is
    /// paused is held back from the picture until it resumes.
    /// </summary>
    /// <param name="frozen">Whether the viewer is paused.</param>
    /// <returns>The models the step unloaded, which the set has let go.</returns>
    public IReadOnlyList<string> StepLoads(bool frozen = false)
    {
        return StepLoadsNow(Loader?.Step(frozen));
    }

    /// <summary>The loader's step, and the set letting go of what it unloaded and packing what it finished.</summary>
    /// <param name="stepped">The step's answer, or null with no loader.</param>
    private IReadOnlyList<string> StepLoadsNow((IReadOnlyList<string> Finished, IReadOnlyList<string> Unloaded)? stepped)
    {
        if (stepped is not ({ } finished, { } unloaded))
        {
            return [];
        }

        if (unloaded.Count > 0)
        {
            _models.Unpack(unloaded);
        }

        if (finished.Count > 0)
        {
            _models.Precache(finished);
        }

        return unloaded;
    }

    /// <summary>Where first-person weapons come from, set when a demo is loaded.</summary>
    public IViewmodelSource? Viewmodels { get; set; }

    /// <summary>
    /// The demo's content era, set when a demo is loaded; null reads every sequence against today's
    /// models (B380, D160).
    /// </summary>
    public string? SequenceEra
    {
        get => _models.SequenceEra;
        set => _models.SequenceEra = value;
    }

    /// <summary>The viewmodel's props, copied so their sequences can be translated in place.</summary>
    private readonly List<SceneProp> _viewmodelProps = [];

    /// <summary>What model is in a player's hands, from the game's item schema.</summary>
    /// <remarks>
    /// **Asked here rather than handed in, which is what deleted the last shim.** `MainForm` was
    /// computing the arms model and the held weapon to fill in two `MomentInfo` fields — but the
    /// scene already has the players list, so it can find the followed one and resolve both without
    /// the window knowing either question exists (B188, D90).
    /// </remarks>
    public WeaponModels Weapons { get; set; } = WeaponModels.None(NullLogger.Instance);

    /// <summary>`IsCritBoosted`'s active-weapon branches over <see cref="Weapons"/> (B903), made again only when they change.</summary>
    public Func<ScenePlayer, bool> WeaponCrits
    {
        get
        {
            if (_weaponCrits is null || !ReferenceEquals(Weapons, _weaponCritsOf.Weapons) || !ReferenceEquals(Weapons.Items, _weaponCritsOf.Schema))
            {
                _weaponCritsOf = (Weapons, Weapons.Items);
                _weaponCrits = CritBoostEffects.WeaponCrits(Weapons, Weapons.Items is { } schema ? new AttributeHooks(schema) : null);
            }

            return _weaponCrits;
        }
    }

    private Func<ScenePlayer, bool>? _weaponCrits;
    private (WeaponModels? Weapons, object? Schema) _weaponCritsOf;

    /// <summary>The weapon model the follower last held, so a change can be reported once.</summary>
    private string? _lastWeaponModel;

    /// <summary><c>LIFE_ALIVE</c>, <c>public/const.h:275</c> — what <c>IsAlive()</c> compares to.</summary>
    private const int LifeAlive = 0;

    /// <summary>Whether the follower was alive last frame, so death is reported once.</summary>
    private bool _lastAlive = true;

    /// <summary>What this moment draws, after every visibility rule.</summary>
    public IReadOnlyList<SceneProp> Drawn => _drawnBy[Built];

    /// <summary>Which entities the cull accepted last rebuild, for the corpse fade (B385).</summary>
    /// <remarks>
    /// **This was `PosedEntities`, and it fed two questions that are not the same question.** It was
    /// also the interpolation list the presenter handed back to the sampler, and `ShouldInterpolate`
    /// asks nothing a renderer knows — see <see cref="EntityModelSet.InView"/> for the whole account.
    /// Passed straight through rather than recomputed, so the answer the fade reads is the one the
    /// cull produced.
    /// </remarks>
    public IReadOnlySet<int> InView => _models.InView;

    /// <summary>One matrix per drawn entity.</summary>
    public IReadOnlyList<ModelInstance> Instances => _instancesByHalf[_drawnHalf];

    /// <summary>The water views' renderables for the half drawn, indices into <see cref="Instances"/> (B711).</summary>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> WaterEntries => _models.WaterEntriesOf(_instancesByHalf[_drawnHalf]);

    /// <summary>Each monitor view's renderables for the half drawn, indices into <see cref="Instances"/> (B711, B715).</summary>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> MonitorEntries => _models.MonitorEntriesOf(_instancesByHalf[_drawnHalf]);

    /// <summary>The first-person pass's own instances, drawn with their own camera.</summary>
    public IReadOnlyList<ModelInstance> ViewmodelInstances => _viewmodelByHalf[_drawnHalf];

    /// <summary>The camera the viewmodel pass draws with, or null when it draws none; the half drawn, written by the half posing.</summary>
    public FreeCamera? ViewmodelCamera
    {
        get => _viewmodelCameraByHalf[_drawnHalf];
        private set => _viewmodelCameraByHalf[_posingHalf] = value;
    }

    // **`Uploaded` was here and is gone** (B219). It said whether the packed set had reached a
    // device, and callers had to reset it whenever the device's world was cleared — a belief about
    // the other side of a boundary, kept in sync by hand. B148 added it for the map-change path;
    // the category-view toggle never paired with it and emptied the map of models; and
    // `WorldPresenter`'s failed-upload path could not pair with it at all, because it cannot reach
    // this class.
    //
    // `Pack` asks `IModelUpload.HasModels` instead, which the device answers from its own packed
    // set. One source of truth, and no call site left to forget.

    /// <summary>Each present player's <c>IsAlive</c> by entity index, refilled per moment (B725 review).</summary>
    private readonly Dictionary<int, bool> _alive = [];

    /// <summary>The model set's <c>PlayerAlive</c>, made once over <see cref="_alive"/>.</summary>
    private Func<int, bool?>? _aliveOf;

    /// <summary>Each player's origin this moment, dead or alive, for a corpse running its dead player's look-at (B725).</summary>
    private readonly Dictionary<int, (float X, float Y, float Z)> _origins = [];

    /// <summary>The model set's <c>PlayerOrigin</c>, made once over <see cref="_origins"/>.</summary>
    private Func<int, (float X, float Y, float Z)?>? _originOf;

    /// <summary>Rebuilds the scene for one moment.</summary>
    /// <param name="players">Everyone the timeline says is present.</param>
    /// <param name="props">Every non-player entity it says is present.</param>
    /// <param name="info">Everything else the rebuild needs, rather than reaching for it.</param>
    /// <returns>Where the time went.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public MomentPhases Build(
        IReadOnlyList<ScenePlayer> players, IReadOnlyList<SceneProp> props, in MomentInfo info)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(props);

        long momentAt = Stopwatch.GetTimestamp();

        // `gpGlobals->realtime` for the jiggle bones (B615), first: the placement below poses a parent on demand. Demo time
        // stands in for a caller without a wall clock.
        _models.RealTime = info.RealTime ?? info.RunSeconds;
        _models.HoldsJiggle = info.HoldsJiggle;
        _models.JiggleJumps = info.JiggleJumps;

        // `FrameAdvance`'s restamped clock for a client-animated cycle, and the run clock the gesture layers step on (B880
        // review 14, item 5).
        ClockTheCycles(info);

        // Before `Pack`, whose static props are lit with it (B676).
        Lighting.WorldLightSlots = info.WorldLights;

        if (!LightStep)
        {
            ThinkDynamicLights(props, info);
        }

        // **Players become props, rather than getting a pipeline of their own.** A player is a model
        // at a pose, which is exactly what the prop path already draws, lights and interpolates — and
        // a second implementation would agree with the first only until one of them gained a feature.
        // **An entities-only build fills lists of its own** (B876 review 9, Fable M3), as its pose fills its own half: a frame
        // drawn between a seek's batches reads the last full build's, with the instances it draws (`Built`).
        int built = EntitiesOnly ? 1 : 0;

        (_drawn, _undrawn, _hidden, _hiddenInstances, _viewmodelWearables) =
            (_drawnBy[built], _undrawnBy[built], _hiddenBy[built], _hiddenInstancesBy[built], _viewmodelWearablesBy[built]);
        _drawn.Clear();
        _drawn.AddRange(props);

        // The map's unbaked static props, drawn as models (B426, `engine.dll` `0x1800f1bd0`) — not entities, so they are
        // not on this list at all: the model set gathers the ones in view from the leaf system (finding 83 item 1). A
        // frame that only simulates (a skip's, B504) gathers none: `SimulateEntities` walks the client entity list, which
        // a `CStaticProp` is never on.
        _models.GathersStaticProps = !EntitiesOnly;

        // **A weapon's model comes from its ITEM, and some weapons network no model index at all.**
        // `CEconEntity::SetModel` resolves `pItem->GetPlayerDisplayModel( iClass, team )` —
        // `model_player` from `items_game.txt`, `econ_entity.cpp:1167` — which `Weapons.For` has
        // implemented for the viewmodel and the followed player since B222. The weapon entities
        // OTHER players carry were the one caller that never asked, so every medigun in every demo
        // went undrawn: measured on `cp_fulgur`, all three `CWeaponMedigun` entities network
        // neither `m_nModelIndex` nor `m_iWorldModelIndex` while stating item 211, the stock Medi
        // Gun. A minigun does it too, so this is not one weapon's quirk.
        //
        // Before the visibility filters, because a prop with no model would otherwise be judged on
        // a name it has not been given yet.
        //
        // **A held weapon asks the item's `model_world` first** (`CTFWeaponBase::GetWorldModel`,
        // `tf_weaponbase.cpp:686-687`); the Hot Hand's is not its first-person glove (B105).
        _weaponModels.Resolve(_drawn, players, Weapons.For, Weapons.WorldDisplayModel);

        // The no-draw weapons, which the props leave out, with their item's model (B903, `_holstered`).
        NoDrawWeapons(players, info);
        _weaponModels.Resolve(_holstered, players, Weapons.For, Weapons.WorldDisplayModel);

        // **`ValidateModelIndex` at the draw** (B873 review 6, item 2): `C_BaseAnimating::DrawModel` validates before it
        // draws (`c_baseanimating.cpp:3194-3196`), so an override or a translation follows THIS frame's vision flags, an
        // update or not. After the item's model, which is the `m_nModelIndex` it falls back to.
        // A frame with no flags (no recording) validates no vision choice, but the TF2VRH's branch reads none and still runs;
        // its copies end with the frame either way (B873 review 8, item 9).
        HeadsetLookup headset = new(Weapons.VrHeadsetModel, ModelTables, info.Tick);
        ValidateModels(_drawn, players, info.Vision, _validated, headset);

        // And the no-draw holstered ones: `ValidateModelIndex` runs on every update, drawn or not
        // (`c_baseentity.cpp:2609`), and a glow reads the validated model's hitboxes (B903 review 9).
        ValidateModels(_holstered, players, info.Vision, _validatedHidden, headset);

        // **An item's `attached_models`, asked per prop because the answer needs the owner's TEAM**
        // — `GetNumAttachedModels( GetTeamNumber() )`, and the Quick-Fix's `c_overhealer.mdl` is
        // declared once per side. The scene knows the players; the model set does not, which is why
        // this is a delegate rather than a schema reference over there.
        //
        // Set every rebuild rather than once, because `players` is this moment's list.
        _models.Attachments = prop => Weapons.AttachmentsFor(
            prop.ItemDefinitionIndex,
            TeamOf(prop.OwnedBy ?? prop.AttachedTo, players),

            // The festive gate, answered from the decoded attributes exactly as
            // `CALL_ATTRIB_HOOK_INT( iFestivized, is_festivized )` answers it (B234).
            Weapons.IsFestivized(prop),

            // **The mask the engine draws this prop's view with** (B252):
            // `kAttachedModelDisplayFlag_ViewModel` from the viewmodel path
            // (`tf_viewmodel.cpp:304`), `WorldModel` from `CEconEntity::DrawModel`. A
            // `model_display_flags 2` entry must not leak onto the world weapon, nor a `1` into
            // the first-person hands.
            prop.FirstPerson ? AttachedModel.ViewModel : AttachedModel.WorldModel);

        // **The paint, asked per prop for the same reason and needing the same team** (B330).
        // `CProxyItemTintColor` picks between a two-tone paint's two colours on
        // `pEntity->GetTeam()->GetTeamNumber() == TF_TEAM_BLUE` (`econ_wearable.cpp:521-524`), and
        // the owner's team is the scene's to know — a worn item carries none of its own.
        //
        // Set every rebuild, like the line above, because `players` is this moment's list.
        _models.Paint = prop => Weapons.PaintFor(
            prop, TeamOf(prop.OwnedBy ?? prop.AttachedTo, players));

        // **A war painted item's forced material and its composite** (B754), asked the same way. The material is chosen by
        // the entity's team (`GetEconWeaponMaterialOverride( GetTeamNumber() )`, c_baseanimating.cpp:3430). The composite is
        // full size only for the local player's (`cbPlayerIsLocalPlayer`, c_tf_player.cpp:3491): `GetOwnerFromProxyEntity`
        // is the owner's owner (:2573-2589), the player only for the view model's weapon, so only the recorder's first-person
        // weapon in a POV demo; a SourceTV watcher's local player holds none.
        bool localHands = info.FirstPerson && info.Followed is { } watched && watched == info.Recorder;
        // The view model's weapon has no owner on its prop, so it answers with its weapon's item team, which a weapon keeps
        // equal to its own (`CTFWeaponBase::ChangeTeam`, tf_weaponbase.cpp:5886-5895).
        _models.ItemMaterial = prop => Weapons.MaterialOverrideFor(
            prop, TeamOf(prop.OwnedBy ?? prop.AttachedTo, players) ?? prop.ItemTeam);
        _models.WeaponSkin = prop => Weapons.WeaponSkinFor(prop, fullSize: prop.FirstPerson && localHands);

        // **How alight the wearer is, asked the same way and for the same reason** (B336).
        // `CProxyBurnLevel` reads the entity it is bound to — a player, or a `C_TFRagdoll` through
        // `GetBurnStartTime()` — and writes `$detailblendfactor`, which 6,715 of the 6,718 shipped
        // materials running it name as their result. So the fire overlay a player already carries
        // in `$detail` is blended by this and by nothing else.
        //
        // **A worn item burns with its wearer**, which is why this resolves through the same
        // owner-or-wearer chain the paint does rather than asking the prop: a hat has no condition
        // of its own and the engine binds the proxy against the entity being drawn, whose material
        // came from the player.
        _models.BurnLevel = prop => BurnLevelOf(prop.OwnedBy ?? prop.AttachedTo, players);

        // **Every scene and voice line in the recording, for the faces** (B513).
        _models.Faces = Appearance.Faces;
        // **A lookup filled once per moment and one delegate made once** (B725 review): the eyes ask it for every player of
        // every looker, so a `FirstOrDefault` closure per call was an allocation per pair per frame.
        _alive.Clear();
        _origins.Clear();

        foreach (ScenePlayer player in players)
        {
            _alive[player.EntityIndex] = player.IsAlive;
            _origins[player.EntityIndex] = (player.X, player.Y, player.Z);
        }

        _models.PlayerAlive = _aliveOf ??= index => _alive.TryGetValue(index, out bool alive) ? alive : null;
        _models.PlayerOrigin = _originOf ??= index =>
            _origins.TryGetValue(index, out (float X, float Y, float Z) origin) ? origin : null;

        // **The POV recorder is the local player its eyes read** (B725): its angles are `engine->GetViewAngles()`, the recorded
        // view's `viewAngles` (`ScenePlayer.ViewAngles`), its eye height `m_vecViewOffset[2]`, zero when never sent as the
        // entity is allocated zeroed. SourceTV has no recorder drawn. *Interpolated*: with no viewpoint (no demo player, or a
        // tick the view does not cover) the networked `m_angEyeAngles` stand in, the server's copy of the same aim; neither
        // set, (0, 0).
        _models.LocalPlayerView = null;
        _models.DormantPlayers = info.DormantPlayers;

        foreach (ScenePlayer player in players)
        {
            if (player.EntityIndex == info.Recorder)
            {
                (float pitch, float yaw) = player.ViewAngles ?? (player.EyePitch ?? 0f, player.EyeYaw ?? 0f);
                _models.LocalPlayerView = (player.EntityIndex, pitch, yaw, player.ViewOffsetZ ?? 0f);
            }
        }

        // **And the jarate tint, resolved the same way** (B336). `CProxyUrineLevel` takes the
        // player from the entity OR from its owner — `pEntity->GetOwnerEntity()->IsPlayer()`
        // (`c_tf_player.cpp:1935`) — which is the same chain, written out in the engine.
        _models.UrineTint = prop => UrineTintOf(prop.OwnedBy ?? prop.AttachedTo, players);

        // **The crit, hype and buff tint** (B903). `CProxyModelGlowColor` binds only through `IHasOwner` — a TF weapon, a
        // view model or their attachment models (`tf_weaponbase.h:266`, `baseviewmodel_shared.h:31`, `econ_entity.h:229`) —
        // so a combat weapon or a first-person prop here, and never a player or a wearable (a `CTFWearableVM` too), which
        // keep white. A first-person prop's owner is `pVM->GetOwner()`, whom the camera follows, as `CloakOf` finds it.
        int? localPlayer = info.Recorder;
        int? viewmodelOwner = info.Followed;
        float? localCooldown = info.LocalChargeGlow;
        Func<ScenePlayer, bool> weaponCrits = WeaponCrits;
        _models.GlowColor = prop =>
        {
            if (!prop.FirstPerson && prop.WeaponState is null)
            {
                return null;
            }

            int? owner = prop.FirstPerson ? viewmodelOwner : prop.OwnedBy ?? prop.AttachedTo;

            return MaterialProxies.ModelGlowColor(
                PlayerOf(owner, players), isLocal: owner is not null && owner == localPlayer, localCooldown, weaponCrits);
        };

        // **The invisibility proxies, per entity** — `spy_invis` and `invis`, which write `$cloakfactor` on every player,
        // weapon and cosmetic material. Both find the player through the entity, its move parent or its owner.
        (int? recorder, float serverTime, int? followed) = (info.Recorder, info.ServerTime, info.Followed);

        // **The local player's screen overlay, through his own eyes only** — `PerformScreenOverlay` draws the slot his
        // condition hooks wrote; a SourceTV viewer's local player has none, and another camera is not his view.
        ScreenOverlay = null;

        if (info.FirstPerson && followed is { } eyes && eyes == recorder)
        {
            foreach (ScenePlayer player in players)
            {
                if (player.EntityIndex == eyes)
                {
                    ScreenOverlay = player.ScreenOverlayMaterial;
                }
            }
        }

        // `m_bMotionCloak` is every spy's, not only the recorder's: `m_hMyWeapons` is on the main table
        // (basecombatcharacter.cpp:204) and `m_flCloakMeter` on DT_TFPlayerShared (tf_player_shared.cpp:586).
        AttributeHooks? hooks = Weapons.Items is { } schema ? new AttributeHooks(schema) : null;
        Func<ScenePlayer, bool>? motionCloak = hooks is null ? null : player => Hud.TfHudPlayerClass.HasMotionCloak(player, hooks.OnItem);
        int halloweenScenario = info.HalloweenScenario;

        // **A canteen's skin is empty or filled, not its team's** (B523) — `CTFPowerupBottle::GetSkin`. Without the item
        // schema nothing can say which canteen is the base one, and the demo's own skin stands.
        if (hooks is not null)
        {
            PowerupBottle.Apply(_drawn, players, hooks.OnItem);
        }

        _models.Cloak = prop => CloakOf(prop, players, recorder, serverTime, followed, motionCloak, halloweenScenario);

        ReportUndressedPlayers(players);

        // **The model set resolves the mask's body part**, because only it has the .mdl. A spy's
        // mask is a bodygroup named `spyMask` whose index differs per model, so the rule
        // (`Disguise.WearsMask`) and the arithmetic (`WithBodygroup`) meet here — the same shape as
        // `Appearance`, which the player prop already asks for its model and weapon suffix.
        // `g_nLocalPlayerVisionFlags` of this frame (`cdll_util.cpp:94-104`): the ONE value item hiding, holiday lights and
        // the drawn models' `ValidateModelIndex` all read (B873 review 7, item 2). With no recording to compute it from, the
        // holiday alone, which needs no install.
        long preparedAt = Stopwatch.GetTimestamp();

        int viewerFlags = info.Vision?.Vision ?? info.HolidayVisionFlags;

        ViewerVisionFlags = viewerFlags;

        PlayerProps.Add(
            players, _drawn, Appearance, _models,
            (viewerFlags & VisionVisibility.HalloweenFlag) == VisionVisibility.HalloweenFlag,
            serverTime);

        long playersAt = Stopwatch.GetTimestamp();

        // **Every prop of the moment, before any visibility rule removes one** (B551): a move child's parent is its
        // parent whether or not it is drawn, and the passes below each see only their share.
        _models.PlaceFrame(_drawn);

        long placedAt = Stopwatch.GetTimestamp();

        // **The engine does not draw the player whose eyes you are using**, and cosmetics merge onto
        // their wearer's bones, so the hat goes with them. Without this the first-person view is the
        // inside of the recorder's own model and a hat hanging over the lens.
        _undrawn.Clear();

        if (info.FirstPerson && info.Followed is { } looking)
        {
            ReportFirstPersonKeeps(looking);

            // **Not drawn is not gone** (`C_BasePlayer::ShouldDraw` is false in first person, the entity still animates):
            // `CModelRender::AddDecal` sets up the followed player's bones when a bullet hits him, so his own model is
            // kept to be posed, not drawn — his blood is on him when the camera leaves his eyes.
            // **And with him what goes with him** — his cosmetics and his held weapon — because TF2 force-draws the local
            // player into a monitor's view (`ForceTempForceDraw`, `viewrender.cpp:3266-3287`), so a mirror shows all of
            // him (B511). Holstered weapons stay hidden there too, by the same rule as everywhere.
            IReadOnlyList<SceneProp> seen = FirstPersonVisibility.Visible(_drawn, looking);
            // **By reference** (B578): `SceneProp` is a record, so a default set hashed and compared every member of
            // every prop, 0.3 ms a moment on f12 first person. The question is "is this the same prop", not "an equal one".
            HashSet<SceneProp> kept = new(seen, ReferenceEqualityComparer.Instance);

            foreach (SceneProp prop in _drawn)
            {
                if (!kept.Contains(prop))
                {
                    _undrawn.Add(prop);
                }
            }

            Holstered(_undrawn);
            DrawList.KeepOnly(_undrawn, WeaponVisibility.Visible(_undrawn));
            DrawList.KeepOnly(_drawn, seen);
        }

        // **A zoomed local player is hidden from every view, a monitor's too** (B598, LocalPlayerVisibility), and one whose
        // custom model is not visible to himself (B765), whose cosmetics stay drawn on him — **moved to the
        // hidden list, not dropped**: `ShouldDraw` false does not stop `CModelRender::AddDecal` setting up his bones, so
        // he must stay in a pass for `SkinningOf`. Out of the undrawn list as well, where following himself put him: a
        // followed OTHER player stays there for the monitor, which `ForceTempForceDraw` draws him into
        // (`c_tf_player.cpp:9866-9868`, `c_baseplayer.cpp:1927-1930`, `:1980-1984`). In place, no allocation.
        _hidden.Clear();
        (int Entity, bool KeepsCosmetics)? hiddenLocal = LocalPlayerVisibility.Hidden(players, info.Recorder);
        _models.HiddenWearer = hiddenLocal is { KeepsCosmetics: true } keeps ? keeps.Entity : null;

        if (hiddenLocal is { } local)
        {
            MoveHidden(_drawn, local);
            MoveHidden(_undrawn, local);
        }

        long firstPersonAt = Stopwatch.GetTimestamp();

        // **Every camera, not just first person.** `C_BaseCombatWeapon::ShouldDraw` hides a player's
        // holstered weapons from everybody — it is a property of the weapon rather than of who is
        // looking — so this sits outside the first-person block above. A player carries three and
        // holds one; without it all three bone-merge into the same hand. **Hidden, not dropped** (B903): see
        // <see cref="_holstered"/>.
        Holstered(_drawn);
        DrawList.KeepOnly(_drawn, WeaponVisibility.Visible(_drawn));
        _hidden.AddRange(_holstered);
        _heldWeapons.Clear();
        HeldWeapons(_drawn);
        HeldWeapons(_undrawn);

        // **A disguise's gear is shown to the ENEMY and to nobody else**, and a spy's own cosmetics
        // are hidden from everyone while he is disguised — `CTFWearable::ShouldDraw`
        // (`tf_item_wearable.cpp:344`) and `CTFWeaponBase::ShouldDraw` (`tf_weaponbase.cpp:3226`),
        // which are mirror images rather than one rule twice.
        //
        // Measured before this existed: a friendly spy disguised as a soldier carried three soldier
        // cosmetics and a rocket launcher, all bone-merged onto a spy's skeleton. The owner saw it
        // as "a soldier drawing inside the spy".
        //
        // After WeaponVisibility, which already hides a player's HOLSTERED weapons: that rule is
        // about which of your own weapons is out, this one about whose gear it is at all.
        // A ghost's gear goes by the same two functions, ahead of the disguise (B767).
        DrawList.KeepOnly(_drawn, DisguiseVisibility.Visible(_drawn, players, GhostWearable()));

        // **And in the monitor's list, by the same rules** (B769 review): `ForceTempForceDraw` reaches the player only, so
        // his weapons and cosmetics in a mirror still answer their own `ShouldDraw` — a control stun, a ghost, a disguise.
        DrawList.KeepOnly(_undrawn, DisguiseVisibility.Visible(_undrawn, players, GhostWearable()));

        // **A spawn's team wall is not drawn to the team that spawns behind it** —
        // `C_FuncRespawnRoomVisualizer::DrawModel`, `c_func_respawnroom.cpp:47`, whose own comment
        // is *"Don't draw for friendly players"*. Measured on `cp_fulgur`: nine of these are in the
        // draw list, three of them standing inside the stage-one setup gates, which is what the
        // owner was looking through when he reported the gates as wrong.
        DrawList.KeepOnly(_drawn, RespawnRoomVisibility.Visible(_drawn, info.RoundState));

        // **An item nobody watching has the vision for is not drawn at all** — the first line of
        // `CEconEntity::ShouldDraw` (`econ_entity.cpp:1800`), B354. Four Pyroland items and nineteen
        // MvM robot skins declare a filter, and the vision tested is the VIEWER's, which for a demo
        // is the recorder's.
        //
        // **Last, after the rules about whose gear it is.** They are independent — a holstered
        // weapon is holstered whatever anyone can see — but this one asks the schema per item, so
        // running it on the smallest list is free and changes nothing.
        if (Weapons.Items is { } vision)
        {
            DrawList.KeepOnly(
                _drawn,
                VisionVisibility.Visible(
                    _drawn,
                    viewerFlags,
                    vision.VisionFilterFlagsFor));

            // **And the monitor's** (B772): `ForceTempForceDraw` reaches the player only, so his items in a mirror still
            // answer their own `CEconEntity::ShouldDraw`, whose first line this is.
            DrawList.KeepOnly(_undrawn, VisionVisibility.Visible(_undrawn, viewerFlags, vision.VisionFilterFlagsFor));
        }

        // **A wearable a weapon controls draws with that weapon** (B770, `tf_item_wearable.cpp:378-410`). **Last of all**:
        // `!pWeapon->ShouldDraw()` is read as "its weapon left this list", so every rule that can remove a weapon — the
        // vision filter above included, `CEconEntity::ShouldDraw` being the weapon's too — must already have run. Both lists,
        // for the monitor's reason above; `props` only lends the weapon's taunt flag, the timeline having dereferenced the
        // handle.
        DrawList.KeepOnly(_drawn, WeaponWearableVisibility.Visible(_drawn, props, players));
        DrawList.KeepOnly(_undrawn, WeaponWearableVisibility.Visible(_undrawn, props, players));
        UndrawnHeldWeapons();

        // **A viewmodel wearable is in no world list and on its viewmodel instead** (B771, `econ_wearable.cpp:375-393`):
        // every player a world list draws is drawn, so `bUseViewModel` is false for all of them. Moved out LAST, so the ones
        // the first-person pass gets have answered every rule a wearable answers — model resolution, ghost, vision, their
        // weapon's, and the zoomed or hidden local player's move above (`tf_item_wearable.cpp:338-340`). The monitor's
        // list normally holds none (it hangs from the viewmodel, which first person does not move), but one networked with
        // no move parent falls back to its owner, so it is cleared there too.
        _viewmodelWearables.Clear();
        ViewModelWearables.MoveOut(_drawn, _viewmodelWearables);
        ViewModelWearables.MoveOut(_undrawn, null);

        // **Each econ entity's particle-system inputs, from what this frame decided** (B69 g): `ShouldDraw` is whether it
        // survived every rule above, so this runs after the last of them.
        _econItems.Clear();

        // Particle inputs only, which a light step draws none of (D271).
        if (Weapons.Items is { } items && hooks is not null && !LightStep)
        {
            // Reused with its question, not made each frame (B69 review).
            _econShown.Clear();

            foreach (SceneProp drawn in _drawn)
            {
                _econShown.Add(drawn);
            }

            _econShownContains ??= _econShown.Contains;
            IReadOnlyList<SceneDormantPlayer> asleep = info.DormantPlayers ?? [];

            // A clock gone back is a seek, ours (D221): an owner held from a later moment is not this one's.
            if (info.CurrentTick < _econTick)
            {
                _econOwners.Clear();
            }

            _econTick = info.CurrentTick;

            // A dormant owner is found as last received, the tick before his spell began, however the frame reached him —
            // played, or landed by a seek either way (B69 reviews 6 and 4.2). Made once; looked up once per spell.
            _econSince = info.DormantSince;
            _econLastAwake ??= LastAwake;

            // Any entity's own dormancy, an item's included (B69); a caller keeping none answers for players only.
            EconParticleItems.Of(
                props,
                _econShownContains,
                players,
                info.EntityDormant ?? (entity => asleep.Any(dormant => dormant.EntityIndex == entity)),
                info.Recorder,
                info.FirstPerson ? info.Followed : null,
                info.DrawViewmodel,
                items,
                hooks,
                _econItems,
                _econOwners,
                asleep,
                _econLastAwake);
        }

        long rolesAt = Stopwatch.GetTimestamp();

        // **The demo's tick before `Pack`**, whose `UpdateClientSideAnimations` holds and recovers each player's main
        // sequence by it (D233); `Pose` sets it again for the corpses. Set only there, a seek frame's sequences were chosen
        // at the PREVIOUS frame's tick.
        _models.CurrentTick = info.Tick;

        PackedAt = rolesAt;
        Pack(info.Seconds, info.EntityModel);

        long uploadedAt = Stopwatch.GetTimestamp();

        // **The players this moment chose, kept for the pose.** `AddViewmodel` needs them and no
        // longer runs in this call — see <see cref="Pose"/> for why the two halves are apart.
        _posing.Clear();
        _posing.AddRange(players);

        return new MomentPhases(
            Total: Stopwatch.GetTimestamp() - momentAt,
            DrawList: rolesAt - momentAt,
            Models: uploadedAt - rolesAt,
            Pose: 0,
            Weapons: 0,
            Viewmodel: 0,
            Counters: default,
            Drawn: _drawn.Count,
            DrawListParts: new DrawListParts(
                Prepare: preparedAt - momentAt,
                Players: playersAt - preparedAt,
                Place: placedAt - playersAt,
                Filters: rolesAt - placedAt,
                FirstPerson: firstPersonAt - placedAt));
    }

    /// <summary>
    /// This build's holstered weapons, which join the hidden pass: posed on a hitbox query's demand, never drawn (B903).
    /// </summary>
    /// <remarks>
    /// **The engine simulates every weapon and sets up its bones only when asked**, whatever `ShouldDraw` says: a crit glow
    /// left on a holstered weapon reads its hitboxes every frame (`GetControllingObjectHitBoxInfo`,
    /// `particlesystemquery.cpp:392-462`), and the glow stays on it after a switch (`tf_condition.cpp:370-393`), an instant
    /// one included, which no event marks. So every holstered weapon is kept, not only those a glow is known to be on: the
    /// ones in the props, which `WeaponVisibility` takes out of the draw, and the no-draw ones the props leave out
    /// (<see cref="MomentInfo.HiddenPropAt"/>) — among them a control-stunned player's ACTIVE weapon, which
    /// `OnControlStunned` makes no-draw (`tf_weaponbase.cpp:4696-4702`, `:2735-2744`; review 10).
    /// </remarks>
    private readonly List<SceneProp> _holstered = [];

    /// <summary>Starts <see cref="_holstered"/> with each no-draw weapon of a present player, which no prop list holds.</summary>
    private void NoDrawWeapons(IReadOnlyList<ScenePlayer> players, in MomentInfo info)
    {
        _holstered.Clear();

        if (info.HiddenPropAt is not { } hiddenAt)
        {
            return;
        }

        // Indexed: a `foreach` over the interface boxes an enumerator every frame.
        for (int p = 0; p < players.Count; p++)
        {
            if (players[p].Items is not { } items)
            {
                continue;
            }

            for (int at = 0; at < items.Count; at++)
            {
                if (items[at] is { IsWeapon: true } item && hiddenAt(item.EntityIndex) is { } weapon)
                {
                    _holstered.Add(weapon);
                }
            }
        }
    }

    /// <summary>Adds a list's holstered weapons to <see cref="_holstered"/>, before the draw drops them.</summary>
    private void Holstered(List<SceneProp> list)
    {
        foreach (SceneProp prop in list)
        {
            if (WeaponVisibility.IsHolstered(prop))
            {
                _holstered.Add(prop);
            }
        }
    }

    /// <summary>The weapons a list draws before the rules about whose gear it is (B903 review 9).</summary>
    /// <remarks>
    /// **A weapon those rules take out of the draw is still posed on demand**: a control-stunned or ghost player's active
    /// weapon is not drawn (`CTFWeaponBase::ShouldDraw`, `tf_weaponbase.cpp:3219-3226`), yet a glow on it reads its bones
    /// all the same (`particlesystemquery.cpp:412-417`). <see cref="UndrawnHeldWeapons"/> moves those into the hidden pass.
    /// </remarks>
    private readonly List<SceneProp> _heldWeapons = [];

    /// <summary>Adds a list's weapons to <see cref="_heldWeapons"/>.</summary>
    private void HeldWeapons(List<SceneProp> list)
    {
        foreach (SceneProp prop in list)
        {
            if (prop.WeaponState is not null)
            {
                _heldWeapons.Add(prop);
            }
        }
    }

    /// <summary>
    /// Adds each of <see cref="_heldWeapons"/> a later rule took out of both the world's and the monitor's lists to
    /// <see cref="_hidden"/>.
    /// </summary>
    /// <remarks>
    /// Both lists: a followed player's own weapon is in the monitor's, and his glow is on that world weapon
    /// (`tf_player_shared.cpp:7559-7569`, review 10). By reference, never a record's structural `Equals` (B578).
    /// ponytail: a scan of both lists per held weapon, one per player; a reference set if that ever shows in the frame.
    /// </remarks>
    private void UndrawnHeldWeapons()
    {
        foreach (SceneProp weapon in _heldWeapons)
        {
            if (!Holds(_drawn, weapon) && !Holds(_undrawn, weapon))
            {
                _hidden.Add(weapon);
            }
        }
    }

    /// <summary>Whether a list holds this very prop.</summary>
    private static bool Holds(List<SceneProp> list, SceneProp prop)
    {
        for (int at = 0; at < list.Count; at++)
        {
            if (ReferenceEquals(list[at], prop))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Moves the hidden recorder's props out of a list into <see cref="_hidden"/>, in place.</summary>
    /// <remarks>His cosmetics stay where they are when his own test does not reach them (B765).</remarks>
    private void MoveHidden(List<SceneProp> list, (int Entity, bool KeepsCosmetics) local)
    {
        int kept = 0;

        for (int at = 0; at < list.Count; at++)
        {
            SceneProp prop = list[at];
            bool cosmetic = prop.EntityIndex != local.Entity && prop.WeaponState is null;

            // A viewmodel wearable hangs from his viewmodel, not from him; the zoom's test asks its owner
            // (`tf_item_wearable.cpp:338-340`, `GetOwnerEntity`), B771.
            bool viewModelWearable = ViewModelWearables.Is(prop);
            bool his = FirstPersonVisibility.Hides(prop, local.Entity) || (viewModelWearable && prop.OwnedBy == local.Entity);

            if (!his || (local.KeepsCosmetics && cosmetic))
            {
                list[kept++] = prop;
            }

            // Hidden ones keep their bones for `AddDecal`, which no viewmodel wearable is given: dropped, not kept.
            else if (!viewModelWearable)
            {
                _hidden.Add(prop);
            }
        }

        list.RemoveRange(kept, list.Count - kept);
    }

    /// <summary>Each prop with a fast-cull bit this pose, by the prop it replaces, so every list shares one copy.</summary>
    private Dictionary<SceneProp, SceneProp> _unculled = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// The last pose's <see cref="_unculled"/>: a source prop met again — the moment's props are the timeline's cached ones
    /// — takes the copy it was given then, rather than a new one each pose (B69 review). Swapped, so it holds one pose only.
    /// </summary>
    private Dictionary<SceneProp, SceneProp> _unculledBefore = new(ReferenceEqualityComparer.Instance);

    /// <summary><see cref="FastCullClearedAt"/> and the tick for <see cref="Unculled"/>, this pose's.</summary>
    private (Func<int, int?> ClearedAt, int Tick) _uncullAt;

    /// <summary><see cref="Unculled"/> as one delegate, made once.</summary>
    private Func<SceneProp, SceneProp>? _unculledOf;

    /// <summary>
    /// **An item whose attached effect was created has no fast-cull bit until its next `m_fEffects`** (B69 h), so it is
    /// placed by its first merged bone rather than at its wearer's centre (<c>GetAimEntOrigin</c>,
    /// c_baseanimating.cpp:5986-5999): every pass's list and the frame's props (<see cref="EntityModelSet.RewriteFrame"/>),
    /// one copy per prop, so a pass's prop and the frame's stay the same object (B729).
    /// </summary>
    private void Uncull(int tick)
    {
        if (FastCullClearedAt is not { } clearedAt)
        {
            return;
        }

        (_unculledBefore, _unculled) = (_unculled, _unculledBefore);
        _unculled.Clear();
        _uncullAt = (clearedAt, tick);
        _unculledOf ??= Unculled;

        foreach (List<SceneProp> list in (ReadOnlySpan<List<SceneProp>>)[_drawn, _undrawn, _hidden, _viewmodelWearables])
        {
            for (int index = 0; index < list.Count; index++)
            {
                list[index] = Unculled(list[index]);
            }
        }

        _models.RewriteFrame(_unculledOf);
    }

    /// <summary>A prop without its fast-cull bit when a clear holds for it (<see cref="EconParticleRuns.FastCull"/>), else itself.</summary>
    private SceneProp Unculled(SceneProp prop)
    {
        if (!prop.BoneMergeFastCull)
        {
            return prop;
        }

        if (!_unculled.TryGetValue(prop, out SceneProp? made))
        {
            made = prop;

            if (EconParticleRuns.Unculls(prop, _uncullAt.ClearedAt(prop.EntityIndex), _uncullAt.Tick))
            {
                made = _unculledBefore.TryGetValue(prop, out SceneProp? before) && !ReferenceEquals(before, prop)
                    ? before
                    : prop with { BoneMergeFastCull = false };
            }

            _unculled[prop] = made;
        }

        return made;
    }

    /// <summary>Poses what <see cref="Build"/> selected, and produces the instances.</summary>
    /// <param name="info">The moment, whose camera this call needs and <see cref="Build"/> does not.</param>
    /// <param name="frustum">The view being drawn, for the cull that precedes the pose (B254).</param>
    /// <param name="views">The views' leaf lists the scene collates over before posing (B262).</param>
    /// <param name="eye">
    /// <c>CurrentViewOrigin()</c> — where the frame is drawn from, whatever camera is driving it
    /// (B365). Null falls back to <see cref="MomentInfo.EyeCamera"/>, which is first person only.
    /// </param>
    /// <returns>The phases this half measured, to be added to <see cref="Build"/>'s.</returns>
    /// <remarks>
    /// **Apart from <see cref="Build"/> because the engine's order is view, then visibility, then
    /// bones** (B255). `CViewRender::RenderView` calls `SetUpView` before `BuildWorldLists` and
    /// `BuildRenderablesList`, and `SetupBones` is reached only from the draw of what survived. This
    /// project posed inside `Simulate`, which `FrameSequence.Run` runs BEFORE `PlaceCamera`, so the
    /// only frustum available at pose time was the previous frame's — and culling against a stale
    /// view pops entities in at the screen edge, which is a visible defect bought with a frame rate.
    ///
    /// **Selection is not simulation, and only the pose moved.** Everything in `Build` — turning
    /// players into props, resolving weapon models, the visibility filters, packing — is the
    /// engine's `UpdateAllSystems`, which `CHLClient::HudUpdate` runs before the view exists at all
    /// (B203). Moving that too would put the camera a tick behind the world it follows, which is the
    /// bug B203 fixed.
    /// </remarks>
    /// <param name="screen">The main view for the static props' screen fades (B432).</param>
    /// <param name="monitor">Whether a monitor can draw this frame; false leaves the first-person player unposed (B511).</param>
    public MomentPhases Pose(
        MomentInfo info,
        ViewFrustum frustum = default,
        RenderableViews views = default,
        (float X, float Y, float Z)? eye = null,
        ScreenFadeView? screen = null,
        bool monitor = true)
    {
        long posingAt = Stopwatch.GetTimestamp();

        // **This frame's pose half** (B581 rung 3): every list and per-entity buffer the draw reads by reference comes from
        // it, so the frame in flight, which was handed the other, keeps drawing while this one is posed. The count is the
        // scene's own source, never a caller's argument, so a seek's pose cannot pass a wrong one (review of rung 3).
        // **An entities-only pose is never drawn** (B876): a pre-roll batch's writes the third copy and moves no half, so the
        // frame between batches draws the last full frame's lists and the next full pose picks its half as before.
        int half = EntitiesOnly ? PoseHalves.Undrawn : _halves.Next(HandOffs?.Invoke() ?? 0);

        _posingHalf = half;
        _drawnHalf = EntitiesOnly ? _drawnHalf : half;
        _models.PoseHalf = half;
        _instances = _instancesByHalf[half];
        _viewmodelInstances = _viewmodelByHalf[half];

        // Only a monitor draws the first-person player (B511); without one his pass simulates and is not posed.
        _models.PosesUndrawn = monitor;

        // The main view for the static props' screen fades (B432), from the device beside the eye.
        _models.ScreenView = screen;

        EntityModelSet.PoseCounters before = _models.Counters;

        // **The view's own position, for the distance fade** (B268). It comes from the device that
        // built the frustum beside it rather than from a second reading of the camera, so the fade
        // measures from exactly where the cull did — one camera, or the two disagree about how far
        // away a prop is (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md#one-camera-or-the-cull-lies`).
        //
        // **In EVERY camera mode, which is B365.** This read `info.EyeCamera?.Origin`, and that is
        // null unless the viewer is in first person — so a free or chase camera measured no
        // distances at all. Two mechanisms went quiet with it: `UTIL_ComputeEntityFade`, which drew
        // every entity at full alpha however far away it was, and the areaportal window's distance
        // blend, which fell back to the brush's own renderamt and put a solid black `TOOLSBLACK`
        // panel in every window of the spawn the camera was standing in.
        //
        // **Valve has no such branch.** `CurrentViewOrigin()` is the render view's origin whatever
        // is driving it — `C_FuncAreaPortalWindow::GetDistanceBlend` (`c_func_areaportalwindow.cpp:131`)
        // and `UTIL_ComputeEntityFade` both just ask for it. The owner said so before it was
        // measured: *"this is a stv demo, pvs should update based on the camera, not a player
        // themselves"*.
        //
        // **`info.EyeCamera` remains the fallback** for callers with no device — the scene tests,
        // and any frame posed before a camera has been uploaded.
        _models.ViewOrigin = eye ?? info.EyeCamera?.Origin;

        // **The corpses need the DEMO's tick, not one derived from playback seconds** (B58). A
        // demo's ticks do not start at zero (`docs/memory/demo-ticks-do-not-start-at-zero.md`), so
        // `seconds / interval` is an offset into playback while a corpse's own `FirstTick` is
        // absolute. Comparing the two froze every corpse whose death tick was numerically past the
        // offset and made every other one simulate hundreds of ticks too many.
        _models.CurrentTick = info.Tick;

        // `gpGlobals->realtime` for the jiggle bones (B615); demo time stands in for a caller without a wall clock.
        _models.RealTime = info.RealTime ?? info.RunSeconds;
        _models.HoldsJiggle = info.HoldsJiggle;
        _models.JiggleJumps = info.JiggleJumps;

        // `FrameAdvance`'s restamped clock for a client-animated cycle, and the run clock the gesture layers step on (B880
        // review 14, item 5).
        ClockTheCycles(info);

        // `r_framecount` for the light cache: its miss budget is per frame (`LightcacheGet`, `0x1801b9cd0`).
        Lighting.Frame++;

        // The watcher's `r_lightaverage` and `r_lightinterp`, read at each draw as the engine reads them (B676).
        _models.LightAverage.Enabled = info.LightAverage;
        _models.LightAverage.Rate = info.LightInterp;
        _models.LightAverage.Limit = Lighting.WorldLightSlots;
        _models.AmbientBoost.Settings = info.AmbientBoost ?? AmbientBoostSettings.Default;
        long averagedBefore = _models.LightAverage.Draws;

        long sunBefore = Lighting.SunCalls;

        // **The econ effects are decided before any bone, and their fast-cull clears place this frame** (B69 g). The engine's
        // frame runs `ProcessOnDataChangedEvents` (a weapon's re-decision, tf_weaponbase.cpp:3525) and `SimulateEntities` (a
        // wearable's `ClientThink`, econ_wearable.cpp:428-433) before `ThreadedBoneSetup` and `CalcAimEntPositions`
        // (cdll_client_int.cpp:2193-2239), so a create's `RemoveEffects( EF_BONEMERGE_FASTCULL )` (econ_entity.cpp:1739) is
        // read by this frame's `GetAimEntOrigin` (c_baseanimating.cpp:5986-5999). The networked view model's model is named
        // first, so the decision's attachment lookup on it reads this frame's model, as `LookupAttachment` does.
        _models.ViewModelModel = info.FirstPerson && info.Followed is { } viewer
            ? Viewmodels?.MainHandAt(info.CurrentTick, viewer)?.ModelPath
            : null;
        if (!LightStep)
        {
            DecideEconParticles?.Invoke(info);
        }

        Uncull(info.CurrentTick);

        // Every pass's scene is this frame's or empty: a pass skipped below must not answer with last frame's props.
        _models.BeginScenes();

        _models.Instances(
            _drawn, _instances, Lighting.ModelLightingAt, Lighting.ModelSunAt, info.Seconds, frustum,
            views);

        EntityModelSet.PoseCounters pose = _models.Counters.Since(before);

        // **Read HERE, because `AddViewmodel` poses too and `Instances` resets the counter.** The
        // viewmodel's own call clears `Culled` and adds none of its own, so reading it after that
        // reports zero for every frame — which it did, and the zero was believed for one
        // measurement before the second `Instances` call was noticed. Same shape as the counters
        // above, which are differenced across this call for the same reason.
        int hidden = _models.CulledByVisibility;
        int unjudged = _models.Unjudgeable;

        // **And `Posed`, for the same reason, which it was not**: read after the undrawn pass it reported THAT pass —
        // the first-person player and his cosmetics, "posed 5" on f12 — and never the world's.
        int posed = _models.Posed;

        long sunWorld = Lighting.SunCalls - sunBefore;
        long undrawnAt = Stopwatch.GetTimestamp();

        if (_undrawn.Count > 0)
        {
            // Its own pass, read after the world's counters, so it is posed and in the scene for a decal but never drawn.
            // A monitor draws it as an ordinary model, so it lights through the light cache with dynamic lights, as the
            // world pass does (model draws pass LightcacheGet flags 0xf, `0x1800f1bd0` → `0x1801b9cd0`).
            _models.Instances(
                _undrawn, _undrawnByHalf[half], Lighting.ModelLightingAt, Lighting.ModelSunAt, info.Seconds,
                pass: EntityModelSet.UndrawnPass);
        }

        // The zoomed recorder, whom no view draws (B598), and the undrawn weapons (B903): simulated and in the scene, their
        // bones built on a decal's or a glow's demand.
        if (_hidden.Count > 0)
        {
            _models.Instances(
                _hidden, _hiddenInstances, Lighting.ModelLightingAt, Lighting.ModelSunAt, info.Seconds,
                pass: EntityModelSet.HiddenPass);
        }

        long undrawnTicks = Stopwatch.GetTimestamp() - undrawnAt;
        UndrawnCensus census = new(
            sunWorld, Lighting.SunCalls - sunBefore - sunWorld, _undrawn.Count, UndrawnInstances.Count);

        // **Where the SOLVER put each corpse, which is the only thing that can aim a camera at
        // one** (B58). A corpse's wire position is where it died; after physics it is somewhere
        // else, and that is the feature.
        //
        // **Once per fall, not once per rebuild.** `Fell` keeps every fall for the life of the
        // simulation, and this walked all of it on every rebuild: two corpses on f12 wrote the same
        // two warnings hundreds of times a second, and the log's per-line flush (`FileLogWriter`,
        // B191; off the caller since D230) then held the render thread for 131-396 ms at a time — the mid-playback hitches,
        // measured as pose "rest" landing exactly in the gap between two of these lines.
        foreach ((int entity, (int tick, int contacts, (double X, double Y, double Z) at))
            in _models.Corpses.Fell)
        {
            if (!_reportedFalls.Add((entity, tick)))
            {
                continue;
            }

            _render.LogWarning(
                "corpse {Entity} left the world at tick {Tick} with {Contacts} contacts, last " +
                "touching at {X:0.#} {Y:0.#} {Z:0.#}",
                entity,
                tick,
                contacts,
                at.X,
                at.Y,
                at.Z);
        }

        if (_models.Corpses.Count > 0 && _render.IsEnabled(LogLevel.Debug))
        {
            _render.LogDebug(
                "corpses stepped {Steps} ticks in {Seconds} ms, {Rebuilds} rebuilds in {Building} ms, {Impacts} impacts, {Mindists} mindists",
                _models.Corpses.Steps,
                (_models.Corpses.SteppingSeconds * 1000d).ToString("0", CultureInfo.InvariantCulture),
                _models.Corpses.Rebuilds,
                (_models.Corpses.BuildingTicks * 1000d / System.Diagnostics.Stopwatch.Frequency).ToString("0", CultureInfo.InvariantCulture),
                _models.Corpses.Physics?.Simulation.Environment.Impacts ?? 0,
                _models.Corpses.Physics?.Simulation.Mindists ?? 0);

            foreach ((int entity, System.Numerics.Vector3 root) in _models.Corpses.Roots)
            {
                _render.LogDebug(
                    "corpse {Entity} settled at {X} {Y} {Z} contacts {Contacts} born {Born} seeded {Seeded} blow {Blow}",
                    entity,
                    root.X.ToString("0.#", CultureInfo.InvariantCulture),
                    root.Y.ToString("0.#", CultureInfo.InvariantCulture),
                    root.Z.ToString("0.#", CultureInfo.InvariantCulture),
                    _models.Corpses.Contacts.TryGetValue(entity, out int touching) ? touching : -1,
                    _models.Corpses.Born.TryGetValue(entity, out int born) ? born : -1,
                    _models.Corpses.Seeded.TryGetValue(entity, out System.Numerics.Vector3 seed)
                        ? $"{seed.X:0.#} {seed.Y:0.#} {seed.Z:0.#}"
                        : "none",
                    _models.Corpses.Blows.TryGetValue(
                        entity, out (float X, float Y, float Z) blow)
                        ? $"{blow.X:0.#} {blow.Y:0.#} {blow.Z:0.#}"
                        : "none");
            }
        }

        // **Timed apart from the counters above, because the pose phase spans this too.** They are
        // read across `Instances` alone, so every millisecond spent building the viewmodel scene was
        // landing in the "bones" column — which is arrived at by subtraction, and a derived column
        // inherits every error of the ones it is derived from (B191).
        long viewmodelAt = Stopwatch.GetTimestamp();
        EntityModelSet.PoseCounters viewmodelBefore = _models.Counters;

        AddViewmodel(_posing, info);

        long viewmodelTicks = Stopwatch.GetTimestamp() - viewmodelAt;
        EntityModelSet.PoseCounters viewmodelCounters = _models.Counters.Since(viewmodelBefore);
        long posedAt = Stopwatch.GetTimestamp();

        ReportWeapons();

        long reportedAt = Stopwatch.GetTimestamp();

        ReportInstances();

        // A light step lit nothing and thought no light (D271).
        if (!LightStep)
        {
            // The world's lightmaps are rebuilt after this pass, so they read the lights as the frame drew them (B425).
            _dynamic.CopyTo(WorldLights);

            // After everything this frame lit, as `_Host_RunFrame_Render` calls `CL_DecayLights` after `SCR_UpdateScreen`.
            DecayDynamicLights(info);
        }

        return new MomentPhases(
            Total: Stopwatch.GetTimestamp() - posingAt,
            DrawList: 0,
            Models: 0,
            Pose: posedAt - posingAt,
            Weapons: reportedAt - posedAt,
            Viewmodel: viewmodelTicks,
            Counters: pose,
            Drawn: posed,
            // The static props are offered to the gather beside the list (finding 83 item 1), and its cull counts them.
            Selected: _drawn.Count + (_models.GathersStaticProps ? StaticProps.Count : 0),
            Hidden: hidden,
            Unjudgeable: unjudged,
            Undrawn: undrawnTicks,
            ViewmodelCounters: viewmodelCounters,
            ViewmodelSplit: _viewmodelSplit,
            UndrawnCensus: census,
            LightAveraged: (int)(_models.LightAverage.Draws - averagedBefore));
    }

    /// <summary>The client thinks that allocate dynamic lights this moment (B425), at the moment's time.</summary>
    /// <remarks>
    /// Only the one TF2 allocator a demo can drive from props: the LOCAL player's Dragon's Fury fireball
    /// (`tf_projectile_dragons_fury.cpp:509`, `GetOwnerEntity() == C_BasePlayer::GetLocalPlayer()`). The rest of the census
    /// — `light_dynamic`, `EF_BRIGHTLIGHT`/`EF_DIMLIGHT`, `TE_DynamicLight` — is in B425.
    /// </remarks>
    private void ThinkDynamicLights(IReadOnlyList<SceneProp> props, in MomentInfo info)
    {
        _dynamic.Time = (float)info.Seconds;

        if (info.Recorder is not { } local)
        {
            return;
        }

        foreach (SceneProp prop in props)
        {
            if (prop.OwnedBy == local && string.Equals(prop.ClassName, FireballClass, StringComparison.Ordinal))
            {
                DynamicLights.DragonsFury(_dynamic, prop.EntityIndex, (prop.Pose.X, prop.Pose.Y, prop.Pose.Z));
            }
        }
    }

    /// <summary>A players-only build — the seek's decal replay — held on the models, where it guards the main-sequence cache (B876).</summary>
    public bool PlayersOnly
    {
        get => _models.PlayersOnly;
        set => _models.PlayersOnly = value;
    }

    /// <summary>The clock the last moment shown was handed, or null when none was set (B876 session 5m).</summary>
    public ClientClock? FrameClock { get; private set; }

    /// <summary>The models' cycle and gesture clocks for this moment: one cached delegate over the moment's clock and tick.</summary>
    /// <param name="info">The moment.</param>
    /// <remarks>
    /// Per entity, from the tick it joined the client-side animation list (B880 review 15, item 4): the delegate reads the
    /// fields this sets, so a frame allocates nothing.
    /// </remarks>
    private void ClockTheCycles(in MomentInfo info)
    {
        // The frame's clock for the effects drawn after the moment (B876 session 5m): a seek's own after one.
        (_cycleClock, _cycleTick, _cycleInterval) = (info.Clock, info.Tick, info.SecondsPerTick);
        FrameClock = info.SetClock;

        // The live corpses age on the frame's clock too (`CorpsePhysics.Clock`): a seek's own after one. The record's pass
        // took its clock when it started and keeps it.
        if (info.SetClock is { } frameClock)
        {
            _models.Corpses.Clock = frameClock;
        }
        _models.CycleSecondsFrom = _cycleSecondsFrom ??= joined => MomentInfo.CycleSeconds(_cycleClock, joined, _cycleTick, _cycleInterval);
        _models.RunSeconds = info.RunSeconds;

        // Where the frame read on from: a jump starts the per-frame latch from the wire (B876 session 5m).
        _models.FrameReadFrom = info.ReadFrom;
    }

    private ClientClock _cycleClock = ClientClock.None;
    private double _cycleTick;
    private double _cycleInterval;
    private Func<int, double>? _cycleSecondsFrom;

    /// <summary>`CL_DecayLights` with the client's run time since the last one; a jump backwards is a seek, which clears the list.</summary>
    /// <remarks>
    /// The engine cannot seek, so the clear is ours: a light stamped in the future would otherwise outlive it. Decayed by
    /// the frame's time, which a slam does not move (<see cref="MomentInfo.RunSeconds"/>, B880 review 14 item 5), so a
    /// back-step of curtime is not mistaken for a seek. *Read* (B880 review 15, item 12): `CL_DecayLights`
    /// (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x18008c5f0</c>) takes `GetFrameTime()` for the decay and
    /// `GetTime()` for the die test (<see cref="DynamicLights.Decay"/>), and returns first on a frame time of 0 or less — so
    /// a frame the pause holds (<see cref="ClientClock.HeldAtThePauseFloor"/>) neither decays, kills nor clears, and keeps
    /// the last run time: the viewer's own pause draws the whole tick, a step back that is no seek (B880 review 16, item 2).
    /// A scrub while paused is a seek like any other (review 17, item 2): back a tick or more clears, forward decays. **The
    /// floor and the seek are told on the demo's tick** (review 18, item 2): a server pause holds the run clock, so a paused
    /// scrub back inside one moved the run time less than a tick and passed for the floor; the demo tick never holds.
    /// </remarks>
    private void DecayDynamicLights(in MomentInfo info)
    {
        if (_decayedAt is { } last)
        {
            if (ClientClock.HeldAtThePauseFloor(info.Playing, info.Tick, last.Tick, 1d))
            {
                return;
            }

            if (info.Tick < last.Tick)
            {
                _dynamic.Clear();
            }
            else
            {
                _dynamic.Decay((float)(info.RunSeconds - last.Run));
            }
        }

        _decayedAt = (info.Tick, info.RunSeconds);
    }

    /// <summary>When the last <see cref="Pack"/> began, in stopwatch ticks — the first writer of the models' frames a HUD paint fork must finish before (finding 105 B7).</summary>
    public long PackedAt { get; private set; }

    /// <summary>
    /// The static props' lighting built as the level loaded (B607), with the static states it holds: since B642 one per
    /// lit prop, which a colour-mesh prop's decal light reads (`engine.dll` `0x1800eac60` builds it with the colour mesh).
    /// </summary>
    /// <param name="ticks">The precache's own clock, this load.</param>
    private void ReportStaticPropLightingAtLoad(long ticks)
    {
        // **This level's share, not the process's** (B642 review): the counters are lifetime totals, and a second level, or
        // a lighting object kept across one, would otherwise report the sum. Each read is taken against the last report.
        (int States, long StateTicks, int Baked, int Lists) now =
            (Lighting.StaticStateBuilds, Lighting.StaticStateBuildTicks, _models.BakedBuilds, Lighting.StyledListsBuilt);
        (int States, long StateTicks, int Baked, int Lists) last = _loadReported;

        _loadReported = now;

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _render.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"static-prop lighting at load, this level: {ticks * 1000d / Stopwatch.Frequency:0.0} ms; static states " +
                $"{now.States - last.States} built, {(now.StateTicks - last.StateTicks) * 1000d / Stopwatch.Frequency:0.0} ms; " +
                $"colour meshes {now.Baked - last.Baked}; styled lists {now.Lists - last.Lists}"));
    }

    /// <summary>The counters as the last load report read them, so the next reports only its own level's.</summary>
    private (int States, long StateTicks, int Baked, int Lists) _loadReported;

    /// <summary>Hands the set to the device if anything grew it since the last upload — for a writer after the moment's show.</summary>
    /// <remarks>
    /// **The HUD's paint packs models in the call** (B779 reviews 15-16: `EntityModelSet.LoadMdl`, as the engine's panels
    /// load and draw in one frame, basemodelpanel.cpp:407, mdlpanel.cpp:185), and it runs in the overlay, after
    /// <see cref="Pack"/> — which runs from the moment's show, and not at all on a paused frame with a still camera. So the
    /// frame calls this after the overlay and before the draw. Nothing grown, nothing done: an unchanged frame costs a bool.
    /// </remarks>
    public void UploadGrown() => UploadIfGrown(HudPaintRoute);

    /// <summary>Hands the level's precache to the device with the load, before any moment (B933 part 1).</summary>
    /// <remarks>
    /// The engine loads a model's data when it is precached (`Studio_LoadModel` → `Mod_TouchAllData` →
    /// `IMDLCache::TouchAllData_Old`, under `mod_touchalldata` and `mod_forcetouchdata`, both "1"), so the level's model data
    /// is in the cache before its first frame; where the engine builds the device's buffers is *not read*. Before this the first moment uploaded it: 1,252 ms on z1800's first frame
    /// (measurements/2026-12-13-b933-opening-stall.md). Without a device yet, the first moment still does.
    /// </remarks>
    public void UploadPrecached() => UploadIfGrown(PrecacheRoute);

    private void UploadIfGrown(string route)
    {
        if (!_models.Grown || Upload is not { } upload)
        {
            return;
        }

        UploadNow(upload, route);
    }

    /// <summary>The upload line's route for the moment's own upload (`Pack`), which also names every packed path.</summary>
    public const string MomentRoute = "moment";

    /// <summary>The upload line's route for the HUD overlay's upload (`UploadGrown`).</summary>
    public const string HudPaintRoute = "hud paint";

    /// <summary>The upload line's route for the level's precache, uploaded with the load (`UploadPrecached`).</summary>
    public const string PrecacheRoute = "precache";

    /// <summary>The upload line's route for the first-person viewmodel's upload (`AddViewmodel`).</summary>
    public const string ViewmodelRoute = "viewmodel";

    /// <summary>Uploads the whole set and marks it uploaded, reporting a stall and the count.</summary>
    /// <param name="upload">The device.</param>
    /// <param name="route">Which route asked (<see cref="MomentRoute"/>, <see cref="HudPaintRoute"/>,
    /// <see cref="ViewmodelRoute"/>, review 33 item 4, review 35 item 1); the line and any STALL warning name it. The
    /// per-path names follow from it, not from a second argument (review 34 item 2): only the moment's own upload names
    /// every packed path, so a HUD paint that grows the set by one model does not list the whole set again (review 32
    /// item 6).</param>
    private void UploadNow(IModelUpload upload, string route)
    {
        bool namePaths = route == MomentRoute;
        long uploadedAt = Stopwatch.GetTimestamp();

        // What is handed over, counted before the hand-over: once the world is up the set lets its copy go after an
        // upload (B407), so a count read afterwards says 0 vertices for a set that just uploaded hundreds of models. Two
        // counts, because after a release the set holds only what was packed since (review 33 item 1): the new vertices
        // this upload hands over, and the total on the device after it (`VertexBase`, what went up before, plus those).
        int models = _models.Count;
        int vertices = _models.Vertices.Count;
        int total = _models.VertexBase + vertices;

        upload.UploadModels(_models);

        _models.Uploaded();

        double uploadSeconds = (Stopwatch.GetTimestamp() - uploadedAt) / (double)Stopwatch.Frequency;

        if (uploadSeconds > StallSeconds)
        {
            // **The whole buffer is rebuilt whenever the set GROWS**, so this is not a one-off cost
            // at load: it is paid again every time a model nobody has seen yet comes into view, and
            // it gets more expensive as the set gets bigger.
            // Stryker disable all : the String mutator wraps the interpolated literal in a
            // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
            // and Safe Mode then drops every mutation in this method — B410.
            _render.LogWarning(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"STALL ({route}) uploading {vertices} vertices took " +
                    $"{uploadSeconds * 1000d:0} ms because the model set grew to {models}"));

            // Stryker restore all
        }

        // **Logged because a model that draws nothing looks exactly like one that was never uploaded.** The counts
        // separate the two: no vertices in total means the packing failed, and vertices with no instances means the
        // posing did. **New** vertices are 0 legitimately in two cases: every model packed since the last upload failed to
        // load (`PackModels` marks the set grown before it asks for the geometry, so a missing file or an empty model still
        // grows it; review 35 item 4), or nothing has been packed at all (`Pack` gets here with nothing grown when the
        // device has no models, as on an empty first frame; review 36). After a release with models packed, 0 new while
        // the device holds none is a fault.
        // **The model count is the whole set**, not what this upload added — a set only grows (review 34 item 1).
        // **Here, on every upload, whoever asked for it** (B779 gate): the HUD's overlay uploads through `UploadGrown`, and
        // when it ran first the moment's own pass returned before a line it alone wrote, so a load said nothing of what it
        // packed.
        _render.LogDebug(
            "{Message}",
            $"entity models ({route}): {models} models in the set, {vertices} new vertices, {total} vertices in all");

        if (!namePaths || !_render.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        // **Named, not counted.** A count says how many arrived and nothing about which are missing,
        // and "the health packs are not drawing" is a question about names.
        foreach (string path in _models.Paths)
        {
            string indices = string.Join(
                ", ",
                _models.Batches(path).Select(batch => $"{batch.MaterialIndex}x{batch.VertexCount}"));

            _render.LogDebug("{Message}", $"  packed {path}: {indices}");
        }
    }

    /// <summary>Reads whatever geometry this moment needs, and uploads it if the set grew.</summary>
    /// <remarks>
    /// **Timed because nothing else times it, which is how it hid.** `Add` reads and decodes an MDL
    /// the first time a model path appears, and the upload rebuilds the whole packed vertex buffer —
    /// both in one frame, and both outside the pose and draw counters. A frame that spent a second
    /// here reported no time anywhere and only ever showed as "everything freezes for half a second".
    /// </remarks>
    private void Pack(double seconds, Func<int, string?>? occupant)
    {
        long addedAt = Stopwatch.GetTimestamp();

        // **The dynamic loader's per-frame step, before this frame's references** (D283 group D, `UpdateDynamicModels`):
        // taken here only when no render frame took it since (<see cref="StepLoads"/>, <see cref="ModelLoader.StepAtUnlessStepped"/>):
        // a pass's frame or a pre-roll's, whose clock is the demo's, as the 1x playthrough's is (D270).
        // **Not in a players-only show** (review 4, Fable F1): a seek's decal replay re-shows earlier ticks, which no
        // playthrough frame steps again, and its lists hold the players alone, which would release every other reference.
        if (!PlayersOnly)
        {
            _ = StepLoadsNow(Loader?.StepAtUnlessStepped(seconds, LoadsFrozen));

            // Each entity's reference on its model, which queues a dynamic model nobody loaded and releases one left behind.
            Loader?.Reference(_drawn, _hidden, _undrawn, occupant);
        }

        // **`Grown` as well as this call's own answer** (B363). The set can grow outside any call
        // this class makes — a map packs its detail models at the level boundary — and asking only
        // "did MY Add add something" left that geometry in the set and off the device.
        // The hidden pass's and the monitor's too: a holstered weapon a seek meets has never been drawn, and a followed
        // player's weapon in first person is in the monitor's list only, so neither model was ever read (B903).
        bool grewHidden = _models.Add(_hidden);
        bool grewUndrawn = _models.Add(_undrawn);
        bool grew = _models.Add(_drawn) || grewHidden || grewUndrawn || _models.Grown;

        double addSeconds = (Stopwatch.GetTimestamp() - addedAt) / (double)Stopwatch.Frequency;

        if (addSeconds > StallSeconds)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a
            // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
            // and Safe Mode then drops every mutation in this method — B410.
            _render.LogWarning(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"STALL reading models took {addSeconds * 1000d:0} ms for {_drawn.Count} props, " +
                    $"{_hidden.Count} hidden and {_undrawn.Count} undrawn " +
                    $"({_models.Count} packed); this frame is a freeze"));

            // Stryker restore all
        }

        // **Valve's own pass, under Valve's own name.** `UpdateClientSideAnimations` →
        // `SimulateEntities` → `ThreadedBoneSetup` is the engine's order
        // (`cdll_client_int.cpp:2188-2210`). It has to follow `Add` because nothing on the wire
        // carries a player's sequence and choosing one needs the model's merged sequence table.
        _models.UpdateClientSideAnimations(_drawn);

        // **The engine's list is every client-animating entity, drawn or not** — the first-person player included, or
        // he is posed in whatever sequence he last had: standing while the server crouched him, 29 units off his hitboxes.
        _models.UpdateClientSideAnimations(_undrawn);
        _models.UpdateClientSideAnimations(_hidden);

        // `InterpolateServerEntities`, then each client-side entity's per-frame `LATCH_ANIMATION_VAR` latch (B876 session 5h):
        // both before `SimulateEntities` reads the pose parameters (`cdll_client_int.cpp:2156`, `:2189`).
        _models.LatchAnimationVariables(_drawn, seconds);
        _models.LatchAnimationVariables(_undrawn, seconds);
        _models.LatchAnimationVariables(_hidden, seconds);

        // **An old demo's sequence numbers, into today's models** (B380, D160) — after `Add`, which
        // loads the tables they translate into, and before `Instances`, whose `Simulate` advances each
        // cycle by its sequence.
        _models.TranslateEraSequences(_drawn);
        _models.TranslateEraSequences(_undrawn);
        _models.TranslateEraSequences(_hidden);

        // **`grew` alone is wrong the moment a second demo is opened (B148).** The packed set lives
        // across demos, so after a switch it already holds what the new demo needs and does not grow
        // — but the GPU buffer it was uploaded into is gone. Every posed model then took the "posed
        // before any geometry was uploaded" branch, 440,412 times in one five-minute run.
        // Stryker disable once : a mutant that empties the guard body leaves 'upload'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Upload is not { } upload)
        {
            // **Reported once, because forgetting this draws NOTHING and says nothing** (B193). The
            // set has grown — there is geometry to hand over — and no device to hand it to, so every
            // model will be posed against a vertex buffer the renderer never received. That is
            // B148's symptom, and B148 took a 37 MB log to find.
            //
            // **Conditioned on there being VERTICES, not merely on having taken this branch.** The
            // first version fired for an idle viewer with nothing packed at all — where an absent
            // device is not a fault and cannot be one — which a control test caught. A warning that
            // fires before anything is wrong is how a real warning stops being read.
            if (!_reportedNoUpload && _models.Vertices.Count > 0)
            {
                _reportedNoUpload = true;

                _render.LogWarning(
                    "{Message}",
                    "no model upload: the packed set grew but nothing set MomentScene.Upload, so " +
                    "no entity geometry will reach the device");
            }

            return;
        }

        // **Asked, not remembered** (B148, B219). "Has the set grown" is this side's business and
        // "is the geometry still on the device" is the other side's, and a bool here could only ever
        // be a belief about the second. Three callers of `ClearWorld` proved it: one was paired with
        // a reset, one was not and emptied the map of models until a restart, and the third cannot
        // reach this class to be paired at all.
        //
        // The device answers from `_packedModels`, so nothing can forget to say so.
        if (!grew && upload.HasModels)
        {
            return;
        }

        // The count is said by the upload itself (`UploadNow`), on every route; the names on this one.
        UploadNow(upload, MomentRoute);
    }

    /// <summary>The main viewmodel's bob state — `CTFViewModel::m_BobState` — stepped as frames advance (B525).</summary>
    private readonly ViewmodelBob _viewmodelBob = new();

    /// <summary>Poses whatever the first-person view shows at this moment.</summary>
    /// <remarks>
    /// **A viewmodel has no position of its own, so this is where it gets one.** Its table is
    /// declared <c>BEGIN_NETWORK_TABLE_NOBASE</c> and carries no origin and no angles at all — the
    /// demo names the model and the pose, and <c>CBaseViewModel::CalcViewModelView</c> starts it at
    /// the eye:
    ///
    /// <code>
    /// QAngle vmangles = eyeAngles;
    /// Vector vmorigin = eyePosition;
    /// </code>
    ///
    /// **The bob, the lag and the shake that follow in the engine are deliberately not copied.**
    /// Every one of them is a function of movement and elapsed time rather than of anything the
    /// recording holds, so reproducing them would be this viewer inventing motion — which is the one
    /// thing it exists not to do. What is drawn is where the weapon was; how it swayed is not in the
    /// file. **Re-read for B523 and no longer the whole truth:** TF's lag is nothing by default
    /// (`cl_wpn_sway_interp` 0, `tf_viewmodel.cpp:85-96`), so not drawing it is parity; the BOB is
    /// the engine's arithmetic on the player's speed (`tf_weaponbase.cpp:4845`), which the recording
    /// does hold — an open divergence, filed in RISKS B523 (4), not a choice.
    ///
    /// Mirrored, because a viewmodel is drawn mirrored and the cull flips with it. Getting that
    /// wrong does not fail, it draws the weapon inside out.
    /// </remarks>
    /// <summary>The team of the player occupying an entity slot, or null.</summary>
    /// <remarks>
    /// **The OWNER'S team is what the engine asks for**, in two places that both used to get it
    /// wrong or not ask at all: `CEconItemView::GetSkin( iTeam, … )` takes
    /// `pOwner->GetTeamNumber()` (B242), and `GetNumAttachedModels( GetTeamNumber() )` takes the
    /// same. Not the followed player's — in first person the viewer follows the recording's own
    /// camera and there is no followed player at all.
    ///
    /// Null for an entity no player occupies, which is the honest answer for a dropped weapon and
    /// leaves the caller to decide rather than guessing a side.
    /// </remarks>
    /// <summary>How alight the player in an entity slot is, 0 to 1 (B336).</summary>
    /// <param name="entity">The slot, or null for a prop nobody owns.</param>
    /// <param name="players">This moment's players.</param>
    /// <returns><c>CProxyBurnLevel</c>'s value, and zero where nothing is burning.</returns>
    /// <remarks>
    /// **Zero is the engine's own resting value**, not a fallback: `CProxyBurnLevel` starts
    /// `flResult` at 0 and leaves it there unless a burn start time is set. So an unowned prop, a
    /// player who is not alight, and a demo too old to carry the condition all answer the same
    /// thing the engine answers.
    /// </remarks>
    private static float BurnLevelOf(int? entity, IReadOnlyList<ScenePlayer> players)
    {
        if (entity is null)
        {
            return 0f;
        }

        // Indexed: `players` is interface-typed, and a `foreach` boxed its enumerator per prop per frame (B599).
        for (int playerAt = 0; playerAt < players.Count; playerAt++)
        {
            ScenePlayer player = players[playerAt];

            if (player.EntityIndex == entity)
            {
                return player.BurningFor is { } since ? MaterialProxies.BurnLevel(since) : 0f;
            }
        }

        return 0f;
    }

    /// <summary>Each prop's `ValidateModelIndex` with the drawn frame's flags (B873 review 6, item 2), in place.</summary>
    /// <param name="drawn">The props.</param>
    /// <param name="players">This moment's players, for a parachute owner's condition.</param>
    /// <param name="frame">The frame's vision flags; null for a caller with no recording, which validates no vision choice.</param>
    /// <param name="validated">The copies made for earlier frames, reused while their sample and model stand; null for none.</param>
    /// <param name="headset">The TF2VRH's lookups; null for none.</param>
    /// <remarks>
    /// **No copy a frame for an unchanged prop** (B873 review 7, S5): a track's sample is cached between frames
    /// (`ScenePropTrack.Live`), so the same sample validated to the same model is handed the copy made the first time.
    /// </remarks>
    internal static void ValidateModels(
        List<SceneProp> drawn,
        IReadOnlyList<ScenePlayer> players,
        VisionFrame? frame,
        ValidatedProps? validated = null,
        HeadsetLookup? headset = null)
    {
        for (int index = 0; index < drawn.Count; index++)
        {
            SceneProp prop = drawn[index];
            string? headsetModel = headset?.ModelFor(prop, players);

            if (prop.Vision is not { } vision || frame is null)
            {
                // No overrides and no creation model to differ: `GetWorldModelIndex` is the headset's or the wire's.
                if (headsetModel is not null && !string.Equals(headsetModel, prop.ModelPath, StringComparison.Ordinal))
                {
                    drawn[index] = validated?.Copy(prop, headsetModel)
                        ?? prop with { ModelPath = headsetModel, Kind = ScenePropTrack.Classify(headsetModel) };
                }

                continue;
            }

            bool parachuteActive = false;

            if (vision.ParachuteOwner is { } owner)
            {
                for (int playerAt = 0; playerAt < players.Count; playerAt++)
                {
                    parachuteActive |= players[playerAt].EntityIndex == owner
                        && players[playerAt].Conditions.Has(ParachuteActiveCondition);
                }
            }

            string model = frame.Resolve(prop.ModelPath, vision, parachuteActive, headsetModel);

            if (!string.Equals(model, prop.ModelPath, StringComparison.Ordinal))
            {
                drawn[index] = validated?.Copy(prop, model) ?? prop with { ModelPath = model, Kind = ScenePropTrack.Classify(model) };
            }
        }

        validated?.EndFrame();
    }

    /// <summary>`TF_COND_PARACHUTE_ACTIVE` (`tf_shareddefs.h:770`).</summary>
    private const int ParachuteActiveCondition = 80;

    /// <summary>
    /// Each model's first arrival tick in `modelprecache` or `DynamicModels`: what `modelinfo->GetModelIndex( name )` can find
    /// by a tick; null for no recording. Set by the demo's systems.
    /// </summary>
    public IReadOnlyDictionary<string, int>? ModelTables { get; set; }

    /// <summary>Each model's first arrival in the two model tables, for <see cref="ModelTables"/>.</summary>
    /// <param name="arrivals">The timeline's precache arrivals.</param>
    /// <returns>Model name to the tick it first arrived, case ignored as the tables' lookup ignores it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="arrivals"/> is null.</exception>
    public static Dictionary<string, int> FirstModelArrivals(IEnumerable<PrecacheArrival> arrivals)
    {
        ArgumentNullException.ThrowIfNull(arrivals);

        Dictionary<string, int> first = new(StringComparer.OrdinalIgnoreCase);

        foreach (PrecacheArrival arrival in arrivals)
        {
            if (arrival.Table is ModelPrecache.TableName or ModelPrecache.DynamicTableName)
            {
                first.TryAdd(arrival.Name, arrival.Tick);
            }
        }

        return first;
    }

    /// <summary>What `spy_invis` and `invis` bind for one prop.</summary>
    /// <param name="prop">The entity being drawn.</param>
    /// <param name="players">This moment's players.</param>
    /// <param name="recorder">The local player's entity index, or null for a SourceTV viewer.</param>
    /// <param name="serverTime">The server clock the cloak ramps on.</param>
    /// <param name="followed">Whom the first-person camera follows: a viewmodel's owner.</param>
    /// <returns>Nobody cloaked for an entity no player owns.</returns>
    /// <remarks>
    /// **The player is found the way both proxies find it**: the entity itself, its move parent (a worn item), or its
    /// owner (a weapon, a viewmodel). `invis` gives the LOCAL player's own entities the viewmodel remap
    /// (`tf_viewmodel.cpp:575`); everyone else gets `GetEffectiveInvisibilityLevel`, which caps all but the recorder's
    /// enemies at 0.95 — so a SourceTV viewer, on no team, sees every cloaked spy as a faint shimmer.
    ///
    /// **A cloaked corpse** — a Your Eternal Reward victim's, <see cref="SceneProp.CorpseInvisibility"/> — is the
    /// `C_TFRagdoll` branch of both proxies: `spy_invis` writes the corpse's own percent and no tint
    /// (`c_tf_player.cpp:1720-1725`), and `invis` leaves that value alone (`tf_viewmodel.cpp:565-572`). No cap: the
    /// corpse is nobody's teammate.
    ///
    /// **Not ported, named:** the cosmetics on that corpse. `CreateBoneAttachmentsFromWearables` attaches them with
    /// `AttachEntityToBone( this, … )` where `this` is the PLAYER (`c_tf_player.cpp:10240`), so whose invisibility they
    /// take is the living player's — not what this project hangs them on.
    /// </remarks>
    /// <param name="motionCloak">
    /// `m_bMotionCloak` per player (<see cref="Hud.TfHudPlayerClass.HasMotionCloak(ScenePlayer, Func{ScenePlayer, SceneItem, string, float, float}?)"/>);
    /// null treats every watch as ordinary.
    /// </param>
    /// <param name="halloweenScenario">`m_halloweenScenario`, for the Hightower stealth spell's cap.</param>
    public static CloakBind CloakOf(
        SceneProp prop,
        IReadOnlyList<ScenePlayer> players,
        int? recorder,
        float serverTime,
        int? followed,
        Func<ScenePlayer, bool>? motionCloak = null,
        int halloweenScenario = 0)
    {
        ArgumentNullException.ThrowIfNull(prop);
        ArgumentNullException.ThrowIfNull(players);

        if (prop.CorpseInvisibility > 0f)
        {
            return new CloakBind(prop.CorpseInvisibility, prop.CorpseInvisibility);
        }

        // A viewmodel's player is `pVM->GetOwner()` — whoever the first-person camera follows; its props carry
        // synthetic indices of their own. A viewmodel wearable there is not `FirstPerson` and finds its owner below.
        int? viewmodelOwner = prop.FirstPerson ? followed : null;
        int owner = viewmodelOwner ?? prop.OwnedBy ?? prop.AttachedTo ?? prop.EntityIndex;
        ScenePlayer? found = null;
        ScenePlayer? local = null;

        // Indexed: `players` is interface-typed, and a `foreach` boxed its enumerator per prop per frame (B599).
        for (int playerAt = 0; playerAt < players.Count; playerAt++)
        {
            ScenePlayer player = players[playerAt];

            if (player.EntityIndex == owner)
            {
                found = player;
            }

            if (player.EntityIndex == recorder)
            {
                local = player;
            }
        }

        if (found is not { } player2)
        {
            return default;
        }

        bool motion = motionCloak?.Invoke(player2) ?? false;
        float percent = PlayerInvisibility.Percent(player2, serverTime, motion);

        if (percent <= 0f)
        {
            return default;
        }

        float effective = PlayerInvisibility.Effective(
            percent, player2.IsEnemy, player2.EntityIndex, local?.ObserverMode, local?.ObserverTarget,
            PlayerInvisibility.HalloweenSpellStealth(player2.Conditions, halloweenScenario));

        // `pWpn && pWpn->HasMotionCloak() && GetSpyCloakMeter() <= 0.f` (tf_viewmodel.cpp:594-598).
        float invis = player2.EntityIndex == recorder
            ? PlayerInvisibility.LocalWeapon(
                percent, player2.Conditions.Has(StealthedBlink), motionCloakDry: motion && (player2.CloakMeter ?? 0f) <= 0f)
            : effective;

        bool body = prop.OwnedBy is null && prop.AttachedTo is null && prop.EntityIndex == player2.EntityIndex;

        return new CloakBind(
            effective,
            invis,
            body ? CloakPass.TeamTint(player2.Team) : null,
            Undrawn: body && effective >= 1f)
        {
            PlayerPercent = body ? percent : 0f,
        };
    }

    /// <summary>`TF_COND_STEALTHED_BLINK` (tf_shareddefs.h:699).</summary>
    private const int StealthedBlink = 9;

    /// <summary>
    /// The screen overlay material this moment draws over the frame, or null — the recorder's slot, while the camera is
    /// in his eyes (see <c>Core.Scene.ScreenOverlay</c>).
    /// </summary>
    public string? ScreenOverlay { get; private set; }

    /// <summary>
    /// The local player's <c>GetVisionFilterFlags</c> this moment — what <c>IsLocalPlayerUsingVisionFilterFlags</c> tests
    /// (`cdll_util.cpp:125`); <c>TF_VISION_FILTER_PYRO</c> is 1 (B478).
    /// </summary>
    public int ViewerVisionFlags { get; private set; }

    /// <summary>The validated copies of the frames before, reused while their sample and model stand (B873 review 7, S5).</summary>
    private readonly ValidatedProps _validated = new();

    /// <summary>The same for the no-draw weapons of <see cref="_holstered"/> (B903 review 10), which end their own frame.</summary>
    private readonly ValidatedProps _validatedHidden = new();

    /// <summary>The jarate multiplier for the player in an entity slot (B336).</summary>
    /// <param name="entity">The slot, or null for a prop nobody owns.</param>
    /// <param name="players">This moment's players.</param>
    /// <returns><c>CProxyUrineLevel</c>'s value, white where nobody is jarate'd.</returns>
    /// <remarks>
    /// **The team is the one the VIEWER sees, and this uses the player's own** — a divergence, and
    /// it is stated rather than hidden. The engine tints for the DISGUISE team when a disguised spy
    /// is seen by the other side (`c_tf_player.cpp:1946-1953`); reproducing that needs the same
    /// enemy-of-the-recorder test `Disguise` already applies, and it is not wired here yet. It
    /// changes the tint only for a jarate'd disguised spy, which needs both conditions at once.
    ///
    /// **No demo checked contains `TF_COND_URINE` at all**, so this has never been exercised on
    /// real data — see B336. White for everyone is exactly what an unimplemented proxy produced, so
    /// nothing regresses either way.
    /// </remarks>
    private static (float Red, float Green, float Blue) UrineTintOf(
        int? entity, IReadOnlyList<ScenePlayer> players)
    {
        return PlayerOf(entity, players) is { } player
            ? MaterialProxies.YellowLevel(player.Conditions.Has(PlayerConditions.Urine), isBlue: player.Team == SceneTeams.Blu)
            : (1f, 1f, 1f);
    }

    /// <summary>The player in an entity slot among this moment's players, or null.</summary>
    private static ScenePlayer? PlayerOf(int? entity, IReadOnlyList<ScenePlayer> players) => PlayerLookup.Of(players, entity);

    private static int? TeamOf(int? entity, IReadOnlyList<ScenePlayer> players) => PlayerOf(entity, players)?.Team;


    private void AddViewmodel(List<ScenePlayer> players, in MomentInfo info)
    {
        long enteredAt = Stopwatch.GetTimestamp();
        _viewmodelSplit = default;

        // **Reported once when first person is on and the source is missing, because that pair is a
        // WIRING fault rather than an ordinary state.** A viewer with no demo open legitimately has
        // no source and must not throw — but it is also not in first person. When it is, an unset
        // source and a demo that genuinely carries no viewmodel look identical from the outside, and
        // the first of those shipped: nothing assigned `Viewmodels` when this moved out of the form,
        // so the weapon never drew and the suite stayed green (B193).
        // **`DrawViewmodel` is part of the condition, not just of the guard below** (B166). With
        // `r_drawviewmodel 0` nothing was going to be drawn, so an unset source is not a wiring
        // fault — warning about it would be the same mistake as warning in third person, which the
        // clause above already avoids.
        if (info.FirstPerson && info.DrawViewmodel && Viewmodels is null && !_reportedNoViewmodels)
        {
            _reportedNoViewmodels = true;

            _render.LogWarning(
                "{Message}",
                "no viewmodel source: first person is on but nothing set MomentScene.Viewmodels, " +
                "so no weapon will be drawn in hand");
        }

        // **`r_drawviewmodel` is checked here because this is where the engine checks it** (B166).
        // `ClientModeTFNormal::ShouldDrawViewModel` (`clientmode_tf.cpp:584`) gates the whole
        // viewmodel on it, and it ships `"1"` — so a viewer that never read it behaved correctly for
        // anyone who had not turned it off, and wrongly for the owner, who had.
        //
        // It joins the existing early return rather than getting one of its own: every clause here
        // means "draw no weapon in hand", and they must all drop the camera the same way.
        // Stryker disable all : a mutant that empties the guard body leaves 'source', 'follower'
        // and 'camera' unassigned below (CS0165), and Safe Mode then drops every mutation in
        // this method — B410.
        if (!info.DrawViewmodel ||
            !info.FirstPerson ||
            Viewmodels is not { } source ||
            info.Followed is not { } follower ||
            info.EyeCamera is not { } camera)
        {
            // **Dropping the camera is how "draw none" is said.** The instance list is owned by the
            // pose step and survives paused frames on purpose, so leaving it populated while first
            // person is off would keep a weapon on screen after V was pressed.
            ViewmodelCamera = null;
            return;
        }

        // Stryker restore all

        // **Resolved from the players this moment already sampled**, rather than being handed in.
        // The arms come from the class script exactly as the body does, and the weapon from the item
        // schema — both questions the scene can answer for itself now that it holds the roster.
        //
        // **This resolves the holder at a different tick than the original did, deliberately.**
        // `MainForm` looked them up at `_transport.CurrentTick` — a whole tick — while the props
        // being drawn were sampled at the FRACTIONAL tick. Reading them off the sampled roster makes
        // the weapon and the world agree on which moment they are showing, which is the off-by-one
        // that produces "the weapon is one frame stale". In practice the two resolve identically,
        // because the fields consulted here — `PlayerClass`, `WeaponItem`, `WeaponClass` — are
        // retained entity state rather than interpolated values, so both land on the same frame.
        ScenePlayer? held = null;

        // Indexed: `players` is interface-typed, and a `foreach` boxed its enumerator per prop per frame (B599).
        for (int playerAt = 0; playerAt < players.Count; playerAt++)
        {
            ScenePlayer player = players[playerAt];

            if (player.EntityIndex == follower)
            {
                held = player;
                break;
            }
        }

        string? hands = held is { PlayerClass: { } playerClass }
            ? Appearance.Hands(playerClass)
            : null;

        // **What light the viewmodel is actually given, said once** (B170). Measured against TF2 in
        // the same room with `mat_hdr_level 0` and `mat_specular 0`: TF2's scattergun reads 81 to
        // 108 on its metal, ours 11 to 28 — about twenty times darker in linear terms, while world
        // surfaces beside it are within thirty percent. So the weapon is not washed out because its
        // reflection is too strong; the reflection is roughly right and the DIFFUSE under it has
        // almost nothing in it.
        //
        // This prints the cube the eye samples, which is the input that claim rests on.
        if (!_reportedViewmodelLight)
        {
            _reportedViewmodelLight = true;

            AmbientCube atEye = Lighting.ComputeLighting(
                camera.Origin.X, camera.Origin.Y, camera.Origin.Z);

            _render.LogInformation(
                "{Message}",
                $"viewmodel light at ({camera.Origin.X:0}, {camera.Origin.Y:0}, {camera.Origin.Z:0}): " +
                $"luminance {AmbientCube.Luminance(atEye):0.####}, " +
                $"+Z ({atEye.PositiveZ.Red:0.###}, {atEye.PositiveZ.Green:0.###}, {atEye.PositiveZ.Blue:0.###}), " +
                $"-Z ({atEye.NegativeZ.Red:0.###}, {atEye.NegativeZ.Green:0.###}, {atEye.NegativeZ.Blue:0.###}), " +
                $"sun {(Lighting.SunAt(camera.Origin.X, camera.Origin.Y, camera.Origin.Z) is null ? "none" : "reaching")}");
        }

        // **Ask the VIEWMODEL which weapon it is showing, not the player** (B222). The engine sends
        // `m_hWeapon` on `DT_BaseViewModel` (`baseviewmodel_shared.cpp:567`) — one handle, per
        // viewmodel, stating exactly what is in that hand. The player's `m_hActiveWeapon` is a
        // reconstruction of the same fact and can disagree with it: it is the PLAYER's state, and a
        // viewmodel is a separate entity with its own lifetime.
        //
        // The model still comes from the item schema either way, because that is where Valve gets
        // it: `pItem->GetPlayerDisplayModel( iClass, team )`, `econ_entity.cpp:1167`. Only the
        // question "which weapon" moves.
        SceneViewmodel? inHand = source.MainHandAt(info.CurrentTick, follower);

        // **The player's active weapon still decides, and the viewmodel's own is REPORTED beside
        // it** (B222). Switching the decision to `m_hWeapon` did not fix the reported dropout, so it
        // is reverted with the other unverified edits of 2026-08-28 — but the decode stays, because
        // the two answers disagreeing is exactly what the parity rebuild needs to know and nothing
        // measures it otherwise. Valve asks the viewmodel; we ask the player; this line is where
        // that gap becomes visible instead of theoretical.
        string? weaponModel = held is { } holder ? Weapons.For(holder) : null;

        string? fromViewmodel = inHand is { WeaponItem: not null } or { WeaponClassName: not null }
            ? Weapons.For(inHand.Value.WeaponItem, inHand.Value.WeaponClassName, held?.PlayerClass)
            : null;

        // **Which weapon the follower is holding, reported when it CHANGES.** Measured 2026-08-28: a
        // demoman's sticky launcher vanishes for a few frames at a time and the viewmodel pass keeps
        // reporting "2 drawn" throughout — because the second prop has silently become his PRIMARY
        // (the Iron Bomber, `c_quadball`), not because anything stopped being drawn. `MomentScene`
        // already warned about this exact trap eight lines below: *"the count says two and cannot
        // say two of WHAT."*
        //
        // **Three fields, because they split the fault three ways and nothing else can.**
        // `m_hActiveWeapon` naming the wrong entity is a decode question; the right entity with the
        // wrong class is an entity-table question; the right class resolving to the wrong model is a
        // schema question. One line distinguishes all three, and without it the only visible symptom
        // is a weapon that is sometimes absent.
        if (!string.Equals(weaponModel, _lastWeaponModel, StringComparison.Ordinal) &&
            _render.IsEnabled(LogLevel.Debug))
        {
            _render.LogDebug(
                "{Message}",
                $"held weapon changed at tick {info.CurrentTick}: " +
                $"{_lastWeaponModel ?? "(none)"} -> {weaponModel ?? "(none)"}, " +
                $"m_hActiveWeapon {held?.ActiveWeapon?.ToString(CultureInfo.InvariantCulture) ?? "(none)"}, " +
                $"class {held?.WeaponClass ?? "(none)"}, " +
                $"item {held?.WeaponItem?.ToString(CultureInfo.InvariantCulture) ?? "(none)"}, " +

                // **Alive or dead, because it decides whether "no weapon" is a defect at all**
                // (B222). `m_hActiveWeapon` reading invalid for 9.5 seconds is CORRECT for a dead
                // player — TF2 shows no viewmodel either — and is our bug if he is alive and the
                // property was merely not re-sent, since an unsent property means unchanged rather
                // than invalid. One field separates the two and nothing else in the log can.
                //
                // LifeState: 0 alive, 1 dying, 2 dead (`LIFE_*`, shareddefs.h).
                $"lifeState {held?.LifeState?.ToString(CultureInfo.InvariantCulture) ?? "(unsent)"}, " +
                $"drawn {held?.Drawn.ToString() ?? "(none)"}, " +

                // What the VIEWMODEL says it is holding, from `m_hWeapon`. Valve uses this and we
                // use the line above; printing both is the only way to see them disagree.
                $"m_hWeapon says {fromViewmodel ?? "(none)"}");

            _lastWeaponModel = weaponModel;
        }

        // **A dead player has no viewmodel at all, and Valve's demo camera is where that is
        // decided** (B222). `C_HLTVCamera::CalcInEyeCamView` (`hltvcamera.cpp:307`) opens with
        //
        //     if ( !pPlayer->IsAlive() )
        //     {
        //         // if dead, show from 3rd person
        //         CalcChaseCamView( eyeOrigin, eyeAngles, fov );
        //         return;
        //     }
        //     ...
        //     pPlayer->CalcViewModelView( eyeOrigin, eyeAngles );
        //
        // so a dead spectated player never reaches `CalcViewModelView` — there is no viewmodel to
        // draw, because the view is not in his eyes any more.
        //
        // **What this was doing instead, and what it looked like.** The weapon vanished correctly:
        // `m_hActiveWeapon` reads invalid on death, so `Weapons.For` returned null and the weapon
        // prop was never built. The ARMS carried on being posed and drawn for as long as the player
        // stayed dead — 23 seconds in the measured case — which reads on screen as "the weapon
        // disappeared", because floating hands at this field of view are easy to miss. The owner
        // found them only by shrinking the window: *"there are floating hands you cant see them at
        // regular resolution"*.
        //
        // **`IsAlive()` is exactly `m_lifeState == LIFE_ALIVE`** (`baseentity_shared.h:106`,
        // `LIFE_ALIVE` = 0 at `public/const.h:275`). A null life state means the recording never
        // said, which is ordinary for anyone but the followed player in a POV demo — treated as
        // alive, because drawing the viewmodel is the normal case and an absent property means
        // "unchanged" rather than "dead".
        // **Liveness is the CAMERA's business, not the viewmodel's, and putting it here was wrong.**
        // `C_BaseViewModel::ShouldDraw` (`c_baseviewmodel.cpp:277`) is the whole of the engine's
        // test on a demo:
        //
        //     if ( engine->IsHLTV() )
        //     {
        //         return ( HLTVCamera()->GetMode() == OBS_MODE_IN_EYE &&
        //                  HLTVCamera()->GetPrimaryTarget() == GetOwner() );
        //     }
        //
        // Two conditions, both about the camera, and no liveness term anywhere. Death is handled one
        // level up by `C_HLTVCamera::CalcInEyeCamView`, which switches a dead target to the chase
        // camera — implemented now in `SpectatorView.Eye`, where the citation lives.
        //
        // **What this gate did instead**: kept the first-person camera in a dead player's skull and
        // emptied his hands, which is a state the engine never produces. It took the viewmodel off
        // screen for the whole of every death and was reported as the viewmodel simply being gone.
        // Half a mechanism is not parity, and a comment citing Valve does not make it so.
        bool alive = held?.LifeState is null or LifeAlive;

        // **`CTFViewModel::CalcViewModelView`, in its order** (B525): the eye; the weapon's min-mode offset along the
        // eye's own axes when the watcher asks for it (`tf_viewmodel.cpp:196-221`); then the base, where the weapon
        // adds its bob from its OWNER's speed (`baseviewmodel_shared.cpp:402`). The bob steps once a frame and only
        // while a frame advances, so a paused capture draws whatever the playing before it left — nothing, from a
        // fresh seek.
        ViewmodelPlacement eye = MinViewmodel.Offset(
            new ViewmodelPlacement(
                camera.Origin.X,
                camera.Origin.Y,
                camera.Origin.Z,
                camera.Angles.Pitch,
                camera.Angles.Yaw,
                camera.Angles.Roll),
            info.UseMinViewmodels,
            MinViewmodel.OffsetAttribute(held, Weapons.Items));

        // No weapon, no bob: `if ( pWeapon != NULL )` guards the call.
        if (weaponModel is not null)
        {
            _viewmodelBob.Calc(held?.Speed, (float)info.Seconds, info.Playing);
            eye = _viewmodelBob.Add(eye);
        }

        long buildAt = Stopwatch.GetTimestamp();

        ViewmodelSceneResult scene =
            _viewmodels.Build(
                source,
                info.CurrentTick,
                follower,
                eye,
                hands,
                weaponModel,
                info.Seconds,
                info.IntervalPerTick,

                // **The team of the weapon's OWNER**, which is what `GetSkin` takes — not the
                // followed player's (B242). In first person the viewer follows the recording's own
                // camera and `info.Followed` is null, so `held` is null and passing its team passed
                // nothing at all. The viewmodel knows who owns it; ask about that entity.
                entity => TeamOf(entity, players),

                // B515: the watcher's `cl_flipviewmodels`, and each item's own `flip_viewmodel`.
                info.FlipViewModels,
                item => Weapons.Items?.FlipsViewmodel(item) ?? false,

                // B771: the wearables that follow a viewmodel, judged in `Build`.
                _viewmodelWearables,

                // B876 session 5m: the frame's clock — a seek's own after one.
                info.SetClock);

        long addAt = Stopwatch.GetTimestamp();

        if (scene.Props.Count == 0)
        {
            // **Not a warning when he is simply dead**, which is a state rather than a fault and
            // lasts for a whole respawn. Warning for every other way of reaching zero props, which
            // are all defects worth seeing.
            //
            // **`alive` survives as a diagnostic only.** It no longer decides whether to build the
            // viewmodel — the camera does that now — but it still separates "he is dead, so of
            // course there is nothing" from "he is alive and holding nothing", which are different
            // faults and used to be one silent line.
            if (alive)
            {
                _render.LogWarning(
                    "{Message}",
                    $"no viewmodel for entity {follower} at tick {info.CurrentTick}");
            }
            else if (_lastAlive && _render.IsEnabled(LogLevel.Debug))
            {
                _render.LogDebug(
                    "{Message}",
                    $"entity {follower} is dead (lifeState " +
                    $"{held?.LifeState?.ToString(CultureInfo.InvariantCulture) ?? "?"}), so there " +
                    "is no viewmodel — Valve shows a dead spectated player in third person");
            }

            _lastAlive = alive;
            _lastViewmodelSkin = null;
            ViewmodelCamera = null;
            return;
        }

        _lastAlive = alive;

        // **Whether the set grew, because packing is not uploading.** `Add` fills this process's
        // copy of the geometry; the renderer keeps its own on the GPU and only receives it when
        // `UploadModels` is called. The viewmodel's Add was once ignoring that signal, so the arms
        // were packed, posed, instanced, transformed correctly and submitted against geometry the
        // renderer did not have. **Through `UploadNow`**, which marks the set uploaded: a direct call left `Grown` set, and
        // the HUD paint's `UploadGrown` then handed the whole set over again (B779 review 35 item 1).
        if (_models.Add(scene.Props) && Upload is { } upload)
        {
            UploadNow(upload, ViewmodelRoute);
        }

        // **The viewmodel is where the owner saw it** (B380): a 2008 sticky launcher's `draw` is 2 in
        // its own era and `fire` in today's model. Translated after `Add` loads today's table.
        _viewmodelProps.Clear();
        _viewmodelProps.AddRange(scene.Props);
        _models.TranslateEraSequences(_viewmodelProps);

        long instancesAt = Stopwatch.GetTimestamp();

        if (scene.Changed)
        {
            // **Names each prop, because the count says two and cannot say two of WHAT.** The merged
            // arms model already carries a weapon part — c_soldier_arms pairs as hands, sleeves and
            // w_rocketlauncher — so a second prop naming the same geometry draws the gun twice.
            foreach (SceneProp shown in scene.Props)
            {
                _render.LogDebug(
                    "{Message}",
                    $"  viewmodel prop '{shown.ModelPath}' seq {shown.Pose.Sequence}");
            }
        }

        // Where the eye is, so the viewmodel's own report can measure itself against it (B222).
        _models.ViewmodelEye = (camera.Origin.X, camera.Origin.Y, camera.Origin.Z);

        // **The view `FormatViewModelAttachment` reads**, set here beside the eye and from the same
        // camera. `SetupBones_AttachmentHelper` corrects every attachment it resolves through a
        // virtual whose base body is empty; this is the pass where that virtual is not empty, and
        // leaving it null on every other pass is that empty body.
        _models.ViewmodelProjection = new ViewmodelProjection(
            (camera.Origin.X, camera.Origin.Y, camera.Origin.Z),
            AngleVectors.Right(camera.Angles.Yaw),
            AngleVectors.Up(camera.Angles.Pitch, camera.Angles.Yaw),
            AngleVectors.Forward(camera.Angles.Pitch, camera.Angles.Yaw),
            camera.FieldOfView,
            info.ViewmodelFieldOfView);

        // **One call for all of them, because Instances CLEARS the list it is given.** Posing the
        // arms and then the weapon into the same list threw the arms away and drew the gun alone.
        long poseAt = Stopwatch.GetTimestamp();

        _models.Instances(
            _viewmodelProps,
            _viewmodelInstances,
            Lighting.ModelLightingAt,
            Lighting.ModelSunAt,
            info.Seconds,

            // **Named, because this pass shares the world pass's tally.** It passes no frustum, so
            // its `off-screen` count is structurally zero — read as the world pass's, that is a
            // working cull reported as a broken one.
            pass: EntityModelSet.ViewmodelPass);

        long posed = Stopwatch.GetTimestamp() - poseAt;

        // **Who owns the viewmodel and what team they are on, once per change** (B242). The skin
        // family is decided from the OWNER, and every wrong answer so far has been about not
        // knowing who that is: `MomentInfo.Followed` is null in first person because the viewer
        // follows the recording's own camera, and a viewmodel that names no owner cannot be asked.
        // A count of materials cannot tell those apart; this can.
        //
        // **When the SKIN changes, not whenever the viewmodel does** (B595). `scene.Changed` fires on every sequence
        // change, and each line WAS a flushed file write on this thread — 90-118 ms a line on f12, every one of the
        // in-play `viewmodel` stalls. The flush is off this thread since D230; the line stays once per skin for volume.
        long skinLogAt = Stopwatch.GetTimestamp();

        if (scene.Changed && scene.Props.Count > 0 && scene.Props[0].Pose.Skin != _lastViewmodelSkin)
        {
            _lastViewmodelSkin = scene.Props[0].Pose.Skin;

            _render.LogInformation(
                "{Message}",
                $"viewmodel skin: {scene.Props[0].Pose.Skin}");
        }

        long skinLog = Stopwatch.GetTimestamp() - skinLogAt;

        if (scene.Changed)
        {
            _render.LogDebug(
                "{Message}",
                $"viewmodel at tick {info.CurrentTick}: {scene.Props.Count} props, " +
                $"{_viewmodelInstances.Count} instances");
        }

        ViewmodelCamera = new FreeCamera
        {
            Origin = camera.Origin,
            Angles = camera.Angles,
            Aspect = camera.Aspect,
            FarZ = camera.FarZ,
            FieldOfView = info.ViewmodelFieldOfView,
            NearZ = ViewmodelPass.NearPlane,
        };

        long endedAt = Stopwatch.GetTimestamp();
        _viewmodelSplit = new ViewmodelSplit(
            buildAt - enteredAt, addAt - buildAt, instancesAt - addAt, posed, endedAt - instancesAt - posed - skinLog, skinLog);
    }

    /// <summary>The last <see cref="AddViewmodel"/>'s split; zero when it returned early (B595).</summary>
    private ViewmodelSplit _viewmodelSplit;

    /// <summary>The viewmodel skin last logged, so the line is written once per skin (B595).</summary>
    /// <remarks>
    /// Cleared when the viewmodel goes away (death, no weapon, a seek onto either), the same moment
    /// `ViewmodelScene` forgets its own last report, so a skin that returns is logged again. A new demo
    /// builds a new presenter and so a new scene. Compares <c>Props[0]</c> only, which is always the main hand:
    /// `ViewmodelScene` appends the off-hand after it, and the two share a team's skin family.
    /// **Deliberately NOT cleared by the early return above** (first person off, `DrawViewmodel` off): the line
    /// reports a skin CHANGE, and toggling V does not change the skin, so writing it again on the way back would be
    /// the noise B595 removed.
    /// </remarks>
    private int? _lastViewmodelSkin;

    /// <summary>Says once when players are being drawn with nothing to dress them from.</summary>
    /// <remarks>
    /// **A null object is the right default and it hides a missed wiring, so it has to say so.**
    /// <see cref="NoAppearance"/> answers null to every question, which is correct for a machine
    /// with no TF2 — and identical, from the outside, to a scene nobody ever handed a real
    /// appearance to. The visible result of the second is every player drawn with a null
    /// <c>Pose.Slot</c>, so their weapon animations quietly fall back to the generic primary forms.
    /// Nothing throws, and no test that does not read <c>Slot</c> can tell.
    ///
    /// That is exactly the failure `docs/memory/logs-are-the-debugger.md#a-null-object-default-hides-a-missed-wiring`
    /// records — 193 call sites converted, the suite green, and the log 202 lines shorter. It was
    /// nearly repeated here: moving `ShowMoment` out dropped the `EnsureWeaponRoles` call, and only
    /// an analyzer noticing the method had become unreachable caught it.
    ///
    /// **Warning rather than Debug, and once rather than per frame.** It reports a wiring fault
    /// rather than per-frame detail, so it must survive `developer 0` — and B191's lesson is about
    /// lines that REPEAT, not lines that happen once.
    /// </remarks>
    private void ReportUndressedPlayers(IReadOnlyList<ScenePlayer> players)
    {
        if (_reportedNoAppearance || players.Count == 0 || Appearance is not NoAppearance)
        {
            return;
        }

        _reportedNoAppearance = true;

        _render.LogWarning(
            "{Message}",
            $"no player appearance: {players.Count.ToString(CultureInfo.InvariantCulture)} " +
            "players will draw with no weapon animation slot. Either the game's archives are not " +
            "open, or nothing set MomentScene.Appearance.");
    }

    /// <summary>Whether the undressed-players warning has already been given.</summary>
    private bool _reportedNoAppearance;

    /// <summary>Whether the missing-viewmodel-source warning has already been given.</summary>
    private bool _reportedNoViewmodels;

    /// <summary>Whether the light the viewmodel receives has been reported (B170).</summary>
    private bool _reportedViewmodelLight;

    /// <summary>Whether the missing-upload warning has already been given.</summary>
    private bool _reportedNoUpload;

    /// <summary>Says where every carried weapon is, once a second.</summary>
    /// <remarks>
    /// **Nothing at all unless someone is listening** (B191). Everything below walks every instance,
    /// formats nine numbers per weapon and joins them — work CA1873 exists to keep out of a disabled
    /// log — and then writes a line, which is a disk flush. Measured 2026-08-25 on the moment
    /// ledger: `weapons 193.6` of a 198 ms scene rebuild, with every other column at a millisecond
    /// or less. The rate limit already held it to once a second; once a second is still enough to be
    /// the worst frame in that second.
    /// </remarks>
    private void ReportWeapons()
    {
        if (!_render.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        long now = Stopwatch.GetTimestamp();

        if (now - _weaponReportedAt < Stopwatch.Frequency)
        {
            return;
        }

        _weaponReportedAt = now;

        static bool IsWeapon(string path) =>
            path.Contains("/weapons/", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("\\weapons\\", StringComparison.OrdinalIgnoreCase);

        int inScene = 0;
        int atOrigin = 0;
        int owned = 0;
        int attached = 0;
        string first = None;

        foreach (SceneProp prop in _drawn)
        {
            if (!IsWeapon(prop.ModelPath))
            {
                continue;
            }

            inScene++;

            if (prop.OwnedBy is not null)
            {
                owned++;
            }

            if (prop.AttachedTo is not null)
            {
                attached++;
            }

            // The signature of a carried weapon that never got a transform: an owner, no attachment,
            // and the world origin.
            if (prop.Pose is { X: 0f, Y: 0f, Z: 0f })
            {
                atOrigin++;

                if (first == None)
                {
                    // Stryker disable all : the String mutator wraps the interpolated literal
                    // in a ternary that cannot bind to string.Create's interpolated-string
                    // handler (CS1620), and Safe Mode then drops every mutation in this
                    // method — B410.
                    first = string.Create(
                        CultureInfo.InvariantCulture,
                        $"{System.IO.Path.GetFileNameWithoutExtension(prop.ModelPath)}" +
                        $" entity {prop.EntityIndex}" +
                        $" owner {prop.OwnedBy?.ToString(CultureInfo.InvariantCulture) ?? "-"}" +
                        $" attached {prop.AttachedTo?.ToString(CultureInfo.InvariantCulture) ?? "-"}");

                    // Stryker restore all
                }
            }
        }

        int instanced = 0;
        int drawnAtOrigin = 0;
        string drawn = None;

        foreach (ModelInstance instance in _instances)
        {
            if (!IsWeapon(instance.ModelPath))
            {
                continue;
            }

            instanced++;

            // **Where it actually DRAWS, which is its bones and not its matrix** (D88). A skinned
            // model's bones are in world space and its model matrix is deliberately identity, so
            // reading the matrix reports (0,0,0) for every correctly placed weapon in the game.
            //
            // This line said "9 AT THE ORIGIN" on a demo where all nine had merged onto their owners
            // correctly — 2 of 5 bones on weapon_bone, confirmed in the same log. An instrument that
            // reports a defect which is not there costs exactly what a missing one does.
            (float x, float y, float z) = instance.Bones is { Count: > 0 } bones
                ? (bones[0][3], bones[0][7], bones[0][11])
                : (instance.Matrix[12], instance.Matrix[13], instance.Matrix[14]);

            if (x == 0f && y == 0f && z == 0f)
            {
                drawnAtOrigin++;
            }

            if (drawn == None)
            {
                // Stryker disable all : the String mutator wraps the interpolated literal in a
                // ternary that cannot bind to string.Create's interpolated-string handler
                // (CS1620), and Safe Mode then drops every mutation in this method — B410.
                drawn = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{System.IO.Path.GetFileNameWithoutExtension(instance.ModelPath)}" +
                    $" at ({x:0}, {y:0}, {z:0})" +
                    $" [{(instance.Bones is { Count: > 0 } ? "bone" : "matrix")}]");

                // Stryker restore all
            }
        }

        // Stryker disable all : the String mutator wraps the interpolated literal in a
        // ternary that cannot bind to string.Create's interpolated-string handler (CS1620),
        // and Safe Mode then drops every mutation in this method — B410.
        _render.LogDebug(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"weapons: {inScene} in the scene, {instanced} instanced, " +
                $"{owned} owned, {attached} attached; " +
                $"{atOrigin} sent no origin of their own, which is what a bone merge looks like; " +
                $"{drawnAtOrigin} DRAWN AT THE ORIGIN; " +
                $"first without an origin {first}; first instanced {drawn}"));

        // Stryker restore all
    }

    /// <summary>What the weapon report says when it found none, in both halves.</summary>
    private const string None = "none";

    /// <summary>Says which props survive first-person filtering, once per followed entity.</summary>
    /// <remarks>
    /// **Says what it is deciding about, because three fixes have now been aimed at this from a
    /// screenshot.** The question is never "is something wrong" — it is which prop is still drawn
    /// and what it claims about its owner, and no count can answer that.
    /// </remarks>
    private void ReportFirstPersonKeeps(int looking)
    {
        if (_lastFirstPersonReport == looking || !_render.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        _lastFirstPersonReport = looking;

        foreach (SceneProp prop in _drawn)
        {
            if (prop.EntityIndex == looking ||
                prop.AttachedTo == looking ||
                prop.OwnedBy == looking)
            {
                continue;
            }

            _render.LogDebug(
                "{Message}",
                $"first person keeps entity {prop.EntityIndex} '{prop.ModelPath}' " +
                $"attachedTo={prop.AttachedTo?.ToString(CultureInfo.InvariantCulture) ?? "-"} " +
                $"ownedBy={prop.OwnedBy?.ToString(CultureInfo.InvariantCulture) ?? "-"} " +
                $"(following {looking})");
        }
    }

    /// <summary>Names what is drawn, when the set changes.</summary>
    private void ReportInstances()
    {
        if (_instances.Count == _lastInstanceCount || !_render.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        _lastInstanceCount = _instances.Count;

        // **Named and counted.** "Some models are missing" is a question about which, and a total
        // cannot answer it — a demo only carries what the recorder could see, so an absent pickup
        // may be correct rather than broken.
        string names = string.Join(
            ", ",
            _instances
                .GroupBy(instance => instance.ModelPath, StringComparer.Ordinal)
                .Select(group => $"{group.Count()}x{group.Key}"));

        // **How many were actually lit, not just how many were drawn.** A model with no cube draws
        // at full brightness and looks like a rendering fault; the count is what says whether the
        // leaf lookup found anything, without anyone having to judge by eye.
        int unlit = _instances.Count(instance => instance.Light == default(AmbientCube));

        // Debug, because "the instance count changed" happens whenever a prop enters or leaves the
        // visible set — measured at 13 lines in 10 seconds of ordinary play, which is per-frame
        // detail wearing a change guard (B191).
        _render.LogDebug(
            "{Message}", $"drawing {_instances.Count} posed models ({unlit} unlit): {names}");
    }

    /// <summary>How long a phase may take before it is worth reporting, in seconds.</summary>
    /// <remarks>
    /// **Its own threshold rather than the frame loop's**, even though the numbers agree: this one
    /// is applied to one step of a scene rebuild, and the viewer's is applied to a whole frame. A
    /// constant carries no scope.
    /// </remarks>
    public const double StallSeconds = 0.03;
}

/// <summary>A game nobody has installed: every player is undressed and nothing resolves.</summary>
/// <remarks>
/// **A real object rather than a null field** (D83). The scene asks the same question whether or not
/// TF2 is present, and a null here is the shape that hid a missed wiring across 193 call sites once.
/// </remarks>
internal sealed class NoAppearance : IPlayerAppearance
{
    /// <summary>The only instance, since it holds nothing.</summary>
    public static NoAppearance Instance { get; } = new();

    /// <inheritdoc/>
    public string? ModelOf(int playerClass) => null;

    /// <inheritdoc/>
    public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) => null;


    /// <inheritdoc/>
    public string? Hands(int playerClass) => null;

    /// <inheritdoc/>
    /// <remarks>
    /// **Null, and deliberately.** A sequence name has no general case to fall back on — it is a string inside a
    /// file this machine does not have. Answering anything but null would name a sequence no model declares.
    /// </remarks>
    public SceneTaunt? TauntForScene(string scene) => null;

    /// <inheritdoc/>
    /// <remarks>
    /// **Nothing, which is the honest answer and also the safe one.** Without `items_game.txt` we
    /// cannot know what a hat replaces, and a player drawn with every default part is a player
    /// wearing their own hair under a cosmetic — the state this viewer was in before B352, and a
    /// far better failure than removing a part on a guess.
    /// </remarks>
    public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) => ItemBodygroups.None;
}
