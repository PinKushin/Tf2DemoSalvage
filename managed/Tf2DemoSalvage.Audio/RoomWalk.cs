using System;
using System.Numerics;

namespace Tf2DemoSalvage.Audio;

/// <summary>What a line of the room's walk met: `trace_t`, as far as it is asked.</summary>
/// <param name="Fraction">How far it got, 1 for all of the way.</param>
/// <param name="Solid">Whether it began in something (`startsolid` or `allsolid`).</param>
/// <param name="Sky">Whether that is the sky (`SURF_SKY`).</param>
/// <param name="Reflectivity">How much its surface gives back (`audioreflectivity`), 0.5 for one that does not say.</param>
public readonly record struct RoomHit(float Fraction, bool Solid, bool Sky, float Reflectivity)
{
    /// <summary>`DidHit`.</summary>
    public bool Hit => Fraction < 1f || Solid;
}

/// <summary>A line through the level for the room's walk.</summary>
/// <param name="from">Where it starts.</param>
/// <param name="to">Where it would end.</param>
/// <param name="props">Whether static props, windows and movable brushes stop it too (<c>0x4003</c>, `CTraceFilterDAS`), or solid brushes and terrain alone (1).</param>
/// <returns>What it met.</returns>
public delegate RoomHit RoomTrace(Vector3 from, Vector3 to, bool props);

/// <summary>
/// The room the listener stands in, measured as TF2 does: twenty rays, three a frame, and the rooms already met kept where they were
/// (B1020; <c>RoomWalkConformanceTests</c>).
/// </summary>
internal sealed class RoomWalk
{
    /// <summary>The rooms it remembers, each with a preset of its own from <see cref="FirstPreset"/> on.</summary>
    private const int Rooms = 40;

    /// <summary>The first of the file's empty presets kept for measured rooms.</summary>
    private const int FirstPreset = 60;

    private const float Reach = 4800f;

    /// <summary>Rays below this are the horizontal ones, from the room's center.</summary>
    private const int Horizontal = 8;

    private const int Up = 18;

    private const int Down = 19;

    /// <summary>The twenty rays, as offsets (<c>I:0x180023e60</c>).</summary>
    private static readonly Vector3[] Rays =
    [
        new(4800, 0, 0), new(-4800, 0, 0), new(0, 4800, 0), new(0, -4800, 0),
        new(-2496, 2304, 0), new(2496, -2304, 0), new(2496, 2304, 0), new(-2496, -2304, 0),
        new(2496, 2304, 1248), new(2496, 2304, 2496), new(1248, 1152, 2496),
        new(-2496, -2304, 1248), new(-2496, -2304, 2496), new(-1248, -1152, 2496),
        new(-2496, 0, 2496), new(0, 1248, 2496), new(0, -2496, 2496), new(1248, 0, 2496),
        new(0, 0, 4800), new(0, 0, -4800),
    ];

    /// <summary>A room remembered.</summary>
    private sealed class Node
    {
        public required Vector3 Center { get; init; }

        public required RoomShape Shape { get; init; }

        public required int Preset { get; init; }

        /// <summary>How far from its center it is still asked.</summary>
        public required int Near { get; init; }

        public bool Seen { get; set; }
    }

    private readonly DspPresets _presets;

    private readonly int[] _distance = new int[Rays.Length];
    private readonly float[] _reflectivity = new float[Rays.Length];
    private readonly bool[] _open = new bool[Rays.Length];

    private readonly Node?[] _nodes = new Node?[Rooms];

    /// <summary>The node last matched or made.</summary>
    private Node? _last;

    private int _nextNode;
    private int _asked;
    private int _visited;

    private int _ray;
    private bool _walked;
    private RoomShape _shape;
    private Vector3 _listener;
    private Vector3 _center;

    /// <summary>A ceiling under 108 units, whole; 0 for a higher one.</summary>
    private int _low;

    /// <summary>`host_time` when the room last changed.</summary>
    private double _changed;

    /// <summary>One that has met no room.</summary>
    /// <param name="presets">Whose empty presets it fills as it makes rooms.</param>
    public RoomWalk(DspPresets presets) => _presets = presets;

    /// <summary>`dsp_automatic`: the preset of the room last found, 0 for none.</summary>
    public int Preset { get; set; }

    /// <summary>
    /// Forgets the rays cast so far, and not the rooms. How many of those were asked, and which were seen, stand too, as the engine leaves them:
    /// it zeroes the walk's own record alone (<c>I:0x180022ad1</c>), and both are outside it.
    /// </summary>
    public void Restart()
    {
        _ray = 0;
        _walked = false;
        _low = 0;
    }

    /// <summary>One frame's three rays, and what follows from the twentieth (<c>I:0x1800229e0</c>).</summary>
    /// <param name="listener">`MainViewOrigin`.</param>
    /// <param name="hostTime">`host_time`.</param>
    /// <param name="trace">The level.</param>
    public void Step(Vector3 listener, double hostTime, RoomTrace trace)
    {
        if (Math.Abs(hostTime - _changed) < 0.25)
        {
            return;
        }

        for (int cast = 0; cast < 3; cast++)
        {
            Cast(listener, trace);
        }

        if (_walked && VisitNodes(trace))
        {
            Judge(hostTime);
        }
    }

    /// <summary>
    /// Finds the room at once, for a jump that lands in one: every ray, every room remembered, whatever the clock says. Above the engine,
    /// which is dry for some seven frames after a jump (docs/ABOVE-VALVE.md).
    /// </summary>
    /// <param name="listener">Where the ears landed.</param>
    /// <param name="hostTime">`host_time`.</param>
    /// <param name="trace">The level.</param>
    public void Settle(Vector3 listener, double hostTime, RoomTrace trace)
    {
        Restart();
        ForgetSeen();

        for (int cast = 0; cast < Rays.Length; cast++)
        {
            Cast(listener, trace);
        }

        if (!_walked)
        {
            return;
        }

        while (!VisitNodes(trace))
        {
            // Each call stops at a room it sees.
        }

        Judge(hostTime);
    }

    /// <summary>One ray; the first starts the walk, where it can start (<c>I:0x180024500</c>).</summary>
    private void Cast(Vector3 listener, RoomTrace trace)
    {
        if (_walked || (_ray == 0 && !Begin(listener, trace)))
        {
            return;
        }

        Vector3 from = _ray < Horizontal ? _center : _listener;
        Vector3 to = from + Rays[_ray];
        RoomHit met = trace(from, to, props: false);

        if ((!met.Hit || met.Sky) && _ray < Horizontal)
        {
            met = trace(from, to, props: true);
        }

        // A ray that reaches its end more than 2,400 units up has met no roof there is.
        bool open = met.Hit ? met.Sky : Rays[_ray].Z > Reach / 2f;
        float distance = open && _ray < Horizontal ? 1f : Reach;
        float reflectivity = 0f;

        if (met.Hit && !met.Sky)
        {
            reflectivity = Math.Clamp(met.Reflectivity, 0f, 1f);
            distance = DistanceOf(from, Vector3.Lerp(from, to, met.Fraction), trace);
        }

        (_distance[_ray], _reflectivity[_ray], _open[_ray]) = (DspMath.Trunc(distance), reflectivity, open);

        if (++_ray == Rays.Length)
        {
            _ray = 0;
            _walked = Reduce();
        }
    }

    /// <summary>How far a ray's end is: along it, or for one that looks up, how high over the floor beneath (<c>I:0x180023b90</c>).</summary>
    private float DistanceOf(Vector3 from, Vector3 end, RoomTrace trace)
    {
        float along = Vector3.Distance(from, end);

        if (_ray is < Horizontal or Down)
        {
            return along;
        }

        Vector3 high = end.Z < from.Z ? from : end;
        Vector3 under = high - new Vector3(0f, 0f, Reach);
        RoomHit floor = trace(high, under, props: true);

        return floor.Hit ? Vector3.Distance(high, Vector3.Lerp(high, under, floor.Fraction)) : along;
    }

    /// <summary>
    /// Starts a walk, unless the floor is more than 72 units below. **Whether the horizontal rays leave the ears for a height of their own is asked of
    /// the floor**, struck and no sky, and not of the ceiling: the engine asks its trace down a second time where it means the one up
    /// (<c>I:0x1800244b6</c>). How high is the two traces' together, 4,800 for a ceiling that is not there (<c>I:0x180023fb0</c>).
    /// </summary>
    private bool Begin(Vector3 listener, RoomTrace trace)
    {
        _listener = _center = listener;
        _low = 0;
        RoomHit down = trace(listener, listener + Rays[Down], props: true);
        float floor = Reach * down.Fraction;

        if (down.Hit && floor > 72f)
        {
            return false;
        }

        RoomHit up = trace(listener, listener + Rays[Up], props: true);

        if (down.Hit && !down.Sky)
        {
            _center.Z = CenterHeight(listener.Z - floor, (int)(Reach * up.Fraction) + (int)floor);
        }

        return true;
    }

    /// <summary>How high the horizontal rays go (<c>I:0x180023fb0</c>): over a man, over a door, or just under a lower ceiling.</summary>
    private float CenterHeight(float floor, int height)
    {
        const int Wall = 128;
        const int Door = 112;
        const int LowCeiling = 108;

        if (height > Wall)
        {
            return floor + Wall + 1f;
        }

        if (height > Door)
        {
            return floor + Door + 1f;
        }

        if (height <= LowCeiling)
        {
            _low = height;
        }

        return floor + height - 1f;
    }

    /// <summary>Twenty rays to one room; false for a walk that saw the sky past a roof (<c>I:0x1800220a0</c>).</summary>
    private bool Reduce()
    {
        bool sky = Array.IndexOf(_open, true, Horizontal, Up - Horizontal) >= 0;

        if (sky && !_open[Up])
        {
            return false;
        }

        ReadOnlySpan<int> spans =
        [
            _distance[0] + _distance[1], _distance[2] + _distance[3], _distance[4] + _distance[5], _distance[6] + _distance[7],
        ];
        float straight = Math.Max(1f, spans[0] * spans[1]);
        float turned = Math.Max(1f, spans[2] * spans[3]);
        int pair = straight > turned ? 0 : 2;

        // Two areas near each other: the one with the longest span.
        if (1f - (Math.Min(straight, turned) / Math.Max(straight, turned)) <= 0.25f)
        {
            pair = Math.Max(spans[2], spans[3]) > Math.Max(spans[0], spans[1]) ? 2 : 0;
        }

        int height = 0;
        float ceiling = _reflectivity[Up];

        for (int ray = Horizontal; ray <= Up; ray++)
        {
            height = Math.Max(height, _distance[ray]);
            ceiling = _reflectivity[ray] == 0f ? 0f : ceiling;
        }

        ReadOnlySpan<float> walls = _reflectivity.AsSpan(pair * 2, 4);
        _shape = new RoomShape(
            sky || _open[Up],
            Math.Min(spans[pair], spans[pair + 1]),
            Math.Max(spans[pair], spans[pair + 1]),
            height,
            (ceiling + (walls[0] + walls[1] + walls[2] + walls[3]) + _reflectivity[Down]) / 6f,
            (walls[0], walls[1], walls[2], walls[3]));

        return true;
    }

    /// <summary>
    /// Asks the forty rooms in turn whether they are near and in sight, a frame ending at one that is; true when all have been
    /// (<c>I:0x180023160</c>).
    /// </summary>
    private bool VisitNodes(RoomTrace trace)
    {
        for (int visit = 0; visit < Rooms && _visited < Rooms; visit++)
        {
            Node? node = _nodes[_asked];
            _asked = (_asked + 1) % Rooms;
            _visited++;

            if (node is not null && Vector3.Distance(_center, node.Center) is float away && away <= node.Near)
            {
                node.Seen = away <= 480f && !trace(_center, node.Center, props: true).Hit;

                if (node.Seen)
                {
                    break;
                }
            }
        }

        return _visited >= Rooms;
    }

    /// <summary>Whose room this is: one in sight, the last one still, or a new one.</summary>
    private void Judge(double hostTime)
    {
        if (Largest() is { } known)
        {
            _changed = known.Preset != Preset ? hostTime : _changed;
            Preset = known.Preset;
            _last = known;
        }
        else if (_last is { } last && StillTheLast(last))
        {
            // Its preset still. After a clear, which forgets the number, it is given back: above the engine, which writes none here
            // (docs/ABOVE-VALVE.md).
            Preset = Preset == 0 ? last.Preset : Preset;
        }
        else if (_low == 0 || _shape.Height <= _low || (float)_low / _shape.Height >= 0.8f)
        {
            Remember();
            _changed = hostTime;
        }

        ForgetSeen();
        _walked = false;
    }

    /// <summary>No room is in sight and none was asked: how each round of asking begins.</summary>
    private void ForgetSeen()
    {
        foreach (Node? node in _nodes)
        {
            if (node is not null)
            {
                node.Seen = false;
            }
        }

        _visited = 0;
    }

    private Node? Largest()
    {
        Node? largest = null;
        int most = 0;

        foreach (Node? node in _nodes)
        {
            if (node is { Seen: true } && node.Shape.Outside == _shape.Outside && node.Shape.Width * node.Shape.Length > most)
            {
                largest = node;
                most = node.Shape.Width * node.Shape.Length;
            }
        }

        return largest;
    }

    private bool StillTheLast(Node last)
    {
        if (new Vector2(_center.X - last.Center.X, _center.Y - last.Center.Y).Length() <= 48f)
        {
            return true;
        }

        float width = last.Shape.Width == 0 ? 0f : (float)_shape.Width / last.Shape.Width;
        float length = last.Shape.Length == 0 ? 0f : (float)_shape.Length / last.Shape.Length;

        if (width > 1f)
        {
            width = 1f / width;
        }

        // The engine's own slip: a longer room's length is weighed as its width, and its length as no different.
        if (length > 1f)
        {
            width = 1f / length;
        }

        return 1f - width < 0.4f && 1f - length < 0.4f && last.Shape.Outside == _shape.Outside;
    }

    private void Remember()
    {
        int preset = FirstPreset + _nextNode;

        if (preset < _presets.Count)
        {
            _presets[preset] = RoomPreset.Build(_presets, _shape);
        }

        Preset = preset;
        _last = _nodes[_nextNode] = new Node
        {
            Center = _center,
            Shape = _shape,
            Preset = preset,
            Near = _shape.Outside ? 1200 : Math.Min(Math.Min(_shape.Length, _shape.Width * 5), 480),
        };
        _nextNode = (_nextNode + 1) % Rooms;
    }
}
