using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// <see cref="ClientDecals"/>: every decal is placed by the host in the frame its event fires, held by the host, and wiped
/// and handed on where the engine does it (D283 group G; the engine's sites are in the class's own remarks).
/// </summary>
/// <remarks>
/// A shooter 100 units along +x of a victim at the origin, over a wall: a slab whose face is the plane x = 0, with one
/// decal face on it, 512 units square from the origin in +y and +z. The one player model has a bone at its owner's origin, a
/// hitbox ten units about it between heights 30 and 50, and a triangle facing +x at height 40. Bullets and the server's
/// impacts travel along −x; a victim takes his at height 40, and the wall its own at (100, 100).
/// </remarks>
public sealed class ClientDecalsConformanceTests
{
    private const int Red = 2;
    private const int Blue = 3;
    private const int Shooter = 1;
    private const int Victim = 2;
    private const int Rules = 40;
    private const int Resource = 41;
    private const int Corpse = 42;
    private const int Flesh = 1;
    private const int BloodMaterial = 5;
    private const int HoleMaterial = 6;
    private const int Prop = 4;

    private static readonly HitscanTracers Tracing = new(static path =>
        string.Equals(path, "scripts/" + TfWeaponAliases.Of(0) + ".txt", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes("WeaponData\n{\n\"BulletsPerShot\"\t\"1\"\n\"Range\"\t\"1000\"\n}\n")
            : null);

    private static Dictionary<string, PropertyValue> Values(params (string Name, PropertyValue Value)[] values) =>
        values.ToDictionary(static one => one.Name, static one => one.Value, StringComparer.Ordinal);

    private static PropertyValue Int(int value) => PropertyValue.FromInt(value);

    private static SyntheticEffects.Placed Standing(int entity, float x, int team, params (string Name, PropertyValue Value)[] more)
    {
        Dictionary<string, PropertyValue> values = new(SyntheticEffects.Standing(x, 0f, 0f, team), StringComparer.Ordinal)
        {
            ["m_iHealth"] = Int(100),
        };

        foreach ((string name, PropertyValue value) in more)
        {
            values[name] = value;
        }

        return new SyntheticEffects.Placed(entity, SyntheticEffects.PlayerClass, values);
    }

    /// <summary>The player resource: every man is a scout, whose full health is 150.</summary>
    private static readonly SyntheticEffects.Placed Scouts = new(
        Resource,
        SyntheticEffects.ResourceClass,
        Values(
            ("m_iPlayerClass.001", Int(1)), ("m_iPlayerClass.002", Int(1)),
            ("m_iMaxHealth.001", Int(150)), ("m_iMaxHealth.002", Int(150))));

    /// <summary>The server's impact on the victim, by the shooter's team's damage bits.</summary>
    private static SyntheticEffects.Effect Impact(int tick, int damage = Red, float height = 40f) =>
        new(tick, "CTEEffectDispatch", Values(
            ("m_iEffectName", Int(1)), ("entindex", Int(Victim)), ("m_nSurfaceProp", Int(Flesh + 1)), ("m_nDamageType", Int(damage)),
            ("m_vOrigin[0]", PropertyValue.FromFloat(10f)), ("m_vOrigin[2]", PropertyValue.FromFloat(height)),
            ("m_vStart[0]", PropertyValue.FromFloat(100f)), ("m_vStart[2]", PropertyValue.FromFloat(height))));

    /// <summary>The server's impact on the wall, or on static prop <see cref="Prop"/>, whose number is the hitbox less one.</summary>
    private static SyntheticEffects.Effect WallImpact(int tick, float y, bool prop = false) =>
        new(tick, "CTEEffectDispatch", Values(
            ("m_iEffectName", Int(1)), ("m_nHitBox", Int(prop ? Prop + 1 : 0)), ("m_nSurfaceProp", Int(1)),
            ("m_vOrigin[1]", PropertyValue.FromFloat(y)), ("m_vOrigin[2]", PropertyValue.FromFloat(100f)),
            ("m_vStart[0]", PropertyValue.FromFloat(100f)), ("m_vStart[1]", PropertyValue.FromFloat(y)),
            ("m_vStart[2]", PropertyValue.FromFloat(100f))));

    /// <summary>`C_TEWorldDecal`, of the decal at index 1.</summary>
    private static SyntheticEffects.Effect WorldDecal(int tick, float y) =>
        new(tick, DecalFeed.WorldClassName, Values(("m_vecOrigin", PropertyValue.FromVector(0f, y, 100f)), ("m_nIndex", Int(1))));

    private static SyntheticEffects.Effect EntityDecal(int tick, int entity, int hitbox) =>
        new(tick, DecalFeed.EntityClassName, Values(
            ("m_vecOrigin", PropertyValue.FromVector(0f, 100f, 100f)), ("m_nIndex", Int(1)), ("m_nEntity", Int(entity)),
            ("m_nHitbox", Int(hitbox))));

    /// <summary>The client's own bullet along −x from the shooter's side.</summary>
    private static SyntheticEffects.Effect Shot(int tick, float y = 0f, float z = 40f) =>
        new(tick, "CTEFireBullets", Values(
            ("m_vecOrigin", PropertyValue.FromVector(100f, y, z)), ("m_vecAngles[1]", PropertyValue.FromFloat(180f)),
            ("m_iPlayer", Int(Shooter - 1))));

    private static PropModels.ModelFrames Model() =>
        new(
            [
                new PropVertex[]
                {
                    new(0f, 2f, 40f, 0f, 0f, 3, NormalX: 1f, NormalZ: 0f),
                    new(0f, 0f, 42f, 0f, 0f, 3, NormalX: 1f, NormalZ: 0f),
                    new(0f, -2f, 38f, 0f, 0f, 3, NormalX: 1f, NormalZ: 0f),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"),
            Hitboxes: [[new StudioHitbox(0, 0, new Vector3(-10f, -10f, 30f), new Vector3(10f, 10f, 50f), 0x40000000)]]);

    /// <summary>
    /// Everything at x ≥ 0 is an empty leaf; behind it a leaf of these contents holds a solid brush from <paramref name="face"/>
    /// to x = −8.
    /// </summary>
    private static MapLevel Level(float face = 0f, int contents = 0)
    {
        byte[] planes = new byte[60];
        Plane(planes, 0, 1f, face);
        Plane(planes, 1, -1f, 8f);
        Plane(planes, 2, 1f, 0f);

        byte[] nodes = new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(0), 2);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(4), -1);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(8), -2);

        byte[] leaves = new byte[64];
        BinaryPrimitives.WriteInt32LittleEndian(leaves.AsSpan(32), contents);
        BinaryPrimitives.WriteUInt16LittleEndian(leaves.AsSpan(32 + 26), 1);

        byte[] brushes = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(8), 0x1);

        byte[] sides = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(sides.AsSpan(8), 1);

        return new MapLevel(
            null, null, null, new Dictionary<int, string>(),
            BspLeafTree.FromCollisionLumps(nodes, planes, leaves, new byte[2], brushes, sides),
            null, null, [], [], [], [], null, new VertexNormals([], []));
    }

    private static void Plane(byte[] planes, int index, float x, float distance)
    {
        BinaryPrimitives.WriteSingleLittleEndian(planes.AsSpan(index * 20), x);
        BinaryPrimitives.WriteSingleLittleEndian(planes.AsSpan((index * 20) + 12), distance);
    }

    private static readonly VphysicsSurfaceProps Surfaces = ParseSurfaces();

    private static VphysicsSurfaceProps ParseSurfaces()
    {
        VphysicsSurfaceProps props = new([]);
        props.ParseSurfaceData(Encoding.Latin1.GetBytes("\"default\" { } \"flesh\" { }"));
        return props;
    }

    private static readonly ImpactDecals Impacts = Decals(string.Empty);

    private static ImpactDecals Decals(string more) => new(
        DecalEmitters.Parse(Encoding.UTF8.GetBytes("""
            "TranslationData" { "-" "" "C" "Impact.Concrete" "F" "Impact.Flesh" }
            "Impact.Concrete" { "decals/concrete/shot1" "1" }
            "Impact.Flesh" { "decals/flesh/blood1" "1" }
            """)),
        new DecalMaterials(
            path => path.StartsWith("materials/decals/", StringComparison.Ordinal)
                ? Encoding.UTF8.GetBytes("\"LightmappedGeneric\" { \"$basetexture\" \"decals/any\" " + more + " }")
                : null,
            static _ => (64, 64)),
        [new BspTexinfo(SurfaceProperties.None, 0)],
        ['C'],
        static surfaceProp => surfaceProp == Flesh ? 'F' : 'C');

    /// <summary>The prop is one triangle facing +x on the wall about (100, 100).</summary>
    private static ClientDecalWorld World(
        int perModel = 50, bool blood = true, PropModels.ModelFrames? model = null, IPlayerAppearance? appearance = null)
    {
        Dictionary<string, int> materials = new(StringComparer.OrdinalIgnoreCase) { [SyntheticEffects.DecalName] = HoleMaterial };

        if (blood)
        {
            materials["decals/flesh/blood1"] = BloodMaterial;
        }

        PropShape triangle = new(
            [new Vector3(0f, 102f, 100f), new Vector3(0f, 100f, 102f), new Vector3(0f, 98f, 98f)],
            [Vector3.UnitX, Vector3.UnitX, Vector3.UnitX]);

        return new ClientDecalWorld(
            WorldDecalsConformanceTests.Wall(),
            Impacts,
            new DecalAssets(
                materials, [], [], new Dictionary<int, PlacedProp> { [Prop] = new PlacedProp(triangle, PropTransform.Identity) }),
            Surfaces,
            new HostBodies(_ => model ?? Model()),
            appearance ?? new StubAppearance(),
            2048,
            perModel);
    }

    /// <summary>A shooter and a victim, and what else the case needs, played to the end.</summary>
    private static DemoHost Played(
        SyntheticEffects.Effect[] effects,
        SyntheticEffects.Change[]? changes = null,
        SyntheticEffects.Placed[]? more = null,
        SyntheticEffects.Placed? victim = null,
        Func<ClientDecalWorld?>? world = null,
        MapLevel? level = null,
        Action<DemoHost>? eachFrame = null,
        PropModels.ModelFrames? model = null,
        IvpStaticPropCollide? collide = null,
        INetMessage[]? signon = null)
    {
        ShotWorld shots = new(level ?? Level(), Tracing, [new BspTexinfo(SurfaceProperties.None, 0)])
        {
            Bodies = new HostBodies(_ => model ?? Model()),
            Collide = _ => collide,
        };
        ClientDecalWorld at = World(model: model) with { Shots = shots };
        StubAppearance appearance = new();

        byte[] demo = SyntheticEffects.Demo(
            [Standing(Shooter, 100f, Red), victim ?? Standing(Victim, 0f, Blue), Scouts, .. more ?? []],
            [string.Empty, "Impact"], [], changes ?? [], effects);

        return SyntheticEffects.Played(
            signon is null ? demo : SyntheticEffects.Saying(demo, signon),
            eachFrame,
            () => new ClientEntityList(_ => false)
            {
                TempEntities = new ClientShots(() => shots, () => appearance),
                ClientDecals = new ClientDecals(world ?? (() => at)),
            });
    }

    private static ClientDecals DecalsOf(DemoHost host) => ClientDecals.Of(host).ShouldNotBeNull();

    private static SyntheticEffects.Change Update(int tick, params (string Name, PropertyValue Value)[] values) =>
        new(tick, Victim, Values(values));

    /// <summary>The materials of the wall's decals in the order their slots were taken.</summary>
    private static float[] WallHeld(ClientDecals decals)
    {
        List<PlacedDecal> placed = [];
        decals.World.ShouldNotBeNull().Placed(placed);

        return [.. placed.OrderBy(static one => one.Slot).Select(static one => MathF.Round(one.Polygon.Average(static at => at.Position.Y)))];
    }

    /// <remarks>
    /// `ImpactCallback` places it as the event fires, so a frame that fired it ends holding it: never a frame later, when a
    /// drawn frame happened to ask.
    /// </remarks>
    [Test]
    public void Frame_AServerImpactOnAnEnemy_IsOnHisModelInTheFrameItFired()
    {
        List<(int Fired, int Held)> frames = [];

        using DemoHost host = Played(
            [Impact(100)],
            eachFrame: at => frames.Add((at.Effects.Dispatches.All.Count, ClientDecals.Of(at)?.Models.Count ?? 0)));

        frames.Distinct().ShouldBe([(0, 0), (1, 1)]);
        ModelDecals models = DecalsOf(host).Models;
        models.PerModel.ShouldBe(50, "r_maxmodeldecal");
        models.For(Victim).ShouldNotBeNull().Batches.ShouldHaveSingleItem().MaterialIndex.ShouldBe(BloodMaterial);
        DecalsOf(host).Refusals.ShouldBeEmpty();
    }

    /// <remarks>The gates of `ImpactCallback` and `C_TFPlayer::AddDecal`; the control is the test above, whose victim stands so.</remarks>
    [TestCase("DT_BaseEntity.m_iTeamNum", Red, "same team", TestName = "Frame_AnImpactFromHisOwnTeam_LeavesNothing")]
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Stealthed, Hidden, TestName = "Frame_AnImpactOnACloakedSpy_LeavesNothing")]
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Disguised, Hidden, TestName = "Frame_AnImpactOnADisguisedSpy_LeavesNothing")]
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Invulnerable, "invulnerable", TestName = "Frame_AnImpactOnAnUberchargedPlayer_LeavesNothing")]
    [TestCase("m_bIsMiniBoss", 1, Hidden, TestName = "Frame_AnImpactOnAGiant_LeavesNothing")]
    public void Frame_AnImpactOnAPlayerTheEngineRefuses_LeavesNothing(string field, int value, string why)
    {
        using DemoHost host = Played([Impact(100)], victim: Standing(Victim, 0f, Blue, (field, Int(value))));

        DecalsOf(host).Models.Count.ShouldBe(0);
        DecalsOf(host).Refusals.ShouldBe(new Dictionary<string, int> { [why] = 1 });
    }

    private const string Hidden = "stealthed, disguised or a giant";

    /// <remarks>
    /// B964: `g_pEffects->Ricochet` at the impact's end, back along the shot (`c_tf_player.cpp:7900-7906`), for a decal `Impact`
    /// did not skip (`fx_impact.cpp:136-156`), as a truce skips flesh.
    /// </remarks>
    [TestCase(1 << PlayerConditions.Invulnerable, 0, 1)]
    [TestCase(1 << PlayerConditions.Invulnerable, 1, 0, TestName = "Frame_AnImpactOnAnUberchargedPlayerInATruce_ThrowsNoRicochet")]
    [TestCase(0, 0, 0, TestName = "Frame_AnImpactOnAPlayerWithNoUbercharge_ThrowsNoRicochet")]
    public void Frame_AnImpactOnAnUberchargedPlayer_ThrowsARicochet(int condition, int truce, int sparks)
    {
        using DemoHost host = Played(
            [Impact(100)],
            more: [new SyntheticEffects.Placed(Rules, SyntheticEffects.RulesClass, Values(("m_bTruceActive", Int(truce))))],
            victim: Standing(Victim, 0f, Blue, ("m_nPlayerCond", Int(condition))));

        host.Effects.Sparks.All.ShouldBe(
            Enumerable.Repeat(new SceneSpark(host.Effects.Dispatches.All[0].Tick, SparkKind.Ricochet, (10f, 0f, 40f), (1f, 0f, 0f), 0, 0), sparks));
    }

    private const int Building = 60;

    /// <summary>A building beside the victim's line, before the wall: its hitbox and triangle are the players' model's.</summary>
    private static SyntheticEffects.Placed Built(int team) => new(
        Building,
        SyntheticEffects.SolidClass,
        Values(
            ("m_nModelIndex", Int(2)), ("m_vecOrigin", PropertyValue.FromVector(20f, 200f, 0f)), ("DT_BaseEntity.m_iTeamNum", Int(team)),
            ("m_vecMins", PropertyValue.FromVector(-30f, -30f, 0f)), ("m_vecMaxs", PropertyValue.FromVector(30f, 30f, 60f)),
            ("m_nSolidType", Int(2)), ("m_iHealth", Int(100)), ("m_iMaxHealth", Int(150))));

    /// <remarks>B964: `C_BaseEntity::AddDecal` puts it on the building's own model, and nothing on the wall behind; a teammate's takes none.</remarks>
    [TestCase(Blue, 1)]
    [TestCase(Red, 0, TestName = "Frame_AShotAtAFriendlyBuilding_LeavesNothing")]
    public void Frame_AShotAtABuilding_IsOnTheBuildingsModelAlone(int team, int held)
    {
        using DemoHost host = Played([Shot(100, y: 200f)], more: [Built(team)]);

        DecalsOf(host).Models.Holds(Building).ShouldBe(held == 1);
        DecalsOf(host).Models.Count.ShouldBe(held);
        (DecalsOf(host).World?.Count ?? 0).ShouldBe(0);
    }

    /// <summary>The players' model with its triangle again, <paramref name="depth"/> behind it.</summary>
    private static PropModels.ModelFrames Layered(float depth)
    {
        PropModels.ModelFrames one = Model();
        return one with { Geometry = [[.. one.Geometry[0], .. one.Geometry[0].Select(corner => corner with { X = corner.X - depth })]] };
    }

    /// <summary>A vcollide ten about an entity in x and y, between heights 30 and 50; its axes are the physics' own, in meters.</summary>
    private static IvpStaticPropCollide Block(float aside = 0f)
    {
        const float Meter = 39.37008f;
        List<Vector3> points = [];

        foreach (float along in new[] { -10f, 10f })
        {
            foreach (float height in new[] { 30f, 50f })
            {
                foreach (float across in new[] { -10f, 10f })
                {
                    points.Add(new Vector3(along, -height, across + aside) / Meter);
                }
            }
        }

        (int, int, int)[] triangles =
        [
            (0, 1, 3), (0, 3, 2), (4, 5, 7), (4, 7, 6), (0, 1, 5), (0, 5, 4), (2, 3, 7), (2, 7, 6), (0, 2, 6), (0, 6, 4), (1, 3, 7), (1, 7, 5),
        ];

        return new IvpStaticPropCollide(
            PhysicsLedgeTree.ForLedge(new PhysicsLedge(points, triangles, [], [], [], new Vector3(0f, -40f, aside) / Meter, 1.1f)), "metal");
    }

    /// <summary>A building as <see cref="Built"/>, of a solid type.</summary>
    private static SyntheticEffects.Placed BuiltOf(int type)
    {
        SyntheticEffects.Placed built = Built(Blue);
        return built with { Values = new Dictionary<string, PropertyValue>(built.Values, StringComparer.Ordinal) { ["m_nSolidType"] = Int(type) } };
    }

    /// <summary>The server's impact on the building, down the client's own bullet's line.</summary>
    private static SyntheticEffects.Effect BuildingImpact(int tick)
    {
        SyntheticEffects.Effect impact = Impact(tick);
        return impact with
        {
            Values = new Dictionary<string, PropertyValue>(impact.Values, StringComparer.Ordinal)
            {
                ["entindex"] = Int(Building), ["m_vOrigin[0]"] = PropertyValue.FromFloat(30f), ["m_vOrigin[1]"] = PropertyValue.FromFloat(200f),
                ["m_vStart[1]"] = PropertyValue.FromFloat(200f), ["m_nDamageType"] = Int(Red),
            },
        };
    }

    /// <remarks>
    /// `AddStudioDecal` (`c_baseentity.cpp:3640-3654`): on a `SOLID_VPHYSICS` entity the decal goes one unit into the face its
    /// vcollide gives, and takes nothing deeper than its own radius, 32; on any other it goes down the shot's ray and marks what is
    /// behind as well. The model has a second triangle 50 behind its first. The client's bullet and the server's impact alike.
    /// </remarks>
    [TestCase(6, false, 1)]
    [TestCase(6, true, 1)]
    [TestCase(2, false, 2)]
    [TestCase(2, true, 2)]
    public void Frame_AHitOnABuildingTwoLayersDeep_MarksTheSecondOnlyOffAVcollide(int type, bool server, int layers)
    {
        using DemoHost host = Played(
            [server ? BuildingImpact(100) : Shot(100, y: 200f)], more: [BuiltOf(type)], model: Layered(50f), collide: Block());

        int[] marked = [.. DecalsOf(host).Models.For(Building).ShouldNotBeNull().Vertices.Select(static at => (int)MathF.Round(at.X)).Distinct()];
        marked.Length.ShouldBe(layers, string.Join(" ", marked));
    }

    /// <remarks>
    /// `if ( tr.fraction == 1.0f ) return;`: a `SOLID_VPHYSICS` entity whose vcollide the ray misses takes none, its hitbox struck
    /// or not. The vcollide is ten wide and moved forty aside; the test above, the same one in the way, is the control.
    /// </remarks>
    [Test]
    public void Frame_AServerImpactPastABuildingsVcollide_LeavesNothing()
    {
        using DemoHost host = Played([BuildingImpact(100)], more: [BuiltOf(6)], collide: Block(aside: 40f));

        DecalsOf(host).Models.Count.ShouldBe(0);
        DecalsOf(host).Refusals.ShouldBe(new Dictionary<string, int> { ["the ray misses the entity"] = 1 });
    }

    /// <remarks>`DamageDecal` answers nothing for `kRenderTransAlpha` (`baseentity_shared.cpp:708`): a building placed so takes no mark.</remarks>
    [TestCase(RenderModes.Normal, 1)]
    [TestCase(RenderModes.TransAlpha, 0)]
    public void Frame_AShotAtABuildingOfARenderMode_IsTheModesToTake(int mode, int held)
    {
        SyntheticEffects.Placed built = Built(Blue);
        built = built with { Values = new Dictionary<string, PropertyValue>(built.Values, StringComparer.Ordinal) { ["m_nRenderMode"] = Int(mode) } };

        using DemoHost host = Played([Shot(100, y: 200f)], more: [built]);

        DecalsOf(host).Models.Count.ShouldBe(held);
    }

    /// <remarks>
    /// `0x180202670`: a static prop an impact traced is marked from the face it was struck on and no deeper than the decal's radius,
    /// and an event's decal, untraced, goes down its own ray through both of the prop's triangles, 50 apart.
    /// </remarks>
    [TestCase(false, 1)]
    [TestCase(true, 2)]
    public void Frame_AStaticPropTwoLayersDeep_IsMarkedThroughOnlyByAnEvent(bool cast, int layers)
    {
        PropShape two = new(
            [
                new(0f, 102f, 100f), new(0f, 100f, 102f), new(0f, 98f, 98f),
                new(-50f, 102f, 100f), new(-50f, 100f, 102f), new(-50f, 98f, 98f),
            ],
            [.. Enumerable.Repeat(Vector3.UnitX, 6)]);
        ClientDecalWorld at = World();
        at = at with { Assets = at.Assets with { PlacedProps = new Dictionary<int, PlacedProp> { [Prop] = new PlacedProp(two, PropTransform.Identity) } } };
        SyntheticEffects.Effect deep = CastDecal(0, Prop + 1, 0f, 100f, 100f);
        deep = deep with
        {
            Values = new Dictionary<string, PropertyValue>(deep.Values, StringComparer.Ordinal) { ["m_vecOrigin"] = PropertyValue.FromVector(-55f, 100f, 100f) },
        };

        using DemoHost host = Played([cast ? deep : WallImpact(100, 100f, prop: true)], world: () => at);

        DecalsOf(host).Models.For(ModelDecals.StaticPropKey(Prop)).ShouldNotBeNull().Vertices.Select(static one => MathF.Round(one.X)).Distinct().Count().ShouldBe(layers);
    }

    /// <remarks>`CModelRender::AddDecal` (`0x1800edc60`) puts no material with `$decalFadeDuration` on a model; the world takes it.</remarks>
    [Test]
    public void Frame_AFadingDecal_GoesOnNoModel()
    {
        ClientDecalWorld fading = World() with { Impacts = Decals("\"$decalFadeDuration\" \"1\"") };

        using DemoHost host = Played(
            [CastDecal(0, Prop + 1, 0f, 100f, 100f), CastDecal(Building, 0, 20f, 200f, 40f), WallImpact(110, 100f, prop: true), WorldDecal(120, 300f)],
            more: [Built(Blue)], world: () => fading);

        DecalsOf(host).Models.Count.ShouldBe(0);
        WallHeld(DecalsOf(host)).ShouldBe([300f], "the control");
    }

    /// <remarks>
    /// **What the map's maker put on its walls** (B1263): an `infodecal` is `svc_BSPDecal` in the signon (`world.cpp:142-217`), which `ProcessBSPDecal`
    /// (engine.dll of 2026-12-23, `0x1801fce90`) shoots with `FDECAL_PERMANENT`, or 0 for one of low priority, unless `r_decals` is 0. A checkpoint holds it
    /// (D270): the signon is not read again.
    /// </remarks>
    [TestCase(2048, new[] { 300f })]
    [TestCase(0, new float[0])]
    public void Frame_AMapsOwnDecal_IsOnTheWallFromTheStart(int maximum, float[] expected)
    {
        ClientDecalWorld at = World() with { MaxDecals = maximum };
        DemoHost? kept = null;

        using DemoHost host = Played(
            [],
            changes: [Update(100)],
            world: () => at,
            eachFrame: played => kept ??= played.PlaybackTick >= 50 ? played.Checkpoint() : null,
            signon: [new BspDecalMessage(false, 0, 0, Y: 300f, Z: 100f, TextureIndex: 1)]);
        using DemoHost resumed = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());

        WallHeld(DecalsOf(host)).ShouldBe(expected);
        WallHeld(DecalsOf(resumed)).ShouldBe(expected);
    }

    /// <remarks>
    /// On a brush model the message's place is in the model's own frame and the model is the one it names, whatever the entity has; the temp entity
    /// of a named `infodecal`, `CTEBSPDecal`, is in the world and on the entity's own (`c_te_bspdecal.cpp:87-102`). Both are at 80 in the door's frame.
    /// </remarks>
    [TestCase(true, 80f)]
    [TestCase(false, 100f)]
    public void Frame_AMapsOwnDecalOnADoor_IsInItsOwnFrame(bool message, float y)
    {
        const int door = 61;
        BspModel whole = new(default, default, default, 0, 0, 0);
        ClientDecalWorld at = World() with { Level = Level() with { BrushModels = [whole, whole] } };

        using DemoHost host = Played(
            message
                ? []
                : [new SyntheticEffects.Effect(100, DecalFeed.BrushClassName, Values(
                    ("m_vecOrigin", PropertyValue.FromVector(50f, y, 100f)), ("m_nEntity", Int(door)), ("m_nIndex", Int(1))))],
            more:
            [
                new SyntheticEffects.Placed(
                    door, SyntheticEffects.DoorClass, Values(("m_nModelIndex", Int(1)), ("m_vecOrigin", PropertyValue.FromVector(50f, 20f, 0f)))),
            ],
            world: () => at,
            signon: message ? [new BspDecalMessage(true, door, 1, Y: y, Z: 100f, TextureIndex: 1)] : null);

        List<PlacedDecal> placed = [];
        DecalsOf(host).World.ShouldNotBeNull().Placed(placed);
        PlacedDecal mark = placed.ShouldHaveSingleItem();
        (mark.Entity, MathF.Round(mark.Polygon.Average(static one => one.Position.Y))).ShouldBe((door, 80f));
    }

    /// <remarks>
    /// Shot as it is read (`0x1801fce90`), so after what fired before it and before what fires after it. Seen where the map comes up only after all three, which
    /// are then shot at once, in the slots they take.
    /// </remarks>
    [Test]
    public void Frame_AMarkReadBetweenTwoImpacts_IsShotBetweenThem()
    {
        ShotWorld shots = new(Level(), Tracing, [new BspTexinfo(SurfaceProperties.None, 0)])
        {
            Bodies = new HostBodies(_ => Model()),
            Collide = static _ => null,
        };
        ClientDecalWorld at = World() with { Shots = shots };
        DemoHost? played = null;
        byte[] demo = SyntheticEffects.SayingAt(
            SyntheticEffects.Demo(
                [Standing(Shooter, 100f, Red), Standing(Victim, 0f, Blue), Scouts], [string.Empty, "Impact"], [], [Update(400)],
                WallImpact(100, 100f), WallImpact(300, 400f)),
            200,
            new BspDecalMessage(false, 0, 0, Y: 250f, Z: 100f, TextureIndex: 1));
        StubAppearance appearance = new();

        using DemoHost host = SyntheticEffects.Played(
            demo,
            frame => played = frame,
            () => new ClientEntityList(_ => false)
            {
                TempEntities = new ClientShots(() => shots, () => appearance),
                ClientDecals = new ClientDecals(() => played?.PlaybackTick >= 350 ? at : null),
            });

        WallHeld(DecalsOf(host)).ShouldBe([100f, 250f, 400f]);
    }

    /// <remarks>A mark of low priority is one like a bullet's: a later one on it takes its place, where a permanent one stays (`0x180119b60`).</remarks>
    [TestCase(false, 2)]
    [TestCase(true, 1)]
    public void Frame_AMarkOverAMapsOwnDecal_TakesItsPlaceOnlyAtLowPriority(bool low, int held)
    {
        using DemoHost host = Played(
            [WorldDecal(100, 300f)], signon: [new BspDecalMessage(false, 0, 0, Y: 300f, Z: 100f, TextureIndex: 1, IsLowPriority: low)]);

        WallHeld(DecalsOf(host)).Length.ShouldBe(held);
    }

    /// <remarks>`AddDecal` on a brush model is `AddBrushModelDecal`: a decal event on a door goes into the door's own model, in its own frame.</remarks>
    [Test]
    public void Frame_ADecalEventOnADoor_IsInItsOwnFrame() => DecalOnADoor(0f, 100f);

    /// <remarks>Turned about, its own frame's y runs the other way: −60 in the world is 80 along from its origin at 20.</remarks>
    [Test]
    public void Frame_ADecalEventOnATurnedDoor_IsTurnedIntoItsFrame() => DecalOnADoor(180f, -60f);

    private static void DecalOnADoor(float yaw, float y)
    {
        const int door = 61;
        BspModel whole = new(default, default, default, 0, 0, 0);
        ClientDecalWorld at = World() with { Level = Level() with { BrushModels = [whole, whole] } };

        using DemoHost host = Played(
            [CastDecal(door, 0, 50f, y, 100f)],
            more:
            [
                new SyntheticEffects.Placed(
                    door, SyntheticEffects.DoorClass,
                    Values(
                        ("m_nModelIndex", Int(1)), ("m_vecOrigin", PropertyValue.FromVector(50f, 20f, 0f)),
                        ("m_angRotation", PropertyValue.FromVector(0f, yaw, 0f)))),
            ],
            world: () => at);

        List<PlacedDecal> placed = [];
        DecalsOf(host).World.ShouldNotBeNull().Placed(placed);
        PlacedDecal mark = placed.ShouldHaveSingleItem();
        (mark.Entity, MathF.Round(mark.Polygon.Average(static one => one.Position.Y))).ShouldBe((door, 80f));
    }

    /// <remarks>
    /// `TE_PlayerDecal` (`c_te_playerdecal.cpp:205-256`): the owner's picture on the wall, by his record's CRC; none for a player
    /// with no CRC, with `cl_spraydisable`, or whose picture this machine has not got.
    /// </remarks>
    [TestCase(1, false, true, 2048, 0, 200f)]
    [TestCase(1, false, true, 2048, 61, 180f, TestName = "Frame_ASprayOnADoor_IsInTheDoorsOwnFrame")]
    [TestCase(1, false, true, 2048, Shooter, null, TestName = "Frame_ASprayOnAPlayer_LeavesNothing")]
    [TestCase(2, false, true, 2048, 0, null, TestName = "Frame_ASprayOfAPlayerWithNone_LeavesNothing")]
    [TestCase(1, true, true, 2048, 0, null, TestName = "Frame_ASprayWithSpraysOff_LeavesNothing")]
    [TestCase(1, false, true, 0, 0, null, TestName = "Frame_ASprayWithDecalsOff_LeavesNothing")]
    [TestCase(1, false, false, 2048, 0, null, TestName = "Frame_ASprayThisMachineHasNot_LeavesNothing")]
    public void Frame_APlayersSpray_IsHisPictureOnTheWall(int player, bool disabled, bool held, int decalsHeld, int on, float? middle)
    {
        BspModel whole = new(default, default, default, 0, 0, 0);
        byte[] named = new byte[PlayerInfo.RecordBytes];
        new byte[] { 0xF9, 0x24, 0xC8, 0x22 }.CopyTo(named, 112);
        ImpactDecals decals = new(
            DecalEmitters.Parse([]),
            new DecalMaterials(
                path => held && path == "materials/decals/playerlogo01/f924c822.vmt" ? "\"LightmappedGeneric\" { \"$basetexture\" \"temp/f924c822\" }"u8.ToArray() : null,
                static _ => (64, 64)),
            [], []);
        ClientDecalWorld at = World() with
        {
            Impacts = decals, SpraysDisabled = disabled, MaxDecals = decalsHeld, Level = Level() with { BrushModels = [whole, whole] },
        };
        StubAppearance appearance = new();

        // The door is the whole wall again, twenty aside.
        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.DemoWithRoster(
                [
                    Standing(Shooter, 100f, Red),
                    Standing(Victim, 0f, Blue),
                    new SyntheticEffects.Placed(
                        61, SyntheticEffects.DoorClass, Values(("m_nModelIndex", Int(1)), ("m_vecOrigin", PropertyValue.FromVector(0f, 20f, 0f)))),
                ],
                [named, new byte[PlayerInfo.RecordBytes]],
                new SyntheticEffects.Effect(100, DecalFeed.PlayerClassName, Values(
                    ("m_vecOrigin", PropertyValue.FromVector(0f, 200f, 100f)), ("m_nPlayer", Int(player)), ("m_nEntity", Int(on))))),
            list: () => new ClientEntityList(_ => false)
            {
                TempEntities = new ClientShots(static () => null, () => appearance), ClientDecals = new ClientDecals(() => at),
            });

        WallHeld(DecalsOf(host)).ShouldBe(middle is { } spray ? [spray] : []);
    }

    /// <summary>`C_TEDecal` on an entity, or on static prop <see cref="Prop"/>, cast from +x at the triangle it is given.</summary>
    private static SyntheticEffects.Effect CastDecal(int entity, int hitbox, float x, float y, float z) =>
        new(100, DecalFeed.EntityClassName, Values(
            ("m_vecOrigin", PropertyValue.FromVector(x, y, z)), ("m_vecStart", PropertyValue.FromVector(x + 50f, y, z)), ("m_nIndex", Int(1)),
            ("m_nEntity", Int(entity)), ("m_nHitbox", Int(hitbox))));

    /// <remarks>
    /// `TE_Decal` (`c_te_decal.cpp:119-147`): the world with a hitbox is a static prop, anything else its entity's `AddDecal`, cast
    /// down the ray with no trace first. The wall behind takes none.
    /// </remarks>
    [TestCase(0, Prop + 1, 0f, 100f, 100f, TestName = "Frame_ADecalEventOnAStaticProp_IsOnThePropAlone")]
    [TestCase(Victim, 0, 0f, 0f, 40f, TestName = "Frame_ADecalEventOnAPlayer_IsOnHisModelAlone")]
    [TestCase(Building, 0, 20f, 200f, 40f, TestName = "Frame_ADecalEventOnABuilding_IsOnItsModelAlone")]
    public void Frame_ADecalEventOnAModel_IsOnThatModelAlone(int entity, int hitbox, float x, float y, float z)
    {
        using DemoHost host = Played([CastDecal(entity, hitbox, x, y, z)], more: [Built(Blue)]);

        ClientDecals decals = DecalsOf(host);
        decals.Refusals.ShouldBeEmpty();
        decals.Models.Holds(entity == 0 ? ModelDecals.StaticPropKey(Prop) : entity).ShouldBeTrue();
        decals.Models.Count.ShouldBe(1);
        decals.World.ShouldNotBeNull().Count.ShouldBe(0);
    }

    /// <remarks>`C_TFPlayer::AddDecal` again (`c_tf_player.cpp:7900-7906`), whose `rayEnd` is the event's own origin here: the sparks are 8 back from it.</remarks>
    [Test]
    public void Frame_ADecalEventOnAnUberchargedPlayer_ThrowsARicochetEightShortOfIt()
    {
        using DemoHost host = Played(
            [CastDecal(Victim, 0, 0f, 0f, 40f)],
            victim: Standing(Victim, 0f, Blue, ("m_nPlayerCond", Int(1 << PlayerConditions.Invulnerable))));

        SceneSpark spark = host.Effects.Sparks.All.ShouldHaveSingleItem();
        (spark.Tick, spark.Kind, spark.Position, spark.Direction.X)
            .ShouldBe((host.Effects.Decals.All[0].Tick, SparkKind.Ricochet, (8f, 0f, 40f), 1f));
        DecalsOf(host).Models.Count.ShouldBe(0);
    }

    /// <remarks>His gates run before anything asks what the decal is: one the game does not list ricochets all the same.</remarks>
    [Test]
    public void Frame_AnUnlistedDecalEventOnAnUberchargedPlayer_ThrowsARicochet()
    {
        SyntheticEffects.Effect cast = CastDecal(Victim, 0, 0f, 0f, 40f);
        Dictionary<string, PropertyValue> unlisted = new(cast.Values, StringComparer.Ordinal) { ["m_nIndex"] = Int(7) };
        using DemoHost host = Played(
            [cast with { Values = unlisted }],
            victim: Standing(Victim, 0f, Blue, ("m_nPlayerCond", Int(1 << PlayerConditions.Invulnerable))));

        host.Effects.Sparks.All.Count.ShouldBe(1);
    }

    /// <remarks>`C_TFPlayer::AddDecal`'s other gates (`c_tf_player.cpp:7886-7898`), for an event as for a bullet.</remarks>
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Stealthed)]
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Disguised)]
    [TestCase("m_bIsMiniBoss", 1)]
    public void Frame_ADecalEventOnAPlayerTheEngineRefuses_LeavesNothing(string field, int value)
    {
        using DemoHost host = Played([CastDecal(Victim, 0, 0f, 0f, 40f)], victim: Standing(Victim, 0f, Blue, (field, Int(value))));

        DecalsOf(host).Models.Count.ShouldBe(0);
        DecalsOf(host).Refusals.ShouldBe(new Dictionary<string, int> { [Hidden] = 1 });
        host.Effects.Sparks.All.ShouldBeEmpty();
    }

    /// <remarks>`SetModelPointer` destroys the model instance (`c_baseentity.cpp:1782-1791`), as a sentry's upgrade does.</remarks>
    [Test]
    public void Frame_ABuildingGivenAnotherModel_LosesItsDecals()
    {
        using DemoHost host = Played(
            [Shot(100, y: 200f)],
            [new SyntheticEffects.Change(130, Building, Values(("m_nModelIndex", Int(3))))],
            [Built(Blue)]);

        DecalsOf(host).Models.Count.ShouldBe(0);
    }

    /// <remarks>A shot at a building already at full health leaves its mark: nothing healed.</remarks>
    [Test]
    public void Frame_AShotAtABuildingAtFullHealth_KeepsItsDecal()
    {
        SyntheticEffects.Placed whole = Built(Blue);
        Dictionary<string, PropertyValue> values = new(whole.Values, StringComparer.Ordinal) { ["m_iHealth"] = Int(150) };
        using DemoHost host = Played(
            [Shot(100, y: 200f)], [new SyntheticEffects.Change(130, Building, Values(("m_iMaxHealth", Int(150))))], [whole with { Values = values }]);

        DecalsOf(host).Models.Count.ShouldBe(1);
    }

    /// <remarks>"If we were just fully healed, remove all decals" (`c_baseobject.cpp:249-253`).</remarks>
    [TestCase(150, 0)]
    [TestCase(149, 1)]
    [TestCase(50, 1)]
    public void Frame_ABuildingRepaired_LosesItsDecalsOnlyAtFullHealth(int health, int held)
    {
        using DemoHost host = Played(
            [Shot(100, y: 200f)],
            [new SyntheticEffects.Change(130, Building, Values(("m_iHealth", Int(health))))],
            [Built(Blue)]);

        DecalsOf(host).Models.Count.ShouldBe(held);
    }

    /// <remarks>`ClipRayToEntity` tests the hitboxes, thirty to fifty high: the collision box does not answer for them.</remarks>
    [Test]
    public void Frame_AnImpactOverHisHitboxes_LeavesNothing()
    {
        using DemoHost host = Played([Impact(100, height: 60f)]);

        DecalsOf(host).Models.Count.ShouldBe(0);
        DecalsOf(host).Refusals.ShouldBe(new Dictionary<string, int> { ["the ray misses him"] = 1 });
    }

    [Test]
    public void Frame_AnImpactWhoseMaterialTheMapDidNotLoad_LeavesNothing()
    {
        ClientDecalWorld bloodless = World(blood: false);
        using DemoHost host = Played([Impact(100)], world: () => bloodless);

        DecalsOf(host).Models.Count.ShouldBe(0);
        DecalsOf(host).Refusals.ShouldBe(new Dictionary<string, int> { ["no decal material"] = 1 });
    }

    /// <remarks>`IsTruceActive()` drops a decal whose group is flesh (`fx_impact.cpp:139-146`), and only that: the wall keeps its own.</remarks>
    [Test]
    public void Frame_ATruce_DropsTheFleshDecalAndKeepsTheWalls()
    {
        using DemoHost host = Played(
            [Impact(100), WallImpact(101, 100f)],
            more: [new SyntheticEffects.Placed(Rules, SyntheticEffects.RulesClass, Values(("m_bTruceActive", Int(1))))]);

        DecalsOf(host).Models.Count.ShouldBe(0);
        DecalsOf(host).World.ShouldNotBeNull().Count.ShouldBe(1);
    }

    /// <remarks>
    /// `C_TFPlayer::OnDataChanged`'s `RemoveAllDecals` sites, each by the update that reaches it. His decal is on him till then:
    /// every case is held at the frame before.
    /// </remarks>
    [TestCase("m_iHealth", 150, 0, TestName = "Frame_AHealToFull_TakesHisDecals")]
    [TestCase("m_iHealth", 149, 1, TestName = "Frame_AHealShortOfFull_KeepsHisDecals")]
    [TestCase("m_iHealth", 50, 1, TestName = "Frame_AHurt_KeepsHisDecals")]
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Invulnerable, 0, TestName = "Frame_AnUbercharge_TakesHisDecals")]
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Stealthed, 0, TestName = "Frame_ACloak_TakesHisDecals")]
    [TestCase("m_nPlayerCond", 1 << PlayerConditions.Disguised, 0, TestName = "Frame_ADisguise_TakesHisDecals")]
    [TestCase("m_nDisguiseClass", 7, 0, TestName = "Frame_ANewDisguiseClass_TakesHisDecals")]
    [TestCase("m_vecOrigin[2]", 0, 1, TestName = "Frame_AnUpdateOfNone_KeepsHisDecals")]
    public void Frame_AnUpdateAfterHisDecal_WipesItWhereTheEngineDoes(string field, int value, int held)
    {
        PropertyValue sent = string.Equals(field, "m_vecOrigin[2]", StringComparison.Ordinal) ? PropertyValue.FromFloat(value) : Int(value);
        int before = -1;

        using DemoHost host = Played(
            [Impact(100)],
            [Update(130, (field, sent))],
            eachFrame: at => before = at.PlaybackTick < 125 ? ClientDecals.Of(at)?.Models.Count ?? 0 : before);

        before.ShouldBe(1, "the control: he held it till the update");
        DecalsOf(host).Models.Count.ShouldBe(held);
    }

    /// <remarks>
    /// `m_iHealth > m_iOldHealth`: full already is not healed, and the health compared is the last update's, not the one the
    /// decal was placed at.
    /// </remarks>
    [Test]
    public void Frame_AnUpdateAtFullHealth_KeepsHisDecals()
    {
        using DemoHost host = Played(
            [Impact(100)],
            [Update(130, ("m_vecOrigin[2]", PropertyValue.FromFloat(0f)))],
            victim: Standing(Victim, 0f, Blue, ("m_iHealth", Int(150))));

        DecalsOf(host).Models.Count.ShouldBe(1);
    }

    /// <remarks>Another model is another model instance (`c_baseentity.cpp:1786`). The resource names his class before his own update.</remarks>
    [Test]
    public void Frame_AnotherModel_TakesHisDecals()
    {
        ClientDecalWorld at = World(appearance: new StubAppearance { Models = new Dictionary<int, string> { [3] = "models/player/soldier.mdl" } });

        using DemoHost host = Played(
            [Impact(100)],
            [
                new SyntheticEffects.Change(130, Resource, Values(("m_iPlayerClass.002", Int(3)))),
                Update(131, ("m_vecOrigin[2]", PropertyValue.FromFloat(0f))),
            ],
            world: () => at);

        DecalsOf(host).Models.Count.ShouldBe(0);
    }

    /// <remarks>`C_BaseEntity::Term` destroys the model instance (`c_baseentity.cpp:1231`).</remarks>
    [Test]
    public void Frame_AReleasedPlayer_TakesHisDecals()
    {
        using DemoHost host = Played(
            [Impact(100)], [new SyntheticEffects.Change(130, Victim, Values(), EntityUpdateType.Delete)]);

        DecalsOf(host).Models.Count.ShouldBe(0);
    }

    /// <remarks>
    /// `CreateTFRagdoll`: `SnatchModelInstance( pPlayer )` — the marks leave the player for the corpse, which is drawn under
    /// `FirstCorpseEntityIndex` and its place among the corpses.
    /// </remarks>
    [Test]
    public void Frame_ACorpse_TakesTheDeadPlayersDecals()
    {
        using DemoHost host = Played(
            [Impact(100)],
            more:
            [
                new SyntheticEffects.Placed(
                    Corpse, SyntheticEffects.RagdollClass,
                    Values(("m_iClass", Int(1)), ("m_iTeam", Int(Blue)), ("m_iPlayerIndex", Int(Victim))), EntersAt: 130),
            ]);

        host.Corpses.All.Count.ShouldBe(1, "the control: the corpse was built");
        ModelDecals models = DecalsOf(host).Models;
        models.Holds(Victim).ShouldBeFalse();
        models.For(RagdollProps.FirstCorpseEntityIndex).ShouldNotBeNull().Batches.ShouldHaveSingleItem().MaterialIndex.ShouldBe(BloodMaterial);
    }

    /// <remarks>`FireBullet`'s `UTIL_ImpactTrace` on any struck entity not on the shooter's team.</remarks>
    [TestCase(Blue, 1, TestName = "Frame_AClientBulletIntoAnEnemy_DecalsHim")]
    [TestCase(Red, 0, TestName = "Frame_AClientBulletIntoATeammate_LeavesNothing")]
    public void Frame_AClientBulletIntoAPlayer_DecalsAnEnemyAlone(int team, int held)
    {
        using DemoHost host = Played([Shot(100)], victim: Standing(Victim, 0f, team));

        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldHaveSingleItem().Struck.ShouldBe(Victim, "the control: he stopped it");
        DecalsOf(host).Models.Count.ShouldBe(held);
        DecalsOf(host).World.ShouldNotBeNull().Count.ShouldBe(0, "his body stopped it before the wall");
    }

    /// <remarks>
    /// `CStudioRender::AddDecal` takes his `m_nBody`, and a body group's other alternatives take no mark: two triangles in one
    /// spot, of which body 0 shows the first.
    /// </remarks>
    [Test]
    public void Frame_AnImpactOnAModelWithABodyGroup_MarksTheAlternativeShown()
    {
        PropModels.ModelFrames one = Model();
        ClientDecalWorld grouped = World(model: one with
        {
            Geometry = [[.. one.Geometry[0], .. one.Geometry[0].Select(static corner => corner with { BodyModel = 1, MaterialIndex = 4 })]],
            BodyParts = [(1, 2)],
        });

        using DemoHost host = Played([Impact(100)], world: () => grouped);
        using DemoHost plain = Played([Impact(100)]);

        DecalsOf(host).Models.For(Victim).ShouldNotBeNull().Vertices.Count
            .ShouldBe(DecalsOf(plain).Models.For(Victim).ShouldNotBeNull().Vertices.Count);
    }

    /// <remarks>
    /// `Impact` on a brush entity is `AddBrushModelDecal`: `R_DecalShoot` into the door's own model, from its head node and in
    /// its own frame, so the mark rides it. The door is the whole wall again, 50 units nearer and 20 to the side.
    /// </remarks>
    [TestCase(RenderModes.Normal, 1)]
    [TestCase(RenderModes.TransTexture, 1)]
    [TestCase(RenderModes.TransAlpha, 0, TestName = "Frame_AClientBulletIntoADoorOfTransAlpha_LeavesNothing")]
    public void Frame_AClientBulletIntoADoor_DecalsItInItsOwnFrame(int mode, int marks)
    {
        const int door = 60;
        BspModel whole = new(default, default, default, 0, 0, 0);

        using DemoHost host = Played(
            [Shot(100, 100f, 100f)],
            more:
            [
                new SyntheticEffects.Placed(
                    door, SyntheticEffects.DoorClass,
                    Values(
                        ("m_nModelIndex", Int(1)), ("m_nRenderMode", Int(mode)), ("m_vecOrigin", PropertyValue.FromVector(50f, 20f, 0f)),
                        ("m_nSolidType", Int(1)), ("m_vecMaxs", PropertyValue.FromVector(8f, 8f, 8f)))),
            ],
            level: Level() with { BrushModels = [whole, whole] });

        List<PlacedDecal> placed = [];
        DecalsOf(host).World?.Placed(placed);
        placed.Select(static mark => (mark.Entity, MathF.Round(mark.Polygon.Average(static at => at.Position.Y))))
            .ShouldBe(Enumerable.Repeat((door, 80f), marks));
        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.ShouldHaveSingleItem().Brush.ShouldNotBeNull("the control: the door stopped it");
    }

    /// <remarks>
    /// `Impact` calls `AddDecal` for a decal it has (`fx_impact.cpp:129-156`), and `DamageDecal` has none for a player of
    /// `kRenderTransAlpha`: his übercharge sparks nothing. The test of one of no render mode is the control.
    /// </remarks>
    [Test]
    public void Frame_AnImpactOnAnUberchargedPlayerOfTransAlpha_ThrowsNoRicochet()
    {
        using DemoHost host = Played(
            [Impact(100)],
            victim: Standing(
                Victim, 0f, Blue, ("m_nPlayerCond", Int(1 << PlayerConditions.Invulnerable)), ("m_nRenderMode", Int(RenderModes.TransAlpha))));

        host.Effects.Sparks.All.ShouldBeEmpty();
    }

    [Test]
    public void Frame_AClientBulletIntoTheWall_DecalsTheWall()
    {
        using DemoHost host = Played([Shot(100, 100f, 100f)]);

        WallHeld(DecalsOf(host)).ShouldBe([100f]);
        DecalsOf(host).Models.Count.ShouldBe(0);
    }

    /// <remarks>`tf_player_shared.cpp:10513`: a bullet that ends in water gets `ImpactWaterTrace` and no regular effect.</remarks>
    [TestCase(0, 1, TestName = "Frame_AClientBulletIntoADryWall_DecalsIt")]
    [TestCase(0x20, 0, TestName = "Frame_AClientBulletIntoAWallUnderWater_LeavesNothing")]
    public void Frame_AClientBulletIntoAWall_DecalsItOnlyWhereDry(int contents, int held)
    {
        using DemoHost host = Played([Shot(100, 100f, 100f)], level: Level(face: -1f, contents));

        DemoMoments.ShotsOf(host).ShouldNotBeNull().Impacts.Count.ShouldBe(1, "the control: the wall stopped it");
        DecalsOf(host).World.ShouldNotBeNull().Count.ShouldBe(held);
    }

    /// <remarks>
    /// `Impact()` (`fx_impact.cpp:149`): the world with a hitbox is a static prop, and goes to `AddDecalToStaticProp` alone,
    /// never into the brushes behind it; held under the key its drawn instance looks it up by.
    /// </remarks>
    [Test]
    public void Frame_AServerImpactOnAStaticProp_DecalsThePropAndNotTheWall()
    {
        using DemoHost host = Played([WallImpact(100, 100f, prop: true)]);

        ClientDecals decals = DecalsOf(host);
        decals.World.ShouldNotBeNull().Count.ShouldBe(0);
        decals.Models.For(ModelDecals.KeyOf(PropModels.FirstStaticPropEntityIndex + Prop)).ShouldNotBeNull()
            .Batches.ShouldHaveSingleItem().MaterialIndex.ShouldBe(HoleMaterial);
    }

    /// <remarks>`C_TEWorldDecal` shoots at `m_vecOrigin`; a `C_TEDecal` on the world with no hitbox does the same.</remarks>
    [Test]
    public void Frame_WorldDecalEvents_DecalTheWall()
    {
        using DemoHost host = Played([WorldDecal(100, 200f), EntityDecal(101, 0, 0)]);

        WallHeld(DecalsOf(host)).ShouldBe([200f, 100f]);
    }

    /// <remarks>A static prop the map does not draw, and a player the ray does not reach: neither is the wall's to take.</remarks>
    [Test]
    public void Frame_ADecalEventOffTheWorldsBrushes_IsNotPlaced()
    {
        using DemoHost host = Played([EntityDecal(100, 0, 12), EntityDecal(101, Victim, 0), WorldDecal(102, 200f)]);

        WallHeld(DecalsOf(host)).ShouldBe([200f], "the control: the third is the world's");
    }

    /// <remarks>
    /// `CL_FireEvents` runs its queue in order, and the pool's slots are taken in it, which is what a full pool drops first: an
    /// event and an impact in one frame go as they fired, whichever kind came first.
    /// </remarks>
    [TestCase(true, new[] { 100f, 300f }, TestName = "Frame_ADecalThenAnImpactInOneFrame_GoesInFireOrder")]
    [TestCase(false, new[] { 300f, 100f }, TestName = "Frame_AnImpactThenADecalInOneFrame_GoesInFireOrder")]
    public void Frame_TwoKindsInOneFrame_GoInFireOrder(bool eventFirst, float[] held)
    {
        SyntheticEffects.Effect decal = WorldDecal(100, 100f);
        SyntheticEffects.Effect impact = WallImpact(100, 300f);

        using DemoHost host = Played(eventFirst ? [decal, impact] : [impact, decal]);

        WallHeld(DecalsOf(host)).ShouldBe(held);
    }

    /// <remarks>A map read after the first shots: what fired waits for it, as the engine has its map before any packet.</remarks>
    [Test]
    public void Frame_AMapThatArrivesLate_TakesWhatFiredBeforeIt()
    {
        ClientDecalWorld at = World();
        ClientDecalWorld? loaded = null;

        using DemoHost host = Played(
            [WorldDecal(100, 200f), WallImpact(130, 100f)],
            world: () => loaded,
            eachFrame: played =>
            {
                loaded = played.PlaybackTick >= 120 ? at : null;

                if (played.PlaybackTick == 119)
                {
                    DecalsOf(played).World.ShouldBeNull("the control: no map, no pool");
                }
            });

        WallHeld(DecalsOf(host)).ShouldBe([200f, 100f]);
    }

    /// <summary>
    /// **A seek draws the playthrough** (D270): the decals are state, so a host resumed from a mid-demo copy ends as the one
    /// that played through, wall, prop and player alike. The control: the copy held the first of each and no more.
    /// </summary>
    [Test]
    public void Checkpoint_BetweenShots_HoldsThePlaythroughsDecals()
    {
        DemoHost? kept = null;

        using DemoHost played = Played(
            [Impact(100), WallImpact(101, 100f), WallImpact(102, 100f, prop: true), WallImpact(140, 300f), Shot(141)],
            [Update(150, ("m_iHealth", Int(90)))],
            eachFrame: at => kept = kept is null && at.PlaybackTick >= 120 ? at.Checkpoint() : kept);
        using DemoHost resumed = DemoHost.FromCheckpoint(kept.ShouldNotBeNull());

        (DecalsOf(resumed).World!.Count, DecalsOf(resumed).Models.Count).ShouldBe((1, 2), "the control: the later shots are not the copy's");

        while (!resumed.Stopped)
        {
            resumed.RunFrame(resumed.IntervalPerTick);
        }

        WallHeld(DecalsOf(played)).ShouldBe([100f, 300f], "the control: the playthrough's");
        WallHeld(DecalsOf(resumed)).ShouldBe([100f, 300f]);
        DecalsOf(resumed).Models.Count.ShouldBe(3);
        DecalsOf(resumed).Models.For(Victim).ShouldNotBeNull().Vertices.ShouldBe(DecalsOf(played).Models.For(Victim).ShouldNotBeNull().Vertices);
        WallHeld(DecalsOf(kept)).ShouldBe([100f], "the checkpoint stays as it was taken, for the next seek");
    }
}
