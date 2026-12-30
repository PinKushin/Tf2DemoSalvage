using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;

namespace Tf2DemoSalvage.Viewer3D;

/// <summary>What the menu can ask the viewer to do.</summary>
/// <param name="OpenDemo">Open the file picker.</param>
/// <param name="ExportDemo">Write the open demo's assembly text to a file.</param>
/// <param name="SaveMended">Write the open demo as it was mended to a new file.</param>
/// <param name="CompileDemo">Compile an assembly text file back into a demo.</param>
/// <param name="Exit">Close the window.</param>
/// <param name="SetFullScreen">Enter or leave full screen.</param>
/// <param name="SetFullScreenExclusive">Choose borderless or exclusive.</param>
/// <param name="SetTextureQuality">Choose which mip level to load from.</param>
/// <param name="SetSurfaceColours">Colour surfaces by category.</param>
/// <param name="SetFrameRateMeter">Show Valve's frame rate meter.</param>
/// <param name="SetPositionReadout">Show Valve's position readout.</param>
/// <param name="SetWireframe">Draw edges only.</param>
/// <param name="SetFullbright">Substitute the lighting or the texture.</param>
/// <param name="SetDrawWorld">Draw the level's brushwork.</param>
/// <param name="SetDrawEntities">Draw props and models.</param>
/// <param name="SetDebugMode">Turn one per-surface debug view on or off.</param>
/// <param name="SetSpecular">Add cubemap reflections.</param>
/// <param name="SetPhong">Add specular highlights to materials asking for <c>$phong</c>.</param>
/// <param name="Screenshot">Write a picture of the viewport.</param>
/// <param name="ToggleMovie">Begin recording a movie, or end the one being recorded.</param>
/// <param name="SetChosenHud">Choose a HUD from the picker — a folder or <c>.vpk</c>, or null for TF2's stock HUD (D193).</param>
/// <param name="ChooseGameFolder">Pick the TF2 <c>tf</c> folder and save it to the cfg (D210).</param>
/// <param name="SwitchOldGameFolder">Pick an old TF2's folder, or stop using the one in use (D303).</param>
/// <param name="SetVolume">Set `volume`, by the percentage the item carries.</param>
/// <param name="SetMuteLoseFocus">Set `snd_mute_losefocus`.</param>
/// <param name="SetDarkWindow">Make the window dark, or light, from its next start on.</param>
/// <param name="Skies">The skies to offer, asked each time their menu opens.</param>
/// <param name="SetSkybox">Draw this sky on every map, or the map's own for null (D307).</param>
/// <remarks>
/// **Delegates rather than a reference to the form, and that is the point of the split.** A menu
/// that holds a <c>MainForm</c> is a menu for that one window; a menu that holds fourteen actions
/// describes what a viewer frontend must be able to do, which is the list any replacement — ImGui,
/// Qt, anything — has to satisfy. The owner's reason for wanting the seam, 2026-08-26: *"that makes
/// the swap to ImGUI or QT or any other cross platform UI frontend much easier"*.
///
/// **It also keeps <c>MainForm</c>'s methods private** where they were private. An extraction that
/// widens a dozen members to <c>internal</c> so a neighbour can call them has moved the code and
/// kept the coupling.
/// </remarks>
internal readonly record struct ViewerMenuActions(
    Action OpenDemo,
    Action ExportDemo,
    Action SaveMended,
    Action CompileDemo,
    Action Exit,
    Action<bool> SetFullScreen,
    Action<bool> SetFullScreenExclusive,
    Action<string> SetTextureQuality,
    Action<bool> SetSurfaceColours,
    Action<bool> SetFrameRateMeter,
    Action<bool> SetPositionReadout,
    Action<bool> SetWireframe,
    Action<Fullbright> SetFullbright,
    Action<bool> SetDrawWorld,
    Action<bool> SetDrawEntities,
    Action<Func<DebugModes, bool, DebugModes>, bool> SetDebugMode,
    Action<bool> SetSpecular,
    Action<bool> SetPhong,
    Action Screenshot,
    Action ToggleMovie,
    Action<string?> SetChosenHud,
    Action ChooseGameFolder,
    Action SwitchOldGameFolder,
    Action<string> SetVolume,
    Action<bool> SetMuteLoseFocus,
    Action<bool> SetDarkWindow,
    Func<IReadOnlyList<MenuChoice>> Skies,
    Action<string?> SetSkybox);

/// <summary>The viewer's main menu: the strip, and the items whose state is read elsewhere.</summary>
/// <remarks>
/// **This was 363 lines inside <c>MainForm</c>'s constructor** (B188, D90) — about half of it, and
/// the largest single thing left in the file after the sampling and the frame accounting moved out.
///
/// **It is view code and it stays view code**, which is worth saying because the rest of the
/// thin-view work was about moving non-view code out. Menus are WinForms; nothing here belongs in
/// Presentation. What was wrong was not the layer, it was that one constructor built the window,
/// composed twenty collaborators, laid out the controls AND built the menu.
///
/// **The item identifiers stay on <c>MainForm</c>** because tests and the UI suite address them as
/// <c>MainForm.ViewMenuName</c> and <c>MainForm.ScreenshotItemName</c>. Moving them would be a
/// rename dressed as a refactor.
/// </remarks>
internal sealed class ViewerMenu : IDisposable
{
    /// <summary>The menu strip, able to leave keyboard menu mode it was left in.</summary>
    /// <remarks>
    /// **Expanding a menu through UI Automation, as a screen reader does, strands the strip in
    /// keyboard menu mode after a dialog.** Expand is `ShowDropDown`; invoking Export opens a modal
    /// dialog, and when it closes WinForms resumes menu mode with this strip as the active tool strip
    /// and holding focus — measured, `ModalMenuFilter.InMenuMode` true and the active strip
    /// `MainMenu` after the dialog. Its filter then routes every key to the strip, so SPACE, Escape
    /// and every binding stopped reaching the viewport. WinForms 10 has no exit for it; `main`
    /// added one on `WM_KILLFOCUS` (dotnet/winforms `ToolStrip.WndProc`), which 10.0 lacks.
    ///
    /// **Escape is the strip's own exit, and it takes TWO.** `ToolStrip.ProcessDialogKey(Escape)`
    /// calls `RestoreFocusInternal`, which hands focus back and exits menu mode — what Escape on the
    /// bar does for a sighted user. Measured with a temporary probe on `InMenuMode`: after one
    /// Escape the strip had given up focus and menu mode was STILL on; the second cleared it, and
    /// SPACE reached the viewport again. Keyboard activation is cleared only once the strip no longer
    /// holds focus, which is what the second press finds.
    ///
    /// **Called after a dialog returns, not on activation.** An `Activated` hook was tried first: the
    /// form also activates when the screen reader expands File, and leaving menu mode there would
    /// shut the menu it had just opened.
    /// </remarks>
    internal sealed class ViewerMenuStrip : MenuStrip
    {
        /// <summary>Leaves keyboard menu mode when no menu is open but the strip still holds focus.</summary>
        public void LeaveStrandedMenuMode()
        {
            if (!Focused || AnyMenuOpen())
            {
                return;
            }

            _ = ProcessDialogKey(Keys.Escape);
            _ = ProcessDialogKey(Keys.Escape);
        }

        private bool AnyMenuOpen()
        {
            foreach (ToolStripItem item in Items)
            {
                if (item is ToolStripDropDownItem { DropDown.Visible: true })
                {
                    return true;
                }
            }

            return false;
        }

        /// <inheritdoc />
        /// <remarks>
        /// **Menu mode is stranded without a dialog too, and with the strip NOT focused.** UI Automation's Expand,
        /// Invoke and Collapse (a screen reader's route, and the UI suite's) shut the drop-down and leave WinForms
        /// in menu mode: its filter then sends every key to this strip whatever holds the focus, and SPACE there
        /// opens the title bar's system menu. Measured 2026-10-13 with the key's target logged: `Home sent to
        /// MainMenu (focused False, visible True, open menu False)` while the speed slider had the keyboard, and the
        /// slider never moved (CI run 38494861958). <see cref="LeaveStrandedMenuMode"/> asks `Focused` first, so it
        /// did nothing there.
        ///
        /// **Asked of the state between messages, not inferred from which event shut the menu.** Hooks on the
        /// drop-downs' `Closed` caught some routes and missed others (12 keys still went to the strip in one run).
        /// </remarks>
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Application.Idle += LeaveMenuModeNobodyIsIn;
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            Application.Idle -= LeaveMenuModeNobodyIsIn;
            base.Dispose(disposing);
        }

        /// <summary>Leaves menu mode when no menu is open and nobody is on the bar.</summary>
        /// <remarks>
        /// A keyboard user on the bar has the strip focused and visible, and a menu in use is open; either one is
        /// menu mode somebody is in, and it is left alone.
        /// </remarks>
        private void LeaveMenuModeNobodyIsIn(object? sender, EventArgs e)
        {
            if ((Focused && Visible) || AnyMenuOpen())
            {
                return;
            }

            if (InMenuMode?.Invoke() is true)
            {
                ExitMenuMode?.Invoke();
            }
        }

        // **WinForms' own switch, reached by reflection, on the owner's word** (2026-10-13: "reflection i guess").
        // No public call leaves menu mode on a strip that does not hold the focus: Escape did nothing there, and
        // taking the focus to make it work moved it off the control the user was on (Home meant for the speed slider
        // reached the viewport). `ModalMenuFilter.InMenuMode` and `ExitMenuMode` are the state and the exit themselves;
        // dotnet/winforms main calls the same exit on `WM_KILLFOCUS`, which 10.0 lacks. If an update renames either,
        // these are null, nothing is done, and the UI suite's key tests after a menu item fail and say so.
#pragma warning disable S3011 // deliberate: the only exact exit from stranded menu mode is internal to WinForms 10
        private static readonly Type? MenuFilter =
            typeof(ToolStripManager).GetNestedType("ModalMenuFilter", System.Reflection.BindingFlags.NonPublic);

        // Delegates, because this is asked every idle pass and a reflected read would box a bool per frame.
        private static readonly Func<bool>? InMenuMode = MenuFilter?.GetProperty(
                "InMenuMode", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
            ?.GetMethod?.CreateDelegate<Func<bool>>();

        private static readonly Action? ExitMenuMode = MenuFilter?.GetMethod(
                "ExitMenuMode", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
            ?.CreateDelegate<Action>();
#pragma warning restore S3011
    }

    /// <summary>The strip to dock on the form.</summary>
    public ViewerMenuStrip Strip { get; }

    /// <summary>Whether an old TF2's folder is in use (D303).</summary>
    public ToolStripMenuItem OldGameFolder { get; }

    /// <summary>Whether the viewport fills the screen. Checked state is read by the form.</summary>
    public ToolStripMenuItem FullScreen { get; }

    /// <summary>Borderless full screen.</summary>
    public ToolStripMenuItem Borderless { get; }

    /// <summary>Exclusive full screen.</summary>
    public ToolStripMenuItem Exclusive { get; }

    /// <summary>The surface-category view. Its checked state reaches the world build.</summary>
    public ToolStripMenuItem SurfaceColours { get; }

    /// <summary>Valve's frame rate meter.</summary>
    public ToolStripMenuItem FrameRate { get; }

    /// <summary>Valve's position readout.</summary>
    public ToolStripMenuItem PositionReadout { get; }

    /// <summary>Edges only.</summary>
    public ToolStripMenuItem Wireframe { get; }

    /// <summary>Cubemap reflections.</summary>
    public ToolStripMenuItem Specular { get; }

    /// <summary>Specular highlights — Valve's <c>mat_phong</c>.</summary>
    public ToolStripMenuItem Phong { get; }

    /// <summary>The lighting submenu, whose three items are checked as a group.</summary>
    public ToolStripMenuItem FullbrightMenu { get; }

    /// <summary>Draw the level's brushwork.</summary>
    public ToolStripMenuItem DrawWorld { get; }

    /// <summary>Draw props and models.</summary>
    public ToolStripMenuItem DrawEntities { get; }

    /// <summary>The per-surface debug submenu.</summary>
    public ToolStripMenuItem DebugMenu { get; }

    /// <summary>The texture-quality items, by level, so one can be checked and the rest cleared.</summary>
    public IReadOnlyDictionary<string, ToolStripMenuItem> TextureQualityItems { get; }

    /// <summary>The View menu, whose opening the window answers with <see cref="Sync"/>.</summary>
    public ToolStripMenuItem View { get; }

    /// <summary>The HUD picker's items, by path (<see cref="StockHudKey"/> for TF2's stock HUD), so one can be checked and the rest cleared.</summary>
    public IReadOnlyDictionary<string, ToolStripMenuItem> HudItems { get; }

    /// <summary>The key <see cref="HudItems"/> uses for TF2's stock HUD, whose real path is null — and a dictionary key cannot be.</summary>
    public const string StockHudKey = "";

    /// <summary>Builds the whole menu.</summary>
    /// <param name="actions">What each item asks the viewer to do.</param>
    /// <param name="state">What the saved settings say, in plain values, for the items that open already checked.</param>
    /// <param name="bindings">Which key performs which action, so no shortcut is written in here.</param>
    /// <remarks>
    /// **Initial checked state comes from settings, not from the form**, so the menu can be built
    /// before anything else exists. Three items open checked because their feature is on by
    /// default — drawing the world, drawing entities and reflections — and those are literals rather
    /// than settings because they are not saved.
    /// </remarks>
    public ViewerMenu(
        ViewerMenuActions actions,
        MenuState state,
        KeyBindings bindings)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(bindings);

        Dictionary<string, ToolStripMenuItem> textureQualityItems = new(StringComparer.Ordinal);

        TextureQualityItems = textureQualityItems;

        Strip = new ViewerMenuStrip { Name = "MainMenu", AccessibleName = "Main menu" };

        ToolStripMenuItem file = new("&File")
        {
            Name = MainForm.FileMenuId,
            AccessibleName = "File menu",
        };

        ToolStripMenuItem open = new("&Open demo...")
        {
            Name = MainForm.OpenDemoItemId,
            AccessibleName = "Open demo",
        };
        Bind(open, ViewerAction.OpenDemo, bindings);
        open.Click += (_, _) => actions.OpenDemo();

        ToolStripMenuItem export = new("&Export assembly...")
        {
            Name = MainForm.ExportItemId,
            AccessibleName = "Export assembly",
            AccessibleDescription = "Write the open demo as assembly text that compiles back to it.",
        };
        export.Click += (_, _) => actions.ExportDemo();

        ToolStripMenuItem mend = new("Save &mended copy...")
        {
            Name = MainForm.MendItemId,
            AccessibleName = "Save mended copy",
            AccessibleDescription = "Write a damaged demo as it was mended on opening to a new file.",
        };
        mend.Click += (_, _) => actions.SaveMended();

        ToolStripMenuItem compile = new("&Compile assembly...")
        {
            Name = MainForm.CompileItemId,
            AccessibleName = "Compile assembly",
            AccessibleDescription = "Rebuild a byte-identical demo from its assembly text.",
        };
        compile.Click += (_, _) => actions.CompileDemo();

        ToolStripMenuItem exit = new("E&xit")
        {
            Name = MainForm.ExitItemId,
            AccessibleName = "Exit",
        };
        exit.Click += (_, _) => actions.Exit();

        ToolStripMenuItem gameFolder = new("TF2 &folder...")
        {
            Name = MainForm.GameFolderItemId,
            AccessibleName = MainForm.GameFolderItemName,
            AccessibleDescription = "Choose the Team Fortress 2 tf folder maps, models and configs are read from.",
        };
        gameFolder.Click += (_, _) => actions.ChooseGameFolder();

        // Checked while a folder is in use; read again as the menu opens, since the picker may be cancelled.
        OldGameFolder = new ToolStripMenuItem("O&ld TF2 folder for old demos...")
        {
            Name = MainForm.OldGameFolderItemId,
            AccessibleName = MainForm.OldGameFolderItemName,
            AccessibleDescription = "Choose an old TF2 of your own for models today's TF2 no longer has, or stop using it.",
            Checked = state.OldGameFolder,
        };
        OldGameFolder.Click += (_, _) => actions.SwitchOldGameFolder();

        FullScreen = new ToolStripMenuItem("&Full screen")
        {
            Name = MainForm.FullScreenItemId,
            AccessibleName = MainForm.FullScreenItemName,
            CheckOnClick = true,
        };
        Bind(FullScreen, ViewerAction.FullScreen, bindings);
        FullScreen.CheckedChanged += (_, _) => actions.SetFullScreen(FullScreen.Checked);

        // **Both modes offered, because neither is right for everyone.** Borderless always works
        // and alt-tabs instantly; exclusive is the lower-latency path and can be refused by DXGI.
        Borderless = new ToolStripMenuItem("&Borderless")
        {
            Name = MainForm.BorderlessItemId,
            AccessibleName = "Borderless full screen",
            Checked = !state.FullScreenExclusive,
        };
        Borderless.Click += (_, _) => actions.SetFullScreenExclusive(false);

        Exclusive = new ToolStripMenuItem("&Exclusive")
        {
            Name = MainForm.ExclusiveItemId,
            AccessibleName = "Exclusive full screen",
            Checked = state.FullScreenExclusive,
        };
        Exclusive.Click += (_, _) => actions.SetFullScreenExclusive(true);

        ToolStripMenuItem fullScreenMode = new("Full screen &mode")
        {
            Name = "FullScreenModeMenu",
            AccessibleName = "Full screen mode",
        };
        fullScreenMode.DropDownItems.Add(Borderless);
        fullScreenMode.DropDownItems.Add(Exclusive);

        // **Texture detail, chosen from the game's own mip chain.** Not a quality slider over
        // something resampled here: each level is an image Valve generated when the texture was
        // made, so a lower setting is a smaller read and a smaller upload rather than extra work.
        ToolStripMenuItem textureQuality = new("&Texture quality")
        {
            Name = MainForm.TextureQualityMenuId,
            AccessibleName = "Texture quality",
        };

        // The levels, their labels and which is in force are the settings owner's (`SettingsPresenter.Menu`); the
        // item's name and accessible name are built from the level's name here, as they were.
        foreach (MenuChoice choice in state.TextureQualities)
        {
            string chosen = choice.Key ?? string.Empty;
            string quality = chosen;

            ToolStripMenuItem item = new(choice.Label)
            {
                Name = "TextureQuality" + quality,
                AccessibleName = "Texture quality " + quality,
                Checked = choice.Chosen,
            };

            item.Click += (_, _) => actions.SetTextureQuality(chosen);
            textureQualityItems.Add(quality, item);
            textureQuality.DropDownItems.Add(item);
        }

        ToolStripMenuItem view = new("&View")
        {
            Name = MainForm.ViewMenuId,
            AccessibleName = MainForm.ViewMenuName,
        };

        View = view;

        // **A diagnostic view, kept in the product deliberately.** It answers "is anything here,
        // and what kind of thing is it", which a textured picture cannot - and which cost hours
        // this session when terrain, a material and a prop each went missing while the map still
        // looked like a map.
        SurfaceColours = new ToolStripMenuItem("Surface &colours")
        {
            Name = MainForm.SurfaceColoursItemId,
            CheckOnClick = true,
        };

        Bind(SurfaceColours, ViewerAction.SurfaceColours, bindings);
        SurfaceColours.CheckedChanged +=(_, _) => actions.SetSurfaceColours(SurfaceColours.Checked);

        // **A menu item as well as the cvar, because a cvar nobody can find is a cvar nobody uses.**
        // The owner's words are the requirement: "we need a fps overlay too, we dont have one so i
        // have no idea what fps we are rendering at and cant tell stutter in the demo from stutter
        // in the decode, from stutter in fps" — and later, "we might have a fps overlay i just dont
        // normally turn on, which you launching for me to check the sounds would have allowed me to
        // check". Something reached for mid-investigation has to be one keypress away.
        //
        // **It sets `cl_showfps 2`, not 1**, because the smoothed meter is the one that answers his
        // question. Mode 1 is an instantaneous rate that jumps every frame; mode 2 carries the worst
        // and best single frame beside the average, and an occasional long frame against a healthy
        // average is exactly what stutter looks like.
        //
        // **F8, which is free.** F9 is surface colours, F10 wireframe, F11 full screen and F12 the
        // screenshot — and F11 colliding with full screen silently broke it for days (B165), so a
        // new shortcut gets checked against the four already here rather than assumed spare.
        FrameRate = new ToolStripMenuItem("&Frame rate")
        {
            Name = MainForm.FrameRateItemId,
            CheckOnClick = true,
            Checked = state.ShowFrameRate,
            AccessibleName = "Frame rate",
            AccessibleDescription =
                "Draws TF2's own frame rate meter in the top right: the average, the worst and best " +
                "single frame in brackets, and how long this frame took.",
        };

        Bind(FrameRate, ViewerAction.FrameRate, bindings);
        FrameRate.CheckedChanged +=(_, _) =>
        {
            if (!_syncing)
            {
                actions.SetFrameRateMeter(FrameRate.Checked);
            }
        };

        // **Valve's `cl_showpos`, drawn by the same panel and therefore next to it in the menu.**
        // Added on the owner's direction as an INSTRUMENT rather than as a feature (D123): *"we
        // should display the position of the camera like cl_showpos in our viewer so we can SS that
        // and you can figure out the positions everything happens at and where you should be able
        // to see them"*.
        //
        // **Mode 1, the view's own position**, because that is the question a screenshot is being
        // taken to answer: where the CAMERA is. Mode 2 reports the watched player, which for a
        // free-camera shot of a piece of geometry says nothing about what is being looked at.
        PositionReadout = new ToolStripMenuItem("&Position")
        {
            Name = MainForm.PositionReadoutItemId,
            CheckOnClick = true,
            Checked = state.ShowPosition,
            AccessibleName = "Position",
            AccessibleDescription =
                "Draws TF2's own position readout under the frame rate: the camera's coordinates, " +
                "the direction it faces, and the watched player's speed.",
        };

        Bind(PositionReadout, ViewerAction.PositionReadout, bindings);
        PositionReadout.CheckedChanged +=(_, _) =>
        {
            if (!_syncing)
            {
                actions.SetPositionReadout(PositionReadout.Checked);
            }
        };

        // **Valve's `mat_wireframe`, replacing the brush outline that used to sit on F10.** The
        // outline drew precomputed BSP edge segments as an overlay — 60,764 of them, built for the
        // overhead view and, as the owner put it, "like an ortho overlay". It could not answer the
        // question a wireframe is for, because it drew edges from the map file rather than the
        // triangles actually submitted: no props, no models, nothing about what reached the GPU.
        //
        // This one is TF2's: studio models draw the studio render's own wireframe material, through
        // everything (`$ignorez`, B788), and ours draws the world's brushes in rasteriser fill, where TF2's is unread (B803), so an
        // edge on screen means that triangle was drawn — "not submitted" against "submitted and
        // invisible", which nothing else in this viewer can distinguish.
        Wireframe = new ToolStripMenuItem("&Wireframe")
        {
            Name = MainForm.WireframeItemId,
            CheckOnClick = true,
            Checked = false,
            AccessibleName = "Wireframe",
            AccessibleDescription =
                "Draws every surface as edges only, so geometry that never reached the screen can " +
                "be told apart from geometry that is drawn but invisible.",
        };

        Bind(Wireframe, ViewerAction.Wireframe, bindings);
        Wireframe.CheckedChanged +=(_, _) => actions.SetWireframe(Wireframe.Checked);

        // **`mat_specular`, and it is a diagnostic before it is a preference.** A cubemap
        // reflection is ADDED to an opaque surface, so a prop whose envmap term dominates draws in
        // the colour of whatever its cubemap holds — against a sky, that is the sky, and the prop
        // reads as geometry that was never drawn. Surface colours returns from the shader before
        // the reflection is added, which is why a surface can be invisible in the textured view
        // and present in the category view: the same triangles, coloured differently.
        //
        // **No shortcut, because F8 was already the frame rate's and every function key is taken.**
        // This carried ShortcutKeys = Keys.F8 alongside the frame-rate item, so two menu items
        // claimed one key and one of them silently did nothing — the same defect as F12, found in
        // the same audit, and the third instance of it in this file after B165's F11.
        //
        // The frame rate keeps F8 because it has a stated reason: it mirrors TF2's own cl_showfps
        // (B174). Reflections is a debug toggle with no such claim, and inventing Ctrl+F8 for it
        // would be an arbitrary answer to a question nobody asked. The menu still reaches it.
        Specular = new ToolStripMenuItem("&Reflections")
        {
            Name = MainForm.SpecularItemId,
            CheckOnClick = true,
            Checked = true,
            AccessibleName = "Reflections",
            AccessibleDescription =
                "Adds cubemap reflections to surfaces that ask for them. Turn off to see whether " +
                "a reflection is hiding a surface.",
        };

        Specular.CheckedChanged += (_, _) => actions.SetSpecular(Specular.Checked);

        // **Valve's `mat_phong`, default 1**, and it sits beside Reflections because it is the same
        // kind of switch: a material feature removed wholesale rather than a debug visualisation.
        // No shortcut, for the reason given above about Reflections — inventing one would be an
        // arbitrary answer to a question nobody asked, and the menu reaches it.
        Phong = new ToolStripMenuItem("&Highlights")
        {
            Name = MainForm.PhongItemId,
            CheckOnClick = true,

            // From the config, like every other item here that has one. A tick that disagreed with
            // what the renderer was doing would be worse than no tick at all.
            Checked = state.Phong,
            AccessibleName = "Highlights",
            AccessibleDescription =
                "Adds specular highlights to materials that ask for them. Turn off to see whether " +
                "a highlight is washing out a model.",
        };

        Phong.CheckedChanged += (_, _) =>
        {
            if (!_syncing)
            {
                actions.SetPhong(Phong.Checked);
            }
        };

        // **A submenu of three, because `mat_fullbright` has three states.** Offering it as a
        // checkbox would be the same mistake as reading the cvar's name and assuming a boolean —
        // and it is the more useful state, lighting-only, that a checkbox would drop.
        FullbrightMenu = new ToolStripMenuItem("&Lighting")
        {
            Name = MainForm.FullbrightItemId,
            AccessibleName = "Lighting",
            AccessibleDescription =
                "Substitutes the lighting or the texture, to tell a shadow apart from a dark " +
                "texture and a painted shape apart from a lit one.",
        };

        // **The keys come from the binding table, and the three actions are numbered after
        // `mat_fullbright`'s own argument** (B214, D101). They were F5, F6 and F7 — all three of
        // which TF2 binds to something else, and F5 is its SCREENSHOT key.
        foreach ((Fullbright mode, string label, ViewerAction action) in new[]
        {
            (Fullbright.Off, "&Normal", ViewerAction.FullbrightOff),
            (Fullbright.NoLighting, "&No lighting (mat_fullbright 1)", ViewerAction.FullbrightNoLighting),
            (Fullbright.LightingOnly, "Lighting &only (mat_fullbright 2)", ViewerAction.FullbrightLightingOnly),
        })
        {
            Fullbright chosen = mode;

            ToolStripMenuItem item = new(label)
            {
                Name = MainForm.FullbrightItemId + chosen,
                Checked = chosen == Fullbright.Off,
            };
            Bind(item, action, bindings);

            item.Click += (_, _) => actions.SetFullbright(chosen);

            FullbrightMenu.DropDownItems.Add(item);
        }

        // **`r_drawworld` and `r_drawentities`, which answer "which pass owns this".** The question
        // comes up the moment something is drawn twice, in the wrong order, or by code nobody
        // expected — and it took a day to answer by hand when static props turned out to be
        // inheriting the overlay pass's blend state (B154).
        DrawWorld = new ToolStripMenuItem("Draw &world")
        {
            Name = MainForm.DrawWorldItemId,
            CheckOnClick = true,
            Checked = true,
            AccessibleName = "Draw world",
            AccessibleDescription = "Draws map brushwork and its overlays. Turn off to see only entities.",
        };

        DrawWorld.CheckedChanged += (_, _) => actions.SetDrawWorld(DrawWorld.Checked);

        DrawEntities = new ToolStripMenuItem("Draw &entities")
        {
            Name = MainForm.DrawEntitiesItemId,
            CheckOnClick = true,
            Checked = true,
            AccessibleName = "Draw entities",
            AccessibleDescription = "Draws static props and models. Turn off to see only the map.",
        };

        DrawEntities.CheckedChanged += (_, _) => actions.SetDrawEntities(DrawEntities.Checked);

        // **A submenu of independent switches, because Valve's are independent cvars.** Grouping
        // them as radio items would be tidier and would misrepresent the engine: mat_drawflat and
        // mat_luxels compose, and seeing a luxel grid on flat-shaded geometry is a legitimate thing
        // to want when a shadow looks wrong and you cannot tell whether the texture is confusing
        // you.
        DebugMenu = new ToolStripMenuItem("&Debug views")
        {
            Name = MainForm.DebugMenuItemId,
            AccessibleName = "Debug views",
            AccessibleDescription =
                "Valve's per-surface debug visualisations: flat shading, the luxel grid, and " +
                "normal maps shown as colour.",
        };

        // **Each entry carries the flag it sets, and that is a bug fix rather than a tidy-up**
        // (B210). This was a name and a `switch` on that name — five arms with a default that set
        // `LeafVis`, against a list of SIX entries. So `mat_showlowresimage` could not be reached
        // from the UI at all, and Ctrl+T silently toggled the leaf box, which Ctrl+L then fought
        // over. Everything around it was tested: the flag, the renderer that reads it, a render
        // test, and a shortcut-collision test proving Ctrl+T claims a key nothing else has.
        //
        // The mapping sits beside the label now, so a seventh mode cannot be added without saying
        // what it sets — rather than being a second list, elsewhere, that has to agree with this one.
        // **Every key here comes from the binding table now** (B214, D101). F1 and F2 were TF2's
        // `+showroundinfo` and `show_quest_log`, so a pasted config took them; F3 and F4 stayed,
        // because those are two of the five function keys TF2 leaves alone.
        foreach ((string label, string cvar, ViewerAction bound, Func<DebugModes, bool, DebugModes> set)
            in new (string, string, ViewerAction, Func<DebugModes, bool, DebugModes>)[]
        {
            ("Flat &shading (mat_drawflat)", nameof(DebugModes.DrawFlat), ViewerAction.DrawFlat,
                static (modes, on) => modes with { DrawFlat = on }),

            ("&Luxel grid (mat_luxels)", nameof(DebugModes.Luxels), ViewerAction.Luxels,
                static (modes, on) => modes with { Luxels = on }),

            ("&Normal maps (mat_normalmaps)", nameof(DebugModes.NormalMaps), ViewerAction.NormalMaps,
                static (modes, on) => modes with { NormalMaps = on }),

            ("Bump &basis (mat_bumpbasis)", nameof(DebugModes.BumpBasis), ViewerAction.BumpBasis,
                static (modes, on) => modes with { BumpBasis = on }),


            // **Not F11, which is full screen — this collided and full screen lost.** The debug
            // group runs F1..F4 and every remaining function key was already taken (F5..F7
            // lighting, F8 reflections, F9 surface colours, F10 wireframe, F11 full screen, F12
            // capture), so this one reached for F11 without checking. WinForms dispatches a
            // duplicate shortcut to one item, and the later registration won: pressing F11 toggled
            // the leaf box and the window never went full screen.
            //
            // **Three UI tests went red the moment it landed and stayed red**, which is the part
            // worth keeping. The owner spotted it by eye — "the app never went full screen, it did
            // seem to try to start the leaf debug though" — and that sentence names both halves of
            // a collision that no single test could describe.
            //
            // Off the function-key run rather than onto Shift+F11, deliberately: a modified twin of
            // the full-screen key is a mis-press away from the bug this fixes. Ctrl+L is mnemonic
            // for leaf, and the menu shows the binding.
            ("Leaf &box (mat_leafvis)", nameof(DebugModes.LeafVis), ViewerAction.LeafVis,
                static (modes, on) => modes with { LeafVis = on }),

            // **Ctrl+T, and for the same reason as Ctrl+L above: the function keys are full.** The
            // last of B153's set, and the only one that needed the asset rather than a shader
            // branch — every VTF's thumbnail had been skipped on the way past until now.
            ("Low-res &image (mat_showlowresimage)",
                nameof(DebugModes.ShowLowResImage),
                ViewerAction.LowResImage,
                static (modes, on) => modes with { ShowLowResImage = on }),
        })
        {
            string which = cvar;
            Func<DebugModes, bool, DebugModes> apply = set;

            ToolStripMenuItem item = new(label)
            {
                Name = MainForm.DebugMenuItemId + which,
                CheckOnClick = true,
            };
            Bind(item, bound, bindings);

            item.CheckedChanged += (sender, _) =>
            {
                if (sender is ToolStripMenuItem toggled)
                {
                    actions.SetDebugMode(apply, toggled.Checked);
                }
            };

            DebugMenu.DropDownItems.Add(item);
        }

        // **The screenshot key is bound ONCE, in ProcessCmdKey, and this item only DISPLAYS it.**
        // It carried `ShortcutKeys` as well, so the key was registered twice — by the menu and by
        // the form — and pressing it did nothing at all: no file, no log line, no error. The owner
        // spotted the shape immediately: "if f12 is double bound it wont work".
        //
        // This is the second time in this file. B165 was the same mistake on F11, which silently
        // broke full screen for days. A shortcut belongs to one owner; the other one says so in
        // text.
        //
        // **And the text it says must be ASKED, not typed** (B239). This label was the literal
        // "F12" and stayed that way when B214 moved the screenshot to F5 for Valve parity — F5 is
        // TF2's own screenshot key — so the menu told the owner to press a key that does nothing
        // for weeks. A label is not a registration, so nothing breaks when it drifts, which is
        // precisely why it drifts. D101's rule is that every key comes from the binding table, and
        // a key a menu PRINTS is no different from one it acts on.
        ToolStripMenuItem screenshot = new("Save a &screenshot")
        {
            Name = MainForm.ScreenshotItemId,
            AccessibleName = MainForm.ScreenshotItemName,
            AccessibleDescription = "Writes a picture of the viewport beside the viewer's log.",
        };
        Bind(screenshot, ViewerAction.Screenshot, bindings, printedOnly: true);

        screenshot.Click += (_, _) => actions.Screenshot();

        view.DropDownItems.Add(screenshot);

        // `startmovie` and `endmovie` have no key of TF2's, so none is printed; the status line says which it did.
        ToolStripMenuItem movie = new("Start or stop &recording a movie")
        {
            Name = MainForm.MovieItemId,
            AccessibleName = MainForm.MovieItemName,
            AccessibleDescription = "Writes every frame and the sound for a video editor, until chosen again.",
        };
        movie.Click += (_, _) => actions.ToggleMovie();
        view.DropDownItems.Add(movie);
        view.DropDownItems.Add(Wireframe);
        view.DropDownItems.Add(Specular);
        view.DropDownItems.Add(Phong);
        view.DropDownItems.Add(FullbrightMenu);
        view.DropDownItems.Add(DrawWorld);
        view.DropDownItems.Add(DrawEntities);
        view.DropDownItems.Add(DebugMenu);
        view.DropDownItems.Add(SurfaceColours);
        view.DropDownItems.Add(FrameRate);
        view.DropDownItems.Add(PositionReadout);
        view.DropDownItems.Add(FullScreen);
        view.DropDownItems.Add(fullScreenMode);
        view.DropDownItems.Add(textureQuality);
        view.DropDownItems.Add(Volume(state, actions));
        view.DropDownItems.Add(Sky);
        FillSkies(actions);
        Sky.DropDownOpening += (_, _) => FillSkies(actions);

        // No bound key sets it, so nothing but a click moves its check.
        ToolStripMenuItem dark = new("Dar&k window")
        {
            Name = MainForm.DarkWindowItemId,
            AccessibleName = MainForm.DarkWindowItemName,
            AccessibleDescription = "Dark or light menus, buttons and playlist, from the next start of the viewer.",
            CheckOnClick = true,
            Checked = state.DarkWindow,
        };
        dark.Click += (_, _) => actions.SetDarkWindow(dark.Checked);
        view.DropDownItems.Add(dark);

        file.DropDownItems.Add(open);
        file.DropDownItems.Add(mend);
        file.DropDownItems.Add(export);
        file.DropDownItems.Add(compile);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(gameFolder);
        file.DropDownItems.Add(OldGameFolder);
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownItems.Add(exit);

        Strip.Items.Add(file);
        Strip.Items.Add(view);

        // **The HUD picker (D193).** One item per HUD found in the program's own custom/ folder,
        // plus "TF2 default" — never anything from the game's own tf/custom, which stays the
        // parity reference every test reads. Checked as a group, like the full-screen mode items.
        Dictionary<string, ToolStripMenuItem> hudItems = [];

        HudItems = hudItems;

        if (state.Huds is { Count: > 0 } hudOptions)
        {
            ToolStripMenuItem hudMenu = new("&Hud")
            {
                Name = MainForm.HudMenuId,
                AccessibleName = "Hud",
            };

            foreach (MenuChoice option in hudOptions)
            {
                string? path = option.Key;

                ToolStripMenuItem item = new(option.Label)
                {
                    Name = "Hud" + (path ?? "Default").GetHashCode(StringComparison.Ordinal),
                    AccessibleName = "Hud " + option.Label,
                    Checked = option.Chosen,
                };

                item.Click += (_, _) =>
                {
                    foreach (ToolStripMenuItem other in hudItems.Values)
                    {
                        other.Checked = false;
                    }

                    item.Checked = true;
                    actions.SetChosenHud(path);
                };

                hudItems.Add(path ?? StockHudKey, item);
                hudMenu.DropDownItems.Add(item);
            }

            Strip.Items.Add(hudMenu);
        }
    }

    /// <summary>Each item's key, and whether the menu only prints it rather than registering it.</summary>
    private readonly List<(ToolStripMenuItem Item, ViewerAction Action, bool PrintedOnly)> _shortcuts = [];

    /// <summary>Sets every item's shortcut from the binding table (B214, D101).</summary>
    /// <param name="bindings">Which key performs which action.</param>
    /// <remarks>
    /// **Called again whenever the player's config is reloaded** (D210 follow-up): a TF2 folder picked at
    /// startup reads the player's binds after this menu was built, and a menu built once kept printing
    /// the keys from before.
    /// </remarks>
    /// <remarks>
    /// **Every registered shortcut is cleared before any is set, once one changes** (B821 reviews 2 and 3, Fable): WinForms keeps an owner's shortcuts
    /// in one table and an item's setter removes its old key there, so two items swapping keys one at a time had the
    /// second remove the first's new entry, and that key fired nothing. A run-time bind reaches this on a key press.
    /// </remarks>
    public void ApplyBindings(KeyBindings bindings)
    {
        ArgumentNullException.ThrowIfNull(bindings);

        // Every registered item, the unchanged ones too, once any changes (review 3, Fable): an unchanged item sharing a key
        // with one that gives it up would otherwise lose the table entry, as its own setter does nothing on an equal value.
        // A loop, not a lambda: a closure over the table would be a view type holding a Presentation object (D214).
        bool anyChanges = false;

        foreach ((ToolStripMenuItem item, ViewerAction action, bool printedOnly) in _shortcuts)
        {
            anyChanges |= !printedOnly && item.ShortcutKeys != Registered(bindings.KeyFor(action));
        }

        foreach ((ToolStripMenuItem item, _, bool printedOnly) in _shortcuts)
        {
            if (anyChanges && !printedOnly)
            {
                item.ShortcutKeys = Keys.None;
            }
        }

        foreach ((ToolStripMenuItem item, ViewerAction action, bool printedOnly) in _shortcuts)
        {
            SetKey(item, action, printedOnly, bindings);
        }
    }

    /// <summary>Clicks the item bound to an action, as its shortcut would (B825).</summary>
    /// <param name="action">The action; nothing happens when no item carries it.</param>
    /// <remarks>
    /// The console ran the key's command, and a click is what the item's own handlers answer: a ticking item moves its
    /// tick and reports the change, as the mouse does.
    /// </remarks>
    public void Perform(ViewerAction action)
    {
        foreach ((ToolStripMenuItem item, ViewerAction bound, _) in _shortcuts)
        {
            if (bound == action)
            {
                item.PerformClick();
                return;
            }
        }
    }

    /// <summary>Records an item's action and sets its key now, before the item joins a menu.</summary>
    /// <remarks>
    /// **Set at construction, not by <see cref="ApplyBindings"/> after the strip is assembled.** Setting
    /// <c>ShortcutKeys</c> on an item that already has an owner hung every Viewer3D test that loads a
    /// demo on a form never shown (B498): the load's hand-back to the UI thread waited on a thread with
    /// no message loop. Before an owner exists it is a plain property write, as it always was.
    /// </remarks>
    private void Bind(ToolStripMenuItem item, ViewerAction action, KeyBindings bindings, bool printedOnly = false)
    {
        _shortcuts.Add((item, action, printedOnly));
        SetKey(item, action, printedOnly, bindings);
    }

    private static void SetKey(ToolStripMenuItem item, ViewerAction action, bool printedOnly, KeyBindings bindings)
    {
        string key = bindings.KeyFor(action);

        if (printedOnly)
        {
            item.ShortcutKeyDisplayString = key;
            return;
        }

        // **A key WinForms will not register is printed instead** (B821 review 4, Fable): its setter throws on a shortcut
        // with no modifier unless it is a function key, Insert or Delete, and a config may bind `p` to a menu action. The
        // item names the key, and the console performs it: the session asks this menu to click the item (B825).
        Keys keys = Registered(key);
        item.ShortcutKeys = keys;
        item.ShortcutKeyDisplayString = keys == Keys.None && key.Length > 0 ? key : null;
    }

    /// <summary>The key a menu item can register for a bind, or none when WinForms would refuse it.</summary>
    private static Keys Registered(string key)
    {
        Keys keys = KeyNames.Resolve(key);
        return ToolStripManager.IsValidShortcut(keys) ? keys : Keys.None;
    }

    /// <summary>The View menu's Sky submenu (D307).</summary>
    public ToolStripMenuItem Sky { get; } = new("Sk&y")
    {
        Name = MainForm.SkyMenuId,
        AccessibleName = "Sky",
        AccessibleDescription = "The sky drawn on every map: the map's own, or one of the game's.",
    };

    /// <summary>Lists the skies again: the install opens after this menu is made, and a console may have set one.</summary>
    /// <param name="actions">Where the skies come from and where a choice goes.</param>
    internal void FillSkies(ViewerMenuActions actions)
    {
        // Disposing one takes it out of the menu.
        while (Sky.DropDownItems.Count > 0)
        {
            Sky.DropDownItems[^1].Dispose();
        }

        foreach (MenuChoice choice in actions.Skies())
        {
            string? sky = choice.Key;
            // A menu takes one `&` for its underlined letter.
            ToolStripMenuItem item = new(choice.Label.Replace("&", "&&", StringComparison.Ordinal))
            {
                Name = "Sky" + (sky ?? "Own"),
                AccessibleName = "Sky " + choice.Label,
                Checked = choice.Chosen,
            };

            item.Click += (_, _) => actions.SetSkybox(sky);
            Sky.DropDownItems.Add(item);
        }
    }

    /// <summary>
    /// TF2's Audio options as far as this viewer has them: `volume` in tenths, and `snd_mute_losefocus`. Levels and what
    /// each sets are the settings owner's (`SettingsPresenter.Menu`); a bound key reaches the same store (D215).
    /// </summary>
    private ToolStripMenuItem Volume(MenuState state, ViewerMenuActions actions)
    {
        ToolStripMenuItem volume = new("&Volume") { Name = MainForm.VolumeMenuId, AccessibleName = "Volume" };
        List<ToolStripMenuItem> levels = _volumeLevels;

        foreach (MenuChoice choice in state.Volumes)
        {
            string key = choice.Key ?? string.Empty;
            ToolStripMenuItem item = new(choice.Label)
            {
                Name = "Volume" + key,
                AccessibleName = "Volume " + choice.Label,
                Checked = choice.Chosen,
            };

            item.Click += (_, _) =>
            {
                foreach (ToolStripMenuItem other in levels)
                {
                    other.Checked = false;
                }

                item.Checked = true;
                actions.SetVolume(key);
            };

            levels.Add(item);
            volume.DropDownItems.Add(item);
        }

        ToolStripMenuItem mute = new("&Mute when not focused")
        {
            Name = "MuteLoseFocus",
            AccessibleName = "Mute when not focused",
            CheckOnClick = true,
            Checked = state.MuteLoseFocus,
        };

        mute.CheckedChanged += (_, _) =>
        {
            if (!_syncing)
            {
                actions.SetMuteLoseFocus(mute.Checked);
            }
        };

        _muteLoseFocus = mute;
        volume.DropDownItems.Add(new ToolStripSeparator());
        volume.DropDownItems.Add(mute);

        return volume;
    }

    /// <summary>The Volume menu's levels, in menu order.</summary>
    private readonly List<ToolStripMenuItem> _volumeLevels = [];

    /// <summary>The Volume menu's `snd_mute_losefocus` item.</summary>
    private ToolStripMenuItem? _muteLoseFocus;

    /// <summary>Set while <see cref="Sync"/> moves checks to the settings, so a moved check calls no action and saves nothing.</summary>
    private bool _syncing;

    /// <summary>Moves the checks a ConVar set without the menu can stale to what the settings say now (D215).</summary>
    /// <param name="state">The settings, as `SettingsPresenter.Menu` gives them.</param>
    /// <remarks>A bind, `toggle` or `incrementvar` sets these without the menu, so the window calls this as View opens.</remarks>
    public void Sync(MenuState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _syncing = true;

        try
        {
            FrameRate.Checked = state.ShowFrameRate;
            PositionReadout.Checked = state.ShowPosition;
            Phong.Checked = state.Phong;
            OldGameFolder.Checked = state.OldGameFolder;

            foreach (MenuChoice choice in state.TextureQualities)
            {
                if (TextureQualityItems.TryGetValue(choice.Key ?? string.Empty, out ToolStripMenuItem? item))
                {
                    item.Checked = choice.Chosen;
                }
            }

            foreach (MenuChoice choice in state.Huds)
            {
                if (HudItems.TryGetValue(choice.Key ?? StockHudKey, out ToolStripMenuItem? item))
                {
                    item.Checked = choice.Chosen;
                }
            }

            for (int at = 0; at < _volumeLevels.Count && at < state.Volumes.Count; at++)
            {
                _volumeLevels[at].Checked = state.Volumes[at].Chosen;
            }

            _muteLoseFocus?.Checked = state.MuteLoseFocus;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>Disposes the strip and every item it built.</summary>
    /// <remarks>
    /// **Ownership moved with the items** (B188, D90). `MainForm.Dispose` used to name thirteen of
    /// these one at a time, under a comment admitting why: *"Both are in Controls, which
    /// base.Dispose already walks — but the analyzer cannot see that ownership, and stating it costs
    /// nothing and is true."* The same reasoning applies here and the same explicitness answers it,
    /// but now it sits beside the code that constructed them.
    ///
    /// **Disposing the strip already cascades**, since a `ToolStrip` owns its items and a submenu
    /// owns its drop-down. The named calls are belt and braces for the analyzer; `Dispose` is
    /// idempotent on WinForms components, so the repetition is free.
    /// </remarks>
    public void Dispose()
    {
        Borderless.Dispose();
        Exclusive.Dispose();

        foreach (ToolStripMenuItem item in TextureQualityItems.Values)
        {
            item.Dispose();
        }

        Wireframe.Dispose();
        FrameRate.Dispose();
        PositionReadout.Dispose();
        Specular.Dispose();
        Phong.Dispose();

        // Disposing the submenu disposes the three items it owns.
        FullbrightMenu.Dispose();
        DrawWorld.Dispose();
        DrawEntities.Dispose();
        DebugMenu.Dispose();
        SurfaceColours.Dispose();
        FullScreen.Dispose();
        OldGameFolder.Dispose();

        foreach (ToolStripMenuItem item in HudItems.Values)
        {
            item.Dispose();
        }

        foreach (ToolStripMenuItem item in _volumeLevels)
        {
            item.Dispose();
        }

        _muteLoseFocus?.Dispose();
        Strip.Dispose();
    }
}
