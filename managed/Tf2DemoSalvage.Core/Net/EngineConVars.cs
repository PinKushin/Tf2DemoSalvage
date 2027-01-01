using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace Tf2DemoSalvage.Core.Net;

/// <summary>One ConVar as the engine declares it: a name, a default, and who may change it.</summary>
/// <param name="Name">The engine's own name, exactly as it appears on the wire.</param>
/// <param name="Default">Valve's default, as the STRING the declaration carries.</param>
/// <param name="Replicated">Whether <c>FCVAR_REPLICATED</c> is set — a server may enforce it.</param>
/// <param name="Cheat">Whether <c>FCVAR_CHEAT</c> is set — a player cannot change it themselves.</param>
/// <param name="UserInfo">
/// Whether <c>FCVAR_USERINFO</c> is set — the RECORDER's value travels in the <c>userinfo</c> string
/// table, so a demo carries it even though no server sent it.
/// </param>
/// <param name="Min">The declared hard lower bound (`bHasMin, fMin`), or null when there is none.</param>
/// <param name="Max">The declared hard upper bound (`bHasMax, fMax`), or null when there is none.</param>
/// <remarks>
/// **The bounds are what `ConVar::ClampValue` applies** (`tier1/convar.cpp:891`, `:897`): a set outside them stores
/// `"%f"` of the bound, and every other set keeps its string as written (`:794-806`). The competitive pair is not
/// carried; it applies only under competitive restrictions. Read from the SDK declaration, or for an engine-side cvar
/// from TF2's own `help name`, which prints `min.`/`max.` when they are set (`convar.cpp:1432-1436`).
///
/// **The default is a string because Valve's is a string.** `ConVar( "sv_maxspeed", "320", … )`
/// takes a literal, and the engine parses it on demand — so a declaration that stored `320f` would
/// have made a decision the engine leaves open, and would be unable to carry `sv_downloadurl`.
/// <see cref="Number"/> is the parse.
/// </remarks>
public sealed record EngineConVar(
    string Name, string Default, bool Replicated, bool Cheat, bool UserInfo = false, float? Min = null, float? Max = null)
{
    /// <summary>The text it is declared with. Not settable by <c>with</c>, which would copy the old <see cref="Number"/> beside it.</summary>
    public string Default { get; } = Default;

    /// <summary>The default as a number, for the ones that are numbers.</summary>
    /// <exception cref="InvalidOperationException">The default is not numeric, so a caller asked wrongly.</exception>
    /// <remarks>
    /// **Throws rather than returning zero.** A zero `sv_maxspeed` is a camera that does not move
    /// and a reason nobody can find; the memory directory calls this the sentinel trap. Invariant
    /// culture because a ConVar's default is engine text, not the reader's locale — `"0.1"` is
    /// `snd_mixahead` on every machine.
    ///
    /// **Read as the engine reads it, `atof`** (B823 review 3, Fable; <see cref="ConVarNumber"/>): `"0.1f"`, which
    /// `tf_rd_points_approach_interval` declares, is 0.1 where `float.Parse` threw. Still a throw when no number starts
    /// the default at all.
    ///
    /// **Parsed once, when it is declared**: the sound curve reads six of these for every channel of every frame (B1038).
    /// </remarks>
    public float Number => float.IsNaN(_number)
        ? throw new InvalidOperationException($"{Name}'s default \"{Default}\" is not a number.")
        : _number;

    /// <summary>`ConVar::ClampValue`: the minimum, then the maximum, each only where declared; null when neither moves it.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The bound it is outside of.</returns>
    public float? ClampValue(float value)
    {
        if (Min is { } min && value < min)
        {
            return min;
        }

        return Max is { } max && value > max ? max : null;
    }

    /// <summary>What a set leaves it with: the text as written, or <c>"%f"</c> of the bound it is outside of (`convar.cpp:791-797`).</summary>
    /// <param name="value">The text it is set to.</param>
    /// <returns>Its text.</returns>
    public string SetTo(string value) =>
        (Min ?? Max) is not null && ClampValue(ConVarNumber.GetFloat(value)) is { } bound ? bound.ToString("F6", System.Globalization.CultureInfo.InvariantCulture) : value;

    private readonly float _number = ConVarNumber.ReadsANumber(Default) ? ConVarNumber.GetFloat(Default) : float.NaN;
}

/// <summary>
/// What Valve declares for the ConVars this viewer depends on, rather than the numbers it used to
/// bake.
/// </summary>
/// <remarks>
/// **D106: nothing is hardcoded that Valve does not hardcode.** The owner, auditing the convar
/// surface under D104:
///
/// > *"the vast majority of the cvars are going to be constants that never change, but i still dont
/// > want anything hardcoded that valve does not hard code, because doing so makes the rendering
/// > engine we are using less agnostic"*
///
/// and, on the form that takes:
///
/// > *"baked default is never the right answer i dont think, at least not if its not a baked default
/// > valve has"*
///
/// **A default is right as a VALUE and wrong as a `const float`.** Valve wrote three things — a
/// name, a default, and the ability for a server to change it. Copying only the number discards the
/// two that make it portable across the nineteen years of builds this project reads, and it fails
/// silently: a server that raised `sv_maxspeed` sends the new value, this project decodes it, and a
/// baked constant ignores it.
///
/// **Every entry here was read from two sources thirteen years apart** — `source-sdk-2013` and the
/// installed build's own `tf/cvarlist.log` — and `MovementConVarConformanceTests` checks both on
/// every run. They agree today; the test is what notices if a TF2 update moves one.
///
/// **What this deliberately is not.** It is not a registry of everything TF2 ships (that is
/// `cvarlist.log`, 3,668 entries, and `docs/CVAR-COVERAGE.md` is the map of it). It holds only the
/// ConVars whose VALUE this project depends on, which is the set that was invisible to
/// `CvarNameConformanceTests` — that test measures names this viewer answers to, and a convar we
/// silently depend on never appears in it.
/// </remarks>
public static class EngineConVars
{
    /// <summary>The fixed length of a frame, or frames a second above one; "0" is real time.</summary>
    public const string HostFramerateName = "host_framerate";

    /// <summary>
    /// The movement and spectator speeds, all replicated, all cheat-protected.
    /// </summary>
    /// <remarks>
    /// **The three `cl_` speeds are the surprise.** Despite the prefix they are
    /// `FCVAR_REPLICATED | FCVAR_CHEAT` — server-controlled, and a player cannot change them
    /// without `sv_cheats`. So for these the watcher's own config does not enter the answer at all:
    /// `FCVAR_REPLICATED` is documented in `iconvar.h` as *"server setting enforced on clients"*,
    /// and *"if a change is requested it must come from the console"*.
    ///
    /// **`in_main.cpp` declares each of them twice**, and the first is Counter-Strike's. Lines
    /// 70–73 are the `CSTRIKE_DLL` branch — 400, `FCVAR_CHEAT`, not replicated — and 76–79 are the
    /// `#else` that TF2 compiles. A grep that takes the first match gets the wrong game.
    /// </remarks>
    private static readonly EngineConVar[] Declarations =
    [
        // src/game/client/in_main.cpp:76-79, the non-CSTRIKE branch.
        new("cl_forwardspeed", "450", Replicated: true, Cheat: true),
        new("cl_backspeed", "450", Replicated: true, Cheat: true),
        new("cl_sidespeed", "450", Replicated: true, Cheat: true),
        new("cl_upspeed", "320", Replicated: true, Cheat: true),

        // src/game/shared/movevars_shared.cpp:47-52.
        new("sv_maxspeed", "320", Replicated: true, Cheat: false),
        new("sv_specspeed", "3", Replicated: true, Cheat: false),
        new("sv_specaccelerate", "5", Replicated: true, Cheat: false),
        new("sv_specnoclip", "1", Replicated: true, Cheat: false),

        // **What CGameMovement reads** (D205), movevars_shared.cpp:37-100, the non-CSTRIKE branches.
        new("sv_gravity", "800", Replicated: true, Cheat: false),
        new("sv_stopspeed", "100", Replicated: true, Cheat: false),
        new("sv_accelerate", "10", Replicated: true, Cheat: false),
        new("sv_airaccelerate", "10", Replicated: true, Cheat: false),
        new("sv_friction", "4", Replicated: true, Cheat: false),
        new("sv_bounce", "0", Replicated: true, Cheat: false),
        new("sv_wallbug", "0", Replicated: true, Cheat: false), // gamemovement.cpp:56, 2026-12 SDK
        new("sv_maxvelocity", "3500", Replicated: true, Cheat: false),
        new("sv_stepsize", "18", Replicated: true, Cheat: false),

        // **What CalcPlayerView reads** (B1106): movevars_shared.cpp:81-82 and baseplayer_shared.cpp:1440.
        new("sv_rollangle", "0", Replicated: true, Cheat: false),
        new("sv_rollspeed", "200", Replicated: true, Cheat: false),
        new("smoothstairs", "1", Replicated: true, Cheat: false),

        // CTFGameMovement::DuckOverrides' gate on the duck timer and the one-duck-per-air rule (tf_gamemovement.cpp:49, :3190).
        new("tf_clamp_airducks", "1", Replicated: true, Cheat: false),

        // **The interpolation set, and the effective amount is none of them on its own.**
        // `GetClientInterpAmount()` in src/game/client/cdll_bounded_cvars.cpp:126 is
        // `MAX( cl_interp, cl_interp_ratio / cl_updaterate )`, and each half is separately clamped
        // by the server's two ratio bounds. Declared together because a reader that takes one and
        // not the others gets a plausible number and the wrong one — see
        // InterpolationConVarConformanceTests, which writes the formula down without implementing
        // it. Nothing consumes these yet, deliberately.
        new("cl_interp","0.1", Replicated: false, Cheat: false, UserInfo: true, Min: 0f, Max: 0.5f), // cdll_bounded_cvars.cpp:104
        new("cl_interp_ratio", "2.0", Replicated: false, Cheat: false, UserInfo: true),
        new("cl_updaterate", "20", Replicated: false, Cheat: false, UserInfo: true),
        // `ConVar cl_interp_all( "cl_interp_all", "0", 0, "Disable interpolation list optimizations.", … )`
        // (`c_baseentity.cpp:82`, its callback `cc_cl_interp_all_changed` at :62-77): flags 0 — not a cheat, not replicated (B876).
        new("cl_interp_all", "0", Replicated: false, Cheat: false),
        new("sv_client_min_interp_ratio", "1", Replicated: true, Cheat: false),
        new("sv_client_max_interp_ratio", "5", Replicated: true, Cheat: false),
        // engine.dll 0x180009460 / 0x1800093e0: "10" and "66", FCVAR_REPLICATED — the bounds
        // `CBoundedCvar_UpdateRate` clamps cl_updaterate to.
        new("sv_minupdaterate", "10", Replicated: true, Cheat: false),
        new("sv_maxupdaterate", "66", Replicated: true, Cheat: false),

        // engine.dll 0x18000a290: "-1", FCVAR_REPLICATED — what `cl_predict` reads unless it is -1 (B860).
        new("sv_client_predict", "-1", Replicated: true, Cheat: false),

        // The predicted crit roll's (B862): `tf_weaponbase.cpp:84`, `:277`; `basecombatweapon_shared.cpp:60-62`.
        new("tf_weapon_criticals", "1", Replicated: true, Cheat: false),
        new("tf_weapon_criticals_melee", "1", Replicated: true, Cheat: false),
        new("tf_weapon_criticals_nopred", "1.0", Replicated: true, Cheat: true),
        new("tf_weapon_criticals_bucket_cap", "1000.0", Replicated: true, Cheat: true),
        new("tf_weapon_criticals_bucket_bottom", "-250.0", Replicated: true, Cheat: true),
        new("tf_weapon_criticals_bucket_default", "300.0", Replicated: true, Cheat: true),

        // The predicted airblast's cost (`tf_weapon_flamethrower.cpp:70`).
        new("tf_flamethrower_burstammo", "20", Replicated: true, Cheat: true),

        // How many frames pass between two traces of a syringe the client flies (`c_te_legacytempents.cpp:73`, B1032); 0 or less traces each.
        new("cl_fasttempentcollision", "5", Replicated: false, Cheat: false),

        // The props a map leaves to each client (`physpropclientside.cpp:23-28`, `props_shared.cpp:24`, B1037).
        new("cl_phys_props_max", "300", Replicated: false, Cheat: false),
        new("cl_phys_props_enable", "1", Replicated: false, Cheat: false),
        new("cl_phys_props_respawndist", "1500", Replicated: false, Cheat: false),
        new("cl_phys_props_respawnrate", "60", Replicated: false, Cheat: false),
        new("r_propsmaxdist", "1200", Replicated: false, Cheat: false),
        new("sv_pushaway_clientside_size", "15", Replicated: true, Cheat: false),
        new("props_break_max_pieces", "-1", Replicated: false, Cheat: false),
        new("props_break_max_pieces_perframe", "-1", Replicated: true, Cheat: false),
        new("cl_phys_timescale", "1.0", Replicated: false, Cheat: true),

        // Whether what falls into water throws any up (`fx_water.cpp:34`).
        new("cl_show_splashes", "1", Replicated: false, Cheat: false),

        // When a sticky arms, which its pulse shows (`tf_weapon_grenade_pipebomb.cpp:51`).
        new("tf_grenadelauncher_livetime", "0.8", Replicated: true, Cheat: true),

        // The Vaccinator's share of the bar a predicted charge needs (`tf_weapon_medigun.cpp:78`).
        new("weapon_medigun_resist_num_chunks", "4", Replicated: true, Cheat: true),

        // The bumper car's boost meter (`tf_player_shared.cpp:110`).
        new("tf_halloween_kart_boost_recharge", "5.0f", Replicated: true, Cheat: true),

        // **The sound curve's parameters** (`SoundGain`). All read out of `engine.dll`'s own
        // ConVar registrations, which is the only source that has them: the engine-side sound
        // cvars are absent from the whole SDK checkout.
        new("snd_refdist", "36", Replicated: false, Cheat: true),
        new("snd_refdb", "60", Replicated: false, Cheat: true),
        new("snd_gain", "1", Replicated: false, Cheat: true),
        new("snd_gain_max", "1", Replicated: false, Cheat: true),
        new("snd_gain_min", "0.01", Replicated: false, Cheat: true),
        new("snd_foliage_db_loss", "4", Replicated: false, Cheat: true),

        // What each blocked line around a wall costs (`SoundObscurance`, B1039); registered at 0x180001d2a.
        new("snd_obscured_gain_dB", "-2.70", Replicated: false, Cheat: true),

        // **The watcher's spectator Pyrovision** (B873 review 5, item 6): `c_tf_player.cpp:218`, "0", `FCVAR_ARCHIVE`, a
        // client cvar the decode reads (`GetVisionFilterFlags`, `:8083`). Undeclared, a config's set of it was refused as no
        // client ConVar and never reached the decode.
        new("tf_spectate_pyrovision", "0", Replicated: false, Cheat: false),

        // **The watcher's own mix**, all `archive`: TF2's `help name`, 2026-10-14 (MixerConVarConformanceTests).
        new("volume", "1.0", Replicated: false, Cheat: false, Min: 0f, Max: 1f),
        new("snd_musicvolume", "1.0", Replicated: false, Cheat: false, Min: 0f, Max: 1f),
        new("snd_mute_losefocus", "1", Replicated: false, Cheat: false),

        // engine.dll FUN_18000d820: "0", no flags. Above zero every frame is that long, or its inverse above one.
        new(HostFramerateName, "0", Replicated: false, Cheat: false),

        // engine.dll FUN_180001f20: "-1", archive (0x80). Read at sound init (FUN_18002c300): 0 and below open the device
        // as headphones (SpeakerPan.IsHeadphones, B724).
        new("snd_surround_speakers", "-1", Replicated: false, Cheat: false),
        new("voice_scale", "1", Replicated: false, Cheat: false),

        // **The speech ducker's** (`SpeechDucker`, B719), all `archive` and unbounded: engine.dll's registrations
        // (DuckerConVarConformanceTests). Off by default.
        new("snd_ducking_off", "1", Replicated: false, Cheat: false),
        new("snd_ducktovolume", "0.55", Replicated: false, Cheat: false),
        new("snd_duckerattacktime", "0.5", Replicated: false, Cheat: false),
        new("snd_duckerreleasetime", "2.5", Replicated: false, Cheat: false),
        new("snd_duckerthreshold", "0.15", Replicated: false, Cheat: false),

        // **The mix groups'** (`SoundMixer`, B1019), flags 0 both: FUN_180001ea0, FUN_1800019a0 (DuckerConVarConformanceTests).
        new("snd_soundmixer", "Default_Mix", Replicated: false, Cheat: false),
        new("snd_disable_mixer_duck", "0", Replicated: false, Cheat: false),

        // **The room effect's switches** (`RoomEffect`, B1020), as engine.dll of 2026-12-23 declares them (RoomConVarConformanceTests).
        new("dsp_off", "0", Replicated: false, Cheat: true),
        new("dsp_slow_cpu", "0", Replicated: false, Cheat: false),
        new("dsp_enhance_stereo", "0", Replicated: false, Cheat: false),
        new("dsp_volume", "1.0", Replicated: false, Cheat: false),
        new("dsp_room", "0", Replicated: false, Cheat: false),
        new("room_type", "0", Replicated: false, Cheat: false),
        new("dsp_water", "14", Replicated: false, Cheat: false),
        new("dsp_spatial", "40", Replicated: false, Cheat: false),
        new("dsp_player", "0", Replicated: false, Cheat: false),

        // engine.dll FUN_180002180: "2", flags 0. How SND_PickDynamicChannel (FUN_18002a480) steals (B730).
        new("voice_steal", "2", Replicated: false, Cheat: false),

        // engine.dll FUN_180001960: "0.01", flags 0. Added to a SND_DELAY start's delay by S_ComputeDelayForSoundtime
        // (FUN_18002b110; ServerSoundClock, B732).
        new("snd_delay_sound_shift", "0.01", Replicated: false, Cheat: false),

        // engine.dll FUN_180001bf0: "0.1", flags 0x80. How far `S_Update` paints ahead of the device (SoundPaint).
        new("snd_mixahead", "0.1", Replicated: false, Cheat: false),

        // engine.dll 0x180001bb0: "0", flags 0. A thread for the paint; the viewer's own default is 1 (`ViewerSettings.MixAsync`, D304).
        new("snd_mix_async", "0", Replicated: false, Cheat: false),

        // **The client voice path's own** (`VoiceChannels` and `VoicePresenter`), read from engine.dll's registrations (VoiceConVarConformanceTests).
        new("voice_enable", "1", Replicated: false, Cheat: false),
        new("voice_maxgain", "10", Replicated: false, Cheat: false),
        new("voice_avggain", "0.5", Replicated: false, Cheat: false),
        new("voice_buffer_ms", "100", Replicated: false, Cheat: false),
        new("voice_fadeouttime", "0.1", Replicated: false, Cheat: false),
        new("voice_overdrive", "2", Replicated: false, Cheat: false),
        new("voice_overdrivefadetime", "0.4", Replicated: false, Cheat: false),
        new("cl_voice_filter", "", Replicated: false, Cheat: false),

        // Replicated, declared, and read by nothing yet — the shape is the point (D106).
        // `sv_downloadurl` is the one with a use waiting: a demo that carries it names where its
        // own map came from, which `MapDownloader` currently substitutes a public mirror for.
        new("sv_cheats", "0", Replicated: true, Cheat: false),
        new("host_timescale", "1", Replicated: true, Cheat: false),

        // **The default was "0" until 2026-09-11, copied from its neighbours above rather than
        // read.** `engine.dll`'s own registration — `FUN_18000a350` in the decompile, the only
        // function referencing the string "sv_downloadurl" — passes `&DAT_18035d128` as the
        // default, and that address holds one zero byte: the empty string, as a URL ConVar with
        // nothing configured would be. (D:\ghidra-proj, project tf2engine.)
        new("sv_downloadurl", "", Replicated: true, Cheat: false),

        // `tf_fx_shared.cpp:22`. Decides whether a shotgun's pellets follow `g_vecFixedWpnSpreadPellets` or the seed's
        // random draws (B415) — competitive servers set it, and `demostf-cp_process_f12` sends "1".
        new("tf_use_fixed_weaponspreads", "0", Replicated: true, Cheat: false),

        // Client-only: the watcher's, so the source is their config and the fallback is this.
        // src/game/client/vgui_fpspanel.cpp:28, clientleafsystem.cpp:32, c_baseplayer.cpp:118.
        new("cl_showpos", "0", Replicated: false, Cheat: false),
        new("cl_drawleaf", "-1", Replicated: false, Cheat: true),
        new("cl_first_person_uses_world_model", "0", Replicated: false, Cheat: false),

        // The third-person camera of a taunt, a stun and the Halloween spells (`TauntCamera`, B1042): tf/c_tf_player.cpp:221,
        // 356-360, 5533-5536 and in_camera.cpp:27-41. `tf_tauntcam_*` are development-only too, so TF2's console finds neither.
        new("tf_taunt_first_person", "0", Replicated: false, Cheat: false),
        new("tf_tauntcam_dist", "150", Replicated: false, Cheat: true),
        new("tf_tauntcam_speed", "300", Replicated: false, Cheat: true),
        new("tf_halloween_kart_cam_dist", "225", Replicated: false, Cheat: true),
        new("tf_medieval_thirdperson", "0", Replicated: false, Cheat: false),
        new("tf_medieval_cam_idealdist", "125", Replicated: false, Cheat: true),
        new("tf_medieval_cam_idealdistright", "25", Replicated: false, Cheat: true),
        new("tf_medieval_cam_idealdistup", "-10", Replicated: false, Cheat: true),
        new("tf_medieval_cam_idealpitch", "0", Replicated: false, Cheat: true),
        new("cam_ideallag", "4.0", Replicated: false, Cheat: true),
        new("cam_idealyaw", "0", Replicated: false, Cheat: true),
        new("cam_idealdist", "150", Replicated: false, Cheat: true),
        new("cam_idealdistright", "0", Replicated: false, Cheat: true),
        new("cam_idealdistup", "0", Replicated: false, Cheat: true),
        new("cam_collision", "1", Replicated: false, Cheat: true),
        new("c_maxpitch", "90", Replicated: false, Cheat: true),
        new("c_minpitch", "0", Replicated: false, Cheat: true),
        new("c_maxyaw", "135", Replicated: false, Cheat: true),
        new("c_minyaw", "-135", Replicated: false, Cheat: true),
        new("c_maxdistance", "200", Replicated: false, Cheat: true),
        new("c_mindistance", "30", Replicated: false, Cheat: true),

        // **Every other ConVar `ViewerSettings` implements**, declared so a set keeps its string as written, as the
        // engine does (B543). Defaults and bounds from the SDK line cited; engine-side ones (no SDK line) from TF2's own
        // `help <name>`, 2026-10-14, which prints `def.` and `min.`/`max.` (convar.cpp:1432-1436).
        new("viewmodel_fov", "54", Replicated: false, Cheat: false, Min: 0.1f, Max: 179.9f), // view.cpp:111
        new("viewmodel_fov_demo", "54", Replicated: false, Cheat: false),                    // tf/clientmode_tf.cpp:570
        new("developer", "0", Replicated: false, Cheat: false),                              // util_shared.cpp:45
        new("fps_max", "400", Replicated: false, Cheat: false),                              // engine; help
        new("engine_no_focus_sleep", "50", Replicated: false, Cheat: false),                 // engine; help
        new("mat_vsync", "0", Replicated: false, Cheat: false, Min: 0f, Max: 1f),            // engine; help
        new("cl_showfps", "0", Replicated: false, Cheat: false),                             // vgui_fpspanel.cpp:27
        new("cl_playback_screenshots", "0", Replicated: false, Cheat: false),                // engine.dll 1007 FUN_180004960 (B841)
        new("r_3dsky", "1", Replicated: false, Cheat: false),                                // viewrender.cpp:113
        new("cl_detaildist", "1200", Replicated: false, Cheat: false),                       // detailobjectsystem.cpp:52
        new("cl_detailfade", "400", Replicated: false, Cheat: false),                        // detailobjectsystem.cpp:53
        new("r_screenfademinsize", "0", Replicated: false, Cheat: true),                     // viewrender.cpp:166; cvarlist.log "cheat", B717
        new("r_screenfademaxsize", "0", Replicated: false, Cheat: true),                     // viewrender.cpp:167; cvarlist.log "cheat", B717
        new("r_drawviewmodel", "1", Replicated: false, Cheat: false),                        // viewrender.cpp:116
        new("pointworldtext_rainbowspeed_time", "100.0f", Replicated: false, Cheat: false),  // c_point_worldtext.cpp:785, B1201
        new("pointworldtext_rainbowspeed_char", "15.0f", Replicated: false, Cheat: false),   // c_point_worldtext.cpp:786
        new("cl_flag_return_size", "20", Replicated: false, Cheat: true),                    // entity_capture_flag.cpp:27, B1351
        new("r_lightaverage", "1", Replicated: false, Cheat: false),                         // engine.dll, B676
        new("r_lightinterp", "5", Replicated: false, Cheat: true),                           // engine.dll, flags 0x4000, B676
        new("r_worldlights", "4", Replicated: false, Cheat: false),                          // engine.dll FUN_180010150, B676
        new("r_ambientboost", "1", Replicated: false, Cheat: false),                         // engine.dll FUN_180006890, flags 0x80, B672
        new("r_ambientmin", "0.3", Replicated: false, Cheat: false),                         // engine.dll FUN_180006950, flags 0x80, B672
        new("r_ambientfraction", "0.1", Replicated: false, Cheat: true),                     // engine.dll FUN_180006910, flags 0x4000, B672
        new("r_portalsopenall", "0", Replicated: false, Cheat: true),                        // clientleafsystem.cpp:34, B1214
        new("r_occlusion", "1", Replicated: false, Cheat: false),                            // engine.dll OcclusionSystem.cpp, flags 0, B1229
        new("r_occludeemaxarea", "0", Replicated: false, Cheat: false),                      // the same
        new("r_occluderminarea", "0", Replicated: false, Cheat: false),                      // the same
        new("r_occludermincount", "0", Replicated: false, Cheat: false),                     // the same
        new("mat_phong", "1", Replicated: false, Cheat: false),                              // engine; help

        // materialsystem.dll's registration, the default string at 0x1800b69b4 (finding 99; D229): threaded on 2+
        // physical cores (`MaterialQueueMode.Resolve`).
        new("mat_queue_mode", "-1", Replicated: false, Cheat: false),
        new("r_threaded_particles", "1", Replicated: false, Cheat: false),                   // particlemgr.cpp:1543
        new("cl_threaded_bone_setup", "0", Replicated: false, Cheat: false),                 // c_baseanimating.cpp:2743
        new("r_shadowrendertotexture", "0", Replicated: false, Cheat: false),                // clientshadowmgr.cpp:91
        new("cl_blobbyshadows", "0", Replicated: false, Cheat: false),                       // tf/c_tf_player.cpp:9254
        new("r_shadowmaxrendered", "32", Replicated: false, Cheat: false),                   // clientshadowmgr.cpp:685
        new("r_shadows", "1", Replicated: false, Cheat: false),                              // clientshadowmgr.cpp:684
        new("cl_drawmonitors", "1", Replicated: false, Cheat: false),                        // viewrender.cpp:168
        new("cl_flipviewmodels", "0", Replicated: false, Cheat: false, UserInfo: true),      // c_baseviewmodel.cpp:44
        new("tf_use_min_viewmodels", "0", Replicated: false, Cheat: false),                  // tf/tf_viewmodel.cpp:125
        new("mat_hdr_level", "2", Replicated: false, Cheat: false),                          // viewpostprocess.cpp:41
        new("spec_autodirector", "1", Replicated: false, Cheat: false),                      // hltvcamera.cpp:25
        new("mat_disable_bloom", "0", Replicated: false, Cheat: false),                      // viewpostprocess.cpp:57
        new("mat_colorcorrection", "0", Replicated: false, Cheat: false),                    // bin/dxsupport.cfg sets it by level, B1253
        new("mat_colcorrection_disableentities", "0", Replicated: false, Cheat: false),      // c_colorcorrection.cpp:16
        new("r_lightmap_bicubic", "0", Replicated: false, Cheat: false),                     // lightmappedgeneric_dx9_helper.cpp:24
        new("mat_picmip", "0", Replicated: false, Cheat: false),                             // materialsystem.dll 0x180001bb0, -10 to 4, B1262
        new("mat_filterlightmaps", "1", Replicated: false, Cheat: false),                    // materialsystem.dll 0x180001690, flags 0, B1084
        new("r_glint_alwaysdraw", "0", Replicated: false, Cheat: false),                     // studiorender.dll 0x180001060, B725
        new("r_glint_procedural", "0", Replicated: false, Cheat: false),                     // studiorender.dll 0x1800010a0, B725
        new("mat_bumpmap", "1", Replicated: false, Cheat: false),                            // cvarlist.log, no flags; B720
        new("mat_force_tonemap_scale", "0.0", Replicated: false, Cheat: true),               // viewpostprocess.cpp:1128
        new("r_shader_srgb", "0", Replicated: false, Cheat: false),                          // shaderapidx9.dll 0x180001120
        new("mat_specular", "1", Replicated: false, Cheat: false),                           // engine; help
        new("mat_fullbright", "0", Replicated: false, Cheat: true),                          // c_rope.cpp:82
        new("mat_wireframe", "0", Replicated: false, Cheat: true),                           // viewdebug.cpp:46; engine.dll 0x180007b94, B791
        new("r_dopixelvisibility", "1", Replicated: false, Cheat: false),                    // c_pixel_visibility.cpp:24
        new("cl_drawhud", "1", Replicated: false, Cheat: true),                              // clientmode_shared.cpp:81
        new("hud_medichealtargetmarker", "1", Replicated: false, Cheat: false),              // tf/tf_weapon_medigun.cpp:205, 2026-12 SDK (B1372)
        new("hud_medicautocallers", "1", Replicated: false, Cheat: false),                   // tf/tf_weapon_medigun.cpp:203, 2026-12 SDK (B1372)
        new("hud_medicautocallersthreshold", "75", Replicated: false, Cheat: false),         // tf/tf_weapon_medigun.cpp:204
        new("tf_sniper_fullcharge_bell", "1", Replicated: false, Cheat: false),              // tf/tf_weapon_sniperrifle.cpp:49, 2026-12 SDK (B1372)
        new("demo_fov_override", "0", Replicated: false, Cheat: false),                      // c_baseplayer.cpp:120
        new("r_decals", "2048", Replicated: false, Cheat: false),                            // EffectsClient.cpp:77
        new("violence_hblood", "1", Replicated: false, Cheat: false),                        // util_shared.cpp:817
        new("r_maxmodeldecal", "50", Replicated: false, Cheat: false),                       // matsys_controls/mdlpanel.cpp:276
        new("cl_ragdoll_fade_time", "15", Replicated: false, Cheat: false),                  // tf/c_tf_player.cpp:514
        new("cl_ragdoll_forcefade", "0", Replicated: false, Cheat: false),                   // tf/c_tf_player.cpp:515
        new("tf_colorblindassist", "0", Replicated: false, Cheat: false),                    // tf/tf_player_shared.cpp:199
        new("tf_particles_disable_weather", "0", Replicated: false, Cheat: false),           // tf/tf_gamerules.cpp:866
        new("cl_spraydisable", "0", Replicated: false, Cheat: false),                        // c_te_playerdecal.cpp:28
        new("crosshair", "1", Replicated: false, Cheat: false),                              // hud_crosshair.cpp:32
        new("cl_observercrosshair", "1", Replicated: false, Cheat: false),                   // hud_crosshair.cpp:33
        new("cl_crosshair_red", "200", Replicated: false, Cheat: false),                     // tf/tf_hud_crosshair.cpp:23
        new("cl_crosshair_green", "200", Replicated: false, Cheat: false),                   // tf/tf_hud_crosshair.cpp:24
        new("cl_crosshair_blue", "200", Replicated: false, Cheat: false),                    // tf/tf_hud_crosshair.cpp:25
        new("cl_crosshair_scale", "32.0", Replicated: false, Cheat: false),                  // tf/tf_hud_crosshair.cpp:29
        new("tf_hud_no_crosshair_on_scope_zoom", "0", Replicated: false, Cheat: false),      // tf/clientmode_tf.cpp:599

        // **What `CDemoPlayer::InterpolateViewpoint` reads** (`0x180072180`, B56). Engine ConVars, absent from the SDK:
        // `ConVar::ConVar` calls at 0x180003bea, 0x180003baa, 0x180003a2a and 0x180003c2a, every one with no flags —
        // the watcher's, never the server's. `DemoViewConVarConformanceTests` holds the registrations and the dump.
        new("demo_interpolateview", "1", Replicated: false, Cheat: false),
        new("demo_interplimit", "4000", Replicated: false, Cheat: false),
        new("demo_avellimit", "2000", Replicated: false, Cheat: false),
        new("demo_legacy_rollback", "1", Replicated: false, Cheat: false),

        // **OURS, not Valve's — the one entry here the engine does not declare** (D79 rule 2, D238). An addition above
        // `InterpolateViewpoint`: the recorded origin placed on the packet's `net_Tick` rather than its arrival stamp
        // (finding 106). Declared here because this is the one route a client ConVar's default reaches the console, the
        // settings and `HudConVars` by; undeclared, it would read "0" and the addition would silently be off.
        // Absent from `cvarlist.log`, held by `CvarNameConformanceTests.Ours`.
        new("demo_retimeview", "1", Replicated: false, Cheat: false),

        // **OURS too** (D276): whether every reverse-play frame's HUD runs the full seek pre-roll (1), or only the first frame
        // after reverse ends (0, the default) — `ReverseHudPolicies` in Presentation. Declared for the same reason as above.
        new("demo_reverse_hud_exact", "0", Replicated: false, Cheat: false),

        // **Tournament mode, so `IsInTournamentMode` can be modelled instead of taken as off.**
        // All three `FCVAR_REPLICATED`, none `FCVAR_CHEAT` — a server sets them, not a player.
        // src/game/shared/teamplayroundbased_gamerules.cpp:202 and :227,
        // src/game/shared/tf/tf_gamerules.cpp:797.
        new("mp_tournament", "0", Replicated: true, Cheat: false),
        new("mp_tournament_readymode", "0", Replicated: true, Cheat: false),                   // tf/tf_gamerules.cpp:802
        new("mp_maxrounds", "0", Replicated: true, Cheat: false),                              // teamplayroundbased_gamerules.cpp:225

        // `ShouldShowNemesisIcon` and `ShouldShowDuelingIcon` hide their icons in a tournament with it (c_tf_player.cpp:9352,
        // :9378; tf_player_shared.cpp:169), B765.
        new("tf_tournament_hide_domination_icons", "0", Replicated: true, Cheat: false),

        // `CMultiplayRules::ShouldDrawHeadLabels` (multiplay_gamerules.h:104): the speaking head labels (B549).
        new("mp_show_voice_icons", "1", Replicated: true, Cheat: false),
        new("mp_tournament_stopwatch", "1", Replicated: true, Cheat: false),
        new("mp_winlimit", "0", Replicated: true, Cheat: false),
        new("mp_timelimit", "0", Replicated: true, Cheat: false), // multiplay_gamerules.cpp:86
        new("tf_flag_caps_per_round", "3", Replicated: true, Cheat: false), // tf_gamerules.cpp:1299
        new("tf_passtime_scores_per_round", "5", Replicated: true, Cheat: false), // passtime_convars.cpp:14
        new("tf_passtime_powerball_threshold", "80", Replicated: true, Cheat: false), // passtime_convars.cpp:71

        // What the client's marks and the guess where a throw lands ask (B1349): passtime_convars.cpp:15, :21, :32-33 and :38-56.
        new("tf_passtime_ball_damping_scale", "0.01f", Replicated: true, Cheat: false),
        new("tf_passtime_ball_sphere_radius", "7.2f", Replicated: true, Cheat: false),
        new("tf_passtime_player_reticles_enemies", "1", Replicated: true, Cheat: false),
        new("tf_passtime_player_reticles_friends", "2", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_scout", "0.1f", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_soldier", "0.1f", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_pyro", "0.1f", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_demoman", "0.15f", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_heavy", "0.175f", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_engineer", "0.2f", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_medic", "0.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_sniper", "0.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwarc_spy", "0.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_scout", "700.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_soldier", "800.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_pyro", "750.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_demoman", "850.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_heavy", "850.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_engineer", "850.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_medic", "900.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_sniper", "900.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_spy", "900.0f", Replicated: true, Cheat: false),
        new("tf_passtime_throwspeed_velocity_scale", "0.33f", Replicated: true, Cheat: false),
        new("tf_rd_points_approach_interval", "0.1f", Replicated: true, Cheat: false), // tf_logic_robot_destruction.cpp:56
        new("tf_rd_points_per_approach", "5", Replicated: true, Cheat: false), // tf_logic_robot_destruction.cpp:57
        new("tf_rd_min_points_to_steal", "25", Replicated: true, Cheat: false), // tf_logic_robot_destruction.cpp:58
        new("tf_rd_finale_beep_time", "10", Replicated: false, Cheat: false), // tf_logic_robot_destruction.cpp:61

        // What arena's panels say and how long they stand (B1309): teamplayroundbased_gamerules.cpp:214, :216, :217 and :234.
        new("tf_arena_preround_time", "10", Replicated: true, Cheat: false, Min: 5f, Max: 15f),
        new("tf_arena_max_streak", "3", Replicated: true, Cheat: false),
        new("tf_arena_use_queue", "1", Replicated: true, Cheat: false),
        new("tf_arena_force_class", "0", Replicated: true, Cheat: true), // tf_gamerules.cpp:870
        new("tf_arena_change_limit", "1", Replicated: true, Cheat: true), // tf_gamerules.cpp:871
        new("mp_bonusroundtime", "15", Replicated: true, Cheat: false, Min: 5f, Max: 15f),

        // src/game/shared/tf/tf_gamerules.cpp:782-783, which C_TFTeam::UpdateTeamName shows in a tournament.
        new("mp_tournament_redteamname", "RED", Replicated: true, Cheat: false),
        new("mp_tournament_blueteamname", "BLU", Replicated: true, Cheat: false),

        // `GetNextRespawnWave` and `GetRespawnWaveMaxLength` (teamplayroundbased_gamerules.cpp:200,233; c_baseplayer.cpp:112-113,
        // the non-CSTRIKE branch): what a revive marker's respawn time is built from.
        new("mp_respawnwavetime", "10.0", Replicated: true, Cheat: false),
        new("mp_disable_respawn_times", "0", Replicated: true, Cheat: false),
        new("tf_mvm_buybacks_method", "0", Replicated: true, Cheat: false), // tf_gamerules.cpp:918
        new("tf_mvm_respec_enabled", "1", Replicated: true, Cheat: true), // tf_gamerules.cpp:915
        new("tf_mvm_respec_limit", "0", Replicated: true, Cheat: true), // tf_gamerules.cpp:916
        new("tf_mvm_respec_credit_goal", "2000", Replicated: true, Cheat: true), // tf_gamerules.cpp:917
        new("tf_scoreboard_alt_class_icons", "0", Replicated: false, Cheat: false), // tf_clientscoreboard.cpp:80
        new("tf_scoreboard_ping_as_text", "0", Replicated: false, Cheat: false), // tf_clientscoreboard.cpp:79

        // src/game/shared/gamevars_shared.cpp:24,51: what `CTFSpectatorGUI::UpdateKeyLabels` (tf_spectatorgui.cpp:562,595)
        // hides a dead player's camera keys by (B733). Not CSTRIKE, so `mp_forcecamera` defaults to 1, `OBS_ALLOW_TEAM`.
        new("mp_forcecamera", "1", Replicated: true, Cheat: false),
        new("mp_fadetoblack", "0", Replicated: true, Cheat: false),
        new("spec_freeze_time", "4.0", Replicated: true, Cheat: true),
        new("spec_freeze_traveltime", "0.4", Replicated: true, Cheat: true),

        // `CTFPlayerShared::IsLoser` (tf_player_shared.cpp:127,13656): a cheat that forces every player's loser state.
        new("tf_always_loser", "0", Replicated: true, Cheat: true),

        // `CTFPlayer::CanPickupBuilding`'s training-mode branch (tf_gamerules.cpp:699-702): server-set, not a player's.
        new("training_can_pickup_sentry", "1", Replicated: true, Cheat: false),
        new("training_can_pickup_dispenser", "1", Replicated: true, Cheat: false),
        new("training_can_pickup_tele_entrance", "1", Replicated: true, Cheat: false),
        new("training_can_pickup_tele_exit", "1", Replicated: true, Cheat: false),

        // What a training map lets an Engineer build and blow up (tf_gamerules.cpp:694-698), and whether it costs (tf_shareddefs.cpp:1552).
        new("training_can_build_sentry", "1", Replicated: true, Cheat: false),
        new("training_can_build_dispenser", "1", Replicated: true, Cheat: false),
        new("training_can_build_tele_entrance", "1", Replicated: true, Cheat: false),
        new("training_can_build_tele_exit", "1", Replicated: true, Cheat: false),
        new("training_can_destroy_buildings", "1", Replicated: true, Cheat: false),
        new("tf_cheapobjects", "0", Replicated: true, Cheat: true),

        // Whether a server's hints are heard (gamevars_shared.cpp:58).
        new("sv_hudhint_sound", "1", Replicated: true, Cheat: false),

        // The HUD's client cvars: the watcher's config sets them, never the demo.
        new("tf_simple_disguise_menu", "0", Replicated: false, Cheat: false),                  // tf/tf_hud_menu_spy_disguise.cpp:31
        new("cl_hudhint_sound", "1", Replicated: false, Cheat: false),                         // hud_hintdisplay.cpp:283
        new("hud_deathnotice_time", "6", Replicated: false, Cheat: false),                     // tf/hud_basedeathnotice.cpp:31
        new("hud_saytext_time", "12", Replicated: false, Cheat: false),                        // hud_basechat.cpp:37
        new("cl_chatfilters", "63", Replicated: false, Cheat: false),                          // hud_basechat.cpp:39
        new("cl_showtextmsg", "1", Replicated: false, Cheat: false),                           // hud_basechat.cpp:38
        new("scr_centertime", "5", Replicated: false, Cheat: false),                           // vgui_centerstringpanel.cpp:24
        new("cl_hud_minmode", "0", Replicated: false, Cheat: false),                           // tf/clientmode_tf.cpp:288
        new("cl_mvm_wave_status_visible_during_wave", "0", Replicated: false, Cheat: false),   // tf/tf_hud_mann_vs_machine_status.cpp:48
        new("cl_use_tournament_specgui", "0", Replicated: false, Cheat: false),                // tf/vgui/tf_spectatorgui.cpp:77
        new("cl_spec_carrieditems", "1", Replicated: false, Cheat: false),                     // tf/vgui/tf_spectatorgui.cpp:69
        new("tf_hide_custom_decals", "0", Replicated: false, Cheat: false),                    // econ/econ_item_view.cpp:40
        new("cl_hud_killstreak_display_time", "3", Replicated: false, Cheat: false),           // tf/tf_hud_deathnotice.cpp:53
        new("cl_hud_killstreak_display_fontsize", "0", Replicated: false, Cheat: false),       // tf/tf_hud_deathnotice.cpp:54
        new("cl_hud_killstreak_display_alpha", "120", Replicated: false, Cheat: false),        // tf/tf_hud_deathnotice.cpp:55
        new("tf_use_match_hud", "1", Replicated: false, Cheat: false),                         // tf/tf_hud_match_status.cpp:33
        new("tf_hud_show_servertimelimit", "0", Replicated: false, Cheat: false),              // tf/tf_hud_objectivestatus.cpp:42
        new("cl_hud_playerclass_use_playermodel", "1", Replicated: false, Cheat: false),       // tf/tf_hud_playerstatus.cpp:39
        new("tf_hud_target_id_disable_floating_health", "0", Replicated: false, Cheat: false), // tf/tf_hud_target_id.cpp:72
        new("tf_hud_target_id_alpha", "100", Replicated: false, Cheat: false),                 // tf/tf_hud_target_id.cpp:73
        new("tf_hud_target_id_offset", "0", Replicated: false, Cheat: false),                  // tf/tf_hud_target_id.cpp:74
        new("tf_hud_notification_duration", "3.0", Replicated: false, Cheat: false),           // tf/tf_hud_notification_panel.cpp:29
        new("tf_spec_xray_disable", "0", Replicated: false, Cheat: false),                     // tf/tf_hud_spectator_extras.cpp:25
        new("tf_enable_glows_after_respawn", "1", Replicated: false, Cheat: false),            // tf/tf_hud_spectator_extras.cpp:26
        new("tf_spec_xray", "1", Replicated: true, Cheat: false),                              // shared/tf/tf_gamerules.cpp:747
        new("replay_rendersetting_renderglow", "0", Replicated: false, Cheat: false),          // replay/vgui/replaybrowserrenderdialog.cpp:44
        new("glow_outline_effect_enable", "1", Replicated: false, Cheat: false),               // glow_outline_effect.cpp:20

        // How often a building's new alarm sounds, tf/tf_hud_building_status.cpp:40 (B1309).
        new("tf_hud_num_building_alert_beeps", "2", Replicated: false, Cheat: false),

        // Damage numbers and the sounds of a hit and of a kill, tf/tf_hud_account.cpp:79-100, :173-174 (B1309).
        new("hud_combattext", "1", Replicated: false, Cheat: false),
        new("hud_combattext_healing", "1", Replicated: false, Cheat: false),
        new("hud_combattext_batching", "0", Replicated: false, Cheat: false),
        new("hud_combattext_batching_window", "0.2", Replicated: false, Cheat: false, Min: 0.1f, Max: 2f),
        new("hud_combattext_red", "255", Replicated: false, Cheat: false),
        new("hud_combattext_green", "0", Replicated: false, Cheat: false),
        new("hud_combattext_blue", "0", Replicated: false, Cheat: false),
        // Both hit sounds are on since 2026-12-15 (source-sdk-2013 f7095e3, tf_hud_account.cpp:88, :94; `help` in the game says so), B1372.
        new("tf_dingalingaling", "1", Replicated: false, Cheat: false),
        new("tf_dingaling_volume", "0.75", Replicated: false, Cheat: false, Min: 0f, Max: 1f),
        new("tf_dingaling_pitchmindmg", "100", Replicated: false, Cheat: false, Min: 1f, Max: 255f),
        new("tf_dingaling_pitchmaxdmg", "100", Replicated: false, Cheat: false, Min: 1f, Max: 255f),
        new("tf_dingaling_pitch_override", "-1", Replicated: false, Cheat: false),
        new("tf_dingalingaling_lasthit", "1", Replicated: false, Cheat: false),
        new("tf_dingaling_lasthit_volume", "0.75", Replicated: false, Cheat: false, Min: 0f, Max: 1f),
        new("tf_dingaling_lasthit_pitchmindmg", "100", Replicated: false, Cheat: false, Min: 1f, Max: 255f),
        new("tf_dingaling_lasthit_pitchmaxdmg", "100", Replicated: false, Cheat: false, Min: 1f, Max: 255f),
        new("tf_dingaling_lasthit_pitch_override", "-1", Replicated: false, Cheat: false),
        new("tf_dingalingaling_repeat_delay", "0", Replicated: false, Cheat: false, Min: 0f),
        new("tf_dingalingaling_effect", "0", Replicated: false, Cheat: false, Min: 0f, Max: 8f),
        new("tf_dingalingaling_last_effect", "0", Replicated: false, Cheat: false, Min: 0f, Max: 8f),
    ];

    private static readonly Dictionary<string, EngineConVar> ByEngineName =
        BuildIndex(Declarations);

    /// <summary>The same declarations for a name a person typed: the console finds a ConVar case-insensitively.</summary>
    private static readonly Dictionary<string, EngineConVar> ByConsoleName =
        new(ByEngineName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Every ConVar this project depends on the value of.</summary>
    public static IReadOnlyList<EngineConVar> All => Declarations;

    /// <summary>The declaration for one ConVar.</summary>
    /// <param name="name">The engine's name for it.</param>
    /// <returns>What Valve declares.</returns>
    /// <exception cref="KeyNotFoundException">Nothing here declares that name.</exception>
    /// <remarks>
    /// **Throws for an unknown name rather than inventing a declaration.** A caller asking for a
    /// ConVar nobody declared has a typo or a missing entry, and both are defects; handing back an
    /// empty default would turn either into a plausible number somewhere far away.
    ///
    /// Ordinal comparison, because ConVar names are engine identifiers rather than words — the same
    /// reason the wire compares them byte for byte.
    /// </remarks>
    public static EngineConVar ByName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return ByEngineName.TryGetValue(name, out EngineConVar? found)
            ? found
            : throw new KeyNotFoundException(
                $"no engine ConVar named '{name}' is declared here; add it to EngineConVars with " +
                "its default read from the SDK and from cvarlist.log");
    }

    /// <summary>The declaration for one ConVar, when there is one.</summary>
    /// <param name="name">The engine's name for it.</param>
    /// <param name="declared">What Valve declares, or null.</param>
    /// <returns>Whether anything here declares that name.</returns>
    /// <remarks>
    /// **For the caller that has a name off the wire rather than one it chose.** A demo sends
    /// whatever the server changed — forty values on a real match, against the eight declared here —
    /// so asking about an arbitrary name is ordinary rather than a defect, and
    /// <see cref="ByName"/>'s throw would be wrong for it.
    /// </remarks>
    public static bool TryByName(
        string name, [NotNullWhen(true)] out EngineConVar? declared)
    {
        ArgumentNullException.ThrowIfNull(name);

        return ByEngineName.TryGetValue(name, out declared);
    }

    /// <summary>The declaration for a name typed at the console, a config or a bind, case aside.</summary>
    /// <param name="name">The name as written.</param>
    /// <param name="declared">What Valve declares, or null.</param>
    /// <returns>Whether anything here declares that name in any case.</returns>
    /// <remarks>
    /// **Case-insensitive, where <see cref="TryByName"/> is not** (B791 review 8, Fable): a name off the wire is the
    /// engine's own spelling, but a person's config may write `MAT_WIREFRAME 1`, and the cheat gate must find it as the
    /// console does. *Interpolated*: `CCvar::FindCommandBase` is in the closed `vstdlib`; this project's console verbs and
    /// one-shot names already match case-insensitively (`KeyBindings.ActionOf`, `sv_cheats`).
    /// </remarks>
    public static bool TryByConsoleName(string name, [NotNullWhen(true)] out EngineConVar? declared)
    {
        ArgumentNullException.ThrowIfNull(name);

        return ByConsoleName.TryGetValue(name, out declared);
    }

    private static Dictionary<string, EngineConVar> BuildIndex(EngineConVar[] declarations)
    {
        Dictionary<string, EngineConVar> index = new(declarations.Length, StringComparer.Ordinal);

        foreach (EngineConVar declaration in declarations)
        {
            index.Add(declaration.Name, declaration);
        }

        return index;
    }
}
