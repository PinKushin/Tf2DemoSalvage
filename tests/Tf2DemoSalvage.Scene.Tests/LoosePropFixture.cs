using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Animation.Tests;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A map of a floor whose top is at 0 with loose props over it, and a demo to play it under.</summary>
internal static class LoosePropFixture
{
    /// <summary>The can, which bursts into two shards; a shard; and a sliver, which has no pieces of its own.</summary>
    public const string Can = "models/can.mdl", Shard = "models/shard.mdl", Sliver = "models/sliver.mdl";

    /// <summary>Half a can's side, in inches: a tenth of a metre.</summary>
    public const float Half = 3.937f;

    /// <summary>The player who swings, and his team.</summary>
    public const int Swinger = 1, Red = 2;

    private const int Mass = 10;

    /// <summary>A can the map leaves to the client.</summary>
    public static ClientPropSpawn Spawn(float x, float z, int flags = 0) => new()
    {
        Model = Can,
        Origin = new Vector3(x, 0f, z),
        SpawnFlags = flags,
        Settings = new PropSettings { PhysicsMode = MapClientProps.Clientside },
    };

    /// <summary>A demo of nine seconds with the red player far off.</summary>
    /// <param name="effects">What the server sends in it.</param>
    public static byte[] Demo(params SyntheticEffects.Effect[] effects) => Demo(600, effects);

    /// <summary>The same to a tick.</summary>
    /// <param name="last">Its last.</param>
    /// <param name="effects">What the server sends in it.</param>
    public static byte[] Demo(int last, SyntheticEffects.Effect[] effects) => SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
        [new SyntheticEffects.Placed(Swinger, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 9000f, 0f, Red))],
        [string.Empty, "Impact", "RagdollImpact"], [],
        [new SyntheticEffects.Change(last, Swinger, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_iHealth"] = PropertyValue.FromInt(1) })],
        effects));

    /// <summary>The entity a corpse of <see cref="DemoOfADeath(float, float, SyntheticEffects.Effect[])"/> is, the tick it dies at, and the tick it is gone.</summary>
    public const int Corpse = 40, Death = 250, Gone = 500;

    /// <summary>How far along y the server says a corpse left whole is, from where its player is drawn.</summary>
    public const float LagCompensated = 3000f;

    /// <summary>The dead man of it, who is not the recorder: the recorder's corpse starts with his predicted velocity instead.</summary>
    private const int Runner = 2;

    /// <summary>How many ticks he runs: past the interpolation and the 0.05 seconds his movement is measured over.</summary>
    private const int RunsFor = 30;

    /// <summary>The same nine seconds, in which a red soldier's corpse is made in the air at the origin.</summary>
    /// <param name="height">How high.</param>
    /// <param name="speed">How fast it goes along x.</param>
    /// <param name="effects">What the server sends in it.</param>
    public static byte[] DemoOfADeath(float height, float speed, params SyntheticEffects.Effect[] effects) => DemoOfADeath(height, speed, gib: false, effects);

    /// <summary>The same, blown to pieces or whole.</summary>
    /// <param name="height">How high.</param>
    /// <param name="speed">How fast it goes along x.</param>
    /// <param name="gib">`m_bGib`.</param>
    /// <param name="effects">What the server sends in it.</param>
    public static byte[] DemoOfADeath(float height, float speed, bool gib, params SyntheticEffects.Effect[] effects) =>
        DemoOfADeath(height, speed, gib, [], effects);

    /// <summary>The same, with more said of the corpse.</summary>
    /// <param name="height">How high.</param>
    /// <param name="speed">How fast it goes along x.</param>
    /// <param name="gib">`m_bGib`.</param>
    /// <param name="more">Its other numbers, by name.</param>
    /// <param name="effects">What the server sends in it.</param>
    public static byte[] DemoOfADeath(float height, float speed, bool gib, (string Name, int Value)[] more, params SyntheticEffects.Effect[] effects) =>
        DemoOfADeath(height, speed, gib, more, (Gone, EntityUpdateType.Delete), effects);

    /// <summary>The same, whose corpse goes when it is said to, for good or out of sight.</summary>
    /// <param name="height">How high.</param>
    /// <param name="speed">How fast it goes along x.</param>
    /// <param name="gib">`m_bGib`.</param>
    /// <param name="more">Its other numbers, by name.</param>
    /// <param name="goes">When it goes, and how.</param>
    /// <param name="effects">What the server sends in it.</param>
    public static byte[] DemoOfADeath(
        float height, float speed, bool gib, (string Name, int Value)[] more, (int Tick, EntityUpdateType How) goes, params SyntheticEffects.Effect[] effects) => SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
        [
            new SyntheticEffects.Placed(Swinger, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 9000f, 0f, Red)),
            new SyntheticEffects.Placed(Runner, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 9500f, 0f, Red)),
            new SyntheticEffects.Placed(
                Corpse, SyntheticEffects.RagdollClass,
                new Dictionary<string, PropertyValue>(more.Select(static one => KeyValuePair.Create(one.Name, PropertyValue.FromInt(one.Value))), StringComparer.Ordinal)
                {
                    ["m_iClass"] = PropertyValue.FromInt(3),
                    ["m_iTeam"] = PropertyValue.FromInt(Red),
                    ["m_iPlayerIndex"] = PropertyValue.FromInt(Runner),

                    // Where lag compensation had him, which places the pieces and no corpse that is left whole (B1094).
                    ["m_vecRagdollOrigin"] = PropertyValue.FromVector(0f, gib ? 0f : LagCompensated, height),

                    // The server's word has the blow in it, here upward, and moves no corpse that is left whole.
                    ["m_vecRagdollVelocity"] = PropertyValue.FromVector(speed, 0f, gib ? 0f : 900f),
                    ["m_bGib"] = PropertyValue.FromInt(gib ? 1 : 0),
                },
                EntersAt: Death),
        ],
        [string.Empty], [],
        [
            // The dead man ran so fast for his last moments, which is what his corpse goes on with (B1093).
            .. Enumerable.Range(Death - RunsFor, RunsFor + 1).Select(tick => new SyntheticEffects.Change(
                tick, Runner, SyntheticEffects.Passing(Runner, tick, speed * SyntheticEffects.Interval * (tick - Death), gib ? 9500f : 0f, gib ? 0f : height, Red))),
            new SyntheticEffects.Change(goes.Tick, Corpse, new Dictionary<string, PropertyValue>(StringComparer.Ordinal), goes.How),
            new SyntheticEffects.Change(600, Swinger, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_iHealth"] = PropertyValue.FromInt(1) }),
        ],
        effects));

    /// <summary>What every corpse is made of: the same box of flesh, on one bone.</summary>
    public static CorpseBodies Bodies()
    {
        PropModels.ModelFrames frames = CorpseFixture.Frames();
        PropModels.ModelFrames boxed = frames with
        {
            Ragdoll = RagdollBody.Build(PhysicsModel.Read(Collide("flesh", string.Empty, "bip_pelvis")), frames.Skinned!.Bones).ShouldNotBeNull(),
        };
        return new CorpseBodies { Geometry = _ => boxed, ClassModels = static () => static _ => "models/player/soldier.mdl" };
    }

    /// <summary>What every corpse is made of when it is a real ragdoll: three such boxes end to end, the middle one the pelvis, on limited joints.</summary>
    public static CorpseBodies JointedBodies()
    {
        PropModels.ModelFrames frames = CorpseFixture.Frames();
        PropModels.SkinnedModel skinned = SyntheticSkinnedModel.WithBones("bip_pelvis", "bip_spine_1", "bip_hip_r");
        PropModels.SkinnedModel standing = skinned with { Bones = [skinned.Bones[0], At(skinned.Bones[1], 10f), At(skinned.Bones[2], -10f)] };
        PropModels.ModelFrames jointed = frames with
        {
            Skinned = standing,
            Ragdoll = Jointed(standing.Bones),

            // Each box its own body's.
            Hitboxes = [[.. Enumerable.Range(0, 3).Select(static bone => new StudioHitbox(bone, 0, new Vector3(-Half), new Vector3(Half), 0x40000000))]],
        };
        return new CorpseBodies { Geometry = _ => jointed, ClassModels = static () => static _ => "models/player/soldier.mdl" };

        // Its bone stands so far over the pelvis.
        static StudioBone At(StudioBone bone, float up) =>
            bone with { Position = (0f, 0f, up), PoseToBone = new float[] { 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, -up } };
    }

    private static RagdollBody Jointed(IReadOnlyList<StudioBone> bones)
    {
        const string joints = """
            ragdollconstraint { "parent" "0" "child" "1" "xmin" "-30" "xmax" "30" "xfriction" "2" "ymin" "-20" "ymax" "20" "yfriction" "2" "zmin" "-10" "zmax" "40" "zfriction" "2" }
            ragdollconstraint { "parent" "0" "child" "2" "xmin" "-15" "xmax" "15" "xfriction" "2" "ymin" "-60" "ymax" "5" "yfriction" "2" "zmin" "0" "zmax" "0" "zfriction" "2" }
            """;
        RagdollBody made = RagdollBody.Build(PhysicsModel.Read(Collide("flesh", joints, "bip_pelvis", "bip_spine_1", "bip_hip_r")), bones).ShouldNotBeNull();
        made.Elements.Select(static element => element.ParentIndex).ShouldBe([-1, 0, 0]);
        return made;
    }

    /// <summary>That ragdoll and where its three bodies start, its pelvis here.</summary>
    /// <param name="at">Where.</param>
    public static (RagdollBody Shape, (Vector3 Position, Quaternion Orientation)[] Start) JointedAt(Vector3 at)
    {
        PropModels.ModelFrames frames = JointedBodies().Geometry(string.Empty)!;
        return (frames.Ragdoll!, [.. new[] { 0f, 10f, -10f }.Select(up => (at + new Vector3(0f, 0f, up), Quaternion.Identity))]);
    }

    /// <summary>Two surfaces of ordinary friction and no sounds: the map's and its props', and a corpse's.</summary>
    public static VphysicsSurfaceProps Silent() =>
        new([.. new[] { "default", "flesh" }.Select(static name => new VphysicsSurface(name, new SurfacePhysicsParams(0.8f, 0.25f, 0f, 0f, 0f), hasSecondFriction: false))]);

    /// <summary>The map.</summary>
    /// <param name="surfaces">The game's surfaces, all of it `default`.</param>
    /// <param name="spawns">Its props.</param>
    public static ClientPhysicsLevel World(VphysicsSurfaceProps surfaces, params ClientPropSpawn[] spawns)
    {
        PropData data = PropData.Read(static path => path == "scripts/propdata.txt"
            ? Encoding.ASCII.GetBytes("\"p\" { \"BreakableModels\" { \"Glass\" { \"models/sliver.mdl\" \"1\" \"models/none.mdl\" \"1\" } } }")
            : null);
        ClientPropModel can = Model("break { \"model\" \"shard\" \"health\" \"0\" \"fadetime\" \"1\" \"offset\" \"0 0 9\" } break { \"model\" \"shard\" \"health\" \"0\" \"fadetime\" \"0\" \"offset\" \"0 9 0\" \"multiplayer_break\" \"server\" } break { \"model\" \"shard\" \"health\" \"0\" \"fadetime\" \"1\" \"offset\" \"9 0 0\" }");
        ClientPropModel plain = Model(string.Empty);

        return new ClientPhysicsLevel(
            [.. spawns],
            path => path switch { Can => can, Shard or Sliver => plain, _ => null },
            data,
            (step, gravity) =>
            {
                IvpRagdollWorld made = new(step, new Vector3(0f, 0f, -gravity), surfaces);
                made.AddStatic(
                    IvpTestSurface.Boxes((Vector3.Zero, new Vector3(300f, 1f, 300f))), new Vector3(0f, 0f, -39.37f), surfaces.ObjectMaterial("default")!);
                return made;
            });
    }

    /// <summary>The server's word for one cvar.</summary>
    public static INetMessage Sets(string name, string value) => new SetConVarMessage([new KeyValuePair<string, string>(name, value)]);

    /// <summary>A box of ten kilograms, 0.2 metres a side, as its two files hold it.</summary>
    /// <param name="pieces">Its `break` blocks.</param>
    /// <param name="half">Half its side, in metres.</param>
    public static ClientPropModel Model(string pieces, float half = 0.1f)
    {
        byte[] collide = Collide("default", pieces, half, "can");
        return ClientPropModel.Read(
            Can, path => path.EndsWith(".phy", StringComparison.Ordinal) ? collide : new byte[420], NullLogger.Instance).ShouldNotBeNull();
    }

    /// <summary>The `.phy` of such a box for each name.</summary>
    private static byte[] Collide(string surfaceProp, string more, params string[] names) => Collide(surfaceProp, more, 0.1f, names);

    private static byte[] Collide(string surfaceProp, string more, float half, params string[] names)
    {
        byte[] surface = IvpTestSurface.Bytes((Vector3.Zero, new Vector3(half)));

        // A cube's own inertia for a kilogram, two thirds of half its side squared.
        for (int axis = 0; axis < 3; axis++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(surface.AsSpan(0x0C + (4 * axis)), 2f * half * half / 3f);
        }

        // `max_factor_surface_deviation`, how far its surface can turn toward another in 256ths of its radius: a box's corners go all the way. With
        // none IVP takes a turning one for a ball at its middle, and its corners sink.
        surface[0x1C] = byte.MaxValue;

        string solids = string.Concat(names.Select((name, index) =>
            $"solid {{ \"index\" \"{index}\" \"name\" \"{name}\" \"mass\" \"{Mass}\" \"surfaceprop\" \"{surfaceProp}\" }} "));
        return
        [
            .. BitConverter.GetBytes(16), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(names.Length), .. BitConverter.GetBytes(0),
            .. names.SelectMany(_ => (byte[])[.. BitConverter.GetBytes(surface.Length), .. surface]),
            .. Encoding.ASCII.GetBytes(solids + more + "\0"),
        ];
    }

    /// <summary>The world model of a map with a solid far off and a pool eight metres across, two and a half deep.</summary>
    /// <param name="surface">Where its water stands, in inches.</param>
    /// <param name="stuff">Its surface property.</param>
    public static MapPhysicsModel Water(float surface, string stuff = "water") => new(
        0, 2, [], string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"fluid {{ \"index\" \"1\" \"surfaceprop\" \"{stuff}\" \"damping\" \"0.01\" \"surfaceplane\" \"0 0 1 {surface}\" }}"), [])
    {
        Surfaces =
        [
            IvpTestSurface.Boxes((new Vector3(0f, 500f, 0f), new Vector3(0.5f))),
            IvpTestSurface.Boxes((new Vector3(0f, -1.25f, 0f), new Vector3(4f, 1.25f, 4f))),
        ],
    };
}
