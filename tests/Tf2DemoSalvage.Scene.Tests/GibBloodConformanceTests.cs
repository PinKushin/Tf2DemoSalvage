using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

using static Tf2DemoSalvage.Scene.Tests.LoosePropFixture;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A piece of the dead leaves blood where it touches the map: `C_PhysPropClientside::HitSurface` (`physpropclientside.cpp:149-178`, B1230).</summary>
/// <remarks>The floor's top is at 0; the piece is a box of 3.9 inches half a side, thrown from 60 up.</remarks>
public sealed class GibBloodConformanceTests
{
    /// <summary>`HasInteraction( PROPINTER_WORLD_BLOODSPLAT )` as TF2's own pieces state it, and one that states nothing.</summary>
    private const string Bloody = "mdlkeyvalue { prop_data { } world_interactions { \"onworldimpact\" \"bloodsplat\" } }";

    /// <summary>
    /// It bleeds as it lands and as it tumbles on, on the floor and never twice in a tenth of a second; and one whose model does not say so never.
    /// </summary>
    [TestCase(Bloody, true)]
    [TestCase("mdlkeyvalue { prop_data { } }", false)]
    [TestCase("", false)]
    public void Frame_APieceThatLands_BleedsWhereItTouches(string keyValues, bool bleeds)
    {
        List<(int Tick, Vector3 At)> splats = [];
        List<float> heights = [];
        using DemoHost host = Played(Level(keyValues), now =>
        {
            splats.AddRange(ClientPhysics.Of(now)!.Splats.Select(at => (now.PlaybackTick, at)));

            if (ClientPhysics.Of(now)!.Corpses.Bodies.Values.SingleOrDefault()?.Ragdoll is { } piece)
            {
                heights.Add(piece.State()[0].Position.Z);
            }
        });

        heights.Max().ShouldBeGreaterThan(30f, "the control: thrown in the air");
        heights.Min().ShouldBeLessThan(10f, "the control: it came down");
        (splats.Count > 0).ShouldBe(bleeds);

        if (!bleeds)
        {
            return;
        }

        TestContext.Out.WriteLine(string.Join("; ", splats.Select(static one => $"{one.Tick}: {one.At}")));
        splats.ShouldAllBe(static one => MathF.Abs(one.At.Z) < 1f, "on the floor");

        // `m_flTouchDelta < gpGlobals->curtime`: a tenth of a second is six ticks and two thirds.
        splats.Zip(splats.Skip(1), static (one, next) => next.Tick - one.Tick).ShouldAllBe(static apart => apart >= 7);
    }

    /// <summary>A static prop's object has no game data (`game/client/physics.cpp:187`), so nobody is told; the map's floor is the control.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Simulate_ABodyThatHears_IsToldOfTheMapAndNotOfAStaticProp(bool prop)
    {
        VphysicsSurfaceProps surfaces = Silent();
        IvpRagdollWorld world = new(SyntheticEffects.Interval, new Vector3(0f, 0f, -800f), surfaces);
        PhysicsLedgeTree floor = Animation.Tests.IvpTestSurface.Boxes((Vector3.Zero, new Vector3(300f, 1f, 300f)));

        if (prop)
        {
            world.AddStaticProps([Solid(-39.37f)], _ => new IvpStaticPropCollide(floor, "default"));
        }
        else
        {
            world.AddStatic(floor, new Vector3(0f, 0f, -39.37f), surfaces.ObjectMaterial("default")!);
        }

        RagdollBody shape = Model(string.Empty).Body!;
        IvpRagdoll hears = IvpRagdoll.CreateProp(world, shape, [(new Vector3(0f, 0f, 30f), Quaternion.Identity)]);
        IvpRagdoll deaf = IvpRagdoll.CreateProp(world, shape, [(new Vector3(100f, 0f, 30f), Quaternion.Identity)]);
        hears.HearsTouch = true;
        List<PhysicsTouch> touches = [];

        for (int tick = 0; tick < 60; tick++)
        {
            world.Simulate(SyntheticEffects.Interval);
            touches.AddRange(world.TakeTouches());
        }

        (hears.Contacts > 0, deaf.Contacts > 0).ShouldBe((true, true), "the control: both lie on it");
        (touches.Count > 0).ShouldBe(!prop);
        touches.ShouldAllBe(touch => ReferenceEquals(touch.Ragdoll, hears) && touch.Other == null);
        (touches.Count(static touch => touch.Began) - touches.Count(static touch => !touch.Began)).ShouldBe(prop ? 0 : hears.Contacts, "each contact point is told of, begun and ended");
    }

    /// <summary>
    /// `PhysicsMarkEntityAsTouched` (`physics_main_shared.cpp:944-1040`): touched again while it touches, nothing, however late; any one contact
    /// point gone ends the touch; and a second thing touched is another, held to the same tenth of a second.
    /// </summary>
    [Test]
    public void Touch_OfWhatItTouchesAlready_IsNoneUntilOnePointIsGone()
    {
        IvpRagdollWorld world = new(SyntheticEffects.Interval, Vector3.Zero, Silent());
        RagdollBody shape = Model(string.Empty).Body!;
        IvpRagdoll piece = IvpRagdoll.CreateProp(world, shape, [(Vector3.Zero, Quaternion.Identity)]);
        IvpRagdoll another = IvpRagdoll.CreateProp(world, shape, [(new Vector3(100f, 0f, 0f), Quaternion.Identity)]);
        CorpseBody body = new() { Entity = 1, Died = 0, Corpse = 1, FadeTime = 0f, Ragdoll = piece };

        Told(null, true, 1f).ShouldBeTrue("the map");
        Told(null, true, 5f).ShouldBeFalse("a second contact point of the same");
        Told(null, false, 5f).ShouldBeFalse();
        Told(null, true, 5f).ShouldBeTrue("the first point went, though the second is there");
        Told(another, true, 5.05f).ShouldBeFalse("another thing, too soon");
        Told(another, false, 6f).ShouldBeFalse();
        Told(another, true, 6f).ShouldBeTrue();
        Told(null, true, 7f).ShouldBeFalse("the map's own touch is there yet");

        bool Told(object? other, bool began, float at) => body.Touch(new PhysicsTouch(piece, other, began, Vector3.Zero), at);
    }

    /// <summary>A prop whose motion is off is static and yet no map: it is a `C_PhysPropClientside`, on which the decal finds nobody.</summary>
    [Test]
    public void Simulate_ABodyOnAFixedProp_IsToldOfThePropAndNotOfTheMap()
    {
        IvpRagdollWorld world = new(SyntheticEffects.Interval, new Vector3(0f, 0f, -800f), Silent());
        RagdollBody shape = Model(string.Empty).Body!;
        world.AddFixed(shape, Vector3.Zero, Quaternion.Identity);
        IvpRagdoll hears = IvpRagdoll.CreateProp(world, shape, [(new Vector3(0f, 0f, 20f), Quaternion.Identity)]);
        hears.HearsTouch = true;
        List<PhysicsTouch> touches = [];

        for (int tick = 0; tick < 30; tick++)
        {
            world.Simulate(SyntheticEffects.Interval);
            touches.AddRange(world.TakeTouches());
        }

        touches.ShouldNotBeEmpty();
        touches.ShouldAllBe(static touch => touch.Other != null);
    }

    /// <summary>`UTIL_ShouldShowBlood` (`util_shared.cpp:841-847`): the watcher's `violence_hblood`.</summary>
    [TestCase(null, true)]
    [TestCase("0", false)]
    public void Frame_BloodByTheWatchersSetting_IsThereOrNot(string? set, bool blood)
    {
        int splats = 0;
        using DemoHost host = Played(Level(Bloody), now => splats += ClientPhysics.Of(now)!.Splats.Count, name => name == "violence_hblood" ? set : null);

        splats.ShouldBeGreaterThan(0, "the control: it landed");
        (ClientDecals.Of(host)!.World is not null).ShouldBe(blood);
    }

    /// <summary>
    /// `UTIL_DecalTrace( &amp;tr, "Blood" )`: one of its materials on the floor there; and a host resumed in the middle of it holds what the playthrough
    /// did and bleeds on as it (D270).
    /// </summary>
    [Test]
    public void Frame_Blood_IsADecalOnTheFloorAndASeeksTheSame()
    {
        ClientPhysicsLevel level = Level(Bloody);
        DemoHost? kept = null;
        int splats = 0;
        using DemoHost played = Played(level, now =>
        {
            splats += ClientPhysics.Of(now)!.Splats.Count;
            kept ??= splats == 1 ? now.Checkpoint() : null;
        });
        using DemoHost again = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());

        while (!again.Stopped)
        {
            again.RunFrame(again.IntervalPerTick);
        }

        IReadOnlyList<PlacedDecal> placed = Placed(played);
        splats.ShouldBeGreaterThan(1, "the control: it bleeds again after the snapshot");
        placed.Select(static decal => decal.Slot).Distinct().Count().ShouldBe(splats);
        placed.ShouldAllBe(static decal => decal.Material.Name.StartsWith("decals/blood", StringComparison.Ordinal));
        Placed(again).Select(static decal => (decal.Slot, decal.Material.Name)).ShouldBe(placed.Select(static decal => (decal.Slot, decal.Material.Name)));
        GraphDifference.Of(played, again).ShouldBeEmpty();
    }

    private static List<PlacedDecal> Placed(DemoHost host)
    {
        List<PlacedDecal> placed = [];
        ClientDecals.Of(host)!.World.ShouldNotBeNull().Placed(placed);
        return placed;
    }

    /// <summary>The map of a floor, where a man is blown into one shard of these key values.</summary>
    private static ClientPhysicsLevel Level(string keyValues)
    {
        CorpseBodies whole = Bodies();
        PhysicsBreakPiece[] broken = [new(Shard, 0f, 1f)];
        ClientPhysicsLevel level = World(Silent());
        ClientPropModel shard = Model(string.Empty) with { KeyValues = Encoding.ASCII.GetBytes(keyValues) };

        return level with
        {
            Model = path => path == Shard ? shard : level.Model(path),
            Corpses = new CorpseBodies { Geometry = whole.Geometry, ClassModels = whole.ClassModels, Gibs = _ => broken },
        };
    }

    private static DemoHost Played(ClientPhysicsLevel level, Action<DemoHost> eachFrame, Func<string, string?>? conVar = null)
    {
        ClientDecalWorld floor = Floor();
        return SyntheticEffects.Played(
            DemoOfADeath(60f, 100f, gib: true),
            eachFrame,
            () => new ClientEntityList(static _ => false)
            {
                ClientConVars = conVar, Physics = new ClientPhysics(() => level), ClientDecals = new ClientDecals(() => floor),
            });
    }

    private static BspStaticProp Solid(float z) => new("models/floor.mdl", 0f, 0f, z, 0f, 0f, 0f, 1f, Solid: 6);

    /// <summary>A floor to mark, 2048 units a side.</summary>
    private static ClientDecalWorld Floor()
    {
        Vector3[] corners = [new(-1024f, -1024f, 0f), new(1024f, -1024f, 0f), new(1024f, 1024f, 0f), new(-1024f, 1024f, 0f)];
        Vector4 s = new(1f, 0f, 0f, 0f);
        Vector4 t = new(0f, -1f, 0f, 0f);
        ((int, int) mins, (int, int) extents) = DecalFace.ExtentsOf(corners, s, t);
        DecalFace face = new(0, corners, Vector3.UnitZ, 0f, s, t, mins, extents, true, false, false, default);

        return new ClientDecalWorld(
            new DecalWorld([new DecalNode(-1, -2, Vector3.UnitZ, 0f, 0, 1)], [Array.Empty<int>(), Array.Empty<int>()], [face]),
            new ImpactDecals(
                DecalEmitters.Parse(Encoding.UTF8.GetBytes("\"Blood\" { \"decals/blood1\" \"1\" \"decals/blood2\" \"1\" \"decals/blood3\" \"1\" }")),
                new DecalMaterials(
                    static path => path.StartsWith("materials/decals/", StringComparison.Ordinal)
                        ? Encoding.UTF8.GetBytes("\"LightmappedGeneric\" { \"$basetexture\" \"decals/any\" }")
                        : null,
                    static _ => (16, 16)),
                [new BspTexinfo(SurfaceProperties.None, 0)],
                ['C']),
            new DecalAssets(new Dictionary<string, int>(), [], [], new Dictionary<int, PlacedProp>()),
            null, null, new StubAppearance(), 2048, 50);
    }
}
