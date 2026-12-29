using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

// Valve's own exact comparisons: two edges stand at one place on a row, or one is a whit past the other, and the list's order hangs on which.
#pragma warning disable S1244

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Faces on the screen as their edges, first row first, and a scan over them: `CEdgeList` and `CWingedEdgeList` of the engine's `OcclusionSystem.cpp` (B1229).
/// </summary>
/// <remarks>
/// *Read in disassembly*, engine.dll x64 of 2026-12-23: the scan <c>0x180109b00</c>, the order <c>0x18010a1d0</c>, the cut to what is nearest
/// <c>0x18010c560</c> with <c>0x18010a600</c> and <c>0x18010c090</c>. The edges a row crosses hang in a list between <see cref="Head"/> and
/// <see cref="End"/>, by where it crosses them.
/// </remarks>
internal sealed class OccluderEdges
{
    /// <summary>No face: what is behind all of them.</summary>
    public const int None = -1;

    /// <summary>What stands after every edge a row crosses.</summary>
    public const int End = 1;

    private const int Head = 0;
    private const int Reserved = 2;

    /// <summary>The last row of the cut, a little past the screen (<c>0x18010c560</c>).</summary>
    private const float LastRow = 1.001f;

    /// <summary>How near in depth two faces count as touching, and how near an edge's end is to going on (<c>0x18010c090</c>).</summary>
    private const float SameDepth = 1e-6f, SameEnd = 0.001f;

    /// <summary>The most rows one cut takes, ours: past it nothing is hidden. A map is a stranger's file, and one edge crossing another may not end.</summary>
    private const int MostRows = 1 << 16;

    /// <summary>A face, by its depth over the screen.</summary>
    public struct Surface
    {
        /// <summary>What its depth loses a step across, and a step up.</summary>
        public float X, Y;

        /// <summary>Its depth at the middle of the screen.</summary>
        public float Depth;

        /// <summary>Twice its size there.</summary>
        public float Area;

        /// <summary>Its depth where the cut stands, and its neighbors in the order of that; both 0 while it is not met.</summary>
        internal float Here;
        internal int Previous, Next;

        /// <summary>Its depth at a point of the screen.</summary>
        public readonly float DepthAt(float x, float y) => Depth - (x * X) - (y * Y);
    }

    /// <summary>An edge, from its first row to its last.</summary>
    public struct Edge
    {
        internal float X, Y, EndX, EndY, EndZ;

        /// <summary>How far it goes across in a row's step.</summary>
        internal float Slope;

        /// <summary>Where the row crosses it.</summary>
        public float At;

        /// <summary>The faces on its two sides; the same for one not cut yet.</summary>
        public int Left, Right;

        /// <summary>Its neighbors along the row.</summary>
        public int Previous, Next;
    }

    private static readonly Surface Behind = new() { Depth = float.MaxValue };

    private Edge[] _edges = new Edge[16];
    private Surface[] _surfaces = new Surface[8];
    private int _edgeCount = Reserved, _surfaceCount = Reserved;

    /// <summary>The next edge a row has not reached.</summary>
    private int _next;

    public OccluderEdges()
    {
        _edges[Head] = new Edge { At = -float.MaxValue, Left = None, Right = None, Next = End };
        _edges[End] = new Edge { At = float.MaxValue, Left = None, Right = None, Previous = Head };
        _surfaces[Head] = new Surface { Depth = -float.MaxValue, Here = -float.MaxValue, Next = End };
        _surfaces[End] = new Surface { Depth = float.MaxValue, Here = float.MaxValue, Previous = Head };
    }

    /// <summary>How many edges there are.</summary>
    public int Count => _edgeCount - Reserved;

    /// <summary>The next row where an edge begins or ends.</summary>
    public float NextRow { get; private set; }

    /// <summary>The first edge the row crosses, or <see cref="End"/>.</summary>
    public int First => _edges[Head].Next;

    /// <summary>An edge.</summary>
    /// <param name="edge">Its place.</param>
    public ref readonly Edge this[int edge] => ref _edges[edge];

    /// <summary>A face, or what is behind them all.</summary>
    /// <param name="surface">What <see cref="AddSurface"/> gave, or <see cref="None"/>.</param>
    public Surface SurfaceOf(int surface) => surface == None ? Behind : _surfaces[surface];

    /// <summary>Forgets all.</summary>
    public void Clear() => (_edgeCount, _surfaceCount) = (Reserved, Reserved);

    /// <summary>Adds a face.</summary>
    /// <param name="surface">It.</param>
    /// <returns>What it is called.</returns>
    public int AddSurface(Surface surface)
    {
        if (_surfaceCount == _surfaces.Length)
        {
            Array.Resize(ref _surfaces, _surfaceCount * 2);
        }

        _surfaces[_surfaceCount] = surface;
        return _surfaceCount++;
    }

    /// <summary>Adds an edge in its place: by its first row, then by where that crosses it, then by its slope. One along a row is none.</summary>
    /// <param name="from">Its corner of the first row.</param>
    /// <param name="to">Its corner of the last.</param>
    /// <param name="left">The face on its left.</param>
    /// <param name="right">The face on its right.</param>
    public void AddSorted(Vector3 from, Vector3 to, int left, int right)
    {
        float rows = to.Y - from.Y;
        if (!(rows > 0f))
        {
            return;
        }

        Edge added = new()
        {
            X = from.X, Y = from.Y, EndX = to.X, EndY = to.Y, EndZ = to.Z, Slope = (to.X - from.X) * (1f / rows), Left = left, Right = right,
        };
        int at = _edgeCount;
        AddLast(added);

        for (; at > Reserved && IsAfter(_edges[at - 1], added); at--)
        {
            _edges[at] = _edges[at - 1];
        }

        _edges[at] = added;
    }

    private int AddLast(Edge edge)
    {
        if (_edgeCount == _edges.Length)
        {
            Array.Resize(ref _edges, _edgeCount * 2);
        }

        _edges[_edgeCount] = edge;
        return _edgeCount++;
    }

    private static bool IsAfter(in Edge one, in Edge other)
    {
        int order = one.Y.CompareTo(other.Y);
        order = order == 0 ? one.X.CompareTo(other.X) : order;
        return (order == 0 ? one.Slope.CompareTo(other.Slope) : order) > 0;
    }

    /// <summary>Leaves only the largest faces and their edges (<c>0x180109ed0</c>).</summary>
    /// <param name="least">The least size, twice counted.</param>
    /// <param name="count">How many stay however small.</param>
    public void KeepLargest(float least, int count)
    {
        HashSet<int> kept =
        [
            .. Enumerable.Range(Reserved, _surfaceCount - Reserved)
                .OrderByDescending(surface => _surfaces[surface].Area)
                .Where((surface, rank) => rank < count || _surfaces[surface].Area >= least),
        ];
        int to = Reserved;

        for (int at = Reserved; at < _edgeCount; at++)
        {
            if (kept.Contains(_edges[at].Left))
            {
                _edges[to++] = _edges[at];
            }
        }

        _edgeCount = to;
    }

    /// <summary>Goes before the first row, but not before the screen's.</summary>
    public void Start()
    {
        _edges[Head].Next = End;
        _edges[End].Previous = Head;
        _next = Reserved;
        NextRow = MathF.Max(-1f, _edges[Reserved].Y);
    }

    /// <summary>Goes to a row: drops the edges that ended, takes up those that began.</summary>
    /// <param name="row">The row.</param>
    /// <returns>Whether anything is left after it.</returns>
    public bool Advance(float row)
    {
        NextRow = float.MaxValue;
        for (int at = First; at != End; at = _edges[at].Next)
        {
            ref Edge edge = ref _edges[at];
            if (row >= edge.EndY)
            {
                Unlink(at);
                continue;
            }

            edge.At = Crossing(edge, row);
            NextRow = MathF.Min(NextRow, edge.EndY);
        }

        TakeUp(row);
        return NextRow != float.MaxValue;
    }

    private static float Crossing(in Edge edge, float row) => ((row - edge.Y) * edge.Slope) + edge.X;

    private void TakeUp(float row)
    {
        for (; _next < _edgeCount && _edges[_next].Y <= row; _next++)
        {
            ref Edge edge = ref _edges[_next];
            if (edge.EndY > row)
            {
                edge.At = Crossing(edge, row);
                NextRow = MathF.Min(NextRow, edge.EndY);
                Link(_next, _edges[End].Previous);
            }
        }

        WaitForNext();
    }

    private void WaitForNext()
    {
        if (_next < _edgeCount)
        {
            NextRow = MathF.Min(NextRow, _edges[_next].Y);
        }
    }

    /// <summary>Hangs an edge in the row at its place, looked for backward from another.</summary>
    private void Link(int at, int after)
    {
        ref Edge edge = ref _edges[at];
        while (after != Head && (_edges[after].At > edge.At || (_edges[after].At == edge.At && _edges[after].Slope > edge.Slope)))
        {
            after = _edges[after].Previous;
        }

        (edge.Previous, edge.Next) = (after, _edges[after].Next);
        _edges[edge.Next].Previous = at;
        _edges[after].Next = at;
    }

    /// <summary>Takes an edge out of the row; it still knows its neighbors.</summary>
    private void Unlink(int at)
    {
        _edges[_edges[at].Previous].Next = _edges[at].Next;
        _edges[_edges[at].Next].Previous = _edges[at].Previous;
    }

    /// <summary>The same faces with only what is nearest of each: every edge left parts two faces, or a face from what is behind.</summary>
    /// <returns>The picture; none where it would take more than <see cref="MostRows"/>.</returns>
    public OccluderEdges Reduce()
    {
        OccluderEdges into = new();
        if (Count == 0)
        {
            return into;
        }

        for (int surface = Reserved; surface < _surfaceCount; surface++)
        {
            into.AddSurface(_surfaces[surface]);
        }

        List<(int Edge, int Made)> going = [], went = [];
        List<int> crossing = [];
        Start();
        float row = NextRow;
        NextRow = float.MaxValue;
        TakeUp(row);

        for (int rows = 0; rows < MostRows; rows++)
        {
            float to = FirstCrossing(row, crossing);
            bool last = to >= LastRow;
            to = last ? LastRow : to;
            (going, went) = (went, going);
            going.Clear();
            Emit(into, row, to, went, going);
            Pass(to);

            if (crossing.Count == 0)
            {
                TakeUp(to);
                last |= NextRow == float.MaxValue;
            }
            else
            {
                Cross(crossing);
                WaitForNext();
            }

            if (last)
            {
                return into;
            }

            row = to;
        }

        return new OccluderEdges();
    }

    /// <summary>The first row after this where two neighbors cross, with the second of each such pair, else the next where an edge begins or ends.</summary>
    private float FirstCrossing(float row, List<int> crossing)
    {
        crossing.Clear();
        float to = NextRow, before = -float.MaxValue;

        for (int at = First; at != End; at = _edges[at].Next)
        {
            ref readonly Edge edge = ref _edges[at];
            float x = Crossing(edge, to);

            if (x <= before)
            {
                ref readonly Edge other = ref _edges[edge.Previous];
                bool meet = edge.Slope < other.Slope && (edge.EndX != other.EndX || edge.EndY != other.EndY || edge.EndZ != other.EndZ);
                float after = (((edge.Y - other.Y) * edge.Slope) - (edge.X - other.X)) * (1f / (edge.Slope - other.Slope));

                if (meet && other.Y + after < NextRow)
                {
                    float met = MathF.Max(other.Y + after, row);
                    if (to != met)
                    {
                        crossing.Clear();
                        to = met;
                    }

                    crossing.Add(at);
                    x = (other.Slope * after) + other.X;
                }
            }

            before = x;
        }

        return to;
    }

    /// <summary>Moves the row's edges on, none past the one after it, and drops those that ended.</summary>
    private void Pass(float to)
    {
        NextRow = float.MaxValue;
        float before = -float.MaxValue;

        for (int at = First; at != End; at = _edges[at].Next)
        {
            ref Edge edge = ref _edges[at];
            if (to >= edge.EndY)
            {
                Unlink(at);
                continue;
            }

            before = edge.At = MathF.Max(Crossing(edge, to), before);
            NextRow = MathF.Min(NextRow, edge.EndY);
        }
    }

    /// <summary>Puts the edges that cross at one place, and those between them, at that place, then in the order they leave it.</summary>
    private void Cross(List<int> crossing)
    {
        for (int at = 0; at < crossing.Count;)
        {
            int edge = crossing[at++];
            int first = _edges[edge].Previous;
            while (first != Head && _edges[_edges[first].Previous].At == _edges[first].At)
            {
                first = _edges[first].Previous;
            }

            int past = _edges[edge].Next;
            while (true)
            {
                for (; at < crossing.Count && past == crossing[at]; at++)
                {
                    edge = past;
                    past = _edges[past].Next;
                }

                if (_edges[edge].At != _edges[past].At)
                {
                    break;
                }

                past = _edges[past].Next;
            }

            for (int between = _edges[first].Next; between != past; between = _edges[between].Next)
            {
                _edges[between].At = _edges[first].At;
            }
        }

        for (int at = First; at != End;)
        {
            (int before, int next) = (_edges[at].Previous, _edges[at].Next);
            if (_edges[before].At == _edges[at].At)
            {
                Unlink(at);
                Link(at, before);
            }

            at = next;
        }
    }

    /// <summary>Writes the edges between two rows where the nearest face changes, each going on from the rows before if it did there (<c>0x18010c090</c>).</summary>
    private void Emit(OccluderEdges into, float row, float to, List<(int Edge, int Made)> went, List<(int Edge, int Made)> going)
    {
        int nearest = None;
        float x = _edges[First].At;

        for (int at = First; at != End; at = _edges[at].Next)
        {
            ref readonly Edge edge = ref _edges[at];
            if (edge.At != x)
            {
                for (int met = _surfaces[Head].Next; met != End; met = _surfaces[met].Next)
                {
                    _surfaces[met].Here = _surfaces[met].DepthAt(edge.At, row);
                }

                x = edge.At;
            }

            Turn(edge.Left, x, row);
            ref readonly Edge after = ref _edges[edge.Next];
            int now = _surfaces[Head].Next == End ? None : _surfaces[Head].Next;

            if (nearest == now || (x == after.At && edge.Slope == after.Slope))
            {
                continue;
            }

            int made = GoesOn(into, went, edge, nearest, now);
            if (made == None)
            {
                float from = Crossing(edge, row);
                int last = into._edgeCount - 1;
                if (last >= Reserved && into._edges[last].Y == row)
                {
                    from = MathF.Max(from, into._edges[last].X);
                }

                made = into.AddLast(new Edge { X = from, Y = row, Slope = edge.Slope, Left = nearest, Right = now });
                Going(at, made);
            }
            else
            {
                Going(went[made].Edge, went[made].Made);
            }

            nearest = now;
        }

        void Going(int source, int made)
        {
            (into._edges[made].EndX, into._edges[made].EndY) = (Crossing(_edges[source], to), to);
            if (to < _edges[source].EndY)
            {
                going.Add((source, made));
            }
        }
    }

    /// <summary>Which of the edges written up to this row is the same line going on, or <see cref="None"/>.</summary>
    private static int GoesOn(OccluderEdges into, List<(int Edge, int Made)> went, in Edge edge, int left, int right)
    {
        for (int at = went.Count - 1; at >= 0; at--)
        {
            ref readonly Edge made = ref into._edges[went[at].Made];
            if (made.Left == left && made.Right == right && made.Slope == edge.Slope && MathF.Abs(made.EndX - edge.At) < SameEnd)
            {
                return at;
            }
        }

        return None;
    }

    /// <summary>A face begins or ends at an edge: into the order of depth, or out of it.</summary>
    private void Turn(int at, float x, float row)
    {
        ref Surface surface = ref _surfaces[at];
        if (surface.Next != 0)
        {
            _surfaces[surface.Previous].Next = surface.Next;
            _surfaces[surface.Next].Previous = surface.Previous;
            (surface.Previous, surface.Next) = (0, 0);
            return;
        }

        surface.Here = surface.DepthAt(x, row);
        int before = _surfaces[Head].Next;
        while (before != End && IsNearer(_surfaces[before], surface))
        {
            before = _surfaces[before].Next;
        }

        (surface.Previous, surface.Next) = (_surfaces[before].Previous, before);
        _surfaces[surface.Previous].Next = at;
        _surfaces[before].Previous = at;
    }

    /// <summary>Whether a face stands before another here, or, where they touch, will a step on.</summary>
    private static bool IsNearer(in Surface one, in Surface other)
    {
        float apart = one.Here - other.Here;
        return apart <= -SameDepth || (apart < SameDepth && other.Y <= one.Y);
    }
}
