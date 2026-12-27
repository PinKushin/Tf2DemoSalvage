using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Content.Tests.Assets;
using Tf2DemoSalvage.Content.Tests.Bsp;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Skies written by a test, each a plain color that says which it is, and a map that names one (B1066).</summary>
internal static class SkyFiles
{
    /// <summary>What an HDR map's sky has on top of its own shade: the VMT names another texture for HDR.</summary>
    public const byte Hdr = 100;

    /// <summary>A sky's files by path.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="shade">The red of its texture; its HDR one has <see cref="Hdr"/> more.</param>
    public static Dictionary<string, byte[]> Of(string name, byte shade)
    {
        Dictionary<string, byte[]> files = [];

        foreach (string face in BspEntities.SkyFaces(name))
        {
            files[$"materials/{face}.vmt"] = Encoding.UTF8.GetBytes(
                $"\"Sky\" {{ \"$basetexture\" \"skybox/{name}_plain\" \"$hdrbasetexture\" \"skybox/{name}_bright\" }}");
        }

        files[$"materials/skybox/{name}_plain.vtf"] = Texture(shade);
        files[$"materials/skybox/{name}_bright.vtf"] = Texture((byte)(shade + Hdr));

        return files;
    }

    /// <summary>The shade of a sky's first face, or null for none.</summary>
    public static int? Shade(IReadOnlyList<MapTexture?> faces) =>
        faces.Count == 0 ? null : faces[0]!.Value.Image.Levels[0].ToArray()[0];

    /// <summary>Writes files under a folder.</summary>
    public static void Write(string folder, Dictionary<string, byte[]> files)
    {
        foreach ((string path, byte[] bytes) in files)
        {
            string file = Path.Combine(folder, path);

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
    }

    /// <summary>
    /// A map with no surfaces that names a sky. With neither HDR nor files of its own only its entity lump is filled, which a map's hash leaves
    /// out, so it is the map a synthetic demo asks for.
    /// </summary>
    public static byte[] Map(string sky, bool hdr, Dictionary<string, byte[]>? packed = null)
    {
        Dictionary<int, byte[]> lumps = new()
        {
            [Entities] = Encoding.ASCII.GetBytes($"{{\n\"classname\" \"worldspawn\"\n\"skyname\" \"{sky}\"\n}}\n\0"),        };

        if (hdr)
        {
            // `Map_CheckForHDR` wants all three: one luxel, one light and one leaf's cube.
            lumps[LightingHdr] = new byte[4];
            lumps[WorldLightsHdr] = new byte[88];
            lumps[LeafAmbientLightingHdr] = new byte[28];
        }

        if (packed is not null)
        {
            lumps[Pakfile] = Zip(packed);
        }

        return SyntheticBsp.Build(lumps);
    }

    /// <summary>`LUMP_ENTITIES` (`bspfile.h`).</summary>
    private const int Entities = 0;

    /// <summary>`LUMP_LIGHTING_HDR`.</summary>
    private const int LightingHdr = 53;

    /// <summary>`LUMP_WORLDLIGHTS_HDR`.</summary>
    private const int WorldLightsHdr = 54;

    /// <summary>`LUMP_LEAF_AMBIENT_LIGHTING_HDR`.</summary>
    private const int LeafAmbientLightingHdr = 55;

    /// <summary>`LUMP_PAKFILE`.</summary>
    private const int Pakfile = 40;

    private static byte[] Zip(Dictionary<string, byte[]> files)
    {
        using MemoryStream stream = new();

        using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, byte[] bytes) in files)
            {
                using Stream entry = archive.CreateEntry(path, CompressionLevel.NoCompression).Open();
                entry.Write(bytes);
            }
        }

        return stream.ToArray();
    }

    private static byte[] Texture(byte red) =>
        VtfFixture.Build(VtfFormat.Rgba8888, 2, 2, 1, [.. Enumerable.Repeat(new byte[] { red, 0, 0, 255 }, 4).SelectMany(static texel => texel)]);
}
