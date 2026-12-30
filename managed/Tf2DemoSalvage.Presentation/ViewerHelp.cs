using System;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What the viewer accepts, printed on <c>--help</c>.</summary>
/// <remarks>
/// **Written because an option that exists and cannot be discovered is an option that gets reported
/// as missing.** `--first-person` was parsed in `LaunchOptions` and a parity audit filed a finding
/// saying the viewer had no such flag and swallowed it silently — the search had run over the
/// Viewer3D project, and launch options live in Presentation. A `--help` answers that in one call
/// instead of a grep whose scope has to be guessed right.
///
/// **Held as text next to the parser's project rather than generated from it.** Generating it would
/// keep the two in step automatically and would also mean the list could only be read by running the
/// program, which is the thing that was too expensive. This is a page somebody can also just open.
///
/// **Env vars are listed beside the flags because they are not otherwise discoverable at all** —
/// each is one `Environment.GetEnvironmentVariable` in a file nobody greps for by name.
/// </remarks>
public static class ViewerHelp
{
    /// <summary>Whether the arguments ask for the list.</summary>
    /// <param name="arguments">The command line, as given.</param>
    /// <returns>True when the viewer should print and exit.</returns>
    /// <remarks>
    /// Read here rather than from <c>LaunchOptions</c> so the answer costs nothing: printing must
    /// happen before WinForms is initialised and before a settings file is read, and both of those
    /// come first in <c>LaunchOptionsReader.Read</c>. The parser records it too, for anything that
    /// wants the option in the ordinary way.
    /// </remarks>
    public static bool Wanted(string[] arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        foreach (string argument in arguments)
        {
            if (IsHelp(argument))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether one argument asks for the list.</summary>
    /// <param name="argument">The argument.</param>
    /// <returns>True for `--help`, `-?` or `/?`.</returns>
    /// <remarks>
    /// Not `-h` (B836, the owner's pick): TF2's `-h` is the window height, so a pasted TF2 line `-w 1920 -h 1080` would
    /// stop at this page.
    /// </remarks>
    public static bool IsHelp(string argument) => argument is "--help" or "-?" or "/?";

    /// <summary>The list.</summary>
    public const string Text = """
        tf2demoview - TF2 demo viewer

        USAGE
          tf2demoview <demo.dem> [more.dem ...] [options]

        OPTIONS
          --help, -?, /?             Print this and exit. -h is TF2's window height, not this.
          --autoplay                 Start playing as soon as the demo is loaded.
          --first-person             Open in the recorder's view rather than the free camera.
          --third-person             Open over a player's shoulder, the chase camera.
          --tick <n>                 Seek here before drawing.
          --shot <path>              Save one frame to path, then exit. Exits 1, with the reason
                                     on stderr, if the file is not a demo.
                                     Also writes <path>.json beside it: the demo and its
                                     sha256, map, tick, camera, viewport, settings, build and
                                     command line (file names only), as D226 lays out.
          --like <shot.png.json>     Reproduce a TF2-side capture from its sidecar: takes its
                                     tick, camera, view size and cvars (and its demo, from
                                     beside the sidecar, when none is named). A --tick or
                                     +cvar given too still wins; the camera and view
                                     size variables below do not. The --shot sidecar names it.
          --spectate <who>          First-person a specific player: a NAME, a Steam id
                                    ([U:1:n], STEAM_0:y:z or 7656...), a user id or an
                                    entity index. A name matches case-insensitively, exactly
                                    first and then by part. A point-of-view demo ignores this
                                    and uses its own recorded camera. A dead player is
                                    shown from behind, as SourceTV shows one. With --shot
                                    or --measure, a name nobody has exits 1.
          --look <x> <y>             Point the overhead camera at a world position.
          --zoom <factor>            Overhead camera zoom.
          --colours                  Draw surface categories instead of textures.
          --hud <folder or .vpk>     Draw this HUD, laid out as in tf/custom. Without it the
                                     HUD is TF2's stock one; tf/custom is not read for it.
          --measure <seconds>        Play for this many seconds OF PLAYBACK, print the mean frame
                                     cost, and exit. Not wall clock: loading a map takes about
                                     twenty seconds and does not count against it. Sets
                                     engine_no_focus_sleep 0, since a launched window may never
                                     take focus. Exits 1, with the reason on stderr, if the file
                                     is not a demo.
          --then-seek <tick>         With --measure: then pause, seek to this tick and measure the
                                     paused frame as long again (mean ms, phases, live particles).
          --movie <name> <from> <to> Record the demo between two ticks for a video editor, then
                                     exit: <name>.avi in the screenshot folder, pictures and
                                     sound uncompressed (opened with ffmpeg and by Windows; no
                                     editor has been tried). A minute of 1080p at 60 a second is
                                     about 22 GB, and of 720p 10 GB. With "raw" after <to>:
                                     <name>0000.tga, <name>0001.tga ... and <name>.WAV, as
                                     TF2's startmovie writes them.
                                     +host_framerate <n> sets the frames a second, 30 without
                                     it; -w and -h the size. Every frame is drawn, however long
                                     it takes. Exits 1, with the reason on stderr, if it cannot,
                                     or the demo or the disk ends first.
                                     --shot, --measure and --tick beside it are ignored.
          -w <n> -h <n>              Draw at this size whatever the window's, which shows it
                                     stretched. Both or neither; also -width and -height.
          +<command> [<value>]       Run a console command after the configs, as TF2's launch
                                     line does: +fps_max 0, +exec my.cfg, +toggle cl_showfps.
                                     Anything in settings.cfg works here too. As in TF2, the
                                     value is the one argument after it, and none is taken
                                     when that starts with + or -, so +mat_picmip -1 sets
                                     nothing. The viewer's one-shot actions (+screenshot,
                                     +togglefullscreen and the like) run once the window is
                                     up, before the demo opens; +opendemo is skipped on a
                                     --shot or --measure run.
          --set <cvar> <value>       Set one declared cvar to a value taken whole, negative
                                     ones included. --like uses it for a sidecar's cvars.

        SETTINGS
          Everything a user sets lives in %LOCALAPPDATA%\Tf2DemoSalvage\settings.cfg, written in
          TF2's own config syntax; lines it does not know are ignored. Among them:
          cl_game_folder <path>      Your TF2 tf folder, when Steam's records do not find it.
                                     File > TF2 folder sets it; the viewer asks at startup
                                     when TF2 is not found. +cl_game_folder <path> on the
                                     command line uses a folder for one run without saving it.
          cl_game_folder_ask 0       Stop asking for the tf folder at startup.
          cl_old_game_folder <path>  The tf folder of an old TF2 of your own. A model an old demo
                                     names and today's TF2 no longer has is read from it. Off by
                                     default. File > Old TF2 folder for old demos sets it, or
                                     turns it off.
          cl_screenshot_folder <path> Where --shot and the screenshot key write.
          cl_skybox <name>           The sky to draw on every map, such as sky_dustbowl_01, by its
                                     name in materials/skybox of the game or of your own custom
                                     folder in it. View > Sky lists them. Empty (the default)
                                     draws the one the demo's server used, usually the map's
                                     own. Movies and shots take it too.
          cl_dark_window 0           Make the window light. Default 1; taken at the next start.
          cl_playlist_width <pixels> How wide the list of demos is, 120 to 640. Dragging its
                                     edge sets it. Default 280.
          mat_queue_mode <n>         Which thread draws, as TF2's: 0 the main thread, 2 a second
                                     render thread, -1 (the default) the engine's choice: 2 on a
                                     machine with two or more physical cores. Read at startup.
          r_threaded_particles 0     Step the particle effects on one thread instead of the
                                     cores, as TF2's. Default 1; the picture is the same.
          cl_threaded_bone_setup 0   Pose the players' skeletons inside the draw, as TF2 ships it.
                                     Default 1 (ours, not TF2's): ahead of the draw, on the cores;
                                     the picture is the same.
          r_shadows 0                Draw no shadows at all, blob or shape, as TF2. Default 1.
          r_shadowrendertotexture 0  Make every shadow TF2's simple round blob, cast straight
                                     down, as TF2 does. Default 1, as TF2's own config sets it.
          cl_blobbyshadows 1         Players cast the round blob from their collision box,
                                     straight down, as TF2's. Default 0.
          r_shadowmaxrendered <n>    How many shadows get a full shape per view; the rest
                                     become the round blob. Default 32, as TF2's.
          mat_picmip <n>             How sharp textures are, from -10 to 4, as TF2's: each step
                                     up halves them. Without it every texture is at its full
                                     size; TF2's own default is 0.
          mat_phong 0                Draw no phong highlight or rim light on models, as TF2's.
                                     Default 1.
          mat_bumpmap 0              Draw no bump maps on the map or on models, as TF2's (its
                                     low.cfg sets this); models also lose phong. Default 1.
          mat_specular 0             Draw no cubemap reflections where TF2 drops them: surfaces
                                     with a base texture. Default 1 (the Reflections menu item).
          r_glint_procedural 1       Use TF2's CPU-made Eyes glint, as TF2's setting of that
                                     name does, instead of its GPU-rendered one. Default 0. Only
                                     models whose eye material uses the Eyes shader are affected
                                     (none of TF2's own).
          r_glint_alwaysdraw 1       Draw that glint on every eye, however small on screen.
                                     Default 0, as TF2's: a small eye gets none.
          snd_surround_speakers 2    Pan sound as two speakers, as TF2's. Default -1: TF2's
                                     headphone panning, a volume per ear.
          snd_mixahead 0.1           How many seconds ahead sound is prepared, as TF2's.
          snd_mix_async 0            Prepare it between frames, as TF2 does; a long frame can
                                     then leave a gap. Default 1 (ours): on its own thread.
          dsp_volume 1               How loud the echo of rooms and the water effect are, until
                                     the map's next soundscape sets it. dsp_room (or room_type)
                                     picks which echo.
          dsp_slow_cpu 1             No echo of rooms; the water effect stays. Default 0.
          dsp_off 1                  Neither. A cheat, as in TF2. Default 0.
          dsp_enhance_stereo 1       Delay the echo in each ear by its own wall. Default 0.
          dsp_water, dsp_spatial, dsp_player
                                     The presets for water (14), for dsp_enhance_stereo (40)
                                     and over everything but music (0, none).
          cl_voice_filter <text>     Play demo voice only from speakers whose name contains the
                                     text, case-sensitive, as TF2's. Default empty: everyone.
          tf_taunt_first_person 1    Stay in the recorder's eyes while he taunts, as TF2's. Default
                                     0: the view slides out behind him.
          demo_retimeview 0          Pace a first-person demo's camera position by the packets'
                                     arrival ticks, as TF2 does. Default 1 (ours, not TF2's): by
                                     the server's own tick, which removes the stutter a laggy
                                     connection records. The view angles are TF2's either way.
          demo_reverse_hud_exact 1   Rebuild the HUD exactly on every frame of reverse play.
                                     Default 0 (ours): while playing backwards the HUD is
                                     approximate (no kill feed, item panel not replayed) and
                                     exact again on the first frame after reverse stops.

        ENVIRONMENT (scripts, CI and debugging only; nothing a user needs)
          TF2_FOLDER                 A tf folder that beats both cl_game_folder and Steam.
          TF2VIEW_AUTOPLAY           Same as --autoplay.
          TF2VIEW_CAMERA             "x y z pitch yaw" for a headless capture.
          TF2VIEW_PARTICLE_THRESHOLD Particle steps at or below this many run on one thread
                                     even with r_threaded_particles 1 (default 4).
          TF2VIEW_MODEL_CULL         Backface culling mode, for debugging inside-out models.
                                     Water has its own culling and ignores this.
          TF2VIEW_MODEL_VERTS        "3": cap the vertices each model draw submits (0 skips the
                                     draw), keeping every bind and state change. Splits a pass's
                                     GPU time into vertex work and per-draw cost; changes the picture.
                                     A cap that is not a multiple of 3 draws partial triangles: use 3 or 0.
          TF2VIEW_SETTINGS           A settings file to use instead of the one above (tests).
          TF2VIEW_STEAM_ROOT         The only Steam folder discovery looks in (tests).
          TF2VIEW_NO_CONFIGS         "1": read no TF2 config, the game's or the program's own custom/
                                     one (tests, goldens).
          TF2VIEW_PICK               "x y": log what lies under that pixel of a --shot.
          TF2VIEW_SEEK_THROUGH       "60000 5000": ticks a --shot seeks through before its own.
          TF2VIEW_FIXED_FRAME        "0.0125": playback advances this many seconds every frame.
          TF2VIEW_PLAY_SHOTS         "<folder> 30100 30200": with --autoplay --measure, capture
                                     each tick on the first frame PLAYED at or past it, or drawn
                                     at or past it during a skip.
          TF2VIEW_VIEWPORT_SIZE      "1280x720": WIDTHxHEIGHT of the 3D view; the window grows
                                     around it, at any display scaling. Wins over the window size.
          TF2VIEW_WARP               Draw through WARP, reproducing a machine with no GPU.
          TF2VIEW_QUEUE_VERIFY       "1": with mat_queue_mode 2, log any frame whose inputs changed
                                     while the render thread drew it (slow; validation only).
          TF2VIEW_FRAME_HASH         "1": log every frame's tick, draw-input and pixel hashes, to
                                     compare runs (a read-back a frame; validation only).
          TF2VIEW_WINDOW_POS         "85,78": window position, X,Y.
          TF2VIEW_WINDOW_SIZE        "1576x889": WIDTHxHEIGHT of the WINDOW. At 100% scaling the
                                     frame adds 296x169, so 1576x889 gives a 1280x720 viewport.

        NOTES
          The viewer takes the desktop, so run it under the machine-wide lock when anything else
          might be using the screen:

            pwsh run-exclusive.ps1 tf2demoview <demo> --measure 60

          Frame costs are also written to the log every second, but the log is BUFFERED - reading it
          while the viewer is still running shows only what has been flushed. --measure prints to
          stdout on exit, which is why it exists.

        """;
}
