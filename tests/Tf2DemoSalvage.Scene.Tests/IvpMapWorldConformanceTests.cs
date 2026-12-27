using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What of a map is in the client's physics environment.</summary>
/// <remarks>
/// <code>
/// PhysicsLevelInit (game/client/physics.cpp:163-187)
///     g_PhysWorldObject = PhysCreateWorld_Shared( GetClientWorldEntity(), modelinfo->GetVCollide(1), … );   model 1 is the world
///     staticpropmgr->CreateVPhysicsRepresentations( physenv, … );
/// </code>
/// and nothing else: `C_FuncBrush` and `C_BaseEntity` make no physics object for a brush model, which the server alone does.
/// </remarks>
public sealed class IvpMapWorldConformanceTests
{
    /// <summary>B1044: a brush entity's collide is in the lump, and no part of the client's environment.</summary>
    [Test]
    public void CollideOf_AMapWithBrushEntities_HasTheWorldsCollideAlone()
    {
        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_granary.bsp"));
        IReadOnlyList<MapPhysicsModel> all = BspPhysicsCollision.Read(BspLumpData.Read(map, BspHeader.Parse(map).Lump(29)));

        all.Count(static model => model.ModelIndex != 0).ShouldBeGreaterThan(10, "the control: its doors and brushes have collides");
        IvpMapWorld.CollideOf(map, null, NullLogger.Instance).World.Select(static model => model.ModelIndex).ShouldBe([0]);
    }

    /// <summary>
    /// A level's second client gets an environment of its own, as good as a new one: what falls in the first, and what falls in one made afresh, falls
    /// the same in it. Made afresh each time it was 90 MB on `cppl_gavle`; a copy is a tenth of that.
    /// </summary>
    [Test]
    public void Environment_AskedForAgain_IsACopyThatGoesAsANewOneDoes()
    {
        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_granary.bsp"));
        VphysicsSurfaceProps surfaces = LoosePropFixture.Silent();
        IvpMapWorld.Collide collide = IvpMapWorld.CollideOf(map, null, NullLogger.Instance);
        ClientPhysicsLevel level = ClientPhysicsLevel.Of(
            map, collide, static path => path == "models/broken.mdl" ? throw new InvalidDataException("a malformed entry") : null, surfaces, conVar: null,
            NullLogger.Instance);

        // Asked for in a frame, as a prop breaks (B1075).
        level.Model("models/broken.mdl").ShouldBeNull();

        List<Vector3> afresh = Fallen(IvpMapWorld.Factory(collide, surfaces)(0.015f));
        List<Vector3> first = Fallen(level.Environment(0.015f));
        long before = GC.GetAllocatedBytesForCurrentThread();
        IvpRagdollWorld again = level.Environment(0.015f);
        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBeLessThan(15_000_000, "the map's shapes are not made again");

        first.ShouldBe(afresh);
        Fallen(again).ShouldBe(afresh);
        afresh[^1].Z.ShouldBe(afresh[^2].Z, 0.1f, "the control: it came to lie on the map");
        afresh[^1].Z.ShouldBeLessThan(afresh[0].Z - 5f);
    }

    /// <summary>Where a can dropped over the middle of the map goes in three seconds.</summary>
    private static List<Vector3> Fallen(IvpRagdollWorld world)
    {
        RagdollBody shape = LoosePropFixture.World(LoosePropFixture.Silent()).Model(LoosePropFixture.Can)!.Body!;
        IvpRagdoll can = IvpRagdoll.CreateLoose(world, shape, new Vector3(0f, 0f, 200f), Quaternion.Identity);
        List<Vector3> places = [];
        for (int tick = 0; tick < 200; tick++)
        {
            world.Simulate(0.015f);
            places.Add(can.State()[0].Position);
        }

        return places;
    }
}
