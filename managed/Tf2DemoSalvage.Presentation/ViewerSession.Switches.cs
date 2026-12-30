using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Logging;
using Tf2DemoSalvage.Render;

namespace Tf2DemoSalvage.Presentation;

public sealed partial class ViewerSession
{
    /// <summary>Which <c>mat_fullbright</c> substitution is showing.</summary>
    public Fullbright Fullbright { get; private set; } = Fullbright.Off;

    /// <summary>Whether surfaces are coloured by category; the menu item is its tick, and reports every change here.</summary>
    private bool _surfaceColours;

    /// <summary>Which of Valve's per-surface debug views are showing.</summary>
    private DebugModes _debug = DebugModes.None;

    /// <summary>Chooses a lighting substitution and ticks the matching menu item.</summary>
    /// <param name="mode">Which substitution to show.</param>
    /// <remarks>
    /// Public so a test can drive it without synthesising a menu click. The menu items call this
    /// too, so there is one path rather than a UI path and a test path that can disagree.
    /// </remarks>
    public void SetFullbright(Fullbright mode)
    {
        // Recorded for this run, as `SetPhong` records `mat_phong` (D215, B671 review): `sv_cheats 0` reverts what the
        // settings hold, and a menu fullbright the settings never heard of would survive it.
        if (_settingsOwner.Fullbright != (int)mode)
        {
            _settingsOwner.SetConVar(
                Scene.ViewerSettings.FullbrightCommand, ((int)mode).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        Fullbright = mode;

        _window.ShowFullbright((int)mode);

        _renderLog.LogInformation("{Message}", $"mat_fullbright {(int)mode}");

        if (_device is { } device)
        {
            device.Fullbright = mode;
        }

        _window.Redraw();
    }

    /// <summary>How full screen is entered.</summary>
    // The stray second summary removed here on 2026-08-26 — "Whether the viewport is filling the
    // screen" — belongs to `IsFullScreen`, sixty lines below, which has its own.
    public bool FullScreenExclusive => _settingsOwner.FullScreenExclusive;

    /// <summary>Chooses how full screen is entered, and remembers it.</summary>
    /// <param name="exclusive">The exclusive mode; borderless otherwise.</param>
    /// <remarks>
    /// Applied immediately when already full screen, so the choice can be judged by making it
    /// rather than by restarting. What is remembered, saved and said is the settings owner's
    /// (`SettingsPresenter.SetFullScreenExclusive`); the check marks and the device are this window's.
    /// </remarks>
    public void SetFullScreenExclusive(bool exclusive)
    {
        _window.ShowFullScreenExclusive(exclusive);

        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_settingsOwner.SetFullScreenExclusive(exclusive, _window.IsFullScreen && _device is { } device ? device.SetExclusiveFullScreen : null)
            is { } said)
        {
            _window.Status = said;
        }
    }

    /// <summary>How much texture detail is loaded, by level name.</summary>
    public string TextureQuality => _settingsOwner.TextureQuality;

    /// <summary>Chooses how much texture detail to load, and remembers it.</summary>
    /// <param name="quality">The detail level's name, as the menu's item carries it.</param>
    public void SetTextureQuality(string quality)
    {
        _window.ShowTextureQuality(quality);

        _window.Status = _settingsOwner.SetTextureQuality(quality);
    }

    /// <summary>Sets `volume` from the menu, and remembers it; reaches the mix on the next frame.</summary>
    /// <param name="percent">The level's key, as the menu's item carries it.</param>
    public void SetVolume(string percent)
    {
        if (_settingsOwner.SetVolume(percent) is { } status)
        {
            _window.Status = status;
        }
    }

    /// <summary>Sets `snd_mute_losefocus` from the menu, and remembers it.</summary>
    /// <param name="on">Whether to go silent while another window has focus.</param>
    public void SetMuteLoseFocus(bool on)
    {
        if (_settingsOwner.SetMuteLoseFocus(on) is { } status)
        {
            _window.Status = status;
        }
    }

    /// <summary>The skies the menu offers, asked each time it opens (D307).</summary>
    public IReadOnlyList<MenuChoice> Skies() => _presenter.Skies();

    /// <summary>Chooses the sky drawn on every map, and remembers it; the next frame has it.</summary>
    /// <param name="sky">Its name, or null for the map's own.</param>
    public void SetSkybox(string? sky)
    {
        if (_settingsOwner.SetSkybox(sky) is { } status)
        {
            _window.Status = status;
        }
    }

    /// <summary>Whether the window is to be dark, asked before it makes its controls.</summary>
    public bool DarkWindow => _settingsOwner.DarkWindow;

    /// <summary>Chooses a dark or a light window, from its next start on.</summary>
    /// <param name="dark">Dark; light otherwise.</param>
    public void SetDarkWindow(bool dark) => _window.Status = _settingsOwner.SetDarkWindow(dark);

    /// <summary>Whether an old TF2's folder is in use (D303).</summary>
    public bool UsesOldGameFolder => _settingsOwner.OldGameFolder is not null;

    /// <summary>Uses an old TF2's folder for the models today's TF2 lacks (D303).</summary>
    /// <param name="selected">The folder picked, or null to use none.</param>
    public void SetOldGameFolder(string? selected) => _window.Status = _settingsOwner.SetOldGameFolder(selected, _presenter.HasInstall);

    /// <summary>How wide the list of demos is (B1048).</summary>
    public int PlaylistWidth => _settingsOwner.PlaylistWidth;

    /// <summary>The narrowest its edge may be dragged.</summary>
    public static int NarrowestPlaylist => Scene.ViewerSettings.NarrowestPlaylist;

    /// <summary>Remembers how wide the list of demos was dragged.</summary>
    /// <param name="width">In pixels.</param>
    public void SetPlaylistWidth(int width)
    {
        if (_settingsOwner.SetPlaylistWidth(width) is { } status)
        {
            _window.Status = status;
        }
    }

    /// <summary>Turns the surface-category view on or off.</summary>
    /// <param name="on">Whether to colour surfaces by category.</param>
    /// <remarks>
    /// **A world rebuild rather than a repaint, unlike its neighbours below.** The category colour
    /// is baked into the vertex data, so the geometry has to be built again; the others are shader
    /// constants and a repaint is enough.
    /// </remarks>
    public void SetSurfaceColours(bool on)
    {
        _surfaceColours = on;

        // **The legend goes in the log, because a colour nobody can name is not an answer.**
        // Violet was read as "the sign" and white as "an uncoloured surface" during the B154
        // hunt, both wrong, and there was nowhere to look it up.
        _renderLog.LogInformation(
            "{Message}",
            on
                ? "surface colours on — grey-blue brushwork, green terrain, orange props, " +
                  "violet overlays, Valve's magenta chequer where a material resolved to " +
                  "nothing; brush entities take their own FGD colour, magenta where the class " +
                  "states none, as Hammer draws them"
                : "surface colours off");

        // **`ClearWorld` throws away the models too, and only the map came back** (B219). It
        // disposes the world and empties `_packedModels` with the buffers they feed; `Invalidate`
        // re-projects and re-uploads the brushwork, and nothing re-ran `UploadModels`, because
        // `MomentScene` asks for one only when the model set GREW — which after a clear it has not.
        //
        // The owner: *"setting surface colors on removes the viewmodel and doesnt bring it back, so
        // i need you to restart the program"*. Every model, not just the viewmodel, and the log had
        // been saying so 444,242 times in seven seconds.
        //
        // **A repaint, not a rebuild, and the owner asked for exactly that**: *"it shouldnt, which
        // is why its super slow compared to any other view"*. It rebuilt because the colours were
        // baked into vertices — flat colours by surface kind in `MapWorldBuilder`, Valve's per-class
        // colours in `BrushModels` — so switching the view meant rebuilding every vertex in the map.
        //
        // Neither is baked now. A batch carries its `SurfaceCategory` and an instance carries its
        // class colour, so the view is a shader constant like `mat_phong`, and the flag reaches
        // the draw through `SetCamera` on the next frame.
        //
        // **B219 goes with it.** `ClearWorld` was here, and it discarded every model's GPU buffer
        // while only the map was re-uploaded — the viewmodel and every prop gone until a restart.
        // The fix that pairs it with `MomentScene.Uploaded = false` still stands for the other
        // callers; this one no longer needs either.
        _window.Redraw();
    }

    /// <summary>Shows or hides Valve's frame rate meter.</summary>
    /// <param name="on">Whether to draw it.</param>
    /// <remarks>
    /// **Two, not one**, because `cl_showfps 2` is the form that names the worst and best frame as
    /// well as the average, and the smoothed single number is the one this project has repeatedly
    /// found hides a stall.
    /// </remarks>
    public void SetFrameRateMeter(bool on) => _settingsOwner.SetFrameRateMeter(on);

    /// <summary>Shows or hides Valve's position readout.</summary>
    /// <param name="on">Whether to draw it.</param>
    /// <remarks>
    /// **One, not two.** `cl_showpos 1` reports the VIEW's own origin and angles, which is the
    /// question a screenshot is taken to answer — where the camera is. Mode 2 reports the watched
    /// player instead, and for a free-camera shot of a piece of geometry that says nothing about
    /// what is being looked at. Someone who wants the player can still write `cl_showpos 2` in a
    /// config; the menu offers the useful one.
    /// </remarks>
    public void SetPositionReadout(bool on)
    {
        _settingsOwner.SetPositionReadout(on);

        // **Invalidated, unlike the frame-rate meter beside it.** That one is only ever switched on
        // while frames are already being produced, because it exists to measure them. This can be
        // switched on while playback is paused, and a paused viewer redraws on demand — without
        // this the readout would not appear until something else caused a frame.
        _window.Redraw();
    }

    /// <summary>Valve's <c>mat_wireframe</c>.</summary>
    /// <param name="on">Whether to draw edges only.</param>
    /// <remarks>
    /// The menu is ungated by <c>sv_cheats</c> (D253), and records the value for this run as <see cref="SetFullbright"/>
    /// does (D215), so a later <c>toggle mat_wireframe</c> reads what the menu set and <c>sv_cheats 0</c> reverts it (B791).
    /// </remarks>
    public void SetWireframe(bool on)
    {
        // The client value wherever it lives — the settings, or a watcher config's line the console keeps — so a config's
        // `mat_wireframe 2` is not recorded over as "1" when the device opens (B791 review 14).
        if (Wireframes(ClientConVar(WireframeCommand) ?? "0") != on)
        {
            _settingsOwner.SetConVar(WireframeCommand, on ? "1" : "0");
        }

        // The VALUE reaches the device, not the tick (B803): 2 and 3 draw differently from 1 (`engine.dll` `FUN_1800dc720`).
        int mode = on ? WireframeMode(ClientConVar(WireframeCommand) ?? "1") : 0;

        SetRenderToggle(WireframeCommand, on, (device, _) => device.Wireframe = mode);
    }

    /// <summary>Valve's name for the wireframe switch, a cheat ConVar (B791).</summary>
    private const string WireframeCommand = "mat_wireframe";

    /// <summary>A <c>mat_wireframe</c> value's integer, as `WireFrameMode()` reads it (`view.h:68`).</summary>
    private static int WireframeMode(string value) => Core.Net.ConVarNumber.GetInt(value);

    /// <summary>Whether a <c>mat_wireframe</c> value draws wireframe: its integer is not zero.</summary>
    private static bool Wireframes(string value) => WireframeMode(value) != 0;

    /// <summary>Valve's <c>r_drawworld</c>.</summary>
    /// <param name="on">Whether to draw the level's brushwork.</param>
    public void SetDrawWorld(bool on) =>
        SetRenderToggle("r_drawworld", on, static (device, value) => device.DrawWorld = value);

    /// <summary>Valve's <c>r_drawentities</c>.</summary>
    /// <param name="on">Whether to draw props and models.</param>
    public void SetDrawEntities(bool on) =>
        SetRenderToggle("r_drawentities", on, static (device, value) => device.DrawEntities = value);

    /// <summary>Valve's <c>mat_specular</c>.</summary>
    /// <param name="on">Whether to draw specular reflections.</param>
    /// <remarks>
    /// **A repaint, not a world rebuild: the bind reads it per material and the geometry is untouched** (B720 part 5;
    /// it was one shader constant that dropped every reflection). The rebuild was why reflections appeared instantly
    /// while every other debug view waited — it was doing far more work to get the same repaint.
    /// </remarks>
    public void SetSpecular(bool on)
    {
        // Recorded for this run (D215, B671 review), so a later `toggle mat_specular` reads what the menu set.
        if (_settingsOwner.Specular != on)
        {
            _settingsOwner.SetConVar(Scene.ViewerSettings.SpecularCommand, on ? "1" : "0");
        }

        SetRenderToggle(Scene.ViewerSettings.SpecularCommand, on, static (device, value) => device.Specular = value);
    }

    /// <summary>Valve's <c>mat_phong</c>.</summary>
    /// <param name="on">Whether materials asking for <c>$phong</c> get their highlight.</param>
    /// <remarks>
    /// **A repaint** — a shader constant on the world camera, no geometry
    /// touched. Added for B170, where the question "is the highlight what washes out a modern
    /// weapon" had no instrument: this viewer had `mat_specular` for cubemap reflections and
    /// nothing at all for phong, so the one manipulation that would settle it could not be made.
    /// </remarks>
    public void SetPhong(bool on)
    {
        // Recorded for this run, as a bind's `mat_phong` is, so the menu's check re-reads what the menu set (D215).
        _settingsOwner.SetConVar(Scene.ViewerSettings.PhongCommand, on ? "1" : "0");
        ApplyMaterialSwitch(Scene.ViewerSettings.PhongCommand, on);
    }

    /// <summary>A ConVar a key, the console or an exec'd cfg set at run time, already in the settings (D215).</summary>
    /// <param name="sender">The console.</param>
    /// <param name="set">The ConVar and its value.</param>
    /// <remarks>
    /// `mat_phong` and `mat_bumpmap` take the menu's route (B720, D69): in TF2 the ConVar is the setting, and its change
    /// reloads every model whoever set it (`materialsystem.dll` `FUN_180018fd0`).
    /// </remarks>
    private void OnConVarSet(object? sender, ConVarSetEventArgs set)
    {
        // A tick's run inside a frame: the frame's earlier ticks still read the value it replaced (B839).
        _conVarsByTick.Set(set.Name, set.Before);

        if (set.Name.Equals(Scene.ViewerSettings.PhongCommand, StringComparison.OrdinalIgnoreCase))
        {
            ApplyMaterialSwitch(Scene.ViewerSettings.PhongCommand, _settingsOwner.MaterialSwitches.Phong);
        }
        else if (set.Name.Equals(Scene.ViewerSettings.BumpMapCommand, StringComparison.OrdinalIgnoreCase))
        {
            ApplyMaterialSwitch(Scene.ViewerSettings.BumpMapCommand, _settingsOwner.MaterialSwitches.BumpMapping);
        }

        // **`mat_specular` and `mat_fullbright` take the menu's route too** (B671): in TF2 the shaders hold the ConVar
        // (`BaseVSShader.cpp:50`, `lightmappedgeneric_dx9_helper.cpp:21` and `:166-170`), so a set from anywhere is the
        // switch. They reached the settings and stopped there, and the device drew on as before. As at the hand-over
        // (`SettingsPresenter.ApplyOver`): the Reflections tick calls `SetSpecular`, and `SetFullbright` moves the ticks.
        else if (set.Name.Equals(Scene.ViewerSettings.SpecularCommand, StringComparison.OrdinalIgnoreCase))
        {
            _window.ShowSpecular(_settingsOwner.Specular);
        }
        else if (set.Name.Equals(Scene.ViewerSettings.FullbrightCommand, StringComparison.OrdinalIgnoreCase))
        {
            SetFullbright((Fullbright)_settingsOwner.Fullbright);
        }

        // **`mat_wireframe` from a config, a bind or a launch line** (B791), which the console admits only with `sv_cheats`:
        // the menu's tick is the switch, and the menu reaches the device by its own route.
        else if (set.Name.Equals(WireframeCommand, StringComparison.OrdinalIgnoreCase))
        {
            _window.ShowWireframe(Wireframes(set.Value));

            // **A change of value with the tick unchanged reaches the device too** (B803): 1 to 2 moves no tick, so the menu
            // reports nothing, and the overlay would stay `debugworldwireframe`.
            if (Wireframes(set.Value) && _device is { } device && device.Wireframe != WireframeMode(set.Value))
            {
                device.Wireframe = WireframeMode(set.Value);
                _window.Redraw();
            }
        }

        // **The glint ConVars too** (B725): the studio render reads both at every eye draw (`studiorender.dll`
        // `0x18001e071`, `0x18001e0ad`), so a set from anywhere is the switch.
        else if (set.Name.Equals(Scene.ViewerSettings.GlintAlwaysDrawCommand, StringComparison.OrdinalIgnoreCase) ||
                 set.Name.Equals(Scene.ViewerSettings.GlintProceduralCommand, StringComparison.OrdinalIgnoreCase))
        {
            Scene.GlintSwitches glint = _settingsOwner.EyeGlint;

            _renderLog.LogInformation("{Message}", $"{set.Name} {set.Value}");

            if (_device is { } device)
            {
                device.EyeGlint = glint;
            }

            _window.Redraw();
        }

        // **Every other ConVar the engine reads where it uses it** (B790): `r_lightmap_bicubic`, `mat_disable_bloom`,
        // `r_3dsky` and the rest, handed to the device by the settings' own table, as at the hand-over.
        else if (_settingsOwner.ApplyLive(set.Name))
        {
            // The one of them that can cost the device its world (`Device3D.PicMip`), which is then read again as a lost device's is (B1262).
            if (set.Name.Equals(Scene.ViewerSettings.PicMipCommand, StringComparison.OrdinalIgnoreCase) && _device is Scene.IViewerDevice { HasWorld: false })
            {
                ProjectMap();
            }

            _renderLog.LogInformation("{Message}", $"{set.Name} {set.Value}");
            _window.Redraw();
        }
    }

    // The one route `mat_phong` and `mat_bumpmap` take from the menu, a key, the console or an exec'd cfg: logged, handed
    // to the device and the models by the presenter (TF2's reload on a change, B720), and repainted.
    private void ApplyMaterialSwitch(string cvar, bool on)
    {
        _renderLog.LogInformation("{Message}", $"{cvar} {(on ? 1 : 0)}");
        _presenter.ApplyMaterialSwitches();
        _window.Redraw();
    }

    /// <summary>The `mat_bumpmap` and `mat_phong` the scene's models were last loaded under (B720).</summary>
    internal Scene.MaterialSwitches MaterialSwitches => _presenter.MaterialSwitches;

    /// <summary>Turns one of Valve's per-surface debug views on or off.</summary>
    /// <param name="apply">Which flag the menu item sets, supplied by the item itself.</param>
    /// <param name="on">Whether to turn it on.</param>
    /// <remarks>
    /// **The flag arrives as a function rather than a name** (B210). It used to be a name matched by
    /// a `switch` with fewer arms than there were menu items, so one view was unreachable and its
    /// shortcut toggled a different one.
    /// </remarks>
    public void SetDebugMode(Func<DebugModes, bool, DebugModes> apply, bool on)
    {
        ArgumentNullException.ThrowIfNull(apply);

        _debug = apply(_debug, on);

        _renderLog.LogInformation("{Message}", $"debug views: {_debug}");

        if (_device is { } device)
        {
            device.Debug = _debug;
        }

        // **Ask for a repaint.** The viewport draws on demand rather than continuously, so updating
        // a shader constant is not enough on its own — the change reaches the GPU and then waits for
        // an unrelated event to show it. That is what made these appear only when the camera moved.
        _window.Redraw();
    }

    /// <summary>Logs a render switch, tells the device, and asks for a repaint.</summary>
    /// <param name="cvar">Valve's name for the switch, for the log.</param>
    /// <param name="on">The new state.</param>
    /// <param name="apply">How the device is told.</param>
    /// <remarks>
    /// **Four handlers were this same three-line body** — wireframe, draw-world, draw-entities and
    /// specular — each written out separately with its own `if (_device is { } …)`. They are one
    /// method because the fourth copy is where a difference starts hiding: B210 was exactly that,
    /// a list of near-identical cases where one did something else.
    ///
    /// **A repaint rather than a rebuild.** Every switch here is a shader constant, so the geometry
    /// on the device is still correct and only the picture is stale.
    /// </remarks>
    private void SetRenderToggle(string cvar, bool on, Action<IRenderDevice, bool> apply)
    {
        _renderLog.LogInformation("{Message}", $"{cvar} {(on ? 1 : 0)}");

        if (_device is { } device)
        {
            apply(device, on);
        }

        _window.Redraw();
    }

    /// <summary>Changes the HUD and remembers the choice, hot-swapped with no restart.</summary>
    /// <param name="hud">A folder or `.vpk` under <see cref="ProgramCustomFolder"/>, or null for TF2's stock HUD.</param>
    /// <remarks>
    /// **The rebuild is not done here.** The presenter already compares the stored choice against what it last built
    /// and remakes its archives when they differ, so setting it is the whole swap; the next frame's HUD reads through
    /// the new archives. `--hud` sets it at launch and the remembered choice from settings is the fallback (D193).
    /// </remarks>
    public void SetChosenHud(string? hud)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (_presenter.SetChosenHud(hud) is { } said)
        {
            _window.Status = said;
        }
    }
}
