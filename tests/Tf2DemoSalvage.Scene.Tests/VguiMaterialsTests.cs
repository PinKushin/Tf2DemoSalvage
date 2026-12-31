using System;
using System.IO;
using System.Numerics;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Tests.Assets;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A HUD's materials from frame to frame, over a seek and a pause, and as the draw list hands them on (B1326).</summary>
public sealed class VguiMaterialsTests
{
    private const string Counts = "UnlitGeneric { $basetexture a $vertexcolor 1 $vertexalpha 1 $one 1 $n 0.0 $k 0.1 " +
        "Proxies { Add { srcVar1 $n srcVar2 $one resultVar $n } Multiply { srcVar1 $n srcVar2 $k resultVar $alpha } } }";

    private static VguiMaterialWorld At(float time) => new(time, 0f, null, default, default);

    private static VguiMaterials Of(string vmt, int frames = 10) =>
        new(name => name == "none" ? null : VmtMaterial.Parse(Encoding.UTF8.GetBytes(vmt)), _ => frames);

    /// <summary>How often it was drawn, by the material's own count.</summary>
    private static int Drawn(VguiMaterials materials) => (int)MathF.Round(materials.Bind("a").ShouldNotBeNull().Modulation.W * 10f);

    [Test]
    public void Bind_EachDrawOfAFrame_RunsTheProxiesAgain()
    {
        VguiMaterials materials = Of(Counts);

        materials.Begin(At(1f));
        Drawn(materials).ShouldBe(1);
        Drawn(materials).ShouldBe(2);
        materials.Begin(At(2f));
        Drawn(materials).ShouldBe(3);
    }

    /// <summary>Another map's files: what a name stands for is read again (B1350).</summary>
    [Test]
    public void Forget_WithOtherFiles_ReadsEachMaterialAgain()
    {
        int read = 0;
        VguiMaterials materials = new(
            _ =>
            {
                read++;
                return VmtMaterial.Parse(Encoding.UTF8.GetBytes(Counts));
            },
            static _ => 10);

        materials.Begin(At(1f));
        materials.Bind("a");
        materials.Bind("a");
        read.ShouldBe(1);

        materials.Forget();
        Drawn(materials).ShouldBe(1);
        read.ShouldBe(2);
    }

    /// <summary>D279: a material drawn twice in a frame, each time otherwise, is drawn so again.</summary>
    [Test]
    public void Bind_TwoDrawsOfAPausedFrame_AreEachAsTheyWere()
    {
        VguiMaterials materials = Of(Counts);
        materials.Begin(At(1f));
        (Drawn(materials), Drawn(materials)).ShouldBe((1, 2));

        materials.Begin(At(1f), held: true);

        (Drawn(materials), Drawn(materials)).ShouldBe((1, 2));
    }

    /// <summary>One that is shown first while the viewer is paused, having been hidden before, is drawn as of now and not as when it was last seen.</summary>
    [Test]
    public void Bind_AMaterialShownOnlyOncePaused_IsOfThatMoment()
    {
        VguiMaterials materials = Of("UnlitGeneric { $basetexture a $vertexcolor 1 $vertexalpha 1 Proxies { LinearRamp { rate .1 resultVar $alpha } } }");
        materials.Begin(At(1f));
        Drawn(materials).ShouldBe(1);
        materials.Begin(At(2f));

        materials.Begin(At(2f), held: true);

        Drawn(materials).ShouldBe(2);
    }

    /// <summary>A file that is no texture has no frames, and the HUD paints on.</summary>
    [Test]
    public void TextureFrames_OfABrokenFile_IsNone()
    {
        string root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "broken-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "materials"));

        try
        {
            File.WriteAllBytes(Path.Combine(root, "materials", "a.vtf"), [1, 2, 3]);

            MapAssets.TextureFrames("a", PakFile.Read(ReadOnlyMemory<byte>.Empty), GameArchives.Open(root)).ShouldBe(0);
            MapAssets.TextureFrames("missing", PakFile.Read(ReadOnlyMemory<byte>.Empty), GameArchives.Open(root)).ShouldBe(0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>D279: with the clock where it was the picture stays.</summary>
    [Test]
    public void Bind_AFrameAtTheSameClock_IsDrawnAsBefore()
    {
        VguiMaterials materials = Of(Counts);
        materials.Begin(At(1f), held: false);
        Drawn(materials);

        materials.Begin(At(1f), held: true);
        Drawn(materials).ShouldBe(1);
        materials.Begin(At(1f), held: true);
        Drawn(materials).ShouldBe(1);

        materials.Begin(At(1.1f), held: true);
        Drawn(materials).ShouldBe(2, "a step while paused");
        materials.Begin(At(1.1f), held: false);
        Drawn(materials).ShouldBe(3, "a pause in the demo itself");
    }

    /// <summary>D270: a jump over five frames gives what playing them gave, whether the material was drawn before it or is drawn first after it.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Bind_AfterASeek_IsAsPlayingMadeIt(bool drawnBefore)
    {
        VguiMaterials played = Of(Counts);

        for (int frame = 1; frame <= 6; frame++)
        {
            played.Begin(At(frame));
            played.Bind("a");
        }

        VguiMaterials sought = Of(Counts);

        if (drawnBefore)
        {
            sought.Begin(At(40f));
            sought.Bind("a");
        }

        sought.Restart();

        for (int frame = 1; frame <= 5; frame++)
        {
            sought.Pass(At(frame));
        }

        sought.Begin(At(6f));
        VguiMaterialLook landed = sought.Bind("a").ShouldNotBeNull();
        landed.ShouldBe(played.Bind("a").ShouldNotBeNull() with { Modulation = new Vector4(1f, 1f, 1f, landed.Modulation.W) });
        landed.Modulation.W.ShouldBe(0.6f, 1e-5f);

        sought.Begin(At(7f));
        Drawn(sought).ShouldBe(7);
    }

    /// <summary>What is drawn first a while after the landing has not been drawn on the way.</summary>
    [Test]
    public void Bind_FirstDrawnTwoFramesAfterASeek_StartsFromItsFile()
    {
        VguiMaterials materials = Of(Counts);
        materials.Restart();
        materials.Pass(At(1f));
        materials.Pass(At(2f));
        materials.Begin(At(3f));
        materials.Begin(At(4f));

        Drawn(materials).ShouldBe(1);
    }

    /// <summary>A seek that lands on the clock of the frame before it is no pause.</summary>
    [Test]
    public void Bind_ASeekToTheSameClock_IsReckonedAnew()
    {
        VguiMaterials materials = Of(Counts);
        materials.Begin(At(3f));
        Drawn(materials);
        Drawn(materials);
        materials.Restart();
        materials.Pass(At(3f));

        materials.Begin(At(3f), held: true);

        Drawn(materials).ShouldBe(2);
        materials.Begin(At(3f), held: true);
        Drawn(materials).ShouldBe(2);
    }

    [TestCase(-2, "a")]
    [TestCase(0, "a")]
    [TestCase(9, "a|9")]
    [TestCase(10, null)]
    public void FrameName_OfAFrame_IsReadBack(int frame, string? expected)
    {
        string? name = Of(Counts).FrameName("a", frame);

        name.ShouldBe(expected);

        if (name is not null)
        {
            VguiMaterials.FrameOf(name).ShouldBe(("a", Math.Max(frame, 0)));
        }
    }

    [Test]
    public void DrawTexturedRect_AMaterialWithoutVertexColor_KeepsThePanelsColorOut()
    {
        VguiQuad bare = Quad("UnlitGeneric { $basetexture a $color \"[0 1 0]\" $alpha .5 $frame 3 }");
        (bare.Red, bare.Green, bare.Blue, bare.AlphaTopLeft, bare.AlphaBottomRight).ShouldBe(((byte)255, (byte)255, (byte)255, (byte)255, (byte)255));
        bare.Modulation.ShouldBe(new Vector4(0f, 1f, 0f, 0.5f));
        bare.Texture.ShouldBe("a|3");

        VguiQuad colored = Quad("UnlitGeneric { $basetexture a $vertexcolor 1 $vertexalpha 1 }");
        (colored.Red, colored.Green, colored.Blue, colored.AlphaTopLeft, colored.Modulation).ShouldBe(((byte)1, (byte)2, (byte)3, (byte)100, null));

        Quad(Counts, "none").Modulation.ShouldBeNull("one with no file is drawn as before");
    }

    /// <summary>*Measured* in TF2: a frame past the last binds nothing, and the picture drawn before it shows.</summary>
    [Test]
    public void DrawTexturedRect_AFramePastTheLast_ShowsWhatWasDrawnBefore()
    {
        VguiDrawList list = List(new VguiMaterials(
            name => name == "b" ? VmtMaterial.Parse("UnlitGeneric { $basetexture b $frame 99 }"u8.ToArray()) : null, _ => 10));

        foreach (string name in (ReadOnlySpan<string>)["a", "b"])
        {
            list.DrawSetTexture(name);
            list.DrawTexturedRect(0, 0, 10, 10);
        }

        list.Quads[1].Texture.ShouldBe("a");
    }

    [Test]
    public void DrawTexturedPolygon_OfThreeTriangles_RunsTheProxiesOnce()
    {
        VguiDrawList list = List(Of(Counts));
        list.DrawSetTexture("a");

        list.DrawTexturedPolygon([new(0f, 0f, 0f, 0f), new(10f, 0f, 1f, 0f), new(12f, 5f, 1f, .5f), new(10f, 10f, 1f, 1f), new(0f, 10f, 0f, 1f)]);

        list.Quads.Count.ShouldBe(3);
        list.Quads[2].Modulation.ShouldNotBeNull().W.ShouldBe(0.1f, 1e-5f);
        list.Quads[2].Triangle.ShouldNotBeNull();
    }

    private static VguiQuad Quad(string vmt, string name = "a")
    {
        VguiDrawList list = List(Of(vmt));
        list.DrawSetTexture(name);
        list.DrawTexturedRect(0, 0, 10, 10);
        return list.Quads.ShouldHaveSingleItem();
    }

    private static VguiDrawList List(VguiMaterials materials)
    {
        VguiPanel panel = new(null, "Panel") { Wide = 50, Tall = 30 };
        VguiLayout.InternalSolveTraverse(panel);
        materials.Begin(At(1f));
        VguiDrawList list = new(_ => (64, 64), null, materials);
        list.PushMakeCurrent(panel, false);
        list.DrawSetColor((1, 2, 3, 100));
        return list;
    }

    /// <summary>
    /// The way of a custom HUD, from its files to the texture: a material laid over a `"#base"` in another folder, its texture named with its
    /// extension, and a frame of it.
    /// </summary>
    [Test]
    public void ResolveVguiMaterial_AFrameOfAMaterialOverItsBase_IsThatPicture()
    {
        string root = Path.Combine(TestContext.CurrentContext.WorkDirectory, "frames-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "materials", "speedo", "h"));
        Directory.CreateDirectory(Path.Combine(root, "materials", "speedo", "fonts"));

        try
        {
            File.WriteAllBytes(
                Path.Combine(root, "materials", "speedo", "fonts", "digits.vtf"),
                VtfFixture.Build(VtfFormat.Bgr888, width: 1, height: 1, mips: 1, images: [1, 1, 1, 2, 2, 2, 3, 3, 3], frames: 3));
            File.WriteAllText(Path.Combine(root, "materials", "speedo", "fonts", "font.vmt"), "\"UnlitGeneric\" { $basetexture \"speedo/fonts/digits.vtf\" $additive 1 }");
            File.WriteAllText(Path.Combine(root, "materials", "speedo", "h", "d.vmt"), "\"#base\" \"../fonts/font.vmt\"\n\"UnlitGeneric\" { $FRAME 2 }");

            GameArchives archives = GameArchives.Open(root);
            PakFile none = PakFile.Read(ReadOnlyMemory<byte>.Empty);
            VguiMaterials materials = new(name => MapAssets.ReadVguiMaterial(name, none, archives), texture => MapAssets.TextureFrames(texture, none, archives));
            materials.Begin(At(1f));
            int frame = materials.Bind("speedo/h/d").ShouldNotBeNull().Frame;
            string name = materials.FrameName("speedo/h/d", frame).ShouldNotBeNull();

            MapTexture texture = MapAssets.ResolveVguiMaterial(NullLogger.Instance, name, none, archives, 4096).ShouldNotBeNull();

            frame.ShouldBe(2);
            texture.IsAdditive.ShouldBeTrue("the material's own blend goes with each of its frames");
            texture.Image.ToRgba(1, 1)[0].ShouldBe((byte)3);
            MapAssets.ResolveVguiMaterial(NullLogger.Instance, "speedo/h/d", none, archives, 4096).ShouldNotBeNull().Image.ToRgba(1, 1)[0].ShouldBe((byte)1, "the control");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
