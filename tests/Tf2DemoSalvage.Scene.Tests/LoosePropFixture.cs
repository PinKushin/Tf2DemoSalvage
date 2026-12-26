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

    /// <summary>The entity a corpse of <see cref="DemoOfADeath"/> is, the tick it dies at, and the tick it is gone.</summary>
    public const int Corpse = 40, Death = 250, Gone = 500;

    /// <summary>The same nine seconds, in which a red soldier's corpse is made in the air at the origin.</summary>
    /// <param name="height">How high.</param>
    /// <param name="speed">How fast it goes along x.</param>
    public static byte[] DemoOfADeath(float height, float speed) => SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
        [
            new SyntheticEffects.Placed(Swinger, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 9000f, 0f, Red)),
            new SyntheticEffects.Placed(
                Corpse, SyntheticEffects.RagdollClass,
                new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_iClass"] = PropertyValue.FromInt(3),
                    ["m_iTeam"] = PropertyValue.FromInt(Red),
                    ["m_iPlayerIndex"] = PropertyValue.FromInt(Swinger),
                    ["m_vecRagdollOrigin"] = PropertyValue.FromVector(0f, 0f, height),
                    ["m_vecRagdollVelocity"] = PropertyValue.FromVector(speed, 0f, 0f),
                },
                EntersAt: Death),
        ],
        [string.Empty], [],
        [
            new SyntheticEffects.Change(Gone, Corpse, new Dictionary<string, PropertyValue>(StringComparer.Ordinal), EntityUpdateType.Delete),
            new SyntheticEffects.Change(600, Swinger, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_iHealth"] = PropertyValue.FromInt(1) }),
        ]));

    /// <summary>What every corpse is made of: the same box of flesh, on one bone.</summary>
    public static CorpseBodies Bodies()
    {
        PropModels.ModelFrames frames = CorpseFixture.Frames();
        PropModels.ModelFrames boxed = frames with
        {
            Ragdoll = RagdollBody.Build(PhysicsModel.Read(Collide("bip_pelvis", "flesh", string.Empty)), frames.Skinned!.Bones).ShouldNotBeNull(),
        };
        return new CorpseBodies { Geometry = _ => boxed, ClassModels = static () => static _ => "models/player/soldier.mdl" };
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
            step =>
            {
                IvpRagdollWorld made = new(step, new Vector3(0f, 0f, -800f), surfaces);
                made.AddStatic(
                    IvpTestSurface.Boxes((Vector3.Zero, new Vector3(300f, 1f, 300f))), new Vector3(0f, 0f, -39.37f), surfaces.ObjectMaterial("default")!);
                return made;
            });
    }

    /// <summary>A box of ten kilograms, 0.2 metres a side, as its two files hold it.</summary>
    private static ClientPropModel Model(string pieces)
    {
        byte[] collide = Collide("can", "default", pieces);
        return ClientPropModel.Read(
            Can, path => path.EndsWith(".phy", StringComparison.Ordinal) ? collide : new byte[420], NullLogger.Instance).ShouldNotBeNull();
    }

    /// <summary>That box's `.phy`.</summary>
    private static byte[] Collide(string name, string surfaceProp, string pieces)
    {
        byte[] surface = IvpTestSurface.Bytes((Vector3.Zero, new Vector3(0.1f)));

        // A cube's own inertia for a kilogram, two thirds of half its side squared.
        for (int axis = 0; axis < 3; axis++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(surface.AsSpan(0x0C + (4 * axis)), 0.02f / 3f);
        }

        // `max_factor_surface_deviation`, how far its surface can turn toward another in 256ths of its radius: a box's corners go all the way. With
        // none IVP takes a turning one for a ball at its middle, and its corners sink.
        surface[0x1C] = byte.MaxValue;

        byte[] text = Encoding.ASCII.GetBytes($"solid {{ \"index\" \"0\" \"name\" \"{name}\" \"mass\" \"{Mass}\" \"surfaceprop\" \"{surfaceProp}\" }} {pieces}\0");
        byte[] collide = new byte[20 + surface.Length + text.Length];
        BinaryPrimitives.WriteInt32LittleEndian(collide, 16);
        BinaryPrimitives.WriteInt32LittleEndian(collide.AsSpan(8), 1);
        BinaryPrimitives.WriteInt32LittleEndian(collide.AsSpan(16), surface.Length);
        surface.CopyTo(collide, 20);
        text.CopyTo(collide, 20 + surface.Length);
        return collide;
    }
}
