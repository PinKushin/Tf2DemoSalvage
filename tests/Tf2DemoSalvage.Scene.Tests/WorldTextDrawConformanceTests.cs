using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `C_PointWorldText`'s layout, box and draw (`c_point_worldtext.cpp:647-923`; B1201). Of the first font, `TF2 Build`, 64 texels on a sheet of 1024 by 512:
/// `{'!', 67, 182, 24, 56, 6, 50, 16}`, and the space goes on by 25.
/// </summary>
public sealed class WorldTextDrawConformanceTests
{
    private static readonly Vector3 ViewRight = Vector3.UnitX, ViewUp = Vector3.UnitY;

    /// <summary>At 64 units a texel is a unit: 6 left of the pen and 50 above the line, 24 by 56, its own place on the sheet. Unturned, right is −Y.</summary>
    [Test]
    public void Build_OneLetter_IsAQuadWhereItsFontSays()
    {
        List<DetailSpriteVertex> corners = Built(Text("!", size: 64f), new Vector3(100f, 200f, 300f));

        corners.Count.ShouldBe(6);
        (Place(corners[0]), Place(corners[2])).ShouldBe((new Vector3(100f, 206f, 350f), new Vector3(100f, 182f, 294f)));
        (corners[0].U, corners[0].V, corners[2].U, corners[2].V).ShouldBe((67f / 1024f, 182f / 512f, 91f / 1024f, 238f / 512f));
        (corners[0].Red, corners[0].Green, corners[0].Blue, corners[0].Alpha).ShouldBe((1f, 2f / 255f, 3f / 255f, 128f / 255f));
    }

    /// <summary>The pen goes on by the letter and the spacing, both scaled; a space moves it and draws nothing; a new line begins under the first letter.</summary>
    [Test]
    public void Build_LettersASpaceAndALine_AreWhereThePenIs()
    {
        List<DetailSpriteVertex> corners = Built(Text("!! !\n!", size: 32f, spacing: (2f, 4f)), Vector3.Zero);

        // Halved: 16 and 2 a letter, 25 and 2 for the space, 64 and 4 down.
        Starts(corners).ShouldBe([(3f, 25f), (3f - 9f, 25f), (3f - 9f - 9f - 13.5f, 25f), (3f, 25f - 34f)]);
    }

    /// <summary>`(unsigned)( nChar ) - 32`, held to 94: a byte past the `~`, or below the space, is the `~`.</summary>
    [TestCase((byte)0xE9)]
    [TestCase((byte)0x7F)]
    [TestCase((byte)0x09)]
    public void Letter_OneTheFontHasNot_IsTheTilde(byte letter)
    {
        WorldTextFont font = WorldTextFonts.Of(0);

        WorldTextFonts.Letter(font, letter).ShouldBe(WorldTextFonts.Letter(font, (byte)'~'));
        WorldTextFonts.Letter(font, (byte)'!').ShouldBe(new WorldTextLetter(67, 182, 24, 56, 6, 50, 16), "the control");
    }

    /// <summary>The tables are whole: each of the five has the 95 letters, in their order.</summary>
    [Test]
    public void Of_EveryFont_HasItsLettersInOrder()
    {
        for (int number = 0; number < ClientWorldText.Fonts; number++)
        {
            short[] letters = WorldTextFonts.Of(number).Letters;

            Enumerable.Range(0, letters.Length / 8).Select(at => (int)letters[at * 8]).ShouldBe(Enumerable.Range(32, WorldTextFonts.Count));
        }

        WorldTextFonts.MaterialOf(0).ShouldBe("editor/worldtext_1");
        WorldTextFonts.MaterialOf(12).ShouldBe("editor/worldtext_13");
    }

    /// <summary>1 lies in the view and is centered, 2 the same but upright; `GetTextWorldWidth() * 0.5` is 8 here.</summary>
    [Test]
    public void Build_OneThatFacesTheView_IsCenteredInIt()
    {
        List<DetailSpriteVertex> facing = Built(Text("!", size: 64f, orientation: 1), Vector3.Zero, (0f, 90f, 0f));
        List<DetailSpriteVertex> upright = Built(Text("!", size: 64f, orientation: 2), Vector3.Zero, (0f, 90f, 0f));

        Place(facing[0]).ShouldBe(new Vector3(-8f - 6f, 50f, 0f));
        Place(upright[0]).ShouldBe(new Vector3(-8f - 6f, 0f, 50f));
    }

    /// <summary>
    /// `CalcTextTotalSize`: the widest line, and 64 for the first line whatever the size. The box goes up from a unit below the origin and right from one to
    /// its left (`:668-691`), where the text goes down; one that faces the view has a cube of its width.
    /// </summary>
    [Test]
    public void BoxOf_ATextOfTwoLines_IsAsTheEngineTakesIt()
    {
        WorldTextDraw.SizeOf(Text("!\n! ", size: 32f, spacing: (0f, 4f))).ShouldBe((20.5f, 98f));
        WorldTextDraw.SizeOf(Text(string.Empty)).ShouldBe((0f, 0f));
        WorldTextDraw.BoxOf(Text("!\n! ", size: 32f, spacing: (0f, 4f))).ShouldBe(new StudioBox(0f, -19.5f, -1f, 0f, 1f, 97f));
        WorldTextDraw.BoxOf(Text("!\n! ", size: 32f, spacing: (0f, 4f), orientation: 1)).ShouldBe(new StudioBox(-10.25f, -10.25f, -10.25f, 10.25f, 10.25f, 10.25f));
    }

    /// <summary>`hsv2rgb` of 0.7 and 1, by the time and the letter's place, the space's and the line's counted; the alpha stays the text's.</summary>
    [TestCase(0f, 255, 76, 76)]
    [TestCase(60f, 255, 255, 76)]
    [TestCase(480f, 76, 255, 76)]
    [TestCase(240f, 76, 76, 255)]
    public void Build_ARainbow_IsColoredByItsHue(float hue, int red, int green, int blue)
    {
        List<DetailSpriteVertex> corners = [];

        WorldTextDraw.Build(Text(" \n!", rainbow: true), Vector3.Zero, default, ViewRight, ViewUp, (hue - 30f, 15f), corners);
        DetailSpriteVertex corner = corners[0];

        (corner.Red, corner.Green, corner.Blue, corner.Alpha).ShouldBe((red / 255f, green / 255f, blue / 255f, 128f / 255f));
    }

    /// <summary>100 degrees a second and 15 a letter, or what the watcher's two console variables say; TF2's own text of the first is `100.0f`, which is 100.</summary>
    [Test]
    public void HueAt_WithAndWithoutTheWatchersSettings_TurnsByThem()
    {
        WorldTextDraw.HueAt(2f, null).ShouldBe((200f, 15f));
        WorldTextDraw.HueAt(2f, static name => EngineConVars.All.Single(known => known.Name == name).Default).ShouldBe((200f, 15f));
        WorldTextDraw.HueAt(2f, static name => name == "pointworldtext_rainbowspeed_time" ? "50" : "-3").ShouldBe((100f, -3f));
    }

    /// <summary>
    /// Handed to a view by its box, turned with it, and sorted by the box's middle unturned, as `SortEntities` takes it (`clientleafsystem.cpp:1770-1776`);
    /// culled where the view does not see the box, and nothing for no text.
    /// </summary>
    [Test]
    public void Add_AText_IsPlacedByItsBoxOrCulled()
    {
        Dictionary<string, ParticleMaterial> materials = new() { ["editor/worldtext_1"] = ParticleMaterial.None };
        ImpactRenderables renderables = new();
        ClientWorldText text = Text("!", size: 64f);
        (Vector3 Min, Vector3 Max) asked = default;

        ParticleBatch batch = Added(text, box =>
        {
            asked = box;
            return true;
        }).ShouldHaveSingleItem();

        // A width of 16 along −X now, and up by 64.
        Vector3.Distance(asked.Min, new Vector3(99f, 200f, 299f)).ShouldBeLessThan(0.01f);
        Vector3.Distance(asked.Max, new Vector3(115f, 200f, 363f)).ShouldBeLessThan(0.01f);
        (batch.Placement!.Value.Place, batch.Placement.Value.Centre, batch.Corners.Count).ShouldBe((3, (100f, 193f, 331f), 6));
        Added(text, static _ => false).ShouldBeEmpty();
        renderables.Culled.ShouldBe(1);
        Added(Text(string.Empty), static _ => true).ShouldBeEmpty();

        IReadOnlyList<ParticleBatch> Added(ClientWorldText shown, Func<(Vector3 Min, Vector3 Max), bool> sees)
        {
            renderables.Begin();
            renderables.Add(shown, (100f, 200f, 300f), (0f, 90f, 0f), ViewRight, ViewUp, 0f, null, sees, static _ => 3);
            return renderables.Batches(materials);
        }
    }

    /// <summary>
    /// `editor/worldtext_12` draws in its own green and not the text's color: `$vertexcolor 0`, and `$color` as `g_DiffuseModulation`, in linear light
    /// (`vertexlit_and_unlit_generic_ps2x.fxc:374-377`). Its alpha is the text's, and its texture's a distance.
    /// </summary>
    [Test]
    public void Of_AMaterialWithAColorOfItsOwn_IsThatColor()
    {
        ParticleMaterial material = ParticleMaterial.Of(
            VmtMaterial.Parse(Encoding.UTF8.GetBytes(
                "\"UnlitGeneric\"\n{\n$vertexcolor 0\n$vertexalpha 1\n$translucent 1\n$distancealpha 1\n$color \"[0.6 1 0.4]\"\n$softedges 1\n}")),
            null, [], SpriteBlend.Translucent);
        List<DetailSpriteVertex> corners = Built(Text("!"), Vector3.Zero);

        material.ToShader(corners);

        (corners[0].Red, corners[0].Green, corners[0].Blue, corners[0].Alpha)
            .ShouldBe((MathF.Pow(0.6f, 2.2f), 1f, MathF.Pow(0.4f, 2.2f), 128f / 255f));
        material.ShaderAdds.DistanceAlpha.ShouldNotBeNull().SoftMask.ShouldBeTrue();
    }

    /// <summary>`$color2` multiplies `$color`, and a channel above 1 is a brightness that is not taken from gamma (`BaseVSShader.cpp:656-658`).</summary>
    [TestCase("$color \"[2 1 0.5]\"", 2f, 1f, 0.5f)]
    [TestCase("$color2 \"[0.5 1 1]\"", 0.5f, 1f, 1f)]
    [TestCase("$color \"[0.5 1 1]\"\n$color2 \"[0.5 3 1]\"", 0.25f, 3f, 1f)]
    [TestCase("", 1f, 1f, 1f)]
    public void Of_AColorAndASecond_IsTheirProductInLinearLight(string states, float red, float green, float blue)
    {
        ParticleMaterial.Of(VmtMaterial.Parse(Encoding.UTF8.GetBytes("\"UnlitGeneric\"\n{\n" + states + "\n}")), null, [], SpriteBlend.Translucent)
            .UnlitColor.ShouldBe((Lit(red), Lit(green), Lit(blue)));

        static float Lit(float stated) => stated > 1f ? stated : MathF.Pow(stated, 2.2f);
    }

    private static List<(float Y, float Z)> Starts(List<DetailSpriteVertex> corners) =>
        [.. Enumerable.Range(0, corners.Count / 6).Select(quad => (corners[quad * 6].Y, corners[quad * 6].Z))];

    private static Vector3 Place(DetailSpriteVertex corner)
    {
        // Past what a sine of 90 degrees leaves.
        return new Vector3(MathF.Round(corner.X, 3), MathF.Round(corner.Y, 3), MathF.Round(corner.Z, 3));
    }

    private static List<DetailSpriteVertex> Built(ClientWorldText text, Vector3 origin, (float, float, float) angles = default)
    {
        List<DetailSpriteVertex> corners = [];

        WorldTextDraw.Build(text, origin, angles, ViewRight, ViewUp, default, corners);
        return corners;
    }

    /// <summary>A text of color 255, 2, 3 and alpha 128.</summary>
    private static ClientWorldText Text(
        string said, float size = 10f, (float X, float Y) spacing = default, int orientation = 0, bool rainbow = false)
    {
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientWorldText.ClassName);
        DecodedEntity made = new(41, 1, 3, EntityUpdateType.Enter,
        [
            Of(0, "m_szText", PropertyValue.FromString(said), SendPropType.String),
            Of(1, "m_colTextColor", PropertyValue.FromInt(unchecked((int)0x800302FF)), SendPropType.Int),
            Of(2, "m_flTextSize", PropertyValue.FromFloat(size), SendPropType.Float),
            Of(3, "m_flTextSpacingX", PropertyValue.FromFloat(spacing.X), SendPropType.Float),
            Of(4, "m_flTextSpacingY", PropertyValue.FromFloat(spacing.Y), SendPropType.Float),
            Of(5, "m_nOrientation", PropertyValue.FromInt(orientation), SendPropType.Int),
            Of(6, "m_bRainbow", PropertyValue.FromInt(rainbow ? 1 : 0), SendPropType.Int),
        ]);

        table.Apply(made);
        new ClientEntityPackets(list, _ => false, protocol: 24).Apply([made], table, new ClientFrameClock(10f, 0.1f, 10f));
        return list.Get(41)!.WorldText!;
    }

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_PointWorldText", null), value);
}
