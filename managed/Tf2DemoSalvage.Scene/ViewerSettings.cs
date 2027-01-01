using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

using Microsoft.Extensions.Logging;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>How the viewer fills the screen.</summary>
public enum FullScreenMode
{
    /// <summary>A borderless window sized to the display.</summary>
    /// <remarks>
    /// What TF2 itself calls borderless, and it covers the taskbar. Alt-tab is instant because
    /// nothing changes about the display, and other windows can still appear over it.
    /// </remarks>
    Borderless = 0,

    /// <summary>The swap chain takes the display.</summary>
    /// <remarks>
    /// A real mode change: presentation skips the desktop compositor, which is the lower-latency
    /// path, at the cost of a slower alt-tab and a display that must be handed back.
    /// </remarks>
    Exclusive = 1,
}

/// <summary>How much texture detail to load.</summary>
/// <remarks>
/// **This picks a mip level out of the game's own chain rather than resampling anything.** Valve
/// generated every size when the texture was made, so asking for the 256-pixel version of a
/// 2048-pixel texture is a smaller read and a smaller upload — not a downscale of something already
/// paid for.
///
/// It is a setting because the right answer depends on the machine and on the view: an overhead
/// shot of a whole map cannot show 2048-pixel detail on anything, while a camera behind a player's
/// eyes can.
/// </remarks>
public enum TextureQuality
{
    /// <summary>Full size, as the game loads it.</summary>
    Full = 0,

    /// <summary>Cap the longest edge at 1024 pixels.</summary>
    High = 1024,

    /// <summary>Cap the longest edge at 512 pixels.</summary>
    Medium = 512,

    /// <summary>Cap the longest edge at 256 pixels.</summary>
    Low = 256,
}

/// <summary>
/// Settings the viewer remembers between runs, in a Source-style <c>.cfg</c>.
/// </summary>
/// <remarks>
/// **The same shape as TF2's own <c>config.cfg</c>**: one command per line, a value after a space,
/// <c>//</c> for comments. That is a deliberate match rather than a flourish — someone who has
/// edited a Source config already knows how to edit this one, and it can be read and diffed
/// without a JSON viewer.
///
/// <code>
///   // TF2 Demo Salvage settings
///   mat_fullscreen_mode 1
///   fps_max 0
///   cl_showfps 2
/// </code>
///
/// Under LocalApplicationData rather than beside the executable: the program may sit in a
/// read-only folder, and settings are per-user in any case.
///
/// **Every failure to read is silent and yields defaults.** A settings file is a convenience;
/// refusing to start because one is missing, corrupt or locked would make a nicety into a
/// dependency. Failures to *write* are reported, because a preference that silently does not stick
/// is worse than one that says it did not.
///
/// **An unknown command is ignored rather than rejected**, which is exactly how Source treats a
/// cvar it does not have: a config written by a later version must not stop an earlier one
/// starting.
/// </remarks>
public sealed record ViewerSettings
{
    /// <summary>Command name for the full-screen mode.</summary>
    /// <remarks>
    /// **Ours, because Valve has none to copy** — `mat_fullscreen` is in neither `engine.dll` nor
    /// `materialsystem.dll`, checked by scanning both. The game changes mode through
    /// `mat_setvideomode &lt;w&gt; &lt;h&gt; &lt;windowed&gt;`, which answers a different question:
    /// this setting picks borderless versus exclusive, and borderless is not a thing the SDK-era
    /// engine offers at all.
    ///
    /// So D79 rule 2 applies rather than rule 1 — invent it in Valve's style, with a subsystem
    /// prefix. `mat_` because video mode is the material system's business in Source.
    /// </remarks>
    public const string FullScreenModeCommand = "mat_fullscreen_mode";

    /// <summary>What to say when DXGI declines exclusive full screen.</summary>
    /// <remarks>
    /// **This sentence was written out TWICE in `MainForm`** (B188, D90) — once where full screen is
    /// entered and once where the mode is changed — which is the repeated literal the standards
    /// forbid outright. Two copies of a sentence are two chances for a reword to reach one of them.
    ///
    /// **It says what happened AND what it did instead**, because exclusive being refused is not a
    /// failure: borderless always works, and a person who reads only "refused" will go looking for
    /// a broken setting.
    /// </remarks>
    public const string ExclusiveFullScreenRefused =
        "Exclusive full screen was refused; using borderless.";

    /// <summary>What to say when a setting could not be written to disk.</summary>
    /// <param name="failure">Why the write failed.</param>
    /// <returns>The line.</returns>
    /// <remarks>
    /// **The setting still applied**, which is the half a bare error would lose: the value is live
    /// for this session and only the saving failed, so "could not save" alone would read as the
    /// change having been rejected.
    /// </remarks>
    public static string SavedForThisSessionOnly(string failure) =>
        "Setting saved for this session only: " + failure;

    /// <summary>Command name for the texture detail.</summary>
    public const string TextureQualityCommand = "texture_quality";

    /// <summary>Command name for the frame rate cap.</summary>
    /// <remarks>
    /// **Valve's name, and this was `frame_rate_limit` until the owner caught it**: *"our fps cap
    /// should be transfered to actual valve vocab, because peoples configs will have that"*. He is
    /// right and D79 already said so — rule 3, *never invent a name for something Valve already
    /// named*. His own `autoexec.cfg` carries `fps_max 0`, which is precisely the paste that has to
    /// work.
    ///
    /// It ships in `engine.dll`, whose help string is *"Frame rate limiter, cannot be set while
    /// connected to a server."*
    ///
    /// **Zero means uncapped in both**, so the semantics needed no adjustment to match.
    /// </remarks>
    public const string FrameRateLimitCommand = "fps_max";

    /// <summary>Command name for the sleep taken while the window has no focus.</summary>
    /// <remarks>
    /// **Valve's own name, and Valve's own default** (B209). `engine_no_focus_sleep` ships at `50`
    /// with `FCVAR_ARCHIVE` — read from `engine.dll`'s registration in
    /// `docs/findings/37-the-engines-demo-vocabulary.md` and confirmed in `tf/cvarlist.log`.
    ///
    /// **It is a duration in milliseconds, not a flag.** Reading it as a boolean is the easy mistake
    /// and it loses the number that matters: 50 ms a frame is about 20 frames a second.
    /// </remarks>
    public const string NoFocusSleepCommand = "engine_no_focus_sleep";

    /// <summary>Milliseconds to sleep per frame while the window has no focus.</summary>
    /// <remarks>
    /// **Valve's shipped 50**, adopted rather than invented. The viewer previously rendered at its
    /// full frame rate while alt-tabbed, which on a laptop is battery spent on a window nobody is
    /// looking at. Zero disables the sleep and restores that behaviour.
    /// </remarks>
    public const int DefaultNoFocusSleep = 50;

    /// <summary>Command name for vertical sync.</summary>
    /// <remarks>Valve's name; ships in `engine.dll` and `materialsystem.dll`.</remarks>
    public const string VerticalSyncCommand = "mat_vsync";

    /// <summary>Command name for how much the viewer says about itself.</summary>
    /// <remarks>
    /// **Valve's name, and it ships** — `engine.dll` and `client.dll` both carry the string, and the
    /// engine's own help text elsewhere speaks of being "in developer mode". So this is D79 rule 1:
    /// the game already named this knob and we use its name.
    ///
    /// **It exists because the log had no second level at all, which made Debug meaningless.** The
    /// sink has always filtered on a settable <c>Minimum</c>, but nothing could change it, so a line
    /// written at Debug could never be read and demoting a noisy line to Debug was deletion wearing
    /// a comment. The owner: *"the sink shouldnt be refusing debug i dont think, idk why we are not
    /// already starting to build a, at least 2 level, logging form"*.
    ///
    /// 0 is the ordinary log, 1 adds the per-frame detail, 2 adds everything.
    /// </remarks>
    public const string DeveloperCommand = "developer";

    /// <summary>Command name for the frame rate meter.</summary>
    /// <remarks>
    /// Valve's name, declared in `src/game/client/vgui_fpspanel.cpp:27` and shipping in retail
    /// `client.dll`. <c>FpsMeter</c> reproduces what it draws.
    /// </remarks>
    public const string ShowFrameRateCommand = "cl_showfps";

    /// <summary>Command name for the position readout.</summary>
    /// <remarks>
    /// Valve's name, declared in `src/game/client/vgui_fpspanel.cpp:28` —
    /// <c>ConVar cl_showpos( "cl_showpos", "0", 0, "Draw current position at top of screen" )</c>.
    /// It is drawn by the same panel as <see cref="ShowFrameRateCommand"/>, which is why
    /// <c>PositionReadout</c> sits beside <c>ToolsPanel</c> rather than anywhere else.
    ///
    /// **Added as an instrument, on the owner's direction**: *"we should display the position of
    /// the camera like cl_showpos in our viewer so we can SS that and you can figure out the
    /// positions everything happens at and where you should be able to see them"* (D123).
    /// </remarks>
    public const string ShowPositionCommand = "cl_showpos";

    /// <summary>Command name for the 3D skybox — Valve's <c>r_3dsky</c>.</summary>
    /// <remarks>
    /// <c>static ConVar r_3dsky( "r_3dsky","1", 0, "Enable the rendering of 3d sky boxes" );</c>
    /// (<c>viewrender.cpp:113</c>). **The flags argument is 0 — no <c>FCVAR_CHEAT</c>**, unlike
    /// <c>r_skybox</c> declared on the very next line, so a player may legitimately turn the 3D sky
    /// off in a real game. That is the owner's requirement stated as Valve's own declaration:
    /// *"tf2 allows you to run skybox on or off, so we will too, video makers need the skybox on"*,
    /// and competitive players — the owner among them — run without it.
    ///
    /// **Config-only, with no key bind, because TF2 gives it none.** Three tiers exist here and
    /// only the last is a default bind (`docs/memory/no-hardcoded-controls-ever.md#not-every-setting-needs-a-bind`);
    /// this one stops at the first, which is what parity asks for.
    /// </remarks>
    public const string ThreeDimensionalSkyCommand = "r_3dsky";

    /// <summary>Command name for how far detail props are drawn.</summary>
    /// <remarks>
    /// **Valve's name and Valve's default** —
    /// <c>ConVar cl_detaildist( "cl_detaildist", "1200", 0, "Distance at which detail props are no
    /// longer visible" );</c>, <c>detailobjectsystem.cpp:52</c>.
    ///
    /// **A setting rather than a constant, because the game's own quality configs move it a long
    /// way** (`docs/memory/a-default-is-not-a-constant.md`). `tf/cfg/low.cfg` sets it to **0**,
    /// which draws no detail props at all, and `tf/cfg/ultra.cfg` sets it to **8592** — seven times
    /// the default. A user pasting either of those in gets what TF2 gives them, which is the whole
    /// of D69.
    ///
    /// **Config-only, with no bind**, because TF2 gives it none — the first of the three tiers in
    /// `docs/memory/no-hardcoded-controls-ever.md#not-every-setting-needs-a-bind`.
    /// </remarks>
    public const string DetailDistanceCommand = "cl_detaildist";

    /// <summary>Command name for how wide the band is that detail props fade across.</summary>
    /// <remarks>
    /// <c>ConVar cl_detailfade( "cl_detailfade", "400", 0, "Distance across which detail props fade
    /// in" );</c>, <c>detailobjectsystem.cpp:53</c>. `low.cfg` sets it to 0 and `ultra.cfg` leaves
    /// it at 400.
    /// </remarks>
    public const string DetailFadeCommand = "cl_detailfade";

    /// <summary>Command name for the screen width, in pixels, at and below which a prop is faded out (B717).</summary>
    /// <remarks>
    /// <c>static ConVar r_screenfademinsize( "r_screenfademinsize", "0" );</c> (`viewrender.cpp:166`), read by
    /// <c>GetScreenFadeDistances</c> (`:1345-1356`) and handed to the model info every view (<c>SetupCurrentView</c>, `:883`):
    /// a static prop's and an entity's view screen fade. 0, the default, turns it off. Config-only, as TF2 gives it no bind.
    /// </remarks>
    public const string ScreenFadeMinSizeCommand = "r_screenfademinsize";

    /// <summary>Command name for the screen width at and above which a prop is opaque (B717).</summary>
    /// <remarks><c>static ConVar r_screenfademaxsize( "r_screenfademaxsize", "0" );</c> (`viewrender.cpp:167`).</remarks>
    public const string ScreenFadeMaxSizeCommand = "r_screenfademaxsize";


    /// <summary>`cl_interp`, default "0.1" (`cdll_bounded_cvars.cpp`).</summary>
    public const string InterpCommand = "cl_interp";

    /// <summary>`cl_interp_ratio`, default "2".</summary>
    public const string InterpRatioCommand = "cl_interp_ratio";

    /// <summary>`cl_updaterate`, default "20" (engine.dll, read from its registration).</summary>
    public const string UpdateRateCommand = "cl_updaterate";

    /// <summary>`cl_interp_all`, default "0" (`c_baseentity.cpp:62-77`): keeps every listed entity interpolating (B876).</summary>
    public const string InterpAllCommand = "cl_interp_all";

    /// <summary>Command name for where screenshots are written.</summary>
    /// <remarks>
    /// **A setting rather than an environment variable, on the owner's direction**: "env vars are a
    /// pita because of the shell reboot, it should probably be a runtime/ startup setting". A
    /// variable has to be set in the shell that launches the viewer, so it is lost every time the
    /// terminal restarts and silently absent whenever the viewer is started any other way — by
    /// double-clicking a demo, which is the ordinary route.
    ///
    /// **Valve has no cvar for this to copy**, so the name is ours; TF2 writes to a fixed
    /// `tf/screenshots`. The reason it is settable at all is that the owner's C: drive is nearly
    /// full and captures once occupied 203 MB of it.
    ///
    /// Empty means beside the log, which is where captures went before this existed.
    ///
    /// **Prefixed `cl_` under D79 rule 2**, which asks for Valve's style where Valve has no name:
    /// lower case, subsystem prefix, underscores. It was bare `screenshot_folder`, which is the
    /// same miss as `frame_rate_limit` in a milder form — a name that looks like a cvar without
    /// belonging to any subsystem.
    /// </remarks>
    public const string ScreenshotFolderCommand = "cl_screenshot_folder";

    /// <summary>Command name for the chosen HUD.</summary>
    /// <remarks>
    /// **This viewer's own name, not Valve's** — TF2 has no equivalent, because it cannot switch
    /// HUDs without deleting one from <c>custom/</c> (D193's departure). No cvar prefix fits, so it
    /// keeps the picker's own vocabulary rather than borrowing one that would look like Valve's.
    /// </remarks>
    public const string ChosenHudCommand = "hud_chosen";

    /// <summary>Command name for the TF2 <c>tf</c> folder the user chose (D210).</summary>
    /// <remarks>
    /// **Valve has no cvar for it** — the engine is told its game directory by <c>-game</c> on its own
    /// command line, never by a config — so the name is ours, in the <c>cl_screenshot_folder</c> style
    /// (D79 rule 2). <c>TF2_FOLDER</c> still beats it, for scripts and CI.
    /// </remarks>
    public const string GameFolderCommand = "cl_game_folder";

    /// <summary>Command name for whether a missing install opens the folder picker at startup (D210).</summary>
    /// <remarks>Ours for the same reason as <see cref="GameFolderCommand"/>. Set to 0 when the user declines the picker.</remarks>
    public const string AskForGameFolderCommand = "cl_game_folder_ask";

    /// <summary>Command name for <see cref="OldGameFolder"/>. Ours: the engine has one install.</summary>
    public const string OldGameFolderCommand = "cl_old_game_folder";

    /// <summary>Command name for <see cref="Skybox"/> (D307).</summary>
    /// <remarks>
    /// **Not `sv_skyname`, which is the server's**: the demo sets it (`FCVAR_REPLICATED`), so a watcher's value would be
    /// overwritten by the recording. It is `FCVAR_ARCHIVE` too (`movevars_shared.cpp:105`), so every player's `config.cfg`
    /// holds the last sky he saw, and reading it from there would change the sky for people who chose none.
    /// </remarks>
    public const string SkyboxCommand = "cl_skybox";

    /// <summary>Command name for <see cref="DarkWindow"/>. Ours: the engine draws no window of controls.</summary>
    public const string DarkWindowCommand = "cl_dark_window";

    /// <summary>Command name for <see cref="PlaylistWidth"/>. Ours for the same reason.</summary>
    public const string PlaylistWidthCommand = "cl_playlist_width";

    /// <summary>Command name for the viewmodel's field of view.</summary>
    /// <remarks>
    /// **TF2 lets a player change this, so this viewer does too** — the standing rule in
    /// <c>docs/findings/13-settings-parity.md</c>. It was very nearly shipped as a constant off the
    /// back of reading the SDK, which is the shape of miss that rule exists to catch: the number was
    /// right and the choice was taken away.
    ///
    /// Named as the game names it, so a frag-movie config can be pasted in.
    /// </remarks>
    public const string ViewmodelFieldOfViewCommand = "viewmodel_fov";

    /// <summary>Command name for the viewmodel's field of view DURING DEMO PLAYBACK.</summary>
    /// <remarks>
    /// **This is the one that applies here, and `viewmodel_fov` never does** (B166).
    /// `ClientModeTFNormal::GetViewModelFOV` (<c>clientmode_tf.cpp:571</c>) branches on
    /// <c>engine->IsPlayingDemo()</c> and returns <c>viewmodel_fov_demo</c> when it is true. A demo
    /// viewer is always on that branch.
    ///
    /// **It looked correct for weeks because the two defaults agree.** `viewmodel_fov_demo` ships
    /// `"54"` and this project clamped `viewmodel_fov` to 54..70, so the owner's stored
    /// <c>viewmodel_fov "0.100000"</c> became 54 — the right number by the wrong route, which is why
    /// nothing ever looked broken.
    /// </remarks>
    public const string DemoViewmodelFieldOfViewCommand = "viewmodel_fov_demo";

    /// <summary>What TF2 ships <c>viewmodel_fov_demo</c> at.</summary>
    /// <remarks>
    /// <c>ConVar v_viewmodel_fov_demo( "viewmodel_fov_demo", "54", FCVAR_ARCHIVE )</c>,
    /// <c>clientmode_tf.cpp:570</c>.
    /// </remarks>
    public const float DefaultDemoViewmodelFieldOfView = 54f;

    /// <summary>Command name for whether the viewmodel is drawn at all.</summary>
    /// <remarks>
    /// **The switch the owner actually uses, and the viewer did not implement it** (B166).
    /// <c>ConVar r_drawviewmodel( "r_drawviewmodel","1", FCVAR_DONTRECORD )</c>,
    /// <c>viewrender.cpp:116</c>, read by <c>ClientModeTFNormal::ShouldDrawViewModel</c>.
    ///
    /// **`FCVAR_DONTRECORD` matters here**: a demo never carries a change to it, so playback always
    /// begins at the default whatever the recorder had set. The value can only come from the
    /// watcher's own config, which is exactly how this project takes it.
    /// </remarks>
    public const string DrawViewmodelCommand = "r_drawviewmodel";

    /// <summary>`r_lightaverage`, default "1": whether a moving model's light is averaged over time (`engine.dll` `FUN_1800f4310`, B676).</summary>
    public const string LightAverageCommand = "r_lightaverage";

    /// <summary>`r_lightinterp`, default "5": the average's rate, per second; 0 turns it off.</summary>
    public const string LightInterpCommand = "r_lightinterp";

    /// <summary>`r_ambientboost`, default "1": whether a flagged model's cube swamped by its lights is boosted (`engine.dll` `FUN_1800f2dd0`, B672).</summary>
    public const string AmbientBoostCommand = "r_ambientboost";

    /// <summary>`r_ambientmin`, default "0.3": the average luminance at or above which a cube is never boosted.</summary>
    public const string AmbientMinCommand = "r_ambientmin";

    /// <summary>`r_ambientfraction`, default "0.1": the share of direct light a cube must be below to be boosted.</summary>
    public const string AmbientFractionCommand = "r_ambientfraction";

    /// <summary>`r_worldlights`, default "4": how many world lights take a slot per model, the rest folding (`engine.dll` `FUN_180010150`, B676).</summary>
    public const string WorldLightsCommand = "r_worldlights";

    /// <summary>`r_portalsopenall`, a cheat, default "0": whether every view is the whole one, as if no area portal were shut (`clientleafsystem.cpp:34`, B1214).</summary>
    public const string PortalsOpenAllCommand = "r_portalsopenall";

    /// <summary>`r_occlusion`, default "1": whether a map's `func_occluder`s hide the models behind them (engine.dll, B1229).</summary>
    public const string OcclusionCommand = "r_occlusion";

    /// <summary>`r_occludeemaxarea`, default "0", the map's own: the percent of the screen above which a model is not asked about.</summary>
    public const string OccludeeMaxAreaCommand = "r_occludeemaxarea";

    /// <summary>`r_occluderminarea`, default "0", the map's own: the percent of the screen below which an occluder does not count.</summary>
    public const string OccluderMinAreaCommand = "r_occluderminarea";

    /// <summary>`r_occludermincount`, default "0": how many occluders count however small they are.</summary>
    public const string OccluderMinCountCommand = "r_occludermincount";

    /// <summary>Whether materials asking for <c>$phong</c> get their highlight.</summary>
    /// <remarks>
    /// **Valve's, default 1**, read from the game's own shipped list: <c>mat_phong : 1 : :</c>. No
    /// flags and no help text there, so the description on <see cref="Phong"/> is this project's
    /// own rather than a quotation.
    ///
    /// **It is here rather than only on the menu because it is Valve's**, and D69 is that a real
    /// config must work wholesale — the owner, 2026-08-27: *"if its a valve setting then yes it goes
    /// in the config and can be imported from a config"*. Anyone who turns phong off in TF2 for
    /// performance has `mat_phong 0` in the config they paste here, and a viewer that reached the
    /// same switch only through its own menu would silently ignore them.
    /// </remarks>
    public const string PhongCommand = "mat_phong";

    /// <summary>Command name for the material system's thread mode — Valve's <c>mat_queue_mode</c> (B581, D228).</summary>
    /// <remarks>Config-only, as TF2 gives it no bind; read once, when the device is made.</remarks>
    public const string MaterialQueueModeCommand = "mat_queue_mode";

    /// <summary>Command name for stepping the particle effects on worker threads — Valve's <c>r_threaded_particles</c> (finding 103).</summary>
    /// <remarks>`static ConVar r_threaded_particles( "r_threaded_particles", "1" )` (particlemgr.cpp:1543), no flags; config-only.</remarks>
    public const string ThreadedParticlesCommand = "r_threaded_particles";

    /// <summary>Command name for posing the eligible roots ahead of the draw — Valve's <c>cl_threaded_bone_setup</c> (finding 105 A7).</summary>
    /// <remarks>`ConVar cl_threaded_bone_setup( "cl_threaded_bone_setup", "0", FCVAR_DEVELOPMENTONLY | FCVAR_INTERNAL_USE, … )`
    /// (c_baseanimating.cpp:2743); config-only.</remarks>
    public const string ThreadedBoneSetupCommand = "cl_threaded_bone_setup";

    /// <summary>Command name for render-to-texture shadows — Valve's <c>r_shadowrendertotexture</c> (B702).</summary>
    /// <remarks>`ConVar r_shadowrendertotexture( "r_shadowrendertotexture", "0" )` (clientshadowmgr.cpp:91); config-only.</remarks>
    public const string ShadowRenderToTextureCommand = "r_shadowrendertotexture";

    /// <summary>Command name for the shadows' master switch — Valve's <c>r_shadows</c> (B702).</summary>
    /// <remarks>`static ConVar r_shadows( "r_shadows", "1" )` (clientshadowmgr.cpp:684), the engine's own; config-only.</remarks>
    public const string ShadowsCommand = "r_shadows";

    /// <summary>Command name for the shadow redraw budget — Valve's <c>r_shadowmaxrendered</c> (B702).</summary>
    /// <remarks>`ConVar r_shadowmaxrendered( "r_shadowmaxrendered", "32" )` (clientshadowmgr.cpp:685); config-only.</remarks>
    public const string ShadowMaxRenderedCommand = "r_shadowmaxrendered";

    /// <summary>Command name for players' blob shadows — TF2's <c>cl_blobbyshadows</c> (B702).</summary>
    /// <remarks>`ConVar cl_blobbyshadows( "cl_blobbyshadows", "0", FCVAR_CLIENTDLL )` (c_tf_player.cpp:9254); config-only.</remarks>
    public const string BlobbyShadowsCommand = "cl_blobbyshadows";

    /// <summary>The convar that swaps the local medic's beam for its `_targeted` variant.</summary>
    public const string HealTargetMarkerCommand = "hud_medichealtargetmarker";

    /// <summary>The narrowest the viewmodel field of view may be — <c>view.cpp:111</c>.</summary>
    /// <remarks>
    /// **The FIRST of four bounds, and using the wrong pair was a real defect.** `viewmodel_fov` is
    /// declared <c>true, 0.1, true, 179.9, true, 54, true, 70</c>: a hard range of 0.1..179.9 and a
    /// COMPETITIVE range of 54..70. This project applied the competitive pair as though it were the
    /// only one, so 0.1 — a legal value the owner's config actually stores — could not survive.
    /// </remarks>
    public const float SmallestDemoViewmodelFieldOfView = 0.1f;

    /// <inheritdoc cref="SmallestDemoViewmodelFieldOfView"/>
    public const float LargestDemoViewmodelFieldOfView = 179.9f;

    /// <summary>Command name for the field of view used while playing a demo.</summary>
    /// <remarks>
    /// **Valve's own cvar for exactly this program's job**, and finding it was the point of
    /// checking: `ConVar demo_fov_override( "demo_fov_override", "0", FCVAR_CLIENTDLL |
    /// FCVAR_DONTRECORD, "If nonzero, this value will be used to override FOV during demo
    /// playback." )` — <c>c_baseplayer.cpp:120</c>.
    ///
    /// **It wins over everything when above zero, zoom included, which is the engine's own
    /// precedence** (<c>:2438</c>): the engine asks whether a demo is playing and the override is
    /// greater than zero, and only then uses it. `fov_desired` has no effect on playback at all.
    /// </remarks>
    public const string DemoFieldOfViewCommand = "demo_fov_override";

    /// <summary>The narrowest and widest field of view a demo may be watched at.</summary>
    /// <remarks>
    /// `clamp( demo_fov_override.GetFloat(), 10.0f, 90.0f )` — <c>c_baseplayer.cpp:2444</c>.
    /// </remarks>
    public const float MinimumFieldOfView = 10f;

    /// <inheritdoc cref="MinimumFieldOfView"/>
    public const float MaximumFieldOfView = 90f;

    /// <summary>The world field of view this viewer starts at, in degrees.</summary>
    /// <remarks>
    /// **90, which is the TOP of Valve's own demo-playback clamp rather than a departure from it.**
    /// The owner: *"we shouldnt have a hardcoded fov, but we should be defaulting to 90 not 75,
    /// even though tf2 does default to 75, but every comp player uses 90, and really every good
    /// player period uses 90"*.
    ///
    /// **Checked, and the check changed the answer.** TF2's LIVE default really is 75 — `ConVar
    /// default_fov( "default_fov", "75", FCVAR_CHEAT )`, <c>hl2_clientmode.cpp:17</c>. But for DEMO
    /// PLAYBACK the engine offers <see cref="DemoFieldOfViewCommand"/> and allows 10..90, so 90 is
    /// the widest the game itself will watch a demo at. The only thing this does differently is
    /// default that override ON; the value is Valve's own ceiling.
    ///
    /// **And it applies to the free camera, which was worth confirming rather than assuming.**
    /// `CalcRoamingView` — the engine's free-roaming spectator view — ends with `fov = GetFOV();`
    /// (<c>c_baseplayer.cpp:1646</c>), and `GetFOV` is where the demo override is applied. So a
    /// field of view is not a first-person-only setting.
    ///
    /// **The hardcoding was the worse half of the fault.** Three separate 75s were compiled in —
    /// `FreeCamera.FieldOfView`, `OverheadPlacement.For`'s default, and the call site — so the
    /// choice was nobody's. That is the miss `docs/findings/13-settings-parity.md` exists to catch:
    /// the number was right and the choice was taken away.
    /// </remarks>
    public const float DefaultFieldOfView = 90f;

    /// <summary>This viewer's frame cap, in frames a second.</summary>
    /// <remarks>
    /// **This was called `SourceFrameRateLimit` and documented as "Source's own <c>fps_max</c>
    /// ceiling". There is no such ceiling.** The owner, asked directly: *"there is no actual
    /// ceiling, nocap will run 1000 fps in the real game at certain places in certain maps"*. So
    /// the constant was not merely uncited, it asserted something false — and it asserted it in the
    /// one place a reader would take as authoritative, next to the number.
    ///
    /// The engine has a floor and no ceiling. `engine.dll` carries *"sv_cheats is 0 and fps_max is
    /// being limited to a minimum of 30 (or set to 0)"*, and nothing about a maximum; Valve's
    /// shipped configs never set `fps_max`.
    ///
    /// **Its default is 400, and this entry contradicted our own finding for weeks** (corrected
    /// 2026-08-26). It used to end *"its default could not be recovered from the binary, because the
    /// string pool pairs a cvar's name with its help text and not with its default"*. The reasoning
    /// about the pool is correct and the conclusion is not:
    /// `docs/findings/37-the-engines-demo-vocabulary.md` had already recovered
    /// `ConVar fps_max( "fps_max", "400", 0, ... )` — flags and all — by reconstructing the pooled
    /// NUMERIC block rather than reading adjacency.
    ///
    /// **So this was not a missing source, it was an unrevisited impossibility claim.** Nothing about
    /// finding 37 forced a re-read of a sentence saying the thing it established could not be known,
    /// which is how the two sat here disagreeing. See
    /// `docs/memory/filing-a-divergence-is-not-fixing-it.md#an-impossibility-claim-expires`, and
    /// `docs/findings/40-the-game-ships-its-own-cvar-list.md` for the cheaper instrument that
    /// surfaced the contradiction.
    ///
    /// **300 is still OURS**, and it stands on its own measurement rather than on Valve: the swap chain
    /// presents asking for vertical sync and the viewer was still measured at about 600 frames a
    /// second, which is ten times any display and allocates every one of them.
    ///
    /// Kept as a worked example of `docs/memory/a-default-is-not-a-constant.md`. The invented
    /// citation survived weeks precisely because it was plausible and specific.
    /// </remarks>
    public const int DefaultFrameRateLimit = 300;

    /// <summary>The meter is off.</summary>
    /// <remarks>`cl_showfps`'s own default, from its declaration in `vgui_fpspanel.cpp`.</remarks>
    public const int FrameRateMeterOff = 0;

    /// <summary>The position readout is off.</summary>
    /// <remarks>`cl_showpos`'s own default, from its declaration in `vgui_fpspanel.cpp:28`.</remarks>
    public const int PositionReadoutOff = 0;

    /// <summary>Where screenshots are written, or null for beside the log.</summary>
    /// <remarks>
    /// Not validated here. Whether the folder can be created is a question about the disk at the
    /// moment a capture is taken, not about whether the config parsed, and answering it at load
    /// would refuse a setting that becomes valid the moment a drive is plugged in.
    /// </remarks>
    public string? ScreenshotFolder { get; init; }

    /// <summary>The HUD the picker chose — a folder or <c>.vpk</c> under the program's own <c>custom/</c>, or null for TF2's stock HUD (D193).</summary>
    /// <remarks>
    /// Read by <c>MainForm</c> at startup as the fallback when <c>--hud</c> was not passed, and
    /// written back whenever the picker changes the choice, so it survives the next launch.
    /// </remarks>
    public string? ChosenHud { get; init; }

    /// <summary>The TF2 <c>tf</c> folder the picker chose, or null to detect it through Steam (D210).</summary>
    public string? GameFolder { get; init; }

    /// <summary>A user's own old TF2 <c>tf</c> folder, for the models today's TF2 lacks; null, the default, for none (D303).</summary>
    public string? OldGameFolder { get; init; }

    /// <summary>Whether a missing install opens the folder picker at startup (D210).</summary>
    public bool AskForGameFolder { get; init; } = true;

    /// <summary>The sky drawn in place of every map's own, by its name in `materials/skybox`; null, the default, for the map's (D307).</summary>
    public string? Skybox { get; init; }

    /// <summary>Whether the window round the picture is dark (the owner's choice of default, D302).</summary>
    public bool DarkWindow { get; init; } = true;

    /// <summary>How wide the list of demos is, in pixels (B1048).</summary>
    public int PlaylistWidth { get; init; } = 280;

    /// <summary>The narrowest the list may be, where a name can still be told, and the widest a file may ask for, which leaves the picture some room.</summary>
    public const int NarrowestPlaylist = 120, WidestPlaylist = 640;

    /// <summary>Whether to open the folder picker at startup.</summary>
    /// <param name="found">The <c>tf</c> folder found, or null.</param>
    /// <param name="headless">Whether this is an unwatched run (<c>--shot</c>, <c>--measure</c>), which a modal dialog would hang.</param>
    /// <returns>True only when nothing was found, the user has not declined, and someone is watching.</returns>
    public bool ShouldAskForGameFolder(string? found, bool headless) =>
        found is null && AskForGameFolder && !headless;

    /// <summary>How full screen is entered.</summary>
    /// <remarks>
    /// Borderless is the default because it always works. Exclusive can be refused by DXGI — when
    /// another application holds the output, or on a WARP device — and a default that sometimes
    /// cannot be honoured is a default that produces support questions.
    /// </remarks>
    public FullScreenMode FullScreenMode { get; init; } = FullScreenMode.Borderless;

    /// <summary>How much texture detail to load.</summary>
    /// <remarks>
    /// **Full by default, which is the frag-movie baseline.** The recording configs people used
    /// for TF2 movies — Chris' maxquality, Lawena, mastercomfig's ultra — all set
    /// <c>mat_picmip -10</c>, meaning drop no mip levels at all. This viewer exists to look at
    /// demos closely, so it should start where those configs start rather than where a competitive
    /// FPS config does.
    ///
    /// **Measured, and it is nearly free.** Decoding every texture in cp_process_final:
    ///
    /// | cap | pixels | time |
    /// |---|---|---|
    /// | 256 | 40 MB | 0.25 s |
    /// | 512 | 120 MB | 0.34 s |
    /// | 1024 | 340 MB | 0.55 s |
    /// | full | 355 MB | 0.58 s |
    ///
    /// Full costs fifteen megabytes and three hundredths of a second over 1024, because very few
    /// TF2 world textures exceed 1024 pixels — the cap mostly binds on a handful of skyboxes. The
    /// lower settings exist for weaker hardware and for the overhead view, where 2048-pixel detail
    /// cannot be seen anyway.
    /// </remarks>
    public TextureQuality TextureQuality { get; init; } = TextureQuality.Full;

    /// <summary>Most frames a second to draw, or zero for no limit.</summary>
    /// <remarks>
    /// **Capped because the measurement said so.** The swap chain presents asking for vertical
    /// sync, and the viewer was still measured at about 600 frames a second — a driver forcing
    /// vsync off outranks the present call, so a program that wants a ceiling has to apply one
    /// itself. Six hundred frames a second is ten times what any display shows, and every one of
    /// them allocates.
    ///
    /// See <see cref="DefaultFrameRateLimit"/> for why 300 is ours rather than Valve's.
    ///
    /// Lower values are for recording rather than for weak hardware: 24 gives film cadence, 30 and
    /// 60 are the ordinary video rates. A viewer that can only run flat out forces a capture tool
    /// to resample, which is where judder comes from.
    ///
    /// **TF2 would refuse most of those, and this viewer deliberately does not.** `engine.dll`
    /// carries the string *"sv_cheats is 0 and fps_max is being limited to a minimum of 30 (or set
    /// to 0)"*, so the game clamps anything between 1 and 29 up to 30. That floor is there because
    /// a very low cap is an advantage in a live match — it is an anti-cheat measure, and there is
    /// no match here. A film cadence of 24 is exactly what a demo viewer should allow, so the clamp
    /// is not reproduced. A small, justified departure under D82.
    ///
    /// Zero is uncapped in both, kept expressible because measuring how fast the renderer can go is
    /// a real question — it is how the 600 was found.
    /// </remarks>
    public int FrameRateLimit { get; init; } = DefaultFrameRateLimit;

    /// <summary>Milliseconds to sleep per frame while the window has no focus.</summary>
    /// <remarks>
    /// Valve's <see cref="NoFocusSleepCommand"/>, adopted at its shipped 50 (B209). Zero renders at
    /// full rate while alt-tabbed, which is what this viewer did before.
    /// </remarks>
    public int NoFocusSleep { get; init; } = DefaultNoFocusSleep;

    /// <summary>How much the viewer says: 0 ordinary, 1 per-frame detail, 2 everything.</summary>
    /// <remarks>
    /// Maps onto the sink's minimum level — 0 is Information, 1 is Debug, 2 is Trace — so a line
    /// written at Debug is genuinely off by default and genuinely reachable, which it was not
    /// before.
    /// </remarks>
    public int Developer { get; init; }

    /// <summary>The minimum level the log sink should accept, for this <see cref="Developer"/>.</summary>
    /// <remarks>
    /// **The mapping above, made executable** (B208). It was stated in `Developer`'s own
    /// documentation here and implemented as a `switch` inside `MainForm.ApplyLogVerbosity` — the
    /// same rule written twice, in two projects, with only one of them running. A prose copy of a
    /// rule is a copy that can go quietly wrong.
    ///
    /// **`>= 2` rather than `== 2`**, because `developer` is a Source ConVar and a user may type any
    /// number into it. `ViewerSettings` clamps to 0..2 when reading a config, but a value set
    /// another way should still mean "as much as possible" rather than falling to the default.
    /// </remarks>
    public LogLevel Verbosity => Developer switch
    {
        >= 2 => LogLevel.Trace,
        1 => LogLevel.Debug,
        _ => LogLevel.Information,
    };

    /// <summary>Which frame rate meter to draw: 0 none, 1 instantaneous, 2 smoothed.</summary>
    /// <remarks>
    /// **An int rather than a bool, because `cl_showfps` is an int and its two modes differ.** One
    /// shows the raw rate; two shows a moving average with the worst and best single frame beside
    /// it. The second is the one worth having for B163 — the owner cannot currently tell demo
    /// stutter from decode stutter from frame stutter, and a low watermark is what distinguishes an
    /// occasional long frame from a low average.
    ///
    /// Off by default, as the game has it.
    /// </remarks>
    public int ShowFrameRate { get; init; } = FrameRateMeterOff;

    /// <summary>Whether to draw the position readout, and whose position.</summary>
    /// <remarks>
    /// **An int, and the values are the engine's**: 0 off, 1 the view's own origin and angles, 2
    /// the watched player's. `vgui_fpspanel.cpp:316` opens on `> 0` and swaps the subject only on
    /// `== 2`, so anything else above zero shows the view.
    ///
    /// Off by default, as the game has it.
    /// </remarks>
    public int ShowPosition { get; init; } = PositionReadoutOff;

    /// <summary>Whether and when the 3D skybox draws — <c>r_3dsky</c>.</summary>
    /// <remarks>
    /// **Three states, and the third is the one worth having here.** 0 off; 1 draws the room only
    /// when a <c>SURF_SKY</c> face is in view; 2 draws it regardless
    /// (<c>PreRender3dSkyboxWorld</c>, <c>viewrender.cpp:4845</c>). This viewer has a free camera
    /// that can stand where a map never expected, and 2 is how the miniature room is seen from
    /// there — a use TF2 itself has little need of.
    ///
    /// On by default, as the game has it.
    /// </remarks>
    public int ThreeDimensionalSky { get; init; } = SkyboxView.DrawsByDefault;

    /// <summary>`mat_queue_mode`: 0 draws on the game thread, 2 on a render thread, -1 (the default, as TF2's) as the engine picks.</summary>
    /// <remarks>
    /// TF2's own default (D229). Kept as written, like `r_3dsky`: the engine maps any value itself (`MaterialQueueMode.Resolve`).
    /// </remarks>
    public int MaterialQueueMode { get; init; } = -1;

    /// <summary>`r_threaded_particles`: whether the played particle steps run on worker threads; on, as TF2 ships it.</summary>
    /// <remarks>
    /// Read as the engine reads it, `GetBool` over `GetInt` (particlemgr.cpp:1872): any value whose integer part is not 0 is on.
    /// The picture is the same either way (`ParticleEffectsWorkersTests`); a user's `r_threaded_particles 0` is honoured.
    /// </remarks>
    public bool ThreadedParticles { get; init; } = true;

    /// <summary>`cl_threaded_bone_setup`: whether the eligible roots are posed ahead of the draw loop; ON, above TF2's 0.</summary>
    /// <remarks>
    /// Read as the engine reads it, `GetBool` (c_baseanimating.cpp:2779). The engine ships 0, development-only, because it
    /// *"currently crashes"* (:2741). **On here by the owner's decision** (2026-11-07, *"yea do it"*; `docs/ABOVE-VALVE.md`):
    /// in f12's fight the pose fell 0.3–0.7 ms a second, and the bones drawn equal an off run's (finding 105 C). A user's
    /// `cl_threaded_bone_setup 0` is honoured.
    /// </remarks>
    public bool ThreadedBoneSetup { get; init; } = true;

    /// <summary>`r_shadowrendertotexture`: whether entities cast render-to-texture shadows (B702); ON, as TF2 ships its config.</summary>
    /// <remarks>
    /// The SDK's default is 0 (clientshadowmgr.cpp:91), but TF2's shipped `config_default.cfg` and the owner's config set 1,
    /// and the highest-quality default is the rule here (`docs/memory/defaults-are-highest-quality.md`). Off, every shadow
    /// is the blob, cast straight down (`GetActualShadowCastType`, `GetShadowDirection`, clientshadowmgr.cpp:1666-1674,
    /// 2217-2236).
    /// </remarks>
    public bool ShadowRenderToTexture { get; init; } = true;

    /// <summary>`r_shadows`: whether any render-to-texture or blob shadow is drawn at all (B702); on, TF2's default.</summary>
    /// <remarks>
    /// Read as <c>GetInt() == 0</c>: `ComputeShadowTextures` draws no cell under 0 (clientshadowmgr.cpp:4005), and
    /// engine.dll tests it before every shadow pass — linking a brush model's surfaces (`FUN_180120d70`), adding a
    /// surface's shadows to the render list (`FUN_180120f00`) and drawing them (`FUN_18012aac0`) — so 0 draws none.
    /// </remarks>
    public bool Shadows { get; init; } = true;

    /// <summary>`r_shadowmaxrendered`: how many shadow cells each view may redraw in a frame, past which shadows are blobs (B702).</summary>
    /// <remarks>Read by `ComputeShadowTextures` as `GetInt()` each call (clientshadowmgr.cpp:4050); 32 by default.</remarks>
    public int ShadowMaxRendered { get; init; } = 32;

    /// <summary>`cl_blobbyshadows`: whether players cast the blob rather than their shape (B702); off, TF2's default.</summary>
    /// <remarks>`C_TFPlayer::ShadowCastType` answers <c>SHADOWS_SIMPLE</c> under it (c_tf_player.cpp:9274).</remarks>
    public bool BlobbyShadows { get; init; }

    /// <summary>How far detail props are drawn, in world units.</summary>
    /// <remarks>
    /// **Valve's shipped 1200.** Zero draws none at all, and that is a real setting rather than a
    /// degenerate one: `low.cfg` ships it. The arithmetic reaches "draw nothing" by itself — see
    /// <see cref="DetailFade"/>'s remarks and `DetailFade.For`.
    /// </remarks>
    public float DetailDistance { get; init; } = DefaultDetailDistance;

    /// <summary>How wide the band is that detail props fade across, in world units.</summary>
    /// <remarks>Valve's shipped 400.</remarks>
    public float DetailFade { get; init; } = DefaultDetailFade;

    /// <summary><c>r_screenfademinsize</c>, in pixels; Valve's 0 turns the view screen fade off (B717).</summary>
    public float ScreenFadeMinSize { get; init; }

    /// <summary><c>r_screenfademaxsize</c>, in pixels; Valve's 0 (B717).</summary>
    public float ScreenFadeMaxSize { get; init; }

    /// <summary>`cl_interp`, `cl_interp_ratio` and `cl_updaterate` — how far behind the present entities are drawn.</summary>
    /// <remarks>
    /// The WATCHER's setting, not the recording's: the owner, *"thats a changable thing and most comp configs go low
    /// on it"*. TF2's defaults are 0.1 / 2 / 20; a competitive config's 0 / 1 / 66 is one update.
    /// </remarks>
    public ClientInterp Interp { get; init; } = new();

    /// <summary>`r_decals`: how many dynamic decals the world holds before the oldest go (B415).</summary>
    /// <remarks>The engine reads it at level load, as `MAX_DECALS = max( 64, r_decals )`; <see cref="WorldDecals"/> keeps that floor.</remarks>
    public int Decals { get; init; } = DefaultDecals;

    /// <summary>Valve's <c>r_decals</c> default.</summary>
    public const int DefaultDecals = 2048;

    /// <summary>Command name for the dynamic decal pool's size.</summary>
    public const string DecalsCommand = "r_decals";

    /// <summary>`r_maxmodeldecal`: each model's decal cap, and 1.5 times it the model pool's.</summary>
    public int MaxModelDecals { get; init; } = ModelDecals.MaximumPerModel;

    /// <summary>Command name for the model decal cap.</summary>
    public const string MaxModelDecalCommand = "r_maxmodeldecal";

    /// <summary>`cl_ragdoll_forcefade`: a corpse drops its decals and fades as soon as it is seen (`c_tf_player.cpp:515`).</summary>
    public bool ForceCorpseFade { get; init; }

    /// <summary>Command name for the forced corpse fade.</summary>
    public const string ForceCorpseFadeCommand = "cl_ragdoll_forcefade";

    /// <summary>`cl_spraydisable`: whether other players' sprays are left off the walls (`c_te_playerdecal.cpp:28`).</summary>
    public bool SpraysDisabled { get; init; }

    /// <summary>Command name for leaving sprays off.</summary>
    public const string SprayDisableCommand = "cl_spraydisable";

    /// <summary>Valve's <c>cl_detaildist</c> default.</summary>
    public const float DefaultDetailDistance = 1200f;

    /// <summary>Valve's <c>cl_detailfade</c> default.</summary>
    public const float DefaultDetailFade = 400f;

    /// <summary>The field of view the first-person weapon is drawn with, in degrees.</summary>
    /// <remarks>
    /// **The game's own default and the game's own limits.** <c>viewmodel_fov</c> is declared in
    /// <c>view.cpp:111</c> with a default of 54 and, in the TF2 build, hard bounds of 54 and 70:
    ///
    /// <code>
    /// ConVar v_viewmodel_fov( "viewmodel_fov", "54", FCVAR_ARCHIVE, ..., true, 54, true, 70, NULL );
    /// </code>
    ///
    /// So a player can raise it and cannot lower it, and this reproduces both ends rather than
    /// picking its own. A value outside them is clamped rather than refused, which is what the
    /// engine's own ConVar bounds do.
    ///
    /// **The DEFAULT here is 70, the top of that range, and not the game's 54** (D43). The owner
    /// asked for it after trying to check the hands: "the 55 doesnt let me see the hands or arms to
    /// check those". This is a tool for looking at what a demo contains, and at 54 the arms sit
    /// mostly outside the frame.
    ///
    /// **It is a divergence from the game's default and not from the game's behaviour**, which is
    /// the distinction that makes it acceptable here. 70 is a value a TF2 player can set, so every
    /// frame drawn at it is a frame the engine could draw; nothing is being invented. The bounds are
    /// still the engine's, so a config asking for 90 gets 70 exactly as it would in game.
    ///
    /// **TF2 reads a different convar while a demo plays** — <c>viewmodel_fov_demo</c>, same
    /// default — and this viewer is always in that case. One setting covers both because their
    /// defaults agree; if a future TF2 separates them, this is the note that says which one applies.
    /// </remarks>
    public float ViewmodelFieldOfView { get; init; } = ViewmodelPass.LargestFieldOfView;

    /// <summary>Whether the weapon in the player's hands is drawn at all.</summary>
    /// <remarks>
    /// **Valve's `r_drawviewmodel`, defaulted as Valve defaults it** (B166).
    /// <c>ClientModeTFNormal::ShouldDrawViewModel</c> returns false when it is zero, and it ships
    /// <c>"1"</c> — so a viewer that never implemented it happened to behave correctly for anyone
    /// who had not turned it off.
    ///
    /// **The owner had turned it off, and still saw viewmodels here**, which is what raised this:
    /// *"im actually a little surprised the viewmodels are actually showing right now at all,
    /// because we are technically suppose to be using my real tf2 config as a base... i dont use
    /// viewmodels for basically any class"*. Their config sets it through the `vm_off` alias in
    /// `viewmodels.cfg`, invoked from class-selection scripts that never run while spectating a
    /// demo — so even real TF2 would draw one here. The hypothesis was right and so was the output;
    /// what was missing was the control.
    /// </remarks>
    public bool DrawViewmodel { get; init; } = true;

    /// <summary>Whether a moving model's light is averaged over time: `r_lightaverage` (B676).</summary>
    public bool LightAverage { get; init; } = EngineConVars.ByName(LightAverageCommand).Number != 0f;

    /// <summary>How fast that average follows the light, per second: `r_lightinterp` (B676).</summary>
    public float LightInterp { get; init; } = EngineConVars.ByName(LightInterpCommand).Number;

    /// <summary>`r_ambientboost`, `r_ambientmin` and `r_ambientfraction` (B672).</summary>
    public AmbientBoostSettings AmbientBoost { get; init; } = new AmbientBoostSettings(
        EngineConVars.ByName(AmbientBoostCommand).Number != 0f,
        EngineConVars.ByName(AmbientMinCommand).Number,
        EngineConVars.ByName(AmbientFractionCommand).Number);

    /// <summary>How many world lights take a slot per model: `r_worldlights` (B676).</summary>
    public int WorldLights { get; init; } = (int)EngineConVars.ByName(WorldLightsCommand).Number;

    /// <summary>Whether no view is clipped to the map's area portals: `r_portalsopenall` (B1214).</summary>
    public bool PortalsOpenAll { get; init; } = EngineConVars.ByName(PortalsOpenAllCommand).Number != 0f;

    /// <summary>How the map's occluders are asked: `r_occlusion`, `r_occludeemaxarea`, `r_occluderminarea`, `r_occludermincount` (B1229).</summary>
    public OcclusionSettings Occlusion { get; init; } = new(
        EngineConVars.ByName(OcclusionCommand).Number != 0f,
        EngineConVars.ByName(OccludeeMaxAreaCommand).Number,
        EngineConVars.ByName(OccluderMinAreaCommand).Number,
        (int)EngineConVars.ByName(OccluderMinCountCommand).Number);

    /// <summary>Whether <c>$phong</c> materials get their specular highlight — <c>mat_phong</c>.</summary>
    /// <remarks>
    /// **The term is large and additive, which is why a switch for it is worth having.** Valve
    /// describes <c>$phongboost</c> as an "overbrightening factor (specular mask channel should be
    /// authored to account for this)" (`vertexlitgeneric_dx9.cpp:55`), so a material pairs a big
    /// boost with a small authored mask and anything reading that mask wrong lands the boost raw.
    ///
    /// Measured on one `cp_process_final` material, the highlight was roughly three quarters of the
    /// surface's entire brightness — a centre pixel of `(116, 118, 122)` with phong on against
    /// `(28, 29, 33)` with it off, over a `(3, 3, 3)` unlit baseline. So "is the highlight what
    /// washes out a modern weapon" (B170) is a question worth being able to answer by looking.
    /// </remarks>
    public bool Phong { get; init; } = true;

    /// <summary>Whether <c>point_camera</c> monitors render — <c>cl_drawmonitors</c>, default 1 (`viewrender.cpp:168`, B511).</summary>
    public bool DrawMonitors { get; init; } = true;

    /// <summary>Command name for <see cref="DrawMonitors"/>.</summary>
    public const string DrawMonitorsCommand = "cl_drawmonitors";

    /// <summary>`volume`, the master gain over the whole mix, 0 to 1 — clamped to its declaration as `ClampValue` stores it.</summary>
    public float Volume { get; init; } = EngineConVars.ByName(VolumeCommand).Number;

    /// <summary>Command name for <see cref="Volume"/>.</summary>
    public const string VolumeCommand = "volume";

    /// <summary>`voice_scale`, default 1 and unbounded: the scale `CAutoGain` applies to demo voice (VoiceAutoGain).</summary>
    public float VoiceScale { get; init; } = EngineConVars.ByName(VoiceScaleCommand).Number;

    /// <summary>Command name for <see cref="VoiceScale"/>.</summary>
    public const string VoiceScaleCommand = "voice_scale";

    /// <summary>`voice_enable`, default 1: 0 plays no demo voice, as `ProcessVoiceData` drops every packet.</summary>
    public bool VoiceEnable { get; init; } = EngineConVars.ByName(VoiceEnableCommand).Number != 0f;

    /// <summary>Command name for <see cref="VoiceEnable"/>.</summary>
    public const string VoiceEnableCommand = "voice_enable";

    /// <summary>`snd_musicvolume`, 0 to 1, scaling music only — clamped to its declaration as `ClampValue` stores it (B545).</summary>
    public float MusicVolume { get; init; } = EngineConVars.ByName(MusicVolumeCommand).Number;

    /// <summary>Command name for <see cref="MusicVolume"/>.</summary>
    public const string MusicVolumeCommand = "snd_musicvolume";

    /// <summary>`snd_surround_speakers`, default -1: 0 and below play as headphones, 2 as two speakers (B724).</summary>
    public int SurroundSpeakers { get; init; } = (int)EngineConVars.ByName(SurroundSpeakersCommand).Number;

    /// <summary>Command name for <see cref="SurroundSpeakers"/>.</summary>
    public const string SurroundSpeakersCommand = "snd_surround_speakers";

    /// <summary>`voice_steal`, default 2: which busy channel a sound takes when the 64 are full (B730).</summary>
    public int VoiceSteal { get; init; } = (int)EngineConVars.ByName(VoiceStealCommand).Number;

    /// <summary>Command name for <see cref="VoiceSteal"/>.</summary>
    public const string VoiceStealCommand = "voice_steal";

    /// <summary>`snd_delay_sound_shift`, default 0.01: seconds added to every server-timed sound's delay (B732).</summary>
    public float DelaySoundShift { get; init; } = EngineConVars.ByName(DelaySoundShiftCommand).Number;

    /// <summary>Command name for <see cref="DelaySoundShift"/>.</summary>
    public const string DelaySoundShiftCommand = "snd_delay_sound_shift";

    /// <summary>`snd_mute_losefocus`, default 1: silent while the window does not have focus.</summary>
    public bool MuteLoseFocus { get; init; } = EngineConVars.ByName(MuteLoseFocusCommand).Number != 0f;

    /// <summary>Command name for <see cref="MuteLoseFocus"/>.</summary>
    public const string MuteLoseFocusCommand = "snd_mute_losefocus";

    /// <summary>`snd_ducking_off`, default 1: on, speech does not turn the other sounds down (B719).</summary>
    public bool DuckingOff { get; init; } = (int)EngineConVars.ByName(DuckingOffCommand).Number != 0;

    /// <summary>Command name for <see cref="DuckingOff"/>.</summary>
    public const string DuckingOffCommand = "snd_ducking_off";

    /// <summary>`snd_ducktovolume`, default 0.55: what the other sounds are turned down to while speech plays (B719).</summary>
    public float DuckToVolume { get; init; } = EngineConVars.ByName(DuckToVolumeCommand).Number;

    /// <summary>Command name for <see cref="DuckToVolume"/>.</summary>
    public const string DuckToVolumeCommand = "snd_ducktovolume";

    /// <summary>`snd_duckerattacktime`, default 0.5: seconds to duck (B719).</summary>
    public float DuckerAttackTime { get; init; } = EngineConVars.ByName(DuckerAttackTimeCommand).Number;

    /// <summary>Command name for <see cref="DuckerAttackTime"/>.</summary>
    public const string DuckerAttackTimeCommand = "snd_duckerattacktime";

    /// <summary>`snd_duckerreleasetime`, default 2.5: seconds to come back up (B719).</summary>
    public float DuckerReleaseTime { get; init; } = EngineConVars.ByName(DuckerReleaseTimeCommand).Number;

    /// <summary>Command name for <see cref="DuckerReleaseTime"/>.</summary>
    public const string DuckerReleaseTimeCommand = "snd_duckerreleasetime";

    /// <summary>`snd_duckerthreshold`, default 0.15: how loud speech must be, as a fraction of full, to duck (B719).</summary>
    public float DuckerThreshold { get; init; } = EngineConVars.ByName(DuckerThresholdCommand).Number;

    /// <summary>Command name for <see cref="DuckerThreshold"/>.</summary>
    public const string DuckerThresholdCommand = "snd_duckerthreshold";

    /// <summary>`snd_disable_mixer_duck`, default 0: on, a voice line does not turn the map's ambience down (B1019).</summary>
    public bool DisableMixerDuck { get; init; } = (int)EngineConVars.ByName(DisableMixerDuckCommand).Number != 0;

    /// <summary>`snd_mixahead`, default 0.1: how many seconds of sound are painted ahead of the speaker (D304).</summary>
    public float MixAhead { get; init; } = EngineConVars.ByName(MixAheadCommand).Number;

    /// <summary>Command name for <see cref="MixAhead"/>.</summary>
    public const string MixAheadCommand = "snd_mixahead";

    /// <summary>`snd_mix_async`: the sound is painted on a thread of its own. On, where TF2's default is 0 (D304, docs/ABOVE-VALVE.md).</summary>
    public bool MixAsync { get; init; } = true;

    /// <summary>Command name for <see cref="MixAsync"/>.</summary>
    public const string MixAsyncCommand = "snd_mix_async";

    /// <summary>`dsp_off`, default 0: on, no room has an echo and the water does not muffle (B1020).</summary>
    public bool RoomEffectOff { get; init; } = (int)EngineConVars.ByName(RoomEffectOffCommand).Number != 0;

    /// <summary>Command name for <see cref="RoomEffectOff"/>.</summary>
    public const string RoomEffectOffCommand = "dsp_off";

    /// <summary>`dsp_slow_cpu`, default 0: on, no room has an echo, and the water still muffles (B1020).</summary>
    public bool RoomEffectSlowCpu { get; init; } = (int)EngineConVars.ByName(RoomEffectSlowCpuCommand).Number != 0;

    /// <summary>Command name for <see cref="RoomEffectSlowCpu"/>.</summary>
    public const string RoomEffectSlowCpuCommand = "dsp_slow_cpu";

    /// <summary>`dsp_enhance_stereo`, default 0: on, each ear hears the room later the farther the wall on its side is (B1020).</summary>
    public bool RoomEffectStereo { get; init; } = (int)EngineConVars.ByName(RoomEffectStereoCommand).Number != 0;

    /// <summary>Command name for <see cref="RoomEffectStereo"/>.</summary>
    public const string RoomEffectStereoCommand = "dsp_enhance_stereo";

    /// <summary>`dsp_volume`, default 1: how loud the room is, until a soundscape starts, which puts it back to 1 (B1020).</summary>
    public float RoomEffectVolume { get; init; } = EngineConVars.ByName(RoomEffectVolumeCommand).Number;

    /// <summary>Command name for <see cref="RoomEffectVolume"/>.</summary>
    public const string RoomEffectVolumeCommand = "dsp_volume";

    /// <summary>`dsp_room`, default 0: the room's preset until a soundscape asks for one; 1 for the room as it is measured (B1020).</summary>
    public int RoomEffectRoom { get; init; } = (int)EngineConVars.ByName(RoomEffectRoomCommand).Number;

    /// <summary>Command name for <see cref="RoomEffectRoom"/>.</summary>
    public const string RoomEffectRoomCommand = "dsp_room";

    /// <summary>`room_type`, an older name of `dsp_room` (engine.dll `0x18003fa74`, B1020). Where a config has both, TF2 obeys whichever came last; the viewer obeys `dsp_room`.</summary>
    public const string RoomTypeCommand = "room_type";

    /// <summary>`dsp_water`, default 14: the preset of everything heard under water (B1020).</summary>
    public int RoomEffectWater { get; init; } = (int)EngineConVars.ByName(RoomEffectWaterCommand).Number;

    /// <summary>Command name for <see cref="RoomEffectWater"/>.</summary>
    public const string RoomEffectWaterCommand = "dsp_water";

    /// <summary>`dsp_spatial`, default 40: the preset each ear has for <see cref="RoomEffectStereo"/> (B1020).</summary>
    public int RoomEffectSpatial { get; init; } = (int)EngineConVars.ByName(RoomEffectSpatialCommand).Number;

    /// <summary>Command name for <see cref="RoomEffectSpatial"/>.</summary>
    public const string RoomEffectSpatialCommand = "dsp_spatial";

    /// <summary>`dsp_player`, default 0: a preset for everything heard but music, until a soundscape or a recording sets it (B1020).</summary>
    public int RoomEffectPlayer { get; init; } = (int)EngineConVars.ByName(RoomEffectPlayerCommand).Number;

    /// <summary>Command name for <see cref="RoomEffectPlayer"/>.</summary>
    public const string RoomEffectPlayerCommand = "dsp_player";

    /// <summary>Command name for <see cref="DisableMixerDuck"/>.</summary>
    public const string DisableMixerDuckCommand = "snd_disable_mixer_duck";

    /// <summary>
    /// The watcher's own <c>cl_flipviewmodels</c>, default 0 (`c_baseviewmodel.cpp:44`), B515. It decides only
    /// when no spectated player's preference applies — a point-of-view recording whose recorder is not observing.
    /// </summary>
    public bool FlipViewModels { get; init; }

    /// <summary>Command name for <see cref="FlipViewModels"/>.</summary>
    public const string FlipViewModelsCommand = "cl_flipviewmodels";

    /// <summary>
    /// The watcher's <c>tf_use_min_viewmodels</c>, default 0 and archived (`tf_viewmodel.cpp:125`), B525: each weapon
    /// drawn at its item's <c>min_viewmodel_offset</c> from the eye (<see cref="MinViewmodel"/>).
    /// </summary>
    public bool UseMinViewmodels { get; init; }

    /// <summary>Command name for <see cref="UseMinViewmodels"/>.</summary>
    public const string UseMinViewmodelsCommand = "tf_use_min_viewmodels";

    /// <summary>
    /// The watcher's <c>spec_autodirector</c>, default 1 (`hltvcamera.cpp:25`), B535: 0 makes a SourceTV chase camera's
    /// angles the watcher's own, held from when the target was chosen (<see cref="SpectatorView.AutoDirector"/>).
    /// </summary>
    public bool AutoDirector { get; init; } = true;

    /// <summary>Command name for <see cref="AutoDirector"/>.</summary>
    public const string AutoDirectorCommand = "spec_autodirector";

    /// <summary>
    /// <c>mat_disable_bloom</c>, default 0 (`viewpostprocess.cpp:57`): no bloom pass at all. One of three switches
    /// the golden comparison isolates a term with (B161) — Valve's names, so one line pins TF2 and the viewer alike.
    /// </summary>
    public bool DisableBloom { get; init; }

    /// <summary>Command name for <see cref="DisableBloom"/>.</summary>
    public const string DisableBloomCommand = "mat_disable_bloom";

    /// <summary>
    /// <c>mat_colorcorrection</c>: whether a map's color tables are applied (B1253). ON, as in TF2 on any machine of DirectX 9 or
    /// more: its built-in value is 0 and the game's own `bin/dxsupport.cfg` sets 1 at levels 90, 95 and 98, 0 below.
    /// </summary>
    public bool ColorCorrects { get; init; } = true;

    /// <summary>Command name for <see cref="ColorCorrects"/>.</summary>
    public const string ColorCorrectsCommand = "mat_colorcorrection";

    /// <summary>
    /// <c>r_lightmap_bicubic</c>: every lightmap sample through `LightMapSample`'s bicubic branch
    /// (`common_lightmappedgeneric_fxc.h:195-224`) rather than bilinear (B679); ON, as in TF2 on a machine with DirectX 9.5.
    /// </summary>
    /// <remarks>
    /// The ConVar's own default is 0 (`lightmappedgeneric_dx9_helper.cpp:24`), but the client sets it to 1 on a first start where the card has DirectX 9.5
    /// or later (`cdll_client_int.cpp:1187-1195`), and the viewer needs a newer one than that. TF2 keeps it with its video settings in the registry
    /// (`engine.dll` of 2026-12-23, `0x1800f9fe0`), not in `config.cfg`. A config's own value wins (B1084).
    /// </remarks>
    public bool BicubicLightmap { get; init; } = true;

    /// <summary>Command name for <see cref="BicubicLightmap"/>.</summary>
    public const string BicubicLightmapCommand = "r_lightmap_bicubic";

    /// <summary>
    /// <c>mat_picmip</c> (`materialsystem.dll` `0x180001bb0`, from -10 to 4): how many sizes smaller every texture is than the one its file
    /// asks for, or below 0 how many larger, until a side has the file's size (B1262).
    /// </summary>
    /// <remarks>
    /// TF2's default is 0, at which 1,956 of its own textures are smaller than their files hold. **Null where nobody states it, and every texture is then whole**,
    /// since defaults here are the highest quality. That is no value of TF2's: its lowest, -10, still leaves a level out of 67 textures whose file asks for another shape
    /// than it has. *Not written to the viewer's own file*: a value lives in the user's TF2 config, as the other ConVars of the game with no menu item.
    /// </remarks>
    public int? PicMip { get; init; }

    /// <summary>Command name for <see cref="PicMip"/>.</summary>
    public const string PicMipCommand = "mat_picmip";

    /// <summary><c>mat_filterlightmaps</c>, 1 by default (`materialsystem.dll` `0x180001690`): lightmaps blended between their luxels, or each luxel a square (B1084).</summary>
    public bool FilterLightmaps { get; init; } = true;

    /// <summary>Command name for <see cref="FilterLightmaps"/>.</summary>
    public const string FilterLightmapsCommand = "mat_filterlightmaps";

    /// <summary>
    /// <c>r_glint_alwaysdraw</c>, default 0, flags 0 (<c>studiorender.dll</c>'s ConVar at <c>0x180001060</c>): an eye's
    /// glint is drawn however few pixels wide it is (<c>0x18001e071</c>, B725).
    /// </summary>
    public bool GlintAlwaysDraw { get; init; }

    /// <summary>Command name for <see cref="GlintAlwaysDraw"/>.</summary>
    public const string GlintAlwaysDrawCommand = "r_glint_alwaysdraw";

    /// <summary>
    /// <c>r_glint_procedural</c>, default 0, flags 0: an eye's glint is made by the CPU regenerator rather than the GPU pass
    /// (<c>0x18001e0ad</c>, B725).
    /// </summary>
    public bool GlintProcedural { get; init; }

    /// <summary>Command name for <see cref="GlintProcedural"/>.</summary>
    public const string GlintProceduralCommand = "r_glint_procedural";

    /// <summary>The two glint cvars, as the device takes them.</summary>
    public GlintSwitches EyeGlint => new(GlintAlwaysDraw, GlintProcedural);

    /// <summary>
    /// <c>mat_bumpmap</c>, default 1 (TF2's <c>cvarlist.log</c>; its shipped <c>low.cfg</c> sets 0): off, no material reads
    /// its bump map and a skin-shader model takes the generic path (`vertexlitgeneric_dx9_helper.cpp:1515`, B720).
    /// </summary>
    public bool BumpMap { get; init; } = true;

    /// <summary>Command name for <see cref="BumpMap"/>.</summary>
    public const string BumpMapCommand = "mat_bumpmap";

    /// <summary>
    /// <c>mat_force_tonemap_scale</c>, default 0 (`viewpostprocess.cpp:1128`): above zero, `SetToneMapScale` resets
    /// the tone-map scale to exactly this every frame and auto-exposure is not consulted (`:1143-1148`).
    /// </summary>
    public float ForceToneMapScale { get; init; }

    /// <summary>Command name for <see cref="ForceToneMapScale"/>.</summary>
    public const string ForceToneMapScaleCommand = "mat_force_tonemap_scale";

    /// <summary>
    /// <c>r_shader_srgb</c>, default 0 (<c>shaderapidx9.dll</c>, registered at <c>0x180001120</c>): "-1 = use hardware caps. 0 =
    /// use hardware srgb. 1 = use shader srgb(software lookup)". Here only the height-fog colour's curve reads it.
    /// **Stored as given, unclamped**, as the ConVar has no bounds (registered through the four-argument constructor,
    /// <c>0x18003ed80</c>); any value but 0 and 1 takes shaderapi's caps branch, as -1 does.
    /// </summary>
    public int ShaderSrgb { get; init; }

    /// <summary>Command name for <see cref="ShaderSrgb"/>.</summary>
    public const string ShaderSrgbCommand = "r_shader_srgb";

    /// <summary>
    /// <c>mat_hdr_level</c>, default 2 (`shaderapidx9.dll 0x18007e700`), B537: below 2 a map is drawn from its LDR
    /// lighting with no tone mapping, as TF2 draws it for a config that says so (<see cref="Content.Bsp.BspHdr"/>).
    /// Read when a map loads.
    /// </summary>
    public int HdrLevel { get; init; } = Content.Bsp.BspHdr.DefaultMatHdrLevel;

    /// <summary>Command name for <see cref="HdrLevel"/>.</summary>
    public const string HdrLevelCommand = "mat_hdr_level";

    /// <summary>
    /// <c>mat_specular</c>, default 1: cubemap reflections. Off undefines the envmap in two params passes, beside a base
    /// texture only (`lightmappedgeneric_dx9_helper.cpp:166-170`, `vertexlitgeneric_dx9_helper.cpp:214-218`; B720 part 5).
    /// Read from a config or the command line; it was a menu item only (B521).
    /// </summary>
    public bool Specular { get; init; } = true;

    /// <summary>Command name for <see cref="Specular"/>.</summary>
    public const string SpecularCommand = "mat_specular";

    /// <summary>
    /// <c>mat_fullbright</c>, default 0: 1 draws no lighting, 2 the lighting alone. Anything else is 0.
    /// </summary>
    public int Fullbright { get; init; }

    /// <summary>Command name for <see cref="Fullbright"/>.</summary>
    public const string FullbrightCommand = "mat_fullbright";

    /// <summary>
    /// <c>r_dopixelvisibility</c>, default 1 (`c_pixel_visibility.cpp:24`): whether a glow's occlusion is counted by the
    /// device. At 0 the engine asks a line of sight instead (`:567-570`), latched when the level loads (`:522`).
    /// </summary>
    public bool DoPixelVisibility { get; init; } = true;

    /// <summary>Command name for <see cref="DoPixelVisibility"/>.</summary>
    public const string DoPixelVisibilityCommand = "r_dopixelvisibility";

    /// <summary><c>cl_drawhud</c>, default 1 (`hud.cpp`, "Enable the rendering of the hud").</summary>
    public bool DrawHud { get; init; } = true;

    /// <summary>Command name for <see cref="DrawHud"/>.</summary>
    public const string DrawHudCommand = "cl_drawhud";

    /// <summary>
    /// Whether the local medic's beam is the `_targeted` one — <c>hud_medichealtargetmarker</c>, default <c>"1"</c>
    /// since 2026-12-15 (`tf_weapon_medigun.cpp:205`, B1372), read by `CWeaponMedigun::UpdateEffects` for the local player's own beam only.
    /// </summary>
    public bool HealTargetMarker { get; init; } = true;

    /// <summary>The crosshair's cvars, at TF2's defaults until a config says otherwise.</summary>
    public CrosshairSettings Crosshair { get; init; } = new();

    /// <summary>Every declared client ConVar this file or a <c>+name value</c> launch option set, as written.</summary>
    /// <remarks>Read through the HUD's ConVar lookup, which falls back to Valve's default (<c>EngineConVars</c>).</remarks>
    public ConVarValues ConVars { get; init; } = ConVarValues.None;

    /// <summary>`demo_fov_override`, in degrees; zero for none, and by default <see cref="PlayerFov.WideUnlessZoomed"/> (D310).</summary>
    /// <remarks>
    /// **Settable because the game lets a player set it, which is the whole rule** (D69,
    /// <c>docs/findings/13-settings-parity.md</c>). The owner's point when this came up: *"that is
    /// exactly why i want our settings to be settable from a config file, it makes changing them and
    /// changing defaults free"*.
    ///
    /// **Stored as set and clamped where it is used**, as the engine stores the cvar and clamps inside `GetFOV`
    /// (`PlayerFov.Get`). Zero turns it off, and then the view is the recorded player's own: `m_iFOV` while zoomed, else
    /// `m_iDefaultFOV` (D194). `fov_desired` is not read — it is userinfo the server turns into `m_iDefaultFOV`, and
    /// playback has no server.
    /// </remarks>
    public float DemoFovOverride { get; init; } = PlayerFov.WideUnlessZoomed;

    /// <summary>Whether to present in step with the display's refresh.</summary>
    /// <remarks>
    /// **Off by default, deliberately.** It adds latency, and a machine whose driver disables it
    /// globally will ignore the request anyway — so a default of on would be a setting that
    /// silently does nothing on the machine this was built on. The frame limit above is the
    /// mechanism that actually holds.
    /// </remarks>
    public bool VerticalSync { get; init; }

    /// <summary>Where the settings file lives.</summary>
    /// <remarks><see cref="PathVariable"/> moves it — a test seam, so a UI test never reads or writes the owner's file.</remarks>
    public static string Path =>
        Environment.GetEnvironmentVariable(PathVariable) is { Length: > 0 } moved
            ? moved
            : System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Tf2DemoSalvage",
                "settings.cfg");

    /// <summary>TEST SEAM (D210): a settings file to use instead of the user's. Not a user setting.</summary>
    public const string PathVariable = "TF2VIEW_SETTINGS";

    /// <summary>Reads the settings, or returns defaults.</summary>
    /// <param name="path">File to read; defaults to <see cref="Path"/>.</param>
    /// <returns>The settings.</returns>
    public static ViewerSettings Load(string? path = null)
    {
        string file = path ?? Path;

        try
        {
            // Every byte kept (B823 review 1, Fable): a ConVar value can hold a lone byte, saved below as itself.
            return File.Exists(file) ? Parse(Text(Content.Assets.FileLimits.ReadAllBytes(file, Content.Assets.FileLimits.Text))) : new ViewerSettings();
        }
        catch (Exception failure) when (
            failure is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            // Deliberately silent. See the remarks on the type: a settings file that cannot be
            // read must not stop the viewer opening a demo. It is said when a choice is not saved over it.
            return new ViewerSettings { Unread = failure.Message };
        }
    }

    /// <summary>Why the settings file could not be read, or null: what it holds is not known, so nothing is written over it (B1046).</summary>
    internal string? Unread { get; init; }

    /// <summary>Whether a command is a cheat ConVar (B718).</summary>
    /// <param name="command">The command's name.</param>
    /// <returns>True for a declared ConVar flagged <c>FCVAR_CHEAT</c>.</returns>
    /// <remarks>A typed name, so found in any case as the console finds it (B791 review 9; <see cref="EngineConVars.TryByConsoleName"/>).</remarks>
    public static bool IsCheat(string command) => EngineConVars.TryByConsoleName(command, out EngineConVar? declared) && declared.Cheat;

    /// <summary>Parses config text.</summary>
    /// <param name="text">The file's contents.</param>
    /// <param name="onto">Settings to layer onto, or null to start from the defaults.</param>
    /// <returns>The settings, with defaults for anything absent or unreadable.</returns>
    /// <remarks>
    /// A value that is not a number keeps the default rather than failing the whole file, for the
    /// same reason an unknown command is ignored: one bad line must not cost every other setting.
    /// </remarks>
    public static ViewerSettings Parse(string? text, ViewerSettings? onto = null)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);

        foreach (string line in (text ?? string.Empty).Split('\n'))
        {
            ReadOnlySpan<char> content = line.AsSpan();

            // **A `//` is a comment only outside quotes** (B824 review 3, Sonnet, Fable): the command buffer toggles on every
            // `"` and counts `//` only outside quotes (`commandbuffer.cpp:174-189`), and a quoted string runs to its closing
            // quote (`utlbuffer.cpp:1242-1326`), so `cl_screenshot_folder "//nas/shots"` is that folder, not an empty one.
            bool quoted = false;

            for (int at = 0; at + 1 < content.Length; at++)
            {
                if (content[at] == '"')
                {
                    quoted = !quoted;
                }
                else if (!quoted && content[at] == '/' && content[at + 1] == '/')
                {
                    content = content[..at];
                    break;
                }
            }

            content = content.Trim();

            if (content.IsEmpty)
            {
                continue;
            }

            int space = content.IndexOfAny(' ', '\t');

            if (space <= 0)
            {
                continue;
            }

            // Quotes around a value are accepted and stripped, as Source accepts them.
            values[content[..space].ToString()] = content[(space + 1)..].Trim().Trim('"').ToString();
        }

        return Apply(values, onto);
    }

    /// <summary>Settings with each named value applied over them, as a parsed config's lines are.</summary>
    /// <param name="values">Each command's value, by name, already read from its line.</param>
    /// <param name="onto">Settings to layer onto, or null to start from the defaults.</param>
    /// <returns>The settings.</returns>
    private static ViewerSettings Apply(Dictionary<string, string> values, ViewerSettings? onto)
    {
        // **Defaults unless the caller supplies something to layer onto.** A config file starts from
        // defaults; a `+command value` on the command line starts from whatever the config already
        // said, so that passing one setting at startup does not silently reset every other.
        ViewerSettings settings = onto ?? new ViewerSettings();

        if (Read(values, FullScreenModeCommand) is { } mode && Enum.IsDefined((FullScreenMode)mode))
        {
            settings = settings with { FullScreenMode = (FullScreenMode)mode };
        }

        if (Read(values, TextureQualityCommand) is { } quality &&
            Enum.IsDefined((TextureQuality)quality))
        {
            settings = settings with { TextureQuality = (TextureQuality)quality };
        }

        // **Negative is ignored rather than obeyed.** A hand-edited file can say anything, and a
        // negative budget makes every frame overdue - which is not "uncapped", it is a cap that
        // looks broken. Zero is the way to say uncapped and is accepted.
        if (Read(values, FrameRateLimitCommand) is { } limit && limit >= 0)
        {
            settings = settings with { FrameRateLimit = limit };
        }

        // Negative is ignored for the same reason as above: it is not "no sleep", it is nonsense.
        // Zero IS meaningful here and means render at full rate unfocused, as this used to.
        if (Read(values, NoFocusSleepCommand) is { } noFocus && noFocus >= 0)
        {
            settings = settings with { NoFocusSleep = noFocus };
        }

        // **`viewmodel_fov_demo` is read AFTER `viewmodel_fov` and wins, because that is the order
        // the engine resolves them in** (B166). `GetViewModelFOV` returns the demo convar whenever a
        // demo is playing and never consults the other one, so a config setting both must land on
        // the demo value here as it would in game.
        //
        // **Clamped rather than refused, which is what a ConVar with bounds does.** A config asking
        // for 500 gets 179.9 in the game and gets 179.9 here; refusing it would be this viewer
        // disagreeing with the file it was handed.
        //
        // **The bounds are the HARD pair, not the competitive one.** `viewmodel_fov` is declared
        // with four — `true, 0.1, true, 179.9, true, 54, true, 70` — and this used to clamp to
        // 54..70, which turned the owner's stored 0.1 into 54. That produced the right number by the
        // wrong route, since 54 is also `viewmodel_fov_demo`'s default.
        if (ReadNumber(values, ViewmodelFieldOfViewCommand) is { } viewmodelFov)
        {
            settings = settings with
            {
                ViewmodelFieldOfView = Math.Clamp(
                    viewmodelFov,
                    SmallestDemoViewmodelFieldOfView,
                    LargestDemoViewmodelFieldOfView),
            };
        }

        if (ReadNumber(values, DemoViewmodelFieldOfViewCommand) is { } demoViewmodelFov)
        {
            settings = settings with
            {
                ViewmodelFieldOfView = Math.Clamp(
                    demoViewmodelFov,
                    SmallestDemoViewmodelFieldOfView,
                    LargestDemoViewmodelFieldOfView),
            };
        }

        // **`r_drawviewmodel`, the switch that decides whether there is a viewmodel at all** (B166).
        // Read as a number because that is how a Source config writes a boolean convar.
        if (Read(values, DrawViewmodelCommand) is { } drawViewmodel)
        {
            settings = settings with { DrawViewmodel = drawViewmodel != 0 };
        }

        if (Read(values, LightAverageCommand) is { } lightAverage)
        {
            settings = settings with { LightAverage = lightAverage != 0 };
        }

        if (ReadNumber(values, LightInterpCommand) is { } lightInterp)
        {
            settings = settings with { LightInterp = lightInterp };
        }

        if (Read(values, AmbientBoostCommand) is { } ambientBoost)
        {
            settings = settings with { AmbientBoost = settings.AmbientBoost with { Enabled = ambientBoost != 0 } };
        }

        if (ReadNumber(values, AmbientMinCommand) is { } ambientMin)
        {
            settings = settings with { AmbientBoost = settings.AmbientBoost with { Minimum = ambientMin } };
        }

        if (ReadNumber(values, AmbientFractionCommand) is { } ambientFraction)
        {
            settings = settings with { AmbientBoost = settings.AmbientBoost with { Fraction = ambientFraction } };
        }

        if (Read(values, WorldLightsCommand) is { } worldLights)
        {
            settings = settings with { WorldLights = worldLights };
        }

        if (Read(values, PortalsOpenAllCommand) is { } portalsOpenAll)
        {
            settings = settings with { PortalsOpenAll = portalsOpenAll != 0 };
        }

        if (Read(values, OcclusionCommand) is { } occlusion)
        {
            settings = settings with { Occlusion = settings.Occlusion with { Enabled = occlusion != 0 } };
        }

        if (ReadNumber(values, OccludeeMaxAreaCommand) is { } occludeeMaxArea)
        {
            settings = settings with { Occlusion = settings.Occlusion with { MaxOccludeeArea = occludeeMaxArea } };
        }

        if (ReadNumber(values, OccluderMinAreaCommand) is { } occluderMinArea)
        {
            settings = settings with { Occlusion = settings.Occlusion with { MinOccluderArea = occluderMinArea } };
        }

        if (Read(values, OccluderMinCountCommand) is { } occluderMinCount)
        {
            settings = settings with { Occlusion = settings.Occlusion with { MinOccluders = occluderMinCount } };
        }

        // **`mat_phong`, read the same way and for the same reason** — a Source config writes a
        // boolean convar as a number, and plenty of real configs carry `mat_phong 0` for
        // performance. Ignoring it would be D69's exact failure: a pasted config that silently does
        // less than it says.
        if (Read(values, PhongCommand) is { } phong)
        {
            settings = settings with { Phong = phong != 0 };
        }

        if (Read(values, DrawMonitorsCommand) is { } monitors)
        {
            settings = settings with { DrawMonitors = monitors != 0 };
        }

        // Clamped to the declaration, as `ConVar::ClampValue` stores an out-of-range set (convar.cpp:891, :897).
        if (ReadNumber(values, VolumeCommand) is { } volume)
        {
            EngineConVar declared = EngineConVars.ByName(VolumeCommand);
            settings = settings with { Volume = Math.Clamp(volume, declared.Min!.Value, declared.Max!.Value) };
        }

        if (ReadNumber(values, VoiceScaleCommand) is { } voiceScale)
        {
            settings = settings with { VoiceScale = voiceScale };
        }

        if (Read(values, VoiceEnableCommand) is { } voiceEnable)
        {
            settings = settings with { VoiceEnable = voiceEnable != 0 };
        }

        if (ReadNumber(values, MusicVolumeCommand) is { } music)
        {
            EngineConVar declared = EngineConVars.ByName(MusicVolumeCommand);
            settings = settings with { MusicVolume = Math.Clamp(music, declared.Min!.Value, declared.Max!.Value) };
        }

        if (Read(values, SurroundSpeakersCommand) is { } speakers)
        {
            settings = settings with { SurroundSpeakers = speakers };
        }

        if (Read(values, VoiceStealCommand) is { } steal)
        {
            settings = settings with { VoiceSteal = steal };
        }

        if (ReadNumber(values, DelaySoundShiftCommand) is { } shift)
        {
            settings = settings with { DelaySoundShift = shift };
        }

        if (Read(values, MuteLoseFocusCommand) is { } mute)
        {
            settings = settings with { MuteLoseFocus = mute != 0 };
        }

        if (Read(values, DuckingOffCommand) is { } duckingOff)
        {
            settings = settings with { DuckingOff = duckingOff != 0 };
        }

        if (ReadNumber(values, DuckToVolumeCommand) is { } duckTo)
        {
            settings = settings with { DuckToVolume = duckTo };
        }

        if (ReadNumber(values, DuckerAttackTimeCommand) is { } attack)
        {
            settings = settings with { DuckerAttackTime = attack };
        }

        if (ReadNumber(values, DuckerReleaseTimeCommand) is { } release)
        {
            settings = settings with { DuckerReleaseTime = release };
        }

        if (ReadNumber(values, DuckerThresholdCommand) is { } threshold)
        {
            settings = settings with { DuckerThreshold = threshold };
        }

        if (Read(values, DisableMixerDuckCommand) is { } mixerDuckOff)
        {
            settings = settings with { DisableMixerDuck = mixerDuckOff != 0 };
        }

        if (ReadNumber(values, MixAheadCommand) is { } mixAhead)
        {
            settings = settings with { MixAhead = mixAhead };
        }

        if (Read(values, MixAsyncCommand) is { } mixAsync)
        {
            settings = settings with { MixAsync = mixAsync != 0 };
        }

        if (Read(values, RoomEffectOffCommand) is { } roomOff)
        {
            settings = settings with { RoomEffectOff = roomOff != 0 };
        }

        if (Read(values, RoomEffectSlowCpuCommand) is { } slowCpu)
        {
            settings = settings with { RoomEffectSlowCpu = slowCpu != 0 };
        }

        if (Read(values, RoomEffectStereoCommand) is { } roomStereo)
        {
            settings = settings with { RoomEffectStereo = roomStereo != 0 };
        }

        if (ReadNumber(values, RoomEffectVolumeCommand) is { } roomVolume)
        {
            settings = settings with { RoomEffectVolume = roomVolume };
        }

        settings = settings with
        {
            RoomEffectRoom = Read(values, RoomEffectRoomCommand) ?? Read(values, RoomTypeCommand) ?? settings.RoomEffectRoom,
            RoomEffectWater = Read(values, RoomEffectWaterCommand) ?? settings.RoomEffectWater,
            RoomEffectSpatial = Read(values, RoomEffectSpatialCommand) ?? settings.RoomEffectSpatial,
            RoomEffectPlayer = Read(values, RoomEffectPlayerCommand) ?? settings.RoomEffectPlayer,
        };

        if (Read(values, FlipViewModelsCommand) is { } flip)
        {
            settings = settings with { FlipViewModels = flip != 0 };
        }

        if (Read(values, UseMinViewmodelsCommand) is { } minimized)
        {
            settings = settings with { UseMinViewmodels = minimized != 0 };
        }

        if (Read(values, HdrLevelCommand) is { } hdrLevel)
        {
            settings = settings with { HdrLevel = hdrLevel };
        }

        if (Read(values, AutoDirectorCommand) is { } directed)
        {
            settings = settings with { AutoDirector = directed != 0 };
        }

        if (Read(values, DisableBloomCommand) is { } noBloom)
        {
            settings = settings with { DisableBloom = noBloom != 0 };
        }

        if (Read(values, ColorCorrectsCommand) is { } corrects)
        {
            settings = settings with { ColorCorrects = corrects != 0 };
        }

        if (Read(values, BicubicLightmapCommand) is { } bicubic)
        {
            settings = settings with { BicubicLightmap = bicubic != 0 };
        }

        if (Read(values, PicMipCommand) is { } picmip)
        {
            settings = settings with { PicMip = Math.Clamp(picmip, VtfTexture.LowestPicmip, VtfTexture.HighestPicmip) };
        }

        if (Read(values, FilterLightmapsCommand) is { } filterLightmaps)
        {
            settings = settings with { FilterLightmaps = filterLightmaps != 0 };
        }

        if (Read(values, GlintAlwaysDrawCommand) is { } alwaysDraw)
        {
            settings = settings with { GlintAlwaysDraw = alwaysDraw != 0 };
        }

        if (Read(values, GlintProceduralCommand) is { } procedural)
        {
            settings = settings with { GlintProcedural = procedural != 0 };
        }

        if (Read(values, BumpMapCommand) is { } bumpMap)
        {
            settings = settings with { BumpMap = bumpMap != 0 };
        }

        if (ReadNumber(values, ForceToneMapScaleCommand) is { } forcedScale)
        {
            settings = settings with { ForceToneMapScale = forcedScale };
        }

        if (Read(values, ShaderSrgbCommand) is { } shaderSrgb)
        {
            settings = settings with { ShaderSrgb = shaderSrgb };
        }

        if (Read(values, SpecularCommand) is { } specular)
        {
            settings = settings with { Specular = specular != 0 };
        }

        if (Read(values, FullbrightCommand) is { } fullbright)
        {
            settings = settings with { Fullbright = fullbright is 1 or 2 ? fullbright : 0 };
        }

        if (Read(values, DoPixelVisibilityCommand) is { } pixelVisibility)
        {
            settings = settings with { DoPixelVisibility = pixelVisibility != 0 };
        }

        if (Read(values, DrawHudCommand) is { } drawHud)
        {
            settings = settings with { DrawHud = drawHud != 0 };
        }

        if (Read(values, HealTargetMarkerCommand) is { } marker)
        {
            settings = settings with { HealTargetMarker = marker != 0 };
        }

        // **The crosshair's cvars, from the user's own config** (D69): colour, scale, a custom file, and the two switches.
        // Read, not written, like `mat_phong` — they belong to the config that set them.
        CrosshairSettings crosshair = settings.Crosshair;

        settings = settings with
        {
            Crosshair = crosshair with
            {
                Enabled = Read(values, "crosshair") ?? crosshair.Enabled,
                Observer = Read(values, "cl_observercrosshair") ?? crosshair.Observer,
                Red = Read(values, "cl_crosshair_red") ?? crosshair.Red,
                Green = Read(values, "cl_crosshair_green") ?? crosshair.Green,
                Blue = Read(values, "cl_crosshair_blue") ?? crosshair.Blue,
                Scale = ReadNumber(values, "cl_crosshair_scale") ?? crosshair.Scale,
                File = values.GetValueOrDefault("cl_crosshair_file") ?? crosshair.File,
                NoCrosshairOnScopeZoom = Read(values, "tf_hud_no_crosshair_on_scope_zoom") ?? crosshair.NoCrosshairOnScopeZoom,
            },
        };

        // **Every declared client ConVar, kept as written** for the HUD's lookup; a replicated one is the server's.
        Dictionary<string, string>? conVars = null;

        foreach ((string name, string value) in values)
        {
            // A typed name, found in any case and kept under the ConVar's own (B791 review 9).
            if (EngineConVars.TryByConsoleName(name, out EngineConVar? declared) && !declared.Replicated)
            {
                conVars ??= new(settings.ConVars, StringComparer.OrdinalIgnoreCase);
                conVars[declared.Name] = value;
            }
        }

        if (conVars is not null)
        {
            settings = settings with { ConVars = new ConVarValues(conVars) };
        }

        // `demo_fov_override` as set, zero included: `GetFOV` clamps it only once it is above zero (`c_baseplayer.cpp:2438`).
        if (ReadNumber(values, DemoFieldOfViewCommand) is { } demoFov)
        {
            settings = settings with { DemoFovOverride = demoFov };
        }

        // **A string, so it is read from the dictionary rather than through Read.** Every other
        // setting here is a number and the helpers only parse numbers; a path is neither numeric
        // nor bounded, and the only thing to do with it is take it as written.
        if (values.TryGetValue(ScreenshotFolderCommand, out string? folder) &&
            !string.IsNullOrWhiteSpace(folder))
        {
            settings = settings with { ScreenshotFolder = folder };
        }

        if (values.TryGetValue(ChosenHudCommand, out string? hud) &&
            !string.IsNullOrWhiteSpace(hud))
        {
            settings = settings with { ChosenHud = hud };
        }

        if (values.TryGetValue(GameFolderCommand, out string? game) &&
            !string.IsNullOrWhiteSpace(game))
        {
            settings = settings with { GameFolder = game };
        }

        if (values.TryGetValue(OldGameFolderCommand, out string? oldGame) &&
            !string.IsNullOrWhiteSpace(oldGame))
        {
            settings = settings with { OldGameFolder = oldGame };
        }

        if (Read(values, AskForGameFolderCommand) is { } ask)
        {
            settings = settings with { AskForGameFolder = ask != 0 };
        }

        // An empty one goes back to the map's own, so a console can undo what it set.
        if (values.TryGetValue(SkyboxCommand, out string? skybox))
        {
            settings = settings with { Skybox = string.IsNullOrWhiteSpace(skybox) ? null : skybox.Trim() };
        }

        if (Read(values, DarkWindowCommand) is { } dark)
        {
            settings = settings with { DarkWindow = dark != 0 };
        }

        if (Read(values, PlaylistWidthCommand) is { } width)
        {
            settings = settings with { PlaylistWidth = Math.Clamp(width, NarrowestPlaylist, WidestPlaylist) };
        }

        if (Read(values, VerticalSyncCommand) is { } sync)
        {
            settings = settings with { VerticalSync = sync != 0 };
        }

        // **Normalised the way the panel reads it, which is not the way a range check would.**
        // `ShouldDraw` tests `cl_showfps.GetInt()` for TRUTH and `Paint` then asks `== 2`, so in
        // the game every non-zero value that is not 2 — including a negative one — draws the
        // unsmoothed meter. Reproduced rather than tightened: rejecting `cl_showfps 3` would be
        // this viewer disagreeing with a config the game accepts, and the whole point of taking
        // Valve's name is that the same line means the same thing (D79).
        // Clamped rather than refused, as a ConVar with bounds is: `developer 9` in a config from
        // somewhere else should turn the detail up, not be ignored.
        if (Read(values, DeveloperCommand) is { } developer)
        {
            settings = settings with { Developer = Math.Clamp(developer, 0, 2) };
        }

        if (Read(values, ShowFrameRateCommand) is { } meter)
        {
            settings = settings with
            {
                ShowFrameRate = meter switch
                {
                    0 => FrameRateMeterOff,
                    2 => 2,
                    _ => 1,
                },
            };
        }

        // **Kept as written rather than normalised to 0/1/2**, unlike `cl_showfps` above. The
        // engine reads this one with `GetInt()` and tests `> 0` then `== 2`, so `cl_showpos 3` is a
        // legal thing to type and shows the view; clamping it here would answer a config that says
        // 3 with a readout the game would not draw.
        if (Read(values, ShowPositionCommand) is { } position)
        {
            settings = settings with { ShowPosition = position };
        }

        // **Kept as written, like `cl_showpos` above and for the same reason.** The engine reads
        // this with `GetInt()` and tests it against 0 and against 2 (`viewrender.cpp:4845`), so the
        // meaningful values are 0, 1 and 2 — but any other integer behaves as "not 0 and not 2",
        // which is the same as 1. Clamping here would answer a config that says 3 differently from
        // the way TF2 answers it.
        if (Read(values, ThreeDimensionalSkyCommand) is { } sky)
        {
            settings = settings with { ThreeDimensionalSky = sky };
        }

        if (Read(values, MaterialQueueModeCommand) is { } queueMode)
        {
            settings = settings with { MaterialQueueMode = queueMode };
        }

        if (Read(values, ThreadedParticlesCommand) is { } threadedParticles)
        {
            settings = settings with { ThreadedParticles = threadedParticles != 0 };
        }

        if (Read(values, ThreadedBoneSetupCommand) is { } threadedBones)
        {
            settings = settings with { ThreadedBoneSetup = threadedBones != 0 };
        }

        if (Read(values, ShadowRenderToTextureCommand) is { } renderToTexture)
        {
            settings = settings with { ShadowRenderToTexture = renderToTexture != 0 };
        }

        if (Read(values, BlobbyShadowsCommand) is { } blobby)
        {
            settings = settings with { BlobbyShadows = blobby != 0 };
        }

        if (Read(values, ShadowsCommand) is { } shadows)
        {
            settings = settings with { Shadows = shadows != 0 };
        }

        if (Read(values, ShadowMaxRenderedCommand) is { } maxRendered)
        {
            settings = settings with { ShadowMaxRendered = maxRendered };
        }


        // **Zero is accepted and negative is not**, which is the same rule the frame rate limit
        // keeps and for the same reason: `low.cfg` ships `cl_detaildist 0` and it means "draw no
        // detail props", while a negative distance is not a shorter range — it is nonsense that
        // would make the fade's falloff divide the wrong way.
        if (ReadNumber(values, DetailDistanceCommand) is { } detailDistance &&
            detailDistance >= 0f)
        {
            settings = settings with { DetailDistance = detailDistance };
        }

        if (ReadNumber(values, DetailFadeCommand) is { } detailFade && detailFade >= 0f)
        {
            settings = settings with { DetailFade = detailFade };
        }

        // Any value, as a ConVar with no bounds takes it: the range setter makes sense of max below min (B717).
        if (ReadNumber(values, ScreenFadeMinSizeCommand) is { } screenFadeMin)
        {
            settings = settings with { ScreenFadeMinSize = screenFadeMin };
        }

        if (ReadNumber(values, ScreenFadeMaxSizeCommand) is { } screenFadeMax)
        {
            settings = settings with { ScreenFadeMaxSize = screenFadeMax };
        }

        if (Read(values, DecalsCommand) is { } decals)
        {
            settings = settings with { Decals = decals };
        }

        if (Read(values, MaxModelDecalCommand) is { } modelDecals)
        {
            settings = settings with { MaxModelDecals = modelDecals };
        }

        if (Read(values, ForceCorpseFadeCommand) is { } forceFade)
        {
            settings = settings with { ForceCorpseFade = forceFade != 0 };
        }

        if (Read(values, SprayDisableCommand) is { } noSprays)
        {
            settings = settings with { SpraysDisabled = noSprays != 0 };
        }

        // Bounded later, against the recording server's limits, exactly as the engine bounds them.
        settings = settings with
        {
            Interp = new ClientInterp(
                ReadNumber(values, InterpCommand) ?? settings.Interp.Interp,
                ReadNumber(values, InterpRatioCommand) ?? settings.Interp.Ratio,
                ReadNumber(values, UpdateRateCommand) ?? settings.Interp.UpdateRate,
                Read(values, InterpAllCommand) is { } all ? all != 0 : settings.Interp.All),
        };

        return settings;
    }

    /// <summary>These settings with one command's value applied, as a config line's is once read.</summary>
    /// <param name="name">The command's name.</param>
    /// <param name="value">Its value, as typed.</param>
    /// <returns>The settings with that command applied over them.</returns>
    /// <remarks>
    /// **The one route for a value set after the file** — a <c>+name value</c> launch option and a ConVar a bound key
    /// sets at run time both come here (D215), so a run-time <c>cl_showpos 1</c> means what the launch option does.
    ///
    /// **The value is applied whole, not re-parsed from a line** (B831): it arrives already read (the console's
    /// <c>ArgS</c>, a launch argument), and config text has no escapes, so quoting it into a line and parsing it back cut
    /// a value holding a <c>"</c> at that quote and then at a <c>//</c>: <c>x"//y"</c> was stored as <c>x</c>.
    /// </remarks>
    public ViewerSettings Set(string name, string value) =>
        Apply(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [name] = value }, onto: this);

    /// <summary>A ConVar's current value as the engine would hold its string, or null when these settings have none.</summary>
    /// <param name="name">The ConVar's name.</param>
    /// <returns>The value; for a ConVar this viewer implements, always one.</returns>
    /// <remarks>
    /// **The one copy (D215).** The console reads this for `toggle`, `incrementvar` and `multvar`, so a value the menu
    /// set is the value a key sees. The rule for the string: the one last WRITTEN (`Set`, the file, a launch option)
    /// while it still means the current setting, since the engine keeps a cvar's string as set (`toggle` compares it
    /// byte for byte); otherwise the setting rendered as the engine's `SetValue` would store it — `%d` for an int,
    /// `%f` for a float, 1 or 0 for a switch. So the menu's `cl_showpos` on reads "1", as `cl_showpos 1` would.
    /// </remarks>
    public string? ConVarText(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string? written = ConVars.GetValueOrDefault(name);

        if (Typed(name) is not { } typed)
        {
            return written;
        }

        // A value the cvar's declared bounds moved is stored as `"%f"` of the clamp (`convar.cpp:794-798`, B543),
        // by `ClampValue`'s own two tests (`:891`, `:897`), on `atof` of the string (`:792`, B823); every other value keeps
        // its string as written.
        if (written is not null && EngineConVars.TryByName(name, out EngineConVar? declared))
        {
            float asWritten = ConVarNumber.GetFloat(written);

            if (asWritten < declared.Min)
            {
                return EngineFloat(declared.Min.Value);
            }

            if (asWritten > declared.Max)
            {
                return EngineFloat(declared.Max.Value);
            }
        }

        if (written is not null)
        {
            return Set(name, written).Typed(name) == typed ? written : typed;
        }

        // **An untouched ConVar's string is its declared default** (B823 review 2, Sonnet, Fable): the engine keeps the
        // string it was registered with until something sets it, so a setting still at the declared default's value reads
        // that string — `0`, not `0.000000` — and `sv_cheats 0`'s revert changes no string and runs no callback
        // (`src/tier1/convar.cpp:844`). `toggle name 0 12` then matches the `0` too, as the engine's byte compare does.
        return EngineConVars.TryByName(name, out EngineConVar? registered) && Set(name, registered.Default).Typed(name) == typed
            ? registered.Default
            : typed;
    }

    /// <summary>A settings file's text: UTF-16 or UTF-32 by its mark, else UTF-8 with every byte kept.</summary>
    /// <remarks>
    /// **The UTF-16 and UTF-32 marks are read as `File.ReadAllText` read them** (B823 review 2, Fable): a file saved that
    /// way by an editor was otherwise nothing the parser knew, so the viewer started on defaults and its next save
    /// destroyed the file. UTF-32's little-endian mark begins with UTF-16's, so it is asked first.
    /// </remarks>
    private static string Text(byte[] bytes)
    {
        Encoding[] marked =
        [
            new UTF32Encoding(bigEndian: false, byteOrderMark: true),
            new UTF32Encoding(bigEndian: true, byteOrderMark: true),
            new UnicodeEncoding(bigEndian: false, byteOrderMark: true),
            new UnicodeEncoding(bigEndian: true, byteOrderMark: true),
        ];

        foreach (Encoding encoding in marked)
        {
            ReadOnlySpan<byte> mark = encoding.Preamble;

            if (bytes.AsSpan().StartsWith(mark))
            {
                return encoding.GetString(bytes, mark.Length, bytes.Length - mark.Length);
            }
        }

        return Tf2ConfigFiles.Decode(bytes);
    }

    /// <summary>A float as `"%f"` prints it: promoted to double, six places — 179.9f is "179.899994".</summary>
    private static string EngineFloat(float value) => ((double)value).ToString("F6", CultureInfo.InvariantCulture);


    /// <summary>A typed setting rendered as the engine's <c>SetValue</c> would store it, or null when none is kept.</summary>
    private string? Typed(string name) =>
        TypedRenderings.TryGetValue(name, out Func<ViewerSettings, string>? render) ? render(this) : null;

    /// <summary>
    /// Every ConVar this viewer keeps a typed setting for, keyed by its <see cref="EngineConVars"/> declaration.
    /// </summary>
    /// <remarks>
    /// **The names come from `EngineConVars.ByName`, which throws for an undeclared one**, so a ConVar added here but
    /// not declared there fails the type's initialisation and with it every test that touches these settings — the
    /// declaration (default, bounds) has one home, and nothing here can drift from it.
    /// </remarks>
    private static readonly Dictionary<string, Func<ViewerSettings, string>> TypedRenderings = Declared(
        (FrameRateLimitCommand, s => Int(s.FrameRateLimit)),
        (NoFocusSleepCommand, s => Int(s.NoFocusSleep)),
        (VerticalSyncCommand, s => Switch(s.VerticalSync)),
        (DeveloperCommand, s => Int(s.Developer)),
        (ShowFrameRateCommand, s => Int(s.ShowFrameRate)),
        (ShowPositionCommand, s => Int(s.ShowPosition)),
        (ThreeDimensionalSkyCommand, s => Int(s.ThreeDimensionalSky)),
        (MaterialQueueModeCommand, s => Int(s.MaterialQueueMode)),
        (ThreadedParticlesCommand, s => Switch(s.ThreadedParticles)),
        (ThreadedBoneSetupCommand, s => Switch(s.ThreadedBoneSetup)),
        (ShadowRenderToTextureCommand, s => Switch(s.ShadowRenderToTexture)),
        (BlobbyShadowsCommand, s => Switch(s.BlobbyShadows)),
        (ShadowsCommand, s => Switch(s.Shadows)),
        (ShadowMaxRenderedCommand, s => Int(s.ShadowMaxRendered)),
        (DetailDistanceCommand, s => EngineFloat(s.DetailDistance)),
        (DetailFadeCommand, s => EngineFloat(s.DetailFade)),
        (ScreenFadeMinSizeCommand, s => EngineFloat(s.ScreenFadeMinSize)),
        (ScreenFadeMaxSizeCommand, s => EngineFloat(s.ScreenFadeMaxSize)),
        (InterpCommand, s => EngineFloat(s.Interp.Interp)),
        (InterpRatioCommand, s => EngineFloat(s.Interp.Ratio)),
        (UpdateRateCommand, s => EngineFloat(s.Interp.UpdateRate)),
        (InterpAllCommand, s => Switch(s.Interp.All)),
        (ViewmodelFieldOfViewCommand, s => EngineFloat(s.ViewmodelFieldOfView)),
        (DemoViewmodelFieldOfViewCommand, s => EngineFloat(s.ViewmodelFieldOfView)),
        (DrawViewmodelCommand, s => Switch(s.DrawViewmodel)),
        (LightAverageCommand, s => Switch(s.LightAverage)),
        (LightInterpCommand, s => EngineFloat(s.LightInterp)),
        (WorldLightsCommand, s => Int(s.WorldLights)),
        (PortalsOpenAllCommand, s => Switch(s.PortalsOpenAll)),
        (OcclusionCommand, s => Switch(s.Occlusion.Enabled)),
        (OccludeeMaxAreaCommand, s => EngineFloat(s.Occlusion.MaxOccludeeArea)),
        (OccluderMinAreaCommand, s => EngineFloat(s.Occlusion.MinOccluderArea)),
        (OccluderMinCountCommand, s => Int(s.Occlusion.MinOccluders)),
        (AmbientBoostCommand, s => Switch(s.AmbientBoost.Enabled)),
        (AmbientMinCommand, s => EngineFloat(s.AmbientBoost.Minimum)),
        (AmbientFractionCommand, s => EngineFloat(s.AmbientBoost.Fraction)),
        (PhongCommand, s => Switch(s.Phong)),
        (DrawMonitorsCommand, s => Switch(s.DrawMonitors)),
        (VolumeCommand, s => EngineFloat(s.Volume)),
        (VoiceScaleCommand, s => EngineFloat(s.VoiceScale)),
        (VoiceEnableCommand, s => Switch(s.VoiceEnable)),
        (MusicVolumeCommand, s => EngineFloat(s.MusicVolume)),
        (SurroundSpeakersCommand, s => Int(s.SurroundSpeakers)),
        (VoiceStealCommand, s => Int(s.VoiceSteal)),
        (DelaySoundShiftCommand, s => EngineFloat(s.DelaySoundShift)),
        (MuteLoseFocusCommand, s => Switch(s.MuteLoseFocus)),
        (DuckingOffCommand, s => Switch(s.DuckingOff)),
        (DuckToVolumeCommand, s => EngineFloat(s.DuckToVolume)),
        (DuckerAttackTimeCommand, s => EngineFloat(s.DuckerAttackTime)),
        (DuckerReleaseTimeCommand, s => EngineFloat(s.DuckerReleaseTime)),
        (DuckerThresholdCommand, s => EngineFloat(s.DuckerThreshold)),
        (DisableMixerDuckCommand, s => Switch(s.DisableMixerDuck)),
        (MixAheadCommand, s => EngineFloat(s.MixAhead)),
        (MixAsyncCommand, s => Switch(s.MixAsync)),
        (RoomEffectOffCommand, s => Switch(s.RoomEffectOff)),
        (RoomEffectSlowCpuCommand, s => Switch(s.RoomEffectSlowCpu)),
        (RoomEffectStereoCommand, s => Switch(s.RoomEffectStereo)),
        (RoomEffectVolumeCommand, s => EngineFloat(s.RoomEffectVolume)),
        (RoomEffectRoomCommand, s => Int(s.RoomEffectRoom)),
        (RoomEffectWaterCommand, s => Int(s.RoomEffectWater)),
        (RoomEffectSpatialCommand, s => Int(s.RoomEffectSpatial)),
        (RoomEffectPlayerCommand, s => Int(s.RoomEffectPlayer)),
        (FlipViewModelsCommand, s => Switch(s.FlipViewModels)),
        (UseMinViewmodelsCommand, s => Switch(s.UseMinViewmodels)),
        (HdrLevelCommand, s => Int(s.HdrLevel)),
        (AutoDirectorCommand, s => Switch(s.AutoDirector)),
        (DisableBloomCommand, s => Switch(s.DisableBloom)),
        (ColorCorrectsCommand, s => Switch(s.ColorCorrects)),
        (BicubicLightmapCommand, s => Switch(s.BicubicLightmap)),
        (PicMipCommand, s => Int(s.PicMip ?? VtfTexture.LowestPicmip)),
        (FilterLightmapsCommand, s => Switch(s.FilterLightmaps)),
        (GlintAlwaysDrawCommand, s => Switch(s.GlintAlwaysDraw)),
        (GlintProceduralCommand, s => Switch(s.GlintProcedural)),
        (BumpMapCommand, s => Switch(s.BumpMap)),
        (ForceToneMapScaleCommand, s => EngineFloat(s.ForceToneMapScale)),
        (ShaderSrgbCommand, s => Int(s.ShaderSrgb)),
        (SpecularCommand, s => Switch(s.Specular)),
        (FullbrightCommand, s => Int(s.Fullbright)),
        (DoPixelVisibilityCommand, s => Switch(s.DoPixelVisibility)),
        (DrawHudCommand, s => Switch(s.DrawHud)),
        (HealTargetMarkerCommand, s => Switch(s.HealTargetMarker)),
        (DemoFieldOfViewCommand, s => EngineFloat(s.DemoFovOverride)),
        (DecalsCommand, s => Int(s.Decals)),
        (MaxModelDecalCommand, s => Int(s.MaxModelDecals)),
        (ForceCorpseFadeCommand, s => Switch(s.ForceCorpseFade)),
        (SprayDisableCommand, s => Switch(s.SpraysDisabled)),
        ("crosshair", s => Int(s.Crosshair.Enabled)),
        ("cl_observercrosshair", s => Int(s.Crosshair.Observer)),
        ("cl_crosshair_red", s => Int(s.Crosshair.Red)),
        ("cl_crosshair_green", s => Int(s.Crosshair.Green)),
        ("cl_crosshair_blue", s => Int(s.Crosshair.Blue)),
        ("cl_crosshair_scale", s => EngineFloat(s.Crosshair.Scale)),
        ("tf_hud_no_crosshair_on_scope_zoom", s => Int(s.Crosshair.NoCrosshairOnScopeZoom)));

    private static Dictionary<string, Func<ViewerSettings, string>> Declared(
        params (string Name, Func<ViewerSettings, string> Render)[] rows)
    {
        Dictionary<string, Func<ViewerSettings, string>> table = new(rows.Length, StringComparer.Ordinal);

        foreach ((string name, Func<ViewerSettings, string> render) in rows)
        {
            table.Add(EngineConVars.ByName(name).Name, render);
        }

        return table;
    }

    private static string Int(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Switch(bool on) => on ? "1" : "0";

    /// <summary>Writes the settings.</summary>
    /// <param name="path">File to write; defaults to <see cref="Path"/>.</param>
    /// <returns>An error to report, or null on success.</returns>
    /// <remarks>
    /// Returns the failure rather than throwing or swallowing it. The caller has a status line and
    /// is the only place that knows whether anyone is watching.
    /// </remarks>
    public string? Save(string? path = null)
    {
        if (Unread is not null)
        {
            return Unread;
        }

        string file = path ?? Path;

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
            // UTF-8 with its mark, as before, but a lone byte (U+DC80 to U+DCFF) written as that byte (B823 review 1, Fable).
            File.WriteAllBytes(file, [.. Encoding.UTF8.Preamble, .. Core.Primitives.Utf8Escaped.GetBytes(Write())]);
            return null;
        }
        catch (Exception failure) when (
            failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return failure.Message;
        }
    }

    /// <summary>The values a setting takes when the file says nothing about it.</summary>
    private static ViewerSettings Defaults { get; } = new();

    /// <summary>Writes one setting, commented out when it still holds its default.</summary>
    /// <param name="text">The file being built.</param>
    /// <param name="command">The command name.</param>
    /// <param name="value">Its current value, already formatted.</param>
    /// <param name="isDefault">Whether that value is the default.</param>
    /// <remarks>
    /// **A default that is written into the file stops being a default.** Every setting used to be
    /// written on the first run, so a config recorded the program's opinions as though they were the
    /// user's — and changing a default afterwards reached nobody who had ever run the viewer. The
    /// owner hit exactly that: the viewmodel field of view was changed to 70 and their file, written
    /// months earlier, pinned 54. The change appeared to do nothing, and nothing could distinguish
    /// "I chose 54" from "54 was written for me before you changed it".
    ///
    /// So a default is written as a COMMENT. The file still documents every setting and its current
    /// default, which is what made writing them all attractive in the first place; uncommenting a
    /// line is how a choice is made; and a value the user never chose stays a default for ever,
    /// following the program.
    /// </remarks>
    private static void Setting(StringBuilder text, string command, string value, bool isDefault)
    {
        ArgumentNullException.ThrowIfNull(text);

        text.AppendLine(string.Create(
            CultureInfo.InvariantCulture, $"{(isDefault ? "// " : string.Empty)}{command} {value}"));
    }

    /// <summary>Renders the settings as config text.</summary>
    /// <returns>The file's contents.</returns>
    /// <remarks>
    /// Commented, because a config nobody can read without the source is a config nobody edits.
    ///
    /// **Settings still at their default are written commented out**, so that changing a default in
    /// a later version reaches everybody who never chose otherwise. See <see cref="Setting"/>.
    /// </remarks>
    public string Write()
    {
        StringBuilder text = new();

        text.AppendLine("// TF2 Demo Salvage settings");
        text.AppendLine("// Edit by hand if you like; unknown commands are ignored.");
        text.AppendLine("//");
        text.AppendLine("// This is the viewer's OWN config, and it is not your TF2 config. Nothing");
        text.AppendLine("// here is ever written back into the game's files. Settings TF2 already");
        text.AppendLine("// has a cvar for keep the game's name, so a line copied from your config");
        text.AppendLine("// means the same thing here; settings TF2 has no equivalent for -- ");
        text.AppendLine("// cl_screenshot_folder is one -- are named in the same style but exist");
        text.AppendLine("// only here, so this file never invents a cvar the game does have.");
        text.AppendLine("//");
        text.AppendLine("// Anything here can also be passed at startup as +command value, which is");
        text.AppendLine("// how Source sets a cvar from a launch option. A value passed that way");
        text.AppendLine("// applies to that run only and does not rewrite this file.");
        text.AppendLine("//");
        text.AppendLine("// A line that is commented out is still at its default, and will follow");
        text.AppendLine("// that default if a later version changes it. Uncomment to pin a value.");
        text.AppendLine();
        text.AppendLine("// 0 = borderless (covers the taskbar), 1 = exclusive (a real mode change)");
        Setting(
            text,
            FullScreenModeCommand,
            ((int)FullScreenMode).ToString(CultureInfo.InvariantCulture),
            FullScreenMode == Defaults.FullScreenMode);
        text.AppendLine();
        text.AppendLine("// Largest texture edge to load, in pixels. 0 loads them at full size.");
        Setting(
            text,
            TextureQualityCommand,
            ((int)TextureQuality).ToString(CultureInfo.InvariantCulture),
            TextureQuality == Defaults.TextureQuality);
        text.AppendLine();
        text.AppendLine("// How far detail props -- the scattered grass -- are drawn, and how wide");
        text.AppendLine("// the band is that they fade out across. TF2's own quality configs move");
        text.AppendLine("// these a long way: low.cfg sets the distance to 0, which draws no grass");
        text.AppendLine("// at all, and ultra.cfg sets it to 8592.");
        // Compared with a tolerance for the reason the viewmodel field of view is: these are floats
        // that round-trip through the text of a config, and an exact comparison would call 1200
        // "chosen" the first time the file is written back.
        Setting(
            text,
            DetailDistanceCommand,
            DetailDistance.ToString("0.##", CultureInfo.InvariantCulture),
            Math.Abs(DetailDistance - Defaults.DetailDistance) < 0.005f);
        Setting(
            text,
            DetailFadeCommand,
            DetailFade.ToString("0.##", CultureInfo.InvariantCulture),
            Math.Abs(DetailFade - Defaults.DetailFade) < 0.005f);
        Setting(
            text,
            ScreenFadeMinSizeCommand,
            ScreenFadeMinSize.ToString("0.##", CultureInfo.InvariantCulture),
            Math.Abs(ScreenFadeMinSize - Defaults.ScreenFadeMinSize) < 0.005f);
        Setting(
            text,
            ScreenFadeMaxSizeCommand,
            ScreenFadeMaxSize.ToString("0.##", CultureInfo.InvariantCulture),
            Math.Abs(ScreenFadeMaxSize - Defaults.ScreenFadeMaxSize) < 0.005f);
        text.AppendLine();
        text.AppendLine("// How many bullet holes and scorches the world holds before the oldest go, as in");
        text.AppendLine("// TF2 (read at map load; never fewer than 64).");
        Setting(text, DecalsCommand, Decals.ToString(CultureInfo.InvariantCulture), Decals == Defaults.Decals);
        text.AppendLine("// How many a player, a corpse or a prop holds; all models together hold 1.5 times this.");
        Setting(
            text,
            MaxModelDecalCommand,
            MaxModelDecals.ToString(CultureInfo.InvariantCulture),
            MaxModelDecals == Defaults.MaxModelDecals);
        text.AppendLine("// 1 leaves players' sprays off, as in TF2. A spray shows only where this machine's own");
        text.AppendLine("// TF2 has downloaded it.");
        Setting(text, SprayDisableCommand, SpraysDisabled ? "1" : "0", SpraysDisabled == Defaults.SpraysDisabled);
        text.AppendLine("// 1 fades a corpse out as soon as it is seen, as in TF2.");
        Setting(text, ForceCorpseFadeCommand, ForceCorpseFade ? "1" : "0", ForceCorpseFade == Defaults.ForceCorpseFade);
        text.AppendLine();
        text.AppendLine("// How far behind the present entities and effects are drawn, as in TF2:");
        text.AppendLine("// max( cl_interp, cl_interp_ratio / cl_updaterate ). Competitive configs");
        text.AppendLine("// run 0 / 1 / 66, which is one update rather than the default 0.1 s.");
        Setting(text, InterpCommand, Interp.Interp.ToString("0.###", CultureInfo.InvariantCulture), Interp.Interp - Defaults.Interp.Interp is < 0.0005f and > -0.0005f);
        Setting(text, InterpRatioCommand, Interp.Ratio.ToString("0.###", CultureInfo.InvariantCulture), Interp.Ratio - Defaults.Interp.Ratio is < 0.0005f and > -0.0005f);
        Setting(text, UpdateRateCommand, Interp.UpdateRate.ToString("0.###", CultureInfo.InvariantCulture), Interp.UpdateRate - Defaults.Interp.UpdateRate is < 0.0005f and > -0.0005f);
        Setting(text, InterpAllCommand, Interp.All ? "1" : "0", Interp.All == Defaults.Interp.All);
        text.AppendLine();
        text.AppendLine("// Most frames a second to draw, as in TF2. 0 is uncapped, and uncapped");
        text.AppendLine("// really is uncapped -- there is no engine ceiling. 300 is this viewer's");
        text.AppendLine("// own default. 24 gives film cadence and 30 or 60 the ordinary video");
        text.AppendLine("// rates; TF2 would clamp anything under 30 up to it, and this does not.");
        Setting(
            text,
            FrameRateLimitCommand,
            FrameRateLimit.ToString(CultureInfo.InvariantCulture),
            FrameRateLimit == Defaults.FrameRateLimit);
        text.AppendLine();
        text.AppendLine("// Milliseconds to sleep each frame while this window has no focus, as in");
        text.AppendLine("// TF2, which ships this at 50 -- about 20 frames a second alt-tabbed. Set");
        text.AppendLine("// 0 to keep drawing at the full rate when you are working in another");
        text.AppendLine("// window and watching this one on a second monitor.");
        Setting(
            text,
            NoFocusSleepCommand,
            NoFocusSleep.ToString(CultureInfo.InvariantCulture),
            NoFocusSleep == Defaults.NoFocusSleep);
        text.AppendLine();
        text.AppendLine("// Sound volume, 0 to 1, as in TF2's Audio options. snd_mute_losefocus 1");
        text.AppendLine("// (TF2's default) silences the viewer while another window has focus.");
        Setting(
            text,
            VolumeCommand,
            ConVarText(VolumeCommand)!,
            Math.Abs(Volume - Defaults.Volume) < 0.005f);
        Setting(
            text,
            MusicVolumeCommand,
            ConVarText(MusicVolumeCommand)!,
            Math.Abs(MusicVolume - Defaults.MusicVolume) < 0.005f);
        text.AppendLine("// -1 or 0 plays as headphones, TF2's default; 2 as a pair of speakers.");
        Setting(
            text,
            SurroundSpeakersCommand,
            SurroundSpeakers.ToString(CultureInfo.InvariantCulture),
            SurroundSpeakers == Defaults.SurroundSpeakers);
        text.AppendLine("// When all 64 channels are busy: 2 (TF2's default) takes a quiet or nearly finished one, 0 the first.");
        Setting(
            text,
            VoiceStealCommand,
            VoiceSteal.ToString(CultureInfo.InvariantCulture),
            VoiceSteal == Defaults.VoiceSteal);
        text.AppendLine("// Seconds added to every server-timed sound's start; TF2's default is 0.01.");
        Setting(
            text,
            DelaySoundShiftCommand,
            // Written as the console prints it and compared exactly, so any value read is the value saved.
            ConVarText(DelaySoundShiftCommand)!,
            string.Equals(ConVarText(DelaySoundShiftCommand), Defaults.ConVarText(DelaySoundShiftCommand), StringComparison.Ordinal));
        Setting(
            text,
            MuteLoseFocusCommand,
            (MuteLoseFocus ? 1 : 0).ToString(CultureInfo.InvariantCulture),
            MuteLoseFocus == Defaults.MuteLoseFocus);
        text.AppendLine();
        text.AppendLine("// Field of view for the weapon in your hands, in degrees. TF2 allows 54");
        text.AppendLine("// to 70 and defaults to 54; anything outside that is clamped, as in game.");
        text.AppendLine("// This viewer defaults to 70 instead, because at 54 the arms are mostly");
        text.AppendLine("// out of frame and this is a tool for looking at them. Set 54 for parity.");
        Setting(
            text,
            ViewmodelFieldOfViewCommand,
            ViewmodelFieldOfView.ToString("0.##", CultureInfo.InvariantCulture),

            // Compared with a tolerance, because this one is a float and a config round-trips it
            // through two decimal places. An exact comparison would call 70 "chosen" after a save.
            Math.Abs(ViewmodelFieldOfView - Defaults.ViewmodelFieldOfView) < 0.005f);
        text.AppendLine();
        text.AppendLine("// Field of view for the world while a demo plays, in degrees, clamped to");
        text.AppendLine("// 10..90 as in game. This viewer defaults to -1: 90, and a player's zoom as he");
        text.AppendLine("// scopes. Above 0 it holds through a scope too. 0, the game's default, is the");
        text.AppendLine("// recorded player's own throughout. `fov_desired` does nothing in demo playback.");
        Setting(
            text,
            DemoFieldOfViewCommand,
            DemoFovOverride.ToString("0.##", CultureInfo.InvariantCulture),
            Math.Abs(DemoFovOverride - Defaults.DemoFovOverride) < 0.005f);
        text.AppendLine();
        text.AppendLine("// Where screenshots go. Empty writes them beside this file's folder.");
        text.AppendLine("// Point it at another drive to keep a long history without spending the");
        text.AppendLine("// system disk; a run of the UI suite writes captures too.");
        Setting(
            text,
            ScreenshotFolderCommand,
            ScreenshotFolder is { Length: > 0 } where ? $"\"{where}\"" : string.Empty,
            ScreenshotFolder is null);
        text.AppendLine();
        text.AppendLine("// The HUD the picker chose, a folder or .vpk under this program's own");
        text.AppendLine("// custom/ folder. Empty draws TF2's stock HUD (D193).");
        Setting(
            text,
            ChosenHudCommand,
            ChosenHud is { Length: > 0 } hud ? $"\"{hud}\"" : string.Empty,
            ChosenHud is null);
        text.AppendLine();
        text.AppendLine("// Your TF2 tf folder, when Steam's records do not find it. File > TF2 folder");
        text.AppendLine("// sets it. Empty finds it through Steam. TF2_FOLDER, if set, wins.");
        Setting(
            text,
            GameFolderCommand,
            GameFolder is { Length: > 0 } game ? $"\"{game}\"" : string.Empty,
            GameFolder is null);
        text.AppendLine("// An old TF2's tf folder of your own, for models today's TF2 no longer has. Empty uses none.");
        Setting(
            text,
            OldGameFolderCommand,
            OldGameFolder is { Length: > 0 } oldGame ? $"\"{oldGame}\"" : string.Empty,
            OldGameFolder is null);
        text.AppendLine("// 0 stops asking for the tf folder at startup when TF2 is not found.");
        Setting(
            text,
            AskForGameFolderCommand,
            (AskForGameFolder ? 1 : 0).ToString(CultureInfo.InvariantCulture),
            AskForGameFolder == Defaults.AskForGameFolder);
        text.AppendLine();
        text.AppendLine("// The sky to draw on every map, such as sky_dustbowl_01. View > Sky. Empty draws the map's own.");
        Setting(text, SkyboxCommand, Skybox is { Length: > 0 } sky ? $"\"{sky}\"" : string.Empty, Skybox is null);
        text.AppendLine();
        text.AppendLine("// The window round the picture: 1 is dark, 0 is light. View > Dark window.");
        Setting(
            text,
            DarkWindowCommand,
            (DarkWindow ? 1 : 0).ToString(CultureInfo.InvariantCulture),
            DarkWindow == Defaults.DarkWindow);
        text.AppendLine("// How wide the list of demos is, in pixels. Dragging its edge sets it.");
        Setting(
            text,
            PlaylistWidthCommand,
            PlaylistWidth.ToString(CultureInfo.InvariantCulture),
            PlaylistWidth == Defaults.PlaylistWidth);
        text.AppendLine();
        text.AppendLine("// 1 presents in step with the display. Off by default: it adds latency,");
        text.AppendLine("// and a driver that disables it globally ignores the request anyway.");
        Setting(
            text,
            VerticalSyncCommand,
            (VerticalSync ? 1 : 0).ToString(CultureInfo.InvariantCulture),
            VerticalSync == Defaults.VerticalSync);
        text.AppendLine();
        text.AppendLine("// How much the viewer writes to its log. 0 is the ordinary account of what");
        text.AppendLine("// it loaded and decided; 1 adds the per-frame detail, which is thousands of");
        text.AppendLine("// lines a second and is for chasing a specific fault; 2 adds everything.");
        Setting(
            text,
            DeveloperCommand,
            Developer.ToString(CultureInfo.InvariantCulture),
            Developer == Defaults.Developer);
        text.AppendLine();
        text.AppendLine("// Frame rate meter, exactly as TF2 draws it: 1 is the raw rate, 2 is a");
        text.AppendLine("// moving average with the worst and best single frame in brackets beside");
        text.AppendLine("// it. 2 is the one worth having when something is stuttering -- a low");
        text.AppendLine("// watermark tells an occasional long frame from a low average.");
        Setting(
            text,
            ShowFrameRateCommand,
            ShowFrameRate.ToString(CultureInfo.InvariantCulture),
            ShowFrameRate == Defaults.ShowFrameRate);

        text.AppendLine();
        text.AppendLine("// Position readout, exactly as TF2 draws it: 1 is the view's own origin");
        text.AppendLine("// and angles, 2 is the watched player's. The velocity line is the");
        text.AppendLine("// player's speed either way. Useful for saying where something is when");
        text.AppendLine("// reporting what a screenshot shows.");
        Setting(
            text,
            ShowPositionCommand,
            ShowPosition.ToString(CultureInfo.InvariantCulture),
            ShowPosition == Defaults.ShowPosition);

        return text.ToString();
    }

    /// <summary>Reads an integer setting as the engine's <c>GetInt</c> would: the float's integer part, so <c>1.000000</c> is 1.</summary>
    /// <remarks>`incrementvar` and `multvar` set a cvar as <c>"%s %f"</c> (D215); an int-only parse ignored every such set.</remarks>
    private static int? Read(Dictionary<string, string> values, string command) =>
        values.TryGetValue(command, out string? value) ? ConVarNumber.GetInt(value) : null;

    /// <summary>Reads a fractional setting as the engine's <c>GetFloat</c> would: <c>atof</c>, so <c>1 2</c> is 1 (B823).</summary>
    private static float? ReadNumber(Dictionary<string, string> values, string command) =>
        values.TryGetValue(command, out string? value) ? ConVarNumber.GetFloat(value) : null;
}

/// <summary>The crosshair's cvars, each at its TF2 default.</summary>
/// <param name="Enabled">`crosshair` (hud_crosshair.cpp:32): 1.</param>
/// <param name="Observer">`cl_observercrosshair` (:33): 1 — a crosshair while roaming as a spectator.</param>
/// <param name="Red">`cl_crosshair_red` (tf_hud_crosshair.cpp:23): 200.</param>
/// <param name="Green">`cl_crosshair_green`: 200.</param>
/// <param name="Blue">`cl_crosshair_blue`: 200.</param>
/// <param name="Scale">`cl_crosshair_scale` (:29): 32, the size the art is drawn at.</param>
/// <param name="File">`cl_crosshair_file` (:27): empty for each weapon's own crosshair, else a `vgui/crosshairs/` material.</param>
/// <param name="NoCrosshairOnScopeZoom">`tf_hud_no_crosshair_on_scope_zoom` (clientmode_tf.cpp:598): 0.</param>
public sealed record CrosshairSettings(
    int Enabled = 1,
    int Observer = 1,
    int Red = 200,
    int Green = 200,
    int Blue = 200,
    float Scale = 32f,
    string File = "",
    int NoCrosshairOnScopeZoom = 0);
