using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>Which 2D sky is loaded, and the change to another: the engine's <c>R_LoadSkys</c> (B1066), with the watcher's own choice ahead of it (D307).</summary>
/// <remarks>
/// **The engine asks at every sky it draws, not at the level's load.** `R_DrawSkyBox` (`gl_warp.cpp`; engine.dll build of
/// 2026-10-05, `0x1800ea690` with `R_LoadSkys` inlined, and that function itself at `0x1800eb180`) compares `sv_skyname` with
/// the name it last loaded and loads the new one there and then when they differ. That is how `skybox_swapper` and the
/// `SetSkyboxTexture` script function change a sky in the middle of a match, by setting the ConVar alone
/// (`server/skyboxswapper.cpp:75`, `server/vscript_server.cpp:2182`).
///
/// **All six faces or no change** (`R_LoadNamedSkys`, `0x1800eaf00`): a name with a face missing leaves the loaded sky where
/// it is. A name other than `sky_urb01` is then followed by `sky_urb01`. **The name is remembered either way**, so a missing
/// sky is looked for once and not every frame. **HDR asks for no other name**: the two forms it knows are `skybox/%s%s` and, below
/// DirectX 9, `skybox/%s_dx80%s` (`0x180390e48`, `0x180390e20`; the build of 2026-12-23 has the same two); the material itself names its HDR texture.
/// </remarks>
public sealed class SkySwitch
{
    private (string? Chosen, string Named) _asked = (null, string.Empty);

    /// <summary>Whether the watcher's choice is the sky that is up, which the server's name then changes nothing of.</summary>
    private bool _choiceIsUp;

    /// <summary>A level's own sky went to the device: what the next <see cref="Follow"/> compares with.</summary>
    /// <param name="named">The name it was loaded by.</param>
    public void LevelInit(string named) => (_asked, _choiceIsUp) = ((null, named), false);

    /// <summary>Whether these were the last asked for, so <see cref="Follow"/> would do nothing: every frame but a few.</summary>
    /// <param name="chosen">The watcher's choice, or null for none.</param>
    /// <param name="named">What `sv_skyname` holds.</param>
    public bool IsAsked(string? chosen, string named) => Same(chosen, _asked.Chosen) && Same(named, _asked.Named);

    /// <summary>Loads another sky if another is asked for.</summary>
    /// <param name="chosen">The watcher's choice, or null for none.</param>
    /// <param name="named">What `sv_skyname` holds.</param>
    /// <param name="read">Reads a sky's six faces, or none when one is missing.</param>
    /// <param name="show">Gives the device its faces.</param>
    /// <returns>What to tell the watcher when his choice is not to be had, else null.</returns>
    public string? Follow(
        string? chosen, string named, Func<string, IReadOnlyList<MapTexture?>> read, Action<IReadOnlyList<MapTexture?>> show)
    {
        ArgumentNullException.ThrowIfNull(named);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(show);

        if (IsAsked(chosen, named))
        {
            return null;
        }

        bool sameChoice = _choiceIsUp && Same(chosen, _asked.Chosen);

        _asked = (chosen, named);

        if (sameChoice)
        {
            return null;
        }

        bool Shown(string name)
        {
            IReadOnlyList<MapTexture?> faces = read(name);

            if (faces.Count > 0)
            {
                show(faces);
            }

            return faces.Count > 0;
        }

        _choiceIsUp = chosen is not null && Shown(chosen);

        if (_choiceIsUp)
        {
            return null;
        }

        // `R_LoadSkys`: the name, then the default unless the name was the default.
        if (!Shown(named) && !Same(named, BspEntities.DefaultSkyName))
        {
            _ = Shown(BspEntities.DefaultSkyName);
        }

        return chosen is null ? null : $"There is no sky named {chosen} here, so the demo's own is shown.";
    }

    /// <summary>Material names have no case, so a change of case alone loads nothing.</summary>
    private static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>The skies an install has, by name and in order.</summary>
    /// <param name="archives">The install's files, the user's `custom` folder among them.</param>
    /// <returns>Each name whose six materials are all there, as a map would name it in `skyname`.</returns>
    /// <remarks>
    /// `_dx80` skies are left out: the engine tries them by itself below DirectX 9 and no map names one. So is a sky's `_hdr` twin, which nothing
    /// asks for; an `_hdr` with no sky beside it is listed.
    /// </remarks>
    public static IReadOnlyList<string> Installed(GameArchives archives)
    {
        ArgumentNullException.ThrowIfNull(archives);

        HashSet<string> files = new(archives.Under(MaterialFolder), StringComparer.OrdinalIgnoreCase);
        HashSet<string> whole =
        [
            .. files
                .Where(static file => file.EndsWith(UpFace, StringComparison.OrdinalIgnoreCase))
#pragma warning disable CA1308 // A material's name is spelled in lower case by every map; upper case is only how a VPK's directory is keyed here.
                .Select(static file => file[MaterialFolder.Length..^UpFace.Length].ToLowerInvariant())
#pragma warning restore CA1308
                .Where(static name => name.Length > 0 && !name.EndsWith("_dx80", StringComparison.Ordinal))
                .Where(name => BspEntities.SkyFaces(name).All(face => files.Contains($"materials/{face}.vmt"))),
        ];

        return
        [
            .. whole
                .Where(name => !(name.EndsWith(HdrTwin, StringComparison.Ordinal) && whole.Contains(name[..^HdrTwin.Length])))
                .Order(StringComparer.Ordinal),
        ];
    }

    private const string HdrTwin = "_hdr";

    private const string MaterialFolder = "materials/skybox/";

    private const string UpFace = "up.vmt";
}
