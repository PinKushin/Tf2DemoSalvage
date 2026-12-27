using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The device's copy of the drawn host's world decals: uploaded when the pool, or a door one rides, changed, and at no
/// other time. What is placed, and when, is <c>ClientDecalsConformanceTests</c>'s in Scene.Tests; the mesh is
/// <c>DecalMesh</c>'s own.
/// </summary>
public sealed class DecalEffectsTests
{
    private const int Red = 2;
    private const int Shooter = 1;
    private const int Victim = 2;
    private const int Flesh = 1;
    private const int BulletTick = 200;
    private const int Door = 60;

    private const string DecalScript = """
        "TranslationData" { "-" "" "C" "Impact.Concrete" "F" "Impact.Flesh" }
        "Impact.Concrete" { "decals/concrete/shot1" "1" }
        "Impact.Flesh" { "decals/flesh/blood1" "1" }
        """;

    internal static readonly VphysicsSurfaceProps Surfaces = ParseSurfaces(
        "\"default\" { \"bulletimpact\" \"Default.BulletImpact\" } \"flesh\" { \"bulletimpact\" \"Flesh.BulletImpact\" }");

    /// <summary>The wall's one decal material, unlit, and a lightmap rectangle for its one face.</summary>
    private static readonly DecalAssets Assets = new(
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [SyntheticEffects.DecalName] = 0 },
        ["DecalModulate"],
        [default],
        new Dictionary<int, PlacedProp>());

    private static readonly DecalMap Map = new(DecalWall.World(), Assets, SolidBrushEntities.None);

    /// <summary>
    /// A shooter and a victim of this team standing still, and the server's impact on the victim arriving at tick 100 with
    /// <see cref="Red"/>'s damage bits.
    /// </summary>
    internal static byte[] ImpactBytes(int victimTeam) => SyntheticEffects.Demo(
        [
            new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(100f, 0f, -40f, Red)),
            new(Victim, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, -40f, victimTeam)),
        ],
        [string.Empty, "Impact"],
        [],
        [],
        new SyntheticEffects.Effect(100, "CTEEffectDispatch", new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_iEffectName"] = PropertyValue.FromInt(1),
            ["entindex"] = PropertyValue.FromInt(Victim),
            ["m_vStart[0]"] = PropertyValue.FromFloat(100f),
            ["m_nSurfaceProp"] = PropertyValue.FromInt(Flesh + 1),
            ["m_nDamageType"] = PropertyValue.FromInt(Red),
            ["m_nHitBox"] = PropertyValue.FromInt(3),
        }));

    private static VphysicsSurfaceProps ParseSurfaces(string text)
    {
        VphysicsSurfaceProps props = new([]);
        props.ParseSurfaceData(Encoding.Latin1.GetBytes(text));
        return props;
    }

    internal static ImpactDecals Decals() =>
        new(
            DecalEmitters.Parse(Encoding.UTF8.GetBytes(DecalScript)),
            new DecalMaterials(
                static path => path.StartsWith("materials/decals/", StringComparison.Ordinal)
                    ? Encoding.UTF8.GetBytes("\"LightmappedGeneric\" { \"$basetexture\" \"decals/any\" }")
                    : null,
                static _ => (64, 64)),
            [new BspTexinfo(SurfaceProperties.None, 0), new BspTexinfo(SurfaceProperties.Sky, 0)],
            ['C'],
            static surfaceProp => surfaceProp == Flesh ? 'F' : '\0');

    /// <summary>A bullet along −x from the shooter's side, passing the victim, which the world stops far behind him.</summary>
    internal static ShotImpact Missed(int bullet = 0, int team = Red) =>
        new(0, bullet, BulletTick, Shooter, team, (100f, 0f, 0f), (-500f, 0f, 0f), (-900f, 0f, 0f), 0);

    /// <summary>A client holding decals placed on these faces.</summary>
    internal static ClientEntityList Client(DecalWorld faces)
    {
        ClientDecalWorld world = new(faces, Decals(), Assets, Surfaces, null, new StubAppearance(), 2048, 50);

        return new ClientEntityList(_ => false) { ClientDecals = new ClientDecals(() => world) };
    }

    /// <summary>`C_TEWorldDecal` at a height of 100 on the wall.</summary>
    internal static SyntheticEffects.Effect WorldDecal(int tick, float y) =>
        new(tick, DecalFeed.WorldClassName, new Dictionary<string, PropertyValue>(StringComparer.Ordinal)
        {
            ["m_vecOrigin"] = PropertyValue.FromVector(0f, y, 100f),
            ["m_nIndex"] = PropertyValue.FromInt(1),
        });

    /// <summary>A demo of one player whose decals reach the wall at these ticks, 100 units apart, played to its end.</summary>
    private static DemoHost Played(int[] ticks, Action<DemoHost>? eachFrame = null, float first = 100f) =>
        SyntheticEffects.Played(
            SyntheticEffects.Demo(
                [new(Shooter, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(100f, 0f, 0f, Red))],
                [], [], [], [.. ticks.Select((tick, at) => WorldDecal(tick, first + (100f * at)))]),
            eachFrame,
            static () => Client(DecalWall.World()));

    private static float[] Centres(WorldVertex[] vertices) =>
        [.. vertices.Chunk(6).Select(static one => MathF.Round((one.Min(static at => at.Y) + one.Max(static at => at.Y)) / 2f))];

    /// <remarks>Over some 60 frames and two decals: no upload before the first, one for each, and the last mesh holds both.</remarks>
    [Test]
    public void Step_EveryFrameOfADemoWithTwoDecals_UploadsOnceForEach()
    {
        DecalEffects decals = new(new RecordingLogger());
        FakeDecalUpload device = new();
        int frames = 0;

        using DemoHost host = Played([20, 40], at =>
        {
            decals.Step(ClientDecals.Of(at), Map, device);
            frames++;
        });

        frames.ShouldBeGreaterThan(40, "the control: a step a frame");
        device.Uploads.Select(static one => Centres(one.Vertices)).ShouldBe([[100f], [100f, 200f]]);
        device.Uploads[^1].Batches.ShouldHaveSingleItem().MaterialIndex.ShouldBe(0);
        device.Uploads[^1].EntityBatches.ShouldBeEmpty();
    }

    /// <remarks>
    /// **A seek draws another host's pool** (D283 group G), and its version is a count of its own changes: two hosts of one
    /// decal each stand at the same version and hold different decals.
    /// </remarks>
    [Test]
    public void Step_AnotherHostAtTheSameVersion_UploadsItsPool()
    {
        using DemoHost first = Played([20]);
        using DemoHost second = Played([20], first: 300f);
        DecalEffects decals = new(new RecordingLogger());
        FakeDecalUpload device = new();

        ClientDecals.Of(first)!.World!.Version.ShouldBe(ClientDecals.Of(second)!.World!.Version, "the control");
        decals.Step(ClientDecals.Of(first), Map, device);
        decals.Step(ClientDecals.Of(second), Map, device);

        device.Uploads.Select(static one => Centres(one.Vertices)).ShouldBe([[100f], [300f]]);
    }

    /// <remarks>A seek to before the first decal draws a host with no pool yet: the device's mesh goes, once.</remarks>
    [Test]
    public void Step_AHostWithNoDecalYetAfterOneWithSome_EmptiesTheDeviceOnce()
    {
        using DemoHost host = Played([20]);
        DecalEffects decals = new(new RecordingLogger());
        FakeDecalUpload device = new();
        ClientDecals none = new(static () => null);

        decals.Step(none, Map, device);
        device.Uploads.ShouldBeEmpty("the control: nothing to take away");

        decals.Step(ClientDecals.Of(host), Map, device);
        decals.Step(none, Map, device);
        decals.Step(null, Map, device);

        device.Uploads.Select(static one => Centres(one.Vertices)).ShouldBe([[100f], []]);
    }

    /// <remarks>The device's copy goes with its world, so the same pool is handed to the next one's.</remarks>
    [Test]
    public void Step_AfterClearMap_UploadsAgain()
    {
        using DemoHost host = Played([20]);
        DecalEffects decals = new(new RecordingLogger());
        FakeDecalUpload device = new();

        decals.Step(ClientDecals.Of(host), Map, device);
        decals.Step(ClientDecals.Of(host), Map, device);
        device.Uploads.Count.ShouldBe(1, "the control");

        decals.ClearMap();
        decals.Step(ClientDecals.Of(host), null, device);
        device.Uploads.Count.ShouldBe(1, "no map to draw them on");
        decals.Step(ClientDecals.Of(host), Map, device);

        device.Uploads.Count.ShouldBe(2);
    }

    /// <remarks>
    /// A decal on a door rides it (`R_DrawBrushModel` draws a model's decals with it), so the mesh is rebuilt where the door
    /// moved and not while it stands; the control is a mesh whose decal is where the door was.
    /// </remarks>
    [Test]
    public void Step_ADoorCarryingADecalMoves_UploadsItWhereTheDoorStands()
    {
        using DemoHost host = Played([20]);
        WorldDecals pool = ClientDecals.Of(host).ShouldNotBeNull().World.ShouldNotBeNull();
        pool.Shoot(Decals().Materials.Resolve(SyntheticEffects.DecalName).ShouldNotBeNull(), new Vector3(0f, 300f, 300f), 0, Door);
        DecalEffects decals = new(new RecordingLogger());
        FakeDecalUpload device = new();

        foreach (float height in new[] { 0f, 0f, 72f })
        {
            decals.Step(ClientDecals.Of(host), Map with { Doors = DoorAt(height) }, device);
        }

        device.Uploads.Count.ShouldBe(2, "opened once");
        device.Uploads.Select(static one =>
        {
            WorldBatch run = one.EntityBatches.ShouldHaveSingleItem();
            return MathF.Round(one.Vertices.Skip(run.FirstVertex).Take(run.VertexCount).Average(static at => at.Depth));
        }).ShouldBe([300f, 372f]);
    }

    /// <remarks>A gate that turns about its own origin does not move by it, and its decal does.</remarks>
    [Test]
    public void Step_ADoorCarryingADecalTurns_UploadsItAgain()
    {
        using DemoHost host = Played([20]);
        WorldDecals pool = ClientDecals.Of(host).ShouldNotBeNull().World.ShouldNotBeNull();
        pool.Shoot(Decals().Materials.Resolve(SyntheticEffects.DecalName).ShouldNotBeNull(), new Vector3(0f, 300f, 300f), 0, Door);
        DecalEffects decals = new(new RecordingLogger());
        FakeDecalUpload device = new();

        foreach (int yaw in new[] { 0, 0, 90 })
        {
            decals.Step(ClientDecals.Of(host), Map with { Doors = DoorAt(0f, ("yaw", yaw)) }, device);
        }

        device.Uploads.Count.ShouldBe(2, "turned once");
    }

    /// <remarks>
    /// Most of TF2's doors are a brush nobody sees, `kRenderNone` or `EF_NODRAW`, with a model hung from it: the engine takes a
    /// decal into the brush all the same and draws it with the brush, so never (`ShouldDraw`, `c_baseentity.cpp:1437-1451`). One
    /// that is shown again shows its decals.
    /// </remarks>
    [TestCase("m_nRenderMode", RenderModes.None)]
    [TestCase("m_fEffects", 0x20)]
    public void Step_ADoorThatIsNotDrawn_DrawsNoDecalOfIts(string field, int value)
    {
        using DemoHost host = Played([20]);
        WorldDecals pool = ClientDecals.Of(host).ShouldNotBeNull().World.ShouldNotBeNull();
        pool.Shoot(Decals().Materials.Resolve(SyntheticEffects.DecalName).ShouldNotBeNull(), new Vector3(0f, 300f, 300f), 0, Door);
        DecalEffects decals = new(new RecordingLogger());
        FakeDecalUpload device = new();

        decals.Step(ClientDecals.Of(host), Map with { Doors = DoorAt(0f, (field, value)) }, device);
        decals.Step(ClientDecals.Of(host), Map with { Doors = DoorAt(0f) }, device);

        device.Uploads.Select(static one => one.EntityBatches.Length).ShouldBe([0, 1]);
        device.Uploads[0].Batches.Length.ShouldBe(1, "the control: the wall's own is drawn");
    }

    /// <remarks>A spray lands on a `SURF_NODRAW` face as on any other, and no pass draws the face or what is on it.</remarks>
    [Test]
    public void Step_ADecalOnAFaceThatIsNotDrawn_IsNotDrawn()
    {
        using DemoHost host = Played([20]);
        DecalWorld wall = DecalWall.World();
        DecalMap hidden = Map with { Faces = wall with { Faces = [.. wall.Faces.Select(static face => face! with { Flags = SurfaceProperties.NoDraw })] } };
        FakeDecalUpload device = new();

        new DecalEffects(new RecordingLogger()).Step(ClientDecals.Of(host), Map, device);
        new DecalEffects(new RecordingLogger()).Step(ClientDecals.Of(host), hidden, device);

        device.Uploads.Select(static one => one.Vertices.Length).ShouldBe([6, 0], "the control first: the same decal on the same face, drawn");
    }

    /// <remarks>`m_clrRender`'s alpha, its high byte: nothing under any mode but the normal, which draws whatever it says.</remarks>
    [TestCase(RenderModes.Normal, 0x00FFFFFF, 1)]
    [TestCase(RenderModes.TransTexture, 0x00FFFFFF, 0)]
    [TestCase(RenderModes.TransTexture, 0x01FFFFFF, 1)]
    public void Step_ADoorOfNoAlpha_DrawsNoDecalOfItsUnlessNormal(int mode, int color, int runs)
    {
        using DemoHost host = Played([20]);
        WorldDecals pool = ClientDecals.Of(host).ShouldNotBeNull().World.ShouldNotBeNull();
        pool.Shoot(Decals().Materials.Resolve(SyntheticEffects.DecalName).ShouldNotBeNull(), new Vector3(0f, 300f, 300f), 0, Door);
        FakeDecalUpload device = new();

        new DecalEffects(new RecordingLogger()).Step(
            ClientDecals.Of(host), Map with { Doors = DoorAt(0f, ("m_nRenderMode", mode), ("m_clrRender", color)) }, device);

        device.Uploads.ShouldHaveSingleItem().EntityBatches.Length.ShouldBe(runs);
    }

    /// <remarks>A pair of doors slides apart, one as far as the other: their origins' sum stands still and both their decals move.</remarks>
    [Test]
    public void Step_APairOfDoorsSlidingApart_UploadsBothWhereTheyStand()
    {
        using DemoHost host = Played([20]);
        WorldDecals pool = ClientDecals.Of(host).ShouldNotBeNull().World.ShouldNotBeNull();
        DecalMaterial hole = Decals().Materials.Resolve(SyntheticEffects.DecalName).ShouldNotBeNull();
        pool.Shoot(hole, new Vector3(0f, 200f, 300f), 0, Door);
        pool.Shoot(hole, new Vector3(0f, 400f, 300f), 0, Door + 1);
        DecalEffects decals = new(new RecordingLogger());
        FakeDecalUpload device = new();

        foreach (float height in new[] { 0f, 40f })
        {
            decals.Step(ClientDecals.Of(host), Map with { Doors = DoorsAt((Door, height, []), (Door + 1, -height, [])) }, device);
        }

        device.Uploads.Select(static one => one.Vertices.Skip(one.EntityBatches[0].FirstVertex).Chunk(6)
            .Select(static each => MathF.Round(each.Average(static at => at.Depth))).ToArray()).ShouldBe([[300f, 300f], [340f, 260f]]);
    }

    private static SolidBrushEntities DoorAt(float height, params (string Name, int Value)[] more) => DoorsAt((Door, height, more));

    private static SolidBrushEntities DoorsAt(params (int Entity, float Height, (string Name, int Value)[] More)[] doors)
    {
        ClientEntityList list = new(_ => false);

        foreach ((int index, float height, (string Name, int Value)[] more) in doors)
        {
            ClientEntity door = list.Create(index);
            door.IsDormant = false;
            door.ModelPath = "*1";
            door.LoadedModelPath = "*1";
            door.Origin[2] = height;

            foreach ((string name, int value) in more)
            {
                switch (name)
                {
                    case "m_nRenderMode":
                        door.RenderMode = value;
                        break;
                    case "yaw":
                        door.Angles[1] = value;
                        break;
                    case "m_fEffects":
                        door.Effects = value;
                        break;
                    default:
                        door.RenderAlpha = (byte)(value >> 24);
                        break;
                }
            }
        }

        return SolidBrushEntities.From(list, [new BspModel(default, default, default, 0, 0, 0), new BspModel(default, default, default, 7, 0, 0)]);
    }
}
