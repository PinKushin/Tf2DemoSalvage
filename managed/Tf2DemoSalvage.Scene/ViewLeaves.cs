using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The main view's world list from a camera, with no device: the leaves <see cref="WorldCulling.Batches"/> hands the draw's
/// collation (<c>m_pWorldListInfo->m_pLeafList</c>, B262), from the camera's PVS and frustum, the 3D sky room's area left out.
/// </summary>
/// <remarks>
/// **What a seek's pre-roll collates its window's ticks over** (B876, D271): the frustum alone let an entity behind a wall
/// but inside the frustum be set up where playing never sets it up, and B878's cycle resets follow what was set up. The same
/// walk as the draw's (<see cref="WorldVisibility.Leaves"/>), with working state of its own, so it never rewrites the lists the
/// device's cull hands the frame. Not the water views' pruning, the sky view or the monitors': the main view only.
/// </remarks>
/// <param name="tree">The map's nodes, planes and leaves.</param>
/// <param name="pvs">Its visibility lump, or <see cref="BspVisibility.None"/>.</param>
/// <param name="skyArea">The 3D sky room's area, or −1 for none.</param>
/// <param name="portals">Its area portals, or null for none.</param>
/// <param name="occluders">Its occluders, or null for none.</param>
public sealed class ViewLeaves(BspLeafTree tree, BspVisibility pvs, int skyArea, AreaPortals? portals = null, MapOccluders? occluders = null)
{
    private readonly WorldVisibility _visibility = new(tree, pvs);
    private readonly List<int> _main = [];

    /// <summary>The views a camera's main view collates over.</summary>
    /// <param name="camera">The camera.</param>
    /// <param name="areas">What the server says of the map's areas at the tick, or null for the whole view (<see cref="AreaPortals.Clip"/>).</param>
    /// <param name="occlusion">What its occluders are asked by (<see cref="MapOccluders.In"/>).</param>
    /// <returns>Its volume and its main leaves, nearest first, valid until the next call.</returns>
    public (ViewFrustum Frustum, RenderableViews Views) From(FreeCamera camera, AreaState? areas = null, Occlusion occlusion = default)
    {
        System.ArgumentNullException.ThrowIfNull(camera);

        (float x, float y, float z) = camera.Origin;
        ViewFrustum frustum = portals?.Clip(camera, areas) ?? camera.Frustum();
        IReadOnlyList<int> leaves = _visibility.Leaves(x, y, z, frustum);

        _main.Clear();

        foreach (int leaf in leaves)
        {
            if (skyArea < 0 || tree.Area(leaf) != skyArea)
            {
                _main.Add(leaf);
            }
        }

        return (occluders?.In(frustum, camera, occlusion) ?? frustum, new RenderableViews(_main, null, default));
    }
}
