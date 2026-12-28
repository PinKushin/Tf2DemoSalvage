using System;
using System.Linq;

namespace Tf2DemoSalvage.Content.Bsp;

/// <summary>A lightmap page as the material system writes it under <c>HDR_TYPE_NONE</c>, and the light the pixel shader gets back from it (B514).</summary>
/// <remarks>
/// *Read in disassembly*, x64 <c>materialsystem.dll</c> of 2026-12-16: the table <c>0x180036b30</c> and <c>0x180072910</c>, the flat writer <c>0x1800290f0</c>, the bumped one
/// <c>0x180026130</c>. The page holds bytes in gamma at half strength; sampler 1 reads them as sRGB and the shader multiplies by <see cref="Scale"/>. What is
/// kept here is that product, so the atlas and the shader are the same with HDR on and off.
/// </remarks>
public static class LdrLightmap
{
    /// <summary><c>LIGHT_MAP_SCALE</c> with HDR off: <c>pow( 2, 2.2 )</c> (<c>shaderapidx9.dll 0x18001c090</c>).</summary>
    public const float Scale = 4.5947934f;

    /// <summary>Light 0 to 4 in steps of 1/1024 to gamma at half strength, at most 1.</summary>
    private static readonly float[] Gamma =
        [.. Enumerable.Range(0, 4096).Select(static at => (float)Math.Min(1.0, Math.Pow(at / 1024.0, 1.0 / 2.2) * 0.5))];

    /// <summary>What the shader gets of each byte, in sample units (255 is 1.0).</summary>
    private static readonly float[] Drawn =
        [.. Enumerable.Range(0, 256).Select(static at => (float)(Linear(at / 255.0) * Scale * 255.0))];

    /// <summary>Takes a face's linear samples, set after set, to the light that is drawn of them.</summary>
    /// <param name="light">Three floats a luxel in sample units, one set or four; changed in place.</param>
    /// <param name="sets">One, or four for a bump-lit face: the flat one and three directional.</param>
    public static void Apply(Span<float> light, int sets)
    {
        int floats = light.Length / sets;

        if (sets > 1)
        {
            for (int at = 0; at < floats; at += 3)
            {
                Bumped(light.Slice(at, 3), light.Slice(floats + at, 3), light.Slice((2 * floats) + at, 3), light.Slice((3 * floats) + at, 3));
            }
        }

        for (int at = 0; at < floats; at++)
        {
            light[at] = Drawn[Byte(ToGamma(light[at]))];
        }
    }

    /// <summary>One luxel's three directional sets, scaled so their average is the flat light's gamma value.</summary>
    private static void Bumped(ReadOnlySpan<float> flat, Span<float> one, Span<float> two, Span<float> three)
    {
        for (int channel = 0; channel < 3; channel++)
        {
            float average = (one[channel] + two[channel] + three[channel]) * 0.33333334f;
            float scale = average != 0f ? ToGamma(flat[channel]) / average : 0f;

            one[channel] *= scale;
            two[channel] *= scale;
            three[channel] *= scale;
        }

        // The six orders are tried in this sequence and the last that holds is taken, which decides ties.
        (float a, float b, float c) = (Largest(one), Largest(two), Largest(three));

        if (c >= b && b >= a)
        {
            Share(three, two, one);
        }
        else if (c >= a && a >= b)
        {
            Share(three, one, two);
        }
        else if (b >= c && c >= a)
        {
            Share(two, three, one);
        }
        else if (b >= a && a >= c)
        {
            Share(two, one, three);
        }
        else if (a >= c && c >= b)
        {
            Share(one, three, two);
        }
        else
        {
            Share(one, two, three);
        }

        Store(one);
        Store(two);
        Store(three);
    }

    /// <summary>Brightest set first: what is above 1 is taken off it and half given to each of the others.</summary>
    private static void Share(Span<float> first, Span<float> second, Span<float> third)
    {
        Give(first, second, third);
        Give(second, third, first);
        Give(third, first, second);

        static void Give(Span<float> from, Span<float> to, Span<float> also)
        {
            float largest = Largest(from);

            if (!(largest > 1f))
            {
                return;
            }

            float share = (largest - 1f) / largest;

            for (int channel = 0; channel < 3; channel++)
            {
                float given = share * from[channel];

                from[channel] -= given;
                to[channel] += given * 0.5f;
                also[channel] += given * 0.5f;
            }
        }
    }

    /// <summary>A color above 1 divided by its largest channel, made whole, and read back.</summary>
    private static void Store(Span<float> color)
    {
        float largest = MathF.Max(1f, Largest(color));

        for (int channel = 0; channel < 3; channel++)
        {
            color[channel] = Drawn[Byte(color[channel] / largest)];
        }
    }

    private static float Largest(ReadOnlySpan<float> color) => MathF.Max(color[0], MathF.Max(color[1], color[2]));

    // The flat writer clamps the index at 4091 (0x18002913f), the bumped one at 4095: both are byte 239, so one clamp does.
    private static float ToGamma(float sample) => LinearToVertex(sample / 255f);

    /// <summary><c>lineartovertex</c>: light as gamma at half strength, which a vertex color (`0x1800ee4a0` in engine.dll) and a lightmap both go through.</summary>
    /// <param name="light">Linear light, 1 being full; 4 and above are the last entry.</param>
    /// <returns>0 to 1.</returns>
    public static float LinearToVertex(float light) => Gamma[(int)Math.Clamp(MathF.Round(light * 1024f), 0f, 4095f)];

    private static int Byte(float gamma) => (int)Math.Clamp(MathF.Round(gamma * 255f), 0f, 255f);

    /// <summary>The sampler's sRGB curve.</summary>
    private static double Linear(double gamma) => gamma <= 0.04045 ? gamma / 12.92 : Math.Pow((gamma + 0.055) / 1.055, 2.4);
}
