using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>
/// The client's physics environment on the ported driver — one <see cref="IvpSimulation"/> for the map and every corpse, in IVP's
/// own axes and metres (B369, D172, D173).
/// </summary>
/// <remarks>
/// **Everything Source hands in crosses once, here and in <see cref="IvpRagdoll"/>** — `CPhysicsEnvironment` and `CPhysicsObject`
/// convert on the way in and back (<see cref="IvpTransform"/>); nothing inside the driver sees an inch.
///
/// **What the client gives its environment** (`game/client/physics.cpp:163-187`): gravity and the step, nothing else, so the limits
/// are the constructor's own <see cref="IvpPerformanceSettings.Defaults"/> taken at the constructor's step, <c>1/66</c>
/// (`FUN_1800114f0`); the rest delay is the constructor's <c>env+0xc8 = 0.3f</c>. *The rest check countdown's starting value is not
/// read*; fifteen, the value it is reset to, is used.
/// </remarks>
[Core.Scene.CopiesItsDelegates]
public sealed class IvpRagdollWorld
{
    /// <summary><c>CONTENTS_SOLID</c>, what ordinary brushwork and every prop is made of — <c>public/bspflags.h:22</c>.</summary>
    public const int ContentsSolid = 0x1;

    /// <summary><c>MASK_SOLID</c> — what a RAGDOLL collides with, and the whole rule.</summary>
    /// <remarks>
    /// **A ragdoll uses `MASK_SOLID`**: `C_AI_BaseNPC::PhysicsSolidMaskForEntity` returns it for a ragdoll — *"This allows ragdolls
    /// to move through npcclip brushes"* (`game/client/c_ai_basenpc.cpp:53-62`) — and the base returns it outright
    /// (`game/shared/physics_main_shared.cpp:1107-1110`). So a corpse collides with
    /// `CONTENTS_SOLID | CONTENTS_MOVEABLE | CONTENTS_WINDOW | CONTENTS_MONSTER | CONTENTS_GRATE` (`public/bspflags.h:106`) and
    /// **not** with `CONTENTS_PLAYERCLIP`. That absence is what put three corpses under `koth_harvest_final`, whose solid 1 is
    /// playerclip alone over the whole middle of the map.
    /// </remarks>
    public const int MaskSolid = 0x1 | 0x4000 | 0x2 | 0x2000000 | 0x8;

    /// <summary>The constructor's own step, <c>env+0x108 = 1/66</c>, at which the default limits are taken.</summary>
    private const double ConstructorStep = 1d / 66d;

    /// <summary><c>env+0xc8 = 0.3f</c>, written by <c>FUN_180080d90</c>.</summary>
    private const float RestDelay = 0.3f;

    /// <summary><c>DAT_1800ec278</c>: <c>1e-4</c>, the delta a frame must exceed to simulate at all.</summary>
    private const double MinimumDelta = 1e-4d;

    /// <summary><c>DAT_1800ec280</c>: <c>0.1</c>, the delta past which a frame is cut.</summary>
    private const double MaximumDelta = 0.1d;

    /// <summary><c>DAT_1800ea968</c>: <c>0.1f</c>, what such a frame is cut to.</summary>
    private const float MaximumStep = 0.1f;

    /// <summary><c>DAT_1800ec288</c>: <c>0x3fffffac</c>, the steps the fixed-step path simulates past the last PSI.</summary>
    private const float FixedStepCount = 1.9999895f;

    private readonly IvpRandom _random = new();

    private readonly VphysicsAnomalyManager _anomalies;

    /// <summary>Gravity in IVP's axes and metres.</summary>
    private readonly (float X, float Y, float Z) _gravity;

    /// <summary>The fixed-step byte <c>+0xcf</c>, set by the constructor and cleared by the first frame of another length.</summary>
    private bool _fixedStep = true;
    private readonly Dictionary<IvpRigidBody, (IvpRagdoll Ragdoll, int Element)> _owners = [];
    private readonly Dictionary<IvpCollisionObject, int> _contents = [];

    /// <summary>Makes the environment.</summary>
    /// <param name="step">The simulation timestep — <c>SetSimulationTimestep</c>, the demo's tick interval.</param>
    /// <param name="gravity">Source gravity, in inches per second squared — <c>(0, 0, −sv_gravity)</c>.</param>
    /// <param name="surfaces">The game's surfaces, the environment's material manager.</param>
    /// <exception cref="ArgumentNullException"><paramref name="surfaces"/> is null.</exception>
    public IvpRagdollWorld(float step, Vector3 gravity, VphysicsSurfaceProps surfaces)
    {
        Surfaces = surfaces ?? throw new ArgumentNullException(nameof(surfaces));

        (float X, float Y, float Z) ivpGravity = IvpTransform.Position(gravity.X, gravity.Y, gravity.Z);
        _gravity = ivpGravity;

        // `physenv->SetCollisionSolver( &g_Collisions )` (`game/client/physics.cpp:182`). *Null until B979*, which froze the same
        // things and would have thrown on a friction system over its contact limit, where vphysics asks without checking.
        _anomalies = new VphysicsAnomalyManager(new ClientCollisionEvent(
            core => _owners.TryGetValue(core, out (IvpRagdoll Ragdoll, int Element) owner) ? owner.Ragdoll : null));

        IvpImpactEnvironment environment = new()
        {
            Step = step,
            InverseStep = 1d / step,
            Limits = IvpAnomalyLimits.FromPerformanceSettings(IvpPerformanceSettings.Defaults, ConstructorStep),
            Anomalies = _anomalies,
            GravityMagnitude = IvpVector.Length(ivpGravity),
            Materials = surfaces,
            GravityLength = MathF.Sqrt((ivpGravity.X * ivpGravity.X) + (ivpGravity.Y * ivpGravity.Y) + (ivpGravity.Z * ivpGravity.Z)),
            RestDelay = RestDelay,
            RestCheckCountdown = 15,
        };

        environment.Collided = PostCollision;
        environment.Touched = Touch;

        Simulation = new IvpSimulation(environment, ivpGravity, _random.Next)
        {
            ShouldCollide = ShouldCollide,
        };

        Simulation.Start();
    }

    /// <summary>The driver.</summary>
    public IvpSimulation Simulation { get; }

    /// <summary>The game's surfaces.</summary>
    public VphysicsSurfaceProps Surfaces { get; }

    /// <summary>Adds a static solid of the map's collide — <c>CreatePolyObjectStatic</c>.</summary>
    /// <param name="surface">The solid's compact surface.</param>
    /// <param name="origin">Where the brush model stands, in Source units.</param>
    /// <param name="material">The solid's material.</param>
    /// <returns>Its object.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IvpCollisionObject AddStatic(PhysicsLedgeTree surface, Vector3 origin, IIvpMaterial material) =>
        AddStatic(surface, origin, material, ContentsSolid);

    /// <summary>Adds a static solid made of some contents — <c>CreatePolyObjectStatic</c> then <c>SetContents</c>.</summary>
    /// <param name="surface">The solid's compact surface.</param>
    /// <param name="origin">Where the brush model stands, in Source units.</param>
    /// <param name="material">The solid's material.</param>
    /// <param name="contents">Its <c>CONTENTS_*</c> mask — <c>physics_shared.cpp:648</c>; a new object's is <c>CONTENTS_SOLID</c>.</param>
    /// <returns>Its object.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IvpCollisionObject AddStatic(PhysicsLedgeTree surface, Vector3 origin, IIvpMaterial material, int contents) =>
        AddStatic(surface, origin, Quaternion.Identity, material, contents);

    /// <summary>Adds a prop whose motion is off — <c>EnableMotion( false )</c>, which leaves it a thing others strike and nothing moves (B1037).</summary>
    /// <param name="prop">Its one body, from <see cref="RagdollBody.BuildProp"/>.</param>
    /// <param name="origin">Where it stands, in Source units.</param>
    /// <param name="angles">How.</param>
    /// <exception cref="ArgumentNullException"><paramref name="prop"/> is null.</exception>
    /// <remarks>*Interpolated:* made as a static object is; vphysics pins the object it made.</remarks>
    public void AddFixed(RagdollBody prop, Vector3 origin, Quaternion angles)
    {
        ArgumentNullException.ThrowIfNull(prop);

        RagdollElement element = prop.Elements[0];
        if (element.Surface is { } surface && Surfaces.ObjectMaterial(element.SurfaceProp) is { } material)
        {
            _fixed.Add(AddStatic(surface, origin, angles, material, ContentsSolid));
        }
    }

    /// <summary>Adds every solid static prop — <c>CStaticPropMgr::CreateVPhysicsRepresentations</c>.</summary>
    /// <param name="props">The map's static props, in lump order.</param>
    /// <param name="collide">A model's first solid and that solid's surface property, or null when it has no collide.</param>
    /// <returns>The objects made, in the order they were made.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Read from `engine.dll`** (GhidraMCP): `FUN_180203280` walks the props from the LAST down, and `FUN_180203060` makes one
    /// `CreatePolyObjectStatic(vcollide->solids[0], GetSurfaceIndex(first "solid" block's surfaceprop), origin, angles)` for a
    /// `SOLID_VPHYSICS` (6) prop — the first solid only, however many the model has. A `SOLID_VPHYSICS` prop whose model has no
    /// collide was cleared to `SOLID_NONE` at load (`FUN_180206590`). *`SOLID_BBOX` (2) — `BBoxToCollide` of the model's bounds — is
    /// not carried yet*; any other type is refused with "bogus solid type". The angles go through <c>AngleQuaternion</c>
    /// (`mathlib_base.cpp:2063`); vphysics' own conversion goes by way of a matrix, which differs in rounding only.
    /// </remarks>
    public IReadOnlyList<IvpCollisionObject> AddStaticProps(
        IReadOnlyList<BspStaticProp> props, Func<string, IvpStaticPropCollide?> collide)
    {
        ArgumentNullException.ThrowIfNull(props);
        ArgumentNullException.ThrowIfNull(collide);

        List<IvpCollisionObject> made = [];

        for (int index = props.Count - 1; index >= 0; index--)
        {
            BspStaticProp prop = props[index];

            // Stryker disable all : the condition spans two lines, so 'disable once' cannot reach
            // it (measured). A mutant that empties the guard body leaves 'found' or 'material'
            // unassigned below (CS0165), and Safe Mode then drops every mutation in this method —
            // B410.
            if (prop.Solid != SolidVphysics || collide(prop.Model) is not { } found ||
                Surfaces.ObjectMaterial(found.SurfaceProp) is not { } material)
            {
                continue;
            }

            // Stryker restore all

            IvpCollisionObject solid = AddStatic(
                found.Surface,
                new Vector3(prop.X, prop.Y, prop.Z),
                AngleQuaternion(prop.Pitch, prop.Yaw, prop.Roll),
                material,
                ContentsSolid);

            // `CreateVPhysicsRepresentations( physenv, &g_SolidSetup, NULL )` (`game/client/physics.cpp:187`): no game data, where the map has the world's.
            _nobodys.Add(solid);
            made.Add(solid);
        }

        return made;
    }

    /// <summary>Adds the displacements' virtual terrain — <c>PhysCreateVirtualTerrain</c>.</summary>
    /// <param name="displacements">Each displacement's collision tree and <c>SURF_NOPHYSICS_COLL</c> flag, by displacement index; null for an index no face names.</param>
    /// <param name="hulls">Each displacement's <c>LUMP_PHYSDISP</c> blob, by index; empty or null entries for none.</param>
    /// <returns>The objects made, in index order.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Read from published source and `engine.dll`**: the engine's loader makes a mesh per displacement unless flagged
    /// (`FUN_18016f6d0`), and the game makes each a static object at the origin with surface `default`, in index order
    /// (`physics_shared.cpp:563-582`), when the world's collide carries a `virtualterrain` block — the caller's test. A displacement with
    /// no hull blob has no root ledge, so nothing collides with it, as the engine's does. *Contents are left <c>CONTENTS_SOLID</c>*:
    /// nothing calls <c>SetContents</c> on terrain.
    /// </remarks>
    public IReadOnlyList<IvpCollisionObject> AddVirtualTerrain(
        IReadOnlyList<(DisplacementCollisionTree Tree, bool NoPhysics)?> displacements, IReadOnlyList<byte[]?> hulls)
    {
        ArgumentNullException.ThrowIfNull(displacements);
        ArgumentNullException.ThrowIfNull(hulls);

        List<IvpCollisionObject> made = [];

        // Stryker disable once : a mutant that empties the guard body leaves 'material'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Surfaces.ObjectMaterial("default") is not { } material)
        {
            return made;
        }

        for (int index = 0; index < displacements.Count; index++)
        {
            // Stryker disable once : a mutant that empties the guard body leaves 'tree'
            // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
            if (displacements[index] is not (DisplacementCollisionTree tree, false))
            {
                continue;
            }

            byte[] hull = index < hulls.Count ? hulls[index] ?? [] : [];
            IvpVirtualMeshSurfaceManager mesh = new(PhysicsVirtualMesh.Build(tree.Vertices, tree.Triangles, hull), tree);
            ((double X, double Y, double Z) at, (float X, float Y, float Z) offset) =
                IvpRagdoll.AtMassCentre(mesh.MassCenter, (0d, 0d, 0d, 1d), (0d, 0d, 0d));

            IvpRigidBody core = new(Simulation.Environment)
            {
                Immovable = true,
                Position = at,
                ObjectOffset = offset,
                Orientation = (0d, 0d, 0d, 1d),
                WorkingOrientation = (0d, 0d, 0d, 1d),
                CoreMatrix = IvpMatrix.FromRotation((0d, 0d, 0d, 1d), at),
                InverseMass = 0f,
                InverseInertia = (0f, 0f, 0f),
            };

            IvpCollisionObject collisionObject = Simulation.Collide(core, mesh, material);
            _contents[collisionObject] = ContentsSolid;
            made.Add(collisionObject);
        }

        return made;
    }

    /// <summary><c>SOLID_VPHYSICS</c>, <c>public/const.h</c>.</summary>
    private const int SolidVphysics = 6;

    /// <summary><c>AngleQuaternion( const QAngle &amp;, Quaternion &amp; )</c>, <c>mathlib_base.cpp:2063-2096</c>.</summary>
    private static Quaternion AngleQuaternion(float pitch, float yaw, float roll)
    {
        const float HalfRadians = MathF.PI / 180f * 0.5f;

        float sy = MathF.Sin(yaw * HalfRadians), cy = MathF.Cos(yaw * HalfRadians);
        float sp = MathF.Sin(pitch * HalfRadians), cp = MathF.Cos(pitch * HalfRadians);
        float sr = MathF.Sin(roll * HalfRadians), cr = MathF.Cos(roll * HalfRadians);

        float srXcp = sr * cp, crXsp = cr * sp, crXcp = cr * cp, srXsp = sr * sp;

        return new Quaternion(
            (srXcp * cy) - (crXsp * sy),
            (crXsp * cy) + (srXcp * sy),
            (crXcp * sy) - (srXsp * cy),
            (crXcp * cy) + (srXsp * sy));
    }

    /// <summary>
    /// Adds a water volume — a `fluid` block's half of <c>PhysCreateWorld_Shared</c> (`physics_shared.cpp:653-673`): `CreatePolyObjectStatic`, then
    /// `CreateFluidController` (B1302).
    /// </summary>
    /// <param name="surface">Its solid.</param>
    /// <param name="fluid">Its block.</param>
    /// <returns>Its object, or null where the game has no surfaces.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="surface"/> is null.</exception>
    /// <remarks>
    /// The plane is turned over and into IVP's axes and metres (`FUN_180017640`); its density is the surface property's. Nobody sets its contents, so they are
    /// `CONTENTS_SOLID`, and every body meets it.
    /// </remarks>
    public IvpCollisionObject? AddFluid(PhysicsLedgeTree surface, MapFluid fluid)
    {
        ArgumentNullException.ThrowIfNull(surface);

        // Stryker disable once : a mutant that empties the guard body leaves 'material'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Surfaces.ObjectMaterial(fluid.SurfaceProp) is not { } material)
        {
            return null;
        }

        (float height, _, _) = IvpTransform.Position(fluid.Plane.W, 0f, 0f);
        IvpFluid water = new(
            material.Physics.Density, fluid.Damping, (-fluid.Plane.X, fluid.Plane.Z, -fluid.Plane.Y), height, _gravity, FluidStartTouch);
        HasWater = true;

        return AddStatic(surface, Vector3.Zero, Quaternion.Identity, material, ContentsSolid, water.Phantom);
    }

    private IvpCollisionObject AddStatic(
        PhysicsLedgeTree surface, Vector3 origin, Quaternion angles, IIvpMaterial material, int contents, IvpPhantom? phantom = null)
    {
        ArgumentNullException.ThrowIfNull(surface);

        (float x, float y, float z) = IvpTransform.Position(origin.X, origin.Y, origin.Z);
        (double X, double Y, double Z, double W) rotation = IvpRagdoll.Rotation(angles);
        ((double X, double Y, double Z) at, (float X, float Y, float Z) offset) =
            IvpRagdoll.AtMassCentre((surface.MassCenter.X, surface.MassCenter.Y, surface.MassCenter.Z), rotation, (x, y, z));

        IvpRigidBody core = new(Simulation.Environment)
        {
            Immovable = true,
            Position = at,
            ObjectOffset = offset,
            Orientation = rotation,
            WorkingOrientation = rotation,
            CoreMatrix = IvpMatrix.FromRotation(rotation, at),
            InverseMass = 0f,
            InverseInertia = (0f, 0f, 0f),
        };

        IvpCollisionObject made = Simulation.Collide(core, surface, material, phantom);

        _contents[made] = contents;

        return made;
    }

    /// <summary>Adds the map's collide — <c>PhysCreateWorld_Shared</c> for the world, each brush entity's model at its origin.</summary>
    /// <param name="models">The brush models of <c>LUMP_PHYSCOLLIDE</c>.</param>
    /// <param name="origins">Each brush model's entity origin, in Source units, by model index.</param>
    /// <returns>The static objects made, in order.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **The world is solid 0, then every `solid`/`staticsolid` block but index 0** (`game/shared/physics_shared.cpp:588-667`),
    /// each with its block's contents and the surface `default`; a `fluid`'s is water (<see cref="AddFluid"/>, B1302).
    /// *Virtual terrain is not carried here.* **A brush entity's model** is every solid at the entity's origin,
    /// with the contents its text declares or `CONTENTS_SOLID` — the rule the drawn map's collision already follows, carried rather
    /// than read: *which client entities put a brush model into the client's environment is not read*.
    /// </remarks>
    public IReadOnlyList<IvpCollisionObject> AddMap(IReadOnlyList<MapPhysicsModel> models, IReadOnlyDictionary<int, Vector3> origins)
    {
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(origins);

        List<IvpCollisionObject> made = [];

        // Stryker disable once : a mutant that empties the guard body leaves 'material'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Surfaces.ObjectMaterial("default") is not { } material)
        {
            return made;
        }

        foreach (MapPhysicsModel model in models)
        {
            MapSurfaceTable table = MapSurfaceTable.Parse(model.Text);

            if (model.ModelIndex == 0)
            {
                // `materialtable` (`physics_shared.cpp:669-676`): `FUN_18002eeb0` writes `table[atoi(value)] = GetSurfaceIndex(key)`
                // for an unsigned index under 0x80 into a zeroed 128. *An empty block is not told apart from none*.
                if (table.Materials.Count > 0)
                {
                    int[] world = new int[128];

                    foreach ((int slot, string name) in table.Materials)
                    {
                        if ((uint)slot < 0x80)
                        {
                            world[slot] = Surfaces.GetSurfaceIndex(name);
                        }
                    }

                    Surfaces.SetWorldMaterialIndexTable(world);
                }

                AddSolid(made, model, 0, Vector3.Zero, material, ContentsSolid);

                foreach ((int index, int contents) in table.StaticSolids)
                {
                    if (index != 0)
                    {
                        AddSolid(made, model, index, Vector3.Zero, material, contents);
                    }
                }

                // "fluid.index > 0 && fluid.index < solidCount". *After the solids, where the text has them between*: no pair of the map's own is made.
                foreach (MapFluid fluid in table.Fluids)
                {
                    if (fluid.Index > 0 && fluid.Index < model.Surfaces.Count && model.Surfaces[fluid.Index] is { } water && AddFluid(water, fluid) is { } volume)
                    {
                        made.Add(volume);
                    }
                }

                continue;
            }

            Vector3 origin = origins.TryGetValue(model.ModelIndex, out Vector3 placed) ? placed : Vector3.Zero;
            Dictionary<int, int> declared = [];

            foreach ((int index, int contents) in table.StaticSolids)
            {
                declared[index] = contents;
            }

            for (int solid = 0; solid < model.Surfaces.Count; solid++)
            {
                AddSolid(
                    made, model, solid, origin, material,
                    declared.TryGetValue(solid, out int contents) ? contents : ContentsSolid);
            }
        }

        return made;
    }

    private void AddSolid(List<IvpCollisionObject> made, MapPhysicsModel model, int solid, Vector3 origin, IIvpMaterial material, int contents)
    {
        if (solid >= 0 && solid < model.Surfaces.Count && model.Surfaces[solid] is { } surface)
        {
            made.Add(AddStatic(surface, origin, material, contents));
        }
    }

    /// <summary>Runs the environment forward by one frame — <c>CPhysicsEnvironment::Simulate</c>, <c>FUN_180015310</c>.</summary>
    /// <param name="deltaTime">The frame's time, in seconds.</param>
    /// <remarks>
    /// **Read from the disassembly** (2026-09-16):
    /// <code>
    /// dt > 1f (COMISS/JA, a NaN goes on)  or  !((double)dt > 1e-4) (COMISD/JBE):  nothing is simulated
    /// (double)dt > 0.1 → dt = 0.1f
    /// +0xcf set and dt == (float)env+0x108 (UCOMISS/JNZ):  SimulateTo(env+0x198 + (double)((float)env+0x108 · 1.9999895f))
    /// else:  +0xcf = 0;  SimulateTo(env+0x188 + (double)dt)
    /// </code>
    /// The constructor leaves `+0xcf` set (`0x1000000` at `+0xcc`). *Not carried*: the delete list flushed either side
    /// (`FUN_1800128f0`), `FUN_180016090`, the stale-entry sweep of `+0xa8`, the friction-scrape reports after it and the
    /// `FUN_180026180`/slot `0x140` tail — none moves a body.
    /// </remarks>
    public void Simulate(float deltaTime)
    {
        if (deltaTime > 1f || !((double)deltaTime > MinimumDelta))
        {
            return;
        }

        if ((double)deltaTime > MaximumDelta)
        {
            deltaTime = MaximumStep;
        }

        IvpImpactEnvironment environment = Simulation.Environment;
        _anomalies.BeginSimulate();

#pragma warning disable S1244 // Valve's own exact comparison: UCOMISS against the step, the frame is the step or it is not.
        if (_fixedStep && deltaTime == (float)environment.Step)
#pragma warning restore S1244
        {
            Simulation.Advance(environment.RebaseBase + (double)((float)environment.Step * FixedStepCount));
        }
        else
        {
            _fixedStep = false;
            Simulation.Advance(Simulation.Now + (double)deltaTime);
        }

        ReportFriction();
    }

    /// <summary>`CPhysicsEnvironment::Simulate`'s scale from IVP's energy to the game's, `1550.0032` — one over a metre in inches, squared.</summary>
    private const float EnergyToGame = 1550.0032f;

    /// <summary>The least energy a second, in IVP's units per unit of inverse mass, that is reported at all.</summary>
    private const float QuietestFriction = 0.05f;

    /// <summary>`+0x28` on the environment's object list: when friction was last reported, as a float.</summary>
    private float _frictionReportedAt;

    /// <summary>What the last <see cref="Simulate"/> reported to `IPhysicsCollisionEvent::Friction`, in order.</summary>
    private readonly List<PhysicsFriction> _frictions = [];

    /// <summary>The friction the last <see cref="Simulate"/> reported; clears it.</summary>
    /// <returns>Each report, its energy in the game's units.</returns>
    public IReadOnlyList<PhysicsFriction> TakeFrictions()
    {
        if (_frictions.Count == 0)
        {
            return [];
        }

        PhysicsFriction[] taken = [.. _frictions];
        _frictions.Clear();
        return taken;
    }

    /// <summary>The friction reports at the end of `CPhysicsEnvironment::Simulate` (read from the disassembly, 2026-09-23).</summary>
    /// <remarks>
    /// <code>
    /// now = (float)env+0x198;  elapsed = now − list+0x28;  if !(elapsed ≥ (float)env+0x108) → nothing, the energy waits
    /// perSecond = elapsed ≠ 0 ? 1 / elapsed : 0;  list+0x28 = now
    /// each object with CALLBACK_GLOBAL_FRICTION, each friction contact whose other object has it too:
    ///   e = contact+0x7c;  if e ≠ 0:  e ·= perSecond · core+0x4c (inverse mass)
    ///                                 if e > 0.05:  Friction( object, e · 1550.0032, its surfaceprop, the other's )
    ///                                 contact+0x7c = 0
    /// </code>
    /// `+0x7c` is <see cref="IvpContactPoint.SlideExcess"/>: the slide the clamps threw away, which is energy lost to friction.
    /// *Interpolated:* only the ragdolls' own bodies report here. The binary walks every object, and a static one's zero inverse
    /// mass would clear a contact's energy unreported if it came first; TF2 plays corpse scrapes, so the bone is the reporter.
    /// </remarks>
    private void ReportFriction()
    {
        IvpImpactEnvironment environment = Simulation.Environment;
        float now = (float)environment.RebaseBase;
        float elapsed = now - _frictionReportedAt;

        if (!((float)environment.Step <= elapsed))
        {
            return;
        }

#pragma warning disable S1244 // the binary's own test: a zero interval divides by nothing.
        float perSecond = elapsed != 0f ? 1f / elapsed : 0f;
#pragma warning restore S1244
        _frictionReportedAt = now;

        foreach ((IvpRigidBody body, (IvpRagdoll Ragdoll, int Element) owner) in _owners)
        {
            if (body.FrictionInfo is not { } friction)
            {
                continue;
            }

            foreach (IvpContactPoint contact in friction.Contacts)
            {
                float excess = contact.SlideExcess;

#pragma warning disable S1244 // `FUN_1800863c0`'s result against 0.0, exactly.
                if (excess == 0f)
#pragma warning restore S1244
                {
                    continue;
                }

                float energy = excess * perSecond * body.InverseMass;

                if (energy > QuietestFriction)
                {
                    // `+0x44` on the object for its own surface; the other's is the struck ledge's material when it has one
                    // (`IvpLedgeTopology::MaterialIndex`), which the contact's record already resolved, else that object's.
                    bool first = contact.FirstObject.Core == body;
                    IIvpMaterial? own = (first ? contact.FirstObject : contact.SecondObject).Material;
                    IIvpMaterial? hit = (first ? contact.Record?.SecondMaterial : contact.Record?.FirstMaterial) ??
                        (first ? contact.SecondObject : contact.FirstObject).Material;

                    _frictions.Add(new PhysicsFriction(owner.Ragdoll, energy * EnergyToGame, SurfaceIndex(own), SurfaceIndex(hit)));
                }

                contact.SlideExcess = 0f;
            }
        }
    }

    /// <summary>Static objects with no game data, which a touch of is told to nobody.</summary>
    private readonly HashSet<IvpCollisionObject> _nobodys = [];

    /// <summary>The props of <see cref="AddFixed"/>: static, and each an entity of its own, not the map.</summary>
    private readonly HashSet<IvpCollisionObject> _fixed = [];

    /// <summary>`CCollisionEvent::m_touchEvents`: what was heard begin and end to touch since they were last taken, in order.</summary>
    private readonly List<PhysicsTouch> _touches = [];

    /// <summary>The touches heard since the last call; clears them.</summary>
    /// <returns>Each, in order.</returns>
    public IReadOnlyList<PhysicsTouch> TakeTouches()
    {
        if (_touches.Count == 0)
        {
            return [];
        }

        PhysicsTouch[] taken = [.. _touches];
        _touches.Clear();
        return taken;
    }

    /// <summary>
    /// `CPhysicsListenerCollision::event_friction_created` and `_deleted` (`vphysics.dll` `0x180016570`, `0x180016690`) into `CCollisionEvent::StartTouch`
    /// and `EndTouch` (`game/client/physics.cpp:585-647`): **every contact point, not every pair**.
    /// </summary>
    /// <remarks>
    /// <code>
    /// both objects made by the game;  either's callbacks have GLOBAL_TOUCH (4), which every object's do;
    /// neither static, or either's have GLOBAL_TOUCH_STATIC (8), which C_PhysPropClientside sets (`physpropclientside.cpp:269-271`)
    /// </code>
    /// *Only those who listen are told* (<see cref="IvpRagdoll.HearsTouch"/>): on the others a touch does nothing.
    /// </remarks>
    private void Touch(IvpContactPoint contact, bool began)
    {
        IvpRagdoll? first = OwnerOf(contact.FirstObject);
        IvpRagdoll? second = OwnerOf(contact.SecondObject);

        if (ReferenceEquals(first, second) || _nobodys.Contains(contact.FirstObject) || _nobodys.Contains(contact.SecondObject) ||
            !(first is { HearsTouch: true } || second is { HearsTouch: true }))
        {
            return;
        }

        Vector3 at = default;

        if (contact.Record is { } record)
        {
            (float x, float y, float z) = IvpTransform.SourcePosition((float)record.Position.X, (float)record.Position.Y, (float)record.Position.Z);
            at = new Vector3(x, y, z);
        }

        if (first is { HearsTouch: true })
        {
            _touches.Add(new PhysicsTouch(first, second ?? Fixed(contact.SecondObject), began, at));
        }

        if (second is { HearsTouch: true })
        {
            _touches.Add(new PhysicsTouch(second, first ?? Fixed(contact.FirstObject), began, at));
        }

        object? Fixed(IvpCollisionObject of) => _fixed.Contains(of) ? of : null;

        IvpRagdoll? OwnerOf(IvpCollisionObject of) =>
            of.Core is { } core && _owners.TryGetValue(core, out (IvpRagdoll Ragdoll, int Element) owner) ? owner.Ragdoll : null;
    }

    /// <summary>Whether it has water (<see cref="AddFluid"/>).</summary>
    public bool HasWater { get; private set; }

    /// <summary>What came into water since it was last taken, in order.</summary>
    private readonly List<PhysicsFluidTouch> _fluidTouches = [];

    /// <summary>The bodies that came into water since the last call; clears them.</summary>
    /// <returns>Each, in order.</returns>
    public IReadOnlyList<PhysicsFluidTouch> TakeFluidTouches()
    {
        if (_fluidTouches.Count == 0)
        {
            return [];
        }

        PhysicsFluidTouch[] taken = [.. _fluidTouches];
        _fluidTouches.Clear();
        return taken;
    }

    /// <summary>`CCollisionEvent::FluidStartTouch`'s two objects (`game/client/physics.cpp:941`), as they are when it is called: in the step.</summary>
    private void FluidStartTouch(IvpFluid fluid, IvpRigidBody core)
    {
        if (!_owners.TryGetValue(core, out (IvpRagdoll Ragdoll, int Element) owner))
        {
            return;
        }

        // `GetVelocity` and `GetSurfacePlane`, whose normal is the way out of the water.
        (float x, float y, float z) = IvpTransform.SourcePosition(core.Velocity.X, core.Velocity.Y, core.Velocity.Z);
        (float down, _, _) = IvpTransform.SourcePosition(fluid.Height, 0f, 0f);
        _fluidTouches.Add(new PhysicsFluidTouch(
            owner.Ragdoll, owner.Element, new Vector3(x, y, z), new Vector3(-fluid.Down.X, -fluid.Down.Z, fluid.Down.Y), down));
    }

    /// <summary>`CCollisionEvent::PostCollision`'s gate: a pair must have been apart this long, in seconds.</summary>
    private const float SoundGap = 0.1f;

    /// <summary>…and be closing this fast, in inches a second.</summary>
    private const float SoundSpeed = 70f;

    /// <summary>`ObjectSound`'s full-volume speed, 320 inches a second, squared.</summary>
    private const float FullVolumeSpeedSquared = 320f * 320f;

    /// <summary>Each `ObjectSound` the last <see cref="Simulate"/> heard, unmerged, in the order they were heard.</summary>
    private readonly List<PhysicsImpactSound> _impactSounds = [];

    /// <summary>The impacts the last <see cref="Simulate"/> heard, raw and in order, for <see cref="PhysicsImpactSoundList"/>; clears them.</summary>
    /// <returns>The impacts, each with `ObjectSound`'s volume and squared speed, before `AddImpactSound`'s bias.</returns>
    public IReadOnlyList<PhysicsImpactSound> TakeImpactSounds()
    {
        if (_impactSounds.Count == 0)
        {
            return [];
        }

        PhysicsImpactSound[] taken = [.. _impactSounds];
        _impactSounds.Clear();
        return taken;
    }

    /// <summary>`CCollisionEvent::PostCollision` (`game/client/physics.cpp:513`): a fast enough impact sounds on both objects.</summary>
    private void PostCollision(IvpCollisionEvent collision)
    {
        if (!(collision.DeltaCollisionTime > SoundGap && collision.CollisionSpeed > SoundSpeed))
        {
            return;
        }

        ObjectSound(collision.FirstObject, collision.FirstMaterial, collision.SecondMaterial, collision.CollisionSpeed);
        ObjectSound(collision.SecondObject, collision.SecondMaterial, collision.FirstMaterial, collision.CollisionSpeed);
    }

    /// <summary>`CCollisionEvent::ObjectSound` (`physics.cpp:488`) into `physicssound::AddImpactSound` (`vphysics_sound.h:82`).</summary>
    private void ObjectSound(IvpCollisionObject? subject, IIvpMaterial? material, IIvpMaterial? hit, float collisionSpeed)
    {
        // `!pObject || pObject->IsStatic()`, then `pGameData`: only a corpse's parts carry game data here.
        if (subject?.Core is not { Immovable: false } core || !_owners.ContainsKey(core))
        {
            return;
        }

        float speed = collisionSpeed * collisionSpeed;
        int surfaceProps = SurfaceIndex(material);

        if (surfaceProps < 0)
        {
            return;
        }

        float volume = MathF.Min(speed * (1f / FullVolumeSpeedSquared), 1f);

        // **Raised raw, in order, and merged by whoever ends the FRAME** — `AddImpactSound`'s list lives across every tick one
        // client frame simulates, so merging per tick here played two to three times TF2's count on f12 (2026-09-23).
        _impactSounds.Add(new PhysicsImpactSound(surfaceProps, SurfaceIndex(hit), volume, speed, SourcePositionOf(core)));
    }

    private int SurfaceIndex(IIvpMaterial? material) =>
        material is VphysicsSurface surface ? Surfaces.GetSurfaceIndex(surface.Name) : -1;

    /// <summary>`IPhysicsObject::GetPosition`: where an object's origin stands now, in Source units.</summary>
    internal Vector3 SourcePositionOf(IvpRigidBody body)
    {
        ((double X, double Y, double Z) position, (double X, double Y, double Z, double W) rotation) = body.TransformAt(Simulation.Now);
        (double X, double Y, double Z) origin = IvpMatrix.FromRotation(rotation, position).ToWorld(body.ObjectOffset);
        (float x, float y, float z) = IvpTransform.SourcePosition((float)origin.X, (float)origin.Y, (float)origin.Z);

        return new Vector3(x, y, z);
    }

    /// <summary>Files a core as one ragdoll's element, for the rules — the object's game data and game index.</summary>
    internal void Own(IvpRigidBody core, IvpRagdoll ragdoll, int element) =>
        _owners[core] = (ragdoll, element);

    /// <summary>The game's rules for a pair — <c>CCollisionEvent::ShouldCollide</c>, <c>game/client/physics.cpp:200-258</c>.</summary>
    /// <remarks>
    /// **In the engine's order, for what this world holds**: one corpse's own parts answer its <c>collisionrules</c>; two corpses'
    /// parts never collide, <c>cl_ragdoll_collide</c> being <c>"0"</c>; a static solid collides with a corpse only if its contents
    /// meet the corpse's <c>MASK_SOLID</c> (a corpse's own objects are <c>CONTENTS_SOLID</c>, inside the world's mask). **The game
    /// rules pass every corpse against the world, so they need no test here.** The world's objects are <c>COLLISION_GROUP_NONE</c>,
    /// which sorts first. With NONE as <c>collisionGroup0</c>, none of <c>CGameRules::ShouldCollide</c>'s refusals can fire
    /// (<c>gamerules.cpp:703-744</c>: debris refuses only as group 0, and interactive only against a group other than NONE), and
    /// neither can <c>CTFGameRules::ShouldCollide</c>'s (<c>tf_gamerules.cpp:18000</c>: every refusal names a group 0 other than
    /// NONE, or a respawn room as group 1).
    /// </remarks>
    private bool ShouldCollide(IvpCollisionObject first, IvpCollisionObject second)
    {
        (IvpRagdoll Ragdoll, int Element)? a =
            first.Core is { } firstCore && _owners.TryGetValue(firstCore, out (IvpRagdoll, int) aOwner) ? aOwner : null;
        (IvpRagdoll Ragdoll, int Element)? b =
            second.Core is { } secondCore && _owners.TryGetValue(secondCore, out (IvpRagdoll, int) bOwner) ? bOwner : null;
        bool firstPart = a is not null;

        if (a is { } mine && b is { } theirs)
        {
            if (ReferenceEquals(mine.Ragdoll, theirs.Ragdoll))
            {
                return mine.Ragdoll.Body.ShouldCollide(mine.Element, theirs.Element);
            }

            // "let debris and multiplayer objects collide" (`gamerules.cpp:692-696`), and nothing below refuses `COLLISION_GROUP_PUSHAWAY`, its own
            // kind included; one is no part of a ragdoll (B1037).
            if (mine.Ragdoll.IsPushaway || theirs.Ragdoll.IsPushaway)
            {
                return true;
            }

            // **The game rules by collision group, then `cl_ragdoll_collide`** (B409): debris against debris never collides
            // (`gamerules.cpp:713-717`); a gib against a corpse — `COLLISION_GROUP_NONE` — does, and `cl_ragdoll_collide` (`"0"`)
            // stops only a pair whose BOTH objects are part of a ragdoll (`physics.cpp:241`).
            return mine.Ragdoll.IsDebris != theirs.Ragdoll.IsDebris;
        }

        IvpCollisionObject other = firstPart ? second : first;
        int contents = _contents.TryGetValue(other, out int declared) ? declared : ContentsSolid;

        return (contents & MaskSolid) != 0;
    }
}

/// <summary>`physicssound::soundlist_t` — one client frame's impact sounds, merged as they arrive (`vphysics_sound.h:82`).</summary>
public static class PhysicsImpactSoundList
{
    /// <summary>`AddImpactSound`'s heuristic: past this many sounds in one frame, every impact merges.</summary>
    private const int MergeEverythingPast = 4;

    /// <summary>`physicssound::AddImpactSound`: merges an impact into the frame's list, or appends it.</summary>
    /// <param name="list">The frame's list.</param>
    /// <param name="impact">One `ObjectSound`, its speed squared and unbiased.</param>
    /// <remarks>
    /// Searched from the back; a same-surface entry, or any once more than four are listed, takes it. **Louder than the entry's
    /// running volume** moves the entry to this impact's place and hit surface. `PlayImpactSounds` then walks the list from the back.
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> is null.</exception>
    public static void Add(IList<PhysicsImpactSound> list, PhysicsImpactSound impact)
    {
        ArgumentNullException.ThrowIfNull(list);

        float impactSpeed = impact.ImpactSpeed + 1e-4f;

        for (int index = list.Count - 1; index >= 0; index--)
        {
            PhysicsImpactSound sound = list[index];

            if (impact.SurfaceProps == sound.SurfaceProps || list.Count > MergeEverythingPast)
            {
                if (impact.Volume > sound.Volume)
                {
                    sound = sound with { Origin = impact.Origin, SurfacePropsHit = impact.SurfacePropsHit };
                }

                list[index] = sound with { Volume = sound.Volume + impact.Volume, ImpactSpeed = MathF.Max(impactSpeed, sound.ImpactSpeed) };
                return;
            }
        }

        list.Add(impact with { ImpactSpeed = impactSpeed });
    }
}

/// <summary>One `IPhysicsCollisionEvent::Friction` call: a ragdoll's part sliding on something.</summary>
/// <param name="Ragdoll">Whose part it was — the game data the client reaches the entity through.</param>
/// <param name="Energy">The energy lost to friction a second, in the game's units.</param>
/// <param name="SurfaceProps">The sliding part's surface property.</param>
/// <param name="SurfacePropsHit">What it slides on.</param>
public readonly record struct PhysicsFriction(IvpRagdoll Ragdoll, float Energy, int SurfaceProps, int SurfacePropsHit);

/// <summary>A contact point of a body begun or ended (`touchevent_t`, `game/client/physics.cpp`).</summary>
/// <param name="Ragdoll">The body that hears it.</param>
/// <param name="Other">Which other: an <see cref="IvpRagdoll"/>, a fixed prop's own object, or null for the map.</param>
/// <param name="Began">`TOUCH_START`, or `TOUCH_END`.</param>
/// <param name="At">`GetContactPoint`, in Source units.</param>
public readonly record struct PhysicsTouch(IvpRagdoll Ragdoll, object? Other, bool Began, Vector3 At);

/// <summary>A body that came into water (`FluidStartTouch`, `game/client/physics.cpp:941`; B1074).</summary>
/// <param name="Ragdoll">Whose.</param>
/// <param name="Element">Which of its bodies.</param>
/// <param name="Velocity">`IPhysicsObject::GetVelocity`, inches a second.</param>
/// <param name="Normal">`GetSurfacePlane`'s normal, out of the water.</param>
/// <param name="Distance">And how far along that the surface stands, in inches.</param>
public readonly record struct PhysicsFluidTouch(IvpRagdoll Ragdoll, int Element, Vector3 Velocity, Vector3 Normal, float Distance);

/// <summary>One of a frame's physics impact sounds — `physicssound::impactsound_t` — or one raw `ObjectSound` before merging.</summary>
/// <param name="SurfaceProps">The sounding object's surface, whose `impacthard`/`impactsoft` plays.</param>
/// <param name="SurfacePropsHit">What it struck, whose hardness picks between them.</param>
/// <param name="Volume">The summed volume, clamped to one when played.</param>
/// <param name="ImpactSpeed">The largest speed, which is SQUARED — `ObjectSound` passes `speed²` on as `impactSpeed`.</param>
/// <param name="Origin">Where the loudest impact's object stood, in Source units.</param>
public readonly record struct PhysicsImpactSound(int SurfaceProps, int SurfacePropsHit, float Volume, float ImpactSpeed, Vector3 Origin);

/// <summary>What a static prop's model gives <c>CreatePolyObjectStatic</c>: its first solid and that solid's surface property.</summary>
/// <param name="Surface">The first solid's compact surface.</param>
/// <param name="SurfaceProp">The first <c>solid</c> block's <c>surfaceprop</c>; null reads as unnamed, which falls to <c>default</c>.</param>
public sealed record IvpStaticPropCollide(PhysicsLedgeTree Surface, string? SurfaceProp);

/// <summary>A model's ragdoll on the ported driver, in IVP space — <c>RagdollCreate</c> through <c>CPhysicsObject</c> (B369, D172).</summary>
/// <remarks>
/// **Each element is made the way vphysics makes an object from the `.phy`'s own numbers**: the core at the surface's mass centre
/// (<c>FUN_180073df0</c>), its inertia from the surface's per-kilogram inertia and the solid's parameters (<see cref="IvpObjectTemplate"/>),
/// the object at minus the mass centre inside it, the collision object over the solid's own compact surface — all in the file's IVP
/// axes and metres, untouched. Only the starting pose, the killing force and the pose read back cross the boundary.
///
/// **Joints go through the engine's own remap** — each Source limit into its IVP slot, radians, axis 2 negated
/// (<see cref="RagdollJointLimits"/>) — and the attached frame is conjugated by the axis change, `P·A·Pᵀ`, so its columns are the
/// IVP slots' axes; the reference frame is the identity in either space.
/// </remarks>
[Core.Scene.CopiesItsDelegates]
public sealed class IvpRagdoll
{
    /// <summary><c>DAT_1800fcf98</c>: a mass centre nearer the origin than this, squared in metres, leaves the object at the core.</summary>
    private const float NegligibleSquared = 1e-16f;

    /// <summary><c>RAGDOLL_SLEEP_TOLERANCE</c>, <c>game/client/ragdoll.cpp:265</c>, in inches.</summary>
    private const double SleepTolerance = 1.0;

    /// <summary><c>ragdoll_sleepaftertime</c>'s default.</summary>
    private const float SleepAfterTime = 5f;

    private readonly IvpRagdollWorld _world;
    private readonly IvpRigidBody[] _bodies;
    private (double X, double Y, double Z) _origin;

    private IvpRagdoll(IvpRagdollWorld world, RagdollBody body, IvpRigidBody[] bodies)
    {
        _world = world;
        Body = body;
        _bodies = bodies;
    }

    /// <summary>The ragdoll's bodies and joints, as the <c>.phy</c> declares them.</summary>
    public RagdollBody Body { get; }

    /// <summary>The cores, one per element — for instruments.</summary>
    internal IReadOnlyList<IvpRigidBody> Bodies => _bodies;

    /// <summary>The world the corpse is in — for instruments.</summary>
    internal IvpRagdollWorld World => _world;

    /// <summary>This ragdoll's joints, wired into the world — for instruments; empty when the file names none.</summary>
    internal IvpConstraintGroup? Joints { get; private set; }

    /// <summary>Takes this ragdoll out of the world — <c>CRagdoll::ClearRagdoll</c>'s own order (B316, D172).</summary>
    /// <remarks>
    /// **Constraints first, then objects, and the order is not cosmetic.** `CPhysicsEnvironment::DestroyConstraint`
    /// (`0x180012fe0`) reaches each endpoint through pointers the constraint still holds and calls the object's vtable
    /// `+0xc0` — which is <c>Wake</c> (`docs/findings/51`, *Destroying a constraint wakes both bodies it joined*). Run the
    /// other way round, that notify would be reaching objects already torn down, and the limbs would never be woken to resume
    /// simulating on their own.
    ///
    /// Calling it twice is harmless: the joints are dropped on the first pass and the bodies are already gone from the
    /// simulation's units.
    /// </remarks>
    public void Destroy()
    {
        if (Joints is { } joints)
        {
            _world.Simulation.RemoveConstraints(joints);
            Joints = null;
        }

        foreach (IvpRigidBody body in _bodies)
        {
            _world.Simulation.Remove(body);
        }
    }

    /// <summary>Whether the game has forced it to sleep.</summary>
    /// <remarks>Only the game's forced settle (<see cref="CheckSettle(double)"/>); IVP's own rest freeze is <see cref="AllAsleep"/>.</remarks>
    public bool Asleep { get; private set; }

    /// <summary>
    /// <c>RagdollIsAsleep</c> (`ragdoll_shared.cpp:614-623`): every element's <c>IPhysicsObject::IsAsleep</c> — false while any
    /// body is awake or waiting to be revived.
    /// </summary>
    /// <remarks>
    /// **`CPhysicsObject::IsAsleep` is `vphysics.dll` `0x18001cab0`** (IPhysicsObject slot 2, vtable `0x1800ecbf0`):
    /// <code>
    /// (object+0x41 &amp; 3) == 0                      → false      -- m_sleepState awake
    /// else                                          → !(core word &amp; 4)  -- not on the environment's revive list
    /// </code>
    /// The sleep-state bits are set by the environment's frozen listener (`0x1800169c0` → `0x18001ce10`) when IVP freezes a unit
    /// (<see cref="IvpSimulationUnit.Freeze"/>, the listeners after `FUN_180088930`'s per-core freeze) and cleared by its revived
    /// listener (`0x180016a10` → `0x18001ce30`), so here they are the unit's frozen state, and the revive-list bit is
    /// <see cref="IvpRigidBody.ReviveQueued"/>. *Interpolated:* the object's own byte is not carried; the unit's state and the
    /// listeners that mirror it stand for it.
    /// </remarks>
    public bool AllAsleep
    {
        get
        {
            foreach (IvpRigidBody body in _bodies)
            {
                if (body.Unit is not { State: IvpSimulationUnit.AsleepState } || body.ReviveQueued)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Whether any body is on vphysics' active list at the start of a step — not frozen since it was last revived.</summary>
    /// <remarks>
    /// **The active list keeps a frozen object for the rest of its frame.** `CPhysicsEnvironment::Simulate` (`0x180015310`)
    /// first calls `0x180016090`, which takes every object whose sleep bits are set off the list (`object+0x46` its slot)
    /// and sets them asleep; the step then runs, and the frozen listener (`0x1800169c0`) only marks an object, never removes
    /// it, while the revived one (`0x180016a10`) puts it back. So a body that froze during a step is still listed when the
    /// client walks the list (`physics.cpp:449-466`), and is gone at the next step's start. A ragdoll gets its physics
    /// update in a step when this held before the step or holds after it (<c>CorpsePhysics</c>).
    /// </remarks>
    public bool AnyAwake
    {
        get
        {
            foreach (IvpRigidBody body in _bodies)
            {
                if (body.Unit is not { State: IvpSimulationUnit.AsleepState })
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// <c>RagdollComputeExactBbox</c> (`ragdoll_shared.cpp:587-612`) made relative to the ragdoll's origin, as
    /// <c>CRagdoll::VPhysicsUpdate</c> keeps it once <see cref="AllAsleep"/> (`ragdoll.cpp:194-204`).
    /// </summary>
    /// <returns>The box about the first element's position, in Source units.</returns>
    /// <remarks>
    /// The box starts at the origin and takes in each element's <c>CollideGetAABB</c> at its own position and angles. That box is
    /// each axis's extreme hull point carried out through the object's matrix (<see cref="IvpDrag.CollideBox"/>), so here it is
    /// the extreme of the hull points turned and placed. *Interpolated:* the arithmetic is float here; the engine's support
    /// search runs through its query matrix.
    /// </remarks>
    public (Vector3 Min, Vector3 Max) ExactBounds()
    {
        (Vector3 Position, Quaternion Orientation)[] state = State();

        if (state.Length == 0)
        {
            return (Vector3.Zero, Vector3.Zero);
        }

        Vector3 origin = state[0].Position;
        Vector3 min = origin;
        Vector3 max = origin;

        for (int index = 0; index < state.Length; index++)
        {
            (Vector3 position, Quaternion orientation) = state[index];

            foreach (Vector3 point in Body.Elements[index].Hull)
            {
                Vector3 placed = Vector3.Transform(point, orientation) + position;
                min = Vector3.Min(min, placed);
                max = Vector3.Max(max, placed);
            }
        }

        return (min - origin, max - origin);
    }

    /// <summary>Whether what it touches is told to its owner (<see cref="IvpRagdollWorld.TakeTouches"/>): only one that does something about it.</summary>
    public bool HearsTouch { get; set; }

    /// <summary>Whether this is a gib — a client physics prop in <c>COLLISION_GROUP_DEBRIS</c> — rather than a corpse (B409).</summary>
    public bool IsDebris { get; private set; }

    /// <summary>Builds a gib — <c>BreakModelCreateSingle</c>'s physics prop (B409).</summary>
    /// <param name="world">The environment.</param>
    /// <param name="prop">The prop's one body, from <see cref="RagdollBody.BuildProp"/> — the prop's own parameters.</param>
    /// <param name="start">Its starting position and orientation, in Source space.</param>
    /// <returns>The gib.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The starting state does not match the element count.</exception>
    /// <remarks>
    /// **`C_PhysPropClientside::Initialize` → `VPhysicsInitNormal` → `PhysModelCreate`**: one object from the model's first solid,
    /// with `PhysModelParseSolid`'s parameters over `g_PhysDefaultObjectParams` — `rotInertiaLimit` 0.05, where a ragdoll element's is
    /// 0.1 — and woken, `createAsleep` being false. **TF then sets it to `COLLISION_GROUP_DEBRIS`** (`BreakModelCreateSingle`,
    /// `#ifdef TF_CLIENT_DLL`), which <see cref="IvpRagdollWorld"/>'s rules read as <see cref="IsDebris"/>. *A prop has no
    /// `CRagdoll`*, so no forced settle: IVP's own rest check is what puts it to sleep.
    /// </remarks>
    public static IvpRagdoll CreateProp(IvpRagdollWorld world, RagdollBody prop, IReadOnlyList<(Vector3 Position, Quaternion Orientation)> start)
    {
        IvpRagdoll made = Create(world, prop, start);
        made.IsDebris = true;
        return made;
    }

    /// <summary>Whether this is a loose prop of the map's, in <c>COLLISION_GROUP_PUSHAWAY</c> (B1037).</summary>
    public bool IsPushaway { get; private set; }

    /// <summary>Builds a loose prop of the map's — <c>C_PhysPropClientside::Initialize</c>'s (`physpropclientside.cpp:252-316`, B1037).</summary>
    /// <param name="world">The environment.</param>
    /// <param name="prop">Its one body, from <see cref="RagdollBody.BuildProp"/>.</param>
    /// <param name="position">Where it stands, in Source space.</param>
    /// <param name="orientation">How.</param>
    /// <returns>The prop, in <c>COLLISION_GROUP_PUSHAWAY</c>.</returns>
    public static IvpRagdoll CreateLoose(IvpRagdollWorld world, RagdollBody prop, Vector3 position, Quaternion orientation)
    {
        IvpRagdoll made = Create(world, prop, [(position, orientation)]);
        made.IsPushaway = true;
        return made;
    }

    /// <summary>`VPhysicsInitNormal`'s <c>createAsleep</c>, for one just built: it is not woken, and hangs where it was put until something wakes it.</summary>
    /// <remarks>*Carried from <see cref="IvpSimulation.Add(IvpRigidBody)"/>*: a core is born asleep and its wake only lists it for the next PSI, so
    /// one never woken is one taken off that list.</remarks>
    public void LeaveAsleep()
    {
        foreach (IvpRigidBody body in _bodies)
        {
            _world.Simulation.Environment.ReviveQueue.Remove(body);
            body.ReviveQueued = false;
        }
    }

    /// <summary>vphysics' <c>ApplyForceCenter</c> on one body, which wakes it.</summary>
    /// <param name="force">"Direction &amp; magnitude of impulse kg in / s" (`vphysics_interface.h:803`), Source axes.</param>
    /// <param name="element">Which body.</param>
    public void ApplyForceCenter(Vector3 force, int element = 0)
    {
        WakeUp();
        IvpPush.ApplyForceCenter(_bodies[element], IvpTransform.Position(force.X, force.Y, force.Z));
        Hold(_bodies[element]);
    }

    /// <summary>vphysics' <c>ApplyForceOffset</c> on one body, which wakes it.</summary>
    /// <param name="force">The impulse.</param>
    /// <param name="at">Where, in the world, Source inches.</param>
    /// <param name="element">Which body.</param>
    public void ApplyForceOffset(Vector3 force, Vector3 at, int element = 0)
    {
        WakeUp();
        (float x, float y, float z) = IvpTransform.Position(at.X, at.Y, at.Z);
        IvpPush.ApplyForceOffset(_bodies[element], IvpTransform.Position(force.X, force.Y, force.Z), (x, y, z));
        Hold(_bodies[element]);
    }

    /// <summary><c>GetVelocityAtPoint</c> of the first body, inches a second.</summary>
    /// <param name="at">Where, in the world, Source inches.</param>
    /// <returns>It, what is staged for the next step left out.</returns>
    /// <remarks>*Interpolated:* the rigid body's own arithmetic; the binary's is not read, nor whether it adds what is staged.</remarks>
    public Vector3 VelocityAt(Vector3 at)
    {
        IvpRigidBody body = _bodies[0];
        (float x, float y, float z) = IvpTransform.Position(at.X, at.Y, at.Z);
        (double X, double Y, double Z) center = body.CoreMatrix.Translation;
        (double X, double Y, double Z) turning = body.CoreMatrix.Rotate(body.AngularVelocity);
        (double rx, double ry, double rz) = (x - center.X, y - center.Y, z - center.Z);

        (float X, float Y, float Z) speed = IvpTransform.SourcePosition(
            (float)(body.Velocity.X + (turning.Y * rz) - (turning.Z * ry)),
            (float)(body.Velocity.Y + (turning.Z * rx) - (turning.X * rz)),
            (float)(body.Velocity.Z + (turning.X * ry) - (turning.Y * rx)));
        return new Vector3(speed.X, speed.Y, speed.Z);
    }

    /// <summary>The first body's spin as <c>GetVelocity</c> gives it: degrees a second about its own axes, what <see cref="AddVelocity"/> takes.</summary>
    public Vector3 Spin
    {
        get
        {
            (float X, float Y, float Z) turning = _bodies[0].AngularVelocity;
            return new Vector3(turning.X, turning.Z, -turning.Y) / DegreesToRadians;
        }
    }

    /// <summary><c>IPhysicsObject::Wake</c>: for one asleep, a place on the list the next PSI revives; for one awake, its rest clocks set to now.</summary>
    private void WakeUp()
    {
        foreach (IvpRigidBody body in _bodies)
        {
            foreach (IvpCollisionObject collisionObject in body.Objects)
            {
                IvpUnitManager.WakeObject(collisionObject, body, _world.Simulation.Environment);
            }
        }
    }

    /// <summary>Adds a velocity and a spin to every body — vphysics' <c>CPhysicsObject::AddVelocity</c>, <c>18001a6c0</c>.</summary>
    /// <param name="velocity">Source inches a second.</param>
    /// <param name="angular">Degrees a second about the body's own axes — an <c>AngularImpulse</c>.</param>
    /// <remarks>
    /// **Read from the binary** (vtable slot 52): gated on moveable, then woken, then
    /// <code>
    /// core+0x120 += x·0.0254;  core+0x124 −= z·0.0254;  core+0x128 += y·0.0254
    /// core+0x110 += x·0.017453292;  core+0x114 −= z·0.017453292;  core+0x118 += y·0.017453292
    /// </code>
    /// then the speed limit (<see cref="IvpPush.Limit"/>) for an object with no shadow controller. *The wake is not repeated here*: a
    /// body is revived at the first PSI after it is added to the simulation, which is where every caller of this stands.
    /// </remarks>
    public void AddVelocity(Vector3 velocity, Vector3 angular)
    {
        (float X, float Y, float Z) linear = IvpTransform.Position(velocity.X, velocity.Y, velocity.Z);
        (float X, float Y, float Z) spin = (angular.X * DegreesToRadians, -(angular.Z * DegreesToRadians), angular.Y * DegreesToRadians);

        foreach (IvpRigidBody body in _bodies)
        {
            IvpPush.AddVelocity(body, linear, spin);
            Hold(body);
        }
    }

    /// <summary>What <see cref="Move"/> attached; null for nothing.</summary>
    private IvpMotionController? _motion;

    /// <summary>`CreateMotionController`, and `AttachObject` for each body in turn (<see cref="IvpMotionController"/>, B1303); null destroys it.</summary>
    /// <param name="handler">What it asks at every step.</param>
    /// <remarks>Neither wakes a body: attaching only files the controller on the core (<c>FUN_180019500</c>).</remarks>
    public void Move(IPhysicsMotionEvent? handler)
    {
        foreach (IvpRigidBody body in _bodies)
        {
            if (_motion is { } old && body.Controllers.Remove(old))
            {
                body.Unit?.RebuildEntries();
            }
        }

        _motion = null;

        if (handler is null)
        {
            return;
        }

        _motion = new IvpMotionController(handler, _world.Simulation.Environment);

        foreach (IvpRigidBody body in _bodies)
        {
            IvpSimulationUnit.Register(body, _motion);
        }
    }

    /// <summary>Scales every body's rotational damping — <c>GetDamping</c>, the rotational half multiplied, <c>SetDamping</c>.</summary>
    /// <param name="scale">The factor: 6 for a decapitated head, "so it doesn't roll so much" (<c>c_tf_player.cpp:7492-7499</c>).</param>
    /// <remarks>
    /// *Interpolated:* vphysics' two calls are read as a round trip through the one field IVP keeps, <c>core+0x30</c>, which
    /// <see cref="IvpRigidBody.RotationDamping"/> already is; the binary is not read for them.
    /// </remarks>
    public void ScaleRotationDamping(float scale)
    {
        foreach (IvpRigidBody body in _bodies)
        {
            body.RotationDamping *= scale;
        }
    }

    /// <summary>The <c>0.017453292</c> vphysics' <c>AddVelocity</c> multiplies an angular impulse by.</summary>
    private const float DegreesToRadians = 0.017453292f;

    /// <summary>Builds a ragdoll in a world.</summary>
    /// <param name="world">The environment.</param>
    /// <param name="ragdoll">The bodies and joints.</param>
    /// <param name="start">Each element's starting position and orientation, in Source space.</param>
    /// <returns>The ragdoll.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The starting state does not match the element count.</exception>
    public static IvpRagdoll Create(IvpRagdollWorld world, RagdollBody ragdoll, IReadOnlyList<(Vector3 Position, Quaternion Orientation)> start)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(ragdoll);
        ArgumentNullException.ThrowIfNull(start);

        if (start.Count != ragdoll.Elements.Count)
        {
            throw new ArgumentException("A ragdoll starts with one state per element.", nameof(start));
        }

        IvpRigidBody[] bodies = new IvpRigidBody[ragdoll.Elements.Count];
        IvpRagdoll made = new(world, ragdoll, bodies);

        for (int index = 0; index < bodies.Length; index++)
        {
            RagdollElement element = ragdoll.Elements[index];
            (Vector3 position, Quaternion orientation) = start[index];

            IvpObjectTemplate template = IvpObjectTemplate.FromParameters(
                element.Mass, element.Inertia, element.Damping, element.RotationDamping, element.RotationInertiaLimit);
            (float mass, (float X, float Y, float Z) inertia) = template.CoreInertia(
                (element.IvpHullInertia.X, element.IvpHullInertia.Y, element.IvpHullInertia.Z));

            (double X, double Y, double Z, double W) rotation = Rotation(orientation);
            (float bx, float by, float bz) = IvpTransform.Position(position.X, position.Y, position.Z);
            ((double X, double Y, double Z) core, (float X, float Y, float Z) offset) =
                AtMassCentre((element.IvpMassCenter.X, element.IvpMassCenter.Y, element.IvpMassCenter.Z), rotation, (bx, by, bz));

            IvpRigidBody body = new(world.Simulation.Environment)
            {
                Position = core,
                ObjectOffset = offset,
                Orientation = rotation,
                WorkingOrientation = rotation,
                CoreMatrix = IvpMatrix.FromRotation(rotation, core),
                Inertia = inertia,
                InverseInertia = (1f / inertia.X, 1f / inertia.Y, 1f / inertia.Z),
                Mass = mass,
                InverseMass = 1f / mass,
                Ledges = element.Ledges,
                Damping = element.Damping,
                RotationDamping = element.RotationDamping,
            };

            bodies[index] = body;
            world.Simulation.Add(body);

            // The object builder `FUN_18001b340`: bases seeded zero (`FUN_18001c4c0`), computed for a movable object with a collide
            // (`FUN_18001d4e0`) with both coefficients the parameter, else both zero; then `EnableDrag` for a non-zero parameter.
            if (element.Surface is { } collide)
            {
                ((float X, float Y, float Z) min, (float X, float Y, float Z) max) = IvpDrag.CollideBox(collide);
                IvpDrag.ComputeBasis(body, min, max, (collide.DragAxisAreas.X, collide.DragAxisAreas.Y, collide.DragAxisAreas.Z));
                body.DragCoefficient = element.DragCoefficient;
                body.AngularDragCoefficient = element.DragCoefficient;
            }

            body.BuoyancyRatio = IvpFluid.Ratio(mass, element.Volume, world.Surfaces.ObjectMaterial(element.SurfaceProp)?.Physics.Density ?? 0f);

            if (element.DragCoefficient != 0f)
            {
                world.Simulation.EnableDrag(body);
            }

            // The game data rides in with the object (`solid.params.pGameData`, `ragdoll_shared.cpp:193`), before any pair is asked about.
            world.Own(body, made, index);
        }

        IvpConstraintGroup group = new();

        foreach (RagdollConstraint constraint in ragdoll.Constraints)
        {
            if (constraint.Parent < 0 || constraint.Parent >= bodies.Length ||
                constraint.Child < 0 || constraint.Child >= bodies.Length || constraint.Child == constraint.Parent)
            {
                continue;
            }

            IvpRigidBody child = bodies[constraint.Child];
            IvpRigidBody parent = bodies[constraint.Parent];
            RagdollElement childElement = ragdoll.Elements[constraint.Child];

            (float X, float Y, float Z) childAnchor = child.ObjectOffset;
            (float ox, float oy, float oz) = IvpTransform.Position(
                childElement.OriginParentSpace.X, childElement.OriginParentSpace.Y, childElement.OriginParentSpace.Z);
            (float X, float Y, float Z) parentAnchor = (ox + parent.ObjectOffset.X, oy + parent.ObjectOffset.Y, oz + parent.ObjectOffset.Z);

            group.Joints.Add(Joint(constraint, Conjugated(childElement.AxesParentSpace), child, parent, childAnchor, parentAnchor));
        }

        made.Joints = group;

        if (group.Joints.Count > 0)
        {
            world.Simulation.Add(group);
        }

        // `RagdollActivate` (`ragdoll_shared.cpp:375-382`): "now that the relationships are set, activate the collision system", each
        // element in index order. *Filing each element as it was made asked the rules about objects not yet owned, and made pairs they
        // forbid.*
        for (int index = 0; index < bodies.Length; index++)
        {
            RagdollElement element = ragdoll.Elements[index];

            if (element.Surface is { } surface && world.Surfaces.ObjectMaterial(element.SurfaceProp) is { } material)
            {
                world.Simulation.Collide(bodies[index], surface, material);
            }
        }

        return made;
    }

    /// <summary>The killing blow — <c>RagdollCreate</c>'s force, carried into IVP as vphysics' <c>ApplyForce*</c> carry it.</summary>
    /// <param name="force">The wire's <c>m_vecForce</c>, kg·in/s, Source axes.</param>
    /// <param name="forceBone">The wire's <c>m_nForceBone</c>, or negative for none.</param>
    /// <remarks>
    /// **`RagdollCreate`, `ragdoll_shared.cpp:405`**, whose arithmetic is unit-free, so it carries into IVP's axes unchanged:
    ///
    /// <code>
    /// totalMass = MAX( sum of masses, 1 );
    /// if ( forceBone >= 0 &amp;&amp; forceBone &lt; ragdoll.listCount ) {
    ///     ragdoll.list[forceBone].pObject-&gt;ApplyForceCenter( nudgeForce );
    ///     ragdoll.list[forceBone].pObject-&gt;GetPosition( &amp;forcePosition, NULL );
    /// }
    /// if ( forcePosition != vec3_origin ) {
    ///     for ( i … ) if ( forceBone != i ) {
    ///         float scale = ragdoll.list[i].pObject-&gt;GetMass() / totalMass;
    ///         ragdoll.list[i].pObject-&gt;ApplyForceOffset( scale * nudgeForce, forcePosition );
    ///     }
    /// }
    /// </code>
    ///
    /// - **The struck bone takes the WHOLE force through its centre**, so it gains speed and no spin of its own.
    /// - **Every other body takes a share by MASS, at the struck bone's position** — an offset push, so the rest of the body swings
    ///   about the hit. That is the difference between a corpse that tumbles away from a rocket and one that slides.
    /// - **`forcePosition` gates the second loop**, and with no force bone it stays at the origin. A corpse whose killer sent neither
    ///   is pushed not at all, which is correct: `m_vecForce` is zeroed for a death animation (`c_tf_player.cpp:847`).
    /// - **`GetPosition` reports the OBJECT's origin** — the bone — not its core (B403).
    ///
    /// **The scale divides by the TOTAL mass, not by the body's own**, so the shares sum to less than one force — Valve's own comment
    /// beside it reads *"UNDONE: Test scaling the force by total mass on all bones"*, so this is deliberate and unfinished in the
    /// engine too.
    ///
    /// **The magnitudes are Valve's own and they are large.** `CalcDamageForceVector` sizes the impulse at `damage * 75 * 4`
    /// (`basecombatcharacter.cpp:1395`) — three hundred kg·in/s per point of damage, so a sixty-damage kill is eighteen thousand, and
    /// `z1800` carries 16,793, 19,191 and 23,987. The struck bone weighs about ten kilos, so the whole force through its centre
    /// really is thousands of units a second.
    /// </remarks>
    public void Kill(Vector3 force, int forceBone)
    {
        if (forceBone < 0 || forceBone >= _bodies.Length)
        {
            return;
        }

        float total = 0f;

        foreach (IvpRigidBody body in _bodies)
        {
            total += body.InverseMass > 0f ? 1f / body.InverseMass : 0f;
        }

        total = MathF.Max(total, 1f);

        (float X, float Y, float Z) impulse = IvpTransform.Position(force.X, force.Y, force.Z);
        IvpPush.ApplyForceCenter(_bodies[forceBone], impulse);
        Hold(_bodies[forceBone]);

        (double X, double Y, double Z) struck = _bodies[forceBone].ObjectOrigin();
        (double X, double Y, double Z) at = ((float)struck.X, (float)struck.Y, (float)struck.Z);

        for (int index = 0; index < _bodies.Length; index++)
        {
            if (index == forceBone)
            {
                continue;
            }

            float share = (_bodies[index].InverseMass > 0f ? 1f / _bodies[index].InverseMass : 0f) / total;

            IvpPush.ApplyForceOffset(_bodies[index], (impulse.X * share, impulse.Y * share, impulse.Z * share), at);
            Hold(_bodies[index]);
        }
    }

    /// <summary>The limit every one of vphysics' push calls ends with, for an object with no shadow controller — <c>FUN_180076710</c> (B980).</summary>
    private void Hold(IvpRigidBody body) =>
        IvpPush.Limit(body, _world.Simulation.Environment.Limits, _world.Simulation.Environment.InverseStep);

    /// <summary>Gives every body the corpse's inherited velocity — <c>AddVelocity</c>, in Source in/s.</summary>
    /// <param name="velocity">How the player moved (`ClientEntityList.StartOfTheDead`, B1093), each body's alike.</param>
    /// <param name="limbs">What each body has beside, by element: inches a second, and degrees a second about its own axes (B1227); null for none.</param>
    /// <remarks>
    /// `RagdollApplyAnimationAsVelocity` (`ragdoll_shared.cpp:458-473`) derives a velocity for each body from two poses 0.05 seconds apart
    /// (`GetRagdollInitBoneArrays`, `c_tf_player.cpp:890`).
    /// </remarks>
    public void Inherit(Vector3 velocity, IReadOnlyList<(Vector3 Velocity, Vector3 Spin)>? limbs = null)
    {
        for (int index = 0; index < _bodies.Length; index++)
        {
            (Vector3 own, Vector3 spin) = limbs is null ? default : limbs[index];
            Vector3 whole = velocity + own;

            IvpPush.AddVelocity(
                _bodies[index],
                IvpTransform.Position(whole.X, whole.Y, whole.Z),
                (spin.X * DegreesToRadians, -(spin.Z * DegreesToRadians), spin.Y * DegreesToRadians));
            Hold(_bodies[index]);
        }
    }

    /// <summary>
    /// <c>m_flLastOriginChangeTime</c>: the client clock when the root last moved more than an inch on an axis — <c>CRagdoll</c>'s
    /// constructor makes it −1 and <c>Init</c> sets it to the clock at creation ("It's moving now...", `ragdoll.cpp:30`, `:125`).
    /// </summary>
    public double LastOriginChange { get; set; } = -1d;

    /// <summary>
    /// The game's settle check at the end of a physics update — <c>CRagdoll::CheckSettleStationaryRagdoll</c> — putting the corpse
    /// to sleep once it has moved no more than an inch on any axis for five seconds.
    /// </summary>
    /// <param name="now">The client clock, <c>gpGlobals-&gt;curtime</c>.</param>
    /// <remarks>
    /// **Published, constant for constant** (`game/client/ragdoll.cpp:265-298`):
    ///
    /// <code>
    /// #define RAGDOLL_SLEEP_TOLERANCE 1.0f
    /// static ConVar ragdoll_sleepaftertime( "ragdoll_sleepaftertime", "5.0f", 0, … );
    ///
    /// Vector delta = GetRagdollOrigin() - m_vecLastOrigin;
    /// m_vecLastOrigin = GetRagdollOrigin();
    /// for ( int i = 0; i &lt; 3; ++i )
    ///     if ( fabs( delta[ i ] ) &gt; RAGDOLL_SLEEP_TOLERANCE )
    ///     { m_flLastOriginChangeTime = gpGlobals-&gt;curtime; return; }
    /// if ( m_allAsleep ) return;
    /// float dt = gpGlobals-&gt;curtime - m_flLastOriginChangeTime;
    /// if ( dt &lt; ragdoll_sleepaftertime.GetFloat() ) return;
    /// PhysForceRagdollToSleep();
    /// </code>
    ///
    /// **Called only from <c>CRagdoll::VPhysicsUpdate</c>** (`:218`), after the bounds — so only on a step the corpse is on
    /// vphysics' active list, which is why the stillness is timed by the CLOCK and not by counting calls. `m_allAsleep` is that
    /// update's <see cref="AllAsleep"/>.
    ///
    /// **Per AXIS and not by distance**, which is the engine's own test and a looser one — a body creeping 0.9 units along each of
    /// three axes is stationary by this rule. `PhysForceRagdollToSleep` zeroes each body's linear and angular velocity
    /// (`PhysForceClearVelocity`, `physics_shared.cpp:917`) and then stops it being integrated.
    ///
    /// **Its absence was measured**: dropped on `koth_harvest_final` without it, five scout ragdolls were still moving faster than a
    /// unit a second after ten seconds, and on `z1800` some of them left the map.
    /// </remarks>

    public void CheckSettle(double now)
    {
        if (_bodies.Length == 0)
        {
            return;
        }

        Vector3 root = State()[0].Position;
        (double X, double Y, double Z) origin = (root.X, root.Y, root.Z);
        (double X, double Y, double Z) moved = (origin.X - _origin.X, origin.Y - _origin.Y, origin.Z - _origin.Z);
        _origin = origin;

        if (Math.Abs(moved.X) > SleepTolerance || Math.Abs(moved.Y) > SleepTolerance || Math.Abs(moved.Z) > SleepTolerance)
        {
            LastOriginChange = now;
            return;
        }

        if (AllAsleep || (float)(now - LastOriginChange) < SleepAfterTime)
        {
            return;
        }

        Asleep = true;

        foreach (IvpRigidBody body in _bodies)
        {
            // `PhysForceClearVelocity` then `Sleep()`.
            body.Velocity = (0f, 0f, 0f);
            body.AngularVelocity = (0f, 0f, 0f);

            if (body.Unit is { } unit)
            {
                _world.Simulation.Sleep(unit);
            }
        }
    }

    /// <summary>Every element's position and orientation, back in Source space — vphysics' <c>GetPosition</c>.</summary>
    /// <returns>One entry per element, ready for <see cref="RagdollBody.Pose"/>.</returns>
    /// <remarks>
    /// **The object at the environment's clock, not at its core's last step** — `GetPosition` (`FUN_18001c030`) reads
    /// `FUN_180073b80`: the core interpolated to `env+0x188` (<see cref="IvpRigidBody.TransformAt"/>), turned into a matrix, and
    /// the object's offset put into the world through it. A frame on the fixed-step path leaves the clock almost a step past the
    /// last PSI, so what is reported is nearly where the next PSI will put the body.
    ///
    /// **Written into this ragdoll's own buffer, valid until the next call** (finding 82). The engine writes straight into its
    /// caller's storage: <c>RagdollGetBoneMatrix</c> has each element's object write its matrix into the bone accessor,
    /// <c>element.pObject->GetPositionMatrix( &amp;pBoneToWorld.GetBoneForWrite( boneIndex ) )</c> (<c>ragdoll_shared.cpp:573</c>),
    /// and nothing is allocated. A fresh array per call was 1.3 GB of garbage per 20 s of f12. A caller that keeps a pose copies it.
    /// </remarks>
    public (Vector3 Position, Quaternion Orientation)[] State()
    {
        _current ??= new (Vector3, Quaternion)[_bodies.Length];

        StateInto(_current);

        return _current;
    }

    private (Vector3 Position, Quaternion Orientation)[]? _current;

    private void StateInto((Vector3 Position, Quaternion Orientation)[] state)
    {
        for (int index = 0; index < _bodies.Length; index++)
        {
            IvpRigidBody body = _bodies[index];
            ((double X, double Y, double Z) position, (double X, double Y, double Z, double W) rotation) =
                body.TransformAt(_world.Simulation.Now);
            (double X, double Y, double Z) origin =
                IvpMatrix.FromRotation(rotation, position).ToWorld(body.ObjectOffset);
            (float x, float y, float z) = IvpTransform.SourcePosition((float)origin.X, (float)origin.Y, (float)origin.Z);
            (double qx, double qy, double qz, double qw) = rotation;

            // The inverse of `Rotation`: an IVP axis `(x, y, z)` is the Source axis `(x, z, −y)`.
            state[index] = (new Vector3(x, y, z), new Quaternion((float)qx, (float)qz, (float)-qy, (float)qw));
        }
    }

    /// <summary>Where an object's core stands and how the object sits inside it — <c>FUN_180073df0</c>, for every object.</summary>
    /// <param name="massCentre">The surface's mass centre in the object's frame — the surface manager's slot 1, IVP metres.</param>
    /// <param name="rotation">The object's orientation, in IVP's axes.</param>
    /// <param name="objectPosition">Where the object stands, IVP metres.</param>
    /// <returns>The core's position, and the object's offset inside it: minus the mass centre, or nothing when that is negligible.</returns>
    /// <remarks>
    /// **`IvpObjectTemplate::ConstructCore` puts the core at the mass centre and sets the object back from it**, static objects
    /// included — the surface's radius is then taken about that centre. A mass centre nearer the origin than <c>1e-16</c> square metres
    /// (<c>DAT_1800fcf98</c>) leaves the object at the core.
    /// </remarks>
    internal static ((double X, double Y, double Z) Core, (float X, float Y, float Z) Offset) AtMassCentre(
        (float X, float Y, float Z) massCentre, (double X, double Y, double Z, double W) rotation, (double X, double Y, double Z) objectPosition)
    {
        float squared = (massCentre.X * massCentre.X) + (massCentre.Y * massCentre.Y) + (massCentre.Z * massCentre.Z);
        (float X, float Y, float Z) offset = squared < NegligibleSquared ? (0f, 0f, 0f) : (-massCentre.X, -massCentre.Y, -massCentre.Z);
        (double X, double Y, double Z) turned = IvpMatrix.FromRotation(rotation, (0d, 0d, 0d)).Rotate((offset.X, offset.Y, offset.Z));

        return ((objectPosition.X - turned.X, objectPosition.Y - turned.Y, objectPosition.Z - turned.Z), offset);
    }

    /// <summary>Writes the corpse's current bones into an accessor, marking what it drove — what <c>AnimatingEntity.Ragdoll</c> takes.</summary>
    /// <param name="into">The accessor to write through.</param>
    /// <param name="written">Marked for every bone the ragdoll drove.</param>
    public void PoseIntoAccessor(BoneAccessor into, BoneBitList written) => Body.PoseInto(State(), into, written);

    /// <summary><see cref="PoseIntoAccessor"/> as one delegate made once, so a caller that hands it over every tick allocates nothing.</summary>
    /// <remarks>Converting the method group made a delegate on every corpse step, 52 MB per 20 s of f12's corpse record (finding 83).</remarks>
    public Action<BoneAccessor, BoneBitList> PoseHook => _poseHook ??= PoseIntoAccessor;

    private Action<BoneAccessor, BoneBitList>? _poseHook;

    /// <summary>How many friction contacts hold the corpse's bodies — an instrument, the contacts each body's share files.</summary>
    public int Contacts
    {
        get
        {
            int count = 0;

            foreach (IvpRigidBody body in _bodies)
            {
                count += body.FrictionInfo?.Contacts.Count ?? 0;
            }

            return count;
        }
    }

    /// <summary>A Source rotation in IVP's axes — <c>P·R·Pᵀ</c>, which for a quaternion turns its axis by <c>P</c>.</summary>
    internal static (double X, double Y, double Z, double W) Rotation(Quaternion source) =>
        (source.X, -source.Z, source.Y, source.W);

    /// <summary>A bone-to-bone frame in IVP's axes: <c>P·A·Pᵀ</c>, whose columns are <c>P·X</c>, <c>−P·Z</c> and <c>P·Y</c>.</summary>
    private static RagdollAxes Conjugated(RagdollAxes source) =>
        new(Turned(source.X), -Turned(source.Z), Turned(source.Y));

    private static Vector3 Turned(Vector3 v) => new(v.X, -v.Z, v.Y);

    /// <summary>
    /// A joint in IVP space — <c>FUN_18000eac0</c>: a hinge for one free axis, else limits through the engine's remap with the twist axis
    /// chosen as <c>FUN_1800393d0</c> chooses it.
    /// </summary>
    private static IvpJoint Joint(
        RagdollConstraint constraint,
        RagdollAxes attached,
        IvpRigidBody reference,
        IvpRigidBody attachedBody,
        (float X, float Y, float Z) referenceAnchor,
        (float X, float Y, float Z) attachedAnchor)
    {
        IvpAxisLimit[] limits = new IvpAxisLimit[3];
        (float Minimum, float Maximum)[] source = [
            (constraint.X.Minimum, constraint.X.Maximum),
            (constraint.Y.Minimum, constraint.Y.Maximum),
            (constraint.Z.Minimum, constraint.Z.Maximum),
        ];

        int free = 0;
        int hinge = 0;

        for (int axis = 0; axis < 3; axis++)
        {
            // `ParseRagdollConstraint` (`FUN_18002e750`) sets `useClockwiseRotations` on every joint it reads from a `.phy` (B981).
            (int slot, IvpAxisLimit limit) = RagdollJointLimits.Convert(axis, source[axis].Minimum, source[axis].Maximum, clockwise: true);
            limits[slot] = limit;

            if (source[axis].Minimum.CompareTo(source[axis].Maximum) != 0)
            {
                free++;
                hinge = axis;
            }
        }

        // `FUN_18000cc20`: one free axis is a hinge about it.
        if (free == 1)
        {
            Vector3 across = Turned(RagdollAxes.Identity[(hinge + 1) % 3]);

            return IvpHingeJoint.Make(
                reference,
                attachedBody,
                Tuple(Turned(RagdollAxes.Identity[hinge])),
                Tuple(across),
                Tuple((attached.X * across.X) + (attached.Y * across.Y) + (attached.Z * across.Z)),
                new IvpAxisLimit(source[hinge].Minimum * RagdollJointLimits.DegreesToRadians, source[hinge].Maximum * RagdollJointLimits.DegreesToRadians));
        }

        int primary = RagdollJointAxes.Turning(attached, reference, attachedBody, referenceAnchor, attachedAnchor);
        (int narrower, int wider) = RagdollJointAxes.Swings(limits, primary);

        if (free == 0)
        {
            // No free axis: the axes in their own order, a cone of a tenth of a radian and nothing else open, whatever angle the file
            // shut them at (`FUN_1800393d0`'s first branch).
            (primary, narrower, wider) = (0, 1, 2);
            limits = [default, default, new IvpAxisLimit(-WeldedCone, WeldedCone)];
        }

        return new IvpRagdollJoint
        {
            BodyA = reference,
            BodyB = attachedBody,
            Constraint = IvpRagdollConstraint.FromLimits(
                limits[primary],
                limits[narrower],
                limits[wider],
                RagdollJointAxes.Frame(
                    RagdollJointAxes.Turned(RagdollAxes.Identity, wider, (limits[wider].Maximum + limits[wider].Minimum) * 0.5f), primary, narrower, wider),
                RagdollJointAxes.Frame(attached, primary, narrower, wider)),
            AnchorA = referenceAnchor,
            AnchorB = attachedAnchor,
        };
    }

    /// <summary><c>0x3dcccccd</c>: the cone a joint shut on every axis is left.</summary>
    private const float WeldedCone = 0.1f;

    private static (float X, float Y, float Z) Tuple(Vector3 v) => (v.X, v.Y, v.Z);
}
