using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>`CGlowObjectManager::RenderGlowEffects`, drawn: the edge round a shape in its color, over the frame's stored values (B1228).</summary>
/// <remarks>
/// A square 32 across at the middle of a picture of 256, seen from straight above, over gray. The prediction is `haloaddoutline_ps2x.fxc`'s and
/// `DrawScreenSpaceRectangle`'s: samples two pixels off each way, so an edge of two pixels left and right; and since the rectangle's rows are
/// counted from −0.5 against a quarter of the picture, at the middle row the picture is read a pixel high, so three rows below the shape and one
/// above. The color is `$color` from gamma to linear, stored as it is; what is behind it keeps one less its brightest channel.
/// </remarks>
[NonParallelizable]
public sealed class GlowOutlineRenderTests
{
    private const int Size = 256, Middle = Size / 2;

    private static readonly MapAssets Assets = MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(100)], ["LightmappedGeneric"]);

    private static readonly FreeCamera Above = new() { Origin = (0f, 0f, 300f), Angles = (89.99f, 0f, 0f), Aspect = 1f };

    [Test]
    public void DrawGlow_AShape_HasItsColorRoundItAndNothingOnIt()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(Size, Size);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device on this machine");
            return;
        }

        target.Clear(0.1f, 0.1f, 0.1f);
        (int Red, int Green, int Blue) behind = target.PixelAt(Middle, Middle);
        target.DrawGlow(new GlowDraw(GlowObjects.OfTeam(2), 1f, [1]), Square(16f), Above.ToMatrix(), Assets);

        (int Red, int Green, int Blue)[] drawn = target.Pixels();
        (int, int, int) At(int x, int y) => drawn[(y * Size) + x];
        int[] row = [.. Enumerable.Range(0, Size).Where(x => At(x, Middle) != behind)];
        int[] column = [.. Enumerable.Range(0, Size).Where(y => At(Middle, y) != behind)];

        TestContext.Out.WriteLine($"behind {behind}; row {string.Join(' ', row.Select(x => $"{x}:{At(x, Middle)}"))}; column {string.Join(' ', column.Select(y => $"{y}:{At(Middle, y)}"))}");

        // `pow( 0.74, 2.2 )` and `pow( 0.23, 2.2 )` of 255, over the gray's share.
        float brightest = MathF.Pow(0.74f, 2.2f), dimmest = MathF.Pow(0.23f, 2.2f);
        int Over(float channel) => (int)MathF.Round((channel * 255f) + (behind.Red * (1f - brightest)));
        (int Red, int Green, int Blue) edge = drawn[(Middle * Size) + row[^2]];

        edge.Red.ShouldBeInRange(Over(brightest) - 3, Over(brightest) + 3);
        edge.Green.ShouldBeInRange(Over(dimmest) - 3, Over(dimmest) + 3);
        edge.Blue.ShouldBe(edge.Green);

        int shape = Gap(row);
        shape.ShouldBeGreaterThan(10,"the control: the shape lies between the two edges, untouched");
        Strong(row, x => At(x, Middle), before: true).ShouldBe(2);
        Strong(row, x => At(x, Middle), before: false).ShouldBe(2);
        Strong(column, y => At(Middle, y), before: true).ShouldBe(1);
        Strong(column, y => At(Middle, y), before: false).ShouldBe(3);

        // Those at least half as strong as the edge itself: a sample between two pixels takes a share of each.
        int Strong(int[] line, Func<int, (int Red, int Green, int Blue)> at, bool before) =>
            line.Count(place => place < Middle == before && at(place).Red - behind.Red > (edge.Red - behind.Red) / 2);
    }

    /// <summary>Black adds nothing and hides nothing: the share an edge takes is its own brightest channel.</summary>
    [Test]
    public void DrawGlow_WithNoColor_ChangesNothing()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(Size, Size);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device on this machine");
            return;
        }

        target.Clear(0.1f, 0.1f, 0.1f);
        (int, int, int) behind = target.PixelAt(0, 0);
        target.DrawGlow(new GlowDraw(Vector3.Zero, 1f, [1]), Square(16f), Above.ToMatrix(), Assets);

        target.Pixels().Distinct().ShouldBe([behind]);
    }

    /// <summary>How many pixels the longest run between two changed ones is.</summary>
    private static int Gap(int[] line) => line.Zip(line.Skip(1), static (one, next) => next - one - 1).Max();

    private static List<WorldVertex> Square(float half) =>
    [
        new(-half, -half, 0f, 0f, 0f, 0f, 0f, 0f),
        new(half, half, 0f, 1f, 1f, 0f, 0f, 0f),
        new(half, -half, 0f, 1f, 0f, 0f, 0f, 0f),
        new(-half, -half, 0f, 0f, 0f, 0f, 0f, 0f),
        new(-half, half, 0f, 0f, 1f, 0f, 0f, 0f),
        new(half, half, 0f, 1f, 1f, 0f, 0f, 0f),
    ];
}
