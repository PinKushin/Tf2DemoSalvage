using System;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A map's color tables through the real pass, with predicted pixels (B1253).</summary>
/// <remarks>
/// `Engine_Post_ps2x.fxc`: the bloom is added first, then <c>offset = c · 31/32 + 0.5/32</c>, a filtered read of each table, and
/// <c>c · default weight + Σ table · weight</c>, on gamma values.
/// </remarks>
public sealed class ColorCorrectionRenderTests
{
    /// <summary>A table of one color, or of each color turned about, red to blue.</summary>
    private static ColorTable Table(Func<int, int, int, (int Red, int Green, int Blue)> of)
    {
        byte[] rgb = new byte[ColorTable.Bytes];
        int at = 0;

        for (int blue = 0; blue < ColorTable.Edge; blue++)
        {
            for (int green = 0; green < ColorTable.Edge; green++)
            {
                for (int red = 0; red < ColorTable.Edge; red++)
                {
                    (int r, int g, int b) = of(red, green, blue);
                    (rgb[at++], rgb[at++], rgb[at++]) = ((byte)r, (byte)g, (byte)b);
                }
            }
        }

        return ColorTable.Read(rgb).ShouldNotBeNull();
    }

    private static ColorTable Flat(int red, int green, int blue) => Table((_, _, _) => (red, green, blue));

    private static (int Red, int Green, int Blue)? Drawn((float R, float G, float B) clear, ColorCorrectionDraw draw, float bloom = 0f)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D");
            return null;
        }

        target.Clear(clear.R, clear.G, clear.B);
        target.DrawBloom(bloom, draw);

        return target.PixelAt(32, 32);
    }

    /// <remarks>Red 1, green 0.5 and blue 0 in linear light are stored as 255, 188 and 0: a table that swaps red and blue gives 0, 188, 255.</remarks>
    [Test]
    public void DrawBloom_ATableOfSwappedColors_ReadsRedFastestAndBlueSlowest()
    {
        ColorTable swapped = Table((red, green, blue) => ((blue * 255) / 31, (green * 255) / 31, (red * 255) / 31));

        (int red, int green, int blue) = Drawn((1f, 0.5f, 0f), new ColorCorrectionDraw(0f, [(swapped, 1f)])).ShouldNotBeNull();

        (red, blue).ShouldBe((0, 255));
        green.ShouldBeInRange(187, 189);
    }

    /// <remarks>0.25 of the picture's 188, 0.5 of a table of 100 and 0.25 of one of 20: 47 + 50 + 5.</remarks>
    [Test]
    public void DrawBloom_TwoTablesAndAShareOfThePicture_AddUpByTheirWeights()
    {
        ColorCorrectionDraw draw = new(0.25f, [(Flat(100, 100, 100), 0.5f), (Flat(20, 20, 20), 0.25f)]);

        Drawn((0.5f, 0.5f, 0.5f), draw).ShouldNotBeNull().Red.ShouldBeInRange(101, 103);
    }

    /// <remarks>All four tables count: a tenth of each of 200, 150, 100 and 50 is 50, and 0.6 of black is none.</remarks>
    [Test]
    public void DrawBloom_FourTables_AreAllRead()
    {
        ColorCorrectionDraw draw = new(
            0.6f, [(Flat(200, 200, 200), 0.1f), (Flat(150, 150, 150), 0.1f), (Flat(100, 100, 100), 0.1f), (Flat(50, 50, 50), 0.1f)]);

        Drawn((0f, 0f, 0f), draw).ShouldNotBeNull().Red.ShouldBeInRange(49, 51);
    }

    /// <remarks>
    /// **The bloom is added before the table and not held at white first.** White with a full bloom is 2 in gamma (1 + 1^3.2); half of
    /// that and half of a black table is white, where the clamped sum would be 128. And with no table the bloom is as it was.
    /// </remarks>
    [Test]
    public void DrawBloom_WhiteWithBloomAndATable_CorrectsTheUnclampedSum() =>
        Drawn((1f, 1f, 1f), new ColorCorrectionDraw(0.5f, [(Flat(0, 0, 0), 0.5f)]), bloom: 1f).ShouldNotBeNull().Red.ShouldBe(255);

    /// <remarks>The identity leaves a picture as it is but for what five bits lose.</remarks>
    [Test]
    public void DrawBloom_TheIdentity_LeavesThePicture()
    {
        (int red, int green, int blue) = Drawn((0.5f, 0.1f, 0.02f), new ColorCorrectionDraw(0f, [(ColorTable.Identity, 1f)])).ShouldNotBeNull();
        (int wasRed, int wasGreen, int wasBlue) = Drawn((0.5f, 0.1f, 0.02f), ColorCorrectionDraw.None).ShouldNotBeNull();

        Math.Abs(red - wasRed).ShouldBeLessThanOrEqualTo(3);
        Math.Abs(green - wasGreen).ShouldBeLessThanOrEqualTo(3);
        Math.Abs(blue - wasBlue).ShouldBeLessThanOrEqualTo(3);
    }
}
