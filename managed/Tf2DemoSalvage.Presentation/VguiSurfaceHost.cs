using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What one process shares across every VGUI root: the surface, its font manager, and the localised strings.</summary>
/// <remarks>
/// vguimatsurface.dll has one `CFontManager` and one surface, so the client's HUD and the engine's tools panel draw
/// through the same glyph cache into the same frame; each root has only its own scheme. A new screen size makes a new
/// draw list and fills every scheme's font handles again, the same handles (B1060), and each root loads its scheme again, as the engine reloads every
/// scheme on a resolution change.
/// The strings are the files the engine, GameUI and client add at start (`resource/%s_%%language%%.txt` with the game's
/// directory, then `gameui_`, `platform_`, `vgui_` and `chat_`); their relative order is not read from the binaries — a
/// token defined twice across them would take whichever this order loads last. `closecaption_` waits for captions.
/// </remarks>
/// <param name="read">Reads a game file by path.</param>
/// <param name="fullPath">A game path to the loose file on disk, for custom fonts.</param>
/// <param name="gdi">The GDI adapter fonts are made through.</param>
/// <param name="textureSize">A material's texture size, for the draw list.</param>
/// <param name="language">The game's language.</param>
public sealed class VguiSurfaceHost(
    Func<string, byte[]?> read, Func<string, string?> fullPath, IVguiGdi gdi, Func<string, (int Wide, int Tall)> textureSize, string language = "english")
{
    private static readonly string[] LanguageFiles =
    [
        "resource/valve_%language%.txt", "resource/tf_%language%.txt", "resource/gameui_%language%.txt",
        "resource/platform_%language%.txt", "resource/vgui_%language%.txt", "resource/chat_%language%.txt",

        // The paint kits' names, which the client's proto definition manager adds when it starts
        // (`CProtoBufScriptObjectDefinitionManager::Init`, tf_proto_script_obj_def.cpp:586-592).
        "resource/tf_proto_obj_defs_%language%.txt",
    ];

    private VguiLocalize? _localize;
    private readonly VguiFontManager _fonts = new(gdi);

    /// <summary>Each scheme's fonts, by its file: made once, so a handle a panel keeps is good for as long as the panel.</summary>
    private readonly Dictionary<string, VguiSchemeFonts> _schemeFonts = new(StringComparer.OrdinalIgnoreCase);

    private VguiDrawList? _list;

    /// <summary>What the HUD's materials say of how they are drawn; null for each as its panel says (B1326).</summary>
    public VguiMaterials? Materials { get; init; }

    /// <summary>How many font handles there are.</summary>
    internal int FontHandles => _fonts.Handles;

    /// <summary>The screen's width.</summary>
    public int Wide { get; private set; }

    /// <summary>The screen's height.</summary>
    public int Tall { get; private set; }

    /// <summary>This frame's draw list.</summary>
    public VguiDrawList List => _list ?? throw new InvalidOperationException("BeginFrame makes the draw list.");

    /// <summary>The localised strings, loaded on first use.</summary>
    public VguiLocalize Localize
    {
        get
        {
            if (_localize is null)
            {
                _localize = new VguiLocalize(language);

                foreach (string file in LanguageFiles)
                {
                    _localize.AddFile(file, read);
                }
            }

            return _localize;
        }
    }

    /// <summary>Starts a frame: the fonts made again and a new list when the screen changed size, and the list emptied.</summary>
    /// <param name="wide">The screen's width.</param>
    /// <param name="tall">Its height.</param>
    /// <returns>Whether the screen had another size before.</returns>
    public bool BeginFrame(int wide, int tall)
    {
        bool resized = _list is not null && (Wide, Tall) != (wide, tall);

        if (_list is null || resized)
        {
            (Wide, Tall) = (wide, tall);
            _fonts.ClearAllFonts();

            foreach (VguiSchemeFonts scheme in _schemeFonts.Values)
            {
                scheme.ReloadFontGlyphs(_fonts, tall);
            }

            _list = new VguiDrawList(textureSize, _fonts, Materials);
        }

        _list.Clear();
        return resized;
    }

    /// <summary>Gives back every font and font file. The surface is of one HUD's files, and ends with it.</summary>
    public void Shutdown() => _fonts.Shutdown();

    /// <summary>`LoadSchemeFromFile`: a scheme's colours, borders and fonts, at this screen size.</summary>
    /// <param name="path">The scheme file.</param>
    /// <returns>The context panels under that scheme are laid out and painted with.</returns>
    public VguiContext LoadScheme(string path)
    {
        VguiDrawList list = List;
        KeyValuesTree root = KeyValuesTree.Load(read(path) ?? [], path, read);
        VguiScheme scheme = VguiScheme.Load(root);

        if (!_schemeFonts.TryGetValue(path, out VguiSchemeFonts? schemeFonts))
        {
            schemeFonts = VguiSchemeFonts.Load(root, _fonts, fullPath, language, Tall);
            _schemeFonts[path] = schemeFonts;
        }

        return new VguiContext(scheme, VguiBorders.Load(root, scheme, Tall), root.FindOrCreate("Fonts"), Wide, Tall, language, schemeFonts)
        {
            Surface = list,
            Localize = Localize.Find,
            Read = read,
        };
    }

    /// <summary>Reads a game file, for a root loading its own `.res`.</summary>
    /// <param name="path">The path.</param>
    /// <returns>The bytes, or null.</returns>
    public byte[]? Read(string path) => read(path);
}
