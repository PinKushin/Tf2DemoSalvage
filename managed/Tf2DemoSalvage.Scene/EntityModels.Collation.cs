using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

public sealed partial class EntityModelSet
{
    /// <summary>How many props the frustum rejected on the last <see cref="Instances"/> call.</summary>
    /// <remarks>
    /// **Exposed so the cull can be proved to be doing something and not everything.** A cull that
    /// rejects nothing is the bug this replaced; a cull that rejects everything is a black screen.
    /// Both are the same code path with a wrong frustum, and only the count tells them apart.
    /// </remarks>
    public int Culled { get; private set; }

    /// <summary>How many the VISIBILITY half rejected, of those the frustum kept (B254).</summary>
    /// <remarks>
    /// Counted apart from the frustum's share because the two answer different questions and only
    /// the split says whether the PVS half is wired: a zero here with a non-zero <see cref="Culled"/>
    /// means the tree or the visible set never arrived, which is indistinguishable from "everything
    /// in the frustum is also in the PVS" without it.
    /// </remarks>
    public int CulledByVisibility { get; private set; }

    /// <summary>How many props the cull could not judge, because their box is degenerate.</summary>
    /// <remarks>
    /// **A model with no render bounds is kept, never point-tested** — the empty-box rule. Counted
    /// because if it is most of them the cull is nearly inert and the count is the only thing that
    /// says so: a constant survivor ratio whatever the camera does looks identical to "everything
    /// really is visible".
    /// </remarks>
    public int Unjudgeable { get; private set; }

    /// <summary>How many props actually reached bone setup.</summary>
    /// <remarks>
    /// **The honest count, and it replaces one that was not.** `Drawn` was reported as
    /// `selected - culled`, which counts every prop the drawability and render-mode filters rejected
    /// as though it had been posed - brush models and sprites among them. That made the survivor
    /// ratio look flat whatever the camera did and nearly sent this audit after the frustum.
    /// </remarks>

    /// <summary>Which entities the main view drew, or would with a model: by the frustum, the leaf cull and the map's occluders.</summary>
    /// <remarks>
    /// **This was `PosedEntities`, it was filled at bone setup, and it served two questions that are
    /// not the same question** (B385). Its own remark claimed *"the engine gates interpolation on
    /// `IsVisible()`, which is the LAST render's answer … it is what Valve does"* — and `IsVisible()`
    /// is `m_hRender != INVALID_CLIENT_RENDER_HANDLE` (`c_baseentity.h:691`), which
    /// `UpdateVisibility` sets from `ShouldDraw() &amp;&amp; !IsDormant()` (`c_baseentity.cpp:1421`).
    /// No frustum, no frame, no skeleton. Filled where it was, it held no brush entity at all, so no
    /// door in any map was ever interpolated. The client's entity answers `ShouldInterpolate` itself now.
    ///
    /// **What is left is the one consumer that genuinely wanted a cull.**
    /// `C_TFRagdoll::IsRagdollVisible` is `engine->IsBoxInViewCluster` and then `engine->CullBox`
    /// around the corpse's origin (`c_tf_player.cpp:1350`), so a corpse's fade timer really does turn
    /// on the frustum — and now gets a set filled by the frustum rather than by bone setup, which also
    /// admits the brushless and the baked.
    /// </remarks>
    public IReadOnlySet<int> InView => _inView;

    /// <summary>
    /// <see cref="InView"/> and what an occluder hid from it: what `IsBoxInViewCluster` and `CullBox` keep, which is all a corpse's fade asks
    /// (`c_tf_player.cpp:1350-1366`, B1229).
    /// </summary>
    public IReadOnlySet<int> InCluster => _inCluster;

    private readonly HashSet<int> _inCluster = [];

    /// <summary>The world pass's name, which decides whether <see cref="InView"/> is cleared.</summary>
    /// <remarks>
    /// A constant because the string is written in three places — the default argument, the clear, and
    /// the tally's own line — and two of them agreeing is not enough.
    /// </remarks>
    public const string WorldPass = "world";

    /// <summary>
    /// The pass for players posed but not drawn — the first-person one. `DoAnimationEvents` returns when
    /// <c>!IsVisible()</c> (`c_baseanimating.cpp:3569`), so nothing this pass walks fires an event.
    /// </summary>
    public const string UndrawnPass = "undrawn";

    /// <summary>
    /// The pass for what no view draws, a monitor's included: the zoomed local player (B598), for a decal's bones, and every
    /// weapon a player carries but does not draw, for a crit glow's hitboxes (B903). Simulated and in the scene, posed only
    /// on a query's demand.
    /// </summary>
    public const string HiddenPass = "hidden";

    /// <summary>Whether the undrawn pass builds instances — true only when a monitor will draw them this frame (B511).</summary>
    public bool PosesUndrawn { get; set; } = true;

    /// <summary>Whether a pass is posed for no view: <see cref="HiddenPass"/>, or <see cref="UndrawnPass"/> with no monitor.</summary>
    private bool PosesNothing(string pass) =>
        string.Equals(pass, HiddenPass, StringComparison.Ordinal) ||
        (!PosesUndrawn && string.Equals(pass, UndrawnPass, StringComparison.Ordinal));

    /// <summary>
    /// The pass for shadow casters no view drew, posed for their cells (<see cref="ShadowInstances"/>, B723): it puts nothing in <see cref="InView"/>, since no view drew them.
    /// </summary>
    public const string ShadowPass = "shadow";

    /// <summary>The same for what is outlined through a wall (B1228): a pass of its own, since one run twice in a frame is taken for a new frame.</summary>
    public const string GlowPass = "glow";

    /// <summary>The viewmodel's pass — the arms and the gun, posed after the world (`MomentScene.AddViewmodel`).</summary>
    public const string ViewmodelPass = "viewmodel";

    private readonly HashSet<int> _inView = [];

    /// <summary>The last world pass's views, which the particle effects collate by; null before the first.</summary>
    public CollationView? WorldView { get; private set; }

    public int Posed { get; private set; }

    /// <summary>The renderables of the world pass, kept per leaf across frames — <c>CClientLeafSystem</c> (B262).</summary>
    private ClientLeafSystem _leafSystem = OneLeaf();

    private BspLeafTree? _tree;
    private int[] _everyLeaf = [0];

    private static readonly int[] PlaceZero = [0];

    private static ClientLeafSystem OneLeaf() => new(1, static (_, _, into) => into.Add(0));

    private readonly Dictionary<(int Entity, string Model, int Occurrence), int> _handleOf = [];
    private readonly List<(int Entity, string Model, int Occurrence)> _staleEntities = [];
    private readonly CollatedRenderables _mainCollated = new();
    private readonly CollatedRenderables _skyCollated = new();

    // Each water view's collation (B711), grown to the most water views a frame has drawn.
    private readonly List<CollatedRenderables> _waterCollated = [];
    private int _waterViews;

    // Each monitor view's collation (B711, B715), grown to the most a frame has drawn, and how many this frame had.
    private readonly List<CollatedRenderables> _monitorCollated = [];
    private int _monitorViews;

    // Each collated handle's entry in `_ordered`, so a water view's entry finds the prop the main view already gathered.
    private readonly Dictionary<int, int> _orderedOfHandle = [];

    // The box the collation filed each prop by — `CalcRenderableWorldSpaceAABB`, computed once a frame and carried to the
    // instance rather than computed again; null for a pass that is not collated. `OutsideMain` marks a prop only a water
    // view collated.
    private readonly List<(SceneProp Prop, int Place, int? Bucket, bool InSky, (float, float, float, float, float, float)? Box, bool OutsideMain)> _ordered = [];
    private static readonly Func<int, LeafRenderGroup> Opaque = static _ => LeafRenderGroup.Opaque;

    /// <summary>Registers this pass's props and collates each view's leaves into <see cref="_ordered"/>.</summary>
    /// <param name="props">What exists at this tick.</param>
    /// <param name="frustum">The main view's volume; an unbuilt one culls nothing.</param>
    /// <param name="views">The views' leaf lists.</param>
    /// <param name="pass">The pass; only the world pass is collated.</param>
    /// <remarks>
    /// **The registration is reconciled against the tick's props**: a prop keeps its handle while its entity
    /// persists, is re-linked only when its box moved (<c>RenderableChanged</c>), and leaves when it does — so a seek
    /// is just a frame in which many boxes moved, and nothing can be filed where it no longer is (D131's hazard).
    ///
    /// **The render group is not asked here**: whether a model is translucent is the material system's answer, in
    /// the render layer; everything is collated as opaque so the bucket comes from the box, and the device files the
    /// translucent from this order. The answer to WHICH renderables and in WHAT order is the same either way.
    ///
    /// **A view list that is null means no view walk ran** (a caller with no device): every leaf is listed, so the
    /// frustum alone decides. **An empty list collates nothing**, which is the engine's loop over zero leaves.
    /// </remarks>
    private void Collate(IReadOnlyList<SceneProp> props, ViewFrustum frustum, RenderableViews views, string pass)
    {
        _ordered.Clear();
        _orderedOfHandle.Clear();
        _waterViews = 0;
        _monitorViews = 0;

        if (!string.Equals(pass, WorldPass, StringComparison.Ordinal))
        {
            foreach (SceneProp prop in props)
            {
                if (CanDraw(prop))
                {
                    _ordered.Add((prop, 0, null, false, null, false));
                }
                else
                {
                    _tally.NotDrawable(prop);
                }
            }

            return;
        }

        SweepResolved();

        // Each handle claimed this frame and what it draws, filled as the walk claims it.
        Dictionary<int, (SceneProp Prop, (float, float, float, float, float, float) Box)> byHandleNow = _propByHandle;
        byHandleNow.Clear();

        foreach (SceneProp prop in props)
        {
            // **An empty path joins the undrawable kinds** (PARITY-AUDIT finding 5): no-batches for one model is a
            // load failure, a prop with no model at all is a gap — `DrawTally` keeps them apart.
            if (!CanDraw(prop))
            {
                _tally.NotDrawable(prop);
                continue;
            }

            // One the physics holds can move and stay the same object, so it is filed by where it is and never by which it is (B1219).
            bool unparented = prop.AttachedTo is null;
            ProjectedShadows.ShadowPhysics? held = unparented ? SimulatedShadow(prop) : null;
            bool fixedProp = unparented && held is null;

            if (fixedProp)
            {
                CollateFixed++;
            }

            // **The handle lives with the object, as the engine's lives on the entity** (finding 82). `C_BaseEntity` holds
            // its `m_hRender`, and `PreRender` touches it only after it raised `RenderableChanged` (`clientleafsystem.cpp:543`).
            // Ours is told nothing, but a prop is an immutable record and the sample hands an unchanged track back as the
            // SAME object (B259 stage C), so the same unparented object over the same frames is the not-dirty case: no keyed
            // lookup, no box, no re-link. Measured on f12: 1,577 of 1,605 unparented props a frame. Anything else — a new
            // object, a parented prop, a new level, a handle already claimed this frame — takes the keyed path below.
            if (fixedProp && _filedLast.TryGetValue(prop, out FiledObject last) && !byHandleNow.ContainsKey(last.Handle))
            {
                CollatedByIdentity++;
                _filedNow[prop] = last;
                byHandleNow[last.Handle] = (prop, last.Box);
                continue;
            }

            // Keyed by entity, model and occurrence: a synthesised prop carries entity 0, and two can share it. The
            // occurrence is the first one no object has claimed this frame, so an object filed by identity keeps its own.
            int seen = 0;

            while (_handleOf.TryGetValue((prop.EntityIndex, prop.ModelPath, seen), out int claimed) && byHandleNow.ContainsKey(claimed))
            {
                seen++;
            }

            (int, string, int) key = (prop.EntityIndex, prop.ModelPath, seen);

            // **Filed again only when it moved** — `CStaticPropMgr` inserts a static prop at level load and never re-links
            // it, and an entity re-links on `RenderableChanged`, which it raises when its origin, angles or model change. A
            // prop with no parent is placed from exactly the fields compared here (`Placed`), so an unchanged placement
            // over the same frames IS an unchanged box; a parented one follows its parent and is placed every frame.
            _frames.TryGetValue(prop.ModelPath, out PropModels.ModelFrames? filedFrames);
            FiledPlacement placement = new(
                prop.Pose.X, prop.Pose.Y, prop.Pose.Z, prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll, prop.Pose.Scale, prop.Pose.Sequence, held);
            bool unmoved = false;
            (float, float, float, float, float, float) box = default;

            if (unparented &&
                _filedBoxes.TryGetValue(key, out (FiledPlacement Placement, PropModels.ModelFrames? Frames, (float, float, float, float, float, float) Box) filed) &&
                filed.Placement == placement && ReferenceEquals(filed.Frames, filedFrames))
            {
                unmoved = true;
                box = filed.Box;
            }
            else
            {
                box = WorldBoxFor(prop);

                if (unparented)
                {
                    _filedBoxes[key] = (placement, filedFrames, box);
                }
            }

            if (!unparented)
            {
                // A parented prop follows its parent: nothing filed for it may outlive the parenting.
                _filedBoxes.Remove(key);
            }

            if (_handleOf.TryGetValue(key, out int handle))
            {
                if (!unmoved)
                {
                    _leafSystem.RenderableChanged(handle, box);
                    Relinked++;
                }
            }
            else
            {
                handle = _leafSystem.AddRenderable(box, prop.Kind == SceneModelKind.Studio);
                _handleOf[key] = handle;
            }

            if (fixedProp)
            {
                _filedNow[prop] = new FiledObject(handle, box);
            }

            byHandleNow[handle] = (prop, box);
        }

        (_filedLast, _filedNow) = (_filedNow, _filedLast);
        _filedNow.Clear();

        // What no prop claimed this frame has left: by handle, an integer, so the sweep hashes no path.
        _staleEntities.Clear();

        foreach (((int, string, int) key, int handle) in _handleOf)
        {
            if (!byHandleNow.ContainsKey(handle))
            {
                _staleEntities.Add(key);
            }
        }

        foreach ((int, string, int) key in _staleEntities)
        {
            _leafSystem.RemoveRenderable(_handleOf[key]);
            _handleOf.Remove(key);
            _filedBoxes.Remove(key);
        }

        FileStaticProps();

        _leafSystem.PreRender();

        IReadOnlyList<int> mainLeaves = views.MainLeaves ?? _everyLeaf;

        // What this frame's views were, for the particle effects to collate by the same (finding 84, D1).
        WorldView = new CollationView(frustum, views, _tree);

        _leafSystem.BuildRenderablesList(mainLeaves, frustum, Opaque, _mainCollated);

        bool sky = views.SkyLeaves is { Count: > 0 };

        if (sky)
        {
            _leafSystem.BuildRenderablesList(views.SkyLeaves!, views.SkyFrustum, Opaque, _skyCollated, includeUnplaced: false);
        }

        // **Each water view's own `BuildRenderableRenderLists`** (B711): over its pruned leaves, under the frustum its
        // `DrawSetup` pushes (`viewrender.cpp:5411-5440`).
        IReadOnlyList<RenderableView> water = views.Water ?? [];
        _waterViews = water.Count;

        for (int at = 0; at < water.Count; at++)
        {
            if (_waterCollated.Count == at)
            {
                _waterCollated.Add(new CollatedRenderables());
            }

            // What touches no leaf joins the main view alone (`ClientLeafSystem.BuildRenderablesList`), as for the sky view.
            _leafSystem.BuildRenderablesList(water[at].Leaves, water[at].Frustum, Opaque, _waterCollated[at], includeUnplaced: false);
        }

        Dictionary<int, (SceneProp Prop, (float, float, float, float, float, float) Box)> byHandle = byHandleNow;

        _staticsInView.Clear();

        int collated = Gathered(_mainCollated, byHandle, inSky: false, outsideMain: false);

        foreach (int hidden in _mainCollated.Hidden)
        {
            if (byHandle.TryGetValue(hidden, out (SceneProp Prop, (float, float, float, float, float, float) Box) behind))
            {
                _inCluster.Add(behind.Prop.EntityIndex);
            }
        }

        if (sky)
        {
            collated += Gathered(_skyCollated, byHandle, inSky: true, outsideMain: false);
        }

        // What only a water view collated is posed too, once, as the draw of that view would reach its `SetupBones`.
        for (int at = 0; at < water.Count; at++)
        {
            collated += Gathered(_waterCollated[at], byHandle, inSky: false, outsideMain: true);
        }

        // **Each monitor's own** (B711, B715): `DrawMonitors` renders a whole view from every active point camera
        // (`viewrender.cpp:3240-3293`), each collating over its own world list.
        IReadOnlyList<MonitorRenderableView> monitors = views.Monitors ?? [];
        _monitorViews = monitors.Count;

        for (int at = 0; at < monitors.Count; at++)
        {
            if (_monitorCollated.Count == at)
            {
                _monitorCollated.Add(new CollatedRenderables());
            }

            RenderableView monitorView = monitors[at].World;

            _leafSystem.BuildRenderablesList(monitorView.Leaves, monitorView.Frustum, Opaque, _monitorCollated[at], includeUnplaced: false);
            collated += Gathered(_monitorCollated[at], byHandle, inSky: false, outsideMain: true);
        }

        // **Carried from the collation, not re-derived** (B243): what no view collated, split by whether the frustum, the occluders
        // or the leaf list turned it away. The static props count only on a frame that gathers them.
        int offered = byHandle.Count + _staticByHandle.Count;
        Culled = Math.Max(offered - collated, 0);
        CulledByVisibility = Math.Max(Culled - _mainCollated.FrustumRejected - _mainCollated.Occluded, 0);
        Unjudgeable = _mainCollated.Unplaced;

        for (int at = 0; at < Culled; at++)
        {
            _tally.Culled();
        }
    }

    private readonly Dictionary<int, (SceneProp Prop, (float, float, float, float, float, float) Box)> _propByHandle = [];

    /// <summary>
    /// Adds one view's collated entries to <see cref="_ordered"/>, entities and static props alike; for a water view
    /// (<c>outsideMain</c>), only what no earlier view gathered, marked as its alone.
    /// </summary>
    /// <returns>How many it added.</returns>
    private int Gathered(
        CollatedRenderables view,
        Dictionary<int, (SceneProp Prop, (float, float, float, float, float, float) Box)> byHandle,
        bool inSky,
        bool outsideMain)
    {
        int added = 0;

        foreach ((int handle, int place, int? bucket) in view.Entries)
        {
            if (!_orderedOfHandle.TryAdd(handle, _ordered.Count) && outsideMain)
            {
                continue;
            }

            if (!byHandle.TryGetValue(handle, out (SceneProp Prop, (float, float, float, float, float, float) Box) filed))
            {
                // A static prop's handle: filed once at load and reached only here (finding 83 item 1).
                filed = _staticByHandle[handle];
                _staticsInView.Add(filed.Prop);
            }

            _ordered.Add((filed.Prop, place, bucket, inSky, filed.Box, outsideMain));
            added++;
        }

        return added;
    }

    /// <summary>The instances each prop in <see cref="_ordered"/> emitted: the first of each, and the count after the last.</summary>
    private readonly List<int> _emittedFrom = [];

    /// <summary>Each water view's entries per instance list, as <see cref="_matrices"/> is kept: one per pose half.</summary>
    private readonly Dictionary<ICollection<ModelInstance>, List<List<ViewEntry>>> _waterEntriesOf = [];

    private static readonly List<List<ViewEntry>> NoViewEntries = [];

    /// <summary>
    /// The water views' renderables from the last world pass (B711): for each water view that draws entities, in its draw
    /// order, the instances it collated at its own leaf place and size bucket, in its collation order.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> WaterEntries { get; private set; } = NoViewEntries;

    /// <summary>The water views' entries for one instance list, from the last world pass that filled it.</summary>
    /// <param name="instances">The list the world pass filled.</param>
    /// <returns>Its water entries, or none.</returns>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> WaterEntriesOf(ICollection<ModelInstance> instances) =>
        _waterEntriesOf.TryGetValue(instances, out List<List<ViewEntry>>? entries) ? entries : NoViewEntries;

    /// <summary>Each water view's collated entries as the frame's instances, once the world pass has emitted them.</summary>
    /// <param name="into">The world pass's instance list.</param>
    /// <param name="seconds">The frame's demo time, which the blend's pulses read.</param>
    private void FileWaterEntries(ICollection<ModelInstance> into, double seconds)
    {
        _entrySeconds = seconds;
        _viewBlends.Clear();
        IReadOnlyList<RenderableView> waterViews = WorldView?.Views.Water ?? [];

        if (!_waterEntriesOf.TryGetValue(into, out List<List<ViewEntry>>? views))
        {
            views = [];
            _waterEntriesOf[into] = views;
        }

        Resize(views, _waterViews);
        WaterEntries = views;

        if (!_monitorEntriesOf.TryGetValue(into, out List<List<ViewEntry>>? monitors))
        {
            monitors = [];
            _monitorEntriesOf[into] = monitors;
        }

        Resize(monitors, _monitorViews);
        IReadOnlyList<MonitorRenderableView> monitorViews = WorldView?.Views.Monitors ?? [];

        // **In the frame's draw order** (B716), since each renderable keeps one blend stamp, its last view's
        // (`clientleafsystem.cpp:1403-1436`): each monitor's water views then its world view, the 3D sky, the main view's
        // water views.
        int water = 0;

        for (int at = 0; at < _monitorViews; at++)
        {
            for (int end = Math.Min(water + (at < monitorViews.Count ? monitorViews[at].WaterViews : 0), _waterViews); water < end; water++)
            {
                FillEntries(_waterCollated[water], views[water], water < waterViews.Count ? waterViews[water] : null);
            }

            FillEntries(_monitorCollated[at], monitors[at], at < monitorViews.Count ? monitorViews[at].World : null);
        }

        // The sky view stamps what it collates under its own id, so a later view of any other id computes again.
        if (WorldView?.Views is { SkyLeaves.Count: > 0 })
        {
            foreach ((int handle, int _, int? _) in _skyCollated.Entries)
            {
                if (_orderedOfHandle.TryGetValue(handle, out int ordered))
                {
                    _viewBlends[_ordered[ordered].Prop.EntityIndex] = (RenderableViews.SkyGlowView, null);
                }
            }
        }

        for (; water < _waterViews; water++)
        {
            FillEntries(_waterCollated[water], views[water], water < waterViews.Count ? waterViews[water] : null);
        }
    }

    /// <summary>Grows or trims a list of entry lists to <paramref name="count"/>, keeping the lists it keeps.</summary>
    private static void Resize(List<List<ViewEntry>> views, int count)
    {
        while (views.Count > count)
        {
            views.RemoveAt(views.Count - 1);
        }

        while (views.Count < count)
        {
            views.Add([]);
        }
    }

    /// <summary>One view's collated entries as the frame's instances, at the view's own place and bucket.</summary>
    private void FillEntries(CollatedRenderables collated, List<ViewEntry> into, RenderableView? view)
    {
        into.Clear();

        foreach ((int handle, int place, int? bucket) in collated.Entries)
        {
            int ordered = _orderedOfHandle[handle];
            int? alpha = view is { } own
                ? StaticAlphaFrom(_ordered[ordered].Prop, own) ?? EntityAlphaFrom(_ordered[ordered].Prop, ordered, own)
                : null;

            for (int instance = _emittedFrom[ordered]; instance < _emittedFrom[ordered + 1]; instance++)
            {
                into.Add(new ViewEntry(instance, place, bucket, alpha));
            }
        }
    }

    /// <summary>The demo time of the last world pass, for <see cref="StaticAlphaFrom"/>'s blend.</summary>
    private double _entrySeconds;

    /// <summary>
    /// A static prop's blend from one view's own origin (B711), or null for anything else, whose fade is the instance's.
    /// </summary>
    /// <remarks>
    /// `UpdateRenderablesOpacity` runs in each view's `SetupRenderablesList` (`viewrender.cpp:3470-3491`), and
    /// `ComputePropOpacity( origin )` takes that view's origin, so a water view or the monitor fades its static props from
    /// its own eye. The screen width is measured through the view's own lens (<see cref="LensOf"/>). An entity's fade is the
    /// view's too (<see cref="EntityAlphaFrom"/>, B716).
    /// </remarks>
    private int? StaticAlphaFrom(SceneProp prop, RenderableView view)
    {
        if ((prop.StaticFade is null && prop.StaticScreen is null) || ViewOrigin is null)
        {
            return null;
        }

        ScreenFadeView? lens = LensOf(view);

        byte fade = StaticPropFade.Opacity(
            prop.StaticFade, prop.StaticScreen ?? default, (prop.Pose.X, prop.Pose.Y, prop.Pose.Z), view.Origin, DistanceFactor,
            lens, LevelScreenFade, ViewScreenFade);

        return FxBlend.Compute(
            prop.Pose.RenderFx, prop.Pose.RenderMode, prop.Pose.RenderAlpha, prop.EntityIndex, (float)_entrySeconds,
            clientSideFade: fade).Blend;
    }

    /// <summary>
    /// A sub-view's screen as a width is measured through it (B717, Fable review): its own camera's lens and its own target's
    /// height, so a monitor measures through its own field of view at <c>_rt_Camera</c>'s size; a view with no camera, or
    /// none of its own height, takes the main view's turned to its eye. Null before a main view exists.
    /// </summary>
    private ScreenFadeView? LensOf(RenderableView view)
    {
        if (ScreenView is not { } main)
        {
            return null;
        }

        if (view.Camera is not { } camera)
        {
            return main with { Eye = view.Origin, Forward = view.Forward, Up = view.Up };
        }

        return camera.ScreenView(view.ViewportHeight > 0f ? view.ViewportHeight : main.ViewportHeight);
    }

    /// <summary>Each prop's distance-fade point from the last world pass, by its place in <see cref="_ordered"/>; null for none.</summary>
    private readonly List<(float X, float Y, float Z)?> _fadeOrigins = [];

    /// <summary>
    /// Each entity's blend stamp this world pass, by entity: the view id that last computed it and its blend, null for a view
    /// whose blend this does not keep (the sky's) — <c>m_TranslucencyCalculatedView</c>, one per renderable.
    /// </summary>
    private readonly Dictionary<int, (int View, int? Blend)> _viewBlends = [];

    /// <summary>
    /// An entity's blend from one sub-view's own eye (B716), or null where the instance's stands.
    /// </summary>
    /// <remarks>
    /// `ComputeTranslucentRenderLeaf` calls <c>ComputeFxBlend</c> for each renderable of each view's leaves unless it was
    /// computed this frame for the same view id (`clientleafsystem.cpp:1403-1436`, <c>m_TranslucencyCalculated</c> and
    /// <c>m_TranslucencyCalculatedView</c>), and its distance fade is measured from <c>CurrentViewOrigin()</c>
    /// (`ComputeDistanceFade`, `cdll_util.cpp:1078`). So each sub-view fades an entity from its own eye, and a later view
    /// sharing its id keeps the first one's blend. *Interpolated:* the fade point is the illumination point, as the main
    /// view's is. An areaportal window's blend is its own distance blend (B358), so it keeps the instance's.
    /// </remarks>
    private int? EntityAlphaFrom(SceneProp prop, int ordered, RenderableView view)
    {
        if (prop.Pose.PortalWindow is not null || _fadeOrigins[ordered] is not { } at || ViewOrigin is null)
        {
            return null;
        }

        if (_viewBlends.TryGetValue(prop.EntityIndex, out (int View, int? Blend) stamped) &&
            stamped.View == view.ViewId && stamped.Blend is { } kept)
        {
            return kept;
        }

        // Its screen fades through the main view's projection turned to this view's eye, as a static prop's (B717).
        byte fade = EntityFadeFrom(prop, view.Origin, at, LensOf(view));
        int blend = FxBlend.Compute(
            prop.Pose.RenderFx, prop.Pose.RenderMode, prop.Pose.RenderAlpha, prop.EntityIndex, (float)_entrySeconds,
            clientSideFade: fade).Blend;

        _viewBlends[prop.EntityIndex] = (view.ViewId, blend);

        return blend;
    }

    private readonly Dictionary<ICollection<ModelInstance>, List<List<ViewEntry>>> _monitorEntriesOf = [];

    /// <summary>
    /// Each monitor view's renderables for one instance list, in <c>DrawMonitors</c>' order, from the last world pass that
    /// filled it (B711, B715); empty when that pass had no monitor view to collate.
    /// </summary>
    /// <param name="instances">The list the world pass filled.</param>
    /// <returns>Its monitor entries, one list per monitor view.</returns>
    public IReadOnlyList<IReadOnlyList<ViewEntry>> MonitorEntriesOf(ICollection<ModelInstance> instances) =>
        _monitorEntriesOf.TryGetValue(instances, out List<List<ViewEntry>>? entries) ? entries : NoViewEntries;

    /// <summary>The map's static props, handed over once a level (B426, D198).</summary>
    /// <remarks>
    /// **Registered with the leaf system ONCE, as the engine does** (finding 83 item 1). A static prop's handle is made with
    /// <c>RENDER_FLAGS_STATIC_PROP</c> at level load (<c>CreateRenderableHandle</c>, <c>clientleafsystem.cpp:642</c>,
    /// <c>:660-666</c>), is never dirty and never on
    /// the client entity list, and is reached only by the in-view gather (<c>BuildRenderablesList</c>, drawn through
    /// <c>DrawStaticProps</c>, <c>viewrender.cpp:4041</c>). So no per-entity pass visits one: only the props a view
    /// collates are simulated, lit and placed, in <see cref="Instances"/>. Packed by the first <see cref="Add(IReadOnlyList{SceneProp}, Func{string, PropModels.ModelFrames?})"/>
    /// after it is set, and filed by the first world pass after that.
    /// </remarks>
    public IReadOnlyList<SceneProp> StaticProps
    {
        get => _staticProps;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _staticProps = value;
            _drawableStatics = value.Count(CanDraw);
            _staticsPacked = false;
            UnfileStaticProps();
        }
    }

    /// <summary>Whether a world pass gathers the static props — false on a skip's frame, which simulates entities only (B504).</summary>
    public bool GathersStaticProps { get; set; } = true;

    /// <summary>How many props the simulate loop visited in the last <see cref="Instances"/> call — counted in the loop (B243).</summary>
    public int Simulated { get; private set; }

    /// <summary>How many times the simulate loop has run, for a test: its time can be under the clock's own tick.</summary>
    public int Simulations { get; private set; }

    /// <summary>How many static props were ever filed with the leaf system — counted at <c>AddRenderable</c> (B243).</summary>
    public int StaticPropsFiled { get; private set; }

    private IReadOnlyList<SceneProp> _staticProps = [];
    private bool _staticsPacked;

    // The static props a pass files — the drawable ones — so the tally is asked for what the handles count.
    private int _drawableStatics;
    private bool _staticsFiled;
    private readonly Dictionary<int, (SceneProp Prop, (float, float, float, float, float, float) Box)> _staticByHandle = [];
    private readonly Dictionary<int, SceneProp> _staticByEntity = [];
    private readonly List<SceneProp> _staticsInView = [];

    /// <summary>Files every drawable static prop with the leaf system, once its models are packed.</summary>
    private void FileStaticProps()
    {
        // **A skip's frame collates entities alone** (B504), so its cull counts only them, as when static props rode the
        // draw list and a skip left them off it. Out of the tree for the skip, filed again by the first frame that draws.
        if (!GathersStaticProps)
        {
            RemoveStaticHandles();
            return;
        }

        if (_staticsFiled || !_staticsPacked)
        {
            return;
        }

        _staticsFiled = true;

        foreach (SceneProp prop in _staticProps)
        {
            _staticByEntity[prop.EntityIndex] = prop;

            if (!CanDraw(prop))
            {
                continue;
            }

            (float, float, float, float, float, float) box = WorldBoxFor(prop);
            _staticByHandle[_leafSystem.AddRenderable(box, studio: true)] = (prop, box);
            StaticPropsFiled++;
        }
    }

    /// <summary>Takes the static props out of the leaf system — a new list, a new tree, or a new level.</summary>
    /// <param name="removing">Whether the handles are the current leaf system's; a replaced one is simply dropped.</param>
    private void UnfileStaticProps(bool removing = true)
    {
        if (removing)
        {
            RemoveStaticHandles();
        }

        _staticByHandle.Clear();
        _staticByEntity.Clear();
        _staticsFiled = false;
    }

    /// <summary>Takes the static props' handles out of the current leaf system, keeping the level's list by entity.</summary>
    private void RemoveStaticHandles()
    {
        foreach (int handle in _staticByHandle.Keys)
        {
            _leafSystem.RemoveRenderable(handle);
        }

        _staticByHandle.Clear();
        _staticsFiled = false;
    }

    /// <summary>Simulates and places the static props the gather reached, exactly as the entity loop does its own.</summary>
    /// <remarks>
    /// The same two halves of <see cref="SimulatePass"/> the entities take, so an in-view static prop is drawn exactly as it
    /// was when every static prop was walked every frame — what changed is only which ones are visited.
    /// </remarks>
    private void SimulateStaticsInView(double seconds, Dictionary<int, SceneProp> scene)
    {
        if (_staticsInView.Count == 0)
        {
            return;
        }

        _simulating = true;

        try
        {
            // **Still: no clock, no events** (B560, D255). The engine's static-prop draw (`engine.dll` `0x1800f1bd0`) has no
            // sequence, cycle, autoplay or bone step, and a static prop is on no list `SimulateEntities` walks.
            SimulateEach(_staticsInView, seconds, still: true);
            SettleEach(_staticsInView);
        }
        finally
        {
            _simulating = false;
        }

        foreach (SceneProp prop in _staticsInView)
        {
            scene[prop.EntityIndex] = prop;
        }
    }

    /// <summary>Each unparented prop's filed box, with the placement and frames it was filed from — re-filed when either changes.</summary>
    private readonly Dictionary<(int Entity, string Model, int Occurrence), (FiledPlacement Placement, PropModels.ModelFrames? Frames, (float, float, float, float, float, float) Box)> _filedBoxes = [];

    /// <summary>How many times a filed renderable was re-linked (`RenderableChanged`), ever — counted at the call.</summary>
    public int Relinked { get; private set; }

    /// <summary>What an unparented prop's box is placed from — compared whole, so any change files it again.</summary>
    /// <remarks>
    /// **Every input of <c>WorldBoxFor</c> for a prop with no parent, and nothing else**: `Placed(prop)` reads the model's
    /// frames (compared by reference beside this), `RenderBoundsFor(Pose.Sequence)`, `Pose.Scale`, and the origin and
    /// angles, or for a body the physics holds where that has it. That changes only on a `CRagdoll::VPhysicsUpdate`
    /// (`ragdoll.cpp:189-225`), so one asleep is not filed again. A parent adds `_propsByEntity`, which is why a parented prop is never filed. Pinned by
    /// `Instances_AnUnparentedPropChangingAnyPlacementField_IsRelinked` and `Show_ABodyAtRest_IsNotFiledAgain`; a new input to `WorldBoxFor` belongs here too.
    /// </remarks>
    private readonly record struct FiledPlacement(
        float X, float Y, float Z, float Pitch, float Yaw, float Roll, float Scale, int Sequence, ProjectedShadows.ShadowPhysics? Held);
}
