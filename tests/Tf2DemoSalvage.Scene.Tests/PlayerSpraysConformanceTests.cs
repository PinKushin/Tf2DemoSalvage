using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Tests.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CreateTempMaterialForPlayerLogo` (`c_te_playerdecal.cpp:158-196`): which sprays a machine can show, and as what (B964).</summary>
public sealed class PlayerSpraysConformanceTests
{
    private const string Logo = "f924c822";
    private const string Downloaded = "download/user_custom/f9/f924c822.dat";
    private const string Copied = "materials/temp/f924c822.vtf";
    private const string Name = "decals/playerlogo07/f924c822";

    private static readonly byte[] Picture = VtfFixture.Build(VtfFormat.Rgba8888, 128, 64, 1, new byte[128 * 64 * 4]);

    /// <summary>The picture with this edge written over its header's.</summary>
    private static byte[] Sized(int edge)
    {
        byte[] file = [.. Picture];
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(16), (ushort)edge);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(18), (ushort)edge);
        return file;
    }

    private static PrecacheArrival Seven(string table = RosterBuilder.TableName) => new(table, 7, Logo, Preload: false, 0);

    private static Dictionary<string, byte[]> Install(string? at, byte[]? picture = null)
    {
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal)
        {
            ["materials/decals/playerlogo07.vmt"] = Encoding.UTF8.GetBytes("\"LightmappedGeneric\" { \"$basetexture\" \"decals/YBlood1\" \"$decal\" 1 }"),
        };

        if (at is not null)
        {
            files[at] = picture ?? Picture;
        }

        return files;
    }

    /// <remarks>The copy under `materials/temp`, else the download; the player's own material with that texture, as big as the picture.</remarks>
    [TestCase(Downloaded)]
    [TestCase(Copied)]
    public void Files_APictureThisMachineHolds_IsAMaterialOfIt(string at)
    {
        Dictionary<string, byte[]> install = Install(at);
        List<string> materials = [];

        IReadOnlyDictionary<string, byte[]> files = PlayerSprays.Files([Seven(), Seven()], install.GetValueOrDefault, materials);

        materials.ShouldBe([Name]);
        files[Copied].ShouldBeSameAs(Picture);
        GameArchives content = GameArchives.Open(null).With(files);
        DecalMaterial material = DecalMaterials.Over(path => content.Read(path) ?? install.GetValueOrDefault(path)).Resolve(PlayerSprays.Material(7, Logo)).ShouldNotBeNull();
        (material.Width, material.Height, material.Draws).ShouldBe((128, 64, Name));
    }

    /// <remarks>"not downloaded yet"; a custom sound, which is no texture; a player past the last material; another table's arrival.</remarks>
    [Test]
    public void Files_ASprayThatCannotBeShown_IsNone()
    {
        List<string> materials = [];

        PlayerSprays.Files([Seven()], Install(at: null).GetValueOrDefault, materials).ShouldBeEmpty();
        PlayerSprays.Files([Seven()], Install(Downloaded, "RIFF<\u0003\0\0WAVEfmt "u8.ToArray()).GetValueOrDefault, materials).ShouldBeEmpty();

        // A size no file reaches, one that wraps to nothing among them, and a picture cut short of its largest mip.
        PlayerSprays.Files([Seven()], Install(Downloaded, Sized(65535)).GetValueOrDefault, materials).ShouldBeEmpty();
        PlayerSprays.Files([Seven()], Install(Downloaded, Sized(32768)).GetValueOrDefault, materials).ShouldBeEmpty();
        PlayerSprays.Files([Seven()], Install(Downloaded, Picture[..^1]).GetValueOrDefault, materials).ShouldBeEmpty();
        PlayerSprays.Files([Seven() with { Index = 8 }], Install(Downloaded).GetValueOrDefault, materials).ShouldBeEmpty();
        PlayerSprays.Files([Seven("soundprecache")], Install(Downloaded).GetValueOrDefault, materials).ShouldBeEmpty();
        materials.ShouldBeEmpty();
    }
}
