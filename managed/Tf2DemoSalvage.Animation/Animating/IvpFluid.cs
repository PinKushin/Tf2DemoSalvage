using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>
/// A map's water: lifts and slows what is inside it — <c>CPhysicsFluidController</c> over IVP's buoyancy attacher, which
/// <c>CreateFluidController</c> makes (`env` slot 11, <c>FUN_180012a60</c>; B1302).
/// </summary>
/// <remarks>
/// **Read from the decompiler** (<c>vphysics.dll</c>). What it is made with, for every map: the surface property's density, the text's `damping` (0.01 from
/// `vbsp`, `ivp.cpp:1214`), and constants. The surface plane is the text's, turned over; the current is the text's too, which `vbsp` always writes as zero
/// (`ivp.cpp:370`) and which is not carried.
/// </remarks>
public sealed class IvpFluid : IIvpPhantomListener
{
    private readonly Dictionary<IvpRigidBody, IvpBuoyancyController> _controllers = [];
    private readonly Action<IvpFluid, IvpRigidBody>? _entered;

    /// <summary>A water volume's effect.</summary>
    /// <param name="density">The density of its surface property, in kg/m³.</param>
    /// <param name="damping">The text's `damping`.</param>
    /// <param name="down">Its surface's normal, into the water, in IVP's axes.</param>
    /// <param name="height">How far against that the surface stands from the world's origin, in metres.</param>
    /// <param name="gravity">The environment's gravity, IVP's axes and metres.</param>
    /// <param name="entered">`IPhysicsCollisionEvent::FluidStartTouch`, told of each core that comes in; null for nobody.</param>
    public IvpFluid(
        float density, float damping, (float X, float Y, float Z) down, float height, (float X, float Y, float Z) gravity,
        Action<IvpFluid, IvpRigidBody>? entered = null)
    {
        _entered = entered;
        Density = density;
        Damping = damping;
        Down = down;
        Height = height;
        Gravity = gravity;
        Phantom = new IvpPhantom(this);
    }

    /// <summary>Its density.</summary>
    public float Density { get; }

    /// <summary>The template's `pressure_damp_factor`.</summary>
    public float Damping { get; }

    /// <summary>Its surface's normal, into the water.</summary>
    public (float X, float Y, float Z) Down { get; }

    /// <summary>How far against that its surface stands from the world's origin.</summary>
    public float Height { get; }

    /// <summary>`CPhysicsObject::SetVolume`: how much heavier a body is than so much of its stuff — <c>FUN_18001e290</c>.</summary>
    /// <param name="mass">Its mass, in kilograms.</param>
    /// <param name="volume">Its `volume`, in cubic inches; none says nothing.</param>
    /// <param name="density">Its surface property's density.</param>
    /// <returns>The ratio by which the water's density is taken for it.</returns>
    /// <remarks>
    /// <code>
    /// volume == 0 (UCOMISS) → 1;  else  ( mass / ( 0.0254³ · max( volume, 5 ) ) ) / density
    /// </code>
    /// So a body made heavier than its stuff is lifted the more, and floats as the stuff does.
    /// </remarks>
    public static float Ratio(float mass, float volume, float density) => volume == 0f
        ? 1f
        : mass / (MetresPerInch * MetresPerInch * MetresPerInch * MathF.Max(volume, SmallestVolume)) / density;

    private const float MetresPerInch = 0.0254f;

    /// <summary>An object's `+0x78` while it sleeps.</summary>
    private const int Asleep = 8;

    /// <summary><c>DAT_1800ed2fc</c>, <c>5.0f</c>.</summary>
    private const float SmallestVolume = 5f;

    /// <summary>The gravity.</summary>
    public (float X, float Y, float Z) Gravity { get; }

    /// <summary>What knows who is inside.</summary>
    public IvpPhantom Phantom { get; }

    /// <inheritdoc/>
    public void CoreEntered(IvpRigidBody core)
    {
        ArgumentNullException.ThrowIfNull(core);

        IvpBuoyancyController controller = new(this, core);
        _controllers[core] = controller;
        IvpSimulationUnit.Register(core, controller);

        if (!_slept.Remove(core))
        {
            _entered?.Invoke(this, core);
        }
    }

    /// <summary>
    /// The phantom's <c>+0x70</c>: who fell asleep in it, of whom the game is not told again as it wakes (<c>FUN_18008ae50</c>). *Not carried*: one that is
    /// revived and is not inside is forgotten (<c>FUN_18008ad40</c>); a sleeper is woken where it lies, so it is.
    /// </summary>
    private readonly HashSet<IvpRigidBody> _slept = [];

    /// <inheritdoc/>
    public void CoreLeft(IvpRigidBody core)
    {
        ArgumentNullException.ThrowIfNull(core);

        if (_controllers.Remove(core, out IvpBuoyancyController? controller))
        {
            if (core.Objects.Exists(static one => one.MovementState == Asleep))
            {
                // One taken out of the world as it slept has no unit any more.
                _slept.RemoveWhere(static gone => gone.Unit is null);
                _slept.Add(core);
            }

            core.Controllers.Remove(controller);
            core.Unit?.RebuildEntries();
        }
    }
}

/// <summary>What a water volume does to one core — <c>IVP_Controller_Buoyancy</c>, vtable <c>1800fd778</c>, slot 4 <c>FUN_18008bce0</c> (B1302).</summary>
/// <param name="fluid">The water.</param>
/// <param name="core">The core.</param>
/// <remarks>
/// <code>
/// density = the core's buoyancy ratio · the water's (FUN_180017830);  none → nothing
///           (none, too, for one with a shadow controller or no CALLBACK_DO_FLUID_SIMULATION, which no body of the client's is: not asked here)
/// a visible surface that grew scales the held current down (+0x34 / +0x30)
/// each object:  the plane and the current in its frame;  FUN_1800ad720 over every triangle of its ledges
///     volume over 1e-10 →  −(volume · density) · step · gravity, pushed at the middle of what is under
///     the pressure and the friction on what is under, pushed at the object's origin, and their turns (FUN_18008b8c0)
/// the held current takes a tenth of a second's share of the core's own speed past it
/// </code>
/// </remarks>
public sealed class IvpBuoyancyController(IvpFluid fluid, IvpRigidBody core) : IIvpUnitController
{
    /// <summary>Slot 5's constant, <c>0x640</c>.</summary>
    public const int BuoyancyPriority = 1600;

    /// <summary><c>0x2edbe6ff</c>, <c>1e-10f</c>: what counts as nothing.</summary>
    private const float Nothing = 1e-10f;

    /// <summary>The template's `friction_damp_factor`, <c>0x3d4ccccd</c>.</summary>
    private const float FrictionFactor = 0.05f;

    /// <summary>The template's `torque_factor`, its <c>+0x10</c>, <c>0x3c23d70a</c>; the same number at <c>+0x18</c> is a ball's.</summary>
    private const float TorqueFactor = 0.01f;

    /// <summary>The template's `viscosity_input_factor`, <c>0x3dcccccd</c>; its `viscosity_factor` is zero, so the held current never fades by itself.</summary>
    private const float CurrentTaken = 0.1f;

    /// <summary><c>0.10000000149011612</c>, in <c>FUN_18008b8c0</c>.</summary>
    private const double TurnShare = 0.1f;

    /// <summary><c>+0x20</c>: the water dragged along with the core.</summary>
    private (float X, float Y, float Z) _current;

    /// <summary><c>+0x30</c>: the surface its last step had, seen along the stream.</summary>
    private float _surface;

    /// <summary><c>+0x34</c>: the one before.</summary>
    private float _surfaceBefore;

    /// <inheritdoc/>
    public int Priority => BuoyancyPriority;

    /// <inheritdoc/>
    public void Advance(IvpSimulationUnit unit, IReadOnlyList<IvpRigidBody> cores, float psiStep)
    {
        float density = core.BuoyancyRatio * fluid.Density;

        if (density is 0f)
        {
            return;
        }

        if (_surfaceBefore < _surface)
        {
            float share = _surfaceBefore / _surface;
            _current = (_current.X * share, _current.Y * share, _current.Z * share);
        }

        _surfaceBefore = _surface;
        _surface = 0f;

        (float X, float Y, float Z) stream = _current;

        foreach (IvpCollisionObject collisionObject in core.Objects)
        {
            if (collisionObject.Environment is not { } environment || collisionObject.Surface is not IvpPolygonSurfaceManager polygon)
            {
                continue;
            }

            IvpMatrix placed = collisionObject.CacheFor(environment).Matrix;
            IvpBuoyancySolver solver = new(core, placed, stream, (fluid.Down, fluid.Height), density * fluid.Damping * 0.5f, density * FrictionFactor * 0.5f);

            Take(polygon.Tree.Root, ref solver);

            if (!solver.Finish())
            {
                continue;
            }

            Lift(solver, placed, density, psiStep);
            Slow(solver, placed, psiStep);
            _surface += MathF.Abs(solver.Surface);
        }

        float taken = CurrentTaken * psiStep;
        _current = (
            ((core.Velocity.X - stream.X) * taken) + _current.X,
            ((core.Velocity.Y - stream.Y) * taken) + _current.Y,
            ((core.Velocity.Z - stream.Z) * taken) + _current.Z);
    }

    private void Lift(IvpBuoyancySolver solver, IvpMatrix placed, float density, float step)
    {
        if (!(solver.Volume > Nothing))
        {
            return;
        }

        float impulse = -(solver.Volume * density) * step;

        IvpPush.ApplyForceOffset(
            core,
            (fluid.Gravity.X * impulse, fluid.Gravity.Y * impulse, fluid.Gravity.Z * impulse),
            placed.ToWorld((solver.Middle.X, solver.Middle.Y, solver.Middle.Z)));
    }

    /// <summary>The water's grip — <c>FUN_18008b8c0</c>. *The object's own rotation in its core is not carried*: none here has one.</summary>
    private void Slow(IvpBuoyancySolver solver, IvpMatrix placed, float step)
    {
        double wide = step;
        double turning = (double)(float)(Math.Sqrt(MathF.Abs(solver.Surface)) * -TorqueFactor * TurnShare) * wide;

        (double X, double Y, double Z) push = placed.Rotate((
            (float)(solver.Push.X * wide), (float)(solver.Push.Y * wide), (float)(solver.Push.Z * wide)));

        IvpPush.ApplyForceOffset(core, ((float)push.X, (float)push.Y, (float)push.Z), placed.Translation);

        (float X, float Y, float Z) inverse = core.InverseInertia;

        core.PendingAngularVelocity = (
            ((float)(solver.PushAcross.X * turning) * inverse.X) + ((float)(solver.PushAt.X * wide) * inverse.X) + core.PendingAngularVelocity.X,
            ((float)(solver.PushAcross.Y * turning) * inverse.Y) + ((float)(solver.PushAt.Y * wide) * inverse.Y) + core.PendingAngularVelocity.Y,
            ((float)(solver.PushAcross.Z * turning) * inverse.Z) + ((float)(solver.PushAt.Z * wide) * inverse.Z) + core.PendingAngularVelocity.Z);
    }

    /// <summary>Every leaf ledge of a surface, from the last that <c>FUN_18007d260</c> lists, left before right, to the first.</summary>
    private static void Take(PhysicsLedgeTreeNode node, ref IvpBuoyancySolver solver)
    {
        if (node is { Left: { } left, Right: { } right })
        {
            Take(right, ref solver);
            Take(left, ref solver);
        }
        else if (node.Ledge is { } ledge)
        {
            solver.Add(ledge);
        }
    }
}

/// <summary>What of one object is under water and what the water does to it — <c>IVP_Buoyancy_Solver</c>, <c>FUN_1800ad720</c> (B1302).</summary>
/// <remarks>
/// All in the object's frame. A point's depth is `n·p + w`, positive under the surface. Each triangle of a ledge is whole under, cut or clear by how many of its
/// corners are over (`FUN_1800ae7e0`), and gives:
/// <list type="bullet">
/// <item>the volume of the wedge from it to the point of the surface under which the object's origin stands (`FUN_1800aeb90`, `FUN_1800ad980`);</item>
/// <item>where the water meets it, `ρ/2 · damping · v² · its shade` and `ρ/2 · 0.05 · v² · its area` along the stream (`FUN_1800adab0`).</item>
/// </list>
/// *Not carried*: a ball (`FUN_1800ae480`), of which TF2's client makes none, and pushing along the face instead (`+0x28`), which vphysics never asks for.
/// </remarks>
internal struct IvpBuoyancySolver
{
    private const float Nothing = 1e-10f;
    private const float Third = 0.33333334f;

    private readonly IvpRigidBody _core;
    private readonly IvpMatrix _placed;
    private readonly (float X, float Y, float Z) _stream;
    private readonly (float X, float Y, float Z) _down;
    private readonly float _origin;
    private readonly (float X, float Y, float Z) _apex;
    private readonly float _pressure;
    private readonly float _friction;

    /// <summary>A solver for one object at one step.</summary>
    /// <param name="core">Its core.</param>
    /// <param name="placed">Where it stands.</param>
    /// <param name="stream">The water's speed, in the world.</param>
    /// <param name="plane">The surface: its normal into the water, and how far against it that stands.</param>
    /// <param name="pressure">Half the density times the pressure's factor.</param>
    /// <param name="friction">Half the density times the friction's.</param>
    public IvpBuoyancySolver(
        IvpRigidBody core, IvpMatrix placed, (float X, float Y, float Z) stream,
        ((float X, float Y, float Z) Down, float Height) plane, float pressure, float friction)
    {
        _core = core;
        _placed = placed;
        _stream = placed.RotateInverseNarrowed(stream);

        _down = placed.RotateInverseNarrowed(plane.Down);
        _origin = (float)((plane.Down.X * placed.Translation.X) + (plane.Down.Y * placed.Translation.Y) + (plane.Down.Z * placed.Translation.Z) + plane.Height);
        _apex = (_down.X * -_origin, _down.Y * -_origin, _down.Z * -_origin);
        _pressure = pressure;
        _friction = friction;
        Middle = default;
        Push = default;
        PushAt = default;
        PushAcross = default;
        Volume = 0f;
        Surface = 0f;
    }

    /// <summary><c>+0xa0</c>: the volume under water.</summary>
    public float Volume { get; private set; }

    /// <summary><c>+0xb0</c>: its middle, once finished.</summary>
    public (float X, float Y, float Z) Middle { get; private set; }

    /// <summary><c>+0x6c</c>: the surface under water, as the stream sees it.</summary>
    public float Surface { get; private set; }

    /// <summary><c>+0x70</c>: the push of the water on it.</summary>
    public (float X, float Y, float Z) Push { get; private set; }

    /// <summary><c>+0x80</c>: that push's turn about the object's origin.</summary>
    public (float X, float Y, float Z) PushAt { get; private set; }

    /// <summary><c>+0x90</c>: the turn of the stream along each face.</summary>
    public (float X, float Y, float Z) PushAcross { get; private set; }

    /// <summary>Takes in one ledge — <c>FUN_1800ae7e0</c>.</summary>
    /// <param name="ledge">The ledge.</param>
    public void Add(PhysicsLedge ledge)
    {
        foreach ((int a, int b, int c) in ledge.Triangles)
        {
            Add(Point(ledge, a), Point(ledge, b), Point(ledge, c));
        }
    }

    /// <summary>Ends the sum — the tail of <c>FUN_1800ad720</c>.</summary>
    /// <returns>Whether anything of it is under water.</returns>
    public bool Finish()
    {
        if (Volume > Nothing)
        {
            float share = 0.25f / Volume;
            Middle = (Middle.X * share, Middle.Y * share, Middle.Z * share);
            return true;
        }

        return IvpVector.Dot(Push, Push) > Nothing;
    }

    private static (float X, float Y, float Z) Point(PhysicsLedge ledge, int index) => (ledge.Points[index].X, ledge.Points[index].Y, ledge.Points[index].Z);

    private void Add((float X, float Y, float Z) a, (float X, float Y, float Z) b, (float X, float Y, float Z) c)
    {
        float depthA = Depth(a);
        float depthB = Depth(b);
        float depthC = Depth(c);
        int over = (depthA < 0f ? 1 : 0) + (depthB < 0f ? 1 : 0) + (depthC < 0f ? 1 : 0);

        if (over == 3)
        {
            return;
        }

        // Turned so that the one corner of its kind comes first: the one over, or the one under.
        bool lone = over == 1;
        (float X, float Y, float Z) p = a, q = b, r = c;
        (float P, float Q, float R) depth = (depthA, depthB, depthC);

        if (over != 0 && (depthA < 0f) != lone)
        {
            (p, q, r, depth) = (depthB < 0f) == lone ? (b, c, a, (depthB, depthC, depthA)) : (c, a, b, (depthC, depthA, depthB));
        }

        // How far along each edge from that corner the surface lies.
        float s = depth.P / (depth.P - depth.Q);
        float t = depth.P / (depth.P - depth.R);

        Fill(over, a, b, c, p, q, r, s, t);
        Grip(over, a, b, c, p, q, r, s, t);
    }

    /// <summary>`n·p + w`, moved off the surface by a hair — so no corner is on it.</summary>
    private readonly float Depth((float X, float Y, float Z) point)
    {
        float depth = (point.X * _down.X) + (_down.Y * point.Y) + (point.Z * _down.Z) + _origin;
        return depth >= 0f ? Nothing + depth : depth - Nothing;
    }

    /// <summary>The wedge's volume and middle — <c>FUN_1800aeb90</c>.</summary>
    private void Fill(
        int over, (float X, float Y, float Z) a, (float X, float Y, float Z) b, (float X, float Y, float Z) c,
        (float X, float Y, float Z) p, (float X, float Y, float Z) q, (float X, float Y, float Z) r, float s, float t)
    {
        float volume = Wedge(a, b, c);
        float rest = (3f - s) - t;
        (float X, float Y, float Z) sum;

        switch (over)
        {
            case 0:
                sum = (b.X + a.X + c.X + _apex.X, b.Y + a.Y + c.Y + _apex.Y, b.Z + a.Z + c.Z + _apex.Z);
                break;
            case 1:
                float cut = t * s;
                volume -= volume * s * t;

                if (!(Nothing <= 1f - cut))
                {
                    Volume = 0f;
                    Middle = default;
                    return;
                }

                float whole = 1f / (1f - cut);
                sum = (
                    (((a.X + b.X + c.X) - (((p.X * rest) + (q.X * s) + (r.X * t)) * cut)) * whole) + _apex.X,
                    (((a.Y + b.Y + c.Y) - (((p.Y * rest) + (q.Y * s) + (r.Y * t)) * cut)) * whole) + _apex.Y,
                    (((a.Z + b.Z + c.Z) - (((p.Z * rest) + (q.Z * s) + (r.Z * t)) * cut)) * whole) + _apex.Z);
                break;
            default:
                volume = volume * t * s;
                sum = (
                    (p.X * rest) + (q.X * s) + (r.X * t) + _apex.X,
                    (p.Y * rest) + (q.Y * s) + (r.Y * t) + _apex.Y,
                    (p.Z * rest) + (q.Z * s) + (r.Z * t) + _apex.Z);
                break;
        }

        Volume += volume;
        Middle = ((sum.X * volume) + Middle.X, (sum.Y * volume) + Middle.Y, (sum.Z * volume) + Middle.Z);
    }

    /// <summary>The signed volume from a triangle to the apex — <c>FUN_1800ad980</c>.</summary>
    private readonly float Wedge((float X, float Y, float Z) a, (float X, float Y, float Z) b, (float X, float Y, float Z) c) =>
        ((((c.Z - a.Z) * (b.X - a.X)) - ((c.X - a.X) * (b.Z - a.Z))) * (a.Y - _apex.Y)
        + (((c.Y - a.Y) * (b.Z - a.Z)) - ((c.Z - a.Z) * (b.Y - a.Y))) * (a.X - _apex.X)
        + (((c.X - a.X) * (b.Y - a.Y)) - ((c.Y - a.Y) * (b.X - a.X))) * (a.Z - _apex.Z)) * -0.16666667f;

    /// <summary>The water's push on a triangle's part under it — <c>FUN_1800adab0</c>.</summary>
    private void Grip(
        int over, (float X, float Y, float Z) a, (float X, float Y, float Z) b, (float X, float Y, float Z) c,
        (float X, float Y, float Z) p, (float X, float Y, float Z) q, (float X, float Y, float Z) r, float s, float t)
    {
        float part = 1f;
        (float X, float Y, float Z) at = ((a.X + b.X + c.X) * Third, (a.Y + b.Y + c.Y) * Third, (a.Z + b.Z + c.Z) * Third);

        if (over == 1)
        {
            // In double here, each sum narrowed, and in float below: as the binary does.
            const double Wide = 0.3333333333333333;
            double cut = (double)t * s;
            double left = 1d - cut;

            if (left < Nothing)
            {
                return;
            }

            double whole = 1d / left;
            (double P, double Q, double R) share = (((3d - s) - t) * Wide, s * Wide, t * Wide);
            at = (Left(at.X, p.X, q.X, r.X), Left(at.Y, p.Y, q.Y, r.Y), Left(at.Z, p.Z, q.Z, r.Z));
            part = (float)left;

            float Left(float middle, float first, float second, float third) =>
                (float)((middle - (float)((float)((float)((float)(first * share.P) + (second * share.Q)) + (third * share.R)) * cut)) * whole);
        }
        else if (over == 2)
        {
            (float P, float Q, float R) share = (((3f - s) - t) * Third, s * Third, t * Third);
            at = (
                (p.X * share.P) + (q.X * share.Q) + (r.X * share.R),
                (r.Y * share.R) + (q.Y * share.Q) + (p.Y * share.P),
                (r.Z * share.R) + (q.Z * share.Q) + (p.Z * share.P));
            part = t * s;
        }

        (float X, float Y, float Z) along = (b.X - a.X, b.Y - a.Y, b.Z - a.Z);
        (float X, float Y, float Z) across = (c.X - a.X, c.Y - a.Y, c.Z - a.Z);
        (float X, float Y, float Z) normal = Cross(along, across);

        if (IvpVector.Dot(normal, normal) < Nothing)
        {
            return;
        }

        (float X, float Y, float Z) stream = Past(at);
        float squared = IvpVector.Dot(stream, stream);

        if (squared < Nothing)
        {
            stream = (0f, 1f, 0f);
            squared = 0f;
        }

        // Only a face the water runs against.
        if (!(IvpVector.Dot(stream, normal) <= Nothing))
        {
            return;
        }

        _ = IvpVector.TryScaleToUnitLength(ref stream);
        float area = (float)(IvpVector.ScaleToUnitLength(ref normal) * 0.5);
        float facing = IvpVector.Dot(normal, stream);
        float shade = -(facing * part * area);
        float strength = (shade * squared * _pressure) + (area * squared * _friction);
        (float X, float Y, float Z) push = (stream.X * strength, stream.Y * strength, stream.Z * strength);
        (float X, float Y, float Z) slide = (stream.X - (normal.X * facing), stream.Y - (normal.Y * facing), stream.Z - (normal.Z * facing));

        Surface += MathF.Abs(shade);
        PushAt = Sum(PushAt, Cross(at, push));
        PushAcross = Sum(PushAcross, Cross(slide, push));
        Push = Sum(Push, push);
    }

    /// <summary>The water's speed past a point of the object.</summary>
    private readonly (float X, float Y, float Z) Past((float X, float Y, float Z) at)
    {
        (double X, double Y, double Z) inCore = _core.CoreMatrix.ToObject(_placed.ToWorld((at.X, at.Y, at.Z)));
        (float X, float Y, float Z) arm = ((float)inCore.X, (float)inCore.Y, (float)inCore.Z);
        (float X, float Y, float Z) turning = Cross(_core.AngularVelocity, arm);
        (double X, double Y, double Z) turned = _core.CoreMatrix.Rotate((turning.X, turning.Y, turning.Z));
        (float X, float Y, float Z) own = _placed.RotateInverseNarrowed((
            (float)turned.X + _core.Velocity.X, (float)turned.Y + _core.Velocity.Y, (float)turned.Z + _core.Velocity.Z));

        return (_stream.X - own.X, _stream.Y - own.Y, _stream.Z - own.Z);
    }

    private static (float X, float Y, float Z) Cross((float X, float Y, float Z) a, (float X, float Y, float Z) b) =>
        ((a.Y * b.Z) - (a.Z * b.Y), (a.Z * b.X) - (a.X * b.Z), (a.X * b.Y) - (a.Y * b.X));

    private static (float X, float Y, float Z) Sum((float X, float Y, float Z) a, (float X, float Y, float Z) b) => (a.X + b.X, a.Y + b.Y, a.Z + b.Z);
}
