using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <content>
/// <c>corpse</c> mode (B979): one corpse of a demo, made as <c>RagdollCreateObjects</c> makes it — every solid, every joint, the
/// client's collision solver — from the pose the production path seeds it at, and dropped on the map's own brushes twice: by the
/// shipped <c>vphysics.dll</c> and by the port. The whole-ragdoll oracle, where every other probe here checks one routine or one body.
/// </content>
/// <remarks>
/// **Both sides get the same pose, the same solids and the same world brushes**, no killing blow and no inherited velocity. The map's
/// displacements, props and brush entities are left out of both, so a corpse that stood on one falls in both. The joints' limits and
/// friction go through the DLL's own <c>ParseRagdollConstraint</c>, so the port's reading of the text is under test too.
///
/// Slots, counted from the SDK's declaration order as the rest of this probe's are: environment 15 <c>CreateRagdollConstraint</c>,
/// 23 <c>CreateConstraintGroup</c>, 33 <c>SetCollisionSolver</c>; collision 38 <c>VPhysicsKeyParserCreate</c>; parser 1
/// <c>GetCurrentBlockName</c>, 2 <c>Finished</c>, 5 <c>ParseRagdollConstraint</c>, 9 <c>SkipBlock</c>; group 1 <c>Activate</c>, 6
/// <c>SolvePenetration</c>; object 12 <c>EnableCollisions</c>, 46 <c>SetPositionMatrix</c>; surface props 8
/// <c>SetWorldMaterialIndexTable</c>.
/// </remarks>
public sealed partial class VphysicsDropProbe
{
    private const int PhysCollideLump = 29;
    private const int ModelHeaderBytes = 16;
    private const int MaskSolid = 0x200400B;

    /// <summary><c>sizeof( constraint_ragdollparams_t )</c>: 24 + 2 × 48 + 8 + 48 + 3, to four.</summary>
    private const int RagdollParamsBytes = 180;

    /// <summary>Where <c>constraintToReference</c> starts, <c>constraintToAttached</c>, and <c>parentIndex</c>.</summary>
    private const int ToReference = 24;
    private const int ToAttached = 72;
    private const int ParentIndex = 120;

    [StructLayout(LayoutKind.Sequential)]
    private struct GroupParams
    {
        public int AdditionalIterations;
        public int MinErrorTicks;
        public float ErrorTolerance;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void HandleDelegate(nint self);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint HandleFromDelegate(nint self);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void HandlePairDelegate(nint self, nint argument);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void HandleTripleDelegate(nint self, nint first, nint second);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint HandleFromPairDelegate(nint self, nint argument);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte HandleTestDelegate(nint self);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PositionMatrixDelegate(nint self, [In] float[] matrix, byte teleport);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint CreateGroupDelegate(nint self, in GroupParams parameters);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint CreateRagdollConstraintDelegate(nint self, nint reference, nint attached, nint group, nint parameters);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void WorldTableDelegate(nint self, nint table, int size);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ShouldCollideDelegate(nint self, nint first, nint second, nint firstData, nint secondData);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ShouldSolveDelegate(nint self, nint first, nint second, nint firstData, nint secondData, float step);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ShouldFreezeDelegate(nint self, nint subject);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int MoreChecksDelegate(nint self, int done);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ShouldFreezeContactsDelegate(nint self, nint list, int count);

    /// <summary>A demo's corpse as the production path makes it: its bodies and the pose they start at.</summary>
    private sealed record Seeded(string Model, RagdollBody Body, (Vector3 Position, Quaternion Orientation)[] Start, byte[] Map, GameContent Game);

    private static void RunCorpse(TextWriter output, IReadOnlyList<string> arguments)
    {
        int ticks = arguments.Count > 3 ? int.Parse(arguments[3], CultureInfo.InvariantCulture) : 66;
        int every = arguments.Count > 4 ? int.Parse(arguments[4], CultureInfo.InvariantCulture) : 4;

        if (Seed(output, arguments[1], int.Parse(arguments[2], CultureInfo.InvariantCulture)) is not { } seeded ||
            !VphysicsLibrary.TryLoad(output, out nint module))
        {
            return;
        }

        CreateInterfaceDelegate createInterface =
            Marshal.GetDelegateForFunctionPointer<CreateInterfaceDelegate>(NativeLibrary.GetExport(module, "CreateInterface"));

        if (!TryCreate(output, createInterface, PhysicsVersion, out nint physics) ||
            !TryCreate(output, createInterface, CollisionVersion, out nint collision) ||
            !TryCreate(output, createInterface, SurfacePropsVersion, out nint surfaceProps))
        {
            return;
        }

        ParseRealSurfaces(seeded.Game, surfaceProps);
        Libraries libraries = new(physics, collision, surfaceProps);
        bool each = arguments.Contains("bodies");

        if (arguments.Contains("sweep"))
        {
            for (int joint = 0; joint < seeded.Body.Constraints.Count; joint++)
            {
                Sweep(output, libraries, seeded, joint);
            }

            return;
        }

        if (!arguments.Contains("eachjoint"))
        {
            // `joints=0,5` keeps only those, by the .phy's order; `joints=` keeps none.
            string? kept = arguments.FirstOrDefault(static argument => argument.StartsWith("joints=", StringComparison.Ordinal))?["joints=".Length..];
            HashSet<int>? only = kept is null ? null : [.. kept.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(static joint => int.Parse(joint, CultureInfo.InvariantCulture))];
            Compare(output, libraries, seeded, new Rig(ticks, every, !arguments.Contains("noworld"), joint => only?.Contains(joint) ?? true, each));
            return;
        }

        for (int joint = 0; joint < seeded.Body.Constraints.Count; joint++)
        {
            int only = joint;
            RagdollConstraint held = seeded.Body.Constraints[joint];
            output.WriteLine($"joint {joint}: child {held.Child} parent {held.Parent}, x {held.X} y {held.Y} z {held.Z}");
            Compare(output, libraries, seeded, new Rig(ticks, every, InMap: false, index => index == only, each));
        }
    }

    /// <summary>The three interfaces of the shipped DLL.</summary>
    private sealed record Libraries(nint Physics, nint Collision, nint SurfaceProps);

    /// <summary>What a comparison runs: how long, on the map or in the air, and which joints, by the <c>.phy</c>'s order.</summary>
    private sealed record Rig(int Ticks, int Every, bool InMap, Func<int, bool> Joined, bool Each, int? Only = null);

    /// <summary>One joint alone, its child turned from the bind pose about each of its own axes, a tick in both — what each limit does.</summary>
    /// <remarks>Every other body stands a thousand units off, so nothing touches.</remarks>
    private static void Sweep(TextWriter output, Libraries libraries, Seeded seeded, int joint)
    {
        RagdollConstraint held = seeded.Body.Constraints[joint];
        RagdollElement child = seeded.Body.Elements[held.Child];
        RagdollAxes axes = child.AxesParentSpace;
        Quaternion bind = Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            axes.X.X, axes.X.Y, axes.X.Z, 0f, axes.Y.X, axes.Y.Y, axes.Y.Z, 0f, axes.Z.X, axes.Z.Y, axes.Z.Z, 0f, 0f, 0f, 0f, 1f));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"joint {joint}: child {held.Child} parent {held.Parent}, x {held.X.Minimum}..{held.X.Maximum} y {held.Y.Minimum}..{held.Y.Maximum} z {held.Z.Minimum}..{held.Z.Maximum}"));

        foreach ((string name, Vector3 axis) in new[] { ("x", Vector3.UnitX), ("y", Vector3.UnitY), ("z", Vector3.UnitZ) })
        {
            foreach (float degrees in new[] { -100f, -60f, -30f, -5f, 5f, 30f, 60f, 100f })
            {
                (Vector3 Position, Quaternion Orientation)[] start =
                    [.. Enumerable.Range(0, seeded.Start.Length).Select(static index => (new Vector3(1000f * (index + 1), 0f, 0f), Quaternion.Identity))];
                start[held.Parent] = (Vector3.Zero, Quaternion.Identity);
                start[held.Child] = (child.OriginParentSpace, bind * Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f));
                output.Write(string.Create(CultureInfo.InvariantCulture, $"{name} {degrees,4}:"));
                Compare(output, libraries, seeded with { Start = start }, new Rig(1, 1, InMap: false, index => index == joint, Each: false, Only: held.Child));
            }
        }
    }

    /// <summary>One corpse in both, stepped together.</summary>
    private static void Compare(TextWriter output, Libraries libraries, Seeded seeded, Rig rig)
    {
        (nint physics, nint collision, nint surfaceProps) = libraries;
        nint environment = VCall<CreateEnvironmentDelegate>(physics, PhysicsCreateEnvironmentSlot)(physics);
        SetGravityAndTimestep(TextWriter.Null, environment);

        List<nint> bodies = [];
        nint group = 0;
        using Solver solver = new(bodies, seeded.Body, () => group);
        VCall<HandlePairDelegate>(environment, 33)(environment, solver.Instance);

        BspHeader header = BspHeader.Parse(seeded.Map);
        ReadOnlyMemory<byte> lump = BspLumpData.Read(seeded.Map, header.Lump(PhysCollideLump));
        MapPhysicsModel world = BspPhysicsCollision.Read(lump).First(static model => model.ModelIndex == 0);

        if (rig.InMap)
        {
            output.WriteLine($"world: {BuildWorld(environment, collision, surfaceProps, lump, world)} brush solids in the DLL");
        }

        group = BuildCorpse(environment, collision, surfaceProps, seeded, bodies, rig.Joined);

        IvpRagdollWorld ported = new(Timestep, new Vector3(0f, 0f, -800f), seeded.Game.Surfaces);

        if (rig.InMap)
        {
            output.WriteLine($"world: {ported.AddMap([world], new Dictionary<int, Vector3>()).Count} brush solids in the port");
        }

        IvpRagdoll ragdoll = IvpRagdoll.Create(ported, seeded.Body, seeded.Start);

        for (int joint = (ragdoll.Joints?.Joints.Count ?? 0) - 1; joint >= 0; joint--)
        {
            if (!rig.Joined(joint))
            {
                ragdoll.Joints!.Joints.RemoveAt(joint);
            }
        }

        SimulateDelegate simulate = VCall<SimulateDelegate>(environment, EnvironmentSimulateSlot);

        for (int tick = 1; tick <= rig.Ticks; tick++)
        {
            simulate(environment, Timestep);
            ported.Simulate(Timestep);

            if (tick % rig.Every == 0)
            {
                Report(output, tick, bodies, ragdoll, rig);
            }
        }
    }

    /// <summary>One line: each side's root, the body that differs most, and each side's fastest.</summary>
    private static void Report(TextWriter output, int tick, List<nint> bodies, IvpRagdoll ragdoll, Rig rig)
    {
        (Vector3 Position, Quaternion Orientation)[] state = ragdoll.State();
        Vector3 root = default;
        (int Body, float Apart) worst = default;
        (int Body, float Speed) fastest = default;
        (int Body, float Speed) fastestPorted = default;

        for (int index = 0; index < bodies.Count; index++)
        {
            VCall<GetPositionDelegate>(bodies[index], ObjectGetPositionSlot)(bodies[index], out Vec3 at, out _);
            VCall<GetVelocityDelegate>(bodies[index], ObjectGetVelocitySlot)(bodies[index], out Vec3 moving, out _);
            Vector3 position = new(at.X, at.Y, at.Z);
            float apart = (position - state[index].Position).Length();
            float speed = new Vector3(moving.X, moving.Y, moving.Z).Length();
            (float x, float y, float z) = ragdoll.Bodies[index].Velocity;
            float portedSpeed = new Vector3(x, y, z).Length() / IvpTransform.MetresPerInch;

            if (rig.Only is { } only ? only == index : rig.Each)
            {
                // The core's own velocity and spin, IVP axes and units: `+0x140` and `+0x130`.
                nint core = Marshal.ReadIntPtr(Marshal.ReadIntPtr(bodies[index] + 0x10) + 0xe8);
                (float X, float Y, float Z) spin = ragdoll.Bodies[index].AngularVelocity;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  body {index,2}  z dll {position.Z:0.0} port {state[index].Position.Z:0.0}  v dll ({CoreFloat(core, 0x140):0.000} {CoreFloat(core, 0x144):0.000} {CoreFloat(core, 0x148):0.000}) port ({x:0.000} {y:0.000} {z:0.000})  " +
                    $"w dll ({CoreFloat(core, 0x130):0.000} {CoreFloat(core, 0x134):0.000} {CoreFloat(core, 0x138):0.000}) port ({spin.X:0.000} {spin.Y:0.000} {spin.Z:0.000})  impacts {ragdoll.World.Simulation.Environment.Impacts} contacts {ragdoll.Contacts}"));
            }

            root = index == 0 ? position : root;
            worst = apart > worst.Apart ? (index, apart) : worst;
            fastest = speed > fastest.Speed ? (index, speed) : fastest;
            fastestPorted = portedSpeed > fastestPorted.Speed ? (index, portedSpeed) : fastestPorted;
        }

        if (rig.Only is not null)
        {
            return;
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"tick {tick,3}  root dll ({root.X:0.00} {root.Y:0.00} {root.Z:0.00}) port ({state[0].Position.X:0.00} {state[0].Position.Y:0.00} {state[0].Position.Z:0.00})  " +
            $"worst body {worst.Body} by {worst.Apart:0.000}  fastest dll {fastest.Body} {fastest.Speed:0.0} port {fastestPorted.Body} {fastestPorted.Speed:0.0}"));
        output.Flush();
    }

    /// <summary>Plays the demo's corpse through the production path until its bodies are made, and keeps what they were made from.</summary>
    private static Seeded? Seed(TextWriter output, string demo, int died)
    {
        byte[] bytes = File.ReadAllBytes(demo);
        PlayedDemo played = ProbeInstall.Play(bytes, output);

        if (ProbeInstall.Map(Tf2DemoSalvage.Core.Container.DemoHeader.Parse(bytes).MapName) is not { } mapPath ||
            ProbeInstall.Game(output) is not { Archives.IsEmpty: false } game)
        {
            output.WriteLine("The demo's map or the game could not be found.");
            return null;
        }

        byte[] map = File.ReadAllBytes(mapPath);
        LoadedMap loaded = LoadedMap.Read(map, game, played.Precached, ItemLookAhead.Collect(bytes), 0, NullLoggerFactory.Instance, mapPath);
        SceneProp? corpse = Enumerable.Range(0, played.Corpses.Count)
            .Select(at => RagdollProps.Dress(played.Corpses, at, new CorpseWardrobe(playerClass => game.Classes?.Model(playerClass))).Body)
            .FirstOrDefault(body => body?.FirstTick == died);

        if (loaded.Assets is not { } assets || corpse is null)
        {
            output.WriteLine($"No corpse died at tick {died}, or the map has no assets.");
            return null;
        }

        CorpseBodies bodies = CorpseBodies.Of(game, assets.Geometry);
        int begins = bodies.DeathSeconds(corpse) is { } lasts ? died + (int)MathF.Ceiling(lasts / played.IntervalPerTick) : died;

        if (bodies.Seed(corpse, begins, played.IntervalPerTick, ClientClock.None) is not { } seed)
        {
            output.WriteLine("The corpse never became a ragdoll.");
            return null;
        }

        output.WriteLine($"{corpse.ModelPath}: {seed.Start.Length} bodies, root at {seed.Start[0].Position}");
        return new Seeded(corpse.ModelPath, seed.Shape, seed.Start, map, game);
    }

    /// <summary>The world model's static solids — <c>PhysCreateWorld_Shared</c>, <c>physics_shared.cpp:588-690</c>, the solid ones only.</summary>
    private static int BuildWorld(nint environment, nint collision, nint surfaceProps, ReadOnlyMemory<byte> lump, MapPhysicsModel world)
    {
        // The world is the lump's first model, so its bytes follow the first header.
        ReadOnlySpan<byte> bytes = lump.Span;
        int size = BitConverter.ToInt32(bytes[4..]) + BitConverter.ToInt32(bytes[8..]);
        nint loaded = LoadSolids(collision, bytes.Slice(ModelHeaderBytes, size), world.SolidCount);
        MapSurfaceTable table = MapSurfaceTable.Parse(world.Text);

        // Kept allocated: the DLL may keep the pointer, and the process ends with the probe.
        nint materials = Marshal.AllocHGlobal(128 * sizeof(int));

        for (int slot = 0; slot < 128; slot++)
        {
            Marshal.WriteInt32(materials, slot * sizeof(int), table.Materials.TryGetValue(slot, out string? name) ? Surface(surfaceProps, name) : 0);
        }

        VCall<WorldTableDelegate>(surfaceProps, 8)(surfaceProps, materials, 128);
        List<int> solids = [0, .. table.StaticSolids.Where(static solid => solid.Index != 0 && (solid.Contents & MaskSolid) != 0).Select(static solid => solid.Index)];
        nint label = Marshal.StringToHGlobalAnsi("world");
        ObjectParams parameters = ObjectParams.Default(1f, label);

        foreach (int solid in solids)
        {
            VCall<CreatePolyObjectDelegate>(environment, EnvironmentCreatePolyObjectStaticSlot)(
                environment, SolidOf(loaded, solid), Surface(surfaceProps, "default"), default, default, ref parameters);
        }

        // Its water, `physics_shared.cpp:653-673`.
        foreach (MapFluid fluid in table.Fluids)
        {
            nint volume = VCall<CreatePolyObjectDelegate>(environment, EnvironmentCreatePolyObjectStaticSlot)(
                environment, SolidOf(loaded, fluid.Index), Surface(surfaceProps, fluid.SurfaceProp), default, default, ref parameters);
            FluidParams water = new() { Plane = fluid.Plane, Damping = fluid.Damping, GameData = 1 };
            VCall<CreateFluidDelegate>(environment, 11)(environment, volume, in water);
        }

        return solids.Count + table.Fluids.Count;
    }

    /// <summary><c>fluidparams_t</c>, <c>public/vphysics_interface.h:1014-1024</c>; x64 layout.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FluidParams
    {
        public Vector4 Plane;
        public Vector3 Current;
        public float Damping;
        public float TorqueFactor;
        public float ViscosityFactor;
        public nint GameData;
        public byte UseAerodynamics;
        public int Contents;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint CreateFluidDelegate(nint environment, nint fluid, in FluidParams parameters);

    /// <summary>
    /// <c>floating</c> mode (B1302): a model's ragdoll in its bind pose, let go at a point of a map, as over or in its water — in the DLL beside the port.
    /// </summary>
    private static void RunFloating(TextWriter output, IReadOnlyList<string> arguments)
    {
        string model = arguments[2];

        if (ProbeInstall.Map(arguments[1]) is not { } mapPath || ProbeInstall.Game(output) is not { Archives.IsEmpty: false } game ||
            game.Archives.Read(model) is not { } modelBytes || game.Archives.Read(Path.ChangeExtension(model, ".phy")) is not { } physicsBytes ||
            (RagdollBody.Build(PhysicsModel.Read(physicsBytes), StudioBones.Read(modelBytes)) ?? RagdollBody.BuildProp(PhysicsModel.Read(physicsBytes))) is not { } ragdoll ||
            !VphysicsLibrary.TryLoad(output, out nint module))
        {
            output.WriteLine("No such map, model or game.");
            return;
        }

        CreateInterfaceDelegate createInterface =
            Marshal.GetDelegateForFunctionPointer<CreateInterfaceDelegate>(NativeLibrary.GetExport(module, "CreateInterface"));

        if (!TryCreate(output, createInterface, PhysicsVersion, out nint physics) ||
            !TryCreate(output, createInterface, CollisionVersion, out nint collision) ||
            !TryCreate(output, createInterface, SurfacePropsVersion, out nint surfaceProps))
        {
            return;
        }

        ParseRealSurfaces(game, surfaceProps);
        Vector3 at = new(Real(arguments[3]), Real(arguments[4]), Real(arguments[5]));
        Seeded seeded = new(model, ragdoll, CorpseDropProbe.Pose(ragdoll, at), File.ReadAllBytes(mapPath), game);
        MapPhysicsModel world = BspPhysicsCollision.Read(BspLumpData.Read(seeded.Map, BspHeader.Parse(seeded.Map).Lump(PhysCollideLump)))
            .First(static made => made.ModelIndex == 0);

        foreach (MapFluid fluid in MapSurfaceTable.Parse(world.Text).Fluids)
        {
            PhysicsLedgeTree? solid = world.Surfaces[fluid.Index];
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"water {fluid.Index} '{fluid.SurfaceProp}' damping {fluid.Damping} plane {fluid.Plane} round {IvpTransform.SourcePosition(solid?.MassCenter ?? default)} {solid?.Radius / IvpTransform.MetresPerInch:0}"));
        }

        int ticks = arguments.Count > 6 ? int.Parse(arguments[6], CultureInfo.InvariantCulture) : 66;
        int every = arguments.Count > 7 ? int.Parse(arguments[7], CultureInfo.InvariantCulture) : 4;
        Compare(output, new Libraries(physics, collision, surfaceProps), seeded, new Rig(ticks, every, InMap: true, static _ => true, arguments.Contains("bodies")));

        static float Real(string text) => float.Parse(text, CultureInfo.InvariantCulture);
    }

    /// <summary>The corpse — <c>RagdollCreateObjects</c> then <c>RagdollActivate</c>, <c>ragdoll_shared.cpp:178-392</c>.</summary>
    /// <returns>Its constraint group.</returns>
    private static nint BuildCorpse(nint environment, nint collision, nint surfaceProps, Seeded seeded, List<nint> bodies, Func<int, bool> joined)
    {
        byte[] file = seeded.Game.Archives.Read(Path.ChangeExtension(seeded.Model, ".phy"))!;
        nint loaded = LoadSolids(collision, file.AsSpan(PhyHeaderSize), PhysicsModel.Read(file).DeclaredSolidCount);
        nint label = Marshal.StringToHGlobalAnsi(seeded.Model);
        nint group = VCall<CreateGroupDelegate>(environment, 23)(
            environment, new GroupParams { AdditionalIterations = 0, MinErrorTicks = 15, ErrorTolerance = 3f });

        for (int index = 0; index < seeded.Body.Elements.Count; index++)
        {
            RagdollElement element = seeded.Body.Elements[index];
            ObjectParams parameters = ObjectParams.Default(element.Mass, label) with
            {
                Inertia = element.Inertia,
                Damping = element.Damping,
                RotDamping = element.RotationDamping,
                RotInertiaLimit = 0.1f,
                GameData = 1,
                Volume = element.Volume,
                DragCoefficient = element.DragCoefficient,
                EnableCollisions = false,
            };
            nint made = VCall<CreatePolyObjectDelegate>(environment, EnvironmentCreatePolyObjectSlot)(
                environment, SolidOf(loaded, index), Surface(surfaceProps, element.SurfaceProp), default, default, ref parameters);
            (Vector3 at, Quaternion turned) = seeded.Start[index];
            VCall<PositionMatrixDelegate>(made, 46)(
                made, Matrix(Vector3.Transform(Vector3.UnitX, turned), Vector3.Transform(Vector3.UnitY, turned), Vector3.Transform(Vector3.UnitZ, turned), at), 1);
            bodies.Add(made);
        }

        AddJoints(environment, collision, Marshal.PtrToStructure<VCollide>(loaded).KeyValues, seeded.Body, bodies, group, joined);

        foreach (nint body in bodies)
        {
            VCall<EnableMotionDelegate>(body, 12)(body, true);
            VCall<WakeDelegate>(body, ObjectWakeSlot)(body);
        }

        VCall<HandleDelegate>(group, 1)(group);
        return group;
    }

    /// <summary>Every <c>ragdollconstraint</c> block, read by the DLL's own parser and made — <c>RagdollAddConstraint</c>.</summary>
    private static void AddJoints(
        nint environment, nint collision, nint text, RagdollBody body, List<nint> bodies, nint group, Func<int, bool> joined)
    {
        int joint = 0;
        nint parser = VCall<HandleFromPairDelegate>(collision, 38)(collision, text);
        nint parameters = Marshal.AllocHGlobal(RagdollParamsBytes);

        while (VCall<HandleTestDelegate>(parser, 2)(parser) == 0)
        {
            string block = Marshal.PtrToStringAnsi(VCall<HandleFromDelegate>(parser, 1)(parser)) ?? string.Empty;

            if (!string.Equals(block, "ragdollconstraint", StringComparison.OrdinalIgnoreCase))
            {
                VCall<HandleDelegate>(parser, 9)(parser);
                continue;
            }

            VCall<HandleTripleDelegate>(parser, 5)(parser, parameters, 0);
            int parent = Marshal.ReadInt32(parameters, ParentIndex);
            int child = Marshal.ReadInt32(parameters, ParentIndex + 4);

            if (parent == child || parent < 0 || child < 0 || !joined(joint++))
            {
                continue;
            }

            if (Environment.GetEnvironmentVariable("TF2VPHYSICS_PROBE_TRACE_JOINTS") is not null)
            {
                Console.WriteLine($"parsed {parent}-{child}: {string.Join(" ", Enumerable.Range(0, 12).Select(at => CoreFloat(parameters, 128 + (at * 4)).ToString("0.###", CultureInfo.InvariantCulture)))} onlyAngular {Marshal.ReadByte(parameters, 176)} active {Marshal.ReadByte(parameters, 177)} clockwise {Marshal.ReadByte(parameters, 178)}");
            }

            RagdollElement element = body.Elements[child];
            RagdollAxes axes = element.AxesParentSpace;
            Marshal.Copy(Matrix(Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, Vector3.Zero), 0, parameters + ToReference, 12);
            Marshal.Copy(Matrix(axes.X, axes.Y, axes.Z, element.OriginParentSpace), 0, parameters + ToAttached, 12);
            VCall<CreateRagdollConstraintDelegate>(environment, 15)(environment, bodies[child], bodies[parent], group, parameters);
        }

        Marshal.FreeHGlobal(parameters);
    }

    /// <summary>A <c>matrix3x4_t</c> from its columns.</summary>
    private static float[] Matrix(Vector3 x, Vector3 y, Vector3 z, Vector3 at) =>
        [x.X, y.X, z.X, at.X, x.Y, y.Y, z.Y, at.Y, x.Z, y.Z, z.Z, at.Z];

    private static nint LoadSolids(nint collision, ReadOnlySpan<byte> bytes, int solids)
    {
        nint loaded = Marshal.AllocHGlobal(Marshal.SizeOf<VCollide>());
        nint buffer = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes.ToArray(), 0, buffer, bytes.Length);
        VCall<VCollideLoadDelegate>(collision, CollisionVCollideLoadSlot)(collision, loaded, solids, buffer, bytes.Length, false);
        Marshal.FreeHGlobal(buffer);
        return loaded;
    }

    private static nint SolidOf(nint loaded, int index) =>
        Marshal.ReadIntPtr(Marshal.PtrToStructure<VCollide>(loaded).Solids, index * nint.Size);

    private static int Surface(nint surfaceProps, string name)
    {
        GetSurfaceIndexDelegate find = VCall<GetSurfaceIndexDelegate>(surfaceProps, SurfacePropsGetSurfaceIndexSlot);
        int index = find(surfaceProps, name);

        return index < 0 ? find(surfaceProps, "default") : index;
    }

    /// <summary>The client's <c>IPhysicsCollisionSolver</c> for one ragdoll and a world — <c>game/client/physics.cpp:76-78</c>, <c>:200-329</c>.</summary>
    private sealed class Solver : IDisposable
    {
        private readonly Delegate[] _slots;
        private readonly nint _table;

        public Solver(List<nint> bodies, RagdollBody ragdoll, Func<nint> group)
        {
            _slots =
            [
                new ShouldCollideDelegate((_, first, second, _, _) =>
                {
                    int a = bodies.IndexOf(first);
                    int b = bodies.IndexOf(second);

                    return a < 0 || b < 0 || ragdoll.ShouldCollide(a, b) ? 1 : 0;
                }),
                new ShouldSolveDelegate((_, first, second, firstData, secondData, _) =>
                {
                    if (firstData != secondData || firstData == 0)
                    {
                        return 1;
                    }

                    if (Environment.GetEnvironmentVariable("TF2VPHYSICS_PROBE_TRACE_JOINTS") is not null)
                    {
                        Console.WriteLine($"penetration dll {bodies.IndexOf(first)}-{bodies.IndexOf(second)}");
                    }

                    VCall<HandleTripleDelegate>(group(), 6)(group(), first, second);
                    return 0;
                }),
                new ShouldFreezeDelegate((_, _) => 1),
                new MoreChecksDelegate((_, _) => 0),
                new ShouldFreezeContactsDelegate((_, _, _) => 1),
            ];

            _table = Marshal.AllocHGlobal(_slots.Length * nint.Size);
            Instance = Marshal.AllocHGlobal(nint.Size);
            Marshal.WriteIntPtr(Instance, _table);

            for (int slot = 0; slot < _slots.Length; slot++)
            {
                Marshal.WriteIntPtr(_table, slot * nint.Size, Marshal.GetFunctionPointerForDelegate(_slots[slot]));
            }
        }

        public nint Instance { get; }

        public void Dispose()
        {
            GC.KeepAlive(_slots);
            Marshal.FreeHGlobal(Instance);
            Marshal.FreeHGlobal(_table);
        }
    }
}
