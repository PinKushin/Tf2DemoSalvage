using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A bullet hole on a door is drawn by the world's own shaders, whatever was drawn before it (B1007).</summary>
/// <remarks>
/// The viewer draws the frame's ropes and opaque sprites between the doors and the holes on them, as `DrawOpaqueRenderables`
/// ends with both (`viewrender.cpp:4188`), and their renderer binds its own shaders, layout and buffers.
/// </remarks>
public sealed class EntityDecalRenderTests
{
    private const int Size = 64;

    /// <remarks>
    /// Green, not blue: the sprite's shader reads the corner's normal as its color, and this one's points up, (0, 0, 1).
    /// </remarks>
    [Test]
    public void DrawEntityDecals_AfterAnOpaqueSprite_StillDrawsTheDecal([Values] bool sprite)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");

        // 64 pixels cover 20 units, looking down.
        FreeCamera camera = new() { Origin = (0f, 0f, 10f), Angles = (90f, 0f, 0f), Aspect = 1f };
        MapAssets assets = MapAssets.ForMaterials(
            [Uniform(255, 0, 0), Uniform(0, 255, 0) with { IsDecal = true }], ["UnlitGeneric", "UnlitGeneric"]);

        target.Clear(0f, 0f, 0f);
        target.DrawWorld(
            Face(10f),
            [new WorldBatch(0, 0, 6)],
            camera.ToMatrix(),
            assets,
            shotDecals: (Face(5f), []),
            entityDecals: [new WorldBatch(1, 0, 6)]);

        if (sprite)
        {
            target.DrawSprites(new ParticleBatch(Sprite(), new ParticleMaterial(Uniform(0, 0, 255), [], SpriteBlend.Opaque)), camera.ToMatrix());
            Enumerable.Range(0, Size).Count(at => target.PixelAt(at, at).Blue > 200 || target.PixelAt(at, Size - 1 - at).Blue > 200)
                .ShouldBeGreaterThan(5, "the control: the sprite is drawn");
        }

        target.PixelAt(Size / 2, Size / 2).Red.ShouldBeGreaterThan(200, "the control: the face, with no decal yet");

        target.DrawEntityDecals();

        (int red, int green, int blue) = target.PixelAt(Size / 2, Size / 2);

        (red < 50, green > 200, blue < 50).ShouldBe((true, true, true), $"red {red}, green {green}, blue {blue}");
    }

    /// <summary>A square about the middle, facing up.</summary>
    private static WorldVertex[] Face(float half)
    {
        WorldVertex At(float x, float y) => new(x, y, 0f, (x + half) / (2f * half), (y + half) / (2f * half), 0f, 0f, 1f);

        return [At(-half, -half), At(half, half), At(half, -half), At(-half, -half), At(-half, half), At(half, half)];
    }

    /// <summary>A square over one corner of the face, just above it.</summary>
    private static DetailSpriteVertex[] Sprite()
    {
        DetailSpriteVertex At(float x, float y) => new(x, y, 1f, 0.5f, 0.5f, 1f, 1f, 1f, 1f, 0f, 0f, 0f);

        return [At(-9f, 9f), At(-6f, 6f), At(-6f, 9f), At(-9f, 9f), At(-9f, 6f), At(-6f, 6f)];
    }

    private static MapTexture Uniform(byte r, byte g, byte b) =>
        new(4, 4, 4, 4, TextureImage.Rgba(Enumerable.Range(0, 16).SelectMany(_ => new[] { r, g, b, (byte)255 }).ToArray()), IsTransparent: false);
}
