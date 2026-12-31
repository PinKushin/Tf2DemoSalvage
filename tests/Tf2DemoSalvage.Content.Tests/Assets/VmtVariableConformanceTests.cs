using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>Which variable the material system makes of a `.vmt` line (materialsystem.dll `0x180008d70`, `0x180005fd0`; B1326).</summary>
public sealed class VmtVariableConformanceTests
{
    [TestCase("0", MaterialVarType.Whole, 0f, 4)]
    [TestCase("-12", MaterialVarType.Whole, -12f, 4)]
    [TestCase("0.0", MaterialVarType.Number, 0f, 4)]
    [TestCase(".5", MaterialVarType.Number, 0.5f, 4)]
    [TestCase("99999999999", MaterialVarType.Text, 99999999999f, 4)]
    [TestCase("99999999999.5", MaterialVarType.Number, 99999999999f, 4)]
    [TestCase("[2 3]", MaterialVarType.Vector, 2f, 2)]
    [TestCase("{ 255 0 0 }", MaterialVarType.Vector, 1f, 3)]
    [TestCase("$other", MaterialVarType.Text, 0f, 4)]
    [TestCase("7up", MaterialVarType.Text, 7f, 4)]
    [TestCase("center .5 .5 scale 1 1 rotate 0 translate 0 0", MaterialVarType.Matrix, 0f, 4)]
    [TestCase("center .5 .5", MaterialVarType.Text, 0f, 4)]
    public void Of_AValue_HasTheTypeItsTextHas(string text, MaterialVarType type, float number, int size)
    {
        MaterialVariable read = MaterialVariable.Of(text).ShouldNotBeNull();

        (read.Type, read.Size).ShouldBe((type, size));
        read.X.ShouldBe(number, 1e-5f);
    }

    [TestCase("")]
    [TestCase(null)]
    [TestCase("[ ]")]
    [TestCase("[x]")]
    public void Of_NoValue_IsNoVariable(string? text) => MaterialVariable.Of(text).ShouldBeNull();

    /// <summary>"Error! Variable "$color" is multiply defined": *seen* in TF2, which draws the first.</summary>
    [TestCase("$color a $color b", "a")]
    [TestCase("$color a $COLOR b", "a")]
    [TestCase("$color a \">=DX90\" { $color b }", "b")]
    [TestCase("\">=DX90\" { $color b } $color a", "b")]
    [TestCase("\">=DX90\" { $color b $color c } $color a", "b")]
    [TestCase("$color a \"srgb?$color\" b", "b")]
    [TestCase("\"srgb?$color\" b $color a", "b")]
    public void Parse_AParameterTwice_KeepsTheFirst(string body, string expected) => Read(body).Value("$color").ShouldBe(expected);

    [Test]
    public void Parse_AFlagTwice_IsAsTheLastSetIt() => Read("$vertexcolor 1 $vertexcolor 0").TakesVertexColour.ShouldBeFalse();

    [Test]
    public void Parse_AProxyArgumentTwice_KeepsTheFirst() =>
        Read("Proxies { Add { srcVar1 a srcVar1 b } }").Proxies.ShouldHaveSingleItem().Argument("SRCVAR1").ShouldBe("a");

    /// <summary>A custom HUD's material: its own keys first, then each base's in turn, the proxies with them.</summary>
    [Test]
    public void Load_OverItsBases_TakesWhatItDoesNotSayItself()
    {
        VmtMaterial read = VmtMaterial.Load(
            Encoding.UTF8.GetBytes("\"#base\" one.vmt\n\"#base\" two.vmt\n\"#base\" missing.txt\nUnlitGeneric { $a own }"),
            path => path switch
            {
                "materials/h/one.vmt" => "UnlitGeneric { $a 1 $b 1 }"u8.ToArray(),
                "materials/h/two.vmt" => "UnlitGeneric { $b 2 $c 2 $d \"\" Proxies { Add { srcVar1 $a } Add { srcVar1 $b } } }"u8.ToArray(),
                _ => null,
            },
            "materials/h/x.vmt");

        read.Shader.ShouldBe("UnlitGeneric");
        (read.Value("$a"), read.Value("$b"), read.Value("$c"), read.Value("$d")).ShouldBe(("own", "1", "2", string.Empty));
        read.Proxies.Count.ShouldBe(2);
    }

    /// <summary>`#BASE` is `#base` (`Q_stricmp`), and a patch's own included file may stand on one.</summary>
    [Test]
    public void Load_APatchOfAMaterialOverItsBase_HasTheBases()
    {
        VmtMaterial read = VmtMaterial.Load(
            "patch { include materials/h/x.vmt insert { $c 3 } }"u8.ToArray(),
            path => path switch
            {
                "materials/h/x.vmt" => "#BASE one.vmt\nUnlitGeneric { $a own }"u8.ToArray(),
                "materials/h/one.vmt" => "UnlitGeneric { $a 1 $b 1 }"u8.ToArray(),
                _ => null,
            });

        (read.Value("$a"), read.Value("$b"), read.Value("$c")).ShouldBe(("own", "1", "3"));
    }

    private static VmtMaterial Read(string body) => VmtMaterial.Parse(Encoding.UTF8.GetBytes("UnlitGeneric { " + body + " }"));
}
