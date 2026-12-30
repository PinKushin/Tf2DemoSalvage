using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>What `engine->IsBoxVisible` asks by: the visibility of the last place the view stood in that has one (`Map_VisCurrent`, B1210).</summary>
/// <remarks>
/// *Read in disassembly*, engine.dll x64 of 2026-12-23: the view's set-up (<c>0x1801cc870</c> on) writes the row of the eye's cluster, but with an eye in none,
/// inside a wall or outside the map, it marks the whole world to be drawn (<c>0x1801ccd43</c>) and leaves the row as it was. So what asks by the row
/// goes by where the eye was last, and sees nothing where it never was anywhere. Every view's set-up writes it, so in a wall it is the 3D sky's room's
/// while that is drawn, which `CSkyboxView` sets up just before (`viewrender.cpp:4901`, `:2094-2122`).
/// </remarks>
public sealed class CurrentVis
{
    private BspLeafTree? _leaves;
    private BspVisibility? _visibility;
    private int _cluster = -1;

    /// <summary>A frame's views are set up, in the order they draw: the monitors (`viewrender.cpp:2074-2081`), the 3D sky and the main one.</summary>
    /// <param name="leaves">The map's tree, or null for none.</param>
    /// <param name="visibility">Its visibility, or null for none.</param>
    /// <param name="views">The frame's other views.</param>
    /// <param name="skyRoom">The `sky_camera`'s origin, which the sky's visibility is asked from; null for none.</param>
    /// <param name="eye">The main view's origin.</param>
    public void Stand(BspLeafTree? leaves, BspVisibility? visibility, in RenderableViews views, Vector3? skyRoom, Vector3 eye)
    {
        foreach (MonitorRenderableView monitor in views.Monitors ?? [])
        {
            Stand(leaves, visibility, new Vector3(monitor.World.Origin.X, monitor.World.Origin.Y, monitor.World.Origin.Z));
        }

        if (views.SkyCamera is not null && skyRoom is { } room)
        {
            Stand(leaves, visibility, room);
        }

        Stand(leaves, visibility, eye);
    }

    /// <summary>A view is set up.</summary>
    /// <param name="leaves">The map's tree, or null for none.</param>
    /// <param name="visibility">Its visibility, or null for none.</param>
    /// <param name="eye">The view's origin.</param>
    public void Stand(BspLeafTree? leaves, BspVisibility? visibility, Vector3 eye)
    {
        if (!ReferenceEquals(leaves, _leaves))
        {
            _cluster = -1;
        }

        (_leaves, _visibility) = (leaves, visibility);

        if (leaves?.ClusterAt(eye.X, eye.Y, eye.Z) is >= 0 and int cluster)
        {
            _cluster = cluster;
        }
    }

    /// <summary>`IsBoxVisible` of a point.</summary>
    /// <param name="place">The point.</param>
    /// <returns>Whether it may be seen; true where the map has no visibility.</returns>
    public bool Sees(Vector3 place) =>
        _leaves is not { } leaves || _visibility is not { HasData: true } visibility ||
        (_cluster >= 0 && visibility.Visible(_cluster, leaves.ClusterAt(place.X, place.Y, place.Z)));
}
