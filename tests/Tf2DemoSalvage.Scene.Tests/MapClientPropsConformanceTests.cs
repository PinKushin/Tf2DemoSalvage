using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>Which of a map's loose props the client makes, and with what (`physpropclientside.cpp:90-332`, `props_shared.cpp:666-682`, B1037).</summary>
[TestFixture]
public sealed class MapClientPropsConformanceTests
{
    private const string Cone = "models/props_gameplay/orange_cone001.mdl";

    private static readonly PropData Data = PropData.Read(static _ => null);

    private static ImmutableArray<ClientPropSpawn> Read(string keys, ClientPropModel? model, Func<string, string?>? conVar = null, string prop = "prop_physics_multiplayer") =>
        MapClientProps.Read(Entities($"\"classname\" \"{prop}\" \"model\" \"{Cone}\" {keys}"), path => path == Cone ? model : null, Data, conVar);

    private static IReadOnlyList<BspEntity> Entities(string keys) => BspEntities.Parse(Encoding.ASCII.GetBytes("{ " + keys + " }"));

    private static ClientPropModel Model(float side = 10f, float mass = 5f, string text = "", bool solid = true) => new(
        new Vector3(-side / 2f), new Vector3(side / 2f), Encoding.ASCII.GetBytes(text),
        solid ? Body(mass) : null, []);

    private static RagdollBody Body(float mass) => RagdollBody.BuildProp(PhysicsModel.From(
        [new PhysicsSolid(0, "cone", string.Empty, "default", mass, 1f, 0f, 0f, 10f, 0f)],
        [],
        declaredSolidCount: 1,
        checksum: 0,
        collisionRules: null,
        hulls:
        [
            [
                new PhysicsLedge(
                    [Vector3.Zero, new Vector3(0.1f, 0f, 0f), new Vector3(0f, 0.1f, 0f)], [(0, 1, 2)], [(0, 0, 0)], [0], [0], Vector3.Zero, 0.1f),
            ],
        ],
        massProperties: [new PhysicsMassProperties(Vector3.Zero, Vector3.One)])).ShouldNotBeNull();

    /// <summary>
    /// `Initialize` in its own order: the model, its solid, the map maker's word that it is the server's, then the mode
    /// (`physpropclientside.cpp:235-306`).
    /// </summary>
    [TestCase("\"physicsmode\" \"3\"", ClientPropRefusal.None)]
    [TestCase("\"physicsmode\" \"1\"", ClientPropRefusal.ServersOwn)]
    [TestCase("\"physicsmode\" \"2\"", ClientPropRefusal.ServersOwn)]
    [TestCase("\"physicsmode\" \"3\" \"spawnflags\" \"8192\"", ClientPropRefusal.ForcedServerSide)]
    [TestCase("\"physicsmode\" \"1\" \"spawnflags\" \"8448\"", ClientPropRefusal.ForcedServerSide)]
    [TestCase("\"physicsmode\" \"3\" \"spawnflags\" \"256\"", ClientPropRefusal.None)]
    public void Read_AProp_IsKeptByItsModeAndItsMapMakersWord(string keys, ClientPropRefusal expected) =>
        Read(keys, Model()).ShouldHaveSingleItem().Refusal.ShouldBe(expected);

    /// <summary>`InitializeAsClientEntity` and `PhysModelParseSolid`, both before the mode is asked.</summary>
    [Test]
    public void Read_APropWithNoModelOrNoSolid_IsNotMade()
    {
        Read("\"physicsmode\" \"3\"", model: null).ShouldHaveSingleItem().Refusal.ShouldBe(ClientPropRefusal.NoModel);
        Read("\"physicsmode\" \"3\"", Model(solid: false)).ShouldHaveSingleItem().Refusal.ShouldBe(ClientPropRefusal.NoSolid);
    }

    /// <summary>`GetAutoMultiplayerPhysicsMode`: under 15 cubed the client's, then under 8 not solid, else solid.</summary>
    [TestCase(14.9f, 50f, "15", 3)]
    [TestCase(15f, 50f, "15", 1)]
    [TestCase(15f, 7.9f, "15", 2)]
    [TestCase(15f, 8f, "15", 1)]
    [TestCase(15f, 50f, "16", 3)]
    public void Read_APropWithNoMode_IsSortedByItsBoxAndMass(float side, float mass, string smallest, int expected) =>
        Read(string.Empty, Model(side, mass), name => name == "sv_pushaway_clientside_size" ? smallest : null)
            .ShouldHaveSingleItem().Settings.PhysicsMode.ShouldBe(expected);

    /// <summary>`Spawn` reads the model's `prop_data` before a mode is worked out (`:278-284`), and after the map's own keys.</summary>
    [TestCase("", 1, 40)]
    [TestCase("\"physicsmode\" \"3\" \"health\" \"12\"", 3, 40)]
    public void Read_APropWhoseModelNamesAMode_TakesItOverItsSize(string keys, int mode, int health)
    {
        ClientPropSpawn prop = Read(keys, Model(text: "mdlkeyvalue { prop_data { physicsmode 1 health 40 } }")).ShouldHaveSingleItem();
        (prop.Settings.PhysicsMode, prop.Settings.Health).ShouldBe((mode, health));
    }

    /// <summary>`KeyValue` (`:90-143`) and its base's (`baseentity_shared.cpp:320-437`).</summary>
    [Test]
    public void Read_TheKeysOfAProp_AreWhereItStandsAndHowItLooks()
    {
        ClientPropSpawn prop = Read(
            "\"origin\" \"1 -2.5  3\" \"angles\" \"10 20 30\" \"skin\" \"2\" \"spawnflags\" \"9\" \"physicsmode\" \"3\" \"fademindist\" \"100\" " +
            "\"fademaxdist\" \"200\" \"fadescale\" \"1.5\" \"rendercolor\" \"1 2 3\" \"renderamt\" \"128\" \"disableshadows\" \"1\"",
            Model()).ShouldHaveSingleItem();

        (prop.Origin, prop.Angles, prop.Skin, prop.SpawnFlags).ShouldBe((new Vector3(1f, -2.5f, 3f), new Vector3(10f, 20f, 30f), 2, 9));
        (prop.FadeMinDist, prop.FadeMaxDist, prop.FadeScale).ShouldBe((100f, 200f, 1.5f));
        prop.Color.ShouldBe(((byte)1, (byte)2, (byte)3, (byte)128));
        (prop.CastsNoShadow, prop.TakesNoShadow).ShouldBe((true, false));
    }

    /// <summary>`m_fadeMinDist &lt; 0`: "start fading out at 75% of r_propsmaxdist" (`:308-313`).</summary>
    [TestCase("\"fademindist\" \"-1\" \"fademaxdist\" \"0\"", null, 900f, 1200f)]
    [TestCase("\"fademindist\" \"-1\" \"fademaxdist\" \"0\"", "400", 300f, 400f)]
    [TestCase("\"fademindist\" \"0\" \"fademaxdist\" \"0\"", null, 0f, 0f)]
    public void Read_APropWithNoFadeOfItsOwn_TakesTheWatchers(string keys, string? farthest, float min, float max)
    {
        ClientPropSpawn prop = Read(keys, Model(), name => name == "r_propsmaxdist" ? farthest : null).ShouldHaveSingleItem();
        (prop.FadeMinDist, prop.FadeMaxDist).ShouldBe((min, max));
    }

    /// <summary>`RecreateAll` (`:178-186`), and `ParseEntity`'s one class by its case (`:615`).</summary>
    [Test]
    public void Read_WithTheirConVarOffOrAnotherClass_MakesNone()
    {
        Read("\"physicsmode\" \"3\"", Model(), name => name == "cl_phys_props_enable" ? "0" : null).ShouldBeEmpty();
        Read("\"physicsmode\" \"3\"", Model(), prop: "prop_physics").ShouldBeEmpty();
        Read("\"physicsmode\" \"3\"", Model(), prop: "Prop_Physics_Multiplayer").ShouldBeEmpty();
        Read("\"physicsmode\" \"3\"", Model()).Length.ShouldBe(1, "the control");
    }

    /// <summary>`func_proprrespawnzone` (`:631-645`), a brush of the map's.</summary>
    [Test]
    public void Zones_OfAMap_AreItsBrushesAndWhereTheyStand()
    {
        MapClientProps.Zones(Entities("\"classname\" \"func_proprrespawnzone\" \"model\" \"*12\" \"origin\" \"4 5 6\""))
            .ShouldBe([new PropRespawnZone(12, new Vector3(4f, 5f, 6f))]);
        MapClientProps.Zones(Entities("\"classname\" \"func_proprrespawnzone\"")).ShouldBeEmpty();
    }
}
