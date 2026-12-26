using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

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
}
