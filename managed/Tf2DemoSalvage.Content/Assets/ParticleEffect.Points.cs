using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>The functions that move this collection's control points, or its children's (B984), each out of `builtin_particle_ops.obj`.</summary>
public sealed partial class ParticleEffect
{
    private const string PointPositions = "Set Control Point Positions";
    private const string PointToPlayer = "Set Control Point To Player";
    private const string PointToCenter = "Set Control Point To Particles' Center";
    private const string SpeedToPoint = "Remap CP Speed to CP";
    private const string ChildPoints = "Set child control points from particle positions";

    /// <summary>The four functions that set a control point before the emitters run: `ShouldRunBeforeEmitters`.</summary>
    private static bool RunsBeforeEmitters(ParticleFunction one) =>
        one.Function is PointPositions or PointToPlayer or PointToCenter or SpeedToPoint;

    /// <summary>What a parent's particle gave each control point beside its place.</summary>
    private readonly Dictionary<int, CarriedPoint> _carried = [];

    /// <summary>What a control point carries beside its place and axes, or what the constructor leaves one never given any.</summary>
    private CarriedPoint CarriedBy(int number) => _carried.GetValueOrDefault(number, CarriedPoint.Unset);

    /// <summary>The box when the last `Simulate` call ended (<see cref="KeepBounds"/>); 0 to 0 before one.</summary>
    private (Vector3 Min, Vector3 Max) _bounds;

    /// <summary>`SetControlPoint`: a point's place alone, on this collection and every one under it.</summary>
    private void MovePoint(int number, Vector3 at)
    {
        Reach(number);
        _points[number] = _points[number] with { At = at };

        foreach (ParticleEffect child in Children)
        {
            child.MovePoint(number, at);
        }
    }

    /// <summary>`SetControlPointOrientation`: a point's axes alone, where they are a frame.</summary>
    private void TurnPoint(int number, Vector3 forward, Vector3 right, Vector3 up)
    {
        Reach(number);

        ParticleControlPoint turned = new(_points[number].At, forward, right, up);

        _points[number] = IsFrame(turned) ? turned : _points[number];

        foreach (ParticleEffect child in Children)
        {
            child.TurnPoint(number, forward, right, up);
        }
    }

    /// <summary>Makes the points up to a number exist.</summary>
    private void Reach(int number)
    {
        while (_points.Count <= number)
        {
            _points.Add(ParticleControlPoint.Unset);
            _previous.Add(Vector3.Zero);
        }
    }

    /// <summary>Runs the operators that come before the emitters, in their own pass (`Simulate` +0x390, `SimulateFirstFrame` +0xd0).</summary>
    /// <param name="first">
    /// Whether this is the first frame, where the previous points become the present ones after each and `m_flPreviousDt` its first value.
    /// </param>
    private void OperateBeforeEmitters(bool first)
    {
        foreach (ParticleFunction one in System.Operators)
        {
            if (!RunsBeforeEmitters(one) || !(one.Window.Strength(Particles.Age) > 0f))
            {
                continue;
            }

            switch (one.Function)
            {
                case PointPositions:
                    PlacePoints(one);
                    break;

                case PointToPlayer:
                    PointAtPlayer(one);
                    break;

                case PointToCenter:
                    // A box nothing is in is FLT_MAX to −FLT_MAX, whose middle is 0: the offset alone, in the world.
                    MovePoint(
                        (int)one.Number("Control Point Number to Set", 1d),
                        ((_bounds.Min + _bounds.Max) * 0.5f) + one.Axes("Center Offset", Vector3.Zero));
                    break;

                default:
                    WriteSpeed(one);
                    break;
            }

            if (first)
            {
                RememberPoints();
                Particles.EndCall(ParticleStore.FirstPreviousStep);
            }
        }
    }

    /// <summary>`C_OP_SetControlPointPositions`: four points, about another point and in its frame, or in the world.</summary>
    /// <remarks>The frame is read once, before any of the four moves. The parents it also sets are read by nothing TF2 ships.</remarks>
    private void PlacePoints(ParticleFunction one)
    {
        bool world = one.Number("Set positions in world space", 0d) != 0d;
        ParticleControlPoint about = ControlPoint((int)one.Number("Control Point to offset positions from", 0d));

        Place("First", 1, new Vector3(128f, 0f, 0f));
        Place("Second", 2, new Vector3(0f, 128f, 0f));
        Place("Third", 3, new Vector3(-128f, 0f, 0f));
        Place("Fourth", 4, new Vector3(0f, -128f, 0f));

        void Place(string which, int number, Vector3 where)
        {
            Vector3 stated = one.Axes($"{which} Control Point Location", where);

            MovePoint((int)one.Number($"{which} Control Point Number", number), world ? stated : about.At + about.Turned(stated));
        }
    }

    /// <summary>`C_OP_SetControlPointToPlayer`: the middle of the local player plus a world offset, turned as they look.</summary>
    private void PointAtPlayer(ParticleFunction one)
    {
        int number = (int)one.Number("Control Point Number", 1d);
        ParticleControlPoint player = _query.LocalPlayer ?? default;

        MovePoint(number, player.At + one.Axes("Control Point Offset", Vector3.Zero));
        TurnPoint(number, player.Forward, player.Right, player.Up);
    }

    /// <summary>`C_OP_RemapSpeedtoCP`: one axis of a point from how fast another moves.</summary>
    private void WriteSpeed(ParticleFunction one)
    {
        int into = (int)one.Number("output control point", -1d);

        if (into < 0)
        {
            return;
        }

        int from = (int)one.Number("input control point", 0d);
        float speed = (ControlPoint(from).At - PreviousPoint(from)).Length() * (1f / Particles.PreviousStep);
        Vector3 at = ControlPoint(into).At;

        at[Math.Clamp((int)one.Number("Output field 0-2 X/Y/Z", 0d), 0, 2)] = RemapScalar.Target(
            speed,
            (float)one.Number("input minimum", 0d),
            (float)one.Number("input maximum", 1d),
            (float)one.Number("output minimum", 0d),
            (float)one.Number("output maximum", 1d));
        MovePoint(into, at);
    }

    /// <summary>`C_OP_SetChildControlPoints::Operate`: each child of a group has its points put on this collection's particles.</summary>
    /// <remarks>
    /// <code>
    /// n = min( # of control points to set, particles − first particle, 64 − first point )
    /// point ( first + k ) of the child and of all under it = XYZ of particle ( first particle + k )
    /// velocity:     ( XYZ − PREV_XYZ ) / dt;   radius: RADIUS
    /// density:      ALPHA
    /// orientation:  the way it moved, with `VectorVectors`' right and up; none when it did not
    /// </code>
    /// </remarks>
    private void PlaceChildren(ParticleFunction one)
    {
        int first = one.PointNumber("First control point to set");
        int from = (int)one.Number("first particle to copy", 0d);
        int count = Math.Min(Math.Min((int)one.Number("# of control points to set", 1d), Particles.Count - from), 64 - first);
        int group = (int)one.Number("Group ID to affect", 0d);
        bool velocity = one.Number("Set cp velocity for particles", 0d) != 0d;
        bool radius = one.Number("Set cp radius for particles", 0d) != 0d;
        bool density = one.Number("Set cp density for particles", 0d) != 0d;
        float perSecond = Particles.LastStep > 0f ? 1f / Particles.LastStep : 0f;
        bool turns = one.Number("Set cp orientation for particles", 0d) != 0d;

        foreach (ParticleEffect child in Children)
        {
            if ((int)ParticleSystems.Declared(child.System, "group id", 0d) != group)
            {
                continue;
            }

            for (int step = 0; step < count; step++)
            {
                Vector3 at = Particles.Position[from + step];
                Vector3 moved = at - Particles.Previous[from + step];

                child.MovePoint(first + step, at);

                if (velocity || radius || density)
                {
                    CarriedPoint was = child.CarriedBy(first + step);

                    child.Carry(first + step, new CarriedPoint(
                        velocity ? moved * perSecond : was.Velocity,
                        radius ? Particles.Radius[from + step] : was.Radius,
                        density ? Particles.Alpha[from + step] : was.Density,
                        was.Duration));
                }

                if (turns && moved != Vector3.Zero)
                {
                    Vector3 forward = Vector3.Normalize(moved);
                    (Vector3 right, Vector3 up) = ParticleControlPoint.AxesOf(forward);

                    child.TurnPoint(first + step, forward, right, up);
                }
            }
        }
    }

    /// <summary>`SetControlPointIndex` (`particles.h:1584-1592`): the point `Assign target CP` gives a new particle, here and below.</summary>
    /// <param name="number">The point.</param>
    public void SetTargetPoint(int number)
    {
        _target = number;

        foreach (ParticleEffect child in Children)
        {
            child.SetTargetPoint(number);
        }
    }

    /// <summary>`m_nTargetCP`.</summary>
    private int _target;

    /// <summary>
    /// `SetControlPointVelocity`, `Radius`, `Density` and `Duration` together (`particles.h:1706-1764`), here and in every child.
    /// </summary>
    /// <param name="number">The point.</param>
    /// <param name="what">Its fields.</param>
    public void Carry(int number, CarriedPoint what)
    {
        _carried[number] = what;

        foreach (ParticleEffect child in Children)
        {
            child.Carry(number, what);
        }
    }

    /// <summary>`Movement Match Particle Velocities`' context: which way the particles went last step, and how fast.</summary>
    private readonly Dictionary<ParticleFunction, (Vector3 Direction, float Speed)> _flocks = new(ReferenceEqualityComparer.Instance);

    /// <summary>`C_OP_VelocityMatchingForce::Operate`, which may set a point to the flock's speed and heading.</summary>
    private void MatchVelocities(ParticleFunction one)
    {
        (Vector3 direction, float speed) = ParticleFollows.Match(Particles, one, _flocks.GetValueOrDefault(one));

        _flocks[one] = (direction, speed);

        int broadcast = (int)one.Number("Control Point to Broadcast Speed and Direction To", -1d);

        if (broadcast == -1)
        {
            return;
        }

        MovePoint(broadcast, new Vector3(speed, 0f, 0f));
        SetForward(broadcast, direction);
    }

    /// <summary>`SetControlPointForwardVector`: the forward alone, whatever it leaves the other two (`particles.h:1666`).</summary>
    private void SetForward(int number, Vector3 forward)
    {
        Reach(number);
        _points[number] = _points[number] with { Forward = forward };

        foreach (ParticleEffect child in Children)
        {
            child.SetForward(number, forward);
        }
    }

    /// <summary>
    /// Whether a `Simulate` with time in it has given the effect its box. Until then it is the constructor's, inside out from 1,000,000 to
    /// −1,000,000 (`particles_new.cpp:64-65`), which `DrawModel` finds past any draw distance (`:528`), so nothing of it is drawn (B1080).
    /// </summary>
    public bool HasBounds { get; private set; }

    /// <summary>The end of `Simulate`: `RecomputeBounds`, then the points the definition reads, then the children.</summary>
    /// <remarks>
    /// The particles' places grown by the definition's box and not by their radius; with none, FLT_MAX to −FLT_MAX. From the second
    /// call on (the counter at +0x272c above 2, which the first frame starts at 1) every point read is taken in, and always every child: one still waiting too, whose box the
    /// constructor left at 0 to 0.
    /// </remarks>
    private void KeepBounds()
    {
        HasBounds = true;

        if (!_keepsBounds)
        {
            return;
        }

        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);

        for (int index = 0; index < Particles.Count; index++)
        {
            min = Vector3.Min(min, Particles.Position[index]);
            max = Vector3.Max(max, Particles.Position[index]);
        }

        if (Particles.Count > 0)
        {
            min += Stated("bounding_box_min", -10f);
            max += Stated("bounding_box_max", 10f);
        }

        for (int number = 0; _calls > 1 && number < _points.Count; number++)
        {
            if ((_reads & (1UL << number)) != 0)
            {
                min = Vector3.Min(min, _points[number].At);
                max = Vector3.Max(max, _points[number].At);
            }
        }

        foreach (ParticleEffect child in Children)
        {
            min = Vector3.Min(min, child._bounds.Min);
            max = Vector3.Max(max, child._bounds.Max);
        }

        _bounds = (min, max);

        Vector3 Stated(string named, float otherwise) =>
            System.Parameters.TryGetValue(named, out DmxValue value) && value.Type is DmxAttributeType.Vector3
                ? new Vector3(value.Vector.X, value.Vector.Y, value.Vector.Z)
                : new Vector3(otherwise);
    }

    /// <summary>Whether this definition or one above it asks for the particles' center, the one reader of <see cref="_bounds"/>.</summary>
    private bool _keepsBounds;

    /// <summary>How many times it has simulated, a bounds-only call apart: the counter at +0x272c, which starts at 1 where this starts at 0.</summary>
    private int _calls;

    private void AskForBounds()
    {
        _keepsBounds = true;

        foreach (ParticleEffect child in Children)
        {
            child.AskForBounds();
        }
    }
}
