using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>The four console variables of the occlusion system, each with the engine's default (engine.dll x64 of 2026-12-23; none is a cheat).</summary>
/// <param name="Enabled">`r_occlusion`.</param>
/// <param name="MaxOccludeeArea">`r_occludeemaxarea`: how much of the screen, in percent, a thing may take and still be asked about; 0 for the map's own.</param>
/// <param name="MinOccluderArea">`r_occluderminarea`: how much an occluder must take to count; 0 for the map's own.</param>
/// <param name="MinOccluders">`r_occludermincount`: how many count however small they are.</param>
public readonly record struct OcclusionSettings(bool Enabled, float MaxOccludeeArea = 0f, float MinOccluderArea = 0f, int MinOccluders = 0);

/// <summary>What a view's occluders are asked by; the default asks none.</summary>
/// <param name="State">What the demo says of them.</param>
/// <param name="Settings">The watcher's console variables.</param>
public readonly record struct Occlusion(OccluderState State, OcclusionSettings Settings);

/// <summary>A map's occluders, as `COcclusionSystem` asks them for one view (B1229).</summary>
/// <param name="occluders">The map's, by number.</param>
/// <remarks>
/// *Read in disassembly*, engine.dll x64 of 2026-12-23: the view is set at <c>0x18010cbf0</c>, for every 3D view a frustum is pushed for. A model is
/// asked about after the frustum has kept it (`clientleafsystem.cpp:1652`), and nothing but a studio model is.
/// </remarks>
public sealed class MapOccluders(IReadOnlyList<BspOccluder> occluders)
{
    /// <summary>A view's volume with what hides things from its eye.</summary>
    /// <param name="frustum">The volume.</param>
    /// <param name="camera">The camera.</param>
    /// <param name="by">What they are asked by.</param>
    /// <returns>The volume; as it was where nothing can hide anything.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="camera"/> is null.</exception>
    public ViewFrustum In(ViewFrustum frustum, FreeCamera camera, Occlusion by)
    {
        ArgumentNullException.ThrowIfNull(camera);

        return by.Settings.Enabled && occluders.Count > 0 && by.State.Areas is { } areas
            ? frustum.WithOccluders(new ViewOccluders(occluders, camera, areas, by.State, by.Settings))
            : frustum;
    }
}

/// <summary>
/// The occluders of one view and whether they hide a box (B1229): `COcclusionSystem::IsOccluded` (engine.dll <c>0x18010a730</c>).
/// </summary>
/// <remarks>
/// A scan of the screen, row by row. The occluders' faces are cut to one flat picture, each part of it the nearest face, with only the edges where the
/// face changes (<see cref="OccluderEdges.Reduce"/>). A box is hidden when at every row where an edge of either begins or ends, and at every edge along
/// that row, something of the picture's stands before the box's own faces. Depth on a flat face is linear over the screen, so those points say it for all.
///
/// The picture is made at the first question, as there. For one thread at a time: it holds the box it works on.
/// </remarks>
public sealed class ViewOccluders
{
    /// <summary>`m_flMaxOccludeeArea` and `m_flMinOccluderArea` where the map says nothing (<c>0x18010cbb0</c>).</summary>
    private const float DefaultArea = 5f;

    /// <summary>What makes a share of the screen of a percentage: a box's, and a face's, which is counted twice (<c>0x18010a730</c>, <c>0x180109ed0</c>).</summary>
    private const float OccludeeShare = 0.01f, OccluderShare = 0.02f;

    /// <summary>How near two corners cut by the near plane are to be one (<c>0x1801094c0</c>).</summary>
    private const float SameCorner = 0.001f;

    private const int BoxCorners = 8, BoxFaces = 6;

    /// <summary>Each corner of a box from an earlier one, a side further (<c>0x180472f80</c>, <c>0x180472fa0</c>).</summary>
    private static readonly int[] CornerFrom = [-1, 0, 0, 1, 0, 1, 2, 3], CornerAlong = [-1, 0, 1, 1, 2, 2, 2, 2];

    /// <summary>The box's edges, two corners and the two faces they part (<c>0x180472e90</c>); a face is its axis twice, and one more for the far side.</summary>
    private static readonly (int From, int To, int FaceFrom, int FaceTo)[] EdgeOf =
    [
        (0, 1, 2, 4), (2, 0, 0, 4), (1, 3, 1, 4), (3, 2, 3, 4), (0, 4, 0, 2), (5, 1, 1, 2),
        (6, 2, 0, 3), (3, 7, 1, 3), (5, 4, 2, 5), (4, 6, 0, 5), (7, 5, 1, 5), (6, 7, 3, 5),
    ];

    private readonly IReadOnlyList<BspOccluder> _map;
    private readonly AreaState _areas;
    private readonly IReadOnlyDictionary<int, bool> _switched;
    private readonly float _maxOccludee, _minOccluder;
    private readonly int _minOccluders;

    private readonly Vector3 _eye, _forward, _right, _up;
    private readonly float _near, _scaleX, _scaleY, _depthScale, _depthOffset, _lens;

    /// <summary>The occluders' picture, null until it is asked for.</summary>
    private OccluderEdges? _picture;

    private readonly OccluderEdges _box = new();
    private readonly Vector3[] _corners = new Vector3[BoxCorners];
    private readonly Vector4[] _projected = new Vector4[BoxCorners];
    private readonly int[] _faces = new int[BoxFaces];

    internal ViewOccluders(
        IReadOnlyList<BspOccluder> map, FreeCamera camera, AreaState areas, OccluderState state, OcclusionSettings settings)
    {
        (_map, _areas, _switched) = (map, areas, state.Switched);
        _maxOccludee = OccludeeShare * Given(settings.MaxOccludeeArea, state.MaxOccludeeArea);
        _minOccluder = OccluderShare * Given(settings.MinOccluderArea, state.MinOccluderArea);
        _minOccluders = settings.MinOccluders;

        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = camera.Basis();
        _eye = new Vector3(camera.Origin.X, camera.Origin.Y, camera.Origin.Z);
        _forward = new Vector3(forward.X, forward.Y, forward.Z);
        _right = new Vector3(right.X, right.Y, right.Z);
        _up = new Vector3(up.X, up.Y, up.Z);
        _near = camera.NearZ;

        // The projection's own four numbers: across, up, and the depth from 0 at the near plane to 1 at the far.
        float tan = MathF.Tan(camera.FieldOfView * (MathF.PI / 180f) * 0.5f);
        (_scaleX, _scaleY) = (1f / tan, camera.Aspect / tan);
        _depthOffset = camera.FarZ / (camera.FarZ - camera.NearZ);
        _depthScale = camera.NearZ * camera.FarZ / (camera.FarZ - camera.NearZ);
        _lens = 1f / (tan * tan);
    }

    /// <summary>The console variable, else the map's, else the engine's own.</summary>
    private static float Given(float asked, float map)
    {
        float said = asked == 0f ? map : asked;
        return said == 0f ? DefaultArea : said;
    }

    /// <summary>Whether something hides all of a box.</summary>
    /// <param name="min">The box's lower corner.</param>
    /// <param name="max">Its upper corner.</param>
    /// <returns>True when nothing of it can be seen.</returns>
    public bool Hides(Vector3 min, Vector3 max)
    {
        _picture ??= Picture();
        if (_picture.Count == 0)
        {
            return false;
        }

        float before = Vector3.Dot(((max + min) * 0.5f) - _eye, _forward);
        Vector3 size = max - min;
        float depth = before + _near;
        bool asked = before > 0f && size.LengthSquared() * 0.25f * _lens / (depth * depth) < _maxOccludee;
        if (!asked || !Project(min, size))
        {
            return false;
        }

        Outline(min, max);

        // A box with no edge that rises, one of no size among them, is hidden (0x18010b288 to 0x18010b4ca).
        return _box.Count == 0 || Covered(_picture, _box);
    }

    /// <summary>The box's corners on the screen; false with one at or behind the eye, or before the near plane.</summary>
    private bool Project(Vector3 min, Vector3 size)
    {
        ReadOnlySpan<Vector4> sides = [Side(0, size.X), Side(1, size.Y), Side(2, size.Z)];

        for (int corner = 0; corner < BoxCorners; corner++)
        {
            Vector4 at = corner == 0 ? Clip(min) : _projected[CornerFrom[corner]] + sides[CornerAlong[corner]];
            _projected[corner] = at;
            if (!(at.W > 0f && at.Z / at.W > 0f))
            {
                return false;
            }

            _corners[corner] = new Vector3(at.X, at.Y, at.Z) / at.W;
        }

        return true;
    }

    private Vector4 Clip(Vector3 point)
    {
        Vector3 from = point - _eye;
        float depth = Vector3.Dot(from, _forward);
        return new Vector4(Vector3.Dot(from, _right) * _scaleX, Vector3.Dot(from, _up) * _scaleY, (depth * _depthOffset) - _depthScale, depth);
    }

    /// <summary>A step along an axis of the world, projected.</summary>
    private Vector4 Side(int axis, float length) =>
        length * new Vector4(_right[axis] * _scaleX, _up[axis] * _scaleY, _forward[axis] * _depthOffset, _forward[axis]);

    /// <summary>The edges of the box's faces that look at the eye, from the first row on.</summary>
    private void Outline(Vector3 min, Vector3 max)
    {
        _box.Clear();

        for (int face = 0; face < BoxFaces; face++)
        {
            int axis = face >> 1;
            bool far = (face & 1) != 0;
            float beyond = far ? _eye[axis] - max[axis] : min[axis] - _eye[axis];
            _faces[face] = OccluderEdges.None;

            if (beyond > 0f)
            {
                // The plane's normal is the axis, outward, so the eye is that far before it.
                Vector3 normal = Vector3.Zero;
                normal[axis] = far ? 1f : -1f;
                _faces[face] = _box.AddSurface(Surface(normal, -beyond));
            }
        }

        foreach ((int from, int to, int faceFrom, int faceTo) in EdgeOf)
        {
            if (_faces[faceFrom] == OccluderEdges.None && _faces[faceTo] == OccluderEdges.None)
            {
                continue;
            }

            if (_corners[to].Y <= _corners[from].Y)
            {
                _box.AddSorted(_corners[to], _corners[from], _faces[faceTo], _faces[faceFrom]);
            }
            else
            {
                _box.AddSorted(_corners[from], _corners[to], _faces[faceFrom], _faces[faceTo]);
            }
        }
    }

    /// <summary>A plane as the screen has it.</summary>
    /// <param name="normal">Its normal in the world.</param>
    /// <param name="distance">Its distance from the eye along that.</param>
    private OccluderEdges.Surface Surface(Vector3 normal, float distance)
    {
        float over = distance == 0f ? 0f : _depthScale / distance;
        return new OccluderEdges.Surface
        {
            X = Vector3.Dot(normal, _right) * over / _scaleX,
            Y = Vector3.Dot(normal, _up) * over / _scaleY,
            Depth = _depthOffset - (Vector3.Dot(normal, _forward) * over),
        };
    }

    /// <summary>Every occluder that counts, cut to what of them is nearest (<c>0x18010b990</c>, <c>0x180109ed0</c>, <c>0x18010c560</c>).</summary>
    private OccluderEdges Picture()
    {
        OccluderEdges all = new();
        List<Vector3> met = [];

        for (int number = _map.Count - 1; number >= 0; number--)
        {
            BspOccluder occluder = _map[number];
            bool active = _switched.TryGetValue(number, out bool on) ? on : !occluder.Inactive;
            if (!active || !_areas.HasArea(occluder.Area))
            {
                continue;
            }

            foreach (BspOccluderPolygon polygon in occluder.Polygons)
            {
                Add(all, polygon, met);
            }
        }

        all.KeepLargest(_minOccluder, _minOccluders);
        return all.Reduce();
    }

    private void Add(OccluderEdges all, BspOccluderPolygon polygon, List<Vector3> met)
    {
        // It hides only from an eye before it.
        float before = Vector3.Dot(polygon.Normal, _eye) - polygon.Distance;
        if (!(before > 0f))
        {
            return;
        }

        float near = Vector3.Dot(_forward, _eye) + _near;
        List<Vector3> corners = Kept(polygon.Corners, point => Vector3.Dot(point, _forward) - near, out bool cut);

        for (int at = 0; at < corners.Count; at++)
        {
            Vector4 clip = Clip(corners[at]);
            corners[at] = new Vector3(clip.X, clip.Y, MathF.Max(clip.Z, 0f)) / clip.W;
        }

        float area = OnScreen(corners);
        if (!(area > 0f))
        {
            return;
        }

        if (cut)
        {
            Join(corners, met);
        }

        OccluderEdges.Surface surface = Surface(polygon.Normal, -before);
        surface.Area = area;
        int own = all.AddSurface(surface);
        Vector3 last = corners[^1];

        foreach (Vector3 corner in corners)
        {
            if (last.Y <= corner.Y)
            {
                all.AddSorted(last, corner, own, own);
            }
            else
            {
                all.AddSorted(corner, last, own, own);
            }

            last = corner;
        }
    }

    /// <summary>Corners at the near plane made one with those of an earlier face where they all but are, so that no gap shows between two faces.</summary>
    private static void Join(List<Vector3> corners, List<Vector3> met)
    {
        for (int at = 0; at < corners.Count; at++)
        {
            Vector3 corner = corners[at];
            if (MathF.Abs(corner.Z) > SameCorner)
            {
                continue;
            }

            int same = met.FindLastIndex(other => AllButOne(other, corner));
            if (same >= 0)
            {
                corners[at] = met[same];
            }
            else
            {
                met.Add(corner);
            }
        }
    }

    private static bool AllButOne(Vector3 left, Vector3 right)
    {
        Vector3 apart = Vector3.Abs(left - right);
        return apart.X <= SameCorner && apart.Y <= SameCorner && apart.Z <= SameCorner;
    }

    /// <summary>Twice the size of what of a face is on the screen; 0 where none is, or it is turned away.</summary>
    private static float OnScreen(List<Vector3> corners)
    {
        List<Vector3> on = Kept(corners, static point => 1f - point.X, out _);
        on = Kept(on, static point => point.X + 1f, out _);
        on = Kept(on, static point => point.Y + 1f, out _);
        on = Kept(on, static point => 1f - point.Y, out _);

        float area = 0f;
        for (int at = 1; at < on.Count - 1; at++)
        {
            Vector3 one = on[at] - on[0], next = on[at + 1] - on[0];
            area -= MathF.Min((next.Y * one.X) - (one.Y * next.X), 0f);
        }

        return area;
    }

    /// <summary>A polygon's part where <paramref name="inside"/> is not negative.</summary>
    private static List<Vector3> Kept(IReadOnlyList<Vector3> corners, Func<Vector3, float> inside, out bool cut)
    {
        List<Vector3> kept = new(corners.Count + 1);
        cut = false;
        if (corners.Count == 0)
        {
            return kept;
        }

        Vector3 last = corners[^1];
        float lastIn = inside(last);

        foreach (Vector3 corner in corners)
        {
            float isIn = inside(corner);
            if ((isIn >= 0f) != (lastIn >= 0f))
            {
                kept.Add(last + ((corner - last) * (lastIn / (lastIn - isIn))));
                cut = true;
            }

            if (isIn >= 0f)
            {
                kept.Add(corner);
            }

            (last, lastIn) = (corner, isIn);
        }

        return kept;
    }

    /// <summary>Whether the picture stands before the box at every row where either changes.</summary>
    private static bool Covered(OccluderEdges picture, OccluderEdges box)
    {
        picture.Start();
        box.Start();

        if (box.NextRow < picture.NextRow)
        {
            return false;
        }

        float row = box.NextRow;
        if (row >= 1f)
        {
            return true;
        }

        box.Advance(row);
        picture.Advance(row);

        while (CoveredAt(picture, box, row))
        {
            if (row >= 1f)
            {
                return true;
            }

            row = MathF.Min(1f, MathF.Min(box.NextRow, picture.NextRow));
            if (!box.Advance(row))
            {
                return true;
            }

            if (!picture.Advance(row))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>The same along one row (<c>0x18010b4e0</c>).</summary>
    private static bool CoveredAt(OccluderEdges picture, OccluderEdges box, float row)
    {
        int mine = box.First;
        while (box[mine].At <= -1f)
        {
            mine = box[mine].Next;
        }

        // Nothing of it is on the screen here. The end is past every edge.
        if (box[mine].At >= 1f && (mine == box.First || mine == OccluderEdges.End))
        {
            return true;
        }

        float x = box[mine].At;
        if (mine != box.First)
        {
            // It comes in from the left of the screen.
            x = -1f;
            mine = box[mine].Previous;
        }

        int its = picture.First;
        while (picture[its].At <= x)
        {
            its = picture[its].Next;
        }

        OccluderEdges.Surface own = box.SurfaceOf(box[mine].Right), over = picture.SurfaceOf(picture[its].Left);

        while (over.DepthAt(x, row) <= own.DepthAt(x, row))
        {
            int next = box[mine].Next;
            if (next == OccluderEdges.End)
            {
                return true;
            }

            if (its == OccluderEdges.End)
            {
                return false;
            }

            if (picture[its].At < box[next].At)
            {
                x = picture[its].At;
                its = picture[its].Next;
                over = picture.SurfaceOf(picture[its].Left);
            }
            else
            {
                x = box[next].At;
                mine = next;
                own = box.SurfaceOf(box[mine].Right == OccluderEdges.None ? box[mine].Left : box[mine].Right);
            }
        }

        return false;
    }
}
