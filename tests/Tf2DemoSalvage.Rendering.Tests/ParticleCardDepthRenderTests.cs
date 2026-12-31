using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// Two cards that face the view at one place, the first writing its depth as a `Refract` does (`refract_dx9_helper.cpp:119`): the later is whole, since
/// `spritecard_vsxx.fxc`'s `ORIENTATION == 0` gives every corner its middle's depth. Seen as Monoculus goes: a warp of 240 units and a light of 300 (B1346).
/// </summary>
public sealed class ParticleCardDepthRenderTests
{
    private const int Size = 128;

    /// <summary>Where the boss of the recording vanished, seen from about where its recorder stood; and others, since rounding differs by place.</summary>
    [TestCase(-1000f, 1250f, 300f, 20f, -50f)]
    [TestCase(-873.3f, 1101.7f, 212.9f, 31.7f, -57.3f)]
    [TestCase(4021.13f, -2977.51f, 811.77f, -12.9f, 143.1f)]
    [Category(TestCategories.MutationHeavy)]
    public void Render_ALightWhereAWarpWroteItsDepth_IsWhole(float x, float y, float z, float pitch, float yaw)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        Vector3 middle = new(x, y, z);
        (float fx, float fy, float fz) = AngleVectors.Forward(pitch, yaw);
        (float rx, float ry, float rz) = AngleVectors.Right(pitch, yaw, 0f);
        (float ux, float uy, float uz) = AngleVectors.Up(pitch, yaw, 0f);
        Vector3 right = new(rx, ry, rz), up = new(ux, uy, uz), eye = middle - (new Vector3(fx, fy, fz) * 600f) + (right * 37f) + (up * 11f);
        FreeCamera view = new() { Origin = (eye.X, eye.Y, eye.Z), Angles = (pitch, yaw, 0f), FieldOfView = 60f, Aspect = 1f };

        StripPicture.Draw(
            target, view.ToMatrix(), MapCache.Load(),
            [Card(240f, 0.25f, SpriteBlend.Translucent, SpriteDepth.TestAndWrite), Card(300f, 0.5f, SpriteBlend.Additive, SpriteDepth.TestNoWrite)]);

        // Inside the smaller card every pixel has both; what is cut off has the first alone.
        (int Red, int Green, int Blue) both = target.PixelAt(Size / 2, Size / 2);
        int cut = 0;

        for (int row = 40; row < Size - 40; row++)
        {
            for (int column = 40; column < Size - 40; column++)
            {
                cut += target.PixelAt(column, row) == both ? 0 : 1;
            }
        }

        cut.ShouldBe(0);
        both.Red.ShouldBeGreaterThan(target.PixelAt(1, 1).Red, "the control: they are drawn");

        ParticleBatch Card(float radius, float shade, SpriteBlend blend, SpriteDepth depth)
        {
            DetailSpriteVertex Corner(float across, float above)
            {
                Vector3 at = middle + (right * (across * radius)) + (up * (above * radius));

                return new DetailSpriteVertex(at.X, at.Y, at.Z, 0f, 0f, shade, shade, shade, 1f, 0f, 0f, 0f) { Middle = middle };
            }

            List<DetailSpriteVertex> corners =
                [Corner(-1f, 1f), Corner(1f, 1f), Corner(-1f, -1f), Corner(-1f, -1f), Corner(1f, 1f), Corner(1f, -1f)];

            return new ParticleBatch(
                corners,
                new ParticleMaterial(new MapTexture(1, 1, 1, 1, TextureImage.Rgba(new byte[] { 255, 255, 255, 255 }), IsTransparent: false), [], blend, Depth: depth));
        }
    }
}
