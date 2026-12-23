using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>What an initializer may ask of the collection beside the particle and its control points (B984).</summary>
/// <param name="PreviousPoint">A control point where it stood when the last call ended — `GetControlPointAtPrevTime`.</param>
/// <param name="Parent">The parent collection's particles, or null for a collection with no parent.</param>
/// <param name="Step">`m_flDt`, the sub-step under way; 0 for `SimulateFirstFrame`'s particles.</param>
/// <param name="Cursors">Each `Position From Parent Particles`' next parent particle — its context's one word.</param>
internal sealed record BirthSources(
    Func<int, Vector3> PreviousPoint, ParticleStore? Parent, float Step, Dictionary<ParticleFunction, int> Cursors)
{
    /// <summary>A control point as it stands now, where most initializers read it where it was at the birth.</summary>
    public Func<int, ParticleControlPoint> Now { get; init; } = static _ => ParticleControlPoint.Unset;

    /// <summary>What a control point carries beside its place.</summary>
    public Func<int, CarriedPoint> Carried { get; init; } = static _ => CarriedPoint.Unset;

    /// <summary>`GetHighestControlPoint`.</summary>
    public int Highest { get; init; }

    /// <summary>Each `Position Along Path Sequential`'s place along its path.</summary>
    public Dictionary<ParticleFunction, SequentialPath> Paths { get; init; } = [];

    /// <summary>Where each tinted `Color Random` last asked for the light.</summary>
    public Dictionary<ParticleFunction, Vector3> Lit { get; init; } = [];

    /// <summary>`GetLightingAtPoint`, or null for no map.</summary>
    public Func<Vector3, Vector3>? Light { get; init; }
}

/// <summary>Initializers that place, launch and turn a new particle, each read out of `builtin_initializers.obj` (B984).</summary>
internal static class ParticleBirths
{
    /// <summary>`Velocity Random`.</summary>
    /// <remarks>
    /// `C_INIT_VelocityRandom::InitParams` puts the two speeds in order and notes whether either local speed is not zero;
    /// `InitNewParticlesScalar`:
    /// <code>
    /// v = 0
    /// if ( either local speed ):  v = one query, its SEED COUNTED TWICE, three entries: lerp( min, max ), turned by the point's axes
    /// if ( max speed &gt; 0 ):      v += one query, three entries: lerp( min, max ) on each WORLD axis
    /// PREV_XYZ −= v · m_flPreviousDt
    /// </code>
    /// Local y is LEFT: it is negated before the right axis is taken, where `Position Within Sphere Random` takes it as right. The
    /// random speed is a draw for each axis and not one along a direction, so `random_speed_min` is usually negative.
    /// </remarks>
    public static void Launch(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point, float seconds)
    {
        Vector3 localLeast = Xyz(one.Vector("speed_in_local_coordinate_system_min", default));
        Vector3 localMost = Xyz(one.Vector("speed_in_local_coordinate_system_max", default));
        (float least, float most) = Ordered((float)one.Number("random_speed_min", 0d), (float)one.Number("random_speed_max", 0d));
        Vector3 velocity = Vector3.Zero;

        if (localLeast != Vector3.Zero || localMost != Vector3.Zero)
        {
            Vector3 local = (Drawn(into, unchecked(into.Seed + into.Query())) * (localMost - localLeast)) + localLeast;

            velocity = (point.Forward * local.X) - (point.Right * local.Y) + (point.Up * local.Z);
        }

        if (most > 0f)
        {
            velocity += (Drawn(into, into.Query()) * (most - least)) + new Vector3(least);
        }

        into.Previous[index] -= velocity * seconds;
    }

    /// <summary>`Velocity Inherit from Control Point`: XYZ moved by the point's own move, times `velocity scale`.</summary>
    /// <remarks>
    /// `C_INIT_InheritVelocity`: <c>XYZ += ( cp( CREATION_TIME ) − cp( previous ) ) · scale</c>. PREV_XYZ is left, so the move is also
    /// the particle's first step, and drag scales what is left of it. It is the point's move since the last call and not a speed.
    /// </remarks>
    public static void Inherit(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point, Vector3 previous) =>
        into.Position[index] += (point.At - previous) * (float)one.Number("velocity scale", 1d);

    /// <summary>`Position Within Box Random`: the point plus a draw for each world axis, one query with its seed counted twice.</summary>
    public static void WithinBox(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point)
    {
        Vector3 least = Xyz(one.Vector("min", default));
        Vector3 most = Xyz(one.Vector("max", default));

        into.Position[index] = (Drawn(into, unchecked(into.Seed + into.Query())) * (most - least)) + least + point.At;
        into.Previous[index] = into.Position[index];
    }

    /// <summary>`Position From Parent Particles`.</summary>
    /// <remarks>
    /// `C_INIT_CreateFromParentParticles::InitNewParticlesScalar`:
    /// <code>
    /// no parent:            XYZ = PREV_XYZ = the origin
    /// a parent with none:   LIFE_DURATION = 0
    /// parent particle p:    random ? (int)( rand · count ) : the cursor, from 0 again past the last;  the cursor then follows p
    /// t = clamp( ( CREATION_TIME − ( curtime − dt ) ) / dt )          -- no dt: 1 from curtime on, else 0
    /// XYZ = lerp( p.PREV_XYZ, p.XYZ, t );   PREV_XYZ = XYZ + ( p.PREV_XYZ − XYZ ) · "Inherited Velocity Scale"
    /// </code>
    /// </remarks>
    public static void FromParent(ParticleFunction one, ParticleStore into, int index, BirthSources sources)
    {
        if (sources.Parent is not { } parent)
        {
            into.Position[index] = into.Previous[index] = Vector3.Zero;

            return;
        }

        if (parent.Count == 0)
        {
            into.Lifetime[index] = 0f;

            return;
        }

        int from = sources.Cursors.GetValueOrDefault(one);

        if (one.Number("Random Parent Particle Distribution", 0d) != 0d)
        {
            from = (int)(parent.Count * ParticleRandom.Sample(into.Seed, into.Query(), 0));
        }
        else if (from > parent.Count - 1)
        {
            from = 0;
        }

        sources.Cursors[one] = from + 1;

        float started = into.Age - sources.Step;
        float along = sources.Step > 0f
            ? Math.Clamp((into.Born[index] - started) / sources.Step, 0f, 1f)
            : Reached(into.Born[index], into.Age);
        Vector3 before = parent.Previous[from];
        Vector3 at = before + ((parent.Position[from] - before) * along);

        into.Position[index] = at;
        into.Previous[index] = at + ((before - at) * (float)one.Number("Inherited Velocity Scale", 0d));
    }

    /// <summary>`Rotation Speed Random` — `CAddGeneralRandomRotation`: added to the speed the particle has, in radians a second.</summary>
    /// <remarks>
    /// <code>speed = pow( rand, exponent ) · ( max − min ) + min + constant;   flips by a second query of a half or more: −speed</code>
    /// </remarks>
    public static void Spin(ParticleFunction one, ParticleStore into, int index)
    {
        float least = float.DegreesToRadians((float)one.Number("rotation_speed_random_min", 0d));
        float most = float.DegreesToRadians((float)one.Number("rotation_speed_random_max", 360d));
        float constant = float.DegreesToRadians((float)one.Number("rotation_speed_constant", 0d));
        float drawn = MathF.Pow(ParticleRandom.Sample(into.Seed, into.Query(), 0), (float)one.Number("rotation_speed_random_exponent", 1d));
        float speed = (drawn * (most - least)) + least + constant;

        if (one.Number("randomly_flip_direction", 1d) != 0d && 2f * ParticleRandom.Sample(into.Seed, into.Query(), 0) >= 1f)
        {
            speed = -speed;
        }

        into.RotationSpeed[index] += speed;
    }

    /// <summary>`Position Modify Warp Random` — `C_INIT_PositionWarp`: a new particle's place and its past, stretched about a point.</summary>
    /// <remarks>
    /// <code>
    /// warp = a transition time: lerp( min, max, clamp( ( CREATION_TIME − start ) / time ) ), min and max the other way round when reversed
    ///        none:              a draw for each axis in min..max, one query with its seed counted twice
    /// XYZ and PREV_XYZ, each in the point's frame, times warp
    /// </code>
    /// </remarks>
    public static void Warp(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point)
    {
        Vector3 least = one.Axes("warp min", Vector3.One);
        Vector3 most = one.Axes("warp max", Vector3.One);
        float time = (float)one.Number("warp transition time (treats min/max as start/end sizes)", 0d);
        Vector3 warp;

        if (time != 0f)
        {
            float along = Math.Clamp((into.Born[index] - (float)one.Number("warp transition start time", 0d)) / time, 0f, 1f);

            (Vector3 from, Vector3 to) = one.Number("reverse warp (0/1)", 0d) != 0d ? (most, least) : (least, most);
            warp = ((to - from) * along) + from;
        }
        else
        {
            warp = (Drawn(into, unchecked(into.Seed + into.Query())) * (most - least)) + least;
        }

        into.Position[index] = point.At + point.Turned(point.Within(into.Position[index]) * warp);
        into.Previous[index] = point.At + point.Turned(point.Within(into.Previous[index]) * warp);
    }

    /// <summary>`Random position within a curved cylinder` — `C_INIT_GeneralCylinder`: inside the tube through a run of points (B984).</summary>
    /// <remarks>
    /// <code>
    /// a segment for each point from start + 1 to the end or the highest, from the one before it; with only point 0, from it to itself
    /// weight = max( length · 1.047 · ( a² + a·b + b² ), 0.01 ) · ( density + density ),  a and b the two radii, b at least 0.1
    /// five queries: where along all the weights, the angle, the share of the radius, the share of the points' velocity, and the last's below
    /// XYZ = along the segment + ( right · cos + up · sin ) · share · radius;   PREV_XYZ = XYZ − v · m_flPreviousDt
    /// </code>
    /// *Not built*: a velocity along the path, which the one shipped system asks 0 of; its query is taken.
    /// </remarks>
    public static void WithinCylinder(ParticleFunction one, ParticleStore into, int index, BirthSources sources, float seconds)
    {
        int first = (int)one.Number("starting control point for cylinder", 0d);
        int last = Math.Min((int)one.Number("maximum end control point for cylinder", 10d), sources.Highest);
        List<(int From, int To, float Weight)> segments = [];
        float total = 0f;

        for (int number = first + 1; number >= 0 && number <= last && sources.Highest > 0; number++)
        {
            Add(number - 1, number);
        }

        if (sources.Highest == 0)
        {
            Add(0, 0);
        }

        if (segments.Count == 0)
        {
            return;
        }

        float weight = total * ParticleRandom.Sample(into.Seed, into.Query(), 0);
        int at = 0;

        while (at < segments.Count - 1 && weight >= segments[at].Weight)
        {
            weight -= segments[at++].Weight;
        }

        (int from, int to, float whole) = segments[at];
        float along = weight / whole;
        Vector3 start = sources.Now(from).At;
        Vector3 across = sources.Now(to).At - start;
        float radius = RemapScalar.Target(along, 0f, 1f, sources.Carried(from).Radius, Wide(to));
        (Vector3 right, Vector3 up) = ParticleControlPoint.AxesOf(across / MathF.Sqrt(across.LengthSquared() + 1e-10f));
        (float sine, float cosine) = MathF.SinCos(ParticleRandom.Sample(into.Seed, into.Query(), 0) * MathF.Tau);
        float share = ParticleRandom.Sample(into.Seed, into.Query(), 0) * radius;
        float carried = Lerped("min scale factor for mapping cp velocity to particle velocity", "max scale factor for mapping cp velocity to particle velocity");

        _ = into.Query();

        into.Position[index] = start + (across * along) + (((right * cosine) + (up * sine)) * share);
        into.Previous[index] = into.Position[index]
            - (Vector3.Lerp(sources.Carried(from).Velocity, sources.Carried(to).Velocity, along) * (carried * seconds));

        void Add(int from, int to)
        {
            float a = sources.Carried(from).Radius;
            float b = Wide(to);
            float length = Vector3.Distance(sources.Now(from).At, sources.Now(to).At);
            float size = MathF.Max((float)(length * 1.0471975d * (((a + b) * a) + (b * b))), 0.01f)
                * (sources.Carried(from).Density + sources.Carried(to).Density);

            segments.Add((from, to, size));
            total += size;
        }

        float Wide(int number) => MathF.Max(sources.Carried(number).Radius, 0.1f);

        float Lerped(string least, string most)
        {
            float low = (float)one.Number(least, 0d);

            return (((float)one.Number(most, 0d) - low) * ParticleRandom.Sample(into.Seed, into.Query(), 0)) + low;
        }
    }

    /// <summary>`Color Random`'s tint: how far a drawn color goes toward the light at a control point.</summary>
    /// <remarks>
    /// `C_INIT_RandomColor::InitNewParticlesScalar`, with "tint_perc" not 0:
    /// <code>
    /// the parent's kept light, when it was asked at the same point;   else, asked again once the point has moved
    ///     "tint update movement threshold" from where this function last asked, first from the origin;   else this collection's own
    /// light = clamp( light, "tint clamp min", "tint clamp max" ), min winning, as bytes;   color += ( light − color ) · tint_perc
    /// </code>
    /// </remarks>
    public static Vector3 Lit(ParticleFunction one, ParticleStore into, BirthSources sources, Vector3 color)
    {
        float share = (float)one.Number("tint_perc", 0d);

        if (share == 0f)
        {
            return color;
        }

        int point = (int)one.Number("tint control point", 0d);
        Vector3 light;

        if (sources.Parent is { } parent && parent.LitPoint == point)
        {
            light = parent.LitColor;
        }
        else
        {
            Vector3 at = sources.Now(point).At;

            if (Vector3.Distance(sources.Lit.GetValueOrDefault(one), at) >= (float)one.Number("tint update movement threshold", 32d) || into.LitPoint == -1)
            {
                Vector3 asked = sources.Light?.Invoke(at) ?? new Vector3(255f);

                into.LitColor = new Vector3(MathF.Truncate(asked.X), MathF.Truncate(asked.Y), MathF.Truncate(asked.Z));
                into.LitPoint = point;
                sources.Lit[one] = at;
            }

            light = into.LitColor;
        }

        light = Vector3.Max(Vector3.Min(light, one.Axes("tint clamp max", new Vector3(255f))), one.Axes("tint clamp min", Vector3.Zero));

        return color + ((light - color) * share);
    }

    private static float Reached(float born, float now) => born >= now ? 1f : 0f;

    /// <summary>Three entries of the table from a query on, one an axis.</summary>
    private static Vector3 Drawn(ParticleStore into, int query) => new(
        ParticleRandom.Sample(into.Seed, query, 0), ParticleRandom.Sample(into.Seed, query, 1), ParticleRandom.Sample(into.Seed, query, 2));

    private static (float Least, float Most) Ordered(float least, float most) => most < least ? (most, least) : (least, most);

    private static Vector3 Xyz(Vector4 value) => new(value.X, value.Y, value.Z);
}
