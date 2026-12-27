using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

using static Tf2DemoSalvage.Scene.Tests.LoosePropFixture;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The effects a piece's own model lists, a gib's trail of blood among them (B1026), through a host.</summary>
/// <remarks>
/// <code>
/// physpropclientside.cpp:707-805   BreakModelCreateSingle: a C_PhysPropClientside of its own, InitializeAsClientEntity
/// c_baseanimating.cpp:1151, :5157  its new model's InitModelEffects, and DelayedInitModelEffects as it first simulates
/// particle_property.cpp:69-74      ~CParticleProperty: StopEmission as it is released
/// </code>
/// 58 shipped gib models list `blood_trail_red_01_goop` at their `bloodpoint` (the `model-effects` probe).
/// </remarks>
public sealed class PieceEffectsConformanceTests
{
    private const int Broken = 250, PointFollow = 4;

    private static ModelFacts Listing(string system) => new([], StaticProp: false, SequenceLoops: null)
    {
        LookupAttachment = static name => name == "bloodpoint" ? 1 : 0,
        AttachmentCount = 1,
        Effects = [new ModelEffect(system, "follow_attachment", "bloodpoint")],
    };

    /// <summary>
    /// The can's own from the level's start until it breaks, then one for each of its two shards, which last their second and the one they fade in.
    /// </summary>
    [Test]
    public void Frame_APropThatBreaks_EndsItsEffectAndStartsItsPieces()
    {
        ClientPhysicsLevel level = World(Silent(), Spawn(0f, 60f, MapClientProps.StartAsleep) with
        {
            Settings = new Content.Assets.PropSettings { Health = 1, PhysicsMode = MapClientProps.Clientside },
        });
        List<int> effecting = [];

        using DemoHost host = SyntheticEffects.Played(
            Demo(),
            now =>
            {
                ClientPhysics physics = ClientPhysics.Of(now)!;
                if (now.PlaybackTick == Broken)
                {
                    physics.Props.Blast(now, physics.Props.Props[0].Origin - new Vector3(100f, 0f, 0f), 200, 40, static (_, _) => true);
                }

                if (now.PlaybackTick is Broken - 1 or Broken + 2 or Broken + 200)
                {
                    effecting.Add(physics.Effecting.Count);
                }
            },
            () => new ClientEntityList(static _ => false, static path => path switch
            {
                Can => Listing("fuse_sparks"),
                Shard => Listing("blood_trail_red_01_goop"),
                _ => null,
            })
            {
                Physics = new ClientPhysics(() => level),
            });

        EffectDispatchFeed feed = host.Effects.Dispatches;
        feed.Created.Select(static made => made.System).ShouldBe(["fuse_sparks", "blood_trail_red_01_goop", "blood_trail_red_01_goop"]);
        feed.Created.ShouldAllBe(static made => made.DamageType == PointFollow && made.Attachment == 1 && made.Projectile != null);
        feed.Created[1].Entity.ShouldNotBe(feed.Created[2].Entity);

        int?[] stops = [.. feed.CreatedStops];
        stops[0].ShouldBe(feed.Created[1].Tick, "the frame it broke in");
        (stops[1]!.Value - feed.Created[1].Tick).ShouldBeInRange(130, 136, "two seconds");
        effecting.ShouldBe([1, 2, 0]);
    }
}
