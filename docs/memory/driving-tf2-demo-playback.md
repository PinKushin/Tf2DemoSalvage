---
name: driving-tf2-demo-playback
description: "How real TF2 behaves when driven through the tf2 MCP server (F:\\source\\repos\\Tf2Mcp) - seeking back replays from the start, a paused demo stops answering RCON, jpeg needs a rendered frame."
metadata:
  node_type: memory
  type: reference
  originSessionId: 124d1a9c-39d8-407f-871a-adb7c8b92a98
  modified: 2026-09-23T09:07:00.631Z
---

**`mcp__tf2__launch` does NOT take the machine's lock** unless `TF2MCP_DESKTOP_MUTEX` is set (`DesktopLock.cs`), and it usually is not. On
2026-12-27 a launch came up in the middle of a release's window tests. Hold the lock first: a background script under `run-exclusive.ps1`
that writes a `held` file, and ends when a `release` file appears, when `tf_win64` has gone, or at its deadline. Launch only once `held` is there.

**Always launch with `-nomouse`** (`in_mouse.cpp:275`). TF2 takes the owner's mouse when a map loads, though another window is in front (owner, 2026-12-28).

**`demo_gototick` back to the start loses a map's snow** (B990, 2026-12-28): TF2 deletes its one snow manager with the old entities. To film from the
start, wait for "Redownloading all lightmaps" after `playdemo`, then `startmovie`. And check that a `setpos` is not inside a wall: TF2 draws no back sides, so it looks fine there.

Measured 2026-09-23 driving `f12.dem` through the `tf2` MCP server:

- **TF2 cannot rewind** — `demo_gototick` to an earlier tick reloads and replays up to it. Seek
  forward only, in order.
- **A paused demo stops answering RCON**, even fresh login — `demo_gototick <t> 0 1` wedged the
  server until `demo_resume`. Use `demo_gototick <t> 0 0` with a low `demo_timescale` instead. A
  paused demo also blocks free-cam movement for a human; camera mode changes still work.
- **`jpeg` writes only on a rendered frame** — worked at the main menu, wrote nothing during the demo
  (minimized window suspected).
- Demo must be under `tf/` (`playdemo f12` for `tf/f12.dem`).

Measured 2026-10-09 for the golden comparison (B161, findings 76):

- **`demoui` prints the tick** (`Tick: n / total`, the viewer's numbering). Leave it open in the capture;
  `demo_gototick` lands within a few ticks, so follow TF2's tick rather than forcing one.
- **Slow with `host_timescale`, not `demo_timescale`** (a seek resets the latter) — and it slows RCON
  too: 0.002 is ~15 s a call, 0.0001 times out.
- **`spec_goto` is a SERVER command** — nothing in a demo. An exact camera is a listen server:
  `map <name>`, `jointeam spectator`, `spec_mode 7`, `spec_goto x y z pitch yaw`; `spec_pos` reads it.
  Roaming is mode 7 (6 is POI and follows the player).
- **In a SourceTV demo the roaming camera FLIES** (B1039, 2026-12-25): after `demo_gototick`, in one line
  `demo_timescale 0.02; sv_specspeed 3; spec_mode 7; +forward`; steer with `+moveright`/`+moveup`, read `spec_pos`; stop dead with
  `sv_friction 300; -forward`. Then `demo_timescale 1; host_framerate 30; startmovie x`. Any seek back puts it at 0 0 0. `+left`/`+right` turn it. Send a flight's start, some `spec_pos` and its stop as ONE batch of calls: at 0.1 a call is some 90 units once moving, and between two of my messages it flies on. The owner's mouse turns
  the view while TF2 has it: compare only shots before a turn. One cheat cvar on and off from one spot (`snd_obscured_gain_dB`, `dsp_off 1`)
  measures one effect with nothing of ours in it.
- **Exposure**: read `mat_hdr_tonemapscale`, pin with `mat_force_tonemap_scale` (cheat), bloom off with
  `mat_disable_bloom`. Read every cvar before changing it and read all back after restoring.
- Never play a 2009 demo in live TF2 — it wedges the client.

**A picture taken right after `demo_gototick` is not what playing shows** (2026-12-27, B1090, twice in one evening): a taunt begun before the landing starts there from its
first frame, and the blasts skipped over smoke all at once. Seek at least 5 s before the moment, let it play, then `startmovie`. Ours draws the playthrough (D270).
**For anything timed to the tick, do not seek at all** (2026-12-29, B1094): after a seek every entity stays up to 10 ticks late for good ([[playback-runs-on-the-servers-clock]]), while the recorder's view does
not, so a corpse looked wrong for two days that was right. Play from the start: `demo_timescale 3`, then `1` some seconds before; the tick is read with `demo_debug 1; wait 3; demo_debug 0`. Look at one picture before filming: a menu can cover it.

Measured 2026-10-11 (B378 pause-glow):

- **Capturing while PAUSED works in one chained line**: RCON dies on pause, so send
  `demo_pause; wait 20; spec_next; wait 15; devshots_screenshot; wait 300; devshots_screenshot; demo_resume`
  and read the TGAs from `tf/screenshots/` yourself.
- **`wait` is a no-op when the demo's server set `sv_allow_wait_command 0`** (competitive configs do): every
  command then runs in one frame and screenshots collapse into one. Set it to 1 (it sticks during playback),
  restore after.
- **Enable `wait` in an EARLIER call and read it back**: in the same line it is not yet in effect. Without it
  `demo_pause; ...; demo_resume` lands in one frame and leaves the demo PAUSED, RCON dead; only ending the
  process recovers (2026-10-12, an instance this session launched).
- **Every `playdemo` resets it** (2026-10-14, `f12.dem`): `sv_allow_wait_command 1` from an earlier session read back
  as 0 after the next `playdemo`, so a chained `demo_pauseatservertick …; wait …; demo_resume` ran in one frame. The
  pause fired later and wedged the owner's client twice. Set it to 1 again after every `playdemo` and read it back.
  `demo_pauseatservertick` takes the SERVER tick (`net_tick`), not the `demoui` tick (+35,712 on `f12.dem`). A hook
  now refuses it.
- **A seek resets `demo_timescale` unless it is set in the seek's own chained line** after a `wait`. Even then it did
  not hold every time: a 0.25 set after a seek played at 100%. Read `demoui`'s percentage in the picture.
- `devshots_screenshot` chained with `wait 10` between writes about one file in eight; a burst does not give a shot per
  step.
- `wait N` counts FRAMES: an unfocused TF2 runs ~37 fps, so 900 is ~24 s, not 3.
- `spec_player <dead player>` is refused silently; the HUD target id is not proof of the camera's target.
  Check the reference's subject (class, weapon, health) before blaming our camera.
- `tf/f12.dem` is NOT lcor's f12 (34.5 MB, another match); give the viewer TF2's own file, via a space-free copy.
- Never grab the screen from outside the game (PIL `ImageGrab`): it captures the owner's whole desktop.
- Tf2Mcp `3a695ba`: a game that exited is forgotten, so `launch` works again without restarting the server.
- **A capture inherits the owner's `mat_hdr_level 0`** (default 2) unless the session sets 2 BEFORE the map loads. The
  heal references (`pause/heal-full`) are all LDR: LDR lightmaps, ambient, `.vhv`, cubemaps; no tone map. An earlier
  session's pins do not carry over. Viewer side: `+mat_hdr_level 0` (B537).
- **Every reference lists its client's `mat_*` values**, read back in that session: `mat_hdr_level`,
  `mat_colorcorrection`, `mat_bumpmap`, `mat_specular`, `mat_picmip`, `mat_fullbright`, plus `spec_autodirector`.
  The heal set: 0, 0, 1, 1, −1, 0, and 0.

**Every TF2 picture for a comparison: launch with `extraArguments: -vulkan`** (the lead's order, 2026-12-27). On Direct3D 9 this PC's NVIDIA driver adds ambient occlusion,
4 to 23% darker by every crease (B514, [[a-d3d9-reference-can-carry-a-driver-halo]]). The owner's driver setting stays as it is.
**Except far textures and cut-outs (fence, leaves, detail layer): those on Direct3D 9.** Vulkan samples them coarser: 130 wire pixels of a far fence where Direct3D 9 has 399 and ours 387.
A difference there: take both renderers before believing either.

- `mat_debug_autoexposure 1` prints the exposure on screen: range, target, `Actual`. Nothing printed = HDR off on that map.
- `mat_hdr_level` takes a map load; read back inside a map it still shows the old value, `config.cfg` after quitting shows the new one.

Measured 2026-12-27 (B1053, `b1023pyrostv`):

- **`snd_show 1` + `cl_showpos 1` in a screenshot = each channel's left and right volume, whole numbers, and exact ears.** Direct oracle for
  gain, walls, pan; no film, no spectrum. Both cheats.
- **The roaming camera moves in DEMO time.** `demo_timescale 0.02` = standstill, 0.1 crawls, 0.3 flies. One line: `sv_friction 4;
  demo_timescale 0.3; +forward; wait 300; -forward; sv_friction 300; wait 15; demo_timescale 0.02; spec_pos`: 144 units, distance ~ frames².
  Round trips are 2 to 4 s, too coarse to steer by. `spec_pos` comes back empty while a `wait` runs: ask again.
- Seek back = camera at 0 0 0, angles exactly 0, `cl_showpos`/`snd_show` kept. Restore `sv_specspeed` (archived).

Measured 2026-12-27 and 28 (B899, B1008, B1028):

- **A moment no demo has is made in two minutes**: `map pl_upward` on a listener's own server, `bot -team red -class medic`, and a VScript in `tf/scripts/vscripts` run by
  `script_execute`: a timeline of `EntFireByHandle( worldspawn, "RunScriptCode", …, seconds )` whose steps `SendToConsole( "record x" )`, `StunPlayer`, `AddCond`, `HandleTauntCommand`,
  `SendToConsole( "+forward" )`. Any taunt: a `tf_weapon_bat` given the taunt's item index as the active weapon for the one call. Join (`jointeam blue`, then `joinclass`, two calls) and wait 4 s
  first: an unassigned recorder films the map's overview camera. A line of `script` typed over RCON loses its quotes and semicolons: use the file.
- **Filming it**: play a copy without the typed commands (they open menus and write settings), `gameui_hide` for the item screen, follow a player with `spec_mode 4; spec_player <name>` (`spec_goto` does nothing in
  a demo). TF2 picture `n` is ours `n` where both start at one tick; picture `n` is tick `n` + the start.
- **A TF2 film past the demo's end shows the main menu with the friends list**: delete those pictures.
- **This PC's TF2 has `snd_surround_speakers 2`**: ours needs `+snd_surround_speakers 2`, or every sound stands nearer the middle (B1100).

**How to apply:** use the MCP tools, never manual RCON scripts — built for token savings.
