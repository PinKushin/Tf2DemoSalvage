using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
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

    /// <summary>
    /// A corpse's piece has its trail from where and as it was thrown, following it or not, and a host resumed from a snapshot goes on as the
    /// playthrough did: from before the death, while the piece trails, and as it is gone (D270).
    /// </summary>
    [TestCase("follow_attachment", Death - 5)]
    [TestCase("follow_attachment", Death + 20)]
    [TestCase("start_at_origin", Death + 20)]
    [TestCase("follow_attachment", Death + 150)]
    public void FromCheckpoint_ACorpsesGib_TrailsAsThePlaythroughDid(string attachType, int at)
    {
        CorpseBodies whole = Bodies();
        PhysicsBreakPiece[] broken = [new(Shard, 0f, 1f)];
        CorpseBodies gibbed = new() { Geometry = whole.Geometry, ClassModels = whole.ClassModels, Gibs = _ => broken };
        ClientPhysicsLevel level = World(Silent()) with { Corpses = gibbed };
        DemoHost? kept = null;
        List<object> seen = [], resumed = [];
        List<Vector3> origins = [];

        using DemoHost played = SyntheticEffects.Played(
            DemoOfADeath(60f, 0f, gib: true),
            now =>
            {
                if (kept is not null)
                {
                    seen.AddRange(Seen(now));
                    origins.AddRange(ClientPhysics.Of(now)!.Effecting.Values.Select(static piece => new Vector3(piece.Origin[0], piece.Origin[1], piece.Origin[2])));
                }

                kept ??= now.PlaybackTick == at ? now.Checkpoint() : null;
            },
            () => new ClientEntityList(static _ => false, path => path == Shard
                ? Listing("blood_trail_red_01_goop") with { Effects = [new ModelEffect("blood_trail_red_01_goop", attachType, "bloodpoint")] }
                : null)
            {
                Physics = new ClientPhysics(() => level),
            });
        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
            resumed.AddRange(Seen(again));
        }

        SceneEffectDispatch made = played.Effects.Dispatches.Created.ShouldHaveSingleItem();
        made.Tick.ShouldBeInRange(Death, Death + 1);
        (seen.Count > 50).ShouldBe(at < Death + 100, "the control: it trails for frames yet, or is gone");
        resumed.ShouldBe(seen);
        again.Effects.Dispatches.Created.ShouldBe(played.Effects.Dispatches.Created);
        again.Effects.Dispatches.CreatedStops.ShouldBe(played.Effects.Dispatches.CreatedStops);
        again.Digest().ShouldBe(played.Digest());

        // What an effect that does not follow it is placed at (`GetAbsOrigin`): where it was thrown.
        (float x, float y, float z) = made.Projectile is { } from ? (from.X, from.Y, from.Z) : made.Origin;
        (made.Projectile is null).ShouldBe(attachType == "start_at_origin");
        z.ShouldBeGreaterThan(30f, "thrown in the air");
        origins.ShouldAllBe(origin => origin == new Vector3(x, y, z));
    }

    /// <summary>
    /// A building's own effect and its damage's, from a snapshot after both began to where a packet mends it and one takes it away: as the
    /// playthrough had them (D270; B1026, B1043).
    /// </summary>
    [Test]
    public void FromCheckpoint_ADamagedBuilding_KeepsAndEndsItsEffectsAsThePlaythroughDid()
    {
        const int Building = 50;
        static SyntheticEffects.Change Health(int tick, int health) =>
            new(tick, Building, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { ["m_iHealth"] = PropertyValue.FromInt(health) });
        byte[] demo = SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
            [
                new SyntheticEffects.Placed(Building, SyntheticEffects.SolidClass, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
                {
                    ["m_nModelIndex"] = PropertyValue.FromInt(2),
                    ["m_iHealth"] = PropertyValue.FromInt(150),
                    ["m_iMaxHealth"] = PropertyValue.FromInt(150),
                }),
            ],
            [string.Empty], [],
            [
                Health(100, 30), Health(200, 150), Health(250, 60),
                new SyntheticEffects.Change(300, Building, new Dictionary<string, PropertyValue>(StringComparer.Ordinal), EntityUpdateType.Delete),
            ]));
        DemoHost? kept = null;

        using DemoHost played = SyntheticEffects.Played(
            demo,
            now => kept ??= now.PlaybackTick == 150 ? now.Checkpoint() : null,
            static () => new ClientEntityList(static _ => false, static path => path == "models/solid.mdl" ? Listing("fuse_sparks") : null));
        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());
        again.Effects.Dispatches.Created.Count.ShouldBe(2, "the control: both began before it");
        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
        }

        EffectDispatchFeed feed = played.Effects.Dispatches;
        feed.Created.Select(static made => made.System).ShouldBe(["fuse_sparks", "dispenserdamage_4", "dispenserdamage_3"]);
        feed.CreatedStops.ShouldAllBe(static stop => stop != null);
        again.Effects.Dispatches.Created.ShouldBe(feed.Created);
        again.Effects.Dispatches.CreatedStops.ShouldBe(feed.CreatedStops);
        again.Digest().ShouldBe(played.Digest());
    }

    /// <summary>What trails in a frame, and how it was thrown.</summary>
    private static IEnumerable<object> Seen(DemoHost now) => ClientPhysics.Of(now)!.Effecting.Values.Select(static piece =>
        (object)(piece.Index, piece.Created, new Vector3(piece.Origin[0], piece.Origin[1], piece.Origin[2]), new Vector3(piece.Angles[0], piece.Angles[1], piece.Angles[2])));
}
