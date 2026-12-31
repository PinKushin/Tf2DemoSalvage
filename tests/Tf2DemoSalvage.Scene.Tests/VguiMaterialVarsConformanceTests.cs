using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What TF2's proxies make of a HUD material's variables (B1326): mathproxy.cpp, functionproxy.cpp, proxyplayer.cpp and the rest.</summary>
/// <remarks>The rows of `Look_*` were also drawn by TF2 itself, on 2026-12-31, as squares in a test HUD beside ours.</remarks>
public sealed class VguiMaterialVarsConformanceTests
{
    private const string Head = "UnlitGeneric { $basetexture vgui/white $vertexcolor 1 $vertexalpha 1 ";

    private static VguiMaterialWorld At(float time, Vector3? center = null, Vector3 velocity = default) =>
        new(time, 0.1f, center, velocity, (300f, 2000.002f));

    private static VguiMaterialVars Vars(string body, int frames = 10) =>
        VguiMaterialVars.Of(VmtMaterial.Parse(Encoding.UTF8.GetBytes(Head + body + " }")), texture => texture == "vgui/white" ? frames : 1).ShouldNotBeNull();

    private static float Reckoned(string result, string proxy, params string[] more)
    {
        VguiMaterialVars vars = Vars($"$x {result} $a 7 $b 2 $f 7.5 $z 0 $n -7.5 $v \"[1 2 3]\" {string.Join(' ', more)} Proxies {{ {proxy} }}");
        vars.Bind(At(0f));
        return vars["$x"].X;
    }

    /// <summary>A proxy reckons in the type of what it writes to: 7 / 2 is 3 into a whole number.</summary>
    [TestCase("0", "Divide { srcVar1 $a srcVar2 $b resultVar $x }", 3f)]
    [TestCase("0.0", "Divide { srcVar1 $a srcVar2 $b resultVar $x }", 3.5f)]
    [TestCase("0.0", "Divide { srcVar1 $a srcVar2 $z resultVar $x }", 7f)]
    [TestCase("0", "Divide { srcVar1 $a srcVar2 $z resultVar $x }", 7f)]
    [TestCase("0", "Add { srcVar1 $f srcVar2 $f resultVar $x }", 14f)]
    [TestCase("0.0", "Add { srcVar1 $f srcVar2 $f resultVar $x }", 15f)]
    [TestCase("0.0", "Subtract { srcVar1 $a srcVar2 $f resultVar $x }", -0.5f)]
    [TestCase("0.0", "Multiply { srcVar1 $a srcVar2 $f resultVar $x }", 52.5f)]
    [TestCase("0.0", "SelectFirstIfNonZero { srcVar1 $z srcVar2 $f resultVar $x }", 7.5f)]
    [TestCase("0.0", "SelectFirstIfNonZero { srcVar1 $a srcVar2 $f resultVar $x }", 7f)]
    [TestCase("0.0", "LessOrEqual { srcVar1 $a srcVar2 $a lessEqualVar $b greaterVar $f resultVar $x }", 2f)]
    [TestCase("0.0", "LessOrEqual { srcVar1 $f srcVar2 $a lessEqualVar $b greaterVar $f resultVar $x }", 7.5f)]
    [TestCase("0.0", "Clamp { srcVar1 $f min 9 max 8 resultVar $x }", 8f)]
    [TestCase("0.0", "Clamp { srcVar1 $z min \"$v[1]\" max \"$v[2]\" resultVar $x }", 2f)]
    [TestCase("0.0", "Clamp { srcVar1 $f resultVar $x }", 1f)]
    [TestCase("0", "Equals { srcVar1 $f resultVar $x }", 7f)]
    [TestCase("0.0", "Equals { srcVar1 $f resultVar $x }", 7.5f)]
    [TestCase("0.0", "Frac { srcVar1 $n resultVar $x }", -0.5f)]
    [TestCase("0.0", "Int { srcVar1 $n resultVar $x }", -7f)]
    [TestCase("0.0", "Abs { srcVar1 $n resultVar $x }", 7.5f)]
    [TestCase("0", "Clamp { srcVar1 $a min 0 max 3.9 resultVar $x }", 3f)]
    [TestCase("0", "Int { srcVar1 $f resultVar $x }", 7f)]
    [TestCase("0", "SelectFirstIfNonZero { srcVar1 $z srcVar2 $f resultVar $x }", 7f)]
    [TestCase("0.0", "Sine { sinePeriod 0 sineMin 2 sineMax 4 resultVar $x }", 3f)]
    [TestCase("0.0", "WrapMinMax { srcVar1 $f minVal 0 maxVal 2 resultVar $x }", 1.5f)]
    [TestCase("0.0", "WrapMinMax { srcVar1 $n minVal 0 maxVal 2 resultVar $x }", 0.5f)]
    [TestCase("0.0", "WrapMinMax { srcVar1 $f minVal 3 maxVal 2 resultVar $x }", 3f)]
    [TestCase("0.0", "Exponential { srcVar1 $z scale 3 resultVar $x }", 3f)]
    public void Bind_OneProxy_GivesTheEnginesNumber(string result, string proxy, float expected) =>
        Reckoned(result, proxy).ShouldBe(expected, 1e-5f);

    /// <summary>Into a color or another vector each component is reckoned by itself, and the first is read here.</summary>
    [TestCase("Add { srcVar1 $v srcVar2 $u resultVar $x }", 5f, 7f, 9f)]
    [TestCase("Subtract { srcVar1 $u srcVar2 $v resultVar $x }", 3f, 3f, 3f)]
    [TestCase("Multiply { srcVar1 $v srcVar2 $h resultVar $x }", 0.5f, 1f, 1.5f)]
    [TestCase("Divide { srcVar1 $u srcVar2 $v resultVar $x }", 4f, 2.5f, 2f)]
    [TestCase("Clamp { srcVar1 $v min 2 max 2.5 resultVar $x }", 2f, 2f, 2.5f)]
    [TestCase("LessOrEqual { srcVar1 $h srcVar2 $h lessEqualVar $v greaterVar $u resultVar $x }", 1f, 2f, 3f)]
    [TestCase("Int { srcVar1 $w resultVar $x }", 1f, -2f, 0f)]
    [TestCase("Frac { srcVar1 $w resultVar $x }", 0.5f, -0.5f, 0.25f)]
    [TestCase("Abs { srcVar1 $h resultVar $x }", 0.5f, 0.5f, 0.5f)]
    [TestCase("SelectFirstIfNonZero { srcVar1 $small srcVar2 $v resultVar $x }", 1f, 2f, 3f)]
    [TestCase("SelectFirstIfNonZero { srcVar1 $h srcVar2 $v resultVar $x }", 0.5f, 0.5f, 0.5f)]
    public void Bind_IntoAVector_ReckonsEachComponent(string proxy, float x, float y, float z)
    {
        VguiMaterialVars vars = Vars(
            $"$x \"[0 0 0]\" $v \"[1 2 3]\" $u \"[4 5 6]\" $h 0.5 $w \"[1.5 -2.5 .25]\" $small \"[.005 0 0]\" Proxies {{ {proxy} }}");

        vars.Bind(At(0f));

        vars["$x"].X.ShouldBe(x, 1e-5f);
        vars["$x"].Y.ShouldBe(y, 1e-5f);
        vars["$x"].Z.ShouldBe(z, 1e-5f);
    }

    /// <summary>What does not fit in an `int` is the lowest there is (`cvttss2si`); KNISH's key display says of it that "Frac goes wrong on huge numbers".</summary>
    [Test]
    public void Bind_TheFractionOfAHugeNumber_IsTheMistakeOfTheEngines() =>
        Reckoned("0.0", "Frac { srcVar1 $huge resultVar $x }", "$huge 99999999999.0").ShouldBe(99999999999f + 2147483648f);

    /// <summary>`SetFloatValue` of a whole number's sum makes it a float for good: 7 / 2 is 3 the first time and 3.5 the next.</summary>
    [Test]
    public void Bind_Twice_AWholeNumberHasBecomeAFloat()
    {
        VguiMaterialVars vars = Vars("$x 0 $a 7 $b 2 Proxies { Divide { srcVar1 $a srcVar2 $b resultVar $x } }");

        vars.Bind(At(0f));
        vars["$x"].X.ShouldBe(3f);
        vars.Bind(At(0f));
        vars["$x"].X.ShouldBe(3.5f);
    }

    [Test]
    public void Bind_IntoOneComponent_LeavesTheOthers()
    {
        VguiMaterialVars vars = Vars("$c \"[1 2 3]\" $a 7 Proxies { Equals { srcVar1 $a resultVar \"$c[1]\" } }");

        vars.Bind(At(0f));

        vars["$c"].ShouldBe(new Vector3(1f, 7f, 3f));
    }

    [Test]
    public void Bind_OfTheGame_ReadsThePlayerTheClockAndTheWater()
    {
        VguiMaterialVars vars = Vars(
            "$p \"[0 0 0]\" $s 0.0 $t 0.0 $w 0.0 $r 0.0 $cheapwaterstartdistance 0.0 $cheapwaterenddistance 0.0 Proxies { " +
            "PlayerPosition { scale 1 resultVar $p } PlayerSpeed { resultVar $s } CurrentTime { resultVar $t } " +
            "WaterLOD { dummy 0 } Sine { sinePeriod 4 sineMin 2 sineMax 6 resultVar $w } LinearRamp { rate 3 initialValue 1 resultVar $r } }");

        vars.Bind(At(1f, new Vector3(1f, 2f, 3f), new Vector3(300f, 400f, 0f)));

        vars["$p"].ShouldBe(new Vector3(1f, 2f, 3f));
        vars["$s"].X.ShouldBe(2.5f, 1e-5f, "500 by the scale's default of 0.005");
        vars["$t"].X.ShouldBe(1f);
        vars["$w"].X.ShouldBe(6f, 1e-5f, "a quarter of its period in");
        vars["$r"].X.ShouldBe(4f);
        (vars["$cheapwaterstartdistance"].X, vars["$cheapwaterenddistance"].X).ShouldBe((300f, 2000.002f));
    }

    [Test]
    public void Bind_WithNoLocalPlayer_LeavesWhatIsHis()
    {
        VguiMaterialVars vars = Vars("$s 9.0 Proxies { PlayerSpeed { resultVar $s } }");

        vars.Bind(At(1f));

        vars["$s"].X.ShouldBe(9f);
    }

    /// <summary>`CBaseAnimatedTextureProxy`: at 10 a second, 0.35 is frame 3; past the last it goes round, or shows the last for that one frame.</summary>
    [TestCase("", 0.35f, 3)]
    [TestCase("", 1.05f, 0)]
    [TestCase("animationNoWrap 1", 1.05f, 9)]
    [TestCase("animationNoWrap 1", 1.35f, 3)]
    public void Look_AnAnimatedTexture_IsAtItsFrame(string more, float time, int expected)
    {
        VguiMaterialVars vars = Vars(
            $"Proxies {{ AnimatedTexture {{ animatedTextureVar $basetexture animatedTextureFrameNumVar $frame animatedTextureFrameRate 10 {more} }} }}");

        vars.Bind(At(time));

        vars.Look.Frame.ShouldBe(expected);
    }

    /// <summary>It counts the frames of the texture it names, and does nothing where the variable is none (baseanimatedtextureproxy.cpp:87).</summary>
    [TestCase("$detail vgui/other $n 7", "$detail", 0f)]
    [TestCase("$mine vgui/white $n 7", "$mine", 7f)]
    public void Bind_AnAnimatedTextureOfAnother_GoesByThatOne(string body, string texture, float expected)
    {
        VguiMaterialVars vars = Vars($"{body} Proxies {{ AnimatedTexture {{ animatedTextureVar {texture} animatedTextureFrameNumVar $n animatedTextureFrameRate 10 }} }}");

        vars.Bind(At(0.35f));

        vars["$n"].X.ShouldBe(expected);
    }

    /// <summary>A parameter of the shader's is there though the file does not say it; one of another shader's is not.</summary>
    [TestCase("$envmapmaskframe", true)]
    [TestCase("$phongboost", true)]
    [TestCase("$selfillumtint", false)]
    public void Bind_IntoAParameterTheFileLeavesOut_RunsWhereTheShaderHasIt(string parameter, bool runs) =>
        (VguiMaterialVars.Of(VmtMaterial.Parse(Encoding.UTF8.GetBytes(Head + $"$a 7 Proxies {{ Equals {{ srcVar1 $a resultVar {parameter} }} }} }}")), _ => 1) is not null).ShouldBe(runs);

    [Test]
    public void Look_ATextureTransform_IsTheMatrixOfItsParts()
    {
        VguiMaterialVars vars = Vars(
            "$s \"[2 1]\" $m \"[.25 0]\" Proxies { TextureTransform { scaleVar $s translateVar $m resultVar $basetexturetransform } }");

        vars.Bind(At(0f));

        vars.Look.Transform.ShouldBe(MaterialProxies.TextureTransformOf((0.5f, 0.5f), (2f, 1f), 0f, (0.25f, 0f)));
    }

    /// <summary>One it names and cannot find is the material system's dummy, a 0: a scale of nothing (materialsystem.dll `0x180006bd0`).</summary>
    [Test]
    public void Look_ATextureTransformOfAMissingScale_IsOfNoSize()
    {
        VguiMaterialVars vars = Vars("Proxies { TextureTransform { scaleVar $nosuch resultVar $basetexturetransform } }");

        vars.Bind(At(0f));

        vars.Look.Transform.ShouldBe(MaterialProxies.TextureTransformOf((0.5f, 0.5f), (0f, 0f), 0f, (0f, 0f)));
    }

    /// <summary>A number written over the transform leaves none (BaseVSShader.cpp:317).</summary>
    [Test]
    public void Look_ATransformWrittenOverByANumber_IsNone()
    {
        VguiMaterialVars vars = Vars("$s \"[2 1]\" Proxies { TextureTransform { scaleVar $s resultVar $basetexturetransform } CurrentTime { resultVar $basetexturetransform } }");

        vars.Bind(At(1f));

        vars.Look.Transform.ShouldBeNull();
    }

    /// <summary>`$color` goes through the gamma curve, but for what is above 1; text is black, and a proxy may write to it.</summary>
    [TestCase("$color \"[1 0 0]\"", 1f, 0f, 1f)]
    [TestCase("$color \"[1 0 0]\" $color \"[0 1 0]\"", 1f, 0f, 1f)]
    [TestCase("$red \"[1 0 0]\" $color \"$red\"", 0f, 0f, 1f)]
    [TestCase("$red \"[1 0 0]\" $color \"$red\" Proxies { Equals { srcVar1 $red resultVar $color } }", 1f, 0f, 1f)]
    [TestCase("$red \"[1 0 0]\" $t \"$red\" $color \"[0 1 0]\" Proxies { Equals { srcVar1 $red resultVar $t } Equals { srcVar1 $t resultVar $color } }", 0f, 0f, 1f)]
    [TestCase("$color \"[2 1 1]\"", 2f, 1f, 1f)]
    [TestCase("$color2 \"[.5 .5 .5]\" $alpha .9", 0.217638f, 0.217638f, 0.9f)]
    [TestCase("$color \"{ 255 0 0 }\" $alpha 3", 1f, 0f, 1f)]
    public void Look_OfAColor_IsAsTf2DrawsIt(string body, float red, float green, float alpha)
    {
        VguiMaterialVars vars = Vars(body);

        vars.Bind(At(0f));

        Vector4 drawn = vars.Look.Modulation;
        drawn.X.ShouldBe(red, 1e-5f);
        drawn.Y.ShouldBe(green, 1e-5f);
        drawn.W.ShouldBe(alpha, 1e-5f);
    }

    /// <summary>A proxy that names what is not there is dropped, and the others run.</summary>
    [Test]
    public void Bind_AProxyOfAMissingVariable_IsDroppedAlone()
    {
        VguiMaterialVars vars = Vars(
            "$x 1.0 $y 1.0 $a 7 Proxies { Equals { srcVar1 $nosuch resultVar $x } Equals { srcVar1 $a resultVar $y } Clamp { srcVar1 $a max $nosuch resultVar $x } equals { srcVar1 $a resultVar $x } }");

        vars.Bind(At(0f));

        vars["$x"].X.ShouldBe(1f, "nor is there a proxy \"equals\": the names are compared as written");
        vars["$y"].X.ShouldBe(7f);
    }

    [Test]
    public void Of_WhatDrawsAsItsPanelSays_IsNothing()
    {
        VguiMaterialVars.Of(VmtMaterial.Parse(Encoding.UTF8.GetBytes(Head + "}")), _ => 1).ShouldBeNull();
        VguiMaterialVars.Of(VmtMaterial.Parse("UnlitTwoTexture { $color \"[1 0 0]\" }"u8.ToArray()), _ => 1).ShouldBeNull();

        VguiMaterialLook bare = VguiMaterialVars.Of(VmtMaterial.Parse("UnlitGeneric { $basetexture a }"u8.ToArray()), _ => 1).ShouldNotBeNull().Look;
        (bare.VertexColor, bare.VertexAlpha).ShouldBe((false, false));
    }

    /// <summary>Two proxies of one draw take two numbers, as from TF2's one stream (mathproxy.cpp:663).</summary>
    [Test]
    public void Bind_TwoNoises_AreNotTheSame()
    {
        VguiMaterialVars vars = Vars("$x \"[0 0 0]\" Proxies { UniformNoise { resultVar \"$x[0]\" } UniformNoise { resultVar \"$x[1]\" } }");

        vars.Bind(At(3f));

        vars["$x"].X.ShouldNotBe(vars["$x"].Y);
    }

    /// <summary>Above Valve (D270): the noise is of the moment, and the same one gives the same number.</summary>
    [Test]
    public void Bind_Noise_IsWithinItsBoundsAndTheMomentsOwn()
    {
        VguiMaterialVars vars = Vars(
            "$x 0.0 $g 0.0 Proxies { UniformNoise { minVal 3 maxVal 5 resultVar $x } GaussianNoise { mean 4 halfwidth 9 minVal 3 maxVal 5 resultVar $g } }");
        List<float> drawn = [];

        for (int at = 0; at < 100; at++)
        {
            vars.Bind(At(at));
            (float even, float normal) = (vars["$x"].X, vars["$g"].X);
            even.ShouldBeInRange(3f, 5f);
            normal.ShouldBeInRange(3f, 5f);
            vars.Bind(At(at));
            (vars["$x"].X, vars["$g"].X).ShouldBe((even, normal));
            drawn.Add(even);
        }

        new HashSet<float>(drawn).Count.ShouldBeGreaterThan(90);
    }

    [Test]
    public void Look_AMatrixRotateAndAScroll_MoveThePicture()
    {
        VguiMaterialVars turned = Vars("Proxies { MatrixRotate { angle 90 resultVar $basetexturetransform } }");
        turned.Bind(At(0f));
        (float s, float t) = turned.Look.Transform.ShouldNotBeNull().Apply(1f, 0f);
        (MathF.Round(s, 5), MathF.Round(t, 5)).ShouldBe((0f, 1f));

        VguiMaterialVars about = Vars("$axis \"[2 0 0]\" Proxies { MatrixRotate { angle 60 axisVar $axis resultVar $basetexturetransform } }");
        about.Bind(At(0f));
        (s, t) = about.Look.Transform.ShouldNotBeNull().Apply(1f, 1f);
        (MathF.Round(s, 5), MathF.Round(t, 5)).ShouldBe((1f, 0.5f), "about the way across, a height is seen aslant");

        VguiMaterialVars scrolled = Vars("Proxies { TextureScroll { textureScrollVar $basetexturetransform textureScrollRate .5 textureScrollAngle 0 } }");
        scrolled.Bind(At(0.5f));
        scrolled.Look.Transform.ShouldNotBeNull().Apply(0f, 0f).S.ShouldBe(0.25f, 1e-5f);
    }
}
