using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Whether a frame's views would collate one world box — the leaf system's answer for a single renderable. One that says whose it is
/// (<see cref="CollatedBox.Renderable"/>) is held in a <see cref="ClientLeafSystem"/>; a box of nobody's is looked up as it is asked for.
/// </summary>
/// <remarks>
/// **The same two questions <see cref="ClientLeafSystem.BuildRenderablesList"/> asks** (`clientleafsystem.cpp:1574-1716`,
/// `:1813`): is the box filed in a leaf the view lists, and is it inside that view's frustum. A placed box in no leaf is
/// never collated; a box with no extent is unplaced, which the main view collates without a cull and the sky and water views
/// never do. The leaf sets are rebuilt only when the view changes, so a frame's many boxes reuse one.
///
/// **Each view draws what it collates** (B711): <see cref="Sees"/> answers for the main view, <see cref="SeesInSky"/> for
/// the 3D skybox view and <see cref="SeesInWater"/> for one water view, each of which draws its own
/// (`viewrender.cpp:4869-5030`, `:5411-5440`).
/// </remarks>
public sealed class BoxCollation
{
    private readonly HashSet<int> _main = [];
    private readonly HashSet<int> _sky = [];
    private readonly List<HashSet<int>> _monitors = [];
    private int _monitorViews;
    private readonly List<int> _alone = [];
    private IReadOnlyList<int> _touched = [];
    private readonly List<HashSet<int>> _water = [];
    private int _waterViews;
    private CollationView? _view;

    /// <summary>Whether the main view collates the box.</summary>
    /// <param name="view">The frame's views.</param>
    /// <param name="min">The box's lower corner, in world space.</param>
    /// <param name="max">The box's upper corner, in world space.</param>
    /// <param name="renderable">The entity it is the renderable of, or -1; see <see cref="CollatedBox.Renderable"/>.</param>
    /// <returns>True when the main view would draw it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    public bool Sees(CollationView view, Vector3 min, Vector3 max, int renderable = -1)
    {
        ArgumentNullException.ThrowIfNull(view);
        Prepare(view);

        // **A box with no extent is unplaced**, as the leaf system holds it (`ClientLeafSystem`, `WorldSpaceBounds.IsPlaced`):
        // linked to no leaf, collated by the main view at place 0 without a cull, never by the sky.
        if (!WorldSpaceBounds.IsPlaced((min.X, min.Y, min.Z, max.X, max.Y, max.Z)))
        {
            return true;
        }

        Touch(view, min, max, renderable);

        bool listed = view.Views.MainLeaves is null || TouchesAny(_main);

        return listed && !view.Frustum.CullRenderable(
            view.Tree?.AreaOf(_touched) ?? -1, (min.X, min.Y, min.Z), (max.X, max.Y, max.Z));
    }

    /// <summary>
    /// The main view's place for a box it collates: the index in its list of the first listed leaf the box is in — where
    /// <c>ComputeTranslucentRenderLeaf</c> files a translucent renderable (`clientleafsystem.cpp:1444-1455`, B734).
    /// </summary>
    /// <param name="view">The frame's views.</param>
    /// <param name="min">The box's lower corner, in world space.</param>
    /// <param name="max">The box's upper corner, in world space.</param>
    /// <param name="renderable">The entity it is the renderable of, or -1; see <see cref="CollatedBox.Renderable"/>.</param>
    /// <returns>The place; 0 for an unplaced box, which joins the main view there, and for a frame with no view walk.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    /// <remarks>Asked only of a box <see cref="Sees"/> answered true for, so a box in no listed leaf is never asked.</remarks>
    public int Place(CollationView view, Vector3 min, Vector3 max, int renderable = -1)
    {
        ArgumentNullException.ThrowIfNull(view);
        Prepare(view);

        return PlaceIn(view, view.Views.MainLeaves, _mainPlace, min, max, renderable);
    }

    /// <summary>The 3D skybox view's place for a box it collates, in its own list (B734): see <see cref="Place"/>.</summary>
    /// <param name="view">The frame's views.</param>
    /// <param name="min">The box's lower corner, in world space.</param>
    /// <param name="max">The box's upper corner, in world space.</param>
    /// <param name="renderable">The entity it is the renderable of, or -1; see <see cref="CollatedBox.Renderable"/>.</param>
    /// <returns>The place.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    public int PlaceInSky(CollationView view, Vector3 min, Vector3 max, int renderable = -1)
    {
        ArgumentNullException.ThrowIfNull(view);
        Prepare(view);

        return PlaceIn(view, view.Views.SkyLeaves, _skyPlace, min, max, renderable);
    }

    /// <summary>One water view's place for a box it collates, in its own list (B734): see <see cref="Place"/>.</summary>
    /// <param name="view">The frame's views.</param>
    /// <param name="water">The water view's place in <see cref="RenderableViews.Water"/>.</param>
    /// <param name="min">The box's lower corner, in world space.</param>
    /// <param name="max">The box's upper corner, in world space.</param>
    /// <param name="renderable">The entity it is the renderable of, or -1; see <see cref="CollatedBox.Renderable"/>.</param>
    /// <returns>The place; 0 for a water view the frame does not have.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    public int PlaceInWater(CollationView view, int water, Vector3 min, Vector3 max, int renderable = -1)
    {
        ArgumentNullException.ThrowIfNull(view);
        Prepare(view);

        return water >= 0 && water < _waterViews
            ? PlaceIn(view, view.Views.Water![water].Leaves, ViewPlaces.At(_waterPlaces, water), min, max, renderable)
            : 0;
    }

    /// <summary>One monitor view's place for a box it collates, in its own list (B734): see <see cref="Place"/>.</summary>
    /// <param name="view">The frame's views.</param>
    /// <param name="monitor">The monitor view's place in <see cref="RenderableViews.Monitors"/>.</param>
    /// <param name="min">The box's lower corner, in world space.</param>
    /// <param name="max">The box's upper corner, in world space.</param>
    /// <param name="renderable">The entity it is the renderable of, or -1; see <see cref="CollatedBox.Renderable"/>.</param>
    /// <returns>The place; 0 for a monitor the frame does not have.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    public int PlaceInMonitor(CollationView view, int monitor, Vector3 min, Vector3 max, int renderable = -1)
    {
        ArgumentNullException.ThrowIfNull(view);
        Prepare(view);

        return view.Views.Monitors is { } monitors && monitor >= 0 && monitor < _monitorViews && monitor < monitors.Count
            ? PlaceIn(view, monitors[monitor].World.Leaves, ViewPlaces.At(_monitorPlaces, monitor), min, max, renderable)
            : 0;
    }

    /// <summary>
    /// The index in <paramref name="leaves"/> of the first listed leaf the box is in; 0 for an unplaced box, no list, or a box
    /// in none of it.
    /// </summary>
    private int PlaceIn(CollationView view, IReadOnlyList<int>? leaves, ViewPlaces places, Vector3 min, Vector3 max, int renderable)
    {
        if (leaves is null || !WorldSpaceBounds.IsPlaced((min.X, min.Y, min.Z, max.X, max.Y, max.Z)))
        {
            return 0;
        }

        Touch(view, min, max, renderable);

        // Built on the first ask for this view: a view whose place nobody asks pays nothing for it.
        if (!places.Built)
        {
            places.Built = true;

            for (int at = 0; at < leaves.Count; at++)
            {
                places.First.TryAdd(leaves[at], at);
            }
        }

        int first = int.MaxValue;

        for (int at = 0; at < _touched.Count; at++)
        {
            if (places.First.TryGetValue(_touched[at], out int place) && place < first)
            {
                first = place;
            }
        }

        return first == int.MaxValue ? 0 : first;
    }

    /// <summary>One view's leaves by their first index in its list, built on the view's first ask.</summary>
    private sealed class ViewPlaces
    {
        public Dictionary<int, int> First { get; } = [];

        public bool Built { get; set; }

        public void Reset()
        {
            First.Clear();
            Built = false;
        }

        /// <summary>The view's at <paramref name="at"/>, grown as views appear.</summary>
        public static ViewPlaces At(List<ViewPlaces> views, int at)
        {
            while (views.Count <= at)
            {
                views.Add(new ViewPlaces());
            }

            return views[at];
        }
    }

    private readonly ViewPlaces _mainPlace = new();
    private readonly ViewPlaces _skyPlace = new();
    private readonly List<ViewPlaces> _waterPlaces = [];
    private readonly List<ViewPlaces> _monitorPlaces = [];

    /// <summary>Whether the 3D skybox view collates the box (<c>CSkyboxView::DrawInternal</c>, B711).</summary>
    /// <param name="view">The frame's views.</param>
    /// <param name="min">The box's lower corner, in world space.</param>
    /// <param name="max">The box's upper corner, in world space.</param>
    /// <param name="renderable">The entity it is the renderable of, or -1; see <see cref="CollatedBox.Renderable"/>.</param>
    /// <returns>True when the sky view lists a leaf the box is in and its frustum holds the box.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    public bool SeesInSky(CollationView view, Vector3 min, Vector3 max, int renderable = -1)
    {
        ArgumentNullException.ThrowIfNull(view);
        Prepare(view);

        if (!WorldSpaceBounds.IsPlaced((min.X, min.Y, min.Z, max.X, max.Y, max.Z)))
        {
            return false;
        }

        Touch(view, min, max, renderable);

        return TouchesAny(_sky) && !view.Views.SkyFrustum.Cull(min.X, min.Y, min.Z, max.X, max.Y, max.Z);
    }

    /// <summary>Whether one monitor view collates the box (<c>DrawOneMonitor</c>'s world view, B711, B715).</summary>
    /// <param name="view">The frame's views.</param>
    /// <param name="monitor">The monitor view's place in <see cref="RenderableViews.Monitors"/>.</param>
    /// <param name="min">The box's lower corner, in world space.</param>
    /// <param name="max">The box's upper corner, in world space.</param>
    /// <param name="renderable">The entity it is the renderable of, or -1; see <see cref="CollatedBox.Renderable"/>.</param>
    /// <returns>True when that monitor lists a leaf the box is in and its frustum holds the box.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    public bool SeesInMonitor(CollationView view, int monitor, Vector3 min, Vector3 max, int renderable = -1)
    {
        ArgumentNullException.ThrowIfNull(view);
        Prepare(view);

        // Bounded by what `Prepare` filed, as the water views are: the views' list may be refilled after.
        if (view.Views.Monitors is not { } monitors || monitor < 0 || monitor >= _monitorViews || monitor >= monitors.Count ||
            !WorldSpaceBounds.IsPlaced((min.X, min.Y, min.Z, max.X, max.Y, max.Z)))
        {
            return false;
        }

        Touch(view, min, max, renderable);

        return TouchesAny(_monitors[monitor]) &&
            !monitors[monitor].World.Frustum.Cull(min.X, min.Y, min.Z, max.X, max.Y, max.Z);
    }

    /// <summary>Whether one water view collates the box (B711).</summary>
    /// <param name="view">The frame's views.</param>
    /// <param name="water">The water view's place in <see cref="RenderableViews.Water"/>.</param>
    /// <param name="min">The box's lower corner, in world space.</param>
    /// <param name="max">The box's upper corner, in world space.</param>
    /// <param name="renderable">The entity it is the renderable of, or -1; see <see cref="CollatedBox.Renderable"/>.</param>
    /// <returns>True when that view lists a leaf the box is in and its frustum holds the box.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="view"/> is null.</exception>
    public bool SeesInWater(CollationView view, int water, Vector3 min, Vector3 max, int renderable = -1)
    {
        ArgumentNullException.ThrowIfNull(view);
        Prepare(view);

        if (water < 0 || water >= _waterViews || !WorldSpaceBounds.IsPlaced((min.X, min.Y, min.Z, max.X, max.Y, max.Z)))
        {
            return false;
        }

        Touch(view, min, max, renderable);

        return TouchesAny(_water[water]) && !view.Views.Water![water].Frustum.CullRenderable(
            view.Tree?.AreaOf(_touched) ?? -1, (min.X, min.Y, min.Z), (max.X, max.Y, max.Z));
    }

    /// <summary>
    /// A point as the box a renderable with zero render bounds is collated by (B711): the leaf system links the point into
    /// the leaf that holds it, and <c>CullBox</c> tests it against the frustum. This class holds a box with no extent as
    /// unplaced, so the point is padded by <see cref="PointPad"/> to one that links.
    /// </summary>
    /// <param name="point">The point.</param>
    /// <returns>The padded box.</returns>
    public static (Vector3 Min, Vector3 Max) PointBox(Vector3 point) => (point - PointPad, point + PointPad);

    /// <summary>Half the least extent of a point's box, in world units.</summary>
    private static readonly Vector3 PointPad = new(0.5f);

    /// <summary>The views' leaf sets, rebuilt when the view changes.</summary>
    private void Prepare(CollationView view)
    {
        if (ReferenceEquals(view, _view))
        {
            return;
        }

        _view = view;
        Release();
        _views++;
        _main.Clear();
        _sky.Clear();

        AddAll(view.Views.MainLeaves, _main);
        AddAll(view.Views.SkyLeaves, _sky);
        _mainPlace.Reset();
        _skyPlace.Reset();

        foreach (ViewPlaces places in _waterPlaces)
        {
            places.Reset();
        }

        foreach (ViewPlaces places in _monitorPlaces)
        {
            places.Reset();
        }

        IReadOnlyList<MonitorRenderableView> monitors = view.Views.Monitors ?? [];

        for (int at = 0; at < monitors.Count; at++)
        {
            if (_monitors.Count == at)
            {
                _monitors.Add([]);
            }

            _monitors[at].Clear();
            AddAll(monitors[at].World.Leaves, _monitors[at]);
        }

        _monitorViews = monitors.Count;

        IReadOnlyList<RenderableView> water = view.Views.Water ?? [];

        for (int at = 0; at < water.Count; at++)
        {
            if (_water.Count == at)
            {
                _water.Add([]);
            }

            _water[at].Clear();
            AddAll(water[at].Leaves, _water[at]);
        }

        _waterViews = water.Count;
    }

    /// <summary>
    /// The leaves the box is in, or leaf 0 on a map with no tree: a renderable's as the leaf system keeps them, linked anew when its box changed
    /// (`RenderableChanged`, `PreRender`, `clientleafsystem.cpp:1274`, `:528`; B1217), and a box asked for by itself through the tree each time.
    /// </summary>
    private void Touch(CollationView view, Vector3 min, Vector3 max, int renderable)
    {
        if (renderable >= 0 && view.Tree is { IsEmpty: false } map)
        {
            _touched = Linked(map, renderable, (min.X, min.Y, min.Z, max.X, max.Y, max.Z));
            return;
        }

        Walked++;
        _alone.Clear();
        _touched = _alone;

        if (view.Tree is { IsEmpty: false } tree)
        {
            tree.EnumerateLeavesInBox((min.X, min.Y, min.Z), (max.X, max.Y, max.Z), _alone);
        }
        else
        {
            _alone.Add(0);
        }
    }

    /// <summary>A renderable's leaves, as the leaf system holds them.</summary>
    /// <remarks>
    /// **What marks a beam changed in TF2**: its bounds are computed anew at each update (<c>CBeam::OnDataChanged</c>, `beam_shared.cpp:1036`), and at each
    /// `AddEntity` while an end is attached (`:1072`). <c>SetCollisionBounds</c> marks its surrounding box dirty only where they differ from those held
    /// (`collisionproperty.cpp:682-709`), and that marks the render handle (`:1389`, `c_baseentity.cpp:4539`), as does the entity's own move. A temporary
    /// beam, which is no entity and does not come through here, marks itself every frame (`view_beams.cpp:1667`). **Ours compares the box as a view asks**, which finds the same
    /// changes later: it is computed for each ask, where TF2 computes it once a change.
    /// </remarks>
    private IReadOnlyList<int> Linked(
        BspLeafTree tree, int renderable, (float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ) box)
    {
        // A new map is a new leaf system (`LevelInitPreEntity`).
        if (_leaves is not { } leaves || !ReferenceEquals(tree, _leavesOf))
        {
            _leaves = leaves = new ClientLeafSystem(tree.LeafCount, tree.EnumerateLeavesInBox);
            _leavesOf = tree;
            _handles.Clear();
        }

        int handle;

        if (_handles.TryGetValue(renderable, out (int Handle, long Asked) held))
        {
            handle = held.Handle;
            leaves.RenderableChanged(handle, box);
        }
        else
        {
            handle = leaves.AddRenderable(box);
        }

        _handles[renderable] = (handle, _views);
        leaves.PreRender();
        Walked += leaves.Relinked;

        return leaves.LeavesOf(handle);
    }

    /// <summary>`RemoveRenderable` for those the last frame did not ask for: gone, or no longer drawn.</summary>
    private void Release()
    {
        foreach ((int renderable, (int handle, long asked)) in _handles)
        {
            if (asked < _views)
            {
                _leaves?.RemoveRenderable(handle);
                _handles.Remove(renderable);
            }
        }
    }

    private readonly Dictionary<int, (int Handle, long Asked)> _handles = [];
    private ClientLeafSystem? _leaves;
    private BspLeafTree? _leavesOf;
    private long _views;

    /// <summary>How many times a box was put through the map's tree: a renderable's as it was linked, one of nobody's at each ask.</summary>
    public long Walked { get; private set; }

    /// <summary>Indexed, so a frame's new view boxes no enumerator (B599).</summary>
    private static void AddAll(IReadOnlyList<int>? leaves, HashSet<int> into)
    {
        for (int at = 0; leaves is not null && at < leaves.Count; at++)
        {
            into.Add(leaves[at]);
        }
    }

    private bool TouchesAny(HashSet<int> leaves)
    {
        for (int at = 0; at < _touched.Count; at++)
        {
            if (leaves.Contains(_touched[at]))
            {
                return true;
            }
        }

        return false;
    }
}
