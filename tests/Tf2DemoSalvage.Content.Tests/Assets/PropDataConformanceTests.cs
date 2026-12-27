using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>`CPropData` (`props_shared.cpp:141-490`) and the model text it reads (`studio.h:2310`), B1037.</summary>
[TestFixture]
public sealed class PropDataConformanceTests
{
    private const string File = """
        "PropData.txt"
        {
            "Bottle" { "health" "5" "physicsmode" "3" "breakable_model" "Glass" "breakable_count" "4" "world_interactions" { "onworldimpact" "bloodsplat" } }
            "Middle" { "base" "Bottle" "health" "7" "breakable_skin" "2" "physicsmode" "1" }
            "Lost" { "base" "NoSuch" "health" "9" }
            "Still" { "allowstatic" "1" }
            "BreakableModels"
            {
                "WoodChunks" { "models/w1.mdl" "1" }
                "GlassChunks" { "models/g1.mdl" "1" "models/g2.mdl" "1" "models/g3.mdl" "1" }
            }
        }
        """;

    private static PropData Data(bool there = true) =>
        PropData.Read(path => there && path == "scripts/propdata.txt" ? Encoding.ASCII.GetBytes(File) : null);

    private static (PropDataResult Result, PropSettings Prop) Parsed(string block, PropSettings prop, Vector3 size = default, bool there = true)
    {
        PropDataResult result = Data(there).Parse(Encoding.ASCII.GetBytes("\"mdlkeyvalue\" { " + block + " }"), ref prop, size);
        return (result, prop);
    }

    /// <summary>`SetPhysicsMode` (`physpropclientside.cpp:80-84`) takes a mode only over `AUTODETECT`: the map's word stands, then the base's, then the model's.</summary>
    [TestCase(0, "\"prop_data\" { \"physicsmode\" \"2\" }", 2)]
    [TestCase(1, "\"prop_data\" { \"physicsmode\" \"2\" }", 1)]
    [TestCase(0, "\"prop_data\" { \"base\" \"Middle\" \"physicsmode\" \"2\" }", 3)]
    [TestCase(0, "\"prop_data\" { }", 0)]
    public void Parse_APhysicsMode_IsTheFirstToNameOne(int map, string block, int expected) =>
        Parsed(block, new PropSettings { PhysicsMode = map }).Prop.PhysicsMode.ShouldBe(expected);

    /// <summary>`ParsePropFromKV`: each later block writes over the one below it, and a key it has not leaves what was there (`:345-380`).</summary>
    [Test]
    public void Parse_ABaseOfABase_LeavesEachKeyToTheNearestThatHasIt()
    {
        (PropDataResult result, PropSettings prop) = Parsed(
            "\"prop_data\" { \"base\" \"Middle\" \"breakable_count\" \"6\" }", new PropSettings { Health = 90 }, new Vector3(64f, 2f, 40f));

        result.ShouldBe(PropDataResult.Succeeded);
        (prop.Health, prop.BreakableModel, prop.BreakableSkin, prop.BreakableCount).ShouldBe((7, "Glass", 2, 6));

        // `:382-389`: 64 by 40 over 32 by 32, the smallest side thrown away, is 2.5.
        prop.MaxBreakableSize.ShouldBe(2);
        prop.Interactions.ShouldBe(1 << PropData.WorldBloodsplat, "its base's own section");
    }

    /// <summary>`:275-281`: "if ( iBaseResult != … ) return iBaseResult" before anything of its own is read.</summary>
    [TestCase("\"prop_data\" { \"base\" \"NoSuch\" \"health\" \"3\" }", true, PropDataResult.FailedBadData)]
    [TestCase("\"prop_data\" { \"base\" \"Lost\" \"health\" \"3\" }", true, PropDataResult.FailedBadData)]
    [TestCase("\"prop_data\" { \"base\" \"Bottle\" \"health\" \"3\" }", false, PropDataResult.FailedNoData)]
    [TestCase("\"other\" { \"health\" \"3\" }", true, PropDataResult.FailedNoData)]
    public void Parse_WithNoSuchBaseOrBlock_LeavesThePropAsTheMapMadeIt(string block, bool there, PropDataResult expected)
    {
        PropSettings map = new() { Health = 90 };
        Parsed(block, map, there: there).ShouldBe((expected, map));
    }

    /// <summary>Not the engine's, which follows them for ever: a map's own file must not end the program.</summary>
    [Test]
    public void Parse_ABaseThatNamesItself_IsABaseItDoesNotHave()
    {
        PropData data = PropData.Read(static path => path == "scripts/propdata.txt" ? "\"p\" { \"A\" { \"base\" \"A\" \"health\" \"3\" } }"u8.ToArray() : null);
        PropSettings prop = new() { Health = 90 };

        data.Parse("\"m\" { \"prop_data\" { \"base\" \"A\" } }"u8, ref prop, default).ShouldBe(PropDataResult.FailedBadData);
        prop.Health.ShouldBe(90);
    }

    /// <summary>`:410-418`.</summary>
    [TestCase("\"prop_data\" { \"base\" \"Still\" }", PropDataResult.SucceededAllowedStatic)]
    [TestCase("\"prop_data\" { \"allowstatic\" \"1\" }", PropDataResult.SucceededAllowedStatic)]
    [TestCase("\"prop_data\" { \"allowstatic\" \"0\" }", PropDataResult.Succeeded)]
    public void Parse_AModelThatMayBeStatic_SaysSo(string block, PropDataResult expected) =>
        Parsed(block, default).Result.ShouldBe(expected);

    /// <summary>`:256-262`: a model's interactions stand beside its `prop_data` and not in it.</summary>
    [TestCase("\"prop_data\" { } \"world_interactions\" { \"onworldimpact\" \"BLOODSPLAT\" }", 1 << PropData.WorldBloodsplat)]
    [TestCase("\"prop_data\" { \"world_interactions\" { \"onworldimpact\" \"bloodsplat\" } }", 0)]
    [TestCase("\"prop_data\" { } \"fire_interactions\" { \"flammable\" \"yes\" }", 1 << 8)]
    public void Parse_AnInteraction_IsReadBesideTheModelsBlock(string block, int expected) =>
        Parsed(block, default).Prop.Interactions.ShouldBe(expected);

    /// <summary>`GetRandomChunkModel` (`:461-490`): a section by how it begins, and "don't pick anything over the specified size".</summary>
    [TestCase("Glass", -1, 3)]
    [TestCase("Glass", 0, 1)]
    [TestCase("Glass", 1, 2)]
    [TestCase("Glass", 9, 3)]
    [TestCase("glass", 9, 0)]
    [TestCase("Stone", 9, 0)]
    public void Pieces_OfASection_AreThoseNoLargerThanAsked(string section, int largest, int expected)
    {
        Data().Pieces(section, largest).Count.ShouldBe(expected);
        Data().Pieces("Wood", 0).ShouldBe(["models/w1.mdl"], "the control");
    }

    /// <summary>`SmallestAxis` (`:66-77`), whose ties go to the later axis.</summary>
    [TestCase(1f, 2f, 3f, 0)]
    [TestCase(2f, 1f, 3f, 1)]
    [TestCase(3f, 2f, 1f, 2)]
    [TestCase(1f, 1f, 3f, 1)]
    [TestCase(1f, 3f, 1f, 2)]
    [TestCase(3f, 1f, 1f, 2)]
    public void SmallestAxis_OfThreeSides_IsTheEngines(float x, float y, float z, int expected) =>
        PropData.SmallestAxis(new Vector3(x, y, z)).ShouldBe(expected);

    /// <summary>`KeyValueText()`: `keyvaluesize != 0 ? this + keyvalueindex : NULL`.</summary>
    [TestCase(400, 6, "a { }")]
    [TestCase(400, 0, "")]
    [TestCase(4000, 6, "")]
    public void KeyValueText_OfAModel_IsWhereItsHeaderPutsIt(int at, int size, string expected)
    {
        byte[] model = new byte[420];
        BinaryPrimitives.WriteInt32LittleEndian(model.AsSpan(312), at);
        BinaryPrimitives.WriteInt32LittleEndian(model.AsSpan(316), size);
        Encoding.ASCII.GetBytes("a { }", model.AsSpan(400));

        Encoding.ASCII.GetString(StudioModel.KeyValueText(model).Span).ShouldBe(expected);
    }
}
