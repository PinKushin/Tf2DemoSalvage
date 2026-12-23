using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>The players' sprays the watcher's own TF2 has downloaded, as materials (B964).</summary>
/// <remarks>
/// <code>
/// CreateTempMaterialForPlayerLogo                                                    c_te_playerdecal.cpp:158-196
///   logo = FindMaterial( "decals/playerlogo%2.2d", player )            an error material: nothing
///   materials/temp/&lt;crc&gt;.vtf, else copied from download/user_custom/&lt;cc&gt;/&lt;crc&gt;.dat         neither: nothing
/// TE_PlayerDecal:  logo's $basetexture = temp/&lt;crc&gt;                                  :226-241
/// </code>
/// **A demo carries only the CRC, never the picture**, so a spray shows where it would in TF2: to a watcher who once played
/// with its owner. The engine has one material a player and changes its texture; ours is one a player and picture, which looks
/// the same because a player has one spray up at a time (<see cref="WorldDecals.Spray"/>).
/// </remarks>
public static class PlayerSprays
{
    /// <summary>The material a player's spray draws with.</summary>
    /// <param name="player">His entity index.</param>
    /// <param name="logo">His picture's CRC (<see cref="PlayerInfo.Logo"/>).</param>
    /// <returns>Its name.</returns>
    public static string Material(int player, string logo) => Base(player) + "/" + logo;

    private static string Base(int player) => string.Create(CultureInfo.InvariantCulture, $"decals/playerlogo{player:00}");

    /// <summary>The files those of a demo's sprays that can be shown add to the game's: each one's texture and material.</summary>
    /// <param name="precached">The demo's arrivals (<see cref="DemoPreRead.Precached"/>), which name every spray.</param>
    /// <param name="read">Opens a path out of the game's content, or answers null.</param>
    /// <param name="materials">Given each material's name.</param>
    /// <returns>The files by path; empty when this machine holds none of them.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static IReadOnlyDictionary<string, byte[]> Files(
        IEnumerable<PrecacheArrival> precached, Func<string, byte[]?> read, ICollection<string> materials)
    {
        ArgumentNullException.ThrowIfNull(precached);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(materials);

        Dictionary<string, byte[]> files = new(StringComparer.OrdinalIgnoreCase);
        HashSet<(int, string)> asked = [];

        foreach (PrecacheArrival arrival in precached)
        {
            if (!string.Equals(arrival.Table, RosterBuilder.TableName, StringComparison.Ordinal) ||
                !asked.Add((arrival.Index, arrival.Name)))
            {
                continue;
            }

            string logo = arrival.Name;
            string texture = "materials/temp/" + logo + ".vtf";

            if (read("materials/" + Base(arrival.Index) + ".vmt") is null ||
                (read(texture) ?? read("download/user_custom/" + logo[..2] + "/" + logo + ".dat")) is not { } bytes ||
                !IsTexture(bytes))
            {
                continue;
            }

            files[texture] = bytes;
            files["materials/" + Material(arrival.Index, logo) + ".vmt"] = Encoding.UTF8.GetBytes(
                "\"patch\" { \"include\" \"materials/" + Base(arrival.Index) + ".vmt\" \"replace\" { \"$basetexture\" \"temp/" + logo + "\" } }");
            materials.Add(Material(arrival.Index, logo));
        }

        return files;
    }

    /// <summary>`IsErrorTexture`: a custom file is whatever its owner uploaded, a sound among them.</summary>
    private static bool IsTexture(byte[] bytes)
    {
        try
        {
            return VtfTexture.Read(bytes, 1) is { MappingWidth: > 0, MappingHeight: > 0 };
        }
        catch (InvalidDataException)
        {
            // Not a texture this can read, so there is nothing to spray: the engine's error texture.
            return false;
        }
    }
}
