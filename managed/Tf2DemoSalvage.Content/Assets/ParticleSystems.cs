using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>One operator, initializer, emitter or renderer in a particle system.</summary>
/// <param name="Function">The class it names, such as <c>Movement Basic</c>.</param>
/// <param name="Name">Its own name in the file, which is editor text.</param>
/// <param name="Parameters">Everything it declares, by attribute name.</param>
/// <remarks>
/// **One record for all four kinds, because the file makes no structural distinction between
/// them** — they differ only by which array of the definition they appear in, and they carry the
/// same shape of parameter bag. Splitting them into four types here would invent a difference the
/// format does not have.
/// </remarks>
public sealed record ParticleFunction(
    string Function,
    string Name,
    IReadOnlyDictionary<string, DmxValue> Parameters)
{
    /// <summary>A declared number, or a default when the operator does not carry it.</summary>
    /// <param name="named">The attribute name, as the file spells it.</param>
    /// <param name="otherwise">What an absent attribute means.</param>
    /// <returns>The value.</returns>
    /// <remarks>
    /// **Absent means the DEFAULT and never zero**, which is the trap
    /// `docs/memory/sentinels-conflate-unknown-with-answer.md` names: a `.pcf` omits any parameter
    /// left at its default, so reading absence as zero silently rewrites an effect. Every caller
    /// therefore has to say what the default IS, and cannot get one for free.
    /// </remarks>
    public double Number(string named, double otherwise) =>
        Parameters.TryGetValue(named, out DmxValue value) &&
        value.Type is DmxAttributeType.Real or DmxAttributeType.Whole or DmxAttributeType.Boolean
            ? value.Number
            : otherwise;

    /// <summary>A declared vector, or a default when the operator does not carry it.</summary>
    /// <param name="named">The attribute name.</param>
    /// <param name="otherwise">What an absent attribute means.</param>
    /// <returns>The value.</returns>
    public Vector4 Vector(string named, Vector4 otherwise) =>
        Parameters.TryGetValue(named, out DmxValue value) &&
        value.Type is DmxAttributeType.Vector3 or DmxAttributeType.Vector4
            or DmxAttributeType.Colour or DmxAttributeType.Angle
            ? value.Vector
            : otherwise;

    /// <summary>A declared vector's three axes, or a default when the operator does not carry it.</summary>
    /// <param name="named">The attribute name.</param>
    /// <param name="otherwise">What an absent attribute means.</param>
    /// <returns>The value.</returns>
    internal Vector3 Axes(string named, Vector3 otherwise)
    {
        Vector4 stated = Vector(named, new Vector4(otherwise, 0f));

        return new Vector3(stated.X, stated.Y, stated.Z);
    }

    /// <summary>A control point an `InitParams` clamps to the 64 there are.</summary>
    /// <param name="named">The attribute name.</param>
    /// <param name="otherwise">What an absent attribute means.</param>
    /// <returns>The number, 0..63.</returns>
    internal int PointNumber(string named, int otherwise = 0) => Math.Clamp((int)Number(named, otherwise), 0, 63);

    /// <summary>When it runs (B971), read once: every step asks.</summary>
    public OperatorWindow Window { get; } = OperatorWindow.Of(Parameters);

    /// <summary>A declared string, or null.</summary>
    /// <param name="named">The attribute name.</param>
    /// <returns>The value, or null when absent.</returns>
    public string? Text(string named) =>
        Parameters.TryGetValue(named, out DmxValue value) ? value.Text : null;
}

/// <summary>One entry of a definition's `children`: `ParticleChildrenInfo_t` (`particles.h:2121-2127`).</summary>
/// <param name="Name">The system it names.</param>
/// <param name="Delay">`m_flDelay`, *"how much to delay this system after the parent starts"*, the element's `delay`.</param>
public readonly record struct ParticleChild(string Name, float Delay = 0f)
{
    /// <summary>A child named alone starts with its parent.</summary>
    /// <param name="name">The system it names.</param>
    public static implicit operator ParticleChild(string name) => FromString(name);

    /// <summary>A child named alone starts with its parent.</summary>
    /// <param name="name">The system it names.</param>
    /// <returns>The child, with no delay.</returns>
    public static ParticleChild FromString(string name) => new(name);
}

/// <summary>One named particle system, as a <c>.pcf</c> declares it.</summary>
/// <param name="Name">Its name, which is what the game asks for — <c>rockettrail</c>.</param>
/// <param name="Emitters">What decides when particles are born.</param>
/// <param name="Initializers">What sets a new particle's attributes.</param>
/// <param name="Operators">What changes a live particle each frame.</param>
/// <param name="Renderers">What draws them.</param>
/// <param name="Children">Systems this one spawns alongside itself, by name, each with its delay.</param>
/// <param name="Parameters">The definition's own attributes, such as the material.</param>
public sealed record ParticleSystem(
    string Name,
    IReadOnlyList<ParticleFunction> Emitters,
    IReadOnlyList<ParticleFunction> Initializers,
    IReadOnlyList<ParticleFunction> Operators,
    IReadOnlyList<ParticleFunction> Renderers,
    IReadOnlyList<ParticleChild> Children,
    IReadOnlyDictionary<string, DmxValue> Parameters)
{
    /// <summary>What holds particles in place after they move — the definition's `constraints` array.</summary>
    /// <remarks>
    /// **Read for B396, having been dropped since B373**: every shipped `.pcf` declares the array, and the medigun's
    /// beam is made of particles a path constraint holds between the gun and its patient. `Movement Basic` applies them.
    /// </remarks>
    public IReadOnlyList<ParticleFunction> Constraints { get; init; } = [];

    /// <summary>What pushes particles as they move — the definition's `forces` array, which `Movement Basic` sums (B971).</summary>
    public IReadOnlyList<ParticleFunction> Forces { get; init; } = [];
}

/// <summary>
/// The particle systems a <c>.pcf</c> declares, on top of <see cref="DmxFile"/> (B373).
/// </summary>
/// <remarks>
/// **The second of B373's three parts.** `DmxFile` reads the container; this gives the container its
/// meaning, and a simulator consumes the result. Splitting them is not ceremony: the DMX layout was
/// measured from bytes and the PCF schema is read from the ELEMENTS, so the two have different
/// evidence behind them and different ways of being wrong.
///
/// **The shape, measured on `particles/rockettrail.pcf`:** a `DmeParticleSystemDefinition` carries
/// `emitters`, `initializers`, `operators` and `renderers` as element arrays of
/// `DmeParticleOperator`, plus `children` as an array of `DmeParticleChild`. Every function element
/// names its class in `functionName` — `Movement Basic`, `Lifetime Random`,
/// `render_animated_sprites` — and carries that class's parameters beside it.
///
/// **A parameter a system leaves at its default is ABSENT from the file**, which is why
/// <see cref="ParticleFunction.Number"/> makes every caller state the default rather than handing
/// out zero.
/// </remarks>
public static class ParticleSystems
{
    /// <summary>The element type a particle system definition uses.</summary>
    private const string DefinitionType = "DmeParticleSystemDefinition";

    /// <summary>The element type every emitter, initializer, operator and renderer uses.</summary>
    private const string FunctionType = "DmeParticleOperator";

    /// <summary>The root's array of definitions, <c>"particleSystemDefinitions"</c> (<c>000e5150</c>).</summary>
    private const string DefinitionsAttribute = "particleSystemDefinitions";

    /// <summary>Reads every particle system a file declares.</summary>
    /// <param name="file">The whole <c>.pcf</c>.</param>
    /// <returns>Its systems, by name.</returns>
    /// <remarks>
    /// **Keyed by name because that is how the game asks**: `ParticleProp()->Create( "rockettrail",
    /// … )` carries a name and nothing else.
    ///
    /// **What is read is the ROOT, as `ReadParticleDefinitions` reads it** (`particles.obj` `000e5150`, disassembled):
    /// a root that is itself a `DmeParticleSystemDefinition` is the only one added; otherwise each element its
    /// `particleSystemDefinitions` array names, in ARRAY order, and nothing the array omits but their children, each added right after its
    /// parent (B1205). The root is element 0,
    /// which is what every shipped file's `untitled` element is (measured; the unserializer's choice of root is closed).
    /// **A name declared twice keeps the later in that order**, case folded: `AddParticleSystem` replaces a name it
    /// already holds (`000dcd90`; B555). Each element `AddParticleSystem` is handed is type-checked again there, so an
    /// array entry that is not a definition adds nothing.
    /// </remarks>
    public static IReadOnlyDictionary<string, ParticleSystem> Read(ReadOnlySpan<byte> file)
    {
        IReadOnlyList<DmxElement> elements = DmxFile.Read(file);

        Dictionary<string, ParticleSystem> systems = new(StringComparer.OrdinalIgnoreCase);

        if (elements.Count == 0)
        {
            return systems;
        }

        IReadOnlyList<int> added = [];

        if (Definition(elements, 0) is not null)
        {
            added = [0];
        }
        else if (elements[0].Attributes.TryGetValue(DefinitionsAttribute, out DmxValue array) && array.Elements is { } named)
        {
            added = named;
        }

        ParticleSystem?[] parsed = new ParticleSystem?[elements.Count];
        List<(ParticleChild Child, int System)>?[] declared = new List<(ParticleChild, int)>?[elements.Count];
        int adds = 0;

        foreach (int index in added)
        {
            Add(index, depth: 0);
        }

        return systems;

        // `CParticleSystemDictionary::AddParticleSystem`: it takes its name, or its place in the list by id, and then each child is added in turn. One
        // added again replaces itself, which matters where another took its name between.
        void Add(int index, int depth)
        {
            if (++adds > MostDeclarations || depth > DeepestDeclaration || Definition(elements, index) is not { } element)
            {
                return;
            }

            List<(ParticleChild Child, int System)> children = declared[index] ??= ChildrenOf(elements, element);

            systems[KeyOf(element)] = parsed[index] ??= new ParticleSystem(
                element.Name,
                Functions(elements, element, "emitters"),
                Functions(elements, element, "initializers"),
                Functions(elements, element, "operators"),
                Functions(elements, element, "renderers"),
                [.. children.Select(static child => child.Child)],
                ParticleParameterDictionary.Of(element.Attributes))
            {
                Constraints = Functions(elements, element, "constraints"),
                Forces = Functions(elements, element, "forces"),
            };

            foreach ((_, int system) in children)
            {
                Add(system, depth + 1);
            }
        }
    }

    /// <summary>
    /// How deep a child is followed, and how many declarations a file gets: the engine bounds neither, and a stranger's file may be a ring (D32).
    /// No shipped file goes deeper than 10 or declares more than 4,944.
    /// </summary>
    private const int DeepestDeclaration = 16, MostDeclarations = 1 << 16;

    /// <summary>The element at an index when it is a definition, its type in any case (`V_stricmp`).</summary>
    private static DmxElement? Definition(IReadOnlyList<DmxElement> elements, double index) =>
        index >= 0d && index < elements.Count && string.Equals(elements[(int)index].Type, DefinitionType, StringComparison.OrdinalIgnoreCase)
            ? elements[(int)index]
            : null;

    /// <summary>
    /// What a definition is found by: its name, or under `preventNameBasedLookup` its id, which no name is spelled as (`AddParticleSystem`,
    /// `ParseChildren`, `particles.obj`).
    /// </summary>
    private static string KeyOf(DmxElement definition) =>
        definition.Attributes.TryGetValue("preventNameBasedLookup", out DmxValue prevents) && prevents is { Type: DmxAttributeType.Boolean, Number: > 0d }
            ? "\n" + definition.Id
            : definition.Name;

    /// <summary>Births one particle with the defaults its DEFINITION declares.</summary>
    /// <param name="system">The definition, which carries the spawn values.</param>
    /// <param name="into">The store to add to.</param>
    /// <param name="point">Where the system is attached, and which way it faces.</param>
    /// <param name="lives">How long it lives when no initializer says otherwise, in seconds.</param>
    /// <param name="seconds">
    /// How long this step is, which an initializer that gives a particle SPEED needs: Verlet stores
    /// no velocity, so a speed is written as how far behind the particle its previous position is
    /// put. The engine's sphere and move-between initializers scale by the collection's `m_flPreviousDt`, the previous
    /// `Simulate` call's whole length (0.05 before any), which is what `ParticleEffect` passes (B494).
    /// </param>
    /// <param name="points">
    /// Every control point the effect has, by number, where an initializer reads one other than
    /// <paramref name="point"/> — a tracer's end is control point 1. Null or short means the rest are unset, and an
    /// unset point is the origin, as a collection's are before anything sets them.
    /// </param>
    /// <param name="sheet">The sheet the system's material carries — the collection's `m_Sheet` — or null for none.</param>
    /// <param name="born">
    /// Its <c>CREATION_TIME</c>, as the emitter dated it, or null for the store's present (B470). <paramref name="point"/>
    /// and <paramref name="points"/> are the control points AT that time — `GetControlPointAtTime( cp, CREATION_TIME )`,
    /// which every initializer here that reads a point's position uses — so the caller lerps them, not this.
    /// </param>
    /// <returns>Its index, or -1 when the system is already at <c>max_particles</c>.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **A system's own attributes ARE the spawn defaults, and seeding a store without them is a
    /// divergence** (B373). `rockettrail` declares `radius 10`; a store defaulting to 1 draws
    /// particles a tenth of the size and no operator corrects it, because `Radius Scale` scales
    /// what it was given. Measured on the shipped file, which is where the number came from:
    ///
    /// <code>
    /// max_particles 170   initial_particles 1   radius 10   rotation 0
    /// material effects\rocketrailsmoke.vmt
    /// </code>
    ///
    /// **`max_particles` is a REFUSAL and not a hint** — the engine sizes its collection from it, so
    /// a system at its cap emits nothing rather than growing. Returning -1 says so; silently adding
    /// would make a trail denser than the effect asks for.
    /// </remarks>
    public static int Spawn(
        ParticleSystem system,
        ParticleStore into,
        ParticleControlPoint point,
        float lives,
        float seconds,
        IReadOnlyList<ParticleControlPoint>? points = null,
        IReadOnlyList<SheetSequence>? sheet = null,
        float? born = null)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(into);

        int index = Birth(system, into, point.At, lives, born);

        if (index >= 0)
        {
            Initialize(system, into, index, 1, _ => (point, points), seconds, sheet);
        }

        return index;
    }

    /// <summary>Adds one particle with the definition's constant attributes and no initializer run yet.</summary>
    /// <returns>Its index, or -1 at <c>max_particles</c>.</returns>
    /// <remarks>
    /// `CParticleCollection::Init` (`particles.obj`) fills each attribute's constant from the definition: `radius` "5", `rotation` "0"
    /// and `rotation_speed` "0" as they stand, unconverted, `sequence_number` "0", and `color` "255 255 255 255", its alpha the particle's. **Blue is given
    /// GREEN's byte**: <c>+0x1e9</c> is stored at both <c>+0x130</c> and <c>+0x140</c>. A Valve bug, reproduced (B971).
    /// </remarks>
    internal static int Birth(ParticleSystem system, ParticleStore into, Vector3 at, float lives, float? born)
    {
        if (into.Count >= MaxParticles(system))
        {
            return -1;
        }

        int index = into.Add(at, lives, born);

        into.Resize(index, (float)Number(system, "radius", 5d));

        Vector4 color = system.Parameters.TryGetValue("color", out DmxValue stated) && stated.Type is DmxAttributeType.Colour
            ? stated.Vector
            : White;

        into.Tint[index] = new Vector3(color.X, color.Y, color.Y);
        into.Alpha[index] = color.W / 255f;
        into.Rotation[index] = (float)Number(system, "rotation", 0d);
        into.RotationSpeed[index] = (float)Number(system, "rotation_speed", 0d);
        into.Sequence[index] = (int)Number(system, "sequence_number", 0d);
        into.SecondSequence[index] = (int)Number(system, "sequence_number 1", 0d);

        return index;
    }

    /// <summary>
    /// Runs every initializer over a batch of new particles — `CParticleCollection::InitializeNewParticles` on a seeded
    /// collection (B495).
    /// </summary>
    /// <param name="system">The definition.</param>
    /// <param name="into">The store.</param>
    /// <param name="first">The batch's first index.</param>
    /// <param name="count">How many.</param>
    /// <param name="pointsOf">Each particle's control points at its creation time: point 0, and every point by number.</param>
    /// <param name="seconds">`m_flPreviousDt`, which the velocity initializers scale by (B494).</param>
    /// <param name="sheet">The material's sheet, or null.</param>
    /// <param name="modelOf">A control point as it stands now, with its entity's posed hitboxes (B538); null for none.</param>
    /// <param name="sources">What else of the collection an initializer reads (B984); null for a collection with no parent, before its first step.</param>
    /// <remarks>
    /// **Initializer by initializer, each over the whole batch.** A seeded ("scrubbable") collection runs every
    /// initializer that is not scrub-safe through `InitNewParticlesScalar( i, 1 )` for each new particle in turn
    /// (`SimulateFirstFrame` and `InitializeNewParticles`, `particles.obj`), and each scalar initializer draws from the
    /// collection's running query count, `s_pRandomFloats[ ( m_nRandomSeed + m_nRandomQueryCount++ ) &amp; 0xfff ]`
    /// (`builtin_initializers.obj`). So the ORDER of the draws is initializer-major, and a particle's numbers depend on
    /// how many draws came before it — not on its id, which the four-wide block path keys by and a seeded collection
    /// does not take. Every collection here is seeded in production, so this is the only path built.
    ///
    /// **The initializers run HERE, at birth, and never again.** That is what makes them initializers rather than
    /// operators — `Sequence Random` drawn every frame would flicker one particle between four animations.
    /// </remarks>
    internal static void Initialize(
        ParticleSystem system,
        ParticleStore into,
        int first,
        int count,
        Func<int, (ParticleControlPoint Point, IReadOnlyList<ParticleControlPoint>? Points)> pointsOf,
        float seconds,
        IReadOnlyList<SheetSequence>? sheet,
        Func<int, (ParticleControlPoint Point, IReadOnlyList<ModelHitbox> Boxes)>? modelOf = null,
        BirthSources? sources = null)
    {
        sources ??= new BirthSources(static _ => Vector3.Zero, Parent: null, Step: 0f, []);

        foreach (ParticleFunction one in ParticleInitializers.Running(system.Initializers))
        {
            for (int index = first; index < first + count; index++)
            {
                // `C_INIT_CreateOnModel` asks the control point's ENTITY, as it stands now, not the point at the
                // particle's creation time (B538).
                if (string.Equals(one.Function, PositionOnModel.Named, StringComparison.Ordinal))
                {
                    (ParticleControlPoint now, IReadOnlyList<ModelHitbox> boxes) =
                        modelOf?.Invoke((int)one.Number("control_point_number", 0d)) ?? (pointsOf(index).Point, []);

                    PositionOnModel.Place(one, into, index, now, boxes);
                    continue;
                }

                (ParticleControlPoint point, IReadOnlyList<ParticleControlPoint>? points) = pointsOf(index);

                InitializeOne(one, into, index, point, points, seconds, sheet, sources);
            }
        }

        // **`CopyInitialAttributeValues` runs after EVERY initializer** (`particles.h:1265`), so the spawn values an operator
        // scales from are the final ones. `muzzle_shotgun_flash` remaps its radius after `Radius Random`, and a copy taken
        // inside that initializer kept 32 while the particle was 8.
        for (int index = first; index < first + count; index++)
        {
            into.KeepBirth(index);
        }
    }

    /// <summary>One initializer's `InitNewParticlesScalar( index, 1 )`, each draw the next of the collection's queries (B495).</summary>
    private static void InitializeOne(
        ParticleFunction one,
        ParticleStore into,
        int index,
        ParticleControlPoint point,
        IReadOnlyList<ParticleControlPoint>? points,
        float seconds,
        IReadOnlyList<SheetSequence>? sheet,
        BirthSources sources)
    {
        int seed = into.Seed;

        switch (one.Function)
            {
                // `C_INIT_RandomSequence`: one `RandomInt`.
                case "Sequence Random":
                    into.Sequence[index] = ParticleRandom.Whole(
                        seed,
                        into.Query(),
                        0,
                        (int)one.Number("sequence_min", 0d),
                        (int)one.Number("sequence_max", 0d));

                    break;

                // `C_INIT_RandomSecondSequence`, the same on attribute 13 (B984).
                case "Sequence Two Random":
                    into.SecondSequence[index] = ParticleRandom.Whole(
                        seed, into.Query(), 0, (int)one.Number("sequence_min", 0d), (int)one.Number("sequence_max", 0d));

                    break;

                // **A DRAW and not the midpoint the earlier code took.** `rockettrail` declares
                // `lifetime_min 0.8` and `lifetime_max 1.2`, so a midpoint gave every puff in a
                // trail exactly 1.0 seconds — one plume dying all at once instead of thinning out.
                // The comment that justified the midpoint said the two bounds were equal; the file
                // says otherwise, which is `docs/memory/nothing-is-closed.md#a-valve-comment-can-be-stale` applied to
                // our own.
                // `C_INIT_RandomLifeTime`: one `RandomFloatExp` with `lifetime_random_exponent` (B495).
                case "Lifetime Random":
                    into.Lifetime[index] = DrawExp(
                        into, (float)one.Number("lifetime_min", 0d), (float)one.Number("lifetime_max", 0d), (float)one.Number("lifetime_random_exponent", 1d));

                    break;

                // **A rocket trail is ORANGE, and nothing was reading that.** `rockettrail` declares
                // `color1 = (247 194 117)` and `color2 = (251 142 0)` — firelight on smoke — and the
                // renderer was drawing every particle at full white, so the texture came through
                // untinted. `TINT_RGB` is 0..255 per channel, which is the unit the file states them
                // in.
                //
                // **ONE draw lerps the whole colour**, read in `C_INIT_RandomColor::InitNewParticlesScalar`
                // (`builtin_initializers.obj`, B495): a single `m_nRandomQueryCount++` entry multiplies all three channel
                // spans. This was carried as *interpolated* until that read. Then the tint from the light (B984).
                case "Color Random":
                    Vector4 from = one.Vector("color1", White);
                    Vector4 to = one.Vector("color2", White);

                    float along = ParticleRandom.Sample(seed, into.Query(), 0);

                    into.Tint[index] = ParticleBirths.Lit(one, into, sources, new Vector3(
                        from.X + ((to.X - from.X) * along),
                        from.Y + ((to.Y - from.Y) * along),
                        from.Z + ((to.Z - from.Z) * along)));

                    into.TintAtBirth[index] = into.Tint[index];

                    break;

                // **`ALPHA` is 0..255 in the file and 0..1 in the store.** `rockettrail` asks for
                // 96..128, which is 0.38..0.50 — and every particle was spawning at 1.0, more than
                // twice as opaque as the effect declares.
                case "Alpha Random":
                    into.Alpha[index] = DrawExp(
                        into, (float)one.Number("alpha_min", 255d), (float)one.Number("alpha_max", 255d), (float)one.Number("alpha_random_exponent", 1d)) / 255f;

                    into.AlphaAtBirth[index] = into.Alpha[index];

                    break;

                // **A radius the initializer sets, not the definition's default.** `rockettrail_burst`
                // declares `Radius Random` 1..2 while its definition's `radius` is 5, so falling
                // back to the definition made every ember two and a half to five times too big —
                // which on an additive material reads as a string of large yellow blobs down the
                // trail where the engine draws a small flame at the rocket.
                case "Radius Random":
                    into.Resize(index, DrawExp(
                        into, (float)one.Number("radius_min", 1d), (float)one.Number("radius_max", 1d), (float)one.Number("radius_random_exponent", 1d)));

                    break;

                // **A puff is born somewhere in a ball, moving**, and a trail whose particles all
                // start at one point is a line rather than a plume. `rockettrail` asks for a
                // 1.2-unit sphere, one unit per second outward, and ten units per second down the
                // control point's LOCAL Z — which is why the point carries a basis
                // (<see cref="ParticleControlPoint"/>).
                // **On the control point it names**, which is not always 0: a tracer's impact child places its sparks
                // around control point 1, the bullet's end.
                case "Position Within Sphere Random":
                    Place(one, into, index, ControlPoint(point, points, (int)one.Number(ControlPointNumber, 0d)), seconds);
                    break;

                // **`Rotation Random` is what stops a trail looking like a grid.** `rockettrail`
                // gives every puff `rotation_initial -45` plus 0..45 degrees, so no two cards line
                // up. Stored in RADIANS, because that is what the renderer's basis rotation takes
                // and the conversion belongs where the file's own unit is known.
                case "Rotation Random":
                    float initial = (float)one.Number("rotation_initial", 0d);

                    // `CGeneralRandomRotation`: one `RandomFloatExp` with `rotation_random_exponent`, plus the initial (B495).
                    into.Rotation[index] = float.DegreesToRadians(
                        DrawExp(
                            into,
                            (float)one.Number("rotation_offset_min", 0d),
                            (float)one.Number("rotation_offset_max", 360d),
                            (float)one.Number("rotation_random_exponent", 1d)) + initial);

                    break;

                // **`C_INIT_RandomTrailLength`, read out of `client.dll`** (B415) — `FUN_107be5c0`, the scalar
                // initializer, loads `length_min` (+0x2c), `length_max` (+0x30) and `length_random_exponent`
                // (+0x34), draws one table float, and hands it with the exponent to the CRT's x87 `pow`:
                //
                //     TRAIL_LENGTH = pow( r, exponent ) · ( max − min ) + min
                //
                // **The exponent IS used, and the decompiler said otherwise.** Ghidra's pseudocode showed a
                // plain lerp, because it dropped the x87 stack setup before the `pow` call; the disassembly has
                // `FLD [this+0x34]`, `FLD r`, `FXCH`, `CALL pow`. Every explosion child declares 1, so it changes
                // nothing yet — it is here because the next system might not.
                //
                // Both bounds default to "0.1" in the unpack table, the same value the collection gives a
                // particle no initializer touches (`ParticleStore.DefaultTrailLength`).
                case "Trail Length Random":
                    float shortest = (float)one.Number("length_min", ParticleStore.DefaultTrailLength);
                    float longest = (float)one.Number("length_max", ParticleStore.DefaultTrailLength);
                    into.TrailLength[index] = DrawExp(into, shortest, longest, (float)one.Number("length_random_exponent", 1d));

                    break;

                case "Position Modify Offset Random":
                    Offset(one, into, index, ControlPoint(point, points, (int)one.Number(ControlPointNumber, 0d)));
                    break;

                // **`C_INIT_SequenceLifeTime`, read out of `particles.lib`**: when "Frames Per Second" (default 30) is not
                // zero and the material carries a sheet, the life is the sequence's frame span over that rate, or 1 when
                // the span is zero. It reads `SEQUENCE_NUMBER` as it stands when it runs, so a `Sequence Random` listed
                // after it has not drawn yet.
                case "Lifetime From Sequence":
                    float rate = (float)one.Number("Frames Per Second", 30d);

                    if (rate != 0f && sheet is not null)
                    {
                        float span = SpanOf(sheet, (int)into.Sequence[index]);

                        into.Lifetime[index] = span != 0f ? span / rate : 1f;
                    }

                    break;

                case "Remap Initial Scalar":
                    RemapInitial(one, into, index);
                    break;

                // The point these three read is where it stands now; the ones after read it where it was at the birth (B984).
                case ParticleRemaps.InitialDistance:
                    ParticleRemaps.BirthDistance(one, into, index, sources.Now(one.PointNumber("control point")));
                    break;

                case ParticleRemaps.PointToTint:
                    ParticleRemaps.BirthTint(one, into, index, sources.Now((int)one.Number("input control point number", 0d)));
                    break;

                case "Random position within a curved cylinder":
                    ParticleBirths.WithinCylinder(one, into, index, sources, seconds);
                    break;

                case ParticleRemaps.PointToScalar:
                    ParticleRemaps.BirthPoint(one, into, index, ControlPoint(point, points, (int)one.Number("input control point number", 0d)));
                    break;

                case ParticleRemaps.ScalarToVector:
                    ParticleRemaps.BirthVector(one, into, index, ControlPoint(point, points, (int)one.Number(ControlPointNumber, 0d)));
                    break;

                case "Position Modify Warp Random":
                    ParticleBirths.Warp(one, into, index, ControlPoint(point, points, one.PointNumber("control point number")));
                    break;

                case SequentialPath.Named:
                    if (!sources.Paths.TryGetValue(one, out SequentialPath? path))
                    {
                        sources.Paths[one] = path = new SequentialPath(one);
                    }

                    path.Place(one, into, index, points is { Count: > 0 } ? points : [point]);
                    break;

                case "Lifetime Pre-Age Noise":
                    ParticleNoise.Age(one, into, index);
                    break;

                // `C_INIT_AssignTargetCP`: attribute 21 is `m_nTargetCP` within the bounds (`builtin_initializers.obj`, B1023).
                case ParticleFollows.AssignTarget:
                    into.Target[index] = ParticleFollows.Within(one, sources.Target);
                    break;

                // `C_INIT_ControlPointLifeTime`: the life (+0xc8) of the particle's own point, within these bounds.
                case "Lifetime From Control Point Life Time":
                    into.Lifetime[index] = sources.Carried(ParticleFollows.Within(one, into.Target[index])).Duration;
                    break;

                case "Position Along Path Random":
                    AlongPath(one, into, index, points is { Count: > 0 } ? points : [point]);
                    break;

                case "Move Particles Between 2 Control Points":
                    MoveBetween(one, into, index, ControlPoint(point, points, (int)one.Number("end control point", 1d)), seconds);
                    break;

                case "Velocity Random":
                    ParticleBirths.Launch(one, into, index, ControlPoint(point, points, (int)one.Number(ControlPointNumber, 0d)), seconds);
                    break;

                case "Velocity Noise":
                    ParticleNoise.Launch(one, into, index, ControlPoint(point, points, (int)one.Number("Control Point Number", 0d)), seconds);
                    break;

                case "Remap Noise to Scalar":
                    ParticleNoise.Remap(one, into, index);
                    break;

                case "Velocity Inherit from Control Point":
                    int inherited = Math.Clamp((int)one.Number("control point number", 0d), 0, 63);
                    ParticleBirths.Inherit(one, into, index, ControlPoint(point, points, inherited), sources.PreviousPoint(inherited));
                    break;

                case "Position Within Box Random":
                    ParticleBirths.WithinBox(one, into, index, ControlPoint(point, points, (int)one.Number("control point number", 0d)));
                    break;

                case "Position From Parent Particles":
                    ParticleBirths.FromParent(one, into, index, sources);
                    break;

                // `C_INIT_RandomYaw` is `CGeneralRandomRotation` on attribute 12: `Rotation Random`'s line, with its own names.
                case "Rotation Yaw Random":
                    into.Yaw[index] = float.DegreesToRadians(
                        DrawExp(
                            into,
                            (float)one.Number("yaw_offset_min", 0d),
                            (float)one.Number("yaw_offset_max", 360d),
                            (float)one.Number("yaw_random_exponent", 1d)) + (float)one.Number("yaw_initial", 0d));
                    break;

                // `C_INIT_RandomYawFlip`: half a turn more when the draw is below the share, which mirrors the card.
                case "Rotation Yaw Flip Random":
                    into.Yaw[index] += ParticleRandom.Sample(seed, into.Query(), 0) < (float)one.Number("Flip Percentage", 0.5d) ? MathF.PI : 0f;
                    break;

                case "Rotation Speed Random":
                    ParticleBirths.Spin(one, into, index);
                    break;

                default:
                    break;
            }
    }

    /// <summary>`RandomFloatExp( m_nRandomQueryCount++, least, most, exponent )`: one draw raised to the exponent, then lerped.</summary>
    private static float DrawExp(ParticleStore into, float least, float most, float exponent) =>
        (MathF.Pow(ParticleRandom.Sample(into.Seed, into.Query(), 0), exponent) * (most - least)) + least;

    /// <summary>`C_INIT_RemapScalar::InitNewParticlesScalar`, read out of `particles.lib` — <see cref="RemapScalar"/>'s line, at birth.</summary>
    /// <remarks>
    /// <code>
    /// if ( emitter start ≤ born &lt; emitter end, or either is −1 ) and ( not "only active within specified input range",
    ///      or inMin ≤ in ≤ inMax ):
    ///     out = the operator's clamped line;  if "output is scalar of initial random range": out ·= the current value
    /// </code>
    /// Only the attributes the store holds are read and written, as for the operator.
    /// </remarks>
    private static void RemapInitial(ParticleFunction one, ParticleStore into, int index)
    {
        int input = (int)one.Number("input field", 8d);
        int output = (int)one.Number("output field", 3d);
        float inputMinimum = (float)one.Number("input minimum", 0d);
        float inputMaximum = (float)one.Number("input maximum", 1d);
        float outputMinimum = (float)one.Number("output minimum", 0d);
        float outputMaximum = (float)one.Number("output maximum", 1d);
        float startTime = (float)one.Number("emitter lifetime start time (seconds)", -1d);
        float endTime = (float)one.Number("emitter lifetime end time (seconds)", -1d);
        bool inRangeOnly = one.Number("only active within specified input range", 0d) != 0d;
        bool scales = one.Number("output is scalar of initial random range", 0d) != 0d;

        if (RemapScalar.Written(into, output) is not { } written || RemapScalar.Read(into, input, index) is not { } value)
        {
            return;
        }

        float born = into.Born[index];

#pragma warning disable S1244 // Floating point equality — the engine's own `== -1` sentinel test on both window ends
        bool inWindow = (startTime <= born && born < endTime) || startTime == -1f || endTime == -1f;
#pragma warning restore S1244

        if (!inWindow || (inRangeOnly && (value < inputMinimum || value > inputMaximum)))
        {
            return;
        }

        if (RemapScalar.ClampsOutput(output))
        {
            outputMinimum = Math.Clamp(outputMinimum, 0f, 1f);
            outputMaximum = Math.Clamp(outputMaximum, 0f, 1f);
        }

        float mapped = RemapScalar.Target(value, inputMinimum, inputMaximum, outputMinimum, outputMaximum);

        written[index] = scales ? mapped * written[index] : mapped;
    }

    /// <summary>`m_flFrameSpan[ sequence ]`: the sequence's frames' lengths together, zero for one the sheet does not declare.</summary>
    private static float SpanOf(IReadOnlyList<SheetSequence> sheet, int sequence)
    {
        foreach (SheetSequence one in sheet)
        {
            if (one.Id == sequence)
            {
                return one.Span;
            }
        }

        return 0f;
    }

    /// <summary>Places and launches one particle — <c>Position Within Sphere Random</c>.</summary>
    /// <remarks>
    /// **The distribution is Valve's**, `RandomVectorInUnitSphere` (`mathlib_base.cpp:4203`) via
    /// <see cref="ParticleRandom.InUnitSphere"/>, cube root and all.
    ///
    /// **Velocity is expressed by moving PREV_XYZ backwards**, because Verlet stores no velocity —
    /// `MovementBasic` carries `position - previous` forward as this step's displacement, so a
    /// particle's speed at birth IS how far behind it its previous position is put. That is the
    /// only way to say "moving" in a scheme that records where things WERE
    /// (`particles.h:68`, *"prev coordinates for verlet integration"*).
    ///
    /// **Two speeds are added, and they are in different frames.** `speed_min`/`speed_max` are
    /// along the outward direction the sphere sample gave; `speed_in_local_coordinate_system` is in
    /// the control point's own basis. `rockettrail` uses `(0 0 -10)`, ten units per second down the
    /// rocket's local Z, which reads as the trail being pushed away from the projectile.
    ///
    /// **That basis is forward, RIGHT and up, read out of `client.dll`** (B415): the scalar
    /// initializer multiplies local Y by <c>m_RightVector</c> directly (<c>0x107bb325</c>). It is
    /// not the matrix <see cref="Offset"/> goes through, whose local Y is left.
    ///
    /// **`distance_min` and `distance_max` lerp by the sample's radius**, read in `C_INIT_CreateWithinSphere::
    /// InitNewParticlesScalar` (`builtin_initializers.obj`, B495): `( max − min ) · radius + min`. `distance_bias` is
    /// applied per axis to the direction. **The draws, in order:** one query for the sphere vector, one for the outward
    /// speed only when `speed_max` &gt; 0, then one per local axis. *Not built:* "randomly distribute to highest supplied
    /// Control Point", which draws first, and the retry loop against the controlling object.
    /// </remarks>
    private static void Place(
        ParticleFunction one,
        ParticleStore into,
        int index,
        ParticleControlPoint point,
        float seconds)
    {
        (Vector3 sample, float radius) = ParticleRandom.InUnitSphere(into.Seed, into.Query(), 0);

        Vector4 bias = one.Vector("distance_bias", new Vector4(1f, 1f, 1f, 0f));
        Vector4 positive = one.Vector("distance_bias_absolute_value", default);

        // `m_bDistanceBiasAbs` (B529): an axis whose entry is not 0 takes the sample's absolute value — a half sphere.
        sample = new Vector3(
            positive.X != 0f ? MathF.Abs(sample.X) : sample.X,
            positive.Y != 0f ? MathF.Abs(sample.Y) : sample.Y,
            positive.Z != 0f ? MathF.Abs(sample.Z) : sample.Z);

        Vector3 direction = new(sample.X * bias.X, sample.Y * bias.Y, sample.Z * bias.Z);

        // A sample can land on the centre, where there is no direction to speak of.
        Vector3 outward = direction.LengthSquared() > 0f
            ? Vector3.Normalize(direction)
            : Vector3.UnitZ;

        float least = (float)one.Number("distance_min", 0d);
        float most = (float)one.Number("distance_max", 0d);

        Vector3 offset = outward * (least + (radius * (most - least)));

        // **`bias in local system` turns the offset into the control point's axes, and only when there is a bias to
        // turn** (B529, `InitParams`: `m_bDistanceBias` is "not (1, 1, 1)"): `VectorTransform` through the point's
        // matrix, whose columns are forward, LEFT, up. The outward speed below keeps the unturned direction, as the
        // engine's does.
#pragma warning disable S1244 // Floating point equality — the engine's own `==` against 1.0 on each axis
        bool biased = bias.X != 1f || bias.Y != 1f || bias.Z != 1f;
#pragma warning restore S1244

        if (biased && one.Number("bias in local system", 0d) != 0d)
        {
            offset = (point.Forward * offset.X) - (point.Right * offset.Y) + (point.Up * offset.Z);
        }

        into.Position[index] = point.At + offset;

        // Read out of `client.dll` (B415, `0x107bb1f2`): no outward speed at all unless `speed_max` is above zero,
        // and the draw raised to `speed_random_exponent` before the lerp, as `Trail Length Random` does.
        float speedLeast = (float)one.Number("speed_min", 0d);
        float speedMost = (float)one.Number("speed_max", 0d);

        float speed = speedMost > 0f
            ? DrawExp(into, speedLeast, speedMost, (float)one.Number("speed_random_exponent", 1d))
            : 0f;

        Vector4 localLeast = one.Vector("speed_in_local_coordinate_system_min", default);
        Vector4 localMost = one.Vector("speed_in_local_coordinate_system_max", default);

        // **Three draws, one per axis** (B495): `RandomFloat( m_nRandomQueryCount++, … )` three times over the local speed's
        // three bounds. This port drew once for all three before that read.
        float x = ParticleRandom.Sample(into.Seed, into.Query(), 0);
        float y = ParticleRandom.Sample(into.Seed, into.Query(), 0);
        float z = ParticleRandom.Sample(into.Seed, into.Query(), 0);

        Vector3 local = new(
            ((localMost.X - localLeast.X) * x) + localLeast.X,
            ((localMost.Y - localLeast.Y) * y) + localLeast.Y,
            ((localMost.Z - localLeast.Z) * z) + localLeast.Z);

        Vector3 velocity = (outward * speed)
            + (point.Forward * local.X)
            + (point.Right * local.Y)
            + (point.Up * local.Z);

        into.Previous[index] = into.Position[index] - (velocity * seconds);
    }

    /// <summary>Displaces one new particle — <c>Position Modify Offset Random</c>.</summary>
    /// <remarks>
    /// **`C_INIT_PositionOffset`, read out of `client.dll`** (B415) — `FUN_107bc1b0`, the scalar initializer, with the
    /// members its unpack table names: `offset min` +0x2c, `offset max` +0x38, `control_point_number` +0x44,
    /// `offset in local space 0/1` +0x48, `offset proportional to radius 0/1` +0x49. Per particle:
    ///
    /// <code>
    /// if ( proportional )  min, max = min · RADIUS, max · RADIUS
    /// offset = ( max − min ) · r + min                        per axis, three table draws
    /// if ( local )         offset = VectorRotate( offset, GetControlPointTransformAtTime( cp, CREATION_TIME ) )
    /// XYZ += offset;  PREV_XYZ += offset
    /// </code>
    ///
    /// **The transform's second column is −right** (`0x107a05de` XORs <c>m_RightVector</c> with the sign mask), so
    /// local +Y is LEFT here — where <see cref="Place"/>, which multiplies by <c>m_RightVector</c> directly, has it
    /// right. Two of Valve's initializers disagree, and each is reproduced as it is.
    ///
    /// Both positions move, so the particle is displaced, not launched. The point is the one at the particle's creation
    /// time, its position lerped and its basis current, as `GetControlPointTransformAtTime` builds it (B470); before
    /// B470 it was the step's end for every particle born in the step.
    /// </remarks>
    private static void Offset(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point)
    {
        Vector4 least = one.Vector("offset min", default);
        Vector4 most = one.Vector("offset max", default);

        if (one.Number("offset proportional to radius 0/1", 0d) != 0d)
        {
            float radius = into.RadiusOf(index);

            least *= radius;
            most *= radius;
        }

        // **One query for three entries, and the seed counted TWICE** (B495): `RandomVector( m_nRandomQueryCount++, min, max )`
        // computes `nBaseId = seed + id` and hands it to `RandomFloat`, which adds the seed again — the disassembly's
        // `uVar1 = query + seed · 2`. A Valve bug, reproduced: a seed shifts this draw twice as far as any other.
        int seed = into.Seed;
        int twice = unchecked(seed + into.Query());

        Vector3 offset = new(
            ((most.X - least.X) * ParticleRandom.Sample(seed, twice, 0)) + least.X,
            ((most.Y - least.Y) * ParticleRandom.Sample(seed, twice, 1)) + least.Y,
            ((most.Z - least.Z) * ParticleRandom.Sample(seed, twice, 2)) + least.Z);

        if (one.Number("offset in local space 0/1", 0d) != 0d)
        {
            offset = (point.Forward * offset.X) - (point.Right * offset.Y) + (point.Up * offset.Z);
        }

        into.Position[index] += offset;
        into.Previous[index] += offset;
    }

    /// <summary>Sends one new particle toward another control point — <c>move particles between 2 control points</c>.</summary>
    /// <remarks>
    /// **`C_INIT_MoveBetweenPoints`, read out of `client.dll`** (B415) — `FUN_107bf510`, the scalar initializer, with
    /// the members its unpack table names: `minimum speed` +0x2c, `maximum speed` +0x30, `end spread` +0x34,
    /// `start offset` +0x38, `end control point` +0x3c (defaults "1", "1", "0", "0", "1"). Per particle:
    ///
    /// <code>
    /// end   = GetControlPointAtTime( end control point, CREATION_TIME )
    /// if ( end spread > 0 )     end += RandomVectorInUnitSphere() · end spread
    /// delta = end − XYZ;  dist = sqrtss( delta · delta )
    /// if ( start offset > 0 )   start += delta · offset / ( dist + FLT_EPSILON );  recompute delta, dist
    /// speed = ( max − min ) · r + min
    /// LIFE_DURATION = dist / ( speed + FLT_EPSILON )
    /// PREV_XYZ = XYZ − delta · ( speed / dist ) · dt
    /// </code>
    ///
    /// **The start-offset write-back is a Valve bug, reproduced for the particle it lands on**: x is stored at
    /// <c>+0</c> but y and z at <c>+4</c> and <c>+8</c> (<c>0x107bf7c6</c>, <c>0x107bf7d6</c>) — the neighbouring
    /// particles' x in the four-wide block — so this particle's own y and z never move. The neighbours' x being
    /// overwritten is NOT reproduced; this store is not four-wide. No tracer declares an offset.
    /// </remarks>
    private static void MoveBetween(
        ParticleFunction one, ParticleStore into, int index, ParticleControlPoint end, float seconds)
    {
        const float Epsilon = Tf2DemoSalvage.Core.ValveFloat.FltEpsilon;

        Vector3 target = end.At;
        float spread = (float)one.Number("end spread", 0d);

        // A query for the spread only when there is one, then one for the speed (B495).
        if (spread > 0f)
        {
            target += ParticleRandom.InUnitSphere(into.Seed, into.Query(), 0).Point * spread;
        }

        Vector3 start = into.Position[index];
        Vector3 delta = target - start;
        float distance = MathF.Sqrt(delta.LengthSquared());
        float offset = (float)one.Number("start offset", 0d);

        if (offset > 0f)
        {
            start += delta * (offset / (distance + Epsilon));
            delta = target - start;
            distance = MathF.Sqrt(delta.LengthSquared());

            into.Position[index] = new Vector3(start.X, into.Position[index].Y, into.Position[index].Z);
        }

        float least = (float)one.Number("minimum speed", 1d);
        float speed = (((float)one.Number("maximum speed", 1d) - least) * ParticleRandom.Sample(into.Seed, into.Query(), 0)) + least;

        into.Lifetime[index] = distance / (speed + Epsilon);
        into.Previous[index] = into.Position[index] - (delta * (speed / distance) * seconds);
    }

    /// <summary>Places one new particle on a path — <c>Position Along Path Random</c>.</summary>
    /// <remarks>
    /// **`C_INIT_CreateAlongPath::InitNewParticlesScalar`, read out of `particles.lib`** (B396). Its path parameters are the
    /// ones <see cref="PathConstraint.PathValues"/> reads, plus `maximum distance` (default 0):
    ///
    /// <code>
    /// start, mid, end = CalculatePathValues( CREATION_TIME );  t = rand
    /// XYZ = lerp( lerp( start, mid, t ), lerp( mid, end, t ), t ) + ( 2 · rand − 1 ) · maximum distance, per axis
    /// PREV_XYZ = XYZ when no earlier initializer wrote it
    /// </code>
    ///
    /// PREV_XYZ is always written here: an initializer listed after this one still overwrites it.
    /// </remarks>
    private static void AlongPath(
        ParticleFunction one, ParticleStore into, int index, IReadOnlyList<ParticleControlPoint> points)
    {
        int seed = into.Seed;
        (Vector3 start, Vector3 mid, Vector3 end) = PathConstraint.PathValues(one, points, seed, PathConstraint.InitialBulge);

        // **Four entries for two queries** (B495): `t` reads the first query; the jitter is a `RandomVector` on the second,
        // which reads that entry and the two after it — the second jitter entry is the third query's, and so on.
        int query = into.Query();
        int jitterQuery = into.Query();
        float t = ParticleRandom.Sample(seed, query, 0);
        float spread = (float)one.Number("maximum distance", 0d);
        Vector3 jitter = new(
            (2f * spread * ParticleRandom.Sample(seed, jitterQuery, 0)) - spread,
            (2f * spread * ParticleRandom.Sample(seed, jitterQuery, 1)) - spread,
            (2f * spread * ParticleRandom.Sample(seed, jitterQuery, 2)) - spread);

        into.Position[index] = PathConstraint.On(start, mid, end, t) + jitter;
        into.Previous[index] = into.Position[index];
    }

    /// <summary>`color` when a file states none.</summary>
    private static readonly Vector4 White = new(255f, 255f, 255f, 255f);

    /// <summary>Control point <paramref name="number"/>, or the origin when it is unset; a negative one is 0, as `InitParams` clamps it.</summary>
    private static ParticleControlPoint ControlPoint(
        ParticleControlPoint zero, IReadOnlyList<ParticleControlPoint>? points, int number)
    {
        if (number <= 0)
        {
            return zero;
        }

        return points is not null && number < points.Count
            ? points[number]
            : ParticleControlPoint.Unset;
    }

    /// <summary>The attribute an initializer names its control point by; 0 when it leaves it out.</summary>
    private const string ControlPointNumber = "control_point_number";

    /// <summary>`m_nMaxAllowedParticles`, the collection's size — what an emitter's room is measured against.</summary>
    /// <param name="system">The definition.</param>
    /// <returns>`min( max_particles, 5000 )`, with `max_particles` 1000 when undeclared.</returns>
    /// <remarks>
    /// `max_particles` unpacks at definition +0x238 with the default `"1000"` (the unpack table at `0x9e00`,
    /// `particles.obj`), and `CParticleCollection::InitStorage` stores `min( it, 5000 )` at +0x64 —
    /// `MAX_PARTICLES_IN_A_SYSTEM` (`particles.h:134`). It was unbounded when undeclared, which nothing in the engine is.
    /// </remarks>
    internal static int MaxParticles(ParticleSystem system) =>
        Math.Min((int)Number(system, "max_particles", DefaultMaxParticles), MaxParticlesInASystem);

    /// <summary>`max_particles`' unpack default, `"1000"`.</summary>
    private const int DefaultMaxParticles = 1000;

    /// <summary>`MAX_PARTICLES_IN_A_SYSTEM` on the PC, `particles.h:134`.</summary>
    private const int MaxParticlesInASystem = 5000;

    /// <summary>A number the definition itself declares, or <paramref name="otherwise"/> when it does not.</summary>
    internal static double Declared(ParticleSystem system, string named, double otherwise) => Number(system, named, otherwise);

    /// <summary>A number or a flag the definition declares, or a default when it does not.</summary>
    private static double Number(ParticleSystem system, string named, double otherwise) =>
        system.Parameters.TryGetValue(named, out DmxValue value) &&
        value.Type is DmxAttributeType.Real or DmxAttributeType.Whole or DmxAttributeType.Boolean
            ? value.Number
            : otherwise;

    /// <summary>The functions one of a definition's arrays points at.</summary>
    private static List<ParticleFunction> Functions(
        IReadOnlyList<DmxElement> elements, DmxElement definition, string array)
    {
        if (!definition.Attributes.TryGetValue(array, out DmxValue value) ||
            value.Elements is not { Count: > 0 } references)
        {
            return [];
        }

        List<ParticleFunction> functions = new(references.Count);

        foreach (int reference in references)
        {
            if (reference < 0 || reference >= elements.Count)
            {
                continue;
            }

            DmxElement element = elements[reference];

            if (element.Type != FunctionType)
            {
                continue;
            }

            functions.Add(new ParticleFunction(
                element.Attributes.TryGetValue("functionName", out DmxValue named) &&
                    named.Text is { Length: > 0 } function
                    ? ParticleFunctionNames.Registered(function)
                    : string.Empty,
                element.Name,

                // Compact, not the reader's dictionary (finding 80): one hash table per operator was most of the store.
                ParticleParameterDictionary.Of(element.Attributes)));
        }

        return functions;
    }

    /// <summary>The systems a definition spawns alongside itself.</summary>
    /// <remarks>
    /// **A child is the system its `child` attribute points at, under that one's own name** (`CParticleSystemDefinition::ParseChildren`,
    /// `particles.obj`), and one that points at no definition is none. The `DmeParticleChild`'s own name is read nowhere: it is
    /// what the child was called when it was put there, and in 1,037 of the 9,841 shipped it is another's (B1205). It is kept as a NAME, so a
    /// later file's definition of it takes its place. Its `delay` is the unpack's `"0.0"` when absent
    /// (`DmxElementUnpackInit&lt;ParticleChildrenInfo_t&gt;`, B564).
    /// </remarks>
    private static List<(ParticleChild Child, int System)> ChildrenOf(
        IReadOnlyList<DmxElement> elements, DmxElement definition)
    {
        if (!definition.Attributes.TryGetValue("children", out DmxValue value) ||
            value.Elements is not { Count: > 0 } references)
        {
            return [];
        }

        List<(ParticleChild, int)> children = new(references.Count);

        foreach (int reference in references)
        {
            if (reference >= 0 && reference < elements.Count &&
                elements[reference].Attributes.TryGetValue("child", out DmxValue points) && points.Type == DmxAttributeType.Element &&
                Definition(elements, points.Number) is { } system)
            {
                float delay = elements[reference].Attributes.TryGetValue("delay", out DmxValue declared)
                    ? (float)declared.Number
                    : 0f;

                children.Add((new ParticleChild(KeyOf(system), delay), (int)points.Number));
            }
        }

        return children;
    }
}
