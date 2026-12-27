using System;
using System.Collections.Generic;
using System.Globalization;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Render;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>One choice of a menu that offers several: a texture quality, a HUD.</summary>
/// <param name="Key">What the window hands back when it is picked; null is the stock HUD.</param>
/// <param name="Label">The item's text.</param>
/// <param name="Chosen">Whether it is the one in force.</param>
public readonly record struct MenuChoice(string? Key, string Label, bool Chosen);

/// <summary>What the menu's items open showing, from the settings: plain values, so a menu needs no settings type.</summary>
/// <param name="FullScreenExclusive">Whether full screen is the exclusive mode; borderless otherwise.</param>
/// <param name="TextureQualities">The texture quality levels, in menu order.</param>
/// <param name="ShowFrameRate">Whether `cl_showfps` is on.</param>
/// <param name="ShowPosition">Whether `cl_showpos` is on.</param>
/// <param name="Phong">Whether `mat_phong` is on.</param>
/// <param name="Huds">The HUDs the picker offers; empty for no picker.</param>
/// <param name="Volumes">The `volume` levels, in menu order; the nearest is chosen.</param>
/// <param name="MuteLoseFocus">Whether `snd_mute_losefocus` is on.</param>
/// <param name="DarkWindow">Whether the window is dark, from its next start on.</param>
/// <param name="OldGameFolder">Whether an old TF2's folder is in use, from the next start on.</param>
public sealed record MenuState(
    bool FullScreenExclusive,
    IReadOnlyList<MenuChoice> TextureQualities,
    bool ShowFrameRate,
    bool ShowPosition,
    bool Phong,
    IReadOnlyList<MenuChoice> Huds,
    IReadOnlyList<MenuChoice> Volumes,
    bool MuteLoseFocus,
    bool DarkWindow,
    bool OldGameFolder);

/// <summary>What choosing a game folder came to.</summary>
/// <param name="Accepted">Whether the folder is a TF2 `tf` folder and is now the setting.</param>
/// <param name="Status">The words for the status line.</param>
public readonly record struct GameFolderChoice(bool Accepted, string Status);

/// <summary>
/// Owns the viewer's settings: reading them, changing one, saving it and saying so (D214) [no engine counterpart: a
/// ConVar there is global state any code reads; here one record is replaced whole and one owner replaces it].
/// </summary>
/// <remarks>
/// **Moved out of the window, which held the record and rewrote it in eight handlers.** The window, its menu, its
/// folder dialog and its device setup now talk to this in plain values — a bool, an int, a string, a key a menu item
/// carries — and name no settings type. Other presenters read <see cref="Current"/>.
/// </remarks>
public sealed class SettingsPresenter
{
    private readonly ILogger _log;
    private readonly ILogger _renderLog;

    /// <summary>Preferences remembered between runs.</summary>
    private ViewerSettings _settings;

    /// <summary>What the settings file holds: the record as read, with only the watcher's menu choices since (D215).</summary>
    private ViewerSettings _saved;

    /// <summary>Where a changed setting is saved; null is the settings file, wherever `TF2VIEW_SETTINGS` puts it.</summary>
    private readonly string? _path;

    /// <summary>Reads the settings file. Nothing is applied until something asks.</summary>
    /// <param name="loggers">The viewer's loggers, by area.</param>
    public SettingsPresenter(ILoggerFactory loggers)
        : this(loggers, ViewerSettings.Load())
    {
    }

    /// <summary>Starts from these settings and reads no file: for a test, which must not depend on the machine's.</summary>
    /// <param name="loggers">The viewer's loggers, by area.</param>
    /// <param name="settings">The settings to start from.</param>
    /// <param name="path">Where a changed setting is saved; null is the settings file.</param>
    public SettingsPresenter(ILoggerFactory loggers, ViewerSettings settings, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        _settings = settings;
        _saved = settings;
        _path = path;
        ArgumentNullException.ThrowIfNull(loggers);

        _log = loggers.CreateLogger("viewer");
        _renderLog = loggers.CreateLogger("render");
    }

    /// <summary>Shown when a chosen folder is not a TF2 `tf` folder; the folder and the reason follow it.</summary>
    public const string NotAGameFolder = "Not a TF2 folder:";

    /// <summary>Shown when the display refuses the exclusive mode: the settings' own words, for a window that names no settings type.</summary>
    public const string ExclusiveFullScreenRefused = ViewerSettings.ExclusiveFullScreenRefused;

    /// <summary>Shown when a TF2 folder is chosen; the folder follows it.</summary>
    public const string GameFolderSet = "TF2 folder set to ";

    /// <summary>The settings as they are now, for the presenters that read them. Not for a window.</summary>
    public ViewerSettings Current => _settings;

    /// <summary>Reads the command line over the settings: a `+cvar value` applies to this run and is not saved.</summary>
    /// <param name="arguments">The command line.</param>
    /// <returns>What was asked for.</returns>
    public LaunchOptions ReadLaunch(IReadOnlyList<string> arguments)
    {
        LaunchOptions launch = LaunchOptionsReader.Read(arguments, _settings, _log);

        _settings = launch.Settings;

        // Detection reads the live cl_game_folder, so `+cl_game_folder` beats the cfg as in Source (D210).
        SteamInstall.ConfiguredFolder = () => _settings.GameFolder;

        return launch;
    }

    /// <summary>What the log accepts: `developer` as a level.</summary>
    public LogLevel Verbosity => _settings.Verbosity;

    /// <summary>`developer`.</summary>
    public int Developer => _settings.Developer;

    /// <summary>`cl_screenshot_folder`, or null for the default.</summary>
    public string? ScreenshotFolder => _settings.ScreenshotFolder;

    /// <summary>Whether full screen is the exclusive mode (`mat_fullscreen_mode 1`).</summary>
    public bool FullScreenExclusive => _settings.FullScreenMode == FullScreenMode.Exclusive;

    /// <summary>The texture quality in force, by name: `Full`, `High`, `Medium`, `Low`.</summary>
    public string TextureQuality => _settings.TextureQuality.ToString();

    /// <summary>`fps_max`; zero is no limit.</summary>
    public int FrameRateLimit => _settings.FrameRateLimit;

    /// <summary>`engine_no_focus_sleep`, in milliseconds.</summary>
    public int NoFocusSleep => _settings.NoFocusSleep;

    /// <summary>`cl_game_folder`, or null when none is set.</summary>
    public string? GameFolder => _settings.GameFolder;

    /// <summary>`cl_old_game_folder`, or null when none is set (D303).</summary>
    public string? OldGameFolder => _settings.OldGameFolder;

    /// <summary>The watcher's own value for a ConVar this viewer keeps no setting for, or null where unset.</summary>
    /// <param name="name">The ConVar's name.</param>
    public string? ConVar(string name) => _settings.ConVars.TryGetValue(name, out string? value) ? value : null;

    /// <summary>What the menu's items open showing.</summary>
    /// <param name="customRoot">The program's own `custom` folder, whose HUDs the picker lists (D193), or null.</param>
    public MenuState Menu(string? customRoot)
    {
        List<MenuChoice> qualities = [];

        foreach (TextureQuality quality in new[]
        {
            Scene.TextureQuality.Full, Scene.TextureQuality.High, Scene.TextureQuality.Medium, Scene.TextureQuality.Low,
        })
        {
            int pixels = (int)quality;

            qualities.Add(new MenuChoice(
                quality.ToString(),
                pixels == 0
                    ? "&Full"
                    : string.Create(CultureInfo.InvariantCulture, $"{quality} ({pixels} px)"),
                _settings.TextureQuality == quality));
        }

        List<MenuChoice> huds = [];

        foreach (HudOption option in HudCatalog.Options(customRoot))
        {
            huds.Add(new MenuChoice(
                option.Path, option.Name, string.Equals(_settings.ChosenHud, option.Path, StringComparison.Ordinal)));
        }

        // NaN is no level; cast after rounding it would saturate to 0 and check "0%".
        int? nearest = float.IsNaN(_settings.Volume)
            ? null
            : (int)MathF.Round(_settings.Volume * 10f, MidpointRounding.AwayFromZero) * 10;
        List<MenuChoice> volumes = [];

        foreach (int percent in VolumeSteps)
        {
            string key = percent.ToString(CultureInfo.InvariantCulture);
            volumes.Add(new MenuChoice(key, key + "%", percent == nearest));
        }

        return new MenuState(
            FullScreenExclusive,
            qualities,
            _settings.ShowFrameRate != 0,
            _settings.ShowPosition != 0,
            _settings.Phong,
            huds,
            volumes,
            _settings.MuteLoseFocus,
            DarkWindow,
            OldGameFolder is not null);
    }

    /// <summary>The skies the menu offers: the map's own, then each the install has (D307).</summary>
    /// <param name="installed">The install's, by name (`SkySwitch.Installed`).</param>
    /// <returns>The choices; one in force that the install lacks is still among them, so the check mark is somewhere.</returns>
    public IReadOnlyList<MenuChoice> Skies(IReadOnlyList<string> installed)
    {
        ArgumentNullException.ThrowIfNull(installed);

        string? chosen = _settings.Skybox;
        List<MenuChoice> skies = [new MenuChoice(null, "The map's own", chosen is null)];
        bool found = chosen is null;

        foreach (string sky in installed)
        {
            bool here = string.Equals(sky, chosen, StringComparison.OrdinalIgnoreCase);

            found |= here;
            skies.Add(new MenuChoice(sky, sky, here));
        }

        if (!found)
        {
            skies.Add(new MenuChoice(chosen, chosen!, Chosen: true));
        }

        return skies;
    }

    /// <summary>Chooses the sky drawn on every map, and remembers it; the next frame drawn has it.</summary>
    /// <param name="sky">Its name, or null for the map's own.</param>
    /// <returns>What to say on the status line, or null for nothing.</returns>
    public string? SetSkybox(string? sky) => Remember(s => s with { Skybox = sky });

    /// <summary>Whether the window is dark.</summary>
    public bool DarkWindow => _settings.DarkWindow;

    /// <summary>How wide the list of demos is.</summary>
    public int PlaylistWidth => _settings.PlaylistWidth;

    /// <summary>Chooses a dark or a light window, and remembers it.</summary>
    /// <param name="dark">Dark; light otherwise.</param>
    /// <returns>What to say on the status line.</returns>
    /// <remarks>WinForms colors a control as it is made, so the window that is up keeps its own.</remarks>
    public string SetDarkWindow(bool dark)
    {
        string color = dark ? "dark" : "light";

        return Remember(s => s with { DarkWindow = dark }) ?? $"The window is {color} from the next start of the viewer.";
    }

    /// <summary>Remembers how wide the list of demos was made.</summary>
    /// <param name="width">In pixels.</param>
    /// <returns>What to say on the status line, or null for nothing.</returns>
    public string? SetPlaylistWidth(int width) =>
        Remember(s => s with { PlaylistWidth = Math.Clamp(width, ViewerSettings.NarrowestPlaylist, ViewerSettings.WidestPlaylist) });

    /// <summary>Chooses how full screen is entered, and remembers it.</summary>
    /// <param name="exclusive">The exclusive mode; borderless otherwise.</param>
    /// <param name="switchDevice">
    /// Switches the device now, answering whether it could — given only while the window is already full screen, so the
    /// choice can be judged by making it rather than by restarting.
    /// </param>
    /// <returns>What to say on the status line, or null for nothing.</returns>
    public string? SetFullScreenExclusive(bool exclusive, Func<bool, bool>? switchDevice)
    {
        string? failure = Choose(s => s with { FullScreenMode = exclusive ? FullScreenMode.Exclusive : FullScreenMode.Borderless });

        string? status = null;

        if (switchDevice is not null)
        {
            bool wanted = exclusive;

            if (!switchDevice(wanted) && wanted)
            {
                status = ViewerSettings.ExclusiveFullScreenRefused;
            }
        }

        if (failure is not null)
        {
            // Reported rather than swallowed: a preference that silently does not stick is worse
            // than one that says so.
            status = ViewerSettings.SavedForThisSessionOnly(failure);
        }

        return status;
    }

    /// <summary>Chooses how much texture detail to load, and remembers it.</summary>
    /// <param name="key">The level's name, as <see cref="Menu"/> gave it.</param>
    /// <returns>What to say on the status line.</returns>
    /// <remarks>
    /// The map is not reloaded here. Textures are decoded when a map is opened, so the change
    /// applies to the next one — which is honest about what it costs rather than pretending a
    /// setting is free.
    /// </remarks>
    public string SetTextureQuality(string key)
    {
        TextureQuality quality = Enum.Parse<TextureQuality>(key);

        string? failure = Choose(s => s with { TextureQuality = quality });

        return failure is null
            ? "Texture quality: " + quality + ". Applies to the next map opened."
            : ViewerSettings.SavedForThisSessionOnly(failure);
    }

    /// <summary>Shows or hides Valve's frame rate meter.</summary>
    /// <param name="on">Whether to draw it.</param>
    /// <remarks>
    /// **Two, not one**, because `cl_showfps 2` is the form that names the worst and best frame as
    /// well as the average, and the smoothed single number is the one this project has repeatedly
    /// found hides a stall.
    /// </remarks>
    public void SetFrameRateMeter(bool on)
    {
        _settings = _settings with { ShowFrameRate = on ? 2 : 0 };

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _renderLog.LogInformation(
            "{Message}",
            string.Create(CultureInfo.InvariantCulture, $"cl_showfps {_settings.ShowFrameRate}"));
    }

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
        _settings = _settings with { ShowPosition = on ? PositionReadout.View : 0 };

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _renderLog.LogInformation(
            "{Message}",
            string.Create(CultureInfo.InvariantCulture, $"cl_showpos {_settings.ShowPosition}"));
    }

    /// <summary>The gain over the whole mix: `volume`, or silence while unfocused under `snd_mute_losefocus`.</summary>
    /// <param name="focused">Whether the window has focus.</param>
    /// <remarks>
    /// **The unfocused mute, read from engine.dll** (2026-10-15): FUN_180040cc0, per channel, zeroes every gain when
    /// `snd_mute_losefocus` is nonzero, `IsActiveApp()` is false, and the channel's bit 0x40 at +0x13d is clear. Both
    /// sound-start paths clear that bit (18002e59b in FUN_18002dd10, 18002f04d in FUN_18002e990) and no instruction in
    /// engine.dll sets it, so no channel is exempt and one gain over the whole mix is the same result.
    ///
    /// `volume nan` is stored as NaN, as the engine stores it (`ConVar::ClampValue`'s two comparisons are both false for
    /// NaN, convar.cpp). What the closed mixer then does with it is not read; a NaN gain is silence here.
    /// </remarks>
    public float MasterGain(bool focused) =>
        (_settings.MuteLoseFocus && !focused) || float.IsNaN(_settings.Volume) ? 0f : _settings.Volume;

    /// <summary>`voice_scale`, which <c>CAutoGain</c> applies to demo voice; NaN is silence, as for `volume`.</summary>
    public float VoiceScale => float.IsNaN(_settings.VoiceScale) ? 0f : _settings.VoiceScale;

    /// <summary>`voice_enable`: off, demo voice is not played.</summary>
    public bool VoiceEnable => _settings.VoiceEnable;

    /// <summary>`snd_musicvolume` as stored, NaN included; <c>SoundGain.Music</c> decides what it does to a sound (B545).</summary>
    public float MusicVolume => _settings.MusicVolume;

    /// <summary>Whether sound plays as headphones: `snd_surround_speakers` 0 or below (B724).</summary>
    public bool Headphones => Tf2DemoSalvage.Audio.SpeakerPan.IsHeadphones(_settings.SurroundSpeakers);

    /// <summary>`voice_steal`, which busy channel a sound takes when the 64 are full (B730).</summary>
    public int VoiceSteal => _settings.VoiceSteal;

    /// <summary>`snd_delay_sound_shift`, added to a server-timed sound's delay (B732).</summary>
    public float DelaySoundShift => _settings.DelaySoundShift;

    /// <summary>The speech ducker's five ConVars as stored, read every frame as `S_Update` reads them (B719).</summary>
    public Audio.SpeechDucking SpeechDucking => new(
        _settings.DuckingOff, _settings.DuckToVolume, _settings.DuckerAttackTime, _settings.DuckerReleaseTime, _settings.DuckerThreshold);

    /// <summary>`snd_disable_mixer_duck`: no mix group ducks another (B1019).</summary>
    public bool DisableMixerDuck => _settings.DisableMixerDuck;

    /// <summary>`snd_mixahead` and `snd_mix_async` (D304).</summary>
    public SoundPainting SoundPainting => new(_settings.MixAhead, _settings.MixAsync);

    /// <summary>The room effect's ConVars (B1020).</summary>
    public RoomSettings RoomEffect => new(
        _settings.RoomEffectOff, _settings.RoomEffectSlowCpu, _settings.RoomEffectStereo, _settings.RoomEffectVolume,
        _settings.RoomEffectRoom, _settings.RoomEffectWater, _settings.RoomEffectSpatial, _settings.RoomEffectPlayer);

    /// <summary>The Volume menu's levels, a tenth apart as TF2's Audio slider is read.</summary>
    private static readonly int[] VolumeSteps = [0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100];

    /// <summary>Sets `volume` from the menu, and remembers it — `volume` is `archive`, so TF2 keeps it too.</summary>
    /// <param name="key">The level's key, as <see cref="Menu"/> gave it: the percentage.</param>
    /// <returns>What to say on the status line, or null for nothing.</returns>
    public string? SetVolume(string key) =>
        Remember(s => s.Set(ViewerSettings.VolumeCommand, (int.Parse(key, CultureInfo.InvariantCulture) / 100f).ToString(CultureInfo.InvariantCulture)));

    /// <summary>Sets `snd_mute_losefocus` from the menu, and remembers it.</summary>
    /// <param name="on">Whether to go silent while another window has focus.</param>
    /// <returns>What to say on the status line, or null for nothing.</returns>
    public string? SetMuteLoseFocus(bool on) => Remember(s => s with { MuteLoseFocus = on });

    private string? Remember(Func<ViewerSettings, ViewerSettings> choice) =>
        Choose(choice) is { } failure ? ViewerSettings.SavedForThisSessionOnly(failure) : null;

    /// <summary>Applies a choice the watcher made to this run AND to what is saved, and saves; returns the failure or null.</summary>
    /// <remarks>
    /// **The file gets the saved record with the choice, never the run's record.** The run's carries `+name value` from
    /// the launch line and every set a bound key made, which apply to this run only (D215); saving the run's record
    /// persisted the suite's `+volume 0` the first time any menu item saved.
    /// </remarks>
    private string? Choose(Func<ViewerSettings, ViewerSettings> choice)
    {
        _settings = choice(_settings);
        _saved = choice(_saved);

        return _saved.Save(_path);
    }

    /// <summary>Applies a ConVar a command set at run time, by the launch option's route; saves nothing (D215).</summary>
    /// <param name="name">The ConVar's name.</param>
    /// <param name="value">Its value, as the command wrote it.</param>
    public void SetConVar(string name, string value)
    {
        _settings = _settings.Set(name, value);

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _log.LogInformation("{Message}", $"{name} {value} (set at run time)");
    }

    /// <summary>Makes these settings the console's ConVar values: it reads them, and a key's set lands in them (D215).</summary>
    /// <param name="console">The console; attach before the watcher's configs load, so `autoexec.cfg` reaches the settings
    /// while TF2's saved configs keep their own lines below them (B816, D264).</param>
    public void Attach(ConfigConsole console)
    {
        ArgumentNullException.ThrowIfNull(console);
        console.ReadSettingsFrom(name => _settings.ConVarText(name));
        console.ConVarSet += (_, set) => SetConVar(set.Name, set.Value);

        // TF2 prints its refusal for every cheat ConVar it turns away (B718).
        console.CheatRefused += (_, refused) => _log.LogInformation(
            "{Message}", $"Can't use cheat cvar {refused.Name} in multiplayer, unless the server has sv_cheats set to 1.");
    }

    /// <summary>Remembers the HUD the picker chose.</summary>
    /// <param name="hud">The HUD's folder or archive, or null for TF2's stock one.</param>
    /// <returns>What to say on the status line, or null for nothing.</returns>
    public string? SetChosenHud(string? hud)
    {
        return Remember(s => s with { ChosenHud = hud });
    }

    /// <summary>Whether a missing install is worth a dialog: not when one was found, declined before, or nobody is there.</summary>
    /// <param name="found">The install that was found, or null.</param>
    /// <param name="headless">Whether this run is a capture or a measurement.</param>
    public bool ShouldAskForGameFolder(string? found, bool headless) => _settings.ShouldAskForGameFolder(found, headless);

    /// <summary>The startup dialog was cancelled: do not ask again.</summary>
    /// <returns>What to say on the status line.</returns>
    public string DeclineGameFolder()
    {
        return Choose(s => s with { AskForGameFolder = false }) is { } declineFailure
            ? ViewerSettings.SavedForThisSessionOnly(declineFailure)
            : "No TF2 folder chosen. File > TF2 folder sets it any time.";
    }

    /// <summary>A folder was picked in the dialog: accept it if it is a TF2 `tf` folder, remember it, and say what happened.</summary>
    /// <param name="selected">The folder picked.</param>
    /// <param name="installOpen">Whether an install is already open, so the change waits for the next start.</param>
    /// <returns>Whether it was accepted, and the status line's words. Both outcomes are logged here.</returns>
    public GameFolderChoice ChooseGameFolder(string selected, bool installOpen)
    {
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (SteamInstall.AsGameFolder(selected) is not { } game)
        {
            string refused = $"{NotAGameFolder} {selected} holds no {SteamInstall.Recogniser}. "
                + "Choose the tf folder inside Team Fortress 2.";
            _log.LogWarning("{Message}", refused);

            return new GameFolderChoice(false, refused);
        }

        string? failure = Choose(s => s with { GameFolder = game });

        string outcome = !installOpen
            ? $"{GameFolderSet}{game}."
            : $"{GameFolderSet}{game}. It takes effect the next time the viewer starts.";

        if (failure is not null)
        {
            outcome = $"TF2 folder could not be saved: {failure}";
        }

        _log.LogInformation("{Message}", outcome);

        return new GameFolderChoice(true, outcome);
    }

    /// <summary>An old TF2's folder was picked, or the one in use is turned off (D303).</summary>
    /// <param name="selected">The folder picked, or null for none.</param>
    /// <param name="installOpen">Whether an install is already open, so the change waits for the next start.</param>
    /// <returns>What to say on the status line, which is logged too.</returns>
    public string SetOldGameFolder(string? selected, bool installOpen)
    {
        string? old = selected is null ? null : SteamInstall.AsOldGameFolder(selected);

        if (selected is not null && old is null)
        {
            string refused = $"Not an old TF2 folder: {selected} holds no models folder and no _dir.vpk file.";
            _log.LogWarning("{Message}", refused);

            return refused;
        }

        string outcome = Remember(s => s with { OldGameFolder = old }) ??
            (old is null ? "No old TF2 folder is used" : $"Models today's TF2 lacks come from {old}") +
            (installOpen ? " from the next start of the viewer." : ".");
        _log.LogInformation("{Message}", outcome);

        return outcome;
    }

    /// <summary>Whether `mat_specular` is on.</summary>
    public bool Specular => _settings.Specular;

    /// <summary>`mat_fullbright`: 0, 1 or 2.</summary>
    public int Fullbright => _settings.Fullbright;

    /// <summary>The log's line about the frame rate limit and vertical sync, said once the device exists.</summary>
    public string FrameRateLine =>
        $"frame rate limit {(_settings.FrameRateLimit > 0 ? _settings.FrameRateLimit + " a second" : "none")}, " +
        $"vertical sync {(_settings.VerticalSync ? "on" : "off")}";

    /// <summary>`mat_bumpmap` and `mat_phong` as the settings hold them, whoever set them last (B720).</summary>
    public Scene.MaterialSwitches MaterialSwitches => new(_settings.BumpMap, _settings.Phong);

    /// <summary>`r_glint_alwaysdraw` and `r_glint_procedural` as the settings hold them, whoever set them last (B725).</summary>
    public Scene.GlintSwitches EyeGlint => _settings.EyeGlint;

    /// <summary>Hands a new device every setting it takes, in the order the window did.</summary>
    /// <param name="device">The device, just created.</param>
    /// <param name="specularOff">Unticks the menu's Reflections item, which is what switches `mat_specular` off.</param>
    /// <param name="setFullbright">Sets `mat_fullbright` through the menu's own method, so the check marks follow.</param>
    internal void ApplyOver(IViewerDevice device, Action specularOff, Action<int> setFullbright)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(specularOff);
        ArgumentNullException.ThrowIfNull(setFullbright);

        device.VerticalSync = _settings.VerticalSync;

        // `mat_queue_mode` (B581, D228): which thread draws. -1 (TF2's default, D229) unless the config or `+mat_queue_mode` says otherwise.
        device.QueueMode = _settings.MaterialQueueMode;

        // **`mat_phong` from the config, applied where `mat_vsync` is and for the same reason.**
        // `SetRenderToggle` no-ops while there is no device, so a config read before this point
        // reaches nothing — and `Device3D._phong` defaults to ON, so `mat_phong 0` would be
        // silently dropped rather than visibly failing. That is the null-object shape recorded
        // in `docs/memory/logs-are-the-debugger.md#a-null-object-default-hides-a-missed-wiring`.
        device.Phong = _settings.Phong;

        // Each of these is a ConVar the engine reads where it uses it, handed through the one table a set mid-demo also
        // takes (`ApplyLive`, B790), in the window's order. `cl_drawmonitors` (B511); the golden comparison's switches
        // (B161); `r_lightmap_bicubic` (B679: the owner's TF2 config sets 1, Valve's default is 0).
        Hand(device, ViewerSettings.DrawMonitorsCommand);
        Hand(device, ViewerSettings.DisableBloomCommand);
        Hand(device, ViewerSettings.BicubicLightmapCommand);

        // `r_glint_alwaysdraw` and `r_glint_procedural` from the config (B725): both user-settable in TF2.
        device.EyeGlint = _settings.EyeGlint;

        // `mat_bumpmap` from the config (B720): TF2's own `low.cfg` sets 0.
        device.BumpMap = _settings.BumpMap;
        Hand(device, ViewerSettings.ForceToneMapScaleCommand);
        Hand(device, ViewerSettings.ShaderSrgbCommand);
        Hand(device, ViewerSettings.DrawHudCommand);

        // **`mat_specular` and `mat_fullbright` from the config or the command line** (B521). Both were menu items
        // only: a `+mat_specular 0` was logged as set by the launch options and reached nothing, so a picture taken
        // to switch reflections off was byte-identical to its control. Through the menu's own item and method, so
        // the check marks follow: unchecking Reflections is what calls `SetSpecular`.
        if (!_settings.Specular)
        {
            specularOff();
        }

        if (_settings.Fullbright != 0)
        {
            setFullbright(_settings.Fullbright);
        }

        // `r_3dsky`: a config's 0 is otherwise dropped under the device's Valve default (see the table). `cl_detaildist` and `cl_detailfade` too, for a
        // device made while a demo is open; a level start sets them over (`LevelInit`).
        Hand(device, ViewerSettings.ThreeDimensionalSkyCommand);
        Hand(device, ViewerSettings.DetailDistanceCommand);
        Hand(device, ViewerSettings.DetailFadeCommand);

        // Held once it has every setting, so a hand-over that throws part-way leaves no device for a later set.
        _handed = device;
    }

    /// <summary>Hands the device one ConVar of <see cref="LiveDeviceConVars"/>, by name.</summary>
    private void Hand(IViewerDevice device, string name) =>
        Array.Find(LiveDeviceConVars, live => live.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Apply(device, _settings);

    /// <summary>
    /// The ConVars the engine reads where it uses them, each with how it reaches the device — so the hand-over and a set
    /// mid-demo (<see cref="ApplyLive"/>) take one route (B790).
    /// </summary>
    /// <remarks>
    /// **Each is handed over at creation for the reason `mat_phong` is**: the device defaults it to Valve's value, so a
    /// config's `r_3dsky 0` would be silently dropped — the
    /// null-object shape in `docs/memory/logs-are-the-debugger.md#a-null-object-default-hides-a-missed-wiring`. **And each
    /// is the switch when set later**, because the engine reads it at its use: `r_lightmap_bicubic` in the shader's dynamic
    /// combo (`lightmappedgeneric_dx9_helper.cpp:932`), `mat_disable_bloom` and `mat_force_tonemap_scale` in the
    /// post-process pass (`viewpostprocess.cpp:1435`, `:1136`), `cl_drawmonitors` and `r_3dsky` in the view
    /// (`viewrender.cpp:2075`, `:4845-4849`), `cl_drawhud` each frame (`clientmode_shared.cpp:620-622`), `cl_detaildist` and
    /// `cl_detailfade` in the detail props' frame (`detailobjectsystem.cpp:2057-2060`, `:2821-2822`; each level
    /// start sets both, <see cref="LevelInit"/>). `r_shader_srgb`'s read point (`shaderapidx9.dll`) is not read; it is taken as read at use like the
    /// rest (interpolated). Not here: `mat_vsync` and `mat_queue_mode`, which a device takes at its creation (their read
    /// points are in the closed material system, not read).
    /// </remarks>
    private static readonly (string Name, Action<IViewerDevice, ViewerSettings> Apply)[] LiveDeviceConVars =
    [
        (ViewerSettings.DrawMonitorsCommand, static (device, settings) => device.DrawMonitors = settings.DrawMonitors),
        (ViewerSettings.DisableBloomCommand, static (device, settings) => device.DisableBloom = settings.DisableBloom),
        (ViewerSettings.BicubicLightmapCommand, static (device, settings) => device.BicubicLightmap = settings.BicubicLightmap),
        (ViewerSettings.ForceToneMapScaleCommand, static (device, settings) => device.ForceToneMapScale = settings.ForceToneMapScale),
        (ViewerSettings.ShaderSrgbCommand, static (device, settings) => device.ShaderSrgb = settings.ShaderSrgb),
        (ViewerSettings.DrawHudCommand, static (device, settings) => device.DrawHud = settings.DrawHud),
        (ViewerSettings.ThreeDimensionalSkyCommand, static (device, settings) => device.Draw3dSky = settings.ThreeDimensionalSky),
        (ViewerSettings.DetailDistanceCommand, static (device, settings) => device.DetailDistance = settings.DetailDistance),
        (ViewerSettings.DetailFadeCommand, static (device, settings) => device.DetailFadeWidth = settings.DetailFade),
    ];

    /// <summary>The device <see cref="ApplyOver"/> last configured, or null before one exists or after it is let go.</summary>
    private IViewerDevice? _handed;

    /// <summary>Hands the device the value a ConVar the engine reads at its use was just set to (B790).</summary>
    /// <param name="name">The ConVar's name.</param>
    /// <returns>Whether it is one of those ConVars; the device, when there is one, now has its value.</returns>
    internal bool ApplyLive(string name)
    {
        if (!Array.Exists(LiveDeviceConVars, live => live.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (_handed is { } device)
        {
            Hand(device, name);
        }

        return true;
    }

    /// <summary>`CDetailObjectSystem::LevelInitPostEntity`: every level starts at Valve's `cl_detaildist` and `cl_detailfade`, or a map's smaller ones (B800).</summary>
    /// <param name="entities">The level's entities, for its `env_detail_controller`.</param>
    /// <remarks>
    /// The engine sets the two ConVars themselves to the pair its `Init` captured (`detailobjectsystem.cpp:370-371`, `:1524-1534`), and it captured them **before any config
    /// ran**: `Host_Init` starts the client DLL and only then queues `exec valve.rc` (`engine.dll` `0x1801a5cf5`, `0x1801a5e4a`). So a config's `cl_detaildist`, `ultra.cfg`'s
    /// 8592 or `low.cfg`'s 0, counts for no level; one typed, bound or executed while a demo is open counts until the next, above a map's own cap too. As with
    /// every set at run time, nothing is saved.
    /// </remarks>
    internal void LevelInit(IReadOnlyList<Content.Bsp.BspEntity> entities)
    {
        (float distance, float fade) = DetailFade.ForLevel(
            ViewerSettings.DefaultDetailDistance, ViewerSettings.DefaultDetailFade, Content.Bsp.BspEntities.DetailController(entities));

        Start(ViewerSettings.DetailDistanceCommand, distance);
        Start(ViewerSettings.DetailFadeCommand, fade);

        // Stryker disable once all : a mutated interpolated string cannot bind to its handler (CS1620) and Safe Mode drops the method - B410
        _log.LogInformation("{Message}", $"the level starts with cl_detaildist {distance} and cl_detailfade {fade}");

        void Start(string name, float value)
        {
            _settings = _settings.Set(name, value.ToString(CultureInfo.InvariantCulture));
            ApplyLive(name);
        }
    }

    /// <summary>The device is going away: no later set reaches it.</summary>
    internal void ForgetDevice() => _handed = null;
}
