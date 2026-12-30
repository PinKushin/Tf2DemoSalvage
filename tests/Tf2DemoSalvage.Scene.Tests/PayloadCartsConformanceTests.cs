using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The cart a server would name, found in the map for a demo older than the name (B1292): `CTeamTrainWatcher::FindGlowEntity`.</summary>
public sealed class PayloadCartsConformanceTests
{
    private const int Red = 2, Blue = 3, Serial = 1;

    private const string Watcher = """{ "classname" "team_train_watcher" "train" "Cart_Train" }""";
    private const string Train = """{ "classname" "func_tracktrain" "targetname" "cart_train" "model" "*7" }""";
    private const string Constraint = """{ "classname" "phys_constraint" "attach1" "cart_prop" "attach2" "cart_train" }""";
    private const string Tied = """{ "classname" "prop_physics_override" "targetname" "cart_prop" "model" "models\tied.mdl" }""";
    private const string Hung = """{ "classname" "prop_dynamic_override" "parentname" "cart_train,seat" "model" "models/hung.mdl" }""";

    /// <summary>`:771-812`: what a constraint ties to the train, else a prop it carries, else the train.</summary>
    [TestCase(Watcher + Train + Hung + Constraint + Tied, 21)]
    [TestCase(Watcher + Train + Hung + Constraint, 22)]
    [TestCase(Watcher + Train + Hung, 22)]
    [TestCase(Watcher + Train, 20)]
    [TestCase(Watcher, null)]
    [TestCase(Train + Hung, null)]
    [TestCase(Watcher + Train + Hung + Constraint + """{ "classname" "info_target" "targetname" "cart_prop" }""", null)]
    [TestCase(Watcher + """{ "classname" "func_door" "targetname" "cart_train" "model" "*7" }""" + Hung, null)]
    public void For_AWatcher_IsWhatTheServersSearchFinds(string map, int? expected)
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 10, 1, "CTeamTrainWatcher", Int("DT_BaseEntity", "m_iTeamNum", Blue));
        Put(table, 20, 2, SchemaClasses.TrainClass, Model(1));
        Put(table, 21, 3, "CPhysicsProp", Model(2));
        Put(table, 22, 4, "CDynamicProp", Model(3));

        PayloadCarts.Of(Parse(map)).For(table.All.First(), table, Name).ShouldBe(expected);
    }

    /// <summary>
    /// Two trains with one model of cart: each watcher's own, by its team, and by what its train carries, which sends its place on the train (baseentity.cpp:190-205);
    /// where nothing is carried, by where the train stands.
    /// </summary>
    [TestCase(Red, true, 22)]
    [TestCase(Blue, true, 21)]
    [TestCase(Red, false, 21)]
    [TestCase(Blue, false, 22)]
    public void For_OneOfTwoTrains_IsItsOwnCart(int team, bool carried, int expected)
    {
        string map = string.Concat(new[] { ("red", Red, "*7"), ("blue", Blue, "*8") }.Select(static train =>
            $$"""
            { "classname" "team_train_watcher" "TeamNum" "{{train.Item2}}" "train" "{{train.Item1}}" }
            { "classname" "func_tracktrain" "targetname" "{{train.Item1}}" "model" "{{train.Item3}}" }
            { "classname" "prop_dynamic" "parentname" "{{train.Item1}}" "model" "models/hung.mdl" }
            """));
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 10, 1, "CTeamTrainWatcher", Int("DT_BaseEntity", "m_iTeamNum", team));
        Put(table, 19, 2, SchemaClasses.TrainClass, Model(1), At(0f));
        Put(table, 20, 2, SchemaClasses.TrainClass, Model(4), At(1000f));
        // Carried, the blue one has the lower number and both stand at one place on their trains.
        Put(table, 21, 3, "CDynamicProp", carried ? [Model(3), At(12f), Carrier(20)] : [Model(3), At(40f)]);
        Put(table, 22, 3, "CDynamicProp", carried ? [Model(3), At(12f), Carrier(19)] : [Model(3), At(960f)]);

        PayloadCarts.Of(Parse(map)).For(table.All.First(), table, Name).ShouldBe(expected);
    }

    /// <summary>The map is asked only where the server said nothing: an empty name is its answer, and a named one is that.</summary>
    [TestCase(null, 21)]
    [TestCase(-1, null)]
    [TestCase(22, 22)]
    public void Into_AWatcher_AsksTheMapOnlyWithoutTheProperty(int? said, int? expected)
    {
        EntityStateTable table = new(EntityBaselines.None);
        List<DecodedProperty> sent = [Int("DT_BaseEntity", "m_iTeamNum", Blue)];

        if (said is { } entity)
        {
            sent.Add(Int("DT_TeamTrainWatcher", "m_hGlowEnt", entity < 0 ? (1 << 21) - 1 : entity | (Serial << EntityState.EdictBitCount)));
        }

        Put(table, 10, 1, "CTeamTrainWatcher", [.. sent]);
        Put(table, 20, 2, SchemaClasses.TrainClass, Model(1));
        Put(table, 21, 3, "CPhysicsProp", Model(2));
        Put(table, 22, 4, "CDynamicProp", Model(3));
        PayloadCarts carts = PayloadCarts.Of(Parse(Watcher + Train + Constraint + Tied));
        List<GlowObject> into = [];

        GlowObjects.Into(
            new HudState(true, true, 0, 0, false, Team: 1, ObserverMode: ObserverModes.Roaming, LocalIndex: 1, IsHltv: true, Players: []),
            table, static _ => false, [], into, watcher => carts.For(watcher, table, Name));

        into.Select(static glow => (int?)glow.Entity).ShouldBe(expected is null ? [] : [expected]);
    }

    private static string? Name(int index) => index switch
    {
        1 => "*7",
        2 => "models/tied.mdl",
        3 => "models/hung.mdl",
        4 => "*8",
        _ => null,
    };

    private static IReadOnlyList<BspEntity> Parse(string map) => BspEntities.Parse(Encoding.ASCII.GetBytes(map));

    private static DecodedProperty Model(int index) => Int("DT_BaseEntity", "m_nModelIndex", index);

    private static DecodedProperty Carrier(int train) => Int("DT_BaseEntity", "moveparent", train | (Serial << EntityState.EdictBitCount));

    private static DecodedProperty At(float x) =>
        new(0, new FlatProperty(new SendProperty(SendPropType.Vector, "m_vecOrigin", 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseEntity", null), PropertyValue.FromVector(x, 0f, 0f));

    private static DecodedProperty Int(string table, string name, int value) =>
        new(0, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));

    private static void Put(EntityStateTable table, int index, int classId, string className, params DecodedProperty[] properties)
    {
        table.SetClassName(classId, className);
        table.Apply(new DecodedEntity(index, classId, Serial, EntityUpdateType.Enter, properties));
    }
}
